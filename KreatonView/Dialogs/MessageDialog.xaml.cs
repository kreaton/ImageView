using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace KreatonView.Dialogs;

/// <summary>A message with buttons, optionally with one line of input.</summary>
public partial class MessageDialog
{
    private int _result = -1;

    private MessageDialog(Window? owner, string title, string message, string[] buttons)
    {
        InitializeComponent();
        if (owner is { IsVisible: true }) Owner = owner;
        else WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Title = title;
        Message.Text = message;
        Message.Visibility = message.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        for (var i = 0; i < buttons.Length; i++)
        {
            var index = i;
            var button = new Button
            {
                Content = buttons[i], Margin = new Thickness(i == 0 ? 0 : 10, 0, 0, 0),
                IsDefault = i == 0, IsCancel = i == buttons.Length - 1 && i > 0
            };
            if (i == 0) button.Style = (Style)FindResource("PrimaryButton");
            button.Click += (_, _) =>
            {
                _result = index;
                DialogResult = true;
            };
            Buttons.Children.Add(button);
        }

        Loaded += (_, _) =>
        {
            if (Input.IsVisible) Input.Focus();
            else Buttons.Children[0].Focus();
        };
    }

    /// <summary>Returns the index of the clicked button. The first is the default, the last is Escape.</summary>
    public static int Show(Window? owner, string title, string message, params string[] buttons)
    {
        var dialog = new MessageDialog(owner, title, message, buttons);
        dialog.ShowDialog();
        return dialog._result < 0 ? buttons.Length - 1 : dialog._result;
    }

    /// <summary>Asks for a file name, with the part before the extension selected.</summary>
    public static string? AskFileName(Window owner, string title, string name, string action)
    {
        var dialog = new MessageDialog(owner, title, "", [action, "Cancel"]) { Input = { Text = name, Visibility = Visibility.Visible, Margin = new Thickness(0) } };
        dialog.Input.Select(0, Path.GetFileNameWithoutExtension(name).Length);
        dialog.ShowDialog();
        var text = dialog.Input.Text.Trim();
        return dialog._result == 0 && text.Length > 0 ? text : null;
    }
}
