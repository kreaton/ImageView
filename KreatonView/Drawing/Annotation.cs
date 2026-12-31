using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace KreatonView.Drawing;

public enum ShapeKind { Rectangle, Ellipse, Line, Arrow, Pen, Marker, Text, BlockArrow, Picture }

/// <summary>
/// One object on the drawing layer. Geometry lives in local coordinates; <see cref="Transform"/> maps it to
/// image pixels, so rotating, flipping, scaling or cropping the image only has to append to the matrix.
/// </summary>
public sealed class Annotation
{
    private static readonly Typeface Face = new(new FontFamily("Segoe UI, Inter, Arial"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    public ShapeKind Kind { get; init; }
    public Point A { get; set; }
    public Point B { get; set; }
    public List<Point> Points { get; init; } = [];
    public Color Color { get; set; }
    public double Thickness { get; set; }
    /// <summary>The colour inside a rectangle, ellipse or block arrow; null leaves it open.</summary>
    public Color? Fill { get; set; }
    /// <summary>How wide the head of a block arrow is; 0 lets it follow the length.</summary>
    public double Breadth { get; set; }
    /// <summary>
    /// Where a line or arrow bends to: how far its middle is from the straight line, along it (X) and to the side (Y),
    /// as a part of its length. That way the curve keeps its form when an end is dragged.
    /// </summary>
    public Vector Bend { get; set; }
    /// <summary>A pasted picture or an emoji. Frozen, so copies of the shape share it.</summary>
    public ImageSource? Picture { get; init; }
    public string Text { get; set; } = "";
    public double FontSize { get; set; }
    public Matrix Transform { get; set; } = Matrix.Identity;

    public bool IsLine => Kind is ShapeKind.Line or ShapeKind.Arrow or ShapeKind.BlockArrow;
    public bool CanFill => HasFill(Kind);
    public bool CanBend => Kind is ShapeKind.Line or ShapeKind.Arrow;
    private bool IsBent => CanBend && Bend != default && A != B;

    public static bool HasFill(ShapeKind? kind) => kind is ShapeKind.Rectangle or ShapeKind.Ellipse or ShapeKind.BlockArrow;

    public Annotation Clone() => new()
    {
        Kind = Kind, A = A, B = B, Points = [.. Points], Color = Color, Thickness = Thickness,
        Fill = Fill, Breadth = Breadth, Bend = Bend, Picture = Picture, Text = Text, FontSize = FontSize, Transform = Transform
    };

    public void Append(Matrix m)
    {
        var t = Transform;
        t.Append(m);
        Transform = t;
    }

    public Point ToLocal(Point image)
    {
        var m = Transform;
        if (!m.HasInverse) return image;
        m.Invert();
        return m.Transform(image);
    }

    public FormattedText CreateText() => new(Text.Length == 0 ? " " : Text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
        Face, Math.Max(1, FontSize), new SolidColorBrush(Color), 1);

    public Rect LocalBounds
    {
        get
        {
            switch (Kind)
            {
                case ShapeKind.Text:
                    var text = CreateText();
                    return new Rect(A, new Size(text.WidthIncludingTrailingWhitespace, text.Height));
                case ShapeKind.Pen or ShapeKind.Marker:
                    var r = Rect.Empty;
                    foreach (var p in Points) r.Union(p);
                    r.Inflate(Thickness / 2, Thickness / 2);
                    return r;
                default:
                    return new Rect(A, B);
            }
        }
    }

    /// <summary>Draggable points in local coordinates.</summary>
    public Point[] Handles => Kind switch
    {
        ShapeKind.Line or ShapeKind.Arrow => [A, B, Middle],
        ShapeKind.BlockArrow => [A, B, BlockArrowPoints()[2]],
        ShapeKind.Rectangle or ShapeKind.Ellipse or ShapeKind.Picture => [A, new Point(B.X, A.Y), B, new Point(A.X, B.Y)],
        ShapeKind.Text => [LocalBounds.BottomRight],
        _ => []
    };

    /// <summary>The number of the handle that bends a line or arrow.</summary>
    public const int BendHandle = 2;

    /// <summary>The point halfway a line or arrow, on the curve if it is bent.</summary>
    private Point Middle => A + (B - A) / 2 + (B - A) * Bend.X + Side * Bend.Y;
    private Vector Side => new(A.Y - B.Y, B.X - A.X);

    /// <summary>Moves a handle. A line that is bent less than <paramref name="straight"/> becomes straight.</summary>
    public void MoveHandle(int index, Point local, double straight = 0)
    {
        if (Kind == ShapeKind.Text)
        {
            var bounds = LocalBounds;
            if (bounds.Height > 0)
                FontSize = Math.Clamp(FontSize * Math.Max(1, local.Y - A.Y) / bounds.Height, 4, 4000);
            return;
        }

        if (IsLine)
        {
            if (index == 0) A = local;
            else if (index == 1) B = local;
            else if (CanBend) BendTo(local, straight);
            else if ((B - A).Length > 0.01) Breadth = Math.Max(1, 2 * Math.Abs(Vector.CrossProduct(B - A, local - A)) / (B - A).Length);
            return;
        }

        if (Kind == ShapeKind.Picture)
        {
            ResizePicture(index, local);
            return;
        }

        switch (index)
        {
            case 0: A = local; break;
            case 1: B = new Point(local.X, B.Y); A = new Point(A.X, local.Y); break;
            case 2: B = local; break;
            case 3: A = new Point(local.X, A.Y); B = new Point(B.X, local.Y); break;
        }
    }

    private void BendTo(Point middle, double straight)
    {
        var along = B - A;
        if (along.Length < 0.01) return;
        var offset = middle - (A + along / 2);
        var aside = offset * Side / along.Length;
        Bend = Math.Abs(aside) <= straight ? default : new Vector(offset * along, offset * Side) / along.LengthSquared;
    }

    /// <summary>A picture keeps its proportions; the corner opposite the dragged one stays.</summary>
    private void ResizePicture(int index, Point local)
    {
        var fixedCorner = Handles[(index + 2) % 4];
        double sx = index is 0 or 3 ? -1 : 1, sy = index is 0 or 1 ? -1 : 1;
        double w = B.X - A.X, h = B.Y - A.Y;
        var scale = Math.Max((local.X - fixedCorner.X) * sx / w, (local.Y - fixedCorner.Y) * sy / h);
        scale = Math.Max(scale, 4 / Math.Min(w, h));
        var box = new Rect(fixedCorner, fixedCorner + new Vector(w * scale * sx, h * scale * sy));
        (A, B) = (box.TopLeft, box.BottomRight);
    }

    public void Draw(DrawingContext dc)
    {
        dc.PushTransform(new MatrixTransform(Transform));
        if (Kind == ShapeKind.Text)
        {
            dc.DrawText(CreateText(), A);
        }
        else if (Kind == ShapeKind.Picture)
        {
            // The layer is drawn without smoothing, which would make a resized picture look rough.
            var smooth = new DrawingGroup();
            RenderOptions.SetBitmapScalingMode(smooth, BitmapScalingMode.HighQuality);
            using (var inside = smooth.Open()) inside.DrawImage(Picture, new Rect(A, B));
            dc.DrawDrawing(smooth);
        }
        else
        {
            var color = Kind == ShapeKind.Marker ? Color.FromArgb(110, Color.R, Color.G, Color.B) : Color;
            var brush = new SolidColorBrush(color);
            dc.DrawGeometry(Kind == ShapeKind.Arrow ? brush : CanFill && Fill is { } fill ? new SolidColorBrush(fill) : null, CreatePen(brush, Thickness), CreateGeometry());
        }

        dc.Pop();
    }

    private Pen CreatePen(Brush brush, double thickness)
    {
        var square = Kind is ShapeKind.Rectangle or ShapeKind.BlockArrow;
        return new Pen(brush, thickness)
        {
            StartLineCap = Kind == ShapeKind.Marker ? PenLineCap.Flat : PenLineCap.Round,
            EndLineCap = Kind == ShapeKind.Marker ? PenLineCap.Flat : PenLineCap.Round,
            LineJoin = square ? PenLineJoin.Miter : PenLineJoin.Round
        };
    }

    private Geometry CreateGeometry()
    {
        switch (Kind)
        {
            case ShapeKind.Rectangle: return new RectangleGeometry(new Rect(A, B));
            case ShapeKind.Ellipse: return new EllipseGeometry(new Rect(A, B));
            case ShapeKind.Line: return IsBent ? Curve(1) : new LineGeometry(A, B);
            case ShapeKind.Arrow: return ArrowGeometry();
            case ShapeKind.BlockArrow: return BlockArrowGeometry();
        }

        var g = new StreamGeometry();
        if (Points.Count == 0) return g;
        using (var c = g.Open())
        {
            c.BeginFigure(Points[0], false, false);
            if (Points.Count == 1) c.LineTo(Points[0] + new Vector(0.01, 0), true, true);
            // Curves through the midpoints smooth out the mouse samples.
            for (var i = 1; i < Points.Count - 1; i++)
                c.QuadraticBezierTo(Points[i], new Point((Points[i].X + Points[i + 1].X) / 2, (Points[i].Y + Points[i + 1].Y) / 2), true, true);
            if (Points.Count > 1) c.LineTo(Points[^1], true, true);
        }

        return g;
    }

    /// <summary>The control point that makes the curve pass through <see cref="Middle"/>.</summary>
    private Point Control => Middle + (Middle - (A + (B - A) / 2));

    private static Point Between(Point a, Point b, double t) => a + (b - a) * t;
    private Point OnCurve(double t) => Between(Between(A, Control, t), Between(Control, B, t), t);

    /// <summary>The bent line from its start up to <paramref name="t"/>, where 1 is its end.</summary>
    private Geometry Curve(double t)
    {
        var g = new StreamGeometry();
        using var c = g.Open();
        AddCurve(c, t);
        return g;
    }

    private void AddCurve(StreamGeometryContext c, double t)
    {
        c.BeginFigure(A, false, false);
        c.QuadraticBezierTo(Between(A, Control, t), OnCurve(t), true, false);
    }

    /// <summary>An arrow whose head follows the end of the curve: the base of the head lies on it.</summary>
    private Geometry BentArrowGeometry()
    {
        const int Steps = 200;
        double t = 1, neckAt = 1, head = 0;
        // Back from the tip until there is room for the head, or else as far away as the curve gets
        for (var i = Steps - 1; i >= 0 && head < Thickness * 4; i--)
        {
            t = (double)i / Steps;
            var distance = (B - OnCurve(t)).Length;
            if (distance > head) (head, neckAt) = (distance, t);
        }

        if (head > Thickness * 4)
        {
            // The last step went a little too far
            double near = neckAt + 1.0 / Steps, far = neckAt;
            for (var i = 0; i < 20; i++)
            {
                neckAt = (near + far) / 2;
                if ((B - OnCurve(neckAt)).Length > Thickness * 4) far = neckAt;
                else near = neckAt;
            }
        }

        var neck = OnCurve(neckAt);
        var side = new Vector(neck.Y - B.Y, B.X - neck.X) * 0.55;
        var g = new StreamGeometry();
        using var c = g.Open();
        AddCurve(c, neckAt);
        c.BeginFigure(B, true, true);
        c.PolyLineTo([neck + side, neck - side], true, true);
        return g;
    }

    private Geometry ArrowGeometry()
    {
        if (IsBent) return BentArrowGeometry();
        var dir = B - A;
        var length = dir.Length;
        if (length < 0.01) return new LineGeometry(A, B);
        dir.Normalize();
        var head = Math.Min(length, Thickness * 4);
        var side = new Vector(-dir.Y, dir.X) * head * 0.55;
        var neck = B - dir * head;

        var g = new StreamGeometry();
        using var c = g.Open();
        c.BeginFigure(A, false, false);
        c.LineTo(neck, true, false);
        c.BeginFigure(B, true, true);
        c.PolyLineTo([neck + side, neck - side], true, true);
        return g;
    }

    /// <summary>A point inside a shape without a fill, which <see cref="HitTest"/> misses because nothing is drawn there.</summary>
    public bool Surrounds(Point image) => CanFill && CreateGeometry().FillContains(ToLocal(image));

    /// <summary>The seven corners, from the tail along one side to the tip and back.</summary>
    private Point[] BlockArrowPoints()
    {
        var along = B - A;
        var length = along.Length;
        if (length < 0.01) return [A, A, A, B, A, A, A];
        along /= length;
        var breadth = Breadth > 0 ? Breadth : length * 0.4;
        var side = new Vector(along.Y, -along.X) * breadth / 2;
        var neck = B - along * Math.Min(length, breadth * 0.7);
        return [A + side / 2, neck + side / 2, neck + side, B, neck - side, neck - side / 2, A - side / 2];
    }

    private Geometry BlockArrowGeometry()
    {
        var points = BlockArrowPoints();
        var g = new StreamGeometry();
        using var c = g.Open();
        c.BeginFigure(points[0], true, true);
        c.PolyLineTo(points[1..], true, true);
        return g;
    }

    public bool HitTest(Point image, double tolerance)
    {
        var p = ToLocal(image);
        var scale = Math.Sqrt(Math.Abs(Transform.Determinant));
        if (scale > 0) tolerance /= scale;

        if (Kind is ShapeKind.Text or ShapeKind.Picture)
        {
            var b = LocalBounds;
            b.Inflate(tolerance, tolerance);
            return b.Contains(p);
        }

        var g = CreateGeometry();
        if ((CanFill && Fill != null || Kind == ShapeKind.Arrow) && g.FillContains(p)) return true;
        return g.StrokeContains(CreatePen(Brushes.Black, Thickness + tolerance * 2), p);
    }
}
