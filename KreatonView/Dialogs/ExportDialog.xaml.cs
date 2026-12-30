using System.IO;
using System.Windows;
using System.Windows.Controls;
using KreatonView.Core;
using Microsoft.Win32;

namespace KreatonView.Dialogs;

public partial class ExportDialog
{
    private readonly bool _hasMetadata;
    private bool _updating;

    public ExportDialog(Window owner, string folder, string name, SaveFormat format, bool hasMetadata, string? reason)
    {
        InitializeComponent();
        Owner = owner;
        _hasMetadata = hasMetadata;
        Reason.Text = reason ?? "";
        Reason.Visibility = reason == null ? Visibility.Collapsed : Visibility.Visible;
        FormatBox.ItemsSource = ImageFormats.SaveFormats;
        FolderBox.Text = folder;
        NameBox.Text = Path.GetFileNameWithoutExtension(name) + format.Extension;
        FormatBox.SelectedItem = format;
        Quality.Value = App.Settings.Quality;
        Metadata.IsChecked = App.Settings.KeepMetadata;
        Loaded += (_, _) =>
        {
            NameBox.Focus();
            NameBox.Select(0, Path.GetFileNameWithoutExtension(NameBox.Text).Length);
        };
    }

    public string FullPath { get; private set; } = "";
    public SaveOptions Options => new(Format, (int)Quality.Value, Metadata.IsChecked == true);

    private SaveFormat Format => (SaveFormat)FormatBox.SelectedItem;

    private void OnFormatChanged(object sender, SelectionChangedEventArgs e)
    {
        QualityRow.Visibility = Format.HasQuality ? Visibility.Visible : Visibility.Collapsed;
        Metadata.Visibility = _hasMetadata && Format.HasMetadata ? Visibility.Visible : Visibility.Collapsed;
        if (_updating || ImageFormats.ForPath(NameBox.Text) == Format) return;
        // Only replace endings that are image types, so "scan 12.05" keeps its dot.
        var name = ImageFormats.IsImage(NameBox.Text) ? Path.GetFileNameWithoutExtension(NameBox.Text) : NameBox.Text;
        NameBox.Text = name + Format.Extension;
    }

    private void OnNameChanged(object sender, TextChangedEventArgs e)
    {
        if (ImageFormats.ForPath(NameBox.Text) is not { } format) return;
        _updating = true;
        FormatBox.SelectedItem = format;
        _updating = false;
    }

    private void OnQualityChanged(object sender, RoutedPropertyChangedEventArgs<double> e) =>
        QualityText.Text = $"{(int)e.NewValue} · " + (e.NewValue switch { >= 95 => "Best", >= 85 => "High", >= 65 => "Medium", _ => "Small file" });

    private void OnBrowse(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Save to folder" };
        if (Directory.Exists(FolderBox.Text)) dialog.InitialDirectory = FolderBox.Text;
        if (dialog.ShowDialog(this) == true) FolderBox.Text = dialog.FolderName;
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        var name = NameBox.Text.Trim();
        var folder = FolderBox.Text.Trim();
        if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) { Fail("That file name is not valid."); return; }
        if (!Path.IsPathFullyQualified(folder) || !Directory.Exists(folder)) { Fail("That folder does not exist."); return; }
        if (ImageFormats.ForPath(name) != Format) name += Format.Extension;

        var path = Path.Combine(folder, name);
        if (File.Exists(path) && MessageDialog.Show(this, "Replace file?", $"“{name}” already exists in this folder.", "Replace", "Cancel") != 0) return;

        FullPath = path;
        if (Format.HasQuality) App.Settings.Quality = (int)Quality.Value;
        if (Metadata.IsVisible) App.Settings.KeepMetadata = Metadata.IsChecked == true;
        DialogResult = true;
    }

    private void Fail(string message)
    {
        Error.Text = message;
        Error.Visibility = Visibility.Visible;
    }
}
