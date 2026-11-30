using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace Cropodile.Capture;

// Text in a capture, read by Windows' own OCR (Windows.Media.Ocr): on this PC, no download, no account. It reads the
// languages installed in Windows (Settings > Time & language > Language), in the user's order.
public static class TextGrab
{
    public static async Task<string> Read(Bitmap image)
    {
        var engine = OcrEngine.TryCreateFromUserProfileLanguages()
            ?? throw new InvalidOperationException("Windows has no text recognition for your languages. Add English or French in Settings > Time & language > Language & region.");
        using var prepared = Prepare(image, (int)OcrEngine.MaxImageDimension);
        using var bitmap = ToSoftwareBitmap(prepared);
        var result = await engine.RecognizeAsync(bitmap);
        var lines = result.Lines.Select(l => Tidy(l.Text.Trim())).Where(l => l.Length > 0);
        return string.Join(Environment.NewLine, lines);
    }

    static readonly System.Text.RegularExpressions.Regex BulletInWord = new(@"(?<=\p{L})[•·∙‧](?=\p{L})");
    static readonly System.Text.RegularExpressions.Regex FrenchElision =
        new(@"\b([LlDdJjNnSsCcMmTt]|[Qq]u|[Jj]usqu|[Ll]orsqu|[Pp]uisqu)(?:\s+'\s*|'\s+)(?=\p{L})");
    static readonly System.Text.RegularExpressions.Regex EnglishContraction =
        new(@"(?<=\p{L})(?:\s+'\s*|'\s+)(s|t|re|ve|ll|d|m)\b");

    // Windows OCR often reads a small apostrophe as a middle dot (d'aujourd•hui) or puts a space beside it
    // (L' homme, n 'y, it 's). Only fixes inside words and known elisions/contractions, so dots in URLs and quotes stay.
    internal static string Tidy(string line)
    {
        line = BulletInWord.Replace(line, "'");
        line = FrenchElision.Replace(line, "$1'");
        line = EnglishContraction.Replace(line, "'$1");
        return line;
    }

    // OCR reads small screen text much better enlarged: scale so the shorter side is at least ~800 px (at most 4x),
    // never past the engine's size limit. Flattened on white, since the crop of a window can have transparent corners.
    internal static Bitmap Prepare(Bitmap image, int maxDimension)
    {
        double scale = Math.Clamp(800.0 / Math.Max(1, Math.Min(image.Width, image.Height)), 1, 4);
        scale = Math.Min(scale, maxDimension / (double)Math.Max(image.Width, image.Height));
        int w = Math.Max(1, (int)(image.Width * scale)), h = Math.Max(1, (int)(image.Height * scale));
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.White);
        g.InterpolationMode = scale > 1 ? InterpolationMode.HighQualityBicubic : InterpolationMode.HighQualityBilinear;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.DrawImage(image, new Rectangle(0, 0, w, h));
        return bmp;
    }

    static SoftwareBitmap ToSoftwareBitmap(Bitmap bmp)
    {
        var data = bmp.LockBits(new Rectangle(Point.Empty, bmp.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var bytes = new byte[bmp.Width * 4 * bmp.Height];
            for (int y = 0; y < bmp.Height; y++)
                System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + y * data.Stride, bytes, y * bmp.Width * 4, bmp.Width * 4);
            var sb = new SoftwareBitmap(BitmapPixelFormat.Bgra8, bmp.Width, bmp.Height, BitmapAlphaMode.Premultiplied);
            sb.CopyFromBuffer(bytes.AsBuffer());
            return sb;
        }
        finally { bmp.UnlockBits(data); }
    }

    // A short single-line taste of the text for the preview.
    public static string Excerpt(string text, int max = 40)
    {
        var flat = string.Join(' ', text.Split((char[])['\r', '\n', '\t', ' '], StringSplitOptions.RemoveEmptyEntries));
        return flat.Length <= max ? $"“{flat}”" : $"“{flat[..(max - 1)].TrimEnd()}…”";
    }
}
