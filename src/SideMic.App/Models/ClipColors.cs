namespace SideMic.App.Models;

/// <summary>
/// What a sound's color means: the color the user picked for it, or, when <see cref="SoundClip.Color"/> is empty,
/// the color of its category. A category's color comes from its icon, so the icon and its sounds always match.
/// </summary>
public static class ClipColors
{
    public const string Neutral = "#8E9AAF";

    private const string Slate = "#8E9AAF", Blue = "#4F97C8", Cyan = "#2BAEC4", Violet = "#8B7CF6",
        Pink = "#D45DB0", Lime = "#9BBF3A", Sand = "#A99178";

    /// <summary>
    /// Sound colors. Hues are kept away from the interface's own signals (orange accent, red stop / on-air,
    /// amber warning, green OK) so a sound's color never reads as a status.
    /// </summary>
    public static readonly string[] Palette = [Slate, Blue, Cyan, Violet, Pink, Lime, Sand];

    /// <summary>Each category icon's color; kept in step with lib/categoryIcons.tsx.</summary>
    public static readonly IReadOnlyDictionary<string, string> IconColors = new Dictionary<string, string>
    {
        ["folder"] = Slate, ["music"] = Violet, ["gamepad"] = Blue, ["laugh"] = Pink, ["mic"] = Cyan,
        ["message"] = Blue, ["megaphone"] = Sand, ["bell"] = Lime, ["drum"] = Sand, ["party"] = Pink,
        ["zap"] = Lime, ["flame"] = Sand, ["heart"] = Pink, ["ghost"] = Violet, ["skull"] = Slate,
        ["swords"] = Blue, ["trophy"] = Lime, ["film"] = Violet, ["radio"] = Cyan, ["coffee"] = Sand,
    };

    /// <summary>Icons of the built-in categories until the user picks one.</summary>
    private static readonly Dictionary<string, string> BuiltInIcons = new()
    {
        ["default"] = "folder", ["gaming"] = "gamepad", ["bgm"] = "music",
    };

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

    /// <summary>The icon a category is shown with: its own pick, else the built-in one for its id, else a folder.</summary>
    public static string EffectiveIcon(Category cat) =>
        !string.IsNullOrWhiteSpace(cat.Icon) && IconColors.ContainsKey(cat.Icon) ? cat.Icon
        : BuiltInIcons.TryGetValue(cat.Id, out var icon) ? icon
        : "folder";

    /// <summary>A category's color, which is its icon's.</summary>
    public static string CategoryColor(Category cat) => IconColors[EffectiveIcon(cat)];

    /// <summary>The color a sound is shown in: its own pick, else its category's, else neutral.</summary>
    public static string Resolve(SoundClip clip, IEnumerable<Category> categories)
    {
        if (!string.IsNullOrWhiteSpace(clip.Color)) return clip.Color;
        var cat = categories.FirstOrDefault(c => c.Id == clip.CategoryId);
        return cat is null ? Neutral : CategoryColor(cat);
    }

    /// <summary>
    /// Brings a library up to the current meaning of colors: every category takes its icon's color, clashing legacy
    /// colors are replaced, and a sound whose color is just its category's old color (how older versions stored
    /// it, not a choice of its own) is set to follow the category. That last step only runs for a category whose
    /// stored color is not yet its icon's, so it happens once and a later pick that matches is left alone.
    /// Returns whether anything changed.
    /// </summary>
    public static bool Normalize(LibraryData library)
    {
        bool changed = false;
        // Categories still carrying a color from before icons decided it, with that old color.
        var oldById = library.Categories.GroupBy(c => c.Id).Select(g => g.First())
            .Where(c => !string.Equals(c.Color, CategoryColor(c), StringComparison.OrdinalIgnoreCase))
            .ToDictionary(c => c.Id, c => string.IsNullOrWhiteSpace(c.Color) ? Neutral : MapLegacy(c.Color));
        foreach (var cat in library.Categories)
        {
            var color = CategoryColor(cat);
            if (color != cat.Color) { cat.Color = color; changed = true; }
        }
        foreach (var clip in library.Clips)
        {
            if (string.IsNullOrWhiteSpace(clip.Color))
            {
                if (clip.Color != string.Empty) { clip.Color = string.Empty; changed = true; }
                continue;
            }
            var mapped = MapLegacy(clip.Color);
            var next = oldById.TryGetValue(clip.CategoryId, out var old) && string.Equals(mapped, old, StringComparison.OrdinalIgnoreCase)
                ? string.Empty
                : mapped;
            if (next != clip.Color) { clip.Color = next; changed = true; }
        }
        return changed;
    }
}
