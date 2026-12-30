using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;

namespace SideMic.App.Audio;

/// <summary>
/// Captures audio exclusively from a target process tree (e.g. an isolated WebView2 browser), or from everything
/// except that tree,
/// using Windows 11 (build 20348+) Process-Specific Audio Loopback (<c>VAD\Process_Loopback</c>)
/// into an <see cref="AdaptiveRingBuffer"/> in 48 kHz stereo IEEE float format.
/// </summary>
public sealed class ProcessAudioLoopbackProvider : ISampleProvider, IDisposable
{
    private const string VirtualAudioDeviceProcessLoopback = @"VAD\Process_Loopback";
    private const uint AudioClientActivationTypeProcessLoopback = 1;
    private const uint ProcessLoopbackModeIncludeTargetProcessTree = 0;
    private const uint ProcessLoopbackModeExcludeTargetProcessTree = 1;
    private const ushort VtBlob = 65;

    private static readonly Guid IidIAudioClient = new("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2");

    private readonly object _lifecycleLock = new();
    private readonly AdaptiveRingBuffer _ring;
    private readonly bool _excludeTarget;
    private readonly bool _lowLatency;
    private readonly string _threadName;

    private Thread? _workerThread;
    private ManualResetEventSlim? _stopEvent;
    private uint _targetProcessId;
    // Bumped on every start/stop. A capture thread only touches shared state while its generation is current,
    // so stopping never has to wait for the thread (WASAPI activation can hang for a while).
    private int _generation;
    private volatile bool _isCapturing;
    private volatile bool _hasTestSamples;
    private string? _lastError;
    private float _capturedPeak;
    private float _capturedRms;
    private bool _disposed;

    /// <param name="excludeTarget">Capture every process except the target tree instead of only that tree.</param>
    /// <param name="lowLatency">Use a much smaller, self-tuning jitter buffer.</param>
    public ProcessAudioLoopbackProvider(bool excludeTarget = false, bool lowLatency = false, string threadName = "SideMic.BrowserLoopback")
    {
        _excludeTarget = excludeTarget;
        _lowLatency = lowLatency;
        _threadName = threadName;
        _ring = lowLatency
            ? AdaptiveRingBuffer.CreateLowLatency(AudioClipDecoder.TargetSampleRate)
            : new AdaptiveRingBuffer(AudioClipDecoder.TargetSampleRate, capacityMs: 320, targetMs: 42, primeMs: 28);
    }

