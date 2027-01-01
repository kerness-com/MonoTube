using System.Windows;
using System.Windows.Controls;
using static MonoTube.Elements;

namespace MonoTube;

internal sealed class WatchStats
{
    public double SponsorSeconds { get; set; }
    public double Total { get; set; }
    public int Completed { get; set; }
    public int LatestMinute { get; set; }
    public Dictionary<string, double> Channels { get; set; } = [];
    public Dictionary<DateOnly, Dictionary<string, double>> Days { get; set; } = [];

    public void Record(string channel, double seconds)
    {
        var now = DateTime.Now;
        var day = DateOnly.FromDateTime(now);
        if (!Days.TryGetValue(day, out var values))
        {
            foreach (var old in Days.Keys.Where(d => d < day.AddDays(-6)).ToArray()) Days.Remove(old);
            Days[day] = values = [];
        }
        if (channel == "") channel = "Без названия";
        Total += seconds;
        LatestMinute = Math.Max(LatestMinute, now.Hour * 60 + now.Minute);
        Channels[channel] = Channels.GetValueOrDefault(channel) + seconds;
        values[channel] = values.GetValueOrDefault(channel) + seconds;
    }
}

public partial class AccountWindow
{
    private async Task ShowProfile(CancellationToken token)
    {
        var body = Body();
        body.Margin = new Thickness(48, 8, 48, 48);
        var stats = prefs.Stats;
        var today = DateOnly.FromDateTime(DateTime.Now);
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        var days = Enumerable.Range(0, 7).Select(monday.AddDays).ToArray();
        var week = days.SelectMany(d => stats.Days.GetValueOrDefault(d) ?? [])
            .GroupBy(p => p.Key).ToDictionary(g => g.Key, g => g.Sum(x => x.Value));
        var heading = Label("Мой профиль", "H2");
        var since = Label("с момента установки", "Caption", "TextSecondary");
        since.FontSize = 13;
        since.VerticalAlignment = VerticalAlignment.Bottom;
        since.Margin = new Thickness(8, 0, 0, 3);
        body.Children.Add(Line(heading, since));

        var totals = new System.Windows.Controls.Primitives.UniformGrid { Columns = 4, Margin = Gap(-8,16,-8) };
        var panels = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = Gap(-8,16,-8) };
        body.Children.Add(totals);
        body.Children.Add(panels);
        StackPanel PanelIn(Panel parent)
        {
            var panel = Block("Surface");
            panel.Padding = new Thickness(16);
            panel.Margin = Gap(8,0,8);
            var stack = new StackPanel();
            panel.Child = stack;
            parent.Children.Add(panel);
            return stack;
        }
        static string Hours(double seconds)
        {
            int minutes = (int)(seconds / 60);
            return minutes < 60 ? $"{minutes} мин" : $"{minutes / 60} ч {minutes % 60:00} мин";
        }
        void Metric(string number, string caption)
        {
            var panel = PanelIn(totals);
            panel.Children.Add(Label(number, "H2", "Primary"));
            panel.Children.Add(Label(caption, "Caption"));
        }
        Metric(Hours(stats.Total), "всего просмотрено");
        Metric(Hours(week.Values.Sum()), "за эту неделю");
        Metric(stats.Completed.ToString(), "видео досмотрено");

        Metric(Hours(stats.SponsorSeconds), "сэкономлено на спонсорах");

        void Chart(string title, IEnumerable<(string Label, double Value)> series)
        {
            var stack = PanelIn(panels);
            var header = Label(title, "H2");
            header.Margin = Gap(bottom: 16);
            stack.Children.Add(header);
            var rows = series.ToArray();
            double max = Math.Max(1, rows.Select(x => x.Value).DefaultIfEmpty().Max());
            if (rows.Length == 0) stack.Children.Add(Label("Пока нет просмотров", "Caption", "TextSecondary"));
            foreach (var (label, value) in rows)
            {
                var row = new DockPanel { Height = 36 };
                var name = Label(label, "Caption");
                name.ToolTip = label;
                name.TextWrapping = TextWrapping.Wrap;
                name.MaxHeight = 36;
                name.LineHeight = 17;
                row.SizeChanged += (_, _) => name.Width = row.ActualWidth * .42;
                name.VerticalAlignment = VerticalAlignment.Center;
                var duration = Label(Hours(value), "Caption");
                duration.MinWidth = 78;
                duration.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(duration, Dock.Right);
                row.Children.Add(name);
                row.Children.Add(duration);
                var track = new Grid { Margin = Gap(12,0,12) };
                track.ColumnDefinitions.Add(new() { Width = new GridLength(value, GridUnitType.Star) });
                track.ColumnDefinitions.Add(new() { Width = new GridLength(max - value, GridUnitType.Star) });
                var bar = Block("Primary", height: 8);
                bar.CornerRadius = new CornerRadius(4);
                bar.Loaded += (_, _) => Theme.GrowBar(bar);
                track.Children.Add(bar);
                row.Children.Add(track);
                stack.Children.Add(row);
            }
        }
        Chart("Топ каналов", stats.Channels.OrderByDescending(x => x.Value).Take(5).Select(x => (x.Key, x.Value)));
        var culture = System.Globalization.CultureInfo.GetCultureInfo("ru-RU");
        Chart("По дням", days.Select(day =>
            (culture.TextInfo.ToTitleCase(day.ToString("ddd", culture)), stats.Days.GetValueOrDefault(day)?.Values.Sum() ?? 0)));

        var recent = Label("Недавно смотрели", "H2");
        recent.Margin = Gap(top: 32, bottom: 16);
        body.Children.Add(recent);
        var grid = HomeGrid();
        body.Children.Add(grid);
        Feed history;
        try { history = await Catalog.Get("history", token: token); }
        catch (CatalogException)
        {
            if (!token.IsCancellationRequested) body.Children.Add(Label("История недоступна", "Caption", "TextSecondary"));
            return;
        }
        if (token.IsCancellationRequested) return;
        foreach (var item in history.Items.Where(v => v.Id != "").DistinctBy(v => v.Id).Take(6))
        {
            var card = Card(item);
            card.Margin = Gap(right: 16, bottom: 24);
            grid.Children.Add(card);
        }
        if (grid.Children.Count == 0) body.Children.Add(Label("Пока нет просмотров", "Caption", "TextSecondary"));
    }
}
