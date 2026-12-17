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

    // The exe was moved: the Run entry still points at the old place, so Windows silently starts nothing at sign-in.
    // Point it at this copy, but only when the old file is gone (a second copy elsewhere, like a dev build, must not
    // take the entry over).
    public static void Repair()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (key?.GetValue(Name) is not string v) return;
            var old = v.Trim().Trim('"');
            if (old.Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase) || File.Exists(old)) return;
            key.SetValue(Name, $"\"{Environment.ProcessPath}\"");
        }
        catch { }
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

// Uninstall: everything Cropodile put on this PC, except the screenshots and clips (they are the user's).
//   - the "Start with Windows" Run entry,
//   - its settings (%APPDATA%\Cropodile),
//   - its temp folder (%TEMP%\Cropodile: kept text grabs, clips in progress),
//   - the exe itself, and the .new / .old update leftovers next to it.
// A running exe cannot delete itself, so a hidden PowerShell waits for this process to exit, then removes the files.
static class Uninstaller
{
    public static string ExePath => Environment.ProcessPath!;
    public static string SettingsDir => Path.GetDirectoryName(Config.FilePath)!;
    static string TempDir => Path.Combine(Path.GetTempPath(), "Cropodile");

    // Returns an error message, or null when the cleanup is under way (the caller then quits).
    public static string? Run()
    {
        Autostart.Set(false);
        // A config path from CROPODILE_CONFIG (tests) may sit in a shared folder: then only the file goes.
        bool ownDir = Environment.GetEnvironmentVariable("CROPODILE_CONFIG") is not { Length: > 0 };
        try { if (ownDir) Directory.Delete(SettingsDir, true); else File.Delete(Config.FilePath); } catch { }
        try { Directory.Delete(TempDir, true); } catch { }

        static string Q(string s) => "'" + s.Replace("'", "''") + "'";
        var exe = ExePath;
        var script =
            $"try {{ Wait-Process -Id {Environment.ProcessId} -Timeout 30 -ErrorAction SilentlyContinue }} catch {{}}; " +
            $"foreach ($i in 1..20) {{ Remove-Item -LiteralPath {Q(exe)} -Force -ErrorAction SilentlyContinue; " +
            $"if (-not (Test-Path -LiteralPath {Q(exe)})) {{ break }}; Start-Sleep -Milliseconds 250 }}; " +
            $"Remove-Item -LiteralPath {Q(exe + ".new")},{Q(exe + ".old")} -Force -ErrorAction SilentlyContinue; " +
            $"Remove-Item -LiteralPath {Q(TempDir)} -Recurse -Force -ErrorAction SilentlyContinue";
        try
        {
            var psi = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden };
            foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-WindowStyle", "Hidden", "-Command", script })
                psi.ArgumentList.Add(a);
            Process.Start(psi)?.Dispose();
            return null;
        }
        catch (Exception e)
        {
            return $"Settings and startup entry are removed, but Cropodile.exe could not delete itself ({e.Message}). Delete {exe} by hand after closing Cropodile.";
        }
    }
}
