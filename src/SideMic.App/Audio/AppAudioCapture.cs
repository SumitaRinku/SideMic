using SideMic.App.Models;
using SideMic.App.SystemIntegration;

namespace SideMic.App.Audio;

/// <summary>
/// Captures the PC's sound for the virtual mic: either everything except SideMic itself, or only the chosen programs.
/// Programs are matched by exe name and followed as they start and exit.
/// </summary>
public sealed class AppAudioCapture : IDisposable
{
    private static readonly TimeSpan SyncInterval = TimeSpan.FromSeconds(2);
    private const int MaxTrees = 16;

    private readonly object _lock = new();
    private readonly System.Threading.Timer _syncTimer;
    private readonly Dictionary<uint, (string Exe, ProcessAudioLoopbackProvider Provider)> _active = [];
    // What the audio thread mixes; replaced as a whole, never edited.
    private volatile ProcessAudioLoopbackProvider[] _mix = [];
    private float[] _scratch = new float[4096];

    private bool _enabled;
    private AppAudioMode _mode;
    private string[] _apps = [];
    private string? _error;
    private bool _capturing;
    private bool _disposed;

    public AppAudioCapture()
    {
        _syncTimer = new System.Threading.Timer(_ => Sync(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    /// <summary>Raised off the audio thread when capture starts, stops or fails.</summary>
    public event Action? StateChanged;

    public bool IsCapturing => Volatile.Read(ref _capturing);
    public string? LastError => Volatile.Read(ref _error);

    /// <summary>Whether these settings ask for any capture at all.</summary>
    public static bool IsWanted(AppSettings s) =>
        s.AppAudioEnabled && (s.AppAudioMode == AppAudioMode.System || s.AppAudioApps.Length > 0);

    public void Configure(AppSettings s)
    {
        bool wanted = IsWanted(s);
        lock (_lock)
        {
            if (_disposed) return;
            // Runs on every fader move, so an unchanged choice must cost nothing.
            if (_enabled == wanted && (!wanted || (_mode == s.AppAudioMode && _apps.AsSpan().SequenceEqual(s.AppAudioApps)))) return;

            if (_mode != s.AppAudioMode) StopAllLocked();
            _enabled = wanted;
            _mode = s.AppAudioMode;
            _apps = s.AppAudioApps;
            _syncTimer.Change(TimeSpan.Zero, wanted ? SyncInterval : Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>The exe names being captured right now.</summary>
    public HashSet<string> GetCapturedApps()
    {
        lock (_lock)
        {
            return _active.Values.Where(a => a.Provider.IsCapturing).Select(a => a.Exe).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
    }

    /// <summary>Drops buffered audio, so a reopened output does not start by playing (or draining) a stale backlog.</summary>
    public void Flush()
    {
        foreach (var p in _mix) p.Buffer.Clear();
    }

    /// <summary>Fills <paramref name="buffer"/> with the captured mix; called on the output device's thread.</summary>
    public void Read(float[] buffer, int count)
    {
        Array.Clear(buffer, 0, count);
        var mix = _mix;
        if (mix.Length == 0) return;
        if (mix.Length == 1)
        {
            mix[0].Read(buffer, 0, count);
            return;
        }

        if (_scratch.Length < count) _scratch = new float[count];
        foreach (var provider in mix)
        {
            provider.Read(_scratch, 0, count);
            for (int i = 0; i < count; i++) buffer[i] += _scratch[i];
        }
    }

    private void Sync()
    {
        try
        {
            bool changed;
            lock (_lock)
            {
                if (_disposed) return;
                string? error = SyncLocked();
                bool capturing = _active.Values.Any(a => a.Provider.IsCapturing);
                changed = capturing != _capturing || error != _error;
                Volatile.Write(ref _capturing, capturing);
                Volatile.Write(ref _error, error);
            }
            if (changed) StateChanged?.Invoke();
        }
        catch
        {
            // Never let the ticker die; the next tick tries again.
        }
    }

    private string? SyncLocked()
    {
        if (!_enabled)
        {
            StopAllLocked();
            return null;
        }
        if (!ProcessAudioLoopbackProvider.IsSupported)
        {
            return BackendText.L("采集电脑声音需要 Windows 11。", "Capturing PC audio requires Windows 11.");
        }

        uint ownPid = (uint)Environment.ProcessId;
        List<ProcessEntry> targets = _mode == AppAudioMode.System
            ? [new ProcessEntry(ownPid, 0, string.Empty)]
            : ProcessTree.Snapshot().ResolveRoots(_apps, ownPid);
        if (targets.Count > MaxTrees) targets.RemoveRange(MaxTrees, targets.Count - MaxTrees);

        bool listChanged = false;
        var wanted = targets.Select(t => t.Pid).ToHashSet();
        foreach (uint pid in _active.Keys.Where(p => !wanted.Contains(p)).ToList())
        {
            _active[pid].Provider.StopCapture();
            _active.Remove(pid);
            listChanged = true;
        }

        string? error = null;
        foreach (var target in targets)
        {
            if (!_active.TryGetValue(target.Pid, out var item))
            {
                item = (target.Exe, new ProcessAudioLoopbackProvider(_mode == AppAudioMode.System, lowLatency: true, "SideMic.AppLoopback"));
                _active[target.Pid] = item;
                listChanged = true;
            }
            error ??= item.Provider.LastError;
            // Does nothing while capture runs; restarts it if its thread gave up (e.g. the audio service restarted).
            item.Provider.StartCapture(target.Pid);
        }
        if (listChanged)
        {
            _mix = _active.Values.Select(a => a.Provider).ToArray();
            // Capture starts on its own threads; look again soon so the page learns whether it worked.
            _syncTimer.Change(TimeSpan.FromMilliseconds(400), SyncInterval);
        }
        return error;
    }

    private void StopAllLocked()
    {
        _mix = [];
        foreach (var item in _active.Values) item.Provider.StopCapture();
        _active.Clear();
    }

    internal void AttachTestProvider(ProcessAudioLoopbackProvider provider) => _mix = [.. _mix, provider];

    public void Dispose()
    {
        List<ProcessAudioLoopbackProvider> providers;
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            _mix = [];
            providers = _active.Values.Select(a => a.Provider).ToList();
            _active.Clear();
        }
        _syncTimer.Dispose();
        foreach (var p in providers) p.Dispose();
    }
}
