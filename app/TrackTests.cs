using System.Text.Json;

namespace MonoTube;

internal static class TrackTests
{
    internal static void Run()
    {
        // A selected dub must not change which captions CC displays.
        using var doc = JsonDocument.Parse("""
            {
                "language":"ru",
                "formats":[{"language":"en-US","format_note":"English original (default), medium"}],
                "subtitles":{
                    "ru":[{"ext":"vtt","url":"https://www.youtube.com/other"}],
                    "en":[{"ext":"vtt","url":"https://www.youtube.com/manual"}]
                },
                "automatic_captions":{
                    "en-orig":[{"ext":"vtt","url":"https://www.youtube.com/auto"}],
                    "en":[{"ext":"vtt","url":"https://www.youtube.com/auto?tlang=en"}]
                }
            }
            """);
        var choices = PlayerResolver.Subtitles(doc.RootElement);
        if (choices.Count != 1 || !choices["en"].SequenceEqual(
            new[] { "https://www.youtube.com/manual", "https://www.youtube.com/auto" }))
            throw new InvalidOperationException("Caption priority or language changed");
        if (PlayerResolver.LanguageName("en") != "English" || PlayerResolver.LanguageName("ru") != "Русский")
            throw new InvalidOperationException("Missing audio labels");
    }
}
