using System.Diagnostics;
using System.Reflection;
using System.Text.Json;

namespace Nazure;

/// <summary>
/// The settings window (ui/settings.html): one page like Windows 11 Settings. Every change is saved
/// and used at once. Also where the person registers their own shapes, by drawing them.
/// </summary>
internal sealed class SettingsWindow : WebWindow
{
    private readonly AppConfig _config;
    private readonly Action _changed;
    private readonly Action _openGuide, _openConfigFile, _openPractice;
    private readonly System.Windows.Forms.Timer _settle = new() { Interval = 60 };
    private StrokeEvent? _candidate;
    private long _lastMove;

    public SettingsWindow(AppConfig config, Action changed, Action openGuide, Action openConfigFile, Action openPractice)
        : base("settings.html", "Nazure の設定", new Size(820, 860))
    {
        _config = config;
        _changed = changed;
        _openGuide = openGuide;
        _openConfigFile = openConfigFile;
        _openPractice = openPractice;
        MinimumSize = new Size(560, 420);
        _settle.Tick += (_, _) => Settle();
        FormClosed += (_, _) => { _settle.Dispose(); Listening = false; };
    }

    /// <summary>The page is waiting for drawings of a new shape: no actions run meanwhile.</summary>
    public bool Listening { get; private set; }

    public event Action<bool>? ListeningChanged;

    // ------------------------------------------------------------------ what the page shows

    private static object Dto(GestureAction a) => new { a.Label, a.Keys, a.Run, a.Text, a.Repeat, off = a.Off ? true : (bool?)null };

    private static GestureAction? FromDto(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object) return null;
        string? Str(string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        int? repeat = e.TryGetProperty("repeat", out var r) && r.ValueKind == JsonValueKind.Number ? r.GetInt32() : null;
        var a = new GestureAction { Label = Str("label") ?? "", Keys = Str("keys"), Run = Str("run"), Text = Str("text"), Repeat = repeat };
        return a.IsEmpty ? null : a;
    }

    private static GestureAction K(string label, string keys, int? repeat = null) => new() { Label = label, Keys = keys, Repeat = repeat };

    private static readonly GestureAction[] Common =
    [
        K("コピー", "Ctrl+C"), K("貼り付け", "Ctrl+V"), K("切り取り", "Ctrl+X"), K("削除", "Delete"),
        K("元に戻す", "Ctrl+Z"), K("やり直し", "Ctrl+Y"), K("すべて選択", "Ctrl+A"), K("保存", "Ctrl+S"),
        K("検索", "Ctrl+F"),
    ];

    private static readonly (string Group, GestureAction[] Items)[] Groups =
    [
        ("ブラウザ", [
            K("戻る", "Alt+Left"), K("進む", "Alt+Right"), K("新しいタブ", "Ctrl+T"), K("タブを閉じる", "Ctrl+W"),
            K("閉じたタブを開き直す", "Ctrl+Shift+T"), K("次のタブ", "Ctrl+Tab"), K("前のタブ", "Ctrl+Shift+Tab"),
            K("読み込み直す", "F5"),
        ]),
        ("画面とウィンドウ", [
            new() { Label = "画面の切り取り（スクショ）", Run = "ms-screenclip:" },
            K("画面全体を保存", "Win+PrintScreen"), K("デスクトップを表示", "Win+D"), K("ウィンドウを最小化", "Win+Down"),
            K("前のウィンドウに切り替え", "Alt+Tab"), K("ウィンドウの一覧", "Win+Tab"), K("ウィンドウを閉じる", "Alt+F4"),
            K("エクスプローラーを開く", "Win+E"),
        ]),
        ("音と音楽", [
            K("再生・一時停止", "MediaPlayPause"), K("次の曲", "MediaNextTrack"), K("前の曲", "MediaPreviousTrack"),
            K("音量を上げる", "VolumeUp", 5), K("音量を下げる", "VolumeDown", 5), K("音を消す・戻す", "VolumeMute"),
        ]),
    ];

