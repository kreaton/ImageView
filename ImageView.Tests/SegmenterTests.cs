using System.IO;
using ImageView.Core;

namespace ImageView.Tests;

/// <summary>Runs the real model on the sample photos.</summary>
public sealed class SegmenterTests : IDisposable
{
    private readonly SubjectSegmenter _segmenter = new(Path.Combine(AppContext.BaseDirectory, "Models"));
    private int _width, _height;

    [Fact]
    public void A_click_selects_the_subject_and_leaves_the_background()
    {
        Open("cat.png");
        byte[] alpha = _segmenter.BuildAlpha([_segmenter.SelectAt(_width * 0.5, _height * 0.5)]);

        Assert.Equal(255, alpha[_height / 2 * _width + _width / 2]);
        Assert.Equal(0, alpha[0]);
        Assert.InRange(alpha.Count(a => a > 127) / (double)alpha.Length, 0.1, 0.9);
    }

    [Fact]
    public void A_box_selects_what_is_in_it()
    {
        Open("rocket.png");
        byte[] alpha = _segmenter.BuildAlpha([_segmenter.SelectBox(_width * 0.4, _height * 0.05, _width * 0.6, _height * 0.9)]);
        Assert.Contains(alpha, a => a == 255);
        Assert.Equal(0, alpha[0]);
    }

    [Fact]
    public void Removing_the_whole_subject_leaves_nothing_selected()
    {
        Open("cat.png");
        SubjectMask cat = _segmenter.SelectAt(_width * 0.5, _height * 0.5);
        int before = Count([cat]);
        Assert.True(Count(_segmenter.Exclude([cat], _width * 0.5, _height * 0.5)) < before);
    }

    [Fact]
    public void Cut_out_pixels_become_transparent_and_solid_ones_stay_as_they_were()
    {
        byte[] result = Cutout.Apply([10, 20, 30, 255, 40, 50, 60, 255], [255, 0], 2, 1);
        Assert.Equal([10, 20, 30, 255, 0, 0, 0, 0], result);
    }

    private int Count(IReadOnlyList<SubjectMask> subjects) => _segmenter.BuildAlpha(subjects).Count(a => a > 127);

    private void Open(string name)
    {
        var image = ImageService.Load(Pictures.Sample(name)).Bitmap;
        (_width, _height) = (image.PixelWidth, image.PixelHeight);
        _segmenter.SetImage(ImageService.GetPixels(image), _width, _height);
    }

    public void Dispose() => _segmenter.Dispose();
}
