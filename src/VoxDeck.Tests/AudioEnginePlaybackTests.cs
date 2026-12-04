using VoxDeck.App.Audio;
using VoxDeck.App.Models;
using Xunit;

namespace VoxDeck.Tests;

public class AudioEnginePlaybackTests
{
    private static SoundClip MakeClip(string id, string name) => new()
    {
        Id = id,
        Name = name,
        FilePath = $"{id}.wav",
        TrimStartSec = 0,
        TrimEndSec = 5.0,
        DurationSec = 5.0,
        PlayMode = PlayMode.Overlap
    };

    private static ClipPlaybackVoice MakeSyntheticVoice(SoundClip clip, bool localPreview)
    {
        var samples = new float[AudioClipDecoder.TargetSampleRate * 2 * 5];
        Array.Fill(samples, 0.25f);
        return new ClipPlaybackVoice(clip, samples, default, localPreview);
    }

    private static (AudioEngine Engine, AudioDeviceService Devices, string TempDir) CreateHeadlessEngine()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"VoxDeck_EngTest_{Guid.NewGuid():N}");
        var devices = new AudioDeviceService();
        var decoder = new AudioClipDecoder(tempDir);
        var engine = new AudioEngine(devices, decoder);
        engine.ApplySettings(new AppSettings
        {
            ManualRenderMode = true,
            TargetVirtualRenderId = "__nonexistent_test_device__",
            MicPassthroughEnabled = false,
            MonitorEnabled = false,
            TransitionMode = TransitionMode.FadeInOut,
            TransitionDurationSec = 1.5
        });
        return (engine, devices, tempDir);
    }

    [Fact]
    public async Task ConcurrentPlayClip_WhenSupersededDuringDecode_DiscardsOlderVoice()
    {
        var (engine, devices, tempDir) = CreateHeadlessEngine();
        try
        {
            var aStarted = new ManualResetEventSlim(false);
            var releaseA = new ManualResetEventSlim(false);

            engine.VoiceFactory = (clip, localPreview) =>
            {
                if (clip.Id == "a")
                {
                    aStarted.Set();
                    releaseA.Wait(TimeSpan.FromSeconds(5));
                }
                return MakeSyntheticVoice(clip, localPreview);
            };

            var taskA = Task.Run(() => engine.PlayClip(MakeClip("a", "Clip A")));
            Assert.True(aStarted.Wait(TimeSpan.FromSeconds(5)));

            var voiceB = engine.PlayClip(MakeClip("b", "Clip B"));
            Assert.False(string.IsNullOrEmpty(voiceB));

            releaseA.Set();
            var voiceA = await taskA;

            Assert.Equal(string.Empty, voiceA);
            var active = engine.GetActiveVoices();
            Assert.Single(active);
            Assert.Equal("b", active[0].ClipId);
            Assert.False(active[0].IsFadingOut);
        }
        finally
        {
            engine.Dispose();
            devices.Dispose();
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public async Task StopAll_CancelsInFlightDecodeAndClearsPausedVoices()
    {
        var (engine, devices, tempDir) = CreateHeadlessEngine();
        try
        {
            var bStarted = new ManualResetEventSlim(false);
            var releaseB = new ManualResetEventSlim(false);

            engine.VoiceFactory = (clip, localPreview) =>
            {
                if (clip.Id == "b")
                {
                    bStarted.Set();
                    releaseB.Wait(TimeSpan.FromSeconds(5));
                }
                return MakeSyntheticVoice(clip, localPreview);
            };

            var voiceA = engine.PlayClip(MakeClip("a", "Clip A"));
            engine.TogglePause(voiceA);
            Assert.Single(engine.GetActiveVoices());
            Assert.True(engine.GetActiveVoices()[0].IsPaused);

            var taskB = Task.Run(() => engine.PlayClip(MakeClip("b", "Clip B")));
            Assert.True(bStarted.Wait(TimeSpan.FromSeconds(5)));

            engine.StopAll();
            releaseB.Set();

            var voiceB = await taskB;
            Assert.Equal(string.Empty, voiceB);
            Assert.Empty(engine.GetActiveVoices());
        }
        finally
        {
            engine.Dispose();
            devices.Dispose();
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void NoTransition_SpeechNeitherFadesInNorCutsOtherSounds()
    {
        var (engine, devices, tempDir) = CreateHeadlessEngine(); // fade in + out, 1.5 s
        try
        {
            ClipPlaybackVoice? speech = null;
            engine.VoiceFactory = (clip, preview) =>
            {
                var v = MakeSyntheticVoice(clip, preview);
                if (clip.Id == "tts-1") speech = v;
                return v;
            };

            engine.PlayClip(MakeClip("music", "Music"));
            engine.PlayClip(MakeClip("tts-1", "Speech"), noTransition: true);

            var active = engine.GetActiveVoices();
            Assert.Equal(2, active.Count);
            Assert.All(active, v => Assert.False(v.IsFadingOut));

            // The speech starts at full level instead of ramping up over 1.5 s.
            Assert.NotNull(speech);
            var buffer = new float[2 * 480];
            speech.Read(buffer, 0, buffer.Length);
            Assert.True(buffer[^1] > 0.2f, $"last sample {buffer[^1]}");
        }
        finally
        {
            engine.Dispose();
            devices.Dispose();
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void RapidTripleCrossfade_LeavesOnlyNewestNonFading()
    {
        var (engine, devices, tempDir) = CreateHeadlessEngine();
        try
        {
            engine.VoiceFactory = MakeSyntheticVoice;

            engine.PlayClip(MakeClip("a", "Clip A"));
            engine.PlayClip(MakeClip("b", "Clip B"));
            engine.PlayClip(MakeClip("c", "Clip C"));

            var active = engine.GetActiveVoices();
            Assert.Equal(3, active.Count);
            Assert.True(active.First(v => v.ClipId == "a").IsFadingOut);
            Assert.True(active.First(v => v.ClipId == "b").IsFadingOut);
            Assert.False(active.First(v => v.ClipId == "c").IsFadingOut);
        }
        finally
        {
            engine.Dispose();
            devices.Dispose();
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
        }
    }
}
