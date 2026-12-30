using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace MonoTube;

internal sealed partial class PlayerView : UserControl, IDisposable
{
    public event Action? ToggleFullScreen, ToggleMini, CloseMini, Ended, MediaReady;
    public event Action<double, double>? PositionChanged;
    public event Action<string>? Failed;
    public string? SubtitleUrl { get; private set; }

    private static readonly double[] Speeds = [.25, .5, .75, 1, 1.25, 1.5, 1.75, 2];
    private static readonly int[] Qualities = [0, 360, 480, 720, 1080, 1440, 2160];
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private PlayerEngine? engine;
    private CancellationTokenSource? request;
    private string videoId = "";
    private int quality;
    private double speed = 1, volume = 80, position, duration, resume;
    private bool paused, muted, mini, fullscreen, disposed, captions, attached, ended, scrubbing;
    private long lastInput;
    private ContextMenu? menu;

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
            Fullscreen.Content = value ? "\uE73F" : "\uE740";
            Fullscreen.ToolTip = value ? "Выйти из полноэкранного режима (Esc)" : "Во весь экран (F)";
            Reveal();
        }
    }

    public PlayerView()
    {
        InitializeComponent();
        timer.Tick += (_, _) => Tick();
        MouseMove += (_, _) => Reveal();
        MouseEnter += (_, _) => Reveal();
        MouseLeave += (_, _) => UpdateVisibility();
        SizeChanged += (_, _) => engine?.Resize(ActualWidth);
        Track.SizeChanged += (_, _) => { DrawProgress(); DrawMarks(); };
        Surface.MouseLeftButtonDown += (_, e) =>
        {
            if (mini) return; // Mini window owns drag and double click.
            if (e.ClickCount == 1) TogglePause();
            if (e.ClickCount == 2)
            {
                TogglePause();
                ToggleFullScreen?.Invoke();
            }
            e.Handled = true;
        };
        Play.Click += (_, _) => TogglePause();
        MiniPlay.Click += (_, _) => TogglePause();
        Back.Click += (_, _) => Seek(position - 10);
        Forward.Click += (_, _) => Seek(position + 10);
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
        Rate.Click += (_, _) => Choose(Rate, Speeds, speed, SpeedText, SetSpeed);
        Quality.Click += (_, _) => Choose(Quality, Qualities, quality, QualityText,
            async q => { if (q != quality) { quality = q; await LoadAsync(position); } });
        Retry.Click += async (_, _) => await LoadAsync(resume);
        Track.MouseLeftButtonDown += (_, e) => { scrubbing = Track.CaptureMouse(); Hover(e); };
        Track.MouseMove += (_, e) => Hover(e);
        Track.MouseLeftButtonUp += (_, e) =>
        {
            if (scrubbing) Seek(Fraction(Track, e) * duration);
            Track.ReleaseMouseCapture();
        };
        Track.LostMouseCapture += (_, _) => { scrubbing = false; HidePreview(); };
        Track.MouseLeave += (_, _) => { if (!scrubbing) HidePreview(); };
        Undo.Click += (_, _) => { Undo.Visibility = Visibility.Collapsed; Seek(undoPosition); };
        if (SystemParameters.ClientAreaAnimation)
            ((RotateTransform)Spinner.RenderTransform).BeginAnimation(RotateTransform.AngleProperty,
                new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1)) { RepeatBehavior = RepeatBehavior.Forever });
        SetVolume(volume, false);
        UpdateButtons();
    }

    public Task PlayAsync(string id, int quality, double speed, double startSeconds)
    {
        videoId = id;
        this.quality = Qualities.Contains(quality) ? quality : 0;
        this.speed = double.IsFinite(speed) ? Math.Clamp(speed, .25, 2) : 1;
        paused = captions = false;
        duration = 0;
        SetSponsors([]);
        return LoadAsync(double.IsFinite(startSeconds) ? Math.Max(0, startSeconds) : 0);
    }

    private async Task LoadAsync(double start)
    {
        if (disposed) return;
        Stop();
        request = new();
        var token = request.Token;
        position = resume = start;
        ended = attached = false;
        SubtitleUrl = null;
        Video.Source = null;
        Failure.Visibility = Visibility.Collapsed;
        Spinner.Visibility = Visibility.Visible;
        UpdateButtons();
        DrawProgress();
        Reveal();
        timer.Start();
        try
        {
            var id = videoId;
            var cap = quality;
            var result = await Task.Run(() => PlayerResolver.ResolveAsync(id, cap, token), token);
            if (token.IsCancellationRequested) return;
            if (result.Source is not { } source)
            {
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
        SubtitleUrl = source.Subtitle;
        storyboard = source.Preview;
        engine = new PlayerEngine(Video, source, resume, speed, muted ? 0 : volume, paused);
        UpdateButtons();
    }

    private void Tick()
    {
        UpdateVisibility();
        if (Environment.TickCount64 >= undoUntil) Undo.Visibility = Visibility.Collapsed;
        var current = engine;
        if (current == null) return;
        bool wasLoaded = current.Loaded;
        if (!current.Poll()) { Error("Ошибка воспроизведения"); return; }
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
            Stop();
            UpdateButtons();
            Reveal();
            Ended?.Invoke();
            return;
        }
        if (duration != current.Duration)
        {
            duration = current.Duration;
            DrawMarks();
        }
        if (!current.Loaded || scrubbing || current.Buffering) return;
        position = resume = current.Position;
        DrawProgress();
        if (duration <= 0) return;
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
        timer.Stop();
        HidePreview();
        storyboard = null;
        cachedSheet = null;
        request?.Cancel();
        request?.Dispose();
        request = null;
        engine?.Dispose();
        engine = null;
        Undo.Visibility = Spinner.Visibility = Visibility.Collapsed;
        if (menu != null) menu.IsOpen = false;
    }

    public void Dispose()
    {
        disposed = true;
        Stop();
        Video.Source = null;
        ((RotateTransform)Spinner.RenderTransform).BeginAnimation(RotateTransform.AngleProperty, null);
    }

    private void TogglePause()
    {
        if (ended) { paused = false; _ = LoadAsync(0); return; }
        paused = !paused;
        engine?.Command("set", "pause", paused ? "yes" : "no");
        UpdateButtons();
        Reveal();
    }

    public void Seek(double seconds)
    {
        if (engine == null || duration <= 0 || !double.IsFinite(seconds)) return;
        position = Math.Clamp(seconds, 0, duration);
        engine.Command("seek", PlayerEngine.Number(position), "absolute+exact");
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

    private void ApplyCaptions()
    {
        if (captions && !attached && SubtitleUrl != null)
        {
            engine?.Command("sub-add", SubtitleUrl, "select");
            attached = true;
        }
        engine?.Command("set", "sub-visibility", captions ? "yes" : "no");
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
        bool show = mini || paused || failed || scrubbing || Volume.IsMouseCaptured || menu?.IsOpen == true
            || Environment.TickCount64 - lastInput < 2500;
        Cursor = show ? null : Cursors.None;
        Bar.Visibility = VisibleIf(!mini && show && !failed);
        Compact.Visibility = VisibleIf(mini && IsMouseOver);
        MiniPlay.Visibility = VisibleIf(!failed && Spinner.Visibility != Visibility.Visible);
        Shade.Visibility = VisibleIf(!mini && show);
        if (!show) HidePreview();
    }

    private static string SpeedText(double value) => $"{value:0.##}×";
    private static string QualityText(int value) => value == 0 ? "Авто" : $"{value}p";

    private void UpdateButtons()
    {
        MiniPlay.Content = Play.Content = ended ? "\uE72C" : paused ? "\uE768" : "\uE769";
        MiniPlay.ToolTip = Play.ToolTip = ended ? "Смотреть снова" : paused ? "Воспроизвести (K)" : "Пауза (K)";
        Rate.Content = SpeedText(speed);
        Quality.Content = QualityText(quality);
        Captions.IsEnabled = SubtitleUrl != null;
        Captions.Background = (Brush)FindResource(captions && SubtitleUrl != null ? "Secondary" : "TransparentBrush");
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
        Mute.Content = muted ? "\uE74F" : "\uE767";
        Level.Width = muted ? 0 : Volume.Width * volume / 100;
        VolumeThumb.RenderTransform = new TranslateTransform(Level.Width - VolumeThumb.Width / 2, 0);
    }

    private void SlideVolume(bool show)
    {
        if (Volume.IsMouseCaptured) return;
        double width = show ? Volume.Width + Volume.Margin.Left + Volume.Margin.Right : 0;
        SliderHost.BeginAnimation(WidthProperty, new DoubleAnimation(width, Theme.Motion("HoverDuration")));
    }

    private void Choose<T>(Button owner, T[] choices, T current, Func<T, string> label, Action<T> choose)
    {
        menu = new ContextMenu
        {
            PlacementTarget = owner, Placement = System.Windows.Controls.Primitives.PlacementMode.Top,
            Background = (Brush)FindResource("Surface"), Foreground = (Brush)FindResource("Text"),
            BorderBrush = (Brush)FindResource("BorderBrush")
        };
        foreach (var item in choices)
        {
            var option = new MenuItem { Header = label(item), IsChecked = Equals(current, item) };
            option.Click += (_, _) => choose(item);
            menu.Items.Add(option);
        }
        menu.Closed += (_, _) => Reveal();
        menu.IsOpen = true;
    }
}
