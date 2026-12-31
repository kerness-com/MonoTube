using System.Windows;
using System.Windows.Controls;
using static MonoTube.Elements;

namespace MonoTube;

internal sealed class WatchStats
{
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
    private void ShowProfile()
    {
        var body = Body();
        body.Margin = new Thickness(48, 8, 48, 48);
        var stats = prefs.Stats;
        var today = DateOnly.FromDateTime(DateTime.Now);
        var days = Enumerable.Range(-6, 7).Select(i => today.AddDays(i)).ToArray();
        var week = days.SelectMany(d => stats.Days.GetValueOrDefault(d) ?? [])
            .GroupBy(p => p.Key).ToDictionary(g => g.Key, g => g.Sum(x => x.Value));
        var heading = Label("Мой профиль", "H2");
        var since = Label("с момента установки", "Caption", "TextSecondary");
        since.FontSize = 13;
        since.VerticalAlignment = VerticalAlignment.Bottom;
        since.Margin = new Thickness(8, 0, 0, 3);
        body.Children.Add(Line(heading, since));

        var totals = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3, Margin = Gap(-8,16,-8) };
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
        string Hours(double seconds) => $"{seconds / 3600:0.#} ч";
        void Metric(string number, string caption)
        {
            var panel = PanelIn(totals);
            panel.Children.Add(Label(number, "H2", "Primary"));
            panel.Children.Add(Label(caption, "Caption"));
        }
        Metric(Hours(stats.Total), "всего просмотрено");
        Metric(Hours(week.Values.Sum()), "за эту неделю");
        Metric(stats.Completed.ToString(), "видео досмотрено");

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
                name.Width = 150;
                name.VerticalAlignment = VerticalAlignment.Center;
                var duration = Label(value is > 0 and < 360 ? "<0,1 ч" : Hours(value), "Caption");
                duration.MinWidth = 40;
                duration.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(duration, Dock.Right);
                row.Children.Add(name);
                row.Children.Add(duration);
                var track = new Grid { Margin = Gap(12,0,12) };
                track.ColumnDefinitions.Add(new() { Width = new GridLength(value, GridUnitType.Star) });
                track.ColumnDefinitions.Add(new() { Width = new GridLength(max - value, GridUnitType.Star) });
                var bar = Block("Primary", height: 8);
                bar.CornerRadius = new CornerRadius(4);
                track.Children.Add(bar);
                row.Children.Add(track);
                stack.Children.Add(row);
            }
        }
        Chart("Топ каналов", stats.Channels.OrderByDescending(x => x.Value).Take(5).Select(x => (x.Key, x.Value)));
        var culture = System.Globalization.CultureInfo.GetCultureInfo("ru-RU");
        Chart("По дням", days.Where(stats.Days.ContainsKey).Select(day =>
            (culture.TextInfo.ToTitleCase(day.ToString("dddd", culture)), stats.Days[day].Values.Sum())));
    }
}
