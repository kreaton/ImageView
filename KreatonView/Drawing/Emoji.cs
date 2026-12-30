using System.Buffers.Binary;
using System.IO;
using System.Windows;
using System.Windows.Media;

namespace KreatonView.Drawing;

/// <summary>
/// Emoji in colour, as vector pictures. WPF draws them in one colour only, so this reads the coloured layers
/// from the Windows emoji font: the COLR table names the glyphs to stack, the CPAL table their colours.
/// </summary>
public static class Emoji
{
    public static readonly string[] Common =
    [
        "😀", "😂", "🙂", "😉", "😍", "😎", "🤔", "😮", "😢", "😡", "😴", "🥳",
        "👍", "👎", "👌", "👏", "🙏", "💪", "👈", "👉", "👆", "👇", "✋", "👀",
        "❤", "⭐", "🔥", "🎉", "✅", "❌", "❗", "❓", "⚠", "💡", "📌", "🚩"
    ];

    private static readonly Dictionary<string, ImageSource> Drawn = [];
    private static readonly Lazy<Font?> Source = new(Font.Load);

    /// <summary>The picture of an emoji that is one character of the font.</summary>
    public static ImageSource Picture(string emoji)
    {
        if (Drawn.TryGetValue(emoji, out var picture)) return picture;
        picture = new DrawingImage(Square(Source.Value?.Draw(char.ConvertToUtf32(emoji, 0)) ?? Plain(emoji)));
        picture.Freeze();
        return Drawn[emoji] = picture;
    }

    /// <summary>Centres a drawing in a square, so that a narrow one such as ❗ is not stretched.</summary>
    private static DrawingGroup Square(System.Windows.Media.Drawing drawing)
    {
        var b = drawing.Bounds;
        var side = Math.Max(b.Width, b.Height);
        var box = new Rect(b.X - (side - b.Width) / 2, b.Y - (side - b.Height) / 2, side, side);
        return new DrawingGroup { Children = { new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(box)), drawing } };
    }

    /// <summary>Without colour, for a Windows with another emoji font.</summary>
    private static System.Windows.Media.Drawing Plain(string emoji)
    {
        var text = new FormattedText(emoji, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI Emoji"), 100, Brushes.Black, 1);
        return new GeometryDrawing(Brushes.Black, null, text.BuildGeometry(new Point()));
    }

    private sealed class Font(GlyphTypeface face, byte[] data, int colr, int cpal)
    {
        private const int Size = 100;

        public static Font? Load()
        {
            if (!new Typeface("Segoe UI Emoji").TryGetGlyphTypeface(out var face)) return null;
            using var stream = face.GetFontStream();
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            var data = copy.ToArray();
            int colr = 0, cpal = 0;
            for (int i = 0, count = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(4)); i < count; i++)
            {
                var entry = data.AsSpan(12 + i * 16);
                if (entry[..4].SequenceEqual("COLR"u8)) colr = BinaryPrimitives.ReadInt32BigEndian(entry[8..]);
                if (entry[..4].SequenceEqual("CPAL"u8)) cpal = BinaryPrimitives.ReadInt32BigEndian(entry[8..]);
            }

            return colr > 0 && cpal > 0 ? new Font(face, data, colr, cpal) : null;
        }

        private int Short(int at) => BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(at));
        private int Int(int at) => BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(at));

        /// <summary>Null if the font has no coloured layers for this character.</summary>
        public System.Windows.Media.Drawing? Draw(int character)
        {
            if (!face.CharacterToGlyphMap.TryGetValue(character, out var glyph)) return null;

            // Base glyph records: glyph, first layer, number of layers; sorted by glyph
            var records = colr + Int(colr + 4);
            int low = 0, high = Short(colr + 2) - 1;
            while (low < high)
            {
                var middle = (low + high) / 2;
                if (Short(records + middle * 6) < glyph) low = middle + 1;
                else high = middle;
            }

            var record = records + low * 6;
            if (high < 0 || Short(record) != glyph) return null;

            var layers = colr + Int(colr + 8);
            var colours = cpal + Int(cpal + 8) + Short(cpal + 12) * 4; // the first palette
            var drawing = new DrawingGroup();
            for (int i = Short(record + 2), end = i + Short(record + 4); i < end; i++)
            {
                var index = Short(layers + i * 4 + 2);
                var at = colours + index * 4; // blue, green, red, alpha
                var colour = index == 0xFFFF ? Colors.Black : Color.FromArgb(data[at + 3], data[at + 2], data[at + 1], data[at]);
                drawing.Children.Add(new GeometryDrawing(new SolidColorBrush(colour), null, face.GetGlyphOutline((ushort)Short(layers + i * 4), Size, Size)));
            }

            return drawing;
        }
    }
}
