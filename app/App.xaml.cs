using Microsoft.Web.WebView2.Core;
using System.Windows;

namespace MonoTube;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            if (Native.monotube_abi() != 1 || Native.mpv_client_api_version() >> 16 != 2
                || string.IsNullOrEmpty(CoreWebView2Environment.GetAvailableBrowserVersionString()))
                throw new InvalidOperationException();
        }
        catch
        {
            Shutdown(1);
            return;
        }
        Shutdown(0);
    }
}
