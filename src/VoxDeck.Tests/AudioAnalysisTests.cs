using VoxDeck.App.Audio;
using Xunit;

namespace VoxDeck.Tests;

public class AudioAnalysisTests
{
    [Fact]
    public async Task DemoClipAndAnalyze_ComputesDurationPeaksAndDb()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"VoxDeck_Test_{Guid.NewGuid():N}");
        try
        {
            var generated = DemoClipGenerator.GenerateStarterClips(tempDir);
            Assert.Equal(4, generated.Count);

            var decoder = new AudioClipDecoder(tempDir);
            var analysis = await decoder.AnalyzeAsync(generated[0].Path);

            Assert.InRange(analysis.DurationSec, 0.85, 0.95);
            Assert.Equal(AudioClipDecoder.WaveformBarCount, analysis.WaveformPeaks.Length);
            Assert.True(analysis.PeakDb > -20f && analysis.PeakDb <= 0.1f);
            Assert.True(analysis.RmsDb < analysis.PeakDb);
            Assert.NotNull(analysis.CachedSamples);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void CalculateNormalizedGainDb_RespectsPeakCeilingAndClamp()
    {
        // RMS is -26, Peak is -16 -> target -14 needs +12 dB, capped at -1 - (-16) = +15 -> +12 dB
        float gain1 = AudioClipDecoder.CalculateNormalizedGainDb(-16f, -26f, targetRmsDb: -14f, maxPeakCeilingDb: -1f);
        Assert.Equal(12f, gain1);

        // High crest factor clip: RMS -20, Peak -2 -> +6 dB would clip peak > -1 -> capped at +1 dB
        float gain2 = AudioClipDecoder.CalculateNormalizedGainDb(-2f, -20f, targetRmsDb: -14f, maxPeakCeilingDb: -1f);
        Assert.Equal(1f, gain2);

        // Silent clip stays at 0 dB
        float gain3 = AudioClipDecoder.CalculateNormalizedGainDb(-120f, -120f);
        Assert.Equal(0f, gain3);
    }

    [Fact]
    public void SoftClip_IsContinuousMonotonicAndStrictlyBounded()
    {
        float prev = -1f;
        for (float x = 0f; x <= 5.0f; x += 0.01f)
        {
            float y = AudioMath.SoftClip(x);
            Assert.InRange(y, 0f, 1.0f);
            Assert.True(y <= 1.0f);
            Assert.True(y >= prev);
            if (x <= 0.90f)
            {
                Assert.Equal(x, y, 5);
            }
            prev = y;
        }

        // Continuity across threshold 0.90
        float justBelow = AudioMath.SoftClip(0.8999f);
        float justAbove = AudioMath.SoftClip(0.9001f);
        Assert.InRange(justAbove - justBelow, 0f, 0.001f);
    }
}
