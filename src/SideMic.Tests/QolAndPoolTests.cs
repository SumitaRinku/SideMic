using SideMic.App.Audio;
using SideMic.App.Bridge;
using SideMic.App.Models;
using Xunit;

namespace SideMic.Tests;

public class QolAndPoolTests
{
    [Fact]
    public void RandomPoolPicker_HandlesEmptySingleAndMultiPoolsWithoutConsecutiveRepeats()
    {
        var picker = new RandomPoolPicker();
        Assert.Null(picker.Pick("empty", []));

        var c1 = new SoundClip { Id = "c1", Name = "One" };
        var c2 = new SoundClip { Id = "c2", Name = "Two" };
        var c3 = new SoundClip { Id = "c3", Name = "Three" };

        Assert.Equal("c1", picker.Pick("single", [c1])?.Id);
        Assert.Equal("c1", picker.Pick("single", [c1])?.Id);

        var rng = new Random(42);
        string? prev = null;
        for (int i = 0; i < 100; i++)
        {
            var chosen = picker.Pick("two", [c1, c2], rng);
            Assert.NotNull(chosen);
            Assert.NotEqual(prev, chosen.Id);
            prev = chosen.Id;
        }

        // Independent pool keys do not suppress each other
        var seen = new HashSet<string>();
        for (int i = 0; i < 40; i++)
        {
            var chosen = picker.Pick("three", [c1, c2, c3], rng);
            Assert.NotNull(chosen);
            seen.Add(chosen.Id);
        }
        Assert.Equal(3, seen.Count);
    }

    [Theory]
    [InlineData(MonitorCue.PttOn)]
    [InlineData(MonitorCue.PttOff)]
    [InlineData(MonitorCue.ToggleOn)]
    [InlineData(MonitorCue.ToggleOff)]
    [InlineData(MonitorCue.PageSwitch)]
    [InlineData(MonitorCue.StopAll)]
    public void GenerateCueSamples_ProducesBoundedFiniteStereoAudio(MonitorCue cue)
    {
        var samples = AudioEngine.GenerateCueSamples(cue);
        Assert.True(samples.Length > 0);
        Assert.Equal(0, samples.Length % 2);
        foreach (float s in samples)
        {
            Assert.True(float.IsFinite(s));
            Assert.InRange(s, -1f, 1f);
        }
    }

    [Fact]
    public void Models_PreserveSortOrderAndDefaultQolSettings()
    {
        var clip = new SoundClip { Id = "x", SortOrder = 7 };
        Assert.Equal(7, clip.Clone().SortOrder);

        var settings = new AppSettings();
        Assert.True(settings.MicPushToTalkCueEnabled);
        Assert.True(settings.HotkeyOverlayEnabled);
        Assert.True(settings.HotkeyCueEnabled);
        Assert.True(settings.RandomizeSharedHotkeys);
        Assert.Equal(string.Empty, settings.PlayRandomHotkey);
    }

    [Theory]
    [InlineData("https://github.com/SumitaRinku/SideMic", true)]
    [InlineData("http://example.com", true)]
    [InlineData("file:///C:/Windows/win.ini", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("cmd.exe", false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    public void ValidateExternalHttpUrl_AllowsOnlyHttpAndHttps(string url, bool expectedValid)
    {
        if (expectedValid)
        {
            var uri = WebBridgeHandler.ValidateExternalHttpUrl(url);
            Assert.True(uri.Scheme is "http" or "https");
        }
        else
        {
            Assert.Throws<ArgumentException>(() => WebBridgeHandler.ValidateExternalHttpUrl(url));
        }
    }
}
