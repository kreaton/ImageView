using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ImageMagick;
using KreatonView.Core;
using KreatonView.Dialogs;
using KreatonView.Drawing;

namespace KreatonView.Tests;

/// <summary>The Resize Image and Rotate by Angle dialogs, and what they do to the picture and its shapes.</summary>
[Collection("window")]
public sealed class DialogTests : IDisposable
{
    private const string Resize = "Resize Image", Rotate = "Rotate by Angle";

    private readonly AppWindow _app;
    private readonly Pictures _pictures = new();

    public DialogTests(AppWindow app)
    {
        _app = app;
        _app.Reset();
    }

    public void Dispose()
    {
        _app.Reset();
        _pictures.Dispose();
    }

    /// <summary>Opens a picture of 40 × 16 where every pixel differs, and starts a command.</summary>
    private EditorDocument Open(string action, bool shape = false)
    {
        var path = _pictures.PathOf("picture.png");
        ImageService.Save(Pictures.Unique(40, 16), path, new SaveOptions(ImageFormats.ForPath(path)!, 90, true), null);
        _app.Open(path);
        var doc = _app.Document!;
        if (shape) _app.Do(() =>
        {
            var before = doc.Capture();
            doc.Layer.Add(DrawingTests.Shape(ShapeKind.Rectangle, 6, 4, 18, 11, true, 2)); // covers whole pixels
            doc.Commit(before);
        });
        _app.Start(action);
        return doc;
    }

    private static TextBox Box(Window dialog, string name) => (TextBox)dialog.FindName(name);
    private static bool CanAccept(Window dialog) => ((Button)dialog.FindName("Ok")).IsEnabled;

    // ---- Resize ---------------------------------------------------------------------------------------

    private static (string Width, string Height, string Percent) Size(Window d) =>
        (Box(d, "WidthBox").Text, Box(d, "HeightBox").Text, Box(d, "PercentBox").Text);

    private static void SetLock(Window dialog, bool locked)
    {
        var box = (CheckBox)dialog.FindName("Lock");
        box.IsChecked = locked;
        box.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }

    [Theory]
    [InlineData("WidthBox", "100", "100", "40", "250")]
    [InlineData("HeightBox", "8", "20", "8", "50")]
    [InlineData("PercentBox", "200", "80", "32", "200")]
    [InlineData("PercentBox", "12,5", "5", "2", "12,5")] // a comma works too
    [InlineData("PercentBox", "1", "1", "1", "1")] // never smaller than a pixel
    public void Width_height_and_scale_follow_each_other(string box, string text, string width, string height, string percent)
    {
        Open("resize");
        Assert.Equal((width, height, percent), _app.Look(Resize, d =>
        {
            Assert.Equal(("40", "16", "100"), Size(d));
            Box(d, box).Text = text;
            return Size(d);
        }));
    }

    [Fact]
    public void Without_proportions_the_sides_are_free_until_they_are_locked_again()
    {
        var doc = Open("resize");
        _app.Look(Resize, d =>
        {
            SetLock(d, false);
            Box(d, "WidthBox").Text = "20";
            Assert.Equal(("20", "16", ""), Size(d));
            Box(d, "HeightBox").Text = "30";
            Assert.Equal(("20", "30", ""), Size(d));

            SetLock(d, true);
            Assert.Equal(("20", "8", "50"), Size(d));

            SetLock(d, false);
            Box(d, "HeightBox").Text = "30";
            return true;
        });
        _app.Answer(Resize, "Resize");
        _app.WaitFor(() => doc.IsDirty, "the new size");
        Assert.Equal((20, 30), (doc.Width, doc.Height));
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("abc", false)]
    [InlineData("0", false)]
    [InlineData("-5", false)]
    [InlineData("30001", false)]
    [InlineData("30000", true)]
    [InlineData("1", true)]
    public void Only_a_size_that_is_possible_can_be_accepted(string width, bool ok)
    {
        Open("resize");
        _app.Look(Resize, d =>
        {
            Box(d, "WidthBox").Text = width;
            Assert.Equal(ok, CanAccept(d));
            Box(d, "WidthBox").Text = "50"; // and it recovers
            Assert.True(CanAccept(d));
            return true;
        });
    }

