using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ImageView.Controls;
using ImageView.Core;
using ImageView.Dialogs;
using ImageView.Drawing;
using Microsoft.Win32;

namespace ImageView;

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
        EndMouseChecks(); // the range is about the old list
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

    // ---- Dragging out of the list ---------------------------------------------------------------------

    private ListBoxItem? _pressed;
    private Point _pressedAt;
    private string? _dragged; // the file being dragged out of the list

    /// <summary>Hands files to Windows to drag and waits for the drop; the tests replace it.</summary>
    internal Func<DependencyObject, DataObject, DragDropEffects, DragDropEffects> StartDrag { get; set; } = DragDrop.DoDragDrop;

    /// <summary>A file opens when the button is released, so that dragging it elsewhere leaves the open picture alone.</summary>
    private void OnFilePressed(object sender, MouseButtonEventArgs e)
    {
        _pressed = null;
        var item = (ItemsControl.ContainerFromElement(FileList, (DependencyObject)e.OriginalSource) as ListBoxItem)?.DataContext as FileItem;
        if (item != null && HeldKeys() is ModifierKeys.Control or ModifierKeys.Shift)
        {
            BeginMouseChecks(item, HeldKeys() == ModifierKeys.Shift);
            e.Handled = true;
            return;
        }

        var inCheckBox = IsInCheckBox(e.OriginalSource as DependencyObject);
        _checkAnchor = inCheckBox ? item?.Path : null;
        if (inCheckBox) return; // it only selects the file for export
        _pressed = ItemsControl.ContainerFromElement(FileList, (DependencyObject)e.OriginalSource) as ListBoxItem;
        if (_pressed == null) return; // the scroll bar or the empty part
        _pressedAt = e.GetPosition(this);
        e.Handled = true;
    }

    private static bool IsInCheckBox(DependencyObject? element)
    {
        for (; element is Visual; element = VisualTreeHelper.GetParent(element))
            if (element is CheckBox) return true;
        return false;
    }

    private void OnFileReleased(object sender, MouseButtonEventArgs e)
    {
        if (_checkScroll.IsEnabled)
        {
            EndMouseChecks();
            e.Handled = true;
            return;
        }

        var pressed = _pressed;
        _pressed = null;
        if (pressed == null || ItemsControl.ContainerFromElement(FileList, (DependencyObject)e.OriginalSource) != pressed) return;
        CommitTextEdit();
        pressed.IsSelected = true;
        e.Handled = true;
    }

    private void OnFileDragged(object sender, MouseEventArgs e)
    {
        if (_checkScroll.IsEnabled)
        {
            if (e.LeftButton == MouseButtonState.Pressed) ExtendChecks(IndexAt(e.GetPosition(FileList).Y));
            else EndMouseChecks();
            e.Handled = true;
            return;
        }

        if (_pressed == null) return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            _pressed = null;
            return;
        }

        var moved = e.GetPosition(this) - _pressedAt;
        if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        var item = _pressed.DataContext as FileItem;
        _pressed = null;
        if (item != null) DragFile(item.Path);
    }

    /// <summary>Drags a file to another program. It can be copied or linked there, but not moved away; Move to… is for that.</summary>
    private void DragFile(string path)
    {
        if (!File.Exists(path)) return;
        _dragged = path;
        try
        {
            var result = StartDrag(FileList, new DataObject(DataFormats.FileDrop, new[] { path }), DragDropEffects.Copy | DragDropEffects.Link);
            if (result == DragDropEffects.Copy && _doc?.IsDirty == true && string.Equals(path, _path, StringComparison.OrdinalIgnoreCase))
                Notify("Copied without your unsaved changes");
        }
        finally
        {
            _dragged = null;
        }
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
        if (path != _path) _checkAnchor = null;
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
        ReleaseSegmenter();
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
        if (_path != null && !File.Exists(_path) && _doc?.IsDirty != true && !(IsPhotoTool && HasPhotoChanges))
            Run(() => ShowAsync(FileNear(_lastIndex)));
    }

    /// <summary>Asks about unsaved changes. Returns false if the user wants to stay.</summary>
    private async Task<bool> TryLeaveAsync()
    {
        CommitTextEdit();
        if (IsPhotoTool) await ApplyPhotoToolAsync();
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
        var selected = _folder.Items.Any(i => i.IsChecked && i.Path == path);
        _folder.Refresh();
        if (selected && _folder.IndexOf(target) is >= 0 and var index) _folder.Items[index].IsChecked = true;
        _path = target;
        SetList();
        await ShowAsync(target);
    }

    // ---- Exporting several files ----------------------------------------------------------------------

    private List<FileItem> Images => _folder.Items.Where(i => i.IsImage).ToList();

    // ---- Selecting several: Ctrl and Shift with the mouse, or Shift with the arrow keys

    private readonly DispatcherTimer _checkScroll = new() { Interval = TimeSpan.FromMilliseconds(60) }; // runs while the mouse selects
    private CheckRange? _checkRange;
    private string? _checkAnchor; // where Shift+click starts; the open file if there is none

    /// <summary>The modifier keys that are down; the tests replace it.</summary>
    internal Func<ModifierKeys> HeldKeys { get; set; } = () => Keyboard.Modifiers;

    /// <summary>Ctrl switches the file under the mouse, and Shift selects everything up to it. Dragging on takes more.</summary>
    private void BeginMouseChecks(FileItem item, bool upTo)
    {
        if (!item.IsImage && !upTo) return;
        FileList.CaptureMouse(); // first, because it reports a mouse move at once
        // Starting on a selected file takes the selection away
        var index = _folder.IndexOf(item.Path);
        if (!upTo) _checkAnchor = item.Path;
        var start = upTo ? _folder.IndexOf(_checkAnchor) : index;
        if (start < 0) start = _folder.IndexOf(_path);
        _checkRange = new CheckRange(_folder.Items, start >= 0 ? start : index, upTo || !item.IsChecked);
        ExtendChecks(index);
        _checkScroll.Start();
    }

    private void EndMouseChecks()
    {
        _checkScroll.Stop();
        _checkRange = null;
        if (FileList.IsMouseCaptured) FileList.ReleaseMouseCapture();
    }

    private void ExtendChecks(int index)
    {
        _settingChecks = true;
        _checkRange?.ExtendTo(index);
        _settingChecks = false;
        UpdateUi();
    }

    /// <summary>The file at a height in the list. Above and below the list, it is the first and last one in view.</summary>
    private int IndexAt(double y)
    {
        var hit = FileList.InputHitTest(new Point(30, Math.Clamp(y, 1, Math.Max(1, FileList.ActualHeight - 10)))) as DependencyObject;
        var row = hit == null ? null : ItemsControl.ContainerFromElement(FileList, hit) as ListBoxItem;
        return row == null ? _folder.Items.Count - 1 : FileList.ItemContainerGenerator.IndexFromContainer(row);
    }

    /// <summary>Scrolls while the mouse is held above or below the list.</summary>
    private void OnCheckScroll(object? sender, EventArgs e)
    {
        var y = Mouse.GetPosition(FileList).Y;
        if (Mouse.LeftButton != MouseButtonState.Pressed || (y >= 0 && y <= FileList.ActualHeight)) return;
        if (y < 0) ScrollBar.LineUpCommand.Execute(null, FileScroller);
        else ScrollBar.LineDownCommand.Execute(null, FileScroller);
        FileList.UpdateLayout();
        ExtendChecks(IndexAt(y));
    }

    private ScrollViewer? FileScroller
    {
        get
        {
            DependencyObject? part = FileList;
            while (part != null && part is not ScrollViewer) part = VisualTreeHelper.GetChildrenCount(part) > 0 ? VisualTreeHelper.GetChild(part, 0) : null;
            return part as ScrollViewer;
        }
    }

    /// <summary>Goes to the next or previous file, and selects everything from where Shift was pressed.</summary>
    private async Task CheckStepAsync(int step)
    {
        var index = _folder.IndexOf(_path);
        if (index < 0)
        {
            await StepAsync(step);
            return;
        }

        var from = _path;
        var range = _checkRange ??= new CheckRange(_folder.Items, index, true);
        ExtendChecks(index);
        var going = StepAsync(step);
        // The new file is known before its picture is loaded, unless there are changes to save first
        var known = _path != from;
        if (known) Select();
        await going;
        if (!known && _path != from) Select();

        void Select()
        {
            if (_folder.IndexOf(_path) is not (>= 0 and var now)) return;
            if (range == _checkRange) ExtendChecks(now);
            else if (_folder.Items[now].IsImage) _folder.Items[now].IsChecked = true; // a question came between and ended the range
        }
    }

    private void OnKeyReleased(object sender, KeyEventArgs e)
    {
        // The next Shift starts a new range. The mouse keeps its own until the button is released.
        if (e.Key is Key.LeftShift or Key.RightShift && !_checkScroll.IsEnabled) _checkRange = null;
    }

    private bool _settingChecks;

    private void OnFileChecked()
    {
        if (!_settingChecks) UpdateUi();
    }

    private void OnCheckAllChanged(object sender, RoutedEventArgs e)
    {
        if (_settingChecks) return;
        CheckAll();
        UpdateUi();
    }

    /// <summary>Selects every picture of the folder, or none if they all were already.</summary>
    private void CheckAll()
    {
        _checkRange = null;
        var images = Images;
        var check = !images.All(i => i.IsChecked);
        _settingChecks = true;
        images.ForEach(i => i.IsChecked = check);
        _settingChecks = false;
    }

    private void CheckCurrent()
    {
        _checkRange = null;
        var item = _folder.Items[_folder.IndexOf(_path)];
        item.IsChecked = !item.IsChecked;
    }

    private void UpdateChecks()
    {
        var images = Images;
        var count = images.Count(i => i.IsChecked);
        _settingChecks = true;
        CheckAllBox.IsChecked = count == 0 ? false : count == images.Count ? true : null;
        _settingChecks = false;
        CheckAllBox.IsEnabled = _actions["checkAll"].IsEnabled;
        ExportButton.Content = count == 1 ? "Export 1 file…" : $"Export {count:N0} files…";
        ExportButton.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task ExportCheckedAsync()
    {
        // The files are read from disk, so ask first if the open one should be saved
        if (_folder.Items.Any(i => i.IsChecked && string.Equals(i.Path, _path, StringComparison.OrdinalIgnoreCase)) && !await TryLeaveAsync()) return;
        var sources = _folder.Items.Where(i => i.IsChecked).Select(i => i.Path).ToList();
        if (sources.Count == 0) return;

        var dialog = new BatchDialog(this, sources);
        dialog.ShowDialog();
        if (dialog.Result is not { } result) return;

        var done = result.Exported == 1 ? "1 file" : $"{result.Exported:N0} files";
        var notes = new List<string>();
        if (result.Errors.Count > 0) notes.Add("These could not be exported:\n" + Some(result.Errors));
        if (result.Unchanged.Count > 0) notes.Add("These have several pages or sizes, and were copied without changes:\n" + Some(result.Unchanged));
        if (notes.Count > 0)
            MessageDialog.Show(this, result.Cancelled ? "Export stopped" : "Export finished", $"Exported {done} to {dialog.Folder}.\n\n" + string.Join("\n\n", notes), "OK");
        else
            Notify(result.Cancelled ? $"Stopped. {done} exported to {dialog.Folder}" : $"Exported {done} to {dialog.Folder}");

        static string Some(IReadOnlyList<string> lines) =>
            string.Join("\n", lines.Take(8).Select(Shorten)) + (lines.Count > 8 ? $"\nand {lines.Count - 8:N0} more" : "");
    }

    private void OpenExternal() => FileOperations.OpenWithShell(_path!);
}
