using SideMic.App.SystemIntegration;
using Xunit;

namespace SideMic.Tests;

public class TtsServiceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"SideMic_TtsTest_{Guid.NewGuid():N}");

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    [Theory]
    [InlineData("804", "zh-CN")]
    [InlineData("409;9", "en-US")]
    [InlineData("", "")]
    [InlineData("zz", "")]
    public void LanguageOf_ReadsSapiLcids(string lcids, string expected) =>
        Assert.Equal(expected, TtsService.LanguageOf(lcids));

    [Fact]
    public async Task Synthesize_WritesAWav_AndReusesItForTheSameText()
    {
        using var neural = new NeuralTts(Path.Combine(_dir, "neural"));
        var tts = new TtsService(_dir, neural);
        var voices = (await tts.GetVoicesAsync()).Where(v => v.Engine == "windows").ToList();
        if (voices.Count == 0) return; // Machine without any speech voice: nothing to check.

        // Markup in the text must be read out, not interpreted.
        string first = (await tts.SynthesizeAsync("测试 <b>&", voices[0].Id, 0, 0, 100)).Path;
        var info = new FileInfo(first);
        Assert.True(info.Length > 1000);
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(first)[..4]));

        string again = (await tts.SynthesizeAsync("测试 <b>&", voices[0].Id, 0, 0, 100)).Path;
        Assert.Equal(first, again);
        string faster = (await tts.SynthesizeAsync("测试 <b>&", voices[0].Id, 5, 0, 100)).Path;
        Assert.NotEqual(first, faster);
    }
}
