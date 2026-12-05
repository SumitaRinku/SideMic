using SideMic.App.Audio;
using SideMic.App.Models;
using Xunit;

namespace SideMic.Tests;

public class ClipPlaybackVoiceTests
{
    private static float[] CreateConstantStereo(double seconds, float value = 0.5f)
    {
        int frames = (int)(AudioClipDecoder.TargetSampleRate * seconds);
        var buf = new float[frames * 2];
        Array.Fill(buf, value);
        return buf;
    }

    [Fact]
    public void TrimAndFadeInOut_ReadsExactTrimmedLengthAndAppliesEnvelope()
    {
        var samples = CreateConstantStereo(2.0, 0.8f);
        var clip = new SoundClip
        {
            Name = "test",
            TrimStartSec = 0.5,
            TrimEndSec = 1.5,
            FadeInSec = 0.2,
            FadeOutSec = 0.2,
            GainDb = 0f,
            Loop = false
        };

        using var voice = new ClipPlaybackVoice(clip, samples, default, false);
        var outBuf = new float[AudioClipDecoder.TargetSampleRate * 2 * 2]; // 2 seconds max
        int totalRead = 0;
        while (true)
        {
            int r = voice.Read(outBuf, totalRead, 4096);
            if (r <= 0) break;
            totalRead += r;
        }

        // Exact 1.0s trimmed span = 48000 * 2 = 96000 samples
        Assert.Equal(96000, totalRead);
        // Start of fade-in should be near zero
        Assert.True(MathF.Abs(outBuf[0]) < 0.01f);
        // Middle should be full amplitude ~0.8
        Assert.InRange(outBuf[totalRead / 2], 0.78f, 0.82f);
        // End of fade-out should approach zero
        Assert.True(MathF.Abs(outBuf[totalRead - 1]) < 0.02f);
    }

    [Fact]
    public void LoopAndHoldReleaseFade_LoopsPastEndThenFadesOutCleanly()
    {
        var samples = CreateConstantStereo(0.2, 0.5f);
        var clip = new SoundClip
        {
            Name = "loop",
            TrimStartSec = 0,
            TrimEndSec = 0.2,
            Loop = true,
            PlayMode = PlayMode.Hold
        };

        using var voice = new ClipPlaybackVoice(clip, samples, default, false);
        var buf = new float[48000 * 2]; // 1.0s > 0.2s clip -> proves looping works
        int read = voice.Read(buf, 0, buf.Length);
        Assert.Equal(buf.Length, read);
        Assert.False(voice.IsFinished);

        // Trigger hold release fade (20ms)
        voice.TriggerReleaseFade(20.0);
        var tail = new float[4800 * 2]; // 100ms
        int tailRead = voice.Read(tail, 0, tail.Length);
        Assert.True(tailRead > 0);
        Assert.True(voice.IsFinished);
    }

    [Fact]
    public void SoundTouchPitchAndSpeed_ProcessesSamplesWithoutTruncation()
    {
        var samples = CreateConstantStereo(0.5, 0.35f);
        var clip = new SoundClip
        {
            Name = "pitch",
            TrimStartSec = 0,
            TrimEndSec = 0.5,
            Speed = 1.25,
            PitchSemitones = 4
        };

        using var voice = new ClipPlaybackVoice(clip, samples, default, false);
        var chunk = new float[4096];
        int total = 0;
        while (true)
        {
            int r = voice.Read(chunk, 0, chunk.Length);
            if (r <= 0) break;
            total += r;
        }

        // At 1.25x speed, 0.5s stereo should yield roughly 0.4s = ~38400 samples
        Assert.InRange(total, 25000, 46000);
    }

    [Fact]
    public void AttackFadeAndEqualPowerRelease_RampsSmoothlyFromZeroAndDownToZero()
    {
        var samples = CreateConstantStereo(1.0, 0.8f);
        var clip = new SoundClip { Name = "xfade", TrimStartSec = 0, TrimEndSec = 1.0 };

        using var voice = new ClipPlaybackVoice(clip, samples, default, false);
        voice.TriggerAttackFade(100.0); // 100ms attack = 4800 frames

        var attackBuf = new float[4800 * 2];
        int r1 = voice.Read(attackBuf, 0, attackBuf.Length);
        Assert.Equal(attackBuf.Length, r1);
        Assert.True(MathF.Abs(attackBuf[0]) < 0.01f); // starts at 0
        Assert.InRange(attackBuf[4800], 0.50f, 0.62f); // sin(pi/4) * 0.8 ~= 0.565 at midpoint
        Assert.InRange(attackBuf[^1], 0.78f, 0.81f); // reaches ~0.8 at 100ms

        voice.TriggerReleaseFade(100.0, equalPower: true);
        Assert.True(voice.IsFadingOut);
        var releaseBuf = new float[4800 * 2];
        int r2 = voice.Read(releaseBuf, 0, releaseBuf.Length);
        Assert.Equal(releaseBuf.Length, r2);
        Assert.InRange(releaseBuf[0], 0.78f, 0.81f); // starts near full amplitude
        Assert.InRange(releaseBuf[4800], 0.50f, 0.62f); // cos(pi/4) * 0.8 ~= 0.565 at midpoint
        Assert.True(MathF.Abs(releaseBuf[^1]) < 0.01f); // ends near 0
        Assert.True(voice.IsFinished);
    }

