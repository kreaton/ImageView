using System.Windows;
using System.Windows.Input;
using KreatonView.Core;
using KreatonView.Dialogs;

namespace KreatonView;

public partial class App
{
    public static AppSettings Settings { get; } = AppSettings.Load();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ApplyTheme();
        // Dialogs have no title bar of their own; any empty spot moves them.
        EventManager.RegisterClassHandler(typeof(Window), UIElement.MouseLeftButtonDownEvent, new MouseButtonEventHandler((sender, args) =>
        {
            if (sender is Window { Owner: not null, WindowStyle: WindowStyle.None } dialog && args.ButtonState == MouseButtonState.Pressed) dialog.DragMove();
        }));
        DispatcherUnhandledException += (_, args) =>
        {
            args.Handled = true;
            MessageDialog.Show(MainWindow, "Something went wrong", args.Exception.Message, "OK");
        };

        var window = new MainWindow();
        MainWindow = window;
        window.Show();
        if (e.Args.Length > 0) window.OpenPath(e.Args[0]);
    }

    public static void ApplyTheme() =>
        Current.Resources.MergedDictionaries[0] = new ResourceDictionary
        {
            Source = new Uri($"/KreatonView;component/Themes/{(Settings.DarkTheme ? "Dark" : "Light")}.xaml", UriKind.Relative)
        };
}
