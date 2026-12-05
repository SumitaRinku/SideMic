using SideMic.App.Audio;
using SideMic.App.Bridge;
using SideMic.App.Models;
using Xunit;

namespace SideMic.Tests;

public class PushToTalkTests
{
    [Theory]
    [InlineData("V", "V", true)]
    [InlineData("V", "v", true)]
    [InlineData("V", "Shift+V", true)]
    [InlineData("V", "Ctrl+Shift+V", true)]
    [InlineData("MouseX1", "MouseX1", true)]
    [InlineData("MouseX1", "Shift+MouseX1", true)]
    [InlineData("V", "B", false)]
    [InlineData("Ctrl+V", "Ctrl+V", true)]
    [InlineData("Ctrl+V", "V", false)]
    [InlineData("Ctrl+V", "Shift+Ctrl+V", false)]
    [InlineData("", "V", false)]
    [InlineData("V", "", false)]
    public void MatchesPushToTalkHotkey_RespectsBareKeyAndComboRules(string configured, string incoming, bool expected)
    {
        Assert.Equal(expected, WebBridgeHandler.MatchesPushToTalkHotkey(configured, incoming));
    }

    [Theory]
    [InlineData(MicInputMode.Open, false, false, false)]
    [InlineData(MicInputMode.Open, true, false, true)]
    [InlineData(MicInputMode.Open, true, true, true)]
    [InlineData(MicInputMode.PushToTalk, false, false, true)]
    [InlineData(MicInputMode.PushToTalk, false, true, false)]
    [InlineData(MicInputMode.PushToTalk, true, true, true)]
    [InlineData(MicInputMode.PushToTalk, true, false, true)]
    public void IsMicEffectivelyMuted_GatesWhenPushToTalkInactiveOrMuted(
        MicInputMode mode, bool micMuted, bool pttActive, bool expectedMuted)
    {
        var settings = new AppSettings
        {
            MicInputMode = mode,
            MicMuted = micMuted
        };
        Assert.Equal(expectedMuted, AudioEngine.IsMicEffectivelyMuted(settings, pttActive));
    }
}
