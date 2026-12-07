using SideMic.App.Models;
using SideMic.App.SystemIntegration;
using Xunit;

namespace SideMic.Tests;

/// <summary>A category's color is its icon's; a sound's is its own pick, else its category's; old libraries are brought in line.</summary>
public sealed class ClipColorTests
{
    private static LibraryData Library() => new()
    {
        Categories =
        [
            new Category { Id = "default", Color = ClipColors.Neutral },
            new Category { Id = "memes", Color = "#4F97C8", Icon = "laugh" },
            new Category { Id = "music", Color = "#D9A43A" },
        ]
    };

    [Fact]
    public void CategoryColor_ComesFromItsIconOrTheBuiltInIcon()
    {
        Assert.Equal(ClipColors.IconColors["laugh"], ClipColors.CategoryColor(new Category { Id = "x", Icon = "laugh" }));
        Assert.Equal("#8B7CF6", ClipColors.CategoryColor(new Category { Id = "bgm", Name = "BGM" }));
        Assert.Equal(ClipColors.IconColors["music"], ClipColors.CategoryColor(new Category { Id = "bgm" }));
        Assert.Equal(ClipColors.IconColors["folder"], ClipColors.CategoryColor(new Category { Id = "x", Icon = "no-such-icon" }));
    }

    [Fact]
    public void Resolve_UsesTheSoundsOwnColorElseItsCategoryElseNeutral()
    {
        var lib = Library();
        Assert.Equal("#8B7CF6", ClipColors.Resolve(new SoundClip { CategoryId = "memes", Color = "#8B7CF6" }, lib.Categories));
        Assert.Equal(ClipColors.IconColors["laugh"], ClipColors.Resolve(new SoundClip { CategoryId = "memes", Color = "" }, lib.Categories));
        Assert.Equal(ClipColors.Neutral, ClipColors.Resolve(new SoundClip { CategoryId = "gone", Color = "" }, lib.Categories));
    }

    [Fact]
    public void Normalize_GivesCategoriesTheirIconColorAndMakesCategoryCopiesFollow()
    {
        var lib = Library();
        lib.Clips.Add(new SoundClip { CategoryId = "memes", Color = "#4F97C8" });  // stored copy of its category's old color
        lib.Clips.Add(new SoundClip { CategoryId = "music", Color = "#D9A43A" });  // legacy amber copy of its category
        lib.Clips.Add(new SoundClip { CategoryId = "memes", Color = "#D9475C" });  // the user's own (legacy red)
        lib.Clips.Add(new SoundClip { CategoryId = "default", Color = "#8B7CF6" }); // the user's own

        Assert.True(ClipColors.Normalize(lib));

        Assert.Equal(ClipColors.IconColors["laugh"], lib.Categories[1].Color);
        Assert.Equal(ClipColors.IconColors["folder"], lib.Categories[2].Color);
        Assert.Equal("", lib.Clips[0].Color);
        Assert.Equal("", lib.Clips[1].Color);
        Assert.Equal("#D45DB0", lib.Clips[2].Color);
        Assert.Equal("#8B7CF6", lib.Clips[3].Color);
        Assert.False(ClipColors.Normalize(lib));
    }

    [Fact]
    public void Palette_AvoidsTheRetiredStatusColors()
    {
        foreach (var retired in new[] { "#F2702A", "#D9475C", "#D9A43A", "#3FB68B" })
        {
            Assert.DoesNotContain(retired, ClipColors.Palette, StringComparer.OrdinalIgnoreCase);
            Assert.Contains(ClipColors.MapLegacy(retired), ClipColors.Palette);
        }
        Assert.All(ClipColors.IconColors.Values, c => Assert.Contains(c, ClipColors.Palette));
    }

    [Fact]
    public void LoadLibrary_MigratesAnOldLibraryOnce()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"SideMic_Colors_{Guid.NewGuid():N}");
        try
        {
            var store = new ConfigStore(dir);
            var lib = Library();
            lib.Clips.Add(new SoundClip { CategoryId = "music", Color = "#D9A43A" });
            store.SaveLibrary(lib);

            var loaded = new ConfigStore(dir).LoadLibrary();
            Assert.Equal(ClipColors.IconColors["folder"], loaded.Categories.Single(c => c.Id == "music").Color);
            Assert.Equal("", loaded.Clips[0].Color);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}
