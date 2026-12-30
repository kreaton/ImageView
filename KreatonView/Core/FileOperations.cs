using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace KreatonView.Core;

public static class FileOperations
{
    /// <summary>Sends a file to the recycle bin. Returns false if the user backed out.</summary>
    public static bool Recycle(string path, IntPtr owner)
    {
        var op = new SHFILEOPSTRUCT
        {
            hwnd = owner,
            wFunc = 3, // FO_DELETE
            pFrom = path + "\0\0",
            // ALLOWUNDO | NOCONFIRMATION | SILENT | WANTNUKEWARNING. The last one makes Windows ask
            // when a drive has no recycle bin, instead of quietly deleting for good.
            fFlags = 0x40 | 0x10 | 0x4 | 0x4000
        };
        var result = SHFileOperation(ref op);
        if (op.fAnyOperationsAborted || result == 1223) return false;
        if (result != 0) throw new IOException($"Windows could not delete the file (error {result}).");
        return !File.Exists(path);
    }

    /// <summary>"photo.jpg" → "photo (2).jpg" when the name is taken.</summary>
    public static string UniquePath(string path)
    {
        if (!File.Exists(path)) return path;
        var folder = Path.GetDirectoryName(path)!;
        var name = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        for (var i = 2; ; i++)
        {
            var candidate = Path.Combine(folder, $"{name} ({i}){ext}");
            if (!File.Exists(candidate)) return candidate;
        }
    }

    /// <summary>Sets when a file was created and modified, in local time.</summary>
    public static void SetDate(string path, DateTime date)
    {
        File.SetLastWriteTime(path, date);
        File.SetCreationTime(path, date);
    }

    /// <summary>True if both dates of the file are this one. Some drives keep time in steps of two seconds.</summary>
    public static bool HasDate(FileInfo file, DateTime date) =>
        (file.LastWriteTime - date).Duration() <= TimeSpan.FromSeconds(2) && (file.CreationTime - date).Duration() <= TimeSpan.FromSeconds(2);

    public static void OpenWithShell(string target) =>
        Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });

    public static void ShowInExplorer(string path) =>
        Process.Start("explorer.exe", $"/select,\"{path}\"");

    public static string FormatSize(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:0.#} KB",
        < 1024L * 1024 * 1024 => $"{bytes / 1024.0 / 1024:0.#} MB",
        _ => $"{bytes / 1024.0 / 1024 / 1024:0.##} GB"
    };

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        [MarshalAs(UnmanagedType.LPWStr)] public string pFrom;
        [MarshalAs(UnmanagedType.LPWStr)] public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT op);
}
