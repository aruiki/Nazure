namespace Gushagusha;

/// <summary>
/// Practice window for collecting training data. Asks for one shape at a time.
/// The user draws on the grey area, then left-clicks (without moving) to say "done":
/// everything moved since the previous click is one attempt, labelled with the shape asked for.
/// Right-click throws the attempt away. What the current rules make of it is saved but never shown,
/// so the user does not start drawing to please them; it decides neither the cut nor the label. While this window is open no actions run.
/// </summary>
internal sealed class PracticeForm : Form
{
    private sealed record Item(GestureKind Kind, string Name, string Does, string How);

    private static readonly Item[] Items =
    [
        new(GestureKind.LetterC, "C", "コピー", "右上から、上・左・下と回って右下へ"),
        new(GestureKind.LetterV, "V", "貼り付け", "左上から下へ、折り返して右上へ"),
        new(GestureKind.LetterX, "X", "切り取り", "＼ と右下へ → まっすぐ上へ → ／ と左下へ"),
        new(GestureKind.LetterD, "D", "削除", "まっすぐ下ろして、右へ丸くふくらませて上へ戻る"),
        new(GestureKind.ChevronLeft, "＜", "元に戻す", "右上から左へ、折り返して右下へ"),
        new(GestureKind.ChevronRight, "＞", "やり直し", "左上から右へ、折り返して左下へ"),
        new(GestureKind.ShakeHorizontal, "横にブルブル", "コピー", "左右に小刻みに振る"),
        new(GestureKind.ShakeVertical, "縦にブルブル", "貼り付け", "上下に小刻みに振る"),
        new(GestureKind.CircleCounterClockwise, "反時計回り 2 周", "元に戻す", "左回りにくるくる 2 周"),
        new(GestureKind.CircleClockwise, "時計回り 2 周", "やり直し", "右回りにくるくる 2 周"),
    ];

    /// <summary>Shapes asked for in turn, this many times each; the window moves on by itself.</summary>
    private static readonly GestureKind[] Round =
        [GestureKind.LetterV, GestureKind.LetterX, GestureKind.LetterD, GestureKind.ChevronLeft, GestureKind.ChevronRight];
    private const int Goal = 8;

    private readonly MotionRecorder _recorder;
    private readonly GestureSettings _settings;
    private readonly int[] _counts = new int[Items.Length];
    private readonly Label _prompt = new();
    private readonly Label _how = new();
    private readonly Label _result = new();
    private readonly ListBox _list = new();
    private readonly CanvasPanel _canvas = new();
    private readonly List<Sample> _attempt = new(4096);
    private int _index;
    private long _start;

    public PracticeForm(MotionRecorder recorder, GestureSettings settings)
    {
        _recorder = recorder;
        _settings = settings;
        Text = "ぐしゃぐしゃ 練習";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(900, 620);
        Font = new Font("Yu Gothic UI", 11f);
        BackColor = Color.White;

        _prompt.Dock = DockStyle.Top;
        _prompt.Height = 48;
        _prompt.Font = new Font("Yu Gothic UI", 20f, FontStyle.Bold);
        _prompt.Padding = new Padding(16, 8, 0, 0);

        _how.Dock = DockStyle.Top;
        _how.Height = 52;
        _how.Padding = new Padding(18, 0, 0, 0);
        _how.ForeColor = Color.DimGray;

        _list.Dock = DockStyle.Right;
        _list.Width = 230;
        _list.IntegralHeight = false;
        _list.SelectedIndexChanged += (_, _) =>
        {
            if (_list.SelectedIndex >= 0 && _list.SelectedIndex != _index) ShowItem(_list.SelectedIndex);
        };

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 64, Padding = new Padding(16, 10, 16, 10) };
        _result.Dock = DockStyle.Fill;
        _result.Font = new Font("Yu Gothic UI", 12f);
        _result.TextAlign = ContentAlignment.MiddleLeft;
        var next = new Button { Text = "次の形へ →", Dock = DockStyle.Right, Width = 130 };
        next.Click += (_, _) => ShowItem((_index + 1) % Items.Length);
        bottom.Controls.Add(_result);
        bottom.Controls.Add(next);

        _canvas.Dock = DockStyle.Fill;
        _canvas.BackColor = Color.FromArgb(242, 242, 242);
        _canvas.MouseDown += OnCanvasClick;

