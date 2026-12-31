using System.ComponentModel;
using System.Runtime.InteropServices;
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
    private PlayerView? player;
    private Grid? viewport;
    private Window? mini;
    private bool fullScreen;
    private WindowState previousState;
    private ResizeMode previousResize;
    private Video? playing;
    private Video? following;
    private DateTime lastSave;

    private async Task Watch(Video item, CancellationToken token)
    {
        var frame = new Grid { Background = R<Brush>("VideoBlack") };
        viewport = frame;
        Responsive(() =>
        {
            frame.Margin = new Thickness(Edge, 0, Edge, 0);
            frame.Height = Math.Min(Math.Max(0, Root.ActualWidth - 2 * Edge) * D("ThumbRatio"), Root.ActualHeight * D("PlayerRatio"));
        });
        Page.Children.Add(frame);
        if (restoring && player != null)
        {
            restoring = false;
            frame.Children.Add(player);
        }
        else BeginPlayback(item, frame);
        var body = Body();
        var name = Label(item.Title, "H1");
        name.FontSize = 22;
        name.LineHeight = 30;
        name.TextWrapping = TextWrapping.Wrap;
        name.Margin = Gap(bottom: 16);
        body.Children.Add(name);
        Feed data;
        try { data = await Catalog.Get("video", item.Id, token: token); }
        catch
        {
            if (!token.IsCancellationRequested) Notify("Не удалось загрузить описание и похожие видео.");
            return;
        }
        if (token.IsCancellationRequested) return;
        following = data.Items.FirstOrDefault();
        if (data.Title.Length != 0) name.Text = data.Title;
        var columns = new Grid();
        columns.ColumnDefinitions.Add(new());
        columns.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        columns.RowDefinitions.Add(new() { Height = GridLength.Auto });
        columns.RowDefinitions.Add(new() { Height = GridLength.Auto });
        var main = new StackPanel();
        columns.Children.Add(main);
        var channelId = data.ChannelId.StartsWith("UC", StringComparison.Ordinal) ? data.ChannelId : item.ChannelId;
        var avatar = Block("Surface", S(40), S(40), true);
        Pictures.Fill(avatar, data.Avatar == "" ? item.Avatar : data.Avatar, 80, token);
        var info = new StackPanel { Margin = Gap(12, 0, 12), VerticalAlignment = VerticalAlignment.Center, MaxWidth = D("CardWidth") };
        info.Children.Add(Label(data.Channel == "" ? item.Channel : data.Channel));
        info.Children.Add(Label(data.Subscribers, "Caption", "TextSecondary"));
        var person = Line(avatar, info);
        if (channelId != "")
        {
            person.Cursor = Cursors.Hand;
            person.Background = Brushes.Transparent;
            person.MouseLeftButtonUp += (_, args) => { args.Handled = true; Go(new("channel", channelId)); };
        }
        var channel = Line(person);
        void AddAction(Panel parent, string label, string kind, string id)
        {
            var button = ButtonFor(label, () => { }, kind == "subscribe" ? "PrimaryButton" : "SecondaryButton",
                kind switch { "like" => "thumb_like", "dislike" => "thumb_dislike", "saveLater" => "clock", _ => "add" });
            button.Height = 36;
            button.FontSize = 14;
            button.Padding = Gap(12,0,12);
            System.Windows.Automation.AutomationProperties.SetName(button, kind switch
            { "like" => "Нравится", "dislike" => "Не нравится", _ => label });
            button.Margin = Gap(right: 8, bottom: 8);
            button.Click += async (_, _) =>
            {
                button.IsEnabled = false;
                try
                {
                    await Catalog.Get(kind, id, token: token);
                    button.SetResourceReference(BackgroundProperty, "Primary");
                    button.SetResourceReference(ForegroundProperty, "OnPrimary");
                    if (kind == "subscribe") button.Content = "Вы подписаны";
                    Notify("Действие выполнено");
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
        var rating = Line();
        AddAction(rating, data.Likes, "like", item.Id);
        AddAction(rating, "", "dislike", item.Id);
        foreach (Button button in rating.Children)
        {
            button.Background = Brushes.Transparent;
            button.Margin = default;
            if (button.Content is "") button.Content = null;
        }
        rating.Children.Insert(1, Block("BorderBrush", 1, 20));
        var capsule = Block("Secondary");
        capsule.CornerRadius = new CornerRadius(18);
        capsule.Margin = Gap(right: 8, bottom: 8);
        capsule.Child = rating;
        toolbar.Children.Add(capsule);
        AddAction(toolbar, "Позже", "saveLater", item.Id);
        var extra = ButtonFor("Ещё", () => {}, "SecondaryButton", "more_horizontal");
        extra.Click += (_, _) =>
        {
            var menu = new ContextMenu { PlacementTarget = extra };
            void Entry(string title, Action action)
            {
                var row = new MenuItem { Header = title };
                row.Click += (_, _) => action();
                menu.Items.Add(row);
            }
            Entry("Добавить в плейлист", () => ChoosePlaylist(item, extra));
            Entry("Скачать", () => Download(item));
            Entry("Открыть в браузере", () => OpenBrowser(item.Link));
            menu.IsOpen = true;
        };
        foreach (var button in new[] { ButtonFor("Мини-плеер", ToggleMini, "SecondaryButton", "picture_in_picture"), extra })
        {
            button.Padding = Gap(12,0,12);
            button.FontSize = 14;
            button.Height = 36;
            button.Margin = Gap(right: 8, bottom: 8);
            toolbar.Children.Add(button);
        }
        var controls = new WrapPanel();
        controls.Children.Add(channel);
        controls.Children.Add(toolbar);
        main.Children.Add(controls);
        var box = Block("Surface");
        box.Padding = Gap(16,12,16,12);
        box.Margin = Gap(top: 16, bottom: 16);
        var content = new StackPanel();
        box.Child = content;
        main.Children.Add(box);
        var stats = Label(Video.Join(data.Views == "" ? item.Views : data.Views, data.Date == "" ? item.Date : data.Date), "Caption");
        stats.FontWeight = FontWeights.SemiBold;
        content.Children.Add(stats);
        var description = Label("");
        description.Margin = Gap(top: 8);
        int offset = 0;
        foreach (System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(
            data.Description, @"https?://[^\s<>]+|\b(?:\d{1,2}:)?\d{1,2}:[0-5]\d\b"))
        {
            description.Inlines.Add(data.Description[offset..match.Index]);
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
        description.Inlines.Add(data.Description[offset..]);
        description.TextWrapping = TextWrapping.Wrap;
        description.MaxHeight = D("DescriptionHeight");
        content.Children.Add(description);
        if (data.Description.Length > 0)
        {
            var expand = ButtonFor("Ещё", () => { });
            expand.HorizontalAlignment = HorizontalAlignment.Left;
            expand.Click += (_, _) =>
            {
                bool collapsed = !double.IsPositiveInfinity(description.MaxHeight);
                description.MaxHeight = collapsed ? double.PositiveInfinity : D("DescriptionHeight");
                expand.Content = collapsed ? "Свернуть" : "Ещё";
            };
            content.Children.Add(expand);
        }
        if (data.CommentsToken.Length > 0) Comments(main, item.Id, data.CommentsToken, token);
        var side = new StackPanel();
        if (data.Items.Length > 0)
        {
            side.Children.Add(Label("Похожие", "H2"));
            var related = new WrapPanel { Margin = Gap(top: 16) };
            foreach (var video in data.Items.Take(24))
            {
                var card = Card(video);
                card.Margin = Gap(right: 16, bottom: 24);
                related.Children.Add(card);
            }
            side.Children.Add(related);
        }
        columns.Children.Add(side);
        Responsive(() =>
        {
            Grid.SetColumn(side, compact ? 0 : 1);
            Grid.SetRow(side, compact ? 1 : 0);
            side.Width = compact ? double.NaN : CardWidth + 16;
            side.Margin = compact ? Gap(top: 32) : Gap(left: 32);
        });
        body.Children.Add(columns);
    }

    private void Comments(StackPanel parent, string id, string continuation, CancellationToken token)
    {
        var block = new StackPanel { MaxWidth = 820, HorizontalAlignment = HorizontalAlignment.Left };
        var comments = new List<Comment>();
        bool newest = false;
        void Render()
        {
            block.Children.Clear();
            var sort = ButtonFor(newest ? "Сначала новые" : "Популярные", () => { newest = !newest; Render(); }, icon: "arrow_sort");
            block.Children.Add(Line(Label($"Комментарии · {comments.Count}", "H2"), sort));
            foreach (var entry in newest ? comments.OrderBy(c => Age(new Video { Date = c.Date })).ToList() : comments)
            {
                var row = new DockPanel { Margin = Gap(top: 24) };
                var avatar = Block("Surface2", 36, 36, true);
                avatar.VerticalAlignment = VerticalAlignment.Top;
                avatar.Margin = Gap(right: 12);
                Pictures.Fill(avatar, entry.Avatar, 72, token);
                row.Children.Add(avatar);
                var author = Label(entry.Author, "Caption");
                author.FontWeight = FontWeights.SemiBold;
                var date = Label("  " + entry.Date, "Caption", "TextSecondary");
                author.FontSize = date.FontSize = 13;
                var message = Label(entry.Body, "Caption");
                message.LineHeight = 21;
                message.TextWrapping = TextWrapping.Wrap;
                message.MaxHeight = 84;
                message.MouseLeftButtonUp += (_, _) => message.MaxHeight = message.MaxHeight == 84 ? double.PositiveInfinity : 84;
                var text = new StackPanel();
                text.Children.Add(Line(author, date));
                text.Children.Add(message);
                var likes = Label(entry.Likes, "Caption", "TextSecondary");
                var icon = new System.Windows.Shapes.Path { Data = R<Geometry>("Icon.thumb_like"), Stretch = Stretch.Uniform,
                    Width = 16, Height = 16, Margin = Gap(right: 8) };
                icon.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "TextSecondary");
                text.Children.Add(Line(icon, likes, Label(entry.Replies == "" ? "" : "     Ответов · " + entry.Replies, "Caption", "Primary")));
                row.Children.Add(text);
                block.Children.Add(row);
            }
        }
        var more = ButtonFor("Комментарии", () => { }, "SecondaryButton");
        more.HorizontalAlignment = HorizontalAlignment.Left;
        more.Margin = Gap(top: 16);
        parent.Children.Add(block);
        parent.Children.Add(more);
        more.Click += async (_, _) =>
        {
            more.IsEnabled = false;
            try
            {
                var data = await Catalog.Get("comments", id, continuation, token);
                if (token.IsCancellationRequested) return;
                comments.AddRange(data.Entries);
                Render();
                if (comments.Count == 0) block.Children.Add(Label("Комментариев пока нет"));
                more.Visibility = data.Continuation == "" || continuation == data.Continuation ? Visibility.Collapsed : Visibility.Visible;
                more.Content = "Ещё";
                continuation = data.Continuation;
            }
            catch { if (!token.IsCancellationRequested) Notify("Не удалось загрузить комментарии."); }
            finally { more.IsEnabled = true; }
        };
        more.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private void BeginPlayback(Video item, Grid host)
    {
        var view = new PlayerView();
        playing = item;
        player = view;
        host.Children.Add(view);
        bool reported = false, sending = false;
        int attempts = 0;
        DateTime retryAfter = default;
        double elapsed = 0;
        double? lastPosition = null;
        view.PlaybackInterrupted += () => { lastPosition = null; elapsed = 0; };
        view.ToggleFullScreen += FullScreen;
        view.ToggleMini += ToggleMini;
        view.CloseMini += StopPlayer;
        view.Failed += message => { if (player == view) Notify(message); };
        view.Ended += () =>
        {
            if (player != view) return;
            prefs.Stats.Completed++;
            prefs.Resume.Remove(item.Id);
            prefs.Save();
            if (queue.TryDequeue(out var nextVideo)) Open(nextVideo);
            else if (prefs.AutoPlay && following != null) Open(following);
        };
        view.PositionChanged += async (pos, duration) =>
        {
            if (player != view || !double.IsFinite(pos) || !double.IsFinite(duration) || duration <= 0) return;
            if (lastPosition is double previous && pos - previous is > 0 and < 1)
            {
                elapsed += pos - previous;
                prefs.Stats.Record(item.Channel, pos - previous);
            }
            else if (lastPosition != pos) elapsed = 0;
            lastPosition = pos;
            if (pos < 2) return;
            prefs.Resume[item.Id] = new(pos, duration);
            if ((DateTime.UtcNow - lastSave).TotalSeconds > 10)
            {
                lastSave = DateTime.UtcNow;
                prefs.Save();
            }
            if (!reported && !sending && attempts < 2 && DateTime.UtcNow >= retryAfter &&
                elapsed >= Math.Min(3, duration / 2))
            {
                sending = true;
                attempts++;
                try { await MarkWatched(item.Id, Math.Max(0, pos - elapsed), pos); reported = true; }
                catch (CatalogException ex) when (ex.Code == -2 && attempts == 1)
                {
                    retryAfter = DateTime.UtcNow.AddSeconds(8);
                    lastPosition = null;
                    elapsed = 0;
                }
                catch
                {
                    attempts = 2;
                    if (view == player) Notify("Не удалось передать просмотр в историю YouTube.");
                }
                finally { sending = false; }
            }
        };
        double start = prefs.ContinuePlayback && prefs.Resume.TryGetValue(item.Id, out var saved) && saved.Seconds < saved.Duration - 5
            ? saved.Seconds : 0;
        _ = Play(view, item.Id, start);
    }

    private static async Task MarkWatched(string id, double start, double end)
    {
        var nonce = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(12))
            .Replace('+', '-').Replace('/', '_');
        await Catalog.Request(new { kind = "watched", id, nonce, start, end }, domainOnly: true);
    }

    private async Task Play(PlayerView view, string id, double start)
    {
        try
        {
            var pending = view.PlayAsync(id, prefs.Quality, prefs.Speed, start);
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
        player = null;
        if (old.Parent is Panel previous) previous.Children.Remove(old);
        if (mini is { } window)
        {
            mini = null;
            window.Content = null;
            window.Close();
        }
        old.Dispose();
        prefs.Save();
        playing = following = null;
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
