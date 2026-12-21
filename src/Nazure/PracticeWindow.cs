using System.Text.Json;

namespace Nazure;

/// <summary>
/// Practice window for collecting training data (ui/practice.html). Asks for one shape at a time.
/// The person draws on the grey area, then left-clicks (without moving) to say "done": everything
/// moved since the previous click is one attempt, labelled with the shape asked for. Right-click
/// throws the attempt away. What the current rules make of it is saved but never shown, so the
/// person does not start drawing to please them. While this window is open no actions run.
/// </summary>
internal sealed class PracticeWindow : WebWindow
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
        new(GestureKind.LetterS, "S", "保存", "右上から上を左へ回り、真ん中から右へふくらませて左下へ"),
        new(GestureKind.LetterA, "A", "すべて選択", "左下から右上へ、折り返して右下へ（横棒なし）"),
        new(GestureKind.ShakeHorizontal, "横にブルブル", "コピー", "左右に小刻みに振る"),
        new(GestureKind.ShakeVertical, "縦にブルブル", "貼り付け", "上下に小刻みに振る"),
        new(GestureKind.CircleCounterClockwise, "反時計回り 2 周", "元に戻す", "左回りにくるくる 2 周"),
        new(GestureKind.CircleClockwise, "時計回り 2 周", "やり直し", "右回りにくるくる 2 周"),
    ];

    /// <summary>Shapes asked for in turn, this many times each; the window moves on by itself.</summary>
    private static readonly GestureKind[] Round =
        [GestureKind.LetterS, GestureKind.LetterA, GestureKind.LetterV, GestureKind.LetterX, GestureKind.LetterD,
         GestureKind.ChevronLeft, GestureKind.ChevronRight];
    private const int Goal = 8;

    private readonly MotionRecorder _recorder;
    private readonly GestureSettings _settings;
    private readonly int[] _counts = new int[Items.Length];
    private readonly List<Sample> _attempt = new(4096);
    private int _index;
    private long _start;
    private string _result = "";
    private string _tone = "plain";

    public PracticeWindow(MotionRecorder recorder, GestureSettings settings)
        : base("practice.html", "Nazure 練習", new Size(1000, 680))
    {
        _recorder = recorder;
        _settings = settings;
        MinimumSize = new Size(720, 480);
        _index = IndexOf(Round[0]);
        Restart();
    }

    private static int IndexOf(GestureKind k) => Array.FindIndex(Items, i => i.Kind == k);

    private Item Current => Items[_index];

    protected override void OnReady() => SendState();

    private void SendState() => Send(new
    {
        type = "state",
        name = Current.Name,
        does = Current.Does,
        how = Current.How,
        index = _index,
        result = _result,
        tone = _tone,
        items = Items.Select((it, i) => new
        {
            name = it.Name,
            does = it.Does,
            count = _counts[i],
            goal = Round.Contains(it.Kind) ? Goal : (int?)null,
            path = GestureShapes.Path(it.Kind).Select(p => new[] { Math.Round(p.X, 3), Math.Round(p.Y, 3) }),
        }),
    });

    private void ShowItem(int index, string result = "")
    {
        _index = index;
        _result = result;
        _tone = "plain";
        Restart();
        SendState();
    }

    private void Restart()
    {
        _attempt.Clear();
        _start = Environment.TickCount64;
    }

    /// <summary>Every cursor move, from the tray app, while this window is open.</summary>
    public void OnRaw(RawMouse e)
    {
        if (e.Kind != RawKind.Move) return;
        _attempt.Add(new Sample(e.T, e.X, e.Y));
    }

    protected override void OnMessage(JsonElement msg)
    {
        switch (msg.GetProperty("type").GetString())
        {
            case "select":
                int i = msg.GetProperty("index").GetInt32();
                if (i >= 0 && i < Items.Length && i != _index) ShowItem(i);
                break;
            case "next":
                ShowItem((_index + 1) % Items.Length);
                break;
            case "click":
                OnCanvasClick(msg.GetProperty("button").GetString() == "right");
                break;
        }
    }

    private void Say(string text, string tone = "plain")
    {
        _result = text;
        _tone = tone;
        SendState();
    }

    private void OnCanvasClick(bool right)
    {
        long end = Environment.TickCount64;
        if (right)
        {
            if (_attempt.Count > 0) _recorder.Mark(new { type = "discard", start = _start, end });
            Restart();
            Say("捨てました。もう一度どうぞ。");
            return;
        }

        var pts = _attempt.ToList();
        int w = pts.Count == 0 ? 0 : pts.Max(p => p.X) - pts.Min(p => p.X);
        int h = pts.Count == 0 ? 0 : pts.Max(p => p.Y) - pts.Min(p => p.Y);
        var at = Cursor.Position;
        double scale = Native.ScaleAt(at.X, at.Y);
        if (pts.Count < 6 || Math.Max(w, h) < 20 * scale)
        {
            Restart();
            Say("動きが小さすぎるので、記録しませんでした。");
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
        Restart();
        _start = end;

        // Enough of this one: go on to the next shape of the round that still needs drawings.
        if (Round.Contains(Current.Kind) && _counts[_index] >= Goal)
        {
            var next = Round.Select(IndexOf).FirstOrDefault(k => _counts[k] < Goal, -1);
            if (next < 0)
            {
                Say("おわりです。ありがとうございました。窓を閉じてください。", "good");
                return;
            }
            ShowItem(next, $"{Items[next].Name} に進みました。");
            _start = end;
            return;
        }
        // The judgement is saved but not shown: seeing it would make the person draw to please the rules.
        Say($"記録しました（{_counts[_index]} 回目）");
    }
}
