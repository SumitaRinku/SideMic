using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using VoxDeck.App.Models;

namespace VoxDeck.App.Audio;

public sealed class StereoToMultiChannelSampleProvider(ISampleProvider source, int targetChannels) : ISampleProvider
{
    private float[] _scratch = new float[8192];

    public WaveFormat WaveFormat { get; } =
        WaveFormat.CreateIeeeFloatWaveFormat(source.WaveFormat.SampleRate, targetChannels);

    public int Read(float[] buffer, int offset, int count)
    {
        int frames = count / targetChannels;
        int stereoSamplesNeeded = frames * 2;
        if (_scratch.Length < stereoSamplesNeeded)
        {
            Array.Resize(ref _scratch, stereoSamplesNeeded);
        }

        int read = source.Read(_scratch, 0, stereoSamplesNeeded);
        int readFrames = read / 2;

        for (int f = 0; f < readFrames; f++)
        {
            int outBase = offset + f * targetChannels;
            buffer[outBase] = _scratch[f * 2];
            buffer[outBase + 1] = _scratch[f * 2 + 1];
            for (int ch = 2; ch < targetChannels; ch++)
            {
                buffer[outBase + ch] = 0f;
            }
        }

        return readFrames * targetChannels;
    }
}

public sealed class AudioEngine : IDisposable
{
    private const int SampleRate = AudioClipDecoder.TargetSampleRate;
    private const int Channels = AudioClipDecoder.TargetChannels;
    private const int MonitorRingMax = (int)(SampleRate * Channels * 0.090);
    private const int MonitorRingTrim = (int)(SampleRate * Channels * 0.032);

    private readonly AudioDeviceService _deviceService;
    private readonly AudioClipDecoder _decoder;
    private readonly MicPassthroughProvider _micProvider = new();
    private readonly FloatRingBuffer _monitorTeeRing = new(SampleRate * Channels / 2);

    private readonly object _voicesLock = new();
    private readonly List<ClipPlaybackVoice> _soundboardVoices = [];
    private readonly List<ClipPlaybackVoice> _localPreviewVoices = [];

    private readonly object _outputLock = new();
    private WasapiOut? _virtualOut;
    private WasapiOut? _monitorOut;
    private string? _activeVirtualRenderId;
    private string? _activeMonitorId;

    private AppSettings _settings = new();
    private readonly System.Threading.Timer _telemetryTimer;

    private float _soundboardPeak;
    private float _soundboardRms;
    private float _virtualOutPeak;
    private float _virtualOutRms;
    private float _monitorPeak;
    private float _monitorRms;
    private float _duckingGain = 1f;
    private volatile bool _duckingActive;
    private volatile bool _windowVisible = true;
    private bool _disposed;

    public event Action<MeterSnapshot>? MetersUpdated;
    public event Action<List<ActiveVoiceState>>? PlaybackStateUpdated;

    public AudioEngine(AudioDeviceService deviceService, AudioClipDecoder decoder)
    {
        _deviceService = deviceService;
        _decoder = decoder;
        _telemetryTimer = new System.Threading.Timer(_ => EmitTelemetry(), null, 40, 40);
    }

    public void SetWindowVisible(bool visible) => _windowVisible = visible;

    public void ApplySettings(AppSettings settings)
    {
        _settings = settings;

        _micProvider.Enabled = settings.MicPassthroughEnabled &&
                               !string.IsNullOrWhiteSpace(settings.PhysicalMicId) &&
                               !string.Equals(settings.PhysicalMicId, settings.TargetVirtualMicId, StringComparison.OrdinalIgnoreCase);
        _micProvider.Muted = settings.MicMuted;
        _micProvider.GainDb = settings.MicGainDb;
        _micProvider.NoiseGateEnabled = settings.NoiseGateEnabled;
        _micProvider.NoiseGateThresholdDb = settings.NoiseGateThresholdDb;

        ReconfigureDevices();
    }

    public void ReconfigureDevices()
    {
        lock (_outputLock)
        {
            if (_disposed) return;

            var inventory = _deviceService.GetInventory();
            string? resolvedVirtualRenderId = ResolveVirtualRenderId(_settings, inventory);

            // Guard against routing virtual capture back into its own render sink
            if (_micProvider.Enabled &&
                !string.IsNullOrWhiteSpace(_settings.PhysicalMicId) &&
                string.Equals(_settings.PhysicalMicId, _settings.TargetVirtualMicId, StringComparison.OrdinalIgnoreCase))
            {
                _micProvider.Enabled = false;
            }

            if (_micProvider.Enabled && !string.IsNullOrWhiteSpace(_settings.PhysicalMicId))
            {
                using var micDev = _deviceService.GetDeviceById(_settings.PhysicalMicId);
                _micProvider.SetCaptureDevice(micDev);
            }
            else
            {
                _micProvider.SetCaptureDevice(null);
            }

            ConfigureVirtualOutputLocked(resolvedVirtualRenderId);
            ConfigureMonitorOutputLocked(_settings.MonitorEnabled ? _settings.MonitorDeviceId : null, resolvedVirtualRenderId);
        }
    }

