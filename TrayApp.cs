using System.Text.Json;
using Cropodile.Capture;

namespace Cropodile;

sealed class Config
{
    public string RegionHotkey { get; set; } = "Shift+Alt+S";
    public string FullscreenHotkey { get; set; } = "Ctrl+PrintScreen";
    public string RecordHotkey { get; set; } = "Shift+Alt+R";
    public string TextHotkey { get; set; } = "Shift+Alt+T";
    public string ColorHotkey { get; set; } = "Shift+Alt+C";
    public bool RecordAudio { get; set; }
    public bool CopyToClipboard { get; set; } = true;
    public bool SaveToFile { get; set; } = true;
    public string Folder { get; set; } = Output.DefaultFolder;
    public bool AppNamePrefix { get; set; } = true;
    public bool ShowToast { get; set; } = true;
    public bool PlaySound { get; set; } = true;
    public bool Magnifier { get; set; } = true;
    public bool Crosshair { get; set; } = true;
    public bool DetectWindows { get; set; } = true;
    public string LastVersion { get; set; } = ""; // the version that last ran, to say "installed" / "updated" once

    [System.Text.Json.Serialization.JsonIgnore] public bool IsNew { get; private set; } // no config file yet: first run

    public static readonly string FilePath = Environment.GetEnvironmentVariable("CROPODILE_CONFIG") is { Length: > 0 } f ? f
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Cropodile", "config.json");
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static Config Load()
    {
        try
        {
            if (File.Exists(FilePath)) return Parse(File.ReadAllText(FilePath));
        }
        catch { }
        var c = new Config { IsNew = true };
        c.Save();
        return c;
    }

    // Lenient: a missing or mistyped value falls back to its default instead of losing the whole file.
    public static Config Parse(string json)
    {
        var c = new Config();
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return c;
            foreach (var p in doc.RootElement.EnumerateObject())
            {
                var v = p.Value;
                string? s = v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                bool? b = v.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => null };
                switch (p.Name.ToLowerInvariant())
                {
                    case "regionhotkey" when s != null && Hotkey.Parse(s) != null: c.RegionHotkey = s; break;
                    case "fullscreenhotkey" when s != null && Hotkey.Parse(s) != null: c.FullscreenHotkey = s; break;
                    case "recordhotkey" when s != null && Hotkey.Parse(s) != null: c.RecordHotkey = s; break;
                    case "texthotkey" when s != null && Hotkey.Parse(s) != null: c.TextHotkey = s; break;
                    case "colorhotkey" when s != null && Hotkey.Parse(s) != null: c.ColorHotkey = s; break;
                    case "recordaudio" when b != null: c.RecordAudio = b.Value; break;
                    case "folder" when !string.IsNullOrWhiteSpace(s): c.Folder = Environment.ExpandEnvironmentVariables(s); break;
                    case "copytoclipboard" when b != null: c.CopyToClipboard = b.Value; break;
                    case "savetofile" when b != null: c.SaveToFile = b.Value; break;
                    case "appnameprefix" when b != null: c.AppNamePrefix = b.Value; break;
                    case "showtoast" when b != null: c.ShowToast = b.Value; break;
                    case "playsound" when b != null: c.PlaySound = b.Value; break;
                    case "magnifier" when b != null: c.Magnifier = b.Value; break;
                    case "crosshair" when b != null: c.Crosshair = b.Value; break;
                    case "detectwindows" when b != null: c.DetectWindows = b.Value; break;
                    case "lastversion" when s != null: c.LastVersion = s; break;
                }
            }
        }
        catch (JsonException) { }
        return c;
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
        }
        catch { }
    }
}

enum CaptureMode { Region, Fullscreen, Record, Text, Color } // the number + 1 is the hotkey id: add new modes at the end

enum HotkeyState { Off, Ready, InUse }

sealed record UpdateInfo(Updater.Release? Available, bool Checking, bool Installing, int Percent, bool UpToDate, string? Error);

sealed class TrayApp : ApplicationContext, ISettingsHost
{
    static readonly CaptureMode[] Modes = [CaptureMode.Region, CaptureMode.Fullscreen, CaptureMode.Record, CaptureMode.Text, CaptureMode.Color];
    const int EscId = 99;

