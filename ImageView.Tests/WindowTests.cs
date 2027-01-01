using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using ImageMagick;
using ImageView.Controls;
using ImageView.Core;
using ImageView.Drawing;

namespace ImageView.Tests;

/// <summary>Browsing, moving, deleting, saving and drawing in the real window.</summary>
[Collection("window")]
public sealed class WindowTests : IDisposable
{
    private readonly AppWindow _app;
    private readonly Pictures _pictures = new();
    private string _a = "", _b = "", _c = "";

    public WindowTests(AppWindow app)
    {
        _app = app;
        _app.Reset();
    }

    public void Dispose()
    {
        _app.Reset();
        _pictures.Dispose();
    }

    /// <summary>Three pictures, 11, 12 and 13 pixels wide, with the second one open.</summary>
    private void OpenSecondOfThree()
    {
        (_a, _b, _c) = (_pictures.Add("a.png", 11), _pictures.Add("b.png", 12), _pictures.Add("c.png", 13));
        _app.Open(_b);
    }

    /// <summary>The title bar is a blue gradient with white text. What drops down from it keeps the colours of the theme.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TitleBarIsWhiteOnTheGradient(bool dark)
    {
        _app.Do(() =>
        {
            App.Settings.DarkTheme = dark;
            App.ApplyTheme();
        });
        _app.Do(() =>
        {
            Assert.IsType<LinearGradientBrush>(_app.Part<System.Windows.Controls.DockPanel>("TitleBar").Background);
            var top = (System.Windows.Controls.MenuItem)_app.Part<System.Windows.Controls.Menu>("MainMenu").Items[0];
            Assert.Equal(Colors.White, ((SolidColorBrush)top.Foreground).Color);
            Assert.Equal(Colors.White, ((SolidColorBrush)_app.Part<System.Windows.Controls.Button>("CloseButton").Foreground).Color);
            var item = top.Items.OfType<System.Windows.Controls.MenuItem>().First();
            Assert.Equal(((SolidColorBrush)Application.Current.Resources["Text"]).Color, ((SolidColorBrush)item.Foreground).Color);
        });
    }

    // ---- Dragging out of the list ---------------------------------------------------------------------

