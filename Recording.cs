using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Cropodile.Capture;
using Monitor = Cropodile.Capture.Monitor;

namespace Cropodile;

// The on-screen side of a recording: the 1-second ring before it starts, a green frame just outside the recorded
// area, and a small pill with the time, Stop and Cancel. Every one of these windows is excluded from capture
// (and sits outside the area anyway), never takes focus, and is drawn at its own monitor's scale.
sealed class RecordingSession : IDisposable
{
    public const int CountdownMs = 1000;

    readonly Rectangle _area;
    readonly DesktopLayout _layout;
    readonly List<Form> _frame = [];
    ControlPill? _pill;

    public event Action? StopClicked, CancelClicked;
    internal Form? Pill => _pill; // for tools/Probe

    public RecordingSession(Rectangle area, DesktopLayout layout)
    {
        _area = area;
        _layout = layout;
    }

    // Shows the frame and the ring; completes after the ring has filled (true), or false if cancelled meanwhile.
    public async Task<bool> Countdown(CancellationToken cancel)
    {
        ShowFrame();
        var m = _layout.NearestMonitor(new Point(_area.X + _area.Width / 2, _area.Y + _area.Height / 2));
        using var ring = new Ring(m, Rectangle.Intersect(_area, m.Bounds));
        ring.Show();
        var start = Environment.TickCount64;
        while (Environment.TickCount64 - start < CountdownMs)
        {
            if (cancel.IsCancellationRequested) return false;
            ring.Draw((Environment.TickCount64 - start) / (float)CountdownMs);
            await Task.Delay(15);
        }
        ring.Draw(1);
        await Task.Delay(60);
        return !cancel.IsCancellationRequested;
    }

    public void ShowControls(ScreenRecorder recorder)
    {
        _pill = new ControlPill(recorder, _area, _layout);
        _pill.StopClicked += () => StopClicked?.Invoke();
        _pill.CancelClicked += () => CancelClicked?.Invoke();
        _pill.Show();
    }

    // A 3-pixel (at 100%) green line on each side, just outside the area.
    void ShowFrame()
    {
        var m = _layout.NearestMonitor(_area.Location);
        int t = Math.Max(2, (int)Math.Round(3 * m.Scale)), gap = Math.Max(1, (int)m.Scale);
        var a = Rectangle.Inflate(_area, gap, gap);
        foreach (var r in new[]
        {
            new Rectangle(a.Left - t, a.Top - t, a.Width + 2 * t, t), new Rectangle(a.Left - t, a.Bottom, a.Width + 2 * t, t),
            new Rectangle(a.Left - t, a.Top, t, a.Height), new Rectangle(a.Right, a.Top, t, a.Height),
        })
        {
            var bar = new Bar(r);
            bar.Show();
            _frame.Add(bar);
        }
    }

    public void Dispose()
    {
        foreach (var f in _frame) f.Dispose();
        _frame.Clear();
        _pill?.Dispose();
        _pill = null;
    }

    // ---- windows ----

    // Base for every recording window: borderless, topmost, never activated, no taskbar or Alt+Tab entry, excluded from
    // capture, and pinned to its physical bounds whatever DPI Windows thinks it has.
    abstract class Overlay : Form
    {
        protected readonly Rectangle Place;
        readonly bool _clickThrough;

        protected Overlay(Rectangle place, bool clickThrough)
        {
            Place = place;
            _clickThrough = clickThrough;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            Bounds = place;
            Text = "Cropodile";
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= (int)(Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE) | (_clickThrough ? (int)(Native.WS_EX_TRANSPARENT | Native.WS_EX_LAYERED) : 0);
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.SetWindowDisplayAffinity(Handle, Native.WDA_EXCLUDEFROMCAPTURE);
            Pin();
        }

