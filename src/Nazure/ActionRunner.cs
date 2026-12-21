using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Nazure;

internal static class ActionRunner
{
    private static readonly HashSet<Keys> ExtendedKeys =
    [
        Keys.Delete, Keys.Insert, Keys.Home, Keys.End, Keys.PageUp, Keys.PageDown,
        Keys.Left, Keys.Right, Keys.Up, Keys.Down, Keys.LWin, Keys.RWin, Keys.Apps,
        Keys.PrintScreen, Keys.Divide, Keys.NumLock,
        Keys.VolumeUp, Keys.VolumeDown, Keys.VolumeMute,
        Keys.MediaPlayPause, Keys.MediaNextTrack, Keys.MediaPreviousTrack, Keys.MediaStop,
        Keys.BrowserBack, Keys.BrowserForward, Keys.BrowserRefresh,
    ];

    public static void Run(GestureAction action)
    {
        if (!string.IsNullOrWhiteSpace(action.Run))
        {
            Process.Start(new ProcessStartInfo(action.Run.Trim().Trim('"')) { UseShellExecute = true });
            return;
        }
        if (!string.IsNullOrEmpty(action.Text))
        {
            SendText(action.Text);
            return;
        }
        if (!string.IsNullOrWhiteSpace(action.Keys))
            for (int i = 0, n = Math.Clamp(action.Repeat ?? 1, 1, 20); i < n; i++)
                SendCombo(action.Keys);
    }

    /// <summary>Types text as Unicode characters; a line break presses Enter, a tab presses Tab.</summary>
    public static void SendText(string text)
    {
        var inputs = new List<Native.INPUT>();
        foreach (var ch in text.Replace("\r\n", "\n"))
        {
            if (ch == '\n' || ch == '\t')
            {
                var k = ch == '\n' ? Keys.Enter : Keys.Tab;
                inputs.Add(Key(k, up: false));
                inputs.Add(Key(k, up: true));
                continue;
            }
            inputs.Add(Unicode(ch, up: false));
            inputs.Add(Unicode(ch, up: true));
        }
        var arr = inputs.ToArray();
        if (arr.Length > 0) Native.SendInput((uint)arr.Length, arr, Marshal.SizeOf<Native.INPUT>());
    }

    private static Native.INPUT Unicode(char ch, bool up) => new()
    {
        type = Native.INPUT_KEYBOARD,
        U = new Native.InputUnion
        {
            ki = new Native.KEYBDINPUT
            {
                wScan = ch,
                dwFlags = Native.KEYEVENTF_UNICODE | (up ? Native.KEYEVENTF_KEYUP : 0),
            },
        },
    };

    /// <summary>Parses "Ctrl+Shift+Z" style text into virtual keys.</summary>
    public static List<Keys> Parse(string combo)
    {
        var result = new List<Keys>();
        foreach (var raw in combo.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var name = raw.ToLowerInvariant();
            Keys k = name switch
            {
                "ctrl" or "control" => Keys.ControlKey,
                "shift" => Keys.ShiftKey,
                "alt" => Keys.Menu,
                "win" or "windows" => Keys.LWin,
                "del" => Keys.Delete,
                "esc" => Keys.Escape,
                "enter" => Keys.Enter,
                _ when raw.Length == 1 && char.IsDigit(raw[0]) => Keys.D0 + (raw[0] - '0'),
                _ => Enum.TryParse<Keys>(raw, true, out var parsed)
                    ? parsed
                    : throw new FormatException($"知らないキー名です: {raw}"),
            };
            result.Add(k);
        }
        return result;
    }

    public static void SendCombo(string combo)
    {
        var keys = Parse(combo);
        var inputs = new List<Native.INPUT>();
        foreach (var k in keys) inputs.Add(Key(k, up: false));
        for (int i = keys.Count - 1; i >= 0; i--) inputs.Add(Key(keys[i], up: true));
        var arr = inputs.ToArray();
        Native.SendInput((uint)arr.Length, arr, Marshal.SizeOf<Native.INPUT>());
    }

    private static Native.INPUT Key(Keys k, bool up)
    {
        uint flags = 0;
        if (ExtendedKeys.Contains(k)) flags |= Native.KEYEVENTF_EXTENDEDKEY;
        if (up) flags |= Native.KEYEVENTF_KEYUP;
        return new Native.INPUT
        {
            type = Native.INPUT_KEYBOARD,
            U = new Native.InputUnion
            {
                ki = new Native.KEYBDINPUT { wVk = (ushort)k, dwFlags = flags },
            },
        };
    }
}
