using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;
using SideMic.App.Models;
using SideMic.App.SystemIntegration;
using Xunit;

namespace SideMic.Tests;

public class SoundPackTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"SideMic_PackTest_{Guid.NewGuid():N}");

    public SoundPackTests() => Directory.CreateDirectory(_dir);
    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    private string MakeFile(string name, int bytes = 64)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, Enumerable.Range(0, bytes).Select(i => (byte)i).ToArray());
        return path;
    }

    [Fact]
    public void ExportThenImport_KeepsSoundSettings_DropsPersonalOnes()
    {
        var cat = new Category { Name = "梗", Color = "#D45DB0", Icon = "laugh", Hotkey = "F9" };
        var clips = new[]
        {
            new SoundClip { Name = "a/b:c", FilePath = MakeFile("a.wav"), TrimStartSec = 0.5, TrimEndSec = 2, Speed = 1.25,
                            PlayMode = PlayMode.Restart, Hotkey = "F1", Favorite = true, PlayCount = 9 },
            new SoundClip { Name = "gone", FilePath = Path.Combine(_dir, "missing.mp3") }
        };
        string pack = Path.Combine(_dir, "梗.voxpack");

        var export = SoundPack.Export(pack, cat, clips, "1.6.0");
        Assert.Equal(1, export.Exported);
        Assert.Equal(1, export.Skipped);

        var result = SoundPack.Import(pack, Path.Combine(_dir, "packs"), ["梗"]);
        Assert.Equal("梗 (2)", result.Category.Name);
        Assert.Equal("laugh", result.Category.Icon);
        Assert.Equal("#D45DB0", result.Category.Color);
        Assert.Equal(string.Empty, result.Category.Hotkey);

        var clip = Assert.Single(result.Clips);
        Assert.Equal("a/b:c", clip.Name);
        Assert.Equal(result.Category.Id, clip.CategoryId);
        Assert.Equal(0.5, clip.TrimStartSec);
        Assert.Equal(1.25, clip.Speed);
        Assert.Equal(PlayMode.Restart, clip.PlayMode);
        Assert.Equal(string.Empty, clip.Hotkey);
        Assert.False(clip.Favorite);
        Assert.Equal(0, clip.PlayCount);
        Assert.True(File.Exists(clip.FilePath));
        Assert.StartsWith(Path.GetFullPath(Path.Combine(_dir, "packs")), clip.FilePath);
    }

    [Fact]
    public void Import_IgnoresPathsAndNonAudioFromTheArchive()
    {
        string pack = Path.Combine(_dir, "evil.voxpack");
        using (var zip = ZipFile.Open(pack, ZipArchiveMode.Create))
        {
            zip.CreateEntry("../../escape.wav").Open().Dispose();
            zip.CreateEntry("sounds/run.exe").Open().Dispose();
            using (var ok = new StreamWriter(zip.CreateEntry("sounds/ok.wav").Open())) ok.Write("RIFF");
            using var manifest = new StreamWriter(zip.CreateEntry("pack.json").Open());
            manifest.Write("""
                {"format":"sidemic-pack","version":1,"name":"..\\..\\x","sounds":[
                  {"file":"../../escape.wav","name":"..\\..\\up"},
                  {"file":"sounds/run.exe","name":"exe"},
                  {"file":"sounds/ok.wav","name":"..\\..\\ok"}]}
                """);
        }

        string packs = Path.Combine(_dir, "packs");
        var result = SoundPack.Import(pack, packs, []);

        string root = Path.GetFullPath(packs);
        Assert.All(result.Clips, c => Assert.StartsWith(root, Path.GetFullPath(c.FilePath)));
        Assert.Equal(2, result.Clips.Count); // escape.wav's path is ignored; its data lands safely inside
        Assert.Equal(1, result.Skipped);     // the .exe
        Assert.False(File.Exists(Path.Combine(_dir, "escape.wav")));
    }

    [Fact]
    public void Import_RejectsOtherZips()
    {
        string zipPath = Path.Combine(_dir, "plain.voxpack");
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create)) zip.CreateEntry("readme.txt");
        Assert.Throws<InvalidDataException>(() => SoundPack.Import(zipPath, Path.Combine(_dir, "packs"), []));
    }

    private string MakePack(string fileName, string format)
    {
        string pack = Path.Combine(_dir, fileName);
        using (var zip = ZipFile.Open(pack, ZipArchiveMode.Create))
        {
            using (var wav = new StreamWriter(zip.CreateEntry("sounds/ok.wav").Open())) wav.Write("RIFF");
            using var manifest = new StreamWriter(zip.CreateEntry("pack.json").Open());
            manifest.Write($$"""{"format":"{{format}}","version":1,"name":"包","sounds":[{"file":"sounds/ok.wav","name":"ok"}]}""");
        }
        return pack;
    }

    [Theory]
    [InlineData("sidemic-pack")]
    [InlineData("voxdeck-pack")] // exported before the rename
    public void Import_AcceptsTheCurrentFormatAndTheOneBeforeTheRename(string format)
    {
        var result = SoundPack.Import(MakePack($"{format}.voxpack", format), Path.Combine(_dir, "packs"), []);
        var clip = Assert.Single(result.Clips);
        Assert.Equal("ok", clip.Name);
        Assert.True(File.Exists(clip.FilePath));
    }

    [Fact]
    public void Import_RejectsAnUnknownFormat()
    {
        string pack = MakePack("other.voxpack", "something-else");
        Assert.Throws<InvalidDataException>(() => SoundPack.Import(pack, Path.Combine(_dir, "packs"), []));
    }

    [Fact]
    public void Export_PreservesEffectiveIcon_AndImport_FallsBackOnUnknownIcon()
    {
        var cat = new Category { Id = "bgm", Name = "BGM" };
        var clips = new[] { new SoundClip { Name = "loop", FilePath = MakeFile("loop.wav") } };
        string pack = Path.Combine(_dir, "bgm.voxpack");

        SoundPack.Export(pack, cat, clips, "1.6.0");
        var imported = SoundPack.Import(pack, Path.Combine(_dir, "packs1"), []);
        Assert.Equal("music", imported.Category.Icon);
        Assert.Equal("#8B7CF6", imported.Category.Color);

        string unknownPack = Path.Combine(_dir, "unknown-icon.voxpack");
        using (var zip = ZipFile.Open(unknownPack, ZipArchiveMode.Create))
        {
            using (var wav = new StreamWriter(zip.CreateEntry("sounds/ok.wav").Open())) wav.Write("RIFF");
            using var manifest = new StreamWriter(zip.CreateEntry("pack.json").Open());
            manifest.Write("""{"format":"sidemic-pack","version":1,"name":"Unknown","icon":"does-not-exist","sounds":[{"file":"sounds/ok.wav","name":"ok"}]}""");
        }
        var fallback = SoundPack.Import(unknownPack, Path.Combine(_dir, "packs2"), []);
        Assert.Equal(string.Empty, fallback.Category.Icon);
        Assert.Equal(ClipColors.IconColors["folder"], fallback.Category.Color);
    }
}

