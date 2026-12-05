using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace SideMic.App.SystemIntegration;

/// <summary>
/// Serves the phone remote (remote.html and its assets) and a JSON RPC endpoint on the local network.
/// A plain TcpListener instead of HttpListener: HttpListener needs an admin-registered URL reservation to
/// listen on anything but localhost. Every API call must carry the secret key from the QR code.
/// </summary>
public sealed class RemoteControlServer : IDisposable
{
    private const int MaxHeaderBytes = 16 * 1024;
    private const int MaxBodyBytes = 64 * 1024;
    private static readonly TimeSpan DefaultIoTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan DefaultRpcTimeout = TimeSpan.FromMinutes(6);

    // The phone names itself in these; a page left open from before the rename still sends the old ones.
    private const string KeyHeader = "X-SideMic-Key";
    private const string DeviceHeader = "X-SideMic-Device";
    private const string DeviceNameHeader = "X-SideMic-Device-Name";
    private const string LegacyKeyHeader = "X-VoxDeck-Key";
    private const string LegacyDeviceHeader = "X-VoxDeck-Device";
    private const string LegacyDeviceNameHeader = "X-VoxDeck-Device-Name";

    private readonly Func<string, RemoteCaller, Task<string>> _rpc;
    private readonly TimeSpan _ioTimeout;
    private readonly TimeSpan _rpcTimeout;
    private readonly object _sync = new();
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private byte[] _token = [];

    public RemoteControlServer(
        Func<string, RemoteCaller, Task<string>> rpc,
        TimeSpan? ioTimeout = null,
        TimeSpan? rpcTimeout = null)
    {
        _rpc = rpc;
        _ioTimeout = ioTimeout ?? DefaultIoTimeout;
        _rpcTimeout = rpcTimeout ?? DefaultRpcTimeout;
    }

    public bool Running { get; private set; }
    public int Port { get; private set; }
    public string? Error { get; private set; }

    public void Start(int port, string token)
    {
        lock (_sync)
        {
            StopLocked();
            Port = port;
            _token = Encoding.UTF8.GetBytes(token);
            try
            {
                var listener = new TcpListener(IPAddress.Any, port);
                listener.Start();
                _listener = listener;
                _cts = new CancellationTokenSource();
                Running = true;
                Error = null;
                _ = AcceptLoopAsync(listener, _cts.Token);
            }
            catch (SocketException ex) when (ex.SocketErrorCode == SocketError.AddressAlreadyInUse)
            {
                Error = BackendText.L($"端口 {port} 已被其他程序占用，请换一个端口。", $"Port {port} is already in use by another app. Try another port.");
            }
            catch (Exception ex)
            {
                Error = ex.Message;
            }
        }
    }

    public void Stop()
    {
        lock (_sync) StopLocked();
    }

    private void StopLocked()
    {
        _cts?.Cancel();
        _cts = null;
        try { _listener?.Stop(); } catch { }
        _listener = null;
        Running = false;
    }

    public void Dispose() => Stop();

    /// <summary>Addresses a phone on the same network can reach, best guesses first (Wi-Fi and Ethernet, not VPNs or virtual switches).</summary>
    public static List<string> GetLanAddresses()
    {
        var found = new List<(int Rank, string Address)>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up) continue;
            if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
            string desc = (nic.Description + " " + nic.Name).ToLowerInvariant();
            bool looksVirtual = desc.Contains("virtual") || desc.Contains("vethernet") || desc.Contains("hyper-v") ||
                                desc.Contains("vmware") || desc.Contains("virtualbox") || desc.Contains("vpn") ||
                                desc.Contains("tap") || desc.Contains("wsl") || desc.Contains("tailscale") || desc.Contains("zerotier");
            int rank = nic.NetworkInterfaceType switch
            {
                NetworkInterfaceType.Wireless80211 => 0,
                NetworkInterfaceType.Ethernet => 1,
                _ => 2
            } + (looksVirtual ? 10 : 0);

