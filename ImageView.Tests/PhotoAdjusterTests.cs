using ImageView.Core;

namespace ImageView.Tests;

public class PhotoAdjusterTests
{
    private static readonly (byte[] Pixels, int Width, int Height) Astronaut = Load("astronaut.png");

    internal static (byte[] Pixels, int Width, int Height) Load(string name)
    {
        var image = ImageService.Load(Pictures.Sample(name)).Bitmap;
        return (ImageService.GetPixels(image), image.PixelWidth, image.PixelHeight);
    }

    private static byte[] Render((byte[] Pixels, int Width, int Height) image, AdjustSettings settings) =>
        new PhotoAdjuster(image.Pixels, image.Width, image.Height).Render(settings);

    private static double Mean(byte[] bgra, int channel) => bgra.Where((_, i) => i % 4 == channel).Average(v => (double)v);

    [Fact]
    public void Nothing_changes_at_zero()
    {
        Assert.Equal(Astronaut.Pixels, Render(Astronaut, new AdjustSettings()));

        // Nor does the calculation itself add anything, apart from rounding. Saturation 1 makes it run.
        byte[] almost = Render(Astronaut, new AdjustSettings { Saturation = 1 });
        Assert.True(Astronaut.Pixels.Zip(almost, (a, b) => Math.Abs(a - b)).Max() <= 3);
    }

    [Theory]
    [InlineData(nameof(AdjustSettings.Brightness))]
    [InlineData(nameof(AdjustSettings.Highlights))]
    [InlineData(nameof(AdjustSettings.Shadows))]
    [InlineData(nameof(AdjustSettings.Whites))]
    [InlineData(nameof(AdjustSettings.Blacks))]
    public void Every_light_slider_goes_from_darker_to_lighter(string name)
    {
        double[] means = [.. new[] { -100.0, -50, 0, 50, 100 }.Select(value =>
        {
            var settings = new AdjustSettings();
            typeof(AdjustSettings).GetProperty(name)!.SetValue(settings, value);
            return Mean(Render(Astronaut, settings), 1);
        })];
        Assert.Equal(means.Order(), means);
        Assert.True(means[4] - means[0] > 5, string.Join(" ", means));
    }

    [Fact]
    public void Shadows_leave_bright_areas_alone_and_highlights_dark_ones()
    {
        // Left half dark, right half bright
        byte[] pixels = Enumerable.Range(0, 200 * 50).SelectMany(i => Grey(i % 200 < 100 ? (byte)30 : (byte)230)).ToArray();
        byte[] shadows = Render((pixels, 200, 50), new AdjustSettings { Shadows = 80 });
        byte[] highlights = Render((pixels, 200, 50), new AdjustSettings { Highlights = -80 });
        int dark = (25 * 200 + 20) * 4, bright = (25 * 200 + 180) * 4;
        Assert.True(shadows[dark] > 50);
        Assert.Equal(230, shadows[bright]);
        Assert.Equal(30, highlights[dark]);
        Assert.True(highlights[bright] < 215);
    }

    [Fact]
    public void Black_and_white_has_no_colour_and_warmth_has_more_red_than_blue()
    {
        byte[] grey = Render(Astronaut, new AdjustSettings { BlackAndWhite = true, Warmth = 30, Contrast = 20 });
        for (int i = 0; i < grey.Length; i += 4)
            Assert.True(grey[i] == grey[i + 1] && grey[i] == grey[i + 2]);

        byte[] warm = Render(Astronaut, new AdjustSettings { Warmth = 50 });
        Assert.True(Mean(warm, 2) > Mean(Astronaut.Pixels, 2) + 3);
        Assert.True(Mean(warm, 0) < Mean(Astronaut.Pixels, 0) - 3);
    }

    [Fact]
    public void Transparency_is_kept()
    {
        byte[] pixels = Enumerable.Range(0, 64).SelectMany(i => new byte[] { 90, 120, 150, (byte)(i * 4) }).ToArray();
        byte[] result = Render((pixels, 8, 8), new AdjustSettings { Brightness = 40, Sharpness = 50, Shadows = 50 });
        Assert.Equal(pixels.Where((_, i) => i % 4 == 3), result.Where((_, i) => i % 4 == 3));
    }

    [Fact]
    public void Auto_restores_a_faded_photo()
    {
        // Less contrast, and a yellow cast
        byte[] faded = Astronaut.Pixels.Select((v, i) => (i % 4) switch
        {
            0 => (byte)((70 + v * 0.45) * 0.85),
            3 => (byte)v,
            _ => (byte)(70 + v * 0.45),
        }).ToArray();
        var adjuster = new PhotoAdjuster(faded, Astronaut.Width, Astronaut.Height);
        AdjustSettings auto = adjuster.Suggest();
        byte[] result = adjuster.Render(auto);

        Assert.True(auto.Blacks < 0 && auto.Whites > 0 && auto.Warmth < 0, auto.ToString());
        Assert.True(Difference(result) < Difference(faded) * 0.7, $"{Difference(result)} of {Difference(faded)}: {auto}");

        double Difference(byte[] other) => Astronaut.Pixels.Zip(other, (a, b) => Math.Abs(a - b)).Average();
    }

    [Theory]
    [InlineData("astronaut.png")]
    [InlineData("cat.png")]
    [InlineData("coffee.png")]
    [InlineData("rocket.png")]
    public void Auto_changes_a_good_photo_only_moderately(string name)
    {
        var image = Load(name);
        var adjuster = new PhotoAdjuster(image.Pixels, image.Width, image.Height);
        byte[] result = adjuster.Render(adjuster.Suggest());
        Assert.InRange(image.Pixels.Zip(result, (a, b) => Math.Abs(a - b)).Average(), 0.5, 30);
    }

    [Fact]
    public void Odd_pictures_are_no_problem()
    {
        foreach (var (pixels, w, h) in new[] { (Grey(128), 1, 1), (new byte[40], 10, 1), (Enumerable.Range(0, 300).SelectMany(_ => Grey(255)).ToArray(), 1, 300) })
        {
            var adjuster = new PhotoAdjuster(pixels, w, h);
            Assert.Equal(pixels, adjuster.Render(adjuster.Suggest()));
            adjuster.Render(new AdjustSettings { Shadows = 100, Highlights = -100, Sharpness = 100, Warmth = 100, Whites = 100, Blacks = -100 });
        }
    }

    private static byte[] Grey(byte v) => [v, v, v, 255];
}
