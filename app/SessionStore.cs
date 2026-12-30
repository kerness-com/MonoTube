using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace MonoTube;

internal sealed record SessionCookie(string Name, string Value, string Domain, string Path,
    bool Secure, long Expires)
{
    internal bool Valid => (Expires == 0 || Expires > DateTimeOffset.UtcNow.ToUnixTimeSeconds())
        && Domain is ".youtube.com" or "youtube.com" or "www.youtube.com"
        && Path == "/" && Value.Length > 0
        && !Name.Concat(Value).Any(c => char.IsControl(c) || c == ';');

    public override string ToString() => "[private]";
}

internal sealed class SessionStore(string root)
{
    internal static SessionStore Current { get; } = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MonoTube-v2"));
    internal string Profile => Path.Combine(root, "WebView2");
    internal string NavigationDirectory => Path.Combine(root, "Navigation");
    private string FilePath => Path.Combine(root, "session.dpapi");

    internal static bool SignedIn(SessionCookie[] items) =>
        items.Any(c => c.Valid && c.Name is "SID" or "__Secure-3PSID" or "__Secure-1PSID")
        && items.Any(c => c.Valid && c.Name is "SAPISID" or "__Secure-3PAPISID" or "__Secure-1PAPISID");

    internal void Save(SessionCookie[] items)
    {
        var accepted = items.Where(c => c.Valid).ToArray();
        if (!SignedIn(accepted)) throw new InvalidDataException();
        Directory.CreateDirectory(root);
        var buffer = JsonSerializer.SerializeToUtf8Bytes(accepted);
        try
        {
            var encrypted = ProtectedData.Protect(buffer, null, DataProtectionScope.CurrentUser);
            File.WriteAllBytes(FilePath + ".new", encrypted);
            File.Move(FilePath + ".new", FilePath, true);
        }
        finally { CryptographicOperations.ZeroMemory(buffer); }
    }

    internal SessionCookie[] Load()
    {
        if (!File.Exists(FilePath)) return [];
        try
        {
            var buffer = ProtectedData.Unprotect(File.ReadAllBytes(FilePath), null, DataProtectionScope.CurrentUser);
            try
            {
                var items = JsonSerializer.Deserialize<SessionCookie[]>(buffer) ?? [];
                return SignedIn(items) ? items.Where(c => c.Valid).ToArray() : [];
            }
            finally { CryptographicOperations.ZeroMemory(buffer); }
        }
        catch (Exception e) when (e is JsonException or CryptographicException) { return []; }
    }

    internal async Task ClearAsync()
    {
        if (!Directory.Exists(root)) return;
        File.Delete(FilePath);
        File.Delete(FilePath + ".new");
        if (Directory.Exists(NavigationDirectory)) Directory.Delete(NavigationDirectory, true);
        for (int i = 0; Directory.Exists(Profile); i++)
        {
            try { Directory.Delete(Profile, true); }
            catch (Exception e) when (i < 50 && e is IOException or UnauthorizedAccessException)
            {
                await Task.Delay(200);
            }
        }
    }

    internal static void Test()
    {
        var dir = Directory.CreateTempSubdirectory("MonoTube-test-");
        var test = new SessionStore(dir.FullName);
        try
        {
            Directory.CreateDirectory(test.Profile);
            var marker = Guid.NewGuid().ToString();
            SessionCookie sample = new("SID", marker, ".youtube.com", "/", true, 0);
            test.Save([sample, sample with { Name = "SAPISID" }, sample with { Domain = "example.org" },
                sample with { Expires = 1 }]);
            if (File.ReadAllBytes(test.FilePath).AsSpan().IndexOf(System.Text.Encoding.UTF8.GetBytes(marker)) >= 0
                || test.Load() is not [var first, _] || first.Value != marker)
                throw new InvalidDataException();
            File.WriteAllBytes(test.FilePath, [0]);
            if (test.Load().Length != 0) throw new InvalidDataException();
            test.ClearAsync().GetAwaiter().GetResult();
            if (Directory.Exists(test.Profile) || File.Exists(test.FilePath)) throw new InvalidDataException();
        }
        finally { dir.Delete(true); }
    }
}
