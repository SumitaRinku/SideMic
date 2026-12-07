using System.Globalization;
using SideMic.App.Models;
using SideMic.App.SystemIntegration;
using Xunit;

namespace SideMic.Tests;

/// <summary>First-start language, built-in category names following the language, and the text size setting.</summary>
public sealed class LocalizationAndScaleTests
{
    [Theory]
    [InlineData("zh-CN", "zh-CN")]
    [InlineData("zh-TW", "zh-CN")]
    [InlineData("en-US", "en-US")]
    [InlineData("de-DE", "en-US")]
    public void SystemLanguage_PicksChineseForAnyChineseCultureAndEnglishOtherwise(string culture, string expected)
    {
        Assert.Equal(expected, ConfigStore.SystemLanguage(new CultureInfo(culture)));
    }

    [Fact]
    public void LocalizeDefaultCategoryNames_RenamesOnlyUntouchedBuiltInCategories()
    {
        var lib = new LibraryData
        {
            Categories =
            [
                new Category { Id = "default", Name = "常用音效" },
                new Category { Id = "gaming", Name = "我的开黑语音" },
                new Category { Id = "custom", Name = "游戏语音" },
            ]
        };

        Assert.True(ConfigStore.LocalizeDefaultCategoryNames(lib, english: true));
        Assert.Equal("General", lib.Categories[0].Name);
        Assert.Equal("我的开黑语音", lib.Categories[1].Name);
        Assert.Equal("游戏语音", lib.Categories[2].Name);

        Assert.True(ConfigStore.LocalizeDefaultCategoryNames(lib, english: false));
        Assert.Equal("常用音效", lib.Categories[0].Name);
        Assert.False(ConfigStore.LocalizeDefaultCategoryNames(lib, english: false));
    }

    [Fact]
    public void LocalizeDefaultCategoryNames_MigratesLegacyFavoritesNameOnDefault()
    {
        var lib = new LibraryData
        {
            Categories = [new Category { Id = "default", Name = "Favorites" }]
        };

        Assert.True(ConfigStore.LocalizeDefaultCategoryNames(lib, english: true));
        Assert.Equal("General", lib.Categories[0].Name);

        lib.Categories[0].Name = "Favorites";
        Assert.True(ConfigStore.LocalizeDefaultCategoryNames(lib, english: false));
        Assert.Equal("常用音效", lib.Categories[0].Name);
    }

    [Theory]
    [InlineData(1.0, 1.0)]
    [InlineData(1.16, 1.16)]
    [InlineData(0.3, AppSettings.MinTextScale)]
    [InlineData(4.0, AppSettings.MaxTextScale)]
    [InlineData(0, 1.0)]
    [InlineData(double.NaN, 1.0)]
    public void ClampTextScale_KeepsTheSizeInARange(double input, double expected)
    {
        Assert.Equal(expected, AppSettings.ClampTextScale(input));
    }

    [Fact]
    public void TextScale_DefaultsToNormalAndSurvivesASaveRoundTrip()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"SideMic_Scale_{Guid.NewGuid():N}");
        try
        {
            var store = new ConfigStore(dir);
            var s = store.LoadSettings();
            Assert.Equal(1.0, s.TextScale);
            s.TextScale = 1.16;
            store.SaveSettings(s);
            Assert.Equal(1.16, new ConfigStore(dir).LoadSettings().TextScale);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Theory]
    [InlineData("compact", "compact")]
    [InlineData("comfortable", "comfortable")]
    [InlineData("spacious", "spacious")]
    [InlineData("invalid", "comfortable")]
    [InlineData("", "comfortable")]
    [InlineData(null, "comfortable")]
    public void NormalizePadDensity_FallsBackToComfortableForUnknownValues(string? input, string expected)
    {
        Assert.Equal(expected, AppSettings.NormalizePadDensity(input));
    }

    [Fact]
    public void PadDensity_DefaultsToComfortableAndSurvivesASaveRoundTrip()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"SideMic_Density_{Guid.NewGuid():N}");
        try
        {
            var store = new ConfigStore(dir);
            var s = store.LoadSettings();
            Assert.Equal("comfortable", s.PadDensity);
            s.PadDensity = "compact";
            store.SaveSettings(s);
            Assert.Equal("compact", new ConfigStore(dir).LoadSettings().PadDensity);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}
