using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;
using ImageView.Controls;
using ImageView.Core;
using ImageView.Dialogs;
using ImageView.Drawing;

namespace ImageView;

/// <summary>Window frame, actions and panels. Files and editing live in the other two parts.</summary>
public partial class MainWindow
{
    private readonly Dictionary<string, AppAction> _actions;
    private readonly List<ButtonBase> _actionButtons = [];
    private bool _fullScreen, _wasMaximized, _closeConfirmed;

    private static AppSettings Settings => App.Settings;

    /// <summary>The file types Windows opens in this app; the tests replace it.</summary>
    internal FileAssociations Associations { get; set; } = new();

    public MainWindow()
    {
        InitializeComponent();
        _actions = CreateActions().ToDictionary(a => a.Id);
        BindButtons(this);
        BuildMainMenu();
        BuildDrawBar();
        BuildCropBar();
        RestoreLayout();
        TitleIcon.Source = AboutDialog.LargestIcon();

        _folder.CheckedChanged += OnFileChecked;
        View.ViewChanged += OnViewChanged;
        View.SelectionChanged += UpdateDrawBar;
        View.CropChanged += () => CropText.Text = $"{View.CropPixels.Width} × {View.CropPixels.Height}";
        View.CropAccepted += ApplyCrop;
        View.PixelClicked += OnPhotoClicked;
        View.BoxDrawn += OnPhotoBoxDrawn;
        AdjustPanel.Changed += OnAdjustChanged;
        AdjustPanel.AutoRequested += OnAutoAdjust;
        AdjustPanel.OriginalChanged += UpdatePhotoPreview;
        AdjustPanel.Applied += () => Run(ApplyPhotoToolAsync);
        AdjustPanel.Cancelled += () => SetTool(CanvasTool.Select);
        View.EditText += BeginTextEdit;
        View.EditTextDone += CommitTextEdit;
        View.Covered = () => DrawBar.IsVisible ? DrawBar.TransformToVisual(View).TransformBounds(new Rect(DrawBar.RenderSize)) : Rect.Empty;
        _folder.ChangedOnDisk += OnFolderChangedOnDisk;

        PreviewKeyDown += OnShortcut;
        PreviewMouseMove += OnFileDragged;
        PreviewKeyUp += OnKeyReleased;
        Deactivated += (_, _) => EndMouseChecks();
        _checkScroll.Tick += OnCheckScroll;
        Drop += OnDropFiles;
        DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
        StateChanged += (_, _) => UpdateFrame();
        SizeChanged += (_, _) => TurnButtons.Visibility = ActualWidth < 1015 ? Visibility.Collapsed : Visibility.Visible;
        UpdateUi();
    }

    // ---- Actions --------------------------------------------------------------------------------------

