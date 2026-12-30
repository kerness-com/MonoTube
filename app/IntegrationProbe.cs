using System.Security.Cryptography;
using System.Text;

namespace MonoTube;

internal static class IntegrationProbe
{
    internal static async Task<int> RunAsync(bool anonymousPlayback)
    {
        if (anonymousPlayback) return await PlaybackProbe.RunAsync([]);
        var cookies = SessionStore.Current.Load();
        if (cookies.Length == 0) return 10;
        var header = Encoding.UTF8.GetBytes(string.Join("; ", cookies.Select(c => $"{c.Name}={c.Value}")));
        int count;
        try { count = await Task.Run(() => Native.monotube_probe(header, (nuint)header.Length)); }
        finally { CryptographicOperations.ZeroMemory(header); }
        if (count < 0) return 10 - count;
        return await PlaybackProbe.RunAsync(cookies);
    }
}
