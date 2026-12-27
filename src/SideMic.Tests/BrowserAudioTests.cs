using SideMic.App;
using SideMic.App.Audio;
using SideMic.App.Models;
using Xunit;

namespace SideMic.Tests;

public class BrowserAudioTests
{
    private static (AudioEngine Engine, AudioDeviceService Devices, string TempDir) CreateHeadlessEngine()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"SideMic_BrowserTest_{Guid.NewGuid():N}");
        var devices = new AudioDeviceService();
        var decoder = new AudioClipDecoder(tempDir);
        var engine = new AudioEngine(devices, decoder);
        engine.ApplySettings(new AppSettings
        {
            ManualRenderMode = true,
            TargetVirtualRenderId = "__nonexistent_test_device__",
            MicPassthroughEnabled = false,
            MonitorEnabled = false,
            BrowserMixEnabled = true,
            BrowserVolume = 1.0f
        });
        return (engine, devices, tempDir);
    }

    [Fact]
    public void BrowserUrlHelper_NormalizesDomainsUrlsAndSearchQueries()
    {
        Assert.Equal(BrowserUrlHelper.DefaultHomeUrl, BrowserUrlHelper.NormalizeInput(""));
        Assert.Equal(BrowserUrlHelper.DefaultHomeUrl, BrowserUrlHelper.NormalizeInput("   "));
        Assert.Equal("https://www.bilibili.com/", BrowserUrlHelper.NormalizeInput("https://www.bilibili.com/"));
        Assert.Equal("https://youtube.com/watch?v=dQw4w9WgXcQ", BrowserUrlHelper.NormalizeInput("youtube.com/watch?v=dQw4w9WgXcQ"));
        Assert.Equal("http://localhost:3000/", BrowserUrlHelper.NormalizeInput("localhost:3000"));
        Assert.Equal(
            "https://www.bing.com/search?q=%E5%91%A8%E6%9D%B0%E4%BC%A6%20mv",
            BrowserUrlHelper.NormalizeInput("周杰伦 mv"));

        Assert.True(BrowserUrlHelper.IsPersistableWebUrl("https://www.bilibili.com/video/BV1xx"));
        Assert.False(BrowserUrlHelper.IsPersistableWebUrl("about:blank"));
        Assert.False(BrowserUrlHelper.IsPersistableWebUrl("edge://settings"));
    }

    [Fact]

    [Trait("Category", "AudioHardware")]
    public void AudioEngine_BrowserAudioMixesIntoVirtualBus_WithoutLeakingToMonitorBus()
    {
        var (engine, devices, tempDir) = CreateHeadlessEngine();
        try
        {
            var primeSamples = new float[9600]; // 100 ms stereo @ 48 kHz
            Array.Fill(primeSamples, 0.30f);
            engine.BrowserProvider.WriteTestSamples(primeSamples);

            var virtBuf = new float[1920]; // 20 ms
            var monBuf = new float[1920];

            // Warm past the 5ms volume ramp & priming
            engine.ReadVirtualMasterBus(virtBuf, 0, virtBuf.Length);
            engine.ReadVirtualMasterBus(virtBuf, 0, virtBuf.Length);
            engine.ReadMonitorBus(monBuf, 0, monBuf.Length);

            float virtMax = virtBuf.Max(MathF.Abs);
            float monMax = monBuf.Max(MathF.Abs);

            Assert.InRange(virtMax, 0.25f, 0.35f);
            Assert.True(monMax < 1e-5f, $"Expected monitor bus silence to avoid headphone echo, got peak {monMax}");
        }
        finally
        {
            engine.Dispose();
            devices.Dispose();
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
        }
    }

    [Fact]

    [Trait("Category", "AudioHardware")]
    public void AudioEngine_BrowserAudioMutedWhenMixDisabled()
    {
        var (engine, devices, tempDir) = CreateHeadlessEngine();
        try
        {
            engine.ApplySettings(new AppSettings
            {
                ManualRenderMode = true,
                TargetVirtualRenderId = "__nonexistent_test_device__",
                MicPassthroughEnabled = false,
                MonitorEnabled = false,
                BrowserMixEnabled = false,
                BrowserVolume = 1.0f
            });

            var samples = new float[9600];
            Array.Fill(samples, 0.35f);
            engine.BrowserProvider.WriteTestSamples(samples);

            var virtBuf = new float[1920];
            // Drain past 5ms volume ramp (0.85 -> 0.0)
            engine.ReadVirtualMasterBus(virtBuf, 0, virtBuf.Length);
            engine.ReadVirtualMasterBus(virtBuf, 0, virtBuf.Length);

            float virtMax = virtBuf.Max(MathF.Abs);
            Assert.True(virtMax < 1e-4f, $"Expected silent virtual output when browser mix disabled, got {virtMax}");
        }
        finally
        {
            engine.Dispose();
            devices.Dispose();
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
        }
    }

    [Fact]

    [Trait("Category", "AudioHardware")]
    public void AudioEngine_BrowserAudioAppliesMusicLimiter()
    {
        var (engine, devices, tempDir) = CreateHeadlessEngine();
        try
        {
            engine.ApplySettings(new AppSettings
            {
                ManualRenderMode = true,
                TargetVirtualRenderId = "__nonexistent_test_device__",
                MicPassthroughEnabled = false,
                MonitorEnabled = false,
                BrowserMixEnabled = true,
                BrowserVolume = 1.0f,
                MusicPreset = MusicProcessingPreset.VoiceChat
            });

            var hot = new float[9600];
            for (int f = 0; f < hot.Length / 2; f++)
            {
                float s = 0.98f * MathF.Sin(2f * MathF.PI * 1000f * f / AudioClipDecoder.TargetSampleRate);
                hot[f * 2] = s;
                hot[f * 2 + 1] = s;
            }
            engine.BrowserProvider.WriteTestSamples(hot);

            var virtBuf = new float[1920];
            engine.ReadVirtualMasterBus(virtBuf, 0, virtBuf.Length);
            engine.ReadVirtualMasterBus(virtBuf, 0, virtBuf.Length);

            float ceilingLinear = AudioMath.DbToLinear(-1.5f); // ~0.841
            float peak = virtBuf.Max(MathF.Abs);
            Assert.True(peak <= ceilingLinear + 0.03f, $"Expected VoiceChat limiter to constrain peak near {ceilingLinear:F3}, got {peak:F3}");
        }
        finally
        {
            engine.Dispose();
            devices.Dispose();
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void ProcessAudioLoopbackProvider_StopAndDispose_AreIdempotent()
    {
        var provider = new ProcessAudioLoopbackProvider();
        provider.StopCapture();
        provider.StopCapture();
        provider.Dispose();
        provider.Dispose();
        Assert.False(provider.IsCapturing);
    }
}
