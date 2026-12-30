using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using KreatonView.Controls;
using KreatonView.Core;
using KreatonView.Dialogs;
using KreatonView.Drawing;
using Microsoft.Win32;

namespace KreatonView;

/// <summary>Opening, browsing and managing files.</summary>
public partial class MainWindow
{
    private readonly FolderBrowser _folder = new();
    private readonly ImageCache _cache = new();
    private CancellationTokenSource _loading = new();
    private EditorDocument? _doc;
    private string? _path;     // the current file; null for a pasted image
    private int _lastIndex;    // where to continue browsing when the current file is gone
    private bool _busy, _syncingList;

    private void OpenDialog()
    {
        var dialog = new OpenFileDialog { Filter = ImageFormats.OpenFilter };
        if (_folder.Folder != null) dialog.InitialDirectory = _folder.Folder;
        if (dialog.ShowDialog(this) == true) OpenPath(dialog.FileName);
    }

    /// <summary>Opens a file, or a folder at its first image.</summary>
    public void OpenPath(string path) => Run(async () =>
    {
        path = Path.GetFullPath(path);
        var isFolder = Directory.Exists(path);
        if (!isFolder && !File.Exists(path)) throw new FileNotFoundException($"“{path}” does not exist.");
        if (!await TryLeaveAsync()) return;

        OpenFolder(isFolder ? path : Path.GetDirectoryName(path)!);
        if (!isFolder) await ShowAsync(path);
        else await ShowAsync((_folder.Items.FirstOrDefault(i => i.IsImage) ?? _folder.Items.FirstOrDefault())?.Path);
    });

    private void OpenFolder(string folder)
    {
        _folder.Open(folder);
        AppSettings.Remember(Settings.RecentFolders, _folder.Folder!);
        SetList();
    }

    private void SetList()
    {
        _syncingList = true;
        FileList.ItemsSource = _folder.Items;
        _syncingList = false;
        SyncList();
    }

    private void SyncList()
    {
        _syncingList = true;
        var index = _folder.IndexOf(_path);
        if (index >= 0) _lastIndex = index;
        FileList.SelectedIndex = index;
        if (index >= 0) FileList.ScrollIntoView(_folder.Items[index]);
        _syncingList = false;
    }

