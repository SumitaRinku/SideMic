using System.IO.Compression;
using System.Text.Json;
using SideMic.App.Audio;
using SideMic.App.Models;

namespace SideMic.App.SystemIntegration;

/// <summary>
/// A shareable category: a .voxpack is a zip holding pack.json and the audio files it lists.
/// Sound settings (trim, fades, gain, speed, pitch, play mode) travel with it; hotkeys, favorites and
/// play counts are personal and stay behind.
/// </summary>
public static class SoundPack
{
    public const string Extension = ".voxpack";
    private const string Format = "sidemic-pack";
    /// <summary>What packs exported before the rename call themselves; still imported.</summary>
    private const string LegacyFormat = "voxdeck-pack";
    private const int Version = 1;
    private const string ManifestName = "pack.json";
    private const long MaxTotalBytes = 2L * 1024 * 1024 * 1024;
    private const int MaxSounds = 2000;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    public sealed class PackManifest
    {
        public string Format { get; set; } = SoundPack.Format;
        public int Version { get; set; } = SoundPack.Version;
        public string Name { get; set; } = string.Empty;
        public string Color { get; set; } = string.Empty;
        public string Icon { get; set; } = string.Empty;
        public string ExportedWith { get; set; } = string.Empty;
        public List<PackSound> Sounds { get; set; } = [];
    }

    public sealed class PackSound
    {
        public string File { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Color { get; set; } = string.Empty;
        public float GainDb { get; set; }
        public double TrimStartSec { get; set; }
        public double TrimEndSec { get; set; }
        public double FadeInSec { get; set; }
        public double FadeOutSec { get; set; }
        public double Speed { get; set; } = 1.0;
        public double PitchSemitones { get; set; }
        public PlayMode PlayMode { get; set; } = PlayMode.Overlap;
        public bool Loop { get; set; }
        public double DurationSec { get; set; }
        public float PeakDb { get; set; } = -120f;
        public float RmsDb { get; set; } = -120f;
        public float[] WaveformPeaks { get; set; } = [];
    }

    public sealed record ExportResult(int Exported, int Skipped);
    public sealed record ImportResult(Category Category, List<SoundClip> Clips, int Skipped);

