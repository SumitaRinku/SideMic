using NAudio.Wave;
using SoundTouch;

namespace VoxDeck.App.Audio;

public sealed class SoundTouchSampleProvider : ISampleProvider
{
    private readonly ISampleProvider _source;
    private readonly SoundTouchProcessor _processor;
    private readonly float[] _sourceBuffer;
    private readonly float[] _receiveBuffer;
    private readonly Queue<float> _outputQueue = new();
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
        _outputQueue.Clear();
        _sourceEnded = false;
        _flushed = false;
    }

    public int Read(float[] buffer, int offset, int count)
    {
        if (IsBypassed && _outputQueue.Count == 0 && !_sourceEnded)
        {
            return _source.Read(buffer, offset, count);
        }

        int channels = WaveFormat.Channels;
        while (_outputQueue.Count < count)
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
                for (int i = 0; i < sampleCount; i++)
                {
                    _outputQueue.Enqueue(_receiveBuffer[i]);
                }
            }

            if (_sourceEnded && drainedAny == 0)
            {
                break;
            }
        }

        int copied = 0;
        while (copied < count && _outputQueue.Count > 0)
        {
            buffer[offset + copied] = _outputQueue.Dequeue();
            copied++;
        }

        return copied;
    }
}
