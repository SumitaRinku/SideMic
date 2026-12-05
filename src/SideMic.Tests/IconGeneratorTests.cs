using System.Drawing;
using SideMic.App.SystemIntegration;
using Xunit;

namespace SideMic.Tests;

public class IconGeneratorTests
{
    [Fact]
    public void BuildMultiSizeIcoBytes_ProducesValidMultiResolutionIco()
    {
        byte[] bytes = IconGenerator.BuildMultiSizeIcoBytes();
        Assert.True(bytes.Length > 100);

        // ICONDIR: reserved(0), type(1), count(7)
        Assert.Equal(0, BitConverter.ToUInt16(bytes, 0));
        Assert.Equal(1, BitConverter.ToUInt16(bytes, 2));
        Assert.Equal(IconGenerator.StandardIcoSizes.Length, BitConverter.ToUInt16(bytes, 4));

        for (int i = 0; i < IconGenerator.StandardIcoSizes.Length; i++)
        {
            int expectedSize = IconGenerator.StandardIcoSizes[i];
            int entryOffset = 6 + i * 16;
            byte expectedDim = expectedSize >= 256 ? (byte)0 : (byte)expectedSize;
            Assert.Equal(expectedDim, bytes[entryOffset]);
            Assert.Equal(expectedDim, bytes[entryOffset + 1]);

            int imageOffset = BitConverter.ToInt32(bytes, entryOffset + 12);
            // PNG magic header: 89 50 4E 47
            Assert.Equal(0x89, bytes[imageOffset]);
            Assert.Equal(0x50, bytes[imageOffset + 1]);
            Assert.Equal(0x4E, bytes[imageOffset + 2]);
            Assert.Equal(0x47, bytes[imageOffset + 3]);
        }

        using var ms = new MemoryStream(bytes);
        using var icon = new Icon(ms);
        Assert.True(icon.Width > 0);
        Assert.True(icon.Height > 0);
    }

    [Fact]
    public void LoadAppIcon_ReturnsValidEmbeddedIcon()
    {
        using var icon = IconGenerator.LoadAppIcon();
        Assert.True(icon.Width > 0);
        Assert.True(icon.Height > 0);
    }
}
