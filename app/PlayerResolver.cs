using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MonoTube;

internal static class PlayerResolver
{
    internal sealed record Storyboard(int Rows, int Columns, (string Url, double Duration)[] Sheets);
    internal sealed record Media(string video, string? audio, string? subtitle, Storyboard? preview)
    {
        internal Dictionary<string, string[]> Captions { get; init; } = [];
        internal double[] Chapters { get; init; } = [];
        internal Dictionary<string, string> Tracks { get; init; } = [];
        internal string Original { get; init; } = "";
#if UI_TEST
        internal double Height, Fps;
#endif
        internal string Video { get; init; } = video;
        internal (int Height, string Codec, string Url)[] Alternatives { get; init; } = [];
        internal Media? AtQuality(int quality)
        {
            if (Audio == null) return null;
            int cap = quality == 0 ? 1080 : quality;
            string preferred = cap > 1080 ? "vp9" : "avc1";
            var best = Alternatives.Where(f => f.Height <= cap)
                .OrderByDescending(f => f.Height).ThenByDescending(f => f.Codec.StartsWith(preferred, StringComparison.Ordinal))
                .FirstOrDefault();
            return best.Url == null ? null : this with { Video = best.Url };
        }
        internal string? Audio => audio;
        internal string? Subtitle => subtitle;
        internal Storyboard? Preview => preview;
    }

    private sealed record Pending(Task<(int Code, Media? Source)> Task, DateTime Started, bool Anonymous);
    private static readonly Dictionary<(string, int), Pending> Links = [];
    private static CancellationTokenSource lifetime = new();

    internal static void Invalidate(string id, int quality)
    {
        lock (Links) Links.Remove((id, quality));
    }

    internal static void Clear()
    {
        lock (Links)
        {
            lifetime.Cancel();
            lifetime.Dispose();
            lifetime = new();
            Links.Clear();
        }
    }

    internal static async Task Preload(string id, int quality, CancellationToken token)
    {
        try
        {
            await Task.Delay(120, token);
            await ResolveAsync(id, quality, token, true);
        }
        catch (OperationCanceledException) { }
        catch { /* A later click retries failed warmups. */ }
    }

    internal static async Task<(int Code, Media? Source)> ResolveAsync(string id, int quality, CancellationToken token, bool preload = false)
    {
        if (!Regex.IsMatch(id, @"\A[A-Za-z0-9_-]{11}\z")) return (25, null);
        token.ThrowIfCancellationRequested();
        var key = (id, quality);
        Pending pending;
        lock (Links)
        {
            foreach (var (k, v) in Links.ToArray())
                if (v.Task.IsCanceled || v.Task.IsFaulted || v.Task.IsCompletedSuccessfully &&
                    (v.Task.Result.Code != 0 || DateTime.UtcNow - v.Started > TimeSpan.FromMinutes(5)))
                    Links.Remove(k);
            if (!Links.TryGetValue(key, out pending!))
            {
                if (preload && Links.Values.Any(v => !v.Task.IsCompleted)) return (20, null);
                if (Links.Count >= 16) Links.Remove(Links.MinBy(x => x.Value.Started).Key);
                var cancel = lifetime.Token;
                pending = new Pending(Task.Run(() => Fetch(id, quality, preload, cancel), cancel), DateTime.UtcNow, preload);
                Links.Add(key, pending);
            }
        }
        var result = await pending.Task.WaitAsync(token);
        if (result.Code == 22 && !preload)
        {
            lock (Links)
                if (Links.GetValueOrDefault(key) == pending && pending.Anonymous) Links.Remove(key);
            if (pending.Anonymous) return await ResolveAsync(id, quality, token);
        }
        return result;
    }

