using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;
using System.Text.Json;
using System.Windows.Forms;
using SideMic.App.Audio;
using SideMic.App.Models;
using SideMic.App.SystemIntegration;

namespace SideMic.App.Bridge;

public interface IWindowHost
{
    void MinimizeWindow();
    void ToggleMaximizeWindow();
    void RequestCloseWindow();
    void MinimizeToTray();
    /// <summary>Shows the window on top and remembers which window had focus, for <see cref="ReturnFocus"/>.</summary>
    void ShowForTyping();
    void ReturnFocus();
    /// <summary>Tells the user about something that needs them while the window is hidden or minimized.</summary>
    void NotifyIfHidden(string title, string text);
    void ShowHotkeyOverlay(string text, string accent = "accent");
    void ExitApplication();
    void StartWindowDrag();
    void StartWindowResizeTop();
    void RunOnUiThread(Action action);
    void EmitBridgeEvent(string eventName, object? payload);
    void UpdateTrayStatus(string virtualMicName, bool micMuted, bool soundboardMuted, bool isEnglish = false);
    void OpenBrowser(string? url = null);
    void CloseBrowser();
    void SetBrowserViewport(BrowserViewport viewport);
    void NavigateBrowser(string input);
    void RunBrowserCommand(string command, bool? flag);
    BrowserState GetBrowserState();
    UpdateState GetUpdateState();
    void CheckForUpdates();
    void ApplyUpdateAndRestart();
    void UpdateWindowTheme(string theme);
}

