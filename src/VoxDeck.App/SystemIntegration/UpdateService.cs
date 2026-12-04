using System.Reflection;
using Velopack;
using Velopack.Sources;

namespace VoxDeck.App.SystemIntegration;

public sealed class UpdateState
{
    /// <summary>notInstalled · idle · checking · upToDate · downloading · ready · error</summary>
    public string Status { get; set; } = "idle";
    public string CurrentVersion { get; set; } = string.Empty;
    public string? NewVersion { get; set; }
    public int Progress { get; set; }
    public string? Error { get; set; }
}

/// <summary>
/// Checks GitHub Releases for a newer installer build, downloads it in the background and applies it
/// on restart. Only active when the app runs from a Velopack install (not from bin/ or a portable copy).
/// </summary>
public sealed class UpdateService
{
    public const string RepositoryUrl = "https://github.com/SumitaRinku/VoxDeck";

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
            var manager = new UpdateManager(new GithubSource(RepositoryUrl, accessToken: null, prerelease: false));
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
            Publish("downloading", newVersion);
            await _manager.DownloadUpdatesAsync(info, p => Publish("downloading", newVersion, p));
            _pending = info;
            Publish("ready", newVersion, 100);
        }
        catch (Exception ex)
        {
            Publish("error", _state.NewVersion, 0, ex.Message);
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
