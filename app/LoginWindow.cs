using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using System.Windows;
using System.Windows.Threading;

namespace MonoTube;

internal sealed class LoginWindow : Window
{
    private readonly WebView2 browser = new();
    private readonly NavigationLog log = new(SessionStore.Current.NavigationDirectory);
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool checking;
    private bool closed;

    internal LoginWindow()
    {
        Title = "MonoTube · Вход в YouTube";
        Width = 960;
        Height = 720;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Content = browser;
        Loaded += Initialize;
        Closed += (_, _) =>
        {
            closed = true;
            timer.Stop();
            browser.Dispose();
        };
    }

    private async void Initialize(object sender, RoutedEventArgs args)
    {
        try
        {
            var profile = SessionStore.Current.Profile;
            var env = await CoreWebView2Environment.CreateAsync(null, profile);
            if (closed) return;
            if (!StringComparer.OrdinalIgnoreCase.Equals(System.IO.Path.GetFullPath(profile),
                    System.IO.Path.TrimEndingDirectorySeparator(env.UserDataFolder)))
                throw new InvalidOperationException();
            await ConfigureAsync(browser, env, this);
            if (closed) return;
            timer.Tick += CheckLogin;
            browser.CoreWebView2.Navigate("https://www.youtube.com/signin");
            timer.Start();
        }
        catch
        {
            if (!closed) Fail("Не удалось открыть отдельный профиль WebView2.");
        }
    }

    internal static bool ApprovedHost(Uri url) => url.Scheme == "https" && url.IsDefaultPort &&
        url.UserInfo.Length == 0 &&
        (url.IdnHost is "youtube.com" or "www.youtube.com" or "accounts.google.com"
            or "consent.google.com" or "consent.youtube.com" or "myaccount.google.com"
            or "accounts.youtube.com" or "www.google.com" or "accounts.google.com.ua");

    internal static bool Allowed(string? target, bool popup) =>
        (popup && target is "" or "about:blank") ||
        (Uri.TryCreate(target, UriKind.Absolute, out var url) && ApprovedHost(url));

    private async Task ConfigureAsync(WebView2 control, CoreWebView2Environment env, Window owner)
    {
        var options = env.CreateCoreWebView2ControllerOptions();
        options.IsInPrivateModeEnabled = true;
        await control.EnsureCoreWebView2Async(env, options);
        if (closed || !owner.IsVisible) return;
        var view = control.CoreWebView2;
        view.Settings.IsGeneralAutofillEnabled = false;
        view.Settings.IsPasswordAutosaveEnabled = false;
        view.Settings.IsWebMessageEnabled = false;
        view.Settings.AreDevToolsEnabled = false;
        view.Settings.AreHostObjectsAllowed = false;
        view.DownloadStarting += (_, e) => e.Cancel = true;
        var main = log.Track();
        var frames = log.Track(frame: true);
        view.NavigationStarting += (_, e) =>
        {
            if (!Allowed(e.Uri, owner != this)) e.Cancel = true;
            main.Start(e.NavigationId, e.Uri, e.IsRedirected, e.Cancel);
        };
        view.NavigationCompleted += main.Completed;
        view.FrameNavigationStarting += (_, e) =>
            frames.Start(e.NavigationId, e.Uri, e.IsRedirected, e.Cancel);
        view.FrameNavigationCompleted += frames.Completed;
        view.ProcessFailed += (_, e) => log.ProcessFailure(view.Source, (int)e.ProcessFailedKind);
        view.NewWindowRequested += (_, e) => OpenPopup(env, owner, e);
        if (owner != this)
            view.WindowCloseRequested += (_, _) => owner.Dispatcher.InvokeAsync(owner.Close);
    }

    private async void OpenPopup(CoreWebView2Environment env, Window owner,
        CoreWebView2NewWindowRequestedEventArgs e)
    {
        string target = e.Uri;
        e.Handled = true;
        if (closed || !Allowed(target, popup: true))
        {
            log.Popup(target, -2);
            return;
        }

        using var deferral = e.GetDeferral();
        Window? popup = null;
        try
        {
            await Dispatcher.Yield();
            if (closed || !owner.IsVisible) return;
            var child = new WebView2();
            popup = new Window
            {
                Owner = owner, Content = child, Title = Title,
                Width = 720, Height = 680, WindowStartupLocation = WindowStartupLocation.CenterOwner
            };
            popup.Closed += (_, _) => child.Dispose();
            popup.Show();
            await ConfigureAsync(child, env, popup);
            if (closed || !popup.IsVisible) return;
            // Let WebView2 keep the opener, request body and redirect chain intact.
            e.NewWindow = child.CoreWebView2;
            log.Popup(target, 0);
        }
        catch
        {
            if (popup?.IsVisible == true) popup.Close();
            log.Popup(target, -3);
        }
    }

    private async void CheckLogin(object? sender, EventArgs e)
    {
        if (checking || closed) return;
        checking = true;
        try
        {
            var cookies = await browser.CoreWebView2.CookieManager.GetCookiesAsync("https://www.youtube.com/");
            if (closed) return;
            var items = cookies.Select(c => new SessionCookie(c.Name, c.Value, c.Domain, c.Path,
                c.IsSecure, c.IsSession ? 0 : new DateTimeOffset(c.Expires).ToUnixTimeSeconds())).ToArray();
            if (!SessionStore.SignedIn(items)) return;
            SessionStore.Current.Save(items);
            DialogResult = true;
        }
        catch
        {
            if (!closed) Fail("Не удалось сохранить сеанс YouTube в Windows.");
        }
        finally { checking = false; }
    }

    private void Fail(string message)
    {
        timer.Stop();
        MessageBox.Show(this, message, "MonoTube");
        DialogResult = false;
    }
}
