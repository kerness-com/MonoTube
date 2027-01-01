using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace MonoTube;

// A disabled native child lets the parent WPF window receive mouse and keyboard input.
// mpv creates and presents its D3D11 swap chain inside this child. Keep its HWND stable
// while the WPF element moves between the main and mini window.
internal sealed class PlayerHost : DispatcherObject, IDisposable
{
    private const int Child = 0x40000000, Disabled = 0x08000000, ClipChildren = 0x02000000;
    private static readonly nint MessageOnly = -3;
    [DllImport("user32", CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowEx(int exStyle, string name, string title, int style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);
    [DllImport("user32")] private static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32")] private static extern nint SetParent(nint hwnd, nint parent);
    [DllImport("user32")] private static extern bool SetWindowPos(nint hwnd, nint after,
        int x, int y, int width, int height, int flags);
    [DllImport("user32")] private static extern bool ShowWindow(nint hwnd, int command);
    [DllImport("user32")] private static extern int SetWindowRgn(nint hwnd, nint region, bool redraw);
    [DllImport("gdi32")] private static extern nint CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("gdi32")] private static extern nint CreateRoundRectRgn(int x1, int y1, int x2, int y2, int w, int h);
    [DllImport("gdi32")] private static extern int CombineRgn(nint dest, nint left, nint right, int mode);
    [DllImport("gdi32")] private static extern bool DeleteObject(nint obj);

    private readonly FrameworkElement view;
    private nint parent;
    private (int X, int Y, int Width, int Height, int Clip, int Radius)? previous;
    internal nint Handle { get; }

    internal PlayerHost(FrameworkElement target)
    {
        view = target;
        parent = (PresentationSource.FromVisual(view) as HwndSource)?.Handle ?? MessageOnly;
        Handle = CreateWindowEx(0, "STATIC", "", Child | Disabled | ClipChildren | 4, // SS_BLACKRECT
            0, 0, 1, 1, parent, 0, 0, 0);
        if (Handle == 0) throw new InvalidOperationException();
        PresentationSource.AddSourceChangedHandler(view, SourceChanged);
        view.LayoutUpdated += Arrange;
        view.IsVisibleChanged += VisibilityChanged;
        Arrange(null, EventArgs.Empty);
    }

    private void VisibilityChanged(object sender, DependencyPropertyChangedEventArgs e) => Arrange(sender, EventArgs.Empty);

    private void SourceChanged(object sender, SourceChangedEventArgs e)
    {
        // WPF briefly disconnects the view when moving it to the fullscreen
        // layer. Keep the swap chain on the same HWND during this transition.
        if (e.NewSource is HwndSource source) Reparent(source.Handle);
        Arrange(sender, EventArgs.Empty);
    }

    private void Reparent(nint next)
    {
        if (parent == next) return;
        Hide();
        SetParent(Handle, next);
        parent = next;
    }

    private void Hide()
    {
        if (previous != null) ShowWindow(Handle, 0);
        previous = null;
    }

    // The page scrolls behind a fixed header. Clip video in place instead of
    // shrinking the video viewport as its top moves offscreen.
    internal static double ClippedTop(FrameworkElement view)
    {
        if (Window.GetWindow(view) is not { } window) return view.ActualHeight;
        double top = Math.Max(0, window.TranslatePoint(default, view).Y);
        foreach (var name in new[] { "Header", "Offline" })
            if (window.FindName(name) is FrameworkElement { IsVisible: true } edge)
                top = Math.Max(top, edge.TranslatePoint(new Point(0, edge.ActualHeight), view).Y);
        return top;
    }

    private void Arrange(object? sender, EventArgs e)
    {
        if (!view.IsVisible || parent == MessageOnly || PresentationSource.FromVisual(view) is not HwndSource source
            || source.RootVisual is not Visual root || source.Handle != parent || !root.IsAncestorOf(view))
        {
            Hide();
            return;
        }
        var origin = view.TransformToAncestor(root).Transform(default);
        var dpi = VisualTreeHelper.GetDpi(view);
        int x = (int)Math.Round(origin.X * dpi.DpiScaleX), y = (int)Math.Round(origin.Y * dpi.DpiScaleY);
        int width = (int)Math.Round(view.ActualWidth * dpi.DpiScaleX);
        int height = (int)Math.Round(view.ActualHeight * dpi.DpiScaleY);
        int clip = Math.Max(-y, (int)Math.Ceiling(ClippedTop(view) * dpi.DpiScaleY));
        if (width <= 0 || height <= clip) { Hide(); return; }
        int radius = view is PlayerView { IsFullScreen: false, IsMini: false } ? (int)Math.Round(12 * dpi.DpiScaleX) : 0;
        var bounds = (x, y, width, height, clip, radius);
        if (bounds == previous) return;

        nint region = radius == 0 ? 0 : CreateRoundRectRgn(0, 0, width + 1, height + 1, radius * 2, radius * 2);
        if (clip != 0)
        {
            nint visible = CreateRectRgn(0, clip, width, height);
            if (region == 0) region = visible;
            else
            {
                CombineRgn(region, region, visible, 1); // RGN_AND
                DeleteObject(visible);
            }
        }
        if (SetWindowRgn(Handle, region, true) == 0)
        {
            if (region != 0) DeleteObject(region);
            return;
        }
        // Do not cache failed moves. Retry at the next layout pass.
        if (SetWindowPos(Handle, 0, x, y, width, height, 0x0050)) previous = bounds;
    }

    internal void Park() => Reparent(MessageOnly);

    internal void Detach()
    {
        PresentationSource.RemoveSourceChangedHandler(view, SourceChanged);
        view.LayoutUpdated -= Arrange;
        view.IsVisibleChanged -= VisibilityChanged;
        Reparent(MessageOnly);
    }

    public void Dispose()
    {
        Detach();
        DestroyWindow(Handle);
    }
}
