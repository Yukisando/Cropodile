using Cropodile;
using Cropodile.Capture;

// dotnet run --project tools/Probe -- <outDir>
// Writes picker-*.png (the overlay for a few pointer/drag states on the real screens), settings-*.png and toast.png.
ApplicationConfiguration.Initialize();
var outDir = args[0];
if (args.Length > 1 && args[1] == "dragtest")
{
    // A real drag (moves the mouse ~2 s): a text card dragged into a window that, like Notepad, wants to MOVE text.
    // Writes dragtest-*.png frames around the path and prints what was dropped.
    // dotnet run --project tools/Probe -- <outDir> dragtest [cancel]   (cancel: Esc mid-drag, the look flies home)
    // Drop targets need an STA thread, which the top-level Main is not.
    var log = Path.Combine(outDir, "dragtest.log");
    var sta = new Thread(() => { try { DragTest(); } catch (Exception e) { File.AppendAllText(log, e + "\n"); } });
    sta.SetApartmentState(ApartmentState.STA);
    sta.Start();
    sta.Join();
    return;
void DragTest()
{
    var wa = Screen.PrimaryScreen!.WorkingArea;
    string? dropped = null;
    var effects = new List<DragDropEffects>();
    var target = new Form { Text = "drop here", StartPosition = FormStartPosition.Manual, AllowDrop = true, TopMost = true,
        Bounds = new Rectangle(wa.Right - 900, wa.Bottom - 700, 420, 300), BackColor = Color.LightYellow };
    target.DragEnter += (_, e) => e.Effect = (e.AllowedEffect & DragDropEffects.Move) != 0 ? DragDropEffects.Move : DragDropEffects.None;
    target.DragOver += (_, e) => { e.Effect = (e.AllowedEffect & DragDropEffects.Move) != 0 ? DragDropEffects.Move : DragDropEffects.None; effects.Add(e.Effect); };
    target.DragDrop += (_, e) => dropped = e.Data?.GetData(DataFormats.UnicodeText) as string;
    var home = Cursor.Position;
    Application.ThreadException += (_, e) => File.AppendAllText(log, e.Exception + "\n");
    target.Shown += async (_, _) =>
    {
      try
      {
        const string text = "Bonjour le monde\nsecond line";
        Toast.Show("Text copied!", "2 lines", new ToastOptions
        {
            Picture = Glyph.Render(200), ShowMs = 20000,
            Drag = () => Output.TextDragData(text), DragEffects = DragDropEffects.Copy | DragDropEffects.Move,
            DragLook = sc => DragGhost.NoteLook(text, sc),
        });
        await Task.Delay(500);
        var card = Toast.Current!.Bounds;
        var from = new Point(card.X + card.Width / 2, card.Y + card.Height / 3);
        var to = new Point(target.Bounds.X + 200, target.Bounds.Y + 160);
        var shotArea = Rectangle.Union(card, target.Bounds);
        shotArea.Inflate(150, 150);
        int frame = 0;
        void Shot()
        {
            using var b = new Bitmap(shotArea.Width, shotArea.Height);
            using (var g = Graphics.FromImage(b)) ProbeInput.Grab(g, shotArea); // CAPTUREBLT: layered windows included
            b.Save(Path.Combine(outDir, $"dragtest-{frame++}.png"));
        }
        Cursor.Position = from;
        await Task.Delay(100);
        ProbeInput.Left(true);
        for (int i = 1; i <= 40; i++)
        {
            float t = i / 40f;
            Cursor.Position = new Point((int)(from.X + (to.X - from.X) * t), (int)(from.Y + (to.Y - from.Y) * t));
            await Task.Delay(25);
            if (i is 8 or 20 or 40) Shot();
        }
        await Task.Delay(300);
        Shot();
        if (args.Length > 2 && args[2] == "cancel") { ProbeInput.Esc(); await Task.Delay(120); Shot(); await Task.Delay(500); }
        ProbeInput.Left(false);
        await Task.Delay(400);
        Shot();
        Cursor.Position = home;
        File.AppendAllText(log, $"dropped: {(dropped == null ? "nothing" : dropped.Replace("\n", " / "))}\n");
        File.AppendAllText(log, $"target said: {string.Join(",", effects.Distinct())}\n");
        File.AppendAllText(log, $"card still open: {Toast.Current != null}\n");
      }
      catch (Exception e) { File.AppendAllText(log, e + "\n"); }
      finally { ProbeInput.Left(false); Cursor.Position = home; target.Close(); }
    };
    Application.Run(target);
}
}
if (args.Length > 1 && args[1] == "draglooks")
{
    // What follows the pointer when a toast is dragged out, light and dark, resting and over a place that takes it:
    // dotnet run --project tools/Probe -- <outDir> draglooks [shot.png]
    using var shot = args.Length > 2 ? new Bitmap(args[2]) : Glyph.Render(400);
    const float s = 1.5f;
    foreach (var dark in new[] { false, true })
    {
        Theme.ForceDark = dark;
        Theme.Reload();
        var looks = new (string, Bitmap)[]
        {
            ("photo", DragGhost.PhotoLook(shot, s, false)),
            ("clip", DragGhost.PhotoLook(shot, s, true)),
            ("note", DragGhost.NoteLook("L'homme d'aujourd'hui dit qu'il\nn'y a rien à voir ici.\nThird line of grabbed text\nfourth\nfifth line that is cut", s)),
            ("blob", DragGhost.BlobLook(Color.FromArgb(0xFF, 0x6F, 0x59), "#FF6F59", s)),
        };
        int cell = looks.Max(l => DragGhost.CanvasFor(l.Item2, s));
        using var sheet = new Bitmap(cell * 3, cell * looks.Length);
        using (var g = Graphics.FromImage(sheet))
        {
            g.Clear(dark ? Color.FromArgb(0x20, 0x20, 0x20) : Color.FromArgb(0xE9, 0xEC, 0xEF));
            for (int i = 0; i < looks.Length; i++)
            {
                var look = looks[i].Item2;
                int c = DragGhost.CanvasFor(look, s);
                (float angle, float scale, float badge)[] states = [(0, 1, 0), (-9, 0.94f, 0), (6, 1.08f, 1)];
                for (int j = 0; j < states.Length; j++)
                    using (var f = DragGhost.Compose(look, c, states[j].angle, states[j].scale, states[j].badge, s))
                        g.DrawImage(f, j * cell + (cell - c) / 2, i * cell + (cell - c) / 2);
            }
        }
        sheet.Save(Path.Combine(outDir, dark ? "draglooks-dark.png" : "draglooks-light.png"));
        foreach (var l in looks) l.Item2.Dispose();
    }
    return;
}
if (args.Length > 1 && args[1] == "delete")
{
    // Output.DeleteKeepingClipboard: a file on the clipboard moves to temp (clipboard follows), any other file is deleted.
    var lines = new List<string>();
    T Retry<T>(Func<T> f) { for (int i = 0; ; i++) try { return f(); } catch when (i < 20) { Thread.Sleep(50); } }
    var t = new Thread(() =>
    {
        var savedText = Retry(() => Clipboard.ContainsText() ? Clipboard.GetText() : null);
        var clip = Path.Combine(outDir, "test_clipXYZ.mp4");
        var shot = Path.Combine(outDir, "test_shotXYZ.png");
        File.WriteAllText(clip, "clip"); File.WriteAllText(shot, "shot");
        Output.CopyFileToClipboard(clip);
        Output.DeleteKeepingClipboard(clip);
        var kept = Path.Combine(Path.GetTempPath(), "Cropodile", "test_clipXYZ.mp4");
        lines.Add($"clip gone from folder: {!File.Exists(clip)}, kept in temp: {File.Exists(kept)}, clipboard now: {Retry(() => string.Join(",", Clipboard.GetFileDropList().Cast<string>()))}");
        Output.DeleteKeepingClipboard(shot);
        lines.Add($"screenshot file deleted: {!File.Exists(shot)}");
        try { File.Delete(kept); } catch { }
        if (savedText != null) Retry(() => { Clipboard.SetText(savedText); return 0; });
        lines.Add($"clipboard restored (text: {savedText != null})");
    });
    t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join();
    File.WriteAllLines(Path.Combine(outDir, "delete.txt"), lines);
    return;
}
if (args.Length > 1 && args[1] == "frame")
{
    // The recording frame drawn over the real screen around an area of the left monitor, at 100% and 150%.
    foreach (var s in new[] { 1f, 1.5f })
    {
        var area = new Rectangle(-2000, 300, 700, 450);
        var place = Rectangle.Inflate(area, 60, 60);
        using var bg = Snapshot.Grab(place);
        using var frame = RecordingSession.RenderFrame(area, place, s);
        using (var g = Graphics.FromImage(bg)) g.DrawImageUnscaled(frame, 0, 0);
        bg.Save(Path.Combine(outDir, $"frame-{s * 100:0}.png"));
    }
    return;
}
if (args.Length > 1 && args[1] == "hdrtest")
{
    // An HDR (scRGB FP16) swap chain showing known patches on the primary screen, captured with GDI and GpuCapture.
    // Patches in nits: 21 (dark grey), 140 (mid), 280 (= SDR white here), 1000 (highlight), saturated orange, green.
    var patches = new (float r, float g, float b)[] { (0.26f, 0.26f, 0.26f), (1.75f, 1.75f, 1.75f), (3.5f, 3.5f, 3.5f), (12.5f, 12.5f, 12.5f), (3.5f, 1.2f, 0.2f), (0.4f, 2.6f, 0.6f) };
    int pw = 120, ph = 160, W = pw * patches.Length, H = ph;
    var form = new Form { FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(300, 300, W, H), TopMost = true, ShowInTaskbar = false };
    form.Show();
    Vortice.Direct3D11.D3D11.D3D11CreateDevice(null, Vortice.Direct3D.DriverType.Hardware, Vortice.Direct3D11.DeviceCreationFlags.BgraSupport, [Vortice.Direct3D.FeatureLevel.Level_11_0], out Vortice.Direct3D11.ID3D11Device dev, out Vortice.Direct3D11.ID3D11DeviceContext ctx).CheckError();
    using var fac = Vortice.DXGI.DXGI.CreateDXGIFactory2<Vortice.DXGI.IDXGIFactory2>(false);
    var scd = new Vortice.DXGI.SwapChainDescription1 { Width = (uint)W, Height = (uint)H, Format = Vortice.DXGI.Format.R16G16B16A16_Float, BufferCount = 2,
        BufferUsage = Vortice.DXGI.Usage.RenderTargetOutput, SwapEffect = Vortice.DXGI.SwapEffect.FlipDiscard, SampleDescription = new Vortice.DXGI.SampleDescription(1, 0) };
    using var sc1 = fac.CreateSwapChainForHwnd(dev, form.Handle, scd);
    using var sc3 = sc1.QueryInterface<Vortice.DXGI.IDXGISwapChain3>();
    sc3.SetColorSpace1(Vortice.DXGI.ColorSpaceType.RgbFullG10NoneP709);
    var data = new Half[W * H * 4];
    for (int y = 0; y < H; y++) for (int x = 0; x < W; x++)
    {
        var p = patches[x / pw];
        int i = (y * W + x) * 4;
        data[i] = (Half)p.r; data[i + 1] = (Half)p.g; data[i + 2] = (Half)p.b; data[i + 3] = (Half)1;
    }
    for (int f = 0; f < 30; f++)
    {
        using var bb = sc3.GetBuffer<Vortice.Direct3D11.ID3D11Texture2D>(0);
        ctx.UpdateSubresource<Half>(data, bb, 0, (uint)(W * 8), 0, null);
        sc3.Present(1, Vortice.DXGI.PresentFlags.None);
        Application.DoEvents();
        Thread.Sleep(16);
    }
    var area = new Rectangle(300, 300, W, H);
    using var gdiImg = Snapshot.Grab(area);
    using var gpuCap = GpuCapture.TryCreate(DesktopLayout.Current(), area, area.Size, out _)!;
    using var gpuImg = new Bitmap(W, H, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
    var bd = gpuImg.LockBits(new Rectangle(0, 0, W, H), System.Drawing.Imaging.ImageLockMode.WriteOnly, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
    gpuCap.Grab(bd.Scan0, bd.Stride, 300);
    gpuImg.UnlockBits(bd);
    form.Close();
    var lines = new List<string> { gpuCap.Describe() };
    for (int k = 0; k < patches.Length; k++)
    {
        Color a = gdiImg.GetPixel(k * pw + pw / 2, H / 2), b = gpuImg.GetPixel(k * pw + pw / 2, H / 2);
        lines.Add($"patch {k} scRGB {patches[k]}: gdi {a.R},{a.G},{a.B}  gpu {b.R},{b.G},{b.B}");
    }
    using (var both = new Bitmap(W, H * 2 + 10))
    using (var g = Graphics.FromImage(both)) { g.Clear(Color.Magenta); g.DrawImageUnscaled(gdiImg, 0, 0); g.DrawImageUnscaled(gpuImg, 0, H + 10); both.Save(Path.Combine(outDir, "hdrtest.png")); }
    File.WriteAllLines(Path.Combine(outDir, "hdrtest.txt"), lines);
    ctx.Dispose(); dev.Dispose();
    return;
}
if (args.Length > 1 && args[1] == "rect")
{
    // dotnet run --project tools/Probe -- <outDir> rect x y w h: GDI vs GpuCapture of one rectangle, plus difference stats
    var layout = DesktopLayout.Current();
    var r = new Rectangle(int.Parse(args[2]), int.Parse(args[3]), int.Parse(args[4]), int.Parse(args[5]));
    using var gdi = Snapshot.Grab(r);
    using var gpu = GpuCapture.TryCreate(layout, r, r.Size, out var err)!;
    using var img = new Bitmap(r.Width, r.Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
    var d = img.LockBits(new Rectangle(Point.Empty, img.Size), System.Drawing.Imaging.ImageLockMode.WriteOnly, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
    gpu.Grab(d.Scan0, d.Stride, 200);
    img.UnlockBits(d);
    gdi.Save(Path.Combine(outDir, "rect-gdi.png"));
    img.Save(Path.Combine(outDir, "rect-gpu.png"));
    var lines = new List<string> { gpu.Describe() };
    for (int y = 0; y < r.Height; y++)
        for (int x = 0; x < r.Width; x++)
        {
            Color a = gdi.GetPixel(x, y), b = img.GetPixel(x, y);
            int dm = Math.Max(Math.Abs(a.R - b.R), Math.Max(Math.Abs(a.G - b.G), Math.Abs(a.B - b.B)));
            if (dm > 4 && lines.Count < 40) lines.Add($"{x},{y} gdi={a.R},{a.G},{a.B} gpu={b.R},{b.G},{b.B}");
        }
    File.WriteAllLines(Path.Combine(outDir, "rect.txt"), lines);
    return;
}
if (args.Length > 1 && args[1] == "hdr")
{
    // The same area per monitor, grabbed with GDI (old) and with GpuCapture (new), side by side.
    var layout = DesktopLayout.Current();
    var lines = new List<string>();
    foreach (var m in layout.Monitors)
    {
        var r = new Rectangle(m.Bounds.X + m.Bounds.Width / 4, m.Bounds.Y + m.Bounds.Height / 4, m.Bounds.Width / 2 & ~1, m.Bounds.Height / 2 & ~1);
        using var gdi = Snapshot.Grab(r);
        using var gpu = GpuCapture.TryCreate(layout, r, r.Size, out var err);
        if (gpu == null) { lines.Add($"{m.Device}: gpu failed: {err}"); continue; }
        lines.Add(gpu.Describe());
        using var img = new Bitmap(r.Width, r.Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
        var d = img.LockBits(new Rectangle(Point.Empty, img.Size), System.Drawing.Imaging.ImageLockMode.WriteOnly, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
        gpu.Grab(d.Scan0, d.Stride, 200);
        img.UnlockBits(d);
        lines.Add("after: " + gpu.Describe());
        using var both = new Bitmap(r.Width * 2 + 20, r.Height);
        using (var g = Graphics.FromImage(both)) { g.Clear(Color.Magenta); g.DrawImageUnscaled(gdi, 0, 0); g.DrawImageUnscaled(img, r.Width + 20, 0); }
        both.Save(Path.Combine(outDir, $"hdr-{m.Device.TrimStart('\\', '.')}.png"));
    }
    File.WriteAllLines(Path.Combine(outDir, "hdr.txt"), lines);
    return;
}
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
        var rec = new ScreenRecorder(plan, args.Length > 2 && args[2] == "audio", TimeSpan.FromSeconds(3), Path.Combine(outDir, "session.mp4"));
        var done = new TaskCompletionSource<(RecordingResult?, Exception?)>(TaskCreationOptions.RunContinuationsAsynchronously);
        rec.Finished += (r, e) => done.TrySetResult((r, e));
        rec.Start();
        _ = rec.Prepared.ContinueWith(_ => log.Add($"recorder ready after {sw.ElapsedMilliseconds} ms (gpu {rec.UsedGpu})"));
        bool go = await session.Countdown(CancellationToken.None, rec.Prepared);
        log.Add($"countdown {go} after {sw.ElapsedMilliseconds} ms");
        rec.Go();
        session.ShowControls(rec);
        await Task.Delay(1500);
        var pill = session.Pill!;
        log.Add($"pill at {pill.Bounds}, area {plan.Capture}");
        using (var b = new Bitmap(pill.Width, pill.Height)) { pill.DrawToBitmap(b, new Rectangle(Point.Empty, pill.Size)); b.Save(Path.Combine(outDir, "pill.png")); }
        using (var grab = Snapshot.Grab(Rectangle.Inflate(plan.Capture, 80, 120))) grab.Save(Path.Combine(outDir, "around.png"));
        var (res, err) = await done.Task;
        log.Add(err?.ToString() ?? $"recorded {res?.Duration}, first frame {rec.FirstFrameAfter.TotalMilliseconds:0} ms after the ring");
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
if (args.Length > 1 && args[1] == "warm")
{
    // How long each recorder setup step takes, three times in a row (the first is the cold start).
    var lines = new List<string>();
    var th = new Thread(() =>
    {
        for (int i = 0; i < 3; i++)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var f = Path.Combine(outDir, $"warm{i}.mp4");
            var w = new Mp4Writer(f, 1280, 720, 30, 3_000_000, null);
            long mf = sw.ElapsedMilliseconds;
            w.Dispose();
            sw.Restart();
            var sws = new Mp4Writer(f + ".sw.mp4", 1280, 720, 30, 3_000_000, null, hardware: false);
            long swms = sw.ElapsedMilliseconds;
            sws.Dispose();
            try { File.Delete(f + ".sw.mp4"); } catch { }
            lines.Add($"run {i}: software writer {swms} ms");
            sw.Restart();
            var a = LoopbackAudio.TryOpen();
            long au = sw.ElapsedMilliseconds;
            a?.Dispose();
            sw.Restart();
            var l = DesktopLayout.Current();
            long lay = sw.ElapsedMilliseconds;
            lines.Add($"run {i}: mp4 writer {mf} ms, audio {au} ms, layout {lay} ms");
            try { File.Delete(f); } catch { }
        }
    });
    th.SetApartmentState(ApartmentState.MTA); th.Start(); th.Join();
    File.WriteAllLines(Path.Combine(outDir, "warm.txt"), lines);
    return;
}
if (args.Length > 1 && args[1] == "encspeed")
{
    // 150 frames of 1920x1080 (changing content) through each encoder: ms per frame (33 ms = real time at 30 fps)
    var lines = new List<string>();
    var th = new Thread(() =>
    {
        foreach (var hw in new[] { false, true })
        {
            var f = Path.Combine(outDir, $"enc{hw}.mp4");
            using var bmp = new Bitmap(1920, 1080, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            var w = new Mp4Writer(f, 1920, 1080, 30, 5_000_000, null, hw);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 150; i++)
            {
                using (var g = Graphics.FromImage(bmp)) { g.Clear(Color.FromArgb(i, 255 - i, 128)); g.DrawString($"frame {i} " + new string('x', i % 40), new Font("Segoe UI", 48), Brushes.White, 100 + i * 3, 300); }
                var d = bmp.LockBits(new Rectangle(0, 0, 1920, 1080), System.Drawing.Imaging.ImageLockMode.ReadOnly, bmp.PixelFormat);
                w.WriteVideo(d.Scan0, d.Stride, i * 333_333L, 333_333L);
                bmp.UnlockBits(d);
            }
            long ms = sw.ElapsedMilliseconds;
            w.Finish(); w.Dispose();
            lines.Add($"hardware {hw}: {ms / 150.0:0.0} ms per frame, file {new FileInfo(f).Length / 1024} KB");
            try { File.Delete(f); } catch { }
        }
    });
    th.SetApartmentState(ApartmentState.MTA); th.Start(); th.Join();
    File.WriteAllLines(Path.Combine(outDir, "encspeed.txt"), lines);
    return;
}
if (args.Length > 1 && args[1] == "covered")
{
    // A green window half covered by a magenta one: the clicked-window capture must show only green.
    var a = new Form { FormBorderStyle = FormBorderStyle.Sizable, StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(200, 200, 600, 400), BackColor = Color.FromArgb(40, 160, 90), Text = "Probe A" };
    var b = new Form { FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(450, 300, 500, 300), BackColor = Color.Magenta, TopMost = true, ShowInTaskbar = false };
    a.Show(); b.Show();
    for (int i = 0; i < 30; i++) { Application.DoEvents(); Thread.Sleep(15); }
    var wa = WindowInfo.From(a.Handle)!; var wb = WindowInfo.From(b.Handle)!;
    var lines = new List<string> { $"covered: {Captures.Covered([wb, wa], wa)}, not covered when alone: {!Captures.Covered([wa], wa)}" };
    using (var img = Captures.WindowImage(wa))
    {
        if (img == null) lines.Add("window image: null");
        else
        {
            int magenta = 0, green = 0;
            for (int y = 0; y < img.Height; y += 4) for (int x = 0; x < img.Width; x += 4)
            { var c = img.GetPixel(x, y); if (c.R > 200 && c.B > 200 && c.G < 60) magenta++; if (c.G == 160 && c.R == 40) green++; }
            lines.Add($"window image {img.Width}x{img.Height} (frame {wa.Bounds.Size}), magenta samples {magenta}, green samples {green}");
            img.Save(Path.Combine(outDir, "covered.png"));
        }
    }
    a.Close(); b.Close();
    File.WriteAllLines(Path.Combine(outDir, "covered.txt"), lines);
    return;
}
if (args.Length > 2 && args[1] == "ocr")
{
    // dotnet run --project tools/Probe -- <outDir> ocr <image.png>: the text Text grab would copy
    using var img = new Bitmap(args[2]);
    var sw = System.Diagnostics.Stopwatch.StartNew();
    var text = TextGrab.Read(img).GetAwaiter().GetResult();
    File.WriteAllText(Path.Combine(outDir, "ocr.txt"), $"{sw.ElapsedMilliseconds} ms, excerpt {TextGrab.Excerpt(text)}{Environment.NewLine}---{Environment.NewLine}{text}");
    return;
}
if (args.Length > 1 && args[1] == "textpreview")
{
    // The Text grab preview for an image: dotnet run --project tools/Probe -- <outDir> textpreview <image.png>
    using var img = new Bitmap(args[2]);
    var text = TextGrab.Read(img).GetAwaiter().GetResult();
    foreach (var dark in new[] { false, true })
    {
        Theme.ForceDark = dark;
        Theme.Reload();
        Toast.Show("Text copied!", $"{text.Split(Environment.NewLine).Length} lines  ·  {TextGrab.Excerpt(text)}", new ToastOptions { Picture = img, Checkerboard = true });
        for (int i = 0; i < 20; i++) { Application.DoEvents(); Thread.Sleep(15); }
        var t = Toast.Current!;
        using var bmp = new Bitmap(t.Width, t.Height);
        t.DrawToBitmap(bmp, new Rectangle(Point.Empty, t.Size));
        bmp.Save(Path.Combine(outDir, dark ? "text-toast-dark.png" : "text-toast-light.png"));
        t.Close();
    }
    return;
}
if (args.Length > 1 && args[1] == "color")
{
    // Grab color: the picker over the real screens, the toast and the details window, light and dark.
    using (var shot = Snapshot.Take(withWindows: false))
    {
        var at = Native.CursorPos();
        using var pic = RegionPicker.RenderPreview(shot, at, null, new PickerOptions(true, true, false, "Click a pixel to copy its color  ·  Esc cancels", PickPixel: true));
        pic.Save(Path.Combine(outDir, "color-picker.png"));
    }
    var c = Color.FromArgb(0xFF, 0x6F, 0x59);
    foreach (var dark in new[] { false, true })
    {
        Theme.ForceDark = dark;
        Theme.Reload();
        var name = dark ? "dark" : "light";
        Toast.Show("#FF6F59 copied!", "rgb(255, 111, 89)  ·  Click for more formats", new ToastOptions { Picture = TrayApp.ColorSwatch(c) });
        for (int i = 0; i < 20; i++) { Application.DoEvents(); Thread.Sleep(15); }
        var t = Toast.Current!;
        using (var bmp = new Bitmap(t.Width, t.Height)) { t.DrawToBitmap(bmp, new Rectangle(Point.Empty, t.Size)); bmp.Save(Path.Combine(outDir, $"color-toast-{name}.png")); }
        t.Close();
        using var f = new ColorForm(c);
        f.Show();
        foreach (var step in new[] { 0, 2 })
        {
            f.Pick(step, copy: false);
            for (int i = 0; i < 30; i++) { Application.DoEvents(); Thread.Sleep(15); }
            using var bmp = new Bitmap(f.Width, f.Height);
            f.DrawToBitmap(bmp, new Rectangle(Point.Empty, f.Size));
            bmp.Save(Path.Combine(outDir, $"color-form-{name}-{step}.png"));
        }
        f.Close();
    }
    return;
}
if (args.Length > 1 && args[1] == "site")
{
    // coldsnap.fr pictures, nothing from the real screen: dotnet run --project tools/Probe -- <outDir> site <backdrop.png>
    // The backdrop is the coldsnap.fr homepage (headless Edge, 1920 x 1080). Writes settings-dark/light, color-window,
    // color-picker (the picker over the backdrop), color-toast and update-toast (cards in the backdrop's bottom-right corner).
    using var bg = new Bitmap(args[2]);
    var full = new Rectangle(Point.Empty, bg.Size);
    var stage = new Size(1152, 648);
    Theme.ForceAccent = (Color.FromArgb(153, 246, 24), Color.FromArgb(62, 114, 4)); // the lime the site shots have used since 1.2
    // Every window and card is drawn at the main screen's scale, then resized to 125 %, the scale of the shots since 1.2,
    // so new pictures match the ones already on the site whatever the monitors run at.
    const float site = 1.25f;
    Bitmap Resize(Bitmap b, float scale)
    {
        var r = new Bitmap(Math.Max(1, (int)Math.Round(b.Width * scale)), Math.Max(1, (int)Math.Round(b.Height * scale)));
        using var g = Graphics.FromImage(r);
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
        g.DrawImage(b, new Rectangle(Point.Empty, r.Size));
        return r;
    }
    void SaveWindow(Form f, string name, int settle)
    {
        f.StartPosition = FormStartPosition.Manual;
        f.Location = new Point(200, 150);
        f.Show();
        f.Location = new Point(200, 150); // on the main screen, whatever the form picked
        for (int i = 0; i < settle; i++) { Application.DoEvents(); Thread.Sleep(15); } // toggles finish animating
        using var bmp = new Bitmap(f.Width, f.Height);
        f.DrawToBitmap(bmp, new Rectangle(Point.Empty, f.Size));
        using var r = Resize(bmp, site * 96f / f.DeviceDpi);
        r.Save(Path.Combine(outDir, name));
        f.Close();
    }
    void SaveCard(string title, string detail, ToastOptions o, string name)
    {
        Toast.Show(title, detail, o);
        for (int i = 0; i < 20; i++) { Application.DoEvents(); Thread.Sleep(15); }
        var t = Toast.Current!;
        using var raw = new Bitmap(t.Width, t.Height);
        t.DrawToBitmap(raw, new Rectangle(Point.Empty, t.Size));
        using var toast = Resize(raw, site / Toast.ScaleAt());
        using var scene = new Bitmap(stage.Width, stage.Height);
        using var g = Graphics.FromImage(scene);
        g.DrawImage(bg, new Rectangle(Point.Empty, stage), new Rectangle(bg.Width - stage.Width, bg.Height - stage.Height, stage.Width, stage.Height), GraphicsUnit.Pixel);
        var pos = new Point(stage.Width - 24 - toast.Width, stage.Height - 25 - toast.Height);
        for (int k = 14; k >= 1; k--) // soft shadow, like a real desktop's
        {
            using var sh = new SolidBrush(Color.FromArgb((int)(9 * (1 - k / 15f)) + 2, 0, 0, 0));
            g.FillRectangle(sh, new Rectangle(pos.X - k, pos.Y - k + 4, toast.Width + 2 * k, toast.Height + 2 * k));
        }
        g.DrawImageUnscaled(toast, pos);
        scene.Save(Path.Combine(outDir, name));
        t.Close();
    }
    foreach (var dark in new[] { false, true })
    {
        Theme.ForceDark = dark;
        Theme.Reload();
        SaveWindow(new SettingsForm(new SiteHost()), dark ? "settings-dark.png" : "settings-light.png", 40);
    }
    Theme.ForceDark = true;
    Theme.Reload();
    var at = new Point(1380, 50); // inside the orange "Start a project" button
    Color picked;
    using (var img = new Bitmap(bg.Width, bg.Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb))
    {
        using (var g = Graphics.FromImage(img)) g.DrawImageUnscaled(bg, 0, 0);
        var layout = new DesktopLayout([new Cropodile.Capture.Monitor("stage", full, full, 96, true)]);
        using var fake = new Snapshot(layout, img, []);
        picked = RegionPicker.PixelOf(fake, at);
        using var pic = RegionPicker.RenderPreview(fake, at, null, new PickerOptions(true, true, false, "Click a pixel to copy its color  ·  Esc cancels", PickPixel: true));
        using var crop = pic.Clone(new Rectangle(bg.Width - stage.Width, 0, stage.Width, stage.Height), pic.PixelFormat);
        crop.Save(Path.Combine(outDir, "color-picker.png"));
    }
    var hex = ColorFormats.Hex(picked);
    SaveCard($"{hex} copied!", $"rgb({picked.R}, {picked.G}, {picked.B})  ·  Click for more formats", new ToastOptions { Picture = TrayApp.ColorSwatch(picked) }, "color-toast.png");
    // the "Update available!" card (same text as TrayApp.ShowUpdateAvailable)
    using (var icon = Glyph.Render((int)(88 * Toast.ScaleAt())))
        SaveCard("Update available!", $"Cropodile {AppVersion()}  ·  Click to update now", new ToastOptions { Picture = icon }, "update-toast.png");
    SaveWindow(new ColorForm(picked), "color-window.png", 30);
    File.WriteAllText(Path.Combine(outDir, "picked.txt"), hex);
    return;
}
if (args.Length > 1 && args[1] == "uninstall")
{
    // dotnet run --project tools/Probe -- <outDir> uninstall: Settings with Advanced open and the uninstall confirm shown
    foreach (var dark in new[] { false, true })
    {
        Theme.ForceDark = dark;
        Theme.Reload();
        using var f = new SettingsForm(new FakeHost());
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        f.StartPosition = FormStartPosition.Manual;
        f.Location = new Point(-4000, 100);
        f.Show();
        typeof(SettingsForm).GetMethod("ShowAdvanced", flags)!.Invoke(f, [true]);
        typeof(SettingsForm).GetMethod("ShowUninstallConfirm", flags)!.Invoke(f, [true]);
        for (int i = 0; i < 5; i++) Application.DoEvents();
        using var bmp = new Bitmap(f.Width, f.Height);
        f.DrawToBitmap(bmp, new Rectangle(Point.Empty, f.Size));
        bmp.Save(Path.Combine(outDir, dark ? "uninstall-dark.png" : "uninstall-light.png"));
        f.Close();
    }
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
    rec.Go();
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
    Toast.Show("Snapped!", $"{shot.Width} × {shot.Height}  ·  Copied · firefox_65t96uufnH.png",
        new ToastOptions { Picture = shot, Checkerboard = true, Link = "Show in folder", Near = new Point(-1950, 350) });
    for (int i = 0; i < 20; i++) { Application.DoEvents(); Thread.Sleep(15); }
    var t = Toast.Current!;
    var bmp = new Bitmap(t.Width, t.Height);
    t.DrawToBitmap(bmp, new Rectangle(Point.Empty, t.Size));
    Save(bmp, "toast.png");
    t.Close();
}

// The app's own <Version> (Probe compiles the sources but has its own assembly version)
static string AppVersion() =>
    System.Xml.Linq.XDocument.Load(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "Cropodile.csproj"))
        .Descendants("Version").First().Value;

sealed class FakeHost : ISettingsHost
{
    public Hotkey HotkeyOf(CaptureMode m) => Hotkey.Parse(m switch { CaptureMode.Region => "Shift+Alt+S", CaptureMode.Record => "Shift+Alt+R", CaptureMode.Text => "Shift+Alt+T", CaptureMode.Color => "Shift+Alt+C", _ => "Ctrl+PrintScreen" })!.Value;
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
    public void Uninstall() { }
}

sealed class SiteHost : ISettingsHost
{
    public Hotkey HotkeyOf(CaptureMode m) => Hotkey.Parse(m switch { CaptureMode.Region => "Shift+Alt+S", CaptureMode.Record => "Shift+Alt+R", CaptureMode.Text => "Shift+Alt+T", CaptureMode.Color => "Shift+Alt+C", _ => "Ctrl+PrintScreen" })!.Value;
    public HotkeyState StateOf(CaptureMode m) => HotkeyState.Ready;
    public void SetHotkey(CaptureMode mode, Hotkey hk) { }
    public void BeginRecord(Action<Hotkey?> done) { }
    public void CancelRecord() { }
    public bool CopyToClipboard => true;
    public bool SaveToFile => true;
    public string Folder => @"C:\Screenshots";
    public bool AppNamePrefix => true;
    public bool ShowToast => true;
    public bool PlaySound => true;
    public bool Magnifier => true;
    public bool Crosshair => true;
    public bool DetectWindows => true;
    public bool RecordAudio => false;
    public bool StartWithWindows => true;
    public void SetOptions(Action<Config> change) { }
    public void SetStartWithWindows(bool on) { }
    public void OpenFolder() { }
    public string AppVersion => "1.0.0";
    public UpdateInfo Updates => new(null, false, false, 0, true, null);
    public Task CheckForUpdates(bool quiet = false) => Task.CompletedTask;
    public Task InstallUpdate() => Task.CompletedTask;
    public void Uninstall() { }
}

static class Ext
{
    public static T Also<T>(this T t, Action<T> a) { a(t); return t; }
}


static class ProbeInput
{
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern void mouse_event(uint flags, int dx, int dy, uint data, UIntPtr extra);
    public static void Left(bool down) => mouse_event(down ? 0x0002u : 0x0004u, 0, 0, 0, UIntPtr.Zero);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    public static void Esc() { keybd_event(0x1B, 0, 0, UIntPtr.Zero); keybd_event(0x1B, 0, 2, UIntPtr.Zero); }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint rop);
    public static void Grab(Graphics g, Rectangle r)
    {
        IntPtr screen = GetDC(IntPtr.Zero), dst = g.GetHdc();
        try { BitBlt(dst, 0, 0, r.Width, r.Height, screen, r.X, r.Y, 0x00CC0020 | 0x40000000); }
        finally { g.ReleaseHdc(dst); ReleaseDC(IntPtr.Zero, screen); }
    }
}
