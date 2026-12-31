using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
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
        try { return await task.Value.WaitAsync(token); }
        catch (OperationCanceledException) { return null; }
    }

    private static async Task<BitmapSource?> Fetch(Uri uri, int width)
    {
        await Slots.WaitAsync().ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(DiskCache);
            string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(uri.AbsoluteUri + "|" + width)));
            string file = Path.Combine(DiskCache, hash + ".img");
            byte[] data;
            if (File.Exists(file))
            {
                data = await File.ReadAllBytesAsync(file).ConfigureAwait(false);
            }
            else
            {
                data = await Http.GetByteArrayAsync(uri).ConfigureAwait(false);
                await File.WriteAllBytesAsync(file + ".tmp", data).ConfigureAwait(false);
                File.Move(file + ".tmp", file, true);
                var old = Directory.EnumerateFiles(DiskCache, "*.img")
                    .Select(path => new FileInfo(path)).OrderBy(info => info.LastWriteTimeUtc).ToArray();
                if (old.Length > 160)
                    foreach (var info in old.Take(old.Length - 160)) info.Delete();
            }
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
        catch { return null; }
        finally { Slots.Release(); }
    }

    public static async void Fill(Border target, string url, int width, CancellationToken token)
    {
        var bitmap = await Load(url, width, token);
        if (bitmap != null && !token.IsCancellationRequested)
            target.Background = new ImageBrush(bitmap) { Stretch = Stretch.UniformToFill };
    }
}
