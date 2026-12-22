using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Collections.Generic;
using System.Windows.Threading;

sealed partial class InstallWatch {
    internal void FixtureBuildChanged(string key){
        Publish(new List<SteamInstall>(),new Dictionary<string,WatchNotice>{{key,WatchNotice.BuildChanged}});
    }
    internal void FixtureQueue(Dictionary<string,WatchNotice> queue){
        Publish(new List<SteamInstall>(),queue);
    }
}

partial class Deck {
    static void ExpectPlay(bool check,string reason){if(!check)throw new Exception("Play home: "+reason);}
    static Game ExampleTitle(int n){
        string root=@"C:\Fixture\Example"+n,id=(195000+n).ToString();
        return new Game{Name="Example "+n,AppId=id,Root=root,Dir=root,Exe=root+@"\Adventure.exe",
            Install=new SteamInstall{Root=root,Id=id,FileName="fixture.acf",Build="1"},
            Info=new SteamInfo{Id=id,Type="game",Tags={2},OfflineEvidence=true}};
    }
    static void IdentityTests(string folder){
        var g=ExampleTitle(1);string key=PlayShelf.Key(g);
        string build=g.Install.Key;
        var state=new PlayShelf();
        DateTime now=DateTime.UtcNow;
        state.Toggle(key);state.Record(key,now);state.Save(folder);
        state=PlayShelf.Load(folder);
        ExpectPlay(state.Pinned(key)&&state.Last(key)==now.Ticks,"pin and recent round-trip");
        string path=Directory.GetFiles(folder,"play-shelf-*.txt").Single();
        ExpectPlay(!File.ReadAllText(path).Contains("Example"),"no names or paths");
        var timeline=new PlayTimeline();
        var request=LaunchTicket.Create(g,null,new List<Game>{g},true,now);
        timeline.Sent(request);
        ExpectPlay(timeline.Request(key)==request&&request.Build==build,"queued per installation");
        timeline.Expire(now.AddMinutes(5));ExpectPlay(!timeline.Waiting,"unconfirmed request pauses");
        timeline.Resume(request,new List<Game>{g},now.AddMinutes(6));
        var session=Evidence(g,now.AddMinutes(1),now.AddMinutes(6));
        timeline.Match(session,timeline.Probe(new List<Game>{g},null),session.Seen);
        ExpectPlay(!timeline.Waiting&&timeline.Find(key,build)==session,"session replaces request");
        g.Install.Build="new";
        ExpectPlay(PlayShelf.Key(g)==key&&!session.Fits(g)&&timeline.Find(key,g.Install.Key)==null,"pin survives, sample expires");
        g.Root=g.Install.Root=@"C:\Moved";
        ExpectPlay(PlayShelf.Key(g)!=key,"different folder");
        for(int i=0;i<36;i++)state.Record(PlayShelf.Key(ExampleTitle(i+3)),now.AddMinutes(i+1));
        state.Save(folder);state=PlayShelf.Load(folder);
        ExpectPlay(state.Last(key)==0&&state.Pinned(key),"bounded history keeps star");
        state.SetRemember(false);state.Record(key,now);state.Save(folder);
        state=PlayShelf.Load(folder);
        ExpectPlay(!state.Remember&&state.Last(key)==0&&state.Pinned(key),"no history on opt out");
        File.WriteAllText(path,"on\n..\\game.exe 1 2");
        try{PlayShelf.Load(folder);throw new Exception("Play home read an invalid record");}catch(IOException){}
        File.Delete(path);
        Console.WriteLine("PASS Play pin and history persistence, opt-out, invalid input, update identity, new folder and launch pause");
    }
    static PlaySession Evidence(Game g,DateTime started,DateTime seen){
        return new PlaySession{Key=g==null?PlayShelf.LongshotKey:PlayShelf.Key(g),Build=g==null?null:g.Install.Key,
            Pid=417,Started=started,Seen=seen,Run="417-"+started.Ticks,
            RendererPath=g==null?@"C:\Fixture\longshot-game.exe":PlaySession.Renderer(g)};
    }
    static void LaunchTests(){
        var start=new DateTime(2026,12,15,12,0,0,DateTimeKind.Utc);
        var a=ExampleTitle(2);var b=ExampleTitle(3);
        var library=new List<Game>{a,b};
        var pending=new PlayTimeline();
        Func<Game,LaunchTicket> create=g=>LaunchTicket.Create(g,null,library,true,start);
        var x=create(a);var y=create(b);
        pending.Sent(x);pending.Sent(y);pending.Sent(create(a));
        ExpectPlay(pending.Activity.Count()==2&&pending.Request(x.Key)==x,"two independent requests and no replacement");
        pending.Expire(start.AddSeconds(89));ExpectPlay(x.Phase==LaunchPhase.Waiting,"initial check");
        var late=start.AddSeconds(90);
        pending.Expire(late);
        ExpectPlay(x.Phase==LaunchPhase.Delayed&&x.Attention&&pending.Waiting,"late launch stays observable");
        var wrong=Evidence(a,start.AddSeconds(-1),late);
        ExpectPlay(!pending.Probe(library,null).Allows(wrong,late),"old process cannot confirm a handoff");
        wrong=Evidence(a,start,late);wrong.RendererPath=b.Exe;
        ExpectPlay(!pending.Probe(library,null).Allows(wrong,late),"same name in a different folder");
        wrong=Evidence(a,start,late);wrong.Build="other";
        ExpectPlay(!pending.Probe(library,null).Allows(wrong,late),"stale build");
        wrong=Evidence(a,start,late);wrong.Pid++;
        ExpectPlay(!pending.Probe(library,null).Allows(wrong,late),"reused PID");
        var seen=Evidence(b,start.AddSeconds(94),start.AddSeconds(99));
        ExpectPlay(!pending.Probe(library,null).Allows(seen,late)&&!pending.Probe(library,null).Allows(seen,seen.Seen.AddSeconds(13)),"future and stale evidence");
        ExpectPlay(pending.Probe(library,null).Allows(seen,seen.Seen),"late renderer");
        pending.Match(seen,pending.Probe(library,null),seen.Seen);
        ExpectPlay(pending.Request(y.Key)==null&&pending.Request(x.Key)==x,"matching one title leaves the other alone");
        var pause=start.AddMinutes(5);pending.Expire(pause);
        ExpectPlay(!pending.Waiting&&x.Phase==LaunchPhase.Paused&&pending.Request(x.Key)==x,"bounded probes keep duplicate guard");
        ExpectPlay(pending.Resume(x,library,pause)&&x.Sent==start&&x.Since==pause&&x.CanDismiss&&pending.Waiting,"resume only observation");
        var delayed=Evidence(a,start.AddSeconds(2),pause.AddSeconds(1));
        ExpectPlay(pending.Probe(library,null).Allows(delayed,delayed.Seen),"foreground after recheck, original start preserved");
        ExpectPlay(pending.Dismiss(x)&&!pending.Waiting,"dismiss");
        var newer=LaunchTicket.Create(a,null,library,true,pause);
        pending.Sent(newer);
        ExpectPlay(!pending.Dismiss(x)&&!pending.Resume(x,library,pause)&&pending.Request(x.Key)==newer&&
            !pending.Probe(library,null).Allows(delayed,delayed.Seen),"stale button and old window after retry");
        pending.Expire(pause.AddMinutes(2));
        a.Scaling=new ScalingLink{File=a.Root+@"\Other.exe"};
        ExpectPlay(!pending.Resume(newer,library,pause.AddMinutes(3))&&newer.Phase==LaunchPhase.Changed,"renderer changed");
        a.Scaling=null;pending.Clear();pending.Sent(create(a));
        var replacement=ExampleTitle(2);replacement.Install.Build="v2";
        pending.Reconcile(new List<Game>{replacement,b});
        ExpectPlay(!pending.Waiting&&pending.Activity.Single().Phase==LaunchPhase.Changed,"build changed on scan");
        pending.Clear();pending.Sent(create(a));a.Info.Protected=true;pending.Reconcile(library);
        ExpectPlay(!pending.Waiting&&!pending.Probe(library,null).Allows(Evidence(a,start,late),late),"protection added");
        var store=create(a);
        ExpectPlay(store.Phase==LaunchPhase.Store&&store.Renderer==null,"protected handoff excludes renderer");
        a.Info.Protected=false;
        var privateTicket=LaunchTicket.Create(a,null,library,false,start);
        pending.Clear();pending.Sent(privateTicket);
        ExpectPlay(!pending.Waiting&&!pending.Activity.Any()&&privateTicket.Renderer==null,"observation off");
        pending.Expire(late);ExpectPlay(pending.Request(x.Key)==null,"temporary store guard expires");
        b.Install.Launcher=new LauncherEntry{Store="Epic",Root=b.Root};
        ExpectPlay(create(b)==null,"picker never creates a request");
        var shot=LaunchTicket.Create(null,@"C:\Fixture\longshot-game.exe",library,true,start);pending.Sent(shot);
        var ls=Evidence(null,start,late);ls.RendererPath=@"C:\Fixture\LongshotLauncher.exe";
        ExpectPlay(!pending.Probe(library,null).Allows(ls,late)&&pending.Probe(library,null).Allows(Evidence(null,start,late),late),"Longshot renderer only");
        ls.RendererPath=@"C:\Fixture\other\longshot-game.exe";
        ExpectPlay(!pending.Probe(library,null).Allows(ls,late),"Longshot changed default build");
        pending.CheckLongshot(shot,ls.RendererPath);
        ExpectPlay(shot.Phase==LaunchPhase.Changed&&!pending.Resume(shot,library,late),"updated Longshot cannot resume old request");
        pending.Clear();
        var monitor=new InstallWatch{Drives=new[]{@"C:\"}};
        var passive=Evidence(null,start,late);
        var steamOnly=pending.Probe(library,monitor);
        ExpectPlay(!steamOnly.MayInspect("longshot-game.exe",passive.Pid)&&!steamOnly.Allows(passive,late),"Steam only skips Longshot");
        monitor.Other=true;monitor.Drives=new string[0];
        ExpectPlay(!steamOnly.MayInspect("longshot-game.exe",passive.Pid)&&!steamOnly.Allows(passive,late),"unselected drive skips Longshot");
        monitor.Drives=new[]{@"C:\"};
        ExpectPlay(steamOnly.Allows(passive,late),"non-Steam and selected drive");
        Console.WriteLine("PASS Play launch recovery, two independent games, delayed start, pause, retry, stale buttons, renderer change, privacy and picker isolation");
    }
    static void ScopeTests(){
        var now=new DateTime(2026,2,1,12,0,0,DateTimeKind.Utc);
        var a=ExampleTitle(1);var b=ExampleTitle(2);b.Exe=b.Root+@"\Music.exe";
        var library=new List<Game>{a,b};
        var t=new PlayTimeline();
        var x=LaunchTicket.Create(a,null,library,true,now);
        var y=LaunchTicket.Create(b,null,library,true,now);
        t.Sent(x);t.Sent(y);
        var first=Evidence(a,now,now);var second=Evidence(b,now,now);
        second.Pid=510;second.Run=second.Pid+"-"+now.Ticks;
        ExpectPlay(t.Match(first,t.Probe(library,null),now)&&t.Match(second,t.Probe(library,null),now),"match both games");
        t.ClearSamples();
        ExpectPlay(t.Playing(x.Key,x.Build)&&t.Playing(y.Key,y.Build)&&!t.Waiting&&t.Find(x.Key,x.Build)==null,"two guards survive recents clear");
        var probe=t.Probe(library,null);
        ExpectPlay(probe.Active.Length==2&&probe.MayInspect("Adventure.exe",first.Pid)&&probe.Allows(Evidence(a,now,now),now),"return to earlier direct game");
        ExpectPlay(!probe.MayInspect("Music.exe",first.Pid)&&!probe.MayInspect("Adventure.exe",first.Pid+1),"wrong process");
        t.End(first);
        ExpectPlay(!t.Playing(x.Key,x.Build)&&t.Playing(y.Key,y.Build),"separate process exit");
        t.Clear();
        var watch=new InstallWatch{Drives=new[]{@"C:\"}};
        var watched=Evidence(a,now,now);
        ExpectPlay(t.Match(watched,t.Probe(library,watch),now)&&!watched.Direct,"watch origin");
        watch.Drives=new[]{@"D:\"};
        var changed=t.Probe(library,watch);
        ExpectPlay(!changed.Current(watched)&&!changed.MayInspect("Adventure.exe",watched.Pid)&&
            !changed.Allows(Evidence(a,now,now),now),"scope change stops prior game before telemetry");
        t.Clear();watch.Drives=new[]{@"C:\"};
        t.Sent(x);
        var pending=t.Probe(library,watch);
        var sample=Evidence(a,now,now);
        ExpectPlay(pending.Allows(sample,now),"valid before watcher result");
        watch.FixtureBuildChanged(x.Build);
        ExpectPlay(!LaunchTicket.SameSelection(a,x.Key,x.Build,x.Renderer,watch),"build changed between prepare and dispatch");
        ExpectPlay(!pending.MayInspect("Adventure.exe",sample.Pid)&&!t.Match(sample,t.Probe(library,watch),now)&&
            t.Request(x.Key)==x&&!t.HasActive&&t.Find(x.Key,x.Build)==null,"new build notice during probe blocks commit");
        t.Expire(now.AddMinutes(2));
        ExpectPlay(!t.Resume(x,library,now.AddMinutes(3),watch)&&x.Phase==LaunchPhase.Changed,"stale snapshot cannot resume");
        t.Clear();
        var restricted=ExampleTitle(3);restricted.Info.Protected=true;library.Add(restricted);
        var blocked=LaunchTicket.Create(a,null,library,true,now);
        ExpectPlay(blocked.Phase==LaunchPhase.Store&&!t.Probe(library,new InstallWatch{Drives=new[]{@"C:\"}}).MayInspect("Adventure.exe",first.Pid),
            "same-named protected renderer prevents inspection");
        Console.WriteLine("PASS Play simultaneous running guards, watch scope changes, build notice during probe and protected name collision");
    }
    static void EvidenceTests(){
        var g=ExampleTitle(1);var games=new List<Game>{g};
        ExpectPlay(PlaySession.Exact(games,g.Exe)==g&&PlaySession.Exact(games,@"C:\Other\Adventure.exe")==null,"match exact renderer");
        g.Scaling=new ScalingLink{File=g.Root+@"\Other.exe"};
        ExpectPlay(PlaySession.Exact(games,g.Exe)==null&&PlaySession.Exact(games,g.Scaling.File)==g,"verified secondary renderer");
        g.Scaling.NeedsProof=true;
        ExpectPlay(PlaySession.Exact(games,g.Scaling.File)==null,"unconfirmed secondary renderer");
        g.Scaling=null;
        games.Add(ExampleTitle(1));ExpectPlay(PlaySession.Exact(games,g.Exe)==null,"ambiguous");
        games.RemoveAt(1);
        g.Info.Protected=true;ExpectPlay(!PlaySession.Observable(g),"protected");
        g.Info.Protected=false;g.Info.Tags.Add(1);ExpectPlay(!PlaySession.Observable(g),"mixed");
        g.Info.Tags.Remove(1);g.Deferred=true;ExpectPlay(!PlaySession.Observable(g),"deferred");
        g.Deferred=false;g.Incomplete=true;ExpectPlay(!PlaySession.Observable(g),"linked or incomplete");
        DateTime now=DateTime.UtcNow;
        var session=new PlaySession{Started=now.AddMinutes(-2)};
        var preview=new TimingPreview{Running=true,StableStatus=true,State=new Live{state="running",frameGeneration=new Live.Feature{state="active",multiplier=4},
            process=new Live.Owner{id=91,startedAt=session.Started.ToString("o")}},
            Scene=new Insights{End=now,Factor=4,Samples=30,Batches=18,Target=240,BatchFps=243,HitRate=91},Chart=new SessionChart{Hitches=3,Min=4,Max=4}};
        session.Capture(preview,90,now,g.AppId);ExpectPlay(session.Headline==null,"another PID");
        preview.CsvOnly=true;session.Capture(preview,91,now,g.AppId);ExpectPlay(session.Headline==null,"unverified CSV");
        preview.CsvOnly=false;session.Capture(preview,91,now.AddMinutes(1),g.AppId);ExpectPlay(session.Headline==null,"stale");
        preview.State.process.startedAt=now.AddDays(-1).ToString("o");
        session.Capture(preview,91,now,g.AppId);ExpectPlay(session.Headline==null,"reused PID");
        preview.State.process.startedAt=session.Started.ToString("o");
        session.Capture(preview,91,now,g.AppId);
        ExpectPlay(session.Headline.Contains("243 FPS")&&session.Detail.Contains("3 hitches")&&
            session.Detail.Contains("91% of batches"),"matching foreground window");
        Action reject=delegate{
            session.Point=new PerformancePoint();session.Headline="Previous";session.Detail="Previous";session.Sampled=now;
            ExpectPlay(!session.Capture(preview,91,now,g.AppId)&&session.Headline==null&&session.Detail==null&&
                session.Sampled==default(DateTime)&&session.Point==null&&!String.IsNullOrEmpty(session.ReadingNote),
                "unconfirmed data clears old sample with identical end time");
        };
        var chart=preview.Chart;preview.Chart=null;reject();preview.Chart=chart;
        chart.Min=2;reject();chart.Min=4;
        preview.StableStatus=false;reject();preview.StableStatus=true;
        preview.State.smoothMotion=new Live.Feature{state="active"};reject();preview.State.smoothMotion=null;
        preview.State.frameGeneration.multiplier=2;reject();preview.State.frameGeneration.multiplier=4;
        preview.Scene.Interrupted=true;reject();preview.Scene.Interrupted=false;
        preview.Scene.Batches=4;reject();preview.Scene.Batches=18;
        preview.Scene.Samples=20;reject();preview.Scene.Samples=30;
        ExpectPlay(session.Capture(preview,91,now,g.AppId)&&session.ReadingNote==null,"recovery after failure");
        g.Incomplete=false;
        session.Key=PlayShelf.Key(g);session.Run="91-test";session.Pid=91;session.Seen=now;
        session.Build=g.Install.Key;session.RendererPath=g.Exe;
        g.CheckedFiles=new string('A',64);preview.Chart.Real=61;preview.Chart.Tail=23;
        ExpectPlay(session.Capture(preview,91,now,g.AppId,g.CheckedFiles),"bound sample");
        var sample=session.Output;
        Func<bool> valid=()=>sample.Current(g,session,now);
        ExpectPlay(valid()&&sample.Base==61&&sample.Presented==243&&sample.Tail==23&&sample.Hitches==3,"separate measured values");
        ExpectPlay(!sample.Current(g,session,now.AddSeconds(11))&&!sample.Current(g,session,now.AddSeconds(-1)),"expired or future");
        session.Closed=true;ExpectPlay(!valid(),"closed run");session.Closed=false;
        session.Run="different";ExpectPlay(!valid(),"new launch");session.Run="91-test";
        session.RendererPath="other";ExpectPlay(!valid(),"renderer changed");session.RendererPath=g.Exe;
        g.CheckedFiles=new string('B',64);ExpectPlay(!valid(),"new files");g.CheckedFiles=new string('A',64);
        session.ChangedProfile=true;ExpectPlay(!valid(),"mixed display");
        Console.WriteLine("PASS output evidence expires, launch and renderer binding, changed files, mixed display and closed session");
        ExpectPlay(session.Capture(preview,91,now,g.AppId)&&session.Headline.Contains("243 FPS")&&
            !session.Detail.Contains("91%")&&session.Detail.Contains("paused"),"retain raw rates only on mixed display");
        Console.WriteLine("PASS Play clears stale FPS for missing, mixed or unstable samples and recovers on matching evidence");
        Console.WriteLine("PASS Play session identity, protected and mixed exclusions, stale telemetry and measured performance summary");
    }
    // No production constructor, watcher, processes, active preferences, game
    // windows or network. Exercise the actual page in an offscreen WPF tree.
    Deck(string home,bool testing):this(home,new PlayShelf()){
        games=Enumerable.Range(1,18).Select(ExampleTitle).ToList();
        shotAvailable=shotReady=true;
        launcherApps["Steam"]="fixture";
        var game=games[0];
        game.Scaling=new ScalingLink{File=game.Exe,Shared=true,Target=240};game.External="LSFG";
        Navigate(PlayPage);
    }
    static IEnumerable<Button> ActionsIn(DependencyObject parent){
        var b=parent as Button;if(b!=null)yield return b;
        foreach(var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
            foreach(var next in ActionsIn(child))yield return next;
    }
    Button HomeControl(string name){
        return ActionsIn(globalBody).FirstOrDefault(b=>AutomationProperties.GetName(b)==name);
    }
    static void InvokeControl(Button b){
        ExpectPlay(b!=null&&b.IsEnabled,"control enabled");
        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,b));
    }
    void LayoutForPlay(int w,int h){
        view.LayoutTransform=System.Windows.Media.Transform.Identity;
        view.Width=w;view.Height=h;view.Measure(new Size(w,h));view.Arrange(new Rect(0,0,w,h));view.UpdateLayout();
        view.Dispatcher.Invoke(new Action(()=>{}),DispatcherPriority.ApplicationIdle);
        view.UpdateLayout();
    }
    static bool HasNote(DependencyObject root,string message){
        var text=root as TextBlock;
        if(text!=null&&text.Text==message&&Object.Equals(text.ToolTip,message))return true;
        return LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>().Any(child=>HasNote(child,message));
    }
    void CoverTests(){
        var g=games[0];var row=new PlayRow(this,g,null);
        var item=DescribePlay(g,null,shelf,launcherApps,row);
        var panel=new Border();var cover=new PlayCover(item,panel,false);
        var now=DateTime.UtcNow;
        int requests=0;Action<ImageSource> paint=null;
        Func<Game,bool,Action<ImageSource>,ImageSource> missing=(game,hero,callback)=>{
            ExpectPlay(!hero&&game==g,"bound cover");
            requests++;paint=callback;return null;
        };
        for(int i=0;i<25;i++)cover.Refresh(now.AddSeconds(i),missing);
        ExpectPlay(requests==1,"no per-tick artwork lookup");
        ExpectPlay(ContainsCopy(panel,"LOADING")&&!ContainsCopy(panel,"NO COVER"),"pending cover does not claim absence");
        cover.Refresh(now.AddSeconds(25),missing);
        ExpectPlay(requests==2,"retry after store download");
        var image=new DrawingImage();
        paint(image);cover.Refresh(now.AddMinutes(4),missing);
        ExpectPlay(requests==2&&((ImageBrush)panel.Background).ImageSource==image,"keep completed cover");
        requests=0;cover=new PlayCover(item,panel,false);
        for(int i=0;i<500;i++)cover.Refresh(now.AddSeconds(i),missing);
        ExpectPlay(requests==4,"bounded artwork retries");
        var placeholder=panel.Background;var build=g.Install.Build;
        g.Install.Build="changed";paint(image);
        ExpectPlay(cover.Changed&&panel.Background==placeholder,"late artwork rejected after build change");
        g.Install.Build=build;
        cover=new PlayCover(item,panel,false);
        cover.Refresh(now,missing);
        long tick=System.Diagnostics.Stopwatch.GetTimestamp();
        var pageArt=new ScanRun.InitialArt(1,tick,0);
        cover.Observe(pageArt,tick);
        var missed=paint; missed(null);
        var result=pageArt.Describe();
        ExpectPlay(ContainsCopy(panel,"NO COVER")&&result.Contains("1 fallback"),"settled missing cover");
        cover.Refresh(now.AddSeconds(25),missing);
        missed(image);
        ExpectPlay(ContainsCopy(panel,"LOADING"),"old reply cannot paint a retry");
        paint(image);
        ExpectPlay(panel.Child==null&&pageArt.Describe()==result,"retry image does not revise first outcome");
        cover=new PlayCover(item,panel,false);
        cover.Refresh(now,missing);
        pageArt=new ScanRun.InitialArt(1,tick,0); cover.Observe(pageArt,tick);
        cover.Retire(); paint(image);
        ExpectPlay(pageArt.Describe().Contains("interrupted")&&panel.Child!=null,"navigation cuts off observation and paint");
        Console.WriteLine("PASS Play pending, fallback, late reply, retry and interrupted page evidence");
        var partial=ExampleTitle(45);partial.Install=null;partial.Incomplete=true;partial.SteamBase=@"C:\Steam";
        var partialItem=DescribePlay(partial,null,shelf,launcherApps);
        var art=new PlayCover(partialItem,panel,false);
        int lookups=0;
        art.Refresh(now,(game,hero,callback)=>{lookups++;return image;});
        ExpectPlay(lookups==1&&!partialItem.CanLaunch&&GameArt.Sources.PublicUrl(partial)==null,"matched local Steam art gives no launch or network authority");
        partial.Info.Id="999";
        new PlayCover(partialItem,panel,false).Refresh(now,(game,hero,callback)=>{lookups++;return image;});
        ExpectPlay(lookups==1,"mismatched metadata cannot display incomplete art");
        Console.WriteLine("PASS Play retained covers, retry budget, delayed store artwork and build mismatch");
    }
    void HoldTests(){
        games=games.Take(3).ToList();
        bool held=false;
        PlayHome(()=>held);
        var g=games[0];var key=PlayShelf.Key(g);var build=g.Install.Key;
        var card=HomeControl("Show Example 1");InvokeControl(card);
        var watch=new InstallWatch();
        ExpectPlay(PlayDispatchAllowed(g,key,build,watch,true),"fresh dispatch");
        held=true;g.OtherGenerator=true;refreshHome();
        var disabled=ActionsIn(globalBody).Where(b=>AutomationProperties.GetName(b)=="Play Example 1").ToList();
        ExpectPlay(disabled.Count==2&&disabled.All(b=>!b.IsEnabled&&AutomationProperties.GetItemStatus(b)=="Setup changed")&&
            HomeControl("Show Example 1")==card&&HomeControl("Play Example 2").IsEnabled,"hold unchanged positions and withdraw stale actions");
        ExpectPlay(!PlayDispatchAllowed(g,key,build,watch,true),"conflict during preparation");
        g.OtherGenerator=false;refreshHome();
        ExpectPlay(HomeControl("Play Example 1").IsEnabled&&!HasNote(globalBody,"Setup changed"),"reverted while held");
        shotOpen=true;refreshHome();
        ExpectPlay(!HomeControl("Play Longshot").IsEnabled,"held launcher changed");
        watch.FixtureBuildChanged(build);
        ExpectPlay(!PlayDispatchAllowed(g,key,build,watch,true),"late watch notice");
        steamWatch=watch;refreshHome();
        ExpectPlay(!HomeControl("Play Example 1").IsEnabled,"held build notice");
        held=false;refreshHome();steamWatch=null;
        ExpectPlay(HomeControl("Play Example 1")==null&&HasNote(globalBody,"Game updated")&&
            HomeControl("Status Longshot")!=null,"refresh actions on release");
        var picker=ExampleTitle(5);
        picker.Install.Launcher=new LauncherEntry{Store="Epic",Root=picker.Root};
        key=PlayShelf.Key(picker);build=picker.Install.Key;
        ExpectPlay(PlayDispatchAllowed(picker,key,build,null,false),"picker ready");
        picker.FGState=FgSetting.Conflict;
        ExpectPlay(!PlayDispatchAllowed(picker,key,build,null,false),"picker setup changed");
        picker.FGState=FgSetting.Unchecked;picker.Install.Launcher.Id="direct";
        ExpectPlay(!PlayDispatchAllowed(picker,key,build,null,false),"picker changed to a direct launch");
        var listing=new Game{Name="Shared fixture",Deferred=true,RecompListing=true};
        launcherApps["RecompLauncher"]="fixture";
        var shared=DescribePlay(listing,null,shelf,launcherApps);
        ExpectPlay(shared.CanLaunch&&!shared.Direct&&shared.Action=="Open"&&shared.Picker=="RecompLauncher"&&
            shared.Key==null&&shared.Build==null&&PlayDispatchAllowed(listing,null,null,null,false)&&
            !PlayDispatchAllowed(listing,null,null,null,true),"shared Recomp location can only open the client");
        ExpectPlay(shared.Suggestion!=null&&shared.Suggestion.Action=="Review location"&&
            shared.Suggestion.Reason.Contains("shared"),"shared location is not an offline drive");
        listing.RecompListing=false;
        ExpectPlay(!PlayDispatchAllowed(listing,null,null,null,false)&&
            !DescribePlay(listing,null,shelf,launcherApps).CanLaunch,"ordinary deferred entry stays blocked");
        Console.WriteLine("PASS Play shared RecompLauncher listing keeps Open without direct launch or deferred fallback");
        ExpectPlay(lastLaunch==default(DateTime)&&!checkingLaunch,"no handoff");
        Console.WriteLine("PASS Play held focus interlock, launcher readiness, pending build and late direct or picker setup changes");
    }
    void ExerciseWatchContinuity(){
        games=games.Take(5).ToList();
        steamWatch=new InstallWatch();
        LayoutForPlay(980,580);PlayHome(()=>false);
        homeSearch.Text="Example";homeSearch.Select(1,3);
        var field=homeSearch;
        var cover=HomeControl("Show Example 1");
        var finish=BeginWatchSetup();
        ExpectPlay(busy&&!globalBody.IsEnabled&&homeSearch==field&&cover==HomeControl("Show Example 1"),"Play stays mounted and disabled");
        var gpu=Hardware.Current;
        Hardware.Current=Hardware.Classify("NVIDIA GeForce RTX 3080");
        finish();Hardware.Current=gpu;
        ExpectPlay(!busy&&globalBody.IsEnabled&&homeSearch==field&&field.SelectionStart==1&&field.SelectionLength==3&&
            cover==HomeControl("Show Example 1")&&HomeControl("Play Example 1").IsEnabled,"same adapter retains Play action and text selection");
        finish=BeginWatchSetup();Navigate(HealthPage);finish();
        ExpectPlay(page==HealthPage&&healthSearch!=null&&globalBody.IsEnabled&&homeSearch==null,"navigation replaces busy placeholder");
        healthSearch.Text="Example";var searchBox=healthSearch;
        var retained=HomeControl("Game setup for Example 2");
        var replaced=HomeControl("Game setup for Example 1");
        LayoutForPlay(980,580);
        ExpectPlay(retained!=null&&replaced!=null,"initial Health cards");
        finish=BeginWatchSetup();
        ExpectPlay(!globalBody.IsEnabled&&HomeControl("Game setup for Example 1")==replaced,"inert while checking");
        var previous=games[0];
        var replacement=ExampleTitle(1);replacement.FGState=FgSetting.Conflict;
        games=games.Skip(1).Concat(new[]{replacement}).ToList();
        finish();
        ExpectPlay(globalBody.IsEnabled&&healthSearch==searchBox&&healthSearch.Text=="Example"&&
            HomeControl("Game setup for Example 2")==retained&&HomeControl("Game setup for Example 1")!=replaced&&
            HomeControl("Play Example 1")==null,"only changed installation replaced");
        health.Failed=true;refreshHealthRows();
        ExpectPlay(HomeControl("Game setup for Example 2")==retained&&HealthPulse(globalBody,"Check failed"),"failure status without layout replacement");
        health.Record(DateTime.UtcNow.AddMinutes(-4),false);refreshHealthRows();
        ExpectPlay(HealthPulse(globalBody,"Check overdue"),"overdue check");
        health.Record(DateTime.UtcNow,false);refreshHealthRows();
        ExpectPlay(HealthPulse(globalBody,"Watching")&&HomeControl("Game setup for Example 2")==retained,"recovered check");
        games.Add(previous);games.Remove(replacement);refreshHealthRows();
        ExpectPlay(HomeControl("Play Example 1")!=null&&HomeControl("Game setup for Example 2")==retained,"return original installation");
        var play=HomeControl("Play Example 1");
        finish=BeginWatchSetup();previous.Scaling.Target=120;finish();
        ExpectPlay(HomeControl("Play Example 1")!=play&&HomeControl("Game setup for Example 2")==retained,"mutable scaling invalidates one card");
        previous.Install.FileName=null;refreshHealthRows();
        ExpectPlay(HomeControl("Play Example 1")==null,"removed Steam manifest invalidates retained action");
        previous.Install.Launcher=new LauncherEntry{Store="RecompLauncher",Root=previous.Root};
        launcherApps["RecompLauncher"]="fixture";refreshHealthRows();
        var picker=LaunchPadApps.ChoiceLabel(previous,"RecompLauncher");
        ExpectPlay(HomeControl(picker)!=null,"recomp picker after route change");
        previous.RecompMode="native";refreshHealthRows();
        ExpectPlay(HomeControl(picker)==null&&HomeControl("Game setup for Example 2")==retained,
            "new built-in generator conflicts with external setup and withdraws picker");
        InvokeControl(replaced);
        ExpectPlay(page==HealthPage&&HomeControl("Game setup for Example 1")!=replaced&&!checkingLaunch,
            "obsolete Setup button refreshes the view without opening a different game");
        healthSearch.Text="not found";healthSearch.Clear();
        ExpectPlay(HomeControl("Game setup for Example 2")!=null,"empty search recovers");
        var beforeChange=healthSearch;
        finish=BeginWatchSetup();Hardware.Current=Hardware.Classify("NVIDIA GeForce RTX 5060");finish();
        ExpectPlay(healthSearch!=beforeChange&&globalBody.IsEnabled,"adapter change rebuilds the page even while hidden");
        Hardware.Current=gpu;
        finish=BeginWatchSetup();Navigate(PlayPage);finish();
        ExpectPlay(page==PlayPage&&homeSearch!=null&&globalBody.IsEnabled&&!checkingLaunch&&!readingApps&&lastLaunch==default(DateTime),
            "no stale callbacks or launch during watch transitions");
        var title=games[0];OpenResults(PlayShelf.Key(title));
        ExpectPlay(HasNote(globalBody,title.Name),"sessions knows the selected game");
        finish=BeginWatchSetup();games=games.Skip(1).ToList();finish();
        ExpectPlay(resultsOpen&&HasNote(globalBody,"Game outside this library"),"retire stale session title");
        finish=BeginWatchSetup();games=games.Concat(new[]{title}).ToList();finish();
        ExpectPlay(resultsOpen&&HasNote(globalBody,title.Name),"restore current session title");
        steamWatch=null;
        Console.WriteLine("PASS automatic setup retains Play and Health, keeps search, blocks stale actions, refreshes changed cards and tracks overdue checks");
    }
    static bool HealthPulse(DependencyObject root,string state){
        var t=root as TextBlock;
        if(t!=null&&t.Text.StartsWith("Game watch   ·   "+state)&&AutomationProperties.GetName(t)==t.Text)return true;
        return LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>().Any(x=>HealthPulse(x,state));
    }
    void ExerciseResults(){
        var g=games[0];var other=games[1];var key=g.Install.Key;
        var watch=steamWatch=new InstallWatch();
        watch.Retry(key,"fixture");
        ExpectPlay(watch.Result(key)==null,"recording disabled by default");
        watch.RememberResults(true);
        watch.Retry(key,@"Denied access to C:\private\profile.xml");
        var failed=watch.Result(key);
        ExpectPlay(failed.Failures==1&&!failed.Label.Contains("private")&&!failed.Detail.Contains("Denied"),"sanitized retry");
        watch.FixtureQueue(new Dictionary<string,WatchNotice>());
        ExpectPlay(watch.Notice(key)==null&&watch.Result(key)==failed,"queue disappearance cannot imply success");
        watch.Completed(key,WatchAction.RecordFailed);
        ExpectPlay(watch.Result(key).Failures==2,"watch record failure is also incomplete");
        watch.Completed(key,WatchAction.RestoredRule);
        watch.Completed(other.Install.Key,WatchAction.Preserved);
        OpenHealthGroup(RecentChecks);LayoutForPlay(955,550);
        var first=HomeControl("Game setup for Example 1");var second=HomeControl("Game setup for Example 2");
        ExpectPlay(HomeControl("Recent checks    2")!=null&&first!=null&&second!=null&&
            AutomationProperties.GetHelpText(first).Contains("Restored")&&AutomationProperties.GetHelpText(first).Contains("2 incomplete")&&
            second.TranslatePoint(new Point(),view).Y<first.TranslatePoint(new Point(),view).Y,"newest result first and accessible summary");
        healthSearch.Text="restored";
        ExpectPlay(HomeControl("Game setup for Example 1")!=null&&HomeControl("Game setup for Example 2")==null,"search history separately");
        healthSearch.Clear();watch.Completed(key,WatchAction.SavedSwitch);refreshHealthRows();
        ExpectPlay(AutomationProperties.GetHelpText(HomeControl("Game setup for Example 1")).Contains("DLSS FG")&&
            watch.Result(key).Failures==0,"new attempt refreshes without a new notice");
        g.Install.Build="replacement";refreshHealthRows();
        ExpectPlay(HomeControl("Game setup for Example 1")==null,"new build cannot inherit previous evidence");
        watch.Changes(games.Select(x=>x.Install).ToList());
        ExpectPlay(watch.Result(key)==null,"retire absent builds");
        watch.RequestReview(other.Install.Key);refreshHealthRows();
        ExpectPlay(HomeControl("Recent checks    0")!=null,"manual review clears previous result");
        for(int i=1;i<=InstallWatch.ResultLimit+1;i++)watch.Completed(ExampleTitle(i).Install.Key,WatchAction.Checked);
        ExpectPlay(watch.Result(key)==null&&watch.Result(other.Install.Key)!=null,"evict oldest build at retention limit");
        watch.RememberResults(false);
        watch.Completed(key,WatchAction.SavedSwitch);
        ExpectPlay(watch.Result(key)==null&&watch.Result(other.Install.Key)==null,"opt-out clears history and declines new entries");
        steamWatch=null;
        Console.WriteLine("PASS watch result order, retry privacy, missing notices, same-build refresh, manual review, update, capacity and opt-out");
    }
    void ExerciseStreamPanel(){
        // Build just the launcher controls. Never enumerate real apps, settings
        // or shortcuts from the offscreen test.
        page=1;
        globalBody.Children.Clear();
        fourSetup=Txt("Open to restore 2 missing files");
        fourRefresh=Btn("Check files",null,delegate{});
        fourRepair=Btn("Repair copies",null,delegate{});
        fourRecover=Btn("Recover from backup",null,delegate{});
        fourChecking=true;
        FourOpening(true);
        UpdateFourSetup();
        ExpectPlay(fourOpening&&fourRequested&&!fourRefresh.IsEnabled&&!fourRepair.IsEnabled&&!fourSetup.Text.Contains("restore"),"drop pre-launch recovery counts");
        FourOpening(false);
        UpdateFourSetup();
        ExpectPlay(!fourOpening&&fourRequested&&!fourRefresh.IsEnabled&&fourSetup.Text.Contains("Refreshing"),"queue exactly one post-launch recheck behind old preview");
        fourChecking=fourRequested=false;
        UpdateFourSetup();
        ExpectPlay(fourRefresh.IsEnabled&&fourRepair.IsEnabled,"both controls ready after checks");
        fourRepairing=fourChecking=true;UpdateFourSetup();
        ExpectPlay(!fourRefresh.IsEnabled&&!fourRepair.IsEnabled&&!fourRecover.IsEnabled,"no overlapping repair");
        foreach(string app in new[]{"Lichii",LaunchPadApps.HomeMenu,"Eden"}){
            OpenApp(new KeyValuePair<string,string>(app,"fixture"));
            ExpectPlay(!checkingLaunch,"repair holds "+app);
        }
        using(fourStop=new System.Threading.CancellationTokenSource()){
            CancelFourRepair();
            ExpectPlay(fourStop.IsCancellationRequested,"repair receives shutdown and disk stop notification");
        }
        fourStop=null;
        fourRepairing=fourChecking=false;
        fourSetup=null;fourRefresh=fourRepair=fourRecover=null;
        appButtons=Put(globalBody,Stack());
        var plan=RendererFG.StreamMode.Adaptive;
        var panel=streamPanel=new StreamPanel{
            Checked=true,Mode=plan,Card=Put(globalBody,Box(Stack())),
            Apply=Btn("DLSS + LSFG at 240",null,delegate{}),Refresh=Btn("Check again",null,delegate{}),Summary=Txt("")
        };
        launcherApps.Clear();
        launcherApps["Switch Home Menu"]="fixture";
        launcherApps["Lichii"]="fixture";
        FillApps();
        ExpectPlay(HomeControl("Streamline setup for Switch Home Menu")!=null&&HomeControl("Streamline setup for Lichii")!=null&&
            HomeControl("Open Switch Home Menu")!=null,"separate launch and setup controls");
        var previousHardware=Hardware.Current;
        var priorPortable=previewPortable;
        try{
            previewPortable=true;
            Hardware.Current=Hardware.Classify("NVIDIA GeForce RTX 3080");
            FillApps();
            var direct=HomeControl("Request 4× for Lichii");
            ExpectPlay(direct!=null&&HomeControl("Request 4× for Switch Home Menu")!=null&&
                HomeControl("Open Switch Home Menu")!=null&&HomeControl("Open Lichii")!=null,"direct and stock routes coexist");
            Hardware.Current=Hardware.Classify("NVIDIA GeForce RTX 5060");FillApps();
            InvokeControl(direct);
            ExpectPlay(HomeControl("Request 4× for Lichii")==null&&HomeControl("Open Lichii")!=null&&
                !fourOpening&&!checkingLaunch,"stale 4× route cannot substitute stock");
        }finally{Hardware.Current=previousHardware;previewPortable=priorPortable;FillApps();}
        string cfg="[Renderer]\nbackend=1\nframe_gen=true\nframe_gen_type=2\nframe_gen_target_rate=240\nframe_gen\\default=false\nframe_gen_type\\default=false\nframe_gen_target_rate\\default=false\nnvidia_dlss=true\nnvidia_dlss\\default=false\n";
        var proposed=new RendererFG.StreamPreview("fixture",cfg,true,plan,false);
        var ready=new RendererFG.StreamPreview("fixture",RendererFG.StreamTune(cfg,plan),true,plan,true);
        StreamResult(panel,proposed,null);RefreshStreamPanel();
        ExpectPlay(panel.Apply.IsEnabled&&panel.Summary.Text=="Lichii and Eden will select integrated LSFG.","only changed settings shown");
        busy=true;RefreshStreamPanel();
        ExpectPlay(!panel.Apply.IsEnabled&&!panel.Refresh.IsEnabled,"no changes while busy");
        busy=false;RefreshStreamPanel();
        page=PlayPage;StreamResult(panel,ready,null);
        ExpectPlay(panel.Preview==proposed,"departed page result discarded");
        page=1;StreamResult(new StreamPanel(),ready,null);
        ExpectPlay(panel.Preview==proposed,"stale panel result discarded");
        StreamResult(panel,ready,null);RefreshStreamPanel();
        ExpectPlay(!panel.Apply.IsEnabled&&panel.Apply.Visibility==Visibility.Collapsed&&panel.Refresh.IsEnabled,"no redundant setup");
        StreamResult(panel,null,new IOException("Missing file"));RefreshStreamPanel();
        ExpectPlay(!panel.Apply.IsEnabled&&panel.Summary.Text=="Missing file"&&panel.Refresh.IsEnabled,"failed check can retry");
        StreamResult(panel,proposed,null);RefreshStreamPanel();
        ExpectPlay(panel.Apply.IsEnabled&&panel.Apply.Visibility==Visibility.Visible,"retry restores setup action");
        panel.SettingsKey=proposed.SettingsKey;
        panel.Observe(proposed.SettingsKey);
        ExpectPlay(panel.Preview==proposed&&panel.Checked,"same settings keep action");
        ExpectPlay(CurrentStream(panel,proposed)&&!CurrentStream(panel,ready),"only accepted preview");
        launchCheck=new LaunchCheck(1,null);RefreshStreamPanel();
        ExpectPlay(!CurrentStream(panel,proposed)&&!panel.Refresh.IsEnabled&&!panel.Apply.IsEnabled,"no second apply while rechecking");
        launchCheck=null;
        page=PlayPage;
        ExpectPlay(!CurrentStream(panel,proposed),"departed page cannot apply");
        page=1;
        streamChecking=true;
        ExpectPlay(!CurrentStream(panel,proposed),"pending preview cannot apply");
        streamChecking=false;
        panel.Observe(ready.SettingsKey);
        ExpectPlay(!CurrentStream(panel,proposed),"configuration drift rejects old confirmation");
        ExpectPlay(!panel.Apply.IsEnabled&&panel.Preview==null&&!panel.Checked,"external settings change invalidates preview");
        panel.Checked=true;StreamResult(panel,proposed,null);panel.Observe(ready.SettingsKey);
        ExpectPlay(!panel.Checked&&panel.Preview==null,"stale worker completion invalidated by current read");
        panel.Observe("");
        ExpectPlay(panel.Checked&&!panel.Apply.IsEnabled&&panel.Summary.Text.Contains("Waiting"),"unreadable settings remain blocked");
        launcherConfig[1]=Txt("before");launcherReading[1]=Txt("old");fourReading=Txt("portable");fourTrend=Txt("");
        var results=new[]{null,new RendererMonitor.Reading{SettingsKey="changed",Configuration="standard",Report="standard log"},
            new RendererMonitor.Reading{Report="portable log",Trend="rolling sample"}};
        AcceptRenderers(results,false,true,TimeSpan.Zero);
        ExpectPlay(launcherConfig[1].Text=="before"&&fourReading.Text=="portable"&&panel.SettingsKey=="","departed dashboard ignored");
        AcceptRenderers(results,true,false,TimeSpan.Zero);
        ExpectPlay(panel.SettingsKey==""&&launcherReading[1].Text=="standard log"&&fourReading.Text=="portable log",
            "in-flight preview cannot be replaced by an older report");
        ExpectPlay(fourTrend.Text.StartsWith("Last log")&&fourTrend.Text.Contains("rolling sample"),"historic sample label");
        results[2].Session="fixture";
        AcceptRenderers(results,true,false,TimeSpan.Zero);
        ExpectPlay(fourTrend.Text.StartsWith("Recent samples")&&fourTrend.Visibility==Visibility.Visible,"recent trend");
        results[1].Session="fixture";
        DateTime beforeCheck=DateTime.UtcNow;
        results[1].SourceAt=beforeCheck.AddSeconds(-8);
        AcceptRenderers(results,true,false,TimeSpan.Zero);
        ExpireReadings(beforeCheck.AddSeconds(3));
        ExpectPlay(launcherReading[1].Text.Contains("expired") && fourReading.Text=="portable log" &&
            fourTrend.Visibility==Visibility.Visible,"expired counter does not retire a different source");
        ExpireReadings(beforeCheck.AddSeconds(15));
        ExpectPlay(fourReading.Text.Contains("unknown") && fourTrend.Text=="" && fourTrend.Visibility==Visibility.Collapsed,
            "independent expiry removes old output even without another worker result");
        results[1].SourceAt=DateTime.UtcNow.AddMinutes(1);
        AcceptRenderers(results,true,false,TimeSpan.Zero);
        ExpectPlay(launcherReading[1].Text.Contains("newer"),"future counter does not reach the launcher report");
        results[1].SourceAt=default(DateTime);
        results[1].Session=null;
        AcceptRenderers(results,true,false,TimeSpan.Zero);
        ExpireReadings(DateTime.UtcNow.AddMinutes(1));
        ExpectPlay(launcherReading[1].Text=="standard log","expiry leaves non-session diagnostic text alone");
        Console.WriteLine("PASS Launcher readings expire independently without a new poll, retract trends and preserve non-session diagnostics");
        AcceptRenderers(results,true,true,TimeSpan.FromSeconds(3));
        ExpectPlay(fourTrend.Text==""&&fourTrend.Visibility==Visibility.Collapsed,"expired trend suppressed");
        Console.WriteLine("PASS separate historic, recent and expired portable trend labels");
        ExpectPlay(!panel.Apply.IsEnabled&&launcherReading[1].Text.Contains("newer")&&fourReading.Text.Contains("newer"),"expired readings suppressed");
        longshotAction=Btn("Restore backup",null,delegate{});longshotPlay=Btn("Play",null,delegate{});
        longshotRepair=Btn("Repair",null,delegate{});longshotStatus=Txt("");
        longshotLauncher=Btn("Open Launcher",null,delegate{});
        ShowShot(new ShotSnapshot{Text="ready",Ready=true,Found=true,Repair=true,Restore=true});
        ExpectPlay(longshotPlay.IsEnabled&&longshotRepair.Visibility==Visibility.Visible&&longshotStatus.Text=="ready","ready launcher controls");
        ShowShot(new ShotSnapshot{Text="pending",Pending=true,Found=true});
        ExpectPlay(!longshotPlay.IsEnabled&&!longshotLauncher.IsEnabled&&longshotRepair.Visibility==Visibility.Collapsed&&longshotAction.IsEnabled&&
            AutomationProperties.GetName(longshotAction)=="Cancel change","pending action scoped to cancellation");
        ShowShot(new ShotSnapshot{Text="open",Found=true,Open=true,Restore=true});
        ExpectPlay(!longshotPlay.IsEnabled&&!longshotAction.IsEnabled&&!longshotRepair.IsEnabled,"running renderer prevents editing");
        InvalidateShot();
        ExpectPlay(!shotReady&&longshotAction.Visibility==Visibility.Collapsed&&!longshotPlay.IsEnabled,"stale launcher actions retired");
        Console.WriteLine("PASS offscreen renderer lifecycle, stale reports and Longshot pending, restore and running controls");
        Console.WriteLine("PASS offscreen Lichii and Switch Home Menu setup links, no redundant changes, stale checks, busy and retry");
    }
    void ExerciseBatch(){
        var watch=steamWatch=new InstallWatch{Drives=new[]{@"C:\"}};
        watch.RememberResults(true);
        using(var cold=new Deck(Path.Combine(Home,"cold"),true)){
            cold.steamWatch=watch;
            cold.shelf.SetRemember(false);cold.shelf.Save(cold.Home);cold.shelf=null;
            ExpectPlay(cold.NewSetupBatch(true)==null&&cold.shelf==null,"browse skips history");
            ExpectPlay(cold.NewSetupBatch(false)==null&&cold.shelf!=null&&!cold.shelf.Remember,"cold opt-out");
            File.WriteAllText(Path.Combine(cold.Home,"play-shelf-v1.txt"),"bad");cold.shelf=null;
            ExpectPlay(cold.NewSetupBatch(false)==null&&!cold.shelf.Remember,"invalid preferences");
        }
        var g=games[0];var other=games[1];
        string key=g.Install.Key;
        var batch=new InstallWatch.SetupBatch(watch);
        ExpectPlay(InstallWatch.SetupBatch.RouteResult(Route.Adaptive,g)==WatchAction.External&&
            InstallWatch.SetupBatch.RouteResult(Route.Encore,g)==WatchAction.Recheck&&
            InstallWatch.SetupBatch.RouteResult(Route.Upgrade,g)==WatchAction.Recheck,"unconfirmed Encore never reported as LSFG");
        g.Scaling.NeedsProof=true;
        ExpectPlay(InstallWatch.SetupBatch.RouteResult(Route.Adaptive,g)==WatchAction.Recheck,"unconfirmed renderer");
        ExpectPlay(InstallWatch.SetupBatch.RuleResult(g,true)==WatchAction.NeedsRenderer,"restored rule still needs proof");
        g.Scaling.ExternalOnly=true;
        ExpectPlay(InstallWatch.SetupBatch.RouteResult(Route.Adaptive,g)==WatchAction.Recheck,"external-only label cannot supply renderer proof");
        g.Scaling.ExternalOnly=false;
        g.Scaling.NeedsProof=false;
        g.Scaling.Issue="Conflict";
        ExpectPlay(InstallWatch.SetupBatch.RuleResult(g)==WatchAction.Recheck,"rule with conflict");
        g.Scaling.Issue="";
        batch.Record(g,WatchAction.External);
        other.Deferred=true;batch.Record(other,WatchAction.External);other.Deferred=false;
        batch.Publish(watch,true);
        OpenHealthGroup(RecentChecks);healthSearch.Text="library scan";
        ExpectPlay(HomeControl("Recent checks    1")!=null&&HomeControl("Game setup for Example 1")!=null&&
            HomeControl("Game setup for Example 2")==null,"search for scan results and exclude deferred titles");
        var current=watch.Result(key);
        var replaced=new InstallWatch{Drives=watch.Drives};replaced.RememberResults(true);
        batch=new InstallWatch.SetupBatch(watch);batch.Record(g,WatchAction.Encore);
        batch.Publish(replaced,true);batch.Publish(watch,true);
        ExpectPlay(replaced.Result(key)==null&&watch.Result(key)==current,"cannot cross watch sessions or replay");
        batch=new InstallWatch.SetupBatch(watch);batch.Record(g,WatchAction.Encore);
        batch.Publish(watch,false);batch.Publish(watch,true);
        ExpectPlay(watch.Result(key)==current,"retention declined");
        steamWatch=null;
        Console.WriteLine("PASS library batch route truthfulness, deferred games, search, opt-out and replaced watch isolation");
    }
    static T FinderControl<T>(DependencyObject root) where T:DependencyObject {
        if(root is T)return (T)root;
        foreach(var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>()){
            var found=FinderControl<T>(child);
            if(found!=null)return found;
        }
        return null;
    }
    void ExerciseReportNavigation(){
        inventoryLoaded=false;previewPortable=true;PlayHome();
        ExpectPlay(HomeControl("Open Lichii 4×")!=null&&HomeControl(LaunchPadApps.LibraryOptions)!=null&&
            HomeControl("View Lichii 4× renderer report")!=null&&
            HomeControl("Launchers")!=null&&HomeControl("Manage libraries")!=null,"portable welcome actions without inventory");
        diskStopped=true;PlayHome();
        ExpectPlay(HomeControl("Launchers")==null&&HomeControl("Open Lichii 4×")==null,"no action during disk stop");
        diskStopped=false;inventoryLoaded=true;PlayHome();
        previewReports.UnionWith(new[]{RendererMonitor.Standard,RendererMonitor.Vodka,LongshotReport});
        QuickFind();
        var input=FinderControl<TextBox>(finder);
        var commands=FinderControl<ListBox>(finder);
        Func<string,string> first=text=>{
            input.Text=text;
            return commands.SelectedItem==null?"":AutomationProperties.GetName((ListBoxItem)commands.SelectedItem);
        };
        ExpectPlay(first("longshot fps").EndsWith("Longshot")&&first("lichii 4x fps").EndsWith("Lichii 4×")&&first("stock lichii fps").EndsWith("Standard")&&
            first("gta output").Contains("VODKA")&&first("lichii 4x").StartsWith("Open Lichii"),"report and launch intent");
        CloseFind();
        previewReports.Clear();launcherApps["Lichii"]="fixture";launcherApps["Americas Launcher"]="fixture";
        QuickFind();input=FinderControl<TextBox>(finder);commands=FinderControl<ListBox>(finder);
        ExpectPlay(first("stock lichii fps")==""&&first("gta output")==""&&first("open lichii")=="Open Lichii",
            "shortcut alone cannot establish report availability");
        CloseFind();
        // Synthetic report controls only. Do not enter real launcher discovery.
        page=1;globalBody.Children.Clear();
        var links=Put(globalBody,new WrapPanel());
        bool activated=false;
        var apps=Put(globalBody,Btn("Apps",null,delegate{activated=true;}));
        Gap(globalBody,1100);
        var late=Put(globalBody,new Border{Height=0});
        fourReading=Put(globalBody,Txt("portable"));launcherReading[1]=Put(globalBody,Txt("stock"));
        longshotStatus=Put(globalBody,Txt("Longshot"));
        Gap(globalBody,850);
        ReportLinks(links,apps);
        var scroll=Get<ScrollViewer>("globalPage");
        LayoutForPlay(960,620);
        ExpectPlay(scroll.ScrollableHeight>400,"report starts outside viewport");
        InvokeControl(HomeControl("Jump to Lichii 4× report"));
        LayoutForPlay(960,620);
        ExpectPlay(scroll.VerticalOffset>400,"portable link scrolls to report");
        var start=scroll.VerticalOffset;
        double top=fourReading.TranslatePoint(new Point(),scroll).Y;
        ExpectPlay(top>0&&top<180,"report and following details are visible together");
        late.Height=700;LayoutForPlay(960,620);
        ExpectPlay(Math.Abs(scroll.VerticalOffset-start-700)<2&&
            Math.Abs(fourReading.TranslatePoint(new Point(),scroll).Y-top)<2,"late shortcuts keep report in view");
        late.Height=60;LayoutForPlay(960,620);
        ExpectPlay(Math.Abs(scroll.VerticalOffset-start-60)<2,"collapse above report");
        scroll.ScrollToVerticalOffset(220);LayoutForPlay(960,620);
        late.Height=300;LayoutForPlay(960,620);
        ExpectPlay(launcherAnchor==null&&Math.Abs(scroll.VerticalOffset-220)<2,"manual scroll releases position");
        InvokeControl(HomeControl("Jump to launcher shortcuts"));
        LayoutForPlay(960,620);
        ExpectPlay(scroll.VerticalOffset<200&&!activated,"apps link reveals shortcuts without activation");
        ExpectPlay(fourReading.Focusable&&!launcherReading[1].Focusable&&HomeControl("Jump to VODKA · GTA report")==null,
            "correct portable report target");
        InvokeControl(HomeControl("Jump to Lichii · Standard report"));
        ExpectPlay(AutomationProperties.GetHelpText(launcherReading[1]).Contains("Standard")&&!longshotStatus.Focusable,
            "separate standard target");
        LayoutForPlay(960,620);
        ExpectPlay(launcherAnchor==launcherReading[1],"standard anchor active");
        // Route a focus event only in this offscreen WPF tree.
        navigation[1].RaiseEvent(new System.Windows.Input.KeyboardFocusChangedEventArgs(
            System.Windows.Input.Keyboard.PrimaryDevice,0,launcherReading[1],navigation[1]){
            RoutedEvent=System.Windows.Input.Keyboard.GotKeyboardFocusEvent});
        ExpectPlay(launcherAnchor==null,"focus outside report scroller cancels anchor");
        var retired=HomeControl("Jump to Longshot report");globalBody.Children.Clear();InvokeControl(retired);
        ExpectPlay(!longshotStatus.Focusable&&lastLaunch==default(DateTime)&&!checkingLaunch&&!readingApps&&!readingRenderers,
            "stale jump retired, no external activity");
        Console.WriteLine("PASS portable welcome and disk stop, report queries, distinct jump targets and detached links");
        Console.WriteLine("PASS launcher jump leaves room for details, follows delayed layout changes and respects manual scrolling");
    }
    static void ExercisePlayFilter(){
        var items=Enumerable.Range(1,90).Select(i=>new PlayItem{Name="Example "+i,Search=new SearchKey("Example "+i),
            Platform=i%2==0?"Steam":"GOG",Pinned=i==2,Suggestion=i%3==0?new GameGuidance(1,"","","",""):null}).ToList();
        var filter=new PlayFilter();
        var first=filter.Find(items,"Example",0,null,0);
        ExpectPlay(first.Count==90&&filter.Actions==30&&filter.Find(items,"Example",0,null,0)==first,
            "paging reuses matching snapshot");
        ExpectPlay(filter.Find(items,"Example",1,null,0).Single()==items[1]&&filter.Actions==30,
            "pinned filter keeps all matching next steps");
        ExpectPlay(filter.Find(items,"Example",1,"Steam",0).Single()==items[1]&&filter.Actions==15,
            "store narrows next steps");
        ExpectPlay(filter.Find(items,"Example 3",1,"Steam",0).Count==0&&filter.Outside&&filter.Actions==2,
            "query narrows next steps and detects excluded exact match");
        var sorted=filter.Find(items,"Example",0,null,1);
        ExpectPlay(sorted[1]==items[9]&&filter.Find(items,"Example",0,null,0)[1]==items[1],"sort invalidates order");
        var replacement=items.Skip(1).ToList();
        ExpectPlay(filter.Find(replacement,"Example",0,null,0).First()==items[1],"new snapshot drops retired title");
        replacement=new List<PlayItem>{items[29],items[2],items[2]};
        ExpectPlay(filter.Find(replacement,"Example 3",0,null,0)[0]==items[2]&&filter.Exact==2&&!filter.Outside,
            "duplicate exact promotion remains guarded");
        var conflict=items[1];
        conflict.ReadingIssue=true;
        items[2].ReadingIssue=true;
        var due=new PlayFilter();
        var conflicts=due.Find(items,"",6,null,0);
        ExpectPlay(due.Actions==31&&conflicts.Count==31&&conflicts.Take(2).Contains(conflict)&&conflicts.Take(2).Contains(items[2]),
            "generator conflicts lead Next steps and do not double count setup advice");
        ExpectPlay(due.Find(items,"",6,"Steam",0).Contains(conflict)&&due.Actions==16&&
            !due.Find(items,"",6,"GOG",0).Contains(conflict)&&due.Actions==15,"conflicts respect the selected store");
        Console.WriteLine("PASS Play paging reuse, next step counts, exact titles and search invalidation");
    }
    void ExerciseTitleRanking(){
        var terms=new Terms("   example   1  ");
        var sorted=new List<string>{"Example 10","Example 1","Example 11","EXAMPLE  1"};
        ExpectPlay(terms.Promote(sorted,x=>x)==2&&sorted.SequenceEqual(new[]{"Example 1","EXAMPLE  1","Example 10","Example 11"}),
            "stable full-title grouping");
        var regular=new AppChoice{Name="Lichii",Button=new Button()};
        var portable=new AppChoice{Name="Lichii 4×",Button=new Button()};
        var choices=new List<AppChoice>{portable,regular};
        ExpectPlay(FirstApp(choices,"Lichii")==regular&&FirstApp(choices,"Open Lichii")==regular&&
            FirstApp(choices,"Lichii 4x")==portable,"exact stock and portable shortcuts");
        regular.Button.Visibility=Visibility.Collapsed;
        ExpectPlay(FirstApp(choices,"Lichii")==null&&FirstApp(choices,"Lichii 4x")==portable,"no edition substitution");
        var twoStores=new[]{
            new PlayItem{Name="Zoom",Platform="Steam",Search=new SearchKey("Zoom"),Last=200},
            new PlayItem{Name="Alpha",Platform="GOG",Search=new SearchKey("Alpha"),Last=300},
            new PlayItem{Name="Bravo",Platform="Steam",Search=new SearchKey("Bravo"),Last=100}};
        var all=new Terms("");int actions;
        ExpectPlay(BrowseGames(twoStores,0,"Steam",1,all,out actions).Select(t=>t.Name).SequenceEqual(new[]{"Bravo","Zoom"})&&
            BrowseGames(twoStores,0,null,2,all,out actions)[0].Name=="Alpha"&&BrowseGames(twoStores,0,null,3,all,out actions)[1].Name=="Zoom"&&
            BrowseGames(twoStores,0,null,0,all,out actions).SequenceEqual(twoStores),"store and order preserve original smart order");
        homeStore="Missing";
        homeSearch.Text="Example 1";
        var hidden=HomeControl("Reveal exact title in All");
        ExpectPlay(hidden.Visibility==Visibility.Visible&&HomeControl("Show Example 1")==null,"store excludes exact title");
        InvokeControl(hidden);
        ExpectPlay(homeStore==null&&homeSearch.Text=="Example 1"&&HomeControl("Show Example 1")!=null,"expose exact title without launch");
        var focusTarget=HomeControl("Review Example 1");
        homeSearch.Text="Example 1 ";
        ExpectPlay(focusTarget!=null&&HomeControl("Review Example 1")==focusTarget,"same search result retains spotlight actions");
        homeSearch.Clear();
        var when=DateTime.UtcNow;
        ExpectPlay(AllowPreparation(true,false,false,true,when,when)&&!AllowPreparation(false,false,false,true,when,when)&&
            !AllowPreparation(true,true,false,true,when,when)&&!AllowPreparation(true,false,true,true,when,when)&&
            !AllowPreparation(true,false,false,false,when,when)&&!AllowPreparation(true,false,false,true,when,when.AddSeconds(1)),
            "tray needs a healthy idle interval with no prior view or preparation");
        Console.WriteLine("PASS Play store, sort, exact reveal and tray idle gate");
        shelf.Toggle(PlayShelf.Key(games[9]));refreshHome();
        homeSearch.Text="Example 1";
        ExpectPlay(ActionsIn(globalBody).First(b=>AutomationProperties.GetName(b).StartsWith("Show Example ")).
            GetValue(AutomationProperties.NameProperty).Equals("Show Example 1"),"exact before pinned longer name");
        InvokeControl(HomeControl("Pinned"));
        var reveal=HomeControl("Reveal exact title in All");
        ExpectPlay(reveal.Visibility==Visibility.Visible&&HomeControl("Show Example 1")==null,"exact game filtered out");
        InvokeControl(reveal);
        ExpectPlay(homeGroup==0&&homeSearch.Text=="Example 1"&&HomeControl("Show Example 1")!=null&&
            reveal.Visibility==Visibility.Collapsed,"reveal without dispatch");
        games[1].Name="Example 1";refreshHome();
        ExpectPlay(globalBody.Children.OfType<TextBlock>().Any(t=>t.Visibility==Visibility.Visible&&
            t.Text.StartsWith("Several installations")),"duplicate guidance");
        var duplicateLabels=ActionsIn(globalBody).Select(x=>AutomationProperties.GetName(x))
            .Where(x=>x.StartsWith("Show Example 1   ·")).ToArray();
        ExpectPlay(duplicateLabels.Length==2&&duplicateLabels.Any(x=>x.Contains("195001"))&&
            duplicateLabels.Any(x=>x.Contains("195002")),"distinct installation cards");
        previewPortable=true;launcherApps["Lichii"]="fixture";
        QuickFind();
        var searchBox=FinderControl<TextBox>(finder);
        searchBox.Text="play example 1";
        var commands=FinderControl<ListBox>(finder);
        ExpectPlay(commands.Items.Count>=2&&commands.SelectedItem==null,"ambiguous quick command has no automatic selection");
        var names=commands.Items.Cast<ListBoxItem>().Take(2).Select(x=>AutomationProperties.GetName(x)).ToArray();
        ExpectPlay(names.Any(x=>x.Contains("195001"))&&names.Any(x=>x.Contains("195002")),"distinct installation commands");
        searchBox.Text="open lichii";
        ExpectPlay(AutomationProperties.GetName((ListBoxItem)commands.SelectedItem)=="Open Lichii","exact standard launcher");
        searchBox.Text="open lichii 4x";
        ExpectPlay(AutomationProperties.GetName((ListBoxItem)commands.SelectedItem).StartsWith("Open Lichii 4×"),
            "explicit portable command");
        launcherApps.Remove("Lichii");updateFinder();searchBox.Text="open lichii";
        foreach(string text in new[]{"Lichii","Open  Lichii","Switch Home Menu","open home menu","open lichii"}){
            searchBox.Text=text;
            ExpectPlay(commands.SelectedItem==null&&commands.Items.Count==1&&!((ListBoxItem)commands.Items[0]).IsEnabled,
                "missing standard shortcut cannot select portable "+text);
        }
        readingApps=true;updateFinder();
        ExpectPlay(commands.SelectedItem==null,"pending stock discovery");
        readingApps=false;
        launcherApps["Lichii"]="fixture";updateFinder();
        ExpectPlay(commands.SelectedItem==null&&AutomationProperties.GetName((ListBoxItem)commands.Items[0])=="Open Lichii",
            "late exact match cannot retain the partial selection");
        updateFinder();
        ExpectPlay(commands.SelectedItem==null,"no automatic reselection after withdrawal");
        searchBox.Text="Lichii";
        ExpectPlay(AutomationProperties.GetName((ListBoxItem)commands.SelectedItem)=="Open Lichii","bare standard title");
        launcherApps.Remove("Lichii");updateFinder();
        ExpectPlay(commands.SelectedItem==null,"stock withdrawal cannot launch portable");
        searchBox.Text="home menu 4x";
        ExpectPlay(AutomationProperties.GetName((ListBoxItem)commands.SelectedItem).StartsWith("Open Home Menu 4×"),"explicit portable menu");
        Console.WriteLine("PASS missing, pending, late and withdrawn standard shortcuts never substitute portable Lichii");
        CloseFind();
        ExpectPlay(lastLaunch==default(DateTime)&&!checkingLaunch&&!readingApps,"no app started");
        Console.WriteLine("PASS exact game and app ordering, pinned filter escape, duplicate installation guidance and Quick Find ambiguity");
    }
    void ExercisePortableTray(){
        var now=DateTime.UtcNow;
        var sample=new RendererMonitor.Reading{Session="private-process-id",Notify=true,Report="transient",
            Pair=new LichiiStatus.Pair{Text="4× requested · 2× average over 6 s\n120 FPS · 60 real + 60 generated"}};
        var batch=new RendererMonitor.Reading[RendererMonitor.Count];
        batch[RendererMonitor.Portable]=sample;
        shelf=null;inventoryLoaded=false;
        RememberPortableCheck(null,now,TimeSpan.Zero);
        ExpectPlay(shelf==null,"no preferences read without a usable reading");
        RememberPortableCheck(batch,now,TimeSpan.Zero,playGeneration);
        ExpectPlay(shelf!=null&&shelf.Remember&&PortableCheckLabel(now)!=null,"tray-only startup with no inventory");
        trayMeasurement=null;
        int oldGeneration=playGeneration++;
        RememberPortableCheck(batch,now,TimeSpan.Zero,oldGeneration);
        ExpectPlay(PortableCheckLabel(now)==null,"late completion cannot restore a cleared measurement");
        RememberPortableCheck(batch,now,TimeSpan.Zero);
        ExpectPlay(PortableCheckLabel(now).Contains("120 FPS")&&!PortableCheckLabel(now).Contains("private")&&
            PortableCheckLabel(now.AddSeconds(12))==null&&PortableCheckLabel(now)==null,"expiry and private session key");
        RememberPortableCheck(batch,now,TimeSpan.FromSeconds(3));
        ExpectPlay(PortableCheckLabel(now)==null,"ignore late results");
        RememberPortableCheck(batch,now,TimeSpan.Zero);shelf.Remember=false;
        ExpectPlay(PortableCheckLabel(now)==null,"turning off recent games hides sample");
        shelf.Remember=true;RememberPortableCheck(batch,now,TimeSpan.Zero);
        RememberPortableCheck(null,now,TimeSpan.Zero);
        ExpectPlay(PortableCheckLabel(now)==null,"missed reading clears the report");
        int library=0,home=0,report=0,pick=0,recap=0;
        var sections=new List<string>();
        using(var menu=new System.Windows.Forms.ContextMenuStrip()){
            var refresh=AddPortableTray(menu,value=>{if(value)home++;else library++;},()=>report++,()=>pick++,sections.Add,()=>recap++);
            var group=(System.Windows.Forms.ToolStripMenuItem)menu.Items[0];
            var actions=group.DropDownItems;
            refresh();ExpectPlay(!group.Available,"no menu without portable package");
            previewPortable=true;
            RememberPortableCheck(batch,DateTime.UtcNow,TimeSpan.Zero);refresh();
            ExpectPlay(group.Available&&group.AccessibleDescription.Contains("2× average")&&actions[0].Available&&!actions[0].Enabled&&actions[0].Text.Contains("2× average")&&
                actions[1].Enabled&&actions[2].Enabled&&actions[3].Enabled&&actions[4].Enabled&&!actions[5].Available,"portable menu is ready");
            actions[1].PerformClick();actions[2].PerformClick();actions[3].PerformClick();actions[4].PerformClick();
            ExpectPlay(home==1&&library==1&&report==1&&pick==1,"distinct tray targets");
            var updates=actions[6];var recovery=actions[7];var sessions=actions[8];var choice=actions[9];
            ExpectPlay(updates.Enabled&&recovery.Enabled&&!sessions.Available,"no recap before measurement");
            updates.PerformClick();recovery.PerformClick();
            ExpectPlay(sections.SequenceEqual(new[]{LaunchPadApps.PortableUpdates,LaunchPadApps.PortableRecovery}),
                "direct tray routes to portable sections");
            choice.PerformClick();
            ExpectPlay(actions[1].Text=="Open selected library"&&choice.Text==LaunchPadApps.LibraryOptions&&
                sections.Count==3&&sections.Last()==LaunchPadApps.LibraryOptions&&library==1,
                "tray library settings are distinct from opening Lichii");
            measuredFour.Observe(new RendererMonitor.Reading{Session="private",Intervals=new[]{
                new LichiiStatus.Window{End=4,Seconds=4,Real=120,Shown=480,Four=120,Configured=4},
                new LichiiStatus.Window{End=7,Seconds=3,Real=180,Shown=720,Four=180,Configured=4}}},now);
            refresh();sessions.PerformClick();
            ExpectPlay(sessions.Available&&sessions.Enabled&&recap==1&&!sessions.Text.Contains("private"),"session shortcut after play");
            shelf.Remember=false;sessions.PerformClick();refresh();
            ExpectPlay(!sessions.Available&&recap==1,"retention opt out revokes an open menu command");
            shelf.Remember=true;refresh();measuredFour.Clear();sessions.PerformClick();refresh();
            ExpectPlay(!sessions.Available&&recap==1,"clearing the last sample revokes the shortcut");
            var currentGpu=Hardware.Current;
            try{
                Hardware.Current=Hardware.Classify("NVIDIA GeForce RTX 5060");
                actions[1].PerformClick();actions[4].PerformClick();refresh();
                ExpectPlay(!actions[1].Enabled&&actions[3].Enabled&&!actions[4].Enabled&&actions[5].Available&&
                    actions[5].Text.Contains("3080")&&library==1&&pick==1,"incompatible GPU still exposes report without launching");
            }finally{Hardware.Current=currentGpu;}
            refresh();
            fourPicking=true;actions[4].PerformClick();refresh();
            ExpectPlay(!updates.Enabled&&!recovery.Enabled&&!choice.Enabled,"no navigation during file selection");
            ExpectPlay(!actions[4].Enabled&&pick==1&&!AllowTrayPortable(),"no concurrent game picker");
            fourPicking=false;refresh();
            fourRepairing=true;actions[2].PerformClick();refresh();
            ExpectPlay(actions[5].Available&&group.AccessibleDescription.Contains("Waiting")&&!actions[1].Enabled&&!actions[3].Enabled&&!actions[4].Enabled,"repair interlock");
            fourRepairing=false;busy=true;refresh();
            ExpectPlay(!actions[2].Enabled,"busy interlock");
            busy=false;refresh();previewPortable=false;
            updates.PerformClick();recovery.PerformClick();
            choice.PerformClick();
            ExpectPlay(sections.Count==3,"no stale portable navigation after removal");
            actions[1].PerformClick();actions[3].PerformClick();actions[4].PerformClick();refresh();
            ExpectPlay(!group.Available&&group.AccessibleDescription==""&&!actions[0].Available&&home==1&&library==1&&report==1&&pick==1,"withdrawn menu cannot dispatch");
            previewPortable=true;diskStopped=true;refresh();
            ExpectPlay(!group.Available,"disk stop disables shortcut");
            diskStopped=false;
        }
        ExpectPlay(!readingRenderers&&!checkingLaunch&&!readingApps&&lastLaunch==default(DateTime),"no monitor or launches");
        Console.WriteLine("PASS isolated tray library, Home Menu, report, expiry, privacy, busy, repair and package withdrawal");
        Console.WriteLine("PASS direct tray updates, recovery and session access, clearing, retention and stale action guards");
    }
    void ExerciseRateChart(){
        var previousGPU=Hardware.Current;
        try{
            page=1;globalBody.Children.Clear();
            var block=Put(globalBody,Stack());
            fourRefresh=Btn("Check files",null,delegate{});
            fourRepair=Btn("Repair copies",null,delegate{});
            fourBuilds=Put(block,new WrapPanel());
            fourBuildPicker=Btn("Check a new build",null,delegate{});
            FourPlayControls(block);UpdateFourActions();LayoutForPlay(920,560);
            ExpectPlay(fourBuildPicker.IsEnabled,"portable build check for supported GPU");
            fourInterrupted=true;UpdateFourActions();
            ExpectPlay(!fourBuildPicker.IsEnabled&&!fourRepair.IsEnabled&&!fourPlay.IsEnabled&&
                fourRefresh.IsEnabled&&fourBuilds.IsEnabled,"unfinished switch leaves recovery actions available");
            Hardware.Current=Hardware.Classify("NVIDIA GeForce RTX 5060");UpdateFourActions();
            ExpectPlay(fourBuilds.IsEnabled&&!fourBuildPicker.IsEnabled&&!fourPlay.IsEnabled,"build recovery remains available after adapter change");
            Hardware.Current=previousGPU;
            fourInterrupted=false;fourChecking=true;UpdateFourActions();
            ExpectPlay(!fourBuilds.IsEnabled&&!fourDesktop.IsEnabled&&!fourSendTo.IsEnabled&&fourPlay.IsEnabled,
                "no concurrent version switches or shortcut picker during package check");
            fourInterrupted=fourChecking=false;UpdateFourActions();
            ExpectPlay(fourPlay.Children.Count==4&&fourPlay.IsEnabled&&fourDesktop.IsEnabled&&fourSendTo.IsEnabled&&fourPlay.Visibility==Visibility.Visible&&
                fourStandard.Visibility==Visibility.Collapsed&&fourRepair.IsEnabled,"3080 portable controls without a stock substitute");
            ExpectPlay(fourLinks.Visibility==Visibility.Collapsed,"hide shortcut choices until requested");
            InvokeControl(fourLinksToggle);
            LayoutForPlay(920,560);
            ExpectPlay(fourLinks.Visibility==Visibility.Visible&&fourLinks.Children.Count==3&&
                fourLibraryShortcut.IsEnabled&&fourDesktop.IsEnabled&&fourSendTo.IsEnabled,
                "library, game and Send to links share one shortcut group");
            fourChecking=true;UpdateFourActions();
            ExpectPlay(!fourLinksToggle.IsEnabled&&!fourLibraryShortcut.IsEnabled&&!fourLinks.IsEnabled,
                "no shortcut dispatch during a file check");
            fourChecking=false;UpdateFourActions();
            InvokeControl(fourLinksToggle);
            ExpectPlay(fourLinks.Visibility==Visibility.Collapsed,"close shortcut choices without launching");
            InvokeControl(fourLinksToggle);
            launcherReading[RendererMonitor.Standard]=Txt("Standard");
            foreach(var name in new[]{"NVIDIA GeForce RTX 5060","NVIDIA GeForce RTX 4070","NVIDIA GeForce RTX 3080 Laptop GPU","AMD Radeon"}){
                Hardware.Current=Hardware.Classify(name);UpdateFourActions();
                ExpectPlay(fourHelp.Text.Contains(name.Contains("5060")?"4×":name.Contains("4070")?"2×":name.Contains("Laptop")?"LSFG":"built-in")&&
                    !fourPlay.IsEnabled&&fourPlay.Visibility==Visibility.Collapsed&&fourLinks.Visibility==Visibility.Collapsed&&
                    !fourLibraryShortcut.IsEnabled&&fourStandard.Visibility==Visibility.Visible&&
                    fourStandard.IsEnabled&&fourRefresh.IsEnabled&&!fourRepair.IsEnabled&&!fourBuildPicker.IsEnabled&&!fourBuilds.IsEnabled,
                    "other GPU gets stock guidance and read-only checks");
            }
            Hardware.Current=Hardware.Classify();UpdateFourActions();
            ExpectPlay(fourPlay.IsEnabled&&fourHelp.Text.Contains("rechecks")&&!fourRepair.IsEnabled,"unknown GPU cannot repair without a fresh check");
            Hardware.Current=previousGPU;fourRepairing=true;UpdateFourActions();
            ExpectPlay(!fourPlay.IsEnabled&&!fourStandard.IsEnabled,"repair guards both sets of actions");
            fourRepairing=false;UpdateFourActions();
            ExpectPlay(fourPlay.IsEnabled&&fourStandard.IsEnabled,"both actions available again");
        }finally{Hardware.Current=previousGPU;fourBuildPicker=null;fourBuilds=null;fourInterrupted=false;}
        Console.WriteLine("PASS offscreen portable action groups, 3080, laptop, RTX 40, 5060, Radeon, unknown adapter and repair guards");
        page=1;globalBody.Children.Clear();
        fourChart=Put(globalBody,Stack());
        fourRecap=Put(globalBody,Txt(""));
        var now=DateTime.UtcNow;
        var batch=new RendererMonitor.Reading{Session="private",Intervals=new[]{
            new LichiiStatus.Window{End=4,Seconds=4,Real=120,Shown=480,Four=120,Configured=4},
            new LichiiStatus.Window{End=7,Seconds=3,Real=180,Shown=720,Four=180,Configured=4}}};
        measuredFour.Observe(batch,now);UpdateFourChart(now);LayoutForPlay(940,560);
        var chart=fourChart.Children.OfType<Grid>().Single();
        var bars=chart.Children.Cast<Border>().ToArray();
        ExpectPlay(bars.Length==2&&bars[0].ActualWidth>bars[1].ActualWidth&&
            ((Border)bars[1].Child).ActualHeight==2*((Border)bars[0].Child).ActualHeight&&
            AutomationProperties.GetName(chart).Contains("42% of 7 s")&&
            AutomationProperties.GetName(bars[1]).Contains("60 real + 180 generated")&&
            !AutomationProperties.GetName(chart).Contains("private"),"time and FPS encoded separately");
        UpdateFourChart(now.AddSeconds(1));
        ExpectPlay(chart.Parent==fourChart&&fourRecap.Visibility==Visibility.Collapsed,"stable chart without duplicate summary between polls");
        shelf.Remember=false;UpdateFourChart(now.AddSeconds(2));
        ExpectPlay(fourChart.Visibility==Visibility.Collapsed&&measuredFour.Count==0&&chart.Parent==null&&fourRecap.Text=="","opt-out discards chart and recap");
        shelf.Remember=true;
        measuredFour.Observe(batch,now);UpdateFourChart(now.AddSeconds(12));
        ExpectPlay(fourChart.Visibility==Visibility.Collapsed&&measuredFour.Count==0,"chart expires without a new read");
        ExpectPlay(fourRecap.Visibility==Visibility.Visible&&fourRecap.Text.Contains("7 s")&&fourRecap.Text.Contains("42%")&&
            !fourRecap.Text.Contains("private"),"expired live chart becomes an anonymous dated recap");
        trayMeasurement="old";
        ForgetPortableReadings(now.AddSeconds(13));
        measuredFour.Observe(batch,now.AddSeconds(15));UpdateFourChart(now.AddSeconds(15));
        ExpectPlay(fourRecap.Visibility==Visibility.Collapsed&&fourRecap.Text==""&&trayMeasurement==null&&
            measuredFour.Count==0,"clear history withdraws recap and blocks replay of pre-clear windows");
        measuredFour.Observe(batch,now.AddSeconds(31));
        ExpectPlay(measuredFour.Recap!=null,"new observations allowed after the retained tail is entirely newer than the clear");
        Console.WriteLine("PASS offscreen portable chart proportional widths, output heights, text equivalents, no redraw, opt-out and expiry");
    }
    void ExerciseFourSummary(){
        const string stock=@"C:\Fixture\Stock\lichii.exe",menuExe=@"C:\Fixture\Menu\lichii.exe";
        const string managed=@"C:\Fixture\Lichii4x",normal=@"C:\Fixture\Roaming";
        ExpectPlay(StandardLichiiPath()==null,"no inferred shortcut before discovery");
        launcherApps[LaunchPadApps.HomeMenu]=menuExe;
        ExpectPlay(StandardLichiiPath()==menuExe,"Home Menu shortcut as a fallback");
        launcherApps["Lichii"]=stock;
        int inspected=0;
        var portable=RendererFG.StockProbe.Read(StandardLichiiPath(),managed,path=>{
            ExpectPlay(path==stock,"prefer the standard app over Home Menu");
            inspected++;
            return new RendererFG.StockProbe.Stamp{Product="Lichii",Description="Lichii",Company="Lichii Emulator Project",
                Original="lichii.exe",Internal="lichii.exe",Portable=true};
        });
        var redirect=RendererFG.StockProbe.Read(null,managed,path=>{inspected++;return null;},
            RendererFG.StockProbe.RedirectsRoaming(@"D:\Fixture\Custom",normal));
        ExpectPlay(inspected==1&&portable.DifferentProfile&&redirect.DifferentProfile&&
            redirect.Describe(715).Contains("roaming override")&&!redirect.Describe(0).Contains("roaming override")&&
            !portable.Describe(0).Contains("Windows roaming"),"profile warning applies only to the managed library");
        foreach(string value in new[]{null,"","relative",@"C:relative",@"\rooted",@"c:/fixture/roaming/"})
            ExpectPlay(!RendererFG.StockProbe.RedirectsRoaming(value,normal),"stock ignores relative overrides or uses the same library");
        ExpectPlay(RendererFG.StockProbe.RedirectsRoaming(@"\\fixture\share",normal),"absolute network override detected lexically");
        previewPortable=true;refreshHome();
        Func<string,string> caption=name=>((StackPanel)HomeControl(name).Content).Children.OfType<TextBlock>().Single().Text;
        ExpectPlay(caption("Open Lichii")=="Lichii · Standard"&&caption("Open Switch Home Menu")=="Switch Home Menu · Standard",
            "stock controls have visible edition names and retain their accessible actions");
        int reads=0;
        Action<string,Exception> finish=null;
        Action<Action<string,Exception>> probe=done=>{reads++;finish=done;};
        using(var menu=new System.Windows.Forms.ContextMenuStrip()){
            var sync=AddPortableTray(menu,delegate{},delegate{},delegate{},delegate{},delegate{});
            var group=menu.Items[0];
            sync();
            ExpectPlay(!fourSummaryPending&&fourSummary==null&&group.Text==fourHomeSummary.Text,"preview cannot probe installed data");
            busy=true;ReadFourSummary(probe);busy=false;
            fourRepairing=true;ReadFourSummary(probe);fourRepairing=false;
            diskStopped=true;ReadFourSummary(probe);diskStopped=false;
            ExpectPlay(reads==0,"summary suppressed during scan, repair or disk stop");
            ReadFourSummary(probe);ReadFourSummary(probe);
            ExpectPlay(reads==1&&fourSummaryPending,"single pending library read");
            InvalidateFourSummary();
            finish("Obsolete library",null);
            ExpectPlay(fourSummary==null&&!group.Text.Contains("Obsolete"),"discard old choice completion");
            ReadFourSummary(probe);
            finish("My library · Build 715",null);
            ReadFourSummary(probe);
            ExpectPlay(reads==2&&group.Text.Contains("My library · Build 715")&&group.Text==fourHomeSummary.Text&&
                group.AccessibleDescription.Contains("My library"),"same resolved library cached on Play and tray");
            InvalidateFourSummary();ReadFourSummary(probe);
            finish(portable.DifferentProfile?"Roaming profile differs · Build 715":"My library · Build 715",null);
            ExpectPlay(group.Text.Contains("Roaming profile differs")&&group.Text==fourHomeSummary.Text&&
                !group.Text.Contains("Fixture"),"Play and tray flag a different 4× library without displaying paths");
            homeSearch.Text="Longshot";
            ExpectPlay(fourHomeSummary.Visibility==Visibility.Collapsed,"irrelevant launcher search hides library details");
            homeSearch.Text="Lichii 4x";
            ExpectPlay(fourHomeSummary.Visibility==Visibility.Visible,"4× search shows library details");
            InvalidateFourSummary();ReadFourSummary(probe);
            finish("Separate library · portable",null);
            ExpectPlay(group.Text.Contains("Separate library")&&group.Text==fourHomeSummary.Text,"honor separate library choice");
            inventoryLoaded=false;PlayHome();
            ExpectPlay(fourHomeSummary.Text==group.Text,"welcome also identifies the selected library");
            InvalidateFourSummary();ReadFourSummary(probe);
            finish(null,new InvalidOperationException("private"));
            ExpectPlay(group.Text.Contains("Check library and build")&&group.Text==fourHomeSummary.Text&&
                !group.Text.Contains("private"),"unreadable choice never guesses a profile or discloses a path");
            InvalidateFourSummary();ReadFourSummary(probe);previewPortable=false;sync();
            ExpectPlay(!group.Available,"withdraw absent package");
            previewPortable=true;sync();finish("Withdrawn",null);
            ExpectPlay(group.Available&&fourSummary==null,"ignore old results even after package reappears");
        }
        ExpectPlay(fourTraySummary==null&&!fourSummaryPending&&!readingApps&&!checkingLaunch,"no retained tray callbacks or launches");
        Console.WriteLine("PASS isolated Play, welcome and tray library summaries, profile mismatches, edition labels, pending, choice, failure and withdrawal");
    }
    void ExerciseEditionTargets(){
        games[0].Name="Open Lichii";
        games[1].Name="Home Menu 4x";
        games[2].Name="Lichii 4x";
        launcherApps["Lichii"]="fixture";
        launcherApps[LaunchPadApps.HomeMenu]="fixture menu";
        launcherApps[LaunchPadApps.PortableLibrary]="wrong";
        launcherApps[LaunchPadApps.PortableMenu]="wrong";
        launcherApps[LaunchPadApps.PortableGame]="wrong";
        previewPortable=true;refreshHome();
        homeSearch.Text="Lichii 4x";
        ExpectPlay(HomeControl("Choose the Lichii 4× library on Launchers").Visibility==Visibility.Visible&&
            HomeControl("Open the selected Lichii 4× library").Visibility==Visibility.Visible,"edition search also shows library choice");
        homeSearch.Text="Lichii repair";
        var recoveryLink=HomeControl("View Lichii 4× recovery");
        ExpectPlay(recoveryLink!=null&&recoveryLink.Visibility==Visibility.Visible&&!recoveryLink.AllowDrop&&
            HomeControl("Open the selected Lichii 4× library").Visibility!=Visibility.Visible,"repair search excludes open actions");
        homeSearch.Text="portable Lichii updates";
        ExpectPlay(HomeControl("View Lichii 4× updates").Visibility==Visibility.Visible&&
            recoveryLink.Visibility!=Visibility.Visible,"section links available on demand");
        homeSearch.Text="Lichii 4x Home Menu";
        ExpectPlay(HomeControl("Open Switch Home Menu in Lichii 4×").Visibility==Visibility.Visible&&
            HomeControl("Open Switch Home Menu").Visibility!=Visibility.Visible&&
            HomeControl("Open the selected Lichii 4× library").Visibility!=Visibility.Visible,"portable alias focuses only the menu");
        homeSearch.Text="Lichii file";
        var fileButton=HomeControl("Play a local file in Lichii 4×");
        ExpectPlay(fileButton!=null&&fileButton.Visibility==Visibility.Visible&&fileButton.AllowDrop&&
            HomeControl("Open the selected Lichii 4× library").AllowDrop&&
            !HomeControl("Open Switch Home Menu in Lichii 4×").AllowDrop&&
            !HomeControl("Open Lichii").AllowDrop,"only the portable library and file controls accept drops");
        var fileData=new DataObject();
        string title=@"C:\Fixture\A & B.nro";
        fileData.SetData(DataFormats.Text,title);
        ExpectPlay(DroppedPortableFile(fileData)==null&&PortableEffect(DragDropEffects.Move)==DragDropEffects.None&&
            PortableEffect(DragDropEffects.Copy|DragDropEffects.Link|DragDropEffects.Move)==DragDropEffects.Link&&
            PortableEffect(DragDropEffects.Copy|DragDropEffects.Move)==DragDropEffects.Copy,"no implicit text conversion or move");
        foreach(string[] files in new[]{new[]{title,title},new[]{title+".lnk"},new[]{@"\\server\share\a.nsp"},new[]{"--cli"},new string[0]}){
            fileData.SetData(DataFormats.FileDrop,files,false);
            ExpectPlay(DroppedPortableFile(fileData)==null,"unsafe drop refused");
        }
        foreach(string suffix in new[]{".XCI",".nsp",".nro"}){
            string path=Path.ChangeExtension(title,suffix);
            fileData.SetData(DataFormats.FileDrop,new[]{path},false);
            ExpectPlay(DroppedPortableFile(fileData)==path,"single local game accepted");
        }
        homeSearch.Clear();
        QuickFind();
        var input=FinderControl<TextBox>(finder);var results=FinderControl<ListBox>(finder);
        Func<string,string> lookup=query=>{
            input.Text=query;
            return results.SelectedItem==null?"":AutomationProperties.GetName((ListBoxItem)results.SelectedItem);
        };
        ExpectPlay(results.SelectedItem==null&&lookup("  ")==""&&lookup("Lichii 4x")!=""&&lookup("")=="",
            "blank, whitespace and cleared searches never preselect a launcher");
        ExpectPlay(lookup("open lichii")=="Open Lichii"&&lookup("home menu")=="Open Switch Home Menu",
            "stock targets survive game title collisions");
        foreach(string name in new[]{"Lichii updates","Lichii 4x rollback","portable Lichii build","Open Lichii 4× version"})
            ExpectPlay(lookup(name)=="View Lichii 4× updates"&&results.Items.Count==1,"exact update route "+name);
        foreach(string name in new[]{"Lichii 4x library","Use my library","Lichii missing games","Choose 4× library"})
            ExpectPlay(lookup(name)==LaunchPadApps.LibraryOptions&&results.Items.Count==1,"exact library route "+name);
        foreach(string name in new[]{"Lichii repair","Lichii 4x backup","portable Lichii check files"})
            ExpectPlay(lookup(name)=="View Lichii 4× recovery"&&results.Items.Count==1,"exact recovery route "+name);
        foreach(string name in new[]{"Open  Lichii 4x","lichii 4×","portable lichii"})
            ExpectPlay(lookup(name).StartsWith("Open Lichii 4×   ·")&&results.Items.Count==1,"explicit portable library "+name);
        foreach(string name in new[]{"Lichii file","Play Lichii 4× file","Play a file in Lichii 4x"})
            ExpectPlay(lookup(name).StartsWith("Play a file in Lichii 4×")&&results.Items.Count==1,"explicit file picker "+name);
        Console.WriteLine("PASS portable file picker aliases and drop targets, single native file, unsupported input, no move or handoff");
        foreach(string name in new[]{"switch home menu 4x","Lichii 4× Home Menu","open home menu 4x"})
            ExpectPlay(lookup(name).StartsWith("Open Home Menu 4×   ·")&&results.Items.Count==1,"explicit portable menu "+name);
        var adapter=Hardware.Current;
        try{
            Hardware.Current=Hardware.Classify("NVIDIA GeForce RTX 5060");updateFinder();
            ExpectPlay(results.SelectedItem==null&&lookup("Lichii 4x").StartsWith("View Lichii 4× setup")&&
                lookup("Home Menu 4x").StartsWith("View Lichii 4× setup")&&lookup("Lichii")=="Open Lichii","known incompatible adapter changes portable targets only");
            ExpectPlay(lookup("Lichii repair")=="View Lichii 4× recovery"&&lookup("Lichii build")=="View Lichii 4× updates","view recovery on changed GPU");
            CloseFind();refreshHome();
            homeSearch.Text="Lichii file";
            var guide=HomeControl("View Lichii 4× file setup");
            ExpectPlay(guide!=null&&guide.Visibility==Visibility.Visible&&!guide.AllowDrop&&
                HomeControl("View Lichii 4× setup").Visibility!=Visibility.Visible,"file search on other GPU routes to setup only");
            homeSearch.Clear();
            ExpectPlay(HomeControl("View Lichii 4× setup")!=null&&HomeControl("View Home Menu 4× setup")!=null&&
                HomeControl("Play a local file in Lichii 4×")==null&&!ActiveAppButton(fileButton)&&
                !HomeControl("View Lichii 4× setup").AllowDrop,
                "Play offers setup instead of launch");
        }finally{Hardware.Current=adapter;}
        refreshHome();QuickFind();
        input=FinderControl<TextBox>(finder);results=FinderControl<ListBox>(finder);
        ExpectPlay(lookup("Home Menu 4x").StartsWith("Open Home Menu"),"portable launch returns on supported hardware");
        previewPortable=false;updateFinder();
        ExpectPlay(lookup("Lichii updates")==""&&lookup("Lichii recovery")=="","removed portable setup never falls through to a launcher");
        ExpectPlay(results.SelectedItem==null&&lookup("lichii 4x")==""&&lookup("Home Menu 4x")==""&&lookup("Lichii file")==""&&
            lookup("Lichii 4x FPS")==""&&lookup("open lichii")=="Open Lichii","portable package removed without substitution");
        launcherApps.Remove("Lichii");updateFinder();
        ExpectPlay(results.SelectedItem==null&&lookup("Lichii")==""&&lookup("portable lichii")=="","no shortcut fallback");
        previewPortable=true;updateFinder();
        ExpectPlay(results.Items.Count==1&&results.SelectedItem==null&&lookup("Lichii 4x FPS").StartsWith("Renderer report"),
            "late portable discovery requires selection and restores report");
        CloseFind();
        ExpectPlay(!checkingLaunch&&!fourOpening&&!readingApps&&lastLaunch==default(DateTime),"no dispatch");
        Console.WriteLine("PASS Lichii exact edition actions, game name collisions, unavailable package, late discovery and report refresh");
        page=1;globalBody.Children.Clear();PortablePanel();LayoutForPlay(940,560);
        ShowPortableSection(LaunchPadApps.PortableRecovery);
        ExpectPlay(launcherAnchor==fourSetup&&fourSetup.Focusable,"reveal stable recovery status");
        ShowPortableSection(LaunchPadApps.PortableUpdates);
        ExpectPlay(launcherAnchor==fourUpdates&&fourUpdates.Focusable,"reveal updates header");
        BuildNotice("Check the build",true);LayoutForPlay(940,560);
        ExpectPlay(fourUpdateStatus.Visibility==Visibility.Visible&&fourUpdateStatus.Text=="Check the build"&&
            fourUpdateStatus.Foreground==Amber&&fourUpdateStatus.TranslatePoint(new Point(),fourUpdates).Y>0,
            "build outcomes are visible under the updates anchor");
        BuildNotice(null);
        ExpectPlay(fourUpdateStatus.Text==""&&fourUpdateStatus.Visibility==Visibility.Collapsed,"no stale outcome");
        previewPortable=false;
        ShowPortableSection(LaunchPadApps.PortableRecovery);
        ExpectPlay(launcherAnchor==fourUpdates&&!fourChecking&&!fourPicking&&!checkingLaunch,"no stale navigation or dialog");
        Console.WriteLine("PASS portable updates and recovery via Play and Quick Find, current anchors, changed GPU and withdrawal");
        previewPortable=true;
        var slot=Get<ContentControl>("noticeLink");
        PortableResult(false,1,noticeRevision);LayoutForPlay(955,550);
        var oldLink=slot.Content as Button;
        ExpectPlay(oldLink!=null&&AutomationProperties.GetName(oldLink)=="Check library and build"&&oldLink.ActualWidth>0,
            "compact 4× failure offers library and build checks");
        long prior=noticeRevision;
        Notify("Another warning");
        PortableResult(false,0,prior);InvokeControl(oldLink);
        ExpectPlay(slot.Content==null&&Get<TextBlock>("notice").Text=="Another warning"&&launcherAnchor==fourUpdates,
            "late completion and retired link preserve other warnings");
        PortableResult(false,1,noticeRevision);
        InvokeControl((Button)slot.Content);
        ExpectPlay(launcherAnchor==fourHelp&&slot.Content==null,"unavailable library choice reveals build guidance");
        fourLibrary=Put(globalBody,Btn("Use my library",null,delegate{}));
        PortableResult(true,2,noticeRevision);
        ExpectPlay(AutomationProperties.GetName((Button)slot.Content)=="Check library and build","Home Menu failure offers the same checks");
        InvokeControl((Button)slot.Content);
        ExpectPlay(launcherAnchor==fourLibrary&&slot.Content==null&&!fourPicking,"failure reveals library options without launching");
        PortableResult(true,0,noticeRevision);
        ExpectPlay(Get<TextBlock>("notice").Text.Contains("launch sent")&&
            AutomationProperties.GetName((Button)slot.Content)=="Renderer report","success reports handoff only");
        InvokeControl((Button)slot.Content);
        ExpectPlay(launcherAnchor==fourReading&&slot.Content==null,"launch handoff reaches report");
        PortableResult(false,0,noticeRevision,"Lichii opened with games visible.");
        ExpectPlay(Get<TextBlock>("notice").Text.Contains("games visible")&&
            AutomationProperties.GetName((Button)slot.Content)=="Renderer report","confirmed game list links to output evidence");
        PortableResult(false,1,noticeRevision,"Lichii found games.");
        ExpectPlay(!Get<TextBlock>("notice").Text.Contains("found games"),"a failed launch cannot reuse a library result");
        PortableResult(false,-1,noticeRevision);
        ExpectPlay(Get<TextBlock>("notice").Text.Contains("unconfirmed"),"slow launch is not a failure");
        previewPortable=false;
        InvokeControl((Button)slot.Content);
        ExpectPlay(slot.Content==null&&Get<TextBlock>("notice").Text.Contains("unavailable")&&!fourOpening&&!fourRepairing,
            "withdrawn package cannot dispatch");
        Notify("");
        Console.WriteLine("PASS portable launch result links, compact layout, stale completion, recovery, timeout and withdrawal");
    }
    BuildActions fixtureActions;
    void ExerciseLibraryChoice(){
        var previousGPU=Hardware.Current;
        try{
            previewPortable=true;page=1;globalBody.Children.Clear();
            var panel=Put(globalBody,Stack());
            Gap(panel,820);
            fourRefresh=Btn("Check files",null,delegate{});
            fourRepair=Btn("Repair copies",null,delegate{});
            string root=Directory.CreateDirectory(Path.Combine(Home,"library-choice")).FullName;
            string pack=Path.Combine(root,"fixture.zip");
            var current=new RendererFG.CurrentFour(root,pack,"Build fixture",new string('a',64),
                new string('b',64),new string('c',64),new Dictionary<string,string>());
            var choices=new List<bool>();
            LibraryChoice(panel,current,choices.Add);
            ExpectPlay(fourLibrary==null&&!currentLibrary,"no alternative without an available package");
            File.WriteAllText(pack,"fixture");
            LibraryChoice(panel,current,choices.Add);
            UpdateFourActions();LayoutForPlay(940,560);
            var use=fourLibrary;
            ExpectPlay(use!=null&&use.IsEnabled&&AutomationProperties.GetName(use)=="Use my library · Build fixture",
                "missing games have an explicit library action");
            ShowFourLibraryOptions();
            ExpectPlay(launcherAnchor==use,"library settings reveal the actual choice");
            fourChecking=true;UpdateFourActions();
            ExpectPlay(!use.IsEnabled,"cannot switch profiles during package checks");
            fourChecking=false;UpdateFourActions();
            InvokeControl(use);
            ExpectPlay(choices.SequenceEqual(new[]{true})&&!current.Selected(),"selection forwarded to injected callback only");
            current.Select(true,delegate{});
            LibraryChoice(panel,current,choices.Add);
            var separate=fourLibrary;
            Gap(panel,850);
            LayoutForPlay(940,560);
            ShowFourLibraryOptions();
            ExpectPlay(launcherAnchor==separate,"selected library stays accessible on long launcher pages");
            InvokeControl(use);
            ExpectPlay(currentLibrary&&choices.Count==1&&separate!=use&&
                AutomationProperties.GetName(separate)=="Use separate library","replaced controls cannot reselect");
            Hardware.Current=Hardware.Classify("NVIDIA GeForce RTX 5060");
            UpdateFourActions();InvokeControl(separate);
            ExpectPlay(choices.SequenceEqual(new[]{true,false})&&current.Selected(),"return route after GPU change");
            previewPortable=false;InvokeControl(separate);
            previewPortable=true;globalBody.Children.Clear();InvokeControl(separate);
            ExpectPlay(choices.Count==2&&!checkingLaunch&&!readingApps&&!fourOpening&&lastLaunch==default(DateTime),
                "withdrawn and detached profile controls cannot dispatch");
            Hardware.Current=Hardware.Classify("NVIDIA GeForce RTX 3080");
            var ports=Path.Combine(root,"ports");
            var plan=new RendererFG.PortPlan(current,ports,RendererFG.FourFiles());
            var region=Put(globalBody,Stack());
            VersionChoice(region,plan,choices.Add);
            UpdateFourActions();
            ExpectPlay(fourVersion==null&&fourImport.IsEnabled,"local import for supported adapter");
            fourPicking=true;UpdateFourActions();
            ExpectPlay(!fourImport.IsEnabled,"refresh while file picker is open");
            EndEditionPicker(fourImport);
            ExpectPlay(!fourPicking&&fourImport.IsEnabled,"valid file choice survives dashboard refresh");
            fourPicking=true;fourChecking=true;EndEditionPicker(fourImport);
            ExpectPlay(!fourImport.IsEnabled,"new work still prevents import");
            fourChecking=false;UpdateFourActions();
            currentLibrary=true;fourSetup=Txt("fixture");
            ShowPortableSection(LaunchPadApps.PortableUpdates);
            ExpectPlay(launcherAnchor==fourImport,"updates opens current edition controls");
            File.WriteAllText(Path.Combine(root,"FrameDeck.baseline"),"FrameDeck Lichii 4x\nKeep bundled edition\n1\n",System.Text.Encoding.ASCII);
            plan=new RendererFG.PortPlan(current,ports,RendererFG.FourFiles());
            VersionChoice(region,plan,choices.Add);
            var rollback=fourVersion;
            fourChecking=true;UpdateFourActions();
            rollback.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,rollback));
            ExpectPlay(!rollback.IsEnabled&&!fourImport.IsEnabled&&choices.Count==2,"update guarded during check");
            fourChecking=false;UpdateFourActions();InvokeControl(rollback);
            ExpectPlay(choices.Count==3&&!choices.Last()&&AutomationProperties.GetName(rollback)=="Resume upgrades","resume after receiving an update");
            VersionChoice(region,plan,choices.Add);
            InvokeControl(rollback);
            Hardware.Current=Hardware.Classify("NVIDIA GeForce RTX 5060");UpdateFourActions();
            ExpectPlay(!fourImport.IsEnabled&&choices.Count==3,"stale and incompatible update actions");
            globalBody.Children.Clear();InvokeControl(fourVersion);
            ExpectPlay(choices.Count==3,"detached upgrade control");
            Console.WriteLine("PASS offscreen Lichii reviewed update, pin and resume, adapter changes, busy and detached controls");
            Console.WriteLine("PASS isolated Lichii library choice, launchers anchor, return route and stale controls");
        }finally{Hardware.Current=previousGPU;}
    }
    void ExerciseBuildFlow(Action retainFixture){
        string root=Path.Combine(Home,"sw"),cache=root+".recovery";
        var hashes=RendererFG.FourFiles();
        foreach(string dir in new[]{root,cache}){
            foreach(string sub in new[]{@"user\config",@"user\streamline","pacing"})Directory.CreateDirectory(Path.Combine(dir,sub));
            foreach(string name in hashes.Keys)File.WriteAllText(Path.Combine(dir,name),"fixture "+name);
        }
        foreach(string name in hashes.Keys.ToArray())hashes[name]=RuntimeSet.Hash(Path.Combine(root,name));
        string prefsFile=Path.Combine(root,@"user\config\qt-config.ini");
        File.WriteAllText(prefsFile,"unchanged");File.WriteAllText(Path.Combine(root,"RTX40MFG-UI.ini"),"unchanged");
        string local=Path.Combine(Directory.CreateDirectory(root+".update").FullName,"lichii.exe");
        File.WriteAllText(local,"second build");
        string from=hashes["lichii.exe"],to=RuntimeSet.Hash(local);
        var catalog=RendererFG.FourReleases.Frontends(hashes,to);
        string original=from.Substring(0,8),target=to.Substring(0,8);
        Func<string,bool> matches=id=>RuntimeSet.Hash(Path.Combine(root,"lichii.exe"))==id&&
            RuntimeSet.Hash(Path.Combine(cache,"lichii.exe"))==id&&File.ReadAllText(prefsFile)=="unchanged";
        int confirms=0,checks=0,applies=0;
        var previewTime=System.Diagnostics.Stopwatch.StartNew();
        long inspectAt=-1,applyAt=-1,applyEnd=-1;
        int checkpoints=0;
        bool accept=false,locked=false,change=false;
        var ui=Dispatcher.CurrentDispatcher;
        fixtureActions=new BuildActions{
            Active=()=>true,Options=()=>RendererFG.FourBuild.Options(root,catalog),
            Inspect=(path,choice,token)=>{
                ExpectPlay(!ui.CheckAccess(),"inspect off UI");checks++;
                System.Threading.Interlocked.Exchange(ref inspectAt,previewTime.ElapsedMilliseconds);
                System.Threading.Interlocked.Exchange(ref applyAt,-1);
                System.Threading.Interlocked.Exchange(ref applyEnd,-1);
                System.Threading.Interlocked.Exchange(ref checkpoints,0);
                return choice==null?RendererFG.FourBuild.Inspect(root,catalog,path,null,token.ThrowIfCancellationRequested):
                    choice.Recheck(root,catalog,token.ThrowIfCancellationRequested);
            },
            Confirm=plan=>{
                ExpectPlay(ui.CheckAccess()&&fourPicking,"confirm on dispatcher");
                confirms++;
                if(change)File.WriteAllText(local,"changed while confirming");
                return accept;
            },
            Apply=(plan,gpu,token)=>{
                ExpectPlay(!ui.CheckAccess(),"apply off UI");applies++;
                System.Threading.Interlocked.Exchange(ref applyAt,previewTime.ElapsedMilliseconds);
                try{
                    if(locked)throw new IOException("Emulator busy");
                    return plan.Apply(root,catalog,delegate{
                        token.ThrowIfCancellationRequested();
                        System.Threading.Interlocked.Increment(ref checkpoints);
                    },token);
                }finally{System.Threading.Interlocked.Exchange(ref applyEnd,previewTime.ElapsedMilliseconds);}
            }
        };
        var prior=System.Threading.SynchronizationContext.Current;
        System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(ui));
        Action<int> pump=milliseconds=>{
            var deadline=System.Diagnostics.Stopwatch.StartNew();
            while(fourChecking&&deadline.ElapsedMilliseconds<milliseconds){
                ui.Invoke(new Action(()=>{}),DispatcherPriority.ApplicationIdle);
                System.Threading.Thread.Sleep(2);
            }
        };
        // A failed assertion must not race a file still owned by our worker.
        // Keep its test directory on an unresolved exit and preserve the failure.
        Action drain=delegate{
            if(!fourChecking)return;
            page=PlayPage;
            CancelFourRepair();
            try{pump(30000);}
            finally{
                if(fourChecking||fourStop!=null){
                    retainFixture();
                    Console.Error.WriteLine("Preview worker unresolved. Preserved isolated test directory.");
                }
            }
        };
        try{
            page=1;globalBody.Children.Clear();previewPortable=true;
            PortablePanel();LayoutForPlay(940,560);
            ExpectPlay(fourBuildPicker.AllowDrop&&!fourRecover.AllowDrop&&AutomationProperties.GetHelpText(fourBuildPicker).Contains("confirmation"),
                "explicit archive drop target for checks only");
            RendererFG.FourBuild.Discover(root,catalog,from,offer=>ShowFourBuilds(new[]{offer}));
            UpdateFourActions();
            Func<Button> action=()=>fourBuilds.Children.OfType<Button>().Single();
            Func<string> label=()=>AutomationProperties.GetName(action());
            Action wait=delegate{
                long waitingAt=previewTime.ElapsedMilliseconds;
                pump(8000);
                long returnedAt=previewTime.ElapsedMilliseconds;
                long inspected=System.Threading.Interlocked.Read(ref inspectAt);
                long started=System.Threading.Interlocked.Read(ref applyAt);
                long ended=System.Threading.Interlocked.Read(ref applyEnd);
                Console.WriteLine("TIMING preview check="+checks+" waitMs="+(returnedAt-waitingAt)+
                    " inspectToApplyMs="+(started<0?-1:started-inspected)+
                    " applyMs="+(started<0?-1:(ended<0?returnedAt:ended)-started)+
                    " returnToUiMs="+(ended<0?-1:returnedAt-ended)+
                    " checkpoints="+System.Threading.Interlocked.CompareExchange(ref checkpoints,0,0));
                ExpectPlay(!fourChecking&&!fourPicking&&!fourRepairing&&fourStop==null,
                    "bounded preview completion, checks="+checks+" confirmations="+confirms+" applies="+applies+" applying="+fourRepairing);
            };
            var stale=action();
            InvokeControl(stale);
            ExpectPlay(fourChecking&&!fourBuilds.IsEnabled&&!fourBuildPicker.IsEnabled,"no overlapping changes");
            wait();
            ExpectPlay(confirms==1&&checks==1&&applies==0&&matches(from)&&label().Contains(target)&&
                fourUpdateStatus.Text.Contains("cancelled"),"decline preserves offer, checks="+checks+" confirms="+confirms+" status="+fourUpdateStatus.Text);
            InvokeControl(stale);
            ExpectPlay(!fourChecking&&checks==1,"detached button inert");
            locked=accept=true;InvokeControl(action());wait();
            ExpectPlay(confirms==2&&applies==1&&matches(from)&&label().Contains("Retry check")&&
                fourUpdateStatus.Text.Contains("busy"),"idle failure offers another check");
            locked=false;change=true;InvokeControl(action());wait();
            ExpectPlay(confirms==3&&applies==2&&matches(from)&&label().Contains("Retry check"),"drift after confirmation stops switch");
            change=false;File.WriteAllText(local,"second build");
            InvokeControl(action());wait();
            ExpectPlay(confirms==4&&applies==3&&checks==4&&matches(to)&&label().Contains("Switch back to "+original)&&
                fourUpdateStatus.Text.Contains(target),"confirmed retry and contextual undo");
            File.Delete(local);
            InvokeControl(action());wait();
            ExpectPlay(confirms==5&&applies==4&&checks==5&&matches(from)&&label().Contains("Switch back to "+target),
                "reverse switch without original update");
            ReviewFourBuild(Path.Combine(root,"lichii.exe"),null);wait();
            ExpectPlay(confirms==5&&applies==4&&matches(from)&&fourUpdateStatus.Text.Contains("No update needed"),
                "manual current file is a no-op");
            var data=new DataObject();
            string zipFile=Path.Combine(Home,"portable.ZIP");
            foreach(string path in new[]{zipFile,Path.Combine(root,"lichii.exe")}){
                data.SetData(DataFormats.FileDrop,new[]{path},false);
                ExpectPlay(DroppedPortableFile(data,true)==path&&DroppedPortableFile(data)==null,"build never goes to Play");
            }
            foreach(var rejected in new[]{new[]{local,zipFile},new[]{@"C:\Fixture\game.nro"},new[]{@"C:\Fixture\unrelated.exe"},new[]{@"\\host\share\archive.zip"}}){
                data.SetData(DataFormats.FileDrop,rejected,false);
                ExpectPlay(DroppedPortableFile(data,true)==null,"build drop rejects game and unrelated paths");
            }
            BenchTests.PackFrontend(zipFile,"second build","Lichii/lichii.exe");
            data.SetData(DataFormats.FileDrop,new[]{zipFile},false);
            accept=false;
            ReviewFourBuild(DroppedPortableFile(data,true),null);wait();
            ExpectPlay(confirms==6&&applies==4&&matches(from)&&fourUpdateStatus.Text.Contains("cancelled"),
                "dropped ZIP still needs confirmation");
            InvokeControl(action());page=PlayPage;wait();
            ExpectPlay(confirms==6&&applies==4&&matches(from),"leave before callback suppresses confirmation");
            page=1;ReviewFourBuild(zipFile,null);
            ExpectPlay(fourChecking&&fourStop!=null,"pending isolated preview before teardown");
            drain();
            ExpectPlay(!fourChecking&&fourStop==null&&!fourRepairing&&confirms==6&&applies==4&&matches(from),
                "teardown releases worker before removing fixture");
            Console.WriteLine("PASS cancel and drain outstanding preview before isolated directory cleanup");
        }finally{
            try{drain();}
            finally{
                fixtureActions=null;
                System.Threading.SynchronizationContext.SetSynchronizationContext(prior);
            }
        }
        Console.WriteLine("PASS portable build UI through isolated files, cancel, detached action, busy retry, drift, switch, undo, no-op and navigation");
    }
    void SessionReviewFixture(){
        var hardware=Hardware.Current;
        try{
            Hardware.Current=Hardware.Classify("NVIDIA GeForce RTX 3080");
            var game=ExampleTitle(23);
            game.HasEncore=true;
            var sample=PerformanceJournalTests.Fixture(PlayShelf.Key(game),1,0,221);
            sample.Build=game.Install.Key;
            var saved=new PerformanceJournal();
            ExpectPlay(saved.Add(sample,sample.Point.At),"review sample");
            var run=saved.Runs.Single();
            Func<SessionReview> review=()=>SessionReview.For(run,game);
            ExpectPlay(review().Tab==1&&review().Detail.Contains("sample coverage"),"matched session opens timing coverage");
            var reloaded=PerformanceRun.Parse(run.Row());
            var current=SessionReview.For(reloaded,game);
            ExpectPlay(current.Tab==SetupTab&&current.Detail.Contains("unknown"),"unknown scope reviews only current settings");
            for(int index=1;index<=2;index++){
                var next=PerformanceJournalTests.Fixture(PlayShelf.Key(game),1,index,221);
                next.Build=game.Install.Key;
                ExpectPlay(saved.Add(next,next.Point.At),"add matching window");
            }
            ExpectPlay(review().Tab==1&&review().Detail.Contains("timing log"),"full window review");
            game.SavedChoice=ScalingChoice.Paused;
            ExpectPlay(review().Tab==SetupTab&&review().Label=="Review choice","keep manual pause");
            game.SavedChoice=ScalingChoice.PathChanged;
            ExpectPlay(review().Label=="Review path","saved renderer moved");
            game.SavedChoice=ScalingChoice.Auto;
            game.FGState=FgSetting.Conflict;
            ExpectPlay(review().Tab==SetupTab&&review().Detail.Contains("generator"),"do not offer timing for a conflicting setup");
            game.FGState=FgSetting.Unchecked;
            game.ProfileDeferred=true;
            ExpectPlay(review().Detail.Contains("deferred"),"deferred changes stay visible");
            game.ProfileDeferred=false;
            game.OtherGenerator=true;
            ExpectPlay(review().Tab==SetupTab,"conflicting generator cannot route to timing");
            game.OtherGenerator=false;
            game.Install.Build="new";
            ExpectPlay(review().Detail.Contains("Different build")&&review().Tab==SetupTab,"after update never reuse the timing route");
            game.Install.Build="1";
            game.Ambiguous=true;
            ExpectPlay(review().Label==null,"unresolved install stays held");
            game.Ambiguous=false;
            run.Mixed=true;
            ExpectPlay(review().Tab==SetupTab,"mixed run cannot guide tuning");
            run.Counter=true;
            ExpectPlay(review()==null,"do not send a renderer counter to Encore");
        }finally{Hardware.Current=hardware;}
        Console.WriteLine("PASS Session reviews distinguish matched, older and unknown builds, conflicts, holds and timing sources");
    }
    void SessionLinkFixture(){
        SessionReviewFixture();
        var game=games[0];var key=PlayShelf.Key(game);
        var sample=PerformanceJournalTests.Fixture(key,0,0,212);
        ExpectPlay(SessionsFor(game)==null&&journal.Add(sample,sample.Point.At),"no empty history link");
        var link=SessionsFor(game);
        ExpectPlay(link!=null&&link.Count==1&&link.Valid(this),"specific saved session");
        var build=game.Install.Build;game.Install.Build="replaced";
        ExpectPlay(!link.Valid(this),"link held after build replacement");
        game.Install.Build=build;
        var duplicate=ExampleTitle(1);
        games.Add(duplicate);
        ExpectPlay(!link.Valid(this)&&SessionsFor(game)==null,"duplicate history held");
        games.Remove(duplicate);
        game.Incomplete=true;
        ExpectPlay(!link.Valid(this),"partial installation held");
        game.Incomplete=false;
        var competitor=ExampleTitle(998);
        games.Add(competitor);
        ExpectPlay(link.Valid(this),"same file name in a different install is independent");
        competitor.Exe=game.Exe.ToUpperInvariant();
        ExpectPlay(!link.Valid(this)&&SessionsFor(game)==null,"shared renderer blocks both session entry points");
        competitor.Scaling=new ScalingLink{File=competitor.Root+@"\Other.exe"};
        ExpectPlay(PlaySession.Exact(games,game.Exe)==null,"alternate renderer cannot hide an executable collision");
        competitor.Scaling=null;
        games.Remove(competitor);
        game.Scaling=new ScalingLink{File=game.Root+@"\NewRenderer.exe"};
        ExpectPlay(!link.Valid(this),"unchanged primary executable cannot hide a changed renderer");
        game.Scaling=null;
        string before=game.Install.FileName;
        game.Install.FileName="changed.acf";
        ExpectPlay(!link.Valid(this),"same key and build with changed store registration");
        game.Install.FileName=before;
        var reported=ExampleTitle(23);
        reported.Install.Launcher=new LauncherEntry{Store="Epic",Root=reported.Root,Id="test",ConflictingStores=new[]{"GOG"}};
        ExpectPlay(!CanOpenSessionSetup(new[]{reported},reported,PlayShelf.Key(reported),reported.Install.Key)&&
            !PlaySession.Observable(reported),"store conflict blocks setup and observation even before a discovery snapshot");
        page=0;filling=true;
        try{list.ItemsSource=games;list.SelectedItem=game;}finally{filling=false;}
        heroSlot=Put(body,Stack());
        var pane=Put(heroSlot,new WrapPanel());
        AddSessionLink(pane,game);
        var first=ActionsIn(pane).Single();
        heroSlot.Children.Clear();
        InvokeControl(first);
        ExpectPlay(!resultsOpen,"detached history entry");
        pane=Put(heroSlot,new WrapPanel());
        AddSessionLink(pane,game);
        var button=ActionsIn(pane).Single();
        ExpectPlay(AutomationProperties.GetName(button)=="Sessions for "+game.CardName,"history accessible label");
        InvokeControl(button);LayoutForPlay(940,560);
        ExpectPlay(resultsOpen&&resultGame==key&&HomeControl("Game setup").IsEnabled&&HomeControl("All games").IsEnabled,
            "from library to filtered history with matching setup");
        var reviewButton=HomeControl("Current setup for "+game.Name);
        ExpectPlay(reviewButton!=null&&reviewButton.IsEnabled&&reviewButton.Focusable&&
            AutomationProperties.GetHelpText(reviewButton).Contains("Different build"),"compact review explains the build difference");
        game.Install.Build="late change";
        InvokeControl(reviewButton);
        ExpectPlay(resultsOpen&&resultGame==key,"changed install vetoes review");
        game.Install.Build=build;
        games.Add(duplicate);
        InvokeControl(reviewButton);
        ExpectPlay(resultsOpen&&resultGame==key,"duplicate vetoes review");
        games.Remove(duplicate);
        LaunchCheck hold=new LaunchCheck(page,null);
        launchCheck=hold;InvokeControl(reviewButton);launchCheck=null;
        ExpectPlay(resultsOpen&&resultGame==key,"launch check vetoes review");
        var stale=HomeControl("All games");
        InvokeControl(HomeControl("Play"));
        InvokeControl(stale);
        InvokeControl(reviewButton);
        ExpectPlay(!resultsOpen,"retired history header cannot reopen Sessions");
        OpenResults(key);LayoutForPlay(1240,804);
        var oldSetup=HomeControl("Game setup");
        var oldReview=HomeControl("Current setup for "+game.Name);
        var oldVisit=HomeControl("Show in Play");
        string exe=game.Exe;
        game.Exe=game.Root+@"\Replacement.exe";
        InvokeControl(oldSetup);InvokeControl(oldReview);InvokeControl(oldVisit);
        ExpectPlay(resultsOpen&&page==PlayPage&&!link.Valid(this),"late executable replacement holds all navigation");
        refreshHome();LayoutForPlay(940,560);
        ExpectPlay(!oldSetup.IsEnabled&&oldVisit.Visibility!=Visibility.Visible&&
            HomeControl("Current setup for "+game.Name)==null&&ContainsCopy(globalBody,"reopen Sessions"),
            "an executable change invalidates visible actions without a journal edit");
        ExpectPlay(oldSetup==HomeControl("Game setup"),"compact resize retains Sessions and its registration snapshot");
        game.Exe=exe;
        games.Add(competitor);
        refreshHome();LayoutForPlay(940,560);
        ExpectPlay(!oldSetup.IsEnabled&&ContainsCopy(globalBody,"Multiple games claim this executable")&&
            AutomationProperties.GetHelpText(oldSetup).Contains("F5")&&ContainsCopy(globalBody,"1 launch"),
            "shared executable keeps the historical card and explains how to resolve ownership");
        Notify("");
        RenderCheck(view,Environment.GetEnvironmentVariable("FRAMEDECK_PREVIEWS"),"Sessions-Shared-150",940,560,1.5);
        games.Remove(competitor);
        game.Install.FileName="another.acf";
        refreshHome();
        ExpectPlay(!oldSetup.IsEnabled&&ContainsCopy(globalBody,"Store registration changed"),
            "a reassigned manifest under the same key holds the old session");
        game.Install.FileName=before;
        refreshHome();LayoutForPlay(1240,804);
        ExpectPlay(oldSetup.IsEnabled&&oldVisit.Visibility==Visibility.Visible&&link.Valid(this),"matching snapshot restores navigation");
        InvokeControl(oldReview);
        ExpectPlay(resultsOpen&&page==PlayPage,"retired action stays detached after recovery");
        Console.WriteLine("PASS Sessions recheck renderer and store ownership with unchanged history and hold shared executables");
        game.Exe=game.Root+@"\Reassigned.exe";
        PlayHome();LayoutForPlay(940,560);
        ExpectPlay(!HomeControl("Game setup").IsEnabled&&ContainsCopy(globalBody,"reopen Sessions")&&
            HomeControl("Current setup for "+game.Name)==null,"redrawing Sessions cannot adopt an unreviewed executable");
        game.Exe=exe;
        refreshHome();LayoutForPlay(1240,804);
        var valid=HomeControl("Current setup for "+game.Name);
        InvokeControl(valid);
        ExpectPlay(!resultsOpen&&page==0&&Selected==game&&profile==game&&section==SetupTab,"session opens exact current game");
        var back=historyVisit.Back;
        var counts=fullPlayBuilds;
        ExpectPlay(back!=null&&back.Focusable&&AutomationProperties.GetName(back)=="Return to run"&&
            AutomationProperties.GetHelpText(back).Contains("filters"),"history return keyboard and assistive copy");
        Section(SetupTab);
        InvokeControl(back);
        ExpectPlay(page==0&&!resultsOpen&&historyVisit.Back!=back,"retired return cannot replace the new route");
        InvokeControl(historyVisit.Back);LayoutForPlay(940,560);
        ExpectPlay(resultsOpen&&resultGame==key&&historyVisit==null&&historyLanding==null&&fullPlayBuilds==counts,
            "direct return to the filtered history never builds the intermediate Play grid");
        InvokeControl(HomeControl("Game setup"));LayoutForPlay(940,560);
        var invalid=historyVisit.Back;
        game.Exe=game.Root+@"\Reassigned.exe";
        InvokeControl(invalid);game.Exe=exe;
        ExpectPlay(page==0&&historyVisit==null&&!resultsOpen,"late renderer replacement refuses a history return");
        InvokeControl(invalid);
        ExpectPlay(!resultsOpen,"retired return cannot rebind to a restored executable");
        OpenResults(key);LayoutForPlay(940,560);
        var erased=HomeControl("Current setup for "+game.Name);
        var erasedHeader=HomeControl("Game setup");
        journal.Clear();
        InvokeControl(erased);InvokeControl(erasedHeader);
        ExpectPlay(resultsOpen&&resultGame==key&&!link.Valid(this),"erased history retires attached setup controls");
        InvokeControl(HomeControl("Play"));
        ExpectPlay(!link.Valid(this),"history link retired on erase");
        Console.WriteLine("PASS Compact and normal session review links recheck edits, duplicates, launch, attachment and erasure");
        Console.WriteLine("PASS Installation-bound Sessions entry, history erasure, compact return and retired actions");
    }
    void ExerciseRescan(){
        var primary=ExampleTitle(1);var other=ExampleTitle(2);other.Name=primary.Name;
        games=new List<Game>{primary,other,ExampleTitle(3)};
        page=0;selectedStore="Steam";filter=StoreFilter;
        filling=true;
        try{search.Text="Example 1";}finally{filling=false;}
        ApplyFilter(false);
        // The partial hit also contains 1 in the synthetic Steam ID.
        ExpectPlay(list.Items.Count==3&&list.Items[0]==primary&&list.Items[1]==other,"same-store exact titles before partial result");
        filling=true;list.SelectedItem=other;filling=false;
        section=SetupTab;profile=other;
        var update=ExampleTitle(1);update.Install.Build="2";
        games=UpdatedInventory(games,update);
        ExpectPlay(games[0]==update&&games[1]==other&&!ApplyFilter(true)&&Selected==other&&
            LibraryFocusIndex()==1&&section==SetupTab&&other.InstallationTag.StartsWith("#2"),"stable selection on neighboring repair");
        var updated=ExampleTitle(2);updated.Name=primary.Name;updated.Install.Build="2";
        games=UpdatedInventory(games,updated);
        ExpectPlay(ApplyFilter(true)&&Selected==updated&&section==SetupTab&&search.Text=="Example 1"&&
            filter==StoreFilter&&selectedStore=="Steam","refresh the same installation on new build");
        preferred=Selected;preferredSetup=true;profile=null;
        filling=true;list.ItemsSource=null;filling=false;section=0;
        var second=ExampleTitle(2);second.Name=primary.Name;
        games=new List<Game>{primary,second};
        ExpectPlay(ApplyFilter(false)&&Selected==second&&section==SetupTab&&preferred==null&&LibraryFocusIndex()==1,
            "full rescan preserves exact copy, setup and keyboard focus");
        var ambiguous=ExampleTitle(2);ambiguous.Name=primary.Name;
        games=new List<Game>{primary,ambiguous,updated};
        ExpectPlay(ApplyFilter(true)&&Selected==null&&awaitingSelection&&section==0,"ambiguous replacement does not activate a sibling");
        games=new List<Game>();ApplyFilter(true);
        ExpectPlay(awaitingSelection&&list.Items.Count==0,"keep the hold through an empty or failed scan");
        games=new List<Game>{primary};
        ApplyFilter(true);
        ExpectPlay(Selected==null&&awaitingSelection,"another idle update cannot select on the user's behalf");
        preferred=other;preferredSetup=true;games=new List<Game>{primary};
        ApplyFilter(false);
        ExpectPlay(Selected==null&&awaitingSelection,"removed copy does not select the namesake");
        var flagged=ExampleTitle(2);flagged.Name=primary.Name;flagged.Ambiguous=true;
        ExpectPlay(RescannedSelection(new List<Game>{flagged},other)==null,"single visible conflict cannot restore");
        var hidden=ExampleTitle(2);hidden.Name="Different title";hidden.Root=@"D:\Fixture\Duplicate";hidden.Deferred=true;
        preferred=other;games=new List<Game>{primary,second,hidden};ApplyFilter(false);
        ExpectPlay(!list.Items.Contains(hidden)&&Selected==null&&awaitingSelection,"check uniqueness outside the active store filter");
        var wrongStore=ExampleTitle(2);wrongStore.Name=other.Name;
        wrongStore.Install.Launcher=new LauncherEntry{Root=wrongStore.Root,Store="Epic"};
        ExpectPlay(RescannedSelection(new List<Game>{wrongStore},other)==null,"do not cross stores");
        var reused=ExampleTitle(2);reused.Name=wrongStore.Name;
        wrongStore.Install.Launcher.Id="first";
        reused.Install.Launcher=new LauncherEntry{Root=wrongStore.Root,Store="Epic",Id="second"};
        ExpectPlay(RescannedSelection(new List<Game>{reused},wrongStore)==null,"a different product reused this store folder");
        reused.Install.Launcher.Id="first";
        ExpectPlay(RescannedSelection(new List<Game>{reused},wrongStore)==reused,"same launcher product in the same folder");
        reused.Install.Launcher.Id=wrongStore.Install.Launcher.Id=null;
        reused.Install.Launcher.Store=wrongStore.Install.Launcher.Store="Shortcut";
        reused.Install.Launcher.Exe="replacement.exe";
        ExpectPlay(RescannedSelection(new List<Game>{reused},wrongStore)==null,"synthetic shortcut ID cannot conceal a new EXE");
        reused.Install.Launcher.Exe=null;reused.Name="Changed";
        ExpectPlay(RescannedSelection(new List<Game>{reused},wrongStore)==null,"synthetic shortcut cannot conceal a new title");
        var local=ExampleTitle(2);local.AppId=null;local.Install=null;
        var alt=ExampleTitle(2);alt.AppId=null;alt.Install=null;alt.Exe+=".other";
        ExpectPlay(RescannedSelection(new List<Game>{alt},local)==null,"local executables stay distinct");
        var fresh=UpdatedInventory(new List<Game>{primary,local,other},wrongStore);
        ExpectPlay(fresh.SequenceEqual(new[]{primary,wrongStore,other})&&
            UpdatedInventory(fresh,ExampleTitle(4)).Count==4,"replace only the matching local placeholder and append a new install");
        var protectedRows=new List<Game>{new Game{Root=other.Root,Desktop=true},new Game{Root=other.Root,ListedManaged=true},
            new Game{Root=other.Root,Blocked=true},new Game{Root=other.Root,Ambiguous=true},new Game{Root=other.Root,External="LSFG"}};
        var retained=UpdatedInventory(protectedRows,wrongStore);
        ExpectPlay(protectedRows.All(g=>retained.Contains(g)),"keep protected, managed, desktop, ambiguous and external entries");
        var moved=ExampleTitle(2);moved.Root=moved.Install.Root=@"D:\OtherLibrary";
        var duplicates=UpdatedInventory(new List<Game>{other,moved},updated);
        ExpectPlay(duplicates.SequenceEqual(new[]{updated,moved})&&updated.Ambiguous&&moved.Ambiguous,
            "preserve a separate installation with a conflicting ID and mark both");
        ExpectPlay(lastLaunch==default(DateTime)&&!checkingLaunch&&!readingApps,"no handoff or discovery");
        Console.WriteLine("PASS library selection, store and search across watch updates, full rescan, ambiguity, removal and same-title installs");
    }
    void ExerciseEarlyFinder(){
        games=Enumerable.Range(1,150).Select(ExampleTitle).ToList();
        games[148].Name=games[149].Name="Zelda Fixture";
        var before=listings;
        previewPortable=true;
        QuickFind();
        var bar=FinderControl<TextBox>(finder);
        var rows=FinderControl<ListBox>(finder);
        Func<string[]> labels=()=>rows.Items.Cast<ListBoxItem>().Select(AutomationProperties.GetName).ToArray();
        var initial=labels();
        ExpectPlay(initial.Length==FinderLimit&&listings==before&&indexed!=games&&finderTools==null,"no full scan index on open");
        LayoutForPlay(940,560);
        var last=(ListBoxItem)rows.Items[FinderLimit-1];
        var first=(ListBoxItem)rows.Items[0];
        var row=(FinderContent)first.Content;
        ExpectPlay(row.Child!=null&&((FinderContent)last.Content).Child==null&&
            AutomationProperties.GetName(last)==initial.Last()&&last.Tag is Action,"offscreen results keep names and actions before layout");
        var original=row.Child;
        MoveFinder(rows,System.Windows.Input.Key.Down);
        ExpectPlay(rows.SelectedIndex==0,"first arrow starts at the top");
        ExpectPlay(!MoveFinder(rows,System.Windows.Input.Key.PageDown,false)&&
            !MoveFinder(rows,System.Windows.Input.Key.Down,false)&&rows.SelectedItem==first,"leave navigation inside the focused list to WPF");
        MoveFinder(rows,System.Windows.Input.Key.PageDown);
        ExpectPlay(rows.SelectedIndex==(int)(rows.Height/39),"page follows the visible result count");
        for(int n=0;n<FinderLimit;n++)MoveFinder(rows,System.Windows.Input.Key.PageDown);
        LayoutForPlay(940,560);
        ExpectPlay(rows.SelectedItem==last&&((FinderContent)last.Content).Child!=null,"last result renders when paged into view");
        for(int n=0;n<FinderLimit;n++)MoveFinder(rows,System.Windows.Input.Key.PageUp);
        LayoutForPlay(940,560);
        ExpectPlay(rows.SelectedItem==first&&row.Child==original,"returning to the first result reuses its visual");
        bar.Text="Lichii updates";
        ExpectPlay(rows.Items.Count==1&&finderTools==null&&listings==before,"exact portable shortcut leaves index pending");
        bar.Text="impossible-missing-result-99999";
        ExpectPlay(MoveFinder(rows,System.Windows.Input.Key.PageDown)&&rows.SelectedItem==null,"empty results have no selection");
        Console.WriteLine("PASS Quick Find accessible offscreen results, page navigation, lazy rendering, empty list and return");
        bar.Text="Zelda Fixture";
        ExpectPlay(rows.SelectedItem==null&&labels()[0].Contains("#1")&&labels()[1].Contains("#2"),"both late duplicate titles participate");
        bar.Text="Zelda Fixture #2";
        var second=(ListBoxItem)rows.SelectedItem;
        ExpectPlay(second!=null&&AutomationProperties.GetName(second).Contains("#2"),"exact late installation");
        bar.Clear();
        ExpectPlay(initial.SequenceEqual(labels())&&rows.SelectedItem==null&&indexed!=games,"reset after expansion retains original order");
        CloseFind();
        Reindex();QuickFind();
        bar=FinderControl<TextBox>(finder);rows=FinderControl<ListBox>(finder);
        ExpectPlay(initial.SequenceEqual(labels()),"pre-index and post-index choices agree");
        bar.Text="Zelda Fixture #2";
        ExpectPlay(AutomationProperties.GetName((ListBoxItem)rows.SelectedItem)==AutomationProperties.GetName(second),"same late result with Library open");
        CloseFind();
        Console.WriteLine("PASS pre-Library Quick Find defers the index, preserves ordering and includes late duplicate installs after search");
    }
    void ExerciseFinderCache(){
        var mixed=Enumerable.Range(0,200).Select(i=>Tuple.Create(
            new SearchKey((i%2==0?"Browse ":"")+"Example 1"+i,null,i==192?"Example 1":null),(Action)(()=>{}))).ToList();
        var terms=new Terms("Example 1");
        var reference=mixed.Where(t=>t.Item1.Matches(terms)).OrderByDescending(t=>terms.Exact(t.Item1.Command))
            .ThenByDescending(t=>t.Item1.Text.StartsWith("Example 1",StringComparison.OrdinalIgnoreCase)).Take(FinderLimit);
        var actual=FinderMatches(mixed,terms,"Example 1",null,null).ToArray();
        ExpectPlay(actual.Length==45&&actual[0]==mixed[192]&&actual.SequenceEqual(reference),"bounded ranking matches complete sort");
        var row=games[1];row.Name=games[0].Name;
        var labels=InstallationLabels(games);
        ExpectPlay(Object.ReferenceEquals(labels,InstallationLabels(games))&&labels[row].Contains("#2"),"stable label snapshot");
        row.Root=@"D:\Fixture\New";row.AppId="510";
        var changed=InstallationLabels(games);
        ExpectPlay(!Object.ReferenceEquals(labels,changed)&&changed[row].Contains("D: 510"),"refresh drive and ID");
        row.Name="Other";
        ExpectPlay(InstallationLabels(games).Count==0,"refresh in-place title");
        launcherApps["Lichii"]="local fixture";
        QuickFind();
        var input=FinderControl<TextBox>(finder);var commands=FinderControl<ListBox>(finder);
        ExpectPlay(finderTools==null,"opening the dialog does not materialize every tool");
        input.Text="Open Lichii";
        ExpectPlay(finderTools==null,"reserved launcher lookup bypasses per-game tools");
        input.Text="";
        foreach(char c in "Open Lichii")input.Text+=c;
        var selectedCommand=commands.SelectedItem as ListBoxItem;
        ExpectPlay(finderTools!=null&&commands.Items.Count==1&&selectedCommand!=null&&selectedCommand.IsEnabled&&
            selectedCommand.Tag is Action&&AutomationProperties.GetName(selectedCommand)=="Open Lichii",
            "partial search includes tools then resolves the exact reserved shortcut");
        input.Text="Benchmark Other";
        ExpectPlay(commands.SelectedItem!=null&&finderTools!=null,"first tool lookup materializes available actions");
        var tools=finderTools;
        var target=((ListBoxItem)commands.SelectedItem).Tag;
        CloseFind();row.Deferred=true;
        QuickFind();input=FinderControl<TextBox>(finder);commands=FinderControl<ListBox>(finder);
        input.Text="Benchmark Other";
        ExpectPlay(tools==finderTools&&!commands.Items.Cast<ListBoxItem>().Any(x=>x.Tag==target),"reused index drops deferred action");
        CloseFind();row.Deferred=false;
        QuickFind();input=FinderControl<TextBox>(finder);commands=FinderControl<ListBox>(finder);
        input.Text="Benchmark Other";
        ExpectPlay(tools==finderTools&&((ListBoxItem)commands.SelectedItem).Tag==target,"reopen with same label reuses tool");
        CloseFind();row.Name="Other Revised";
        QuickFind();input=FinderControl<TextBox>(finder);commands=FinderControl<ListBox>(finder);
        input.Text="Benchmark Other Revised";
        ExpectPlay(tools!=finderTools&&commands.SelectedItem!=null&&((ListBoxItem)commands.SelectedItem).Tag!=target&&
            AutomationProperties.GetName((ListBoxItem)commands.SelectedItem).Contains("Other Revised"),"changed title rebuilds tool index");
        Console.WriteLine("PASS lazy Quick Find tools, reserved launcher lookup, reuse, deferred drive and renamed game");
        input.Text="Exampl";var first=commands.Items[0];
        input.Text="Example";
        ExpectPlay(commands.Items[0]==first,"reuse stable visible control while typing");
        input.Text="Open Steam";
        var previous=commands.SelectedItem;
        launcherApps["Steam"]="updated fixture";updateFinder();
        ExpectPlay(previous!=null&&!commands.Items.Contains(previous)&&commands.SelectedItem==null,"retire old binding before selection");
        CloseFind();
        ExpectPlay(!readingApps&&!checkingLaunch&&lastLaunch==default(DateTime),"no discovery or launch");
        Console.WriteLine("PASS bounded search agrees with full sort, reuses visible rows, retires changed bindings and installation metadata");
    }
    void ExerciseInstallations(){
        games=games.Take(3).ToList();
        var first=games[0];var second=games[1];
        second.Name=first.Name;
        var key=PlayShelf.Key(second);
        Reindex();
        var labels=InstallationLabels(games);
        var named=listings.Single(x=>x.Game==second);
        var prior=new HealthEntry(this,second,DateTime.UtcNow,labels[second]);
        ExpectPlay(prior.SameInstallation(this),"fresh Health installation");
        bool headerUpdated=false;profile=second;
        refreshInstallationHeader=()=>{headerUpdated=second.InstallationTag.StartsWith("#1");};
        ExpectPlay(first.CardSubtitle.StartsWith("#1")&&second.CardSubtitle.StartsWith("#2")&&
            second.CardName=="Example 1"+labels[second]&&named.Library.Matches(new Terms("#2"))&&
            !named.Library.Matches(new Terms("Fixture"))&&PlayShelf.Key(second)==key&&second.Name=="Example 1",
            "library shows duplicate identity without changing the title or indexing private paths");
        Navigate(HealthPage);
        healthSearch.Text="#2";
        ExpectPlay(HomeControl("Game setup for "+second.CardName)!=null&&HomeControl("Game setup for "+first.CardName)==null,
            "Health searches the same numbered identifiers");
        games=new List<Game>{second,first,games[2]};refreshHealthRows();
        ExpectPlay(!prior.SameInstallation(this),"retire the old Health action even when redraw is deferred");
        var moved=InstallationLabels(games);
        ExpectPlay(HomeControl("Game setup for "+second.CardName)==null&&HomeControl("Game setup for "+first.Name+moved[first])!=null,
            "Health refreshes cached numbers on reorder");
        QuickFind();
        ExpectPlay(headerUpdated,"preserved header follows scan order");
        profile=null;refreshInstallationHeader=null;
        var input=FinderControl<TextBox>(finder);var results=FinderControl<ListBox>(finder);
        foreach(string query in new[]{"Example 1","Game setup Example 1","Analyze CSV Example 1","Benchmark Example 1"}){
            input.Text=query;
            var names=results.Items.Cast<ListBoxItem>().Take(2).Select(x=>AutomationProperties.GetName(x)).ToArray();
            ExpectPlay(results.SelectedItem==null&&names.Length==2&&names.Any(x=>x.Contains("#1")&&x.Contains("195002"))&&
                names.Any(x=>x.Contains("#2")&&x.Contains("195001"))&&!names.Any(x=>x.Contains("Fixture")),
                "choose an explicit installation for "+query);
        }
        input.Text="Benchmark Example 1 #2";
        ExpectPlay(results.Items.Count==1&&results.SelectedItem!=null,"filter to one numbered benchmark");
        CloseFind();
        var third=ExampleTitle(3);var fourth=ExampleTitle(4);
        third.Name=fourth.Name="Example 2";
        games=new List<Game>{first,second,third,fourth};
        QuickFind();input=FinderControl<TextBox>(finder);results=FinderControl<ListBox>(finder);
        foreach(string query in new[]{"Play Example 2 #2","Benchmark Example 2 #2","Example 2 #2"}){
            input.Text=query;
            ExpectPlay(results.SelectedItem!=null&&AutomationProperties.GetName((ListBoxItem)results.SelectedItem).Contains("195004"),
                "title number must not match a different ordinal "+query);
        }
        input.Text="Benchmark Example 5 #2";
        ExpectPlay(results.SelectedItem==null,"no partial numbered action");
        CloseFind();
        ExpectPlay(!new SearchKey("#20",null,null,"   ·   #20  C:").Matches(new Terms("#2")),"whole ordinal only");
        games=new List<Game>{second};refreshHealthRows();
        healthSearch.Clear();Reindex();
        ExpectPlay(HomeControl("Game setup for Example 1")!=null&&second.CardName==second.Name&&
            second.CardSubtitle==second.CardStatus&&PlayShelf.Key(second)==key&&!checkingLaunch&&lastLaunch==default(DateTime),
            "remove obsolete labels without a handoff");
        Console.WriteLine("PASS matching installation numbers across Library, Health, Quick Find, reorder, removal and identity preservation");
    }
    void ExerciseFinderSelection(){
        var exact=games[0];
        exact.Incomplete=true;
        QuickFind();
        var input=FinderControl<TextBox>(finder);
        var choices=FinderControl<ListBox>(finder);
        Func<string> selected=()=>choices.SelectedItem==null?"":AutomationProperties.GetName((ListBoxItem)choices.SelectedItem);
        input.Text="play example 1";
        ExpectPlay(selected()=="Game setup   ·   Example 1","unavailable exact title before longer launch");
        CloseFind();exact.Incomplete=false;
        exact.Install.Launcher=new LauncherEntry{Store="Epic",Root=exact.Root};
        QuickFind();input=FinderControl<TextBox>(finder);choices=FinderControl<ListBox>(finder);
        input.Text="play example 1";
        ExpectPlay(selected()=="Game setup   ·   Example 1","picker pending");
        launcherApps["Epic Games"]="fixture";updateFinder();
        ExpectPlay(choices.SelectedItem==null,"late discovery cannot silently select a launch");
        input.Text="Open Epic Games";
        input.Text="play example 1";
        ExpectPlay(selected()==LaunchPadApps.ChoiceLabel(exact,"Epic Games"),"picker remains available across command groups");
        input.Text="play  example 1 ";
        ExpectPlay(selected()==LaunchPadApps.ChoiceLabel(exact,"Epic Games"),"exact chooser before longer title");
        updateFinder();
        ExpectPlay(selected()==LaunchPadApps.ChoiceLabel(exact,"Epic Games"),"stable selection across equal refresh");
        launcherApps.Remove("Epic Games");updateFinder();
        ExpectPlay(choices.SelectedItem==null,"withdrawn chooser cannot silently change target");
        CloseFind();
        ExpectPlay(!readingApps&&!checkingLaunch&&lastLaunch==default(DateTime),"no external handoff");
        Console.WriteLine("PASS Quick Find offscreen exact unavailable title, delayed picker, stable selection and withdrawn command");
    }
    void ExerciseOffers(){
        var direct=games[0];var picker=games[1];
        var app=new KeyValuePair<string,string>("Epic Games","fixture");
        launcherApps[app.Key]=app.Value;
        picker.Install.Launcher=new LauncherEntry{Store="Epic",Root=picker.Root};
        Func<GameOffer> play=()=>new GameOffer(this,direct,GamePlay.Route(direct),default(KeyValuePair<string,string>));
        Func<GameOffer> open=()=>new GameOffer(this,picker,null,app);
        var ticket=play();var selection=open();
        using(var checkNow=new System.Threading.CancellationTokenSource()){
            auditToken=checkNow;
            ticket.Choose(this);
            ExpectPlay(page==PlayPage&&auditToken==checkNow&&!ticket.Ready(this,direct,true)&&
                !selection.Ready(this,picker,false),"pending audit holds direct and picker without navigation");
            auditToken=null;
        }
        ExpectPlay(ticket.Ready(this,direct,true)&&selection.Ready(this,picker,false)&&
            !ticket.Ready(this,direct,false)&&!selection.Ready(this,direct,true),"bind launch route and game");
        var priorLink=direct.Scaling;
        string priorExternal=direct.External;
        var priorSetting=direct.FGState;
        try{
            direct.External="LSFG";
            direct.Scaling=new ScalingLink{File=direct.Exe,Target=144,Stamp="fixture"};
            direct.FGState=FgSetting.Saved;
            var conflict=play();
            ExpectPlay(conflict.Review&&!conflict.Ready(this,direct,true,true)&&
                !PlayDispatchAllowed(direct,PlayShelf.Key(direct),direct.Install.Key,steamWatch,true),
                "Library manual launch cannot bypass a second generator");
            direct.FGState=FgSetting.Conflict;
            ExpectPlay(!play().Ready(this,direct,true,true),"conflicting game switch cannot bypass manual launch");
            direct.FGState=FgSetting.Unchecked;
            direct.Scaling=new ScalingLink{AutomaticRisk=true}.Block(EnhancementEvidence.UnknownAuto);
            var risk=play();
            ExpectPlay(risk.Review&&!risk.Ready(this,direct,true,true)&&!checkingLaunch&&lastLaunch==default(DateTime),
                "unverified automatic generator is held even through manual Play");
            direct.Scaling.AutomaticRisk=false;
            ExpectPlay(!risk.Ready(this,direct,true,true),"risk change retires prior action");
        }finally{
            direct.Scaling=priorLink;direct.External=priorExternal;direct.FGState=priorSetting;
        }
        Console.WriteLine("PASS Library manual Play respects overlap and unknown automatic rules without consuming stale actions");
        direct.OtherGenerator=true;picker.FGState=FgSetting.Conflict;
        var review=play();var check=open();
        ExpectPlay(!ticket.Ready(this,direct,true,true)&&!selection.Ready(this,picker,false,true)&&
            !review.Ready(this,direct,true)&&!check.Ready(this,picker,false)&&
            review.Label.StartsWith("Review ")&&check.Search().Matches(new Terms("open epic example 2")),
            "prior offers retired and review offered across stores");
        var game=Tuple.Create(review.Search(),(Action)(()=>{}));
        var other=Tuple.Create(new SearchKey("Play Example 10   ·   Steam"),(Action)(()=>{}));
        string query="play Example 1";
        ExpectPlay(FinderMatches(new[]{other,game},new Terms(query),query,null,null).First()==game,
            "exact review before different playable title");
        direct.OtherGenerator=false;picker.FGState=FgSetting.Unchecked;
        ExpectPlay(!review.Ready(this,direct,true)&&!check.Ready(this,picker,false),"never promote review silently");
        launcherApps[app.Key]="changed";
        ExpectPlay(!selection.Ready(this,picker,false),"changed shortcut");
        launcherApps[app.Key]=app.Value;picker.Install.Launcher.Id="direct";
        ExpectPlay(!selection.Ready(this,picker,false),"picker turned direct");
        failedChecks.Add(direct);
        ExpectPlay(!ticket.Ready(this,direct,true)&&play().Review,"failed audit");
        failedChecks.Clear();direct.Install.Build="new";
        ExpectPlay(!ticket.Ready(this,direct,true),"changed game build");
        var latest=play();steamWatch=new InstallWatch();
        ExpectPlay(!latest.Ready(this,direct,true),"changed Game watch session");
        steamWatch=null;
        ExpectPlay(lastLaunch==default(DateTime)&&!checkingLaunch,"no store contact");
        Console.WriteLine("PASS Quick Find direct and picker review routing, exact titles, audit, build and late shortcut changes");
    }
    static void ExerciseScalingFocus(){
        var g=ExampleTitle(712);
        var inventory=new List<Game>{g};
        var now=DateTime.UtcNow;
        var born=now.AddMinutes(-3);
        var link=g.Scaling=new ScalingLink{File=g.Exe,Target=144,Stamp=TrialOutput.Digest("renderer")};
        var session=new ScalingSession{Key="71|"+born.Ticks,Seen=now};
        var active=new PlaySession{Pid=71,Started=born,Seen=now,Run="71-"+born.Ticks,
            Key=PlayShelf.Key(g),Build=g.Install.Key,RendererPath=g.Exe};
        var focus=ScalingFocus.Capture(g,session);
        Func<bool> live=()=>focus.Matches(g,inventory,now,active);
        ExpectPlay(focus!=null&&live()&&focus.Matches(g,inventory,now.AddSeconds(11),null),
            "direct foreground and matching session have a short lifetime");
        ExpectPlay(!focus.Matches(g,inventory,now.AddTicks(-1),active)&&!focus.Matches(g,inventory,now.AddSeconds(12),active)&&
            !ScalingFocus.Fresh(now,now,12L*System.Diagnostics.Stopwatch.Frequency)&&!ScalingFocus.Fresh(now,now,-1),
            "rollback and monotonic expiry hold focus evidence");
        var second=ExampleTitle(713);
        second.Exe=g.Exe;second.Deferred=true;
        inventory.Add(second);ExpectPlay(!live(),"even an offline second claimant withholds the live detail");inventory.Remove(second);
        inventory.Add(ExampleTitle(712));ExpectPlay(!live(),"same store and root are not a unique focus");inventory.RemoveAt(1);
        var build=g.Install.Build;g.Install.Build="changed";ExpectPlay(!live(),"changed build");g.Install.Build=build;
        var file=g.Install.FileName;g.Install.FileName="moved.acf";ExpectPlay(!live(),"store moved");g.Install.FileName=file;
        var choice=g.SavedChoice;g.SavedChoice=ScalingChoice.Paused;ExpectPlay(!live(),"manual choice changed");g.SavedChoice=choice;
        g.Scaling=ScalingLink.ForDispatch(g);ExpectPlay(!live(),"rebound rule");g.Scaling=link;
        var stamp=link.Stamp;link.Stamp=TrialOutput.Digest("replacement");ExpectPlay(!live(),"renderer stamp changed");link.Stamp=stamp;
        link.Target=240;ExpectPlay(!live(),"target changed");link.Target=144;
        var key=session.Key;session.Key="external|71";
        ExpectPlay(!live()&&ScalingFocus.Capture(g,session)==null,"a name-only match never supplies recent game status");
        session.Key=key;
        active.Started=born.AddSeconds(1);active.Run="71-"+active.Started.Ticks;
        ExpectPlay(!live()&&focus.Matches(g,inventory,now,null),"PID reuse changes the run");
        session.Sent(now,true);session.Observe(now,true);session.Observe(now,HelperPresence.Unknown);
        ExpectPlay(session.Consumed&&!session.Due(now.AddHours(1))&&ScalingStatus.Recent(session,now).Contains("unknown")&&
            ScalingStatus.Dashboard(link,"",HelperPresence.Unknown,session,true,now).Title.Contains("unknown"),
            "unverifiable helper cannot be reported closed or restarted");
        session.Observe(now,false);
        ExpectPlay(session.Running&&!session.Due(now.AddHours(1))&&ScalingStatus.Recent(session,now).Contains("restart is held")&&
            ScalingStatus.Dashboard(link,"",HelperPresence.Absent,null,true,now).Title.Contains("fresh match"),
            "expired details preserve the manual close and cannot promise another start");
        Console.WriteLine("PASS Focus identity guards process start, profile drift, duplicate ownership, freshness and no restart");
    }
    void ExerciseQueue(){
        ExerciseScalingFocus();
        Func<string,Tuple<SearchKey,Action>> option=label=>Tuple.Create(new SearchKey(label),(Action)(()=>{}));
        var playOnce=option("Play once   ·   Find renderers and create settings");
        var queue=option("Watch queue   ·   Pending checks");
        var launch=option("Play Once Human   ·   Steam");
        var pool=new[]{launch,option("Watch Queue Simulator"),playOnce,queue};
        Func<string,Tuple<SearchKey,Action>> first=query=>FinderMatches(pool,new Terms(query),query,playOnce,queue).First();
        ExpectPlay(first("Play once")==playOnce&&first("  PLAY  once ")==playOnce&&first("Play Once Human")==launch&&
            first("Watch queue")==queue,"exact navigation phrases beat matching game launches");
        var all=games;
        games=games.Take(4).ToList();
        var g=games[0];var other=games[1];
        g.Scaling.Stamp=TrialOutput.Digest("matched scaling game");
        var watch=steamWatch=new InstallWatch();
        healthQuery="no matches";healthGroup=(int)SetupGroup.Other;healthOffset=24;
        bool hold=false;
        shotReady=false;
        LayoutForPlay(955,550);
        PlayHome(()=>hold);
        ExpectPlay(HomeControl("Setup health, 0 to review, 0 queued")!=null,"Longshot belongs to Launchers");
        InvokeControl(HomeControl("Show Example 1"));
        var prior=HomeControl("Show Example 1");
        hold=true;
        watch.Retry(g.Install.Key,"Waiting for Steam metadata.");refreshHome();
        ExpectPlay(!HomeControl("Play Example 1").IsEnabled&&HomeControl("Refresh setup for Example 1")!=null,"refresh action while held");
        InvokeControl(HomeControl("Refresh setup for Example 1"));
        ExpectPlay(HomeControl("Show Example 1")==prior&&HomeControl("Play Example 1").IsEnabled&&
            HomeControl("Watch queue for Example 1")!=null&&HasNote(globalBody,"Retry pending")&&
            HomeControl("Setup health, 0 to review, 1 queued")!=null,"refresh without launching or changing the spotlight");
        hold=false;
        var now=DateTime.UtcNow;
        var focused=scalingSessions[g.Exe]=new ScalingSession{Seen=now,Key="31|"+now.AddMinutes(-1).Ticks};
        focused.Observe(now,true);focused.Message="private fixture error";
        refreshHome();
        ExpectPlay(!HasNote(globalBody,"LSFG status")&&RunningGame()==null,"a bare executable cache entry is not game evidence");
        lastScalingFocus=ScalingFocus.Capture(g,focused);
        refreshHome();
        ExpectPlay(HasNote(globalBody,"LSFG status")&&HomeControl("Watch queue for Example 1")==null,
            "fresh helper message takes priority without claiming frames");
        ExpectPlay(RunningGame()==g&&ContainsCopy(globalBody,"Capture and generated FPS are unknown")&&
            !ContainsCopy(globalBody,"private fixture error"),"Play and Library agree on a recent helper without showing raw errors");
        RenderCheck(view,Environment.GetEnvironmentVariable("FRAMEDECK_PREVIEWS"),"Helper-recent-150",955,550,1.5);
        focused.Observe(now,HelperPresence.Unknown);refreshHome();
        ExpectPlay(ContainsCopy(globalBody,"Helper state unknown")&&!ContainsCopy(globalBody,"Helper seen recently"),
            "inaccessible helper is not treated as closed");
        focused.Observe(now,false);refreshHome();
        ExpectPlay(ContainsCopy(globalBody,"restart is held")&&!focused.Due(now.AddMinutes(1)),"manual helper exit stays closed");
        var activeRule=g.Scaling;
        g.Scaling=ScalingLink.ForDispatch(g);
        ExpectPlay(RunningGame()==null&&lastScalingFocus==null,"new rule with same path retires focus");
        g.Scaling=activeRule;
        ExpectPlay(RunningGame()==null,"restored path cannot revive stale evidence");
        lastScalingFocus=ScalingFocus.Capture(g,focused);
        scalingSessions[g.Exe].Seen=DateTime.UtcNow.AddSeconds(-15);refreshHome();
        ExpectPlay(HomeControl("Watch queue for Example 1")!=null,"return to retry details when helper message expires");
        homeSearch.Text="queued provide game details";
        ExpectPlay(HomeControl("Show Example 1")!=null&&HomeControl("Show Example 2")==null,"Play finds watch reasons");
        InvokeControl(HomeControl("Watch queue for Example 1"));
        ExpectPlay(page==HealthPage&&healthOffset==0&&healthGroup==QueueGroup&&healthQuery==""&&
            HomeControl("Game setup for Example 1")!=null,"watch detail clears prior Health filters");
        watch.FixtureQueue(new Dictionary<string,WatchNotice>{{other.Install.Key,WatchNotice.Repair}});
        Navigate(PlayPage);
        homeSearch.Clear();InvokeControl(HomeControl("Show Example 2"));
        ExpectPlay(HomeControl("Watch queue for Example 2")!=null&&HomeControl("Play Example 2")==null,"repair cannot unlock Play");
        var status=HomeControl("Setup health, 1 to review, 1 queued");
        LayoutForPlay(955,550);
        ExpectPlay(status!=null&&status.ActualWidth>0&&status.TranslatePoint(new Point(status.ActualWidth,0),view).X<955,"compact Health shortcut");
        InvokeControl(status);
        ExpectPlay(page==HealthPage&&healthGroup==(int)SetupGroup.Review&&HomeControl("Game setup for Example 2")!=null,
            "review destination");
        games=all;
        watch.FixtureQueue(games.ToDictionary(x=>x.Install.Key,x=>WatchNotice.Queued));
        var anchor=games.Single(x=>x.Name=="Example 9");
        OpenHealthGroup(QueueGroup,anchor);
        ExpectPlay(healthOffset==HealthBatch&&HomeControl("Game setup for Example 9")!=null,"spotlight link finds game beyond first queue page");
        steamWatch=null;
        ExpectPlay(!checkingLaunch&&!readingApps&&lastLaunch==default(DateTime),"refresh does not issue a launch");
        Console.WriteLine("PASS Play watch queue, retry search, held spotlight refresh, compact status and Health filter routing");
    }
    static void ExerciseSearchVariants(){
        // Compare against the former eager index for punctuation, Unicode,
        // word-pair boundaries, Roman numerals and abbreviated titles.
        var titles=new[]{"","--","ab","a b c d e","1-2-3-4","Prey ×4","Final Fantasy VII REBIRTH",
            "Διαφυγή ３Ⅳ ²","Łódź · 序章 → 続編","Mighty—No. 9","Ⅷ-×: vixx Z","🎮 Super Mario Bros."};
        foreach(var text in titles){
            var words=System.Text.RegularExpressions.Regex.Matches(text.ToLowerInvariant().Replace('×','x'),@"[\p{L}\p{N}]+")
                .Cast<System.Text.RegularExpressions.Match>().Select(x=>x.Value).ToArray();
            string flat=String.Concat(words),initials=String.Concat(words.Select(x=>x[0]));
            string roman=String.Concat(words.Select(x=>x.All(c=>"ivx".Contains(c))?x:x.Substring(0,1)));
            var pairs=words.Zip(words.Skip(1),(a,b)=>a[0]+b).ToArray();
            var key=new SearchKey(text,"");
            foreach(var part in pairs.Concat(new[]{flat,initials,roman,"ffvii","smario","smar","x4","序続編","!!!","never"})){
                if(part.Length<2)continue;
                bool expected=text.IndexOf(part,StringComparison.OrdinalIgnoreCase)>=0||flat.Contains(part)||
                    initials.Contains(part)||roman.Contains(part)||pairs.Contains(part);
                ExpectPlay(key.Matches(new Terms(part))==expected,"variant lookup "+text+" / "+part);
            }
        }
        Console.WriteLine("PASS shared search index preserves Unicode letters, numbers, word pairs, initials and Roman numerals");
    }
    void ExerciseSetupChanges(){
        games=games.Take(2).ToList();
        var g=games[1];var rows=new List<PlayRow>();
        HomeItems(rows);
        var stable=rows[0];
        var before=new HealthEntry(this,g,DateTime.UtcNow);
        g.EncoreReady=true;
        var item=HomeItems(rows).Single(x=>x.Game==g);
        ExpectPlay(rows[0]==stable&&!before.Current(this,DateTime.UtcNow)&&item.Title=="Review Encore","new Encore candidate");
        g.Info.OfflineEvidence=false;
        ExpectPlay(!item.Row.Matches(g,null)&&HomeItems(rows).Single(x=>x.Game==g).Title!="Review Encore","lost offline evidence");
        g.Info.Type=null;g.Info.OfflineEvidence=true;
        ExpectPlay(!g.Info.Eligible,"unavailable store type");
        g.Info.Type="game";g.EncoreReady=false;
        before=new HealthEntry(this,g,DateTime.UtcNow);
        g.Upgrade=new RuntimeSet.Plan();
        ExpectPlay(!before.Current(this,DateTime.UtcNow),"runtime plan appearance");
        g.Upgrade=null;
        var old=Hardware.Current;
        try{
            Hardware.Current=Hardware.Classify("NVIDIA GeForce RTX 5060");
            g.FGState=FgSetting.WaitingFile;
            g.PairFixture();
            Navigate(HealthPage);healthSearch.Text="firstlaunchneeded";
            ExpectPlay(HomeControl("Play Example 2")!=null,"native first launch");
            var entry=new HealthEntry(this,g,DateTime.UtcNow);
            g.Discovered=false;refreshHealthRows();
            ExpectPlay(!entry.Current(this,DateTime.UtcNow)&&!entry.Ready(this,g,true)&&
                HomeControl("Game setup for Example 2")==null,"lost layout withdraws filtered action");
            g.LayoutMatched=true;refreshHealthRows();
            ExpectPlay(HomeControl("Play Example 2")!=null,"verified layout returns");
            g.FGState=FgSetting.Unchecked;g.Preference=new GameFrameSettings.Preference();
            entry=new HealthEntry(this,g,DateTime.UtcNow);g.FoundSR=true;
            ExpectPlay(!entry.Current(this,DateTime.UtcNow),"upscaling capability");
            entry=new HealthEntry(this,g,DateTime.UtcNow);g.Preference.ReaderIssue="Changed setting";
            ExpectPlay(!entry.Current(this,DateTime.UtcNow),"same preference changed reader status");
            g.FGState=g.Preference.State=FgSetting.Conflict;g.Preference.Text="A";
            entry=new HealthEntry(this,g,DateTime.UtcNow);g.Preference.Text="B";
            ExpectPlay(!entry.Current(this,DateTime.UtcNow),"same preference changed reason");
        }finally{Hardware.Current=old;}
        Console.WriteLine("PASS retained Play and Health rows react to offline evidence, Encore plans, RTX 5060 layout, SR and preference changes");
    }
    void ExerciseHealth(){
        games=games.Take(5).ToList();
        var direct=games[0];var picker=games[1];var legacy=Hardware.Current;
        var blocked=games[2];var cached=games[3];var repair=games[4];
        picker.Install.Launcher=new LauncherEntry{Store="Epic",Root=picker.Root};
        picker.Scaling=new ScalingLink{File=picker.Exe,NeedsProof=true};picker.External="LSFG";
        blocked.FGState=FgSetting.Conflict;cached.Deferred=true;
        var watch=steamWatch=new InstallWatch();
        var now=DateTime.UtcNow;
        var retry=new WatchNotice("Temporary test delay",now.AddMinutes(10));
        var notes=new Dictionary<string,WatchNotice>{
            {direct.Install.Key,retry},{blocked.Install.Key,WatchNotice.Closing},
            {cached.Install.Key,WatchNotice.BuildChanged},{repair.Install.Key,WatchNotice.Repair}
        };
        watch.FixtureQueue(notes);
        Navigate(HealthPage);LayoutForPlay(970,635);
        var button=HomeControl("Play Example 1");
        string pick=LaunchPadApps.ChoiceLabel(picker,"Epic Games");
        ExpectPlay(button!=null&&HomeControl(pick)==null&&HomeControl("Play Example 3")==null&&
            HomeControl("Play Example 4")==null&&HomeControl("Play Example 5")==null,"direct, conflict, offline and queued repair separation");
        var ready=new HealthEntry(this,direct,now);
        ExpectPlay(ready.Pending&&ready.Queue.StartsWith("Retry after")&&ready.Current(this,now)&&
            !ready.Current(this,retry.Until)&&new HealthEntry(this,direct,retry.Until).Queue=="Retry pending","retry deadline");
        Hardware.Current=Hardware.Classify("NVIDIA GeForce RTX 3080");
        ExpectPlay(ready.Ready(this,direct,true)&&!ready.Ready(this,picker,true),"unchanged GPU after redetection and correct game");
        Hardware.Current=Hardware.Classify("NVIDIA GeForce RTX 5060");
        ExpectPlay(!ready.Ready(this,direct,true),"GPU replaced before dispatch");
        Hardware.Current=legacy;
        failedChecks.Add(direct);
        ExpectPlay(!ready.Ready(this,direct,true),"audit changed during preparation");
        failedChecks.Clear();
        direct.Scaling.Target=144;
        ExpectPlay(!ready.Ready(this,direct,true),"in-place profile change");
        InvokeControl(button);
        ExpectPlay(!checkingLaunch&&lastLaunch==default(DateTime)&&HomeControl("Play Example 1")!=button,"stale click refused and refreshed");
        launcherApps["Epic Games"]="fixture";refreshHealthRows();
        var choose=HomeControl(pick);
        var plan=new HealthEntry(this,picker,now);
        ExpectPlay(choose!=null&&plan.Ready(this,picker,false)&&!plan.Ready(this,picker,true),"delayed app discovery and choose only");
        launcherApps["Epic Games"]="different";
        ExpectPlay(!plan.Ready(this,picker,false),"changed shortcut rejected");
        picker.FGState=FgSetting.Conflict;InvokeControl(choose);
        ExpectPlay(HomeControl(pick)==null&&!checkingLaunch&&lastLaunch==default(DateTime),"late picker conflict");
        picker.FGState=FgSetting.Unchecked;refreshHealthRows();
        ExpectPlay(HomeControl(pick)!=null,"conflict lifted");
        var newPlan=new HealthEntry(this,picker,now);
        picker.Install.Launcher.Id="direct";
        ExpectPlay(!newPlan.Ready(this,picker,false),"picker cannot follow route change");
        refreshHealthRows();
        ExpectPlay(HomeControl(pick)==null&&HomeControl("Play Example 2")!=null,"picker promoted to direct after refresh");
        InvokeControl(HomeControl("Watch queue    3"));
        healthSearch.Text="Temporary test delay";
        ExpectPlay(HomeControl("Watch queue    1")!=null&&HomeControl("Game setup for Example 1")!=null&&
            HomeControl("Game setup for Example 3")==null,"search retry reason within queue");
        healthSearch.Text="temporarytestdelay";
        ExpectPlay(HomeControl("All    1")!=null&&HomeControl("Watch queue    1")!=null,"folded queue search");
        notes[direct.Install.Key]=new WatchNotice("Recheck local files",retry.Until);
        watch.FixtureQueue(new Dictionary<string,WatchNotice>(notes));refreshHealthRows();
        ExpectPlay(HomeControl("All    0")!=null&&HomeControl("Watch queue    0")!=null,"replace cached retry text");
        healthSearch.Text="rechecklocalfiles";
        ExpectPlay(HomeControl("Game setup for Example 1")!=null,"reindex changed row");
        Console.WriteLine("PASS filtered Health counts and retained index follow a replacement watch notice");
        healthSearch.Clear();
        ExpectPlay(HomeControl("Game setup for Example 1")!=null&&HomeControl("Game setup for Example 2")==null&&
            HomeControl("Game setup for Example 3")!=null&&HomeControl("Game setup for Example 4")==null&&
            HomeControl("Game setup for Example 5")!=null,"queue crosses groups and excludes stale builds");
        var last=new HealthEntry(this,direct,now);
        watch.FixtureQueue(new Dictionary<string,WatchNotice>());
        ExpectPlay(!last.Ready(this,direct,true),"late notice change");
        refreshHealthRows();
        ExpectPlay(HomeControl("Watch queue    0")!=null&&HomeControl("Game setup for Example 1")==null,"watched work retired");
        watch.Retry(direct.Install.Key,"Waiting for Steam metadata.");
        refreshHealthRows();
        var early=new HealthEntry(this,direct,now);
        ExpectPlay(early.Queue=="Retry pending"&&early.Row.Notice.Until==default(DateTime)&&
            HomeControl("Watch queue    1")!=null,"immediate retries remain visible before backoff");
        healthSearch.Text="provide game details";
        ExpectPlay(HomeControl("Play Example 1")!=null,"find retry reason on configured profile");
        healthSearch.Clear();
        direct.Info.Protected=true;direct.Scaling.ExternalOnly=true;refreshHealthRows();
        var card=DescribePlay(direct,watch.Notice(direct.Install.Key),shelf,launcherApps);
        ExpectPlay(card.QueueHelp.Contains("publisher rules")&&card.QueueDetail.Contains("Steam")&&
            card.QueueDetail.Contains("publisher rules"),"queue retains protected game guidance");
        var ticket=LaunchTicket.Create(direct,null,games,true,DateTime.UtcNow);
        ExpectPlay(ticket!=null&&ticket.Phase==LaunchPhase.Store&&ticket.Renderer==null&&
            new HealthEntry(this,direct,now).Ready(this,direct,true),"protected external profile uses store only");
        timeline.Sent(ticket);
        InvokeControl(HomeControl("Play Example 1"));
        ExpectPlay(timeline.Request(ticket.Key)==ticket&&!checkingLaunch&&lastLaunch==default(DateTime),"pending request blocks repeat Health handoff");
        steamWatch=null;Navigate(PlayPage);
        ExpectPlay(!readingApps&&!checkingLaunch&&!probePending&&lastLaunch==default(DateTime),"no launcher or watcher activity");
        Console.WriteLine("PASS Health watch queue, delayed launcher, direct and picker guards, retry deadline, hardware, profile, conflict and audit changes");
    }
    static bool HasSessionMetric(DependencyObject root,string value){
        var text=root as TextBlock;
        if(text!=null&&text.Text==value)return true;
        return LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>().Any(child=>HasSessionMetric(child,value));
    }
    void ExerciseSessionBrowser(){
        var game=games[1];
        var other=games[0];
        Func<Game,int,int,double,PlaySession> add=(g,index,points,value)=>{
            PlaySession sample=null;
            for(int i=0;i<points;i++){
                sample=PerformanceJournalTests.Fixture(PlayShelf.Key(g),index,i,value);
                sample.Build=g.Install.Key;
                ExpectPlay(journal.Add(sample,sample.Point.At),"history browser fixture");
            }
            return sample;
        };
        var focus=add(game,1,3,211);
        bool reading=true;
        OpenResults(null);PlayHome(()=>reading);LayoutForPlay(940,560);
        var first=HomeControl("Sessions for "+game.Name);
        var rate=211d.ToString("F1")+" FPS";
        ExpectPlay(first!=null&&HasSessionMetric(globalBody,rate),"ready rate present before interaction");
        add(other,2,1,178);
        focus.ChangedProfile=true;
        ExpectPlay(journal.Add(focus,focus.Point.At),"foreground source changed");
        refreshHome();LayoutForPlay(940,560);
        ExpectPlay(HomeControl("Sessions for "+game.Name)==first&&HomeControl("New sessions")!=null,
            "session order held during interaction");
        ExpectPlay(!HasSessionMetric(globalBody,rate),"held session list left a revoked rate on screen");
        reading=false;
        refreshHome();LayoutForPlay(940,560);
        ExpectPlay(HomeControl("Sessions for "+other.Name)!=null,"session order catches up after interaction");
        string shots=Environment.GetEnvironmentVariable("FRAMEDECK_PREVIEWS");
        var basis=add(game,3,3,200);
        var repeat=add(game,4,3,212);
        var oldInstall=ExampleTitle(74);
        add(oldInstall,5,3,197);
        oldInstall.Root=oldInstall.Install.Root=@"D:\Moved\74";
        oldInstall.Exe=oldInstall.Root+@"\Game.exe";
        games.Add(oldInstall);
        OpenResults(null);LayoutForPlay(940,560);
        var input=historySearch;
        ExpectPlay(input!=null&&AutomationProperties.GetAcceleratorKey(input)=="Ctrl+F"&&input.Focusable,
            "sessions owns a keyboard search");
        Action<string> select=label=>{
            var button=HomeControl("Filter sessions by "+label);
            ExpectPlay(button!=null&&button.IsEnabled&&button.Focusable,"session filter "+label);
            InvokeControl(button);LayoutForPlay(940,560);
            ExpectPlay(AutomationProperties.GetItemStatus(button)=="Selected","active session filter "+label);
        };
        select("Unlinked");
        var outside=HomeControl("Sessions for Game outside this library");
        ExpectPlay(outside!=null&&HomeControl("Sessions for "+oldInstall.Name)==null&&
            HomeControl("Sessions for "+game.Name)==null,"moved installation is not rebound");
        var obsolete=HomeControl("Filter sessions by Excluded");
        InvokeControl(outside);LayoutForPlay(940,560);
        ExpectPlay(!HomeControl("Game setup").IsEnabled&&HomeControl("Show in Play")==null,
            "no action on a moved installation");
        input.Text="ignored";InvokeControl(obsolete);
        ExpectPlay(historySearch!=input&&historyQuery==""&&historyView==HistoryView.All,"detached history controls ignored");
        InvokeControl(HomeControl("All games"));LayoutForPlay(940,560);
        input=historySearch;
        ExpectPlay(historyView==HistoryView.Unlinked&&HomeControl("Sessions for Game outside this library")!=null,
            "All games restores filtered position from a moved game");
        select("Excluded");
        ExpectPlay(HomeControl("Sessions for "+game.Name)!=null&&HomeControl("Sessions for "+other.Name)==null&&
            !HasSessionMetric(globalBody,rate),"excluded launch has no stale rate");
        select("Short runs");
        ExpectPlay(HomeControl("Sessions for "+game.Name)==null&&HomeControl("Sessions for "+other.Name)!=null,"short launch filter");
        select("Comparable");
        input.Text=game.Name+" "+game.Platform;LayoutForPlay(940,560);
        ExpectPlay(HomeControl("Compare runs for "+game.Name)!=null&&HasSessionMetric(globalBody,212d.ToString("F1")+" FPS")&&
            !HasSessionMetric(globalBody,200d.ToString("F1")+" FPS"),"search shows matching comparison with baseline retained");
        RenderCheck(view,shots,"Sessions-search-150",940,560,1.5);
        var retained=HomeControl("Compare runs for "+game.Name);
        string query=input.Text;
        input.Text+=" ";
        ExpectPlay(HomeControl("Compare runs for "+game.Name)==retained&&FocusSessionSearch()&&
            input.SelectionLength==input.Text.Length,"refining equivalent matches preserves focus targets and Ctrl F selects the query");
        input.Text=query;
        InvokeControl(HomeControl("Sessions for "+game.Name));LayoutForPlay(940,560);
        ExpectPlay(historySearch.Text==""&&historyView==HistoryView.All&&resultGame==PlayShelf.Key(game)&&
            HasSessionMetric(globalBody,200d.ToString("F1")+" FPS"),"title opens its full history");
        InvokeControl(HomeControl("All games"));LayoutForPlay(940,560);
        input=historySearch;
        ExpectPlay(historyView==HistoryView.Comparable&&input.Text==query&&
            HomeControl("Compare runs for "+game.Name)!=null,"back to original query and filter");
        var priorBuilds=fullPlayBuilds;
        InvokeControl(HomeControl("Current setup for "+game.Name));LayoutForPlay(940,560);
        ExpectPlay(page==0&&section==SetupTab&&Selected==game&&historyVisit!=null&&
            historyVisit.Anchor.Target==journal.ForLaunch(repeat),"card remembers the specific launch behind the query");
        RenderCheck(view,shots,"Sessions-return-150",940,560,1.5);
        InvokeControl(historyVisit.Back);LayoutForPlay(940,560);
        input=historySearch;
        ExpectPlay(resultsOpen&&historyVisit==null&&historyLanding==null&&resultGame==null&&
            historyView==HistoryView.Comparable&&input.Text==query&&HomeControl("Compare runs for "+game.Name)!=null&&
            fullPlayBuilds==priorBuilds,"card return restores the same query and comparison without building Play");
        InvokeControl(HomeControl("Sessions for "+game.Name));LayoutForPlay(940,560);
        InvokeControl(HomeControl("Game setup"));LayoutForPlay(940,560);
        InvokeControl(historyVisit.Back);LayoutForPlay(940,560);
        ExpectPlay(resultGame==PlayShelf.Key(game)&&historyReturn!=null,"setup from a single game keeps the parent view");
        InvokeControl(HomeControl("All games"));LayoutForPlay(940,560);
        input=historySearch;
        ExpectPlay(input.Text==query&&historyView==HistoryView.Comparable,"nested return restores the parent search");
        input.Text="not a title";LayoutForPlay(940,560);
        var reset=HomeControl("Clear session filters");
        ExpectPlay(reset!=null&&ContainsCopy(globalBody,"No matching sessions")&&
            HomeControl("Compare runs for "+game.Name)==null,"recoverable empty session search");
        ExpectPlay(ClearHistoryFilter()&&input.Text==""&&historyView==HistoryView.Comparable&&
            ClearHistoryFilter()&&historyView==HistoryView.All&&!ClearHistoryFilter(),"escape clears query then scope");
        input.Text=basis.Started.ToLocalTime().ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);
        LayoutForPlay(1180,720);
        ExpectPlay(HomeControl("Sessions for "+game.Name)!=null,"local date search");
        string day=input.Text;
        input.Text=game.Name+" "+day;LayoutForPlay(940,560);
        ExpectPlay(HomeControl("Sessions for "+game.Name)!=null&&HomeControl("Sessions for "+other.Name)==null,
            "a sequel number cannot match a digit from the date");
        input.Text=day.Substring(0,7)+" "+game.Name+" "+day;LayoutForPlay(940,560);
        ExpectPlay(HomeControl("Sessions for "+game.Name)!=null,"compatible month and day filters combine with title");
        input.Text=day+" 1900-01-01";LayoutForPlay(940,560);
        ExpectPlay(ContainsCopy(globalBody,"No matching sessions"),"contradictory dates cannot widen results");
        input.Text="nothing-here";LayoutForPlay(1180,720);InvokeControl(HomeControl("Clear session filters"));
        LayoutForPlay(1180,720);
        ExpectPlay(input.Text==""&&HomeControl("Sessions for "+other.Name)!=null,"clear restores current view");
        RenderCheck(view,shots,"Sessions-browser",1180,720,1);
        select("Comparable");
        var changed=HomeControl("Compare runs for "+game.Name);
        repeat.ChangedProfile=true;
        ExpectPlay(journal.Add(repeat,repeat.Point.At),"revoke pair");
        refreshHome();LayoutForPlay(940,560);
        ExpectPlay(changed!=null&&HomeControl("Compare runs for "+game.Name)==null&&
            ContainsCopy(globalBody,"No matching sessions"),"comparison filter refreshes when the evidence changes");
        RenderCheck(view,shots,"Sessions-no-match",940,560,1);
        var inspect=HomeControl("Review excluded runs");
        ExpectPlay(inspect!=null&&ContainsCopy(globalBody,"No two launches"),"missing comparison links to the recorded reason");
        input.Text="missing";LayoutForPlay(940,560);
        ExpectPlay(HomeControl("Review excluded runs")==null&&ContainsCopy(globalBody,"Try another title"),
            "search advice replaces unavailable comparison guidance");
        InvokeControl(inspect);
        ExpectPlay(historyView==HistoryView.Comparable,"detached filter suggestion cannot redirect");
        input.Clear();LayoutForPlay(940,560);
        InvokeControl(HomeControl("Review excluded runs"));LayoutForPlay(940,560);
        ExpectPlay(historyView==HistoryView.Excluded&&HomeControl("Sessions for "+game.Name)!=null,
            "missing comparison opens affected launches");
        select("All");
        for(int n=6;n<=10;n++)add(other,n,1,170+n);
        refreshHome();LayoutForPlay(940,560);
        InvokeControl(HomeControl("Next"));LayoutForPlay(940,560);
        ExpectPlay(resultOffset==6,"next session page");
        InvokeControl(HomeControl("Sessions for "+game.Name));LayoutForPlay(940,560);
        InvokeControl(HomeControl("All games"));LayoutForPlay(940,560);
        ExpectPlay(resultOffset==6&&HomeControl("Previous")!=null,"return preserves session page");
        InvokeControl(HomeControl("Current setup for "+game.Name));LayoutForPlay(940,560);
        var anchor=historyVisit.Anchor.Target as PerformanceRun;
        ExpectPlay(anchor!=null,"later page has a launch anchor");
        for(int n=11;n<=16;n++)add(other,n,1,170+n);
        InvokeControl(historyVisit.Back);LayoutForPlay(940,560);
        ExpectPlay(resultOffset==12&&journal.Runs.Skip(resultOffset).Take(ResultPageSize).Contains(anchor)&&
            HomeControl("Sessions for "+game.Name)!=null,"incoming launches move the anchored return to its new page");
        var late=add(game,17,1,176);
        OpenResults(null);LayoutForPlay(940,560);
        select("Short runs");historySearch.Text=game.Name;LayoutForPlay(940,560);
        InvokeControl(HomeControl("Current setup for "+game.Name));LayoutForPlay(940,560);
        ExpectPlay(historyVisit!=null&&historyVisit.Anchor.Target==journal.ForLaunch(late),"short launch selected for setup");
        late.ChangedProfile=true;
        ExpectPlay(journal.Add(late,late.Point.At),"launch invalidated while away");
        InvokeControl(historyVisit.Back);LayoutForPlay(940,560);
        LayoutForPlay(1180,720);
        ExpectPlay(historyView==HistoryView.Short&&historySearch.Text==game.Name&&
            HomeControl("Sessions for "+game.Name)==null&&ContainsCopy(globalBody,"No matching sessions")&&
            Get<TextBlock>("notice").Text.Contains("no longer matches"),"withdrawn evidence is not restored into a filtered view");
        RenderCheck(view,shots,"Sessions-return-withdrawn",1180,720,1);
        OpenResults(PlayShelf.Key(game));LayoutForPlay(940,560);
        InvokeControl(HomeControl("Current setup for "+game.Name));LayoutForPlay(940,560);
        var removed=historyVisit.Back;
        journal.Clear();InvokeControl(removed);
        ExpectPlay(historyVisit==null&&!resultsOpen&&page==0,"a cleared journal has no return to a removed session");
        OpenResults(null);
        CloseResults();
        ExpectPlay(!FocusSessionSearch()&&historySearch==null&&historyReturn==null,"retired history releases query and focus");
        Console.WriteLine("PASS Sessions returns directly to the reviewed launch, keeps nested filters and retires invalid links");
        Console.WriteLine("PASS Session browser excludes moved installs, filters and retires stale rates while reading");

    }
    void ExerciseReadingConflict(){
        var g=games[1];g.HasEncore=true;g.FGEditsPaused=true;games=new List<Game>{g};
            g.CheckedFiles=TrialOutput.Digest("binding");
        var now=DateTime.UtcNow;
        var watch=new InstallWatch{Drives=new[]{@"C:\"}};
        string shots=Environment.GetEnvironmentVariable("FRAMEDECK_PREVIEWS");
        var live=Evidence(g,now.AddSeconds(-100),now);
        live.Headline="233 FPS median";live.Detail="Fixture only";live.Sampled=now.AddSeconds(-5);
        for(int i=0;i<3;i++){
            live.Point=new PerformancePoint{Scope=TrialOutput.Digest("agreement"),At=live.Started.AddSeconds(35+i*30),
                Base=60,Output=233,Target=240,Tail=22,Hit=90,Factor=4};
            ExpectPlay(journal.Add(live,live.Point.At),"eligible before provider change");
        }
        ExpectPlay(timeline.Match(live,timeline.Probe(games,watch),now),"matched foreground");
        played=live;refreshHome();
        var run=journal.ForLaunch(live);
        var current=journal.EvidenceCheck(run,now);
        string[] metrics={"Mean P99","Game mean","Presentation¹",run.Output.ToString("F1")+" FPS",
            run.Base.ToString("F1")+" FPS",run.Tail.ToString("F1")+" ms"};
        var baseline=Stack();
        ResultNumbers(baseline,run,null,"",false);
        ExpectPlay(metrics.All(value=>HasSessionMetric(baseline,value)),"all displayed metrics visible before conflict");
        ExpectPlay(run.Eligible&&HasNote(globalBody,live.Headline),"initial rate before overlap");
        using(var panel=new ReportPreview(new CheckReport(run,now),()=>current(DateTime.UtcNow),true)){
            var save=ActionsIn(panel.Root).Single(b=>Object.Equals(b.Content,"Save text…"));
            ExpectPlay(panel.Recheck()&&save.IsEnabled,"review originally valid");
            var next=Evidence(g,live.Started,now);
            next.ContinueRun(live);
            var p=new TimingPreview{Running=true,StableStatus=true,State=new Live{state="running",
                frameGeneration=new Live.Feature{state="active",multiplier=4},smoothMotion=new Live.Feature{state="active"},
                process=new Live.Owner{id=next.Pid,startedAt=next.Started.ToString("o")}},
                Scene=new Insights{End=now,Factor=4,Samples=30,Batches=18,Target=240,BatchFps=233,HitRate=91},
                Chart=new SessionChart{Min=4,Max=4,Real=60,Tail=22}};
            ExpectPlay(!next.Capture(p,next.Pid,now,g.AppId,TrialOutput.Digest("binding"))&&
                timeline.Match(next,timeline.Probe(games,watch),now)&&journal.Add(next,now),"active generator collision");
            played=next;refreshHome();LayoutForPlay(940,560);
            ExpectPlay(!HasNote(globalBody,live.Headline)&&HasNote(globalBody,"Conflicting readings")&&
                ContainsCopy(globalBody,"Smooth Motion"),"Play withdraws the old reading");
            ExpectPlay(!panel.Recheck()&&!save.IsEnabled&&!ContainsCopy(panel.Root,"Mean game rate"),"active report withdrawn");
            Func<int,bool> nextCount=n=>ActionsIn(globalBody).Any(b=>Object.Equals(b.Content,"Next steps   "+n));
            ExpectPlay(nextCount(1),"live conflict appears in Next steps without a library change");
            InvokeControl(ActionsIn(globalBody).Single(b=>Object.Equals(b.Content,"Next steps   1")));
            LayoutForPlay(940,560);
            ExpectPlay(homeGroup==6&&nextCount(1)&&ContainsCopy(globalBody,"Conflicting readings"),"next steps opens the affected game");
            InvokeControl(HomeControl("All"));
            LayoutForPlay(940,560);
            RenderCheck(view,shots,"Play-dispute-150",940,560,1.5);
                var item=DescribePlay(g,null,shelf,new Dictionary<string,string>());
                ExpectPlay(DisputedOutput(item,now)==next&&ContainsCopy(globalBody,"Conflicting readings  ›"),"Play card names the active conflict");
                var check=ReportFor(item,null,false,null,false,true,next.Dispute);
                ExpectPlay(check.Text.Contains("Timing".PadRight(21)+"conflicting readings")&&
                    check.Text.Contains("Next".PadRight(21)+SessionSource.Explain(SourceDispute.OtherGenerator))&&
                    check.Text.Contains("Generated FPS".PadRight(21)+"unknown (")&&!check.Text.Contains("matched sample at preview")&&
                    !check.Text.Contains("Rates".PadRight(21)),"Play diagnostic names the conflict without rates");
                using(var output=BuildOutputReview(item,null,null,false,next.Dispute)){
                    ExpectPlay(ContainsCopy(output.Root,"Smooth Motion")&&ContainsCopy(output.Root,"Conflicting readings"),"Output check explains the conflict");
                    RenderCheck(output.Root,shots,"Play-dispute-output",650,460,1);
                }
                using(var preview=new ReportPreview(check,()=>SameDispute(item,next),true)){
                    var pulse=Evidence(g,next.Started,now);
                    pulse.ContinueRun(next);
                    ExpectPlay(timeline.Match(pulse,timeline.Probe(games,watch),now)&&preview.Recheck()&&
                        DisputedOutput(item,now.AddSeconds(11))==null,"same reading survives a pulse but expires independently");
                    g.CheckedFiles=TrialOutput.Digest("other");
                    ExpectPlay(!preview.Recheck()&&!ContainsCopy(preview.Root,"Smooth Motion"),"changed renderer files withdraw the output report");
                refreshHome();LayoutForPlay(940,560);
                ExpectPlay(nextCount(0)&&!ContainsCopy(globalBody,"Conflicting readings"),"changed renderer receipt withdraws the action");
                    g.CheckedFiles=TrialOutput.Digest("binding");
                refreshHome();LayoutForPlay(940,560);
                ExpectPlay(nextCount(1),"current exact match restores the action");
                    var fresh=Evidence(g,next.Started,now);
                    fresh.ContinueRun(pulse);
                    ExpectPlay(!fresh.Capture(null,next.Pid,now,g.AppId,g.CheckedFiles)&&fresh.Dispute==SourceDispute.None,"a new check clears the previous warning");
                }
        }
        steamWatch=watch;
        try{
            InvokeControl(HomeControl("View sessions for Example 2"));
            LayoutForPlay(1180,720);
            RenderCheck(view,shots,"Sessions-dispute",1180,720,1);
            ExpectPlay(resultsOpen&&ContainsCopy(globalBody,"Comparison paused")&&ContainsCopy(globalBody,"Smooth Motion"),
                "Sessions explains the disputed launch");
            ExpectPlay(ContainsCopy(globalBody,"Mean P99 averages")&&!metrics.Any(value=>HasSessionMetric(globalBody,value)),
                "Sessions suppresses conflicting rate labels and values while retaining help");
        }finally{steamWatch=null;}
        Console.WriteLine("PASS Play next steps follows generator conflicts, store filters and withdrawn receipts");
        Console.WriteLine("PASS Provider UI withdraws Play reading, session comparison and open export after a second generator");
    }
    void ExerciseEvidence(){
        var g=games[1];g.HasEncore=true;g.FGEditsPaused=true;games=new List<Game>{g};
        var now=DateTime.UtcNow;
        var watch=new InstallWatch{Drives=new[]{@"C:\"}};
        Action<string,string> accept=(headline,reason)=>{
            var s=Evidence(g,now.AddSeconds(-90),now);
            s.Headline=headline;s.ReadingNote=reason;
            if(headline!=null){s.Sampled=now;s.Detail="Sample details";}
            ExpectPlay(timeline.Match(s,timeline.Probe(games,watch),now),"isolated session");
            played=s;refreshHome();
        };
        accept("236 FPS median",null);
        ExpectPlay(HasNote(globalBody,"236 FPS median"),"show measured paired sample");
        accept(null,"Missing capture");
        ExpectPlay(!HasNote(globalBody,"236 FPS median")&&HasNote(globalBody,"Missing capture"),"retire previous rate");
        accept(null,"Waiting on the new multiplier");
        ExpectPlay(HasNote(globalBody,"Waiting on the new multiplier")&&!HasNote(globalBody,"Missing capture"),"reason refresh");
        accept("239 FPS median",null);
        ExpectPlay(HasNote(globalBody,"239 FPS median")&&!HasNote(globalBody,"Waiting on the new multiplier"),"sample recovery");
        steamWatch=watch;
        try{
            InvokeControl(HomeControl("Session status for Example 2"));
            ExpectPlay(resultsOpen&&resultGame==PlayShelf.Key(g)&&HasNote(globalBody,"Reading only   ·   Example 2")&&
                !journal.Runs.Any(),"readable before first archived observation");
            accept(null,"Awaiting paired data");
            ExpectPlay(HasNote(globalBody,"Awaiting paired data")&&!journal.Runs.Any(),"reason refresh without journal write");
            accept("240 FPS median",null);
            var active=timeline.LatestActive(resultGame);
            ExpectPlay(active!=null&&timeline.LatestActive("another")==null,"active filter");
            for(int i=0;i<3;i++){
                active.Point=new PerformancePoint{Scope=TrialOutput.Digest("fixture"),At=active.Started.AddSeconds(i*30),
                    Base=60,Output=240,Target=240,Tail=20,Hit=98,Factor=4};
                ExpectPlay(journal.Add(active,active.Point.At),"record distinct windows");refreshHome();
                if(i==1)ExpectPlay(HasNote(globalBody,"Collecting samples   ·   Example 2")&&
                    journal.ForLaunch(active).Progress.Contains("2 of 3 samples"),"partial progress");
            }
            ExpectPlay(HasNote(globalBody,"Baseline ready   ·   Example 2"),"eligible launch");
            var observed=journal.ForLaunch(active);
            var stamp=active.Seen;
            ExpectPlay(CollectionStatus.Check(active,observed,stamp.AddSeconds(12).AddTicks(-1))==CollectionStatus.Freshness.Current&&
                CollectionStatus.Check(active,observed,stamp.AddSeconds(12))==CollectionStatus.Freshness.Foreground&&
                CollectionStatus.Check(active,observed,stamp.AddTicks(-1))==CollectionStatus.Freshness.Clock,"foreground expiry boundaries");
            active.Seen=observed.Last.AddMinutes(1).AddTicks(-1);
            ExpectPlay(CollectionStatus.Check(active,observed,active.Seen)==CollectionStatus.Freshness.Current,"sample still inside its minute");
            active.Seen=observed.Last.AddMinutes(1);
            var delayed=CollectionStatus.Check(active,observed,active.Seen);
            var paused=CollectionStatus.Describe(active,journal,observed,delayed);
            ExpectPlay(delayed==CollectionStatus.Freshness.OldSample&&paused.Paused&&!paused.Ready&&
                paused.Detail.Contains("Current output is unknown"),"new foreground check cannot validate an old reading");
            active.Seen=stamp.AddSeconds(-13);
            ExpectPlay(observed.Last<active.Seen,"sample precedes last foreground check");
            refreshHome();LayoutForPlay(940,560);
            ExpectPlay(ContainsCopy(globalBody,"Foreground check paused")&&!ContainsCopy(globalBody,"Baseline ready")&&
                ContainsCopy(globalBody,"Current output is unknown")&&ContainsCopy(globalBody,"Encore setting")&&
                journal.ForLaunch(active)==observed,"stale status preserves earlier evidence");
            string shots=Environment.GetEnvironmentVariable("FRAMEDECK_PREVIEWS");
            RenderCheck(view,shots,"Sessions-Freshness-150",940,560,1.5);
            active.Seen=stamp;
            refreshHome();
            ExpectPlay(ContainsCopy(globalBody,"Baseline ready")&&!ContainsCopy(globalBody,"Foreground check paused"),
                "same launch resumes after a fresh check");
            var accepted=journal.EvidenceCheck(observed,now);
            using(var panel=new ReportPreview(new CheckReport(observed,now),()=>accepted(DateTime.UtcNow),true)){
                var save=ActionsIn(panel.Root).Single(b=>Object.Equals(b.Content,"Save text…"));
                ExpectPlay(panel.Recheck()&&save.IsEnabled&&ContainsCopy(panel.Root,"Mean game rate"),"current session export available");
                observed.Mixed=true;
                ExpectPlay(!panel.Recheck()&&!save.IsEnabled&&ContainsCopy(panel.Root,"Session changed")&&
                    !ContainsCopy(panel.Root,"Mean game rate"),"changed evidence withdraws report before saving");
                observed.Mixed=false;
                ExpectPlay(!panel.Recheck()&&!save.IsEnabled,"expired report cannot silently resume");
                RenderCheck(panel.Root,shots,"Session-Expired",610,570,1);
            }
            Console.WriteLine("PASS Sessions expire foreground and sample status independently, recover focus and retire an old report");
            watch.Drives=new[]{@"D:\"};refreshHome();
            ExpectPlay(!HasNote(globalBody,"Baseline ready   ·   Example 2"),"drive scope withdrawn");
            watch.Drives=new[]{@"C:\"};refreshHome();
            timeline.End(active);refreshHome();
            ExpectPlay(!HasNote(globalBody,"Baseline ready   ·   Example 2")&&journal.Runs.Count()==1,"exit preserves only archive");
        }finally{steamWatch=null;}
        Console.WriteLine("PASS Sessions progress before a journal row, partial span, baseline, active filter, drive withdrawal and exit");
        Console.WriteLine("PASS offscreen Play replaces old FPS with current sampling reason and restores the next valid reading");
    }
    void ExercisePickerRefresh(){
        games=Enumerable.Range(1,51).Select(ExampleTitle).ToList();
        var client=games[0];client.Name="Shared Alpha";
        client.Install.Launcher=new LauncherEntry{Store="Epic",Root=client.Root};
        var direct=games[1];direct.Name="Shared Bravo";
        shotAvailable=false;
        bool interacting=false;
        homeQuery="Shared";
        launcherApps=new Dictionary<string,string>();
        PlayHome(()=>interacting);
        // The spotlight follows the top result. Track the card separately and check both actions.
        Func<string,Button[]> actions=name=>ActionsIn(globalBody).Where(b=>AutomationProperties.GetName(b)==name).ToArray();
        var control=actions("Play Shared Bravo").Last();
        var initialSpotlight=HomeControl("Play Shared Bravo");
        var preview=HomeControl("Show Shared Bravo");
        ExpectPlay(control!=null&&control.IsEnabled&&preview!=null&&HomeControl("Open Shared Alpha")==null,"picker starts unavailable");
        int builds=fullPlayBuilds,bindings=reboundPickers;
        var first=new Dictionary<string,string>{{"Steam","fixture"}};
        interacting=true;
        ExpectPlay(AcceptAppRefresh(first,true,DateTime.UtcNow),"unrelated shortcut accepted");
        refreshHome();
        ExpectPlay(control.IsEnabled&&actions("Play Shared Bravo").Last()==control&&HomeControl("Open Steam")!=null&&HomeControl("Play Shared Bravo")==initialSpotlight,
            "unrelated launcher discovery cannot disable direct play under focus");
        interacting=false;refreshHome();
        ExpectPlay(fullPlayBuilds==builds&&reboundPickers==bindings&&HomeControl("Show Shared Bravo")==preview,
            "unrelated shortcut needs no title rebind");
        var linked=new Dictionary<string,string>(first){{"Epic Games","fixture-one"}};
        ExpectPlay(AcceptAppRefresh(linked,true,DateTime.UtcNow),"picker added");
        refreshHome();
        var open=actions("Open Shared Alpha").Last();
        InvokeControl(HomeControl("Show Shared Alpha"));
        var oldPrimary=HomeControl("Open Shared Alpha");
        ExpectPlay(oldPrimary!=open&&oldPrimary.IsEnabled&&actions("Open Shared Alpha").Length==2,
            "separate spotlight and card actions for the same launcher");
        var shown=DescribePlay(client,null,shelf,launcherApps);
        ExpectPlay(open!=null&&open.IsEnabled&&reboundPickers==bindings+1&&fullPlayBuilds==builds&&shown.TargetMatches(linked),
            "only the title that needs this launcher gains Open");
        var moved=new Dictionary<string,string>(first){{"Epic Games","fixture-two"}};
        interacting=true;
        ExpectPlay(!shown.TargetMatches(moved)&&AcceptAppRefresh(moved,true,DateTime.UtcNow),"new file cannot reuse the original action");
        refreshHome();refreshHome();
        var heldActions=actions("Open Shared Alpha");
        ExpectPlay(heldActions.Length==2&&heldActions.Contains(open)&&heldActions.All(x=>!x.IsEnabled)
            &&!ActivePlayButton(oldPrimary),"both current Open actions held and prior spotlight withdrawn");
        ExpectPlay(!open.IsEnabled&&control.IsEnabled&&actions("Play Shared Bravo").Last()==control&&reboundPickers==bindings+1,
            "changed picker alone remains held through repeated refreshes");
        interacting=false;refreshHome();
        var replacement=actions("Open Shared Alpha").Last();
        ExpectPlay(actions("Open Shared Alpha").All(x=>x.IsEnabled)&&!ActivePlayButton(oldPrimary),"only current controls are enabled");
        ExpectPlay(replacement!=null&&replacement!=open&&replacement.IsEnabled&&!ActivePlayButton(open)
            &&reboundPickers==bindings+2&&HomeControl("Show Shared Bravo")==preview,"moved target retires the old button");
        launcherApps["Epic Games"]="FIXTURE-TWO";refreshHome();
        ExpectPlay(actions("Open Shared Alpha").Last()==replacement&&reboundPickers==bindings+2,"case alone keeps a target");
        launcherApps.Remove("Epic Games");refreshHome();
        ExpectPlay(!ActivePlayButton(replacement)&&HomeControl("Open Shared Alpha")==null&&control.IsEnabled
            &&fullPlayBuilds==builds&&reboundPickers==bindings+3,"removed picker cannot retire direct launch");
        homeSearch.Text="Ubisoft Connect";
        ExpectPlay(HomeControl("Reset Play filters")!=null,"no game or app match");
        launcherApps["Ubisoft Connect"]="fixture-client";refreshHome();
        ExpectPlay(HomeControl("Reset Play filters")==null&&HomeControl("Open Ubisoft Connect")!=null,"app-only results replace empty state");
        launcherApps.Remove("Ubisoft Connect");refreshHome();
        ExpectPlay(HomeControl("Reset Play filters")!=null&&fullPlayBuilds==builds,"app removal restores empty state without rebuilding titles");
        homeSearch.Text="Shared";
        direct.OtherGenerator=true;launcherApps["Epic Games"]="fixture-three";refreshHome();
        ExpectPlay(fullPlayBuilds==builds+1&&HomeControl("Play Shared Bravo")==null&&HomeControl("Open Shared Alpha")!=null,
            "concurrent setup conflict takes the full refresh path");
        ExpectPlay(!checkingLaunch&&lastLaunch==default(DateTime),"refresh never dispatches");
        Console.WriteLine("PASS Play shortcut refresh across 51 titles, zero full rebuilds for launcher-only changes, three affected rebinds and conflict fallback");
    }
    void ExerciseAppRefresh(){
        DateTime now=new DateTime(2026,12,19,10,0,0,DateTimeKind.Utc);
        var scope=drives.ToArray();
        ExpectPlay(AppScope(appGeneration,scope)&&!AppScope(appGeneration+1,scope)&&
            !AppScope(appGeneration,scope.Concat(new[]{"fixture"}).ToArray()),"late launcher result scoped to original libraries");
        var old=launcherApps;
        readingApps=autoAppRead=true;appsLoaded=false;
        ReadApps(false);
        ExpectPlay(!autoAppRead,"new library request takes priority over retired background read");
        readingApps=false;
        var steam=HomeControl("Open Steam");
        ExpectPlay(ActiveAppButton(steam),"initial shortcut is attached");
        appsLoaded=true;
        var same=new Dictionary<string,string>{{"Steam","FIXTURE"}};
        ExpectPlay(!AcceptAppRefresh(same,true,now)&&launcherApps==old&&nextAppCheck==now.AddSeconds(90),
            "case-only target change preserves controls and cadence");
        var fresh=new Dictionary<string,string>{{"Steam","changed"},{"Eden","new"}};
        string[] links={"primary","secondary"};
        string one=@"C:\First\Steam.exe",two=@"C:\Second\Steam.exe";
        foreach(var error in new Exception[]{new UnauthorizedAccessException(),new IOException("busy"),
            new System.Runtime.InteropServices.COMException(),new System.Reflection.TargetInvocationException(new IOException("locked"))}){
            foreach(bool resolving in new[]{false,true}){
                bool failed=false;
                try{
                    LaunchPadApps.ResolveKnown("Steam",links,item=>{
                        if(item=="primary"&&resolving)throw error;
                        return item=="primary"?one:two;
                    },target=>{if(target==one)throw error;return true;},true);
                }catch(IOException){failed=true;}
                ExpectPlay(failed,"incomplete discovery cannot choose another target");
            }
        }
        ExpectPlay(LaunchPadApps.ResolveKnown("Steam",links,item=>{
            if(item=="primary")throw new FileNotFoundException();return two;
        },p=>true,true)==two,"missing shortcut does not shadow an available one");
        ExpectPlay(LaunchPadApps.ResolveKnown("Steam",links,item=>item=="primary"?one:two,p=>true,true)==null,
            "two valid targets still require review");
        ExpectPlay(!AcceptAppRefresh(fresh,false,now)&&nextAppCheck==now.AddSeconds(10)&&launcherApps==old,
            "defer refresh while interacting or playing");
        ExpectPlay(!AcceptAppRefresh(null,true,now)&&nextAppCheck==now.AddSeconds(30)&&launcherApps==old,
            "failed discovery preserves previous choices for a retry");
        ExpectPlay(AcceptAppRefresh(fresh,true,now)&&nextAppCheck==now.AddSeconds(90),"accept complete fresh shortcut list");
        refreshHome();
        var eden=HomeControl("Open Eden");
        ExpectPlay(ActiveAppButton(eden)&&!ActiveAppButton(steam),"old controls cannot dispatch after a target change");
        homeSearch.Text="steam";
        ExpectPlay(!ActiveAppButton(eden),"filtered commands cannot dispatch");
        homeSearch.Clear();
        PlayHome();
        ExpectPlay(!ActiveAppButton(eden)&&ActiveAppButton(HomeControl("Open Eden")),"rebuild withdraws detached panel");
        ExpectPlay(AcceptAppRefresh(new Dictionary<string,string>(),true,now),"successful empty discovery clears withdrawn shortcuts");
        refreshHome();
        ExpectPlay(HomeControl("Open Eden")==null&&!readingApps&&!checkingLaunch&&lastLaunch==default(DateTime),"removal without a launch");
        Console.WriteLine("PASS launcher refresh cadence, idle holds, retry, drive scope, removed and detached shortcuts");
    }
    void ExercisePlayReadings(){
        bool held=true;
        PlayHome(()=>held);
        var now=DateTime.UtcNow;
        var receive=playReadings;
        var reports=new[]{
            new RendererMonitor.Reading{Report="120 FPS   ·   3s ago",Notify=true,Session="a"},
            new RendererMonitor.Reading{Report="Last log   /   LSFG"},
            new RendererMonitor.Reading{Report="Recent sample   /   DLSS-G 240 FPS",Notify=true,Session="b"}};
        RendererMonitor.PlayTone tone;
        string details;
        string message=RendererMonitor.PlaySummary(reports,now,out details,out tone);
        ExpectPlay(message.Contains("VODKA")&&message.Contains("Lichii 4×")&&message.Contains("240 FPS")&&
            !message.Contains("LSFG")&&!message.Contains("ago")&&!message.Contains("Recent sample"),"observed renderer reports only");
        OfferPlayReadings(receive,reports,now,TimeSpan.Zero);
        var strip=globalBody.Children.OfType<TextBlock>().Single(x=>x.Text==message);
        var app=HomeControl("Open Steam");
        ExpectPlay(strip.Visibility==Visibility.Collapsed,"no movement during interaction");
        held=false;refreshHome();
        ExpectPlay(strip.Visibility==Visibility.Visible&&AutomationProperties.GetName(strip)==details&&
            strip.Foreground==Muted&&message.Contains("Latest interval")&&
            app==HomeControl("Open Steam"),"accessible report without rebuilding");
        var portable=reports[RendererMonitor.Portable];
        portable.DisplayNote="   ·   Display at check 1920×1080 at 60 Hz";
        portable.Pair=new LichiiStatus.Pair{Band=2,PlayLine="DLSS-G 120 FPS · 2× average over 6 s · 60 real + 60 generated · 4× configured",
            Text="DLSS-G 4× configured · 2× average over 6 s\n120 FPS · 60 real + 60 generated\nMod fixed at 2×. Select Follow game."};
        OfferPlayReadings(receive,reports,now,TimeSpan.Zero);
        ExpectPlay(strip.Foreground==Amber&&strip.Text.Contains("2× average over 6 s")&&!strip.Text.Contains("240 FPS")&&
            strip.Text.Contains("VODKA")&&strip.Text.IndexOf("2× average")<strip.Text.IndexOf("VODKA")&&
            AutomationProperties.GetName(strip).Contains("Follow game")&&AutomationProperties.GetName(strip).Contains("60 Hz")&&
            (string)strip.ToolTip==AutomationProperties.GetName(strip),"prefer measured pair and expose the full hint");
        portable.Pair=new LichiiStatus.Pair{Band=1,PlayLine="60 real FPS · 0 generated over 9 s",Text="0 generated"};
        OfferPlayReadings(receive,reports,now,TimeSpan.Zero);
        ExpectPlay(strip.Foreground==Amber&&strip.Text.Contains("0 generated")&&!AutomationProperties.GetName(strip).Contains("Follow game")&&
            AutomationProperties.GetName(strip).Contains("60 Hz"),
            "no green pause or earlier advice");
        portable.Pair=new LichiiStatus.Pair{Band=4,PlayLine="DLSS-G 240 FPS · 4× throughout over 6 s",
            Text="4× throughout over 6 s\nDisplay at check 1920×1080 at 60 Hz"};
        OfferPlayReadings(receive,reports,now,TimeSpan.Zero);
        string accessible=AutomationProperties.GetName(strip);
        ExpectPlay(strip.Foreground==Green&&strip.Text.Contains("4× throughout")&&!strip.Text.Contains("0 generated")&&
            accessible.Contains("60 Hz")&&accessible.IndexOf("60 Hz")==accessible.LastIndexOf("60 Hz"),
            "positive measurement replaces pause");
        OfferPlayReadings(receive,reports,now,TimeSpan.FromSeconds(-1));
        ExpectPlay(strip.Text==""&&strip.ToolTip==null,"no future sample");
        portable.Pair=null;portable.DisplayNote=null;
        OfferPlayReadings(receive,reports,now,TimeSpan.Zero);
        Console.WriteLine("PASS Play separates a single interval, measured pair and zero generated, with updated accessible hints");
        var window=new RendererMonitor.DisplayWindow(now,TimeSpan.FromSeconds(2),default(DateTime));
        ExpectPlay(!window.Expired(now.AddSeconds(8).AddTicks(-1),TimeSpan.Zero) &&
            window.Expired(now.AddSeconds(8),TimeSpan.Zero) && window.Expired(now,TimeSpan.FromSeconds(8)) &&
            window.Expired(now.AddTicks(-1),TimeSpan.Zero),"wall and elapsed clocks bound renderer age including worker delay");
        var stamped=new RendererMonitor.DisplayWindow(now,TimeSpan.FromSeconds(2),now.AddSeconds(-9));
        ExpectPlay(!stamped.Expired(now,TimeSpan.Zero) && stamped.Expired(now.AddSeconds(1),TimeSpan.Zero) &&
            stamped.Expired(now,TimeSpan.FromSeconds(1)) &&
            new RendererMonitor.DisplayWindow(now,TimeSpan.Zero,now.AddTicks(1)).Expired(now) &&
            new RendererMonitor.DisplayWindow(now,TimeSpan.Zero,now.AddSeconds(-10)).Expired(now),
            "original counter age limits display even after another read");
        reports[0].SourceAt=now.AddSeconds(-7);
        OfferPlayReadings(receive,reports,now,TimeSpan.Zero);
        ExpectPlay(strip.Text!="","valid stamped reading displayed");
        ExpireReadings(now.AddSeconds(3));
        ExpectPlay(strip.Text=="" && strip.ToolTip==null && AutomationProperties.GetName(strip)=="" &&
            readingExpiry!=null && !readingExpiry.Enabled,"combined renderer strip and accessible evidence expire at oldest source");
        OfferPlayReadings(receive,reports,now.AddSeconds(4),TimeSpan.Zero);
        ExpectPlay(strip.Text=="","repeat poll cannot renew old evidence");
        reports[0].SourceAt=default(DateTime);
        OfferPlayReadings(receive,reports,now,TimeSpan.Zero);
        ExpireReadings(now.AddTicks(-1));
        ExpectPlay(strip.Text=="","backward clock withdraws reading");
        OfferPlayReadings(receive,reports,now,TimeSpan.Zero);
        Console.WriteLine("PASS Play renderer evidence withdraws on aging counters, stalled UI clocks, repeated polls and clock reversal");
        held=true;launchCheck=new LaunchCheck(page,null);
        Notify("Keep this warning");
        ExpirePlayReadings(now.AddSeconds(12));
        ExpectPlay(strip.Text==""&&strip.ToolTip==null&&AutomationProperties.GetName(strip)==""&&strip.Visibility==Visibility.Visible,"expired before layout release");
        ExpectPlay(Get<TextBlock>("notice").Text=="Keep this warning","expiry during launch preserves unrelated alert");
        launchCheck=null;Notify("");
        held=false;refreshHome();ExpectPlay(strip.Visibility==Visibility.Collapsed,"release space");
        OfferPlayReadings(receive,reports,now,TimeSpan.Zero);
        OfferPlayReadings(receive,reports,now,TimeSpan.FromSeconds(3));
        ExpectPlay(strip.Text=="","drop delayed sample");
        OfferPlayReadings(receive,reports,now,TimeSpan.Zero);
        OfferPlayReadings(receive,new RendererMonitor.Reading[3],now,TimeSpan.Zero);
        ExpectPlay(strip.Text=="","drop stopped session");
        shelf.SetRemember(false);OfferPlayReadings(receive,reports,now,TimeSpan.Zero);
        ExpectPlay(strip.Text=="","remember opt out");
        shelf.SetRemember(true);PlayHome();OfferPlayReadings(receive,reports,now,TimeSpan.Zero);
        ExpectPlay(!HasNote(globalBody,message)&&strip.Text==""&&!readingRenderers,"discard detached worker result");
        Console.WriteLine("PASS Play reuses recent renderer readings, retires stale sessions and preserves controls and opt out");
    }
    void ExerciseAppSearch(){
        previewPortable=true;
        foreach(string name in new[]{"Lichii","Eden","Switch Home Menu","Americas Launcher","RecompLauncher","Epic Games","Ubisoft Connect","Playnite"})
            launcherApps[name]="fixture";
        refreshHome();
        var expand=HomeControl("All launcher shortcuts");
        var ubisoft=HomeControl("Open Ubisoft Connect");
        var four=HomeControl("Open the selected Lichii 4× library");
        var choose=HomeControl("Choose the Lichii 4× library on Launchers");
        var menu=HomeControl("Open Switch Home Menu in Lichii 4×");
        var stock=HomeControl("Open Switch Home Menu");
        var standard=HomeControl("Open Lichii");
        Func<Button,bool> shown=b=>b!=null&&b.Visibility==Visibility.Visible;
        ExpectPlay(shown(expand)&&!shown(ubisoft)&&shown(four)&&shown(choose)&&!choose.AllowDrop&&
            shown(standard)&&menu!=null&&!shown(menu),"compact launcher limits and visible library choice");
        InvokeControl(expand);
        ExpectPlay(shown(ubisoft)&&shown(menu)&&HomeControl("Collapse launcher shortcuts")==expand,"all apps, stable toggle");
        InvokeControl(expand);
        ExpectPlay(!shown(ubisoft),"return to compact launchers");
        foreach(string term in new[]{"4x","lichii 4×","3080","portable dlss fg"}){
            homeSearch.Text=term;
            ExpectPlay(shown(four)&&!shown(standard)&&!shown(expand)&&!shown(ubisoft),"portable launcher identity "+term);
        }
        homeSearch.Text="stock lichii";
        ExpectPlay(!shown(four)&&shown(standard),"regular Lichii only");
        homeSearch.Text="uplay";
        ExpectPlay(shown(ubisoft)&&!shown(standard)&&!shown(expand),"hidden launcher alias");
        homeSearch.Text="vodka";
        ExpectPlay(shown(HomeControl("Open Americas Launcher"))&&!shown(ubisoft),"GTA renderer alias");
        homeSearch.Text="qlaunch";
        ExpectPlay(shown(stock)&&shown(menu)&&!shown(four)&&playApps.Children.IndexOf(stock)<playApps.Children.IndexOf(menu),
            "generic Home Menu preserves stock first");
        foreach(string term in new[]{"home menu 4x","lichii 4× qlaunch","portable switch home"}){
            homeSearch.Text=term;
            ExpectPlay(!shown(stock)&&shown(menu)&&!shown(four)&&!shown(standard),"portable Home Menu only "+term);
        }
        homeSearch.Text="stock home";
        ExpectPlay(shown(stock)&&!shown(menu),"stock Home Menu only");
        homeSearch.Text="fixture";
        ExpectPlay(!shown(HomeControl("Open Steam"))&&!shown(ubisoft),"shortcut path excluded");
        homeSearch.Text="4x";previewPortable=false;refreshHome();
        ExpectPlay(HomeControl("Open the selected Lichii 4× library")==null&&!ActiveAppButton(menu)&&!ActiveAppButton(choose)&&
            HomeControl("Open Switch Home Menu in Lichii 4×")==null,"withdraw unavailable portable entries");
        Console.WriteLine("PASS portable Home Menu discovery, stock ordering, distinct aliases and removal");
        homeSearch.Clear();
        ExpectPlay(shown(HomeControl("All launcher shortcuts"))&&!shown(HomeControl("Open Ubisoft Connect"))&&
            !checkingLaunch&&!readingApps&&lastLaunch==default(DateTime),"search does not launch or scan");
        Console.WriteLine("PASS Play all apps, compact and filtered shortcuts, portable and standard aliases, withdrawn targets and privacy");
    }
    void ExerciseRefresh(){
        games=games.Take(4).ToList();
        refreshHome();
        var card=HomeControl("Show Example 1");var shot=HomeControl("Show Longshot");
        var hero=HomeControl("Review Longshot");
        ExpectPlay(card!=null&&shot!=null&&hero!=null,"fixture cards");
        shotStatus="New fixture counter";refreshHome();
        ExpectPlay(HomeControl("Show Example 1")==card&&HomeControl("Show Longshot")==shot&&
            HomeControl("Review Longshot")==hero&&HasNote(globalBody,shotStatus),"inline counter keeps buttons and updates details");
        shotReady=false;refreshHome();
        ExpectPlay(HomeControl("Play Longshot")==null&&HomeControl("Open Longshot")!=null&&
            HomeControl("Show Example 1")==card,"new launcher action");
        shotQueued=true;refreshHome();
        ExpectPlay(HomeControl("Status Longshot")!=null&&HomeControl("Open Longshot")==null&&
            HomeControl("Review queued Longshot change")!=null,"pending Longshot change offers status only");
        shotQueued=false;refreshHome();
        ExpectPlay(HomeControl("Open Longshot")!=null&&HomeControl("Open Longshot Launcher")!=null,"finished queue restores launcher");
        shotReady=shotOpen=true;refreshHome();
        ExpectPlay(HomeControl("Status Longshot")!=null&&HomeControl("Open Longshot")==null,"running launcher");
        shotOpen=false;refreshHome();
        var now=DateTime.UtcNow;
        var session=Evidence(null,now,now);
        session.Headline="Measured fixture";session.Detail="Measured sample only";session.Sampled=now;
        SentToStore(null,now,session.RendererPath);
        ExpectPlay(timeline.Match(session,timeline.Probe(games,null),now),"fixture counter");
        refreshHome();shotStatus="Later launcher detail";refreshHome();
        ExpectPlay(HasNote(globalBody,session.Detail)&&!HasNote(globalBody,shotStatus),"counter cannot replace a measured sample");
        var unmanaged=Evidence(null,now,now);
        unmanaged.ApplyCounter("",false,false);
        ExpectPlay(timeline.Match(unmanaged,timeline.Probe(games,null),now),"unmanaged launch");
        refreshHome();shotStatus="New launcher poll";refreshHome();
        ExpectPlay(HomeControl("Session status for Longshot")==null&&HasNote(globalBody,Longshot.CounterHelp)&&
            !HasNote(globalBody,"Waiting for a sample"),"unmanaged Longshot stays on launcher details");
        var managed=Evidence(null,now,now);
        managed.ApplyCounter("",false,true);
        ExpectPlay(timeline.Match(managed,timeline.Probe(games,null),now),"managed warmup");
        refreshHome();
        ExpectPlay(HomeControl("Session status for Longshot")!=null&&HasNote(globalBody,managed.ReadingNote),
            "managed trial waits for first counter");
        var savedGpu=Hardware.Current;
        try{
            InvokeControl(HomeControl("Session status for Longshot"));
            ExpectPlay(HasNote(globalBody,managed.ReadingNote),"managed progress before adapter change");
            Hardware.Current=Hardware.Classify("NVIDIA GeForce RTX 5060");refreshHome();
            ExpectPlay(HasNote(globalBody,Longshot.CounterHelp)&&!HasNote(globalBody,managed.ReadingNote),
                "GPU replacement invalidates collection panel without a new observation");
            InvokeControl(HomeControl("Play"));
            ExpectPlay(HasNote(globalBody,Longshot.CounterHelp)&&HomeControl("Session status for Longshot")==null&&
                CollectionStatus.Describe(managed,journal).Stage=="Launcher session","native card offers CSV fallback");
        }finally{Hardware.Current=savedGpu;}
        var trial=new PerformanceJournal();
        managed.Point=new PerformancePoint{Scope=TrialOutput.Digest("trial"),At=now,Base=60,Output=240,Target=240,Factor=4,Hit=-1,Counter=true};
        ExpectPlay(trial.Add(managed,now),"Longshot first 4x observation");
        managed.Point.At=now.AddSeconds(8);managed.Point.Factor=2;managed.Point.Output=120;
        managed.ApplyCounter("120 FPS · 2× applied · 2 presented\nSelect Follow game.",true);
        ExpectPlay(trial.Add(managed,managed.Point.At),"Longshot 4x to 2x");
        var mixed=CollectionStatus.Describe(managed,trial);
        ExpectPlay(mixed.Paused&&mixed.Detail.Contains("Follow game")&&mixed.Detail.Contains("mixed"),"override survives mixed state");
        managed.ApplyCounter("MFG changes pending.",false);
        ExpectPlay(CollectionStatus.Describe(managed,trial).Detail.Contains("pending"),"pending after mixed launch");
        Console.WriteLine("PASS Longshot managed warmup, unmanaged and RTX 5060 fallback, 4x to 2x mixed override and pending status");
        timeline.Clear();refreshHome();featured=null;
        card=HomeControl("Show Example 1");ExpectPlay(card!=null,"grid restored after visiting Sessions");
        var g=games[0];var b=games[1];
        played=Evidence(g,now,now);refreshHome();
        var first=HomeControl("Review Example 1");
        refreshHome();
        ExpectPlay(first!=null&&HomeControl("Review Example 1")==first&&HomeControl("Show Example 1")==card,
            "one spotlight refresh per switch");
        played=Evidence(b,now,now);refreshHome();
        ExpectPlay(HomeControl("Review Example 2")!=null&&HomeControl("Show Example 1")==card,"foreground switch retains cards");
        homeSearch.Text="Example";homeSearch.Text="Example "+g.AppId;
        ExpectPlay(HomeControl("Show Example 1")==card&&HomeControl("Show Example 2")==null,"search refines in place");
        played=null;refreshHome();
        ExpectPlay(HomeControl("Review Example 1")!=null,"search selection survives foreground change");
        homeSearch.Clear();shelf.Record(PlayShelf.Key(b),now);refreshHome();
        var order=ActionsIn(globalBody).Select(x=>AutomationProperties.GetName(x)).Where(x=>x.StartsWith("Show ")).ToArray();
        ExpectPlay(order.Length==5&&order.Distinct().Count()==5&&order.First()=="Show Example 2"&&
            HomeControl("Show Example 1")==card,"reorder without duplicates");
        InvokeControl(card);
        g.Scaling.Target=144;refreshHome();
        ExpectPlay(HomeControl("Show Example 1")==card&&HasNote(globalBody,"LSFG  ·  144 target"),"updated in-place target");
        g.Scaling.Issue="Scaling paused for this fixture";refreshHome();
        ExpectPlay(HomeControl("Play Example 1")==null&&HasNote(globalBody,g.Scaling.Issue),"withdraw outdated Play");
        g.Scaling.Issue="";g.FGState=FgSetting.Saved;refreshHome();
        ExpectPlay(HomeControl("Play Example 1")==null&&HasNote(globalBody,"Two generation paths"),"conflict disables launch");
        g.FGState=FgSetting.Unchecked;refreshHome();
        var restored=HomeControl("Show Example 1");
        ExpectPlay(HomeControl("Play Example 1")!=null,"clear conflict");
        g.Install.Build="updated";refreshHome();
        ExpectPlay(HomeControl("Show Example 1")!=restored&&HomeControl("Show Example 1")!=null,"build changed in place");
        var oldRow=new PlayRow(this,g,null);
        g.Root=g.Install.Root=@"C:\Fixture\Moved";var moved=new PlayRow(this,g,null,oldRow);
        ExpectPlay(moved.Key!=oldRow.Key&&moved.Build!=oldRow.Build&&moved.Build==g.Install.Key&&moved.Key==PlayShelf.Key(g),
            "fresh identity after move");
        g.Install=null;var gone=new PlayRow(this,g,null,moved);
        ExpectPlay(gone.Key==null&&gone.Build==null,"offline install clears digests");
        ExpectPlay(!probePending&&!shotPending&&!readingApps&&steamWatch==null&&lastLaunch==default(DateTime),"offscreen only");
        Console.WriteLine("PASS Play offscreen counter and sample precedence, stable cards, search, recent order, action, conflict and identity changes");
    }
    static void ExercisePlayKeys(){
        foreach(bool search in new[]{true,false}){
            ExpectPlay(ConsumePlayRepeat(System.Windows.Input.Key.Enter,true,search)&&
                !ConsumePlayRepeat(System.Windows.Input.Key.Enter,false,search),"held Enter cannot activate the new target");
            ExpectPlay(!ConsumePlayRepeat(System.Windows.Input.Key.Down,true,search)&&
                !ConsumePlayRepeat(System.Windows.Input.Key.Space,false,search),"arrow repeat and fresh Space remain available");
        }
        ExpectPlay(ConsumePlayRepeat(System.Windows.Input.Key.Space,true,false)&&
            !ConsumePlayRepeat(System.Windows.Input.Key.Space,true,true),"space repeat preserved only for typing");
        var cards=Enumerable.Range(0,PlayBatch).Select(i=>new PlayTile()).ToList();
        ExpectPlay(PreviewTarget(cards,0)==cards[0]&&PreviewTarget(cards,8)==cards[8]&&
            PreviewTarget(cards,-1)==null,"search, same slot, and non-card focus");
        cards.RemoveRange(6,PlayBatch-6);
        ExpectPlay(PreviewTarget(cards,11)==cards[5],"short final page clamps preview");
        cards.Clear();
        ExpectPlay(PreviewTarget(cards,0)==null,"empty results have no preview");
        Console.WriteLine("PASS Play held activation keys, search spaces and compact final-page preview");
    }
    void ExerciseCompactReasons(){
        LayoutForPlay(940,560);
        var game=games[1];
        game.Incomplete=true;
        PlayHome();
        homeSearch.Text="Some files unreadable";
        var review=ActionsIn(globalBody).Single(b=>AutomationProperties.GetName(b)=="Review "+game.Name&&
            AutomationProperties.GetItemStatus(b)=="Some files unreadable");
        var preview=HomeControl("Show "+game.Name);
        ExpectPlay(shortHome&&review.IsEnabled&&preview!=null&&HomeControl("Play "+game.Name)==null&&
            AutomationProperties.GetHelpText(preview).Contains("could not read")&&
            AutomationProperties.GetItemStatus(HomeControl("Output check for "+game.Name)).Contains("Review game files"),
            "compact card pairs readable cause and review action with accessible details");
        game.Incomplete=false;refreshHome();
        ExpectPlay(HomeControl("Show "+game.Name)==null&&lastLaunch==default(DateTime),"retire resolved card reason from search");
        homeSearch.Text=game.Name;
        ExpectPlay(HomeControl("Play "+game.Name)!=null,"normal action after the scan clears the issue");
        Console.WriteLine("PASS compact Play card cause, action, accessibility and resolved diagnosis");
    }
    void ExerciseSteamConflictCard(){
        var game=games[1];game.Ambiguous=true;refreshHome();
        homeSearch.Text=game.Name;
        var preview=HomeControl("Show "+game.Name);
        var check=HomeControl("Output check for "+game.Name);
        ExpectPlay(AutomationProperties.GetItemStatus(check).Contains("Identify install"),"ordinary path ambiguity");
        ExpectPlay(HasNote(globalBody,"Install path unclear"),"specific install path diagnosis");
        // Same installation, same ambiguity bit, different cause.
        game.Info.DuplicateRecord=true;refreshHome();
        var help=AutomationProperties.GetHelpText(preview);
        ExpectPlay(HomeControl("Show "+game.Name)==preview&&HomeControl("Play "+game.Name)==null&&
            AutomationProperties.GetItemStatus(check).Contains("Check Steam library")&&
            HasNote(globalBody,"Steam records conflict")&&
            help.Contains("launch record")&&help.Contains("rescan")&&HasNote(globalBody,help),
            "Steam metadata conflict replaces generic card and spotlight guidance");
        var stale=DescribePlay(game,WatchNotice.BuildChanged,shelf,launcherApps);
        ExpectPlay(!stale.CanLaunch&&stale.Suggestion==null&&stale.Title=="Game updated","update hold takes precedence");
        homeSearch.Text="launch record";
        ExpectPlay(HomeControl("Show "+game.Name)==preview,"metadata guidance searchable");
        game.Info.DuplicateRecord=false;refreshHome();
        ExpectPlay(HomeControl("Show "+game.Name)==null,"obsolete metadata guidance removed from search");
        homeSearch.Text=game.Name;
        ExpectPlay(HomeControl("Play "+game.Name)==null&&lastLaunch==default(DateTime),"path ambiguity still held");
        Console.WriteLine("PASS Play conflicting Steam metadata, accessible guidance, search refresh and update hold");
    }
    void ExercisePlayPaging(){
        games=Enumerable.Range(1,90).Select(ExampleTitle).ToList();
        bool held=false;
        LayoutForPlay(940,560);
        PlayHome(()=>held);
        homeSearch.Text="Example";
        LayoutForPlay(940,560);
        var back=HomeControl("Previous game page");
        var forward=HomeControl("Next game page");
        ExpectPlay(!back.IsEnabled&&forward.IsEnabled&&AutomationProperties.GetItemStatus(forward)=="Page 1 of 8, 1–12 of 90 games"&&
            AutomationProperties.GetAcceleratorKey(forward)=="Page Down","first page status and shortcut");
        ExpectPlay(forward.TranslatePoint(new Point(forward.ActualWidth,0),view).X<=940&&
            Math.Abs(back.TranslatePoint(new Point(),view).Y-HomeControl("All").TranslatePoint(new Point(),view).Y)<5,"compact inline pager");
        ExpectPlay(PlayPageStep(System.Windows.Input.Key.PageDown,System.Windows.Input.ModifierKeys.None)==1&&
            PlayPageStep(System.Windows.Input.Key.PageUp,System.Windows.Input.ModifierKeys.None)==-1&&
            PlayPageStep(System.Windows.Input.Key.PageUp,System.Windows.Input.ModifierKeys.Control)==0&&
            PlayPageStep(System.Windows.Input.Key.Enter,System.Windows.Input.ModifierKeys.None)==0,"page keys only");
        held=true;games[88].OtherGenerator=true;refreshHome();
        for(int i=1;i<8;i++)InvokeControl(forward);
        ExpectPlay(homeOffset==84&&!forward.IsEnabled&&!HomeControl("Next").IsEnabled&&back.IsEnabled&&
            AutomationProperties.GetItemStatus(back)=="Page 8 of 8, 85–90 of 90 games","short final page, both pagers");
        ExpectPlay(AutomationProperties.GetItemStatus(HomeControl("Play Example 89"))=="Setup changed"&&
            !HomeControl("Play Example 89").IsEnabled,"newly visible game retains setup hold");
        var last=ActionsIn(globalBody).Last(b=>AutomationProperties.GetName(b).StartsWith("Show Example "));
        ExpectPlay(ActivePlayButton(last),"compact last page has an active preview");
        last.IsEnabled=false;
        last.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,last));
        ExpectPlay(!ActivePlayButton(last)&&featured==null,"disabled preview cannot select another title");
        last.IsEnabled=true;
        InvokeControl(back);ExpectPlay(homeOffset==72&&forward.IsEnabled,"previous page");
        InvokeControl(last);
        ExpectPlay(!ActivePlayButton(last)&&featured==null,"retired preview cannot change the spotlight");
        homeSearch.Text="nothing here";
        ExpectPlay(HomeControl("Reset Play filters")!=null&&homeOffset==0,"empty filter resets final page");
        homeSearch.Text="Example 90";
        ExpectPlay(homeOffset==0&&((FrameworkElement)forward.Parent).Visibility==Visibility.Collapsed&&
            lastLaunch==default(DateTime)&&!timeline.Waiting,"narrowed results reset and hide pager without launching");
        var retired=homeSearch;
        var oldPinned=HomeControl("Pinned");
        homeStore="Missing";
        homeSearch.Text="Example 3";
        var oldReveal=HomeControl("Reveal exact title in All");
        ExpectPlay(oldReveal.Visibility==Visibility.Visible,"old view shows exact title recovery");
        homeStore=null;
        PlayHome();
        homeSearch.Text="Example";
        InvokeControl(HomeControl("Next game page"));
        retired.Text="Example 3";
        InvokeControl(oldPinned);
        ExpectPlay(homeGroup==0&&homeOffset==PlayBatch,"detached filter cannot move the active page");
        InvokeControl(oldReveal);
        ExpectPlay(homeGroup==0&&homeOffset==PlayBatch,"detached title recovery cannot reset the active page");
        ExpectPlay(homeSearch!=retired&&homeQuery=="Example"&&homeOffset==PlayBatch&&lastLaunch==default(DateTime),
            "late text from a retired search cannot reset the replacement page");
        InvokeControl(HomeControl("Pinned"));
        homeSearch.Text="no matching fixture";
        InvokeControl(HomeControl("Reset Play filters"));
        ExpectPlay(homeSearch.Text==""&&homeQuery==""&&homeGroup==0&&homeOffset==0&&
            homeStore==null&&HomeControl("Next game page").IsEnabled&&lastLaunch==default(DateTime),
            "reset with a query returns directly to the first unfiltered page");
        Console.WriteLine("PASS Play detached filter controls and empty search reset");
        Console.WriteLine("PASS Play compact paging, shortcuts, final range, off-page holds and search reset");
    }
    void ExercisePlay(){
        ExpectPlay(page==PlayPage&&HomeControl("Show Longshot")!=null,"launcher integrated");
        LayoutForPlay(940,560);
        var g=games[0];
        ExpectPlay(shortHome&&HomeControl("Show Example 1")!=null,"short view");
        var artButton=HomeControl("Show Example 1");
        InvokeControl(HomeControl("Hide spotlight for more games"));
        ExpectPlay(gridOnly&&HomeControl("Show spotlight")!=null&&HomeControl("Show Example 1")==artButton,"grid mode retains the current results");
        InvokeControl(artButton);
        ExpectPlay(!gridOnly&&HomeControl("Review Example 1")!=null&&lastLaunch==default(DateTime),"restore spotlight without launching");
        var button=HomeControl("Play Example 1");
        ExpectPlay(button!=null&&button.TranslatePoint(new Point(0,button.ActualHeight),view).Y<550,"first row visible");
        var oldReview=HomeControl("Review Example 1");
        var oldPin=HomeControl("Pin Example 1");
        int withSpotlight=ActionsIn(globalBody).Count();
        InvokeControl(HomeControl("Hide spotlight for more games"));
        int skippedButtons=withSpotlight-ActionsIn(globalBody).Count();
        ExpectPlay(skippedButtons>=4&&HomeControl("Review Example 1")==null&&HomeControl("Show Example 1")==artButton,
            "hiding spotlight retires its controls without losing cards");
        InvokeControl(oldReview);InvokeControl(oldPin);
        ExpectPlay(page==PlayPage&&gridOnly&&!shelf.Pinned(PlayShelf.Key(g)),"retired spotlight actions are inert");
        homeSearch.Text="Example 2";
        ExpectPlay(HomeControl("Show Example 2")!=null&&HomeControl("Review Example 2")==null,"collapsed search skips spotlight");
        PlayHome();
        ExpectPlay(gridOnly&&HomeControl("Review Example 2")==null,"collapsed rebuild skips spotlight");
        InvokeControl(HomeControl("Show spotlight"));
        ExpectPlay(HomeControl("Review Example 2")!=null&&HomeControl("Review Example 1")==null&&lastLaunch==default(DateTime),
            "reopen uses current search without dispatch");
        homeSearch.Clear();
        InvokeControl(HomeControl("Show Example 1"));
        Console.WriteLine("PASS Play skips "+skippedButtons+" spotlight buttons while folded and restores the current search without launch");
        InvokeControl(HomeControl("Pin Example 1"));
        InvokeControl(HomeControl("Pinned"));
        ExpectPlay(HomeControl("Show Example 1")!=null&&HomeControl("Show Longshot")==null,"pin filter");
        homeSearch.Text="not in library";
        ExpectPlay(HomeControl("Show Example 1")==null,"empty search");
        homeSearch.Clear();InvokeControl(HomeControl("All"));
        var launchTime=DateTime.UtcNow;
        SentToStore(g,launchTime);
        ClearPlay(false);
        ExpectPlay(timeline.Waiting,"clear recents retains launch check");
        ExpectPlay(ActionsIn(globalBody).Where(b=>AutomationProperties.GetName(b)=="Play Example 1").Count(b=>!b.IsEnabled)==2,
            "pending disables card and primary");
        timeline.Expire(launchTime.AddMinutes(2));refreshHome();
        ExpectPlay(!HomeControl("Play Example 1").IsEnabled,"late duplicate held");
        InvokeControl(HomeControl("Check launch again for Example 1 on Steam"));
        ExpectPlay(timeline.Waiting&&lastLaunch==default(DateTime)&&!checkingLaunch,"observation only retry");
        InvokeControl(HomeControl("Dismiss launch check for Example 1 on Steam"));
        ExpectPlay(HomeControl("Play Example 1").IsEnabled&&lastLaunch==default(DateTime)&&!timeline.Waiting,"dismiss does not launch");
        featured=null;var firstSeen=Evidence(g,launchTime,launchTime);var other=Evidence(games[1],launchTime.AddSeconds(1),launchTime.AddSeconds(1));
        played=firstSeen;refreshHome();ExpectPlay(HomeControl("Review Example 1")!=null,"initial spotlight");
        played=other;refreshHome();ExpectPlay(HomeControl("Review Example 2")!=null,"switch to second game");
        played=firstSeen;refreshHome();ExpectPlay(HomeControl("Review Example 1")!=null,"return to previous game without a recents write");
        InvokeControl(HomeControl("Show Example 1"));
        played=other;refreshHome();ExpectPlay(HomeControl("Review Example 1")!=null,"manual selection wins");
        played=null;featured=null;PlayHome();
        Console.WriteLine("PASS Play offscreen delayed handoff, recheck without relaunch, dismiss and duplicate guard");
        var item=DescribePlay(g,WatchNotice.BuildChanged,shelf,launcherApps);
        ExpectPlay(!item.CanLaunch&&item.Review,"stale build held");
        var originalSetting=g.FGState;g.FGState=FgSetting.Saved;
        item=DescribePlay(g,null,shelf,launcherApps);
        ExpectPlay(!item.CanLaunch&&item.Review&&item.Title=="Two generation paths","conflict");
        g.FGState=originalSetting;
        var picker=ExampleTitle(41);
        picker.Install.Launcher=new LauncherEntry{Store="Epic",Root=picker.Root};
        launcherApps["Epic Games"]="fixture";
        item=DescribePlay(picker,null,shelf,launcherApps);
        ExpectPlay(!item.Direct&&item.CanLaunch&&item.Action=="Open","picker distinct from play");
        LayoutForPlay(1240,804);ExpectPlay(!shortHome,"normal view");
        InvokeControl(HomeControl("Next"));
        ExpectPlay(homeOffset==12&&HomeControl("Previous").IsEnabled,"pagination");
        InvokeControl(HomeControl("Previous"));
        InvokeControl(HomeControl("Sessions"));
        ExpectPlay(resultsOpen&&HomeControl("Compare CSV")!=null,"empty history page");
        var portableBatch=new RendererMonitor.Reading{Session="private",Intervals=new[]{
            new LichiiStatus.Window{End=4,Seconds=4,Real=120,Shown=480,Four=120,Configured=4},
            new LichiiStatus.Window{End=7,Seconds=3,Real=180,Shown=720,Four=180,Configured=4}}};
        var observed=DateTime.UtcNow.AddMinutes(1); // Beyond the ClearPlay suppression window above.
        measuredFour.Observe(portableBatch,observed);refreshHome();LayoutForPlay(940,560);
        var staleClear=HomeControl("Clear sample");
        ExpectPlay(staleClear!=null&&HomeControl("Renderer report")!=null&&!journal.Runs.Any()&&
            HasNote(globalBody,measuredFour.Recap)&&measuredFour.Recap.Contains("171.4 FPS")&&measuredFour.Recap.Contains("4 s below 59.4")&&
            !measuredFour.Recap.Contains("private"),"anonymous renderer sample without a journal row");
        measuredFour.Expire(observed.AddSeconds(12));refreshHome();
        ExpectPlay(HomeControl("Clear sample")==staleClear,"sample stable after active chart expires");
        captures=FrameReportTests.SampleSet();PlayHome();LayoutForPlay(940,560);
        ExpectPlay(HomeControl("Open set")!=null&&!journal.Runs.Any(),"CSV card separate from automatic history");
        inventoryLoaded=false;Navigate(PlayPage);
        InvokeControl(HomeControl("Sessions"));
        ExpectPlay(HomeControl("Open set")!=null&&HomeControl("Compare CSV")!=null,"no library required for retained set");
        InvokeControl(HomeControl("Clear set"));ExpectPlay(captures==null&&HomeControl("Open set")==null,"forget manual set");
        inventoryLoaded=true;captures=FrameReportTests.SampleSet();PlayHome();
        for(int i=0;i<8;i++){
            var sample=PerformanceJournalTests.Fixture(PlayShelf.Key(games[i==7?1:0]),i,0,221);
            journal.Add(sample,sample.Point.At);
        }
        refreshHome();LayoutForPlay(940,560);
        OpenResults(null,true);LayoutForPlay(940,560);
        var recapButton=HomeControl("Clear sample");
        ExpectPlay(recapButton!=null&&recapButton.TranslatePoint(new Point(),view).Y<400&&
            recapButton.TranslatePoint(new Point(),view).Y<HomeControl("Open set").TranslatePoint(new Point(),view).Y&&
            recapButton.TranslatePoint(new Point(),view).Y<HomeControl("Sessions for Example 2").TranslatePoint(new Point(),view).Y,
            "tray recap precedes populated history and retained CSV");
        OpenResults(null);LayoutForPlay(940,560);
        ExpectPlay(HomeControl("Clear sample").TranslatePoint(new Point(),view).Y>
            HomeControl("Sessions for Example 2").TranslatePoint(new Point(),view).Y,"normal Sessions order restored");
        var titleButton=HomeControl("Sessions for Example 2");
        var repeated=reviewTargets[PlayShelf.Key(games[0])];
        var separate=reviewTargets[PlayShelf.Key(games[1])];
        int oldRepeated=repeated.Inspections,oldSeparate=separate.Inspections;
        for(int paint=0;paint<8;paint++)refreshHome();
        ExpectPlay(repeated.Inspections-oldRepeated==8&&separate.Inspections-oldSeparate==8&&
            journal.Runs.Take(ResultPageSize).Count(r=>r.GameKey==repeated.Key)==5,
            "one check per visible installation per refresh, never reused across refreshes");
        Console.WriteLine("PASS Eight refreshes of six session cards made 16 installation checks for two distinct games");
        var update=PerformanceJournalTests.Fixture(PlayShelf.Key(games[1]),7,1,224);
        journal.Add(update,update.Point.At);refreshHome();
        ExpectPlay(titleButton!=null&&HomeControl("Sessions for Example 2")==titleButton,"live updates keep focus targets");
        InvokeControl(HomeControl("Sessions for Example 1"));
        ExpectPlay(resultGame==PlayShelf.Key(g)&&HomeControl("Sessions for Example 2")==null&&HomeControl("Open set")==null,"filtered session history");
        InvokeControl(staleClear);
        ExpectPlay(HomeControl("Clear sample")==null&&measuredFour.Recap!=null&&!HasNote(globalBody,measuredFour.Recap),"detached clear ignored and sample excluded from title history");
        InvokeControl(HomeControl("Next"));ExpectPlay(resultOffset==6,"session paging");
        InvokeControl(titleButton);
        ExpectPlay(resultGame==PlayShelf.Key(g)&&resultOffset==6,"retired session title cannot replace a paged selection");
        InvokeControl(HomeControl("All games"));ExpectPlay(resultGame==null,"all session records");
        var portableClear=HomeControl("Clear sample");
        launchCheck=new LaunchCheck(page,null);InvokeControl(portableClear);launchCheck=null;
        ExpectPlay(measuredFour.Recap!=null&&HasNote(globalBody,measuredFour.Recap),"guard sample during launch");
        var kept=HomeControl("Sessions for Example 2");
        int otherProbe=playGeneration,portableProbe=portableGeneration;
        var beforeTick=measuredFour.Recap;
        portableBatch.Session="new renderer";
        measuredFour.Observe(portableBatch,observed.AddSeconds(15));
        ExpectPlay(beforeTick!=measuredFour.Recap,"new sample between display ticks");
        InvokeControl(portableClear);
        ExpectPlay(playGeneration==otherProbe&&portableGeneration!=portableProbe,"only portable in-flight readings are invalidated");
        ExpectPlay(measuredFour.Recap==null&&HomeControl("Clear sample")==null&&journal.Runs.Count()==8&&
            kept!=null&&HomeControl("Sessions for Example 2")==kept&&HomeControl("Open set")!=null,"clear only the portable sample");
        Console.WriteLine("PASS Sessions anonymous Lichii sample, empty journal, expiry, filter, detached actions and selective clear");
        InvokeControl(HomeControl("Play"));ExpectPlay(!resultsOpen&&HomeControl("Sessions")!=null,"sessions back to Play");
        InvokeControl(kept);
        ExpectPlay(!resultsOpen&&HomeControl("Sessions")!=null,"retired session title cannot reopen history");
        InvokeControl(HomeControl("Show Example 1"));
        ExpectPlay(HomeControl("View sessions for Example 1")!=null&&HomeControl("Compare sessions for Example 1")==null,
            "short launches do not promise a comparison");
        for(int launch=5;launch<=6;launch++)for(int point=1;point<=2;point++){
            var extra=PerformanceJournalTests.Fixture(PlayShelf.Key(g),launch,point,221);
            ExpectPlay(journal.Add(extra,extra.Point.At),"qualify matching launches");
        }
        refreshHome();LayoutForPlay(940,560);
        ExpectPlay(HomeControl("View sessions for Example 1")==null,"fresh matching history enables comparison");
        InvokeControl(HomeControl("Compare sessions for Example 1"));
        ExpectPlay(resultsOpen&&resultGame==PlayShelf.Key(g),"featured game history link");
        InvokeControl(HomeControl("Play"));
        ClearPlay(false);
        ExpectPlay(journal.Runs.Count()==8&&shelf.Remember,"clearing recents preserves summaries");
        ExpectPlay(SaveResults(true),"save opt in");ClearPlay(true);
        ExpectPlay(!journal.Persistent&&!journal.Runs.Any()&&captures==null,"erase stored summaries and CSV set");
        using(var sessionView=new Deck(Home,true))sessionView.SessionLinkFixture();
        using(var reopened=new Deck(Home,true)){
            reopened.shelf=null;reopened.LoadShelf();
            ExpectPlay(!reopened.shelf.Remember,"disabled after restart");
            reopened.ClearPlay(true);
            ExpectPlay(reopened.shelf.Remember&&!reopened.journal.Persistent&&reopened.SaveResults(true),"renew opt in after restart");
            reopened.ClearPlay(true);
        }
        ClearPlay(true);
        journal.Add(update,update.Point.At);
        ExpectPlay(SaveResults(true),"enabled archive before failed erase");
        using(File.Open(Path.Combine(Home,"performance-v1.txt"),FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
            ClearPlay(true);
            ExpectPlay(resultsLocked&&!shelf.Remember&&!journal.Runs.Any()&&!PlayShelf.Load(Home).Remember,"opt out even if archive locked");
        }
        ClearPlay(true);
        ExpectPlay(!shelf.Remember&&!PlayShelf.Load(Home).Remember,"locked erase prevents immediate re-enable");
        using(var retry=new Deck(Home,true)){
            retry.shelf=null;retry.LoadShelf();retry.ClearPlay(true);
            ExpectPlay(!retry.shelf.Remember&&retry.resultsLocked&&!retry.journal.Runs.Any(),"cannot revive unerased archive");
        }
        using(var later=new Deck(Home,true)){
            later.shelf=null;later.LoadShelf();
            ExpectPlay(!later.shelf.Remember&&!later.journal.Persistent&&!later.journal.Runs.Any(),"no silent opt in on second restart");
            later.OpenResults(null);later.LayoutForPlay(940,560);
            var cleanupReviewFile=later.HomeControl("Review file…");
            ExpectPlay(cleanupReviewFile!=null&&cleanupReviewFile.IsEnabled&&cleanupReviewFile.Focusable,"history cleanup reachable while remembering off");
            bool cleanupShown=false;
            string cleanupSavedPath=Path.Combine(Home,"performance-v1.txt");
            var cleanupBefore=File.ReadAllText(cleanupSavedPath);
            Func<bool> cleanupAttached=()=>later.resultsOpen&&later.globalBody.IsAncestorOf(cleanupReviewFile);
            ExpectPlay(!later.ReviewHistoryFile(cleanupAttached,s=>{cleanupShown=s.Contains("1 summary");return false;})&&cleanupShown&&
                File.ReadAllText(cleanupSavedPath)==cleanupBefore&&!later.journal.Runs.Any(),"cancel review leaves hidden history intact");
            ExpectPlay(!later.ReviewHistoryFile(cleanupAttached,s=>{later.CloseResults();return true;})&&File.ReadAllText(cleanupSavedPath)==cleanupBefore,
                "detached consent cannot erase");
            later.OpenResults(null);later.LayoutForPlay(1240,804);
            cleanupReviewFile=later.HomeControl("Review file…");
            ExpectPlay(later.ReviewHistoryFile(cleanupAttached,s=>true)&&!later.shelf.Remember&&!later.journal.Persistent&&
                !later.journal.Runs.Any()&&!PlayShelf.Load(Home).Remember,"review resolves incomplete erasure without enabling collection");
            var cleanupAfter=new PerformanceJournal();cleanupAfter.Load(Home,false);
            ExpectPlay(!cleanupAfter.Persistent&&!cleanupAfter.Runs.Any(),"cleanup compatible with off state");
            Console.WriteLine("PASS Sessions cleanup preview, cancel, stale dialog and explicit erase keep collection off");
        }
        Console.WriteLine("PASS Sessions offscreen WPF empty state, automatic refresh, compact view, title filter, previous launches and back navigation");
        ExpectPlay(!probePending&&!shotPending&&!readingApps&&steamWatch==null,"isolated");
        Console.WriteLine("PASS Play offscreen WPF navigation, compact actions, pin, filters, launch guards, picker, health conflicts and paging");
    }
    void ExerciseDisplayKeys(){
        var game=ExampleTitle(100);
        var prior=DisplayKey(game);
        var before=new PlayRow(this,game,null);
        game.FGState=FgSetting.Conflict;
        var changed=new HealthEntry(this,game,DateTime.UtcNow);
        ExpectPlay(DisplayKey(game)==prior&&!before.Matches(game,null)&&changed.Setup.Group==SetupGroup.Review&&
            Object.ReferenceEquals(before.Key,changed.Row.Key),"reuse display keys only");
        Action verify=delegate{
            var next=DisplayKey(game);
            ExpectPlay(next!=prior&&next.Key==PlayShelf.Key(game)&&next.Build==(game.Install==null?null:game.Install.Key),
                "identity agrees with fresh digest");
            prior=next;
        };
        game.Install.Build="2";verify();
        game.Install.Id="different";verify();
        game.AppId=game.Install.Id;verify();
        game.Install.Root=@"C:\Fixture\Another";verify();
        game.Root=game.Install.Root;verify();
        game.Install.Launcher=new LauncherEntry{Store="Epic",Root=game.Root};verify();
        game.Install=null;verify();
        game=ExampleTitle(100);verify();
        var second=ExampleTitle(100);
        ExpectPlay(DisplayKey(second)!=prior&&DisplayKey(second).Key==prior.Key,"distinct records never share a slot");
        Console.WriteLine("PASS display identity reuse and invalidation on root, store, build, ID, record and removal");
    }
    internal static string ProfileProbe(Game game,Lossless.SurveyCache cache,bool hashOnly=false){
        if(hashOnly)return ScalingStamp();
        var before=new LaunchProfiles(cache);
        before.Check(game,null);
        return before.Stamp;
    }
    internal static void CheckFixtureDispatch(Game game,string home,Action afterCheck) {
        using(var ticket=new StoreTicket(StoreAdapter.Steam,game)) {
            var command=new System.Diagnostics.ProcessStartInfo(GamePlay.Route(game)){UseShellExecute=true};
            ticket.Recheck(game);
            var proof=new DispatchProof(game,home,new LaunchProfiles(),ticket);
            afterCheck();
            proof.Verify(game,home,command);
        }
    }
    static void PreviewIndexTests(string home){
        var dir=Directory.CreateDirectory(Path.Combine(home,"Index")).FullName;
        var now=DateTime.UtcNow;
        var key=IndexPreview.Scope(dir,new[]{@"C:\"},true);
        var g=ExampleTitle(28);
        var old=ExampleTitle(29);old.Deferred=true;
        var missing=ExampleTitle(30);missing.Incomplete=true;
        IndexPreview.Save(dir,key,new[]{g,g,old,missing},now);
        var names=IndexPreview.Read(dir,key,now);
        ExpectPlay(names!=null&&names.SequenceEqual(new[]{g.Name}),"bounded names only");
        var run=new ScanRun();run.AllowStart();run.Cached(names);
        ExpectPlay(run.Read().Cached.Length==1&&run.Read().Choices==null,"cached titles have no launch authority");
        run.RetireCache();ExpectPlay(run.Read().Cached.Length==0,"cache retired after refresh");
        ExpectPlay(IndexPreview.Read(dir,key,now.AddDays(3))==null&&IndexPreview.Read(dir,key,now.AddMinutes(-1))==null&&
            IndexPreview.Read(dir,IndexPreview.Scope(dir,new[]{@"D:\"},true),now)==null&&
            IndexPreview.Read(dir,IndexPreview.Scope(dir,new[]{@"C:\"},false),now)==null,"scope and expiry invalidate preview");
        var file=Path.Combine(dir,IndexPreview.FileName);
        File.WriteAllText(file,"bad data");
        ExpectPlay(IndexPreview.Read(dir,key,now)==null,"corrupt preview ignored");
        var shelf=new PlayShelf();shelf.SetRemember(false);shelf.Save(dir);IndexPreview.Clear(dir);
        IndexPreview.Save(dir,key,new[]{g},now);
        ExpectPlay(!File.Exists(file),"opt-out never repopulates");
        g.Root=g.Install.Root=dir;g.Exe=Path.Combine(dir,"Preview.exe");
        File.WriteAllText(g.Exe,"first");
        var proof=new DispatchProof(g,dir,new LaunchProfiles(),new StoreTicket(StoreAdapter.Steam,g));
        File.WriteAllText(g.Exe,"changed renderer");
        bool refused=false;
        try{proof.Verify(g,dir,new System.Diagnostics.ProcessStartInfo());}catch(IOException ex){refused=ex.Message.StartsWith("Game or scaling");}
        ExpectPlay(refused,"late renderer change rejected at handoff");
        // Exercise both real boundaries without dispatching the returned command.
        var steamRoot=Directory.CreateDirectory(Path.Combine(dir,@"steamapps\common\Future")).FullName;
        var manifest=Path.Combine(dir,@"steamapps\appmanifest_987654321.acf");
        DiscoveryTests.Manifest(manifest,"1");
        var live=SteamInstall.Read(manifest);
        var picked=new Game{Install=live,AppId=live.Id,Root=steamRoot,SteamBase=dir,Blocked=true};
        GamePlayTests.LibraryIndex(dir);
        string route;
        StoreTicket ticket;
        var command=GamePlay.Prepare(picked,new[]{Path.GetPathRoot(dir)},out route,out ticket);
        ExpectPlay(ticket!=null&&route=="steam://rungameid/987654321"&&command.FileName==route,"prepare a verified store request");
        using(ticket){
            var dispatch=new DispatchProof(picked,dir,new LaunchProfiles(),ticket);
            DiscoveryTests.Manifest(manifest,"2");
            refused=false;
            try{dispatch.Verify(picked,dir,command);}catch(IOException ex){refused=ex.Message.StartsWith("Steam install changed");}
            ExpectPlay(refused,"replace manifest between worker check and dispatch");
        }
        Console.WriteLine("PASS Play rejects a Steam update after command preparation without dispatch");
        Console.WriteLine("PASS private name preview, invalidation, scope, opt-out, no routes and final renderer drift");
    }
    static void GuidanceTests(string home){
        var g=ExampleTitle(51);
        Func<WatchNotice,SetupResult> describe=n=>SetupResult.Describe(g,Hardware.Current,n);
        ExpectPlay(Guidance(describe(null))==null,"unknown output alone is not a suggestion");
        g.RuleChanged=true;
        ExpectPlay(Guidance(describe(null)).Action=="Review scaling rule","changed path evidence");
        ExpectPlay(Guidance(describe(WatchNotice.Repair))==null&&Guidance(describe(null),true)==null,"no duplicate queued action");
        g.SavedChoice=ScalingChoice.PreferGame;
        ExpectPlay(Guidance(describe(null))==null,"native hold suppresses scaling nudge");
        g.FGState=FgSetting.Conflict;
        ExpectPlay(Guidance(describe(null)).Action=="Choose one generator","show conflicting settings without changing manual choice");
        ExpectPlay(Guidance(describe(WatchNotice.BuildChanged))==null,"stale conflicts cannot drive recommendations");
        var unknown=ExampleTitle(60);unknown.OtherGenerator=true;
        ExpectPlay(Guidance(SetupResult.Describe(unknown,Hardware.Current,null)).Action=="Check FG in game","unverified generator without a title rule");
        g.Incomplete=true;
        ExpectPlay(Guidance(describe(null)).Action=="Review game files","incomplete inventory precedes advice");
        g.Deferred=true;
        ExpectPlay(Guidance(describe(null)).Action=="Check drive","offline cannot recommend changing settings");
        ExpectPlay(ShelfColumns(480,false)==1&&ShelfColumns(940,false)==3&&ShelfColumns(1920,true)==5,"bounded responsive columns");
        string root=Directory.CreateDirectory(Path.Combine(home,"Wide")).FullName;
        for(int i=0;i<80;i++){
            string path=Directory.CreateDirectory(Path.Combine(root,i.ToString("00"))).FullName;
            if(i==17)File.WriteAllText(Path.Combine(path,"nvngx_dlssg.dll"),"");
            if(i==59)File.WriteAllText(Path.Combine(path,"AntiCheat.sys"),"");
            if(i==79)File.WriteAllText(Path.Combine(path,"optiscaler.ini"),"");
            File.WriteAllText(Path.Combine(path,"Demo-Win64-Shipping.exe"),"");
        }
        var scan=new Game{Root=root,Name="Batch"};
        scan.Inspect(true);
        ExpectPlay(scan.FoundFG&&scan.Blocked&&scan.OtherGenerator&&scan.Shipping.Distinct().Count()==80,"wide probe preserves markers and renderers");
        Console.WriteLine("PASS recommendation evidence, holds, priority, responsive columns and wide scan");
    }
    static void RefusePreference(Action action,string reason){
        try {action();}
        catch(IOException){return;}
        throw new Exception("Play accepted "+reason);
    }
    static void PreferenceTests(string parent){
        string dir=Directory.CreateDirectory(Path.Combine(parent,"Preferences")).FullName;
        string path=PlayShelf.Location(dir);
        var first=PlayShelf.Load(dir);
        var second=PlayShelf.Load(dir);
        var beforeFirst=second.Audit(dir);
        string one=PlayShelf.Key(ExampleTitle(1)),two=PlayShelf.Key(ExampleTitle(2));
        first.Toggle(one);first.Save(dir);
        RefusePreference(beforeFirst,"unexpected preference creation on probe");
        RefusePreference(()=>second.Save(dir),"stale first save");
        var old=PlayShelf.Load(dir);
        var audit=old.Audit(dir);
        var changed=PlayShelf.Load(dir);
        changed.Toggle(one);changed.Toggle(two);changed.Save(dir);
        RefusePreference(audit,"pin changed after probe began");
        old.SetRemember(false);
        RefusePreference(()=>old.Save(dir),"stale edit to different pins");
        var current=PlayShelf.Load(dir);
        ExpectPlay(current.Pinned(two)&&!current.Pinned(one)&&current.Remember,"external pins survive");
        var when=File.GetLastWriteTimeUtc(path);
        var text=File.ReadAllText(path).Replace(two,one);
        File.WriteAllText(path,text,new System.Text.UTF8Encoding(false));
        File.SetLastWriteTimeUtc(path,when);
        RefusePreference(()=>current.Save(dir),"equal length equal timestamp edit");
        ExpectPlay(File.ReadAllText(path)==text,"never overwrite external bytes");
        current=PlayShelf.Load(dir);
        File.Move(path,path+".prior");
        RefusePreference(()=>current.Save(dir),"removed preferences");
        File.Copy(path+".prior",path);
        RefusePreference(()=>current.Save(dir),"same bytes under a different identity");
        File.Delete(path+".prior");
        current=PlayShelf.Load(dir);
        using(current.Guard(dir,true)){
            RefusePreference(()=>File.WriteAllText(path,"off"),"write during a history save");
            RefusePreference(()=>File.Move(path,path+".moved"),"rename during a history save");
        }
        current.SetRemember(false);current.Save(dir);
        RefusePreference(()=>current.Guard(dir,true),"journal opt-in while paused");
        foreach(bool optIn in new[]{false,true})foreach(int step in new[]{0,1,2,3}){
            File.WriteAllText(path,(optIn?"off":"on")+"\r\n"+one+" 1 0\r\n");
            var test=PlayShelf.Load(dir);
            test.Toggle(two);test.SetRemember(optIn);
            bool stopped=false;
            test.Interruption=n=>{
                if(n!=step)return;
                RefusePreference(()=>File.WriteAllText(path,"on"),"writer during preferences commit");
                stopped=true;throw new IOException("interrupted");
            };
            RefusePreference(()=>test.Save(dir),"interrupted change");
            ExpectPlay(stopped,"interruption stage "+step);
            var fresh=PlayShelf.Load(dir);
            ExpectPlay(fresh.Pinned(one)&&fresh.Pinned(two)==(step!=0)&&fresh.Recovered==(step==1||step==2)&&
                fresh.Remember==(step==0?!optIn:step==3&&optIn),"recovery never replays an incomplete opt-in");
            if(fresh.Recovered){
                var raw=File.ReadAllBytes(path);
                ExpectPlay(raw.Length>16384,"earlier reader refuses pending intent");
                raw[raw.Length-1]^=1;File.WriteAllBytes(path,raw);
                RefusePreference(()=>PlayShelf.Load(dir),"corrupt pending record");
                RefusePreference(()=>fresh.Save(dir),"pending record changed after review");
                raw[raw.Length-1]^=1;File.WriteAllBytes(path,raw);
                fresh=PlayShelf.Load(dir);fresh.Save(dir);
                var rows=File.ReadAllLines(path);
                ExpectPlay(rows[0]=="off"&&rows.Length==3&&rows.Skip(1).All(r=>r.EndsWith(" 1 0"))&&
                    !PlayShelf.Load(dir).Recovered,"completed old-reader compatible recovery");
            }
        }
        Console.WriteLine("PASS Play preferences exact bytes and identity, probe consent, locks and interrupted off and on saves");
    }
    void ExercisePreferenceConflict(){
        string key=PlayShelf.Key(games[0]),other=PlayShelf.Key(games[1]);
        Pin(key);
        ExpectPlay(shelf.Pinned(key)&&!shelfLocked&&SaveResults(true),"fixture preference saved");
        var external=PlayShelf.Load(Home);
        external.Toggle(other);external.SetRemember(false);external.Save(Home);
        string journalFile=Path.Combine(Home,"performance-v1.txt");
        var sessions=File.ReadAllBytes(journalFile);
        ExpectPlay(!SaveResults(true)&&shelfLocked&&!shelf.Remember&&resultsLocked&&!journal.Persistent&&
            !journal.Runs.Any()&&sessions.SequenceEqual(File.ReadAllBytes(journalFile)),"external opt-out stops history");
        string screenshots=Environment.GetEnvironmentVariable("FRAMEDECK_PREVIEWS");
        LayoutForPlay(940,560);
        RenderCheck(view,screenshots,"Preferences-Compact",940,560,1);
        var retired=HomeControl("Reload preferences");
        ExpectPlay(retired!=null&&retired.Focusable&&retired.IsEnabled&&
            retired.TranslatePoint(new Point(retired.ActualWidth,retired.ActualHeight),view).X<=940&&
            retired.TranslatePoint(new Point(0,retired.ActualHeight),view).Y<560,"compact recovery button visible");
        OpenResults(null);LayoutForPlay(1240,804);
        RenderCheck(view,screenshots,"Preferences-Sessions",1240,804,1);
            Func<DependencyObject,string,bool> hasText=null;
            hasText=(root,prefix)=>{
                var t=root as TextBlock;
                return (t!=null&&t.Text.StartsWith(prefix,StringComparison.Ordinal))||
                    LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>().Any(child=>hasText(child,prefix));
            };
            ExpectPlay(hasText(globalBody,"Choose Reload preferences")&&!hasText(globalBody,"Return to Play and choose Remember"),
                "locked Sessions explains recovery without prompting a change in consent");
            InvokeControl(retired);
        ExpectPlay(shelfLocked&&!shelf.Remember,"detached reload cannot change preferences");
        var reload=HomeControl("Reload preferences");
        ExpectPlay(reload!=null&&reload.IsEnabled&&reload.Focusable,"keyboard recovery action");
        InvokeControl(reload);
        CloseResults();
        ExpectPlay(!shelfLocked&&!shelf.Remember&&shelf.Pinned(key)&&shelf.Pinned(other)&&!SaveResults(true),
            "reload external choices without enabling history");
        external.Toggle(key);external.Save(Home);
        Pin(other);
        ExpectPlay(shelfLocked&&!shelf.Remember&&PlayShelf.Load(Home).Pinned(other)&&!PlayShelf.Load(Home).Pinned(key),
            "stale UI pin rejected");
        var pending=PlayShelf.Load(Home);
        pending.Toggle(key);
        pending.Interruption=i=>{if(i==1)throw new IOException("interrupted");};
        RefusePreference(()=>pending.Save(Home),"pending recovery preview");
        var original=File.ReadAllBytes(PlayShelf.Location(Home));
        ExpectPlay(!ReloadShelf(message=>false)&&shelfLocked&&original.SequenceEqual(File.ReadAllBytes(PlayShelf.Location(Home))),
            "declined preference recovery");
        ExpectPlay(ReloadShelf(message=>true)&&!shelf.Remember&&shelf.Pinned(key)&&shelf.Pinned(other)&&
            !shelf.Recovered&&sessions.SequenceEqual(File.ReadAllBytes(journalFile)),"explicit recovery keeps pins and reviews history separately");
        Console.WriteLine("PASS Play preference conflict pauses Sessions, prevents stale pin confirmation and offers keyboard recovery");
    }
    void ExerciseReloadHistory(){
        var key=PlayShelf.Key(games[0]);
        Pin(key);
        string path=Path.Combine(Home,"performance-v1.txt");
        var sample=PerformanceJournalTests.Fixture(key,0,0,215);
        var next=PerformanceJournalTests.Fixture(key,0,1,216);
        ExpectPlay(journal.Add(sample,sample.Point.At),"reload sample");
        OpenResults(null);LayoutForPlay(940,560);
        Func<bool> attached=()=>resultsOpen&&page==PlayPage;
        ExpectPlay(!ReviewRetention(attached,(body,title)=>{
            ExpectPlay(body.Contains("1 summary")&&journal.Add(next,next.Point.At),"late summary");
            return true;
        })&&!journal.Persistent&&!File.Exists(path),"stale opt-in cannot publish a later sample");
        ExpectPlay(ReviewRetention(attached,(body,title)=>true)&&journal.Persistent,"reviewed opt-in");
        var initial=File.ReadAllBytes(path);
        ExpectPlay(!ReviewRetention(attached,(body,title)=>{CloseResults();return true;})&&
            journal.Persistent&&File.ReadAllBytes(path).SequenceEqual(initial),"detached erase cannot clear current history");
        var writer=new PerformanceJournal();writer.Load(Home);writer.Clear();
        var external=PerformanceJournalTests.Fixture(PlayShelf.Key(games[1]),1,0,224);
        ExpectPlay(writer.Add(external,external.Point.At),"external sample");
        writer.Save(Home,true);
        var saved=File.ReadAllBytes(path);
        var third=PerformanceJournalTests.Fixture(key,0,2,222);
        ExpectPlay(journal.Add(third,third.Point.At)&&!SaveResults(true)&&resultsLocked,"different file pauses saving");
        OpenResults(null);LayoutForPlay(940,560);
        var button=HomeControl("Review file…");
        ExpectPlay(button!=null&&button.Focusable&&button.IsEnabled&&ContainsCopy(globalBody,"Saving paused"),
            "review reachable after external save");
        Notify("");
        RenderCheck(view,Environment.GetEnvironmentVariable("FRAMEDECK_PREVIEWS"),"Sessions-Reload-150",940,560,1.5);
        bool offered=false;
        ExpectPlay(!ReviewHistoryFile(attached,text=>{
            offered=text.Contains("1 saved summary")&&text.Contains("1 local summary")&&text.Contains("resume local saving")&&
                !text.Contains(key)&&!text.Contains(Home);
            return false;
        })&&offered&&resultsLocked&&journal.Runs.Single().Count==3,"review shows loss and permits cancel");
        ExpectPlay(!ReviewHistoryFile(attached,text=>{CloseResults();return true;})&&resultsLocked,"detached reload");
        OpenResults(null);
        ExpectPlay(!ReviewHistoryFile(attached,text=>{shelf.Toggle(key);return true;})&&resultsLocked,"changed preference review");
        shelf.Toggle(key);
        ExpectPlay(ReviewHistoryFile(attached,text=>true)&&!resultsLocked&&journal.Persistent&&
            journal.Runs.Single().GameKey==external.Key&&journal.Runs.Single().ObservedBuild==null&&
            PlayShelf.Load(Home).Pinned(key)&&saved.SequenceEqual(File.ReadAllBytes(path)),
            "confirmed reload respects pins, build uncertainty and untouched disk");
        var more=PerformanceJournalTests.Fixture(external.Key,1,1,223);
        ExpectPlay(journal.Add(more,more.Point.At)&&SaveResults(true),"saving resumes against the reviewed copy");
        var read=new PerformanceJournal();read.Load(Home);
        ExpectPlay(read.Runs.Single().Count==2&&read.Runs.Single().GameKey==external.Key,"old summaries stay retired");
        read.Save(Home,false);
        var late=PerformanceJournalTests.Fixture(external.Key,1,2,221);
        ExpectPlay(journal.Add(late,late.Point.At)&&!SaveResults(true)&&resultsLocked,"external opt-out protected");
        ExpectPlay(ReviewHistoryFile(attached,text=>text.Contains("saving off"))&&!resultsLocked&&
            !journal.Persistent&&!journal.Runs.Any()&&PlayShelf.Load(Home).Remember,"off reload leaves Play preference unchanged");
        Console.WriteLine("PASS Sessions previews reload loss, cancels stale retention prompts and resumes only against the reviewed copy");
    }
    void ExercisePlayVisit(){
        string screenshots=Environment.GetEnvironmentVariable("FRAMEDECK_PREVIEWS");
        var target=games.Last();
        target.Name="Zenith";
        games[1].Name=target.Name;
        string key=PlayShelf.Key(target);
        homeOrder=1;homeStore="Steam";homeQuery="Example";homeOffset=PlayBatch;gridOnly=true;
        PlayHome();LayoutForPlay(1240,804);
        var find=ActionsIn(Get<StackPanel>("utilities")).Single(x=>AutomationProperties.GetName(x)=="Quick find");
        var findContent=(StackPanel)find.Content;
        ExpectPlay(AutomationProperties.GetAcceleratorKey(find)=="Ctrl+K"&&
            findContent.Children[0].Visibility==Visibility.Collapsed&&findContent.Children[1].Visibility==Visibility.Visible&&
            findContent.ActualWidth<=find.ActualWidth,"quick find label and shortcut fit on the full rail");
        ExpectPlay(homeOffset==PlayBatch,"non-default prior page");
        ShowGame(target,SetupTab);LayoutForPlay(1240,804);
        Func<Button> library=()=>ActionsIn(heroSlot).Single(b=>AutomationProperties.GetName(b)=="Show in Play");
        var button=library();
        ExpectPlay(button.IsEnabled&&button.Focusable&&AutomationProperties.GetHelpText(button).Contains("without launching"),"library to Play link");
        RenderCheck(view,screenshots,"Visit-Library",1240,804,1);
        string build=target.Install.Build;
        target.Install.Build="other";InvokeControl(button);target.Install.Build=build;
        ExpectPlay(page==0&&visit==null,"late update refused");
        ExpectPlay(Get<TextBlock>("notice").Text.Contains("no longer unique"),"explain blocked installation");
        var duplicate=ExampleTitle(18);
        games.Add(duplicate);InvokeControl(button);games.Remove(duplicate);
        ExpectPlay(page==0&&visit==null,"duplicate install refused");
        var pending=new LaunchCheck(page,target);
        launchCheck=pending;InvokeControl(button);launchCheck=null;
        ExpectPlay(page==0&&visit==null,"busy launch refused");
        InvokeControl(button);LayoutForPlay(1240,804);
        var prior=visit;
        var back=HomeControl("Back to results");
        ExpectPlay(page==PlayPage&&!resultsOpen&&prior!=null&&prior.Key==key&&
            homeOffset==PlayBatch&&!gridOnly&&homeQuery==""&&homeStore==null&&
            featured==key&&back!=null&&back.Focusable&&AutomationProperties.GetAcceleratorKey(back)=="Esc"&&
            ContainsCopy(globalBody,"From Library")&&lastLaunch==default(DateTime),"specific game beyond the first page");
        var rows=HomeItems(new List<PlayRow>());
        var sorted=new PlayFilter().Find(rows,homeQuery,homeGroup,homeStore,homeOrder);
        int slot=prior.Locate(this,sorted);
        ExpectPlay(slot>=PlayBatch&&sorted[slot].Game==target&&HomeControl("Review "+sorted[slot].ActionName)!=null,
            "same title, distinct installation in spotlight");
        ExpectPlay(!Get<TextBlock>("notice").Text.Contains("no longer unique"),"successful retry retires only its warning");
        RenderCheck(view,screenshots,"Visit-Play",1240,804,1);
        InvokeControl(button);
        ExpectPlay(visit==prior,"stale Library control");
        InvokeControl(back);LayoutForPlay(940,560);
        ExpectPlay(visit==null&&homeSearch.Text=="Example"&&homeStore=="Steam"&&homeOrder==1&&
            homeOffset==PlayBatch&&gridOnly&&HomeControl("Back to results")==null,"previous search, filters, page and collapsed layout restored");
        ExpectPlay(findContent.Children[0].Visibility==Visibility.Visible&&findContent.Children[1].Visibility==Visibility.Collapsed&&
            findContent.Children[2].Visibility==Visibility.Collapsed,"compact quick find icon");
        Console.WriteLine("PASS Show in Play opens only the selected installation, protects a busy launch and restores the prior filtered page");

        var sample=PerformanceJournalTests.Fixture(key,0,0,225);
        ExpectPlay(journal.Add(sample,sample.Point.At),"retained selection fixture");
        OpenResults(key);LayoutForPlay(940,560);
        var session=HomeControl("Show in Play");
        ExpectPlay(session!=null&&session.Focusable&&session.TranslatePoint(new Point(session.ActualWidth,session.ActualHeight),view).X<=940,
            "compact Sessions action fits");
        ExpectPlay(sorted[slot].Installation.Contains("#2")&&ContainsCopy(globalBody,sorted[slot].ActionName),
            "session identifies the same duplicate installation as Play");
        RenderCheck(view,screenshots,"Visit-Sessions-150",940,560,1.5);
        journal.Clear();InvokeControl(session);
        ExpectPlay(resultsOpen&&visit==null,"removed history cannot navigate");
        ExpectPlay(journal.Add(sample,sample.Point.At),"retained again");
        OpenResults(key);LayoutForPlay(940,560);
        InvokeControl(session);
        ExpectPlay(resultsOpen&&visit==null,"detached session button");
        Notify("Independent status");
        InvokeControl(HomeControl("Show in Play"));LayoutForPlay(940,560);
        ExpectPlay(Get<TextBlock>("notice").Text=="Independent status","visit preserves independent notices");
        Notify("");
        ExpectPlay(!resultsOpen&&visit!=null&&visit.Key==key&&ContainsCopy(globalBody,"From Sessions"),"session to matching Play item");
        var active=visit;
        InvokeControl(back);
        ExpectPlay(visit==active,"old return button cannot dismiss the new visit");
        ExpectPlay(HomeControl("View sessions for Zenith")!=null&&HomeControl("Compare sessions for Zenith")==null,
            "one sample opens history without promising a comparison");
        RenderCheck(view,screenshots,"Visit-Compact-150",940,560,1.5);
        var fresh=ExampleTitle(18);fresh.Name=target.Name;
        games=new List<Game>(games);games[games.Count-1]=fresh;
        refreshHome();LayoutForPlay(940,560);
        ExpectPlay(ContainsCopy(globalBody,"From Sessions")&&visit==active,"same installation survives refresh");
        fresh.Install.Build="updated";refreshHome();LayoutForPlay(940,560);
        ExpectPlay(ContainsCopy(globalBody,"Installation changed")&&!ActionsIn(globalBody).Any(b=>
            AutomationProperties.GetName(b).StartsWith("Review Zenith"))&&lastLaunch==default(DateTime),
            "changed build does not feature the other copy");
        RestorePlayResults();
        ExpectPlay(visit==null&&homeSearch.Text=="Example"&&homeOffset==PlayBatch,"keyboard return restores results");
        ShowGame(fresh,SetupTab);LayoutForPlay(940,560);
        InvokeControl(library());LayoutForPlay(940,560);
        homeSearch.Text="Example 3";
        ExpectPlay(visit==null&&homeQuery=="Example 3"&&featured==null&&homeOffset==0,"new search takes precedence");
        Console.WriteLine("PASS Sessions to Play holds stale controls, survives matching refresh and withdraws a changed installation");
    }
    void ExerciseReopen(){
        LayoutForPlay(1240,804);
        homeSearch.Text="Example 2";
        LayoutForPlay(1240,804);
        var searchBox=homeSearch;
        var original=refreshHome;
        var command=HomeControl("Show Example 2");
        ExpectPlay(searchBox!=null&&original!=null&&command!=null,"reopen fixture initialized");
        for(int i=0;i<12;i++)OpenTrayPlay();
        ExpectPlay(homeSearch==searchBox&&refreshHome==original&&HomeControl("Show Example 2")==command&&
            homeSearch.Text=="Example 2"&&lastLaunch==default(DateTime),"Play tray requests preserve controls, query and action");
        OpenResults(null);OpenTrayPlay();
        ExpectPlay(page==PlayPage&&!resultsOpen&&homeSearch.Text=="Example 2","tray Play exits history with the current query");
        Navigate(0);
        var current=Selected;
        var first=games[0];var game=games[1];game.HasEncore=true;
        var probe=new LibraryFollow(games,current,section);
        ExpectPlay(probe.Any,"eligible status check");
        int inspected=0;
        probe.Read(copy=>{inspected++;return copy.Exe==game.Exe&&copy!=game&&copy.Dir==game.Dir;});
        ExpectPlay(inspected>0&&probe.Resolve(games,current,section)==game&&
            probe.Resolve(new List<Game>(games),current,section)==null&&probe.Resolve(games,current,section+1)==null&&
            probe.Resolve(games,current==game?first:game,section)==null,"late profile follows only the original view and selection");
        string path=game.Exe;
        game.Exe=game.Dir+@"\Moved.exe";
        ExpectPlay(probe.Resolve(games,current,section)==null,"new renderer invalidates background match");
        game.Exe=path;
        following=probe;
        search.Text="Example";
        ExpectPlay(probe.Cancelled&&probe.Resolve(games,current,section)==null,"typing withdraws follow before a stale result");
        var cancelled=new LibraryFollow(games,current,section);
        following=cancelled;
        OpenTrayPlay();
        int afterCancel=0;
        cancelled.Read(copy=>{afterCancel++;return true;});
        ExpectPlay(afterCancel==0&&cancelled.Cancelled&&page==PlayPage&&homeSearch.Text=="Example 2"&&lastLaunch==default(DateTime),
            "tray navigation cancels pending work without launching");
        following=null;
        Console.WriteLine("PASS Tray Play reuses 12 requests without replacing search or cards and holds stale Library activity");
        long hz=System.Diagnostics.Stopwatch.Frequency;
        var result=PlayReopen.Finish(true,false,true,hz,hz+hz/10,hz+hz/2,hz*2);
        ExpectPlay(result!=null&&result.Queue>=99&&result.Queue<=100&&result.Restore+result.Queue==500&&
            result.Ready==1000&&result.Surface=="Prepared view"&&result.Limits.Contains("Shortcut startup"),
            "resident activation boundaries");
        ExpectPlay(PlayReopen.Finish(true,false,true,hz,0,hz,hz)==null&&
            PlayReopen.Finish(false,true,true,hz,hz,hz,hz)==null&&PlayReopen.Finish(false,false,false,hz,hz,hz,hz*122)==null,
            "reversed, impossible and suspended activation timings withheld");
        var report=new ScanRun();
        report.Finish(null,new List<string>());
        report.Reopen=PlayReopen.Finish(false,false,false,hz,hz,hz+hz/50,hz+hz/20);
        using(var dlg=new ScanDetailsDialog(report)){
            ExpectPlay(ContainsCopy(dlg.Root,"Last Play activation")&&ContainsCopy(dlg.Root,"to search")&&
                ContainsCopy(dlg.Root,"resident app")&&!report.HasStartup,"activation stays separate from desktop startup");
            RenderCheck(dlg.Root,Environment.GetEnvironmentVariable("FRAMEDECK_PREVIEWS"),"Play-Reopen-150",690,730,1.5);
        }
        Console.WriteLine("PASS Resident wake and tray timing exclude startup, distinguish queue and restore, reject incomplete timestamps");
    }
    internal static void TestPlay(){
        // The nested switch/recovery fixture also creates sibling backups.
        // Long AppContainer temp prefixes can exhaust .NET Framework MAX_PATH.
        var temp=Path.GetTempPath();
        var local=AppDomain.CurrentDomain.BaseDirectory;
        if(temp.Length>80&&local.Length<temp.Length)temp=local;
        string home=Directory.CreateDirectory(Path.Combine(temp,Path.GetRandomFileName())).FullName;
        var previous=Hardware.Current;string old=RuntimeSet.Home;
        bool retain=false;
        Exception failure=null;
        try{
            Hardware.Current=Hardware.Classify("NVIDIA GeForce RTX 3080");RuntimeSet.Home=home;
            PreviewIndexTests(home);GuidanceTests(home);IdentityTests(home);EvidenceTests();LaunchTests();ScopeTests();
            PreferenceTests(home);
            using(var deck=new Deck(Directory.CreateDirectory(Path.Combine(home,"PreferenceUI")).FullName,true))
                deck.ExercisePreferenceConflict();
            using(var deck=new Deck(Directory.CreateDirectory(Path.Combine(home,"ReloadUI")).FullName,true))
                deck.ExerciseReloadHistory();
            using(var deck=new Deck(home,true)){deck.ExerciseDisplayKeys();deck.CoverTests();deck.HoldTests();}
            ExerciseSearchVariants();ExercisePlayFilter();ExercisePlayKeys();
            using(var deck=new Deck(home,true))deck.ExerciseHealth();
            using(var deck=new Deck(home,true))deck.ExerciseSetupChanges();
            using(var deck=new Deck(home,true))deck.ExerciseQueue();
            using(var deck=new Deck(home,true))deck.ExerciseOffers();
            using(var deck=new Deck(home,true))deck.ExerciseFinderSelection();
            using(var deck=new Deck(home,true))deck.ExerciseReopen();
            using(var deck=new Deck(home,true))deck.ExerciseTitleRanking();
            using(var deck=new Deck(home,true))deck.ExerciseInstallations();
            using(var deck=new Deck(home,true))deck.ExerciseFinderCache();
            using(var deck=new Deck(home,true))deck.ExercisePickerRefresh();
            using(var deck=new Deck(home,true))deck.ExerciseEarlyFinder();
            using(var deck=new Deck(home,true))deck.ExerciseRescan();
        using(var deck=new Deck(home,true))deck.ExercisePlayVisit();
            using(var deck=new Deck(home,true))deck.ExerciseFourSummary();
            using(var deck=new Deck(home,true))deck.ExerciseEditionTargets();
            using(var deck=new Deck(Directory.CreateDirectory(Path.Combine(home,"choice-fixture")).FullName,true))deck.ExerciseLibraryChoice();
            using(var deck=new Deck(home,true))deck.ExerciseBuildFlow(()=>retain=true);
            using(var deck=new Deck(Directory.CreateDirectory(Path.Combine(home,"tray-fixture")).FullName,true))deck.ExercisePortableTray();
            using(var deck=new Deck(home,true))deck.ExerciseRateChart();
            using(var deck=new Deck(home,true))deck.ExerciseReportNavigation();
            using(var deck=new Deck(home,true))deck.ExerciseResults();
            using(var deck=new Deck(home,true))deck.ExerciseBatch();
            using(var deck=new Deck(home,true))deck.ExerciseStreamPanel();
            using(var deck=new Deck(home,true))deck.ExerciseWatchContinuity();
            using(var deck=new Deck(home,true))deck.ExerciseEvidence();
            using(var deck=new Deck(home,true))deck.ExerciseSessionBrowser();
            using(var deck=new Deck(home,true))deck.ExerciseReadingConflict();
            using(var deck=new Deck(home,true))deck.ExerciseRefresh();
            using(var deck=new Deck(home,true))deck.ExerciseAppSearch();
            using(var deck=new Deck(home,true))deck.ExercisePlayReadings();
            using(var deck=new Deck(home,true))deck.ExerciseAppRefresh();
            using(var deck=new Deck(home,true))deck.ExerciseCompactReasons();
            using(var deck=new Deck(home,true))deck.ExerciseSteamConflictCard();
            using(var deck=new Deck(home,true))deck.ExercisePlayPaging();
            using(var deck=new Deck(home,true))deck.ExercisePlay();
        }catch(Exception ex){failure=ex;throw;}
        finally{
            Hardware.Current=previous;RuntimeSet.Home=old;
            if(!retain)try{Directory.Delete(home,true);}
            catch(Exception cleanup){
                if(failure==null)throw;
                throw new AggregateException("Play test and isolated cleanup failed",failure,cleanup);
            }
        }
    }
}
