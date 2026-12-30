using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using SideMic.App.Models;

namespace SideMic.App.Audio;

/// <summary>Lists the programs whose sound can be sent: those using audio, those with a window, and those already chosen.</summary>
internal static class AppAudioCatalog
{
    /// <summary>Windows components: they make no sound of their own, or (Explorer) are the parent of nearly every program.</summary>
    private static readonly HashSet<string> Hidden = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer.exe", "applicationframehost.exe", "audiodg.exe", "svchost.exe", "sihost.exe", "dwm.exe",
        "textinputhost.exe", "systemsettings.exe", "shellexperiencehost.exe", "shellhost.exe", "searchhost.exe",
        "startmenuexperiencehost.exe", "lockapp.exe", "rundll32.exe", "dllhost.exe", "msedgewebview2.exe"
    };

    private static readonly ConcurrentDictionary<string, (string Name, string? Icon)> Details = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Last known path per exe, so a chosen program keeps its name and icon after it exits.</summary>
    private static readonly ConcurrentDictionary<string, string> KnownPaths = new(StringComparer.OrdinalIgnoreCase);

    public static List<AppAudioProgram> List(IReadOnlyCollection<string> chosen, IReadOnlySet<string> captured)
    {
        var tree = ProcessTree.Snapshot();
        uint ownPid = (uint)Environment.ProcessId;
        string ownExe = tree.Find(ownPid)?.Exe ?? "SideMic.exe";
        var found = new Dictionary<string, (uint Pid, bool Playing)>(StringComparer.OrdinalIgnoreCase);

        void Add(uint pid, bool playing)
        {
            if (tree.FindApp(pid) is not { } app || Hidden.Contains(app.Exe) ||
                string.Equals(app.Exe, ownExe, StringComparison.OrdinalIgnoreCase) || tree.IsInTree(pid, ownPid)) return;
            bool wasPlaying = found.TryGetValue(app.Exe, out var known) && known.Playing;
            found[app.Exe] = (app.Pid, playing || wasPlaying);
        }

        foreach (var (pid, playing) in GetAudioSessions()) Add(pid, playing);
        foreach (uint pid in GetWindowProcesses()) Add(pid, false);

        var result = new List<AppAudioProgram>();
        foreach (var (exe, info) in found) result.Add(Describe(exe, ProcessTree.GetPath(info.Pid), running: true, info.Playing));
        foreach (string exe in chosen)
        {
            if (!found.ContainsKey(exe)) result.Add(Describe(exe, null, tree.IsRunning(exe), playing: false));
        }
        foreach (var p in result) p.Capturing = captured.Contains(p.Exe);

        return [.. result.OrderByDescending(p => p.Playing).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    private static AppAudioProgram Describe(string exe, string? path, bool running, bool playing)
    {
        if (path is not null) KnownPaths[exe] = path;
        else KnownPaths.TryGetValue(exe, out path);

        var (name, icon) = path is null ? (Path.GetFileNameWithoutExtension(exe), null) : Details.GetOrAdd(path, LoadDetails);
        return new AppAudioProgram { Exe = exe, Name = name, Icon = icon, Running = running, Playing = playing };
    }

    private static (string Name, string? Icon) LoadDetails(string path)
    {
        string name = Path.GetFileNameWithoutExtension(path);
        string? icon = null;
        try
        {
            string? description = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim();
            if (!string.IsNullOrEmpty(description)) name = description;
        }
        catch
        {
            // Keep the file name.
        }
        try
        {
            using var ico = Icon.ExtractAssociatedIcon(path);
            if (ico is not null)
            {
                using var bmp = ico.ToBitmap();
                using var ms = new MemoryStream();
                bmp.Save(ms, ImageFormat.Png);
                icon = "data:image/png;base64," + Convert.ToBase64String(ms.ToArray());
            }
        }
        catch
        {
            // The page shows a generic icon.
        }
        return (name, icon);
    }

    private static List<(uint Pid, bool Playing)> GetAudioSessions()
    {
        var result = new List<(uint, bool)>();
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                using (device)
                {
                    try
                    {
                        var sessions = device.AudioSessionManager.Sessions;
                        for (int i = 0; i < sessions.Count; i++)
                        {
                            using var session = sessions[i];
                            if (session.IsSystemSoundsSession || session.GetProcessID == 0) continue;
                            bool playing = session.State == AudioSessionState.AudioSessionStateActive &&
                                           session.AudioMeterInformation.MasterPeakValue > 1e-4f;
                            result.Add((session.GetProcessID, playing));
                        }
                    }
                    catch
                    {
                        // One broken device must not hide the rest.
                    }
                }
            }
        }
        catch
        {
            // No audio service: windows are still listed.
        }
        return result;
    }

    private static HashSet<uint> GetWindowProcesses()
    {
        var pids = new HashSet<uint>();
        EnumWindows((hwnd, param) =>
        {
            if (IsWindowVisible(hwnd) && GetWindowTextLength(hwnd) > 0 &&
                !(DwmGetWindowAttribute(hwnd, 14 /* DWMWA_CLOAKED */, out int cloaked, sizeof(int)) == 0 && cloaked != 0))
            {
                _ = GetWindowThreadProcessId(hwnd, out uint pid);
                pids.Add(pid);
            }
            return true;
        }, IntPtr.Zero);
        return pids;
    }

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr param);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr param);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetWindowTextLengthW")]
    private static extern int GetWindowTextLength(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
}
