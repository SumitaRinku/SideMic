using System.Text.Json.Serialization;

namespace SideMic.App.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AudioFlow
{
    Render,
    Capture
}

public sealed class AudioDeviceInfo
{
    public string Id { get; set; } = string.Empty;
    public string FriendlyName { get; set; } = string.Empty;
    public string DeviceInterfaceName { get; set; } = string.Empty;
    public AudioFlow DataFlow { get; set; }
    public bool IsDefault { get; set; }
    public bool IsVirtual { get; set; }
    public string VirtualFamily { get; set; } = string.Empty;
    public float VolumeScalar { get; set; } = 1.0f;
    public bool IsMuted { get; set; }
    public int SampleRate { get; set; }
    public int Channels { get; set; }
    public bool HasAudioEnhancements { get; set; }
}

public sealed class VirtualMicPair
{
    public AudioDeviceInfo CaptureDevice { get; set; } = new();
    public AudioDeviceInfo? RenderDevice { get; set; }
    public string Family { get; set; } = string.Empty;
    public bool IsHealthy =>
        RenderDevice is not null &&
        !RenderDevice.IsMuted &&
        RenderDevice.VolumeScalar >= 0.5f &&
        !CaptureDevice.IsMuted &&
        CaptureDevice.VolumeScalar >= 0.5f;

    public bool RenderMuted => RenderDevice?.IsMuted ?? false;
    public bool RenderLowVolume => RenderDevice is not null && RenderDevice.VolumeScalar < 0.5f;
    public bool CaptureMuted => CaptureDevice.IsMuted;
    public bool CaptureLowVolume => CaptureDevice.VolumeScalar < 0.5f;
    public bool HasEnhancementsWarning => (RenderDevice?.HasAudioEnhancements ?? false) || CaptureDevice.HasAudioEnhancements;
}

public sealed class DeviceInventory
{
    public List<AudioDeviceInfo> RenderDevices { get; set; } = [];
    public List<AudioDeviceInfo> CaptureDevices { get; set; } = [];
    public List<VirtualMicPair> VirtualPairs { get; set; } = [];
}
