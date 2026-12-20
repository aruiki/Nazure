using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Gushagusha;

/// <summary>
/// Notices when the user presses one of the keyboard shortcuts the gestures stand in for
/// (Ctrl+C, Ctrl+V, Delete ...), typed by hand. Every other key is ignored and nothing typed is kept:
/// only "this shortcut, at this time". Our own key presses (sent by a gesture) are skipped.
/// </summary>
internal sealed class ShortcutWatcher : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100, WM_SYSKEYDOWN = 0x0104;
    private const uint LLKHF_INJECTED = 0x10;

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode, scanCode, flags, time;
        public IntPtr dwExtraInfo;
    }

    private readonly Native.LowLevelMouseProc _proc; // same signature as the keyboard hook
    private IntPtr _hook;
    private HashSet<string> _watched = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Raised on the UI thread with the shortcut's name as written in the settings, e.g. "Ctrl+C".</summary>
    public event Action<string, long>? Used;

    public ShortcutWatcher()
    {
        _proc = HookProc;
    }

    /// <summary>Which shortcuts to notice: the keys of the actions in the settings.</summary>
    public void Watch(IEnumerable<string> keys) =>
        _watched = new HashSet<string>(keys.Select(ShortcutNames.Normalize).Where(k => k.Length > 0), StringComparer.OrdinalIgnoreCase);

    public void Start()
    {
        if (_hook != IntPtr.Zero) return;
        _hook = Native.SetWindowsHookEx(WH_KEYBOARD_LL, _proc, Native.GetModuleHandle(null), 0);
    }

    public void Stop()
    {
        if (_hook == IntPtr.Zero) return;
        Native.UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
    }

    public void Dispose() => Stop();

    private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && (int)wParam is WM_KEYDOWN or WM_SYSKEYDOWN && Used != null)
        {
            try
            {
                var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                if ((k.flags & LLKHF_INJECTED) == 0)
                {
                    string? name = NameOf(k.vkCode);
                    if (name != null)
                    {
                        string combo = ShortcutNames.Normalize(Mods() + name);
                        if (_watched.Contains(combo)) Used(combo, Environment.TickCount64);
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
            }
        }
        return Native.CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    private static bool Down(int vk) => (Native.GetAsyncKeyState(vk) & 0x8000) != 0;

    private static string Mods() =>
        (Down(0x11) ? "Ctrl+" : "") + (Down(0x10) ? "Shift+" : "") + (Down(0x12) ? "Alt+" : "") +
        (Down(0x5B) || Down(0x5C) ? "Win+" : "");

    /// <summary>The main key's name, or null for modifier keys themselves.</summary>
    private static string? NameOf(uint vk) => vk switch
    {
        >= 0x41 and <= 0x5A => ((char)vk).ToString(),
        >= 0x30 and <= 0x39 => ((char)vk).ToString(),
        0x2E => "Delete",
        0x08 => "Backspace",
        0x2C => "PrintScreen",
        0x1B => "Esc",
        0x0D => "Enter",
        0x25 => "Left",
        0x26 => "Up",
        0x27 => "Right",
        0x28 => "Down",
        >= 0x70 and <= 0x7B => "F" + (vk - 0x6F),
        _ => null,
    };
}
