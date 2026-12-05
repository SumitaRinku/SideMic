using System.Diagnostics;
using System.Text.Json;

namespace SideMic.App.SystemIntegration;

/// <summary>Files a sherpa-onnx voice model needs, found by looking at its folder.</summary>
public sealed record ModelSpec(string Kind, string Model, string? Voices, string Tokens, string[] Lexicons, string[] RuleFsts, string? DataDir = null);

public sealed class CustomModelInfo
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    /// <summary>vits, kokoro or gpt-sovits.</summary>
    public string Kind { get; set; } = string.Empty;
    public int Speakers { get; set; }
    public long SizeBytes { get; set; }
    public DateTime ImportedUtc { get; set; }

    // GPT-SoVITS only: file names inside the model folder, and the reference clip's transcript.
    public string? GptFile { get; set; }
    public string? SovitsFile { get; set; }
    public string? RefAudioFile { get; set; }
    public string? RefText { get; set; }
    /// <summary>Language of the reference clip: zh, en, ja, yue, ko or auto.</summary>
    public string? RefLang { get; set; }
}

/// <summary>What the import form sends for a GPT-SoVITS model.</summary>
public sealed class GsvImportRequest
{
    public string Name { get; set; } = string.Empty;
    public string GptPath { get; set; } = string.Empty;
    public string SovitsPath { get; set; } = string.Empty;
    public string RefAudioPath { get; set; } = string.Empty;
    public string RefText { get; set; } = string.Empty;
    public string RefLang { get; set; } = "zh";
}

/// <summary>Files found next to one the user picked, to fill in the rest of the form.</summary>
public sealed class GsvGuess
{
    public string? GptPath { get; set; }
    public string? SovitsPath { get; set; }
    public string? RefAudioPath { get; set; }
    public string? RefText { get; set; }
    public string? Name { get; set; }
}

public sealed class CustomImportState
{
    public bool Busy { get; set; }
    /// <summary>runtime (fetching the engine first), copying, checking.</summary>
    public string Stage { get; set; } = string.Empty;
    public string? Error { get; set; }
    public string? Imported { get; set; }
    /// <summary>Imported, but something is worth knowing (GPT-SoVITS wasn't running to try it).</summary>
    public string? Warning { get; set; }
}

/// <summary>
/// Voice models the user brings: a sherpa-onnx VITS (including converted Piper voices) or Kokoro model,
/// as a folder or an archive. Each is checked in a separate process before it is kept, so a broken
/// or hostile model file can't take the app down with it.
/// </summary>
public sealed partial class NeuralTts
{
    internal const string CustomPrefix = "custom-";
    private const string CustomInfoFile = "sidemic-model.json";
    /// <summary>What models imported before the rename carry; read until they are written again.</summary>
    private const string LegacyCustomInfoFile = "voxdeck-model.json";
    private const long MaxCustomBytes = 2L * 1024 * 1024 * 1024;
    private static readonly JsonSerializerOptions InfoJson = new() { WriteIndented = true };

    private CustomImportState _import = new();

    /// <summary>Raised when the list of imported models or the import in progress changes.</summary>
    public event Action? CustomChanged;

    /// <summary>
    /// Loads a model directory and returns its speaker count, or throws. Defaults to running
    /// <c>SideMic.exe --tts-check</c>; tests swap in an in-process check.
    /// </summary>
    public Func<string, Task<int>> CheckModel { get; set; }

    private string CustomRoot => Path.Combine(_root, "custom");
    private string CustomDir(string id) => Path.Combine(CustomRoot, id);

    /// <summary>A model folder's metadata file, or null when it has neither the current nor the old name.</summary>
    private static string? FindCustomInfoFile(string dir)
    {
        string file = Path.Combine(dir, CustomInfoFile);
        if (File.Exists(file)) return file;
        string legacy = Path.Combine(dir, LegacyCustomInfoFile);
        return File.Exists(legacy) ? legacy : null;
    }

    public CustomImportState GetImportState()
    {
        lock (_lock) return new CustomImportState { Busy = _import.Busy, Stage = _import.Stage, Error = _import.Error, Imported = _import.Imported, Warning = _import.Warning };
    }

