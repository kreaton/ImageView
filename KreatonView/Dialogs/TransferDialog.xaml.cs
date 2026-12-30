using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using KreatonView.Core;
using Microsoft.Win32;

namespace KreatonView.Dialogs;

/// <summary>Picks the target folder for a move or copy and settles name clashes.</summary>
public partial class TransferDialog
{
    private readonly string _source;

    public TransferDialog(Window owner, string source, bool move)
    {
        InitializeComponent();
        Owner = owner;
        _source = source;
        Title = move ? "Move File" : "Copy File";
        Ok.Content = move ? "Move" : "Copy";
        Subject.Text = Path.GetFileName(source);
        var recent = App.Settings.TargetFolders;
        Recent.ItemsSource = recent;
        RecentPanel.Visibility = recent.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        FolderBox.Text = recent.FirstOrDefault() ?? Path.GetDirectoryName(source) ?? "";
        Loaded += (_, _) =>
        {
            FolderBox.Focus();
            FolderBox.SelectAll();
        };
    }

    public string TargetPath { get; private set; } = "";
    public bool Overwrite { get; private set; }

    private void OnRecentSelected(object sender, SelectionChangedEventArgs e)
    {
        if (Recent.SelectedItem is string folder) FolderBox.Text = folder;
    }

    private void OnRecentDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Recent.SelectedItem != null) OnOk(sender, e);
    }

    private void OnBrowse(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Choose a folder" };
        if (Directory.Exists(FolderBox.Text)) dialog.InitialDirectory = FolderBox.Text;
        if (dialog.ShowDialog(this) == true) FolderBox.Text = dialog.FolderName;
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        var folder = FolderBox.Text.Trim().Trim('"');
        if (!Path.IsPathFullyQualified(folder)) { Fail("Enter a full folder path, such as D:\\Photos."); return; }
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));

        if (string.Equals(folder, Path.TrimEndingDirectorySeparator(Path.GetDirectoryName(_source)!), StringComparison.OrdinalIgnoreCase))
        {
            Fail("The file is already in that folder.");
            return;
        }

        if (!Directory.Exists(folder))
        {
            if (MessageDialog.Show(this, "Create folder?", $"“{folder}” does not exist yet.", "Create", "Cancel") != 0) return;
            try { Directory.CreateDirectory(folder); }
            catch (Exception ex) { Fail(ex.Message); return; }
        }

        var target = Path.Combine(folder, Path.GetFileName(_source));
        if (File.Exists(target))
        {
            var choice = MessageDialog.Show(this, "File already exists",
                $"The folder already has a file named “{Path.GetFileName(_source)}”.", "Keep both", "Replace", "Cancel");
            if (choice == 2) return;
            if (choice == 0) target = FileOperations.UniquePath(target);
            Overwrite = choice == 1;
        }

        TargetPath = target;
        AppSettings.Remember(App.Settings.TargetFolders, folder);
        DialogResult = true;
    }

    private void Fail(string message)
    {
        Error.Text = message;
        Error.Visibility = Visibility.Visible;
    }
}
