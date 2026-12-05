namespace SideMic.App.Audio;

public static class AudioMath
{
    public const float MinDb = -120f;

    public static float DbToLinear(float db)
    {
        if (db <= MinDb) return 0f;
        return MathF.Pow(10f, db / 20f);
    }

    public static float LinearToDb(float linear)
    {
        if (linear <= 1e-6f) return MinDb;
        return 20f * MathF.Log10(linear);
    }

    public static float ComputePeak(ReadOnlySpan<float> samples)
    {
        float peak = 0f;
        for (int i = 0; i < samples.Length; i++)
        {
            float abs = MathF.Abs(samples[i]);
            if (abs > peak) peak = abs;
        }
        return peak;
    }

    public static float ComputeRms(ReadOnlySpan<float> samples)
    {
        if (samples.Length == 0) return 0f;
        double sumSq = 0;
        for (int i = 0; i < samples.Length; i++)
        {
            float s = samples[i];
            sumSq += (double)s * s;
        }
        return (float)Math.Sqrt(sumSq / samples.Length);
    }

    public static float SoftClip(float x)
    {
        const float threshold = 0.90f;
        float abs = MathF.Abs(x);
        if (abs <= threshold) return x;
        float excess = (abs - threshold) / (1f - threshold);
        float limited = threshold + (1f - threshold) * MathF.Tanh(excess);
        return x >= 0f ? limited : -limited;
    }
}

public sealed class NoiseGateProcessor
{
    private readonly int _sampleRate;
    private readonly int _channels;
    private float _envelopeGain;
    private int _holdSamplesRemaining;

    public bool Enabled { get; set; } = true;
    public float ThresholdDb { get; set; } = -45f;
    public bool IsGateOpen { get; private set; }

    public NoiseGateProcessor(int sampleRate = 48000, int channels = 2)
    {
        _sampleRate = Math.Max(8000, sampleRate);
        _channels = Math.Max(1, channels);
        _envelopeGain = 1f;
    }

    public void Process(Span<float> buffer)
    {
        if (!Enabled)
        {
            _envelopeGain = 1f;
            IsGateOpen = true;
            return;
        }

        float openThreshold = AudioMath.DbToLinear(ThresholdDb);
        float closeThreshold = AudioMath.DbToLinear(ThresholdDb - 4f); // 4dB hysteresis prevents chatter
        int holdSamples = (int)(_sampleRate * 0.150); // 150ms hold
        float attackStep = 1f / Math.Max(1f, _sampleRate * 0.005f); // 5ms attack
        float releaseStep = 1f / Math.Max(1f, _sampleRate * 0.120f); // 120ms release

        for (int i = 0; i + _channels - 1 < buffer.Length; i += _channels)
        {
            float framePeak = 0f;
            for (int c = 0; c < _channels; c++)
            {
                float a = MathF.Abs(buffer[i + c]);
                if (a > framePeak) framePeak = a;
            }

            if (framePeak >= openThreshold || (IsGateOpen && framePeak >= closeThreshold))
            {
                _holdSamplesRemaining = holdSamples;
                IsGateOpen = true;
                _envelopeGain = Math.Min(1f, _envelopeGain + attackStep);
            }
            else if (_holdSamplesRemaining > 0)
            {
                _holdSamplesRemaining--;
                IsGateOpen = true;
                _envelopeGain = Math.Min(1f, _envelopeGain + attackStep);
            }
            else
            {
                _envelopeGain = Math.Max(0f, _envelopeGain - releaseStep);
                IsGateOpen = _envelopeGain > 0.05f;
            }

            for (int c = 0; c < _channels; c++)
            {
                buffer[i + c] *= _envelopeGain;
            }
        }
    }
}
