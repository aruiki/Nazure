// Checks the gesture classifier on synthetic motion, and can replay recorded mouse logs.
//   dotnet run                      -> synthetic cases
//   dotnet run -- replay <csv> ...  -> count gestures found in recorded data (columns: time_ms,x,y[,buttonsDown])

using Nazure;

// settings from an older version get the letters added since, without changing what was chosen
if (args.Length >= 2 && args[0] == "upgrade")
{
    var c = AppConfig.Load(args[1]);
    foreach (var k in new[] { "letterS", "letterA", "letterC" })
        Console.WriteLine($"{k}: {(c.Actions.TryGetValue(k, out var g) ? g.Label : "(なし)")}");
    Console.WriteLine($"defaultsVersion {c.DefaultsVersion}");
    return 0;
}
if (args.Length >= 2 && args[0] == "replay")
{
    return Replay(args.Skip(1));
}
if (args.Length >= 3 && args[0] == "parity")
{
    return Parity.Run(args[1], args[2]);
}
if (args.Length >= 2 && args[0] == "sequences")
{
    // pieces of real motion with the direction sequence tools/make_sequences.py gave them
    int same = 0, all = 0;
    foreach (var line in File.ReadLines(args[1]))
    {
        using var doc = System.Text.Json.JsonDocument.Parse(line);
        var r = doc.RootElement;
        var t = r.GetProperty("t").EnumerateArray().Select(v => v.GetInt64()).ToArray();
        var x = r.GetProperty("x").EnumerateArray().Select(v => v.GetInt32()).ToArray();
        var y = r.GetProperty("y").EnumerateArray().Select(v => v.GetInt32()).ToArray();
        var pts = t.Select((v, i) => new Sample(v, x[i], y[i])).ToList();
        var (seq, _) = CustomShapes.Directions(pts);
        all++;
        if (seq == r.GetProperty("seq").GetString()) same++;
        else if (all - same <= 5) Console.WriteLine($"違う: C# {seq} / Python {r.GetProperty("seq").GetString()}");
    }
    Console.WriteLine($"方向の並び: {same}/{all} が一致");
    return same == all ? 0 : 1;
}
if (args.Length >= 2 && args[0] == "eval")
{
    return Eval.Run(args[1]);
}

var settings = new GestureSettings();
var failures = 0;

void Check(string name, GestureKind expected, List<Sample> path)
{
    var got = GestureClassifier.Classify(path, settings);
    bool ok = got == expected;
    if (!ok) failures++;
    Console.WriteLine($"{(ok ? "OK  " : "FAIL")} {name}: {got}（期待 {expected}）");
}

// Builds a path through the given points, each segment taking `ms` (sampled every 8 ms, eased like a hand).
List<Sample> Poly(IEnumerable<(double x, double y)> pts, int ms, int pauseMs = 0)
{
    long t = 1000;
    var list = new List<Sample>();
    (double x, double y)? prev = null;
    foreach (var p in pts)
    {
        if (prev is { } a)
        {
            int steps = Math.Max(1, ms / 8);
            for (int i = 1; i <= steps; i++)
            {
                double e = 0.5 - 0.5 * Math.Cos(Math.PI * i / steps);
                t += 8;
                list.Add(new Sample(t, (int)(a.x + (p.x - a.x) * e), (int)(a.y + (p.y - a.y) * e)));
            }
            t += pauseMs;
        }
        else
        {
            list.Add(new Sample(t, (int)p.x, (int)p.y));
        }
        prev = p;
    }
    return list;
}

// Circle sampled along its rim; dir = +1 clockwise on screen, -1 counter-clockwise.
List<Sample> Circle(double cx, double cy, double r, double turns, int msPerTurn, int dir, double wobble = 0, int seed = 3)
{
    var rng = new Random(seed);
    var list = new List<Sample>();
    long t = 1000;
    int n = (int)(turns * msPerTurn / 8);
    for (int i = 0; i <= n; i++)
    {
        double a = dir * 2 * Math.PI * turns * i / n;
        // smooth lopsidedness like a real hand, plus a pixel or two of jitter
        double rr = r * (1 + wobble * Math.Sin(a * 1.6 + 0.7));
        double jx = wobble > 0 ? rng.Next(-2, 3) : 0, jy = wobble > 0 ? rng.Next(-2, 3) : 0;
        list.Add(new Sample(t, (int)(cx + rr * Math.Cos(a) * 1.3 + jx), (int)(cy + rr * Math.Sin(a) + jy)));
        t += 8;
    }
    return list;
}

