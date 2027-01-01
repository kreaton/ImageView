using System.IO;
using ImageMagick;

namespace ImageView.Core;

/// <summary>A format the app can write.</summary>
public sealed record SaveFormat(string Name, MagickFormat Format, string Extension, bool HasQuality, bool HasAlpha, bool HasMetadata)
{
    public override string ToString() => Name;
}

/// <summary>A format the app can show, with all its file extensions.</summary>
public sealed record ImageFileType(string Name, params string[] Extensions);

public static class ImageFormats
{
    public static readonly ImageFileType[] FileTypes =
    [
        new("JPEG/JPG", ".jpg", ".jpeg", ".jpe", ".jfif"),
        new("PNG", ".png"),
        new("TIFF", ".tif", ".tiff"),
        new("WebP", ".webp"),
        new("HEIC", ".heic", ".heif"),
        new("AVIF", ".avif"),
        new("BMP", ".bmp"),
        new("GIF", ".gif"),
        new("ICO", ".ico")
    ];

    private static readonly HashSet<string> Viewable = new(FileTypes.SelectMany(t => t.Extensions), StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> MultiFrame = new(StringComparer.OrdinalIgnoreCase)
    {
        ".tif", ".tiff", ".gif", ".webp", ".ico"
    };

    public static readonly SaveFormat[] SaveFormats =
    [
        new("PNG", MagickFormat.Png, ".png", false, true, true),
        new("JPEG", MagickFormat.Jpeg, ".jpg", true, false, true),
        new("WebP", MagickFormat.WebP, ".webp", true, true, true),
        new("TIFF", MagickFormat.Tiff, ".tif", false, true, false),
        new("BMP", MagickFormat.Bmp, ".bmp", false, false, false),
        new("GIF", MagickFormat.Gif, ".gif", false, true, false)
    ];

    public static bool IsImage(string path) => Viewable.Contains(Path.GetExtension(path));

    public static bool MayHaveFrames(string path) => MultiFrame.Contains(Path.GetExtension(path));

    /// <summary>Finds the writer for a file name, or null when the format is read-only (HEIC, AVIF, ICO).</summary>
    public static SaveFormat? ForPath(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" or ".jpe" or ".jfif" => SaveFormats[1],
        ".tif" or ".tiff" => SaveFormats[3],
        var ext => SaveFormats.FirstOrDefault(f => f.Extension == ext)
    };

    public static string OpenFilter =>
        "Images|" + string.Join(";", Viewable.Select(e => "*" + e)) + "|All files|*.*";
}
