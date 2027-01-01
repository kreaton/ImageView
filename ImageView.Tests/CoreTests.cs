using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ImageView.Core;
using ImageView.Drawing;

namespace ImageView.Tests;

/// <summary>File names, recent folders and the undo history.</summary>
public class CoreTests
{
    [Fact]
    public void Files_sort_as_in_Explorer()
    {
        string[] names = ["img10.jpg", "img2.jpg", "Img1.jpg"];
        Assert.Equal(["Img1.jpg", "img2.jpg", "img10.jpg"], names.Order(NaturalComparer.Instance));
    }

    [Theory]
    [InlineData("a.JPG", true, "JPEG")]
    [InlineData("a.jpeg", true, "JPEG")]
    [InlineData("a.tiff", true, "TIFF")]
    [InlineData("a.heic", true, null)]
    [InlineData("a.txt", false, null)]
    public void Formats_are_known_by_extension(string name, bool isImage, string? saveFormat)
    {
        Assert.Equal(isImage, ImageFormats.IsImage(name));
        Assert.Equal(saveFormat, ImageFormats.ForPath(name)?.Name);
    }

    [Fact]
    public void Recent_folders_are_unique_newest_first_and_at_most_nine()
    {
        List<string> list = [];
        for (var i = 0; i < 12; i++) AppSettings.Remember(list, $@"C:\Photos{i}");
        AppSettings.Remember(list, @"c:\photos5");

        Assert.Equal(9, list.Count);
        Assert.Equal(@"c:\photos5", list[0]);
        Assert.DoesNotContain(@"C:\Photos5", list);
    }

    private static BitmapSource Picture(int width)
    {
        var bitmap = BitmapSource.Create(width, 1, 96, 96, PixelFormats.Bgr32, null, new uint[width], width * 4);
        bitmap.Freeze();
        return bitmap;
    }

    [Fact]
    public void Undo_back_to_the_saved_picture_is_not_a_change()
    {
        var doc = new EditorDocument(Picture(4), null);
        doc.Replace(Picture(3), Matrix.Identity);
        doc.Replace(Picture(2), Matrix.Identity);
        Assert.True(doc.IsDirty);

        doc.Undo();
        doc.Undo();
        Assert.Equal(4, doc.Width);
        Assert.False(doc.IsDirty);
        Assert.False(doc.CanUndo);

        doc.Redo();
        Assert.Equal(3, doc.Width);
        doc.MarkSaved();
        Assert.False(doc.IsDirty);
        doc.Undo();
        Assert.True(doc.IsDirty);
    }

    [Fact]
    public void A_new_change_clears_redo()
    {
        var doc = new EditorDocument(Picture(4), null);
        doc.Replace(Picture(3), Matrix.Identity);
        doc.Undo();
        doc.Replace(Picture(2), Matrix.Identity);
        Assert.False(doc.CanRedo);
    }

    [Fact]
    public void A_file_changed_by_another_program_is_noticed()
    {
        var path = Path.Combine(Path.GetTempPath(), $"imageview-{Guid.NewGuid():N}.png");
        try
        {
            var options = new SaveOptions(ImageFormats.ForPath(path)!, 90, true);
            ImageService.Save(Picture(4), path, options, null);
            var loaded = ImageService.Load(path);
            var doc = new EditorDocument(loaded.Bitmap, loaded);
            Assert.False(doc.IsChangedOnDisk(path));

            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1)); // same size, other time
            Assert.True(doc.IsChangedOnDisk(path));

            ImageService.Save(doc.Bitmap, path, options, loaded);
            doc.Stamp = FileStamp.Of(path);
            Assert.False(doc.IsChangedOnDisk(path)); // our own save is not a change

            File.Delete(path);
            Assert.False(doc.IsChangedOnDisk(path)); // nothing left to overwrite
            Assert.False(new EditorDocument(Picture(4), null).IsChangedOnDisk(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void A_pasted_picture_counts_as_unsaved()
    {
        var doc = new EditorDocument(Picture(4), null);
        doc.MarkUnsaved();
        Assert.True(doc.IsDirty);
    }
}
