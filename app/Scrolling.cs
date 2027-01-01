using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace MonoTube;

public partial class AccountWindow
{
    private readonly Stopwatch wheelClock = new();
    private double wheelStart, wheelTarget;

    private readonly HashSet<FrameworkElement> entering = [];
    private void Enter(FrameworkElement item, int index = -1)
    {
        if (!SystemParameters.ClientAreaAnimation || wheelClock.IsRunning) return;
        entering.Add(item);
        Theme.Rise(item, index, () => entering.Remove(item));
    }

    private void FinishEntrances()
    {
        foreach (var item in entering)
        {
            item.BeginAnimation(OpacityProperty, null);
            item.Opacity = 1;
            if (item.RenderTransform is TransformGroup transforms)
                foreach (var slide in transforms.Children.OfType<TranslateTransform>())
                    slide.BeginAnimation(TranslateTransform.YProperty, null);
        }
        entering.Clear();
    }

    private void PageWheel(object sender, MouseWheelEventArgs e)
    {
        if (Scroller.ScrollableHeight <= 0 || e.Delta == 0) return;
        e.Handled = true;
        if (results != null) feedMoved = true;
        FinishEntrances();
        double step = SystemParameters.WheelScrollLines < 0
            ? Scroller.ViewportHeight : SystemParameters.WheelScrollLines * 16 * 1.5;
        double delta = -step * e.Delta / Mouse.MouseWheelDeltaForOneLine;
        wheelStart = Scroller.VerticalOffset;
        // Discard pending travel immediately when the user reverses direction.
        double origin = wheelClock.IsRunning && (wheelTarget - wheelStart) * delta > 0
            ? wheelTarget : wheelStart;
        wheelTarget = Math.Clamp(origin + delta, 0, Scroller.ScrollableHeight);
        if (!SystemParameters.ClientAreaAnimation || wheelTarget == wheelStart)
        {
            StopWheel();
            Scroller.ScrollToVerticalOffset(wheelTarget);
            return;
        }
        if (!wheelClock.IsRunning) CompositionTarget.Rendering += RenderWheel;
        wheelClock.Restart();
    }

    private void RenderWheel(object? sender, EventArgs e)
    {
        double t = Math.Min(1, wheelClock.Elapsed.TotalMilliseconds / 180);
        double offset = wheelTarget + (wheelStart - wheelTarget) * Math.Pow(1 - t, 3);
        double scale = VisualTreeHelper.GetDpi(Scroller).DpiScaleY;
        Scroller.ScrollToVerticalOffset(Math.Round(offset * scale) / scale);
        if (t >= 1) StopWheel();
    }

    private void StopWheel()
    {
        CompositionTarget.Rendering -= RenderWheel;
        wheelClock.Reset();
    }
}
