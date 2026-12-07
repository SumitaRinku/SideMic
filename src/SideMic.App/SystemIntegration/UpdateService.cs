using System.Reflection;
using Velopack;
using Velopack.Sources;

namespace SideMic.App.SystemIntegration;

public sealed class UpdateState
{
    /// <summary>notInstalled · idle · checking · upToDate · downloading · ready · error</summary>
    public string Status { get; set; } = "idle";
    public string CurrentVersion { get; set; } = string.Empty;
    public string? NewVersion { get; set; }
    public int Progress { get; set; }
    public string? Error { get; set; }
    /// <summary>While downloading: bytes received so far and the size of what is being downloaded (0 when unknown).</summary>
    public long DownloadedBytes { get; set; }
    public long TotalBytes { get; set; }
    public double BytesPerSecond { get; set; }
    /// <summary>The download is complete and the package is being verified or assembled.</summary>
    public bool Finishing { get; set; }
}

/// <summary>
/// Checks GitHub Releases for a newer installer build, downloads it in the background and applies it
/// on restart. Only active when the app runs from a Velopack install (not from bin/ or a portable copy).
/// </summary>
public sealed class UpdateService
{
    public const string RepositoryUrl = "https://github.com/SumitaRinku/SideMic";

    private readonly UpdateManager? _manager;
    private readonly Action<UpdateState> _onStateChanged;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private UpdateInfo? _pending;
    private UpdateState _state;

    public UpdateService(Action<UpdateState> onStateChanged)
    {
        _onStateChanged = onStateChanged;
        try
        {
            // Read the feed through the release download links, not GithubSource: that one calls api.github.com,
            // whose anonymous limit (60 requests an hour per IP) is easily used up behind a shared proxy or NAT.
            // Each release carries the whole feed (releases.win.json plus its full and delta packages).
            var manager = new UpdateManager(new SimpleWebSource(RepositoryUrl + "/releases/latest/download/"));
            if (manager.IsInstalled)
            {
                _manager = manager;
            }
        }
        catch
        {
            _manager = null;
        }

        _state = new UpdateState
        {
            Status = _manager is null ? "notInstalled" : "idle",
            CurrentVersion = CurrentVersionText
        };
    }

    public string CurrentVersionText =>
        _manager?.CurrentVersion?.ToString()
        ?? Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? "dev";

    public UpdateState State => _state;

    /// <summary>Checks and, when there is a newer version, downloads it. Safe to call repeatedly.</summary>
    public async Task CheckAndDownloadAsync()
    {
        if (_manager is null || _state.Status is "ready") return;
        if (!await _gate.WaitAsync(0)) return;
        try
        {
            Publish("checking");
            var info = await _manager.CheckForUpdatesAsync();
            if (info is null)
            {
                Publish("upToDate");
                return;
            }

            string newVersion = info.TargetFullRelease.Version.ToString();
            var deltas = info.DeltasToTarget ?? [];
            long deltasSize = deltas.Sum(d => d.Size);
            long fullSize = info.TargetFullRelease.Size;
            // Mirrors Velopack's choice between the delta and the full package (it caps deltas at 10).
            bool usesDeltas = info.BaseRelease?.FileName is not null && deltas.Length is > 0 and <= 10 && deltasSize <= fullSize;
            var meter = new DownloadMeter(deltasSize, fullSize, usesDeltas);
            var meterLock = new object();
            int lastProgress = 0;
            meter.Report(0, DateTime.UtcNow); // start of the speed window

            void PublishProgress()
            {
                lock (meterLock)
                {
                    var now = DateTime.UtcNow;
                    PublishDownload(newVersion, lastProgress, meter.DownloadedBytes, meter.TotalBytes, meter.BytesPerSecond(now), meter.Finishing);
                }
            }

            PublishProgress();
            // Progress only arrives every 2%, so refresh the speed on a clock too (it falls to 0 when stalled).
            using var ticker = new System.Threading.Timer(_ => PublishProgress(), null, 1000, 1000);
            await _manager.DownloadUpdatesAsync(info, p =>
            {
                lock (meterLock)
                {
                    lastProgress = p;
                    meter.Report(p, DateTime.UtcNow);
                }
                PublishProgress();
            });
            await ticker.DisposeAsync();
            _pending = info;
            Publish("ready", newVersion, 100);
        }
        catch (Exception ex)
        {
            Publish("error", _state.NewVersion, 0, Describe(ex));
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Hands the downloaded update to the Velopack updater, which waits for this process to exit,
    /// installs it and starts the new version. The caller then exits normally so settings get saved.
    /// </summary>
    public bool PrepareApplyAndRestart()
    {
        if (_manager is null || _pending is null) return false;
        _manager.WaitExitThenApplyUpdates(_pending.TargetFullRelease, silent: true, restart: true);
        return true;
    }

    private static string Describe(Exception ex) => ex switch
    {
        HttpRequestException { StatusCode: System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.TooManyRequests }
            => BackendText.L("GitHub 暂时限制了访问频率，请稍后再试。", "GitHub is rate-limiting requests. Try again later."),
        HttpRequestException { StatusCode: System.Net.HttpStatusCode.NotFound }
            => BackendText.L("暂未找到更新信息，请稍后再试。", "No update information found yet. Try again later."),
        HttpRequestException or TaskCanceledException
            => BackendText.L("无法连接 GitHub，请检查网络或代理后重试。", "Can't reach GitHub. Check your network or proxy and try again."),
        _ => ex.Message
    };

    private void PublishDownload(string newVersion, int progress, long downloaded, long total, double speed, bool finishing)
    {
        if (_state.Status is not ("downloading" or "checking")) return;
        _state = new UpdateState
        {
            Status = "downloading",
            CurrentVersion = CurrentVersionText,
            NewVersion = newVersion,
            Progress = progress,
            DownloadedBytes = downloaded,
            TotalBytes = total,
            BytesPerSecond = Math.Round(speed),
            Finishing = finishing
        };
        _onStateChanged(_state);
    }

    private void Publish(string status, string? newVersion = null, int progress = 0, string? error = null)
    {
        _state = new UpdateState
        {
            Status = status,
            CurrentVersion = CurrentVersionText,
            NewVersion = newVersion,
            Progress = progress,
            Error = error
        };
        _onStateChanged(_state);
    }
}
