using System.Collections.Concurrent;
using System.Text.Json;
using System.Windows.Forms;
using VoxDeck.App.Audio;
using VoxDeck.App.Models;
using VoxDeck.App.SystemIntegration;

namespace VoxDeck.App.Bridge;

public interface IWindowHost
{
    void MinimizeWindow();
    void ToggleMaximizeWindow();
    void RequestCloseWindow();
    void MinimizeToTray();
    void ExitApplication();
    void StartWindowDrag();
    void StartWindowResizeTop();
    void RunOnUiThread(Action action);
    void EmitBridgeEvent(string eventName, object? payload);
    void UpdateTrayStatus(string virtualMicName, bool micMuted, bool soundboardMuted);
    void OpenBrowser(string? url = null);
    void CloseBrowser();
    void SetBrowserViewport(BrowserViewport viewport);
    void NavigateBrowser(string input);
    void RunBrowserCommand(string command, bool? flag);
    BrowserState GetBrowserState();
    UpdateState GetUpdateState();
    void CheckForUpdates();
    void ApplyUpdateAndRestart();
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
    private readonly LoopbackVerifier _loopbackVerifier;
    private readonly IWindowHost _windowHost;

    private AppSettings _settings;
    private LibraryData _library;
    private readonly object _stateLock = new();
    private CancellationTokenSource? _driverInstallCts;
    private System.Threading.Timer? _saveSettingsDebounce;
    private volatile bool _settingsDirty;
    private System.Threading.Timer? _saveLibraryDebounce;
    private volatile bool _libraryDirty;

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
        _loopbackVerifier = loopbackVerifier;
        _windowHost = windowHost;

        _settings = _configStore.LoadSettings();
        _library = _configStore.LoadLibrary();

        AutoResolveInitialDevices();
        _audioEngine.ApplySettings(_settings);
        SyncTrayState();

        _deviceService.DevicesChanged += OnDevicesChanged;
        _audioEngine.MetersUpdated += m => _windowHost.EmitBridgeEvent("meters", m);
        _audioEngine.PlaybackStateUpdated += v => _windowHost.EmitBridgeEvent("playbackState", v);
        _hotkeyService.HotkeyDown += OnHotkeyDown;
        _hotkeyService.HotkeyUp += OnHotkeyUp;
        _hotkeyService.HotkeyRecorded += combo => _windowHost.EmitBridgeEvent("hotkeyRecorded", new { hotkey = combo });

        WarmClipCache();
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

    public void StopAllSounds() => _audioEngine.StopAll();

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