        protected void Pin() => Native.SetWindowPos(Handle, Native.HWND_TOPMOST, Place.X, Place.Y, Place.Width, Place.Height, Native.SWP_NOACTIVATE);

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_DPICHANGED) { Pin(); m.Result = IntPtr.Zero; return; }
            if (m.Msg == 0x21 /* WM_MOUSEACTIVATE */) { m.Result = 3; return; } // MA_NOACTIVATE: clicks never take focus
            base.WndProc(ref m);
        }
    }

    sealed class Bar : Overlay
    {
        public Bar(Rectangle r) : base(r, true) { BackColor = Glyph.Green; }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.SetLayeredWindowAttributes(Handle, 0, 235, 2 /* LWA_ALPHA */);
        }
    }

    // A per-pixel-alpha window (UpdateLayeredWindow): the countdown ring.
    sealed class Ring : Overlay
    {
        readonly float _s;

        public Ring(Monitor m, Rectangle area) : base(Centered(m, area), true) { _s = m.Scale; }

        static Rectangle Centered(Monitor m, Rectangle area)
        {
            int d = (int)(112 * m.Scale);
            if (area.IsEmpty) area = m.Bounds;
            return new Rectangle(area.X + (area.Width - d) / 2, area.Y + (area.Height - d) / 2, d, d);
        }

        // progress 0..1: a green arc sweeps once around, the centre dot turns red as it completes.
        public void Draw(float progress)
        {
            int d = Place.Width;
            using var bmp = new Bitmap(d, d, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float pad = 4 * _s, stroke = 8 * _s;
                using (var disc = new SolidBrush(Color.FromArgb(170, 16, 16, 16))) g.FillEllipse(disc, pad, pad, d - 2 * pad, d - 2 * pad);
                var arc = new RectangleF(pad + stroke, pad + stroke, d - 2 * (pad + stroke), d - 2 * (pad + stroke));
                using (var track = new Pen(Color.FromArgb(60, 255, 255, 255), stroke)) g.DrawEllipse(track, arc);
                float eased = 1 - (1 - progress) * (1 - progress);
                using (var sweep = new Pen(Glyph.Green, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    if (eased > 0.001f) g.DrawArc(sweep, arc, -90, 360 * eased);
                float r = (10 + 6 * eased) * _s;
                var red = Color.FromArgb(255, (int)(255 - 20 * eased), (int)(255 - 200 * eased), (int)(255 - 200 * eased));
                using var dot = new SolidBrush(red);
                g.FillEllipse(dot, d / 2f - r, d / 2f - r, 2 * r, 2 * r);
            }
            Layered.Present(this, bmp, Place.Location);
        }
    }

    // Time, progress to the limit, Stop and Cancel. Clickable, but never takes focus.
    sealed class ControlPill : Overlay
    {
        readonly ScreenRecorder _rec;
        readonly float _s;
        readonly System.Windows.Forms.Timer _timer = new() { Interval = 100 };
        Rectangle _stop, _cancel;
        int _hover; // 1 = stop, 2 = cancel
        public event Action? StopClicked, CancelClicked;

        public ControlPill(ScreenRecorder rec, Rectangle area, DesktopLayout layout) : base(PlaceFor(area, layout, out float s), false)
        {
            _rec = rec;
            _s = s;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = Color.FromArgb(0x1C, 0x1C, 0x1C);
            int b = (int)(32 * s), m = (int)(6 * s);
            _cancel = new Rectangle(Width - m - b, (Height - b) / 2, b, b);
            _stop = new Rectangle(_cancel.Left - (int)(4 * s) - b, (Height - b) / 2, b, b);
            _timer.Tick += (_, _) => Invalidate();
            _timer.Start();
        }

        // Centred under the area if there is room on that monitor, otherwise above it, otherwise inside its bottom edge.
        static Rectangle PlaceFor(Rectangle area, DesktopLayout layout, out float scale)
        {
            var below = new Point(area.X + area.Width / 2, Math.Min(area.Bottom + 1, layout.Bounds.Bottom - 1));
            var m = layout.NearestMonitor(below);
            scale = m.Scale;
            int w = (int)(250 * m.Scale), h = (int)(44 * m.Scale), gap = (int)(12 * m.Scale);
            var wa = m.WorkArea.IsEmpty ? m.Bounds : m.WorkArea;
            int x = Math.Clamp(area.X + area.Width / 2 - w / 2, wa.Left + gap, wa.Right - w - gap);
            int y = area.Bottom + gap + h <= wa.Bottom ? area.Bottom + gap
                : area.Top - gap - h >= wa.Top ? area.Top - gap - h
                : Math.Min(area.Bottom, wa.Bottom) - gap - h;
            return new Rectangle(x, y, w, h);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int round = 2;
            Native.DwmSetWindowAttribute(Handle, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
            int dark = 1;
            Native.DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int h = _stop.Contains(e.Location) ? 1 : _cancel.Contains(e.Location) ? 2 : 0;
            if (h != _hover) { _hover = h; Cursor = h != 0 ? Cursors.Hand : Cursors.Default; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e) { _hover = 0; Invalidate(); }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            if (_stop.Contains(e.Location)) StopClicked?.Invoke();
            else if (_cancel.Contains(e.Location)) CancelClicked?.Invoke();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);
            float s = _s;
            var elapsed = _rec.Elapsed;
            double max = _rec.Max.TotalSeconds, t = Math.Min(elapsed.TotalSeconds, max);
            // pulsing red dot
            float pulse = 0.75f + 0.25f * (float)Math.Abs(Math.Sin(elapsed.TotalSeconds * Math.PI));
            float r = 6 * s;
            using (var red = new SolidBrush(Color.FromArgb((int)(255 * pulse), 0xF0, 0x44, 0x3A))) g.FillEllipse(red, 14 * s - r, Height / 2f - r, 2 * r, 2 * r);
            // time
            var font = Theme.PixelFont(14 * s, true);
            var text = $"{(int)t / 60}:{(int)t % 60:00}";
            var tr = new Rectangle((int)(28 * s), 0, (int)(44 * s), Height - (int)(6 * s));
            TextRenderer.DrawText(g, text, font, tr, Color.White, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            // progress towards the limit
            float x0 = 74 * s, x1 = _stop.Left - 10 * s, y = Height / 2f;
            using (var track = new Pen(Color.FromArgb(70, 255, 255, 255), 4 * s) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawLine(track, x0, y, x1, y);
            float p = (float)(t / max);
            using (var bar = new Pen(Glyph.Green, 4 * s) { StartCap = LineCap.Round, EndCap = LineCap.Round }) if (p > 0.01f) g.DrawLine(bar, x0, y, x0 + (x1 - x0) * p, y);
            var small = Theme.PixelFont(11 * s);
            TextRenderer.DrawText(g, $"{(int)max}s", small, new Rectangle((int)x0, (int)(y + 4 * s), (int)(x1 - x0), (int)(16 * s)), Color.FromArgb(150, 150, 150),
                TextFormatFlags.Right | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            // buttons
            Button(g, _stop, _hover == 1, Color.FromArgb(0x3A, 0x3A, 0x3A));
            float q = 9 * s;
            using (var sq = new SolidBrush(Color.White))
                using (var path = Ui.Rounded(new RectangleF(_stop.X + _stop.Width / 2f - q / 2 - 1, _stop.Y + _stop.Height / 2f - q / 2 - 1, q + 2, q + 2), 2 * s)) g.FillPath(sq, path);
            Button(g, _cancel, _hover == 2, Color.FromArgb(0x3A, 0x3A, 0x3A));
            using var x = new Pen(Color.FromArgb(220, 220, 220), 1.6f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            float c = 6 * s;
            var cc = new PointF(_cancel.X + _cancel.Width / 2f, _cancel.Y + _cancel.Height / 2f);
            g.DrawLine(x, cc.X - c / 2 * 1.2f, cc.Y - c / 2 * 1.2f, cc.X + c / 2 * 1.2f, cc.Y + c / 2 * 1.2f);
            g.DrawLine(x, cc.X + c / 2 * 1.2f, cc.Y - c / 2 * 1.2f, cc.X - c / 2 * 1.2f, cc.Y + c / 2 * 1.2f);
        }

        void Button(Graphics g, Rectangle r, bool hover, Color fill)
        {
            using var path = Ui.Rounded(r, 8 * _s);
            using var b = new SolidBrush(hover ? Color.FromArgb(0x52, 0x52, 0x52) : fill);
            g.FillPath(b, path);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _timer.Dispose();
            base.Dispose(disposing);
        }
    }

    static class Layered
    {
        [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
        [StructLayout(LayoutKind.Sequential)] struct BLENDFUNCTION { public byte op, flags, alpha, format; }
        [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr dst, ref Native.POINT pos, ref SIZE size, IntPtr src, ref Native.POINT srcPos, int key, ref BLENDFUNCTION blend, int flags);

        public static void Present(Form f, Bitmap bmp, Point at)
        {
            var screen = Native.GetDC(IntPtr.Zero);
            var mem = Native.CreateCompatibleDC(screen);
            var hbmp = bmp.GetHbitmap(Color.FromArgb(0));
            var old = Native.SelectObject(mem, hbmp);
            try
            {
                var pos = new Native.POINT { x = at.X, y = at.Y };
                var size = new SIZE { cx = bmp.Width, cy = bmp.Height };
                var src = new Native.POINT();
                var blend = new BLENDFUNCTION { op = 0, flags = 0, alpha = 255, format = 1 /* AC_SRC_ALPHA */ };
                UpdateLayeredWindow(f.Handle, screen, ref pos, ref size, mem, ref src, 0, ref blend, 2 /* ULW_ALPHA */);
            }
            finally
            {
                Native.SelectObject(mem, old);
                Native.DeleteObject(hbmp);
                Native.DeleteDC(mem);
                Native.ReleaseDC(IntPtr.Zero, screen);
            }
        }
    }
}
