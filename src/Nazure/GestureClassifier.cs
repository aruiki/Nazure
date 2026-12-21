namespace Nazure;

public enum GestureKind
{
    None,
    Scribble,
    ShakeHorizontal,
    ShakeVertical,
    ShakeSlash,      // ／ direction
    ShakeBackslash,  // ＼ direction
    CircleClockwise,
    CircleCounterClockwise,
    LetterC,
    LetterV,
    LetterD,
    ChevronLeft,   // ＜
    ChevronRight,  // ＞
    LetterX,
    LetterS,
    LetterA,
}

public readonly record struct Sample(long T, int X, int Y);

/// <summary>Thresholds for telling the motions apart. Distances are at 100% display scale.</summary>
public sealed class GestureSettings
{
    /// <summary>Back-and-forth counting used for scribbles and shakes.</summary>
    public ScribbleSettings Scribble { get; set; } = new();

    /// <summary>The motion counts as a shake (straight back-and-forth) when its width/length spread is below this.</summary>
    public double ShakeFlatness { get; set; } = 0.15;

    /// <summary>Also tell diagonal shakes (／ and ＼) apart from horizontal / vertical ones.</summary>
    public bool UseDiagonalShakes { get; set; } = false;

    /// <summary>Total turning needed for a circle gesture (720 = two full turns).</summary>
    public int CircleMinDegrees { get; set; } = 650;

    /// <summary>Share of turning that must go the same way for a circle.</summary>
    public double CircleConsistency { get; set; } = 0.7;

    /// <summary>Smallest circle width and height.</summary>
    public int CircleMinSizePx { get; set; } = 40;

    /// <summary>Letter C: smallest and largest turning, in degrees.</summary>
    public int LetterCMinDegrees { get; set; } = 185;
    public int LetterCMaxDegrees { get; set; } = 340;

    /// <summary>Letter V: longest arm may be at most this many times the shorter one.</summary>
    public double LetterVArmRatio { get; set; } = 2.2;

    /// <summary>Letter V: largest turn at the corner (180 would be going straight back).</summary>
    public int LetterVMaxTurn { get; set; } = 165;

    /// <summary>Letter V: how far right the end must be from the start, relative to the arm length.</summary>
    public double LetterVMinWidth { get; set; } = 0.25;

    /// <summary>Letter V: how far an arm may bulge from a straight line, relative to its length.</summary>
    public double LetterVMaxBulge { get; set; } = 0.13;

    /// <summary>Letters: size range (width or height) and how long the stroke may take.</summary>
    public int LetterMinSizePx { get; set; } = 30;
    public int LetterMaxSizePx { get; set; } = 320;
    public int LetterMinMs { get; set; } = 120;
    public int LetterMaxMs { get; set; } = 1500;

    /// <summary>The gesture is judged once the cursor has rested this long.</summary>
    public int PauseMs { get; set; } = 130;
}

/// <summary>
/// Decides which motion the user just made, looking back from the moment the cursor stopped.
/// Several look-back lengths are tried so that ordinary travel before the gesture does not spoil it.
/// No Windows dependency, so it can be tested and replayed against recorded data.
/// </summary>
public static class GestureClassifier
{
    private static readonly int[] LookBackMs = [600, 900, 1300, 1800, 2500];

