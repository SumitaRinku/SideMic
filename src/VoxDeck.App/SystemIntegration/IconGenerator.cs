using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Reflection;
using System.Runtime.InteropServices;

namespace VoxDeck.App.SystemIntegration;

public static class IconGenerator
{
    public static readonly int[] StandardIcoSizes = [16, 24, 32, 48, 64, 128, 256];

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    public static Bitmap RenderAppBitmap(int size)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.HighQuality;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingQuality = CompositingQuality.HighQuality;
        g.Clear(Color.Transparent);

        float pad = Math.Max(0.5f, size * 0.045f);
        var rect = new RectangleF(pad, pad, size - pad * 2f, size - pad * 2f);
        using var path = RoundedRect(rect, size * 0.24f);
        using var bgBrush = new LinearGradientBrush(
            rect,
            Color.FromArgb(249, 115, 22),
            Color.FromArgb(234, 88, 12),
            45f);
        g.FillPath(bgBrush, path);

        // Stylized soundwave bars
        float[] heights = [0.30f, 0.56f, 0.72f, 0.44f];
        float barWidth = Math.Max(1.5f, size * 0.095f);
        float gap = Math.Max(1f, size * 0.065f);
        float totalW = heights.Length * barWidth + (heights.Length - 1) * gap;
        float startX = (size - totalW) / 2f;

        using var barBrush = new SolidBrush(Color.White);
        for (int i = 0; i < heights.Length; i++)
        {
            float h = Math.Max(2f, size * heights[i]);
            float x = startX + i * (barWidth + gap);
            float y = (size - h) / 2f;
            using var barPath = RoundedRect(new RectangleF(x, y, barWidth, h), barWidth / 2f);
            g.FillPath(barBrush, barPath);
        }

        return bmp;
    }

    public static byte[] BuildMultiSizeIcoBytes(int[]? sizes = null)
    {
        var targetSizes = sizes is { Length: > 0 } ? sizes : StandardIcoSizes;
        var entries = new List<(int Size, byte[] PngBytes)>(targetSizes.Length);

        foreach (var size in targetSizes)
        {
            using var bmp = RenderAppBitmap(size);
            using var pngStream = new MemoryStream();
            bmp.Save(pngStream, ImageFormat.Png);
            entries.Add((size, pngStream.ToArray()));
        }

        using var icoStream = new MemoryStream();
        using (var bw = new BinaryWriter(icoStream, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            // ICONDIR header (6 bytes)
            bw.Write((ushort)0); // reserved
            bw.Write((ushort)1); // type = 1 (ICO)
            bw.Write((ushort)entries.Count);

            int offset = 6 + entries.Count * 16;
            foreach (var (size, pngBytes) in entries)
            {
                byte dim = size >= 256 ? (byte)0 : (byte)size;
                bw.Write(dim); // width
                bw.Write(dim); // height
                bw.Write((byte)0); // colorCount
                bw.Write((byte)0); // reserved
                bw.Write((ushort)1); // planes
                bw.Write((ushort)32); // bitCount
                bw.Write(pngBytes.Length); // bytesInRes
                bw.Write(offset); // imageOffset
                offset += pngBytes.Length;
            }

            foreach (var (_, pngBytes) in entries)
            {
                bw.Write(pngBytes);
            }
        }

        return icoStream.ToArray();
    }

    public static void WriteIcoFile(string path)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }
        var temp = path + ".tmp";
        File.WriteAllBytes(temp, BuildMultiSizeIcoBytes());
        File.Move(temp, path, overwrite: true);
    }

    public static Icon LoadAppIcon()
    {
        try
        {
            var asm = Assembly.GetExecutingAssembly();
            using var stream = asm.GetManifestResourceStream("Assets/VoxDeck.ico");
            if (stream is not null)
            {
                using var ms = new MemoryStream();
                stream.CopyTo(ms);
                ms.Position = 0;
                return new Icon(ms);
            }
        }
        catch
        {
            // Fall back to runtime generated icon
        }

        return CreateAppIcon(64);
    }

    public static Icon CreateAppIcon(int size = 64)
    {
        using var bmp = RenderAppBitmap(size);
        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using var tempIcon = Icon.FromHandle(hIcon);
            return (Icon)tempIcon.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    private static GraphicsPath RoundedRect(RectangleF bounds, float radius)
    {
        float d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