    public List<CustomModelInfo> GetCustomModels()
    {
        var list = new List<CustomModelInfo>();
        if (!Directory.Exists(CustomRoot)) return list;
        foreach (var dir in Directory.GetDirectories(CustomRoot))
        {
            try
            {
                string? file = FindCustomInfoFile(dir);
                if (file is null) continue;
                var info = JsonSerializer.Deserialize<CustomModelInfo>(File.ReadAllText(file));
                if (info is not null && info.Id == Path.GetFileName(dir)) list.Add(info);
            }
            catch
            {
                // Half-imported or hand-edited folder: not listed.
            }
        }
        return [.. list.OrderBy(m => m.ImportedUtc)];
    }

    private IEnumerable<TtsVoice> GetCustomVoices(bool includeOnnx)
    {
        foreach (var m in GetCustomModels())
        {
            if (m.Kind == GsvKind)
            {
                yield return new TtsVoice
                {
                    Id = $"neural:{CustomPrefix}{m.Id}:0",
                    Name = m.Name,
                    Language = m.RefLang switch { "zh" => "zh-CN", "en" => "en-US", "ja" => "ja-JP", "yue" => "zh-HK", "ko" => "ko-KR", _ => "" },
                    Engine = "custom",
                    Model = m.Name
                };
                continue;
            }
            if (!includeOnnx) continue;
            string speakersFile = Path.Combine(CustomDir(m.Id), "speakers.txt");
            string[] names = File.Exists(speakersFile) ? File.ReadAllLines(speakersFile).Select(l => l.Trim()).Where(l => l.Length > 0).ToArray() : [];
            for (int sid = 0; sid < m.Speakers; sid++)
            {
                yield return new TtsVoice
                {
                    Id = $"neural:{CustomPrefix}{m.Id}:{sid}",
                    Name = m.Speakers == 1 ? m.Name : names.Length == m.Speakers ? names[sid] : $"#{sid + 1}",
                    Engine = "custom",
                    Model = m.Name
                };
            }
        }
    }

    /// <summary>Imports a model from a folder, an .onnx inside one, or an archive (.zip, .tar.bz2, .tar.gz).</summary>
    public void StartImport(string path)
    {
        lock (_lock)
        {
            if (_import.Busy) throw new InvalidOperationException(BackendText.L("正在导入另一个模型，请稍候。", "Another model import is in progress. Please wait."));
            _import = new CustomImportState { Busy = true, Stage = "copying" };
        }
        CustomChanged?.Invoke();

        _ = Task.Run(async () =>
        {
            string? imported = null;
            string? error = null;
            try
            {
                imported = await ImportAsync(path);
            }
            catch (Exception ex)
            {
                error = ex is HttpRequestException
                    ? BackendText.L("下载语音引擎失败：连不上 GitHub。检查网络或代理后重试。", "Failed to download voice engine: cannot reach GitHub. Check your network, proxy, or mirror.")
                    : ex.Message;
            }
            lock (_lock) _import = new CustomImportState { Error = error, Imported = imported };
            CustomChanged?.Invoke();
            StateChanged?.Invoke();
        });
    }

    private void SetImportStage(string stage)
    {
        lock (_lock) _import.Stage = stage;
        CustomChanged?.Invoke();
    }