    [Theory]
    [InlineData(0, FilterType.Lanczos)]
    [InlineData(1, FilterType.Mitchell)]
    [InlineData(2, FilterType.Point)]
    public void The_method_is_used_and_shapes_grow_with_the_picture(int index, FilterType filter)
    {
        var doc = Open("resize", shape: true);
        var original = doc.Bitmap;
        var drawn = _app.Get(doc.Flatten);
        _app.Look(Resize, d => ((ComboBox)d.FindName("Method")).SelectedIndex = index);
        _app.Answer(Resize, "200%");
        _app.Answer(Resize, "Resize");
        _app.WaitFor(() => doc.Width == 80, "the new size");
        Assert.Equal(Pictures.Pixels(ImageService.Resize(original, 80, 32, filter)), Pictures.Pixels(doc.Bitmap));
        // Without smoothing, shapes and picture stay the same to the pixel.
        if (filter == FilterType.Point)
            Assert.Equal(Pictures.Pixels(ImageService.Resize(drawn, 80, 32, filter)), Pictures.Pixels(_app.Get(doc.Flatten)));

        _app.Do(doc.Undo);
        Assert.Equal(Pictures.Pixels(drawn), Pictures.Pixels(_app.Get(doc.Flatten)));
    }

    [Theory]
    [InlineData("Cancel", "50")]
    [InlineData("Resize", "100")]
    public void Cancelling_or_keeping_the_size_changes_nothing(string button, string percent)
    {
        var doc = Open("resize");
        _app.Answer(Resize, button, "PercentBox", percent);
        _app.WaitFor(() => _app.Window.OwnedWindows.Count == 0, "the dialog to close");
        Assert.Equal((40, 16, false), (doc.Width, doc.Height, doc.IsDirty));
    }

    // ---- Rotate ---------------------------------------------------------------------------------------

    [Fact]
    public void The_slider_the_text_and_the_preview_show_the_same_angle()
    {
        Open("rotateAngle");
        _app.Look(Rotate, d =>
        {
            var slider = (Slider)d.FindName("AngleSlider");
            var preview = (RotateTransform)d.FindName("PreviewAngle");
            var dialog = (RotateDialog)d;

            Box(d, "AngleBox").Text = "-12,5";
            Assert.Equal((-12.5, -12.5, -12.5), (slider.Value, preview.Angle, dialog.Angle));

            slider.Value = 7.3;
            Assert.Equal(("7.3", 7.3, 7.3), (Box(d, "AngleBox").Text, preview.Angle, dialog.Angle));

            // The slider ends at 45, but any angle can be typed.
            Box(d, "AngleBox").Text = "90";
            Assert.Equal(("90", 45.0, 90.0, 90.0), (Box(d, "AngleBox").Text, slider.Value, preview.Angle, dialog.Angle));
            return true;
        });
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("abc", false)]
    [InlineData("NaN", false)]
    [InlineData("0", false)]
    [InlineData("360", false)]
    [InlineData("361", false)]
    [InlineData("-359.5", true)]
    [InlineData("0.1", true)]
    public void Only_an_angle_that_turns_the_picture_can_be_accepted(string angle, bool ok)
    {
        Open("rotateAngle");
        Assert.Equal(ok, _app.Look(Rotate, d =>
        {
            Assert.False(CanAccept(d)); // it opens at 0
            Box(d, "AngleBox").Text = "5";
            Assert.True(CanAccept(d));
            Box(d, "AngleBox").Text = angle;
            return CanAccept(d);
        }));
    }

