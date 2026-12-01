using System.Text.Json.Serialization;

namespace VoxDeck.App.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TransitionMode
{
    None,
    FadeIn,
    FadeOut,
    FadeInOut
}

public sealed class AppSettings
{
    public string? TargetVirtualMicId { get; set; }
    public string? TargetVirtualRenderId { get; set; }
    public bool ManualRenderMode { get; set; } = false;

    public string? PhysicalMicId { get; set; }
    public bool MicPassthroughEnabled { get; set; } = true;
    public float MicGainDb { get; set; } = 0f;
    public bool MicMuted { get; set; } = false;

    public bool NoiseGateEnabled { get; set; } = true;
    public float NoiseGateThresholdDb { get; set; } = -45f;

    public float VirtualOutputVolume { get; set; } = 1.0f;
    public bool SoundboardMuted { get; set; } = false;

    public string? MonitorDeviceId { get; set; }
    public bool MonitorEnabled { get; set; } = true;
    public float MonitorVolume { get; set; } = 0.85f;

    public bool DuckingEnabled { get; set; } = false;
    public float DuckingAmountDb { get; set; } = -12f;

    public float NormalizeTargetDb { get; set; } = -14f;

    public string StopAllHotkey { get; set; } = "Ctrl+Shift+S";
    public string ToggleMicMuteHotkey { get; set; } = string.Empty;
    public string ToggleSoundboardMuteHotkey { get; set; } = string.Empty;

    public string Theme { get; set; } = "dark";
    public string Language { get; set; } = "zh-CN";
    public bool MinimizeToTray { get; set; } = true;
    public bool LaunchOnStartup { get; set; } = false;
    public bool CopyFilesToLibrary { get; set; } = false;
    public string ViewMode { get; set; } = "grid";
    public bool OnboardingCompleted { get; set; } = false;
    public TransitionMode TransitionMode { get; set; } = TransitionMode.None;
    public double TransitionDurationSec { get; set; } = 1.2;
}