    private async Task<string> ImportAsync(string path)
    {
        if (!IsInstalled(Runtime))
        {
            // The engine comes with the first pack; an import before any pack fetches it alone.
            SetImportStage("runtime");
            string job = "import-runtime";
            lock (_lock) _jobs[job] = new NeuralPackState { Id = job, Busy = true };
            try
            {
                await InstallAsync(Runtime, job, CancellationToken.None);
            }
            finally
            {
                lock (_lock) _jobs.Remove(job);
            }
            SetImportStage("copying");
        }

        string tmp = Path.Combine(_root, ".tmp-import");
        if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
        Directory.CreateDirectory(tmp);
        string id = Guid.NewGuid().ToString("N")[..10];
        string target = CustomDir(id);
        try
        {
            string sourceDir;
            string name;
            if (Directory.Exists(path))
            {
                sourceDir = path;
                name = Path.GetFileName(path.TrimEnd('\\', '/'));
            }
            else if (path.EndsWith(".onnx", StringComparison.OrdinalIgnoreCase))
            {
                sourceDir = Path.GetDirectoryName(path)!;
                name = Path.GetFileName(sourceDir);
            }
            else
            {
                await ExtractAsync(path, tmp, CancellationToken.None);
                sourceDir = FindModelFolder(tmp);
                name = Path.GetFileName(sourceDir) is { Length: > 0 } inner && sourceDir != tmp ? inner : ArchiveBaseName(path);
            }

            var spec = DetectModel(sourceDir);
            var files = FilesToKeep(sourceDir, spec);
            long size = files.Sum(f => new FileInfo(f).Length);
            if (spec.DataDir is not null && Directory.Exists(spec.DataDir))
            {
                size += Directory.EnumerateFiles(spec.DataDir, "*", SearchOption.AllDirectories)
                    .Sum(f => new FileInfo(f).Length);
            }
            if (size > MaxCustomBytes) throw new InvalidDataException(BackendText.L("模型太大（超过 2 GB）。", "Model is too large (exceeds 2 GB)."));

            Directory.CreateDirectory(target);
            foreach (var f in files) File.Copy(f, Path.Combine(target, Path.GetFileName(f)));
            if (spec.DataDir is not null && Directory.Exists(spec.DataDir))
            {
                CopyDirectoryRecursive(spec.DataDir, Path.Combine(target, "espeak-ng-data"));
            }

            SetImportStage("checking");
            int speakers = await CheckModel(target);
            if (speakers < 1) throw new InvalidDataException(BackendText.L("模型加载失败，可能不是 sherpa-onnx 格式或文件已损坏。", "Failed to load model: unsupported format or corrupted files."));

            var info = new CustomModelInfo
            {
                Id = id,
                Name = CleanName(name),
                Kind = spec.Kind,
                Speakers = speakers,
                SizeBytes = size,
                ImportedUtc = DateTime.UtcNow
            };
            File.WriteAllText(Path.Combine(target, CustomInfoFile), JsonSerializer.Serialize(info, InfoJson));
            return info.Name;
        }
        catch
        {
            try { if (Directory.Exists(target)) Directory.Delete(target, recursive: true); } catch { }
            throw;
        }
        finally
        {
            try { Directory.Delete(tmp, recursive: true); } catch { }
        }
    }

    // ---- GPT-SoVITS ----

    internal const string GsvKind = "gpt-sovits";
    private static readonly string[] GsvLanguages = ["zh", "en", "ja", "yue", "ko", "auto"];
    private static readonly string[] AudioExtensions = [".wav", ".mp3", ".flac", ".ogg", ".m4a"];

    /// <summary>The request for an imported GPT-SoVITS model, or null when the pack is something else.</summary>
    private GptSovitsVoice? FindGsvModel(string packId)
    {
        if (!packId.StartsWith(CustomPrefix, StringComparison.Ordinal)) return null;
        string id = packId[CustomPrefix.Length..];
        if (!IsSafeId(id)) return null;
        string dir = CustomDir(id);
        string? file = FindCustomInfoFile(dir);
        if (file is null) return null;
        CustomModelInfo? info;
        try { info = JsonSerializer.Deserialize<CustomModelInfo>(File.ReadAllText(file)); }
        catch (JsonException) { return null; }
        if (info?.Kind != GsvKind) return null;
        return new GptSovitsVoice(
            Path.Combine(dir, info.GptFile!), Path.Combine(dir, info.SovitsFile!), Path.Combine(dir, info.RefAudioFile!),
            info.RefText ?? string.Empty, info.RefLang ?? "auto", "auto");
    }

    /// <summary>
    /// Fills in the form from one picked file: shared GPT-SoVITS voices usually come as a folder with
    /// one .ckpt, one .pth and a reference clip whose file name is what it says.
    /// </summary>
    public static GsvGuess GuessGsvFiles(string picked)
    {
        var guess = new GsvGuess();
        string? dir = Path.GetDirectoryName(picked);
        if (dir is null || !Directory.Exists(dir)) return guess;
        var files = Directory.GetFiles(dir);
        string? Only(Func<string, bool> match)
        {
            var found = files.Where(match).ToList();
            return found.Count == 1 ? found[0] : null;
        }
        guess.GptPath = Only(f => f.EndsWith(".ckpt", StringComparison.OrdinalIgnoreCase));
        guess.SovitsPath = Only(f => f.EndsWith(".pth", StringComparison.OrdinalIgnoreCase));
        guess.RefAudioPath = Only(f => AudioExtensions.Contains(Path.GetExtension(f).ToLowerInvariant()));
        if (guess.RefAudioPath is not null) guess.RefText = RefTextFromFileName(guess.RefAudioPath);
        guess.Name = CleanName(Path.GetFileName(dir));
        return guess;
    }

