using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace Cropodile.Capture;

public enum SelectionKind { Region, Window, Monitor }

// What the user picked, in physical desktop pixels.
public sealed record Selection(Rectangle Bounds, SelectionKind Kind, WindowInfo? Window);

// PickPixel: grab color mode. The screen stays bright, the magnifier is always on, a click picks the pixel under the
// pointer (a 1 x 1 selection) instead of a window or an area.
public sealed record PickerOptions(bool Magnifier = true, bool Crosshair = true, bool DetectWindows = true, string? Hint = null, bool PickPixel = false);

// The region picker: shows the frozen snapshot dimmed over every monitor, lets the user drag a rectangle anywhere
// (across monitors too) or click a window, and returns the selection. It knows nothing about what happens next, so
// screen recording can reuse it later to pick the area to record.
//
// Mixed DPI: there is one borderless overlay per monitor, each covering exactly its monitor, instead of one big window
// across the desktop. A window spanning monitors of different scaling gets one DPI from Windows (and is rescaled when
// that changes); a window per monitor never spans, so each paints its own monitor's pixels 1:1. The pointer position
// comes from GetCursorPos (physical desktop pixels in this Per-Monitor V2 process), never from per-window client
// coordinates, so a drag that starts on one monitor and ends on another needs no conversion at all.
public sealed class RegionPicker : IDisposable
{
    public static readonly Color Brand = Color.FromArgb(0xFF, 0x6F, 0x59);
    const int DragThreshold = 3;

    readonly Snapshot _snap;
    readonly DesktopLayout _layout;
    readonly PickerOptions _opt;
    readonly List<Overlay> _overlays = [];
    readonly TaskCompletionSource<Selection?> _done = new();

    Point _cursor;
    Point? _anchor;      // mouse down position while the left button is held
    bool _dragging;
    Selection? _hover;   // window or monitor under the pointer, when not dragging
    List<Rectangle> _drawn = []; // desktop areas painted with decorations last time

    RegionPicker(Snapshot snap, PickerOptions opt)
    {
        _snap = snap;
        _layout = snap.Layout;
        _opt = opt;
    }

    // Shows the picker and completes when the user selects (or cancels: null). Call on the UI thread.
    public static async Task<Selection?> Pick(Snapshot snap, PickerOptions? options = null)
    {
        using var p = new RegionPicker(snap, options ?? new PickerOptions());
        p.Show();
        return await p._done.Task;
    }

    // Renders what the picker would show on every monitor for a given pointer (and drag start), without opening any
    // window. For checking the drawing (tools/Probe), since the real picker takes over all screens.
    public static Bitmap RenderPreview(Snapshot snap, Point cursor, Point? anchor, PickerOptions? options = null)
    {
        using var p = new RegionPicker(snap, options ?? new PickerOptions());
        p._cursor = snap.Layout.Clamp(cursor);
        p._anchor = anchor;
        p._dragging = anchor != null;
        p._hover = p.HoverAt(p._cursor);
        var result = new Bitmap(snap.Layout.Bounds.Width, snap.Layout.Bounds.Height);
        using var g = Graphics.FromImage(result);
        foreach (var m in snap.Layout.Monitors)
        {
            using var o = new Overlay(p, m);
            using var part = new Bitmap(m.Bounds.Width, m.Bounds.Height);
            using (var pg = Graphics.FromImage(part)) p.Paint(o, pg, new Rectangle(Point.Empty, m.Bounds.Size));
            g.DrawImageUnscaled(part, snap.Layout.ToImage(m.Bounds.Location));
        }
        return result;
    }

    void Show()
    {
        _cursor = _layout.Clamp(Native.CursorPos());
        _hover = HoverAt(_cursor);
        foreach (var m in _layout.Monitors) _overlays.Add(new Overlay(this, m));
        _drawn = Decorations();
        foreach (var o in _overlays) o.Show();
        // Keyboard focus (Esc, arrows) goes to the overlay under the pointer. A hotkey press allows us to take the foreground.
        var under = _overlays.FirstOrDefault(o => o.Monitor.Bounds.Contains(_cursor)) ?? _overlays[0];
        Native.SetForegroundWindow(under.Handle);
        under.Activate();
        under.Focus();
    }

    void Finish(Selection? result)
    {
        foreach (var o in _overlays) o.Hide();
        _done.TrySetResult(result);
    }

    public void Dispose()
    {
        foreach (var o in _overlays) o.Dispose();
        _overlays.Clear();
    }

    // ---- input (desktop coordinates) ----

