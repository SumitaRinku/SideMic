using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace VoxDeck.App.SystemIntegration;

/// <summary>A downloadable piece of the neural voice engine: the runtime or one voice model.</summary>
public sealed record NeuralPack(
    string Id,
    string Url,
    string Sha256,
    long SizeBytes,
    /// <summary>Folder inside the archive that holds the model; empty for the runtime.</summary>
    string ArchiveFolder);

public sealed class NeuralPackState
{
    public string Id { get; set; } = string.Empty;
    public bool Installed { get; set; }
    /// <summary>Download size, including the shared runtime when that is not installed yet.</summary>
    public long DownloadBytes { get; set; }
    public bool Busy { get; set; }
    /// <summary>downloading, verifying or extracting while busy.</summary>
    public string Stage { get; set; } = string.Empty;
    public long ReceivedBytes { get; set; }
    public long TotalBytes { get; set; }
    public string? Error { get; set; }
}

/// <summary>
/// Neural voices through sherpa-onnx (Apache-2.0; see LICENSE.EXCEPTION). Nothing ships with the app:
/// the runtime and each model are downloaded when the user asks, pinned by SHA-256.
/// A loaded model stays in memory while it is being used and is released after a quiet spell.
/// </summary>
public sealed partial class NeuralTts : IDisposable
{
    public static readonly NeuralPack Runtime = new(
        "runtime",
        "https://github.com/k2-fsa/sherpa-onnx/releases/download/v2.0.3/sherpa-onnx-v2.0.3-win-x64-shared-MD-Release.tar.bz2",
        "dd1eea0b1f88733aefebd8397412b7f17d00fa1d44140f4c69d11f060c0156d5",
        27_162_680,
        "");

    public static readonly NeuralPack Kokoro = new(
        "kokoro",
        "https://github.com/k2-fsa/sherpa-onnx/releases/download/tts-models/kokoro-multi-lang-v1_1.tar.bz2",
        "b78e1ac42b852e839cceaafbe88f66806bf5860992d1d7b9a3f2ad1198427aed",
        364_855_331,
        "kokoro-multi-lang-v1_1");

    public static readonly NeuralPack Aishell3 = new(
        "aishell3",
        "https://github.com/k2-fsa/sherpa-onnx/releases/download/tts-models/vits-icefall-zh-aishell3.tar.bz2",
        "ab468db3a3308cdd861495e0db2f25d79418a0c00639f74944c7cdf5dd8c6ec1",
        31_559_701,
        "vits-icefall-zh-aishell3");

    public static readonly NeuralPack[] Models = [Kokoro, Aishell3];

    /// <summary>Speaker order of kokoro-multi-lang-v1_1, from the sherpa-onnx model page.</summary>
    internal static readonly string[] KokoroSpeakers = BuildKokoroSpeakers();

    private readonly string _root;
    private readonly string _runtimeDir;
    private readonly string _modelsDir;
    private readonly object _lock = new();
    private readonly Dictionary<string, NeuralPackState> _jobs = new();
    private readonly Dictionary<string, CancellationTokenSource> _cancels = new();
    private readonly SemaphoreSlim _synthLock = new(1, 1);
    private readonly System.Threading.Timer _idleTimer;

    private Native? _native;
    private LoadedModel? _loaded;
    private DateTime _lastUse;

    /// <summary>Raised on download progress and when a pack is installed or removed.</summary>
    public event Action? StateChanged;

    /// <summary>Minutes a loaded model may sit unused before its memory is released.</summary>
    public int KeepAliveMinutes
    {
        get => _keepAlive;
        set
        {
            _keepAlive = value;
            Gsv.KeepAliveMinutes = value;
        }
    }
    private int _keepAlive = 5;

    /// <summary>The user's GPT-SoVITS, for imported GPT-SoVITS models.</summary>
    public GptSovitsServer Gsv { get; }

