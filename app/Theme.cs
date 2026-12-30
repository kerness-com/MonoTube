using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media.Animation;

namespace MonoTube;

public static class Theme
{
    public static void Apply(string name)
    {
        var palette = name?.ToLowerInvariant() switch
        {
            "oled" => "Oled",
            "light" => "Light",
            _ => "Dark"
        };
        // Replace only the application palette. A player can merge Dark.xaml locally.
        var dictionaries = Application.Current.Resources.MergedDictionaries;
        var current = dictionaries.First(d => d.Contains("Bg"));
        var source = new Uri($"/MonoTube;component/Themes/{palette}.xaml", UriKind.Relative);
        dictionaries[dictionaries.IndexOf(current)] = new ResourceDictionary { Source = source };
    }

    public static TimeSpan Motion(int ms) =>
        SystemParameters.ClientAreaAnimation ? TimeSpan.FromMilliseconds(ms) : TimeSpan.Zero;

    public static TimeSpan Motion(string key) =>
        Motion((int)((Duration)Application.Current.FindResource(key)).TimeSpan.TotalMilliseconds);

    public static readonly DependencyProperty IconProperty =
        DependencyProperty.RegisterAttached("Icon", typeof(string), typeof(Theme));

    public static string? GetIcon(DependencyObject target) => (string?)target.GetValue(IconProperty);
    public static void SetIcon(DependencyObject target, string? value) => target.SetValue(IconProperty, value);

    public static readonly DependencyProperty HoverProperty = DependencyProperty.RegisterAttached(
        "Hover", typeof(bool), typeof(Theme), new PropertyMetadata(false, OnHoverChanged));

    public static bool GetHover(DependencyObject target) => (bool)target.GetValue(HoverProperty);
    public static void SetHover(DependencyObject target, bool value) => target.SetValue(HoverProperty, value);

    private static void OnHoverChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        var overlay = (FrameworkElement)target;
        double opacity = (bool)args.NewValue ? 1 : 0;
        var duration = Motion("ButtonHoverDuration");
        // Begin at the current value so a fast pointer reversal does not jump.
        double from = overlay.Opacity;
        overlay.Opacity = opacity;
        overlay.BeginAnimation(UIElement.OpacityProperty, duration == TimeSpan.Zero ? null :
            new DoubleAnimation(from, opacity, duration)
            {
                EasingFunction = (IEasingFunction)overlay.FindResource("EaseOut"),
                FillBehavior = FillBehavior.Stop
            });
    }
}

public sealed class CompactPageConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is double width && width < (double)parameter;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