    public static GestureKind Classify(IReadOnlyList<Sample> pts, GestureSettings s, double scale = 1.0)
    {
        if (pts.Count < 8) return GestureKind.None;
        long end = pts[^1].T;

        // Circles first: two quick circles also contain many turn-backs and would look like a scribble.
        foreach (var w in LookBackMs)
        {
            var seg = Tail(pts, end - w);
            var circle = CircleOf(seg, s, scale);
            if (circle != GestureKind.None) return circle;
        }

        foreach (var w in LookBackMs)
        {
            var seg = Tail(pts, end - w);
            if (!HasScribbleRhythm(seg, s, scale)) continue;
            return ShakeOrScribble(seg, s);
        }

        // Letters last. They are short, so look back only a little: from 0.35 s up to the whole stroke.
        // Shorter looks drop ordinary travel that led into the letter without a pause.
        // C before V at every length: the end of a C, cut short, can look like a rounded V.
        // A C must also not be part of a stroke that turned further than a C can (a loop or a circle given up).
        // D first: it is strict (from rest, a straight drop then a round bowl back up) and its turning
        // would otherwise fall in the range of a C.
        if (StartsFromRest(pts, s, seg => IsLetterD(seg, s, scale)))
            return GestureKind.LetterD;
        // X in one stroke has three lines, so it may take a little longer than the other letters.
        if (StartsFromRest(pts, s, seg => IsLetterX(seg, s, scale), XLengthFactor))
            return GestureKind.LetterX;

        var whole = new List<Sample>(pts);
        double wholeNet = Turning(whole, scale).Net;
        bool overTurned = wholeNet < -s.LetterCMaxDegrees || IsClosedLoop(whole, wholeNet);
        if (!overTurned &&
            AnyLetterTail(pts, s, seg => IsLetterC(seg, s, scale) && !CurveContinuesBefore(pts, seg[0].T, scale)))
            return GestureKind.LetterC;
        // V must be a stroke of its own (starting from rest): pointing moves often end in a V-like dart back.
        if (StartsFromRest(pts, s, seg => IsLetterV(seg, s, scale)))
            return GestureKind.LetterV;
        // ＜ and ＞ are a V turned on its side: turn the stroke so the corner points down, then test as a V.
        // ＜: corner on the left, drawn top to bottom.  (x, y) -> (y, -x)
        if (StartsFromRest(pts, s, seg => IsLetterV(Map(seg, p => p with { X = p.Y, Y = -p.X }), s, scale)))
            return GestureKind.ChevronLeft;
        // ＞: corner on the right, drawn top to bottom. (x, y) -> (y, x)
        if (StartsFromRest(pts, s, seg => IsLetterV(Map(seg, p => p with { X = p.Y, Y = p.X }), s, scale)))
            return GestureKind.ChevronRight;

        return GestureKind.None;
    }

    /// <summary>A stroke that turned most of the way round and ended near where it began: an O, not a C.</summary>
    private static bool IsClosedLoop(List<Sample> stroke, double net)
    {
        if (Math.Abs(net) < 270) return false;
        int minX = stroke.Min(p => p.X), maxX = stroke.Max(p => p.X);
        int minY = stroke.Min(p => p.Y), maxY = stroke.Max(p => p.Y);
        double size = Math.Max(maxX - minX, maxY - minY);
        double dx = stroke[^1].X - stroke[0].X, dy = stroke[^1].Y - stroke[0].Y;
        return size > 0 && Math.Sqrt(dx * dx + dy * dy) < 0.25 * size;
    }

    /// <summary>
    /// Tests the stroke as drawn since the cursor last rested, allowing only a small wobble
    /// (up to 150 ms) before the letter itself begins.
    /// </summary>
    private static bool StartsFromRest(IReadOnlyList<Sample> pts, GestureSettings s, Func<List<Sample>, bool> test, double lengthFactor = 1.0)
    {
        long start = pts[0].T, end = pts[^1].T;
        if (end - start > s.LetterMaxMs * lengthFactor + 150) return false;
        foreach (var skip in new[] { 0, 50, 100, 150 })
        {
            var seg = Tail(pts, start + skip);
            if (seg.Count >= 6 && test(seg)) return true;
        }
        return false;
    }

    private static bool AnyLetterTail(IReadOnlyList<Sample> pts, GestureSettings s, Func<List<Sample>, bool> test)
    {
        long start = pts[0].T, end = pts[^1].T;
        foreach (var w in CLookBackMs)
        {
            if (w > s.LetterMaxMs) break;
            if (test(Tail(pts, end - w))) return true;
            if (end - w <= start) break; // already covering the whole stroke
        }
        return false;
    }

