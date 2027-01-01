using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ImageView.Core;

namespace ImageView.Tests;

/// <summary>A temporary folder with small pictures, and helpers to look at pixels.</summary>
public sealed class Pictures : IDisposable
{
    public string Folder { get; } = Directory.CreateTempSubdirectory("imageview").FullName;

    public void Dispose()
    {
        // A file can still be open for a moment, because pictures next to the current one are read ahead.
        for (var i = 0; ; i++)
        {
            try { Directory.Delete(Folder, true); return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && i < 20) { Thread.Sleep(100); }
        }
    }

    /// <summary>A real photo.</summary>
    public static string Sample(string name) => Path.Combine(AppContext.BaseDirectory, "TestImages", name);

    public string PathOf(string name) => Path.Combine(Folder, name);

    /// <summary>Writes a picture in one colour. The width tells pictures apart.</summary>
    public string Add(string name, int width = 40, int height = 20, uint color = 0xFF336699)
    {
        var path = PathOf(name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        ImageService.Save(Plain(width, height, color), path, new SaveOptions(ImageFormats.ForPath(name)!, 90, true), null);
        return path;
    }

    public static BitmapSource Plain(int width, int height, uint color = 0xFF336699) =>
        From(width, height, Enumerable.Repeat(color, width * height).ToArray());

    /// <summary>Every pixel gets a colour of its own, so a wrong turn or offset always shows.</summary>
    public static BitmapSource Unique(int width, int height) =>
        From(width, height, Enumerable.Range(0, width * height).Select(i => 0xFF000000 | (uint)(i * 997 + 1)).ToArray());

    private static BitmapSource From(int width, int height, uint[] pixels)
    {
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, pixels, width * 4);
        bitmap.Freeze();
        return bitmap;
    }

    public static uint[] Pixels(BitmapSource bitmap)
    {
        var pixels = new uint[bitmap.PixelWidth * bitmap.PixelHeight];
        bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
        return pixels.Select(p => p | 0xFF000000).ToArray();
    }

    public static uint Pixel(BitmapSource bitmap, int x, int y) => Pixels(bitmap)[y * bitmap.PixelWidth + x];
}
