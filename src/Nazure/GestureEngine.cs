using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Nazure;

/// <summary>One stroke (motion between two rests), what the rules made of it, and whether an action ran.</summary>
/// Piece: the motion since the hand last stopped (what the person's own shapes are judged on), and
/// Custom: the person's own shape it was, if any.
internal sealed record StrokeEvent(List<Sample> Points, GestureKind Kind, double Scale, bool Fired,
    List<Sample>? Piece = null, CustomShape? Custom = null);

internal enum RawKind { Move, LeftDown, LeftUp, RightDown, RightUp, OtherDown, OtherUp }

internal readonly record struct RawMouse(long T, int X, int Y, RawKind Kind);

/// <summary>
/// Watches the mouse system-wide with no button held. When the cursor comes to rest,
/// the motion just made is judged; if it is one of the gestures, its action runs and
/// a short label appears next to the cursor.
/// </summary>
internal sealed class GestureEngine : IDisposable
{
    private const int KeepMs = 3000;

    private readonly Toast _toast;
    private readonly Native.LowLevelMouseProc _proc;
    private readonly System.Windows.Forms.Timer _timer;
    private readonly List<Sample> _samples = new(1024);
    // Motion since the last click, kept across rests (the learned spotter looks back over it).
    private readonly List<Sample> _history = new(1024);
    // whether _history began right after a stop (a click or a gesture), not cut by KeepMs
    private bool _historyFromStop = true;
    private IntPtr _hook;
    private AppConfig _config;
    private long _lastMove;

    public GestureEngine(AppConfig config, Toast toast)
    {
        _config = config;
        _toast = toast;
        _proc = HookProc;
        _timer = new System.Windows.Forms.Timer { Interval = 15 };
        _timer.Tick += (_, _) => OnTick();
    }

    public AppConfig Config
    {
        get => _config;
        set
        {
            _config = value;
            _samples.Clear();
        }
    }

