using System.Windows.Controls;
using KreatonView.Core;
using Microsoft.Win32;

namespace KreatonView.Tests;

/// <summary>Registering for image formats, in a registry key of its own, and the dialog that picks them.</summary>
[Collection("window")]
public sealed class FormatsTests : IDisposable
{
    private const string Title = "Default Image Formats", Classes = @"Software\Classes\";
    private const string Choice = @"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\.jpg\UserChoice";

    private readonly string _path = @"Software\KreatonView.Tests." + Guid.NewGuid().ToString("N");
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
        using var key = _root.OpenSubKey(@"Software\KreatonView\Capabilities\FileAssociations");
        return key?.GetValueNames().Order().ToArray() ?? [];
    }

    [Fact]
    public void Only_the_chosen_formats_are_registered()
    {
        _associations.Apply([Type("PNG"), Type("TIFF")]);
        Assert.Equal([".png", ".tif", ".tiff"], Offered());
        Assert.Equal(["PNG", "TIFF"], ImageFormats.FileTypes.Where(_associations.IsRegistered).Select(t => t.Name));
        Assert.Equal($"\"{Environment.ProcessPath}\" \"%1\"", Value(Classes + @"KreatonView.png\shell\open\command", ""));
        Assert.Equal(@"Software\KreatonView\Capabilities", Value(@"Software\RegisteredApplications", "KreatonView"));
        Assert.True(_associations.IsDefault(Type("PNG"))); // nobody had chosen an app
        Assert.False(_associations.IsDefault(Type("JPG")));

        _associations.Apply([Type("PNG")]);
        Assert.Equal([".png"], Offered());
        Assert.False(_associations.IsRegistered(Type("TIFF")));
    }

    [Fact]
    public void Another_apps_choice_and_entry_are_left_alone()
    {
        Set(Choice, "ProgId", "Other.jpg");
        Set(Classes + ".png", "", "Other.png");
        _associations.Apply([Type("JPG"), Type("PNG")]);
        Assert.Equal("Other.jpg", Value(Choice, "ProgId"));
        Assert.Null(Value(Classes + ".jpg", ""));
        Assert.Equal("Other.png", Value(Classes + ".png", ""));
        Assert.Equal("Other app, KreatonView", _associations.DefaultNames(Type("JPG"))); // .jpg, and the free .jpeg
        Assert.False(_associations.IsDefault(Type("JPG")));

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
        Assert.Null(Value(@"Software\RegisteredApplications", "KreatonView"));
        using var app = _root.OpenSubKey(@"Software\KreatonView");
        Assert.Null(app);
    }

    [Fact]
    public void An_update_keeps_the_registered_formats_and_adds_none()
    {
        _associations.Refresh();
        Assert.Empty(_root.GetSubKeyNames());

        _associations.Apply([Type("PNG")]);
        Set(Classes + @"KreatonView.png\shell\open\command", "", "old");
        _associations.Refresh();
        Assert.Equal([".png"], Offered());
        Assert.NotEqual("old", Value(Classes + @"KreatonView.png\shell\open\command", ""));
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

        Tick("JPG", true);
        _app.Answer(Title, "Apply");
        Assert.Equal([".jfif", ".jpe", ".jpeg", ".jpg", ".png"], Offered());
        Assert.Equal(1, _settingsOpened);

        _app.Answer(Title, "Close");
        _app.WaitFor(() => _app.Window.OwnedWindows.Count == 0, "the dialog to close");
        _app.Start("formats");
        Assert.Equal(["JPG", "PNG"], _app.Look(Title, d => Boxes(d).Where(b => b.IsChecked == true).Select(b => (string)b.Content).ToArray()));
    }
}
