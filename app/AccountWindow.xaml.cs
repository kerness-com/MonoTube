using System.IO;
using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using static MonoTube.Elements;

namespace MonoTube;

internal static class Elements
{
    internal static T R<T>(string key) => (T)Application.Current.FindResource(key);
    internal static double D(string key) => R<double>(key);
    internal static double S(int step) => step == 0 ? 0 : Math.Sign(step) * D("Space" + Math.Abs(step));
    internal static Thickness Gap(int left = 0, int top = 0, int right = 0, int bottom = 0) =>
        new(S(left), S(top), S(right), S(bottom));

    internal static TextBlock Label(string value, string style = "Body", string color = "Text")
    {
        var text = new TextBlock { Text = value, Style = R<Style>(style), TextTrimming = TextTrimming.CharacterEllipsis };
        text.SetResourceReference(TextBlock.ForegroundProperty, color);
        return text;
    }

    internal static Emoji.Wpf.TextBlock EmojiLabel(string value, string style = "Body", string color = "Text")
    {
        var text = new Emoji.Wpf.TextBlock { ColorBlend = false, ClipToBounds = true, Style = R<Style>(style), TextTrimming = TextTrimming.CharacterEllipsis, Text = value };
        text.SetResourceReference(TextBlock.ForegroundProperty, color);
        return text;
    }

    // Keep hyperlinks and seekable timecodes in the same wrapping paragraph.
    internal static void AppendEmoji(TextBlock block, string value)
    {
        int offset = 0;
        foreach (System.Text.RegularExpressions.Match match in Emoji.Wpf.EmojiData.MatchOne.Matches(value))
        {
            if (match.Index > offset) block.Inlines.Add(value[offset..match.Index]);
            block.Inlines.Add(new Emoji.Wpf.EmojiInline { Text = match.Value });
            offset = match.Index + match.Length;
        }
        if (offset < value.Length) block.Inlines.Add(value[offset..]);
    }

    internal static Button ButtonFor(string title, Action action, string style = "GhostButton", string? icon = null)
    {
        var button = new Button { Style = R<Style>(style), Content = title, Cursor = Cursors.Hand };
        if (icon != null) Theme.UseIcon(button, icon);
        button.Click += (_, _) => action();
        return button;
    }

    internal static StackPanel Line(params UIElement[] items)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var item in items) row.Children.Add(item);
        return row;
    }

    internal static void Fade(UIElement element, double from, double to, string timing = "PageDuration")
    {
        element.Opacity = to;
        element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(from, to, Theme.Motion(timing))
            { FillBehavior = FillBehavior.Stop, EasingFunction = R<IEasingFunction>("EaseOut") });
    }

    internal static Border Block(string key, double width = double.NaN, double height = double.NaN, bool circle = false)
    {
        var border = new Border { Width = width, Height = height,
            CornerRadius = circle ? new CornerRadius(width / 2) : R<CornerRadius>("CardRadius") };
        border.SetResourceReference(Border.BackgroundProperty, key);
        return border;
    }
}

internal sealed record Route(string Kind, string Id = "", Video? Video = null)
{
    internal bool Library => Kind is "history" or "liked" or "playlists" or "later" or "downloads" or "playlist";
    internal string Title => Kind switch
    {
        "history" => "История", "liked" => "Понравившиеся", "playlists" => "Плейлисты", "later" => "Смотреть позже", "downloads" => "Скачанные",
        "subscriptions" => "Подписки", "search" => $"Поиск «{Id}»", "settings" => "Настройки", _ => ""
    };
}

public partial class AccountWindow : Window
{
    private readonly Preferences prefs = Preferences.Load();
    private readonly Stack<Route> history = new();
    private readonly DispatcherTimer noticeTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private CancellationTokenSource scope = new();
    private Route route = new("home");
    private bool compact, loggedIn, fetching;
    private string more = "";
    private Panel? results;
    private readonly HashSet<string> displayed = [];
    private readonly List<Action> resize = [];
    private double Edge => route.Kind is "home" or "profile" or "settings" || route.Library ? 48 : ((Thickness)FindResource(compact ? "PageMarginCompact" : "PageMargin")).Left;
    private double CardWidth
    {
        get
        {
            double available = ActualWidth - 2 * Edge + 16;
            double columns = route.Kind is "home" or "profile" || route.Library ? HomeColumns : Math.Max(1, Math.Floor(available / 296));
            return Math.Max(1, Math.Floor(available / columns) - 16);
        }
    }

