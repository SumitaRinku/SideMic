using SideMic.App.SystemIntegration;
using Xunit;

namespace SideMic.Tests;

public class VirtualDriverInstallerTests
{
    [Fact]
    public void ParseLatestDownloadUrl_SelectsHighestVersionPackAndFallsBackSafely()
    {
        const string sampleHtml = """
            <html><body>
              <a href="https://download.vb-audio.com/Download_CABLE/VBCABLE_Driver_Pack43.zip">Old</a>
              <a href="https://download.vb-audio.com/Download_CABLE/VBCABLE_Driver_Pack46.zip">Latest</a>
            </body></html>
            """;

        string parsed = VirtualDriverInstaller.ParseLatestDownloadUrl(sampleHtml);
        Assert.Equal("https://download.vb-audio.com/Download_CABLE/VBCABLE_Driver_Pack46.zip", parsed);

        string fallback = VirtualDriverInstaller.ParseLatestDownloadUrl("<html>no links</html>");
        Assert.Equal(VirtualDriverInstaller.FallbackZipUrl, fallback);
    }
}
