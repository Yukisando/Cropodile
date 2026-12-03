using System.Drawing.Drawing2D;

namespace Cropodile;

// Grab color's details: a palette strip (the colour in the middle, two matching variants on each side), then every
// format of the middle colour with a Copy button. Clicking a variant copies it and slides the strip so it becomes the
// middle, with new variants around it; the picked colour stays one click away ("Picked" under the strip, and a dot
// on its cell). One window at a time; a new pick replaces it. Esc closes it.
sealed class ColorForm : Form
{
    static ColorForm? _current;

    Color _origin;
    readonly TableLayoutPanel _root;
    readonly PaletteStrip _strip;
    readonly LinkLabel _picked;
    readonly List<(Label Value, ModernButton Copy)> _rows = [];
    int _index; // the middle cell, in steps from the picked colour

    Color Current => ColorFormats.Variant(_origin, _index);

    public static void ShowFor(Color color)
    {
        _current?.Close();
        _current = new ColorForm(color);
        _current.FormClosed += (s, _) => { if (_current == s) _current = null; };
        _current.Show();
        Native.SetForegroundWindow(_current.Handle);
        _current.Activate();
    }

    // A new grab while the window is open: show the new colour in it (strip reset to the middle) instead of
    // making the user re-click the toast. Returns false when no window is open.
    public static bool TryUpdate(Color color)
    {
        var f = _current;
        if (f == null || f.IsDisposed) return false;
        f._origin = Color.FromArgb(255, color.R, color.G, color.B);
        f.Pick(0, copy: false);
        f.Copy(0);
        return true;
    }

