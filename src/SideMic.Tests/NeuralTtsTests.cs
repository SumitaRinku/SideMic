using SideMic.App.SystemIntegration;
using Xunit;

namespace SideMic.Tests;

public class NeuralTtsTests
{
    [Fact]
    public void KokoroSpeakerTable_MatchesTheModelPage()
    {
        var s = NeuralTts.KokoroSpeakers;
        Assert.Equal(103, s.Length);
        Assert.Equal("af_maple", s[0]);
        Assert.Equal("bf_vale", s[2]);
        Assert.Equal("zf_001", s[3]);
        Assert.Equal("zf_086", s[50]);
        Assert.Equal("zf_099", s[57]);
        Assert.Equal("zm_009", s[58]);
        Assert.Equal("zm_100", s[102]);
        Assert.Equal(s.Length, s.Distinct().Count());
    }

    [Theory]
    [InlineData("neural:kokoro:50", "kokoro", 50)]
    [InlineData("neural:aishell3:0", "aishell3", 0)]
    public void ParseVoiceId_ReadsPackAndSpeaker(string id, string pack, int sid)
    {
        Assert.True(NeuralTts.IsNeuralVoice(id));
        Assert.Equal((pack, sid), NeuralTts.ParseVoiceId(id));
    }

    [Theory]
    [InlineData("HKEY_LOCAL_MACHINE_Huihui")]
    [InlineData("neural:kokoro")]
    [InlineData("neural:kokoro:x")]
    public void ParseVoiceId_RejectsOthers(string id)
    {
        if (!NeuralTts.IsNeuralVoice(id)) return;
        Assert.Throws<ArgumentException>(() => NeuralTts.ParseVoiceId(id));
    }

    [Fact]
    public void WriteWav_WritesA16BitMonoFile()
    {
        string path = Path.Combine(Path.GetTempPath(), $"SideMic_wav_{Guid.NewGuid():N}.wav");
        try
        {
            NeuralTts.WriteWav(path, [0f, 1f, -1f, 2f], 24000);
            var bytes = File.ReadAllBytes(path);
            Assert.Equal(44 + 8, bytes.Length);
            Assert.Equal(24000, BitConverter.ToInt32(bytes, 24));
            Assert.Equal(32767, BitConverter.ToInt16(bytes, 46));
            Assert.Equal(-32767, BitConverter.ToInt16(bytes, 48));
            Assert.Equal(32767, BitConverter.ToInt16(bytes, 50)); // clipped
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ModelImportedBeforeTheRename_IsStillListed_AndUpgradesWhenRenamed()
    {
        string root = Path.Combine(Path.GetTempPath(), $"SideMic_LegacyModel_{Guid.NewGuid():N}");
        string dir = Path.Combine(root, "custom", "abc123");
        try
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "voxdeck-model.json"),
                "{\"Id\":\"abc123\",\"Name\":\"旧模型\",\"Kind\":\"vits\",\"Speakers\":1,\"SizeBytes\":10,\"ImportedUtc\":\"2026-01-01T00:00:00Z\"}");

            using var neural = new NeuralTts(root);
            Assert.Equal("旧模型", Assert.Single(neural.GetCustomModels()).Name);

            neural.RenameCustom("abc123", "新名字");
            Assert.Equal("新名字", Assert.Single(neural.GetCustomModels()).Name);
            Assert.True(File.Exists(Path.Combine(dir, "sidemic-model.json")));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}

/// <summary>
/// Real downloads and native inference. Opt-in: set SIDEMIC_NEURAL_TEST_ROOT to a folder to use.
/// If SIDEMIC_KOKORO_DIR points at an unpacked kokoro-multi-lang-v1_1, Kokoro is tested from there
/// instead of downloading 365 MB.
/// </summary>
public class NeuralTtsLiveTests
{
    private static string? Root => Environment.GetEnvironmentVariable("SIDEMIC_NEURAL_TEST_ROOT");

    [Fact]
    public async Task Aishell3_DownloadsVerifiesLoadsAndSpeaks()
    {
        if (Root is null) return;
        using var neural = new NeuralTts(Root);
        if (!neural.IsInstalled(NeuralTts.Aishell3) || !neural.IsInstalled(NeuralTts.Runtime))
        {
            var done = new TaskCompletionSource();
            neural.StateChanged += () =>
            {
                var st = neural.GetStates().Single(s => s.Id == "aishell3");
                if (!st.Busy) done.TrySetResult();
            };
            neural.StartInstall("aishell3");
            await done.Task.WaitAsync(TimeSpan.FromMinutes(10));
            var final = neural.GetStates().Single(s => s.Id == "aishell3");
            Assert.Null(final.Error);
            Assert.True(final.Installed);
        }

        var voices = neural.GetVoices().Where(v => v.Engine == "aishell3").ToList();
        Assert.Equal(174, voices.Count);

        string wav = Path.Combine(Root, "aishell3-test.wav");
        await neural.SynthesizeToWavAsync(voices[10].Id, "大家好，我现在不方便说话。", 1f, wav);
        Assert.True(new FileInfo(wav).Length > 20_000);
    }

