using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace KreatonView.Core;

/// <summary>The app Windows opens a file type with: its registered type (ProgID) and its name.</summary>
public readonly record struct DefaultApp(string? ProgId, string? Name);

/// <summary>
/// Registers the app for the image formats the user picks, for the current user only (no admin rights).
/// Once the user has chosen an app for a file type, Windows lets no program change that choice.
/// The user then confirms it on Windows' own page, which lists only the formats that are registered here.
/// </summary>
/// <param name="root">Where to write; the tests use a key of their own instead of HKEY_CURRENT_USER.</param>
/// <param name="lookup">Finds the current default app for an extension.</param>
/// <param name="openSettings">Opens the page where the user confirms the choice.</param>
public sealed class FileAssociations(RegistryKey? root = null, Func<string, DefaultApp>? lookup = null, Action? openSettings = null)
{
    private const string AppName = "KreatonView";
    private const string Classes = @"Software\Classes\";
    private const string AppKey = @"Software\KreatonView";
    private const string CapabilitiesKey = AppKey + @"\Capabilities";
    private const string RegisteredApplications = @"Software\RegisteredApplications";
    private const string Choices = @"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\";

    private readonly RegistryKey _root = root ?? Registry.CurrentUser;
    private readonly Func<string, DefaultApp> _lookup = lookup ?? QueryDefault;
    private readonly Action _openSettings = openSettings ?? OpenWindowsSettings;

    /// <summary>One type per extension ("KreatonView.jpg").</summary>
    public static string ProgId(string extension) => AppName + extension;

    public bool IsRegistered(ImageFileType type) => type.Extensions.Any(IsRegistered);

    private bool IsRegistered(string extension)
    {
        using var key = _root.OpenSubKey(Classes + ProgId(extension));
        return key != null;
    }

    /// <summary>Whether the app opens every extension of this format.</summary>
    public bool IsDefault(ImageFileType type) => type.Extensions.All(e => IsOurs(_lookup(e)));

    private static bool IsOurs(DefaultApp app) => app.ProgId is { } id &&
        (id.StartsWith(AppName + ".", StringComparison.OrdinalIgnoreCase) || id.Equals($@"Applications\{AppName}.exe", StringComparison.OrdinalIgnoreCase));

    /// <summary>The apps that open this format now, usually one: "IrfanView, Photos" when .jpg and .jpe differ.</summary>
    public string DefaultNames(ImageFileType type) =>
        string.Join(", ", type.Extensions.Select(_lookup).Select(a => IsOurs(a) ? AppName : a.Name).OfType<string>().Distinct());

