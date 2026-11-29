using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Cropodile;
using Cropodile.Capture;
using Xunit;
using Xunit.Abstractions;

namespace Cropodile.Tests;

// The home PC layout: LG ULTRAGEAR+ 4K at 150% (primary, X 0..3840) and a 1440p PL2760Q at 100% on its left (X -2560..0).
public class LayoutTests
{
    static readonly Capture.Monitor Main = new(@"\\.\DISPLAY1", new Rectangle(0, 0, 3840, 2160), new Rectangle(0, 0, 3840, 2112), 144, true);
    static readonly Capture.Monitor Left = new(@"\\.\DISPLAY2", new Rectangle(-2560, 0, 2560, 1440), new Rectangle(-2560, 0, 2560, 1392), 96, false);
    static readonly DesktopLayout Home = new([Main, Left]);

    [Fact]
    public void Bounds_cover_both_monitors_with_negative_origin()
    {
        Assert.Equal(new Rectangle(-2560, 0, 6400, 2160), Home.Bounds);
        Assert.Equal(new Point(0, 0), Home.ToImage(new Point(-2560, 0)));
        Assert.Equal(new Point(2560, 0), Home.ToImage(new Point(0, 0)));
        Assert.Equal(new Point(6399, 2159), Home.ToImage(new Point(3839, 2159)));
    }

    [Fact]
    public void Monitor_lookup_respects_negative_coordinates_and_gaps()
    {
        Assert.Equal(Left, Home.MonitorAt(new Point(-1, 0)));
        Assert.Equal(Main, Home.MonitorAt(new Point(0, 0)));
        Assert.Null(Home.MonitorAt(new Point(-100, 2000)));          // below the shorter left screen
        Assert.Equal(Main, Home.NearestMonitor(new Point(-100, 2000)));
        Assert.Equal(new Point(-100, 1439), new DesktopLayout([Left]).Clamp(new Point(-100, 2000)));
    }

    [Fact]
    public void Client_points_map_per_monitor()
    {
        Assert.Equal(new Point(10, 20), DesktopLayout.ToClient(Left, new Point(-2550, 20)));
        Assert.Equal(new Point(-2550, 20), DesktopLayout.FromClient(Left, new Point(10, 20)));
        Assert.Equal(new Point(100, 5), DesktopLayout.ToClient(Main, new Point(100, 5)));
    }

    [Fact]
    public void Span_includes_both_corner_pixels_and_works_across_monitors()
    {
        Assert.Equal(Rectangle.FromLTRB(-1000, 100, 501, 801), Home.Span(new Point(500, 800), new Point(-1000, 100)));
        Assert.Equal(new Rectangle(-2560, 0, 6400, 2160), Home.Span(new Point(-9999, -5), new Point(9999, 9999)));
    }

    // Each source pixel encodes its own desktop coordinates, so any mapping error shows up as a wrong value.
    static uint Code(int x, int y) => 0xFF000000 | (uint)((x + 4096) & 0x1FFF) << 11 | (uint)(y & 0x7FF);

