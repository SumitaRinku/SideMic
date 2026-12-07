using NAudio.Wave;
using SideMic.App.Models;

namespace SideMic.App.Audio;

public sealed class ClipPlaybackVoice : ISampleProvider, IDisposable
{
    private const int SampleRate = AudioClipDecoder.TargetSampleRate;
    private const int Channels = AudioClipDecoder.TargetChannels;

    private readonly object _stateLock = new();
    private readonly WaveStream? _ownedStream;
    private readonly ISampleProvider? _streamProvider;
    private readonly float[]? _cachedSamples;
    private readonly RawSegmentProvider _segmentProvider;
    private readonly SoundTouchSampleProvider? _soundTouch;
    private readonly double _totalDurationSec;

    private long _cursorFrame;
    private long _startFrame;
    private long _endFrame;
    private long _fadeInFrames;
    private long _fadeOutFrames;
    private float _gainLinear;
    private double _speed;
    private double _pitchSemitones;
    private bool _loop;
    private volatile bool _isPaused;
    private volatile bool _isFinished;

    // SoundTouch is not thread-safe: UI-thread edits are queued here and applied on the audio thread.
    private double _pendingSpeed = double.NaN;
    private double _pendingPitch = double.NaN;
    private volatile bool _pendingSoundTouchReset;
    private volatile bool _pendingParamChange;

    private bool _attackFading;
    private int _attackFadeElapsedFrames;
    private int _attackFadeTotalFrames;

    private bool _releaseFading;
    private bool _releaseEqualPower;
    private float _releaseStartGain = 1f;
    private int _releaseFadeRemainingFrames;
    private int _releaseFadeTotalFrames;

    public string VoiceId { get; } = Guid.NewGuid().ToString("N");
    public string ClipId { get; }
    public string Name { get; set; }
    public string Color { get; set; }
    public bool IsLocalPreviewOnly { get; }
    public bool IsPaused => _isPaused;
    public bool IsLooping => _loop;
    public bool IsFinished => _isFinished;
    public bool IsFadingOut
    {
        get { lock (_stateLock) return _releaseFading; }
    }
    public double DurationSec => _totalDurationSec;
    public double TrimStartSec { get; private set; }
    public double TrimEndSec { get; private set; }

    public double PositionSec
    {
        get
        {
            long frame = Volatile.Read(ref _cursorFrame);
            return frame / (double)SampleRate;
        }
    }

    public WaveFormat WaveFormat => AudioClipDecoder.CanonicalFormat;

    public static ClipPlaybackVoice Create(SoundClip clip, AudioClipDecoder decoder, bool localPreviewOnly, string? color = null)
    {
        // Single lookup: two separate lookups could race with LRU eviction in between.
        var cached = decoder.TryGetCachedSamples(clip.FilePath);
        if (cached is not null)
        {
            return new ClipPlaybackVoice(clip, cached, default, localPreviewOnly, color);
        }

        var stream = decoder.OpenCanonicalStream(clip.FilePath);
        if (clip.DurationSec > 0 && clip.DurationSec <= AudioClipDecoder.MaxCachedClipSeconds)
        {
            decoder.WarmCacheAsync(clip.FilePath);
        }
        return new ClipPlaybackVoice(clip, null, stream, localPreviewOnly, color);
    }

    internal ClipPlaybackVoice(
        SoundClip clip,
        float[]? cachedSamples,
        (WaveStream Stream, ISampleProvider Provider) streamTuple,
        bool localPreviewOnly,
        string? color = null)
    {
        ClipId = clip.Id;
        Name = clip.Name;
        Color = color ?? clip.Color;
        IsLocalPreviewOnly = localPreviewOnly;
        _cachedSamples = cachedSamples;
        _ownedStream = streamTuple.Stream;
        _streamProvider = streamTuple.Provider;

        _totalDurationSec = cachedSamples is not null
            ? cachedSamples.Length / (double)(SampleRate * Channels)
            : (clip.DurationSec > 0 ? clip.DurationSec : (_ownedStream?.TotalTime.TotalSeconds ?? 0));

        _segmentProvider = new RawSegmentProvider(this);
        _speed = Math.Clamp(clip.Speed, 0.5, 2.0);
        _pitchSemitones = Math.Clamp(clip.PitchSemitones, -12.0, 12.0);

        // Always present so speed/pitch can be changed live from the editor; it bypasses itself at 1.0x / 0 st.
        _soundTouch = new SoundTouchSampleProvider(_segmentProvider, _speed, _pitchSemitones);

        UpdateClipParameters(clip, color);
        _cursorFrame = _startFrame;
    }

