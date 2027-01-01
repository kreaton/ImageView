using System.IO;
using System.Windows.Controls;
using ImageView.Core;
using Microsoft.Win32;

namespace ImageView.Tests;

/// <summary>Registering for image formats, in a registry key of its own, and the dialog that picks them.</summary>
[Collection("window")]
public sealed class FormatsTests : IDisposable
{
    private const string Title = "Default Image Formats", Classes = @"Software\Classes\";
    private const string Choice = @"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\.jpg\UserChoice";

    private readonly string _path = @"Software\ImageView.Tests." + Guid.NewGuid().ToString("N");
    private readonly RegistryKey _root;
    private readonly AppWindow _app;
    private readonly FileAssociations _associations;
    private int _settingsOpened;

    public FormatsTests(AppWindow app)
    {
        _app = app;
        _app.Reset();
        _root = Registry.CurrentUser.CreateSubKey(_path);
        // Like Windows: the user's choice first, then the entry of the extension
        _associations = new FileAssociations(_root, e =>
        {
            var id = Value($@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\{e}\UserChoice", "ProgId") ?? Value(Classes + e, "");
            return new(id, id == null ? null : "Other app");
        }, () => _settingsOpened++);
    }

    public void Dispose()
    {
        _app.Reset();
        _root.Dispose();
        Registry.CurrentUser.DeleteSubKeyTree(_path);
    }

    private static ImageFileType Type(string name) => ImageFormats.FileTypes.Single(t => t.Name == name);

    private string? Value(string path, string name)
    {
        using var key = _root.OpenSubKey(path);
        return key?.GetValue(name) as string;
    }

    private void Set(string path, string name, string value)
    {
        using var key = _root.CreateSubKey(path);
        key.SetValue(name, value);
    }

    private string[] Offered()
    {
        using var key = _root.OpenSubKey(@"Software\ImageView\Capabilities\FileAssociations");
        return key?.GetValueNames().Order().ToArray() ?? [];
    }

    [Fact]
    public void Only_the_chosen_formats_are_registered()
    {
        _associations.Apply([Type("PNG"), Type("TIFF")]);
        Assert.Equal([".png", ".tif", ".tiff"], Offered());
        Assert.Equal(["PNG", "TIFF"], ImageFormats.FileTypes.Where(_associations.IsRegistered).Select(t => t.Name));
        Assert.Equal($"\"{Environment.ProcessPath}\" \"%1\"", Value(Classes + @"ImageView.png\shell\open\command", ""));
        Assert.Equal(@"Software\ImageView\Capabilities", Value(@"Software\RegisteredApplications", "ImageView"));
        Assert.True(_associations.IsDefault(Type("PNG"))); // nobody had chosen an app
        Assert.False(_associations.IsDefault(Type("JPEG/JPG")));

        _associations.Apply([Type("PNG")]);
        Assert.Equal([".png"], Offered());
        Assert.False(_associations.IsRegistered(Type("TIFF")));
    }

    [Fact]
    public void Another_apps_choice_and_entry_are_left_alone()
    {
        Set(Choice, "ProgId", "Other.jpg");
        Set(Classes + ".png", "", "Other.png");
        _associations.Apply([Type("JPEG/JPG"), Type("PNG")]);
        Assert.Equal("Other.jpg", Value(Choice, "ProgId"));
        Assert.Null(Value(Classes + ".jpg", ""));
        Assert.Equal("Other.png", Value(Classes + ".png", ""));
        Assert.Equal("Other app, Image View", _associations.DefaultNames(Type("JPEG/JPG"))); // .jpg, and the free .jpeg
        Assert.False(_associations.IsDefault(Type("JPEG/JPG")));

        _associations.Apply([]);
        Assert.Equal("Other.png", Value(Classes + ".png", ""));
    }

    [Fact]
    public void Choosing_nothing_leaves_nothing_behind()
    {
        _associations.Apply(ImageFormats.FileTypes);
        _associations.Apply([]);
        using var classes = _root.OpenSubKey(@"Software\Classes")!;
        Assert.Empty(classes.GetSubKeyNames());
        Assert.Null(Value(@"Software\RegisteredApplications", "ImageView"));
        using var app = _root.OpenSubKey(@"Software\ImageView");
        Assert.Null(app);
    }

    [Fact]
    public void An_update_keeps_the_registered_formats_and_adds_none()
    {
        _associations.Refresh();
        Assert.Empty(_root.GetSubKeyNames());

        _associations.Apply([Type("PNG")]);
        Set(Classes + @"ImageView.png\shell\open\command", "", "old");
        _associations.Refresh();
        Assert.Equal([".png"], Offered());
        Assert.NotEqual("old", Value(Classes + @"ImageView.png\shell\open\command", ""));
    }

    [Fact]
    public void Formats_registered_by_KreatonView_are_taken_over_when_it_is_gone()
    {
        const string command = @"KreatonView.jpg\shell\open\command";
        Set(Classes + command, "", "\"C:\\Gone\\KreatonView.exe\" \"%1\"");
        Set(Classes + @".jpg\OpenWithProgids", "KreatonView.jpg", "");
        Set(@"Software\KreatonView\Capabilities", "ApplicationIcon", "\"C:\\Gone\\KreatonView.exe\",0");
        Set(@"Software\RegisteredApplications", "KreatonView", @"Software\KreatonView\Capabilities");
        Set(Choice, "ProgId", "KreatonView.jpg"); // Windows lets no program change this, so the old type must keep working

        _associations.Refresh();

        Assert.True(_associations.IsRegistered(Type("JPEG/JPG")));
        Assert.Equal($"\"{Environment.ProcessPath}\" \"%1\"", Value(Classes + command, ""));
        Assert.StartsWith("Image View", _associations.DefaultNames(Type("JPEG/JPG")));
        Assert.Null(Value(@"Software\RegisteredApplications", "KreatonView"));
        using (var old = _root.OpenSubKey(@"Software\KreatonView")) Assert.Null(old);

        _associations.Apply([]);
        using var classes = _root.OpenSubKey(@"Software\Classes")!;
        Assert.Empty(classes.GetSubKeyNames());
    }

    [Fact]
    public void A_KreatonView_that_is_still_installed_is_left_alone()
    {
        var command = $"\"{Path.Combine(Environment.SystemDirectory, "notepad.exe")}\" \"%1\""; // any other program that exists
        Set(Classes + @"KreatonView.png\shell\open\command", "", command);
        _associations.Refresh();
        Assert.False(_associations.IsRegistered(Type("PNG")));
        _associations.Apply([Type("PNG")]);
        _associations.Apply([]);
        Assert.Equal(command, Value(Classes + @"KreatonView.png\shell\open\command", ""));
    }

    [Fact]
    public void The_dialog_registers_and_opens_Windows_Settings_only_when_needed()
    {
        Set(Choice, "ProgId", "Other.jpg");
        _app.Do(() => _app.Window.Associations = _associations);
        _app.Start("formats");

        void Tick(string name, bool on) => _app.Look(Title, d => Boxes(d).Single(b => (string)b.Content == name).IsChecked = on);
        static IEnumerable<CheckBox> Boxes(System.Windows.Window d) =>
            ((StackPanel)d.FindName("Rows")).Children.Cast<DockPanel>().SelectMany(p => p.Children.OfType<CheckBox>());

        Tick("PNG", true);
        _app.Answer(Title, "Apply");
        Assert.Equal([".png"], Offered());
        Assert.Equal(0, _settingsOpened);

        Tick("JPEG/JPG", true);
        _app.Answer(Title, "Apply");
        Assert.Equal([".jfif", ".jpe", ".jpeg", ".jpg", ".png"], Offered());
        Assert.Equal(1, _settingsOpened);

        _app.Answer(Title, "Close");
        _app.WaitFor(() => _app.Window.OwnedWindows.Count == 0, "the dialog to close");
        _app.Start("formats");
        Assert.Equal(["JPEG/JPG", "PNG"], _app.Look(Title, d => Boxes(d).Where(b => b.IsChecked == true).Select(b => (string)b.Content).ToArray()));
    }
}
