using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Globalization;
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
    public double Real,Estimated,Tail,Low;
    public int Min,Max,Hitches;
    public double Worst;
    public string Mode {get{return Min!=Max?"Mixed "+Min+"–"+Max+"×":Max==1?"1×  ·  No generation":Max+"× generation";}}
    public List<double> Values=new List<double>();
    public static SessionChart Read(Game g,Live current,Insights scene=null,bool running=true){
        string file=g.At(@"rtx-encore-logs\rtx-encore_perf.csv");
        Game.CheckPath(System.IO.Path.GetDirectoryName(file));
        if(!File.Exists(file)||(File.GetAttributes(file)&(FileAttributes.ReparsePoint|FileAttributes.Offline))!=0)return null;
        if(current!=null){
            DateTime last=File.GetLastWriteTimeUtc(file),start;
            if(running&&(DateTime.UtcNow-last).Duration()>TimeSpan.FromSeconds(6)||last>DateTime.UtcNow.AddSeconds(2)||!DateTime.TryParse(current.process.startedAt,CultureInfo.InvariantCulture,DateTimeStyles.AdjustToUniversal|DateTimeStyles.AssumeUniversal,out start)||last<start)return null;
        }
        using(var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
            // Read the small tail first. Expand only for unusually fast games or
            // when a held foreground sample predates a spell in the background.
            long size=stream.Length;
            foreach(int bytes in new[]{256*1024,1024*1024}){
                stream.Position=Math.Max(0,size-bytes);
                using(var reader=new StreamReader(stream,System.Text.Encoding.UTF8,true,8192,true)){
                    reader.ReadLine();var chart=Parse(reader,scene);
                    if(chart!=null||size<=bytes)return chart;
                }
            }
            return null;
        }
    }
    internal static SessionChart Parse(TextReader r,Insights scene=null){
        string line;var frames=new Queue<SessionHistory.Frame>();int last=-1;double total=0,prev=0;
        while((line=r.ReadLine())!=null){
            int n;SessionHistory.Frame frame;
            if(!SessionHistory.FrameRow(line,out n,out frame,true)){
                if(r.Peek()<0)break;
                frames.Clear();last=-1;total=0;continue;
            }
            double t=frame.Time,dt=frame.Ms;
            if(scene!=null&&t>scene.ToMs)break;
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
        double elapsed=0;int count=0;
        foreach(var pair in frames){elapsed+=pair.Ms;count+=pair.Factor;if(elapsed>=490){chart.Values.Add(count*1000/elapsed);count=0;elapsed=0;}}
        return chart;
    }
}

