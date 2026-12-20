using System.Text.Json;
using Gushagusha;

/// <summary>
/// Scores the current rules on motion recorded by the app (data/raw-*.jsonl, see MotionRecorder):
///  - practice attempts: does the motion between two clicks make the app do what was asked?
///  - ordinary use: how often would an action run, per hour of use
///  - reported mistakes: would the current rules still act on them?
/// The motion is played through the same rest-and-judge rule as the app (GestureClassifier.Replay).
/// Usage: dotnet run -- eval &lt;data folder&gt;
/// </summary>
internal static class Eval
{
    public sealed record Attempt(string Label, long Start, long End, double Scale);
    public sealed record Mark(string Type, long T, string Rule, double Scale);

    /// <summary>One recording session: moves and buttons in time order, plus its marks.</summary>
    public sealed class Session
    {
        public DateTime Time;
        public string Kind = "continuous";
        public readonly List<(long T, string Keys)> Keys = new();
        public double Scale = 1;
        public readonly List<Sample> Moves = new();
        public readonly List<(long T, bool Down)> Buttons = new();
        public readonly List<Attempt> Attempts = new();
        public readonly List<(long Start, long End)> Discards = new();
        public readonly List<Mark> Marks = new();
    }

    public static List<Session> Load(string dir)
    {
        var sessions = new List<Session>();
        Session? cur = null;
        foreach (var file in Directory.GetFiles(dir, "raw-*.jsonl").Order())
        {
            foreach (var line in File.ReadLines(file))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                using var doc = JsonDocument.Parse(line);
                var r = doc.RootElement;
                string type = r.GetProperty("type").GetString() ?? "";
                if (type == "session")
                {
                    cur = new Session
                    {
                        Time = r.GetProperty("time").GetDateTime(),
                        Scale = r.GetProperty("scale").GetDouble(),
                        Kind = r.TryGetProperty("kind", out var k) ? k.GetString() ?? "continuous" : "continuous",
                    };
                    sessions.Add(cur);
                    continue;
                }
                if (cur == null) continue;
                switch (type)
                {
                    case "pts":
                        long t0 = r.GetProperty("t0").GetInt64();
                        foreach (var p in r.GetProperty("pts").EnumerateArray())
                            cur.Moves.Add(new Sample(t0 + p[0].GetInt64(), p[1].GetInt32(), p[2].GetInt32()));
                        break;
                    case "btn":
                        cur.Buttons.Add((r.GetProperty("t").GetInt64(), r.GetProperty("down").GetBoolean()));
                        break;
                    case "attempt":
                        cur.Attempts.Add(new Attempt(r.GetProperty("label").GetString()!, r.GetProperty("start").GetInt64(),
                            r.GetProperty("end").GetInt64(), r.GetProperty("scale").GetDouble()));
                        break;
                    case "discard":
                        cur.Discards.Add((r.GetProperty("start").GetInt64(), r.GetProperty("end").GetInt64()));
                        break;
                    case "key":
                        cur.Keys.Add((r.GetProperty("t").GetInt64(), r.GetProperty("keys").GetString() ?? ""));
                        break;
                    case "judge" or "wrong":
                        cur.Marks.Add(new Mark(type, r.GetProperty("t").GetInt64(), r.GetProperty("rule").GetString() ?? "",
                            r.TryGetProperty("scale", out var sc) ? sc.GetDouble() : cur.Scale));
                        break;
                }
            }
        }
        return sessions;
    }

    /// <summary>
    /// The moves the app would have watched: moves while a button is held are dropped, and every
    /// button press or release cuts the motion (the app forgets what came before a click).
    /// </summary>
    public static List<List<Sample>> Unclicked(Session s, long from = long.MinValue, long to = long.MaxValue)
    {
        var runs = new List<List<Sample>>();
        var run = new List<Sample>();
        int bi = 0, held = 0;
        foreach (var m in s.Moves)
        {
            if (m.T < from || m.T > to) continue;
            while (bi < s.Buttons.Count && s.Buttons[bi].T <= m.T)
            {
                held = Math.Max(0, held + (s.Buttons[bi].Down ? 1 : -1));
                if (run.Count > 0) { runs.Add(run); run = new List<Sample>(); }
                bi++;
            }
            if (held == 0) run.Add(m);
        }
        if (run.Count > 0) runs.Add(run);
        return runs;
    }

    public static int Run(string dir)
    {
        var sessions = Load(dir);
        var settings = new GestureSettings();
        var mapped = new AppConfig().Actions.Keys.ToHashSet();
        List<string> Fires(List<List<Sample>> runs, double scale) => runs
            .SelectMany(r => GestureClassifier.Replay(r, settings, scale))
            .Select(j => AppConfig.KeyOf(j.Kind)).Where(mapped.Contains).ToList();

        int nAttempts = sessions.Sum(s => s.Attempts.Count);
        Console.WriteLine($"記録 {sessions.Count} 回分、動き {sessions.Sum(s => s.Moves.Count)} 点、練習 {nAttempts} 回、捨てた練習 {sessions.Sum(s => s.Discards.Count)} 回、間違いの報告 {sessions.Sum(s => s.Marks.Count(m => m.Type == "wrong"))} 件");

        // --- practice attempts ---
        if (nAttempts > 0)
        {
            Console.WriteLine("\n■ 練習（描こうとした形ごと。○ = 最後に動いた操作が正しい、余計 = その前に別の操作も動いた）");
            var rows = sessions.SelectMany(s => s.Attempts.Select(a => (a, fires: Fires(Unclicked(s, a.Start, a.End), a.Scale))));
            int hitAll = 0, all = 0;
            foreach (var g in rows.GroupBy(x => x.a.Label).OrderBy(g => g.Key))
            {
                int n = g.Count();
                int hit = g.Count(x => x.fires.Count > 0 && x.fires[^1] == g.Key);
                int extra = g.Count(x => x.fires.Count > 1 || (x.fires.Count == 1 && x.fires[0] != g.Key));
                var wrong = g.Where(x => x.fires.Count == 0 || x.fires[^1] != g.Key)
                    .GroupBy(x => x.fires.Count == 0 ? "なし" : x.fires[^1]).OrderByDescending(x => x.Count())
                    .Select(x => $"{x.Key} {x.Count()}");
                Console.WriteLine($"  {g.Key,-24} ○ {hit,3}/{n,-3} ({100.0 * hit / n,5:F1}%)  余計 {extra,2}  外れ: {string.Join(", ", wrong)}");
                hitAll += hit;
                all += n;
            }
            Console.WriteLine($"  合計 ○ {hitAll}/{all} ({100.0 * hitAll / all:F1}%)");
        }

        // --- ordinary use: sessions without practice attempts ---
        var daily = sessions.Where(s => s.Kind == "continuous" && s.Attempts.Count == 0 && s.Discards.Count == 0 && s.Moves.Count > 0).ToList();
        if (daily.Count > 0)
        {
            double hours = 0;
            var fires = new List<string>();
            foreach (var s in daily)
            {
                for (int i = 1; i < s.Moves.Count; i++)
                {
                    long gap = s.Moves[i].T - s.Moves[i - 1].T;
                    if (gap <= 5 * 60_000) hours += gap / 3_600_000.0;
                }
                fires.AddRange(Fires(Unclicked(s), s.Scale));
            }
            Console.WriteLine($"\n■ 普段の動き（使用 {hours:F2} 時間）");
            Console.WriteLine($"  今の判定で操作が動く回数: {fires.Count} 回（1 時間あたり {(hours > 0 ? fires.Count / hours : 0):F2} 回）");
            foreach (var g in fires.GroupBy(x => x).OrderByDescending(g => g.Count()))
                Console.WriteLine($"    {g.Key}: {g.Count()}");
            Console.WriteLine("  ※ わざと描いたものも含みます。誤作動は「間違いの報告」で区別します。");
        }

        // --- real use: gestures that ran and shortcuts typed by hand ---
        var fired = sessions.Where(s => s.Attempts.Count == 0)
            .SelectMany(s => s.Marks.Where(m => m.Type == "judge").Select(m => (s, m))).ToList();
        var typed = sessions.SelectMany(s => s.Keys.Select(k => (s, k))).ToList();
        if (fired.Count > 0 || typed.Count > 0)
        {
            Console.WriteLine("\n■ 本番で使った場面");
            foreach (var g in fired.GroupBy(x => x.m.Rule).OrderByDescending(g => g.Count()))
            {
                // Ctrl+Z typed by hand within 5 s hints that the gesture was not wanted
                int undone = g.Count(x => x.s.Keys.Any(k => k.Keys == "Ctrl+Z" && k.T > x.m.T && k.T - x.m.T < 5000));
                int wrong = g.Count(x => x.s.Marks.Any(w => w.Type == "wrong" && w.T == x.m.T));
                Console.WriteLine($"  ジェスチャー {g.Key}: {g.Count()} 回（間違いの報告 {wrong}、5 秒以内に手で Ctrl+Z {undone}）");
            }
            foreach (var g in typed.GroupBy(x => x.k.Keys).OrderByDescending(g => g.Count()))
                Console.WriteLine($"  キーボードで {g.Key}: {g.Count()} 回");
        }

        // --- reported mistakes: replay the few seconds before each and see if the rules still act at that rest ---
        var wrongs = sessions.SelectMany(s => s.Marks.Where(m => m.Type == "wrong").Select(m => (s, m))).ToList();
        if (wrongs.Count > 0)
        {
            Console.WriteLine("\n■ 間違いの報告");
            foreach (var g in wrongs.GroupBy(x => x.m.Rule).OrderByDescending(g => g.Count()))
            {
                int still = g.Count(x => Unclicked(x.s, x.m.T - 5000, x.m.T)
                    .SelectMany(r => GestureClassifier.Replay(r, settings, x.m.Scale))
                    .Any(j => mapped.Contains(AppConfig.KeyOf(j.Kind))));
                Console.WriteLine($"  {g.Key}: {g.Count()} 件（今の判定でもまだ動く: {still} 件）");
            }
        }
        return 0;
    }
}