    public NeuralTts(string root)
    {
        _root = root;
        _runtimeDir = Path.Combine(root, "runtime");
        _modelsDir = Path.Combine(root, "models");
        Directory.CreateDirectory(_root);
        CheckModel = CheckInChildProcess;
        Gsv = new GptSovitsServer(Path.Combine(root, "gpt-sovits.log"));
        _idleTimer = new System.Threading.Timer(_ =>
        {
            UnloadIfIdle();
            Gsv.StopIfIdle();
        }, null, 30_000, 30_000);
    }

    public bool IsInstalled(NeuralPack pack) =>
        pack == Runtime
            ? File.Exists(Path.Combine(_runtimeDir, "sherpa-onnx-c-api.dll")) && File.Exists(Path.Combine(_runtimeDir, "onnxruntime.dll"))
            : File.Exists(Path.Combine(_modelsDir, pack.Id, ".installed"));

    public List<NeuralPackState> GetStates()
    {
        bool runtime = IsInstalled(Runtime);
        lock (_lock)
        {
            return Models.Select(m =>
            {
                var job = _jobs.GetValueOrDefault(m.Id);
                return new NeuralPackState
                {
                    Id = m.Id,
                    Installed = IsInstalled(m) && runtime,
                    DownloadBytes = m.SizeBytes + (runtime ? 0 : Runtime.SizeBytes),
                    Busy = job?.Busy ?? false,
                    Stage = job?.Stage ?? string.Empty,
                    ReceivedBytes = job?.ReceivedBytes ?? 0,
                    TotalBytes = job?.TotalBytes ?? 0,
                    Error = job?.Error
                };
            }).ToList();
        }
    }

    /// <summary>Voices of the installed models. Ids look like "neural:kokoro:50".</summary>
    public List<TtsVoice> GetVoices()
    {
        var list = new List<TtsVoice>();
        // GPT-SoVITS models run in GPT-SoVITS, not in the bundled engine.
        if (!IsInstalled(Runtime)) return [.. GetCustomVoices(includeOnnx: false)];

        if (IsInstalled(Kokoro))
        {
            for (int sid = 0; sid < KokoroSpeakers.Length; sid++)
            {
                string name = KokoroSpeakers[sid];
                bool zh = name.StartsWith('z');
                list.Add(new TtsVoice
                {
                    Id = $"neural:kokoro:{sid}",
                    Name = name,
                    Language = zh ? "zh-CN" : name.StartsWith('b') ? "en-GB" : "en-US",
                    Gender = name[1] == 'm' ? "Male" : "Female",
                    Engine = "kokoro"
                });
            }
        }
        if (IsInstalled(Aishell3))
        {
            string speakers = Path.Combine(_modelsDir, Aishell3.Id, "speakers.txt");
            var names = File.Exists(speakers) ? File.ReadAllLines(speakers).Where(l => l.Trim().Length > 0).ToArray() : [];
            for (int sid = 0; sid < names.Length; sid++)
            {
                list.Add(new TtsVoice
                {
                    Id = $"neural:aishell3:{sid}",
                    Name = names[sid].Trim(),
                    Language = "zh-CN",
                    Gender = string.Empty,
                    Engine = "aishell3"
                });
            }
        }
        list.AddRange(GetCustomVoices(includeOnnx: true));
        return list;
    }

    // ---- Download ----

    public void StartInstall(string packId)
    {
        var pack = Models.FirstOrDefault(m => m.Id == packId) ?? throw new ArgumentException($"未知的语音包：{packId}");
        CancellationTokenSource cts;
        lock (_lock)
        {
            if (_jobs.TryGetValue(packId, out var running) && running.Busy) return;
            _jobs[packId] = new NeuralPackState { Id = packId, Busy = true, Stage = "downloading" };
            cts = new CancellationTokenSource();
            _cancels[packId] = cts;
        }
        StateChanged?.Invoke();

        _ = Task.Run(async () =>
        {
            try
            {
                if (!IsInstalled(Runtime)) await InstallAsync(Runtime, packId, cts.Token);
                if (!IsInstalled(pack)) await InstallAsync(pack, packId, cts.Token);
                lock (_lock) _jobs.Remove(packId);
            }
            catch (OperationCanceledException)
            {
                lock (_lock) _jobs.Remove(packId);
            }
            catch (Exception ex)
            {
                lock (_lock) _jobs[packId] = new NeuralPackState { Id = packId, Error = FriendlyError(ex) };
            }
            finally
            {
                lock (_lock) _cancels.Remove(packId);
                StateChanged?.Invoke();
            }
        });
    }

