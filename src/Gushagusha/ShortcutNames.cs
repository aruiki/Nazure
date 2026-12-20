namespace Gushagusha;

/// <summary>Writes shortcut names one way, so settings and key presses can be compared.</summary>
public static class ShortcutNames
{
    /// <summary>"ctrl + c", "Ctrl+C" and "Control+C" all become "Ctrl+C"; "Del" becomes "Delete".</summary>
    public static string Normalize(string keys)
    {
        var parts = keys.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) return "";
        string Canon(string p) => p.ToLowerInvariant() switch
        {
            "ctrl" or "control" => "Ctrl",
            "shift" => "Shift",
            "alt" => "Alt",
            "win" or "windows" => "Win",
            "del" or "delete" => "Delete",
            "esc" or "escape" => "Esc",
            "back" or "backspace" => "Backspace",
            "enter" or "return" => "Enter",
            _ => p.Length == 1 ? p.ToUpperInvariant() : char.ToUpperInvariant(p[0]) + p[1..].ToLowerInvariant(),
        };
        var mods = parts[..^1].Select(Canon).OrderBy(m => Array.IndexOf(["Ctrl", "Shift", "Alt", "Win"], m));
        return string.Join("+", mods.Append(Canon(parts[^1])));
    }
}
