using System.Drawing.Imaging;

namespace Cropodile.Capture;

// A finished capture: the image (32-bit ARGB, physical pixels) and where it came from. Later features (annotation,
// pinning a capture on screen) take one of these; screen recording reuses RegionPicker instead.
public sealed record CaptureResult(Bitmap Image, Rectangle Bounds, SelectionKind Kind, string AppName) : IDisposable
{
    public void Dispose() => Image.Dispose();
}

// The three capture modes. Every one starts from a fresh snapshot of the whole desktop and crops it, so all of them
// share the same (tested) coordinate path.
public static class Captures
{
    public static async Task<CaptureResult?> Region(PickerOptions options)
    {
        string foregroundApp = ForegroundApp();
        using var snap = Snapshot.Take();
        var sel = await RegionPicker.Pick(snap, options);
        if (sel == null) return null;
        var img = snap.Crop(sel.Bounds);
        string app = sel.Window?.ProcessName
            ?? (sel.Kind == SelectionKind.Region ? AppUnder(snap, sel.Bounds) : null)
            ?? foregroundApp;
        if (sel.Kind == SelectionKind.Window && sel.Window != null) RoundCorners(img, sel.Window, sel.Bounds, snap.Layout);
        return new CaptureResult(img, sel.Bounds, sel.Kind, app);
    }

    // Every monitor as one image. Corners outside every monitor are transparent.
    public static CaptureResult Fullscreen()
    {
        string app = ForegroundApp();
        using var snap = Snapshot.Take(withWindows: false);
        return new CaptureResult(snap.Crop(snap.Layout.Bounds), snap.Layout.Bounds, SelectionKind.Monitor, app);
    }

    // The window in front, as it looks on screen (its visible frame, without the shadow).
    public static CaptureResult? ActiveWindow()
    {
        var hwnd = Native.GetAncestor(Native.GetForegroundWindow(), Native.GA_ROOT);
        if (WindowInfo.From(hwnd) is not { } w) return null;
        using var snap = Snapshot.Take(withWindows: false);
        var r = Rectangle.Intersect(w.Bounds, snap.Layout.Bounds);
        if (r.Width <= 0 || r.Height <= 0) return null;
        var img = snap.Crop(r);
        RoundCorners(img, w, r, snap.Layout);
        return new CaptureResult(img, r, SelectionKind.Window, w.ProcessName);
    }

    static string ForegroundApp() =>
        WindowInfo.ProcessNameOf(Native.GetWindowThreadProcessId(Native.GetAncestor(Native.GetForegroundWindow(), Native.GA_ROOT), out var pid) != 0 ? pid : 0);

    // For a dragged region: the app of the front-most window under its centre.
    static string? AppUnder(Snapshot snap, Rectangle r)
    {
        var c = new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
        var name = WindowInfo.At(snap.Windows, c)?.ProcessName;
        return string.IsNullOrEmpty(name) ? null : name;
    }

    // Windows 11 draws windows with rounded corners, so a rectangular crop shows a few pixels of whatever is behind
    // each corner. Those pixels become transparent (anti-aliased), unless the window is maximized or opts out.
    static unsafe void RoundCorners(Bitmap img, WindowInfo w, Rectangle captured, DesktopLayout layout)
    {
        if (Environment.OSVersion.Version.Build < 22000 || Native.IsZoomed(w.Handle) || captured != w.Bounds) return;
        if (Native.DwmGetWindowAttribute(w.Handle, Native.DWMWA_WINDOW_CORNER_PREFERENCE, out int pref, sizeof(int)) == 0
            && pref is 1) return; // DWMWCP_DONOTROUND
        float scale = layout.NearestMonitor(new Point(w.Bounds.X + w.Bounds.Width / 2, w.Bounds.Y + w.Bounds.Height / 2)).Scale;
        float radius = (pref == 3 ? 4 : 8) * scale; // DWMWCP_ROUNDSMALL = 4 px, otherwise 8 px (at 100%)
        int n = (int)Math.Ceiling(radius);
        if (img.Width < 2 * n || img.Height < 2 * n) return;
        var data = img.LockBits(new Rectangle(Point.Empty, img.Size), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        try
        {
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = radius - (x + 0.5f), dy = radius - (y + 0.5f);
                    float cover = Math.Clamp(radius - MathF.Sqrt(dx * dx + dy * dy) + 0.5f, 0, 1);
                    if (dx < 0 || dy < 0) cover = 1;
                    if (cover >= 1) continue;
                    foreach (var (px, py) in new[] { (x, y), (img.Width - 1 - x, y), (x, img.Height - 1 - y), (img.Width - 1 - x, img.Height - 1 - y) })
                    {
                        var p = (uint*)((byte*)data.Scan0 + py * data.Stride + px * 4);
                        uint a = (uint)((*p >> 24) * cover);
                        *p = (*p & 0x00FFFFFF) | (a << 24);
                    }
                }
        }
        finally { img.UnlockBits(data); }
    }
}
