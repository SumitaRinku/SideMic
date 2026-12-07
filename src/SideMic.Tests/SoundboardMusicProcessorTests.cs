using SideMic.App.Audio;
using SideMic.App.Models;
using Xunit;

namespace SideMic.Tests;

public class SoundboardMusicProcessorTests
{
    private const int SampleRate = 48000;

    private static float[] CreateStereoSine(float freqHz, double seconds, float amplitude = 0.5f)
    {
        int frames = (int)(SampleRate * seconds);
        var buf = new float[frames * 2];
        for (int f = 0; f < frames; f++)
        {
            float s = amplitude * MathF.Sin(2f * MathF.PI * freqHz * f / SampleRate);
            buf[f * 2] = s;
            buf[f * 2 + 1] = s;
        }
        return buf;
    }

    private static float TailRmsDb(float[] stereoBuffer, int skipFrames = SampleRate / 4)
    {
        int start = Math.Min(stereoBuffer.Length, skipFrames * 2);
        float rms = AudioMath.ComputeRms(stereoBuffer.AsSpan(start));
        return AudioMath.LinearToDb(rms);
    }

    [Fact]
    public void OffPreset_IsExactBypass()
    {
        var proc = new SoundboardMusicProcessor(SampleRate);
        proc.Configure(new AppSettings { MusicPreset = MusicProcessingPreset.Off });

        var input = CreateStereoSine(440f, 0.25, 0.75f);
        var actual = (float[])input.Clone();
        proc.Process(actual);

        Assert.Equal(input, actual);
    }

    [Fact]
    public void HighPassFilter_AttenuatesSubBassAndPreservesMidband()
    {
        var proc = new SoundboardMusicProcessor(SampleRate);
        proc.Configure(new MusicProcessorParams(
            MusicProcessingPreset.Custom,
            HighPassHz: 100f,
            HighCutEnabled: false,
            BassDb: 0f,
            MidDb: 0f,
            TrebleDb: 0f,
            CompressorEnabled: false,
            CompressorStrength: 0f,
            LimiterEnabled: false,
            LimiterCeilingDb: -1.5f));

        var subBass = CreateStereoSine(30f, 0.5, 0.5f);
        float rawSubDb = TailRmsDb(subBass);
        proc.Process(subBass);
        float procSubDb = TailRmsDb(subBass);
        Assert.True(rawSubDb - procSubDb > 10f, $"Expected >10 dB sub-bass attenuation, got {rawSubDb - procSubDb:F2} dB");

        var mid = CreateStereoSine(1000f, 0.5, 0.5f);
        float rawMidDb = TailRmsDb(mid);
        proc.Process(mid);
        float procMidDb = TailRmsDb(mid);
        Assert.InRange(MathF.Abs(rawMidDb - procMidDb), 0f, 1.0f);
    }

    [Fact]
    public void HighCutFilter_AttenuatesUltrasonicHighsAndPreservesMidband()
    {
        var proc = new SoundboardMusicProcessor(SampleRate);
        proc.Configure(new MusicProcessorParams(
            MusicProcessingPreset.Custom,
            HighPassHz: 0f,
            HighCutEnabled: true,
            BassDb: 0f,
            MidDb: 0f,
            TrebleDb: 0f,
            CompressorEnabled: false,
            CompressorStrength: 0f,
            LimiterEnabled: false,
            LimiterCeilingDb: -1.5f));

        var high = CreateStereoSine(18000f, 0.5, 0.5f);
        float rawHighDb = TailRmsDb(high);
        proc.Process(high);
        float procHighDb = TailRmsDb(high);
        Assert.True(rawHighDb - procHighDb > 4f, $"Expected >4 dB high-cut attenuation, got {rawHighDb - procHighDb:F2} dB");

        var mid = CreateStereoSine(1000f, 0.5, 0.5f);
        float rawMidDb = TailRmsDb(mid);
        proc.Process(mid);
        float procMidDb = TailRmsDb(mid);
        Assert.InRange(MathF.Abs(rawMidDb - procMidDb), 0f, 1.0f);
    }

    [Fact]
    public void ThreeBandEq_BoostsAndCutsTargetBands()
    {
        var proc = new SoundboardMusicProcessor(SampleRate);

        // Bass boost +6 dB at 100 Hz
        proc.Configure(new MusicProcessorParams(
            MusicProcessingPreset.Custom, 0f, false, 6f, 0f, 0f, false, 0f, false, -1.5f));
        var bass = CreateStereoSine(100f, 0.5, 0.2f);
        float rawBassDb = TailRmsDb(bass);
        proc.Process(bass);
        Assert.True(TailRmsDb(bass) - rawBassDb > 2.5f);

        // Mid cut -6 dB at 1500 Hz
        proc.Configure(new MusicProcessorParams(
            MusicProcessingPreset.Custom, 0f, false, 0f, -6f, 0f, false, 0f, false, -1.5f));
        var mid = CreateStereoSine(1500f, 0.5, 0.2f);
        float rawMidDb = TailRmsDb(mid);
        proc.Process(mid);
        Assert.True(rawMidDb - TailRmsDb(mid) > 4.0f);

        // Treble boost +6 dB at 8000 Hz
        proc.Configure(new MusicProcessorParams(
            MusicProcessingPreset.Custom, 0f, false, 0f, 0f, 6f, false, 0f, false, -1.5f));
        var treble = CreateStereoSine(8000f, 0.5, 0.2f);
        float rawTrebleDb = TailRmsDb(treble);
        proc.Process(treble);
        Assert.True(TailRmsDb(treble) - rawTrebleDb > 3.0f);
    }

