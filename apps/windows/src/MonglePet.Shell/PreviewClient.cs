using System.Net;
using System.Security.Cryptography;
using MonglePet.Core.Updates;

namespace MonglePet.Shell;

public sealed class PreviewClient(HttpMessageHandler? handler = null) : IDisposable
{
    private readonly HttpClient http = new(handler ?? new HttpClientHandler
    {
        AllowAutoRedirect = false, UseCookies = false, UseDefaultCredentials = false
    }) { Timeout = Timeout.InfiniteTimeSpan };

    public void Dispose() => http.Dispose();

    public async Task<PreviewRelease> CheckAsync(CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        using var output = new MemoryStream();
        await ReceiveAsync(PreviewFeed.Address, output, null, null, timeout.Token).ConfigureAwait(false);
        return PreviewFeed.Verify(output.ToArray());
    }

    public async Task<string> DownloadAsync(PreviewRelease release, string directory,
        IProgress<double> progress, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, $"setup-{Guid.NewGuid():N}.exe");
        var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true);
        try
        {
            await using (output)
            {
                await ReceiveAsync(release.Installer, output, release.Bytes, progress, timeout.Token).ConfigureAwait(false);
            }
            await using var verified = await OpenVerifiedAsync(path, release, timeout.Token).ConfigureAwait(false);
            return path;
        }
        catch
        {
            Delete(path);
            throw;
        }
    }

    // Keep the verified file locked against changes until the shell has launched it.
    public static async Task<FileStream> OpenVerifiedAsync(string path, PreviewRelease release, CancellationToken token)
    {
        var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
        try
        {
            if (input.Length != release.Bytes || !CryptographicOperations.FixedTimeEquals(
                await SHA256.HashDataAsync(input, token).ConfigureAwait(false), Convert.FromHexString(release.Sha256)))
                throw new InvalidDataException("설치기 검증 실패");
            return input;
        }
        catch
        {
            input.Dispose();
            throw;
        }
    }

    public static void Delete(string? path)
    {
        if (path == null) return;
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private async Task ReceiveAsync(Uri uri, Stream output, long? size, IProgress<double>? progress, CancellationToken token)
    {
        for (int redirects = 0; redirects <= 3; redirects++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.CacheControl = new() { NoCache = true };
            request.Headers.AcceptEncoding.ParseAdd("identity");
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if (size != null && response.StatusCode is HttpStatusCode.Found or HttpStatusCode.MovedPermanently
                or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)
            {
                if (response.Headers.Location is not { IsAbsoluteUri: true, Scheme: "https", IsDefaultPort: true,
                    UserInfo: "", Fragment: "", IdnHost: "release-assets.githubusercontent.com" or "objects.githubusercontent.com" } target)
                    throw new InvalidDataException();
                uri = target;
                continue;
            }
            if (response.StatusCode != HttpStatusCode.OK)
                throw new HttpRequestException("GitHub 요청 실패", null, response.StatusCode);
            long limit = size ?? PreviewFeed.MaxFeedBytes;
            if (response.Content.Headers.ContentLength is long length && (length > limit || (size != null && size != length)))
                throw new InvalidDataException();
            await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            byte[] buffer = new byte[81920];
            long total = 0;
            int last = -1;
            while (await stream.ReadAsync(buffer, token).ConfigureAwait(false) is int count && count > 0)
            {
                total += count;
                if (total > limit) throw new InvalidDataException();
                await output.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
                int percent = (int)(total * 100 / limit);
                if (percent != last) progress?.Report(last = percent);
            }
            if (size != null && total != size) throw new InvalidDataException();
            return;
        }
        throw new InvalidDataException();
    }
}