    /// <param name="color">The color to show for this sound; defaults to <see cref="SoundClip.Color"/>.</param>
    public void UpdateClipParameters(SoundClip clip, string? color = null)
    {
        lock (_stateLock)
        {
            Name = clip.Name;
            Color = color ?? clip.Color;
            _gainLinear = AudioMath.DbToLinear(Math.Clamp(clip.GainDb, -24f, 18f));
            _loop = clip.Loop;

            _pendingSpeed = Math.Clamp(clip.Speed, 0.5, 2.0);
            _pendingPitch = Math.Clamp(clip.PitchSemitones, -12.0, 12.0);
            _pendingParamChange = true;

            double maxDur = _totalDurationSec > 0 ? _totalDurationSec : 36000;
            TrimStartSec = Math.Clamp(clip.TrimStartSec, 0, Math.Max(0, maxDur - 0.05));
            double rawEnd = clip.TrimEndSec > 0 ? clip.TrimEndSec : maxDur;
            double minEnd = Math.Min(maxDur, TrimStartSec + 0.05);
            TrimEndSec = Math.Clamp(rawEnd, minEnd, maxDur);

            _startFrame = (long)Math.Round(TrimStartSec * SampleRate);
            _endFrame = _cachedSamples is not null
                ? Math.Min(_cachedSamples.Length / Channels, (long)Math.Round(TrimEndSec * SampleRate))
                : (long)Math.Round(TrimEndSec * SampleRate);

            if (_endFrame <= _startFrame)
            {
                _endFrame = _startFrame + 1;
            }

            long spanFrames = _endFrame - _startFrame;
            _fadeInFrames = Math.Min(spanFrames / 2, (long)Math.Round(Math.Max(0, clip.FadeInSec) * SampleRate));
            _fadeOutFrames = Math.Min(spanFrames / 2, (long)Math.Round(Math.Max(0, clip.FadeOutSec) * SampleRate));

            if (_cursorFrame < _startFrame)
            {
                SeekInternal(TrimStartSec);
            }
        }
    }

    public void SetPaused(bool paused)
    {
        _isPaused = paused;
    }

    public void TogglePaused()
    {
        _isPaused = !_isPaused;
    }

    public void Seek(double positionSec)
    {
        lock (_stateLock)
        {
            SeekInternal(positionSec);
        }
    }

    public void Restart()
    {
        lock (_stateLock)
        {
            _attackFading = false;
            _releaseFading = false;
            _releaseStartGain = 1f;
            _isFinished = false;
            _isPaused = false;
            SeekInternal(TrimStartSec);
        }
    }

    public void TriggerAttackFade(double fadeMs)
    {
        lock (_stateLock)
        {
            if (_isFinished || fadeMs <= 1.0) return;
            _attackFadeTotalFrames = Math.Max(1, (int)Math.Round(fadeMs * 0.001 * SampleRate));
            _attackFadeElapsedFrames = 0;
            _attackFading = true;
        }
    }

    public void TriggerReleaseFade(double fadeMs = 20.0, bool equalPower = false, bool forceShorten = false)
    {
        lock (_stateLock)
        {
            if (_isFinished) return;
            if (_isPaused)
            {
                _attackFading = false;
                _releaseFading = false;
                _isPaused = false;
                _isFinished = true;
                return;
            }
            if (_releaseFading && !forceShorten) return;

            float currentGain = 1f;
            if (_releaseFading && _releaseFadeTotalFrames > 0)
            {
                float ratio = Math.Clamp(_releaseFadeRemainingFrames / (float)_releaseFadeTotalFrames, 0f, 1f);
                currentGain = _releaseStartGain * (_releaseEqualPower
                    ? MathF.Cos(0.5f * MathF.PI * (1f - ratio))
                    : ratio);
            }
            else if (_attackFading && _attackFadeTotalFrames > 0)
            {
                float t = Math.Clamp(_attackFadeElapsedFrames / (float)_attackFadeTotalFrames, 0f, 1f);
                currentGain = MathF.Sin(0.5f * MathF.PI * t);
            }

            _attackFading = false;
            _releaseStartGain = currentGain;
            _releaseEqualPower = equalPower;
            _releaseFadeTotalFrames = Math.Max(1, (int)Math.Round(fadeMs * 0.001 * SampleRate));
            _releaseFadeRemainingFrames = _releaseFadeTotalFrames;
            _releaseFading = true;
        }
    }