List<Sample> Concat(List<Sample> a, List<Sample> b)
{
    long shift = a[^1].T + 8 - b[0].T;
    return a.Concat(b.Select(s => s with { T = s.T + shift })).ToList();
}

var rng = new Random(1);

// --- gestures ---
Check("横にブルブル", GestureKind.ShakeHorizontal,
    Poly(Enumerable.Range(0, 10).Select(i => (500.0 + (i % 2 == 0 ? 0 : 90), 400.0 + rng.Next(-6, 6))), 100));
Check("少し斜めの横ブルブル（20 度）", GestureKind.ShakeHorizontal,
    Poly(Enumerable.Range(0, 10).Select(i => (500.0 + (i % 2 == 0 ? 0 : 90), 400.0 + (i % 2 == 0 ? 0 : 30))), 100));
Check("ゆったり横ブルブル（1 振り 160ms）", GestureKind.ShakeHorizontal,
    Poly(Enumerable.Range(0, 9).Select(i => (500.0 + (i % 2 == 0 ? 0 : 100), 400.0 + rng.Next(-6, 6))), 160));
Check("縦にブルブル", GestureKind.ShakeVertical,
    Poly(Enumerable.Range(0, 10).Select(i => (500.0 + rng.Next(-6, 6), 400.0 + (i % 2 == 0 ? 0 : 80))), 100));
Check("ぐしゃぐしゃ", GestureKind.Scribble,
    Poly(Enumerable.Range(0, 12).Select(_ => (500.0 + rng.Next(-60, 60), 400.0 + rng.Next(-60, 60))), 90));
Check("ぐしゃぐしゃ（別の手つき）", GestureKind.Scribble,
    Poly(Enumerable.Range(0, 14).Select(i => (500.0 + (i % 2 == 0 ? -50 : 50) + rng.Next(-20, 20), 400.0 + rng.Next(-50, 50))), 70));
Check("時計回り 2 周", GestureKind.CircleClockwise, Circle(500, 400, 60, 2, 450, +1));
Check("反時計回り 2 周", GestureKind.CircleCounterClockwise, Circle(500, 400, 60, 2, 450, -1));
Check("反時計回り 2 周（いびつ、速い）", GestureKind.CircleCounterClockwise, Circle(500, 400, 45, 2.1, 300, -1, wobble: 0.4));
Check("時計回り 2 周（ゆっくり大きめ）", GestureKind.CircleClockwise, Circle(500, 400, 120, 2, 800, +1));
Check("移動してから横ブルブル", GestureKind.ShakeHorizontal,
    Concat(Poly(new[] { (100.0, 100.0), (500.0, 400.0) }, 300),
           Poly(Enumerable.Range(0, 10).Select(i => (500.0 + (i % 2 == 0 ? 0 : 90), 400.0)), 100)));
Check("移動してから反時計回り", GestureKind.CircleCounterClockwise,
    Concat(Poly(new[] { (900.0, 100.0), (560.0, 400.0) }, 300), Circle(500, 400, 60, 2, 450, -1)));

// Arc in screen coordinates. Angles in degrees with Y down: 0 = right, -90 = top, 90 = bottom.
// Going from a larger to a smaller angle is counter-clockwise on screen.
List<Sample> ArcPath(double cx, double cy, double rx, double ry, double fromDeg, double toDeg, int ms, double wobble = 0, int seed = 9)
{
    var r = new Random(seed);
    var list = new List<Sample>();
    long t = 1000;
    int n = Math.Max(2, ms / 8);
    for (int i = 0; i <= n; i++)
    {
        double f = 0.5 - 0.5 * Math.Cos(Math.PI * i / n);
        double a = (fromDeg + (toDeg - fromDeg) * f) * Math.PI / 180;
        double k = 1 + wobble * Math.Sin(a * 2.3 + 0.4);
        double jx = wobble > 0 ? r.Next(-2, 3) : 0, jy = wobble > 0 ? r.Next(-2, 3) : 0;
        list.Add(new Sample(t, (int)(cx + rx * k * Math.Cos(a) + jx), (int)(cy + ry * k * Math.Sin(a) + jy)));
        t += 8;
    }
    return list;
}

