using System.IO.Compression;
using SideMic.App.Audio;
using SideMic.App.SystemIntegration;
using Xunit;

namespace SideMic.Tests;

public sealed class FfmpegInstallerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"SideMic_FfmpegTest_{Guid.NewGuid():N}");

    public FfmpegInstallerTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
        }
        catch
        {
        }
    }

    [Fact]
    public void ParseSha256FromChecksums_MatchesExactAndStarFormats()
    {
        const string hashA = "ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789";
        const string hashB = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
        string text = $"""
            {hashA}  ffmpeg-master-latest-win64-lgpl.zip
            {hashB} *other-build.zip
            """;

        Assert.Equal(hashA.ToLowerInvariant(), FfmpegInstaller.ParseSha256FromChecksums(text, "ffmpeg-master-latest-win64-lgpl.zip"));
        Assert.Equal(hashB, FfmpegInstaller.ParseSha256FromChecksums(text, "other-build.zip"));
        Assert.Null(FfmpegInstaller.ParseSha256FromChecksums(text, "missing.zip"));
    }

    [Fact]
    public void ExtractFfmpegFromZip_ExtractsNestedBinary()
    {
        string zipPath = Path.Combine(_dir, "ffmpeg.zip");
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            var entry = zip.CreateEntry("ffmpeg-master-latest-win64-lgpl/bin/ffmpeg.exe");
            using var writer = new StreamWriter(entry.Open());
            writer.Write("dummy-ffmpeg-binary");
        }

        string targetExe = Path.Combine(_dir, "tools", "ffmpeg.exe");
        FfmpegInstaller.ExtractFfmpegFromZip(zipPath, targetExe);

        Assert.True(File.Exists(targetExe));
        Assert.Equal("dummy-ffmpeg-binary", File.ReadAllText(targetExe));
        Assert.Equal(targetExe, AudioClipDecoder.FindFfmpegPath(_dir));
    }

    [Fact]
    public void ExtractFfmpegFromZip_ThrowsWhenMissingExecutable()
    {
        string zipPath = Path.Combine(_dir, "empty.zip");
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            var entry = zip.CreateEntry("README.txt");
            using var writer = new StreamWriter(entry.Open());
            writer.Write("no exe here");
        }

        string targetExe = Path.Combine(_dir, "tools", "ffmpeg.exe");
        Assert.Throws<InvalidDataException>(() => FfmpegInstaller.ExtractFfmpegFromZip(zipPath, targetExe));
    }
}
