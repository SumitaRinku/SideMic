using System.Globalization;
using SideMic.App.Models;
using SideMic.App.SystemIntegration;
using Xunit;

namespace SideMic.Tests;

/// <summary>First-start language, built-in category names following the language, and the interface size setting.</summary>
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
        Assert.Equal("Favorites", lib.Categories[0].Name);
        Assert.Equal("我的开黑语音", lib.Categories[1].Name);
        Assert.Equal("游戏语音", lib.Categories[2].Name);

        Assert.True(ConfigStore.LocalizeDefaultCategoryNames(lib, english: false));
        Assert.Equal("常用音效", lib.Categories[0].Name);
        Assert.False(ConfigStore.LocalizeDefaultCategoryNames(lib, english: false));
    }

    [Theory]
    [InlineData(1.0, 1.0)]
    [InlineData(1.25, 1.25)]
    [InlineData(0.3, AppSettings.MinUiScale)]
    [InlineData(4.0, AppSettings.MaxUiScale)]
    [InlineData(0, 1.0)]
    [InlineData(double.NaN, 1.0)]
    public void ClampUiScale_KeepsTheSizeInARange(double input, double expected)
    {
        Assert.Equal(expected, AppSettings.ClampUiScale(input));
    }

    [Fact]
    public void UiScale_DefaultsToNormalAndSurvivesASaveRoundTrip()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"SideMic_Scale_{Guid.NewGuid():N}");
        try
        {
            var store = new ConfigStore(dir);
            var s = store.LoadSettings();
            Assert.Equal(1.0, s.UiScale);
            s.UiScale = 1.25;
            store.SaveSettings(s);
            Assert.Equal(1.25, new ConfigStore(dir).LoadSettings().UiScale);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}