    public void CancelInstall(string packId)
    {
        lock (_lock)
        {
            if (_cancels.TryGetValue(packId, out var cts)) cts.Cancel();
        }
    }

    public void Remove(string packId)
    {
        var pack = Models.FirstOrDefault(m => m.Id == packId) ?? throw new ArgumentException($"未知的语音包：{packId}");
        _synthLock.Wait();
        try
        {
            if (_loaded?.PackId == packId) UnloadModel();
            string dir = Path.Combine(_modelsDir, pack.Id);
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
        finally
        {
            _synthLock.Release();
        }
        lock (_lock) _jobs.Remove(packId);
        StateChanged?.Invoke();
    }

    private async Task InstallAsync(NeuralPack pack, string jobId, CancellationToken ct)
    {
        string tmp = Path.Combine(_root, ".tmp-" + pack.Id);
        if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
        Directory.CreateDirectory(tmp);
        try
        {
            string archive = Path.Combine(tmp, "pack.tar.bz2");
            await DownloadAsync(pack, archive, jobId, ct);

            SetStage(jobId, "verifying");
            string hash;
            await using (var fs = File.OpenRead(archive))
            {
                hash = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct)).ToLowerInvariant();
            }
            if (hash != pack.Sha256) throw new InvalidDataException("下载的文件校验不通过，可能被篡改或下载不完整，请重试。");

            SetStage(jobId, "extracting");
            string extracted = Path.Combine(tmp, "x");
            Directory.CreateDirectory(extracted);
            await ExtractAsync(archive, extracted, ct);
            File.Delete(archive);

            if (pack == Runtime)
            {
                // Only the libraries are needed: the C API and ONNX Runtime it uses.
                var lib = Directory.GetDirectories(extracted).Select(d => Path.Combine(d, "lib")).FirstOrDefault(Directory.Exists)
                          ?? throw new InvalidDataException("运行库的压缩包里没有 lib 目录。");
                if (Directory.Exists(_runtimeDir)) Directory.Delete(_runtimeDir, recursive: true);
                Directory.CreateDirectory(_runtimeDir);
                foreach (var dll in Directory.GetFiles(lib, "*.dll")) File.Copy(dll, Path.Combine(_runtimeDir, Path.GetFileName(dll)));
            }
            else
            {
                string source = Path.Combine(extracted, pack.ArchiveFolder);
                if (!Directory.Exists(source)) throw new InvalidDataException("语音包的内容和预期不一致。");
                string target = Path.Combine(_modelsDir, pack.Id);
                if (Directory.Exists(target)) Directory.Delete(target, recursive: true);
                Directory.CreateDirectory(_modelsDir);
                Directory.Move(source, target);
                File.WriteAllText(Path.Combine(target, ".installed"), pack.Sha256);
            }
        }
        finally
        {
            try { Directory.Delete(tmp, recursive: true); } catch { }
        }
    }

    private async Task DownloadAsync(NeuralPack pack, string path, string jobId, CancellationToken ct)
    {
        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("VoxDeck");
        using var response = await http.GetAsync(pack.Url, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        long total = response.Content.Headers.ContentLength ?? pack.SizeBytes;

        lock (_lock)
        {
            if (_jobs.TryGetValue(jobId, out var job))
            {
                job.Stage = "downloading";
                job.ReceivedBytes = 0;
                job.TotalBytes = total;
            }
        }

        await using var input = await response.Content.ReadAsStreamAsync(ct);
        await using var output = File.Create(path);
        var buffer = new byte[1 << 16];
        long received = 0;
        var lastReport = Stopwatch.StartNew();
        // Stall guard: a connection that stops delivering for 60 s is treated as failed.
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
        while (true)
        {
            stall.CancelAfter(TimeSpan.FromSeconds(60));
            int n = await input.ReadAsync(buffer, stall.Token);
            if (n == 0) break;
            await output.WriteAsync(buffer.AsMemory(0, n), ct);
            received += n;
            if (lastReport.ElapsedMilliseconds >= 250)
            {
                lastReport.Restart();
                lock (_lock)
                {
                    if (_jobs.TryGetValue(jobId, out var job)) job.ReceivedBytes = received;
                }
                StateChanged?.Invoke();
            }
        }
        if (received != total) throw new IOException("下载中断了，请重试。");
    }

    private static async Task ExtractAsync(string archive, string destination, CancellationToken ct)
    {
        // Windows 10 1803+ ships bsdtar, which reads .tar.bz2. -P is not given, so absolute or ".."
        // paths inside the archive are refused by tar itself.
        string tar = Path.Combine(Environment.SystemDirectory, "tar.exe");
        if (!File.Exists(tar)) throw new InvalidOperationException("系统里找不到 tar.exe（需要 Windows 10 1803 或更新版本）。");
        var psi = new ProcessStartInfo(tar)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true
        };
        psi.ArgumentList.Add("-xf");
        psi.ArgumentList.Add(archive);
        psi.ArgumentList.Add("-C");
        psi.ArgumentList.Add(destination);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("无法启动 tar.exe。");
        string err = await p.StandardError.ReadToEndAsync(ct);
        await p.WaitForExitAsync(ct);
        if (p.ExitCode != 0) throw new InvalidDataException("解压失败：" + err.Trim());
    }

    private void SetStage(string jobId, string stage)
    {
        lock (_lock)
        {
            if (_jobs.TryGetValue(jobId, out var job)) job.Stage = stage;
        }
        StateChanged?.Invoke();
    }

    private static string FriendlyError(Exception ex) => ex switch
    {
        HttpRequestException => "下载失败：连不上 GitHub。检查网络或代理后重试。",
        IOException when ex.Message.Contains("磁盘") || ex.HResult == unchecked((int)0x80070070) => "磁盘空间不足。",
        _ => ex.Message
    };

    // ---- Synthesis ----

    /// <summary>Renders <paramref name="text"/> with a neural voice into a 16-bit WAV at <paramref name="path"/>.</summary>
    public async Task SynthesizeToWavAsync(string voiceId, string text, float speed, string path)
    {
        var (packId, sid) = ParseVoiceId(voiceId);
        if (FindGsvModel(packId) is { } gsv)
        {
            await Gsv.SynthesizeAsync(gsv, text, speed, path);
            return;
        }
        await _synthLock.WaitAsync();
        try
        {
            var model = EnsureLoaded(packId);
            if (sid < 0 || sid >= model.Speakers) throw new ArgumentException("这个音色不存在。");
            var (samples, rate) = await Task.Run(() => model.Generate(text, sid, speed));
            if (samples.Length == 0) throw new InvalidOperationException("没有生成出声音，换一句试试。");
            WriteWav(path, samples, rate);
            _lastUse = DateTime.UtcNow;
        }
        finally
        {
            _synthLock.Release();
        }
    }

    public static bool IsNeuralVoice(string? voiceId) => voiceId?.StartsWith("neural:", StringComparison.Ordinal) == true;

    internal static (string PackId, int Sid) ParseVoiceId(string voiceId)
    {
        var parts = voiceId.Split(':');
        if (parts.Length != 3 || parts[0] != "neural" || !int.TryParse(parts[2], out int sid))
            throw new ArgumentException("音色编号无效。");
        return (parts[1], sid);
    }

    private LoadedModel EnsureLoaded(string packId)
    {
        if (_loaded?.PackId == packId) return _loaded;
        if (!IsInstalled(Runtime)) throw new InvalidOperationException("语音引擎还没下载，请在设置 › 神经网络音色 里下载一个语音包。");

        ModelSpec spec;
        if (packId.StartsWith(CustomPrefix, StringComparison.Ordinal))
        {
            string dir = CustomDir(packId[CustomPrefix.Length..]);
            if (!Directory.Exists(dir)) throw new InvalidOperationException("这个导入的模型已经被删除了。");
            spec = DetectModel(dir);
        }
        else
        {
            var pack = Models.FirstOrDefault(m => m.Id == packId) ?? throw new ArgumentException($"未知的语音包：{packId}");
            if (!IsInstalled(pack)) throw new InvalidOperationException("这个音色的语音包还没下载，请在设置 › 神经网络音色 里下载。");
            spec = BuiltInSpec(pack, Path.Combine(_modelsDir, pack.Id));
        }

        UnloadModel(); // one model in memory at a time
        _native ??= new Native(_runtimeDir);
        _loaded = new LoadedModel(_native, packId, spec);
        return _loaded;
    }

    /// <summary>The file layout of the two packs we ship links to, as tested.</summary>
    private static ModelSpec BuiltInSpec(NeuralPack pack, string dir)
    {
        string F(string name) => Path.Combine(dir, name);
        return pack == Kokoro
            ? new ModelSpec("kokoro", F("model.onnx"), F("voices.bin"), F("tokens.txt"),
                [F("lexicon-us-en.txt"), F("lexicon-zh.txt")], [F("phone-zh.fst"), F("date-zh.fst"), F("number-zh.fst")])
            : new ModelSpec("vits", F("model.onnx"), null, F("tokens.txt"),
                [F("lexicon.txt")], [F("phone.fst"), F("date.fst"), F("number.fst"), F("new_heteronym.fst")]);
    }

    private void UnloadIfIdle()
    {
        if (_loaded is null || !_synthLock.Wait(0)) return;
        try
        {
            if (_loaded is not null && DateTime.UtcNow - _lastUse > TimeSpan.FromMinutes(Math.Max(1, KeepAliveMinutes)))
            {
                UnloadModel();
            }
        }
        finally
        {
            _synthLock.Release();
        }
    }

    private void UnloadModel()
    {
        _loaded?.Dispose();
        _loaded = null;
    }

    public void Dispose()
    {
        _idleTimer.Dispose();
        foreach (var cts in _cancels.Values) cts.Cancel();
        UnloadModel();
        Gsv.Dispose();
    }

    internal static void WriteWav(string path, float[] samples, int sampleRate)
    {
        using var fs = File.Create(path);
        using var w = new BinaryWriter(fs);
        int dataBytes = samples.Length * 2;
        w.Write("RIFF"u8);
        w.Write(36 + dataBytes);
        w.Write("WAVE"u8);
        w.Write("fmt "u8);
        w.Write(16);
        w.Write((short)1);
        w.Write((short)1);
        w.Write(sampleRate);
        w.Write(sampleRate * 2);
        w.Write((short)2);
        w.Write((short)16);
        w.Write("data"u8);
        w.Write(dataBytes);
        foreach (float s in samples) w.Write((short)Math.Clamp(Math.Round(s * 32767f), short.MinValue, short.MaxValue));
    }

    private static string[] BuildKokoroSpeakers()
    {
        int[] female = [1, 2, 3, 4, 5, 6, 7, 8, 17, 18, 19, 21, 22, 23, 24, 26, 27, 28, 32, 36, 38, 39, 40, 42, 43, 44, 46, 47, 48, 49, 51, 59, 60, 67, 70, 71, 72, 73, 74, 75, 76, 77, 78, 79, 83, 84, 85, 86, 87, 88, 90, 92, 93, 94, 99];
        int[] male = [9, 10, 11, 12, 13, 14, 15, 16, 20, 25, 29, 30, 31, 33, 34, 35, 37, 41, 45, 50, 52, 53, 54, 55, 56, 57, 58, 61, 62, 63, 64, 65, 66, 68, 69, 80, 81, 82, 89, 91, 95, 96, 97, 98, 100];
        return [
            "af_maple", "af_sol", "bf_vale",
            .. female.Select(n => $"zf_{n:D3}"),
            .. male.Select(n => $"zm_{n:D3}")
        ];
    }

    // ---- Native binding (sherpa-onnx C API v2.0.3) ----

    private sealed class LoadedModel : IDisposable
    {
        private readonly Native _native;
        private IntPtr _tts;
        public string PackId { get; }
        public int Speakers { get; }

        public LoadedModel(Native native, string packId, ModelSpec spec)
        {
            _native = native;
            PackId = packId;
            var strings = new Utf8Strings();
            try
            {
                var config = new OfflineTtsConfig
                {
                    model = new OfflineTtsModelConfig
                    {
                        num_threads = Math.Clamp(Environment.ProcessorCount / 2, 2, 4),
                        provider = strings.Add("cpu")
                    },
                    max_num_sentences = 1,
                    silence_scale = 0.2f
                };
                IntPtr P(string file) => strings.Add(NativePath(file));
                IntPtr List(string[] files) => files.Length == 0 ? IntPtr.Zero : strings.Add(string.Join(",", files.Select(NativePath)));
                if (spec.Kind == "kokoro")
                {
                    config.model.kokoro = new KokoroConfig
                    {
                        model = P(spec.Model),
                        voices = P(spec.Voices!),
                        tokens = P(spec.Tokens),
                        lexicon = List(spec.Lexicons),
                        length_scale = 1f
                    };
                }
                else
                {
                    config.model.vits = new VitsConfig
                    {
                        model = P(spec.Model),
                        lexicon = List(spec.Lexicons),
                        tokens = P(spec.Tokens),
                        noise_scale = 0.667f,
                        noise_scale_w = 0.8f,
                        length_scale = 1f
                    };
                }
                config.rule_fsts = List(spec.RuleFsts);
                _tts = native.Create(ref config);
            }
            finally
            {
                strings.Dispose();
            }
            if (_tts == IntPtr.Zero) throw new InvalidOperationException("语音模型加载失败，文件可能损坏，请删除后重新下载或导入。");
            Speakers = Math.Max(1, native.NumSpeakers(_tts));
        }

        public (float[] Samples, int SampleRate) Generate(string text, int sid, float speed)
        {
            var strings = new Utf8Strings();
            try
            {
                var gen = new GenerationConfig { silence_scale = 0.2f, speed = speed, sid = sid };
                IntPtr audio = _native.Generate(_tts, strings.Add(text), ref gen, IntPtr.Zero, IntPtr.Zero);
                if (audio == IntPtr.Zero) return ([], 24000);
                try
                {
                    var result = Marshal.PtrToStructure<GeneratedAudio>(audio);
                    var samples = new float[Math.Max(0, result.n)];
                    if (samples.Length > 0) Marshal.Copy(result.samples, samples, 0, samples.Length);
                    return (samples, result.sample_rate);
                }
                finally
                {
                    _native.DestroyAudio(audio);
                }
            }
            finally
            {
                strings.Dispose();
            }
        }

        public void Dispose()
        {
            if (_tts != IntPtr.Zero) _native.Destroy(_tts);
            _tts = IntPtr.Zero;
        }
    }

    /// <summary>sherpa-onnx opens files with narrow (ANSI) paths; fall back to the 8.3 name for anything else.</summary>
    private static string NativePath(string path)
    {
        if (path.All(c => c < 128)) return path;
        var sb = new StringBuilder(1024);
        uint n = GetShortPathNameW(path, sb, (uint)sb.Capacity);
        return n > 0 && n < sb.Capacity ? sb.ToString() : path;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetShortPathNameW(string longPath, StringBuilder shortPath, uint bufferLength);

    private sealed class Utf8Strings : IDisposable
    {
        private readonly List<IntPtr> _ptrs = [];
        public IntPtr Add(string s)
        {
            var p = Marshal.StringToCoTaskMemUTF8(s);
            _ptrs.Add(p);
            return p;
        }
        public void Dispose()
        {
            foreach (var p in _ptrs) Marshal.FreeCoTaskMem(p);
            _ptrs.Clear();
        }
    }

    private sealed class Native
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate IntPtr CreateFn(ref OfflineTtsConfig config);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void DestroyFn(IntPtr tts);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int NumSpeakersFn(IntPtr tts);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate IntPtr GenerateFn(IntPtr tts, IntPtr text, ref GenerationConfig config, IntPtr callback, IntPtr arg);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void DestroyAudioFn(IntPtr audio);

        public readonly CreateFn Create;
        public readonly DestroyFn Destroy;
        public readonly NumSpeakersFn NumSpeakers;
        public readonly GenerateFn Generate;
        public readonly DestroyAudioFn DestroyAudio;

        public Native(string dir)
        {
            // Load the dependency by full path first, so the C API binds to this copy and not to
            // some other onnxruntime.dll on the PATH.
            NativeLibrary.Load(Path.Combine(dir, "onnxruntime.dll"));
            var lib = NativeLibrary.Load(Path.Combine(dir, "sherpa-onnx-c-api.dll"));
            T Get<T>(string name) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(lib, name));
            Create = Get<CreateFn>("SherpaOnnxCreateOfflineTts");
            Destroy = Get<DestroyFn>("SherpaOnnxDestroyOfflineTts");
            NumSpeakers = Get<NumSpeakersFn>("SherpaOnnxOfflineTtsNumSpeakers");
            Generate = Get<GenerateFn>("SherpaOnnxOfflineTtsGenerateWithConfig");
            DestroyAudio = Get<DestroyAudioFn>("SherpaOnnxDestroyOfflineTtsGeneratedAudio");
        }
    }

