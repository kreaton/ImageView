using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using ImageMagick;
using ImageView.Core;
using ImageView.Dialogs;

namespace ImageView.Tests;

/// <summary>Writing changed copies of many files to another folder.</summary>
public sealed class BatchExportTests : IDisposable
{
    private readonly Pictures _pictures = new();
    private string Out => Directory.CreateDirectory(_pictures.PathOf("out")).FullName;

    public void Dispose() => _pictures.Dispose();

    private BatchResult Run(BatchOptions options, params string[] files) => BatchExport.Run(BatchExport.Plan(files, Out, options, true), options);
    private string[] Names(BatchOptions options, bool replace, params string[] files) =>
        BatchExport.Plan(files, Out, options, replace).Select(f => Path.GetRelativePath(Out, f.Target)).ToArray();
    private static (int, int) SizeOf(string path) => ImageService.Load(path).Bitmap is var b ? (b.PixelWidth, b.PixelHeight) : default;

    [Fact]
    public void Files_keep_their_names_or_get_a_name_and_a_number()
    {
        string[] files = [@"D:\x\b.JPG", @"D:\x\a.1.png"];
        Assert.Equal(["b.JPG", "a.1.png"], Names(new(), true, files));
        Assert.Equal(["009-b.JPG", "010-a.1.png"], Names(new() { FirstNumber = 9 }, true, files));
        Assert.Equal(["Trip-9.JPG", "Trip-10.png"], Names(new() { Name = "Trip", FirstNumber = 9, Digits = 1 }, true, files));
    }

    [Fact]
    public void No_two_files_get_the_same_name()
    {
        // A changed HEIC is written as JPEG, which can meet a JPEG of that name
        string[] files = [@"D:\x\a.heic", @"D:\x\a.jpg"];
        Assert.Equal(["a.heic", "a.jpg"], Names(new(), true, files));
        Assert.Equal(["a.jpg", "a (2).jpg"], Names(new() { ResizePercent = 50 }, true, files));

        File.WriteAllText(Path.Combine(Out, "a.jpg"), "");
        Assert.Equal(["a (2).jpg", "a (3).jpg"], Names(new() { ResizePercent = 50 }, false, files));
    }

    [Theory]
    [InlineData(50, 20, 10)]
    [InlineData(12.5, 5, 2)]
    [InlineData(200, 80, 40)]
    [InlineData(1, 1, 1)]
    public void Pictures_are_resized_and_the_originals_stay(double percent, int width, int height)
    {
        var file = _pictures.Add("a.jpg");
        var before = File.ReadAllBytes(file);
        var result = Run(new() { ResizePercent = percent }, file);
        Assert.Equal((1, 0, 0, false), (result.Exported, result.Unchanged.Count, result.Errors.Count, result.Cancelled));
        Assert.Equal((width, height), SizeOf(Path.Combine(Out, "a.jpg")));
        Assert.Equal(before, File.ReadAllBytes(file));
    }

    [Fact]
    public void Without_a_change_the_file_is_copied_as_it_is()
    {
        var plain = _pictures.Add("a.jpg");
        Run(new() { Name = "New", FirstNumber = 1 }, plain);
        Assert.Equal(File.ReadAllBytes(plain), File.ReadAllBytes(Path.Combine(Out, "New-001.jpg")));
        Run(new() { RedEye = true }, plain); // there are none in it
        Assert.Equal(File.ReadAllBytes(plain), File.ReadAllBytes(Path.Combine(Out, "a.jpg")));
    }

    [Fact]
    public void Camera_data_comes_along()
    {
        var file = _pictures.PathOf("camera.jpg");
        using (var image = new MagickImage(MagickColors.Teal, 40, 20))
        {
            var exif = new ExifProfile();
            exif.SetValue(ExifTag.Model, "Test camera");
            image.SetProfile(exif);
            image.Write(file);
        }

        Run(new() { ResizePercent = 50 }, file);
        using var result = new MagickImage(Path.Combine(Out, "camera.jpg"));
        Assert.Equal("Test camera", result.GetExifProfile()!.GetValue(ExifTag.Model)!.Value);
    }

