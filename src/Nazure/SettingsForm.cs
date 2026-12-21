using System.Diagnostics;
using System.Reflection;

namespace Nazure;

/// <summary>
/// The settings window: one page, top to bottom, like Windows 11 settings. Every change is saved
/// and used at once (there is no OK button).
/// </summary>
internal sealed class SettingsForm : Form
{
    private const int CardWidth = 640;

    /// <summary>What a motion can be set to do.</summary>
    private sealed record Choice(string Label, string? Keys, string? Run)
    {
        public override string ToString() => Keys is null && Run is null ? Label
            : Run is not null ? $"{Label}" : $"{Label}（{Keys}）";
    }

    private static readonly Choice[] Presets =
    [
        new("コピー", "Ctrl+C", null),
        new("貼り付け", "Ctrl+V", null),
        new("切り取り", "Ctrl+X", null),
        new("削除", "Delete", null),
        new("元に戻す", "Ctrl+Z", null),
        new("やり直し", "Ctrl+Y", null),
        new("すべて選択", "Ctrl+A", null),
        new("保存", "Ctrl+S", null),
        new("戻る", "Alt+Left", null),
        new("進む", "Alt+Right", null),
        new("タブを閉じる", "Ctrl+W", null),
        new("画面の切り取り", null, "ms-screenclip:"),
    ];

    private static readonly Choice None = new("使わない", null, null);
    private static readonly Choice Custom = new("キーを指定…", null, null);

    private readonly AppConfig _config;
    private readonly Action _changed;
    private readonly Action _openGuide;
    private readonly Action _openConfigFile;
    private readonly FlowLayoutPanel _excludedList = new();

    public SettingsForm(AppConfig config, Action changed, Action openGuide, Action openConfigFile)
    {
        _config = config;
        _changed = changed;
        _openGuide = openGuide;
        _openConfigFile = openConfigFile;

        SuspendLayout();
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "Nazure の設定";
        Icon = AppIcon.Window;
        BackColor = Theme.Back;
        ForeColor = Theme.Text;
        Font = Theme.Body;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(CardWidth + 56, 720);
        MinimumSize = new Size(CardWidth + 56 + 16, 400);
        MaximizeBox = false;

        var page = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            Padding = new Padding(24, 16, 24, 24),
        };

