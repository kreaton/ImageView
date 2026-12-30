using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace KreatonView.Drawing;

public enum ShapeKind { Rectangle, Ellipse, Line, Arrow, Pen, Marker, Text }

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
    public bool Filled { get; set; }
    public string Text { get; set; } = "";
    public double FontSize { get; set; }
    public Matrix Transform { get; set; } = Matrix.Identity;

    public bool IsBox => Kind is ShapeKind.Rectangle or ShapeKind.Ellipse;
    public bool IsLine => Kind is ShapeKind.Line or ShapeKind.Arrow;

    public Annotation Clone() => new()
    {
        Kind = Kind, A = A, B = B, Points = [.. Points], Color = Color, Thickness = Thickness,
        Filled = Filled, Text = Text, FontSize = FontSize, Transform = Transform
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
        ShapeKind.Line or ShapeKind.Arrow => [A, B],
        ShapeKind.Rectangle or ShapeKind.Ellipse => [A, new Point(B.X, A.Y), B, new Point(A.X, B.Y)],
        ShapeKind.Text => [LocalBounds.BottomRight],
        _ => []
    };

    public void MoveHandle(int index, Point local)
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
            else B = local;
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

    public void Draw(DrawingContext dc)
    {
        dc.PushTransform(new MatrixTransform(Transform));
        if (Kind == ShapeKind.Text)
        {
            dc.DrawText(CreateText(), A);
        }
        else
        {
            var color = Kind == ShapeKind.Marker ? Color.FromArgb(110, Color.R, Color.G, Color.B) : Color;
            var brush = new SolidColorBrush(color);
            dc.DrawGeometry(Filled && IsBox || Kind == ShapeKind.Arrow ? brush : null, CreatePen(brush, Thickness), CreateGeometry());
        }

        dc.Pop();
    }

    private Pen CreatePen(Brush brush, double thickness)
    {
        var square = Kind == ShapeKind.Rectangle;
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
            case ShapeKind.Line: return new LineGeometry(A, B);
            case ShapeKind.Arrow: return ArrowGeometry();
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

    private Geometry ArrowGeometry()
    {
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

    public bool HitTest(Point image, double tolerance)
    {
        var p = ToLocal(image);
        var scale = Math.Sqrt(Math.Abs(Transform.Determinant));
        if (scale > 0) tolerance /= scale;

        if (Kind == ShapeKind.Text)
        {
            var b = LocalBounds;
            b.Inflate(tolerance, tolerance);
            return b.Contains(p);
        }

        var g = CreateGeometry();
        if ((Filled && IsBox || Kind == ShapeKind.Arrow) && g.FillContains(p)) return true;
        return g.StrokeContains(CreatePen(Brushes.Black, Thickness + tolerance * 2), p);
    }
}
