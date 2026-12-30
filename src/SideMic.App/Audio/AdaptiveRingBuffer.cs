namespace SideMic.App.Audio;

/// <summary>
/// Stereo float ring buffer with pre-buffering, linear-interpolation clock-drift compensation,
/// and click-free underrun/overflow handling so real-time audio never drops frames or crackles.
/// </summary>
public sealed class AdaptiveRingBuffer
{
    private readonly float[] _data;
    private readonly int _capacityFrames;
    private readonly int _targetFrames;
    private readonly int _primeFrames;
    private readonly int _maxReserveFrames;
    private readonly int _reserveStepFrames;
    private readonly int _reserveDecayFrames;
    private readonly int _lowDeadbandFrames;
    private readonly int _highDeadbandFrames;
    private readonly int _overflowLimitFrames;
    private readonly object _lock = new();

    private double _readFramePos;
    private int _writeFramePos;
    private double _bufferedFrames;
    private bool _priming = true;
    private float _lastL;
    private float _lastR;
    private int _fadeOutRemaining;
    // Extra fill added after each underrun, so a low-latency buffer settles at the smallest size this PC can sustain.
    private int _reserveFrames;
    private int _cleanFrames;
    // A device that just opened reads in bursts; underruns only count once it has settled.
    private int _warmupFrames;
    private readonly int _warmupLength;

    /// <param name="maxReserveMs">How far underruns may grow the buffer (0 keeps its size fixed).</param>
    public AdaptiveRingBuffer(
        int sampleRate = 48000,
        double capacityMs = 320.0,
        double targetMs = 48.0,
        double primeMs = 36.0,
        double lowMs = 32.0,
        double highMs = 68.0,
        double overflowMs = 240.0,
        double maxReserveMs = 0.0)
    {
        _capacityFrames = Math.Max(1024, (int)(sampleRate * capacityMs * 0.001));
        _targetFrames = (int)(sampleRate * targetMs * 0.001);
        _primeFrames = (int)(sampleRate * primeMs * 0.001);
        _lowDeadbandFrames = (int)(sampleRate * lowMs * 0.001);
        _highDeadbandFrames = (int)(sampleRate * highMs * 0.001);
        _overflowLimitFrames = (int)(sampleRate * overflowMs * 0.001);
        _maxReserveFrames = (int)(sampleRate * maxReserveMs * 0.001);
        _reserveStepFrames = (int)(sampleRate * 0.005);
        _reserveDecayFrames = sampleRate * 300;
        _warmupLength = _warmupFrames = sampleRate / 2;
        _data = new float[_capacityFrames * 2];
    }

    public double BufferedFrames
    {
        get { lock (_lock) return _bufferedFrames; }
    }

    public bool IsPriming
    {
        get { lock (_lock) return _priming; }
    }

    internal int ReserveFrames
    {
        get { lock (_lock) return _reserveFrames; }
    }

    /// <summary>A stereo buffer for live audio that should reach the virtual mic with as little delay as possible.</summary>
    public static AdaptiveRingBuffer CreateLowLatency(int sampleRate) =>
        new(sampleRate, capacityMs: 200, targetMs: 20, primeMs: 15, lowMs: 14, highMs: 28, overflowMs: 80, maxReserveMs: 30);

    public void Clear()
    {
        lock (_lock)
        {
            _readFramePos = 0;
            _writeFramePos = 0;
            _bufferedFrames = 0;
            _priming = true;
            _lastL = 0f;
            _lastR = 0f;
            _fadeOutRemaining = 0;
            _warmupFrames = _warmupLength;
        }
    }

