using System.Diagnostics;
using System.Drawing.Drawing2D;

namespace Gushagusha;

internal sealed class TrayApp : ApplicationContext
{
    private readonly string _configPath = AppConfig.DefaultPath;
    private readonly Toast _toast = new();
    private readonly GestureEngine _engine;
    private readonly NotifyIcon _tray;
    private readonly ToolStripMenuItem _enabledItem;
    private readonly ToolStripMenuItem _recordItem;
    private readonly MotionRecorder _recorder;
    private readonly ShortcutWatcher _shortcuts = new();
    private readonly System.Windows.Forms.Timer _snipTimer = new() { Interval = 500 };
    private readonly ToolStripMenuItem _learnItem;
    private PracticeForm? _practice;
    private StrokeEvent? _lastFired;

    public TrayApp(bool openPractice = false)
    {
        var config = LoadConfigOrDefault();
        _engine = new GestureEngine(config, _toast);
        LoadModel();
        _recorder = new MotionRecorder(config.ResolvedDataDir);
        _engine.StrokeEnded += OnStroke;
        _engine.Raw += OnRaw;
        _shortcuts.Used += OnShortcut;
        _snipTimer.Tick += (_, _) => OnSnippetTimer();
        _snipTimer.Start();

        _enabledItem = new ToolStripMenuItem("使う", null, (_, _) => ToggleEnabled());
        _recordItem = new ToolStripMenuItem("普段の動きを全部記録する（学習用）", null, (_, _) => ToggleRecord());
        _learnItem = new ToolStripMenuItem("使った場面を学習に使う", null, (_, _) => ToggleLearn());

        var strip = new ContextMenuStrip();
        strip.Items.Add(_enabledItem);
        strip.Items.Add(new ToolStripSeparator());
        strip.Items.Add("直前の判定は間違いだった", null, (_, _) => ReportWrong());
        strip.Items.Add("練習する（学習用）", null, (_, _) => OpenPractice());
        strip.Items.Add(_learnItem);
        strip.Items.Add(_recordItem);
        strip.Items.Add("記録の場所を開く", null, (_, _) =>
            Process.Start(new ProcessStartInfo(_engine.Config.ResolvedDataDir) { UseShellExecute = true }));
        strip.Items.Add(new ToolStripSeparator());
        strip.Items.Add("設定ファイルを開く", null, (_, _) => OpenConfig());
        strip.Items.Add("設定を読み直す", null, (_, _) => ReloadConfig());
        strip.Items.Add(new ToolStripSeparator());
        strip.Items.Add("終了", null, (_, _) => ExitThread());

        _tray = new NotifyIcon
        {
            Icon = MakeIcon(),
            Text = "ぐしゃぐしゃ",
            ContextMenuStrip = strip,
            Visible = true,
        };
        _tray.DoubleClick += (_, _) => ToggleEnabled();

        RefreshMenu();
        _engine.Start();
        if (openPractice) OpenPractice();
        _tray.ShowBalloonTip(4000, "ぐしゃぐしゃ",
            "C＝コピー、V＝貼り付け、X＝切り取り、D＝削除、＜＝元に戻す、＞＝やり直し。描いたら手を止めてください。",
            ToolTipIcon.None);
    }

    private const int BeforeMs = 10000, AfterMs = 5000, KeepMs = 60000, MaxSnippetMs = 50000;
    private readonly Queue<RawMouse> _recent = new();
    private readonly List<(long T, object Mark)> _snipMarks = new();
    private long _snipFrom, _snipTo;

    private void OnRaw(RawMouse e)
    {
        // The last few seconds are always kept in memory (never on disk unless something worth learning from happens).
        _recent.Enqueue(e);
        while (_recent.Count > 0 && e.T - _recent.Peek().T > KeepMs) _recent.Dequeue();

        _recorder.OnRaw(e);
        if (_practice is { IsDisposed: false }) _practice.OnRaw(e);
    }

    /// <summary>
    /// Something worth learning from happened in real use. With continuous recording on it is just marked;
    /// otherwise the 10 s before and 5 s after are saved (pieces that overlap are joined).
    /// </summary>
    private void Remember(long t, object mark)
    {
        if (_practice is { IsDisposed: false }) return;
        if (_recorder.Active)
        {
            _recorder.Mark(mark);
            return;
        }
        if (!_engine.Config.LearnFromUse) return;
        // A long run of events would outgrow what is kept in memory: save what there is and start a new piece.
        if (_snipMarks.Count > 0 && t + AfterMs - _snipFrom > MaxSnippetMs)
        {
            _snipTo = Environment.TickCount64;
            OnSnippetTimer();
        }
        if (_snipMarks.Count == 0) _snipFrom = t - BeforeMs;
        _snipTo = Math.Max(_snipTo, t + AfterMs);
        _snipMarks.Add((t, mark));
    }

    private void OnSnippetTimer()
    {
        if (_snipMarks.Count == 0 || Environment.TickCount64 < _snipTo) return;
        var raw = _recent.Where(r => r.T >= _snipFrom && r.T <= _snipTo).ToList();
        _recorder.WriteSnippet(raw, _snipMarks.ToList());
        _snipMarks.Clear();
        _snipTo = 0;
    }

    /// <summary>Loads the learned letter spotter named in the settings; without it the rules spot letters.</summary>
    private void LoadModel()
    {
        _engine.Model = null;
        var name = _engine.Config.LetterModel;
        if (string.IsNullOrWhiteSpace(name)) return;
        var path = Path.IsPathRooted(name) ? name : Path.Combine(AppContext.BaseDirectory, name);
        if (!File.Exists(path)) return;
        try
        {
            _engine.Model = LetterModel.Load(path);
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }
    }