    private static readonly int[] CLookBackMs = [350, 500, 650, 800, 1000, 1250, 1500, 2000];

    /// <summary>
    /// The letter C: one smooth stroke curving counter-clockwise (as seen on screen) by roughly
    /// 200 to 330 degrees, open towards the right, a few centimetres across.
    /// Ordinary pointing moves turn far less, and circles turn far more.
    /// </summary>
    private static bool IsLetterC(List<Sample> seg, GestureSettings s, double scale)
    {
        if (seg.Count < 6) return false;
        long dur = seg[^1].T - seg[0].T;
        if (dur < s.LetterMinMs || dur > s.LetterMaxMs) return false;

        int minX = seg.Min(p => p.X), maxX = seg.Max(p => p.X);
        int minY = seg.Min(p => p.Y), maxY = seg.Max(p => p.Y);
        double size = Math.Max(maxX - minX, maxY - minY);
        if (size < s.LetterMinSizePx * scale || size > s.LetterMaxSizePx * scale) return false;
        // A C is about as tall as it is wide; flat curls are not letters.
        double w = maxX - minX, h = maxY - minY;
        if (Math.Min(w, h) < 0.35 * Math.Max(w, h)) return false;

        var (net, total, rs) = Turning(seg, scale);
        if (rs.Count < 6 || total <= 0) return false;
        // Counter-clockwise on screen is a negative turn (screen Y grows downwards).
        if (net > -s.LetterCMinDegrees || net < -s.LetterCMaxDegrees) return false;
        if (-net / total < s.CircleConsistency) return false;

        // Open towards the right: from the middle of the curve to the middle of the gap between its ends.
        double cx = rs.Average(p => p.X), cy = rs.Average(p => p.Y);
        double mx = (rs[0].X + rs[^1].X) / 2, my = (rs[0].Y + rs[^1].Y) / 2;
        double open = Math.Atan2(my - cy, mx - cx) * 180 / Math.PI;
        if (Math.Abs(open) > 60) return false;

        // The two ends must be noticeably apart (not a closed loop) but closer than the C is tall.
        double gap = Math.Sqrt((rs[0].X - rs[^1].X) * (rs[0].X - rs[^1].X) + (rs[0].Y - rs[^1].Y) * (rs[0].Y - rs[^1].Y));
        return gap >= 0.2 * size && gap <= 1.1 * size;
    }

    /// <summary>
    /// True when the path just before <paramref name="from"/> was already curving counter-clockwise:
    /// then the "C" is only the end of a bigger loop (for example a circle given up half-way), not a letter.
    /// Straight travel into a C does not count.
    /// </summary>
    private static bool CurveContinuesBefore(IReadOnlyList<Sample> pts, long from, double scale)
    {
        var before = new List<Sample>();
        foreach (var p in pts)
        {
            if (p.T > from) break;
            if (p.T >= from - 250) before.Add(p);
        }
        if (before.Count < 4) return false;
        var (net, _, rs) = Turning(before, scale);
        return rs.Count >= 4 && net <= -45;
    }

