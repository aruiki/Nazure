namespace Nazure;

internal static class Program
{
    public const string ShowSettingsEvent = "Nazure.ShowSettings";

    [STAThread]
    private static void Main(string[] args)
    {
        using var mutex = new Mutex(true, "Nazure.SingleInstance", out bool first);
        if (!first)
        {
            // already running: ask that one to show its settings (starting it again from the Start menu)
            using var show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSettingsEvent);
            show.Set();
            return;
        }

        ApplicationConfiguration.Initialize();
        // --practice opens the practice window straight away.
        // --settings and --guide open those windows at start (used by the Start menu entry and the installer).
        Application.Run(new TrayApp(openPractice: args.Contains("--practice"),
            openSettings: args.Contains("--settings"), openGuide: args.Contains("--guide")));
    }
}
