using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ImageView.Controls;
using ImageView.Core;

namespace ImageView.Tests;

/// <summary>Adjust, Red Eye and Remove Background in the real window.</summary>
[Collection("window")]
public sealed class PhotoToolTests : IDisposable
{
    private readonly AppWindow _app;
    private readonly Pictures _pictures = new();

    public PhotoToolTests(AppWindow app)
    {
        _app = app;
        _app.Reset();
    }

    public void Dispose()
    {
        _app.Reset();
        _pictures.Dispose();
    }

    private AdjustPanel Panel => _app.Part<AdjustPanel>("AdjustPanel");

    private string OpenSample(string name, string? savedAs = null)
    {
        var path = _pictures.PathOf(savedAs ?? name);
        if (savedAs == null) File.Copy(Pictures.Sample(name), path);
        else ImageService.Save(ImageService.Load(Pictures.Sample(name)).Bitmap, path, new SaveOptions(ImageFormats.ForPath(path)!, 95, true), null);
        _app.Open(path);
        return path;
    }

    private void StartTool(CanvasTool tool)
    {
        _app.Start("tool" + tool);
        _app.WaitFor(() => _app.Canvas.Tool == tool && (tool == CanvasTool.Adjust ? Panel.IsEnabled : _app.Part<Panel>("PhotoButtons").IsEnabled), tool + " to be ready");
    }

    private void Press(Point pixel, MouseButton button) => _app.Do(() =>
    {
        _app.Canvas.Press(_app.Canvas.ViewMatrix.Transform(pixel), button, 1);
        _app.Canvas.FinishDrag();
    });

