using VoxDeck.App.Models;

namespace VoxDeck.App.Audio;

/// <summary>What the playlist needs from the audio engine; an interface so tests can drive it.</summary>
public interface IPlaylistAudio
{
    /// <summary>Starts a sound and returns its voice id (empty if it was superseded).</summary>
    string Play(SoundClip clip);
    void Stop(string voiceId);
    List<ActiveVoiceState> GetActiveVoices();
    AppSettings Settings { get; }
}

public sealed class PlaylistState
{
    public bool Active { get; set; }
    public string? CategoryId { get; set; }
    public bool Shuffle { get; set; }
    public bool Repeat { get; set; }
    public int Index { get; set; }
    public int Count { get; set; }
    public string? CurrentClipId { get; set; }
    public string? CurrentName { get; set; }
    public string? NextName { get; set; }
}

/// <summary>
/// Plays the sounds of one category back to back, in order or shuffled, optionally repeating the list.
/// Polled by <see cref="Tick"/> rather than driven by engine events, so it keeps going while the window
/// is hidden. With a fade-out transition the next sound starts early, so tracks crossfade.
/// </summary>
public sealed class PlaylistPlayer
{
    /// <summary>A sound that vanishes with more than this left was stopped by the user, not finished.</summary>
    private const double StoppedEarlyThresholdSec = 1.0;

    private readonly IPlaylistAudio _audio;
    private readonly Random _random;
    private readonly object _sync = new();

    private List<SoundClip> _queue = [];
    private string? _categoryId;
    private bool _shuffle;
    private bool _repeat;
    private int _index;
    private bool _active;
    private string _voiceId = string.Empty;
    private double _lastSeenRemainingSec = double.MaxValue;

    public event Action<PlaylistState>? StateChanged;

    public PlaylistPlayer(IPlaylistAudio audio, Random? random = null)
    {
        _audio = audio;
        _random = random ?? Random.Shared;
    }

    public bool IsActive
    {
        get { lock (_sync) return _active; }
    }

    public string CurrentVoiceId
    {
        get { lock (_sync) return _voiceId; }
    }

    /// <summary>Starts playing <paramref name="clips"/> (already in display order) from <paramref name="startClipId"/> or the top.</summary>
    public void Start(string? categoryId, IReadOnlyList<SoundClip> clips, bool shuffle, bool repeat, string? startClipId = null)
    {
        PlaylistState state;
        lock (_sync)
        {
            StopVoiceLocked();
            _categoryId = categoryId;
            _shuffle = shuffle;
            _repeat = repeat;
            _queue = clips.Select(c => c.Clone()).ToList();
            _originalOrder.Clear();
            for (int i = 0; i < _queue.Count; i++) _originalOrder[_queue[i].Id] = i;
            if (_shuffle) ShuffleLocked(startClipId);

            _index = startClipId is null ? 0 : Math.Max(0, _queue.FindIndex(c => c.Id == startClipId));
            _active = _queue.Count > 0;
            if (_active) PlayCurrentLocked();
            state = SnapshotLocked();
        }
        StateChanged?.Invoke(state);
    }

    public void Next() => Advance(+1, userInitiated: true);

    /// <summary>Back to the previous sound, or to the start of this one once it has played for a few seconds.</summary>
    public void Previous()
    {
        PlaylistState state;
        lock (_sync)
        {
            if (!_active) return;
            var voice = FindVoiceLocked();
            bool restartCurrent = voice is not null && voice.PositionSec - voice.TrimStartSec > 3.0;
            if (!restartCurrent)
            {
                _index = _index > 0 ? _index - 1 : (_repeat ? _queue.Count - 1 : 0);
            }
            StopVoiceLocked();
            PlayCurrentLocked();
            state = SnapshotLocked();
        }
        StateChanged?.Invoke(state);
    }

    /// <summary>Ends the playlist. With <paramref name="stopAudio"/> the current sound stops too; otherwise it plays out.</summary>
    public void Stop(bool stopAudio = true)
    {
        PlaylistState state;
        lock (_sync)
        {
            if (!_active) return;
            if (stopAudio) StopVoiceLocked();
            _active = false;
            _voiceId = string.Empty;
            state = SnapshotLocked();
        }
        StateChanged?.Invoke(state);
    }

    public void SetOptions(bool shuffle, bool repeat)
    {
        PlaylistState state;
        lock (_sync)
        {
            if (shuffle != _shuffle && _queue.Count > 0)
            {
                // Keep the current sound where it is in the new order so nothing restarts.
                var current = _index < _queue.Count ? _queue[_index] : null;
                if (shuffle)
                {
                    ShuffleLocked(current?.Id);
                    _index = 0;
                }
                else
                {
                    _queue = _queue.OrderBy(c => _originalOrder.GetValueOrDefault(c.Id, int.MaxValue)).ToList();
                    _index = current is null ? 0 : Math.Max(0, _queue.FindIndex(c => c.Id == current.Id));
                }
            }
            _shuffle = shuffle;
            _repeat = repeat;
            state = SnapshotLocked();
        }
        StateChanged?.Invoke(state);
    }

