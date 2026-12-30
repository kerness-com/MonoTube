using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using static MonoTube.Elements;

namespace MonoTube;

public partial class AccountWindow
{
    private double HeroHeight => Math.Clamp(ActualHeight * D("HeroRatio"), D("HeroMinHeight"), D("HeroMaxHeight"));

    private async Task Front(Feed data, CancellationToken token)
    {
        if (data.Items.Length == 0)
        {
            var empty = Body();
            empty.Margin = new Thickness(Edge, S(64) + S(24), Edge, 0);
            empty.Children.Add(Label("Рекомендаций пока нет"));
            return;
        }
        var first = data.Items[0];
        var hero = new Grid { ClipToBounds = true };
        var photo = new Image { Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Right };
        hero.Children.Add(photo);
        hero.Children.Add(new Border { Background = R<Brush>("HeroShade") });
        hero.Children.Add(new Border { Background = R<Brush>("HeroBottom") });
        var panel = new StackPanel { Width = D("HeroWidth"), HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom };
        Responsive(() =>
        {
            hero.Height = HeroHeight;
            panel.Margin = new Thickness(Edge, 0, 0, S(32));
        });
        var title = Label(first.Title, "Hero", "White");
        title.TextWrapping = TextWrapping.Wrap;
        title.MaxHeight = D("TitleHeight");
        panel.Children.Add(title);
        var subtitle = Label(first.Byline, "Body", "White");
        subtitle.Margin = Gap(top: 12, bottom: 24);
        panel.Children.Add(subtitle);
        var buttons = Line(ButtonFor("Смотреть", () => Open(first), "PrimaryButton", "\uE768"));
        HeroActions(buttons, first);
        panel.Children.Add(buttons);
        hero.Children.Add(panel);
        Page.Children.Add(hero);
        _ = HeroImage(photo, first, token);
        var body = Body();
        var resume = new StackPanel();
        body.Children.Add(resume);
        Shelf(body, "Для вас", data.Items.Skip(1));
        var subs = new StackPanel();
        body.Children.Add(subs);
        var later = new StackPanel();
        body.Children.Add(later);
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

    private async Task HeroImage(Image photo, Video item, CancellationToken token)
    {
        var source = await Pictures.Load($"https://i.ytimg.com/vi/{item.Id}/maxresdefault.jpg", 1920, token);
        if (source == null || source.PixelWidth < 640)
            source = await Pictures.Load(item.Thumbnail, 1920, token);
        if (source == null || token.IsCancellationRequested) return;
        photo.Source = source;
        if (source.PixelWidth < 960)
        {
            photo.Stretch = Stretch.Uniform;
            photo.MaxWidth = source.PixelWidth;
            photo.MaxHeight = source.PixelHeight;
        }
        else photo.HorizontalAlignment = HorizontalAlignment.Stretch;
        Fade(photo, 0, 1);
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
            card.Margin = Gap(8, 8, 4, 8);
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
            var arrow = ButtonFor(direction < 0 ? "\uE76B" : "\uE76C",
                () => scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset + direction * scroll.ViewportWidth), "IconButton");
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
            RenderTransform = transform, RenderTransformOrigin = new Point(.5, .5), ToolTip = item.Title };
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
        title.MaxHeight = D("RegularHeight");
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
        card.MouseLeftButtonUp += (_, e) => { if (!e.Handled && !tools.IsMouseOver) { e.Handled = true; Open(item); } };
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
        return card;
    }
}