    public void ImportFilesOnUiThread(IEnumerable<string> paths)
    {
        _ = Task.Run(async () =>
        {
            var imported = await ImportPathsAsync(paths, "default");
            if (imported.Count > 0)
            {
                _windowHost.EmitBridgeEvent("libraryUpdated", GetLibrarySnapshot());
            }
        });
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
                    return new InitialAppState
                    {
                        Settings = _settings,
                        Categories = [.. _library.Categories],
                        Clips = [.. _library.Clips],
                        Devices = inv,
                        ActiveVoices = _audioEngine.GetActiveVoices(),
                        FfmpegAvailable = AudioClipDecoder.FindFfmpegPath() is not null,
                        DataDirectory = _configStore.DataDirectory,
                        AppVersion = _windowHost.GetUpdateState().CurrentVersion,
                        Browser = _windowHost.GetBrowserState(),
                        Update = _windowHost.GetUpdateState()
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
                        Message = "请先选择或安装一个虚拟麦克风设备。"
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
                var tcs = new TaskCompletionSource<string?>();
                _windowHost.RunOnUiThread(() =>
                {
                    using var dlg = new OpenFileDialog
                    {
                        Title = "选择 VB-Audio Virtual Cable 驱动安装包 (.zip)",
                        Filter = "ZIP 压缩包 (*.zip)|*.zip"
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

            case "clips.importDialog":
            {
                var categoryId = GetOptionalString(p, "categoryId") ?? "default";
                var tcs = new TaskCompletionSource<string[]?>();
                _windowHost.RunOnUiThread(() =>
                {
                    using var dlg = new OpenFileDialog
                    {
                        Title = "导入音频文件",
                        Multiselect = true,
                        Filter = "音频文件 (*.wav;*.mp3;*.ogg;*.flac;*.m4a;*.aac;*.wma;*.opus;*.webm;*.mp4)|*.wav;*.mp3;*.ogg;*.flac;*.m4a;*.aac;*.wma;*.opus;*.webm;*.mp4|所有文件 (*.*)|*.*"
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
                        Color = spec.Color,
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
                    if (idx < 0) throw new KeyNotFoundException("找不到指定的音效片段。");
                    _library.Clips[idx] = incoming;
                    saved = incoming;
                    _configStore.SaveLibrary(_library);
                }
                _audioEngine.RefreshLiveClipParameters(saved);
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
                return true;
            }

            case "clips.duplicate":
            {
                var clipId = GetRequiredString(p, "clipId");
                SoundClip copy;
                lock (_stateLock)
                {
                    var src = _library.Clips.FirstOrDefault(c => c.Id == clipId)
                              ?? throw new KeyNotFoundException("找不到指定的音效片段。");
                    copy = src.Clone();
                    copy.Id = Guid.NewGuid().ToString("N");
                    copy.Name = $"{src.Name} (副本)";
                    copy.Hotkey = string.Empty;
                    copy.CreatedAtUtc = DateTime.UtcNow;
                    copy.PlayCount = 0;
                    _library.Clips.Add(copy);
                    _configStore.SaveLibrary(_library);
                }
                return copy;
            }

            case "clips.normalize":
            {
                var clipId = GetRequiredString(p, "clipId");
                SoundClip? clip;
                float targetDb;
                lock (_stateLock)
                {
                    clip = _library.Clips.FirstOrDefault(c => c.Id == clipId)
                           ?? throw new KeyNotFoundException("找不到指定的音效片段。");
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
                List<SoundClip> snapshot;
                float targetDb;
                lock (_stateLock)
                {
                    snapshot = _library.Clips.Select(c => c.Clone()).ToList();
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
                return new { count = updatedClips.Count, clips = libSnapshot.Clips };
            }

            case "clips.getWaveform":
            {
                var clipId = GetRequiredString(p, "clipId");
                SoundClip? clip;
                lock (_stateLock)
                {
                    clip = _library.Clips.FirstOrDefault(c => c.Id == clipId)
                           ?? throw new KeyNotFoundException("找不到指定的音效片段。");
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
                var color = GetOptionalString(p, "color") ?? "#6366F1";
                var cat = new Category
                {
                    Name = name,
                    Color = color
                };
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
                if (cat.Name.Length == 0) throw new ArgumentException("分类名称不能为空。");
                lock (_stateLock)
                {
                    var idx = _library.Categories.FindIndex(c => c.Id == cat.Id);
                    if (idx < 0) throw new KeyNotFoundException("找不到分类。");
                    _library.Categories[idx] = cat;
                    _configStore.SaveLibrary(_library);
                }
                return cat;
            }

            case "categories.delete":
            {
                var catId = GetRequiredString(p, "categoryId");
                if (catId == "default") throw new InvalidOperationException("默认分类不可删除。");
                lock (_stateLock)
                {
                    _library.Categories.RemoveAll(c => c.Id == catId);
                    foreach (var clip in _library.Clips.Where(c => c.CategoryId == catId))
                    {
                        clip.CategoryId = "default";
                    }
                    _configStore.SaveLibrary(_library);
                }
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
                           ?? throw new KeyNotFoundException("找不到音效片段。");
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
                _audioEngine.StopClip(id);
                return true;
            }

            case "playback.stopAll":
                _audioEngine.StopAll();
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
                lock (_stateLock)
                {
                    startupChanged = _settings.LaunchOnStartup != incoming.LaunchOnStartup;
                    trayRelevantChanged =
                        !string.Equals(_settings.TargetVirtualMicId, incoming.TargetVirtualMicId, StringComparison.OrdinalIgnoreCase) ||
                        _settings.MicMuted != incoming.MicMuted ||
                        _settings.SoundboardMuted != incoming.SoundboardMuted;
                    // Only the native browser writes the last URL; the page's copy may be stale.
                    incoming.BrowserLastUrl = _settings.BrowserLastUrl;
                    _settings = incoming;
                }
                ScheduleSettingsSave();
                if (startupChanged)
                {
                    StartupManager.SetStartupEnabled(incoming.LaunchOnStartup);
                }
                _audioEngine.ApplySettings(incoming);
                if (trayRelevantChanged)
                {
                    SyncTrayState();
                }
                return incoming;
            }

            case "hotkeys.startRecord":
                _hotkeyService.StartRecording();
                return true;

            case "hotkeys.cancelRecord":
                _hotkeyService.CancelRecording();
                return true;

            case "backup.exportDialog":
            {
                bool includeAudio = p?.TryGetProperty("includeAudio", out var inc) != true || inc.GetBoolean();
                var tcs = new TaskCompletionSource<string?>();
                _windowHost.RunOnUiThread(() =>
                {
                    using var dlg = new SaveFileDialog
                    {
                        Title = "导出 VoxDeck 配置与音效库备份",
                        Filter = "VoxDeck 备份文件 (*.zip)|*.zip",
                        FileName = $"VoxDeck-Backup-{DateTime.Now:yyyyMMdd}.zip"
                    };
                    tcs.SetResult(dlg.ShowDialog() == DialogResult.OK ? dlg.FileName : null);
                });
                var path = await tcs.Task;
                if (string.IsNullOrWhiteSpace(path)) return new { exported = false };
                _configStore.ExportBackupZip(path, includeAudio);
                return new { exported = true, path };
            }

            case "backup.importDialog":
            {
                var tcs = new TaskCompletionSource<string?>();
                _windowHost.RunOnUiThread(() =>
                {
                    using var dlg = new OpenFileDialog
                    {
                        Title = "导入 VoxDeck 备份文件",
                        Filter = "VoxDeck 备份文件 (*.zip)|*.zip"
                    };
                    tcs.SetResult(dlg.ShowDialog() == DialogResult.OK ? dlg.FileName : null);
                });
                var path = await tcs.Task;
                if (string.IsNullOrWhiteSpace(path)) return new { imported = false };
                var (settings, library) = _configStore.ImportBackupZip(path);
                lock (_stateLock)
                {
                    _settings = settings;
                    _library = library;
                }
                AutoResolveInitialDevices();
                _audioEngine.ApplySettings(CurrentSettings);
                SyncTrayState();
                _windowHost.EmitBridgeEvent("settingsUpdated", CurrentSettings);
                _windowHost.EmitBridgeEvent("libraryUpdated", GetLibrarySnapshot());
                return new { imported = true };
            }

            default:
                throw new NotSupportedException($"未知的 RPC 方法: {method}");
        }
    }

    private const string NeutralClipColor = "#8E9AAF";

    private async Task<List<SoundClip>> ImportPathsAsync(IEnumerable<string> paths, string categoryId)
    {
        // New sounds take their category's color, so color means "which group" instead of a rainbow
        // that changes with every import. Users can still recolor a sound in its editor.
        string clipColor;
        lock (_stateLock)
        {
            clipColor = _library.Categories.FirstOrDefault(c => c.Id == categoryId)?.Color ?? NeutralClipColor;
        }
        var imported = new List<SoundClip>();
        var current = CurrentSettings;
        bool copyFiles = current.CopyFilesToLibrary;
        bool autoNormalize = current.AutoNormalizeOnImport;
        float normalizeTargetDb = current.NormalizeTargetDb;

        foreach (var rawPath in paths)
        {
            if (string.IsNullOrWhiteSpace(rawPath) || !File.Exists(rawPath)) continue;
            if (!AudioClipDecoder.IsSupportedExtension(rawPath)) continue;

            string finalPath = copyFiles ? _configStore.CopyFileToLibrary(rawPath) : rawPath;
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

        if (imported.Count > 0)
        {
            lock (_stateLock)
            {
                _library.Clips.AddRange(imported);
                _configStore.SaveLibrary(_library);
            }
        }
        return imported;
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

    private void OnHotkeyDown(string combo)
    {
        AppSettings settings;
        List<SoundClip> matchingClips;
        lock (_stateLock)
        {
            settings = _settings;
            matchingClips = _library.Clips
                .Where(c => string.Equals(c.Hotkey, combo, StringComparison.OrdinalIgnoreCase))
                .Select(c => c.Clone())
                .ToList();
        }

        if (string.Equals(settings.StopAllHotkey, combo, StringComparison.OrdinalIgnoreCase))
        {
            _audioEngine.StopAll();
            return;
        }
        if (string.Equals(settings.ToggleMicMuteHotkey, combo, StringComparison.OrdinalIgnoreCase))
        {
            ToggleMicMute();
            return;
        }
        if (string.Equals(settings.ToggleSoundboardMuteHotkey, combo, StringComparison.OrdinalIgnoreCase))
        {
            ToggleSoundboardMute();
            return;
        }

        foreach (var clip in matchingClips)
        {
            try
            {
                var voiceId = _audioEngine.PlayClip(clip, localPreviewOnly: false);
                if (!string.IsNullOrEmpty(voiceId))
                {
                    lock (_stateLock)
                    {
                        var orig = _library.Clips.FirstOrDefault(c => c.Id == clip.Id);
                        if (orig is not null) orig.PlayCount++;
                    }
                    ScheduleLibrarySave();
                }
            }
            catch
            {
                // Ignore missing file during hotkey trigger
            }
        }
    }

    private void OnHotkeyUp(string combo)
    {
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

    private void SyncTrayState()
    {
        var inv = _deviceService.GetInventory();
        var s = CurrentSettings;
        var vMic = inv.CaptureDevices.FirstOrDefault(d => d.Id == s.TargetVirtualMicId)?.FriendlyName ?? "未配置虚拟麦克风";
        _windowHost.UpdateTrayStatus(vMic, s.MicMuted, s.SoundboardMuted);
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
            throw new ArgumentException($"缺少参数: {prop}");
        return el.GetString() ?? throw new ArgumentException($"参数为空: {prop}");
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
            throw new ArgumentException($"缺少参数: {prop}");
        return el.Deserialize<T>(JsonOptions) ?? throw new ArgumentException($"无法解析参数: {prop}");
    }
}
