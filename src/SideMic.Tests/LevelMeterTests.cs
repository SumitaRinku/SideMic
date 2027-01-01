using SideMic.App.Audio;
using SideMic.App.Models;
using Xunit;

namespace SideMic.Tests;

public class LevelMeterTests
{
    [Fact]
    public void Take_KeepsAShortPeakFollowedBySilence()
    {
        var meter = new LevelMeter();
        meter.Add([0f, -0.8f]);
        for (int i = 0; i < 20; i++) meter.Add(new float[960]);

        Assert.Equal(0.8f, meter.Take().Peak);
    }

    [Fact]
    public void Take_StartsOver_SoAStoppedBusReadsSilent()
    {
        var meter = new LevelMeter();
        meter.Add([0.5f, 0.5f]);
        meter.Take();

        Assert.Equal((0f, 0f), meter.Take());
    }

    [Fact]
    public void Take_AveragesRmsOverAllBuffers()
    {
        var meter = new LevelMeter();
        meter.Add([1f, 1f]);
        meter.Add([0f, 0f, 0f, 0f, 0f, 0f]);

        Assert.Equal(0.5f, meter.Take().Rms, 4);
    }

    [Fact]
    [Trait("Category", "AudioHardware")]
    public async Task Engine_ReportsShortHit_ThenDropsToZeroWhenTheBusStops()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"SideMic_MeterTest_{Guid.NewGuid():N}");
        using var devices = new AudioDeviceService();
        using var engine = new AudioEngine(devices, new AudioClipDecoder(tempDir));
        try
        {
            engine.ApplySettings(new AppSettings
            {
                ManualRenderMode = true,
                TargetVirtualRenderId = "__nonexistent_test_device__",
                MicPassthroughEnabled = false,
                MonitorEnabled = false,
                VirtualOutputVolume = 1f
            });

            // 5 ms hit at 100 ms, then silence.
            var samples = new float[AudioClipDecoder.TargetSampleRate * 2];
            Array.Fill(samples, 0.8f, 9600, 480);
            engine.VoiceFactory = (clip, preview) => new ClipPlaybackVoice(clip, samples, default, preview);

            var snapshots = new List<MeterSnapshot>();
            engine.MetersUpdated += m => { lock (snapshots) snapshots.Add(m); };

            engine.PlayClip(new SoundClip { Id = "hit", Name = "Hit", FilePath = "hit.wav", DurationSec = 1, TrimEndSec = 1, PlayMode = PlayMode.Overlap });
            var buffer = new float[960];
            for (int i = 0; i < 40; i++) engine.ReadVirtualMasterBus(buffer, 0, buffer.Length);

            // The bus is never read again, as when its device goes away.
            await Task.Delay(400);

            lock (snapshots)
            {
                Assert.InRange(snapshots.Max(m => m.SoundboardPeak), 0.79f, 0.81f);
                Assert.Equal(0f, snapshots[^1].SoundboardPeak);
                Assert.Equal(0f, snapshots[^1].VirtualOutPeak);
            }
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
        }
    }
}