    private void Mouse(string file, RoutedEvent what) => _app.Do(() =>
    {
        var list = _app.Part<System.Windows.Controls.ListBox>("FileList");
        list.UpdateLayout();
        var row = (UIElement)list.ItemContainerGenerator.ContainerFromItem(list.Items.Cast<FileItem>().Single(i => i.Path == file));
        row.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left) { RoutedEvent = what });
    });

    [Fact]
    public void A_file_in_the_list_opens_when_the_button_is_released()
    {
        OpenSecondOfThree();
        Mouse(_c, System.Windows.Input.Mouse.PreviewMouseDownEvent);
        Assert.Equal(_b, _app.CurrentPath);
        Mouse(_c, System.Windows.Input.Mouse.PreviewMouseUpEvent);
        _app.WaitForPicture(_c);

        // Released on another file than it was pressed on
        Mouse(_a, System.Windows.Input.Mouse.PreviewMouseDownEvent);
        Mouse(_b, System.Windows.Input.Mouse.PreviewMouseUpEvent);
        Assert.Equal(_c, _app.CurrentPath);
    }

    [Fact]
    public void Dragging_a_file_offers_a_copy_and_leaves_the_open_picture_alone()
    {
        OpenSecondOfThree();
        _app.Start("flipH");
        _app.WaitFor(() => _app.Document!.IsDirty, "the edit");
        var real = _app.Window.StartDrag;
        string[]? files = null;
        var allowed = DragDropEffects.None;
        try
        {
            _app.Window.StartDrag = (_, data, effects) =>
            {
                (files, allowed) = (data.GetData(DataFormats.FileDrop) as string[], effects);
                return DragDropEffects.Copy;
            };
            _app.Do(() => typeof(MainWindow).GetMethod("DragFile", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(_app.Window, [_c]));
        }
        finally
        {
            _app.Window.StartDrag = real;
        }

        Assert.Equal([_c], files!);
        Assert.Equal(DragDropEffects.Copy | DragDropEffects.Link, allowed);
        Assert.Equal(_b, _app.CurrentPath);
        Assert.True(_app.Document!.IsDirty);
    }

    private static int WidthOf(string path) => ImageService.Load(path).Bitmap.PixelWidth;

    // ---- Browsing -------------------------------------------------------------------------------------

    [Fact]
    public void The_folder_is_listed_as_in_Explorer()
    {
        _pictures.Add("img10.png");
        _pictures.Add("img2.png");
        File.WriteAllText(_pictures.PathOf("notes.txt"), "text");
        File.WriteAllText(_pictures.PathOf(".kreaton-1.tmp"), "half a picture");
        File.SetAttributes(_pictures.Add("hidden.png"), FileAttributes.Hidden);
        Directory.CreateDirectory(_pictures.PathOf("subfolder"));

        _app.Open(_pictures.Folder);
        _app.WaitForPicture(_pictures.PathOf("img2.png")); // the first picture
        Assert.Equal(["img2.png", "img10.png", "notes.txt"], _app.Files);
    }

    [Fact]
    public void The_arrows_step_through_the_folder_and_stop_at_the_ends()
    {
        OpenSecondOfThree();
        _app.Start("next");
        _app.WaitForPicture(_c);
        Assert.Equal(13, _app.Document!.Width);
        _app.Start("next");
        _app.WaitFor(() => ((System.Windows.Controls.TextBlock)_app.Window.FindName("ToastText")).Text.Contains("last file"), "the message about the last file");
        Assert.Equal(_c, _app.CurrentPath);

        _app.Start("first");
        _app.WaitForPicture(_a);
        _app.Start("last");
        _app.WaitForPicture(_c);
        _app.Start("prev");
        _app.WaitForPicture(_b);
    }

    [Fact]
    public void Files_that_other_programs_add_and_remove_are_noticed()
    {
        OpenSecondOfThree();
        _pictures.Add("d.png");
        _app.WaitFor(() => _app.Files.Contains("d.png"), "the new file in the list");
        Assert.Equal(_b, _app.CurrentPath);

        File.Delete(_b);
        _app.WaitForPicture(_c); // the one that took its place
        Assert.Equal(["a.png", "c.png", "d.png"], _app.Files);
    }

    [Fact]
    public void A_file_added_while_the_app_is_busy_is_listed_afterwards()
    {
        OpenSecondOfThree();
        _app.SetBusy(true);
        _pictures.Add("d.png");
        Thread.Sleep(1000); // longer than the app waits before it looks at the folder
        Assert.DoesNotContain("d.png", _app.Files);
        _app.SetBusy(false);
        _app.WaitFor(() => _app.Files.Contains("d.png"), "the new file in the list");
    }

    [Fact]
    public void An_edited_picture_stays_open_when_its_file_disappears()
    {
        OpenSecondOfThree();
        _app.Start("rotateRight");
        _app.WaitFor(() => _app.Document!.IsDirty, "the change");
        File.Delete(_b);
        _app.WaitFor(() => !_app.Files.Contains("b.png"), "the file to leave the list");
        Assert.True(_app.Document!.IsDirty);

        _app.Start("save");
        _app.WaitFor(() => !_app.Document!.IsDirty, "saving");
        Assert.Equal(20, WidthOf(_b));
    }

    // ---- Unsaved changes ------------------------------------------------------------------------------

    [Theory]
    [InlineData("Save", 20, true)]
    [InlineData("Don't Save", 12, true)]
    [InlineData("Cancel", 12, false)]
    public void Leaving_an_edited_picture_asks_first(string answer, int width, bool leaves)
    {
        OpenSecondOfThree();
        _app.Start("rotateRight"); // 12 × 20 becomes 20 × 12
        _app.Start("next");
        _app.Answer("Save changes?", answer);
        if (leaves) _app.WaitForPicture(_c);
        else Assert.Equal((_b, true), (_app.CurrentPath, _app.Document!.IsDirty));
        Assert.Equal(width, WidthOf(_b));
    }

    // ---- Move, copy, rename, delete -------------------------------------------------------------------

    [Fact]
    public void Moving_a_file_shows_the_one_that_took_its_place()
    {
        OpenSecondOfThree();
        var target = _pictures.PathOf("new folder");
        _app.Start("moveTo");
        _app.Answer("Move File", "Move", "FolderBox", target);
        _app.Answer("Create folder?", "Create");
        _app.WaitForPicture(_c);
        Assert.Equal(["a.png", "c.png"], _app.Files);
        Assert.Equal(12, WidthOf(Path.Combine(target, "b.png")));

        // The last file: now the one before it is shown, and the folder is suggested again
        _app.Start("moveTo");
        _app.Answer("Move File", "Move");
        _app.WaitForPicture(_a);
        Assert.True(File.Exists(Path.Combine(target, "c.png")));
    }

    [Fact]
    public void Moving_an_edited_picture_asks_first()
    {
        OpenSecondOfThree();
        var target = Directory.CreateDirectory(_pictures.PathOf("target")).FullName;
        _app.Start("rotateRight");
        _app.Start("moveTo");
        _app.Answer("Save changes?", "Cancel");
        Assert.Equal((_b, true), (_app.CurrentPath, _app.Document!.IsDirty));

        _app.Start("moveTo");
        _app.Answer("Save changes?", "Save");
        _app.Answer("Move File", "Move", "FolderBox", target);
        _app.WaitForPicture(_c);
        Assert.Equal(20, WidthOf(Path.Combine(target, "b.png")));
    }

    [Theory]
    [InlineData("Keep both", 99, 12, false)]
    [InlineData("Replace", 12, 0, false)]
    [InlineData("Cancel", 99, 0, true)]
    public void A_name_that_is_taken_is_never_replaced_without_asking(string answer, int existing, int second, bool stays)
    {
        OpenSecondOfThree();
        var taken = _pictures.Add(@"target\b.png", 99);
        _app.Start("moveTo");
        _app.Answer("Move File", "Move", "FolderBox", Path.GetDirectoryName(taken));
        _app.Answer("File already exists", answer);
        if (stays) _app.Answer("Move File", "Cancel");
        else _app.WaitForPicture(_c);

        Assert.Equal(existing, WidthOf(taken));
        Assert.Equal(stays, File.Exists(_b));
        var copy = _pictures.PathOf(@"target\b (2).png");
        Assert.Equal(second, File.Exists(copy) ? WidthOf(copy) : 0);
    }

    [Fact]
    public void Copying_leaves_the_file_and_the_unsaved_changes()
    {
        OpenSecondOfThree();
        var target = Directory.CreateDirectory(_pictures.PathOf("target")).FullName;
        _app.Start("rotateRight");
        _app.Start("copyTo");
        _app.Answer("Copy File", "Copy", "FolderBox", _pictures.Folder); // its own folder is refused
        Assert.Contains("already in that folder", _app.Answer("Copy File", "Copy", "FolderBox", target));
        var copy = Path.Combine(target, "b.png");
        _app.WaitFor(() => _app.Part<System.Windows.Controls.TextBlock>("ToastText").Text.Contains(target), "the copy"); // the file is there before it is finished
        Assert.Equal(12, WidthOf(copy));
        Assert.Equal((_b, true), (_app.CurrentPath, _app.Document!.IsDirty));
        Assert.True(File.Exists(_b));
    }

    [Fact]
    public void Renaming_keeps_the_picture_open_and_refuses_a_name_that_is_taken()
    {
        OpenSecondOfThree();
        _app.Start("rename");
        _app.Answer("Rename File", "Rename", "Input", "c.png");
        _app.Answer("That did not work", "OK");
        Assert.Equal((12, 13), (WidthOf(_b), WidthOf(_c)));

        _app.Start("rename");
        _app.Answer("Rename File", "Rename", "Input", "z.png");
        _app.WaitForPicture(_pictures.PathOf("z.png"));
        Assert.Equal(12, _app.Document!.Width);
        Assert.Equal(["a.png", "c.png", "z.png"], _app.Files);
    }

    [Fact]
    public void Deleting_for_good_asks_first_and_can_empty_the_folder()
    {
        OpenSecondOfThree();
        _app.Start("deleteForever");
        _app.Answer("Delete permanently?", "Cancel");
        Assert.True(File.Exists(_b));

        foreach (var (file, next) in new[] { (_b, _c), (_c, _a), (_a, null) })
        {
            _app.Start("deleteForever");
            _app.Answer("Delete permanently?", "Delete");
            if (next != null) _app.WaitForPicture(next);
            else _app.WaitFor(() => _app.CurrentPath == null, "the empty folder");
            Assert.False(File.Exists(file));
        }

        Assert.Empty(_app.Files);
        Assert.Null(_app.Document);
    }

    // ---- Saving ---------------------------------------------------------------------------------------

    [Theory]
    [InlineData("Overwrite", 20)]
    [InlineData("Cancel", 99)]
    [InlineData("Save As…", 99)]
    public void Saving_over_a_file_changed_by_another_program_asks_first(string answer, int width)
    {
        OpenSecondOfThree();
        _app.Start("rotateRight");
        _app.WaitFor(() => _app.Document!.IsDirty, "the change");
        _pictures.Add("b.png", 99);
        _app.Start("save");
        _app.Answer("File has changed", answer);
        if (answer == "Save As…") _app.Answer("Save As", "Save");
        if (answer != "Cancel") _app.WaitFor(() => !_app.Document!.IsDirty, "saving");

        Assert.Equal(width, WidthOf(_b));
        var edited = _pictures.PathOf("b edited.png");
        Assert.Equal(answer == "Save As…", File.Exists(edited));
        if (File.Exists(edited)) Assert.Equal(20, WidthOf(edited));
    }

    [Fact]
    public void A_description_that_the_format_cannot_keep_opens_Save_As()
    {
        var path = _pictures.PathOf("scan.tif");
        using (var image = new MagickImage(MagickColors.Red, 12, 20))
        {
            image.SetProfile(new XmpProfile(Encoding.UTF8.GetBytes(
                "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\"><rdf:Description rdf:about=\"\" xmlns:xmp=\"http://ns.adobe.com/xap/1.0/\" xmp:Rating=\"4\"/></rdf:RDF></x:xmpmeta>")));
            image.Write(path);
        }

        _app.Open(path);
        _app.Start("rotateRight");
        _app.Start("save");
        Assert.Contains("cannot write to TIFF", _app.Answer("Save As", "Save"));
        var edited = _pictures.PathOf("scan edited.png");
        _app.WaitForPicture(edited);
        _app.WaitFor(() => !_app.Document!.IsDirty, "saving");
        Assert.Contains("Rating=\"4\"", Encoding.UTF8.GetString(ImageService.Load(edited).Xmp!));
        Assert.Equal(12, WidthOf(path));
    }

    // ---- Drawing --------------------------------------------------------------------------------------

    /// <summary>Opens a picture where every pixel differs, with a filled rectangle that covers whole pixels.</summary>
    private EditorDocument OpenWithShape()
    {
        var path = _pictures.PathOf("unique.png");
        ImageService.Save(Pictures.Unique(40, 30), path, new SaveOptions(ImageFormats.ForPath(path)!, 90, true), null);
        _app.Open(path);
        var doc = _app.Document!;
        _app.Do(() =>
        {
            var before = doc.Capture();
            doc.Layer.Add(DrawingTests.Shape(ShapeKind.Rectangle, 6, 5, 18, 13, true, 2));
            doc.Commit(before);
        });
        return doc;
    }

    [Theory]
    [InlineData("rotateRight", Turn.Right)]
    [InlineData("rotateLeft", Turn.Left)]
    [InlineData("flipH", Turn.FlipHorizontal)]
    [InlineData("flipV", Turn.FlipVertical)]
    public void Shapes_turn_with_the_picture(string action, Turn turn)
    {
        var doc = OpenWithShape();
        var drawn = _app.Get(doc.Flatten);
        _app.Start(action);
        _app.WaitFor(() => doc.Layer[0].Transform != Matrix.Identity, "the turn");
        Assert.Single(doc.Layer);
        Assert.Equal(Pictures.Pixels(ImageService.Turn(drawn, turn)), Pictures.Pixels(_app.Get(doc.Flatten)));
    }

    [Fact]
    public void Shapes_stay_in_place_when_the_picture_is_cropped()
    {
        var doc = OpenWithShape();
        var drawn = _app.Get(doc.Flatten);
        _app.Start("toolCrop");
        _app.WaitFor(() => _app.Canvas.Tool == CanvasTool.Crop, "the crop tool");
        _app.Do(() => typeof(ImageCanvas).GetProperty("CropArea")!.SetValue(_app.Canvas, new Rect(10.2, 7.9, 20, 15)));
        _app.Call("ApplyCrop");
        Assert.Equal(Pictures.Pixels(ImageService.Crop(drawn, new Int32Rect(10, 8, 20, 15))), Pictures.Pixels(_app.Get(doc.Flatten)));
        Assert.Equal(CanvasTool.Select, _app.Get(() => _app.Canvas.Tool));
    }

    [Fact]
    public void Saving_writes_the_shapes_into_the_picture()
    {
        var doc = OpenWithShape();
        var drawn = Pictures.Pixels(_app.Get(doc.Flatten));
        _app.Start("save");
        _app.WaitFor(() => !doc.IsDirty, "saving");
        Assert.Equal(drawn, Pictures.Pixels(ImageService.Load(_app.CurrentPath!).Bitmap));
        Assert.Single(doc.Layer); // still movable until another file is opened
    }

    [Fact]
    public void A_selected_shape_can_be_nudged_and_deleted()
    {
        var doc = OpenWithShape();
        _app.Do(() =>
        {
            var drawn = Pictures.Pixels(doc.Flatten());
            _app.Canvas.Select(doc.Layer[0]);
            for (var i = 0; i < 3; i++) _app.Canvas.NudgeSelected(1, 0);
            Assert.Equal(new Point(9, 5), doc.Layer[0].Transform.Transform(new Point(6, 5)));
            doc.Undo(); // the three nudges are one step
            Assert.Equal(drawn, Pictures.Pixels(doc.Flatten()));

            _app.Canvas.Select(doc.Layer[0]);
            _app.Canvas.DeleteSelected();
            Assert.Empty(doc.Layer);
            Assert.Null(_app.Canvas.Selected);
            doc.Undo();
            Assert.Equal(drawn, Pictures.Pixels(doc.Flatten()));
        });
    }

    [Fact]
    public void Zooming_keeps_the_point_under_the_mouse_and_has_limits()
    {
        _app.Open(_pictures.Add("large.png", 3000, 2000));
        _app.Do(() =>
        {
            var canvas = _app.Canvas;
            canvas.ZoomToFit();
            Assert.True(canvas is { IsFit: true, Zoom: < 1 });

            canvas.SetZoom(1);
            var mouse = new Point(200, 150);
            Point Under() { var m = canvas.ViewMatrix; m.Invert(); return m.Transform(mouse); }
            var before = Under();
            canvas.SetZoom(2, mouse);
            Assert.InRange((Under() - before).Length, 0, 1);

            for (var i = 0; i < 40; i++) canvas.ZoomStep(1);
            Assert.Equal(40, canvas.Zoom);
            for (var i = 0; i < 40; i++) canvas.ZoomStep(-1);
            Assert.Equal(0.01, canvas.Zoom);
        });
    }

    // ---- Mouse ----------------------------------------------------------------------------------------

    /// <summary>Opens a white picture at full size, picks a tool and returns the document.</summary>
    private EditorDocument OpenForMouse(CanvasTool tool, int width = 400, int height = 300)
    {
        _app.Open(_pictures.Add("white.png", width, height, 0xFFFFFFFF));
        _app.Do(() =>
        {
            _app.Canvas.SetZoom(1);
            _app.Canvas.Tool = tool;
            _app.Canvas.DrawFill = null;
        });
        return _app.Document!;
    }

    /// <summary>Presses, moves in two steps and releases, at points in the picture. One point is a click.</summary>
    private void Drag(Point from, Point? to = null, bool shift = false, int clicks = 1) => _app.Do(() =>
    {
        var m = _app.Canvas.ViewMatrix;
        _app.Canvas.Press(m.Transform(from), System.Windows.Input.MouseButton.Left, clicks);
        if (to is { } end)
        {
            _app.Canvas.MoveTo(m.Transform(from + (end - from) / 2), shift);
            _app.Canvas.MoveTo(m.Transform(end), shift);
        }

        _app.Canvas.FinishDrag();
    });

    private static void Near(Point expected, Point actual) => Assert.True((expected - actual).Length < 0.01, $"Expected {expected}, got {actual}");

    [Theory]
    [InlineData(CanvasTool.Rectangle, ShapeKind.Rectangle, 0)]
    [InlineData(CanvasTool.Ellipse, ShapeKind.Ellipse, 0)]
    [InlineData(CanvasTool.Line, ShapeKind.Line, 0)]
    [InlineData(CanvasTool.Arrow, ShapeKind.Arrow, 0)]
    [InlineData(CanvasTool.BlockArrow, ShapeKind.BlockArrow, 0)]
    [InlineData(CanvasTool.Pen, ShapeKind.Pen, 1)] // a click with a pen makes a dot
    [InlineData(CanvasTool.Marker, ShapeKind.Marker, 1)]
    public void Dragging_draws_a_shape_that_can_be_undone(CanvasTool tool, ShapeKind kind, int clickAdds)
    {
        var doc = OpenForMouse(tool);
        Drag(new Point(50, 40), new Point(150, 100));
        var shape = Assert.Single(doc.Layer);
        Assert.Equal(kind, shape.Kind);
        Near(new Point(50, 40), shape.A);
        Near(new Point(150, 100), shape.B);
        Assert.Equal(kind is ShapeKind.Pen or ShapeKind.Marker ? 3 : 1, shape.Points.Count);
        Assert.NotEqual(Pictures.Pixels(doc.Bitmap), Pictures.Pixels(_app.Get(doc.Flatten)));

        _app.Do(doc.Undo);
        Assert.Empty(doc.Layer);
        Drag(new Point(200, 200));
        Assert.Equal(clickAdds, doc.Layer.Count);
    }

    [Fact]
    public void Mouse_events_reach_the_tool_and_hold_the_mouse_until_released()
    {
        var doc = OpenForMouse(CanvasTool.Pen);
        _app.Do(() =>
        {
            System.Windows.Input.MouseButtonEventArgs Send(RoutedEvent routed)
            {
                var e = new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount, System.Windows.Input.MouseButton.Left) { RoutedEvent = routed };
                _app.Canvas.RaiseEvent(e);
                return e;
            }

            Assert.True(Send(UIElement.MouseDownEvent).Handled);
            Assert.True(_app.Canvas.IsMouseCaptured);
            Assert.True(Send(UIElement.MouseUpEvent).Handled);
            Assert.False(_app.Canvas.IsMouseCaptured);
        });
        Assert.Single(doc.Layer);
    }

    [Theory]
    [InlineData(CanvasTool.Rectangle, 150, 140)]
    [InlineData(CanvasTool.Line, 132.46, 122.46)] // the length of the drag, at 45°
    public void Shift_draws_squares_and_straight_lines(CanvasTool tool, double x, double y)
    {
        var doc = OpenForMouse(tool);
        Drag(new Point(50, 40), new Point(150, 100), shift: true);
        Near(new Point(x, y), doc.Layer[0].B);
    }

    [Fact]
    public void Drawing_shows_a_hidden_layer_again()
    {
        var doc = OpenForMouse(CanvasTool.Pen);
        _app.Do(() => doc.LayerVisible = false);
        Drag(new Point(50, 40), new Point(150, 100));
        Assert.True(doc.LayerVisible);
    }

    [Fact]
    public void A_shape_can_be_dragged_and_resized()
    {
        var doc = OpenForMouse(CanvasTool.Rectangle);
        Drag(new Point(50, 40), new Point(150, 100));
        _app.Do(() => _app.Canvas.Tool = CanvasTool.Select);

        Drag(new Point(100, 40), new Point(130, 60)); // by its top edge
        var shape = Assert.Single(doc.Layer);
        Assert.Same(shape, _app.Canvas.Selected);
        Near(new Point(80, 60), shape.Transform.Transform(shape.A));

        Drag(new Point(180, 120), new Point(200, 160)); // by its bottom right corner
        Near(new Point(80, 60), shape.Transform.Transform(shape.A));
        Near(new Point(200, 160), shape.Transform.Transform(shape.B));

        _app.Do(doc.Undo);
        _app.Do(doc.Undo);
        shape = Assert.Single(doc.Layer);
        Near(new Point(150, 100), shape.Transform.Transform(shape.B));

        Drag(new Point(300, 250)); // next to it
        Assert.Null(_app.Canvas.Selected);
    }

    [Fact]
    public void Dragging_selects_what_to_crop_and_a_double_click_crops_it()
    {
        OpenForMouse(CanvasTool.Crop);
        Drag(new Point(50, 40), new Point(150, 100));
        Assert.Equal(new Int32Rect(50, 40, 100, 60), _app.Get(() => _app.Canvas.CropPixels));
        Drag(new Point(100, 70), new Point(900, 80)); // moves it, but not out of the picture
        Assert.Equal(new Int32Rect(300, 50, 100, 60), _app.Get(() => _app.Canvas.CropPixels));
        Drag(new Point(20, 20), new Point(120, 20)); // a selection without a height
        Assert.Equal(new Int32Rect(0, 0, 400, 300), _app.Get(() => _app.Canvas.CropPixels));

        Drag(new Point(50, 40), new Point(150, 100));
        Drag(new Point(100, 70), clicks: 2);
        Assert.Equal((100, 60), (_app.Document!.Width, _app.Document.Height));
    }

    [Fact]
    public void A_large_picture_can_be_dragged_up_to_its_edge()
    {
        OpenForMouse(CanvasTool.Select, 3000, 2000);
        Point Corner() => _app.Get(() => _app.Canvas.ViewMatrix.Transform(new Point(0, 0)));
        var before = Corner();
        var middle = new Point(1500, 1000);
        Drag(middle, middle + new Vector(-60, 30));
        var moved = _app.Get(() => _app.Canvas.ViewMatrix.Transform(new Vector(-60, 30))); // less on a screen with scaling
        Assert.InRange((Corner() - before - moved).Length, 0, 1);
        Drag(middle, middle + new Vector(9000, 9000));
        Assert.Equal(new Point(0, 0), Corner());
        Assert.False(_app.Document!.IsDirty);
    }

    [Fact]
    public void Typed_text_becomes_a_shape()
    {
        var doc = OpenForMouse(CanvasTool.Text);
        Drag(new Point(50, 100));
        _app.Do(() => ((System.Windows.Controls.Canvas)_app.Window.FindName("TextHost")).Children.OfType<System.Windows.Controls.TextBox>().Single().Text = "Hello");
        _app.Call("CommitTextEdit");
        Assert.Equal("Hello", Assert.Single(doc.Layer).Text);
        Assert.NotEqual(Pictures.Pixels(doc.Bitmap), Pictures.Pixels(_app.Get(doc.Flatten)));

        // An empty text leaves nothing behind
        Drag(new Point(50, 250));
        _app.Call("CommitTextEdit");
        Assert.Single(doc.Layer);
    }

    private static void Click(System.Windows.Controls.Panel dots, Color? color) =>
        dots.Children.Cast<FrameworkElement>().Single(d => (Color?)d.Tag == color).RaiseEvent(
            new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent });

    [Fact]
    public void The_fill_of_a_drawn_shape_can_be_changed_apart_from_its_border()
    {
        var doc = OpenForMouse(CanvasTool.Rectangle);
        var before = _app.Get(() => _app.Canvas.DrawColor);
        try
        {
            Drag(new Point(50, 40), new Point(150, 100));
            _app.Do(() =>
            {
                _app.Canvas.Tool = CanvasTool.Select;
                _app.Canvas.Select(doc.Layer[0]);
                Click(_app.Part<System.Windows.Controls.Panel>("FillSwatches"), Color.FromRgb(0xFF, 0xDD, 0x33));
                Click(_app.Part<System.Windows.Controls.Panel>("Swatches"), Color.FromRgb(0x35, 0x74, 0xF0));
            });
            Assert.Equal((Color.FromRgb(0x35, 0x74, 0xF0), Color.FromRgb(0xFF, 0xDD, 0x33)), (doc.Layer[0].Color, doc.Layer[0].Fill));
            Assert.Equal("#FFFFDD33", App.Settings.FillColor);
            Assert.Equal(0xFFFFDD33, Pictures.Pixel(_app.Get(doc.Flatten), 100, 70));

            _app.Do(() => Click(_app.Part<System.Windows.Controls.Panel>("FillSwatches"), null));
            Assert.Null(doc.Layer[0].Fill);
            Assert.Null(App.Settings.FillColor);
        }
        finally
        {
            _app.Do(() => { _app.Canvas.DrawColor = before; _app.Canvas.DrawFill = null; });
            (App.Settings.FillColor, App.Settings.DrawColor) = (null, before.ToString());
        }
    }

    [Fact]
    public void A_click_places_an_emoji_and_a_drag_gives_it_a_size()
    {
        var doc = OpenForMouse(CanvasTool.Emoji);
        Drag(new Point(100, 100));
        Drag(new Point(300, 200), new Point(260, 180)); // up and to the left
        Assert.Equal(2, doc.Layer.Count);
        Assert.All(doc.Layer, a => Assert.Equal(ShapeKind.Picture, a.Kind));
        Near(new Point(68, 68), doc.Layer[0].A);
        Near(new Point(132, 132), doc.Layer[0].B);
        Near(new Point(260, 160), doc.Layer[1].A);
        Near(new Point(300, 200), doc.Layer[1].B);
        _app.Do(doc.Undo);
        Assert.Single(doc.Layer);
    }

    /// <summary>Where the round handle is, in the picture.</summary>
    private Point RotateHandle() => _app.Get(() =>
    {
        var place = ((Point Edge, Point Handle)?)typeof(ImageCanvas).GetMethod("RotateHandle", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(_app.Canvas, null);
        var m = _app.Canvas.ViewMatrix;
        m.Invert();
        return m.Transform(place!.Value.Handle);
    });

    [Fact]
    public void A_drawn_shape_is_selected_and_can_be_changed_without_leaving_the_tool()
    {
        var doc = OpenForMouse(CanvasTool.Rectangle);
        Drag(new Point(100, 100), new Point(200, 160));
        var shape = Assert.Single(doc.Layer);
        Assert.Same(shape, _app.Get(() => _app.Canvas.Selected));

        Drag(new Point(200, 160), new Point(220, 180)); // its corner
        Near(new Point(220, 180), shape.B);
        Drag(new Point(100, 120), new Point(110, 130)); // its border
        Near(new Point(110, 110), shape.Transform.Transform(shape.A));
        Assert.Single(doc.Layer);

        Drag(new Point(250, 200), new Point(300, 250)); // elsewhere: a new one
        Assert.Equal(2, doc.Layer.Count);
        Assert.Same(doc.Layer[1], _app.Get(() => _app.Canvas.Selected));
        Drag(new Point(150, 150)); // a click selects the first again
        Assert.Same(shape, _app.Get(() => _app.Canvas.Selected));
        Assert.Equal(2, doc.Layer.Count);
    }

    [Theory]
    [InlineData(CanvasTool.Rectangle)]
    [InlineData(CanvasTool.Ellipse)]
    [InlineData(CanvasTool.BlockArrow)]
    public void A_shape_without_a_fill_can_be_selected_by_its_inside(CanvasTool tool)
    {
        var doc = OpenForMouse(tool);
        Drag(new Point(50, 100), new Point(250, tool == CanvasTool.BlockArrow ? 100 : 200));
        _app.Do(() => { _app.Canvas.Tool = CanvasTool.Select; _app.Canvas.Select(null); });
        Drag(new Point(150, tool == CanvasTool.BlockArrow ? 100 : 150));
        Assert.Same(doc.Layer[0], _app.Get(() => _app.Canvas.Selected));
        Drag(new Point(380, 280));
        Assert.Null(_app.Get(() => _app.Canvas.Selected));
    }

    [Fact]
    public void Dragging_the_middle_of_a_selected_line_bends_it_in_one_undo_step()
    {
        var doc = OpenForMouse(CanvasTool.Arrow);
        Drag(new Point(100, 200), new Point(300, 200));
        Drag(new Point(200, 200), new Point(200, 120));
        Near(new Point(200, 120), Assert.Single(doc.Layer).Handles[Annotation.BendHandle]);
        Drag(new Point(200, 120), new Point(210, 197)); // close to straight
        Assert.Equal(default, doc.Layer[0].Bend);
        _app.Do(doc.Undo);
        Near(new Point(200, 120), doc.Layer[0].Handles[Annotation.BendHandle]);
        _app.Do(doc.Undo);
        Assert.Equal(default, Assert.Single(doc.Layer).Bend);
    }

    [Fact]
    public void A_short_line_is_moved_by_its_middle()
    {
        var doc = OpenForMouse(CanvasTool.Line);
        Drag(new Point(100, 100), new Point(130, 100));
        Drag(new Point(115, 100), new Point(115, 150));
        var line = Assert.Single(doc.Layer);
        Assert.Equal(default, line.Bend);
        Near(new Point(100, 150), line.Transform.Transform(line.A));
    }

    [Fact]
    public void The_round_handle_turns_a_shape_around_its_middle()
    {
        var doc = OpenForMouse(CanvasTool.Rectangle);
        Drag(new Point(100, 130), new Point(200, 170));
        var shape = doc.Layer[0];
        var middle = new Point(150, 150);
        var handle = RotateHandle();
        Assert.True((handle - middle).Length > 20);

        // A quarter turn: the handle goes to the side
        var arm = handle - middle;
        Drag(handle, middle + new Vector(-arm.Y, arm.X));
        Near(middle, shape.Transform.Transform(new Point(150, 150)));
        Near(new Point(170, 100), shape.Transform.Transform(new Point(100, 130)));
        Assert.Single(doc.Layer);

        _app.Do(doc.Undo);
        Assert.Equal(Matrix.Identity, doc.Layer[0].Transform);
    }

    [Fact]
    public void Shift_turns_in_steps_of_fifteen_degrees()
    {
        var doc = OpenForMouse(CanvasTool.Emoji);
        Drag(new Point(200, 150));
        var handle = RotateHandle();
        var middle = new Point(200, 150);
        var turn = new Matrix();
        turn.Rotate(40);
        Drag(handle, middle + turn.Transform(handle - middle), shift: true);
        var x = doc.Layer[0].Transform.Transform(new Vector(1, 0));
        Assert.Equal(45, Math.Atan2(x.Y, x.X) * 180 / Math.PI, 0.001);
    }

    [Fact]
    public void Strokes_do_not_get_in_the_way_of_the_next_one()
    {
        var doc = OpenForMouse(CanvasTool.Pen);
        Drag(new Point(50, 50), new Point(150, 50));
        Assert.Null(_app.Get(() => _app.Canvas.Selected));
        Drag(new Point(100, 50), new Point(100, 100));
        Assert.Equal(2, doc.Layer.Count);
    }

    [Fact]
    public void A_click_beside_a_text_ends_typing_and_selects_it()
    {
        var doc = OpenForMouse(CanvasTool.Text);
        Drag(new Point(50, 100));
        var boxes = _app.Get(() => (System.Windows.Controls.Canvas)_app.Window.FindName("TextHost"));
        _app.Do(() => boxes.Children.OfType<System.Windows.Controls.TextBox>().Single().Text = "Hello");
        Drag(new Point(300, 250));
        var text = Assert.Single(doc.Layer);
        Assert.Equal(0, _app.Get(() => boxes.Children.Count));
        Assert.Same(text, _app.Get(() => _app.Canvas.Selected));

        var middle = _app.Get(() => text.LocalBounds.TopLeft + (text.LocalBounds.BottomRight - text.LocalBounds.TopLeft) / 2);
        Drag(middle, middle + new Vector(40, 30)); // moves it
        Near(new Point(40, 30), text.Transform.Transform(new Point(0, 0)));
        Drag(middle + new Vector(40, 30)); // a click edits it
        Assert.Equal(1, _app.Get(() => boxes.Children.Count));
        _app.Call("CancelTextEdit");
    }
}
