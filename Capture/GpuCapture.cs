using System.Runtime.InteropServices;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using System.Numerics;
using Color4 = Vortice.Mathematics.Color4;
using Size = System.Drawing.Size;

namespace Cropodile.Capture;

// HDR-correct screen capture. On a monitor with Windows HDR on, the desktop is composed in linear scRGB with values
// above 1.0, and the old GDI screen grab returns a flat, washed-out copy. This grabs every monitor with DXGI Desktop
// Duplication in 16-bit float instead, then a small shader, per monitor:
//   - scales the part of that monitor inside the capture rectangle into the output frame (any size),
//   - divides by the monitor's SDR white level, so white windows stay white (not grey, not blown out),
//   - rolls HDR highlights off softly instead of clipping them (HDR monitors only),
//   - encodes sRGB, giving an ordinary SDR image that looks like the screen.
// SDR monitors go through the same path unchanged (white level 80 nits = 1.0, no roll-off), so one code path covers
// any mix. Coordinates are physical desktop pixels, like the rest of Cropodile. Not thread-safe: use from one thread.
public sealed class GpuCapture : IDisposable
{
    sealed class Source
    {
        public required Monitor Monitor;
        public required IDXGIOutput5 Output;
        public IDXGIOutputDuplication? Dup;
        public ID3D11Texture2D? Copy;          // last frame we received (duplication only reports changes)
        public ID3D11ShaderResourceView? View;
        public float WhiteScale;               // 80 / SDR white nits
        public bool Hdr;
        public bool HasFrame;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Constants { public Vector4 Uv; public float WhiteScale, Knee, Pad0, Pad1; }

    const string Shader = """
        cbuffer C : register(b0) { float4 uv; float whiteScale; float knee; float2 pad; };
        Texture2D<float4> src : register(t0);
        SamplerState smp : register(s0);
        struct V { float4 pos : SV_Position; float2 tex : TEXCOORD0; };
        V vs(uint id : SV_VertexID)
        {
            float2 t = float2((id << 1) & 2, id & 2);           // full-screen triangle
            V o;
            o.pos = float4(t * float2(2, -2) + float2(-1, 1), 0, 1);
            o.tex = lerp(uv.xy, uv.zw, t);
            return o;
        }
        float3 srgb(float3 c) { return c <= 0.0031308 ? c * 12.92 : 1.055 * pow(c, 1.0 / 2.4) - 0.055; }
        float4 ps(V i) : SV_Target
        {
            float3 c = max(src.SampleLevel(smp, i.tex, 0).rgb * whiteScale, 0);
            // soft shoulder for HDR highlights: [knee, inf) -> [knee, 1). Written branch-free with every term finite,
            // since the compiler may evaluate both sides of a branch (an overflowing exp there turned frames black).
            float m = max(max(c.r, c.g), max(c.b, 1e-6));
            float room = max(1 - knee, 1e-4);
            float over = max(m - knee, 0);
            float rolled = knee + room * (1 - exp(-over / room));
            c *= (knee < 1 && m > knee) ? rolled / m : 1;
            return float4(srgb(saturate(c)), 1);
        }
        """;

    // compiled once per run (d3dcompiler_47 ships with Windows)
    static readonly Lazy<ReadOnlyMemory<byte>> Vs = new(() => Compiler.Compile(Shader, "vs", "cropodile", "vs_4_0", ShaderFlags.OptimizationLevel3, EffectFlags.None));
    static readonly Lazy<ReadOnlyMemory<byte>> Ps = new(() => Compiler.Compile(Shader, "ps", "cropodile", "ps_4_0", ShaderFlags.OptimizationLevel3, EffectFlags.None));

    readonly ID3D11Device _device;
    readonly ID3D11DeviceContext _ctx;
    readonly List<Source> _sources = [];
    readonly Rectangle _capture;
    readonly Size _size;
    readonly ID3D11Texture2D _target, _staging;
    readonly ID3D11RenderTargetView _rtv;
    readonly ID3D11VertexShader _vs;
    readonly ID3D11PixelShader _ps;
    readonly ID3D11SamplerState _sampler;
    readonly ID3D11Buffer _constants;

    const int FirstFrameMs = 1000;

    public Size Size => _size;

    // Monitors that gave no picture in the last Grab: their part of the frame is black.
    public IEnumerable<Monitor> Missing => _sources.Where(s => !s.HasFrame).Select(s => s.Monitor);
    public bool AnyHdr => _sources.Any(s => s.Hdr);
    public string Describe() => string.Join("; ", _sources.Select(s => $"{s.Monitor.Device} hdr={s.Hdr} white={80 / s.WhiteScale:0} nits"));

