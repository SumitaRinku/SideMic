using SideMic.App.Audio;
using Xunit;

namespace SideMic.Tests;

public class RnnoiseSuppressorTests
{
    private static float[] WhiteNoise(int frames, float amplitude, int seed = 1)
    {
        var rng = new Random(seed);
        var buf = new float[frames * 2];
        for (int i = 0; i < frames; i++)
        {
            float v = ((float)rng.NextDouble() * 2f - 1f) * amplitude;
            buf[i * 2] = v;
            buf[i * 2 + 1] = v;
        }
        return buf;
    }

    [Fact]
    public void Disabled_LeavesAudioUntouched()
    {
        using var s = new RnnoiseSuppressor(2) { Enabled = false };
        var buf = WhiteNoise(4800, 0.2f);
        var copy = (float[])buf.Clone();
        s.Process(buf);
        Assert.Equal(copy, buf);
    }

    [Fact]
    public void Enabled_ReducesSteadyWhiteNoise()
    {
        using var s = new RnnoiseSuppressor(2) { Enabled = true };
        var noise = WhiteNoise(48000 * 2, 0.1f);
        float inRms = AudioMath.ComputeRms(noise.AsSpan(48000 * 2));
        s.Process(noise);
        Assert.True(s.Available, s.Error);
        float outRms = AudioMath.ComputeRms(noise.AsSpan(48000 * 2)); // second half, after the network settled
        Assert.True(outRms < inRms * 0.5f, $"in {inRms}, out {outRms}");
    }

    [Fact]
    public void OddChunkSizes_ProduceSameResultAsOneBigBlock()
    {
        var input = WhiteNoise(9600, 0.1f);

        using var whole = new RnnoiseSuppressor(2) { Enabled = true };
        var a = (float[])input.Clone();
        whole.Process(a);

        using var chunked = new RnnoiseSuppressor(2) { Enabled = true };
        var b = (float[])input.Clone();
        int[] sizes = [1, 7, 480, 333, 1001, 2, 97];
        int pos = 0, k = 0;
        while (pos < 9600)
        {
            int n = Math.Min(sizes[k++ % sizes.Length], 9600 - pos);
            chunked.Process(b.AsSpan(pos * 2, n * 2));
            pos += n;
        }

        for (int i = 0; i < a.Length; i++) Assert.Equal(a[i], b[i], 1e-5f);
    }

    [Fact]
    public void FirstFrameIsSilentLatency()
    {
        using var s = new RnnoiseSuppressor(2) { Enabled = true };
        var buf = WhiteNoise(480, 0.3f);
        s.Process(buf);
        Assert.All(buf, v => Assert.Equal(0f, v));
    }
}
