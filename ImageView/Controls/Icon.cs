using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace ImageView.Controls;

/// <summary>Stroke icons on a 16×16 grid that take the colour of the surrounding text.</summary>
public sealed class Icon : FrameworkElement
{
    private static readonly Dictionary<string, string> Data = new()
    {
        ["folder"] = "M1.5 4.5 Q1.5 3 3 3 H5.8 L7.6 5 H13 Q14.5 5 14.5 6.5 V11.5 Q14.5 13 13 13 H3 Q1.5 13 1.5 11.5 Z",
        ["image"] = "M4 2.5H12Q13.5 2.5 13.5 4V12Q13.5 13.5 12 13.5H4Q2.5 13.5 2.5 12V4Q2.5 2.5 4 2.5Z M2.5 11.5L6 8L9 11L11 9L13.5 11.5 M10.5 4.7A0.9 0.9 0 1 1 10.49 4.7Z",
        ["file"] = "M4 1.5H9L12.5 5V13Q12.5 14.5 11 14.5H5Q3.5 14.5 3.5 13V2Q3.5 1.5 4 1.5Z M9 1.5V5H12.5",
        ["info"] = "M8 1.8A6.2 6.2 0 1 1 7.99 1.8Z M8 7.3V11.3 M8 4.9V5",
        // A bold i: the outlines are so narrow that the stroke fills them
        ["exif"] = "M6 6.7H8.6V13H7.4V6.7 M5.8 13H10.2 M8 2.9A0.6 0.6 0 1 1 7.99 2.9Z",
        ["select"] = "M3.5 2.5L13 7L8.7 8.7L7 13Z",
        ["crop"] = "M4.5 1.5V11.5H14.5 M1.5 4.5H11.5V14.5",
        ["rect"] = "M2.5 3.5H13.5V12.5H2.5Z",
        ["ellipse"] = "M2 8A6 4.8 0 1 1 14 8A6 4.8 0 1 1 2 8Z",
        ["line"] = "M3 13L13 3",
        ["arrow"] = "M3 13L13 3 M7 3H13V9",
        ["blockArrow"] = "M1.8 6H8V3L14.2 8L8 13V10H1.8Z",
        ["emoji"] = "M8 1.8A6.2 6.2 0 1 1 7.99 1.8Z M5 9.3Q8 12.6 11 9.3 M5.8 6V6.6 M10.2 6V6.6",
        ["none"] = "M8 1.8A6.2 6.2 0 1 1 7.99 1.8Z M3.6 12.4L12.4 3.6",
        ["pen"] = "M2.5 13.5L3.3 10.5L10.8 3L13 5.2L5.5 12.7Z M9.3 4.5L11.5 6.7",
        ["marker"] = "M5.2 8.5L10.5 2.5L13.5 5.2L8.2 11.2Z M5.2 8.5L4 12.3L8.2 11.2 M2.5 14.5H13.5",
        ["text"] = "M3.5 4.7V2.5H12.5V4.7 M8 2.5V13.5 M6 13.5H10",
        ["undo"] = "M5.5 3L2.5 6L5.5 9 M2.5 6H9.7A3.75 3.75 0 0 1 9.7 13.5H6",
        ["redo"] = "M10.5 3L13.5 6L10.5 9 M13.5 6H6.3A3.75 3.75 0 0 0 6.3 13.5H10",
        ["rotateLeft"] = "M2.5 2.8V6.3H6 M2.8 6.1A5.6 5.6 0 1 1 2.5 9.3",
        ["rotateRight"] = "M13.5 2.8V6.3H10 M13.2 6.1A5.6 5.6 0 1 0 13.5 9.3",
        ["flipH"] = "M8 1.5V14.5 M6 4L1.5 12H6Z M10 4L14.5 12H10Z",
        ["flipV"] = "M1.5 8H14.5 M4 6L12 1.5V6Z M4 10L12 14.5V10Z",
        ["resize"] = "M9.5 2.5H13.5V6.5 M13.5 2.5L9 7 M6.5 13.5H2.5V9.5 M2.5 13.5L7 9",
        ["save"] = "M2.5 3.5Q2.5 2.5 3.5 2.5H11L13.5 5V12.5Q13.5 13.5 12.5 13.5H3.5Q2.5 13.5 2.5 12.5Z M5.2 2.5V5.8H10V2.5 M4.8 13.5V9.3H11.2V13.5",
        ["copyTo"] = "M6.5 5.5H12.5Q13.5 5.5 13.5 6.5V12.5Q13.5 13.5 12.5 13.5H6.5Q5.5 13.5 5.5 12.5V6.5Q5.5 5.5 6.5 5.5Z M3.5 10.5Q2.5 10.5 2.5 9.5V3.5Q2.5 2.5 3.5 2.5H9.5Q10.5 2.5 10.5 3.5",
        ["moveTo"] = "M5 13H3Q1.5 13 1.5 11.5V4.5Q1.5 3 3 3H5.8L7.6 5H13Q14.5 5 14.5 6.5V7.5 M7 11H14.3 M11.8 8.5L14.3 11L11.8 13.5",
        ["export"] = "M8 10V2.5 M5 5.3L8 2.3L11 5.3 M2.5 9.5V12Q2.5 13.5 4 13.5H12Q13.5 13.5 13.5 12V9.5",
        ["trash"] = "M2.5 4H13.5 M6 4V2.5H10V4 M4 4L4.5 13.5H11.5L12 4 M6.7 6.5V11 M9.3 6.5V11",
        ["left"] = "M10 3.5L5.5 8L10 12.5",
        ["right"] = "M6 3.5L10.5 8L6 12.5",
        ["down"] = "M4 6L8 10L12 6",
        ["plus"] = "M8 3V13 M3 8H13",
        ["minus"] = "M3 8H13",
        ["fit"] = "M2.5 6V2.5H6 M10 2.5H13.5V6 M13.5 10V13.5H10 M6 13.5H2.5V10",
        ["close"] = "M4 4L12 12 M12 4L4 12",
        ["minimize"] = "M3 8H13",
        ["maximize"] = "M3.5 3.5H12.5V12.5H3.5Z",
        ["restore"] = "M5.5 5.5V3.5H12.5V10.5H10.5 M3.5 5.5H10.5V12.5H3.5Z",
        ["theme"] = "M13.3 9.6A5.6 5.6 0 1 1 6.6 2.7A4.6 4.6 0 0 0 13.3 9.6Z",
        ["layer"] = "M8 2L14 5.5L8 9L2 5.5Z M2 8.7L8 12.2L14 8.7",
        ["merge"] = "M2.5 12.5H13.5 M8 2.5V9.5 M5 6.7L8 9.7L11 6.7",
        ["adjust"] = "M2 4.5H8.2 M11.8 4.5H14 M10 2.7A1.8 1.8 0 1 1 9.99 2.7Z M2 11.5H4.2 M7.8 11.5H14 M6 9.7A1.8 1.8 0 1 1 5.99 9.7Z",
        ["redEye"] = "M1.5 8Q8 1 14.5 8Q8 15 1.5 8Z M8 5.8A2.2 2.2 0 1 1 7.99 5.8Z",
        ["cutout"] = "M8 4A2.1 2.1 0 1 1 7.99 4Z M4 12.5Q4.2 9.8 8 9.8Q11.8 9.8 12 12.5Z M1.8 4.3V1.8H4.3 M11.7 1.8H14.2V4.3 M1.8 11.7V14.2H4.3 M14.2 11.7V14.2H11.7",
        ["check"] = "M3 8.5L6.5 12L13 4.5",
        ["external"] = "M9.5 2.5H13.5V6.5 M13.5 2.5L7.5 8.5 M6.5 3.5H3.5Q2.5 3.5 2.5 4.5V12.5Q2.5 13.5 3.5 13.5H11.5Q12.5 13.5 12.5 12.5V9.5",
        ["paste"] = "M5.5 3.5H4Q3 3.5 3 4.5V13.5Q3 14.5 4 14.5H12Q13 14.5 13 13.5V4.5Q13 3.5 12 3.5H10.5 M5.5 2H10.5V5H5.5Z"
    };