    public void Start()
    {
        _hook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, _proc, Native.GetModuleHandle(null), 0);
        if (_hook == IntPtr.Zero)
            throw new InvalidOperationException("マウスの見張りを始められませんでした (" + Marshal.GetLastWin32Error() + ")");
        _timer.Start();
    }

    public void Dispose()
    {
        _timer.Stop();
        if (_hook != IntPtr.Zero)
        {
            Native.UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }
    }

    private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            try
            {
                var info = Marshal.PtrToStructure<Native.MSLLHOOKSTRUCT>(lParam);
                OnMouse((int)wParam, info);
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
            }
        }
        return Native.CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    /// <summary>Every mouse move and button press, as it happens (on the UI thread). Handlers must be quick.</summary>
    public event Action<RawMouse>? Raw;

    private void OnMouse(int msg, Native.MSLLHOOKSTRUCT info)
    {
        if (Raw != null)
        {
            var kind = msg switch
            {
                Native.WM_MOUSEMOVE => RawKind.Move,
                Native.WM_LBUTTONDOWN => RawKind.LeftDown,
                Native.WM_LBUTTONUP => RawKind.LeftUp,
                Native.WM_RBUTTONDOWN => RawKind.RightDown,
                Native.WM_RBUTTONUP => RawKind.RightUp,
                Native.WM_MBUTTONDOWN or Native.WM_XBUTTONDOWN => RawKind.OtherDown,
                Native.WM_MBUTTONUP or Native.WM_XBUTTONUP => RawKind.OtherUp,
                _ => (RawKind)(-1),
            };
            if (kind >= 0) Raw(new RawMouse(Environment.TickCount64, info.pt.X, info.pt.Y, kind));
        }

        if (!_config.Enabled) return;
        if (_config.IgnoreInjected && (info.flags & Native.LLMHF_INJECTED) != 0) return;

        if (msg == Native.WM_MOUSEMOVE)
        {
            // Holding a button means normal work (selecting, dragging): not a gesture.
            if (AnyButtonDown())
            {
                _samples.Clear();
                _history.Clear();
                _historyFromStop = true;
                return;
            }
            long t = Environment.TickCount64;
            _samples.Add(new Sample(t, info.pt.X, info.pt.Y));
            _history.Add(new Sample(t, info.pt.X, info.pt.Y));
            if (_history.Count > 64 && t - _history[0].T > KeepMs)
            {
                int old = 0;
                while (old < _history.Count && t - _history[old].T > KeepMs) old++;
                _history.RemoveRange(0, old);
                _historyFromStop = false;
            }
            _lastMove = t;
            if (_samples.Count > 64 && t - _samples[0].T > KeepMs)
            {
                int drop = 0;
                while (drop < _samples.Count && t - _samples[drop].T > KeepMs) drop++;
                _samples.RemoveRange(0, drop);
            }
            return;
        }

        if (msg is Native.WM_LBUTTONDOWN or Native.WM_RBUTTONDOWN or Native.WM_MBUTTONDOWN or Native.WM_XBUTTONDOWN
            or Native.WM_LBUTTONUP or Native.WM_RBUTTONUP or Native.WM_MBUTTONUP or Native.WM_XBUTTONUP)
        {
            _samples.Clear();
            _history.Clear();
            _historyFromStop = true;
        }
    }

    private static bool AnyButtonDown() =>
        (Native.GetAsyncKeyState(0x01) & 0x8000) != 0 ||
        (Native.GetAsyncKeyState(0x02) & 0x8000) != 0 ||
        (Native.GetAsyncKeyState(0x04) & 0x8000) != 0 ||
        (Native.GetAsyncKeyState(0x05) & 0x8000) != 0 ||
        (Native.GetAsyncKeyState(0x06) & 0x8000) != 0;

    private void OnTick()
    {
        if (_samples.Count == 0) return;
        if (Environment.TickCount64 - _lastMove < _config.Gestures.PauseMs) return;

        // The cursor has come to rest: judge the motion that led here, then start afresh.
        var last = _samples[^1];
        double scale = Native.ScaleAt(last.X, last.Y);
        var kind = GestureClassifier.Classify(_samples, _config.Gestures, scale);
        if (Model != null)
        {
            // Learned spotter decides letters; the rules keep shakes, circles and scribbles.
            if (IsLetter(kind)) kind = GestureKind.None;
            if (kind == GestureKind.None)
            {
                var (k, conf) = Model.Detect(_history, scale);
                Trace($"  model: {k} {conf:F3} over {_history.Count} pts");
                kind = k;
            }
        }
        // the person's own shapes: the motion since the hand last stopped
        var piece = CustomShapes.Piece(_history, _historyFromStop);
        CustomShape? custom = null;
        if (kind == GestureKind.None && piece != null)
        {
            custom = CustomShapes.Match(piece, _config.CustomShapes, scale);
            if (custom != null) Trace($"  own shape: {custom.Name}");
        }
        if (kind != GestureKind.None || custom != null)
        {
            _history.Clear();
            _historyFromStop = true;
        }
        Trace($"rest: {_samples.Count} pts over {last.T - _samples[0].T} ms, scale {scale:F2} -> {kind}");
        var stroke = _samples.ToList();
        _samples.Clear();

        string? key = custom?.Key ?? (kind == GestureKind.None ? null : AppConfig.KeyOf(kind));
        bool fired = !SuppressActions && key != null && RunAction(key, last);
        if (stroke.Count >= 6) StrokeEnded?.Invoke(new StrokeEvent(stroke, kind, scale, fired, piece, custom));
    }

    /// <summary>The learned letter spotter, or null to use the hand-written rules for letters too.</summary>
    public LetterModel? Model { get; set; }

    private static bool IsLetter(GestureKind k) => GestureShapes.IsLetter(k);

    /// <summary>Raised each time the cursor comes to rest after moving (on the UI thread).</summary>
    public event Action<StrokeEvent>? StrokeEnded;

    /// <summary>While true (practice), strokes are judged and reported but no action runs.</summary>
    public bool SuppressActions { get; set; }

    private bool RunAction(string key, Sample last)
    {
        if (_config.ActionFor(key, null) == null && _config.Apps.Count == 0) return false;
        var hwnd = Native.GetForegroundWindow();
        var app = ProcessNameOf(hwnd);
        var action = _config.ActionFor(key, app);
        if (action == null) return false;
        if (IsBlockedForeground(hwnd, app))
        {
            Trace("  blocked by foreground rule");
            return false;
        }

        try
        {
            ActionRunner.Run(action);
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }
        _toast.ShowNear(new Point(last.X, last.Y), action.Label);
        return true;
    }

    private static readonly string? TracePath = Environment.GetEnvironmentVariable("GUSHA_TRACE");

    /// <summary>Writes a line to the file named by GUSHA_TRACE, if set. For tuning and bug reports.</summary>
    private static void Trace(string line)
    {
        if (string.IsNullOrEmpty(TracePath)) return;
        try
        {
            File.AppendAllText(TracePath, $"{DateTime.Now:HH:mm:ss.fff} {line}\n");
        }
        catch
        {
            // tracing must never break the app
        }
    }

    /// <summary>The program name (without .exe) of the window, or null.</summary>
    public static string? ProcessNameOf(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return null;
        try
        {
            Native.GetWindowThreadProcessId(hwnd, out uint pid);
            return Process.GetProcessById((int)pid).ProcessName;
        }
        catch
        {
            return null; // process may have exited
        }
    }

    private bool IsBlockedForeground(IntPtr hwnd, string? name)
    {
        if (hwnd == IntPtr.Zero) return false;

        if (name != null && _config.ExcludedApps.Any(x =>
                string.Equals(Path.GetFileNameWithoutExtension(x), name, StringComparison.OrdinalIgnoreCase)))
            return true;

        return _config.IgnoreFullscreen && IsFullscreen(hwnd);
    }

    private static bool IsFullscreen(IntPtr hwnd)
    {
        // Ask the shell first: it knows about full-screen games, videos and presentations.
        if (Native.SHQueryUserNotificationState(out int state) == 0 &&
            state is Native.QUNS_BUSY or Native.QUNS_RUNNING_D3D_FULL_SCREEN or Native.QUNS_PRESENTATION_MODE)
            return true;

        // Fallback: a caption-less window covering the whole monitor.
        var cls = new StringBuilder(64);
        Native.GetClassName(hwnd, cls, cls.Capacity);
        if (cls.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd") return false;
        if ((Native.GetWindowLong(hwnd, Native.GWL_STYLE) & Native.WS_CAPTION) == Native.WS_CAPTION) return false;

        if (!Native.GetWindowRect(hwnd, out var r)) return false;
        var mon = Native.MonitorFromWindow(hwnd, Native.MONITOR_DEFAULTTONEAREST);
        var mi = new Native.MONITORINFO { cbSize = Marshal.SizeOf<Native.MONITORINFO>() };
        if (!Native.GetMonitorInfo(mon, ref mi)) return false;
        return r.Left <= mi.rcMonitor.Left && r.Top <= mi.rcMonitor.Top &&
               r.Right >= mi.rcMonitor.Right && r.Bottom >= mi.rcMonitor.Bottom;
    }
}
