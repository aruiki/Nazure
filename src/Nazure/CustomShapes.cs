using System.Text.Json;

namespace Nazure;

/// <summary>A shape the person drew and named: told apart by the order of the directions it moves in.</summary>
public sealed class CustomShape
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "";

    /// <summary>The direction sequences seen while registering ("0246": right, down, left, up).</summary>
    public List<string> Sequences { get; set; } = [];

    /// <summary>The smallest drawing while registering (px at 100%): much smaller motion is not it.</summary>
    public double MinSide { get; set; }

    /// <summary>One drawing while registering, in a unit square, to show the shape.</summary>
    public List<float[]> Picture { get; set; } = [];

    /// <summary>Key of its action in AppConfig.Actions and in each app's own settings.</summary>
    public string Key => "custom-" + Id;
}

/// <summary>
/// Spots the person's own shapes. Each time the cursor rests, the motion since the hand last
/// stopped is turned into a sequence of 8 directions; if it is one a shape was registered with,
/// that shape runs. Same steps as tools/make_sequences.py, which counted how often each sequence
/// comes up in ordinary mouse use (everyday-sequences.json).
/// </summary>
internal static class CustomShapes
{
    public const int StillMs = 250;
    public const int KeepMs = 3000;
    private const int N = 32;
    private const double MinShare = 0.15;
    private const double MinSide = 20;

    /// <summary>Arrows for showing a sequence, by direction (0 = right, 2 = down, 4 = left, 6 = up).</summary>
    public const string Arrows = "→↘↓↙←↖↑↗";

    public static string Show(string seq) => string.Concat(seq.Select(c => Arrows[c - '0']));

    /// <summary>
    /// The motion since the hand last stopped (a still moment of StillMs, or the start of the history if
    /// that began with a stop), at most KeepMs back; null if the hand has not stopped in that time.
    /// </summary>
    public static List<Sample>? Piece(IReadOnlyList<Sample> history, bool startsAtStop)
    {
        if (history.Count < 6) return null;
        long end = history[^1].T;
        int a = -1;
        for (int i = history.Count - 1; i >= 1; i--)
        {
            if (end - history[i].T > KeepMs) break;
            if (history[i].T - history[i - 1].T >= StillMs)
            {
                a = i;
                break;
            }
        }
        if (a < 0)
        {
            if (!startsAtStop || end - history[0].T > KeepMs) return null;
            a = 0;
        }
        if (history.Count - a < 6) return null;
        return history.Skip(a).ToList();
    }

    /// <summary>The direction sequence of a piece ("" if it is too small), and its larger side in px.</summary>
    public static (string Seq, double Side) Directions(IReadOnlyList<Sample> p, double scale = 1.0)
    {
        double minX = p.Min(s => s.X), maxX = p.Max(s => s.X), minY = p.Min(s => s.Y), maxY = p.Max(s => s.Y);
        double side = Math.Max(maxX - minX, maxY - minY) / scale;
        if (side < MinSide) return ("", side);
        var cum = new double[p.Count];
        for (int i = 1; i < p.Count; i++)
            cum[i] = cum[i - 1] + Math.Sqrt(Math.Pow(p[i].X - p[i - 1].X, 2) + Math.Pow(p[i].Y - p[i - 1].Y, 2));
        var px = new double[N];
        var py = new double[N];
        int j = 1;
        for (int k = 0; k < N; k++)
        {
            double d = cum[^1] * k / (N - 1);
            while (j < p.Count - 1 && cum[j] < d) j++;
            double seg = cum[j] - cum[j - 1];
            double f = seg > 0 ? Math.Clamp((d - cum[j - 1]) / seg, 0, 1) : 0;
            px[k] = p[j - 1].X + (p[j].X - p[j - 1].X) * f;
            py[k] = p[j - 1].Y + (p[j].Y - p[j - 1].Y) * f;
        }
        var runs = new List<(int Dir, double Len)>();
        for (int i = 0; i < N - 1; i++)
        {
            double dx = px[i + 1] - px[i], dy = py[i + 1] - py[i];
            int dir = (int)Math.Round(Math.Atan2(dy, dx) / (Math.PI / 4), MidpointRounding.ToEven);
            dir = ((dir % 8) + 8) % 8;
            double len = Math.Sqrt(dx * dx + dy * dy);
            if (runs.Count > 0 && runs[^1].Dir == dir) runs[^1] = (dir, runs[^1].Len + len);
            else runs.Add((dir, len));
        }
        double total = runs.Sum(r => r.Len);
        var outSeq = new List<int>();
        foreach (var (dir, len) in runs)
            if (len >= MinShare * total && (outSeq.Count == 0 || outSeq[^1] != dir))
                outSeq.Add(dir);
        return (string.Concat(outSeq), side);
    }

    /// <summary>The registered shape this piece is, or null.</summary>
    public static CustomShape? Match(IReadOnlyList<Sample> piece, IReadOnlyList<CustomShape> shapes, double scale)
    {
        if (shapes.Count == 0) return null;
        var (seq, side) = Directions(piece, scale);
        if (seq.Length < 2) return null;
        return shapes.FirstOrDefault(s => side >= s.MinSide * 0.5 && s.Sequences.Contains(seq));
    }

    /// <summary>A drawing in a unit square, for the picture of a shape.</summary>
    public static List<float[]> Normalise(IReadOnlyList<Sample> p)
    {
        double minX = p.Min(s => s.X), maxX = p.Max(s => s.X), minY = p.Min(s => s.Y), maxY = p.Max(s => s.Y);
        double side = Math.Max(1, Math.Max(maxX - minX, maxY - minY));
        double ox = (minX + maxX) / 2, oy = (minY + maxY) / 2;
        int step = Math.Max(1, p.Count / 64);
        var list = new List<float[]>();
        for (int i = 0; i < p.Count; i += step)
            list.Add([(float)Math.Round(0.5 + (p[i].X - ox) / side * 0.84, 3), (float)Math.Round(0.5 + (p[i].Y - oy) / side * 0.84, 3)]);
        var last = p[^1];
        list.Add([(float)Math.Round(0.5 + (last.X - ox) / side * 0.84, 3), (float)Math.Round(0.5 + (last.Y - oy) / side * 0.84, 3)]);
        return list;
    }

    // ------------------------------------------------------------------ ordinary use

    private static (double Hours, Dictionary<string, int> Counts)? _everyday;

    /// <summary>How many times an hour ordinary mouse use draws this sequence between two stops.</summary>
    public static double EverydayPerHour(string seq)
    {
        var e = Everyday();
        if (e is not { } ev || ev.Hours <= 0) return 0;
        return ev.Counts.TryGetValue(seq, out var n) ? n / ev.Hours : 0;
    }

    public static bool HaveEverydayData => Everyday() != null;

    private static (double Hours, Dictionary<string, int> Counts)? Everyday()
    {
        if (_everyday != null) return _everyday;
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "everyday-sequences.json");
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var counts = doc.RootElement.GetProperty("counts").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetInt32());
            _everyday = (doc.RootElement.GetProperty("hours").GetDouble(), counts);
        }
        catch
        {
            _everyday = null;
        }
        return _everyday;
    }
}
