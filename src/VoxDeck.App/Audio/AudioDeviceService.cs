using System.Diagnostics;
using Microsoft.Win32;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using VoxDeck.App.Models;

namespace VoxDeck.App.Audio;

public static class VirtualDeviceMatcher
{
    private static readonly (string Keyword, string Family, int FamilyPriority)[] VirtualKeywords =
    [
        ("vb-audio", "VB-Audio Virtual Cable", 100),
        ("vb-cable", "VB-Audio Virtual Cable", 100),
        ("cable input", "VB-Audio Virtual Cable", 95),
        ("cable output", "VB-Audio Virtual Cable", 95),
        ("voicemeeter", "VB-Audio Voicemeeter", 90),
        ("virtual audio cable", "Virtual Audio Cable", 85),
        ("virtual cable", "Virtual Audio Cable", 80),
        ("steelseries sonar", "SteelSeries Sonar", 70),
        ("elgato wave", "Elgato Wave Link", 70),
        ("steam streaming microphone", "Steam Streaming Audio", 50),
        ("todesk virtual", "ToDesk Virtual Audio", 40),
        ("virtual audio", "Virtual Audio", 30)
    ];

    public static (bool IsVirtual, string Family, int Priority) ClassifyDevice(string friendlyName, string interfaceName)
    {
        var combined = $"{friendlyName} {interfaceName}".ToLowerInvariant();
        foreach (var (keyword, family, priority) in VirtualKeywords)
        {
            if (combined.Contains(keyword, StringComparison.Ordinal))
            {
                return (true, family, priority);
            }
        }
        return (false, string.Empty, 0);
    }

    public static string NormalizeAdapterKey(string interfaceName, string friendlyName)
    {
        if (!string.IsNullOrWhiteSpace(interfaceName))
        {
            return interfaceName.Trim().ToLowerInvariant();
        }
        var openParen = friendlyName.IndexOf('(');
        var closeParen = friendlyName.LastIndexOf(')');
        if (openParen >= 0 && closeParen > openParen)
        {
            return friendlyName[(openParen + 1)..closeParen].Trim().ToLowerInvariant();
        }
        return friendlyName.Trim().ToLowerInvariant();
    }

    public static int ScoreRenderCandidate(AudioDeviceInfo render, AudioDeviceInfo capture)
    {
        int score = 0;

        var renderKey = NormalizeAdapterKey(render.DeviceInterfaceName, render.FriendlyName);
        var captureKey = NormalizeAdapterKey(capture.DeviceInterfaceName, capture.FriendlyName);
        if (!string.IsNullOrEmpty(renderKey) && string.Equals(renderKey, captureKey, StringComparison.OrdinalIgnoreCase))
        {
            score += 1000;
        }
        else if (!string.IsNullOrEmpty(render.VirtualFamily) &&
                 string.Equals(render.VirtualFamily, capture.VirtualFamily, StringComparison.OrdinalIgnoreCase))
        {
            score += 500;
        }
        else
        {
            return int.MinValue;
        }

        // Strongly prefer standard 2-channel endpoints over 16-ch or multi-channel endpoints
        var nameLower = render.FriendlyName.ToLowerInvariant();
        if (nameLower.Contains("16 ch", StringComparison.Ordinal) ||
            nameLower.Contains("16ch", StringComparison.Ordinal) ||
            render.Channels > 2)
        {
            score -= 400;
        }
        else if (render.Channels == 2 || render.Channels == 0)
        {
            score += 200;
        }

        if (nameLower.Contains("cable input", StringComparison.Ordinal) ||
            nameLower.Contains("扬声器", StringComparison.Ordinal) ||
            nameLower.Contains("speakers", StringComparison.Ordinal))
        {
            score += 120;
        }

        // For Voicemeeter, try to pair matching strip/VAIO suffix if present
        if (capture.VirtualFamily.Contains("Voicemeeter", StringComparison.OrdinalIgnoreCase))
        {
            if (capture.FriendlyName.Contains("AUX", StringComparison.OrdinalIgnoreCase) &&
                render.FriendlyName.Contains("AUX", StringComparison.OrdinalIgnoreCase))
            {
                score += 150;
            }
            else if (capture.FriendlyName.Contains("VAIO3", StringComparison.OrdinalIgnoreCase) &&
                     render.FriendlyName.Contains("VAIO3", StringComparison.OrdinalIgnoreCase))
            {
                score += 150;
            }
            else if (!capture.FriendlyName.Contains("AUX", StringComparison.OrdinalIgnoreCase) &&
                     !capture.FriendlyName.Contains("VAIO3", StringComparison.OrdinalIgnoreCase) &&
                     !render.FriendlyName.Contains("AUX", StringComparison.OrdinalIgnoreCase) &&
                     !render.FriendlyName.Contains("VAIO3", StringComparison.OrdinalIgnoreCase))
            {
                score += 150;
            }
        }

        if (!render.IsMuted) score += 20;
        return score;
    }

