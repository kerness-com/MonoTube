using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace MonoTube;

public static partial class Theme
{
    public static readonly DependencyProperty PressedProperty = DependencyProperty.RegisterAttached(
        "Pressed", typeof(bool), typeof(Theme), new PropertyMetadata(false, PressChanged));
    public static bool GetPressed(DependencyObject target) => (bool)target.GetValue(PressedProperty);
    public static void SetPressed(DependencyObject target, bool value) => target.SetValue(PressedProperty, value);

    private static void PressChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        var face = (FrameworkElement)target;
        var scale = face.RenderTransform as ScaleTransform;
        if (face.RenderTransform is TransformGroup group) scale = group.Children.OfType<ScaleTransform>().FirstOrDefault();
        if (scale == null || scale.IsFrozen) face.RenderTransform = scale = new ScaleTransform();
        double to = (bool)args.NewValue ? face is StackPanel ? .98 : .94 : 1;
        var motion = new DoubleAnimation(scale.ScaleX, to, Motion(100));
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, motion);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, motion);
    }

    internal static void Rise(FrameworkElement item, int index, Action done)
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        bool card = index >= 0;
        var slide = new TranslateTransform();
        item.RenderTransform = new TransformGroup { Children = { new ScaleTransform(), slide } };
        var delay = Motion(Math.Clamp(index, 0, 10) * 30);
        DoubleAnimation Enter(double from, double to) => new(from, to, Motion(card ? 360 : 180))
        {
            BeginTime = delay, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        item.Opacity = 0;
        item.BeginAnimation(UIElement.OpacityProperty, Enter(0, 1));
        var movement = Enter(card ? 16 : 8, 0);
        movement.Completed += (_, _) => done();
        slide.BeginAnimation(TranslateTransform.YProperty, movement);
    }

    internal static void GrowMenu(object sender, RoutedEventArgs args)
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        var menu = (ContextMenu)sender;
        Elements.Fade(menu, 0, 1, "MenuDuration");
        Scale(menu, .94, 160, new QuadraticEase { EasingMode = EasingMode.EaseOut });
    }

    internal static void Like(Button button)
    {
        if (SystemParameters.ClientAreaAnimation && button.Template.FindName("Symbol", button) is FrameworkElement icon)
            Scale(icon, .4, 360, new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = .65 });
    }

    private static void Scale(FrameworkElement item, double from, int ms, IEasingFunction ease)
    {
        item.RenderTransformOrigin = new Point(.5,.5);
        var scale = new ScaleTransform();
        item.RenderTransform = scale;
        var animation = new DoubleAnimation(from, 1, Motion(ms)) { EasingFunction = ease, FillBehavior = FillBehavior.Stop };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
    }

    internal static void SlideSwitch(TranslateTransform knob, bool enabled, bool animate)
    {
        double start = knob.X;
        knob.X = enabled ? 18 : 0;
        knob.BeginAnimation(TranslateTransform.XProperty, animate ?
            new DoubleAnimation(start, enabled ? 18 : 0, Motion(200)) {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop
            } : null);
    }
}
