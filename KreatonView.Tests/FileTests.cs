using System.Globalization;
using System.IO;
using System.Text;
using KreatonView.Core;

namespace KreatonView.Tests;

/// <summary>File names, the recycle bin and the cache of decoded pictures.</summary>
public sealed class FileTests : IDisposable
{
    private readonly Pictures _pictures = new();
    public void Dispose() => _pictures.Dispose();

    [Fact]
    public void A_free_name_is_found_when_the_name_is_taken()
    {
        var path = _pictures.PathOf("photo.v1.jpg");
        Assert.Equal(path, FileOperations.UniquePath(path));

        File.WriteAllText(path, "");
        Assert.Equal(_pictures.PathOf("photo.v1 (2).jpg"), FileOperations.UniquePath(path));

        File.WriteAllText(_pictures.PathOf("photo.v1 (2).jpg"), "");
        Assert.Equal(_pictures.PathOf("photo.v1 (3).jpg"), FileOperations.UniquePath(path));
    }

    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(1023, "1023 B")]
    [InlineData(1024, "1 KB")]
    [InlineData(1536, "1.5 KB")]
    [InlineData(5 * 1024 * 1024, "5 MB")]
    [InlineData(3L * 1024 * 1024 * 1024, "3 GB")]
    public void Sizes_are_readable(long bytes, string text)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        Assert.Equal(text, FileOperations.FormatSize(bytes));
    }

    [Fact]
    public void A_deleted_file_can_be_found_in_the_recycle_bin()
    {
        var path = _pictures.Add($"{Guid.NewGuid():N}.png");
        Assert.True(FileOperations.Recycle(path, IntPtr.Zero));
        Assert.False(File.Exists(path));

        // The bin keeps two files for each deleted one: $I… with the old path, and $R… with the contents.
        var bin = Path.Combine(Path.GetPathRoot(path)!, "$Recycle.Bin");
        var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 1, IgnoreInaccessible = true, AttributesToSkip = 0 };
        var info = Directory.EnumerateFiles(bin, "$I*.png", options).Single(f => Encoding.Unicode.GetString(File.ReadAllBytes(f)).Contains(Path.GetFileName(path)));
        var contents = Path.Combine(Path.GetDirectoryName(info)!, "$R" + Path.GetFileName(info)[2..]);
        Assert.True(File.Exists(contents));

        // Leave the bin as it was
        File.Delete(info);
        File.Delete(contents);
    }

    [Fact]
    public async Task A_picture_is_read_once_until_the_file_changes()
    {
        var cache = new ImageCache();
        var path = _pictures.Add("a.png", 10);
        var first = await cache.GetAsync(path, 0, default);
        Assert.Same(first, await cache.GetAsync(path.ToUpperInvariant(), 0, default));

        _pictures.Add("a.png", 11);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1)); // the clock may not have moved on yet
        var second = await cache.GetAsync(path, 0, default);
        Assert.Equal(11, second!.Bitmap.PixelWidth);

        cache.Remove(path.ToUpperInvariant());
        Assert.NotSame(second, await cache.GetAsync(path, 0, default));
    }

    [Fact]
    public async Task The_cache_drops_the_picture_that_was_not_used_for_longest()
    {
        var cache = new ImageCache();
        var paths = Enumerable.Range(0, 6).Select(i => _pictures.Add($"{i}.png")).ToArray();
        var images = new List<LoadedImage?>();
        foreach (var path in paths[..5]) images.Add(await cache.GetAsync(path, 0, default));
        await cache.GetAsync(paths[0], 0, default); // used again, so picture 1 is now the oldest
        await cache.GetAsync(paths[5], 0, default);

        Assert.Same(images[0], await cache.GetAsync(paths[0], 0, default));
        Assert.Same(images[2], await cache.GetAsync(paths[2], 0, default));
        Assert.NotSame(images[1], await cache.GetAsync(paths[1], 0, default));
    }

    [Fact(Timeout = 20_000)] // a blocked cache waits forever
    public async Task Files_that_cannot_be_read_do_not_block_the_cache()
    {
        var cache = new ImageCache();
        File.WriteAllText(_pictures.PathOf("bad.png"), "not a picture");
        // More often than there are decoders
        for (var i = 0; i < 4; i++)
        {
            await Assert.ThrowsAnyAsync<Exception>(() => cache.GetAsync(_pictures.PathOf("bad.png"), 0, default));
            await Assert.ThrowsAnyAsync<IOException>(() => cache.GetAsync(_pictures.PathOf("missing.png"), 0, default));
        }

        var good = await cache.GetAsync(_pictures.Add("good.png", 12), 0, default).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(12, good!.Bitmap.PixelWidth);
    }

    [Fact]
    public async Task A_cancelled_request_reads_nothing() =>
        Assert.Null(await new ImageCache().GetAsync(_pictures.PathOf("missing.png"), 0, new CancellationToken(true)));
}