    private static string? ResolveVirtualRenderId(AppSettings settings, DeviceInventory inventory)
    {
        if (settings.ManualRenderMode && !string.IsNullOrWhiteSpace(settings.TargetVirtualRenderId))
        {
            return settings.TargetVirtualRenderId;
        }

        if (!string.IsNullOrWhiteSpace(settings.TargetVirtualMicId))
        {
            var pair = inventory.VirtualPairs.FirstOrDefault(p =>
                string.Equals(p.CaptureDevice.Id, settings.TargetVirtualMicId, StringComparison.OrdinalIgnoreCase));
            if (pair?.RenderDevice is not null)
            {
                return pair.RenderDevice.Id;
            }
        }

        if (!string.IsNullOrWhiteSpace(settings.TargetVirtualRenderId))
        {
            return settings.TargetVirtualRenderId;
        }

        return inventory.VirtualPairs.FirstOrDefault(p => p.RenderDevice is not null)?.RenderDevice?.Id;
    }

    private void ConfigureVirtualOutputLocked(string? renderDeviceId)
    {
        if (string.Equals(_activeVirtualRenderId, renderDeviceId, StringComparison.OrdinalIgnoreCase) &&
            (_virtualOut is not null || string.IsNullOrWhiteSpace(renderDeviceId)))
        {
            return;
        }

        DisposeOut(ref _virtualOut);
        _activeVirtualRenderId = null;
        _monitorTeeRing.Clear();

        if (string.IsNullOrWhiteSpace(renderDeviceId)) return;

        using var dev = _deviceService.GetDeviceById(renderDeviceId);
        if (dev is null) return;

        try
        {
            var masterBus = new VirtualBusProvider(this);
            var safe = CreateWasapiSafeProvider(masterBus, dev);
            var output = new WasapiOut(dev, AudioClientShareMode.Shared, true, 40);
            output.Init(safe);
            output.Play();
            _virtualOut = output;
            _activeVirtualRenderId = renderDeviceId;
        }
        catch
        {
            DisposeOut(ref _virtualOut);
            _activeVirtualRenderId = null;
        }
    }

    private void ConfigureMonitorOutputLocked(string? monitorDeviceId, string? virtualRenderId)
    {
        // Guard against feedback: never monitor into the virtual cable sink
        if (!string.IsNullOrWhiteSpace(monitorDeviceId) &&
            string.Equals(monitorDeviceId, virtualRenderId, StringComparison.OrdinalIgnoreCase))
        {
            monitorDeviceId = null;
        }

        if (string.IsNullOrWhiteSpace(monitorDeviceId) && _settings.MonitorEnabled)
        {
            using var def = _deviceService.GetDefaultRenderDevice();
            if (def is not null && !string.Equals(def.ID, virtualRenderId, StringComparison.OrdinalIgnoreCase))
            {
                monitorDeviceId = def.ID;
            }
        }

        if (string.Equals(_activeMonitorId, monitorDeviceId, StringComparison.OrdinalIgnoreCase) &&
            (_monitorOut is not null || string.IsNullOrWhiteSpace(monitorDeviceId)))
        {
            return;
        }

        DisposeOut(ref _monitorOut);
        _activeMonitorId = null;
        _monitorTeeRing.Clear();

        if (string.IsNullOrWhiteSpace(monitorDeviceId)) return;

        using var dev = _deviceService.GetDeviceById(monitorDeviceId);
        if (dev is null) return;

        try
        {
            var monitorBus = new MonitorBusProvider(this);
            var safe = CreateWasapiSafeProvider(monitorBus, dev);
            var output = new WasapiOut(dev, AudioClientShareMode.Shared, true, 40);
            output.Init(safe);
            output.Play();
            _monitorOut = output;
            _activeMonitorId = monitorDeviceId;
        }
        catch
        {
            DisposeOut(ref _monitorOut);
            _activeMonitorId = null;
        }
    }

