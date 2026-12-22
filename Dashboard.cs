using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Text.RegularExpressions;
using System.Threading;
using Forms=System.Windows.Forms;
using ShapePath=System.Windows.Shapes.Path;
using System.Windows.Automation;
using System.Windows.Input;
using W=System.Windows;

// Short, read-only preview. The benchmark and its stricter timing checks are independent.
sealed class SessionChart {
    double? firstFrameStart,lastFrameEnd;
    internal bool? MatchesWindow(Insights scene){
        if(!firstFrameStart.HasValue||!lastFrameEnd.HasValue||scene==null||scene.Batches<=0||
            !(scene.FromMs>=0&&scene.ToMs>scene.FromMs)||Double.IsInfinity(scene.ToMs))return null;
        return Min==Max&&Min==scene.Factor&&Math.Abs(firstFrameStart.Value-scene.FromMs)<=1&&
            Math.Abs(lastFrameEnd.Value-scene.ToMs)<=1;
    }
    public double Real,Estimated,Tail,Low;
    public int Min,Max,Hitches;
    public double Worst;
    public string Mode {get{return Min!=Max?"Mixed "+Min+"–"+Max+"×":Max+"× sample";}}
    public List<double> Values=new List<double>();
    internal readonly List<double> Rendered=new List<double>();
    // Check the small appended suffix before reusing a held window. Include
    // the last complete row plus any record split by the previous EOF.
    internal static bool LaterRows(FileStream stream,long prior,long size,double after,double through,CancellationToken token){
        token.ThrowIfCancellationRequested();
        if(size<=prior||size-prior>256*1024)return false;
        var lookback=new byte[(int)Math.Min(prior,2*16386)];
        stream.Position=prior-lookback.Length;
        if(stream.Read(lookback,0,lookback.Length)!=lookback.Length)return false;
        int split=Array.LastIndexOf(lookback,(byte)10);
        if(split<=0)return false;
        split=Array.LastIndexOf(lookback,(byte)10,split-1);
        if(split<0)return false;
        long from=prior-lookback.Length+split;
        bool oversized=false,first=true;
        foreach(string line in SessionHistory.Block(stream,from,(int)(size-from),token,delegate{oversized=true;})){
            SessionHistory.Frame frame;int n;
            if(!SessionHistory.FrameRow(line,out n,out frame,true)||frame.Time>through||
                frame.Time<after||!first&&frame.Time==after)return false;
            first=false;after=frame.Time;
        }
        return !first&&!oversized;
    }
    internal static SessionChart Read(FileStream stream,long size,Insights scene,CancellationToken token,double throughMs){
        foreach(int cap in new[]{256*1024,1024*1024}){
            token.ThrowIfCancellationRequested();
            int bytes=(int)Math.Min(size,cap);
            bool oversized=false;
            var rows=SessionHistory.Block(stream,size-bytes,bytes,token,delegate{oversized=true;});
            var chart=Parse(rows,scene,throughMs);
            token.ThrowIfCancellationRequested();
            if(oversized)return null;
            if(chart!=null||bytes==size)return chart;
        }
        return null;
    }
    internal static SessionChart Parse(IEnumerable<string> rows,Insights scene=null,double throughMs=Double.MaxValue){
        var frames=new Queue<SessionHistory.Frame>();int last=-1;double total=0,prev=0,seen=-1;
        foreach(string line in rows){
            int n;SessionHistory.Frame frame;
            if(!SessionHistory.FrameRow(line,out n,out frame,true)){
                frames.Clear();last=-1;total=0;continue;
            }
            double t=frame.Time,dt=frame.Ms;
            if(t>throughMs||t<=seen)return null;
            seen=t;
            if(scene!=null&&t>scene.ToMs)continue;
            if(frame.Factor==0||dt>2000){frames.Clear();last=-1;total=0;continue;}
            if(last>=0&&(last+1!=n||Math.Abs(t-prev-dt)>1)){frames.Clear();total=0;}
            last=n;prev=t;frames.Enqueue(frame);total+=dt;
            while(frames.Count>1&&total-frames.Peek().Ms>=30000)total-=frames.Dequeue().Ms;
        }
        if(total<29950||frames.Count<120)return null;
        var sorted=frames.Select(x=>x.Ms).OrderByDescending(x=>x).ToArray();
        int worst=(int)Math.Ceiling(sorted.Length/100.0);
        if(scene!=null&&(prev-total<scene.FromMs-200||Math.Abs(prev-scene.ToMs)>150||frames.Any(x=>x.Factor!=scene.Factor)))return null;
        var chart=new SessionChart{Worst=sorted[0],Hitches=sorted.Count(x=>x>=50),Min=frames.Min(x=>x.Factor),Max=frames.Max(x=>x.Factor),Real=1000*frames.Count/total,Estimated=1000*frames.Sum(x=>x.Factor)/total,Tail=sorted[worst-1],Low=1000/sorted.Take(worst).Average()};
        var clock=new SessionHistory.FrameClock();
        chart.lastFrameEnd=prev;
        double elapsed=0;int count=0,rendered=0;
        foreach(var pair in frames){
            if(!clock.Accept(pair,false))return null;
            elapsed+=pair.Ms;count+=pair.Factor;rendered++;
            if(elapsed<490)continue;
            chart.Values.Add(count*1000/elapsed);chart.Rendered.Add(rendered*1000/elapsed);
            count=rendered=0;elapsed=0;
        }
        chart.firstFrameStart=clock.Start;
        return chart;
    }
}

partial class Deck {
    // One read in flight across all games and tabs. Discard results after navigation.
    bool sampling;
    readonly PreviewExchange exchange=new PreviewExchange();
    CancellationTokenSource reads=new CancellationTokenSource();
    TimingPreview cached;
    void ResumeDashboard(TimingPreview accepted){
        probePending=false;
        bool ready=!IsDisposed&&!Disposing&&!diskStopped&&!busy&&page==0&&Visible&&finder==null;
        exchange.Complete(accepted,ready?(Action)UpdateDashboard:null);
    }
    void CancelReads(Game keep=null){
        CancelHistory();reads.Cancel();reads.Dispose();reads=new CancellationTokenSource();
        if(cached!=null&&!cached.Belongs(keep))cached=null;
    }
    void RequestPreview(Game g,Action<TimingPreview> show){
        if(diskStopped||sampling||busy||g!=profile||g.Deferred||page!=0)return;
        if(g!=Selected||exchange.TryServe(g,probePending,show))return;
        var request=updatePage;
        var token=reads.Token;
        var previous=cached;
        sampling=true;
        var dispatcher=view.Dispatcher;
        ThreadPool.QueueUserWorkItem(delegate{
            TimingPreview result=null;Exception error=null;
            try{result=TimingPreview.Read(g,previous,token);}catch(Exception ex){error=ex;}
            if(dispatcher.HasShutdownStarted)return;
            dispatcher.BeginInvoke(new Action(delegate{
                sampling=false;
                if(IsDisposed||Disposing)return;
                if(error!=null&&Game.DiskFault(error)){HaltMonitoring();return;}
                if(!Visible||busy||page!=0||diskStopped)return;
                if(token.IsCancellationRequested||g!=profile||g!=Selected||request!=updatePage){UpdateDashboard();return;}
                if(result!=null&&!result.Belongs(g))result=null;
                if(cached==previous)cached=result!=null&&result.Reusable?result:null;
                try{
                    show(error==null?result:null);
                }catch(Exception ex){Notify(ex.Message);if(Game.DiskFault(ex))HaltMonitoring();}
            }));
        });
    }
    StackPanel below,heroSlot;
    Game profile;
    Action updatePage;

