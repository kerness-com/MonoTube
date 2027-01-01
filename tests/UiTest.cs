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
            else if(mode=="zones"){
                await Task.Delay(4600);Shot("home",.5);
                var a=(FrameworkElement)results!.Children[0];var b=(FrameworkElement)results.Children[HomeColumns];
                LogCheck($"first {a.TranslatePoint(default,Root).X} gap {b.TranslatePoint(default,Root).Y-a.TranslatePoint(default,Root).Y-a.ActualHeight}");
                Open(loadedVideos.First(v=>v.Id.Length==11));
                await Task.Delay(6000);Shot("top",.5);
                Scroller.ScrollToVerticalOffset(500);await Task.Delay(650);Shot("below",.5);
            }
            
            crash.Refresh();
            if(crash.Exists && crash.Length!=prior) throw new Exception("crash.log changed");
            LogCheck("PASS");
        }
        catch(Exception ex){LogCheck("FAIL "+ex.GetType().Name+" "+ex.StackTrace);}
        finally {Close();}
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