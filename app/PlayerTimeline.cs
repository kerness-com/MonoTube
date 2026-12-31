using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MonoTube;

internal sealed partial class PlayerView
{
    private static readonly HttpClient Images = new(new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(8), MaxResponseContentBufferSize = 8 * 1024 * 1024
    };
    private PlayerResolver.Storyboard? storyboard;
    private BitmapSource? cachedSheet;
    private int sheetIndex = -1, tileIndex;
    private CancellationTokenSource? previewRequest;
    private (double Start, double End)[] sponsors = [];
    private readonly HashSet<double> skipped = [];
    private double undoPosition;
    private long undoUntil;

    private static double Fraction(FrameworkElement target, MouseEventArgs e) =>
        Math.Clamp(e.GetPosition(target).X / Math.Max(1, target.ActualWidth), 0, 1);

    private static string Time(double seconds)
    {
        var time = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return time.TotalHours < 1 ? time.ToString(@"m\:ss") : $"{(int)time.TotalHours}:{time:mm\\:ss}";
    }

    private void DrawProgress()
    {
        Clock.Text = Time(position) + (duration > 0 ? " / " + Time(duration) : "");
        Played.Width = duration > 0 ? Track.ActualWidth * Math.Clamp(position / duration, 0, 1) : 0;
        Buffered.Width = duration > 0 ? Track.ActualWidth * Math.Clamp((engine?.Buffered ?? 0) / duration, 0, 1) : 0;
        Thumb.RenderTransform = new TranslateTransform(Played.Width - Thumb.Width / 2, 0);
    }

    public void SetSponsors(IEnumerable<(double Start, double End)> segments)
    {
        sponsors = segments.Where(s => s.Start >= 0 && s.End > s.Start && double.IsFinite(s.End)).ToArray();
        skipped.Clear();
        Undo.Visibility = Visibility.Collapsed;
        DrawMarks();
    }

    private void DrawMarks()
    {
        Marks.Children.Clear();
        if (duration <= 0) return;
        foreach (double time in chapters.Where(t => t > 0 && t < duration))
            Marks.Children.Add(new Border { Width = 3, Height = 6, Background = Brushes.Black,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(time / duration * Track.ActualWidth, 0, 0, 0) });
        foreach (var (start, end) in sponsors.Where(s => s.Start < duration))
        {
            Marks.Children.Add(new Border
            {
                Style = (Style)FindResource("ProgressLine"), Background = (Brush)FindResource("Sponsor"),
                Width = (Math.Min(end, duration) - start) / duration * Track.ActualWidth,
                Margin = new Thickness(start / duration * Track.ActualWidth, 0, 0, 0)
            });
        }
    }

    internal bool AutoSkip { get; set; }
    private CancellationTokenSource? sponsorRequest;

    private async Task LoadSponsors(string id, CancellationToken token)
    {
        try
        {
            var ranges = await SponsorService.Lookup(id, token);
            if (token.IsCancellationRequested) return;
            if (ranges.Length == 0)
            {
                if (!AutoSkip || AccountWindow.GeminiKey() is not { Length: > 0 } key) return;
                var urls = captionTracks.Values.FirstOrDefault();
                if (urls == null) return;
                ranges = await SponsorService.Analyze(key, urls, token);
            }
            if (!token.IsCancellationRequested) SetSponsors(ranges);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch { if (!token.IsCancellationRequested) Failed?.Invoke("Не удалось получить рекламные отрезки"); }
    }

    private void CheckSponsors()
    {
        if (paused || !AutoSkip) return;
        foreach (var (start, end) in sponsors)
        {
            if (position < start || position >= end || !skipped.Add(start)) continue;
            undoPosition = start;
            // SponsorBlock timings can refer to an older, longer edit.
            if (end >= duration)
            {
                TogglePause();
                Seek(Math.Max(0, duration - .25), true);
            }
            else Seek(end, true);
            undoUntil = Environment.TickCount64 + 5000;
            Undo.Visibility = Visibility.Visible;
            return;
        }
    }

    private void HidePreview()
    {
        Preview.Visibility = Visibility.Collapsed;
        previewRequest?.Cancel();
        previewRequest?.Dispose();
        previewRequest = null;
    }

    private async void Hover(MouseEventArgs e)
    {
        if (duration <= 0) return;
        double fraction = Fraction(Track, e);
        double seconds = fraction * duration;
        if (scrubbing) { position = seconds; DrawProgress(); }
        PreviewTime.Text = Time(seconds);
        Preview.Visibility = Visibility.Visible;
        UpdateOverlays();
        var origin = Track.TranslatePoint(new Point(Track.ActualWidth * fraction, 0), Overlay);
        double center = Math.Clamp(origin.X, Still.Width / 2, Math.Max(Still.Width / 2, ActualWidth - Still.Width / 2));
        Preview.Measure(new Size(Still.Width, double.PositiveInfinity));
        Preview.RenderTransform = new TranslateTransform(center - Still.Width / 2, Overlay.Height - ActualBarHeight() - Preview.DesiredSize.Height);
        if (storyboard is not { } board) { Still.Source = null; return; }

        int index = 0;
        while (index < board.Sheets.Length - 1 && seconds >= board.Sheets[index].Duration)
            seconds -= board.Sheets[index++].Duration;
        int count = board.Rows * board.Columns;
        int tile = Math.Min(count - 1, (int)(count * seconds / board.Sheets[0].Duration));
        if (index == sheetIndex && previewRequest != null && tile == tileIndex) return;
        tileIndex = tile;
        if (index != sheetIndex || cachedSheet == null)
        {
            if (index == sheetIndex && previewRequest != null) return;
            previewRequest?.Cancel();
            previewRequest?.Dispose();
            previewRequest = new();
            var token = previewRequest.Token;
            sheetIndex = index;
            Still.Source = null;
            cachedSheet = null;
            try
            {
                await Task.Delay(120, token);
                var bytes = await Images.GetByteArrayAsync(board.Sheets[index].Url, token);
                var image = await Task.Run(() =>
                {
                    using var stream = new MemoryStream(bytes);
                    var bitmap = BitmapFrame.Create(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
                    bitmap.Freeze();
                    return bitmap;
                }, token);
                if (token.IsCancellationRequested) return;
                cachedSheet = image;
            }
            catch { return; } // The time label is useful even if a storyboard has expired.
        }
        int width = cachedSheet.PixelWidth / board.Columns, height = cachedSheet.PixelHeight / board.Rows;
        if (width == 0 || height == 0) return;
        Still.Source = new CroppedBitmap(cachedSheet, new Int32Rect(tileIndex % board.Columns * width,
            tileIndex / board.Columns * height, width, height));
        Preview.Measure(new Size(Still.Width, double.PositiveInfinity));
        Preview.RenderTransform = new TranslateTransform(center - Still.Width / 2, Overlay.Height - ActualBarHeight() - Preview.DesiredSize.Height);
    }
}
