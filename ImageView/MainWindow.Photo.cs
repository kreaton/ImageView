using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ImageView.Controls;
using ImageView.Core;
using ImageView.Dialogs;

namespace ImageView;

/// <summary>Adjust, Red Eye and Remove Background. They show their result first, and change the picture on Apply.</summary>
public partial class MainWindow
{
    private const int QuickSize = 1600;

    private BitmapSource? _photo;       // the picture the tool was started on
    private BitmapSource? _photoResult; // what Apply will give, as far as it is known

    // Adjust. The quick one works on a small copy, to keep up with a slider on a large photo.
    private PhotoAdjuster? _adjuster, _quickAdjuster;
    private (int Width, int Height) _quickSize;
    private AdjustSettings? _resultSettings; // what the result was made with, once it is at full size
    private CancellationTokenSource? _fullRender;
    private bool _rendering;

    // Red eye
    private byte[] _redEyePixels = [];
    private IReadOnlyList<RedPupil> _pupils = [];
    private readonly Stack<IReadOnlyList<RedPupil>> _pupilUndo = new();

    // Remove background. The segmenter holds what it learned about one picture, which is the slow part.
    private SubjectSegmenter? _segmenter;
    private BitmapSource? _analyzed, _shade;
    private IReadOnlyList<SubjectMask> _subjects = [];
    private readonly Stack<IReadOnlyList<SubjectMask>> _subjectUndo = new();

    private bool IsPhotoTool => View.Tool is CanvasTool.Adjust or CanvasTool.RedEye or CanvasTool.Cutout;
    private bool HasPhotoChanges => View.Tool == CanvasTool.Adjust ? _adjuster != null && !AdjustPanel.Settings.IsNeutral : _photoResult != null;
    private bool CanUndoPhoto => _pupilUndo.Count > 0 || _subjectUndo.Count > 0;

    private async Task StartPhotoToolAsync(CanvasTool tool)
    {
        if (View.Tool == tool) return;
        SetTool(tool);
        var photo = _photo = _doc!.Bitmap;
        View.Focus();
        try
        {
            switch (tool)
            {
                case CanvasTool.Adjust:
                    AdjustPanel.Settings = new AdjustSettings();
                    (_adjuster, _quickAdjuster, _quickSize) = await InBackground(() => PrepareAdjust(photo));
                    break;
                case CanvasTool.RedEye:
                    PhotoHint.Text = "Looking for red eyes…";
                    (_redEyePixels, var found) = await InBackground(() =>
                    {
                        var pixels = ImageService.GetPixels(photo);
                        return (pixels, RedEye.Find(pixels, photo.PixelWidth, photo.PixelHeight, FaceFinder.FindAsync(photo).GetAwaiter().GetResult()));
                    });
                    await ShowPupilsAsync(found);
                    break;
                case CanvasTool.Cutout when _analyzed != photo:
                    PhotoHint.Text = "Analysing the picture…";
                    _analyzed = null;
                    await InBackground(() =>
                    {
                        _segmenter ??= new SubjectSegmenter(Path.Combine(AppContext.BaseDirectory, "Models"));
                        _segmenter.SetImage(ImageService.GetPixels(photo), photo.PixelWidth, photo.PixelHeight);
                        return true;
                    });
                    _analyzed = photo;
                    break;
            }
        }
        catch
        {
            SetTool(CanvasTool.Select);
            throw;
        }
    }

    private static (PhotoAdjuster, PhotoAdjuster?, (int, int)) PrepareAdjust(BitmapSource photo)
    {
        var full = new PhotoAdjuster(ImageService.GetPixels(photo), photo.PixelWidth, photo.PixelHeight);
        if (Math.Max(photo.PixelWidth, photo.PixelHeight) <= QuickSize * 3 / 2) return (full, null, default); // small enough to do without
        var small = ImageService.Shrink(photo, QuickSize);
        return (full, new PhotoAdjuster(ImageService.GetPixels(small), small.PixelWidth, small.PixelHeight), (small.PixelWidth, small.PixelHeight));
    }

    /// <summary>Forgets what the current photo tool was doing. The picture stays as it is.</summary>
    private void EndPhotoTool()
    {
        if (_photo == null) return;
        _photo = _photoResult = _shade = null;
        _fullRender?.Cancel();
        _adjuster = _quickAdjuster = null;
        _resultSettings = null;
        _redEyePixels = [];
        _pupils = [];
        _pupilUndo.Clear();
        _subjects = [];
        _subjectUndo.Clear();
        PhotoCheck.IsChecked = AdjustPanel.ShowsOriginal = false;
        View.SetPreview(null, null);
    }

    /// <summary>The model is large, so it is only kept for as long as its picture is open.</summary>
    private void ReleaseSegmenter()
    {
        _analyzed = null;
        _segmenter?.Dispose();
        _segmenter = null;
    }

