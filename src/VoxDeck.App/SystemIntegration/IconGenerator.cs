using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace VoxDeck.App.SystemIntegration;

public static class IconGenerator
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    public static Icon CreateAppIcon(int size = 64)
    {
        using var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            var rect = new RectangleF(2, 2, size - 4, size - 4);
            using var path = RoundedRect(rect, size * 0.24f);
            using var bgBrush = new LinearGradientBrush(
                rect,
                Color.FromArgb(99, 102, 241),
                Color.FromArgb(16, 185, 129),
                45f);
            g.FillPath(bgBrush, path);

            // Stylized soundwave bars
            float[] heights = [0.30f, 0.56f, 0.72f, 0.44f];
            float barWidth = size * 0.095f;
            float gap = size * 0.065f;
            float totalW = heights.Length * barWidth + (heights.Length - 1) * gap;
            float startX = (size - totalW) / 2f;

            using var barBrush = new SolidBrush(Color.White);
            for (int i = 0; i < heights.Length; i++)
            {
                float h = size * heights[i];
                float x = startX + i * (barWidth + gap);
                float y = (size - h) / 2f;
                using var barPath = RoundedRect(new RectangleF(x, y, barWidth, h), barWidth / 2f);
                g.FillPath(barBrush, barPath);
            }
        }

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
