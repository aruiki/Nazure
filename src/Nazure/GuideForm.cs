namespace Nazure;

/// <summary>
/// How to use it: each letter is drawn before the person's eyes, over and over. Below, they can try:
/// while this window is open nothing is run, the window only says what it saw.
/// </summary>
internal sealed class GuideForm : Form
{
    private const int Tile = 150;
    private const int Cols = 3;
    private const float DrawSeconds = 1.1f, HoldSeconds = 0.9f;

    private readonly AppConfig _config;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 16 };
    private readonly DateTime _start = DateTime.UtcNow;
    private readonly List<(GestureKind Kind, Panel Canvas)> _tiles = new();
    private readonly Label _tryResult = new();

    public GuideForm(AppConfig config)
    {
        _config = config;
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "Nazure の使い方";
        Icon = AppIcon.Window;
        BackColor = Theme.Back;
        ForeColor = Theme.Text;
        Font = Theme.Body;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;

        var page = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            Padding = new Padding(24, 18, 24, 20),
        };
        page.Controls.Add(new Label { Text = "形を描いて、手を止めるだけ", Font = Theme.Title, AutoSize = true });
        page.Controls.Add(new Label
        {
            Text = "ボタンは押しません。文字やファイルを選んでから、マウスで形を描き、描き終わったら手を止めます。"
                   + "止めた瞬間に、カーソルの横に「コピー」のように出て、その操作が動きます。",
            ForeColor = Theme.SubText,
            AutoSize = true,
            MaximumSize = new Size(Cols * (Tile + 12), 0),
            Margin = new Padding(0, 4, 0, 14),
        });

        var grid = new TableLayoutPanel { ColumnCount = Cols, AutoSize = true, Margin = new Padding(0) };
        foreach (var info in GestureShapes.All.Where(i => GestureShapes.IsLetter(i.Kind)))
            grid.Controls.Add(MakeTile(info));
        page.Controls.Add(grid);

        page.Controls.Add(new Label
        {
            Text = "C 以外の文字は、一度手を止めてから描き始めます。C は移動の流れのまま描けます。\n"
                   + "横にブルブル＝コピー、縦にブルブル＝貼り付け、左回りに 2 周＝元に戻す、右回りに 2 周＝やり直し も使えます。",
            ForeColor = Theme.SubText,
            Font = Theme.Small,
            AutoSize = true,
            MaximumSize = new Size(Cols * (Tile + 12), 0),
            Margin = new Padding(0, 10, 0, 12),
        });

        var tryBox = new Panel
        {
            BackColor = Theme.Card,
            Width = Cols * (Tile + 12) - 12,
            Height = 64,
            Margin = new Padding(0),
        };
        var tryTitle = new Label
        {
            Text = "試しに、この窓の上で描いてみてください（この窓が開いている間は、操作は動きません）",
            Font = Theme.Small,
            ForeColor = Theme.SubText,
            AutoSize = true,
            Location = new Point(14, 9),
        };
        _tryResult.Text = "まだ何も描かれていません";
        _tryResult.Font = Theme.Section;
        _tryResult.AutoSize = true;
        _tryResult.Location = new Point(14, 31);
        tryBox.Controls.Add(tryTitle);
        tryBox.Controls.Add(_tryResult);
        page.Controls.Add(tryBox);

        var close = new Button { Text = "はじめる", AutoSize = true, Padding = new Padding(16, 2, 16, 2), Margin = new Padding(0, 16, 0, 0) };
        close.Click += (_, _) => Close();
        page.Controls.Add(close);
        AcceptButton = close;

        Controls.Add(page);
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        ResumeLayout(false);

        _timer.Tick += (_, _) => { foreach (var (_, c) in _tiles) c.Invalidate(); };
        _timer.Start();
        FormClosed += (_, _) => _timer.Dispose();
    }

    /// <summary>Called with what the engine saw while this window is open.</summary>
    public void Saw(GestureKind kind)
    {
        if (kind == GestureKind.None) return;
        var info = GestureShapes.All.FirstOrDefault(i => i.Kind == kind);
        var action = _config.ActionFor(kind);
        _tryResult.Text = action is null
            ? $"{info?.Name ?? kind.ToString()} を描きました（何も割り当てていません）"
            : $"{info?.Name ?? kind.ToString()} を描きました → {action.Label}";
        _tryResult.ForeColor = Theme.Accent;
    }

    private Control MakeTile(GestureShapes.Info info)
    {
        int index = _tiles.Count;
        var box = new Panel { Width = Tile, Height = Tile + 34, BackColor = Theme.Card, Margin = new Padding(0, 0, 12, 12) };
        var canvas = new DoubleBufferedPanel { Width = Tile, Height = Tile, Location = new Point(0, 0), BackColor = Theme.Card };
        canvas.Paint += (_, e) =>
        {
            // each tile starts a little later than the one before, so they do not all move at once
            double cycle = DrawSeconds + HoldSeconds;
            double t = ((DateTime.UtcNow - _start).TotalSeconds + index * 0.33) % cycle;
            float upTo = (float)Math.Min(1.0, t / DrawSeconds);
            // ease in and out, like a hand
            upTo = upTo * upTo * (3 - 2 * upTo);
            float s = canvas.Width / (float)Tile;
            var r = new RectangleF(24 * s, 18 * s, canvas.Width - 48 * s, canvas.Height - 36 * s);
            GestureShapes.Draw(e.Graphics, info.Kind, r, Color.FromArgb(225, 225, 225), 5f * s);
            GestureShapes.Draw(e.Graphics, info.Kind, r, Theme.Accent, 5f * s, upTo, dot: upTo < 1f);
        };
        var action = _config.ActionFor(info.Kind);
        var label = new Label
        {
            Text = $"{info.Name}　{action?.Label ?? "（なし）"}",
            Font = Theme.Section,
            TextAlign = ContentAlignment.MiddleCenter,
            Location = new Point(0, Tile),
            Size = new Size(Tile, 30),
        };
        box.Controls.Add(canvas);
        box.Controls.Add(label);
        _tiles.Add((info.Kind, canvas));
        return box;
    }

    private sealed class DoubleBufferedPanel : Panel
    {
        public DoubleBufferedPanel() => DoubleBuffered = true;
    }
}
