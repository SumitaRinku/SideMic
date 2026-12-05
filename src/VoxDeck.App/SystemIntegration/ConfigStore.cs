using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using VoxDeck.App.Models;

namespace VoxDeck.App.SystemIntegration;

public sealed class ConfigStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly object _ioLock = new();
    public string DataDirectory { get; }
    public string SettingsPath { get; }
    public string LibraryPath { get; }
    public string ClipsDirectory { get; }

    public ConfigStore(string? explicitDataDirectory = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitDataDirectory))
        {
            DataDirectory = explicitDataDirectory;
        }
        else
        {
            var portableFlag = Path.Combine(AppContext.BaseDirectory, "portable.flag");
            DataDirectory = File.Exists(portableFlag)
                ? Path.Combine(AppContext.BaseDirectory, "data")
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VoxDeck");
        }

        Directory.CreateDirectory(DataDirectory);
        ClipsDirectory = Path.Combine(DataDirectory, "clips");
        Directory.CreateDirectory(ClipsDirectory);

        SettingsPath = Path.Combine(DataDirectory, "settings.json");
        LibraryPath = Path.Combine(DataDirectory, "library.json");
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
