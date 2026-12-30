using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Text.Json.Nodes;
using SideMic.App.Models;

namespace SideMic.App.SystemIntegration;

public sealed class ConfigStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    /// <summary>The folder under %APPDATA% this app keeps its data in.</summary>
    private const string DataFolderName = "SideMic";

    /// <summary>Where VoxDeck kept its data before the rename; moved over on the first run.</summary>
    private const string LegacyDataFolderName = "VoxDeck";

    /// <summary>
    /// Holds the audio library's folder when it is not the data folder. Kept apart from settings.json so restoring
    /// a backup from another PC never points this one at a folder that does not exist here.
    /// </summary>
    private const string LibraryPointerFileName = "library-location.txt";

    private const string LibraryFileName = "library.json";
    private const string ClipsFolderName = "clips";
    private const string BackupManifestName = "sidemic-backup.json";
    private const int KeptRestoreSnapshots = 5;

    private readonly object _ioLock = new();

    /// <summary>Settings, downloaded models, caches and the browser profile: everything that belongs to this install.</summary>
    public string DataDirectory { get; }
    public string SettingsPath { get; }

    /// <summary>
    /// The audio library: library.json plus the clips folder of copied audio. Defaults to the data folder, but can
    /// live anywhere (another drive, a synced folder) so the sounds are kept apart from the program.
    /// </summary>
    public string LibraryDirectory { get; private set; }
    public string DefaultLibraryDirectory => DataDirectory;
    public string LibraryPath => Path.Combine(LibraryDirectory, LibraryFileName);
    public string ClipsDirectory => Path.Combine(LibraryDirectory, ClipsFolderName);

    /// <summary>Set when the chosen library folder was unreachable at startup (an unplugged drive, say).</summary>
    public string? LibraryLocationError { get; private set; }

    private string LibraryPointerPath => Path.Combine(DataDirectory, LibraryPointerFileName);

    public ConfigStore(string? explicitDataDirectory = null)
        : this(explicitDataDirectory, Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData))
    {
    }

    /// <summary>Tests pass a stand-in for %APPDATA% to exercise the move from the old VoxDeck folder.</summary>
    internal ConfigStore(string? explicitDataDirectory, string appDataRoot)
    {
        string? migratedFrom = null;
        if (!string.IsNullOrWhiteSpace(explicitDataDirectory))
        {
            DataDirectory = explicitDataDirectory;
        }
        else
        {
            var portableFlag = Path.Combine(AppContext.BaseDirectory, "portable.flag");
            DataDirectory = File.Exists(portableFlag)
                ? Path.Combine(AppContext.BaseDirectory, "data")
                : ResolveAppDataDirectory(appDataRoot, out migratedFrom);
        }

        Directory.CreateDirectory(DataDirectory);
        SettingsPath = Path.Combine(DataDirectory, "settings.json");

        if (migratedFrom is not null)
        {
            RebaseMigratedLibrary(Path.Combine(DataDirectory, LibraryFileName), DataDirectory, migratedFrom);
        }

        LibraryDirectory = ResolveLibraryDirectory(out string? locationError);
        LibraryLocationError = locationError;
        Directory.CreateDirectory(ClipsDirectory);
    }

    /// <summary>
    /// Reads the library pointer. A folder that cannot be reached falls back to the default for this session without
    /// forgetting the choice, so the library comes back once the drive does.
    /// </summary>
    private string ResolveLibraryDirectory(out string? error)
    {
        error = null;
        string? configured = ReadLibraryPointer();
        if (configured is null) return DefaultLibraryDirectory;
        try
        {
            if (Directory.Exists(configured)) return configured;
            error = configured;
        }
        catch
        {
            error = configured;
        }
        return DefaultLibraryDirectory;
    }

    private string? ReadLibraryPointer()
    {
        try
        {
            if (!File.Exists(LibraryPointerPath)) return null;
            string raw = File.ReadAllText(LibraryPointerPath).Trim();
            if (raw.Length == 0) return null;
            // Portable installs store a path relative to the data folder so the whole thing can move together.
            return Path.GetFullPath(Path.IsPathRooted(raw) ? raw : Path.Combine(DataDirectory, raw));
        }
        catch
        {
            return null;
        }
    }

    private void WriteLibraryPointer(string directory)
    {
        if (SamePath(directory, DefaultLibraryDirectory))
        {
            if (File.Exists(LibraryPointerPath)) File.Delete(LibraryPointerPath);
            return;
        }
        string relative = Path.GetRelativePath(DataDirectory, directory);
        bool inside = !relative.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(relative);
        File.WriteAllText(LibraryPointerPath, inside ? relative : Path.GetFullPath(directory));
    }

    internal static bool SamePath(string a, string b) =>
        string.Equals(
            Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            StringComparison.OrdinalIgnoreCase);

    internal static bool IsUnder(string path, string root)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try
        {
            string prefix = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                            + Path.DirectorySeparatorChar;
            return Path.GetFullPath(path).StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// %APPDATA%\SideMic. The first time it is needed, a VoxDeck folder is moved there (or copied when the old
    /// app still holds files open) and reported through <paramref name="migratedFrom"/>. A SideMic folder that
    /// already has settings or a library in it is never touched.
    /// </summary>
    internal static string ResolveAppDataDirectory(string appDataRoot, out string? migratedFrom)
    {
        migratedFrom = null;
        string current = Path.Combine(appDataRoot, DataFolderName);
        string legacy = Path.Combine(appDataRoot, LegacyDataFolderName);
        if (!Directory.Exists(legacy) || HasData(current)) return current;

        try
        {
            Directory.Move(legacy, current);
            migratedFrom = legacy;
        }
        catch
        {
            // The old app is running: take what can be read instead of starting empty. It keeps its copy.
            if (CopyDirectory(legacy, current)) migratedFrom = legacy;
        }
        return current;
    }

    private static bool HasData(string directory) =>
        File.Exists(Path.Combine(directory, "settings.json")) || File.Exists(Path.Combine(directory, "library.json"));

    /// <summary>Copies a data folder, skipping the WebView2 profile (locked while the old app runs, and rebuilt anyway).</summary>
    private static bool CopyDirectory(string source, string destination)
    {
        try
        {
            Directory.CreateDirectory(destination);
            foreach (string file in Directory.GetFiles(source))
            {
                try { File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), overwrite: true); }
                catch { /* in use: the new app starts without that file */ }
            }
            foreach (string dir in Directory.GetDirectories(source))
            {
                if (string.Equals(Path.GetFileName(dir), "webview2", StringComparison.OrdinalIgnoreCase)) continue;
                CopyDirectory(dir, Path.Combine(destination, Path.GetFileName(dir)));
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Clip paths in the library are absolute, so a library that came from the old folder still points there:
    /// move the ones under it to the new folder and leave every other path alone.
    /// </summary>
    internal static void RebaseMigratedLibrary(string libraryPath, string dataDirectory, string legacyDirectory)
    {
        if (!File.Exists(libraryPath)) return;
        try
        {
            var library = JsonSerializer.Deserialize<LibraryData>(File.ReadAllText(libraryPath), JsonOptions);
            if (library is null) return;
            bool changed = false;
            foreach (var clip in library.Clips)
            {
                string rebased = RebasePath(clip.FilePath, legacyDirectory, dataDirectory);
                if (rebased == clip.FilePath) continue;
                clip.FilePath = rebased;
                changed = true;
            }
            if (changed) WriteAtomicJson(libraryPath, library);
        }
        catch
        {
            // Unreadable: LoadLibrary backs the file up and starts a fresh library.
        }
    }

    internal static string RebasePath(string path, string oldRoot, string newRoot)
    {
        if (string.IsNullOrWhiteSpace(path)) return path;
        string prefix = Path.GetFullPath(oldRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                        + Path.DirectorySeparatorChar;
        return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? Path.Combine(newRoot, path[prefix.Length..])
            : path;
    }

    public AppSettings LoadSettings()
    {
        lock (_ioLock)
        {
            if (!File.Exists(SettingsPath))
            {
                // First start: speak the language Windows speaks; the onboarding wizard can still change it.
                var def = new AppSettings { Language = SystemLanguage() };
                SaveSettings(def);
                return def;
            }

            try
            {
                var json = File.ReadAllText(SettingsPath);
                return DeserializeSettings(json) ?? new AppSettings();
            }
            catch
            {
                BackupCorruptFile(SettingsPath);
                return new AppSettings();
            }
        }
    }

    /// <summary>
    /// Deserializes settings and migrates files written before <see cref="AppSettings.CloseBehavior"/> existed:
    /// the old <c>minimizeToTray</c> flag maps to MinimizeToTray / Exit so upgrading keeps the user's close behavior.
    /// </summary>
    internal static AppSettings? DeserializeSettings(string json)
    {
        var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
        if (settings is null) return null;

        if (JsonNode.Parse(json) is JsonObject obj &&
            !obj.Any(kv => string.Equals(kv.Key, "closeBehavior", StringComparison.OrdinalIgnoreCase)))
        {
            settings.CloseBehavior = settings.MinimizeToTray ? CloseBehavior.MinimizeToTray : CloseBehavior.Exit;
        }

        settings.PadDensity = AppSettings.NormalizePadDensity(settings.PadDensity);
        settings.AppAudioApps = AppSettings.NormalizeAppAudioApps(settings.AppAudioApps);
        return settings;
    }

    public void SaveSettings(AppSettings settings)
    {
        lock (_ioLock)
        {
            WriteAtomicJson(SettingsPath, settings);
        }
    }

    public LibraryData LoadLibrary()
    {
        lock (_ioLock)
        {
            if (!File.Exists(LibraryPath))
            {
                var def = CreateDefaultLibrary();
                // Do not write an empty library into the default folder while the chosen drive is unreachable.
                if (LibraryLocationError is null) SaveLibrary(def);
                return def;
            }

            try
            {
                var json = File.ReadAllText(LibraryPath);
                var data = JsonSerializer.Deserialize<LibraryData>(json, JsonOptions) ?? CreateDefaultLibrary();
                EnsureDefaultCategories(data);
                bool rebased = RebaseMovedLibrary(data, LibraryDirectory);
                bool recolored = ClipColors.Normalize(data);
                if (rebased || recolored) SaveLibrary(data);
                return data;
            }
            catch
            {
                BackupCorruptFile(LibraryPath);
                return CreateDefaultLibrary();
            }
        }
    }

    public void SaveLibrary(LibraryData library)
    {
        lock (_ioLock)
        {
            EnsureDefaultCategories(library);
            library.LibraryRoot = LibraryDirectory;
            WriteAtomicJson(LibraryPath, library);
        }
    }

    /// <summary>
    /// The library folder was moved or synced from elsewhere: point clips that lived under its old location at the
    /// same files under the new one. A clip is only moved when that helps (the new file exists or the old one is gone).
    /// </summary>
    internal static bool RebaseMovedLibrary(LibraryData library, string libraryDirectory)
    {
        string? oldRoot = library.LibraryRoot;
        if (string.IsNullOrWhiteSpace(oldRoot) || SamePath(oldRoot, libraryDirectory)) return false;
        foreach (var clip in library.Clips)
        {
            string rebased = RebasePath(clip.FilePath, oldRoot, libraryDirectory);
            if (rebased == clip.FilePath) continue;
            if (!File.Exists(rebased) && File.Exists(clip.FilePath)) continue;
            clip.FilePath = rebased;
        }
        library.LibraryRoot = libraryDirectory;
        return true;
    }

    public string CopyFileToLibrary(string sourcePath) => CopyFileInto(sourcePath, ClipsDirectory);

    private static string CopyFileInto(string sourcePath, string directory)
    {
        Directory.CreateDirectory(directory);
        var ext = Path.GetExtension(sourcePath);
        var baseName = Path.GetFileNameWithoutExtension(sourcePath);
        var safeName = string.Concat(baseName.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        var destPath = Path.Combine(directory, $"{safeName}_{Guid.NewGuid().ToString("N")[..6]}{ext}");
        File.Copy(sourcePath, destPath, overwrite: false);
        return destPath;
    }

    // ── Library maintenance ────────────────────────────────────────────────────────────────────────────────

    public LibraryInfo GetLibraryInfo(LibraryData library)
    {
        lock (_ioLock)
        {
            var info = new LibraryInfo
            {
                Directory = LibraryDirectory,
                DefaultDirectory = DefaultLibraryDirectory,
                IsDefault = SamePath(LibraryDirectory, DefaultLibraryDirectory),
                LocationError = LibraryLocationError,
                ClipCount = library.Clips.Count,
            };

            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var clip in library.Clips)
            {
                if (!File.Exists(clip.FilePath))
                {
                    info.MissingCount++;
                    info.MissingClipIds.Add(clip.Id);
                    continue;
                }
                used.Add(Path.GetFullPath(clip.FilePath));
                if (!IsUnder(clip.FilePath, LibraryDirectory)) info.ExternalCount++;
            }

            foreach (var file in EnumerateClipFiles())
            {
                long size = SafeLength(file);
                info.LibraryBytes += size;
                if (used.Contains(file)) continue;
                info.UnusedCount++;
                info.UnusedBytes += size;
            }
            return info;
        }
    }

    private IEnumerable<string> EnumerateClipFiles()
    {
        if (!Directory.Exists(ClipsDirectory)) return [];
        try
        {
            return Directory.EnumerateFiles(ClipsDirectory, "*", SearchOption.AllDirectories)
                .Select(Path.GetFullPath)
                .ToList();
        }
        catch
        {
            return [];
        }
    }

    private static long SafeLength(string file)
    {
        try { return new FileInfo(file).Length; }
        catch { return 0; }
    }

    /// <summary>
    /// Moves the library (library.json and every file in the clips folder) to <paramref name="targetDirectory"/>
    /// and remembers it. Copies first and only removes the old files once everything arrived, so a failure part way
    /// leaves the library where it was.
    /// </summary>
    public LibraryData MoveLibrary(LibraryData library, string targetDirectory)
    {
        lock (_ioLock)
        {
            string target = Path.GetFullPath(targetDirectory);
            if (SamePath(target, LibraryDirectory))
                throw new InvalidOperationException(BackendText.L("音频库已经在这个文件夹里。", "The library is already in this folder."));
            if (IsUnder(target, ClipsDirectory) || SamePath(target, ClipsDirectory))
                throw new InvalidOperationException(BackendText.L("不能把音频库移到它自己的子文件夹里。", "The library can't move into one of its own folders."));
            if (File.Exists(Path.Combine(target, LibraryFileName)))
                throw new InvalidOperationException(BackendText.L(
                    "这个文件夹里已经有一个音频库。要使用它，请选「打开已有音频库」。",
                    "This folder already holds a library. To use it, choose Open existing library."));

            string oldClips = ClipsDirectory;
            string oldLibraryFile = LibraryPath;
            string newClips = Path.Combine(target, ClipsFolderName);
            Directory.CreateDirectory(newClips);

            var copied = new List<string>();
            foreach (var file in EnumerateClipFiles())
            {
                string dest = Path.Combine(newClips, Path.GetRelativePath(oldClips, file));
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(file, dest, overwrite: true);
                copied.Add(file);
            }

            var moved = new LibraryData
            {
                Categories = library.Categories,
                Clips = library.Clips.Select(c => c.Clone()).ToList(),
            };
            foreach (var clip in moved.Clips) clip.FilePath = RebasePath(clip.FilePath, oldClips, newClips);
            EnsureDefaultCategories(moved);
            moved.LibraryRoot = target;
            WriteAtomicJson(Path.Combine(target, LibraryFileName), moved);

            WriteLibraryPointer(target);
            LibraryDirectory = target;
            LibraryLocationError = null;

            // Old copies go only after the new library is written. Files still held open (a sound playing) stay.
            foreach (var file in copied)
            {
                try { File.Delete(file); } catch { }
            }
            DeleteEmptyDirectories(oldClips);
            try { File.Delete(oldLibraryFile); } catch { }

            return moved;
        }
    }

    /// <summary>Switches to a library that already exists in <paramref name="directory"/>; the current one stays where it is.</summary>
    public LibraryData OpenLibrary(string directory)
    {
        lock (_ioLock)
        {
            string target = Path.GetFullPath(directory);
            if (!File.Exists(Path.Combine(target, LibraryFileName)))
                throw new InvalidOperationException(BackendText.L(
                    "这个文件夹里没有音频库（library.json）。",
                    "There is no library (library.json) in this folder."));
            WriteLibraryPointer(target);
            LibraryDirectory = target;
            LibraryLocationError = null;
            Directory.CreateDirectory(ClipsDirectory);
            return LoadLibrary();
        }
    }

    /// <summary>
    /// Copies every audio file that lives outside the library into it and points the sounds at the copies, so the
    /// library no longer depends on where the originals are. Returns how many sounds changed.
    /// </summary>
    public int ConsolidateExternalFiles(LibraryData library)
    {
        lock (_ioLock)
        {
            var copies = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string importedDir = Path.Combine(ClipsDirectory, "imported");
            int changed = 0;
            foreach (var clip in library.Clips)
            {
                if (!File.Exists(clip.FilePath) || IsUnder(clip.FilePath, LibraryDirectory)) continue;
                string source = Path.GetFullPath(clip.FilePath);
                if (!copies.TryGetValue(source, out var dest))
                {
                    dest = CopyFileInto(source, importedDir);
                    copies[source] = dest;
                }
                clip.FilePath = dest;
                changed++;
            }
            return changed;
        }
    }

    private static readonly Regex CopySuffix = new(@"_[0-9a-f]{6}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// Finds missing audio files again by name under <paramref name="folder"/> (searched recursively). Copies made on
    /// import carry a short random suffix, so those also match the original file name without it.
    /// </summary>
    public (int Relinked, int StillMissing) RelinkMissingFiles(LibraryData library, string folder)
    {
        var byName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var file in Directory.EnumerateFiles(folder, "*", new EnumerationOptions
                     {
                         RecurseSubdirectories = true,
                         IgnoreInaccessible = true,
                     }))
            {
                byName.TryAdd(Path.GetFileName(file), file);
            }
        }
        catch
        {
            // A folder that can't be listed simply matches nothing.
        }

        int relinked = 0, stillMissing = 0;
        foreach (var clip in library.Clips)
        {
            if (File.Exists(clip.FilePath)) continue;
            string name = Path.GetFileName(clip.FilePath);
            string stripped = CopySuffix.Replace(Path.GetFileNameWithoutExtension(name), string.Empty) + Path.GetExtension(name);
            if (byName.TryGetValue(name, out var found) || byName.TryGetValue(stripped, out found))
            {
                clip.FilePath = found;
                relinked++;
            }
            else
            {
                stillMissing++;
            }
        }
        return (relinked, stillMissing);
    }

    /// <summary>
    /// Removes files in the clips folder that no sound uses (left behind by deleted sounds). They go to the Recycle
    /// Bin by default, so a sound deleted by mistake can still be recovered from there.
    /// </summary>
    public (int Count, long Bytes) RemoveUnusedFiles(LibraryData library, Action<string>? delete = null)
    {
        lock (_ioLock)
        {
            delete ??= SendToRecycleBin;
            var used = new HashSet<string>(
                library.Clips.Where(c => !string.IsNullOrWhiteSpace(c.FilePath)).Select(c => SafeFullPath(c.FilePath)),
                StringComparer.OrdinalIgnoreCase);
            int count = 0;
            long bytes = 0;
            foreach (var file in EnumerateClipFiles())
            {
                if (used.Contains(file)) continue;
                long size = SafeLength(file);
                try
                {
                    delete(file);
                    count++;
                    bytes += size;
                }
                catch
                {
                    // In use or protected: leave it.
                }
            }
            DeleteEmptyDirectories(ClipsDirectory, keepRoot: true);
            return (count, bytes);
        }
    }

    private static string SafeFullPath(string path)
    {
        try { return Path.GetFullPath(path); }
        catch { return path; }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperationW(ref SHFILEOPSTRUCT lpFileOp);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        public int fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    private const uint FO_DELETE = 0x0003;
    private const ushort FOF_SILENT = 0x0004;
    private const ushort FOF_NOCONFIRMATION = 0x0010;
    private const ushort FOF_ALLOWUNDO = 0x0040;
    private const ushort FOF_NOERRORUI = 0x0400;

    private static void SendToRecycleBin(string file)
    {
        var op = new SHFILEOPSTRUCT
        {
            wFunc = FO_DELETE,
            pFrom = file + "\0\0",
            fFlags = (ushort)(FOF_ALLOWUNDO | FOF_SILENT | FOF_NOCONFIRMATION | FOF_NOERRORUI)
        };
        int res = SHFileOperationW(ref op);
        if (res != 0 || op.fAnyOperationsAborted != 0)
        {
            throw new IOException($"Could not move '{file}' to Recycle Bin (error {res}).");
        }
    }

    private static void DeleteEmptyDirectories(string root, bool keepRoot = false)
    {
        try
        {
            if (!Directory.Exists(root)) return;
            foreach (var dir in Directory.GetDirectories(root)) DeleteEmptyDirectories(dir);
            if (!keepRoot && !Directory.EnumerateFileSystemEntries(root).Any()) Directory.Delete(root);
        }
        catch
        {
            // Best effort tidy-up only.
        }
    }

    public void ExportBackupZip(string zipPath, bool includeAudioFiles)
    {
        lock (_ioLock)
        {
            var settings = LoadSettings();
            var library = LoadLibrary();
            var tempZip = zipPath + ".tmp";
            if (File.Exists(tempZip)) File.Delete(tempZip);

            try
            {
                using (var archive = ZipFile.Open(tempZip, ZipArchiveMode.Create))
                {
                    var manifestEntry = archive.CreateEntry(BackupManifestName);
                    using (var s = manifestEntry.Open())
                    {
                        JsonSerializer.Serialize(s, new
                        {
                            format = 2,
                            createdUtc = DateTime.UtcNow,
                            appVersion = typeof(ConfigStore).Assembly.GetName().Version?.ToString(),
                            includesAudio = includeAudioFiles,
                        }, JsonOptions);
                    }

                    var settingsEntry = archive.CreateEntry("settings.json");
                    using (var s = settingsEntry.Open())
                    {
                        JsonSerializer.Serialize(s, settings, JsonOptions);
                    }

                    var exportLib = new LibraryData
                    {
                        Categories = library.Categories,
                        Clips = library.Clips.Select(c => c.Clone()).ToList()
                    };

                    if (includeAudioFiles)
                    {
                        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        var exported = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        foreach (var clip in exportLib.Clips)
                        {
                            if (!File.Exists(clip.FilePath)) continue;
                            var fileName = Path.GetFileName(clip.FilePath);
                            // Several sounds can share one file (duplicates): store it once.
                            if (exported.TryGetValue(Path.GetFullPath(clip.FilePath), out var already))
                            {
                                clip.FilePath = already;
                                continue;
                            }
                            if (!usedNames.Add(fileName))
                            {
                                fileName = $"{clip.Id}_{fileName}";
                                usedNames.Add(fileName);
                            }
                            var entryPath = $"audio/{fileName}";
                            archive.CreateEntryFromFile(clip.FilePath, entryPath);
                            exported[Path.GetFullPath(clip.FilePath)] = entryPath;
                            clip.FilePath = entryPath;
                        }
                    }

                    var libEntry = archive.CreateEntry("library.json");
                    using (var s = libEntry.Open())
                    {
                        JsonSerializer.Serialize(s, exportLib, JsonOptions);
                    }
                }

                File.Move(tempZip, zipPath, overwrite: true);
            }
            catch
            {
                try { if (File.Exists(tempZip)) File.Delete(tempZip); } catch { }
                throw;
            }
        }
    }

    /// <summary>
    /// Restores a backup. The current settings and library are snapshotted first (data folder\backups), restored
    /// audio never overwrites a different file of the same name, and settings that only make sense on this PC
    /// (audio devices, paired phones, autostart) are kept as they are.
    /// </summary>
    public (AppSettings Settings, LibraryData Library) ImportBackupZip(string zipPath)
    {
        lock (_ioLock)
        {
            using var archive = ZipFile.OpenRead(zipPath);
            var settingsEntry = archive.GetEntry("settings.json");
            var libEntry = archive.GetEntry(LibraryFileName);
            if (settingsEntry is null && libEntry is null)
            {
                throw new InvalidDataException(BackendText.L(
                    "这不是 SideMic 备份文件，里面没有设置或音频库。",
                    "Not a SideMic backup: no settings or library found."));
            }

            AppSettings current = LoadSettings();
            AppSettings settings = current;
            if (settingsEntry is not null)
            {
                using var s = settingsEntry.Open();
                using var reader = new StreamReader(s);
                settings = DeserializeSettings(reader.ReadToEnd()) ?? current;
                KeepMachineSettings(settings, current);
            }

            LibraryData library = LoadLibrary();
            if (libEntry is not null)
            {
                using var s = libEntry.Open();
                library = JsonSerializer.Deserialize<LibraryData>(s, JsonOptions) ?? library;
            }

            SnapshotBeforeRestore();

            string restoreDir = Path.Combine(ClipsDirectory, "restored");
            var extracted = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var clip in library.Clips)
            {
                if (!clip.FilePath.StartsWith("audio/", StringComparison.OrdinalIgnoreCase)) continue;
                if (extracted.TryGetValue(clip.FilePath, out var done))
                {
                    clip.FilePath = done;
                    continue;
                }
                var audioEntry = archive.GetEntry(clip.FilePath);
                if (audioEntry is null) continue;
                string fileName = Path.GetFileName(clip.FilePath);
                if (string.IsNullOrWhiteSpace(fileName)) continue;
                Directory.CreateDirectory(restoreDir);
                string destFile = UniqueRestorePath(restoreDir, fileName, audioEntry);
                if (!IsUnder(destFile, restoreDir)) continue;
                if (!File.Exists(destFile)) audioEntry.ExtractToFile(destFile);
                extracted[clip.FilePath] = destFile;
                clip.FilePath = destFile;
            }

            EnsureDefaultCategories(library);
            ClipColors.Normalize(library);
            RebaseMovedLibrary(library, LibraryDirectory);
            library.LibraryRoot = LibraryDirectory;
            WriteAtomicJson(SettingsPath, settings);
            WriteAtomicJson(LibraryPath, library);
            return (settings, library);
        }
    }

    /// <summary>Device choices, paired phones, autostart and local tool folders belong to this PC, not the backup.</summary>
    internal static void KeepMachineSettings(AppSettings restored, AppSettings current)
    {
        restored.TargetVirtualMicId = current.TargetVirtualMicId;
        restored.TargetVirtualRenderId = current.TargetVirtualRenderId;
        restored.ManualRenderMode = current.ManualRenderMode;
        restored.PhysicalMicId = current.PhysicalMicId;
        restored.MonitorDeviceId = current.MonitorDeviceId;
        restored.LaunchOnStartup = current.LaunchOnStartup;
        restored.RemoteToken = current.RemoteToken;
        restored.RemoteDevices = current.RemoteDevices;
        restored.OnboardingCompleted = current.OnboardingCompleted || restored.OnboardingCompleted;
        if (string.IsNullOrWhiteSpace(restored.TtsGsvFolder) || !Directory.Exists(restored.TtsGsvFolder))
        {
            restored.TtsGsvFolder = current.TtsGsvFolder;
        }
    }

    /// <summary>The same file (same name, size, and content hash) is reused; a different file with that name gets a numbered name.</summary>
    private static string UniqueRestorePath(string directory, string fileName, ZipArchiveEntry entry)
    {
        string stem = Path.GetFileNameWithoutExtension(fileName);
        string ext = Path.GetExtension(fileName);
        string candidate = Path.Combine(directory, fileName);
        byte[]? entryHash = null;
        for (int i = 2; File.Exists(candidate); i++)
        {
            if (SafeLength(candidate) == entry.Length)
            {
                entryHash ??= HashEntry(entry);
                if (HashFile(candidate).AsSpan().SequenceEqual(entryHash)) return candidate;
            }
            candidate = Path.Combine(directory, $"{stem} ({i}){ext}");
        }
        return candidate;
    }

    private static byte[] HashEntry(ZipArchiveEntry entry)
    {
        using var s = entry.Open();
        return SHA256.HashData(s);
    }

    private static byte[] HashFile(string path)
    {
        using var fs = File.OpenRead(path);
        return SHA256.HashData(fs);
    }

    /// <summary>Copies settings.json and library.json aside before a restore replaces them; keeps the newest few.</summary>
    private void SnapshotBeforeRestore()
    {
        try
        {
            string root = Path.Combine(DataDirectory, "backups");
            string dir = Path.Combine(root, $"before-restore-{DateTime.Now:yyyyMMdd-HHmmss}");
            Directory.CreateDirectory(dir);
            if (File.Exists(SettingsPath)) File.Copy(SettingsPath, Path.Combine(dir, "settings.json"), overwrite: true);
            if (File.Exists(LibraryPath)) File.Copy(LibraryPath, Path.Combine(dir, LibraryFileName), overwrite: true);
            foreach (var old in Directory.GetDirectories(root, "before-restore-*")
                         .OrderByDescending(d => d, StringComparer.Ordinal)
                         .Skip(KeptRestoreSnapshots))
            {
                try { Directory.Delete(old, recursive: true); } catch { }
            }
        }
        catch
        {
            // The snapshot is a safety net; a restore still proceeds without it.
        }
    }

    private static void BackupCorruptFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return;
            var dir = Path.GetDirectoryName(path) ?? string.Empty;
            var stem = Path.GetFileNameWithoutExtension(path);
            var ext = Path.GetExtension(path);
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            var backup = Path.Combine(dir, $"{stem}.corrupt.{stamp}{ext}");
            File.Copy(path, backup, overwrite: true);
        }
        catch
        {
            // Best effort backup only
        }
    }

    private static void WriteAtomicJson<T>(string path, T data)
    {
        var temp = path + ".tmp";
        var json = JsonSerializer.Serialize(data, JsonOptions);
        File.WriteAllText(temp, json);
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>The UI language that matches Windows' display language: Chinese for any zh-* culture, otherwise English.</summary>
    public static string SystemLanguage(System.Globalization.CultureInfo? culture = null) =>
        (culture ?? System.Globalization.CultureInfo.CurrentUICulture).Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase)
            ? "zh-CN"
            : "en-US";

    /// <summary>Built-in category names, by id, as (Chinese, English).</summary>
    private static readonly Dictionary<string, (string Zh, string En)> DefaultCategoryNames = new()
    {
        ["default"] = ("常用音效", "General"),
        ["gaming"] = ("游戏语音", "Game voice"),
        ["bgm"] = ("氛围背景", "Ambience"),
    };

    private static string DefaultCategoryName(string id) =>
        BackendText.L(DefaultCategoryNames[id].Zh, DefaultCategoryNames[id].En);

    private static LibraryData CreateDefaultLibrary()
    {
        Category Make(string id, int order)
        {
            var cat = new Category { Id = id, Name = DefaultCategoryName(id), Order = order };
            cat.Color = ClipColors.CategoryColor(cat);
            return cat;
        }
        return new()
        {
            Categories = [Make("default", 0), Make("gaming", 1), Make("bgm", 2)],
            Clips = []
        };
    }

    private static void EnsureDefaultCategories(LibraryData data)
    {
        if (data.Categories.Count == 0)
        {
            var def = new Category { Id = "default", Name = DefaultCategoryName("default"), Order = 0 };
            def.Color = ClipColors.CategoryColor(def);
            data.Categories.Add(def);
        }
    }

    /// <summary>
    /// Renames built-in categories to the given language, but only those still carrying a built-in name, so a
    /// category the user renamed keeps its name. Returns whether anything changed.
    /// </summary>
    public static bool LocalizeDefaultCategoryNames(LibraryData data, bool english)
    {
        bool changed = false;
        foreach (var cat in data.Categories)
        {
            if (!DefaultCategoryNames.TryGetValue(cat.Id, out var names)) continue;
            var target = english ? names.En : names.Zh;
            var other = english ? names.Zh : names.En;
            if (cat.Name == other || (cat.Id == "default" && cat.Name == "Favorites" && target != "Favorites"))
            {
                cat.Name = target;
                changed = true;
            }
        }
        return changed;
    }
}
