using SideMic.App.Audio;
using SideMic.App.Models;
using SideMic.App.SystemIntegration;
using Xunit;

namespace SideMic.Tests;

public class AppAudioTests
{
    private const uint Own = 500;

    private static ProcessTree Tree(params (uint Pid, uint Parent, string Exe)[] items) =>
        new(items.Select(i => new ProcessEntry(i.Pid, i.Parent, i.Exe)), _ => 0);

    private static uint[] Roots(ProcessTree tree, params string[] exes) =>
        [.. tree.ResolveRoots(exes, Own).Select(r => r.Pid).Order()];

    [Fact]
    public void ResolveRoots_TakesTopmostProcessOfEachChosenApp()
    {
        var tree = Tree((1, 0, "explorer.exe"), (Own, 1, "SideMic.exe"),
            (10, 1, "chrome.exe"), (11, 10, "chrome.exe"), (12, 11, "chrome.exe"),
            (20, 1, "vlc.exe"), (21, 1, "vlc.exe"), (30, 1, "other.exe"));

        Assert.Equal([10u, 20u, 21u], Roots(tree, "Chrome.exe", "vlc.exe"));
        Assert.Empty(Roots(tree, "missing.exe"));
    }

    [Fact]
    public void ResolveRoots_DoesNotCaptureNestedAppTwice()
    {
        var tree = Tree((Own, 0, "SideMic.exe"), (10, 0, "steam.exe"), (11, 10, "launcher.exe"), (12, 11, "game.exe"));

        Assert.Equal([10u], Roots(tree, "steam.exe", "game.exe"));
        Assert.Equal([12u], Roots(tree, "game.exe"));
    }

    [Fact]
    public void ResolveRoots_NeverCapturesSideMicItself()
    {
        // SideMic started from a launcher: capturing the launcher would feed the virtual mic back into itself.
        var tree = Tree((1, 0, "launcher.exe"), (Own, 1, "SideMic.exe"), (501, Own, "msedgewebview2.exe"), (2, 1, "game.exe"));

        Assert.Empty(Roots(tree, "launcher.exe", "SideMic.exe", "msedgewebview2.exe"));
        // The refused launcher must not hide another chosen program it started.
        Assert.Equal([2u], Roots(tree, "launcher.exe", "game.exe"));
    }

    [Fact]
    public void Ancestors_StopAtReusedParentPidAndSurviveCycles()
    {
        var entries = new[] { new ProcessEntry(10, 0, "steam.exe"), new ProcessEntry(12, 10, "game.exe") };
        // PID 10 is younger than its supposed child, so it only inherited the number.
        var tree = new ProcessTree(entries, pid => pid == 10 ? 200 : 100);
        Assert.Empty(tree.Ancestors(12));
        Assert.Equal([10u, 12u], Roots(tree, "steam.exe", "game.exe"));

        Assert.Single(Tree((1, 2, "a.exe"), (2, 1, "b.exe")).Ancestors(1));
    }

    [Fact]
    public void FindApp_MapsWebViewHelpersToTheirHost()
    {
        var tree = Tree((10, 0, "teams.exe"), (11, 10, "msedgewebview2.exe"), (12, 11, "msedgewebview2.exe"));
        Assert.Equal("teams.exe", tree.FindApp(12)?.Exe);
        Assert.Null(tree.FindApp(99));
    }

    private static float[] Tone(int frames, float value)
    {
        var data = new float[frames * 2];
        Array.Fill(data, value);
        return data;
    }

    [Fact]
    public void LowLatencyBuffer_StaysNear20MsWithSteadyPackets()
    {
        var ring = AdaptiveRingBuffer.CreateLowLatency(48000);
        var packet = Tone(480, 0.5f);
        var output = new float[960];
        ring.Write(packet);
        ring.Write(packet);
        for (int i = 0; i < 6000; i++)
        {
            ring.Read(output, 0, output.Length);
            ring.Write(packet);
            Assert.False(ring.IsPriming);
            Assert.InRange(ring.BufferedFrames, 480, 1440);
        }
        Assert.Equal(0, ring.ReserveFrames);
    }

    [Fact]
    public void LowLatencyBuffer_GrowsAfterUnderrunsButNotWhileTheDeviceOpens()
    {
        var ring = AdaptiveRingBuffer.CreateLowLatency(48000);
        var output = new float[960];

        void Underrun()
        {
            ring.Write(Tone(3000, 0.5f));
            for (int i = 0; i < 8; i++) ring.Read(output, 0, output.Length);
            Assert.True(ring.IsPriming);
        }

        Underrun();
        Assert.Equal(0, ring.ReserveFrames);

        for (int i = 0; i < 60; i++) ring.Read(output, 0, output.Length);
        Underrun();
        Assert.Equal(240, ring.ReserveFrames);

        for (int i = 0; i < 20; i++) Underrun();
        Assert.Equal(1440, ring.ReserveFrames);
    }

    [Fact]
    public void LowLatencyBuffer_DropsBacklogInsteadOfStayingLate()
    {
        var ring = AdaptiveRingBuffer.CreateLowLatency(48000);
        for (int i = 0; i < 30; i++) ring.Write(Tone(480, 0.5f));
        Assert.True(ring.BufferedFrames <= 48000 * 0.080);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Engine_SendsAppAudioToVirtualMicOnly_WhenEnabled(bool enabled)
    {
        var dir = Path.Combine(Path.GetTempPath(), $"SideMic_AppAudio_{Guid.NewGuid():N}");
        using var devices = new AudioDeviceService();
        using var engine = new AudioEngine(devices, new AudioClipDecoder(dir));
        using var first = new ProcessAudioLoopbackProvider(lowLatency: true);
        using var second = new ProcessAudioLoopbackProvider(lowLatency: true);
        try
        {
            // No program chosen, so nothing real is captured and only the test sources play.
            engine.ApplySettings(new AppSettings
            {
                ManualRenderMode = true,
                TargetVirtualRenderId = "__nonexistent_test_device__",
                MicPassthroughEnabled = false,
                MonitorEnabled = false,
                AppAudioEnabled = enabled,
                AppAudioVolume = 1f
            });
            engine.AppAudio.AttachTestProvider(first);
            engine.AppAudio.AttachTestProvider(second);
            first.WriteTestSamples(Tone(2400, 0.2f));
            second.WriteTestSamples(Tone(2400, 0.1f));

            var virt = new float[960];
            var monitor = new float[960];
            engine.ReadVirtualMasterBus(virt, 0, virt.Length);
            engine.ReadVirtualMasterBus(virt, 0, virt.Length);
            engine.ReadMonitorBus(monitor, 0, monitor.Length);

            Assert.InRange(virt[^1], enabled ? 0.27f : 0f, enabled ? 0.33f : 1e-5f);
            Assert.True(monitor.Max(MathF.Abs) < 1e-5f);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Settings_CleanUpChosenApps()
    {
        Assert.Empty(AppSettings.NormalizeAppAudioApps(null));
        Assert.Equal(["chrome.exe", "vlc.exe"], AppSettings.NormalizeAppAudioApps(["chrome.exe", " ", "Chrome.exe", "vlc.exe "]));

        var old = ConfigStore.DeserializeSettings("""{"closeBehavior":"Ask","appAudioApps":null}""")!;
        Assert.False(old.AppAudioEnabled);
        Assert.Empty(old.AppAudioApps);
    }
}
