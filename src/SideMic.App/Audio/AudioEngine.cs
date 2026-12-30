using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using SideMic.App.Models;

namespace SideMic.App.Audio;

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

public enum MonitorCue
{
    PttOn,
    PttOff,
    ToggleOn,
    ToggleOff,
    PageSwitch,
    StopAll
}

public sealed class AudioEngine : IDisposable
{
    private const int SampleRate = AudioClipDecoder.TargetSampleRate;
    private const int Channels = AudioClipDecoder.TargetChannels;

    private static readonly Dictionary<MonitorCue, float[]> CueBuffers = new()
    {
        [MonitorCue.PttOn] = GenerateCueSamples(MonitorCue.PttOn),
        [MonitorCue.PttOff] = GenerateCueSamples(MonitorCue.PttOff),
        [MonitorCue.ToggleOn] = GenerateCueSamples(MonitorCue.ToggleOn),
        [MonitorCue.ToggleOff] = GenerateCueSamples(MonitorCue.ToggleOff),
        [MonitorCue.PageSwitch] = GenerateCueSamples(MonitorCue.PageSwitch),
        [MonitorCue.StopAll] = GenerateCueSamples(MonitorCue.StopAll),
    };

    private sealed record RoutingKey(
        string? VirtualMicId,
        string? VirtualRenderId,
        bool ManualRenderMode,
        string? PhysicalMicId,
        bool MicPassthroughEnabled,
        string? MonitorDeviceId,
        bool MonitorEnabled,
        bool LowLatencyOutput);

    private const int OutputLatencyMs = 60;
    /// <summary>Virtual mic buffer while other programs' sound is sent, where delay shows against picture and speech.</summary>
    private const int LowOutputLatencyMs = 30;

    private readonly AudioDeviceService _deviceService;
    private readonly AudioClipDecoder _decoder;
    private readonly MicPassthroughProvider _micProvider = new();
    private readonly ProcessAudioLoopbackProvider _browserProvider = new();
    private readonly AppAudioCapture _appAudio = new();
    // Each bus runs on its own WASAPI thread, so each needs its own stateful processor.
    private readonly SoundboardMusicProcessor _musicProcessor = new(SampleRate);
    private readonly SoundboardMusicProcessor _monitorMusicProcessor = new(SampleRate);
    private readonly SoundboardMusicProcessor _browserMusicProcessor = new(SampleRate);
    private readonly AdaptiveRingBuffer _monitorTeeRing = new(SampleRate, capacityMs: 320, targetMs: 48, primeMs: 36);
    private readonly AdaptiveRingBuffer _monitorMicRing = new(SampleRate, capacityMs: 320, targetMs: 48, primeMs: 36);

    private readonly object _voicesLock = new();
    private readonly List<ClipPlaybackVoice> _soundboardVoices = [];
    private readonly List<ClipPlaybackVoice> _localPreviewVoices = [];

    private readonly SemaphoreSlim _reconfigGate = new(1, 1);
    private readonly object _outputLock = new();
    private WasapiOut? _virtualOut;
    private WasapiOut? _monitorOut;
    private string? _activeVirtualRenderId;
    private bool _activeVirtualLowLatency;
    private string? _activeMonitorId;
    private string? _virtualOutError;
    private string? _monitorError;
    private AudioEngineStatus? _lastEmittedStatus;
    private RoutingKey? _lastRoutingKey;

    private volatile AppSettings _settings = new();
    private readonly System.Threading.Timer _telemetryTimer;

    // Reusable zero-alloc audio callback scratch buffers
    private float[] _virtSbBuf = new float[16384];
    private float[] _virtMicBuf = new float[16384];
    private float[] _virtBrowserBuf = new float[16384];
    private float[] _virtAppBuf = new float[16384];
    private float[] _virtVoiceTemp = new float[16384];
    private float[] _monTeeBuf = new float[16384];
    private float[] _monMicBuf = new float[16384];
    private float[] _monMicWriteBuf = new float[16384];
    private float[] _monPreviewBuf = new float[16384];
    private float[] _monSbBuf = new float[16384];
    private float[] _monVoiceTemp = new float[16384];

    private float _soundboardPeak;
    private float _soundboardRms;
    private float _virtualOutPeak;
    private float _virtualOutRms;
    private float _monitorPeak;
    private float _monitorRms;
    private float _browserPeak;
    private float _browserRms;
    private float _appAudioPeak;
    private float _appAudioRms;

    // Smooth per-frame ramps (eliminates zipper noise when dragging sliders)
    private float _duckingGain = 1f;
    private float _duckingGainSnapshot = 1f;
    private float _virtualVolRamp = 1f;
    private float _browserVolRamp = 0.85f;
    private float _appVolRamp;
    private float _teeUnmutedRamp = 1f;
    private float _micMonitorRamp;
    private float _monUnmutedRamp = 1f;
    private float _monMicRamp;
    private float _monitorFollowRamp;
    private float _monitorOwnVolRamp = 0.85f;
    private float _monitorSendVolRamp = 1f;
    private float _monitorEnableRamp = 1f;
    private const float FollowFadeSeconds = 0.040f;
    private volatile bool _duckingActive;
    private volatile bool _pttActive;
    private volatile bool _windowVisible = true;
    private bool _hadActiveVoicesLastTick;
    private bool _disposed;
    private long _soundboardPlaySeq;
    private long _localPreviewPlaySeq;
    internal Func<SoundClip, bool, ClipPlaybackVoice>? VoiceFactory;

    public event Action<MeterSnapshot>? MetersUpdated;
    public event Action<List<ActiveVoiceState>>? PlaybackStateUpdated;
    public event Action<AudioEngineStatus>? StatusChanged;

