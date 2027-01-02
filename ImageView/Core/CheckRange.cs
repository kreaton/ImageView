namespace ImageView.Core;

/// <summary>
/// Selects the files from one place in the list to another, while the other end still moves.
/// Files that the range leaves again get back what they had before.
/// </summary>
public sealed class CheckRange(IReadOnlyList<FileItem> items, int start, bool check)
{
    private readonly bool[] _before = items.Select(i => i.IsChecked).ToArray();

    public void ExtendTo(int end)
    {
        var (first, last) = (Math.Min(start, end), Math.Max(start, end));
        for (var i = 0; i < items.Count; i++)
            if (items[i].IsImage) items[i].IsChecked = i >= first && i <= last ? check : _before[i];
    }
}
