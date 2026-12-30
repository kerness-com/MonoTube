using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using System.Windows;
using System.Windows.Threading;

namespace MonoTube;

internal sealed class LoginWindow : Window
{
    private readonly WebView2 browser = new();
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
            var options = env.CreateCoreWebView2ControllerOptions();
            options.IsInPrivateModeEnabled = true;
            await browser.EnsureCoreWebView2Async(env, options);
            if (closed) return;
            var view = browser.CoreWebView2;
            view.Settings.IsGeneralAutofillEnabled = false;
            view.Settings.IsPasswordAutosaveEnabled = false;
            view.Settings.IsWebMessageEnabled = false;
            view.Settings.AreDevToolsEnabled = false;
            view.Settings.AreHostObjectsAllowed = false;
            view.NewWindowRequested += (_, e) => e.Handled = true;
            view.DownloadStarting += (_, e) => e.Cancel = true;
            view.NavigationStarting += (_, e) =>
            {
                e.Cancel = !Uri.TryCreate(e.Uri, UriKind.Absolute, out var url)
                    || !ApprovedHost(url);
            };
            timer.Tick += CheckLogin;
            view.Navigate("https://www.youtube.com/signin");
            timer.Start();
        }
        catch
        {
            if (!closed) Fail("Не удалось открыть отдельный профиль WebView2.");
        }
    }

    internal static bool ApprovedHost(Uri url) => url.Scheme == "https" && url.IsDefaultPort &&
        (url.IdnHost is "youtube.com" or "www.youtube.com" or "accounts.google.com"
            or "consent.google.com" or "consent.youtube.com" or "myaccount.google.com"
            or "accounts.youtube.com" or "www.google.com");

    private async void CheckLogin(object? sender, EventArgs e)
    {
        if (checking || closed || browser.Source?.Host is not ("www.youtube.com" or "youtube.com")) return;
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
