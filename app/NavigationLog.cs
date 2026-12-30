using Microsoft.Web.WebView2.Core;
using System.IO;

namespace MonoTube;

internal sealed class NavigationLog
{
    private readonly string directory;
    private readonly HashSet<string> initialized = [];

    internal NavigationLog(string directory)
    {
        this.directory = directory;
        try
        {
            Directory.CreateDirectory(directory);
            foreach (string name in new[] { "start", "redirect", "complete", "popup", "frame-start",
                         "frame-redirect", "frame-complete", "process" })
                File.Delete(Path.Combine(directory, name + ".log"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static string Domain(string? target)
    {
        if (Uri.TryCreate(target, UriKind.Absolute, out var uri) &&
            uri.Scheme is "https" or "http" && uri.HostNameType == UriHostNameType.Dns)
        {
            string host = uri.IdnHost;
            if (host.Length is > 0 and <= 253 && host.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-'))
                return host;
        }
        return "-";
    }

    private void Write(string name, string domain, int code)
    {
        try
        {
            string path = Path.Combine(directory, name + ".log");
            string line = FormattableString.Invariant($"{domain} {code}\n");
            if (initialized.Add(name)) File.WriteAllText(path, line);
            else File.AppendAllText(path, line);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    internal void Popup(string? target, int code) => Write("popup", Domain(target), code);
    internal void ProcessFailure(string? target, int kind) => Write("process", Domain(target), kind);
    internal Trace Track(bool frame = false) => new(this, frame ? "frame-" : "");

    internal sealed class Trace(NavigationLog log, string prefix)
    {
        // A redirect keeps its navigation ID. Store only its latest host.
        private readonly Dictionary<ulong, string> pending = [];

        internal void Start(ulong id, string target, bool redirect, bool blocked)
        {
            string host = Domain(target);
            pending[id] = host;
            log.Write(prefix + (redirect ? "redirect" : "start"), host, blocked ? -1 : 0);
        }

        internal void Complete(ulong id, int code)
        {
            if (pending.Remove(id, out var host))
                log.Write(prefix + "complete", host, code);
        }

        internal void Completed(object? sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            int code = e.HttpStatusCode >= 400 ? e.HttpStatusCode :
                e.IsSuccess ? 0 : (int)e.WebErrorStatus;
            Complete(e.NavigationId, code);
        }
    }
}
