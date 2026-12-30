using System.Globalization;
using System.Text;
using ImageMagick;

namespace KreatonView.Core;

/// <summary>Turns EXIF tags into readable rows.</summary>
public static class MetadataReader
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static readonly HashSet<string> Camera =
        ["Make", "Model", "LensMake", "LensModel", "LensInfo", "BodySerialNumber", "LensSerialNumber", "Software", "OwnerName", "Artist", "Copyright"];

    private static readonly HashSet<string> Exposure =
    [
        "ExposureTime", "FNumber", "ISOSpeedRatings", "FocalLength", "FocalLengthIn35mmFilm", "ExposureProgram", "ExposureMode",
        "ExposureBiasValue", "MeteringMode", "Flash", "WhiteBalance", "ApertureValue", "ShutterSpeedValue", "BrightnessValue",
        "MaxApertureValue", "LightSource", "DigitalZoomRatio", "SceneCaptureType", "Contrast", "Saturation", "Sharpness"
    ];

    // Structural offsets that say nothing about the picture.
    private static readonly HashSet<string> Hidden =
        ["SubIFDOffset", "GPSIFDOffset", "JPEGInterchangeFormat", "JPEGInterchangeFormatLength", "StripOffsets", "StripByteCounts", "TileOffsets", "TileByteCounts"];

    private static readonly Dictionary<string, string[]> Names = new()
    {
        ["ExposureProgram"] = ["Not defined", "Manual", "Program", "Aperture priority", "Shutter priority", "Creative", "Action", "Portrait", "Landscape"],
        ["ExposureMode"] = ["Auto", "Manual", "Auto bracket"],
        ["MeteringMode"] = ["Unknown", "Average", "Center-weighted", "Spot", "Multi-spot", "Pattern", "Partial"],
        ["WhiteBalance"] = ["Auto", "Manual"],
        ["SceneCaptureType"] = ["Standard", "Landscape", "Portrait", "Night"],
        ["ResolutionUnit"] = ["", "None", "Inch", "Centimeter"],
        ["Orientation"] = ["", "Normal", "Mirrored", "Rotated 180°", "Flipped", "Mirrored, rotated 270°", "Rotated 90°", "Mirrored, rotated 90°", "Rotated 270°"]
    };

    public static (IReadOnlyList<MetaItem> Items, string? MapUrl) Read(IExifProfile? exif)
    {
        if (exif == null) return ([], null);

        var items = new List<MetaItem>();
        foreach (var value in exif.Values)
        {
            var tag = value.Tag.ToString() ?? "";
            if (Hidden.Contains(tag)) continue;
            string text;
            try { text = Format(tag, value.GetValue()); }
            catch (Exception) { continue; }
            if (string.IsNullOrWhiteSpace(text)) continue;

            var group = Camera.Contains(tag) ? "Camera"
                : Exposure.Contains(tag) ? "Exposure"
                : tag.StartsWith("DateTime") || tag.StartsWith("OffsetTime") || tag.StartsWith("SubsecTime") ? "Date"
                : tag.StartsWith("GPS") ? "Location"
                : "Other EXIF";
            items.Add(new MetaItem(group, Label(tag), text));
        }

        string? map = null;
        var lat = Coordinate(exif.GetValue(ExifTag.GPSLatitude)?.Value, exif.GetValue(ExifTag.GPSLatitudeRef)?.Value);
        var lon = Coordinate(exif.GetValue(ExifTag.GPSLongitude)?.Value, exif.GetValue(ExifTag.GPSLongitudeRef)?.Value);
        if (lat is { } la && lon is { } lo)
        {
            var text = string.Create(Inv, $"{la:0.######}, {lo:0.######}");
            items.Insert(0, new MetaItem("Location", "Coordinates", text));
            items.RemoveAll(i => i.Name.StartsWith("GPS latitude") || i.Name.StartsWith("GPS longitude"));
            map = string.Create(Inv, $"https://www.openstreetmap.org/?mlat={la:0.######}&mlon={lo:0.######}#map=15/{la:0.######}/{lo:0.######}");
        }

        string[] order = ["Camera", "Exposure", "Date", "Location", "Other EXIF"];
        return (items.OrderBy(i => Array.IndexOf(order, i.Group)).ToList(), map);
    }

    /// <summary>When the picture was taken by the clock of the camera, or else when it was digitized. Null if that is unknown.</summary>
    public static DateTime? DateTaken(IExifProfile? exif) =>
        ReadDate(exif?.GetValue(ExifTag.DateTimeOriginal)?.Value) ?? ReadDate(exif?.GetValue(ExifTag.DateTimeDigitized)?.Value);

    /// <summary>Cameras without a set clock write zeros or spaces, which are no date.</summary>
    private static DateTime? ReadDate(string? text) =>
        DateTime.TryParseExact(text?.Trim('\0', ' '), "yyyy:MM:dd HH:mm:ss", Inv, DateTimeStyles.None, out var date) && date.Year > 1800 ? date : null;

    private static double? Coordinate(Rational[]? dms, string? reference)
    {
        if (dms is not { Length: >= 3 }) return null;
        var value = dms[0].ToDouble() + dms[1].ToDouble() / 60 + dms[2].ToDouble() / 3600;
        if (!double.IsFinite(value)) return null;
        return reference?.TrimEnd('\0') is "S" or "W" ? -value : value;
    }

    private static string Format(string tag, object? value)
    {
        switch (tag)
        {
            case "ExposureTime" when value is Rational r:
                var t = r.ToDouble();
                return t is > 0 and < 0.4 ? $"1/{Math.Round(1 / t).ToString(Inv)} s" : $"{t.ToString("0.##", Inv)} s";
            case "FNumber" when value is Rational r:
                return "f/" + r.ToDouble().ToString("0.#", Inv);
            case "FocalLength" when value is Rational r:
                return r.ToDouble().ToString("0.#", Inv) + " mm";
            case "FocalLengthIn35mmFilm":
                return value + " mm";
            case "ExposureBiasValue" when value is SignedRational r:
                return r.ToDouble().ToString("+0.##;-0.##;0", Inv) + " EV";
            case "Flash" when value is ushort f:
                return (f & 1) == 1 ? "Fired" : "Did not fire";
        }

        if (Names.TryGetValue(tag, out var names) && value is ushort n && n < names.Length) return names[n];

        return value switch
        {
            null => "",
            // EXIF writes dates as 2026:08:14 19:42:10.
            string s when tag.StartsWith("DateTime") && s.Length >= 10 => s[..10].Replace(':', '-') + s[10..].TrimEnd('\0'),
            string s => s.Trim('\0', ' '),
            byte[] b when tag.StartsWith("XP") => Encoding.Unicode.GetString(b).TrimEnd('\0'),
            byte[] b when tag is "ExifVersion" or "FlashpixVersion" or "InteroperabilityVersion" => Encoding.ASCII.GetString(b),
            byte[] b when tag == "UserComment" && b.Length > 8 => Encoding.ASCII.GetString(b, 0, 5) == "ASCII"
                ? Encoding.ASCII.GetString(b, 8, b.Length - 8).Trim('\0', ' ') : $"{b.Length} bytes",
            byte[] b => b.Length <= 8 ? string.Join(" ", b) : $"{b.Length:N0} bytes",
            Rational r => Number(r.ToDouble()),
            SignedRational r => Number(r.ToDouble()),
            Rational[] a => string.Join(", ", a.Select(x => Number(x.ToDouble()))),
            SignedRational[] a => string.Join(", ", a.Select(x => Number(x.ToDouble()))),
            Array a when a.Length > 16 => $"{a.Length:N0} values",
            Array a => string.Join(", ", a.Cast<object>()),
            IFormattable f => f.ToString(null, Inv),
            _ => value.ToString() ?? ""
        };
    }

    private static string Number(double d) => double.IsFinite(d) ? d.ToString("0.####", Inv) : "–";

    /// <summary>"DateTimeOriginal" → "Date time original".</summary>
    private static string Label(string tag)
    {
        switch (tag)
        {
            case "ISOSpeedRatings": return "ISO";
            case "FNumber": return "Aperture";
            case "DateTimeOriginal": return "Taken";
            case "DateTimeDigitized": return "Digitized";
            case "DateTime": return "Changed";
            case "FocalLengthIn35mmFilm": return "Focal length (35 mm)";
        }

        var sb = new StringBuilder();
        for (var i = 0; i < tag.Length; i++)
        {
            var c = tag[i];
            var starts = i > 0 && char.IsUpper(c) && (!char.IsUpper(tag[i - 1]) || (i + 1 < tag.Length && char.IsLower(tag[i + 1])));
            if (starts) sb.Append(' ');
            var acronym = char.IsUpper(c) && ((i > 0 && char.IsUpper(tag[i - 1])) || (i + 1 < tag.Length && char.IsUpper(tag[i + 1])));
            sb.Append(i > 0 && char.IsUpper(c) && !(acronym && !starts) && !(i + 1 < tag.Length && char.IsUpper(tag[i + 1])) ? char.ToLowerInvariant(c) : c);
        }

        return sb.ToString();
    }
}
