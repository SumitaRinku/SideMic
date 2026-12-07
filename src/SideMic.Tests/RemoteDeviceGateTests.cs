using SideMic.App.Models;
using SideMic.App.SystemIntegration;
using Xunit;

namespace SideMic.Tests;

public class RemoteDeviceGateTests
{
    private const string PhoneId = "0123456789abcdef0123456789abcdef";
    private static readonly RemoteCaller Phone = new(PhoneId, "iPhone · Safari", "192.168.1.23");

    private static (RemoteDeviceGate Gate, Func<DateTime> Advance) MakeGate()
    {
        var now = new DateTime(2026, 12, 4, 12, 0, 0, DateTimeKind.Utc);
        var gate = new RemoteDeviceGate { Clock = () => now };
        return (gate, () => now = now.AddSeconds(10));
    }

    private static AppSettings With(params RemoteDevice[] devices) => new() { RemoteDevices = devices };

    [Fact]
    public void NewDevice_WaitsAndIsListedOnce()
    {
        var (gate, _) = MakeGate();
        var settings = With();

        Assert.Equal(RemoteAccess.Pending, gate.Check(Phone, settings, out bool first));
        Assert.True(first);
        Assert.Equal(RemoteAccess.Pending, gate.Check(Phone, settings, out bool second));
        Assert.False(second); // asking again doesn't prompt again

        var pending = Assert.Single(gate.GetState(settings, running: true).Pending);
        Assert.Equal("iPhone · Safari", pending.Name);
        Assert.Equal("192.168.1.23", pending.Ip);
    }

    [Fact]
    public void AllowedDevice_ControlsAndShowsOnline()
    {
        var (gate, advance) = MakeGate();
        var settings = With(new RemoteDevice { Id = PhoneId, Name = "我的手机" });

        Assert.Equal(RemoteAccess.Allowed, gate.Check(Phone, settings, out bool cameOnline));
        Assert.True(cameOnline);
        Assert.True(gate.Sweep(settings));
        Assert.Equal(1, gate.GetState(settings, running: true).Online);

        advance(); // no poll for 10 s
        Assert.True(gate.Sweep(settings));
        Assert.Equal(0, gate.GetState(settings, running: true).Online);
    }

    [Fact]
    public void BlockedDevice_IsRefused()
    {
        var (gate, _) = MakeGate();
        var settings = With(new RemoteDevice { Id = PhoneId, Name = "x", Blocked = true });
        Assert.Equal(RemoteAccess.Blocked, gate.Check(Phone, settings, out _));
        Assert.Equal(0, gate.GetState(settings, running: true).Online);
    }

    [Fact]
    public void BlockNew_TurnsNewDevicesAwayButKeepsAllowedOnes()
    {
        var (gate, _) = MakeGate();
        var known = new RemoteCaller("ffffffffffffffffffffffffffffffff", "Android · Chrome", "192.168.1.30");
        var settings = With(new RemoteDevice { Id = known.DeviceId, Name = known.Name });
        settings.RemoteBlockNewDevices = true;

        Assert.Equal(RemoteAccess.Paused, gate.Check(Phone, settings, out _));
        Assert.Empty(gate.GetState(settings, running: true).Pending);
        Assert.Equal(RemoteAccess.Allowed, gate.Check(known, settings, out _));
    }

    [Fact]
    public void UnansweredRequest_GoesAwayWhenThePhoneStopsAsking()
    {
        var (gate, advance) = MakeGate();
        var settings = With();
        gate.Check(Phone, settings, out _);
        advance();
        advance();
        advance();
        advance(); // 40 s
        Assert.True(gate.Sweep(settings));
        Assert.Empty(gate.GetState(settings, running: true).Pending);
    }

    [Fact]
    public void TakePending_RemovesTheRequest()
    {
        var (gate, _) = MakeGate();
        gate.Check(Phone, With(), out _);
        Assert.NotNull(gate.TakePending(PhoneId));
        Assert.Null(gate.TakePending(PhoneId));
    }

    [Theory]
    [InlineData("")]
    [InlineData("short")]
    [InlineData("0123456789abcdef0123456789abcdef<script>")]
    public void BadDeviceIds_AreUnknown(string id)
    {
        var (gate, _) = MakeGate();
        Assert.Equal(RemoteAccess.Unknown, gate.Check(Phone with { DeviceId = id }, With(), out _));
        Assert.Empty(gate.GetState(With(), running: true).Pending);
    }

    [Fact]
    public void CleanName_TrimsAndCaps()
    {
        Assert.Equal("手机", RemoteDeviceGate.CleanName("  \u0007 "));
        Assert.Equal(40, RemoteDeviceGate.CleanName(new string('a', 100)).Length);
    }

    [Fact]
    public void Check_RemovesKnownDeviceFromPendingOnceAllowedOrBlocked()
    {
        var (gate, _) = MakeGate();
        var emptySettings = With();
        Assert.Equal(RemoteAccess.Pending, gate.Check(Phone, emptySettings, out _));
        Assert.Single(gate.GetState(emptySettings, running: true).Pending);

        var allowedSettings = With(new RemoteDevice { Id = PhoneId, Name = "Phone" });
        Assert.Equal(RemoteAccess.Allowed, gate.Check(Phone, allowedSettings, out _));
        Assert.Empty(gate.GetState(allowedSettings, running: true).Pending);
    }
}
