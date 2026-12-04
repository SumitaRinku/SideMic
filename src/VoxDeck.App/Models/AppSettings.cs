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

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MusicProcessingPreset
{
    Off,
    VoiceChat,
    Warm,
    Clarity,
    Custom
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CloseBehavior
{
    Ask,
    MinimizeToTray,
    Exit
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
    /// <summary>
    /// When on, the monitor hears sounds after the send fader and ducking, i.e. at the level the virtual mic
    /// actually sends, so you can judge loudness by ear; the monitor's own volume is then not applied.
    /// When off it hears them before the fader, scaled by <see cref="MonitorVolume"/>.
    /// </summary>
    public bool MonitorFollowsSendVolume { get; set; } = false;

    public bool DuckingEnabled { get; set; } = false;
    public float DuckingAmountDb { get; set; } = -12f;

    public float NormalizeTargetDb { get; set; } = -14f;
    public bool AutoNormalizeOnImport { get; set; } = false;

    public MusicProcessingPreset MusicPreset { get; set; } = MusicProcessingPreset.Off;
    public float MusicHighPassHz { get; set; } = 80f;
    public bool MusicHighCutEnabled { get; set; } = true;
    public float MusicBassDb { get; set; } = -1.5f;
    public float MusicMidDb { get; set; } = 1.0f;
    public float MusicTrebleDb { get; set; } = -1.0f;
    public bool MusicCompressorEnabled { get; set; } = true;
    public float MusicCompressorStrength { get; set; } = 0.45f;
    public bool MusicLimiterEnabled { get; set; } = true;
    public float MusicLimiterCeilingDb { get; set; } = -1.5f;

    public string StopAllHotkey { get; set; } = "Ctrl+Shift+S";
    public string ToggleMicMuteHotkey { get; set; } = string.Empty;
    public string ToggleSoundboardMuteHotkey { get; set; } = string.Empty;

    /// <summary>Hotkeys that step through categories ("pages"), like flipping pages of a key layout.</summary>
    public string NextCategoryHotkey { get; set; } = string.Empty;
    public string PreviousCategoryHotkey { get; set; } = string.Empty;
    /// <summary>
    /// When on, a sound hotkey fires the sounds of the current category first, so the same keys can mean
    /// different sounds on different pages. Keys not used on the current page still work everywhere.
    /// </summary>
    public bool ScopeHotkeysToCategory { get; set; } = false;
    /// <summary>The current page. Changed only by the native side (hotkeys, phone remote, UI selection).</summary>
    public string HotkeyCategoryId { get; set; } = "default";

    public bool PlaylistShuffle { get; set; } = false;
    public bool PlaylistRepeat { get; set; } = true;

    /// <summary>Phone remote: a small web page served on the local network.</summary>
    public bool RemoteEnabled { get; set; } = false;
    public int RemotePort { get; set; } = 8790;
    /// <summary>Secret in the remote's address; anyone without it gets nothing.</summary>
    public string RemoteToken { get; set; } = string.Empty;

    public string Theme { get; set; } = "dark";
    public string Language { get; set; } = "zh-CN";
    public bool MinimizeToTray { get; set; } = true;
    public CloseBehavior CloseBehavior { get; set; } = CloseBehavior.Ask;
    public bool ShowPadWaveforms { get; set; } = true;
    public bool LaunchOnStartup { get; set; } = false;
    public bool CopyFilesToLibrary { get; set; } = false;
    public string ViewMode { get; set; } = "grid";
    public bool OnboardingCompleted { get; set; } = false;
    public TransitionMode TransitionMode { get; set; } = TransitionMode.None;
    public double TransitionDurationSec { get; set; } = 1.2;

    public bool BrowserMixEnabled { get; set; } = true;
    public float BrowserVolume { get; set; } = 0.85f;
    public string BrowserLastUrl { get; set; } = "https://www.bilibili.com";

    /// <summary>Shallow copy; every member is a value type or string, so this is a full independent copy.</summary>
    public AppSettings Clone() => (AppSettings)MemberwiseClone();
}