    private void SendState()
    {
        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3);
        Send(new
        {
            type = "state",
            version,
            enabled = _config.Enabled,
            ignoreFullscreen = _config.IgnoreFullscreen,
            learnFromUse = _config.LearnFromUse,
            startup = AutoStart.Enabled,
            excluded = _config.ExcludedApps,
            shapes = GestureShapes.All.Select(i => new
            {
                key = AppConfig.KeyOf(i.Kind),
                name = i.Name,
                how = i.How,
                path = GestureShapes.Path(i.Kind).Select(p => new[] { Math.Round(p.X, 3), Math.Round(p.Y, 3) }),
            }),
            custom = _config.CustomShapes.Select(s => new
            {
                key = s.Key,
                id = s.Id,
                name = s.Name,
                arrows = s.Sequences.Select(CustomShapes.Show),
                picture = s.Picture,
                perHour = Math.Round(s.Sequences.Sum(CustomShapes.EverydayPerHour), 3),
            }),
            actions = _config.Actions.ToDictionary(kv => kv.Key, kv => Dto(kv.Value)),
            own = _config.Apps.ToDictionary(kv => kv.Key, kv => kv.Value.ToDictionary(x => x.Key, x => Dto(x.Value))),
            menu = new
            {
                common = Common.Select(Dto),
                groups = Groups.Select(g => new { name = g.Group, items = g.Items.Select(Dto) }),
            },
        });
    }

    protected override void OnReady() => SendState();

    // ------------------------------------------------------------------ what the page asks for

    protected override void OnMessage(JsonElement msg)
    {
        string type = msg.GetProperty("type").GetString() ?? "";
        string? Str(string n) => msg.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        bool Bool(string n) => msg.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.True;
        switch (type)
        {
            case "set":
                bool value = Bool("value");
                switch (Str("name"))
                {
                    case "enabled": _config.Enabled = value; break;
                    case "ignoreFullscreen": _config.IgnoreFullscreen = value; break;
                    case "learnFromUse": _config.LearnFromUse = value; break;
                    case "startup":
                        try { AutoStart.Enabled = value; } catch { /* shown as it is below */ }
                        break;
                }
                _changed();
                SendState();
                break;

            case "action":
                SetAction(Str("app"), Str("key")!, msg.TryGetProperty("action", out var a) ? FromDto(a) : null, Bool("inherit"));
                break;

            case "pickFile":
            {
                using var dlg = new OpenFileDialog { Title = "開くものを選ぶ", Filter = "すべてのファイル (*.*)|*.*|プログラム (*.exe)|*.exe", DereferenceLinks = false };
                if (dlg.ShowDialog(this) == DialogResult.OK)
                    Reply(msg, new GestureAction { Label = Path.GetFileNameWithoutExtension(dlg.FileName), Run = dlg.FileName });
                break;
            }

            case "pickFolder":
            {
                using var dlg = new FolderBrowserDialog { Description = "開くフォルダーを選ぶ", UseDescriptionForTitle = true };
                if (dlg.ShowDialog(this) == DialogResult.OK)
                    Reply(msg, new GestureAction { Label = new DirectoryInfo(dlg.SelectedPath).Name, Run = dlg.SelectedPath });
                break;
            }

            case "openApps":
                Send(new { type = "openApps", purpose = Str("purpose"), names = OpenApps() });
                break;

            case "pickProgram":
            {
                using var dlg = new OpenFileDialog { Filter = "プログラム (*.exe)|*.exe", Title = "アプリを選ぶ" };
                if (dlg.ShowDialog(this) == DialogResult.OK)
                    Send(new { type = "program", purpose = Str("purpose"), name = Path.GetFileNameWithoutExtension(dlg.FileName) });
                break;
            }

            case "exclude":
            {
                var name = Str("name")!;
                if (Bool("add"))
                {
                    if (!_config.ExcludedApps.Contains(name, StringComparer.OrdinalIgnoreCase)) _config.ExcludedApps.Add(name);
                }
                else _config.ExcludedApps.RemoveAll(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
                _changed();
                SendState();
                break;
            }

            case "appAdd":
            {
                var name = Str("name")!;
                if (_config.OwnActions(name) == null) { _config.Apps[name] = new(); _changed(); }
                SendState();
                break;
            }

            case "appRemove":
            {
                var name = Path.GetFileNameWithoutExtension(Str("name")!);
                foreach (var k in _config.Apps.Keys.Where(k => string.Equals(Path.GetFileNameWithoutExtension(k), name, StringComparison.OrdinalIgnoreCase)).ToList())
                    _config.Apps.Remove(k);
                _changed();
                SendState();
                break;
            }

            case "link":
                switch (Str("what"))
                {
                    case "guide": _openGuide(); break;
                    case "practice": _openPractice(); break;
                    case "config": _openConfigFile(); break;
                    case "data": Open(_config.ResolvedDataDir); break;
                    case "github": Open("https://github.com/aruiki/Nazure"); break;
                }
                break;

            case "listen":
                Listening = Bool("on");
                _candidate = null;
                ListeningChanged?.Invoke(Listening);
                break;

            case "saveShape":
                SaveShape(msg);
                break;

            case "deleteShape":
            {
                var id = Str("id");
                var shape = _config.CustomShapes.FirstOrDefault(s => s.Id == id);
                if (shape != null)
                {
                    _config.CustomShapes.Remove(shape);
                    _config.Actions.Remove(shape.Key);
                    foreach (var own in _config.Apps.Values) own.Remove(shape.Key);
                    _changed();
                }
                SendState();
                break;
            }
        }
    }

    /// <summary>The page asked for a file or folder for a motion: set it, or hand it back to a dialog on the page.</summary>
    private void Reply(JsonElement msg, GestureAction action)
    {
        string? app = msg.TryGetProperty("app", out var a) && a.ValueKind == JsonValueKind.String ? a.GetString() : null;
        string? key = msg.TryGetProperty("key", out var k) && k.ValueKind == JsonValueKind.String ? k.GetString() : null;
        if (key != null) SetAction(app, key, action, false);
        else Send(new { type = "picked", action = Dto(action) });
    }

    private void SetAction(string? app, string key, GestureAction? action, bool inherit)
    {
        if (app == null)
        {
            if (action == null) _config.Actions.Remove(key);
            else _config.Actions[key] = action;
        }
        else
        {
            var own = _config.OwnActions(app);
            if (own == null) _config.Apps[app] = own = new();
            if (inherit) own.Remove(key);
            else own[key] = action ?? new GestureAction { Off = true };
        }
        _changed();
        SendState();
    }

    private static IEnumerable<string> OpenApps() => Process.GetProcesses()
        .Where(p => { try { return p.MainWindowHandle != IntPtr.Zero && p.Id != Environment.ProcessId; } catch { return false; } })
        .Select(p => p.ProcessName)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
        .ToList();

    private static void Open(string path)
    {
        try
        {
            if (!path.StartsWith("https://")) Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch
        {
            // nothing to open
        }
    }

    // ------------------------------------------------------------------ registering a shape

    /// <summary>Every cursor move while the page is waiting for drawings.</summary>
    public void OnRaw(RawMouse e)
    {
        if (e.Kind == RawKind.Move) _lastMove = e.T;
    }

    /// <summary>The engine judged a rest. A drawing counts once the hand has really stopped (not a short pause).</summary>
    public void Saw(StrokeEvent e)
    {
        if (!Listening || e.Piece == null) return;
        _candidate = e;
        _settle.Start();
    }

    private void Settle()
    {
        if (_candidate is not { Piece: { } piece } e) { _settle.Stop(); return; }
        if (Environment.TickCount64 - _lastMove < CustomShapes.StillMs) return; // still moving or paused briefly
        _settle.Stop();
        _candidate = null;
        var (seq, side) = CustomShapes.Directions(piece, e.Scale);
        string? builtin = e.Kind == GestureKind.None ? null : GestureShapes.All.FirstOrDefault(i => i.Kind == e.Kind)?.Name;
        var same = _config.CustomShapes.FirstOrDefault(s => s.Sequences.Contains(seq));
        Send(new
        {
            type = "drawn",
            seq,
            arrows = CustomShapes.Show(seq),
            side = Math.Round(side),
            picture = CustomShapes.Normalise(piece),
            builtin,
            sameAs = same?.Name,
            perHour = seq.Length >= 2 ? Math.Round(CustomShapes.EverydayPerHour(seq), 3) : (double?)null,
            noData = !CustomShapes.HaveEverydayData,
        });
    }

    private void SaveShape(JsonElement msg)
    {
        var shape = new CustomShape
        {
            Name = msg.GetProperty("name").GetString() ?? "",
            Sequences = msg.GetProperty("sequences").EnumerateArray().Select(x => x.GetString()!).Distinct().ToList(),
            MinSide = msg.GetProperty("minSide").GetDouble(),
            Picture = msg.GetProperty("picture").EnumerateArray()
                .Select(p => new[] { (float)p[0].GetDouble(), (float)p[1].GetDouble() }).ToList(),
        };
        _config.CustomShapes.Add(shape);
        if (msg.TryGetProperty("action", out var a) && FromDto(a) is { } action) _config.Actions[shape.Key] = action;
        _changed();
        SendState();
    }
}
