using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace MonoTube;
public partial class AccountWindow
{
    private string folder = "";
    private void LogCheck(string s) => File.AppendAllText(Path.Combine(folder,"report.txt"),s+Environment.NewLine);
    private void Shot(string name, double scale=1)
    {
        var bmp = new RenderTargetBitmap((int)(Root.ActualWidth*scale),(int)(Root.ActualHeight*scale),96*scale,96*scale,PixelFormats.Pbgra32);
        bmp.Render(Root);
        var encoder=new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        using var output=File.Create(Path.Combine(folder,name+".png"));
        encoder.Save(output);
    }
    internal async Task RunChecks(string mode)
    {
        folder=Path.GetFullPath(".tools/verification/"+mode);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder,"report.txt"),"");
        var crash=new FileInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MonoTube-v2","logs","crash.log"));
        long prior=crash.Exists?crash.Length:0;
        try
        {
            Width=1280;Height=800;
            if(mode.StartsWith("scroll")) await RecordScroll(mode);
            else if(mode=="media") await MediaCheck();

            crash.Refresh();
            if(crash.Exists && crash.Length!=prior) throw new Exception("crash.log changed");
            LogCheck("PASS");
        }
        catch(Exception ex){LogCheck("FAIL "+ex.GetType().Name+" "+ex.Message+" "+ex.StackTrace);}
        finally {Close();}
    }
    private async Task MediaCheck()
    {
        await Task.Delay(4200);
        var item=loadedVideos.First(v=>v.Id.Length==11);
        Open(item);
        for(int i=0;i<180 && (player?.MediaDuration is not >0 || nextRelated==null);i++) await Task.Delay(250);
        if(player==null || nextRelated==null || transport==null)throw new InvalidOperationException();
        WindowState=WindowState.Minimized;
        await Task.Delay(1000);
        var manager=await Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        foreach(var session in manager.GetSessions())
        {
            var meta=await session.TryGetMediaPropertiesAsync();
            if(meta?.Title!=item.Title||!session.SourceAppUserModelId.Contains("MonoTube",StringComparison.OrdinalIgnoreCase)) continue;
            LogCheck($"session matched, thumbnail={meta.Thumbnail!=null}");
            if(meta.Thumbnail==null) throw new InvalidOperationException();
            using var stream=await meta.Thumbnail.OpenReadAsync();
            LogCheck($"cover {stream.Size}");
            if(stream.Size==0||!await session.TryPauseAsync())throw new InvalidOperationException();
            await Task.Delay(600);
            if(!player.IsPaused)throw new InvalidOperationException();
            LogCheck("paused");
            var pos=player.ResumePosition;
            if(!await session.TryPlayAsync())throw new InvalidOperationException();
            await Task.Delay(1500);
            if(player.IsPaused||player.ResumePosition<=pos)throw new InvalidOperationException();
            LogCheck("playing");
            var next=nextRelated;
            if(!await session.TrySkipNextAsync())throw new InvalidOperationException();
            await Task.Delay(800);
            if(playing?.Id!=next.Id || WindowState!=WindowState.Minimized)throw new InvalidOperationException();
            LogCheck("next while minimized");
            return;
        }
        throw new InvalidOperationException("Session not found");
    }
    private async Task RecordScroll(string mode)
    {
        if(mode.Contains("native"))Page.MouseWheel-=PageWheel;
        await Task.Delay(3600);
        Go(new("home"),false);
        await Task.Delay(120);
        var sw=Stopwatch.StartNew();
        for(int i=0;i<52;i++)
        {
            if(i%3==1 && i<31)Page.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice,0,-120){RoutedEvent=Mouse.MouseWheelEvent});
            await Task.Delay(35);
            var c=results?.Children.OfType<FrameworkElement>().FirstOrDefault();
            double y(UIElement? x)=>x?.TranslatePoint(default,Root).Y??-1;
            LogCheck(FormattableString.Invariant($"{i} {sw.ElapsedMilliseconds} {Scroller.VerticalOffset:F2} {y(Header)} {y(Page)} {y(c):F2} {c?.GetHashCode()} {loadedVideos.Count} {y(resumeGrid)}"));
            Shot(i.ToString("00"),.5);
        }
    }
}