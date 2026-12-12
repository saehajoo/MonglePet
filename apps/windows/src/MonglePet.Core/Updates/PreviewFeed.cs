using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace MonglePet.Core.Updates;

public enum UpdateKind { None, Recommended, Required }

public sealed record PreviewRelease(
    int Schema, string Platform, string Channel, string Architecture, string Version,
    int MinimumBuild, int MinimumRequiredAppBuild, string Tag, string File,
    long Bytes, string Sha256, string Notes)
{
    [JsonIgnore] public Version Number => System.Version.Parse(Version);
    [JsonIgnore] public Uri Installer => new($"https://github.com/saehajoo/MonglePet/releases/download/{Tag}/{File}");

    public UpdateKind Offer(Version installed, int osBuild, int skipped, bool manual)
    {
        if (osBuild < MinimumBuild || Number <= installed || Number.Revision <= installed.Revision)
            return UpdateKind.None;
        if (installed.Revision < MinimumRequiredAppBuild)
            return UpdateKind.Required;
        return !manual && skipped == Number.Revision ? UpdateKind.None : UpdateKind.Recommended;
    }

    public void ValidateSuccessor(PreviewRelease? previous)
    {
        if ((previous != null && (Number <= previous.Number || Number.Revision <= previous.Number.Revision))
            || (MinimumRequiredAppBuild != (previous?.MinimumRequiredAppBuild ?? 0)
                && MinimumRequiredAppBuild != Number.Revision))
            throw new InvalidDataException("버전 순서 또는 필수 빌드 상속 오류");
    }
}

public static class PreviewFeed
{
    public const int MaxFeedBytes = 65536;
    public const long MaxInstallerBytes = 256L * 1024 * 1024;
    public const string PublicKey = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEizDnhwb7Wkwj5sEzNNMG596HJoFE76VQQKN63iGQRsPiu0FE0R2M0AFAf2oXJeB38mLFYfwIw6VSMhm59S/2Pg==";
    public static readonly Uri Address = new("https://raw.githubusercontent.com/saehajoo/MonglePet/main/updates/windows/latest.json");
    private sealed record Envelope(byte[] Payload, byte[] Signature);
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false,
        MaxDepth = 4
    };

    public static byte[] Sign(PreviewRelease release, ECDsa key)
    {
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(release, Options);
        byte[] signature = key.SignData(payload, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return JsonSerializer.SerializeToUtf8Bytes(new Envelope(payload, signature), Options);
    }

    public static PreviewRelease Verify(byte[] json, string publicKey = PublicKey)
    {
        if (json.Length > MaxFeedBytes) throw new InvalidDataException();
        var envelope = JsonSerializer.Deserialize<Envelope>(json, Options) ?? throw new InvalidDataException();
        using var key = ECDsa.Create();
        key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKey), out _);
        if (envelope.Signature.Length != 64 ||
            !key.VerifyData(envelope.Payload, envelope.Signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
            throw new CryptographicException("업데이트 서명을 확인할 수 없습니다.");

        var r = JsonSerializer.Deserialize<PreviewRelease>(envelope.Payload, Options) ?? throw new InvalidDataException();
        if (r.Schema != 1 || r.Platform != "windows" || r.Channel != "preview" || r.Architecture != "x64"
            || !Version.TryParse(r.Version, out var v) || v.Revision <= 0 || v.ToString() != r.Version
            || Math.Max(Math.Max(v.Major, v.Minor), Math.Max(v.Build, v.Revision)) > 65535
            || r.MinimumBuild < 26200 || r.MinimumRequiredAppBuild < 0 || r.MinimumRequiredAppBuild > v.Revision
            || !Regex.IsMatch(r.Tag, @"\Awindows-v" + Regex.Escape(v.ToString(3)) + @"-preview\.[1-9][0-9]{0,8}\z")
            || r.File != $"MonglePet-Windows-{v}-x64-Setup.exe"
            || r.Bytes is <= 0 or > MaxInstallerBytes || !Regex.IsMatch(r.Sha256, @"\A[0-9A-Fa-f]{64}\z")
            || string.IsNullOrWhiteSpace(r.Notes) || r.Notes.Length > 6000 || r.Notes.Contains('\0'))
            throw new InvalidDataException("지원하지 않는 업데이트 정보입니다.");
        return r;
    }
}

// A new process always starts due. Never replay missed intervals after sleep.
public sealed class UpdateSchedule
{
    private DateTimeOffset next;
    public bool Busy { get; private set; }
    public bool TryStart(DateTimeOffset now, bool manual)
    {
        if (Busy || (!manual && now < next)) return false;
        return Busy = true;
    }

    public void Finish(DateTimeOffset now)
    {
        Busy = false;
        next = now.AddDays(1);
    }
}
