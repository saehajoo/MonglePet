using System.Diagnostics;
using System.Security.Cryptography;
using MonglePet.Core.Updates;

// Run from the repository root. Never sign with the GitHub Actions token or the macOS key.
if (args is ["check-key"])
{
    using var signer = OpenSigningKey();
    byte[] challenge = RandomNumberGenerator.GetBytes(32);
    byte[] signature = signer.SignData(challenge, HashAlgorithmName.SHA256);
    using var verifier = ECDsa.Create();
    verifier.ImportSubjectPublicKeyInfo(Convert.FromBase64String(PreviewFeed.PublicKey), out _);
    if (!verifier.VerifyData(challenge, signature, HashAlgorithmName.SHA256))
        throw new CryptographicException("서명 시험 실패");
    Console.WriteLine("Windows CNG signing key verified. Public SPKI SHA-256 " +
        Convert.ToHexString(SHA256.HashData(verifier.ExportSubjectPublicKeyInfo())));
    return 0;
}
if (args is not ["sign", _, _, _, _, "required" or "recommended"] and not ["verify", _, _])
{
    Console.Error.WriteLine("check-key\nsign <tag> <asset-dir> <version> <notes.txt> required|recommended\nverify <tag> <asset-dir>");
    return 2;
}
string tag = args[1], directory = Path.GetFullPath(args[2]);
const string published = "updates/windows/latest.json";
var previous = File.Exists(published) ? PreviewFeed.Verify(File.ReadAllBytes(published)) : null;
var path = Path.Combine(directory, "latest.json");
byte[] feed;
if (args[0] == "sign")
{
    if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
    var version = Version.Parse(args[3]);
    string name = $"MonglePet-Windows-{version}-x64-Setup.exe";
    string installer = Path.Combine(directory, name);
    var info = FileVersionInfo.GetVersionInfo(installer);
    if (new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart, info.FilePrivatePart) != version)
        throw new InvalidDataException("설치기 버전 불일치");
    using var stream = File.OpenRead(installer);
    var next = new PreviewRelease(1, "windows", "preview", "x64", version.ToString(), 26200,
        args[5] == "required" ? version.Revision : previous?.MinimumRequiredAppBuild ?? 0,
        tag, name, stream.Length, Convert.ToHexString(SHA256.HashData(stream)), File.ReadAllText(args[4]).Trim());
    next.ValidateSuccessor(previous);
    using var signer = OpenSigningKey();
    feed = PreviewFeed.Sign(next, signer);
}
else
{
    feed = File.ReadAllBytes(path);
}
var release = PreviewFeed.Verify(feed);
release.ValidateSuccessor(previous);
if (release.Tag != tag) throw new InvalidDataException("태그 불일치");
using var asset = File.OpenRead(Path.Combine(directory, release.File));
if (release.Bytes != asset.Length || !CryptographicOperations.FixedTimeEquals(
    Convert.FromHexString(release.Sha256), SHA256.HashData(asset)))
    throw new InvalidDataException("설치기 크기 또는 해시 불일치");
if (args[0] == "sign")
{
    using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
    output.Write(feed);
}
Console.WriteLine($"{tag} {release.Version} minimumRequiredAppBuild={release.MinimumRequiredAppBuild} {release.Sha256}");
return 0;

static ECDsa OpenSigningKey()
{
    if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
    const string name = "MonglePet.Windows.Preview.Feed.v1";
    if (!CngKey.Exists(name))
        throw new CryptographicException("기존 Windows 서명 키를 찾을 수 없습니다. 배포 계정을 확인하세요.");
    using var key = CngKey.Open(name);
    if (key.IsMachineKey || key.ExportPolicy != CngExportPolicies.None ||
        key.KeyUsage != CngKeyUsages.Signing || key.Algorithm != CngAlgorithm.ECDsaP256)
        throw new CryptographicException("Windows 서명 키 정책 불일치");
    var signer = new ECDsaCng(key);
    if (Convert.ToBase64String(signer.ExportSubjectPublicKeyInfo()) == PreviewFeed.PublicKey) return signer;
    signer.Dispose();
    throw new CryptographicException("앱에 고정된 Windows 공개 키와 일치하지 않습니다.");
}
