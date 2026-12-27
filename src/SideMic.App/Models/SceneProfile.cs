using System.Reflection;
using System.Text.Json;

namespace SideMic.App.Models;

/// <summary>
/// A named snapshot of the sound settings (mic gain, gate, ducking, monitor, music processing...), so a whole
/// setup such as "gaming" or "meeting" can be switched to in one click or by a hotkey.
/// Only the fields listed in <see cref="SceneProfiles.Fields"/> are stored; everything else (devices, hotkeys,
/// mute switches, appearance) is left alone when a scene is applied.
/// </summary>
public sealed class SceneProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string Hotkey { get; set; } = string.Empty;
    /// <summary>
    /// <see cref="AppSettings"/> property name to its saved value. A setting missing here (a scene saved before
    /// the setting existed) is simply not touched when the scene is applied.
    /// </summary>
    public Dictionary<string, JsonElement> Values { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public static class SceneProfiles
{
    public const int MaxScenes = 24;
    public const int MaxNameLength = 24;

    /// <summary>
    /// The <see cref="AppSettings"/> properties a scene remembers. To make a new setting part of scenes
    /// (for example a noise suppression switch), add its property name here; nothing else needs to change.
    /// </summary>
    public static readonly string[] Fields =
    [
        nameof(AppSettings.MicGainDb),
        nameof(AppSettings.NoiseGateEnabled),
        nameof(AppSettings.NoiseGateThresholdDb),
        nameof(AppSettings.VirtualOutputVolume),
        nameof(AppSettings.MonitorEnabled),
        nameof(AppSettings.MonitorVolume),
        nameof(AppSettings.MonitorFollowsSendVolume),
        nameof(AppSettings.MicMonitorEnabled),
        nameof(AppSettings.DuckingEnabled),
        nameof(AppSettings.DuckingAmountDb),
        nameof(AppSettings.DuckingThresholdDb),
        nameof(AppSettings.MusicPreset),
        nameof(AppSettings.MusicHighPassHz),
        nameof(AppSettings.MusicHighCutEnabled),
        nameof(AppSettings.MusicBassDb),
        nameof(AppSettings.MusicMidDb),
        nameof(AppSettings.MusicTrebleDb),
        nameof(AppSettings.MusicCompressorEnabled),
        nameof(AppSettings.MusicCompressorStrength),
        nameof(AppSettings.MusicLimiterEnabled),
        nameof(AppSettings.MusicLimiterCeilingDb),
        nameof(AppSettings.BrowserMixEnabled),
        nameof(AppSettings.BrowserVolume),
    ];

    private static readonly Dictionary<string, PropertyInfo> Properties = Fields.ToDictionary(
        name => name,
        name => typeof(AppSettings).GetProperty(name)
            ?? throw new InvalidOperationException($"AppSettings has no property {name}."),
        StringComparer.OrdinalIgnoreCase);

    /// <summary>Reads the current value of every scene field.</summary>
    public static Dictionary<string, JsonElement> Capture(AppSettings settings)
    {
        var values = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        foreach (var field in Fields)
        {
            var prop = Properties[field];
            values[field] = JsonSerializer.SerializeToElement(prop.GetValue(settings), prop.PropertyType);
        }
        return values;
    }

    /// <summary>
    /// Writes the scene's values into <paramref name="target"/>. Fields the scene does not have, or whose saved
    /// value cannot be read, keep their current value, so an old or damaged scene never breaks settings.
    /// </summary>
    public static void Apply(SceneProfile scene, AppSettings target)
    {
        foreach (var (name, raw) in scene.Values)
        {
            if (!Properties.TryGetValue(name, out var prop)) continue;
            if (TryRead(raw, prop.PropertyType, out var value)) prop.SetValue(target, value);
        }
    }

    /// <summary>True when every value the scene stores equals the current setting.</summary>
    public static bool Matches(SceneProfile scene, AppSettings settings)
    {
        foreach (var (name, raw) in scene.Values)
        {
            if (!Properties.TryGetValue(name, out var prop)) continue;
            if (!TryRead(raw, prop.PropertyType, out var saved)) continue;
            if (!Equals(saved, prop.GetValue(settings))) return false;
        }
        return true;
    }

    /// <summary>Keeps names short and non-empty; returns null when nothing usable is left.</summary>
    public static string? CleanName(string? name)
    {
        string trimmed = (name ?? string.Empty).Trim();
        if (trimmed.Length == 0) return null;
        return trimmed.Length > MaxNameLength ? trimmed[..MaxNameLength] : trimmed;
    }

    private static bool TryRead(JsonElement raw, Type type, out object? value)
    {
        value = null;
        try
        {
            value = raw.Deserialize(type);
            return value is not null;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or NotSupportedException)
        {
            return false;
        }
    }
}