    private static readonly Dictionary<string, Geometry> Parsed = [];

    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(string), typeof(Icon), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(
        typeof(Icon), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(
        nameof(Size), typeof(double), typeof(Icon), new FrameworkPropertyMetadata(16.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    static Icon()
    {
        VerticalAlignmentProperty.OverrideMetadata(typeof(Icon), new FrameworkPropertyMetadata(VerticalAlignment.Center));
    }

    public string Kind { get => (string)GetValue(KindProperty); set => SetValue(KindProperty, value); }
    public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
    public double Size { get => (double)GetValue(SizeProperty); set => SetValue(SizeProperty, value); }

    protected override Size MeasureOverride(Size availableSize) => new(Size, Size);

    protected override void OnRender(DrawingContext dc)
    {
        if (!Data.TryGetValue(Kind, out var data)) return;
        if (!Parsed.TryGetValue(Kind, out var geometry))
        {
            geometry = Geometry.Parse(data);
            geometry.Freeze();
            Parsed[Kind] = geometry;
        }

        var scale = Size / 16;
        var pen = new Pen(Foreground, scale > 1.5 ? 1.3 / scale * 1.5 : 1.15)
        {
            StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round
        };
        dc.PushTransform(new ScaleTransform(scale, scale));
        dc.DrawGeometry(null, pen, geometry);
        dc.Pop();
    }
}
