using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace MonoTube;

internal static class ResolverWorker
{
    private static readonly SemaphoreSlim Gate = new(1);
    private static Process? process;

    private static Process Start()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "resolver");
        var info = new ProcessStartInfo(Path.Combine(folder, "python.exe"))
        {
            WorkingDirectory = folder, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
            ArgumentList = { "-B", "-X", "utf8", "resolver.py" }
        };
        var worker = Process.Start(info)!;
        worker.BeginErrorReadLine();
        return worker;
    }

    public static async Task<(int Code, string Output, string Error)?> Run(ICollection<string> args, CancellationToken token)
    {
        await Gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(60));
            process ??= Start();
            await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(args).AsMemory(), timeout.Token);
            var response = await process.StandardOutput.ReadLineAsync(timeout.Token);
            using var doc = JsonDocument.Parse(response ?? throw new EndOfStreamException());
            var row = doc.RootElement;
            return (row[0].GetInt32(), row[1].GetString()!.Trim(), row[2].GetString()!.ToLowerInvariant());
        }
        catch (Exception error)
        {
            Stop();
            token.ThrowIfCancellationRequested();
            return error is OperationCanceledException ? (20, "", "") : null;
        }
        finally { Gate.Release(); }
    }

    private static void Stop()
    {
        if (process == null) return;
        try { if (!process.HasExited) process.Kill(true); }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        process.Dispose();
        process = null;
    }

    internal static async Task Warm()
    {
        await Run(new[] { "--version" }, CancellationToken.None);
    }
}
