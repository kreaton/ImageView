using System.Collections.Specialized;
using System.Windows;
using System.Windows.Media.Imaging;

namespace KreatonView.Core;

/// <summary>The Windows clipboard. The tests replace it, so that they leave the user's clipboard alone.</summary>
public class SystemClipboard
{
    public virtual bool HasFiles => Clipboard.ContainsFileDropList();
    public virtual StringCollection Files => Clipboard.GetFileDropList();
    public virtual object? Png => Clipboard.GetData("PNG");
    public virtual BitmapSource? Image => Clipboard.GetImage();
    public virtual void Set(DataObject data) => Clipboard.SetDataObject(data, true);
}
