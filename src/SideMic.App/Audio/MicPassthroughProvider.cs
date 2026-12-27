using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace SideMic.App.Audio;

public sealed class MicPassthroughProvider : ISampleProvider, IDisposable
{
    private const int TargetRate = AudioClipDecoder.TargetSampleRate;
    private const int TargetChannels = AudioClipDecoder.TargetChannels;

    private readonly object _lifecycleLock = new();
    private readonly AdaptiveRingBuffer _ring = new(TargetRate, capacityMs: 320, targetMs: 42, primeMs: 28);
    private readonly NoiseGateProcessor _noiseGate = new(TargetRate, TargetChannels);
    private readonly RnnoiseSuppressor _suppressor = new(TargetChannels);
    private readonly float[] _captureReadBuf = new float[8192];

    private WasapiCapture? _capture;
    private BufferedWaveProvider? _bufferedWave;
    private ISampleProvider? _resampler;
    private string? _activeDeviceId;
    private float _muteRamp = 1f;
    private float _peak;
    private float _rms;
    private bool _disposed;

    public WaveFormat WaveFormat => AudioClipDecoder.CanonicalFormat;

    public volatile bool Enabled = true;
    public volatile bool Muted;
    public volatile float GainDb;

    public bool NoiseGateEnabled
    {
        get => _noiseGate.Enabled;
        set => _noiseGate.Enabled = value;
    }

    public float NoiseGateThresholdDb
    {
        get => _noiseGate.ThresholdDb;
        set => _noiseGate.ThresholdDb = value;
    }

    /// <summary>AI noise suppression (RNNoise), applied to the raw mic signal before gain and the noise gate.</summary>
    public bool AiNoiseSuppressionEnabled
    {
        get => _suppressor.Enabled;
        set => _suppressor.Enabled = value;
    }

    /// <summary>False if the RNNoise native library could not be loaded; suppression is then bypassed.</summary>
    public bool AiNoiseSuppressionAvailable => _suppressor.Available;

    public float Peak => Volatile.Read(ref _peak);
    public float Rms => Volatile.Read(ref _rms);
    public bool IsGateOpen => _noiseGate.IsGateOpen;
    public string? ActiveDeviceId => _activeDeviceId;
    public string? LastError { get; private set; }

    public void SetCaptureDevice(MMDevice? device)
    {
        lock (_lifecycleLock)
        {
            if (_disposed) return;
            if (device is null)
            {
                StopCaptureLocked();
                LastError = null;
                return;
            }

            if (string.Equals(_activeDeviceId, device.ID, StringComparison.OrdinalIgnoreCase) && _capture is not null)
            {
                LastError = null;
                return;
            }

            StopCaptureLocked();

            try
            {
                var cap = new WasapiCapture(device, true, 20);
                var buffered = new BufferedWaveProvider(cap.WaveFormat)
                {
                    DiscardOnBufferOverflow = true,
                    ReadFully = false,
                    BufferDuration = TimeSpan.FromMilliseconds(250)
                };

                ISampleProvider sample = buffered.ToSampleProvider();
                if (sample.WaveFormat.Channels == 1)
                {
                    sample = new MonoToStereoSampleProvider(sample);
                }
                else if (sample.WaveFormat.Channels > 2)
                {
                    sample = new MultiplexingSampleProvider([sample], 2);
                }

                if (sample.WaveFormat.SampleRate != TargetRate)
                {
                    sample = new WdlResamplingSampleProvider(sample, TargetRate);
                }

                cap.DataAvailable += OnCaptureDataAvailable;
                cap.RecordingStopped += (_, _) => _ring.Clear();

                _capture = cap;
                _bufferedWave = buffered;
                _resampler = sample;
                _activeDeviceId = device.ID;
                _ring.Clear();
                cap.StartRecording();
                LastError = null;
            }
            catch (Exception ex)
            {
                StopCaptureLocked();
                LastError = ex.Message;
            }
        }
    }

    private void OnCaptureDataAvailable(object? sender, WaveInEventArgs e)
    {
        if (e.BytesRecorded <= 0) return;
        var bw = _bufferedWave;
        var resampler = _resampler;
        if (bw is null || resampler is null) return;

        bw.AddSamples(e.Buffer, 0, e.BytesRecorded);
        while (true)
        {
            int read = resampler.Read(_captureReadBuf, 0, _captureReadBuf.Length);
            if (read <= 0) break;
            _ring.Write(_captureReadBuf.AsSpan(0, read));
        }
    }

    public int Read(float[] buffer, int offset, int count)
    {
        if (!Enabled || _capture is null)
        {
            Array.Clear(buffer, offset, count);
            Volatile.Write(ref _peak, Volatile.Read(ref _peak) * 0.7f);
            Volatile.Write(ref _rms, 0f);
            return count;
        }

        int got = _ring.Read(buffer, offset, count);
        if (got < count)
        {
            Array.Clear(buffer, offset + got, count - got);
        }

        var span = buffer.AsSpan(offset, count);
        _suppressor.Process(span);
        float gain = AudioMath.DbToLinear(Math.Clamp(GainDb, -24f, 18f));
        float targetMute = Muted ? 0f : 1f;
        float step = 1f / (TargetRate * 0.010f);

        for (int i = 0; i + 1 < span.Length; i += TargetChannels)
        {
            if (_muteRamp < targetMute) _muteRamp = Math.Min(targetMute, _muteRamp + step);
            else if (_muteRamp > targetMute) _muteRamp = Math.Max(targetMute, _muteRamp - step);

            float g = gain * _muteRamp;
            span[i] *= g;
            span[i + 1] *= g;
        }

        _noiseGate.Process(span);

        var (p, r) = MeteringSampleProvider.MeasureAndDecay(span, Volatile.Read(ref _peak));
        Volatile.Write(ref _peak, p);
        Volatile.Write(ref _rms, r);
        return count;
    }

    private void StopCaptureLocked()
    {
        _activeDeviceId = null;
        if (_capture is not null)
        {
            _capture.DataAvailable -= OnCaptureDataAvailable;
            try { _capture.StopRecording(); } catch { }
            try { _capture.Dispose(); } catch { }
            _capture = null;
        }
        _bufferedWave = null;
        _resampler = null;
        _ring.Clear();
    }

    public void Dispose()
    {
        lock (_lifecycleLock)
        {
            if (_disposed) return;
            _disposed = true;
            StopCaptureLocked();
            _suppressor.Dispose();
        }
    }
}