public sealed class WebBridgeHandler
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly ConfigStore _configStore;
    private readonly AudioDeviceService _deviceService;
    private readonly AudioClipDecoder _decoder;
    private readonly AudioEngine _audioEngine;
    private readonly GlobalHotkeyService _hotkeyService;
    private readonly VirtualDriverInstaller _driverInstaller;
    private readonly FfmpegInstaller _ffmpegInstaller;
    private readonly LoopbackVerifier _loopbackVerifier;
    private readonly IWindowHost _windowHost;

    private AppSettings _settings;
    private LibraryData _library;
    private readonly object _stateLock = new();
    private CancellationTokenSource? _driverInstallCts;
    private CancellationTokenSource? _ffmpegInstallCts;
    private System.Threading.Timer? _saveSettingsDebounce;
    private volatile bool _settingsDirty;
    private System.Threading.Timer? _saveLibraryDebounce;
    private volatile bool _libraryDirty;

    private readonly PlaylistPlayer _playlist;
    private readonly System.Threading.Timer _playlistTicker;
    private readonly System.Threading.Timer _remoteDeviceTicker;
    private readonly RemoteDeviceGate _remoteGate = new();
    /// <summary>The phone a remote call came from, for answers that depend on it.</summary>
    private static readonly AsyncLocal<RemoteCaller?> RemoteCallerScope = new();
    private readonly RemoteControlServer _remote;
    private readonly TtsService _tts;
    private string _remoteAppliedKey = string.Empty;
    private readonly object _pttLock = new();
    private readonly HashSet<string> _pttHeldKeys = new(StringComparer.OrdinalIgnoreCase);
    private System.Threading.Timer? _pttReleaseTimer;
    private System.Threading.Timer? _pttWatchdogTimer;
    private readonly RandomPoolPicker _randomPool = new();

    /// <summary>What the phone remote may call. Everything else (files, devices, settings) stays desktop-only.</summary>
    private static readonly HashSet<string> RemoteMethods = new(StringComparer.Ordinal)
    {
        "remote.getState",
        "playback.play",
        "playback.stopClip",
        "playback.stopAll",
        "playback.pauseToggle",
        "playlist.start",
        "playlist.next",
        "playlist.previous",
        "playlist.stop",
        "categories.setActive",
        "mic.toggleMute",
        "sounds.toggleMute",
        "playlist.setOptions",
        "remote.setLevel",
        "remote.toggle",
        "tts.speak",
        "tts.applyRole"
    };

    public WebBridgeHandler(
        ConfigStore configStore,
        AudioDeviceService deviceService,
        AudioClipDecoder decoder,
        AudioEngine audioEngine,
        GlobalHotkeyService hotkeyService,
        VirtualDriverInstaller driverInstaller,
        LoopbackVerifier loopbackVerifier,
        IWindowHost windowHost)
    {
        _configStore = configStore;
        _deviceService = deviceService;
        _decoder = decoder;
        _audioEngine = audioEngine;
        _hotkeyService = hotkeyService;
        _driverInstaller = driverInstaller;
        _ffmpegInstaller = new FfmpegInstaller(_configStore.DataDirectory);
        _loopbackVerifier = loopbackVerifier;
        _windowHost = windowHost;

        _settings = _configStore.LoadSettings();
        _windowHost.UpdateWindowTheme(_settings.Theme);
        BackendText.SetLanguage(_settings.Language);
        _library = _configStore.LoadLibrary();
        _audioEngine.ClipColor = ResolveClipColor;

        AutoResolveInitialDevices();
        _audioEngine.ApplySettings(_settings);
        SyncTrayState();

        _deviceService.DevicesChanged += OnDevicesChanged;
        _audioEngine.MetersUpdated += m => _windowHost.EmitBridgeEvent("meters", m);
        _audioEngine.PlaybackStateUpdated += v => _windowHost.EmitBridgeEvent("playbackState", v);
        _audioEngine.StatusChanged += s => _windowHost.EmitBridgeEvent("audioStatus", s);
        _hotkeyService.HotkeyDown += OnHotkeyDown;
        _hotkeyService.HotkeyUp += OnHotkeyUp;
        _hotkeyService.HotkeyRecorded += combo => _windowHost.EmitBridgeEvent("hotkeyRecorded", new { hotkey = combo });
        SyncMouseHotkeyCapture();

        _playlist = new PlaylistPlayer(new EnginePlaylistAudio(this));
        _playlist.StateChanged += s => _windowHost.EmitBridgeEvent("playlistState", s);
        _playlistTicker = new System.Threading.Timer(_ =>
        {
            try { _playlist.Tick(); } catch { /* never let the ticker die */ }
        }, null, 250, 250);

        var neural = new NeuralTts(Path.Combine(_configStore.DataDirectory, "neural-tts"))
        {
            KeepAliveMinutes = _settings.TtsNeuralKeepAliveMin,
            DownloadMirror = _settings.TtsDownloadMirror
        };
        neural.Gsv.Url = _settings.TtsGsvUrl;
        neural.Gsv.Folder = _settings.TtsGsvFolder;
        neural.Gsv.StatusChanged += () => _ = EmitGsvStatusAsync();
        neural.StateChanged += () => _windowHost.EmitBridgeEvent("neuralTtsState", neural.GetStates());
        neural.CustomChanged += () => _windowHost.EmitBridgeEvent("customTtsState", GetCustomTtsState());
        _tts = new TtsService(Path.Combine(_configStore.DataDirectory, "tts-cache"), neural);

        _remote = new RemoteControlServer(HandleRemoteMessageAsync);
        _remoteDeviceTicker = new System.Threading.Timer(_ =>
        {
            try
            {
                if (_remote.Running && _remoteGate.Sweep(CurrentSettings))
                {
                    RememberRemoteLastSeen();
                    EmitRemoteDevices();
                }
            }
            catch
            {
                // never let the ticker die
            }
        }, null, 2000, 2000);
        EnsureRemoteToken();
        ApplyRemoteSettings();

        WarmClipCache();
    }

    /// <summary>Lets the playlist start and stop sounds through the engine, counting plays like a click would.</summary>
    private sealed class EnginePlaylistAudio(WebBridgeHandler owner) : IPlaylistAudio
    {
        public string Play(SoundClip clip)
        {
            var voiceId = owner._audioEngine.PlayClip(clip);
            if (!string.IsNullOrEmpty(voiceId)) owner.CountPlay(clip.Id);
            return voiceId;
        }

        public void Stop(string voiceId) => owner._audioEngine.StopClip(voiceId);
        public List<ActiveVoiceState> GetActiveVoices() => owner._audioEngine.GetActiveVoices();
        public AppSettings Settings => owner.CurrentSettings;
    }

    private void CountPlay(string clipId)
    {
        lock (_stateLock)
        {
            var orig = _library.Clips.FirstOrDefault(c => c.Id == clipId);
            if (orig is not null) orig.PlayCount++;
        }
        ScheduleLibrarySave();
    }

    /// <summary>Applies a change to settings the page does not own (copy-on-write, saved shortly after) and tells the page.</summary>
    private AppSettings MutateSettings(Action<AppSettings> change)
    {
        AppSettings next;
        lock (_stateLock)
        {
            next = _settings.Clone();
            change(next);
            _settings = next;
        }
        ScheduleSettingsSave();
        _windowHost.EmitBridgeEvent("settingsUpdated", next);
        return next;
    }

    /// <summary>
    /// Decodes short clips into the in-memory PCM cache in the background so the first
    /// hotkey press after launch plays from RAM instead of opening a decoder on demand.
    /// </summary>
    private void WarmClipCache()
    {
        List<string> paths;
        lock (_stateLock)
        {
            paths = _library.Clips
                .Where(c => c.DurationSec > 0 && c.DurationSec <= AudioClipDecoder.MaxCachedClipSeconds)
                .OrderByDescending(c => c.Favorite)
                .ThenByDescending(c => !string.IsNullOrEmpty(c.Hotkey))
                .ThenByDescending(c => c.PlayCount)
                .Select(c => c.FilePath)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        if (paths.Count == 0) return;
        _ = Task.Run(() => _decoder.WarmCache(paths));
    }

    internal static bool HasAnyMouseHotkey(AppSettings settings, LibraryData library)
    {
        if (GlobalHotkeyService.IsMouseHotkey(settings.StopAllHotkey) ||
            GlobalHotkeyService.IsMouseHotkey(settings.ToggleMicMuteHotkey) ||
            GlobalHotkeyService.IsMouseHotkey(settings.MicPushToTalkHotkey) ||
            GlobalHotkeyService.IsMouseHotkey(settings.ToggleSoundboardMuteHotkey) ||
            GlobalHotkeyService.IsMouseHotkey(settings.PlayRandomHotkey) ||
            GlobalHotkeyService.IsMouseHotkey(settings.NextCategoryHotkey) ||
            GlobalHotkeyService.IsMouseHotkey(settings.PreviousCategoryHotkey) ||
            GlobalHotkeyService.IsMouseHotkey(settings.TtsHotkey))
        {
            return true;
        }

        foreach (var scene in settings.Scenes)
        {
            if (GlobalHotkeyService.IsMouseHotkey(scene.Hotkey)) return true;
        }

        foreach (var clip in library.Clips)
        {
            if (GlobalHotkeyService.IsMouseHotkey(clip.Hotkey)) return true;
        }

        foreach (var category in library.Categories)
        {
            if (GlobalHotkeyService.IsMouseHotkey(category.Hotkey)) return true;
        }

        return false;
    }

    private void SyncMouseHotkeyCapture()
    {
        bool needMouse;
        lock (_stateLock)
        {
            needMouse = HasAnyMouseHotkey(_settings, _library);
        }
        _hotkeyService.SetMouseCaptureEnabled(needMouse);
    }

    public AppSettings CurrentSettings
    {
        get { lock (_stateLock) return _settings; }
    }

    public void FlushPendingSaves()
    {
        _saveLibraryDebounce?.Dispose();
        _saveLibraryDebounce = null;
        if (_libraryDirty)
        {
            _libraryDirty = false;
            lock (_stateLock)
            {
                _configStore.SaveLibrary(_library);
            }
        }

        _saveSettingsDebounce?.Dispose();
        _saveSettingsDebounce = null;
        if (_settingsDirty)
        {
            _settingsDirty = false;
            lock (_stateLock)
            {
                _configStore.SaveSettings(_settings);
            }
        }
    }

    /// <summary>
    /// Play counts change on every trigger; persisting the whole library synchronously there
    /// delayed sound start by a full JSON write. Coalesce those writes instead.
    /// </summary>
    private void ScheduleLibrarySave()
    {
        _libraryDirty = true;
        var timer = _saveLibraryDebounce;
        if (timer is not null)
        {
            timer.Change(1500, Timeout.Infinite);
            return;
        }
        _saveLibraryDebounce = new System.Threading.Timer(_ =>
        {
            if (!_libraryDirty) return;
            _libraryDirty = false;
            lock (_stateLock) _configStore.SaveLibrary(_library);
        }, null, 1500, Timeout.Infinite);
    }

    private void ScheduleSettingsSave()
    {
        _settingsDirty = true;
        _saveSettingsDebounce?.Dispose();
        _saveSettingsDebounce = new System.Threading.Timer(_ =>
        {
            if (!_settingsDirty) return;
            _settingsDirty = false;
            AppSettings snapshot;
            lock (_stateLock) snapshot = _settings;
            _configStore.SaveSettings(snapshot);
        }, null, 250, Timeout.Infinite);
    }

    /// <summary>The scene id to keep as "active": it must still exist and still match the current settings.</summary>
    internal static string ResolveActiveSceneId(AppSettings settings)
    {
        if (string.IsNullOrEmpty(settings.ActiveSceneId)) return string.Empty;
        var scene = settings.Scenes.FirstOrDefault(x => x.Id == settings.ActiveSceneId);
        return scene is not null && SceneProfiles.Matches(scene, settings) ? scene.Id : string.Empty;
    }

    /// <summary>Switches every setting a scene stores in one step. Returns the scene id.</summary>
    private string ApplyScene(string id)
    {
        AppSettings next = MutateSettings(st =>
        {
            var scene = st.Scenes.FirstOrDefault(x => x.Id == id)
                ?? throw new KeyNotFoundException(BackendText.L("找不到这个场景。", "Scene not found."));
            SceneProfiles.Apply(scene, st);
            st.ActiveSceneId = scene.Id;
        });
        _audioEngine.ApplySettings(next);
        return id;
    }

    /// <summary>For hotkeys: a scene that was deleted meanwhile is ignored instead of raising an error.</summary>
    private bool TryApplyScene(string id)
    {
        try
        {
            ApplyScene(id);
            return true;
        }
        catch (KeyNotFoundException)
        {
            return false;
        }
    }

    public void ToggleMicMute()
    {
        AppSettings updated;
        lock (_stateLock)
        {
            _settings.MicMuted = !_settings.MicMuted;
            _configStore.SaveSettings(_settings);
            updated = _settings;
        }
        _audioEngine.ApplySettings(updated);
        SyncTrayState();
        _windowHost.EmitBridgeEvent("settingsUpdated", updated);
    }

    public void ToggleSoundboardMute()
    {
        AppSettings updated;
        lock (_stateLock)
        {
            _settings.SoundboardMuted = !_settings.SoundboardMuted;
            _configStore.SaveSettings(_settings);
            updated = _settings;
        }
        _audioEngine.ApplySettings(updated);
        SyncTrayState();
        _windowHost.EmitBridgeEvent("settingsUpdated", updated);
    }

    public void StopAllSounds()
    {
        _playlist.Stop(stopAudio: false);
        _audioEngine.StopAll();
    }

    public void Shutdown()
    {
        _playlistTicker.Dispose();
        _remoteDeviceTicker.Dispose();
        lock (_pttLock)
        {
            _pttReleaseTimer?.Dispose();
            _pttReleaseTimer = null;
            _pttWatchdogTimer?.Dispose();
            _pttWatchdogTimer = null;
            _pttHeldKeys.Clear();
        }
        RememberRemoteLastSeen();
        _playlist.Stop(stopAudio: false);
        _ffmpegInstallCts?.Cancel();
        _ffmpegInstallCts?.Dispose();
        _driverInstallCts?.Cancel();
        _driverInstallCts?.Dispose();
        _remote.Dispose();
        _tts.Neural.Dispose();
    }

    /// <summary>
    /// Remembers the last page the built-in browser showed so it reopens there. Copy-on-write so the
    /// audio engine never sees its settings object change; the page gets the URL via browserState.
    /// </summary>
    public void RememberBrowserUrl(string url)
    {
        lock (_stateLock)
        {
            if (string.IsNullOrWhiteSpace(url) || url == _settings.BrowserLastUrl) return;
            var next = _settings.Clone();
            next.BrowserLastUrl = url;
            _settings = next;
        }
        ScheduleSettingsSave();
    }

    internal static List<string> ExpandDroppedPaths(IEnumerable<string> paths)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in paths)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            if (Directory.Exists(raw))
            {
                try
                {
                    foreach (var file in Directory.EnumerateFiles(raw, "*", SearchOption.AllDirectories))
                    {
                        if (seen.Add(file)) result.Add(file);
                    }
                }
                catch
                {
                    // Skip unreadable directory subtrees
                }
            }
            else if (File.Exists(raw) && seen.Add(raw))
            {
                result.Add(raw);
            }
        }
        return result;
    }

    public void ImportFilesOnUiThread(IEnumerable<string> paths, string categoryId = "default")
    {
        var expanded = ExpandDroppedPaths(paths);
        var packs = expanded.Where(p => string.Equals(Path.GetExtension(p), SoundPack.Extension, StringComparison.OrdinalIgnoreCase)).ToList();
        var audio = expanded.Except(packs).ToList();
        _ = Task.Run(async () =>
        {
            foreach (var pack in packs)
            {
                try
                {
                    var result = ImportPack(pack);
                    _windowHost.EmitBridgeEvent("packImported", result);
                }
                catch (Exception ex)
                {
                    _windowHost.EmitBridgeEvent("packImported", new { imported = false, error = ex.Message });
                }
            }

            string targetCatId = categoryId;
            lock (_stateLock)
            {
                if (!_library.Categories.Any(c => c.Id == targetCatId))
                {
                    targetCatId = "default";
                }
            }

            var batch = audio.Count > 0
                ? await ImportPathsDetailedAsync(audio, targetCatId)
                : new BatchImportResult([], 0, 0, null);

            if (batch.Imported.Count > 0 || packs.Count > 0)
            {
                _windowHost.EmitBridgeEvent("libraryUpdated", GetLibrarySnapshot());
            }
            if (audio.Count > 0)
            {
                _windowHost.EmitBridgeEvent("filesDroppedResult", new
                {
                    importedCount = batch.Imported.Count,
                    failedCount = batch.FailedCount,
                    skippedCount = batch.SkippedCount,
                    firstError = batch.FirstError
                });
            }
        });
    }

    private object ImportPack(string path)
    {
        List<string> names;
        lock (_stateLock) names = _library.Categories.Select(c => c.Name).ToList();
        var result = SoundPack.Import(path, Path.Combine(_configStore.ClipsDirectory, "packs"), names);
        lock (_stateLock)
        {
            result.Category.Order = _library.Categories.Count;
            _library.Categories.Add(result.Category);
            _library.Clips.AddRange(result.Clips);
            _configStore.SaveLibrary(_library);
        }
        return new { imported = true, category = result.Category, count = result.Clips.Count, skipped = result.Skipped };
    }

    // ---- Pages (category hotkeys) ----

    private void SetActiveCategory(string categoryId, string source)
    {
        Category? cat;
        lock (_stateLock) cat = _library.Categories.FirstOrDefault(c => c.Id == categoryId);
        if (cat is null) return;
        if (CurrentSettings.HotkeyCategoryId != categoryId)
        {
            MutateSettings(s => s.HotkeyCategoryId = categoryId);
        }
        _windowHost.EmitBridgeEvent("activeCategoryChanged", new { categoryId, name = cat.Name, source });
        if (source == "hotkey")
        {
            NotifyHotkeyFeedback($"分类：{cat.Name}", $"Category: {cat.Name}", MonitorCue.PageSwitch, "accent");
        }
    }

    private void StepCategory(int step)
    {
        List<Category> ordered;
        lock (_stateLock) ordered = _library.Categories.OrderBy(c => c.Order).ToList();
        if (ordered.Count == 0) return;
        int at = Math.Max(0, ordered.FindIndex(c => c.Id == CurrentSettings.HotkeyCategoryId));
        int next = ((at + step) % ordered.Count + ordered.Count) % ordered.Count;
        SetActiveCategory(ordered[next].Id, "hotkey");
    }

    // ---- Phone remote ----

    private void EnsureRemoteToken()
    {
        if (string.IsNullOrEmpty(CurrentSettings.RemoteToken))
        {
            lock (_stateLock)
            {
                var next = _settings.Clone();
                next.RemoteToken = RemoteControlServer.NewToken();
                _settings = next;
            }
            ScheduleSettingsSave();
        }
    }

    private void ApplyRemoteSettings()
    {
        var s = CurrentSettings;
        string key = $"{s.RemotePort}|{s.RemoteToken}";
        if (s.RemoteEnabled)
        {
            if (!_remote.Running || key != _remoteAppliedKey) _remote.Start(s.RemotePort, s.RemoteToken);
            _remoteAppliedKey = key;
        }
        else
        {
            _remote.Stop();
            _remoteGate.ClearPending();
            _remoteAppliedKey = string.Empty;
        }
        _windowHost.EmitBridgeEvent("remoteInfo", GetRemoteInfo());
        EmitRemoteDevices();
    }

    private RemoteDevicesState GetRemoteDevices() => _remoteGate.GetState(CurrentSettings, _remote.Running);

    private void EmitRemoteDevices() => _windowHost.EmitBridgeEvent("remoteDevices", GetRemoteDevices());

    /// <summary>Keeps when and where each phone was last seen, so the list still says so after a restart.</summary>
    private void RememberRemoteLastSeen()
    {
        var s = CurrentSettings;
        bool stale = s.RemoteDevices.Any(d => _remoteGate.LastSeen(d.Id) is { } seen && seen.At - (d.LastSeenUtc ?? DateTime.MinValue) > TimeSpan.FromMinutes(1));
        if (!stale) return;
        MutateSettings(st => st.RemoteDevices = [.. st.RemoteDevices.Select(d =>
        {
            if (_remoteGate.LastSeen(d.Id) is not { } seen) return d;
            return new RemoteDevice { Id = d.Id, Name = d.Name, Blocked = d.Blocked, AddedUtc = d.AddedUtc, LastSeenUtc = seen.At, LastIp = seen.Ip };
        })]);
    }

    /// <summary>Adds or updates one device in the list (the array is replaced, never edited in place).</summary>
    private void SetRemoteDevice(string id, Func<RemoteDevice?, RemoteDevice?> change)
    {
        MutateSettings(st =>
        {
            var list = st.RemoteDevices.ToList();
            int i = list.FindIndex(d => d.Id == id);
            var next = change(i >= 0 ? list[i] : null);
            if (i >= 0)
            {
                if (next is null) list.RemoveAt(i);
                else list[i] = next;
            }
            else if (next is not null)
            {
                list.Add(next);
            }
            st.RemoteDevices = [.. list];
        });
        EmitRemoteDevices();
    }

    private RemoteInfo GetRemoteInfo()
    {
        var s = CurrentSettings;
        return new RemoteInfo
        {
            Enabled = s.RemoteEnabled,
            Running = _remote.Running,
            Port = s.RemotePort,
            Error = s.RemoteEnabled ? _remote.Error : null,
            Urls = _remote.Running
                ? RemoteControlServer.GetLanAddresses().Select(a => $"http://{a}:{s.RemotePort}/?k={s.RemoteToken}").ToList()
                : []
        };
    }

    private async Task<string> HandleRemoteMessageAsync(string rawJson, RemoteCaller caller)
    {
        string? method = null;
        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            if (doc.RootElement.TryGetProperty("method", out var m)) method = m.GetString();
        }
        catch
        {
            // Falls through to the refusal below.
        }
        if (method is null || !RemoteMethods.Contains(method))
        {
            return JsonSerializer.Serialize(new RpcResponse { Ok = false, Error = "Not allowed" }, JsonOptions);
        }

        var access = _remoteGate.Check(caller, CurrentSettings, out bool devicesChanged);
        if (devicesChanged)
        {
            EmitRemoteDevices();
            if (access == RemoteAccess.Pending)
            {
                bool en = CurrentSettings.Language.StartsWith("en", StringComparison.OrdinalIgnoreCase);
                _windowHost.RunOnUiThread(() => _windowHost.NotifyIfHidden(
                    en ? "A new device wants control" : "新设备请求遥控",
                    en ? $"{caller.Name} ({caller.Ip}) wants to connect. Open SideMic to allow or deny." : $"{caller.Name}（{caller.Ip}）请求连接，打开 SideMic 处理。"));
            }
        }
        if (access != RemoteAccess.Allowed)
        {
            string code = access switch
            {
                RemoteAccess.Pending => "pending",
                RemoteAccess.Blocked => "blocked",
                RemoteAccess.Paused => "paused",
                _ => "unknown"
            };
            return JsonSerializer.Serialize(new RpcResponse { Ok = false, Error = code, Code = code }, JsonOptions);
        }

        RemoteCallerScope.Value = caller;
        return await HandleMessageAsync(rawJson);
    }

    /// <summary>
    /// What the phone shows. The library (names, categories) only goes out when it changed since the
    /// version the phone already has, so polling every second stays small.
    /// </summary>
    private object GetRemoteState(string? knownVersion)
    {
        AppSettings s = CurrentSettings;
        List<Category> cats;
        List<SoundClip> clips;
        lock (_stateLock)
        {
            cats = [.. _library.Categories];
            clips = _library.Clips.OrderBy(c => c.SortOrder).ToList();
        }
        var hash = new HashCode();
        foreach (var c in cats) { hash.Add(c.Id); hash.Add(c.Name); hash.Add(c.Icon); hash.Add(c.Color); hash.Add(c.Order); }
        foreach (var c in clips)
        {
            hash.Add(c.Id);
            hash.Add(c.Name);
            hash.Add(c.CategoryId);
            hash.Add(c.Color);
            hash.Add(c.Favorite);
            hash.Add(c.SortOrder);
            hash.Add(c.DurationSec);
            hash.Add(c.Hotkey);
        }
        string version = hash.ToHashCode().ToString("x8");
        bool sendLibrary = version != knownVersion;

        return new
        {
            version,
            categories = sendLibrary ? cats.OrderBy(c => c.Order).Select(c => new { c.Id, c.Name, c.Icon, c.Color }) : null,
            clips = sendLibrary
                ? clips.Select(c => new { c.Id, c.Name, c.CategoryId, Color = ClipColors.Resolve(c, cats), c.Favorite, c.DurationSec, c.Hotkey })
                : null,
            activeVoices = _audioEngine.GetActiveVoices().Where(v => !v.IsLocalPreviewOnly && !v.IsFadingOut),
            playlist = _playlist.GetState(),
            activeCategoryId = s.HotkeyCategoryId,
            micMuted = s.MicMuted,
            soundboardMuted = s.SoundboardMuted,
            language = s.Language,
            theme = s.Theme,
            sendVolume = s.VirtualOutputVolume,
            micGainDb = s.MicGainDb,
            micPassthrough = s.MicPassthroughEnabled,
            browserVolume = s.BrowserVolume,
            browserMixEnabled = s.BrowserMixEnabled,
            browserOpen = _windowHost.GetBrowserState().IsOpen,
            duckingEnabled = s.DuckingEnabled,
            playlistShuffle = s.PlaylistShuffle,
            playlistRepeat = s.PlaylistRepeat,
            ttsRecent = s.TtsRecent,
            ttsRoles = s.TtsRoles.Select(r => new { r.Id, r.Name }),
            ttsActiveRoleId = s.TtsActiveRoleId,
            pcName = Environment.MachineName,
            deviceName = RemoteCallerScope.Value is { } caller
                ? s.RemoteDevices.FirstOrDefault(d => d.Id == caller.DeviceId)?.Name ?? caller.Name
                : string.Empty
        };
    }

    public async Task<string> HandleMessageAsync(string rawJson)
    {
        RpcRequest? req;
        try
        {
            req = JsonSerializer.Deserialize<RpcRequest>(rawJson, JsonOptions);
        }
        catch (Exception ex)
        {
            return JsonSerializer.Serialize(new RpcResponse { Ok = false, Error = ex.Message }, JsonOptions);
        }

        if (req is null || string.IsNullOrWhiteSpace(req.Method))
        {
            return JsonSerializer.Serialize(new RpcResponse { Id = req?.Id ?? "", Ok = false, Error = "Invalid RPC request" }, JsonOptions);
        }

        try
        {
            object? result = await DispatchAsync(req.Method, req.Params);
            return JsonSerializer.Serialize(new RpcResponse { Id = req.Id, Ok = true, Result = result }, JsonOptions);
        }
        catch (Exception ex)
        {
            return JsonSerializer.Serialize(new RpcResponse { Id = req.Id, Ok = false, Error = ex.Message }, JsonOptions);
        }
    }

    private async Task<object?> DispatchAsync(string method, JsonElement? p)
    {
        switch (method)
        {
            case "app.getInitialState":
            {
                var inv = _deviceService.GetInventory();
                lock (_stateLock)
                {
                    var missingIds = _library.Clips.Where(c => !File.Exists(c.FilePath)).Select(c => c.Id).ToList();
                    return new InitialAppState
                    {
                        Settings = _settings,
                        Categories = [.. _library.Categories],
                        Clips = [.. _library.Clips],
                        Devices = inv,
                        AudioStatus = _audioEngine.GetStatus(),
                        ActiveVoices = _audioEngine.GetActiveVoices(),
                        FfmpegAvailable = AudioClipDecoder.FindFfmpegPath(_configStore.DataDirectory) is not null,
                        DataDirectory = _configStore.DataDirectory,
                        LibraryDirectory = _configStore.LibraryDirectory,
                        LibraryLocationError = _configStore.LibraryLocationError,
                        MissingClipCount = missingIds.Count,
                        MissingClipIds = missingIds,
                        AppVersion = _windowHost.GetUpdateState().CurrentVersion,
                        IsElevated = IsRunningAsAdministrator(),
                        Browser = _windowHost.GetBrowserState(),
                        Update = _windowHost.GetUpdateState(),
                        Playlist = _playlist.GetState(),
                        Remote = GetRemoteInfo()
                    };
                }
            }

            case "browser.open":
            {
                var url = GetOptionalString(p, "url");
                _windowHost.RunOnUiThread(() => _windowHost.OpenBrowser(url));
                return true;
            }

            case "browser.close":
                _windowHost.RunOnUiThread(_windowHost.CloseBrowser);
                return true;

            case "browser.viewport":
            {
                var viewport = DeserializeRequired<BrowserViewport>(p, "viewport");
                _windowHost.RunOnUiThread(() => _windowHost.SetBrowserViewport(viewport));
                return true;
            }

            case "browser.navigate":
            {
                var input = GetRequiredString(p, "input");
                _windowHost.RunOnUiThread(() => _windowHost.NavigateBrowser(input));
                return true;
            }

            case "browser.command":
            {
                var command = GetRequiredString(p, "command");
                bool? flag = p?.TryGetProperty("flag", out var f) == true && f.ValueKind is JsonValueKind.True or JsonValueKind.False
                    ? f.GetBoolean()
                    : null;
                _windowHost.RunOnUiThread(() => _windowHost.RunBrowserCommand(command, flag));
                return true;
            }

            case "update.getState":
                return _windowHost.GetUpdateState();

            case "playlist.start":
            {
                string? categoryId = GetOptionalString(p, "categoryId");
                string? startClipId = GetOptionalString(p, "startClipId");
                var ids = p?.TryGetProperty("clipIds", out var idsEl) == true && idsEl.ValueKind == JsonValueKind.Array
                    ? idsEl.EnumerateArray().Select(x => x.GetString() ?? "").ToList()
                    : null;
                List<SoundClip> queue;
                lock (_stateLock)
                {
                    if (ids is not null)
                    {
                        var byId = _library.Clips.ToDictionary(c => c.Id);
                        queue = ids.Where(byId.ContainsKey).Select(id => byId[id]).ToList();
                    }
                    else
                    {
                        queue = _library.Clips
                            .Where(c => categoryId is null or "all" || c.CategoryId == categoryId)
                            .ToList();
                    }
                }
                var s = CurrentSettings;
                _playlist.Start(categoryId, queue, s.PlaylistShuffle, s.PlaylistRepeat, startClipId);
                return _playlist.GetState();
            }

            case "playlist.next":
                _playlist.Next();
                return _playlist.GetState();

            case "playlist.previous":
                _playlist.Previous();
                return _playlist.GetState();

            case "playlist.stop":
                _playlist.Stop();
                return _playlist.GetState();

            case "playlist.getState":
                return _playlist.GetState();

            case "playlist.setOptions":
            {
                bool shuffle = p?.TryGetProperty("shuffle", out var sh) == true ? sh.GetBoolean() : CurrentSettings.PlaylistShuffle;
                bool repeat = p?.TryGetProperty("repeat", out var rp) == true ? rp.GetBoolean() : CurrentSettings.PlaylistRepeat;
                MutateSettings(s =>
                {
                    s.PlaylistShuffle = shuffle;
                    s.PlaylistRepeat = repeat;
                });
                _playlist.SetOptions(shuffle, repeat);
                return _playlist.GetState();
            }

            case "categories.setActive":
            {
                var categoryId = GetRequiredString(p, "categoryId");
                SetActiveCategory(categoryId, GetOptionalString(p, "source") ?? "remote");
                return true;
            }

            case "tts.getVoices":
            {
                bool refresh = p?.TryGetProperty("refresh", out var rf) == true && rf.GetBoolean();
                var voices = await _tts.GetVoicesAsync(refresh);
                string current = CurrentSettings.TtsVoiceId;
                return new
                {
                    voices,
                    effectiveVoiceId = voices.Any(v => v.Id == current)
                        ? current
                        : voices.Count > 0 ? TtsService.PickDefault(voices).Id : ""
                };
            }

            case "tts.speak":
            {
                // preview: only you hear it (choosing a voice). voiceId/rate/pitch override the saved ones for that.
                string text = GetRequiredString(p, "text");
                bool preview = p?.TryGetProperty("preview", out var pv) == true && pv.GetBoolean();
                var s = CurrentSettings;
                string? voiceId = GetOptionalString(p, "voiceId") ?? s.TtsVoiceId;
                int rate = p?.TryGetProperty("rate", out var r) == true ? r.GetInt32() : s.TtsRate;
                int pitch = p?.TryGetProperty("pitch", out var pt) == true ? pt.GetInt32() : s.TtsPitch;
                string voiceIdPlayed = await SpeakAsync(text, voiceId, rate, pitch, s.TtsVolume, preview);
                if (!preview) RememberTtsPhrase(text);
                if (p?.TryGetProperty("returnFocus", out var rfc) == true && rfc.GetBoolean())
                {
                    _windowHost.RunOnUiThread(_windowHost.ReturnFocus);
                }
                return new { voiceId = voiceIdPlayed };
            }

            case "tts.forget":
            {
                string text = GetRequiredString(p, "text");
                MutateSettings(st => st.TtsRecent = [.. st.TtsRecent.Where(t => t != text)]);
                return true;
            }

            case "tts.saveAsClip":
            {
                string text = GetRequiredString(p, "text").Trim();
                string categoryId = GetOptionalString(p, "categoryId") ?? "default";
                var s = CurrentSettings;
                var audio = await _tts.SynthesizeAsync(text, s.TtsVoiceId, s.TtsRate, s.TtsPitch, s.TtsVolume);
                string wav = audio.Path;
                string dir = Path.Combine(_configStore.ClipsDirectory, "tts");
                Directory.CreateDirectory(dir);
                string target = Path.Combine(dir, $"{SafeClipFileName(text)}-{Guid.NewGuid().ToString("N")[..6]}.wav");
                File.Copy(wav, target);
                var imported = await ImportPathsAsync([target], categoryId);
                if (imported.Count == 0) throw new InvalidOperationException(BackendText.L("保存失败。", "Couldn't save sound."));
                if (!string.Equals(imported[0].FilePath, target, StringComparison.OrdinalIgnoreCase))
                {
                    try { File.Delete(target); } catch { }
                }
                lock (_stateLock)
                {
                    imported[0].Name = text.Length > 40 ? text[..40] + "…" : text;
                    imported[0].PitchSemitones = audio.PitchSemitones;
                    imported[0].GainDb += audio.GainDb;
                    _configStore.SaveLibrary(_library);
                }
                _windowHost.EmitBridgeEvent("libraryUpdated", GetLibrarySnapshot());
                return imported[0];
            }

            case "tts.neuralState":
                return _tts.Neural.GetStates();

            case "tts.neuralInstall":
                _tts.Neural.StartInstall(GetRequiredString(p, "id"));
                return _tts.Neural.GetStates();

            case "tts.neuralImportArchiveDialog":
            {
                string id = GetRequiredString(p, "id");
                var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
                _windowHost.RunOnUiThread(() =>
                {
                    using var dlg = new OpenFileDialog
                    {
                        Title = BackendText.L("选择语音包或运行库压缩包", "Select a voice pack or runtime archive"),
                        Filter = BackendText.L(
                            "bzip2 压缩包 (*.tar.bz2)|*.tar.bz2|所有文件 (*.*)|*.*",
                            "bzip2 Archives (*.tar.bz2)|*.tar.bz2|All files (*.*)|*.*")
                    };
                    tcs.SetResult(dlg.ShowDialog() == DialogResult.OK ? dlg.FileName : null);
                });
                var path = await tcs.Task;
                if (!string.IsNullOrWhiteSpace(path))
                {
                    _tts.Neural.StartInstallFromArchive(id, path);
                }
                return _tts.Neural.GetStates();
            }

            case "tts.neuralCancel":
                _tts.Neural.CancelInstall(GetRequiredString(p, "id"));
                return true;

            case "tts.neuralRemove":
            {
                string id = GetRequiredString(p, "id");
                await Task.Run(() => _tts.Neural.Remove(id));
                // Anything pointing at a removed voice falls back to the default voice.
                MutateSettings(st =>
                {
                    string prefix = $"neural:{id}:";
                    if (st.TtsVoiceId.StartsWith(prefix, StringComparison.Ordinal)) st.TtsVoiceId = string.Empty;
                });
                return _tts.Neural.GetStates();
            }

            case "tts.customList":
                return GetCustomTtsState();

            case "tts.customImportDialog":
            {
                var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
                _windowHost.RunOnUiThread(() =>
                {
                    using var dlg = new OpenFileDialog
                    {
                        Title = BackendText.L("导入语音模型", "Import Voice Model"),
                        Filter = BackendText.L(
                            "语音模型 (*.zip;*.tar.bz2;*.tar.gz;*.tgz;*.tar;*.onnx)|*.zip;*.bz2;*.gz;*.tgz;*.tar;*.onnx|所有文件 (*.*)|*.*",
                            "Voice Models (*.zip;*.tar.bz2;*.tar.gz;*.tgz;*.tar;*.onnx)|*.zip;*.bz2;*.gz;*.tgz;*.tar;*.onnx|All files (*.*)|*.*")
                    };
                    tcs.SetResult(dlg.ShowDialog() == DialogResult.OK ? dlg.FileName : null);
                });
                var path = await tcs.Task;
                if (string.IsNullOrWhiteSpace(path)) return GetCustomTtsState();
                _tts.Neural.StartImport(path);
                return GetCustomTtsState();
            }

            case "tts.customRemove":
            {
                string id = GetRequiredString(p, "id");
                await Task.Run(() => _tts.Neural.RemoveCustom(id));
                MutateSettings(st =>
                {
                    string prefix = $"neural:{NeuralTts.CustomPrefix}{id}:";
                    if (st.TtsVoiceId.StartsWith(prefix, StringComparison.Ordinal)) st.TtsVoiceId = string.Empty;
                });
                return GetCustomTtsState();
            }

            case "tts.gsvPickFile":
            {
                string kind = GetRequiredString(p, "kind");
                var (title, filter) = kind switch
                {
                    "gpt" => (BackendText.L("选择 GPT 模型", "Select GPT Model"), BackendText.L("GPT 模型 (*.ckpt)|*.ckpt", "GPT Model (*.ckpt)|*.ckpt")),
                    "sovits" => (BackendText.L("选择 SoVITS 模型", "Select SoVITS Model"), BackendText.L("SoVITS 模型 (*.pth)|*.pth", "SoVITS Model (*.pth)|*.pth")),
                    "audio" => (BackendText.L("选择 3～10 秒的参考音频", "Select a 3–10 s reference clip"), BackendText.L("音频 (*.wav;*.mp3;*.flac;*.ogg;*.m4a)|*.wav;*.mp3;*.flac;*.ogg;*.m4a", "Audio (*.wav;*.mp3;*.flac;*.ogg;*.m4a)|*.wav;*.mp3;*.flac;*.ogg;*.m4a")),
                    _ => throw new ArgumentException(BackendText.L("未知的文件类型。", "Unknown file type."))
                };
                var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
                _windowHost.RunOnUiThread(() =>
                {
                    using var dlg = new OpenFileDialog
                    {
                        Title = title,
                        Filter = filter + BackendText.L("|所有文件 (*.*)|*.*", "|All files (*.*)|*.*")
                    };
                    // Start next to the model already picked; packs keep their clips in a reference folder.
                    string? near = GetOptionalString(p, "near");
                    string? dir = near is null ? null : Path.GetDirectoryName(near);
                    if (dir is not null && Directory.Exists(dir))
                    {
                        string refs = Directory.GetDirectories(dir).FirstOrDefault(d => Path.GetFileName(d).Contains("ref", StringComparison.OrdinalIgnoreCase)) ?? dir;
                        dlg.InitialDirectory = kind == "audio" ? refs : dir;
                    }
                    tcs.SetResult(dlg.ShowDialog() == DialogResult.OK ? dlg.FileName : null);
                });
                var path = await tcs.Task;
                return new { path, guess = path is null ? null : NeuralTts.GuessGsvFiles(path) };
            }

            case "tts.gsvImport":
            {
                var request = p?.Deserialize<GsvImportRequest>(JsonOptions) ?? throw new ArgumentException(BackendText.L("缺少导入信息。", "Missing import request details."));
                _tts.Neural.StartGsvImport(request);
                return GetCustomTtsState();
            }

            case "tts.gsvStatus":
                return await _tts.Neural.Gsv.GetStatusAsync();

            case "tts.gsvStart":
                try
                {
                    await _tts.Neural.Gsv.StartAsync();
                }
                catch (InvalidOperationException)
                {
                    // The status says what went wrong.
                }
                return await _tts.Neural.Gsv.GetStatusAsync();

            case "tts.gsvStop":
                _tts.Neural.Gsv.Stop();
                return await _tts.Neural.Gsv.GetStatusAsync();

            case "tts.gsvPickFolder":
            {
                var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
                _windowHost.RunOnUiThread(() =>
                {
                    using var dlg = new FolderBrowserDialog
                    {
                        Description = BackendText.L("选择包含 api_v2.py 的 GPT-SoVITS 文件夹", "Select the GPT-SoVITS folder that contains api_v2.py"),
                        UseDescriptionForTitle = true
                    };
                    tcs.SetResult(dlg.ShowDialog() == DialogResult.OK ? dlg.SelectedPath : null);
                });
                var folder = await tcs.Task;
                if (folder is null) return new { folder = (string?)null, error = (string?)null };
                string? error = File.Exists(Path.Combine(folder, "api_v2.py"))
                    ? File.Exists(Path.Combine(folder, "runtime", "python.exe"))
                        ? null
                        : BackendText.L(
                            @"未找到 runtime\python.exe。自动启动仅支持整合包，自建环境请手动运行 api_v2.py。",
                            @"runtime\python.exe not found. Auto-start only supports all-in-one packages; run api_v2.py manually for custom setups.")
                    : BackendText.L(
                        "未找到 api_v2.py，请选择 GPT-SoVITS 根目录。",
                        "api_v2.py not found; pick the GPT-SoVITS root folder.");
                if (error is null)
                {
                    MutateSettings(st => st.TtsGsvFolder = folder);
                    _tts.Neural.Gsv.Folder = folder;
                }
                return new { folder, error };
            }

            case "tts.gsvOpenLog":
                if (File.Exists(_tts.Neural.Gsv.LogPath))
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_tts.Neural.Gsv.LogPath) { UseShellExecute = true });
                return true;

            case "tts.customRename":
                _tts.Neural.RenameCustom(GetRequiredString(p, "id"), GetRequiredString(p, "name"));
                return GetCustomTtsState();

            case "tts.applyRole":
            {
                string roleId = GetRequiredString(p, "roleId");
                var next = MutateSettings(st =>
                {
                    var role = st.TtsRoles.FirstOrDefault(r => r.Id == roleId) ?? throw new KeyNotFoundException(BackendText.L("找不到这个角色。", "Character not found."));
                    st.TtsVoiceId = role.VoiceId;
                    st.TtsRate = Math.Clamp(role.Rate, -10, 10);
                    st.TtsPitch = Math.Clamp(role.Pitch, -10, 10);
                    st.TtsVolume = Math.Clamp(role.Volume, 0, 100);
                    st.TtsActiveRoleId = role.Id;
                });
                return next.TtsActiveRoleId;
            }

            case "scenes.save":
            {
                string? id = GetOptionalString(p, "id");
                string? name = SceneProfiles.CleanName(GetOptionalString(p, "name"));
                string savedId = string.Empty;
                MutateSettings(st =>
                {
                    var values = SceneProfiles.Capture(st);
                    var existing = string.IsNullOrEmpty(id) ? null : st.Scenes.FirstOrDefault(x => x.Id == id);
                    if (existing is not null)
                    {
                        // Overwrites the stored values only; name and hotkey stay.
                        savedId = existing.Id;
                        st.Scenes = [.. st.Scenes.Select(x => x.Id == existing.Id
                            ? new SceneProfile { Id = x.Id, Name = x.Name, Hotkey = x.Hotkey, Values = values }
                            : x)];
                    }
                    else
                    {
                        if (name is null) throw new ArgumentException(BackendText.L("请输入场景名称。", "Enter a scene name."));
                        if (st.Scenes.Length >= SceneProfiles.MaxScenes)
                            throw new InvalidOperationException(BackendText.L($"最多保存 {SceneProfiles.MaxScenes} 个场景。", $"At most {SceneProfiles.MaxScenes} scenes can be saved."));
                        var scene = new SceneProfile { Name = name, Values = values };
                        savedId = scene.Id;
                        st.Scenes = [.. st.Scenes, scene];
                    }
                    st.ActiveSceneId = savedId;
                });
                return savedId;
            }

            case "scenes.apply":
                return ApplyScene(GetRequiredString(p, "id"));

            case "scenes.update":
            {
                string id = GetRequiredString(p, "id");
                bool hasName = p?.TryGetProperty("name", out _) == true;
                bool hasHotkey = p?.TryGetProperty("hotkey", out _) == true;
                string? name = SceneProfiles.CleanName(GetOptionalString(p, "name"));
                string hotkey = (GetOptionalString(p, "hotkey") ?? string.Empty).Trim();
                if (hasName && name is null) throw new ArgumentException(BackendText.L("请输入场景名称。", "Enter a scene name."));
                MutateSettings(st =>
                {
                    if (!st.Scenes.Any(x => x.Id == id)) throw new KeyNotFoundException(BackendText.L("找不到这个场景。", "Scene not found."));
                    st.Scenes = [.. st.Scenes.Select(x => x.Id != id ? x : new SceneProfile
                    {
                        Id = x.Id,
                        Name = hasName ? name! : x.Name,
                        Hotkey = hasHotkey ? hotkey : x.Hotkey,
                        Values = x.Values
                    })];
                });
                SyncMouseHotkeyCapture();
                return true;
            }

            case "scenes.delete":
            {
                string id = GetRequiredString(p, "id");
                MutateSettings(st =>
                {
                    st.Scenes = [.. st.Scenes.Where(x => x.Id != id)];
                    if (st.ActiveSceneId == id) st.ActiveSceneId = string.Empty;
                });
                SyncMouseHotkeyCapture();
                return true;
            }

            case "tts.openSystemVoices":
                // Fixed target: Windows Settings › Time & language › Speech, where more voices are added.
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:speech") { UseShellExecute = true });
                return true;

            case "tts.returnFocus":
                _windowHost.RunOnUiThread(_windowHost.ReturnFocus);
                return true;

            case "remote.setLevel":
            {
                // Only the faders the phone shows, each clamped to the range the dock allows.
                string target = GetRequiredString(p, "target");
                double value = p?.TryGetProperty("value", out var v) == true && v.TryGetDouble(out var d) && double.IsFinite(d)
                    ? d
                    : throw new ArgumentException("value");
                var next = target switch
                {
                    "send" => MutateSettings(st => st.VirtualOutputVolume = (float)Math.Clamp(value, 0, 1.5)),
                    "browser" => MutateSettings(st => st.BrowserVolume = (float)Math.Clamp(value, 0, 1.5)),
                    "mic" => MutateSettings(st => st.MicGainDb = (float)Math.Clamp(Math.Round(value * 2) / 2, -18, 18)),
                    _ => throw new ArgumentException($"Unknown level: {target}")
                };
                _audioEngine.ApplySettings(next);
                return true;
            }

            case "remote.toggle":
            {
                string target = GetRequiredString(p, "target");
                var next = target switch
                {
                    "browserMix" => MutateSettings(st => st.BrowserMixEnabled = !st.BrowserMixEnabled),
                    "ducking" => MutateSettings(st => st.DuckingEnabled = !st.DuckingEnabled),
                    _ => throw new ArgumentException($"Unknown switch: {target}")
                };
                _audioEngine.ApplySettings(next);
                return true;
            }

            case "mic.toggleMute":
                ToggleMicMute();
                return CurrentSettings.MicMuted;

            case "sounds.toggleMute":
                ToggleSoundboardMute();
                return CurrentSettings.SoundboardMuted;

            case "packs.exportDialog":
            {
                var categoryId = GetRequiredString(p, "categoryId");
                Category cat;
                List<SoundClip> clips;
                lock (_stateLock)
                {
                    cat = _library.Categories.FirstOrDefault(c => c.Id == categoryId)
                          ?? throw new KeyNotFoundException(BackendText.L("找不到分类。", "Category not found."));
                    clips = _library.Clips.Where(c => c.CategoryId == categoryId).Select(c => c.Clone()).ToList();
                }
                if (clips.Count == 0) throw new InvalidOperationException(BackendText.L("这个分类里还没有音效。", "This category has no sounds yet."));
                var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
                _windowHost.RunOnUiThread(() =>
                {
                    using var dlg = new SaveFileDialog
                    {
                        Title = BackendText.L("导出音效包", "Export Sound Pack"),
                        Filter = BackendText.L($"SideMic 音效包 (*{SoundPack.Extension})|*{SoundPack.Extension}", $"SideMic Sound Pack (*{SoundPack.Extension})|*{SoundPack.Extension}"),
                        FileName = $"{cat.Name}{SoundPack.Extension}"
                    };
                    tcs.SetResult(dlg.ShowDialog() == DialogResult.OK ? dlg.FileName : null);
                });
                var path = await tcs.Task;
                if (string.IsNullOrWhiteSpace(path)) return new { exported = false };
                var result = await Task.Run(() => SoundPack.Export(path, cat, clips, _windowHost.GetUpdateState().CurrentVersion));
                return new { exported = true, path, count = result.Exported, skipped = result.Skipped };
            }

            case "packs.importDialog":
            {
                var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
                _windowHost.RunOnUiThread(() =>
                {
                    using var dlg = new OpenFileDialog
                    {
                        Title = BackendText.L("导入音效包", "Import Sound Pack"),
                        Filter = BackendText.L($"SideMic 音效包 (*{SoundPack.Extension})|*{SoundPack.Extension}", $"SideMic Sound Pack (*{SoundPack.Extension})|*{SoundPack.Extension}")
                    };
                    tcs.SetResult(dlg.ShowDialog() == DialogResult.OK ? dlg.FileName : null);
                });
                var path = await tcs.Task;
                if (string.IsNullOrWhiteSpace(path)) return new { imported = false };
                var result = await Task.Run(() => ImportPack(path));
                _windowHost.EmitBridgeEvent("libraryUpdated", GetLibrarySnapshot());
                return result;
            }

            case "remote.getInfo":
                return GetRemoteInfo();

            case "remote.devices":
                return GetRemoteDevices();

            case "remote.deviceAllow":
            case "remote.deviceDeny":
            {
                string id = GetRequiredString(p, "id");
                var pending = _remoteGate.TakePending(id) ?? throw new KeyNotFoundException(BackendText.L("这个请求已经过期了。", "This request has expired."));
                bool allow = method == "remote.deviceAllow";
                SetRemoteDevice(id, _ => new RemoteDevice
                {
                    Id = id,
                    Name = pending.Name,
                    Blocked = !allow,
                    AddedUtc = DateTime.UtcNow,
                    LastSeenUtc = DateTime.UtcNow,
                    LastIp = pending.Ip
                });
                return GetRemoteDevices();
            }

            case "remote.deviceSetBlocked":
            {
                string id = GetRequiredString(p, "id");
                bool blocked = p?.TryGetProperty("blocked", out var b) == true && b.GetBoolean();
                SetRemoteDevice(id, d => d is null ? throw new KeyNotFoundException(BackendText.L("找不到这台设备。", "Device not found.")) : new RemoteDevice
                {
                    Id = d.Id, Name = d.Name, Blocked = blocked, AddedUtc = d.AddedUtc, LastSeenUtc = d.LastSeenUtc, LastIp = d.LastIp
                });
                return GetRemoteDevices();
            }

            case "remote.deviceRename":
            {
                string id = GetRequiredString(p, "id");
                string name = RemoteDeviceGate.CleanName(GetRequiredString(p, "name"));
                SetRemoteDevice(id, d => d is null ? throw new KeyNotFoundException(BackendText.L("找不到这台设备。", "Device not found.")) : new RemoteDevice
                {
                    Id = d.Id, Name = name, Blocked = d.Blocked, AddedUtc = d.AddedUtc, LastSeenUtc = d.LastSeenUtc, LastIp = d.LastIp
                });
                return GetRemoteDevices();
            }

            case "remote.deviceForget":
                SetRemoteDevice(GetRequiredString(p, "id"), _ => null);
                return GetRemoteDevices();

            case "remote.setBlockNew":
            {
                bool blockNew = p?.TryGetProperty("blockNew", out var bn) == true && bn.GetBoolean();
                MutateSettings(st => st.RemoteBlockNewDevices = blockNew);
                if (blockNew) _remoteGate.ClearPending();
                EmitRemoteDevices();
                return GetRemoteDevices();
            }

            case "remote.regenerateToken":
                MutateSettings(s => s.RemoteToken = RemoteControlServer.NewToken());
                ApplyRemoteSettings();
                return GetRemoteInfo();

            case "remote.getState":
                return GetRemoteState(GetOptionalString(p, "knownVersion"));

            case "update.check":
                _windowHost.CheckForUpdates();
                return _windowHost.GetUpdateState();

            case "update.apply":
                _windowHost.RunOnUiThread(_windowHost.ApplyUpdateAndRestart);
                return true;

            case "browser.getState":
                return _windowHost.GetBrowserState();

            case "window.minimize":
                _windowHost.RunOnUiThread(_windowHost.MinimizeWindow);
                return true;

            case "window.toggleMaximize":
                _windowHost.RunOnUiThread(_windowHost.ToggleMaximizeWindow);
                return true;

            case "window.close":
                _windowHost.RunOnUiThread(_windowHost.RequestCloseWindow);
                return true;

            case "window.minimizeToTray":
                _windowHost.RunOnUiThread(_windowHost.MinimizeToTray);
                return true;

            case "window.exit":
                _windowHost.RunOnUiThread(_windowHost.ExitApplication);
                return true;

            case "window.startDrag":
                _windowHost.RunOnUiThread(_windowHost.StartWindowDrag);
                return true;

            case "window.startResizeTop":
                _windowHost.RunOnUiThread(_windowHost.StartWindowResizeTop);
                return true;

            case "devices.list":
                return _deviceService.GetInventory(forceRefresh: true);

            case "devices.fixHealth":
            {
                var deviceId = GetRequiredString(p, "deviceId");
                bool fixedOk = _deviceService.FixEndpointAudioHealth(deviceId);
                return new { fixedOk, devices = _deviceService.GetInventory(forceRefresh: true) };
            }

            case "audio.playMonitorTestTone":
                _audioEngine.PlayMonitorTestTone();
                return true;

            case "audio.reconfigure":
                _audioEngine.ReconfigureDevices();
                return _audioEngine.GetStatus();

            case "devices.openSoundSettings":
                AudioDeviceService.OpenWindowsSoundSettings();
                return true;

            case "devices.verifyLoopback":
            {
                string? renderId = GetOptionalString(p, "renderDeviceId");
                string? captureId = GetOptionalString(p, "captureDeviceId");
                var inv = _deviceService.GetInventory();

                if (string.IsNullOrWhiteSpace(captureId))
                {
                    captureId = CurrentSettings.TargetVirtualMicId
                                ?? inv.VirtualPairs.FirstOrDefault()?.CaptureDevice.Id;
                }
                if (string.IsNullOrWhiteSpace(renderId))
                {
                    var pair = inv.VirtualPairs.FirstOrDefault(x =>
                        string.Equals(x.CaptureDevice.Id, captureId, StringComparison.OrdinalIgnoreCase));
                    renderId = CurrentSettings.ManualRenderMode
                        ? CurrentSettings.TargetVirtualRenderId
                        : pair?.RenderDevice?.Id ?? CurrentSettings.TargetVirtualRenderId;
                }

                if (string.IsNullOrWhiteSpace(renderId) || string.IsNullOrWhiteSpace(captureId))
                {
                    return new LoopbackTestResult
                    {
                        Passed = false,
                        PeakDb = AudioMath.MinDb,
                        RmsDb = AudioMath.MinDb,
                        Message = BackendText.L("请先选择或安装一个虚拟麦克风设备。", "Select or install a virtual microphone device first.")
                    };
                }

                return await _loopbackVerifier.VerifyAsync(renderId, captureId);
            }

            case "driver.installOnline":
            {
                _driverInstallCts?.Cancel();
                _driverInstallCts = new CancellationTokenSource();
                var ct = _driverInstallCts.Token;
                var progress = new Progress<DriverInstallProgress>(prog =>
                {
                    _windowHost.EmitBridgeEvent("driverInstallProgress", prog);
                });

                _ = Task.Run(async () =>
                {
                    bool ok = await _driverInstaller.InstallOnlineAsync(progress, ct);
                    if (ok)
                    {
                        AutoResolveInitialDevices(forceVirtualSelect: true);
                        _audioEngine.ApplySettings(CurrentSettings);
                        SyncTrayState();
                        _windowHost.EmitBridgeEvent("devicesChanged", _deviceService.GetInventory());
                        _windowHost.EmitBridgeEvent("settingsUpdated", CurrentSettings);
                    }
                }, ct);
                return true;
            }

            case "driver.installFromZip":
            {
                string? zipPath = null;
                var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
                _windowHost.RunOnUiThread(() =>
                {
                    using var dlg = new OpenFileDialog
                    {
                        Title = BackendText.L("选择 VB-CABLE 驱动安装包", "Select the VB-CABLE driver ZIP"),
                        Filter = BackendText.L("ZIP 压缩包 (*.zip)|*.zip", "ZIP Archives (*.zip)|*.zip")
                    };
                    tcs.SetResult(dlg.ShowDialog() == DialogResult.OK ? dlg.FileName : null);
                });
                zipPath = await tcs.Task;
                if (string.IsNullOrWhiteSpace(zipPath)) return false;

                _driverInstallCts?.Cancel();
                _driverInstallCts = new CancellationTokenSource();
                var ct = _driverInstallCts.Token;
                var progress = new Progress<DriverInstallProgress>(prog =>
                {
                    _windowHost.EmitBridgeEvent("driverInstallProgress", prog);
                });

                _ = Task.Run(async () =>
                {
                    bool ok = await _driverInstaller.InstallFromLocalZipAsync(zipPath, progress, ct);
                    if (ok)
                    {
                        AutoResolveInitialDevices(forceVirtualSelect: true);
                        _audioEngine.ApplySettings(CurrentSettings);
                        SyncTrayState();
                        _windowHost.EmitBridgeEvent("devicesChanged", _deviceService.GetInventory());
                        _windowHost.EmitBridgeEvent("settingsUpdated", CurrentSettings);
                    }
                }, ct);
                return true;
            }

            case "driver.openOfficialPage":
                VirtualDriverInstaller.OpenOfficialPage();
                return true;

            case "ffmpeg.install":
            {
                _ffmpegInstallCts?.Cancel();
                _ffmpegInstallCts?.Dispose();
                _ffmpegInstallCts = new CancellationTokenSource();
                var ct = _ffmpegInstallCts.Token;
                var mirror = CurrentSettings.TtsDownloadMirror;
                var progress = new Progress<FfmpegInstallProgress>(prog =>
                {
                    _windowHost.EmitBridgeEvent("ffmpegInstallProgress", prog);
                });

                _ = Task.Run(() => _ffmpegInstaller.InstallOnlineAsync(progress, mirror, ct), ct);
                return true;
            }

            case "ffmpeg.cancel":
                _ffmpegInstallCts?.Cancel();
                return true;

            case "ffmpeg.importLocal":
            {
                string? localPath = null;
                var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
                _windowHost.RunOnUiThread(() =>
                {
                    using var dlg = new OpenFileDialog
                    {
                        Title = BackendText.L("选择 ffmpeg.exe 或 ZIP", "Select ffmpeg.exe or a ZIP"),
                        Filter = BackendText.L(
                            "FFmpeg (ffmpeg.exe;*.zip)|ffmpeg.exe;*.zip|ZIP 压缩包 (*.zip)|*.zip|可执行文件 (*.exe)|*.exe",
                            "FFmpeg (ffmpeg.exe;*.zip)|ffmpeg.exe;*.zip|ZIP Archives (*.zip)|*.zip|Executables (*.exe)|*.exe")
                    };
                    tcs.SetResult(dlg.ShowDialog() == DialogResult.OK ? dlg.FileName : null);
                });
                localPath = await tcs.Task;
                if (string.IsNullOrWhiteSpace(localPath)) return false;

                _ffmpegInstallCts?.Cancel();
                _ffmpegInstallCts?.Dispose();
                _ffmpegInstallCts = new CancellationTokenSource();
                var ct = _ffmpegInstallCts.Token;
                var progress = new Progress<FfmpegInstallProgress>(prog =>
                {
                    _windowHost.EmitBridgeEvent("ffmpegInstallProgress", prog);
                });

                _ = Task.Run(() => _ffmpegInstaller.InstallFromLocalFileAsync(localPath, progress, ct), ct);
                return true;
            }

            case "system.openExternalUrl":
            {
                var uri = ValidateExternalHttpUrl(GetRequiredString(p, "url"));
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri.AbsoluteUri)
                {
                    UseShellExecute = true
                });
                return true;
            }

            case "system.openDataFolder":
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_configStore.DataDirectory)
                {
                    UseShellExecute = true
                });
                return true;
            }

            case "system.openLibraryFolder":
            {
                Directory.CreateDirectory(_configStore.LibraryDirectory);
                Process.Start(new ProcessStartInfo(_configStore.LibraryDirectory) { UseShellExecute = true });
                return true;
            }

            case "library.getInfo":
                return await Task.Run(() => _configStore.GetLibraryInfo(GetLibrarySnapshot()));

            case "library.moveDialog":
            {
                var folder = await PickFolderAsync(
                    BackendText.L("选择音频库的新位置", "Choose the new library location"),
                    _configStore.LibraryDirectory);
                if (folder is null) return new { changed = false };
                return await ReplaceLibraryAsync(snapshot => _configStore.MoveLibrary(snapshot, folder));
            }

            case "library.openDialog":
            {
                var folder = await PickFolderAsync(
                    BackendText.L("选择已有的 SideMic 音频库文件夹", "Choose an existing SideMic library folder"),
                    _configStore.LibraryDirectory);
                if (folder is null) return new { changed = false };
                return await ReplaceLibraryAsync(_ => _configStore.OpenLibrary(folder));
            }

            case "library.resetLocation":
            {
                string target = _configStore.DefaultLibraryDirectory;
                // The default folder may still hold the library used before switching away: go back to that one.
                bool hasLibrary = File.Exists(Path.Combine(target, "library.json"));
                return await ReplaceLibraryAsync(snapshot =>
                    hasLibrary ? _configStore.OpenLibrary(target) : _configStore.MoveLibrary(snapshot, target));
            }

            case "library.consolidate":
            {
                FlushPendingSaves();
                int changed = await Task.Run(() =>
                {
                    lock (_stateLock)
                    {
                        int n = _configStore.ConsolidateExternalFiles(_library);
                        if (n > 0) _configStore.SaveLibrary(_library);
                        return n;
                    }
                });
                if (changed > 0) _windowHost.EmitBridgeEvent("libraryUpdated", GetLibrarySnapshot());
                return new { changed };
            }

            case "library.relinkDialog":
            {
                var folder = await PickFolderAsync(
                    BackendText.L("选择存放丢失音频的文件夹", "Choose the folder with the missing audio"),
                    null);
                if (folder is null) return new { relinked = 0, stillMissing = -1 };
                var (relinked, stillMissing) = await Task.Run(() =>
                {
                    lock (_stateLock)
                    {
                        var result = _configStore.RelinkMissingFiles(_library, folder);
                        if (result.Relinked > 0) _configStore.SaveLibrary(_library);
                        return result;
                    }
                });
                if (relinked > 0) _windowHost.EmitBridgeEvent("libraryUpdated", GetLibrarySnapshot());
                return new { relinked, stillMissing };
            }

            case "library.removeUnused":
            {
                FlushPendingSaves();
                var (count, bytes) = await Task.Run(() => _configStore.RemoveUnusedFiles(GetLibrarySnapshot()));
                return new { count, bytes };
            }

            case "system.revealFile":
            {
                var path = GetRequiredString(p, "path");
                if (!File.Exists(path)) throw new FileNotFoundException(BackendText.L("找不到原音频文件。", "Source audio file not found."), path);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe")
                {
                    Arguments = $"/select,\"{path}\"",
                    UseShellExecute = true
                });
                return true;
            }

            case "system.restartAsAdmin":
            {
                if (IsRunningAsAdministrator()) return true;
                string exe = Environment.ProcessPath ?? throw new InvalidOperationException(BackendText.L("找不到程序路径。", "Executable path not found."));
                FlushPendingSaves();
                try
                {
                    Process.Start(new ProcessStartInfo(exe)
                    {
                        UseShellExecute = true,
                        Verb = "runas"
                    });
                }
                catch (Win32Exception wex) when (wex.NativeErrorCode == 1223)
                {
                    return false;
                }
                _windowHost.RunOnUiThread(_windowHost.ExitApplication);
                return true;
            }

            case "clips.importDialog":
            {
                var categoryId = GetOptionalString(p, "categoryId") ?? "default";
                var tcs = new TaskCompletionSource<string[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
                _windowHost.RunOnUiThread(() =>
                {
                    using var dlg = new OpenFileDialog
                    {
                        Title = BackendText.L("导入音频文件", "Import Audio Files"),
                        Multiselect = true,
                        Filter = BackendText.L(
                            "音频文件 (*.wav;*.mp3;*.ogg;*.flac;*.m4a;*.aac;*.wma;*.aiff;*.aif;*.opus;*.webm;*.mp4;*.mkv;*.mov;*.avi;*.m4v;*.mka)|*.wav;*.mp3;*.ogg;*.flac;*.m4a;*.aac;*.wma;*.aiff;*.aif;*.opus;*.webm;*.mp4;*.mkv;*.mov;*.avi;*.m4v;*.mka|所有文件 (*.*)|*.*",
                            "Audio Files (*.wav;*.mp3;*.ogg;*.flac;*.m4a;*.aac;*.wma;*.aiff;*.aif;*.opus;*.webm;*.mp4;*.mkv;*.mov;*.avi;*.m4v;*.mka)|*.wav;*.mp3;*.ogg;*.flac;*.m4a;*.aac;*.wma;*.aiff;*.aif;*.opus;*.webm;*.mp4;*.mkv;*.mov;*.avi;*.m4v;*.mka|All files (*.*)|*.*")
                    };
                    tcs.SetResult(dlg.ShowDialog() == DialogResult.OK ? dlg.FileNames : null);
                });
                var paths = await tcs.Task;
                if (paths is null || paths.Length == 0) return Array.Empty<SoundClip>();
                return await ImportPathsAsync(paths, categoryId);
            }

            case "clips.importPaths":
            {
                var categoryId = GetOptionalString(p, "categoryId") ?? "default";
                var paths = p?.TryGetProperty("paths", out var arr) == true && arr.ValueKind == JsonValueKind.Array
                    ? arr.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => !string.IsNullOrWhiteSpace(x)).ToArray()
                    : Array.Empty<string>();
                return await ImportPathsAsync(paths, categoryId);
            }

            case "clips.generateDemo":
            {
                var demoDir = Path.Combine(_configStore.ClipsDirectory, "starter-demos");
                var generated = DemoClipGenerator.GenerateStarterClips(demoDir);
                var created = new List<SoundClip>();
                foreach (var (spec, path) in generated)
                {
                    lock (_stateLock)
                    {
                        if (_library.Clips.Any(c => string.Equals(c.FilePath, path, StringComparison.OrdinalIgnoreCase)))
                        {
                            continue;
                        }
                    }

                    var analysis = await _decoder.AnalyzeAsync(path);
                    var clip = new SoundClip
                    {
                        Name = spec.DisplayName,
                        FilePath = path,
                        CategoryId = "default",
                        Color = string.Empty, // follows its category
                        DurationSec = analysis.DurationSec,
                        TrimStartSec = 0,
                        TrimEndSec = analysis.DurationSec,
                        PeakDb = analysis.PeakDb,
                        RmsDb = analysis.RmsDb,
                        WaveformPeaks = analysis.WaveformPeaks
                    };
                    created.Add(clip);
                }

                if (created.Count > 0)
                {
                    lock (_stateLock)
                    {
                        _library.Clips.AddRange(created);
                        _configStore.SaveLibrary(_library);
                    }
                    _windowHost.EmitBridgeEvent("libraryUpdated", GetLibrarySnapshot());
                }
                return created;
            }

            case "clips.update":
            {
                var incoming = DeserializeRequired<SoundClip>(p, "clip");
                SoundClip? saved = null;
                lock (_stateLock)
                {
                    var idx = _library.Clips.FindIndex(c => c.Id == incoming.Id);
                    if (idx < 0) throw new KeyNotFoundException(BackendText.L("找不到这个音效。", "Sound not found."));
                    _library.Clips[idx] = incoming;
                    saved = incoming;
                    _configStore.SaveLibrary(_library);
                }
                _audioEngine.RefreshLiveClipParameters(saved);
                SyncMouseHotkeyCapture();
                return saved;
            }

            case "clips.delete":
            {
                var clipId = GetRequiredString(p, "clipId");
                _audioEngine.StopClip(clipId);
                lock (_stateLock)
                {
                    _library.Clips.RemoveAll(c => c.Id == clipId);
                    _configStore.SaveLibrary(_library);
                }
                SyncMouseHotkeyCapture();
                return true;
            }

            case "clips.restore":
            {
                var incoming = DeserializeRequired<SoundClip>(p, "clip");
                SoundClip restored;
                lock (_stateLock)
                {
                    var existing = _library.Clips.FirstOrDefault(c => c.Id == incoming.Id);
                    if (existing is not null)
                    {
                        restored = existing;
                    }
                    else
                    {
                        if (!_library.Categories.Any(c => c.Id == incoming.CategoryId))
                        {
                            incoming.CategoryId = "default";
                        }
                        _library.Clips.Add(incoming);
                        _configStore.SaveLibrary(_library);
                        restored = incoming;
                    }
                }
                SyncMouseHotkeyCapture();
                return restored;
            }

            case "clips.batchUpdate":
            {
                var clipIds = DeserializeRequired<List<string>>(p, "clipIds");
                var idSet = new HashSet<string>(clipIds, StringComparer.Ordinal);
                string? categoryId = GetOptionalString(p, "categoryId");
                string? playModeRaw = GetOptionalString(p, "playMode");
                bool? loop = p?.TryGetProperty("loop", out var loopEl) == true && loopEl.ValueKind is JsonValueKind.True or JsonValueKind.False
                    ? loopEl.GetBoolean()
                    : null;
                bool? favorite = p?.TryGetProperty("favorite", out var favEl) == true && favEl.ValueKind is JsonValueKind.True or JsonValueKind.False
                    ? favEl.GetBoolean()
                    : null;

                PlayMode? parsedMode = null;
                if (!string.IsNullOrWhiteSpace(playModeRaw) && Enum.TryParse<PlayMode>(playModeRaw, ignoreCase: true, out var pm))
                {
                    parsedMode = pm;
                }

                var updated = new List<SoundClip>();
                LibraryData libSnapshot;
                lock (_stateLock)
                {
                    Category? targetCat = null;
                    if (!string.IsNullOrWhiteSpace(categoryId))
                    {
                        targetCat = _library.Categories.FirstOrDefault(c => c.Id == categoryId)
                                    ?? throw new KeyNotFoundException(BackendText.L("找不到分类。", "Category not found."));
                    }

                    foreach (var clip in _library.Clips)
                    {
                        if (!idSet.Contains(clip.Id)) continue;
                        if (targetCat is not null)
                        {
                            // A sound that follows its category takes the new one's color; one the user colored keeps it.
                            clip.CategoryId = targetCat.Id;
                        }
                        if (parsedMode.HasValue) clip.PlayMode = parsedMode.Value;
                        if (loop.HasValue) clip.Loop = loop.Value;
                        if (favorite.HasValue) clip.Favorite = favorite.Value;
                        updated.Add(clip.Clone());
                    }

                    if (updated.Count > 0) _configStore.SaveLibrary(_library);
                    libSnapshot = new LibraryData
                    {
                        Categories = [.. _library.Categories],
                        Clips = [.. _library.Clips]
                    };
                }

                foreach (var clip in updated)
                {
                    _audioEngine.RefreshLiveClipParameters(clip);
                }
                if (updated.Count > 0) _windowHost.EmitBridgeEvent("libraryUpdated", libSnapshot);
                return new { count = updated.Count, clips = libSnapshot.Clips };
            }

            case "clips.batchDelete":
            {
                var clipIds = DeserializeRequired<List<string>>(p, "clipIds");
                var idSet = new HashSet<string>(clipIds, StringComparer.Ordinal);
                foreach (var id in idSet)
                {
                    _audioEngine.StopClip(id);
                }
                int removed;
                LibraryData libSnapshot;
                lock (_stateLock)
                {
                    removed = _library.Clips.RemoveAll(c => idSet.Contains(c.Id));
                    if (removed > 0) _configStore.SaveLibrary(_library);
                    libSnapshot = new LibraryData
                    {
                        Categories = [.. _library.Categories],
                        Clips = [.. _library.Clips]
                    };
                }
                if (removed > 0)
                {
                    SyncMouseHotkeyCapture();
                    _windowHost.EmitBridgeEvent("libraryUpdated", libSnapshot);
                }
                return new { count = removed };
            }

            case "clips.batchRestore":
            {
                var incoming = DeserializeRequired<List<SoundClip>>(p, "clips");
                int restoredCount = 0;
                LibraryData libSnapshot;
                lock (_stateLock)
                {
                    var existingIds = new HashSet<string>(_library.Clips.Select(c => c.Id), StringComparer.Ordinal);
                    foreach (var clip in incoming)
                    {
                        if (existingIds.Contains(clip.Id)) continue;
                        if (!_library.Categories.Any(c => c.Id == clip.CategoryId))
                        {
                            clip.CategoryId = "default";
                        }
                        _library.Clips.Add(clip);
                        existingIds.Add(clip.Id);
                        restoredCount++;
                    }
                    if (restoredCount > 0) _configStore.SaveLibrary(_library);
                    libSnapshot = new LibraryData
                    {
                        Categories = [.. _library.Categories],
                        Clips = [.. _library.Clips]
                    };
                }
                if (restoredCount > 0)
                {
                    SyncMouseHotkeyCapture();
                    _windowHost.EmitBridgeEvent("libraryUpdated", libSnapshot);
                }
                return new { count = restoredCount, clips = libSnapshot.Clips };
            }

            case "clips.duplicate":
            {
                var clipId = GetRequiredString(p, "clipId");
                SoundClip copy;
                lock (_stateLock)
                {
                    var src = _library.Clips.FirstOrDefault(c => c.Id == clipId)
                              ?? throw new KeyNotFoundException(BackendText.L("找不到这个音效。", "Sound not found."));
                    copy = src.Clone();
                    copy.Id = Guid.NewGuid().ToString("N");
                    copy.Name = BackendText.L($"{src.Name} (副本)", $"{src.Name} (Copy)");
                    copy.Hotkey = string.Empty;
                    copy.CreatedAtUtc = DateTime.UtcNow;
                    copy.PlayCount = 0;
                    copy.SortOrder = _library.Clips.Count == 0 ? 0 : _library.Clips.Max(c => c.SortOrder) + 1;
                    _library.Clips.Add(copy);
                    _configStore.SaveLibrary(_library);
                }
                return copy;
            }

            case "clips.reorder":
            {
                var orderedIds = DeserializeRequired<List<string>>(p, "clipIds");
                List<SoundClip> updated;
                lock (_stateLock)
                {
                    var byId = _library.Clips.ToDictionary(c => c.Id);
                    var next = new List<SoundClip>(_library.Clips.Count);
                    var seen = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var id in orderedIds)
                    {
                        if (byId.TryGetValue(id, out var clip) && seen.Add(id))
                        {
                            clip.SortOrder = next.Count;
                            next.Add(clip);
                        }
                    }
                    foreach (var clip in _library.Clips)
                    {
                        if (seen.Add(clip.Id))
                        {
                            clip.SortOrder = next.Count;
                            next.Add(clip);
                        }
                    }
                    _library.Clips = next;
                    _configStore.SaveLibrary(_library);
                    updated = [.. next];
                }
                return updated;
            }

            case "clips.normalize":
            {
                var clipId = GetRequiredString(p, "clipId");
                SoundClip? clip;
                float targetDb;
                lock (_stateLock)
                {
                    clip = _library.Clips.FirstOrDefault(c => c.Id == clipId)
                           ?? throw new KeyNotFoundException(BackendText.L("找不到这个音效。", "Sound not found."));
                    targetDb = _settings.NormalizeTargetDb;
                }

                if (clip.PeakDb <= -90f || clip.WaveformPeaks.Length == 0)
                {
                    var analysis = await _decoder.AnalyzeAsync(clip.FilePath);
                    clip.DurationSec = analysis.DurationSec;
                    clip.PeakDb = analysis.PeakDb;
                    clip.RmsDb = analysis.RmsDb;
                    clip.WaveformPeaks = analysis.WaveformPeaks;
                }

                clip.GainDb = AudioClipDecoder.CalculateNormalizedGainDb(clip.PeakDb, clip.RmsDb, targetDb);
                lock (_stateLock)
                {
                    _configStore.SaveLibrary(_library);
                }
                _audioEngine.RefreshLiveClipParameters(clip);
                return clip;
            }

            case "clips.normalizeAll":
            {
                var (count, clips) = await NormalizeClipsAsync(null);
                return new { count, clips };
            }

            case "clips.normalizeSelected":
            {
                var clipIds = DeserializeRequired<List<string>>(p, "clipIds");
                var (count, clips) = await NormalizeClipsAsync(new HashSet<string>(clipIds, StringComparer.Ordinal));
                return new { count, clips };
            }

            case "clips.getWaveform":
            {
                var clipId = GetRequiredString(p, "clipId");
                SoundClip? clip;
                lock (_stateLock)
                {
                    clip = _library.Clips.FirstOrDefault(c => c.Id == clipId)
                           ?? throw new KeyNotFoundException(BackendText.L("找不到这个音效。", "Sound not found."));
                }
                var analysis = await _decoder.AnalyzeAsync(clip.FilePath);
                clip.DurationSec = analysis.DurationSec;
                clip.PeakDb = analysis.PeakDb;
                clip.RmsDb = analysis.RmsDb;
                clip.WaveformPeaks = analysis.WaveformPeaks;
                if (clip.TrimEndSec <= 0) clip.TrimEndSec = analysis.DurationSec;
                lock (_stateLock)
                {
                    _configStore.SaveLibrary(_library);
                }
                return clip;
            }

            case "categories.create":
            {
                var name = GetRequiredString(p, "name");
                var cat = new Category { Name = name, Icon = GetOptionalString(p, "icon") ?? string.Empty };
                cat.Color = ClipColors.CategoryColor(cat);
                lock (_stateLock)
                {
                    cat.Order = _library.Categories.Count;
                    _library.Categories.Add(cat);
                    _configStore.SaveLibrary(_library);
                }
                return cat;
            }

            case "categories.update":
            {
                var cat = DeserializeRequired<Category>(p, "category");
                cat.Name = cat.Name?.Trim() ?? string.Empty;
                cat.Color = ClipColors.CategoryColor(cat);
                List<SoundClip> followers;
                if (cat.Name.Length == 0) throw new ArgumentException(BackendText.L("分类名称不能为空。", "Category name cannot be empty."));
                lock (_stateLock)
                {
                    var idx = _library.Categories.FindIndex(c => c.Id == cat.Id);
                    if (idx < 0) throw new KeyNotFoundException(BackendText.L("找不到分类。", "Category not found."));
                    _library.Categories[idx] = cat;
                    _configStore.SaveLibrary(_library);
                    followers = _library.Clips.Where(c => c.CategoryId == cat.Id && string.IsNullOrWhiteSpace(c.Color)).ToList();
                }
                // Sounds that follow this category are recolored while they play, too.
                foreach (var clip in followers) _audioEngine.RefreshLiveClipParameters(clip);
                SyncMouseHotkeyCapture();
                return cat;
            }

            case "categories.delete":
            {
                var catId = GetRequiredString(p, "categoryId");
                if (catId == "default") throw new InvalidOperationException(BackendText.L("默认分类不可删除。", "Default category cannot be deleted."));
                List<SoundClip> moved;
                lock (_stateLock)
                {
                    _library.Categories.RemoveAll(c => c.Id == catId);
                    moved = _library.Clips.Where(c => c.CategoryId == catId).ToList();
                    foreach (var clip in moved)
                    {
                        clip.CategoryId = "default";
                    }
                    _configStore.SaveLibrary(_library);
                }
                foreach (var clip in moved)
                {
                    if (string.IsNullOrWhiteSpace(clip.Color)) _audioEngine.RefreshLiveClipParameters(clip);
                }
                if (string.Equals(CurrentSettings.HotkeyCategoryId, catId, StringComparison.Ordinal))
                {
                    MutateSettings(st => st.HotkeyCategoryId = "default");
                }
                SyncMouseHotkeyCapture();
                return true;
            }

            case "playback.play":
            {
                var clipId = GetRequiredString(p, "clipId");
                bool localPreviewOnly = p?.TryGetProperty("localPreviewOnly", out var lp) == true && lp.GetBoolean();
                SoundClip clip;
                lock (_stateLock)
                {
                    clip = _library.Clips.FirstOrDefault(c => c.Id == clipId)?.Clone()
                           ?? throw new KeyNotFoundException(BackendText.L("找不到这个音效。", "Sound not found."));
                }
                var voiceId = _audioEngine.PlayClip(clip, localPreviewOnly);
                if (!localPreviewOnly && !string.IsNullOrEmpty(voiceId))
                {
                    lock (_stateLock)
                    {
                        var orig = _library.Clips.FirstOrDefault(c => c.Id == clipId);
                        if (orig is not null) orig.PlayCount++;
                    }
                    ScheduleLibrarySave();
                }
                return new { voiceId };
            }

            case "playback.releaseHold":
            {
                var clipId = GetRequiredString(p, "clipId");
                _audioEngine.ReleaseHoldClip(clipId);
                return true;
            }

            case "playback.stopClip":
            {
                var id = GetRequiredString(p, "id");
                var pl = _playlist.GetState();
                if (pl.Active && (id == _playlist.CurrentVoiceId || id == pl.CurrentClipId))
                {
                    _playlist.Stop(stopAudio: false);
                }
                _audioEngine.StopClip(id);
                return true;
            }

            case "playback.stopAll":
                StopAllSounds();
                return true;

            case "playback.pauseToggle":
            {
                var voiceId = GetOptionalString(p, "voiceId");
                _audioEngine.TogglePause(voiceId);
                return true;
            }

            case "playback.seek":
            {
                var voiceId = GetRequiredString(p, "voiceId");
                var pos = p?.GetProperty("positionSec").GetDouble() ?? 0;
                _audioEngine.SeekVoice(voiceId, pos);
                return true;
            }

            case "settings.update":
            {
                var incoming = DeserializeRequired<AppSettings>(p, "settings");
                bool startupChanged;
                bool trayRelevantChanged;
                bool remoteChanged;
                bool resetPtt;
                bool languageChanged;
                bool themeChanged;
                lock (_stateLock)
                {
                    startupChanged = _settings.LaunchOnStartup != incoming.LaunchOnStartup;
                    languageChanged = !string.Equals(_settings.Language, incoming.Language, StringComparison.OrdinalIgnoreCase);
                    themeChanged = !string.Equals(_settings.Theme, incoming.Theme, StringComparison.OrdinalIgnoreCase);
                    incoming.TextScale = AppSettings.ClampTextScale(incoming.TextScale);
                    incoming.PadDensity = AppSettings.NormalizePadDensity(incoming.PadDensity);
                    trayRelevantChanged =
                        !string.Equals(_settings.TargetVirtualMicId, incoming.TargetVirtualMicId, StringComparison.OrdinalIgnoreCase) ||
                        _settings.MicMuted != incoming.MicMuted ||
                        _settings.SoundboardMuted != incoming.SoundboardMuted ||
                        !string.Equals(_settings.Language, incoming.Language, StringComparison.OrdinalIgnoreCase);
                    resetPtt = incoming.MicInputMode != MicInputMode.PushToTalk ||
                               !string.Equals(_settings.MicPushToTalkHotkey, incoming.MicPushToTalkHotkey, StringComparison.OrdinalIgnoreCase);
                    // The native side owns these; the page's copy may be stale.
                    incoming.BrowserLastUrl = _settings.BrowserLastUrl;
                    incoming.HotkeyCategoryId = _settings.HotkeyCategoryId;
                    incoming.RemoteToken = _settings.RemoteToken;
                    incoming.RemoteDevices = _settings.RemoteDevices;
                    incoming.RemoteBlockNewDevices = _settings.RemoteBlockNewDevices;
                        incoming.TtsRecent = _settings.TtsRecent;
                    incoming.Scenes = _settings.Scenes;
                    incoming.ActiveSceneId = _settings.ActiveSceneId;
                    incoming.ActiveSceneId = ResolveActiveSceneId(incoming);
                    remoteChanged = _settings.RemoteEnabled != incoming.RemoteEnabled || _settings.RemotePort != incoming.RemotePort;
                    _settings = incoming;
                }
                ScheduleSettingsSave();
                if (resetPtt)
                {
                    ResetPushToTalk();
                }
                if (startupChanged)
                {
                    StartupManager.SetStartupEnabled(incoming.LaunchOnStartup);
                }
                _audioEngine.ApplySettings(incoming);
                SyncMouseHotkeyCapture();
                if (themeChanged)
                {
                    _windowHost.UpdateWindowTheme(incoming.Theme);
                }
                BackendText.SetLanguage(incoming.Language);
                _tts.Neural.KeepAliveMinutes = incoming.TtsNeuralKeepAliveMin;
                _tts.Neural.DownloadMirror = incoming.TtsDownloadMirror;
                _tts.Neural.Gsv.Url = incoming.TtsGsvUrl;
                _tts.Neural.Gsv.Folder = incoming.TtsGsvFolder;
                if (trayRelevantChanged)
                {
                    SyncTrayState();
                }
                if (remoteChanged)
                {
                    ApplyRemoteSettings();
                }
                if (languageChanged)
                {
                    bool renamed;
                    lock (_stateLock)
                    {
                        renamed = ConfigStore.LocalizeDefaultCategoryNames(_library, BackendText.IsEnglish);
                    }
                    if (renamed)
                    {
                        ScheduleLibrarySave();
                        _windowHost.EmitBridgeEvent("libraryUpdated", GetLibrarySnapshot());
                    }
                }
                return incoming;
            }

            case "hotkeys.startRecord":
                ResetPushToTalk();
                _hotkeyService.StartRecording();
                return true;

            case "hotkeys.cancelRecord":
                _hotkeyService.CancelRecording();
                return true;

            case "backup.exportDialog":
            {
                bool includeAudio = p?.TryGetProperty("includeAudio", out var inc) != true || inc.GetBoolean();
                var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
                _windowHost.RunOnUiThread(() =>
                {
                    using var dlg = new SaveFileDialog
                    {
                        Title = BackendText.L("导出备份", "Export Backup"),
                        Filter = BackendText.L("SideMic 备份文件 (*.zip)|*.zip", "SideMic Backup Files (*.zip)|*.zip"),
                        FileName = $"SideMic-Backup-{DateTime.Now:yyyyMMdd}.zip"
                    };
                    tcs.SetResult(dlg.ShowDialog() == DialogResult.OK ? dlg.FileName : null);
                });
                var path = await tcs.Task;
                if (string.IsNullOrWhiteSpace(path)) return new { exported = false };
                FlushPendingSaves();
                await Task.Run(() => _configStore.ExportBackupZip(path, includeAudio));
                return new { exported = true, path };
            }

            case "backup.importDialog":
            {
                var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
                _windowHost.RunOnUiThread(() =>
                {
                    using var dlg = new OpenFileDialog
                    {
                        Title = BackendText.L("导入备份", "Import Backup"),
                        Filter = BackendText.L("SideMic 备份文件 (*.zip)|*.zip", "SideMic Backup Files (*.zip)|*.zip")
                    };
                    tcs.SetResult(dlg.ShowDialog() == DialogResult.OK ? dlg.FileName : null);
                });
                var path = await tcs.Task;
                if (string.IsNullOrWhiteSpace(path)) return new { imported = false };
                FlushPendingSaves();
                _playlist.Stop(stopAudio: false);
                _audioEngine.StopAllImmediate();
                var (settings, library) = await Task.Run(() => _configStore.ImportBackupZip(path));
                lock (_stateLock)
                {
                    if (!library.Categories.Any(c => c.Id == settings.HotkeyCategoryId))
                    {
                        settings.HotkeyCategoryId = library.Categories.FirstOrDefault()?.Id ?? "default";
                    }
                    _settings = settings;
                    _library = library;
                }
                AutoResolveInitialDevices();
                var current = CurrentSettings;
                _windowHost.UpdateWindowTheme(current.Theme);
                BackendText.SetLanguage(current.Language);
                ResetPushToTalk();
                StartupManager.SetStartupEnabled(current.LaunchOnStartup);
                _audioEngine.ApplySettings(current);
                _tts.Neural.KeepAliveMinutes = current.TtsNeuralKeepAliveMin;
                _tts.Neural.DownloadMirror = current.TtsDownloadMirror;
                _tts.Neural.Gsv.Url = current.TtsGsvUrl;
                _tts.Neural.Gsv.Folder = current.TtsGsvFolder;
                ApplyRemoteSettings();
                SyncTrayState();
                SyncMouseHotkeyCapture();
                WarmClipCache();
                _windowHost.EmitBridgeEvent("settingsUpdated", current);
                _windowHost.EmitBridgeEvent("libraryUpdated", GetLibrarySnapshot());
                return new { imported = true, missingCount = library.Clips.Count(c => !File.Exists(c.FilePath)) };
            }

            default:
                throw new NotSupportedException(BackendText.L($"未知的 RPC 方法: {method}", $"Unknown RPC method: {method}"));
        }
    }

    internal static bool IsRunningAsAdministrator()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    private async Task<(int Count, List<SoundClip> Clips)> NormalizeClipsAsync(HashSet<string>? filterIds)
    {
        List<SoundClip> snapshot;
        float targetDb;
        lock (_stateLock)
        {
            snapshot = _library.Clips
                .Where(c => filterIds is null || filterIds.Contains(c.Id))
                .Select(c => c.Clone())
                .ToList();
            targetDb = _settings.NormalizeTargetDb;
        }

        // Clips that were never analysed need decoding first; do those a few at a time
        // instead of one by one, and never hold the state lock while decoding.
        var fresh = new ConcurrentDictionary<string, AudioAnalysisResult>();
        var candidates = snapshot
            .Where(c => !string.IsNullOrWhiteSpace(c.FilePath) && File.Exists(c.FilePath))
            .ToList();
        await Parallel.ForEachAsync(
            candidates.Where(c => c.PeakDb <= -90f || c.WaveformPeaks.Length == 0),
            new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 4) },
            async (item, ct) =>
            {
                try
                {
                    fresh[item.Id] = await _decoder.AnalyzeAsync(item.FilePath, ct);
                }
                catch
                {
                    // Undecodable clips are skipped below.
                }
            });

        var updatedClips = new List<SoundClip>();
        LibraryData libSnapshot;
        lock (_stateLock)
        {
            foreach (var item in candidates)
            {
                bool needsAnalysis = item.PeakDb <= -90f || item.WaveformPeaks.Length == 0;
                fresh.TryGetValue(item.Id, out var analysis);
                if (needsAnalysis && analysis is null) continue;

                var live = _library.Clips.FirstOrDefault(c => c.Id == item.Id);
                if (live is null) continue;

                if (analysis is not null)
                {
                    live.DurationSec = analysis.DurationSec;
                    live.PeakDb = analysis.PeakDb;
                    live.RmsDb = analysis.RmsDb;
                    live.WaveformPeaks = analysis.WaveformPeaks;
                    if (live.TrimEndSec <= 0) live.TrimEndSec = analysis.DurationSec;
                }
                live.GainDb = AudioClipDecoder.CalculateNormalizedGainDb(live.PeakDb, live.RmsDb, targetDb);
                updatedClips.Add(live.Clone());
            }

            libSnapshot = new LibraryData
            {
                Categories = [.. _library.Categories],
                Clips = [.. _library.Clips]
            };
        }

        // Persist through the debounced writer (flushed on exit) instead of writing JSON under the lock.
        ScheduleLibrarySave();
        foreach (var clip in updatedClips)
        {
            _audioEngine.RefreshLiveClipParameters(clip);
        }
        _windowHost.EmitBridgeEvent("libraryUpdated", libSnapshot);
        return (updatedClips.Count, libSnapshot.Clips);
    }

    /// <summary>
    /// The color a playing sound shows. Runs while the engine holds its voice lock, so it must not take
    /// <c>_stateLock</c>; a category list changing underneath only costs one neutral frame.
    /// </summary>
    private string ResolveClipColor(SoundClip clip)
    {
        if (!string.IsNullOrWhiteSpace(clip.Color)) return clip.Color;
        try
        {
            return ClipColors.Resolve(clip, _library.Categories.ToArray());
        }
        catch (Exception)
        {
            return ClipColors.Neutral;
        }
    }

    private const string NeutralClipColor = "#8E9AAF";

    private sealed record BatchImportResult(List<SoundClip> Imported, int FailedCount, int SkippedCount, string? FirstError);

    private async Task<List<SoundClip>> ImportPathsAsync(IEnumerable<string> paths, string categoryId)
    {
        var result = await ImportPathsDetailedAsync(paths, categoryId);
        if (result.Imported.Count == 0 && result.FailedCount > 0 && !string.IsNullOrWhiteSpace(result.FirstError))
        {
            throw new InvalidOperationException(result.FirstError);
        }
        return result.Imported;
    }

    private async Task<BatchImportResult> ImportPathsDetailedAsync(IEnumerable<string> paths, string categoryId)
    {
        // New sounds follow their category's color, so color means "which group" instead of a rainbow
        // that changes with every import. Users can still give a sound its own color in the editor.
        string clipColor = string.Empty;
        var imported = new List<SoundClip>();
        int failedCount = 0;
        int skippedCount = 0;
        string? firstError = null;
        var current = CurrentSettings;
        bool copyFiles = current.CopyFilesToLibrary;
        bool autoNormalize = current.AutoNormalizeOnImport;
        float normalizeTargetDb = current.NormalizeTargetDb;

        foreach (var rawPath in paths)
        {
            if (string.IsNullOrWhiteSpace(rawPath) || !File.Exists(rawPath)) continue;
            if (!AudioClipDecoder.IsSupportedExtension(rawPath))
            {
                skippedCount++;
                continue;
            }

            string? copiedPath = null;
            try
            {
                string finalPath = copyFiles ? (copiedPath = _configStore.CopyFileToLibrary(rawPath)) : rawPath;
                var analysis = await _decoder.AnalyzeAsync(finalPath);

                var clip = new SoundClip
                {
                    Name = Path.GetFileNameWithoutExtension(rawPath),
                    FilePath = finalPath,
                    CategoryId = categoryId,
                    Color = clipColor,
                    GainDb = autoNormalize
                        ? AudioClipDecoder.CalculateNormalizedGainDb(analysis.PeakDb, analysis.RmsDb, normalizeTargetDb)
                        : 0f,
                    DurationSec = analysis.DurationSec,
                    TrimStartSec = 0,
                    TrimEndSec = analysis.DurationSec,
                    PeakDb = analysis.PeakDb,
                    RmsDb = analysis.RmsDb,
                    WaveformPeaks = analysis.WaveformPeaks
                };
                imported.Add(clip);
            }
            catch (Exception ex)
            {
                failedCount++;
                firstError ??= ex.Message;
                if (copiedPath is not null)
                {
                    try { File.Delete(copiedPath); } catch { }
                }
            }
        }

        if (imported.Count > 0)
        {
            lock (_stateLock)
            {
                int nextOrder = _library.Clips.Count == 0 ? 0 : _library.Clips.Max(c => c.SortOrder) + 1;
                foreach (var c in imported)
                {
                    c.SortOrder = nextOrder++;
                }
                _library.Clips.AddRange(imported);
                _configStore.SaveLibrary(_library);
            }
        }
        return new BatchImportResult(imported, failedCount, skippedCount, firstError);
    }

    private void AutoResolveInitialDevices(bool forceVirtualSelect = false)
    {
        var inv = _deviceService.GetInventory();
        bool changed = false;

        lock (_stateLock)
        {
            if (forceVirtualSelect || string.IsNullOrWhiteSpace(_settings.TargetVirtualMicId) ||
                !inv.CaptureDevices.Any(d => d.Id == _settings.TargetVirtualMicId))
            {
                var bestPair = inv.VirtualPairs.FirstOrDefault(p => p.RenderDevice is not null)
                               ?? inv.VirtualPairs.FirstOrDefault();
                if (bestPair is not null)
                {
                    _settings.TargetVirtualMicId = bestPair.CaptureDevice.Id;
                    _settings.TargetVirtualRenderId = bestPair.RenderDevice?.Id;
                    changed = true;
                }
            }

            if (string.IsNullOrWhiteSpace(_settings.PhysicalMicId) ||
                !inv.CaptureDevices.Any(d => d.Id == _settings.PhysicalMicId))
            {
                var physicalMic = inv.CaptureDevices.FirstOrDefault(d =>
                    !d.IsVirtual &&
                    !string.Equals(d.Id, _settings.TargetVirtualMicId, StringComparison.OrdinalIgnoreCase));
                if (physicalMic is not null)
                {
                    _settings.PhysicalMicId = physicalMic.Id;
                    changed = true;
                }
            }

            if (string.IsNullOrWhiteSpace(_settings.MonitorDeviceId) ||
                !inv.RenderDevices.Any(d => d.Id == _settings.MonitorDeviceId))
            {
                var monitor = inv.RenderDevices.FirstOrDefault(d =>
                    !d.IsVirtual &&
                    !string.Equals(d.Id, _settings.TargetVirtualRenderId, StringComparison.OrdinalIgnoreCase));
                if (monitor is not null)
                {
                    _settings.MonitorDeviceId = monitor.Id;
                    changed = true;
                }
            }

            if (changed)
            {
                _configStore.SaveSettings(_settings);
            }
        }
    }

    private void OnDevicesChanged()
    {
        AutoResolveInitialDevices();
        _audioEngine.ReconfigureDevices();
        SyncTrayState();
        _windowHost.EmitBridgeEvent("devicesChanged", _deviceService.GetInventory());
    }

    private async Task EmitGsvStatusAsync()
    {
        try
        {
            _windowHost.EmitBridgeEvent("gsvStatus", await _tts.Neural.Gsv.GetStatusAsync());
        }
        catch
        {
            // A status push; the page asks again when it needs to.
        }
    }

    private object GetCustomTtsState() => new
    {
        models = _tts.Neural.GetCustomModels(),
        import = _tts.Neural.GetImportState()
    };

    private async Task<string> SpeakAsync(string text, string? voiceId, int rate, int pitch, int volume, bool preview)
    {
        var audio = await _tts.SynthesizeAsync(text, voiceId, rate, pitch, volume);
        var clip = new SoundClip
        {
            // One id per phrase, so "stop this sound" and the now-playing name work like any sound.
            Id = "tts-" + Path.GetFileNameWithoutExtension(audio.Path),
            Name = text.Length > 40 ? text[..40] + "…" : text,
            FilePath = audio.Path,
            Color = NeutralClipColor,
            PlayMode = PlayMode.Overlap,
            PitchSemitones = audio.PitchSemitones,
            GainDb = audio.GainDb
        };
        return _audioEngine.PlayClip(clip, preview, noTransition: true);
    }

    private void RememberTtsPhrase(string text)
    {
        text = text.Trim();
        if (text.Length == 0) return;
        MutateSettings(s => s.TtsRecent = [text, .. s.TtsRecent.Where(t => t != text).Take(11)]);
    }

    private static string SafeClipFileName(string text)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(text.Select(ch => invalid.Contains(ch) || char.IsControl(ch) ? '_' : ch).ToArray()).Trim(' ', '.');
        if (cleaned.Length > 30) cleaned = cleaned[..30];
        return cleaned.Length == 0 ? "tts" : cleaned;
    }

    private void OnHotkeyDown(string combo)
    {
        AppSettings settings;
        List<SoundClip> matchingClips;
        Category? categoryHit;
        lock (_stateLock)
        {
            settings = _settings;
            matchingClips = _library.Clips
                .Where(c => string.Equals(c.Hotkey, combo, StringComparison.OrdinalIgnoreCase))
                .Select(c => c.Clone())
                .ToList();
            categoryHit = _library.Categories.FirstOrDefault(c => string.Equals(c.Hotkey, combo, StringComparison.OrdinalIgnoreCase));
        }

        if (string.Equals(settings.StopAllHotkey, combo, StringComparison.OrdinalIgnoreCase))
        {
            StopAllSounds();
            NotifyHotkeyFeedback("已停止全部音效", "Stopped all sounds", MonitorCue.StopAll, "warning");
            return;
        }
        if (string.Equals(settings.TtsHotkey, combo, StringComparison.OrdinalIgnoreCase))
        {
            _windowHost.RunOnUiThread(() =>
            {
                _windowHost.ShowForTyping();
                _windowHost.EmitBridgeEvent("ttsFocus", null);
            });
            return;
        }
        if (string.Equals(settings.PlayRandomHotkey, combo, StringComparison.OrdinalIgnoreCase))
        {
            PlayRandomFromActiveCategory();
            return;
        }
        if (string.Equals(settings.NextCategoryHotkey, combo, StringComparison.OrdinalIgnoreCase))
        {
            StepCategory(+1);
            return;
        }
        if (string.Equals(settings.PreviousCategoryHotkey, combo, StringComparison.OrdinalIgnoreCase))
        {
            StepCategory(-1);
            return;
        }
        var sceneHit = settings.Scenes.FirstOrDefault(sc =>
            !string.IsNullOrEmpty(sc.Hotkey) && string.Equals(sc.Hotkey, combo, StringComparison.OrdinalIgnoreCase));
        if (sceneHit is not null)
        {
            if (TryApplyScene(sceneHit.Id))
            {
                NotifyHotkeyFeedback($"场景：{sceneHit.Name}", $"Scene: {sceneHit.Name}", MonitorCue.PageSwitch, "accent");
            }
            return;
        }
        if (categoryHit is not null)
        {
            SetActiveCategory(categoryHit.Id, "hotkey");
            return;
        }

        // Pages: the current category's sounds win; a key not used on this page still works everywhere.
        if (settings.ScopeHotkeysToCategory)
        {
            var onPage = matchingClips.Where(c => c.CategoryId == settings.HotkeyCategoryId).ToList();
            if (onPage.Count > 0) matchingClips = onPage;
        }
        if (settings.MicInputMode == MicInputMode.PushToTalk &&
            MatchesPushToTalkHotkey(settings.MicPushToTalkHotkey, combo))
        {
            ActivatePushToTalk(settings.MicPushToTalkHotkey, combo);
            return;
        }
        if (string.Equals(settings.ToggleMicMuteHotkey, combo, StringComparison.OrdinalIgnoreCase))
        {
            ToggleMicMute();
            bool muted = CurrentSettings.MicMuted;
            NotifyHotkeyFeedback(
                muted ? "麦克风已静音" : "麦克风已开启",
                muted ? "Mic muted" : "Mic on",
                muted ? MonitorCue.ToggleOff : MonitorCue.ToggleOn,
                muted ? "danger" : "success");
            return;
        }
        if (string.Equals(settings.ToggleSoundboardMuteHotkey, combo, StringComparison.OrdinalIgnoreCase))
        {
            ToggleSoundboardMute();
            bool muted = CurrentSettings.SoundboardMuted;
            NotifyHotkeyFeedback(
                muted ? "音效已静音" : "音效已开启",
                muted ? "Sounds muted" : "Sounds on",
                muted ? MonitorCue.ToggleOff : MonitorCue.ToggleOn,
                muted ? "danger" : "success");
            return;
        }

        if (matchingClips.Count > 1 && settings.RandomizeSharedHotkeys)
        {
            var picked = _randomPool.Pick($"hk:{combo.ToLowerInvariant()}", matchingClips);
            if (picked is not null)
            {
                matchingClips = [picked];
            }
        }

        foreach (var clip in matchingClips)
        {
            try
            {
                var voiceId = _audioEngine.PlayClip(clip, localPreviewOnly: false);
                if (!string.IsNullOrEmpty(voiceId)) CountPlay(clip.Id);
            }
            catch
            {
                // Ignore missing file during hotkey trigger
            }
        }
    }

    private void OnHotkeyUp(string combo)
    {
        var s = CurrentSettings;
        if (s.MicInputMode == MicInputMode.PushToTalk &&
            MatchesPushToTalkHotkey(s.MicPushToTalkHotkey, combo))
        {
            DeactivatePushToTalk(s.MicPushToTalkHotkey, combo);
        }

        List<string> holdClipIds;
        lock (_stateLock)
        {
            holdClipIds = _library.Clips
                .Where(c => c.PlayMode == PlayMode.Hold &&
                            string.Equals(c.Hotkey, combo, StringComparison.OrdinalIgnoreCase))
                .Select(c => c.Id)
                .ToList();
        }

        foreach (var id in holdClipIds)
        {
            _audioEngine.ReleaseHoldClip(id);
        }
    }

    internal static bool MatchesPushToTalkHotkey(string? configuredHotkey, string? incomingCombo)
    {
        if (string.IsNullOrWhiteSpace(configuredHotkey) || string.IsNullOrWhiteSpace(incomingCombo))
            return false;

        string target = configuredHotkey.Trim();
        string combo = incomingCombo.Trim();
        if (target.Contains('+'))
            return string.Equals(target, combo, StringComparison.OrdinalIgnoreCase);

        int plus = combo.LastIndexOf('+');
        string baseKey = plus >= 0 ? combo[(plus + 1)..] : combo;
        return string.Equals(target, baseKey, StringComparison.OrdinalIgnoreCase);
    }

    private static string PttTrackKey(string configuredHotkey, string combo)
    {
        if (configuredHotkey.Contains('+')) return combo.Trim();
        int plus = combo.LastIndexOf('+');
        return (plus >= 0 ? combo[(plus + 1)..] : combo).Trim();
    }

    private void ActivatePushToTalk(string configuredHotkey, string combo)
    {
        bool emit;
        lock (_pttLock)
        {
            _pttReleaseTimer?.Dispose();
            _pttReleaseTimer = null;
            _pttHeldKeys.Add(PttTrackKey(configuredHotkey, combo));
            _pttWatchdogTimer ??= new System.Threading.Timer(_ => PollPushToTalkStuckKeys(), null, 250, 250);
            emit = !_audioEngine.IsPushToTalkActive;
            _audioEngine.SetPushToTalkActive(true);
        }
        if (emit)
        {
            _windowHost.EmitBridgeEvent("pttState", new { active = true });
            if (CurrentSettings.MicPushToTalkCueEnabled)
            {
                _audioEngine.PlayMonitorCue(MonitorCue.PttOn);
            }
        }
    }

    private void DeactivatePushToTalk(string configuredHotkey, string combo)
    {
        bool immediate = false;
        lock (_pttLock)
        {
            _pttHeldKeys.Remove(PttTrackKey(configuredHotkey, combo));
            if (_pttHeldKeys.Count > 0) return;

            _pttWatchdogTimer?.Dispose();
            _pttWatchdogTimer = null;

            int releaseMs = Math.Clamp(CurrentSettings.MicPushToTalkReleaseMs, 0, 1000);
            if (releaseMs <= 0)
            {
                immediate = SetPttInactiveLocked();
            }
            else
            {
                _pttReleaseTimer?.Dispose();
                _pttReleaseTimer = new System.Threading.Timer(_ => OnPttReleaseElapsed(), null, releaseMs, Timeout.Infinite);
            }
        }
        if (immediate)
        {
            _windowHost.EmitBridgeEvent("pttState", new { active = false });
            if (CurrentSettings.MicPushToTalkCueEnabled)
            {
                _audioEngine.PlayMonitorCue(MonitorCue.PttOff);
            }
        }
    }

    private void PollPushToTalkStuckKeys()
    {
        List<string> stale;
        lock (_pttLock)
        {
            if (_pttHeldKeys.Count == 0)
            {
                _pttWatchdogTimer?.Dispose();
                _pttWatchdogTimer = null;
                return;
            }
            stale = _pttHeldKeys.Where(k => !_hotkeyService.IsKeyNamePhysicallyDown(k)).ToList();
        }
        if (stale.Count == 0) return;

        _hotkeyService.ClearStalePressedKeys();
        string configured = CurrentSettings.MicPushToTalkHotkey;
        foreach (var key in stale)
        {
            DeactivatePushToTalk(configured, key);
        }
    }

    private void OnPttReleaseElapsed()
    {
        try
        {
            bool emit;
            lock (_pttLock)
            {
                if (_pttHeldKeys.Count > 0) return;
                _pttReleaseTimer?.Dispose();
                _pttReleaseTimer = null;
                emit = SetPttInactiveLocked();
            }
            if (emit)
            {
                _windowHost.EmitBridgeEvent("pttState", new { active = false });
                if (CurrentSettings.MicPushToTalkCueEnabled)
                {
                    _audioEngine.PlayMonitorCue(MonitorCue.PttOff);
                }
            }
        }
        catch
        {
            // Never let a background timer callback crash the process.
        }
    }

    private void NotifyHotkeyFeedback(string zhText, string enText, MonitorCue? cue, string accent = "accent")
    {
        var s = CurrentSettings;
        if (cue.HasValue && s.HotkeyCueEnabled)
        {
            _audioEngine.PlayMonitorCue(cue.Value);
        }
        if (s.HotkeyOverlayEnabled)
        {
            bool isEn = s.Language.StartsWith("en", StringComparison.OrdinalIgnoreCase);
            _windowHost.ShowHotkeyOverlay(isEn ? enText : zhText, accent);
        }
    }

    private void PlayRandomFromActiveCategory()
    {
        var s = CurrentSettings;
        List<SoundClip> pool;
        string catId = s.HotkeyCategoryId;
        lock (_stateLock)
        {
            pool = _library.Clips
                .Where(c => c.CategoryId == catId)
                .Select(c => c.Clone())
                .ToList();
            if (pool.Count == 0)
            {
                catId = "all";
                pool = _library.Clips.Select(c => c.Clone()).ToList();
            }
        }
        var picked = _randomPool.Pick($"cat:{catId}", pool);
        if (picked is null) return;
        try
        {
            var voiceId = _audioEngine.PlayClip(picked, localPreviewOnly: false);
            if (!string.IsNullOrEmpty(voiceId)) CountPlay(picked.Id);
            NotifyHotkeyFeedback($"随机：{picked.Name}", $"Random: {picked.Name}", cue: null, accent: "accent");
        }
        catch
        {
            // Ignore missing file during hotkey trigger
        }
    }

    private void ResetPushToTalk()
    {
        bool emit;
        lock (_pttLock)
        {
            _pttReleaseTimer?.Dispose();
            _pttReleaseTimer = null;
            _pttWatchdogTimer?.Dispose();
            _pttWatchdogTimer = null;
            _pttHeldKeys.Clear();
            emit = SetPttInactiveLocked();
        }
        if (emit) _windowHost.EmitBridgeEvent("pttState", new { active = false });
    }

    private bool SetPttInactiveLocked()
    {
        bool wasActive = _audioEngine.IsPushToTalkActive;
        _audioEngine.SetPushToTalkActive(false);
        return wasActive;
    }

    private void SyncTrayState()
    {
        var inv = _deviceService.GetInventory();
        var s = CurrentSettings;
        bool isEn = s.Language.StartsWith("en", StringComparison.OrdinalIgnoreCase);
        var vMic = inv.CaptureDevices.FirstOrDefault(d => d.Id == s.TargetVirtualMicId)?.FriendlyName
                   ?? (isEn ? "No virtual mic" : "未配置虚拟麦克风");
        _windowHost.UpdateTrayStatus(vMic, s.MicMuted, s.SoundboardMuted, isEn);
    }

    private async Task<string?> PickFolderAsync(string description, string? initialDirectory)
    {
        var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _windowHost.RunOnUiThread(() =>
        {
            using var dlg = new FolderBrowserDialog
            {
                Description = description,
                UseDescriptionForTitle = true,
                ShowNewFolderButton = true,
            };
            if (initialDirectory is not null && Directory.Exists(initialDirectory)) dlg.InitialDirectory = initialDirectory;
            tcs.SetResult(dlg.ShowDialog() == DialogResult.OK ? dlg.SelectedPath : null);
        });
        return await tcs.Task;
    }

    /// <summary>
    /// Moves or switches the library. Playback stops first (open files can't be moved) and pending edits are saved
    /// so nothing written in the last moments is lost or lands in the old folder.
    /// </summary>
    private async Task<object> ReplaceLibraryAsync(Func<LibraryData, LibraryData> replace)
    {
        _playlist.Stop(stopAudio: false);
        _audioEngine.StopAllImmediate();
        FlushPendingSaves();
        bool resetHotkeyCat = false;
        string fallbackCatId = "default";
        await Task.Run(() =>
        {
            lock (_stateLock)
            {
                _library = replace(_library);
                if (!_library.Categories.Any(c => c.Id == _settings.HotkeyCategoryId))
                {
                    resetHotkeyCat = true;
                    fallbackCatId = _library.Categories.FirstOrDefault()?.Id ?? "default";
                }
            }
        });
        if (resetHotkeyCat)
        {
            MutateSettings(st => st.HotkeyCategoryId = fallbackCatId);
        }
        SyncMouseHotkeyCapture();
        WarmClipCache();
        _windowHost.EmitBridgeEvent("libraryUpdated", GetLibrarySnapshot());
        return new { changed = true, info = _configStore.GetLibraryInfo(GetLibrarySnapshot()) };
    }

    private LibraryData GetLibrarySnapshot()
    {
        lock (_stateLock)
        {
            return new LibraryData
            {
                Categories = [.. _library.Categories],
                Clips = [.. _library.Clips]
            };
        }
    }


    private static string GetRequiredString(JsonElement? p, string prop)
    {
        if (p is null || !p.Value.TryGetProperty(prop, out var el) || el.ValueKind != JsonValueKind.String)
            throw new ArgumentException(BackendText.L($"缺少参数：{prop}", $"Missing parameter: {prop}"));
        return el.GetString() ?? throw new ArgumentException(BackendText.L($"参数为空：{prop}", $"Empty parameter: {prop}"));
    }

    private static string? GetOptionalString(JsonElement? p, string prop)
    {
        if (p is null || !p.Value.TryGetProperty(prop, out var el) || el.ValueKind == JsonValueKind.Null)
            return null;
        return el.GetString();
    }

    private static T DeserializeRequired<T>(JsonElement? p, string prop)
    {
        if (p is null || !p.Value.TryGetProperty(prop, out var el))
            throw new ArgumentException(BackendText.L($"缺少参数：{prop}", $"Missing parameter: {prop}"));
        return el.Deserialize<T>(JsonOptions) ?? throw new ArgumentException(BackendText.L($"无法解析参数：{prop}", $"Invalid parameter: {prop}"));
    }

    internal static Uri ValidateExternalHttpUrl(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException(BackendText.L("仅支持打开 http 或 https 链接。", "Only http and https URLs are supported."));
        }
        return uri;
    }
}