    [Fact]
    public void Red_eyes_are_removed_and_the_light_is_adjusted()
    {
        if (!Windows.Media.FaceAnalysis.FaceDetector.IsSupported) return; // some Windows Server versions
        var (pixels, width, height) = RedEyeTests.WithRedEyes(1);
        var file = _pictures.PathOf("face.png");
        ImageService.Save(ImageService.FromPixels(pixels, width, height, true), file, new SaveOptions(ImageFormats.ForPath(file)!, 90, true), null);

        Run(new() { RedEye = true }, file);
        var eyes = ImageService.GetPixels(ImageService.Load(Path.Combine(Out, "face.png")).Bitmap);
        foreach (var (x, y) in RedEyeTests.Eyes)
        {
            Assert.True(RedEyeTests.ReddestNear(pixels, width, x, y, 3) > 150);
            Assert.True(RedEyeTests.ReddestNear(eyes, width, x, y, 3) < 60);
        }

        Run(new() { RedEye = true, AutoAdjust = true }, file);
        var adjuster = new PhotoAdjuster(eyes, width, height);
        Assert.False(adjuster.Suggest().IsNeutral);
        Assert.Equal(adjuster.Render(adjuster.Suggest()), ImageService.GetPixels(ImageService.Load(Path.Combine(Out, "face.png")).Bitmap));
    }

    [Fact]
    public void Files_with_several_pages_are_copied_whole_and_named()
    {
        var file = _pictures.PathOf("pages.tif");
        using (var pages = new MagickImageCollection { new MagickImage(MagickColors.Red, 30, 20), new MagickImage(MagickColors.Blue, 30, 20) })
            pages.Write(file);
        var result = Run(new() { ResizePercent = 50 }, file);
        Assert.Equal(["pages.tif"], result.Unchanged);
        Assert.Equal(File.ReadAllBytes(file), File.ReadAllBytes(Path.Combine(Out, "pages.tif")));
    }

    [Fact]
    public void A_broken_file_does_not_stop_the_others()
    {
        var broken = _pictures.PathOf("a.png");
        File.WriteAllText(broken, "not a picture");
        var result = Run(new() { ResizePercent = 50 }, broken, _pictures.PathOf("gone.png"), _pictures.Add("c.png"));
        Assert.Equal(1, result.Exported);
        Assert.Equal(2, result.Errors.Count);
        Assert.StartsWith("a.png: ", result.Errors[0]);
        Assert.Equal(["c.png"], Directory.GetFiles(Out).Select(Path.GetFileName));
    }

    [Fact]
    public void Stopping_finishes_the_current_file_only()
    {
        using var cancel = new CancellationTokenSource();
        string[] files = [_pictures.Add("a.png"), _pictures.Add("b.png"), _pictures.Add("c.png")];
        var result = BatchExport.Run(BatchExport.Plan(files, Out, new(), true), new(), i => { if (i == 1) cancel.Cancel(); }, cancel.Token);
        Assert.Equal((2, true), (result.Exported, result.Cancelled));
        Assert.Equal(2, Directory.GetFiles(Out).Length);
    }
}

/// <summary>The check boxes in the file list, and the dialog.</summary>
[Collection("window")]
public sealed class BatchWindowTests : IDisposable
{
    private const string Title = "Export Files";
    private readonly AppWindow _app;
    private readonly Pictures _pictures = new();
    private string _a = "", _b = "", _c = "";

    public BatchWindowTests(AppWindow app)
    {
        _app = app;
        _app.Reset();
        (_a, _b, _c) = (_pictures.Add("a.png", 40), _pictures.Add("b.png", 60), _pictures.Add("c.png", 80));
        File.WriteAllText(_pictures.PathOf("notes.txt"), "text");
        _app.Open(_a);
    }

    public void Dispose()
    {
        _app.Reset();
        _pictures.Dispose();
    }

    private string[] Checked => _app.Get(() => _app.Part<ListBox>("FileList").Items.Cast<FileItem>().Where(i => i.IsChecked).Select(i => i.Name).ToArray());
    private bool? All => _app.Get(() => _app.Part<CheckBox>("CheckAllBox").IsChecked);
    private Button Export => _app.Part<Button>("ExportButton");

