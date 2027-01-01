namespace SideMic.App.Audio;

/// <summary>
/// Collects the level of everything played between two readings, so a short hit is never missed however rarely the
/// meter is read, and a bus that stopped running reads as silence instead of keeping its last level.
/// Written by an audio thread, read by the telemetry timer.
/// </summary>
public sealed class LevelMeter
{
    private readonly object _lock = new();
    private float _peak;
    private double _sumSquares;
    private long _samples;

    public void Add(ReadOnlySpan<float> buffer)
    {
        if (buffer.Length == 0) return;
        float peak = AudioMath.ComputePeak(buffer);
        float rms = AudioMath.ComputeRms(buffer);
        lock (_lock)
        {
            _peak = Math.Max(_peak, peak);
            _sumSquares += (double)rms * rms * buffer.Length;
            _samples += buffer.Length;
        }
    }

    /// <summary>Returns the level since the last call and starts over.</summary>
    public (float Peak, float Rms) Take()
    {
        lock (_lock)
        {
            var level = (_peak, _samples == 0 ? 0f : (float)Math.Sqrt(_sumSquares / _samples));
            _peak = 0f;
            _sumSquares = 0;
            _samples = 0;
            return level;
        }
    }
}
