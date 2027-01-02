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
        if (!System.Text.RegularExpressions.Regex.IsMatch(mode, @"^[a-z-]+$"))
            throw new ArgumentException("Invalid UI test name");
        folder=Path.GetFullPath(".tools/verification/"+mode);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder,"report.txt"),"");
        var crash=new FileInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MonoTube-v2","logs","crash.log"));
        long prior=crash.Exists?crash.Length:0;
        try
        {
            prefs.Sponsors=false;
            Width=1280;Height=800;
            if(mode.StartsWith("scroll")) await RecordScroll(mode);
            else if(mode=="read-history")
            {
                var feed=await Catalog.Get("history");
                foreach(var v in feed.Items.Take(2)) LogCheck($"duration={Seconds(v)} seconds={v.ResumeSeconds} progress={v.Progress}");
            }
            else if(mode=="history-check" || mode=="switch") await CheckSwitch(mode=="history-check");
            else if(mode=="inventory") await Inventory();
            else if(mode=="media") await MediaCheck();
            else if(mode=="smoke" || mode=="full") await Videos(mode=="smoke"?1:15);
            else if(mode=="pages") await Pages();
            else throw new ArgumentException("unknown mode");
            crash.Refresh();
            if(crash.Exists && crash.Length!=prior) throw new Exception("crash.log changed");
            LogCheck("PASS");
        }
        catch(Exception ex){LogCheck("FAIL "+ex.GetType().Name+" "+ex.Message+" "+ex.StackTrace);}
        finally {Close();}
    }
    private static IEnumerable<T> Children<T>(DependencyObject root) where T:DependencyObject
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
        {
            var child=VisualTreeHelper.GetChild(root,i);
            if(child is T match)yield return match;
            foreach(var item in Children<T>(child))yield return item;
        }
    }
    private async Task Pages()
    {
        await Task.Delay(3800);
        await PlayerView.Until(()=>loadedVideos.Count>0,"home");
        var channel=loadedVideos.First(x=>x.ChannelId.Length>0).ChannelId;
        Shot("home",.5);
        var card=(FrameworkElement)results!.Children[0];
        if(card.ContextMenu==null)throw new Exception("card menu missing");
        {
            card.ContextMenu.PlacementTarget=card;
            card.ContextMenu.IsOpen=true;
            await Task.Delay(320);
            if(!card.ContextMenu.IsOpen)throw new Exception("card menu");
            card.ContextMenu.IsOpen=false;
        }
        for(int i=0;i<12;i++)PlayerView.Click(i%2==0?Profile:Home);
        await Task.Delay(900);
        foreach(var routeTo in new Route[]{new("subscriptions"),new("search","MonoTube"),new("channel",channel),new("history"),new("liked"),new("later"),new("playlists"),new("downloads"),new("profile"),new("settings")})
        {
            Go(routeTo);
            if(routeTo.Kind is not ("profile" or "settings" or "downloads"))
                await PlayerView.Until(()=>results!=null,"open "+routeTo.Kind,20000);
            await Task.Delay(1600);
            if(Page.Children.Count==0||route!=routeTo)throw new Exception("page "+routeTo.Kind);
            Shot(route.Kind,.5);LogCheck($"page {route.Kind} items={loadedVideos.Count}");
            if(LibraryTab.TranslatePoint(new Point(LibraryTab.ActualWidth,0),Root).X >
                SearchArea.TranslatePoint(default,Root).X)throw new Exception("navigation overlaps search");
            if(route.Kind=="playlists" && loadedVideos.FirstOrDefault(x=>x.PlaylistId!="" && !x.PlaylistId.StartsWith("WL")) is {} playlist)
            {
                Go(new("playlist",playlist.PlaylistId));
                await PlayerView.Until(()=>results!=null,"playlist");
                await Task.Delay(600);Shot("playlist",.5);LogCheck("playlist");
            }
        }
        foreach(var name in new[]{"Внешний вид","Воспроизведение","Спонсоры","Горячие клавиши","Аккаунт"})
        {
            var section=Children<Button>(Page).First(b=>Equals(b.Content,name));
            PlayerView.Click(section);await Task.Delay(320);
            LogCheck("settings "+name);
            if(name=="Воспроизведение")
            {
                var toggle=Children<Button>(Page).First(b=>b.Content is Border);
                PlayerView.Click(toggle);await Task.Delay(260);PlayerView.Click(toggle);
                var selector=Children<Button>(Page).First(b=>b.Content is string s && s.Contains("▾"));
                PlayerView.Click(selector);await Task.Delay(380);
                var menu=PresentationSource.CurrentSources.OfType<System.Windows.Interop.HwndSource>()
                    .SelectMany(s=>s.RootVisual==null?Enumerable.Empty<ContextMenu>():Children<ContextMenu>(s.RootVisual)).FirstOrDefault(m=>m.IsOpen);
                if(menu==null)throw new Exception("settings menu");
                menu.IsOpen=false;
            }
        }
        PlayerView.Click(Home);await Task.Delay(1000);
    }
    private async Task CheckSwitch(bool historyCheck)
    {
        prefs.ContinuePlayback=false;
        await Task.Delay(2500);
        var home=await Catalog.Get("home");
        var prior=historyCheck ? (await Catalog.Get("history")).Items.Select(v=>v.Id).ToHashSet() : [];
        var item=home.Items.First(v=>v.Id.Length==11 && Seconds(v)>90 && (!historyCheck || Seconds(v)<500)
            && Progress(v)==0 && !prior.Contains(v.Id));
        verifyHistory=historyCheck;
        Open(item);
        var view=player ?? throw new Exception("no player");
        LogCheck("checking playback");
        await view.Flow();
        if(historyCheck)
        {
            await PlayerView.Until(()=>view.ResumePosition>=30,"history playback",60000);
            PlayerView.Click(view.Play);
            await tracking;
            for(int i=0;i<5;i++)
            {
                await Task.Delay(3000);
                var match=(await Catalog.Get("history")).Items.FirstOrDefault(v=>v.Id==item.Id);
                LogCheck($"history found={match!=null} progress={match?.Progress}% accountSeconds={match?.ResumeSeconds} seconds={view.ResumePosition:F1} duration={view.MediaDuration:F1}");
                if(match?.Progress>0 || match?.ResumeSeconds>0) return;
            }
            throw new Exception("history position missing");
        }
        var original=view.Engine;
        LogCheck("enter fullscreen");
        view.PrepareSwitch();
        FullScreen();
        await PlayerView.Until(()=>view.Suggestions.Children.Count>0,"suggestions",20000);
        LogCheck("seek to end");
        view.FinishVideo();
        await PlayerView.Until(()=>view.Finished,"EOF",30000);
        PlayerView.Click((Button)view.Suggestions.Children[0]);
        if(playing?.Id==item.Id || !fullScreen || player!=view) throw new Exception("fullscreen switch");
        LogCheck("checking playback");
        await view.Flow();
        view.AssertSwitch(original);
        ToggleMini();
        var window=mini;
        Open(item);
        LogCheck("checking playback");
        await view.Flow();
        if(window==null || mini!=window || player!=view) throw new Exception("mini switch");
        view.AssertSwitch(original);
    }

    private async Task Videos(int count)
    {
        prefs.ContinuePlayback=false;
        prefs.Speed=1;
        prefs.Quality=1080;
        await Task.Delay(3500);
        var path=Path.GetFullPath(".tools/verification/inventory");
        var pool=System.Text.Json.JsonSerializer.Deserialize<Video[]>(File.ReadAllText(Path.Combine(path,"pool.json")))!;
        var rows=File.ReadLines(Path.Combine(path,"report.txt")).Select(s=>s.Split(' ')).Where(p=>p.Length==7 && p[2]=="0").ToArray();
        var indices=new[]{rows.First(p=>int.Parse(p[3])>1&&p[5]=="1080"&&p[6]=="60"),rows.First(p=>int.Parse(p[1]) is >20 and <240),rows.First(p=>int.Parse(p[1])>2400)}
            .Concat(rows).Select(p=>int.Parse(p[0])).Distinct().Take(count).ToArray();
        if(indices.Length!=count)throw new Exception("pool too small");
        int failures=0;
        foreach(var i in indices)
        {
            LogCheck($"video {i} begin {DateTime.Now:T}");
            try
            {
                Open(pool[i]);
                await PlayerView.Until(()=>player!=null && playing?.Id==pool[i].Id,"open");
                await player!.VerifyPlayback(LogCheck,stage=>Shot($"{i}-{stage}",.5));
                LogCheck($"video {i} ok");
            }
            catch(Exception ex)
            {
                failures++;
                LogCheck($"video {i} FAIL {ex.Message} {ex.StackTrace}");
                Shot($"{i}-error",.5);
                StopPlayer();
            }
        }
        if(failures>0)throw new Exception($"failed videos {failures}");
        var checks=File.ReadAllLines(Path.Combine(folder,"report.txt"));
        if(count==15 && (!checks.Contains("1080p60 verified") || !checks.Contains("track switched") ||
            !checks.Contains("subtitles on/off") || checks.Count(x=>x=="EOF ok")!=15))
            throw new Exception("missing format or feature coverage");
    }
    private async Task Inventory()
    {
        await Task.Delay(4500);
        var list=loadedVideos.ToList();
        for(int i=0;i<3 && more!="" && list.Count<65;i++)
        {
            var feed=await Catalog.Get("home", continuation:more,token:scope.Token);
            more=feed.Continuation;
            list.AddRange(feed.Items);
        }
        var pool=list.Where(v=>v.Id.Length==11).DistinctBy(v=>v.Id).OrderBy(_=>Random.Shared.Next()).ToArray();
        File.WriteAllText(Path.Combine(folder,"pool.json"),System.Text.Json.JsonSerializer.Serialize(pool));
        LogCheck($"pool {pool.Length}");
        foreach(var (v,i) in pool.Select((x,i)=>(x,i)))
        {
            var result=await PlayerResolver.ResolveAsync(v.Id,1080,scope.Token);
            var m=result.Source;
            LogCheck($"{i} {Seconds(v)} {result.Code} {m?.Tracks.Count} {m?.Captions.Count} {m?.Height} {m?.Fps}");
            if(i>=23 && pool.Take(i+1).Any(x=>Seconds(x) is > 20 and < 240) &&
                File.ReadLines(Path.Combine(folder,"report.txt")).Skip(1).Any(x=>x.Split(' ') is {Length:7} p &&
                    int.TryParse(p[3],out var count) && count>1 && p[5]=="1080" && p[6]=="60"))break;
        }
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
internal sealed partial class PlayerEngine
{
    [System.Runtime.InteropServices.DllImport("libmpv-2")]
    private static extern int mpv_get_property(nint handle,string name,int format,out double value);
    internal double ReadNumber(string key) => !disposed && mpv_get_property(handle,key,5,out var n)>=0?n:double.NaN;
}
internal sealed partial class PlayerView
{
    internal static void Click(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    internal static async Task Until(Func<bool> ok,string stage,int ms=30000)
    {
        var watch=Stopwatch.StartNew();
        while(!ok())
        {
            if(watch.ElapsedMilliseconds>ms)throw new TimeoutException(stage);
            await Task.Delay(100);
        }
    }
    internal PlayerEngine Engine=>engine!;
    internal Task Flow()=>CheckFlow("switch");
    internal void PrepareSwitch(){SetSpeed(1.25);SetVolume(35,false);}
    internal void FinishVideo()=>Seek(duration-1.5,true);
    internal void AssertSwitch(PlayerEngine original)
    {
        if(engine!=original || Number("volume")!=35 || Number("speed")!=1.25) throw new Exception("engine or settings changed");
    }
    internal double Number(string key)=>engine?.ReadNumber(key)??double.NaN;
    private async Task CheckFlow(string stage)
    {
        // A seek can publish the new video time before the old audio timestamp is invalidated.
        await Until(()=>Failure.IsVisible || engine is { Loaded:true, Buffering:false } &&
            seekStarted==0 && Number("aid")>0 && Math.Abs(Number("audio-pts")-position)<.5,stage,45000);
        if(Failure.IsVisible)throw new InvalidOperationException(stage+" "+Message.Text);
        var x=position;var a=Number("audio-pts");
        await Until(()=>position>x+.15 && Number("audio-pts")>a+.1 && Math.Abs(Number("audio-pts")-position)<1,stage+" clock",30000);
    }
    private async Task SelectOption(int section,Func<MenuItem,bool> match)
    {
        Click(Options);
        var choices=menu!;
        var row=(MenuItem)choices.Items[section];
        try { await Until(()=>choices.IsOpen && choices.IsLoaded,"options",3000); }
        catch (TimeoutException)
        {
            throw new TimeoutException($"options active={owner?.IsActive} bar={Options.IsLoaded} menu={choices.IsOpen} loaded={choices.IsLoaded}");
        }
        row.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await Until(()=>choices.IsOpen && !choices.Items.Contains(row),"submenu",3000);
        var item=menu!.Items.Cast<MenuItem>().First(match);
        menu.IsOpen=false;
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await Task.Delay(150);
    }
    internal async Task VerifyPlayback(Action<string> log,Action<string> shot)
    {
        await CheckFlow("start");
        if(Number("height")>=1080 && Number("container-fps")>=59)log("1080p60 verified");
        log($"start {duration:F0}s {Number("height")}p {Number("container-fps"):F2}fps tracks={tracks.Count} subtitles={captionTracks.Count}");
        Click(Play);
        await Task.Delay(400);
        double previous=position;
        await Task.Delay(400);
        if(!paused || Math.Abs(position-previous)>.1)throw new Exception("pause");
        Click(Play);await CheckFlow("play");
        Click(Mute);await Until(()=>Number("volume")==0,"mute",3000);
        Click(Mute);await Until(()=>Number("volume")>0,"unmute",3000);
        for(int i=0;i<10;i++)
        {
            double target=duration*(1+(i*7)%10)/12;
            Seek(target,true);
            await Until(()=>Failure.IsVisible || (engine?.Loaded==true && seekStarted==0 && Math.Abs(engine.Position-target)<1),
                "landing "+i,45000);
            if(Failure.IsVisible)throw new Exception("seek "+i+" "+Message.Text);
            if(i==4 || i==9)await CheckFlow("seek"+i);
        }
        log("pause sound seeks=10");
        if(tracks.Count>1)
        {
            var old=language;
            await SelectOption(2,x=>!x.IsChecked);
            await CheckFlow("track");
            if(language==old)throw new Exception("track unchanged");
            log("track switched");
        }
        else log("single audio track");
        await SelectOption(0,x=>Equals(x.Header,"480p"));
        await CheckFlow("quality");
        if(quality!=480 || !(Number("height")<=480))throw new Exception("quality");
        log($"quality {Number("height")}p");
        if(SubtitleUrl!=null)
        {
            Click(Captions);
            await Until(()=>!captions || attached && Number("sid")>0,"subtitles",25000);
            if(!captions)throw new Exception("subtitle load");
            Click(Captions);
            log("subtitles on/off");
        }
        else log("no subtitle source");
        double narrow=ActualWidth;
        Click(Theater);await Until(()=>ActualWidth>narrow,"theater",4000);shot("wide");
        Click(Theater);await Until(()=>ActualWidth<=narrow,"narrow",4000);
        Click(Fullscreen);await Task.Delay(450);
        if(!fullscreen)throw new Exception("full");
        Click(Fullscreen);await Task.Delay(450);
        if(fullscreen)throw new Exception("exit full");
        Click(Mini);await Task.Delay(750);
        if(!mini || Window.GetWindow(this)==Application.Current.MainWindow)throw new Exception("mini");
        Click(Restore);
        await Until(()=>!mini && IsLoaded && Window.GetWindow(this)==Application.Current.MainWindow,"restore",6000);
        await CheckFlow("back");
        log("wide full mini ok");
        await Until(()=>Suggestions.Children.Count>0,"recommendations",18000);
        Seek(duration-1.5,true);
        await Until(()=>Finished,"EOF",30000);
        await Task.Delay(400);
        if(EndScreen.Visibility!=Visibility.Visible)throw new Exception("end screen");
        shot("end");
        log("EOF ok");
    }
}
