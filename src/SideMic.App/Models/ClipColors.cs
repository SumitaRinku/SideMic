namespace SideMic.App.Models;

/// <summary>
/// What a sound's color means: the color of its category, unless the user picked one for that sound. An empty
/// <see cref="SoundClip.Color"/> means "follow the category", so recoloring a category recolors its sounds and moving
/// a sound to another category never throws away a color the user chose.
/// </summary>
public static class ClipColors
{
    public const string Neutral = "#8E9AAF";

    /// <summary>
    /// Category colors. Hues are kept away from the interface's own signals (orange accent, red stop / on-air,
    /// amber warning, green OK) so a sound's color never reads as a status.
    /// </summary>
    public static readonly string[] Palette = ["#8E9AAF", "#4F97C8", "#2BAEC4", "#8B7CF6", "#D45DB0", "#9BBF3A", "#A99178"];

    /// <summary>Colors from the previous palette that clashed with status colors, and what replaces each.</summary>
    private static readonly Dictionary<string, string> Legacy = new(StringComparer.OrdinalIgnoreCase)
    {
        ["#F2702A"] = "#A99178", // orange, the accent color -> sand
        ["#D9475C"] = "#D45DB0", // red, stop / danger -> pink
        ["#D9A43A"] = "#9BBF3A", // amber, warning -> lime
        ["#3FB68B"] = "#2BAEC4", // green, healthy -> cyan
        ["#6366F1"] = "#8B7CF6", // old default for new categories -> violet
    };

    public static string MapLegacy(string color) => Legacy.TryGetValue(color, out var mapped) ? mapped : color;

    /// <summary>The color a sound is shown in: its own pick, else its category's, else neutral.</summary>
    public static string Resolve(SoundClip clip, IEnumerable<Category> categories)
    {
        if (!string.IsNullOrWhiteSpace(clip.Color)) return clip.Color;
        return categories.FirstOrDefault(c => c.Id == clip.CategoryId)?.Color is { Length: > 0 } cat ? cat : Neutral;
    }

    /// <summary>
    /// Brings a library up to the current meaning of colors: clashing legacy colors are replaced, and a sound whose
    /// color is just its category's color (how older versions stored it) is set to follow the category.
    /// Returns whether anything changed.
    /// </summary>
    public static bool Normalize(LibraryData library)
    {
        bool changed = false;
        foreach (var cat in library.Categories)
        {
            var mapped = string.IsNullOrWhiteSpace(cat.Color) ? Neutral : MapLegacy(cat.Color);
            if (mapped != cat.Color) { cat.Color = mapped; changed = true; }
        }
        var byId = library.Categories.GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.First().Color);
        foreach (var clip in library.Clips)
        {
            if (string.IsNullOrWhiteSpace(clip.Color))
            {
                if (clip.Color != string.Empty) { clip.Color = string.Empty; changed = true; }
                continue;
            }
            var mapped = MapLegacy(clip.Color);
            var catColor = byId.TryGetValue(clip.CategoryId, out var c) ? c : Neutral;
            var next = string.Equals(mapped, catColor, StringComparison.OrdinalIgnoreCase) ? string.Empty : mapped;
            if (next != clip.Color) { clip.Color = next; changed = true; }
        }
        return changed;
    }
}
