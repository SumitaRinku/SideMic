using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using VoxDeck.App.Models;

namespace VoxDeck.App.Audio;

public sealed class LoopbackVerifier(AudioDeviceService deviceService)
{
    public async Task<LoopbackTestResult> VerifyAsync(
        string renderDeviceId,
        string captureDeviceId,
        CancellationToken ct = default)
    {
        using var renderDev = deviceService.GetDeviceById(renderDeviceId);
        using var captureDev = deviceService.GetDeviceById(captureDeviceId);

        if (renderDev is null || captureDev is null)
        {
            return new LoopbackTestResult
            {
                Passed = false,
                PeakDb = AudioMath.MinDb,
                RmsDb = AudioMath.MinDb,
                Message = VoxDeck.App.SystemIntegration.BackendText.L("找不到虚拟麦克风设备。", "Virtual microphone device not found.")
            };
        }

        var recordedSamples = new List<float>();
        var recLock = new object();

        using var capture = new WasapiCapture(captureDev, true, 20);
        var buffered = new BufferedWaveProvider(capture.WaveFormat)
        {
            DiscardOnBufferOverflow = true,
            ReadFully = false
        };
        ISampleProvider capSample = buffered.ToSampleProvider();
        var drainBuf = new float[4096];

        capture.DataAvailable += (_, e) =>
        {
            if (e.BytesRecorded <= 0) return;
            buffered.AddSamples(e.Buffer, 0, e.BytesRecorded);
            while (true)
            {
                int read = capSample.Read(drainBuf, 0, drainBuf.Length);
                if (read <= 0) break;
                lock (recLock)
                {
                    for (int i = 0; i < read; i++) recordedSamples.Add(drainBuf[i]);
                }
            }
        };

        var testTone = new ChimeToneProvider(AudioClipDecoder.TargetSampleRate, 0.55);
        var safeRender = AudioEngine.CreateWasapiSafeProvider(testTone, renderDev);
        using var output = new WasapiOut(renderDev, AudioClientShareMode.Shared, true, 30);

        capture.StartRecording();
        await Task.Delay(120, ct);

        output.Init(safeRender);
        output.Play();

        await Task.Delay(850, ct);
        output.Stop();
        capture.StopRecording();

        float[] arr;
        lock (recLock)
        {
            arr = [.. recordedSamples];
        }

        float peak = AudioMath.ComputePeak(arr);
        float rms = AudioMath.ComputeRms(arr);
        float peakDb = AudioMath.LinearToDb(peak);
        float rmsDb = AudioMath.LinearToDb(rms);
        bool passed = peakDb > -38f;

        string msg = passed
            ? VoxDeck.App.SystemIntegration.BackendText.L(
                $"通路正常（峰值 {peakDb:F1} dBFS）",
                $"Loopback OK (Peak {peakDb:F1} dBFS)")
            : VoxDeck.App.SystemIntegration.BackendText.L(
                $"未收到信号（峰值 {peakDb:F1} dBFS）。请检查虚拟麦克风是否被静音，或麦克风隐私权限是否开启。",
                $"No signal received (Peak {peakDb:F1} dBFS). Check that the virtual mic is unmuted and Windows microphone privacy permissions are enabled.");

        return new LoopbackTestResult
        {
            Passed = passed,
            PeakDb = peakDb,
            RmsDb = rmsDb,
            Message = msg
        };
    }

    private sealed class ChimeToneProvider(int sampleRate, double durationSec) : ISampleProvider
    {
        private readonly long _totalFrames = (long)(sampleRate * durationSec);
        private long _frame;

        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 2);

        public int Read(float[] buffer, int offset, int count)
        {
            int frames = count / 2;
            int written = 0;
            for (int f = 0; f < frames && _frame < _totalFrames; f++, _frame++)
            {
                double t = _frame / (double)sampleRate;
                double env = Math.Sin(Math.PI * (_frame / (double)_totalFrames));
                float s = (float)(0.25 * env * (Math.Sin(2 * Math.PI * 523.25 * t) * 0.6 + Math.Sin(2 * Math.PI * 659.25 * t) * 0.4));
                buffer[offset + f * 2] = s;
                buffer[offset + f * 2 + 1] = s;
                written += 2;
            }
            return written;
        }
    }
}
