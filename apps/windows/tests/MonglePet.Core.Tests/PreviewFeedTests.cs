using System.Security.Cryptography;
using System.Text.Json;
using MonglePet.Core.Updates;

namespace MonglePet.Core.Tests;

public sealed class PreviewFeedTests
{
    private static readonly PreviewRelease Release = new(1, "windows", "preview", "x64",
        "1.10.0.27", 26200, 26, "windows-v1.10.0-preview.1",
        "MonglePet-Windows-1.10.0.27-x64-Setup.exe", 100, new string('A', 64), "변경 내용");

    [Theory]
    [InlineData("1.9.0.25", 26200, 27, false, UpdateKind.Required)]
    [InlineData("1.10.0.26", 26200, 0, false, UpdateKind.Recommended)]
    [InlineData("1.10.0.26", 26200, 27, false, UpdateKind.None)]
    [InlineData("1.10.0.26", 26200, 27, true, UpdateKind.Recommended)]
    [InlineData("1.10.0.26", 26100, 0, true, UpdateKind.None)]
    [InlineData("1.10.0.27", 26200, 0, true, UpdateKind.None)]
    [InlineData("1.11.0.25", 26200, 0, true, UpdateKind.None)]
    [InlineData("1.9.0.28", 26200, 0, true, UpdateKind.None)]
    public void Offers(string version, int os, int skipped, bool manual, UpdateKind expected) =>
        Assert.Equal(expected, Release.Offer(new(version), os, skipped, manual));

    [Fact]
    public void EnforcesInheritance()
    {
        var previous = Release with { Version = "1.10.0.26" };
        previous.ValidateSuccessor(null);
        Release.ValidateSuccessor(previous);
        Assert.Throws<InvalidDataException>(() => Release.ValidateSuccessor(null));
        Assert.Throws<InvalidDataException>(() => Release.ValidateSuccessor(Release));
        Assert.Throws<InvalidDataException>(() => (Release with { MinimumRequiredAppBuild = 0 }).ValidateSuccessor(previous));
        Assert.Throws<InvalidDataException>(() => Release.ValidateSuccessor(previous with { MinimumRequiredAppBuild = 25 }));
    }

    [Fact]
    public void SignedOriginalBytesAndStrictFields()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        string pin = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
        byte[] bytes = PreviewFeed.Sign(Release, key);
        Assert.Equal(Release, PreviewFeed.Verify(bytes, pin));
        Assert.Throws<CryptographicException>(() => PreviewFeed.Verify(bytes));
        foreach (var invalid in new[] {
            Release with { Channel = "stable" }, Release with { Platform = "macos" }, Release with { Architecture = "arm64" },
            Release with { Schema = 2 }, Release with { Version = "1.10.0" }, Release with { Tag = "windows-v1.11.0-preview.1" },
            Release with { File = "../setup.exe" }, Release with { MinimumRequiredAppBuild = -1 },
            Release with { MinimumRequiredAppBuild = 28 }, Release with { Bytes = 0 }, Release with { Sha256 = "abcd" } })
            Assert.Throws<InvalidDataException>(() => PreviewFeed.Verify(PreviewFeed.Sign(invalid, key), pin));

        var fields = JsonSerializer.Deserialize<Dictionary<string, byte[]>>(bytes)!;
        var values = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(fields["payload"])!;
        Assert.True(values.Remove("minimumRequiredAppBuild"));
        fields["payload"] = JsonSerializer.SerializeToUtf8Bytes(values);
        Assert.Throws<CryptographicException>(() => PreviewFeed.Verify(JsonSerializer.SerializeToUtf8Bytes(fields), pin));
        fields["signature"] = key.SignData(fields["payload"], HashAlgorithmName.SHA256);
        Assert.Throws<JsonException>(() => PreviewFeed.Verify(JsonSerializer.SerializeToUtf8Bytes(fields), pin));
    }

    [Fact]
    public void StartupManualSingleFlightAndResume()
    {
        var clock = new UpdateSchedule();
        var now = DateTimeOffset.UtcNow;
        Assert.True(clock.TryStart(now, false));
        Assert.False(clock.TryStart(now, true));
        clock.Finish(now.AddSeconds(20));
        Assert.False(clock.TryStart(now.AddDays(1), false));
        Assert.True(clock.TryStart(now.AddDays(1).AddSeconds(20), false));
        clock.Finish(now.AddDays(1).AddSeconds(30));
        Assert.True(clock.TryStart(now.AddDays(5), false));
        clock.Finish(now.AddDays(5));
        Assert.False(clock.TryStart(now.AddDays(5), false));
        Assert.True(clock.TryStart(now.AddDays(5), true));
        Assert.True(new UpdateSchedule().TryStart(now.AddDays(5), false));
    }
}
