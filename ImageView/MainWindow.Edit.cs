using System.Collections.Specialized;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ImageView.Controls;
using ImageView.Core;
using ImageView.Dialogs;
using ImageView.Drawing;

namespace ImageView;

/// <summary>Image edits, the drawing layer, saving and the clipboard.</summary>
public partial class MainWindow
{
    private static readonly string[] Palette =
        ["#FFF24B4B", "#FFF5A623", "#FFFFDD33", "#FF43B581", "#FF3574F0", "#FF9B59F0", "#FFFFFFFF", "#FF1E1F22"];

    private bool _syncingBar;

    // ---- Transforms -----------------------------------------------------------------------------------

    private void QuarterTurn(bool right)
    {
        CommitTextEdit();
        double w = _doc!.Width, h = _doc.Height;
        var matrix = right ? new Matrix(0, 1, -1, 0, h, 0) : new Matrix(0, -1, 1, 0, 0, w);
        _doc.Replace(ImageService.Turn(_doc.Bitmap, right ? Turn.Right : Turn.Left), matrix);
        View.ZoomToFit();
    }

    private void Flip(bool horizontal)
    {
        CommitTextEdit();
        var matrix = horizontal ? new Matrix(-1, 0, 0, 1, _doc!.Width, 0) : new Matrix(1, 0, 0, -1, 0, _doc!.Height);
        _doc.Replace(ImageService.Turn(_doc.Bitmap, horizontal ? Turn.FlipHorizontal : Turn.FlipVertical), matrix);
    }

    private async Task RotateAngleAsync()
    {
        var doc = _doc!;
        var dialog = new RotateDialog(this, doc.Bitmap);
        if (dialog.ShowDialog() != true) return;
        double w = doc.Width, h = doc.Height;
        var result = await InBackground(() => ImageService.Rotate(doc.Bitmap, dialog.Angle));
        var matrix = Matrix.Identity;
        matrix.Translate(-w / 2, -h / 2);
        matrix.Rotate(dialog.Angle);
        matrix.Translate(result.PixelWidth / 2.0, result.PixelHeight / 2.0);
        doc.Replace(result, matrix);
        View.ZoomToFit();
    }

    private async Task ResizeAsync()
    {
        var doc = _doc!;
        var dialog = new ResizeDialog(this, doc.Width, doc.Height);
        if (dialog.ShowDialog() != true || (dialog.NewWidth == doc.Width && dialog.NewHeight == doc.Height)) return;
        var (w, h, filter) = (dialog.NewWidth, dialog.NewHeight, dialog.Filter);
        var result = await InBackground(() => ImageService.Resize(doc.Bitmap, w, h, filter));
        doc.Replace(result, new Matrix((double)w / doc.Width, 0, 0, (double)h / doc.Height, 0, 0));
        View.ZoomToFit();
        Notify($"Resized to {w} × {h}");
    }

    private void ApplyCrop()
    {
        if (_doc == null || _busy) return;
        var area = View.CropPixels;
        if (area.Width != _doc.Width || area.Height != _doc.Height)
            _doc.Replace(ImageService.Crop(_doc.Bitmap, area), new Matrix(1, 0, 0, 1, -area.X, -area.Y));
        SetTool(CanvasTool.Select);
        View.ZoomToFit();
    }

    // ---- Tools ----------------------------------------------------------------------------------------

    private void SetTool(CanvasTool tool)
    {
        CommitTextEdit();
        EndPhotoTool();
        View.Tool = tool;
        CropBar.Visibility = tool == CanvasTool.Crop ? Visibility.Visible : Visibility.Collapsed;
        if (tool == CanvasTool.Crop) AspectBox.SelectedIndex = 0;
        UpdateUi();
    }

    private static readonly (string Name, double? Aspect)[] Aspects =
    [
        ("Free", null), ("Original", 0), ("1 : 1", 1), ("4 : 3", 4.0 / 3), ("3 : 2", 3.0 / 2), ("16 : 9", 16.0 / 9),
        ("3 : 4", 3.0 / 4), ("2 : 3", 2.0 / 3), ("9 : 16", 9.0 / 16)
    ];

    private void BuildCropBar()
    {
        AspectBox.ItemsSource = Aspects.Select(a => a.Name).ToList();
        AspectBox.SelectedIndex = 0;
    }

