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
}
