namespace Nazure;

/// <summary>The program's own icon (app.ico, built into Nazure.exe), for window title bars.</summary>
internal static class AppIcon
{
    private static Icon? _window;

    public static Icon? Window => _window ??= Environment.ProcessPath is { } p ? Icon.ExtractAssociatedIcon(p) : null;
}
