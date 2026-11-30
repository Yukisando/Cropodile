using System.Diagnostics;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Cropodile.Capture;

public sealed record RecordingResult(string Path, Bitmap Thumbnail, Rectangle Bounds, TimeSpan Duration, bool HasAudio, bool StoppedLowDisk = false) : IDisposable
{
    public void Dispose() => Thumbnail.Dispose();
}

// Records a desktop rectangle (physical pixels, any monitors) to an MP4: short clips to show someone something, not a
// full screen recorder. 30 fps, the pointer drawn in, big areas scaled down to about 1080p, a modest bit rate, and a
// hard length limit. Runs on its own thread; Finished fires on that thread.
// Two steps so nothing is lost at the start: Start() sets everything up (encoder, GPU capture, audio) while the ring
// is still filling, then waits; Go() starts the clock and the first frame at once. Prepared completes when it is
// ready (or has failed).
public sealed class ScreenRecorder
{
    public const int Fps = 30;
    const long PixelBudget = 1920L * 1080;

    public sealed record Plan(Rectangle Capture, Size Output, int Bitrate);

    // What to record for a selection: at least 64x64, even output size, scaled down to fit ~1080p worth of pixels,
    // and a bit rate that keeps a 15 s clip around 10 MB at most.
    public static Plan PlanFor(Rectangle selection, Rectangle desktop)
    {
        var r = selection;
        if (r.Width < 64) r = new Rectangle(r.X - (64 - r.Width) / 2, r.Y, 64, r.Height);
        if (r.Height < 64) r = new Rectangle(r.X, r.Y - (64 - r.Height) / 2, r.Width, 64);
        r.X = Math.Clamp(r.X, desktop.Left, Math.Max(desktop.Left, desktop.Right - r.Width));
        r.Y = Math.Clamp(r.Y, desktop.Top, Math.Max(desktop.Top, desktop.Bottom - r.Height));
        r = Rectangle.Intersect(r, desktop);
        double scale = Math.Min(1, Math.Sqrt(PixelBudget / (double)((long)r.Width * r.Height)));
        int w = Math.Max(2, (int)(r.Width * scale) & ~1), h = Math.Max(2, (int)(r.Height * scale) & ~1);
        if (scale >= 1) r = r with { Width = w, Height = h }; // drop an odd last column/row instead of scaling
        int bitrate = (int)Math.Clamp(w * (long)h * Fps * 0.08, 800_000, 5_000_000);
        return new Plan(r, new Size(w, h), bitrate);
    }

    readonly Plan _plan;
    readonly bool _audio;
    readonly TimeSpan? _max; // null: until Stop (the disk guard still applies)
    readonly string _path;
    readonly Stopwatch _clock = new();
    Thread? _thread;
    volatile bool _stop, _cancel;
    readonly ManualResetEventSlim _go = new();
    readonly TaskCompletionSource _prepared = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public event Action<RecordingResult?, Exception?>? Finished;

    // Recording stops by itself, keeping what it has, when the clip's drive has less than this free.
    public const long MinFreeBytes = 1L << 30;

    public ScreenRecorder(Plan plan, bool audio, TimeSpan? max, string path)
    {
        _plan = plan;
        _audio = audio;
        _max = max;
        _path = path;
    }

    public TimeSpan Elapsed => _clock.Elapsed;
    public TimeSpan? Max => _max;
    public bool StoppedLowDisk { get; private set; }

