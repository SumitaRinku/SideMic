using System.Text.Json;

namespace VoxDeck.App.Models;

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
    public string Color { get; set; } = "#F97316";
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
    public bool MicGateOpen { get; set; }
    public bool DuckingActive { get; set; }
}

public sealed class DriverInstallProgress
{
    public string Stage { get; set; } = string.Empty;
    public int Percent { get; set; }
    public string Message { get; set; } = string.Empty;
    public bool Completed { get; set; }
    public bool Success { get; set; }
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
}

public sealed class InitialAppState
{
    public AppSettings Settings { get; set; } = new();
    public List<Category> Categories { get; set; } = [];
    public List<SoundClip> Clips { get; set; } = [];
    public DeviceInventory Devices { get; set; } = new();
    public List<ActiveVoiceState> ActiveVoices { get; set; } = [];
    public bool FfmpegAvailable { get; set; }
    public string DataDirectory { get; set; } = string.Empty;
    public string AppVersion { get; set; } = "1.0.0";
}
