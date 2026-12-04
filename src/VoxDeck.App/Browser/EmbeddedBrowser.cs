using System.Drawing;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using VoxDeck.App.Audio;
using VoxDeck.App.Models;

namespace VoxDeck.App;

/// <summary>
/// The built-in web browser, hosted as a second WebView2 control laid over the main window.
/// The React page owns the toolbar and reserves an empty box for the page; it reports that box
/// (in CSS pixels) through <see cref="SetViewport"/> and this class keeps the native control on top of it.
/// The control uses its own user-data folder, so it runs in its own browser process tree and
/// process-loopback capture picks up only web audio. All members must be called on the UI thread.
/// </summary>
public sealed class EmbeddedBrowser : IDisposable
{
    private readonly Form _host;
    private readonly WebView2 _appView;
    private readonly string _profileDirectory;
    private readonly AudioEngine _audioEngine;
    private readonly Action<string> _onUrlVisited;
    private readonly Action<BrowserState> _onStateChanged;
    private readonly System.Windows.Forms.Timer _captureWatch;

    private WebView2? _view;
    private uint _browserProcessId;
    private string _currentUrl;
    private string _title = string.Empty;
    private string? _pendingUrl;
    private bool _initialized;
    private bool _isLoading;
    private bool _isFullscreen;
    private bool _lastCapturing;
    private string? _lastCaptureError;
    private BrowserViewport _viewport = new();
    private bool _disposed;

    public EmbeddedBrowser(
        Form host,
        WebView2 appView,
        string profileDirectory,
        AudioEngine audioEngine,
        string startUrl,
        Action<string> onUrlVisited,
        Action<BrowserState> onStateChanged)
    {
        _host = host;
        _appView = appView;
        _profileDirectory = profileDirectory;
        _audioEngine = audioEngine;
        _onUrlVisited = onUrlVisited;
        _onStateChanged = onStateChanged;
        _currentUrl = BrowserUrlHelper.NormalizeInput(startUrl);

        // Capture starts asynchronously and can fail later; surface those changes to the page.
        _captureWatch = new System.Windows.Forms.Timer { Interval = 250 };
        _captureWatch.Tick += (_, _) =>
        {
            bool capturing = _audioEngine.IsBrowserCapturing;
            string? error = _audioEngine.BrowserCaptureError;
            if (capturing != _lastCapturing || error != _lastCaptureError)
            {
                _lastCapturing = capturing;
                _lastCaptureError = error;
                EmitState();
            }
        };

        _host.Resize += OnHostLayoutChanged;
        _host.DpiChanged += OnHostDpiChanged;
    }

    public bool IsOpen => _view is not null && !_disposed;

    /// <summary>Creates the browser on first use; later calls only navigate when a URL is given.</summary>
    public void Open(string? url)
    {
        if (_disposed) return;

        if (!string.IsNullOrWhiteSpace(url))
        {
            Navigate(url);
        }

        if (_view is not null) return;

        _view = new WebView2
        {
            Visible = false,
            DefaultBackgroundColor = Color.FromArgb(12, 13, 15)
        };
        _host.Controls.Add(_view);
        _view.BringToFront();
        _ = InitializeAsync(_view);
        _captureWatch.Start();
        ApplyLayout();
        EmitState();
    }

    public void SetViewport(BrowserViewport viewport)
    {
        _viewport = viewport;
        ApplyLayout();
    }

    public void Navigate(string input)
    {
        string url = BrowserUrlHelper.NormalizeInput(input);
        _currentUrl = url;
        var core = _view?.CoreWebView2;
        if (core is null)
        {
            _pendingUrl = url;
            EmitState();
            return;
        }
        core.Navigate(url);
    }

    public void RunCommand(string command, bool? flag)
    {
        var core = _view?.CoreWebView2;
        if (core is null) return;

        switch (command)
        {
            case "back":
                if (core.CanGoBack) core.GoBack();
                break;
            case "forward":
                if (core.CanGoForward) core.GoForward();
                break;
            case "reload":
                core.Reload();
                break;
            case "stop":
                core.Stop();
                break;
            case "mute":
                core.IsMuted = flag ?? !core.IsMuted;
                EmitState();
                break;
            case "exitFullscreen":
                if (_isFullscreen)
                {
                    _ = core.ExecuteScriptAsync("document.fullscreenElement && document.exitFullscreen()");
                }
                break;
        }
    }

    public BrowserState BuildState()
    {
        var core = _initialized ? _view?.CoreWebView2 : null;
        return new BrowserState
        {
            IsOpen = IsOpen,
            IsCapturing = IsOpen && _audioEngine.IsBrowserCapturing,
            CaptureSupported = ProcessAudioLoopbackProvider.IsSupported,
            CurrentUrl = _currentUrl,
            Title = _title,
            CaptureError = IsOpen ? _audioEngine.BrowserCaptureError : null,
            CanGoBack = core?.CanGoBack == true,
            CanGoForward = core?.CanGoForward == true,
            IsLoading = _isLoading,
            IsMuted = core?.IsMuted == true,
            IsFullscreen = _isFullscreen
        };
    }