    public PlaylistState GetState()
    {
        lock (_sync) return SnapshotLocked();
    }

    /// <summary>Call a few times a second: moves on when the current sound ends (or nears its end, when crossfading).</summary>
    public void Tick()
    {
        bool advance;
        bool stoppedByUser = false;
        lock (_sync)
        {
            if (!_active) return;
            var voice = FindVoiceLocked();
            if (voice is null)
            {
                // Gone. If plenty was left, something else stopped it (Stop All, the stop button,
                // or another sound that replaces everything playing).
                stoppedByUser = _lastSeenRemainingSec > StoppedEarlyThresholdSec;
                advance = !stoppedByUser;
            }
            else
            {
                double remaining = RemainingSec(voice);
                _lastSeenRemainingSec = remaining;
                var s = _audio.Settings;
                bool crossfade = s.TransitionMode is TransitionMode.FadeOut or TransitionMode.FadeInOut;
                double fadeSec = Math.Clamp(s.TransitionDurationSec, 0.2, 5.0);
                // Starting the next sound fades this one out, so start it a fade-length before the end.
                advance = crossfade && !voice.IsPaused && remaining <= fadeSec;
            }
        }

        if (stoppedByUser) Stop(stopAudio: false);
        else if (advance) Advance(+1, userInitiated: false);
    }

    private readonly Dictionary<string, int> _originalOrder = [];

    private void Advance(int step, bool userInitiated)
    {
        PlaylistState state;
        lock (_sync)
        {
            if (!_active) return;
            int next = _index + step;
            if (next >= _queue.Count)
            {
                if (!_repeat)
                {
                    // End of the list: a skip stops now, a natural end lets the last sound finish.
                    if (userInitiated) StopVoiceLocked();
                    _active = false;
                    _voiceId = string.Empty;
                    next = -1;
                }
                else
                {
                    if (_shuffle) ShuffleLocked(avoidFirstId: _queue[_index].Id);
                    next = 0;
                }
            }
            if (next >= 0)
            {
                _index = next;
                if (userInitiated) StopVoiceLocked();
                PlayCurrentLocked();
            }
            state = SnapshotLocked();
        }
        StateChanged?.Invoke(state);
    }

    private void PlayCurrentLocked()
    {
        // Skip over sounds that fail to start (file moved or deleted), but give up after one full pass.
        for (int attempts = 0; attempts < _queue.Count; attempts++)
        {
            var clip = _queue[_index].Clone();
            // Inside a playlist every sound plays once and lets the next one in.
            clip.Loop = false;
            clip.PlayMode = PlayMode.Overlap;
            try
            {
                _voiceId = _audio.Play(clip);
                _lastSeenRemainingSec = double.MaxValue;
                if (!string.IsNullOrEmpty(_voiceId)) return;
            }
            catch
            {
                // Missing or undecodable file: try the next one.
            }
            _index = (_index + 1) % _queue.Count;
        }
        _active = false;
        _voiceId = string.Empty;
    }

    private void StopVoiceLocked()
    {
        if (!string.IsNullOrEmpty(_voiceId)) _audio.Stop(_voiceId);
    }

    private ActiveVoiceState? FindVoiceLocked() =>
        string.IsNullOrEmpty(_voiceId) ? null : _audio.GetActiveVoices().FirstOrDefault(v => v.VoiceId == _voiceId);

    private double RemainingSec(ActiveVoiceState voice)
    {
        double speed = _index < _queue.Count ? Math.Max(0.1, _queue[_index].Speed) : 1.0;
        return Math.Max(0, voice.TrimEndSec - voice.PositionSec) / speed;
    }

    private void ShuffleLocked(string? firstId = null, string? avoidFirstId = null)
    {
        for (int i = _queue.Count - 1; i > 0; i--)
        {
            int j = _random.Next(i + 1);
            (_queue[i], _queue[j]) = (_queue[j], _queue[i]);
        }
        if (firstId is not null)
        {
            int at = _queue.FindIndex(c => c.Id == firstId);
            if (at > 0) (_queue[0], _queue[at]) = (_queue[at], _queue[0]);
        }
        // Don't play the same sound twice in a row across a reshuffle.
        if (avoidFirstId is not null && _queue.Count > 1 && _queue[0].Id == avoidFirstId)
        {
            (_queue[0], _queue[^1]) = (_queue[^1], _queue[0]);
        }
    }

    private PlaylistState SnapshotLocked()
    {
        var current = _active && _index < _queue.Count ? _queue[_index] : null;
        SoundClip? next = null;
        if (_active && _queue.Count > 1)
        {
            int n = _index + 1;
            if (n < _queue.Count) next = _queue[n];
            else if (_repeat && !_shuffle) next = _queue[0];
        }
        return new PlaylistState
        {
            Active = _active,
            CategoryId = _categoryId,
            Shuffle = _shuffle,
            Repeat = _repeat,
            Index = _index,
            Count = _queue.Count,
            CurrentClipId = current?.Id,
            CurrentName = current?.Name,
            NextName = next?.Name
        };
    }
}
