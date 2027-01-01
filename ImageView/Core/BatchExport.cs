using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ImageMagick;

namespace ImageView.Core;

/// <summary>What to do with the files of an export. A file keeps its name unless there is a new one or a number.</summary>
public sealed record BatchOptions
{
    public double ResizePercent { get; init; } = 100;
    public bool AutoAdjust { get; init; }
    public bool RedEye { get; init; }
    public string? Name { get; init; }
    public int? FirstNumber { get; init; }
    public int Digits { get; init; } = 3;

    public bool ChangesPictures => ResizePercent != 100 || AutoAdjust || RedEye;
}

public sealed record BatchFile(string Source, string Target);

/// <param name="Unchanged">Files that were only copied although a change was asked for, because they have several pages.</param>
public sealed record BatchResult(int Exported, IReadOnlyList<string> Unchanged, IReadOnlyList<string> Errors, bool Cancelled);

/// <summary>Writes changed copies of many pictures to another folder. The originals are only read.</summary>
public static class BatchExport
{
    /// <summary>Gives every file its new path, where no two are the same.</summary>
    /// <param name="replace">False to also stay clear of the files that are in the folder already.</param>
    public static IReadOnlyList<BatchFile> Plan(IReadOnlyList<string> sources, string folder, BatchOptions options, bool replace)
    {
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var files = new List<BatchFile>();
        for (var i = 0; i < sources.Count; i++)
        {
            var name = options.Name ?? Path.GetFileNameWithoutExtension(sources[i]);
            if (options.FirstNumber is { } first)
            {
                var number = ((long)first + i).ToString("D" + options.Digits);
                // In front of the old names, so that the files sort by number
                name = options.Name == null ? $"{number}-{name}" : $"{name}-{number}";
            }

            var extension = options.ChangesPictures ? WritableExtension(sources[i]) : Path.GetExtension(sources[i]);
            var target = Path.Combine(folder, name + extension);
            for (var n = 2; taken.Contains(target) || (!replace && File.Exists(target)); n++)
                target = Path.Combine(folder, $"{name} ({n}){extension}");
            taken.Add(target);
            files.Add(new BatchFile(sources[i], target));
        }

        return files;
    }

    /// <summary>HEIC and AVIF cannot be written, so changed ones become JPEG. An icon is a set of sizes and is only copied.</summary>
    private static string WritableExtension(string path) => Path.GetExtension(path).ToLowerInvariant() is ".heic" or ".heif" or ".avif" ? ".jpg" : Path.GetExtension(path);

    /// <summary>Exports one file after the other. A file that fails does not stop the rest.</summary>
    public static BatchResult Run(IReadOnlyList<BatchFile> files, BatchOptions options, Action<int>? progress = null, CancellationToken cancel = default)
    {
        var (exported, unchanged, errors) = (0, new List<string>(), new List<string>());
        for (var i = 0; i < files.Count; i++)
        {
            if (cancel.IsCancellationRequested) return new BatchResult(exported, unchanged, errors, true);
            progress?.Invoke(i);
            var name = Path.GetFileName(files[i].Source);
            try
            {
                if (!Export(files[i], options)) unchanged.Add(name);
                exported++;
            }
            catch (Exception e)
            {
                System.Diagnostics.Trace.TraceError(e.ToString());
                errors.Add($"{name}: {e.Message.Split(" @ ")[0]}");
            }
        }

        return new BatchResult(exported, unchanged, errors, false);
    }

    /// <summary>Returns false if the file could only be copied as it was.</summary>
    private static bool Export(BatchFile file, BatchOptions options)
    {
        if (!options.ChangesPictures)
        {
            File.Copy(file.Source, file.Target, true);
            return true;
        }

        var image = ImageService.Load(file.Source);
        // Writing only the first page would lose the others
        if (image.FrameCount > 1 || ImageFormats.ForPath(file.Target) is not { } format)
        {
            File.Copy(file.Source, file.Target, true);
            return false;
        }

        var picture = Change(image.Bitmap, options);
        // Without a change, a copy is better than compressing the picture again
        if (picture == image.Bitmap && ImageFormats.ForPath(file.Source) == format) File.Copy(file.Source, file.Target, true);
        else ImageService.Save(picture, file.Target, new SaveOptions(format, Math.Max(90, image.Quality), true), image);
        return true;
    }

    /// <summary>Returns the same picture if there was nothing to change.</summary>
    private static BitmapSource Change(BitmapSource picture, BatchOptions options)
    {
        int width = picture.PixelWidth, height = picture.PixelHeight;
        var opaque = picture.Format == PixelFormats.Bgr32;
        if (options.RedEye || options.AutoAdjust)
        {
            var original = ImageService.GetPixels(picture);
            var pixels = original;
            // Red eyes are found by their colour, so they come first
            if (options.RedEye && RedEye.Find(pixels, width, height, FaceFinder.FindAsync(picture).GetAwaiter().GetResult()) is { Count: > 0 } pupils)
                pixels = RedEye.Fix(pixels, width, pupils);

            if (options.AutoAdjust)
            {
                var adjuster = new PhotoAdjuster(pixels, width, height);
                if (adjuster.Suggest() is { IsNeutral: false } settings) pixels = adjuster.Render(settings);
            }

            if (pixels != original) picture = ImageService.FromPixels(pixels, width, height, opaque);
        }

        var scale = options.ResizePercent / 100;
        int newWidth = Math.Max(1, (int)Math.Round(width * scale)), newHeight = Math.Max(1, (int)Math.Round(height * scale));
        return newWidth == width && newHeight == height ? picture : ImageService.Resize(picture, newWidth, newHeight, FilterType.Lanczos);
    }
}