    private void OnAspectChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_doc == null || AspectBox.SelectedIndex < 0) return;
        var aspect = Aspects[AspectBox.SelectedIndex].Aspect;
        View.SetCropAspect(aspect == 0 ? (double)_doc.Width / _doc.Height : aspect);
        View.Focus();
    }

    private void OnCropApplyClick(object sender, RoutedEventArgs e) => ApplyCrop();
    private void OnCropCancelClick(object sender, RoutedEventArgs e) => SetTool(CanvasTool.Select);

    private void BuildDrawBar()
    {
        View.DrawSize = Settings.DrawSize;
        View.TextSize = Settings.TextSize;
        try { View.DrawColor = (Color)ColorConverter.ConvertFromString(Settings.DrawColor); }
        catch (FormatException) { View.DrawColor = (Color)ColorConverter.ConvertFromString(Palette[0]); }

        if (Settings.FillColor is { } fill)
        {
            try { View.DrawFill = (Color)ColorConverter.ConvertFromString(fill); }
            catch (FormatException) { /* no fill */ }
        }

        FillSwatches.Children.Add(CreateDot(null, "No fill", () => SetFill(null)));
        foreach (var hex in Palette)
        {
            var color = (Color)ColorConverter.ConvertFromString(hex);
            Swatches.Children.Add(CreateDot(color, null, () =>
            {
                View.DrawColor = color;
                Settings.DrawColor = hex;
                ChangeSelected("color", a => a.Color = color);
                UpdateDrawBar();
            }));
            FillSwatches.Children.Add(CreateDot(color, null, () => SetFill(color)));
        }

        foreach (var emoji in Emoji.Common)
        {
            var button = new RadioButton
            {
                Style = (Style)FindResource("IconButton"), Tag = emoji, IsChecked = emoji == View.DrawEmoji,
                Content = new Image { Source = Emoji.Picture(emoji), Width = 20, Height = 20 }
            };
            System.Windows.Automation.AutomationProperties.SetName(button, emoji);
            button.Checked += (_, _) => View.DrawEmoji = emoji;
            EmojiPanel.Children.Add(button);
        }
    }

    private void SetFill(Color? color)
    {
        View.DrawFill = color;
        Settings.FillColor = color?.ToString(CultureInfo.InvariantCulture);
        ChangeSelected("fill", a => a.Fill = color);
        UpdateDrawBar();
    }

    /// <summary>A round colour button; no colour is a circle with a line through it.</summary>
    private static Border CreateDot(Color? color, string? tip, Action pick)
    {
        var dot = new Border
        {
            Width = 24, Height = 24, CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(2), Background = Brushes.Transparent,
            Cursor = Cursors.Hand, Tag = color, ToolTip = tip,
            Child = color is { } c
                ? new Border
                {
                    Width = 16, Height = 16, CornerRadius = new CornerRadius(8), Background = new SolidColorBrush(c),
                    BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromArgb(70, 128, 128, 128))
                }
                : new Icon { Kind = "none", HorizontalAlignment = HorizontalAlignment.Center }
        };
        dot.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            pick();
        };
        return dot;
    }

    private static void MarkDot(Panel dots, Color? color)
    {
        foreach (Border dot in dots.Children)
        {
            if ((Color?)dot.Tag == color) dot.SetResourceReference(Border.BorderBrushProperty, "Accent");
            else dot.BorderBrush = Brushes.Transparent;
        }
    }

    private void UpdateDrawBar()
    {
        if (_syncingBar) return;
        var selected = View.Selected;
        ShapeKind? kind = selected?.Kind ?? View.Tool switch
        {
            CanvasTool.Select or CanvasTool.Crop or CanvasTool.Adjust or CanvasTool.RedEye or CanvasTool.Cutout => null,
            CanvasTool.Emoji => ShapeKind.Picture,
            var tool => Enum.Parse<ShapeKind>(tool.ToString())
        };
        DrawBar.Visibility = _doc != null && kind != null ? Visibility.Visible : Visibility.Collapsed;
        if (kind == null) return;

        _syncingBar = true;
        var text = kind == ShapeKind.Text;
        SizeLabel.Text = text ? "Size" : "Width";
        // Set the range before the value: a slider clamps to whatever range it has at the time.
        SizeSlider.Minimum = text ? 10 : 1;
        SizeSlider.Maximum = text ? 150 : 24;
        var unit = View.Unit * (kind == ShapeKind.Marker ? 5 : 1);
        SizeSlider.Value = text ? selected?.FontSize / View.Unit ?? View.TextSize : selected?.Thickness / unit ?? View.DrawSize;
        SizeText.Text = SizeSlider.Value.ToString("0");
        MarkDot(Swatches, selected?.Color ?? View.DrawColor);
        MarkDot(FillSwatches, selected != null ? selected.Fill : View.DrawFill);
        RemoveShape.Visibility = selected != null ? Visibility.Visible : Visibility.Collapsed;
        LineOptions.Visibility = kind != ShapeKind.Picture ? Visibility.Visible : Visibility.Collapsed;
        BorderLabel.Visibility = FillOptions.Visibility = Annotation.HasFill(kind) ? Visibility.Visible : Visibility.Collapsed;
        EmojiPanel.Visibility = View.Tool == CanvasTool.Emoji ? Visibility.Visible : Visibility.Collapsed;

        _syncingBar = false;
    }

    private void OnSizeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncingBar || _doc == null) return;
        var value = Math.Round(e.NewValue);
        if (SizeLabel.Text == "Size")
        {
            View.TextSize = Settings.TextSize = value;
            ChangeSelected("size", a => a.FontSize = value * View.Unit);
        }
        else
        {
            View.DrawSize = Settings.DrawSize = value;
            ChangeSelected("size", a => a.Thickness = value * View.Unit * (a.Kind == ShapeKind.Marker ? 5 : 1));
        }

        SizeText.Text = value.ToString("0");
        StyleTextBox();
    }

    private void OnRemoveShapeClick(object sender, RoutedEventArgs e) => View.DeleteSelected();

    private void ChangeSelected(string what, Action<Annotation> change)
    {
        if (_editing != null)
        {
            change(_editing);
            StyleTextBox();
            return;
        }

        if (_doc == null || View.Selected is not { } shape) return;
        var before = _doc.Capture();
        change(shape);
        _doc.Commit(before, $"{what}{shape.GetHashCode()}");
    }

    // ---- Typing text on the canvas --------------------------------------------------------------------

    private TextBox? _textBox;
    private Annotation? _editing;
    private EditorDocument.Snapshot? _textBefore;
    private bool _textIsNew;

    private void BeginTextEdit(Annotation target, bool isNew)
    {
        CommitTextEdit();
        if (_doc == null) return;
        _editing = target;
        _textIsNew = isNew;
        _textBefore = _doc.Capture();
        if (!isNew) View.Select(target);
        View.Hidden = target;
        View.Redraw();

        _textBox = new TextBox
        {
            Text = target.Text, AcceptsReturn = true, Height = double.NaN, MinWidth = 20, Padding = new Thickness(0), BorderThickness = new Thickness(0),
            FontWeight = FontWeights.SemiBold, FontFamily = new FontFamily("Segoe UI, Inter, Arial"), Template = TextTemplate()
        };
        _textBox.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape || (e.Key == Key.Return && Keyboard.Modifiers == ModifierKeys.Control))
            {
                e.Handled = true;
                CommitTextEdit();
                View.Focus();
            }
        };
        TextHost.Children.Add(_textBox);
        StyleTextBox();
        PlaceTextBox();
        var box = _textBox;
        // The click that opened the box still has to finish before the focus can stay here.
        Dispatcher.BeginInvoke(() =>
        {
            box.Focus();
            box.CaretIndex = box.Text.Length;
        }, System.Windows.Threading.DispatcherPriority.Input);
    }

    /// <summary>A bare text box with a thin outline, so the text sits exactly where it will be drawn.</summary>
    private static ControlTemplate TextTemplate()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        var host = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost");
        host.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden);
        host.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden);
        border.AppendChild(host);
        return new ControlTemplate(typeof(TextBox)) { VisualTree = border };
    }

    private void StyleTextBox()
    {
        if (_textBox == null || _editing == null) return;
        var brush = new SolidColorBrush(_editing.Color);
        _textBox.Foreground = brush;
        _textBox.CaretBrush = brush;
        _textBox.FontSize = _editing.FontSize;
    }

    /// <summary>The box lives in image coordinates and gets the same transform as the finished text.</summary>
    private void PlaceTextBox()
    {
        if (_textBox == null || _editing == null) return;
        var m = Matrix.Identity;
        m.Translate(_editing.A.X - 2, _editing.A.Y); // a text box insets its content by 2
        m.Append(_editing.Transform);
        m.Append(View.ViewMatrix);
        _textBox.RenderTransform = new MatrixTransform(m);
    }

    private void CommitTextEdit() => EndTextEdit(true);
    private void CancelTextEdit() => EndTextEdit(false);

    private void EndTextEdit(bool keep)
    {
        if (_textBox == null || _editing == null) return;
        var (box, shape, before) = (_textBox, _editing, _textBefore!);
        _textBox = null;
        _editing = null;
        _textBefore = null;
        TextHost.Children.Remove(box);
        View.Hidden = null;

        var text = box.Text.TrimEnd().ReplaceLineEndings("\n");
        if (keep && _doc != null)
        {
            var original = _textIsNew ? null : before.Layer.ElementAtOrDefault(_doc.Layer.IndexOf(shape));
            shape.Text = text;
            if (_textIsNew && text.Length > 0) _doc.Layer.Add(shape);
            else if (!_textIsNew && text.Length == 0) _doc.Layer.Remove(shape);

            var changed = _textIsNew ? text.Length > 0
                : original == null || original.Text != text || original.Color != shape.Color || original.FontSize != shape.FontSize;
            if (changed) _doc.Commit(before);
            if (_doc.Layer.Contains(shape)) View.Select(shape);
        }

        View.Redraw();
    }

    // ---- Saving ---------------------------------------------------------------------------------------

    private async Task SaveAsync()
    {
        CommitTextEdit();
        var doc = _doc!;
        string? reason = null;
        var format = _path == null ? null : ImageFormats.ForPath(_path);
        if (_path != null)
        {
            if (format == null)
                reason = $"{Path.GetExtension(_path).TrimStart('.').ToUpperInvariant()} files can be viewed but not written. Choose another format; the original stays as it is.";
            else if (doc.CutOut && !format.HasAlpha)
                reason = $"The background is transparent now, which {format.Name} files cannot be. Choose PNG or WebP to keep it that way; the original stays as it is.";
            else if (doc.Source is { FrameCount: > 1 })
                reason = "This file has several pages. Only the current page will be saved, so choose a new name to keep the others.";
            else if (ImageService.IsHighBitDepth(_path))
                reason = "This file has more than 8 bits per colour. Editing uses 8 bits, so choose a new name to keep the original quality.";
            else if (!format.HasMetadata && doc.Source is { } s
                     && ((s.Xmp ?? s.Iptc) != null || s.Metadata.Any(m => m.Group is "Camera" or "Exposure" or "Location")))
                reason = $"This file has camera data or a description, which Image View cannot write to {format.Name}. Choose JPEG, PNG or WebP to keep it.";
        }

        if (_path == null || format == null || reason != null)
        {
            await SaveAsAsync(reason);
            return;
        }

        if (doc.IsChangedOnDisk(_path))
        {
            var message = $"“{Path.GetFileName(_path)}” was changed by another program after you opened it. Overwriting it replaces those changes with your picture.";
            switch (MessageDialog.Show(this, "File has changed", message, "Save As…", "Overwrite", "Cancel"))
            {
                case 0:
                    await SaveAsAsync("Choose a new name to keep the changed file as it is.", format.Extension);
                    return;
                case 2:
                    return;
            }
        }

        var quality = Math.Max(90, doc.Source?.Quality ?? 0);
        await WriteAsync(doc, _path, new SaveOptions(format, quality, true));
        doc.Stamp = FileStamp.Of(_path);
        _folder.Refresh();
        SetList();
        UpdateInfo();
        Notify(HiddenLayerNote(doc) ?? "Saved");
    }

    private async Task SaveAsAsync(string? reason, string extension = ".png")
    {
        CommitTextEdit();
        var doc = _doc!;
        var folder = _path != null ? Path.GetDirectoryName(_path)! : _folder.Folder ?? Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        var name = _path != null ? Path.GetFileName(_path) : $"Image {DateTime.Now:yyyy-MM-dd HHmmss}.png";
        // When saving over the original would lose something, suggest a free name instead.
        if (reason != null) name = Path.GetFileNameWithoutExtension(name) + " edited" + extension;
        var format = ImageFormats.ForPath(name) ?? ImageFormats.SaveFormats[0];
        if (reason != null) name = Path.GetFileName(FileOperations.UniquePath(Path.Combine(folder, name)));

        var hasMetadata = doc.Source is { } s && (s.Exif ?? s.Iptc ?? s.Xmp) != null;
        var dialog = new ExportDialog(this, folder, name, format, hasMetadata, reason);
        if (dialog.ShowDialog() != true) return;

        await WriteAsync(doc, dialog.FullPath, dialog.Options);
        var target = Path.GetDirectoryName(dialog.FullPath)!;
        var sameFolder = _folder.Folder != null && string.Equals(Path.TrimEndingDirectorySeparator(target), Path.TrimEndingDirectorySeparator(_folder.Folder), StringComparison.OrdinalIgnoreCase);
        // Stay in the folder being browsed; only a picture without a home takes us to its new one.
        if (_path == null || sameFolder)
        {
            _path = dialog.FullPath;
            doc.Stamp = FileStamp.Of(_path);
            if (sameFolder) _folder.Refresh();
            else OpenFolder(target);
            SetList();
        }

        UpdateInfo();
        Notify(HiddenLayerNote(doc) ?? $"Saved {Path.GetFileName(dialog.FullPath)}" + (sameFolder ? "" : $" to {target}"));
    }

    private static string? HiddenLayerNote(EditorDocument doc) =>
        !doc.LayerVisible && doc.Layer.Count > 0 ? "Saved without the hidden drawing layer" : null;

    private async Task WriteAsync(EditorDocument doc, string path, SaveOptions options)
    {
        var pixels = doc.Flatten();
        await InBackground(() =>
        {
            ImageService.Save(pixels, path, options, doc.Source);
            return true;
        });
        _cache.Remove(path);
        doc.MarkSaved();
    }

    // ---- Clipboard ------------------------------------------------------------------------------------

    public SystemClipboard SystemClipboard { get; set; } = new();

    private void CopyImage()
    {
        CommitTextEdit();
        var image = _doc!.Flatten();
        var data = new DataObject();
        data.SetImage(image);
        // PNG keeps transparency; most apps prefer it over the plain bitmap.
        data.SetData("PNG", new MemoryStream(ImageService.ToPng(image)));
        SetClipboard(data);
        Notify("Image copied");
    }

    private void CopyText(string text)
    {
        SetClipboard(new DataObject(DataFormats.UnicodeText, text));
        Notify("Copied: " + Shorten(text));
    }

    private void SetClipboard(DataObject data)
    {
        try { SystemClipboard.Set(data); }
        catch (COMException) { throw new IOException("The clipboard is in use by another app. Try again."); }
    }

    private async Task PasteAsync()
    {
        BitmapSource? image;
        StringCollection? files;
        try { (image, files) = ReadClipboard(); }
        catch (COMException) { throw new IOException("The clipboard is in use by another app. Try again."); }

        if (files is { Count: > 0 } && files[0] is { } file)
        {
            OpenPath(file);
            return;
        }

        if (image == null)
        {
            Notify("There is no image on the clipboard.");
            return;
        }

        if (!await TryLeaveAsync()) return;
        _loading.Cancel();
        SetTool(CanvasTool.Select);
        _path = null;
        SyncList();
        var doc = new EditorDocument(image, null);
        doc.MarkUnsaved();
        SetDocument(doc);
        View.Focus();
    }

    /// <summary>Puts the picture on the clipboard, or a copied picture file, on the drawing layer.</summary>
    private async Task PasteIntoAsync()
    {
        CommitTextEdit();
        BitmapSource? image;
        StringCollection? files;
        try { (image, files) = ReadClipboard(); }
        catch (COMException) { throw new IOException("The clipboard is in use by another app. Try again."); }

        if (files?.Cast<string>().FirstOrDefault(ImageFormats.IsImage) is { } file)
            image = await InBackground(() => ImageService.Load(file).Bitmap);

        if (image == null)
        {
            Notify("There is no image on the clipboard.");
            return;
        }

        if (image.CanFreeze) image.Freeze();
        SetTool(CanvasTool.Select);
        View.AddPicture(image);
        View.Focus();
    }

    private (BitmapSource? Image, StringCollection? Files) ReadClipboard()
    {
        if (SystemClipboard.HasFiles) return (null, SystemClipboard.Files);
        if (SystemClipboard.Png is MemoryStream png)
        {
            try { return (ImageService.FromBytes(png.ToArray()), null); }
            catch (ImageMagick.MagickException) { /* fall back to the plain bitmap */ }
        }

        // The alpha channel of a plain clipboard bitmap is usually garbage.
        return (SystemClipboard.Image is { } bitmap ? ImageService.DropAlpha(bitmap) : null, null);
    }
}
