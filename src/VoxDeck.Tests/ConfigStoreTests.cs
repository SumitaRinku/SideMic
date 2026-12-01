using VoxDeck.App.Models;
using VoxDeck.App.SystemIntegration;
using Xunit;

namespace VoxDeck.Tests;

public class ConfigStoreTests
{
    [Fact]
    public void SaveLoadAndBackupZipRoundTrip_PreservesSettingsClipsAndAudioFiles()
    {
        var dir1 = Path.Combine(Path.GetTempPath(), $"VoxDeck_Cfg1_{Guid.NewGuid():N}");
        var dir2 = Path.Combine(Path.GetTempPath(), $"VoxDeck_Cfg2_{Guid.NewGuid():N}");
        var zipPath = Path.Combine(Path.GetTempPath(), $"VoxDeck_Backup_{Guid.NewGuid():N}.zip");

        try
        {
            var store1 = new ConfigStore(dir1);
            var settings = store1.LoadSettings();
            settings.MicGainDb = 4.5f;
            settings.StopAllHotkey = "Ctrl+Alt+X";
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
}