    /// <summary>
    /// The letter V: down to a corner, then up again, moving to the right overall.
    /// Told apart from overshooting a target and coming back by three things:
    /// the two arms are of similar length, the turn at the corner is clearly less than a full reversal,
    /// and the V gets somewhere sideways instead of returning to where it was.
    /// </summary>
    private static bool IsLetterV(List<Sample> seg, GestureSettings s, double scale)
    {
        if (seg.Count < 6) return false;
        long dur = seg[^1].T - seg[0].T;
        if (dur < s.LetterMinMs || dur > s.LetterMaxMs) return false;

        // The corner is the lowest point on screen.
        int k = 0;
        for (int i = 1; i < seg.Count; i++) if (seg[i].Y > seg[k].Y) k = i;
        if (k == 0 || k == seg.Count - 1) return false;

        var a = seg[0];
        var c = seg[k];
        var b = seg[^1];
        double dx1 = c.X - a.X, dy1 = c.Y - a.Y, dx2 = b.X - c.X, dy2 = b.Y - c.Y;
        double l1 = Math.Sqrt(dx1 * dx1 + dy1 * dy1), l2 = Math.Sqrt(dx2 * dx2 + dy2 * dy2);

        double minArm = 0.8 * s.LetterMinSizePx * scale, maxArm = s.LetterMaxSizePx * scale;
        if (l1 < minArm || l2 < minArm || l1 > maxArm || l2 > maxArm) return false;
        if (Math.Max(l1, l2) / Math.Min(l1, l2) > s.LetterVArmRatio) return false;

        // Both arms steep (at least 30 degrees from horizontal): down first, then up.
        if (dy1 < 0.5 * l1 || -dy2 < 0.5 * l2) return false;

        // Gets somewhere to the right; each arm does not run back to the left.
        double avg = (l1 + l2) / 2;
        if (b.X - a.X < s.LetterVMinWidth * avg) return false;
        if (dx1 < -0.15 * l1 || dx2 < -0.15 * l2) return false;

        // Turn at the corner: a V turns sharply, but not all the way back.
        double h1 = Math.Atan2(dy1, dx1) * 180 / Math.PI, h2 = Math.Atan2(dy2, dx2) * 180 / Math.PI;
        double turn = Math.Abs(h2 - h1);
        if (turn > 180) turn = 360 - turn;
        if (turn < 60 || turn > s.LetterVMaxTurn) return false;

        // Both arms straight: no point bulges far from the line between the arm's ends.
        // (Measured as a bulge rather than path length, so hand jitter does not count against it,
        // while curves such as U or the end of a C do.)
        double slack = 3 * scale;
        return MaxBulge(seg, 0, k) <= s.LetterVMaxBulge * l1 + slack &&
               MaxBulge(seg, k, seg.Count - 1) <= s.LetterVMaxBulge * l2 + slack;
    }

    private static List<Sample> Map(List<Sample> seg, Func<Sample, Sample> f) => seg.Select(f).ToList();

    /// <summary>
    /// Plays a continuous run of cursor positions (no button held) through the same rule the app uses:
    /// each time the cursor rests for PauseMs, the last few seconds of motion are judged.
    /// Returns the time of each rest and what was judged there (None included).
    /// </summary>
    public static List<(long T, GestureKind Kind)> Replay(IReadOnlyList<Sample> pts, GestureSettings s, double scale, int keepMs = 3000)
    {
        var result = new List<(long, GestureKind)>();
        var buf = new List<Sample>();
        void Judge()
        {
            if (buf.Count == 0) return;
            long last = buf[^1].T;
            int from = 0;
            while (from < buf.Count && last - buf[from].T > keepMs) from++;
            var seg = buf.GetRange(from, buf.Count - from);
            result.Add((last + s.PauseMs, Classify(seg, s, scale)));
            buf.Clear();
        }
        foreach (var p in pts)
        {
            if (buf.Count > 0 && p.T - buf[^1].T >= s.PauseMs) Judge();
            buf.Add(p);
        }
        Judge();
        return result;
    }

    private const double XLengthFactor = 1.5;

