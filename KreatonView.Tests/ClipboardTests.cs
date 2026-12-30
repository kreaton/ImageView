using System.Collections.Specialized;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using KreatonView.Core;
using KreatonView.Drawing;

namespace KreatonView.Tests;

/// <summary>Copying the picture or its path, and pasting pictures and files.</summary>
[Collection("window")]
public sealed class ClipboardTests : IDisposable
{
    private readonly AppWindow _app;
    private readonly Pictures _pictures = new();

    public ClipboardTests(AppWindow app)
    {
        _app = app;
        _app.Reset();
    }

    public void Dispose()
    {
        _app.Reset();
        _pictures.Dispose();
    }

    private TestClipboard Clip => _app.Get(() => (TestClipboard)_app.Window.SystemClipboard);

    private void Put(Action<DataObject> fill) => _app.Do(() =>
    {
        var data = new DataObject();
        fill(data);
        ((TestClipboard)_app.Window.SystemClipboard).Data = data;
    });

    private void WaitForMessage(string text) => _app.WaitFor(() => _app.Part<TextBlock>("ToastText").Text.Contains(text), $"the message “{text}”");
    private void WaitForPasted() => _app.WaitFor(() => _app.CurrentPath == null && _app.Document != null, "the pasted picture");

    private static BitmapSource WithAlpha(int width, int height, params uint[] pixels)
    {
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>Blue, green, red and alpha of every pixel; the colour of an invisible pixel does not count.</summary>
    private static uint[] Raw(BitmapSource bitmap)
    {
        var pixels = new uint[bitmap.PixelWidth * bitmap.PixelHeight];
        new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0).CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
        return pixels.Select(p => p >> 24 == 0 ? 0 : p).ToArray();
    }

    // ---- Copy -----------------------------------------------------------------------------------------

    [Fact]
    public void Copying_takes_the_shapes_along_in_both_formats()
    {
        _app.Open(_pictures.Add("a.png"));
        var doc = _app.Document!;
        _app.Do(() =>
        {
            var before = doc.Capture();
            doc.Layer.Add(DrawingTests.Shape(ShapeKind.Rectangle, 5, 5, 15, 15, true, 2));
            doc.Commit(before);
        });
        var drawn = Pictures.Pixels(_app.Get(doc.Flatten));
        Assert.Contains(0xFFFF0000, drawn);

        _app.Start("copy");
        WaitForMessage("Image copied");
        _app.Do(() =>
        {
            Assert.Equal(drawn, Pictures.Pixels(Clip.Data.GetImage()!));
            Assert.Equal(drawn, Pictures.Pixels(ImageService.FromBytes(((MemoryStream)Clip.Data.GetData("PNG")!).ToArray())));
        });
        Assert.Single(doc.Layer); // the shapes themselves stay movable
    }

    [Fact]
    public void The_path_of_the_file_can_be_copied()
    {
        var path = _pictures.Add("a.png");
        _app.Open(path);
        _app.Start("copyPath");
        WaitForMessage("Copied: ");
        Assert.Equal(path, _app.Get(() => Clip.Data.GetText()));
    }

    [Theory]
    [InlineData("copy")]
    [InlineData("paste")]
    public void A_clipboard_that_is_in_use_gives_a_message(string action)
    {
        _app.Open(_pictures.Add("a.png"));
        Clip.InUse = true;
        if (action == "copy")
        {
            // Copying is a plain command, so its failure goes to the handler for the whole app.
            Assert.Contains("in use by another app", _app.Fails(action).Message);
        }
        else
        {
            _app.Start(action);
            Assert.Contains("in use by another app", _app.Answer("That did not work", "OK"));
        }

        Assert.Equal(_pictures.PathOf("a.png"), _app.CurrentPath);
        Assert.NotNull(_app.Document);
    }

    // ---- Paste ----------------------------------------------------------------------------------------