            foreach (var ua in nic.GetIPProperties().UnicastAddresses)
            {
                if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                var bytes = ua.Address.GetAddressBytes();
                if (bytes[0] == 169 && bytes[1] == 254) continue; // no DHCP lease
                found.Add((rank, ua.Address.ToString()));
            }
        }
        return found.OrderBy(f => f.Rank).Select(f => f.Address).Distinct().ToList();
    }

    public static string NewToken()
    {
        Span<byte> bytes = stackalloc byte[16];
        RandomNumberGenerator.Fill(bytes);
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(ct);
            }
            catch
            {
                break;
            }
            _ = HandleClientAsync(client, ct);
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken serverCt)
    {
        using var _ = client;
        try
        {
            var stream = client.GetStream();
            Request? request;
            using (var readCts = CancellationTokenSource.CreateLinkedTokenSource(serverCt))
            {
                readCts.CancelAfter(_ioTimeout);
                request = await ReadRequestAsync(stream, readCts.Token);
            }
            if (request is null) return;

            string ip = (client.Client.RemoteEndPoint as IPEndPoint)?.Address.MapToIPv4().ToString() ?? string.Empty;
            Response response;
            using (var rpcCts = CancellationTokenSource.CreateLinkedTokenSource(serverCt))
            {
                rpcCts.CancelAfter(_rpcTimeout);
                response = await RouteAsync(request, ip).WaitAsync(rpcCts.Token);
            }

            using (var writeCts = CancellationTokenSource.CreateLinkedTokenSource(serverCt))
            {
                writeCts.CancelAfter(_ioTimeout);
                await WriteResponseAsync(stream, response, writeCts.Token);
            }
        }
        catch
        {
            // Dropped connection, timeout or garbage: nothing to answer.
        }
    }

    private sealed record Request(string Method, string Path, string Query, Dictionary<string, string> Headers, byte[] Body);
    private sealed record Response(int Status, string ContentType, byte[] Body, bool Cache = false);

    private static async Task<Request?> ReadRequestAsync(NetworkStream stream, CancellationToken ct)
    {
        var buffer = new byte[MaxHeaderBytes];
        int read = 0;
        int headerEnd = -1;
        while (headerEnd < 0)
        {
            if (read == buffer.Length) return null;
            int n = await stream.ReadAsync(buffer.AsMemory(read), ct);
            if (n == 0) return null;
            read += n;
            headerEnd = IndexOf(buffer.AsSpan(0, read), "\r\n\r\n"u8);
        }

        var headerText = Encoding.ASCII.GetString(buffer, 0, headerEnd);
        var lines = headerText.Split("\r\n");
        var parts = lines[0].Split(' ');
        if (parts.Length < 3) return null;

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1))
        {
            int colon = line.IndexOf(':');
            if (colon > 0) headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
        }

        int contentLength = headers.TryGetValue("Content-Length", out var cl) && int.TryParse(cl, out var len) ? len : 0;
        if (contentLength < 0 || contentLength > MaxBodyBytes) return null;

        var body = new byte[contentLength];
        int bodyStart = headerEnd + 4;
        int already = Math.Min(read - bodyStart, contentLength);
        Array.Copy(buffer, bodyStart, body, 0, already);
        int got = already;
        while (got < contentLength)
        {
            int n = await stream.ReadAsync(body.AsMemory(got), ct);
            if (n == 0) return null;
            got += n;
        }

        string target = parts[1];
        int q = target.IndexOf('?');
        string path = Uri.UnescapeDataString(q >= 0 ? target[..q] : target);
        string query = q >= 0 ? target[(q + 1)..] : string.Empty;
        return new Request(parts[0].ToUpperInvariant(), path, query, headers, body);
    }

    private async Task<Response> RouteAsync(Request req, string ip)
    {
        if (req.Path == "/api/rpc")
        {
            if (req.Method != "POST") return Text(405, "Method Not Allowed");
            if (!req.Headers.TryGetValue(KeyHeader, out var key) && !req.Headers.TryGetValue(LegacyKeyHeader, out key)) return Text(403, "Forbidden");
            if (!KeyMatches(key)) return Text(403, "Forbidden");
            // The phone names itself; the name is percent-encoded so it fits in a header.
            string device = Header(req, DeviceHeader, LegacyDeviceHeader) ?? string.Empty;
            string name;
            try { name = Uri.UnescapeDataString(Header(req, DeviceNameHeader, LegacyDeviceNameHeader) ?? string.Empty); }
            catch (UriFormatException) { name = string.Empty; }
            string json = await _rpc(Encoding.UTF8.GetString(req.Body), new RemoteCaller(device, RemoteDeviceGate.CleanName(name), ip));
            return new Response(200, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(json));
        }

        if (req.Method != "GET") return Text(405, "Method Not Allowed");

        if (req.Path is "/" or "/remote" or "/remote.html")
        {
            // The page itself also needs the key, so a stranger probing the port learns nothing.
            string? key = ParseQuery(req.Query).GetValueOrDefault("k");
            if (key is null || !KeyMatches(key))
            {
                return Text(403, BackendText.L("请用 SideMic「设置 › 手机遥控」里的二维码或完整地址打开。", "Open using the QR code or full link in SideMic Settings > Phone remote."));
            }
            return Asset("remote.html") ?? Text(404, BackendText.L("remote.html 未找到，请重新构建前端。", "remote.html not found. Please rebuild the frontend."));
        }

        // Script and style bundles are the same for everyone; they carry no data.
        if (req.Path.StartsWith("/assets/", StringComparison.Ordinal) && !req.Path.Contains(".."))
        {
            return Asset(req.Path.TrimStart('/'), cache: true) ?? Text(404, "Not Found");
        }
        return Text(404, "Not Found");
    }

    private static string? Header(Request req, string name, string legacyName) =>
        req.Headers.GetValueOrDefault(name) ?? req.Headers.GetValueOrDefault(legacyName);

    private bool KeyMatches(string key)
    {
        byte[] given = Encoding.UTF8.GetBytes(key);
        lock (_sync)
        {
            return _token.Length > 0 && CryptographicOperations.FixedTimeEquals(given, _token);
        }
    }

    private static async Task WriteResponseAsync(NetworkStream stream, Response res, CancellationToken ct)
    {
        string reason = res.Status switch { 200 => "OK", 403 => "Forbidden", 404 => "Not Found", 405 => "Method Not Allowed", _ => "Error" };
        var head = new StringBuilder()
            .Append($"HTTP/1.1 {res.Status} {reason}\r\n")
            .Append($"Content-Type: {res.ContentType}\r\n")
            .Append($"Content-Length: {res.Body.Length}\r\n")
            .Append(res.Cache ? "Cache-Control: public, max-age=31536000, immutable\r\n" : "Cache-Control: no-store\r\n")
            .Append("X-Content-Type-Options: nosniff\r\n")
            .Append("Referrer-Policy: no-referrer\r\n")
            .Append("Connection: close\r\n\r\n");
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head.ToString()), ct);
        await stream.WriteAsync(res.Body, ct);
    }

    private static Response Text(int status, string text) =>
        new(status, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(text));

    private static Response? Asset(string relPath, bool cache = false)
    {
        var bytes = WebAssets.Read(relPath);
        return bytes is null ? null : new Response(200, WebAssets.ContentType(Path.GetExtension(relPath)), bytes, cache);
    }

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = pair.IndexOf('=');
            if (eq > 0) result[Uri.UnescapeDataString(pair[..eq])] = Uri.UnescapeDataString(pair[(eq + 1)..]);
        }
        return result;
    }

    private static int IndexOf(ReadOnlySpan<byte> haystack, ReadOnlySpan<byte> needle) => haystack.IndexOf(needle);
}

