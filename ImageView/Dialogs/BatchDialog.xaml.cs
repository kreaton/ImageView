using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using ImageView.Core;
using Microsoft.Win32;

namespace ImageView.Dialogs;

/// <summary>Asks how to export the selected files, and exports them.</summary>
public partial class BatchDialog
{
    private readonly IReadOnlyList<string> _sources;
    private readonly string _sourceFolder;
    private CancellationTokenSource? _running;

    public BatchDialog(Window owner, IReadOnlyList<string> sources)
    {
        _sources = sources;
        _sourceFolder = Path.GetDirectoryName(sources[0])!;
        InitializeComponent();
        Owner = owner;
        Subject.Text = sources.Count == 1 ? Path.GetFileName(sources[0]) : $"{sources.Count:N0} selected files. The originals stay as they are.";
        FolderBox.Text = Path.Combine(_sourceFolder, "Export");
        Loaded += (_, _) =>
        {
            FolderBox.Focus();
            FolderBox.SelectAll();
        };
    }

    public BatchResult? Result { get; private set; }
    public string Folder { get; private set; } = "";

    private void OnBrowse(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Export to folder" };
        dialog.InitialDirectory = Directory.Exists(FolderBox.Text) ? FolderBox.Text : _sourceFolder;
        if (dialog.ShowDialog(this) == true) FolderBox.Text = dialog.FolderName;
    }

    private void OnChanged(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized) return;
        // Several files cannot all have the same name
        var mustNumber = RenameCheck.IsChecked == true && _sources.Count > 1;
        if (mustNumber) NumberCheck.IsChecked = true;
        NumberCheck.IsEnabled = !mustNumber;

        Error.Visibility = Visibility.Collapsed;
        var folder = ReadFolder(out _);
        FolderNote.Text = folder != null && !Directory.Exists(folder) ? "This folder will be created." : "";
        NamePreview.Text = ReadOptions(out _) is { } options ? "New names: " + Names(options) : "";
    }

    private string Names(BatchOptions options)
    {
        var names = BatchExport.Plan(_sources, "", options, true).Select(f => f.Target).ToList();
        return names.Count <= 3 ? string.Join(", ", names) : $"{names[0]}, {names[1]} … {names[^1]}";
    }

    private string? ReadFolder(out string error)
    {
        var text = FolderBox.Text.Trim().Trim('"');
        error = "Enter a full folder path, such as D:\\Photos.";
        if (!Path.IsPathFullyQualified(text)) return null;
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(text));
        error = "Choose another folder than the one the files are in.";
        return string.Equals(folder, Path.TrimEndingDirectorySeparator(_sourceFolder), StringComparison.OrdinalIgnoreCase) ? null : folder;
    }

    private BatchOptions? ReadOptions(out string error)
    {
        var (percent, first, name) = (100.0, 0, NameBox.Text.Trim());
        error = "Enter a size from 1 to 400 %.";
        if (ResizeCheck.IsChecked == true
            && !(double.TryParse(PercentBox.Text.Replace(',', '.'), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite, CultureInfo.InvariantCulture, out percent) && percent is >= 1 and <= 400)) return null;
        error = name.Length == 0 ? "Enter the new name." : "That file name is not valid.";
        if (RenameCheck.IsChecked == true && (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)) return null;
        error = "Enter the first number, 0 or higher.";
        if (NumberCheck.IsChecked == true && !int.TryParse(StartBox.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out first)) return null;

        return new BatchOptions
        {
            ResizePercent = percent,
            AutoAdjust = AdjustCheck.IsChecked == true,
            RedEye = RedEyeCheck.IsChecked == true,
            Name = RenameCheck.IsChecked == true ? name : null,
            FirstNumber = NumberCheck.IsChecked == true ? first : null,
            Digits = DigitsBox.SelectedIndex + 1
        };
    }

    private async void OnOk(object sender, RoutedEventArgs e)
    {
        if (ReadFolder(out var error) is not { } folder || ReadOptions(out error) is not { } options)
        {
            Fail(error);
            return;
        }

        try
        {
            Directory.CreateDirectory(folder);
            var files = BatchExport.Plan(_sources, folder, options, true);
            var existing = files.Count(f => File.Exists(f.Target));
            if (existing > 0)
            {
                var message = existing == 1 ? "The folder already has a file with one of the new names." : $"The folder already has {existing:N0} files with the new names.";
                var choice = MessageDialog.Show(this, "Files already exist", message, "Keep both", "Replace", "Cancel");
                if (choice is not (0 or 1)) return;
                if (choice == 0) files = BatchExport.Plan(_sources, folder, options, false);
            }

            Folder = folder;
            _running = new CancellationTokenSource();
            var cancel = _running.Token;
            Choices.IsEnabled = Ok.IsEnabled = false;
            Working.Visibility = Visibility.Visible;
            Progress.Maximum = files.Count;
            var progress = new Progress<int>(done =>
            {
                Progress.Value = done;
                if (!cancel.IsCancellationRequested) WorkingText.Text = $"{done + 1:N0} of {files.Count:N0}: {Path.GetFileName(files[done].Source)}";
            });
            Result = await Task.Run(() => BatchExport.Run(files, options, ((IProgress<int>)progress).Report, cancel));
            _running = null;
            DialogResult = true;
        }
        catch (Exception ex)
        {
            _running = null;
            Choices.IsEnabled = Ok.IsEnabled = true;
            Working.Visibility = Visibility.Collapsed;
            Fail(ex.Message);
        }
    }

    /// <summary>Cancel and the close button stop the export after the file it is working on; then the dialog closes by itself.</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        if (_running != null)
        {
            _running.Cancel();
            WorkingText.Text = "Stopping…";
            e.Cancel = true;
        }

        base.OnClosing(e);
    }

    private void Fail(string message)
    {
        Error.Text = message;
        Error.Visibility = Visibility.Visible;
    }
}
