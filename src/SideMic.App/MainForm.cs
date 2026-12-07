using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using SideMic.App.Audio;
using SideMic.App.Bridge;
using SideMic.App.Models;
using SideMic.App.SystemIntegration;

namespace SideMic.App;

public sealed class MainForm : Form, IWindowHost
{
    private const int WM_NCLBUTTONDOWN = 0x00A1;
    private const int HTCAPTION = 0x02;
    private const int WM_SIZE = 0x0005;
    private const int SIZE_RESTORED = 0;
    private const int SIZE_MAXIMIZED = 2;
    private const int WM_NCCALCSIZE = 0x0083;
    private const int HTTOP = 12;
    private const int SM_CYFRAME = 33;
    private const int SM_CXPADDEDBORDER = 92;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_FRAMECHANGED = 0x0020;
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1 = 19;
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const string VirtualOrigin = "https://app.sidemic.local/";

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetricsForDpi(int nIndex, uint dpi);

    [DllImport("user32.dll")]
    private static extern bool IsZoomed(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr hWndInsertAfter,
        int X,
        int Y,
        int cx,
        int cy,
        uint uFlags);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);

    /// <summary>The window that had focus when the TTS hotkey brought us up (usually the game).</summary>
    private IntPtr _focusBeforeTyping;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    private static readonly JsonSerializerOptions BridgeJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static readonly Dictionary<string, string> EmbeddedAssets = BuildEmbeddedAssetMap();

    private readonly string? _devUrl;
    private readonly string _dataDirectory;
    private readonly string _userDataDir;
    private readonly WebView2 _webView = new() { Dock = DockStyle.Fill };
    private readonly NotifyIcon _trayIcon;
    private readonly ToolStripMenuItem _trayOpenItem;
    private readonly ToolStripMenuItem _trayBrowserItem;
    private readonly ToolStripMenuItem _trayStopAllItem;
    private readonly ToolStripMenuItem _trayMuteMicItem;
    private readonly ToolStripMenuItem _trayMuteSbItem;
    private readonly ToolStripMenuItem _trayExitItem;
    private readonly Icon _appIcon;

    private AudioDeviceService? _deviceService;
    private AudioClipDecoder? _decoder;
    private AudioEngine? _audioEngine;
    private GlobalHotkeyService? _hotkeyService;
    private WebBridgeHandler? _bridge;
    private EmbeddedBrowser? _browser;
    private HotkeyOverlayForm? _hotkeyOverlay;
    private readonly UpdateService _updates;
    private readonly System.Windows.Forms.Timer _updateTimer = new() { Interval = 6 * 60 * 60 * 1000 };
    private readonly System.Windows.Forms.Timer _suspendTimer = new() { Interval = 10_000 };
    private readonly Dictionary<string, string> _pendingWakeEvents = new(StringComparer.Ordinal);
    private bool _updateCheckScheduled;
    private Task? _backendInitTask;
    private bool _reallyExiting;
    private bool _trayHintShown;
    private volatile bool _webReady;
    private bool _webInitStarted;
    private bool _webSuspended;
    private bool _suspendInFlight;
    private bool _dirtyWhileSuspended;
    private bool _lastNcCalcZoomed;
    private bool _darkTheme = true;

    private bool IsEffectivelyVisible => Visible && WindowState != FormWindowState.Minimized;

    public MainForm(string? devUrl, bool startMinimized, string dataDirectory)
    {
        _devUrl = devUrl;
        _dataDirectory = dataDirectory;
        _userDataDir = Path.Combine(dataDirectory, "webview2");
        _appIcon = IconGenerator.LoadAppIcon();
        _updates = new UpdateService(state => EmitBridgeEvent("updateState", state));
        _updateTimer.Tick += (_, _) => CheckForUpdates();
        _suspendTimer.Tick += async (_, _) => await TrySuspendWebViewAsync();

        Text = "SideMic";
        Icon = _appIcon;
        // A real sizable frame (caption stripped in WM_NCCALCSIZE) gives native edge resizing,
        // Aero Snap and the system shadow. A borderless form can't be resized because the
        // WebView2 child covers every pixel, so the form never sees edge hit-tests.
        FormBorderStyle = FormBorderStyle.Sizable;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(13, 15, 18);
        DoubleBuffered = true;
        ApplyDpiAwareSizing(initial: true);
        DpiChanged += (_, _) => ApplyDpiAwareSizing(initial: false);

        Controls.Add(_webView);

        bool isEn = !System.Globalization.CultureInfo.CurrentUICulture.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
        var trayMenu = new ContextMenuStrip();
        _trayOpenItem = new ToolStripMenuItem(isEn ? "Open SideMic" : "打开 SideMic", null, (_, _) => RestoreFromTray());
        _trayBrowserItem = new ToolStripMenuItem(isEn ? "Open Web Browser" : "打开网页浏览器", null, (_, _) => ShowBrowserFromTray());
        _trayStopAllItem = new ToolStripMenuItem(isEn ? "Stop All" : "全部停止", null, (_, _) => _bridge?.StopAllSounds());
        _trayMuteMicItem = new ToolStripMenuItem(isEn ? "Mute Mic" : "麦克风静音", null, (_, _) => _bridge?.ToggleMicMute());
        _trayMuteSbItem = new ToolStripMenuItem(isEn ? "Mute Sounds" : "音效静音", null, (_, _) => _bridge?.ToggleSoundboardMute());
        _trayExitItem = new ToolStripMenuItem(isEn ? "Exit" : "退出", null, (_, _) => ExitApplication());

        trayMenu.Items.AddRange([_trayOpenItem, _trayBrowserItem, new ToolStripSeparator(), _trayStopAllItem, _trayMuteMicItem, _trayMuteSbItem, new ToolStripSeparator(), _trayExitItem]);

        _trayIcon = new NotifyIcon
        {
            Icon = _appIcon,
            Text = "SideMic",
            Visible = true,
            ContextMenuStrip = trayMenu
        };
        _trayIcon.DoubleClick += (_, _) => RestoreFromTray();
        _trayIcon.BalloonTipClicked += (_, _) => RestoreFromTray();

        if (startMinimized)
        {
            WindowState = FormWindowState.Minimized;
            ShowInTaskbar = false;
        }

        Shown += async (_, _) => await InitializeAsync(startMinimized);
    }

    private async Task InitializeAsync(bool startMinimized)
    {
        // Start audio & device initialization on a background thread so UI/mouse never freeze on launch
        _backendInitTask = Task.Run(() =>
        {
            var configStore = new ConfigStore();
            _deviceService = new AudioDeviceService();
            _decoder = new AudioClipDecoder(configStore.DataDirectory);
            _audioEngine = new AudioEngine(_deviceService, _decoder);
            if (startMinimized)
            {
                _audioEngine.SetWindowVisible(false);
            }

            _hotkeyService = new GlobalHotkeyService();
            _hotkeyService.Install();

            var driverInstaller = new VirtualDriverInstaller(_deviceService);
            var loopbackVerifier = new LoopbackVerifier(_deviceService);

            _bridge = new WebBridgeHandler(
                configStore,
                _deviceService,
                _decoder,
                _audioEngine,
                _hotkeyService,
                driverInstaller,
                loopbackVerifier,
                this);

            RunOnUiThread(() =>
            {
                _audioEngine?.SetWindowVisible(IsEffectivelyVisible);
                ScheduleStartupUpdateCheck();
            });
        });

        if (startMinimized)
        {
            Hide();
            SyncWindowVisibility();
            return;
        }

        await EnsureWebViewInitializedAsync();
    }

    private async Task EnsureWebViewInitializedAsync()
    {
        if (_webInitStarted || IsDisposed) return;
        _webInitStarted = true;

        try
        {
            Directory.CreateDirectory(_userDataDir);
            var env = await CoreWebView2Environment.CreateAsync(userDataFolder: _userDataDir);
            await _webView.EnsureCoreWebView2Async(env);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            bool isZh = System.Globalization.CultureInfo.CurrentUICulture.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
            var msg = isZh
                ? "未检测到 Microsoft Edge WebView2 运行时，SideMic 需要它才能显示界面。\n\n是否立即打开官方下载页面？"
                : "Microsoft Edge WebView2 Runtime is not installed. SideMic requires it to display its interface.\n\nOpen the official download page now?";
            if (MessageBox.Show(msg, "SideMic", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
            {
                try
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                        "https://developer.microsoft.com/microsoft-edge/webview2/#download-section")
                    { UseShellExecute = true });
                }
                catch { }
            }
            ExitApplication();
            return;
        }
        catch (Exception ex) when (ex.Message.Contains("WebView2", StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(ex.Message, "SideMic", MessageBoxButtons.OK, MessageBoxIcon.Error);
            ExitApplication();
            return;
        }

        var core = _webView.CoreWebView2;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
        core.Settings.AreDevToolsEnabled = !string.IsNullOrWhiteSpace(_devUrl);
        // Text size is a setting (Settings › General, Ctrl +/−/0); browser zoom (Ctrl+wheel, pinch) would scale the
        // whole layout and knock the embedded browser out of place.
        core.Settings.IsZoomControlEnabled = false;
        _webView.DefaultBackgroundColor = _darkTheme
            ? Color.FromArgb(13, 15, 18)
            : Color.FromArgb(236, 238, 241);

        core.WebMessageReceived += OnWebMessageReceived;
        core.NewWindowRequested += (_, e) =>
        {
            if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri) &&
                (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            {
                e.Handled = true;
                try
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri.AbsoluteUri)
                    {
                        UseShellExecute = true
                    });
                }
                catch
                {
                }
            }
        };
        core.NavigationCompleted += (_, _) =>
        {
            _webReady = true;
            ScheduleStartupUpdateCheck();
            SyncWindowVisibility();
        };

        if (!string.IsNullOrWhiteSpace(_devUrl))
        {
            core.Navigate(_devUrl);
        }
        else if (HasEmbeddedIndex())
        {
            core.AddWebResourceRequestedFilter($"{VirtualOrigin}*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (s, args) => OnWebResourceRequested(core, args);
            core.Navigate($"{VirtualOrigin}index.html");
        }
        else
        {
            var wwwroot = Path.Combine(AppContext.BaseDirectory, "wwwroot");
            if (!Directory.Exists(wwwroot) || !File.Exists(Path.Combine(wwwroot, "index.html")))
            {
                bool isEn = !System.Globalization.CultureInfo.CurrentUICulture.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
                MessageBox.Show(
                    BackendText.Pick(
                        isEn,
                        "未找到前端界面资源（wwwroot/index.html）。请先运行前端构建脚本。",
                        "The app interface files (wwwroot/index.html) are missing. Build the frontend first."),
                    "SideMic",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                ExitApplication();
                return;
            }
            core.SetVirtualHostNameToFolderMapping(
                "app.sidemic.local",
                wwwroot,
                CoreWebView2HostResourceAccessKind.Allow);
            core.Navigate($"{VirtualOrigin}index.html");
        }
    }

    public static bool HasEmbeddedIndex() => EmbeddedAssets.ContainsKey("wwwroot/index.html");

    private static Dictionary<string, string> BuildEmbeddedAssetMap()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var asm = Assembly.GetExecutingAssembly();
        foreach (var name in asm.GetManifestResourceNames())
        {
            var normalized = name.Replace('\\', '/');
            if (normalized.StartsWith("wwwroot/", StringComparison.OrdinalIgnoreCase))
            {
                map[normalized] = name;
            }
        }
        return map;
    }

    private static void OnWebResourceRequested(CoreWebView2 core, CoreWebView2WebResourceRequestedEventArgs e)
    {
        if (!Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var uri)) return;
        var rel = uri.AbsolutePath.TrimStart('/');
        if (string.IsNullOrEmpty(rel)) rel = "index.html";
        var key = $"wwwroot/{rel}";

        if (!EmbeddedAssets.TryGetValue(key, out var manifestName))
        {
            return;
        }

        var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(manifestName);
        if (stream is null) return;

        var contentType = GetContentType(Path.GetExtension(rel));
        e.Response = core.Environment.CreateWebResourceResponse(
            stream,
            200,
            "OK",
            $"Content-Type: {contentType}\r\nCache-Control: no-cache");
    }

    private static string GetContentType(string ext) => ext.ToLowerInvariant() switch
    {
        ".html" => "text/html; charset=utf-8",
        ".js" or ".mjs" => "application/javascript; charset=utf-8",
        ".css" => "text/css; charset=utf-8",
        ".svg" => "image/svg+xml",
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".webp" => "image/webp",
        ".json" => "application/json; charset=utf-8",
        ".woff2" => "font/woff2",
        ".woff" => "font/woff",
        _ => "application/octet-stream"
    };

    private async void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        _webReady = true;
        if (_backendInitTask is not null && !_backendInitTask.IsCompleted)
        {
            await _backendInitTask;
        }
        if (_bridge is null) return;

        if (e.AdditionalObjects is { Count: > 0 })
        {
            var droppedPaths = new List<string>();
            foreach (var obj in e.AdditionalObjects)
            {
                if (obj is CoreWebView2File file && !string.IsNullOrWhiteSpace(file.Path))
                {
                    droppedPaths.Add(file.Path);
                }
            }
            if (droppedPaths.Count > 0)
            {
                var categoryId = ExtractDropCategoryId(e.WebMessageAsJson);
                _bridge.ImportFilesOnUiThread(droppedPaths, categoryId);
                return;
            }
        }

        var raw = e.WebMessageAsJson;
        if (string.IsNullOrWhiteSpace(raw)) return;

        if (raw.StartsWith('"'))
        {
            raw = JsonSerializer.Deserialize<string>(raw) ?? raw;
        }

        bool isInitialState = IsInitialStateRequest(raw);
        var responseJson = await Task.Run(() => _bridge.HandleMessageAsync(raw));
        RunOnUiThread(() =>
        {
            if (IsDisposed || _webView.CoreWebView2 is null) return;
            _webView.CoreWebView2.PostWebMessageAsJson(responseJson);
            if (isInitialState)
            {
                FlushPendingWakeEvents();
            }
        });
    }

    private static bool IsInitialStateRequest(string raw)
    {
        try
        {
            using var doc = JsonDocument.Parse(raw);
            return doc.RootElement.ValueKind == JsonValueKind.Object &&
                   doc.RootElement.TryGetProperty("method", out var m) &&
                   m.ValueKind == JsonValueKind.String &&
                   string.Equals(m.GetString(), "app.getInitialState", StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    private static string ExtractDropCategoryId(string? rawJson)
    {
        if (string.IsNullOrWhiteSpace(rawJson)) return "default";
        try
        {
            var text = rawJson.StartsWith('"')
                ? JsonSerializer.Deserialize<string>(rawJson) ?? rawJson
                : rawJson;
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                doc.RootElement.TryGetProperty("categoryId", out var catEl) &&
                catEl.ValueKind == JsonValueKind.String)
            {
                var catId = catEl.GetString();
                if (!string.IsNullOrWhiteSpace(catId)) return catId;
            }
        }
        catch
        {
            // Malformed drop payload falls back to default category
        }
        return "default";
    }

    public void RestoreFromTray()
    {
        Show();
        ShowInTaskbar = true;
        if (WindowState == FormWindowState.Minimized)
        {
            WindowState = FormWindowState.Normal;
        }
        Activate();
        SyncWindowVisibility();
    }

    public void MinimizeWindow()
    {
        WindowState = FormWindowState.Minimized;
    }

    // Sizes are in CSS/logical pixels (96 DPI). The form is PerMonitorV2-aware, so raw pixel sizes
    // would shrink the WebView's CSS viewport at 125–200% scaling (1240 px at 150% = 827 CSS px).
    private const int LogicalWidth = 1360;
    private const int LogicalHeight = 860;
    private const int LogicalMinWidth = 960;
    private const int LogicalMinHeight = 600;

    private void ApplyDpiAwareSizing(bool initial)
    {
        // Never read Handle while constructing: that creates the window early at the default 300x300 size,
        // CenterScreen centers that small window, and growing it afterwards pushes it to the bottom-right.
        // CenterScreen itself picks the monitor under the mouse, so size for that one.
        var screen = IsHandleCreated ? Screen.FromHandle(Handle) : Screen.FromPoint(Cursor.Position);
        var workArea = screen.WorkingArea;
        int minW = Math.Min(LogicalToDeviceUnits(LogicalMinWidth), workArea.Width);
        int minH = Math.Min(LogicalToDeviceUnits(LogicalMinHeight), workArea.Height);
        MinimumSize = new Size(minW, minH);

        if (initial)
        {
            int w = Math.Min(LogicalToDeviceUnits(LogicalWidth), (int)(workArea.Width * 0.92));
            int h = Math.Min(LogicalToDeviceUnits(LogicalHeight), (int)(workArea.Height * 0.92));
            Size = new Size(Math.Max(w, minW), Math.Max(h, minH));
        }

    }

    public void ToggleMaximizeWindow()
    {
        bool maximized = IsHandleCreated ? IsZoomed(Handle) : WindowState == FormWindowState.Maximized;
        WindowState = maximized
            ? FormWindowState.Normal
            : FormWindowState.Maximized;
    }

    public void UpdateWindowTheme(string theme)
    {
        _darkTheme = !string.Equals(theme, "light", StringComparison.OrdinalIgnoreCase);
        RunOnUiThread(ApplyWindowChromeTheme);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyWindowChromeTheme();
    }

    private void ApplyWindowChromeTheme()
    {
        if (IsDisposed) return;
        var bg = _darkTheme ? Color.FromArgb(13, 15, 18) : Color.FromArgb(236, 238, 241);
        BackColor = bg;
        if (_webView.CoreWebView2 is not null)
        {
            _webView.DefaultBackgroundColor = bg;
        }
        if (!IsHandleCreated) return;

        int useDark = _darkTheme ? 1 : 0;
        int hr = DwmSetWindowAttribute(Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref useDark, sizeof(int));
        if (hr != 0)
        {
            _ = DwmSetWindowAttribute(Handle, DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1, ref useDark, sizeof(int));
        }
    }

    public void RequestCloseWindow()
    {
        if (_reallyExiting)
        {
            ExitApplication();
            return;
        }

        var behavior = _bridge?.CurrentSettings.CloseBehavior ?? Models.CloseBehavior.Exit;
        if (behavior == Models.CloseBehavior.MinimizeToTray)
        {
            MinimizeToTray();
            return;
        }
        if (behavior == Models.CloseBehavior.Ask && _webReady)
        {
            EmitBridgeEvent("closeRequested", null);
            return;
        }
        ExitApplication();
    }

    public void ShowForTyping()
    {
        var current = GetForegroundWindow();
        if (current != Handle) _focusBeforeTyping = current;
        RestoreFromTray();
        TopMost = true;  // beats a borderless game window to the front
        TopMost = false;
        Activate();
    }

    public void ReturnFocus()
    {
        var target = _focusBeforeTyping;
        _focusBeforeTyping = IntPtr.Zero;
        if (target != IntPtr.Zero && IsWindow(target)) SetForegroundWindow(target);
    }

    public void NotifyIfHidden(string title, string text)
    {
        if (Visible && WindowState != FormWindowState.Minimized) return;
        _trayIcon.ShowBalloonTip(5000, title, text, ToolTipIcon.Info);
    }

    public void ShowHotkeyOverlay(string text, string accent = "accent")
    {
        RunOnUiThread(() =>
        {
            if (IsDisposed) return;
            _hotkeyOverlay ??= new HotkeyOverlayForm();
            var color = accent switch
            {
                "success" => Color.FromArgb(63, 182, 139),
                "danger" => Color.FromArgb(229, 83, 83),
                "warning" => Color.FromArgb(217, 164, 58),
                _ => Color.FromArgb(79, 151, 200)
            };
            _hotkeyOverlay.ShowMessage(text, color);
        });
    }

    public void MinimizeToTray()
    {
        Hide();
        ShowInTaskbar = false;
        SyncWindowVisibility();

        if (!_trayHintShown)
        {
            _trayHintShown = true;
            bool isEn = string.Equals(_bridge?.CurrentSettings.Language, "en-US", StringComparison.OrdinalIgnoreCase);
            _trayIcon.ShowBalloonTip(
                3000,
                "SideMic",
                isEn
                    ? "Minimized to tray. Right-click the tray icon to exit."
                    : "已最小化到托盘，右键图标可退出。",
                ToolTipIcon.Info);
        }
    }

    /// <summary>The caption strip is client area now, so the top-edge resize is started from the page.</summary>
    public void StartWindowResizeTop()
    {
        if (WindowState != FormWindowState.Normal) return;
        ReleaseCapture();
        SendMessage(Handle, WM_NCLBUTTONDOWN, HTTOP, 0);
    }

    public void StartWindowDrag()
    {
        ReleaseCapture();
        SendMessage(Handle, WM_NCLBUTTONDOWN, HTCAPTION, 0);
    }

    public void RunOnUiThread(Action action)
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            try { BeginInvoke(action); } catch { }
        }
        else
        {
            action();
        }
    }

    private static bool IsWakeEvent(string eventName) =>
        eventName is "ttsFocus" or "showView" or "closeRequested";

    private void FlushPendingWakeEvents()
    {
        if (IsDisposed || _webView.CoreWebView2 is null || _pendingWakeEvents.Count == 0) return;
        var items = _pendingWakeEvents.Values.ToArray();
        _pendingWakeEvents.Clear();
        foreach (var json in items)
        {
            _webView.CoreWebView2.PostWebMessageAsJson(json);
        }
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        SyncWindowVisibility();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        SyncWindowVisibility();
    }

    private void SyncWindowVisibility()
    {
        if (IsDisposed) return;
        bool vis = IsEffectivelyVisible;
        _audioEngine?.SetWindowVisible(vis);

        if (vis)
        {
            _suspendTimer.Stop();
            if (_backendInitTask is not null && !_webInitStarted)
            {
                _ = EnsureWebViewInitializedAsync();
            }
            ResumeWebViewIfNeeded();
        }
        else if (_webReady && !_webSuspended && !_suspendInFlight && !_suspendTimer.Enabled)
        {
            _suspendTimer.Start();
        }
    }

    private async Task TrySuspendWebViewAsync()
    {
        _suspendTimer.Stop();
        if (IsDisposed || IsEffectivelyVisible || !_webReady || _webSuspended || _suspendInFlight || _webView.CoreWebView2 is null)
        {
            return;
        }

        _suspendInFlight = true;
        _webView.Visible = false;
        bool suspended = false;
        try
        {
            suspended = await _webView.CoreWebView2.TrySuspendAsync();
        }
        catch
        {
            suspended = false;
        }
        finally
        {
            _suspendInFlight = false;
        }

        if (IsDisposed) return;

        if (IsEffectivelyVisible)
        {
            if (suspended)
            {
                try { _webView.CoreWebView2?.Resume(); } catch { }
            }
            _webView.Visible = true;
            _webSuspended = false;
            FlushPendingWakeEvents();
            if (_dirtyWhileSuspended)
            {
                _dirtyWhileSuspended = false;
                EmitBridgeEvent("stateResync", null);
            }
            return;
        }

        if (suspended)
        {
            _webSuspended = true;
        }
        else
        {
            _webView.Visible = true;
        }
    }

    private void ResumeWebViewIfNeeded()
    {
        _suspendTimer.Stop();
        if (!_webView.Visible)
        {
            _webView.Visible = true;
        }
        if (!_webSuspended || _webView.CoreWebView2 is null)
        {
            return;
        }

        _webSuspended = false;
        try { _webView.CoreWebView2.Resume(); } catch { }
        FlushPendingWakeEvents();
        if (_dirtyWhileSuspended)
        {
            _dirtyWhileSuspended = false;
            EmitBridgeEvent("stateResync", null);
        }
    }

    public void EmitBridgeEvent(string eventName, object? payload)
    {
        if (IsDisposed) return;
        bool wakeEvent = IsWakeEvent(eventName);
        if (!_webReady && !wakeEvent) return;
        var json = JsonSerializer.Serialize(new { @event = eventName, payload }, BridgeJsonOptions);
        RunOnUiThread(() =>
        {
            if (IsDisposed) return;
            if (!_webReady)
            {
                if (wakeEvent) _pendingWakeEvents[eventName] = json;
                return;
            }
            if (_webSuspended)
            {
                if (!string.Equals(eventName, "meters", StringComparison.Ordinal))
                {
                    _dirtyWhileSuspended = true;
                }
                if (wakeEvent) _pendingWakeEvents[eventName] = json;
                return;
            }
            if (_webView.CoreWebView2 is null) return;
            _webView.CoreWebView2.PostWebMessageAsJson(json);
        });
    }

    public void UpdateTrayStatus(string virtualMicName, bool micMuted, bool soundboardMuted, bool isEnglish = false)
    {
        RunOnUiThread(() =>
        {
            if (IsDisposed) return;
            var text = $"SideMic · {virtualMicName}";
            _trayIcon.Text = text.Length > 63 ? text[..63] : text;
            _trayOpenItem.Text = isEnglish ? "Open SideMic" : "打开 SideMic";
            _trayBrowserItem.Text = isEnglish ? "Open Web Browser" : "打开网页浏览器";
            _trayStopAllItem.Text = isEnglish ? "Stop All" : "全部停止";
            _trayMuteMicItem.Text = isEnglish ? "Mute Mic" : "麦克风静音";
            _trayMuteSbItem.Text = isEnglish ? "Mute Sounds" : "音效静音";
            _trayExitItem.Text = isEnglish ? "Exit" : "退出";
            _trayMuteMicItem.Checked = micMuted;
            _trayMuteSbItem.Checked = soundboardMuted;
        });
    }

    private void ShowBrowserFromTray()
    {
        RestoreFromTray();
        OpenBrowser();
        EmitBridgeEvent("showView", "browser");
    }

    public void OpenBrowser(string? url = null)
    {
        if (IsDisposed) return;

        if (_audioEngine is null || _bridge is null)
        {
            // Retry once init finishes; if it already finished (e.g. faulted), give up instead of looping.
            if (_backendInitTask is { IsCompleted: false })
            {
                _ = _backendInitTask.ContinueWith(_ => RunOnUiThread(() => OpenBrowser(url)));
            }
            return;
        }

        _browser ??= new EmbeddedBrowser(
            this,
            _webView,
            Path.Combine(_dataDirectory, "browser-profile"),
            _audioEngine,
            _bridge.CurrentSettings.BrowserLastUrl,
            lastUrl => _bridge?.RememberBrowserUrl(lastUrl),
            state => EmitBridgeEvent("browserState", state));
        _browser.Open(url);
    }

    public void CloseBrowser() => _browser?.Close();

    public void SetBrowserViewport(BrowserViewport viewport) => _browser?.SetViewport(viewport);

    public void NavigateBrowser(string input)
    {
        if (_browser is { IsOpen: true })
        {
            _browser.Navigate(input);
        }
        else
        {
            OpenBrowser(input);
        }
    }

    public void RunBrowserCommand(string command, bool? flag) => _browser?.RunCommand(command, flag);

    public BrowserState GetBrowserState()
    {
        if (_browser is { IsOpen: true })
        {
            return _browser.BuildState();
        }

        return new BrowserState
        {
            IsOpen = false,
            IsCapturing = false,
            CaptureSupported = ProcessAudioLoopbackProvider.IsSupported,
            CurrentUrl = _bridge?.CurrentSettings.BrowserLastUrl ?? string.Empty
        };
    }

    public UpdateState GetUpdateState() => _updates.State;

    public void CheckForUpdates() => _ = _updates.CheckAndDownloadAsync();

    /// <summary>First check shortly after the UI is up (so it can show progress), then every few hours.</summary>
    private void ScheduleStartupUpdateCheck()
    {
        if (_updateCheckScheduled) return;
        _updateCheckScheduled = true;
        _ = Task.Delay(TimeSpan.FromSeconds(8)).ContinueWith(_ => CheckForUpdates());
        _updateTimer.Start();
    }

    public void ApplyUpdateAndRestart()
    {
        if (_updates.PrepareApplyAndRestart())
        {
            ExitApplication();
        }
    }

    public void ExitApplication()
    {
        _reallyExiting = true;
        _browser?.Dispose();
        _bridge?.FlushPendingSaves();
        _trayIcon.Visible = false;
        Close();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_reallyExiting && e.CloseReason == CloseReason.UserClosing)
        {
            var behavior = _bridge?.CurrentSettings.CloseBehavior ?? Models.CloseBehavior.Exit;
            if (behavior == Models.CloseBehavior.MinimizeToTray)
            {
                e.Cancel = true;
                MinimizeToTray();
                return;
            }
            if (behavior == Models.CloseBehavior.Ask && _webReady)
            {
                e.Cancel = true;
                if (!Visible || WindowState == FormWindowState.Minimized)
                {
                    RestoreFromTray();
                }
                EmitBridgeEvent("closeRequested", null);
                return;
            }
        }
        _bridge?.FlushPendingSaves();
        base.OnFormClosing(e);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_NCCALCSIZE && m.WParam != IntPtr.Zero)
        {
            // Let Windows compute the sizable frame, then hand the caption + top border back to the
            // client area. Left/right/bottom keep their resize borders (invisible on Windows 10/11).
            var before = Marshal.PtrToStructure<RECT>(m.LParam);
            base.WndProc(ref m);
            var after = Marshal.PtrToStructure<RECT>(m.LParam);
            after.Top = before.Top;
            // Query native WS_MAXIMIZE rather than Form.WindowState, which can still read Maximized
            // while restoring and mistakenly re-apply the frame offset as a top border strip.
            bool zoomed = IsZoomed(Handle);
            _lastNcCalcZoomed = zoomed;
            if (zoomed)
            {
                // A maximized window overhangs the monitor by the frame thickness on every side.
                uint dpi = (uint)DeviceDpi;
                after.Top += GetSystemMetricsForDpi(SM_CYFRAME, dpi) + GetSystemMetricsForDpi(SM_CXPADDEDBORDER, dpi);
            }
            Marshal.StructureToPtr(after, m.LParam, false);
            m.Result = IntPtr.Zero;
            return;
        }

        base.WndProc(ref m);

        if (m.Msg == WM_SIZE &&
            (m.WParam == (IntPtr)SIZE_RESTORED || m.WParam == (IntPtr)SIZE_MAXIMIZED) &&
            IsHandleCreated &&
            IsZoomed(Handle) != _lastNcCalcZoomed)
        {
            // If WM_NCCALCSIZE fired before WS_MAXIMIZE toggled, trigger one clean frame pass now.
            SetWindowPos(
                Handle,
                IntPtr.Zero,
                0,
                0,
                0,
                0,
                SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            try { _browser?.Dispose(); } catch { }
            _browser = null;
            try { _hotkeyOverlay?.Dispose(); } catch { }
            _hotkeyOverlay = null;
            _bridge?.FlushPendingSaves();
            _bridge?.Shutdown();
            _hotkeyService?.Dispose();
            _audioEngine?.Dispose();
            _deviceService?.Dispose();
            _suspendTimer.Dispose();
            _updateTimer.Dispose();
            _trayIcon.Dispose();
            _appIcon.Dispose();
            _webView.Dispose();
        }
        base.Dispose(disposing);
    }
}