    /// <summary>Writes <paramref name="clips"/> of <paramref name="category"/> to <paramref name="path"/>. Sounds whose file is gone are skipped.</summary>
    public static ExportResult Export(string path, Category category, IEnumerable<SoundClip> clips, string appVersion)
    {
        var manifest = new PackManifest
        {
            Name = category.Name,
            Color = ClipColors.CategoryColor(category),
            Icon = ClipColors.EffectiveIcon(category),
            ExportedWith = $"SideMic {appVersion}"
        };
        int skipped = 0;
        string temp = path + ".partial";
        if (File.Exists(temp)) File.Delete(temp);
        try
        {
            using (var zip = ZipFile.Open(temp, ZipArchiveMode.Create))
            {
                int n = 0;
                foreach (var clip in clips)
                {
                    if (string.IsNullOrWhiteSpace(clip.FilePath) || !File.Exists(clip.FilePath))
                    {
                        skipped++;
                        continue;
                    }
                    n++;
                    string entryName = $"sounds/{n:D3}-{SafeFileName(clip.Name)}{Path.GetExtension(clip.FilePath).ToLowerInvariant()}";
                    // Audio is already compressed (mostly); storing it is much faster and barely bigger.
                    zip.CreateEntryFromFile(clip.FilePath, entryName, CompressionLevel.NoCompression);
                    manifest.Sounds.Add(new PackSound
                    {
                        File = entryName,
                        Name = clip.Name,
                        Color = clip.Color,
                        GainDb = clip.GainDb,
                        TrimStartSec = clip.TrimStartSec,
                        TrimEndSec = clip.TrimEndSec,
                        FadeInSec = clip.FadeInSec,
                        FadeOutSec = clip.FadeOutSec,
                        Speed = clip.Speed,
                        PitchSemitones = clip.PitchSemitones,
                        PlayMode = clip.PlayMode,
                        Loop = clip.Loop,
                        DurationSec = clip.DurationSec,
                        PeakDb = clip.PeakDb,
                        RmsDb = clip.RmsDb,
                        WaveformPeaks = clip.WaveformPeaks
                    });
                }

                var entry = zip.CreateEntry(ManifestName, CompressionLevel.Optimal);
                using var stream = entry.Open();
                JsonSerializer.Serialize(stream, manifest, Json);
            }
            File.Move(temp, path, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
            throw;
        }
        return new ExportResult(manifest.Sounds.Count, skipped);
    }

    /// <summary>
    /// Unpacks a pack into <paramref name="packsDirectory"/> and returns a new category with its sounds
    /// (not yet added to the library). Only audio files the manifest names are extracted.
    /// </summary>
    public static ImportResult Import(string path, string packsDirectory, IReadOnlyCollection<string> existingCategoryNames)
    {
        using var zip = ZipFile.OpenRead(path);
        var manifestEntry = zip.GetEntry(ManifestName)
                            ?? throw new InvalidDataException(BackendText.L("这不是 SideMic 音效包：缺少 pack.json。", "Not a SideMic sound pack: missing pack.json."));
        PackManifest manifest;
        using (var s = manifestEntry.Open())
        {
            manifest = JsonSerializer.Deserialize<PackManifest>(s, Json)
                       ?? throw new InvalidDataException(BackendText.L("音效包的 pack.json 无法读取。", "Could not read pack.json in the sound pack."));
        }
        if (manifest.Format != Format && manifest.Format != LegacyFormat) throw new InvalidDataException(BackendText.L("这不是 SideMic 音效包。", "Not a valid SideMic sound pack."));
        if (manifest.Version > Version) throw new InvalidDataException(BackendText.L("这个音效包需要更新版本的 SideMic。", "This sound pack needs a newer version of SideMic."));
        if (manifest.Sounds.Count > MaxSounds) throw new InvalidDataException(BackendText.L($"音效包里的音效太多（超过 {MaxSounds} 个）。", $"Too many sounds in pack (exceeds {MaxSounds})."));

        long total = manifest.Sounds
            .Select(snd => string.IsNullOrWhiteSpace(snd.File) ? 0 : (zip.GetEntry(snd.File)?.Length ?? 0))
            .Sum();
        if (total > MaxTotalBytes) throw new InvalidDataException(BackendText.L("音效包太大（解压后超过 2 GB）。", "Sound pack is too large (exceeds 2 GB uncompressed)."));

        string name = UniqueName(string.IsNullOrWhiteSpace(manifest.Name) ? BackendText.L("导入的音效包", "Imported Sound Pack") : manifest.Name.Trim(), existingCategoryNames);
        string safeIcon = !string.IsNullOrWhiteSpace(manifest.Icon) && ClipColors.IconColors.ContainsKey(manifest.Icon)
            ? manifest.Icon
            : string.Empty;
        var category = new Category { Name = name, Icon = safeIcon };
        category.Color = ClipColors.CategoryColor(category);
        // Packs from older versions carry a category color; a sound that only copied it follows the category.
        string packColor = IsColor(manifest.Color) ? ClipColors.MapLegacy(manifest.Color) : category.Color;

        string targetDir = Path.Combine(packsDirectory, $"{SafeFileName(name)}-{category.Id[..8]}");
        string targetRoot = Path.GetFullPath(targetDir) + Path.DirectorySeparatorChar;
        Directory.CreateDirectory(targetDir);

        var clips = new List<SoundClip>();
        int skipped = 0;
        foreach (var snd in manifest.Sounds)
        {
            var entry = string.IsNullOrWhiteSpace(snd.File) ? null : zip.GetEntry(snd.File);
            string ext = Path.GetExtension(snd.File ?? string.Empty);
            if (entry is null || !AudioClipDecoder.IsSupportedExtension("x" + ext))
            {
                skipped++;
                continue;
            }

            // Never trust names from the archive for paths: build our own and check it stays inside.
            string fileName = $"{clips.Count + 1:D3}-{SafeFileName(snd.Name)}{ext.ToLowerInvariant()}";
            string dest = Path.GetFullPath(Path.Combine(targetDir, fileName));
            if (!dest.StartsWith(targetRoot, StringComparison.OrdinalIgnoreCase))
            {
                skipped++;
                continue;
            }
            entry.ExtractToFile(dest, overwrite: true);

            clips.Add(new SoundClip
            {
                Name = string.IsNullOrWhiteSpace(snd.Name) ? Path.GetFileNameWithoutExtension(fileName) : snd.Name.Trim(),
                FilePath = dest,
                CategoryId = category.Id,
                // A sound keeps its own color only when it differs from the pack's; otherwise it follows the category.
                Color = IsColor(snd.Color) && !string.Equals(ClipColors.MapLegacy(snd.Color), packColor, StringComparison.OrdinalIgnoreCase)
                    ? ClipColors.MapLegacy(snd.Color)
                    : string.Empty,
                GainDb = Math.Clamp(snd.GainDb, -60f, 24f),
                TrimStartSec = Math.Max(0, snd.TrimStartSec),
                TrimEndSec = Math.Max(0, snd.TrimEndSec),
                FadeInSec = Math.Max(0, snd.FadeInSec),
                FadeOutSec = Math.Max(0, snd.FadeOutSec),
                Speed = Math.Clamp(snd.Speed, 0.5, 2.0),
                PitchSemitones = Math.Clamp(snd.PitchSemitones, -12, 12),
                PlayMode = snd.PlayMode,
                Loop = snd.Loop,
                DurationSec = Math.Max(0, snd.DurationSec),
                PeakDb = snd.PeakDb,
                RmsDb = snd.RmsDb,
                WaveformPeaks = snd.WaveformPeaks ?? []
            });
        }

        if (clips.Count == 0)
        {
            try { Directory.Delete(targetDir, recursive: true); } catch { }
            throw new InvalidDataException(BackendText.L("音效包里没有可用的音频文件。", "No usable audio files found in the sound pack."));
        }
        return new ImportResult(category, clips, skipped);
    }

    private static string UniqueName(string name, IReadOnlyCollection<string> existing)
    {
        if (!existing.Contains(name, StringComparer.OrdinalIgnoreCase)) return name;
        for (int i = 2; ; i++)
        {
            string candidate = $"{name} ({i})";
            if (!existing.Contains(candidate, StringComparer.OrdinalIgnoreCase)) return candidate;
        }
    }

    private static bool IsColor(string? s) =>
        s is { Length: 7 } && s[0] == '#' && s.Skip(1).All(Uri.IsHexDigit);

    private static string SafeFileName(string? name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string((name ?? string.Empty).Select(ch => invalid.Contains(ch) ? '_' : ch).ToArray()).Trim(' ', '.');
        if (cleaned.Length > 60) cleaned = cleaned[..60];
        return cleaned.Length == 0 ? "sound" : cleaned;
    }
}