    private void OnStroke(StrokeEvent e)
    {
        if (_practice is { IsDisposed: false }) return;
        if (e.Kind == GestureKind.None) return;
        long t = e.Points[^1].T;
        if (e.Fired) _lastFired = e;
        var mark = new { type = "judge", t, rule = AppConfig.KeyOf(e.Kind), fired = e.Fired, scale = Math.Round(e.Scale, 3) };
        if (e.Fired) Remember(t, mark);
        else if (_recorder.Active) _recorder.Mark(mark);
    }

    private void OnShortcut(string keys, long t) => Remember(t, new { type = "key", t, keys });

    private void ReportWrong()
    {
        if (_lastFired is not { } e)
        {
            _tray.ShowBalloonTip(1500, "ぐしゃぐしゃ", "まだ何も実行していません。", ToolTipIcon.None);
            return;
        }
        long t = e.Points[^1].T;
        var mark = new { type = "wrong", t, rule = AppConfig.KeyOf(e.Kind), scale = Math.Round(e.Scale, 3) };
        if (_recorder.Active)
        {
            _recorder.Mark(mark);
        }
        else if (_snipMarks.Count > 0 && t >= _snipFrom)
        {
            _snipMarks.Add((t, mark)); // the piece around that gesture is still being collected
        }
        else
        {
            // Saved even when learning from use is off: the most useful examples of all.
            var raw = _recent.Where(r => r.T >= t - BeforeMs).ToList();
            _recorder.WriteSnippet(raw, [(t, mark)]);
        }
        _lastFired = null;
        _tray.ShowBalloonTip(1500, "ぐしゃぐしゃ", "記録しました。同じ動きで反応しないように学習します。", ToolTipIcon.None);
    }
    private void OpenPractice()
    {
        if (_practice is { IsDisposed: false })
        {
            _practice.Activate();
            return;
        }
        _practice = new PracticeForm(_recorder, _engine.Config.Gestures);
        _engine.SuppressActions = true;
        UpdateRecording();
        _practice.FormClosed += (_, _) =>
        {
            _engine.SuppressActions = false;
            _practice = null;
            UpdateRecording();
        };
        _practice.Show();
    }

    private void UpdateRecording() =>
        _recorder.Active = _engine.Config.RecordDaily || _practice is { IsDisposed: false };
    private void ToggleLearn()
    {
        _engine.Config.LearnFromUse = !_engine.Config.LearnFromUse;
        try
        {
            _engine.Config.Save(_configPath);
        }
        catch
        {
            // read-only folder: keep the setting for this run only
        }
        RefreshMenu();
    }

    private void ToggleRecord()
    {
        _engine.Config.RecordDaily = !_engine.Config.RecordDaily;
        try
        {
            _engine.Config.Save(_configPath);
        }
        catch
        {
            // read-only folder: keep the setting for this run only
        }
        RefreshMenu();
    }

    private AppConfig LoadConfigOrDefault()
    {
        try
        {
            return AppConfig.Load(_configPath);
        }
        catch (Exception ex)
        {
            MessageBox.Show("設定ファイルを読めなかったので、最初の設定で動かします。\n\n" + ex.Message, "ぐしゃぐしゃ");
            return new AppConfig();
        }
    }

    private void ToggleEnabled()
    {
        _engine.Config.Enabled = !_engine.Config.Enabled;
        try
        {
            _engine.Config.Save(_configPath);
        }
        catch
        {
            // read-only folder: keep the setting for this run only
        }
        RefreshMenu();
    }

    private void OpenConfig()
    {
        if (!File.Exists(_configPath)) _engine.Config.Save(_configPath);
        Process.Start(new ProcessStartInfo("notepad.exe", $"\"{_configPath}\"") { UseShellExecute = true });
    }

    private void ReloadConfig()
    {
        try
        {
            _engine.Config = AppConfig.Load(_configPath);
            LoadModel();
            RefreshMenu();
            _tray.ShowBalloonTip(1500, "ぐしゃぐしゃ", "設定を読み直しました。", ToolTipIcon.None);
        }
        catch (Exception ex)
        {
            MessageBox.Show("設定ファイルに間違いがあります。\n\n" + ex.Message, "ぐしゃぐしゃ");
        }
    }

    private void RefreshMenu()
    {
        _enabledItem.Checked = _engine.Config.Enabled;
        _recordItem.Checked = _engine.Config.RecordDaily;
        _learnItem.Checked = _engine.Config.LearnFromUse;
        // Watch the keyboard only for the shortcuts the gestures stand in for, and only while learning from use.
        _shortcuts.Watch(_engine.Config.Actions.Values.Select(a => a.Keys ?? "").Where(k => k.Length > 0));
        if (_engine.Config.Enabled && (_engine.Config.LearnFromUse || _engine.Config.RecordDaily)) _shortcuts.Start();
        else _shortcuts.Stop();
        UpdateRecording();
        _tray.Text = _engine.Config.Enabled ? "ぐしゃぐしゃ（使用中）" : "ぐしゃぐしゃ（お休み中）";
    }

    private static Icon MakeIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var pen = new Pen(Color.FromArgb(0, 120, 212), 3.4f)
            {
                LineJoin = LineJoin.Round,
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
            };
            g.DrawLines(pen, new PointF[]
            {
                new(4, 23), new(9, 8), new(14, 24), new(19, 8), new(24, 24), new(28, 11),
            });
        }
        return Icon.FromHandle(bmp.GetHicon());
    }

    protected override void ExitThreadCore()
    {
        _engine.Dispose();
        _snipTimer.Stop();
        _shortcuts.Dispose();
        _recorder.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
        _toast.Dispose();
        base.ExitThreadCore();
    }
}
