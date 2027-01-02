using System.Windows.Controls.Primitives;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using static MonoTube.Elements;

namespace MonoTube;

public partial class AccountWindow
{
    // Round column boundaries, not widths. Remainder pixels belong to cards
    // rather than the fixed 8/16 DIP margins between them.
    private sealed class FeedGrid : UniformGrid
    {
        private double Boundary(double width, int column)
        {
            double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
            return Math.Round(width * dpi * column / Columns) / dpi;
        }

        protected override Size MeasureOverride(Size available)
        {
            if (Columns < 1 || !double.IsFinite(available.Width)) return base.MeasureOverride(available);
            double height = 0;
            for (int i = 0; i < Children.Count; i++)
            {
                int col = i % Columns;
                double width = Boundary(available.Width, col + 1) - Boundary(available.Width, col);
                Children[i].Measure(new Size(width, available.Height));
                height = Math.Max(height, Children[i].DesiredSize.Height);
            }
            int rows = (Children.Count + Columns - 1) / Columns;
            return new Size(available.Width, rows * height);
        }

        protected override Size ArrangeOverride(Size size)
        {
            if (Columns < 1 || Children.Count == 0) return size;
            int rows = (Children.Count + Columns - 1) / Columns;
            double height = size.Height / rows;
            for (int i = 0; i < Children.Count; i++)
            {
                int col = i % Columns;
                double left = Boundary(size.Width, col);
                Children[i].Arrange(new Rect(left, i / Columns * height, Boundary(size.Width, col + 1) - left, height));
            }
            return size;
        }
    }

    private UniformGrid? resumeGrid;

    private UniformGrid HomeGrid()
    {
        var grid = new FeedGrid { Margin = Gap(right: -16) };
        Responsive(() => grid.Columns = HomeColumns);
        return grid;
    }
    private Video[] resumeItems = [];
    private bool feedMoved;

    private async Task Front(Feed data, CancellationToken token, bool preview = false)
    {
        if (results == null)
        {
            var body = new StackPanel { Margin = new Thickness(48, 8, 48, 48) };
            Page.Children.Add(body);
            Filters(body);
            TextBlock Heading(string text)
            {
                var label = Label(text, "H2");
                label.Margin = Gap(bottom: 16);
                return label;
            }
            var resume = new StackPanel { Visibility = Visibility.Collapsed };
            resume.Children.Add(Heading("Продолжить просмотр"));
            resumeGrid = HomeGrid();
            resume.Children.Add(resumeGrid);
            body.Children.Add(resume);
            body.Children.Add(Heading("Для вас"));
            results = HomeGrid();
            body.Children.Add(results);
        }
        Append(preview ? data with { Continuation = "" } : data);
        if (preview) return;
        prefs.FeedCache = System.Text.Json.JsonSerializer.Serialize(data);
        prefs.Save();
        var candidates = new List<Video>();
        string cursor = "";
        // History is paginated. Only fetch more when the first row is incomplete.
        for (int page = 0; page < 4; page++)
        {
            Feed recent;
            try { recent = await Catalog.Get("history", continuation: cursor, token: token); }
            catch (CatalogException) { break; }
            if (token.IsCancellationRequested) return;
            RememberHistory(recent.Items);
            candidates.AddRange(recent.Items.Where(v => v.Id.Length > 0 && Progress(v) is > 0 and < 90));
            if (candidates.DistinctBy(v => v.Id).Count() >= HomeColumns ||
                recent.Continuation == "" || recent.Continuation == cursor) break;
            cursor = recent.Continuation;
        }
        if (token.IsCancellationRequested) return;
        var recentItems = candidates.Concat(data.Items.Where(v => v.Id.Length > 0 && Progress(v) is > 0 and < 90))
            .DistinctBy(v => v.Id).ToArray();
        // History may arrive after the user has already left the first row.
        // Do not insert a row above the moving viewport or remove its duplicates.
        if (!feedMoved && Scroller.VerticalOffset == 0 && !wheelClock.IsRunning) resumeItems = recentItems;
        var previousLayout = (Width: -1d, Columns: 0);
        Responsive(() =>
        {
            var layout = (CardWidth, HomeColumns);
            if (layout == previousLayout) return;
            previousLayout = layout;
            ShowVideos();
        });
    }

    private int HomeColumns => Math.Max(1, (int)((ActualWidth - 2 * Edge + 16) / 306));