    static unsafe Bitmap CodedDesktop(DesktopLayout l)
    {
        var b = new Bitmap(l.Bounds.Width, l.Bounds.Height, PixelFormat.Format32bppRgb);
        var d = b.LockBits(new Rectangle(Point.Empty, b.Size), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
        for (int y = 0; y < b.Height; y++)
        {
            var row = (uint*)((byte*)d.Scan0 + y * d.Stride);
            for (int x = 0; x < b.Width; x++) row[x] = Code(x + l.Bounds.X, y + l.Bounds.Y);
        }
        b.UnlockBits(d);
        return b;
    }

    static unsafe void AssertCrop(DesktopLayout l, Bitmap source, Rectangle r)
    {
        using var crop = Snapshot.CropFrom(source, l, r);
        var expected = Rectangle.Intersect(r, l.Bounds);
        Assert.Equal(expected.Size, crop.Size);
        var d = crop.LockBits(new Rectangle(Point.Empty, crop.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (int y = 0; y < crop.Height; y++)
            {
                var row = (uint*)((byte*)d.Scan0 + y * d.Stride);
                for (int x = 0; x < crop.Width; x++)
                {
                    var p = new Point(expected.X + x, expected.Y + y);
                    uint want = l.MonitorAt(p) != null ? Code(p.X, p.Y) : 0;
                    if (row[x] != want) Assert.Fail($"Pixel at desktop {p} is {row[x]:X8}, expected {want:X8}");
                }
            }
        }
        finally { crop.UnlockBits(d); }
    }

    [Fact]
    public void Crops_are_exact_on_each_monitor_and_across_both()
    {
        using var src = CodedDesktop(Home);
        AssertCrop(Home, src, new Rectangle(-2000, 300, 800, 600));       // left screen only
        AssertCrop(Home, src, new Rectangle(1000, 1000, 1200, 700));      // main screen only
        AssertCrop(Home, src, Rectangle.FromLTRB(-1200, 200, 1500, 1300)); // across both
        AssertCrop(Home, src, Rectangle.FromLTRB(-800, 1200, 600, 2000));  // across both, partly below the left screen (transparent)
        AssertCrop(Home, src, Home.Bounds);                                 // everything
        AssertCrop(Home, src, new Rectangle(-1, 0, 2, 1));                  // the two pixels at the seam
    }

    [Fact]
    public void Crops_work_for_other_layouts_too()
    {
        // 4K at 150% on the right; 1080p at 125% above-left with negative Y
        var a = new Capture.Monitor("A", new Rectangle(0, 0, 3840, 2160), Rectangle.Empty, 144, true);
        var b = new Capture.Monitor("B", new Rectangle(-1920, -700, 1920, 1080), Rectangle.Empty, 120, false);
        var l = new DesktopLayout([a, b]);
        Assert.Equal(Rectangle.FromLTRB(-1920, -700, 3840, 2160), l.Bounds);
        using var src = CodedDesktop(l);
        AssertCrop(l, src, Rectangle.FromLTRB(-500, -600, 700, 300));
    }
}

public class HotkeyTests
{
    [Theory]
    [InlineData("Shift+Alt+S", "Shift+Alt+S")]
    [InlineData("S, Shift, Alt", "Shift+Alt+S")]                        // ShareX's format
    [InlineData("PrintScreen, Control", "Ctrl+PrintScreen")]
    [InlineData("PrintScreen, Shift, Control, Alt", "Ctrl+Shift+Alt+PrintScreen")]
    [InlineData("S, Shift, Alt, Win", "Shift+Alt+Win+S")]
    [InlineData("ctrl+shift+4", "Ctrl+Shift+4")]
    [InlineData("F12", "F12")]
    public void Parses_and_formats(string input, string expected) => Assert.Equal(expected, Hotkey.Parse(input)!.Value.ToString());

    [Fact]
    public void Rejects_nonsense_and_allows_empty()
    {
        Assert.Null(Hotkey.Parse("Shift+Alt"));
        Assert.Null(Hotkey.Parse("Ctrl+Banana"));
        Assert.Null(Hotkey.Parse("A+B"));
        Assert.True(Hotkey.Parse("")!.Value.IsNone);
    }

    [Fact]
    public void File_names_follow_sharex()
    {
        Assert.Matches("^firefox_[A-Za-z0-9]{10}\\.png$", Output.FileName("firefox", true));
        Assert.Matches("^[A-Za-z0-9]{10}\\.png$", Output.FileName("firefox", false));
        Assert.Matches("^[A-Za-z0-9]{10}\\.png$", Output.FileName("", true));
    }
}

// Runs against the real screens of this PC (any layout): a crop of the frozen snapshot must equal a direct grab of
// the same desktop rectangle, on every monitor and across every pair of neighbours.
public class LiveScreenTests(ITestOutputHelper log)
{
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);

    [Fact]
    public void Snapshot_crops_match_direct_grabs()
    {
        SetThreadDpiAwarenessContext(new IntPtr(-4)); // Per-Monitor V2, like the app
        Assert.True(Native.IsPerMonitorV2());
        using var snap = Snapshot.Take(withWindows: false);
        foreach (var m in snap.Layout.Monitors) log.WriteLine($"{m.Device} {m.Bounds} dpi {m.Dpi}{(m.Primary ? " primary" : "")}");
        log.WriteLine($"desktop {snap.Layout.Bounds}");
        var rects = new List<Rectangle>();
        foreach (var m in snap.Layout.Monitors)
        {
            var b = m.Bounds;
            rects.Add(new Rectangle(b.X + b.Width / 4, b.Y + b.Height / 4, b.Width / 3, b.Height / 3));
            rects.Add(new Rectangle(b.X, b.Y, 64, 64));
            rects.Add(new Rectangle(b.Right - 64, b.Bottom - 64, 64, 64));
        }
        foreach (var a in snap.Layout.Monitors)
            foreach (var b in snap.Layout.Monitors)
                if (a.Bounds.Right == b.Bounds.Left) // b is right of a: a band across the seam
                {
                    int top = Math.Max(a.Bounds.Top, b.Bounds.Top), bottom = Math.Min(a.Bounds.Bottom, b.Bounds.Bottom);
                    rects.Add(Rectangle.FromLTRB(a.Bounds.Right - 700, top + 100, a.Bounds.Right + 900, Math.Min(bottom, top + 900)));
                }
        foreach (var r in rects)
        {
            using var crop = snap.Crop(r);
            using var direct = Snapshot.Grab(r);
            double diff = Difference(crop, direct);
            if (diff >= 0.02)
            {
                // A game or video can change the picture between two grabs: such areas prove nothing either way.
                using var again = Snapshot.Grab(r);
                if (Difference(direct, again) >= 0.02) { log.WriteLine($"{r}: content is moving, skipped"); continue; }
            }
            // On an HDR monitor the snapshot is the frame actually sent to the screen (Desktop Duplication), while GDI
            // returns Windows' own SDR copy: DWM-drawn details (the taskbar's top line) legitimately differ a little.
            bool hdr = DisplayInfo.AnyHdr(snap.Layout, r);
            log.WriteLine($"{r}: {diff:P2} different{(hdr ? " (HDR)" : "")}");
            Assert.True(diff < (hdr ? 0.06 : 0.02), $"{r} differs by {diff:P2}");
        }
    }

    static unsafe double Difference(Bitmap a, Bitmap b)
    {
        Assert.Equal(a.Size, b.Size);
        var da = a.LockBits(new Rectangle(Point.Empty, a.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        var db = b.LockBits(new Rectangle(Point.Empty, b.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        long bad = 0;
        for (int y = 0; y < a.Height; y++)
        {
            var ra = (uint*)((byte*)da.Scan0 + y * da.Stride);
            var rb = (uint*)((byte*)db.Scan0 + y * db.Stride);
            for (int x = 0; x < a.Width; x++)
            {
                // the HDR path (GPU, tone-mapped) may differ from GDI by a level or two on SDR content: allow 4
                uint p = ra[x], q = rb[x];
                if (Math.Abs((int)(p & 0xFF) - (int)(q & 0xFF)) > 4 || Math.Abs((int)((p >> 8) & 0xFF) - (int)((q >> 8) & 0xFF)) > 4 ||
                    Math.Abs((int)((p >> 16) & 0xFF) - (int)((q >> 16) & 0xFF)) > 4) bad++;
            }
        }
        a.UnlockBits(da);
        b.UnlockBits(db);
        return bad / (double)(a.Width * a.Height);
    }
}

public class ClipPlanTests
{
    static readonly Rectangle Desktop = new(-2560, 0, 6400, 2160);

    [Fact]
    public void Small_areas_are_kept_at_full_size_with_even_dimensions()
    {
        var p = ScreenRecorder.PlanFor(new Rectangle(-2000, 300, 801, 501), Desktop);
        Assert.Equal(new Size(800, 500), p.Output);
        Assert.Equal(new Rectangle(-2000, 300, 800, 500), p.Capture);
    }

    [Fact]
    public void Big_areas_are_scaled_to_about_1080p_and_stay_under_10_MB_for_15_s()
    {
        var p = ScreenRecorder.PlanFor(new Rectangle(0, 0, 3840, 2160), Desktop);
        Assert.Equal(new Rectangle(0, 0, 3840, 2160), p.Capture);
        Assert.Equal(new Size(1920, 1080), p.Output);
        Assert.True(p.Bitrate * 15L / 8 <= 10_000_000);
        var all = ScreenRecorder.PlanFor(Desktop, Desktop);
        Assert.True(all.Output.Width * (long)all.Output.Height <= 1920L * 1080);
        Assert.Equal(0, all.Output.Width % 2);
        Assert.Equal(0, all.Output.Height % 2);
    }

    [Fact]
    public void Tiny_areas_grow_to_64_and_stay_on_the_desktop()
    {
        var p = ScreenRecorder.PlanFor(new Rectangle(-2560, 0, 10, 10), Desktop);
        Assert.Equal(new Rectangle(-2560, 0, 64, 64), p.Capture);
    }
}
