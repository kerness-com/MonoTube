using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using static MonoTube.Elements;

namespace MonoTube;

public partial class AccountWindow
{
    private async Task Front(Feed data, CancellationToken token)
    {
        if (data.Items.Length == 0)
        {
            var empty = Body();
            empty.Margin = new Thickness(Edge, S(24), Edge, 0);
            empty.Children.Add(Label("Рекомендаций пока нет"));
            return;
        }
        var body = Body();
        var resume = new StackPanel();
        body.Children.Add(resume);
        Shelf(body, "Для вас", data.Items.Take(8));
        var subs = new StackPanel();
        body.Children.Add(subs);
        var later = new StackPanel();
        body.Children.Add(later);
        results = new WrapPanel { Margin = Gap(right: -16) };
        body.Children.Add(results);
        Append(data);
        async Task AddShelf(Panel host, string title, string kind)
        {
            try
            {
                var feed = await Catalog.Get(kind, token: token);
                if (!token.IsCancellationRequested)
                    Shelf(host, title, kind == "history" ? feed.Items.Where(v => Progress(v) is > 0 and < 98) : feed.Items);
            }
            catch (CatalogException) { if (!token.IsCancellationRequested) Notify("Не удалось загрузить раздел «" + title + "»."); }
        }
        await Task.WhenAll(AddShelf(resume, "Продолжить просмотр", "history"),
            AddShelf(subs, "Новое из подписок", "subscriptions"), AddShelf(later, "Смотреть позже", "later"));
    }