    private void WaitForHint(string text) => _app.WaitFor(() => _app.Part<TextBlock>("PhotoHint").Text.Contains(text), $"the hint “{text}”");
    private void Apply(string button = "PhotoApply") => _app.Do(() => _app.Part<Button>(button).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)));
    private uint[] Shown() => Pictures.Pixels(_app.Document!.Bitmap);
    private static byte AlphaAt(BitmapSource picture, int x, int y) => ImageService.GetPixels(picture)[(y * picture.PixelWidth + x) * 4 + 3];

    [Fact]
    public void Adjusting_changes_the_picture_on_apply_as_one_undo_step()
    {
        OpenSample("astronaut.png");
        var before = Shown();
        StartTool(CanvasTool.Adjust);
        _app.Do(() => Panel.Settings = new AdjustSettings { Brightness = 20 });
        _app.Do(() => Panel.Settings = new AdjustSettings { Brightness = 60 });
        Assert.False(_app.Document!.IsDirty);

        _app.Call("OnAutoAdjust");
        _app.Do(() => Panel.Settings = new AdjustSettings { Brightness = 60 });
        _app.Do(() => typeof(AdjustPanel).GetMethod("OnApply", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(Panel, [null, null]));
        _app.WaitFor(() => _app.Canvas.Tool == CanvasTool.Select && _app.Document!.IsDirty, "the change");
        Assert.True(Shown().Average(p => (p >> 8) & 255) > before.Average(p => (p >> 8) & 255) + 10);
        Assert.Equal(PixelFormats.Bgr32, _app.Document!.Bitmap.Format); // an opaque picture stays opaque

        _app.Start("undo");
        _app.WaitFor(() => !_app.Document!.IsDirty, "the undo");
        Assert.Equal(before, Shown());
    }

    [Fact]
    public void In_the_adjust_panel_sliders_take_the_focus_and_buttons_do_not()
    {
        OpenSample("coffee.png");
        StartTool(CanvasTool.Adjust);
        _app.Do(() =>
        {
            var buttons = AppWindow.Inside<Button>(Panel).ToList();
            Assert.Equal(4, buttons.Count);
            Assert.All(buttons, b => Assert.False(b.Focusable));

            // A click next to the thumb, for the arrow keys
            foreach (var slider in AppWindow.Inside<Slider>(Panel).ToList())
            {
                var track = AppWindow.Inside<System.Windows.Controls.Primitives.RepeatButton>(slider).First();
                FocusManager.SetFocusedElement(FocusManager.GetFocusScope(slider), null); // the window here is never active, so there is no keyboard focus to look at
                track.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseDownEvent });
                Assert.True(slider.IsFocused);
            }
        });
    }

    [Fact]
    public void Cancelling_or_applying_nothing_leaves_the_picture_alone()
    {
        OpenSample("coffee.png");
        var bitmap = _app.Document!.Bitmap;
        StartTool(CanvasTool.Adjust);
        _app.Do(() => Panel.Settings = new AdjustSettings { Contrast = 50 });
        _app.Call("OnAdjustChanged");
        _app.Do(() => typeof(AdjustPanel).GetMethod("OnCancel", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(Panel, [null, null]));
        Assert.Same(bitmap, _app.Document.Bitmap);
        Assert.False(_app.Get(() => Panel.IsVisible));

        StartTool(CanvasTool.Adjust); // starts from zero again
        Assert.True(_app.Get(() => Panel.Settings.IsNeutral));
        _app.Do(() => typeof(AdjustPanel).GetMethod("OnApply", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(Panel, [null, null]));
        _app.WaitFor(() => _app.Canvas.Tool == CanvasTool.Select, "the tool to close");
        Assert.False(_app.Document.IsDirty);
    }

    [Fact]
    public void Going_to_another_file_keeps_adjustments_by_asking_to_save_them()
    {
        var path = OpenSample("cat.png");
        var other = _pictures.Add("other.png");
        StartTool(CanvasTool.Adjust);
        _app.Do(() => Panel.Settings = new AdjustSettings { BlackAndWhite = true });
        _app.BeginOpen(other);
        Assert.Contains("cat.png", _app.Answer("Save changes?", "Save"));
        _app.WaitForPicture(other);
        Assert.All(Pictures.Pixels(ImageService.Load(path).Bitmap).Take(500), p => Assert.Equal(p & 255, (p >> 16) & 255));
    }

    [Fact]
    public void A_click_removes_the_background_and_a_jpeg_is_not_overwritten_with_it()
    {
        var path = OpenSample("cat.png", "cat.jpg");
        var original = File.ReadAllBytes(path);
        StartTool(CanvasTool.Cutout);
        WaitForHint("Click what you want to keep");
        var (w, h) = (_app.Document!.Width, _app.Document.Height);
        Press(new Point(w / 2.0, h / 2.0), MouseButton.Left);
        WaitForHint("Click to add more");

        _app.Start("undo"); // takes back the click, not the picture
        WaitForHint("Click what you want to keep");
        Press(new Point(w / 2.0, h / 2.0), MouseButton.Left);
        WaitForHint("Click to add more");
        Apply();
        _app.WaitFor(() => _app.Document!.IsDirty, "the cut-out");
        Assert.Equal(0, AlphaAt(_app.Document.Bitmap, 0, 0));
        Assert.Equal(255, AlphaAt(_app.Document.Bitmap, w / 2, h / 2));

        _app.Start("save");
        Assert.Contains("transparent", _app.Answer("Save As", "Cancel"));
        Assert.Equal(original, File.ReadAllBytes(path));
    }

    [Fact]
    public void A_dragged_box_selects_what_is_in_it()
    {
        OpenSample("rocket.png");
        StartTool(CanvasTool.Cutout);
        WaitForHint("Click what you want to keep");
        var (w, h) = (_app.Document!.Width, _app.Document.Height);
        _app.Do(() =>
        {
            var m = _app.Canvas.ViewMatrix;
            _app.Canvas.Press(m.Transform(new Point(w * 0.4, h * 0.05)), MouseButton.Left, 1);
            _app.Canvas.MoveTo(m.Transform(new Point(w * 0.6, h * 0.9)), false);
            _app.Canvas.FinishDrag();
        });
        WaitForHint("Click to add more");
        Apply();
        _app.WaitFor(() => _app.Document!.IsDirty, "the cut-out");
        Assert.Equal(0, AlphaAt(_app.Document.Bitmap, 0, 0));
    }

    [Fact]
    public void Red_eyes_are_removed_and_a_right_click_puts_one_back()
    {
        var (pixels, w, h) = RedEyeTests.WithRedEyes(1);
        var path = _pictures.PathOf("red.png");
        ImageService.Save(ImageService.FromPixels(pixels, w, h, true), path, new SaveOptions(ImageFormats.ForPath(path)!, 90, true), null);
        _app.Open(path);
        StartTool(CanvasTool.RedEye);
        if (Windows.Media.FaceAnalysis.FaceDetector.IsSupported) WaitForHint("2 red eyes removed");
        else // some Windows Server versions
            foreach (var (x, y) in RedEyeTests.Eyes)
            {
                Press(new Point(x, y), MouseButton.Left);
                WaitForHint("removed");
            }

        var (ex, ey) = RedEyeTests.Eyes[0];
        Press(new Point(ex, ey), MouseButton.Right);
        WaitForHint("1 red eye removed");
        Apply();
        _app.WaitFor(() => _app.Document!.IsDirty, "the change");

        var after = ImageService.GetPixels(_app.Document!.Bitmap);
        Assert.True(RedEyeTests.ReddestNear(after, w, ex, ey, 3) > 150);
        Assert.True(RedEyeTests.ReddestNear(after, w, RedEyeTests.Eyes[1].X, RedEyeTests.Eyes[1].Y, 3) < 60);
    }
}
