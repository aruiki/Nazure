using System.Drawing.Drawing2D;

namespace Nazure;

/// <summary>
/// How each motion is drawn, as a path in a unit square (y down), for the settings list and the
/// how-to window. The order of the points is the order of drawing.
/// </summary>
internal static class GestureShapes
{
    public sealed record Info(GestureKind Kind, string Name, string How);

    /// <summary>The motions shown to people, in this order.</summary>
    public static readonly Info[] All =
    [
        new(GestureKind.LetterC, "C", "右上から、上・左・下と回って右下へ"),
        new(GestureKind.LetterV, "V", "左上から下へ、折り返して右上へ"),
        new(GestureKind.LetterX, "X", "＼ と右下へ、まっすぐ上へ、／ と左下へ"),
        new(GestureKind.LetterD, "D", "まっすぐ下ろして上へ戻り、右へ丸くふくらませて下へ"),
        new(GestureKind.ChevronLeft, "＜", "右上から左へ、折り返して右下へ"),
        new(GestureKind.ChevronRight, "＞", "左上から右へ、折り返して左下へ"),
        new(GestureKind.LetterS, "S", "右上から上を左へ回り、真ん中から右へふくらませて左下へ"),
        new(GestureKind.LetterA, "A", "左下から右上へ、折り返して右下へ（横棒は要りません）"),
        new(GestureKind.ShakeHorizontal, "横にブルブル", "左右に小刻みに振る"),
        new(GestureKind.ShakeVertical, "縦にブルブル", "上下に小刻みに振る"),
        new(GestureKind.CircleCounterClockwise, "左回りに 2 周", "反時計回りにくるくる 2 周"),
        new(GestureKind.CircleClockwise, "右回りに 2 周", "時計回りにくるくる 2 周"),
        new(GestureKind.Scribble, "ぐしゃぐしゃ", "あちこちに素早くぐしゃぐしゃと動かす"),
    ];

    public static bool IsLetter(GestureKind k) => k is GestureKind.LetterC or GestureKind.LetterV or GestureKind.LetterX
        or GestureKind.LetterD or GestureKind.ChevronLeft or GestureKind.ChevronRight
        or GestureKind.LetterS or GestureKind.LetterA;

    /// <summary>Points along the motion, evenly spaced, in the unit square.</summary>
    public static PointF[] Path(GestureKind kind)
    {
        var pts = kind switch
        {
            GestureKind.LetterC => Arc(0.5f, 0.5f, 0.36f, 0.4f, -40, -320, 48),
            GestureKind.LetterV => Lines((0.2f, 0.15f), (0.5f, 0.85f), (0.8f, 0.15f)),
            GestureKind.LetterX => Lines((0.2f, 0.15f), (0.8f, 0.85f), (0.8f, 0.15f), (0.2f, 0.85f)),
            GestureKind.LetterD => Concat(
                Lines((0.3f, 0.15f), (0.3f, 0.85f), (0.3f, 0.15f)),
                Arc(0.3f, 0.5f, 0.42f, 0.35f, -90, 90, 32)),
            GestureKind.ChevronLeft => Lines((0.8f, 0.15f), (0.2f, 0.5f), (0.8f, 0.85f)),
            GestureKind.ChevronRight => Lines((0.2f, 0.15f), (0.8f, 0.5f), (0.2f, 0.85f)),
            GestureKind.LetterS => Concat(Arc(0.5f, 0.33f, 0.24f, 0.18f, -20, -270, 40), Arc(0.5f, 0.67f, 0.26f, 0.18f, -90, 165, 40)),
            GestureKind.LetterA => Lines((0.2f, 0.85f), (0.5f, 0.15f), (0.8f, 0.85f)),
            GestureKind.ShakeHorizontal => Lines((0.5f, 0.5f), (0.15f, 0.47f), (0.85f, 0.53f), (0.15f, 0.47f), (0.85f, 0.53f), (0.15f, 0.47f), (0.5f, 0.5f)),
            GestureKind.ShakeVertical => Lines((0.5f, 0.5f), (0.47f, 0.15f), (0.53f, 0.85f), (0.47f, 0.15f), (0.53f, 0.85f), (0.47f, 0.15f), (0.5f, 0.5f)),
            GestureKind.CircleCounterClockwise => Spiral(-1),
            GestureKind.CircleClockwise => Spiral(1),
            GestureKind.Scribble => Lines((0.2f, 0.4f), (0.7f, 0.2f), (0.3f, 0.75f), (0.8f, 0.55f), (0.25f, 0.2f), (0.65f, 0.8f), (0.8f, 0.3f), (0.35f, 0.55f)),
            _ => [],
        };
        return Even(pts, 96);
    }

