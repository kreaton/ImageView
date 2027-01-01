using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ImageView.Drawing;

namespace ImageView.Controls;

public enum CanvasTool { Select, Crop, Rectangle, Ellipse, Line, Arrow, Pen, Marker, Text, BlockArrow, Emoji, Adjust, RedEye, Cutout }

/// <summary>Shows the document and handles zooming, panning, cropping and drawing.</summary>
public sealed class ImageCanvas : FrameworkElement
{
    private const double MinZoom = 0.01, MaxZoom = 40, HandleSize = 8, RotateDistance = 26;

    private enum Drag { None, Pan, Move, Handle, Rotate, Draw, CropMove, CropHandle, Box }

    private readonly DrawingVisual _back = new(), _image = new(), _layer = new(), _overlay = new();
    private readonly DispatcherTimer _settle = new() { Interval = TimeSpan.FromMilliseconds(140) };

    private EditorDocument? _doc;
    private ImageSource? _drawn;
    private BitmapSource? _preview, _shade;
    private CanvasTool _tool;
    private double _zoom = 1; // device pixels per image pixel
    private Point _origin;
    private bool _fit = true;

    private Drag _drag;
    private Point _dragStart, _originStart, _lastImagePoint;
    private EditorDocument.Snapshot? _before;
    private bool _moved;
    private Annotation? _active;
    private int _handle, _cropX, _cropY;
    private Rect _cropStart;
    private Matrix _transformStart;
    private int _rotateSide;
    private Point _boxStart;

    public ImageCanvas()
    {
        ClipToBounds = true;
        Focusable = true;
        FocusVisualStyle = null;
        foreach (var v in new[] { _back, _image, _layer, _overlay }) AddVisualChild(v);
        _settle.Tick += (_, _) =>
        {
            _settle.Stop();
            ApplyScaling(false);
        };
    }

    public event Action? ViewChanged;
    public event Action? SelectionChanged;
    public event Action? CropChanged;
    public event Action? CropAccepted;
    /// <summary>A click on a pixel with the red eye or background tool. The flag is true for the right button or Alt.</summary>
    public event Action<Point, bool>? PixelClicked;
    /// <summary>A box dragged with the background tool, in image pixels.</summary>
    public event Action<Rect>? BoxDrawn;
    public event Action<Annotation, bool>? EditText;
    /// <summary>A click next to the text that is being typed.</summary>
    public event Action? EditTextDone;

    public Color DrawColor { get; set; } = Colors.Red;
    public double DrawSize { get; set; } = 4;
    public double TextSize { get; set; } = 32;
    public Color? DrawFill { get; set; }
    public string DrawEmoji { get; set; } = Emoji.Common[0];
    public double? CropAspect { get; private set; }

    public Annotation? Selected { get; private set; }
    public Rect CropArea { get; private set; }
    public Annotation? Hidden { get; set; }

    /// <summary>The part of this control that lies under the drawing options, where a handle could not be reached.</summary>
    public Func<Rect>? Covered { get; set; }

    /// <summary>Keeps pen widths and text looking the same on a phone photo and on a small screenshot.</summary>
    public double Unit => _doc == null ? 1 : Math.Max(1, Math.Max(_doc.Width, _doc.Height) / 1000.0);

    public double Zoom => _zoom;
    public bool IsFit => _fit;

    private double Dpi => VisualTreeHelper.GetDpi(this).DpiScaleX;
    private double Scale => _zoom / Dpi;

    public Matrix ViewMatrix => new(Scale, 0, 0, Scale, _origin.X, _origin.Y);

    public CanvasTool Tool
    {
        get => _tool;
        set
        {
            _tool = value;
            if (value != CanvasTool.Select) Select(null);
            if (value == CanvasTool.Crop && _doc != null) CropArea = new Rect(0, 0, _doc.Width, _doc.Height);
            if (value == CanvasTool.Crop) SetCropAspect(null);
            Cursor = ToolCursor;
            DrawOverlay();
        }
    }

    private Cursor ToolCursor => _tool switch
    {
        CanvasTool.Select or CanvasTool.Crop or CanvasTool.Adjust => Cursors.Arrow,
        CanvasTool.Text => Cursors.IBeam,
        _ => Cursors.Cross
    };

    public void Show(EditorDocument? doc)
    {
        if (_doc != null) _doc.Changed -= OnDocumentChanged;
        EndDrag();
        _doc = doc;
        _drawn = null;
        _preview = _shade = null;
        _image.RenderOpen().Close(); // clears the old picture even when nothing follows
        Selected = null;
        Hidden = null;
        _fit = true;
        if (doc != null) doc.Changed += OnDocumentChanged;
        OnDocumentChanged();
        SelectionChanged?.Invoke();
    }

