using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace KreatonView.Dialogs;

public partial class RotateDialog
{
    private bool _updating;

    public RotateDialog(Window owner, BitmapSource image)
    {
        InitializeComponent();
        Owner = owner;
        Preview.Source = image;
        AngleBox.Text = "0";
        Loaded += (_, _) =>
        {
            AngleBox.Focus();
            AngleBox.SelectAll();
        };
    }

    public double Angle { get; private set; }

    private void OnSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_updating) AngleBox.Text = e.NewValue.ToString("0.0", CultureInfo.InvariantCulture);
    }

    private void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        var valid = double.TryParse(AngleBox.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var angle) && Math.Abs(angle) <= 360;
        Ok.IsEnabled = valid && angle % 360 != 0;
        if (!valid) return;
        Angle = angle;
        PreviewAngle.Angle = angle;
        _updating = true;
        AngleSlider.Value = angle;
        _updating = false;
    }

    private void OnOk(object sender, RoutedEventArgs e) => DialogResult = true;
}
