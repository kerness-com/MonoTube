using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using static MonoTube.Elements;

namespace MonoTube;

public partial class AccountWindow
{
    private static readonly string DownloadFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "MonoTube");
    private static readonly HttpClient Files = new(new HttpClientHandler
        { AllowAutoRedirect = false, UseCookies = false });
    private readonly Dictionary<string, TextBlock> transfers = [];
    private StackPanel? transferList;

    private static string LocalPath(string id, string extension)
    {
        if (!Regex.IsMatch(id, @"\A[A-Za-z0-9_-]{11}\z")) throw new InvalidDataException();
        return Path.Combine(DownloadFolder, id + extension);
    }

    private static PlayerResolver.Media LocalMedia(string id)
    {
        var audio = LocalPath(id, ".m4a");
        return new(LocalPath(id, ".mp4"), File.Exists(audio) ? audio : null, null, null);
    }

    private void DownloadsPage()
    {
        var body = Body();
        Heading(body, route, new Feed());
        transferList = new StackPanel();
        body.Children.Add(transferList);
        foreach (var label in transfers.Values)
        {
            (label.Parent as Panel)?.Children.Remove(label);
            transferList.Children.Add(label);
        }
        var manifests = Directory.Exists(DownloadFolder)
            ? Directory.EnumerateFiles(DownloadFolder, "*.monotube.json").OrderByDescending(File.GetLastWriteTimeUtc)
            : Enumerable.Empty<string>();
        foreach (var file in manifests)
        {
            try
            {
                var video = JsonSerializer.Deserialize<Video>(File.ReadAllBytes(file));
                if (video == null || file != LocalPath(video.Id, ".monotube.json") || !File.Exists(LocalPath(video.Id, ".mp4"))) continue;
                var item = video with { Local = true };
                var row = new DockPanel { Margin = Gap(bottom: 12) };
                var remove = ButtonFor("Удалить", () =>
                {
                    try
                    {
                        if (playing?.Id == item.Id && playing.Local) StopPlayer();
                        foreach (string suffix in new[] { ".mp4", ".m4a", ".monotube.json" }) File.Delete(LocalPath(item.Id, suffix));
                        body.Children.Remove(row);
                        Notify("Видео удалено с компьютера");
                    }
                    catch { Notify("Не удалось удалить видео"); }
                }, "PillButton");
                DockPanel.SetDock(remove, Dock.Right);
                row.Children.Add(remove);
                var play = ButtonFor(item.Title, () => Open(item), "GhostButton");
                play.HorizontalContentAlignment = HorizontalAlignment.Left;
                row.Children.Add(play);
                body.Children.Add(row);
            }
            catch (Exception e) when (e is IOException or JsonException or InvalidDataException or UnauthorizedAccessException) { }
        }
        if (body.Children.Count == 3 && transfers.Count == 0) body.Children.Add(Label("Нет скачанных видео"));
    }

    private async void Download(Video item)
    {
        var label = EmojiLabel(item.Title + " · Подготовка…");
        if (!transfers.TryAdd(item.Id, label)) { Notify("Загрузка уже идёт"); return; }
        if (route.Kind == "downloads") transferList?.Children.Add(label);
        var partials = new List<string>();
        try
        {
            Directory.CreateDirectory(DownloadFolder);
            string manifest = LocalPath(item.Id, ".monotube.json");
            if (File.Exists(manifest) && File.Exists(LocalPath(item.Id, ".mp4"))) { Notify("Уже есть в «Скачанных»"); return; }
            if (!File.Exists(manifest) && (File.Exists(LocalPath(item.Id, ".mp4")) || File.Exists(LocalPath(item.Id, ".m4a"))))
            {
                Notify("Файл с таким именем уже существует");
                return;
            }
            Notify("Загрузка началась · Библиотека → Скачанные");
            var resolved = await PlayerResolver.ResolveAsync(item.Id, Math.Min(1080, prefs.Quality), default);
            var media = resolved.Source ?? throw new InvalidDataException();
            async Task Save(string url, string suffix, string name)
            {
                if (!PlayerResolver.Trusted(url, ".googlevideo.com")) throw new InvalidDataException();
                using var response = await Files.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
                response.EnsureSuccessStatusCode();
                long? size = response.Content.Headers.ContentLength;
                string target = LocalPath(item.Id, suffix);
                string temp = target + ".part";
                partials.Add(temp);
                await using var input = await response.Content.ReadAsStreamAsync();
                await using var output = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 131072, true);
                byte[] buffer = new byte[131072];
                long last = 0;
                while (true)
                {
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                    int read = await input.ReadAsync(buffer, timeout.Token);
                    if (read == 0) break;
                    await output.WriteAsync(buffer.AsMemory(0, read));
                    if (Environment.TickCount64 - last < 200) continue;
                    last = Environment.TickCount64;
                    var progress = size > 0 ? $"{output.Position * 100 / size}%" : $"{output.Position / 1048576d:0.0} МБ";
                    label.Text = $"{item.Title} · {name} {progress}";
                    if (route.Kind != "downloads" && (Notice.Visibility != Visibility.Visible || Message.Text.StartsWith(name + " ")))
                    {
                        Message.Text = $"{name} {progress}";
                        if (Notice.Visibility != Visibility.Visible) Notify(Message.Text);
                    }
                }
                if (output.Position == 0 || size.HasValue && output.Position != size) throw new InvalidDataException();
            }
            await Save(media.Video, ".mp4", "Видео");
            if (media.Audio != null) await Save(media.Audio, ".m4a", "Звук");
            partials.Add(manifest + ".part");
            await File.WriteAllBytesAsync(manifest + ".part", JsonSerializer.SerializeToUtf8Bytes(
                new Video { Id = item.Id, Title = item.Title, Channel = item.Channel, Duration = item.Duration }));
            foreach (var part in partials) File.Move(part, part[..^5], true);
            Notify("Сохранено в «Загрузки» → MonoTube");
        }
        catch
        {
            foreach (var path in partials) try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            Notify("Ошибка скачивания");
        }
        finally
        {
            transfers.Remove(item.Id);
            if (route.Kind == "downloads") Go(route, false);
        }
    }
}
