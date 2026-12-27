using System.Net;
using System.Net.Sockets;
using System.Text;
using SideMic.App.Audio;
using SideMic.App.Bridge;
using SideMic.App.Models;
using SideMic.App.SystemIntegration;
using Xunit;

namespace SideMic.Tests;

public class HardeningTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"SideMic_Hardening_{Guid.NewGuid():N}");

    public HardeningTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    [Fact]
    public void ConfigStore_CorruptLibrary_CreatesBackupBeforeReturningDefault()
    {
        var store = new ConfigStore(_dir);
        File.WriteAllText(store.LibraryPath, "{not valid json");

        var loaded = store.LoadLibrary();
        Assert.NotEmpty(loaded.Categories);

        var backups = Directory.GetFiles(_dir, "library.corrupt.*.json");
        Assert.Single(backups);
        Assert.Equal("{not valid json", File.ReadAllText(backups[0]));
    }

    [Fact]
    public async Task RemoteControlServer_SlowRpcOutlivesIoTimeout()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();

        using var server = new RemoteControlServer(
            async (_, _) =>
            {
                await Task.Delay(350);
                return "{\"ok\":true,\"result\":\"slow-ok\"}";
            },
            ioTimeout: TimeSpan.FromMilliseconds(150),
            rpcTimeout: TimeSpan.FromSeconds(5));
        server.Start(port, "secret123");

        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/rpc")
        {
            Content = new StringContent("{\"method\":\"tts.speak\"}", Encoding.UTF8, "application/json")
        };
        req.Headers.Add("X-SideMic-Key", "secret123");

        var res = await http.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("slow-ok", await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public void DetectModel_FindsEspeakNgDataWhenPresent()
    {
        var noEspeak = Path.Combine(_dir, "plain");
        Directory.CreateDirectory(noEspeak);
        File.WriteAllText(Path.Combine(noEspeak, "model.onnx"), "x");
        File.WriteAllText(Path.Combine(noEspeak, "tokens.txt"), "x");

        var specPlain = NeuralTts.DetectModel(noEspeak);
        Assert.Null(specPlain.DataDir);

        var withEspeak = Path.Combine(_dir, "piper");
        Directory.CreateDirectory(Path.Combine(withEspeak, "espeak-ng-data"));
        File.WriteAllText(Path.Combine(withEspeak, "model.onnx"), "x");
        File.WriteAllText(Path.Combine(withEspeak, "tokens.txt"), "x");

        var specPiper = NeuralTts.DetectModel(withEspeak);
        Assert.Equal(Path.Combine(withEspeak, "espeak-ng-data"), specPiper.DataDir);
    }

    [Fact]

    [Trait("Category", "AudioHardware")]
    public void AudioEngineAndMicProvider_SurfaceMissingDeviceErrorSafely()
    {
        using var devices = new AudioDeviceService();
        var decoder = new AudioClipDecoder(Path.Combine(_dir, "cache"));
        using var engine = new AudioEngine(devices, decoder);

        var initial = engine.GetStatus();
        Assert.Null(initial.VirtualOutError);
        Assert.Null(initial.MonitorError);
        Assert.Null(initial.MicError);

        engine.ApplySettings(new AppSettings
        {
            ManualRenderMode = true,
            TargetVirtualRenderId = "__missing_render_device__",
            MicPassthroughEnabled = false,
            MonitorEnabled = false
        });
        engine.ReconfigureDevices();

        var afterMissing = engine.GetStatus();
        Assert.False(afterMissing.VirtualOutActive);
        Assert.False(string.IsNullOrWhiteSpace(afterMissing.VirtualOutError));

        using var mic = new MicPassthroughProvider();
        mic.SetCaptureDevice(null);
        Assert.Null(mic.LastError);
    }

    [Fact]
    public void ExpandDroppedPaths_ExpandsDirectoriesAndIgnoresMissing()
    {
        var sub = Path.Combine(_dir, "drop", "nested");
        Directory.CreateDirectory(sub);
        var f1 = Path.Combine(_dir, "drop", "a.wav");
        var f2 = Path.Combine(sub, "b.mp3");
        File.WriteAllText(f1, "a");
        File.WriteAllText(f2, "b");

        var missing = Path.Combine(_dir, "nope.wav");
        var expanded = WebBridgeHandler.ExpandDroppedPaths([Path.Combine(_dir, "drop"), f1, missing]);

        Assert.Equal(2, expanded.Count);
        Assert.Contains(f1, expanded);
        Assert.Contains(f2, expanded);
        Assert.DoesNotContain(missing, expanded);
    }
}