    // Returns null (and why) when duplication is not available: no GPU access, a remote session, monitors on
    // different GPUs... Callers then use the GDI grab.
    public static GpuCapture? TryCreate(DesktopLayout layout, Rectangle capture, Size output, out string? error)
    {
        try
        {
            var g = new GpuCapture(layout, capture, output);
            error = null;
            return g;
        }
        catch (Exception e)
        {
            error = e.Message;
            return null;
        }
    }

    GpuCapture(DesktopLayout layout, Rectangle capture, Size output)
    {
        _capture = capture;
        _size = output;
        var white = DisplayInfo.SdrWhiteNits();
        using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
        IDXGIAdapter1? adapter = null;
        var wanted = layout.Monitors.Where(m => m.Bounds.IntersectsWith(capture)).ToList();
        if (wanted.Count == 0) throw new ArgumentException("The area is on no monitor.");
        // the GPU that drives the monitors in the area (duplication needs a device on the output's own adapter)
        var found = new List<(Monitor m, IDXGIOutput5 o, IDXGIAdapter1 a)>();
        for (uint ai = 0; factory.EnumAdapters1(ai, out var a).Success; ai++)
        {
            bool used = false;
            for (uint oi = 0; a.EnumOutputs(oi, out var o).Success; oi++)
            {
                var name = o.Description.DeviceName;
                var m = wanted.FirstOrDefault(w => string.Equals(w.Device, name, StringComparison.OrdinalIgnoreCase));
                if (m != null) { found.Add((m, o.QueryInterface<IDXGIOutput5>(), a)); used = true; }
                o.Dispose();
            }
            if (!used) a.Dispose();
        }
        if (found.Count != wanted.Count) throw new NotSupportedException("Some monitors in the area cannot be duplicated.");
        adapter = found[0].a;
        if (found.Any(f => f.a.NativePointer != adapter.NativePointer && f.a.Description1.Luid != adapter.Description1.Luid))
            throw new NotSupportedException("The area spans monitors on different GPUs.");

        D3D11.D3D11CreateDevice(adapter, DriverType.Unknown, DeviceCreationFlags.BgraSupport,
            [FeatureLevel.Level_11_0, FeatureLevel.Level_10_1, FeatureLevel.Level_10_0], out _device!, out _ctx!).CheckError();

        foreach (var (m, o, _) in found)
        {
            var desc1 = o.QueryInterface<IDXGIOutput6>().Description1;
            bool hdr = desc1.ColorSpace == ColorSpaceType.RgbFullG2084NoneP2020;
            float nits = white.TryGetValue(m.Device, out var n) ? n : 80f;
            var s = new Source { Monitor = m, Output = o, WhiteScale = 80f / Math.Max(nits, 1), Hdr = hdr };
            Duplicate(s);
            _sources.Add(s);
        }
        foreach (var f in found.Select(f => f.a).Distinct()) f.Dispose();

        _vs = _device.CreateVertexShader(Vs.Value.Span);
        _ps = _device.CreatePixelShader(Ps.Value.Span);
        // 1:1 (screenshots, small clips): nearest pixel, so edges stay exact. Scaled down: linear.
        bool scaled = output.Width != capture.Width || output.Height != capture.Height;
        _sampler = _device.CreateSamplerState(new SamplerDescription(scaled ? Filter.MinMagMipLinear : Filter.MinMagMipPoint, TextureAddressMode.Clamp));
        _constants = _device.CreateBuffer(new BufferDescription(32, BindFlags.ConstantBuffer, ResourceUsage.Default));
        _target = _device.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)output.Width, (uint)output.Height, 1, 1, BindFlags.RenderTarget));
        _rtv = _device.CreateRenderTargetView(_target);
        _staging = _device.CreateTexture2D(new Texture2DDescription
        {
            Format = Format.B8G8R8A8_UNorm, Width = (uint)output.Width, Height = (uint)output.Height, ArraySize = 1, MipLevels = 1,
            SampleDescription = new SampleDescription(1, 0), Usage = ResourceUsage.Staging, CPUAccessFlags = CpuAccessFlags.Read,
        });
    }

    void Duplicate(Source s)
    {
        s.Dup?.Dispose();
        s.Dup = s.Output.DuplicateOutput1(_device, [Format.R16G16B16A16_Float]);
    }

    // Takes in whatever changed on each monitor (waiting up to timeoutMs for the first frame of a monitor that has
    // none yet), renders the frame and copies it into dst (BGRA, top-down, dstStride bytes per row).
    public void Grab(IntPtr dst, int dstStride, int timeoutMs = 0)
    {
        foreach (var s in _sources) if (s.HasFrame) Acquire(s, timeoutMs);
        // A monitor with no picture yet would come out black. Windows resets duplication after a popup, a UAC prompt or
        // a full-screen switch ("access lost"), and a fresh one can wait for the next redraw: retry until a deadline.
        long deadline = Environment.TickCount64 + Math.Max(timeoutMs, FirstFrameMs);
        foreach (var s in _sources)
            while (!s.HasFrame)
            {
                long left = deadline - Environment.TickCount64;
                if (left <= 0) break;
                Acquire(s, (int)Math.Min(left, 100));
                if (!s.HasFrame && s.Dup == null) Thread.Sleep(20); // duplication refused for now: try again shortly
            }
        _ctx.OMSetRenderTargets(_rtv);
        _ctx.ClearRenderTargetView(_rtv, new Color4(0, 0, 0, 1));
        _ctx.VSSetShader(_vs);
        _ctx.PSSetShader(_ps);
        _ctx.PSSetSampler(0, _sampler);
        _ctx.VSSetConstantBuffer(0, _constants);
        _ctx.PSSetConstantBuffer(0, _constants);
        _ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        float sx = _size.Width / (float)_capture.Width, sy = _size.Height / (float)_capture.Height;
        foreach (var s in _sources)
        {
            if (!s.HasFrame || s.View == null) continue;
            var b = s.Monitor.Bounds;
            var part = Rectangle.Intersect(b, _capture);
            if (part.Width <= 0 || part.Height <= 0) continue;
            var c = new Constants
            {
                Uv = new Vector4((part.Left - b.Left) / (float)b.Width, (part.Top - b.Top) / (float)b.Height,
                                 (part.Right - b.Left) / (float)b.Width, (part.Bottom - b.Top) / (float)b.Height),
                WhiteScale = s.WhiteScale,
                Knee = s.Hdr ? 0.95f : 1f,
            };
            _ctx.UpdateSubresource(in c, _constants);
            _ctx.RSSetViewport((part.Left - _capture.Left) * sx, (part.Top - _capture.Top) * sy, part.Width * sx, part.Height * sy, 0, 1);
            _ctx.PSSetShaderResource(0, s.View);
            _ctx.Draw(3, 0);
        }
        _ctx.CopyResource(_staging, _target);
        var map = _ctx.Map(_staging, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
        try
        {
            unsafe
            {
                int row = _size.Width * 4;
                for (int y = 0; y < _size.Height; y++)
                    Buffer.MemoryCopy((byte*)map.DataPointer + (long)y * map.RowPitch, (byte*)dst + (long)y * dstStride, row, row);
            }
        }
        finally { _ctx.Unmap(_staging, 0); }
    }

    void Acquire(Source s, int timeoutMs)
    {
        if (s.Dup == null) { try { Duplicate(s); } catch { return; } }
        var r = s.Dup!.AcquireNextFrame((uint)timeoutMs, out var info, out var resource);
        if (r.Code == Vortice.DXGI.ResultCode.WaitTimeout.Code) return; // nothing new: keep the last frame
        if (r.Code == Vortice.DXGI.ResultCode.AccessLost.Code)          // mode change, UAC prompt, full-screen switch: start over
        {
            s.Dup.Dispose();
            s.Dup = null;
            return;
        }
        r.CheckError();
        try
        {
            if (info.LastPresentTime == 0 && s.HasFrame) return; // only the pointer moved
            using var tex = resource.QueryInterface<ID3D11Texture2D>();
            if (s.Copy == null)
            {
                var d = tex.Description;
                s.Copy = _device.CreateTexture2D(new Texture2DDescription(d.Format, d.Width, d.Height, 1, 1, BindFlags.ShaderResource));
                s.View = _device.CreateShaderResourceView(s.Copy);
            }
            _ctx.CopyResource(s.Copy, tex);
            s.HasFrame = true;
        }
        finally
        {
            resource.Dispose();
            s.Dup.ReleaseFrame();
        }
    }

    public void Dispose()
    {
        foreach (var s in _sources)
        {
            s.View?.Dispose();
            s.Copy?.Dispose();
            s.Dup?.Dispose();
            s.Output.Dispose();
        }
        _sources.Clear();
        _rtv.Dispose();
        _target.Dispose();
        _staging.Dispose();
        _constants.Dispose();
        _sampler.Dispose();
        _ps.Dispose();
        _vs.Dispose();
        _ctx.Dispose();
        _device.Dispose();
    }
}