    [Fact]
    public void Compressor_ReducesDynamicSpreadWithoutNaN()
    {
        var proc = new SoundboardMusicProcessor(SampleRate);
        proc.Configure(new MusicProcessorParams(
            MusicProcessingPreset.Custom, 0f, false, 0f, 0f, 0f, true, 0.8f, false, -1.5f));

        var quiet = CreateStereoSine(1000f, 0.6, AudioMath.DbToLinear(-28f));
        var loud = CreateStereoSine(1000f, 0.6, AudioMath.DbToLinear(-4f));
        float rawSpread = TailRmsDb(loud) - TailRmsDb(quiet);

        proc.Process(quiet);
        proc.Process(loud);

        Assert.All(quiet, s => Assert.True(float.IsFinite(s)));
        Assert.All(loud, s => Assert.True(float.IsFinite(s)));

        float procSpread = TailRmsDb(loud) - TailRmsDb(quiet);
        Assert.True(procSpread < rawSpread - 3f, $"Expected compressed spread < {rawSpread - 3f:F2}, got {procSpread:F2}");
    }

    [Fact]
    public void Limiter_StrictlyEnforcesCeilingOnHotSignal()
    {
        var proc = new SoundboardMusicProcessor(SampleRate);
        proc.Configure(new MusicProcessorParams(
            MusicProcessingPreset.Custom, 0f, false, 0f, 0f, 0f, false, 0f, true, -1.5f));

        var hot = CreateStereoSine(1000f, 0.5, 2.0f); // +6 dBFS
        proc.Process(hot);

        float ceiling = AudioMath.DbToLinear(-1.5f);
        float maxSample = 0f;
        foreach (var s in hot)
        {
            Assert.True(float.IsFinite(s));
            float abs = MathF.Abs(s);
            if (abs > maxSample) maxSample = abs;
        }
        Assert.True(maxSample <= ceiling + 1e-4f, $"Expected peak <= {ceiling:F5}, got {maxSample:F5}");
    }

    [Fact]
    public void VoiceChatPreset_ProducesCleanBoundedOutput()
    {
        var proc = new SoundboardMusicProcessor(SampleRate);
        proc.Configure(new AppSettings { MusicPreset = MusicProcessingPreset.VoiceChat });

        int frames = SampleRate;
        var signal = new float[frames * 2];
        for (int f = 0; f < frames; f++)
        {
            float s = 0.65f * MathF.Sin(2f * MathF.PI * 110f * f / SampleRate)
                    + 0.65f * MathF.Sin(2f * MathF.PI * 1400f * f / SampleRate)
                    + 0.35f * MathF.Sin(2f * MathF.PI * 16500f * f / SampleRate);
            signal[f * 2] = s;
            signal[f * 2 + 1] = s;
        }

        proc.Process(signal);

        float ceiling = AudioMath.DbToLinear(-1.5f);
        foreach (var s in signal)
        {
            Assert.True(float.IsFinite(s));
            Assert.True(MathF.Abs(s) <= ceiling + 1e-3f);
        }
    }

    [Fact]
    public void IdleBypass_RemainsIdleWhenSilentFromStart()
    {
        var proc = new SoundboardMusicProcessor(SampleRate);
        proc.Configure(new AppSettings { MusicPreset = MusicProcessingPreset.VoiceChat });
        Assert.True(proc.IsIdle);

        var silence = new float[960 * 2];
        for (int i = 0; i < 10; i++)
        {
            proc.Process(silence, inputKnownSilent: true);
            Assert.True(proc.IsIdle);
        }
    }

    [Fact]
    public void IdleBypass_DecaysTailThenEntersIdleAndWakesOnSignal()
    {
        var proc = new SoundboardMusicProcessor(SampleRate);
        proc.Configure(new AppSettings { MusicPreset = MusicProcessingPreset.Warm });

        var active = CreateStereoSine(220f, 0.1, 0.5f);
        proc.Process(active, inputKnownSilent: false);
        Assert.False(proc.IsIdle);

        // First silent block carries non-zero filter tail
        var firstTail = new float[960 * 2]; // 20 ms
        proc.Process(firstTail, inputKnownSilent: true);
        Assert.False(proc.IsIdle);
        Assert.Contains(firstTail, s => MathF.Abs(s) > 1e-6f);

        // Feed >0.5 s of silence so tail settles and processor returns to idle
        var silence = new float[960 * 2];
        for (int i = 0; i < 30; i++)
        {
            Array.Clear(silence);
            proc.Process(silence, inputKnownSilent: true);
        }
        Assert.True(proc.IsIdle);

        // Wakes cleanly when non-silent audio arrives again
        var wake = CreateStereoSine(440f, 0.05, 0.4f);
        proc.Process(wake, inputKnownSilent: false);
        Assert.False(proc.IsIdle);
    }
}
