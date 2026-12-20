namespace Gushagusha;

/// <summary>
/// Thresholds for recognising a "scribble" (ぐしゃぐしゃ) motion.
/// Distances are in physical pixels at 100% scale; the engine multiplies them by the display scale.
/// </summary>
public sealed class ScribbleSettings
{
    /// <summary>A stroke must travel at least this far before a turn-back counts.</summary>
    public int MinSegmentPx { get; set; } = 30;

    /// <summary>Turn-backs are counted inside this sliding time window.</summary>
    public int WindowMs { get; set; } = 1000;

    /// <summary>Turn-backs (X and Y axes together) needed inside the window.</summary>
    public int RequiredReversals { get; set; } = 6;

    /// <summary>A gap between mouse events longer than this restarts counting.</summary>
    public int MaxPauseMs { get; set; } = 150;
}

/// <summary>
/// Detects a fast back-and-forth / scribble motion without any button held.
/// Each axis is tracked with hysteresis: a turn-back is counted only after the cursor
/// has travelled <see cref="ScribbleSettings.MinSegmentPx"/> away from the last extreme.
/// Pure logic with no Windows dependency, so it can be replayed against recorded data.
/// </summary>
public sealed class ScribbleDetector
{
    private sealed class Axis
    {
        private bool _started;
        private int _origin;
        private int _dir;
        private int _extreme;

        public bool Feed(int v, int minSeg)
        {
            if (!_started)
            {
                _started = true;
                _origin = v;
                _extreme = v;
                _dir = 0;
                return false;
            }

            if (_dir == 0)
            {
                if (Math.Abs(v - _origin) >= minSeg)
                {
                    _dir = Math.Sign(v - _origin);
                    _extreme = v;
                }
                return false;
            }

            if (_dir > 0)
            {
                if (v > _extreme) _extreme = v;
                else if (_extreme - v >= minSeg) { _dir = -1; _extreme = v; return true; }
            }
            else
            {
                if (v < _extreme) _extreme = v;
                else if (v - _extreme >= minSeg) { _dir = 1; _extreme = v; return true; }
            }
            return false;
        }

        public void Reset() => _started = false;
    }

    private readonly Axis _x = new();
    private readonly Axis _y = new();
    private readonly Queue<long> _reversals = new();
    private long _lastT = -1;

    public ScribbleDetector(ScribbleSettings settings, double scale = 1.0)
    {
        Settings = settings;
        Scale = scale;
    }

    public ScribbleSettings Settings { get; set; }

    /// <summary>Display scale (1.0 = 100%).</summary>
    public double Scale { get; set; }

    /// <summary>Feed one cursor position. Returns true once when a scribble is recognised.</summary>
    public bool Feed(int x, int y, long timeMs)
    {
        if (_lastT >= 0 && timeMs - _lastT > Settings.MaxPauseMs) Reset();
        _lastT = timeMs;

        int minSeg = Math.Max(1, (int)Math.Round(Settings.MinSegmentPx * Scale));
        if (_x.Feed(x, minSeg)) _reversals.Enqueue(timeMs);
        if (_y.Feed(y, minSeg)) _reversals.Enqueue(timeMs);

        while (_reversals.Count > 0 && timeMs - _reversals.Peek() > Settings.WindowMs)
            _reversals.Dequeue();

        if (_reversals.Count >= Settings.RequiredReversals)
        {
            Reset();
            return true;
        }
        return false;
    }

    public void Reset()
    {
        _x.Reset();
        _y.Reset();
        _reversals.Clear();
        _lastT = -1;
    }
}
