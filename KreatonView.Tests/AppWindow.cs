using System.Reflection;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using KreatonView.Core;
using KreatonView.Drawing;

namespace KreatonView.Tests;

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
                    app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri($"pack://application:,,,/KreatonView;component/Themes/{name}.xaml") });
                app.DispatcherUnhandledException += (_, e) =>
                {
                    e.Handled = true;
                    lock (_errors) _errors.Add(e.Exception);
                };
                // The same start on every PC, whatever the user has chosen in the app
                App.Settings.Maximized = false;
                (App.Settings.Width, App.Settings.Height) = (1000, 700);
                Window = new MainWindow { WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false };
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
    private FolderBrowser Folder => (FolderBrowser)Field("_folder")!;
    public string[] Files => Get(() => Folder.Items.Select(i => i.Name).ToArray());

    /// <summary>Starts a command as its menu item or key would. It may open a dialog, so this does not wait for it.</summary>
    public void Start(string action)
    {
        var command = Get(() => ((Dictionary<string, AppAction>)Field("_actions")!)[action]);
        WaitFor(() => command.IsEnabled, $"“{command.Title}” to be available");
        _dispatcher.BeginInvoke(command.Run);
    }

    public void Open(string path)
    {
        _dispatcher.BeginInvoke(() => Window.OpenPath(path));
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

    private static IEnumerable<T> Inside<T>(DependencyObject parent) where T : DependencyObject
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
        });
        lock (_errors) _errors.Clear();
    }
}