    internal static async Task<(int Code, Media? Source)> Fetch(string id, int quality, bool preload, CancellationToken token, int attempt = 0)
    {
        int height = quality == 0 ? 1080 : quality;
        string filter = $"[height<={height}][protocol=https]";
        string allowed = height <= 1080 ? "avc1" : "vp9";
        string selection = $"bv{filter}[vcodec^={allowed}]+ba[protocol=https]/bv{filter}[vcodec!^=av01]+ba[protocol=https]/b[height<={height}][vcodec!^=av01]";
        if (attempt == 2)
        {
            // If separate streams repeatedly lose audio, prefer a single A/V file.
            selection = $"b{filter}/bv{filter}[vcodec!^=av01]+ba[protocol=https][ext=m4a]/" + selection;
        }
        var result = attempt == 1 ? default : await PlaybackProbe.ExtractAsync("https://www.youtube.com/watch?v=" + id,
            ["--dump-json", attempt == 2 ? "--check-formats" : "--no-check-formats", "--extractor-args", "youtube:player_client=visionos;skip=hls", "-f", selection], token, []);
        if (attempt == 1 || result.Code is 22 or 23 or 24)
            result = await PlaybackProbe.ExtractAsync("https://www.youtube.com/watch?v=" + id,
                ["--dump-json", "-f", selection], token, preload ? [] : null);
        if (result.Code != 0) return (result.Code, null);
        using var json = JsonDocument.Parse(result.Url);
        var root = json.RootElement;
        var urls = root.TryGetProperty("requested_formats", out var formats)
            ? formats.EnumerateArray().Select(Url).ToArray() : [Url(root)];
        if (urls.Length is < 1 or > 2 || urls.Any(url => !Trusted(url, ".googlevideo.com"))) return (25, null);
        // Prefer a direct, complete audio stream over a storyboard or an HLS fragment.
        Dictionary<string, string> tracks = [];
        if (root.TryGetProperty("formats", out var all))
            foreach (var f in all.EnumerateArray())
                if (f.TryGetProperty("vcodec", out var codec) && codec.GetString() == "none"
                    && f.TryGetProperty("acodec", out var audio) && audio.GetString() is not (null or "none")
                    && f.TryGetProperty("protocol", out var protocol) && protocol.GetString() == "https"
                    && f.TryGetProperty("language", out var lang) && lang.GetString() is { Length: > 0 } language
                    && Trusted(Url(f), ".googlevideo.com")) tracks[language] = Url(f);
        List<(int, string, string)> alternatives = [];
        if (root.TryGetProperty("formats", out var variants))
            foreach (var variant in variants.EnumerateArray())
                if (variant.TryGetProperty("height", out var size) && size.ValueKind == JsonValueKind.Number &&
                    size.TryGetInt32(out int pixels) && pixels > 0 &&
                    variant.TryGetProperty("vcodec", out var vc) && vc.GetString() is string codecName &&
                    (codecName.StartsWith("avc1") || codecName.StartsWith("vp9")) &&
                    variant.TryGetProperty("acodec", out var ac) && ac.GetString() == "none" &&
                    variant.TryGetProperty("protocol", out var proto) && proto.GetString() == "https" &&
                    Trusted(Url(variant), ".googlevideo.com"))
                    alternatives.Add((pixels, codecName, Url(variant)));
        // Never replace a verified audio URL with an untested variant of the same language.
        if (urls.Length == 2 && formats[1].TryGetProperty("language", out var selected) &&
            selected.GetString() is { Length: > 0 } selectedLanguage)
            tracks[selectedLanguage] = urls[1];
        var original = OriginalLanguage(root);
        if (!tracks.ContainsKey(original))
            original = tracks.Keys.FirstOrDefault(k => k.Split('-')[0] == original.Split('-')[0]) ?? "";
        tracks = tracks.OrderBy(t => t.Key == original ? 0 : t.Key.Split('-')[0] == "ru" ? 1 : 2)
            .ThenBy(t => LanguageName(t.Key)).ToDictionary();
        var captions = Subtitles(root);
        return (0, new Media(urls[0], urls.ElementAtOrDefault(1), captions.Values.FirstOrDefault()?.FirstOrDefault(), Preview(root))
        {
#if UI_TEST
            Height = root.TryGetProperty("height", out var h) && h.ValueKind == JsonValueKind.Number ? h.GetDouble() : 0,
            Fps = root.TryGetProperty("fps", out var fps) && fps.ValueKind == JsonValueKind.Number ? fps.GetDouble() : 0,
#endif
            Alternatives = alternatives.ToArray(),
            Captions = captions,
            Tracks = urls.Length == 2 ? tracks : [],
            Original = original,
            Chapters = root.TryGetProperty("chapters", out var chapters) && chapters.ValueKind == JsonValueKind.Array
                ? chapters.EnumerateArray().Where(c => c.TryGetProperty("start_time", out var t) && t.ValueKind == JsonValueKind.Number)
                    .Select(c => c.GetProperty("start_time").GetDouble()).ToArray() : []
        });
    }