    public static ISampleProvider CreateWasapiSafeProvider(ISampleProvider stereo48k, MMDevice device)
    {
        WaveFormat mix;
        try
        {
            mix = device.AudioClient.MixFormat;
        }
        catch
        {
            return stereo48k;
        }

        ISampleProvider adapted = stereo48k;
        if (mix.SampleRate != SampleRate)
        {
            adapted = new WdlResamplingSampleProvider(adapted, mix.SampleRate);
        }

        if (mix.Channels == 1)
        {
            adapted = new StereoToMonoSampleProvider(adapted);
        }
        else if (mix.Channels > 2)
        {
            adapted = new StereoToMultiChannelSampleProvider(adapted, mix.Channels);
        }

        return adapted;
    }

    public string PlayClip(SoundClip clip, bool localPreviewOnly = false, bool forceRestart = false)
    {
        if (!File.Exists(clip.FilePath))
        {
            throw new FileNotFoundException($"音频文件不存在: {clip.FilePath}", clip.FilePath);
        }

        if (!localPreviewOnly)
        {
            if (clip.PlayMode == PlayMode.Exclusive)
            {
                FadeOutSoundboardVoices(20.0);
            }
            else if (clip.PlayMode == PlayMode.Restart || forceRestart)
            {
                lock (_voicesLock)
                {
                    var existing = _soundboardVoices.FirstOrDefault(v => v.ClipId == clip.Id);
                    if (existing is not null)
                    {
                        existing.UpdateClipParameters(clip);
                        existing.Restart();
                        EmitPlaybackState();
                        return existing.VoiceId;
                    }
                }
            }
            else if (clip.PlayMode == PlayMode.Hold)
            {
                lock (_voicesLock)
                {
                    var existing = _soundboardVoices.FirstOrDefault(v => v.ClipId == clip.Id && !v.IsFinished);
                    if (existing is not null)
                    {
                        return existing.VoiceId;
                    }
                }
            }
        }
        else
        {
            FadeOutList(_localPreviewVoices, 15.0);
        }

        var voice = new ClipPlaybackVoice(clip, _decoder, localPreviewOnly);
        lock (_voicesLock)
        {
            if (localPreviewOnly)
            {
                _localPreviewVoices.Add(voice);
            }
            else
            {
                _soundboardVoices.Add(voice);
            }
        }

        EmitPlaybackState();
        return voice.VoiceId;
    }

    public void ReleaseHoldClip(string clipId)
    {
        lock (_voicesLock)
        {
            foreach (var v in _soundboardVoices)
            {
                if (v.ClipId == clipId)
                {
                    v.TriggerReleaseFade(22.0);
                }
            }
        }
    }

    public void StopClip(string clipIdOrVoiceId)
    {
        lock (_voicesLock)
        {
            foreach (var v in _soundboardVoices)
            {
                if (v.ClipId == clipIdOrVoiceId || v.VoiceId == clipIdOrVoiceId)
                {
                    v.TriggerReleaseFade(18.0);
                }
            }
            foreach (var v in _localPreviewVoices)
            {
                if (v.ClipId == clipIdOrVoiceId || v.VoiceId == clipIdOrVoiceId)
                {
                    v.TriggerReleaseFade(18.0);
                }
            }
        }
    }

    public void StopAll()
    {
        FadeOutSoundboardVoices(18.0);
        FadeOutList(_localPreviewVoices, 18.0);
        EmitPlaybackState();
    }

    public void TogglePause(string? voiceId = null)
    {
        lock (_voicesLock)
        {
            ClipPlaybackVoice? target = null;
            if (!string.IsNullOrWhiteSpace(voiceId))
            {
                target = _soundboardVoices.FirstOrDefault(v => v.VoiceId == voiceId)
                         ?? _localPreviewVoices.FirstOrDefault(v => v.VoiceId == voiceId);
            }
            else
            {
                target = _soundboardVoices.LastOrDefault() ?? _localPreviewVoices.LastOrDefault();
            }
            target?.TogglePaused();
        }
        EmitPlaybackState();
    }

    public void SeekVoice(string voiceId, double positionSec)
    {
        lock (_voicesLock)
        {
            var target = _soundboardVoices.FirstOrDefault(v => v.VoiceId == voiceId)
                         ?? _localPreviewVoices.FirstOrDefault(v => v.VoiceId == voiceId);
            target?.Seek(positionSec);
        }
        EmitPlaybackState();
    }

