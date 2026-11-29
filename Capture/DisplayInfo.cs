using System.Runtime.InteropServices;

namespace Cropodile.Capture;

// Per-monitor colour facts: is Windows HDR on for it, and how bright Windows draws SDR content there ("SDR content
// brightness" in Settings > Display > HDR). Captures use the latter as their white point, so a white window in an
// HDR desktop is white in the image, not grey, and HDR highlights roll off gently above it.
public static class DisplayInfo
{
    // SDR white in nits per GDI device name (\\.\DISPLAY1). 80 = no HDR / plain SDR.
    public static Dictionary<string, float> SdrWhiteNits()
    {
        var result = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (GetDisplayConfigBufferSizes(2 /* QDC_ONLY_ACTIVE_PATHS */, out uint np, out uint nm) != 0) return result;
            var paths = new PATH[np];
            var modes = new MODE[nm];
            if (QueryDisplayConfig(2, ref np, paths, ref nm, modes, IntPtr.Zero) != 0) return result;
            for (int i = 0; i < np; i++)
            {
                var src = new SOURCE_NAME { header = new HEADER { type = 1, size = Marshal.SizeOf<SOURCE_NAME>(), adapterId = paths[i].sourceAdapter, id = paths[i].sourceId } };
                if (DisplayConfigGetDeviceInfo(ref src) != 0) continue;
                var white = new SDR_WHITE { header = new HEADER { type = 11, size = Marshal.SizeOf<SDR_WHITE>(), adapterId = paths[i].targetAdapter, id = paths[i].targetId } };
                float nits = DisplayConfigGetDeviceInfo(ref white) == 0 && white.level > 0 ? white.level / 1000f * 80f : 80f;
                result[src.name] = nits;
            }
        }
        catch { }
        return result;
    }

    // GDI device names (\\.\DISPLAY2) of the monitors that have Windows HDR on right now.
    public static HashSet<string> HdrDevices()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var factory = Vortice.DXGI.DXGI.CreateDXGIFactory1<Vortice.DXGI.IDXGIFactory1>();
            for (uint a = 0; factory.EnumAdapters1(a, out var adapter).Success; a++)
                using (adapter)
                    for (uint o = 0; adapter.EnumOutputs(o, out var output).Success; o++)
                        using (output)
                        using (var o6 = output.QueryInterfaceOrNull<Vortice.DXGI.IDXGIOutput6>())
                            if (o6 != null && o6.Description1.ColorSpace == Vortice.DXGI.ColorSpaceType.RgbFullG2084NoneP2020)
                                set.Add(o6.Description1.DeviceName);
        }
        catch { }
        return set;
    }

    public static bool AnyHdr(DesktopLayout layout, Rectangle area)
    {
        var hdr = HdrDevices();
        return layout.Monitors.Any(m => m.Bounds.IntersectsWith(area) && hdr.Contains(m.Device));
    }

    [StructLayout(LayoutKind.Sequential)] struct LUID { public uint low; public int high; }

    [StructLayout(LayoutKind.Sequential)]
    struct PATH
    {
        public LUID sourceAdapter; public uint sourceId, sourceModeIdx, sourceFlags;
        public LUID targetAdapter; public uint targetId, targetModeIdx, tech, rotation, scaling, refreshNum, refreshDen, scanline;
        public int available; public uint targetFlags;
        public uint flags;
    }

    [StructLayout(LayoutKind.Sequential, Size = 64)] struct MODE { public uint type, id; }

    [StructLayout(LayoutKind.Sequential)] struct HEADER { public int type, size; public LUID adapterId; public uint id; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SOURCE_NAME { public HEADER header; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string name; }

    [StructLayout(LayoutKind.Sequential)] struct SDR_WHITE { public HEADER header; public uint level; }

    [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
    [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags, ref uint np, [Out] PATH[] paths, ref uint nm, [Out] MODE[] modes, IntPtr topology);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref SOURCE_NAME info);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref SDR_WHITE info);
}
