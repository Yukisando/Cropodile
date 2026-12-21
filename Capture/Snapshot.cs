using System.Drawing.Imaging;

namespace Cropodile.Capture;

// A frozen picture of the whole desktop (every monitor, physical pixels), plus the windows that were on it.
// Region capture shows it while you select; crops come from it, so what you see is exactly what you get.
public sealed class Snapshot : IDisposable
{
    public DesktopLayout Layout { get; }
    public Bitmap Image { get; }          // Layout.Bounds in size; pixel 0,0 = Layout.Bounds.Location
    public IReadOnlyList<WindowInfo> Windows { get; }
    public DateTime Taken { get; } = DateTime.Now;

    public Snapshot(DesktopLayout layout, Bitmap image, IReadOnlyList<WindowInfo> windows)
    {
        Layout = layout;
        Image = image;
        Windows = windows;
    }

    // Grabs every monitor in one BitBlt from the screen DC. In a Per-Monitor V2 process the screen DC is in physical
    // pixels for every monitor, whatever their scaling, so no coordinate is ever scaled.
    public static Snapshot Take(bool withWindows = true)
    {
        var layout = DesktopLayout.Current();
        var windows = withWindows ? WindowInfo.List() : [];
        return new Snapshot(layout, GrabDesktop(layout), windows);
    }

    // With a monitor in HDR, the GDI grab comes out washed out: then the GPU path (GpuCapture) tone-maps it properly.
    // Pure SDR setups keep the plain GDI grab, which is also the fallback when the GPU path is unavailable.
    static Bitmap GrabDesktop(DesktopLayout layout)
    {
        if (DisplayInfo.AnyHdr(layout, layout.Bounds))
        {
            using var gpu = GpuCapture.TryCreate(layout, layout.Bounds, layout.Bounds.Size, out _);
            if (gpu != null)
            {
                var bmp = new Bitmap(layout.Bounds.Width, layout.Bounds.Height, PixelFormat.Format32bppRgb);
                var d = bmp.LockBits(new Rectangle(Point.Empty, bmp.Size), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
                try
                {
                    gpu.Grab(d.Scan0, d.Stride);
                    var missing = gpu.Missing.ToHashSet();
                    var black = layout.Monitors.Where(m => missing.Contains(m) || AllBlack(d, layout.ToImage(m.Bounds))).ToList();
                    Unlock(bmp, d);
                    // A monitor the GPU path gave nothing (or pure black) for is grabbed with GDI instead: a little
                    // washed out on an HDR screen, but never a black screenshot.
                    if (black.Count > 0) using (var g = Graphics.FromImage(bmp))
                        foreach (var m in black)
                            using (var part = Grab(m.Bounds)) g.DrawImageUnscaled(part, layout.ToImage(m.Bounds).Location);
                    return bmp;
                }
                catch { try { bmp.UnlockBits(d); } catch { } bmp.Dispose(); }
            }
        }
        return Grab(layout.Bounds);
    }

    // Every pixel of a 48x48 grid over r is pure black (the GPU path drew nothing there).
    static unsafe bool AllBlack(BitmapData d, Rectangle r)
    {
        for (int j = 0; j < 48; j++)
        {
            byte* row = (byte*)d.Scan0 + (long)(r.Y + (int)((j + 0.5) * r.Height / 48)) * d.Stride;
            for (int i = 0; i < 48; i++)
                if ((*(uint*)(row + (r.X + (int)((i + 0.5) * r.Width / 48)) * 4) & 0xFFFFFF) != 0) return false;
        }
        return true;
    }

    static Bitmap Unlock(Bitmap bmp, BitmapData d)
    {
        bmp.UnlockBits(d);
        return bmp;
    }

    public static Bitmap Grab(Rectangle desktopRect)
    {
        var bmp = new Bitmap(desktopRect.Width, desktopRect.Height, PixelFormat.Format32bppRgb);
        using var g = Graphics.FromImage(bmp);
        var dst = g.GetHdc();
        var src = Native.GetDC(IntPtr.Zero);
        try { Native.BitBlt(dst, 0, 0, desktopRect.Width, desktopRect.Height, src, desktopRect.X, desktopRect.Y, Native.SRCCOPY | Native.CAPTUREBLT); }
        finally
        {
            Native.ReleaseDC(IntPtr.Zero, src);
            g.ReleaseHdc(dst);
        }
        return bmp;
    }

    // The part of the desktop in desktopRect as a 32-bit ARGB image. Pixels that belong to no monitor (the corners
    // of a layout with monitors of different heights) are transparent; everything else is opaque and copied 1:1.
    public Bitmap Crop(Rectangle desktopRect) => CropFrom(Image, Layout, desktopRect);

    public static unsafe Bitmap CropFrom(Bitmap source, DesktopLayout layout, Rectangle desktopRect)
    {
        desktopRect = Rectangle.Intersect(desktopRect, layout.Bounds);
        if (desktopRect.Width <= 0 || desktopRect.Height <= 0) throw new ArgumentException("Empty capture area.");
        var result = new Bitmap(desktopRect.Width, desktopRect.Height, PixelFormat.Format32bppArgb);
        var srcData = source.LockBits(new Rectangle(Point.Empty, source.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        var dstData = result.LockBits(new Rectangle(Point.Empty, result.Size), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (int y = 0; y < dstData.Height; y++) new Span<uint>((byte*)dstData.Scan0 + y * dstData.Stride, dstData.Width).Clear();
            foreach (var m in layout.Monitors)
            {
                var part = Rectangle.Intersect(m.Bounds, desktopRect);
                if (part.Width <= 0 || part.Height <= 0) continue;
                var s = layout.ToImage(part);                                        // in the source bitmap
                var d = part with { X = part.X - desktopRect.X, Y = part.Y - desktopRect.Y }; // in the result
                for (int y = 0; y < part.Height; y++)
                {
                    var from = new Span<uint>((byte*)srcData.Scan0 + (s.Y + y) * srcData.Stride + s.X * 4, part.Width);
                    var to = new Span<uint>((byte*)dstData.Scan0 + (d.Y + y) * dstData.Stride + d.X * 4, part.Width);
                    for (int x = 0; x < from.Length; x++) to[x] = from[x] | 0xFF000000;
                }
            }
        }
        finally
        {
            source.UnlockBits(srcData);
            result.UnlockBits(dstData);
        }
        return result;
    }

    public void Dispose() => Image.Dispose();
}
