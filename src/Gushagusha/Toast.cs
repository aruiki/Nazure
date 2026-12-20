// The layered, click-through, non-activating window technique is adapted from
// WGestures (https://github.com/yingDev/WGestures, GPL-2.0), CanvasForm.cs.

using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace Gushagusha;

/// <summary>
/// Small label next to the cursor saying what was just done ("コピー").
/// Never takes focus and lets clicks through. Stays briefly, then fades out.
/// </summary>
internal sealed class Toast : Form
{
    public const string WindowTitle = "GushaToast";

    private const int HoldMs = 650;
    private const int FadeMs = 250;

    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 15 };
    private Bitmap? _bitmap;
    private Point _topLeft;
    private long _shownAt;
    private bool _shown;

    public Toast()
    {
        Text = WindowTitle;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        _timer.Tick += (_, _) => OnTick();
        _ = Handle; // create now so BeginInvoke works before first show
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TRANSPARENT | Native.WS_EX_NOACTIVATE
                          | Native.WS_EX_TOOLWINDOW | Native.WS_EX_TOPMOST;
            return cp;
        }
    }

    public void ShowNear(Point cursor, string text)
    {
        double scale = Native.ScaleAt(cursor.X, cursor.Y);
        _bitmap?.Dispose();
        _bitmap = Draw(text, (float)scale);

        // Below-right of the pointer, flipped if it would leave the screen.
        var area = Screen.FromPoint(cursor).WorkingArea;
        int x = cursor.X + (int)(18 * scale);
        int y = cursor.Y + (int)(22 * scale);
        if (x + _bitmap.Width > area.Right) x = cursor.X - (int)(8 * scale) - _bitmap.Width;
        if (y + _bitmap.Height > area.Bottom) y = cursor.Y - (int)(8 * scale) - _bitmap.Height;
        _topLeft = new Point(x, y);

        Push(255);
        Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
            Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
        _shown = true;
        _shownAt = Environment.TickCount64;
        _timer.Start();
    }

    private void OnTick()
    {
        long age = Environment.TickCount64 - _shownAt;
        if (age < HoldMs) return;
        if (age >= HoldMs + FadeMs)
        {
            _timer.Stop();
            if (_shown) Native.ShowWindow(Handle, Native.SW_HIDE);
            _shown = false;
            return;
        }
        double f = 1 - (double)(age - HoldMs) / FadeMs;
        Push((byte)Math.Clamp(f * 255, 0, 255));
    }

    private static Bitmap Draw(string text, float s)
    {
        using var font = new Font("Yu Gothic UI", 15f * s, FontStyle.Bold, GraphicsUnit.Pixel);
        Size textSize;
        using (var probe = new Bitmap(1, 1))
        using (var pg = Graphics.FromImage(probe))
        {
            textSize = Size.Ceiling(pg.MeasureString(text, font, PointF.Empty, StringFormat.GenericTypographic));
        }

        int padX = (int)(12 * s), padY = (int)(6 * s);
        int w = textSize.Width + padX * 2, h = textSize.Height + padY * 2;
        var bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.Clear(Color.Transparent);

        float r = h / 2f;
        using (var path = new GraphicsPath())
        {
            var rect = new RectangleF(0.5f, 0.5f, w - 1, h - 1);
            path.AddArc(rect.X, rect.Y, r * 2, rect.Height, 90, 180);
            path.AddArc(rect.Right - r * 2, rect.Y, r * 2, rect.Height, 270, 180);
            path.CloseFigure();
            using var bg = new SolidBrush(Color.FromArgb(235, 32, 32, 32));
            g.FillPath(bg, path);
            using var rim = new Pen(Color.FromArgb(90, 255, 255, 255), 1f);
            g.DrawPath(rim, path);
        }

        using var brush = new SolidBrush(Color.White);
        g.DrawString(text, font, brush, padX, padY, StringFormat.GenericTypographic);
        return bmp;
    }

    private void Push(byte opacity)
    {
        if (_bitmap == null) return;
        IntPtr screenDc = Native.GetDC(IntPtr.Zero);
        IntPtr memDc = Native.CreateCompatibleDC(screenDc);
        IntPtr hBitmap = IntPtr.Zero;
        IntPtr old = IntPtr.Zero;
        try
        {
            hBitmap = _bitmap.GetHbitmap(Color.FromArgb(0));
            old = Native.SelectObject(memDc, hBitmap);
            var size = new Native.SIZE(_bitmap.Width, _bitmap.Height);
            var dst = new Native.POINT(_topLeft.X, _topLeft.Y);
            var src = new Native.POINT(0, 0);
            var blend = new Native.BLENDFUNCTION
            {
                BlendOp = Native.AC_SRC_OVER,
                SourceConstantAlpha = opacity,
                AlphaFormat = Native.AC_SRC_ALPHA,
            };
            Native.UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, Native.ULW_ALPHA);
        }
        finally
        {
            Native.ReleaseDC(IntPtr.Zero, screenDc);
            if (hBitmap != IntPtr.Zero)
            {
                Native.SelectObject(memDc, old);
                Native.DeleteObject(hBitmap);
            }
            Native.DeleteDC(memDc);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _bitmap?.Dispose();
        }
        base.Dispose(disposing);
    }
}
