using System.Text.Json;

namespace Gushagusha;

/// <summary>
/// The learned letter spotter (trained by tools/train.py; this must compute exactly what
/// tools/gesture_ml.py computes). At a rest, it tries every start point on a 50 ms grid from
/// 0.3 s to 2.5 s back, turns each window into 84 numbers, runs a small neural network, and
/// fires the most confident letter if it passes the threshold.
/// </summary>
public sealed class LetterModel
{
    private sealed class Layer
    {
        public required double[][] W; // [out][in]
        public required double[] B;
    }

    private readonly Layer[] _layers;
    private readonly double[] _mean, _std;
    private readonly GestureKind[] _classes;
    private readonly int _gridMs, _minBackMs, _maxBackMs, _nShape, _nSpeed;
    private readonly bool _pickMax; // most confident window wins, instead of the longest confident one

    public double Threshold { get; set; }

    /// <summary>Per-letter thresholds from the model file ("thresholds"), else <see cref="Threshold"/>.</summary>
    private readonly Dictionary<GestureKind, double> _thresholds = new();

    public double ThresholdFor(GestureKind kind) => _thresholds.TryGetValue(kind, out var t) ? t : Threshold;

    private LetterModel(JsonElement r)
    {
        _classes = r.GetProperty("classes").EnumerateArray()
            .Select(c => c.GetString() == "none" ? GestureKind.None : Enum.Parse<GestureKind>(c.GetString()!, ignoreCase: true))
            .ToArray();
        _gridMs = r.GetProperty("gridMs").GetInt32();
        _minBackMs = r.GetProperty("minBackMs").GetInt32();
        _maxBackMs = r.GetProperty("maxBackMs").GetInt32();
        _nShape = r.GetProperty("nShape").GetInt32();
        _nSpeed = r.GetProperty("nSpeed").GetInt32();
        Threshold = r.GetProperty("threshold").GetDouble();
        _pickMax = r.TryGetProperty("pick", out var pk) && pk.GetString() == "max";
        if (r.TryGetProperty("thresholds", out var ths))
            foreach (var t in ths.EnumerateObject())
                _thresholds[Enum.Parse<GestureKind>(t.Name, ignoreCase: true)] = t.Value.GetDouble();
        _mean = Doubles(r.GetProperty("mean"));
        _std = Doubles(r.GetProperty("std"));
        _layers = r.GetProperty("layers").EnumerateArray().Select(l => new Layer
        {
            W = l.GetProperty("w").EnumerateArray().Select(Doubles).ToArray(),
            B = Doubles(l.GetProperty("b")),
        }).ToArray();
    }

    private static double[] Doubles(JsonElement a) => a.EnumerateArray().Select(v => v.GetDouble()).ToArray();

    public static LetterModel Load(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        return new LetterModel(doc.RootElement);
    }

    /// <summary>What to fire at this rest, given the motion since the last click (oldest first).</summary>
    /// <remarks>
    /// Of the windows confident about a letter, the longest one wins: the end of a C alone can look
    /// like a ＜, but the whole C is the longer window. Windows come shortest first.
    /// </remarks>
    public (GestureKind Kind, double Confidence) Detect(IReadOnlyList<Sample> pts, double scale)
    {
        double bestConf = 0;
        var chosen = (Kind: GestureKind.None, Conf: 0.0);
        foreach (var f in Windows(pts, scale))
        {
            var p = Forward(f);
            int top = -1;
            for (int c = 0; c < p.Length; c++)
            {
                if (_classes[c] == GestureKind.None) continue;
                if (top < 0 || p[c] > p[top]) top = c;
            }
            if (top < 0) continue;
            if (p[top] >= ThresholdFor(_classes[top]) && (!_pickMax || p[top] > chosen.Conf))
                chosen = (_classes[top], p[top]); // later windows are longer
            bestConf = Math.Max(bestConf, p[top]);
        }
        return chosen.Kind != GestureKind.None ? chosen : (GestureKind.None, bestConf);
    }

    private const int ThinMs = 6;

    /// <summary>
    /// Keeps a point only if it comes at least 6 ms after the last kept one (and always the last),
    /// so a 1000 Hz mouse looks like the 125 Hz recordings the model learned from.
    /// </summary>
    public static List<Sample> Thin(IReadOnlyList<Sample> pts)
    {
        var kept = new List<Sample>(pts.Count / 4 + 2);
        if (pts.Count == 0) return kept;
        kept.Add(pts[0]);
        long last = pts[0].T;
        int lastIndex = 0;
        for (int i = 1; i < pts.Count; i++)
        {
            if (pts[i].T - last >= ThinMs)
            {
                kept.Add(pts[i]);
                last = pts[i].T;
                lastIndex = i;
            }
        }
        if (lastIndex != pts.Count - 1) kept.Add(pts[^1]);
        return kept;
    }

