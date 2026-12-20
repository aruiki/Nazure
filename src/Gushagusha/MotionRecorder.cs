using System.Text.Json;
using System.Threading.Channels;

namespace Gushagusha;

/// <summary>
/// Saves the mouse motion without cutting it up, for measuring and training: every move and
/// button press while recording is on, plus marks (practice attempts, what the rules decided,
/// mistakes reported). Cutting into strokes is left to whoever reads the file, so it can be redone.
///
/// One file per day, raw-YYYYMMDD.jsonl, one JSON object per line:
///   {"type":"session","kind":"continuous|use","time":..., "tick":..., "scale":...}
///        recording (re)starts; tick = Environment.TickCount64. "use" = a short piece saved around
///        a gesture used for real or a shortcut typed by hand (15 s: 10 s before, 5 s after)
///   {"type":"key","t":...,"keys":"Ctrl+C"}                  a watched shortcut typed by hand
///   {"type":"pts","pts":[[t,x,y],...]}                      moves (t = tick ms, x/y = screen pixels)
///   {"type":"btn","t":...,"b":"L|R|O","down":true}          button presses
///   {"type":"attempt","label":"letterC","start":...,"end":...,"scale":...,"rule":[...]}   practice
///   {"type":"discard","start":...,"end":...}                practice attempt thrown away
///   {"type":"judge","t":...,"rule":"letterV","fired":true}  the app judged a gesture
///   {"type":"wrong","t":...,"rule":"letterV"}               user said the judgement at t was a mistake
/// Only cursor positions, buttons and times: nothing about the screen or typing.
/// </summary>
internal sealed class MotionRecorder : IDisposable
{
    private readonly string _dir;
    private readonly Channel<string> _queue = Channel.CreateUnbounded<string>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Task _writer;
    private readonly System.Windows.Forms.Timer _flush;
    private readonly List<int[]> _pts = new(512);
    private long _base;
    private bool _active;

    public MotionRecorder(string dir)
    {
        _dir = dir;
        _writer = Task.Run(WriteLoop);
        _flush = new System.Windows.Forms.Timer { Interval = 1000 };
        _flush.Tick += (_, _) => FlushPoints();
        _flush.Start();
    }

    /// <summary>Turns recording on or off. Each switch-on writes a session line.</summary>
    public bool Active
    {
        get => _active;
        set
        {
            if (value == _active) return;
            FlushPoints();
            _active = value;
            if (value)
            {
                var c = Cursor.Position;
                Write(new { type = "session", kind = "continuous", time = DateTime.Now.ToString("o"), tick = Environment.TickCount64, scale = Math.Round(Native.ScaleAt(c.X, c.Y), 3) });
            }
        }
    }

    public void OnRaw(RawMouse e)
    {
        if (!_active) return;
        if (e.Kind == RawKind.Move)
        {
            if (_pts.Count == 0) _base = e.T;
            _pts.Add([(int)(e.T - _base), e.X, e.Y]);
            if (_pts.Count >= 500) FlushPoints();
            return;
        }
        FlushPoints();
        string b = e.Kind is RawKind.LeftDown or RawKind.LeftUp ? "L" : e.Kind is RawKind.RightDown or RawKind.RightUp ? "R" : "O";
        bool down = e.Kind is RawKind.LeftDown or RawKind.RightDown or RawKind.OtherDown;
        Write(new { type = "btn", t = e.T, b, down });
    }

    /// <summary>
    /// Saves a short piece of motion with its marks while recording is otherwise off
    /// (a gesture used for real, a shortcut typed by hand). Marks are (time, object) and go in time order.
    /// </summary>
    public void WriteSnippet(IEnumerable<RawMouse> raw, IEnumerable<(long T, object Mark)> marks)
    {
        if (_active) return; // already recording everything
        var c = Cursor.Position;
        Write(new { type = "session", kind = "use", time = DateTime.Now.ToString("o"), tick = Environment.TickCount64, scale = Math.Round(Native.ScaleAt(c.X, c.Y), 3) });
        _active = true;
        var pending = new Queue<(long T, object Mark)>(marks.OrderBy(m => m.T));
        foreach (var e in raw)
        {
            while (pending.Count > 0 && pending.Peek().T <= e.T) Mark(pending.Dequeue().Mark);
            OnRaw(e);
        }
        while (pending.Count > 0) Mark(pending.Dequeue().Mark);
        FlushPoints();
        _active = false;
    }

    /// <summary>Writes a mark, after any moves still waiting, so the file stays in time order.</summary>
    public void Mark(object mark)
    {
        if (!_active) return;
        FlushPoints();
        Write(mark);
    }

    private void FlushPoints()
    {
        if (_pts.Count == 0) return;
        // times are stored relative to "t0" to keep lines short
        Write(new { type = "pts", t0 = _base, pts = _pts.ToArray() });
        _pts.Clear();
    }

    private void Write(object o) => _queue.Writer.TryWrite(JsonSerializer.Serialize(o));

    private async Task WriteLoop()
    {
        await foreach (var line in _queue.Reader.ReadAllAsync())
        {
            try
            {
                Directory.CreateDirectory(_dir);
                await File.AppendAllTextAsync(Path.Combine(_dir, $"raw-{DateTime.Now:yyyyMMdd}.jsonl"), line + "\n");
            }
            catch
            {
                // recording must never break the app
            }
        }
    }

    public void Dispose()
    {
        _flush.Stop();
        FlushPoints();
        _queue.Writer.TryComplete();
        try
        {
            _writer.Wait(2000);
        }
        catch
        {
            // ignore
        }
    }
}
