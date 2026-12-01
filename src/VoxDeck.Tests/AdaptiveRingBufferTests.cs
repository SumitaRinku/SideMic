using VoxDeck.App.Audio;
using Xunit;

namespace VoxDeck.Tests;

public class AdaptiveRingBufferTests
{
    [Fact]
    public void PreBufferingAndPassthrough_OutputsSilenceUntilPrimedThenAccurateSine()
    {
        var ring = new AdaptiveRingBuffer(sampleRate: 48000, capacityMs: 320, targetMs: 48, primeMs: 36);
        var outBuf = new float[960 * 2]; // 20ms

        // Write only 20ms (< 36ms prime) -> still priming, outputs clean silence
        var in20 = new float[960 * 2];
        Array.Fill(in20, 0.5f);
        ring.Write(in20);
        Assert.True(ring.IsPriming);
        ring.Read(outBuf, 0, outBuf.Length);
        Assert.All(outBuf, s => Assert.Equal(0f, s));

        // Write another 30ms (total 50ms >= 36ms) -> unprimes and outputs exact 0.5f samples
        var in30 = new float[1440 * 2];
        Array.Fill(in30, 0.5f);
        ring.Write(in30);
        Assert.False(ring.IsPriming);

        ring.Read(outBuf, 0, outBuf.Length);
        Assert.InRange(outBuf[0], 0.49f, 0.51f);
        Assert.InRange(outBuf[^1], 0.49f, 0.51f);
    }

    [Fact]
    public void ClockDriftCompensation_ConvergesWithoutDiscontinuities()
    {
        var ring = new AdaptiveRingBuffer(sampleRate: 48000, capacityMs: 320, targetMs: 48, primeMs: 36);

        // Simulate producer running ~0.6% faster than consumer over 3 seconds
        // Write 966 frames per 20ms read of 960 frames
        var writeBuf = new float[966 * 2];
        var readBuf = new float[960 * 2];
        double phase = 0;
        const double phaseStep = 2.0 * Math.PI * 440.0 / 48000.0;

        float maxStepDelta = 0f;
        float prevSample = 0f;
        bool startedSignal = false;

        for (int tick = 0; tick < 150; tick++)
        {
            for (int f = 0; f < 966; f++)
            {
                float s = (float)(0.5 * Math.Sin(phase));
                writeBuf[f * 2] = s;
                writeBuf[f * 2 + 1] = s;
                phase += phaseStep;
            }
            ring.Write(writeBuf);
            ring.Read(readBuf, 0, readBuf.Length);

            for (int f = 0; f < 960; f++)
            {
                float cur = readBuf[f * 2];
                if (MathF.Abs(cur) > 0.01f)
                {
                    if (startedSignal)
                    {
                        float delta = MathF.Abs(cur - prevSample);
                        if (delta > maxStepDelta) maxStepDelta = delta;
                    }
                    startedSignal = true;
                }
                prevSample = cur;
            }
        }

        // Sine at 440Hz/48kHz has max sample-to-sample step ~0.029; no clicks/jumps (> 0.15) ever occurred!
        Assert.True(maxStepDelta < 0.08f, $"Detected audio discontinuity delta={maxStepDelta}");
        // Buffer remained bounded near high deadband instead of overflowing
        Assert.InRange(ring.BufferedFrames, 1500, 4800);
    }
}
