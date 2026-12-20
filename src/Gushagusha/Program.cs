namespace Gushagusha;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        using var mutex = new Mutex(true, "Gushagusha.SingleInstance", out bool first);
        if (!first) return;

        ApplicationConfiguration.Initialize();
        // --practice opens the practice window straight away.
        Application.Run(new TrayApp(openPractice: args.Contains("--practice")));
    }
}
