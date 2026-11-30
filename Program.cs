namespace Cropodile;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        // Per-Monitor V2 DPI awareness (from <ApplicationHighDpiMode>) is set here, before any window or screen call.
        ApplicationConfiguration.Initialize();
        if (args.Length == 2 && args[0] == Updater.FinishFlag) { Updater.FinishUpdate(args[1]); return; }
        bool relaunch = args.Contains(Updater.RelaunchFlag, StringComparer.OrdinalIgnoreCase);
        var mutex = SingleInstance.Acquire(relaunch ? 6000 : 0);
        if (mutex == null) return;
        try
        {
            Application.Run(new TrayApp(args.Contains("--settings", StringComparer.OrdinalIgnoreCase)));
        }
        finally
        {
            try { mutex.ReleaseMutex(); } catch { }
            mutex.Dispose();
        }
    }
}
