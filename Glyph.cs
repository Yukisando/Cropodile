using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace Cropodile;

// The app glyph: a croc lurking in teal water, only its head showing, with two camera-aperture eyes.
// Used for the tray icon and by tools/IconGen for Assets\Cropodile.ico. Drawn in code so it is crisp at every size.
static class Glyph
{
    public static readonly Color Green = Color.FromArgb(0x2E, 0xB0, 0x6E);     // brand colour (selection frame, ring)
    static readonly Color Top = Color.FromArgb(0x63, 0xD4, 0x8E), Bottom = Color.FromArgb(0x1E, 0x9A, 0x62);
    static readonly Color Deep = Color.FromArgb(0x0F, 0x4D, 0x33), Cream = Color.FromArgb(0xF6, 0xF4, 0xE4), Light = Color.FromArgb(0xD9, 0xF7, 0xE6);
    static readonly Color WaterTop = Color.FromArgb(0x24, 0x8F, 0x8A), WaterBottom = Color.FromArgb(0x13, 0x6B, 0x6A);

    public static Bitmap Render(int size)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        bool small = size < 32;
        float pad = size <= 24 ? 0 : size * 0.04f, u = size - 2 * pad;
        var rect = new RectangleF(pad, pad, u, u);
        using var tile = Rounded(rect, u * 0.22f);
        using (var fill = new LinearGradientBrush(rect, Top, Bottom, 90f)) g.FillPath(fill, tile);
        g.SetClip(tile);
        PointF P(float x, float y) => new(pad + x * u, pad + y * u);

        // head: two eye domes and a short snout, cut by the water line
        float line = 0.66f;
        var head = new GraphicsPath();
        head.AddLine(P(0.04f, 0.72f), P(0.04f, line));
        head.AddBezier(P(0.04f, line), P(0.07f, 0.60f), P(0.09f, 0.56f), P(0.11f, 0.52f));
        head.AddBezier(P(0.11f, 0.52f), P(0.11f, 0.24f), P(0.45f, 0.24f), P(0.46f, 0.47f));   // left eye dome
        head.AddBezier(P(0.46f, 0.47f), P(0.47f, 0.24f), P(0.81f, 0.24f), P(0.81f, 0.50f));   // right eye dome
        head.AddBezier(P(0.81f, 0.50f), P(0.88f, 0.52f), P(0.95f, 0.55f), P(0.97f, line));    // snout
        head.AddLine(P(0.97f, line), P(0.97f, 0.72f));
        head.CloseFigure();
        using (var cream = new SolidBrush(Cream)) g.FillPath(cream, head);

        Eye(g, P(0.285f, 0.46f), u * 0.135f, small);
        Eye(g, P(0.635f, 0.46f), u * 0.135f, small);

        // water with a gentle wave on top
        var water = new GraphicsPath();
        int crests = small ? 2 : 3;
        float w = 1.08f / crests, amp = small ? 0.035f : 0.025f;
        water.AddLine(P(-0.04f, 1.04f), P(-0.04f, line));
        for (int i = 0; i < crests; i++)
        {
            float x0 = -0.04f + i * w;
            water.AddBezier(P(x0, line), P(x0 + w * 0.25f, line - amp), P(x0 + w * 0.75f, line + amp), P(x0 + w, line));
        }
        water.AddLine(P(1.04f, line), P(1.04f, 1.04f));
        water.CloseFigure();
        using (var wb = new LinearGradientBrush(new RectangleF(pad, P(0, line - 0.05f).Y, u, u * 0.42f), WaterTop, WaterBottom, 90f))
            g.FillPath(wb, water);
        // nostril on the snout, and two white ripples in the water
        float n = u * (small ? 0.075f : 0.05f);
        var nose = P(0.895f, 0.585f);
        using (var nb = new SolidBrush(Deep)) g.FillEllipse(nb, nose.X - n / 2, nose.Y - n / 2, n, n);
        if (size >= 24)
        {
            using var ripple = new Pen(Color.FromArgb(220, 255, 255, 255), Math.Max(1.5f, u * 0.035f)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawBezier(ripple, P(0.18f, 0.79f), P(0.25f, 0.76f), P(0.32f, 0.82f), P(0.39f, 0.79f));
            g.DrawBezier(ripple, P(0.54f, 0.88f), P(0.61f, 0.85f), P(0.68f, 0.91f), P(0.75f, 0.88f));
        }
        return bmp;
    }

    // White eye with a large dark aperture iris: six blades (light seams) around a light hexagonal opening.
    static void Eye(Graphics g, PointF c, float r, bool small)
    {
        using (var w = new SolidBrush(Color.White)) g.FillEllipse(w, c.X - r, c.Y - r, 2 * r, 2 * r);
        float ir = r * (small ? 0.72f : 0.80f);
        using (var d = new SolidBrush(Deep)) g.FillEllipse(d, c.X - ir, c.Y - ir, 2 * ir, 2 * ir);
        float hr = ir * (small ? 0.42f : 0.34f);
        var hex = new PointF[6];
        for (int i = 0; i < 6; i++)
        {
            double a = (i * 60 + 15) * Math.PI / 180;
            hex[i] = new PointF(c.X + hr * (float)Math.Cos(a), c.Y + hr * (float)Math.Sin(a));
        }
        using (var l = new SolidBrush(Light)) g.FillPolygon(l, hex);
        if (small) return;
        var state = g.Save();
        using (var clip = new GraphicsPath()) { clip.AddEllipse(c.X - ir, c.Y - ir, 2 * ir, 2 * ir); g.SetClip(clip, CombineMode.Intersect); }
        using var pen = new Pen(Light, Math.Max(1f, ir * 0.09f));
        for (int i = 0; i < 6; i++)
        {
            var a = hex[i]; var b = hex[(i + 1) % 6];
            float dx = b.X - a.X, dy = b.Y - a.Y, len = MathF.Sqrt(dx * dx + dy * dy);
            g.DrawLine(pen, b, new PointF(b.X + dx / len * ir * 2, b.Y + dy / len * ir * 2));
        }
        g.Restore(state);
    }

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