    private async Task ApplyPhotoToolAsync()
    {
        var (tool, photo, result) = (View.Tool, _photo, _photoResult);
        if (photo == null) return;
        if (!HasPhotoChanges) result = null;
        else if (tool == CanvasTool.Adjust && _resultSettings != AdjustPanel.Settings)
        {
            var (adjuster, settings) = (_adjuster!, AdjustPanel.Settings);
            _fullRender?.Cancel();
            result = await InBackground(() => LikePhoto(photo, adjuster.Render(settings)));
        }

        SetTool(CanvasTool.Select);
        if (result != null) _doc!.Replace(result, Matrix.Identity, cutOut: tool == CanvasTool.Cutout);
        View.Focus();
    }

    private static BitmapSource LikePhoto(BitmapSource photo, byte[] pixels) =>
        ImageService.FromPixels(pixels, photo.PixelWidth, photo.PixelHeight, photo.Format == PixelFormats.Bgr32);

    private async Task UndoPhotoAsync()
    {
        if (_pupilUndo.Count > 0) await ShowPupilsAsync(_pupilUndo.Pop());
        else if (_subjectUndo.Count > 0) await ShowSubjectsAsync(_subjectUndo.Pop());
    }

    private void UpdatePhotoPreview()
    {
        if (View.Tool == CanvasTool.Cutout)
        {
            var preview = PhotoCheck.IsChecked == true && _photoResult != null;
            View.SetPreview(preview ? _photoResult : null, preview ? null : _shade);
        }
        else
        {
            var original = View.Tool == CanvasTool.Adjust ? AdjustPanel.ShowsOriginal : PhotoCheck.IsChecked == true;
            View.SetPreview(original ? null : _photoResult, null);
        }
    }

    private void UpdatePhotoBar()
    {
        PhotoBar.Visibility = View.Tool is CanvasTool.RedEye or CanvasTool.Cutout ? Visibility.Visible : Visibility.Collapsed;
        AdjustPanel.Visibility = View.Tool == CanvasTool.Adjust ? Visibility.Visible : Visibility.Collapsed;
        AdjustPanel.IsEnabled = PhotoButtons.IsEnabled = !_busy;
        if (!IsPhotoTool) return;
        var cutout = View.Tool == CanvasTool.Cutout;
        PhotoCheck.Content = cutout ? "Preview result" : "Show original";
        PhotoCheck.IsEnabled = PhotoApply.IsEnabled = PhotoClear.IsEnabled = HasPhotoChanges;
        PhotoClear.Visibility = cutout ? Visibility.Visible : Visibility.Collapsed;
        if (_busy) return; // it says what is going on
        PhotoHint.Text = cutout
            ? _subjects.Count == 0 ? "Click what you want to keep, or drag a box around it." : "Click to add more. Right-click to remove a part."
            : _pupils.Count switch
            {
                0 => "No red eyes found. Click one to remove the red.",
                1 => "1 red eye removed. Click any that are left, or right-click to put one back.",
                var n => $"{n} red eyes removed. Click any that are left, or right-click to put one back."
            };
    }

    private void OnPhotoCheckChanged(object sender, RoutedEventArgs e) => UpdatePhotoPreview();
    private void OnPhotoApplyClick(object sender, RoutedEventArgs e) => Run(ApplyPhotoToolAsync);
    private void OnPhotoCancelClick(object sender, RoutedEventArgs e) => SetTool(CanvasTool.Select);

    private void OnPhotoClearClick(object sender, RoutedEventArgs e) => Run(async () =>
    {
        _subjectUndo.Push(_subjects);
        await ShowSubjectsAsync([]);
    });

    private void OnPhotoClicked(Point pixel, bool remove) => Run(() => View.Tool == CanvasTool.RedEye ? ChangePupilsAsync(pixel, remove) : ChangeSubjectsAsync(pixel, remove));

    /// <summary>Keys while a photo tool is active. Returns true if the key should not do anything else here.</summary>
    private bool PhotoKey(Key key, ModifierKeys modifiers, KeyEventArgs e)
    {
        if (!IsPhotoTool) return false;
        if (_busy)
        {
            e.Handled = true;
            return true;
        }

        if (key == Key.Return && modifiers == ModifierKeys.None)
        {
            if (e.OriginalSource is not Button)
            {
                Run(ApplyPhotoToolAsync);
                e.Handled = true;
            }

            return true;
        }

        // The sliders and check boxes need the arrows, Space and Tab themselves
        return modifiers is ModifierKeys.None or ModifierKeys.Shift && key is not (Key.Escape or Key.F1)
            && (AdjustPanel.IsKeyboardFocusWithin || PhotoBar.IsKeyboardFocusWithin);
    }

    // ---- Adjust ---------------------------------------------------------------------------------------

    private void OnAutoAdjust()
    {
        if (_adjuster != null) AdjustPanel.Settings = _adjuster.Suggest() with { BlackAndWhite = AdjustPanel.Settings.BlackAndWhite };
    }

