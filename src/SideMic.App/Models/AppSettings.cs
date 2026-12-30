using System.Text.Json.Serialization;

namespace SideMic.App.Models;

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

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MicInputMode
{
    Open,
    PushToTalk
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AppAudioMode
{
    /// <summary>Only the programs in <see cref="AppSettings.AppAudioApps"/>.</summary>
    Apps,
    /// <summary>Everything the PC plays except SideMic itself.</summary>
    System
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
    public MicInputMode MicInputMode { get; set; } = MicInputMode.Open;
    public string MicPushToTalkHotkey { get; set; } = string.Empty;
    public int MicPushToTalkReleaseMs { get; set; } = 200;
    public bool MicPushToTalkCueEnabled { get; set; } = true;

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

    /// <summary>
    /// Plays the microphone, as it is sent (after gain, gate, mute and push-to-talk), in the monitor so you can hear
    /// yourself. Off by default: on speakers it feeds back.
    /// </summary>
    public bool MicMonitorEnabled { get; set; } = false;

    public bool DuckingEnabled { get; set; } = false;
    public float DuckingAmountDb { get; set; } = -12f;
    public float DuckingThresholdDb { get; set; } = -38f;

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
    public string PlayRandomHotkey { get; set; } = string.Empty;
    public bool RandomizeSharedHotkeys { get; set; } = true;
    public bool HotkeyOverlayEnabled { get; set; } = true;
    public bool HotkeyCueEnabled { get; set; } = true;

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
    /// <summary>Phones that asked to control SideMic and were allowed or blocked. Replaced as a whole.</summary>
    public RemoteDevice[] RemoteDevices { get; set; } = [];
    /// <summary>Turn new phones away without asking (the ones already allowed still work).</summary>
    public bool RemoteBlockNewDevices { get; set; } = false;

    /// <summary>SAPI token id of the chosen voice; empty picks a Chinese voice if there is one.</summary>
    public string TtsVoiceId { get; set; } = string.Empty;
    public int TtsRate { get; set; } = 0;     // -10..10
    public int TtsPitch { get; set; } = 0;    // -10..10
    public int TtsVolume { get; set; } = 100; // 0..100
    /// <summary>Brings the window up with the text box focused, from inside a game.</summary>
    public string TtsHotkey { get; set; } = string.Empty;
    public bool TtsBarOpen { get; set; } = false;
    /// <summary>Newest first. An array, not a list: settings are copied shallowly and replaced, never edited.</summary>
    public string[] TtsRecent { get; set; } = [];
    /// <summary>Saved voice + speed + pitch + volume combinations. Replaced as a whole, like TtsRecent.</summary>
    public TtsRole[] TtsRoles { get; set; } = [];
    /// <summary>The role last applied; cleared on the page when the voice settings are changed by hand.</summary>
    public string TtsActiveRoleId { get; set; } = string.Empty;
    /// <summary>Minutes a neural voice model stays in memory after its last line.</summary>
    public int TtsNeuralKeepAliveMin { get; set; } = 5;
    /// <summary>Where the user's GPT-SoVITS API (api_v2.py) listens.</summary>
    public string TtsGsvUrl { get; set; } = "http://127.0.0.1:9880";
    /// <summary>The GPT-SoVITS folder SideMic may start the API from; empty to only connect.</summary>
    public string TtsGsvFolder { get; set; } = string.Empty;
    /// <summary>Optional mirror/proxy prefix for built-in neural voice downloads.</summary>
    public string TtsDownloadMirror { get; set; } = string.Empty;

    public string Theme { get; set; } = "dark";
    public string Language { get; set; } = "zh-CN";
    /// <summary>Text size relative to normal (1). The page applies it to text only; the layout keeps its size.</summary>
    public double TextScale { get; set; } = 1.0;

    public const double MinTextScale = 0.85;
    public const double MaxTextScale = 1.3;

    public static double ClampTextScale(double scale) =>
        double.IsFinite(scale) && scale > 0 ? Math.Clamp(Math.Round(scale, 2), MinTextScale, MaxTextScale) : 1.0;
    public bool MinimizeToTray { get; set; } = true;
    public CloseBehavior CloseBehavior { get; set; } = CloseBehavior.Ask;
    public bool ShowPadWaveforms { get; set; } = true;
    public bool LaunchOnStartup { get; set; } = false;
    // New installs keep their own copy, so sounds survive the originals being moved or deleted.
    public bool CopyFilesToLibrary { get; set; } = true;
    public string ViewMode { get; set; } = "grid";
    public string PadDensity { get; set; } = "comfortable";

    public static string NormalizePadDensity(string? density) =>
        density is "compact" or "comfortable" or "spacious" ? density : "comfortable";
    public bool OnboardingCompleted { get; set; } = false;
    public TransitionMode TransitionMode { get; set; } = TransitionMode.None;
    public double TransitionDurationSec { get; set; } = 1.2;

    public bool BrowserMixEnabled { get; set; } = true;
    public float BrowserVolume { get; set; } = 0.85f;
    public string BrowserLastUrl { get; set; } = "https://www.bilibili.com";

    /// <summary>Sends sound from other programs to the virtual mic.</summary>
    public bool AppAudioEnabled { get; set; } = false;
    public AppAudioMode AppAudioMode { get; set; } = AppAudioMode.Apps;
    /// <summary>Exe names such as "chrome.exe". Replaced as a whole.</summary>
    public string[] AppAudioApps { get; set; } = [];
    public float AppAudioVolume { get; set; } = 0.85f;

    public static string[] NormalizeAppAudioApps(string[]? apps) =>
        [.. (apps ?? []).Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => a.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Take(32)];

    /// <summary>Shallow copy; every member is a value type or string, so this is a full independent copy.</summary>
    public AppSettings Clone() => (AppSettings)MemberwiseClone();
}

public sealed class RemoteDevice
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool Blocked { get; set; }
    public DateTime AddedUtc { get; set; }
    public DateTime? LastSeenUtc { get; set; }
    public string LastIp { get; set; } = string.Empty;
}

public sealed class TtsRole
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string VoiceId { get; set; } = string.Empty;
    public int Rate { get; set; }
    public int Pitch { get; set; }
    public int Volume { get; set; } = 100;
}
