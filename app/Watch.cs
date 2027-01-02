using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Net.Http;
using System.Text.Json;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using static MonoTube.Elements;

namespace MonoTube;

public partial class AccountWindow
{
    private static readonly HttpClient DislikeApi = new() { Timeout = TimeSpan.FromSeconds(8) };
    private PlayerView? player;
    private Grid? viewport;
    private Window? mini;
    private bool fullScreen;
    private Action? toggleTheater;
    private WindowState previousState;
    private ResizeMode previousResize;
    private Video? playing;
    private DateTime lastSave;
    private StackPanel? queuePanel;
    private void UpdateQueuePanel()
    {
        if (queuePanel == null) return;
        queuePanel.Children.Clear();
        foreach (var item in queue.Take(12))
        {
            var card = Card(item, related: true);
            card.Margin = Gap(bottom: 12);
            queuePanel.Children.Add(card);
        }
        if (queue.Count == 0)
            queuePanel.Children.Add(Label("Очередь пуста", "Caption", "TextSecondary"));
    }

    private async Task LoadDislikes(Button button, string videoId, CancellationToken token)
    {
        try
        {
            using var response = await DislikeApi.GetAsync(
                "https://returnyoutubedislikeapi.com/votes?videoId=" + Uri.EscapeDataString(videoId), token);
            if (!response.IsSuccessStatusCode) return;
            await using var stream = await response.Content.ReadAsStreamAsync(token);
            using var json = await JsonDocument.ParseAsync(stream, cancellationToken: token);
            if (!json.RootElement.TryGetProperty("dislikes", out var value)) return;
            long count = value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number)
                ? number : 0;
            string text = count >= 1_000_000 ? (count / 1_000_000d).ToString("0.#", CultureInfo.InvariantCulture) + " млн"
                : count >= 1_000 ? (count / 1_000d).ToString("0.#", CultureInfo.InvariantCulture) + " тыс."
                : count.ToString(CultureInfo.InvariantCulture);
            await Dispatcher.InvokeAsync(() => button.Content = text);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch { }
    }

