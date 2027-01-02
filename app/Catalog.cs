using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MonoTube;

internal sealed record Video
{
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    public string Channel { get; init; } = "";
    public string ChannelId { get; init; } = "";
    public string Thumbnail { get; init; } = "";
    public string Avatar { get; init; } = "";
    public string Duration { get; init; } = "";
    public string Views { get; init; } = "";
    public string Date { get; init; } = "";
    public string PlaylistId { get; init; } = "";
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Local { get; init; }
    public bool Live { get; init; }
    public double ResumeSeconds { get; init; }
    public int Progress { get; init; }
    public string Metadata => Join(Views, Date);
    public string Byline => Join(Channel, Duration);
    public string Link => "https://www.youtube.com/" + (Id.Length > 0 ? "watch?v=" + Id : "playlist?list=" + PlaylistId);
    public static string Join(params string[] fields) => string.Join(" · ", fields.Where(x => !string.IsNullOrWhiteSpace(x)));
}

internal sealed record Comment(string Author, string Avatar, string Date, string Body, string Likes, string Replies, string LikeToken, string ReplyToken, string Thread);

internal sealed record Feed
{
    public int TrackingStatus { get; init; }
    public int PlaybackStatus { get; init; }
    public string TrackingStage { get; init; } = "";
    // Both API responses and persisted home previews pass through this setter.
    public Video[] Items
    {
        get;
        init => field = value.Where(item => !item.Live).ToArray();
    } = [];
    public string Continuation { get; init; } = "";
    public string Title { get; init; } = "";
    public string Description { get; init; } = "";
    public string Avatar { get; init; } = "";
    public string Banner { get; init; } = "";
    public string Subscribers { get; init; } = "";
    public string Channel { get; init; } = "";
    public string ChannelId { get; init; } = "";
    public Comment[] Entries { get; init; } = [];
    public string Views { get; init; } = "";
    public string Date { get; init; } = "";
    public string Likes { get; init; } = "";
    public string[] Comments { get; init; } = [];
    public string CreateToken { get; init; } = "";
    public string Popular { get; init; } = "";
    public string Newest { get; init; } = "";
    public string CommentsToken { get; init; } = "";
    public bool? Subscribed { get; init; }
    public string Rating { get; init; } = "";
}

internal sealed class CatalogException(int code) : Exception
{
    public int Code { get; } = code;
}

internal static class Catalog
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
    [DllImport("monotube_core", CallingConvention = CallingConvention.Cdecl)]
    private static extern int monotube_request(byte[] session, nuint len, byte[] payload, nuint size, out nint result);

    [DllImport("monotube_core", CallingConvention = CallingConvention.Cdecl)]
    private static extern void monotube_free(nint result);

    public static Task<Feed> Get(string kind, string id = "", string continuation = "", CancellationToken token = default) =>
        Request(new { kind, id, continuation }, token, kind == "watched");

    public static Task<Feed> Request(object request, CancellationToken token = default, bool domainOnly = false) => Task.Run(() =>
    {
        token.ThrowIfCancellationRequested();
        var items = SessionStore.Current.Load();
        if (domainOnly) items = items.Where(c => c.Domain == ".youtube.com").ToArray();
        if (items.Length == 0) throw new CatalogException(-3);
        byte[] data = JsonSerializer.SerializeToUtf8Bytes(request, Options);
        byte[] header = Encoding.UTF8.GetBytes(string.Join("; ", items.Select(c => $"{c.Name}={c.Value}")));
        nint result = 0;
        try
        {
            int code = monotube_request(header, (nuint)header.Length, data, (nuint)data.Length, out result);
            token.ThrowIfCancellationRequested();
            if (code < 0 || result == 0) throw new CatalogException(code);
            return JsonSerializer.Deserialize<Feed>(Marshal.PtrToStringUTF8(result)!, Options) ?? throw new CatalogException(-4);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(header);
            if (result != 0) monotube_free(result);
        }
    }, token);
}
