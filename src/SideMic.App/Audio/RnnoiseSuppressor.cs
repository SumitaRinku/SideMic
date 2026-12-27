using System.Runtime.InteropServices;

namespace SideMic.App.Audio;

/// <summary>
/// AI noise suppression for the microphone, using Xiph's RNNoise (BSD-3-Clause) through its native DLL.
/// RNNoise works on mono 48 kHz frames of 480 samples (10 ms), so each channel gets its own state and the
/// audio is re-framed internally. Output is delayed by exactly one frame (10 ms) while active.
/// If the native library cannot be loaded the suppressor turns itself off and passes audio through.
/// </summary>
public sealed class RnnoiseSuppressor : IDisposable
{
    public const int FrameSize = 480;
    public const int RequiredSampleRate = 48000;
    public const float LatencyMs = FrameSize * 1000f / RequiredSampleRate;

    // RNNoise expects 16-bit-range floats.
    private const float ToRnn = 32768f;
    private const float FromRnn = 1f / 32768f;

    private readonly int _channels;
    private readonly IntPtr[] _states;
    private readonly float[][] _inFifo;
    private readonly float[][] _outFifo;
    private readonly int[] _inCount;
    private readonly int[] _outCount;
    private readonly float[] _frameIn = new float[FrameSize];
    private readonly float[] _frameOut = new float[FrameSize];
    private bool _wasActive;
    private bool _disposed;

    public bool Enabled { get; set; }

    /// <summary>False once the native library failed to load or run; the suppressor then passes audio through.</summary>
    public bool Available { get; private set; } = true;

    public string? Error { get; private set; }

    public RnnoiseSuppressor(int channels = 2)
    {
        _channels = Math.Max(1, channels);
        _states = new IntPtr[_channels];
        _inFifo = new float[_channels][];
        _outFifo = new float[_channels][];
        _inCount = new int[_channels];
        _outCount = new int[_channels];
        for (int c = 0; c < _channels; c++)
        {
            // Input can accumulate at most one partial frame; output holds the primed frame plus one processed block.
            _inFifo[c] = new float[FrameSize * 2];
            _outFifo[c] = new float[FrameSize * 2 + 4096];
        }
    }

    /// <summary>Denoises interleaved samples in place. Does nothing when disabled or unavailable.</summary>
    public void Process(Span<float> buffer)
    {
        bool active = Enabled && Available && !_disposed;
        if (!active)
        {
            _wasActive = false;
            return;
        }

        try
        {
            if (!_wasActive)
            {
                Restart();
                _wasActive = true;
            }

            const int maxFramesPerChunk = 4096;
            int totalFrames = buffer.Length / _channels;
            for (int start = 0; start < totalFrames; start += maxFramesPerChunk)
            {
                int frames = Math.Min(maxFramesPerChunk, totalFrames - start);
                var chunk = buffer.Slice(start * _channels, frames * _channels);
                for (int c = 0; c < _channels; c++)
                {
                    ProcessChannel(chunk, c, frames);
                }
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException or SEHException)
        {
            Available = false;
            Error = ex.Message;
            _wasActive = false;
        }
    }

    private void ProcessChannel(Span<float> buffer, int channel, int frames)
    {
        var inFifo = _inFifo[channel];
        var outFifo = _outFifo[channel];
        int inCount = _inCount[channel];
        int outCount = _outCount[channel];
        IntPtr state = _states[channel];

        int pos = 0;
        while (pos < frames)
        {
            int take = Math.Min(FrameSize - inCount, frames - pos);
            for (int i = 0; i < take; i++)
            {
                inFifo[inCount + i] = buffer[(pos + i) * _channels + channel];
            }
            inCount += take;
            pos += take;

            if (inCount == FrameSize)
            {
                for (int i = 0; i < FrameSize; i++) _frameIn[i] = inFifo[i] * ToRnn;
                Native.rnnoise_process_frame(state, _frameOut, _frameIn);
                for (int i = 0; i < FrameSize; i++) outFifo[outCount + i] = _frameOut[i] * FromRnn;
                outCount += FrameSize;
                inCount = 0;
            }
        }

        // The output FIFO holds one primed frame of silence, so there are always at least `frames` samples to hand back.
        for (int i = 0; i < frames; i++)
        {
            buffer[i * _channels + channel] = outFifo[i];
        }
        outCount -= frames;
        Array.Copy(outFifo, frames, outFifo, 0, outCount);

        _inCount[channel] = inCount;
        _outCount[channel] = outCount;
    }

    private void Restart()
    {
        for (int c = 0; c < _channels; c++)
        {
            if (_states[c] != IntPtr.Zero) Native.rnnoise_destroy(_states[c]);
            _states[c] = Native.rnnoise_create(IntPtr.Zero);
            if (_states[c] == IntPtr.Zero) throw new DllNotFoundException("rnnoise_create returned null.");
            _inCount[c] = 0;
            // One frame of silence up front so output never runs dry while input is being framed.
            Array.Clear(_outFifo[c], 0, FrameSize);
            _outCount[c] = FrameSize;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        for (int c = 0; c < _channels; c++)
        {
            if (_states[c] != IntPtr.Zero)
            {
                try { Native.rnnoise_destroy(_states[c]); } catch { }
                _states[c] = IntPtr.Zero;
            }
        }
    }

    private static class Native
    {
        private const string Lib = "rnnoise";

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        public static extern IntPtr rnnoise_create(IntPtr model);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        public static extern void rnnoise_destroy(IntPtr state);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        public static extern float rnnoise_process_frame(IntPtr state, [Out] float[] output, [In] float[] input);
    }
}