#pragma warning disable CS0649, IDE1006 // fields mirror the C structs and are set by the native side or left zero
    [StructLayout(LayoutKind.Sequential)]
    internal struct VitsConfig
    {
        public IntPtr model, lexicon, tokens, data_dir;
        public float noise_scale, noise_scale_w, length_scale;
        public IntPtr dict_dir;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MatchaConfig
    {
        public IntPtr acoustic_model, vocoder, lexicon, tokens, data_dir;
        public float noise_scale, length_scale;
        public IntPtr dict_dir;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct KokoroConfig
    {
        public IntPtr model, voices, tokens, data_dir;
        public float length_scale;
        public IntPtr dict_dir, lexicon, lang;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct KittenConfig
    {
        public IntPtr model, voices, tokens, data_dir;
        public float length_scale;
        public IntPtr lexicon;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ZipvoiceConfig
    {
        public IntPtr tokens, encoder, decoder, vocoder, data_dir, lexicon;
        public float feat_scale, t_shift, target_rms, guidance_scale;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PocketConfig
    {
        public IntPtr lm_flow, lm_main, encoder, decoder, text_conditioner, vocab_json, token_scores_json;
        public int voice_embedding_cache_capacity;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SupertonicConfig
    {
        public IntPtr duration_predictor, text_encoder, vector_estimator, vocoder, tts_json, unicode_indexer, voice_style;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct OfflineTtsModelConfig
    {
        public VitsConfig vits;
        public int num_threads;
        public int debug;
        public IntPtr provider;
        public MatchaConfig matcha;
        public KokoroConfig kokoro;
        public KittenConfig kitten;
        public ZipvoiceConfig zipvoice;
        public PocketConfig pocket;
        public SupertonicConfig supertonic;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct OfflineTtsConfig
    {
        public OfflineTtsModelConfig model;
        public IntPtr rule_fsts;
        public int max_num_sentences;
        public IntPtr rule_fars;
        public float silence_scale;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct GenerationConfig
    {
        public float silence_scale;
        public float speed;
        public int sid;
        public IntPtr reference_audio;
        public int reference_audio_len;
        public int reference_sample_rate;
        public IntPtr reference_text;
        public int num_steps;
        public IntPtr extra;
        public IntPtr phoneme_codepoints;
        public IntPtr phoneme_codepoints_lens;
        public int phoneme_codepoints_num_sentences;
        public IntPtr tokens;
        public IntPtr tokens_lens;
        public int tokens_num_sentences;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct GeneratedAudio
    {
        public IntPtr samples;
        public int n;
        public int sample_rate;
    }
#pragma warning restore CS0649, IDE1006
}
