using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace MonoTube;

internal static class PlaybackProbe
{
    private const string Sample = "https://www.youtube.com/watch?v=jNQXAC9IVRw";

    // Codes describe stages only. Direct media URLs, tool output and cookies are private.
    internal static async Task<int> RunAsync(SessionCookie[] cookies)
    {
        var result = await ExtractAsync(Sample, ["--get-url", "-f", "best[ext=mp4]/best"], CancellationToken.None, cookies);
        if (result.Code != 0) return result.Code;
        if (!PlayerResolver.Trusted(result.Url, ".googlevideo.com")) return 25;
        return await Task.Run(() => Play(result.Url));
    }

    internal static async Task<(int Code, string Url)> ExtractAsync(string input, string[] args, CancellationToken token,
        SessionCookie[]? cookies = null)
    {
        var result = await ResolveAsync(input, args, token, null);
        if (result.Code == 22 && (cookies ??= SessionStore.Current.Load()).Length > 0)
        {
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "MonoTube-v2", Path.GetRandomFileName());
            try
            {
                using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                {
                    writer.WriteLine("# Netscape HTTP Cookie File");
                    foreach (var c in cookies.Where(c => c.Valid))
                        writer.WriteLine(string.Join("\t", c.Domain, c.Domain.StartsWith('.') ? "TRUE" : "FALSE",
                            c.Path, c.Secure ? "TRUE" : "FALSE", c.Expires, c.Name, c.Value));
                }
                result = await ResolveAsync(input, args, token, path);
            }
            finally { File.Delete(path); }
        }
        return result;
    }

    private static async Task<(int Code, string Url)> ResolveAsync(string input, string[] args, CancellationToken token, string? cookiePath)
    {
        token.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "yt-dlp", "yt-dlp.exe"))
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = AppContext.BaseDirectory
        };
        foreach (var arg in new[] { "--ignore-config", "--no-plugin-dirs", "--no-cookies-from-browser",
            "--no-playlist", "--cache-dir",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MonoTube", "yt-dlp-cache"), "--no-progress", "--no-warnings", "--socket-timeout", "15",
            "--retries", "0", "--js-runtimes", "deno:" + Path.Combine(AppContext.BaseDirectory, "deno.exe"),
            "--encoding", "utf-8" }.Concat(args))
            start.ArgumentList.Add(arg);
        if (cookiePath != null)
        {
            start.ArgumentList.Add("--cookies");
            start.ArgumentList.Add(cookiePath);
        }
        start.ArgumentList.Add(input);
        if (await ResolverWorker.Run(start.ArgumentList, token) is { } response)
        {
            if (response.Code == 20) return (20, "");
            if (response.Code == 0 && response.Output.Length > 0) return (0, response.Output);
            if (response.Error.Length > 0) return (FailureCode(response.Error), "");
        }
        // Use the bundled executable if the worker cannot start or loses its pipe.
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill(true);
            await process.WaitForExitAsync();
            token.ThrowIfCancellationRequested();
            return (20, "");
        }
        string error = (await errors).ToLowerInvariant();
        string url = (await output).Trim();
        return process.ExitCode == 0 ? (0, url) : (FailureCode(error), "");
    }

    private static int FailureCode(string error)
    {
        if (error.Contains("bot") || error.Contains("captcha") || error.Contains("403") || error.Contains("429")) return 21;
        if (error.Contains("sign in") || error.Contains("login required")) return 22;
        if (error.Contains("requested format")) return 23;
        return 24;
    }

    private static int Play(string url)
    {
        var handle = mpv_create();
        if (handle == 0) return 26;
        try
        {
            foreach (var (name, value) in new[] { ("config","no"), ("terminal","no"), ("load-scripts","no"),
                ("ytdl","no"), ("mute","yes"), ("title","MonoTube"), ("geometry","640x360"), ("tls-verify","yes") })
                if (mpv_set_option_string(handle, name, value) < 0) return 26;
            if (mpv_initialize(handle) < 0 || mpv_command(handle, ["loadfile", url, null]) < 0) return 26;
            var elapsed = Stopwatch.StartNew();
            bool started = false;
            while (elapsed.Elapsed < TimeSpan.FromSeconds(40))
            {
                int id = Marshal.ReadInt32(mpv_wait_event(handle, 0.1));
                if (id is 1 or 7) return 27;
                if (id == 21) started = true;
                if (started && mpv_get_property(handle, "time-pos", 5, out double position) >= 0
                    && position >= 3 && mpv_get_property(handle, "width", 4, out long width) >= 0 && width > 0)
                    return 0;
            }
            return 28;
        }
        finally { mpv_terminate_destroy(handle); }
    }

    private const string Mpv = "libmpv-2";
    [DllImport(Mpv)] private static extern nint mpv_create();
    [DllImport(Mpv)] private static extern int mpv_initialize(nint handle);
    [DllImport(Mpv)] private static extern int mpv_set_option_string(nint handle, string name, string value);
    [DllImport(Mpv)] private static extern int mpv_command(nint handle,
        [MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.LPStr)] string?[] args);
    [DllImport(Mpv)] private static extern nint mpv_wait_event(nint handle, double timeout);
    [DllImport(Mpv)] private static extern int mpv_get_property(nint handle, string name, int format, out double value);
    [DllImport(Mpv)] private static extern int mpv_get_property(nint handle, string name, int format, out long value);
    [DllImport(Mpv)] private static extern void mpv_terminate_destroy(nint handle);
}
