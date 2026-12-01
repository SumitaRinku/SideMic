using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using VoxDeck.App.Audio;
using VoxDeck.App.Bridge;
using VoxDeck.App.SystemIntegration;

namespace VoxDeck.App;

public sealed class MainForm : Form, IWindowHost
{
    private const int WM_NCLBUTTONDOWN = 0x00A1;
    private const int HTCAPTION = 0x02;
    private const int WM_NCHITTEST = 0x0084;
    private const int ResizeBorder = 6;
    private const string VirtualOrigin = "https://app.voxdeck.local/";

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);

    private static readonly JsonSerializerOptions BridgeJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static readonly Dictionary<string, string> EmbeddedAssets = BuildEmbeddedAssetMap();

    private readonly string? _devUrl;
    private readonly string _userDataDir;
    private readonly WebView2 _webView = new() { Dock = DockStyle.Fill };
    private readonly NotifyIcon _trayIcon;
    private readonly ToolStripMenuItem _trayMuteMicItem;
    private readonly ToolStripMenuItem _trayMuteSbItem;
    private readonly Icon _appIcon;

    private AudioDeviceService? _deviceService;
    private AudioClipDecoder? _decoder;
    private AudioEngine? _audioEngine;
    private GlobalHotkeyService? _hotkeyService;
    private WebBridgeHandler? _bridge;
    private Task? _backendInitTask;
    private bool _reallyExiting;
    private volatile bool _webReady;

    public MainForm(string? devUrl, bool startMinimized, string dataDirectory)
    {
        _devUrl = devUrl;
        _userDataDir = Path.Combine(dataDirectory, "webview2");
        _appIcon = IconGenerator.CreateAppIcon(64);

        Text = "VoxDeck";
        Icon = _appIcon;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(980, 640);
        Size = new Size(1240, 800);
        BackColor = Color.FromArgb(13, 15, 18);
        DoubleBuffered = true;
        MaximizedBounds = Screen.FromHandle(Handle).WorkingArea;

        Controls.Add(_webView);

        var trayMenu = new ContextMenuStrip();
        var openItem = new ToolStripMenuItem("打开 VoxDeck 主界面", null, (_, _) => RestoreFromTray());
        var stopAllItem = new ToolStripMenuItem("立即停止所有音效", null, (_, _) => _bridge?.StopAllSounds());
        _trayMuteMicItem = new ToolStripMenuItem("静音真实麦克风", null, (_, _) => _bridge?.ToggleMicMute());
        _trayMuteSbItem = new ToolStripMenuItem("静音音效板输出", null, (_, _) => _bridge?.ToggleSoundboardMute());
        var exitItem = new ToolStripMenuItem("完全退出", null, (_, _) => ExitApplication());

        trayMenu.Items.AddRange([openItem, new ToolStripSeparator(), stopAllItem, _trayMuteMicItem, _trayMuteSbItem, new ToolStripSeparator(), exitItem]);

        _trayIcon = new NotifyIcon
        {
            Icon = _appIcon,
            Text = "VoxDeck",
            Visible = true,
            ContextMenuStrip = trayMenu
        };
        _trayIcon.DoubleClick += (_, _) => RestoreFromTray();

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
        });

        if (startMinimized)
        {
            Hide();
        }

        Directory.CreateDirectory(_userDataDir);
        var env = await CoreWebView2Environment.CreateAsync(userDataFolder: _userDataDir);
        await _webView.EnsureCoreWebView2Async(env);

        var core = _webView.CoreWebView2;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
        core.Settings.AreDevToolsEnabled = !string.IsNullOrWhiteSpace(_devUrl);
        _webView.DefaultBackgroundColor = Color.FromArgb(13, 15, 18);

        core.WebMessageReceived += OnWebMessageReceived;
        core.NavigationCompleted += (_, _) => { _webReady = true; };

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
                MessageBox.Show(
                    "未找到前端界面资源 (wwwroot/index.html)。请先运行前端构建脚本。",
                    "VoxDeck",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                ExitApplication();
                return;
            }
            core.SetVirtualHostNameToFolderMapping(
                "app.voxdeck.local",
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
                _bridge.ImportFilesOnUiThread(droppedPaths);
                return;
            }
        }

        var raw = e.WebMessageAsJson;
        if (string.IsNullOrWhiteSpace(raw)) return;

        if (raw.StartsWith('"'))
        {
            raw = JsonSerializer.Deserialize<string>(raw) ?? raw;
        }

        var responseJson = await Task.Run(() => _bridge.HandleMessageAsync(raw));
        RunOnUiThread(() =>
        {
            if (IsDisposed || _webView.CoreWebView2 is null) return;
            _webView.CoreWebView2.PostWebMessageAsJson(responseJson);
        });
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
        _audioEngine?.SetWindowVisible(true);
    }

    public void MinimizeWindow()
    {
        WindowState = FormWindowState.Minimized;
    }

    public void ToggleMaximizeWindow()
    {
        MaximizedBounds = Screen.FromHandle(Handle).WorkingArea;
        WindowState = WindowState == FormWindowState.Maximized
            ? FormWindowState.Normal
            : FormWindowState.Maximized;
    }

    public void RequestCloseWindow()
    {
        if (_bridge?.CurrentSettings.MinimizeToTray == true && !_reallyExiting)
        {
            Hide();
            ShowInTaskbar = false;
            _audioEngine?.SetWindowVisible(false);
            return;
        }
        ExitApplication();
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

    public void EmitBridgeEvent(string eventName, object? payload)
    {
        if (!_webReady || IsDisposed) return;
        var json = JsonSerializer.Serialize(new { @event = eventName, payload }, BridgeJsonOptions);
        RunOnUiThread(() =>
        {
            if (IsDisposed || _webView.CoreWebView2 is null) return;
            _webView.CoreWebView2.PostWebMessageAsJson(json);
        });
    }

    public void UpdateTrayStatus(string virtualMicName, bool micMuted, bool soundboardMuted)
    {
        RunOnUiThread(() =>
        {
            if (IsDisposed) return;
            var text = $"VoxDeck · {virtualMicName}";
            _trayIcon.Text = text.Length > 63 ? text[..63] : text;
            _trayMuteMicItem.Checked = micMuted;
            _trayMuteSbItem.Checked = soundboardMuted;
        });
    }

    private void ExitApplication()
    {
        _reallyExiting = true;
        _bridge?.FlushPendingSaves();
        _trayIcon.Visible = false;
        Close();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_reallyExiting && e.CloseReason == CloseReason.UserClosing &&
            _bridge?.CurrentSettings.MinimizeToTray == true)
        {
            e.Cancel = true;
            Hide();
            ShowInTaskbar = false;
            _audioEngine?.SetWindowVisible(false);
            return;
        }
        _bridge?.FlushPendingSaves();
        base.OnFormClosing(e);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_NCHITTEST && WindowState == FormWindowState.Normal)
        {
            base.WndProc(ref m);
            var pt = PointToClient(new Point((int)(m.LParam.ToInt64() & 0xFFFF), (int)((m.LParam.ToInt64() >> 16) & 0xFFFF)));
            if (pt.X <= ResizeBorder && pt.Y <= ResizeBorder) { m.Result = (IntPtr)13; return; }
            if (pt.X >= Width - ResizeBorder && pt.Y <= ResizeBorder) { m.Result = (IntPtr)14; return; }
            if (pt.X <= ResizeBorder && pt.Y >= Height - ResizeBorder) { m.Result = (IntPtr)16; return; }
            if (pt.X >= Width - ResizeBorder && pt.Y >= Height - ResizeBorder) { m.Result = (IntPtr)17; return; }
            if (pt.X <= ResizeBorder) { m.Result = (IntPtr)10; return; }
            if (pt.X >= Width - ResizeBorder) { m.Result = (IntPtr)11; return; }
            if (pt.Y <= ResizeBorder) { m.Result = (IntPtr)12; return; }
            if (pt.Y >= Height - ResizeBorder) { m.Result = (IntPtr)15; return; }
            return;
        }
        base.WndProc(ref m);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _bridge?.FlushPendingSaves();
            _hotkeyService?.Dispose();
            _audioEngine?.Dispose();
            _deviceService?.Dispose();
            _trayIcon.Dispose();
            _appIcon.Dispose();
            _webView.Dispose();
        }
        base.Dispose(disposing);
    }
}