    internal ColorForm(Color color)
    {
        _origin = Color.FromArgb(255, color.R, color.G, color.B);
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96f / Theme.RenderScale, 96f / Theme.RenderScale);
        AutoScaleMode = AutoScaleMode.Dpi;
        Icon = TrayApp.AppIcon();
        Font = Theme.Body;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;
        TopMost = true;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        _root = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, Padding = new Padding(20) };
        _strip = new PaletteStrip(i => ColorFormats.Variant(_origin, i)) { Size = new Size(460, 104), Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = Padding.Empty };
        _strip.CellClicked += i => Pick(i);
        _root.Controls.Add(_strip);

        _picked = new LinkLabel { AutoSize = true, Margin = new Padding(0, 6, 0, 12), Font = Theme.Caption, Anchor = AnchorStyles.Left, UseMnemonic = false, Tag = "secondary" };
        _picked.LinkClicked += (_, _) => Pick(0);
        _root.Controls.Add(_picked);

        var card = new Card { Dock = DockStyle.Fill };
        var grid = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 3, Margin = Padding.Empty, Anchor = AnchorStyles.Left | AnchorStyles.Right };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        // wide enough for the longest value of any colour, so the window keeps its size while you browse
        int valueW = TextRenderer.MeasureText("new Color(0.000f, 0.000f, 0.000f)", Theme.BodyStrong).Width;
        int row = 0;
        foreach (var (name, _) in ColorFormats.All(_origin))
        {
            int top = row == 0 ? 0 : 6;
            var label = new Label { Text = name, AutoSize = true, Tag = "secondary", Anchor = AnchorStyles.Left, Margin = new Padding(0, top, 16, 0), UseMnemonic = false };
            var value = new Label { AutoSize = true, Font = Theme.BodyStrong, Anchor = AnchorStyles.Left, Margin = new Padding(0, top, 12, 0), UseMnemonic = false, Cursor = Cursors.Hand, MinimumSize = new Size(valueW, 0) };
            var copy = new ModernButton { Text = "Copy", Font = Theme.Body, MinimumSize = new Size(72, 30), Margin = new Padding(0, top, 0, 0) };
            int r = row;
            copy.Click += (_, _) => Copy(r);
            value.Click += (_, _) => Copy(r);
            grid.Controls.Add(label, 0, row);
            grid.Controls.Add(value, 1, row);
            grid.Controls.Add(copy, 2, row);
            _rows.Add((value, copy));
            row++;
        }
        card.Controls.Add(grid, 0, 0);
        card.SetColumnSpan(grid, 2);
        _root.Controls.Add(card);
        Controls.Add(_root);
        ShowColor();
        ResumeLayout();
        Theme.Changed += OnThemeChanged;
    }

    // A strip click: copy that colour, slide it to the middle, show its formats.
    internal void Pick(int index, bool copy = true)
    {
        _index = index;
        _strip.SlideTo(index);
        ShowColor();
        if (copy) Copy(0);
    }

    void ShowColor()
    {
        var c = Current;
        Text = ColorFormats.Hex(c) + " - Cropodile";
        var all = ColorFormats.All(c);
        for (int i = 0; i < _rows.Count; i++)
        {
            _rows[i].Value.Text = all[i].Value;
            _rows[i].Copy.Text = "Copy";
            _rows[i].Copy.Primary = false;
            _rows[i].Copy.Invalidate();
        }
        var hex = ColorFormats.Hex(_origin);
        _picked.Text = _index == 0 ? $"Picked {hex}  ·  click a neighbour to copy it and browse" : $"Picked {hex}  ·  back to it";
        _picked.LinkArea = _index == 0 ? new LinkArea(0, 0) : new LinkArea(_picked.Text.Length - "back to it".Length, "back to it".Length);
    }

    void Copy(int row)
    {
        var (value, button) = _rows[row];
        try { Output.CopyText(value.Text); }
        catch { button.Text = "Failed"; return; }
        foreach (var (_, b) in _rows) { b.Text = "Copy"; b.Primary = false; b.Invalidate(); }
        button.Text = "Copied";
        button.Primary = true;
        button.Invalidate();
    }

    // Esc closes; Left / Right browse the strip (handled here, before the buttons use arrows to move focus).
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Escape: Close(); return true;
            case Keys.Left: Pick(_index - 1); return true;
            case Keys.Right: Pick(_index + 1); return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyTheme();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        Theme.Changed -= OnThemeChanged;
        base.OnFormClosed(e);
    }

    void OnThemeChanged()
    {
        if (IsHandleCreated && !IsDisposed) BeginInvoke(ApplyTheme);
    }

    void ApplyTheme()
    {
        var p = Theme.Current;
        BackColor = _root.BackColor = p.Window;
        PaintTree(_root, p.Window);
        Theme.ApplyChrome(this);
        Invalidate(true);
    }

    static void PaintTree(Control parent, Color back)
    {
        var p = Theme.Current;
        foreach (Control c in parent.Controls)
        {
            var bg = back;
            switch (c)
            {
                case Card: bg = p.Card; c.BackColor = back; break;
                case LinkLabel l: l.BackColor = back; l.ForeColor = p.TextSecondary; l.LinkColor = l.ActiveLinkColor = l.VisitedLinkColor = p.Accent; break;
                case Label l: l.BackColor = back; l.ForeColor = (string?)l.Tag == "secondary" ? p.TextSecondary : p.Text; break;
                default: c.BackColor = back; break;
            }
            PaintTree(c, bg);
        }
    }

    // An endless row of colour cells, numbered from the picked colour (0). Five show at a time; the middle one sits in a
    // fixed frame and the row slides under it.
    sealed class PaletteStrip : Control
    {
        const int Visible = 5;
        const double SlideMs = 260;
        readonly Func<int, Color> _colorAt;
        readonly System.Windows.Forms.Timer _timer = new() { Interval = 15 };
        double _pos, _from, _to;
        long _start;
        int _hover = int.MinValue;

        public event Action<int>? CellClicked;

        public PaletteStrip(Func<int, Color> colorAt)
        {
            _colorAt = colorAt;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            _timer.Tick += (_, _) => Step();
        }

        public void SlideTo(int index)
        {
            _from = _pos;
            _to = index;
            _start = Environment.TickCount64;
            _timer.Start();
            Step();
        }

        void Step()
        {
            double t = Math.Min(1, (Environment.TickCount64 - _start) / SlideMs);
            double ease = 1 - Math.Pow(1 - t, 3);
            _pos = _from + (_to - _from) * ease;
            if (t >= 1) { _pos = _to; _timer.Stop(); }
            Invalidate();
        }

        float Pitch => Width / (float)Visible;

        int IndexAt(Point p) => (int)Math.Round(_to + Math.Floor(p.X / Pitch) - Visible / 2);

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int i = IndexAt(e.Location);
            if (i != _hover) { _hover = i; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e) { _hover = int.MinValue; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && ClientRectangle.Contains(e.Location)) CellClicked?.Invoke(IndexAt(e.Location));
            base.OnMouseUp(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var p = Theme.Current;
            var g = e.Graphics;
            float s = Ui.S(this), pitch = Pitch, gap = 6 * s, radius = 8 * s;
            g.Clear(Ui.BackOf(this));
            float frameH = Height, cellH = Height - 14 * s, cellY = 7 * s;
            float mid = Width / 2f;
            var small = Theme.Font(8.5f);
            var bold = Theme.Font(10.5f, true);
            for (int i = (int)Math.Floor(_pos) - Visible / 2 - 1; i <= (int)Math.Ceiling(_pos) + Visible / 2 + 1; i++)
            {
                float cx = mid + (float)(i - _pos) * pitch;
                var r = new RectangleF(cx - pitch / 2 + gap / 2, cellY, pitch - gap, cellH);
                if (r.Right < 0 || r.Left > Width) continue;
                var c = _colorAt(i);
                bool hover = i == _hover && i != (int)Math.Round(_to);
                if (hover) r.Inflate(0, 3 * s);
                Ui.FillRounded(g, c, Theme.Blend(c, p.Text, 0.85f), r, radius);
                bool light = (c.R * 299 + c.G * 587 + c.B * 114) / 1000 > 140;
                var ink = light ? Color.FromArgb(30, 30, 30) : Color.White;
                bool centre = Math.Abs(cx - mid) < pitch / 2;
                TextRenderer.DrawText(g, ColorFormats.Hex(c), centre ? bold : small, Rectangle.Round(r), ink,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
                if (i == 0) // the picked colour: a small dot at the bottom of its cell
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    float d = 6 * s;
                    using var dot = new SolidBrush(ink);
                    g.FillEllipse(dot, r.X + (r.Width - d) / 2, r.Bottom - d - 8 * s, d, d);
                    g.SmoothingMode = SmoothingMode.None;
                }
            }
            // the fixed frame around the middle cell
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var frame = new RectangleF(mid - pitch / 2 + 1 * s, 1 * s, pitch - 2 * s, frameH - 2 * s);
            using (var path = Ui.Rounded(frame, radius + 3 * s))
            using (var pen = new Pen(p.Text, 2.5f * s)) g.DrawPath(pen, path);
            g.SmoothingMode = SmoothingMode.None;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _timer.Dispose();
            base.Dispose(disposing);
        }
    }
}
