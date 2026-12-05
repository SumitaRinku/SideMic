using NAudio.Wave;
using SoundTouch;

namespace SideMic.App.Audio;

public sealed class SoundTouchSampleProvider : ISampleProvider
{
    private readonly ISampleProvider _source;
    private readonly SoundTouchProcessor _processor;
    private readonly float[] _sourceBuffer;
    private readonly float[] _receiveBuffer;
    // Linear FIFO (compacted on demand) instead of Queue<float>: bulk Array.Copy rather than
    // one Enqueue/Dequeue call per sample on the audio thread.
    private float[] _out = new float[16384];
    private int _outStart;
    private int _outCount;
    private bool _sourceEnded;
    private bool _flushed;

    public WaveFormat WaveFormat => _source.WaveFormat;

    public double Speed
    {
        get => _processor.Tempo;
        set => _processor.Tempo = Math.Clamp(value, 0.5, 2.0);
    }

    public double PitchSemitones
    {
        get => _processor.PitchSemiTones;
        set => _processor.PitchSemiTones = Math.Clamp(value, -12.0, 12.0);
    }

    public SoundTouchSampleProvider(ISampleProvider source, double speed = 1.0, double pitchSemitones = 0.0)
    {
        _source = source;
        _processor = new SoundTouchProcessor
        {
            SampleRate = source.WaveFormat.SampleRate,
            Channels = source.WaveFormat.Channels,
            Tempo = Math.Clamp(speed, 0.5, 2.0),
            PitchSemiTones = Math.Clamp(pitchSemitones, -12.0, 12.0)
        };
        int channels = source.WaveFormat.Channels;
        _sourceBuffer = new float[2048 * channels];
        _receiveBuffer = new float[4096 * channels];
    }

    public bool IsBypassed =>
        Math.Abs(_processor.Tempo - 1.0) < 0.001 &&
        Math.Abs(_processor.PitchSemiTones) < 0.01;

    public void Reset()
    {
        _processor.Clear();
        _outStart = 0;
        _outCount = 0;
        _sourceEnded = false;
        _flushed = false;
    }

    public int Read(float[] buffer, int offset, int count)
    {
        if (IsBypassed && _outCount == 0 && !_sourceEnded)
        {
            return _source.Read(buffer, offset, count);
        }

        int channels = WaveFormat.Channels;
        while (_outCount < count)
        {
            if (!_sourceEnded)
            {
                int read = _source.Read(_sourceBuffer, 0, _sourceBuffer.Length);
                if (read > 0)
                {
                    _processor.PutSamples(_sourceBuffer, read / channels);
                }
                else
                {
                    _sourceEnded = true;
                    if (!_flushed)
                    {
                        _processor.Flush();
                        _flushed = true;
                    }
                }
            }

            int drainedAny = 0;
            while (true)
            {
                int frames = _processor.ReceiveSamples(_receiveBuffer, _receiveBuffer.Length / channels);
                if (frames <= 0) break;

                int sampleCount = frames * channels;
                drainedAny += sampleCount;
                Append(_receiveBuffer, sampleCount);
            }

            if (_sourceEnded && drainedAny == 0)
            {
                break;
            }
        }

        int copied = Math.Min(count, _outCount);
        if (copied > 0)
        {
            Array.Copy(_out, _outStart, buffer, offset, copied);
            _outStart += copied;
            _outCount -= copied;
            if (_outCount == 0) _outStart = 0;
        }

        return copied;
    }

    private void Append(float[] src, int n)
    {
        if (_outStart + _outCount + n > _out.Length)
        {
            if (_outCount + n > _out.Length)
            {
                var bigger = new float[Math.Max(_out.Length * 2, _outCount + n)];
                Array.Copy(_out, _outStart, bigger, 0, _outCount);
                _out = bigger;
            }
            else
            {
                Array.Copy(_out, _outStart, _out, 0, _outCount);
            }
            _outStart = 0;
        }
        Array.Copy(src, 0, _out, _outStart + _outCount, n);
        _outCount += n;
    }
}
