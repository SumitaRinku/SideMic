using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using VoxDeck.App.SystemIntegration;
using Xunit;

namespace VoxDeck.Tests;

/// <summary>GPT-SoVITS models, against a stand-in for its api_v2.py.</summary>
public class GptSovitsTests
{
    [Theory]
    [InlineData("【开心】今天天气真好.wav", "今天天气真好")]
    [InlineData("[calm] Hello there.wav", "Hello there")]
    [InlineData("就这样吧.mp3", "就这样吧")]
    public void RefTextFromFileName_DropsEmotionTag(string file, string expected) =>
        Assert.Equal(expected, NeuralTts.RefTextFromFileName(Path.Combine("x", file)));

    [Fact]
    public void ErrorText_ReadsApiMessage()
    {
        var body = """{"message": "tts failed", "Exception": "参考音频在3~10秒范围外，请更换！"}"""u8.ToArray();
        Assert.Equal("tts failed：参考音频在3~10秒范围外，请更换！", GptSovitsServer.ErrorText(body, HttpStatusCode.BadRequest));
        Assert.Equal("HTTP 500", GptSovitsServer.ErrorText("oops"u8.ToArray(), HttpStatusCode.InternalServerError));
    }

    [Fact]
    public void IsLocal_OnlyLoopback()
    {
        Assert.True(GptSovitsServer.IsLocal("http://127.0.0.1:9880"));
        Assert.True(GptSovitsServer.IsLocal("http://localhost:9880"));
        Assert.False(GptSovitsServer.IsLocal("http://192.168.1.5:9880"));
    }