        page.Controls.Add(new Label
        {
            Text = "Nazure",
            Font = Theme.Title,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 2),
        });
        page.Controls.Add(new Label
        {
            Text = "決まった形をマウスで描いて手を止めると、その操作が動きます。ボタンは押しません。",
            ForeColor = Theme.SubText,
            AutoSize = true,
            MaximumSize = new Size(CardWidth, 0),
            Margin = new Padding(0, 0, 0, 14),
        });

        // ---- on / off
        var enabled = new ToggleSwitch { On = _config.Enabled };
        enabled.Changed += (_, _) => { _config.Enabled = enabled.On; _changed(); };
        page.Controls.Add(Card(Row("使う", "オフにすると、描いても何も起きません。通知領域のアイコンからも切り替えられます。", enabled)));

        // ---- motions
        page.Controls.Add(SectionTitle("動きと操作"));
        var motions = new List<Control>();
        foreach (var info in GestureShapes.All)
            motions.Add(Row(info.Name, info.How, ActionBox(info.Kind), new ShapeIcon(info.Kind)));
        page.Controls.Add(Card([.. motions]));
        page.Controls.Add(Note("C 以外の文字は、一度手を止めてから描き始めてください。移動の途中で偶然似た形になっても動かないようにするためです。"));

        // ---- when to stay quiet
        page.Controls.Add(SectionTitle("動かさない場面"));
        var fullscreen = new ToggleSwitch { On = _config.IgnoreFullscreen };
        fullscreen.Changed += (_, _) => { _config.IgnoreFullscreen = fullscreen.On; _changed(); };
        var addApp = new Button { Text = "アプリを追加", AutoSize = true, FlatStyle = FlatStyle.System };
        addApp.Click += (_, _) => ShowAppMenu(addApp);
        _excludedList.FlowDirection = FlowDirection.TopDown;
        _excludedList.WrapContents = false;
        _excludedList.AutoSize = true;
        _excludedList.Margin = new Padding(0);
        RefreshExcluded();
        page.Controls.Add(Card(
            Row("全画面のときは動かさない", "ゲームや動画を全画面で見ている間は反応しません。", fullscreen),
            Row("動かさないアプリ", "ここに入れたアプリの上では反応しません。", addApp),
            _excludedList));

        // ---- start and learning
        page.Controls.Add(SectionTitle("そのほか"));
        var startup = new ToggleSwitch { On = AutoStart.Enabled };
        startup.Changed += (_, _) =>
        {
            try { AutoStart.Enabled = startup.On; }
            catch { startup.On = AutoStart.Enabled; }
        };
        var learn = new ToggleSwitch { On = _config.LearnFromUse };
        learn.Changed += (_, _) => { _config.LearnFromUse = learn.On; _changed(); };
        page.Controls.Add(Card(
            Row("Windows の起動時に始める", "パソコンを起動すると、自動で使える状態になります。", startup),
            Row("使った場面から学ぶ", "動いたときと、同じショートカットをキーで押したときの前後数秒のマウスの動きを保存して、"
                + "あなたの描き方に合わせるのに使います。このパソコンの中にだけ保存し、外には送りません。", learn)));

        // ---- links
        var links = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0, 16, 0, 0) };
        links.Controls.Add(Link("使い方を見る", _openGuide));
        links.Controls.Add(Link("設定ファイルを直接開く", _openConfigFile));
        links.Controls.Add(Link("記録の場所を開く", () => Open(_config.ResolvedDataDir)));
        page.Controls.Add(links);
        var version = Assembly.GetExecutingAssembly().GetName().Version;
        page.Controls.Add(new Label
        {
            Text = $"Nazure {version?.ToString(3)}　GPL-2.0",
            ForeColor = Theme.SubText,
            Font = Theme.Small,
            AutoSize = true,
            Margin = new Padding(0, 8, 0, 0),
        });

        Controls.Add(page);
        ResumeLayout(false);
    }

    // ------------------------------------------------------------------ building blocks

    private static Label SectionTitle(string text) => new()
    {
        Text = text,
        Font = Theme.Section,
        AutoSize = true,
        Margin = new Padding(0, 18, 0, 6),
    };

    private static Label Note(string text) => new()
    {
        Text = text,
        ForeColor = Theme.SubText,
        Font = Theme.Small,
        AutoSize = true,
        MaximumSize = new Size(CardWidth, 0),
        Margin = new Padding(2, 6, 0, 0),
    };

    /// <summary>A white box holding rows, with thin lines between them.</summary>
    private static Control Card(params Control[] rows)
    {
        var card = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            BackColor = Theme.Card,
            Width = CardWidth,
            MinimumSize = new Size(CardWidth, 0),
            Margin = new Padding(0),
            Padding = new Padding(0),
        };
        for (int i = 0; i < rows.Length; i++)
        {
            if (i > 0 && rows[i].Height > 0)
                card.Controls.Add(new Panel { Height = 1, Width = CardWidth, BackColor = Theme.Line, Margin = new Padding(0) });
            card.Controls.Add(rows[i]);
        }
        return card;
    }

    /// <summary>One line of a card: optional picture, a name with a line of explanation, and a control on the right.</summary>
    private static Control Row(string title, string? sub, Control right, Control? icon = null)
    {
        var row = new TableLayoutPanel
        {
            ColumnCount = 3,
            RowCount = 1,
            Width = CardWidth,
            MinimumSize = new Size(CardWidth, 0),
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = new Padding(0),
            Padding = new Padding(16, 10, 16, 10),
            BackColor = Theme.Card,
        };
        // fixed columns, so the controls on the right line up from row to row
        const int rightWidth = 222;
        int iconWidth = icon is null ? 0 : 50;
        int textWidth = CardWidth - 32 - iconWidth - rightWidth;
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, iconWidth));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, textWidth));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, rightWidth));
        if (icon is not null)
        {
            icon.Margin = new Padding(0, 0, 14, 0);
            icon.Anchor = AnchorStyles.Left;
            row.Controls.Add(icon, 0, 0);
        }
        var text = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            Margin = new Padding(0),
            Anchor = AnchorStyles.Left,
        };
        text.Controls.Add(new Label { Text = title, AutoSize = true, Margin = new Padding(0) });
        if (!string.IsNullOrEmpty(sub))
            text.Controls.Add(new Label
            {
                Text = sub,
                AutoSize = true,
                MaximumSize = new Size(textWidth - 8, 0),
                ForeColor = Theme.SubText,
                Font = Theme.Small,
                Margin = new Padding(0, 2, 0, 0),
            });
        row.Controls.Add(text, 1, 0);
        right.Anchor = AnchorStyles.Right;
        right.Margin = new Padding(12, 0, 0, 0);
        row.Controls.Add(right, 2, 0);
        return row;
    }

    private static LinkLabel Link(string text, Action click)
    {
        var l = new LinkLabel
        {
            Text = text,
            AutoSize = true,
            LinkColor = Theme.Accent,
            ActiveLinkColor = Theme.Accent,
            LinkBehavior = LinkBehavior.HoverUnderline,
            Margin = new Padding(0, 0, 20, 0),
        };
        l.LinkClicked += (_, _) => click();
        return l;
    }

    private static void Open(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch
        {
            // nothing to open
        }
    }

    // ------------------------------------------------------------------ what each motion does

    private ComboBox ActionBox(GestureKind kind)
    {
        var box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 210, FlatStyle = FlatStyle.System };
        string key = AppConfig.KeyOf(kind);
        Choice current = _config.ActionFor(kind) is { } a ? Find(a) : None;
        void Fill()
        {
            box.Items.Clear();
            foreach (var p in Presets) box.Items.Add(p);
            if (current != None && !Presets.Contains(current)) box.Items.Add(current);
            box.Items.Add(None);
            box.Items.Add(Custom);
            box.SelectedItem = current;
        }
        Fill();
        box.SelectionChangeCommitted += (_, _) =>
        {
            var pick = (Choice)box.SelectedItem!;
            if (pick == Custom)
            {
                using var dlg = new KeyCaptureForm();
                if (dlg.ShowDialog(this) != DialogResult.OK)
                {
                    box.SelectedItem = current;
                    return;
                }
                pick = new Choice(dlg.Label, dlg.Keys, null);
            }
            current = pick;
            if (pick == None) _config.Actions.Remove(key);
            else _config.Actions[key] = new GestureAction { Label = pick.Label, Keys = pick.Keys, Run = pick.Run };
            Fill();
            _changed();
        };
        return box;
    }

    private static Choice Find(GestureAction a)
    {
        var keys = string.IsNullOrWhiteSpace(a.Keys) ? null : ShortcutNames.Normalize(a.Keys);
        var run = string.IsNullOrWhiteSpace(a.Run) ? null : a.Run;
        return Presets.FirstOrDefault(p => p.Keys == keys && p.Run == run && p.Label == a.Label)
               ?? new Choice(a.Label, keys, run);
    }

    // ------------------------------------------------------------------ apps where it stays quiet

    private void RefreshExcluded()
    {
        _excludedList.SuspendLayout();
        _excludedList.Controls.Clear();
        foreach (var name in _config.ExcludedApps.ToList())
        {
            var remove = new Button { Text = "外す", AutoSize = true, FlatStyle = FlatStyle.System };
            remove.Click += (_, _) =>
            {
                _config.ExcludedApps.Remove(name);
                RefreshExcluded();
                _changed();
            };
            var row = Row(name, null, remove);
            row.Padding = new Padding(66, 4, 16, 4);
            _excludedList.Controls.Add(row);
        }
        _excludedList.ResumeLayout();
    }

    /// <summary>Offers the apps that have a window open now; or any program file.</summary>
    private void ShowAppMenu(Control anchor)
    {
        var menu = new ContextMenuStrip { Font = Theme.Body };
        var names = Process.GetProcesses()
            .Where(p => { try { return p.MainWindowHandle != IntPtr.Zero && p.Id != Environment.ProcessId; } catch { return false; } })
            .Select(p => p.ProcessName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(n => !_config.ExcludedApps.Contains(n, StringComparer.OrdinalIgnoreCase))
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase);
        foreach (var n in names)
            menu.Items.Add(n, null, (_, _) => AddApp(n));
        if (menu.Items.Count > 0) menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("プログラムのファイルを選ぶ…", null, (_, _) =>
        {
            using var dlg = new OpenFileDialog { Filter = "プログラム (*.exe)|*.exe", Title = "動かさないアプリを選ぶ" };
            if (dlg.ShowDialog(this) == DialogResult.OK) AddApp(Path.GetFileNameWithoutExtension(dlg.FileName));
        });
        menu.Show(anchor, new Point(0, anchor.Height));
    }

    private void AddApp(string name)
    {
        if (_config.ExcludedApps.Contains(name, StringComparer.OrdinalIgnoreCase)) return;
        _config.ExcludedApps.Add(name);
        RefreshExcluded();
        _changed();
    }
}

