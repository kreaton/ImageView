using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ImageMagick;
using KreatonView.Core;

namespace KreatonView.Tests;

/// <summary>Reading, saving and turning pictures, with files made in a temporary folder.</summary>
public sealed class ImageTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("kreatonview").FullName;
    public void Dispose() => Directory.Delete(_dir, true);

    /// <summary>3 × 2 pixels, each with a colour of its own.</summary>
    private static BitmapSource Sample()
    {
        uint[] pixels = [0xFFFF0000, 0xFF00FF00, 0xFF0000FF, 0xFFFFFFFF, 0xFF000000, 0xFF808080];
        var bitmap = BitmapSource.Create(3, 2, 96, 96, PixelFormats.Bgr32, null, pixels, 12);
        bitmap.Freeze();
        return bitmap;
    }

    private static uint[] Pixels(BitmapSource bitmap)
    {
        var pixels = new uint[bitmap.PixelWidth * bitmap.PixelHeight];
        bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
        return pixels.Select(p => p | 0xFF000000).ToArray();
    }

    private static SaveFormat Format(string extension) => ImageFormats.ForPath("x" + extension)!;

    [Theory]
    [InlineData(".png")]
    [InlineData(".tif")]
    [InlineData(".bmp")]
    public void Lossless_formats_keep_every_pixel(string extension)
    {
        var path = Path.Combine(_dir, "odd [0] 100% name" + extension);
        ImageService.Save(Sample(), path, new SaveOptions(Format(extension), 90, true), null);

        Assert.Equal(Pixels(Sample()), Pixels(ImageService.Load(path).Bitmap));
        Assert.Single(Directory.GetFiles(_dir)); // no temporary file left behind
    }

    [Theory]
    [InlineData(".jpg")]
    [InlineData(".webp")]
    [InlineData(".gif")]
    public void Other_formats_keep_the_size(string extension)
    {
        var path = Path.Combine(_dir, "picture" + extension);
        ImageService.Save(Sample(), path, new SaveOptions(Format(extension), 90, true), null);

        var bitmap = ImageService.Load(path).Bitmap;
        Assert.Equal((3, 2), (bitmap.PixelWidth, bitmap.PixelHeight));
    }

    [Fact]
    public void Exif_orientation_is_applied_once()
    {
        var path = Path.Combine(_dir, "phone.jpg");
        using (var image = new MagickImage(MagickColors.Red, 40, 20))
        {
            var exif = new ExifProfile();
            exif.SetValue(ExifTag.Orientation, (ushort)6); // turned a quarter
            exif.SetValue(ExifTag.Make, "TestCam");
            image.SetProfile(exif);
            image.Orientation = ImageMagick.Orientation.RightTop; // the writer copies this into the profile
            image.Write(path, MagickFormat.Jpeg);
        }

        var loaded = ImageService.Load(path);
        Assert.Equal((20, 40), (loaded.Bitmap.PixelWidth, loaded.Bitmap.PixelHeight));

        ImageService.Save(loaded.Bitmap, path, new SaveOptions(Format(".jpg"), 90, true), loaded);
        var again = ImageService.Load(path);
        Assert.Equal((20, 40), (again.Bitmap.PixelWidth, again.Bitmap.PixelHeight));
        Assert.Contains(again.Metadata, m => m.Value.Contains("TestCam"));
    }

    [Theory]
    [InlineData(".jpg", "attribute")]
    [InlineData(".jpg", "element")]
    [InlineData(".png", "attribute")]
    [InlineData(".png", "element")]
    [InlineData(".webp", "attribute")]
    [InlineData(".webp", "element")]
    public void Xmp_is_kept_and_its_orientation_reset(string extension, string style)
    {
        var (attribute, element) = style == "attribute" ? (" tiff:Orientation=\"6\"", "") : ("", "<tiff:Orientation>6</tiff:Orientation>");
        var xmp = $"<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\"><rdf:Description rdf:about=\"\" "
            + $"xmlns:tiff=\"http://ns.adobe.com/tiff/1.0/\" xmlns:xmp=\"http://ns.adobe.com/xap/1.0/\" xmlns:photoshop=\"http://ns.adobe.com/photoshop/1.0/\" xmp:Rating=\"4\" photoshop:City=\"Ærøskøbing\"{attribute}>{element}</rdf:Description></rdf:RDF></x:xmpmeta>";
        var path = Path.Combine(_dir, "rated" + extension);
        using (var image = new MagickImage(MagickColors.Red, 40, 20))
        {
            image.SetProfile(new XmpProfile(System.Text.Encoding.UTF8.GetBytes(xmp)));
            image.Orientation = ImageMagick.Orientation.RightTop; // the writer copies this into the profile
            image.Write(path);
        }

        var loaded = ImageService.Load(path);
        Assert.Contains(xmp, System.Text.Encoding.UTF8.GetString(loaded.Xmp!));
        ImageService.Save(loaded.Bitmap, path, new SaveOptions(Format(extension), 90, true), loaded);

        var kept = ImageService.Load(path).Xmp;
        Assert.NotNull(kept);
        var expected = xmp.Replace("Orientation=\"6\"", "Orientation=\"1\"").Replace(">6<", ">1<");
        Assert.Contains(expected, System.Text.Encoding.UTF8.GetString(kept));
    }

    [Fact]
    public void An_empty_file_is_refused()
    {
        var path = Path.Combine(_dir, "empty.png");
        File.WriteAllBytes(path, []);
        Assert.Throws<InvalidDataException>(() => ImageService.Load(path));
    }

    [Fact]
    public void Turning_right_then_left_gives_the_picture_back()
    {
        var right = ImageService.Turn(Sample(), Turn.Right);
        Assert.Equal((2, 3), (right.PixelWidth, right.PixelHeight));
        Assert.Equal([0xFFFFFFFF, 0xFFFF0000, 0xFF000000, 0xFF00FF00, 0xFF808080, 0xFF0000FF], Pixels(right));
        Assert.Equal(Pixels(Sample()), Pixels(ImageService.Turn(right, Turn.Left)));
    }

    [Theory]
    [InlineData(Turn.FlipHorizontal)]
    [InlineData(Turn.FlipVertical)]
    public void Flipping_twice_gives_the_picture_back(Turn turn) =>
        Assert.Equal(Pixels(Sample()), Pixels(ImageService.Turn(ImageService.Turn(Sample(), turn), turn)));

    [Fact]
    public void Crop_takes_the_chosen_area() =>
        Assert.Equal([0xFF0000FF, 0xFF808080], Pixels(ImageService.Crop(Sample(), new Int32Rect(2, 0, 1, 2))));

    [Fact]
    public void Resize_gives_the_asked_size()
    {
        var bitmap = ImageService.Resize(Sample(), 30, 7, FilterType.Lanczos);
        Assert.Equal((30, 7), (bitmap.PixelWidth, bitmap.PixelHeight));
    }
}