/// <summary>The built front end, either embedded in the exe (release) or in wwwroot next to it (debug).</summary>
public static class WebAssets
{
    private static readonly Dictionary<string, string> Embedded = BuildMap();

    private static Dictionary<string, string> BuildMap()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in Assembly.GetExecutingAssembly().GetManifestResourceNames())
        {
            var normalized = name.Replace('\\', '/');
            if (normalized.StartsWith("wwwroot/", StringComparison.OrdinalIgnoreCase)) map[normalized] = name;
        }
        return map;
    }

    public static byte[]? Read(string relPath)
    {
        relPath = relPath.Replace('\\', '/').TrimStart('/');
        if (relPath.Contains("..")) return null;

        if (Embedded.TryGetValue($"wwwroot/{relPath}", out var resource))
        {
            using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource);
            if (s is null) return null;
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            return ms.ToArray();
        }

        var file = Path.Combine(AppContext.BaseDirectory, "wwwroot", relPath);
        return File.Exists(file) ? File.ReadAllBytes(file) : null;
    }

    public static string ContentType(string ext) => ext.ToLowerInvariant() switch
    {
        ".html" => "text/html; charset=utf-8",
        ".js" or ".mjs" => "application/javascript; charset=utf-8",
        ".css" => "text/css; charset=utf-8",
        ".svg" => "image/svg+xml",
        ".png" => "image/png",
        ".json" => "application/json; charset=utf-8",
        ".woff2" => "font/woff2",
        _ => "application/octet-stream"
    };
}
