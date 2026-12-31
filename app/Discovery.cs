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
    private WrapPanel? liveGrid;
    private readonly Dictionary<Video, FrameworkElement> feedCards = [];

    private static string ShortViews(string value) => Regex.Replace(value, @"\s*(просмотр\w*|views?)$", "", RegexOptions.IgnoreCase);
    private static string ShortDate(string value) => Regex.Replace(value.Replace(" назад", ""), @"\b(минут\w*|час\w*|день|дня|дней|недел\w*|месяц\w*|год\w*|лет)\b",
        match => match.Value[..2] switch
        {
            "ми" => "мин", "ча" => "ч", "дн" or "де" => "дн.", "не" => "нед.", "ме" => "мес.", _ => "г."
        });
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
        bool home = route.Kind == "home";
        var chips = new WrapPanel { Margin = Gap(bottom: 16) };
        string[] labels = ["Все", "Недавно загруженные", "Сегодня", "За неделю", "Популярные", "Непросмотренные", "Короткие", "Длинные"];
        string StyleFor(int i) => home ? i == filter ? "ActiveChip" : "HomeChip" : i == filter ? "PrimaryButton" : "SecondaryButton";
        foreach (var index in Enumerable.Range(0, labels.Length))
        {
            if (home && index == 4) continue;
            var chip = ButtonFor(labels[index], () =>
            {
                filter = index;
                foreach (Button button in chips.Children) button.Style = R<Style>(StyleFor((int)button.Tag));
                ShowVideos();
            }, StyleFor(index));
            chip.Tag = index;
            if (!home) chip.Padding = Gap(12,0,12);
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
        // Keep already arranged rows in place when appending a continuation.
        if (results.Children.Count == 1 && results.Children[0] is TextBlock) results.Children.Clear();
        FrameworkElement FeedCard(Video video)
        {
            if (!feedCards.TryGetValue(video, out var card))
            {
                card = Card(video);
                card.Margin = Gap(right: 16, bottom: route.Kind == "home" || route.Library ? 32 : 24);
                feedCards.Add(video, card);
            }
            return card;
        }
        bool Allowed(Video v) => !prefs.Hidden.Contains(v.Id) && !prefs.Hidden.Contains(ChannelKey(v));
        IEnumerable<Video> Selected(IEnumerable<Video> source) => filter switch
        {
            1 => source.OrderBy(Age), 2 => source.Where(v => Age(v) < 1),
            3 => source.Where(v => Age(v) <= 7), 4 => source.OrderByDescending(Views),
            5 => source.Where(v => Progress(v) == 0), 6 => source.Where(v => Seconds(v) is > 0 and < 240),
            7 => source.Where(v => Seconds(v) >= 1200), _ => source
        };
        var excluded = new HashSet<string>();
        if (resumeGrid != null)
        {
            resumeGrid.Children.Clear();
            int columns = HomeColumns;
            foreach (var video in Selected(resumeItems.Where(Allowed)).Take(columns))
            {
                var card = Card(video, transient: true);
                card.Margin = Gap(right: 16, bottom: 32);
                resumeGrid.Children.Add(card);
                excluded.Add(video.Id);
            }
            ((StackPanel)resumeGrid.Parent).Visibility = excluded.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        }
        if (liveGrid != null)
        {
            liveGrid.Children.Clear();
            foreach (var video in loadedVideos.Where(v => v.Live && Allowed(v))) liveGrid.Children.Add(FeedCard(video));
            ((StackPanel)((ScrollViewer)liveGrid.Parent).Parent).Visibility = liveGrid.Children.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        }
        int index = 0;
        foreach (var video in Selected(loadedVideos.Where(v => (liveGrid == null || !v.Live) && Allowed(v) && !excluded.Contains(v.Id))))
        {
            var card = FeedCard(video);
            if (index >= results.Children.Count || results.Children[index] != card)
            {
                if (card.Parent == results) results.Children.Remove(card);
                results.Children.Insert(index, card);
            }
            index++;
        }
        if (index < results.Children.Count) results.Children.RemoveRange(index, results.Children.Count - index);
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

    private readonly HashSet<string> laterIds = [];
    private readonly HashSet<string> savingIds = [];
    private async Task<bool> ToggleLater(Video video)
    {
        if (!savingIds.Add(video.Id)) return laterIds.Contains(video.Id);
        bool remove = laterIds.Contains(video.Id);
        try
        {
            await Catalog.Get(remove ? "removeLater" : "saveLater", video.Id, token: scope.Token);
            if (remove) laterIds.Remove(video.Id);
            else laterIds.Add(video.Id);
            Notify(remove ? "Убрано из «Смотреть позже»" : "Добавлено в «Смотреть позже»");
            if (remove && route.Kind == "later")
            {
                loadedVideos.RemoveAll(v => v.Id == video.Id);
                ShowVideos();
            }
        }
        catch (OperationCanceledException) { }
        catch { Notify("Не удалось изменить «Смотреть позже»"); }
        finally { savingIds.Remove(video.Id); }
        return laterIds.Contains(video.Id);
    }

    private async void SaveItem(Video item, string playlist)
    {
        try
        {
            await Catalog.Request(new { kind = "playlistAdd", id = item.Id, playlist }, scope.Token);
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
