using System.Windows.Input;

namespace ImageView;

public readonly record struct Shortcut(Key Key, ModifierKeys Modifiers = ModifierKeys.None)
{
    public override string ToString()
    {
        var text = "";
        if (Modifiers.HasFlag(ModifierKeys.Control)) text += "Ctrl+";
        if (Modifiers.HasFlag(ModifierKeys.Alt)) text += "Alt+";
        if (Modifiers.HasFlag(ModifierKeys.Shift)) text += "Shift+";
        return text + Key switch
        {
            Key.OemPlus or Key.Add => "+",
            Key.OemMinus or Key.Subtract => "−",
            Key.Left => "←",
            Key.Right => "→",
            Key.Up => "↑",
            Key.Down => "↓",
            Key.Delete => "Del",
            Key.Escape => "Esc",
            Key.Back => "Backspace",
            Key.Prior => "Page Up",
            Key.Next => "Page Down",
            Key.Return => "Enter",
            >= Key.D0 and <= Key.D9 => ((int)Key - (int)Key.D0).ToString(),
            _ => Key.ToString()
        };
    }
}

/// <summary>A command with one definition behind its menu item, toolbar button, tooltip and shortcut.</summary>
public sealed class AppAction(string id, string title, string? icon, Action run, Func<bool>? enabled, params Shortcut[] shortcuts)
{
    public string Id => id;
    public string Title => title;
    public string? Icon => icon;
    public Shortcut[] Shortcuts => shortcuts;
    public bool IsEnabled => enabled?.Invoke() ?? true;
    public void Run() => run();
}
