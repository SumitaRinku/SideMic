namespace SideMic.App.SystemIntegration;

/// <summary>
/// Turns Velopack's 0–100 progress callback into bytes downloaded and a download speed.
/// Velopack only reports percentages: a full package maps 0–100% to its size, while the delta path
/// spends 0–70% downloading the deltas and 70–100% applying them locally. If the delta path fails,
/// Velopack restarts at 0% with the full package; a drop in progress switches to that plan.
/// </summary>
public sealed class DownloadMeter
{
    private const double DeltaDownloadSpan = 70;
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(3);

    private readonly long _fullSize;
    private readonly Queue<(DateTime At, long Bytes)> _samples = new();
    private long _total;
    private double _span;
    private int _lastProgress;

    public DownloadMeter(long deltasSize, long fullSize, bool usesDeltas)
    {
        _fullSize = fullSize;
        _total = usesDeltas ? deltasSize : fullSize;
        _span = usesDeltas ? DeltaDownloadSpan : 100;
    }

    public long TotalBytes => _total;
    public long DownloadedBytes { get; private set; }

    /// <summary>True once the bytes are all here and Velopack is verifying or applying them.</summary>
    public bool Finishing => _lastProgress >= _span;

    public void Report(int progress, DateTime now)
    {
        if (progress < _lastProgress)
        {
            // Delta path failed: Velopack starts over with the full package.
            _total = _fullSize;
            _span = 100;
            _samples.Clear();
        }
        _lastProgress = progress;

        double fraction = Math.Clamp(progress / _span, 0, 1);
        DownloadedBytes = (long)Math.Round(_total * fraction);
        _samples.Enqueue((now, DownloadedBytes));
    }

    /// <summary>Average speed over the last few seconds, in bytes per second; 0 once finished or stalled.</summary>
    public double BytesPerSecond(DateTime now)
    {
        if (Finishing) return 0;
        while (_samples.Count > 1 && now - _samples.Peek().At > Window) _samples.Dequeue();
        if (_samples.Count == 0) return 0;

        var (firstAt, firstBytes) = _samples.Peek();
        double seconds = (now - firstAt).TotalSeconds;
        // A lone sample older than the window means nothing has arrived for a while.
        if (seconds <= 0.25 || (_samples.Count == 1 && seconds > Window.TotalSeconds)) return 0;
        return Math.Max(0, DownloadedBytes - firstBytes) / seconds;
    }
}