    private CheckBox BoxOf(string file)
    {
        var list = _app.Part<ListBox>("FileList");
        list.UpdateLayout();
        return AppWindow.Inside<CheckBox>(list.ItemContainerGenerator.ContainerFromItem(list.Items.Cast<FileItem>().Single(i => i.Path == file))).Single();
    }

    /// <summary>A click with the mouse, from the press on.</summary>
    private void ClickBox(string file) => _app.Do(() =>
    {
        var box = BoxOf(file);
        foreach (var what in new[] { Mouse.PreviewMouseDownEvent, Mouse.PreviewMouseUpEvent })
        {
            var e = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = what };
            box.RaiseEvent(e);
            Assert.False(e.Handled, "The list must leave the click to the check box");
        }

        Toggle(box);
    });

    /// <summary>What a click, the keyboard and a screen reader all come down to.</summary>
    private static void Toggle(CheckBox box) => ((IToggleProvider)new CheckBoxAutomationPeer(box)).Toggle();

    [Fact]
    public void A_check_box_selects_a_file_without_opening_it()
    {
        Assert.Equal(Visibility.Collapsed, _app.Get(() => Export.Visibility));
        ClickBox(_c);
        Assert.Equal(["c.png"], Checked);
        Assert.Equal(_a, _app.CurrentPath);
        Assert.Null(All);
        Assert.Equal((Visibility.Visible, "Export 1 file…"), _app.Get(() => (Export.Visibility, (string)Export.Content)));
        Assert.Equal(Visibility.Hidden, _app.Get(() => BoxOf(_pictures.PathOf("notes.txt")).Visibility));

        ClickBox(_c);
        Assert.Equal([], Checked);
        Assert.False(All);
    }

    [Fact]
    public void Select_all_takes_the_pictures_and_then_none()
    {
        _app.Start("check");
        _app.WaitFor(() => Checked.Length == 1, "the first selection");
        void ClickAll() => _app.Do(() => Toggle(_app.Part<CheckBox>("CheckAllBox")));
        ClickAll();
        Assert.Equal(["a.png", "b.png", "c.png"], Checked);
        Assert.True(All);
        ClickAll();
        Assert.Equal([], Checked);
        Assert.False(All);
    }

    [Fact]
    public void The_selection_stays_when_the_folder_changes()
    {
        ClickBox(_b);
        _pictures.Add("aa.png");
        _app.Start("refresh");
        _app.WaitFor(() => _app.Files.Contains("aa.png"), "the new file");
        Assert.Equal(["b.png"], Checked);

        ClickBox(_a);
        _app.Start("rename");
        _app.Answer("Rename File", "Rename", "Input", "z.png");
        _app.WaitForPicture(_pictures.PathOf("z.png"));
        Assert.Equal(["b.png", "z.png"], Checked);
    }

    private void CtrlPress(string file, RoutedEvent what) => Press(ModifierKeys.Control, file, what);

    private void Press(ModifierKeys keys, string file, RoutedEvent what) => _app.Do(() =>
    {
        _app.Window.HeldKeys = () => keys;
        try
        {
            var e = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = what };
            BoxOf(file).RaiseEvent(e);
            Assert.True(e.Handled); // or the check box would switch it back
        }
        finally
        {
            _app.Window.HeldKeys = () => Keyboard.Modifiers;
        }
    });

    private void DragTo(int index) => _app.Do(() => typeof(MainWindow)
        .GetMethod("ExtendChecks", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(_app.Window, [index]));

    [Fact]
    public void Dragging_with_ctrl_selects_the_files_it_passes() => _app.Do(() => // at once, or the app notices that no button is really down
    {
        CtrlPress(_a, Mouse.PreviewMouseDownEvent);
        Assert.Equal(["a.png"], Checked);
        DragTo(3); // the text file below the pictures
        Assert.Equal(["a.png", "b.png", "c.png"], Checked);
        DragTo(1); // and back
        Assert.Equal(["a.png", "b.png"], Checked);
        CtrlPress(_b, Mouse.PreviewMouseUpEvent);
        DragTo(2); // too late
        Assert.Equal(["a.png", "b.png"], Checked);
        Assert.Equal(_a, _app.CurrentPath);

        // From a selected file it deselects
        CtrlPress(_b, Mouse.PreviewMouseDownEvent);
        DragTo(0);
        CtrlPress(_a, Mouse.PreviewMouseUpEvent);
        Assert.Equal([], Checked);
    });

    [Fact]
    public void A_click_with_shift_selects_from_the_last_file_to_this_one() => _app.Do(() =>
    {
        void Click(ModifierKeys keys, string file)
        {
            Press(keys, file, Mouse.PreviewMouseDownEvent);
            Press(keys, file, Mouse.PreviewMouseUpEvent);
        }

        Click(ModifierKeys.Shift, _b); // from the open file
        Assert.Equal(["a.png", "b.png"], Checked);
        Click(ModifierKeys.Control, _a);
        Click(ModifierKeys.Control, _b);
        Assert.Equal([], Checked);
        Click(ModifierKeys.Shift, _c); // from the one clicked last
        Assert.Equal(["b.png", "c.png"], Checked);
        Click(ModifierKeys.Shift, _a); // and from there again
        Assert.Equal(["a.png", "b.png", "c.png"], Checked);
    });

    [Fact]
    public void After_going_to_another_file_shift_selects_from_there()
    {
        ClickBox(_a);
        _app.Start("last");
        _app.WaitFor(() => _app.CurrentPath!.EndsWith("notes.txt"), "the last file");
        _app.Start("prev");
        _app.WaitForPicture(_c);
        Press(ModifierKeys.Shift, _b, Mouse.PreviewMouseDownEvent);
        Press(ModifierKeys.Shift, _b, Mouse.PreviewMouseUpEvent);
        Assert.Equal(["a.png", "b.png", "c.png"], Checked);
        ClickBox(_a);
        Assert.Equal(["b.png", "c.png"], Checked);
    }

    [Fact]
    public void The_arrow_keys_select_while_shift_is_down()
    {
        void Step(string action, string file)
        {
            _app.Start(action);
            _app.WaitForPicture(file);
        }

        void ReleaseShift() => _app.Do(() => _app.Window.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
            PresentationSource.FromVisual(_app.Window)!, 0, Key.LeftShift) { RoutedEvent = Keyboard.PreviewKeyUpEvent }));

        Step("checkNext", _b);
        Assert.Equal(["a.png", "b.png"], Checked);
        Step("checkNext", _c);
        Assert.Equal(["a.png", "b.png", "c.png"], Checked);
        Step("checkPrev", _b);
        Assert.Equal(["a.png", "b.png"], Checked);

        ReleaseShift();
        Step("next", _c);
        Assert.Equal(["a.png", "b.png"], Checked);
        Step("prev", _b);
        Step("prev", _a);
        ReleaseShift();
        Step("checkNext", _b); // a new range keeps what was selected before
        Step("checkPrev", _a);
        Assert.Equal(["a.png", "b.png"], Checked);
    }

    [Theory]
    [InlineData("Save")]
    [InlineData("Don't Save")]
    public void Both_files_are_selected_when_there_are_changes_to_ask_about(string answer)
    {
        _app.Start("flipH");
        _app.WaitFor(() => _app.Document!.IsDirty, "the edit");
        _app.Start("checkNext");
        _app.Answer("Save changes?", answer);
        _app.WaitForPicture(_b);
        _app.WaitFor(() => Checked.Length == 2, "the selection");
        Assert.Equal(["a.png", "b.png"], Checked);
    }

    private static T Part<T>(Window dialog, string name) => (T)dialog.FindName(name);

    private static void Check(Window dialog, string name) => Toggle(Part<CheckBox>(dialog, name));

    [Fact]
    public void The_selected_files_are_exported_to_a_new_folder()
    {
        ClickBox(_b);
        ClickBox(_c);
        _app.Start("export");
        _app.Look(Title, d =>
        {
            Assert.Equal(_pictures.PathOf("Export"), Part<TextBox>(d, "FolderBox").Text);
            Assert.Equal("This folder will be created.", Part<TextBlock>(d, "FolderNote").Text);
            Check(d, "ResizeCheck");
            Check(d, "RenameCheck");
            Assert.True(Part<CheckBox>(d, "NumberCheck").IsChecked); // two files cannot have one name
            Assert.False(Part<CheckBox>(d, "NumberCheck").IsEnabled);
            Part<TextBox>(d, "NameBox").Text = "Trip";
            Part<TextBox>(d, "StartBox").Text = "7";
            Assert.Equal("New names: Trip-007.png, Trip-008.png", Part<TextBlock>(d, "NamePreview").Text);
            return true;
        });
        _app.Answer(Title, "Export");
        _app.WaitFor(() => _app.Part<TextBlock>("ToastText").Text.StartsWith("Exported 2 files"), "the end of the export");
        Assert.Equal(["Trip-007.png", "Trip-008.png"], Directory.GetFiles(_pictures.PathOf("Export")).Select(Path.GetFileName).Order());
        Assert.Equal(30, ImageService.Load(_pictures.PathOf(@"Export\Trip-007.png")).Bitmap.PixelWidth);
        Assert.Equal(40, ImageService.Load(_pictures.PathOf(@"Export\Trip-008.png")).Bitmap.PixelWidth);

        // Once more: what is there is not replaced without asking
        _app.Start("export");
        _app.Answer(Title, "Export", "FolderBox", _pictures.PathOf("Export"));
        _app.WaitFor(() => Directory.GetFiles(_pictures.PathOf("Export")).Length == 4, "the files with their own names");
        _app.WaitFor(() => Application.Current.Windows.Cast<Window>().All(w => w.Title != Title || !w.IsVisible), "the dialog to close");
        _app.Start("export");
        _app.Answer(Title, "Export");
        _app.Answer("Files already exist", "Keep both");
        _app.WaitFor(() => File.Exists(_pictures.PathOf(@"Export\c (2).png")), "the second copies");
    }

    [Theory]
    [InlineData("FolderBox", "here", null, "Enter a full folder path, such as D:\\Photos.")]
    [InlineData("FolderBox", "", null, "Choose another folder than the one the files are in.")]
    [InlineData("PercentBox", "0", "ResizeCheck", "Enter a size from 1 to 400 %.")]
    [InlineData("NameBox", " ", "RenameCheck", "Enter the new name.")]
    [InlineData("NameBox", "a:b", "RenameCheck", "That file name is not valid.")]
    [InlineData("StartBox", "-1", "NumberCheck", "Enter the first number, 0 or higher.")]
    public void Wrong_input_is_explained_and_nothing_is_written(string box, string text, string? check, string message)
    {
        _app.Start("checkAll");
        _app.Start("export");
        _app.Look(Title, d => { if (check != null) Check(d, check); return true; });
        _app.Answer(Title, "Export", box, box == "FolderBox" && text == "" ? _pictures.Folder + "\\" : text);
        Assert.Equal(message, _app.Look(Title, d => Part<TextBlock>(d, "Error").Text));
        Assert.Empty(Directory.GetDirectories(_pictures.Folder));
        _app.Answer(Title, "Cancel");
    }

    [Fact]
    public void Unsaved_changes_of_a_selected_file_are_settled_first()
    {
        ClickBox(_a);
        _app.Start("flipH");
        _app.WaitFor(() => _app.Document!.IsDirty, "the edit");
        _app.Start("export");
        _app.Answer("Save changes?", "Cancel");
        Assert.True(_app.Document!.IsDirty);
        _app.Start("export");
        _app.Answer("Save changes?", "Save");
        _app.Answer(Title, "Cancel");
        Assert.False(_app.Document!.IsDirty);
    }

    [Fact]
    public void Cancel_during_the_export_stops_it_and_closes_the_dialog()
    {
        for (var i = 0; i < 40; i++) File.Copy(Pictures.Sample("astronaut.png"), _pictures.PathOf($"photo{i}.png"));
        _app.Start("refresh");
        _app.WaitFor(() => _app.Files.Length == 44, "the files");
        _app.Start("checkAll");
        _app.Start("export");
        _app.Look(Title, d => { Check(d, "AdjustCheck"); return true; });
        _app.Answer(Title, "Export");
        _app.Answer(Title, "Cancel");
        _app.WaitFor(() => _app.Part<TextBlock>("ToastText").Text.StartsWith("Stopped."), "the export to stop");
        Assert.InRange(Directory.GetFiles(_pictures.PathOf("Export")).Length, 1, 42);
    }
}