    internal static bool Trusted(string url, string suffix) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == "https"
        && uri.IdnHost.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && uri.UserInfo == ""
        && uri.IsDefaultPort && !url.Any(char.IsControl);

    private static string Url(JsonElement entry) =>
        entry.TryGetProperty("url", out var url) ? url.GetString() ?? "" : "";

    internal static string LanguageName(string code)
    {
        try
        {
            var culture = CultureInfo.GetCultureInfo(code);
            string name = culture.NativeName;
            if (string.IsNullOrEmpty(name) || name == code) return "Другая дорожка";
            return culture.TextInfo.ToUpper(name[..1]) + name[1..];
        }
        catch (CultureNotFoundException) { return "Другая дорожка"; }
    }

    private static string OriginalLanguage(JsonElement root)
    {
        if (root.TryGetProperty("formats", out var formats))
            foreach (var f in formats.EnumerateArray())
                if (f.TryGetProperty("format_note", out var note) &&
                    note.GetString()?.Contains("original", StringComparison.OrdinalIgnoreCase) == true &&
                    f.TryGetProperty("language", out var lang) && lang.GetString() is { Length: > 0 } original)
                    return original;
        return root.TryGetProperty("language", out var value) ? value.GetString() ?? "" : "";
    }

    internal static Dictionary<string,string[]> Subtitles(JsonElement root)
    {
        string original = OriginalLanguage(root).Split('-')[0];
        if (original == "" && root.TryGetProperty("automatic_captions", out var auto) &&
            auto.ValueKind == JsonValueKind.Object)
        {
            var sources = auto.EnumerateObject().Where(t => t.Name.EndsWith("-orig")).ToArray();
            if (sources.Length == 1) original = sources[0].Name.Split('-')[0];
        }
        List<string> urls = [];
        foreach (var key in new[] { "subtitles", "automatic_captions" })
        {
            if (!root.TryGetProperty(key, out var tracks) || tracks.ValueKind != JsonValueKind.Object) continue;
            foreach (var track in tracks.EnumerateObject().OrderByDescending(t => t.Name.EndsWith("-orig")))
            {
                var lang = track.Name.Split('-')[0];
                if (track.Name == "live_chat" || original != "" && lang != original) continue;
                if (original == "" && !track.Name.EndsWith("-orig")) continue;
                var links = track.Value.EnumerateArray().Where(f => f.TryGetProperty("ext", out var ext)
                    && ext.GetString() == "vtt" && Trusted(Url(f), ".youtube.com"))
                    .Select(Url).Where(url => !url.Contains("/manifest/") &&
                        !url.Contains("tlang=", StringComparison.OrdinalIgnoreCase)).ToArray();
                if (links.Length == 0) continue;
                original = lang;
                urls.AddRange(links);
            }
        }
        return urls.Count == 0 ? [] : new() { [original] = urls.Distinct().ToArray() };
    }

    private static Storyboard? Preview(JsonElement root)
    {
        if (!root.TryGetProperty("formats", out var formats)) return null;
        foreach (var f in formats.EnumerateArray().Reverse())
        {
            if (!f.TryGetProperty("protocol", out var protocol) || protocol.GetString() != "mhtml"
                || !f.TryGetProperty("rows", out var rows) || !rows.TryGetInt32(out int r) || r is < 1 or > 20
                || !f.TryGetProperty("columns", out var columns) || !columns.TryGetInt32(out int c) || c is < 1 or > 20
                || !f.TryGetProperty("fragments", out var fragments)) continue;
            var sheets = fragments.EnumerateArray().Select(item => (Url: Url(item),
                Duration: item.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.Number
                    ? d.GetDouble() : 0)).ToArray();
            if (sheets.Length > 0 && sheets.All(s => s.Duration > 0 && Trusted(s.Url, ".ytimg.com")))
                return new Storyboard(r, c, sheets);
        }
        return null;
    }
}
