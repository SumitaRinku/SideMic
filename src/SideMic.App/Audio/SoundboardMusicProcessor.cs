using SideMic.App.Models;

namespace SideMic.App.Audio;

public sealed record MusicProcessorParams(
    MusicProcessingPreset Preset,
    float HighPassHz,
    bool HighCutEnabled,
    float BassDb,
    float MidDb,
    float TrebleDb,
    bool CompressorEnabled,
    float CompressorStrength,
    bool LimiterEnabled,
    float LimiterCeilingDb);

/// <summary>
/// Zero-allocation stereo music processor (HPF, 3-band EQ, high-cut LPF,
/// stereo-linked soft-knee compressor, and peak limiter) for the soundboard bus.
/// </summary>
public sealed class SoundboardMusicProcessor
{
    private const float HighCutHz = 14500f;
    private const float BassHz = 120f;
    private const float MidHz = 1500f;
    private const float TrebleHz = 6500f;
    private const float ButterworthQ = 0.70710678f;

    private readonly int _sampleRate;
    private readonly int _tailSettleFrames;
    private readonly float _compAttackCoeff;
    private readonly float _compReleaseCoeff;
    private readonly float _limiterReleaseCoeff;

    private MusicProcessorParams _pendingParams;
    private MusicProcessorParams? _appliedParams;
    private bool _wasActive;
    private bool _isIdle = true;
    private int _silentTailFrames;

    internal bool IsIdle => _isIdle;

    private BiquadStage _hpf;
    private BiquadStage _bass;
    private BiquadStage _mid;
    private BiquadStage _treble;
    private BiquadStage _highCut;

    private float _compEnvelope;
    private float _limiterGain = 1f;

    // Cached compressor parameters derived from _appliedParams
    private bool _compActive;
    private float _compThresholdDb;
    private float _compRatio;
    private float _compMakeupLinear = 1f;

    // Cached limiter parameters derived from _appliedParams
    private bool _limiterActive;
    private float _limiterCeilingLinear = 1f;

    public SoundboardMusicProcessor(int sampleRate = AudioClipDecoder.TargetSampleRate)
    {
        _sampleRate = Math.Max(8000, sampleRate);
        _tailSettleFrames = _sampleRate / 2;
        _compAttackCoeff = MathF.Exp(-1f / (_sampleRate * 0.015f));
        _compReleaseCoeff = MathF.Exp(-1f / (_sampleRate * 0.180f));
        _limiterReleaseCoeff = MathF.Exp(-1f / (_sampleRate * 0.080f));
        _pendingParams = GetPresetParams(MusicProcessingPreset.Off);
    }

    public static MusicProcessorParams GetPresetParams(MusicProcessingPreset preset) => preset switch
    {
        MusicProcessingPreset.VoiceChat => new MusicProcessorParams(
            MusicProcessingPreset.VoiceChat, 80f, true, -1.5f, 1.0f, -1.0f, true, 0.45f, true, -1.5f),
        MusicProcessingPreset.Warm => new MusicProcessorParams(
            MusicProcessingPreset.Warm, 70f, true, 1.0f, -2.5f, -2.0f, true, 0.35f, true, -1.5f),
        MusicProcessingPreset.Clarity => new MusicProcessorParams(
            MusicProcessingPreset.Clarity, 75f, false, -1.0f, 1.5f, 2.0f, true, 0.30f, true, -1.0f),
        MusicProcessingPreset.Custom => new MusicProcessorParams(
            MusicProcessingPreset.Custom, 80f, true, -1.5f, 1.0f, -1.0f, true, 0.45f, true, -1.5f),
        _ => new MusicProcessorParams(
            MusicProcessingPreset.Off, 80f, true, -1.5f, 1.0f, -1.0f, true, 0.45f, true, -1.5f)
    };