    private async Task Watch(Video item, CancellationToken token)
    {
        var columns = new Grid { Margin = new Thickness(48, 8, 48, 48) };
        columns.ColumnDefinitions.Add(new());
        columns.ColumnDefinitions.Add(new() { Width = new GridLength(384) });
        var main = new StackPanel();
        columns.RowDefinitions.Add(new() { Height = GridLength.Auto });
        columns.RowDefinitions.Add(new() { Height = GridLength.Auto });
        var side = new StackPanel();
        var queueTitle = Label("Очередь просмотра", "H2");
        queueTitle.Margin = Gap(bottom: 16);
        queuePanel = new StackPanel();
        queuePanel.Children.Add(Label("Очередь пуста", "Caption", "TextSecondary"));
        side.Children.Add(queueTitle);
        side.Children.Add(queuePanel);
        UpdateQueuePanel();
        var relatedTitle = Label("Похожие", "H2");
        relatedTitle.Margin = Gap(bottom: 16);
        var separator = Block("BorderBrush", height: 1);
        separator.Margin = Gap(top: 20, bottom: 20);
        side.Children.Add(separator);
        side.Children.Add(relatedTitle);
        var relatedGrid = new WrapPanel();
        side.Children.Add(relatedGrid);
        Grid.SetColumn(side, 1);
        columns.Children.Add(main);
        columns.Children.Add(side);
        Page.Children.Add(columns);

        var frame = new Grid { Background = R<Brush>("VideoBlack") };
        var surround = new Grid();
        surround.Children.Add(frame);
        main.Children.Add(surround);
        viewport = frame;
        bool wide = false;
        void LayoutVideo()
        {
            double sidebar = wide ? 0 : 384;
            columns.ColumnDefinitions[1].Width = new GridLength(sidebar);
            Grid.SetRow(side, wide ? 1 : 0);
            Grid.SetColumn(side, wide ? 0 : 1);
            side.Margin = wide ? Gap(top: 24, right: -16) : Gap(left: 24);
            relatedGrid.ItemWidth = wide ? 376 : 360;
            double width = Math.Max(0, Root.ActualWidth - 96 - sidebar);
            frame.Height = wide ? Math.Max(1, Root.ActualHeight - 160) : width * 9 / 16;
            frame.Clip = new RectangleGeometry(new Rect(0,0,width,frame.Height),12,12);
        }
        Responsive(LayoutVideo);
        toggleTheater = () =>
        {
            if (token.IsCancellationRequested || fullScreen || mini != null) return;
            wide = !wide;
            LayoutVideo();
            Scroller.ScrollToTop();
        };
        if (restoring && player != null)
        {
            restoring = false;
            frame.Children.Add(player);
        }
        else BeginPlayback(item, frame);
        var name = EmojiLabel(item.Title, "H2");
        name.FontWeight = FontWeights.Bold;
        name.TextWrapping = TextWrapping.Wrap;
        name.Margin = new Thickness(0,20,0,12);
        main.Children.Add(name);
        var sponsorBlock = new Border
        {
            Margin = Gap(bottom: 12),
            Padding = Gap(12),
            CornerRadius = R<CornerRadius>("PanelRadius"),
            Background = R<Brush>("Surface")
        };
        var sponsorText = Label("Сэкономлено на спонсорах: 0 мин", "Caption");
        sponsorBlock.Child = sponsorText;
        main.Children.Add(sponsorBlock);
        if (player != null)
        {
            double savedSeconds = 0;
            player.SponsorSaved += seconds =>
            {
                savedSeconds = Math.Max(0, savedSeconds + seconds);
                Dispatcher.InvokeAsync(() => sponsorText.Text =
                    $"Сэкономлено на спонсорах: {Math.Round(savedSeconds / 60d, 1).ToString(System.Globalization.CultureInfo.InvariantCulture)} мин");
            };
        }
        var copy = ButtonFor("Копировать ссылку", () =>
        {
            try { Clipboard.SetText(item.Link); Notify("Ссылка скопирована"); }
            catch { Notify("Не удалось скопировать ссылку"); }
        }, "PillButton");
        copy.Height = 36;
        if (item.Local)
        {
            main.Children.Add(copy);
            return;
        }
        Feed data;
        try { data = await Catalog.Get("video", item.Id, token: token); }
        catch
        {
            if (!token.IsCancellationRequested) Notify("Не удалось загрузить описание и похожие видео.");
            return;
        }
        if (token.IsCancellationRequested) return;
        var related = data.Items.Where(v => v.Id.Length > 0 && v.Id != item.Id)
            .DistinctBy(v => v.Id).ToArray();
        var suggestions = related.Where(v => Progress(v) < 90).ToArray();
        nextRelated = suggestions.FirstOrDefault(v => v.Id.Length > 0 && v.Id != item.Id);
        UpdateTransport();
        player?.SetSuggestions(suggestions, Open, token);
        if (data.Title.Length != 0) name.Text = data.Title;
        var channelId = data.ChannelId.StartsWith("UC", StringComparison.Ordinal) ? data.ChannelId : item.ChannelId;
        var avatar = Block("Surface", 36, 36, true);
        Pictures.Fill(avatar, data.Avatar == "" ? item.Avatar : data.Avatar, 80, token, data.Channel == "" ? item.Channel : data.Channel);
        var info = new StackPanel { Margin = new Thickness(8,0,20,0), VerticalAlignment = VerticalAlignment.Center, MaxWidth = 210 };
        var channelName = EmojiLabel(data.Channel == "" ? item.Channel : data.Channel, "Caption");
        channelName.FontWeight = FontWeights.Bold;
        info.Children.Add(channelName);
        var subscribers = Label(data.Subscribers, "Caption", "TextSecondary");
        subscribers.FontSize = 13;
        subscribers.Margin = new Thickness(0,2,0,0);
        info.Children.Add(subscribers);
        var person = Line(avatar, info);
        if (channelId != "")
        {
            person.Cursor = Cursors.Hand;
            person.Background = Brushes.Transparent;
            person.MouseLeftButtonUp += (_, args) => { args.Handled = true; Go(new("channel", channelId)); };
        }
        var channel = Line(person);
        string rating = data.Rating.ToLowerInvariant();
        var paints = new List<Action>();
        void AddAction(Panel parent, string label, string kind, string id)
        {
            var button = ButtonFor(label, () => { }, kind == "subscribe" ? "ActiveChip" : "PillButton");
            button.Height = 36;
            if (kind == "dislike") button.Content = "…";
            if (kind != "subscribe")
            {
                const string like = "M7 10v10H4V10zM7 10l4-7c2 0 3 1 2 4l-.5 2H19a2 2 0 0 1 2 2l-2 7a2 2 0 0 1-2 2H7";
                var icon = Geometry.Parse(kind == "saveLater" ? "M4 12a8 8 0 1 0 16 0a8 8 0 1 0 -16 0 M12 8v4l3 2" : like);
                if (kind == "dislike")
                {
                    icon = icon.Clone();
                    icon.Transform = new RotateTransform(180,12,12);
                }
                Theme.SetIcon(button, icon);
                if (label.Length == 0) button.Content = null;
            }
            System.Windows.Automation.AutomationProperties.SetName(button, kind switch
            { "like" => "Нравится", "dislike" => "Не нравится", _ => label });
            button.Margin = kind == "subscribe" ? default : Gap(right: 8);
            bool subscribed = data.Subscribed == true;
            void Paint()
            {
                bool active = kind switch
                {
                    "subscribe" => !subscribed,
                    "saveLater" => laterIds.Contains(item.Id),
                    _ => rating == kind
                };
                if (active) button.Background = Brushes.White;
                else button.SetResourceReference(BackgroundProperty, "Surface2");
                if (active) button.Foreground = Brushes.Black;
                else button.SetResourceReference(ForegroundProperty, "Text");
                if (kind == "subscribe") button.Content = subscribed ? "Вы подписаны" : label;
            }
            paints.Add(Paint);
            Paint();
            if (kind == "dislike")
            {
                _ = LoadDislikes(button, id, token);
            }
            button.Click += async (_, _) =>
            {
                button.IsEnabled = false;
                try
                {
                    if (kind == "saveLater") await ToggleLater(item);
                    else if (kind == "subscribe")
                    {
                        await Catalog.Get(subscribed ? "unsubscribe" : kind, id, token: token);
                        subscribed = !subscribed;
                        Notify(subscribed ? "Вы подписаны" : "Подписка отменена");
                    }
                    else
                    {
                        bool remove = rating == kind;
                        await Catalog.Get(remove ? "removeLike" : kind, id, token: token);
                        rating = remove ? "" : kind;
                        if (rating == "like") Theme.Like(button);
                        Notify(remove ? "Оценка снята" : "Оценка сохранена");
                    }
                    foreach (var paint in paints) paint();
                }
                catch (OperationCanceledException) { }
                catch { Notify("Не удалось выполнить действие «" + label + "»"); }
                finally { button.IsEnabled = true; }
            };
            parent.Children.Add(button);
        }
        if (channelId != "") AddAction(channel, "Подписаться", "subscribe", channelId);
        var toolbar = Line();
        toolbar.VerticalAlignment = VerticalAlignment.Center;
        AddAction(toolbar, data.Likes, "like", item.Id);
        AddAction(toolbar, "", "dislike", item.Id);
        AddAction(toolbar, "Позже", "saveLater", item.Id);
        var miniButton = ButtonFor("Мини-плеер", ToggleMini, "PillButton");
        Theme.SetIcon(miniButton, Geometry.Parse("M5 5H19Q21 5 21 7V17Q21 19 19 19H5Q3 19 3 17V7Q3 5 5 5Z M12 12H19V17H12Z"));
        copy.Margin = Gap(right: 8);
        toolbar.Children.Add(copy);
        toolbar.Children.Add(miniButton);
        var controls = new Grid();
        controls.RowDefinitions.Add(new() { Height = GridLength.Auto });
        controls.RowDefinitions.Add(new() { Height = GridLength.Auto });
        channel.HorizontalAlignment = HorizontalAlignment.Left;
        controls.Children.Add(channel);
        controls.Children.Add(toolbar);
        controls.SizeChanged += (_, _) =>
        {
            bool wrap = channel.DesiredSize.Width + toolbar.DesiredSize.Width + 8 > controls.ActualWidth;
            toolbar.HorizontalAlignment = wrap ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            toolbar.Margin = wrap ? Gap(top: 8) : default;
            Grid.SetRow(toolbar, wrap ? 1 : 0);
        };
        main.Children.Add(controls);
        var box = Block("Surface");
        box.Padding = new Thickness(16);
        box.Margin = Gap(top: 20);
        box.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
        box.BorderThickness = new Thickness(1);
        var content = new StackPanel();
        box.Child = content;
        main.Children.Add(box);
        var stats = Label(Video.Join(data.Views == "" ? item.Views : data.Views, data.Date == "" ? item.Date : data.Date), "Caption");
        stats.FontWeight = FontWeights.Bold;
        content.Children.Add(stats);
        if (data.Description.Length > 0) content.Children.Add(DescriptionBlock(data.Description));
        var moreActions = new ContextMenu();
        void Entry(string title, Action action)
        {
            var row = new MenuItem { Header = title };
            row.Click += (_, _) => action();
            moreActions.Items.Add(row);
        }
        Entry("Добавить в плейлист", () => ChoosePlaylist(item, box));
        Entry("Скачать", () => Download(item));
        Entry("Открыть в браузере", () => OpenBrowser(item.Link));
        box.ContextMenu = moreActions;
        if (data.CommentsToken.Length > 0) Comments(main, item.Id, data.CommentsToken, token);
        foreach (var video in related.Take(24))
        {
            var card = Card(video, related: true);
            card.Margin = Gap(bottom: 12);
            relatedGrid.Children.Add(card);
        }
    }

