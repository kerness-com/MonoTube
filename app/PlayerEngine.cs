using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace MonoTube;

// One libmpv lifetime per source. Only the worker calls render APIs after initialization.
// WPF receives pixels, so overlays, clipping and reparenting never cross an HWND boundary.
internal sealed class PlayerEngine : IDisposable
{
    private const string Dll = "libmpv-2";
    private const int Flag = 3, Double = 5;
    [StructLayout(LayoutKind.Sequential)]
    private readonly struct Param(int type, nint value)
    {
        public readonly int Type = type;
        public readonly nint Data = value;
    }
    private delegate void Wakeup(nint data);
    [DllImport(Dll)] private static extern nint mpv_create();
    [DllImport(Dll)] private static extern int mpv_initialize(nint handle);
    [DllImport(Dll)] private static extern int mpv_set_option_string(nint handle, string name, string value);
    [DllImport(Dll)] private static extern int mpv_command_async(nint handle, ulong id,
        [MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.LPStr)] string?[] args);
    [DllImport(Dll)] private static extern int mpv_observe_property(nint handle, ulong id, string name, int format);
    [DllImport(Dll)] private static extern nint mpv_wait_event(nint handle, double timeout);
    [DllImport(Dll)] private static extern void mpv_terminate_destroy(nint handle);
    [DllImport(Dll)] private static extern int mpv_render_context_create(out nint context, nint handle, Param[] args);
    [DllImport(Dll)] private static extern void mpv_render_context_set_update_callback(nint context, Wakeup? cb, nint data);
    [DllImport(Dll)] private static extern ulong mpv_render_context_update(nint context);
    [DllImport(Dll)] private static extern int mpv_render_context_render(nint context, Param[] args);
    [DllImport(Dll)] private static extern void mpv_render_context_free(nint context);

    private readonly nint handle, context;
    private readonly AutoResetEvent frame = new(false);
    private readonly Wakeup wakeup;
    private readonly Image target;
    private readonly object bufferLock = new();
    private volatile bool disposed, renderError;
    private volatile int targetWidth = 1280;
    private int width, height, queued;
    private nint buffer;
    internal double Position { get; private set; }
    internal double Duration { get; private set; }
    internal double Buffered { get; private set; }
    internal bool Buffering { get; private set; } = true;
    internal bool Loaded { get; private set; }
    internal bool Ended { get; private set; }

    internal PlayerEngine(Image target, PlayerResolver.Media media, double start, double speed, double volume, bool paused)
    {
        this.target = target;
        wakeup = _ => frame.Set();
        handle = mpv_create();
        if (handle == 0) throw new InvalidOperationException();
        try
        {
            void Option(string name, string value) => Check(mpv_set_option_string(handle, name, value));
            foreach (var option in new[] { "config", "terminal", "load-scripts", "ytdl", "osc", "sub-auto", "audio-file-auto" })
                Option(option, "no");
            Option("vo", "libmpv");
            Option("tls-verify", "yes");
            Option("network-timeout", "20");
            Option("osd-level", "0");
            Option("title", "MonoTube");
            Option("sws-fast", "yes");
            Option("speed", Number(speed));
            Option("volume", Number(volume));
            Option("pause", paused ? "yes" : "no");
            if (start > 0) Option("start", Number(start));
            if (media.Audio != null) Option("audio-files", media.Audio);
            Check(mpv_initialize(handle));
            var api = Marshal.StringToHGlobalAnsi("sw");
            try { Check(mpv_render_context_create(out context, handle, [new(1, api), default])); }
            finally { Marshal.FreeHGlobal(api); }
            Check(mpv_observe_property(handle, 1, "time-pos", Double));
            Check(mpv_observe_property(handle, 2, "duration", Double));
            Check(mpv_observe_property(handle, 3, "demuxer-cache-time", Double));
            Check(mpv_observe_property(handle, 4, "paused-for-cache", Flag));
            Resize(((FrameworkElement)target.Parent).ActualWidth);
            mpv_render_context_set_update_callback(context, wakeup, 0);
            Check(mpv_command_async(handle, 1, ["loadfile", media.Video, null]));
            new Thread(Render) { IsBackground = true, Name = "MonoTube video" }.Start();
        }
        catch
        {
            Release();
            throw;
        }
    }

    private static void Check(int code)
    {
        if (code < 0) throw new InvalidOperationException();
    }

    internal static string Number(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    internal void Command(params string[] args)
    {
        if (!disposed) mpv_command_async(handle, 0, [.. args, null]);
    }

    // mpv_event and mpv_event_property use the x64 ABI. Read their data before the next wait.
    internal bool Poll()
    {
        if (disposed || renderError) return false;
        while (true)
        {
            var ev = mpv_wait_event(handle, 0);
            var data = Marshal.ReadIntPtr(ev, 16);
            switch (Marshal.ReadInt32(ev))
            {
                case 0: return true;
                case 1: return false;
                case 5 when Marshal.ReadInt64(ev, 8) == 1 && Marshal.ReadInt32(ev, 4) < 0: return false;
                case 7:
                    if (Marshal.ReadInt32(data) != 0) return false;
                    Ended = true;
                    return true;
                case 8: Loaded = true; break;
                case 21: Buffering = false; break;
                case 22:
                    var format = Marshal.ReadInt32(data, 8);
                    var value = Marshal.ReadIntPtr(data, 16);
                    if (format == Flag && Loaded) Buffering = Marshal.ReadInt32(value) != 0;
                    if (format != Double) break;
                    double number = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(value));
                    if (!double.IsFinite(number)) break;
                    switch (Marshal.ReadInt64(ev, 8))
                    {
                        case 1: Position = Math.Max(0, number); break;
                        case 2: Duration = number; break;
                        case 3: Buffered = number; break;
                    }
                    break;
            }
        }
    }

    internal void Resize(double width)
    {
        if (disposed) return;
        double pixels = width * VisualTreeHelper.GetDpi(target).DpiScaleX;
        targetWidth = pixels <= 0 ? 1280 : Math.Clamp((int)Math.Ceiling(pixels / 64) * 64, 320, 3840);
        frame.Set();
    }

    private void Render()
    {
        var format = Marshal.StringToHGlobalAnsi("bgr0");
        var size = Marshal.AllocHGlobal(16);
        nint back = 0;
        int backWidth = 0;
        try
        {
            while (true)
            {
                frame.WaitOne();
                if (disposed) break;
                int nextWidth = targetWidth;
                if ((mpv_render_context_update(context) & 1) == 0 && nextWidth == width) continue;
                int nextHeight = nextWidth * 9 / 16;
                if (nextWidth != backWidth)
                {
                    Marshal.FreeHGlobal(back);
                    back = 0;
                    back = Marshal.AllocHGlobal(nextWidth * nextHeight * 4);
                    backWidth = nextWidth;
                }
                Marshal.WriteInt32(size, nextWidth);
                Marshal.WriteInt32(size, 4, nextHeight);
                Marshal.WriteInt64(size, 8, nextWidth * 4);
                // mpv waits for presentation time. Keep the previous image readable during that wait.
                Check(mpv_render_context_render(context,
                    [new(17, size), new(18, format), new(19, size + 8), new(20, back), default]));
                lock (bufferLock)
                {
                    (buffer, back) = (back, buffer);
                    (width, backWidth) = (backWidth, width);
                    height = nextHeight;
                }
                if (Interlocked.Exchange(ref queued, 1) == 0)
                    target.Dispatcher.BeginInvoke(DispatcherPriority.Render, Present);
            }
        }
        catch { renderError = true; }
        finally
        {
            Marshal.FreeHGlobal(size);
            Marshal.FreeHGlobal(format);
            Marshal.FreeHGlobal(back);
            // Do not release the mpv handle while the UI may still poll it after a render error.
            while (!disposed) frame.WaitOne();
            lock (bufferLock) Marshal.FreeHGlobal(buffer);
            Release();
        }
    }

    private void Present()
    {
        Interlocked.Exchange(ref queued, 0);
        if (disposed) return;
        lock (bufferLock)
        {
            if (target.Source is not WriteableBitmap bitmap || bitmap.PixelWidth != width)
            {
                bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgr32, null);
                target.Source = bitmap;
            }
            bitmap.WritePixels(new Int32Rect(0, 0, width, height), buffer, width * height * 4, width * 4);
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        Command("stop");
        lock (frame)
        {
            disposed = true;
            frame.Set();
        }
    }

    private void Release()
    {
        if (context != 0)
        {
            mpv_render_context_set_update_callback(context, null, 0);
            mpv_render_context_free(context);
        }
        mpv_terminate_destroy(handle);
        GC.KeepAlive(wakeup);
        lock (frame) frame.Dispose();
    }
}
