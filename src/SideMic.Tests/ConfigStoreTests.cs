using SideMic.App.Models;
using SideMic.App.SystemIntegration;
using Xunit;

namespace SideMic.Tests;

public class ConfigStoreTests
{
    [Theory]
    [InlineData("{\"minimizeToTray\": true}", CloseBehavior.MinimizeToTray)]
    [InlineData("{\"minimizeToTray\": false}", CloseBehavior.Exit)]
    [InlineData("{\"minimizeToTray\": false, \"closeBehavior\": \"Ask\"}", CloseBehavior.Ask)]
    [InlineData("{\"minimizeToTray\": true, \"closeBehavior\": \"Exit\"}", CloseBehavior.Exit)]
    public void DeserializeSettings_MigratesLegacyMinimizeToTrayOnlyWhenCloseBehaviorMissing(string json, CloseBehavior expected)
    {
        var settings = ConfigStore.DeserializeSettings(json);
        Assert.NotNull(settings);
        Assert.Equal(expected, settings!.CloseBehavior);
    }

    [Fact]
    public void SaveLoadAndBackupZipRoundTrip_PreservesSettingsClipsAndAudioFiles()
    {
        var dir1 = Path.Combine(Path.GetTempPath(), $"SideMic_Cfg1_{Guid.NewGuid():N}");
        var dir2 = Path.Combine(Path.GetTempPath(), $"SideMic_Cfg2_{Guid.NewGuid():N}");
        var zipPath = Path.Combine(Path.GetTempPath(), $"SideMic_Backup_{Guid.NewGuid():N}.zip");

        try
        {
            var store1 = new ConfigStore(dir1);
            var settings = store1.LoadSettings();
            settings.MicGainDb = 4.5f;
            settings.StopAllHotkey = "Ctrl+Alt+X";
            settings.AutoNormalizeOnImport = true;
            settings.MusicPreset = MusicProcessingPreset.VoiceChat;
            settings.MusicHighPassHz = 95f;
            settings.MusicBassDb = -2.5f;
            settings.MusicLimiterCeilingDb = -1.2f;
            settings.CloseBehavior = CloseBehavior.Exit;
            settings.ShowPadWaveforms = false;
            settings.BrowserMixEnabled = false;
            settings.BrowserVolume = 0.62f;
            settings.BrowserLastUrl = "https://www.youtube.com/watch?v=test";
            store1.SaveSettings(settings);

            var audioFile = Path.Combine(dir1, "sample.wav");
            File.WriteAllBytes(audioFile, [1, 2, 3, 4, 5, 6]);

            var lib = store1.LoadLibrary();
            lib.Clips.Add(new SoundClip
            {
                Name = "Test Clip",
                FilePath = audioFile,
                Hotkey = "F9",
                GainDb = -3f
            });
            store1.SaveLibrary(lib);

            store1.ExportBackupZip(zipPath, includeAudioFiles: true);
            Assert.True(File.Exists(zipPath));

            var store2 = new ConfigStore(dir2);
            var (restoredSettings, restoredLib) = store2.ImportBackupZip(zipPath);

            Assert.Equal(4.5f, restoredSettings.MicGainDb);
            Assert.Equal("Ctrl+Alt+X", restoredSettings.StopAllHotkey);
            Assert.True(restoredSettings.AutoNormalizeOnImport);
            Assert.Equal(MusicProcessingPreset.VoiceChat, restoredSettings.MusicPreset);
            Assert.Equal(95f, restoredSettings.MusicHighPassHz);
            Assert.Equal(-2.5f, restoredSettings.MusicBassDb);
            Assert.Equal(-1.2f, restoredSettings.MusicLimiterCeilingDb);
            Assert.Equal(CloseBehavior.Exit, restoredSettings.CloseBehavior);
            Assert.False(restoredSettings.ShowPadWaveforms);
            Assert.False(restoredSettings.BrowserMixEnabled);
            Assert.Equal(0.62f, restoredSettings.BrowserVolume);
            Assert.Equal("https://www.youtube.com/watch?v=test", restoredSettings.BrowserLastUrl);
            Assert.Single(restoredLib.Clips);
            Assert.Equal("Test Clip", restoredLib.Clips[0].Name);
            Assert.True(File.Exists(restoredLib.Clips[0].FilePath));
        }
        finally
        {
            if (Directory.Exists(dir1)) Directory.Delete(dir1, true);
            if (Directory.Exists(dir2)) Directory.Delete(dir2, true);
            if (File.Exists(zipPath)) File.Delete(zipPath);
        }
    }

    [Fact]
    public void FirstRun_MovesTheVoxDeckFolderAndRepointsClipPaths()
    {
        var appData = Path.Combine(Path.GetTempPath(), $"SideMic_AppData_{Guid.NewGuid():N}");
        var legacy = Path.Combine(appData, "VoxDeck");
        var current = Path.Combine(appData, "SideMic");
        var outside = Path.Combine(appData, "elsewhere.wav");

        try
        {
            var old = new ConfigStore(legacy);
            var settings = old.LoadSettings();
            settings.MicGainDb = 3f;
            old.SaveSettings(settings);

            var clipFile = Path.Combine(old.ClipsDirectory, "a.wav");
            File.WriteAllBytes(clipFile, [1, 2, 3]);
            File.WriteAllBytes(outside, [4, 5, 6]);
            var lib = old.LoadLibrary();
            lib.Clips.Add(new SoundClip { Name = "inside", FilePath = clipFile });
            lib.Clips.Add(new SoundClip { Name = "outside", FilePath = outside });
            old.SaveLibrary(lib);

            var store = new ConfigStore(null, appData);

            Assert.Equal(current, store.DataDirectory);
            Assert.False(Directory.Exists(legacy));
            Assert.Equal(3f, store.LoadSettings().MicGainDb);

            // Clips that lived in the old folder now point at the new one; files elsewhere stay where they are.
            var clips = store.LoadLibrary().Clips;
            Assert.Equal(Path.Combine(current, "clips", "a.wav"), clips[0].FilePath);
            Assert.True(File.Exists(clips[0].FilePath));
            Assert.Equal(outside, clips[1].FilePath);
        }
        finally
        {
            if (Directory.Exists(appData)) Directory.Delete(appData, true);
        }
    }

    [Fact]
    public void ExistingSideMicData_IsNeverOverwrittenByTheVoxDeckFolder()
    {
        var appData = Path.Combine(Path.GetTempPath(), $"SideMic_AppData_{Guid.NewGuid():N}");
        var legacy = Path.Combine(appData, "VoxDeck");
        var current = Path.Combine(appData, "SideMic");

        try
        {
            var old = new ConfigStore(legacy);
            var oldSettings = old.LoadSettings();
            oldSettings.MicGainDb = 1f;
            old.SaveSettings(oldSettings);

            var mine = new ConfigStore(current);
            var mySettings = mine.LoadSettings();
            mySettings.MicGainDb = 9f;
            mine.SaveSettings(mySettings);

            var store = new ConfigStore(null, appData);

            Assert.Equal(current, store.DataDirectory);
            Assert.Equal(9f, store.LoadSettings().MicGainDb);
            Assert.True(Directory.Exists(legacy));
            Assert.Equal(1f, new ConfigStore(legacy).LoadSettings().MicGainDb);
        }
        finally
        {
            if (Directory.Exists(appData)) Directory.Delete(appData, true);
        }
    }
}
