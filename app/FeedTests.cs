using System.Text.Json;

namespace MonoTube;

internal static class FeedTests
{
    internal static void Run()
    {
        const string json = """{"items":[{"id":"stream","live":true},{"id":"video"},{"playlistId":"list"}],"continuation":"next"}""";
        var feed = JsonSerializer.Deserialize<Feed>(json, JsonSerializerOptions.Web);
        const string cache = """{"Items":[{"Id":"stream","Live":true},{"Id":"video"},{"PlaylistId":"list"}],"Continuation":"next"}""";
        var cached = JsonSerializer.Deserialize<Feed>(cache);
        foreach (var page in new[] { feed, cached })
            if (page is not { Items: [{ Id: "video" }, { PlaylistId: "list" }], Continuation: "next" })
                throw new InvalidOperationException("Unexpected feed after filtering live streams");
    }
}
