using VoxDeck.App.Audio;
using VoxDeck.App.Models;
using Xunit;

namespace VoxDeck.Tests;

public class VirtualDevicePairingTests
{
    [Fact]
    public void BuildPairs_PairsChineseLocalizedVbCableAndPrefers2ChOver16Ch()
    {
        var captures = new List<AudioDeviceInfo>
        {
            new()
            {
                Id = "cap-real",
                FriendlyName = "麦克风 (2- HECATE G2 Wireless 7.1)",
                DeviceInterfaceName = "HECATE G2 Wireless 7.1",
                DataFlow = AudioFlow.Capture,
                IsVirtual = false,
                Channels = 2
            },
            new()
            {
                Id = "cap-vb",
                FriendlyName = "CABLE Output (VB-Audio Virtual Cable)",
                DeviceInterfaceName = "VB-Audio Virtual Cable",
                DataFlow = AudioFlow.Capture,
                IsVirtual = true,
                VirtualFamily = "VB-Audio Virtual Cable",
                Channels = 2,
                VolumeScalar = 1.0f
            }
        };

        var renders = new List<AudioDeviceInfo>
        {
            new()
            {
                Id = "ren-16ch",
                FriendlyName = "CABLE In 16 Ch (VB-Audio Virtual Cable)",
                DeviceInterfaceName = "VB-Audio Virtual Cable",
                DataFlow = AudioFlow.Render,
                IsVirtual = true,
                VirtualFamily = "VB-Audio Virtual Cable",
                Channels = 16,
                VolumeScalar = 1.0f
            },
            new()
            {
                Id = "ren-2ch-zh",
                FriendlyName = "扬声器 (VB-Audio Virtual Cable)",
                DeviceInterfaceName = "VB-Audio Virtual Cable",
                DataFlow = AudioFlow.Render,
                IsVirtual = true,
                VirtualFamily = "VB-Audio Virtual Cable",
                Channels = 2,
                VolumeScalar = 1.0f
            }
        };

        var pairs = VirtualDeviceMatcher.BuildPairs(renders, captures);

        Assert.Single(pairs);
        Assert.Equal("cap-vb", pairs[0].CaptureDevice.Id);
        Assert.NotNull(pairs[0].RenderDevice);
        Assert.Equal("ren-2ch-zh", pairs[0].RenderDevice!.Id);
        Assert.True(pairs[0].IsHealthy);
    }

    [Fact]
    public void ClassifyDevice_RecognizesMajorVirtualDrivers()
    {
        Assert.True(VirtualDeviceMatcher.ClassifyDevice("CABLE Output (VB-Audio Virtual Cable)", "VB-Audio Virtual Cable").IsVirtual);
        Assert.True(VirtualDeviceMatcher.ClassifyDevice("Voicemeeter Out B1", "VB-Audio Voicemeeter VAIO").IsVirtual);
        Assert.True(VirtualDeviceMatcher.ClassifyDevice("Line 1 (Virtual Audio Cable)", "Virtual Audio Cable").IsVirtual);
        Assert.False(VirtualDeviceMatcher.ClassifyDevice("Realtek High Definition Audio", "Realtek").IsVirtual);
    }
}
