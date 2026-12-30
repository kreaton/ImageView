using System.IO;
using System.Windows;
using System.Windows.Controls;
using KreatonView.Core;

namespace KreatonView.Tests;

/// <summary>The red button that sets the date of a file to the date the picture was taken.</summary>
[Collection("window")]
public sealed class FileDateTests : IDisposable
{
    private readonly AppWindow _app;
    private readonly Pictures _pictures = new();

    public FileDateTests(AppWindow app)
    {
        _app = app;
        _app.Reset();
    }

    public void Dispose()
    {
        _app.Reset();
        _pictures.Dispose();
    }

    private string AddTaken(string name, string? original, string? digitized = null)
    {
        var path = _pictures.PathOf(name);
        using var image = new ImageMagick.MagickImage(ImageMagick.MagickColors.Red, 40, 20);
        var exif = new ImageMagick.ExifProfile();
        exif.SetValue(ImageMagick.ExifTag.Make, "TestCam");
        if (original != null) exif.SetValue(ImageMagick.ExifTag.DateTimeOriginal, original);
        if (digitized != null) exif.SetValue(ImageMagick.ExifTag.DateTimeDigitized, digitized);
        image.SetProfile(exif);
        image.Write(path, ImageMagick.MagickFormat.Jpeg);
        return path;
    }

    private Button ShowDateButton(string path)
    {
        _app.Do(() => App.Settings.ShowInfo = true);
        _app.Open(path);
        return _app.Get(() => _app.Part<Button>("FileDateButton"));
    }

    private void PressDateButton() => _app.Do(() => _app.Part<Button>("FileDateButton").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)));

    [Theory]
    [InlineData("2019:07:14 20:41:05", "2020:01:01 00:00:00", "2019-07-14 20:41:05")]
    [InlineData(null, "2020:01:02 03:04:05", "2020-01-02 03:04:05")]
    [InlineData("0000:00:00 00:00:00", null, null)]
    [InlineData("    :  :     :  :  ", null, null)]
    [InlineData(null, null, null)]
    public void The_date_taken_is_read_from_the_picture(string? original, string? digitized, string? expected) =>
        Assert.Equal(expected, ImageService.Load(AddTaken("a.jpg", original, digitized)).DateTaken?.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture));

    [Fact]
    public void The_file_gets_the_date_taken_and_stays_as_it_is()
    {
        var path = AddTaken("a.jpg", "2019:07:14 20:41:05");
        var bytes = File.ReadAllBytes(path);
        var button = ShowDateButton(path);
        Assert.True(_app.Get(() => button.IsVisible && button.IsEnabled));

        PressDateButton();
        var taken = new DateTime(2019, 7, 14, 20, 41, 5);
        Assert.Equal((taken, taken), (File.GetLastWriteTime(path), File.GetCreationTime(path)));
        Assert.Equal(bytes, File.ReadAllBytes(path));
        Assert.False(_app.Get(() => button.IsEnabled)); // done
        Assert.False(_app.Document!.IsDirty);
        Assert.False(_app.Document.IsChangedOnDisk(path)); // so saving does not warn about it
    }

    [Fact]
    public void Setting_the_date_does_not_hide_a_change_by_another_program()
    {
        var path = AddTaken("a.jpg", "2019:07:14 20:41:05");
        ShowDateButton(path);
        File.AppendAllText(path, "more");
        PressDateButton();
        Assert.True(_app.Document!.IsChangedOnDisk(path));
    }

    [Fact]
    public void Without_a_date_taken_there_is_no_button()
    {
        var button = ShowDateButton(AddTaken("a.jpg", null));
        Assert.Equal(Visibility.Collapsed, _app.Get(() => button.Visibility));
    }

    [Fact]
    public void A_file_that_is_gone_gives_a_message()
    {
        var path = AddTaken("a.jpg", "2019:07:14 20:41:05");
        ShowDateButton(path);
        _app.Start("rotateRight"); // with changes, the picture stays open without its file
        _app.WaitFor(() => _app.Document!.IsDirty, "the change");
        File.Delete(path);
        _app.Window.Dispatcher.BeginInvoke(PressDateButton);
        Assert.Contains("a.jpg", _app.Answer("That did not work", "OK"));
        Assert.True(_app.Document!.IsDirty);
    }
}
