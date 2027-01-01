using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ImageView.Core;

namespace ImageView.Drawing;

/// <summary>The open picture: pixels, the drawing layer on top, and the undo history of both.</summary>
public sealed class EditorDocument(BitmapSource bitmap, LoadedImage? source)
{
    public sealed record Snapshot(BitmapSource Bitmap, Annotation[] Layer, int Version, bool CutOut);

    private const int MaxSteps = 60;
    private const long MaxHistoryBytes = 1L << 30;

    private readonly List<Snapshot> _undo = [];
    private readonly List<Snapshot> _redo = [];
    private int _version, _savedVersion, _lastVersion;
    private string? _mergeKey;
    private DateTime _mergeTime;
    private bool _layerVisible = true;

    public LoadedImage? Source { get; } = source;

    /// <summary>The file as this picture was last read from it or saved to it.</summary>
    public FileStamp? Stamp { get; set; } = source?.Stamp;

    /// <summary>True when saving over the file would undo what another program did to it.</summary>
    public bool IsChangedOnDisk(string path) => Stamp != null && FileStamp.Of(path) is { } now && now != Stamp;

    public BitmapSource Bitmap { get; private set; } = bitmap;
    public List<Annotation> Layer { get; private set; } = [];

    public int Width => Bitmap.PixelWidth;
    public int Height => Bitmap.PixelHeight;

    /// <summary>True when the background was removed, which a format without transparency would bring back as white.</summary>
    public bool CutOut { get; private set; }

    public bool IsDirty => _version != _savedVersion;
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    public event Action? Changed;

    public bool LayerVisible
    {
        get => _layerVisible;
        set
        {
            _layerVisible = value;
            Changed?.Invoke();
        }
    }

    public Snapshot Capture() => new(Bitmap, Layer.Select(a => a.Clone()).ToArray(), _version, CutOut);

    /// <summary>
    /// Records a change that has already been made. Consecutive commits with the same key, such as a slider
    /// being dragged, end up as one undo step.
    /// </summary>
    public void Commit(Snapshot before, string? mergeKey = null)
    {
        var merge = mergeKey != null && mergeKey == _mergeKey && DateTime.UtcNow - _mergeTime < TimeSpan.FromSeconds(1) && _undo.Count > 0;
        if (!merge) _undo.Add(before);
        _mergeKey = mergeKey;
        _mergeTime = DateTime.UtcNow;
        _redo.Clear();
        _version = ++_lastVersion;
        Trim();
        Changed?.Invoke();
    }

    /// <summary>Swaps the pixels and carries the drawing layer along.</summary>
    public void Replace(BitmapSource bitmap, Matrix layerTransform, bool cutOut = false)
    {
        var before = Capture();
        Bitmap = bitmap;
        CutOut |= cutOut;
        foreach (var a in Layer) a.Append(layerTransform);
        Commit(before);
    }

    public void MergeLayer()
    {
        if (Layer.Count == 0) return;
        var before = Capture();
        Bitmap = Render(Bitmap, Layer);
        Layer = [];
        Commit(before);
    }

    public void ClearLayer()
    {
        if (Layer.Count == 0) return;
        var before = Capture();
        Layer = [];
        Commit(before);
    }

    public void Undo() => Step(_undo, _redo);
    public void Redo() => Step(_redo, _undo);

    private void Step(List<Snapshot> from, List<Snapshot> to)
    {
        if (from.Count == 0) return;
        to.Add(Capture());
        var s = from[^1];
        from.RemoveAt(from.Count - 1);
        Bitmap = s.Bitmap;
        Layer = s.Layer.Select(a => a.Clone()).ToList();
        _version = s.Version;
        CutOut = s.CutOut;
        _mergeKey = null;
        Changed?.Invoke();
    }

    public void MarkSaved()
    {
        _savedVersion = _version;
        Changed?.Invoke();
    }

    /// <summary>For content that never existed on disk, such as a pasted image.</summary>
    public void MarkUnsaved()
    {
        _savedVersion = -1;
        Changed?.Invoke();
    }

    /// <summary>What you see: the pixels with the layer on top, unless the layer is hidden.</summary>
    public BitmapSource Flatten() => LayerVisible && Layer.Count > 0 ? Render(Bitmap, Layer) : Bitmap;

    private static BitmapSource Render(BitmapSource bitmap, IEnumerable<Annotation> layer)
    {
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.NearestNeighbor);
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(bitmap, new Rect(0, 0, bitmap.PixelWidth, bitmap.PixelHeight));
            foreach (var a in layer) a.Draw(dc);
        }

        var target = new RenderTargetBitmap(bitmap.PixelWidth, bitmap.PixelHeight, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        return bitmap.Format == PixelFormats.Bgr32 ? ImageService.DropAlpha(target) : ImageService.Materialize(target);
    }

    private void Trim()
    {
        while (_undo.Count > 1 && (_undo.Count > MaxSteps || HistoryBytes() > MaxHistoryBytes)) _undo.RemoveAt(0);
    }

    private long HistoryBytes() => _undo.Select(s => s.Bitmap).Distinct()
        .Where(b => !ReferenceEquals(b, Bitmap)).Sum(b => (long)b.PixelWidth * b.PixelHeight * 4);
}
