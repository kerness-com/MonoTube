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
        body.MaxWidth = 840;
        var stats = prefs.Stats;
        var today = DateOnly.FromDateTime(DateTime.Now);
        var days = Enumerable.Range(-6, 7).Select(i => today.AddDays(i)).ToArray();
        var week = days.SelectMany(d => stats.Days.GetValueOrDefault(d) ?? [])
            .GroupBy(p => p.Key).ToDictionary(g => g.Key, g => g.Sum(x => x.Value));
        body.Children.Add(Label("Мой профиль", "H1"));
        body.Children.Add(Label("Локальная статистика с момента установки", "Caption", "TextSecondary"));
        var totals = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3, Margin = Gap(top: 24, bottom: 24) };
        void Metric(string caption, string value)
        {
            var box = Block("Surface");
            box.Padding = Gap(16,16,16,16);
            box.Margin = Gap(right: 8);
            var stack = new StackPanel();
            stack.Children.Add(Label(value, "H1"));
            stack.Children.Add(Label(caption, "Caption", "TextSecondary"));
            box.Child = stack;
            totals.Children.Add(box);
        }
        Metric("Часов всего", (stats.Total / 3600).ToString("0.0"));
        Metric("Часов за неделю", (week.Values.Sum() / 3600).ToString("0.0"));
        Metric("Видео досмотрено", stats.Completed.ToString());
        body.Children.Add(totals);
        var chart = new System.Windows.Controls.Primitives.UniformGrid { Columns = 7, Margin = Gap(top: 12, bottom: 24) };
        double Day(DateOnly d) => stats.Days.GetValueOrDefault(d)?.Values.Sum() ?? 0;
        double max = Math.Max(1, days.Max(Day));
        foreach (var day in days)
        {
            var column = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
            column.Children.Add(Label($"{Day(day)/60:0} мин", "Caption"));
            var bar = Block("Primary", height: Math.Max(2, 80 * Day(day) / max));
            bar.Margin = Gap(0,8,16,8);
            column.Children.Add(bar);
            column.Children.Add(Label(day.ToString("dd.MM"), "Caption", "TextSecondary"));
            chart.Children.Add(column);
        }
        body.Children.Add(chart);
        var tops = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
        void Top(string title, Dictionary<string,double> values)
        {
            var stack = new StackPanel { Margin = Gap(right: 24) };
            stack.Children.Add(Label(title, "H2"));
            if (values.Count == 0) stack.Children.Add(Label("Пока нет просмотров", "Caption", "TextSecondary"));
            foreach (var (key, seconds) in values.OrderByDescending(p => p.Value).Take(5))
            {
                stack.Children.Add(Label($"{key} · {seconds/60:0} мин", "Caption"));
                var bar = Block("Primary", 320 * seconds / values.Values.Max(), 4);
                bar.HorizontalAlignment = HorizontalAlignment.Left;
                bar.Margin = Gap(top: 4,bottom: 8);
                stack.Children.Add(bar);
            }
            tops.Children.Add(stack);
        }
        Top("Топ-5 каналов", stats.Channels);
        Top("Топ недели", week);
        body.Children.Add(tops);
        var latest = stats.Total > 0 ? $"{stats.LatestMinute/60:00}:{stats.LatestMinute%60:00}" : "—";
        var bottom = Line(Label("Самое позднее время просмотра · " + latest + "    "), ButtonFor("Выйти", SignOut, "SecondaryButton"));
        bottom.Margin = Gap(top: 24);
        body.Children.Add(bottom);
    }
}