    [Fact]
    public async Task Kokoro_LoadsOnceAndSpeaksFast()
    {
        string? source = Environment.GetEnvironmentVariable("SIDEMIC_KOKORO_DIR");
        if (Root is null || source is null) return;
        string target = Path.Combine(Root, "models", "kokoro");
        if (!File.Exists(Path.Combine(target, ".installed")))
        {
            CopyDir(source, target);
            File.WriteAllText(Path.Combine(target, ".installed"), "test");
        }
        using var neural = new NeuralTts(Root);
        Assert.True(neural.IsInstalled(NeuralTts.Runtime), "run the aishell3 test first to fetch the runtime");

        var sw = System.Diagnostics.Stopwatch.StartNew();
        await neural.SynthesizeToWavAsync("neural:kokoro:50", "第一句，加载模型。", 1f, Path.Combine(Root, "k1.wav"));
        var first = sw.Elapsed;
        sw.Restart();
        await neural.SynthesizeToWavAsync("neural:kokoro:70", "好的，我马上过来。", 1f, Path.Combine(Root, "k2.wav"));
        var second = sw.Elapsed;

        Console.WriteLine($"kokoro first {first.TotalSeconds:0.00}s (with load), second {second.TotalSeconds:0.00}s");
        Assert.True(second < first);
        Assert.True(new FileInfo(Path.Combine(Root, "k2.wav")).Length > 20_000);
    }

    private static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
        foreach (var d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
    }
}

public class CustomModelDetectionTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"SideMic_Detect_{Guid.NewGuid():N}");

    public CustomModelDetectionTests() => Directory.CreateDirectory(_dir);
    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    private void Touch(params string[] names)
    {
        foreach (var n in names) File.WriteAllText(Path.Combine(_dir, n), "x");
    }

    [Fact]
    public void Piper_IsVits_WithRulesInOrder()
    {
        Touch("zh_CN-xiao_ya-medium.onnx", "zh_CN-xiao_ya-medium.onnx.json", "tokens.txt", "lexicon.txt", "number.fst", "date.fst", "phone.fst", "new_heteronym.fst");
        var spec = NeuralTts.DetectModel(_dir);
        Assert.Equal("vits", spec.Kind);
        Assert.EndsWith("zh_CN-xiao_ya-medium.onnx", spec.Model);
        Assert.Single(spec.Lexicons);
        Assert.Equal(["phone.fst", "date.fst", "number.fst", "new_heteronym.fst"], spec.RuleFsts.Select(Path.GetFileName));
    }

    [Fact]
    public void Kokoro_IsDetected_AndKeepsOneEnglishLexicon()
    {
        Touch("model.onnx", "voices.bin", "tokens.txt", "lexicon-gb-en.txt", "lexicon-us-en.txt", "lexicon-zh.txt");
        var spec = NeuralTts.DetectModel(_dir);
        Assert.Equal("kokoro", spec.Kind);
        Assert.Equal(["lexicon-us-en.txt", "lexicon-zh.txt"], spec.Lexicons.Select(Path.GetFileName));
    }

    [Fact]
    public void RawPiper_WithoutTokens_IsExplained()
    {
        Touch("voice.onnx", "voice.onnx.json");
        var ex = Assert.Throws<InvalidDataException>(() => NeuralTts.DetectModel(_dir));
        Assert.Contains("tokens.txt", ex.Message);
    }

    [Fact]
    public void ModelsNeedingAVocoder_AreRefused()
    {
        Touch("model-steps-3.onnx", "vocos-22khz-univ.onnx", "tokens.txt");
        Assert.Throws<InvalidDataException>(() => NeuralTts.DetectModel(_dir));
    }
}

public class CustomModelImportLiveTests
{
    /// <summary>Opt-in: SIDEMIC_NEURAL_TEST_ROOT (with the runtime fetched) and SIDEMIC_PIPER_ARCHIVE.</summary>
    [Fact]
    public async Task ImportsAnArchive_ListsItsVoice_AndSpeaks()
    {
        string? root = Environment.GetEnvironmentVariable("SIDEMIC_NEURAL_TEST_ROOT");
        string? archive = Environment.GetEnvironmentVariable("SIDEMIC_PIPER_ARCHIVE");
        if (root is null || archive is null) return;

        using var neural = new NeuralTts(root);
        neural.CheckModel = neural.CheckInProcess;
        foreach (var old in neural.GetCustomModels()) neural.RemoveCustom(old.Id);

        var done = new TaskCompletionSource();
        neural.CustomChanged += () =>
        {
            if (!neural.GetImportState().Busy) done.TrySetResult();
        };
        neural.StartImport(archive);
        await done.Task.WaitAsync(TimeSpan.FromMinutes(5));

        var state = neural.GetImportState();
        Assert.Null(state.Error);
        var model = Assert.Single(neural.GetCustomModels());
        Assert.Equal("vits", model.Kind);
        Assert.Equal(1, model.Speakers);
        Assert.Equal("zh_CN-xiao_ya-medium-int8", model.Name);

        var voice = Assert.Single(neural.GetVoices(), v => v.Engine == "custom");
        string wav = Path.Combine(root, "custom-test.wav");
        await neural.SynthesizeToWavAsync(voice.Id, "这是导入的模型。", 1f, wav);
        Assert.True(new FileInfo(wav).Length > 20_000);

        neural.RenameCustom(model.Id, "小雅");
        Assert.Equal("小雅", neural.GetCustomModels().Single().Name);
        neural.RemoveCustom(model.Id);
        Assert.Empty(neural.GetCustomModels());
    }
}