    public int Read(float[] buffer, int offset, int count)
    {
        if (_isFinished) return 0;

        if (_isPaused)
        {
            Array.Clear(buffer, offset, count);
            return count;
        }

        ApplyPendingSoundTouchChanges();

        ISampleProvider active = _soundTouch is not null ? _soundTouch : _segmentProvider;
        int read = active.Read(buffer, offset, count);

        if (read <= 0)
        {
            _isFinished = true;
            return 0;
        }

        lock (_stateLock)
        {
            if (_attackFading)
            {
                for (int i = 0; i + 1 < read; i += Channels)
                {
                    if (_attackFadeElapsedFrames < _attackFadeTotalFrames)
                    {
                        float t = _attackFadeElapsedFrames / (float)_attackFadeTotalFrames;
                        float env = MathF.Sin(0.5f * MathF.PI * t);
                        buffer[offset + i] *= env;
                        buffer[offset + i + 1] *= env;
                        _attackFadeElapsedFrames++;
                    }
                    else
                    {
                        _attackFading = false;
                        break;
                    }
                }
            }

            if (_releaseFading)
            {
                for (int i = 0; i + 1 < read; i += Channels)
                {
                    float env = 0f;
                    if (_releaseFadeRemainingFrames > 0)
                    {
                        float ratio = _releaseFadeRemainingFrames / (float)_releaseFadeTotalFrames;
                        env = _releaseStartGain * (_releaseEqualPower
                            ? MathF.Cos(0.5f * MathF.PI * (1f - ratio))
                            : ratio);
                        _releaseFadeRemainingFrames--;
                    }
                    buffer[offset + i] *= env;
                    buffer[offset + i + 1] *= env;
                }
                if (_releaseFadeRemainingFrames <= 0)
                {
                    _isFinished = true;
                }
            }
        }

        return read;
    }

    private void ApplyPendingSoundTouchChanges()
    {
        if (_soundTouch is null) return;
        if (!_pendingParamChange && !_pendingSoundTouchReset) return;

        lock (_stateLock)
        {
            if (_pendingParamChange)
            {
                _pendingParamChange = false;
                if (!double.IsNaN(_pendingSpeed)) _soundTouch.Speed = _pendingSpeed;
                if (!double.IsNaN(_pendingPitch)) _soundTouch.PitchSemitones = _pendingPitch;
            }
            if (_pendingSoundTouchReset)
            {
                _pendingSoundTouchReset = false;
                _soundTouch.Reset();
            }
        }
    }

    private void SeekInternal(double positionSec)
    {
        double clamped = Math.Clamp(positionSec, TrimStartSec, Math.Max(TrimStartSec, TrimEndSec - 0.01));
        long targetFrame = (long)Math.Round(clamped * SampleRate);
        _cursorFrame = targetFrame;
        // Loop wrap happens on the audio thread inside SoundTouch's own read; resetting there would drop
        // the processed tail, so only UI-initiated seeks request a reset (applied on the next audio read).
        if (!_inAudioRead) _pendingSoundTouchReset = true;

        if (_ownedStream is not null && _ownedStream.CanSeek)
        {
            _ownedStream.CurrentTime = TimeSpan.FromSeconds(clamped);
        }
    }

    private bool _inAudioRead;

    private int ReadRawSegment(float[] buffer, int offset, int count)
    {
        lock (_stateLock)
        {
            if (_isFinished) return 0;
            _inAudioRead = true;
            try
            {
                return ReadRawSegmentLocked(buffer, offset, count);
            }
            finally
            {
                _inAudioRead = false;
            }
        }
    }

