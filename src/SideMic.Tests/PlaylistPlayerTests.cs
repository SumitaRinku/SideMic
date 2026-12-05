using SideMic.App.Audio;
using SideMic.App.Models;
using Xunit;

namespace SideMic.Tests;

public class PlaylistPlayerTests
{
    /// <summary>Stands in for the engine: each Play creates a voice that tests move forward by hand.</summary>
    private sealed class FakeAudio : IPlaylistAudio
    {
        public readonly List<ActiveVoiceState> Voices = [];
        public readonly List<string> Played = [];
        public readonly HashSet<string> Missing = [];
        public AppSettings Settings { get; set; } = new();
        private int _n;

        public string Play(SoundClip clip)
        {
            if (Missing.Contains(clip.Id)) throw new FileNotFoundException(clip.Id);
            Assert.False(clip.Loop);
            Played.Add(clip.Id);
            var v = new ActiveVoiceState
            {
                VoiceId = $"v{++_n}",
                ClipId = clip.Id,
                Name = clip.Name,
                TrimStartSec = 0,
                TrimEndSec = clip.TrimEndSec,
                PositionSec = 0
            };
            Voices.Add(v);
            return v.VoiceId;
        }

        public void Stop(string voiceId) => Voices.RemoveAll(v => v.VoiceId == voiceId);
        public List<ActiveVoiceState> GetActiveVoices() => [.. Voices];

        public ActiveVoiceState Current => Voices[^1];

        /// <summary>Lets the newest voice play to its end and disappear.</summary>
        public void FinishCurrent() => Voices.Remove(Current);
    }

    private static List<SoundClip> Clips(params string[] ids) =>
        ids.Select(id => new SoundClip { Id = id, Name = id, TrimEndSec = 10, DurationSec = 10, Loop = true }).ToList();

    [Fact]
    public void PlaysInOrder_AndStopsAtTheEndWithoutRepeat()
    {
        var audio = new FakeAudio();
        var player = new PlaylistPlayer(audio);
        player.Start("c", Clips("a", "b", "c"), shuffle: false, repeat: false);

        for (int i = 0; i < 3; i++)
        {
            audio.Current.PositionSec = 9.9;
            player.Tick();
            audio.FinishCurrent();
            player.Tick();
        }

        Assert.Equal(["a", "b", "c"], audio.Played);
        Assert.False(player.IsActive);
    }

    [Fact]
    public void Repeat_WrapsToTheStart()
    {
        var audio = new FakeAudio();
        var player = new PlaylistPlayer(audio);
        player.Start("c", Clips("a", "b"), shuffle: false, repeat: true);

        for (int i = 0; i < 3; i++)
        {
            audio.Current.PositionSec = 9.9;
            player.Tick();
            audio.FinishCurrent();
            player.Tick();
        }

        Assert.Equal(["a", "b", "a", "b"], audio.Played);
        Assert.True(player.IsActive);
    }

    [Fact]
    public void Crossfade_StartsNextBeforeTheEnd()
    {
        var audio = new FakeAudio { Settings = new AppSettings { TransitionMode = TransitionMode.FadeInOut, TransitionDurationSec = 2 } };
        var player = new PlaylistPlayer(audio);
        player.Start("c", Clips("a", "b"), shuffle: false, repeat: false);

        audio.Current.PositionSec = 5;
        player.Tick();
        Assert.Equal(["a"], audio.Played);

        audio.Current.PositionSec = 8.5;
        player.Tick();
        Assert.Equal(["a", "b"], audio.Played);
    }

    [Fact]
    public void SoundStoppedEarly_EndsThePlaylist()
    {
        var audio = new FakeAudio();
        var player = new PlaylistPlayer(audio);
        player.Start("c", Clips("a", "b"), shuffle: false, repeat: true);

        audio.Current.PositionSec = 3;
        player.Tick();
        audio.Voices.Clear(); // e.g. Stop All
        player.Tick();

        Assert.False(player.IsActive);
        Assert.Equal(["a"], audio.Played);
    }

    [Fact]
    public void MissingFile_IsSkipped()
    {
        var audio = new FakeAudio();
        audio.Missing.Add("b");
        var player = new PlaylistPlayer(audio);
        player.Start("c", Clips("a", "b", "c"), shuffle: false, repeat: false);

        player.Next();

        Assert.Equal(["a", "c"], audio.Played);
        Assert.Equal("c", player.GetState().CurrentClipId);
    }

    [Fact]
    public void Shuffle_PlaysEverySoundOncePerPass_StartingWithTheChosenOne()
    {
        var audio = new FakeAudio();
        var player = new PlaylistPlayer(audio, new Random(7));
        player.Start("c", Clips("a", "b", "c", "d", "e"), shuffle: true, repeat: false, startClipId: "d");

        for (int i = 0; i < 4; i++) player.Next();

        Assert.Equal("d", audio.Played[0]);
        Assert.Equal(["a", "b", "c", "d", "e"], audio.Played.Order().ToList());
    }

    [Fact]
    public void Previous_RestartsTheCurrentSoundAfterAFewSeconds()
    {
        var audio = new FakeAudio();
        var player = new PlaylistPlayer(audio);
        player.Start("c", Clips("a", "b"), shuffle: false, repeat: false, startClipId: "b");

        audio.Current.PositionSec = 5;
        player.Previous();
        Assert.Equal(["b", "b"], audio.Played);

        player.Previous();
        Assert.Equal(["b", "b", "a"], audio.Played);
    }
}