// C: starts top-right, goes over the top, down the left side, ends bottom-right.
Check("C（きれい、270 度）", GestureKind.LetterC, ArcPath(500, 400, 50, 50, -45, -315, 500));
Check("C（浅め、220 度）", GestureKind.LetterC, ArcPath(500, 400, 50, 50, -70, -290, 450));
Check("C（深め、320 度）", GestureKind.LetterC, ArcPath(500, 400, 50, 50, -20, -340, 550));
Check("C（小さい、半径 20）", GestureKind.LetterC, ArcPath(500, 400, 20, 22, -45, -315, 350));
Check("C（大きい、半径 120）", GestureKind.LetterC, ArcPath(500, 400, 120, 120, -45, -315, 900));
Check("C（縦長でいびつ）", GestureKind.LetterC, ArcPath(500, 400, 35, 60, -45, -315, 500, wobble: 0.15));
Check("C（速い、0.25 秒）", GestureKind.LetterC, ArcPath(500, 400, 45, 45, -45, -315, 250));
Check("移動からそのまま C", GestureKind.LetterC,
    Concat(Poly(new[] { (900.0, 100.0), (535.0, 365.0) }, 300), ArcPath(500, 400, 50, 50, -45, -315, 500)));

// V: two strokes with a corner, each eased (the hand slows at the corner).
// halfAngle = degrees each arm leans from vertical.
List<Sample> VPath(double x, double y, double arm1, double arm2, double halfAngle, int ms, int jitter = 0, int seed = 11)
{
    double r = halfAngle * Math.PI / 180;
    var bottom = (x + arm1 * Math.Sin(r), y + arm1 * Math.Cos(r));
    var top = (bottom.Item1 + arm2 * Math.Sin(r), bottom.Item2 - arm2 * Math.Cos(r));
    var p = Poly(new[] { (x, y), bottom, top }, ms / 2);
    if (jitter == 0) return p;
    var rr = new Random(seed);
    return p.Select(q => q with { X = q.X + rr.Next(-jitter, jitter + 1), Y = q.Y + rr.Next(-jitter, jitter + 1) }).ToList();
}

Check("V（きれい、腕 30 度）", GestureKind.LetterV, VPath(500, 400, 80, 80, 30, 450));
Check("V（細い、腕 15 度）", GestureKind.LetterV, VPath(500, 400, 80, 80, 15, 450));
Check("V（広い、腕 50 度）", GestureKind.LetterV, VPath(500, 400, 70, 70, 50, 450));
Check("V（左右の長さ違い 1.7 倍）", GestureKind.LetterV, VPath(500, 400, 60, 100, 28, 450));
Check("V（小さい、腕 30）", GestureKind.LetterV, VPath(500, 400, 32, 32, 28, 300));
Check("V（速い、0.25 秒）", GestureKind.LetterV, VPath(500, 400, 70, 70, 25, 250));
Check("V（手ぶれあり）", GestureKind.LetterV, VPath(500, 400, 80, 80, 25, 450, jitter: 3));
Check("V の前に少しだけ揺れ", GestureKind.LetterV,
    Concat(Poly(new[] { (497.0, 402.0), (500.0, 400.0) }, 60), VPath(500, 400, 80, 80, 28, 450)));
// V is only taken when it starts from rest:
Check("移動から止まらずに V（取らない）", GestureKind.None,
    Concat(Poly(new[] { (100.0, 600.0), (500.0, 400.0) }, 300), VPath(500, 400, 80, 80, 28, 450)));
Check("弧を描いて下がり、斜め右上へ戻る", GestureKind.None,
    Concat(Concat(Poly(new[] { (500.0, 400.0), (700.0, 400.0) }, 60), Circle(500, 400, 200, 0.6, 1500, -1).Skip(1).ToList()),
           Poly(new[] { (338.0, 517.0), (500.0, 400.0) }, 60)));