    private int ReadRawSegmentLocked(float[] buffer, int offset, int count)
    {
        {

            int samplesWritten = 0;
            int framesRequested = count / Channels;

            while (samplesWritten < framesRequested * Channels)
            {
                if (_cursorFrame >= _endFrame)
                {
                    if (_loop)
                    {
                        SeekInternal(TrimStartSec);
                    }
                    else
                    {
                        break;
                    }
                }

                long framesAvailable = _endFrame - _cursorFrame;
                int framesToRead = (int)Math.Min(framesAvailable, framesRequested - (samplesWritten / Channels));
                if (framesToRead <= 0) break;

                int samplesToRead = framesToRead * Channels;
                int actuallyReadSamples;

                if (_cachedSamples is not null)
                {
                    long srcIndex = _cursorFrame * Channels;
                    long remaining = _cachedSamples.Length - srcIndex;
                    actuallyReadSamples = (int)Math.Min(samplesToRead, Math.Max(0, remaining));
                    if (actuallyReadSamples > 0)
                    {
                        Array.Copy(_cachedSamples, srcIndex, buffer, offset + samplesWritten, actuallyReadSamples);
                    }
                }
                else if (_streamProvider is not null)
                {
                    actuallyReadSamples = _streamProvider.Read(buffer, offset + samplesWritten, samplesToRead);
                }
                else
                {
                    actuallyReadSamples = 0;
                }

                if (actuallyReadSamples <= 0)
                {
                    if (_loop && _cursorFrame > _startFrame)
                    {
                        SeekInternal(TrimStartSec);
                        continue;
                    }
                    break;
                }

                int actualFrames = actuallyReadSamples / Channels;
                for (int f = 0; f < actualFrames; f++)
                {
                    long framePos = _cursorFrame + f;
                    float env = _gainLinear;

                    if (_fadeInFrames > 0)
                    {
                        long into = framePos - _startFrame;
                        if (into < _fadeInFrames)
                        {
                            float t = Math.Clamp(into / (float)_fadeInFrames, 0f, 1f);
                            env *= 0.5f * (1f - MathF.Cos(MathF.PI * t));
                        }
                    }

                    if (_fadeOutFrames > 0)
                    {
                        long remainingOut = _endFrame - framePos;
                        if (remainingOut < _fadeOutFrames)
                        {
                            float t = Math.Clamp(remainingOut / (float)_fadeOutFrames, 0f, 1f);
                            env *= 0.5f * (1f - MathF.Cos(MathF.PI * t));
                        }
                    }

                    int idx = offset + samplesWritten + f * Channels;
                    buffer[idx] *= env;
                    buffer[idx + 1] *= env;
                }

                _cursorFrame += actualFrames;
                samplesWritten += actualFrames * Channels;

                if (actualFrames < framesToRead)
                {
                    if (_loop)
                    {
                        SeekInternal(TrimStartSec);
                    }
                    else
                    {
                        break;
                    }
                }
            }

            if (samplesWritten == 0)
            {
                _isFinished = true;
            }
            return samplesWritten;
        }
    }

    public ActiveVoiceState ToState() => new()
    {
        VoiceId = VoiceId,
        ClipId = ClipId,
        Name = Name,
        Color = Color,
        PositionSec = PositionSec,
        TrimStartSec = TrimStartSec,
        TrimEndSec = TrimEndSec,
        DurationSec = DurationSec,
        IsPaused = IsPaused,
        IsLooping = IsLooping,
        IsLocalPreviewOnly = IsLocalPreviewOnly,
        IsFadingOut = IsFadingOut
    };

    public void Dispose()
    {
        // Taking the state lock guarantees no audio-thread read is inside the stream while it closes;
        // any later read sees _isFinished and returns 0.
        lock (_stateLock)
        {
            _isFinished = true;
            _ownedStream?.Dispose();
        }
    }

    private sealed class RawSegmentProvider(ClipPlaybackVoice owner) : ISampleProvider
    {
        public WaveFormat WaveFormat => AudioClipDecoder.CanonicalFormat;
        public int Read(float[] buffer, int offset, int count) => owner.ReadRawSegment(buffer, offset, count);
    }
}
