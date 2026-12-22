using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows.Input;
using System.Windows.Controls;

static class GamePlayTests {
    static void Check(bool ok,string name){if(!ok)throw new Exception("Play: "+name);}
    static void Shortcuts(){
        const string app="Steam",old=@"C:\Old\steam.exe",next=@"C:\Updated\Steam.exe";
        var pair=new KeyValuePair<string,string>(app,old);
        var map=new Dictionary<string,string>{{app,old}};
        Check(LaunchPadApps.InScope(old,new[]{@"c:\"})&&!LaunchPadApps.InScope(old,new[]{@"D:\"})&&
            !LaunchPadApps.InScope(old,new string[0]),"honor excluded drives before checking shortcut files");
        Check(LaunchPadApps.Choose(app,new[]{old,next},x=>x==next)==next,"missing old shortcut does not hide update");
        Check(LaunchPadApps.Choose(app,new[]{old,next},x=>true)==null,"ambiguous installs");
        Check(LaunchPadApps.Choose(app,new[]{null,old,old.ToUpperInvariant()},x=>true)==old,"case-insensitive duplicate");
        Check(LaunchPadApps.Choose(app,new[]{old,@"\\remote\share\steam.exe"},x=>x!=old)==null,"no available local install");
        Check(LaunchPadApps.Matches(pair,map),"unchanged shortcut");
        map[app]=next;Check(!LaunchPadApps.Matches(pair,map),"stale launch request");
        map.Clear();Check(!LaunchPadApps.Matches(pair,map),"removed shortcut");
        var game=new Game{Name="Example Game"};
        string label=LaunchPadApps.ChoiceLabel(game,"GOG Galaxy");
        Check(label.StartsWith("Open GOG")&&Deck.SearchMatches(label,"play example")&&Deck.SearchMatches(label,"open galaxy"),"honest picker search");
        var token=new LaunchCheck(0,game);
        Check(token.Cancel()&&!token.Cancel()&&!token.Finish(0,game,true),"cancel persists after returning");
        Check(!new LaunchCheck(0,game).Finish(0,new Game{Name=game.Name},true),"replacement snapshot");
        Check(!new LaunchCheck(0,game).Finish(1,game,true)&&!new LaunchCheck(0,game).Finish(0,game,false),"navigation and hidden window");
        Check(!new LaunchCheck(0,game).Finish(0,game,true,TimeSpan.FromSeconds(30)),"ignore delayed launch after slow verification");
        token=new LaunchCheck(1,null);
        Check(token.Finish(1,null,true)&&!token.Finish(1,null,true),"one dispatch per user action");
        Console.WriteLine("PASS changed launcher shortcuts, explicit picker search, cancelled and stale checks");
    }
    static void HeadlessLayout(){
        Check(Deck.MenuIndex(0,17,Key.Up)==16&&Deck.MenuIndex(16,17,Key.Down)==0,"cycle menu");
        Check(Deck.MenuIndex(1,17,Key.End)==16&&Deck.MenuIndex(12,17,Key.Home)==0&&
            Deck.MenuIndex(-1,0,Key.Up)==-1&&Deck.MenuIndex(0,4,Key.Enter)==-1,"menu boundaries");
        Check(Deck.FinderHeight(340)<=120&&Deck.FinderHeight(570)==267,"compact search");
        var plot=new Grid();
        var retained=new Deck.TimingPlot(plot,false);
        var original=plot.Children.Cast<System.Windows.UIElement>().ToArray();
        var chart=new SessionChart{Max=4,Values={210,240,220}};
        retained.Update(chart,240,true);
        var layer=(Canvas)plot.Children.OfType<Viewbox>().Single().Child;
        var line=layer.Children.OfType<System.Windows.Shapes.Polyline>().Single();
        var first=line.Points;
        for(int i=0;i<16;i++)retained.Update(new SessionChart{Max=4,Values={210,240,220}},240,true);
        Check(first==line.Points&&first.IsFrozen,"steady sample reused");
        retained.Update(chart,360,true);
        Check(first!=line.Points,"changed target recomputed");first=line.Points;
        chart.Values[2]=235;retained.Update(chart,360,true);
        Check(first!=line.Points&&line.Points.Count==3,"data refreshed");
        chart.Rendered.AddRange(new double[]{52,60,59});
        retained.Update(chart,240,true,true);
        Check(plot.ToolTip.ToString().StartsWith("Rendered FPS")&&plot.ToolTip.ToString().Contains("52–60")&&
            !plot.ToolTip.ToString().Contains("240"),"render-only chart excludes generated frames");
        retained.Update(chart,240,true);
        Check(plot.ToolTip.ToString().StartsWith("Estimated FPS"),"estimated plot resumes after confirmation");
        retained.Update(null,240,false);
        retained.Update(null,240,false);
        Check(plot.Height==143&&plot.Children.OfType<Viewbox>().Single().Visibility==System.Windows.Visibility.Collapsed,"idle chart");
        retained.Update(chart,240,true);
        Check(plot.Height==83&&original.SequenceEqual(plot.Children.Cast<System.Windows.UIElement>())&&
            line==layer.Children.OfType<System.Windows.Shapes.Polyline>().Single(),"no chart teardown between samples");
        Check(Deck.SearchMatches("Open Lossless Scaling","lsfg")&&Deck.SearchMatches("Compare CSV   ·   Frame pacing","stutter"),"global actions");
        Console.WriteLine("PASS stable chart layers, no-op repeats, idle and live transitions and standalone search");
        // Parse and lay out only the embedded grid. No Deck, window, input or shell.
        using(var stream=typeof(Deck).Assembly.GetManifestResourceStream("Studio.xaml")){
            var root=(Grid)System.Windows.Markup.XamlReader.Load(stream);
            var bg=((System.Windows.Media.SolidColorBrush)root.Background).Color;
            Check(bg==StudioSurface.Clear&&bg.A==255&&bg.R==StudioSurface.Back.R&&bg.G==StudioSurface.Back.G&&bg.B==StudioSurface.Back.B,"opaque host palette");
            var list=(ListBox)root.FindName("gamesList");
            Check(list.ItemContainerStyle!=null&&System.Windows.Automation.AutomationProperties.GetName(list)=="Games","accessible library");
            var clear=(Button)root.FindName("clearFilter");
            Check(clear.Visibility==System.Windows.Visibility.Collapsed,"no filter pill on first run");
            clear.Visibility=System.Windows.Visibility.Visible;clear.Content="Waiting for gameplay     ×";
            var tabs=(StackPanel)root.FindName("nav");
            foreach(var name in new[]{"Library","Launchers","Settings"})
                tabs.Children.Add(new Button{Content=name,Height=67,Style=(System.Windows.Style)root.Resources["PageLink"]});
            var cancel=(Button)root.FindName("cancelCheck");
            Check(System.Windows.Automation.AutomationProperties.GetName(cancel).Contains("Cancel"),"named cancel");
            ((Border)root.FindName("alert")).Visibility=cancel.Visibility=System.Windows.Visibility.Visible;
            foreach(int height in new[]{360,500,804}){
                root.Measure(new System.Windows.Size(955,height));root.Arrange(new System.Windows.Rect(0,0,955,height));
                Check(cancel.ActualWidth>0&&list.ActualHeight>0,"short layout "+height);
            }
        }
        Console.WriteLine("PASS embedded WPF layout without a window, keyboard navigation and compact search");
    }
    static void Presentation(){
        Check(Deck.LauncherName("Ubisoft")=="Ubisoft Connect"&&Deck.LauncherName("Epic")=="Epic Games"&&
            Deck.LauncherName("GOG")=="GOG Galaxy"&&Deck.LauncherName("Steam")=="Steam","link stores with the correct app");
        Check(Deck.LauncherInitials("Epic Games")=="EG"&&Deck.LauncherInitials("EA")=="EA"&&
            Deck.LauncherInitials("")=="?"&&Deck.TileColor(null).IsFrozen,"local artwork fallback");
        var g=new Game{Name="Sample",AppId="11"};
        Check(Deck.DisplayBadge(g)=="No DLSS FG found"&&g.CardStatus.StartsWith("Steam"),"no blanket claims about integrated generation");
        g.FoundSR=true;
        Check(Deck.DisplayBadge(g)=="DLSS upscaling found","scope upscaling evidence");
        g.Incomplete=true;
        Check(Deck.DisplayBadge(g)=="Check game files","partial scan caution");
        g.RestoreOriginals=true;
        Check(Deck.DisplayBadge(g)=="Restore originals","recovery takes priority over compatibility");
        var scene=new Insights{Batches=20,HitRate=75};
        Check(!Deck.FocusedSummary(scene).Contains("%"),"no unverified target percentage");
        scene.Target=240;scene.Batches=4;
        Check(!Deck.FocusedSummary(scene).Contains("%"),"suppress insufficient sampling");
        scene.Batches=20;
        Check(Deck.FocusedSummary(scene)=="75% of samples reached 240 FPS","goal and sample count semantics");
        Console.WriteLine("PASS store identities, artwork, graphics evidence and frame timing summaries");
    }
    static void DuplicatePlay(string root){
        string dir=Directory.CreateDirectory(Path.Combine(root,"Timing")).FullName;
        string folder=Directory.CreateDirectory(Path.Combine(dir,"rtx-encore-logs")).FullName;
        string file=Path.Combine(folder,"rtx-encore-status.json");
        using(var self=System.Diagnostics.Process.GetCurrentProcess()){
            var g=new Game{Dir=dir,Exe=self.MainModule.FileName};
            GamePlay.CheckRunning(g);
            string status="{\"state\":\"running\",\"process\":{\"id\":"+self.Id+",\"executable\":\""+Path.GetFileName(g.Exe)+"\"}}";
            File.WriteAllText(file,status);
            try{GamePlay.CheckRunning(g);throw new Exception("duplicate launch accepted");}
            catch(IOException error){Check(error.Message.Contains("already running"),"active session feedback");}
            File.SetLastWriteTimeUtc(file,self.StartTime.ToUniversalTime().AddMinutes(-1));
            GamePlay.CheckRunning(g);
            File.WriteAllText(file,status.Replace("running","closed"));
            GamePlay.CheckRunning(g);
        }
        Console.WriteLine("PASS duplicate launch check ignores absent, earlier and closed sessions");
    }
    static void Browse(string home){
        Check(Deck.BrowseScope(new[]{@"C:\",@"D:\"},new[]{@"c:\",@"E:\"}).SequenceEqual(new[]{@"C:\"}),"a broader rescan cannot expand session consent");
        string scope=Directory.CreateDirectory(Path.Combine(home,"Scope")).FullName;
        string root=Directory.CreateDirectory(Path.Combine(scope,"Example")).FullName;
        string common=Path.Combine(home,"Unselected","steamapps","common");
        var entry=new LauncherEntry{Root=root,Store="Epic",Id="Example_123",Name="Example"};
        var install=OtherStores.Map(entry);
        var excluded=OtherStores.Map(new LauncherEntry{Root=home,Store="GOG",Name="Outside",Id="3"});
        var existing=new Game{AppId="12",Name="Other"};
        var data=new[]{install,install,excluded};
        var plain=new Game{Root=root,Library=scope,Name="Example"};
        var original=new[]{existing,plain};
        var found=OtherStores.Browse(common,new[]{scope},original,data,new Game[0],null);
        Check(original[1]==plain&&!plain.BrowseOnly&&!found.Contains(plain),"replace plain Epic folder only in new result");
        foreach(var conflict in new[]{new Game{Root=root,Desktop=true},new Game{Root=root,AppId="987"},new Game{Root=root,ListedManaged=true},
            new Game{Root=root,HasEncore=true},new Game{Root=scope},new Game{Root=Path.Combine(root,"Nested")}}){
            var preserved=OtherStores.Browse(common,new[]{scope},new[]{conflict},data,new Game[0],null);
            Check(preserved.Count==1&&preserved[0]==conflict,"keep conflicting root");
        }
        var xbox=OtherStores.Map(new LauncherEntry{Root=Path.Combine(root,"Content"),Store="Xbox",Name="Example",Id="sample"});
        Check(OtherStores.Placeholder(plain,xbox)&&!OtherStores.Placeholder(new Game{Root=root,Exe="Game.exe"},xbox),"Xbox placeholder only");
        Check(found.Count==2&&found[0]==existing,"isolated browse and deduplication");
        var g=found.Single(x=>x.BrowseOnly);
        Check(g.Root==root&&g.SteamBase==null&&!g.Watched&&!existing.BrowseOnly,"exclude other drives and avoid watch");
        Check(GamePlay.Route(g)!=null&&g.Launcher==entry&&Deck.Badge(g).Contains("Epic"),"Epic can play without enabling setup");
        Check(Deck.StoreMatch(g,"Epic")&&!Deck.StoreMatch(g,"Steam")&&!Deck.StoreMatch(existing,"Epic"),"exact launcher filter");
        g.Deferred=true;Check(!Deck.StoreMatch(g,"Epic"),"skip cached listings in installed counts");g.Deferred=false;
        foreach(var gpu in new[]{Hardware.Classify("NVIDIA GeForce RTX 3080"),Hardware.Classify("NVIDIA GeForce RTX 5060"),
            Hardware.Classify("AMD Radeon RX 7800 XT"),Hardware.Classify("Intel Arc A770"),Hardware.Classify("Intel UHD","RTX 3080"),Hardware.Classify()}){
            Hardware.Current=gpu;
            Check(Router.Choose(home,g,null)==Route.Keep&&GamePlay.Route(g)!=null,"browse across GPUs");
        }
        g.Watched=true;g.HasEncore=true;g.Info.Tags.Add(2);g.Info.OfflineEvidence=true;
        Check(!Deck.UsableEncore(g)&&!Neural.CanAutomate(g)&&Router.Choose(home,g,null)==Route.Keep,"no tuning on browse");
        var clean=OtherStores.Browse(common,new[]{scope},found,new SteamInstall[0],new Game[0],null);
        Check(clean.Count==1&&clean[0]==existing&&found.Count==2&&!Directory.EnumerateFileSystemEntries(root).Any(),"refresh removed game without writes");
        Console.WriteLine("PASS library-only launcher discovery, refresh, drive scope and cross-GPU isolation");
    }
    static void CancelledRead(Action work,string label){
        try{work();}
        catch(OperationCanceledException){return;}
        throw new Exception("Launch cancellation missed "+label);
    }
    static void CancelWorkers(string home,Game selected){
        var folder=Directory.CreateDirectory(Path.Combine(home,"CancelRead")).FullName;
        var sample=new Game{Name="Cancel",Root=folder};
        for(int i=0;i<80;i++)Directory.CreateDirectory(Path.Combine(folder,"level"+i));
        var request=new LaunchCheck(0,selected);
        using(var entered=new System.Threading.ManualResetEventSlim())
        using(var release=new System.Threading.ManualResetEventSlim()){
            var task=System.Threading.Tasks.Task.Run(()=>CancelledRead(()=>sample.Inspect(true,()=>{
                if(sample.WalkFolders==3){
                    entered.Set();
                    if(!release.Wait(5000))throw new TimeoutException();
                }
                request.Checkpoint();
            }),"real folder walk"));
            try{
                Check(entered.Wait(5000),"worker reached nested folder");
                Check(request.Cancel(),"cancel active read");
            }finally{release.Set();task.GetAwaiter().GetResult();}
        }
        Check(sample.WalkFolders==3&&sample.Incomplete&&!sample.Ready&&!sample.CanChange&&!sample.CanRestore&&
            !request.Finish(0,selected,true),"cancelled partial inspection cannot confer readiness");
        var next=new LaunchCheck(0,selected);
        sample.Inspect(true,next.Checkpoint);
        Check(sample.WalkFolders==81,"replacement walk independently reaches every folder");
        Directory.Delete(folder,true);
        int attempts=0;
        CancelledRead(()=>LaunchPadApps.ResolveKnown("Steam",new[]{"a","b"},p=>{
            attempts++;next.Cancel();return null;
        },p=>false,true,next.Checkpoint),"shortcut candidates");
        Check(attempts==1,"no second shortcut read");
        CancelledRead(()=>SteamInstall.InspectBatch(home,new[]{"missing"},false,false,next.Checkpoint),"manifest batch");
        CancelledRead(()=>SteamInfo.Load(home,new HashSet<string>{"987654321"},false,null,next.Checkpoint),"metadata read");
        CancelledRead(()=>new InstallWatch().Snapshot(home,null,next.Checkpoint),"watch inventory");
        StoreTicket pending=null;
        string route=null;
        try{
            CancelledRead(()=>GamePlay.Prepare(selected,new string[0],out route,out pending,next.Checkpoint),"queued command");
            Check(pending==null&&route==null,"no ticket for cancelled check");
            var late=new LaunchCheck(0,selected);
            int boundaries=0;
            CancelledRead(()=>GamePlay.Prepare(selected,new[]{Path.GetPathRoot(home)},out route,out pending,()=>{
                // Enter verify, read the index, probe one library, then cancel after ticket.Recheck.
                if(++boundaries==4)late.Cancel();
                late.Checkpoint();
            }),"checked selection before handoff");
            Check(pending!=null&&!late.Finish(0,selected,true),"prepared route revoked before dispatch");
        }finally{if(pending!=null)pending.Dispose();}
        var replacement=new LaunchCheck(0,selected);
        try{
            var command=GamePlay.Prepare(selected,new[]{Path.GetPathRoot(home)},out route,out pending,replacement.Checkpoint);
            Check(replacement.Finish(0,selected,true)&&command.FileName==route,"replacement gets its own verified route");
            pending.RecheckDispatch(selected,command);
            CancelledRead(replacement.Checkpoint,"late worker after finish");
        }finally{if(pending!=null)pending.Dispose();}
        Console.WriteLine("PASS Play cancellation stops queued reads, nested inspection and shortcuts, revokes prepared routes and allows a clean retry");
    }
    internal static void LibraryIndex(string home,params string[] others){
        string[] roots=new[]{home}.Concat(others).ToArray();
        var body=new System.Text.StringBuilder("\"libraryfolders\"\n{\n");
        for(int i=0;i<roots.Length;i++){
            body.AppendFormat("\t\"{0}\"\n\t{{\n\t\t\"path\"\t\"{1}\"\n",i,roots[i].Replace("\\","\\\\"));
            body.Append("\t\t\"apps\"\n\t\t{\n\t\t}\n\t}\n");
        }
        File.WriteAllText(Path.Combine(home,"steamapps","libraryfolders.vdf"),body.Append("}\n").ToString());
    }
    static void RefuseSteam(Action work,string label){
        try{work();}catch(IOException){return;}
        throw new Exception("Steam verification accepted "+label);
    }
    static void ScopedQuickPlay(string home){
        var primary=Path.Combine(home,"Pick");
        var other=Path.Combine(home,"Away");
        string apps=Path.Combine(primary,"steamapps"),away=Path.Combine(other,"steamapps");
        string common=Path.Combine(apps,"common");
        Directory.CreateDirectory(Path.Combine(common,"Future"));
        Directory.CreateDirectory(Path.Combine(away,"common","Future"));
        LibraryIndex(primary,other);
        string file=Path.Combine(apps,"appmanifest_987654321.acf");
        DiscoveryTests.Manifest(file,"1");
        var entry=SteamInstall.Read(file);
        var selected=new Game{AppId=entry.Id,Install=entry,Root=entry.Root,Name=entry.Name,SteamBase=primary};
        var pick=new ScanRun.StartTitle(selected);
        var watch=new InstallWatch{Drives=new[]{Path.GetPathRoot(home)}};
        string data=File.ReadAllText(file);
        const int count=64;
        for(int i=0;i<count;i++){
            string id=(90000+i).ToString(System.Globalization.CultureInfo.InvariantCulture);
            string folder="Other"+id;
            Directory.CreateDirectory(Path.Combine(away,"common",folder));
            File.WriteAllText(Path.Combine(away,"appmanifest_"+id+".acf"),
                data.Replace(entry.Id,id).Replace("\"Future\"","\""+folder+"\""));
        }
        Check(watch.Snapshot(common).Count==count+1,"full watch still sees other titles");
        // The multi-file reader can call the checkpoint on several workers.
        // One index read and two library visits precede the manifest reads.
        for(int attempt=0;attempt<8;attempt++){
            int all=0,focused=0;
            var fullPick=pick.Resolve(watch.Snapshot(common,null,()=>System.Threading.Interlocked.Increment(ref all)));
            var scopedPick=pick.Refresh(watch,common,()=>System.Threading.Interlocked.Increment(ref focused));
            Check(fullPick.Key==entry.Key&&scopedPick.Key==entry.Key&&all-focused==count&&focused==4&&all==count+4,
                "only the unrelated library manifest reads retire. Full "+all+", scoped "+focused+", attempt "+attempt);
        }
        using(File.Open(Path.Combine(away,"appmanifest_90000.acf"),FileMode.Open,FileAccess.ReadWrite,FileShare.None))
            Check(pick.Refresh(watch,common,null).Key==entry.Key,"unrelated locked manifest cannot stall a check");
        string duplicate=Path.Combine(away,Path.GetFileName(file));
        File.WriteAllText(duplicate,"pending");
        RefuseSteam(()=>pick.Refresh(watch,common,null),"pending duplicate in another library");
        File.WriteAllText(duplicate,data);
        RefuseSteam(()=>pick.Refresh(watch,common,null),"completed duplicate in another library");
        File.Delete(duplicate);
        string shared=Path.Combine(apps,"appmanifest_77777.acf");
        File.WriteAllText(shared,data.Replace(entry.Id,"77777"));
        RefuseSteam(()=>pick.Refresh(watch,common,null),"another ID sharing the chosen folder");
        File.Delete(shared);
        var secondary=SteamInstall.Read(Path.Combine(away,"appmanifest_90000.acf"));
        var secondPick=new ScanRun.StartTitle(new Game{AppId=secondary.Id,Install=secondary,Root=secondary.Root,
            Name=secondary.Name,SteamBase=primary});
        Check(secondPick.Refresh(watch,common,null).Key==secondary.Key,"secondary selection checks its own folder");
        LibraryIndex(primary);
        RefuseSteam(()=>secondPick.Refresh(watch,common,null),"library no longer registered");
        LibraryIndex(primary,other);
        int checks=0;
        CancelledRead(()=>pick.Refresh(watch,common,()=>{if(++checks==2)throw new OperationCanceledException();}),
            "cancelled scoped inventory");
        DiscoveryTests.Manifest(file,"2");
        RefuseSteam(()=>pick.Refresh(watch,common,null),"scoped check uses the current build");
        DiscoveryTests.Manifest(file,"1");
        for(int pair=0;pair<6;pair++){
            long before=0,after=0;
            for(int step=0;step<2;step++){
                bool full=(pair+step)%2==0;
                var timer=System.Diagnostics.Stopwatch.StartNew();
                var result=full?pick.Resolve(watch.Snapshot(common)):pick.Refresh(watch,common,null);
                timer.Stop();
                Check(result.Key==entry.Key,"fresh selection after retry");
                if(full)before=timer.ElapsedTicks;else after=timer.ElapsedTicks;
            }
            Console.WriteLine("QUICKINDEX other="+count+" pair="+pair+" old="+before+" new="+after+
                " hz="+System.Diagnostics.Stopwatch.Frequency);
        }
        Console.WriteLine("PASS Scoped Quick Play skips unrelated Steam manifests and rejects cross-library IDs, same-root aliases, unregistered and stale selections");
    }

    static void SteamHandoff(string home,Game selected){
        var scope=new[]{Path.GetPathRoot(home)};
        string file=selected.Install.FileName,index=Path.Combine(home,"steamapps","libraryfolders.vdf");
        string other=Path.Combine(home,"Second");
        string alternate=Path.Combine(Directory.CreateDirectory(Path.Combine(other,"steamapps")).FullName,Path.GetFileName(file));
        LibraryIndex(home,other);
        ScopedQuickPlay(home);
        StoreTicket ticket=null;
        string route;
        Action prepare=()=>{
            StoreTicket attempt=null;
            try{GamePlay.Prepare(selected,scope,out route,out attempt);}
            finally{if(attempt!=null)attempt.Dispose();}
        };
        prepare();
        RefuseSteam(()=>{using(SteamLaunchLibraries.Capture(selected,new string[0],null)){}}, "excluded scope");
        using(File.Open(index,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
            RefuseSteam(prepare,"unreadable library index");
        LibraryIndex(other);
        try{
            selected.SteamBase=other;
            RefuseSteam(prepare,"selected manifest outside the registered libraries");
        }finally{selected.SteamBase=home;}
        int checks=0;
        CancelledRead(()=>{using(SteamLaunchLibraries.Capture(selected,scope,()=>{
            if(++checks==3)throw new OperationCanceledException();
        })){}}, "Steam library checks");
        try{
            var command=GamePlay.Prepare(selected,scope,out route,out ticket);
            ticket.RecheckDispatch(selected,command);
            File.WriteAllText(alternate,"pending");
            RefuseSteam(()=>ticket.RecheckDispatch(selected,command),"duplicate after verification");
        }finally{if(ticket!=null)ticket.Dispose();}
        RefuseSteam(prepare,"second manifest, even if incomplete");
        File.Delete(alternate);
        ticket=null;
        try{
            var command=GamePlay.Prepare(selected,scope,out route,out ticket);
            LibraryIndex(home);
            RefuseSteam(()=>ticket.RecheckDispatch(selected,command),"library removed after verification");
        }finally{if(ticket!=null)ticket.Dispose();}
        LibraryIndex(home,other);
        string vdf=File.ReadAllText(index);
        int at=vdf.LastIndexOf("\t\t}\n",StringComparison.Ordinal);
        File.WriteAllText(index,vdf.Insert(at,"\t\t\t\""+selected.AppId+"\"\t\"123\"\n"));
        RefuseSteam(prepare,"different owner recorded in Steam Storage");
        LibraryIndex(home);
        var original=File.ReadAllBytes(file);
        DateTime stamp=File.GetLastWriteTimeUtc(file);
        var start=new ScanRun.StartTitle(selected);
        try{
            File.WriteAllText(file,File.ReadAllText(file).Replace("Future game","Future test"));
            File.SetLastWriteTimeUtc(file,stamp);
            var changed=SteamInstall.Read(file);
            Check(changed!=null&&changed.Key==selected.Install.Key&&changed.Name!=selected.Install.Name,"same-key title change");
            RefuseSteam(()=>start.Resolve(new[]{changed}),"changed Quick Play title");
            using(var direct=new StoreTicket(StoreAdapter.Steam,selected))
                RefuseSteam(()=>direct.Recheck(selected),"changed Steam title without directory signals");
        }finally{File.WriteAllBytes(file,original);File.SetLastWriteTimeUtc(file,stamp);}
        prepare();
        Console.WriteLine("PASS Steam scoped libraries, cancellation, locked index, competing claims, handoff drift and same-build title changes");
    }

    internal static void Run(){
        var home=Path.Combine(Path.GetTempPath(),"FrameDeck-"+Guid.NewGuid().ToString("N"));
        var root=Path.Combine(home,@"steamapps\common\Future");
        Directory.CreateDirectory(root);
        var before=Hardware.Current;
        string oldHome=RuntimeSet.Home;
        try{
            RuntimeSet.Home=home;
            Shortcuts();HeadlessLayout();Presentation();DuplicatePlay(home);Browse(home);Hardware.Current=before;
            var interrupted=Path.Combine(home,@"steamapps\appmanifest_2272250.acf");
            DiscoveryTests.Manifest(interrupted,"1");
            File.WriteAllText(interrupted,File.ReadAllText(interrupted).Replace("987654321","2272250"));
            var partial=new Game{AppId="2272250",Install=SteamInstall.Read(interrupted),Root=root,Info=new SteamInfo{Id="2272250",Type="Game"},
                Exe=Path.Combine(root,@"FMF2\Binaries\Win64\FMF2-Win64-Shipping.exe"),Dir=Path.Combine(root,@"FMF2\Binaries\Win64"),
                Plugin=Path.Combine(root,@"FMF2\Plugins\Streamline\Binaries\ThirdParty\Win64")};
            Check(GamePlay.Verify(partial)!=null,"complete runtime");
            var marker=Path.Combine(Directory.CreateDirectory(RuntimeSet.Backup(partial)).FullName,"active.txt");
            File.WriteAllText(marker,"fixture");
            try{GamePlay.Verify(partial);throw new Exception("Unfinished runtime accepted");}
            catch(IOException ex){Check(ex.Message.Contains("Restore originals"),"runtime recovery guidance");}
            Deck.SnapshotMod(partial);
            Check(GamePlay.Route(partial)==null&&Deck.HealthMatch(partial,13)&&Deck.Badge(partial)=="Restore originals","runtime review in library");
            File.Delete(marker);
            Deck.SnapshotMod(partial);Check(!Deck.HealthMatch(partial,13),"review clears after fresh checks");
            Check(GamePlay.Verify(partial)!=null,"restored runtime");
            var file=Path.Combine(home,@"steamapps\appmanifest_987654321.acf");
            DiscoveryTests.Manifest(file,"1");
            var install=SteamInstall.Read(file);
            var game=new Game{AppId=install.Id,Install=install,Root=root,SteamBase=home,Name=install.Name,Blocked=true};
            Check(GamePlay.Verify(game)=="steam://rungameid/987654321","store route independent of mod eligibility");
            SteamHandoff(home,game);
            CancelWorkers(home,game);
            game.HasEncore=true;Check(GamePlay.Route(game)==null,"unsafe modified game");
            game.HasEncore=false;game.ListedManaged=true;Check(GamePlay.Route(game)==null,"invalid managed profile");
            game.Blocked=false;game.Info.Type="Game";game.Info.Id=game.AppId;game.Info.Tags.Add(2);game.Info.OfflineEvidence=true;
            var legacy=Hardware.Classify("NVIDIA GeForce RTX 3080");
            foreach(var gpu in new[]{legacy,Hardware.Classify("NVIDIA GeForce RTX 5060"),Hardware.Classify("AMD Radeon RX 7800 XT"),
                Hardware.Classify(),Hardware.Classify(legacy.Name,"Intel UHD Graphics")}){
                Hardware.Current=gpu;
                game.Current=-2;
                Check(GamePlay.Route(game)==null&&Deck.HealthMatch(game,13)&&Deck.Badge(game)=="Restore trial","interrupted benchmark requires restore");
                game.Current=0;Check(Deck.HealthMatch(game,13)&&Deck.Badge(game)=="Review mod","invalid managed SM86");
                game.Current=2;game.CanChange=true;
                Check((GamePlay.Route(game)!=null)==gpu.Legacy,"SM86 after GPU change");
                game.Current=0;game.CanChange=game.ListedManaged=false;game.HasEncore=true;
                Check((GamePlay.Route(game)!=null)==gpu.Legacy&&Deck.UsableEncore(game)==gpu.Legacy,"Encore after GPU change");
                Check(gpu.Legacy||Deck.Badge(game)=="Review mod","explain missing Play action");
                game.HasEncore=false;Check(GamePlay.Route(game)!=null,"unmodified game unaffected");
                game.ListedManaged=true;
            }
            Hardware.Current=legacy;
            game.ListedManaged=false;game.Deferred=true;Check(GamePlay.Route(game)==null,"deferred");
            game.Deferred=false;game.Ambiguous=true;Check(GamePlay.Route(game)==null,"ambiguous");
            game.Ambiguous=false;game.Info.Type="Tool";Check(GamePlay.Route(game)==null,"tool");
            game.Info.Type="Demo";
            DiscoveryTests.Manifest(file,"2","6");
            try{GamePlay.Verify(game);throw new Exception("Incomplete Steam update accepted");}catch(IOException){}
            foreach(string bad in new[]{"0","002","4294967296","123\n","１２３","123/0","123?x","1:2"}){
                game.AppId=install.Id=bad;Check(GamePlay.Route(game)==null,"invalid Steam ID");
            }
            var entry=new LauncherEntry{Store="Ubisoft",Id="565",Name="Example",Root=root};
            Action discover=delegate{
                game.Install=OtherStores.Map(entry);game.AppId=game.Install.Id;game.Info.Id=game.AppId;
            };
            discover();
            Check(GamePlay.Route(game)=="uplay://launch/565/0","native Ubisoft ID");
            entry.Id="565/1";discover();Check(GamePlay.Route(game)==null,"extra Ubisoft argument");
            entry.Store="Epic";entry.Id="Example_01";
            Check(GamePlay.Route(game)==null&&StoreDiscovery.Changed(game),"Ubisoft record cannot turn into Epic without rediscovery");
            discover();
            Check(GamePlay.Route(game)=="com.epicgames.launcher://apps/Example_01?action=launch&silent=true","Epic artifact");
            var folder=Directory.CreateDirectory(Path.Combine(home,"Manifests")).FullName;
            var manifest=Path.Combine(folder,"sample.item");
            entry.Build="1";
            string json="{\"AppName\":\"Example_01\",\"InstallLocation\":\""+root.Replace('\\','/')+"\",\"AppVersionString\":\"1\",\"bIsIncompleteInstall\":false}";
            File.WriteAllText(manifest,json);
            Check(LauncherIndex.Index.EpicCurrent(entry,folder),"current Epic installation");
            File.WriteAllText(manifest,json.Replace("false","true"));
            Check(!LauncherIndex.Index.EpicCurrent(entry,folder),"partial Epic installation");
            foreach(string bad in new[]{null,"../escape","app%3Avalue","app&arg","app?arg","app arg","app\n","app#arg"}){
                entry.Id=bad;discover();Check(GamePlay.Route(game)==null,"invalid Epic ID");
            }
            entry.Store="Local";entry.Id="123";
            discover();
            Check(GamePlay.Route(game)==null,"synthetic ID cannot cross stores");
            Check(LaunchPadApps.Picker(game)==null,"no arbitrary picker");
            game.Info.Id=game.AppId;
            entry.Store="GOG";
            discover();
            Check(LaunchPadApps.Picker(game)=="GOG Galaxy","GOG game opens store picker");
            entry.Store="RecompLauncher";
            discover();
            Check(LaunchPadApps.Picker(game)=="RecompLauncher","RecompLauncher game opens picker");
            game.HasEncore=true;
            Check(LaunchPadApps.Picker(game)==null,"no picker for a modified game");
            game.HasEncore=false;entry.Store="Epic";
            discover();
            Check(LaunchPadApps.Picker(game)==null&&GamePlay.Route(game)!=null,"prefer direct play");
            entry.Id=null;
            discover();
            Check(LaunchPadApps.Picker(game)=="Epic Games","Epic without ID opens picker");
            game.Incomplete=true;Check(LaunchPadApps.Picker(game)==null,"skip incomplete record");
            Check(Deck.SearchMatches("Open Switch Home Menu","open switch")&&Deck.SearchMatches("Open RecompLauncher","open recomp"),"find app actions");
            Console.WriteLine("PASS launcher pickers, direct Play precedence and keyboard search");
            Console.WriteLine("PASS Steam, Epic and Ubisoft Play requests and changed-install guards");
        }finally{Hardware.Current=before;RuntimeSet.Home=oldHome;Directory.Delete(home,true);}
    }
}
