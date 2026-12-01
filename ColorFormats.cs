using System.Globalization;

namespace Cropodile;

// One colour written the ways people paste it: CSS, design tools, Unity, Flutter.
static class ColorFormats
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    public static IReadOnlyList<(string Name, string Value)> All(Color c)
    {
        var (h, sl, l) = Hsl(c);
        var (_, sv, v) = Hsv(c);
        var (cy, m, y, k) = Cmyk(c);
        string F(int x) => (x / 255.0).ToString("0.0##", Inv);
        return
        [
            ("HEX", Hex(c)),
            ("RGB", $"rgb({c.R}, {c.G}, {c.B})"),
            ("HSL", $"hsl({h}, {sl}%, {l}%)"),
            ("HSV", $"hsv({h}, {sv}%, {v}%)"),
            ("CMYK", $"cmyk({cy}%, {m}%, {y}%, {k}%)"),
            ("Float", $"{F(c.R)}, {F(c.G)}, {F(c.B)}"),
            ("Unity", $"new Color({F(c.R)}f, {F(c.G)}f, {F(c.B)}f)"),
            ("Flutter", $"Color(0xFF{c.R:X2}{c.G:X2}{c.B:X2})"),
        ];
    }

    // Hue in degrees, saturation and lightness in percent, rounded.
    public static (int H, int S, int L) Hsl(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        double l = (max + min) / 2;
        double s = d == 0 ? 0 : d / (1 - Math.Abs(2 * l - 1));
        return (Hue(r, g, b, max, d), Pct(s), Pct(l));
    }

    public static (int H, int S, int V) Hsv(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        return (Hue(r, g, b, max, d), Pct(max == 0 ? 0 : d / max), Pct(max));
    }

    public static (int C, int M, int Y, int K) Cmyk(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double k = 1 - Math.Max(r, Math.Max(g, b));
        if (k >= 1) return (0, 0, 0, 100);
        return (Pct((1 - r - k) / (1 - k)), Pct((1 - g - k) / (1 - k)), Pct((1 - b - k) / (1 - k)), Pct(k));
    }

    static int Hue(double r, double g, double b, double max, double d)
    {
        if (d == 0) return 0;
        double h = max == r ? (g - b) / d % 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        int deg = (int)Math.Round(h * 60);
        return ((deg % 360) + 360) % 360;
    }

    static int Pct(double x) => (int)Math.Round(x * 100, MidpointRounding.AwayFromZero);

    // ---- palette ----

    // The colour `step` places along a palette strip from `origin` (0 = origin itself). Each step turns the hue 30°
    // in OKLCH, which keeps the perceived lightness and colourfulness, so neighbours sit well together; out-of-gamut
    // results lose chroma until they fit. Greys (no hue to turn) step through lightness instead.
    public static Color Variant(Color origin, int step)
    {
        if (step == 0) return Color.FromArgb(255, origin.R, origin.G, origin.B);
        var (l, a, b) = ToOklab(origin);
        double chroma = Math.Sqrt(a * a + b * b), hue = Math.Atan2(b, a);
        if (chroma < 0.03) return FromOklab(Math.Clamp(l + 0.1 * step, 0, 1), a, b);
        hue += step * Math.PI / 6;
        double lo = 0, hi = chroma;
        if (InGamut(l, chroma * Math.Cos(hue), chroma * Math.Sin(hue))) lo = chroma;
        else for (int i = 0; i < 20; i++) { double mid = (lo + hi) / 2; if (InGamut(l, mid * Math.Cos(hue), mid * Math.Sin(hue))) lo = mid; else hi = mid; }
        return FromOklab(l, lo * Math.Cos(hue), lo * Math.Sin(hue));
    }

    static double ToLinear(int c) { double x = c / 255.0; return x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
    static double ToSrgb(double x) => x <= 0.0031308 ? 12.92 * x : 1.055 * Math.Pow(x, 1 / 2.4) - 0.055;

    static (double L, double A, double B) ToOklab(Color c)
    {
        double r = ToLinear(c.R), g = ToLinear(c.G), b = ToLinear(c.B);
        double l = Math.Cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b);
        double m = Math.Cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b);
        double s = Math.Cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b);
        return (0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s,
                1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s,
                0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s);
    }

    static (double R, double G, double B) OklabToLinear(double L, double a, double b)
    {
        double l = L + 0.3963377774 * a + 0.2158037573 * b, m = L - 0.1055613458 * a - 0.0638541728 * b, s = L - 0.0894841775 * a - 1.2914855480 * b;
        l = l * l * l; m = m * m * m; s = s * s * s;
        return (4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s,
                -1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s,
                -0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s);
    }

    static bool InGamut(double L, double a, double b)
    {
        var (r, g, bl) = OklabToLinear(L, a, b);
        const double e = 1e-4;
        return r >= -e && r <= 1 + e && g >= -e && g <= 1 + e && bl >= -e && bl <= 1 + e;
    }

    static Color FromOklab(double L, double a, double b)
    {
        var (r, g, bl) = OklabToLinear(L, a, b);
        int C(double x) => (int)Math.Round(Math.Clamp(ToSrgb(Math.Clamp(x, 0, 1)), 0, 1) * 255);
        return Color.FromArgb(255, C(r), C(g), C(bl));
    }
}
