using System.Text.Json;
using SideMic.App.Bridge;
using SideMic.App.Models;
using SideMic.App.SystemIntegration;
using Xunit;

namespace SideMic.Tests;

public class SceneProfileTests
{
    [Fact]
    public void Fields_AllExistOnAppSettings()
    {
        // Touching the type runs the lookup that throws for a misspelled field name.
        var values = SceneProfiles.Capture(new AppSettings());
        Assert.Equal(SceneProfiles.Fields.Length, values.Count);
    }

    [Fact]
    public void Fields_NeverIncludeDevicesMuteSwitchesOrHotkeys()
    {
        string[] forbidden =
        [
            nameof(AppSettings.TargetVirtualMicId), nameof(AppSettings.PhysicalMicId), nameof(AppSettings.MonitorDeviceId),
            nameof(AppSettings.MicMuted), nameof(AppSettings.SoundboardMuted), nameof(AppSettings.StopAllHotkey),
            nameof(AppSettings.Scenes), nameof(AppSettings.ActiveSceneId)
        ];
        Assert.Empty(SceneProfiles.Fields.Intersect(forbidden));
    }

    [Fact]
    public void CaptureThenApply_RestoresValuesAndLeavesOthersAlone()
    {
        var gaming = new AppSettings
        {
            MicGainDb = 6f,
            NoiseGateEnabled = false,
            DuckingEnabled = true,
            MonitorVolume = 0.3f,
            MusicPreset = MusicProcessingPreset.Clarity
        };
        var scene = new SceneProfile { Name = "gaming", Values = SceneProfiles.Capture(gaming) };

        var current = new AppSettings
        {
            MicGainDb = -3f,
            NoiseGateEnabled = true,
            DuckingEnabled = false,
            MonitorVolume = 0.9f,
            MusicPreset = MusicProcessingPreset.Off,
            MicMuted = true,
            PhysicalMicId = "mic-1",
            Theme = "light"
        };
        SceneProfiles.Apply(scene, current);

        Assert.Equal(6f, current.MicGainDb);
        Assert.False(current.NoiseGateEnabled);
        Assert.True(current.DuckingEnabled);
        Assert.Equal(0.3f, current.MonitorVolume);
        Assert.Equal(MusicProcessingPreset.Clarity, current.MusicPreset);
        Assert.True(current.MicMuted);
        Assert.Equal("mic-1", current.PhysicalMicId);
        Assert.Equal("light", current.Theme);
    }

    [Fact]
    public void Apply_SkipsMissingUnknownAndUnreadableValues()
    {
        var scene = new SceneProfile();
        scene.Values["MicGainDb"] = JsonSerializer.SerializeToElement(4.5f);
        scene.Values["NoiseGateEnabled"] = JsonSerializer.SerializeToElement("not a bool");
        scene.Values["MusicPreset"] = JsonSerializer.SerializeToElement("NoSuchPreset");
        scene.Values["SomethingFromTheFuture"] = JsonSerializer.SerializeToElement(1);

        var settings = new AppSettings { NoiseGateEnabled = true, MusicPreset = MusicProcessingPreset.Warm };
        SceneProfiles.Apply(scene, settings);

        Assert.Equal(4.5f, settings.MicGainDb);
        Assert.True(settings.NoiseGateEnabled);
        Assert.Equal(MusicProcessingPreset.Warm, settings.MusicPreset);
    }

    [Fact]
    public void Matches_IsTrueUntilAStoredSettingChanges()
    {
        var settings = new AppSettings { MicGainDb = 2f };
        var scene = new SceneProfile { Values = SceneProfiles.Capture(settings) };
        Assert.True(SceneProfiles.Matches(scene, settings));

        settings.MicGainDb = 2.5f;
        Assert.False(SceneProfiles.Matches(scene, settings));

        // A setting a scene does not store never breaks the match.
        settings.MicGainDb = 2f;
        settings.Theme = "light";
        Assert.True(SceneProfiles.Matches(scene, settings));
    }

    [Fact]
    public void SettingsFile_RoundTripsScenes_AndOldFilesLoadWithNone()
    {
        var settings = new AppSettings { MicGainDb = 5f };
        var scene = new SceneProfile { Name = "meeting", Hotkey = "Ctrl+F5", Values = SceneProfiles.Capture(settings) };
        settings.Scenes = [scene];
        settings.ActiveSceneId = scene.Id;

        string json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        var loaded = ConfigStore.DeserializeSettings(json)!;

        Assert.Single(loaded.Scenes);
        Assert.Equal("meeting", loaded.Scenes[0].Name);
        Assert.Equal("Ctrl+F5", loaded.Scenes[0].Hotkey);
        Assert.Equal(scene.Id, loaded.ActiveSceneId);
        var target = new AppSettings();
        SceneProfiles.Apply(loaded.Scenes[0], target);
        Assert.Equal(5f, target.MicGainDb);

        var old = ConfigStore.DeserializeSettings("{\"micGainDb\": 3}")!;
        Assert.Empty(old.Scenes);
        Assert.Equal(string.Empty, old.ActiveSceneId);
        Assert.Equal(3f, old.MicGainDb);
    }

    [Fact]
    public void ResolveActiveSceneId_ClearsWhenSceneIsGoneOrNoLongerMatches()
    {
        var settings = new AppSettings { MicGainDb = 1f };
        var scene = new SceneProfile { Values = SceneProfiles.Capture(settings) };
        settings.Scenes = [scene];
        settings.ActiveSceneId = scene.Id;
        Assert.Equal(scene.Id, WebBridgeHandler.ResolveActiveSceneId(settings));

        settings.MicGainDb = 9f;
        Assert.Equal(string.Empty, WebBridgeHandler.ResolveActiveSceneId(settings));

        settings.MicGainDb = 1f;
        settings.Scenes = [];
        Assert.Equal(string.Empty, WebBridgeHandler.ResolveActiveSceneId(settings));
    }

    [Theory]
    [InlineData("  玩游戏  ", "玩游戏")]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData(null, null)]
    public void CleanName_TrimsAndRejectsBlank(string? input, string? expected) =>
        Assert.Equal(expected, SceneProfiles.CleanName(input));

    [Fact]
    public void CleanName_CapsLength() =>
        Assert.Equal(SceneProfiles.MaxNameLength, SceneProfiles.CleanName(new string('a', 100))!.Length);

    [Fact]
    public void HasAnyMouseHotkey_SeesSceneHotkeys()
    {
        var settings = new AppSettings { Scenes = [new SceneProfile { Hotkey = "MouseX1" }] };
        Assert.True(WebBridgeHandler.HasAnyMouseHotkey(settings, new LibraryData()));
    }
}