    public void Write(ReadOnlySpan<float> stereoSamples)
    {
        int frames = stereoSamples.Length / 2;
        if (frames <= 0) return;

        lock (_lock)
        {
            if (_bufferedFrames + frames > _overflowLimitFrames)
            {
                // Catastrophic overflow (e.g. sleep/resume): snap cleanly back to target fill
                int keepFrames = Math.Min((int)_bufferedFrames, _targetFrames + _reserveFrames);
                double advance = Math.Max(0, _bufferedFrames - keepFrames);
                _readFramePos = (_readFramePos + advance) % _capacityFrames;
                _bufferedFrames = keepFrames;
            }

            for (int f = 0; f < frames; f++)
            {
                if (_bufferedFrames >= _capacityFrames - 2)
                {
                    _readFramePos = (_readFramePos + 1.0) % _capacityFrames;
                    _bufferedFrames -= 1.0;
                }

                int idx = _writeFramePos * 2;
                _data[idx] = stereoSamples[f * 2];
                _data[idx + 1] = stereoSamples[f * 2 + 1];
                _writeFramePos = (_writeFramePos + 1) % _capacityFrames;
                _bufferedFrames += 1.0;
            }

            if (_priming && _bufferedFrames >= _primeFrames + _reserveFrames)
            {
                _priming = false;
            }
        }
    }

    public int Read(float[] buffer, int offset, int count)
    {
        int outFrames = count / 2;
        if (outFrames <= 0) return 0;

        lock (_lock)
        {
            if (_warmupFrames > 0) _warmupFrames -= outFrames;

            if (_priming)
            {
                for (int f = 0; f < outFrames; f++)
                {
                    float g = 0f;
                    if (_fadeOutRemaining > 0)
                    {
                        g = _fadeOutRemaining / 64f;
                        _fadeOutRemaining--;
                    }
                    buffer[offset + f * 2] = _lastL * g;
                    buffer[offset + f * 2 + 1] = _lastR * g;
                }
                return outFrames * 2;
            }

            double step = ComputeAdaptiveStep(_bufferedFrames);

            for (int f = 0; f < outFrames; f++)
            {
                if (_bufferedFrames < 2.0)
                {
                    // Smooth underrun fade-to-zero over 64 frames to eliminate clicks
                    _priming = true;
                    _fadeOutRemaining = 64;
                    if (_warmupFrames <= 0) _reserveFrames = Math.Min(_maxReserveFrames, _reserveFrames + _reserveStepFrames);
                    _cleanFrames = 0;
                    for (int rem = f; rem < outFrames; rem++)
                    {
                        float g = _fadeOutRemaining > 0 ? _fadeOutRemaining / 64f : 0f;
                        if (_fadeOutRemaining > 0) _fadeOutRemaining--;
                        buffer[offset + rem * 2] = _lastL * g;
                        buffer[offset + rem * 2 + 1] = _lastR * g;
                    }
                    return outFrames * 2;
                }

                int i0 = (int)_readFramePos % _capacityFrames;
                int i1 = (i0 + 1) % _capacityFrames;
                float frac = (float)(_readFramePos - Math.Floor(_readFramePos));

                float l0 = _data[i0 * 2];
                float r0 = _data[i0 * 2 + 1];
                float l1 = _data[i1 * 2];
                float r1 = _data[i1 * 2 + 1];

                float l = l0 + (l1 - l0) * frac;
                float r = r0 + (r1 - r0) * frac;

                buffer[offset + f * 2] = l;
                buffer[offset + f * 2 + 1] = r;
                _lastL = l;
                _lastR = r;

                _readFramePos += step;
                if (_readFramePos >= _capacityFrames)
                {
                    _readFramePos -= _capacityFrames;
                }
                _bufferedFrames -= step;
            }

            // Five minutes without an underrun: the load that caused them has probably passed.
            if (_reserveFrames > 0 && (_cleanFrames += outFrames) >= _reserveDecayFrames)
            {
                _reserveFrames = Math.Max(0, _reserveFrames - _reserveStepFrames);
                _cleanFrames = 0;
            }

            return outFrames * 2;
        }
    }

    private double ComputeAdaptiveStep(double bufferedFrames)
    {
        double high = _highDeadbandFrames + _reserveFrames;
        double low = _lowDeadbandFrames + _reserveFrames;
        if (bufferedFrames > high)
        {
            double excess = Math.Min(1.0, (bufferedFrames - high) / _targetFrames);
            return 1.0 + 0.012 * excess;
        }
        if (bufferedFrames < low)
        {
            double deficit = Math.Min(1.0, (low - bufferedFrames) / low);
            return 1.0 - 0.012 * deficit;
        }
        return 1.0;
    }
}