    /// <summary>"【开心】今天天气真好.wav" -> "今天天气真好".</summary>
    internal static string RefTextFromFileName(string path)
    {
        string name = Path.GetFileNameWithoutExtension(path).Trim();
        name = System.Text.RegularExpressions.Regex.Replace(name, @"^\s*(【[^】]*】|\[[^\]]*\]|\([^)]*\))\s*", "");
        return name.Trim();
    }

    public void StartGsvImport(GsvImportRequest request)
    {
        lock (_lock)
        {
            if (_import.Busy) throw new InvalidOperationException(BackendText.L("正在导入另一个模型，请稍候。", "Another model import is in progress. Please wait."));
            _import = new CustomImportState { Busy = true, Stage = "copying" };
        }
        CustomChanged?.Invoke();

        _ = Task.Run(async () =>
        {
            string? imported = null, error = null, warning = null;
            try
            {
                (imported, warning) = await ImportGsvAsync(request);
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }
            lock (_lock) _import = new CustomImportState { Error = error, Imported = imported, Warning = warning };
            CustomChanged?.Invoke();
            StateChanged?.Invoke();
        });
    }

    /// <summary>Checks what the form says before anything is copied.</summary>
    internal static void ValidateGsvRequest(GsvImportRequest r)
    {
        if (!File.Exists(r.GptPath) || !r.GptPath.EndsWith(".ckpt", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(BackendText.L("请选择 GPT 模型文件（.ckpt）。", "Please select a GPT model file (.ckpt)."));
        if (!File.Exists(r.SovitsPath) || !r.SovitsPath.EndsWith(".pth", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(BackendText.L("请选择 SoVITS 模型文件（.pth）。", "Please select a SoVITS model file (.pth)."));
        if (!File.Exists(r.RefAudioPath) || !AudioExtensions.Contains(Path.GetExtension(r.RefAudioPath).ToLowerInvariant()))
            throw new InvalidDataException(BackendText.L("请选择参考音频（wav / mp3 / flac / ogg / m4a）。", "Please select a reference audio clip (wav / mp3 / flac / ogg / m4a)."));
        if (string.IsNullOrWhiteSpace(r.RefText))
            throw new InvalidDataException(BackendText.L("请填写参考音频文本。", "Please enter the reference text."));
        if (!GsvLanguages.Contains(r.RefLang))
            throw new InvalidDataException(BackendText.L("参考音频的语言无效。", "Invalid reference audio language."));
    }

    private async Task<(string Name, string? Warning)> ImportGsvAsync(GsvImportRequest r)
    {
        ValidateGsvRequest(r);
        double seconds = AudioSeconds(r.RefAudioPath);
        // GPT-SoVITS refuses clips outside 3-10 s (checked at 16 kHz); allow for rounding.
        if (seconds is > 0 and (< 2.95 or > 10.05))
            throw new InvalidDataException(BackendText.L(
                $"参考音频要在 3～10 秒之间，这段是 {seconds:0.#} 秒。",
                $"Reference audio must be 3–10 seconds long (this clip is {seconds:0.#} s)."));

        long size = new FileInfo(r.GptPath).Length + new FileInfo(r.SovitsPath).Length + new FileInfo(r.RefAudioPath).Length;
        if (size > MaxCustomBytes) throw new InvalidDataException(BackendText.L("模型太大（超过 2 GB）。", "Model is too large (exceeds 2 GB)."));

        string id = Guid.NewGuid().ToString("N")[..10];
        string target = CustomDir(id);
        try
        {
            Directory.CreateDirectory(target);
            string refFile = "reference" + Path.GetExtension(r.RefAudioPath).ToLowerInvariant();
            await CopyAsync(r.GptPath, Path.Combine(target, "gpt.ckpt"));
            await CopyAsync(r.SovitsPath, Path.Combine(target, "sovits.pth"));
            await CopyAsync(r.RefAudioPath, Path.Combine(target, refFile));

            var info = new CustomModelInfo
            {
                Id = id,
                Name = CleanName(string.IsNullOrWhiteSpace(r.Name) ? Path.GetFileNameWithoutExtension(r.GptPath) : r.Name),
                Kind = GsvKind,
                Speakers = 1,
                SizeBytes = size,
                ImportedUtc = DateTime.UtcNow,
                GptFile = "gpt.ckpt",
                SovitsFile = "sovits.pth",
                RefAudioFile = refFile,
                RefText = r.RefText.Trim(),
                RefLang = r.RefLang
            };

            // Try one line when GPT-SoVITS is there (or can be started); otherwise keep it and say so.
            string? warning = null;
            var status = await Gsv.GetStatusAsync();
            if (status.Reachable || status.CanLaunch)
            {
                SetImportStage(status.Reachable ? "checking" : "starting");
                var voice = new GptSovitsVoice(
                    Path.Combine(target, info.GptFile), Path.Combine(target, info.SovitsFile), Path.Combine(target, refFile),
                    info.RefText, info.RefLang, "auto");
                string probe = Path.Combine(target, ".check.wav");
                await Gsv.SynthesizeAsync(voice, r.RefLang == "en" ? "Hello." : r.RefLang == "ja" ? "こんにちは。" : "你好。", 1f, probe);
                File.Delete(probe);
            }
            else
            {
                warning = BackendText.L(
                    "模型已导入，但 GPT-SoVITS 未运行，启动后再试听。",
                    "Imported, but GPT-SoVITS isn't running — start it to preview.");
            }

            File.WriteAllText(Path.Combine(target, CustomInfoFile), JsonSerializer.Serialize(info, InfoJson));
            return (info.Name, warning);
        }
        catch
        {
            try { if (Directory.Exists(target)) Directory.Delete(target, recursive: true); } catch { }
            throw;
        }
    }

    private static async Task CopyAsync(string from, string to)
    {
        await using var src = File.OpenRead(from);
        await using var dst = File.Create(to);
        await src.CopyToAsync(dst);
    }

    /// <summary>Length of an audio file in seconds, or 0 when it can't be read here (GPT-SoVITS will say).</summary>
    private static double AudioSeconds(string path)
    {
        try
        {
            using var reader = new NAudio.Wave.AudioFileReader(path);
            return reader.TotalTime.TotalSeconds;
        }
        catch
        {
            return 0;
        }
    }

    public void RemoveCustom(string id)
    {
        if (!IsSafeId(id)) throw new ArgumentException(BackendText.L("模型编号无效。", "Invalid model ID."));
        _synthLock.Wait();
        try
        {
            if (_loaded?.PackId == CustomPrefix + id) UnloadModel();
            string dir = CustomDir(id);
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
        finally
        {
            _synthLock.Release();
        }
        CustomChanged?.Invoke();
        StateChanged?.Invoke();
    }

    public void RenameCustom(string id, string name)
    {
        if (!IsSafeId(id)) throw new ArgumentException(BackendText.L("模型编号无效。", "Invalid model ID."));
        string dir = CustomDir(id);
        string? file = FindCustomInfoFile(dir);
        if (file is null) throw new InvalidDataException(BackendText.L("模型信息损坏。", "Model metadata is corrupted."));
        var info = JsonSerializer.Deserialize<CustomModelInfo>(File.ReadAllText(file))
                   ?? throw new InvalidDataException(BackendText.L("模型信息损坏。", "Model metadata is corrupted."));
        info.Name = CleanName(name);
        File.WriteAllText(Path.Combine(dir, CustomInfoFile), JsonSerializer.Serialize(info, InfoJson));
        CustomChanged?.Invoke();
        StateChanged?.Invoke();
    }

    /// <summary>
    /// Works out which files make up a model. VITS (including converted Piper voices) needs a model
    /// .onnx and tokens.txt, usually a lexicon and rule .fst files; Kokoro adds voices.bin.
    /// </summary>
    public static ModelSpec DetectModel(string dir)
    {
        var files = Directory.GetFiles(dir);
        string? Find(string name) => files.FirstOrDefault(f => string.Equals(Path.GetFileName(f), name, StringComparison.OrdinalIgnoreCase));

        var onnx = files.Where(f => f.EndsWith(".onnx", StringComparison.OrdinalIgnoreCase)).ToList();
        if (onnx.Count == 0) throw new InvalidDataException(BackendText.L("没找到 .onnx 模型文件。", "No .onnx model file found."));
        string tokens = Find("tokens.txt") ?? throw new InvalidDataException(
            BackendText.L(
                "缺少 tokens.txt（非 sherpa-onnx 格式；原始 Piper 模型需先转换）。",
                "Missing tokens.txt (not sherpa-onnx format; raw Piper models must be converted first)."));
        if (onnx.Any(f => Path.GetFileName(f).Contains("vocoder", StringComparison.OrdinalIgnoreCase) || Path.GetFileName(f).Contains("vocos", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException(BackendText.L(
                "暂不支持需独立声码器的模型（如 Matcha），仅支持 VITS / Kokoro。",
                "Models needing a separate vocoder (like Matcha) aren't supported; only VITS and Kokoro work."));

        string? voices = Find("voices.bin");
        string model = Find("model.onnx")
                       ?? onnx.OrderByDescending(f => new FileInfo(f).Length).First();

        var lexicons = files.Where(f => Path.GetFileName(f).StartsWith("lexicon", StringComparison.OrdinalIgnoreCase) && f.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
                            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                            .ToList();
        // Kokoro packs carry both US and UK English lexicons; one English lexicon is enough.
        if (lexicons.Any(f => Path.GetFileName(f).Contains("us-en", StringComparison.OrdinalIgnoreCase)))
            lexicons.RemoveAll(f => Path.GetFileName(f).Contains("gb-en", StringComparison.OrdinalIgnoreCase));

        // Text rules run in order: pronunciation first, then dates and numbers, then anything else.
        static int Rank(string f)
        {
            string n = Path.GetFileName(f).ToLowerInvariant();
            return n.StartsWith("phone") ? 0 : n.StartsWith("date") ? 1 : n.StartsWith("number") ? 2 : 3;
        }
        var fsts = files.Where(f => f.EndsWith(".fst", StringComparison.OrdinalIgnoreCase))
                        .OrderBy(Rank).ThenBy(f => f, StringComparer.OrdinalIgnoreCase)
                        .ToArray();

        string? espeakDir = Path.Combine(dir, "espeak-ng-data");
        if (!Directory.Exists(espeakDir)) espeakDir = null;

        return new ModelSpec(voices is null ? "vits" : "kokoro", model, voices, tokens, [.. lexicons], fsts, espeakDir);
    }

    private static void CopyDirectoryRecursive(string sourceDir, string targetDir)
    {
        Directory.CreateDirectory(targetDir);
        foreach (var file in Directory.GetFiles(sourceDir))
        {
            File.Copy(file, Path.Combine(targetDir, Path.GetFileName(file)), overwrite: true);
        }
        foreach (var subDir in Directory.GetDirectories(sourceDir))
        {
            CopyDirectoryRecursive(subDir, Path.Combine(targetDir, Path.GetFileName(subDir)));
        }
    }

    private static List<string> FilesToKeep(string dir, ModelSpec spec)
    {
        var keep = new List<string> { spec.Model, spec.Tokens };
        if (spec.Voices is not null) keep.Add(spec.Voices);
        keep.AddRange(spec.Lexicons);
        keep.AddRange(spec.RuleFsts);
        // Speaker names and the model's own license / card travel with it.
        foreach (var extra in new[] { "speakers.txt", "LICENSE", "LICENSE.txt", "MODEL_CARD", "README.md" })
        {
            string f = Path.Combine(dir, extra);
            if (File.Exists(f)) keep.Add(f);
        }
        return [.. keep.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    private static string FindModelFolder(string root)
    {
        var candidates = Directory.EnumerateFiles(root, "tokens.txt", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 4 })
                                  .Select(Path.GetDirectoryName)
                                  .Distinct()
                                  .ToList();
        return candidates.Count switch
        {
            0 => throw new InvalidDataException(BackendText.L("压缩包里没找到模型（缺少 tokens.txt）。", "No model found in archive (missing tokens.txt).")),
            1 => candidates[0]!,
            _ => throw new InvalidDataException(BackendText.L("压缩包里有多个模型，请分开导入。", "Archive contains multiple models; please import them separately."))
        };
    }

    private static string ArchiveBaseName(string path)
    {
        string name = Path.GetFileName(path);
        foreach (var ext in new[] { ".tar.bz2", ".tar.gz", ".tgz", ".zip", ".tar", ".7z" })
        {
            if (name.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) return name[..^ext.Length];
        }
        return Path.GetFileNameWithoutExtension(name);
    }

    private static string CleanName(string name)
    {
        name = new string(name.Where(c => !char.IsControl(c)).ToArray()).Trim();
        foreach (var prefix in new[] { "sherpa-onnx-", "vits-piper-", "vits-" })
        {
            if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && name.Length > prefix.Length) name = name[prefix.Length..];
        }
        if (name.Length > 40) name = name[..40];
        return name.Length == 0 ? BackendText.L("导入的模型", "Imported Model") : name;
    }

    private static bool IsSafeId(string id) => id.Length is > 0 and <= 32 && id.All(char.IsAsciiLetterOrDigit);

    /// <summary>Runs <c>SideMic.exe --tts-check runtime model</c>: a crash there can't take this process down.</summary>
    private async Task<int> CheckInChildProcess(string modelDir)
    {
        string exe = Environment.ProcessPath ?? throw new InvalidOperationException(BackendText.L("找不到程序路径。", "Executable path not found."));
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8
        };
        psi.ArgumentList.Add("--tts-check");
        psi.ArgumentList.Add(_runtimeDir);
        psi.ArgumentList.Add(modelDir);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException(BackendText.L("无法启动模型检查。", "Failed to start model check process."));
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        string output;
        try
        {
            output = await p.StandardOutput.ReadToEndAsync(timeout.Token);
            await p.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(entireProcessTree: true); } catch { }
            throw new InvalidDataException(BackendText.L("模型加载超时。", "Model loading timed out."));
        }
        var line = output.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.StartsWith("speakers=", StringComparison.Ordinal));
        if (p.ExitCode != 0 || line is null || !int.TryParse(line["speakers=".Length..], out int speakers))
        {
            var err = output.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.StartsWith("error=", StringComparison.Ordinal));
            throw new InvalidDataException(err is not null
                ? err["error=".Length..]
                : BackendText.L("模型加载失败：格式不兼容或文件损坏。", "Failed to load model: incompatible format or corrupted file."));
        }
        return speakers;
    }

    /// <summary>
    /// The child side of <see cref="CheckInChildProcess"/>: load the model, say one short line, report.
    /// Returns the process exit code.
    /// </summary>
    public static int RunModelCheck(string runtimeDir, string modelDir)
    {
        // Bytes straight to stdout as UTF-8; the console code page (often GBK) would garble the message.
        using var output = new StreamWriter(Console.OpenStandardOutput(), new System.Text.UTF8Encoding(false));
        try
        {
            var native = new Native(runtimeDir);
            using var model = new LoadedModel(native, "check", DetectModel(modelDir));
            var (samples, _) = model.Generate("你好", 0, 1f);
            if (samples.Length == 0)
            {
                (samples, _) = model.Generate("Hello.", 0, 1f);
            }
            if (samples.Length == 0)
            {
                throw new InvalidDataException(BackendText.L("模型未能生成音频，可能缺少词表或 espeak-ng-data。", "Model produced no audio — lexicon or espeak-ng-data may be missing."));
            }
            output.WriteLine($"speakers={model.Speakers}");
            return 0;
        }
        catch (Exception ex)
        {
            output.WriteLine($"error={ex.Message.ReplaceLineEndings(" ")}");
            return 1;
        }
    }

    /// <summary>In-process check for tests and tools; the app itself uses a child process.</summary>
    public Task<int> CheckInProcess(string modelDir)
    {
        _native ??= new Native(_runtimeDir);
        using var model = new LoadedModel(_native, "check", DetectModel(modelDir));
        return Task.FromResult(model.Speakers);
    }
}
