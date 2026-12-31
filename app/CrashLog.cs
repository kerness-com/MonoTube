using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace MonoTube;

internal static class CrashLog
{
    private static readonly object Gate = new();
    private static readonly string DirectoryPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MonoTube-v2", "logs");

    internal static string Write(string area, Exception error)
    {
        try
        {
            Directory.CreateDirectory(DirectoryPath);
            var path = Path.Combine(DirectoryPath, "crash.log");
            var line = $"{DateTime.Now:O}\t{area}\t{error.GetType().FullName}\t{error.Message}\t{error.StackTrace}";
            lock (Gate) File.AppendAllLines(path, [line]);
            return path;
        }
        catch { return ""; }
    }

    internal static void Install(Application app)
    {
        app.DispatcherUnhandledException += (_, args) =>
        {
            Write("dispatcher", args.Exception);
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception error) Write("process", error);
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Write("task", args.Exception);
            args.SetObserved();
        };
    }
}
