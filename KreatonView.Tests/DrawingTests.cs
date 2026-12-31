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
        Color = Colors.Red, Thickness = thickness, Fill = filled ? Colors.Red : null, Text = "Text", FontSize = 30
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

    [Theory]
    [InlineData(ShapeKind.Rectangle)]
    [InlineData(ShapeKind.Ellipse)]
    [InlineData(ShapeKind.BlockArrow)]
    public void The_border_and_the_fill_have_their_own_colours(ShapeKind kind)
    {
        var shape = Shape(kind, 10, 50, 90, 50, thickness: 6);
        if (kind != ShapeKind.BlockArrow) (shape.A, shape.B) = (new Point(10, 20), new Point(90, 80));
        shape.Fill = Colors.Blue;
        var picture = Draw(shape).Flatten();
        Assert.Equal(0xFF0000FF, Pictures.Pixel(picture, 50, 50));
        Assert.Equal(Red, Pictures.Pixel(picture, 10, 50));
        Assert.Equal(White, Pictures.Pixel(picture, 3, 3));
        Assert.Equal(Colors.Blue, shape.Clone().Fill); // undo keeps it
    }

    [Fact]
    public void The_side_handle_of_a_block_arrow_changes_only_how_wide_it_is()
    {
        var arrow = Shape(ShapeKind.BlockArrow, 10, 50, 90, 50);
        Assert.Equal(16, Math.Abs(arrow.Handles[2].Y - 50), 0.01); // follows the length until it is dragged
        arrow.MoveHandle(2, new Point(60, 20));
        Assert.Equal(30, Math.Abs(arrow.Handles[2].Y - 50), 0.01);
        Assert.Equal((new Point(10, 50), new Point(90, 50)), (arrow.A, arrow.B));
        arrow.MoveHandle(1, new Point(70, 50));
        Assert.Equal(30, Math.Abs(arrow.Clone().Handles[2].Y - 50), 0.01);
        Shape(ShapeKind.BlockArrow, 10, 10, 10, 10).HitTest(new Point(1, 1), 1); // no length, no trouble
    }

    [Theory]
    [InlineData(ShapeKind.Line)]
    [InlineData(ShapeKind.Arrow)]
    public void The_middle_handle_bends_a_line_and_back(ShapeKind kind)
    {
        var line = Shape(kind, 10, 80, 90, 80);
        var straight = Pictures.Pixels(Draw(line.Clone()).Flatten());
        line.MoveHandle(Annotation.BendHandle, new Point(50, 30), 2);
        Assert.Equal(new Point(50, 30), line.Handles[Annotation.BendHandle]);
        Assert.Equal((new Point(10, 80), new Point(90, 80)), (line.A, line.B));

        var picture = Draw(line.Clone()).Flatten(); // undo and drawing use copies
        Assert.Equal(Red, Pictures.Pixel(picture, 50, 30));
        Assert.Equal(White, Pictures.Pixel(picture, 50, 80));
        Assert.True(line.HitTest(new Point(50, 30), 1));
        Assert.False(line.HitTest(new Point(50, 80), 1));
        Assert.False(line.HitTest(new Point(50, 50), 1)); // the inside of the curve is not filled

        line.MoveHandle(Annotation.BendHandle, new Point(60, 81), 2);
        Assert.Equal(default, line.Bend);
        Assert.Equal(straight, Pictures.Pixels(Draw(line).Flatten()));
    }

    [Fact]
    public void A_bent_line_keeps_its_form_when_an_end_moves()
    {
        var line = Shape(ShapeKind.Line, 0, 0, 10, 0);
        line.MoveHandle(Annotation.BendHandle, new Point(5, 4));
        line.MoveHandle(1, new Point(0, 20)); // twice as long and a quarter turn
        Assert.True((line.Handles[Annotation.BendHandle] - new Point(-8, 10)).Length < 1e-9);
    }

    [Fact]
    public void The_head_of_a_bent_arrow_follows_the_curve()
    {
        var arrow = Shape(ShapeKind.Arrow, 10, 80, 90, 80);
        arrow.MoveHandle(Annotation.BendHandle, new Point(50, 30));
        // It comes down steeply at the tip, so the head lies above it and not to its left.
        Assert.True(arrow.HitTest(new Point(82, 67), 0.5));
        Assert.False(arrow.HitTest(new Point(74, 80), 0.5));
        foreach (var (x, y) in new[] { (10.0, 80.0), (10.5, 80), (11, 80) }) // short ones are no trouble
        {
            var tiny = Shape(ShapeKind.Arrow, 10, 80, x, y);
            tiny.Bend = new Vector(0.2, 3);
            Draw(tiny).Flatten();
        }
    }

    private static Annotation Picture(ImageSource picture, double x, double y, double width, double height) =>
        new() { Kind = ShapeKind.Picture, Picture = picture, A = new Point(x, y), B = new Point(x + width, y + height) };

    [Fact]
    public void A_picture_at_its_own_size_keeps_every_pixel()
    {
        var pasted = Pictures.Unique(30, 20);
        var result = Draw(Picture(pasted, 10, 15, 30, 20)).Flatten();
        Assert.Equal(Pictures.Pixels(pasted), Pictures.Pixels(ImageService.Crop(result, new Int32Rect(10, 15, 30, 20))));
        Assert.Equal(White, Pictures.Pixel(result, 9, 15));
        Assert.Equal(White, Pictures.Pixel(result, 40, 34));
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(1, 100, 0)]
    [InlineData(2, 100, 60)]
    [InlineData(3, 0, 60)]
    [InlineData(0, 500, 500)] // past the opposite corner
    public void Resizing_a_picture_keeps_its_proportions_and_the_opposite_corner(int handle, double x, double y)
    {
        var picture = Picture(Pictures.Plain(40, 20), 30, 20, 40, 20);
        var opposite = picture.Handles[(handle + 2) % 4];
        picture.MoveHandle(handle, new Point(x, y));
        Assert.Equal(2, (picture.B.X - picture.A.X) / (picture.B.Y - picture.A.Y), 1e-6);
        Assert.True(picture.B.X > picture.A.X);
        Assert.True((opposite - picture.Handles[(handle + 2) % 4]).Length < 1e-6);
    }

    [Fact]
    public void Every_emoji_is_drawn_and_no_two_are_the_same()
    {
        var seen = new HashSet<string>();
        foreach (var emoji in Emoji.Common)
        {
            Assert.Equal(Emoji.Picture(emoji).Width, Emoji.Picture(emoji).Height, 0.001); // drawn in a square, so not stretched
            var pixels = Pictures.Pixels(Draw(Picture(Emoji.Picture(emoji), 10, 10, 80, 80)).Flatten());
            Assert.True(pixels.Count(p => p != White) > 300, $"{emoji} is empty");
            Assert.True(seen.Add(string.Join(',', pixels)), $"{emoji} looks like another one");
        }
    }

    [Fact]
    public void Emoji_have_colours()
    {
        if (!System.IO.File.Exists(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "seguiemj.ttf"))) return;
        var pixels = Pictures.Pixels(Draw(Picture(Emoji.Picture("❤"), 10, 10, 80, 80)).Flatten());
        Assert.Contains(pixels, p => (p >> 16 & 0xFF) > 180 && (p >> 8 & 0xFF) < 100);
    }
}
