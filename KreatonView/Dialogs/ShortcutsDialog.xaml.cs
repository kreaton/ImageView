using System.Windows;

namespace KreatonView.Dialogs;

public partial class ShortcutsDialog
{
    public ShortcutsDialog(Window owner, IEnumerable<AppAction> actions)
    {
        InitializeComponent();
        Owner = owner;
        List.ItemsSource = actions.Where(a => a.Shortcuts.Length > 0)
            .Select(a => new { a.Title, Keys = string.Join("  or  ", a.Shortcuts.Select(k => k.ToString()).Distinct().Take(2)) });
    }
}