// ＜ and ＞: drawn top to bottom. halfAngle = how far each arm leans from horizontal.
List<Sample> Chevron(double x, double y, double arm1, double arm2, double halfAngle, bool left, int ms, int jitter = 0)
{
    double r = halfAngle * Math.PI / 180;
    double dir = left ? -1 : 1;
    var corner = (x + dir * arm1 * Math.Cos(r), y + arm1 * Math.Sin(r));
    var end = (corner.Item1 - dir * arm2 * Math.Cos(r), corner.Item2 + arm2 * Math.Sin(r));
    var p = Poly(new[] { (x, y), corner, end }, ms / 2);
    if (jitter == 0) return p;
    var rr = new Random(17);
    return p.Select(q => q with { X = q.X + rr.Next(-jitter, jitter + 1), Y = q.Y + rr.Next(-jitter, jitter + 1) }).ToList();
}

Check("＜（きれい）", GestureKind.ChevronLeft, Chevron(560, 360, 80, 80, 30, true, 450));
Check("＜（細い）", GestureKind.ChevronLeft, Chevron(560, 360, 80, 80, 15, true, 450));
Check("＜（広い）", GestureKind.ChevronLeft, Chevron(560, 360, 70, 70, 50, true, 450));
Check("＜（手ぶれ、長さ違い）", GestureKind.ChevronLeft, Chevron(560, 360, 60, 95, 30, true, 400, jitter: 3));
Check("＞（きれい）", GestureKind.ChevronRight, Chevron(440, 360, 80, 80, 30, false, 450));
Check("＞（細い、速い）", GestureKind.ChevronRight, Chevron(440, 360, 70, 70, 18, false, 250));
Check("＞（手ぶれ、長さ違い）", GestureKind.ChevronRight, Chevron(440, 360, 95, 60, 30, false, 400, jitter: 3));

// D: straight down, then a bowl out to the right and back up (counter-clockwise on screen).
List<Sample> DPath(double x, double top, double h, double bowlW, double endFrac, int ms, double lean = 0, int jitter = 0)
{
    var list = Poly(new[] { (x, top), (x + lean, top + h) }, ms * 2 / 5);
    long t = list[^1].T;
    double cx = x + lean, cy = top + h / 2, ry = h / 2; // bowl starts where the stem ends
    int n = ms * 3 / 5 / 8;
    // bowl from the bottom (90 deg) round the right (0) to the top (-90), and a little past if endFrac > 1
    double end = 90 - 180 * endFrac;
    for (int i = 1; i <= n; i++)
    {
        double f = 0.5 - 0.5 * Math.Cos(Math.PI * i / n);
        double a = (90 + (end - 90) * f) * Math.PI / 180;
        t += 8;
        list.Add(new Sample(t, (int)(cx + bowlW * Math.Cos(a)), (int)(cy + ry * Math.Sin(a))));
    }
    if (jitter == 0) return list;
    var rr = new Random(23);
    return list.Select(q => q with { X = q.X + rr.Next(-jitter, jitter + 1), Y = q.Y + rr.Next(-jitter, jitter + 1) }).ToList();
}

Check("D（きれい）", GestureKind.LetterD, DPath(480, 340, 100, 60, 1.0, 600));
Check("D（閉じきらない）", GestureKind.LetterD, DPath(480, 340, 100, 60, 0.8, 550));
Check("D（ふくらみ大きい）", GestureKind.LetterD, DPath(480, 340, 90, 95, 1.0, 650));
Check("D（ふくらみ小さい）", GestureKind.LetterD, DPath(480, 340, 100, 38, 1.0, 550));
Check("D（縦線が少し傾く）", GestureKind.LetterD, DPath(480, 340, 100, 60, 1.0, 600, lean: 25));
Check("D（小さい、速い）", GestureKind.LetterD, DPath(480, 340, 45, 28, 1.0, 320));
Check("D（手ぶれ）", GestureKind.LetterD, DPath(480, 340, 100, 60, 1.0, 600, jitter: 3));