    private void Shelf(Panel parent, string heading, IEnumerable<Video> items)
    {
        var entries = items.Take(32).ToArray();
        if (entries.Length == 0) return;
        var label = Label(heading, "H2");
        label.Margin = Gap(bottom: 8);
        parent.Children.Add(label);
        var row = Line();
        var scroll = new ScrollViewer { Content = row, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.HorizontalOnly };
        var area = new Grid { Margin = Gap(-8, 0, -8, 32) };
        area.Children.Add(scroll);
        foreach (var video in entries)
        {
            var card = Card(video);
            card.Margin = Gap(8, 8, 8, 8);
            row.Children.Add(card);
        }
        scroll.PreviewMouseWheel += (_, e) =>
        {
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset - e.Delta);
            else Scroller.ScrollToVerticalOffset(Scroller.VerticalOffset - e.Delta);
            e.Handled = true;
        };
        foreach (int direction in new[] { -1, 1 })
        {
            var arrow = ButtonFor("",
                () => scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset + direction * scroll.ViewportWidth), "IconButton");
            Theme.UseIcon(arrow, direction < 0 ? "chevron_left" : "chevron_right");
            arrow.HorizontalAlignment = direction < 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            arrow.Background = R<Brush>("TimeBg");
            arrow.Foreground = R<Brush>("White");
            arrow.Visibility = Visibility.Hidden;
            arrow.Margin = Gap(bottom: 64);
            area.Children.Add(arrow);
            void Show() => arrow.Visibility = area.IsMouseOver && (direction < 0 ? scroll.HorizontalOffset > 0 :
                scroll.HorizontalOffset < scroll.ScrollableWidth) ? Visibility.Visible : Visibility.Hidden;
            area.MouseEnter += (_, _) => Show();
            area.MouseLeave += (_, _) => Show();
            scroll.ScrollChanged += (_, _) => Show();
        }
        parent.Children.Add(area);
    }

    private int Progress(Video item) => prefs.Resume.TryGetValue(item.Id, out var mark) && mark.Duration > 0
        ? (int)Math.Clamp(mark.Seconds * 100 / mark.Duration, 0, 100) : Math.Clamp(item.Progress, 0, 100);

    private void Open(Video item)
    {
        if (item.Id != "") Go(new("video", item.Id, item));
        else if (item.PlaylistId != "") Go(new("playlist", item.PlaylistId));
    }

    private FrameworkElement Card(Video item)
    {
        if (knownTitles.Count < 200 && !knownTitles.Contains(item.Title)) knownTitles.Add(item.Title);
        var transform = new ScaleTransform();
        var card = new StackPanel { Cursor = Cursors.Hand, Background = Brushes.Transparent, Focusable = true,
            RenderTransform = transform, RenderTransformOrigin = new Point(.5, .5) };
        var preview = new Grid();
        var thumb = Block("Surface");
        preview.Children.Add(thumb);
        if (item.Duration != "")
        {
            var time = new Border { Background = R<Brush>("TimeBg"), Padding = Gap(4, 0, 4), Margin = Gap(8, 8, 8, 8),
                CornerRadius = R<CornerRadius>("LabelRadius"), Child = Label(item.Duration, "Caption", "White"),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
            preview.Children.Add(time);
        }
        int progress = Progress(item);
        var bar = new Border { Background = R<Brush>("White"), Height = D("ProgressHeight"),
            VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left };
        preview.Children.Add(bar);
        var tools = Line();
        tools.HorizontalAlignment = HorizontalAlignment.Right;
        tools.VerticalAlignment = VerticalAlignment.Top;
        tools.Margin = Gap(8, 8, 8, 8);
        tools.Visibility = Visibility.Collapsed;
        preview.Children.Add(tools);
        card.Children.Add(preview);
        var details = new DockPanel { Margin = Gap(top: 12), Height = D("CardMetaHeight") };
        var avatar = Block("Surface", D("AvatarSize"), D("AvatarSize"), true);
        if (item.Avatar != "")
        {
            avatar.VerticalAlignment = VerticalAlignment.Top;
            avatar.Margin = Gap(right: 12);
            details.Children.Add(avatar);
        }
        var lines = new StackPanel();
        var title = Label(item.Title);
        title.TextWrapping = TextWrapping.Wrap;
        title.Height = 48;
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        title.Margin = Gap(bottom: 4);
        lines.Children.Add(title);
        var channel = Label(item.Channel, "Caption", "TextSecondary");
        if (item.ChannelId != "")
        {
            void Channel(object sender, MouseButtonEventArgs e) { e.Handled = true; Go(new("channel", item.ChannelId)); }
            channel.MouseLeftButtonUp += Channel;
            avatar.MouseLeftButtonUp += Channel;
        }
        lines.Children.Add(channel);
        lines.Children.Add(Label(item.Metadata, "Caption", "TextSecondary"));
        details.Children.Add(lines);
        card.Children.Add(details);
        var token = scope.Token;
        card.Loaded += (_, _) =>
        {
            Pictures.Fill(thumb, item.Thumbnail, 560, token);
            Pictures.Fill(avatar, item.Avatar, 64, token);
        };
        Responsive(() =>
        {
            card.Width = CardWidth;
            preview.Height = CardWidth * D("ThumbRatio");
            bar.Width = CardWidth * progress / 100;
        });
        void Zoom(bool hover)
        {
            Panel.SetZIndex(card, hover ? 1 : 0);
            tools.Visibility = hover ? Visibility.Visible : Visibility.Collapsed;
            var animation = new DoubleAnimation(hover ? D("CardScale") : 1, Theme.Motion("HoverDuration"))
                { EasingFunction = R<IEasingFunction>("EaseOut") };
            transform.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
            transform.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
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
            Zoom(true);
            if (item.Id == "" || token.IsCancellationRequested) return;
            StopHover();
            hover = CancellationTokenSource.CreateLinkedTokenSource(token);
            _ = PlayerResolver.Preload(item.Id, prefs.Quality, hover.Token);
        };
        card.MouseLeave += (_, _) => { Zoom(false); StopHover(); };
        card.Unloaded += (_, _) => StopHover();
        card.MouseLeftButtonUp += (_, e) => { if (!e.Handled && !tools.IsMouseOver && e.OriginalSource is not Button) { e.Handled = true; Open(item); } };
        card.KeyDown += (_, e) => { if (e.Key == Key.Enter && e.OriginalSource == card) Open(item); };
        var menu = new ContextMenu { Padding = Gap(8, 8, 8, 8) };
        menu.SetResourceReference(BackgroundProperty, "Surface");
        menu.SetResourceReference(ForegroundProperty, "Text");
        menu.Opened += (_, _) => Fade(menu, 0, 1, "MenuDuration");
        void Option(string name, Action action, string? icon = null)
        {
            var option = new MenuItem { Header = name, Padding = Gap(12, 8, 12, 8) };
            option.Click += (_, _) => action();
            menu.Items.Add(option);
            if (icon == null) return;
            var quick = ButtonFor(icon, action, "IconButton");
            quick.ToolTip = name;
            quick.Background = R<Brush>("TimeBg");
            quick.Foreground = R<Brush>("White");
            quick.Margin = Gap(left: 4);
            tools.Children.Add(quick);
        }
        if (item.Id != "")
        {
            CardActions(item, card, Option);
            Option("Открыть в мини-плеере", () => StartMini(item));
        }
        Option("Копировать ссылку", () =>
        {
            try { Clipboard.SetText(item.Link); Notify("Ссылка скопирована"); }
            catch { Notify("Не удалось скопировать ссылку."); }
        });
        card.ContextMenu = menu;
        var options = ButtonFor("", () => { menu.PlacementTarget = card; menu.IsOpen = true; }, "IconButton");
        Theme.UseIcon(options, "more_vertical");
        options.ToolTip = "Меню";
        options.VerticalAlignment = VerticalAlignment.Top;
        DockPanel.SetDock(options, Dock.Right);
        details.Children.Insert(0, options);
        return card;
    }
}
