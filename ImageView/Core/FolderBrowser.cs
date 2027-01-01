using System.ComponentModel;
using System.IO;
using System.Windows.Threading;

namespace ImageView.Core;

public sealed class FileItem(string path, string name, bool isImage, long length, DateTime modified) : INotifyPropertyChanged
{
    private bool _isChecked;

    public string Path => path;
    public string Name => name;
    public bool IsImage => isImage;
    public long Length => length;
    public DateTime Modified => modified;

    /// <summary>Selected for export. This has nothing to do with the file that is open.</summary>
    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (_isChecked == value) return;
            _isChecked = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsChecked)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>The files of the current folder, in the same order as Explorer, kept current by a watcher.</summary>
public sealed class FolderBrowser : IDisposable
{
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private FileSystemWatcher? _watcher;

    public string? Folder { get; private set; }
    public IReadOnlyList<FileItem> Items { get; private set; } = [];

    /// <summary>Raised on the UI thread after something else changed the folder.</summary>
    public event Action? ChangedOnDisk;

    /// <summary>Raised when a file was selected for export or is no longer.</summary>
    public event Action? CheckedChanged;

    public FolderBrowser() => _refresh.Tick += (_, _) =>
    {
        _refresh.Stop();
        ChangedOnDisk?.Invoke();
    };

    /// <summary>Raises <see cref="ChangedOnDisk"/> again in a moment, for when the change could not be handled now.</summary>
    public void CheckAgain() => _refresh.Start();

    public void Open(string folder)
    {
        Folder = Path.GetFullPath(folder);
        Refresh();
        Watch();
    }

    public void Refresh()
    {
        if (Folder == null) return;
        var selected = Items.Where(i => i.IsChecked).Select(i => i.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        try
        {
            Items = new DirectoryInfo(Folder)
                .EnumerateFiles("*", new EnumerationOptions { AttributesToSkip = FileAttributes.Hidden | FileAttributes.System, IgnoreInaccessible = true })
                .Where(f => !(f.Name.StartsWith(".kreaton-") && f.Extension == ".tmp"))
                .Select(f => new FileItem(f.FullName, f.Name, ImageFormats.IsImage(f.Name), f.Length, f.LastWriteTime) { IsChecked = selected.Contains(f.FullName) })
                .OrderBy(f => f.Name, NaturalComparer.Instance)
                .ToList();
            foreach (var item in Items) item.PropertyChanged += (_, _) => CheckedChanged?.Invoke();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Items = [];
        }
    }

    public int IndexOf(string? path)
    {
        if (path == null) return -1;
        for (var i = 0; i < Items.Count; i++)
            if (string.Equals(Items[i].Path, path, StringComparison.OrdinalIgnoreCase))
                return i;
        return -1;
    }

    private void Watch()
    {
        _watcher?.Dispose();
        _watcher = null;
        try
        {
            var dispatcher = _refresh.Dispatcher;
            _watcher = new FileSystemWatcher(Folder!) { NotifyFilter = NotifyFilters.FileName };
            void Queue() => dispatcher.BeginInvoke(() => { _refresh.Stop(); _refresh.Start(); });
            _watcher.Created += (_, _) => Queue();
            _watcher.Deleted += (_, _) => Queue();
            _watcher.Renamed += (_, _) => Queue();
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception)
        {
            // Some network shares cannot be watched; F5 still works.
        }
    }

    public void Dispose()
    {
        _refresh.Stop();
        _watcher?.Dispose();
    }
}
