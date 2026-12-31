using Microsoft.Web.WebView2.Core;
using System.Windows;

namespace MonoTube;

public partial class App : Application
{
    private Mutex? singleInstance;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        CrashLog.Install(this);
        EventManager.RegisterClassHandler(typeof(System.Windows.Controls.ContextMenu),
            System.Windows.Controls.ContextMenu.OpenedEvent, new RoutedEventHandler(Theme.GrowMenu));
        try
        {
            if (Native.monotube_abi() != 1 || Native.mpv_client_api_version() >> 16 != 2
                || string.IsNullOrEmpty(CoreWebView2Environment.GetAvailableBrowserVersionString()))
                throw new InvalidOperationException();
            if (e.Args.Contains("--self-test"))
            {
                SessionStore.Test();
                LoginTests.Run();
                TrackTests.Run();
                FeedTests.Run();
                Shutdown(0);
                return;
            }
            if (e.Args.Contains("--probe") || e.Args.Contains("--playback"))
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                Shutdown(await IntegrationProbe.RunAsync(e.Args.Contains("--playback")));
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