    private void OnFileSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingList || FileList.SelectedItem is not FileItem item) return;
        Run(async () =>
        {
            if (await TryLeaveAsync()) await ShowAsync(item.Path);
            else SyncList();
        });
    }

    private Task StepAsync(int step)
    {
        var index = _folder.IndexOf(_path);
        // After a paste, the arrows return to where browsing left off.
        if (index < 0) return GoToAsync(_lastIndex);
        var next = index + step;
        if (next >= 0 && next < _folder.Items.Count) return GoToAsync(next);
        Notify(step > 0 ? "This is the last file in the folder." : "This is the first file in the folder.");
        return Task.CompletedTask;
    }

    private async Task GoToAsync(int index)
    {
        index = Math.Clamp(index, 0, _folder.Items.Count - 1);
        if (index < 0) return;
        var target = _folder.Items[index].Path;
        if (string.Equals(target, _path, StringComparison.OrdinalIgnoreCase) || !await TryLeaveAsync()) return;
        await ShowAsync(target);
    }

    private async Task StepPageAsync(int step)
    {
        if (_path != null && _doc?.Source is { } s && await TryLeaveAsync())
            await ShowAsync(_path, Math.Clamp(s.FrameIndex + step, 0, s.FrameCount - 1));
    }

    private async Task ReloadAsync()
    {
        if (!await TryLeaveAsync()) return;
        _folder.Refresh();
        var path = _path;
        if (path != null) _cache.Remove(path);
        if (path == null || !File.Exists(path)) path = FileNear(_lastIndex);
        SetList();
        await ShowAsync(path, path == _path ? _doc?.Source?.FrameIndex ?? 0 : 0);
    }

    private string? FileNear(int index) =>
        _folder.Items.Count == 0 ? null : _folder.Items[Math.Clamp(index, 0, _folder.Items.Count - 1)].Path;

    /// <summary>Shows a file without asking about unsaved changes. A newer call overtakes a slower older one.</summary>
    private async Task ShowAsync(string? path, int frame = 0)
    {
        _loading.Cancel();
        _loading = new CancellationTokenSource();
        var token = _loading.Token;

        CancelTextEdit();
        SetTool(CanvasTool.Select);
        _path = path;
        _doc = null;
        SyncList();
        View.IsHitTestVisible = false;
        Welcome.Visibility = path == null ? Visibility.Visible : Visibility.Collapsed;
        View.Focus();
        UpdateUi();

        if (path == null)
        {
            SetDocument(null);
            return;
        }

        if (!ImageFormats.IsImage(path))
        {
            ShowPlaceholder(path, "No preview for this file type");
            return;
        }

        var loading = _cache.GetAsync(path, frame, token);
        // The previous picture stays up for a moment, so fast steps do not flicker.
        if (await Task.WhenAny(loading, Task.Delay(180)) != loading && !token.IsCancellationRequested)
        {
            View.Show(null);
            Placeholder.Visibility = Visibility.Collapsed;
            LoadingText.Visibility = Visibility.Visible;
        }

        LoadedImage? image;
        try
        {
            image = await loading;
        }
        catch (Exception e)
        {
            if (!token.IsCancellationRequested) ShowPlaceholder(path, "This image could not be opened\n" + Shorten(e.Message.Split(" @ ")[0].Replace(" in file `'", "")));
            return;
        }

        if (image == null || token.IsCancellationRequested) return;
        SetDocument(new EditorDocument(image.Bitmap, image));
        Preload(path, token);
    }

    private static string Shorten(string message) => message.Length > 160 ? message[..160] + "…" : message;

    private void SetDocument(EditorDocument? doc)
    {
        _doc = doc;
        if (doc != null) doc.Changed += UpdateUi;
        LoadingText.Visibility = Visibility.Collapsed;
        Placeholder.Visibility = Visibility.Collapsed;
        if (doc != null) Welcome.Visibility = Visibility.Collapsed;
        View.IsHitTestVisible = doc != null;
        View.Show(doc);
        UpdateInfo();
        UpdateUi();
    }

    private void ShowPlaceholder(string path, string message)
    {
        SetDocument(null);
        var info = new FileInfo(path);
        var ext = info.Extension.TrimStart('.').ToUpperInvariant();
        PlaceholderType.Text = ext.Length is > 0 and <= 6 ? ext : "";
        PlaceholderName.Text = info.Name;
        PlaceholderInfo.Text = message + (info.Exists ? $"\n{FileOperations.FormatSize(info.Length)}  ·  {info.LastWriteTime:g}" : "");
        Placeholder.Visibility = Visibility.Visible;
    }

    private void Preload(string path, CancellationToken token)
    {
        var index = _folder.IndexOf(path);
        if (index < 0) return;
        foreach (var i in new[] { index + 1, index - 1 })
        {
            if (i < 0 || i >= _folder.Items.Count || !_folder.Items[i].IsImage || _folder.Items[i].Length > 80_000_000) continue;
            // Failures show up when the file is actually opened.
            _cache.GetAsync(_folder.Items[i].Path, 0, token).ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
        }
    }

    private void OnFolderChangedOnDisk()
    {
        if (_busy)
        {
            _folder.CheckAgain();
            return;
        }

        _folder.Refresh();
        SetList();
        UpdateUi();
        // The open file vanished: move on, unless there are edits that would be lost.
        if (_path != null && !File.Exists(_path) && _doc?.IsDirty != true)
            Run(() => ShowAsync(FileNear(_lastIndex)));
    }

    /// <summary>Asks about unsaved changes. Returns false if the user wants to stay.</summary>
    private async Task<bool> TryLeaveAsync()
    {
        CommitTextEdit();
        if (_doc?.IsDirty != true) return true;
        var name = _path != null ? $"“{Path.GetFileName(_path)}” has" : "The pasted image has";
        switch (MessageDialog.Show(this, "Save changes?", $"{name} unsaved changes.", "Save", "Don't Save", "Cancel"))
        {
            case 0:
                await SaveAsync();
                return !_doc.IsDirty;
            case 1:
                return true;
            default:
                return false;
        }
    }

    // ---- File management ------------------------------------------------------------------------------

    private async Task TransferAsync(bool move)
    {
        // A move takes the file away, so settle edits first. A copy leaves everything as it is.
        if (move && !await TryLeaveAsync()) return;
        var source = _path!;
        var dialog = new TransferDialog(this, source, move);
        if (dialog.ShowDialog() != true) return;

        var target = dialog.TargetPath;
        await InBackground(() =>
        {
            if (move) File.Move(source, target, dialog.Overwrite);
            else File.Copy(source, target, dialog.Overwrite);
            return true;
        });

        var place = Path.GetDirectoryName(target);
        if (move)
        {
            await LeaveFileAsync();
            Notify($"Moved to {place}");
        }
        else
        {
            Notify(_doc?.IsDirty == true ? $"Copied to {place}, without your unsaved changes" : $"Copied to {place}");
        }
    }

    private async Task DeleteAsync(bool forever)
    {
        var path = _path!;
        var name = Path.GetFileName(path);
        var ok = forever
            ? MessageDialog.Show(this, "Delete permanently?", $"“{name}” will be deleted for good. This cannot be undone.", "Delete", "Cancel")
            : MessageDialog.Show(this, "Delete file?", $"“{name}” will be moved to the recycle bin.", "Delete", "Cancel");
        if (ok != 0) return;

        CancelTextEdit();
        if (forever) File.Delete(path);
        else if (!FileOperations.Recycle(path, new WindowInteropHelper(this).Handle)) return;
        await LeaveFileAsync();
        Notify($"Deleted {name}");
    }

    /// <summary>After the current file left the folder, shows the one that took its place.</summary>
    private Task LeaveFileAsync()
    {
        _cache.Remove(_path!);
        _folder.Refresh();
        _path = null;
        var next = FileNear(_lastIndex);
        SetList();
        return ShowAsync(next);
    }

    private async Task RenameAsync()
    {
        if (!await TryLeaveAsync()) return;
        var path = _path!;
        var name = MessageDialog.AskFileName(this, "Rename File", Path.GetFileName(path), "Rename");
        if (name == null || name == Path.GetFileName(path)) return;
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) throw new IOException("That file name is not valid.");
        var target = Path.Combine(Path.GetDirectoryName(path)!, name);
        File.Move(path, target);
        _cache.Remove(path);
        _folder.Refresh();
        _path = target;
        SetList();
        await ShowAsync(target);
    }

    private void OpenExternal() => FileOperations.OpenWithShell(_path!);
}