    /// <summary>
    /// The letter X in one stroke: ＼ down to the right, straight up, then ／ down to the left
    /// (or the mirror image: ／, up, ＼). The two slanted lines must cross.
    /// </summary>
    private static bool IsLetterX(List<Sample> seg, GestureSettings s, double scale)
    {
        if (seg.Count < 10) return false;
        long dur = seg[^1].T - seg[0].T;
        if (dur < s.LetterMinMs || dur > s.LetterMaxMs * XLengthFactor) return false;

        int minX = seg.Min(p => p.X), maxX = seg.Max(p => p.X);
        int minY = seg.Min(p => p.Y), maxY = seg.Max(p => p.Y);
        double size = Math.Max(maxX - minX, maxY - minY);
        if (size < s.LetterMinSizePx * scale || size > s.LetterMaxSizePx * scale) return false;

        // Reduce the stroke to its corners; an X in one stroke has exactly three straight lines.
        var pts = Smooth(seg);
        var corners = Simplify(pts, Math.Max(6 * scale, 0.12 * size));
        if (corners.Count != 4) return false;
        var (p0, p1, p2, p3) = (corners[0], corners[1], corners[2], corners[3]);

        static double Heading((double X, double Y) a, (double X, double Y) b) =>
            Math.Atan2(b.Y - a.Y, b.X - a.X) * 180 / Math.PI;
        static double Len((double X, double Y) a, (double X, double Y) b) =>
            Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));

        double h1 = Heading(p0, p1), h2 = Heading(p1, p2), h3 = Heading(p2, p3);
        double l1 = Len(p0, p1), l2 = Len(p1, p2), l3 = Len(p2, p3);

        // Middle line goes up (screen Y grows downwards, so up is about -90 degrees).
        if (h2 < -125 || h2 > -55) return false;

        // Slanted lines: ＼ then ／, or ／ then ＼, both going down.
        bool forward = h1 is >= 15 and <= 80 && h3 is >= 100 and <= 165;
        bool mirror = h1 is >= 100 and <= 165 && h3 is >= 15 and <= 80;
        if (!forward && !mirror) return false;

        if (Math.Max(l1, l3) / Math.Min(l1, l3) > s.LetterVArmRatio) return false;
        if (l2 < 0.4 * Math.Min(l1, l3)) return false;

        return Crosses(p0, p1, p2, p3);
    }

    private static bool Crosses((double X, double Y) a, (double X, double Y) b, (double X, double Y) c, (double X, double Y) d)
    {
        static double Cross((double X, double Y) o, (double X, double Y) p, (double X, double Y) q) =>
            (p.X - o.X) * (q.Y - o.Y) - (p.Y - o.Y) * (q.X - o.X);
        double d1 = Cross(c, d, a), d2 = Cross(c, d, b), d3 = Cross(a, b, c), d4 = Cross(a, b, d);
        return d1 * d2 < 0 && d3 * d4 < 0;
    }

    /// <summary>5-sample moving average, so pixel jitter does not look like corners or turning.</summary>
    private static List<(double X, double Y)> Smooth(List<Sample> seg)
    {
        var sm = new List<(double X, double Y)>(seg.Count);
        for (int i = 0; i < seg.Count; i++)
        {
            int from = Math.Max(0, i - 2), to = Math.Min(seg.Count - 1, i + 2);
            double sx = 0, sy = 0;
            for (int j = from; j <= to; j++) { sx += seg[j].X; sy += seg[j].Y; }
            int n = to - from + 1;
            sm.Add((sx / n, sy / n));
        }
        return sm;
    }

    /// <summary>Keeps only the corners of a path (Ramer–Douglas–Peucker), within the given tolerance.</summary>
    private static List<(double X, double Y)> Simplify(List<(double X, double Y)> pts, double tolerance)
    {
        var keep = new bool[pts.Count];
        keep[0] = keep[^1] = true;
        var stack = new Stack<(int, int)>();
        stack.Push((0, pts.Count - 1));
        while (stack.Count > 0)
        {
            var (a, b) = stack.Pop();
            double ax = pts[a].X, ay = pts[a].Y, dx = pts[b].X - ax, dy = pts[b].Y - ay;
            double len = Math.Sqrt(dx * dx + dy * dy);
            int far = -1;
            double max = 0;
            for (int i = a + 1; i < b; i++)
            {
                double dist = len < 1e-6
                    ? Math.Sqrt((pts[i].X - ax) * (pts[i].X - ax) + (pts[i].Y - ay) * (pts[i].Y - ay))
                    : Math.Abs((pts[i].X - ax) * dy - (pts[i].Y - ay) * dx) / len;
                if (dist > max) { max = dist; far = i; }
            }
            if (far >= 0 && max > tolerance)
            {
                keep[far] = true;
                stack.Push((a, far));
                stack.Push((far, b));
            }
        }
        var result = new List<(double X, double Y)>();
        for (int i = 0; i < pts.Count; i++) if (keep[i]) result.Add(pts[i]);
        return result;
    }

    /// <summary>
    /// The letter D in one stroke: straight down, then a round bowl out to the right and back up
    /// (counter-clockwise on screen) into the upper half. It need not close.
    /// </summary>
    private static bool IsLetterD(List<Sample> seg, GestureSettings s, double scale)
    {
        if (seg.Count < 8) return false;
        long dur = seg[^1].T - seg[0].T;
        if (dur < s.LetterMinMs || dur > s.LetterMaxMs) return false;

        // The stem ends at the lowest point.
        int k = 0;
        for (int i = 1; i < seg.Count; i++) if (seg[i].Y > seg[k].Y) k = i;
        if (k < 3 || k > seg.Count - 4) return false;

        var a = seg[0];
        var b = seg[k];
        double dx1 = b.X - a.X, dy1 = b.Y - a.Y;
        double stem = Math.Sqrt(dx1 * dx1 + dy1 * dy1);
        if (stem < s.LetterMinSizePx * scale || stem > s.LetterMaxSizePx * scale) return false;
        // Stem roughly straight down (within about 35 degrees of vertical) and straight.
        if (dy1 < 0.8 * stem) return false;
        if (MaxBulge(seg, 0, k) > s.LetterVMaxBulge * stem + 3 * scale) return false;

        // Bowl: turns counter-clockwise on screen by about half a turn.
        var bowl = seg.GetRange(k, seg.Count - k);
        var (net, total, rs) = Turning(bowl, scale);
        if (rs.Count < 4 || total <= 0) return false;
        if (net > -110 || net < -300) return false;
        if (-net / total < s.CircleConsistency) return false;

        // Bulges out to the right by a fair share of the height, not a thin hook or a huge loop.
        double left = Math.Min(a.X, b.X);
        double right = bowl.Max(p => p.X);
        double width = right - left;
        if (width < 0.3 * stem || width > 1.6 * stem) return false;

        // Ends back up in the upper half, to the left of the bowl's far side.
        var e = seg[^1];
        if (e.Y > b.Y - 0.5 * dy1) return false;
        return e.X < right - 0.3 * width;
    }

    private static double MaxBulge(List<Sample> seg, int from, int to)
    {
        double ax = seg[from].X, ay = seg[from].Y, bx = seg[to].X, by = seg[to].Y;
        double dx = bx - ax, dy = by - ay;
        double len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 1e-6) return 0;
        double max = 0;
        for (int i = from; i <= to; i++)
        {
            double d = Math.Abs((seg[i].X - ax) * dy - (seg[i].Y - ay) * dx) / len;
            if (d > max) max = d;
        }
        return max;
    }

    /// <summary>Resamples by distance and adds up how much the path turns. Sharp turn-backs are left out of the net.</summary>
    private static (double Net, double Total, List<(double X, double Y)> Points) Turning(List<Sample> seg, double scale)
    {
        // Smooth first so pixel jitter is not counted as turning.
        var sm = Smooth(seg);

        double step = Math.Max(6, 10 * scale);
        var rs = new List<(double X, double Y)> { sm[0] };
        foreach (var p in sm)
        {
            var last = rs[^1];
            double dx = p.X - last.X, dy = p.Y - last.Y;
            if (dx * dx + dy * dy >= step * step) rs.Add(p);
        }

        double net = 0, total = 0;
        double prev = double.NaN;
        for (int i = 1; i < rs.Count; i++)
        {
            double hd = Math.Atan2(rs[i].Y - rs[i - 1].Y, rs[i].X - rs[i - 1].X) * 180 / Math.PI;
            if (!double.IsNaN(prev))
            {
                double turn = hd - prev;
                while (turn > 180) turn -= 360;
                while (turn < -180) turn += 360;
                total += Math.Abs(turn);
                if (Math.Abs(turn) < 120) net += turn;
            }
            prev = hd;
        }
        return (net, total, rs);
    }

    private static List<Sample> Tail(IReadOnlyList<Sample> pts, long from)
    {
        int i = pts.Count - 1;
        while (i > 0 && pts[i - 1].T >= from) i--;
        var list = new List<Sample>(pts.Count - i);
        for (; i < pts.Count; i++) list.Add(pts[i]);
        return list;
    }

    private static bool HasScribbleRhythm(List<Sample> seg, GestureSettings s, double scale)
    {
        var d = new ScribbleDetector(s.Scribble, scale);
        foreach (var p in seg)
            if (d.Feed(p.X, p.Y, p.T)) return true;
        return false;
    }

    private static GestureKind ShakeOrScribble(List<Sample> seg, GestureSettings s)
    {
        double mx = seg.Average(p => p.X), my = seg.Average(p => p.Y);
        double cxx = 0, cyy = 0, cxy = 0;
        foreach (var p in seg)
        {
            double dx = p.X - mx, dy = p.Y - my;
            cxx += dx * dx;
            cyy += dy * dy;
            cxy += dx * dy;
        }
        double half = (cxx + cyy) / 2;
        double root = Math.Sqrt((cxx - cyy) * (cxx - cyy) / 4 + cxy * cxy);
        double l1 = half + root, l2 = half - root;
        if (l1 <= 0) return GestureKind.None;

        if (l2 / l1 >= s.ShakeFlatness) return GestureKind.Scribble;

        // Main direction in screen terms (Y grows downwards): 0 = horizontal,
        // +45 = ＼, -45 = ／, ±90 = vertical.
        double deg = 0.5 * Math.Atan2(2 * cxy, cxx - cyy) * 180 / Math.PI;
        if (!s.UseDiagonalShakes)
            return Math.Abs(deg) < 45 ? GestureKind.ShakeHorizontal : GestureKind.ShakeVertical;

        double a = Math.Abs(deg);
        if (a < 22.5) return GestureKind.ShakeHorizontal;
        if (a > 67.5) return GestureKind.ShakeVertical;
        return deg > 0 ? GestureKind.ShakeBackslash : GestureKind.ShakeSlash;
    }

    private static GestureKind CircleOf(List<Sample> seg, GestureSettings s, double scale)
    {
        if (seg.Count < 8) return GestureKind.None;

        int minX = seg.Min(p => p.X), maxX = seg.Max(p => p.X);
        int minY = seg.Min(p => p.Y), maxY = seg.Max(p => p.Y);
        double minSize = s.CircleMinSizePx * scale;
        if (maxX - minX < minSize || maxY - minY < minSize) return GestureKind.None;

        // Resample by distance so that speed does not matter, then add up the turning.
        // Sharp turn-backs (shakes, zigzags) have no direction of rotation, so they stay out of the net.
        var (net, total, rs) = Turning(seg, scale);
        if (rs.Count < 6) return GestureKind.None;

        if (Math.Abs(net) < s.CircleMinDegrees || total <= 0) return GestureKind.None;
        if (Math.Abs(net) / total < s.CircleConsistency) return GestureKind.None;

        // Screen Y grows downwards, so a positive turn is clockwise as seen on screen.
        return net > 0 ? GestureKind.CircleClockwise : GestureKind.CircleCounterClockwise;
    }
}
