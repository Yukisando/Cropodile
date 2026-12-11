using Xunit;

namespace Cropodile.Tests;

public class DragDataTests
{
    [Fact]
    public void Png_drags_as_a_file_and_an_image()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cropodile_drag_{Guid.NewGuid():N}.png");
        using (var bmp = new Bitmap(4, 3)) bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        try
        {
            var data = Output.FileDragData(path);
            Assert.True(data.TryGetData<string[]>(DataFormats.FileDrop, out var files));
            Assert.Equal([path], files);
            Assert.True(data.GetDataPresent("PNG"));
            Assert.True(data.GetDataPresent(DataFormats.Bitmap));
            File.Delete(path); // never locked by the drag data
            Assert.False(File.Exists(path));
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public void Clip_drags_as_a_file_only()
    {
        var data = Output.FileDragData(@"C:\nowhere\clip.mp4");
        Assert.True(data.GetDataPresent(DataFormats.FileDrop));
        Assert.False(data.GetDataPresent(DataFormats.Bitmap));
    }

    [Fact]
    public void Text_drags_as_text()
    {
        var data = Output.TextDragData("#1A2B3C");
        Assert.True(data.TryGetData<string>(DataFormats.UnicodeText, out var unicode));
        Assert.Equal("#1A2B3C", unicode);
        Assert.True(data.TryGetData<string>(DataFormats.Text, out var ansi));
        Assert.Equal("#1A2B3C", ansi);
        Assert.False(data.GetDataPresent(DataFormats.FileDrop));
    }
}
