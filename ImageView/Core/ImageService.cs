using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ImageMagick;

namespace ImageView.Core;

public enum Turn { Right, Left, FlipHorizontal, FlipVertical }

/// <summary>Decoding, encoding and the pixel operations that WPF has no good answer for.</summary>
public static partial class ImageService
{
    public static LoadedImage Load(string path, int frame = 0)
    {
        // Reading through a stream keeps Magick from interpreting characters such as [0] or % in the
        // file name, and the sharing flags let the file be moved or deleted while it is on screen.
        byte[] data;
        FileStamp stamp;
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            stamp = new FileStamp(File.GetLastWriteTimeUtc(fs.SafeFileHandle), fs.Length);
            data = new byte[fs.Length];
            fs.ReadExactly(data);
        }

        if (data.Length == 0) throw new InvalidDataException("The file is empty.");

        var frames = 1;
        if (ImageFormats.MayHaveFrames(path))
        {
            try { frames = Math.Max(1, MagickImageInfo.ReadCollection(data).Count()); }
            catch (MagickException) { /* the full read below reports the real problem */ }
        }

        frame = Math.Clamp(frame, 0, frames - 1);

        using var image = ReadFrame(data, path, frame, frames);
        return Convert(image, frame, frames, data, stamp);
    }

    private static MagickImage ReadFrame(byte[] data, string path, int frame, int frames)
    {
        var animated = Path.GetExtension(path).ToLowerInvariant() is ".gif" or ".webp";
        if (animated && frame > 0)
        {
            // Animation frames only store what changed, so earlier frames are needed to build this one.
            using var all = new MagickImageCollection(data, new MagickReadSettings { FrameIndex = 0, FrameCount = (uint)frame + 1 });
            all.Coalesce();
            return new MagickImage(all[^1]);
        }

        var settings = new MagickReadSettings();
        if (frames > 1)
        {
            settings.FrameIndex = (uint)frame;
            settings.FrameCount = 1;
        }

        try
        {
            return new MagickImage(data, settings);
        }
        catch (MagickMissingDelegateErrorException)
        {
            // No recognisable signature: fall back to what the extension says.
            var format = MagickFormatInfo.Create(new FileInfo(path))?.Format ?? MagickFormat.Unknown;
            if (format == MagickFormat.Unknown) throw;
            settings.Format = format;
            return new MagickImage(data, settings);
        }
    }

    private static LoadedImage Convert(MagickImage image, int frame, int frames, byte[] data, FileStamp stamp)
    {
        var format = image.Format.ToString().ToUpperInvariant();
        var quality = image.Format is MagickFormat.Jpeg or MagickFormat.Jpg ? (int)image.Quality : 0;
        var exif = image.GetExifProfile();
        // A TIFF file has the same structure as an EXIF block, so the tags can be read straight from it.
        if (exif == null && image.Format is MagickFormat.Tiff or MagickFormat.Tif) exif = TiffExifReader.Read(data);
        var (meta, map) = MetadataReader.Read(exif);
        var dpi = image.Density.ChangeUnits(DensityUnit.PixelsPerInch);

        // Read before AutoOrient so the raw profile is untouched; orientation is reset when saving.
        var exifBytes = exif?.ToByteArray();
        var iptcBytes = image.GetIptcProfile()?.ToByteArray();
        var xmpBytes = image.GetXmpProfile()?.ToByteArray();

        image.AutoOrient();
        ToSrgb(image);

        var bitmap = ToBitmap(image);
        return new LoadedImage
        {
            Bitmap = bitmap,
            FormatName = format,
            FrameIndex = frame,
            FrameCount = frames,
            Quality = quality,
            DpiX = dpi.X,
            DpiY = dpi.Y,
            Exif = exifBytes,
            Iptc = iptcBytes,
            Xmp = xmpBytes,
            Metadata = meta,
            MapUrl = map,
            DateTaken = MetadataReader.DateTaken(exif),
            Stamp = stamp
        };
    }

    private static void ToSrgb(MagickImage image)
    {
        try
        {
            var profile = image.GetColorProfile();
            if (profile != null)
            {
                if (profile.Description?.Contains("sRGB", StringComparison.OrdinalIgnoreCase) != true)
                    image.TransformColorSpace(ColorProfiles.SRGB);
            }
            else if (image.ColorSpace == ColorSpace.CMYK)
            {
                image.TransformColorSpace(ColorProfiles.USWebCoatedSWOP, ColorProfiles.SRGB);
            }
        }
        catch (MagickException)
        {
            // A broken or mismatched profile should not stop the picture from showing.
        }

        if (image.ColorSpace is not (ColorSpace.sRGB or ColorSpace.Gray))
            image.ColorSpace = ColorSpace.sRGB;
    }

    private static BitmapSource ToBitmap(IMagickImage<byte> image)
    {
        int w = (int)image.Width, h = (int)image.Height;
        if ((long)w * h * 4 > int.MaxValue)
            throw new NotSupportedException($"The image is too large to display ({w} × {h}).");

        using var pixels = image.GetPixelsUnsafe();
        var bytes = pixels.ToByteArray(PixelMapping.BGRA)
                    ?? throw new InvalidDataException("The image has no pixel data.");
        var opaque = !image.HasAlpha || image.IsOpaque;
        var bitmap = BitmapSource.Create(w, h, 96, 96, opaque ? PixelFormats.Bgr32 : PixelFormats.Bgra32, null, bytes, w * 4);
        bitmap.Freeze();
        return bitmap;
    }

    private static MagickImage FromBitmap(BitmapSource source)
    {
        var opaque = source.Format == PixelFormats.Bgr32;
        var bgra = source.Format == PixelFormats.Bgra32 ? source : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        int w = bgra.PixelWidth, h = bgra.PixelHeight;
        var bytes = new byte[w * 4 * h];
        bgra.CopyPixels(bytes, w * 4, 0);

        var image = new MagickImage();
        image.ReadPixels(bytes, new PixelReadSettings((uint)w, (uint)h, StorageType.Char, PixelMapping.BGRA));
        if (opaque || image.IsOpaque) image.HasAlpha = false;
        return image;
    }

    /// <summary>Encodes to a temporary file next to the target and swaps it in, so a failure never destroys the original.</summary>
    public static void Save(BitmapSource source, string path, SaveOptions options, LoadedImage? origin)
    {
        using var image = FromBitmap(source);
        var format = options.Format;

        if (!format.HasAlpha && image.HasAlpha)
        {
            image.BackgroundColor = MagickColors.White;
            image.Alpha(AlphaAction.Remove);
        }

        if (format.HasQuality)
        {
            image.Quality = (uint)options.Quality;
            if (format.Format == MagickFormat.WebP && options.Quality >= 100)
                image.Settings.SetDefine(MagickFormat.WebP, "lossless", true);
        }

        if (format.Format == MagickFormat.Tiff) image.Settings.Compression = CompressionMethod.LZW;

        if (origin is { DpiX: > 0, DpiY: > 0 })
            image.Density = new Density(origin.DpiX, origin.DpiY, DensityUnit.PixelsPerInch);

        if (options.KeepMetadata && origin != null) CopyMetadata(origin, image);

        var folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var temp = Path.Combine(folder, $".kreaton-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var fs = File.Create(temp)) image.Write(fs, format.Format);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    private static void CopyMetadata(LoadedImage origin, MagickImage image)
    {
        image.Orientation = ImageMagick.Orientation.TopLeft; // the writer copies this into the EXIF and XMP profiles
        if (origin.Exif != null)
        {
            var exif = new ExifProfile(origin.Exif);
            // The pixels are already upright, and the embedded thumbnail no longer matches them.
            exif.SetValue(ExifTag.Orientation, (ushort)1);
            exif.SetValue(ExifTag.PixelXDimension, new Number(image.Width));
            exif.SetValue(ExifTag.PixelYDimension, new Number(image.Height));
            exif.RemoveThumbnail();
            image.SetProfile(exif);
        }

        if (origin.Iptc != null) image.SetProfile(new IptcProfile(origin.Iptc));

        if (origin.Xmp != null) image.SetProfile(new XmpProfile(Upright(origin.Xmp)));
    }

    /// <summary>
    /// XMP can carry its own orientation, which would make other viewers rotate the picture twice.
    /// Only that number is changed. Latin-1 maps every byte to one character, so the rest stays as it was.
    /// </summary>
    private static byte[] Upright(byte[] xmp) =>
        Encoding.Latin1.GetBytes(XmpOrientation().Replace(Encoding.Latin1.GetString(xmp), "${start}1"));

    // Either an attribute, tiff:Orientation="6", or an element, <tiff:Orientation>6</tiff:Orientation>
    [GeneratedRegex("""(?<start>\btiff:Orientation\s*=\s*["']\s*|<tiff:Orientation\b[^>]*>\s*)\d+""")]
    private static partial Regex XmpOrientation();

    /// <summary>True when saving over this file would throw away colour depth, because editing happens in 8 bits.</summary>
    public static bool IsHighBitDepth(string path)
    {
        if (Path.GetExtension(path).ToLowerInvariant() is not (".png" or ".tif" or ".tiff")) return false;
        try
        {
            using var fs = File.OpenRead(path);
            var pf = BitmapDecoder.Create(fs, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0].Format;
            return pf.BitsPerPixel > 32 || pf == PixelFormats.Gray16 || pf == PixelFormats.Gray32Float;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static byte[] ToPng(BitmapSource source)
    {
        using var image = FromBitmap(source);
        return image.ToByteArray(MagickFormat.Png);
    }

    public static BitmapSource FromBytes(byte[] data)
    {
        using var image = new MagickImage(data);
        image.AutoOrient();
        ToSrgb(image);
        return ToBitmap(image);
    }

    public static BitmapSource Resize(BitmapSource source, int width, int height, FilterType filter)
    {
        using var image = FromBitmap(source);
        image.FilterType = filter;
        image.Resize(new MagickGeometry((uint)width, (uint)height) { IgnoreAspectRatio = true });
        return ToBitmap(image);
    }

    public static BitmapSource Rotate(BitmapSource source, double degrees)
    {
        using var image = FromBitmap(source);
        image.HasAlpha = true;
        image.BackgroundColor = MagickColors.Transparent;
        image.Rotate(degrees);
        image.ResetPage();
        return ToBitmap(image);
    }

    public static BitmapSource Turn(BitmapSource source, Turn turn)
    {
        int w = source.PixelWidth, h = source.PixelHeight;
        var from = new uint[w * h];
        var to = new uint[w * h];
        source.CopyPixels(from, w * 4, 0);
        Parallel.For(0, h, y =>
        {
            var row = y * w;
            switch (turn)
            {
                case Core.Turn.Right: for (var x = 0; x < w; x++) to[x * h + h - 1 - y] = from[row + x]; break;
                case Core.Turn.Left: for (var x = 0; x < w; x++) to[(w - 1 - x) * h + y] = from[row + x]; break;
                case Core.Turn.FlipHorizontal: for (var x = 0; x < w; x++) to[row + w - 1 - x] = from[row + x]; break;
                case Core.Turn.FlipVertical: Array.Copy(from, row, to, (h - 1 - y) * w, w); break;
            }
        });

        var (nw, nh) = turn is Core.Turn.Right or Core.Turn.Left ? (h, w) : (w, h);
        var result = BitmapSource.Create(nw, nh, 96, 96, source.Format, null, to, nw * 4);
        result.Freeze();
        return result;
    }

    public static BitmapSource Crop(BitmapSource source, Int32Rect area)
    {
        var pixels = new byte[area.Width * 4 * area.Height];
        source.CopyPixels(area, pixels, area.Width * 4, 0);
        var result = BitmapSource.Create(area.Width, area.Height, 96, 96, source.Format, null, pixels, area.Width * 4);
        result.Freeze();
        return result;
    }

    /// <summary>Copies a lazy bitmap chain into plain frozen pixels at 96 DPI.</summary>
    public static BitmapSource Materialize(BitmapSource source)
    {
        var format = source.Format == PixelFormats.Bgr32 ? PixelFormats.Bgr32 : PixelFormats.Bgra32;
        if (source.Format != format) source = new FormatConvertedBitmap(source, format, null, 0);
        int w = source.PixelWidth, h = source.PixelHeight, stride = w * 4;
        var bytes = new byte[stride * h];
        source.CopyPixels(bytes, stride, 0);
        var result = BitmapSource.Create(w, h, 96, 96, format, null, bytes, stride);
        result.Freeze();
        return result;
    }

    /// <summary>The pixels as BGRA, where those of an opaque picture really have an alpha of 255.</summary>
    public static byte[] GetPixels(BitmapSource source)
    {
        if (source.Format != PixelFormats.Bgra32) source = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        var bytes = new byte[source.PixelWidth * 4 * source.PixelHeight];
        source.CopyPixels(bytes, source.PixelWidth * 4, 0);
        return bytes;
    }

    public static BitmapSource FromPixels(byte[] bgra, int width, int height, bool opaque)
    {
        var result = BitmapSource.Create(width, height, 96, 96, opaque ? PixelFormats.Bgr32 : PixelFormats.Bgra32, null, bgra, width * 4);
        result.Freeze();
        return result;
    }

    /// <summary>A quick smaller copy, with the given longest side.</summary>
    public static BitmapSource Shrink(BitmapSource source, int longest)
    {
        var scale = (double)longest / Math.Max(source.PixelWidth, source.PixelHeight);
        return Materialize(new TransformedBitmap(source, new ScaleTransform(scale, scale)));
    }

    /// <summary>Marks the pixels as opaque, for sources whose alpha channel is meaningless.</summary>
    public static BitmapSource DropAlpha(BitmapSource source) =>
        Materialize(new FormatConvertedBitmap(source, PixelFormats.Bgr32, null, 0));
}
