namespace Cropodile;

// What the settings window needs from the app (TrayApp implements it).
interface ISettingsHost
{
    Hotkey HotkeyOf(CaptureMode mode);
    HotkeyState StateOf(CaptureMode mode);
    void SetHotkey(CaptureMode mode, Hotkey hk);
    void BeginRecord(Action<Hotkey?> done);
    void CancelRecord();
    bool CopyToClipboard { get; }
    bool SaveToFile { get; }
    string Folder { get; }
    bool AppNamePrefix { get; }
    bool ShowToast { get; }
    bool PlaySound { get; }
    bool Magnifier { get; }
    bool Crosshair { get; }
    bool DetectWindows { get; }
    bool RecordAudio { get; }
    int ClipSeconds { get; }
    bool StartWithWindows { get; }
    void SetOptions(Action<Config> change);
    void SetStartWithWindows(bool on);
    void OpenFolder();
    string AppVersion { get; }
    UpdateInfo Updates { get; }
    Task CheckForUpdates(bool quiet = false);
    Task InstallUpdate();
}

sealed class SettingsForm : Form
{
    const int CardWidth = 400, Inner = CardWidth - 32;
    static readonly CaptureMode[] Modes = [CaptureMode.Region, CaptureMode.Fullscreen, CaptureMode.Window, CaptureMode.Record, CaptureMode.Text];

    readonly ISettingsHost _app;
    readonly Dictionary<CaptureMode, Pill> _keys = [];
    readonly Dictionary<CaptureMode, ModernButton> _records = [];
    readonly Label _hotkeyHint, _updateHint, _prefixExample, _clipHelp, _clipValue;
    readonly ModernSlider _clipLength = new() { Minimum = Config.MinClipSeconds, Maximum = Config.MaxClipSeconds, AccessibleName = "Longest clip, in seconds" };
    readonly ModernButton _updateButton;
    readonly InputBox _folder = new();
    readonly ToggleSwitch _copy = new() { AccessibleName = "Copy to the clipboard" }, _save = new() { AccessibleName = "Save to the folder" },
        _prefix = new() { AccessibleName = "Start file names with the app's name" }, _toast = new() { AccessibleName = "Show a preview" },
        _sound = new() { AccessibleName = "Play a sound" }, _startup = new() { AccessibleName = "Start with Windows" },
        _magnifier = new() { AccessibleName = "Magnifier" }, _crosshair = new() { AccessibleName = "Crosshair lines" },
        _windows = new() { AccessibleName = "Click a window to capture it" }, _audio = new() { AccessibleName = "Record system audio" };
    readonly Pill _updateBadge = new();
    readonly Panel _scroller = new() { Dock = DockStyle.Fill, AutoScroll = true };
    readonly TableLayoutPanel _root, _advanced;
    readonly LinkLabel _advancedToggle;
    CaptureMode? _recording;
    bool _loaded;

    public SettingsForm(ISettingsHost app)
    {
        _app = app;
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96f / Theme.RenderScale, 96f / Theme.RenderScale);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "Cropodile";
        Icon = TrayApp.AppIcon();
        Font = Theme.Body;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        DoubleBuffered = true;
        KeyPreview = true;

