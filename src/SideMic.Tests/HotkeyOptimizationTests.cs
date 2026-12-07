using SideMic.App.Bridge;
using SideMic.App.Models;
using SideMic.App.SystemIntegration;
using Xunit;

namespace SideMic.Tests;

public class HotkeyOptimizationTests
{
    [Theory]
    [InlineData("MouseX1", true)]
    [InlineData("MouseX2", true)]
    [InlineData("MouseMiddle", true)]
    [InlineData("Ctrl+MouseX1", true)]
    [InlineData("Shift+MouseMiddle", true)]
    [InlineData("ctrl + alt + mousex2", true)]
    [InlineData("V", false)]
    [InlineData("Ctrl+Shift+S", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsMouseHotkey_DetectsMouseButtonsAndCombos(string? hotkey, bool expected)
    {
        Assert.Equal(expected, GlobalHotkeyService.IsMouseHotkey(hotkey));
    }

    [Fact]
    public void RawInputLayoutConstants_MatchNativeMouseStructureOffsets()
    {
        Assert.Equal((int)GlobalHotkeyService.RawInputHeaderSize + 4, GlobalHotkeyService.MouseButtonFlagsOffset);
        Assert.True(GlobalHotkeyService.RawInputMouseSize >= GlobalHotkeyService.MouseButtonFlagsOffset + sizeof(ushort));
    }

    [Fact]
    public void HasAnyMouseHotkey_DetectsSettingsClipsAndCategories()
    {
        var settings = new AppSettings { StopAllHotkey = "Ctrl+Shift+S" };
        var library = new LibraryData
        {
            Categories = [new Category { Id = "default", Name = "Default", Hotkey = "F1" }],
            Clips = [new SoundClip { Id = "c1", Name = "Clip", Hotkey = "F2" }]
        };
        Assert.False(WebBridgeHandler.HasAnyMouseHotkey(settings, library));

        settings.MicPushToTalkHotkey = "MouseX1";
        Assert.True(WebBridgeHandler.HasAnyMouseHotkey(settings, library));

        settings.MicPushToTalkHotkey = string.Empty;
        library.Clips[0].Hotkey = "Shift+MouseX2";
        Assert.True(WebBridgeHandler.HasAnyMouseHotkey(settings, library));

        library.Clips[0].Hotkey = string.Empty;
        library.Categories[0].Hotkey = "MouseMiddle";
        Assert.True(WebBridgeHandler.HasAnyMouseHotkey(settings, library));
    }
}
