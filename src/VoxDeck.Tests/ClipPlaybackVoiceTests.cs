using VoxDeck.App.Audio;
using VoxDeck.App.Models;
using Xunit;

namespace VoxDeck.Tests;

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
}
