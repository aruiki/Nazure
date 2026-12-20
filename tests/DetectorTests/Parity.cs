using System.Text.Json;
using Gushagusha;

/// <summary>
/// Checks that the C# letter model computes what the Python training code computes.
/// Usage: dotnet run -- parity &lt;model.json&gt; &lt;cases.json from tools/parity_cases.py&gt;
/// </summary>
internal static class Parity
{
    public static int Run(string modelPath, string casesPath)
    {
        var model = LetterModel.Load(modelPath);
        using var doc = JsonDocument.Parse(File.ReadAllText(casesPath));
        int n = 0, bad = 0;
        double worstF = 0, worstP = 0;
        foreach (var c in doc.RootElement.EnumerateArray())
        {
            var pts = c.GetProperty("pts").EnumerateArray()
                .Select(p => new Sample(p[0].GetInt64(), p[1].GetInt32(), p[2].GetInt32())).ToList();
            var feats = model.Windows(pts, 1.0).ToList();
            var want = c.GetProperty("features").EnumerateArray().ToList();
            var wantP = c.GetProperty("probs").EnumerateArray().ToList();
            if (feats.Count != want.Count)
            {
                Console.WriteLine($"FAIL case {n}: {feats.Count} windows, Python had {want.Count}");
                bad++; n++;
                continue;
            }
            for (int w = 0; w < feats.Count; w++)
            {
                var wf = want[w].EnumerateArray().Select(v => v.GetDouble()).ToArray();
                for (int i = 0; i < wf.Length; i++) worstF = Math.Max(worstF, Math.Abs(wf[i] - feats[w][i]));
                var p = model.Forward(feats[w]);
                var wp = wantP[w].EnumerateArray().Select(v => v.GetDouble()).ToArray();
                for (int i = 0; i < wp.Length; i++) worstP = Math.Max(worstP, Math.Abs(wp[i] - p[i]));
            }
            var (kind, conf) = model.Detect(pts, 1.0);
            string decision = kind == GestureKind.None ? "none" : AppConfig.KeyOf(kind);
            if (decision != c.GetProperty("decision").GetString())
            {
                Console.WriteLine($"FAIL case {n}: C# says {decision} ({conf:F4}), Python {c.GetProperty("decision").GetString()} ({c.GetProperty("confidence").GetDouble():F4})");
                bad++;
            }
            n++;
        }
        Console.WriteLine($"{n} cases, {bad} differ; largest difference: features {worstF:E2}, probabilities {worstP:E2}");
        return bad == 0 && worstP < 1e-3 ? 0 : 1;
    }
}
