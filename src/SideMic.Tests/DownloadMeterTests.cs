using SideMic.App.SystemIntegration;
using Xunit;

namespace SideMic.Tests;

public class DownloadMeterTests
{
    private static readonly DateTime T0 = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void FullPackage_MapsPercentToBytesAndSpeed()
    {
        var meter = new DownloadMeter(deltasSize: 0, fullSize: 100_000_000, usesDeltas: false);
        meter.Report(0, T0);
        meter.Report(10, T0.AddSeconds(2));

        Assert.Equal(10_000_000, meter.DownloadedBytes);
        Assert.Equal(100_000_000, meter.TotalBytes);
        Assert.Equal(5_000_000, meter.BytesPerSecond(T0.AddSeconds(2)), 0);
        Assert.False(meter.Finishing);
    }

    [Fact]
    public void Deltas_DownloadIsFirstSeventyPercent()
    {
        var meter = new DownloadMeter(deltasSize: 1_000_000, fullSize: 50_000_000, usesDeltas: true);
        meter.Report(35, T0);
        Assert.Equal(500_000, meter.DownloadedBytes);

        meter.Report(80, T0.AddSeconds(1));
        Assert.Equal(1_000_000, meter.DownloadedBytes);
        Assert.True(meter.Finishing);
        Assert.Equal(0, meter.BytesPerSecond(T0.AddSeconds(1)));
    }

    [Fact]
    public void ProgressDrop_SwitchesToFullPackage()
    {
        var meter = new DownloadMeter(deltasSize: 1_000_000, fullSize: 50_000_000, usesDeltas: true);
        meter.Report(40, T0);
        meter.Report(0, T0.AddSeconds(1));
        meter.Report(50, T0.AddSeconds(2));

        Assert.Equal(50_000_000, meter.TotalBytes);
        Assert.Equal(25_000_000, meter.DownloadedBytes);
    }

    [Fact]
    public void Stalled_SpeedFallsToZero()
    {
        var meter = new DownloadMeter(deltasSize: 0, fullSize: 10_000_000, usesDeltas: false);
        meter.Report(0, T0);
        meter.Report(20, T0.AddSeconds(1));

        Assert.True(meter.BytesPerSecond(T0.AddSeconds(1)) > 0);
        Assert.Equal(0, meter.BytesPerSecond(T0.AddSeconds(10)));
    }
}