    private DockPanel DescriptionBlock(string valueText)
    {
        var description = EmojiLabel("", "Caption");
        description.TextWrapping = TextWrapping.Wrap;
        description.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        description.LineHeight = 22;
        description.Visibility = Visibility.Collapsed;
        int offset = 0;
        foreach (System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(
            valueText, @"https?://[^\s<>]+|\b(?:\d{1,2}:)?\d{1,2}:[0-5]\d\b"))
        {
            AppendEmoji(description, valueText[offset..match.Index]);
            string value = match.Value;
            var link = new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run(value));
            link.SetResourceReference(ForegroundProperty, "Primary");
            link.Click += (_, _) =>
            {
                if (value.StartsWith("http")) OpenBrowser(value);
                else player?.Seek(value.Split(':').Aggregate(0, (n, part) => n * 60 + int.Parse(part)));
            };
            description.Inlines.Add(link);
            offset = match.Index + value.Length;
        }
        AppendEmoji(description, valueText[offset..]);
        var first = EmojiLabel(valueText.Split(['\r','\n'], 2)[0], "Caption");
        first.LineHeight = first.Height = 22;
        first.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        first.TextWrapping = TextWrapping.NoWrap;
        var details = new DockPanel { ClipToBounds = true };
        var expand = ButtonFor("Ещё", () => { });
        expand.Padding = Gap(left: 4);
        expand.Height = 22;
        expand.FontSize = 14;
        expand.SetResourceReference(ForegroundProperty, "Primary");
        expand.VerticalAlignment = VerticalAlignment.Bottom;
        DockPanel.SetDock(expand, Dock.Right);
        details.Children.Add(expand);
        var lines = new Grid();
        lines.Children.Add(first);
        lines.Children.Add(description);
        details.Children.Add(lines);
        expand.Click += (_, _) =>
        {
            bool show = first.Visibility == Visibility.Visible;
            first.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
            description.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            expand.Content = show ? "Свернуть" : "Ещё";
        };
        return details;
    }

    private void BeginPlayback(Video item, Grid host)
    {
        var view = player ?? new PlayerView { AutoSkip = prefs.Sponsors };
        double rate = player?.CurrentSpeed ?? prefs.Speed;
        if (player != null)
        {
            view.ResetVideo();
            ReleaseMedia();
            if (!fullScreen && mini == null && view.Parent is Panel old) old.Children.Remove(view);
        }
        else view.NextQueued.Click += (_, _) =>
        {
            if (player == view && queue.TryDequeue(out var nextVideo)) Open(nextVideo);
        };
        playing = item;
        player = view;
        if (!fullScreen && mini == null) host.Children.Add(view);
        PublishMedia(item, view);
        var nonce = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(12))
            .Replace('+', '-').Replace('/', '_');
        double elapsed = 0;
        double? lastPosition = null;
        bool first = true;
        void Flush()
        {
            if (!item.Local && lastPosition is double end && elapsed > 0)
            {
                tracking = MarkWatched(tracking, item.Id, nonce, Math.Max(0, end - elapsed), end);
                first = false;
            }
            elapsed = 0;
            lastPosition = null;
        }
        view.SponsorSaved += seconds => prefs.Stats.SponsorSeconds = Math.Max(0, prefs.Stats.SponsorSeconds + seconds);
        view.PlaybackInterrupted += () => { Flush(); prefs.Save(); };
        view.ToggleFullScreen += FullScreen;
        view.ToggleMini += ToggleMini;
        view.ToggleTheater += () => toggleTheater?.Invoke();
        view.CloseMini += StopPlayer;
        view.Failed += message => { if (player == view) Notify(message); };
        view.Ended += () =>
        {
            if (player != view) return;
            prefs.Stats.Completed++;
            Flush();
            if (view.MediaDuration > 0) prefs.Resume[item.Id] = new(view.MediaDuration, view.MediaDuration);
            prefs.Save();
            view.NextQueued.Visibility = queue.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        };
        view.PositionChanged += (pos, duration) =>
        {
            if (player != view || !double.IsFinite(pos) || !double.IsFinite(duration) || duration <= 0) return;
            if (lastPosition is double previous && pos - previous is > 0 and < 1)
            {
                elapsed += pos - previous;
                prefs.Stats.Record(item.Channel, pos - previous);
            }
            else if (lastPosition != pos) Flush();
            lastPosition = pos;
            if (pos <= 0) return;
            prefs.Resume[item.Id] = new(pos, duration);
            if ((DateTime.UtcNow - lastSave).TotalSeconds > 10)
            {
                lastSave = DateTime.UtcNow;
                prefs.Save();
            }
            if (elapsed >= (first ? 2 : 10))
            {
                Flush();
                lastPosition = pos;
            }
        };
        double start = !prefs.ContinuePlayback ? 0 : prefs.Resume.TryGetValue(item.Id, out var saved)
            ? (saved.Seconds < saved.Duration ? saved.Seconds : 0)
            : item.ResumeSeconds > 0 && item.ResumeSeconds < Seconds(item) ? item.ResumeSeconds
            : item.Progress is > 0 and < 100 ? Seconds(item) * item.Progress / 100d
            : item.Progress == 0 && accountResume.TryGetValue(item.Id, out var account) && account.Seconds < account.Duration
                ? account.Seconds : 0;
        if (item.Local) _ = view.PlayLocal(LocalMedia(item.Id), rate, start);
        else _ = Play(view, item.Id, start, rate);
    }

    private Task tracking = Task.CompletedTask;
