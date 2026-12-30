using System.Buffers.Binary;
using ImageMagick;

namespace KreatonView.Core;

/// <summary>
/// Reads the tags of a TIFF file as an EXIF profile. EXIF blocks are small TIFF files, but Magick's parser
/// insists that the first directory starts at byte 8, so it is moved there in a copy.
/// </summary>
public static class TiffExifReader
{
    private static readonly int[] TypeSizes = [0, 1, 1, 2, 4, 8, 1, 1, 2, 4, 8, 4, 8, 4];

    // Tags that describe how the pixels are stored rather than the picture itself.
    private static readonly HashSet<string> Structural =
    [
        "SubfileType", "OldSubfileType", "ImageWidth", "ImageLength", "BitsPerSample", "Compression", "PhotometricInterpretation",
        "FillOrder", "StripOffsets", "SamplesPerPixel", "RowsPerStrip", "StripByteCounts", "PlanarConfiguration", "Predictor", "ColorMap",
        "TileWidth", "TileLength", "TileOffsets", "TileByteCounts", "SubIFDs", "ExtraSamples", "SampleFormat", "JPEGTables", "XMP", "IPTC",
        "ImageResources", "InterColorProfile", "SMinSampleValue", "SMaxSampleValue", "MinSampleValue", "MaxSampleValue", "PageNumber", "T4Options", "T6Options"
    ];

    public static ExifProfile? Read(byte[] file)
    {
        try
        {
            if (Relocate(file) is not { } block) return null;
            var exif = new ExifProfile(block);
            foreach (var tag in exif.Values.Select(v => v.Tag).Where(t => Structural.Contains(t.ToString() ?? "")).ToList())
                exif.RemoveValue(tag);
            return exif.Values.Any() ? exif : null;
        }
        catch (Exception)
        {
            return null; // missing details are better than a picture that will not open
        }
    }

    private static byte[]? Relocate(byte[] file)
    {
        const int start = 8;
        if (file.Length < start + 2) return null;
        var little = file[0] == 'I';
        ushort U16(ReadOnlySpan<byte> s) => little ? BinaryPrimitives.ReadUInt16LittleEndian(s) : BinaryPrimitives.ReadUInt16BigEndian(s);
        uint U32(ReadOnlySpan<byte> s) => little ? BinaryPrimitives.ReadUInt32LittleEndian(s) : BinaryPrimitives.ReadUInt32BigEndian(s);
        void Put(Span<byte> s, uint v)
        {
            if (little) BinaryPrimitives.WriteUInt32LittleEndian(s, v);
            else BinaryPrimitives.WriteUInt32BigEndian(s, v);
        }

        if (U16(file.AsSpan(2)) != 42) return null; // BigTIFF
        var directory = (int)U32(file.AsSpan(4));
        var count = U16(file.AsSpan(directory));
        var size = 2 + count * 12;

        var data = new List<byte>(file.Length + 6);
        data.AddRange("Exif\0\0"u8);
        data.AddRange(file);
        if (directory != start)
        {
            var moved = file.AsSpan(directory, size).ToArray();
            for (var i = 0; i < count; i++)
            {
                var entry = moved.AsSpan(2 + i * 12, 12);
                var type = U16(entry[2..]);
                var length = (long)U32(entry[4..]) * (type < TypeSizes.Length ? TypeSizes[type] : 1);
                var offset = U32(entry[8..]);
                // Values in the way of the moved directory go to the end.
                if (length <= 4 || offset >= start + size + 4 || offset + length <= start || offset + length > file.Length) continue;
                Put(entry[8..], (uint)(data.Count - 6));
                data.AddRange(file.AsSpan((int)offset, (int)length));
            }

            while (data.Count < 6 + start + size + 4) data.Add(0);
            for (var i = 0; i < size; i++) data[6 + start + i] = moved[i];
            for (var i = 0; i < 4; i++) data[6 + start + size + i] = 0; // no further directories
            data[6 + 4] = data[6 + 5] = data[6 + 6] = data[6 + 7] = 0;
            data[6 + (little ? 4 : 7)] = start;
        }

        return [.. data];
    }
}
