using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace MonoTube;

internal sealed partial class PlayerEngine
{
    // libmpv x64 mpv_node is an eight-byte union followed by the format and padding.
    [StructLayout(LayoutKind.Sequential)]
    private struct Node { public nint Data; public int Format; }
    [DllImport(Dll)] private static extern int mpv_command_ret(nint client,
        [MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.LPStr)] string?[] args, out Node result);
    [DllImport(Dll)] private static extern void mpv_free_node_contents(ref Node result);
    [DllImport(Dll)] private static extern int mpv_get_property(nint client, string name, int format, out long value);
    private readonly object frameLock = new();

    internal (Color[]? Edges, long Drops) SampleEdges()
    {
        lock (frameLock)
        {
            if (disposed || mpv_command_ret(handle, ["screenshot-raw", "video", null], out var map) < 0)
                return default;
            try
            {
                if (map.Format != 8 || map.Data == 0) return default;
                int count = Marshal.ReadInt32(map.Data);
                var values = Marshal.ReadIntPtr(map.Data, 8);
                var keys = Marshal.ReadIntPtr(map.Data, 16);
                nint Field(string key, int format)
                {
                    for (int i = 0; i < count; i++)
                        if (Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(keys, i * 8)) == key)
                        {
                            var node = Marshal.PtrToStructure<Node>(values + i * 16);
                            if (node.Format == format) return node.Data;
                        }
                    return 0;
                }
                int w = (int)Field("w", 4), h = (int)Field("h", 4), stride = (int)Field("stride", 4);
                nint data = Field("data", 9);
                string? format = Marshal.PtrToStringUTF8(Field("format", 1));
                if (data == 0 || format is not ("bgr0" or "bgra" or "rgb0" or "rgba") ||
                    w is < 1 or > 32768 || h is < 1 or > 32768 || stride < w * 4 ||
                    (long)stride * h > Math.Min(int.MaxValue, Marshal.ReadInt64(data, 8))) return default;
                var pixels = Marshal.ReadIntPtr(data);
                // Downsample only the outer two rows/columns of a 48x28 thumbnail.
                Color Edge(bool vertical, bool far)
                {
                    int r = 0, g = 0, b = 0, n = vertical ? 28 : 48;
                    for (int i = 0; i < n; i++)
                    for (int k = 0; k < 2; k++)
                    {
                        int x = (2 * (vertical ? far ? 47-k : k : i) + 1) * w / 96;
                        int y = (2 * (vertical ? i : far ? 27-k : k) + 1) * h / 56;
                        int pixel = Marshal.ReadInt32(pixels, y * stride + x * 4);
                        b += pixel & 255; g += (pixel >> 8) & 255; r += (pixel >> 16) & 255;
                    }
                    if (format[0] == 'r') (r,b) = (b,r);
                    byte Mean(int sum) => (byte)Math.Min(255, sum * .75 / n);
                    return Color.FromRgb(Mean(r), Mean(g), Mean(b));
                }
                mpv_get_property(handle, "frame-drop-count", 4, out long drops);
                return ([Edge(true,false), Edge(true,true), Edge(false,false), Edge(false,true)], drops);
            }
            finally { mpv_free_node_contents(ref map); }
        }
    }
}

internal sealed partial class PlayerView
{
    private bool ambient, sampling;
    private long nextSample, lastDrops = -1;
    private int sampleInterval = 250;
    private readonly List<Grid> lights = [];
    private readonly List<GradientStop> colors = [];

    private void AmbientLayers()
    {
        foreach (var layer in lights) (layer.Parent as Panel)?.Children.Remove(layer);
        lights.Clear();
        colors.Clear();
        if (!ambient || disposed || mini || fullscreen || !IsLoaded ||
            Parent is not Grid { Parent: Grid surround } || Window.GetWindow(this) is not AccountWindow window) return;
        void Layer(Grid host, bool outer)
        {
            var layer = new Grid { IsHitTestVisible = false, Opacity = outer ? .24 : .62,
                Margin = new Thickness(outer ? 0 : -72) };
            foreach (var center in new Point[] { new(0,.5), new(1,.5), new(.5,0), new(.5,1) })
            {
                bool side = center.X != .5;
                var origin = outer ? center : new Point(1 - center.X, 1 - center.Y);
                var brush = new RadialGradientBrush { Center = origin, GradientOrigin = origin,
                    RadiusX = side ? 1 : .58, RadiusY = side ? .58 : 1 };
                var stop = new GradientStop(Colors.Transparent, 0);
                colors.Add(stop);
                brush.GradientStops.Add(stop);
                brush.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
                var strip = new Border { Background = brush };
                if (side)
                {
                    strip.Width = 72;
                    strip.HorizontalAlignment = center.X == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right;
                }
                else
                {
                    strip.Height = 72;
                    strip.VerticalAlignment = center.Y == 0 ? VerticalAlignment.Top : VerticalAlignment.Bottom;
                }
                layer.Children.Add(strip);
            }
            if (outer) host.Children.Add(layer);
            else host.Children.Insert(0, layer);
            lights.Add(layer);
        }
        Layer(surround, false);
        Layer(window.Root, true);
        nextSample = 0;
    }

    private void ToggleAmbient()
    {
        ambient = !ambient;
        Ambient.Background = ambient ? Brushes.White : Brushes.Transparent;
        Ambient.Foreground = ambient ? Brushes.Black : Brushes.White;
        Ambient.ToolTip = ambient ? "Выключить подсветку" : "Включить подсветку";
        AmbientLayers();
    }

    private async void SampleAmbient(PlayerEngine current)
    {
        if (colors.Count == 0 || sampling || Environment.TickCount64 < nextSample || paused && nextSample != 0) return;
        sampling = true;
        nextSample = Environment.TickCount64 + sampleInterval;
        try
        {
            var (edges, drops) = await Task.Run(current.SampleEdges);
            if (engine != current || edges == null) return;
            if (lastDrops >= 0 && drops > lastDrops) sampleInterval = Math.Min(1000, sampleInterval * 2);
            lastDrops = drops;
            for (int i = 0; i < colors.Count; i++)
            {
                var stop = colors[i];
                var from = stop.Color;
                stop.Color = edges[i % 4];
                stop.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(from, edges[i % 4],
                    Theme.Motion(sampleInterval + 80)) { FillBehavior = FillBehavior.Stop });
            }
        }
        finally { sampling = false; }
    }
}
