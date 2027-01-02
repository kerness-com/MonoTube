using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace MonoTube;

internal sealed partial class PlayerView : UserControl, IDisposable
{
    public event Action? ToggleFullScreen, ToggleTheater, ToggleMini, CloseMini, Ended, MediaReady;
    internal event Action? StateChanged;
    internal bool IsPaused => paused;
    public event Action? PlaybackInterrupted;
    public event Action<double, double>? PositionChanged;
    public event Action<string>? Failed;
    public event Action<double>? SponsorSaved;
    public string? SubtitleUrl { get; private set; }

    private static readonly double[] Speeds = [.25, .5, .75, 1, 1.25, 1.5, 1.75, 2];
    private static readonly int[] Qualities = [0, 360, 480, 720, 1080, 1440, 2160];
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private PlayerEngine? engine;
    private double[] chapters = [];
    private Dictionary<string, string> tracks = [];
    private string language = "", originalLanguage = "";
    private CancellationTokenSource? request;
    private string videoId = "";
    private int quality;
    private double speed = 1, volume = 80, position, duration, resume;
    private bool paused, muted, mini, fullscreen, disposed, captions, attached, ended, scrubbing;
    private long lastInput;
    private ContextMenu? menu;
    private Window? owner;

    internal void ParkVideo() => engine?.Park();

    public bool IsMini
    {
        get => mini;
        set { mini = value; Reveal(); }
    }

    public bool IsFullScreen
    {
        get => fullscreen;
        set
        {
            fullscreen = value;
            Theater.Visibility = VisibleIf(!value);
            Theme.SetIcon(Fullscreen, Geometry.Parse(value ? "M4 9h5V4M15 4v5h5M20 15h-5v5M9 20v-5H4" : "M4 9V4h5M15 4h5v5M20 15v5h-5M9 20H4v-5"));
            Shade.CornerRadius = value ? default : new CornerRadius(0,0,12,12);
            Fullscreen.ToolTip = value ? "Выйти из полноэкранного режима (Esc)" : "Во весь экран (F)";
            Reveal();
        }
    }

