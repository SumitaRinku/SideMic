using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace VoxDeck.App.Audio;

public sealed class FloatRingBuffer
{
    private readonly float[] _data;
    private readonly object _lock = new();
    private int _readPos;
    private int _writePos;
    private int _count;

    public FloatRingBuffer(int capacitySamples)
    {
        _data = new float[capacitySamples];
    }

    public int Count
    {
        get
        {
            lock (_lock) return _count;
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            _readPos = 0;
            _writePos = 0;
            _count = 0;
        }
    }

    public void Write(ReadOnlySpan<float> samples, int maxBufferedSamples, int trimTargetSamples)
    {
        lock (_lock)
        {
            for (int i = 0; i < samples.Length; i++)
            {
                if (_count >= _data.Length)
                {
                    _readPos = (_readPos + 1) % _data.Length;
                    _count--;
                }
                _data[_writePos] = samples[i];
                _writePos = (_writePos + 1) % _data.Length;
                _count++;
            }

            if (_count > maxBufferedSamples)
            {
                int drop = (_count - trimTargetSamples) & ~1; // keep stereo alignment
                if (drop > 0)
                {
                    _readPos = (_readPos + drop) % _data.Length;
                    _count -= drop;
                }
            }
        }
    }

    public int Read(float[] buffer, int offset, int count)
    {
        lock (_lock)
        {
            int toRead = Math.Min(count, _count);
            for (int i = 0; i < toRead; i++)
            {
                buffer[offset + i] = _data[_readPos];
                _readPos = (_readPos + 1) % _data.Length;
            }
            _count -= toRead;
            return toRead;
        }
    }
}

public sealed class MicPassthroughProvider : ISampleProvider, IDisposable
{
    private const int TargetRate = AudioClipDecoder.TargetSampleRate;
    private const int TargetChannels = AudioClipDecoder.TargetChannels;
    private const int MaxBufferedSamples = (int)(TargetRate * TargetChannels * 0.085); // 85ms max
    private const int TrimTargetSamples = (int)(TargetRate * TargetChannels * 0.032);  // trim back to 32ms

    private readonly object _lifecycleLock = new();
    private readonly FloatRingBuffer _ring = new(TargetRate * TargetChannels / 2); // 500ms backing array
    private readonly NoiseGateProcessor _noiseGate = new(TargetRate, TargetChannels);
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

    public bool Enabled { get; set; } = true;
    public bool Muted { get; set; }
    public float GainDb { get; set; }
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

    public float Peak => Volatile.Read(ref _peak);
    public float Rms => Volatile.Read(ref _rms);
    public bool IsGateOpen => _noiseGate.IsGateOpen;
    public string? ActiveDeviceId => _activeDeviceId;

    public void SetCaptureDevice(MMDevice? device)
    {
        lock (_lifecycleLock)
        {
            if (_disposed) return;
            if (device is null)
            {
                StopCaptureLocked();
                return;
            }

            if (string.Equals(_activeDeviceId, device.ID, StringComparison.OrdinalIgnoreCase) && _capture is not null)
            {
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
            }
            catch
            {
                StopCaptureLocked();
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
            _ring.Write(_captureReadBuf.AsSpan(0, read), MaxBufferedSamples, TrimTargetSamples);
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
        float gain = AudioMath.DbToLinear(Math.Clamp(GainDb, -24f, 18f));
        float targetMute = Muted ? 0f : 1f;
        float step = 1f / (TargetRate * 0.010f); // 10ms click-free mute ramp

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
        }
    }
}