    public AccountWindow()
    {
        Theme.Apply(prefs.Theme);
        InitializeComponent();
        SourceInitialized += (_, _) => ((System.Windows.Interop.HwndSource)PresentationSource.FromVisual(this)).AddHook(MaximizeBounds);
        Page.MouseWheel += PageWheel;
        Scroller.IsVisibleChanged += (_, _) => StopWheel();
        Scroller.PreviewMouseDown += (_, _) => StopWheel();
        Scroller.PreviewTouchDown += (_, _) => StopWheel();
        PreviewKeyDown += (_, _) => StopWheel();
        noticeTimer.Tick += (_, _) => { noticeTimer.Stop(); Notice.Visibility = Visibility.Collapsed; };
        Loaded += (_, _) =>
        {
            NetworkChange.NetworkAvailabilityChanged += NetworkChanged;
            UpdateSize();
            RefreshAccount();
        };
        SizeChanged += (_, _) => UpdateSize();
        StateChanged += (_, _) =>
        {
            Theme.SetIcon(MaximizeButton, Geometry.Parse(WindowState == WindowState.Maximized
                ? "M8 8V4H20V16H16 M4 8H16V20H4Z" : "M6 5H18Q19 5 19 6V18Q19 19 18 19H6Q5 19 5 18V6Q5 5 6 5Z"));
        };
        Closing += (_, _) => { StopPlayer(); tracking.Wait(TimeSpan.FromSeconds(6)); };
        Closed += (_, _) =>
        {
            NetworkChange.NetworkAvailabilityChanged -= NetworkChanged;
            StopWheel();
            noticeTimer.Stop();
            scope.Cancel();
            StopPlayer();
            PlayerResolver.Clear();
        };
        MouseDown += (_, e) => { if (e.ChangedButton == MouseButton.XButton1) Back(); };
    }

    private void RefreshAccount()
    {
        loggedIn = SessionStore.Current.Load().Length > 0;
        SignIn.Visibility = loggedIn ? Visibility.Collapsed : Visibility.Visible;
        Scroller.Visibility = Actions.Visibility = Nav.Visibility = loggedIn ? Visibility.Visible : Visibility.Collapsed;
        history.Clear();
        if (loggedIn)
        {
            _ = Task.Run(ResolverWorker.Warm);
            Go(new("home"), false);
            _ = LoadAvatar();
        }
        else
        {
            scope.Cancel();
            StopPlayer();
            Page.Children.Clear();
            resize.Clear();
            Solid.Opacity = 1;
            Scrim.Visibility = Visibility.Collapsed;
            Offline.Visibility = Visibility.Collapsed;
        }
    }

    private int profileVersion;
    private async Task LoadAvatar()
    {
        int version = ++profileVersion;
        try
        {
            var profile = await Catalog.Get("profile");
            var image = await Pictures.Load(profile.Avatar, 64, default);
            if (loggedIn && version == profileVersion && image != null)
                Avatar.Fill = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
        }
        catch (CatalogException) { }
    }