public class RemoteControlServerTests
{
    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    [Fact]
    public async Task Rpc_RequiresTheKey()
    {
        int port = FreePort();
        RemoteCaller? lastCaller = null;
        using var server = new RemoteControlServer((body, caller) =>
        {
            lastCaller = caller;
            return Task.FromResult("{\"ok\":true,\"echo\":" + body + "}");
        });
        server.Start(port, "secret123");
        Assert.True(server.Running);

        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };

        var noKey = await http.PostAsync("/api/rpc", new StringContent("{}", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.Forbidden, noKey.StatusCode);

        var wrong = new HttpRequestMessage(HttpMethod.Post, "/api/rpc") { Content = new StringContent("{}") };
        wrong.Headers.Add("X-SideMic-Key", "nope");
        Assert.Equal(HttpStatusCode.Forbidden, (await http.SendAsync(wrong)).StatusCode);

        var right = new HttpRequestMessage(HttpMethod.Post, "/api/rpc") { Content = new StringContent("{\"method\":\"x\"}") };
        right.Headers.Add("X-SideMic-Key", "secret123");
        right.Headers.Add("X-SideMic-Device", "0123456789abcdef0123456789abcdef");
        right.Headers.Add("X-SideMic-Device-Name", Uri.EscapeDataString("我的 iPhone"));
        var ok = await http.SendAsync(right);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Contains("\"method\":\"x\"", await ok.Content.ReadAsStringAsync());
        Assert.Equal("0123456789abcdef0123456789abcdef", lastCaller?.DeviceId);
        Assert.Equal("我的 iPhone", lastCaller?.Name);
        Assert.Equal("127.0.0.1", lastCaller?.Ip);

        Assert.Equal(HttpStatusCode.Forbidden, (await http.GetAsync("/?k=wrong")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/assets/../secret")).StatusCode);
    }

    [Fact]
    public async Task Rpc_AcceptsTheHeadersAPageFromBeforeTheRenameStillSends()
    {
        int port = FreePort();
        RemoteCaller? lastCaller = null;
        using var server = new RemoteControlServer((body, caller) =>
        {
            lastCaller = caller;
            return Task.FromResult("{\"ok\":true}");
        });
        server.Start(port, "secret123");

        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/rpc") { Content = new StringContent("{}") };
        req.Headers.Add("X-VoxDeck-Key", "secret123");
        req.Headers.Add("X-VoxDeck-Device", "0123456789abcdef0123456789abcdef");
        req.Headers.Add("X-VoxDeck-Device-Name", Uri.EscapeDataString("我的 iPhone"));

        Assert.Equal(HttpStatusCode.OK, (await http.SendAsync(req)).StatusCode);
        Assert.Equal("0123456789abcdef0123456789abcdef", lastCaller?.DeviceId);
        Assert.Equal("我的 iPhone", lastCaller?.Name);
    }
}
