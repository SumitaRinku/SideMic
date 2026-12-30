using System.Runtime.InteropServices;

namespace SideMic.App.Audio;

internal readonly record struct ProcessEntry(uint Pid, uint ParentPid, string Exe);

/// <summary>A snapshot of the running processes, with safe walks up the parent chain.</summary>
internal sealed class ProcessTree
{
    private const string WebViewExe = "msedgewebview2.exe";

    private readonly Dictionary<uint, ProcessEntry> _byPid;
    private readonly Func<uint, long> _startTime;
    private readonly Dictionary<uint, long> _startTimes = [];

    /// <param name="startTime">Creation time of a process, 0 if unknown. Tells a real parent from a reused PID.</param>
    public ProcessTree(IEnumerable<ProcessEntry> entries, Func<uint, long> startTime)
    {
        _byPid = [];
        foreach (var e in entries) _byPid[e.Pid] = e;
        _startTime = startTime;
    }

    public static ProcessTree Snapshot() => new(EnumerateProcesses(), GetStartTime);

    public ProcessEntry? Find(uint pid) => _byPid.TryGetValue(pid, out var e) ? e : null;

    public bool IsRunning(string exe) => _byPid.Values.Any(e => string.Equals(e.Exe, exe, StringComparison.OrdinalIgnoreCase));

    /// <summary>The living ancestors of a process, nearest first.</summary>
    public IEnumerable<ProcessEntry> Ancestors(uint pid)
    {
        var seen = new HashSet<uint> { pid };
        while (_byPid.TryGetValue(pid, out var entry) &&
               entry.ParentPid != 0 &&
               seen.Add(entry.ParentPid) &&
               _byPid.TryGetValue(entry.ParentPid, out var parent))
        {
            // Windows keeps a dead parent's PID and may hand it to a newer, unrelated process.
            long childStart = StartTime(pid);
            long parentStart = StartTime(parent.Pid);
            if (childStart != 0 && parentStart != 0 && parentStart > childStart) yield break;
            yield return parent;
            pid = parent.Pid;
        }
    }

    private long StartTime(uint pid)
    {
        if (!_startTimes.TryGetValue(pid, out long time)) _startTimes[pid] = time = _startTime(pid);
        return time;
    }

    /// <summary>The app a process belongs to: WebView2 helpers count as the program that hosts them.</summary>
    public ProcessEntry? FindApp(uint pid)
    {
        if (Find(pid) is not { } entry) return null;
        if (!IsWebView(entry)) return entry;
        foreach (var ancestor in Ancestors(pid))
        {
            if (!IsWebView(ancestor)) return ancestor;
        }
        return entry;
    }

    public bool IsInTree(uint pid, uint rootPid) => pid == rootPid || Ancestors(pid).Any(a => a.Pid == rootPid);

    /// <summary>
    /// The process trees to capture for the chosen programs. A tree nested in another chosen tree is left out, since
    /// capturing both would send it twice, and so is any tree containing SideMic, which would feed back into itself.
    /// </summary>
    public List<ProcessEntry> ResolveRoots(IReadOnlyCollection<string> exeNames, uint ownPid)
    {
        var names = new HashSet<string>(exeNames, StringComparer.OrdinalIgnoreCase);
        var avoid = new HashSet<uint> { ownPid };
        foreach (var a in Ancestors(ownPid)) avoid.Add(a.Pid);

        var roots = new List<ProcessEntry>();
        foreach (var entry in _byPid.Values)
        {
            if (!names.Contains(entry.Exe) || avoid.Contains(entry.Pid)) continue;
            // An ancestor that is skipped captures nothing, so it must not suppress this tree.
            if (Ancestors(entry.Pid).Any(a => a.Pid == ownPid || (names.Contains(a.Exe) && !avoid.Contains(a.Pid)))) continue;
            roots.Add(entry);
        }
        return roots;
    }

    private static bool IsWebView(ProcessEntry e) => string.Equals(e.Exe, WebViewExe, StringComparison.OrdinalIgnoreCase);

    private static List<ProcessEntry> EnumerateProcesses()
    {
        var list = new List<ProcessEntry>(400);
        IntPtr snapshot = CreateToolhelp32Snapshot(0x2 /* TH32CS_SNAPPROCESS */, 0);
        if (snapshot == new IntPtr(-1)) return list;
        try
        {
            var pe = new ProcessEntry32 { Size = (uint)Marshal.SizeOf<ProcessEntry32>() };
            for (bool ok = Process32First(snapshot, ref pe); ok; ok = Process32Next(snapshot, ref pe))
            {
                list.Add(new ProcessEntry(pe.ProcessId, pe.ParentProcessId, pe.ExeFile));
            }
        }
        finally
        {
            CloseHandle(snapshot);
        }
        return list;
    }

    private static long GetStartTime(uint pid)
    {
        IntPtr handle = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (handle == IntPtr.Zero) return 0;
        try
        {
            return GetProcessTimes(handle, out long created, out _, out _, out _) ? created : 0;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    public static string? GetPath(uint pid)
    {
        IntPtr handle = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (handle == IntPtr.Zero) return null;
        try
        {
            var buffer = new char[1024];
            int length = buffer.Length;
            return QueryFullProcessImageName(handle, 0, buffer, ref length) ? new string(buffer, 0, length) : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private const uint ProcessQueryLimitedInformation = 0x1000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry32
    {
        public uint Size;
        public uint Usage;
        public uint ProcessId;
        public IntPtr DefaultHeapId;
        public uint ModuleId;
        public uint Threads;
        public uint ParentProcessId;
        public int BasePriority;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string ExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "Process32FirstW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32First(IntPtr snapshot, ref ProcessEntry32 entry);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "Process32NextW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32Next(IntPtr snapshot, ref ProcessEntry32 entry);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetProcessTimes(IntPtr process, out long created, out long exited, out long kernel, out long user);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, [Out] char[] path, ref int length);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);
}