partial class Deck {
    // One read in flight across all games and tabs. Discard results after navigation.
    bool sampling;
    CancellationTokenSource reads=new CancellationTokenSource();
    Preview cached;
    Game cachedGame;
    void CancelReads(){
        CancelHistory();reads.Cancel();reads.Dispose();reads=new CancellationTokenSource();
        cached=null;cachedGame=null;
    }
    sealed class Preview {
        public Live State;
        public bool Running;
        public Insights Scene;
        public SessionChart Chart;
        public int Target;
        string key;
        static string Key(Game g,Live state){
            string k=state.process.id+"|"+state.process.startedAt+"|"+state.Stamp.Ticks;
            foreach(var name in new[]{"rtx-encore.log","rtx-encore_perf.csv"}){
                var f=new FileInfo(g.At(@"rtx-encore-logs\"+name));
                k+=f.Exists?"|"+f.Length+"|"+f.LastWriteTimeUtc.Ticks:"|-";
            }
            return k;
        }
        public static Preview Read(Game g,Preview old,CancellationToken token){
            token.ThrowIfCancellationRequested();
            var p=new Preview{State=Live.Read(g)};
            if(p.State==null)return p;
            p.Running=p.State.Running(g);
            token.ThrowIfCancellationRequested();
            if(!p.Running){
                p.key=Key(g,p.State);
                if(old!=null&&!old.Running&&p.key==old.key)return old;
            }
            p.Target=g.ReportTarget(p.State,p.Running);
            p.Scene=Insights.Read(g,p.State,p.Running,token,p.Target);
            token.ThrowIfCancellationRequested();
            if(p.Scene!=null&&old!=null&&old.Scene!=null&&old.Chart!=null&&p.State.process.id==old.State.process.id&&
                p.State.process.startedAt==old.State.process.startedAt&&p.Scene.End==old.Scene.End&&p.Scene.Factor==old.Scene.Factor)
                p.Chart=old.Chart;
            else p.Chart=SessionChart.Read(g,p.State,p.Scene,p.Running);
            return p;
        }
    }
    void RequestPreview(Game g,Action<Preview> show){
        if(diskStopped||sampling||busy||g!=profile||g.Deferred||page!=0)return;
        var request=updatePage;
        var token=reads.Token;
        var previous=cachedGame==g?cached:null;
        sampling=true;
        var dispatcher=view.Dispatcher;
        ThreadPool.QueueUserWorkItem(delegate{
            Preview result=null;Exception error=null;
            try{result=Preview.Read(g,previous,token);}catch(Exception ex){error=ex;}
            if(dispatcher.HasShutdownStarted)return;
            dispatcher.BeginInvoke(new Action(delegate{
                sampling=false;
                if(IsDisposed||Disposing)return;
                if(error!=null&&Game.DiskFault(error)){HaltMonitoring();return;}
                if(!Visible||busy||page!=0||diskStopped)return;
                if(token.IsCancellationRequested||g!=profile||g!=Selected||request!=updatePage){UpdateDashboard();return;}
                if(error==null){cached=result;cachedGame=g;}
                try{
                    show(error==null?result:null);
                }catch(Exception ex){Notify(ex.Message);if(Game.DiskFault(ex))HaltMonitoring();}
            }));
        });
    }
    StackPanel below,heroSlot;
    Game profile;
    Action updatePage;
    TextBlock statusBadge;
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
    void DrawProfile(bool reset){
        updatePicker=null;playButton=null;pickerNote=null;
        var g=Selected;
        if(profile!=g||reset)Get<ScrollViewer>("sheet").ScrollToTop();
        if(profile!=g)CancelReads();
        profile=g;body.Children.Clear();updatePage=null;refreshLog=null;
        if(g==null){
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
        var outer=Box(hero,0,Illustrate(g.Name,false),17);
        Action<ImageSource> paintArt=image=>{if(profile==g&&outer.Child==hero)outer.Background=new ImageBrush(image){Stretch=Stretch.UniformToFill,AlignmentY=AlignmentY.Center};};
        var art=GameArt.Read(g,true,paintArt);if(art!=null)paintArt(art);
        Put(heroSlot,outer);
        var shade=new LinearGradientBrush();
        shade.StartPoint=new Point(0,.5);shade.EndPoint=new Point(1,.5);
        shade.GradientStops.Add(new GradientStop(Color.FromArgb(249,13,15,24),0));
        shade.GradientStops.Add(new GradientStop(Color.FromArgb(192,13,15,24),.43));
        shade.GradientStops.Add(new GradientStop(Color.FromArgb(14,13,15,24),1));
        Put(hero,new Border{Background=shade,CornerRadius=new CornerRadius(16)});
        bool compact=section!=0;
        var heroCopy=Put(hero,Stack());heroCopy.Margin=compact?new Thickness(20,14,61,14):new Thickness(26,20,61,20);
        var meta=Put(heroCopy,new WrapPanel());
        bool warning=g.ReviewLaunch||g.ReviewScaling||g.RecompCrash||g.RecompListing||g.Incomplete;
        Put(meta,Chip(DisplayBadge(g),warning?Amber:Purple,InkBrush(warning?"#EF443125":"#ED30294E")));
        var info=Put(meta,Txt(g.Platform+"   ·   "+Drive(g)+(g.ModeLabel==""||g.ModeLabel==Badge(g)||g.ModeLabel=="Unknown"?"":"   ·   "+g.ModeLabel),13,InkBrush("#DFE2ED")));info.Margin=new Thickness(12,0,0,0);
        Gap(heroCopy,compact?6:11);
        var name=Put(heroCopy,Txt(g.Name,compact?24:g.Name.Length>33?28:34,White,true));name.MaxWidth=660;name.HorizontalAlignment=HorizontalAlignment.Left;
        name.ToolTip=g.Name;name.TextTrimming=TextTrimming.CharacterEllipsis;name.MaxHeight=94;
        Button gear=null;
        gear=Btn("","\uE712",()=>Manage(g,gear),false,false,"Manage game");
        gear.Background=InkBrush("#D61D202D");gear.HorizontalAlignment=HorizontalAlignment.Right;gear.VerticalAlignment=VerticalAlignment.Top;gear.Margin=new Thickness(0,18,17,0);
        gear.IsEnabled=!busy;Put(hero,gear);
        bool encore=UsableEncore(g);
        var actions=Put(heroCopy,new WrapPanel());
        if(!compact)AddPlayButton(actions,g);
        else{playButton=null;updatePicker=null;pickerNote=null;}
        if(!compact&&!busy){
            var setup=Put(actions,Btn("Game setup","\uE713",()=>Section(SetupTab),actions.Children.Count==0));
            setup.Margin=new Thickness(0,2,9,2);setup.MinHeight=40;
            actions.Margin=new Thickness(0,17,0,0);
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
        // Reserve the strongest color for the launch action, even when setup is also available.
        if(GamePlay.Route(g)!=null||LaunchPadApps.Picker(g)!=null){
            foreach(Button action in actions.Children.Cast<Button>().Skip(1)){
                action.Background=InkBrush("#EE2D3041");action.Foreground=White;
            }
        }
        Gap(below,18);
        if(section==SetupTab){GameSetup(g);return;}
        if(encore&&g.ReviewScaling){Put(below,Box(CopyBlock("Check Lossless Scaling before playing",g.Scaling.Issue+" Review Auto Scale in Lossless Scaling.")));Gap(below);}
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
            var last=Latest(g);
            var file=System.IO.Path.GetFileName(link.File);
            line.Text=(link.Target==0?"SAVED PROFILE":(link.Shared?"SHARED   /   ":"ADAPTIVE   /   ")+link.Target+" FPS TARGET")+(file==null?"":"     ·     "+file);
            line.ToolTip=link.File;
            var choice=AutoInstall.Choice(Home,g,link.File);
            if(choice==ScalingChoice.PreferExternal)line.Text+="   ·   KEEP LSFG";
            Game helper;
            string exe=HelperFile(games,out helper);
            bool running=HelperRunning(exe);
            string issue;
            try{issue=StartupIssue(g,exe==null?null:helper,choice);}
            catch(Exception ex){
                if(Game.DiskFault(ex))HaltMonitoring();
                issue="Couldn’t verify automatic startup. Check Game watch and the saved profile.";
            }
            bool recent=last!=null&&(DateTime.UtcNow-last.Seen).TotalSeconds<6;
            var status=ScalingStatus.Describe(link,issue,running,recent?last:null,DateTime.UtcNow);
            state.Foreground=status.Warning?Amber:running?Green:White;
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
        if(!g.Deferred&&lsfg.Enabled&&!g.HasEncore&&g.CanSelectExternal&&g.External==""&&!g.ReviewLaunch&&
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
        try{if(page==2){RefreshHealth();return;}if(diskStopped)return;if(page==0){if(refreshLog!=null)refreshLog();if(updatePage!=null)updatePage();}else if(page==1)UpdateLaunchers();}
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
        internal void Update(SessionChart chart,int target,bool live){
            bool ready=chart!=null&&chart.Values.Count>=2;
            if(!ready){
                string label=live?"Collecting 30 seconds of play…":"Play to see frame timing";
                if(prior==null&&emptyLabel.Text==label)return;
                emptyLabel.Text=label;prior=null;plot.ToolTip=null;
                plot.Height=expanded?111:143;
                ShowPart(empty,true);ShowPart(graph,false);ShowPart(range,false);return;
            }
            var values=chart.Values;
            int marker=chart.Max>=2?target:0;
            if(prior!=null&&marker==priorTarget&&prior.SequenceEqual(values))return;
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
            plot.ToolTip="Estimated FPS over 30 seconds. Range "+values.Min().ToString("F0")+"–"+values.Max().ToString("F0")+" FPS.";
            plot.Height=expanded?111:83;
            ShowPart(range,true);ShowPart(graph,true);ShowPart(empty,false);
        }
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
        var hitches=Txt("",12,Muted);
        if(expanded){
            Put(below,Box(evidence,18));Gap(below,14);
            Put(evidence,Pair(verdict,sampleLabel));Gap(evidence,9);Put(evidence,metering);
            Gap(evidence,6);Put(evidence,load);Gap(evidence,8);Put(evidence,adviceLine);
        }
        Put(below,cards);Put(cards,a);Grid.SetColumn(b,1);Put(cards,b);
        a.Margin=new Thickness(0,0,8,0);b.Margin=new Thickness(8,0,0,0);
        statusBadge=Txt("",12,Green,true);
        Put(performance,Pair(Heading("Frame rate","\uE9D9"),statusBadge));Gap(performance,16);
        var metrics=Put(performance,Columns());
        var first=Put(metrics,Stack());var last=Put(metrics,Stack());Grid.SetColumn(last,1);
        var estimate=Put(first,Txt("—",32,Purple,true));var estimateLabel=Put(first,Txt("Estimated FPS",13,Muted));
        var real=Put(last,Txt("—",32,White,true));Put(last,Txt("Rendered FPS",13,Muted));
        Gap(performance,15);
        var plot=Put(performance,new Grid{Height=expanded?111:83,ClipToBounds=true});
        Gap(performance,9);
        var trace=new TimingPlot(plot,expanded);
        var graphNote=Put(performance,Txt("Reading local timing…",12,Muted));
        var lows=Txt("",13);var tail=Txt("",13);
        if(expanded){Divider(performance,15);Put(performance,Pair(lows,tail));Gap(performance,8);Put(performance,hitches);
            Gap(performance,8);Put(performance,Txt("The dashed line marks your target when in range. FPS estimates use software timing before display.",12,Muted));}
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
        Action<Preview> paint=delegate(Preview snapshot){
            if(snapshot==null){
                // Files can be midway through a write. Keep the visual and the
                // last known Play guard until the next successful read.
                due=DateTime.UtcNow.AddSeconds(8);
                statusBadge.Text="Timing unavailable";statusBadge.Foreground=Amber;
                graphNote.Text="Timing unavailable. Previous values may be stale. Retrying…";
                return;
            }
            var live=snapshot.State;isLive=snapshot.Running;
            var chart=snapshot.Chart;var scene=snapshot.Scene;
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
            bool heldSample=isLive&&scene!=null&&(DateTime.UtcNow-scene.End).TotalSeconds>9;
            statusBadge.Text=heldSample?"Last focused":isLive?"●  Live":live==null?"No session":"Last session";
            statusBadge.Foreground=heldSample?Amber:isLive?Green:Subtle;
            estimateLabel.Text=chart!=null&&chart.Max==1?"Output FPS (est.)":"Estimated FPS";
            estimate.Text=chart==null?"—":chart.Estimated.ToString(chart.Max==1?"F1":"F0");real.Text=chart==null?"—":chart.Real.ToString("F1");
            ShowPart(metrics,chart!=null);trace.Update(chart,snapshot.Target,isLive);
            if(chart!=null){
                graphNote.Text=chart.Mode+"   ·   "+(scene!=null?"30 s ending "+at:isLive?"Latest 30 seconds":"Previous 30 s sample")+"   ·   "+goal;
                hitches.Text=chart.Hitches+" rendered intervals ≥ 50 ms   ·   Slowest "+chart.Worst.ToString("F1")+" ms";
                lows.Text=chart.Low.ToString("F1")+" FPS   ·   1% low";tail.Text=chart.Tail.ToString("F1")+" ms   ·   P99 frame time";
            }else{
                graphNote.Text=isLive?"Keep the game in focus.":"Monitoring can run in the tray.";hitches.Text=lows.Text=tail.Text="";
            }
            var gen=isLive?live.frameGeneration:null;
            fg.Text=gen==null?mode:gen.state!="active"?"Off in game":(gen.mode=="dynamic"?"Dynamic":"Active")+(gen.multiplier.HasValue?"  ·  "+gen.multiplier+"×":"");
            fg.Foreground=gen!=null&&gen.state=="active"?Green:White;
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
        HealthButton(totals,3,ReviewFilter,"Needs review","See conflicting profiles, unverified installations and launcher errors.",Amber);
        RefreshHealth();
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
            SettingRow(controls,WatchGuide.Coverage,setup.Full&&steamWatch!=null?"Open Lossless Scaling at startup and share one Adaptive profile across matching games, including online titles. Custom settings stay separate.":"Requires Auto setup and Watch Steam installs.",coverage,ToggleCoverage);
            if(!coverage||steamWatch==null)SettingRow(controls,"Open Lossless Scaling with FrameDeck","Ask Steam to open the app once on startup, even without a game profile. Existing Auto Scale rules still apply.",ScalingApp.Enabled(Home),ToggleScalingStartup);
        }catch(Exception ex){
            if(Game.DiskFault(ex))HaltMonitoring();
            Put(controls,Txt("Lossless Scaling startup preference unavailable. Use the LSFG button to open the app.",13,Amber));
        }
        SettingRow(controls,WatchGuide.Startup,setup.Full&&steamWatch!=null?"Open once per game session for verified profiles.":"Waiting for Auto setup and Steam monitoring. Only verified profiles can start automatically.",ScalingEnabled,ToggleScaling);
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
        Gap(globalBody);Put(globalBody,Txt("FrameDeck   ·   Build "+BuildNumber,12,Subtle));
    }
    readonly TextBlock[] launcherConfig=new TextBlock[2],launcherReading=new TextBlock[2];
    TextBlock longshotStatus;
    Button longshotAction,longshotRepair,longshotPlay;
    void LongshotControls(){
        longshotStatus=null;longshotAction=null;
        if(!File.Exists(Longshot.Index)&&!File.Exists(Longshot.LauncherPath))return;
        var p=Stack();Put(globalBody,Box(p,22,Gradient("#232037","#171B26")));Gap(globalBody,22);
        Put(p,Heading("Longshot","\uE7FC"));Gap(p,10);
        longshotStatus=Put(p,Txt("Checking the default profile…",14,Purple));
        Gap(p,8);Put(p,Txt(!Hardware.Current.Legacy?"Use Open Launcher to manage game versions. Restore any RTX 30 trial before switching to native graphics.":Longshot.HasLayer?"Close Insert to resume DLSS FG. For 240 FPS from 60 base, use V-Sync Off in Display. This can cause tearing.":"The game may request 4× while the mod applies 2×. Check output with Insert closed.",13,Muted));
        Gap(p,12);
        var actions=Put(p,new WrapPanel());
        longshotPlay=Put(actions,Btn("Play Longshot","\uE768",()=>RunLongshot(false),true));
        longshotPlay.Margin=new Thickness(0,0,9,0);
        var openLauncher=Put(actions,Btn("Open Launcher",null,()=>RunLongshot(true)));
        openLauncher.Margin=new Thickness(0,0,9,0);
        longshotRepair=Put(actions,Btn("Restore Streamline",null,()=>{
            if(busy||checkingLaunch||diskStopped)return;
            if(Ask("Back up this profile and switch the NGX trial back to Streamline with fixed 4× requested? The runtime can limit output.","Restore Streamline")){
                WithFreshGpu(delegate{
                    new Longshot().Repair(false);
                    Notify("Streamline restored. Check actual output after launching.");
                    UpdateLaunchers();
                });
            }
        }));
        longshotRepair.Margin=new Thickness(0,0,9,0);
        longshotAction=Put(actions,Btn("Restore backup",null,()=>{
            if(busy||checkingLaunch||diskStopped)return;
            if(Longshot.Queued()){
                if(Ask("Cancel the queued Longshot change?","Longshot"))Longshot.Queued(true);
            }else{
                var game=new Longshot();
                if(game.Managed&&Ask("Restore the previous Longshot generation settings and move the trial files into the backup folder? Close the game first.","Restore Longshot")){
                    game.Restore();Notify("Longshot trial removed.");
                }
            }
            UpdateLaunchers();
        }));
        longshotAction.HorizontalAlignment=HorizontalAlignment.Left;
    }
    void RunLongshot(bool window){
        if(DateTime.UtcNow-lastLaunch<TimeSpan.FromSeconds(3)||busy||diskStopped)return;
        WithFreshGpu(delegate{
            lastLaunch=DateTime.UtcNow;
            Notify(Longshot.Launch(window));
        });
    }
    Dictionary<string,string> launcherApps=new Dictionary<string,string>();
    bool appsLoaded,readingApps;
    int appGeneration;
    StackPanel appButtons;
    void ReadApps(bool refresh){
        if(busy||diskStopped||readingApps||appsLoaded&&!refresh)return;
        int generation=appGeneration;
        var scope=drives.ToArray();
        readingApps=true;
        var worker=new System.ComponentModel.BackgroundWorker();
        worker.DoWork+=delegate(object sender,System.ComponentModel.DoWorkEventArgs e){e.Result=LaunchPadApps.Find(null,scope);};
        worker.RunWorkerCompleted+=delegate(object sender,System.ComponentModel.RunWorkerCompletedEventArgs e){
            worker.Dispose();readingApps=false;
            if(IsDisposed||Disposing||diskStopped)return;
            if(e.Error!=null&&Game.DiskFault(e.Error)){HaltMonitoring();return;}
            if(generation!=appGeneration){
                if(!busy&&Visible&&(page==1||updatePicker!=null||finder!=null))ReadApps(true);
                return;
            }
            appsLoaded=true;
            launcherApps=e.Error==null?(Dictionary<string,string>)e.Result:new Dictionary<string,string>();
            if(e.Error!=null)Notify("Could not read local shortcuts. Reopen Launchers to retry.");
            if(page==1&&appButtons!=null)FillApps();
            if(updatePicker!=null)updatePicker();
            if(updateFinder!=null)updateFinder();
        };
        worker.RunWorkerAsync();
    }
    void OpenApp(KeyValuePair<string,string> item,Game game=null){
        if(DateTime.UtcNow-lastLaunch<TimeSpan.FromSeconds(2)||diskStopped||busy||checkingLaunch)return;
        if(game!=null&&(Selected!=game||page!=0||LaunchPadApps.Picker(game)!=item.Key))return;
        var request=BeginLaunch("Checking "+item.Key+"…");
        var scope=drives.ToArray();
        var worker=new System.ComponentModel.BackgroundWorker();
        worker.DoWork+=delegate(object sender,System.ComponentModel.DoWorkEventArgs e){e.Result=LaunchPadApps.Find(item.Key,scope);};
        worker.RunWorkerCompleted+=delegate(object sender,System.ComponentModel.RunWorkerCompletedEventArgs e){
            worker.Dispose();
            bool allowed=FinishLaunch(request);
            if(IsDisposed||Disposing)return;
            if(e.Error!=null&&Game.DiskFault(e.Error)){HaltMonitoring();return;}
            if(!allowed||game!=null&&(!games.Contains(game)||LaunchPadApps.Picker(game)!=item.Key))return;
            try{
                if(e.Error!=null)throw new IOException("Could not verify the shortcut. Check the launcher installation.");
                LaunchPadApps.Open(item,(Dictionary<string,string>)e.Result);
                lastLaunch=DateTime.UtcNow;
                Notify(game==null?"Opening "+item.Key+"…":"Choose "+game.Name+" in "+item.Key+".");
            }catch(Exception ex){
                if(Game.DiskFault(ex))HaltMonitoring();
                else{Notify(ex.Message);appsLoaded=false;ReadApps(true);}
            }
        };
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
            Put(content,Txt(name,16,White,true));
            if(group!=null){
                string store=group.Key;
                var browse=Put(content,Btn("View "+group.Count()+(group.Count()==1?" game":" games")+"  ›",null,()=>ShowStore(store),false,true));
                browse.IsEnabled=!busy&&!diskStopped;
                browse.Padding=new Thickness(0,3,5,2);browse.MinHeight=24;browse.Foreground=Purple;
                browse.HorizontalAlignment=HorizontalAlignment.Left;
                AutomationProperties.SetName(browse,"Browse "+store+" games");
                if(AutomationProperties.GetName(browse)==focus)restore=browse;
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
                DockPanel.SetDock(open,System.Windows.Controls.Dock.Right);Put(header,open);
            }
            content.VerticalAlignment=VerticalAlignment.Center;Put(header,content);
            var tile=Put(grid,Box(header,17));tile.Margin=new Thickness(6,0,6,12);
        }
        if(restore!=null&&finder==null)restore.Focus();
    }
    void LaunchPad(){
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
        ReadApps(true);FillApps();
        Gap(globalBody,10);
    }
    void LauncherPage(){
        GlobalTitle("Launchers","View games in your library or open a launcher directly. Press Ctrl + K to search both.");
        if(diskStopped){Put(globalBody,Txt("Monitoring stopped after a disk error. Review drives before trying again.",14,Amber));return;}
        LongshotControls();
        LaunchPad();
        foreach(bool gta in new[]{true,false}){
            int i=gta?0:1;
            launcherConfig[i]=launcherReading[i]=null;
            if(!RendererFG.Present(gta))continue;
            var p=Stack();Put(globalBody,Box(p,24));
            var icon=Box(Glyph(gta?"\uE7FC":"\uE7F4",23,Purple),13,InkBrush("#302B46"),12);
            icon.Margin=new Thickness(0,0,14,0);
            var header=Put(p,new DockPanel());Put(header,icon);
            Put(header,CopyBlock(gta?"Americas Launcher":"Lichii",gta?"GTA   ·   VODKA renderer":"Vulkan   ·   Integrated Lossless Scaling"));
            Divider(p,17);
            launcherConfig[i]=Fact(p,"Configuration","Reading…");Gap(p,12);launcherReading[i]=Fact(p,"Renderer report","Waiting…",Purple);
            launcherConfig[i].MaxWidth=launcherReading[i].MaxWidth=470;
            string block=RendererFG.BlockReason(gta,Hardware.Current);
            if(block!=null){Gap(p,10);Put(p,Txt(block,13,Amber));}
            Gap(p,18);
            var buttons=Put(p,new WrapPanel());
            foreach(bool restore in new[]{false,true}){
                var b=Put(buttons,Btn(restore?"Restore backup":"Configure FG",restore?"\uE7A7":"\uE713",()=>{
                    if(busy||checkingLaunch||diskStopped)return;
                    bool shared=!gta&&RendererFG.Shared;
                    string msg=(restore?"Restore the previous frame generation settings?":gta?"Request DLSS FG at 4× with a 60 FPS base cap?":"Request integrated LSFG targeting 240 FPS?")+
                        (shared?" Lichii shares this configuration with Eden. Both will change.":"");
                    if(!Ask(msg,"Launcher settings"))return;
                    Action apply=delegate{Notify(RendererFG.Apply(gta,restore));LauncherPage();};
                    if(restore)apply();else WithFreshGpu(apply);
                },!restore));
                b.IsEnabled=!busy&&(restore?File.Exists(RendererFG.Backup(gta)):block==null);b.Margin=new Thickness(0,0,9,0);
            }
            Gap(globalBody,16);
        }
        if(launcherConfig.Any(t=>t!=null))Put(globalBody,Txt("Close the launcher and renderer before making changes. The tray checks for generated frames during play.",13,Muted));
        UpdateLaunchers();
    }
    void UpdateLaunchers(){
        if(longshotStatus!=null){
            try{
                var game=new Longshot();bool pending=Longshot.Queued();
                longshotStatus.Text=pending?"Change queued    ·    Waiting for Longshot to exit":game.Status();
                ShowPart(longshotRepair,!pending&&Hardware.Current.Legacy&&game.Managed&&game.HasNgxOverride);
                ShowPart(longshotPlay,File.Exists(Longshot.LauncherPath));
                longshotPlay.IsEnabled=!busy&&!pending&&!game.Open&&(!game.Managed||Hardware.Current.Legacy);
                longshotRepair.IsEnabled=!busy&&!game.Open;
                ((TextBlock)((StackPanel)longshotAction.Content).Children[0]).Text=pending?"Cancel change":"Restore backup";
                AutomationProperties.SetName(longshotAction,pending?"Cancel change":"Restore backup");
                ShowPart(longshotAction,pending||game.Managed);
                longshotAction.IsEnabled=!busy&&(pending||!game.Open);
            }catch(Exception ex){
                if(Game.DiskFault(ex))throw;
                longshotStatus.Text=ex.Message+"  ·  Open Launcher to review the installation.";ShowPart(longshotAction,false);ShowPart(longshotRepair,false);
                ShowPart(longshotPlay,false);
            }
        }
        for(int i=0;i<2;i++){
            if(launcherConfig[i]==null)continue;
            string[] result=RendererFG.Report(i==0).Split('\n');
            launcherConfig[i].Text=Clean(result[0]);launcherReading[i].Text=result.Length>1?Clean(result[1]):"No report available";
        }
    }
}