    long FreeBytes()
    {
        try { return new DriveInfo(System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(_path))!).AvailableFreeSpace; }
        catch { return long.MaxValue; } // unknown: don't stop for it
    }
    public bool UsedGpu { get; private set; }
    public Task Prepared => _prepared.Task;
    public TimeSpan FirstFrameAfter { get; private set; } // from Go to the first frame written (tools/Probe)

    public void Start()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "Cropodile recorder", Priority = ThreadPriority.AboveNormal };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    public void Go() => _go.Set();                         // record from now
    public void Stop() => _stop = true;                    // keep the clip (before Go: nothing to keep)
    public void Cancel() { _cancel = true; _stop = true; _go.Set(); } // throw it away

    long Now100ns() => _clock.ElapsedTicks * 10_000_000 / Stopwatch.Frequency;

    void Run()
    {
        Mp4Writer? writer = null;
        LoopbackAudio? audio = null;
        GpuCapture? gpu = null;
        Bitmap? thumb = null;
        IntPtr screen = IntPtr.Zero, mem = IntPtr.Zero, dib = IntPtr.Zero, old = IntPtr.Zero;
        try
        {
            if (FreeBytes() < MinFreeBytes)
                throw new IOException($"Less than 1 GB free on {System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(_path))}: free some space to record.");
            audio = _audio ? LoopbackAudio.TryOpen() : null;
            // Windows' software H.264 encoder: ready in ~50 ms where the GPU encoders took 1-3 s to start (the old delay after
            // the ring), and still ~7 ms a frame at 1080p on a laptop, far inside the 33 ms a frame at 30 fps.
            writer = new Mp4Writer(_path, _plan.Output.Width, _plan.Output.Height, Fps, _plan.Bitrate, audio?.Format, hardware: false);
            var (w, h) = (_plan.Output.Width, _plan.Output.Height);
            var cap = _plan.Capture;
            bool scaled = w != cap.Width || h != cap.Height;
            float sx = w / (float)cap.Width, sy = h / (float)cap.Height;

            screen = Native.GetDC(IntPtr.Zero);
            mem = Native.CreateCompatibleDC(screen);
            var bmi = new Native.BITMAPINFOHEADER { biSize = 40, biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
            dib = Native.CreateDIBSection(mem, ref bmi, 0, out var bits, IntPtr.Zero, 0);
            if (dib == IntPtr.Zero) throw new InvalidOperationException("Could not allocate the frame buffer.");
            old = Native.SelectObject(mem, dib);
            if (scaled) Native.SetStretchBltMode(mem, 4 /* HALFTONE */);
            // HDR monitor in the area: GPU capture with tone mapping (also does the scaling); otherwise the GDI grab.
            var layout = DesktopLayout.Current();
            if (DisplayInfo.AnyHdr(layout, cap)) gpu = GpuCapture.TryCreate(layout, cap, _plan.Output, out _);
            UsedGpu = gpu != null;
            if (gpu != null) try { gpu.Grab(bits, w * 4, 100); } catch { gpu.Dispose(); gpu = null; } // first grab is the slow one

            _prepared.TrySetResult();
            _go.Wait();
            if (_cancel)
            {
                writer.Dispose();
                writer = null;
                TryDelete(_path);
                Finished?.Invoke(null, null);
                return;
            }
            _clock.Start();
            if (audio != null)
            {
                var a = audio;
                a.Start((pcm, t) => { try { writer.WriteAudio(pcm, t); } catch { } }, Now100ns);
            }
            long frame = 0, frameLen = 10_000_000 / Fps, nextDiskCheck = 20_000_000;
            while (!_stop && (_max == null || _clock.Elapsed < _max))
            {
                long t = Now100ns();
                if (t >= nextDiskCheck) // every 2 s: a long clip must never fill the disk
                {
                    nextDiskCheck = t + 20_000_000;
                    if (FreeBytes() < MinFreeBytes) { StoppedLowDisk = true; break; }
                }
                if (gpu != null)
                {
                    Native.GdiFlush();
                    try { gpu.Grab(bits, w * 4); }
                    catch { gpu.Dispose(); gpu = null; } // e.g. the GPU was reset: carry on with GDI
                }
                if (gpu == null)
                {
                    if (scaled) Native.StretchBlt(mem, 0, 0, w, h, screen, cap.X, cap.Y, cap.Width, cap.Height, Native.SRCCOPY | Native.CAPTUREBLT);
                    else Native.BitBlt(mem, 0, 0, w, h, screen, cap.X, cap.Y, Native.SRCCOPY | Native.CAPTUREBLT);
                }
                DrawCursor(mem, cap, sx, sy);
                Native.GdiFlush();
                writer.WriteVideo(bits, w * 4, t, frameLen);
                if (frame == 0) FirstFrameAfter = _clock.Elapsed;
                thumb ??= new Bitmap(w, h, w * 4, PixelFormat.Format32bppRgb, bits).Clone(new Rectangle(0, 0, w, h), PixelFormat.Format32bppArgb);
                frame++;
                // next frame on the 30 fps grid; if we fell behind, skip ahead rather than catching up
                long next = frame * frameLen;
                long now = Now100ns();
                if (now > next) { frame = now / frameLen + 1; next = frame * frameLen; }
                int sleep = (int)((next - now) / 10_000);
                if (sleep > 0) Thread.Sleep(sleep);
            }
            var duration = _max is { } max && _clock.Elapsed > max ? max : _clock.Elapsed;
            audio?.Stop();
            if (_cancel)
            {
                writer.Dispose();
                writer = null;
                TryDelete(_path);
                Finished?.Invoke(null, null);
                return;
            }
            writer.Finish();
            writer.Dispose();
            writer = null;
            Finished?.Invoke(new RecordingResult(_path, thumb ?? new Bitmap(w, h), cap, duration, audio != null, StoppedLowDisk), null);
            thumb = null;
        }
        catch (Exception e)
        {
            _prepared.TrySetResult();
            try { writer?.Dispose(); } catch { }
            writer = null;
            TryDelete(_path);
            Finished?.Invoke(null, e);
        }
        finally
        {
            audio?.Dispose();
            gpu?.Dispose();
            thumb?.Dispose();
            if (old != IntPtr.Zero) Native.SelectObject(mem, old);
            if (dib != IntPtr.Zero) Native.DeleteObject(dib);
            if (mem != IntPtr.Zero) Native.DeleteDC(mem);
            if (screen != IntPtr.Zero) Native.ReleaseDC(IntPtr.Zero, screen);
        }
    }

    readonly Dictionary<IntPtr, Point> _hotspots = [];

    // The pointer, at its place in the (possibly scaled) frame.
    void DrawCursor(IntPtr dc, Rectangle cap, float sx, float sy)
    {
        var ci = new Native.CURSORINFO { cbSize = Marshal.SizeOf<Native.CURSORINFO>() };
        if (!Native.GetCursorInfo(ref ci) || (ci.flags & 1) == 0 || ci.hCursor == IntPtr.Zero) return;
        if (!_hotspots.TryGetValue(ci.hCursor, out var hot))
        {
            if (Native.GetIconInfo(ci.hCursor, out var ii))
            {
                hot = new Point(ii.xHotspot, ii.yHotspot);
                if (ii.hbmMask != IntPtr.Zero) Native.DeleteObject(ii.hbmMask);
                if (ii.hbmColor != IntPtr.Zero) Native.DeleteObject(ii.hbmColor);
            }
            _hotspots[ci.hCursor] = hot;
        }
        int x = (int)((ci.ptScreenPos.x - cap.X) * sx) - hot.X, y = (int)((ci.ptScreenPos.y - cap.Y) * sy) - hot.Y;
        if (x < -64 || y < -64 || x > cap.Width * sx || y > cap.Height * sy) return;
        Native.DrawIconEx(dc, x, y, ci.hCursor, 0, 0, 0, IntPtr.Zero, 3 /* DI_NORMAL */);
    }

    static void TryDelete(string path)
    {
        try { File.Delete(path); } catch { }
    }
}