    private readonly Dictionary<string, Mark> accountResume = [];

    private void RememberHistory(IEnumerable<Video> items)
    {
        foreach (var video in items)
        {
            int length = Seconds(video);
            if (length <= 0 || video.Id == "") continue;
            double seconds = video.ResumeSeconds > 0 ? video.ResumeSeconds : length * video.Progress / 100d;
            if (seconds > 0) accountResume[video.Id] = new(seconds, length);
        }
    }

    private double Progress(Video item)
    {
        double progress = item.Progress;
        if (accountResume.TryGetValue(item.Id, out var account))
            progress = Math.Max(progress, account.Seconds * 100 / account.Duration);
        if (item.ResumeSeconds > 0)
        {
            int length = Seconds(item);
            if (length > 0) progress = Math.Max(progress, item.ResumeSeconds * 100 / length);
        }
        if (prefs.Resume.TryGetValue(item.Id, out var mark) && mark.Duration > 0)
            progress = Math.Max(progress, mark.Seconds * 100 / mark.Duration);
        return Math.Clamp(progress, 0, 100);
    }

    private void Open(Video item)
    {
        if (item.Id != "") Go(new("video", item.Id, item));
        else if (item.PlaylistId != "") Go(new("playlist", item.PlaylistId));
    }

    private FrameworkElement Card(Video item, bool related = false, bool transient = false)
    {
        if (knownTitles.Count < 200 && !knownTitles.Contains(item.Title)) knownTitles.Add(item.Title);
        bool home = route.Kind == "home" || route.Library || related;
        var card = new StackPanel { Cursor = Cursors.Hand, Background = Brushes.Transparent, Focusable = true };
        var preview = new Grid();
        var thumb = Block("Surface");
        if (related) thumb.CornerRadius = new CornerRadius(8);
        preview.Children.Add(thumb);
        if (item.Duration != "")
        {
            var time = new Border { Background = R<Brush>("TimeBg"), Padding = Gap(4, 0, 4), Margin = Gap(8, 8, 8, 8),
                CornerRadius = R<CornerRadius>("LabelRadius"), Child = Label(item.Duration, "Caption", "White"),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
            if (home)
            {
                time.Background = new SolidColorBrush(Color.FromArgb(204, 0, 0, 0));
                time.Padding = new Thickness(6, 0, 6, 0);
                time.CornerRadius = new CornerRadius(6);
                ((TextBlock)time.Child).FontSize = 13;
            }
            preview.Children.Add(time);
        }
        double progress = Progress(item);
        var bar = new Border { Height = D("ProgressHeight"),
            VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left };
        bar.SetResourceReference(BackgroundProperty, "Primary");
        preview.Children.Add(bar);
        var tools = Line();
        tools.HorizontalAlignment = HorizontalAlignment.Right;
        tools.VerticalAlignment = VerticalAlignment.Top;
        tools.Margin = Gap(8, 8, 8, 8);
        tools.Visibility = Visibility.Collapsed;
        preview.Children.Add(tools);
        var pressRing = new Border { BorderBrush = Brushes.White, BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(related ? 8 : 12), IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        preview.Children.Add(pressRing);
        card.RenderTransformOrigin = new Point(.5,.5);
        void Press(bool down)
        {
            pressRing.Visibility = down ? Visibility.Visible : Visibility.Collapsed;
            Theme.SetPressed(card, down);
        }
        card.MouseLeftButtonDown += (_, _) => { if (!tools.IsMouseOver) Press(true); };
        card.PreviewMouseLeftButtonUp += (_, _) => Press(false);
        card.MouseLeave += (_, _) => Press(false);
        card.Unloaded += (_, _) => Press(false);
        card.Children.Add(preview);
        var details = new DockPanel { Margin = Gap(top: 16) };
        var avatar = Block("Surface", D("AvatarSize"), D("AvatarSize"), true);
        if (item.Id != "")
        {
            avatar.VerticalAlignment = VerticalAlignment.Top;
            avatar.Margin = Gap(right: 8);
            details.Children.Add(avatar);
        }
        var lines = new StackPanel();
        var title = EmojiLabel(item.Title);
        title.TextWrapping = TextWrapping.Wrap;
        title.FontWeight = FontWeights.SemiBold;
        title.FontSize = 16;
        title.LineHeight = 24;
        title.MaxHeight = 48;
        title.Height = 48;
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        title.Margin = new Thickness(0, 0, 0, home ? 2 : 4);
        lines.Children.Add(title);
        var expanded = new System.Windows.Controls.Primitives.Popup
        {
            PlacementTarget = title, Placement = System.Windows.Controls.Primitives.PlacementMode.Relative,
            AllowsTransparency = true, IsHitTestVisible = false, VerticalOffset = -6, HorizontalOffset = -8
        };
        title.MouseEnter += (_, _) =>
        {
            if (wheelClock.IsRunning) return;
            var text = EmojiLabel(item.Title);
            text.FontSize = title.FontSize;
            text.FontWeight = title.FontWeight;
            text.LineHeight = title.LineHeight;
            text.TextWrapping = TextWrapping.Wrap;
            text.Width = title.ActualWidth;
            text.Measure(new Size(text.Width, double.PositiveInfinity));
            if (text.DesiredSize.Height <= title.MaxHeight) return;
            var box = Block("Surface");
            box.Padding = new Thickness(8,6,8,6);
            box.Child = text;
            expanded.Child = box;
            expanded.IsOpen = true;
            Fade(box, 0, 1, "MenuDuration");
        };
        title.MouseLeave += (_, _) => expanded.IsOpen = false;
        title.Unloaded += (_, _) => expanded.IsOpen = false;
        var channel = Label(item.Channel, "Caption", "TextSecondary");
        if (item.ChannelId != "")
        {
            void Channel(object sender, MouseButtonEventArgs e) { e.Handled = true; Go(new("channel", item.ChannelId)); }
            channel.MouseLeftButtonUp += Channel;
            avatar.MouseLeftButtonUp += Channel;
        }
        var meta = new DockPanel { HorizontalAlignment = HorizontalAlignment.Left };
        var suffix = Label(Video.Join(ShortViews(item.Views), ShortDate(item.Date)), "Caption", "TextSecondary");
        if (suffix.Text != "" && channel.Text != "") suffix.Text = " · " + suffix.Text;
        channel.FontSize = suffix.FontSize = 13;
        DockPanel.SetDock(suffix, Dock.Right);
        meta.Children.Add(suffix);
        meta.Children.Add(channel);
        lines.Children.Add(meta);
        details.Children.Add(lines);
        if (related)
        {
            card.Orientation = Orientation.Horizontal;
            preview.Width = 150;
            preview.VerticalAlignment = VerticalAlignment.Top;
            details.Width = 200;
            details.Margin = new Thickness(10,0,0,0);
            details.Children.Remove(avatar);
            title.FontSize = 14;
            title.LineHeight = 20;
            title.Height = double.NaN;
            title.MaxHeight = 40;
            lines.Children.Remove(meta);
            meta.Children.Clear();
            suffix.Text = Video.Join(ShortViews(item.Views), ShortDate(item.Date));
            suffix.Margin = new Thickness(0,2,0,0);
            lines.Children.Add(channel);
            lines.Children.Add(suffix);
        }
        card.Children.Add(details);
        var token = scope.Token;
        card.Loaded += (_, _) =>
        {
            int index = card.Parent is Panel panel ? panel.Children.IndexOf(card) : 0;
            Enter(card, index % HomeColumns);
            Pictures.Fill(thumb, item.Thumbnail, related ? 300 : 560, token);
            if (!related) Pictures.Fill(avatar, item.Avatar, 64, token, item.Channel);
        };
        void SizeCard()
        {
            card.Width = related ? 360 : route.Kind is "home" or "profile" ? double.NaN : CardWidth;
            double width = related ? 150 : CardWidth;
            double scale = VisualTreeHelper.GetDpi(this).DpiScaleY;
            preview.Height = Math.Round(width * D("ThumbRatio") * scale) / scale;
            if (!related) card.Height = preview.Height + details.Margin.Top + D("CardMetaHeight") + title.Margin.Bottom;
            bar.Width = width * progress / 100;
            if (home && progress > 0) bar.Width = Math.Min(width, Math.Max(6, bar.Width));
        }
        preview.SizeChanged += (_, _) =>
        {
            double radius = related ? 8 : 12;
            preview.Clip = new RectangleGeometry(new Rect(preview.RenderSize), radius, radius);
            if (progress > 0) bar.Width = Math.Min(preview.ActualWidth, Math.Max(home ? 6 : 0, preview.ActualWidth * progress / 100));
        };
        if (transient || related) SizeCard();
        else Responsive(SizeCard);
        void Highlight(bool hover)
        {
            Theme.Preview(thumb, hover);
            preview.Effect = hover ? new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 36, Opacity = .45, Direction = 270, ShadowDepth = 14 } : null;
            title.Opacity = home || hover ? 1 : .94;
            Panel.SetZIndex(card, hover ? 1 : 0);
            tools.Visibility = hover ? Visibility.Visible : Visibility.Collapsed;
        }
        CancellationTokenSource? hover = null;
        void StopHover()
        {
            hover?.Cancel();
            hover?.Dispose();
            hover = null;
        }
        card.MouseEnter += (_, _) =>
        {
            Highlight(true);
            if (wheelClock.IsRunning || item.Id == "" || token.IsCancellationRequested) return;
            StopHover();
            hover = CancellationTokenSource.CreateLinkedTokenSource(token);
            _ = PlayerResolver.Preload(item.Id, prefs.Quality, hover.Token);
        };
        card.MouseLeave += (_, _) => { Highlight(false); StopHover(); };
        card.Unloaded += (_, _) => StopHover();
        card.MouseLeftButtonUp += (_, e) => { if (!e.Handled && !tools.IsMouseOver && e.OriginalSource is not Button) { e.Handled = true; Open(item); } };
        card.KeyDown += (_, e) => { if (e.Key == Key.Enter && e.OriginalSource == card) Open(item); };
        var menu = new ContextMenu { Style = R<Style>("CardMenu") };
        menu.SetResourceReference(ForegroundProperty, "Text");
        void Option(string name, Action action, string? icon = null)
        {
            var option = new MenuItem { Header = name, Height = 36, Padding = new Thickness(12, 0, 12, 0) };
            option.Click += (_, _) => action();
            menu.Items.Add(option);
            if (icon == null) return;
            var quick = ButtonFor("", action, "IconButton", icon);
            quick.Height = quick.Width = 30;
            quick.Content = null;
            quick.ToolTip = name;
            quick.Background = R<Brush>("TimeBg");
            quick.Foreground = R<Brush>("White");
            quick.Margin = home ? new Thickness(6,0,0,0) : Gap(left: 4);
            if (home)
            {
                quick.Style = R<Style>("HomeQuick");
                Theme.SetIcon(quick, Geometry.Parse(icon == "clock"
                    ? "M4 12a8 8 0 1 0 16 0a8 8 0 1 0 -16 0 M12 8v4l3 2"
                    : "M4 7h16M4 12h10M4 17h10M18 13v8M14 17h8"));
            }
            if (icon == "clock") tools.Children.Insert(0, quick);
            else tools.Children.Add(quick);
        }
        if (item.Id != "")
        {
            Option("Добавить в очередь", () => Enqueue(item), "text_bullet_list_add");
            if (route.Kind == "later") laterIds.Add(item.Id);
            var index = menu.Items.Count;
            async void ChangeLater()
            {
                await ToggleLater(item);
                PaintLater();
            }
            void PaintLater()
            {
                bool saved = laterIds.Contains(item.Id);
                var quick = (Button)tools.Children[0];
                quick.SetResourceReference(BackgroundProperty, saved ? "Text" : "TimeBg");
                quick.SetResourceReference(ForegroundProperty, saved ? "Bg" : "White");
                ((MenuItem)menu.Items[index]).Header = quick.ToolTip = saved ? "Убрать из «Смотреть позже»" : "Смотреть позже";
            }
            Option("Смотреть позже", ChangeLater, "clock");
            PaintLater();
            card.MouseEnter += (_, _) => PaintLater();
            Option("Добавить в плейлист", () => ChoosePlaylist(item, card));
            Option("Скачать", () => Download(item));
        }
        Option("Копировать ссылку", () =>
        {
            try { Clipboard.SetText(item.Link); Notify("Ссылка скопирована"); }
            catch { Notify("Не удалось скопировать ссылку."); }
        });
        if (item.Id != "")
        {
            Option("Мини-плеер", () => StartMini(item));
            Option("Не интересует", () => HideItem(item, card, false));
            Option("Не рекомендовать канал", () => HideItem(item, card, true));
            Option("Пожаловаться", () => OpenBrowser(item.Link));
        }
        card.ContextMenu = menu;
        return card;
    }
}
