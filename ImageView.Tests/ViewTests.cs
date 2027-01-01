using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using ImageView.Controls;

namespace ImageView.Tests;

/// <summary>Full screen and the theme switch.</summary>
[Collection("window")]
public sealed class ViewTests : IDisposable
{
    private static readonly string[] Around = ["TitleBar", "StatusBar", "LeftStripe", "RightStripe"];

    private readonly AppWindow _app;
    private readonly Pictures _pictures = new();

    public ViewTests(AppWindow app)
    {
        _app = app;
        _app.Reset();
    }

    public void Dispose()
    {
        _app.Reset();
        _pictures.Dispose();
    }

    // ---- Full screen ----------------------------------------------------------------------------------

    [StructLayout(LayoutKind.Sequential)]
    private record struct Edges(int Left, int Top, int Right, int Bottom);

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Edges Monitor, Work;
        public int Flags;
    }

    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Edges edges);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr window, int flags);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    private (Edges Window, Edges Screen) Place()
    {
        var handle = _app.Get(() => new WindowInteropHelper(_app.Window).Handle);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        Assert.True(GetWindowRect(handle, out var window) && GetMonitorInfo(MonitorFromWindow(handle, 2), ref info));
        return (window, info.Monitor);
    }

    /// <summary>What the window looks like: its state, its frame, the bars around the picture and the panels.</summary>
    private (WindowState, WindowStyle, ResizeMode, int Bars, double Files, double Info) Look() => _app.Get(() =>
        (_app.Window.WindowState, _app.Window.WindowStyle, _app.Window.ResizeMode, Around.Count(n => _app.Part<UIElement>(n).IsVisible),
            _app.Part<ColumnDefinition>("FilesColumn").Width.Value, _app.Part<ColumnDefinition>("InfoColumn").Width.Value));

    private static readonly (WindowState, WindowStyle, ResizeMode, int, double, double) FullScreen =
        (WindowState.Maximized, WindowStyle.None, ResizeMode.NoResize, 0, 0, 0);

    private void Toggle(bool on)
    {
        _app.Start("fullScreen");
        _app.WaitFor(() => _app.Window.WindowStyle == WindowStyle.None == on, on ? "full screen" : "the normal window");
    }

    /// <summary>Presses a key as the user would, whatever has the focus.</summary>
    private void Press(Key key) => _app.Do(() => _app.Window.RaiseEvent(
        new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(_app.Window)!, Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent }));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Full_screen_covers_the_screen_and_puts_everything_back(bool maximized)
    {
        _app.Open(_pictures.Add("a.png"));
        _app.Start("info"); // both panels are open
        _app.WaitFor(() => _app.Part<ColumnDefinition>("InfoColumn").Width.Value > 0, "the info panel");
        _app.Do(() => _app.Part<ColumnDefinition>("FilesColumn").Width = new GridLength(222)); // dragged by the user
        if (maximized) _app.Do(() => _app.Window.WindowState = WindowState.Maximized);
        var (look, place) = (Look(), Place().Window);
        Assert.Equal(4, look.Bars);

        Toggle(true);
        Assert.Equal(FullScreen, Look());
        var (window, screen) = Place();
        Assert.Equal(screen, window); // the taskbar too

        Toggle(false);
        Assert.Equal(look, Look());
        Assert.Equal(222, look.Files);
        Assert.Equal(place, Place().Window);
    }

    [Fact]
    public void Panels_switched_in_full_screen_show_up_afterwards()
    {
        _app.Open(_pictures.Add("a.png"));
        Toggle(true);
        _app.Start("info");
        _app.Start("files");
        _app.WaitFor(() => App.Settings is { ShowInfo: true, ShowFiles: false }, "the panels to switch");
        Assert.Equal(FullScreen, Look());
        Toggle(false);
        Assert.Equal((0.0, true), (Look().Files, Look().Info > 0));
    }

    [Fact]
    public void Browsing_goes_on_in_full_screen()
    {
        _app.Open(_pictures.Add("a.png"));
        var b = _pictures.Add("b.png");
        _app.WaitFor(() => _app.Files.Length == 2, "the second file");
        Toggle(true);
        _app.Start("next");
        _app.WaitForPicture(b);
        Assert.Equal(FullScreen, Look());
    }

    [Fact]
    public void Escape_leaves_the_tool_then_the_selection_then_full_screen()
    {
        _app.Open(_pictures.Add("a.png"));
        var doc = _app.Document!;
        Toggle(true);
        _app.Do(() =>
        {
            doc.Layer.Add(DrawingTests.Shape(Drawing.ShapeKind.Rectangle, 5, 5, 15, 15));
            _app.Canvas.Tool = CanvasTool.Crop;
        });

        Press(Key.Escape);
        Assert.Equal(CanvasTool.Select, _app.Get(() => _app.Canvas.Tool));
        _app.Do(() => _app.Canvas.Select(doc.Layer[0]));
        Press(Key.Escape);
        Assert.Null(_app.Get(() => _app.Canvas.Selected));
        Assert.Equal(FullScreen, Look());

        Press(Key.Escape);
        Assert.Equal(WindowStyle.SingleBorderWindow, _app.Get(() => _app.Window.WindowStyle));
        Press(Key.Escape); // nothing left to leave
        Assert.Equal(WindowStyle.SingleBorderWindow, _app.Get(() => _app.Window.WindowStyle));
    }

    // ---- Theme ----------------------------------------------------------------------------------------

    private static ResourceDictionary Theme(string name) => new() { Source = new Uri($"/ImageView;component/Themes/{name}.xaml", UriKind.Relative) };
    private static Color ColorOf(ResourceDictionary theme, string key) => ((SolidColorBrush)theme[key]).Color;

    [Fact]
    public void Both_themes_have_the_same_colours_to_give() => _app.Do(() =>
        Assert.Equal(Theme("Dark").Keys.Cast<string>().Order(), Theme("Light").Keys.Cast<string>().Order()));

    [Fact]
    public void Switching_the_theme_recolours_the_open_window_and_is_remembered()
    {
        _app.Open(_pictures.Add("a.png"));
        var doc = _app.Document;
        foreach (var name in new[] { "Light", "Dark" })
        {
            _app.Start("theme");
            _app.WaitFor(() => App.Settings.DarkTheme == (name == "Dark"), "the switch");
            _app.Do(() =>
            {
                var theme = Theme(name);
                Assert.Equal(ColorOf(theme, "Frame"), ((SolidColorBrush)_app.Part<Grid>("Root").Background).Color);
                Assert.Equal(ColorOf(theme, "Island"), ((SolidColorBrush)_app.Part<Border>("FilesIsland").Background).Color);
                Assert.Equal(ColorOf(theme, "Text"), ((SolidColorBrush)_app.Part<TextBlock>("TabText").Foreground).Color);
                Assert.Equal(2, Application.Current.Resources.MergedDictionaries.Count); // swapped, not piled up
            });
        }

        Assert.Same(doc, _app.Document);
    }

    [Fact]
    public void Dialogs_follow_the_theme()
    {
        _app.Open(_pictures.Add("a.png"));
        _app.Start("theme");
        _app.Start("resize");
        var (shown, expected) = _app.Look("Resize Image", d => (((SolidColorBrush)d.Foreground).Color, ColorOf(Theme("Light"), "Text")));
        Assert.Equal(expected, shown);
    }

    // ---- The top bar ----------------------------------------------------------------------------------

    private static MenuItem[] Items(ItemsControl menu) => [.. menu.Items.OfType<MenuItem>()];

    [Fact]
    public void The_menus_are_in_the_top_bar_and_know_what_is_possible()
    {
        Assert.Equal(["_File", "_Edit", "_Image", "_Draw", "_View", "_Help"], _app.Get(() => Items(_app.Part<Menu>("MainMenu")).Select(m => (string)m.Header).ToArray()));

        Assert.False(CanFlip());
        _app.Open(_pictures.Add("a.png"));
        Assert.True(CanFlip());

        // Raised by hand: a menu that really opens would take the mouse
        bool CanFlip() => _app.Get(() =>
        {
            var image = Items(_app.Part<Menu>("MainMenu"))[2];
            image.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent, image));
            return Items(image).Single(m => (string)m.Header == "Flip Horizontally").IsEnabled;
        });
    }

    [Fact]
    public void A_menu_item_does_its_work()
    {
        _app.Open(_pictures.Add("a.png"));
        _app.Do(() => Items(Items(_app.Part<Menu>("MainMenu"))[2])[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)));
        Assert.True(_app.Document!.IsDirty);
    }

    [Fact]
    public void The_about_button_opens_the_about_box()
    {
        _app.Do(() => _app.Window.Dispatcher.BeginInvoke(() => _app.Part<Button>("AboutButton").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent))));
        Assert.Contains("Image View", _app.Answer("About Image View", "OK"));
    }

    [Fact]
    public void The_theme_and_about_buttons_are_in_the_top_bar() => _app.Do(() =>
    {
        var bar = _app.Part<DockPanel>("TitleBar");
        Assert.True(_app.Part<Button>("ThemeButton").IsDescendantOf(bar));
        Assert.True(_app.Part<Button>("AboutButton").IsDescendantOf(bar));
    });

    [Fact]
    public void Every_tool_is_visible_in_the_smallest_window()
    {
        var before = _app.Get(() => _app.Window.Height);
        try
        {
            _app.Do(() =>
            {
                _app.Window.Height = _app.Window.MinHeight;
                _app.Window.UpdateLayout();
                var stripe = _app.Part<StackPanel>("LeftStripe");
                var tools = stripe.Children.OfType<RadioButton>().ToList();
                Assert.Equal(["toolRedEye", "toolCutout", "toolAdjust"], tools.TakeLast(3).Select(t => (string)t.Tag));
                var bottom = tools[^1].TranslatePoint(new Point(0, tools[^1].ActualHeight), _app.Part<Grid>("Root")).Y;
                var status = _app.Part<DockPanel>("StatusBar").TranslatePoint(default, _app.Part<Grid>("Root")).Y;
                Assert.True(bottom <= status, $"The last tool ends at {bottom}, below {status}");
            });
        }
        finally
        {
            _app.Do(() => _app.Window.Height = before);
        }
    }

    [Theory]
    [InlineData(800, false)]
    [InlineData(1015, true)]
    [InlineData(1280, true)]
    public void Everything_in_the_top_bar_fits(double width, bool turnButtons)
    {
        var before = _app.Get(() => _app.Window.Width);
        try
        {
            _app.Do(() =>
            {
                _app.Window.Width = width;
                _app.Part<TextBlock>("FolderName").Text = "A folder with quite a long name, longer than there is room for";
                _app.Window.UpdateLayout();
            });
            _app.Do(() =>
            {
                Assert.Equal(turnButtons, _app.Part<UIElement>("TurnButtons").IsVisible);
                var bar = _app.Part<DockPanel>("TitleBar");
                var folder = _app.Part<Button>("FolderButton");
                var menu = _app.Part<Menu>("MainMenu");
                var left = folder.TranslatePoint(default, bar).X;
                Assert.True(left >= menu.TranslatePoint(new Point(menu.ActualWidth, 0), bar).X);
                Assert.True(folder.ActualWidth > 50, $"The folder button is only {folder.ActualWidth} wide");
            });
        }
        finally
        {
            _app.Do(() =>
            {
                _app.Window.Width = before;
                _app.Part<TextBlock>("FolderName").Text = "Image View";
            });
        }
    }
}
