using System.IO.Compression;
using System.Text.Json;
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

    private readonly object _ioLock = new();
    public string DataDirectory { get; }
    public string SettingsPath { get; }
    public string LibraryPath { get; }
    public string ClipsDirectory { get; }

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
        ClipsDirectory = Path.Combine(DataDirectory, "clips");
        Directory.CreateDirectory(ClipsDirectory);

        SettingsPath = Path.Combine(DataDirectory, "settings.json");
        LibraryPath = Path.Combine(DataDirectory, "library.json");

        if (migratedFrom is not null) RebaseMigratedLibrary(LibraryPath, DataDirectory, migratedFrom);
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
                var def = new AppSettings();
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
                SaveLibrary(def);
                return def;
            }

            try
            {
                var json = File.ReadAllText(LibraryPath);
                var data = JsonSerializer.Deserialize<LibraryData>(json, JsonOptions) ?? CreateDefaultLibrary();
                EnsureDefaultCategories(data);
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
            WriteAtomicJson(LibraryPath, library);
        }
    }

    public string CopyFileToLibrary(string sourcePath)
    {
        var ext = Path.GetExtension(sourcePath);
        var baseName = Path.GetFileNameWithoutExtension(sourcePath);
        var safeName = string.Concat(baseName.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        var destPath = Path.Combine(ClipsDirectory, $"{safeName}_{Guid.NewGuid().ToString("N")[..6]}{ext}");
        File.Copy(sourcePath, destPath, overwrite: true);
        return destPath;
    }

    public void ExportBackupZip(string zipPath, bool includeAudioFiles)
    {
        lock (_ioLock)
        {
            var settings = LoadSettings();
            var library = LoadLibrary();
            var tempZip = zipPath + ".tmp";

            using (var archive = ZipFile.Open(tempZip, ZipArchiveMode.Create))
            {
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
                    foreach (var clip in exportLib.Clips)
                    {
                        if (!File.Exists(clip.FilePath)) continue;
                        var fileName = Path.GetFileName(clip.FilePath);
                        if (!usedNames.Add(fileName))
                        {
                            fileName = $"{clip.Id}_{fileName}";
                            usedNames.Add(fileName);
                        }
                        var entryPath = $"audio/{fileName}";
                        archive.CreateEntryFromFile(clip.FilePath, entryPath);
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
    }

    public (AppSettings Settings, LibraryData Library) ImportBackupZip(string zipPath)
    {
        lock (_ioLock)
        {
            using var archive = ZipFile.OpenRead(zipPath);

            AppSettings settings = LoadSettings();
            var settingsEntry = archive.GetEntry("settings.json");
            if (settingsEntry is not null)
            {
                using var s = settingsEntry.Open();
                using var reader = new StreamReader(s);
                settings = DeserializeSettings(reader.ReadToEnd()) ?? settings;
            }

            LibraryData library = LoadLibrary();
            var libEntry = archive.GetEntry("library.json");
            if (libEntry is not null)
            {
                using var s = libEntry.Open();
                library = JsonSerializer.Deserialize<LibraryData>(s, JsonOptions) ?? library;
            }

            foreach (var clip in library.Clips)
            {
                if (clip.FilePath.StartsWith("audio/", StringComparison.OrdinalIgnoreCase))
                {
                    var audioEntry = archive.GetEntry(clip.FilePath);
                    if (audioEntry is not null)
                    {
                        var destFile = Path.Combine(ClipsDirectory, Path.GetFileName(clip.FilePath));
                        audioEntry.ExtractToFile(destFile, overwrite: true);
                        clip.FilePath = destFile;
                    }
                }
            }

            EnsureDefaultCategories(library);
            WriteAtomicJson(SettingsPath, settings);
            WriteAtomicJson(LibraryPath, library);
            return (settings, library);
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

    private static LibraryData CreateDefaultLibrary() => new()
    {
        Categories =
        [
            new Category { Id = "default", Name = "常用音效", Color = "#8E9AAF", Order = 0 },
            new Category { Id = "gaming", Name = "游戏语音", Color = "#4F97C8", Order = 1 },
            new Category { Id = "bgm", Name = "氛围背景", Color = "#D9A43A", Order = 2 }
        ],
        Clips = []
    };

    private static void EnsureDefaultCategories(LibraryData data)
    {
        if (data.Categories.Count == 0)
        {
            data.Categories.Add(new Category { Id = "default", Name = "常用音效", Color = "#8E9AAF", Order = 0 });
        }
    }
}
