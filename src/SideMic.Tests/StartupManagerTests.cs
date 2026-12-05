using Microsoft.Win32;
using SideMic.App.SystemIntegration;
using Xunit;

namespace SideMic.Tests;

public class StartupManagerTests : IDisposable
{
    // A throwaway key under HKCU, never the real Run key.
    private readonly string _keyPath = $@"Software\SideMic.Tests\{Guid.NewGuid():N}";

    public void Dispose()
    {
        try { Registry.CurrentUser.DeleteSubKeyTree(_keyPath, throwOnMissingSubKey: false); }
        catch { /* best effort */ }
    }

    [Fact]
    public void MigrateLegacyStartupEntry_HandsTheVoxDeckEntryToSideMic()
    {
        using (var key = Registry.CurrentUser.CreateSubKey(_keyPath))
        {
            key.SetValue("VoxDeck", "\"C:\\Old\\VoxDeck.exe\" --minimized");
            StartupManager.MigrateLegacyStartupEntry(key, @"C:\New\SideMic.exe");
        }

        using var read = Registry.CurrentUser.OpenSubKey(_keyPath);
        Assert.NotNull(read);
        Assert.Null(read!.GetValue("VoxDeck"));
        Assert.Equal("\"C:\\New\\SideMic.exe\" --minimized", read.GetValue("SideMic"));
    }

    [Fact]
    public void MigrateLegacyStartupEntry_KeepsAnExistingSideMicEntry()
    {
        using (var key = Registry.CurrentUser.CreateSubKey(_keyPath))
        {
            key.SetValue("VoxDeck", "\"C:\\Old\\VoxDeck.exe\" --minimized");
            key.SetValue("SideMic", "\"C:\\Mine\\SideMic.exe\" --minimized");
            StartupManager.MigrateLegacyStartupEntry(key, @"C:\New\SideMic.exe");
        }

        using var read = Registry.CurrentUser.OpenSubKey(_keyPath);
        Assert.NotNull(read);
        Assert.Null(read!.GetValue("VoxDeck"));
        Assert.Equal("\"C:\\Mine\\SideMic.exe\" --minimized", read.GetValue("SideMic"));
    }

    [Fact]
    public void MigrateLegacyStartupEntry_DoesNothingWithoutAnOldEntry()
    {
        using (var key = Registry.CurrentUser.CreateSubKey(_keyPath))
        {
            StartupManager.MigrateLegacyStartupEntry(key, @"C:\New\SideMic.exe");
        }

        using var read = Registry.CurrentUser.OpenSubKey(_keyPath);
        Assert.NotNull(read);
        Assert.Null(read!.GetValue("SideMic"));
    }
}