    public AudioEngine(AudioDeviceService deviceService, AudioClipDecoder decoder)
    {
        _deviceService = deviceService;
        _decoder = decoder;
        _appAudio.StateChanged += EmitStatusIfChanged;
        _telemetryTimer = new System.Threading.Timer(_ => EmitTelemetry(), null, 60, 60);
    }

    public void SetWindowVisible(bool visible) => _windowVisible = visible;

    public void SetBrowserProcessId(uint? processId)
    {
        if (processId is > 0)
        {
            _browserProvider.StartCapture(processId.Value);
        }
        else
        {
            _browserProvider.StopCapture();
        }
    }

    /// <summary>Stops browser capture only if it still belongs to <paramref name="processId"/>.</summary>
    public void ReleaseBrowserProcess(uint processId) => _browserProvider.StopCapture(processId);

    public bool IsBrowserCapturing => _browserProvider.IsCapturing;
    public string? BrowserCaptureError => _browserProvider.LastError;
    public float GetBrowserCapturePeak() => _browserProvider.CapturedPeak;
    internal ProcessAudioLoopbackProvider BrowserProvider => _browserProvider;
    internal AppAudioCapture AppAudio => _appAudio;
    /// <summary>The exe names whose sound is being captured right now.</summary>
    public HashSet<string> GetCapturedApps() => _appAudio.GetCapturedApps();
    public bool IsPushToTalkActive => _pttActive;

    internal static bool IsMicEffectivelyMuted(AppSettings settings, bool pttActive) =>
        settings.MicMuted || (settings.MicInputMode == MicInputMode.PushToTalk && !pttActive);

    public void SetPushToTalkActive(bool active)
    {
        _pttActive = active;
        _micProvider.Muted = IsMicEffectivelyMuted(_settings, active);
    }

    public void ApplySettings(AppSettings settings)
    {
        _settings = settings;
        if (settings.MicInputMode != MicInputMode.PushToTalk)
        {
            _pttActive = false;
        }

        _micProvider.Enabled = settings.MicPassthroughEnabled &&
                               !string.IsNullOrWhiteSpace(settings.PhysicalMicId) &&
                               !string.Equals(settings.PhysicalMicId, settings.TargetVirtualMicId, StringComparison.OrdinalIgnoreCase);
        _micProvider.Muted = IsMicEffectivelyMuted(settings, _pttActive);
        _micProvider.GainDb = settings.MicGainDb;
        _micProvider.NoiseGateEnabled = settings.NoiseGateEnabled;
        _micProvider.NoiseGateThresholdDb = settings.NoiseGateThresholdDb;
        _musicProcessor.Configure(settings);
        _monitorMusicProcessor.Configure(settings);
        _browserMusicProcessor.Configure(settings);
        _appAudio.Configure(settings);

        var key = new RoutingKey(
            settings.TargetVirtualMicId,
            settings.TargetVirtualRenderId,
            settings.ManualRenderMode,
            settings.PhysicalMicId,
            settings.MicPassthroughEnabled,
            settings.MonitorDeviceId,
            settings.MonitorEnabled,
            AppAudioCapture.IsWanted(settings));

        if (key == _lastRoutingKey)
        {
            return;
        }
        _lastRoutingKey = key;
        ScheduleReconfigureDevices();
    }

    public void ScheduleReconfigureDevices()
    {
        if (_disposed) return;
        _ = Task.Run(async () =>
        {
            await _reconfigGate.WaitAsync();
            try
            {
                ReconfigureDevicesCore();
            }
            finally
            {
                _reconfigGate.Release();
            }
        });
    }

    public void ReconfigureDevices()
    {
        if (_disposed) return;
        _reconfigGate.Wait();
        try
        {
            ReconfigureDevicesCore();
        }
        finally
        {
            _reconfigGate.Release();
        }
    }

    public AudioEngineStatus GetStatus()
    {
        lock (_outputLock)
        {
            return GetStatusLocked();
        }
    }

    private AudioEngineStatus GetStatusLocked() => new()
    {
        VirtualOutActive = _virtualOut is not null,
        VirtualOutError = _virtualOutError,
        MonitorActive = _monitorOut is not null,
        MonitorError = _monitorError,
        MicActive = _micProvider.Enabled && _micProvider.ActiveDeviceId is not null && _micProvider.LastError is null,
        MicError = _micProvider.Enabled ? _micProvider.LastError : null,
        AppAudioActive = _appAudio.IsCapturing,
        AppAudioError = _appAudio.LastError
    };

    /// <summary>Remembers the current status and returns it if it differs from the last one sent to the page.</summary>
    private AudioEngineStatus? TakeChangedStatusLocked()
    {
        var current = GetStatusLocked();
        if (_lastEmittedStatus is { } last &&
            last.VirtualOutActive == current.VirtualOutActive &&
            last.VirtualOutError == current.VirtualOutError &&
            last.MonitorActive == current.MonitorActive &&
            last.MonitorError == current.MonitorError &&
            last.MicActive == current.MicActive &&
            last.MicError == current.MicError &&
            last.AppAudioActive == current.AppAudioActive &&
            last.AppAudioError == current.AppAudioError)
        {
            return null;
        }
        _lastEmittedStatus = current;
        return current;
    }

    private void EmitStatusIfChanged()
    {
        AudioEngineStatus? changed;
        lock (_outputLock)
        {
            if (_disposed) return;
            changed = TakeChangedStatusLocked();
        }
        if (changed is not null) StatusChanged?.Invoke(changed);
    }

