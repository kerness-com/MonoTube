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
        Responsive(() => frame.Height = Math.Min(Root.ActualWidth * D("ThumbRatio"), Root.ActualHeight * D("PlayerRatio")));
        Page.Children.Add(frame);
        if (restoring && player != null)
        {
            restoring = false;
            frame.Children.Add(player);
        }
        else BeginPlayback(item, frame);
        var body = Body();
        var name = Label(item.Title, "H1");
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
        var channelId = data.ChannelId.Length > 0 ? data.ChannelId : item.ChannelId;
        var avatar = Block("Surface", S(40), S(40), true);
        Pictures.Fill(avatar, data.Avatar == "" ? item.Avatar : data.Avatar, 80, token);
        var info = new StackPanel { Margin = Gap(12, 0, 12), VerticalAlignment = VerticalAlignment.Center, MaxWidth = D("CardWidth") };
        info.Children.Add(Label(data.Channel == "" ? item.Channel : data.Channel));
        info.Children.Add(Label(data.Subscribers, "Caption", "TextSecondary"));
        var person = Line(avatar, info);
        if (channelId != "")
        {
            person.Cursor = Cursors.Hand;
            person.MouseLeftButtonUp += (_, _) => Go(new("channel", channelId));
        }
        var channel = Line(person);
        ChannelAction(channel, channelId, data);
        var toolbar = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        VideoActions(toolbar, item, data);
        toolbar.Children.Add(ButtonFor("Мини-плеер", ToggleMini, icon: "\uE8A7"));
        var controls = new WrapPanel();
        controls.Children.Add(channel);
        controls.Children.Add(toolbar);
        main.Children.Add(controls);
        var description = Label(data.Description);
        description.Margin = Gap(top: 24);
        description.TextWrapping = TextWrapping.Wrap;
        description.MaxHeight = D("DescriptionHeight");
        main.Children.Add(description);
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
            main.Children.Add(expand);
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
            side.Width = compact ? double.NaN : D("SideWidth");
            side.Margin = compact ? Gap(top: 32) : Gap(left: 32);
        });
        body.Children.Add(columns);
    }

    private void Comments(StackPanel parent, string id, string continuation, CancellationToken token)
    {
        var block = new StackPanel();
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
                foreach (var text in data.Comments)
                {
                    var comment = Label(text);
                    comment.TextWrapping = TextWrapping.Wrap;
                    comment.Margin = Gap(top: 16);
                    block.Children.Add(comment);
                }
                if (block.Children.Count == 0) block.Children.Add(Label("Комментариев пока нет"));
                more.Visibility = data.Continuation == "" || continuation == data.Continuation ? Visibility.Collapsed : Visibility.Visible;
                more.Content = "Ещё";
                continuation = data.Continuation;
            }
            catch { if (!token.IsCancellationRequested) Notify("Не удалось загрузить комментарии."); }
            finally { more.IsEnabled = true; }
        };
    }

    private void BeginPlayback(Video item, Grid host)
    {
        var view = new PlayerView();
        playing = item;
        player = view;
        host.Children.Add(view);
        bool reported = false;
        double elapsed = 0;
        double? lastPosition = null;
        view.ToggleFullScreen += FullScreen;
        view.ToggleMini += ToggleMini;
        view.CloseMini += StopPlayer;
        view.Failed += message => { if (player == view) Notify(message); };
        view.Ended += () =>
        {
            if (player != view) return;
            prefs.Resume.Remove(item.Id);
            prefs.Save();
            if (prefs.AutoPlay && following != null) Open(following);
        };
        view.PositionChanged += (pos, duration) =>
        {
            if (player != view || !double.IsFinite(pos) || !double.IsFinite(duration) || duration <= 0) return;
            if (lastPosition is double previous && pos - previous is > 0 and < 1) elapsed += pos - previous;
            else if (lastPosition != pos) elapsed = 0;
            lastPosition = pos;
            if (!reported && elapsed >= Math.Min(3, duration / 2))
            {
                reported = true;
                _ = MarkWatched(item.Id, view, Math.Max(0, pos - elapsed), pos);
            }
            if (pos < 2) return;
            prefs.Resume[item.Id] = new(pos, duration);
            if ((DateTime.UtcNow - lastSave).TotalSeconds > 10)
            {
                lastSave = DateTime.UtcNow;
                prefs.Save();
            }
        };
        double start = prefs.Resume.TryGetValue(item.Id, out var saved) && saved.Seconds < saved.Duration - 5
            ? saved.Seconds : 0;
        _ = Play(view, item.Id, start);
    }

    private async Task MarkWatched(string id, PlayerView view, double start, double end)
    {
        var nonce = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(12))
            .Replace('+', '-').Replace('/', '_');
        try { await Catalog.Request(new { kind = "watched", id, nonce, start, end }, domainOnly: true); }
        catch { if (view == player) Notify("Не удалось передать просмотр в историю YouTube."); }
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

    private void FullScreen()
    {
        if (player == null) return;
        if (mini != null) { ToggleMini(); if (player == null) return; }
        if (fullScreen)
        {
            Root.Children.Remove(player);
            viewport?.Children.Add(player);
            ResizeMode = previousResize;
            WindowState = previousState;
            Header.Visibility = Visibility.Visible;
            Root.Margin = WindowState == WindowState.Maximized ? R<Thickness>("Inset8") : default;
            Scroller.Visibility = Visibility.Visible;
        }
        else
        {
            previousState = WindowState;
            previousResize = ResizeMode;
            viewport?.Children.Remove(player);
            Header.Visibility = Scroller.Visibility = Visibility.Collapsed;
            WindowState = WindowState.Normal;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
            Root.Margin = default;
            Root.Children.Add(player);
            Panel.SetZIndex(Notice, 1);
        }
        player.IsFullScreen = fullScreen = !fullScreen;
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
