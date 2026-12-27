using System.Diagnostics;
using System.Runtime.InteropServices;

namespace SideMic.App.SystemIntegration;

/// <summary>
/// Windows blocks the low-level keyboard hook from seeing keys typed into an elevated window while
/// SideMic runs without elevation, so hotkeys die silently in games started as administrator.
/// This polls the foreground window and reports each such program once per run.
/// </summary>
public sealed class ElevatedForegroundWatcher : IDisposable
{
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint TokenQuery = 0x0008;
    private const int TokenElevationClass = 20;
    private const int ErrorAccessDenied = 5;

    private static readonly HashSet<string> IgnoredProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "taskmgr", "consent", "LogonUI", "SecurityHealthSystray", "SystemSettings", "regedit", "mmc", "msiexec"
    };

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(IntPtr token, int infoClass, out int info, int length, out int returned);

    private readonly HashSet<string> _reported = new(StringComparer.OrdinalIgnoreCase);
    private readonly uint _ownPid = (uint)Environment.ProcessId;
    private readonly Func<bool> _isSelfElevated;
    private System.Threading.Timer? _timer;
    private int _busy;

    /// <summary>Raised with the process name (no extension) the first time it is seen in front while elevated.</summary>
    public event Action<string>? ElevatedForegroundDetected;

    public ElevatedForegroundWatcher(Func<bool> isSelfElevated)
    {
        _isSelfElevated = isSelfElevated;
    }

    public void Start()
    {
        if (_timer is not null) return;
        _timer = new System.Threading.Timer(_ => Poll(), null, 2000, 1500);
    }

    internal static bool ShouldReport(string processName, bool alreadyReported) =>
        !alreadyReported && !string.IsNullOrWhiteSpace(processName) && !IgnoredProcesses.Contains(processName);

    private void Poll()
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            if (_isSelfElevated()) return;
            var hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return;
            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0 || pid == _ownPid) return;
            if (!IsElevatedProcess(pid)) return;

            string name;
            try
            {
                using var p = Process.GetProcessById((int)pid);
                name = p.ProcessName;
            }
            catch
            {
                return;
            }

            bool already;
            lock (_reported) already = _reported.Contains(name);
            if (!ShouldReport(name, already)) return;
            lock (_reported) _reported.Add(name);
            ElevatedForegroundDetected?.Invoke(name);
        }
        catch
        {
            // A background poll must never take the app down.
        }
        finally
        {
            Volatile.Write(ref _busy, 0);
        }
    }

    /// <summary>True when the process token is elevated, or when we may open the process but not its token (higher integrity).</summary>
    private static bool IsElevatedProcess(uint pid)
    {
        IntPtr proc = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (proc == IntPtr.Zero) return false; // protected or gone: cannot tell, so stay quiet
        try
        {
            if (!OpenProcessToken(proc, TokenQuery, out var token))
                return Marshal.GetLastWin32Error() == ErrorAccessDenied;
            try
            {
                return GetTokenInformation(token, TokenElevationClass, out int elevated, sizeof(int), out _) && elevated != 0;
            }
            finally
            {
                CloseHandle(token);
            }
        }
        finally
        {
            CloseHandle(proc);
        }
    }

    public void Dispose()
    {
        _timer?.Dispose();
        _timer = null;
    }
}
