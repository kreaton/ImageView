using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using ImageMagick;

namespace KreatonView.Dialogs;

public partial class ResizeDialog
{
    private const int MaxSide = 30000;
    private readonly int _width, _height;
    private bool _updating;

    public ResizeDialog(Window owner, int width, int height)
    {
        InitializeComponent();
        Owner = owner;
        (_width, _height) = (width, height);
        Current.Text = $"Current size: {width} × {height} px";
        foreach (var p in new[] { 25, 50, 75, 200 })
        {
            var link = new Button { Content = p + "%", Style = (Style)FindResource("LinkButton"), MinWidth = 0, Margin = new Thickness(0, 0, 16, 0) };
            link.Click += (_, _) => PercentBox.Text = p.ToString();
            Presets.Children.Add(link);
        }

        PercentBox.Text = "100";
        Loaded += (_, _) =>
        {
            WidthBox.Focus();
            WidthBox.SelectAll();
        };
    }

    public int NewWidth { get; private set; }
    public int NewHeight { get; private set; }
    public FilterType Filter => Method.SelectedIndex switch { 1 => FilterType.Mitchell, 2 => FilterType.Point, _ => FilterType.Lanczos };

    private bool Locked => Lock.IsChecked == true;

    private void OnWidthChanged(object sender, TextChangedEventArgs e) => Update(() =>
    {
        if (!Number(WidthBox, out var w)) return;
        if (Locked) HeightBox.Text = Pixels(w * _height / _width);
        PercentBox.Text = Locked ? Percent(w / _width) : "";
    });

    private void OnHeightChanged(object sender, TextChangedEventArgs e) => Update(() =>
    {
        if (!Number(HeightBox, out var h)) return;
        if (Locked) WidthBox.Text = Pixels(h * _width / _height);
        PercentBox.Text = Locked ? Percent(h / _height) : "";
    });

    private void OnPercentChanged(object sender, TextChangedEventArgs e) => Update(() =>
    {
        if (!Number(PercentBox, out var p)) return;
        WidthBox.Text = Pixels(_width * p / 100);
        HeightBox.Text = Pixels(_height * p / 100);
    });

    private void OnLockClick(object sender, RoutedEventArgs e)
    {
        if (Locked) OnWidthChanged(sender, null!);
    }

    private void Update(Action action)
    {
        if (_updating) return;
        _updating = true;
        action();
        _updating = false;
        var valid = Number(WidthBox, out var w) & Number(HeightBox, out var h);
        Ok.IsEnabled = valid && w is >= 1 and <= MaxSide && h is >= 1 and <= MaxSide;
        if (Ok.IsEnabled) (NewWidth, NewHeight) = ((int)Math.Round(w), (int)Math.Round(h));
    }

    private static bool Number(TextBox box, out double value) =>
        double.TryParse(box.Text.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value) && value > 0;

    private static string Pixels(double v) => Math.Max(1, Math.Round(v)).ToString(CultureInfo.InvariantCulture);
    private static string Percent(double v) => (v * 100).ToString("0.##", CultureInfo.InvariantCulture);

    private void OnOk(object sender, RoutedEventArgs e) => DialogResult = true;
}