    private async Task InitializeAsync(WebView2 view)
    {
        try
        {
            Directory.CreateDirectory(_profileDirectory);
            var options = new CoreWebView2EnvironmentOptions("--autoplay-policy=no-user-gesture-required");
            var env = await CoreWebView2Environment.CreateAsync(null, _profileDirectory, options);
            if (_disposed || view != _view) return;

            await view.EnsureCoreWebView2Async(env);
            if (_disposed || view != _view || view.CoreWebView2 is null) return;

            var core = view.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = true;
            core.Settings.IsStatusBarEnabled = true;
            core.Settings.AreBrowserAcceleratorKeysEnabled = true;
            core.Settings.AreDevToolsEnabled = false;

            _browserProcessId = core.BrowserProcessId;
            _audioEngine.SetBrowserProcessId(_browserProcessId);

            core.SourceChanged += (_, _) =>
            {
                _currentUrl = core.Source;
                if (BrowserUrlHelper.IsPersistableWebUrl(_currentUrl))
                {
                    _onUrlVisited(_currentUrl);
                }
                EmitState();
            };
            core.HistoryChanged += (_, _) => EmitState();
            core.DocumentTitleChanged += (_, _) =>
            {
                _title = core.DocumentTitle ?? string.Empty;
                EmitState();
            };
            core.NavigationStarting += (_, _) =>
            {
                _isLoading = true;
                EmitState();
            };
            core.NavigationCompleted += (_, _) =>
            {
                _isLoading = false;
                EmitState();
            };
            core.IsMutedChanged += (_, _) => EmitState();
            core.NewWindowRequested += (_, e) =>
            {
                // Small popups (OAuth logins) stay popups in the same profile; target=_blank links open in place.
                bool isLoginPopup = e.WindowFeatures.HasSize &&
                                    e.WindowFeatures.Width is > 0 and < 760 &&
                                    e.WindowFeatures.Height is > 0 and < 860;
                if (!isLoginPopup && !string.IsNullOrWhiteSpace(e.Uri))
                {
                    e.Handled = true;
                    core.Navigate(e.Uri);
                }
            };
            core.ContainsFullScreenElementChanged += (_, _) =>
            {
                _isFullscreen = core.ContainsFullScreenElement;
                ApplyLayout();
                EmitState();
            };
            core.ProcessFailed += (_, args) =>
            {
                if (args.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
                {
                    ReleaseCapture();
                    EmitState();
                }
            };

            _initialized = true;
            string startUrl = _pendingUrl ?? _currentUrl;
            _pendingUrl = null;
            core.Navigate(startUrl);
            ApplyLayout();
            EmitState();
        }
        catch (Exception ex)
        {
            _lastCaptureError = ex.Message;
            _onStateChanged(new BrowserState
            {
                IsOpen = IsOpen,
                CaptureSupported = ProcessAudioLoopbackProvider.IsSupported,
                CurrentUrl = _currentUrl,
                CaptureError = ex.Message
            });
        }
    }

    /// <summary>
    /// Places the control over the box the page reserved. CSS pixels become device pixels through the
    /// window DPI and the app view's zoom; fullscreen video covers the whole window client area.
    /// </summary>
    private void ApplyLayout()
    {
        var view = _view;
        if (view is null || _disposed) return;

        if (_isFullscreen)
        {
            view.Bounds = _host.ClientRectangle;
            view.Visible = true;
            view.BringToFront();
            return;
        }

        if (!_viewport.Visible || _viewport.Width <= 0 || _viewport.Height <= 0)
        {
            view.Visible = false;
            return;
        }

        double scale = _host.DeviceDpi / 96.0 * _appView.ZoomFactor;
        int left = _appView.Left + (int)Math.Round(_viewport.X * scale);
        int top = _appView.Top + (int)Math.Round(_viewport.Y * scale);
        int right = _appView.Left + (int)Math.Round((_viewport.X + _viewport.Width) * scale);
        int bottom = _appView.Top + (int)Math.Round((_viewport.Y + _viewport.Height) * scale);
        view.Bounds = Rectangle.FromLTRB(left, top, right, bottom);
        view.Visible = true;
        view.BringToFront();
    }

    // The page re-reports its box after a resize; this only keeps fullscreen in step meanwhile.
    private void OnHostLayoutChanged(object? sender, EventArgs e)
    {
        if (_isFullscreen) ApplyLayout();
    }

    private void OnHostDpiChanged(object? sender, DpiChangedEventArgs e) => ApplyLayout();

    private void ReleaseCapture()
    {
        if (_browserProcessId == 0) return;
        _audioEngine.ReleaseBrowserProcess(_browserProcessId);
        _browserProcessId = 0;
    }

    private void EmitState()
    {
        if (_disposed) return;
        _onStateChanged(BuildState());
    }

    /// <summary>Closes the browser and stops its audio; <see cref="Open"/> creates a fresh one.</summary>
    public void Close()
    {
        _captureWatch.Stop();
        ReleaseCapture();
        var view = _view;
        _view = null;
        _initialized = false;
        _isFullscreen = false;
        _isLoading = false;
        _title = string.Empty;
        if (view is not null)
        {
            _host.Controls.Remove(view);
            view.Dispose();
        }
        EmitState();
    }

    public void Dispose()
    {
        if (_disposed) return;
        Close();
        _disposed = true;
        _host.Resize -= OnHostLayoutChanged;
        _host.DpiChanged -= OnHostDpiChanged;
        _captureWatch.Dispose();
    }
}