        _root = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, Padding = new Padding(24, 16, 24, 24), Location = Point.Empty };
        _root.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _root.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var header = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, Margin = Padding.Empty, Dock = DockStyle.Fill };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var headerText = Column();
        headerText.Controls.Add(Lbl("Cropodile", Theme.Title, false, 0, new Padding(0, 0, 0, 2)));
        headerText.Controls.Add(Lbl("Snap any part of your screens, sharp on every monitor.", Theme.Body, true, 0, Padding.Empty));
        var credit = new CreditBadge { Url = "https://coldsnap.fr", Font = Theme.Caption, Anchor = AnchorStyles.Top | AnchorStyles.Right, Margin = new Padding(16, 6, 0, 0) };
        header.Controls.Add(headerText, 0, 0);
        header.Controls.Add(credit, 1, 0);
        _root.Controls.Add(header);
        _root.SetColumnSpan(header, 2);

        // ---- left column: capturing ----
        var left = Column();
        left.Margin = new Padding(0, 0, 16, 0);

        // One grid for the three hotkeys, so the key caps and Record buttons line up: label | key cap (right) | button.
        var hotkeys = new Card();
        var grid = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 3, Margin = Padding.Empty, Anchor = AnchorStyles.Left | AnchorStyles.Right };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        int row = 0;
        foreach (var (mode, text) in new[] { (CaptureMode.Region, "Region"), (CaptureMode.Fullscreen, "All screens"), (CaptureMode.Window, "Active window"), (CaptureMode.Record, "Record a clip"), (CaptureMode.Text, "Grab text") })
        {
            int top = row == 0 ? 0 : 8;
            var label = Lbl(text, Theme.Body, false, 0, new Padding(0, top, 8, 0));
            label.Anchor = AnchorStyles.Left;
            var pill = new Pill { KeyCap = true, Font = Theme.Font(9.5f, true), Padding = new Padding(8, 0, 8, 0), MinimumSize = new Size(64, 30), Anchor = AnchorStyles.Right, Margin = new Padding(0, top + 1, 0, 1) };
            var m = mode;
            var rec = MakeButton("Record", false, (_, _) => ToggleRecord(m));
            rec.MinimumSize = new Size(64, 32);
            rec.Padding = new Padding(10, 0, 10, 0);
            rec.Margin = new Padding(8, top, 0, 0);
            grid.Controls.Add(label, 0, row);
            grid.Controls.Add(pill, 1, row);
            grid.Controls.Add(rec, 2, row);
            _keys[mode] = pill;
            _records[mode] = rec;
            row++;
        }
        Span(hotkeys, grid, 0);
        _hotkeyHint = Lbl("", Theme.Caption, true, Inner, new Padding(0, 12, 0, 0));
        Span(hotkeys, _hotkeyHint, 1);
        Section(left, "Hotkeys", hotkeys, first: true);

        var clips = new Card();
        _audio.CheckedChanged += (_, _) => _app.SetOptions(c => c.RecordAudio = _audio.Checked);
        Span(clips, ToggleRow("Record system audio", _audio, 0), 0);
        var lengthRow = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, Margin = new Padding(0, 12, 0, 0), Anchor = AnchorStyles.Left | AnchorStyles.Right };
        lengthRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        lengthRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var lengthLabel = Lbl("Longest clip", Theme.Body, false, 0, Padding.Empty);
        lengthLabel.Anchor = AnchorStyles.Left;
        _clipValue = Lbl("", Theme.Body, false, 0, Padding.Empty);
        _clipValue.Anchor = AnchorStyles.Right;
        lengthRow.Controls.Add(lengthLabel, 0, 0);
        lengthRow.Controls.Add(_clipValue, 1, 0);
        Span(clips, lengthRow, 1);
        _clipLength.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        _clipLength.Margin = new Padding(0, 4, 0, 0);
        _clipLength.ValueChanged += (_, _) =>
        {
            ShowClipLength(_clipLength.Value);
            if (_clipLength.Value != _app.ClipSeconds) _app.SetOptions(c => c.ClipSeconds = _clipLength.Value);
        };
        Span(clips, _clipLength, 2);
        _clipHelp = Lbl("", Theme.Caption, true, Inner, new Padding(0, 8, 0, 0));
        Span(clips, _clipHelp, 3);
        Section(left, "Clips", clips);

        var grab = new Card();
        Span(grab, Lbl("Pick an area and the text in it goes to the clipboard, read by Windows itself, on this PC. " +
            "Click the preview to open the text in your editor, right-click it to take the text off the clipboard.",
            Theme.Caption, true, Inner, Padding.Empty), 0);
        Section(left, "Grab text", grab);

        var how = new Card();
        Span(how, Lbl("Drag a rectangle anywhere, across screens too, or click a window to take just that window. " +
            "Arrow keys move the pointer by one pixel (Shift: ten). Enter takes what is highlighted. Esc or a right-click cancels.",
            Theme.Caption, true, Inner, Padding.Empty), 0);
        Section(left, "Capturing a region", how);

        // ---- right column: what happens next ----
        var right = Column();

        var after = new Card();
        _copy.CheckedChanged += (_, _) => _app.SetOptions(c => c.CopyToClipboard = _copy.Checked);
        Span(after, ToggleRow("Copy to the clipboard", _copy, 0), 0);
        _save.CheckedChanged += (_, _) => _app.SetOptions(c => c.SaveToFile = _save.Checked);
        Span(after, ToggleRow("Save to the folder", _save, 12), 1);
        _folder.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        _folder.Margin = new Padding(0, 8, 0, 0);
        _folder.Box.ReadOnly = true;
        _folder.Box.AccessibleName = "Screenshots folder";
        var browse = MakeButton("&Browse...", false, (_, _) => Browse());
        browse.Margin = new Padding(8, 8, 0, 0);
        after.Controls.Add(_folder, 0, 2);
        after.Controls.Add(browse, 1, 2);
        var open = new LinkLabel { Text = "Open folder", AutoSize = true, Font = Theme.Caption, Margin = new Padding(0, 6, 0, 0), LinkBehavior = LinkBehavior.HoverUnderline, TabStop = true };
        open.LinkClicked += (_, _) => _app.OpenFolder();
        Span(after, open, 3);
        _prefix.CheckedChanged += (_, _) => _app.SetOptions(c => c.AppNamePrefix = _prefix.Checked);
        Span(after, ToggleRow("Start file names with the app's name", _prefix, 12), 4);
        _prefixExample = Lbl("", Theme.Caption, true, Inner, new Padding(0, 2, 0, 0));
        Span(after, _prefixExample, 5);
        Section(right, "After a capture", after, first: true);

        var general = new Card();
        _toast.CheckedChanged += (_, _) => _app.SetOptions(c => c.ShowToast = _toast.Checked);
        Span(general, ToggleRow("Show a preview (click it to open the image)", _toast, 0), 0);
        _sound.CheckedChanged += (_, _) => _app.SetOptions(c => c.PlaySound = _sound.Checked);
        Span(general, ToggleRow("Snap sound", _sound, 12), 1);
        _startup.CheckedChanged += (_, _) => _app.SetStartWithWindows(_startup.Checked);
        Span(general, ToggleRow("Start with Windows", _startup, 12), 2);
        Section(right, "General", general);

        // ---- advanced: hidden until asked for ----
        var advLeft = Column();
        advLeft.Margin = new Padding(0, 0, 16, 0);
        var advRight = Column();

        var picker = new Card();
        _magnifier.CheckedChanged += (_, _) => _app.SetOptions(c => c.Magnifier = _magnifier.Checked);
        Span(picker, ToggleRow("Magnifier", _magnifier, 0), 0);
        _crosshair.CheckedChanged += (_, _) => _app.SetOptions(c => c.Crosshair = _crosshair.Checked);
        Span(picker, ToggleRow("Crosshair lines across the screens", _crosshair, 12), 1);
        _windows.CheckedChanged += (_, _) => _app.SetOptions(c => c.DetectWindows = _windows.Checked);
        Span(picker, ToggleRow("Click a window to capture it", _windows, 12), 2);
        Span(picker, Lbl("When window clicking is off, a click captures the whole screen under the pointer.", Theme.Caption, true, Inner, new Padding(0, 8, 0, 0)), 3);
        Section(advLeft, "Region picker", picker, first: true);

        var updates = new Card();
        var versionLabel = Lbl($"Version {_app.AppVersion}", Theme.Body, false, 0, Padding.Empty);
        versionLabel.Anchor = AnchorStyles.Left;
        _updateButton = MakeButton("Check for &updates", false, async (_, _) =>
        {
            if (_app.Updates.Available != null) await _app.InstallUpdate(); else await _app.CheckForUpdates();
        });
        updates.Controls.Add(versionLabel, 0, 0);
        updates.Controls.Add(_updateButton, 1, 0);
        _updateHint = Lbl("", Theme.Caption, true, Inner, new Padding(0, 8, 0, 0));
        Span(updates, _updateHint, 1);
        Section(advRight, "Updates", updates, first: true);

        _advanced = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, Margin = Padding.Empty, Visible = false };
        _advanced.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _advanced.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _advanced.Controls.Add(advLeft, 0, 0);
        _advanced.Controls.Add(advRight, 1, 0);
        _advancedToggle = new LinkLabel { AutoSize = true, Font = Theme.Body, Margin = new Padding(0, 4, 0, 0), Anchor = AnchorStyles.Left, LinkBehavior = LinkBehavior.HoverUnderline, TabStop = true };
        _advancedToggle.LinkClicked += (_, _) => ShowAdvanced(!_advanced.Visible);
        // Updates live under Advanced, so a new version shows up here, next to the link, while it is closed.
        _updateBadge.Font = Theme.Caption;
        _updateBadge.MinimumSize = new Size(0, 24);
        _updateBadge.Anchor = AnchorStyles.Left;
        _updateBadge.Margin = new Padding(12, 0, 0, 0);
        _updateBadge.Cursor = Cursors.Hand;
        _updateBadge.Visible = false;
        _updateBadge.Click += (_, _) => ShowAdvanced(true);
        var advRow = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(2, 16, 0, 0) };
        advRow.Controls.Add(_advancedToggle);
        advRow.Controls.Add(_updateBadge);
        ShowAdvanced(false);

        _root.Controls.Add(left, 0, 1);
        _root.Controls.Add(right, 1, 1);
        _root.Controls.Add(advRow, 0, 2);
        _root.SetColumnSpan(advRow, 2);
        _root.Controls.Add(_advanced, 0, 3);
        _root.SetColumnSpan(_advanced, 2);
        _root.SizeChanged += (_, _) => { if (_loaded) FitToContent(); };
        _scroller.Controls.Add(_root);
        Controls.Add(_scroller);
        ResumeLayout(false);

        Theme.Changed += OnThemeChanged;
        FormClosed += (_, _) => { Theme.Changed -= OnThemeChanged; if (_recording != null) _app.CancelRecord(); };
        ApplyTheme();
        RefreshState();
    }

    // ---- building blocks (as in ShareKM) ----

    static TableLayoutPanel Column()
    {
        var t = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, Margin = Padding.Empty, Anchor = AnchorStyles.Top | AnchorStyles.Left };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        return t;
    }

    static void Section(TableLayoutPanel column, string title, Card card, bool first = false)
    {
        column.Controls.Add(Lbl(title, Theme.Subtitle, false, 0, new Padding(2, first ? 16 : 20, 0, 8)));
        card.MinimumSize = new Size(CardWidth, 0);
        card.MaximumSize = new Size(CardWidth, 0);
        card.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        column.Controls.Add(card);
    }

    static TableLayoutPanel ToggleRow(string text, ToggleSwitch toggle, int top)
    {
        var row = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, Margin = new Padding(0, top, 0, 0), Anchor = AnchorStyles.Left | AnchorStyles.Right };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var label = Lbl(text, Theme.Body, false, Inner - 100, Padding.Empty);
        label.Anchor = AnchorStyles.Left;
        toggle.Anchor = AnchorStyles.Right;
        toggle.Margin = new Padding(8, 0, 0, 0);
        row.Controls.Add(label, 0, 0);
        row.Controls.Add(toggle, 1, 0);
        return row;
    }

    static void Span(Card card, Control c, int row)
    {
        card.Controls.Add(c, 0, row);
        card.SetColumnSpan(c, 2);
    }

    static Label Lbl(string text, Font font, bool secondary, int maxWidth, Padding margin) => new()
    {
        Text = text, Font = font, AutoSize = true, Margin = margin, Tag = secondary ? "secondary" : null, UseMnemonic = false,
        MaximumSize = new Size(maxWidth, 0),
    };

    ModernButton MakeButton(string text, bool primary, EventHandler click)
    {
        var b = new ModernButton { Text = text, Primary = primary, Font = Theme.Body, Anchor = AnchorStyles.Right };
        b.Click += click;
        return b;
    }

    // ---- theme ----

    void OnThemeChanged()
    {
        if (IsHandleCreated && !IsDisposed) BeginInvoke(ApplyTheme);
    }

    void ApplyTheme()
    {
        var p = Theme.Current;
        BackColor = _scroller.BackColor = _root.BackColor = p.Window;
        PaintTree(_root, p.Window);
        _folder.ApplyTheme();
        if (_scroller.IsHandleCreated) Native.SetWindowTheme(_scroller.Handle, p.Dark ? "DarkMode_Explorer" : "Explorer", null);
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
                case LinkLabel l: l.BackColor = back; l.LinkColor = l.ActiveLinkColor = p.Accent; l.VisitedLinkColor = p.Accent; break;
                case Label l: l.BackColor = back; l.ForeColor = (string?)l.Tag == "secondary" ? p.TextSecondary : p.Text; break;
                default: c.BackColor = back; break;
            }
            PaintTree(c, bg);
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyTheme();
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        _loaded = true;
        FitToContent();
        if (_app.Updates.Available == null) _ = _app.CheckForUpdates(quiet: true);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        BeginInvoke(() => { ApplyTheme(); FitToContent(); });
    }

    void FitToContent()
    {
        var pref = _root.GetPreferredSize(Size.Empty);
        var area = Screen.FromControl(this).WorkingArea;
        int maxH = area.Height - (Height - ClientSize.Height) - 16;
        bool scroll = pref.Height > maxH;
        int w = pref.Width + (scroll ? SystemInformation.VerticalScrollBarWidth : 0);
        _scroller.AutoScroll = scroll;
        var size = new Size(Math.Min(w, area.Width - 16), Math.Min(pref.Height, maxH));
        if (ClientSize == size) return;
        ClientSize = size;
        if (Bottom > area.Bottom) Top = Math.Max(area.Top, area.Bottom - Height);
        if (Right > area.Right) Left = Math.Max(area.Left, area.Right - Width);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape && _recording == null) { Close(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    // ---- behaviour ----

    void ShowAdvanced(bool show)
    {
        _advanced.Visible = show;
        _advancedToggle.Text = show ? "Hide advanced settings ▴" : "Advanced settings ▾";
        RefreshBadge();
    }

    void RefreshBadge()
    {
        var up = _app.Updates;
        string? text = up.Installing ? $"Updating... {up.Percent}%" : up.Available is { } r ? $"Update available: {r.Version}" : null;
        _updateBadge.Visible = text != null && !_advanced.Visible;
        if (text != null && _updateBadge.Text != text) _updateBadge.Text = text;
        _updateBadge.Dot = Theme.Current.Accent;
    }

    void ToggleRecord(CaptureMode mode)
    {
        if (_recording != null)
        {
            bool same = _recording == mode;
            _app.CancelRecord();
            _recording = null;
            RefreshState();
            if (same) return;
        }
        _recording = mode;
        RefreshState();
        _app.BeginRecord(hk =>
        {
            if (IsDisposed) return;
            if (hk is Hotkey k) _app.SetHotkey(mode, k);
            _recording = null;
            RefreshState();
        });
    }

    // The value next to the slider and the help under it follow the slider while it moves.
    void ShowClipLength(int seconds)
    {
        _clipValue.Text = seconds < 60 ? $"{seconds} s" : "1 min";
        int mb = Math.Max(1, (int)Math.Ceiling(seconds * 0.65)); // 5 Mbit/s at most, plus audio
        string upTo = seconds == 1 ? "1 second" : seconds < 60 ? $"{seconds} seconds" : "1 minute";
        _clipHelp.Text = $"Pick an area, a ring fills for a second, then it records: up to {upTo}, as an MP4 (about {mb} MB at most). " +
            "Press the hotkey again or Stop to keep it, Esc or Cancel to throw it away. Audio is what your PC plays, never the microphone.";
    }

    void Browse()
    {
        using var dlg = new FolderBrowserDialog { Description = "Where Cropodile saves screenshots", UseDescriptionForTitle = true, InitialDirectory = _app.Folder, ShowNewFolderButton = true };
        if (dlg.ShowDialog(this) == DialogResult.OK) _app.SetOptions(c => c.Folder = dlg.SelectedPath);
    }

    public void RefreshState()
    {
        if (IsDisposed) return;
        var problems = new List<string>();
        foreach (var m in Modes)
        {
            var hk = _app.HotkeyOf(m);
            var state = _app.StateOf(m);
            _keys[m].Text = _recording == m ? "Press keys..." : hk.Display;
            _keys[m].ForeColor = state == HotkeyState.InUse ? Color.DarkOrange : Theme.Current.Text;
            _records[m].Text = _recording == m ? "Cancel" : "Record";
            if (state == HotkeyState.InUse) problems.Add(hk.Display);
        }
        _hotkeyHint.Text = _recording != null ? "Press the combination you want. Esc cancels, Backspace turns this hotkey off."
            : problems.Count > 0 ? $"{string.Join(" and ", problems)} {(problems.Count == 1 ? "is" : "are")} already used by another app (ShareX?). Close it, or record another combination."
            : "Press Record, then the keys you want (Print Screen and Win combinations work).";
        _hotkeyHint.ForeColor = problems.Count > 0 && _recording == null ? Color.DarkOrange : Theme.Current.TextSecondary;

        _copy.SetSilently(_app.CopyToClipboard);
        _save.SetSilently(_app.SaveToFile);
        if (_folder.Box.Text != _app.Folder) _folder.Box.Text = _app.Folder;
        _prefix.SetSilently(_app.AppNamePrefix);
        _prefixExample.Text = "For example " + (_app.AppNamePrefix ? "firefox_65t96uufnH.png" : "65t96uufnH.png");
        _toast.SetSilently(_app.ShowToast);
        _sound.SetSilently(_app.PlaySound);
        _startup.SetSilently(_app.StartWithWindows);
        _magnifier.SetSilently(_app.Magnifier);
        _crosshair.SetSilently(_app.Crosshair);
        _windows.SetSilently(_app.DetectWindows);
        _audio.SetSilently(_app.RecordAudio);
        if (_clipLength.Value != _app.ClipSeconds) _clipLength.Value = _app.ClipSeconds; else ShowClipLength(_app.ClipSeconds);

        var up = _app.Updates;
        _updateButton.Text = up.Installing ? $"Updating... {up.Percent}%" : up.Checking ? "Checking..."
            : up.Available is { } r ? $"&Update to {r.Version}" : "Check for &updates";
        _updateButton.Primary = up.Available != null;
        _updateButton.Enabled = !up.Installing && !up.Checking;
        _updateButton.Invalidate();
        _updateHint.Text = up.Error ?? (up.Installing ? "Downloading from GitHub. Cropodile restarts by itself."
            : up.Available is { } a ? $"Version {a.Version} is out. Cropodile downloads it and restarts."
            : up.UpToDate ? "You have the latest version."
            : "Updates come from the Cropodile releases on GitHub.");
        RefreshBadge();
    }
}