    private void OnDocumentChanged()
    {
        if (Selected != null && _doc?.Layer.Contains(Selected) != true) Select(null);
        if (!ReferenceEquals(_drawn, _doc?.Bitmap))
        {
            _drawn = _doc?.Bitmap;
            DrawPicture();
            if (_tool == CanvasTool.Crop && _doc != null) CropArea = new Rect(0, 0, _doc.Width, _doc.Height);
        }

        DrawLayer();
        if (_fit) ZoomToFit();
        else UpdateView();
    }

    /// <summary>Shows another picture in place of the document's, of any size but the same shape, and something over it.</summary>
    public void SetPreview(BitmapSource? preview, BitmapSource? shade)
    {
        if (_preview == preview && _shade == shade) return;
        (_preview, _shade) = (preview, shade);
        DrawPicture();
        DrawBack();
    }

    private void DrawPicture()
    {
        using var dc = _image.RenderOpen();
        if (_doc == null) return;
        var area = new Rect(0, 0, _doc.Width, _doc.Height);
        dc.DrawImage(_preview ?? _doc.Bitmap, area);
        if (_shade != null) dc.DrawImage(_shade, area);
    }

    // ---- View -----------------------------------------------------------------------------------------

    public void ZoomToFit()
    {
        _fit = true;
        if (_doc != null && ActualWidth > 0 && ActualHeight > 0)
        {
            const double margin = 24;
            var w = Math.Max(16, ActualWidth - margin * 2);
            var h = Math.Max(16, ActualHeight - margin * 2);
            _zoom = Math.Clamp(Math.Min(1, Math.Min(w / _doc.Width, h / _doc.Height) * Dpi), MinZoom, MaxZoom);
        }

        UpdateView();
    }

    public void SetZoom(double zoom, Point? center = null)
    {
        if (_doc == null) return;
        var c = center ?? new Point(ActualWidth / 2, ActualHeight / 2);
        var image = ToImage(c);
        _fit = false;
        _zoom = Math.Clamp(zoom, MinZoom, MaxZoom);
        _origin = new Point(c.X - image.X * Scale, c.Y - image.Y * Scale);
        UpdateView();
    }

    public void ZoomStep(int direction, Point? center = null)
    {
        double[] stops = [0.01, 0.02, 0.05, 0.1, 0.15, 0.2, 0.25, 0.33, 0.5, 0.67, 0.8, 1, 1.25, 1.5, 2, 3, 4, 6, 8, 12, 16, 24, 32, 40];
        var next = direction > 0
            ? stops.FirstOrDefault(s => s > _zoom * 1.01, MaxZoom)
            : stops.LastOrDefault(s => s < _zoom * 0.99, MinZoom);
        SetZoom(next, center);
    }

    private Point ToImage(Point view) => new((view.X - _origin.X) / Scale, (view.Y - _origin.Y) / Scale);
    private Point ToView(Point image) => new(image.X * Scale + _origin.X, image.Y * Scale + _origin.Y);

    private void UpdateView()
    {
        if (_doc != null)
        {
            var s = Scale;
            _origin = new Point(
                Snap(ClampAxis(_origin.X, _doc.Width * s, ActualWidth)),
                Snap(ClampAxis(_origin.Y, _doc.Height * s, ActualHeight)));
            var transform = new MatrixTransform(ViewMatrix);
            transform.Freeze();
            _image.Transform = transform;
            _layer.Transform = transform;
        }

        ApplyScaling(true);
        _settle.Stop();
        _settle.Start();
        DrawBack();
        DrawOverlay();
        ViewChanged?.Invoke();
    }

    private double Snap(double v) => Math.Round(v * Dpi) / Dpi;

    private static double ClampAxis(double origin, double size, double view) =>
        size <= view ? (view - size) / 2 : Math.Clamp(origin, view - size, 0);

    /// <summary>Cheap filtering while moving, full quality once the view has settled.</summary>
    private void ApplyScaling(bool moving) => RenderOptions.SetBitmapScalingMode(_image,
        _zoom >= 2 ? BitmapScalingMode.NearestNeighbor : moving ? BitmapScalingMode.Linear : BitmapScalingMode.HighQuality);

