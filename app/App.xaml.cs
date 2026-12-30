using Microsoft.Web.WebView2.Core;
using System.Windows;

namespace MonoTube;

public partial class App : Application
{
    private Mutex? singleInstance;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            if (Native.monotube_abi() != 1 || Native.mpv_client_api_version() >> 16 != 2
                || string.IsNullOrEmpty(CoreWebView2Environment.GetAvailableBrowserVersionString()))
                throw new InvalidOperationException();
            if (e.Args.Contains("--self-test"))
            {
                SessionStore.Test();
                if (LoginWindow.ApprovedHost(new Uri("https://youtube.com.example.org")) ||
                    !LoginWindow.ApprovedHost(new Uri("https://accounts.google.com")))
                    throw new InvalidOperationException();
                Shutdown(0);
                return;
            }
            singleInstance = new Mutex(false, @"Local\MonoTube-v2", out bool first);
            if (!first) { Shutdown(0); return; }
            MainWindow = new AccountWindow();
            MainWindow.Show();
        }
        catch
        {
            Shutdown(1);
            return;
        }
    }
}