    [Fact]
    public void ForceShortenReleaseFade_InterruptsLongFadeOutImmediately()
    {
        var samples = CreateConstantStereo(3.0, 0.6f);
        var clip = new SoundClip { Name = "shorten", TrimStartSec = 0, TrimEndSec = 3.0 };

        using var voice = new ClipPlaybackVoice(clip, samples, default, false);
        voice.TriggerReleaseFade(2000.0, equalPower: true); // 2s long fade-out

        var first = new float[2400 * 2]; // 50ms
        voice.Read(first, 0, first.Length);
        Assert.False(voice.IsFinished);

        // Interrupt with panic stop (forceShorten: true, 20ms)
        voice.TriggerReleaseFade(20.0, equalPower: false, forceShorten: true);
        var second = new float[1200 * 2]; // 25ms
        voice.Read(second, 0, second.Length);
        Assert.True(voice.IsFinished);
        Assert.Equal(0f, second[^1]);
    }

    [Fact]
    public void MidAttackReleaseFade_StartsFromCurrentAttackGainWithoutPop()
    {
        var samples = CreateConstantStereo(1.0, 1.0f);
        var clip = new SoundClip { Name = "mid-attack", TrimStartSec = 0, TrimEndSec = 1.0 };

        using var voice = new ClipPlaybackVoice(clip, samples, default, false);
        voice.TriggerAttackFade(200.0); // 200ms = 9600 frames

        // Read first 50ms (2400 frames -> gain = sin(pi/8) ~= 0.3827)
        var first = new float[2400 * 2];
        voice.Read(first, 0, first.Length);
        float lastAttackSample = first[^1];
        Assert.InRange(lastAttackSample, 0.35f, 0.42f);

        // Immediately trigger release fade during attack -> first release sample must start near 0.3827, NOT jump to 1.0!
        voice.TriggerReleaseFade(50.0, equalPower: true, forceShorten: true);
        var release = new float[2400 * 2];
        voice.Read(release, 0, release.Length);
        Assert.InRange(release[0], 0.35f, 0.42f);
        Assert.True(voice.IsFinished);
    }

    private static int DrainAll(ClipPlaybackVoice voice, int maxSamples)
    {
        var buf = new float[4096];
        int total = 0;
        while (total < maxSamples)
        {
            int r = voice.Read(buf, 0, buf.Length);
            if (r <= 0) break;
            total += r;
        }
        return total;
    }

    [Fact]
    public void DoubleSpeed_ProducesRoughlyHalfTheSamples()
    {
        var samples = CreateConstantStereo(2.0, 0.3f);
        var clip = new SoundClip { Name = "fast", TrimStartSec = 0, TrimEndSec = 2.0, Speed = 2.0 };

        using var voice = new ClipPlaybackVoice(clip, samples, default, false);
        int total = DrainAll(voice, samples.Length * 2);

        // 2 s at 2x ≈ 1 s of output (SoundTouch adds a little latency/flush padding).
        Assert.InRange(total, (int)(samples.Length * 0.45), (int)(samples.Length * 0.6));
    }

    [Fact]
    public void LiveSpeedChange_OnVoiceStartedAtNormalSpeed_TakesEffect()
    {
        var samples = CreateConstantStereo(3.0, 0.3f);
        var clip = new SoundClip { Name = "live", TrimStartSec = 0, TrimEndSec = 3.0, Speed = 1.0 };

        using var voice = new ClipPlaybackVoice(clip, samples, default, false);
        var buf = new float[4096];
        voice.Read(buf, 0, buf.Length);

        clip.Speed = 2.0;
        voice.UpdateClipParameters(clip);
        int total = buf.Length + DrainAll(voice, samples.Length * 2);

        Assert.True(total < samples.Length * 0.7, $"expected faster playback, got {total} of {samples.Length}");
    }

    [Fact]
    public void Dispose_WhileReading_StopsVoiceWithoutThrowing()
    {
        var samples = CreateConstantStereo(5.0, 0.3f);
        var clip = new SoundClip { Name = "dispose", TrimStartSec = 0, TrimEndSec = 5.0 };
        var voice = new ClipPlaybackVoice(clip, samples, default, false);

        var reader = Task.Run(() => DrainAll(voice, int.MaxValue));
        voice.Dispose();
        reader.Wait(TimeSpan.FromSeconds(5));

        Assert.True(voice.IsFinished);
        Assert.Equal(0, voice.Read(new float[64], 0, 64));
    }

    [Fact]
    public void TriggerReleaseFade_OnPausedVoice_FinishesImmediately()
    {
        var samples = CreateConstantStereo(2.0, 0.5f);
        var clip = new SoundClip { Name = "paused", TrimStartSec = 0, TrimEndSec = 2.0 };
        using var voice = new ClipPlaybackVoice(clip, samples, default, false);

        voice.SetPaused(true);
        Assert.True(voice.IsPaused);

        voice.TriggerReleaseFade(1500.0, equalPower: true);

        Assert.True(voice.IsFinished);
        Assert.False(voice.IsPaused);
        Assert.Equal(0, voice.Read(new float[64], 0, 64));
    }
}