#if UI_TEST
    private bool verifyHistory;
#endif
    private async Task MarkWatched(Task previous, string id, string nonce, double start, double end)
    {
#if UI_TEST
        if (App.Testing && !verifyHistory) return;
#endif
        try
        {
            await previous.ConfigureAwait(false);
            var response = await Catalog.Request(new { kind = "watched", id, nonce, start, end }, domainOnly: true)
                .ConfigureAwait(false);
            if (response.PlaybackStatus > 0) PlayerEngine.Log("playback-http", response.PlaybackStatus);
            PlayerEngine.Log(response.TrackingStage == "watchtime" ? "watchtime-http" : "tracking-response", response.TrackingStatus);
        }
        catch (CatalogException ex) { PlayerEngine.Log("tracking-error", ex.Code); }
        catch { PlayerEngine.Log("tracking-error", 0); }
    }

    private async Task Play(PlayerView view, string id, double start, double rate)
    {
        try
        {
            var pending = view.PlayAsync(id, prefs.Quality, rate, start);
            PlaybackStarted(view, id);
            await pending;
        }
        catch { if (player == view) Notify("Не удалось запустить видео."); }
    }

    partial void PlaybackStarted(PlayerView view, string id);

    private void StopPlayer()
    {
        if (player is not { } old) return;
        if (fullScreen) FullScreen();
        ReleaseMedia();
        player = null;
        old.ResetVideo();
        old.Dispose();
        if (old.Parent is Panel previous) previous.Children.Remove(old);
        if (mini is { } window)
        {
            mini = null;
            window.Content = null;
            window.Close();
        }
        if (!old.Finished && playing != null && old.MediaDuration > 0)
            prefs.Resume[playing.Id] = new(old.ResumePosition, old.MediaDuration);
        prefs.Save();
        playing = null;
        viewport = null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ScreenRect
    {
        internal int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        internal int Size;
        internal ScreenRect Bounds, Work;
        internal uint Flags;
    }

    [DllImport("user32")] private static extern nint MonitorFromWindow(nint window, uint flags);
    [DllImport("user32")] private static extern bool GetMonitorInfoW(nint monitor, ref MonitorInfo info);
    [DllImport("user32")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32")] private static extern bool GetWindowRect(nint window, out ScreenRect rect);

    private ScreenRect previousBounds;
    private bool previousTopmost;

    // WM_GETMINMAXINFO uses offsets from the selected monitor, in physical pixels.
    private nint MaximizeBounds(nint hwnd, int message, nint wParam, nint data, ref bool handled)
    {
        if (message != 0x24 || fullScreen || data == 0) return 0;
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfoW(MonitorFromWindow(hwnd, 2), ref info)) return 0;
        Marshal.WriteInt32(data, 8, info.Work.Right - info.Work.Left);
        Marshal.WriteInt32(data, 12, info.Work.Bottom - info.Work.Top);
        Marshal.WriteInt32(data, 16, info.Work.Left - info.Bounds.Left);
        Marshal.WriteInt32(data, 20, info.Work.Top - info.Bounds.Top);
        var dpi = VisualTreeHelper.GetDpi(this);
        Marshal.WriteInt32(data, 24, (int)Math.Ceiling(MinWidth * dpi.DpiScaleX));
        Marshal.WriteInt32(data, 28, (int)Math.Ceiling(MinHeight * dpi.DpiScaleY));
        handled = true;
        return 0;
    }

    private void FullScreen()
    {
        if (player == null) return;
        nint monitor = MonitorFromWindow(new WindowInteropHelper(mini ?? this).Handle, 2);
        if (mini != null) { ToggleMini(); if (player == null) return; }
        nint hwnd = new WindowInteropHelper(this).Handle;
        if (fullScreen)
        {
            fullScreen = false;
            Root.Children.Remove(player);
            viewport?.Children.Add(player);
            ResizeMode = previousResize;
            Topmost = previousTopmost;
            var r = previousBounds;
            SetWindowPos(hwnd, 0, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, 0x24);
            WindowState = previousState;
            Header.Visibility = Visibility.Visible;
            Scroller.Visibility = Visibility.Visible;
        }
        else
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (!GetMonitorInfoW(monitor, ref info)) return;
            var r = info.Bounds;
            previousState = WindowState;
            previousResize = ResizeMode;
            previousTopmost = Topmost;
            viewport?.Children.Remove(player);
            Header.Visibility = Scroller.Visibility = Visibility.Collapsed;
            WindowState = WindowState.Normal;
            fullScreen = true;
            GetWindowRect(hwnd, out previousBounds);
            ResizeMode = ResizeMode.NoResize;
            Topmost = true;
            SetWindowPos(hwnd, -1, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, 0x20);
            Root.Margin = default;
            Root.Children.Add(player);
            Panel.SetZIndex(Notice, 1);
        }
        player.IsFullScreen = fullScreen;
    }

    private void StartMini(Video item)
    {
        if (playing?.Id == item.Id)
        {
            if (mini == null) ToggleMini();
            return;
        }
        StopPlayer();
        var container = new Grid();
        BeginPlayback(item, container);
        ToggleMini();
    }

    private bool restoring;
    private void ToggleMini()
    {
        if (player == null || playing == null) return;
        if (fullScreen) FullScreen();
        if (mini != null)
        {
            var old = mini;
            mini = null;
            player.ParkVideo();
            old.Content = null;
            old.Close();
            player.IsMini = false;
            if (viewport != null && viewport.IsLoaded)
                viewport.Children.Add(player);
            else
            {
                restoring = true;
                Go(new("video", playing.Id, playing));
            }
            Activate();
            Scroller.ScrollToTop();
            return;
        }
        if (player.Parent is Panel previous) previous.Children.Remove(player);
        var work = SystemParameters.WorkArea;
        var window = new Window
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.CanResize, ShowInTaskbar = false,
            Width = D("MiniWidth"), Height = D("MiniHeight"), Topmost = true, Title = "MonoTube",
            Background = R<Brush>("VideoBlack"), MinWidth = D("CompactWidth"),
            Left = work.Right - D("MiniWidth") - S(24), Top = work.Bottom - D("MiniHeight") - S(24),
            Content = player
        };
        mini = window;
        WindowChrome.SetWindowChrome(window, new WindowChrome
        {
            GlassFrameThickness = default, CornerRadius = default, CaptionHeight = 0,
            ResizeBorderThickness = R<Thickness>("ResizeEdge")
        });
        player.IsMini = true;
        window.SourceInitialized += (_, _) => HwndSource.FromHwnd(new WindowInteropHelper(window).Handle)?.AddHook(KeepRatio);
        window.Closing += (_, _) => { if (mini == window) player?.ParkVideo(); };
        window.Closed += (_, _) =>
        {
            if (mini != window) return;
            mini = null;
            window.Content = null;
            StopPlayer();
        };
        window.PreviewKeyDown += Shortcut;
        window.MouseMove += (_, e) =>
        {
            if (e.LeftButton == MouseButtonState.Pressed && e.GetPosition(window).Y < window.ActualHeight - S(48)
                && Mouse.Captured == null) window.DragMove();
        };
        window.Show();
        if (route.Kind == "video")
        {
            viewport = null;
            while (history.TryPeek(out var entry) && entry.Kind == "video") history.Pop();
            Back();
        }
    }

    private static nint KeepRatio(nint hwnd, int msg, nint edge, nint rect, ref bool handled)
    {
        if (msg != 0x214) return 0; // WM_SIZING, in physical pixels
        int left = Marshal.ReadInt32(rect), top = Marshal.ReadInt32(rect, 4);
        int right = Marshal.ReadInt32(rect, 8), bottom = Marshal.ReadInt32(rect, 12);
        int height = (int)Math.Round((right - left) * D("ThumbRatio"));
        if ((int)edge is 3 or 6)
            Marshal.WriteInt32(rect, 8, left + (int)Math.Round((bottom - top) / D("ThumbRatio")));
        else if ((int)edge is 4 or 5) Marshal.WriteInt32(rect, 4, bottom - height);
        else Marshal.WriteInt32(rect, 12, top + height);
        handled = true;
        return 1;
    }
}
