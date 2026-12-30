using System.Windows;
using System.Windows.Media;
using KreatonView.Controls;
using KreatonView.Core;
using KreatonView.Drawing;

namespace KreatonView.Tests;

/// <summary>Shapes on the drawing layer, and the crop rectangle.</summary>
public class DrawingTests
{
    private const uint Red = 0xFFFF0000, White = 0xFFFFFFFF;

    internal static Annotation Shape(ShapeKind kind, double x1, double y1, double x2, double y2, bool filled = false, double thickness = 4) => new()
    {
        Kind = kind, A = new Point(x1, y1), B = new Point(x2, y2), Points = [new Point(x1, y1), new Point((x1 + x2) / 2, (y1 + y2) / 2), new Point(x2, y2)],
        Color = Colors.Red, Thickness = thickness, Filled = filled, Text = "Text", FontSize = 30
    };

    private static EditorDocument Draw(params Annotation[] shapes)
    {
        var doc = new EditorDocument(Pictures.Plain(100, 100, White), null);
        var before = doc.Capture();
        doc.Layer.AddRange(shapes);
        doc.Commit(before);
        return doc;
    }

    [Theory]
    [InlineData(ShapeKind.Rectangle, true, Red)]
    [InlineData(ShapeKind.Rectangle, false, White)]
    [InlineData(ShapeKind.Ellipse, true, Red)]
    [InlineData(ShapeKind.Ellipse, false, White)]
    [InlineData(ShapeKind.Line, false, Red)]
    [InlineData(ShapeKind.Arrow, false, Red)]
    [InlineData(ShapeKind.Pen, false, Red)]
    public void Shapes_colour_the_pixels_they_cover(ShapeKind kind, bool filled, uint middle)
    {
        var picture = Draw(Shape(kind, 20, 20, 80, 80, filled, 6)).Flatten();
        Assert.Equal(middle, Pictures.Pixel(picture, 50, 50));
        Assert.Equal(White, Pictures.Pixel(picture, 90, 10));
        Assert.Equal(PixelFormats.Bgr32, picture.Format); // an opaque picture stays opaque
    }

    [Fact]
    public void The_highlighter_lets_the_picture_show_through()
    {
        var pixel = Pictures.Pixel(Draw(Shape(ShapeKind.Marker, 20, 50, 80, 50, thickness: 20)).Flatten(), 50, 50);
        Assert.Equal(0xFFu, pixel >> 16 & 0xFF);
        Assert.InRange(pixel & 0xFF, 0x60u, 0xC0u);
    }

    [Theory]
    [InlineData(ShapeKind.Rectangle, false, false)]
    [InlineData(ShapeKind.Rectangle, true, true)]
    [InlineData(ShapeKind.Ellipse, false, false)]
    [InlineData(ShapeKind.Ellipse, true, true)]
    [InlineData(ShapeKind.Line, false, true)]
    [InlineData(ShapeKind.Arrow, false, true)]
    [InlineData(ShapeKind.Pen, false, true)]
    [InlineData(ShapeKind.Marker, false, true)]
    public void A_click_hits_what_is_drawn(ShapeKind kind, bool filled, bool middle)
    {
        var shape = Shape(kind, 20, 20, 80, 80, filled);
        Assert.Equal(middle, shape.HitTest(new Point(50, 50), 1));
        Assert.False(shape.HitTest(new Point(90, 10), 1));

        shape.Append(new Matrix(1, 0, 0, 1, 100, 0)); // moved
        Assert.Equal(middle, shape.HitTest(new Point(150, 50), 1));
        Assert.False(shape.HitTest(new Point(50, 50), 1));
    }

    [Fact]
    public void The_tolerance_of_a_click_does_not_grow_with_the_shape()
    {
        var line = Shape(ShapeKind.Line, 0, 0, 10, 0, thickness: 1);
        line.Append(new Matrix(10, 0, 0, 10, 0, 0)); // the line is now 10 pixels thick
        Assert.True(line.HitTest(new Point(50, 7), 3));
        Assert.False(line.HitTest(new Point(50, 12), 3));
    }