    /// <summary>Draws the first <paramref name="upTo"/> share of the motion into the box.</summary>
    public static void Draw(Graphics g, GestureKind kind, RectangleF box, Color color, float width, float upTo = 1f, bool dot = false)
    {
        var pts = Path(kind);
        int n = Math.Clamp((int)Math.Round(upTo * (pts.Length - 1)) + 1, 1, pts.Length);
        float side = Math.Min(box.Width, box.Height);
        float ox = box.X + (box.Width - side) / 2, oy = box.Y + (box.Height - side) / 2;
        var mapped = pts.Take(n).Select(p => new PointF(ox + p.X * side, oy + p.Y * side)).ToArray();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (mapped.Length >= 2)
        {
            using var pen = new Pen(color, width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            g.DrawLines(pen, mapped);
        }
        if (dot)
        {
            var p = mapped[^1];
            float r = width * 1.6f;
            using var b = new SolidBrush(color);
            g.FillEllipse(b, p.X - r, p.Y - r, 2 * r, 2 * r);
        }
        else if (mapped.Length >= 2)
        {
            // a small mark where the motion starts
            var p = mapped[0];
            float r = width * 1.1f;
            using var b = new SolidBrush(Color.FromArgb(150, color));
            g.FillEllipse(b, p.X - r, p.Y - r, 2 * r, 2 * r);
        }
    }

    private static List<PointF> Lines(params (float X, float Y)[] p) => p.Select(q => new PointF(q.X, q.Y)).ToList();

    private static List<PointF> Concat(List<PointF> a, List<PointF> b) => [.. a, .. b];

    /// <summary>Points on an ellipse from one angle to another (degrees, y down: -90 is the top).</summary>
    private static List<PointF> Arc(float cx, float cy, float rx, float ry, float from, float to, int n)
    {
        var list = new List<PointF>();
        for (int i = 0; i <= n; i++)
        {
            double a = (from + (to - from) * i / n) * Math.PI / 180;
            list.Add(new PointF(cx + rx * (float)Math.Cos(a), cy + ry * (float)Math.Sin(a)));
        }
        return list;
    }

    private static List<PointF> Spiral(int sign)
    {
        var list = new List<PointF>();
        for (int i = 0; i <= 120; i++)
        {
            double a = (-90 + sign * 720.0 * i / 120) * Math.PI / 180;
            float r = 0.36f - 0.06f * i / 120;
            list.Add(new PointF(0.5f + r * (float)Math.Cos(a), 0.5f + r * (float)Math.Sin(a)));
        }
        return list;
    }

    /// <summary>Resamples a path to n points evenly spaced along its length.</summary>
    private static PointF[] Even(List<PointF> p, int n)
    {
        if (p.Count < 2) return [.. p];
        var cum = new double[p.Count];
        for (int i = 1; i < p.Count; i++)
            cum[i] = cum[i - 1] + Math.Sqrt(Math.Pow(p[i].X - p[i - 1].X, 2) + Math.Pow(p[i].Y - p[i - 1].Y, 2));
        var outp = new PointF[n];
        int j = 1;
        for (int k = 0; k < n; k++)
        {
            double d = cum[^1] * k / (n - 1);
            while (j < p.Count - 1 && cum[j] < d) j++;
            double seg = cum[j] - cum[j - 1];
            float f = seg > 0 ? (float)((d - cum[j - 1]) / seg) : 0f;
            outp[k] = new PointF(p[j - 1].X + (p[j].X - p[j - 1].X) * f, p[j - 1].Y + (p[j].Y - p[j - 1].Y) * f);
        }
        return outp;
    }
}