    private void SignInClick(object sender, RoutedEventArgs e)
    {
        if (new LoginWindow { Owner = this }.ShowDialog() != true) return;
        StopPlayer();
        PlayerResolver.Clear();
        Pictures.Clear();
        if (loggedIn)
        {
            accountResume.Clear();
            prefs.Resume.Clear();
            prefs.Searches = [];
            prefs.Save();
            knownTitles.Clear();
            Query.Clear();
            Avatar.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "TextMuted");
        }
        RefreshAccount();
    }

    private void NetworkChanged(object? sender, NetworkAvailabilityEventArgs e) => Dispatcher.InvokeAsync(UpdateNetwork);
    private void UpdateNetwork() => Offline.Visibility = loggedIn && !NetworkInterface.GetIsNetworkAvailable()
        ? Visibility.Visible : Visibility.Collapsed;

    private void UpdateSize()
    {
        compact = ActualWidth < D("CompactAt");
        bool labels = ActualWidth >= 1216;
        double side = labels ? 388 : 144;
        SearchColumn.Width = new GridLength(Math.Clamp(ActualWidth - 96 - 2 * side, 0, 608));
        foreach (var (button, name) in new[] { (Home, "Главная"), (Subscriptions, "Подписки"), (LibraryTab, "Библиотека") })
        {
            button.Width = labels ? double.NaN : 44;
            button.Padding = labels ? new Thickness(14, 0, 14, 0) : default;
            button.Content = labels ? name : null;
            button.ToolTip = labels ? null : name;
        }
        LibraryTab.Margin = default;
        UpdateNav();
        foreach (var callback in resize.ToArray()) callback();
    }

    private void Responsive(Action update) { resize.Add(update); update(); }
    private void UpdateNav()
    {
        Nav.Visibility = loggedIn ? Visibility.Visible : Visibility.Collapsed;
        var active = route.Library ? LibraryTab : route.Kind == "home" ? Home : route.Kind == "subscriptions" ? Subscriptions : null;
        foreach (Button b in Nav.Children)
        {
            b.SetResourceReference(BorderBrushProperty, b == active ? "TransparentBrush" : "Surface2");
            b.FontWeight = b == active ? FontWeights.SemiBold : FontWeights.Normal;
            if (b == active) b.SetResourceReference(ForegroundProperty, "OnPrimary");
            else b.ClearValue(ForegroundProperty);
            b.SetResourceReference(BackgroundProperty, b == active ? "Primary" : "TransparentBrush");
        }
    }

    private void DragHeader(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2) Maximize(sender, e);
        else if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    private void Minimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Maximize(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void Exit(object sender, RoutedEventArgs e) => Close();
    private void NavigateClick(object sender, RoutedEventArgs e)
    {
        var tag = (string)((Button)sender).Tag;
        if (tag == "history" && !NetworkInterface.GetIsNetworkAvailable()) tag = "downloads";
        Go(new(tag == "brand" ? "home" : tag));
    }
    private void SettingsClick(object sender, RoutedEventArgs e) => Go(new("settings"));
    private void AccountClick(object sender, RoutedEventArgs e) => Go(new("profile"));

    private void Back()
    {
        if (history.TryPop(out var previous)) Go(previous, false);
        else if (loggedIn && route.Kind != "home") Go(new("home"), false);
    }

    private void Notify(string message)
    {
        Message.Text = message;
        Notice.Visibility = Visibility.Visible;
        Theme.Reveal(Notice, 160);
        noticeTimer.Stop();
        noticeTimer.Start();
    }

    private void Shortcut(object sender, KeyEventArgs e)
    {
        if (!loggedIn) return;
        if (captureKey != null)
        {
            e.Handled = true;
            if (!e.IsRepeat) captureKey(e.Key);
            return;
        }
        var key = MapShortcut(e.Key);
        if (sender == mini)
        {
            e.Handled = player?.HandleKey(key) == true;
            return;
        }
        if (e.Key == Key.Escape && Query.IsVisible) HideQuery();
        else if (key == Key.BrowserSearch) ShowQuery();
        else if (Keyboard.FocusedElement is TextBox or PasswordBox) return;
        else if (e.Key == Key.Escape && fullScreen) FullScreen();
        else if (e.Key == Key.Escape || (e.SystemKey == Key.Left && Keyboard.Modifiers == ModifierKeys.Alt)) Back();
        else if (player == null || !player.HandleKey(key)) return;
        e.Handled = true;
    }

    private void SearchClick(object sender, RoutedEventArgs e)
    {
        if (!Query.IsVisible) ShowQuery();
        else if (Query.Text.Trim() == "") ShowQuery();
        else Search(Query.Text);
    }

    private void ShowQuery()
    {
        Query.Visibility = Visibility.Visible;
        UpdateNav();
        Query.Focus();
        Query.SelectAll();
        Suggest(null, null);
    }

    private void HideQuery()
    {
        Hints.IsOpen = false;
        Keyboard.ClearFocus();
        UpdateNav();
    }

    private void Suggest(object? sender, TextChangedEventArgs? args)
    {
        if (!Query.IsVisible) return;
        Suggestions.Children.Clear();
        var names = prefs.Searches.Concat(knownTitles).Where(t => t.Contains(Query.Text.Trim(), StringComparison.CurrentCultureIgnoreCase))
            .Distinct().Take(6);
        foreach (var name in names)
        {
            var option = ButtonFor(name, () => Search(name));
            option.HorizontalContentAlignment = HorizontalAlignment.Left;
            option.Content = new TextBlock { Text = name, MaxWidth = D("CardWidth"), TextTrimming = TextTrimming.CharacterEllipsis };
            Suggestions.Children.Add(option);
        }
        Hints.IsOpen = Suggestions.Children.Count > 0;
    }

    private readonly List<string> knownTitles = [];
    private void QueryKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { e.Handled = true; Search(Query.Text); }
    }
    private void Search(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        text = text.Trim();
        prefs.Searches = prefs.Searches.Prepend(text).Distinct().Take(20).ToArray();
        prefs.Save();
        Go(new("search", text));
    }

    private void ResetFeed()
    {
        fetching = false;
        more = "";
        results = null;
        resumeGrid = null;
        resumeItems = [];
        feedMoved = false;
        displayed.Clear();
        feedCards.Clear();
        visibleLimit = BatchSize;
        remainingCards = false;
        loadedVideos.Clear();
        resize.Clear();
    }

    private async void Go(Route next, bool remember = true)
    {
        if (!loggedIn) return;
        if (remember && next != route) history.Push(route);
        if (next.Kind == "search") Query.Text = next.Id;
        else if (route.Kind == "search") Query.Clear();
        HideQuery();
        if (!restoring && mini == null && next.Kind != "video") StopPlayer();
        captureKey = null;
        transferList = null;
        route = next;
        scope.Cancel();
        scope.Dispose();
        scope = new();
        var token = scope.Token;
        filter = 0;
        ResetFeed();
        FinishEntrances();
        Page.Children.Clear();
        StopWheel();
        Scroller.ScrollToTop();
        bool home = next.Kind == "home";
        Scrim.Visibility = Visibility.Collapsed;
        Solid.BeginAnimation(OpacityProperty, null);
        Solid.Opacity = 1;
        Page.Margin = R<Thickness>("HeaderInset");
        UpdateNav();
        UpdateNetwork();
        Enter(Page);
        try
        {
            if (next.Kind == "profile") { await ShowProfile(token); return; }
            if (next.Kind == "settings") { Settings(); return; }
            if (next.Kind == "video") { await Watch(next.Video!, token); return; }
            if (next.Kind == "downloads") { DownloadsPage(); return; }
            Skeleton(home);
            if (home)
            {
                // Coalesce rapid navigation before building a whole cached feed on the dispatcher.
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                if (token.IsCancellationRequested) return;
            }
            if (home && prefs.FeedCache.Length > 0)
            {
                try
                {
                    var cached = System.Text.Json.JsonSerializer.Deserialize<Feed>(prefs.FeedCache);
                    if (cached != null)
                    {
                        Page.Children.Clear();
                        await Front(cached, token, preview: true);
                    }
                }
                catch { prefs.FeedCache = ""; }
            }
            var data = await Catalog.Get(next.Kind, next.Id, token: token);
            if (token.IsCancellationRequested) return;
            if (home)
            {
                // Never discard already visible cards when the network snapshot arrives.
                if (results == null) Page.Children.Clear();
                await Front(data, token);
            }
            else
            {
                Page.Children.Clear();
                var body = Body();
                Heading(body, next, data);
                if (next.Kind is "subscriptions" or "search" or "channel") Filters(body);
                results = new WrapPanel { Margin = Gap(right: -16) };
                body.Children.Add(results);
                Append(data);
                if (displayed.Count == 0 && more == "") body.Children.Add(Label("Здесь пока пусто", "Body", "TextSecondary"));
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (token.IsCancellationRequested) return;
            if (home && results != null && loadedVideos.Count > 0 && ex is CatalogException)
            {
                Notify("Не удалось обновить ленту");
                return;
            }
            Page.Children.Clear();
            CrashLog.Write($"page {next.Kind}", ex);
            resize.Clear();
            Page.Margin = R<Thickness>("HeaderInset");
            var body = Body();
            if (next.Library) Heading(body, next, new Feed());
            if (ex is CatalogException { Code: -3 })
                body.Children.Add(Line(Label("Срок сеанса истёк. "), ButtonFor("Войти", () => SignInClick(this, new()))));
            else body.Children.Add(Line(Label(ex is CatalogException { Code: -6 } ? "YouTube отклонил запрос." :
                "Не удалось загрузить страницу.", "Body", "Danger"), ButtonFor("Повторить", () => Go(next, false))));
        }
    }

    private StackPanel Body()
    {
        var body = new StackPanel();
        Responsive(() => body.Margin = new Thickness(Edge, route.Library || route.Kind is "profile" or "settings" ? 8 : 24, Edge, 48));
        Page.Children.Add(body);
        return body;
    }

    private void Skeleton(bool front)
    {
        var wrap = new WrapPanel { Margin = new Thickness(Edge, S(32), 0, 0) };
        for (int i = 0; i < (front ? 5 : 12); ++i)
        {
            var column = new StackPanel { Margin = Gap(right: 16, bottom: 32) };
            column.Children.Add(Block("Surface", CardWidth, CardWidth * D("ThumbRatio")));
            var lines = new StackPanel { Margin = Gap(left: 12) };
            lines.Children.Add(Block("Surface", CardWidth - S(64), S(16)));
            var second = Block("Surface", CardWidth / 2, S(12));
            second.Margin = Gap(top: 8);
            second.HorizontalAlignment = HorizontalAlignment.Left;
            lines.Children.Add(second);
            var row = Line(Block("Surface", S(32), S(32), true), lines);
            row.Margin = Gap(top: 12);
            column.Children.Add(row);
            wrap.Children.Add(column);
        }
        Page.Children.Add(wrap);
    }

    private void Heading(StackPanel body, Route next, Feed data)
    {
        if (next.Kind == "channel")
        {
            if (data.Banner != "")
            {
                var banner = Block("Surface", height: D("BannerHeight"));
                Pictures.Fill(banner, data.Banner, 2000, scope.Token);
                body.Children.Add(banner);
            }
            var avatar = Block("Surface", D("ChannelSize"), D("ChannelSize"), true);
            Pictures.Fill(avatar, data.Avatar, 192, scope.Token, data.Title);
            var name = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = Gap(24, 0, 24), MaxWidth = D("HeroWidth") };
            name.Children.Add(EmojiLabel(data.Title, "H1"));
            name.Children.Add(Label(data.Subscribers, "Body", "TextSecondary"));
            var info = Line(avatar, name);
            ChannelAction(info, next.Id, data);
            info.Margin = Gap(top: 24, bottom: 32);
            body.Children.Add(info);
        }
        else if (next.Library && next.Kind != "playlist")
        {
            var tabs = Line();
            tabs.Margin = Gap(bottom: 24);
            foreach (string kind in new[] { "history", "liked", "playlists", "later", "downloads" })
            {
                var tab = new Route(kind);
                var button = ButtonFor(tab.Title, () => Go(tab), next.Kind == kind ? "ActiveChip" : "HomeChip");
                button.Margin = Gap(right: 8);
                tabs.Children.Add(button);
            }
            body.Children.Add(tabs);
            var heading = EmojiLabel(next.Title, "H2");
            heading.Margin = Gap(bottom: 16);
            body.Children.Add(heading);
        }
        else
        {
            var title = EmojiLabel(next.Title == "" ? data.Title : next.Title, "H1");
            title.Margin = Gap(bottom: 24);
            body.Children.Add(title);
        }
    }

    private void Append(Feed data)
    {
        if (results == null) return;
        more = data.Continuation;
        if (route.Kind == "history") RememberHistory(data.Items);
        foreach (var item in data.Items)
        {
            if (!displayed.Add(item.Id.Length > 0 ? item.Id : "/" + item.PlaylistId)) continue;
            loadedVideos.Add(item);
        }
        ShowVideos();
    }

    private async void Scrolled(object sender, ScrollChangedEventArgs e)
    {
        if (e.OriginalSource != Scroller) return;
        if (e.VerticalChange != 0) FinishEntrances();
        if (e.VerticalChange > 0 && results != null) feedMoved = true;
        if (fetching || results == null || Scroller.ScrollableHeight - Scroller.VerticalOffset > CardWidth) return;
        if (remainingCards)
        {
            visibleLimit += BatchSize;
            ShowVideos();
            return;
        }
        if (more == "") return;
        fetching = true;
        var token = scope.Token;
        try
        {
            string previous = more;
            var data = await Catalog.Get(route.Kind, route.Id, more, token);
            if (token.IsCancellationRequested) return;
            visibleLimit = Math.Max(visibleLimit, results.Children.Count + BatchSize);
            Append(data);
            if (previous == more) more = "";
        }
        catch { if (!token.IsCancellationRequested) Notify("Не удалось загрузить продолжение ленты."); }
        finally { if (!token.IsCancellationRequested) fetching = false; }
    }
}