    private IEnumerable<AppAction> CreateActions()
    {
        const ModifierKeys ctrl = ModifierKeys.Control, shift = ModifierKeys.Shift, alt = ModifierKeys.Alt;
        bool CanView() => _doc != null && !_busy;
        // A photo tool has to be applied or cancelled first
        bool HasDoc() => CanView() && !IsPhotoTool;
        bool HasFile() => _path != null && !_busy && !IsPhotoTool;
        bool HasList() => _folder.Items.Count > 0 && !_busy;
        bool HasPages() => _doc?.Source is { FrameCount: > 1 } && !_busy;
        AppAction Tool(CanvasTool t, string title, string icon, Key key) =>
            new("tool" + t, title, icon, () => SetTool(t), HasDoc, new Shortcut(key));

        AppAction PhotoTool(CanvasTool t, string title, string icon, Key key) =>
            new("tool" + t, title, icon, () => Run(() => StartPhotoToolAsync(t)), () => HasDoc() || (CanView() && View.Tool == t), new Shortcut(key));

        // File
        yield return new("open", "Open…", "folder", OpenDialog, null, new Shortcut(Key.O, ctrl));
        yield return new("save", "Save", "save", () => Run(SaveAsync), () => HasDoc() && _doc!.IsDirty, new Shortcut(Key.S, ctrl));
        yield return new("saveAs", "Save As…", null, () => Run(() => SaveAsAsync(null)), HasDoc, new Shortcut(Key.S, ctrl | shift), new Shortcut(Key.S));
        yield return new("rename", "Rename…", null, () => Run(RenameAsync), HasFile, new Shortcut(Key.F2));
        yield return new("moveTo", "Move to…", "moveTo", () => Run(() => TransferAsync(true)), HasFile, new Shortcut(Key.F7));
        yield return new("copyTo", "Copy to…", "copyTo", () => Run(() => TransferAsync(false)), HasFile, new Shortcut(Key.F8));
        yield return new("export", "Export Selected Files…", "export", () => Run(ExportCheckedAsync), () => !_busy && !IsPhotoTool && _folder.Items.Any(i => i.IsChecked), new Shortcut(Key.E, ctrl | shift));
        yield return new("delete", "Delete", "trash", () => Run(() => DeleteAsync(false)), HasFile, new Shortcut(Key.Delete));
        yield return new("deleteForever", "Delete Permanently", null, () => Run(() => DeleteAsync(true)), HasFile, new Shortcut(Key.Delete, shift));
        yield return new("openExternal", "Open in Default App", "external", OpenExternal, HasFile);
        yield return new("reveal", "Show in Explorer", null, () => FileOperations.ShowInExplorer(_path!), HasFile, new Shortcut(Key.E, ctrl));
        yield return new("formats", "Default Image Formats…", null, () => new FormatsDialog(this, Associations).ShowDialog(), null);
        yield return new("exit", "Exit", null, Close, null);

        // Edit
        yield return new("undo", "Undo", "undo", () => { if (IsPhotoTool) Run(UndoPhotoAsync); else _doc!.Undo(); }, () => IsPhotoTool ? !_busy && CanUndoPhoto : HasDoc() && _doc!.CanUndo, new Shortcut(Key.Z, ctrl));
        yield return new("redo", "Redo", "redo", () => _doc!.Redo(), () => HasDoc() && _doc!.CanRedo, new Shortcut(Key.Z, ctrl | shift), new Shortcut(Key.Y, ctrl));
        yield return new("copy", "Copy Image", "copyTo", CopyImage, HasDoc, new Shortcut(Key.C, ctrl));
        yield return new("checkAll", "Select All Files for Export", null, CheckAll, () => !_busy && _folder.Items.Any(i => i.IsImage), new Shortcut(Key.A, ctrl));
        yield return new("check", "Select This File for Export", null, CheckCurrent, () => !_busy && _folder.IndexOf(_path) is >= 0 and var i && _folder.Items[i].IsImage, new Shortcut(Key.X));
        yield return new("copyPath", "Copy File Path", null, () => CopyText(_path!), HasFile, new Shortcut(Key.C, ctrl | shift));
        yield return new("paste", "Paste as New Image", "paste", () => Run(PasteAsync), () => !_busy, new Shortcut(Key.V, ctrl));

        yield return new("pasteInto", "Paste into This Picture", "image", () => Run(PasteIntoAsync), HasDoc, new Shortcut(Key.V, ctrl | shift));

        // Image
        yield return new("rotateLeft", "Rotate Left", "rotateLeft", () => QuarterTurn(false), HasDoc, new Shortcut(Key.L));
        yield return new("rotateRight", "Rotate Right", "rotateRight", () => QuarterTurn(true), HasDoc, new Shortcut(Key.R));
        yield return new("rotateAngle", "Rotate by Angle…", null, () => Run(RotateAngleAsync), HasDoc, new Shortcut(Key.U, ctrl));
        yield return new("flipH", "Flip Horizontally", "flipH", () => Flip(true), HasDoc, new Shortcut(Key.H));
        yield return new("flipV", "Flip Vertically", "flipV", () => Flip(false), HasDoc, new Shortcut(Key.V));
        yield return new("resize", "Resize…", "resize", () => Run(ResizeAsync), HasDoc, new Shortcut(Key.R, ctrl));
        yield return PhotoTool(CanvasTool.Adjust, "Adjust Light and Colour", "adjust", Key.G);
        yield return PhotoTool(CanvasTool.RedEye, "Remove Red Eyes", "redEye", Key.Y);
        yield return PhotoTool(CanvasTool.Cutout, "Remove Background", "cutout", Key.K);

        // View
        yield return new("prev", "Previous File", "left", () => Run(() => StepAsync(-1)), HasList, new Shortcut(Key.Left), new Shortcut(Key.Back), new Shortcut(Key.Up));
        yield return new("next", "Next File", "right", () => Run(() => StepAsync(1)), HasList, new Shortcut(Key.Right), new Shortcut(Key.Space), new Shortcut(Key.Down));
        yield return new("checkPrev", "Select and Go to Previous File", null, () => Run(() => CheckStepAsync(-1)), HasList, new Shortcut(Key.Up, shift), new Shortcut(Key.Left, shift));
        yield return new("checkNext", "Select and Go to Next File", null, () => Run(() => CheckStepAsync(1)), HasList, new Shortcut(Key.Down, shift), new Shortcut(Key.Right, shift));
        yield return new("first", "First File", null, () => Run(() => GoToAsync(0)), HasList, new Shortcut(Key.Home));
        yield return new("last", "Last File", null, () => Run(() => GoToAsync(_folder.Items.Count - 1)), HasList, new Shortcut(Key.End));
        yield return new("prevPage", "Previous Page", "left", () => Run(() => StepPageAsync(-1)), () => HasPages() && _doc!.Source!.FrameIndex > 0, new Shortcut(Key.PageUp));
        yield return new("nextPage", "Next Page", "right", () => Run(() => StepPageAsync(1)), () => HasPages() && _doc!.Source!.FrameIndex < _doc.Source.FrameCount - 1, new Shortcut(Key.PageDown));
        yield return new("refresh", "Reload", null, () => Run(ReloadAsync), () => _folder.Folder != null && !_busy, new Shortcut(Key.F5));
        yield return new("zoomIn", "Zoom In", "plus", () => View.ZoomStep(1), CanView, new Shortcut(Key.OemPlus), new Shortcut(Key.Add), new Shortcut(Key.OemPlus, ctrl), new Shortcut(Key.Add, ctrl), new Shortcut(Key.OemPlus, shift));
        yield return new("zoomOut", "Zoom Out", "minus", () => View.ZoomStep(-1), CanView, new Shortcut(Key.OemMinus), new Shortcut(Key.Subtract), new Shortcut(Key.OemMinus, ctrl), new Shortcut(Key.Subtract, ctrl));
        yield return new("zoomFit", "Fit to Window", "fit", () => View.ZoomToFit(), CanView, new Shortcut(Key.F), new Shortcut(Key.D0, ctrl));
        yield return new("zoomActual", "Actual Size", null, () => View.SetZoom(1), CanView, new Shortcut(Key.D1), new Shortcut(Key.D1, ctrl));
        yield return new("fullScreen", "Full Screen", null, ToggleFullScreen, null, new Shortcut(Key.F11), new Shortcut(Key.Return));
        yield return new("files", "Files", "folder", () => TogglePanel(true), null, new Shortcut(Key.D1, alt));
        yield return new("info", "Image Info (EXIF)", "exif", () => TogglePanel(false), null, new Shortcut(Key.I), new Shortcut(Key.E));
        yield return new("theme", "Switch Theme", "theme", SwitchTheme, null);
        yield return new("shortcuts", "Keyboard Shortcuts", null, () => new ShortcutsDialog(this, _actions.Values).ShowDialog(), null, new Shortcut(Key.F1));
        yield return new("about", "About Image View", "info", () => new AboutDialog(this).ShowDialog(), null);

        // Draw
        yield return Tool(CanvasTool.Select, "Select and Pan", "select", Key.Q);
        yield return Tool(CanvasTool.Crop, "Crop", "crop", Key.C);
        yield return Tool(CanvasTool.Rectangle, "Rectangle", "rect", Key.B);
        yield return Tool(CanvasTool.Ellipse, "Ellipse", "ellipse", Key.O);
        yield return Tool(CanvasTool.Line, "Line", "line", Key.N);
        yield return Tool(CanvasTool.Arrow, "Arrow", "arrow", Key.A);
        yield return new("toolBlockArrow", "Block Arrow", "blockArrow", () => SetTool(CanvasTool.BlockArrow), HasDoc, new Shortcut(Key.A, shift));
        yield return Tool(CanvasTool.Pen, "Pen", "pen", Key.P);
        yield return Tool(CanvasTool.Marker, "Highlighter", "marker", Key.M);
        yield return Tool(CanvasTool.Text, "Text", "text", Key.T);
        yield return Tool(CanvasTool.Emoji, "Emoji", "emoji", Key.J);
        yield return new("layer", "Show Drawing Layer", "layer", () => _doc!.LayerVisible = !_doc.LayerVisible, HasDoc, new Shortcut(Key.L, ctrl));
        yield return new("merge", "Merge Layer into Image", "merge", () => _doc!.MergeLayer(), HasLayer, new Shortcut(Key.M, ctrl));
        yield return new("clearLayer", "Clear Drawing Layer", null, () => _doc!.ClearLayer(), HasLayer);
        bool HasLayer() => HasDoc() && _doc!.Layer.Count > 0;
    }

