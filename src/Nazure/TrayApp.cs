using System.Diagnostics;
using System.Drawing.Drawing2D;

namespace Nazure;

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
    private PracticeWindow? _practice;
    private SettingsWindow? _settings;
    private GuideWindow? _guide;
    private StrokeEvent? _lastFired;

    public TrayApp(bool openPractice = false, bool openSettings = false, bool openGuide = false)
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
        var settingsItem = new ToolStripMenuItem("設定…", null, (_, _) => OpenSettings());
        settingsItem.Font = new Font(settingsItem.Font, FontStyle.Bold);
        strip.Items.Add(settingsItem);
        strip.Items.Add(_enabledItem);
        strip.Items.Add("使い方", null, (_, _) => OpenGuide());
        strip.Items.Add(new ToolStripSeparator());
        strip.Items.Add("直前の判定は間違いだった", null, (_, _) => ReportWrong());
        var more = new ToolStripMenuItem("学習と記録");
        more.DropDownItems.Add("練習する", null, (_, _) => OpenPractice());
        more.DropDownItems.Add(_learnItem);
        more.DropDownItems.Add(_recordItem);
        more.DropDownItems.Add("記録の場所を開く", null, (_, _) =>
        {
            Directory.CreateDirectory(_engine.Config.ResolvedDataDir);
            Process.Start(new ProcessStartInfo(_engine.Config.ResolvedDataDir) { UseShellExecute = true });
        });
        more.DropDownItems.Add(new ToolStripSeparator());
        more.DropDownItems.Add("設定ファイルを開く", null, (_, _) => OpenConfig());
        more.DropDownItems.Add("設定を読み直す", null, (_, _) => ReloadConfig());
        strip.Items.Add(more);
        strip.Items.Add(new ToolStripSeparator());
        strip.Items.Add("終了", null, (_, _) => ExitThread());

        _tray = new NotifyIcon
        {
            Icon = MakeIcon(),
            Text = "Nazure",
            ContextMenuStrip = strip,
            Visible = true,
        };
        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) OpenSettings(); };

        RefreshMenu();
        _engine.Start();
        StartShowListener();
        if (openPractice) OpenPractice();
        if (openSettings) OpenSettings();
        if (openGuide) OpenGuide();
        else if (!openPractice && !_engine.Config.GuideShown)
        {
            // the first start: show how it works, once
            _engine.Config.GuideShown = true;
            SaveConfig();
            OpenGuide();
        }
    }

    private readonly EventWaitHandle _showSettings = new(false, EventResetMode.AutoReset, Program.ShowSettingsEvent);
    private RegisteredWaitHandle? _showWait;
    private MessageWindow? _window;

    /// <summary>
    /// A hidden window of our own: starting the program a second time shows this one's settings
    /// (the wait ends on another thread, the window brings it back to this one), and when Windows or
    /// the installer asks the program to close, it closes at once.
    /// </summary>
    private void StartShowListener()
    {
        _window = new MessageWindow(ExitThread);
        _showWait = ThreadPool.RegisterWaitForSingleObject(_showSettings,
            (_, _) => _window.Post(OpenSettings), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    private sealed class MessageWindow : NativeWindow
    {
        private const int WM_CLOSE = 0x0010, WM_QUERYENDSESSION = 0x0011, WM_ENDSESSION = 0x0016, WM_APP = 0x8000;
        private readonly Action _close;
        private readonly Queue<Action> _posted = new();

        public MessageWindow(Action close)
        {
            _close = close;
            CreateHandle(new CreateParams { Caption = "Nazure" });
        }

        public void Post(Action a)
        {
            lock (_posted) _posted.Enqueue(a);
            Native.PostMessage(Handle, WM_APP, IntPtr.Zero, IntPtr.Zero);
        }

        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                case WM_APP:
                    while (true)
                    {
                        Action? a;
                        lock (_posted) a = _posted.Count > 0 ? _posted.Dequeue() : null;
                        if (a is null) break;
                        a();
                    }
                    return;
                case WM_QUERYENDSESSION:
                    m.Result = 1;
                    return;
                case WM_ENDSESSION when m.WParam != IntPtr.Zero:
                case WM_CLOSE:
                    _close();
                    return;
            }
            base.WndProc(ref m);
        }
    }

    /// <summary>Saves the settings; a read-only folder keeps them for this run only.</summary>
    private void SaveConfig()
    {
        try
        {
            _engine.Config.Save(_configPath);
        }
        catch
        {
            // read-only folder: keep the setting for this run only
        }
    }

    private void OpenSettings()
    {
        if (_settings is { IsDisposed: false })
        {
            _settings.Activate();
            return;
        }
        _settings = new SettingsWindow(_engine.Config, () => { SaveConfig(); RefreshMenu(); }, OpenGuide, OpenConfig, OpenPractice);
        _settings.ListeningChanged += _ => UpdateSuppress();
        _settings.FormClosed += (_, _) => { _settings = null; UpdateSuppress(); };
        _settings.Show();
    }

    private void OpenGuide()
    {
        if (_guide is { IsDisposed: false })
        {
            _guide.Activate();
            return;
        }
        _guide = new GuideWindow(_engine.Config);
        _guide.FormClosed += (_, _) =>
        {
            _guide = null;
            UpdateSuppress();
        };
        UpdateSuppress();
        _guide.Show();
        _guide.Activate();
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
        if (_settings is { IsDisposed: false, Listening: true }) _settings.OnRaw(e);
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
        // A relative name is looked for first among this person's own files (a model adapted to their
        // hand), then next to the program (the one that ships with it).
        var path = Path.IsPathRooted(name) ? name : Path.Combine(AppConfig.Home, name);
        if (!File.Exists(path)) path = Path.Combine(AppContext.BaseDirectory, name);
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
        if (_settings is { IsDisposed: false, Listening: true })
        {
            _settings.Saw(e);
            return;
        }
        if (_guide is { IsDisposed: false })
        {
            _guide.Saw(e);
            return;
        }
        if (_practice is { IsDisposed: false }) return;
        if (e.Kind == GestureKind.None && e.Custom == null) return;
        long t = e.Points[^1].T;
        if (e.Fired) _lastFired = e;
        var mark = new { type = "judge", t, rule = RuleOf(e), fired = e.Fired, scale = Math.Round(e.Scale, 3) };
        if (e.Fired) Remember(t, mark);
        else if (_recorder.Active) _recorder.Mark(mark);
    }

    private static string RuleOf(StrokeEvent e) => e.Custom?.Key ?? AppConfig.KeyOf(e.Kind);

    private void OnShortcut(string keys, long t) => Remember(t, new { type = "key", t, keys });

    private void ReportWrong()
    {
        if (_lastFired is not { } e)
        {
            _tray.ShowBalloonTip(1500, "Nazure", "まだ何も実行していません。", ToolTipIcon.None);
            return;
        }
        long t = e.Points[^1].T;
        var mark = new { type = "wrong", t, rule = RuleOf(e), scale = Math.Round(e.Scale, 3) };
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
        _tray.ShowBalloonTip(1500, "Nazure", "記録しました。同じ動きで反応しないように学習します。", ToolTipIcon.None);
    }
    private void OpenPractice()
    {
        if (_practice is { IsDisposed: false })
        {
            _practice.Activate();
            return;
        }
        _practice = new PracticeWindow(_recorder, _engine.Config.Gestures);
        UpdateRecording();
        _practice.FormClosed += (_, _) =>
        {
            _practice = null;
            UpdateSuppress();
            UpdateRecording();
        };
        UpdateSuppress();
        _practice.Show();
    }

    /// <summary>No actions run while the guide or practice is open, or a new shape is being drawn.</summary>
    private void UpdateSuppress() => _engine.SuppressActions =
        _guide is { IsDisposed: false } || _practice is { IsDisposed: false } || _settings is { IsDisposed: false, Listening: true };

    private void UpdateRecording() =>
        _recorder.Active = _engine.Config.RecordDaily || _practice is { IsDisposed: false };
    private void ToggleLearn()
    {
        _engine.Config.LearnFromUse = !_engine.Config.LearnFromUse;
        SaveConfig();
        RefreshMenu();
    }

    private void ToggleRecord()
    {
        _engine.Config.RecordDaily = !_engine.Config.RecordDaily;
        SaveConfig();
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
            MessageBox.Show("設定ファイルを読めなかったので、最初の設定で動かします。\n\n" + ex.Message, "Nazure");
            return new AppConfig();
        }
    }

    private void ToggleEnabled()
    {
        _engine.Config.Enabled = !_engine.Config.Enabled;
        SaveConfig();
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
            _settings?.Close(); // it was showing the old settings
            LoadModel();
            RefreshMenu();
            _tray.ShowBalloonTip(1500, "Nazure", "設定を読み直しました。", ToolTipIcon.None);
        }
        catch (Exception ex)
        {
            MessageBox.Show("設定ファイルに間違いがあります。\n\n" + ex.Message, "Nazure");
        }
    }

    private void RefreshMenu()
    {
        _enabledItem.Checked = _engine.Config.Enabled;
        _recordItem.Checked = _engine.Config.RecordDaily;
        _learnItem.Checked = _engine.Config.LearnFromUse;
        // Watch the keyboard only for the shortcuts the gestures stand in for, and only while learning from use.
        _shortcuts.Watch(_engine.Config.AllActions.Select(a => a.Keys ?? "").Where(k => k.Length > 0));
        if (_engine.Config.Enabled && (_engine.Config.LearnFromUse || _engine.Config.RecordDaily)) _shortcuts.Start();
        else _shortcuts.Stop();
        UpdateRecording();
        _tray.Text = _engine.Config.Enabled ? "Nazure（使用中）" : "Nazure（お休み中）";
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
        _showWait?.Unregister(null);
        _showSettings.Dispose();
        _window?.DestroyHandle();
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
