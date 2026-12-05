using System.Net;
using System.Net.Sockets;
using System.Text;
using VoxDeck.App.Models;
using VoxDeck.App.SystemIntegration;
using Xunit;

namespace VoxDeck.Tests;

public class Batch2Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"VoxDeck_Batch2_{Guid.NewGuid():N}");

    public Batch2Tests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    [Fact]
    public void NeuralTts_ResolveDownloadUrl_SupportsDirectPrefixAndTemplate()
    {
        const string origin = "https://github.com/k2-fsa/sherpa-onnx/releases/download/v1/file.tar.bz2";

        Assert.Equal(origin, NeuralTts.ResolveDownloadUrl(origin, ""));
        Assert.Equal(origin, NeuralTts.ResolveDownloadUrl(origin, "   "));
        Assert.Equal("https://gh-proxy.com/" + origin, NeuralTts.ResolveDownloadUrl(origin, "https://gh-proxy.com"));
        Assert.Equal("https://gh-proxy.com/" + origin, NeuralTts.ResolveDownloadUrl(origin, "https://gh-proxy.com/"));
        Assert.Equal("https://mirror.example.com/get?u=" + origin,
            NeuralTts.ResolveDownloadUrl(origin, "https://mirror.example.com/get?u={url}"));

        Assert.Throws<ArgumentException>(() => NeuralTts.ResolveDownloadUrl(origin, "ftp://bad-scheme.example/"));
        Assert.Throws<ArgumentException>(() => NeuralTts.ResolveDownloadUrl(origin, "not-a-url"));
    }

    [Fact]
    public async Task NeuralTts_DownloadResumableAsync_ResumesWithHttpRange206()
    {
        var fullPayload = Enumerable.Range(0, 4096).Select(i => (byte)(i % 251)).ToArray();
        int split = 1500;
        var partPath = Path.Combine(_dir, "pack.tar.bz2.part");
        await File.WriteAllBytesAsync(partPath, fullPayload[..split]);

        string? capturedRangeHeader = null;
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var serverTask = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            await using var stream = client.GetStream();
            var buf = new byte[4096];
            int n = await stream.ReadAsync(buf);
            var reqText = Encoding.ASCII.GetString(buf, 0, n);
            foreach (var line in reqText.Split("\r\n"))
            {
                if (line.StartsWith("Range:", StringComparison.OrdinalIgnoreCase))
                    capturedRangeHeader = line.Trim();
            }

            var tail = fullPayload[split..];
            var headers =
                $"HTTP/1.1 206 Partial Content\r\n" +
                $"Content-Type: application/octet-stream\r\n" +
                $"Content-Length: {tail.Length}\r\n" +
                $"Content-Range: bytes {split}-{fullPayload.Length - 1}/{fullPayload.Length}\r\n" +
                $"Connection: close\r\n\r\n";
            var headerBytes = Encoding.ASCII.GetBytes(headers);
            await stream.WriteAsync(headerBytes);
            await stream.WriteAsync(tail);
            await stream.FlushAsync();
        });

        try
        {
            await NeuralTts.DownloadResumableAsync(
                $"http://127.0.0.1:{port}/pack.tar.bz2",
                partPath,
                fullPayload.Length,
                null,
                CancellationToken.None);
            await serverTask;
        }
        finally
        {
            listener.Stop();
        }

        Assert.Equal($"Range: bytes={split}-", capturedRangeHeader);
        Assert.Equal(fullPayload, await File.ReadAllBytesAsync(partPath));
    }

    [Fact]
    public void BackendText_Pick_ReturnsLocalizedStrings()
    {
        Assert.Equal("中文", BackendText.Pick(false, "中文", "English"));
        Assert.Equal("English", BackendText.Pick(true, "中文", "English"));
    }

    [Theory]
    [InlineData("MouseMiddle", 0x04)]
    [InlineData("Ctrl+MouseMiddle", 0x04)]
    [InlineData("MouseX1", 0x05)]
    [InlineData("MouseX2", 0x06)]
    public void GlobalHotkeyService_TryParseVkFromKeyName_SupportsMouseMiddle(string hotkey, int expectedVk)
    {
        Assert.Equal(expectedVk, GlobalHotkeyService.TryParseVkFromKeyName(hotkey));
    }

    [Fact]
    public void AppSettings_Batch2Defaults_AreBackwardsCompatible()
    {
        var defaults = new AppSettings();
        Assert.Equal(-38f, defaults.DuckingThresholdDb);
        Assert.Equal(string.Empty, defaults.TtsDownloadMirror);

        var loaded = ConfigStore.DeserializeSettings("{}")!;
        Assert.Equal(-38f, loaded.DuckingThresholdDb);
        Assert.Equal(string.Empty, loaded.TtsDownloadMirror);
    }
}
