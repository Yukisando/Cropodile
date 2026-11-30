using Cropodile.Capture;
using Xunit;

namespace Cropodile.Tests;

public class TextGrabTests
{
    [Fact]
    public void Excerpt_is_one_short_line()
    {
        Assert.Equal("“Hello world”", TextGrab.Excerpt("Hello\r\nworld"));
        var e = TextGrab.Excerpt(string.Join("\n", Enumerable.Repeat("abcdefghij", 10)), 20);
        Assert.Equal(20 + 2, e.Length);
        Assert.EndsWith("…”", e);
    }

    [Fact]
    public void Small_crops_are_enlarged_within_the_engine_limit()
    {
        using var small = new Bitmap(200, 40);
        using (var p = TextGrab.Prepare(small, 4096)) Assert.Equal(new Size(600, 120), p.Size); // 3x at most
        using var big = new Bitmap(4000, 1000);
        using (var p = TextGrab.Prepare(big, 2600)) Assert.Equal(2600, p.Width); // never past the limit
    }

    // Windows' own OCR on plain screen text (needs an OCR language installed, as on any English or French Windows).
    [Fact]
    public async Task Reads_screen_text()
    {
        using var img = new Bitmap(520, 90);
        using (var g = Graphics.FromImage(img))
        {
            g.Clear(Color.White);
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            using var font = new Font("Segoe UI", 14);
            g.DrawString("Cropodile copies text", font, Brushes.Black, 10, 10);
            g.DrawString("from any screen area 42", font, Brushes.Black, 10, 48);
        }
        var text = await TextGrab.Read(img);
        Assert.Equal("Cropodile copies text" + Environment.NewLine + "from any screen area 42", text);
    }
}