    [Theory]
    [InlineData("90", Turn.Right)]
    [InlineData("-90", Turn.Left)]
    [InlineData("270", Turn.Left)]
    public void A_quarter_turn_by_angle_equals_the_rotate_buttons(string angle, Turn turn)
    {
        var doc = Open("rotateAngle", shape: true);
        var drawn = _app.Get(doc.Flatten);
        _app.Answer(Rotate, "Rotate", "AngleBox", angle);
        _app.WaitFor(() => doc.Width == 16, "the turn");
        Assert.Equal(Pictures.Pixels(ImageService.Turn(drawn, turn)), Pictures.Pixels(_app.Get(doc.Flatten)));

        _app.Do(doc.Undo);
        Assert.Equal(Pictures.Pixels(drawn), Pictures.Pixels(_app.Get(doc.Flatten)));
    }

    [Theory]
    [InlineData("30")]
    [InlineData("-12.5")]
    [InlineData("135")]
    public void At_any_angle_nothing_is_cut_off_and_shapes_stay_on_their_spot(string angle)
    {
        // The picture has a black rectangle, and a red shape lies exactly on top of it.
        var path = _pictures.PathOf("spot.png");
        var shape = DrawingTests.Shape(ShapeKind.Rectangle, 41, 31, 99, 59, true, 2);
        var pixels = Enumerable.Range(0, 200 * 120).Select(i => i % 200 is >= 40 and < 100 && i / 200 is >= 30 and < 60 ? 0xFF000000 : 0xFFFFFFFF).ToArray();
        var picture = BitmapSource.Create(200, 120, 96, 96, PixelFormats.Bgr32, null, pixels, 800);
        ImageService.Save(picture, path, new SaveOptions(ImageFormats.ForPath(path)!, 90, true), null);
        _app.Open(path);
        var doc = _app.Document!;
        _app.Do(() =>
        {
            var before = doc.Capture();
            doc.Layer.Add(shape);
            doc.Commit(before);
        });

        _app.Start("rotateAngle");
        _app.Answer(Rotate, "Rotate", "AngleBox", angle);
        _app.WaitFor(() => doc.Width != 200, "the turn");

        var radians = Math.Abs(double.Parse(angle, System.Globalization.CultureInfo.InvariantCulture)) * Math.PI / 180;
        double sin = Math.Abs(Math.Sin(radians)), cos = Math.Abs(Math.Cos(radians));
        Assert.InRange(doc.Width, 200 * cos + 120 * sin - 1, 200 * cos + 120 * sin + 3);
        Assert.InRange(doc.Height, 200 * sin + 120 * cos - 1, 200 * sin + 120 * cos + 3);

        var turned = new uint[doc.Width * doc.Height];
        doc.Bitmap.CopyPixels(turned, doc.Width * 4, 0);
        Assert.Equal(0u, turned[0] >> 24); // the new corners are transparent

        // Where the two differ by more than a soft edge, the shape is not on its spot.
        var flat = Pictures.Pixels(_app.Get(doc.Flatten));
        var black = Enumerable.Range(0, turned.Length).Where(i => turned[i] >> 24 == 255 && (turned[i] & 0xFF) < 40).ToList();
        Assert.InRange(black.Count, 1600, 1850); // 60 × 30, without the soft edge
        Assert.InRange(black.Count(i => (flat[i] >> 16 & 0xFF) < 200), 0, 20);
        var red = Enumerable.Range(0, flat.Length).Where(i => (flat[i] >> 16 & 0xFF) > 200 && (flat[i] & 0xFF) < 40).ToList();
        Assert.InRange(red.Count(i => (turned[i] & 0xFF) > 200), 0, 20);
    }

    [Fact]
    public void Cancelling_a_rotation_changes_nothing()
    {
        var doc = Open("rotateAngle");
        _app.Answer(Rotate, "Cancel", "AngleBox", "30");
        _app.WaitFor(() => _app.Window.OwnedWindows.Count == 0, "the dialog to close");
        Assert.Equal((40, 16, false), (doc.Width, doc.Height, doc.IsDirty));
    }
}