    Selection? HoverAt(Point p)
    {
        if (_opt.DetectWindows && WindowInfo.At(_snap.Windows, p) is { } w)
        {
            var r = Rectangle.Intersect(w.Bounds, _layout.Bounds);
            if (r.Width > 0 && r.Height > 0) return new Selection(r, SelectionKind.Window, w);
        }
        var m = _layout.NearestMonitor(p);
        return new Selection(m.Bounds, SelectionKind.Monitor, null);
    }

    Selection PixelSelection => new(new Rectangle(_cursor, new Size(1, 1)), SelectionKind.Region, null);

    bool Magnifier => _opt.Magnifier || _opt.PickPixel;

    Rectangle DragRect => _anchor is Point a ? _layout.Span(a, _cursor) : Rectangle.Empty;

    void PointerMoved()
    {
        var p = _layout.Clamp(Native.CursorPos());
        if (p == _cursor) return;
        _cursor = p;
        if (_anchor is Point a && !_dragging && (Math.Abs(p.X - a.X) > DragThreshold || Math.Abs(p.Y - a.Y) > DragThreshold)) _dragging = true;
        if (!_dragging) _hover = HoverAt(p);
        Redraw();
    }

    void LeftDown()
    {
        _cursor = _layout.Clamp(Native.CursorPos());
        _anchor = _cursor;
        _dragging = false;
    }

    void LeftUp()
    {
        if (_anchor == null) return;
        _cursor = _layout.Clamp(Native.CursorPos());
        var r = DragRect;
        bool drag = _dragging;
        _anchor = null;
        _dragging = false;
        if (_opt.PickPixel) { Finish(PixelSelection); return; }
        if (drag && r.Width >= 2 && r.Height >= 2) Finish(new Selection(r, SelectionKind.Region, null));
        else if (HoverAt(_cursor) is { } h) Finish(h); // a click: the window (or monitor) under the pointer
        else Redraw();
    }

    void RightDown()
    {
        if (_anchor != null) { _anchor = null; _dragging = false; _hover = HoverAt(_cursor); Redraw(); }
        else Finish(null);
    }

    void Key(KeyEventArgs e)
    {
        int step = e.Shift ? 10 : 1;
        switch (e.KeyCode)
        {
            case Keys.Escape: Finish(null); break;
            case Keys.Enter when _opt.PickPixel: Finish(PixelSelection); break;
            case Keys.Enter when !_dragging && _hover != null: Finish(_hover); break;
            case Keys.Left: Nudge(-step, 0); break;
            case Keys.Right: Nudge(step, 0); break;
            case Keys.Up: Nudge(0, -step); break;
            case Keys.Down: Nudge(0, step); break;
            default: return;
        }
        e.Handled = true;
    }

    void Nudge(int dx, int dy)
    {
        var p = _layout.Clamp(new Point(_cursor.X + dx, _cursor.Y + dy));
        Native.SetCursorPos(p.X, p.Y);
        PointerMoved();
    }

    // ---- drawing ----

    // Repaints only what changed: the areas decorated last time and now, plus the band between the old and the new
    // selection (it switches between dim and bright).
    void Redraw()
    {
        var now = Decorations();
        foreach (var o in _overlays)
        {
            using var region = new Region(Rectangle.Empty);
            foreach (var r in _drawn) region.Union(r);
            foreach (var r in now) region.Union(r);
            region.Translate(-o.Monitor.Bounds.X, -o.Monitor.Bounds.Y);
            o.Invalidate(region);
        }
        _drawn = now;
        foreach (var o in _overlays) o.Update();
    }

    Rectangle Lit => _opt.PickPixel ? Rectangle.Empty : _dragging ? DragRect : _hover?.Bounds ?? Rectangle.Empty;

    // Desktop areas that differ from the plain dimmed snapshot right now.
    List<Rectangle> Decorations()
    {
        var list = new List<Rectangle>();
        var lit = Lit;
        if (!lit.IsEmpty)
        {
            int pad = (int)(4 * MaxScale);
            list.Add(Rectangle.Inflate(lit, pad, pad));
            list.Add(LabelRect(lit, LabelText(lit)));
        }
        if (_opt.Crosshair)
        {
            list.Add(new Rectangle(_layout.Bounds.X, _cursor.Y - 1, _layout.Bounds.Width, 3));
            list.Add(new Rectangle(_cursor.X - 1, _layout.Bounds.Y, 3, _layout.Bounds.Height));
        }
        if (Magnifier) list.Add(Rectangle.Inflate(MagnifierRect(), 2, 2));
        return list;
    }

    float MaxScale => _layout.Monitors.Max(m => m.Scale);