    public void RefreshLiveClipParameters(SoundClip updated)
    {
        lock (_voicesLock)
        {
            foreach (var v in _soundboardVoices)
            {
                if (v.ClipId == updated.Id) v.UpdateClipParameters(updated);
            }
            foreach (var v in _localPreviewVoices)
            {
                if (v.ClipId == updated.Id) v.UpdateClipParameters(updated);
            }
        }
    }

    public List<ActiveVoiceState> GetActiveVoices()
    {
        lock (_voicesLock)
        {
            var list = new List<ActiveVoiceState>(_soundboardVoices.Count + _localPreviewVoices.Count);
            foreach (var v in _soundboardVoices)
            {
                if (!v.IsFinished) list.Add(v.ToState());
            }
            foreach (var v in _localPreviewVoices)
            {
                if (!v.IsFinished) list.Add(v.ToState());
            }
            return list;
        }
    }

    private void FadeOutSoundboardVoices(double fadeMs) => FadeOutList(_soundboardVoices, fadeMs);

    private void FadeOutList(List<ClipPlaybackVoice> list, double fadeMs)
    {
        lock (_voicesLock)
        {
            foreach (var v in list)
            {
                v.TriggerReleaseFade(fadeMs);
            }
        }
    }

    private int ReadVirtualMasterBus(float[] buffer, int offset, int count)
    {
        var sbBuf = new float[count];
        MixVoices(_soundboardVoices, sbBuf, count);

        float[] micBuf = new float[count];
        _micProvider.Read(micBuf, 0, count);

        // Compute ducking envelope when real mic is speaking
        float micRms = _micProvider.Rms;
        bool speaking = _micProvider.Enabled && !_settings.MicMuted && micRms > AudioMath.DbToLinear(-38f);
        float targetDuck = (_settings.DuckingEnabled && speaking)
            ? AudioMath.DbToLinear(Math.Clamp(_settings.DuckingAmountDb, -30f, 0f))
            : 1.0f;
        _duckingActive = _settings.DuckingEnabled && speaking;

        float attackStep = 1f / (SampleRate * 0.030f);
        float releaseStep = 1f / (SampleRate * 0.300f);

        float sbMasterVol = _settings.SoundboardMuted ? 0f : Math.Clamp(_settings.VirtualOutputVolume, 0f, 1.5f);

        for (int i = 0; i + 1 < count; i += Channels)
        {
            if (_duckingGain > targetDuck) _duckingGain = Math.Max(targetDuck, _duckingGain - attackStep);
            else if (_duckingGain < targetDuck) _duckingGain = Math.Min(targetDuck, _duckingGain + releaseStep);

            float sbGain = sbMasterVol * _duckingGain;
            sbBuf[i] *= sbGain;
            sbBuf[i + 1] *= sbGain;
        }

        var (sbPeak, sbRms) = MeteringSampleProvider.MeasureAndDecay(sbBuf, Volatile.Read(ref _soundboardPeak));
        Volatile.Write(ref _soundboardPeak, sbPeak);
        Volatile.Write(ref _soundboardRms, sbRms);

        // Tee soundboard (without mic!) to Monitor Bus if Monitor is active
        if (_monitorOut is not null)
        {
            _monitorTeeRing.Write(sbBuf, MonitorRingMax, MonitorRingTrim);
        }

        // Mix Soundboard + Mic into Virtual Mic Bus with soft clipping limiter
        for (int i = 0; i < count; i++)
        {
            float sum = sbBuf[i] + micBuf[i];
            buffer[offset + i] = MathF.Abs(sum) > 0.92f ? MathF.Tanh(sum) : sum;
        }

        var (outPeak, outRms) = MeteringSampleProvider.MeasureAndDecay(buffer.AsSpan(offset, count), Volatile.Read(ref _virtualOutPeak));
        Volatile.Write(ref _virtualOutPeak, outPeak);
        Volatile.Write(ref _virtualOutRms, outRms);

        return count;
    }

