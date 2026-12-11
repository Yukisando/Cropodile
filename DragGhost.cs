using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace Cropodile;

// What follows the pointer while a toast is dragged out: the card's content as a little object (a framed photo, a
// paper note, a paint blob) that springs after the pointer, tilts with its speed, swells with a "+" badge over a place
// that takes it, and poofs into the target on a drop, or flies back to the card when nothing took it.
// A per-pixel-alpha layered window that the pointer goes straight through, so drop targets never see it.
sealed class DragGhost : Form
{
    readonly Bitmap _look;          // the content, drawn once (shadow included)
    readonly float _s;
    readonly Point _grab;           // where in _look the pointer holds it
    readonly int _canvas;           // square frame big enough for the look tilted and swollen, plus the badge
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 15 };
    PointF _pos, _vel;              // the look's centre on screen, and its speed
    float _scale = 0.55f, _scaleVel, _angle, _alpha, _badge, _homeScale = 1;
    bool _accepting, _homeward;
    RectangleF _home;               // where it came from (the card's picture), for the flight back
    Action? _landed;
    int _leaving;                   // frames left in the poof

    public DragGhost(Bitmap look, float scale, Point grab, RectangleF home)
    {
        _look = look;
        _s = scale;
        _grab = grab;
        _home = home;
        _homeScale = Math.Clamp(Math.Min(home.Width / look.Width, home.Height / look.Height), 0.2f, 1f); // never blown up past its own size
        _canvas = CanvasFor(look, scale);
        _pos = new PointF(home.X + home.Width / 2, home.Y + home.Height / 2);
        _scale = _homeScale;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Bounds = new Rectangle((int)_pos.X - _canvas / 2, (int)_pos.Y - _canvas / 2, _canvas, _canvas);
        _timer.Tick += (_, _) => Step();
    }

    int Px(float v) => (int)Math.Round(v * _s);

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            // WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_TOPMOST | WS_EX_NOACTIVATE
            cp.ExStyle |= 0x80000 | 0x20 | 0x80 | 0x8 | 0x08000000;
            return cp;
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x84) { m.Result = new IntPtr(-1); return; } // WM_NCHITTEST: HTTRANSPARENT
        if (m.Msg == 0x02E0) { m.Result = IntPtr.Zero; return; } // WM_DPICHANGED: keep our own size
        base.WndProc(ref m);
    }

    public void Start()
    {
        Show();
        Render();
        _timer.Start();
    }

    // Called on every drag feedback: whether the place under the pointer takes the drop.
    public void SetAccepting(bool accepting) => _accepting = accepting;

    // The drop was taken: a quick shrink-and-spin into the pointer.
    public void Poof() { _leaving = 12; }

    // Nothing took it: it flies back into the card, then `landed` runs (the card shows its picture again).
    public void GoHome(Action landed) { _homeward = true; _landed = landed; }

    void Step()
    {
        var cursor = Cursor.Position;
        PointF target;
        float scaleTarget, alphaTarget;
        if (_homeward)
        {
            target = new PointF(_home.X + _home.Width / 2, _home.Y + _home.Height / 2);
            scaleTarget = _homeScale;
            // melts into the card as it lands
            float dist = MathF.Sqrt((target.X - _pos.X) * (target.X - _pos.X) + (target.Y - _pos.Y) * (target.Y - _pos.Y));
            alphaTarget = Math.Clamp(dist / (80 * _s), 0.15f, 1f);
        }
        else
        {
            // keep the spot it was grabbed by under the pointer
            target = new PointF(cursor.X + (_look.Width / 2f - _grab.X) * _scale, cursor.Y + (_look.Height / 2f - _grab.Y) * _scale);
            scaleTarget = _accepting ? 1.08f : 0.94f;
            alphaTarget = _accepting ? 1 : 0.82f;
        }

        if (_leaving > 0)
        {
            _leaving--;
            _scale *= 0.78f;
            _angle += 9;
            _alpha = Math.Max(0, _alpha - 0.09f);
            _pos = new PointF(_pos.X + (cursor.X - _pos.X) * 0.4f, _pos.Y + (cursor.Y - _pos.Y) * 0.4f);
            Render();
            if (_leaving == 0 || _alpha <= 0) Close();
            return;
        }

        // a springy follow: snappy, with a little overshoot
        _vel = new PointF((_vel.X + (target.X - _pos.X) * 0.32f) * 0.58f, (_vel.Y + (target.Y - _pos.Y) * 0.32f) * 0.58f);
        _pos = new PointF(_pos.X + _vel.X, _pos.Y + _vel.Y);
        _scaleVel = (_scaleVel + (scaleTarget - _scale) * 0.28f) * 0.62f;
        _scale += _scaleVel;
        float tilt = _homeward ? 0 : Math.Clamp(_vel.X * 0.9f / _s, -16, 16); // leans into the move, like a held card
        _angle += (tilt - _angle) * 0.25f;
        _alpha += (alphaTarget - _alpha) * 0.3f;
        _badge += ((_accepting && !_homeward ? 1 : 0) - _badge) * 0.35f;
        Render();

        if (_homeward && Math.Abs(target.X - _pos.X) < 2 && Math.Abs(target.Y - _pos.Y) < 2 && Math.Abs(_vel.X) + Math.Abs(_vel.Y) < 1.5f)
        {
            _timer.Stop();
            _landed?.Invoke();
            Close();
        }
    }

    void Render()
    {
        using var frame = Compose(_look, _canvas, _angle, _scale, _badge, _s);
        var at = new Point((int)Math.Round(_pos.X) - _canvas / 2, (int)Math.Round(_pos.Y) - _canvas / 2);
        Present(frame, at, (byte)Math.Clamp(_alpha * 255, 0, 255));
    }

    // One frame: the look turned, scaled and badged, centred on a square canvas (also used by the Probe previews).
    internal static Bitmap Compose(Bitmap look, int canvas, float angle, float scale, float badge, float s)
    {
        var frame = new Bitmap(canvas, canvas);
        using var g = Graphics.FromImage(frame);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TranslateTransform(canvas / 2f, canvas / 2f);
        g.RotateTransform(angle);
        g.ScaleTransform(scale, scale);
        g.DrawImage(look, -look.Width / 2f, -look.Height / 2f, look.Width, look.Height);
        if (badge > 0.03f) DrawBadge(g, look, badge, s);
        return frame;
    }

    internal static int CanvasFor(Bitmap look, float s) =>
        (int)Math.Ceiling(Math.Sqrt(look.Width * look.Width + look.Height * look.Height) * 1.2f) + (int)Math.Round(24 * s);

    // A round accent "+" that pops onto the top-right corner when the place under the pointer takes the drop.
    static void DrawBadge(Graphics g, Bitmap _look, float _badge, float _s)
    {
        int Px(float v) => (int)Math.Round(v * _s);
        var p = Theme.Current;
        float d = Px(24) * (0.4f + 0.6f * _badge), cx = _look.Width / 2f - Px(10), cy = -_look.Height / 2f + Px(10);
        var r = new RectangleF(cx - d / 2, cy - d / 2, d, d);
        using (var b = new SolidBrush(Color.FromArgb((int)(255 * Math.Min(1, _badge)), p.Accent))) g.FillEllipse(b, r);
        using (var ring = new Pen(Color.FromArgb((int)(255 * Math.Min(1, _badge)), Color.White), Math.Max(1.5f, 2 * _s))) g.DrawEllipse(ring, r);
        using var pen = new Pen(Color.FromArgb((int)(255 * Math.Min(1, _badge)), p.OnAccent), Math.Max(1.5f, 2.2f * _s)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        float a = d * 0.24f;
        g.DrawLine(pen, cx - a, cy, cx + a, cy);
        g.DrawLine(pen, cx, cy - a, cx, cy + a);
    }

    void Present(Bitmap frame, Point at, byte alpha)
    {
        IntPtr screen = GetDC(IntPtr.Zero), mem = CreateCompatibleDC(screen), hbmp = IntPtr.Zero, old = IntPtr.Zero;
        try
        {
            hbmp = frame.GetHbitmap(Color.FromArgb(0));
            old = SelectObject(mem, hbmp);
            var size = new SIZE { cx = frame.Width, cy = frame.Height };
            var src = new POINT();
            var dst = new POINT { x = at.X, y = at.Y };
            var blend = new BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = alpha, AlphaFormat = 1 };
            UpdateLayeredWindow(Handle, screen, ref dst, ref size, mem, ref src, 0, ref blend, 2);
        }
        finally
        {
            if (old != IntPtr.Zero) SelectObject(mem, old);
            if (hbmp != IntPtr.Zero) DeleteObject(hbmp);
            DeleteDC(mem);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _timer.Dispose(); _look.Dispose(); }
        base.Dispose(disposing);
    }

    // ---- the looks: drawn once at the monitor's scale, with room for a soft shadow ----

    // A capture: the picture in a thin frame with rounded corners, like a photo print; a clip gets a play button.
    public static Bitmap PhotoLook(Bitmap picture, float s, bool video)
    {
        var p = Theme.Current;
        float max = 170 * s;
        float fit = Math.Min(1f, max / Math.Max(picture.Width, picture.Height));
        int w = Math.Max((int)(40 * s), (int)(picture.Width * fit)), h = Math.Max((int)(30 * s), (int)(picture.Height * fit));
        int border = (int)Math.Round(4 * s), shadow = (int)Math.Round(10 * s);
        var card = new RectangleF(shadow, shadow - 2 * s, w + 2 * border, h + 2 * border);
        var bmp = new Bitmap((int)card.Right + shadow, (int)card.Bottom + shadow + (int)(3 * s));
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        Shadow(g, card, 8 * s, s);
        Ui.FillRounded(g, p.Dark ? Color.FromArgb(0x2C, 0x2C, 0x2C) : Color.White, null, card, 8 * s);
        var img = new RectangleF(card.X + border, card.Y + border, w, h);
        var state = g.Save();
        using (var clip = Ui.Rounded(img, 5 * s)) g.SetClip(clip);
        using (var check = new HatchBrush(HatchStyle.LargeCheckerBoard, p.Dark ? Color.FromArgb(0x30, 0x30, 0x30) : Color.FromArgb(0xDD, 0xDD, 0xDD), p.Dark ? Color.FromArgb(0x1A, 0x1A, 0x1A) : Color.FromArgb(0xF4, 0xF4, 0xF4)))
            g.FillRectangle(check, img);
        g.DrawImage(picture, img);
        g.Restore(state);
        if (video)
        {
            float d = Math.Min(36 * s, Math.Min(w, h) * 0.6f);
            var c = new PointF(img.X + img.Width / 2, img.Y + img.Height / 2);
            using (var b = new SolidBrush(Color.FromArgb(170, 0, 0, 0))) g.FillEllipse(b, c.X - d / 2, c.Y - d / 2, d, d);
            float t = d * 0.22f;
            using var white = new SolidBrush(Color.White);
            g.FillPolygon(white, [new PointF(c.X - t * 0.7f, c.Y - t), new PointF(c.X - t * 0.7f, c.Y + t), new PointF(c.X + t * 1.1f, c.Y)]);
        }
        return bmp;
    }

    // Text: a little paper note with the first lines and an accent margin line.
    public static Bitmap NoteLook(string text, float s)
    {
        var p = Theme.Current;
        int shadow = (int)Math.Round(10 * s), pad = (int)Math.Round(12 * s), w = (int)(190 * s);
        var font = Theme.PixelFont(13 * s);
        var flags = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis;
        var body = string.Join("\n", text.Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Take(5));
        int textW = w - 2 * pad;
        int fourLines = TextRenderer.MeasureText("A\nA\nA\nA", font, new Size(textW, 0), flags).Height;
        int th = Math.Min(fourLines, TextRenderer.MeasureText(body, font, new Size(textW, 0), flags).Height);
        var card = new RectangleF(shadow, shadow - 2 * s, w, th + 2 * pad);
        var bmp = new Bitmap((int)card.Right + shadow, (int)card.Bottom + shadow + (int)(3 * s));
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        Shadow(g, card, 8 * s, s);
        var paper = p.Dark ? Color.FromArgb(0x2E, 0x2E, 0x2E) : Color.FromArgb(0xFF, 0xFD, 0xF4);
        Ui.FillRounded(g, paper, p.Dark ? Color.FromArgb(0x44, 0x44, 0x44) : Color.FromArgb(0xE6, 0xE1, 0xCC), card, 8 * s);
        using (var accent = new SolidBrush(p.Accent))
            g.FillRectangle(accent, card.X, card.Y + 10 * s, 3 * s, card.Height - 20 * s); // a margin line, like a notepad
        // GDI text on a transparent bitmap loses its alpha: draw it through a tiny opaque layer
        using (var layer = new Bitmap(textW, th))
        {
            using (var lg = Graphics.FromImage(layer))
            {
                lg.Clear(paper);
                TextRenderer.DrawText(lg, body, font, new Rectangle(0, 0, textW, th), p.Text, paper, flags);
            }
            g.DrawImageUnscaled(layer, (int)(card.X + pad), (int)(card.Y + pad));
        }
        return bmp;
    }

    // A colour: a round blob of paint with its hex in a pill.
    public static Bitmap BlobLook(Color c, string hex, float s)
    {
        var p = Theme.Current;
        int shadow = (int)Math.Round(10 * s);
        float d = 64 * s;
        var font = Theme.PixelFont(13 * s, true);
        var textSize = TextRenderer.MeasureText(hex, font, Size.Empty, TextFormatFlags.NoPadding);
        float pillW = textSize.Width + 20 * s, pillH = textSize.Height + 10 * s;
        float w = Math.Max(d, pillW), h = d + pillH * 0.6f;
        var bmp = new Bitmap((int)(w + 2 * shadow), (int)(h + 2 * shadow + 3 * s));
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var circle = new RectangleF(shadow + (w - d) / 2, shadow - 2 * s, d, d);
        Shadow(g, circle, d / 2, s);
        using (var b = new SolidBrush(Color.FromArgb(255, c))) g.FillEllipse(b, circle);
        using (var ring = new Pen(Color.White, 3 * s)) g.DrawEllipse(ring, RectangleF.Inflate(circle, -1.5f * s, -1.5f * s));
        // a little shine, so it reads as a blob of paint and not a flat dot
        using (var shine = new SolidBrush(Color.FromArgb(70, 255, 255, 255)))
            g.FillEllipse(shine, circle.X + d * 0.2f, circle.Y + d * 0.14f, d * 0.26f, d * 0.16f);
        var pill = new RectangleF(shadow + (w - pillW) / 2, circle.Bottom - pillH * 0.4f, pillW, pillH);
        Shadow(g, pill, pillH / 2, s * 0.6f);
        var pillBg = p.Dark ? Color.FromArgb(0x2C, 0x2C, 0x2C) : Color.White;
        Ui.FillRounded(g, pillBg, null, pill, pillH / 2);
        using (var layer = new Bitmap(textSize.Width, textSize.Height))
        {
            using (var lg = Graphics.FromImage(layer))
            {
                lg.Clear(pillBg);
                TextRenderer.DrawText(lg, hex, font, Point.Empty, p.Text, pillBg, TextFormatFlags.NoPadding);
            }
            g.DrawImageUnscaled(layer, (int)(pill.X + (pill.Width - textSize.Width) / 2), (int)(pill.Y + (pill.Height - textSize.Height) / 2));
        }
        return bmp;
    }

    // A soft shadow under a rounded shape: a few widening, fading layers, a touch lower than the shape.
    static void Shadow(Graphics g, RectangleF r, float radius, float s)
    {
        for (int i = 6; i >= 1; i--)
        {
            float grow = i * 1.4f * s;
            var layer = new RectangleF(r.X - grow, r.Y - grow + 3 * s, r.Width + 2 * grow, r.Height + 2 * grow);
            using var path = Ui.Rounded(layer, radius + grow);
            using var b = new SolidBrush(Color.FromArgb(14, 0, 0, 0));
            g.FillPath(b, path);
        }
    }

    [StructLayout(LayoutKind.Sequential)] struct POINT { public int x, y; }
    [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
}