    string LabelText(Rectangle r) =>
        !_dragging && _hover?.Window is { } w && w.Title.Length > 0
            ? $"{Truncate(w.Title, 48)}  ·  {r.Width} × {r.Height}"
            : $"{r.Width} × {r.Height}";

    static string Truncate(string s, int n) => s.Length <= n ? s : s[..(n - 1)] + "…";

    // The size label sits above the selection's top-left corner, or inside it when there is no room above.
    Rectangle LabelRect(Rectangle lit, string text)
    {
        var m = _layout.NearestMonitor(lit.Location);
        var font = Theme.PixelFont(13 * m.Scale, true);
        var size = TextRenderer.MeasureText(text, font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        int padX = (int)(8 * m.Scale), h = size.Height + (int)(6 * m.Scale), w = size.Width + 2 * padX, gap = (int)(6 * m.Scale);
        int x = Math.Clamp(lit.X, m.Bounds.Left, Math.Max(m.Bounds.Left, m.Bounds.Right - w));
        int y = lit.Y - h - gap >= m.Bounds.Top ? lit.Y - h - gap : lit.Y + gap;
        return new Rectangle(x, Math.Min(y, m.Bounds.Bottom - h), w, h);
    }

    const int MagSource = 15, MagZoom = 8;

    Rectangle MagnifierRect()
    {
        var m = _layout.NearestMonitor(_cursor);
        int size = (int)(MagSource * MagZoom * m.Scale), info = (int)(42 * m.Scale), off = (int)(24 * m.Scale);
        int h = size + info;
        int x = _cursor.X + off + size <= m.Bounds.Right ? _cursor.X + off : _cursor.X - off - size;
        int y = _cursor.Y + off + h <= m.Bounds.Bottom ? _cursor.Y + off : _cursor.Y - off - h;
        x = Math.Clamp(x, m.Bounds.Left, m.Bounds.Right - size);
        y = Math.Clamp(y, m.Bounds.Top, m.Bounds.Bottom - h);
        return new Rectangle(x, y, size, h);
    }

    // Paints one overlay. g is in the overlay's client coordinates (= desktop - monitor origin).
    void Paint(Overlay o, Graphics g, Rectangle clip)
    {
        var mb = o.Monitor.Bounds;
        g.CompositingMode = CompositingMode.SourceCopy;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(_opt.PickPixel ? o.Bright : o.Dim, clip, clip, GraphicsUnit.Pixel);

        var lit = Lit;
        if (!lit.IsEmpty)
        {
            var local = Rectangle.Intersect(lit with { X = lit.X - mb.X, Y = lit.Y - mb.Y }, clip);
            if (local.Width > 0 && local.Height > 0) g.DrawImage(o.Bright, local, local, GraphicsUnit.Pixel);
        }
        g.CompositingMode = CompositingMode.SourceOver;
        g.PixelOffsetMode = PixelOffsetMode.Default;
        g.TranslateTransform(-mb.X, -mb.Y); // from here on, draw in desktop coordinates
        float s = o.Monitor.Scale;

        if (_opt.Crosshair && !(Magnifier && MagnifierRect().Contains(_cursor)))
        {
            using var dark = new Pen(Color.FromArgb(110, 0, 0, 0), 1);
            using var light = new Pen(Color.FromArgb(200, 255, 255, 255), 1);
            g.DrawLine(dark, _layout.Bounds.Left, _cursor.Y + 1, _layout.Bounds.Right, _cursor.Y + 1);
            g.DrawLine(dark, _cursor.X + 1, _layout.Bounds.Top, _cursor.X + 1, _layout.Bounds.Bottom);
            g.DrawLine(light, _layout.Bounds.Left, _cursor.Y, _layout.Bounds.Right, _cursor.Y);
            g.DrawLine(light, _cursor.X, _layout.Bounds.Top, _cursor.X, _layout.Bounds.Bottom);
        }

        if (!lit.IsEmpty)
        {
            float w = Math.Max(1, (float)Math.Round(2 * s));
            using (var pen = new Pen(Brand, w))
            {
                var b = RectangleF.Inflate(lit, w / 2, w / 2); // the border sits just outside what gets captured
                g.DrawRectangle(pen, b.X, b.Y, b.Width, b.Height);
            }
            var text = LabelText(lit);
            var lr = LabelRect(lit, text);
            if (mb.IntersectsWith(lr)) DrawLabel(g, lr, text, o.Monitor);
        }

        if (_opt.Hint is { } hint) // e.g. "Pick what to record": top centre of every monitor
        {
            var font = Theme.PixelFont(13 * s, true);
            var size = TextRenderer.MeasureText(hint, font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            int w = size.Width + (int)(24 * s), h = size.Height + (int)(12 * s);
            DrawLabel(g, new Rectangle(mb.X + (mb.Width - w) / 2, mb.Y + (int)(24 * s), w, h), hint, o.Monitor);
        }
        if (Magnifier && o.Monitor == _layout.NearestMonitor(_cursor)) DrawMagnifier(g, o.Monitor);
    }

    void DrawLabel(Graphics g, Rectangle r, string text, Monitor m)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Ui.Rounded(r, r.Height / 2f))
        using (var b = new SolidBrush(Color.FromArgb(230, 24, 24, 24)))
            g.FillPath(b, path);
        g.SmoothingMode = SmoothingMode.None;
        var font = Theme.PixelFont(13 * m.Scale, true);
        TextRenderer.DrawText(g, text, font, r, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
            TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsTranslateTransform);
    }