    [Theory]
    [InlineData(0, 10, 15, 80, 90)]
    [InlineData(1, 20, 15, 10, 90)]
    [InlineData(2, 20, 30, 10, 15)]
    [InlineData(3, 10, 30, 80, 15)]
    public void Dragging_a_corner_leaves_the_opposite_one(int handle, double x1, double y1, double x2, double y2)
    {
        var shape = Shape(ShapeKind.Rectangle, 20, 30, 80, 90);
        shape.MoveHandle(handle, new Point(10, 15));
        Assert.Equal((new Point(x1, y1), new Point(x2, y2)), (shape.A, shape.B));
        Assert.Equal(new Point(10, 15), shape.Handles[handle]);
    }

    [Fact]
    public void Dragging_the_handle_of_a_text_changes_its_size_within_limits()
    {
        var text = Shape(ShapeKind.Text, 10, 10, 0, 0);
        text.MoveHandle(0, new Point(0, 10 + text.LocalBounds.Height * 2));
        Assert.Equal(60, text.FontSize, 0.01);
        text.MoveHandle(0, new Point(0, -500));
        Assert.Equal(4, text.FontSize);
    }

    [Fact]
    public void Undo_brings_back_a_moved_shape_and_the_layer()
    {
        var doc = Draw(Shape(ShapeKind.Rectangle, 20, 20, 40, 40, true));
        var drawn = Pictures.Pixels(doc.Flatten());

        var before = doc.Capture();
        doc.Layer[0].Append(new Matrix(1, 0, 0, 1, 30, 30));
        doc.Commit(before);
        Assert.NotEqual(drawn, Pictures.Pixels(doc.Flatten()));
        doc.Undo();
        Assert.Equal(drawn, Pictures.Pixels(doc.Flatten()));

        doc.MergeLayer();
        Assert.Empty(doc.Layer);
        Assert.Equal(drawn, Pictures.Pixels(doc.Bitmap));
        doc.Undo();
        Assert.Single(doc.Layer);
        Assert.Equal(White, Pictures.Pixel(doc.Bitmap, 30, 30));

        doc.ClearLayer();
        Assert.Equal(White, Pictures.Pixel(doc.Flatten(), 30, 30));
        doc.Undo();
        Assert.Equal(drawn, Pictures.Pixels(doc.Flatten()));
    }

    [Fact]
    public void A_hidden_layer_is_not_part_of_the_picture()
    {
        var doc = Draw(Shape(ShapeKind.Rectangle, 20, 20, 80, 80, true));
        doc.LayerVisible = false;
        Assert.Equal(White, Pictures.Pixel(doc.Flatten(), 50, 50));
        doc.LayerVisible = true;
        Assert.Equal(Red, Pictures.Pixel(doc.Flatten(), 50, 50));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(1.0)]
    [InlineData(16.0 / 9)]
    [InlineData(2.0 / 3)]
    public void The_crop_rectangle_stays_in_the_picture_and_in_proportion(double? aspect)
    {
        var bounds = new Size(300, 200);
        var start = aspect is { } a ? new Rect(100, 60, 60, 60 / a) : new Rect(100, 60, 60, 80);
        for (var hx = -1; hx <= 1; hx++)
        for (var hy = -1; hy <= 1; hy++)
        {
            if (hx == 0 && hy == 0) continue;
            for (var x = -50; x <= 350; x += 23)
            for (var y = -50; y <= 250; y += 23)
            {
                var r = ImageCanvas.ResizeCrop(start, hx, hy, new Point(x, y), aspect, bounds);
                var where = $"handle {hx},{hy} to {x},{y}: {r}";
                Assert.True(r.Left >= -1e-6 && r.Top >= -1e-6 && r.Right <= bounds.Width + 1e-6 && r.Bottom <= bounds.Height + 1e-6, where);
                if (aspect is { } ratio && r.Height > 1e-6) Assert.True(Math.Abs(r.Width / r.Height - ratio) < 1e-6, where);
            }
        }
    }
}
