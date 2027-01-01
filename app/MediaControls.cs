using System.Windows.Interop;
using Windows.Media;
using Windows.Storage.Streams;

namespace MonoTube;

public partial class AccountWindow
{
    private SystemMediaTransportControls? transport;
    private Video? nextRelated;

    private void PublishMedia(Video item, PlayerView view)
    {
        try
        {
            transport = SystemMediaTransportControlsInterop.GetForWindow(new WindowInteropHelper(this).Handle);
            transport.ButtonPressed += MediaButton;
            transport.IsPlayEnabled = transport.IsPauseEnabled = true;
            transport.IsEnabled = true;
            var display = transport.DisplayUpdater;
            display.ClearAll();
            display.Type = MediaPlaybackType.Video;
            display.VideoProperties.Title = item.Title;
            display.VideoProperties.Subtitle = item.Channel;
            if (Uri.TryCreate(item.Thumbnail, UriKind.Absolute, out var image) && image.Scheme == "https" &&
                image.IsDefaultPort && image.UserInfo == "" && image.Host.EndsWith(".ytimg.com", StringComparison.Ordinal))
                display.Thumbnail = RandomAccessStreamReference.CreateFromUri(image);
            display.Update();
            view.StateChanged += UpdateTransport;
            UpdateTransport();
        }
        catch (System.Runtime.InteropServices.COMException) { ReleaseMedia(); }
    }

    private void UpdateTransport()
    {
        if (transport == null || player == null) return;
        try
        {
            transport.IsNextEnabled = queue.Count > 0 || nextRelated != null;
            transport.PlaybackStatus = player.Finished ? MediaPlaybackStatus.Stopped :
                player.IsPaused ? MediaPlaybackStatus.Paused : MediaPlaybackStatus.Playing;
        }
        catch (System.Runtime.InteropServices.COMException) { ReleaseMedia(); }
    }

    private void MediaButton(SystemMediaTransportControls sender, SystemMediaTransportControlsButtonPressedEventArgs args)
    {
        var button = args.Button;
        Dispatcher.InvokeAsync(() =>
        {
            if (player == null || transport != sender) return;
            switch (button)
            {
                case SystemMediaTransportControlsButton.Play when player.IsPaused:
                case SystemMediaTransportControlsButton.Pause when !player.IsPaused:
                    player.HandleKey(System.Windows.Input.Key.K);
                    break;
                case SystemMediaTransportControlsButton.Next:
                    if (queue.TryDequeue(out var next)) Open(next);
                    else if (nextRelated != null) Open(nextRelated);
                    break;
            }
        });
    }

    private void ReleaseMedia()
    {
        nextRelated = null;
        if (transport is not { } controls) return;
        transport = null;
        try
        {
            controls.ButtonPressed -= MediaButton;
            controls.PlaybackStatus = MediaPlaybackStatus.Closed;
            controls.IsEnabled = false;
            controls.DisplayUpdater.ClearAll();
            controls.DisplayUpdater.Update();
        }
        catch (System.Runtime.InteropServices.COMException) { }
    }
}