    void DrawMagnifier(Graphics g, Monitor m)
    {
        var r = MagnifierRect();
        float s = m.Scale;
        int size = r.Width;
        var zoom = new Rectangle(r.X, r.Y, size, size);
        var src = new Rectangle(_cursor.X - MagSource / 2, _cursor.Y - MagSource / 2, MagSource, MagSource);
        var img = _layout.ToImage(src);
        var radius = 10 * s;

        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var outline = Ui.Rounded(r, radius);
        using (var bg = new SolidBrush(Color.FromArgb(240, 24, 24, 24))) g.FillPath(bg, outline);
        var state = g.Save();
        using (var topClip = Ui.Rounded(new RectangleF(zoom.X, zoom.Y, zoom.Width, zoom.Height + radius), radius)) g.SetClip(topClip);
        g.SetClip(zoom, CombineMode.Intersect);
        g.SmoothingMode = SmoothingMode.None;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        using (var black = new SolidBrush(Color.Black)) g.FillRectangle(black, zoom);
        g.DrawImage(_snap.Image, zoom, img, GraphicsUnit.Pixel);
        g.PixelOffsetMode = PixelOffsetMode.Default;
        float cell = size / (float)MagSource;
        using (var grid = new Pen(Color.FromArgb(28, 255, 255, 255), 1))
            for (int i = 1; i < MagSource; i++)
            {
                g.DrawLine(grid, zoom.X + i * cell, zoom.Y, zoom.X + i * cell, zoom.Bottom);
                g.DrawLine(grid, zoom.X, zoom.Y + i * cell, zoom.Right, zoom.Y + i * cell);
            }
        int c = MagSource / 2;
        using (var mark = new Pen(Brand, Math.Max(1, 2 * s / 1.5f)))
            g.DrawRectangle(mark, zoom.X + c * cell, zoom.Y + c * cell, cell, cell);
        g.Restore(state);

        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var border = new Pen(Color.FromArgb(90, 255, 255, 255), 1)) g.DrawPath(border, outline);
        g.SmoothingMode = SmoothingMode.None;