    public IEnumerable<double[]> Windows(IReadOnlyList<Sample> raw, double scale)
    {
        var pts = Thin(raw);
        int n = pts.Count;
        if (n < 6) yield break;
        long end = pts[^1].T;
        for (int back = _minBackMs; back <= _maxBackMs; back += _gridMs)
        {
            double startT = end - back;
            if (startT < pts[0].T - _gridMs / 2.0) break;
            int i = LowerBound(pts, startT);
            if (i >= n - 5) continue;
            double rest = i > 0 ? pts[i].T - pts[i - 1].T : 1000.0;
            var f = Features(pts, i, rest, scale);
            if (f != null) yield return f;
        }
    }

    private static int LowerBound(IReadOnlyList<Sample> pts, double t)
    {
        int lo = 0, hi = pts.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (pts[mid].T < t) lo = mid + 1; else hi = mid;
        }
        return lo;
    }

    /// <summary>The 84 numbers for the window pts[from..]. Null when too small.</summary>
    public double[]? Features(IReadOnlyList<Sample> pts, int from, double restBeforeMs, double scale)
    {
        int n = pts.Count - from;
        if (n < 6) return null;
        var t = new double[n];
        var x = new double[n];
        var y = new double[n];
        for (int i = 0; i < n; i++) { t[i] = pts[from + i].T; x[i] = pts[from + i].X; y[i] = pts[from + i].Y; }

        var cum = new double[n];
        for (int i = 1; i < n; i++) cum[i] = cum[i - 1] + Math.Sqrt((x[i] - x[i - 1]) * (x[i] - x[i - 1]) + (y[i] - y[i - 1]) * (y[i] - y[i - 1]));
        double path = cum[^1];
        double minX = x.Min(), maxX = x.Max(), minY = y.Min(), maxY = y.Max();
        double size = Math.Max(maxX - minX, maxY - minY);
        if (size < 12 * scale || path <= 0) return null;

        var f = new double[2 * _nShape + _nSpeed + 4];
        double cx = (maxX + minX) / 2, cy = (maxY + minY) / 2;
        for (int k = 0; k < _nShape; k++)
        {
            double s = path * k / (_nShape - 1);
            f[k] = (Interp(s, cum, x) - cx) / size;
            f[_nShape + k] = (Interp(s, cum, y) - cy) / size;
        }

        double dur = t[^1] - t[0];
        var dAt = new double[_nSpeed + 1];
        for (int k = 0; k <= _nSpeed; k++) dAt[k] = Interp(t[0] + dur * k / _nSpeed, t, cum);
        double mean = 0;
        var speed = new double[_nSpeed];
        for (int k = 0; k < _nSpeed; k++) { speed[k] = dAt[k + 1] - dAt[k]; mean += speed[k]; }
        mean /= _nSpeed;
        for (int k = 0; k < _nSpeed; k++) f[2 * _nShape + k] = mean > 0 ? speed[k] / mean : speed[k];

        int e = 2 * _nShape + _nSpeed;
        f[e] = Math.Log(Math.Max(dur, 1) / 1000.0);
        f[e + 1] = Math.Log(size / scale / 100.0);
        f[e + 2] = Math.Log(path / size);
        f[e + 3] = Math.Log(1 + Math.Min(restBeforeMs, 1000) / 100.0);
        return f;
    }

    /// <summary>Same as numpy.interp: linear, clamped at both ends, xp increasing.</summary>
    private static double Interp(double v, double[] xp, double[] fp)
    {
        int n = xp.Length;
        if (v <= xp[0]) return fp[0];
        if (v >= xp[n - 1]) return fp[n - 1];
        int lo = 0, hi = n - 1;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) / 2;
            if (xp[mid] <= v) lo = mid; else hi = mid;
        }
        double span = xp[hi] - xp[lo];
        return span <= 0 ? fp[hi] : fp[lo] + (fp[hi] - fp[lo]) * (v - xp[lo]) / span;
    }

    public double[] Forward(double[] f)
    {
        var a = new double[f.Length];
        for (int i = 0; i < f.Length; i++) a[i] = (f[i] - _mean[i]) / _std[i];
        for (int l = 0; l < _layers.Length; l++)
        {
            var L = _layers[l];
            var z = new double[L.B.Length];
            for (int o = 0; o < z.Length; o++)
            {
                double s = L.B[o];
                var w = L.W[o];
                for (int i = 0; i < a.Length; i++) s += w[i] * a[i];
                z[o] = l < _layers.Length - 1 ? Math.Max(0, s) : s;
            }
            a = z;
        }
        double max = a.Max(), sum = 0;
        for (int i = 0; i < a.Length; i++) { a[i] = Math.Exp(a[i] - max); sum += a[i]; }
        for (int i = 0; i < a.Length; i++) a[i] /= sum;
        return a;
    }
}
