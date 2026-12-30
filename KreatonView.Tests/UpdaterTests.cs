using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace KreatonView.Tests;

/// <summary>Finding, downloading and installing updates, and the button in the About box.</summary>
[Collection("window")] // the updater is shared, and so is the window
public sealed class UpdaterTests : IDisposable
{
    private const string About = "About KreatonView", Check = "Check for updates";

    private readonly AppWindow _app;
    private readonly Pictures _files = new();
    private Process? _copy;

    public UpdaterTests(AppWindow app)
    {
        _app = app;
        _app.Reset();
    }

    public void Dispose()
    {
        _app.Reset();
        Release(null, "1.0.0"); // not installed: nothing to update any more
        _copy?.Kill();
        _copy?.WaitForExit();
        _copy?.Dispose();
        _files.Dispose();
    }

    /// <summary>Starts the updater, as the app does when it starts.</summary>
    private TestReleases Release(string? installed, string offered, Action<TestReleases>? prepare = null)
    {
        var releases = new TestReleases(Directory.CreateDirectory(_files.PathOf(Guid.NewGuid().ToString("N"))).FullName, installed, offered);
        prepare?.Invoke(releases);
        _app.Do(() => Updater.Start(releases.Manager));
        return releases;
    }

    private Task<Velopack.VelopackAsset?> Download() => _app.Get(Updater.DownloadLatestAsync).WaitAsync(TimeSpan.FromSeconds(20));

    /// <summary>What the app does last. Returns the command line of the installer, or null if none was started.</summary>
    private string[]? Exit(TestReleases releases)
    {
        releases.Installers.Clear();
        _app.Do(Updater.InstallOnExit);
        return releases.Installers.SingleOrDefault();
    }

    private static void Installs(string[]? command, string version, bool restart)
    {
        Assert.NotNull(command);
        Assert.Contains("apply", command);
        Assert.Contains(command, a => a.EndsWith($"KreatonView-{version}-full.nupkg"));
        Assert.Contains(Environment.ProcessId.ToString(), command); // it waits for this process
        Assert.Equal(!restart, command.Contains("--norestart"));
        Assert.Equal(!restart, command.Contains("--silent"));
    }

    // ---- Download -------------------------------------------------------------------------------------

    [Fact]
    public async Task A_new_version_is_downloaded_at_the_start_and_installed_at_the_end()
    {
        var releases = Release("1.0.0", "1.0.1");
        Assert.True(Updater.IsAvailable);
        Assert.Equal("1.0.1", (await Download())!.Version.ToString());
        Installs(Exit(releases), "1.0.1", restart: false);

        await Download(); // asking again does not fetch it again
        Assert.Equal(1, releases.Downloads);
    }

    [Theory]
    [InlineData("1.0.1")]
    [InlineData("1.0.0")]
    public async Task The_same_or_an_older_version_is_left_alone(string offered)
    {
        var releases = Release("1.0.1", offered);
        Assert.Null(await Download());
        Assert.Null(Exit(releases));
        Assert.Equal(0, releases.Downloads);
    }

    [Fact]
    public async Task A_build_that_is_not_installed_never_looks_for_updates()
    {
        var releases = Release(null, "1.0.1");
        Assert.False(Updater.IsAvailable);
        Assert.Null(await Download());
        Assert.Null(Exit(releases));
        Assert.Equal(0, releases.Checks);
    }

    [Fact]
    public async Task The_start_and_the_button_share_one_download()
    {
        var releases = Release("1.0.0", "1.0.1", r => r.Hold = new TaskCompletionSource());
        var (first, second) = (Download(), Download());
        _app.WaitFor(() => releases.Downloads == 1, "the download");
        Assert.Null(Exit(releases)); // unfinished

        releases.Hold!.SetResult();
        Assert.Equal("1.0.1", (await first)!.Version.ToString());
        Assert.Same(await first, await second);
        Assert.Equal((1, 1), (releases.Checks, releases.Downloads));
        Installs(Exit(releases), "1.0.1", restart: false);
    }

    [Fact]
    public async Task Being_offline_is_no_problem_and_a_later_try_works()
    {
        var releases = Release("1.0.0", "1.0.1", r => r.Offline = true);
        await Assert.ThrowsAsync<IOException>(Download);
        Assert.Null(Exit(releases));

        releases.Offline = false;
        Assert.NotNull(await Download());
        Installs(Exit(releases), "1.0.1", restart: false);
    }

    [Fact]
    public async Task A_damaged_download_is_never_installed()
    {
        var releases = Release("1.0.0", "1.0.1", r => r.Damaged = true);
        await Assert.ThrowsAnyAsync<Exception>(Download);
        Assert.Null(Exit(releases));
    }

    // ---- Restart --------------------------------------------------------------------------------------