    public void Configure(AppSettings settings)
    {
        if (settings.MusicPreset == MusicProcessingPreset.Off)
        {
            Configure(GetPresetParams(MusicProcessingPreset.Off));
            return;
        }

        if (settings.MusicPreset is MusicProcessingPreset.VoiceChat or MusicProcessingPreset.Warm or MusicProcessingPreset.Clarity)
        {
            Configure(GetPresetParams(settings.MusicPreset));
            return;
        }

        Configure(new MusicProcessorParams(
            MusicProcessingPreset.Custom,
            Math.Clamp(settings.MusicHighPassHz, 0f, 180f),
            settings.MusicHighCutEnabled,
            Math.Clamp(settings.MusicBassDb, -12f, 12f),
            Math.Clamp(settings.MusicMidDb, -12f, 12f),
            Math.Clamp(settings.MusicTrebleDb, -12f, 12f),
            settings.MusicCompressorEnabled,
            Math.Clamp(settings.MusicCompressorStrength, 0f, 1f),
            settings.MusicLimiterEnabled,
            Math.Clamp(settings.MusicLimiterCeilingDb, -6f, -0.1f)));
    }

    public void Configure(MusicProcessorParams parameters)
    {
        Volatile.Write(ref _pendingParams, parameters);
    }

    public void Process(Span<float> stereoInterleaved) => Process(stereoInterleaved, inputKnownSilent: false);

    public void Process(Span<float> stereoInterleaved, bool inputKnownSilent)
    {
        var p = Volatile.Read(ref _pendingParams);
        if (p.Preset == MusicProcessingPreset.Off)
        {
            if (_wasActive)
            {
                ResetState();
                _wasActive = false;
                _appliedParams = p;
            }
            _isIdle = true;
            _silentTailFrames = 0;
            return;
        }

        if (!Equals(p, _appliedParams))
        {
            UpdateCoefficients(p);
            _appliedParams = p;
        }

        if (inputKnownSilent)
        {
            if (_isIdle) return;
        }
        else
        {
            _isIdle = false;
            _silentTailFrames = 0;
        }

        _wasActive = true;

        for (int i = 0; i + 1 < stereoInterleaved.Length; i += 2)
        {
            float l = stereoInterleaved[i];
            float r = stereoInterleaved[i + 1];

            if (_hpf.Enabled) _hpf.ProcessFrame(ref l, ref r);
            if (_bass.Enabled) _bass.ProcessFrame(ref l, ref r);
            if (_mid.Enabled) _mid.ProcessFrame(ref l, ref r);
            if (_treble.Enabled) _treble.ProcessFrame(ref l, ref r);
            if (_highCut.Enabled) _highCut.ProcessFrame(ref l, ref r);

            if (_compActive)
            {
                float det = MathF.Max(MathF.Abs(l), MathF.Abs(r));
                float coeff = det > _compEnvelope ? _compAttackCoeff : _compReleaseCoeff;
                _compEnvelope = det + coeff * (_compEnvelope - det);

                float envDb = AudioMath.LinearToDb(_compEnvelope);
                float gainDb = ComputeSoftKneeGainDb(envDb, _compThresholdDb, _compRatio, 6f);
                float compGain = AudioMath.DbToLinear(gainDb) * _compMakeupLinear;
                l *= compGain;
                r *= compGain;
            }

            if (_limiterActive)
            {
                float peak = MathF.Max(MathF.Abs(l), MathF.Abs(r));
                float targetGain = peak > _limiterCeilingLinear ? _limiterCeilingLinear / peak : 1f;
                if (targetGain < _limiterGain)
                {
                    _limiterGain = targetGain;
                }
                else
                {
                    _limiterGain = targetGain + _limiterReleaseCoeff * (_limiterGain - targetGain);
                }
                l *= _limiterGain;
                r *= _limiterGain;
            }

            if (!float.IsFinite(l) || !float.IsFinite(r))
            {
                l = 0f;
                r = 0f;
                ResetState();
            }

            stereoInterleaved[i] = l;
            stereoInterleaved[i + 1] = r;
        }

        if (inputKnownSilent)
        {
            _silentTailFrames += stereoInterleaved.Length / 2;
            if (_silentTailFrames >= _tailSettleFrames)
            {
                ResetState();
                _isIdle = true;
            }
        }
    }