    private async void OnAdjustChanged()
    {
        _fullRender?.Cancel(); // it is out of date now
        if (_rendering) return; // the loop below sees the change
        _rendering = true;
        try
        {
            while (_adjuster is { } adjuster && _photo is { } photo && _resultSettings != AdjustPanel.Settings)
            {
                var settings = AdjustPanel.Settings;
                if (_quickAdjuster is { } quick)
                {
                    var (width, height) = _quickSize;
                    var rough = await Task.Run(() => ImageService.FromPixels(quick.Render(settings), width, height, photo.Format == PixelFormats.Bgr32));
                    if (adjuster != _adjuster) continue;
                    Show(rough, null);
                    if (settings != AdjustPanel.Settings) continue;
                }

                using var cancel = _fullRender = new CancellationTokenSource();
                try
                {
                    var result = await Task.Run(() => LikePhoto(photo, adjuster.Render(settings, cancel.Token)));
                    if (adjuster == _adjuster) Show(result, settings);
                }
                catch (OperationCanceledException)
                {
                    // Something changed meanwhile: go round again
                }
                finally
                {
                    _fullRender = null;
                }
            }
        }
        catch (Exception e)
        {
            SetTool(CanvasTool.Select);
            MessageDialog.Show(this, "That did not work", e.Message, "OK");
        }
        finally
        {
            _rendering = false;
        }

        void Show(BitmapSource picture, AdjustSettings? settings)
        {
            (_photoResult, _resultSettings) = (picture, settings);
            UpdatePhotoPreview();
        }
    }

    // ---- Red eye --------------------------------------------------------------------------------------

    private async Task ChangePupilsAsync(Point pixel, bool remove)
    {
        if (_photo is not { } photo) return;
        var near = _pupils.Where(p => p.IsNear(pixel.X, pixel.Y)).ToList();
        if (remove == (near.Count == 0)) return;
        IReadOnlyList<RedPupil> after;
        if (remove) after = [.. _pupils.Except(near)];
        else if (RedEye.FindAt(_redEyePixels, photo.PixelWidth, photo.PixelHeight, pixel.X, pixel.Y) is { } pupil) after = [.. _pupils, pupil];
        else
        {
            Notify("No red eye found there. Zoom in and click the middle of it.");
            return;
        }

        _pupilUndo.Push(_pupils);
        await ShowPupilsAsync(after);
    }

    private async Task ShowPupilsAsync(IReadOnlyList<RedPupil> pupils)
    {
        var (photo, pixels) = (_photo!, _redEyePixels);
        _photoResult = pupils.Count == 0 ? null : await InBackground(() => LikePhoto(photo, RedEye.Fix(pixels, photo.PixelWidth, pupils)));
        _pupils = pupils;
        UpdatePhotoPreview();
    }

    // ---- Remove background ----------------------------------------------------------------------------

    private async Task ChangeSubjectsAsync(Point pixel, bool remove)
    {
        if (remove && _subjects.Count == 0) return;
        await SelectAsync(s => remove ? s.Exclude(_subjects, pixel.X, pixel.Y) : [.. _subjects, s.SelectAt(pixel.X, pixel.Y)]);
    }

    private void OnPhotoBoxDrawn(Rect box) => Run(() => SelectAsync(s => [.. _subjects, s.SelectBox(box.Left, box.Top, box.Right, box.Bottom)]));

    private async Task SelectAsync(Func<SubjectSegmenter, IReadOnlyList<SubjectMask>> change)
    {
        if (_analyzed == null || _analyzed != _photo) return;
        var segmenter = _segmenter!;
        var after = await InBackground(() => change(segmenter));
        _subjectUndo.Push(_subjects);
        await ShowSubjectsAsync(after);
    }

    private async Task ShowSubjectsAsync(IReadOnlyList<SubjectMask> subjects)
    {
        var (photo, segmenter) = (_photo!, _segmenter!);
        (_photoResult, _shade) = subjects.Count == 0 ? (null, null) : await InBackground(() =>
        {
            int width = photo.PixelWidth, height = photo.PixelHeight;
            var alpha = segmenter.BuildAlpha(subjects);
            var result = ImageService.FromPixels(Cutout.Apply(ImageService.GetPixels(photo), alpha, width, height), width, height, false);

            // Darkens everything that will be removed
            var shade = BitmapSource.Create(width, height, 96, 96, PixelFormats.Indexed8, ShadePalette, Array.ConvertAll(alpha, a => (byte)((255 - a) * 0.7)), width);
            shade.Freeze();
            return ((BitmapSource?)result, (BitmapSource?)shade);
        });
        _subjects = subjects;
        if (subjects.Count == 0) PhotoCheck.IsChecked = false;
        UpdatePhotoPreview();
    }

    // Number n is black with opacity n
    private static readonly BitmapPalette ShadePalette = new(Enumerable.Range(0, 256).Select(a => Color.FromArgb((byte)a, 12, 14, 20)).ToList());
}