        // two lines under the zoom: the colour (swatch + hex) and the position on this monitor
        var px = PixelAt(_cursor);
        var info = new Rectangle(r.X, zoom.Bottom, r.Width, r.Height - size);
        var font = Theme.PixelFont(12 * m.Scale);
        int lineH = info.Height / 2 - (int)(2 * s), x0 = (int)(info.X + 10 * s), top = (int)(info.Y + 3 * s);
        float sw = 10 * s;
        using (var sb = new SolidBrush(px)) g.FillRectangle(sb, x0, top + (lineH - sw) / 2, sw, sw);
        using (var sp = new Pen(Color.FromArgb(120, 255, 255, 255))) g.DrawRectangle(sp, x0, top + (lineH - sw) / 2, sw, sw);
        var local = DesktopLayout.ToClient(m, _cursor);
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsTranslateTransform;
        var color = Color.FromArgb(230, 230, 230);
        TextRenderer.DrawText(g, $"#{px.R:X2}{px.G:X2}{px.B:X2}", font, new Rectangle((int)(x0 + sw + 6 * s), top, info.Right - x0, lineH), color, flags);
        TextRenderer.DrawText(g, $"{local.X}, {local.Y}", font, new Rectangle(x0, top + lineH, info.Right - x0, lineH), Color.FromArgb(170, 170, 170), flags);
    }

    Color PixelAt(Point desktop) => PixelOf(_snap, desktop);

    // The colour of one desktop pixel in a snapshot (opaque; black outside every monitor).
    public static Color PixelOf(Snapshot snap, Point desktop)
    {
        var p = snap.Layout.ToImage(desktop);
        if (p.X < 0 || p.Y < 0 || p.X >= snap.Image.Width || p.Y >= snap.Image.Height) return Color.Black;
        var c = snap.Image.GetPixel(p.X, p.Y);
        return Color.FromArgb(255, c.R, c.G, c.B);
    }

    // ---- one overlay per monitor ----

    sealed class Overlay : Form
    {
        readonly RegionPicker _owner;
        public Monitor Monitor { get; }
        public Bitmap Bright { get; }
        public Bitmap Dim { get; }

        public Overlay(RegionPicker owner, Monitor m)
        {
            _owner = owner;
            Monitor = m;
            (Bright, Dim) = MakeBitmaps(owner._snap, m);
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            Bounds = m.Bounds; // physical pixels (Per-Monitor V2), so the window is born on its own monitor at its DPI
            Cursor = Cursors.Cross;
            KeyPreview = true;
            Text = "Cropodile";
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= (int)Native.WS_EX_TOOLWINDOW; // not in Alt+Tab
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            PinBounds();
        }

        void PinBounds() => Native.SetWindowPos(Handle, Native.HWND_TOPMOST, Monitor.Bounds.X, Monitor.Bounds.Y,
            Monitor.Bounds.Width, Monitor.Bounds.Height, Native.SWP_NOACTIVATE);

        protected override void WndProc(ref Message m)
        {
            // Never let WinForms rescale or move an overlay for a DPI change: it always covers its monitor 1:1.
            if (m.Msg == Native.WM_DPICHANGED) { PinBounds(); m.Result = IntPtr.Zero; return; }
            base.WndProc(ref m);
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }
        protected override void OnPaint(PaintEventArgs e) => _owner.Paint(this, e.Graphics, e.ClipRectangle);
        protected override void OnMouseMove(MouseEventArgs e) => _owner.PointerMoved();
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) _owner.LeftDown();
            else if (e.Button == MouseButtons.Right) _owner.RightDown();
        }
        protected override void OnMouseUp(MouseEventArgs e) { if (e.Button == MouseButtons.Left) _owner.LeftUp(); }
        protected override void OnKeyDown(KeyEventArgs e) => _owner.Key(e);
        protected override bool IsInputKey(Keys k) => (k & Keys.KeyCode) is Keys.Left or Keys.Right or Keys.Up or Keys.Down || base.IsInputKey(k);
        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            // Focus moved to another of our overlays (fine) or to another app (Alt+Tab, Win key): then cancel.
            BeginInvoke(() =>
            {
                var fg = Native.GetForegroundWindow();
                if (Visible && !_owner._overlays.Any(o => o.IsHandleCreated && o.Handle == fg)) _owner.Finish(null);
            });
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { Bright.Dispose(); Dim.Dispose(); }
            base.Dispose(disposing);
        }

        // This monitor's part of the snapshot, as-is and dimmed, in the fastest format for GDI+ to draw (PArgb).
        static unsafe (Bitmap bright, Bitmap dim) MakeBitmaps(Snapshot snap, Monitor m)
        {
            var src = snap.Layout.ToImage(m.Bounds);
            var bright = new Bitmap(m.Bounds.Width, m.Bounds.Height, PixelFormat.Format32bppPArgb);
            var dim = new Bitmap(m.Bounds.Width, m.Bounds.Height, PixelFormat.Format32bppPArgb);
            var s = snap.Image.LockBits(src, ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
            var b = bright.LockBits(new Rectangle(Point.Empty, bright.Size), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            var d = dim.LockBits(new Rectangle(Point.Empty, dim.Size), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            try
            {
                Parallel.For(0, m.Bounds.Height, y =>
                {
                    var from = new Span<uint>((byte*)s.Scan0 + y * s.Stride, m.Bounds.Width);
                    var to = new Span<uint>((byte*)b.Scan0 + y * b.Stride, m.Bounds.Width);
                    var shade = new Span<uint>((byte*)d.Scan0 + y * d.Stride, m.Bounds.Width);
                    for (int x = 0; x < from.Length; x++)
                    {
                        uint px = from[x] | 0xFF000000;
                        to[x] = px;
                        // 55% brightness: (c * 141) >> 8 per channel
                        uint r = ((px >> 16) & 0xFF) * 141 >> 8, g = ((px >> 8) & 0xFF) * 141 >> 8, bl = (px & 0xFF) * 141 >> 8;
                        shade[x] = 0xFF000000 | (r << 16) | (g << 8) | bl;
                    }
                });
            }
            finally
            {
                snap.Image.UnlockBits(s);
                bright.UnlockBits(b);
                dim.UnlockBits(d);
            }
            return (bright, dim);
        }
    }
}
