using Cropodile;
using Cropodile.Capture;

// dotnet run --project tools/Probe -- <outDir>
// Writes picker-*.png (the overlay for a few pointer/drag states on the real screens), settings-*.png and toast.png.
ApplicationConfiguration.Initialize();
var outDir = args[0];
using var snap = Snapshot.Take();
var L = snap.Layout;
void Save(Bitmap b, string name) { b.Save(Path.Combine(outDir, name)); b.Dispose(); }

Save(RegionPicker.RenderPreview(snap, new Point(-1500, 500), null), "picker-hover-left.png");
Save(RegionPicker.RenderPreview(snap, new Point(1200, 900), new Point(-1800, 200)), "picker-drag-across.png");
Save(RegionPicker.RenderPreview(snap, new Point(-10, 1430), new Point(-600, 1000)), "picker-drag-seam.png");
using (var crop = snap.Crop(Rectangle.FromLTRB(-1800, 200, 1201, 901))) crop.Save(Path.Combine(outDir, "crop-across.png"));

foreach (var dark in new[] { false, true })
{
    Theme.ForceDark = dark;
    Theme.Reload();
    using var f = new SettingsForm(new FakeHost());
    f.StartPosition = FormStartPosition.Manual;
    f.Location = new Point(-2400, 100); // on the 100% screen
    f.Show();
    Application.DoEvents();
    var bmp = new Bitmap(f.Width, f.Height);
    f.DrawToBitmap(bmp, new Rectangle(Point.Empty, f.Size));
    Save(bmp, dark ? "settings-dark.png" : "settings-light.png");
    f.Close();
}

Theme.ForceDark = null;
Theme.Reload();
using (var shot = snap.Crop(Rectangle.FromLTRB(-1800, 200, 1201, 901)))
{
    Toast.Show(shot, @"C:\Users\natha\Pictures\Screenshots\firefox_65t96uufnH.png", "Snapped!", $"{shot.Width} × {shot.Height}  ·  Copied · firefox_65t96uufnH.png", new Rectangle(-2000, 300, 100, 100));
    for (int i = 0; i < 20; i++) { Application.DoEvents(); Thread.Sleep(15); }
    var t = Toast.Current!;
    var bmp = new Bitmap(t.Width, t.Height);
    t.DrawToBitmap(bmp, new Rectangle(Point.Empty, t.Size));
    Save(bmp, "toast.png");
    t.Close();
}

sealed class FakeHost : ISettingsHost
{
    public Hotkey HotkeyOf(CaptureMode m) => Hotkey.Parse(m switch { CaptureMode.Region => "Shift+Alt+S", CaptureMode.Fullscreen => "Ctrl+PrintScreen", _ => "Ctrl+Shift+Alt+PrintScreen" })!.Value;
    public HotkeyState StateOf(CaptureMode m) => m == CaptureMode.Fullscreen ? HotkeyState.InUse : HotkeyState.Ready;
    public void SetHotkey(CaptureMode mode, Hotkey hk) { }
    public void BeginRecord(Action<Hotkey?> done) { }
    public void CancelRecord() { }
    public bool CopyToClipboard => true;
    public bool SaveToFile => true;
    public string Folder => @"C:\Users\natha\Pictures\Screenshots";
    public bool AppNamePrefix => true;
    public bool ShowToast => true;
    public bool PlaySound => true;
    public bool Magnifier => true;
    public bool Crosshair => true;
    public bool DetectWindows => true;
    public bool StartWithWindows => false;
    public void SetOptions(Action<Config> change) { }
    public void SetStartWithWindows(bool on) { }
    public void OpenFolder() { }
    public string AppVersion => "1.0.0";
    public UpdateInfo Updates => new(null, false, false, 0, true, null);
    public Task CheckForUpdates(bool quiet = false) => Task.CompletedTask;
    public Task InstallUpdate() => Task.CompletedTask;
}
