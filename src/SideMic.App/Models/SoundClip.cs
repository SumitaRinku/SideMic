using System.Text.Json.Serialization;

namespace SideMic.App.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PlayMode
{
    Overlap,
    Restart,
    Exclusive,
    Hold
}

public sealed class SoundClip
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string FilePath { get; set; } = string.Empty;
    public string CategoryId { get; set; } = "default";
    /// <summary>The sound's own color, or empty to show its category's color (see <see cref="ClipColors"/>).</summary>
    public string Color { get; set; } = string.Empty;
    public string Icon { get; set; } = "volume-2";
    public float GainDb { get; set; } = 0f;
    public double TrimStartSec { get; set; } = 0;
    public double TrimEndSec { get; set; } = 0;
    public double FadeInSec { get; set; } = 0;
    public double FadeOutSec { get; set; } = 0;
    public double Speed { get; set; } = 1.0;
    public double PitchSemitones { get; set; } = 0;
    public PlayMode PlayMode { get; set; } = PlayMode.Overlap;
    public bool Loop { get; set; } = false;
    public string Hotkey { get; set; } = string.Empty;
    public bool Favorite { get; set; } = false;
    public double DurationSec { get; set; } = 0;
    public float PeakDb { get; set; } = -120f;
    public float RmsDb { get; set; } = -120f;
    public float[] WaveformPeaks { get; set; } = Array.Empty<float>();
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public int PlayCount { get; set; } = 0;
    public int SortOrder { get; set; } = 0;

    public SoundClip Clone() => new()
    {
        Id = Id,
        Name = Name,
        FilePath = FilePath,
        CategoryId = CategoryId,
        Color = Color,
        Icon = Icon,
        GainDb = GainDb,
        TrimStartSec = TrimStartSec,
        TrimEndSec = TrimEndSec,
        FadeInSec = FadeInSec,
        FadeOutSec = FadeOutSec,
        Speed = Speed,
        PitchSemitones = PitchSemitones,
        PlayMode = PlayMode,
        Loop = Loop,
        Hotkey = Hotkey,
        Favorite = Favorite,
        DurationSec = DurationSec,
        PeakDb = PeakDb,
        RmsDb = RmsDb,
        WaveformPeaks = (float[])WaveformPeaks.Clone(),
        CreatedAtUtc = CreatedAtUtc,
        PlayCount = PlayCount,
        SortOrder = SortOrder
    };
}
