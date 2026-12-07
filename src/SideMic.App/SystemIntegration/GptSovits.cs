using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;

namespace SideMic.App.SystemIntegration;

public sealed class GptSovitsStatus
{
    /// <summary>The API answers at <see cref="GptSovitsServer.Url"/>.</summary>
    public bool Reachable { get; set; }
    /// <summary>SideMic started the server and it is still loading.</summary>
    public bool Starting { get; set; }
    /// <summary>SideMic started the server (and stops it again when idle or on exit).</summary>
    public bool Launched { get; set; }
    /// <summary>A GPT-SoVITS folder is set and SideMic knows how to start it.</summary>
    public bool CanLaunch { get; set; }
    public string? Error { get; set; }
}

/// <summary>
/// GPT-SoVITS runs on Python and PyTorch (gigabytes, often a GPU), so SideMic doesn't carry it: it
/// talks to the user's own GPT-SoVITS through its HTTP API (api_v2.py), and can start that API from
/// the GPT-SoVITS folder when nothing is listening. Weights and the reference clip are passed as
/// paths, so the server has to run on this computer.
/// </summary>
public sealed class GptSovitsServer : IDisposable
{
    public const string DefaultUrl = "http://127.0.0.1:9880";
    private static readonly TimeSpan StartTimeout = TimeSpan.FromMinutes(4);

    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromMinutes(5) };
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly string _logPath;
    private readonly object _stateLock = new();
    private Process? _process;
    private bool _starting;
    private string? _lastError;
    private string? _gptLoaded;
    private string? _sovitsLoaded;
    private DateTime _lastUse = DateTime.UtcNow;

    public event Action? StatusChanged;

    public string Url { get; set; } = DefaultUrl;
    /// <summary>The GPT-SoVITS folder (the one with api_v2.py), or empty to only connect.</summary>
    public string Folder { get; set; } = string.Empty;
    /// <summary>Minutes a server SideMic started may sit unused before it is stopped.</summary>
    public int KeepAliveMinutes { get; set; } = 5;

    public GptSovitsServer(string logPath)
    {
        _logPath = logPath;
    }

    private string BaseUrl => (string.IsNullOrWhiteSpace(Url) ? DefaultUrl : Url.Trim()).TrimEnd('/');

    public async Task<GptSovitsStatus> GetStatusAsync()
    {
        bool reachable = await IsReachableAsync();
        lock (_stateLock)
        {
            return new GptSovitsStatus
            {
                Reachable = reachable,
                Starting = _starting,
                Launched = _process is { HasExited: false },
                CanLaunch = FindLauncher(Folder) is not null && IsLocal(BaseUrl),
                Error = reachable ? null : _lastError
            };
        }
    }

    /// <summary>Starts the API from <see cref="Folder"/> unless one already answers.</summary>
    public async Task StartAsync()
    {
        await _lock.WaitAsync();
        try
        {
            await EnsureRunningAsync();
        }
        finally
        {
            _lock.Release();
        }
    }

    public void Stop()
    {
        Process? p;
        lock (_stateLock)
        {
            p = _process;
            _process = null;
            _gptLoaded = _sovitsLoaded = null;
        }
        if (p is null) return;
        try { if (!p.HasExited) p.Kill(entireProcessTree: true); } catch { }
        p.Dispose();
        StatusChanged?.Invoke();
    }

    /// <summary>Stops a server SideMic started once it has been idle for the keep-alive time.</summary>
    public void StopIfIdle()
    {
        bool idle;
        lock (_stateLock) idle = _process is not null && !_starting && DateTime.UtcNow - _lastUse > TimeSpan.FromMinutes(Math.Max(1, KeepAliveMinutes));
        if (idle && _lock.Wait(0))
        {
            try { Stop(); } finally { _lock.Release(); }
        }
    }

    /// <summary>Speaks <paramref name="text"/> with an imported model into a WAV at <paramref name="path"/>.</summary>
    public async Task SynthesizeAsync(GptSovitsVoice voice, string text, float speed, string path)
    {
        await _lock.WaitAsync();
        try
        {
            _lastUse = DateTime.UtcNow;
            await EnsureRunningAsync();
            if (_gptLoaded != voice.GptPath)
            {
                await CallAsync($"/set_gpt_weights?weights_path={Uri.EscapeDataString(voice.GptPath)}", BackendText.L("切换 GPT 模型", "switching GPT weights"));
                _gptLoaded = voice.GptPath;
            }
            if (_sovitsLoaded != voice.SovitsPath)
            {
                await CallAsync($"/set_sovits_weights?weights_path={Uri.EscapeDataString(voice.SovitsPath)}", BackendText.L("切换 SoVITS 模型", "switching SoVITS weights"));
                _sovitsLoaded = voice.SovitsPath;
            }

            var query = new StringBuilder("/tts?media_type=wav&streaming_mode=false&text_split_method=cut5&batch_size=1");
            void Add(string key, string value) => query.Append('&').Append(key).Append('=').Append(Uri.EscapeDataString(value));
            Add("text", text);
            Add("text_lang", string.IsNullOrEmpty(voice.TextLang) ? "auto" : voice.TextLang);
            Add("ref_audio_path", voice.RefAudioPath);
            Add("prompt_text", voice.RefText);
            Add("prompt_lang", string.IsNullOrEmpty(voice.RefLang) ? "auto" : voice.RefLang);
            Add("speed_factor", speed.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));

            using var response = await SendAsync(query.ToString());
            var bytes = await response.Content.ReadAsByteArrayAsync();
            if (response.StatusCode != HttpStatusCode.OK || bytes.Length < 44 || !bytes.AsSpan(0, 4).SequenceEqual("RIFF"u8))
                throw new InvalidOperationException(BackendText.L("GPT-SoVITS 合成失败：", "GPT-SoVITS synthesis failed: ") + ErrorText(bytes, response.StatusCode));
            await File.WriteAllBytesAsync(path, bytes);
            _lastUse = DateTime.UtcNow;
        }
        catch
        {
            // After a failure the server may have kept or dropped the weights: set them again next time.
            _gptLoaded = _sovitsLoaded = null;
            throw;
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task CallAsync(string pathAndQuery, string what)
    {
        using var response = await SendAsync(pathAndQuery);
        if (response.StatusCode != HttpStatusCode.OK)
        {
            var bytes = await response.Content.ReadAsByteArrayAsync();
            throw new InvalidOperationException(BackendText.L($"GPT-SoVITS {what}失败：", $"GPT-SoVITS error while {what}: ") + ErrorText(bytes, response.StatusCode));
        }
    }

    private async Task<HttpResponseMessage> SendAsync(string pathAndQuery)
    {
        try
        {
            return await _http.GetAsync(BaseUrl + pathAndQuery);
        }
        catch (HttpRequestException)
        {
            throw new InvalidOperationException(BackendText.L(
                $"连不上 GPT-SoVITS（{BaseUrl}）。它可能在合成时退出了，看看它的窗口或日志。",
                $"Cannot connect to GPT-SoVITS ({BaseUrl}). It may have exited during synthesis; check its window or log."));
        }
        catch (TaskCanceledException)
        {
            throw new InvalidOperationException(BackendText.L(
                "GPT-SoVITS 太久没有回应（超过 5 分钟）。",
                "GPT-SoVITS timed out (over 5 minutes)."));
        }
    }

    /// <summary>{"message": "...", "Exception": "..."} from api_v2.py, or whatever came back.</summary>
    internal static string ErrorText(byte[] body, HttpStatusCode status)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            string message = root.TryGetProperty("message", out var m) ? m.ToString() : string.Empty;
            string exception = root.TryGetProperty("Exception", out var e) ? e.ToString() : string.Empty;
            string text = string.Join(BackendText.L("：", ": "), new[] { message, exception }.Where(s => s.Length > 0));
            if (text.Length > 0) return text.Length > 300 ? text[..300] + "…" : text;
        }
        catch (JsonException)
        {
        }
        return $"HTTP {(int)status}";
    }

    private async Task<bool> IsReachableAsync()
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            // Any answer counts (FastAPI says 404 at "/"): something is listening.
            using var response = await _http.GetAsync(BaseUrl + "/", cts.Token);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private async Task EnsureRunningAsync()
    {
        if (await IsReachableAsync()) return;

        lock (_stateLock)
        {
            if (_process is { HasExited: true })
            {
                _process.Dispose();
                _process = null;
            }
        }

        if (_process is null)
        {
            if (!IsLocal(BaseUrl))
                throw new InvalidOperationException(BackendText.L($"连不上 GPT-SoVITS（{BaseUrl}）。", $"Cannot connect to GPT-SoVITS ({BaseUrl})."));
            var launcher = FindLauncher(Folder) ?? throw new InvalidOperationException(
                string.IsNullOrWhiteSpace(Folder)
                    ? BackendText.L(
                        $"GPT-SoVITS 没有运行（{BaseUrl} 连不上）。先启动它的 api_v2.py，或在设置里选择 GPT-SoVITS 文件夹让 SideMic 自动启动。",
                        $"GPT-SoVITS is not running ({BaseUrl} unreachable). Start api_v2.py manually or choose the GPT-SoVITS folder in Settings.")
                    : BackendText.L(
                        "选择的文件夹里没找到 api_v2.py 和 runtime\\python.exe，请选 GPT-SoVITS 整合包的根目录。",
                        "api_v2.py and runtime\\python.exe were not found in the selected folder. Choose the root folder of your GPT-SoVITS package."));
            Launch(launcher.Python, launcher.Dir);
        }

        // Loading PyTorch and the pretrained models takes a while, longer the first time.
        var deadline = DateTime.UtcNow + StartTimeout;
        try
        {
            while (DateTime.UtcNow < deadline)
            {
                if (await IsReachableAsync())
                {
                    lock (_stateLock) _lastError = null;
                    return;
                }
                if (_process is null || _process.HasExited)
                {
                    string tail = LogTail();
                    lock (_stateLock) _lastError = BackendText.L("GPT-SoVITS 启动后退出了。", "GPT-SoVITS exited after startup.") + tail;
                    Stop();
                    throw new InvalidOperationException(_lastError);
                }
                await Task.Delay(1000);
            }
            lock (_stateLock) _lastError = BackendText.L("GPT-SoVITS 启动超时（4 分钟）。", "GPT-SoVITS startup timed out (4 min).") + LogTail();
            Stop();
            throw new InvalidOperationException(_lastError);
        }
        finally
        {
            lock (_stateLock) _starting = false;
            StatusChanged?.Invoke();
        }
    }

    private void Launch(string python, string dir)
    {
        var uri = new Uri(BaseUrl);
        var psi = new ProcessStartInfo(python)
        {
            WorkingDirectory = dir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        psi.ArgumentList.Add("api_v2.py");
        psi.ArgumentList.Add("-a");
        psi.ArgumentList.Add("127.0.0.1");
        psi.ArgumentList.Add("-p");
        psi.ArgumentList.Add(uri.Port.ToString());
        psi.Environment["PYTHONUNBUFFERED"] = "1";
        psi.Environment["PYTHONIOENCODING"] = "utf-8";

        Directory.CreateDirectory(Path.GetDirectoryName(_logPath)!);
        File.WriteAllText(_logPath, $"[SideMic] {DateTime.Now:yyyy-MM-dd HH:mm:ss} {python} api_v2.py -p {uri.Port}{Environment.NewLine}");
        var p = Process.Start(psi) ?? throw new InvalidOperationException(BackendText.L("无法启动 GPT-SoVITS。", "Could not start GPT-SoVITS."));
        var log = new object();
        void Append(string? line)
        {
            if (line is null) return;
            lock (log)
            {
                try { File.AppendAllText(_logPath, line + Environment.NewLine); } catch { }
            }
        }
        p.OutputDataReceived += (_, e) => Append(e.Data);
        p.ErrorDataReceived += (_, e) => Append(e.Data);
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();

        lock (_stateLock)
        {
            _process = p;
            _starting = true;
            _lastError = null;
            _gptLoaded = _sovitsLoaded = null;
        }
        StatusChanged?.Invoke();
    }

    private string LogTail()
    {
        try
        {
            var lines = File.ReadAllLines(_logPath).Where(l => l.Trim().Length > 0).TakeLast(3).ToArray();
            return lines.Length == 0 ? string.Empty : BackendText.L(" 最后的输出：", " Last output: ") + string.Join(" / ", lines.Select(l => l.Length > 160 ? l[..160] + "…" : l));
        }
        catch
        {
            return string.Empty;
        }
    }

    public string LogPath => _logPath;

    /// <summary>
    /// The integrated Windows package: api_v2.py beside a runtime\python.exe. A plain checkout with
    /// its own Python environment is started by the user instead.
    /// </summary>
    internal static (string Python, string Dir)? FindLauncher(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return null;
        if (!File.Exists(Path.Combine(folder, "api_v2.py"))) return null;
        string python = Path.Combine(folder, "runtime", "python.exe");
        return File.Exists(python) ? (python, folder) : null;
    }

    internal static bool IsLocal(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.IsLoopback || u.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase));

    public void Dispose()
    {
        Stop();
        _http.Dispose();
    }
}

/// <summary>What one imported GPT-SoVITS model needs for a request.</summary>
public sealed record GptSovitsVoice(string GptPath, string SovitsPath, string RefAudioPath, string RefText, string RefLang, string TextLang);
