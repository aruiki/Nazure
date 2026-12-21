namespace Nazure;

internal static class Program
{
    public const string ShowSettingsEvent = "Nazure.ShowSettings";

    [STAThread]
    private static void Main(string[] args)
    {
        // For development: --preview-settings <config.json> shows only the settings window, beside a
        // running copy, changing only that file.
        int preview = Array.IndexOf(args, "--preview-settings");
        if (preview >= 0 && preview + 1 < args.Length)
        {
            ApplicationConfiguration.Initialize();
            var path = args[preview + 1];
            var config = AppConfig.Load(path);
            var window = Environment.GetEnvironmentVariable("NAZURE_PREVIEW_WINDOW");
            Form form = window switch
            {
                "guide" => new GuideWindow(config),
                "practice" => new PracticeWindow(new MotionRecorder(Path.GetTempPath()), config.Gestures),
                _ => new SettingsWindow(config, () => config.Save(path), () => { }, () => { }, () => { }),
            };
            Application.Run(form);
            return;
        }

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
