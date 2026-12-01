using NAudio.Wave;

namespace VoxDeck.App.Audio;

public sealed class MeteringSampleProvider(ISampleProvider source) : ISampleProvider
{
    private float _peak;
    private float _rms;

    public WaveFormat WaveFormat => source.WaveFormat;
    public float Peak => Volatile.Read(ref _peak);
    public float Rms => Volatile.Read(ref _rms);

    public int Read(float[] buffer, int offset, int count)
    {
        int read = source.Read(buffer, offset, count);
        if (read > 0)
        {
            var span = buffer.AsSpan(offset, read);
            float p = AudioMath.ComputePeak(span);
            float r = AudioMath.ComputeRms(span);
            float prevPeak = Volatile.Read(ref _peak);
            Volatile.Write(ref _peak, Math.Max(p, prevPeak * 0.72f));
            Volatile.Write(ref _rms, r);
        }
        else
        {
            Volatile.Write(ref _peak, Volatile.Read(ref _peak) * 0.7f);
            Volatile.Write(ref _rms, 0f);
        }
        return read;
    }

    public static (float Peak, float Rms) MeasureAndDecay(ReadOnlySpan<float> buffer, float prevPeak)
    {
        if (buffer.Length == 0) return (prevPeak * 0.7f, 0f);
        float p = AudioMath.ComputePeak(buffer);
        float r = AudioMath.ComputeRms(buffer);
        return (Math.Max(p, prevPeak * 0.72f), r);
    }
}