        Controls.Add(_canvas);
        Controls.Add(_list);
        Controls.Add(bottom);
        Controls.Add(_how);
        Controls.Add(_prompt);

        ShowItem(IndexOf(Round[0]));
    }

    private static int IndexOf(GestureKind k) => Array.FindIndex(Items, i => i.Kind == k);

    private Item Current => Items[_index];

    private void ShowItem(int index)
    {
        _index = index;
        _prompt.Text = $"「{Current.Name}」を描いてください（{Current.Does}）";
        _how.Text = $"書き方：{Current.How}。\n灰色の場所で描いて、描き終わったらその場で左クリック。描き損じたら右クリックで捨てます。";
        _result.ForeColor = Color.DimGray;
        _result.Text = "";
        Restart();
        RefreshList();
    }

    private void Restart()
    {
        _attempt.Clear();
        _start = Environment.TickCount64;
    }

    private void RefreshList()
    {
        _list.BeginUpdate();
        _list.Items.Clear();
        for (int i = 0; i < Items.Length; i++)
            {
            string goal = Round.Contains(Items[i].Kind) ? $" / {Goal}" : "";
            _list.Items.Add($"{Items[i].Name}（{Items[i].Does}）  {_counts[i]}{goal} 回");
        }
        _list.SelectedIndex = _index;
        _list.EndUpdate();
    }

    /// <summary>Every cursor move, from the tray app, while this window is open.</summary>
    public void OnRaw(RawMouse e)
    {
        if (e.Kind != RawKind.Move) return;
        _attempt.Add(new Sample(e.T, e.X, e.Y));
    }

    private void OnCanvasClick(object? sender, MouseEventArgs e)
    {
        long end = Environment.TickCount64;
        if (e.Button == MouseButtons.Right)
        {
            if (_attempt.Count > 0) _recorder.Mark(new { type = "discard", start = _start, end });
            _result.ForeColor = Color.DimGray;
            _result.Text = "捨てました。もう一度どうぞ。";
            Restart();
            return;
        }
        if (e.Button != MouseButtons.Left) return;

        var pts = _attempt.ToList();
        int w = pts.Count == 0 ? 0 : pts.Max(p => p.X) - pts.Min(p => p.X);
        int h = pts.Count == 0 ? 0 : pts.Max(p => p.Y) - pts.Min(p => p.Y);
        var at = Cursor.Position;
        double scale = Native.ScaleAt(at.X, at.Y);
        if (pts.Count < 6 || Math.Max(w, h) < 20 * scale)
        {
            _result.ForeColor = Color.DimGray;
            _result.Text = "動きが小さすぎるので、記録しませんでした。";
            Restart();
            return;
        }

        // For reference only: what the app would have done with this motion.
        var judged = GestureClassifier.Replay(pts, _settings, scale)
            .Where(j => j.Kind != GestureKind.None).Select(j => j.Kind).ToList();
        _recorder.Mark(new
        {
            type = "attempt",
            label = AppConfig.KeyOf(Current.Kind),
            start = _start,
            end,
            scale = Math.Round(scale, 3),
            rule = judged.Select(AppConfig.KeyOf).ToArray(),
        });
        _counts[_index]++;
        RefreshList();

        // The judgement is saved but not shown: seeing it would make the user draw to please the rules.
        _result.ForeColor = Color.DimGray;
        _result.Text = $"記録しました（{_counts[_index]} 回目）";
        Restart();
        _start = end;

        // Enough of this one: go on to the next shape of the round that still needs drawings.
        if (Round.Contains(Current.Kind) && _counts[_index] >= Goal)
        {
            var next = Round.Select(IndexOf).FirstOrDefault(i => _counts[i] < Goal, -1);
            if (next < 0)
            {
                _result.ForeColor = Color.SeaGreen;
                _result.Text = "おわりです。ありがとうございました。窓を閉じてください。";
                return;
            }
            ShowItem(next);
            _start = end;
            _result.Text = $"{Items[next].Name} に進みました。";
        }
    }

    /// <summary>Grey area to draw on. Shows nothing, so nothing on screen nudges how the user draws.</summary>
    private sealed class CanvasPanel : Panel;
}
