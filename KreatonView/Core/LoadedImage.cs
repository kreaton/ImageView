using System.Windows.Media.Imaging;

namespace KreatonView.Core;

public sealed record MetaItem(string Group, string Name, string Value);

/// <summary>A decoded frame: 8-bit sRGB pixels with the EXIF orientation already applied.</summary>
public sealed class LoadedImage
{
    public required BitmapSource Bitmap { get; init; }
    public required string FormatName { get; init; }
    public int FrameIndex { get; init; }
    public int FrameCount { get; init; } = 1;
    public int Quality { get; init; }
    public double DpiX { get; init; }
    public double DpiY { get; init; }
    public byte[]? Exif { get; init; }
    public byte[]? Iptc { get; init; }
    public byte[]? Xmp { get; init; }
    public IReadOnlyList<MetaItem> Metadata { get; init; } = [];
    public string? MapUrl { get; init; }
    public DateTime? DateTaken { get; init; }
    public FileStamp? Stamp { get; init; }

    public long ByteSize => (long)Bitmap.PixelWidth * Bitmap.PixelHeight * 4;
}

public sealed record SaveOptions(SaveFormat Format, int Quality, bool KeepMetadata);
