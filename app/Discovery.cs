using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using static MonoTube.Elements;

namespace MonoTube;

public partial class AccountWindow
{
    private readonly List<Video> loadedVideos = [];
    private readonly Queue<Video> queue = [];
    private int filter;

    private static string ShortViews(string value) => Regex.Replace(value, @"\s*(просмотр\w*|views?)$", "", RegexOptions.IgnoreCase);
    private static string ShortDate(string value) => Regex.Replace(value, @"\bчас\w*", "ч");
    private static double Number(string text) => double.TryParse(Regex.Match(text.Replace(" ", "").Replace("\u00a0",""), @"\d+([.,]\d+)?").Value.Replace(',', '.'),
        NumberStyles.Float, CultureInfo.InvariantCulture, out double n) ? n : 1;
    private static double Views(Video v) => Number(v.Views) * (v.Views.ToLowerInvariant() switch
    {
        var x when x.Contains("млрд") || x.Contains('b') => 1e9,
        var x when x.Contains("млн") || x.Contains('m') => 1e6,
        var x when x.Contains("тыс") || x.Contains('k') => 1e3,
        _ => 1
    });
    private static double Age(Video v) => Number(v.Date) * (v.Date.ToLowerInvariant() switch
    {
        var x when Regex.IsMatch(x, "сек|second") => 1d/86400,
        var x when Regex.IsMatch(x, "мин|min") => 1d/1440,
        var x when Regex.IsMatch(x, "час|hour|сегодня|today") => 1d/24,
        var x when Regex.IsMatch(x, "дн|день|day|вчера") => 1,
        var x when Regex.IsMatch(x, "нед|week") => 7,
        var x when Regex.IsMatch(x, "месяц|month") => 30,
        var x when Regex.IsMatch(x, "год|лет|year") => 365,
        _ => double.PositiveInfinity
    });
    private static int Seconds(Video video) => video.Duration.Split(':').Aggregate(0,
        (total, part) => int.TryParse(part, out int n) ? total * 60 + n : 0);

    private void Filters(Panel body)
    {
        var chips = new WrapPanel { Margin = Gap(bottom: 16) };
        foreach (string name in new[] { "Все", "Недавно загруженные", "Сегодня", "За неделю", "Популярные", "Непросмотренные", "Короткие", "Длинные" })
        {
            int index = chips.Children.Count;
            var chip = ButtonFor(name, () =>
            {
                filter = index;
                foreach (Button b in chips.Children) b.Style = R<Style>(chips.Children.IndexOf(b) == filter ? "PrimaryButton" : "SecondaryButton");
                ShowVideos();
            }, index == filter ? "PrimaryButton" : "SecondaryButton");
            chip.Padding = Gap(12,0,12);
            chip.Height = 34;
            chip.FontSize = 14;
            chip.Margin = Gap(right: 8, bottom: 8);
            chips.Children.Add(chip);
        }
        body.Children.Add(chips);
    }

    private static string ChannelKey(Video item) => "channel:" + (item.ChannelId == "" ? item.Channel : item.ChannelId);
    private void ShowVideos()
    {
        if (results == null) return;
        results.Children.Clear();
        var source = loadedVideos.Where(v => !prefs.Hidden.Contains(v.Id) && !prefs.Hidden.Contains(ChannelKey(v)));
        IEnumerable<Video> selected = filter switch
        {
            1 => source.OrderBy(Age), 2 => source.Where(v => Age(v) < 1),
            3 => source.Where(v => Age(v) <= 7), 4 => source.OrderByDescending(Views),
            5 => source.Where(v => Progress(v) == 0), 6 => source.Where(v => Seconds(v) is > 0 and < 240),
            7 => source.Where(v => Seconds(v) >= 1200), _ => source
        };
        foreach (var video in selected)
        {
            var card = Card(video);
            card.Margin = Gap(right: 16, bottom: 24);
            results.Children.Add(card);
        }
        if (results.Children.Count == 0 && loadedVideos.Count != 0)
            results.Children.Add(Label("Среди загруженных видео нет совпадений", "Body", "TextSecondary"));
    }

    private void HideItem(Video v, FrameworkElement card, bool channel)
    {
        if (channel && v.ChannelId == "" && v.Channel == "") { Notify("Канал неизвестен"); return; }
        prefs.Hidden.Add(channel ? ChannelKey(v) : v.Id);
        prefs.Save();
        card.Visibility = Visibility.Collapsed;
        ShowVideos();
        Notify("Скрыто в MonoTube");
    }

    private void Enqueue(Video item)
    {
        if (player == null) { StartMini(item); return; }
        queue.Enqueue(item);
        Notify($"В очереди видео — {queue.Count}");
    }

    private async void SaveItem(Video item, string? playlist = null)
    {
        try
        {
            await Catalog.Request(new { kind = playlist == null ? "saveLater" : "playlistAdd", id = item.Id, playlist }, scope.Token);
            Notify("Видео добавлено");
        }
        catch { Notify("Не удалось сохранить видео"); }
    }

    private async void ChoosePlaylist(Video item, FrameworkElement card)
    {
        try
        {
            var lists = await Catalog.Get("playlists", token: scope.Token);
            var menu = new ContextMenu { PlacementTarget = card };
            foreach (var list in lists.Items.Where(x => x.PlaylistId != ""))
            {
                var choice = new MenuItem { Header = list.Title };
                choice.Click += (_, _) => SaveItem(item, list.PlaylistId);
                menu.Items.Add(choice);
            }
            if (menu.Items.Count > 0) menu.IsOpen = true;
            else Notify("Нет доступных плейлистов");
        }
        catch { Notify("Ошибка загрузки плейлистов"); }
    }

    private void OpenBrowser(string link)
    {
        try { Process.Start(new ProcessStartInfo(link) { UseShellExecute = true }); }
        catch { Notify("Не удалось открыть браузер"); }
    }

    private async void Download(Video item)
    {
        var start = new ProcessStartInfo(System.IO.Path.Combine(AppContext.BaseDirectory, "yt-dlp", "yt-dlp.exe"))
            { UseShellExecute = false, CreateNoWindow = true };
        start.ArgumentList.Add("--ignore-config");
        start.ArgumentList.Add("--no-playlist");
        start.ArgumentList.Add("-P");
        start.ArgumentList.Add(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"));
        start.ArgumentList.Add(item.Link);
        try
        {
            using var process = Process.Start(start)!;
            Notify("Загрузка началась");
            await process.WaitForExitAsync();
            Notify(process.ExitCode == 0 ? "Сохранено в «Загрузки»" : "Ошибка скачивания");
        }
        catch { Notify("Не удалось запустить yt-dlp"); }
    }
}
