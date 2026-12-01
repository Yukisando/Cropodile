namespace Cropodile;

// Grab color's details: the picked colour as a big swatch, then every format with a Copy button. One window at a
// time; a new pick replaces it. Esc closes it.
sealed class ColorForm : Form
{
    static ColorForm? _current;

    readonly Color _color;
    readonly TableLayoutPanel _root;
    readonly List<ModernButton> _buttons = [];

    public static void ShowFor(Color color)
    {
        _current?.Close();
        _current = new ColorForm(color);
        _current.FormClosed += (s, _) => { if (_current == s) _current = null; };
        _current.Show();
        Native.SetForegroundWindow(_current.Handle);
        _current.Activate();
    }

    internal ColorForm(Color color)
    {
        _color = color;
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96f / Theme.RenderScale, 96f / Theme.RenderScale);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = ColorFormats.Hex(color) + " - Cropodile";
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
        var swatch = new Swatch(color) { Size = new Size(380, 88), Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0, 0, 0, 12) };
        _root.Controls.Add(swatch);

        var card = new Card();
        var grid = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 3, Margin = Padding.Empty, Anchor = AnchorStyles.Left | AnchorStyles.Right };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        int row = 0;
        foreach (var (name, value) in ColorFormats.All(color))
        {
            int top = row == 0 ? 0 : 6;
            var label = new Label { Text = name, AutoSize = true, Tag = "secondary", Anchor = AnchorStyles.Left, Margin = new Padding(0, top, 16, 0), UseMnemonic = false };
            var text = new Label { Text = value, AutoSize = true, Font = Theme.BodyStrong, Anchor = AnchorStyles.Left, Margin = new Padding(0, top, 12, 0), UseMnemonic = false, Cursor = Cursors.Hand };
            var copy = new ModernButton { Text = "Copy", Font = Theme.Body, MinimumSize = new Size(72, 30), Margin = new Padding(0, top, 0, 0) };
            copy.Click += (_, _) => Copy(value, copy);
            text.Click += (_, _) => Copy(value, copy);
            grid.Controls.Add(label, 0, row);
            grid.Controls.Add(text, 1, row);
            grid.Controls.Add(copy, 2, row);
            _buttons.Add(copy);
            row++;
        }
        card.Controls.Add(grid, 0, 0);
        card.SetColumnSpan(grid, 2);
        card.Dock = DockStyle.Fill;
        _root.Controls.Add(card);
        Controls.Add(_root);
        ResumeLayout();
        Theme.Changed += OnThemeChanged;
    }

    void Copy(string value, ModernButton button)
    {
        try { Output.CopyText(value); }
        catch { button.Text = "Failed"; return; }
        foreach (var b in _buttons) { b.Text = "Copy"; b.Primary = false; b.Invalidate(); }
        button.Text = "Copied";
        button.Primary = true;
        button.Invalidate();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape) { Close(); e.Handled = true; return; }
        base.OnKeyDown(e);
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
                case Label l: l.BackColor = back; l.ForeColor = (string?)l.Tag == "secondary" ? p.TextSecondary : p.Text; break;
                default: c.BackColor = back; break;
            }
            PaintTree(c, bg);
        }
    }

    // The colour itself, rounded, with its hex on it in black or white, whichever reads better.
    sealed class Swatch : Control
    {
        readonly Color _c;

        public Swatch(Color c)
        {
            _c = c;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            float s = Ui.S(this);
            g.Clear(Ui.BackOf(this));
            Ui.FillRounded(g, _c, Theme.Current.CardBorder, new RectangleF(0, 0, Width, Height), 8 * s);
            bool light = (_c.R * 299 + _c.G * 587 + _c.B * 114) / 1000 > 140;
            TextRenderer.DrawText(g, ColorFormats.Hex(_c), Theme.Font(16f, true), ClientRectangle, light ? Color.Black : Color.White, _c,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }
    }
}
