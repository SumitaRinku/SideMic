using SideMic.App.SystemIntegration;
using Xunit;

namespace SideMic.Tests;

public class ElevatedForegroundWatcherTests
{
    [Fact]
    public void ShouldReport_FirstSightingOfGame_IsTrue() =>
        Assert.True(ElevatedForegroundWatcher.ShouldReport("Game", alreadyReported: false));

    [Fact]
    public void ShouldReport_AlreadyReported_IsFalse() =>
        Assert.False(ElevatedForegroundWatcher.ShouldReport("Game", alreadyReported: true));

    [Theory]
    [InlineData("taskmgr")]
    [InlineData("TaskMgr")]
    [InlineData("consent")]
    [InlineData("")]
    public void ShouldReport_IgnoredOrEmptyNames_IsFalse(string name) =>
        Assert.False(ElevatedForegroundWatcher.ShouldReport(name, alreadyReported: false));
}