    readonly Config _cfg = Config.Load();
    readonly NotifyIcon _icon;
    readonly ToolStripMenuItem _autostart, _region, _fullscreen, _recordItem, _textItem, _colorItem;
    readonly HotkeyWindow _hotkeys;
    readonly Dictionary<CaptureMode, HotkeyState> _hotkeyState = [];
    readonly Native.HookProc _recordProc;
    IntPtr _recordHook;
    Action<Hotkey?>? _record;
    SettingsForm? _settings;
    bool _busy, _autostartOn;
    string? _lastError;

    public TrayApp(bool showSettings = false)
    {
        var menu = new ContextMenuStrip();
        _region = new ToolStripMenuItem("Capture region", null, (_, _) => Later(CaptureMode.Region));
        _fullscreen = new ToolStripMenuItem("Capture all screens", null, (_, _) => Later(CaptureMode.Fullscreen));
        _recordItem = new ToolStripMenuItem("Record a clip", null, (_, _) => Later(CaptureMode.Record));
        _textItem = new ToolStripMenuItem("Grab text", null, (_, _) => Later(CaptureMode.Text));
        _colorItem = new ToolStripMenuItem("Grab color", null, (_, _) => Later(CaptureMode.Color));
        _autostart = new ToolStripMenuItem("Start with Windows", null, (_, _) => SetStartWithWindows(!_autostart!.Checked));
        menu.Items.AddRange([
            _region, _fullscreen, _recordItem, _textItem, _colorItem, new ToolStripSeparator(),
            new ToolStripMenuItem("Open screenshots folder", null, (_, _) => Output.OpenFolder(_cfg.Folder)),
            new ToolStripMenuItem("Settings...", null, (_, _) => ShowSettings()),
            _autostart, new ToolStripSeparator(),
            new ToolStripMenuItem("Exit", null, (_, _) => Quit()),
        ]);
        _icon = new NotifyIcon { ContextMenuStrip = menu, Visible = true, Icon = TrayIcon(), Text = "Cropodile" };
        Toast.AppIcon = Glyph.Render; // compact notices show the app icon
        _icon.DoubleClick += (_, _) => ShowSettings();
        _icon.BalloonTipClicked += (_, _) => ShowSettings();

        _recordProc = RecordHook;
        _hotkeys = new HotkeyWindow(OnHotkey);
        RegisterHotkeys();
        Autostart.Repair();
        _autostartOn = Autostart.IsEnabled();
        UpdateUi();

        if (!Native.IsPerMonitorV2())
            Balloon("Cropodile", "Windows did not give Cropodile per-monitor DPI awareness, so captures on scaled screens may be off.", ToolTipIcon.Warning);
        else if (Modes.Any(m => _hotkeyState[m] == HotkeyState.InUse))
            Balloon("Some hotkeys are taken", "Another app (ShareX?) already uses " + string.Join(", ", Modes.Where(m => _hotkeyState[m] == HotkeyState.InUse).Select(m => HotkeyOf(m).Display)) + ". Close it, or pick other keys in Settings.", ToolTipIcon.Warning);
        var welcome = Welcome();
        if (welcome == null && !showSettings && Modes.All(m => _hotkeyState[m] != HotkeyState.InUse) && Native.IsPerMonitorV2())
            Balloon("Cropodile is running", $"Press {HotkeyOf(CaptureMode.Region).Display} to snap a region. Double-click the tray icon for settings.");
        if (welcome != null) _ = ShowWelcome(welcome.Value);
        _ = UpdateLoop();
        if (showSettings) ShowSettings();
    }

    // First run of this version: "installed" on a fresh PC, "updated" after an update (or a newer exe dropped in).
    // Remembered in the config, so it shows once.
    bool? Welcome()
    {
        var current = Updater.Current;
        bool? updated = _cfg.IsNew ? false
            : !Version.TryParse(_cfg.LastVersion, out var last) || last < current ? true
            : null;
        if (_cfg.LastVersion != current.ToString())
        {
            _cfg.LastVersion = current.ToString();
            _cfg.Save();
        }
        return updated;
    }

