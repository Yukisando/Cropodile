using System.Drawing;
using Xunit;

namespace Cropodile.Tests;

public class ColorFormatsTests
{
    [Fact]
    public void Hex_is_uppercase_with_hash() => Assert.Equal("#FF6F59", ColorFormats.Hex(Color.FromArgb(255, 111, 89)));

    [Theory]
    [InlineData(255, 0, 0, 0, 100, 50)]
    [InlineData(0, 128, 0, 120, 100, 25)]
    [InlineData(255, 255, 255, 0, 0, 100)]
    [InlineData(0, 0, 0, 0, 0, 0)]
    [InlineData(255, 111, 89, 8, 100, 67)]
    public void Hsl(int r, int g, int b, int h, int s, int l) => Assert.Equal((h, s, l), ColorFormats.Hsl(Color.FromArgb(r, g, b)));

    [Fact]
    public void Hsv_and_cmyk()
    {
        Assert.Equal((8, 65, 100), ColorFormats.Hsv(Color.FromArgb(255, 111, 89)));
        Assert.Equal((0, 56, 65, 0), ColorFormats.Cmyk(Color.FromArgb(255, 111, 89)));
        Assert.Equal((0, 0, 0, 100), ColorFormats.Cmyk(Color.Black));
    }

    [Fact]
    public void Code_formats_use_dots_whatever_the_culture()
    {
        var saved = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("fr-FR");
        try
        {
            var all = ColorFormats.All(Color.FromArgb(255, 111, 89)).ToDictionary(x => x.Name, x => x.Value);
            Assert.Equal("new Color(1.0f, 0.435f, 0.349f)", all["Unity"]);
            Assert.Equal("Color(0xFFFF6F59)", all["Flutter"]);
            Assert.Equal("rgb(255, 111, 89)", all["RGB"]);
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = saved; }
    }
}
