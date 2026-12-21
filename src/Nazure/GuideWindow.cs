using System.Text.Json;

namespace Nazure;

/// <summary>
/// How to use it (ui/guide.html): each letter draws itself, over and over. Below, the person can try:
/// while this window is open nothing is run, the window only says what it saw.
/// </summary>
internal sealed class GuideWindow : WebWindow
{
    private readonly AppConfig _config;

    public GuideWindow(AppConfig config) : base("guide.html", "Nazure の使い方", new Size(820, 860))
    {
        _config = config;
        MinimumSize = new Size(560, 480);
    }

    private string LabelOf(string key) => _config.ActionFor(key, null)?.Label ?? "（なし）";

    protected override void OnReady() => Send(new
    {
        type = "state",
        letters = GestureShapes.All.Where(i => GestureShapes.IsLetter(i.Kind)).Select(i => new
        {
            name = i.Name,
            how = i.How,
            label = LabelOf(AppConfig.KeyOf(i.Kind)),
            path = GestureShapes.Path(i.Kind).Select(p => new[] { Math.Round(p.X, 3), Math.Round(p.Y, 3) }),
        }),
        others = GestureShapes.All.Where(i => !GestureShapes.IsLetter(i.Kind) && _config.ActionFor(AppConfig.KeyOf(i.Kind), null) != null)
            .Select(i => new
            {
                name = i.Name,
                label = LabelOf(AppConfig.KeyOf(i.Kind)),
                path = GestureShapes.Path(i.Kind).Select(p => new[] { Math.Round(p.X, 3), Math.Round(p.Y, 3) }),
            }),
        custom = _config.CustomShapes.Select(s => new { name = s.Name, label = LabelOf(s.Key), path = s.Picture }),
    });

    /// <summary>What the engine saw while this window is open.</summary>
    public void Saw(StrokeEvent e)
    {
        string? name = e.Custom?.Name ?? GestureShapes.All.FirstOrDefault(i => i.Kind == e.Kind && e.Kind != GestureKind.None)?.Name;
        if (name == null) return;
        string key = e.Custom?.Key ?? AppConfig.KeyOf(e.Kind);
        Send(new { type = "saw", name, label = _config.ActionFor(key, null)?.Label });
    }

    protected override void OnMessage(JsonElement msg)
    {
        if (msg.GetProperty("type").GetString() == "close") Close();
    }
}