// X in one stroke: top-left -> bottom-right, straight up, -> bottom-left (or mirrored).
List<Sample> XPath(double x, double y, double w, double h, int ms, bool mirror = false, double upLean = 0, int jitter = 0)
{
    (double, double)[] pts = mirror
        ? new[] { (x + w, y), (x, y + h), (x + upLean, y), (x + w, y + h) }
        : new[] { (x, y), (x + w, y + h), (x + w + upLean, y), (x, y + h) };
    var p = Poly(pts, ms / 3);
    if (jitter == 0) return p;
    var rr = new Random(29);
    return p.Select(q => q with { X = q.X + rr.Next(-jitter, jitter + 1), Y = q.Y + rr.Next(-jitter, jitter + 1) }).ToList();
}

Check("X（きれい）", GestureKind.LetterX, XPath(450, 350, 90, 90, 750));
Check("X（縦長）", GestureKind.LetterX, XPath(450, 350, 60, 110, 750));
Check("X（横長）", GestureKind.LetterX, XPath(450, 350, 120, 75, 750));
Check("X（上へ戻る線が斜め）", GestureKind.LetterX, XPath(450, 350, 90, 90, 750, upLean: -25));
Check("X（逆向きに書く）", GestureKind.LetterX, XPath(450, 350, 90, 90, 750, mirror: true));
Check("X（速い、0.45 秒）", GestureKind.LetterX, XPath(450, 350, 70, 70, 450));
Check("X（ゆっくり、1.8 秒）", GestureKind.LetterX, XPath(450, 350, 90, 90, 1800));
Check("X（手ぶれ）", GestureKind.LetterX, XPath(450, 350, 90, 90, 750, jitter: 3));

// --- ordinary use: nothing should happen ---
Check("Z の字", GestureKind.None, Poly(new[] { (450.0, 350.0), (540.0, 350.0), (450.0, 440.0), (540.0, 440.0) }, 250));
Check("N の字", GestureKind.None, Poly(new[] { (450.0, 440.0), (450.0, 350.0), (540.0, 440.0), (540.0, 350.0) }, 250));
Check("右下、上、右下（交差しない）", GestureKind.None, Poly(new[] { (450.0, 350.0), (500.0, 440.0), (505.0, 350.0), (560.0, 440.0) }, 250));
Check("左へ行き過ぎて右へ戻す", GestureKind.None, Poly(new[] { (700.0, 400.0), (400.0, 410.0), (440.0, 408.0) }, 250));
Check("右へ行き過ぎて左へ戻す", GestureKind.None, Poly(new[] { (300.0, 400.0), (600.0, 395.0), (560.0, 398.0) }, 250));
Check("下へ、それから右へ（L の字）", GestureKind.None, Poly(new[] { (480.0, 300.0), (482.0, 420.0), (580.0, 421.0) }, 250));
Check("下へ、それから丸く右下へ", GestureKind.None,
    Concat(Poly(new[] { (480.0, 300.0), (480.0, 400.0) }, 200), ArcPath(540, 400, 60, 60, 180, 90, 300)));
Check("下へ行き過ぎて上へ戻す", GestureKind.None, Poly(new[] { (500.0, 200.0), (520.0, 460.0), (518.0, 420.0) }, 250));
Check("下へ動かしてそのまま上へ戻す", GestureKind.None, Poly(new[] { (500.0, 300.0), (505.0, 420.0), (500.0, 300.0) }, 250));
Check("逆さの V（Λ）", GestureKind.None, Poly(new[] { (500.0, 400.0), (540.0, 320.0), (580.0, 400.0) }, 250));
Check("右下へ、それから右へ", GestureKind.None, Poly(new[] { (500.0, 300.0), (580.0, 400.0), (720.0, 395.0) }, 250));
Check("大きく下がって大きく上がる（腕 400）", GestureKind.None, Poly(new[] { (300.0, 100.0), (450.0, 480.0), (600.0, 100.0) }, 400));
Check("曲がりながら移動（90 度）", GestureKind.None, ArcPath(300, 600, 400, 400, 0, -90, 600));
Check("半円で回り込む（180 度、大きい）", GestureKind.None, ArcPath(600, 400, 250, 250, 90, -90, 800));
Check("右が開いた半円（小さい、170 度）", GestureKind.None, ArcPath(500, 400, 50, 50, -85, -255, 400));
Check("U の字（上が開く）", GestureKind.None, ArcPath(500, 400, 50, 50, 180, 0, 500));
Check("逆向きの C（時計回り）", GestureKind.None, ArcPath(500, 400, 50, 50, -315, -45, 500));
Check("左が開く Ↄ", GestureKind.None, ArcPath(500, 400, 50, 50, -135, 135, 500));
Check("反時計回りを 1.4 周でやめる", GestureKind.None, Circle(500, 400, 60, 1.4, 450, -1));
Check("反時計回りを 1.2 周でやめる", GestureKind.None, Circle(500, 400, 60, 1.2, 450, -1));
Check("ほぼ一周の輪（端がくっつく）", GestureKind.None, ArcPath(500, 400, 50, 50, -10, -360, 600));
Check("まっすぐ長く移動", GestureKind.None, Poly(new[] { (100.0, 100.0), (1200.0, 700.0) }, 400));
Check("行き過ぎて直す", GestureKind.None,
    Poly(new[] { (200.0, 300.0), (520.0, 500.0), (495.0, 490.0), (500.0, 492.0) }, 220, pauseMs: 60));
