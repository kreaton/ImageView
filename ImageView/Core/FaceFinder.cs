using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows.Media;
using System.Windows.Media.Imaging;

using Windows.Graphics.Imaging;
using Windows.Media.FaceAnalysis;

namespace ImageView.Core;

/// <summary>Finds faces with the detector that is part of Windows. It runs on the PC.</summary>
internal static class FaceFinder
{
    private const int MaxSize = 2000; // enough for the small faces in a group photo

    public static async Task<IReadOnlyList<FaceBox>> FindAsync(BitmapSource image)
    {
        if (!FaceDetector.IsSupported) return [];

        double scale = Math.Min(1, (double)MaxSize / Math.Max(image.PixelWidth, image.PixelHeight));
        var small = new FormatConvertedBitmap(new TransformedBitmap(image, new ScaleTransform(scale, scale)), PixelFormats.Gray8, null, 0);
        int width = small.PixelWidth, height = small.PixelHeight;
        var pixels = new byte[width * height];
        small.CopyPixels(pixels, width, 0);

        using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(pixels.AsBuffer(), BitmapPixelFormat.Gray8, width, height);
        FaceDetector detector = await FaceDetector.CreateAsync();
        var faces = await detector.DetectFacesAsync(bitmap);
        return [.. faces.Select(f => new FaceBox(
            f.FaceBox.X / scale, f.FaceBox.Y / scale, f.FaceBox.Width / scale, f.FaceBox.Height / scale))];
    }
}