    public static bool IsSupported => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 20348);

    public WaveFormat WaveFormat => AudioClipDecoder.CanonicalFormat;

    public uint TargetProcessId => (uint)Volatile.Read(ref _targetProcessId);

    public bool IsCapturing => _isCapturing;

    internal AdaptiveRingBuffer Buffer => _ring;

    internal bool HasActiveSignal => _isCapturing || _hasTestSamples;

    public string? LastError => Volatile.Read(ref _lastError);

    public float CapturedPeak => Volatile.Read(ref _capturedPeak);

    public float CapturedRms => Volatile.Read(ref _capturedRms);

    public void StartCapture(uint processId)
    {
        if (processId == 0)
        {
            StopCapture();
            return;
        }

        lock (_lifecycleLock)
        {
            if (_disposed) return;

            if (_targetProcessId == processId && _workerThread is { IsAlive: true })
            {
                return;
            }

            StopCaptureLocked();

            if (!IsSupported)
            {
                Volatile.Write(ref _lastError, SideMic.App.SystemIntegration.BackendText.L(
                    "网页混音需要 Windows 11（Build 20348 及以上）。",
                    "Web audio mixing requires Windows 11 (Build 20348 or later)."));
                return;
            }

            Volatile.Write(ref _lastError, null);
            _hasTestSamples = false;
            _ring.Clear();

            var stopEvent = new ManualResetEventSlim(false);
            _stopEvent = stopEvent;
            Volatile.Write(ref _targetProcessId, processId);
            int generation = Interlocked.Increment(ref _generation);

            var thread = new Thread(() => CaptureLoop(processId, stopEvent, generation))
            {
                IsBackground = true,
                Priority = ThreadPriority.AboveNormal,
                Name = _threadName
            };
            thread.SetApartmentState(ApartmentState.MTA);
            _workerThread = thread;
            thread.Start();
        }
    }

    public void StopCapture()
    {
        lock (_lifecycleLock)
        {
            StopCaptureLocked();
        }
    }

    /// <summary>Stops capture only if it still targets <paramref name="processId"/>, so a late stop from
    /// an old browser window cannot cut off a newer one.</summary>
    public void StopCapture(uint processId)
    {
        lock (_lifecycleLock)
        {
            if (_targetProcessId == processId)
            {
                StopCaptureLocked();
            }
        }
    }

    private bool IsCurrent(int generation) => Volatile.Read(ref _generation) == generation;

    /// <summary>Publishes worker state under the lifecycle lock so a concurrent stop cannot be overwritten.</summary>
    private bool PublishIfCurrent(int generation, bool capturing, string? error, bool setError)
    {
        lock (_lifecycleLock)
        {
            if (!IsCurrent(generation)) return false;
            _isCapturing = capturing;
            if (setError) Volatile.Write(ref _lastError, error);
            return true;
        }
    }

    public int Read(float[] buffer, int offset, int count)
    {
        if (!_isCapturing && !_hasTestSamples)
        {
            Array.Clear(buffer, offset, count);
            DecayMetersToSilence();
            return count;
        }

        int got = _ring.Read(buffer, offset, count);
        if (got < count)
        {
            Array.Clear(buffer, offset + got, count - got);
        }

        if (_ring.IsPriming && _ring.BufferedFrames < 1.0)
        {
            DecayMetersToSilence();
        }

        return count;
    }

    internal void WriteTestSamples(ReadOnlySpan<float> stereoSamples)
    {
        if (stereoSamples.Length <= 0) return;
        _hasTestSamples = true;
        var (p, r) = MeteringSampleProvider.MeasureAndDecay(stereoSamples, Volatile.Read(ref _capturedPeak));
        Volatile.Write(ref _capturedPeak, p);
        Volatile.Write(ref _capturedRms, r);
        _ring.Write(stereoSamples);
    }

    private void DecayMetersToSilence()
    {
        float p = Volatile.Read(ref _capturedPeak) * 0.7f;
        Volatile.Write(ref _capturedPeak, p < 1e-6f ? 0f : p);
        Volatile.Write(ref _capturedRms, 0f);
    }

    /// <summary>Signals the worker to stop without waiting for it; the worker disposes its own stop event.</summary>
    private Thread? StopCaptureLocked()
    {
        Interlocked.Increment(ref _generation);
        _isCapturing = false;
        Volatile.Write(ref _targetProcessId, 0);

        var stopEvent = _stopEvent;
        var thread = _workerThread;
        _stopEvent = null;
        _workerThread = null;

        if (stopEvent is not null)
        {
            try { stopEvent.Set(); } catch { }
        }

        _hasTestSamples = false;
        _ring.Clear();
        Volatile.Write(ref _capturedPeak, 0f);
        Volatile.Write(ref _capturedRms, 0f);
        return thread;
    }

    private void CaptureLoop(uint processId, ManualResetEventSlim stopEvent, int generation)
    {
        try
        {
            CaptureLoopCore(processId, stopEvent, generation);
        }
        finally
        {
            stopEvent.Dispose();
        }
    }

    private void CaptureLoopCore(uint processId, ManualResetEventSlim stopEvent, int generation)
    {
        if (_lowLatency) AudioThreadPriority.Raise();

        float[] floatBuf = new float[8192];
        int consecutiveFailures = 0;

        while (!stopEvent.IsSet)
        {
            AudioClient? client = null;
            AudioCaptureClient? captureClient = null;
            EventWaitHandle? audioReadyEvent = null;

            try
            {
                client = ActivateProcessLoopbackClient(processId, _excludeTarget);
                var fmt = AudioClipDecoder.CanonicalFormat;
                client.Initialize(
                    AudioClientShareMode.Shared,
                    AudioClientStreamFlags.Loopback | AudioClientStreamFlags.EventCallback,
                    200_000, // 20 ms
                    0,
                    fmt,
                    Guid.Empty);

                audioReadyEvent = new EventWaitHandle(false, EventResetMode.AutoReset);
                client.SetEventHandle(audioReadyEvent.SafeWaitHandle.DangerousGetHandle());
                captureClient = client.AudioCaptureClient;

                if (IsCurrent(generation)) _ring.Clear();
                client.Start();
                if (!PublishIfCurrent(generation, capturing: true, error: null, setError: true))
                {
                    try { client.Stop(); } catch { }
                    break;
                }
                consecutiveFailures = 0;

                WaitHandle[] waitHandles = [audioReadyEvent, stopEvent.WaitHandle];

                while (!stopEvent.IsSet)
                {
                    int signaled = WaitHandle.WaitAny(waitHandles, 50);
                    if (stopEvent.IsSet || signaled == 1)
                    {
                        break;
                    }

                    DrainPackets(captureClient, ref floatBuf, generation);
                }

                try { client.Stop(); } catch { }
                break;
            }
            catch (Exception ex)
            {
                // A stopped or superseded worker just exits; never let an exception escape the thread.
                if (stopEvent.IsSet || !IsCurrent(generation)) break;

                consecutiveFailures++;
                PublishIfCurrent(generation, capturing: false, error: ex.Message, setError: true);

                if (ex is PlatformNotSupportedException ||
                    consecutiveFailures >= 5 ||
                    !IsProcessAlive(processId))
                {
                    break;
                }

                try { stopEvent.Wait(400); } catch { break; }
            }
            finally
            {
                PublishIfCurrent(generation, capturing: false, error: null, setError: false);
                try { captureClient?.Dispose(); } catch { }
                try { client?.Dispose(); } catch { }
                try { audioReadyEvent?.Dispose(); } catch { }
            }
        }
    }

    private void DrainPackets(AudioCaptureClient captureClient, ref float[] floatBuf, int generation)
    {
        int packetFrames = captureClient.GetNextPacketSize();
        while (packetFrames > 0)
        {
            IntPtr dataPtr = captureClient.GetBuffer(out int numFrames, out AudioClientBufferFlags flags);
            int sampleCount = 0;
            try
            {
                if (numFrames > 0)
                {
                    sampleCount = numFrames * AudioClipDecoder.TargetChannels;
                    if (floatBuf.Length < sampleCount)
                    {
                        floatBuf = new float[sampleCount];
                    }

                    if ((flags & AudioClientBufferFlags.Silent) != 0 || dataPtr == IntPtr.Zero)
                    {
                        Array.Clear(floatBuf, 0, sampleCount);
                    }
                    else
                    {
                        Marshal.Copy(dataPtr, floatBuf, 0, sampleCount);
                    }
                }
            }
            finally
            {
                captureClient.ReleaseBuffer(numFrames);
            }

            if (sampleCount > 0 && IsCurrent(generation))
            {
                var span = floatBuf.AsSpan(0, sampleCount);
                var (p, r) = MeteringSampleProvider.MeasureAndDecay(span, Volatile.Read(ref _capturedPeak));
                Volatile.Write(ref _capturedPeak, p);
                Volatile.Write(ref _capturedRms, r);
                _ring.Write(span);
            }

            packetFrames = captureClient.GetNextPacketSize();
        }
    }

    private static AudioClient ActivateProcessLoopbackClient(uint processId, bool excludeTarget)
    {
        var actParams = new AudioClientActivationParams
        {
            ActivationType = AudioClientActivationTypeProcessLoopback,
            ProcessLoopbackParams = new AudioClientProcessLoopbackParams
            {
                TargetProcessId = processId,
                ProcessLoopbackMode = excludeTarget
                    ? ProcessLoopbackModeExcludeTargetProcessTree
                    : ProcessLoopbackModeIncludeTargetProcessTree
            }
        };

        int actSize = Marshal.SizeOf<AudioClientActivationParams>();
        int pvSize = Marshal.SizeOf<BlobPropVariant>();
        IntPtr actPtr = Marshal.AllocHGlobal(actSize);
        IntPtr pvPtr = Marshal.AllocHGlobal(pvSize);

        try
        {
            Marshal.StructureToPtr(actParams, actPtr, false);
            var pv = new BlobPropVariant
            {
                vt = VtBlob,
                cbSize = (uint)actSize,
                pBlobData = actPtr
            };
            Marshal.StructureToPtr(pv, pvPtr, false);

            var handler = new ActivateCompletionHandler();
            ActivateAudioInterfaceAsync(
                VirtualAudioDeviceProcessLoopback,
                IidIAudioClient,
                pvPtr,
                handler,
                out var operation);

            try
            {
                var rawClient = handler.Task.GetAwaiter().GetResult();
                return new AudioClient(rawClient);
            }
            finally
            {
                if (operation is not null)
                {
                    try { Marshal.ReleaseComObject(operation); } catch { }
                }
            }
        }
        finally
        {
            Marshal.FreeHGlobal(pvPtr);
            Marshal.FreeHGlobal(actPtr);
        }
    }

    private static bool IsProcessAlive(uint processId)
    {
        try
        {
            using var proc = Process.GetProcessById((int)processId);
            return !proc.HasExited;
        }
        catch
        {
            return false;
        }
    }

    public void Dispose()
    {
        Thread? thread;
        lock (_lifecycleLock)
        {
            if (_disposed) return;
            _disposed = true;
            thread = StopCaptureLocked();
        }

        // On shutdown give the worker a moment to release its COM objects; never on the worker itself.
        if (thread is { IsAlive: true } && Thread.CurrentThread != thread)
        {
            try { thread.Join(500); } catch { }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AudioClientProcessLoopbackParams
    {
        public uint TargetProcessId;
        public uint ProcessLoopbackMode;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AudioClientActivationParams
    {
        public uint ActivationType;
        public AudioClientProcessLoopbackParams ProcessLoopbackParams;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BlobPropVariant
    {
        public ushort vt;
        public ushort wReserved1;
        public ushort wReserved2;
        public ushort wReserved3;
        public uint cbSize;
        public IntPtr pBlobData;
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90")]
    private interface IAgileObject
    {
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D")]
    private interface IActivateAudioInterfaceAsyncOperation
    {
        void GetActivateResult(
            out int activateResult,
            [MarshalAs(UnmanagedType.IUnknown)] out object activatedInterface);
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("41D949AB-9862-444A-80F6-C261334DA5EB")]
    private interface IActivateAudioInterfaceCompletionHandler
    {
        void ActivateCompleted(IActivateAudioInterfaceAsyncOperation activateOperation);
    }

    private sealed class ActivateCompletionHandler : IActivateAudioInterfaceCompletionHandler, IAgileObject
    {
        private readonly TaskCompletionSource<IAudioClient> _tcs =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<IAudioClient> Task => _tcs.Task;

        public void ActivateCompleted(IActivateAudioInterfaceAsyncOperation activateOperation)
        {
            try
            {
                activateOperation.GetActivateResult(out int hr, out object activatedInterface);
                if (hr < 0)
                {
                    _tcs.TrySetException(Marshal.GetExceptionForHR(hr) ?? new COMException("ActivateAudioInterfaceAsync failed", hr));
                }
                else
                {
                    _tcs.TrySetResult((IAudioClient)activatedInterface);
                }
            }
            catch (Exception ex)
            {
                _tcs.TrySetException(ex);
            }
        }
    }

    [DllImport("mmdevapi.dll", ExactSpelling = true, PreserveSig = false)]
    private static extern void ActivateAudioInterfaceAsync(
        [MarshalAs(UnmanagedType.LPWStr)] string deviceInterfacePath,
        [MarshalAs(UnmanagedType.LPStruct)] Guid riid,
        IntPtr activationParams,
        IActivateAudioInterfaceCompletionHandler completionHandler,
        out IActivateAudioInterfaceAsyncOperation activationOperation);
}
