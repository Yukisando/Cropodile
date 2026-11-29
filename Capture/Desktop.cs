namespace Cropodile.Capture;

// One monitor in desktop coordinates. Everything in Cropodile is in physical pixels: the process is Per-Monitor V2
// aware, so Windows reports real pixel positions for every monitor whatever its scaling, and the left monitor of a
// layout simply has negative X. Dpi is only used to size the overlay's own drawings (magnifier, labels).
public sealed record Monitor(string Device, Rectangle Bounds, Rectangle WorkArea, int Dpi, bool Primary)
{
    public float Scale => Dpi / 96f;
}

// The monitor layout and the coordinate maths, kept pure so it can be tested with any layout (see tests/).
public sealed class DesktopLayout
{
    public IReadOnlyList<Monitor> Monitors { get; }

    // The smallest rectangle around every monitor. Parts of it can belong to no monitor (monitors of different
    // heights), which captures leave transparent.
    public Rectangle Bounds { get; }

    public DesktopLayout(IEnumerable<Monitor> monitors)
    {
        Monitors = [.. monitors];
        if (Monitors.Count == 0) throw new ArgumentException("No monitors.");
        var b = Monitors[0].Bounds;
        foreach (var m in Monitors) b = Rectangle.Union(b, m.Bounds);
        Bounds = b;
    }

    // Live layout from Windows.
    public static DesktopLayout Current()
    {
        var list = new List<Monitor>();
        Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr h, IntPtr _, ref Native.RECT _, IntPtr _) =>
        {
            var info = new Native.MONITORINFOEX { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<Native.MONITORINFOEX>() };
            if (Native.GetMonitorInfo(h, ref info))
            {
                int dpi = Native.GetDpiForMonitor(h, 0, out var dx, out _) == 0 ? (int)dx : 96;
                list.Add(new Monitor(info.szDevice, info.rcMonitor.ToRectangle(), info.rcWork.ToRectangle(), dpi, (info.dwFlags & 1) != 0));
            }
            return true;
        }, IntPtr.Zero);
        if (list.Count == 0) // should not happen; fall back to WinForms' view
            list.AddRange(Screen.AllScreens.Select(s => new Monitor(s.DeviceName, s.Bounds, s.WorkingArea, 96, s.Primary)));
        return new DesktopLayout(list);
    }

    public Monitor? MonitorAt(Point p) => Monitors.FirstOrDefault(m => m.Bounds.Contains(p));

    // The monitor under p, or the closest one (for points in a gap or off the desktop).
    public Monitor NearestMonitor(Point p) => MonitorAt(p) ?? Monitors.MinBy(m => DistanceSq(m.Bounds, p))!;

    static long DistanceSq(Rectangle r, Point p)
    {
        long dx = Math.Max(Math.Max(r.Left - p.X, 0), p.X - (r.Right - 1));
        long dy = Math.Max(Math.Max(r.Top - p.Y, 0), p.Y - (r.Bottom - 1));
        return dx * dx + dy * dy;
    }

    // Desktop point -> pixel in a bitmap of the whole desktop (whose pixel 0,0 is Bounds.Location), and back.
    public Point ToImage(Point desktop) => new(desktop.X - Bounds.X, desktop.Y - Bounds.Y);
    public Rectangle ToImage(Rectangle desktop) => desktop with { X = desktop.X - Bounds.X, Y = desktop.Y - Bounds.Y };

    // Desktop point -> client point of an overlay window covering monitor m exactly, and back.
    public static Point ToClient(Monitor m, Point desktop) => new(desktop.X - m.Bounds.X, desktop.Y - m.Bounds.Y);
    public static Point FromClient(Monitor m, Point client) => new(client.X + m.Bounds.X, client.Y + m.Bounds.Y);

    // The rectangle spanned by two drag corners, both pixels included, clamped to the desktop.
    public Rectangle Span(Point a, Point b)
    {
        var r = Rectangle.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X) + 1, Math.Max(a.Y, b.Y) + 1);
        return Rectangle.Intersect(r, Bounds);
    }

    // Clamps a point onto the nearest monitor (the cursor can never be in a gap, but synthetic points can).
    public Point Clamp(Point p)
    {
        var m = NearestMonitor(p).Bounds;
        return new Point(Math.Clamp(p.X, m.Left, m.Right - 1), Math.Clamp(p.Y, m.Top, m.Bottom - 1));
    }
}
