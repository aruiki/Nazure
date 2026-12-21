using System.Drawing.Drawing2D;

namespace Nazure;

/// <summary>Colours and fonts shared by the windows, close to Windows 11's own settings.</summary>
internal static class Theme
{
    public static readonly Color Back = Color.FromArgb(243, 243, 243);
    public static readonly Color Card = Color.White;
    public static readonly Color Line = Color.FromArgb(229, 229, 229);
    public static readonly Color Text = Color.FromArgb(27, 27, 27);
    public static readonly Color SubText = Color.FromArgb(96, 96, 96);
    public static readonly Color Accent = Color.FromArgb(0, 95, 184);

    public static Font Body => new("Yu Gothic UI", 10.5f);
    public static Font Small => new("Yu Gothic UI", 9f);
    public static Font Section => new("Yu Gothic UI Semibold", 11.5f);
    public static Font Title => new("Yu Gothic UI Semibold", 18f);
}

/// <summary>An on/off switch like the ones in Windows 11 settings.</summary>
internal sealed class ToggleSwitch : Control
{
    private bool _on;

    public ToggleSwitch()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
                 | ControlStyles.SupportsTransparentBackColor, true);
        Size = new Size(44, 22);
        Cursor = Cursors.Hand;
        TabStop = true;
        BackColor = Color.Transparent;
    }

    public event EventHandler? Changed;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool On
    {
        get => _on;
        set
        {
            if (_on == value) return;
            _on = value;
            Invalidate();
        }
    }

    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        Focus();
        On = !On;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Space) OnClick(EventArgs.Empty);
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float h = Height - 3, w = Width - 3;
        var r = new RectangleF(1.5f, 1.5f, w, h);
        using var path = Pill(r);
        if (_on)
        {
            using var b = new SolidBrush(Theme.Accent);
            g.FillPath(b, path);
        }
        else
        {
            using var b = new SolidBrush(Color.White);
            using var p = new Pen(Color.FromArgb(120, 120, 120), 1.2f);
            g.FillPath(b, path);
            g.DrawPath(p, path);
        }
        float d = h - 8;
        float x = _on ? r.Right - 4 - d : r.X + 4;
        using (var knob = new SolidBrush(_on ? Color.White : Color.FromArgb(90, 90, 90)))
            g.FillEllipse(knob, x, r.Y + 4, d, d);
        if (Focused && ShowFocusCues)
        {
            using var f = new Pen(Theme.Text, 1f) { DashStyle = DashStyle.Dot };
            g.DrawRectangle(f, 0, 0, Width - 1, Height - 1);
        }
    }

    private static GraphicsPath Pill(RectangleF r)
    {
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, r.Height, r.Height, 90, 180);
        p.AddArc(r.Right - r.Height, r.Y, r.Height, r.Height, 270, 180);
        p.CloseFigure();
        return p;
    }
}

/// <summary>A small picture of one motion.</summary>
internal sealed class ShapeIcon : Control
{
    public ShapeIcon(GestureKind kind)
    {
        Kind = kind;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
                 | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Size = new Size(36, 36);
    }

    public GestureKind Kind { get; }

    protected override void OnPaint(PaintEventArgs e)
    {
        float pad = Width * 0.08f;
        GestureShapes.Draw(e.Graphics, Kind, new RectangleF(pad, pad, Width - 2 * pad, Height - 2 * pad),
            Theme.Accent, Math.Max(1.6f, Width / 16f));
    }
}