    private static readonly (string Title, string[] Ids)[] MenuLayout =
    [
        ("_File", ["open", "-", "save", "saveAs", "-", "rename", "moveTo", "copyTo", "export", "delete", "deleteForever", "-", "openExternal", "reveal", "-", "formats", "-", "exit"]),
        ("_Edit", ["undo", "redo", "-", "copy", "copyPath", "paste", "pasteInto", "-", "check", "checkAll"]),
        ("_Image", ["rotateLeft", "rotateRight", "rotateAngle", "-", "flipH", "flipV", "-", "resize", "toolCrop", "-", "toolRedEye", "toolCutout", "toolAdjust"]),
        ("_Draw", ["toolSelect", "toolRectangle", "toolEllipse", "toolLine", "toolArrow", "toolBlockArrow", "toolPen", "toolMarker", "toolText", "toolEmoji", "-", "layer", "merge", "clearLayer"]),
        ("_View", ["prev", "next", "first", "last", "-", "prevPage", "nextPage", "-", "zoomIn", "zoomOut", "zoomFit", "zoomActual", "fullScreen", "-", "files", "info", "theme", "refresh"]),
        ("_Help", ["shortcuts", "-", "about"])
    ];

    /// <summary>Gives every button whose Tag names an action its icon, tooltip and click handler.</summary>
    private void BindButtons(DependencyObject parent)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        {
            if (child is ButtonBase { Tag: string id } button && _actions.TryGetValue(id, out var action))
            {
                if (button.Content == null && action.Icon != null) button.Content = new Icon { Kind = action.Icon };
                if (button.Content is Icon) button.ToolTip = action.Shortcuts.Length > 0 ? $"{action.Title}   {action.Shortcuts[0]}" : action.Title;
                button.Click += (_, _) =>
                {
                    CommitTextEdit();
                    if (action.IsEnabled) action.Run();
                    UpdateUi();
                };
                _actionButtons.Add(button);
            }

            BindButtons(child);
        }
    }

    private MenuItem CreateMenuItem(string id)
    {
        var action = _actions[id];
        var item = new MenuItem
        {
            Header = action.Title,
            Tag = id,
            InputGestureText = action.Shortcuts.Length > 0 ? action.Shortcuts[0].ToString() : "",
            IsEnabled = action.IsEnabled
        };
        if (action.Icon != null) item.Icon = new Icon { Kind = action.Icon };
        item.Click += (_, _) => action.Run();
        return item;
    }

    private void OnShortcut(object sender, KeyEventArgs e)
    {
        if (_textBox != null) return; // typing on the canvas
        if (MainMenu.IsKeyboardFocusWithin) return; // the keys choose from the menu
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var modifiers = Keyboard.Modifiers;
        if (PhotoKey(key, modifiers, e)) return;

        if (key == Key.Escape)
        {
            if (View.Tool != CanvasTool.Select) SetTool(CanvasTool.Select);
            else if (View.Selected != null) View.Select(null);
            else if (_fullScreen) ToggleFullScreen();
            e.Handled = true;
            return;
        }

        if (key == Key.Return && modifiers == ModifierKeys.None && View.Tool == CanvasTool.Crop)
        {
            ApplyCrop();
            e.Handled = true;
            return;
        }

        if (View.Selected != null && !_busy)
        {
            var step = (modifiers == ModifierKeys.Shift ? 10 : 1) * Math.Max(1, 1 / View.Zoom);
            var move = key switch
            {
                Key.Left => new Vector(-step, 0), Key.Right => new Vector(step, 0),
                Key.Up => new Vector(0, -step), Key.Down => new Vector(0, step), _ => default
            };
            if (move != default || (key == Key.Delete && modifiers == ModifierKeys.None))
            {
                if (key == Key.Delete) View.DeleteSelected();
                else View.NudgeSelected(move.X, move.Y);
                e.Handled = true;
                return;
            }
        }

        var shortcut = new Shortcut(key, modifiers);
        var action = _actions.Values.FirstOrDefault(a => a.Shortcuts.Contains(shortcut));
        if (action == null) return;
        e.Handled = true;
        if (action.IsEnabled) action.Run();
        UpdateUi();
    }

    /// <summary>Runs one operation at a time and turns failures into a dialog.</summary>
    private async void Run(Func<Task> operation)
    {
        if (_busy) return;
        try
        {
            await operation();
        }
        catch (Exception e)
        {
            System.Diagnostics.Trace.TraceError(e.ToString());
            MessageDialog.Show(this, "That did not work", e.Message, "OK");
        }
        finally
        {
            UpdateUi();
        }
    }

    /// <summary>Moves heavy pixel work off the UI thread and blocks other edits meanwhile.</summary>
    private async Task<T> InBackground<T>(Func<T> work)
    {
        _busy = true;
        UpdateUi();
        Mouse.OverrideCursor = Cursors.Wait;
        try
        {
            return await Task.Run(work);
        }
        finally
        {
            Mouse.OverrideCursor = null;
            _busy = false;
        }
    }

    // ---- UI state -------------------------------------------------------------------------------------

    private void UpdateUi()
    {
        foreach (var button in _actionButtons)
        {
            var action = _actions[(string)button.Tag];
            button.IsEnabled = action.IsEnabled;
            if (button is RadioButton radio) radio.IsChecked = action.Id == "tool" + View.Tool;
        }

        FilesToggle.IsChecked = Settings.ShowFiles;
        InfoToggle.IsChecked = Settings.ShowInfo;
        LayerToggle.IsChecked = _doc?.LayerVisible == true;

        var name = _path != null ? Path.GetFileName(_path) : _doc != null ? "Pasted image" : null;
        TabBar.Visibility = name != null && !_fullScreen ? Visibility.Visible : Visibility.Collapsed;
        TabText.Text = name;
        TabIcon.Kind = _doc != null || (_path != null && ImageFormats.IsImage(_path)) ? "image" : "file";
        DirtyDot.Visibility = _doc?.IsDirty == true ? Visibility.Visible : Visibility.Collapsed;
        Title = name == null ? "Image View" : $"{name} – Image View";

        var source = _doc?.Source;
        PagePanel.Visibility = source is { FrameCount: > 1 } ? Visibility.Visible : Visibility.Collapsed;
        if (source != null) PageText.Text = $"{source.FrameIndex + 1} / {source.FrameCount}";

        FolderName.Text = _folder.Folder == null ? "Image View" : FolderTitle(_folder.Folder);
        FilesCount.Text = _folder.Items.Count > 0 ? _folder.Items.Count.ToString("N0") : "";
        UpdateChecks();
        UpdateStatus();
        UpdateDrawBar();
        UpdatePhotoBar();
    }

    private static string FolderTitle(string folder) => Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)) is { Length: > 0 } n ? n : folder;

    private void UpdateStatus()
    {
        StatusPath.Text = _path?.Replace("\\", "  ›  ") ?? (_doc != null ? "Not saved yet" : "");
        var parts = new List<string>();
        var index = _folder.IndexOf(_path);
        if (_doc != null) parts.Add($"{_doc.Width} × {_doc.Height}");
        if (index >= 0)
        {
            parts.Add(FileOperations.FormatSize(_folder.Items[index].Length));
            parts.Add($"{index + 1} of {_folder.Items.Count}");
        }

        StatusRight.Text = string.Join("     ", parts);
        ZoomText.Text = _doc == null ? "" : $"{View.Zoom * 100:0.#}%";
        ZoomButton.IsEnabled = _doc != null;
    }

    private void OnViewChanged()
    {
        UpdateStatus();
        PlaceTextBox();
    }

    private void UpdateInfo()
    {
        if (!Settings.ShowInfo) return;
        var items = new List<MetaItem>();
        if (_path != null && new FileInfo(_path) is { Exists: true } file)
        {
            items.Add(new("File", "Name", file.Name));
            items.Add(new("File", "Size", FileOperations.FormatSize(file.Length)));
            items.Add(new("File", "Modified", file.LastWriteTime.ToString("g")));
            items.Add(new("File", "Created", file.CreationTime.ToString("g")));
        }

        if (_doc != null)
        {
            items.Add(new("Image", "Dimensions", $"{_doc.Width} × {_doc.Height}"));
            items.Add(new("Image", "Megapixels", $"{_doc.Width * (double)_doc.Height / 1e6:0.0}"));
            if (_doc.Source is { } s)
            {
                items.Add(new("Image", "Format", s.FormatName));
                if (s.DpiX > 0) items.Add(new("Image", "Resolution", $"{s.DpiX:0.#} dpi"));
                if (s.Quality > 0) items.Add(new("Image", "JPEG quality", $"about {s.Quality}"));
                if (s.FrameCount > 1) items.Add(new("Image", "Pages", s.FrameCount.ToString()));
                items.AddRange(s.Metadata);
                if (s.Metadata.Count == 0) items.Add(new("EXIF", "No EXIF data", ""));
            }
        }

        var view = new ListCollectionView(items);
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(MetaItem.Group)));
        InfoList.ItemsSource = view;
        MapLink.Visibility = _doc?.Source?.MapUrl != null ? Visibility.Visible : Visibility.Collapsed;

        FileDateButton.Visibility = Visibility.Collapsed;
        if (_path != null && _doc?.Source?.DateTaken is { } taken && new FileInfo(_path) is { Exists: true } target)
        {
            FileDateButton.Visibility = Visibility.Visible;
            FileDateButton.IsEnabled = !FileOperations.HasDate(target, taken);
            FileDateButton.ToolTip = FileDateButton.IsEnabled ? $"Changes Modified and Created to {taken:g}. This cannot be undone." : "The file already has this date";
        }
    }

    private void OnFileDateClick(object sender, RoutedEventArgs e) => Run(() =>
    {
        if (_path == null || _doc?.Source?.DateTaken is not { } taken) return Task.CompletedTask;
        var changedByOthers = _doc.IsChangedOnDisk(_path);
        FileOperations.SetDate(_path, taken);
        // The new date is no change to warn about when saving, but what another program did still is.
        if (!changedByOthers) _doc.Stamp = FileStamp.Of(_path);
        UpdateInfo();
        Notify($"File date set to {taken:g}");
        return Task.CompletedTask;
    });

    private void OnMapClick(object sender, RoutedEventArgs e)
    {
        if (_doc?.Source?.MapUrl is { } url) FileOperations.OpenWithShell(url);
    }

    private void OnInfoRightClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: MetaItem { Value.Length: > 0 } item }) CopyText(item.Value);
    }

    public void Notify(string text)
    {
        ToastText.Text = text;
        var animation = new DoubleAnimationUsingKeyFrames
        {
            KeyFrames =
            {
                new LinearDoubleKeyFrame(1, TimeSpan.FromMilliseconds(120)),
                new LinearDoubleKeyFrame(1, TimeSpan.FromMilliseconds(2800)),
                new LinearDoubleKeyFrame(0, TimeSpan.FromMilliseconds(3200))
            }
        };
        Toast.BeginAnimation(OpacityProperty, animation);
    }

    // ---- Panels, menus, theme -------------------------------------------------------------------------

    private void TogglePanel(bool files)
    {
        if (files) Settings.ShowFiles = !Settings.ShowFiles;
        else Settings.ShowInfo = !Settings.ShowInfo;
        LayoutPanels();
        UpdateInfo();
    }

    private double _filesWidth = 240, _infoWidth = 290;

    private void LayoutPanels()
    {
        // Remember what the splitter was dragged to before collapsing a column.
        if (FilesColumn.Width.Value > 0) _filesWidth = FilesColumn.Width.Value;
        if (InfoColumn.Width.Value > 0) _infoWidth = InfoColumn.Width.Value;
        var files = Settings.ShowFiles && !_fullScreen;
        var info = Settings.ShowInfo && !_fullScreen;
        FilesColumn.MinWidth = files ? 140 : 0;
        FilesColumn.Width = new GridLength(files ? _filesWidth : 0);
        FilesGap.Width = new GridLength(files ? 6 : 0);
        InfoColumn.MinWidth = info ? 200 : 0;
        InfoColumn.Width = new GridLength(info ? _infoWidth : 0);
        InfoGap.Width = new GridLength(info ? 6 : 0);
    }

    private void SwitchTheme()
    {
        Settings.DarkTheme = !Settings.DarkTheme;
        App.ApplyTheme();
    }

    private static void OpenMenu(ContextMenu menu, UIElement target)
    {
        menu.PlacementTarget = target;
        menu.Placement = PlacementMode.Bottom;
        menu.VerticalOffset = 4;
        menu.IsOpen = true;
    }

    private void BuildMainMenu()
    {
        foreach (var (title, ids) in MenuLayout)
        {
            var group = new MenuItem { Header = title };
            foreach (var id in ids) group.Items.Add(id == "-" ? new Separator() : CreateMenuItem(id));
            group.SubmenuOpened += (_, _) =>
            {
                CommitTextEdit();
                foreach (var item in group.Items.OfType<MenuItem>()) item.IsEnabled = _actions[(string)item.Tag].IsEnabled;
            };
            MainMenu.Items.Add(group);
        }
    }

    private void OnFolderClick(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu();
        menu.Items.Add(CreateMenuItem("open"));
        var folders = Settings.RecentFolders.Where(Directory.Exists).ToList();
        if (folders.Count > 0) menu.Items.Add(new Separator());
        foreach (var folder in folders)
        {
            var item = new MenuItem { Header = folder, Icon = new Icon { Kind = "folder" } };
            item.Click += (_, _) => OpenPath(folder);
            menu.Items.Add(item);
        }

        OpenMenu(menu, FolderButton);
    }

    private void OnZoomClick(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu();
        menu.Items.Add(CreateMenuItem("zoomFit"));
        menu.Items.Add(CreateMenuItem("zoomActual"));
        menu.Items.Add(new Separator());
        foreach (var percent in new[] { 25, 50, 200, 400 })
        {
            var item = new MenuItem { Header = percent + "%" };
            item.Click += (_, _) => View.SetZoom(percent / 100.0);
            menu.Items.Add(item);
        }

        OpenMenu(menu, ZoomButton);
    }

    // ---- Window ---------------------------------------------------------------------------------------

    private void OnMinimizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnMaximizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private void ToggleFullScreen()
    {
        _fullScreen = !_fullScreen;
        if (_fullScreen)
        {
            _wasMaximized = WindowState == WindowState.Maximized;
            // Windows only covers the taskbar if the window becomes borderless before it is maximized.
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
        }
        else
        {
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.CanResize;
            if (_wasMaximized) WindowState = WindowState.Maximized;
        }

        var visibility = _fullScreen ? Visibility.Collapsed : Visibility.Visible;
        foreach (var part in new UIElement[] { TitleBar, StatusBar, LeftStripe, RightStripe }) part.Visibility = visibility;
        EditorIsland.CornerRadius = new CornerRadius(_fullScreen ? 0 : 10);
        LayoutPanels();
        UpdateFrame();
        UpdateUi();
    }

    [DllImport("user32.dll")]
    private static extern int GetSystemMetricsForDpi(int index, uint dpi);

    /// <summary>A maximized window hangs over the screen edges by its frame width; pull the content back in.</summary>
    private void UpdateFrame()
    {
        MaximizeIcon.Kind = WindowState == WindowState.Maximized ? "restore" : "maximize";
        var margin = 0.0;
        if (WindowState == WindowState.Maximized && !_fullScreen)
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            const int frame = 32, padding = 92; // SM_CXSIZEFRAME, SM_CXPADDEDBORDER
            var value = (uint)dpi.PixelsPerInchX;
            margin = (GetSystemMetricsForDpi(frame, value) + GetSystemMetricsForDpi(padding, value)) / dpi.DpiScaleX;
        }

        Root.Margin = new Thickness(margin);
        if (WindowChrome.GetWindowChrome(this) is { } chrome)
        {
            var copy = (WindowChrome)chrome.Clone();
            copy.CaptionHeight = _fullScreen ? 0 : 40;
            WindowChrome.SetWindowChrome(this, copy);
        }
    }

    private void RestoreLayout()
    {
        Width = Math.Clamp(Settings.Width, MinWidth, Math.Max(MinWidth, SystemParameters.WorkArea.Width));
        Height = Math.Clamp(Settings.Height, MinHeight, Math.Max(MinHeight, SystemParameters.WorkArea.Height));
        if (Settings.Maximized) WindowState = WindowState.Maximized;
        LayoutPanels();
    }

    private void OnDropFiles(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
        {
            if (_dragged != null)
            {
                // From the list to the picture: nothing was copied, and the open file needs no opening
                e.Effects = DragDropEffects.None;
                if (string.Equals(files[0], _path, StringComparison.OrdinalIgnoreCase)) return;
            }

            Activate();
            // Opening may ask about unsaved changes, and the program the file came from waits until this returns
            Dispatcher.BeginInvoke(() => OpenPath(files[0]));
        }
    }

    protected override async void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_closeConfirmed) return;
        e.Cancel = true;
        // Let the cancelled close finish before showing dialogs or closing again.
        await System.Windows.Threading.Dispatcher.Yield();
        if (_busy)
        {
            Updater.CloseCancelled();
            return;
        }

        try
        {
            if (!await TryLeaveAsync())
            {
                Updater.CloseCancelled();
                return;
            }
        }
        catch (Exception ex)
        {
            Updater.CloseCancelled();
            MessageDialog.Show(this, "Could not save", ex.Message, "OK");
            return;
        }

        if (!_fullScreen && WindowState != WindowState.Minimized)
        {
            Settings.Maximized = WindowState == WindowState.Maximized;
            var bounds = WindowState == WindowState.Maximized ? RestoreBounds : new Rect(0, 0, ActualWidth, ActualHeight);
            (Settings.Width, Settings.Height) = (bounds.Width, bounds.Height);
        }

        Settings.Save();
        _folder.Dispose();
        _closeConfirmed = true;
        Close();
    }
}
