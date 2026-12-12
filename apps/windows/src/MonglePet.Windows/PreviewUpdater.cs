using System.Diagnostics;
using System.Text.Json;
using Microsoft.UI.Xaml;
using MonglePet.Core.Updates;
using MonglePet.Shell;

namespace MonglePet.Windows;

// All state changes run on the UI dispatcher. The network and file work runs off it.
internal sealed class PreviewUpdater(Func<bool> canInstall) : IDisposable
{
    private sealed record Preferences(DateTimeOffset? LastCheck = null, int Skipped = 0);
    private readonly string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MonglePet.Updates");
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMinutes(1) };
    private readonly UpdateSchedule schedule = new();
    private readonly PreviewClient client = new();
    private readonly CancellationTokenSource lifetime = new();
    private Preferences preferences = new();
    private UpdateWindow? window;
    private CancellationTokenSource? download;
    private string? verified;
    private bool installing, disposed, manual, saveFailed;

    internal event Action? Changed;
    internal Version Current { get; } = typeof(App).Assembly.GetName().Version!;
    internal PreviewRelease? Release { get; private set; }
    internal bool Required { get; private set; }
    internal bool Checking => schedule.Busy;
    internal bool Downloading => download != null;
    internal bool Ready => verified != null;
    internal bool Installing => installing;
    internal double Percent { get; private set; }
    internal string Status { get; private set; } = "";
    internal string LastCheck => (preferences.LastCheck is { } time ? $"마지막 확인  {time.ToLocalTime():g}" : "아직 확인하지 않았습니다.")
        + (saveFailed ? "\n업데이트 선택을 저장하지 못했습니다." : "");
    internal string Heading => Release == null ? "업데이트 확인" : $"{(Required ? "필수" : "권장")} 업데이트  {Release.Version}";
    private string PreferencesPath => Path.Combine(root, "preview.json");

    internal void Start()
    {
        try
        {
            Directory.CreateDirectory(root);
            foreach (string file in Directory.EnumerateFiles(root, "setup-*.exe"))
                if (Guid.TryParseExact(Path.GetFileNameWithoutExtension(file)[6..], "N", out _)) PreviewClient.Delete(file);
            if (File.Exists(PreferencesPath))
                preferences = JsonSerializer.Deserialize<Preferences>(File.ReadAllBytes(PreferencesPath)) ?? new();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { saveFailed = true; }
        timer.Tick += (_, _) => Check(false);
        timer.Start();
        Check(false);
    }

    private void Save(Preferences value)
    {
        preferences = value;
        try
        {
            File.WriteAllBytes(PreferencesPath + ".tmp", JsonSerializer.SerializeToUtf8Bytes(value));
            File.Move(PreferencesPath + ".tmp", PreferencesPath, true);
            saveFailed = false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { saveFailed = true; }
    }

    internal void Show()
    {
        if (disposed) return;
        if (window == null)
        {
            window = new UpdateWindow(this);
            window.Closed += (_, _) =>
            {
                window = null;
                Cancel();
            };
        }
        window.Activate();
    }

    internal async void Check(bool requested = true, bool retry = false)
    {
        if (disposed) return;
        if (requested && ((!retry && window != null) || Checking || Downloading || installing || Ready))
        {
            if (Checking) manual = true;
            Show();
            return;
        }
        if (Downloading || installing || !schedule.TryStart(DateTimeOffset.UtcNow, requested)) return;
        manual = requested;
        bool notify = false;
        Status = "GitHub에서 새 버전을 확인하고 있습니다.";
        if (requested) Show();
        Changed?.Invoke();
        try
        {
            var release = await Task.Run(() => client.CheckAsync(lifetime.Token));
            if (disposed) return;
            var kind = release.Offer(Current, Environment.OSVersion.Version.Build, preferences.Skipped, manual);
            if (release != Release) Discard();
            Release = kind == UpdateKind.None ? null : release;
            Required = kind == UpdateKind.Required;
            notify = Required;
            Status = Ready ? VerifiedMessage : Release != null ? "다운로드 후 설치 여부를 선택할 수 있습니다."
                : release.Number > Current && Environment.OSVersion.Version.Build < release.MinimumBuild
                    ? $"새 버전은 Windows 빌드 {release.MinimumBuild} 이상이 필요합니다."
                : release.Number.Revision == preferences.Skipped && release.Number > Current ? "건너뛴 업데이트가 있습니다."
                : "최신 버전입니다.";
        }
        catch (OperationCanceledException) when (disposed) { return; }
        catch (Exception e) { Status = Failure(e); }
        finally
        {
            if (!disposed)
            {
                var now = DateTimeOffset.UtcNow;
                schedule.Finish(now);
                Save(preferences with { LastCheck = now });
                Changed?.Invoke();
                if (notify) Show();
            }
        }
    }

    private static string Failure(Exception e) => e switch
    {
        HttpRequestException { StatusCode: System.Net.HttpStatusCode.NotFound } => "게시된 업데이트 파일이 없습니다. 나중에 다시 확인해 주세요.",
        HttpRequestException => "GitHub에 연결할 수 없습니다. 네트워크를 확인하고 다시 시도해 주세요.",
        OperationCanceledException => "요청 시간이 초과되었습니다. 다시 시도해 주세요.",
        IOException or UnauthorizedAccessException => "업데이트 파일을 저장하거나 열 수 없습니다. 저장 공간과 권한을 확인해 주세요.",
        _ => "업데이트 정보 또는 설치기 검증에 실패했습니다. 다시 시도해 주세요."
    };

    internal void Skip()
    {
        if (Required || Release == null || Checking || Downloading || installing) return;
        Save(preferences with { Skipped = Release.Number.Revision });
        Discard();
        Release = null;
        Status = "이 빌드를 건너뛰었습니다. 수동으로 다시 확인할 수 있습니다.";
        Changed?.Invoke();
        window?.Close();
    }

    private const string VerifiedMessage = "검증을 마쳤습니다. 설치 마법사 마지막 화면에서 MonglePet 실행을 선택해 주세요.";

    internal void Cancel() => download?.Cancel();

    internal async Task DownloadAsync()
    {
        if (disposed || Release is not { } release || Checking || Downloading || Ready || installing) return;
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        download = operation;
        Percent = 0;
        Status = "설치기를 다운로드하고 검증하고 있습니다.";
        Changed?.Invoke();
        var progress = new Progress<double>(value =>
        {
            if (operation != download || disposed) return;
            Percent = value;
            Changed?.Invoke();
        });
        try
        {
            string path = await Task.Run(() => client.DownloadAsync(release, root, progress, operation.Token));
            if (operation.IsCancellationRequested)
            {
                PreviewClient.Delete(path);
                operation.Token.ThrowIfCancellationRequested();
            }
            verified = path;
            Status = VerifiedMessage;
        }
        catch (OperationCanceledException) when (disposed) { return; }
        catch (OperationCanceledException) when (operation.IsCancellationRequested) { Status = "다운로드를 취소했습니다."; }
        catch (Exception e) { Status = Failure(e); }
        finally
        {
            download = null;
            if (!disposed) Changed?.Invoke();
        }
    }

    internal async Task InstallAsync()
    {
        if (disposed || installing || Checking || verified is not { } path || Release is not { } release) return;
        installing = true;
        Status = "설치기를 다시 확인하고 있습니다.";
        Changed?.Invoke();
        try
        {
            File.WriteAllText(path + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n");
            using (var input = await PreviewClient.OpenVerifiedAsync(path, release, lifetime.Token))
            {
                if (disposed || window == null) return;
                if (!canInstall())
                {
                    Status = "편집 내용을 적용하거나 되돌리고 가져오기·내보내기와 설정 저장을 마친 뒤 다시 시도해 주세요.";
                    return;
                }
                using var installer = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })
                    ?? throw new InvalidOperationException();
                Status = "설치 마법사의 안내를 따라 주세요. 설치를 취소하면 현재 앱을 계속 사용할 수 있습니다.";
                Changed?.Invoke();
                await installer.WaitForExitAsync(lifetime.Token);
                Status = "설치기가 닫혔습니다. 다시 설치할 수 있습니다.";
            }
        }
        catch (OperationCanceledException) when (disposed)
        {
            // Inno requests normal shutdown before replacing the running app.
            // The next process cleans up the installer after the handoff.
            return;
        }
        catch (System.ComponentModel.Win32Exception) { Status = "설치기 실행이 취소되었거나 Windows에서 차단했습니다."; }
        catch (Exception e)
        {
            Discard();
            Status = Failure(e);
        }
        finally
        {
            installing = false;
            if (!disposed) Changed?.Invoke();
        }
    }

    private void Discard()
    {
        PreviewClient.Delete(verified);
        verified = null;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        timer.Stop();
        lifetime.Cancel();
        window?.Close();
        client.Dispose();
        if (!installing) Discard();
        lifetime.Dispose();
    }
}