    private void UpdateCoefficients(MusicProcessorParams p)
    {
        float nyquistSafe = _sampleRate * 0.45f;

        if (p.HighPassHz >= 25f)
        {
            _hpf.SetHighPass(_sampleRate, Math.Min(p.HighPassHz, nyquistSafe), ButterworthQ);
        }
        else
        {
            _hpf.DisableAndReset();
        }

        if (MathF.Abs(p.BassDb) >= 0.05f)
        {
            _bass.SetLowShelf(_sampleRate, Math.Min(BassHz, nyquistSafe), 0.85f, Math.Clamp(p.BassDb, -12f, 12f));
        }
        else
        {
            _bass.DisableAndReset();
        }

        if (MathF.Abs(p.MidDb) >= 0.05f)
        {
            _mid.SetPeaking(_sampleRate, Math.Min(MidHz, nyquistSafe), 0.9f, Math.Clamp(p.MidDb, -12f, 12f));
        }
        else
        {
            _mid.DisableAndReset();
        }

        if (MathF.Abs(p.TrebleDb) >= 0.05f)
        {
            _treble.SetHighShelf(_sampleRate, Math.Min(TrebleHz, nyquistSafe), 0.85f, Math.Clamp(p.TrebleDb, -12f, 12f));
        }
        else
        {
            _treble.DisableAndReset();
        }

        if (p.HighCutEnabled && HighCutHz < nyquistSafe)
        {
            _highCut.SetLowPass(_sampleRate, HighCutHz, ButterworthQ);
        }
        else
        {
            _highCut.DisableAndReset();
        }

        float s = Math.Clamp(p.CompressorStrength, 0f, 1f);
        _compActive = p.CompressorEnabled && s > 0.01f;
        if (_compActive)
        {
            _compThresholdDb = -10f - s * 14f;
            _compRatio = 1.5f + s * 4.5f;
            float makeupDb = Math.Clamp((-_compThresholdDb - 10f) * (1f - 1f / _compRatio) * 0.45f, 0f, 6f);
            _compMakeupLinear = AudioMath.DbToLinear(makeupDb);
        }
        else
        {
            _compEnvelope = 0f;
            _compMakeupLinear = 1f;
        }

        _limiterActive = p.LimiterEnabled;
        if (_limiterActive)
        {
            _limiterCeilingLinear = AudioMath.DbToLinear(Math.Clamp(p.LimiterCeilingDb, -6f, -0.1f));
        }
        else
        {
            _limiterGain = 1f;
        }
    }

    private static float ComputeSoftKneeGainDb(float inputDb, float thresholdDb, float ratio, float kneeDb)
    {
        float halfKnee = kneeDb * 0.5f;
        float overshoot = inputDb - thresholdDb;
        float slope = 1f - 1f / ratio;

        if (overshoot <= -halfKnee)
        {
            return 0f;
        }
        if (overshoot < halfKnee)
        {
            float t = overshoot + halfKnee;
            return -slope * (t * t) / (2f * kneeDb);
        }
        return -slope * overshoot;
    }

    private void ResetState()
    {
        _hpf.ResetState();
        _bass.ResetState();
        _mid.ResetState();
        _treble.ResetState();
        _highCut.ResetState();
        _compEnvelope = 0f;
        _limiterGain = 1f;
        _silentTailFrames = 0;
    }

    private struct BiquadStage
    {
        public bool Enabled;
        private float _b0, _b1, _b2, _a1, _a2;
        private float _z1L, _z2L, _z1R, _z2R;

        public void DisableAndReset()
        {
            Enabled = false;
            ResetState();
        }

        public void ResetState()
        {
            _z1L = 0f;
            _z2L = 0f;
            _z1R = 0f;
            _z2R = 0f;
        }

        public void ProcessFrame(ref float l, ref float r)
        {
            float outL = _b0 * l + _z1L;
            float nextZ1L = _b1 * l - _a1 * outL + _z2L;
            float nextZ2L = _b2 * l - _a2 * outL;

            float outR = _b0 * r + _z1R;
            float nextZ1R = _b1 * r - _a1 * outR + _z2R;
            float nextZ2R = _b2 * r - _a2 * outR;

            _z1L = MathF.Abs(nextZ1L) < 1e-18f ? 0f : nextZ1L;
            _z2L = MathF.Abs(nextZ2L) < 1e-18f ? 0f : nextZ2L;
            _z1R = MathF.Abs(nextZ1R) < 1e-18f ? 0f : nextZ1R;
            _z2R = MathF.Abs(nextZ2R) < 1e-18f ? 0f : nextZ2R;

            l = outL;
            r = outR;
        }

