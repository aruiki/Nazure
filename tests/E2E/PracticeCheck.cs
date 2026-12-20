using System.Runtime.InteropServices;

/// <summary>
/// With Gushagusha started as "Gushagusha.exe --practice", draws in the practice window:
/// a C while C is asked (should be a hit), then a V while C is still asked (a miss, confirmed with the button).
/// Saves a screenshot of the window. Usage: E2E.exe practice &lt;result.txt&gt; &lt;screenshot.png&gt;
/// </summary>
internal static class PracticeCheck
{
    public static int Run(string[] args)
    {
        timeBeginPeriod(1);
        var log = new List<string>();
        string resultPath = args[0];
        string shotPath = args[1];

        var h = FindWindow(null, "ぐしゃぐしゃ 練習");
        if (h == IntPtr.Zero)
        {
            File.WriteAllText(resultPath, "FAIL 練習画面が見つからない");
            return 1;
        }
        SetForegroundWindow(h);
        GetWindowRect(h, out var r);
        // the grey area is roughly the left-middle of the window
        var c = new Point(r.Left + (r.Right - r.Left - 230) / 2, r.Top + (r.Bottom - r.Top) / 2);

        // 1. a C (hit)
        Thread.Sleep(400);
        Input.Path(Ease(new Point(c.X + 35, c.Y - 35), new Point(c.X + 35, c.Y - 35), 8));
        Thread.Sleep(250);
        var pts = new List<Point>();
        int n = 500 / 8;
        for (int i = 1; i <= n; i++)
        {
            double f = 0.5 - 0.5 * Math.Cos(Math.PI * i / n);
            double a = (-45 - 270 * f) * Math.PI / 180;
            pts.Add(new Point(c.X + (int)(50 * Math.Cos(a)), c.Y + (int)(50 * Math.Sin(a))));
        }
        Input.Path(pts);
        Thread.Sleep(300);
        Input.Click();
        Thread.Sleep(400);
        Capture(r, shotPath.Replace(".png", "-hit.png"));

        // 2. a V while C is asked (miss)
        var top1 = new Point(c.X - 40, c.Y - 50);
        Input.Path(Ease(pts[^1], top1, 150));
        Thread.Sleep(250);
        var v = new List<Point>(Ease(top1, new Point(c.X, c.Y + 40), 220));
        v.AddRange(Ease(new Point(c.X, c.Y + 40), new Point(c.X + 40, c.Y - 50), 220));
        Input.Path(v);
        Thread.Sleep(300);
        Input.Click();
        Thread.Sleep(400);
        Capture(r, shotPath);
        // 3. a scribble thrown away with a right-click
        Input.Path(Ease(new Point(c.X + 40, c.Y - 50), new Point(c.X - 60, c.Y + 30), 300));
        Thread.Sleep(200);
        Input.RightClick();
        Thread.Sleep(400);
        log.Add("描いた: C → 左クリック、V → 左クリック（どちらも札は C）、線 → 右クリックで捨てる");
        File.WriteAllLines(resultPath, log);
        return 0;
    }

    private static IEnumerable<Point> Ease(Point a, Point b, int ms)
    {
        int steps = Math.Max(1, ms / 8);
        for (int i = 1; i <= steps; i++)
        {
            double f = 0.5 - 0.5 * Math.Cos(Math.PI * i / steps);
            yield return new Point((int)(a.X + (b.X - a.X) * f), (int)(a.Y + (b.Y - a.Y) * f));
        }
    }

    private static void Capture(RECT r, string path)
    {
        using var bmp = new Bitmap(r.Right - r.Left, r.Bottom - r.Top);
        using (var g = Graphics.FromImage(bmp))
        {
            IntPtr dst = g.GetHdc();
            IntPtr src = GetDC(IntPtr.Zero);
            BitBlt(dst, 0, 0, bmp.Width, bmp.Height, src, r.Left, r.Top, 0x00CC0020 | 0x40000000);
            ReleaseDC(IntPtr.Zero, src);
            g.ReleaseHdc(dst);
        }
        bmp.Save(path);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string? cls, string? title);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr hdc, int x, int y, int w, int h, IntPtr src, int sx, int sy, int rop);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint ms);
}
