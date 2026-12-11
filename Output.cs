using System.Diagnostics;
using System.Drawing.Imaging;
using System.Media;
using System.Security.Cryptography;

namespace Cropodile;

// What happens to a capture: PNG file, clipboard, sound.
static class Output
{
    const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";

    public static string DefaultFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots");

    // Like ShareX's default: "firefox_65t96uufnH.png" with the app prefix, "65t96uufnH.png" without.
    public static string FileName(string app, bool appPrefix, string ext = ".png")
    {
        var rand = RandomNumberGenerator.GetString(Alphabet, 10);
        var clean = new string([.. app.Where(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.')]).Trim('.');
        return appPrefix && clean.Length > 0 ? $"{clean}_{rand}{ext}" : $"{rand}{ext}";
    }

    // Saves the PNG and returns its path. Throws with a readable message when the folder cannot be written.
    public static string Save(Bitmap img, string folder, string app, bool appPrefix)
    {
        Directory.CreateDirectory(folder);
        string path;
        do path = Path.Combine(folder, FileName(app, appPrefix)); while (File.Exists(path));
        img.Save(path, ImageFormat.Png);
        return path;
    }

    // A copy for the toast to open when saving is off.
    public static string SaveTemp(Bitmap img, string app)
    {
        var dir = Path.Combine(Path.GetTempPath(), "Cropodile");
        Directory.CreateDirectory(dir);
        foreach (var old in Directory.EnumerateFiles(dir, "*.png"))
            try { if (File.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddDays(-1)) File.Delete(old); } catch { }
        return Save(img, dir, app, true);
    }

    // PNG (keeps transparency, used by browsers, Discord, Office) plus a plain bitmap for older apps.
    public static void CopyToClipboard(Bitmap img)
    {
        var data = new DataObject();
        var png = new MemoryStream();
        img.Save(png, ImageFormat.Png);
        data.SetData("PNG", false, png);
        data.SetImage(img);
        Clipboard.SetDataObject(data, true, 10, 100);
    }

    // Plain text (text grab).
    public static void CopyText(string text) => Clipboard.SetDataObject(new DataObject(DataFormats.UnicodeText, text), true, 10, 100);

    // Takes text grab's text back off the clipboard, only if the clipboard still holds exactly that text.
    public static void ClearTextIfOurs(string text)
    {
        for (int i = 0; i < 10; i++)
        {
            try
            {
                if (Clipboard.ContainsText() && Clipboard.GetText() == text) Clipboard.Clear();
                return;
            }
            catch { Thread.Sleep(50); }
        }
    }

    // The text in a temp .txt, for opening in the default editor.
    public static string SaveTempText(string text)
    {
        var dir = Path.Combine(Path.GetTempPath(), "Cropodile");
        Directory.CreateDirectory(dir);
        foreach (var old in Directory.EnumerateFiles(dir, "text_*.txt"))
            try { if (File.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddDays(-1)) File.Delete(old); } catch { }
        var path = Path.Combine(dir, FileName("text", true, ".txt"));
        File.WriteAllText(path, text, new System.Text.UTF8Encoding(true));
        return path;
    }

    // Moves a finished clip from the temp folder into the screenshots folder under a ShareX-style name.
    public static string MoveClip(string temp, string folder, string app, bool appPrefix)
    {
        Directory.CreateDirectory(folder);
        string path;
        do path = Path.Combine(folder, FileName(app, appPrefix, ".mp4")); while (File.Exists(path));
        File.Move(temp, path);
        return path;
    }

    public static string TempClipPath(string app)
    {
        var dir = Path.Combine(Path.GetTempPath(), "Cropodile");
        Directory.CreateDirectory(dir);
        foreach (var old in Directory.EnumerateFiles(dir, "*.mp4"))
            try { if (File.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddDays(-1)) File.Delete(old); } catch { }
        return Path.Combine(dir, FileName(app, true, ".mp4"));
    }

    // As a file, so pasting into Discord, a chat or Explorer attaches the clip itself.
    public static void CopyFileToClipboard(string path)
    {
        var data = new DataObject();
        data.SetFileDropList([path]);
        data.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(1))); // DROPEFFECT_COPY
        Clipboard.SetDataObject(data, true, 10, 100);
    }

    // ---- what a preview card carries when it is dragged out ----

    // A capture's file, dropped as a copy (Explorer, Discord, a mail, a chat). A PNG also carries its pixels, for
    // apps that take an image but no file (Paint, some editors). The file is read into memory so it is never locked.
    public static DataObject FileDragData(string path)
    {
        var data = new DataObject();
        data.SetFileDropList([path]);
        data.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(1))); // DROPEFFECT_COPY
        if (string.Equals(Path.GetExtension(path), ".png", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var bytes = File.ReadAllBytes(path);
                data.SetData("PNG", false, new MemoryStream(bytes));
                data.SetImage(new Bitmap(new MemoryStream(bytes)));
            }
            catch { } // the file alone still drops
        }
        return data;
    }

    // Text (text grab, a colour's hex): dropped into a text field or an editor, it lands as if pasted.
    public static DataObject TextDragData(string text)
    {
        var data = new DataObject();
        data.SetText(text, TextDataFormat.UnicodeText);
        data.SetText(text, TextDataFormat.Text);
        return data;
    }

    // Removes a capture's file. If the clipboard holds that file (clips are copied as a file), the file moves into
    // Cropodile's temp folder instead and the clipboard is pointed there, so pasting keeps working; temp files go
    // after a day. Screenshots are on the clipboard as image data, so their file is simply deleted.
    public static void DeleteKeepingClipboard(string path)
    {
        try
        {
            if (!File.Exists(path)) return;
            // the clipboard can be busy for a moment (another app reading it): retry, and when unsure keep the file around
            bool? onClipboard = null;
            for (int i = 0; i < 10 && onClipboard == null; i++)
            {
                try { onClipboard = Clipboard.ContainsFileDropList() && Clipboard.GetFileDropList().Cast<string>().Any(f => string.Equals(f, path, StringComparison.OrdinalIgnoreCase)); }
                catch { Thread.Sleep(50); }
            }
            if (onClipboard == false) { File.Delete(path); return; }
            var dir = Path.Combine(Path.GetTempPath(), "Cropodile");
            Directory.CreateDirectory(dir);
            var kept = Path.Combine(dir, Path.GetFileName(path));
            if (!string.Equals(Path.GetFullPath(kept), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
            {
                if (File.Exists(kept)) File.Delete(kept);
                File.Move(path, kept);
                CopyFileToClipboard(kept);
            }
        }
        catch { }
    }

    public static void Open(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose(); } catch { }
    }

    public static void ShowInFolder(string path)
    {
        try
        {
            var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            Process.Start(new ProcessStartInfo(explorer) { ArgumentList = { "/select,", path }, UseShellExecute = false })?.Dispose();
        }
        catch { }
    }

    public static void OpenFolder(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true })?.Dispose();
        }
        catch { }
    }

    // ---- the capture sound: a short, soft "snap" (a click with a quick low body), made in code ----

    static readonly Lazy<SoundPlayer> Snap = new(() =>
    {
        var p = new SoundPlayer(new MemoryStream(SnapWav()));
        try { p.Load(); } catch { }
        return p;
    });

    public static void PlaySnap()
    {
        try { Snap.Value.Play(); } catch { }
    }

    static byte[] SnapWav()
    {
        const int rate = 44100;
        int n = rate * 110 / 1000;
        var samples = new short[n];
        var rng = new Random(7);
        for (int i = 0; i < n; i++)
        {
            double t = i / (double)rate;
            double click = (rng.NextDouble() * 2 - 1) * Math.Exp(-t * 900);          // the tick of the jaws
            double body = Math.Sin(2 * Math.PI * (240 - 900 * t) * t) * Math.Exp(-t * 55); // a falling low thump
            double second = t > 0.045 ? (rng.NextDouble() * 2 - 1) * Math.Exp(-(t - 0.045) * 1400) * 0.5 : 0;
            double v = (click * 0.35 + body * 0.55 + second * 0.3) * 0.5;
            samples[i] = (short)Math.Clamp(v * short.MaxValue, short.MinValue, short.MaxValue);
        }
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8); w.Write(36 + n * 2); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(n * 2);
        foreach (var s in samples) w.Write(s);
        return ms.ToArray();
    }
}