        public void SetHighPass(int sampleRate, float freqHz, float q)
        {
            float w0 = 2f * MathF.PI * freqHz / sampleRate;
            float cosW0 = MathF.Cos(w0);
            float alpha = MathF.Sin(w0) / (2f * q);
            float a0 = 1f + alpha;

            SetNormalized(
                (1f + cosW0) * 0.5f,
                -(1f + cosW0),
                (1f + cosW0) * 0.5f,
                a0,
                -2f * cosW0,
                1f - alpha);
        }

        public void SetLowPass(int sampleRate, float freqHz, float q)
        {
            float w0 = 2f * MathF.PI * freqHz / sampleRate;
            float cosW0 = MathF.Cos(w0);
            float alpha = MathF.Sin(w0) / (2f * q);
            float a0 = 1f + alpha;

            SetNormalized(
                (1f - cosW0) * 0.5f,
                1f - cosW0,
                (1f - cosW0) * 0.5f,
                a0,
                -2f * cosW0,
                1f - alpha);
        }

        public void SetPeaking(int sampleRate, float freqHz, float q, float gainDb)
        {
            float a = MathF.Pow(10f, gainDb / 40f);
            float w0 = 2f * MathF.PI * freqHz / sampleRate;
            float cosW0 = MathF.Cos(w0);
            float alpha = MathF.Sin(w0) / (2f * q);
            float a0 = 1f + alpha / a;

            SetNormalized(
                1f + alpha * a,
                -2f * cosW0,
                1f - alpha * a,
                a0,
                -2f * cosW0,
                1f - alpha / a);
        }

        public void SetLowShelf(int sampleRate, float freqHz, float shelfSlope, float gainDb)
        {
            float a = MathF.Pow(10f, gainDb / 40f);
            float w0 = 2f * MathF.PI * freqHz / sampleRate;
            float cosW0 = MathF.Cos(w0);
            float sinW0 = MathF.Sin(w0);
            float alpha = sinW0 * 0.5f * MathF.Sqrt((a + 1f / a) * (1f / shelfSlope - 1f) + 2f);
            float twoSqrtAAlpha = 2f * MathF.Sqrt(a) * alpha;

            float b0 = a * ((a + 1f) - (a - 1f) * cosW0 + twoSqrtAAlpha);
            float b1 = 2f * a * ((a - 1f) - (a + 1f) * cosW0);
            float b2 = a * ((a + 1f) - (a - 1f) * cosW0 - twoSqrtAAlpha);
            float a0 = (a + 1f) + (a - 1f) * cosW0 + twoSqrtAAlpha;
            float a1 = -2f * ((a - 1f) + (a + 1f) * cosW0);
            float a2 = (a + 1f) + (a - 1f) * cosW0 - twoSqrtAAlpha;

            SetNormalized(b0, b1, b2, a0, a1, a2);
        }

        public void SetHighShelf(int sampleRate, float freqHz, float shelfSlope, float gainDb)
        {
            float a = MathF.Pow(10f, gainDb / 40f);
            float w0 = 2f * MathF.PI * freqHz / sampleRate;
            float cosW0 = MathF.Cos(w0);
            float sinW0 = MathF.Sin(w0);
            float alpha = sinW0 * 0.5f * MathF.Sqrt((a + 1f / a) * (1f / shelfSlope - 1f) + 2f);
            float twoSqrtAAlpha = 2f * MathF.Sqrt(a) * alpha;

            float b0 = a * ((a + 1f) + (a - 1f) * cosW0 + twoSqrtAAlpha);
            float b1 = -2f * a * ((a - 1f) + (a + 1f) * cosW0);
            float b2 = a * ((a + 1f) + (a - 1f) * cosW0 - twoSqrtAAlpha);
            float a0 = (a + 1f) - (a - 1f) * cosW0 + twoSqrtAAlpha;
            float a1 = 2f * ((a - 1f) - (a + 1f) * cosW0);
            float a2 = (a + 1f) - (a - 1f) * cosW0 - twoSqrtAAlpha;

            SetNormalized(b0, b1, b2, a0, a1, a2);
        }

        private void SetNormalized(float b0, float b1, float b2, float a0, float a1, float a2)
        {
            float invA0 = 1f / a0;
            _b0 = b0 * invA0;
            _b1 = b1 * invA0;
            _b2 = b2 * invA0;
            _a1 = a1 * invA0;
            _a2 = a2 * invA0;
            Enabled = true;
        }
    }
}