    async Task ShowWelcome(bool updated)
    {
        await Task.Delay(600); // let the tray icon settle first
        var v = Updater.Current.ToString(3);
        using var icon = CardIcon();
        if (updated)
            Toast.Show("Cropodile updated!", $"Version {v}  ·  Click to see what's new", new ToastOptions
            {
                Picture = icon,
                Click = () => Output.Open($"https://github.com/Yukisando/Cropodile/releases/tag/v{v}"),
                RightClick = ShowSettings,
            });
        else
            Toast.Show("Cropodile installed!", $"Press {HotkeyOf(CaptureMode.Region).Display} to snap  ·  Click for Settings",
                new ToastOptions { Picture = icon, Click = ShowSettings });
    }

    // A new release: click the card to update now (Cropodile downloads it and restarts), right-click to open Settings.
    void ShowUpdateAvailable(Updater.Release r)
    {
        using var icon = CardIcon();
        Toast.Show("Update available!", $"Cropodile {r.Version.ToString(3)}  ·  Click to update now", new ToastOptions
        {
            Picture = icon,
            Click = () =>
            {
                Toast.Show("Updating Cropodile...", "It restarts by itself in a moment", new ToastOptions { RightClick = ShowSettings });
                _ = InstallUpdate();
            },
            RightClick = ShowSettings,
            ShowMs = 12000,
        });
    }

    static Bitmap CardIcon() => Glyph.Render((int)(88 * Toast.ScaleAt()));

    static Point Center(Rectangle r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);

