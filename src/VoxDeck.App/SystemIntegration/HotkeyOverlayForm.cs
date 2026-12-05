using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace VoxDeck.App.SystemIntegration;

/// <summary>
/// Borderless, topmost, click-through status pill shown briefly on global hotkey actions
/// without ever stealing focus or activating away from a fullscreen game.
/// </summary>
public sealed class HotkeyOverlayForm : Form
{
    private const int WsExTransparent = 0x00000020;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExTopMost = 0x00000008;
    private const int WsExNoActivate = 0x08000000;
    private const int SwShowNoActivate = 4;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpShowWindow = 0x0040;
    private static readonly IntPtr HwndTopMost = new(-1);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    private readonly System.Windows.Forms.Timer _hideTimer = new() { Interval = 1400 };
    private string _text = string.Empty;
    private Color _dotColor = Color.FromArgb(79, 151, 200);

    public HotkeyOverlayForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        DoubleBuffered = true;
        BackColor = Color.FromArgb(24, 28, 35);
        Font = new Font("Segoe UI", 10.5f, FontStyle.Regular, GraphicsUnit.Point);
        Size = new Size(220, 36);

        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            Hide();
        };
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WsExNoActivate | WsExToolWindow | WsExTopMost | WsExTransparent;
            return cp;
        }
    }

    public void ShowMessage(string text, Color accentColor)
    {
        if (IsDisposed || string.IsNullOrWhiteSpace(text)) return;

        _text = text;
        _dotColor = accentColor;

        float scale = Math.Max(1f, DeviceDpi / 96f);
        int S(int px) => (int)Math.Round(px * scale);

        var fg = GetForegroundWindow();
        var screen = fg != IntPtr.Zero
            ? Screen.FromHandle(fg)
            : Screen.FromPoint(Cursor.Position);
        var workArea = (screen ?? Screen.PrimaryScreen)?.WorkingArea ?? Screen.FromPoint(Cursor.Position).WorkingArea;

        using var g = CreateGraphics();
        int maxW = Math.Min(S(460), Math.Max(S(160), workArea.Width - S(32)));
        var textSize = TextRenderer.MeasureText(g, _text, Font, new Size(maxW, S(40)), TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        int width = Math.Clamp(textSize.Width + S(44), S(132), maxW);
        int height = S(36);
        Size = new Size(width, height);
        UpdateRoundedRegion(width, height, Math.Max(8, height / 2));

        Location = new Point(workArea.Left + (workArea.Width - width) / 2, workArea.Top + S(28));

        if (!Visible)
        {
            ShowWindow(Handle, SwShowNoActivate);
        }
        SetWindowPos(Handle, HwndTopMost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate | SwpShowWindow);
        Invalidate();

        _hideTimer.Stop();
        _hideTimer.Start();
    }

    private void UpdateRoundedRegion(int w, int h, int radius)
    {
        using var path = BuildRoundRect(new Rectangle(0, 0, w, h), radius);
        var prev = Region;
        Region = new Region(path);
        prev?.Dispose();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        float scale = Math.Max(1f, DeviceDpi / 96f);
        int S(int px) => (int)Math.Round(px * scale);

        using var bg = new SolidBrush(Color.FromArgb(24, 28, 35));
        using var border = new Pen(Color.FromArgb(56, 65, 82), Math.Max(1f, scale));
        int radius = Math.Max(6, (Height - 1) / 2);
        using var path = BuildRoundRect(new Rectangle(0, 0, Width - 1, Height - 1), radius);
        g.FillPath(bg, path);
        g.DrawPath(border, path);

        int dotSize = S(8);
        int dotLeft = S(14);
        using var dotBrush = new SolidBrush(_dotColor);
        g.FillEllipse(dotBrush, dotLeft, (Height - dotSize) / 2, dotSize, dotSize);

        int textLeft = S(28);
        var textRect = new Rectangle(textLeft, 0, Math.Max(20, Width - textLeft - S(12)), Height);
        TextRenderer.DrawText(
            g,
            _text,
            Font,
            textRect,
            Color.FromArgb(238, 241, 246),
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    private static GraphicsPath BuildRoundRect(Rectangle rect, int radius)
    {
        int d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _hideTimer.Dispose();
            Font.Dispose();
        }
        base.Dispose(disposing);
    }
}
