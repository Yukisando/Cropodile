using System.Diagnostics;
using Microsoft.Win32;

namespace Cropodile;

static class SingleInstance
{
    public const string Name = @"Local\Cropodile.SingleInstance";

    // Returns the owned mutex, or null if another Cropodile keeps it for longer than waitMs (an updated copy waits for
    // the old one to exit).
    public static Mutex? Acquire(int waitMs)
    {
        var sw = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                var m = new Mutex(true, Name, out bool created);
                if (created) return m;
                try
                {
                    if (m.WaitOne((int)Math.Max(0, waitMs - sw.ElapsedMilliseconds))) return m;
                }
                catch (AbandonedMutexException) { return m; }
                m.Dispose();
                return null;
            }
            catch (UnauthorizedAccessException) { }
            if (sw.ElapsedMilliseconds >= waitMs) return null;
            Thread.Sleep(200);
        }
    }
}

// "Start with Windows": a Run entry for the current user.
static class Autostart
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "Cropodile";

    public static bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(Name) is string v && v.Trim('"').Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    // Returns an error message, or null when done.
    public static string? Set(bool on)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (on) key.SetValue(Name, $"\"{Environment.ProcessPath}\"");
            else key.DeleteValue(Name, false);
            return null;
        }
        catch (Exception e) { return "Could not change Start with Windows: " + e.Message; }
    }
}
