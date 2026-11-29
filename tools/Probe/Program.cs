using Cropodile;
using Cropodile.Capture;

// dotnet run --project tools/Probe -- <outDir>
// Writes picker-*.png (the overlay for a few pointer/drag states on the real screens), settings-*.png and toast.png.
ApplicationConfiguration.Initialize();
var outDir = args[0];
if (args.Length > 1 && args[1] == "session")
{
    // The real countdown, frame and control pill around an area on the left screen, recording 3 s.
    var area = new Rectangle(-2000, 300, 800, 500);
    var layout = DesktopLayout.Current();
    var plan = ScreenRecorder.PlanFor(area, layout.Bounds);
    var session = new RecordingSession(plan.Capture, layout);
    var log = new List<string>();
    async Task RunSession()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        bool go = await session.Countdown(CancellationToken.None);
        log.Add($"countdown {go} after {sw.ElapsedMilliseconds} ms");
        var rec = new ScreenRecorder(plan, false, TimeSpan.FromSeconds(3), Path.Combine(outDir, "session.mp4"));
        var done = new TaskCompletionSource<(RecordingResult?, Exception?)>(TaskCreationOptions.RunContinuationsAsynchronously);
        rec.Finished += (r, e) => done.TrySetResult((r, e));
        rec.Start();
        session.ShowControls(rec);
        await Task.Delay(1500);
        var pill = session.Pill!;
        log.Add($"pill at {pill.Bounds}, area {plan.Capture}");
        using (var b = new Bitmap(pill.Width, pill.Height)) { pill.DrawToBitmap(b, new Rectangle(Point.Empty, pill.Size)); b.Save(Path.Combine(outDir, "pill.png")); }
        using (var grab = Snapshot.Grab(Rectangle.Inflate(plan.Capture, 80, 120))) grab.Save(Path.Combine(outDir, "around.png"));
        var (res, err) = await done.Task;
        log.Add(err?.ToString() ?? $"recorded {res?.Duration}");
        session.Dispose();
        res?.Dispose();
        Application.ExitThread();
    }
    var ctx = new ApplicationContext();
    _ = new System.Windows.Forms.Timer { Interval = 50, Enabled = true }.Also(t => t.Tick += async (_, _) => { t.Stop(); await RunSession(); });
    Application.Run(ctx);
    File.WriteAllLines(Path.Combine(outDir, "session.txt"), log);
    return;
}
if (args.Length > 1 && args[1] == "audio")
{
    var lines = new List<string> { $"main {Thread.CurrentThread.GetApartmentState()}: {(LoopbackAudio.TryOpen() is { } a1 ? "ok " + a1.Format : LoopbackAudio.LastError)}" };
    var th = new Thread(() => lines.Add($"mta: {(LoopbackAudio.TryOpen() is { } a2 ? "ok " + a2.Format : LoopbackAudio.LastError)}"));
    th.SetApartmentState(ApartmentState.MTA); th.Start(); th.Join();
    var th2 = new Thread(() => lines.Add($"sta: {(LoopbackAudio.TryOpen() is { } a3 ? "ok " + a3.Format : LoopbackAudio.LastError)}"));
    th2.SetApartmentState(ApartmentState.STA); th2.Start(); th2.Join();
    File.WriteAllLines(Path.Combine(outDir, "audio.txt"), lines);
    return;
}
if (args.Length > 1 && args[1] == "record")
{
    // dotnet run --project tools/Probe -- <outDir> record x y w h seconds audio(0/1)
    var sel = new Rectangle(int.Parse(args[2]), int.Parse(args[3]), int.Parse(args[4]), int.Parse(args[5]));
    var plan = ScreenRecorder.PlanFor(sel, DesktopLayout.Current().Bounds);
    var file = Path.Combine(outDir, "clip.mp4");
    var rec = new ScreenRecorder(plan, args[7] == "1", TimeSpan.FromSeconds(double.Parse(args[6])), file);
    var done = new ManualResetEventSlim();
    string report = "";
    rec.Finished += (r, e) => { report = e?.ToString() ?? (r == null ? "cancelled" : $"ok {r.Duration} audio={r.HasAudio} ({LoopbackAudio.LastError}) {new FileInfo(r.Path).Length} bytes plan={plan}"); r?.Thumbnail.Save(Path.Combine(outDir, "clip-thumb.png")); done.Set(); };
    rec.Start();
    done.Wait();
    File.WriteAllText(Path.Combine(outDir, "clip.txt"), report);
    return;
}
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
    public Hotkey HotkeyOf(CaptureMode m) => Hotkey.Parse(m switch { CaptureMode.Region => "Shift+Alt+S", CaptureMode.Fullscreen => "Ctrl+PrintScreen", CaptureMode.Record => "Shift+Alt+R", _ => "Ctrl+Shift+Alt+PrintScreen" })!.Value;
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
    public bool RecordAudio => false;
    public bool StartWithWindows => false;
    public void SetOptions(Action<Config> change) { }
    public void SetStartWithWindows(bool on) { }
    public void OpenFolder() { }
    public string AppVersion => "1.0.0";
    public UpdateInfo Updates => new(null, false, false, 0, true, null);
    public Task CheckForUpdates(bool quiet = false) => Task.CompletedTask;
    public Task InstallUpdate() => Task.CompletedTask;
}

static class Ext
{
    public static T Also<T>(this T t, Action<T> a) { a(t); return t; }
}