/// <summary>Asks for a key combination by having it pressed, and a short name to show.</summary>
internal sealed class KeyCaptureForm : Form
{
    private readonly Label _keys = new();
    private readonly TextBox _label = new();
    private readonly Button _ok = new();

    public KeyCaptureForm()
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "キーを指定";
        Font = Theme.Body;
        BackColor = Theme.Card;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(420, 230);
        KeyPreview = true;

        var layout = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, Padding = new Padding(20), WrapContents = false };
        layout.Controls.Add(new Label { Text = "送りたいキーを、いま押してください。", AutoSize = true });
        _keys.Text = "（まだ押されていません）";
        _keys.Font = Theme.Section;
        _keys.ForeColor = Theme.SubText;
        _keys.AutoSize = true;
        _keys.Margin = new Padding(0, 8, 0, 14);
        layout.Controls.Add(_keys);
        layout.Controls.Add(new Label { Text = "動いたときに出す名前", AutoSize = true });
        _label.Width = 360;
        _label.Margin = new Padding(0, 4, 0, 14);
        layout.Controls.Add(_label);
        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0) };
        _ok.Text = "決める";
        _ok.Enabled = false;
        _ok.AutoSize = true;
        _ok.DialogResult = DialogResult.OK;
        var cancel = new Button { Text = "やめる", AutoSize = true, DialogResult = DialogResult.Cancel };
        buttons.Controls.Add(_ok);
        buttons.Controls.Add(cancel);
        layout.Controls.Add(buttons);
        Controls.Add(layout);
        CancelButton = cancel;
        ResumeLayout(false);
    }

    public string Keys { get; private set; } = "";
    public string Label => string.IsNullOrWhiteSpace(_label.Text) ? Keys : _label.Text.Trim();

    protected override bool ProcessCmdKey(ref Message msg, System.Windows.Forms.Keys keyData)
    {
        // While the name box has focus, typing goes there (only Enter / Esc are handled).
        if (_label.Focused) return base.ProcessCmdKey(ref msg, keyData);
        var code = keyData & System.Windows.Forms.Keys.KeyCode;
        if (code is System.Windows.Forms.Keys.ControlKey or System.Windows.Forms.Keys.ShiftKey
            or System.Windows.Forms.Keys.Menu or System.Windows.Forms.Keys.LWin or System.Windows.Forms.Keys.RWin)
            return true;
        var parts = new List<string>();
        if (keyData.HasFlag(System.Windows.Forms.Keys.Control)) parts.Add("Ctrl");
        if (keyData.HasFlag(System.Windows.Forms.Keys.Shift)) parts.Add("Shift");
        if (keyData.HasFlag(System.Windows.Forms.Keys.Alt)) parts.Add("Alt");
        parts.Add(code switch
        {
            >= System.Windows.Forms.Keys.D0 and <= System.Windows.Forms.Keys.D9 => ((char)('0' + (code - System.Windows.Forms.Keys.D0))).ToString(),
            System.Windows.Forms.Keys.Escape when parts.Count == 0 => "",
            _ => code.ToString(),
        });
        if (parts[^1] == "") return base.ProcessCmdKey(ref msg, keyData); // a plain Esc closes the window
        Keys = ShortcutNames.Normalize(string.Join("+", parts));
        _keys.Text = Keys;
        _keys.ForeColor = Theme.Text;
        _ok.Enabled = true;
        _label.Focus();
        return true;
    }
}