    public PlayerView()
    {
        InitializeComponent();
        Again.Click += (_, _) => TogglePause();
        PresentationSource.AddSourceChangedHandler(this, SourceChanged);
        LayoutUpdated += LayoutChanged;
        timer.Tick += (_, _) => Tick();
        Overlay.MouseMove += (_, _) => Reveal();
        Overlay.MouseEnter += (_, _) => Reveal();
        Overlay.MouseLeftButtonDown += SurfaceDown;
        Overlay.MouseWheel += (_, e) =>
        {
            e.Handled = true;
            Surface.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
                { RoutedEvent = Mouse.MouseWheelEvent });
        };
        Surface.MouseLeftButtonDown += SurfaceDown;
        MouseMove += (_, _) => Reveal();
        MouseEnter += (_, _) => Reveal();
        MouseLeave += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Input, UpdateVisibility);
        Track.SizeChanged += (_, _) => { DrawProgress(); DrawMarks(); };
        Play.Click += (_, _) => TogglePause();
        MiniPlay.Click += (_, _) => TogglePause();
        Theater.Click += (_, _) => ToggleTheater?.Invoke();
        Mute.Click += (_, _) => SetVolume(volume == 0 ? 50 : volume, !muted && volume > 0);
        Sound.MouseEnter += (_, _) => SlideVolume(true);
        Sound.MouseLeave += (_, _) => SlideVolume(false);
        Volume.MouseLeftButtonDown += (_, e) => { Volume.CaptureMouse(); ChangeVolume(e); };
        Volume.MouseMove += (_, e) => { if (Volume.IsMouseCaptured) ChangeVolume(e); };
        Volume.MouseLeftButtonUp += (_, _) => Volume.ReleaseMouseCapture();
        Volume.LostMouseCapture += (_, _) => SlideVolume(Sound.IsMouseOver);
        Fullscreen.Click += (_, _) => ToggleFullScreen?.Invoke();
        Mini.Click += (_, _) => ToggleMini?.Invoke();
        Restore.Click += (_, _) => ToggleMini?.Invoke();
        Dismiss.Click += (_, _) => CloseMini?.Invoke();
        Captions.Click += (_, _) => ToggleCaptions();
        Options.Click += (_, _) => OpenOptions();
        Retry.Click += async (_, _) =>
        {
            PlayerResolver.Invalidate(videoId, quality);
            await LoadAsync(resume);
        };
        Track.MouseLeftButtonDown += (_, e) => { e.Handled = true; scrubbing = Track.CaptureMouse(); Hover(e); };
        Track.MouseMove += (_, e) => Hover(e);
        Track.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (scrubbing) Seek(Fraction(Track, e) * duration, true);
            Track.ReleaseMouseCapture();
        };
        Track.LostMouseCapture += (_, _) => { scrubbing = false; HidePreview(); };
        Track.MouseLeave += (_, _) => { if (!scrubbing) HidePreview(); };
        Undo.Click += (_, _) => { Undo.Visibility = Visibility.Collapsed; SponsorSaved?.Invoke(-undoSeconds); Seek(undoPosition, true); if (paused) TogglePause(); };
        if (SystemParameters.ClientAreaAnimation)
            ((RotateTransform)Spinner.RenderTransform).BeginAnimation(RotateTransform.AngleProperty,
                new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(800)) { RepeatBehavior = RepeatBehavior.Forever });
        SetVolume(volume, false);
        UpdateButtons();
    }

    private PlayerResolver.Media? localMedia, activeSource;
    internal double CurrentSpeed => speed;
    internal void ResetVideo()
    {
        PlaybackInterrupted?.Invoke();
        PlaybackInterrupted = Ended = MediaReady = StateChanged = null;
        PositionChanged = null;
        SponsorSaved = null;
        Failed = null;
        ToggleFullScreen = ToggleMini = ToggleTheater = CloseMini = null;
        sponsorRequest?.Cancel();
        sponsorRequest?.Dispose();
        sponsorRequest = null;
        localMedia = activeSource = null;
        Suggestions.Children.Clear();
        NextQueued.Visibility = Visibility.Collapsed;
        Options.Visibility = Captions.Visibility = Visibility.Visible;
    }

    internal Task PlayLocal(PlayerResolver.Media source, double rate, double start)
    {
        localMedia = source;
        Options.Visibility = Captions.Visibility = Visibility.Collapsed;
        return PlayAsync("", 0, rate, start);
    }

    public Task PlayAsync(string id, int quality, double speed, double startSeconds)
    {
        videoId = id;
        language = "";
        this.quality = Qualities.Contains(quality) ? quality : 0;
        this.speed = double.IsFinite(speed) ? Math.Clamp(speed, .25, 2) : 1;
        paused = captions = false;
        duration = 0;
        SetSponsors([]);
        return LoadAsync(double.IsFinite(startSeconds) ? Math.Max(0, startSeconds) : 0);
    }

    private bool resolving;
    private int recoveryAttempts;
    private long lastAdvance, badAudioSince;
    internal double ResumePosition => resume;
    internal double MediaDuration => duration;
    internal bool Finished => ended;

    private void Recover(string reason)
    {
        PlayerEngine.Log(reason, resume);
        if (++recoveryAttempts > 2) { Error("Ошибка воспроизведения"); return; }
        PlayerResolver.Invalidate(videoId, quality);
        _ = LoadAsync(resume, true);
    }
    private async Task LoadAsync(double start, bool retry = false, PlayerResolver.Media? prepared = null)
    {
        if (disposed) return;
        if (!retry) recoveryAttempts = 0;
        PlaybackInterrupted?.Invoke();
        Stop();
        resolving = true;
        request = new();
        var token = request.Token;
        recoveryStart = position = resume = start;
        ended = attached = false;
        EndScreen.Visibility = Visibility.Collapsed;
        SubtitleUrl = null;
        Failure.Visibility = Visibility.Collapsed;
        Spinner.Visibility = Visibility.Visible;
        UpdateButtons();
        DrawProgress();
        Reveal();
        timer.Start();
        try
        {
            if ((localMedia ?? prepared) is { } known) { Start(known); return; }
            var id = videoId;
            var cap = quality;
            // On the last retry verify the selected streams before handing them to mpv.
            int attempt = retry ? recoveryAttempts : 0;
            var result = await Task.Run(() => attempt > 0
                ? PlayerResolver.Fetch(id, cap, false, token, attempt)
                : PlayerResolver.ResolveAsync(id, cap, token), token);
            if (token.IsCancellationRequested) return;
            if (result.Source is not { } source)
            {
                if (attempt == 1 && result.Code is 20 or 23 or 24) { Recover("resolver"); return; }
                Error(result.Code switch
                {
                    20 => "Сервер не отвечает",
                    21 => "YouTube ограничил доступ",
                    22 => "Для просмотра нужен вход",
                    23 => "Формат видео недоступен",
                    _ => "Видео недоступно"
                });
                return;
            }
            Start(source);
        }
        catch (Exception) when (token.IsCancellationRequested) { }
        catch { Error("Не удалось открыть видео"); }
    }

    private void Start(PlayerResolver.Media source)
    {
        resolving = false;
        activeSource = source;
        captionTracks = source.Captions;
        if (!captionTracks.ContainsKey(captionName)) captionName = captionTracks.Keys.FirstOrDefault() ?? "";
        SubtitleUrl = captionTracks.GetValueOrDefault(captionName)?.FirstOrDefault();
        if (sponsorRequest == null && videoId.Length == 11)
        {
            sponsorRequest = new();
            _ = LoadSponsors(videoId, sponsorRequest.Token);
        }
        originalLanguage = source.Original;
        storyboard = source.Preview;
        chapters = source.Chapters;
        tracks = source.Tracks;
        if (!tracks.ContainsKey(language)) language = originalLanguage;
        if (tracks.Count > 1 && tracks.TryGetValue(language, out string? track))
            source = new PlayerResolver.Media(source.Video, track, source.Subtitle, storyboard);
        lastAdvance = Environment.TickCount64;
        badAudioSince = 0;
        if (engine != null) engine.Load(source, resume, speed, muted ? 0 : volume, paused);
        else engine = new PlayerEngine(this, source, resume, speed, muted ? 0 : volume, paused);
        UpdateButtons();
    }

    private void Tick()
    {
        UpdateVisibility();
        if (Environment.TickCount64 >= undoUntil) Undo.Visibility = Visibility.Collapsed;
        var current = engine;
        if (current == null || resolving) return;
        bool wasLoaded = current.Loaded;
        if (!current.Poll()) { Recover("engine-error"); return; }
        long now = Environment.TickCount64;
        if (paused || scrubbing) lastAdvance = now;
        if (seekStarted != 0 && !current.Ended)
        {
            if (current.Buffering || !current.HasPosition || Math.Abs(current.Position - sentTarget) >= 1)
            {
                if (now - seekStarted > 8500) Recover("seek-timeout");
                return;
            }
            if (sentTarget != seekTarget)
            {
                SendSeek(current);
                return;
            }
            seekStarted = 0;
        }
        if (current.Ended && duration > 0 && duration - resume > 2)
        {
            Recover("early-eof");
            return;
        }
        if (!current.Ended && now - lastAdvance > 15000) { Recover("stall"); return; }
        if (!paused && !scrubbing && current.Loaded && !current.Buffering && current.CheckAudio &&
            (current.AudioTime is not double pts || Math.Abs(pts - current.Position) > 1))
        {
            if (badAudioSince == 0) badAudioSince = now;
            if (now - badAudioSince > 4500) { Recover("audio-clock"); return; }
        }
        else badAudioSince = 0;
        Spinner.Visibility = VisibleIf(current.Buffering);
        if (!wasLoaded && current.Loaded)
        {
            if (captions) ApplyCaptions();
            MediaReady?.Invoke();
            if (engine != current) return;
        }
        if (current.Ended)
        {
            ended = paused = true;
            EndScreen.Visibility = Visibility.Visible;
            Theme.Reveal(EndScreen, 260);
            Stop();
            UpdateButtons();
            Reveal();
            Ended?.Invoke();
            return;
        }
        if (current.Duration > 0 && duration != current.Duration)
        {
            duration = current.Duration;
            DrawMarks();
        }
        if (!current.Loaded || !current.HasPosition || scrubbing || current.Buffering) return;
        if (current.Position != position)
        {
            lastAdvance = now;
            if (badAudioSince == 0 && current.Position > recoveryStart + 3) recoveryAttempts = 0;
        }
        position = resume = current.Position;
        DrawProgress();
        if (duration <= 0 || paused) return;
        CheckSponsors();
        PositionChanged?.Invoke(position, duration);
    }

    private void Error(string message)
    {
        Stop();
        Message.Text = message;
        Failure.Visibility = Visibility.Visible;
        Reveal();
        Failed?.Invoke(message);
    }

    private void Stop()
    {
        seekStarted = 0;
        timer.Stop();
        HidePreview();
        storyboard = null;
        cachedSheet = null;
        request?.Cancel();
        request?.Dispose();
        request = null;
        captionRequest?.Cancel();
        if (disposed)
        {
            engine?.Dispose();
            engine = null;
        }
        else engine?.StopFile();
        foreach (var file in subtitleFiles)
        {
            try { System.IO.File.Delete(file); } catch (System.IO.IOException) { }
        }
        subtitleFiles.Clear();
        Undo.Visibility = Spinner.Visibility = Visibility.Collapsed;
        if (menu != null) menu.IsOpen = false;
    }

    public void Dispose()
    {
        disposed = true;
        sponsorRequest?.Cancel();
        sponsorRequest?.Dispose();
        PresentationSource.RemoveSourceChangedHandler(this, SourceChanged);
        LayoutUpdated -= LayoutChanged;
        Disconnect();
        Stop();
        ((RotateTransform)Spinner.RenderTransform).BeginAnimation(RotateTransform.AngleProperty, null);
    }

    internal void SetSuggestions(IEnumerable<Video> videos, Action<Video> open, CancellationToken token)
    {
        Suggestions.Children.Clear();
        foreach (var video in videos.Where(v => v.Id.Length > 0 && v.Id != videoId).DistinctBy(v => v.Id).Take(3))
        {
            var panel = new StackPanel { Width = 224, FlowDirection = FlowDirection.LeftToRight };
            var cover = Elements.Block("Surface", 224, 126);
            Pictures.Fill(cover, video.Thumbnail, 448, token);
            panel.Children.Add(cover);
            var title = Elements.EmojiLabel(video.Title);
            title.TextWrapping = TextWrapping.Wrap;
            title.FontWeight = FontWeights.SemiBold;
            title.TextAlignment = TextAlignment.Left;
            title.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            title.Height = 40;
            title.LineHeight = 20;
            title.Margin = new Thickness(0,8,0,0);
            panel.Children.Add(title);
            var channel = Elements.EmojiLabel(video.Channel, "Caption", "TextSecondary");
            channel.Margin = new Thickness(0,4,0,0);
            panel.Children.Add(channel);
            panel.Children.Add(Elements.Label(video.Views, "Caption", "TextSecondary"));
            var button = Elements.ButtonFor("", () => open(video));
            button.Width = 224;
            button.Height = double.NaN;
            button.Padding = default;
            button.Content = panel;
            button.ToolTip = video.Title;
            Suggestions.Children.Add(button);
        }
    }

    private void TogglePause()
    {
        if (ended) { paused = false; _ = LoadAsync(0); return; }
        paused = !paused;
        if (paused) PlaybackInterrupted?.Invoke();
        engine?.Command("set", "pause", paused ? "yes" : "no");
        UpdateButtons();
        Reveal();
    }

    private long seekStarted;
    private double seekTarget, sentTarget, recoveryStart;

    private void SendSeek(PlayerEngine current)
    {
        sentTarget = seekTarget;
        lastAdvance = seekStarted = Environment.TickCount64;
        badAudioSince = 0;
        current.Command("seek", PlayerEngine.Number(sentTarget), "absolute+exact");
    }

    public void Seek(double seconds, bool exact = false)
    {
        if (disposed || ended || request == null || duration <= 0 || !double.IsFinite(seconds)) return;
        position = Math.Clamp(seconds, 0, duration);
        PlaybackInterrupted?.Invoke();
        resume = seekTarget = position;
        PlayerEngine.Log("seek", position);
        // Serialize network seeks. During reconnection Start reads the latest resume value.
        if (!resolving && engine != null && seekStarted == 0) SendSeek(engine);
        DrawProgress();
        Reveal();
    }

    private void ToggleCaptions()
    {
        if (SubtitleUrl == null) return;
        captions = !captions;
        if (engine?.Loaded == true) ApplyCaptions();
        UpdateButtons();
    }

    private string AudioLabel(string code)
    {
        if (code == "") return "По умолчанию";
        string lang = code.Split('-')[0];
        bool regional = tracks.Keys.Count(k => k.Split('-')[0] == lang) > 1;
        string name = PlayerResolver.LanguageName(regional ? code : lang);
        return originalLanguage == "" ? name : name + (code == originalLanguage ? " — оригинал" : " — дубляж");
    }

    private Dictionary<string,string[]> captionTracks = [];
    private string captionName = "";
    private readonly List<string> subtitleFiles = [];
    private CancellationTokenSource? captionRequest;

    private void SwitchAudio(string selected)
    {
        if (language == selected || engine is not { Loaded:true }) return;
        if (!tracks.ContainsKey(selected)) { Failed?.Invoke("Дорожка недоступна"); return; }
        // Open both streams at the same timestamp. Adding another demuxer to
        // the playing file can leave the video waiting on the old audio clock.
        language = selected;
        _ = LoadAsync(position, prepared: activeSource);
    }

    private async void ApplyCaptions()
    {
        captionRequest?.Cancel();
        if (engine is not { } current) return;
        current.Command("set", "sub-visibility", captions ? "yes" : "no");
        if (!captions || attached || !captionTracks.TryGetValue(captionName, out var urls)) return;
        captionRequest?.Dispose();
        captionRequest = new();
        var token = captionRequest.Token;
        try
        {
            var vtt = await SponsorService.Subtitles(urls, token);
            token.ThrowIfCancellationRequested();
            var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"monotube-{Guid.NewGuid():N}.vtt");
            subtitleFiles.Add(path);
            await System.IO.File.WriteAllTextAsync(path, vtt, token);
            token.ThrowIfCancellationRequested();
            current.AddTrack("sub-add", path, ok =>
            {
                if (token.IsCancellationRequested) return;
                attached = ok;
                if (!ok)
                {
                    captions = false;
                    UpdateButtons();
                    Failed?.Invoke("Плеер не принял субтитры");
                }
            });
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch
        {
            if (token.IsCancellationRequested) return;
            captions = false;
            current.Command("set", "sub-visibility", "no");
            UpdateButtons();
            Failed?.Invoke("Не удалось загрузить субтитры.");
        }
    }

    public bool HandleKey(Key key)
    {
        if (disposed) return false;
        switch (key)
        {
            case Key.Space or Key.K: TogglePause(); break;
            case Key.J: Seek(position - 10); break;
            case Key.L: Seek(position + 10); break;
            case Key.Left: Seek(position - 5); break;
            case Key.Right: Seek(position + 5); break;
            case Key.Up: SetVolume(volume + 5, false); break;
            case Key.Down: SetVolume(volume - 5, false); break;
            case Key.M: SetVolume(volume == 0 ? 50 : volume, !muted && volume > 0); break;
            case Key.T when !fullscreen && !mini: ToggleTheater?.Invoke(); break;
            case Key.F: ToggleFullScreen?.Invoke(); break;
            case Key.I: ToggleMini?.Invoke(); break;
            case Key.C: ToggleCaptions(); break;
            case Key.Escape when fullscreen: ToggleFullScreen?.Invoke(); break;
            case Key.Escape when mini: ToggleMini?.Invoke(); break;
            case Key.OemComma: SetSpeed(Math.Max(.25, speed - .25)); break;
            case Key.OemPeriod: SetSpeed(Math.Min(2, speed + .25)); break;
            default: return false;
        }
        Reveal();
        return true;
    }

    private static Visibility VisibleIf(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    private void Reveal()
    {
        lastInput = Environment.TickCount64;
        UpdateVisibility();
    }

    private void UpdateVisibility()
    {
        bool failed = Failure.Visibility == Visibility.Visible;
        bool show = mini || paused || failed || scrubbing || Bar.IsMouseOver || Volume.IsMouseCaptured || menu?.IsOpen == true
            || Environment.TickCount64 - lastInput < 2500;
        Cursor = show ? null : Cursors.None;
        Bar.Visibility = VisibleIf(!ended && !mini && show && !failed);
        Compact.Visibility = VisibleIf(mini && (IsMouseOver || Overlay.IsMouseOver));
        MiniPlay.Visibility = VisibleIf(!failed && Spinner.Visibility != Visibility.Visible);
        Shade.Visibility = VisibleIf(!ended && !mini && show);
        if (!show) HidePreview();
        UpdateOverlays();
    }

    private void SurfaceDown(object sender, MouseButtonEventArgs e)
    {
        if (mini || e.Handled || Track.IsMouseOver || Sound.IsMouseOver || Failure.IsVisible) return;
        if (e.ClickCount == 1) TogglePause();
        if (e.ClickCount == 2)
        {
            TogglePause();
            ToggleFullScreen?.Invoke();
        }
        e.Handled = true;
    }

    private void Disconnect()
    {
        ToolsPopup.IsOpen = BusyPopup.IsOpen = false;
        if (menu != null) menu.IsOpen = false;
        if (owner == null) return;
        owner.LocationChanged -= Moved;
        owner.StateChanged -= Moved;
        owner.Activated -= Moved;
        owner.Deactivated -= Moved;
        owner = null;
    }

    private void SourceChanged(object sender, SourceChangedEventArgs e)
    {
        Disconnect();
        if (e.NewSource?.RootVisual is not Window window) return;
        owner = window;
        owner.LocationChanged += Moved;
        owner.StateChanged += Moved;
        owner.Activated += Moved;
        owner.Deactivated += Moved;
        UpdateOverlays();
    }

    private void Moved(object? sender, EventArgs e)
    {
        // WPF Popup doesn't track moves of its parent HWND. Changing the offset
        // forces WPF to re-evaluate PlacementTarget even when layout is unchanged.
        if (ToolsPopup.IsOpen) ToolsPopup.HorizontalOffset = ToolsPopup.HorizontalOffset == 0 ? .01 : 0;
        if (BusyPopup.IsOpen) BusyPopup.VerticalOffset += .01;
        UpdateOverlays();
    }

    private void LayoutChanged(object? sender, EventArgs e) => UpdateOverlays();
    private double ActualBarHeight() => Bar.ActualHeight + Bar.Margin.Bottom;
    private double previousClip;

    private void UpdateOverlays()
    {
        if (disposed || owner == null || !IsVisible || ActualWidth <= 0 || ActualHeight <= 0 ||
            owner.WindowState == WindowState.Minimized || !owner.IsActive && !mini)
        {
            ToolsPopup.IsOpen = BusyPopup.IsOpen = false;
            return;
        }
        double clip = PlayerHost.ClippedTop(this);
        double visible = Math.Max(0, ActualHeight - clip);
        bool showControls = Bar.Visibility == Visibility.Visible || Compact.Visibility == Visibility.Visible
            || Undo.Visibility == Visibility.Visible;
        if (showControls && visible > 0 && visible >= Math.Min(ActualHeight, ActualBarHeight()))
        {
            // Reserve preview space before hover so the native popup stays still.
            double height = mini ? ActualHeight : Math.Max(Shade.Height, 204);
            Overlay.Width = ActualWidth;
            Overlay.Height = Math.Min(visible, height);
            ToolsPopup.VerticalOffset = ActualHeight - Overlay.Height;
            ToolsPopup.IsOpen = true;
        }
        else ToolsPopup.IsOpen = false;
        BusyPopup.HorizontalOffset = (ActualWidth - Spinner.Width) / 2;
        BusyPopup.VerticalOffset = (ActualHeight - Spinner.Height) / 2;
        BusyPopup.IsOpen = Spinner.Visibility == Visibility.Visible && BusyPopup.VerticalOffset >= clip;
        if (previousClip == clip) return;
        previousClip = clip;
        if (ToolsPopup.IsOpen) ToolsPopup.HorizontalOffset = ToolsPopup.HorizontalOffset == 0 ? .01 : 0;
        if (BusyPopup.IsOpen) BusyPopup.HorizontalOffset += .01;
    }

    private static string SpeedText(double value) => $"{value:0.##}×";
    private static string QualityText(int value) => value == 0 ? "Авто" : $"{value}p";

    private void UpdateButtons()
    {
        StateChanged?.Invoke();
        foreach (var b in new[] { MiniPlay, Play })
        {
            b.Tag = "play";
            if (paused && !ended) Theme.SetIcon(b, Geometry.Parse("M7 5l12 7-12 7z"));
            else Theme.UseIcon(b, ended ? "arrow_sync" : "pause");
        }
        MiniPlay.ToolTip = Play.ToolTip = ended ? "Смотреть снова" : paused ? "Воспроизвести (K)" : "Пауза (K)";
        Captions.IsEnabled = SubtitleUrl != null;
        bool cc = captions && SubtitleUrl != null;
        Captions.Background = cc ? Brushes.White : Brushes.Transparent;
        Captions.Foreground = cc ? Brushes.Black : Brushes.White;
    }

    private void SetSpeed(double value)
    {
        speed = value;
        engine?.Command("set", "speed", PlayerEngine.Number(value));
        UpdateButtons();
    }

    private void ChangeVolume(MouseEventArgs e) => SetVolume(100 * Fraction(Volume, e), false);

    private void SetVolume(double value, bool mute)
    {
        volume = Math.Clamp(value, 0, 100);
        muted = mute || volume == 0;
        engine?.Command("set", "volume", PlayerEngine.Number(muted ? 0 : volume));
        Theme.SetIcon(Mute, Geometry.Parse(muted ? "M4 9v6h4l5 4V5L8 9zM16 9l6 6M16 15l6-6" : "M4 9v6h4l5 4V5L8 9zM16 9a4 4 0 0 1 0 6M18 6a8 8 0 0 1 0 12"));
        Level.Width = muted ? 0 : Volume.Width * volume / 100;
        VolumeThumb.RenderTransform = new TranslateTransform(Level.Width - VolumeThumb.Width / 2, 0);
    }

    private void SlideVolume(bool show)
    {
        if (Volume.IsMouseCaptured) return;
        double width = show ? Volume.Width + Volume.Margin.Left + Volume.Margin.Right : 0;
        SliderHost.Width = width;
        if (show) Theme.Reveal(SliderHost, 160);
    }

    private void OpenOptions()
    {
        Reveal();
        var popup = new ContextMenu
        {
            Width = 280, MaxHeight = Math.Max(160, ActualHeight - 80),
            // The control bar is itself a Popup and may be rebuilding its HWND.
            PlacementTarget = Options.IsLoaded && Options.IsVisible ? Options : this,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Top,
            Background = (Brush)FindResource("Surface"), Foreground = (Brush)FindResource("Text"),
            BorderBrush = (Brush)FindResource("BorderBrush")
        };
        // Keep the same popup and mouse capture when switching levels.
        void Section<T>(string name, T[] choices, T current, Func<T, string> label, Action<T> choose)
        {
            var section = new MenuItem { Header = name + " · " + label(current), StaysOpenOnClick = true };
            popup.Items.Add(section);
            section.Click += (_, _) =>
            {
                popup.Items.Clear();
                foreach (var item in choices)
                {
                    var option = new MenuItem { Header = label(item), IsChecked = Equals(current, item) };
                    option.Click += (_, _) => choose(item);
                    popup.Items.Add(option);
                }
            };
        }
        Section("Качество", Qualities, quality, QualityText, async q =>
        {
            if (q == quality) return;
            quality = q;
            await LoadAsync(position, prepared: activeSource?.AtQuality(q));
        });
        Section("Скорость", Speeds, speed, SpeedText, SetSpeed);
        if (tracks.Count > 1) Section("Звук", tracks.Keys.ToArray(), language, AudioLabel, SwitchAudio);
        menu = popup;
        popup.Closed += (_, _) => Reveal();
        popup.IsOpen = true;
    }
}
