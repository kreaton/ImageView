using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ImageView.Core;
using ImageView.Drawing;

namespace ImageView.Tests;

[CollectionDefinition("window")]
public class WindowCollection : ICollectionFixture<AppWindow>;

/// <summary>
/// The real main window, off screen and on a thread of its own, with help to answer its dialogs.
/// It is never closed, because closing is what writes the user's settings.
/// </summary>
public sealed class AppWindow : IDisposable
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    /// <summary>The app without its normal start, which would open a window for the arguments of the test runner.</summary>
    private sealed class TestApp : App
    {
        protected override void OnStartup(StartupEventArgs e) { }
    }

    private readonly Dispatcher _dispatcher;
    private readonly List<Exception> _errors = [];

    public MainWindow Window { get; private set; } = null!;

    public AppWindow()
    {
        var ready = new TaskCompletionSource<Dispatcher>();
        var thread = new Thread(() =>
        {
            try
            {
                var app = new TestApp { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                // What App.xaml does; it can only be loaded by the App class itself
                foreach (var name in new[] { "Dark", "Controls" })
                    app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri($"pack://application:,,,/ImageView;component/Themes/{name}.xaml") });
                app.DispatcherUnhandledException += (_, e) =>
                {
                    e.Handled = true;
                    lock (_errors) _errors.Add(e.Exception);
                };
                // The same start on every PC, whatever the user has chosen in the app
                App.Settings.Maximized = false;
                (App.Settings.Width, App.Settings.Height) = (1000, 700);
                (App.Settings.ShowFiles, App.Settings.ShowInfo, App.Settings.DarkTheme) = (true, false, true);
                var usual = new AppSettings();
                (App.Settings.DrawColor, App.Settings.FillColor, App.Settings.DrawSize, App.Settings.TextSize) = (usual.DrawColor, usual.FillColor, usual.DrawSize, usual.TextSize);
                Window = new MainWindow { WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false };
                KeepOutOfSight(new WindowInteropHelper(Window).EnsureHandle());
                Window.Show();
                ready.SetResult(Dispatcher.CurrentDispatcher);
            }
            catch (Exception e)
            {
                ready.SetException(e);
                return;
            }

            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        _dispatcher = ready.Task.WaitAsync(Patience).GetAwaiter().GetResult();
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);

    /// <summary>Full screen moves the window onto the real screen, so it must not be seen there or take the focus.</summary>
    private static void KeepOutOfSight(IntPtr window)
    {
        const int cloak = 13, extendedStyle = -20, noActivate = 0x08000000;
        var on = 1;
        Marshal.ThrowExceptionForHR(DwmSetWindowAttribute(window, cloak, ref on, sizeof(int)));
        SetWindowLongPtr(window, extendedStyle, GetWindowLongPtr(window, extendedStyle) | noActivate);
    }

    public void Dispose() => _dispatcher.InvokeShutdown();

    public T Get<T>(Func<T> read) => _dispatcher.Invoke(read);
    public void Do(Action action) => _dispatcher.Invoke(action);

    private object? Field(string name) => typeof(MainWindow).GetField(name, Members)!.GetValue(Window);
    private void SetField(string name, object? value) => typeof(MainWindow).GetField(name, Members)!.SetValue(Window, value);
    public void Call(string method) => Do(() => typeof(MainWindow).GetMethod(method, Members)!.Invoke(Window, null));

    public EditorDocument? Document => Get(() => (EditorDocument?)Field("_doc"));
    public string? CurrentPath => Get(() => (string?)Field("_path"));
    public Controls.ImageCanvas Canvas => (Controls.ImageCanvas)Field("View")!;
    public void SetBusy(bool busy) => Do(() => SetField("_busy", busy));
    public T Part<T>(string name) => (T)Window.FindName(name);
    private FolderBrowser Folder => (FolderBrowser)Field("_folder")!;
    public string[] Files => Get(() => Folder.Items.Select(i => i.Name).ToArray());

    /// <summary>Starts a command as its menu item or key would. It may open a dialog, so this does not wait for it.</summary>
    public void Start(string action)
    {
        var command = Get(() => ((Dictionary<string, AppAction>)Field("_actions")!)[action]);
        WaitFor(() => command.IsEnabled, $"“{command.Title}” to be available");
        _dispatcher.BeginInvoke(command.Run);
    }

    /// <summary>Runs a command that should end in the app's handler for unexpected errors, and returns that error.</summary>
    public Exception Fails(string action)
    {
        Start(action);
        for (var end = DateTime.UtcNow + Patience; DateTime.UtcNow < end; Thread.Sleep(15))
            lock (_errors)
                if (_errors.Count > 0)
                {
                    var error = _errors[0];
                    _errors.Clear();
                    return error;
                }

        throw new TimeoutException($"“{action}” did not fail.");
    }

    /// <summary>Opens a file without waiting, for when a question comes first.</summary>
    public void BeginOpen(string path) => _dispatcher.BeginInvoke(() => Window.OpenPath(path));

    public void Open(string path)
    {
        BeginOpen(path);
        if (System.IO.File.Exists(path)) WaitForPicture(path);
    }

    public void WaitForPicture(string path) =>
        WaitFor(() => string.Equals((string?)Field("_path"), path, StringComparison.OrdinalIgnoreCase) && Field("_doc") != null, $"{path} to be shown");

    public void WaitFor(Func<bool> condition, string what)
    {
        for (var end = DateTime.UtcNow + Patience; ; Thread.Sleep(15))
        {
            lock (_errors) if (_errors.Count > 0) throw new InvalidOperationException("The app failed.", _errors[0]);
            if (Get(condition)) return;
            if (DateTime.UtcNow > end) throw new TimeoutException($"Waited too long for {what}. Open dialogs: {string.Join(", ", Get(() => Dialogs().Select(d => d.Title).ToArray()))}");
        }
    }

    private List<Window> Dialogs() => Application.Current.Windows.Cast<Window>().Where(w => w != Window && w.IsVisible).ToList();

    public static IEnumerable<T> Inside<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T found) yield return found;
            foreach (var deeper in Inside<T>(child)) yield return deeper;
        }
    }

    /// <summary>Waits for a dialog and works with it, without closing it.</summary>
    public T Look<T>(string title, Func<Window, T> read)
    {
        Window? dialog = null;
        WaitFor(() => (dialog = Dialogs().LastOrDefault(d => d.Title == title)) is { IsLoaded: true }, $"the dialog “{title}”");
        return Get(() => read(dialog!));
    }

    /// <summary>Waits for a dialog, fills in a text box if asked, and presses a button. Returns the text of the dialog.</summary>
    public string Answer(string title, string button, string? box = null, string? text = null)
    {
        Window? dialog = null;
        Button? press = null;
        WaitFor(() =>
        {
            dialog = Dialogs().LastOrDefault(d => d.Title == title);
            press = dialog == null ? null : Inside<Button>(dialog).FirstOrDefault(b => b.Content as string == button);
            return press is { IsLoaded: true };
        }, $"the dialog “{title}” with the button “{button}”");

        var shown = Get(() =>
        {
            var message = string.Join("\n", Inside<TextBlock>(dialog!).Where(t => t.IsVisible).Select(t => t.Text));
            if (box != null) ((TextBox)dialog!.FindName(box)).Text = text;
            ((IInvokeProvider)new ButtonAutomationPeer(press!).GetPattern(PatternInterface.Invoke)!).Invoke();
            return message;
        });
        // The press is queued as input. Anything queued with a lower priority runs after it.
        _dispatcher.Invoke(() => { }, DispatcherPriority.Background);
        return shown;
    }

    /// <summary>Ready for the next test: no dialogs, no picture, no folder and no recent folders.</summary>
    public void Reset()
    {
        for (var i = 0; i < 5 && Get(() => Dialogs().Count) > 0; i++)
        {
            Do(() => Dialogs().ForEach(d => d.Close()));
            Thread.Sleep(50);
        }

        Do(() =>
        {
            Folder.Dispose();
            SetField("_busy", false);
            SetField("_doc", null);
            typeof(MainWindow).GetMethod("ShowAsync", Members)!.Invoke(Window, [null, 0]);
            App.Settings.RecentFolders.Clear();
            App.Settings.TargetFolders.Clear();
            App.Settings.KeepMetadata = true;
            App.Settings.Quality = 90;
            Window.SystemClipboard = new TestClipboard();

            if ((bool)Field("_fullScreen")!) typeof(MainWindow).GetMethod("ToggleFullScreen", Members)!.Invoke(Window, null);
            Window.WindowState = WindowState.Normal;
            (App.Settings.ShowFiles, App.Settings.ShowInfo) = (true, false);
            typeof(MainWindow).GetMethod("LayoutPanels", Members)!.Invoke(Window, null);
            if (!App.Settings.DarkTheme)
            {
                App.Settings.DarkTheme = true;
                App.ApplyTheme();
            }
        });
        lock (_errors) _errors.Clear();
    }
}
