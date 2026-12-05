using Microsoft.Win32;

namespace SideMic.App.SystemIntegration;

public static class StartupManager
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppValueName = "SideMic";

    /// <summary>The value VoxDeck wrote before the rename.</summary>
    private const string LegacyAppValueName = "VoxDeck";

    public static bool IsStartupEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            var val = key?.GetValue(AppValueName) as string;
            return !string.IsNullOrWhiteSpace(val);
        }
        catch
        {
            return false;
        }
    }

    public static void SetStartupEnabled(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
                            ?? Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
            if (key is null) return;

            if (enabled)
            {
                var exePath = Environment.ProcessPath;
                if (!string.IsNullOrWhiteSpace(exePath))
                {
                    key.SetValue(AppValueName, $"\"{exePath}\" --minimized");
                }
            }
            else
            {
                key.DeleteValue(AppValueName, throwOnMissingValue: false);
            }
        }
        catch
        {
            // Ignore registry permission issues
        }
    }

    /// <summary>
    /// Takes over an autostart entry left by VoxDeck: the old value is removed and SideMic gets the entry,
    /// pointing at the executable running now. Nothing happens when there is no old entry.
    /// </summary>
    public static void MigrateLegacyStartupEntry()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            if (key is not null) MigrateLegacyStartupEntry(key, Environment.ProcessPath);
        }
        catch
        {
            // Ignore registry permission issues
        }
    }

    /// <summary>Tests pass a throwaway key instead of the real Run key.</summary>
    internal static void MigrateLegacyStartupEntry(RegistryKey runKey, string? exePath)
    {
        if (runKey.GetValue(LegacyAppValueName) is not string legacy || string.IsNullOrWhiteSpace(legacy)) return;
        runKey.DeleteValue(LegacyAppValueName, throwOnMissingValue: false);
        if (runKey.GetValue(AppValueName) is null && !string.IsNullOrWhiteSpace(exePath))
        {
            runKey.SetValue(AppValueName, $"\"{exePath}\" --minimized");
        }
    }
}
