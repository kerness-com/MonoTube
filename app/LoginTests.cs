using System.IO;

namespace MonoTube;

internal static class LoginTests
{
    internal static void Run()
    {
        foreach (var allowed in new[] { "https://www.youtube.com/signin", "https://accounts.google.com/",
            "https://accounts.google.com.ua/continue?next=test#step" })
            if (!LoginWindow.ApprovedHost(new Uri(allowed))) throw new InvalidOperationException();

        foreach (var denied in new[] { "https://youtube.com.example.org", "http://accounts.google.com.ua",
            "https://accounts.google.com.ua.example.org", "https://accounts.google.com.ua:8443/",
            "https://accounts.google.com.ua@example.org", "https://example.org@accounts.google.com.ua" })
            if (LoginWindow.ApprovedHost(new Uri(denied))) throw new InvalidOperationException();

        if (!LoginWindow.Allowed("about:blank", true) || LoginWindow.Allowed("about:blank", false)
            || !LoginWindow.Allowed("https://accounts.google.com.ua/", true)
            || LoginWindow.Allowed("https://example.org", true)
            || LoginWindow.Allowed("javascript:void(0)", true))
            throw new InvalidOperationException();

        var dir = Directory.CreateTempSubdirectory("MonoTube-navigation-test-");
        try
        {
            var log = new NavigationLog(dir.FullName);
            var trace = log.Track();
            trace.Start(1, "https://www.youtube.com/path?secret=abc", false, false);
            trace.Start(2, "https://other.example.org:8443/path?cookie=test", false, true);
            trace.Start(1, "https://accounts.google.com.ua/path?test=abc#secret", true, false);
            trace.Complete(2, 14);
            trace.Complete(1, 0);
            if (File.ReadAllLines(Path.Combine(dir.FullName, "start.log")) is not
                    ["www.youtube.com 0", "other.example.org -1"] ||
                File.ReadAllLines(Path.Combine(dir.FullName, "redirect.log")) is not
                    ["accounts.google.com.ua 0"] ||
                File.ReadAllLines(Path.Combine(dir.FullName, "complete.log")) is not
                    ["other.example.org 14", "accounts.google.com.ua 0"])
                throw new InvalidOperationException();
        }
        finally { dir.Delete(true); }
    }
}
