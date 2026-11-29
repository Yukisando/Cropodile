using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace Cropodile;

// The app glyph: coral rounded square with four white selection corners and a dot in the middle.
// Used for the tray icon and by tools/IconGen for Assets\Cropodile.ico.
static class Glyph
{
    public static readonly Color Coral = Color.FromArgb(0xFF, 0x6F, 0x59);

    public static Bitmap Render(int size) => Render(size, Coral);

    public static Bitmap Render(int size, Color color)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        float pad = size <= 24 ? 0 : size * 0.04f, u = size - 2 * pad;
        var rect = new RectangleF(pad, pad, u, u);
        using (var bg = Rounded(rect, u * 0.22f))
        using (var fill = new LinearGradientBrush(rect, Shade(color, 1.10f), Shade(color, 0.80f), 90f))
            g.FillPath(fill, bg);

        bool small = size < 32;
        float inset = u * (small ? 0.20f : 0.22f), arm = u * (small ? 0.22f : 0.20f);
        float stroke = Math.Max(small ? 2f : 1.5f, u * (small ? 0.12f : 0.09f));
        float l = pad + inset, t = pad + inset, r = pad + u - inset, b = pad + u - inset;
        using var pen = new Pen(Color.White, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        g.DrawLines(pen, [new PointF(l, t + arm), new PointF(l, t), new PointF(l + arm, t)]);
        g.DrawLines(pen, [new PointF(r - arm, t), new PointF(r, t), new PointF(r, t + arm)]);
        g.DrawLines(pen, [new PointF(r, b - arm), new PointF(r, b), new PointF(r - arm, b)]);
        g.DrawLines(pen, [new PointF(l + arm, b), new PointF(l, b), new PointF(l, b - arm)]);
        float d = u * (small ? 0.16f : 0.13f), c = pad + u / 2;
        using var white = new SolidBrush(Color.White);
        g.FillEllipse(white, c - d / 2, c - d / 2, d, d);
        return bmp;
    }

    static Color Shade(Color c, float f) =>
        Color.FromArgb(c.A, Math.Min(255, (int)(c.R * f)), Math.Min(255, (int)(c.G * f)), Math.Min(255, (int)(c.B * f)));

    static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = radius * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}