    private void DrawBack()
    {
        using var dc = _back.RenderOpen();
        if (_doc == null || (_preview ?? _doc.Bitmap).Format == PixelFormats.Bgr32) return;
        var tile = new DrawingGroup();
        tile.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF)), null, new RectangleGeometry(new Rect(0, 0, 16, 16))));
        var dark = new GeometryGroup { Children = { new RectangleGeometry(new Rect(0, 0, 8, 8)), new RectangleGeometry(new Rect(8, 8, 8, 8)) } };
        tile.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromRgb(0xD8, 0xDA, 0xDF)), null, dark));
        var brush = new DrawingBrush(tile) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 16, 16), ViewportUnits = BrushMappingMode.Absolute };
        var area = new Rect(ToView(new Point(0, 0)), ToView(new Point(_doc.Width, _doc.Height)));
        area.Intersect(new Rect(RenderSize));
        if (!area.IsEmpty) dc.DrawRectangle(brush, null, area);
    }

    private void DrawLayer()
    {
        using var dc = _layer.RenderOpen();
        if (_doc is not { LayerVisible: true }) return;
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, _doc.Width, _doc.Height)));
        foreach (var a in _doc.Layer)
            if (a != Hidden)
                a.Draw(dc);
        if (_drag == Drag.Draw) _active?.Draw(dc);
        dc.Pop();
    }

    public void Redraw()
    {
        DrawLayer();
        DrawOverlay();
    }

    private void DrawOverlay()
    {
        using var dc = _overlay.RenderOpen();
        if (_doc == null) return;
        var accent = new SolidColorBrush(Color.FromRgb(0x35, 0x74, 0xF0));

        if (_tool == CanvasTool.Crop)
        {
            var full = new Rect(ToView(new Point(0, 0)), ToView(new Point(_doc.Width, _doc.Height)));
            var crop = new Rect(ToView(CropArea.TopLeft), ToView(CropArea.BottomRight));
            var shade = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(full), new RectangleGeometry(crop));
            dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), null, shade);
            var grid = new Pen(new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)), 1);
            for (var i = 1; i < 3; i++)
            {
                dc.DrawLine(grid, new Point(crop.X + crop.Width * i / 3, crop.Top), new Point(crop.X + crop.Width * i / 3, crop.Bottom));
                dc.DrawLine(grid, new Point(crop.Left, crop.Y + crop.Height * i / 3), new Point(crop.Right, crop.Y + crop.Height * i / 3));
            }

            dc.DrawRectangle(null, new Pen(Brushes.White, 1.5), crop);
            foreach (var (_, _, p) in CropHandles()) DrawHandle(dc, p, accent);
            return;
        }

        if (_drag == Drag.Box && _moved)
        {
            var box = new Rect(ToView(_boxStart), ToView(_lastImagePoint));
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(40, 0x35, 0x74, 0xF0)), new Pen(Brushes.White, 1.5), box);
            dc.DrawRectangle(null, new Pen(accent, 1.5) { DashStyle = new DashStyle([4, 3], 0) }, box);
            return;
        }

        if (Selected == null || Selected == Hidden || !_doc.LayerVisible) return;
        var m = Selected.Transform * ViewMatrix;
        if (!Selected.IsLine)
        {
            var b = Selected.LocalBounds;
            var outline = new StreamGeometry();
            using (var c = outline.Open())
            {
                c.BeginFigure(m.Transform(b.TopLeft), false, true);
                c.PolyLineTo([m.Transform(b.TopRight), m.Transform(b.BottomRight), m.Transform(b.BottomLeft)], true, false);
            }

            dc.DrawGeometry(null, new Pen(accent, 1) { DashStyle = new DashStyle([4, 3], 0) }, outline);
            if (RotateHandle() is { } turn)
            {
                dc.DrawLine(new Pen(accent, 1), turn.Edge, turn.Handle);
                dc.DrawEllipse(Brushes.White, new Pen(accent, 1.5), turn.Handle, HandleSize / 2 + 1, HandleSize / 2 + 1);
            }
        }

        var handles = Selected.Handles;
        for (var i = 0; i < handles.Length; i++)
        {
            if (IsBendHandle(i))
            {
                if (HasRoomToBend(handles, m)) dc.DrawEllipse(Brushes.White, new Pen(accent, 1.5), m.Transform(handles[i]), HandleSize / 2, HandleSize / 2);
            }
            else DrawHandle(dc, m.Transform(handles[i]), accent);
        }
    }

    /// <summary>
    /// The round handle that turns the selected object, and the middle of the side it is attached to. It sits above
    /// the object, or on another side if it would be out of sight there. Lines are turned by their ends instead.
    /// </summary>
    private (Point Edge, Point Handle)? RotateHandle()
    {
        if (Selected == null || Selected.IsLine) return null;
        var m = Selected.Transform * ViewMatrix;
        var b = Selected.LocalBounds;
        var middle = new Point(b.X + b.Width / 2, b.Y + b.Height / 2);
        Point[] sides = [new(middle.X, b.Top), new(middle.X, b.Bottom), new(b.Right, middle.Y), new(b.Left, middle.Y)];
        Vector[] outward = [new(0, -1), new(0, 1), new(1, 0), new(-1, 0)];

        (Point Edge, Point Handle) At(int side)
        {
            var direction = m.Transform(outward[side]);
            if (direction.Length > 0) direction.Normalize();
            var edge = m.Transform(sides[side]);
            return (edge, edge + direction * RotateDistance);
        }

        if (_drag == Drag.Rotate) return At(_rotateSide); // does not jump while it is dragged
        var room = new Rect(RenderSize);
        var covered = Covered?.Invoke() ?? Rect.Empty;
        for (_rotateSide = 0; _rotateSide < 4; _rotateSide++)
        {
            var place = At(_rotateSide);
            if (room.Contains(place.Handle) && !covered.Contains(place.Handle)) return place;
        }

        _rotateSide = 0;
        return At(0);
    }

    private Point SelectedCenter()
    {
        var b = Selected!.LocalBounds;
        return Selected.Transform.Transform(new Point(b.X + b.Width / 2, b.Y + b.Height / 2));
    }

    private static double Angle(Vector v) => Math.Atan2(v.Y, v.X) * 180 / Math.PI;

    /// <summary>Turns the selected object around its middle, with Shift to multiples of 15°.</summary>
    private void Rotate(Point image, bool shift)
    {
        Selected!.Transform = _transformStart;
        var center = SelectedCenter();
        var angle = Angle(image - center) - Angle(ToImage(_dragStart) - center);
        if (shift)
        {
            var now = Angle(_transformStart.Transform(new Vector(1, 0)));
            angle = Math.Round((now + angle) / 15) * 15 - now;
        }

        var turn = Matrix.Identity;
        turn.RotateAt(angle, center.X, center.Y);
        Selected.Append(turn);
    }

    private static void DrawHandle(DrawingContext dc, Point p, Brush accent) =>
        dc.DrawRoundedRectangle(Brushes.White, new Pen(accent, 1.5),
            new Rect(p.X - HandleSize / 2, p.Y - HandleSize / 2, HandleSize, HandleSize), 2, 2);

    protected override int VisualChildrenCount => 4;
    protected override Visual GetVisualChild(int index) => index switch { 0 => _back, 1 => _image, 2 => _layer, _ => _overlay };

    protected override void OnRender(DrawingContext dc) => dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        if (_fit) ZoomToFit();
        else UpdateView();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        if (_fit) ZoomToFit();
        else UpdateView();
    }

    // ---- Selection ------------------------------------------------------------------------------------

    public void Select(Annotation? a)
    {
        if (Selected == a) return;
        Selected = a;
        DrawOverlay();
        SelectionChanged?.Invoke();
    }

    public void DeleteSelected()
    {
        if (_doc == null || Selected == null) return;
        var before = _doc.Capture();
        _doc.Layer.Remove(Selected);
        _doc.Commit(before);
    }

    /// <summary>Puts a picture on the layer, in the middle of what is visible, and selects it. Too large a picture is made to fit.</summary>
    public void AddPicture(ImageSource picture)
    {
        if (_doc == null) return;
        var visible = new Rect(ToImage(new Point(0, 0)), ToImage(new Point(ActualWidth, ActualHeight)));
        visible.Intersect(new Rect(0, 0, _doc.Width, _doc.Height));
        if (visible.IsEmpty || visible.Width < 1 || visible.Height < 1) visible = new Rect(0, 0, _doc.Width, _doc.Height);
        double w = picture is BitmapSource b ? b.PixelWidth : picture.Width, h = picture is BitmapSource c ? c.PixelHeight : picture.Height;
        var scale = Math.Min(1, Math.Min(visible.Width * 0.8 / w, visible.Height * 0.8 / h));
        (w, h) = (w * scale, h * scale);
        // Whole pixels, so that a picture at its own size stays sharp
        var corner = new Point(Math.Round(visible.X + (visible.Width - w) / 2), Math.Round(visible.Y + (visible.Height - h) / 2));

        var before = _doc.Capture();
        var shape = new Annotation { Kind = ShapeKind.Picture, A = corner, B = corner + new Vector(w, h), Picture = picture };
        _doc.Layer.Add(shape);
        _doc.LayerVisible = true;
        _doc.Commit(before);
        Select(shape);
    }

    public void NudgeSelected(double dx, double dy)
    {
        if (_doc == null || Selected == null) return;
        var before = _doc.Capture();
        Selected.Append(new Matrix(1, 0, 0, 1, dx, dy));
        _doc.Commit(before, "nudge");
    }

    // ---- Crop -----------------------------------------------------------------------------------------

    public Int32Rect CropPixels
    {
        get
        {
            if (_doc == null) return Int32Rect.Empty;
            var l = Math.Clamp((int)Math.Round(CropArea.Left), 0, _doc.Width - 1);
            var t = Math.Clamp((int)Math.Round(CropArea.Top), 0, _doc.Height - 1);
            var r = Math.Clamp((int)Math.Round(CropArea.Right), l + 1, _doc.Width);
            var b = Math.Clamp((int)Math.Round(CropArea.Bottom), t + 1, _doc.Height);
            return new Int32Rect(l, t, r - l, b - t);
        }
    }

    public void SetCropAspect(double? aspect)
    {
        CropAspect = aspect;
        if (aspect is { } a && _doc != null)
        {
            var c = new Point(CropArea.X + CropArea.Width / 2, CropArea.Y + CropArea.Height / 2);
            double w = CropArea.Width, h = CropArea.Height;
            if (w / h > a) w = h * a;
            else h = w / a;
            CropArea = new Rect(c.X - w / 2, c.Y - h / 2, w, h);
        }

        DrawOverlay();
        CropChanged?.Invoke();
    }

    private IEnumerable<(int X, int Y, Point P)> CropHandles()
    {
        for (var y = -1; y <= 1; y++)
        for (var x = -1; x <= 1; x++)
            if (x != 0 || y != 0)
                yield return (x, y, ToView(new Point(CropArea.X + CropArea.Width * (x + 1) / 2, CropArea.Y + CropArea.Height * (y + 1) / 2)));
    }

    /// <summary>Resizes a crop rectangle by one handle, keeping it inside the image and, if asked, in proportion.</summary>
    public static Rect ResizeCrop(Rect r, int hx, int hy, Point p, double? aspect, Size bounds)
    {
        p = new Point(Math.Clamp(p.X, 0, bounds.Width), Math.Clamp(p.Y, 0, bounds.Height));
        var ax = hx < 0 ? r.Right : r.Left;
        var ay = hy < 0 ? r.Bottom : r.Top;
        if (aspect is not { } a)
        {
            var x2 = hx == 0 ? r.Right : p.X;
            var y2 = hy == 0 ? r.Bottom : p.Y;
            return new Rect(new Point(ax, ay), new Point(x2, y2));
        }

        if (hx != 0 && hy != 0)
        {
            double sx = p.X >= ax ? 1 : -1, sy = p.Y >= ay ? 1 : -1;
            double w = Math.Abs(p.X - ax), h = Math.Abs(p.Y - ay);
            if (w / a > h) h = w / a;
            else w = h * a;
            var fit = Math.Min(1, Math.Min((sx > 0 ? bounds.Width - ax : ax) / Math.Max(w, 1e-9), (sy > 0 ? bounds.Height - ay : ay) / Math.Max(h, 1e-9)));
            return new Rect(new Point(ax, ay), new Point(ax + sx * w * fit, ay + sy * h * fit));
        }

        if (hx != 0)
        {
            var cy = r.Y + r.Height / 2;
            var w = Math.Abs(p.X - ax);
            var h = Math.Min(w / a, 2 * Math.Min(cy, bounds.Height - cy));
            w = h * a;
            return new Rect(p.X >= ax ? ax : ax - w, cy - h / 2, w, h);
        }
        else
        {
            var cx = r.X + r.Width / 2;
            var h = Math.Abs(p.Y - ay);
            var w = Math.Min(h * a, 2 * Math.Min(cx, bounds.Width - cx));
            h = w / a;
            return new Rect(cx - w / 2, p.Y >= ay ? ay : ay - h, w, h);
        }
    }

    // ---- Mouse ----------------------------------------------------------------------------------------

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_doc == null || _drag != Drag.None) return;
        SetZoom(_zoom * Math.Pow(1.2, e.Delta / 120.0), e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (Press(e.GetPosition(this), e.ChangedButton, e.ClickCount)) e.Handled = true;
        if (_drag != Drag.None) CaptureMouse();
    }

    /// <summary>A mouse button went down at a point in this control. Returns true if a tool used it.</summary>
    public bool Press(Point view, MouseButton button, int clicks)
    {
        if (_doc == null || _drag != Drag.None) return false;
        var p = ToImage(view);

        if (button == MouseButton.Middle)
        {
            StartPan(view);
            return false;
        }

        if (_tool is CanvasTool.RedEye or CanvasTool.Cutout && button is MouseButton.Left or MouseButton.Right)
        {
            var remove = button == MouseButton.Right || (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
            if (_tool == CanvasTool.Cutout && !remove)
            {
                // Becomes a click if the mouse barely moves
                _dragStart = view;
                _boxStart = _lastImagePoint = p;
                _moved = false;
                Begin(Drag.Box);
            }
            else ClickPixel(p, remove);
            return true;
        }

        if (button != MouseButton.Left) return false;
        if (Hidden != null)
        {
            EditTextDone?.Invoke();
            return true;
        }

        _dragStart = view;
        _lastImagePoint = p;
        _moved = false;

        if (_tool == CanvasTool.Crop) CropDown(view, p, clicks);
        else if (_tool == CanvasTool.Adjust) ZoomOrPan(view, clicks);
        else if (GrabHandle(view)) { }
        else if (_tool != CanvasTool.Select && IsOnSelected(p)) Begin(Drag.Move);
        else if (_tool == CanvasTool.Select) SelectDown(view, p, clicks);
        else if (_tool == CanvasTool.Text)
        {
            if (!_doc.LayerVisible) _doc.LayerVisible = true;
            if (HitLayer(p) is { Kind: ShapeKind.Text } existing) EditText?.Invoke(existing, false);
            else
            {
                var size = TextSize * Unit;
                EditText?.Invoke(new Annotation { Kind = ShapeKind.Text, A = new Point(p.X, p.Y - size * 0.65), Color = DrawColor, FontSize = size }, true);
            }
        }
        else
        {
            if (!_doc.LayerVisible) _doc.LayerVisible = true;
            Select(null);
            var emoji = _tool == CanvasTool.Emoji;
            var kind = emoji ? ShapeKind.Picture : Enum.Parse<ShapeKind>(_tool.ToString());
            _active = new Annotation
            {
                Kind = kind, A = p, B = p, Points = [p], Color = DrawColor, Fill = DrawFill, Picture = emoji ? Emoji.Picture(DrawEmoji) : null,
                Thickness = DrawSize * Unit * (kind == ShapeKind.Marker ? 5 : 1)
            };
            Begin(Drag.Draw);
        }

        return true;
    }

    private bool IsOnSelected(Point p) => Selected != null && _doc!.LayerVisible && Selected.HitTest(p, 4 / Scale);

    /// <summary>The handle of the selected object at a point: its number, -1 for the round one, or null.</summary>
    private int? HandleAt(Point view)
    {
        if (Selected == null || !_doc!.LayerVisible) return null;
        var m = Selected.Transform * ViewMatrix;
        var handles = Selected.Handles;
        for (var i = 0; i < handles.Length; i++)
            if ((m.Transform(handles[i]) - view).Length <= HandleSize && (!IsBendHandle(i) || HasRoomToBend(handles, m)))
                return i;
        return RotateHandle() is { } turn && (turn.Handle - view).Length <= HandleSize + 2 ? -1 : null;
    }

    private bool IsBendHandle(int index) => index == Annotation.BendHandle && Selected!.CanBend;

    /// <summary>On a short line the round handle would leave nothing to move the line by.</summary>
    private static bool HasRoomToBend(Point[] handles, Matrix m)
    {
        var middle = m.Transform(handles[Annotation.BendHandle]);
        return Math.Max((m.Transform(handles[0]) - middle).Length, (m.Transform(handles[1]) - middle).Length) >= HandleSize * 3;
    }

    private bool GrabHandle(Point view)
    {
        if (HandleAt(view) is not { } handle) return false;
        _handle = handle;
        _transformStart = Selected!.Transform;
        Begin(handle < 0 ? Drag.Rotate : Drag.Handle);
        return true;
    }

    private void SelectDown(Point view, Point p, int clicks)
    {
        var hit = HitLayer(p);
        Select(hit);
        if (hit != null)
        {
            if (clicks == 2 && hit.Kind == ShapeKind.Text) EditText?.Invoke(hit, false);
            else Begin(Drag.Move);
        }
        else ZoomOrPan(view, clicks);
    }

    private void ZoomOrPan(Point view, int clicks)
    {
        if (clicks != 2) StartPan(view);
        else if (_fit) SetZoom(1, view);
        else ZoomToFit();
    }

    private void ClickPixel(Point p, bool remove)
    {
        if (p.X >= 0 && p.Y >= 0 && p.X < _doc!.Width && p.Y < _doc.Height) PixelClicked?.Invoke(p, remove);
    }

    private void CropDown(Point view, Point p, int clicks)
    {
        _cropStart = CropArea;
        foreach (var (x, y, h) in CropHandles())
        {
            if (Math.Abs(h.X - view.X) > HandleSize || Math.Abs(h.Y - view.Y) > HandleSize) continue;
            (_cropX, _cropY) = (x, y);
            Begin(Drag.CropHandle);
            return;
        }

        var whole = CropArea.Width >= _doc!.Width - 0.5 && CropArea.Height >= _doc.Height - 0.5;
        if (CropArea.Contains(p) && !whole)
        {
            if (clicks == 2) CropAccepted?.Invoke();
            else Begin(Drag.CropMove);
            return;
        }

        // Anywhere else starts a new selection, dragged from its bottom right corner.
        var start = new Point(Math.Clamp(p.X, 0, _doc.Width), Math.Clamp(p.Y, 0, _doc.Height));
        _cropStart = new Rect(start, start);
        (_cropX, _cropY) = (1, 1);
        Begin(Drag.CropHandle);
    }

    private void StartPan(Point view)
    {
        _dragStart = view;
        _originStart = _origin;
        Begin(Drag.Pan);
        Cursor = Cursors.SizeAll;
    }

    private void Begin(Drag drag)
    {
        _drag = drag;
        _before = drag is Drag.Move or Drag.Handle or Drag.Rotate or Drag.Draw ? _doc!.Capture() : null;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        MoveTo(e.GetPosition(this), (Keyboard.Modifiers & ModifierKeys.Shift) != 0);
    }

    /// <summary>The mouse moved to a point in this control, with or without a drag going on.</summary>
    public void MoveTo(Point view, bool shift)
    {
        if (_doc == null) return;
        var p = ToImage(view);
        if (_drag == Drag.None)
        {
            UpdateCursor(view, p);
            return;
        }

        // A click should not nudge things by a pixel.
        if (!_moved && (view - _dragStart).Length < 3) return;
        _moved = true;

        switch (_drag)
        {
            case Drag.Pan:
                _origin = _originStart + (view - _dragStart);
                if (_doc.Width * Scale > ActualWidth || _doc.Height * Scale > ActualHeight) _fit = false;
                UpdateView();
                break;
            case Drag.Move:
                Selected!.Append(new Matrix(1, 0, 0, 1, p.X - _lastImagePoint.X, p.Y - _lastImagePoint.Y));
                Redraw();
                break;
            case Drag.Handle:
                // Close to straight means straight, which is hard to hit by hand
                var size = Math.Sqrt(Math.Abs(Selected!.Transform.Determinant)) * Scale;
                Selected.MoveHandle(_handle, Selected.ToLocal(p), size > 0 ? 4 / size : 0);
                Redraw();
                break;
            case Drag.Rotate:
                Rotate(p, shift);
                Redraw();
                break;
            case Drag.Draw:
                if (_active!.Kind is ShapeKind.Pen or ShapeKind.Marker) _active.Points.Add(p);
                _active.B = shift || _active.Kind == ShapeKind.Picture ? Constrain(_active.A, p, _active.IsLine) : p;
                DrawLayer();
                break;
            case Drag.CropHandle:
                CropArea = ResizeCrop(_cropStart, _cropX, _cropY, p, CropAspect, new Size(_doc.Width, _doc.Height));
                DrawOverlay();
                CropChanged?.Invoke();
                break;
            case Drag.CropMove:
                var d = (view - _dragStart) / Scale;
                CropArea = new Rect(
                    Math.Clamp(_cropStart.X + d.X, 0, _doc.Width - _cropStart.Width),
                    Math.Clamp(_cropStart.Y + d.Y, 0, _doc.Height - _cropStart.Height),
                    _cropStart.Width, _cropStart.Height);
                DrawOverlay();
                CropChanged?.Invoke();
                break;
        }

        _lastImagePoint = p;
        if (_drag == Drag.Box) DrawOverlay();
    }

    /// <summary>Shift: squares and circles for boxes, 45° steps for lines.</summary>
    private static Point Constrain(Point a, Point b, bool line)
    {
        var d = b - a;
        if (line)
        {
            var angle = Math.Round(Math.Atan2(d.Y, d.X) / (Math.PI / 4)) * (Math.PI / 4);
            return a + new Vector(Math.Cos(angle), Math.Sin(angle)) * d.Length;
        }

        var side = Math.Max(Math.Abs(d.X), Math.Abs(d.Y));
        return a + new Vector(d.X < 0 ? -side : side, d.Y < 0 ? -side : side);
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (_drag == Drag.None || e.ChangedButton is not (MouseButton.Left or MouseButton.Middle)) return;
        e.Handled = true;
        FinishDrag();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_drag != Drag.None) FinishDrag();
    }

    /// <summary>The mouse button was released: keeps what was drawn, moved or cropped.</summary>
    public void FinishDrag()
    {
        var drag = _drag;
        var before = _before;
        var shape = _active;
        EndDrag();
        if (_doc == null) return;

        if (drag == Drag.Box)
        {
            DrawOverlay();
            if (_tool != CanvasTool.Cutout) return;
            var box = new Rect(_boxStart, _lastImagePoint);
            box.Intersect(new Rect(0, 0, _doc.Width, _doc.Height));
            if (!_moved) ClickPixel(_boxStart, false);
            else if (!box.IsEmpty && box.Width >= 1 && box.Height >= 1) BoxDrawn?.Invoke(box);
            return;
        }

        if (drag == Drag.Draw && shape != null && (_moved || shape.Kind is ShapeKind.Pen or ShapeKind.Marker or ShapeKind.Picture))
        {
            if (shape.Kind == ShapeKind.Picture)
            {
                // A click places the emoji around the mouse. A drag can go in any direction.
                var half = new Vector(32, 32) * Unit;
                var box = _moved && shape.A != shape.B ? new Rect(shape.A, shape.B) : new Rect(shape.A - half, shape.A + half);
                (shape.A, shape.B) = (box.TopLeft, box.BottomRight);
            }

            _doc.Layer.Add(shape);
            _doc.Commit(before!);
            // Ready to be moved, resized or turned. Strokes are not, because often more of them follow.
            if (shape.Kind is not (ShapeKind.Pen or ShapeKind.Marker)) Select(shape);
        }
        else if (drag == Drag.Draw && shape != null)
        {
            Select(HitLayer(shape.A)); // a click without a drag
        }
        else if (drag is Drag.Move or Drag.Handle or Drag.Rotate && _moved)
        {
            _doc.Commit(before!);
        }
        else if (drag == Drag.Move && _tool == CanvasTool.Text && Selected is { Kind: ShapeKind.Text } text)
        {
            EditText?.Invoke(text, false);
        }
        else if (drag == Drag.CropHandle && (CropArea.Width < 1 || CropArea.Height < 1))
        {
            CropArea = new Rect(0, 0, _doc.Width, _doc.Height);
            SetCropAspect(CropAspect);
        }

        Redraw();
    }

    private void EndDrag()
    {
        _drag = Drag.None;
        _active = null;
        _before = null;
        if (IsMouseCaptured) ReleaseMouseCapture();
        Cursor = ToolCursor;
    }

    private Annotation? HitLayer(Point p)
    {
        if (_doc is not { LayerVisible: true }) return null;
        var tolerance = 4 / Scale;
        for (var i = _doc.Layer.Count - 1; i >= 0; i--)
            if (_doc.Layer[i].HitTest(p, tolerance))
                return _doc.Layer[i];
        // Nothing drawn here, but perhaps the inside of a shape without a fill
        for (var i = _doc.Layer.Count - 1; i >= 0; i--)
            if (_doc.Layer[i].Surrounds(p))
                return _doc.Layer[i];
        return null;
    }

    private void UpdateCursor(Point view, Point p)
    {
        if (_tool == CanvasTool.Crop)
        {
            foreach (var (x, y, h) in CropHandles())
            {
                if (Math.Abs(h.X - view.X) > HandleSize || Math.Abs(h.Y - view.Y) > HandleSize) continue;
                Cursor = x == 0 ? Cursors.SizeNS : y == 0 ? Cursors.SizeWE : x == y ? Cursors.SizeNWSE : Cursors.SizeNESW;
                return;
            }

            var whole = CropArea.Width >= _doc!.Width - 0.5 && CropArea.Height >= _doc.Height - 0.5;
            Cursor = CropArea.Contains(p) && !whole ? Cursors.SizeAll : Cursors.Cross;
        }
        else
        {
            var movable = _tool == CanvasTool.Select ? HitLayer(p) != null : IsOnSelected(p);
            Cursor = HandleAt(view) != null ? Cursors.Hand : movable ? Cursors.SizeAll : ToolCursor;
        }
    }
}
