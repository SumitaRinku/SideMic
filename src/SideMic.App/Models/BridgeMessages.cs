using System.Text.Json;

namespace SideMic.App.Models;

public sealed class RpcRequest
{
    public string Id { get; set; } = string.Empty;
    public string Method { get; set; } = string.Empty;
    public JsonElement? Params { get; set; }
}

public sealed class RpcResponse
{
    public string Id { get; set; } = string.Empty;
    public bool Ok { get; set; }
    public object? Result { get; set; }
    public string? Error { get; set; }
    /// <summary>Phone remote only: why a device may not control (pending, blocked, paused, unknown).</summary>
    public string? Code { get; set; }
}

public sealed class BridgeEvent
{
    public string Event { get; set; } = string.Empty;
    public object? Payload { get; set; }
}

public sealed class ActiveVoiceState
{
    public string VoiceId { get; set; } = string.Empty;
    public string ClipId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Color { get; set; } = "#8E9AAF";
    public double PositionSec { get; set; }
    public double TrimStartSec { get; set; }
    public double TrimEndSec { get; set; }
    public double DurationSec { get; set; }
    public bool IsPaused { get; set; }
    public bool IsLooping { get; set; }
    public bool IsLocalPreviewOnly { get; set; }
    public bool IsFadingOut { get; set; }
}

public sealed class MeterSnapshot
{
    public float SoundboardPeak { get; set; }
    public float SoundboardRms { get; set; }
    public float MicPeak { get; set; }
    public float MicRms { get; set; }
    public float VirtualOutPeak { get; set; }
    public float VirtualOutRms { get; set; }
    public float MonitorPeak { get; set; }
    public float MonitorRms { get; set; }
    public float BrowserPeak { get; set; }
    public float BrowserRms { get; set; }
    public float AppAudioPeak { get; set; }
    public float AppAudioRms { get; set; }
    public bool MicGateOpen { get; set; }
    public bool DuckingActive { get; set; }
}

public sealed class BrowserState
{
    public bool IsOpen { get; set; }
    public bool IsCapturing { get; set; }
    public bool CaptureSupported { get; set; } = true;
    public string CurrentUrl { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? CaptureError { get; set; }
    public bool CanGoBack { get; set; }
    public bool CanGoForward { get; set; }
    public bool IsLoading { get; set; }
    public bool IsMuted { get; set; }
    public bool IsFullscreen { get; set; }
}

/// <summary>The box (CSS pixels, relative to the app page) the page reserves for the embedded browser.</summary>
public sealed class BrowserViewport
{
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public bool Visible { get; set; }
}

/// <summary>A program whose sound can be sent to the virtual mic.</summary>
public sealed class AppAudioProgram
{
    public string Exe { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    /// <summary>PNG data URL.</summary>
    public string? Icon { get; set; }
    public bool Running { get; set; }
    /// <summary>Making sound right now.</summary>
    public bool Playing { get; set; }
    public bool Capturing { get; set; }
}

public sealed class DriverInstallProgress
{
    public string Stage { get; set; } = string.Empty;
    public int Percent { get; set; }
    public string Message { get; set; } = string.Empty;
    public bool Completed { get; set; }
    public bool Success { get; set; }
    public bool DefaultPlaybackHijacked { get; set; }
}

public sealed class FfmpegInstallProgress
{
    public string Stage { get; set; } = string.Empty;
    public int Percent { get; set; }
    public long ReceivedBytes { get; set; }
    public long TotalBytes { get; set; }
    public string Message { get; set; } = string.Empty;
    public bool Completed { get; set; }
    public bool Success { get; set; }
    public bool Available { get; set; }
}

public sealed class LoopbackTestResult
{
    public bool Passed { get; set; }
    public float PeakDb { get; set; }
    public float RmsDb { get; set; }
    public string Message { get; set; } = string.Empty;
}

public sealed class LibraryData
{
    public List<Category> Categories { get; set; } = [];
    public List<SoundClip> Clips { get; set; } = [];

    /// <summary>
    /// The folder this library was last saved in. Clip paths are absolute, so when the folder turns up somewhere
    /// else (moved by hand, synced to another PC, a new drive letter) paths under the old root are rebased on load.
    /// </summary>
    public string? LibraryRoot { get; set; }
}

/// <summary>What the settings page shows about the audio library and its files.</summary>
public sealed class LibraryInfo
{
    public string Directory { get; set; } = string.Empty;
    public string DefaultDirectory { get; set; } = string.Empty;
    public bool IsDefault { get; set; }
    /// <summary>Set when the chosen library folder could not be reached and the default one is in use instead.</summary>
    public string? LocationError { get; set; }
    public int ClipCount { get; set; }
    /// <summary>Sounds whose audio file no longer exists.</summary>
    public int MissingCount { get; set; }
    public List<string> MissingClipIds { get; set; } = [];
    /// <summary>Sounds that play a file outside the library folder (imported without copying).</summary>
    public int ExternalCount { get; set; }
    /// <summary>Total size of the audio files kept inside the library folder.</summary>
    public long LibraryBytes { get; set; }
    /// <summary>Files in the library folder that no sound uses any more.</summary>
    public int UnusedCount { get; set; }
    public long UnusedBytes { get; set; }
}

public sealed class AudioEngineStatus
{
    public bool VirtualOutActive { get; set; }
    public string? VirtualOutError { get; set; }
    public bool MonitorActive { get; set; }
    public string? MonitorError { get; set; }
    public bool MicActive { get; set; }
    public string? MicError { get; set; }
    public bool AppAudioActive { get; set; }
    public string? AppAudioError { get; set; }
}

public sealed class InitialAppState
{
    public AppSettings Settings { get; set; } = new();
    public List<Category> Categories { get; set; } = [];
    public List<SoundClip> Clips { get; set; } = [];
    public DeviceInventory Devices { get; set; } = new();
    public AudioEngineStatus AudioStatus { get; set; } = new();
    public List<ActiveVoiceState> ActiveVoices { get; set; } = [];
    public bool FfmpegAvailable { get; set; }
    public string DataDirectory { get; set; } = string.Empty;
    public string LibraryDirectory { get; set; } = string.Empty;
    /// <summary>The chosen library folder, when it could not be reached at startup.</summary>
    public string? LibraryLocationError { get; set; }
    /// <summary>Sounds whose audio file is gone, counted at startup.</summary>
    public int MissingClipCount { get; set; }
    public List<string> MissingClipIds { get; set; } = [];
    public string AppVersion { get; set; } = "1.0.0";
    public bool IsElevated { get; set; }
    public BrowserState Browser { get; set; } = new();
    public SideMic.App.SystemIntegration.UpdateState Update { get; set; } = new();
    public SideMic.App.Audio.PlaylistState Playlist { get; set; } = new();
    public RemoteInfo Remote { get; set; } = new();
}

public sealed class RemoteInfo
{
    public bool Enabled { get; set; }
    public bool Running { get; set; }
    public int Port { get; set; }
    /// <summary>Full addresses including the secret, one per local network interface.</summary>
    public List<string> Urls { get; set; } = [];
    public string? Error { get; set; }
}