    [Fact]
    public void Validate_RequiresTranscriptAndFileTypes()
    {
        string dir = TempDir();
        try
        {
            var r = MakeFiles(dir, 5);
            NeuralTts.ValidateGsvRequest(r);
            Assert.Throws<InvalidDataException>(() => NeuralTts.ValidateGsvRequest(Copy(r, x => x.RefText = " ")));
            Assert.Throws<InvalidDataException>(() => NeuralTts.ValidateGsvRequest(Copy(r, x => x.GptPath = r.SovitsPath)));
            Assert.Throws<InvalidDataException>(() => NeuralTts.ValidateGsvRequest(Copy(r, x => x.RefLang = "fr")));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Guess_FillsFormFromOnePickedFile()
    {
        string dir = TempDir();
        try
        {
            var r = MakeFiles(dir, 5);
            var guess = NeuralTts.GuessGsvFiles(r.GptPath);
            Assert.Equal(r.SovitsPath, guess.SovitsPath);
            Assert.Equal(r.RefAudioPath, guess.RefAudioPath);
            Assert.Equal("我来试一下", guess.RefText);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task Import_ThenSpeak_SetsWeightsOnceAndSendsReference()
    {
        string dir = TempDir();
        using var server = new FakeApi();
        using var neural = new NeuralTts(Path.Combine(dir, "neural"));
        neural.Gsv.Url = server.Url;
        try
        {
            var r = MakeFiles(Path.Combine(dir, "src"), 5);
            neural.StartGsvImport(r);
            var state = await WaitForImport(neural);
            Assert.Null(state.Error);
            Assert.Null(state.Warning);
            Assert.Equal("测试模型", state.Imported);

            var model = Assert.Single(neural.GetCustomModels());
            Assert.Equal("gpt-sovits", model.Kind);
            // Listed even though the bundled engine was never downloaded.
            var voice = Assert.Single(neural.GetVoices());
            Assert.Equal("zh-CN", voice.Language);

            string wav = Path.Combine(dir, "out.wav");
            await neural.SynthesizeToWavAsync(voice.Id, "第二句", 1.2f, wav);
            Assert.True(new FileInfo(wav).Length > 44);

            // The check line loaded the weights; the second line reuses them.
            Assert.Equal(1, server.Count("/set_gpt_weights"));
            Assert.Equal(1, server.Count("/set_sovits_weights"));
            var tts = server.Requests.Where(q => q.Path == "/tts").Last();
            Assert.Equal("第二句", tts.Query["text"]);
            Assert.Equal("我来试一下", tts.Query["prompt_text"]);
            Assert.Equal("zh", tts.Query["prompt_lang"]);
            Assert.Equal("1.2", tts.Query["speed_factor"]);
            Assert.StartsWith(Path.Combine(dir, "neural", "custom"), tts.Query["ref_audio_path"]);
        }
        finally
        {
            neural.Dispose();
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task Import_RefusesReferenceOutsideThreeToTenSeconds()
    {
        string dir = TempDir();
        using var neural = new NeuralTts(Path.Combine(dir, "neural"));
        try
        {
            neural.StartGsvImport(MakeFiles(Path.Combine(dir, "src"), 12));
            var state = await WaitForImport(neural);
            Assert.Contains("3～10 秒", state.Error);
            Assert.Empty(neural.GetCustomModels());
        }
        finally
        {
            neural.Dispose();
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task Import_WithoutServer_KeepsModelWithWarning()
    {
        string dir = TempDir();
        using var neural = new NeuralTts(Path.Combine(dir, "neural"));
        neural.Gsv.Url = $"http://127.0.0.1:{FreePort()}";
        try
        {
            neural.StartGsvImport(MakeFiles(Path.Combine(dir, "src"), 5));
            var state = await WaitForImport(neural);
            Assert.Null(state.Error);
            Assert.NotNull(state.Warning);
            Assert.Single(neural.GetCustomModels());

            var voice = Assert.Single(neural.GetVoices());
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => neural.SynthesizeToWavAsync(voice.Id, "你好", 1f, Path.Combine(dir, "x.wav")));
            Assert.Contains("没有运行", ex.Message);
        }
        finally
        {
            neural.Dispose();
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task ServerError_IsShownInPlainWords()
    {
        string dir = TempDir();
        using var server = new FakeApi { FailTts = true };
        using var neural = new NeuralTts(Path.Combine(dir, "neural"));
        neural.Gsv.Url = server.Url;
        try
        {
            neural.StartGsvImport(MakeFiles(Path.Combine(dir, "src"), 5));
            var state = await WaitForImport(neural);
            Assert.Contains("GPT-SoVITS 合成失败", state.Error);
            Assert.Contains("CUDA out of memory", state.Error);
            Assert.Empty(neural.GetCustomModels());
        }
        finally
        {
            neural.Dispose();
            Directory.Delete(dir, true);
        }
    }

    private static async Task<CustomImportState> WaitForImport(NeuralTts neural)
    {
        for (int i = 0; i < 200; i++)
        {
            var s = neural.GetImportState();
            if (!s.Busy) return s;
            await Task.Delay(50);
        }
        throw new TimeoutException();
    }

    private static string TempDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), "VoxDeck_Gsv_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static GsvImportRequest MakeFiles(string dir, double refSeconds)
    {
        Directory.CreateDirectory(dir);
        string gpt = Path.Combine(dir, "voice-e10.ckpt");
        string sovits = Path.Combine(dir, "voice_e10_s100.pth");
        string audio = Path.Combine(dir, "【平静】我来试一下.wav");
        File.WriteAllBytes(gpt, new byte[1000]);
        File.WriteAllBytes(sovits, new byte[2000]);
        NeuralTts.WriteWav(audio, new float[(int)(refSeconds * 16000)], 16000);
        return new GsvImportRequest { Name = "测试模型", GptPath = gpt, SovitsPath = sovits, RefAudioPath = audio, RefText = "我来试一下", RefLang = "zh" };
    }

    private static GsvImportRequest Copy(GsvImportRequest r, Action<GsvImportRequest> change)
    {
        var c = new GsvImportRequest { Name = r.Name, GptPath = r.GptPath, SovitsPath = r.SovitsPath, RefAudioPath = r.RefAudioPath, RefText = r.RefText, RefLang = r.RefLang };
        change(c);
        return c;
    }

    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    /// <summary>Answers like api_v2.py: JSON for weights, a WAV for /tts, 400 JSON on errors.</summary>
    private sealed class FakeApi : IDisposable
    {
        private readonly HttpListener _listener = new();
        public string Url { get; }
        public bool FailTts { get; init; }
        public ConcurrentQueue<(string Path, System.Collections.Specialized.NameValueCollection Query)> Requests { get; } = new();

        public FakeApi()
        {
            Url = $"http://127.0.0.1:{FreePort()}";
            _listener.Prefixes.Add(Url + "/");
            _listener.Start();
            _ = Task.Run(Loop);
        }

        public int Count(string path) => Requests.Count(r => r.Path == path);

        private async Task Loop()
        {
            while (_listener.IsListening)
            {
                HttpListenerContext ctx;
                try { ctx = await _listener.GetContextAsync(); }
                catch { return; }
                string path = ctx.Request.Url!.AbsolutePath;
                Requests.Enqueue((path, ctx.Request.QueryString));
                byte[] body;
                if (path == "/tts" && FailTts)
                {
                    ctx.Response.StatusCode = 400;
                    body = """{"message": "tts failed", "Exception": "CUDA out of memory"}"""u8.ToArray();
                }
                else if (path == "/tts")
                {
                    string tmp = Path.GetTempFileName();
                    NeuralTts.WriteWav(tmp, new float[3200], 32000);
                    body = File.ReadAllBytes(tmp);
                    File.Delete(tmp);
                    ctx.Response.ContentType = "audio/wav";
                }
                else if (path.StartsWith("/set_"))
                {
                    body = """{"message": "success"}"""u8.ToArray();
                }
                else
                {
                    ctx.Response.StatusCode = 404;
                    body = """{"detail": "Not Found"}"""u8.ToArray();
                }
                await ctx.Response.OutputStream.WriteAsync(body);
                ctx.Response.Close();
            }
        }

        public void Dispose()
        {
            _listener.Stop();
            _listener.Close();
        }
    }
}