    // A capture's preview card on the capture's monitor: click opens the file, middle-click shows it in its folder,
    // right-click deletes it at once, no confirmation (Nathan's spec; the clipboard keeps the capture). Dragging it out
    // drops the file (a copy) wherever it lands: Explorer, Discord, a mail.
    static ToastOptions FileCard(Bitmap picture, string? path, Rectangle bounds) => new()
    {
        Picture = picture,
        Checkerboard = true,
        Near = Center(bounds),
        Click = path == null ? null : () => Output.Open(path),
        MiddleClick = path == null ? null : () => Output.ShowInFolder(path),
        RightClick = path == null ? null : () => Output.DeleteKeepingClipboard(path),
        Link = path == null ? null : "Show in folder",
        LinkClick = path == null ? null : () => Output.ShowInFolder(path),
        Drag = path == null ? null : () => File.Exists(path) ? Output.FileDragData(path) : null,
        DragVideo = path?.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) == true,
    };

    // Grab text's preview: click opens the text in the default editor, right-click takes it off the clipboard (only if
    // unchanged), middle-click does nothing. Dragging it out drops the text, as if pasted there.
    static ToastOptions TextCard(Bitmap picture, string? text, Rectangle bounds) => new()
    {
        Picture = picture,
        Checkerboard = true,
        Near = Center(bounds),
        Click = text == null ? null : () => Output.Open(Output.SaveTempText(text)),
        RightClick = text == null ? null : () => Output.ClearTextIfOurs(text),
        Drag = text == null ? null : () => Output.TextDragData(text),
        DragEffects = DragDropEffects.Copy | DragDropEffects.Move,
        DragLook = text == null ? null : s => DragGhost.NoteLook(text, s),
    };

    // Menu clicks run after the menu has closed, so it is not in the picture.
    async void Later(CaptureMode mode)
    {
        await Task.Delay(250);
        await Capture(mode);
    }

    // ---- capture ----

    public async Task Capture(CaptureMode mode)
    {
        if (mode == CaptureMode.Record) { await Record(); return; }
        if (mode == CaptureMode.Text) { await GrabText(); return; }
        if (mode == CaptureMode.Color) { await GrabColor(); return; }
        if (_busy || _record != null) return;
        _busy = true;
        try
        {
            CaptureResult? result = mode switch
            {
                CaptureMode.Region => await Captures.Region(new PickerOptions(_cfg.Magnifier, _cfg.Crosshair, _cfg.DetectWindows)),
                _ => Captures.Fullscreen(),
            };
            if (result == null) return;
            using (result) Deliver(result);
        }
        catch (Exception e) { ShowError("Capture failed: " + e.Message); }
        finally { _busy = false; }
    }

    void Deliver(CaptureResult r)
    {
        if (_cfg.PlaySound) Output.PlaySnap();
        bool copied = false;
        string? saved = null, problem = null;
        if (_cfg.CopyToClipboard)
        {
            try { Output.CopyToClipboard(r.Image); copied = true; }
            catch (Exception e) { problem = "Could not copy to the clipboard: " + e.Message; }
        }
        if (_cfg.SaveToFile)
        {
            try { saved = Output.Save(r.Image, _cfg.Folder, r.AppName, _cfg.AppNamePrefix); }
            catch (Exception e) { problem = $"Could not save to {_cfg.Folder}: {e.Message}"; }
        }
        if (problem != null) ShowError(problem);
        if (!_cfg.ShowToast) return;
        string? open = saved;
        if (open == null) try { open = Output.SaveTemp(r.Image, r.AppName); } catch { }
        string detail = (copied, saved) switch
        {
            (true, not null) => $"Copied · {Path.GetFileName(saved)}",
            (false, not null) => $"Saved as {Path.GetFileName(saved)}",
            (true, null) => "Copied to the clipboard",
            _ => problem ?? "Not copied or saved (see Settings)",
        };
        Toast.Show(problem == null ? "Snapped!" : "Snapped, with a problem", $"{r.Image.Width} × {r.Image.Height}  ·  {detail}", FileCard(r.Image, open, r.Bounds));
    }

    // ---- recording ----

    ScreenRecorder? _recorder;
    CancellationTokenSource? _countdownCancel;

    // Hotkey once: pick the area, a 1-second ring, then record, as long as you like (it stops by itself only when
    // the disk is nearly full, keeping the clip). The hotkey again (or Stop) keeps the
    // clip; Esc (or Cancel) throws it away. The finished MP4 is handled like a screenshot.
    async Task Record()
    {
        if (_recorder != null) { _recorder.Stop(); return; }
        if (_countdownCancel != null) { _countdownCancel.Cancel(); return; }
        if (_busy || _record != null) return;
        _busy = true;
        RecordingSession? session = null;
        ScreenRecorder? recorder = null;
        try
        {
            var fg = Native.GetAncestor(Native.GetForegroundWindow(), Native.GA_ROOT);
            string foreground = Native.GetWindowThreadProcessId(fg, out var pid) != 0 ? WindowInfo.ProcessNameOf(pid) : "";
            Selection? sel;
            DesktopLayout layout;
            string app;
            using (var snap = Snapshot.Take())
            {
                var hint = "Pick what to record  ·  Esc cancels";
                sel = await RegionPicker.Pick(snap, new PickerOptions(_cfg.Magnifier, _cfg.Crosshair, _cfg.DetectWindows, hint));
                if (sel == null) return;
                layout = snap.Layout;
                var center = new Point(sel.Bounds.X + sel.Bounds.Width / 2, sel.Bounds.Y + sel.Bounds.Height / 2);
                app = sel.Window?.ProcessName is { Length: > 0 } n ? n
                    : WindowInfo.At(snap.Windows, center)?.ProcessName is { Length: > 0 } m ? m
                    : foreground;
            }
            var plan = ScreenRecorder.PlanFor(sel.Bounds, layout.Bounds);
            var temp = Output.TempClipPath(app);
            session = new RecordingSession(plan.Capture, layout);
            // the recorder gets ready (encoder, GPU capture, audio) while the ring fills, and starts the moment it ends
            recorder = new ScreenRecorder(plan, _cfg.RecordAudio, null, temp); // no length limit: until Stop, or the disk gets nearly full
            var done = new TaskCompletionSource<(RecordingResult?, Exception?)>(TaskCreationOptions.RunContinuationsAsynchronously);
            recorder.Finished += (r, e) => done.TrySetResult((r, e));
            recorder.Start();
            _countdownCancel = new CancellationTokenSource();
            Native.RegisterHotKey(_hotkeys.Handle, EscId, Native.MOD_NOREPEAT, (uint)Keys.Escape);
            bool go = await session.Countdown(_countdownCancel.Token, recorder.Prepared);
            _countdownCancel = null;
            if (!go)
            {
                recorder.Cancel();
                await done.Task;
                return;
            }
            recorder.Go();
            session.StopClicked += recorder.Stop;
            session.CancelClicked += recorder.Cancel;
            _recorder = recorder;
            session.ShowControls(recorder);
            UpdateUi();
            var (result, error) = await done.Task;
            _recorder = null;
            session.Dispose();
            session = null;
            Native.UnregisterHotKey(_hotkeys.Handle, EscId);
            UpdateUi();
            if (error != null) { ShowError("Recording failed: " + error.Message); return; }
            if (result == null) return; // cancelled
            using (result) DeliverClip(result, app);
        }
        catch (Exception e) { ShowError("Recording failed: " + e.Message); }
        finally
        {
            recorder?.Cancel(); // no-op once it has finished; otherwise its thread must not wait for Go forever
            _recorder = null;
            _countdownCancel = null;
            session?.Dispose();
            Native.UnregisterHotKey(_hotkeys.Handle, EscId);
            _busy = false;
            UpdateUi();
        }
    }

    void DeliverClip(RecordingResult r, string app)
    {
        if (_cfg.PlaySound) Output.PlaySnap();
        string path = r.Path, problem = "";
        bool saved = false, copied = false;
        if (_cfg.SaveToFile)
        {
            try { path = Output.MoveClip(r.Path, _cfg.Folder, app, _cfg.AppNamePrefix); saved = true; }
            catch (Exception e) { problem = $"Could not save to {_cfg.Folder}: {e.Message}"; }
        }
        if (_cfg.CopyToClipboard)
        {
            try { Output.CopyFileToClipboard(path); copied = true; }
            catch (Exception e) { problem = "Could not copy to the clipboard: " + e.Message; }
        }
        if (problem.Length > 0) ShowError(problem);
        if (!_cfg.ShowToast) return;
        double mb = new FileInfo(path).Length / 1048576.0;
        var len = r.Duration;
        string what = (copied, saved) switch
        {
            (true, true) => "Copied · " + Path.GetFileName(path),
            (false, true) => "Saved as " + Path.GetFileName(path),
            (true, false) => "Copied to the clipboard",
            _ => "Not copied or saved (see Settings)",
        };
        string time = len.TotalHours >= 1 ? $"{(int)len.TotalHours}:{len.Minutes:00}:{len.Seconds:00}" : $"{(int)len.TotalMinutes}:{len.Seconds:00}";
        if (r.StoppedLowDisk) ShowError("Recording stopped: less than 1 GB left on the disk. The clip is kept.");
        Toast.Show(r.StoppedLowDisk ? "Recorded (disk almost full)" : problem.Length == 0 ? "Recorded!" : "Recorded, with a problem",
            time + "  ·  " + mb.ToString("0.0") + " MB  ·  " + what, FileCard(r.Thumbnail, path, r.Bounds));
    }

    // ---- text grab ----

    // Hotkey, pick an area, and the text in it goes to the clipboard (Windows' own OCR, on this PC). The preview opens
    // the text in the default editor on a left click; a right click takes it back off the clipboard.
    async Task GrabText()
    {
        if (_busy || _record != null) return;
        _busy = true;
        try
        {
            var options = new PickerOptions(_cfg.Magnifier, _cfg.Crosshair, _cfg.DetectWindows, "Pick the text to copy  ·  Esc cancels");
            using var result = await Captures.Region(options);
            if (result == null) return;
            string text;
            try { text = await TextGrab.Read(result.Image); }
            catch (Exception e) { ShowError(e.Message); return; }
            if (text.Length == 0)
            {
                if (_cfg.ShowToast) Toast.Show("No text found", "Try a bigger area, or text with more contrast", TextCard(result.Image, null, result.Bounds));
                return;
            }
            string? problem = null;
            try { Output.CopyText(text); }
            catch (Exception e) { problem = "Could not copy to the clipboard: " + e.Message; ShowError(problem); }
            if (_cfg.PlaySound) Output.PlaySnap();
            if (!_cfg.ShowToast) return;
            int lines = text.Split('\n').Length, chars = text.Replace("\r", "").Replace("\n", "").Length;
            string size = lines == 1 ? $"{chars} characters" : $"{lines} lines";
            Toast.Show(problem == null ? "Text copied!" : "Text found, not copied",
                $"{size}  ·  {TextGrab.Excerpt(text)}", TextCard(result.Image, text, result.Bounds));
        }
        catch (Exception e) { ShowError("Text grab failed: " + e.Message); }
        finally { _busy = false; }
    }

    // ---- color grab ----

    // Hotkey, then the screen freezes (not dimmed) with the magnifier; a click copies that pixel's colour as #RRGGBB.
    // The toast's left click opens every format (ColorForm); any other click just closes it; dragging it drops the hex.
    async Task GrabColor()
    {
        if (_busy || _record != null) return;
        _busy = true;
        try
        {
            Color color;
            Point at;
            using (var snap = Snapshot.Take(withWindows: false))
            {
                var options = new PickerOptions(true, _cfg.Crosshair, false, "Click a pixel to copy its color  ·  Esc cancels", PickPixel: true);
                var sel = await RegionPicker.Pick(snap, options);
                if (sel == null) return;
                at = sel.Bounds.Location;
                color = RegionPicker.PixelOf(snap, at);
            }
            var hex = ColorFormats.Hex(color);
            string? problem = null;
            try { Output.CopyText(hex); }
            catch (Exception e) { problem = "Could not copy to the clipboard: " + e.Message; ShowError(problem); }
            if (_cfg.PlaySound) Output.PlaySnap();
            if (ColorForm.TryUpdate(color)) return; // popup already open: it follows the new pick
            if (!_cfg.ShowToast) return;
            Toast.Show(problem == null ? $"{hex} copied!" : $"{hex}, not copied",
                $"rgb({color.R}, {color.G}, {color.B})  ·  Click for more formats", new ToastOptions
                {
                    Picture = ColorSwatch(color),
                    Near = at,
                    Click = () => ColorForm.ShowFor(color),
                    RightClick = () => { },
                    MiddleClick = () => { },
                    Drag = () => Output.TextDragData(hex), // the hex lands where it is dropped
                    DragEffects = DragDropEffects.Copy | DragDropEffects.Move,
                    DragLook = s => DragGhost.BlobLook(color, hex, s),
                });
        }
        catch (Exception e) { ShowError("Color grab failed: " + e.Message); }
        finally { _busy = false; }
    }

    // A flat bar of the colour for the toast's picture, at the toast's width.
    internal static Bitmap ColorSwatch(Color c)
    {
        float s = Toast.ScaleAt();
        var bmp = new Bitmap((int)(296 * s), (int)(64 * s));
        using var g = Graphics.FromImage(bmp);
        g.Clear(c);
        return bmp;
    }

    // ---- hotkeys ----

    public Hotkey HotkeyOf(CaptureMode mode) => Hotkey.Parse(mode switch
    {
        CaptureMode.Region => _cfg.RegionHotkey,
        CaptureMode.Record => _cfg.RecordHotkey,
        CaptureMode.Text => _cfg.TextHotkey,
        CaptureMode.Color => _cfg.ColorHotkey,
        _ => _cfg.FullscreenHotkey,
    }) ?? Hotkey.None;

    public HotkeyState StateOf(CaptureMode mode) => _hotkeyState.GetValueOrDefault(mode);

    void RegisterHotkeys()
    {
        foreach (var m in Modes)
        {
            Native.UnregisterHotKey(_hotkeys.Handle, (int)m + 1);
            var hk = HotkeyOf(m);
            _hotkeyState[m] = hk.IsNone ? HotkeyState.Off
                : Native.RegisterHotKey(_hotkeys.Handle, (int)m + 1, hk.Modifiers | Native.MOD_NOREPEAT, (uint)hk.Key) ? HotkeyState.Ready
                : HotkeyState.InUse;
        }
    }

    void UnregisterHotkeys()
    {
        foreach (var m in Modes) Native.UnregisterHotKey(_hotkeys.Handle, (int)m + 1);
    }

    void OnHotkey(int id)
    {
        if (id == EscId) { _countdownCancel?.Cancel(); _recorder?.Cancel(); return; }
        if (id >= 1 && id <= Modes.Length) _ = Capture(Modes[id - 1]);
    }

    public void SetHotkey(CaptureMode mode, Hotkey hk)
    {
        var text = hk.ToString();
        // One combo, one job: taking a combo from another mode turns that one off.
        foreach (var m in Modes) if (m != mode && !hk.IsNone && HotkeyOf(m) == hk) SetConfigHotkey(m, "");
        SetConfigHotkey(mode, text);
        _cfg.Save();
        RegisterHotkeys();
        UpdateUi();
    }

    void SetConfigHotkey(CaptureMode m, string text)
    {
        switch (m)
        {
            case CaptureMode.Region: _cfg.RegionHotkey = text; break;
            case CaptureMode.Record: _cfg.RecordHotkey = text; break;
            case CaptureMode.Text: _cfg.TextHotkey = text; break;
            case CaptureMode.Color: _cfg.ColorHotkey = text; break;
            default: _cfg.FullscreenHotkey = text; break;
        }
    }

    // Recording: the hotkeys are released and a keyboard hook catches the next combo (Print Screen and Win combos
    // included, which normal key events never see). Esc cancels, Backspace or Delete turns the hotkey off.
    public void BeginRecord(Action<Hotkey?> done)
    {
        CancelRecord();
        UnregisterHotkeys();
        _record = done;
        _recordHook = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, _recordProc, Native.GetModuleHandle(null), 0);
        if (_recordHook == IntPtr.Zero) EndRecord(null);
    }

    public void CancelRecord()
    {
        if (_record != null) EndRecord(null, notify: false);
    }

    void EndRecord(Hotkey? result, bool notify = true)
    {
        if (_recordHook != IntPtr.Zero) Native.UnhookWindowsHookEx(_recordHook);
        _recordHook = IntPtr.Zero;
        var done = _record;
        _record = null;
        RegisterHotkeys();
        if (notify) done?.Invoke(result);
    }

    static bool Down(Keys k) => Native.GetAsyncKeyState((int)k) < 0;

    IntPtr RecordHook(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0 && _record != null && (wParam == Native.WM_KEYDOWN || wParam == Native.WM_SYSKEYDOWN))
        {
            var k = System.Runtime.InteropServices.Marshal.PtrToStructure<Native.KBDLLHOOKSTRUCT>(lParam);
            var key = (Keys)k.vkCode;
            if (!Hotkey.IsModifierKey(key))
            {
                bool ctrl = Down(Keys.ControlKey), shift = Down(Keys.ShiftKey), alt = Down(Keys.Menu), win = Down(Keys.LWin) || Down(Keys.RWin);
                bool plain = !ctrl && !shift && !alt && !win;
                Hotkey? result = plain && key == Keys.Escape ? null
                    : plain && key is Keys.Back or Keys.Delete ? Hotkey.None
                    : new Hotkey(key, ctrl, shift, alt, win);
                // finish outside the hook callback, which must return quickly
                _settings?.BeginInvoke(() => EndRecord(result));
                if (_settings == null) EndRecord(result);
                return 1; // swallowed: the combo does nothing else while it is being recorded
            }
        }
        return Native.CallNextHookEx(_recordHook, code, wParam, lParam);
    }

    // ---- settings host ----

    public bool CopyToClipboard => _cfg.CopyToClipboard;
    public bool SaveToFile => _cfg.SaveToFile;
    public string Folder => _cfg.Folder;
    public bool AppNamePrefix => _cfg.AppNamePrefix;
    public bool ShowToast => _cfg.ShowToast;
    public bool PlaySound => _cfg.PlaySound;
    public bool Magnifier => _cfg.Magnifier;
    public bool Crosshair => _cfg.Crosshair;
    public bool DetectWindows => _cfg.DetectWindows;
    public bool RecordAudio => _cfg.RecordAudio;
    public bool StartWithWindows => _autostartOn;

    public void SetOptions(Action<Config> change)
    {
        change(_cfg);
        _cfg.Save();
        UpdateUi();
    }

    public void SetStartWithWindows(bool on)
    {
        var err = Autostart.Set(on);
        _autostartOn = Autostart.IsEnabled();
        UpdateUi();
        if (err != null) ShowError(err);
    }

    public void OpenFolder() => Output.OpenFolder(_cfg.Folder);

    bool _uninstalling;

    public void Uninstall()
    {
        if (_uninstalling) return;
        _uninstalling = true;
        var err = Uninstaller.Run();
        if (err != null) { _uninstalling = false; ShowError(err); _autostartOn = Autostart.IsEnabled(); UpdateUi(); return; }
        Quit();
    }

    // ---- updates ----

    Updater.Release? _update;
    Version? _announced;
    bool _checking, _installing, _upToDate;
    int _updatePercent;
    string? _updateError;

    public string AppVersion => Updater.Current.ToString();
    public UpdateInfo Updates => new(_update, _checking, _installing, _updatePercent, _upToDate, _updateError);

    async Task UpdateLoop()
    {
        await Task.Delay(TimeSpan.FromSeconds(5));
        Updater.CleanUp();
        while (true)
        {
            await CheckForUpdates(quiet: true);
            await Task.Delay(TimeSpan.FromHours(24));
        }
    }

    public async Task CheckForUpdates(bool quiet = false)
    {
        if (_checking || _installing) return;
        _checking = true;
        _updateError = null;
        UpdateUi();
        try
        {
            var r = await Updater.Latest();
            _update = r != null && r.Version > Updater.Current ? r : null;
            _upToDate = _update == null;
            if (_update != null && quiet && _announced != _update.Version)
            {
                _announced = _update.Version;
                ShowUpdateAvailable(_update);
            }
        }
        catch (Exception e)
        {
            if (!quiet) _updateError = "Could not check for updates: " + e.Message;
        }
        finally
        {
            _checking = false;
            UpdateUi();
        }
    }

    public async Task InstallUpdate()
    {
        if (_update is not { } r || _installing) return;
        _installing = true;
        _updatePercent = 0;
        _updateError = null;
        UpdateUi();
        var progress = new Progress<double>(p => { _updatePercent = (int)(p * 100); _settings?.RefreshState(); });
        var err = await Task.Run(() => Updater.Install(r, progress)) ?? Updater.StartNew();
        if (err == null)
        {
            Quit(); // the new copy is waiting for our single-instance lock
            return;
        }
        _installing = false;
        _updateError = err;
        UpdateUi();
        ShowError(err); // also when Settings is closed (the update can start from the "Update available" card)
    }

    // ---- ui ----

    void UpdateUi()
    {
        SetMenu(_region, "Capture region", CaptureMode.Region);
        SetMenu(_fullscreen, "Capture all screens", CaptureMode.Fullscreen);
        SetMenu(_textItem, "Grab text", CaptureMode.Text);
        SetMenu(_colorItem, "Grab color", CaptureMode.Color);
        SetMenu(_recordItem, _recorder != null ? "Stop recording" : "Record a clip", CaptureMode.Record);
        _autostart.Checked = _autostartOn;
        _settings?.RefreshState();
    }

    // The hotkey goes in the menu's shortcut column, with a clear gap after the action's name.
    void SetMenu(ToolStripMenuItem item, string text, CaptureMode m)
    {
        item.Text = text;
        item.ShortcutKeyDisplayString = HotkeyOf(m) is { IsNone: false } hk ? "        " + hk.Display : null;
    }

    void ShowSettings()
    {
        if (_settings == null || _settings.IsDisposed)
        {
            _settings = new SettingsForm(this);
            _settings.FormClosed += (_, _) => { CancelRecord(); _settings = null; };
        }
        _settings.Show();
        _settings.Activate();
    }

    static Icon TrayIcon()
    {
        using var bmp = Glyph.Render(Math.Max(16, SystemInformation.SmallIconSize.Width));
        return Icon.FromHandle(bmp.GetHicon());
    }

    public static Icon AppIcon()
    {
        using var s = typeof(TrayApp).Assembly.GetManifestResourceStream("Cropodile.ico");
        return s != null ? new Icon(s) : SystemIcons.Application;
    }

    // Every notification is a Cropodile card (same look as Settings), never a Windows balloon; a click opens Settings.
    void Balloon(string title, string text, ToolTipIcon kind = ToolTipIcon.Info) =>
        Toast.Show(title, text, new ToastOptions
        {
            Kind = kind switch { ToolTipIcon.Error => ToastKind.Error, ToolTipIcon.Warning => ToastKind.Warning, _ => ToastKind.Info },
            Click = ShowSettings,
        });

    void ShowError(string msg)
    {
        if (msg == _lastError) return;
        _lastError = msg;
        Balloon("Cropodile", msg, ToolTipIcon.Error);
    }

    public void Quit()
    {
        CancelRecord();
        UnregisterHotkeys();
        _hotkeys.DestroyHandle();
        _settings?.Close();
        _icon.Visible = false;
        _icon.Dispose();
        ExitThread();
    }

    // Message-only window that receives WM_HOTKEY.
    sealed class HotkeyWindow : NativeWindow
    {
        readonly Action<int> _pressed;

        public HotkeyWindow(Action<int> pressed)
        {
            _pressed = pressed;
            CreateHandle(new CreateParams { Parent = new IntPtr(-3) }); // HWND_MESSAGE
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_HOTKEY) _pressed((int)m.WParam);
            base.WndProc(ref m);
        }
    }
}
