using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ImageView.Core;

namespace ImageView.Controls;

/// <summary>One slider of the panel.</summary>
public sealed class AdjustSlider(string name, string hint, double minimum = -100) : INotifyPropertyChanged
{
    private double _value;
    private bool _isEnabled = true;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Name => name;
    public string Hint => hint;
    public double Minimum => minimum;

    public double Value
    {
        get => _value;
        set
        {
            if (_value == value) return;
            _value = value;
            PropertyChanged?.Invoke(this, new(nameof(Value)));
        }
    }

    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            _isEnabled = value;
            PropertyChanged?.Invoke(this, new(nameof(IsEnabled)));
        }
    }
}

/// <summary>The sliders and buttons for light, colour and detail.</summary>
public partial class AdjustPanel
{
    private readonly AdjustSlider
        _brightness = new("Brightness", "Lighter or darker, without losing black and white"),
        _contrast = new("Contrast", "More or less difference between light and dark"),
        _highlights = new("Highlights", "Only the bright areas, such as a sky. To the left brings detail back"),
        _shadows = new("Shadows", "Only the dark areas. To the right shows what is in them"),
        _whites = new("Whites", "How much of the picture is completely white"),
        _blacks = new("Blacks", "How much of the picture is completely black, to the left for more"),
        _warmth = new("Warmth", "Cooler and bluer, or warmer and more yellow"),
        _tint = new("Tint", "Greener, or more magenta"),
        _saturation = new("Saturation", "How strong the colours are"),
        _sharpness = new("Sharpness", "Makes fine detail stand out", minimum: 0);

    private bool _setting;

    public AdjustPanel()
    {
        InitializeComponent();
        LightRows.ItemsSource = new[] { _brightness, _contrast, _highlights, _shadows, _whites, _blacks };
        ColourRows.ItemsSource = new[] { _warmth, _tint, _saturation };
        DetailRows.ItemsSource = new[] { _sharpness };
        foreach (AdjustSlider slider in AllSliders())
            slider.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(AdjustSlider.Value)) OnChanged();
            };
        OnChanged();
    }

    /// <summary>Raised when the user has changed something.</summary>
    public event Action? Changed;

    /// <summary>Raised by the Auto improve button.</summary>
    public event Action? AutoRequested;

    public event Action? OriginalChanged;
    public event Action? Applied;
    public event Action? Cancelled;

    public bool ShowsOriginal { get => OriginalCheck.IsChecked == true; set => OriginalCheck.IsChecked = value; }

    public AdjustSettings Settings
    {
        get => new()
        {
            Brightness = _brightness.Value, Contrast = _contrast.Value, Highlights = _highlights.Value, Shadows = _shadows.Value,
            Whites = _whites.Value, Blacks = _blacks.Value, Warmth = _warmth.Value, Tint = _tint.Value,
            Saturation = _saturation.Value, Sharpness = _sharpness.Value, BlackAndWhite = BlackAndWhiteCheck.IsChecked == true,
        };
        set
        {
            _setting = true; // one change, not one for every slider
            (_brightness.Value, _contrast.Value, _highlights.Value, _shadows.Value) = (value.Brightness, value.Contrast, value.Highlights, value.Shadows);
            (_whites.Value, _blacks.Value, _warmth.Value, _tint.Value) = (value.Whites, value.Blacks, value.Warmth, value.Tint);
            (_saturation.Value, _sharpness.Value) = (value.Saturation, value.Sharpness);
            BlackAndWhiteCheck.IsChecked = value.BlackAndWhite;
            _setting = false;
            OnChanged();
        }
    }

    private IEnumerable<AdjustSlider> AllSliders() =>
        new[] { LightRows, ColourRows, DetailRows }.SelectMany(rows => (AdjustSlider[])rows.ItemsSource);

    private void OnChanged()
    {
        if (_setting) return;
        ResetButton.IsEnabled = !Settings.IsNeutral;
        Changed?.Invoke();
    }

    private void OnBlackAndWhite(object sender, RoutedEventArgs e)
    {
        _saturation.IsEnabled = BlackAndWhiteCheck.IsChecked != true;
        OnChanged();
    }

    private void OnAuto(object sender, RoutedEventArgs e) => AutoRequested?.Invoke();

    private void OnOriginalChanged(object sender, RoutedEventArgs e) => OriginalChanged?.Invoke();
    private void OnApply(object sender, RoutedEventArgs e) => Applied?.Invoke();
    private void OnCancel(object sender, RoutedEventArgs e) => Cancelled?.Invoke();

    private void OnReset(object sender, RoutedEventArgs e) => Settings = new AdjustSettings();

    /// <summary>
    /// Gives the slider the focus, which the arrow keys need. The slider does not do that itself when a click
    /// next to the thumb moves it, and it keeps that click from its own handlers, so this is on the row.
    /// </summary>
    private void OnRowClicked(object sender, MouseButtonEventArgs e) => ((Grid)sender).Children.OfType<Slider>().Single().Focus();

    private void OnRowPressed(object sender, MouseButtonEventArgs e)
    {
        // The slider handles its own clicks, so this is the name or the number
        if (e.ClickCount == 2 && ((FrameworkElement)sender).DataContext is AdjustSlider slider) slider.Value = 0;
    }
}
