using System.Collections.Specialized;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media.Imaging;
using KreatonView.Core;

namespace KreatonView.Tests;

/// <summary>A clipboard of the test's own.</summary>
public sealed class TestClipboard : SystemClipboard
{
    private DataObject _data = new();

    /// <summary>Acts as if another program keeps the clipboard open.</summary>
    public bool InUse { get; set; }

    public DataObject Data
    {
        get => InUse ? throw new COMException("OpenClipboard failed", unchecked((int)0x800401D0)) : _data;
        set => _data = value;
    }

    public override bool HasFiles => Data.ContainsFileDropList();
    public override StringCollection Files => Data.GetFileDropList();
    public override object? Png => Data.GetData("PNG");
    public override BitmapSource? Image => Data.ContainsImage() ? Data.GetImage() : null;

    public override void Set(DataObject data)
    {
        _ = Data; // fails while in use
        Data = data;
    }
}

/// <summary>A test that would replace what the user has copied, so it only runs on GitHub.</summary>
public sealed class RealClipboardFactAttribute : FactAttribute
{
    public RealClipboardFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") Skip = "Uses the real clipboard; runs on GitHub only.";
    }
}