    private void ReconfigureDevicesCore()
    {
        AudioEngineStatus? changedStatus = null;
        lock (_outputLock)
        {
            if (_disposed) return;

            var s = _settings;
            var inventory = _deviceService.GetInventory();
            string? resolvedVirtualRenderId = ResolveVirtualRenderId(s, inventory);

            if (_micProvider.Enabled &&
                !string.IsNullOrWhiteSpace(s.PhysicalMicId) &&
                string.Equals(s.PhysicalMicId, s.TargetVirtualMicId, StringComparison.OrdinalIgnoreCase))
            {
                _micProvider.Enabled = false;
            }

            if (_micProvider.Enabled && !string.IsNullOrWhiteSpace(s.PhysicalMicId))
            {
                using var micDev = _deviceService.GetDeviceById(s.PhysicalMicId);
                _micProvider.SetCaptureDevice(micDev);
            }
            else
            {
                _micProvider.SetCaptureDevice(null);
            }

            ConfigureVirtualOutputLocked(resolvedVirtualRenderId, AppAudioCapture.IsWanted(s));
            ConfigureMonitorOutputLocked(s.MonitorEnabled ? s.MonitorDeviceId : null, resolvedVirtualRenderId);

            changedStatus = TakeChangedStatusLocked();
        }
        if (changedStatus is not null)
        {
            StatusChanged?.Invoke(changedStatus);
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

    private void ConfigureVirtualOutputLocked(string? renderDeviceId, bool lowLatency)
    {
        if (string.Equals(_activeVirtualRenderId, renderDeviceId, StringComparison.OrdinalIgnoreCase) &&
            (_virtualOut is null || _activeVirtualLowLatency == lowLatency) &&
            (_virtualOut is not null || string.IsNullOrWhiteSpace(renderDeviceId)))
        {
            return;
        }

        DisposeOut(ref _virtualOut);
        _activeVirtualRenderId = null;
        _virtualOutError = null;
        _monitorTeeRing.Clear();
        _monitorMicRing.Clear();

        if (string.IsNullOrWhiteSpace(renderDeviceId)) return;

        using var dev = _deviceService.GetDeviceById(renderDeviceId);
        if (dev is null)
        {
            _virtualOutError = SideMic.App.SystemIntegration.BackendText.L("虚拟麦克风输出不可用或已断开", "Virtual mic output unavailable or disconnected");
            return;
        }

        try
        {
            var masterBus = new VirtualBusProvider(this);
            var safe = CreateWasapiSafeProvider(masterBus, dev);
            var output = new WasapiOut(dev, AudioClientShareMode.Shared, true, lowLatency ? LowOutputLatencyMs : OutputLatencyMs);
            output.Init(safe);
            // Publish before Play(): the monitor bus decides whether it owns the soundboard voices by
            // checking _virtualOut, so a gap here let both device threads advance the same voices.
            Volatile.Write(ref _virtualOut, output);
            _activeVirtualRenderId = renderDeviceId;
            _activeVirtualLowLatency = lowLatency;
            _virtualOutError = null;
            output.Play();
        }
        catch (Exception ex)
        {
            DisposeOut(ref _virtualOut);
            _activeVirtualRenderId = null;
            _virtualOutError = ex.Message;
        }
    }

    private void ConfigureMonitorOutputLocked(string? monitorDeviceId, string? virtualRenderId)
    {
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
        _monitorError = null;
        _monitorTeeRing.Clear();
        _monitorMicRing.Clear();

        if (string.IsNullOrWhiteSpace(monitorDeviceId)) return;

        using var dev = _deviceService.GetDeviceById(monitorDeviceId);
        if (dev is null)
        {
            _monitorError = SideMic.App.SystemIntegration.BackendText.L("监听设备不可用或已断开", "Monitor device unavailable or disconnected");
            return;
        }

        try
        {
            var monitorBus = new MonitorBusProvider(this);
            var safe = CreateWasapiSafeProvider(monitorBus, dev);
            var output = new WasapiOut(dev, AudioClientShareMode.Shared, true, OutputLatencyMs);
            output.Init(safe);
            Volatile.Write(ref _monitorOut, output);
            _activeMonitorId = monitorDeviceId;
            _monitorError = null;
            output.Play();
        }
        catch (Exception ex)
        {
            DisposeOut(ref _monitorOut);
            _activeMonitorId = null;
            _monitorError = ex.Message;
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

    public void PlayMonitorTestTone()
    {
        const double dur = 0.45;
        int frames = (int)(SampleRate * dur);
        var samples = new float[frames * Channels];
        for (int f = 0; f < frames; f++)
        {
            double t = f / (double)SampleRate;
            double env1 = Math.Exp(-t * 8.0) * Math.Min(1.0, t / 0.008);
            double env2 = t > 0.12 ? Math.Exp(-(t - 0.12) * 7.0) * Math.Min(1.0, (t - 0.12) / 0.008) : 0;
            float s = (float)(0.24 * (env1 * Math.Sin(2 * Math.PI * 523.25 * t) + env2 * Math.Sin(2 * Math.PI * 659.25 * t)));
            samples[f * 2] = s;
            samples[f * 2 + 1] = s;
        }

        var testClip = new SoundClip
        {
            Id = "__monitor_test__",
            Name = SideMic.App.SystemIntegration.BackendText.L("耳机测试音", "Headphone test tone"),
            Color = "#4F97C8",
            DurationSec = dur,
            TrimStartSec = 0,
            TrimEndSec = dur
        };

        FadeOutList(_localPreviewVoices, 10.0);
        var voice = new ClipPlaybackVoice(testClip, samples, default, localPreviewOnly: true);
        lock (_voicesLock)
        {
            _localPreviewVoices.Add(voice);
        }
    }

    public void PlayMonitorCue(MonitorCue cue)
    {
        if (_disposed) return;
        var samples = CueBuffers.GetValueOrDefault(cue) ?? GenerateCueSamples(cue);
        double dur = samples.Length / (double)(SampleRate * Channels);
        var cueClip = new SoundClip
        {
            Id = $"__cue__{cue}",
            Name = string.Empty,
            DurationSec = dur,
            TrimStartSec = 0,
            TrimEndSec = dur
        };

        var voice = new ClipPlaybackVoice(cueClip, samples, default, localPreviewOnly: true);
        lock (_voicesLock)
        {
            for (int i = _localPreviewVoices.Count - 1; i >= 0; i--)
            {
                if (_localPreviewVoices[i].ClipId.StartsWith("__cue__", StringComparison.Ordinal))
                {
                    var old = _localPreviewVoices[i];
                    _localPreviewVoices.RemoveAt(i);
                    old.Dispose();
                }
            }
            _localPreviewVoices.Add(voice);
        }
    }

    internal static float[] GenerateCueSamples(MonitorCue cue)
    {
        var (f1, f2, durSec, amp) = cue switch
        {
            MonitorCue.PttOn => (660.0, 880.0, 0.042, 0.14f),
            MonitorCue.PttOff => (620.0, 440.0, 0.042, 0.13f),
            MonitorCue.ToggleOn => (587.33, 783.99, 0.056, 0.15f),
            MonitorCue.ToggleOff => (523.25, 369.99, 0.056, 0.14f),
            MonitorCue.PageSwitch => (740.0, 740.0, 0.032, 0.12f),
            MonitorCue.StopAll => (520.0, 390.0, 0.065, 0.15f),
            _ => (660.0, 660.0, 0.040, 0.13f)
        };

        int frames = Math.Max(1, (int)(SampleRate * durSec));
        var samples = new float[frames * Channels];
        int half = frames / 2;
        double phase = 0;

        for (int f = 0; f < frames; f++)
        {
            double freq = f < half ? f1 : f2;
            phase += 2.0 * Math.PI * freq / SampleRate;
            double progress = f / (double)(frames - 1);
            double attack = Math.Min(1.0, (f / (double)SampleRate) / 0.004);
            double release = Math.Min(1.0, ((frames - 1 - f) / (double)SampleRate) / 0.012);
            double decay = Math.Exp(-progress * 2.2);
            float sample = (float)(amp * attack * release * decay * Math.Sin(phase));
            samples[f * 2] = sample;
            samples[f * 2 + 1] = sample;
        }
        return samples;
    }

    /// <param name="noTransition">
    /// Play as is, ignoring the fade-in / fade-out setting: speech must not lose its first syllable
    /// or cut the sounds already playing.
    /// </param>
    public string PlayClip(SoundClip clip, bool localPreviewOnly = false, bool forceRestart = false, bool noTransition = false)
    {
        if (VoiceFactory is null && !File.Exists(clip.FilePath))
        {
            throw new FileNotFoundException(SideMic.App.SystemIntegration.BackendText.L($"找不到音频文件：{clip.FilePath}", $"Audio file not found: {clip.FilePath}"), clip.FilePath);
        }

        var s = _settings;
        var mode = noTransition ? TransitionMode.None : s.TransitionMode;
        double transMs = Math.Clamp(s.TransitionDurationSec, 0.2, 5.0) * 1000.0;

        if (!localPreviewOnly)
        {
            if (clip.PlayMode == PlayMode.Hold)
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
            else if (mode == TransitionMode.None && (clip.PlayMode == PlayMode.Restart || forceRestart))
            {
                lock (_voicesLock)
                {
                    var existing = _soundboardVoices.FirstOrDefault(v => v.ClipId == clip.Id && !v.IsFinished && !v.IsFadingOut);
                    if (existing is not null)
                    {
                        existing.UpdateClipParameters(clip, ClipColor(clip));
                        existing.Restart();
                        EmitPlaybackState();
                        return existing.VoiceId;
                    }
                }
            }
        }

        bool replacesOthers = localPreviewOnly ||
                              (clip.PlayMode != PlayMode.Hold && (mode != TransitionMode.None || clip.PlayMode == PlayMode.Exclusive));
        bool triggerAttackFade = !localPreviewOnly &&
                                 clip.PlayMode != PlayMode.Hold &&
                                 mode is TransitionMode.FadeIn or TransitionMode.FadeInOut;

        long mySeq = localPreviewOnly
            ? Interlocked.Increment(ref _localPreviewPlaySeq)
            : replacesOthers
                ? Interlocked.Increment(ref _soundboardPlaySeq)
                : Volatile.Read(ref _soundboardPlaySeq);

        var voice = VoiceFactory is not null
            ? VoiceFactory(clip, localPreviewOnly)
            : ClipPlaybackVoice.Create(clip, _decoder, localPreviewOnly, ClipColor(clip));

        lock (_voicesLock)
        {
            long currentSeq = localPreviewOnly
                ? Volatile.Read(ref _localPreviewPlaySeq)
                : Volatile.Read(ref _soundboardPlaySeq);
            if (currentSeq != mySeq)
            {
                voice.Dispose();
                return string.Empty;
            }

            if (localPreviewOnly)
            {
                foreach (var v in _localPreviewVoices)
                {
                    v.TriggerReleaseFade(15.0, equalPower: false, forceShorten: true);
                }
            }
            else if (clip.PlayMode != PlayMode.Hold)
            {
                switch (mode)
                {
                    case TransitionMode.FadeIn:
                        foreach (var v in _soundboardVoices)
                        {
                            v.TriggerReleaseFade(25.0, equalPower: false, forceShorten: true);
                        }
                        break;
                    case TransitionMode.FadeOut:
                    case TransitionMode.FadeInOut:
                        foreach (var v in _soundboardVoices)
                        {
                            if (v.IsFadingOut)
                                v.TriggerReleaseFade(30.0, equalPower: false, forceShorten: true);
                            else
                                v.TriggerReleaseFade(transMs, equalPower: true, forceShorten: false);
                        }
                        break;
                    default:
                        if (clip.PlayMode == PlayMode.Exclusive)
                        {
                            foreach (var v in _soundboardVoices)
                            {
                                v.TriggerReleaseFade(20.0, equalPower: false, forceShorten: true);
                            }
                        }
                        break;
                }
            }

            if (triggerAttackFade)
            {
                voice.TriggerAttackFade(transMs);
            }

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
        var s = _settings;
        bool useFadeOut = s.TransitionMode is TransitionMode.FadeOut or TransitionMode.FadeInOut;
        double fadeMs = useFadeOut ? Math.Clamp(s.TransitionDurationSec, 0.2, 5.0) * 1000.0 : 18.0;

        lock (_voicesLock)
        {
            foreach (var v in _soundboardVoices)
            {
                if (v.ClipId == clipIdOrVoiceId || v.VoiceId == clipIdOrVoiceId)
                {
                    if (v.IsFadingOut)
                        v.TriggerReleaseFade(25.0, equalPower: false, forceShorten: true);
                    else
                        v.TriggerReleaseFade(fadeMs, equalPower: useFadeOut, forceShorten: false);
                }
            }
            foreach (var v in _localPreviewVoices)
            {
                if (v.ClipId == clipIdOrVoiceId || v.VoiceId == clipIdOrVoiceId)
                {
                    v.TriggerReleaseFade(18.0, equalPower: false, forceShorten: true);
                }
            }
        }
        EmitPlaybackState();
    }

    public void StopAll()
    {
        Interlocked.Increment(ref _soundboardPlaySeq);
        Interlocked.Increment(ref _localPreviewPlaySeq);
        FadeOutSoundboardVoices(25.0, equalPower: false, forceShorten: true);
        FadeOutList(_localPreviewVoices, 25.0, equalPower: false, forceShorten: true);
        EmitPlaybackState();
    }

    /// <summary>Stops and disposes all active voices synchronously so open audio files can be moved or deleted immediately.</summary>
    public void StopAllImmediate()
    {
        Interlocked.Increment(ref _soundboardPlaySeq);
        Interlocked.Increment(ref _localPreviewPlaySeq);
        lock (_voicesLock)
        {
            foreach (var v in _soundboardVoices) v.Dispose();
            foreach (var v in _localPreviewVoices) v.Dispose();
            _soundboardVoices.Clear();
            _localPreviewVoices.Clear();
        }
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

    /// <summary>
    /// The color shown for a playing sound. The library sets this to resolve sounds that follow their category;
    /// it must not block, since it runs while voices are locked.
    /// </summary>
    public Func<SoundClip, string> ClipColor { get; set; } = clip => string.IsNullOrWhiteSpace(clip.Color) ? ClipColors.Neutral : clip.Color;

    public void RefreshLiveClipParameters(SoundClip updated)
    {
        lock (_voicesLock)
        {
            foreach (var v in _soundboardVoices)
            {
                if (v.ClipId == updated.Id) v.UpdateClipParameters(updated, ClipColor(updated));
            }
            foreach (var v in _localPreviewVoices)
            {
                if (v.ClipId == updated.Id) v.UpdateClipParameters(updated, ClipColor(updated));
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
                if (!v.IsFinished && !v.ClipId.StartsWith("__cue__", StringComparison.Ordinal))
                    list.Add(v.ToState());
            }
            return list;
        }
    }

    private void FadeOutSoundboardVoices(double fadeMs, bool equalPower = false, bool forceShorten = false) =>
        FadeOutList(_soundboardVoices, fadeMs, equalPower, forceShorten);

    private void FadeOutList(List<ClipPlaybackVoice> list, double fadeMs, bool equalPower = false, bool forceShorten = false)
    {
        lock (_voicesLock)
        {
            foreach (var v in list)
            {
                v.TriggerReleaseFade(fadeMs, equalPower, forceShorten);
            }
        }
    }

    internal int ReadVirtualMasterBus(float[] buffer, int offset, int count)
    {
        EnsureCapacity(ref _virtSbBuf, count);
        EnsureCapacity(ref _virtMicBuf, count);
        EnsureCapacity(ref _virtBrowserBuf, count);
        EnsureCapacity(ref _virtAppBuf, count);
        Array.Clear(_virtSbBuf, 0, count);

        bool sbMixed = MixVoices(_soundboardVoices, _virtSbBuf, count, ref _virtVoiceTemp, ref _virtSnapshot);
        _musicProcessor.Process(_virtSbBuf.AsSpan(0, count), inputKnownSilent: !sbMixed);

        _browserProvider.Read(_virtBrowserBuf, 0, count);
        _browserMusicProcessor.Process(_virtBrowserBuf.AsSpan(0, count), inputKnownSilent: !_browserProvider.HasActiveSignal);

        // No music processing here: programs' sound goes out as they made it.
        _appAudio.Read(_virtAppBuf, count);

        _micProvider.Read(_virtMicBuf, 0, count);

        var s = _settings;
        // Tee soundboard and mic pre-fader into separate rings so ReadMonitorBus performs the entire
        // crossfade between own monitor fader and send volume on a single bus without ring-buffer lag.
        bool teeToMonitor = Volatile.Read(ref _monitorOut) is not null;
        if (teeToMonitor)
        {
            EnsureCapacity(ref _monSbBuf, count);
            EnsureCapacity(ref _monMicWriteBuf, count);
        }
        float targetUnmuted = s.SoundboardMuted ? 0f : 1f;
        float targetMicMonitor = s.MicMonitorEnabled && _micProvider.Enabled ? 1f : 0f;

        float micRms = _micProvider.Rms;
        bool speaking = _micProvider.Enabled && !IsMicEffectivelyMuted(s, _pttActive) && micRms > AudioMath.DbToLinear(Math.Clamp(s.DuckingThresholdDb, -60f, -10f));
        float targetDuck = (s.DuckingEnabled && speaking)
            ? AudioMath.DbToLinear(Math.Clamp(s.DuckingAmountDb, -30f, 0f))
            : 1.0f;
        _duckingActive = s.DuckingEnabled && speaking;

        float attackStep = 1f / (SampleRate * 0.030f);
        float releaseStep = 1f / (SampleRate * 0.300f);
        float volRampStep = 1f / (SampleRate * 0.005f);
        float targetVirtVol = s.SoundboardMuted ? 0f : Math.Clamp(s.VirtualOutputVolume, 0f, 1.5f);
        float targetAppVol = s.AppAudioEnabled ? Math.Clamp(s.AppAudioVolume, 0f, 1.5f) : 0f;
        float targetBrowserVol = s.BrowserMixEnabled ? Math.Clamp(s.BrowserVolume, 0f, 1.5f) : 0f;

        for (int i = 0; i + 1 < count; i += Channels)
        {
            if (_duckingGain > targetDuck) _duckingGain = Math.Max(targetDuck, _duckingGain - attackStep);
            else if (_duckingGain < targetDuck) _duckingGain = Math.Min(targetDuck, _duckingGain + releaseStep);

            if (_virtualVolRamp < targetVirtVol) _virtualVolRamp = Math.Min(targetVirtVol, _virtualVolRamp + volRampStep);
            else if (_virtualVolRamp > targetVirtVol) _virtualVolRamp = Math.Max(targetVirtVol, _virtualVolRamp - volRampStep);

            if (_browserVolRamp < targetBrowserVol) _browserVolRamp = Math.Min(targetBrowserVol, _browserVolRamp + volRampStep);
            else if (_browserVolRamp > targetBrowserVol) _browserVolRamp = Math.Max(targetBrowserVol, _browserVolRamp - volRampStep);

            if (_appVolRamp < targetAppVol) _appVolRamp = Math.Min(targetAppVol, _appVolRamp + volRampStep);
            else if (_appVolRamp > targetAppVol) _appVolRamp = Math.Max(targetAppVol, _appVolRamp - volRampStep);

            float sbGain = _virtualVolRamp * _duckingGain;
            if (teeToMonitor)
            {
                if (_teeUnmutedRamp < targetUnmuted) _teeUnmutedRamp = Math.Min(targetUnmuted, _teeUnmutedRamp + volRampStep);
                else if (_teeUnmutedRamp > targetUnmuted) _teeUnmutedRamp = Math.Max(targetUnmuted, _teeUnmutedRamp - volRampStep);
                if (_micMonitorRamp < targetMicMonitor) _micMonitorRamp = Math.Min(targetMicMonitor, _micMonitorRamp + volRampStep);
                else if (_micMonitorRamp > targetMicMonitor) _micMonitorRamp = Math.Max(targetMicMonitor, _micMonitorRamp - volRampStep);
                _monSbBuf[i] = _virtSbBuf[i] * _teeUnmutedRamp;
                _monSbBuf[i + 1] = _virtSbBuf[i + 1] * _teeUnmutedRamp;
                _monMicWriteBuf[i] = _virtMicBuf[i] * _micMonitorRamp;
                _monMicWriteBuf[i + 1] = _virtMicBuf[i + 1] * _micMonitorRamp;
            }
            float sbL = _virtSbBuf[i] * sbGain;
            float sbR = _virtSbBuf[i + 1] * sbGain;
            _virtSbBuf[i] = sbL;
            _virtSbBuf[i + 1] = sbR;

            float brGain = _browserVolRamp * _duckingGain;
            float brL = _virtBrowserBuf[i] * brGain;
            float brR = _virtBrowserBuf[i + 1] * brGain;
            _virtBrowserBuf[i] = brL;
            _virtBrowserBuf[i + 1] = brR;

            float appGain = _appVolRamp * _duckingGain;
            float appL = _virtAppBuf[i] * appGain;
            float appR = _virtAppBuf[i + 1] * appGain;
            _virtAppBuf[i] = appL;
            _virtAppBuf[i + 1] = appR;

            buffer[offset + i] = AudioMath.SoftClip(sbL + brL + appL + _virtMicBuf[i]);
            buffer[offset + i + 1] = AudioMath.SoftClip(sbR + brR + appR + _virtMicBuf[i + 1]);
        }

        Volatile.Write(ref _duckingGainSnapshot, _duckingGain);

        if (teeToMonitor)
        {
            _monitorTeeRing.Write(_monSbBuf.AsSpan(0, count));
            _monitorMicRing.Write(_monMicWriteBuf.AsSpan(0, count));
        }

        var (sbPeak, sbRms) = MeteringSampleProvider.MeasureAndDecay(_virtSbBuf.AsSpan(0, count), Volatile.Read(ref _soundboardPeak));
        Volatile.Write(ref _soundboardPeak, sbPeak);
        Volatile.Write(ref _soundboardRms, sbRms);

        var (brPeak, brRms) = MeteringSampleProvider.MeasureAndDecay(_virtBrowserBuf.AsSpan(0, count), Volatile.Read(ref _browserPeak));
        Volatile.Write(ref _browserPeak, brPeak);
        Volatile.Write(ref _browserRms, brRms);

        var (appPeak, appRms) = MeteringSampleProvider.MeasureAndDecay(_virtAppBuf.AsSpan(0, count), Volatile.Read(ref _appAudioPeak));
        Volatile.Write(ref _appAudioPeak, appPeak);
        Volatile.Write(ref _appAudioRms, appRms);

        var (outPeak, outRms) = MeteringSampleProvider.MeasureAndDecay(buffer.AsSpan(offset, count), Volatile.Read(ref _virtualOutPeak));
        Volatile.Write(ref _virtualOutPeak, outPeak);
        Volatile.Write(ref _virtualOutRms, outRms);

        return count;
    }

    internal int ReadMonitorBus(float[] buffer, int offset, int count)
    {
        EnsureCapacity(ref _monTeeBuf, count);
        EnsureCapacity(ref _monMicBuf, count);
        EnsureCapacity(ref _monPreviewBuf, count);
        Array.Clear(_monTeeBuf, 0, count);
        Array.Clear(_monMicBuf, 0, count);
        Array.Clear(_monPreviewBuf, 0, count);

        var s = _settings;
        bool virtualRunning = Volatile.Read(ref _virtualOut) is not null;
        float volRampStep = 1f / (SampleRate * 0.005f);

        if (virtualRunning)
        {
            _monitorTeeRing.Read(_monTeeBuf, 0, count);
            _monitorMicRing.Read(_monMicBuf, 0, count);
        }
        else
        {
            bool monMixed = MixVoices(_soundboardVoices, _monTeeBuf, count, ref _monVoiceTemp, ref _monSbSnapshot);
            _monitorMusicProcessor.Process(_monTeeBuf.AsSpan(0, count), inputKnownSilent: !monMixed);
            _micProvider.Read(_monMicBuf, 0, count);

            float targetUnmuted = s.SoundboardMuted ? 0f : 1f;
            float targetMicMon = s.MicMonitorEnabled && _micProvider.Enabled ? 1f : 0f;
            for (int i = 0; i + 1 < count; i += Channels)
            {
                if (_monUnmutedRamp < targetUnmuted) _monUnmutedRamp = Math.Min(targetUnmuted, _monUnmutedRamp + volRampStep);
                else if (_monUnmutedRamp > targetUnmuted) _monUnmutedRamp = Math.Max(targetUnmuted, _monUnmutedRamp - volRampStep);

                if (_monMicRamp < targetMicMon) _monMicRamp = Math.Min(targetMicMon, _monMicRamp + volRampStep);
                else if (_monMicRamp > targetMicMon) _monMicRamp = Math.Max(targetMicMon, _monMicRamp - volRampStep);

                _monTeeBuf[i] *= _monUnmutedRamp;
                _monTeeBuf[i + 1] *= _monUnmutedRamp;
                _monMicBuf[i] *= _monMicRamp;
                _monMicBuf[i + 1] *= _monMicRamp;
            }

            var (sbPeak, sbRms) = MeteringSampleProvider.MeasureAndDecay(_monTeeBuf.AsSpan(0, count), Volatile.Read(ref _soundboardPeak));
            Volatile.Write(ref _soundboardPeak, sbPeak);
            Volatile.Write(ref _soundboardRms, sbRms);
        }

        MixVoices(_localPreviewVoices, _monPreviewBuf, count, ref _monVoiceTemp, ref _monPreviewSnapshot);

        float targetFollowMon = s.MonitorFollowsSendVolume ? 1f : 0f;
        float followStepMon = 1f / (SampleRate * FollowFadeSeconds);
        float targetOwnFader = Math.Clamp(s.MonitorVolume, 0f, 1.5f);
        float duck = virtualRunning ? Volatile.Read(ref _duckingGainSnapshot) : 1f;
        float targetSendFader = Math.Clamp(s.VirtualOutputVolume, 0f, 1.5f) * duck;
        float targetEnable = s.MonitorEnabled ? 1f : 0f;

        for (int i = 0; i + 1 < count; i += Channels)
        {
            if (_monitorFollowRamp < targetFollowMon) _monitorFollowRamp = Math.Min(targetFollowMon, _monitorFollowRamp + followStepMon);
            else if (_monitorFollowRamp > targetFollowMon) _monitorFollowRamp = Math.Max(targetFollowMon, _monitorFollowRamp - followStepMon);

            if (_monitorOwnVolRamp < targetOwnFader) _monitorOwnVolRamp = Math.Min(targetOwnFader, _monitorOwnVolRamp + volRampStep);
            else if (_monitorOwnVolRamp > targetOwnFader) _monitorOwnVolRamp = Math.Max(targetOwnFader, _monitorOwnVolRamp - volRampStep);

            if (_monitorSendVolRamp < targetSendFader) _monitorSendVolRamp = Math.Min(targetSendFader, _monitorSendVolRamp + volRampStep);
            else if (_monitorSendVolRamp > targetSendFader) _monitorSendVolRamp = Math.Max(targetSendFader, _monitorSendVolRamp - volRampStep);

            if (_monitorEnableRamp < targetEnable) _monitorEnableRamp = Math.Min(targetEnable, _monitorEnableRamp + volRampStep);
            else if (_monitorEnableRamp > targetEnable) _monitorEnableRamp = Math.Max(targetEnable, _monitorEnableRamp - volRampStep);

            float sbGain = _monitorOwnVolRamp * (1f - _monitorFollowRamp) + _monitorSendVolRamp * _monitorFollowRamp;
            float micGain = _monitorOwnVolRamp * (1f - _monitorFollowRamp) + _monitorFollowRamp;
            float previewGain = _monitorOwnVolRamp;

            buffer[offset + i] = AudioMath.SoftClip((_monTeeBuf[i] * sbGain + _monMicBuf[i] * micGain + _monPreviewBuf[i] * previewGain) * _monitorEnableRamp);
            buffer[offset + i + 1] = AudioMath.SoftClip((_monTeeBuf[i + 1] * sbGain + _monMicBuf[i + 1] * micGain + _monPreviewBuf[i + 1] * previewGain) * _monitorEnableRamp);
        }

        var (mPeak, mRms) = MeteringSampleProvider.MeasureAndDecay(buffer.AsSpan(offset, count), Volatile.Read(ref _monitorPeak));
        Volatile.Write(ref _monitorPeak, mPeak);
        Volatile.Write(ref _monitorRms, mRms);

        return count;
    }

    // Per-bus scratch so the device threads never allocate (GC pauses on an audio thread = dropouts).
    private ClipPlaybackVoice[] _virtSnapshot = new ClipPlaybackVoice[16];
    private ClipPlaybackVoice[] _monSbSnapshot = new ClipPlaybackVoice[16];
    private ClipPlaybackVoice[] _monPreviewSnapshot = new ClipPlaybackVoice[16];

    private bool MixVoices(List<ClipPlaybackVoice> voices, float[] dest, int count, ref float[] temp, ref ClipPlaybackVoice[] snapshot)
    {
        int n;
        lock (_voicesLock)
        {
            n = voices.Count;
            if (n == 0) return false;
            if (snapshot.Length < n) snapshot = new ClipPlaybackVoice[Math.Max(n, snapshot.Length * 2)];
            voices.CopyTo(snapshot);
        }

        EnsureCapacity(ref temp, count);
        bool anyFinished = false;
        for (int k = 0; k < n; k++)
        {
            var v = snapshot[k];
            int read = v.Read(temp, 0, count);
            var src = temp.AsSpan(0, read);
            var dst = dest.AsSpan(0, read);
            for (int i = 0; i < src.Length; i++)
            {
                dst[i] += src[i];
            }
            if (v.IsFinished || read == 0) anyFinished = true;
        }
        Array.Clear(snapshot, 0, n);

        if (anyFinished)
        {
            RemoveFinished(voices);
        }
        return true;
    }

    private void RemoveFinished(List<ClipPlaybackVoice> voices)
    {
        lock (_voicesLock)
        {
            for (int i = voices.Count - 1; i >= 0; i--)
            {
                var v = voices[i];
                if (!v.IsFinished) continue;
                voices.RemoveAt(i);
                v.Dispose();
            }
        }
    }

    private static void EnsureCapacity(ref float[] buffer, int minLength)
    {
        if (buffer.Length < minLength)
        {
            buffer = new float[minLength];
        }
    }

    private bool _lastMetersSilent;

    private void EmitTelemetry()
    {
        if (_disposed) return;

        PruneOrphanedVoices();

        if (!_windowVisible) return;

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
            BrowserPeak = Volatile.Read(ref _browserPeak),
            BrowserRms = Volatile.Read(ref _browserRms),
            AppAudioPeak = Volatile.Read(ref _appAudioPeak),
            AppAudioRms = Volatile.Read(ref _appAudioRms),
            MicGateOpen = _micProvider.IsGateOpen,
            DuckingActive = _duckingActive
        };

        // When everything is silent, send one zero frame and then stop: no point re-rendering the UI 16x/s.
        bool silent = snapshot.SoundboardPeak < 1e-4f && snapshot.MicPeak < 1e-4f &&
                      snapshot.VirtualOutPeak < 1e-4f && snapshot.MonitorPeak < 1e-4f &&
                      snapshot.BrowserPeak < 1e-4f && snapshot.AppAudioPeak < 1e-4f &&
                      !snapshot.MicGateOpen && !snapshot.DuckingActive;
        if (!(silent && _lastMetersSilent))
        {
            MetersUpdated?.Invoke(snapshot);
        }
        _lastMetersSilent = silent;

        var voices = GetActiveVoices();
        if (voices.Count > 0 || _hadActiveVoicesLastTick)
        {
            _hadActiveVoicesLastTick = voices.Count > 0;
            PlaybackStateUpdated?.Invoke(voices);
        }
    }

    /// <summary>
    /// Voices are only consumed (and removed) by a running device callback. If the device a voice
    /// targets is not open (no virtual cable, monitor disabled), it would sit in the list forever,
    /// holding a decoder/file handle. Drop those here.
    /// </summary>
    private int _orphanTicks;

    private void PruneOrphanedVoices()
    {
        bool virtualRunning = Volatile.Read(ref _virtualOut) is not null;
        bool monitorRunning = Volatile.Read(ref _monitorOut) is not null;
        // Device switches briefly null an output; only prune once it has been gone for ~1 s.
        if ((virtualRunning && monitorRunning) || _reconfigGate.CurrentCount == 0)
        {
            _orphanTicks = 0;
            return;
        }
        if (++_orphanTicks < 16) return;

        bool changed = false;
        lock (_voicesLock)
        {
            if (!monitorRunning && _localPreviewVoices.Count > 0)
            {
                foreach (var v in _localPreviewVoices) v.Dispose();
                _localPreviewVoices.Clear();
                changed = true;
            }
            if (!virtualRunning && !monitorRunning && _soundboardVoices.Count > 0)
            {
                foreach (var v in _soundboardVoices) v.Dispose();
                _soundboardVoices.Clear();
                changed = true;
            }
        }
        if (changed) _hadActiveVoicesLastTick = true;
    }

    private void EmitPlaybackState()
    {
        var voices = GetActiveVoices();
        _hadActiveVoicesLastTick = voices.Count > 0;
        PlaybackStateUpdated?.Invoke(voices);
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
        _browserProvider.Dispose();
        _appAudio.Dispose();
        _micProvider.Dispose();
        lock (_voicesLock)
        {
            foreach (var v in _soundboardVoices) v.Dispose();
            foreach (var v in _localPreviewVoices) v.Dispose();
            _soundboardVoices.Clear();
            _localPreviewVoices.Clear();
        }
        _reconfigGate.Dispose();
    }

    private sealed class VirtualBusProvider(AudioEngine owner) : ISampleProvider
    {
        private bool _started;

        public WaveFormat WaveFormat => AudioClipDecoder.CanonicalFormat;

        public int Read(float[] buffer, int offset, int count)
        {
            if (!_started)
            {
                // First call on this output's own thread. It asks for a whole device buffer at once, which must not
                // count as an underrun of the captured audio.
                _started = true;
                AudioThreadPriority.Raise();
                owner._appAudio.Flush();
            }
            return owner.ReadVirtualMasterBus(buffer, offset, count);
        }
    }

    private sealed class MonitorBusProvider(AudioEngine owner) : ISampleProvider
    {
        public WaveFormat WaveFormat => AudioClipDecoder.CanonicalFormat;
        public int Read(float[] buffer, int offset, int count) => owner.ReadMonitorBus(buffer, offset, count);
    }
}
