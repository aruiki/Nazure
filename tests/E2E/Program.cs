// End-to-end check: with Gushagusha running, this moves the real cursor over its own text box,
// makes each gesture, and checks that copy / delete / paste / undo / redo really happened.
// Usage: E2E.exe <result.txt> [toast-screenshot.png]

using System.Runtime.InteropServices;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "practice") return PracticeCheck.Run(args.Skip(1).ToArray());

        string resultPath = args.Length > 0 ? args[0] : "e2e-result.txt";
        string? shotPath = args.Length > 1 ? args[1] : null;
        const string original = "こんにちは世界";

        ApplicationConfiguration.Initialize();
        var form = new Form
        {
            Text = "ぐしゃぐしゃ 動作テスト",
            StartPosition = FormStartPosition.Manual,
            Location = new Point(300, 200),
            Size = new Size(900, 600),
            TopMost = true,
        };
        // Sleep(8) must really be ~8 ms, or every motion plays at half speed.
        timeBeginPeriod(1);
        // Rich text box: the plain text box has no Ctrl+Y redo.
        var box = new RichTextBox
        {
            Dock = DockStyle.Fill, Font = new Font("Yu Gothic UI", 20), Text = original,
            ImeMode = ImeMode.Disable, // typed test letters must not stay in Japanese input
        };
        form.Controls.Add(box);

        var log = new List<string>();
        int failures = 0;
        void Check(string name, bool ok, string detail)
        {
            if (!ok) failures++;
            log.Add($"{(ok ? "OK  " : "FAIL")} {name}: {detail}");
        }

        form.Shown += (_, _) => Task.Run(() =>
        {
            try
            {
                Thread.Sleep(600);
                var c = (Point)form.Invoke(() => box.PointToScreen(new Point(box.Width / 2, box.Height / 2)));
                Input.MoveTo(c.X, c.Y);
                Thread.Sleep(100);
                Input.Click();
                Thread.Sleep(200);
                Input.Combo(0x11, 0x41); // Ctrl+A
                Thread.Sleep(200);
                form.Invoke(Clipboard.Clear);
                // the rich text box adds a paragraph break to copied text; ignore line breaks when comparing
                string Text() => ((string)form.Invoke(() => box.Text)).Replace("\r", "").Replace("\n", "");
                string Clip() => (string)form.Invoke(() => Clipboard.ContainsText() ? Clipboard.GetText() : "");
                log.Add($"     準備: 手前の窓={(GetForegroundWindow() == (IntPtr)form.Invoke(() => form.Handle) ? "試験の窓" : "別の窓")} 選択={(int)form.Invoke(() => box.SelectionLength)} 文字");

                // 0. ordinary movement: travel, overshoot and correct, a wide arc, small jitter
                Input.Glide(c, new Point(c.X + 300, c.Y + 150), 300);
                Thread.Sleep(250);
                Input.Glide(new Point(c.X + 300, c.Y + 150), new Point(c.X - 280, c.Y - 120), 350);
                Input.Glide(new Point(c.X - 280, c.Y - 120), new Point(c.X - 250, c.Y - 110), 120);
                Thread.Sleep(250);
                Input.Path(Arc(c, 200, 0.6, 900, -1));
                Thread.Sleep(250);
                var rng = new Random(5);
                for (int i = 0; i < 20; i++) Input.MoveTo(c.X + rng.Next(-8, 8), c.Y + rng.Next(-8, 8));
                Input.Glide(new Point(c.X, c.Y), c, 50);
                Thread.Sleep(400);
                Check("普通の動きでは何も起きない", Text() == original && Clip() == "" && !Visible("GushaToast"),
                    $"文字「{Text()}」 クリップボード「{Clip()}」 知らせ={Visible("GushaToast")}");

                void SetClip(string v) => form.Invoke(() => Clipboard.SetText(v));
                void SelectAll() { Input.Combo(0x11, 0x41); Thread.Sleep(150); }

                // 1. letter C -> copy (glides straight into the C without stopping first)
                Input.Path(LetterC(c));
                Thread.Sleep(280);
                bool toast = Visible("GushaToast");
                if (shotPath != null) Capture(c, shotPath);
                Thread.Sleep(300);
                Check("C を描く → コピー", Clip().TrimEnd('\r', '\n') == original && toast, $"クリップボード「{Clip()}」 知らせ={toast}");
                Thread.Sleep(800);

                // 2. letter D -> delete
                DrawLetterD(c);
                Thread.Sleep(500);
                Check("D を描く → 削除", Text() == "", $"文字「{Text()}」");
                Thread.Sleep(600);

                // 3. letter V -> paste
                SetClip("Vで貼った");
                DrawLetterV(c);
                Thread.Sleep(500);
                Check("V を描く → 貼り付け", Text() == "Vで貼った", $"文字「{Text()}」");
                Thread.Sleep(600);

                // 4. horizontal shake -> copy
                SelectAll();
                form.Invoke(Clipboard.Clear);
                Input.Path(Shake(c, 90, 0, 10, 100));
                Thread.Sleep(500);
                Check("横にブルブル → コピー", Clip().TrimEnd('\r', '\n') == "Vで貼った", $"クリップボード「{Clip()}」");
                Thread.Sleep(600);

                // 5. vertical shake -> paste (replaces the selection)
                SelectAll();
                SetClip(original);
                Input.Path(Shake(c, 0, 80, 10, 100));
                Thread.Sleep(500);
                Check("縦にブルブル → 貼り付け", Text() == original, $"文字「{Text()}」");
                Thread.Sleep(600);

                // 6. letter X -> cut
                SelectAll();
                form.Invoke(Clipboard.Clear);
                DrawLetterX(c);
                Thread.Sleep(500);
                Check("X を描く → 切り取り", Text() == "" && Clip().TrimEnd('\r', '\n') == original, $"文字「{Text()}」 クリップボード「{Clip()}」");
                Thread.Sleep(600);
                SetClip(original);
                Input.Combo(0x11, 0x56); // Ctrl+V: put the text back for the next steps
                Thread.Sleep(300);

                // 7. scribble no longer does anything (delete moved to D)
                SelectAll();
                Input.Path(Scribble(c));
                Thread.Sleep(500);
                Check("ぐしゃぐしゃでは何も起きない", Text() == original, $"文字「{Text()}」");
                Thread.Sleep(600);

                // 8. type one letter, then ＜ -> undo, ＞ -> redo
                Input.Combo(0x11, 0x23); // Ctrl+End
                Thread.Sleep(100);
                Input.Tap(0x58); // "x"
                Thread.Sleep(200);
                var typedFirst = Text();
                DrawChevron(c, left: true);
                Thread.Sleep(500);
                var undoneFirst = Text();
                Check("＜ を描く → 元に戻す", typedFirst == original + "x" && undoneFirst == original, $"打った後「{typedFirst}」→「{undoneFirst}」");
                Thread.Sleep(600);
                DrawChevron(c, left: false);
                Thread.Sleep(500);
                Check("＞ を描く → やり直し", Text() == original + "x", $"文字「{Text()}」");
                Thread.Sleep(600);

                // 9. circles still work: counter-clockwise twice -> undo, clockwise -> redo
                var typed = Text();
                Input.Path(Circle(c, 60, 2, 450, -1));
                Thread.Sleep(500);
                var undone = Text();
                Check("反時計回り 2 周 → 元に戻す", typed == original + "x" && undone == original, $"打った後「{typed}」→「{undone}」");
                Thread.Sleep(600);

                // 5. clockwise twice -> redo
                Input.Path(Circle(c, 60, 2, 450, +1));
                Thread.Sleep(500);
                Check("時計回り 2 周 → やり直し", Text() == original + "x", $"文字「{Text()}」");

                Thread.Sleep(1200);
                Check("知らせは自然に消える", !Visible("GushaToast"), $"表示中={Visible("GushaToast")}");
            }
            catch (Exception ex)
            {
                failures++;
                log.Add("FAIL 例外: " + ex);
            }
            finally
            {
                log.Add(failures == 0 ? "すべて期待どおり" : $"{failures} 件が期待と違う");
                File.WriteAllLines(resultPath, log);
                form.Invoke(form.Close);
            }
        });

        Application.Run(form);
        return failures == 0 ? 0 : 1;
    }

    // Each gesture starts and ends at the centre point c; points are 8 ms apart.
    private static List<Point> Shake(Point c, int ax, int ay, int strokes, int msPerStroke)
    {
        var pts = new List<Point>();
        var from = c;
        for (int i = 0; i < strokes; i++)
        {
            var to = i % 2 == 0 ? new Point(c.X + ax / 2, c.Y + ay / 2) : new Point(c.X - ax / 2, c.Y - ay / 2);
            pts.AddRange(Ease(from, to, msPerStroke));
            from = to;
        }
        pts.AddRange(Ease(from, c, 60));
        return pts;
    }

    /// <summary>C about 100 px tall: top-right, over the top, down the left, ends bottom-right. Comes in from the right without stopping.</summary>
    private static List<Point> LetterC(Point c)
    {
        const int r = 50;
        var startPt = new Point(c.X + (int)(r * Math.Cos(-Math.PI / 4)), c.Y + (int)(r * Math.Sin(-Math.PI / 4)));
        var pts = new List<Point>(Ease(c, new Point(c.X + 160, c.Y - 120), 150));
        pts.AddRange(Ease(pts[^1], startPt, 200));
        int n = 500 / 8;
        for (int i = 1; i <= n; i++)
        {
            double f = 0.5 - 0.5 * Math.Cos(Math.PI * i / n);
            double a = (-45 - 270 * f) * Math.PI / 180;
            pts.Add(new Point(c.X + (int)(r * Math.Cos(a)), c.Y + (int)(r * Math.Sin(a))));
        }
        return pts;
    }

    /// <summary>V about 90 px tall: glides to its top-left corner, rests briefly as a hand would, then draws.</summary>
    private static void DrawLetterV(Point c)
    {
        var top1 = new Point(c.X - 40, c.Y - 50);
        var bottom = new Point(c.X, c.Y + 40);
        var top2 = new Point(c.X + 40, c.Y - 50);
        Input.Path(Ease(c, top1, 120));
        Thread.Sleep(200);
        var pts = new List<Point>(Ease(top1, bottom, 220));
        pts.AddRange(Ease(bottom, top2, 220));
        Input.Path(pts);
    }

    /// <summary>Glides to a start point, rests briefly as a hand would before writing, then draws the points.</summary>
    private static void RestThenDraw(Point from, Point start, List<Point> letter)
    {
        Input.Path(Ease(from, start, 120));
        Thread.Sleep(200);
        Input.Path(letter);
    }

    /// <summary>D about 100 px tall: straight down, then a bowl out to the right and back up.</summary>
    private static void DrawLetterD(Point c)
    {
        var top = new Point(c.X - 30, c.Y - 50);
        var bottom = new Point(c.X - 30, c.Y + 50);
        var pts = new List<Point>(Ease(top, bottom, 240));
        int n = 360 / 8;
        for (int i = 1; i <= n; i++)
        {
            double f = 0.5 - 0.5 * Math.Cos(Math.PI * i / n);
            double a = (90 - 180 * f) * Math.PI / 180;
            pts.Add(new Point(c.X - 30 + (int)(60 * Math.Cos(a)), c.Y + (int)(50 * Math.Sin(a))));
        }
        RestThenDraw(c, top, pts);
    }

    /// <summary>X about 90 px: ＼, straight up, ／.</summary>
    private static void DrawLetterX(Point c)
    {
        var tl = new Point(c.X - 45, c.Y - 45);
        var br = new Point(c.X + 45, c.Y + 45);
        var tr = new Point(c.X + 45, c.Y - 45);
        var bl = new Point(c.X - 45, c.Y + 45);
        var pts = new List<Point>(Ease(tl, br, 240));
        pts.AddRange(Ease(br, tr, 200));
        pts.AddRange(Ease(tr, bl, 240));
        RestThenDraw(c, tl, pts);
    }

    /// <summary>＜ or ＞ about 90 px tall, drawn top to bottom.</summary>
    private static void DrawChevron(Point c, bool left)
    {
        int d = left ? -1 : 1;
        var top = new Point(c.X - d * 40, c.Y - 45);
        var corner = new Point(c.X + d * 40, c.Y);
        var bottom = new Point(c.X - d * 40, c.Y + 45);
        var pts = new List<Point>(Ease(top, corner, 220));
        pts.AddRange(Ease(corner, bottom, 220));
        RestThenDraw(c, top, pts);
    }

    private static List<Point> Scribble(Point c)
    {
        var rng = new Random(7);
        var pts = new List<Point>();
        var from = c;
        for (int i = 0; i < 12; i++)
        {
            var to = new Point(c.X + rng.Next(-60, 60), c.Y + rng.Next(-60, 60));
            pts.AddRange(Ease(from, to, 80));
            from = to;
        }
        pts.AddRange(Ease(from, c, 60));
        return pts;
    }

    /// <summary>dir +1 = clockwise on screen, -1 = counter-clockwise.</summary>
    private static List<Point> Circle(Point c, int r, double turns, int msPerTurn, int dir) => Arc(c, r, turns, (int)(turns * msPerTurn), dir);

    private static List<Point> Arc(Point c, int r, double turns, int ms, int dir)
    {
        var pts = new List<Point>();
        pts.AddRange(Ease(c, new Point(c.X + r, c.Y), 60));
        int n = ms / 8;
        for (int i = 1; i <= n; i++)
        {
            double a = dir * 2 * Math.PI * turns * i / n;
            pts.Add(new Point(c.X + (int)(r * Math.Cos(a)), c.Y + (int)(r * Math.Sin(a))));
        }
        pts.AddRange(Ease(pts[^1], c, 60));
        return pts;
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

    private static void Capture(Point c, string path)
    {
        // The label sits below-right of the pointer.
        var rect = new Rectangle(c.X - 40, c.Y - 40, 300, 160);
        using var bmp = new Bitmap(rect.Width, rect.Height);
        using (var g = Graphics.FromImage(bmp))
        {
            IntPtr dst = g.GetHdc();
            IntPtr src = GetDC(IntPtr.Zero);
            BitBlt(dst, 0, 0, bmp.Width, bmp.Height, src, rect.X, rect.Y, 0x00CC0020 | 0x40000000); // SRCCOPY | CAPTUREBLT
            ReleaseDC(IntPtr.Zero, src);
            g.ReleaseHdc(dst);
        }
        bmp.Save(path);
    }

    private static bool Visible(string title)
    {
        var h = FindWindow(null, title);
        return h != IntPtr.Zero && IsWindowVisible(h);
    }

    [DllImport("gdi32.dll")]
    private static extern bool BitBlt(IntPtr hdc, int x, int y, int w, int h, IntPtr src, int sx, int sy, int rop);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr h);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr h, IntPtr dc);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? cls, string? title);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr h);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("winmm.dll")]
    private static extern uint timeBeginPeriod(uint ms);
}