    bool isLive;
    static Brush Gradient(string a,string b){return new LinearGradientBrush(((SolidColorBrush)InkBrush(a)).Color,((SolidColorBrush)InkBrush(b)).Color,0);}
    static Border Chip(string text,Brush foreground,Brush bg=null){
        return new Border{Background=bg??InkBrush("#D71B1D28"),CornerRadius=new CornerRadius(6),Padding=new Thickness(10,5,10,5),Child=Txt(text,12,foreground,true),VerticalAlignment=VerticalAlignment.Center};
    }
    static DockPanel Heading(string text,string icon){
        var p=new DockPanel();var i=Put(p,Glyph(icon,17,Purple));i.Margin=new Thickness(0,0,11,0);Put(p,Txt(text,17,White,true));return p;
    }
    static StackPanel CopyBlock(string name,string description){
        var s=Stack();Put(s,Txt(name,15,White,true));
        if(!String.IsNullOrEmpty(description)){Gap(s,5);Put(s,Txt(description,13,Muted));}
        return s;
    }
    static TextBlock Fact(Panel parent,string label,string value,Brush color=null){
        var t=Txt(value,13,color??White,true);t.MaxWidth=138;t.TextAlignment=TextAlignment.Right;t.Margin=new Thickness(10,0,0,0);
        var text=Txt(label,13,Muted);text.MinWidth=99;
        var row=Put(parent,Pair(text,t));
        row.SizeChanged+=delegate{t.MaxWidth=Math.Max(86,row.ActualWidth*.52);};
        return t;
    }
    static string Clean(string value){return Regex.Replace(value??"",@"\s+/\s+","  ·  ").Trim();}
    Action refreshInstallationHeader;
    void DrawProfile(bool reset){
        refreshInstallationHeader=null;
        updatePicker=null;playButton=null;pickerNote=null;
        var g=Selected;
        if(historyVisit!=null&&historyVisit.Game!=g)EndHistoryVisit();
        if(profile!=g||reset)Get<ScrollViewer>("sheet").ScrollToTop();
        if(profile!=g)CancelReads(g);
        profile=g;body.Children.Clear();updatePage=null;refreshLog=null;
        if(g==null){
            if(!busy&&awaitingSelection&&list.Items.Count>0){
                Put(body,Box(CopyBlock("Choose an installation","The previous selection no longer has a unique match in this list. Select a game to see its current settings.")));
                return;
            }
            var info=Stack();Gap(info,42);Put(info,Glyph(busy?"\uE895":"\uE721",32,Purple));Gap(info);
            bool searched=filter!=0||!String.IsNullOrWhiteSpace(search.Text);
            Put(info,Txt(busy?"Checking your library":searched?"No matches":"Add your games",25,White,true));Gap(info,8);
            Put(info,Txt(busy?"Reading local game profiles…":searched?"Try a shorter name or clear the active filters.":"Choose your local game drives to begin. You can also add a custom folder.",14,Muted));
            if(filter==11&&!busy&&search.Text==""){
                info.Children.Clear();Gap(info,40);Put(info,Heading("No LSFG startup issues listed","\uE73E"));Gap(info);
                Put(info,Txt("Only scanned games with a saved LSFG profile are checked.",14,Muted));
            }
            if(!busy){Gap(info,18);var action=Put(info,Btn(searched?"Clear search and filters":"Select drives",null,()=>{if(searched)ClearSearch();else ChooseDrives();},true));action.HorizontalAlignment=HorizontalAlignment.Left;}
            if(!busy&&!searched&&!diskStopped){
                info.Children.Clear();
                var intro=Stack();intro.Margin=new Thickness(26);
                Put(intro,Txt("Welcome to FrameDeck",29,White,true));Gap(intro,9);
                var hint=Put(intro,Txt("Choose the drives where you keep your games. You can browse a library without turning on automatic setup.",15,White));
                hint.MaxWidth=392;hint.HorizontalAlignment=HorizontalAlignment.Left;
                Gap(intro,23);
                var choices=Put(intro,new WrapPanel());
                Put(choices,Btn("Select drives","\uEDA2",ChooseDrives,true)).Margin=new Thickness(0,0,10,5);
                Put(choices,Btn("Browse launchers","\uECAA",()=>Navigate(1))).Margin=new Thickness(0,0,0,5);
                var banner=Box(new Border{Child=intro,Background=Gradient("#D6101220","#00101220"),CornerRadius=new CornerRadius(15)},0,landscape.Value,16);
                Put(body,banner);Gap(body,18);
                var help=Stack();Put(body,Box(help,22));
                Put(help,Heading("Playing a game","\uE768"));Gap(help,10);
                Put(help,Txt("Select a game and choose Play to start through its store. If you see Open, choose the title inside the launcher. Press Ctrl + K anywhere to find games and actions.",14,Muted));
                return;
            }
            info.HorizontalAlignment=HorizontalAlignment.Center;Put(body,info);return;
        }
        try{
            if(section!=SetupTab&&!UsableEncore(g))section=0;
            heroSlot=Put(body,Stack());below=Put(body,Stack());Section(section,false);
        }catch(Exception ex){Notify(ex.Message);}
    }
    Button activeGameLink;
    void Section(int tab,bool scroll=true){
        var g=Selected;if(g==null||g!=profile||heroSlot==null)return;
        if(diskStopped)return;
        if(tab!=0&&tab!=SetupTab&&!UsableEncore(g))return;
        CancelHistory();activeGameLink=null;section=tab;updatePage=null;refreshLog=null;heroSlot.Children.Clear();below.Children.Clear();
        if(scroll)Get<ScrollViewer>("sheet").ScrollToTop();
        var hero=new Grid();
        var outer=Box(hero,0,Illustrate(g.Name,false),13);
        Action<ImageSource> paintArt=image=>{if(profile==g&&outer.Child==hero)outer.Background=new ImageBrush(image){Stretch=Stretch.UniformToFill,AlignmentY=AlignmentY.Center};};
        var art=GameArt.Read(g,true,paintArt);if(art!=null)paintArt(art);
        Put(heroSlot,outer);
        var shade=new LinearGradientBrush();
        shade.StartPoint=new Point(0,.5);shade.EndPoint=new Point(1,.5);
        shade.GradientStops.Add(new GradientStop(Color.FromArgb(249,13,15,24),0));
        shade.GradientStops.Add(new GradientStop(Color.FromArgb(192,13,15,24),.43));
        shade.GradientStops.Add(new GradientStop(Color.FromArgb(14,13,15,24),1));
        Put(hero,new Border{Background=shade,CornerRadius=new CornerRadius(16)});
        bool compact=section!=0||view.ActualHeight<685;
        var heroCopy=Put(hero,Stack());heroCopy.Margin=compact?new Thickness(18,12,54,12):new Thickness(24,25,60,24);
        var meta=Put(heroCopy,new WrapPanel());
        bool warning=g.ReviewLaunch||g.ReviewScaling||g.RecompCrash||g.RecompListing||g.Incomplete;
        Put(meta,Chip(DisplayBadge(g),warning?Amber:Purple,InkBrush(warning?"#EF443125":"#ED30294E")));
        var info=Put(meta,Txt("",13,InkBrush("#DFE2ED")));info.Margin=new Thickness(12,0,0,0);
        Gap(heroCopy,compact?6:11);
        var name=Put(heroCopy,Txt(g.Name,compact?24:g.Name.Length>33?28:34,White,true));name.MaxWidth=660;name.HorizontalAlignment=HorizontalAlignment.Left;
        name.TextTrimming=TextTrimming.CharacterEllipsis;name.MaxHeight=94;
        refreshInstallationHeader=delegate{
            info.Text=g.Platform+"   ·   "+(g.InstallationDetail==""?Drive(g):g.InstallationTag)+(g.ModeLabel==""||g.ModeLabel==Badge(g)||g.ModeLabel=="Unknown"?"":"   ·   "+g.ModeLabel);
            name.ToolTip=g.CardName;
        };
        refreshInstallationHeader();
        Button gear=null;
        gear=Btn("","\uE712",()=>Manage(g,gear),false,false,"Manage game");
        gear.Background=InkBrush("#D61D202D");gear.HorizontalAlignment=HorizontalAlignment.Right;gear.VerticalAlignment=VerticalAlignment.Top;gear.Margin=new Thickness(0,18,17,0);
        gear.IsEnabled=!busy;Put(hero,gear);
        bool encore=UsableEncore(g);
        var actions=Put(heroCopy,new WrapPanel());
        if(section==0)AddPlayButton(actions,g);
        else{playButton=null;updatePicker=null;pickerNote=null;}
        if(section==0&&!busy){
            var setup=Put(actions,Btn("Game setup","\uE713",()=>Section(SetupTab),actions.Children.Count==0));
            setup.Margin=new Thickness(0,2,9,2);setup.MinHeight=40;
            actions.Margin=new Thickness(0,compact?7:17,0,0);
        }
        if(!busy&&(section==0||section==SetupTab)){
            AddSessionLink(actions,g);
            AddShowInPlay(actions,g,false,()=>page==0&&Selected==g&&profile==g&&
                heroSlot!=null&&heroSlot.IsAncestorOf(actions));
        }
        if(section==SetupTab){
            var tabs=TabStrip(heroSlot);
            PageLink(Put(tabs,Btn("Overview","\uE80F",()=>ChooseGameTab(0))),false);
            activeGameLink=Put(tabs,Btn("Game setup","\uE713",()=>{}));PageLink(activeGameLink,true);
        }else if(encore){
            var tabs=TabStrip(heroSlot);
            foreach(int i in new[]{0,1,3,2}){
                if(i==2&&!benchmark.Enabled)continue;
                string[] labels={"Overview","Performance","Auto tune","Session"};string[] icons={"\uE80F","\uE9D9","\uE9E9","\uE823"};
                var b=Put(tabs,Btn(labels[i],icons[i],()=>ChooseGameTab(i)));
                PageLink(b,section==i);if(section==i)activeGameLink=b;
                b.ToolTip=labels[i]+"   ·   Ctrl+"+(i==3?3:i==2?4:i+1);
            }
        }else if(!busy&&g.ReviewLaunch&&!g.Deferred){
            if(!g.HasEncore&&RuntimeSet.Active(g))Put(actions,Btn("Restore originals",null,()=>RestoreRuntime(false),true));
            else if(benchmark.Enabled&&Package.Managed(g))Put(actions,Btn("Recover trial",null,()=>RunBenchmark(null,null),true));
        }
        AttachHistoryReturn();
        // Reserve the strongest color for the launch action, even when setup is also available.
        if(GamePlay.Route(g)!=null||LaunchPadApps.Picker(g)!=null){
            foreach(Button action in actions.Children.Cast<Button>().Skip(1)){
                action.Background=InkBrush("#EE2D3041");action.Foreground=White;
            }
        }
        Gap(below,18);
        if(section==SetupTab){GameSetup(g);return;}
        if(encore&&g.ReviewScaling){Put(below,Box(CopyBlock("Check Lossless Scaling before playing",g.Scaling.Issue+" Review Auto Scale in Lossless Scaling.")));Gap(below);}
        if(!busy&&section==0&&SetupResult.Include(g)&&!g.BrowseOnly&&!g.Desktop)GuidancePanel(g);
        if(!encore||busy){Basic(g);return;}
        try{
            if(section==3)HistoryPage(g);else if(section==2)TuningPage(g);else Overview(g,section==1);
        }catch(Exception e){updatePage=null;Put(below,Box(CopyBlock("Profile unavailable",e.Message)));}
    }
    void UndoProfile(Game g){
        if(Selected!=g||busy)return;
        if(RuntimeSet.Active(g))RestoreRuntime(false);else if(g.HasEncore)RemoveEncore(true);else if(CanResume(g))ResumeAuto();else Change(true);
    }
    void Manage(Game g,Button button){
        if(Selected!=g||busy)return;
        var options=new List<Tuple<string,Action>>();
        var key=PlayShelf.Key(g);
        if(key!=null&&!diskStopped){
            LoadShelf();if(diskStopped)return;
            options.Add(Entry(shelf.Pinned(key)?"Unpin from Play":"Pin to Play",()=>Pin(key)));
        }
        options.Add(Entry("Game setup",()=>Section(SetupTab)));
        options.Add(Entry("Open Lossless Scaling",OpenScalingApp));
        if(!g.Deferred)options.Add(Entry(UsableEncore(g)?"Performance":benchmark.Enabled?"Benchmark":"Analyze timing CSV",()=>MeasureGame(g)));
        if(open.Enabled)options.Add(Entry("Open game folder",()=>OpenFolder(null,null)));
        if(g.AppId!=null&&g.Launcher==null)options.Add(Entry("Copy Steam ID",()=>W.Clipboard.SetText(g.AppId)));
        if(!g.Deferred){
            if(choose.Visible&&choose.Enabled&&(g.HasEncore||factor.Visible&&(factor.Enabled||Package.Managed(g))))
                options.Add(Entry(g.HasEncore?"Switch to LSFG":Package.Managed(g)?"Switch to Encore":"Choose SM86 ZIP",()=>{
                    if(Selected!=g)return;if(g.HasEncore)RestoreRuntime(true);else if(Package.Managed(g))SwitchEncore();else Pick(null,EventArgs.Empty);
                }));
            if(lsfg.Enabled&&!g.HasEncore&&g.External=="")options.Add(Entry("LSFG options",()=>OpenLossless(null,null)));
            if(undo.Enabled)options.Add(Entry(undo.Text,()=>{
                UndoProfile(g);
            }));
            if(remove.Enabled)options.Add(Entry("Remove mod…",()=>Remove(null,null)));
        }
        options.Add(Entry("Manage libraries",ChooseDrives));ActionsMenu(button,options);
    }
    // Use the in-memory watch snapshot for display. EnsureLossless reads
    // the full saved scope again before requesting any launch.
    string StartupIssue(Game g,Game helper,ScalingChoice choice){
        var link=g.Scaling;
        if(g.RecompCrash)return "Check the game report before the next launch.";
        if(g.ReviewScaling)return link.Issue;
        if(choice==ScalingChoice.PathChanged)return "The saved LSFG choice no longer matches. Review the executable in Game setup.";
        if(choice==ScalingChoice.Paused)return "Automatic setup is paused for this game. Review your choice in Game setup.";
        if(g.BrowseOnly)return "This launcher entry is outside Game watch.";
        if(Hardware.Current.AvoidExternal(g))return Hardware.Current.Guide(g);
        if(!ScalingEnabled)return "Start Lossless Scaling with games is off in Settings.";
        if(steamWatch==null||!AutoInstall.Full(Home))return "Check Auto setup and Watch Steam installs in Settings.";
        if(g.TuningPaused)return "Automatic tuning is paused for this game.";
        string name=System.IO.Path.GetFileName(link.File);
        if(link.ExternalOnly||g.AutoScaleScope&&link.NeedsProof){
            if(!g.AutoScaleScope||!AdaptiveCoverage.Enabled(Home)||!steamWatch.Includes(g,true)||!AutoInstall.AllowsFocus(Home,g,link))return "Check Auto LSFG for all games and the watched drives.";
            if(Compare.AppHint(games,name)!=g)return "Several games may share this executable name. Open Lossless Scaling directly.";
        }else{
            if(!AutoInstall.AllowsFocus(Home,g,link)||!steamWatch.Includes(g))return "Check this game’s saved profile and watched drive.";
            if(Compare.RestrictedName(games,name))return "This name overlaps a protected or pending game. Open Lossless Scaling directly.";
            if(!steamWatch.Includes(helper))return "Check the Lossless Scaling installation and watched drives.";
        }
        if(profileWrite!=File.GetLastWriteTimeUtc(Lossless.FileName))return "Waiting for the latest Lossless Scaling settings.";
        return "";
    }
    void ScalingPanel(Game g,StackPanel panel){
        var line=Txt("",13,Purple,true);
        var state=Txt("",15,White,true);
        var hint=Txt("",13,Muted);
        var slot=Stack();
        Put(slot,line);Gap(slot,7);Put(slot,state);Gap(slot,6);Put(slot,hint);
        Put(panel,Box(slot,16,InkBrush("#141720"),10));Gap(panel,14);
        updatePage=delegate{
            if(Selected!=g||g.Scaling==null)return;
            var link=g.Scaling;
            var prior=Latest(g);
            var file=System.IO.Path.GetFileName(link.File);
            line.Text=(link.Target==0?"SAVED PROFILE":(link.Shared?"SHARED   /   ":"ADAPTIVE   /   ")+link.Target+" FPS TARGET")+(file==null?"":"     ·     "+file);
            line.ToolTip=link.File;
            var choice=AutoInstall.Choice(Home,g,link.File);
            if(choice==ScalingChoice.PreferExternal)line.Text+="   ·   KEEP LSFG";
            Game helper;
            string exe=HelperFile(games,out helper);
            var presence=ProbeHelper(exe);
            string issue;
            try{issue=StartupIssue(g,exe==null?null:helper,choice);}
            catch(Exception ex){
                if(Game.DiskFault(ex))HaltMonitoring();
                issue="Couldn’t verify automatic startup. Check Game watch and the saved profile.";
            }
            var now=DateTime.UtcNow;
            var recent=RecentScaling(g,now);
            if(recent!=null&&now-recent.Seen>=TimeSpan.FromSeconds(6))recent=null;
            var status=ScalingStatus.Dashboard(link,issue,presence,recent,prior!=null&&prior.Consumed,now);
            state.Foreground=status.Warning?Amber:presence==HelperPresence.Present?Green:White;
            state.Text=status.Title;hint.Text=status.Detail;
        };
        updatePage();
    }
    void SwitchSR(Game g){
        if(Selected!=g||busy||diskStopped||!g.AstralGame||g.BrowseOnly&&!g.ManagedSR)return;
        bool restore=g.ManagedSR;
        if(!Confirm(g,restore?"Close the game first. Restore the two original upscaling settings and move FrameDeck's verified NVIDIA runtime to a backup?":"Install NVIDIA's signed DLSS upscaler and request Quality? The game must be closed. FrameDeck backs up its INI and leaves built-in FSR 3 frame generation selected. The verified SDK may be downloaded."))return;
        Execute(g,delegate{
            if(restore)return "Upscaling restored. Files saved in "+Astral.Restore(g);
            Astral.Install(g,RuntimeSet.Acquire());
            return "DLSS Quality requested. Launch from RecompLauncher.";
        });
    }
    void Basic(Game g){
        if(g.BrowseOnly){
            string picker=LaunchPadApps.Picker(g);
            var start=Stack();
            bool direct=GamePlay.Route(g)!=null;
            Put(start,Heading(g.ReviewLaunch?"Check installation":direct?"Session only":picker==null?"Open manually":"Choose in "+picker,
                g.ReviewLaunch?"\uE7BA":direct?"\uE768":"\uE8A7"));Gap(start,7);
            if(picker!=null&&updatePicker!=null){
                pickerNote=Put(start,Txt("",14,White));updatePicker();Gap(start,5);
            }
            Put(start,Txt(g.ReviewLaunch?"Resolve the installation warning before playing.":
                !direct&&picker==null?"Open the game in its original launcher. FrameDeck leaves graphics settings alone.":
                "This game stays in your library until you exit FrameDeck. Its graphics settings stay unchanged.",13,Muted));
            Put(below,Box(start,19));Gap(below);
        }
        string loader=LoaderHelp(g);
        if(loader!=""){
            Put(below,Box(Pair(CopyBlock("Existing loader detected",loader),Btn("Review setup",null,()=>Section(SetupTab))),18));Gap(below);
        }
        if(g.Recomp)RecompPanel(g);
        if(g.ManualStatus==""&&!g.TuningPaused&&!g.Deferred&&lsfg.Enabled&&!g.HasEncore&&g.CanSelectExternal&&g.External==""&&!g.ReviewLaunch&&
            (g.Blocked||g.Info.Protected||g.Info.Multiplayer||g.BrowseOnly||g.HasInputProxy)){
            Put(below,Box(Pair(CopyBlock("Lossless Scaling","Set a per-game FPS target for borderless or windowed play. Check game rules and disable other frame generation first."),
                Btn("Set up LSFG",null,()=>OpenLossless(null,null))),18));Gap(below);
        }
        if(!g.Deferred&&!g.Desktop&&g.External!=""&&!Hardware.Current.Legacy){
            Put(below,Box(CopyBlock(Hardware.Current.Name,Hardware.Current.Guide(g))));Gap(below);
        }
        var panel=Stack();Put(below,Box(panel,23));
        Put(panel,Heading(g.RecompListing?"RecompLauncher":g.Recomp&&g.External==""?(g.Exe==null?"Waiting for setup":"Game graphics"):g.Desktop?"Desktop profile":g.Deferred?"Cached game":g.External!=""?"Lossless Scaling":g.Ready||g.EncoreReady||Package.Managed(g)?"Frame generation":g.BrowseOnly&&!g.ReviewLaunch?"Graphics advice":"Compatibility","\uE946"));
        Gap(panel,14);
        if(g.Scaling!=null&&!busy)ScalingPanel(g,panel);
        Put(panel,Txt(g.RecompListing?g.Reason:g.Desktop?"External LSFG profile. Select the same executable again to remove it.":g.Deferred?"This library is listed in Steam. Game files have not been checked on "+Drive(g)+" and installation is disabled.":Clean(reason.Text),14,Muted));
        if(g.Recomp&&g.Exe!=null&&g.External==""){
            Gap(panel,9);Put(panel,Txt(System.IO.Path.GetFileName(g.Exe)+"   ·   "+(g.Launcher.Release??"Local installation"),13,Purple));
            if(g.AstralGame){
                Gap(panel,8);Put(panel,Txt("Encore is excluded after a Vulkan startup crash on version 1.25.1.",13,Muted));
            }
        }
        if(!g.Deferred&&activity.Text!=""&&g.External==""){
            Gap(panel,8);Put(panel,Txt(Clean(activity.Text),13,Purple));
        }
        if(g.Learned){
            Gap(panel,12);Put(panel,CopyBlock("Rendering process",g.RendererProof+"   ·   "+System.IO.Path.GetFileName(g.Exe)));
        }else if(g.CanObserve&&g.External==""&&steamWatch!=null&&(g.Launcher==null||steamWatch.Other)){
            Gap(panel,12);Put(panel,CopyBlock("Waiting for gameplay","Play with the game in focus. FrameDeck checks sustained 3D activity and can set up LSFG after you exit."));
        }
        if(!g.Deferred&&g.External!=""&&!g.HasEncore){
            string why=g.Learned?"The renderer was identified separately from the launcher. External scaling leaves the game files unchanged.":g.Info.Protected||g.Blocked?"Protected game. In-game mods are blocked.":g.Platform=="Xbox"?"Xbox identifies the game executable. FrameDeck uses an external profile and leaves the package untouched.":g.Info.Multiplayer?"Steam lists multiplayer features. Encore stays off even if you play solo.":g.Info.NeedsNetwork?"Steam lists an internet requirement. Encore stays off.":!g.FoundFG?g.FoundSR?"DLSS upscaling is present without native frame generation.":"No native DLSS Frame Generation plugin found.":g.EncoreReady?"Compatible plugins found. An external profile is saved.":g.Reason;
            if(why!=""&&!g.Learned){Gap(panel,12);Put(panel,CopyBlock("Why this setup",why));}
        }
        if(!g.Deferred&&factor.Visible&&factor.Enabled){
            Divider(panel,18);Put(panel,Txt("Generation mode",14,White,true));Gap(panel,10);
            var row=Put(panel,new WrapPanel());
            for(int i=0;i<factor.Items.Count;i++){
                int n=i;
                var b=Put(row,Btn(factor.Items[i],null,()=>{factor.SelectedIndex=n;RefreshDetails(false);},false));
                if(i==factor.SelectedIndex){b.Foreground=Purple;b.BorderBrush=Purple;b.Background=InkBrush("#302B46");}
                b.Margin=new Thickness(0,0,8,8);
            }
            Gap(panel,9);var controls=Put(panel,new WrapPanel());
            if(primary.Enabled||Package.Managed(g)){var apply=Put(controls,Btn(primary.Text,null,()=>Apply(null,null),primary.Enabled));apply.IsEnabled=primary.Enabled;}
            else if(choose.Enabled)Put(controls,Btn("Choose SM86 ZIP","\uE8B7",()=>Pick(null,null),true));
            if(undo.Enabled){var b=Put(controls,Btn(undo.Text,null,()=>UndoProfile(g),false,true));b.Margin=new Thickness(7,0,0,0);}
        }
        if(!g.Deferred){
            if(g.Ready||g.EncoreReady||g.HasEncore||Package.Managed(g)){Gap(panel,15);Put(panel,Txt("Use mods only in permitted offline games without anti-cheat.",13,Amber));}
            Divider(panel,13);
            var files=Stack();Gap(files,9);
            Put(files,Txt(g.Features==""?"Local installation":g.Features.Trim(),13,White,true));
            Gap(files,5);Put(files,Txt(location.Text,13,Muted));
            Details(panel,"Installation details",files);
        }
    }
    void UpdateDashboard(){
        try{
            if(page==PlayPage){if(refreshHome!=null)refreshHome();return;}
            if(page==HealthPage){if(refreshHealthRows!=null)refreshHealthRows();return;}
            if(page==2){RefreshHealth();return;}
            if(diskStopped)return;
            if(page==0){UpdateLibraryEncore();if(refreshLog!=null)refreshLog();if(updatePage!=null)updatePage();}
            else if(page==1)UpdateLaunchers();
        }
        catch(Exception ex){Notify(ex.Message);if(Game.DiskFault(ex))HaltMonitoring();}
    }
    static string SizeLabel(int[] size){return size!=null&&size.Length==2?size[0]+" × "+size[1]:"—";}
    // Keep the same visual tree across timer ticks. Never blank the chart
    // between two samples, even during an idle-to-live transition.
    internal sealed class TimingPlot {
        readonly Grid plot;
        readonly TextBlock upper,lower,emptyLabel;
        readonly Polygon area;
        readonly Polyline trace;
        readonly Line goal;
        readonly Border empty;
        readonly Viewbox graph;
        readonly Grid range;
        int priorTarget;
        bool priorRenderOnly;
        double[] prior;
        readonly bool expanded;
        internal TimingPlot(Grid panel,bool expanded){
            plot=panel;this.expanded=expanded;
            var layer=new Canvas{Width=540,Height=95};
            for(int i=1;i<4;i++)Put(layer,new Line{X1=0,X2=540,Y1=23*i,Y2=23*i,Stroke=LineColor});
            goal=Put(layer,new Line{X1=0,X2=540,Stroke=Green,StrokeThickness=1.25,StrokeDashArray=new DoubleCollection{4,4}});
            area=Put(layer,new Polygon{Fill=new LinearGradientBrush(Color.FromArgb(92,174,154,255),Color.FromArgb(0,174,154,255),90)});
            trace=Put(layer,new Polyline{Stroke=Purple,StrokeThickness=2,StrokeLineJoin=PenLineJoin.Round});
            range=Put(plot,new Grid{Width=35,HorizontalAlignment=HorizontalAlignment.Left});
            upper=Put(range,Txt("",11,Muted));upper.VerticalAlignment=VerticalAlignment.Top;
            lower=Put(range,Txt("",11,Muted));lower.VerticalAlignment=VerticalAlignment.Bottom;
            graph=Put(plot,new Viewbox{Child=layer,Stretch=Stretch.Fill,Margin=new Thickness(35,0,0,0)});
            var message=Stack();message.VerticalAlignment=VerticalAlignment.Center;
            Put(message,Glyph("\uE9D9",24,Purple)).HorizontalAlignment=HorizontalAlignment.Center;Gap(message,9);
            emptyLabel=Put(message,Txt("",14,White,true));emptyLabel.TextAlignment=TextAlignment.Center;
            empty=Put(plot,new Border{Background=Dark,CornerRadius=new CornerRadius(9),Child=message});
            Update(null,0,false);
        }
        internal void Update(SessionChart chart,int target,bool live,bool renderOnly=false){
            var values=chart==null?null:renderOnly?chart.Rendered:chart.Values;
            bool ready=values!=null&&values.Count>=2;
            if(!ready){
                string label=live?"Collecting 30 seconds of play…":"Play to see frame timing";
                if(prior==null&&emptyLabel.Text==label)return;
                emptyLabel.Text=label;prior=null;plot.ToolTip=null;
                plot.Height=expanded?111:143;
                ShowPart(empty,true);ShowPart(graph,false);ShowPart(range,false);return;
            }
            int marker=!renderOnly&&chart.Max>=2?target:0;
            if(prior!=null&&priorRenderOnly==renderOnly&&marker==priorTarget&&prior.SequenceEqual(values))return;
            priorRenderOnly=renderOnly;
            prior=values.ToArray();priorTarget=marker;
            double top=Math.Ceiling((values.Max()+3)/10)*10,bottom=Math.Max(0,Math.Floor((values.Min()-3)/10)*10);
            if(marker>0&&top>=marker*.75&&bottom<marker)top=Math.Max(top,marker+10);
            var points=new PointCollection();
            for(int i=0;i<values.Count;i++)points.Add(new Point(i*540.0/(values.Count-1),(top-values[i])*93/(top-bottom)+1));
            bool showGoal=marker>0&&top>=marker&&bottom<=marker;
            if(showGoal)goal.Y1=goal.Y2=(top-marker)*93/(top-bottom)+1;
            ShowPart(goal,showGoal);
            var fill=new PointCollection(points);fill.Add(new Point(540,95));fill.Add(new Point(0,95));
            points.Freeze();fill.Freeze();area.Points=fill;trace.Points=points;
            upper.Text=top.ToString("0");lower.Text=bottom.ToString("0");
            plot.ToolTip=(renderOnly?"Rendered":"Estimated")+" FPS over 30 seconds. Range "+values.Min().ToString("F0")+"–"+values.Max().ToString("F0")+" FPS.";
            plot.Height=expanded?111:83;
            ShowPart(range,true);ShowPart(graph,true);ShowPart(empty,false);
        }
    }
    // A multiplied frame-time estimate is never used as an observed presentation rate.
    Action<TimingPreview,bool,bool,string> RatePanel(StackPanel performance,bool expanded){
        var hitches=Txt("",12,Muted);
        var statusBadge=Txt("",12,Green,true);
        Put(performance,Pair(Heading("Frame rate","\uE9D9"),statusBadge));Gap(performance,16);
        var metrics=Put(performance,Columns());
        var first=Put(metrics,Stack());var last=Put(metrics,Stack());Grid.SetColumn(last,1);
        var real=Put(first,Txt("—",30,White,true)); Put(first,Txt("Rendered FPS",13,Muted));
        var batch=Put(last,Txt("—",30,Purple,true)); Put(last,Txt("Presentation FPS",13,Muted));
        batch.ToolTip="Median across software presentation batches in the rendering interval.";
        Gap(performance,15);
        var plot=Put(performance,new Grid{Height=expanded?111:83,ClipToBounds=true});
        Gap(performance,9);
        var trace=new TimingPlot(plot,expanded);
        var graphNote=Put(performance,Txt("Reading local timing…",12,Muted));
        var lows=Txt("",13);var tail=Txt("",13);
        if(expanded){Divider(performance,15);Put(performance,Pair(lows,tail));Gap(performance,8);Put(performance,hitches);}
        Gap(performance,8);
        var limits=Put(performance,Txt("Generated FPS and display output unknown.",12,Muted));
        return delegate(TimingPreview snapshot,bool live,bool held,string issue){
            var chart=snapshot==null?null:snapshot.Chart;
            bool render=chart!=null&&chart.Real>0&&chart.Real<=2000&&chart.Tail>0&&chart.Tail<=2000;
            bool csv=chart!=null&&snapshot.CsvOnly;
            var scene=render&&live&&issue==null&&!csv?snapshot.Scene:null;
            var windows=scene==null?default(RateWindows):RateWindows.Read(snapshot);
            bool paired=scene!=null&&windows.Paired;
            string at=scene==null?"":scene.End.ToLocalTime().ToString("HH:mm:ss");
            statusBadge.Text=snapshot==null?"Unavailable":csv?"CSV only":issue!=null?"Unverified":
                !live?"Last session":held?"Last focused":paired?"Same interval":"Sampling";
            statusBadge.Foreground=paired&&!held?Green:Amber;
            ShowPart(metrics,render);
            real.Text=render?chart.Real.ToString("F1"):"—";
            batch.Text=paired?scene.BatchFps.ToString("F1"):"—";
            AutomationProperties.SetName(real,render?"Rendered "+real.Text+" FPS":"Rendered rate unavailable");
            AutomationProperties.SetName(batch,paired?"Software presentation median "+batch.Text+" FPS":"Presentation rate unknown");
            trace.Update(render?chart:null,0,live,true);
            graphNote.Text=!render?(snapshot==null?"Timing unavailable.":issue??"Waiting for render timing."):
                csv?"Rendered only · launch unverified":issue!=null?"Rendered only · check the setup below":
                !live?"Rendered only · last session":scene==null?"Waiting for a focused sample.":
                paired?"Rendered trace · matching interval at "+at:
                windows.Same==false?"Different windows · retry in focus":"Window match unknown · retry in focus";
            limits.Text=(paired?"Software median. ":"")+"Generated FPS and display output unknown.";
            if(render){
                    hitches.Text=chart.Hitches+" rendered intervals ≥ 50 ms   ·   Slowest "+chart.Worst.ToString("F1")+" ms";
                    lows.Text=chart.Low.ToString("F1")+" FPS   ·   1% low";tail.Text=chart.Tail.ToString("F1")+" ms   ·   P99 frame time";
            }else hitches.Text=lows.Text=tail.Text="";
        };
    }
    void Overview(Game g,bool expanded){
        string cfg=Neural.Settings(g),mode=Clean(Encore.Mode(g));
        string request=Neural.Setting(cfg,"dlssSrPreset","game").ToUpperInvariant();
        var q=g.Tuning;
        var cards=Columns(1.07,1);
        var performance=Stack();var right=Stack();
        var a=Box(performance,20);var b=Box(right,20);
        var evidence=Stack();var sampleLabel=Txt("",12,Muted);
        var verdict=Txt("",17,White,true);var metering=Txt("",13,Green,true);
        var load=Txt("",13,Muted);var adviceLine=Txt("",13,White);

        if(expanded){
            Put(below,Box(evidence,18));Gap(below,14);
            Put(evidence,Pair(verdict,sampleLabel));Gap(evidence,9);Put(evidence,metering);
            Gap(evidence,6);Put(evidence,load);Gap(evidence,8);Put(evidence,adviceLine);
        }
        Put(below,cards);Put(cards,a);Grid.SetColumn(b,1);Put(cards,b);
        a.Margin=new Thickness(0,0,8,0);b.Margin=new Thickness(8,0,0,0);
        var paintRates=RatePanel(performance,expanded);
        Put(right,Heading("Game profile","\uE713"));Gap(right,19);
        var fg=Fact(right,"Frame generation","Encore");Divider(right);
        var sr=Fact(right,"DLSS model",request);Divider(right);
        var res=Fact(right,"Output","—");Divider(right);
        TextBlock input=null;
        if(expanded){input=Fact(right,"Render input","—");Divider(right);}
        var nr=Fact(right,"Neural Rendering","—");Divider(right);
        var tuning=Fact(right,"Auto tune","—");
        var advice=Stack();Gap(below,16);Put(below,Box(advice,19));
        var heading=Txt("",15,White,true);var note=Txt("",13,Muted);
        var text=Stack();Put(text,heading);Gap(text,5);Put(text,note);text.Margin=new Thickness(0,0,17,0);
        bool held=q.Held&&benchmark.Enabled;
        var manage=Btn(expanded?"Overview":held?"View trials":"Performance",expanded?"\uE80F":"\uE9D9",()=>ChooseGameTab(expanded?0:held?2:1));
        Put(advice,Pair(text,manage));
        Gap(below,18);
        var keyrow=Put(below,new WrapPanel{HorizontalAlignment=HorizontalAlignment.Center});
        foreach(string pair in Neural.Shortcuts(g,false).Split(new[]{"     /     "},StringSplitOptions.RemoveEmptyEntries)){
            var split=pair.Trim().Split(new[]{"   "},2,StringSplitOptions.RemoveEmptyEntries);
            if(split.Length==2)Put(keyrow,Chip(split[0],White,InkBrush("#262A36")));
            string label=split.Last().Replace("NR","Neural Rendering");
            Put(keyrow,Txt(label,12,Muted)).Margin=new Thickness(8,0,21,0);
        }
        TextBlock comparison=null,progress=null,detailsLive=null;Button reset=null;
        if(expanded){
            Gap(below);var extra=Stack();Put(below,Box(extra));
            Put(extra,Heading("Neural Rendering test","\uE9D2"));Gap(extra);
            comparison=Put(extra,Txt("",14));Gap(extra,6);progress=Put(extra,Txt("",13,Muted));Gap(extra,9);detailsLive=Put(extra,Txt("",13,Muted));
            Gap(extra,14);reset=Put(extra,Btn("Retest NR",null,()=>{
                if(busy||q.Held||!Neural.Enrolled||!AutoNR.Enabled||Selected!=g)return;
                if(Ask("Clear the saved Neural Rendering comparison for this game and test again during focused play?","Retest Neural Rendering")){
                    g.Comparison.Reset();UpdateDashboard();
                }
            }));reset.HorizontalAlignment=HorizontalAlignment.Left;
        }
        DateTime due=DateTime.MinValue;
        bool? paintedLive=null;
        Action<TimingPreview> paint=delegate(TimingPreview snapshot){
            if(snapshot==null){
                // Keep the Play guard during a write, but retire the previous launch's metrics.
                due=DateTime.UtcNow.AddSeconds(8);
                paintRates(null,isLive,false,null);
                sampleLabel.Text=metering.Text=load.Text=adviceLine.Text="";
                load.ToolTip=note.ToolTip=null;
                verdict.Text=heading.Text="Waiting for session data";
                note.Text="FrameDeck will retry automatically.";
                fg.Text=sr.Text=res.Text=nr.Text="—";
                if(expanded)input.Text="—";
                return;
            }
            var live=snapshot.State;isLive=snapshot.Running;
            var scene=snapshot.Scene;
            bool heldSample;
            string waiting=snapshot.DashboardIssue(DateTime.UtcNow,out heldSample);
            bool overlap=EnhancementEvidence.Overlapping(g);
            if(overlap)waiting=EnhancementEvidence.ResolveOverlap;
            if(waiting!=null||snapshot.CsvOnly)scene=null;
            if(playButton!=null&&paintedLive!=isLive){
                paintedLive=isLive;
                playButton.IsEnabled=!isLive&&!busy&&!diskStopped;
                playButton.Background=isLive?InkBrush("#173C36"):Purple;
                playButton.Foreground=isLive?Green:Dark;
                playButton.Opacity=1;
                playButton.ToolTip=isLive?"Already running":"Launch through "+g.Platform;
                AutomationProperties.SetItemStatus(playButton,isLive?"Running":"");
                var playRow=(StackPanel)playButton.Content;
                ((TextBlock)playRow.Children[0]).Text=isLive?"\uE9D9":"\uE768";
                var caption=(TextBlock)playRow.Children[1];
                caption.Text=isLive?"In game":"Play via "+g.Platform;
            }
            string goal=snapshot.Target>0?snapshot.Target+" FPS goal":"Target unverified";
            due=DateTime.UtcNow.AddSeconds(isLive?4:live==null?6:12);
            string at=scene==null?"":scene.End.ToLocalTime().ToString("HH:mm:ss");
            if(expanded){
                verdict.Text=scene==null?"Waiting for focused play":scene.Limit+"   ·   "+scene.Factor+"×";
                sampleLabel.Text=scene==null?goal:"Focused sample   ·   "+at;
                metering.Text=scene==null?"":scene.Batches<5?"Too few presentation batches":
                    scene.BatchFps.ToString("F0")+" FPS median   ·   "+(scene.Target>0?scene.HitRate.ToString("F0")+"% of "+scene.Batches+" batches reached "+scene.Target:"Target unverified");
                load.Text=scene==null?"Play with generation active for about 40 seconds. A stable sample stays visible when you switch back here.":
                    "GPU "+scene.Gpu.ToString("F1")+" ms at "+scene.Util.ToString("F0")+"%   ·   Simulation "+scene.Sim.ToString("F1")+" ms"+(scene.Target>0?"   ·   Budget "+scene.Budget.ToString("F2")+" ms":"")+
                    (scene.Vram>0?"   ·   VRAM "+scene.Vram.ToString("F0")+"%":"");
                load.ToolTip=scene==null?null:"Medians over 30 seconds of focused play. GPU P90 "+scene.P90.ToString("F1")+" ms. Memory covers the whole GPU.";
                adviceLine.Text=scene==null?"Requires Encore GPU telemetry and fresh Reflex timings.":scene.Advice(g.AppId);
                ShowPart(metering,scene!=null);
            }
            paintRates(snapshot,isLive,heldSample,waiting);
            var gen=isLive?live.frameGeneration:null;
            fg.Text=overlap?EnhancementEvidence.Overlap:isLive?live.GenerationLabel():mode;
            fg.Foreground=overlap?Amber:waiting==null&&gen!=null&&gen.state=="active"&&gen.multiplier>=2&&gen.multiplier<=6?Green:White;
            var up=live==null?null:live.superResolution;
            string model=isLive&&up!=null?up.preset:null;
            sr.Text=String.IsNullOrWhiteSpace(model)?request=="GAME"?"Game default":request+" requested":model.ToUpperInvariant();
            res.Text=up==null?"—":(isLive?"":"Last  ")+SizeLabel(up.output);
            nr.Text=isLive&&live.neuralRendering!=null?(live.neuralRendering.state=="active"?"On":live.neuralRendering.state=="off"?"Off":live.neuralRendering.state):File.Exists(g.At(Neural.FileName))?"File present":"Not installed";
            tuning.Text=q.Held?"Paused":!Quality.Enabled||!AutoNR.Enabled||!Neural.Enrolled?"Off":q.plan!=null&&!q.Observed(DateTime.UtcNow)?"Waiting":q.Trial!=null&&q.Trial.Active?q.Trial.Phase:q.plan!=null&&(q.plan.Pending||q.plan.Queued!=null)?"Pending":q.plan!=null&&q.plan.Final?"Complete":"Enabled";
            tuning.Foreground=q.Held?Amber:White;
            heading.Text=!expanded&&scene!=null?FocusedSummary(scene):q.Held?"Tuning paused for this game":!isLive?"Before you play":gen==null||gen.state!="active"?"Check frame generation":"Session details";
            note.ToolTip=scene==null?null:"Based on software presentation batches during 30 seconds of focused play. Actual display output can differ.";
            note.Text=!expanded&&scene!=null?scene.Advice(g.AppId):q.Held?"FrameDeck is monitoring only. Your current settings stay in place.":isLive?live.Guidance(g):"Use DirectX 12 and turn on DLSS Frame Generation in the game.";
            if(waiting!=null){
                heading.Text=overlap?EnhancementEvidence.Overlap:"Timing needs verification"; note.Text=waiting;
                if(expanded){ load.Text=waiting; adviceLine.Text=""; verdict.Text=overlap?"Check setup":"Collecting timings"; }
            }
            if(expanded){
                input.Text=SizeLabel(up==null?null:up.render);
                reset.IsEnabled=!q.Held&&Neural.Enrolled&&AutoNR.Enabled&&!busy&&!g.Comparison.InProgress;
                comparison.Text=g.Comparison.Result==""?"No matched results yet.":g.Comparison.Result;
                progress.Text=q.MonitorOnly?"Live stats stay available. Automatic tests are off for this game.":q.Held?"Neural Rendering tests are paused.":!Neural.Enrolled||!AutoNR.Enabled?"Turn on Neural Rendering tests in Settings.":g.Comparison.Progress;
                detailsLive.Text=mode+"   ·   Requested model "+request;
            }
        };
        updatePage=delegate{if(Selected==g&&DateTime.UtcNow>=due)RequestPreview(g,paint);};
        updatePage();
    }
    bool Ask(string question,string caption){
        return FlowDialog.Confirm(this,caption,question,"Continue");
    }
    void TuningPage(Game game){
        var q=game.Tuning;
        var main=Stack();Put(below,Box(main));
        var label=Put(main,Txt("",19,White,true));Gap(main,6);
        var progress=Put(main,Txt("",14,Muted));Gap(main,14);
        var graphics=Put(main,Txt("",13,Purple));Gap(main,10);
        var load=Put(main,Txt("",13,Muted));
        var grid=Stack();Gap(below,16);Put(below,Box(grid));
        var scoreTitle=Put(grid,Txt("Test results",17,White,true));Gap(grid);
        var data=Put(grid,Stack());Gap(grid,9);
        var scoreHelp=Put(grid,Txt("",12,Muted));
        Gap(below,15);var row=Put(below,new WrapPanel());
        var hold=Put(row,Btn(q.MonitorOnly?"Leave monitor mode":"Monitor only",null,()=>{
            if(busy||Selected!=game)return;
            if(q.MonitorOnly&&!Ask("Allow automated tests again when eligible? Any separate safety pause stays in place.","Leave monitor mode"))return;
            q.SetMonitorOnly(!q.MonitorOnly);
            if(!q.Held)Reconsider(game);
            Section(2);
        }));
        var enable=Put(row,Btn("Open settings","\uE713",()=>OpenTuningSettings(),true));
        var retest=Put(row,Btn("Retest game","\uE72C",()=>{
            if(!Neural.Enrolled||!AutoNR.Enabled||!Quality.Enabled){OpenTuningSettings();return;}
            if(Ask("Reset this game’s DLSS history and restart trials? Managed graphics changes will be restored first. Close the game before continuing.","Retest game")){q.Reset(false);Section(2);}
        },true));
        var restore=Put(row,Btn("Restore & pause",null,()=>{
            if(Ask("Restore the original managed settings for this game and pause tuning? Close the game first.","Restore settings")){q.Reset(true);Section(2);}
        }));
        var undoNative=Put(row,Btn("Restore graphics",null,()=>{
            if(Ask("Undo managed graphics changes for this game? Close the game first.","Restore graphics")){q.RestoreGraphics();Section(2);}
        }));
        var test=Put(row,Btn("Test menu edit",null,()=>{
            if(!q.CanTestMenu)return;
            var step=q.Trial.Step;
            if(Ask("Already applied "+step.Label+" in the game? Compare that saved edit and allow rollback on exit if it underperforms? A live change can cause a stall.","Test menu edit"))q.TestMenu(step);
        }));
        foreach(Button button in row.Children)button.Margin=new Thickness(0,0,9,8);
        var hint=Put(below,Txt("",13,Muted));
        string key=null;
        updatePage=delegate{
            var s=Live.Read(game);bool running=s!=null&&s.Running(game);
            label.Text=q.MonitorOnly?"Monitor only":q.Held?"Paused for this game":Clean(q.Summary());
            progress.Text=q.MonitorOnly?"Choose Leave monitor mode to allow tests again. A separate pause stays in place.":
                q.Held?(q.plan.HasEdits?"Review pending changes. Close the game and choose Restore & pause.":
                    String.IsNullOrWhiteSpace(q.Progress)?"No automatic changes are scheduled. Retest after closing the game to resume.":Clean(q.Progress)):
                q.CanTestMenu?"The next change applies after exit. To test sooner, apply only the queued change in the game, then choose Test menu edit.":Clean(q.Progress);
            graphics.Text=Clean(q.GraphicsSummary);load.Text=Clean(q.LastLoad);
            bool enabled=Neural.Enrolled&&AutoNR.Enabled&&Quality.Enabled;
            ShowPart(enable,!enabled||!Quality.Follow);
            hold.IsEnabled=!busy;
            ShowPart(hold,!q.Held||q.MonitorOnly);
            ShowPart(retest,!q.MonitorOnly&&enabled&&q.plan!=null&&!q.plan.Pending&&!q.plan.StopAfterReturn);
            ShowPart(restore,!q.MonitorOnly&&q.plan!=null);
            ShowPart(load,!String.IsNullOrWhiteSpace(load.Text));
            retest.IsEnabled=restore.IsEnabled=!running&&!busy;undoNative.IsEnabled=!running&&!busy;
            ShowPart(undoNative,!q.MonitorOnly&&q.Trial!=null&&q.Trial.Steps.Any(x=>x.Applied||x.Started)&&!q.plan.Pending&&!q.plan.StopAfterReturn);
            ShowPart(test,q.CanTestMenu&&running);
            hint.Text=running?"Close the game before retesting or restoring settings.":"Global automation controls are in Settings.";
            bool scored=q.plan!=null&&q.plan.Rows.Count>0;
            scoreTitle.Text=!scored?"Test results":(q.Observed(DateTime.UtcNow)?"Test results":"Previous results")+"   ·   "+q.plan.Goal+" FPS target";
            scoreHelp.Text=scored?"At goal shows the weakest of three 30 s tests. Passing requires "+TrialResult.RequiredBase(q.plan.Goal).ToString("0.##")+" rendered and "+q.plan.Goal+" estimated FPS in at least 90% of seconds, plus stable frame times.":"Timing starts after FrameDeck verifies the game display, driver and active settings.";
            string next=q.plan==null?"":q.plan.Scope+"|"+q.plan.Hz+"|"+q.plan.Rows.Count+"|"+q.plan.Ignored.Count+"|"+q.plan.Final+"|"+q.plan.Current;
            if(next==key)return;key=next;data.Children.Clear();
            if(q.plan==null||q.plan.Rows.Count+q.plan.Ignored.Count==0){Put(data,Txt("No completed trials yet.",14,Muted));return;}
            var best=q.plan.Best();
            Scores(data,new[]{"Model & scale","Est. FPS","Real FPS","1% low","P99","At goal","Limit","Result"},Muted);
            foreach(var r in q.plan.Rows)Scores(data,new[]{QualityPlan.Name(r.Actual),r.Output.ToString("F1"),r.Real.ToString("F1"),r.Low.ToString("F1"),r.Tail.ToString("F1")+" ms",r.HasCoverage?r.Coverage.ToString("F0")+"%":"—",r.Limit??"—",(r==best?"Best · ":"")+(r.Pass?"Pass":r.Output<r.Goal?"Below "+r.Goal:!r.HasCoverage?"Retest":"Pacing")},r==best?Green:White);
            foreach(var skipped in q.plan.Ignored)Scores(data,new[]{QualityPlan.Name(skipped),"—","—","—","—","—","—","Unverified"},Muted);
        };
        updatePage();
    }
    static void Scores(StackPanel table,string[] values,Brush color){
        var grid=Put(table,new Grid());
        double[] sizes={1.55,.88,.84,.76,.92,.8,1,1.38};
        for(int i=0;i<values.Length;i++){
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(sizes[i],GridUnitType.Star)});
            var t=Put(grid,Txt(values[i],12,color,true));t.Margin=new Thickness(0,6,5,6);Grid.SetColumn(t,i);
        }
        Divider(table,2);
    }
    void GlobalTitle(string heading,string caption){
        globalBody.Children.Clear();Put(globalBody,Txt(heading,29,White,true));Gap(globalBody,6);
        Put(globalBody,Txt(caption,14,Muted));Gap(globalBody,23);
    }
    readonly Dictionary<string,Button> settingButtons=new Dictionary<string,Button>();
    void SettingRow(Panel parent,string name,string info,bool on,Action change,bool first=false){
        if(!first)Divider(parent,15);
        var toggle=Btn(on?"On":"Off",null,()=>{
            int previous=settingsTab;
            change();SettingsPage();
            Button replacement;
            if(previous==settingsTab&&settingButtons.TryGetValue(name,out replacement))replacement.Focus();
            else activeSettingsLink.Focus();
        });
        settingButtons[name]=toggle;
        var switchTrack=new Border{Width=33,Height=18,CornerRadius=new CornerRadius(9),Background=on?Purple:InkBrush("#595F72"),Margin=new Thickness(10,0,0,0),Child=new Ellipse{Fill=on?Dark:White,Width=12,Height=12,Margin=new Thickness(3),HorizontalAlignment=on?HorizontalAlignment.Right:HorizontalAlignment.Left}};
        Put((StackPanel)toggle.Content,switchTrack);
        toggle.Padding=new Thickness(6);toggle.ToolTip=on?"Turn off":"Turn on";
        toggle.Background=ClearBrush;toggle.Foreground=on?Purple:Muted;
        toggle.Margin=new Thickness(20,0,0,0);toggle.Width=88;toggle.IsEnabled=!busy;
        AutomationProperties.SetName(toggle,name+(on?" enabled":" disabled"));
        Put(parent,Pair(CopyBlock(name,info),toggle));
    }
    TextBlock healthTitle,healthDetail;
    readonly Dictionary<int,Button> healthButtons=new Dictionary<int,Button>();
    void HealthButton(Grid row,int column,int which,string label,string tip,Brush color){
        var labelPanel=Stack();
        Put(labelPanel,Txt("",19,color,true));Gap(labelPanel,2);
        Put(labelPanel,Txt(label,12,Muted));
        var b=Btn("",null,()=>HealthFilter(which),false,false,tip);
        b.Content=labelPanel;b.Background=Dark;b.HorizontalContentAlignment=HorizontalAlignment.Left;
        b.Padding=new Thickness(12,8,8,8);b.Margin=new Thickness(column==0?0:6,0,0,0);
        row.ColumnDefinitions.Add(new ColumnDefinition());Grid.SetColumn(b,column);Put(row,b);
        healthButtons[which]=b;
    }
    void RefreshHealth(){
        if(healthTitle==null)return;
        string state=health.State(DateTime.UtcNow,steamWatch!=null,diskStopped,WatchPlaying,polling||busy);
        healthTitle.Text="Game watch    ·    "+state;
        healthTitle.Foreground=state=="Watching"?Green:state=="Check failed"||state=="Check overdue"||diskStopped?Amber:Purple;
        healthDetail.Text=diskStopped?"Check your drives before scanning again.":steamWatch==null?"Turn on Watch Steam installs below to check for new games in the background.":
            health.Failed||health.Overdue(DateTime.UtcNow)?health.Summary():
            health.Deferred&&WatchPlaying?"Library checks will resume automatically. Live monitoring stays available.":
            health.Checks==0?"Waiting for the first library check.":"Last checked "+health.Last.ToLocalTime().ToString("t")+"    ·    "+(WatchingStores?"Steam and other launchers":"Steam only");
        var sweep=steamWatch==null?null:steamWatch.LastSweep;
        string detail=sweep==null||diskStopped||health.Failed?"":sweep.Summary;
        healthDetail.ToolTip=health.Summary()+(detail==""?"":"\n"+detail);
        AutomationProperties.SetHelpText(healthDetail,(string)healthDetail.ToolTip);
        foreach(var pair in healthButtons){
            int count=games.Count(g=>HealthMatch(g,pair.Key));
            var button=pair.Value;
            var block=(TextBlock)((StackPanel)button.Content).Children[0];
            string number=!inventoryLoaded||diskStopped?"—":count.ToString();
            if(block.Text!=number){
                block.Text=number;
                AutomationProperties.SetName(button,filterNames[pair.Key]+" "+number);
            }
            button.IsEnabled=inventoryLoaded&&!busy&&!diskStopped&&count>0;
        }
    }
    void SettingsPage(){
        globalBody.Children.Clear();
        healthTitle=healthDetail=null;healthButtons.Clear();settingButtons.Clear();
        var gpu=Hardware.Current;
        var setup=AutoInstall.Load(Home);
        Put(globalBody,Txt("Settings",29,White,true));Gap(globalBody,6);
        SettingsTabs(gpu.Legacy&&setup.AllowNeural);
        if(settingsTab==2){LibraryTools();return;}
        var controls=Stack();
        if(settingsTab==1){
            var intro=Stack();Put(globalBody,Box(intro,19));Gap(globalBody);
            Put(intro,Heading("Automatic testing","\uE9D9"));Gap(intro,7);
            Put(intro,Txt("Tests run in eligible offline Encore games. Paused games stay paused. You can review results in each game’s Auto tune tab.",13,Muted));
            Put(globalBody,Box(controls,22));
            TuningSettings(controls);
            return;
        }
        var output=DisplayTarget.Primary(false);
        var device=Stack();
        Put(device,Txt(gpu.Name,16,White,true));Gap(device,4);Put(device,Txt(gpu.Guide(null),13,Muted));
        var display=Chip(output.Known?output.Width+" × "+output.Height+"    ·    "+output.Hz+" Hz":"Display unknown",Purple,InkBrush("#27233D"));
        display.Margin=new Thickness(15,0,0,0);
        var hardware=Pair(device,display);
        Put(globalBody,hardware);Gap(globalBody,20);
        var status=Stack();Put(globalBody,Box(status,18));Gap(globalBody);
        Put(status,healthTitle=Txt("",15,Purple,true));Gap(status,5);
        Put(status,healthDetail=Txt("",13,Muted));Gap(status,14);
        var totals=new Grid();Put(status,totals);
        HealthButton(totals,0,VerifiedFilter,"Encore verified","Verified installation files. Check in-game activation during play.",Green);
        HealthButton(totals,1,MatchedFilter,"LSFG matched","A profile matches the game. Actual frame generation requires gameplay evidence.",Green);
        HealthButton(totals,2,WaitingFilter,"Needs gameplay","Play normally to let FrameDeck identify the rendering process.",Purple);
        HealthButton(totals,3,ReviewFilter,"Install issues","See conflicting profiles, unverified installations and launcher errors.",Amber);
        RefreshHealth();
        Gap(status,12);
        Put(status,Btn("Review all games","\uE9D9",()=>Navigate(HealthPage)));
        Put(globalBody,Box(controls,22));
        SettingRow(controls,WatchGuide.Auto,setup.Invalid?"Saved preference unreadable or outdated. Enable Auto setup to review and replace it.":setup.Enabled&&!setup.Full?"Legacy mode is enabled. Select On to upgrade or turn it off.":gpu.Legacy&&!setup.External?"Choose a frame generator and back up older NVIDIA plugins before updating eligible games on watched drives.":"Set up external profiles for eligible games. No mod download or game DLL changes.",setup.Enabled,()=>ToggleAuto(null,null),true);
        SettingRow(controls,WatchGuide.Steam,WatchDescription(),steamWatch!=null,ToggleWatch);
        SettingRow(controls,WatchGuide.Stores,WatchingStores?"Check RecompLauncher, GOG, Epic, Ubisoft, Xbox and supported game folders for updates.":"Requires Auto setup and Steam monitoring. You can also find games manually in Launchers.",WatchingStores,ToggleStores);
        if(!diskStopped)try{
            if(setup.Full&&(gpu.Native||gpu.Legacy&&!setup.External)){
                bool automatic=GameFrameSettings.Automatic(Home);
                SettingRow(controls,WatchGuide.Graphics,"Game watch backs up settings after exit. It can add a missing switch or create Engine.ini when it recognizes the game's format.",automatic,delegate{
                    if(busy||polling)return;
                    try{GameFrameSettings.SetAutomatic(Home,!automatic);SettingsPage();}
                    catch(Exception error){if(Game.DiskFault(error))HaltMonitoring();else Notify(error.Message);}
                });
            }
            bool coverage=AdaptiveCoverage.Enabled(Home);
            SettingRow(controls,WatchGuide.Coverage,setup.Full&&steamWatch!=null?"Share compatible profiles across games, including online titles. This setting does not open the helper at startup.":"Requires Auto setup and Watch Steam installs.",coverage,ToggleCoverage);
            SettingRow(controls,"Open Lossless Scaling with FrameDeck","Start once even without a game. Background only also applies here. Existing Auto Scale rules still apply.",ScalingApp.Enabled(Home),ToggleScalingStartup);
        }catch(Exception ex){
            if(Game.DiskFault(ex))HaltMonitoring();
            Put(controls,Txt("Lossless Scaling startup preference unavailable. Use the LSFG button to open the app.",13,Amber));
        }
        SettingRow(controls,WatchGuide.Startup,setup.Full&&steamWatch!=null?"Start on a matching profile. A manual exit lasts for that game session.":"Waiting for Auto setup and Steam monitoring. Only verified profiles can start automatically.",ScalingEnabled,ToggleScaling);
        SettingRow(controls,"Prefer native above refresh","Before starting Lossless Scaling, check supported offline games against the active screen. Capped or unknown rates keep FG. Open helpers follow their own profiles. Override in Game setup.",RefreshGate.Enabled(Home),()=>RefreshGate.Toggle(Home));
        SettingRow(controls,"Background only for Lossless Scaling","Only start a verified helper minimized. A brief flash is possible on a fresh start. In Lossless Scaling, enable Minimize to tray and Close to tray to keep it running between games.",ScalingApp.QuietOnly(Home),ToggleQuietOnly);
        if(Longshot.HasLayer&&SteamInstall.Regular(Longshot.LauncherPath)){
            bool update=Longshot.CarryEnabled(Home);
            SettingRow(controls,"Keep managed Longshot 4× after updates","With Game watch on, recheck compatible versions before play. Requires a verified existing setup. Unknown changes stay on hold.",update,delegate{
                if(busy||polling){Notify("Wait for the current check to finish.");return;}
                try{Longshot.SetCarry(Home,!update);}
                catch(Exception ex){if(Game.DiskFault(ex))HaltMonitoring();else Notify("Could not save the Longshot update preference.");}
            });
            bool carry=LauncherShortcut.Enabled(Home);
            SettingRow(controls,"Keep the Longshot Launcher shortcut","After a verified launcher update, Game watch can restore your managed Start menu link. Custom shortcuts stay untouched.",carry,delegate{
                if(busy||polling){Notify("Wait for the current check to finish.");return;}
                try{LauncherShortcut.Set(Home,!carry);}
                catch(Exception ex){if(Game.DiskFault(ex))HaltMonitoring();else Notify("Could not save the shortcut preference.");}
            });
        }
    }
    void TuningSettings(StackPanel controls){
        SettingRow(controls,"Neural Rendering tests","Compare on and off during gameplay, then save the better result.",Neural.Enrolled&&AutoNR.Enabled,()=>ToggleNeural(null,null),true);
        SettingRow(controls,"Auto DLSS","Find the highest tested quality that meets the estimated FPS goal. Requires Neural Rendering tests.",Quality.Enabled,()=>{
            if(!Quality.Enabled&&!Ask("Allow model and scale changes in managed offline Encore games on the game's display at 60–360 Hz?","Auto DLSS"))return;
            Quality.Enable(!Quality.Enabled);foreach(var g in games)g.ForgetTuningOutput();
        });
        if(Quality.Enabled)SettingRow(controls,"Follow game display",Quality.Follow?"Auto DLSS targets the game monitor at 60–360 Hz. Turn off for 240 Hz only.":"Auto DLSS runs on 240 Hz displays only. Turn on for 60–360 Hz.",Quality.Follow,()=>{
            if(!Quality.Follow&&!Ask("Allow Auto DLSS trials at 60–360 Hz on the display used by each game? Existing results stay tied to their original target.","Follow game display"))return;
            Quality.SetFollow(!Quality.Follow);foreach(var g in games)g.ForgetTuningOutput();
        });
        SettingRow(controls,"Live DLSS trials","Test models and render scales during play. Incompatible changes wait until exit.",Quality.LiveEnabled,()=>{
            if(Quality.LiveEnabled||Ask("Allow in-game model and scale changes? Switching can hitch. FrameDeck backs up each edit.","Live DLSS trials"))Quality.EnableLive(!Quality.LiveEnabled);
        });
        SettingRow(controls,"Game graphics","Test individual graphics settings after exit. Requires Auto DLSS and Neural Rendering tests.",Quality.GraphicsEnabled,()=>{
            if(Quality.GraphicsEnabled||Ask("Edit existing supported graphics settings after game exit? FrameDeck backs up edits and rolls back weak results.","Game graphics"))Quality.EnableGraphics(!Quality.GraphicsEnabled);
        });
    }
    void LibraryTools(){
        var link=Stack();Put(globalBody,Box(link,21));Put(link,Heading("Game libraries","\uEDA2"));Gap(link,10);
        Put(link,Txt(games.Count(g=>g.HasEncore)+" Encore   ·   "+games.Count(g=>!g.Deferred&&g.FoundFG)+" with DLSS Frame Generation   ·   "+games.Count(g=>g.Launcher!=null)+" non-Steam   ·   "+games.Count(g=>g.Deferred)+" cached",13,Purple));Gap(link,7);
        Put(link,Txt(primaryOnly?"Startup reads selected libraries. Use Filters → Non-Steam games to see detected launcher installs.":"Selected drives   "+String.Join("   ",drives),13,Muted));Gap(link,14);
        var row=Put(link,new WrapPanel());
        Put(row,Btn("Manage libraries",null,ChooseDrives)).IsEnabled=!busy;
        Put(row,Btn("Shared games",null,ReviewShared,false,false,"Review the shared LSFG profile and find unmatched filters")).IsEnabled=!busy&&!diskStopped;
        Put(row,Btn("Add or remove app",null,PickDesktop,false,false,"Choose an EXE for external LSFG Adaptive")).IsEnabled=!busy;
        Put(row,Btn("NVIDIA App","\uE8A7",()=>OpenNvidia(null,null)));
        Put(row,Btn("Encore guide","\uE8A7",()=>System.Diagnostics.Process.Start("https://github.com/SilyNoMeta/rtx-encore/blob/v2.7.0/docs/SETTINGS.md")));
        foreach(Button b in row.Children)b.Margin=new Thickness(0,0,9,4);
        Gap(globalBody);
        var timing=Stack();Put(globalBody,Box(timing,21));
        Put(timing,Pair(CopyBlock("Frame pacing","Inspect a local timing capture or compare two runs from the same game. No library scan required."),
            Btn("Compare CSV",null,()=>AnalyzeFrames(null)))).IsEnabled=!busy&&!diskStopped;
        Gap(globalBody);var keys=Stack();Put(globalBody,Box(keys,21));
        Put(keys,Heading("Keyboard shortcuts","\uE765"));Gap(keys,18);
        string[] functions={"Find games, apps and actions","Search your library","Play or open the selected game","Change game tabs","Check selected drives again","Go back or cancel a check"};
        string[] bindings={"Ctrl + K","Ctrl + F","Enter","Ctrl + 1–4","F5","Esc"};
        for(int i=0;i<functions.Length;i++){
            if(i!=0)Divider(keys,7);
            Put(keys,Pair(Txt(functions[i],14,Muted),Chip(bindings[i],White,InkBrush("#262A36"))));
        }
        Gap(globalBody);Put(globalBody,Txt(ReleaseLabel,12,Subtle));
    }
    readonly TextBlock[] launcherConfig=new TextBlock[2],launcherReading=new TextBlock[2];
    TextBlock fourReading,fourTrend,fourRecap;
    readonly LichiiTimeline measuredFour=new LichiiTimeline();
    StackPanel fourChart;
    int chartRevision=-1;
    int portableGeneration;
    void ForgetPortableReadings(DateTime now){
        portableGeneration++;
        trayMeasurement=null;
        measuredFour.Forget(now);
        UpdateFourChart(now);
    }
    void UpdateFourChart(DateTime now){
        if(diskStopped||shelf==null||!shelf.Remember)measuredFour.Clear();
        else measuredFour.Expire(now);
        if(fourRecap!=null){
            string text=measuredFour.Recap??"";
            if(fourRecap.Text!=text)fourRecap.Text=text;
            // Avoid repeating the live chart when it covers the same span.
            ShowPart(fourRecap,text!=""&&(measuredFour.Count==0||measuredFour.HasLongerSample));
        }
        if(fourChart==null||chartRevision==measuredFour.Revision)return;
        chartRevision=measuredFour.Revision;
        fourChart.Children.Clear();
        ShowPart(fourChart,measuredFour.Count>=2);
        if(measuredFour.Count<2)return;
        Gap(fourChart,12);
        var chart=Put(fourChart,new Grid{Height=42});
        var summary=measuredFour.Summary();
        var assessment=measuredFour.Assessment();
        AutomationProperties.SetName(chart,summary+(assessment==""?"":"\n"+assessment));
        int column=0;
        foreach(var point in measuredFour.Points){
            chart.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(point.Seconds,GridUnitType.Star)});
            var track=Put(chart,new Border{Background=LineColor,CornerRadius=new CornerRadius(3),
                Margin=new Thickness(1,0,1,0),ToolTip=LichiiTimeline.Detail(point)});
            Grid.SetColumn(track,column++);
            track.Child=new Border{Height=Math.Max(2,42*Math.Min(1,point.Shown/(point.Seconds*240))),
                VerticalAlignment=VerticalAlignment.Bottom,CornerRadius=new CornerRadius(3),Background=point.OnTarget?Green:Purple};
            AutomationProperties.SetName(track,"Interval "+column+"   ·   "+track.ToolTip);
        }
        Gap(fourChart,6);
        Put(fourChart,Txt(summary,13,White));
        if(assessment!="")Put(fourChart,Txt(assessment,13,White,true));
        Put(fourChart,Txt("Newest at right   ·   Hover for base and generated FPS per interval",12,Muted));
    }
    TextBlock fourSetup,fourUpdates,fourUpdateStatus;
    void BuildNotice(string message,bool warning=false){
        if(fourUpdateStatus==null)return;
        fourUpdateStatus.Text=message??"";
        fourUpdateStatus.Foreground=warning?Amber:White;
        ShowPart(fourUpdateStatus,!String.IsNullOrEmpty(message));
    }
    Button fourRefresh,fourRepair,fourRecover,fourDesktop,fourSendTo,fourLinksToggle,fourLibraryShortcut;
    Button fourBuildPicker;
    WrapPanel fourBuilds;
    bool fourInterrupted;
    TextBlock fourHelp;
    WrapPanel fourPlay,fourLinks;
    Button fourStandard;
    Button fourLibrary;
    Button fourVersion,fourImport;
    bool currentLibrary;
    void VersionChoice(StackPanel panel,RendererFG.PortPlan plan,Action<bool> toggle){
        fourVersion=fourImport=null;
        if(plan==null)return;
        var text=Txt(plan.Description,13,plan.Issue!=null&&!plan.Pinned?Amber:Muted);
        var actions=new WrapPanel();
        Button import=null;
        import=Btn("Add 4× update…",null,()=>{
            if(!homePreview&&import==fourImport&&import.IsEnabled&&globalBody.IsAncestorOf(import))
                ImportEdition(plan,import);
        },false,true,"Choose the .fdreview from a port built and checked by your Windows account. Leave its .fdpack beside it.");
        fourImport=Put(actions,import);
        import.Margin=new Thickness(12,0,0,4);
        if(plan.Pinned||plan.HasUpdate){
            Button button=null;
            button=Btn(plan.SwitchLabel,null,()=>{
                if(!AllowTrayPortable()||fourChecking||fourInterrupted||page!=1||finder!=null||
                    button!=fourVersion||!button.IsEnabled||!globalBody.IsAncestorOf(button))return;
                try{toggle(!plan.Pinned);}
                catch(Exception ex){if(Game.DiskFault(ex))HaltMonitoring();else Notify(ex.Message);}
            },false,true,"Switch the reviewed application for your normal library. No game opens. Both copies stay in place.");
            button.Margin=new Thickness(12,0,0,0);
            fourVersion=Put(actions,button);
        }
        Put(panel,text);
        Gap(panel,6);
        Put(panel,actions);
        Gap(panel,10);
    }
    void EndEditionPicker(Button button){
        fourPicking=false;
        // The modal dialog pumps the dashboard timer. Recompute button state
        // before rechecking the selection, even when the picker was cancelled.
        if(!IsDisposed&&!Disposing&&page==1&&button==fourImport&&fourRefresh!=null&&fourRepair!=null)
            UpdateFourActions();
    }
    void ImportEdition(RendererFG.PortPlan plan,Button button){
        var gpu=Hardware.Current;
        Func<bool> ready=()=>Visible&&page==1&&finder==null&&button==fourImport&&button.IsEnabled&&
            globalBody.IsAncestorOf(button)&&!fourChecking&&!fourInterrupted&&AllowTrayPortable()&&
            RendererFG.SupportsFour(gpu)&&gpu.SameAdapter(Hardware.Current);
        if(!ready())return;
        string path=null;
        fourPicking=true;
        try{
            using(var picker=new Forms.OpenFileDialog{
                Title="Apply a reviewed 4× update from this Windows account",
                Filter="Local review|*.fdreview|Reviewed package|*.fdpack",RestoreDirectory=true,
                DereferenceLinks=false,Multiselect=false,CheckFileExists=true}){
                if(picker.ShowDialog(this)==Forms.DialogResult.OK)path=picker.FileName;
            }
        }catch(Exception ex){
            if(Game.DiskFault(ex))HaltMonitoring();
            else Notify("Could not open the Lichii update picker.");
        }finally{EndEditionPicker(button);}
        if(path==null||IsDisposed||Disposing||!ready())return;
        ChangeEdition(button,"Verifying the local review and both Lichii files…",
            token=>plan.Import(path,token),label=>Notify(label+" added. "+(plan.Pinned?"The bundled build stays selected.":
                currentLibrary?"It will open on your next 4× launch.":"Your separate library stays selected.")));
    }
    void ChangeEdition(Button button,string message,Func<CancellationToken,string> change,Action<string> done){
        var stop=fourStop=new CancellationTokenSource();
        var worker=new System.ComponentModel.BackgroundWorker();
        fourChecking=fourRepairing=true;
        UpdateFourActions();
        Notify(message);
        worker.DoWork+=delegate(object sender,System.ComponentModel.DoWorkEventArgs e){
            e.Result=change(stop.Token);
        };
        worker.RunWorkerCompleted+=delegate(object sender,System.ComponentModel.RunWorkerCompletedEventArgs e){
            fourStop=null;stop.Dispose();worker.Dispose();fourChecking=fourRepairing=false;
            if(IsDisposed||Disposing||diskStopped)return;
            if(e.Error!=null&&Game.DiskFault(e.Error)){HaltMonitoring();return;}
            InvalidateFourSummary();
            if(e.Error==null)ForgetPortableReadings(DateTime.UtcNow);
            if(page!=1)return;
            if(button!=fourImport&&button!=fourVersion&&button!=fourLibrary){
                if(e.Error==null)LauncherPage();
                else if(fourRefresh!=null&&fourRepair!=null)UpdateFourActions();
                return;
            }
            if(e.Error!=null){
                UpdateFourActions();
                Notify(e.Error is OperationCanceledException?"Update cancelled.":e.Error is IOException?e.Error.Message:
                    "Could not verify this Lichii build. Check the reviewed files and try again.");
                return;
            }
            LauncherPage();
            ShowFourLibraryOptions();
            done((string)e.Result);
        };
        try{worker.RunWorkerAsync();}
        catch{fourStop=null;stop.Dispose();worker.Dispose();fourChecking=fourRepairing=false;UpdateFourActions();throw;}
    }
    void ChangeVersion(RendererFG.PortPlan plan,bool pin){
        if(homePreview)return;
        ChangeEdition(fourVersion,"Checking the selected Lichii build…",token=>{plan.SetPinned(pin,token);return null;},
            label=>Notify(pin?"Bundled build selected. Newer copies are still available.":"Automatic selection of reviewed updates resumed."));
    }
    void LibraryChoice(StackPanel panel,RendererFG.CurrentFour current,Action<bool> choose){
        fourLibrary=null;currentLibrary=false;
        if(current==null)return;
        try{
            currentLibrary=current.WantsCurrent();
            if(!currentLibrary&&!current.Available)return;
        }catch(Exception ex){
            if(Game.DiskFault(ex)){HaltMonitoring();return;}
            Put(panel,Txt("Cannot read the saved Lichii profile choice. Check the local FrameDeck folder.",13,Amber));
            return;
        }
        bool use=!currentLibrary;
        string name=use?"Use my library · "+current.Label:"Use separate library";
        var note=Txt((use?"Missing your games? Close Lichii and Eden to switch. ":"")+current.Label+
            " uses the Windows roaming Lichii profile, including shared Eden data. Portable or custom profiles may have different games.",13,White);
        Button link=null;
        link=Btn(name,null,()=>{
            if(!AllowTrayPortable()||page!=1||fourChecking||link!=fourLibrary||!link.IsEnabled||
               !globalBody.IsAncestorOf(link)||finder!=null||use&&!RendererFG.SupportsFour(Hardware.Current))return;
            try{choose(use);}
            catch(Exception ex){if(Game.DiskFault(ex))HaltMonitoring();else Notify(ex.Message);}
        },use);
        fourLibrary=link;
        link.Margin=new Thickness(12,0,0,0);
        Put(panel,Pair(note,link));Gap(panel,12);
    }
    void ChangeLibrary(RendererFG.CurrentFour current,bool use){
        if(homePreview)return;
        ChangeEdition(fourLibrary,"Checking the selected library…",token=>{current.Select(use,token);return null;},
            label=>NotifyLink(use?"Current library selected. Your FrameDeck 4× shortcuts now use "+current.Label+".":
                "Separate library restored. Both profiles remain in place.","View setup",ShowFourLibraryOptions));
    }
    void FourPlayControls(StackPanel four){
        fourHelp=Put(four,Txt("",14,Muted));
        Gap(four,12);
        var row=Put(four,new WrapPanel());
        fourPlay=Put(row,new WrapPanel());
        var actions=fourPlay;
        Func<bool> attached=()=>page==1&&actions==fourPlay&&actions.IsEnabled&&globalBody.IsAncestorOf(row);
        Put(actions,Btn("Open Lichii 4×","\uE768",()=>{if(attached())OpenLichiiFour();},true)).Margin=new Thickness(0,0,10,5);
        var file=Put(actions,Btn("Play a file…",null,()=>{if(attached())PickPortableGame();},false,true,
            "Choose or drop one local XCI, NSP or NRO to start it with the selected Lichii 4× profile."));
        file.Margin=new Thickness(0,0,10,5);
        AllowPortableDrop(file,attached);
        Put(actions,Btn(LaunchPadApps.PortableMenu,null,()=>{if(attached())OpenPortableMenu();},false,true,
            "Open Switch Home Menu in Lichii 4×. Requires system files in the selected profile.")).Margin=new Thickness(0,0,10,5);
        var links=fourLinks=Put(four,new WrapPanel{Visibility=Visibility.Collapsed});
        fourLinksToggle=Put(actions,Btn("Shortcuts","\uE70D",()=>{
            if(!attached()||fourChecking||links!=fourLinks)return;
            ShowPart(links,links.Visibility!=Visibility.Visible);
            AutomationProperties.SetHelpText(fourLinksToggle,links.Visibility==Visibility.Visible?
                "Shortcut choices expanded":"Shortcut choices collapsed");
        },false,true,"Add a desktop shortcut for the selected library or one game, or use Send to."));
        fourLinksToggle.Margin=new Thickness(0,0,10,5);
        Func<bool> editing=()=>attached()&&!fourChecking&&links==fourLinks&&links.Visibility==Visibility.Visible;
        fourLibraryShortcut=Put(links,Btn("Add Lichii 4× to desktop",null,()=>{if(editing())SavePortableLink(null,true);},false,true,
            "Open your selected library through this copy of FrameDeck. Future reviewed updates use the same shortcut."));
        fourDesktop=Put(links,Btn("Add a game to desktop…",null,()=>{if(editing())PickPortableGame(true);},false,true,
            "Choose one local game. Save its path in a desktop shortcut without launching it."));
        fourSendTo=Put(links,Btn("Add Send to shortcut",null,()=>{if(editing())SavePortableLink(null);},false,true,
            "Add Lichii 4x to File Explorer’s Send to menu for any local XCI, NSP or NRO. Remove the shortcut in shell:sendto."));
        fourLibraryShortcut.Margin=fourDesktop.Margin=fourSendTo.Margin=new Thickness(0,0,10,5);
        fourStandard=Put(row,Btn("View standard setup",null,()=>{
            if(page==1&&row.Parent==four&&globalBody.IsAncestorOf(row)&&launcherReading[RendererMonitor.Standard]!=null)
                ShowReport(RendererMonitor.Standard);
        },false,true,"View standard Lichii settings without launching it."));
        AutomationProperties.SetName(fourStandard,"View standard Lichii setup");
    }
    void UpdateFourActions(){
        var gpu=Hardware.Current;
        bool available=!busy&&!checkingLaunch&&!fourChecking&&!fourOpening&&!fourPicking&&!diskStopped;
        fourRefresh.IsEnabled=available;
        bool compatible=RendererFG.SupportsFour(gpu);
        if(fourLibrary!=null)fourLibrary.IsEnabled=available&&!fourRepairing&&!fourInterrupted&&(currentLibrary||compatible);
        if(fourVersion!=null)fourVersion.IsEnabled=available&&!fourRepairing&&!fourInterrupted;
        if(fourImport!=null)fourImport.IsEnabled=available&&!fourRepairing&&!fourInterrupted&&compatible;
        if(fourBuilds!=null)fourBuilds.IsEnabled=available&&(compatible||fourInterrupted);
        if(fourBuildPicker!=null)fourBuildPicker.IsEnabled=available&&compatible&&!fourInterrupted;
        fourRepair.IsEnabled=available&&compatible&&!fourInterrupted;
        if(fourRecover!=null)fourRecover.IsEnabled=fourRepair.IsEnabled;
        if(fourPlay==null)return;
        string guide=currentLibrary&&compatible?"Open Lichii 4× to check the files and load your normal library. Check measured FPS during play.":RendererFG.FourAdvice(gpu);
        if(fourHelp.Text!=guide)fourHelp.Text=guide;
        bool supported=RendererFG.OfferFour(gpu);
        ShowPart(fourPlay,supported);
        fourPlay.IsEnabled=supported&&!fourInterrupted&&!fourOpening&&!fourRepairing&&!busy&&!checkingLaunch&&!diskStopped&&!fourPicking;
        fourLinksToggle.IsEnabled=!fourChecking;
        fourLinks.IsEnabled=fourPlay.IsEnabled&&!fourChecking;
        if(!supported)ShowPart(fourLinks,false);
        ShowPart(fourStandard,launcherReading[RendererMonitor.Standard]!=null);
        fourStandard.IsEnabled=!busy&&!checkingLaunch&&!diskStopped&&!fourRepairing;
    }
    bool fourChecking,fourRequested,fourOpening,fourRepairing;
    CancellationTokenSource fourStop;
    void CancelFourRepair(){if(fourStop!=null)fourStop.Cancel();}
    void FourOpening(bool opening){
        fourOpening=opening;
        if(page!=1||fourSetup==null||diskStopped)return;
        fourRequested=true;
        UpdateFourActions();
        fourRefresh.IsEnabled=fourRepair.IsEnabled=false;
        fourSetup.Foreground=Muted;
        fourSetup.Text=opening?"Checking files before opening…":"Refreshing the package check…";
        BuildNotice(null);
    }
    void RecoverPortable(TextBlock field,bool compare=false){
        if(homePreview||page!=1||field!=fourSetup||!Visible||!AllowPortablePlay()||
           fourChecking||!RendererFG.SupportsFour(Hardware.Current))return;
        string selected=null;
        fourPicking=true;
        try{
            using(var picker=new Forms.OpenFileDialog{
                Title=compare?"Check a portable Lichii build or ZIP for 4× support":"Choose lichii.exe in a complete portable backup to fill missing program files",
                Filter=compare?"Portable Lichii or ZIP|lichii.exe;*.zip":"Portable Lichii|lichii.exe",RestoreDirectory=true,DereferenceLinks=false,
                Multiselect=false,CheckFileExists=true,AutoUpgradeEnabled=true}){
                if(picker.ShowDialog(this)==Forms.DialogResult.OK)selected=picker.FileName;
            }
        }catch(Exception ex){
            if(Game.DiskFault(ex))HaltMonitoring();
            PortableProblem("Could not open the backup picker. Check the local drive.");
        }finally{fourPicking=false;}
        if(selected==null||!Visible||page!=1||field!=fourSetup||!AllowPortablePlay()||
           fourChecking||!RendererFG.SupportsFour(Hardware.Current))return;
        if(compare)ReviewFourBuild(selected,null);
        else UpdateFourSetup(true,false,selected);
    }
    void ShowFourBuilds(RendererFG.FourBuild[] choices,string previous=null,RendererFG.FourBuild retry=null){
        if(fourBuilds==null)return;
        var row=fourBuilds;
        row.Children.Clear();
        fourInterrupted=choices!=null&&choices.Any(c=>c.Pending);
        if(choices!=null)foreach(var option in choices){
            string label=option.Pending?option.Label:option==retry?"Retry check for "+option.Target.Substring(0,8):
                option.Target==previous?"Switch back to "+previous.Substring(0,8):option.Label;
            Button button=null;
            button=Put(row,Btn(label,null,()=>{
                if(row==fourBuilds&&row.IsEnabled&&globalBody.IsAncestorOf(row)&&button.Parent==row)
                    ReviewFourBuild(null,option,false,option.Selected!=null);
            },false,true,option.Pending?"Recover the interrupted build switch.":option.Selected!=null?
                "Check this local update and both installed copies before confirming.":"Check this saved portable build before switching."));
            button.Margin=new Thickness(0,6,10,5);
            AutomationProperties.SetName(button,label+" for portable Lichii 4×");
        }
        ShowPart(row,row.Children.Count>0);
    }
    sealed class BuildActions {
        internal Func<bool> Active;
        internal Func<RendererFG.FourBuild[]> Options;
        internal Func<string,RendererFG.FourBuild,CancellationToken,RendererFG.FourBuild> Inspect;
        internal Func<RendererFG.FourBuild,Hardware,CancellationToken,string> Apply;
        internal Func<RendererFG.FourBuild,bool> Confirm;
    }
    BuildActions PortableActions(){
#if FRAMEDECK_TEST
        if(homePreview)return fixtureActions;
#endif
        if(homePreview)return null;
        return new BuildActions{
            Active=()=>Visible,
            Options=RendererFG.FourBuild.Options,
            Inspect=(path,choice,token)=>choice==null?RendererFG.FourBuild.Inspect(path,null,token):choice.Recheck(token),
            Apply=(plan,gpu,token)=>plan.Apply(gpu,token),
            Confirm=plan=>FlowDialog.Confirm(this,"Portable Lichii 4×",plan.Prompt,plan.Label)
        };
    }
    void ReviewFourBuild(string selected,RendererFG.FourBuild choice,bool apply=false,bool localOffer=false){
        var actions=PortableActions();
        if(actions==null)return;
        var field=fourSetup;
        var gpu=Hardware.Current;
        Func<bool> ready=()=>actions.Active()&&page==1&&field!=null&&field==fourSetup&&
            !fourChecking&&AllowTrayPortable()&&(choice!=null&&choice.Pending||
                RendererFG.SupportsFour(gpu)&&gpu.SameAdapter(Hardware.Current));
        if(!ready())return;
        if(!apply&&choice!=null&&choice.Pending){
            ConfirmFourBuild(choice,ready,actions,false);
            return;
        }
        var stop=fourStop=new CancellationTokenSource();
        var worker=new System.ComponentModel.BackgroundWorker();
        BuildNotice(apply?"Switching portable builds. Keep both emulators closed…":"Checking compatibility without changing files…");
        if(apply){field.Text="Switch in progress…";field.Foreground=Muted;}
        fourChecking=true;fourRepairing=apply;fourRequested=false;
        UpdateFourActions();
        RendererFG.FourBuild[] options=null;
        worker.DoWork+=delegate(object sender,System.ComponentModel.DoWorkEventArgs e){
            e.Result=RendererFG.FourBuild.Work(stop.Token,delegate{
                if(apply)return actions.Apply(choice,gpu,stop.Token);
                return actions.Inspect(selected,choice,stop.Token);
            },()=>options=actions.Options());
        };
        worker.RunWorkerCompleted+=delegate(object sender,System.ComponentModel.RunWorkerCompletedEventArgs e){
            fourStop=null;stop.Dispose();worker.Dispose();fourChecking=fourRepairing=false;
            if(IsDisposed||Disposing||diskStopped)return;
            if(e.Error!=null&&Game.DiskFault(e.Error)){HaltMonitoring();return;}
            if(page!=1||field!=fourSetup||fourOpening)return;
            if(!gpu.SameAdapter(Hardware.Current)||fourRequested){fourRequested=true;UpdateFourSetup();return;}
            // A retry always starts with inspection and asks again. Retain
            // only the predefined update location, never a picker path.
            if(localOffer&&options!=null&&(!apply||e.Error!=null))options=choice.IncludeUpdate(options);
            string previous=e.Error==null&&apply?(choice.Undo?choice.To:choice.From):null;
            ShowFourBuilds(options,previous,e.Error!=null&&localOffer?choice:null);
            UpdateFourActions();
            if(e.Error!=null){
                BuildNotice((fourInterrupted?"Switch paused. Choose Finish or Restore. ":"")+
                    (e.Error is IOException?e.Error.Message:"Could not verify the portable build. Check files and try again."),true);
                if(apply||fourInterrupted){
                    field.Foreground=Amber;
                    field.Text="Check Portable updates below before trying again.";
                }
            }else if(apply){
                field.Foreground=White;
                field.Text="Portable "+choice.Target.Substring(0,8)+"   ·   Both copies verified.";
                BuildNotice((string)e.Result);
            }else{
                var plan=(RendererFG.FourBuild)e.Result;
                BuildNotice(plan.SameBuild?"Matches installed build "+plan.Target.Substring(0,8)+". Both local copies verified. No update needed.":
                    "Compatible build. No files changed.");
                if(!plan.SameBuild)ConfirmFourBuild(plan,ready,actions,localOffer);
            }
        };
        try{worker.RunWorkerAsync();}
        catch{fourChecking=fourRepairing=false;fourStop=null;stop.Dispose();worker.Dispose();UpdateFourActions();throw;}
    }
    void ConfirmFourBuild(RendererFG.FourBuild plan,Func<bool> ready,BuildActions actions,bool localOffer){
        if(!ready())return;
        fourPicking=true;
        bool approved;
        try{approved=actions.Confirm(plan);}
        finally{fourPicking=false;}
        if(approved&&ready())ReviewFourBuild(null,plan,true,localOffer);
        else if(!approved&&ready())BuildNotice(plan.Pending?"Switch paused. Choose Finish or Restore when ready.":"Switch cancelled. Both installed copies are unchanged.");
    }
    void UpdateFourSetup(bool repair=false,bool deep=false,string selected=null){
        if(page!=1||diskStopped||fourSetup==null)return;
        UpdateFourActions();
        if(repair&&!fourRepair.IsEnabled)return;
        if(!fourRefresh.IsEnabled||!repair&&!fourRequested||homePreview)return;
        var field=fourSetup;
        var gpu=Hardware.Current;
        string stockPath=StandardLichiiPath();
        fourRequested=false;
        BuildNotice(null);
        fourRefresh.IsEnabled=fourRepair.IsEnabled=false;
        field.Text=repair?"Verifying both copies and filling missing program files…":deep?"Checking the selected build and recovery files without changes…":"Checking the selected library and build…";
        field.Foreground=Muted;
        var stop=fourStop=new CancellationTokenSource();
        RendererFG.FourBuild[] options=null;
        var worker=new System.ComponentModel.BackgroundWorker();
        worker.DoWork+=delegate(object sender,System.ComponentModel.DoWorkEventArgs e){
            options=RendererFG.FourBuild.Options();
            e.Result=repair?RendererFG.RepairFourCopies(gpu,stop.Token,selected).Summary():
                RendererFG.CheckCopies(gpu,deep,offer=>options=offer.IncludeUpdate(options),stop.Token,stockPath);
        };
        worker.RunWorkerCompleted+=delegate(object sender,System.ComponentModel.RunWorkerCompletedEventArgs e){
            fourStop=null;stop.Dispose();
            worker.Dispose();fourChecking=fourRepairing=false;
            if(IsDisposed||Disposing||diskStopped)return;
            if(e.Error!=null&&Game.DiskFault(e.Error)){HaltMonitoring();return;}
            if(page!=1||field!=fourSetup||fourOpening||fourRequested)return;
            if(!gpu.SameAdapter(Hardware.Current)){fourRequested=true;UpdateFourSetup();return;}
            ShowFourBuilds(options);
            field.Foreground=e.Error==null?White:Amber;
            field.Text=e.Error==null?(string)e.Result:
                (repair?"Repair stopped. ":"")+(e.Error is IOException?e.Error.Message:"Portable files unavailable. Check the local package and try again.");
            UpdateFourActions();
        };
        fourChecking=true;fourRepairing=repair;
        UpdateFourActions();
        try{worker.RunWorkerAsync();}
        catch{fourChecking=fourRepairing=false;fourStop=null;stop.Dispose();worker.Dispose();throw;}
    }
    bool readingRenderers,rendererTrayDue;
    int launcherGeneration;
    void ReadRenderers(bool dashboard){
        if(readingRenderers||diskStopped||busy||checkingLaunch)return;
        bool alerts=rendererTrayDue;
        int sampleGeneration=playGeneration,portableAtStart=portableGeneration;
        var playTarget=alerts&&shelf!=null&&shelf.Remember?playReadings:null;
        var cards=new[]{dashboard&&launcherConfig[0]!=null,dashboard&&launcherConfig[1]!=null,dashboard&&fourReading!=null};
        if(!alerts&&!cards.Any(v=>v))return;
        rendererTrayDue=false;
        var generation=launcherGeneration;
        var panel=streamPanel;
        var preview=panel==null?null:panel.Preview;
        bool checking=streamChecking;
        var gpu=Hardware.Current;
        var age=System.Diagnostics.Stopwatch.StartNew();
        var worker=new System.ComponentModel.BackgroundWorker();
        worker.DoWork+=delegate(object sender,System.ComponentModel.DoWorkEventArgs e){
            e.Result=RendererMonitor.Capture(cards,alerts);
        };
        worker.RunWorkerCompleted+=delegate(object sender,System.ComponentModel.RunWorkerCompletedEventArgs e){
            worker.Dispose();readingRenderers=false;
            if(IsDisposed||Disposing||diskStopped)return;
            if(e.Error!=null&&Game.DiskFault(e.Error)){HaltMonitoring();return;}
            if(e.Error!=null||busy||checkingLaunch||!gpu.SameAdapter(Hardware.Current)){
                if(alerts)trayMeasurement=null;
                if(alerts||cards[RendererMonitor.Portable]){
                    var dropped=DateTime.UtcNow;
                    measuredFour.Observe(null,dropped);
                    UpdateFourChart(dropped);
                }
                OfferPlayReadings(playTarget,null,DateTime.UtcNow,age.Elapsed);
                if(alerts)rendererTrayDue=true;
                return;
            }
            try{
                if(sampleGeneration!=playGeneration)return;
                // A selective clear invalidates just the portable item in
                // the completed batch. Other launchers still get their data.
                if(portableAtStart!=portableGeneration)((RendererMonitor.Reading[])e.Result)[RendererMonitor.Portable]=null;
                if(alerts)RememberPortableCheck((RendererMonitor.Reading[])e.Result,DateTime.UtcNow,age.Elapsed,sampleGeneration);
                if(diskStopped)return;
                if(alerts||cards[RendererMonitor.Portable]){
                    var now=DateTime.UtcNow;
                    var sample=((RendererMonitor.Reading[])e.Result)[RendererMonitor.Portable];
                    measuredFour.Observe(age.Elapsed<=TimeSpan.FromSeconds(2)?sample:null,now);
                    UpdateFourChart(now);
                }
                OfferPlayReadings(playTarget,(RendererMonitor.Reading[])e.Result,DateTime.UtcNow,age.Elapsed);
                AcceptRenderers((RendererMonitor.Reading[])e.Result,dashboard&&page==1&&generation==launcherGeneration,
                    !checking&&!streamChecking&&panel==streamPanel&&(panel==null||preview==panel.Preview),age.Elapsed);
            }catch(Exception ex){if(Game.DiskFault(ex))HaltMonitoring();else Notify(ex.Message);}
        };
        readingRenderers=true;
        worker.RunWorkerAsync();
    }
    void AcceptRenderers(RendererMonitor.Reading[] readings,bool dashboard,bool currentPanel,TimeSpan age){
        var now=DateTime.UtcNow;
        for(int i=0;i<readings.Length;i++){
            var sample=readings[i];
            if(sample==null)continue;
            var window=new RendererMonitor.DisplayWindow(now,age,sample.SourceAt);
            bool delayed=window.Expired(now);
            if(dashboard){
                reportWindows[i]=delayed || String.IsNullOrEmpty(sample.Session)?null:window;
                if(reportWindows[i]!=null)TrackReadings();
                string report=delayed?"Waiting for a newer sample…":Clean(sample.Report);
                if(i==RendererMonitor.Portable){
                    if(fourReading!=null)fourReading.Text=report;
                    if(fourTrend!=null){
                        string trend=delayed||String.IsNullOrEmpty(sample.Trend)?"":
                            (sample.Session==null?"Last log   ·   ":"Recent samples   ·   ")+sample.Trend;
                        if(fourTrend.Text!=trend)fourTrend.Text=trend;
                        ShowPart(fourTrend,trend!="");
                    }
                }else if(launcherConfig[i]!=null){
                    launcherReading[i].Text=report;
                    if(!delayed)launcherConfig[i].Text=Clean(sample.Configuration);
                    if(i==RendererMonitor.Standard&&currentPanel&&streamPanel!=null){
                        streamPanel.Observe(delayed?"":sample.SettingsKey);
                        RefreshStreamPanel();
                    }
                }
            }
            if(delayed)continue;
            var notice=launchers.Notice(i,sample);
            if(notice==null)continue;
            string title=RendererMonitor.Title(i);
            tray.Visible=true;
            // A transient reading must never replace a persistent warning
            // or leave an old FPS figure in the global alert after it expires.
            tray.ShowBalloonTip(6000,"FrameDeck   /   "+title+"   ·   "+DateTime.Now.ToString("T"),
                RendererMonitor.AtCheck(notice),Forms.ToolTipIcon.Info);
        }
    }
    sealed class StreamPanel {
        internal RendererFG.StreamMode Mode;
        internal RendererFG.StreamPreview Preview;
        internal Button Apply,Refresh;
        internal TextBlock Summary;
        internal Border Card;
        internal bool Checked;
        internal string SettingsKey;
        internal void Observe(string key){
            if(SettingsKey==key&&(Preview==null||Preview.SettingsKey==key))return;
            SettingsKey=key;
            Checked=false;Preview=null;
            Summary.Text=key==""?"Waiting for readable Lichii settings…":"Settings changed. Checking again…";
            Summary.Foreground=Muted;
            Apply.IsEnabled=false;
            if(key=="")Checked=true;
        }
        internal bool CanApply {get{return Preview!=null&&!Preview.Ready&&Mode==Preview.Mode;}}
    }
    StreamPanel streamPanel;
    bool streamChecking;
    void StreamResult(StreamPanel panel,RendererFG.StreamPreview result,Exception error){
        if(panel!=streamPanel||page!=1||diskStopped)return;
        panel.Preview=null;
        if(error!=null||result==null||result.Mode!=panel.Mode){
            panel.Summary.Text=error is IOException?error.Message:"Could not check the local settings. Check Lichii Graphics and try again.";
            panel.Summary.Foreground=Amber;
        }else{
            panel.Preview=result;
            panel.Summary.Text=result.Summary;
            panel.Summary.Foreground=White;
        }
        ShowPart(panel.Apply,panel.Preview==null||!panel.Preview.Ready);
    }
    void RefreshStreamPanel(){
        var panel=streamPanel;
        if(panel==null||page!=1||diskStopped)return;
        bool enabled=!busy&&!streamChecking&&!checkingLaunch;
        panel.Refresh.IsEnabled=enabled;
        panel.Apply.IsEnabled=enabled&&panel.CanApply;
        if(!enabled||panel.Checked)return;
        panel.Checked=true;panel.Preview=null;
        ShowPart(panel.Apply,true);
        panel.Apply.IsEnabled=panel.Refresh.IsEnabled=false;
        panel.Summary.Text="Checking local Streamline files and settings…";panel.Summary.Foreground=Muted;
        var worker=new System.ComponentModel.BackgroundWorker();
        streamChecking=true;
        worker.DoWork+=delegate(object sender,System.ComponentModel.DoWorkEventArgs e){
            e.Result=RendererFG.PreviewStream(panel.Mode);
        };
        worker.RunWorkerCompleted+=delegate(object sender,System.ComponentModel.RunWorkerCompletedEventArgs e){
            worker.Dispose();streamChecking=false;
            if(IsDisposed||Disposing||diskStopped)return;
            if(e.Error!=null&&Game.DiskFault(e.Error)){HaltMonitoring();return;}
            if(page!=1)return;
            if(streamPanel==panel&&panel.Checked)StreamResult(panel,e.Error==null?(RendererFG.StreamPreview)e.Result:null,e.Error);
            // Compare against the latest renderer read before enabling a
            // completed action, including settings changes during the check.
            try{UpdateLaunchers();}
            catch(Exception ex){if(Game.DiskFault(ex))HaltMonitoring();else Notify(ex.Message);}
        };
        worker.RunWorkerAsync();
    }
    TextBlock longshotStatus;
    Button longshotAction,longshotRepair,longshotPlay,longshotLauncher;
    int shotGeneration;
    sealed class ShotSnapshot {
        internal string Text="",Renderer;
        internal bool Pending,Ready,Found,Open,Restore,Repair;
    }
    void ShowShot(ShotSnapshot state){
        longshotStatus.Text=state.Text;
        ShowPart(longshotRepair,state.Repair&&!state.Pending);
        ShowPart(longshotPlay,state.Found);
        longshotPlay.IsEnabled=!busy&&!state.Pending&&!state.Open&&state.Ready;
        longshotLauncher.IsEnabled=!busy&&!state.Pending;
        longshotRepair.IsEnabled=!busy&&!state.Open;
        string action=state.Pending?"Cancel change":"Restore backup";
        ((TextBlock)((StackPanel)longshotAction.Content).Children[0]).Text=action;
        AutomationProperties.SetName(longshotAction,action);
        ShowPart(longshotAction,state.Pending||state.Restore);
        longshotAction.IsEnabled=!busy&&(state.Pending||!state.Open);
    }
    void InvalidateShot(){
        shotGeneration++;
        nextShot=DateTime.MinValue;
        shotReady=false;
        if(page==1&&longshotStatus!=null)ShowShot(new ShotSnapshot{Text="Checking Longshot…"});
    }
    void LongshotControls(){
        shotGeneration++;
        longshotStatus=null;longshotAction=null;
        if(!ReportAvailable(LongshotReport))return;
        var p=Stack();Put(globalBody,Box(p,22,Gradient("#232037","#171B26")));Gap(globalBody,22);
        Put(p,Heading("Longshot","\uE7FC"));Gap(p,10);
        longshotStatus=Put(p,Txt("Checking the default profile…",14,Purple));
        Gap(p,8);Put(p,Txt(!Hardware.Current.Legacy?"Use Open Launcher to manage game versions. Restore any RTX 30 trial before switching to native graphics.":Longshot.HasLayer?"Use fixed 4× in Longshot and Follow game in MFG Unlocker. Close menus to check the output. V-Sync Off can cause tearing.":"The game may request 4× while the mod applies 2×. Check output with menus closed.",13,Muted));
        Gap(p,12);
        var actions=Put(p,new WrapPanel());
        longshotPlay=Put(actions,Btn("Play Longshot","\uE768",()=>RunLongshot(false),true));
        longshotPlay.Margin=new Thickness(0,0,9,0);
        longshotLauncher=Put(actions,Btn("Open Launcher",null,()=>RunLongshot(true)));
        longshotLauncher.Margin=new Thickness(0,0,9,0);
        longshotRepair=Put(actions,Btn("Restore Streamline",null,()=>{
            if(busy||checkingLaunch||diskStopped)return;
            if(Ask("Back up this profile and switch the NGX trial back to Streamline with fixed 4× requested? The runtime can limit output.","Restore Streamline")){
                WithFreshGpu(delegate{
                    new Longshot().Repair(false);
                    Notify("Streamline restored. Check actual output after launching.");
                    InvalidateShot();
                    UpdateLaunchers();
                });
            }
        }));
        longshotRepair.Margin=new Thickness(0,0,9,0);
        longshotAction=Put(actions,Btn("Restore backup",null,()=>{
            if(busy||checkingLaunch||diskStopped)return;
            if(checkingLongshotUpdate){Notify("Wait for the Longshot update check to finish.");return;}
            if(Longshot.Queued()){
                if(Ask("Cancel the queued Longshot change?","Longshot"))Longshot.Queued(true);
            }else{
                var game=new Longshot();
                if(game.Managed&&Ask(game.Carried?
                    "Move the files added by carryover into the backup and pause future carryover? Shared graphics settings stay unchanged. Close the game and launcher first.":
                    "Restore the previous Longshot generation settings and move the trial files into the backup folder? Close the game first.","Restore Longshot")){
                    game.Restore();Notify("Longshot trial removed.");
                }
            }
            InvalidateShot();
            UpdateLaunchers();
        }));
        longshotAction.HorizontalAlignment=HorizontalAlignment.Left;
        ShowShot(new ShotSnapshot{Text="Checking the default profile…"});
    }
    void RunLongshot(bool window){
        if(DateTime.UtcNow-lastLaunch<TimeSpan.FromSeconds(3)||busy||diskStopped)return;
        if(checkingLongshotUpdate){Notify("Wait for the Longshot update check to finish.");return;}
        if(Longshot.Queued()){
            if(page!=1)Navigate(1);
            Notify("A Longshot change is queued. Check its status in Launchers.");return;
        }
        if(!window&&LaunchHeld(PlayShelf.LongshotKey,null))return;
        WithFreshGpu(delegate{
            lastLaunch=DateTime.UtcNow;
            string renderer;
            string result=Longshot.Launch(window,out renderer);
            if(!window&&!result.StartsWith("Launcher only."))SentToStore(null,lastLaunch,renderer);
            InvalidateShot();Notify(result);
        });
    }
    Dictionary<string,string> launcherApps=new Dictionary<string,string>();
    bool appsLoaded,readingApps;
    bool autoAppRead;
    DateTime nextAppCheck;
    int appGeneration;
    StackPanel appButtons;
    WrapPanel playApps;
    bool MayRefreshApps(){
        if(homePreview||busy||diskStopped||checkingLaunch||polling||WatchPlaying||timeline.HasActive||timeline.Waiting||!Visible||!Enabled||
           WindowState==Forms.FormWindowState.Minimized||finder!=null||OwnedForms.Length!=0||
           openMenu!=null&&openMenu.IsOpen||DateTime.UtcNow-lastLaunch<TimeSpan.FromSeconds(12))return false;
        Panel panel=page==PlayPage&&!resultsOpen?(Panel)playApps:page==1?appButtons:null;
        return panel!=null&&panel.Parent==globalBody&&!panel.IsKeyboardFocusWithin&&!panel.IsMouseOver;
    }
    void RefreshAppsWhenDue(){
        if(!readingApps&&DateTime.UtcNow>=nextAppCheck&&MayRefreshApps())ReadApps(true,true);
    }
    bool AppScope(int generation,string[] scope){
        return generation==appGeneration&&scope.SequenceEqual(drives,StringComparer.OrdinalIgnoreCase);
    }
    // Only replace the shortcut catalog after a complete pass in the same
    // drive scope. Reuse the original controls when no target changed.
    bool AcceptAppRefresh(Dictionary<string,string> fresh,bool idle,DateTime now){
        if(!idle||fresh==null){
            nextAppCheck=now.AddSeconds(idle?30:10);
            return false;
        }
        nextAppCheck=now.AddSeconds(90);
        bool changed=!appsLoaded||!LaunchPadApps.Same(launcherApps,fresh);
        appsLoaded=true;
        if(changed){
            var before=StandardLichiiPath();
            launcherApps=fresh;
            if(!String.Equals(before,StandardLichiiPath(),StringComparison.OrdinalIgnoreCase))InvalidateFourSummary();
        }
        return changed;
    }
    void ReadApps(bool refresh,bool automatic=false){
        if(busy||diskStopped||appsLoaded&&!refresh)return;
        if(readingApps){
            // Explicit refreshes can join an in-flight periodic read.
            if(!automatic&&(refresh||!appsLoaded))autoAppRead=false;
            return;
        }
        int generation=appGeneration;
        var scope=drives.ToArray();
        readingApps=true;autoAppRead=automatic;
        var worker=new System.ComponentModel.BackgroundWorker();
        worker.DoWork+=delegate(object sender,System.ComponentModel.DoWorkEventArgs e){e.Result=LaunchPadApps.Find(null,scope,automatic);};
        worker.RunWorkerCompleted+=delegate(object sender,System.ComponentModel.RunWorkerCompletedEventArgs e){
            worker.Dispose();readingApps=false;
            bool background=autoAppRead;
            autoAppRead=false;
            if(IsDisposed||Disposing||diskStopped)return;
            if(e.Error!=null&&Game.DiskFault(e.Error)){HaltMonitoring();return;}
            if(!AppScope(generation,scope)){
                if(background){nextAppCheck=DateTime.MinValue;return;}
                if(!busy&&Visible&&(page==1||page==PlayPage||page==HealthPage||updatePicker!=null||finder!=null))ReadApps(true);
                return;
            }
            var fresh=e.Error==null?(Dictionary<string,string>)e.Result:null;
            bool changed=AcceptAppRefresh(fresh,!background||MayRefreshApps(),DateTime.UtcNow);
            if(background&&!changed)return;
            if(e.Error!=null)Notify("Could not read local shortcuts. FrameDeck will retry.");
            if(page==1&&appButtons!=null){
                FillApps();
                if(changed&&fourSetup!=null&&!fourRepairing){
                    fourRequested=true;
                    UpdateFourSetup();
                }
            }
            if(page==PlayPage&&refreshHome!=null)refreshHome();
            if(page==HealthPage&&refreshHealthRows!=null)refreshHealthRows();
            if(updatePicker!=null)updatePicker();
            if(updateFinder!=null)updateFinder();
        };
        worker.RunWorkerAsync();
    }
    void OpenApp(KeyValuePair<string,string> item,Game game=null,HealthEntry entry=null,GameOffer offer=null,LaunchTrace trace=null){
        if(game!=null&&trace==null)trace=LaunchTrace.BeginCheck();
        if(DateTime.UtcNow-lastLaunch<TimeSpan.FromSeconds(2)||diskStopped||busy||checkingLaunch)return;
        if(fourRepairing&&(item.Key=="Lichii"||item.Key==LaunchPadApps.HomeMenu||item.Key=="Eden")){
            Notify("Wait for Lichii 4× to finish checking both copies.");return;
        }
        if(entry!=null){
            if(!entry.Ready(this,game,false)||item.Key!=entry.Picker||item.Value!=entry.File)return;
        }else if(game!=null&&(page!=PlayPage&&(Selected!=game||page!=0)||!games.Contains(game)||LaunchPadApps.Picker(game)!=item.Key))return;
        bool manual=page==0&&offer==null;
        if(game!=null&&entry==null){
            if(offer==null)offer=new GameOffer(this,game,null,item);
            if(!offer.Ready(this,game,false,manual)){Notify("Check the updated setup before opening the launcher.");return;}
        }
        var request=BeginLaunch("Checking "+item.Key+"…");
        int generation=appGeneration;
        var scope=drives.ToArray();
        var worker=new System.ComponentModel.BackgroundWorker();
        worker.DoWork+=delegate(object sender,System.ComponentModel.DoWorkEventArgs e){
            if(trace!=null)trace.Mark("Worker started");
            e.Result=LaunchPadApps.Find(item.Key,scope,true,request.Checkpoint);
            if(trace!=null)trace.Mark("Worker finished");
        };
        worker.RunWorkerCompleted+=delegate(object sender,System.ComponentModel.RunWorkerCompletedEventArgs e){
            if(trace!=null)trace.Mark("UI resumed");
            worker.Dispose();
            bool allowed=FinishLaunch(request);
            if(IsDisposed||Disposing)return;
            if(e.Error!=null&&Game.DiskFault(e.Error)){HaltMonitoring();return;}
            if(!allowed||game!=null&&(!games.Contains(game)||LaunchPadApps.Picker(game)!=item.Key))return;
            try{
                if(e.Error!=null)throw new IOException("Could not verify the shortcut. Check the launcher installation.");
                if(entry!=null&&LaunchHeld(entry.Row.Key,entry.Row.Build))return;
                if(trace!=null)trace.Mark("Final check");
                if(!AppScope(generation,scope)||!LaunchPadApps.Matches(item,launcherApps))
                    throw new IOException("Launcher or library selection changed. Review the refreshed shortcuts.");
                if(entry!=null?!entry.Ready(this,game,false):
                    game!=null&&!offer.Ready(this,game,false,manual)){
                    Notify("Setup changed. Review "+game.Name+" before opening the launcher.");return;
                }
                LaunchPadApps.Open(item,(Dictionary<string,string>)e.Result,trace);
                if(trace!=null)RememberHandoff(trace);
                lastLaunch=DateTime.UtcNow;
                Notify(game==null?"Opening "+item.Key+"…":"Choose "+game.Name+" in "+item.Key+".");
            }catch(Exception ex){
                if(Game.DiskFault(ex))HaltMonitoring();
                else{Notify(ex.Message);appsLoaded=false;ReadApps(true);}
            }
        };
        if(trace!=null)trace.Mark("Worker queued");
        worker.RunWorkerAsync();
    }
    internal static string LauncherName(string store){
        switch(store){
            case "Epic":return "Epic Games";
            case "Ubisoft":return "Ubisoft Connect";
            case "GOG":return "GOG Galaxy";
            default:return store;
        }
    }
    internal static string LauncherInitials(string name){
        if(String.IsNullOrWhiteSpace(name))return "?";
        string initials=String.Concat(name.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries).Take(2).Select(word=>word.Substring(0,1)));
        return (initials.Length==1?name.Substring(0,Math.Min(2,name.Length)):initials).ToUpperInvariant();
    }
    void FillApps(){
        string focus=null;
        var previous=Keyboard.FocusedElement as Button;
        if(previous!=null&&appButtons.IsKeyboardFocusWithin)focus=AutomationProperties.GetName(previous);
        if(focus!=null)navigation[1].Focus();
        appButtons.Children.Clear();
        var groups=games.Where(g=>StoreMatch(g,g.Platform)).GroupBy(g=>g.Platform).ToArray();
        var apps=groups.Select(g=>LauncherName(g.Key)).Union(launcherApps.Keys)
            .OrderByDescending(name=>groups.Any(g=>LauncherName(g.Key)==name)).ThenBy(name=>name).ToArray();
        if(apps.Length==0||launcherApps.Count==0){
            Put(appButtons,Txt(readingApps||busy?"Checking local shortcuts…":
                "No launcher shortcuts found. Check the selected drives and Start menu, then refresh.",13,Muted));
            Gap(appButtons,12);
        }
        if(apps.Length==0)return;
        var grid=Put(appButtons,new System.Windows.Controls.Primitives.UniformGrid{Columns=2,Margin=new Thickness(-6,0,-6,0)});
        grid.SizeChanged+=delegate{grid.Columns=grid.ActualWidth<810?1:2;};
        Button restore=null;
        foreach(string app in apps){
            string name=app,file;
            var group=groups.FirstOrDefault(g=>LauncherName(g.Key)==name);
            bool available=launcherApps.TryGetValue(name,out file);
            var content=Stack();
            Put(content,Txt(StandardAppLabel(name),16,White,true));
            if(group!=null){
                string store=group.Key;
                var browse=Put(content,Btn("View "+group.Count()+(group.Count()==1?" game":" games")+"  ›",null,()=>ShowStore(store),false,true));
                browse.IsEnabled=!busy&&!diskStopped;
                browse.Padding=new Thickness(0,3,5,2);browse.MinHeight=24;browse.Foreground=Purple;
                browse.HorizontalAlignment=HorizontalAlignment.Left;
                AutomationProperties.SetName(browse,"Browse "+store+" games");
                if(AutomationProperties.GetName(browse)==focus)restore=browse;
            }else if(streamPanel!=null&&(name=="Lichii"||name=="Switch Home Menu")){
                var jump=Put(content,Btn("Streamline setup  ›",null,()=>{
                    if(page!=1||streamPanel==null)return;
                    if(streamPanel.Refresh.IsEnabled)streamPanel.Refresh.Focus();
                    streamPanel.Card.BringIntoView();
                },false,true));
                jump.Padding=new Thickness(0,3,5,2);jump.MinHeight=24;jump.Foreground=Purple;
                jump.HorizontalAlignment=HorizontalAlignment.Left;
                AutomationProperties.SetName(jump,"Streamline setup for "+name);
                if(AutomationProperties.GetName(jump)==focus)restore=jump;
            }else{
                Gap(content,4);Put(content,Txt("App shortcut",13,Muted));
            }
            var header=new DockPanel();
            var letter=Txt(LauncherInitials(name),16,White,true);
            letter.HorizontalAlignment=HorizontalAlignment.Center;
            Put(header,new Border{Width=45,Height=45,CornerRadius=new CornerRadius(12),Margin=new Thickness(0,0,14,0),Background=Illustrate(name,true),Child=new Border{Background=InkBrush("#62000000"),CornerRadius=new CornerRadius(12),Child=letter}});
            if(available){
                var item=new KeyValuePair<string,string>(name,file);
                var open=Btn("Open","\uE8A7",()=>OpenApp(item),false,false,file);
                open.IsEnabled=!busy&&!diskStopped;
                AutomationProperties.SetName(open,"Open "+name);
                open.Tag=file;
                if(AutomationProperties.GetName(open)==focus&&String.Equals(previous.Tag as string,file,StringComparison.OrdinalIgnoreCase))restore=open;
                FrameworkElement launch=open;
                if((name=="Lichii"||name==LaunchPadApps.HomeMenu)&&ReportAvailable(RendererMonitor.Portable)&&RendererFG.OfferFour(Hardware.Current)){
                    bool menu=name==LaunchPadApps.HomeMenu;
                    var options=Stack();
                    Button direct=null;
                    direct=Btn("Open 4×",null,()=>{
                        if(page!=1||finder!=null||appButtons==null||!appButtons.IsAncestorOf(direct)||
                            !direct.IsEnabled||!AllowTrayPortable()||fourInterrupted||!RendererFG.OfferFour(Hardware.Current))return;
                        if(menu)OpenPortableMenu();else OpenLichiiFour();
                    },true,true,"Open the selected FrameDeck library and request DLSS-G. The standard shortcut stays unchanged.");
                    direct.IsEnabled=!busy&&!diskStopped;
                    AutomationProperties.SetName(direct,"Request 4× for "+name);
                    if(AutomationProperties.GetName(direct)==focus)restore=direct;
                    Put(options,direct);
                    open.Margin=new Thickness(0,4,0,0);
                    Put(options,open);
                    launch=options;
                }
                DockPanel.SetDock(launch,System.Windows.Controls.Dock.Right);Put(header,launch);
            }
            content.VerticalAlignment=VerticalAlignment.Center;Put(header,content);
            var tile=Put(grid,Box(header,17));tile.Margin=new Thickness(6,0,6,12);
        }
        if(restore!=null&&finder==null)restore.Focus();
    }
    Button LaunchPad(){
        var row=Put(globalBody,new DockPanel());
        bool ready=inventoryLoaded&&drives.Count!=0;
        string label=WatchingStores?"View non-Steam games":!ready?"Manage libraries":browseDrives.Length!=0?"Refresh games":"Find games";
        var find=Btn(label,"\uE721",FindLauncherGames,true);
        find.IsEnabled=!busy&&!diskStopped;find.Margin=new Thickness(16,0,0,0);
        DockPanel.SetDock(find,System.Windows.Controls.Dock.Right);Put(row,find);
        var refresh=Btn("","\uE72C",()=>{ReadApps(true);FillApps();},false,true,"Refresh launcher shortcuts");
        refresh.IsEnabled=!busy&&!diskStopped;
        DockPanel.SetDock(refresh,System.Windows.Controls.Dock.Right);Put(row,refresh);
        Put(row,CopyBlock("Your apps",WatchingStores?"Game watch checks for new games outside Steam.":
            ready?"Find non-Steam games on "+String.Join(", ",drives)+" for this session. Automation stays unchanged.":
            "Choose your drives and select Include non-Steam games to browse them here."));
        Gap(globalBody,16);
        appButtons=Put(globalBody,Stack());
        ReadApps(true);
        Gap(globalBody,10);
        return refresh;
    }
    void OpenLichiiFour(){StartPortable(false);}
    void OpenPortableMenu(){StartPortable(true);}
    // Accept only an explicit file drop, never text or an auto-converted
    // shell object. The ordinary helper locks and rechecks the final path.
    internal static DragDropEffects PortableEffect(DragDropEffects allowed){
        return (allowed&DragDropEffects.Link)!=0?DragDropEffects.Link:
            (allowed&DragDropEffects.Copy)!=0?DragDropEffects.Copy:DragDropEffects.None;
    }
    internal static string DroppedPortableFile(IDataObject data,bool build=false){
        if(data==null||!data.GetDataPresent(DataFormats.FileDrop,false))return null;
        var paths=data.GetData(DataFormats.FileDrop,false) as string[];
        if(paths==null||paths.Length!=1)return null;
        return (build?RendererFG.FourBuild.CandidateName(paths[0]):RendererFG.FourGamePath(paths[0]))?paths[0]:null;
    }
    void AllowPortableDrop(Button button,Func<bool> attached,bool build=false){
        button.AllowDrop=true;
        string tip=build?"Choose or drop one portable lichii.exe or ZIP to check it. Switching requires confirmation.":
            "Drop one XCI, NSP or NRO here to play it in Lichii 4×.";
        button.ToolTip=tip;
        AutomationProperties.SetHelpText(button,tip);
        Func<bool> ready=()=>!homePreview&&Visible&&button.IsEnabled&&button.IsVisible&&finder==null&&
            attached()&&!busy&&!checkingLaunch&&!diskStopped&&!fourRepairing&&!fourPicking&&!fourOpening&&
            (build?!fourChecking&&!fourInterrupted&&RendererFG.SupportsFour(Hardware.Current):
                RendererFG.OfferFour(Hardware.Current)&&DateTime.UtcNow-lastLaunch>=TimeSpan.FromSeconds(2));
        DragEventHandler handle=delegate(object sender,DragEventArgs e){
            e.Handled=true;e.Effects=DragDropEffects.None;
            bool drop=e.RoutedEvent==W.DragDrop.DropEvent;
            try{
                var effect=PortableEffect(e.AllowedEffects);
                if(effect==DragDropEffects.None||!ready()||!e.Data.GetDataPresent(DataFormats.FileDrop,false))return;
                if(!drop){e.Effects=effect;return;}
                var title=DroppedPortableFile(e.Data,build);
                if(!ready()||!AllowPortablePlay())return;
                if(title==null){Notify(tip);return;}
                e.Effects=effect;
                if(build)ReviewFourBuild(title,null);
                else StartPortable(false,title);
            }catch(Exception ex){
                if(Game.DiskFault(ex))HaltMonitoring();
                if(drop)Notify(build?"The drop could not be read. Choose Check a build instead.":"The drop could not be read. Choose Play a file instead.");
            }
        };
        button.DragEnter+=handle;button.DragOver+=handle;button.Drop+=handle;
    }
    bool fourPicking;
    void PortableProblem(string reason){
        if(IsDisposed||Disposing)return;
        if(Visible&&WindowState!=Forms.FormWindowState.Minimized)Notify(reason);
        else{
            bool prior=fourPicking;
            fourPicking=true;
            try{Forms.MessageBox.Show(reason,"FrameDeck · Lichii 4×",Forms.MessageBoxButtons.OK,Forms.MessageBoxIcon.Warning);}
            finally{fourPicking=prior;}
        }
    }
    void PickPortableGame(){PickPortableGame(false);}
    void PickPortableGame(bool shortcut){
        if(homePreview||!AllowPortablePlay())return;
        string title=null;
        fourPicking=true;
        try{
            using(var picker=new Forms.OpenFileDialog{Title=shortcut?"Choose a game to add to your desktop with Lichii 4×":"Play a game in Lichii 4×",
                Filter="Switch game or homebrew|*.xci;*.nsp;*.nro",RestoreDirectory=true,DereferenceLinks=false,
                Multiselect=false,CheckFileExists=true}){
                if((Visible?picker.ShowDialog(this):picker.ShowDialog())==Forms.DialogResult.OK)title=picker.FileName;
            }
        }catch(Exception ex){
            if(Game.DiskFault(ex))HaltMonitoring();
            PortableProblem("The game picker could not open the file. Check the drive and try again.");
            return;
        }finally{fourPicking=false;}
        if(title==null)return;
        if(shortcut){SavePortableLink(title);return;}
        if(!AllowPortablePlay()||DateTime.UtcNow-lastLaunch<TimeSpan.FromSeconds(2)){
            PortableProblem("Lichii 4× is unavailable or FrameDeck is busy. Check Launchers before trying again.");
            return;
        }
        StartPortable(false,title);
    }
    void SavePortableLink(string title,bool library=false){
        if(homePreview||!Visible||page!=1||fourChecking||fourInterrupted||!AllowPortablePlay())return;
        fourPicking=true;
        try{
            Action recheck=delegate{
                if(IsDisposed||Disposing||diskStopped||!Visible||page!=1||busy||checkingLaunch||fourRepairing||fourOpening||
                    fourChecking||fourInterrupted||!RendererFG.OfferFour(Hardware.Current)||!ReportAvailable(RendererMonitor.Portable))
                    throw new IOException("The portable setup changed. Check Launchers and try again.");
            };
            string app=typeof(Deck).Assembly.Location;
            if(library){
                RendererFG.SaveFourLibraryShortcut(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),app,recheck);
                Notify("Open Lichii 4x - FrameDeck on your desktop for the selected library. Keep FrameDeck.exe in this folder.");
            }else if(title==null){
                RendererFG.SaveFourSendTo(Environment.GetFolderPath(Environment.SpecialFolder.SendTo),app,recheck);
                Notify("Right-click a game → Show more options → Send to → Lichii 4x. Remove the shortcut in shell:sendto.");
            }else{
                RendererFG.SaveFourShortcut(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),app,title,recheck);
                Notify("Desktop shortcut created. It will check Lichii 4× before opening your game.");
            }
        }catch(Exception ex){
            if(Game.DiskFault(ex))HaltMonitoring();
            PortableProblem(ex is IOException?ex.Message:"Unable to save the shortcut. Check the local paths and Windows shortcut support.");
        }finally{fourPicking=false;}
    }
    void StartPortable(bool menu){StartPortable(menu,null);}
    void PortableResult(bool menu,int code,long revision,string activity=null){
        if(diskStopped||revision!=noticeRevision||busy||checkingLaunch||page!=1&&page!=PlayPage)return;
        bool sent=code==0;
        string message=sent?(activity??(menu?"Home Menu 4× launch sent.":"Lichii 4× launch sent.")+" Check measured output during play."):
            code<0?"Lichii 4× launch still unconfirmed. Check the renderer before retrying.":
            "Could not open Lichii 4×. Check your library and build.";
        InvalidateFourSummary();
        ReadFourSummary();
        NotifyLink(message,code<0||sent?"Renderer report":"Check library and build",()=>{
            if(!AllowTrayPortable()){Notify("Lichii 4× is busy or unavailable. Check Launchers.");return;}
            if(code>0)ShowFourLibraryOptions();
            else ShowReport(RendererMonitor.Portable);
        });
    }
    void StartPortable(bool menu,string title){
        if(busy||checkingLaunch||diskStopped||fourOpening||fourPicking||DateTime.UtcNow-lastLaunch<TimeSpan.FromSeconds(2))return;
        if(fourRepairing){Notify("Wait for Lichii 4× to finish checking both copies.");return;}
        if(!ReportAvailable(RendererMonitor.Portable)){
            Notify("Lichii 4× unavailable. Check the package in Launchers.");
            return;
        }
        if(homePreview)return;
        var hardware=Hardware.Current;
        if(!RendererFG.OfferFour(hardware)){
            OpenPortableReport();
            Notify(RendererFG.FourAdvice(hardware));
            return;
        }
        string progress=title!=null?"Checking Lichii 4× and opening your game…":menu?"Checking Lichii 4× and opening Home Menu…":"Checking Lichii 4× and opening your selected library…";
        try{
            var args=menu?RendererFG.FourMenu:RendererFG.FourLaunch;
            if(title!=null)args+=" "+RendererFG.FourArgument(title);
            var child=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                typeof(Deck).Assembly.Location,args){UseShellExecute=false});
            if(child==null)throw new IOException("Could not start the check.");
            // Watch only the short-lived FrameDeck helper. The emulator owns
            // its own lifetime. A slow helper is left alone.
            FourOpening(true);
            long revision=noticeRevision;
            string activity=null;
            var worker=new System.ComponentModel.BackgroundWorker();
            worker.DoWork+=delegate(object sender,System.ComponentModel.DoWorkEventArgs e){
                using(child)e.Result=child.WaitForExit(30000)?child.ExitCode:-1;
                if((int)e.Result!=0)return;
                // Newer editions can confirm that the selected UI actually
                // opened. Older copies still report only the helper handoff.
                try{
                    var ports=RendererFG.CurrentPorts();
                    if(ports.Separate)return;
                    var watch=System.Diagnostics.Stopwatch.StartNew();
                    while(watch.ElapsedMilliseconds<5000){
                        if(diskStopped||IsDisposed)return;
                        string root,note;
                        var state=LichiiActivity.Find(ports,out root,out note);
                        activity=state==null?null:state.AtLaunch(menu||title!=null);
                        if(activity!=null)activity+=note;
                        if(activity!=null&&(state.Phase>=4||state.Phase==2))break;
                        System.Threading.Thread.Sleep(250);
                    }
                }catch(Exception ex){activity=null;if(Game.DiskFault(ex))throw;}
            };
            worker.RunWorkerCompleted+=delegate(object sender,System.ComponentModel.RunWorkerCompletedEventArgs e){
                worker.Dispose();
                if(IsDisposed||Disposing)return;
                FourOpening(false);
                if(e.Error!=null&&Game.DiskFault(e.Error)){HaltMonitoring();return;}
                bool current=revision==noticeRevision;
                if(current&&view!=null&&Get<TextBlock>("notice").Text==progress){Notify("");revision=noticeRevision;}
                if(diskStopped)return;
                UpdateFourSetup();
                if(current)PortableResult(menu,e.Error==null?(int)e.Result:-1,revision,activity);
            };
            try{worker.RunWorkerAsync();}
            catch{worker.Dispose();child.Dispose();FourOpening(false);throw;}
            lastLaunch=DateTime.UtcNow;
            if(view!=null&&Visible)Notify(progress);
            revision=noticeRevision;
        }catch(Exception ex){PortableProblem(ex.Message);}
    }
    const int LongshotReport=-1;
    bool ReportAvailable(int index){
        if(diskStopped)return false;
        if(index==RendererMonitor.Portable)return homePreview?previewPortable:RendererFG.HasFour;
        if(homePreview)return previewReports.Contains(index);
        if(index==LongshotReport)return File.Exists(Longshot.Index)||File.Exists(Longshot.LauncherPath);
        return RendererFG.Present(index==RendererMonitor.Vodka);
    }
    static string ReportName(int index){
        return index==LongshotReport?"Longshot":index==RendererMonitor.Standard?"Lichii · Standard":
            index==RendererMonitor.Vodka?"VODKA · GTA":RendererMonitor.Title(index);
    }
    TextBlock ReportField(int index){
        return index==LongshotReport?longshotStatus:index==RendererMonitor.Portable?fourReading:launcherReading[index];
    }
    // A pending shortcut scan can insert several rows above the report.
    // Preserve the requested location only until the next user navigation.
    FrameworkElement launcherAnchor;
    double requestedOffset;
    void TrackLauncherPosition(ScrollViewer scroll){
        scroll.PreviewMouseWheel+=delegate{launcherAnchor=null;};
        view.PreviewMouseDown+=delegate{launcherAnchor=null;};
        view.PreviewTouchDown+=delegate{launcherAnchor=null;};
        scroll.PreviewKeyDown+=delegate{launcherAnchor=null;};
        view.GotKeyboardFocus+=delegate(object sender,KeyboardFocusChangedEventArgs e){
            if(e.NewFocus!=launcherAnchor)launcherAnchor=null;
        };
        scroll.ScrollChanged+=delegate(object sender,ScrollChangedEventArgs e){
            if(launcherAnchor==null||e.OriginalSource!=scroll)return;
            if(e.ExtentHeightChange!=0||e.ViewportHeightChange!=0)PositionLauncher(scroll);
            else if(Math.Abs(scroll.VerticalOffset-requestedOffset)>1)launcherAnchor=null;
        };
    }
    void PositionLauncher(ScrollViewer scroll){
        if(page!=1||diskStopped||launcherAnchor==null||!globalBody.IsAncestorOf(launcherAnchor)){
            launcherAnchor=null;return;
        }
        var y=launcherAnchor.TranslatePoint(new System.Windows.Point(),globalBody).Y;
        requestedOffset=Math.Max(0,Math.Min(scroll.ScrollableHeight,y-Math.Min(88,scroll.ViewportHeight/4)));
        if(Math.Abs(scroll.VerticalOffset-requestedOffset)>1)scroll.ScrollToVerticalOffset(requestedOffset);
    }
    void RevealLauncher(FrameworkElement target){
        var scroll=Get<ScrollViewer>("globalPage");
        launcherAnchor=null;
        target.Focus();
        scroll.UpdateLayout();
        if(page!=1||busy||checkingLaunch||diskStopped||!globalBody.IsAncestorOf(target))return;
        launcherAnchor=target;
        PositionLauncher(scroll);
    }
    void ShowPortableSection(string key){
        if(!LaunchPadApps.IsSection(key)||busy||checkingLaunch||diskStopped||!ReportAvailable(RendererMonitor.Portable))return;
        if(page!=1||fourSetup==null)Navigate(1);
        FrameworkElement target=key==LaunchPadApps.PortableUpdates?
            (fourImport!=null&&currentLibrary?(FrameworkElement)fourImport:fourUpdates):fourSetup;
        if(page!=1||target==null||diskStopped||busy||checkingLaunch||!globalBody.IsAncestorOf(target))return;
        target.Focusable=true;
        AutomationProperties.SetHelpText(target,key);
        RevealLauncher(target);
    }
    void ShowReport(int index){
        if(busy||checkingLaunch||diskStopped)return;
        if(page!=1)Navigate(1);
        if(diskStopped)return;
        var field=ReportField(index);
        if(field==null){Notify(ReportName(index)+" report unavailable. Check the installation on Launchers.");return;}
        field.Focusable=true;
        AutomationProperties.SetHelpText(field,ReportName(index)+" renderer report");
        field.UpdateLayout();
        if(page!=1||diskStopped||busy||checkingLaunch||ReportField(index)!=field)return;
        RevealLauncher(field);
    }
    void ReportLinks(WrapPanel links,Button apps){
        if(fourReading==null&&longshotStatus==null&&launcherReading.All(x=>x==null))return;
        links.Margin=new Thickness(0,0,0,12);
        var caption=Put(links,Txt("Jump to",13,Muted));
        caption.VerticalAlignment=VerticalAlignment.Center;caption.Margin=new Thickness(0,0,10,4);
        var shortcut=Put(links,Btn("Your apps",null,()=>{
            if(page!=1||diskStopped||busy||links.Parent!=globalBody)return;
            RevealLauncher(apps);
        },false,true));
        shortcut.Margin=new Thickness(0,0,6,4);
        AutomationProperties.SetName(shortcut,"Jump to launcher shortcuts");
        foreach(int index in new[]{LongshotReport,RendererMonitor.Portable,RendererMonitor.Standard,RendererMonitor.Vodka}){
            if(ReportField(index)==null)continue;
            string name=ReportName(index);
            var button=Put(links,Btn(name,null,()=>{
                if(page==1&&links.Parent==globalBody)ShowReport(index);
            },false,true,"Jump to "+name+" report"));
            button.Margin=new Thickness(0,0,6,4);
            AutomationProperties.SetName(button,"Jump to "+name+" report");
        }
    }
    void LauncherPage(){
        launcherAnchor=null;
        launcherGeneration++;
        Array.Clear(reportWindows,0,reportWindows.Length);
        streamPanel=null;
        fourTrend=fourReading=fourSetup=fourUpdates=fourUpdateStatus=fourRecap=null;
        fourChart=null;chartRevision=-1;
        fourRefresh=fourRepair=fourRecover=fourBuildPicker=fourDesktop=fourSendTo=null;
        fourBuilds=null;fourInterrupted=false;
        fourHelp=null;fourPlay=fourLinks=null;fourLinksToggle=fourLibraryShortcut=null;
        fourStandard=fourLibrary=fourVersion=fourImport=null;
        fourRequested=false;
        GlobalTitle("Launchers","View games in your library or open a launcher directly. Press Ctrl + K to search both.");
        if(diskStopped){Put(globalBody,Txt("Monitoring stopped after a disk error. Review drives before trying again.",14,Amber));return;}
        var links=Put(globalBody,new WrapPanel());
        LongshotControls();
        if(ReportAvailable(RendererMonitor.Portable))PortablePanel();
        LauncherList(links);
    }
    void PortablePanel(){
            var four=Stack();
            Put(globalBody,Box(four,24));
            Put(four,CopyBlock("Lichii 4×","DLSS Frame Generation   ·   RTX 3080   ·   Experimental"));
            Gap(four,10);
            RendererFG.PortPlan plan=null;
            if(!homePreview)try{plan=RendererFG.CurrentPorts();}
            catch(Exception ex){
                if(Game.DiskFault(ex)){HaltMonitoring();return;}
                Put(four,Txt("Cannot read Lichii 4× release settings. Check local file access.",13,Amber));
            }
            var current=plan==null?null:plan.Proposed;
            LibraryChoice(four,current,use=>ChangeLibrary(current,use));
            VersionChoice(four,plan,pin=>ChangeVersion(plan,pin));
            FourPlayControls(four);
            Divider(four,14);
            fourReading=Fact(four,"Renderer report","Reading the selected library’s log…",Purple);
            fourReading.MaxWidth=470;
            fourTrend=Put(four,Txt("",13,White));
            fourTrend.Margin=new Thickness(0,10,0,0);
            ShowPart(fourTrend,false);
            fourChart=Put(four,Stack());
            fourRecap=Put(four,Txt("",13,White));
            fourRecap.Margin=new Thickness(0,12,0,0);
            AutomationProperties.SetHelpText(fourRecap,"Latest continuous measured stretch in memory. Gaps start a new sample. Clear recent games to remove.");
            UpdateFourChart(DateTime.UtcNow);
            Divider(four,14);
            Put(four,Txt("Files and recovery",14,White,true));
            Gap(four,6);
            fourSetup=Put(four,Txt("Waiting to check the portable package…",13,Muted,true));
            fourRequested=true;
            Gap(four,12);
            var actions=Put(four,new WrapPanel());
            var report=fourReading;
            Func<bool> attached=()=>page==1&&report==fourReading&&globalBody.IsAncestorOf(actions);
            fourRefresh=Put(actions,Btn("Check files","\uE72C",()=>{
                if(!attached()||fourChecking||busy||checkingLaunch||diskStopped)return;
                fourRequested=true;
                UpdateFourSetup(deep:true);
            },false,true));
            AutomationProperties.SetName(fourRefresh,"Check Lichii 4× files and recovery without opening the emulator");
            fourRefresh.Margin=new Thickness(0,0,10,5);
            fourRepair=Put(actions,Btn(currentLibrary?"Repair separate copies":"Repair copies",null,()=>{
                if(attached()&&!fourChecking&&!busy&&!checkingLaunch&&!diskStopped&&!fourOpening)UpdateFourSetup(true);
            },false,true,"Check both local copies and fill missing program files. No download or launch."));
            AutomationProperties.SetName(fourRepair,"Repair missing Lichii 4× program and recovery files");
            fourRepair.Margin=new Thickness(0,0,10,5);
            var setup=fourSetup;
            fourRecover=Put(actions,Btn("Recover from backup…",null,()=>{if(attached())RecoverPortable(setup);},false,true,
                "Choose lichii.exe from another complete copy of the same reviewed portable build. Only missing program files are added."));
            AutomationProperties.SetName(fourRecover,"Recover missing Lichii 4× files from another portable backup");
            fourRecover.Margin=new Thickness(0,0,10,5);
            Put(four,Txt("Close Lichii and Eden before repairs. Repair copies fills gaps in either folder. If both are missing a file, recover from another portable backup. Existing files and profiles stay in place.",13,Muted));
            Divider(four,14);
            fourBuildPicker=Btn("Check a build…",null,()=>{if(attached())RecoverPortable(setup,true);},false,true);
            AllowPortableDrop(fourBuildPicker,attached,true);
            fourUpdates=Put(four,Txt("Separate library updates",14,White,true));
            Put(four,Pair(Txt(RendererFG.FourBuild.Guidance,13,Muted),fourBuildPicker));
            fourUpdateStatus=Put(four,Txt("",13,White,true));
            fourUpdateStatus.Margin=new Thickness(0,4,0,6);
            BuildNotice(null);
            Put(four,Txt(@"Drop a ZIP or lichii.exe on Check a build. FrameDeck also checks for lichii.zip or lichii.exe in %LOCALAPPDATA%\FrameDeck\Lichii4x.update. You choose when to switch.",13,Muted));
            fourBuilds=Put(four,new WrapPanel());
            ShowPart(fourBuilds,false);
            Gap(globalBody,16);
    }
    void LauncherList(WrapPanel links){
        var apps=LaunchPad();
        foreach(bool gta in new[]{true,false}){
            int i=gta?0:1;
            launcherConfig[i]=launcherReading[i]=null;
            if(!ReportAvailable(i))continue;
            var p=Stack();var card=Put(globalBody,Box(p,24));
            var icon=Box(Glyph(gta?"\uE7FC":"\uE7F4",23,Purple),13,InkBrush("#302B46"),12);
            icon.Margin=new Thickness(0,0,14,0);
            var header=Put(p,new DockPanel());Put(header,icon);
            Put(header,CopyBlock(gta?"Americas Launcher":fourReading==null?"Lichii":"Lichii · Standard",gta?"GTA   ·   VODKA renderer":"Vulkan   ·   NVIDIA Streamline and integrated LSFG"));
            Divider(p,17);
            launcherConfig[i]=Fact(p,"Configuration","Reading…");Gap(p,12);launcherReading[i]=Fact(p,"Renderer report","Waiting…",Purple);
            launcherConfig[i].MaxWidth=launcherReading[i].MaxWidth=470;
            string block=RendererFG.BlockReason(gta,Hardware.Current);
            if(block!=null){Gap(p,10);Put(p,Txt(block,13,Amber));}
            var plan=RendererFG.StreamPlan(Hardware.Current);
            bool streamBackup=false;
            try{streamBackup=!gta&&RendererFG.StreamBackup(RuntimeSet.Home)!=null;}
            catch(Exception ex){
                if(Game.DiskFault(ex))throw;
                Gap(p,12);Put(p,Txt("Lichii editing paused. "+ex.Message,13,Amber));Gap(globalBody,16);continue;
            }
            if(!gta&&plan!=RendererFG.StreamMode.Unavailable){
                Gap(p,12);
                Put(p,Txt(plan==RendererFG.StreamMode.Adaptive?
                    "Keep NVIDIA DLSS for supported games. This GPU can use Lichii’s integrated LSFG for a 240 FPS target.":
                    "Native DLSS-G requires a supported game and a new session. Lichii can fall back to optical flow.",13,Muted));
                Gap(p,10);
                var panel=streamPanel=new StreamPanel{Mode=plan,Card=card};
                panel.Refresh=Btn("Check again","\uE72C",()=>{
                    if(panel!=streamPanel||streamChecking||checkingLaunch||busy||diskStopped)return;
                    panel.Checked=false;
                    ShowPart(panel.Apply,true);
                    RefreshStreamPanel();
                },false,true);
                panel.Refresh.Margin=new Thickness(10,0,0,0);
                panel.Summary=Txt("Waiting to check settings…",13,Muted,true);
                Put(p,Pair(panel.Summary,panel.Refresh));
                AutomationProperties.SetName(panel.Refresh,"Check Lichii Streamline setup again");
            }
            Gap(p,18);
            var buttons=Put(p,new WrapPanel());
            if(!gta){
                var panel=streamPanel;
                if(panel!=null){
                    panel.Apply=Put(buttons,Btn(RendererFG.StreamName(plan),"\uE713",()=>{
                        if(panel!=streamPanel||!panel.CanApply||streamChecking||checkingLaunch)return;
                        ConfigureStreamline(false,plan,panel.Preview);
                    },true));
                    panel.Apply.IsEnabled=false;
                    panel.Apply.Margin=new Thickness(0,0,9,6);
                }
                if(streamBackup){
                    var undo=Put(buttons,Btn("Restore Streamline backup","\uE7A7",()=>ConfigureStreamline(true,plan)));
                    undo.IsEnabled=!busy;
                }
            }
            foreach(bool restore in new[]{false,true}){
                if(streamBackup||!gta&&restore&&!File.Exists(RendererFG.Backup(false)))continue;
                var b=Put(buttons,Btn(restore?"Restore backup":gta?"Configure FG":"Change FG only",restore?"\uE7A7":"\uE713",()=>{
                    if(busy||checkingLaunch||diskStopped)return;
                    bool shared;
                    Func<string> commit;
                    try{
                        shared=!gta&&RendererFG.Shared;
                        commit=RendererFG.PrepareProfile(gta,restore,shared);
                    }catch(Exception ex){if(Game.DiskFault(ex)){HaltMonitoring();return;}throw;}
                    string msg=(restore?"Restore the previous frame generation settings?":gta?"Request DLSS FG at 4× with a 60 FPS base cap?":"Request integrated LSFG targeting 240 FPS?")+
                        (shared?" Lichii shares this configuration with Eden. Both will change.":"");
                    if(!Ask(msg,"Launcher settings"))return;
                    Action apply=delegate{
                        if(page!=1||busy||checkingLaunch||diskStopped)return;
                        try{Notify(commit());}
                        catch(Exception ex){if(Game.DiskFault(ex)){HaltMonitoring();return;}Notify(ex.Message);}
                        LauncherPage();
                    };
                    if(restore)apply();else WithFreshGpu(apply);
                },!restore&&(gta||plan==RendererFG.StreamMode.Unavailable)));
                b.IsEnabled=!busy&&(restore?File.Exists(RendererFG.Backup(gta)):block==null);b.Margin=new Thickness(0,0,9,0);
                if(!gta&&!restore)b.ToolTip="Request integrated LSFG targeting 240 FPS and leave upscaling unchanged.";
            }
            Gap(globalBody,16);
        }
        FillApps();
        if(launcherConfig.Any(t=>t!=null))Put(globalBody,Txt("Close the launcher and renderer before making changes. The tray checks for generated frames during play.",13,Muted));
        ReportLinks(links,apps);
        UpdateLaunchers();
    }
    bool CurrentStream(StreamPanel panel,RendererFG.StreamPreview preview){
        return page==1&&!busy&&!diskStopped&&!streamChecking&&!checkingLaunch&&panel!=null&&panel==streamPanel&&
            panel.Checked&&panel.CanApply&&panel.Preview==preview&&panel.SettingsKey==preview.SettingsKey;
    }
    // Exactly one side releases the checked files. If the dispatcher stops or
    // falls behind, revoke the queued callback. A callback already executing
    // owns its handles until it has finished the last write check.
    internal static void VerifyStream(System.Windows.Threading.Dispatcher dispatcher,
        Func<RendererFG.StreamGuard,Func<string>> prepare,Action<Func<string>,Exception> deliver,TimeSpan timeout){
        RendererFG.StreamGuard lease=new RendererFG.StreamGuard();
        Func<string> commit=null;
        Exception error=null;
        try{
            try{commit=prepare(lease);}
            catch(Exception ex){error=ex;}
            if(dispatcher.HasShutdownStarted)return;
            var operation=dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(delegate{
                using(var files=Interlocked.Exchange(ref lease,null)){
                    if(files==null||error!=null||commit==null){
                        deliver(null,error??new IOException("Streamline check expired. Try again."));
                        return;
                    }
                    deliver(commit,null);
                }
            }));
            operation.Wait(timeout);
        }finally{
            var remaining=Interlocked.Exchange(ref lease,null);
            if(remaining!=null)remaining.Dispose();
        }
    }
    void ConfigureStreamline(bool restore,RendererFG.StreamMode mode,RendererFG.StreamPreview preview=null){
        if(busy||checkingLaunch||diskStopped)return;
        var panel=streamPanel;
        var gpu=Hardware.Current;
        if(!restore&&!CurrentStream(panel,preview))return;
        bool shared=RendererFG.Shared;
        string msg=restore?"Restore the previous DLSS and frame generation settings?":
            "Request "+RendererFG.StreamName(mode)+"? "+preview.Summary+" FrameDeck will back up the current settings and keep your quality and model choices.";
        if(shared&&restore)msg+=" Lichii and Eden share this file. Both will change.";
        if(!Ask(msg,"Lichii settings"))return;
        if(page!=1||busy||checkingLaunch||diskStopped||panel!=streamPanel)return;
        if(restore){
            Notify(RendererFG.RestoreStream(shared));
            LauncherPage();
            return;
        }
        if(!CurrentStream(panel,preview)||shared!=preview.Shared||!gpu.SameAdapter(Hardware.Current)){
            Notify("Setup changed. Review the current preview.");LauncherPage();return;
        }
        var dispatcher=view.Dispatcher;
        var request=BeginLaunch("Verifying Lichii files and graphics adapter…");
        Action<Func<string>,Exception> finish=delegate(Func<string> commit,Exception failure){
            bool allowed=FinishLaunch(request);
            if(IsDisposed||Disposing)return;
            try{
                if(failure!=null&&Game.DiskFault(failure)){HaltMonitoring();return;}
                if(RefreshHardwareIfChanged(gpu)||!allowed)return;
                if(!CurrentStream(panel,preview)){Notify("Setup changed. Review the current preview.");return;}
                if(failure!=null){
                    StreamResult(panel,null,failure);RefreshStreamPanel();return;
                }
                Notify(commit());
                LauncherPage();
            }catch(Exception ex){
                if(Game.DiskFault(ex))HaltMonitoring();
                else{
                    // A failed write may already have promoted the recovery
                    // copy. Rebuild the controls so Restore is reachable.
                    if(page==1&&panel==streamPanel&&!diskStopped)LauncherPage();
                    Notify(ex.Message);
                }
            }
        };
        ThreadPool.QueueUserWorkItem(delegate{
            try{
                VerifyStream(dispatcher,files=>RendererFG.PrepareStream(files,shared,mode,preview),finish,TimeSpan.FromSeconds(5));
            }catch(Exception ex){
                if(!dispatcher.HasShutdownStarted)dispatcher.BeginInvoke(new Action(delegate{
                    if(request==launchCheck)finish(null,ex);
                }));
            }
        });
    }
    void UpdateLaunchers(){
        UpdateFourSetup();
        ReadRenderers(true);
        if(longshotStatus!=null)ProbeLongshot(true);
    }
}
