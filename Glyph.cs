using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace Cropodile;

// The app glyph: green scissors with googly eyes on one blade (Nathan's pick, 2026-12-03), transparent background.
// Drawn from the embedded Assets\icon-master.png (512 px); used for the tray icon, toasts and by tools/IconGen
// for Assets\Cropodile.ico and Assets\icon.png.
static class Glyph
{
    public static readonly Color Green = Color.FromArgb(0x2E, 0xB0, 0x6E);     // brand colour (selection frame, ring)

    static Bitmap? _master;
    static Bitmap Master => _master ??= LoadMaster();

    static Bitmap LoadMaster()
    {
        using var s = typeof(Glyph).Assembly.GetManifestResourceStream("icon-master.png")
            ?? throw new InvalidOperationException("icon-master.png is not embedded");
        using var b = new Bitmap(s);
        return new Bitmap(b); // detach from the stream
    }

    public static Bitmap Render(int size)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingQuality = CompositingQuality.HighQuality;
        lock (Master)
        {
            using var attrs = new ImageAttributes();
            attrs.SetWrapMode(WrapMode.TileFlipXY); // no dark fringe on the edges
            g.DrawImage(Master, new Rectangle(0, 0, size, size), 0, 0, Master.Width, Master.Height, GraphicsUnit.Pixel, attrs);
        }
        return bmp;
    }
}