internal static class Input
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr extra; }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT { public ushort vk, scan; public uint flags, time; public IntPtr extra; }

    [StructLayout(LayoutKind.Explicit)]
    private struct U { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT { public uint type; public U u; }

    [DllImport("user32.dll")] private static extern uint SendInput(uint n, INPUT[] i, int size);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int i);

    public static void MoveTo(int x, int y)
    {
        int vx = GetSystemMetrics(76), vy = GetSystemMetrics(77), vw = GetSystemMetrics(78), vh = GetSystemMetrics(79);
        var mi = new MOUSEINPUT
        {
            dx = (int)Math.Round((x - vx) * 65535.0 / (vw - 1)),
            dy = (int)Math.Round((y - vy) * 65535.0 / (vh - 1)),
            dwFlags = 0x0001 | 0x8000 | 0x4000, // MOVE | ABSOLUTE | VIRTUALDESK
        };
        Send(new INPUT { type = 0, u = new U { mi = mi } });
    }

    public static void Path(IEnumerable<Point> pts)
    {
        foreach (var p in pts)
        {
            MoveTo(p.X, p.Y);
            Thread.Sleep(8);
        }
    }

    public static void Glide(Point a, Point b, int ms)
    {
        int steps = Math.Max(1, ms / 8);
        for (int i = 1; i <= steps; i++)
        {
            double f = 0.5 - 0.5 * Math.Cos(Math.PI * i / steps);
            MoveTo((int)(a.X + (b.X - a.X) * f), (int)(a.Y + (b.Y - a.Y) * f));
            Thread.Sleep(8);
        }
    }

    public static void Click()
    {
        Send(new INPUT { type = 0, u = new U { mi = new MOUSEINPUT { dwFlags = 0x0002 } } });
        Send(new INPUT { type = 0, u = new U { mi = new MOUSEINPUT { dwFlags = 0x0004 } } });
    }

    public static void RightClick()
    {
        Send(new INPUT { type = 0, u = new U { mi = new MOUSEINPUT { dwFlags = 0x0008 } } });
        Send(new INPUT { type = 0, u = new U { mi = new MOUSEINPUT { dwFlags = 0x0010 } } });
    }

    public static void Combo(ushort mod, ushort key)
    {
        Send(Key(mod, false), Key(key, false), Key(key, true), Key(mod, true));
    }

    public static void Tap(ushort key) => Send(Key(key, false), Key(key, true));

    private static INPUT Key(ushort vk, bool up) =>
        new() { type = 1, u = new U { ki = new KEYBDINPUT { vk = vk, flags = up ? 2u : 0u } } };

    private static void Send(params INPUT[] inputs) => SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
}
