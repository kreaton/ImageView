using System.IO;
using System.Text.Json;

namespace ImageView.Core;

public sealed class AppSettings
{
    private static readonly string FilePath = PathIn("ImageView");

    /// <summary>Where the settings were when the app was called KreatonView; read until the first save.</summary>
    private static readonly string OldFilePath = PathIn("KreatonView");

    private static string PathIn(string folder) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), folder, "settings.json");

    public bool DarkTheme { get; set; } = true;
    public bool ShowFiles { get; set; } = true;
    public bool ShowInfo { get; set; }
    public double Width { get; set; } = 1280;
    public double Height { get; set; } = 820;
    public bool Maximized { get; set; }
    public string DrawColor { get; set; } = "#FFF24B4B";
    public string? FillColor { get; set; }
    public double DrawSize { get; set; } = 4;
    public double TextSize { get; set; } = 32;
    public int Quality { get; set; } = 90;
    public bool KeepMetadata { get; set; } = true;
    public List<string> RecentFolders { get; set; } = [];
    public List<string> TargetFolders { get; set; } = [];

    public static AppSettings Load()
    {
        try { return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(File.Exists(FilePath) ? FilePath : OldFilePath)) ?? new AppSettings(); }
        catch (Exception) { return new AppSettings(); }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception)
        {
            // Losing preferences is not worth an error dialog on exit.
        }
    }

    public static void Remember(List<string> list, string folder)
    {
        list.RemoveAll(f => string.Equals(f, folder, StringComparison.OrdinalIgnoreCase));
        list.Insert(0, folder);
        if (list.Count > 9) list.RemoveRange(9, list.Count - 9);
    }
}
