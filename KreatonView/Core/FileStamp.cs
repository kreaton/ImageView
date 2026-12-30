using System.IO;

namespace KreatonView.Core;

/// <summary>Tells whether a file is still the one that was read or written.</summary>
public sealed record FileStamp(DateTime Modified, long Length)
{
    /// <summary>Null when the file does not exist.</summary>
    public static FileStamp? Of(string path)
    {
        var info = new FileInfo(path);
        return info.Exists ? new FileStamp(info.LastWriteTimeUtc, info.Length) : null;
    }
}