Check("手の小さな震え", GestureKind.None,
    Poly(Enumerable.Range(0, 40).Select(_ => (500.0 + rng.Next(-10, 10), 400.0 + rng.Next(-10, 10))), 30));
Check("ゆっくり左右", GestureKind.None,
    Poly(Enumerable.Range(0, 8).Select(i => (500.0 + (i % 2 == 0 ? 0 : 200), 400.0)), 500));
Check("円を 1 周だけ", GestureKind.None, Circle(500, 400, 100, 1, 700, +1));
Check("大きく弧を描いて移動", GestureKind.None, Circle(600, 500, 300, 0.6, 1500, -1));

// --- shortcut names written in different ways must match ---
foreach (var (written, expected) in new[]
{
    ("Ctrl+C", "Ctrl+C"), ("ctrl + c", "Ctrl+C"), ("Control+C", "Ctrl+C"), ("Del", "Delete"),
    ("Delete", "Delete"), ("Shift+Ctrl+Z", "Ctrl+Shift+Z"), ("alt+left", "Alt+Left"),
})
{
    var got = ShortcutNames.Normalize(written);
    bool ok = got == expected;
    if (!ok) failures++;
    Console.WriteLine($"{(ok ? "OK  " : "FAIL")} キーの名前「{written}」→「{got}」");
}

Console.WriteLine(failures == 0 ? "\nすべて期待どおり" : $"\n{failures} 件が期待と違う");
return failures == 0 ? 0 : 1;

static int Replay(IEnumerable<string> files)
{
    var s = new GestureSettings();
    var counts = new Dictionary<GestureKind, int>();
    long totalMs = 0;
    foreach (var file in files)
    {
        var buf = new List<Sample>();
        long first = -1, last = 0;
        void Flush()
        {
            if (buf.Count == 0) return;
            var k = GestureClassifier.Classify(buf, s);
            if (k != GestureKind.None) counts[k] = counts.GetValueOrDefault(k) + 1;
            buf.Clear();
        }
        foreach (var line in File.ReadLines(file))
        {
            var parts = line.Split(',');
            if (parts.Length < 3 || !long.TryParse(parts[0], out var t)) continue;
            if (!int.TryParse(parts[1], out var x) || !int.TryParse(parts[2], out var y)) continue;
            if (first < 0) first = t;
            last = t;
            if (parts.Length >= 4 && parts[3].Trim() is not ("" or "0")) { buf.Clear(); continue; }
            if (buf.Count > 0 && t - buf[^1].T >= s.PauseMs) Flush();
            buf.Add(new Sample(t, x, y));
            while (buf.Count > 0 && t - buf[0].T > 3000) buf.RemoveAt(0);
        }
        Flush();
        if (first >= 0) totalMs += last - first;
    }
    double hours = totalMs / 3_600_000.0;
    int total = counts.Values.Sum();
    Console.WriteLine($"記録 {hours:F1} 時間で {total} 回反応（1 時間あたり {(hours > 0 ? total / hours : 0):F2} 回）");
    foreach (var (k, n) in counts) Console.WriteLine($"  {k}: {n}");
    return 0;
}
