using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;

namespace MonoTube;

internal sealed partial class PlayerEngine : IDisposable
{
    private const string Dll = "libmpv-2";
    private const int Flag = 3, Double = 5;
    [DllImport(Dll)] private static extern nint mpv_create();
    [DllImport(Dll)] private static extern int mpv_initialize(nint handle);
    [DllImport(Dll)] private static extern int mpv_set_option_string(nint handle, string name, string value);
    [DllImport(Dll)] private static extern int mpv_command_async(nint handle, ulong id,
        [MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.LPStr)] string?[] args);
    [DllImport(Dll)] private static extern int mpv_observe_property(nint handle, ulong id, string name, int format);
    [DllImport(Dll)] private static extern nint mpv_wait_event(nint handle, double timeout);
    [DllImport(Dll)] private static extern void mpv_terminate_destroy(nint handle);
    [DllImport(Dll)] private static extern int mpv_request_log_messages(nint handle, string level);
    private readonly nint handle;
    internal bool HasPosition { get; private set; }

    // Only fixed event names and numeric fields cross the log boundary.
    internal static void Log(string stage, double value)
    {
        try
        {
            var dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MonoTube-v2", "logs");
            System.IO.Directory.CreateDirectory(dir);
            string file = System.IO.Path.Combine(dir, "mpv.log");
            if (System.IO.File.Exists(file) && new System.IO.FileInfo(file).Length > 1048576)
                System.IO.File.Move(file, file + ".old", true);
            System.IO.File.AppendAllText(file, $"{DateTime.UtcNow:O} {stage} {Number(value)}{Environment.NewLine}");
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException) { }
    }
    private readonly PlayerHost host;
    private bool disposed;
    internal double Position { get; private set; }
    internal double Duration { get; private set; }
    internal double Buffered { get; private set; }
    internal bool Buffering { get; private set; } = true;
    internal bool CheckAudio { get; private set; }
    internal double? AudioTime { get; private set; }
    internal bool Loaded { get; private set; }
    internal bool Ended { get; private set; }

    internal PlayerEngine(FrameworkElement target, PlayerResolver.Media media, double start, double speed, double volume, bool paused)
    {
        host = new PlayerHost(target);
        handle = mpv_create();
        if (handle == 0) { host.Dispose(); throw new InvalidOperationException(); }
        try
        {
            void Option(string name, string value) => Check(mpv_set_option_string(handle, name, value));
            foreach (var option in new[] { "config", "terminal", "load-scripts", "ytdl", "osc", "sub-auto", "audio-file-auto" })
                Option(option, "no");
            Option("wid", host.Handle.ToString(CultureInfo.InvariantCulture));
            Option("vo", "gpu");
            Option("gpu-api", "d3d11");
            Option("gpu-context", "d3d11");
            Option("d3d11-sync-interval", "0");
            Option("hwdec", "auto-safe");
            Option("cache", "yes");
            Option("cache-secs", "20");
            Option("demuxer-max-bytes", "128MiB");
            Option("demuxer-max-back-bytes", "64MiB");
            Option("tls-verify", "yes");
            Option("network-timeout", "8");
            // Bound each HTTP range so separate video and audio streams can fill
            // the cache in bursts. This libmpv build uses curl for HTTPS.
            if (PlayerResolver.Trusted(media.Video, ".googlevideo.com"))
                Option("curl-max-request-size", "4194304");
            Option("cache-pause-initial", "no");
            Option("osd-level", "0");
            Option("title", "MonoTube");

            Option("demuxer-seekable-cache", "no");
            Check(mpv_initialize(handle));
            Check(mpv_request_log_messages(handle, "warn"));
            Log("open", start);
            Check(mpv_observe_property(handle, 1, "time-pos", Double));
            Check(mpv_observe_property(handle, 2, "duration", Double));
            Check(mpv_observe_property(handle, 3, "demuxer-cache-time", Double));
            Check(mpv_observe_property(handle, 4, "paused-for-cache", Flag));
            Check(mpv_observe_property(handle, 5, "audio-pts", Double));
            Load(media, start, speed, volume, paused);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private ulong stopping;
    private Action? pendingLoad;

    internal void StopFile()
    {
        // Keep pumping WPF messages during video output teardown. Ignore the old
        // file's events until libmpv acknowledges the most recent stop.
        pendingLoad = null;
        stopping = ++nextCommand;
        if (mpv_command_async(handle, stopping, ["stop", null]) < 0) stopping = 0;
        completion.Clear();
        HasPosition = Loaded = Ended = false;
        Buffering = true;
        Position = Duration = Buffered = 0;
        AudioTime = null;
    }

    internal void Load(PlayerResolver.Media media, double start, double speed, double volume, bool paused)
    {
        if (stopping != 0)
        {
            pendingLoad = () => Load(media, start, speed, volume, paused);
            return;
        }
        void Set(string name, string value) => Check(mpv_command_async(handle, 1, ["set", name, value, null]));
        Set("speed", Number(speed));
        Set("volume", Number(volume));
        Set("pause", paused ? "yes" : "no");
        Set("options/start", start > 0 ? Number(start) : "none");
        Set("options/audio-files", media.Audio ?? "");
        CheckAudio = media.Audio != null;
        Check(mpv_command_async(handle, 1, ["loadfile", media.Video, "replace", null]));
    }

    private static void Check(int code)
    {
        if (code < 0) throw new InvalidOperationException();
    }

    internal static string Number(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    private ulong nextCommand = 10;
    private readonly Dictionary<ulong, Action<bool>> completion = [];
    internal void AddTrack(string command, string path, Action<bool> done)
    {
        ulong id = ++nextCommand;
        if (disposed || mpv_command_async(handle, id, [command, path, "select", null]) < 0) { done(false); return; }
        completion[id] = done;
    }

    internal void Command(params string[] args)
    {
        if (!disposed) mpv_command_async(handle, 0, [.. args, null]);
    }

    // mpv_event and mpv_event_property use the x64 ABI. Read their data before the next wait.
    internal bool Poll()
    {
        if (disposed) return false;
        while (true)
        {
            var ev = mpv_wait_event(handle, 0);
            int type = Marshal.ReadInt32(ev);
            if (stopping != 0 && type > 1)
            {
                if (type == 5 && (ulong)Marshal.ReadInt64(ev, 8) == stopping)
                {
                    stopping = 0;
                    var load = pendingLoad;
                    pendingLoad = null;
                    try { load?.Invoke(); }
                    catch (InvalidOperationException) { return false; }
                }
                continue;
            }
            var data = Marshal.ReadIntPtr(ev, 16);
            switch (type)
            {
                case 0: return true;
                case 1: return false;
                case 2:
                    // mpv_event_log_message contains three pointers, then log_level.
                    var message = Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(data, 16)) ?? "";
                    string category = message.Contains("403") ? "http-forbidden" :
                        message.Contains("429") ? "http-throttled" :
                        message.Contains("timed out", StringComparison.OrdinalIgnoreCase) ? "network-timeout" :
                        message.Contains("audio", StringComparison.OrdinalIgnoreCase) ? "audio-warning" :
                        message.Contains("seek", StringComparison.OrdinalIgnoreCase) ? "seek-warning" : "libmpv-level";
                    Log(category, Marshal.ReadInt32(data, 24));
                    break;
                case 5 when Marshal.ReadInt64(ev, 8) == 1 && Marshal.ReadInt32(ev, 4) < 0: return false;
                case 5:
                    if (completion.Remove((ulong)Marshal.ReadInt64(ev, 8), out var done)) done(Marshal.ReadInt32(ev, 4) >= 0);
                    break;
                case 7 when Marshal.ReadInt32(data) == 2: break; // stop during replacement
                case 7:
                    Log("end-reason", Marshal.ReadInt32(data));
                    Log("end-error", Marshal.ReadInt32(data, 4));
                    if (Marshal.ReadInt32(data) != 0) return false;
                    Ended = true;
                    return true;
                case 8: Loaded = true; break;
                case 21: Buffering = false; break;
                case 22:
                    var format = Marshal.ReadInt32(data, 8);
                    var value = Marshal.ReadIntPtr(data, 16);
                    if (format == Flag && Loaded) Buffering = Marshal.ReadInt32(value) != 0;
                    if (Marshal.ReadInt64(ev, 8) == 5)
                    {
                        AudioTime = format == Double ? BitConverter.Int64BitsToDouble(Marshal.ReadInt64(value)) : null;
                        break;
                    }
                    if (format != Double) break;
                    double number = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(value));
                    if (!double.IsFinite(number)) break;
                    switch (Marshal.ReadInt64(ev, 8))
                    {
                        case 1: HasPosition = true; Position = Math.Max(0, number); break;
                        case 2: Duration = number; break;
                        case 3: Buffered = number; break;
                    }
                    break;
            }
        }
    }

    internal void Park() => host.Park();

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        host.Detach();
        // mpv owns a child HWND on its own thread. Never block the dispatcher while
        // it tears down the video output, and retain its parent until it finishes.
        _ = Task.Run(() =>
        {
            mpv_terminate_destroy(handle);
            host.Dispatcher.BeginInvoke(host.Dispose);
        });
    }
}
