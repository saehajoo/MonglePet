using System.Net;
using System.Security.Cryptography;
using MonglePet.Core.Updates;

namespace MonglePet.Shell.Tests;

public sealed class PreviewClientTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory().FullName;
    private static readonly byte[] Data = [1, 2, 3];
    private static readonly PreviewRelease Release = new(1, "windows", "preview", "x64",
        "1.11.0.26", 26200, 26, "windows-v1.11.0-preview.1",
        "MonglePet-Windows-1.11.0.26-x64-Setup.exe", Data.Length, Convert.ToHexString(SHA256.HashData(Data)), "내용");
    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult(send(request));
        }
    }
    private static HttpResponseMessage Body(params byte[] bytes) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
    private Task<string> Get(PreviewClient client, CancellationToken token = default) =>
        client.DownloadAsync(Release, root, new Progress<double>(), token);

    private sealed class CancelOnProgress(CancellationTokenSource cancellation) : IProgress<double>
    {
        public double Percent { get; private set; }
        public void Report(double value)
        {
            Percent = value;
            cancellation.Cancel();
        }
    }

    [Fact]
    public async Task CancellingAfterFirstWriteRemovesPartialFileAndAllowsRetry()
    {
        var data = new byte[200_000];
        var release = Release with { Bytes = data.Length, Sha256 = Convert.ToHexString(SHA256.HashData(data)) };
        using var client = new PreviewClient(new Handler(_ => Body(data)));
        using var cancellation = new CancellationTokenSource();
        var progress = new CancelOnProgress(cancellation);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.DownloadAsync(release, root, progress, cancellation.Token));
        Assert.InRange(progress.Percent, 1, 99);
        Assert.Empty(Directory.GetFiles(root));
        var path = await client.DownloadAsync(release, root, new Progress<double>(), default);
        Assert.Equal(data, await File.ReadAllBytesAsync(path));
        Assert.Single(Directory.GetFiles(root));
    }

    [Fact]
    public async Task NetworkAndTimeoutFailuresDoNotPoisonTheNextDownload()
    {
        int calls = 0;
        using var client = new PreviewClient(new Handler(_ => ++calls switch
        {
            1 => throw new HttpRequestException("offline"),
            2 => throw new TaskCanceledException("timeout"),
            3 => new(HttpStatusCode.ServiceUnavailable),
            _ => Body(Data)
        }));
        await Assert.ThrowsAsync<HttpRequestException>(() => Get(client));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Get(client));
        await Assert.ThrowsAsync<HttpRequestException>(() => Get(client));
        Assert.Empty(Directory.GetFiles(root));
        Assert.Equal(Data, await File.ReadAllBytesAsync(await Get(client)));
        Assert.Single(Directory.GetFiles(root));
    }

    [Fact]
    public async Task CancelThenRetryAndCheckAgainBeforeLaunch()
    {
        using var client = new PreviewClient(new Handler(request =>
        {
            Assert.Null(request.Headers.Authorization);
            return request.RequestUri == Release.Installer
                ? new(HttpStatusCode.Found) { Headers = { Location = new("https://release-assets.githubusercontent.com/a") } }
                : Body(Data);
        }));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Get(client, new(true)));
        Assert.Empty(Directory.GetFiles(root));
        string path = await Get(client);
        await File.WriteAllBytesAsync(path, [3, 2, 1]);
        await Assert.ThrowsAsync<InvalidDataException>(() => PreviewClient.OpenVerifiedAsync(path, Release, default));
    }

    [Fact]
    public async Task InvalidDownloadsNeverSurvive()
    {
        foreach (var response in new[] { Body(1), Body(1, 2, 4), Body(1, 2, 3, 4),
            new(HttpStatusCode.Found) { Headers = { Location = new("http://release-assets.githubusercontent.com/a") } },
            new(HttpStatusCode.Found) { Headers = { Location = new("https://release-assets.githubusercontent.com.evil.example/a") } } })
        {
            using var client = new PreviewClient(new Handler(_ => response));
            await Assert.ThrowsAsync<InvalidDataException>(() => Get(client));
            Assert.Empty(Directory.GetFiles(root));
        }
    }

    [Fact]
    public async Task FeedErrorsAreRetryable()
    {
        int count = 0;
        using var client = new PreviewClient(new Handler(request =>
        {
            Assert.Equal(PreviewFeed.Address, request.RequestUri);
            return ++count switch
            {
                1 => throw new HttpRequestException(),
                2 => throw new TaskCanceledException(),
                3 => new(HttpStatusCode.NotFound),
                _ => Body(new byte[PreviewFeed.MaxFeedBytes + 1])
            };
        }));
        await Assert.ThrowsAsync<HttpRequestException>(() => client.CheckAsync(default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.CheckAsync(default));
        Assert.Equal(HttpStatusCode.NotFound, (await Assert.ThrowsAsync<HttpRequestException>(() => client.CheckAsync(default))).StatusCode);
        await Assert.ThrowsAsync<InvalidDataException>(() => client.CheckAsync(default));
    }

    public void Dispose() => Directory.Delete(root, true);
}
