using SideMic.App.Models;

namespace SideMic.App.SystemIntegration;

/// <summary>Who is calling: the id and name the phone keeps for itself, and where it calls from.</summary>
public sealed record RemoteCaller(string DeviceId, string Name, string Ip);

public enum RemoteAccess
{
    Allowed,
    /// <summary>New device, waiting for someone at the PC to allow it.</summary>
    Pending,
    /// <summary>Blocked at the PC, or refused when it asked.</summary>
    Blocked,
    /// <summary>New devices are turned away for now; nobody was asked.</summary>
    Paused,
    /// <summary>No device id: a page from before devices were tracked.</summary>
    Unknown
}

public sealed class RemoteDeviceView
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool Blocked { get; set; }
    public bool Online { get; set; }
    public string LastIp { get; set; } = string.Empty;
    public DateTime? LastSeenUtc { get; set; }
}

public sealed class RemotePendingView
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Ip { get; set; } = string.Empty;
}

public sealed class RemoteDevicesState
{
    public List<RemoteDeviceView> Devices { get; set; } = [];
    public List<RemotePendingView> Pending { get; set; } = [];
    public bool BlockNew { get; set; }
    public int Online { get; set; }
}

/// <summary>
/// Which phones may control SideMic. The secret in the QR code only lets a phone ask; the first
/// time a phone asks, someone at the PC allows it (it joins the list) or refuses it (it joins the
/// list as blocked). Who is online is only kept in memory.
/// </summary>
public sealed class RemoteDeviceGate
{
    /// <summary>The phone polls every second; a few missed polls and it counts as gone.</summary>
    public static readonly TimeSpan OnlineWindow = TimeSpan.FromSeconds(5);
    /// <summary>A request nobody answered goes away once the phone stops asking.</summary>
    public static readonly TimeSpan PendingWindow = TimeSpan.FromSeconds(30);

    private readonly object _lock = new();
    private readonly Dictionary<string, (DateTime At, string Ip)> _seen = new();
    private readonly Dictionary<string, (RemotePendingView Device, DateTime LastAsked)> _pending = new();
    private HashSet<string> _onlineLastSweep = new();

    public Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

    /// <summary>
    /// Decides one request. <paramref name="changed"/> says the PC's view moved (a new request, or a
    /// device came online), so it can be told.
    /// </summary>
    public RemoteAccess Check(RemoteCaller caller, AppSettings settings, out bool changed)
    {
        changed = false;
        if (!IsValidId(caller.DeviceId)) return RemoteAccess.Unknown;
        var now = Clock();
        var known = settings.RemoteDevices.FirstOrDefault(d => d.Id == caller.DeviceId);
        lock (_lock)
        {
            if (known is not null)
            {
                if (_pending.Remove(caller.DeviceId)) changed = true;
                bool wasOnline = _seen.TryGetValue(caller.DeviceId, out var seen) && now - seen.At < OnlineWindow;
                _seen[caller.DeviceId] = (now, caller.Ip);
                if (!wasOnline && !known.Blocked) changed = true;
                return known.Blocked ? RemoteAccess.Blocked : RemoteAccess.Allowed;
            }
            if (settings.RemoteBlockNewDevices)
            {
                changed = _pending.Remove(caller.DeviceId);
                return RemoteAccess.Paused;
            }
            changed = !_pending.ContainsKey(caller.DeviceId);
            _pending[caller.DeviceId] = (new RemotePendingView { Id = caller.DeviceId, Name = caller.Name, Ip = caller.Ip }, now);
            return RemoteAccess.Pending;
        }
    }

    /// <summary>Takes a request off the waiting list (allowed or refused) and returns it.</summary>
    public RemotePendingView? TakePending(string id)
    {
        lock (_lock)
        {
            if (!_pending.Remove(id, out var p)) return null;
            return p.Device;
        }
    }

    public void ClearPending()
    {
        lock (_lock) _pending.Clear();
    }

    /// <summary>Drops stale requests and notices phones that went away. True when the view changed.</summary>
    public bool Sweep(AppSettings settings)
    {
        var now = Clock();
        lock (_lock)
        {
            bool changed = false;
            foreach (var id in _pending.Where(p => now - p.Value.LastAsked > PendingWindow).Select(p => p.Key).ToList())
            {
                _pending.Remove(id);
                changed = true;
            }
            var online = OnlineIds(settings, now);
            if (!online.SetEquals(_onlineLastSweep)) changed = true;
            _onlineLastSweep = online;
            return changed;
        }
    }

    public RemoteDevicesState GetState(AppSettings settings, bool running)
    {
        var now = Clock();
        lock (_lock)
        {
            var devices = settings.RemoteDevices.Select(d =>
            {
                bool seen = _seen.TryGetValue(d.Id, out var s);
                return new RemoteDeviceView
                {
                    Id = d.Id,
                    Name = d.Name,
                    Blocked = d.Blocked,
                    Online = running && !d.Blocked && seen && now - s.At < OnlineWindow,
                    LastIp = seen ? s.Ip : d.LastIp,
                    LastSeenUtc = seen ? s.At : d.LastSeenUtc
                };
            }).ToList();
            return new RemoteDevicesState
            {
                Devices = devices,
                Pending = running ? [.. _pending.Values.OrderBy(p => p.LastAsked).Select(p => p.Device)] : [],
                BlockNew = settings.RemoteBlockNewDevices,
                Online = devices.Count(d => d.Online)
            };
        }
    }

    /// <summary>Last-seen times worth keeping across restarts.</summary>
    public (DateTime At, string Ip)? LastSeen(string id)
    {
        lock (_lock) return _seen.TryGetValue(id, out var s) ? s : null;
    }

    private HashSet<string> OnlineIds(AppSettings settings, DateTime now) =>
        settings.RemoteDevices
            .Where(d => !d.Blocked && _seen.TryGetValue(d.Id, out var s) && now - s.At < OnlineWindow)
            .Select(d => d.Id)
            .ToHashSet();

    /// <summary>The phone makes 32 hex characters; anything else is refused before it is stored.</summary>
    public static bool IsValidId(string id) => id.Length is >= 16 and <= 64 && id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

    /// <summary>What the phone calls itself, made safe to show and store.</summary>
    public static string CleanName(string? name)
    {
        name = new string((name ?? string.Empty).Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (name.Length > 40) name = name[..40];
        return name.Length == 0 ? BackendText.L("手机", "Phone") : name;
    }
}
