using System.Drawing.Drawing2D;
using Cropodile.Capture;
using Monitor = Cropodile.Capture.Monitor;

namespace Cropodile;

// The small card that pops up in the corner after a capture: the image, what was done with it, and a link to its
// folder. Click it to open the image. It never takes focus, waits while the pointer is on it, then fades away.
// Fully owner-drawn at the scale of the monitor it sits on (it is placed on the monitor of the capture).
sealed class Toast : Form
{
    const int FadeMs = 180;
    readonly int ShowMs = 5000;
    static Toast? _current;
    internal static Toast? Current => _current; // for tools/Probe

    readonly Bitmap _thumb;
    readonly string _title, _detail;
    readonly string? _path;
    readonly bool _textMode;
    readonly Action? _messageClick, _messageRightClick; // a plain message (installed / updated / update available)
    readonly bool _message;
    readonly string? _text; // text grab: the text that went to the clipboard
    readonly Monitor _monitor;
    readonly float _s;
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 15 };
    Rectangle _thumbRect, _linkRect, _closeRect;
    long _shownAt, _fadeFrom;
    bool _hover, _hoverLink, _hoverClose, _closing;

    public static void Show(Bitmap image, string? path, string title, string detail, Rectangle captureBounds) =>
        Open(image, path, false, null, title, detail, captureBounds);

    // Text grab: left click opens the text in the default editor, right click takes it off the clipboard, middle click
    // does nothing. `text` is null when nothing was found (a click just closes it).
    public static void ShowText(Bitmap image, string? text, string title, string detail, Rectangle captureBounds) =>
        Open(image, null, true, text, title, detail, captureBounds);

    // A message with a picture (the app icon): a left click runs `click`, any other click just closes it.
    public static void ShowMessage(Bitmap image, string title, string detail, Rectangle onScreen, Action? click, Action? rightClick = null, int showMs = 5000) =>
        Open(image, null, false, null, title, detail, onScreen, click, message: true, rightClick, showMs);

    static void Open(Bitmap image, string? path, bool textMode, string? text, string title, string detail, Rectangle captureBounds,
        Action? click = null, bool message = false, Action? rightClick = null, int showMs = 5000)
    {
        _current?.Close();
        var layout = DesktopLayout.Current();
        var m = layout.NearestMonitor(new Point(captureBounds.X + captureBounds.Width / 2, captureBounds.Y + captureBounds.Height / 2));
        _current = new Toast(image, path, textMode, text, title, detail, m, click, message, rightClick, showMs);
        _current.FormClosed += (s, _) => { if (_current == s) _current = null; };
        _current.Show();
    }

    Toast(Bitmap image, string? path, bool textMode, string? text, string title, string detail, Monitor m, Action? click, bool message, Action? rightClick, int showMs)
    {
        _messageRightClick = rightClick;
        ShowMs = showMs;
        _path = path;
        _messageClick = click;
        _message = message;
        _textMode = textMode;
        _text = text;
        _title = title;
        _detail = detail;
        _monitor = m;
        _s = m.Scale;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        Text = "Cropodile";
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Cursor = Cursors.Hand;
        Opacity = 0;

        int pad = Px(12), width = Px(320), maxThumbH = Px(170);
        int innerW = width - 2 * pad;
        float fit = Math.Min(1f, Math.Min(innerW / (float)image.Width, maxThumbH / (float)image.Height));
        var tsize = new Size(Math.Max(1, (int)(image.Width * fit)), Math.Max(1, (int)(image.Height * fit)));
        _thumb = new Bitmap(tsize.Width, tsize.Height);
        using (var g = Graphics.FromImage(_thumb))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(image, new Rectangle(Point.Empty, tsize));
        }
        int thumbBoxH = Math.Max(tsize.Height, Px(60));
        _thumbRect = new Rectangle(pad, pad, innerW, thumbBoxH);
        int textTop = pad + thumbBoxH + Px(10);
        int lineH = Theme.PixelFont(14 * _s, true).Height;
        int height = textTop + lineH + Theme.PixelFont(12 * _s).Height + Px(4) + pad;
        var linkSize = TextRenderer.MeasureText("Show in folder", Theme.PixelFont(12 * _s), Size.Empty, TextFormatFlags.NoPadding);
        _linkRect = new Rectangle(width - pad - linkSize.Width, textTop + Px(2), linkSize.Width, lineH);
        _closeRect = new Rectangle(width - pad - Px(28), pad + Px(4), Px(24), Px(24));
        var wa = m.WorkArea;
        Bounds = new Rectangle(wa.Right - width - Px(16), wa.Bottom - height - Px(16), width, height);
        _timer.Tick += (_, _) => Tick();
    }

    int Px(float v) => (int)Math.Round(v * _s);

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= (int)(Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
            cp.ClassStyle |= 0x20000; // CS_DROPSHADOW
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int round = 2; // DWMWCP_ROUND
        Native.DwmSetWindowAttribute(Handle, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
        int dark = Theme.Current.Dark ? 1 : 0;
        Native.DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
        Native.SetWindowPos(Handle, Native.HWND_TOPMOST, Bounds.X, Bounds.Y, Bounds.Width, Bounds.Height, Native.SWP_NOACTIVATE);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Native.WM_DPICHANGED) { m.Result = IntPtr.Zero; return; } // drawn for its monitor already
        base.WndProc(ref m);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _shownAt = Environment.TickCount64;
        _timer.Start();
    }

    void Tick()
    {
        long now = Environment.TickCount64;
        if (_closing)
        {
            double t = (now - _fadeFrom) / (double)FadeMs;
            if (t >= 1) { Close(); return; }
            Opacity = 1 - t;
            return;
        }
        if (Opacity < 1) Opacity = Math.Min(1, (now - _shownAt) / (double)FadeMs);
        if (_hover) _shownAt = Math.Max(_shownAt, now - ShowMs + 1500); // after leaving it, it stays a moment longer
        else if (now - _shownAt > ShowMs) FadeOut();
    }

    void FadeOut()
    {
        if (_closing) return;
        _closing = true;
        _fadeFrom = Environment.TickCount64;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        bool link = _path != null && _linkRect.Contains(e.Location), close = _closeRect.Contains(e.Location);
        if (!_hover || link != _hoverLink || close != _hoverClose) { _hover = true; _hoverLink = link; _hoverClose = close; Invalidate(); }
        if (_closing) { _closing = false; Opacity = 1; }
    }

    protected override void OnMouseLeave(EventArgs e) { _hover = _hoverLink = _hoverClose = false; Invalidate(); }

    // Left click: open. Middle click: show in its folder. Right click: delete the file (the clipboard keeps the
    // capture) and close, at once, as Nathan asked. The x only closes.
    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (_closeRect.Contains(e.Location)) { Close(); return; }
        if (_message)
        {
            var action = e.Button == MouseButtons.Left ? _messageClick : e.Button == MouseButtons.Right ? _messageRightClick : null;
            try { action?.Invoke(); } catch { }
            Close();
            return;
        }
        if (_textMode)
        {
            if (e.Button == MouseButtons.Middle) return;
            if (e.Button == MouseButtons.Right && _text != null) Output.ClearTextIfOurs(_text);
            else if (e.Button == MouseButtons.Left && _text != null)
                try { Output.Open(Output.SaveTempText(_text)); } catch { }
            Close();
            return;
        }
        if (e.Button == MouseButtons.Right)
        {
            if (_path != null) Output.DeleteKeepingClipboard(_path);
            Close();
            return;
        }
        if (e.Button == MouseButtons.Middle)
        {
            if (_path != null) Output.ShowInFolder(_path);
            Close();
            return;
        }
        if (e.Button != MouseButtons.Left || _path == null) return;
        if (_linkRect.Contains(e.Location)) Output.ShowInFolder(_path);
        else Output.Open(_path);
        Close();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = Theme.Current;
        var g = e.Graphics;
        g.Clear(_hover ? Theme.Blend(p.Card, p.Text, 0.96f) : p.Card);
        using (var border = new Pen(p.CardBorder)) g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);

        // thumbnail, centred, on a checkerboard so transparent parts read as such
        var t = new Rectangle(_thumbRect.X + (_thumbRect.Width - _thumb.Width) / 2, _thumbRect.Y + (_thumbRect.Height - _thumb.Height) / 2, _thumb.Width, _thumb.Height);
        var state = g.Save();
        using (var clip = Ui.Rounded(_thumbRect, Px(6))) g.SetClip(clip);
        using (var bg = new SolidBrush(p.Dark ? Color.FromArgb(0x1A, 0x1A, 0x1A) : Color.FromArgb(0xEE, 0xEE, 0xEE))) g.FillRectangle(bg, _thumbRect);
        if (!_message) // a capture: transparent parts read as such
            using (var check = new HatchBrush(HatchStyle.LargeCheckerBoard, p.Dark ? Color.FromArgb(0x30, 0x30, 0x30) : Color.FromArgb(0xDD, 0xDD, 0xDD), Color.Transparent))
                g.FillRectangle(check, t);
        g.DrawImage(_thumb, t);
        g.Restore(state);

        int pad = _thumbRect.X, textTop = _thumbRect.Bottom + Px(10);
        var titleFont = Theme.PixelFont(14 * _s, true);
        var small = Theme.PixelFont(12 * _s);
        var flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
        int textRight = _path != null ? _linkRect.Left - Px(8) : Width - pad;
        TextRenderer.DrawText(g, _title, titleFont, new Rectangle(pad, textTop, textRight - pad, titleFont.Height), p.Text, flags);
        TextRenderer.DrawText(g, _detail, small, new Rectangle(pad, textTop + titleFont.Height + Px(2), Width - 2 * pad, small.Height + Px(2)), p.TextSecondary, flags);
        if (_path != null)
        {
            using var u = new Font(small, _hoverLink ? FontStyle.Underline : FontStyle.Regular);
            TextRenderer.DrawText(g, "Show in folder", u, _linkRect, _hoverLink ? p.Text : p.TextSecondary, flags | TextFormatFlags.VerticalCenter);
        }
        if (_hover)
        {
            if (_hoverClose) Ui.FillRounded(g, Color.FromArgb(200, 0, 0, 0), null, _closeRect, Px(4));
            else Ui.FillRounded(g, Color.FromArgb(120, 0, 0, 0), null, _closeRect, Px(4));
            using var pen = new Pen(Color.White, Math.Max(1, 1.5f * _s));
            int c = Px(7);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.DrawLine(pen, _closeRect.Left + c, _closeRect.Top + c, _closeRect.Right - c, _closeRect.Bottom - c);
            g.DrawLine(pen, _closeRect.Right - c, _closeRect.Top + c, _closeRect.Left + c, _closeRect.Bottom - c);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _timer.Dispose(); _thumb.Dispose(); }
        base.Dispose(disposing);
    }
}