    public static List<VirtualMicPair> BuildPairs(
        IReadOnlyList<AudioDeviceInfo> renderDevices,
        IReadOnlyList<AudioDeviceInfo> captureDevices)
    {
        var pairs = new List<VirtualMicPair>();
        var virtualCaptures = captureDevices.Where(c => c.IsVirtual).ToList();
        var virtualRenders = renderDevices.Where(r => r.IsVirtual).ToList();

        foreach (var cap in virtualCaptures)
        {
            AudioDeviceInfo? bestRender = null;
            int bestScore = int.MinValue;

            foreach (var ren in virtualRenders)
            {
                int score = ScoreRenderCandidate(ren, cap);
                if (score > bestScore)
                {
                    bestScore = score;
                    bestRender = ren;
                }
            }

            pairs.Add(new VirtualMicPair
            {
                CaptureDevice = cap,
                RenderDevice = bestScore > int.MinValue ? bestRender : null,
                Family = cap.VirtualFamily
            });
        }

        return pairs
            .OrderByDescending(p => ClassifyDevice(p.CaptureDevice.FriendlyName, p.CaptureDevice.DeviceInterfaceName).Priority)
            .ThenByDescending(p => p.RenderDevice is not null)
            .ThenBy(p => p.CaptureDevice.FriendlyName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}

public sealed class AudioDeviceService : IDisposable
{
    private readonly MMDeviceEnumerator _enumerator = new();
    private readonly DeviceNotificationClient _notificationClient;
    private readonly object _debounceLock = new();
    private readonly object _cacheLock = new();
    private DeviceInventory? _cachedInventory;
    private System.Threading.Timer? _debounceTimer;
    private bool _disposed;

    public event Action? DevicesChanged;

    public AudioDeviceService()
    {
        _notificationClient = new DeviceNotificationClient(ScheduleDevicesChanged);
        _enumerator.RegisterEndpointNotificationCallback(_notificationClient);
    }

    private void ScheduleDevicesChanged()
    {
        if (_disposed) return;
        lock (_debounceLock)
        {
            _debounceTimer?.Dispose();
            _debounceTimer = new System.Threading.Timer(_ =>
            {
                if (_disposed) return;
                _ = GetInventory(forceRefresh: true);
                DevicesChanged?.Invoke();
            }, null, 250, Timeout.Infinite);
        }
    }

    public DeviceInventory GetInventory(bool forceRefresh = false)
    {
        if (!forceRefresh)
        {
            lock (_cacheLock)
            {
                if (_cachedInventory is not null)
                {
                    return _cachedInventory;
                }
            }
        }

        string? defaultRenderId = TryGetDefaultDeviceId(DataFlow.Render, Role.Multimedia);
        string? defaultCaptureId = TryGetDefaultDeviceId(DataFlow.Capture, Role.Communications)
                                   ?? TryGetDefaultDeviceId(DataFlow.Capture, Role.Multimedia);

        var renders = EnumerateFlow(DataFlow.Render, AudioFlow.Render, defaultRenderId);
        var captures = EnumerateFlow(DataFlow.Capture, AudioFlow.Capture, defaultCaptureId);
        var pairs = VirtualDeviceMatcher.BuildPairs(renders, captures);

        var inv = new DeviceInventory
        {
            RenderDevices = renders,
            CaptureDevices = captures,
            VirtualPairs = pairs
        };

        lock (_cacheLock)
        {
            _cachedInventory = inv;
        }
        return inv;
    }

    public MMDevice? GetDeviceById(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        try
        {
            var dev = _enumerator.GetDevice(id);
            return dev.State == DeviceState.Active ? dev : null;
        }
        catch
        {
            return null;
        }
    }

    public MMDevice? GetDefaultRenderDevice()
    {
        try
        {
            return _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        }
        catch
        {
            return null;
        }
    }

    public bool FixEndpointAudioHealth(string deviceId)
    {
        using var device = GetDeviceById(deviceId);
        if (device is null) return false;

        try
        {
            var vol = device.AudioEndpointVolume;
            if (vol.Mute)
            {
                vol.Mute = false;
            }
            if (vol.MasterVolumeLevelScalar < 0.8f)
            {
                vol.MasterVolumeLevelScalar = 1.0f;
            }
            ScheduleDevicesChanged();
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static void OpenWindowsSoundSettings()
    {
        try
        {
            Process.Start(new ProcessStartInfo("mmsys.cpl") { UseShellExecute = true });
        }
        catch
        {
            Process.Start(new ProcessStartInfo("ms-settings:sound") { UseShellExecute = true });
        }
    }

    private string? TryGetDefaultDeviceId(DataFlow flow, Role role)
    {
        try
        {
            using var dev = _enumerator.GetDefaultAudioEndpoint(flow, role);
            return dev.ID;
        }
        catch
        {
            return null;
        }
    }

    private List<AudioDeviceInfo> EnumerateFlow(DataFlow flow, AudioFlow modelFlow, string? defaultId)
    {
        var list = new List<AudioDeviceInfo>();
        try
        {
            var collection = _enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active);
            foreach (var dev in collection)
            {
                using (dev)
                {
                    try
                    {
                        var friendly = dev.FriendlyName ?? dev.ID;
                        var iface = SafeGetInterfaceName(dev);
                        var (isVirtual, family, _) = VirtualDeviceMatcher.ClassifyDevice(friendly, iface);

                        float scalar = 1.0f;
                        bool muted = false;
                        try
                        {
                            scalar = dev.AudioEndpointVolume.MasterVolumeLevelScalar;
                            muted = dev.AudioEndpointVolume.Mute;
                        }
                        catch
                        {
                            // Some endpoints do not expose AudioEndpointVolume
                        }

                        int sampleRate = 48000;
                        int channels = 2;
                        try
                        {
                            var mix = dev.AudioClient.MixFormat;
                            sampleRate = mix.SampleRate;
                            channels = mix.Channels;
                        }
                        catch
                        {
                            // Fallback
                        }

                        list.Add(new AudioDeviceInfo
                        {
                            Id = dev.ID,
                            FriendlyName = friendly,
                            DeviceInterfaceName = iface,
                            DataFlow = modelFlow,
                            IsDefault = string.Equals(dev.ID, defaultId, StringComparison.OrdinalIgnoreCase),
                            IsVirtual = isVirtual,
                            VirtualFamily = family,
                            VolumeScalar = scalar,
                            IsMuted = muted,
                            SampleRate = sampleRate,
                            Channels = channels,
                            HasAudioEnhancements = DetectAudioEnhancements(dev.ID, flow)
                        });
                    }
                    catch
                    {
                        // Skip malformed or disconnecting endpoints
                    }
                }
            }
        }
        catch
        {
            // Ignore enumeration errors
        }

        return list
            .OrderByDescending(d => d.IsDefault)
            .ThenBy(d => d.FriendlyName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string SafeGetInterfaceName(MMDevice device)
    {
        try
        {
            return device.DeviceFriendlyName ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    internal static bool DetectAudioEnhancements(string deviceId, DataFlow flow)
    {
        try
        {
            int splitIdx = deviceId.LastIndexOf("}.{", StringComparison.Ordinal);
            if (splitIdx < 0) return false;

            string guid = deviceId[(splitIdx + 2)..].Trim();
            if (!guid.StartsWith('{') || !guid.EndsWith('}')) return false;

            string flowName = flow == DataFlow.Render ? "Render" : "Capture";
            string subKey = $@"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\{flowName}\{guid}\FxProperties";

            using var key = Registry.LocalMachine.OpenSubKey(subKey, writable: false);
            if (key is null) return false;

            // PKEY_AudioEndpoint_Disable_SysFx: non-zero means enhancements are disabled
            var disableVal = key.GetValue("{1da5d803-d492-4edd-8c23-e0c0ffee7f0e},5");
            if (disableVal is int intVal && intVal != 0)
            {
                return false;
            }

            const string fxPrefix = "{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},";
            int[] fxIndices = [1, 2, 5, 6, 7, 13, 14, 15, 19, 20];
            foreach (int idx in fxIndices)
            {
                var val = key.GetValue($"{fxPrefix}{idx}");
                if (val is string s && !string.IsNullOrWhiteSpace(s))
                {
                    return true;
                }
                if (val is string[] arr && arr.Any(item => !string.IsNullOrWhiteSpace(item)))
                {
                    return true;
                }
            }

            return false;
        }
        catch
        {
            return false;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        lock (_debounceLock)
        {
            _debounceTimer?.Dispose();
            _debounceTimer = null;
        }
        try
        {
            _enumerator.UnregisterEndpointNotificationCallback(_notificationClient);
        }
        catch
        {
            // Ignore shutdown unregistration errors
        }
        _enumerator.Dispose();
    }

    private sealed class DeviceNotificationClient(Action onChanged) : IMMNotificationClient
    {
        public void OnDeviceStateChanged(string deviceId, DeviceState newState) => onChanged();
        public void OnDeviceAdded(string pwstrDeviceId) => onChanged();
        public void OnDeviceRemoved(string deviceId) => onChanged();
        public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId) => onChanged();
        public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }
    }
}
