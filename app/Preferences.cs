using System.IO;
using System.Text.Json;

namespace MonoTube;

internal sealed record Mark(double Seconds, double Duration);

internal sealed class Preferences
{
    private static readonly string FileName = Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "MonoTube-v2", "preferences.json");
    public string Theme { get; set; } = "Dark";
    public Dictionary<string, string> Keys { get; set; } = [];
    public double Speed { get; set; } = 1;
    public int Quality { get; set; }
    public bool ContinuePlayback { get; set; } = true;
    public bool AutoPlay { get; set; }
    public bool Sponsors { get; set; } = true;
    public bool ShowStreams { get; set; }
    public Dictionary<string, Mark> Resume { get; set; } = [];
    public WatchStats Stats { get; set; } = new();
    public HashSet<string> Hidden { get; set; } = [];
    public string[] Searches { get; set; } = [];
    public string FeedCache { get; set; } = "";

    public static Preferences Load()
    {
        try
        {
            var prefs = JsonSerializer.Deserialize<Preferences>(File.ReadAllBytes(FileName));
            if (prefs?.Keys != null && prefs.Searches != null && prefs.Resume != null && prefs.Speed is >= .25 and <= 3) return prefs;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        return new();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FileName)!);
            File.WriteAllBytes(FileName + ".tmp", JsonSerializer.SerializeToUtf8Bytes(this));
            File.Move(FileName + ".tmp", FileName, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