    [Fact]
    public async Task Restart_now_closes_the_window_and_starts_the_app_again()
    {
        var releases = Release("1.0.0", "1.0.1");
        await Download();
        var closed = false;
        _app.Do(() =>
        {
            var window = new Window();
            window.Closed += (_, _) => closed = true;
            Updater.CloseAndInstall(window);
        });
        Assert.True(closed);
        Installs(Exit(releases), "1.0.1", restart: true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task If_the_window_stays_open_a_later_close_does_not_restart(bool busy)
    {
        var releases = Release("1.0.0", "1.0.1");
        await Download();
        EditPicture();
        if (busy) _app.SetBusy(true);
        _app.Do(() => Updater.CloseAndInstall(_app.Window));
        if (busy) _app.Window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle); // the window decides a moment later, at a low priority
        else _app.Answer("Save changes?", "Cancel");
        Assert.True(_app.Get(() => _app.Window.IsVisible));
        Installs(Exit(releases), "1.0.1", restart: false);
    }

    /// <summary>With unsaved changes the window always asks before it closes, so it can't close under the other tests.</summary>
    private void EditPicture()
    {
        _app.Open(_files.Add("a.png"));
        _app.Start("rotateRight");
        _app.WaitFor(() => _app.Document!.IsDirty, "the change");
    }

    // ---- Other copies ---------------------------------------------------------------------------------

    /// <summary>Starts this same program again. <see cref="StartupHook"/> keeps it from doing anything.</summary>
    private void StartCopy()
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true };
        start.Environment["DOTNET_STARTUP_HOOKS"] = typeof(UpdaterTests).Assembly.Location;
        // The test runner tells the program which .NET to use. Without it, that has to be in a file next to the program.
        var settings = Path.ChangeExtension(start.FileName, ".runtimeconfig.json");
        File.Copy(Path.ChangeExtension(typeof(UpdaterTests).Assembly.Location, ".runtimeconfig.json"), settings, true);
        try
        {
            _copy = Process.Start(start)!;
            Assert.Equal(StartupHook.Ready, _copy.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(20)).GetAwaiter().GetResult());
        }
        finally
        {
            File.Delete(settings);
        }
    }

    [Fact]
    public async Task Nothing_is_installed_while_another_copy_is_open()
    {
        var releases = Release("1.0.0", "1.0.1");
        await Download();
        Assert.False(Updater.IsAnotherCopyRunning());

        StartCopy();
        Assert.True(Updater.IsAnotherCopyRunning());
        Assert.Null(Exit(releases));

        _copy!.Kill();
        _copy.WaitForExit();
        Installs(Exit(releases), "1.0.1", restart: false); // the last one to close installs
    }

    // ---- About box ------------------------------------------------------------------------------------

    private void CheckInAbout()
    {
        _app.Start("about");
        _app.Answer(About, Check);
    }

    private void WaitForStatus(string text) =>
        _app.WaitFor(() => _app.Look(About, d => ((TextBlock)d.FindName("UpdateStatus")).Text).Contains(text), $"the status “{text}”");

    [Theory]
    [InlineData(null, "1.0.1", false, "only work in the installed app")]
    [InlineData("1.0.1", "1.0.1", false, "You have the latest version")]
    [InlineData("1.0.0", "1.0.1", true, "Update failed: GitHub is away.")]
    public void The_About_box_tells_why_there_is_no_update(string? installed, string offered, bool offline, string status)
    {
        Release(installed, offered, r => r.Offline = offline);
        CheckInAbout();
        WaitForStatus(status);
        Assert.True(_app.Look(About, d => ((Button)d.FindName("UpdateButton")).IsEnabled)); // it can be tried again
        Assert.Equal(BuildInfo.Display, _app.Look(About, d => ((TextBlock)d.FindName("VersionText")).Text));
    }

    [Fact]
    public void Later_installs_when_the_app_is_closed()
    {
        var releases = Release("1.0.0", "1.0.1");
        CheckInAbout();
        Assert.Contains("Version 1.0.1 is ready", _app.Answer("Update available", "Later"));
        WaitForStatus("installs when you close the app");
        Assert.True(_app.Get(() => _app.Window.IsVisible));
        Installs(Exit(releases), "1.0.1", restart: false);
    }

    [Fact]
    public void Restart_Now_asks_about_unsaved_changes_first()
    {
        var releases = Release("1.0.0", "1.0.1");
        EditPicture();
        CheckInAbout();
        _app.Answer("Update available", "Restart Now");
        _app.Answer("Save changes?", "Cancel");
        Assert.True(_app.Document!.IsDirty);
        Installs(Exit(releases), "1.0.1", restart: false);
    }

    [Fact]
    public void With_another_copy_open_the_About_box_does_not_offer_a_restart()
    {
        Release("1.0.0", "1.0.1");
        StartCopy();
        CheckInAbout();
        WaitForStatus("when you close all open copies");
    }
}
