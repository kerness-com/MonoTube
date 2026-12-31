using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using static MonoTube.Elements;

namespace MonoTube;

public partial class AccountWindow
{
    private Task Front(Feed data, CancellationToken token)
    {
        var body = Body();
        Filters(body);
        results = new WrapPanel { Margin = Gap(right: -16) };
        body.Children.Add(results);
        Append(data);
        return Task.CompletedTask;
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
        var card = new StackPanel { Cursor = Cursors.Hand, Background = Brushes.Transparent, Focusable = true };
        var preview = new Grid { RenderTransform = transform, RenderTransformOrigin = new Point(.5, .5) };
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
        card.Children.Add(preview);
        var details = new DockPanel { Margin = Gap(top: 12), Height = D("CardMetaHeight") };
        var avatar = Block("Surface", D("AvatarSize"), D("AvatarSize"), true);
        if (item.Id != "")
        {
            avatar.VerticalAlignment = VerticalAlignment.Top;
            avatar.Margin = Gap(right: 12);
            details.Children.Add(avatar);
        }
        var lines = new StackPanel();
        var title = Label(item.Title);
        title.TextWrapping = TextWrapping.Wrap;
        title.FontWeight = FontWeights.SemiBold;
        title.FontSize = 15;
        title.LineHeight = 20;
        title.MaxHeight = 40;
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
        var meta = new DockPanel { HorizontalAlignment = HorizontalAlignment.Left };
        var suffix = Label(Video.Join(ShortViews(item.Views), ShortDate(item.Date)), "Caption", "TextSecondary");
        if (suffix.Text != "" && channel.Text != "") suffix.Text = " · " + suffix.Text;
        channel.FontSize = suffix.FontSize = 13;
        DockPanel.SetDock(suffix, Dock.Right);
        meta.Children.Add(suffix);
        meta.Children.Add(channel);
        lines.Children.Add(meta);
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
            preview.Effect = hover ? new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, Opacity = .4 } : null;
            title.Opacity = hover ? 1 : .94;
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
        void Option(string name, Action action, string icon, bool shortcut = false)
        {
            var symbol = new System.Windows.Shapes.Path { Width = 20, Height = 20, Stretch = Stretch.Uniform,
                Data = R<Geometry>("Icon." + icon), Margin = Gap(right: 12) };
            symbol.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Text");
            var option = new MenuItem { Header = Line(symbol, Label(name, "Caption")) };
            option.Click += (_, _) => action();
            menu.Items.Add(option);
            if (!shortcut) return;
            var quick = ButtonFor("", action, "IconButton", icon);
            quick.Height = quick.Width = 30;
            quick.Content = null;
            quick.ToolTip = name;
            quick.Background = R<Brush>("TimeBg");
            quick.Foreground = R<Brush>("White");
            quick.Margin = Gap(left: 4);
            tools.Children.Add(quick);
        }
        if (item.Id != "")
        {
            Option("Добавить в очередь", () => Enqueue(item), "text_bullet_list_add", true);
            Option("Смотреть позже", () => SaveItem(item), "clock", true);
            Option("Добавить в плейлист", () => ChoosePlaylist(item, card), "add");
            Option("Скачать", () => Download(item), "arrow_download");
            Option("Мини-плеер", () => StartMini(item), "picture_in_picture");
            Option("Не интересует", () => HideItem(item, card, false), "eye_off");
            Option("Не рекомендовать канал", () => HideItem(item, card, true), "dismiss_circle");
            Option("Пожаловаться", () => OpenBrowser(item.Link), "dismiss");
        }
        Option("Поделиться", () =>
        {
            try { Clipboard.SetText(item.Link); Notify("Ссылка скопирована"); }
            catch { Notify("Не удалось скопировать ссылку."); }
        }, "link");
        card.ContextMenu = menu;
        return card;
    }
}
