using System.Windows.Media;
using System.Windows.Media.Imaging;
using ImageView.Core;

namespace ImageView.Tests;

public class RedEyeTests
{
    internal static readonly (double X, double Y)[] Eyes = [(203.7, 100.8), (246.8, 103.3)]; // in astronaut.png

    /// <summary>The astronaut with pupils as a flash makes them: red, with a white glint in them.</summary>
    internal static (byte[] Pixels, int Width, int Height) WithRedEyes(double scale)
    {
        var photo = new FormatConvertedBitmap(new TransformedBitmap(
            ImageService.Load(Pictures.Sample("astronaut.png")).Bitmap, new ScaleTransform(scale, scale)), PixelFormats.Bgra32, null, 0);
        int width = photo.PixelWidth, height = photo.PixelHeight;
        byte[] pixels = ImageService.GetPixels(photo);
        double radius = 3.2 * scale;
        foreach (var (ex, ey) in Eyes)
            for (int y = (int)(ey * scale - radius - 2); y < ey * scale + radius + 2; y++)
            for (int x = (int)(ex * scale - radius - 2); x < ex * scale + radius + 2; x++)
            {
                double distance = Math.Sqrt(Math.Pow(x + 0.5 - ex * scale, 2) + Math.Pow(y + 0.5 - ey * scale, 2));
                double strength = Math.Clamp(radius - distance + 0.5, 0, 1);
                byte[] colour = distance < radius * 0.25 ? [235, 235, 250] : [45, 40, 205];
                for (int c = 0; c < 3; c++)
                {
                    int p = (y * width + x) * 4 + c;
                    pixels[p] = (byte)(pixels[p] + (colour[c] - pixels[p]) * strength);
                }
            }
        return (pixels, width, height);
    }

    private static async Task<IReadOnlyList<RedPupil>> Find((byte[] Pixels, int Width, int Height) image) =>
        RedEye.Find(image.Pixels, image.Width, image.Height,
            await FaceFinder.FindAsync(ImageService.FromPixels(image.Pixels, image.Width, image.Height, false)));

    internal static int ReddestNear(byte[] pixels, int width, double x, double y, double radius)
    {
        int reddest = 0;
        for (int yy = (int)(y - radius); yy <= y + radius; yy++)
        for (int xx = (int)(x - radius); xx <= x + radius; xx++)
        {
            int p = (yy * width + xx) * 4;
            reddest = Math.Max(reddest, pixels[p + 2] - Math.Max(pixels[p], pixels[p + 1]));
        }
        return reddest;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(6)]
    public async Task Finds_and_removes_both_red_eyes(double scale)
    {
        if (!Windows.Media.FaceAnalysis.FaceDetector.IsSupported) return; // some Windows Server versions
        var image = WithRedEyes(scale);
        var pupils = await Find(image);
        Assert.Equal(2, pupils.Count);
        byte[] result = RedEye.Fix(image.Pixels, image.Width, pupils);
        foreach (var (x, y) in Eyes)
        {
            Assert.Contains(pupils, p => p.IsNear(x * scale, y * scale));
            Assert.True(ReddestNear(image.Pixels, image.Width, x * scale, y * scale, 3 * scale) > 150);
            Assert.True(ReddestNear(result, image.Width, x * scale, y * scale, 3 * scale) < 60);

            int glint = ((int)(y * scale) * image.Width + (int)(x * scale)) * 4;
            Assert.True(result[glint + 1] > 225, "The glint should stay");
        }

        // Nothing but the eyes changes
        int changed = Enumerable.Range(0, result.Length / 4).Count(i => result[i * 4 + 2] != image.Pixels[i * 4 + 2]);
        Assert.InRange(changed, 2 * 20 * scale * scale, 2 * 110 * scale * scale);
    }

    [Theory]
    [InlineData("astronaut.png")]
    [InlineData("cat.png")]
    [InlineData("coffee.png")]
    [InlineData("rocket.png")]
    public async Task Finds_nothing_where_no_eye_is_red(string name) => Assert.Empty(await Find(PhotoAdjusterTests.Load(name)));

    [Theory]
    [InlineData(1)]
    [InlineData(6)]
    public void A_click_finds_the_red_eye_beside_it(double scale)
    {
        var image = WithRedEyes(scale);
        foreach (var (x, y) in Eyes)
        {
            RedPupil? pupil = RedEye.FindAt(image.Pixels, image.Width, image.Height, (x + 1.5) * scale, (y - 1) * scale);
            Assert.NotNull(pupil);
            Assert.InRange(pupil.CentreX / scale, x - 1.2, x + 1.2);
            Assert.InRange(pupil.CentreY / scale, y - 1.2, y + 1.2);
        }
    }

    [Fact]
    public void A_click_on_something_grey_or_at_the_edge_finds_nothing()
    {
        byte[] grey = Enumerable.Repeat((byte)128, 50 * 40 * 4).ToArray();
        foreach (var (x, y) in new[] { (25, 20), (0, 0), (49, 39) })
            Assert.Null(RedEye.FindAt(grey, 50, 40, x, y));
    }
}