    [Fact]
    public void Transparency_survives_copy_and_paste()
    {
        var picture = WithAlpha(2, 2, 0xFF102030, 0, 0x80FF0000, 0xFFFFFFFF);
        var path = _pictures.PathOf("a.png");
        ImageService.Save(picture, path, new SaveOptions(ImageFormats.ForPath(path)!, 90, true), null);
        _app.Open(path);
        _app.Start("copy");
        WaitForMessage("Image copied");
        _app.Start("paste");
        WaitForPasted();
        Assert.Equal(Raw(picture), Raw(_app.Document!.Bitmap));
    }

    [Fact]
    public void The_alpha_of_a_plain_bitmap_is_ignored()
    {
        Put(data => data.SetImage(WithAlpha(2, 1, 0x00102030, 0x00FF0000)));
        _app.Start("paste");
        WaitForPasted();
        Assert.Equal([0xFF102030, 0xFFFF0000], Raw(_app.Document!.Bitmap));
    }

    [Fact]
    public void A_broken_PNG_falls_back_to_the_plain_bitmap()
    {
        Put(data =>
        {
            data.SetImage(Pictures.Plain(3, 2));
            data.SetData("PNG", new MemoryStream([1, 2, 3, 4]));
        });
        _app.Start("paste");
        WaitForPasted();
        Assert.Equal((3, 2), (_app.Document!.Width, _app.Document.Height));
    }

    [Fact]
    public void Pasted_files_open_at_the_first_one()
    {
        _pictures.Add("a.png");
        var (b, c) = (_pictures.Add("b.png"), _pictures.Add("c.png"));
        Put(data => data.SetFileDropList([b, c]));
        _app.Start("paste");
        _app.WaitForPicture(b);
        Assert.Equal(["a.png", "b.png", "c.png"], _app.Files);
    }

    [Fact]
    public void Without_a_picture_on_the_clipboard_nothing_changes()
    {
        var path = _pictures.Add("a.png");
        _app.Open(path);
        var doc = _app.Document;
        Put(data => data.SetText("words"));
        _app.Start("paste");
        WaitForMessage("no image on the clipboard");
        Assert.Same(doc, _app.Document);
        Assert.Equal(path, _app.CurrentPath);
    }

    [Theory]
    [InlineData("Don't Save", true)]
    [InlineData("Cancel", false)]
    public void Pasting_over_an_edited_picture_asks_first(string answer, bool pasted)
    {
        var path = _pictures.Add("a.png");
        _app.Open(path);
        _app.Start("rotateRight");
        Put(data => data.SetImage(Pictures.Plain(3, 2)));
        _app.Start("paste");
        _app.Answer("Save changes?", answer);
        if (pasted) WaitForPasted();
        Assert.Equal(pasted ? (null, 3) : (path, 20), (_app.CurrentPath, _app.Document!.Width));
        Assert.True(_app.Document.IsDirty);
    }

    [Fact]
    public void A_pasted_picture_is_unsaved_until_it_gets_a_name()
    {
        _app.Open(_pictures.Add("a.png"));
        Put(data => data.SetImage(Pictures.Plain(3, 2)));
        _app.Start("paste");
        WaitForPasted();
        Assert.True(_app.Document!.IsDirty);

        _app.Start("save");
        _app.Look("Save As", d => ((TextBox)d.FindName("FolderBox")).Text = _pictures.Folder);
        _app.Answer("Save As", "Save", "NameBox", "pasted.png");
        _app.WaitForPicture(_pictures.PathOf("pasted.png"));
        _app.WaitFor(() => !_app.Document!.IsDirty, "saving");
        Assert.Equal(3, ImageService.Load(_pictures.PathOf("pasted.png")).Bitmap.PixelWidth);
        Assert.Equal(["a.png", "pasted.png"], _app.Files);
    }

