using System.Diagnostics;
using System.Text;

namespace Cropodile.Capture;

// A top-level window as it was when the snapshot was taken. Bounds are DWM's visible frame (without the invisible
// resize borders and shadow Windows 10/11 add around windows), in physical desktop pixels.
public sealed record WindowInfo(IntPtr Handle, Rectangle Bounds, string Title, string ClassName, uint ProcessId)
{
    // Process name without ".exe" (firefox, claude, explorer), or "" when it cannot be read.
    public string ProcessName => ProcessNameOf(ProcessId);

    public static string ProcessNameOf(uint pid)
    {
        if (pid == 0) return "";
        try { using var p = Process.GetProcessById((int)pid); return p.ProcessName; }
        catch { return ""; }
    }

    // Visible top-level windows, front to back (EnumWindows order is the z-order).
    public static List<WindowInfo> List()
    {
        var list = new List<WindowInfo>();
        uint self = (uint)Environment.ProcessId;
        Native.EnumWindows((h, _) =>
        {
            if (From(h) is { } w && w.ProcessId != self) list.Add(w);
            return true;
        }, IntPtr.Zero);
        return list;
    }

    public static WindowInfo? From(IntPtr h)
    {
        if (h == IntPtr.Zero || !Native.IsWindowVisible(h) || Native.IsIconic(h)) return null;
        if (Native.DwmGetWindowAttribute(h, Native.DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return null;
        long ex = (long)Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE);
        if ((ex & Native.WS_EX_TRANSPARENT) != 0) return null; // click-through overlays (game/GPU overlays) are not targets
        var cls = new StringBuilder(256);
        Native.GetClassName(h, cls, cls.Capacity);
        var className = cls.ToString();
        if (className is "Progman" or "WorkerW") return null; // the desktop itself: clicking it picks the monitor instead
        Rectangle r;
        if (Native.DwmGetWindowAttribute(h, Native.DWMWA_EXTENDED_FRAME_BOUNDS, out Native.RECT f, System.Runtime.InteropServices.Marshal.SizeOf<Native.RECT>()) == 0)
            r = f.ToRectangle();
        else if (Native.GetWindowRect(h, out var wr)) r = wr.ToRectangle();
        else return null;
        if (r.Width < 2 || r.Height < 2) return null;
        var title = new StringBuilder(256);
        Native.GetWindowText(h, title, title.Capacity);
        Native.GetWindowThreadProcessId(h, out uint pid);
        return new WindowInfo(h, r, title.ToString(), className, pid);
    }

    // The front-most window under p.
    public static WindowInfo? At(IReadOnlyList<WindowInfo> windows, Point p) => windows.FirstOrDefault(w => w.Bounds.Contains(p));
}
