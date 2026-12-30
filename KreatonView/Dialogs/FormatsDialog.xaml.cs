using System.Windows;
using System.Windows.Controls;
using KreatonView.Core;

namespace KreatonView.Dialogs;

/// <summary>Picks the image formats that Windows should open in this app.</summary>
public partial class FormatsDialog
{
    private readonly FileAssociations _associations;
    private readonly List<(ImageFileType Type, CheckBox Box, TextBlock App)> _rows = [];

    public FormatsDialog(Window owner, FileAssociations associations)
    {
        InitializeComponent();
        Owner = owner;
        _associations = associations;
        foreach (var type in ImageFormats.FileTypes)
        {
            var app = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 240 };
            app.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            DockPanel.SetDock(app, Dock.Right);
            var box = new CheckBox { Content = type.Name, IsChecked = associations.IsRegistered(type), ToolTip = string.Join(", ", type.Extensions) };
            Rows.Children.Add(new DockPanel { Margin = new Thickness(0, 4, 0, 4), Children = { app, box } });
            _rows.Add((type, box, app));
        }

        ShowApps();
        Activated += (_, _) => ShowApps(); // the user may come back from Windows Settings
    }

    private void ShowApps()
    {
        foreach (var (type, _, app) in _rows) app.Text = _associations.DefaultNames(type) is { Length: > 0 } names ? names : "No app chosen";
    }

    private void OnAll(object sender, RoutedEventArgs e)
    {
        foreach (var (_, box, _) in _rows) box.IsChecked = true;
    }

    private void OnApply(object sender, RoutedEventArgs e)
    {
        var chosen = _rows.Where(r => r.Box.IsChecked == true).Select(r => r.Type).ToList();
        _associations.Apply(chosen);
        ShowApps();
        if (!chosen.All(_associations.IsDefault)) _associations.OpenSettings();
    }
}