    [Fact]
    public void After_a_paste_the_arrows_return_to_where_browsing_left_off()
    {
        _pictures.Add("a.png");
        var b = _pictures.Add("b.png");
        _pictures.Add("c.png");
        _app.Open(b);
        Put(data => data.SetImage(Pictures.Plain(3, 2)));
        _app.Start("paste");
        WaitForPasted();
        _app.Start("next");
        _app.Answer("Save changes?", "Don't Save");
        _app.WaitForPicture(b);
    }

    [RealClipboardFact]
    public void Copy_and_paste_work_through_Windows()
    {
        var picture = WithAlpha(2, 2, 0xFF102030, 0, 0x80FF0000, 0xFFFFFFFF);
        var path = _pictures.PathOf("a.png");
        ImageService.Save(picture, path, new SaveOptions(ImageFormats.ForPath(path)!, 90, true), null);
        _app.Do(() => _app.Window.SystemClipboard = new SystemClipboard());
        _app.Open(path);
        _app.Start("copy");
        WaitForMessage("Image copied");
        _app.Start("paste");
        WaitForPasted();
        Assert.Equal(Raw(picture), Raw(_app.Document!.Bitmap));

        // A plain bitmap, as from a program that does not offer PNG
        _app.Do(() => Clipboard.SetImage(Pictures.Unique(5, 4)));
        _app.Start("paste");
        _app.Answer("Save changes?", "Don't Save");
        _app.WaitFor(() => _app.Document!.Width == 5, "the plain bitmap");
        Assert.Equal(Pictures.Pixels(Pictures.Unique(5, 4)), Pictures.Pixels(_app.Document!.Bitmap));

        StringCollection files = [path];
        _app.Do(() => Clipboard.SetFileDropList(files));
        _app.Start("paste");
        _app.Answer("Save changes?", "Don't Save");
        _app.WaitForPicture(path);
    }

    // ---- Paste into the picture -----------------------------------------------------------------------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_picture_or_a_copied_file_can_be_pasted_into_the_open_one(bool file)
    {
        var path = _pictures.Add("a.png", 100, 80);
        _app.Open(path);
        var doc = _app.Document!;
        var other = _pictures.Add("b.png", 30, 20, 0xFFFF0000);
        Put(data =>
        {
            if (file) data.SetFileDropList([other]);
            else data.SetImage(Pictures.Plain(30, 20, 0xFFFF0000));
        });
        _app.Start("pasteInto");
        _app.WaitFor(() => doc.Layer.Count == 1, "the pasted picture");
        Assert.Equal((path, doc), (_app.CurrentPath, _app.Document));
        var shape = doc.Layer[0];
        Assert.Equal((new Point(35, 30), new Point(65, 50)), (shape.A, shape.B)); // its own size, in the middle
        _app.WaitFor(() => _app.Canvas.Selected == shape, "the selection");
        var result = _app.Get(doc.Flatten);
        Assert.Equal((0xFFFF0000, 0xFF336699), (Pictures.Pixel(result, 50, 40), Pictures.Pixel(result, 10, 10)));

        _app.Do(doc.Undo);
        Assert.Empty(doc.Layer);
        Assert.False(doc.IsDirty);
    }

    [Fact]
    public void A_pasted_picture_that_is_too_large_is_made_to_fit()
    {
        _app.Open(_pictures.Add("a.png", 100, 80));
        Put(data => data.SetImage(Pictures.Plain(1000, 500)));
        _app.Start("pasteInto");
        _app.WaitFor(() => _app.Document!.Layer.Count == 1, "the pasted picture");
        var shape = _app.Document!.Layer[0];
        Assert.Equal((80, 40), (Math.Round(shape.B.X - shape.A.X, 3), Math.Round(shape.B.Y - shape.A.Y, 3)));
    }

    [Fact]
    public void Pasting_words_into_a_picture_changes_nothing()
    {
        _app.Open(_pictures.Add("a.png"));
        Put(data => data.SetText("words"));
        _app.Start("pasteInto");
        WaitForMessage("no image on the clipboard");
        Assert.Empty(_app.Document!.Layer);
    }
}