    private int ReadMonitorBus(float[] buffer, int offset, int count)
    {
        Array.Clear(buffer, offset, count);

        // When Virtual Out is running, soundboard audio arrives via the tee ring buffer.
        // When no Virtual Out is configured, pull soundboard voices directly so local auditioning always works!
        if (_virtualOut is not null)
        {
            var teeBuf = new float[count];
            int got = _monitorTeeRing.Read(teeBuf, 0, count);
            for (int i = 0; i < got; i++)
            {
                buffer[offset + i] += teeBuf[i];
            }
        }
        else
        {
            var sbBuf = new float[count];
            MixVoices(_soundboardVoices, sbBuf, count);
            float sbMasterVol = _settings.SoundboardMuted ? 0f : Math.Clamp(_settings.VirtualOutputVolume, 0f, 1.5f);
            for (int i = 0; i < count; i++)
            {
                float s = sbBuf[i] * sbMasterVol;
                sbBuf[i] = s;
                buffer[offset + i] += s;
            }

            var (sbPeak, sbRms) = MeteringSampleProvider.MeasureAndDecay(sbBuf, Volatile.Read(ref _soundboardPeak));
            Volatile.Write(ref _soundboardPeak, sbPeak);
            Volatile.Write(ref _soundboardRms, sbRms);
        }

        // Add local-only preview voices (never sent to virtual mic)
        var previewBuf = new float[count];
        MixVoices(_localPreviewVoices, previewBuf, count);

        float monVol = _settings.MonitorEnabled ? Math.Clamp(_settings.MonitorVolume, 0f, 1.5f) : 0f;
        for (int i = 0; i < count; i++)
        {
            float mixed = (buffer[offset + i] + previewBuf[i]) * monVol;
            buffer[offset + i] = MathF.Abs(mixed) > 0.92f ? MathF.Tanh(mixed) : mixed;
        }

        var (mPeak, mRms) = MeteringSampleProvider.MeasureAndDecay(buffer.AsSpan(offset, count), Volatile.Read(ref _monitorPeak));
        Volatile.Write(ref _monitorPeak, mPeak);
        Volatile.Write(ref _monitorRms, mRms);

        return count;
    }

    private void MixVoices(List<ClipPlaybackVoice> voices, float[] dest, int count)
    {
        List<ClipPlaybackVoice> snapshot;
        List<ClipPlaybackVoice>? finished = null;

        lock (_voicesLock)
        {
            if (voices.Count == 0) return;
            snapshot = [.. voices];
        }

        var temp = new float[count];
        foreach (var v in snapshot)
        {
            int read = v.Read(temp, 0, count);
            for (int i = 0; i < read; i++)
            {
                dest[i] += temp[i];
            }
            if (v.IsFinished || read == 0)
            {
                finished ??= [];
                finished.Add(v);
            }
        }

        if (finished is not null)
        {
            lock (_voicesLock)
            {
                foreach (var f in finished)
                {
                    voices.Remove(f);
                    f.Dispose();
                }
            }
        }
    }

    private void EmitTelemetry()
    {
        if (_disposed || !_windowVisible) return;

        var snapshot = new MeterSnapshot
        {
            SoundboardPeak = Volatile.Read(ref _soundboardPeak),
            SoundboardRms = Volatile.Read(ref _soundboardRms),
            MicPeak = _micProvider.Peak,
            MicRms = _micProvider.Rms,
            VirtualOutPeak = Volatile.Read(ref _virtualOutPeak),
            VirtualOutRms = Volatile.Read(ref _virtualOutRms),
            MonitorPeak = Volatile.Read(ref _monitorPeak),
            MonitorRms = Volatile.Read(ref _monitorRms),
            MicGateOpen = _micProvider.IsGateOpen,
            DuckingActive = _duckingActive
        };

        MetersUpdated?.Invoke(snapshot);
        EmitPlaybackState();
    }

    private void EmitPlaybackState()
    {
        PlaybackStateUpdated?.Invoke(GetActiveVoices());
    }

    private static void DisposeOut(ref WasapiOut? output)
    {
        if (output is null) return;
        try { output.Stop(); } catch { }
        try { output.Dispose(); } catch { }
        output = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _telemetryTimer.Dispose();
        lock (_outputLock)
        {
            DisposeOut(ref _virtualOut);
            DisposeOut(ref _monitorOut);
        }
        _micProvider.Dispose();
        lock (_voicesLock)
        {
            foreach (var v in _soundboardVoices) v.Dispose();
            foreach (var v in _localPreviewVoices) v.Dispose();
            _soundboardVoices.Clear();
            _localPreviewVoices.Clear();
        }
    }

    private sealed class VirtualBusProvider(AudioEngine owner) : ISampleProvider
    {
        public WaveFormat WaveFormat => AudioClipDecoder.CanonicalFormat;
        public int Read(float[] buffer, int offset, int count) => owner.ReadVirtualMasterBus(buffer, offset, count);
    }

    private sealed class MonitorBusProvider(AudioEngine owner) : ISampleProvider
    {
        public WaveFormat WaveFormat => AudioClipDecoder.CanonicalFormat;
        public int Read(float[] buffer, int offset, int count) => owner.ReadMonitorBus(buffer, offset, count);
    }
}
