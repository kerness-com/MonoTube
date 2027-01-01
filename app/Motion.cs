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

    private static void Add(Storyboard story, FrameworkElement target, DependencyProperty property,
        double from, double to, int ms, int delay = 0, bool bounce = false)
    {
        var animation = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        void Frame(double value, int time) => animation.KeyFrames.Add(new EasingDoubleKeyFrame(
            value, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(time)),
            new CubicEase { EasingMode = EasingMode.EaseOut }));
        Frame(from, 0);
        if (delay > 0) Frame(from, delay);
        if (bounce) Frame(1.09, 220);
        Frame(to, delay + ms);
        Storyboard.SetTarget(animation, target);
        PropertyPath path = property == UIElement.OpacityProperty ? new PropertyPath(property)
            : target.RenderTransform is TransformGroup
                ? new PropertyPath(property == TranslateTransform.YProperty ? "(0).(1)[1].(2)" : "(0).(1)[0].(2)",
                    UIElement.RenderTransformProperty, TransformGroup.ChildrenProperty, property)
                : new PropertyPath("(0).(1)", UIElement.RenderTransformProperty, property);
        Storyboard.SetTargetProperty(animation, path);
        story.Children.Add(animation);
    }

    private static void Zoom(FrameworkElement item, ScaleTransform scale, double from, double to, int ms, bool bounce = false)
    {
        scale.ScaleX = scale.ScaleY = to;
        if (!SystemParameters.ClientAreaAnimation) return;
        var story = new Storyboard();
        Add(story, item, ScaleTransform.ScaleXProperty, from, to, ms, bounce: bounce);
        Add(story, item, ScaleTransform.ScaleYProperty, from, to, ms, bounce: bounce);
        story.Begin(item);
    }

    private static void PressChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        var face = (FrameworkElement)target;
        var scale = face.RenderTransform as ScaleTransform;
        if (face.RenderTransform is TransformGroup group) scale = group.Children.OfType<ScaleTransform>().FirstOrDefault();
        if (scale == null || scale.IsFrozen) face.RenderTransform = scale = new ScaleTransform();
        Zoom(face, scale, scale.ScaleX, (bool)args.NewValue ? .95 : 1, 100);
    }

    internal static void Preview(FrameworkElement thumb, bool hover)
    {
        thumb.RenderTransformOrigin = new Point(.5,.5);
        if (thumb.RenderTransform is not ScaleTransform scale || scale.IsFrozen)
            thumb.RenderTransform = scale = new ScaleTransform();
        Zoom(thumb, scale, scale.ScaleX, hover ? 1.03 : 1, 220);
    }

    internal static void Rise(FrameworkElement item, int index, Action done)
    {
        bool card = index >= 0;
        var slide = new TranslateTransform();
        item.RenderTransform = new TransformGroup { Children = { new ScaleTransform(), slide } };
        Enter(item, card ? 16 : 8, card ? 360 : 180, Math.Max(0, index) * 40, done);
    }

    internal static void Reveal(FrameworkElement item, int ms)
    {
        var slide = new TranslateTransform();
        item.RenderTransform = slide;
        Enter(item, 12, ms);
    }

    private static void Enter(FrameworkElement item, double distance, int ms,
        int delay = 0, Action? done = null)
    {
        item.Opacity = 1;
        if (!SystemParameters.ClientAreaAnimation) { done?.Invoke(); return; }
        var story = new Storyboard();
        Add(story, item, UIElement.OpacityProperty, 0, 1, ms, delay);
        Add(story, item, TranslateTransform.YProperty, distance, 0, ms, delay);
        if (done != null) story.Completed += (_, _) => done();
        story.Begin(item);
    }

    internal static void GrowMenu(object sender, RoutedEventArgs args)
    {
        var menu = (ContextMenu)sender;
        menu.RenderTransformOrigin = new Point(.5,.5);
        var scale = new ScaleTransform();
        menu.RenderTransform = scale;
        Zoom(menu, scale, .94, 1, 160);
    }

    internal static void Like(Button button)
    {
        if ((button.Template.FindName("Symbol", button) ?? button.Template.FindName("Glyph", button)) is not FrameworkElement icon) return;
        icon.RenderTransformOrigin = new Point(.5,.5);
        var scale = new ScaleTransform();
        icon.RenderTransform = scale;
        Zoom(icon, scale, .4, 1, 360, true);
    }

    internal static void GrowBar(FrameworkElement bar)
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        var scale = new ScaleTransform();
        bar.RenderTransform = scale;
        var story = new Storyboard();
        Add(story, bar, ScaleTransform.ScaleXProperty, 0, 1, 600);
        story.Begin(bar);
    }

    internal static void SlideSwitch(FrameworkElement knob, bool enabled, bool animate)
    {
        var travel = (TranslateTransform)knob.RenderTransform;
        double start = travel.X;
        travel.X = enabled ? 18 : 0;
        if (!animate || !SystemParameters.ClientAreaAnimation) return;
        var story = new Storyboard();
        Add(story, knob, TranslateTransform.XProperty, start, enabled ? 18 : 0, 200);
        story.Begin(knob);
    }
}
