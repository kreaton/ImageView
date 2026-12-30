using System.IO;

namespace KreatonView.Core;

/// <summary>Keeps the last few decoded images, so stepping back and forth is instant.</summary>
public sealed class ImageCache
{
    private const int MaxItems = 5;
    private const long MaxBytes = 700L * 1024 * 1024;

    private sealed record Entry(string Path, int Frame, DateTime Stamp, long Length, LoadedImage Image);

    private readonly LinkedList<Entry> _items = [];
    private readonly SemaphoreSlim _decoders = new(2);

    /// <summary>Returns null if the request was cancelled before decoding started.</summary>
    public async Task<LoadedImage?> GetAsync(string path, int frame, CancellationToken token)
    {
        if (Find(path, frame) is { } hit) return hit;

        try { await _decoders.WaitAsync(token).ConfigureAwait(false); }
        catch (OperationCanceledException) { return null; }

        try
        {
            if (Find(path, frame) is { } late) return late;
            var info = new FileInfo(path);
            var (stamp, length) = (info.LastWriteTimeUtc, info.Length);
            var image = await Task.Run(() => ImageService.Load(path, frame), CancellationToken.None).ConfigureAwait(false);
            Add(new Entry(path, frame, stamp, length, image));
            return image;
        }
        finally
        {
            _decoders.Release();
        }
    }

    private LoadedImage? Find(string path, int frame)
    {
        lock (_items)
        {
            for (var node = _items.First; node != null; node = node.Next)
            {
                var e = node.Value;
                if (e.Frame != frame || !string.Equals(e.Path, path, StringComparison.OrdinalIgnoreCase)) continue;
                _items.Remove(node);
                var info = new FileInfo(path);
                if (!info.Exists || info.LastWriteTimeUtc != e.Stamp || info.Length != e.Length) return null;
                _items.AddFirst(node);
                return e.Image;
            }
        }

        return null;
    }

    private void Add(Entry entry)
    {
        lock (_items)
        {
            _items.AddFirst(entry);
            while (_items.Count > 1 && (_items.Count > MaxItems || _items.Sum(i => i.Image.ByteSize) > MaxBytes))
                _items.RemoveLast();
        }
    }

    public void Remove(string path)
    {
        lock (_items)
        {
            for (var node = _items.First; node != null;)
            {
                var next = node.Next;
                if (string.Equals(node.Value.Path, path, StringComparison.OrdinalIgnoreCase)) _items.Remove(node);
                node = next;
            }
        }
    }
}
