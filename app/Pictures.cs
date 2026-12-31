using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;

namespace MonoTube;

// Keep decoded images in a bounded in-memory cache, never persist account thumbnails.
internal static class Pictures
{
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        { Timeout = TimeSpan.FromSeconds(12), MaxResponseContentBufferSize = 6_000_000 };
    private static readonly SemaphoreSlim Slots = new(8);
    private static readonly ConcurrentDictionary<(string, int), Lazy<Task<BitmapSource?>>> Cache = new();
    private static readonly ConcurrentQueue<(string, int)> Order = new();
    private static readonly string DiskCache = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MonoTube-v2", "images");

    public static void Clear()
    {
        Cache.Clear();
        Order.Clear();
    }

    public static async Task<BitmapSource?> Load(string url, int width, CancellationToken token)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != "https" ||
            !u.IsDefaultPort || u.UserInfo != "" || !(u.Host.EndsWith(".ytimg.com", StringComparison.Ordinal) ||
                u.Host.EndsWith(".ggpht.com", StringComparison.Ordinal) || u.Host.EndsWith(".googleusercontent.com", StringComparison.Ordinal))) return null;
        if (token.IsCancellationRequested) return null;
        var key = (url, width);
        var proposed = new Lazy<Task<BitmapSource?>>(() => Fetch(u, width));
        var task = Cache.GetOrAdd(key, proposed);
        if (task == proposed)
        {
            Order.Enqueue(key);
            while (Order.Count > 160 && Order.TryDequeue(out var old)) Cache.TryRemove(old, out _);
        }
        try
        {
            var bitmap = await task.Value.WaitAsync(token);
            if (bitmap == null) Cache.TryRemove(KeyValuePair.Create(key, task));
            return bitmap;
        }
        catch (OperationCanceledException) { return null; }
    }

    private static async Task<BitmapSource?> Fetch(Uri uri, int width)
    {
        await Slots.WaitAsync().ConfigureAwait(false);
        try
        {
            string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(uri.AbsoluteUri + "|" + width)));
            string file = Path.Combine(DiskCache, hash + ".img");
            try
            {
                if (File.Exists(file) && Decode(await File.ReadAllBytesAsync(file).ConfigureAwait(false), width) is { } cached)
                    return cached;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or FileFormatException or NotSupportedException) { }

            var data = await Http.GetByteArrayAsync(uri).ConfigureAwait(false);
            var bitmap = Decode(data, width);
            if (bitmap == null) return null;
            // Cache eviction can race with another reader. Keep the decoded image even if storage fails.
            try
            {
                Directory.CreateDirectory(DiskCache);
                await File.WriteAllBytesAsync(file + ".tmp", data).ConfigureAwait(false);
                File.Move(file + ".tmp", file, true);
                var old = new DirectoryInfo(DiskCache).GetFiles("*.img");
                foreach (var info in old.OrderByDescending(info => info.LastWriteTimeUtc).Skip(160))
                    info.Delete();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return bitmap;
        }
        catch { return null; }
        finally { Slots.Release(); }
    }

    private static BitmapSource? Decode(byte[] data, int width)
    {
        using var stream = new MemoryStream(data);
        var frame = BitmapFrame.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
        if (frame.PixelWidth is <= 0 or > 8192 || frame.PixelHeight is <= 0 or > 8192) return null;
        stream.Position = 0;
        BitmapImage image = new();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.DecodePixelWidth = Math.Min(width, frame.PixelWidth);
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }

    public static async void Fill(Border target, string url, int width, CancellationToken token, string? avatarName = null)
    {
        if (avatarName != null)
        {
            var name = avatarName.Trim().TrimStart('@');
            var initial = Elements.Label(name.Length == 0 ? "?" : System.Globalization.StringInfo.GetNextTextElement(name).ToUpperInvariant());
            initial.HorizontalAlignment = HorizontalAlignment.Center;
            initial.VerticalAlignment = VerticalAlignment.Center;
            initial.FontSize = target.Width * .42;
            target.Child = initial;
        }
        var bitmap = await Load(url, width, token);
        if (bitmap != null && !token.IsCancellationRequested)
        {
            if (avatarName != null) target.Child = null;
            target.Background = new ImageBrush(bitmap) { Stretch = Stretch.UniformToFill };
        }
    }
}