    /// <summary>Registers exactly these formats and makes the app their default where Windows allows it.</summary>
    public void Apply(IReadOnlyCollection<ImageFileType> chosen)
    {
        foreach (var type in ImageFormats.FileTypes)
            foreach (var extension in type.Extensions)
                if (chosen.Contains(type)) Register(type, extension);
                else Unregister(extension);

        _root.DeleteSubKeyTree(CapabilitiesKey, throwOnMissingSubKey: false);
        if (chosen.Count > 0)
        {
            using (var capabilities = _root.CreateSubKey(CapabilitiesKey))
            {
                capabilities.SetValue("ApplicationName", AppName);
                capabilities.SetValue("ApplicationDescription", "A small, fast image viewer and editor.");
                capabilities.SetValue("ApplicationIcon", Icon);
                using var types = capabilities.CreateSubKey("FileAssociations");
                foreach (var extension in chosen.SelectMany(t => t.Extensions)) types.SetValue(extension, ProgId(extension));
            }

            using var registered = _root.CreateSubKey(RegisteredApplications);
            registered.SetValue(AppName, CapabilitiesKey);
        }
        else
        {
            using (var registered = _root.OpenSubKey(RegisteredApplications, writable: true))
                registered?.DeleteValue(AppName, throwOnMissingValue: false);
            DeleteIfEmpty(AppKey);
        }

        SHChangeNotify(AssociationsChanged, Flush, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>After an update: writes the registration again, and only for the formats that already had one.</summary>
    public void Refresh()
    {
        var types = ImageFormats.FileTypes.Where(IsRegistered).ToList();
        if (types.Count > 0) Apply(types);
    }

    public void OpenSettings() => _openSettings();

    /// <summary>Runs a step from an installer hook, where a failure must never break the update or the uninstall.</summary>
    public static void TryRun(Action<FileAssociations> step)
    {
        try { step(new FileAssociations()); }
        catch (Exception e) { Trace.TraceError(e.ToString()); }
    }

    private static string Exe => Environment.ProcessPath!;
    private static string Icon => $"\"{Exe}\",0";

    private void Register(ImageFileType type, string extension)
    {
        using (var progId = _root.CreateSubKey(Classes + ProgId(extension)))
        {
            progId.SetValue("", type.Name + " image");
            progId.SetValue("FriendlyTypeName", type.Name + " image");
            using (var icon = progId.CreateSubKey("DefaultIcon")) icon.SetValue("", Icon);
            using var open = progId.CreateSubKey(@"shell\open");
            open.SetValue("FriendlyAppName", AppName);
            using var command = open.CreateSubKey("command");
            command.SetValue("", $"\"{Exe}\" \"%1\"");
        }

        using var key = _root.CreateSubKey(Classes + extension);
        using (var openWith = key.CreateSubKey("OpenWithProgids"))
            openWith.SetValue(ProgId(extension), Array.Empty<byte>(), RegistryValueKind.None);

        // This decides only while the user has not chosen an app. Another app's entry is left alone.
        if (!HasUserChoice(extension) && string.IsNullOrEmpty(key.GetValue("") as string)) key.SetValue("", ProgId(extension));
    }

    private void Unregister(string extension)
    {
        _root.DeleteSubKeyTree(Classes + ProgId(extension), throwOnMissingSubKey: false);
        using (var key = _root.OpenSubKey(Classes + extension, writable: true))
        {
            if (key == null) return;
            using (var openWith = key.OpenSubKey("OpenWithProgids", writable: true))
                openWith?.DeleteValue(ProgId(extension), throwOnMissingValue: false);
            if (key.GetValue("") as string == ProgId(extension)) key.DeleteValue("", throwOnMissingValue: false);
        }

        // Register made these if they were not there.
        DeleteIfEmpty(Classes + extension + @"\OpenWithProgids");
        DeleteIfEmpty(Classes + extension);
    }

    private bool HasUserChoice(string extension)
    {
        using var choice = _root.OpenSubKey(Choices + extension + @"\UserChoice");
        using var latest = _root.OpenSubKey(Choices + extension + @"\UserChoiceLatest");
        return choice != null || latest != null;
    }

    private void DeleteIfEmpty(string path)
    {
        bool empty;
        using (var key = _root.OpenSubKey(path)) empty = key is { ValueCount: 0, SubKeyCount: 0 };
        if (empty) _root.DeleteSubKey(path, throwOnMissingSubKey: false);
    }

    private static void OpenWindowsSettings() =>
        Process.Start(new ProcessStartInfo("ms-settings:defaultapps?registeredAppUser=" + AppName) { UseShellExecute = true });

    // ---- Windows --------------------------------------------------------------------------------------

    /// <summary>Asks Windows, because it keeps the user's choice in more than one place.</summary>
    private static DefaultApp QueryDefault(string extension)
    {
        const int friendlyAppName = 4, progId = 20;
        return new(Query(progId), Query(friendlyAppName));

        string? Query(int what)
        {
            const int ignoreUnknown = 0x400;
            var text = new char[1024];
            var length = text.Length;
            return AssocQueryString(ignoreUnknown, what, extension, null, text, ref length) == 0 && length > 1 ? new string(text, 0, length - 1) : null;
        }
    }

    private const int AssociationsChanged = 0x08000000;
    private const uint Flush = 0x1000;

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, EntryPoint = "AssocQueryStringW")]
    private static extern int AssocQueryString(int flags, int what, string association, string? extra, [Out] char[] text, ref int length);

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);
}
