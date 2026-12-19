using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

// One mutually exclusive outcome per game. Never use a presentation result
// as permission to edit, launch, or attribute timing to a saved request.
enum SetupGroup { Review, Play, Configured, Other }

sealed class SetupResult {
    internal readonly Game Game;
    internal readonly SetupGroup Group;
    internal readonly string Title,Detail;
    internal readonly bool CanPlay;
    SetupResult(Game game,SetupGroup group,string title,string detail){
        Game=game;Group=group;Title=title;Detail=detail;
        CanPlay=(group==SetupGroup.Play||group==SetupGroup.Configured)&&GamePlay.Route(game)!=null;
    }
    internal static bool Include(Game g){
        return g!=null&&g.AppId!="993090"&&g.AppId!="228980";
    }
    internal static SetupResult Describe(Game g,Hardware gpu,WatchNotice notice,bool unreadable=false){
        const SetupGroup review=SetupGroup.Review,play=SetupGroup.Play,ok=SetupGroup.Configured,other=SetupGroup.Other;
        if(notice==WatchNotice.BuildChanged)return new SetupResult(g,review,"Game updated",notice.Detail);
        if(g.Deferred)return new SetupResult(g,other,"Cached entry","Include the game’s drive in Settings to check this installation.");
        if(g.ReviewLaunch||g.Ambiguous||g.Incomplete||g.RecompCrash||g.RecompListing)
            return new SetupResult(g,review,"Check installation",gpu.ReviewMod(g)?gpu.Guide(g):
                g.RecompCrash?"The last launch failed. Check the launcher report.":"Review the installation and renderer in Game setup.");
        if(unreadable||notice==WatchNotice.Unreadable)
            return new SetupResult(g,review,"Check settings","Close the game and check its files again. The current choice could not be verified.");
        if(notice==WatchNotice.SettingsChanged)return new SetupResult(g,review,"Settings changed","Open Game setup to refresh the saved preference.");
        if(g.FGState==FgSetting.Conflict)
            return new SetupResult(g,review,"Conflicting settings",g.Preference!=null&&g.Preference.State==g.FGState?g.Preference.Text:"Review the existing generators before switching.");
        if(g.ReviewScaling)return new SetupResult(g,review,"Check LSFG",g.Scaling.Issue);
        if(g.BrowseOnly)return new SetupResult(g,other,"Library only","Include the game’s launcher in Game watch to check this installation.");
        if(gpu.Uncertain)return new SetupResult(g,review,"Check graphics adapter",gpu.Guide(g));
        bool restricted=g.Blocked||g.Info.Protected||g.Info.Multiplayer||g.Info.NeedsNetwork;
        bool saved=!restricted&&g.FGState==FgSetting.Saved;
        bool external=g.External!=""||g.Scaling!=null;
        if(external&&(saved||g.HasEncore||g.OtherGenerator||g.ListedManaged||g.Recomp&&g.RecompMode=="native"))
            return new SetupResult(g,review,"Two generation paths","Check the in-game generator and Auto Scale rule. Keep only one active.");
        if(g.Scaling!=null&&gpu.AvoidExternal(g))
            return new SetupResult(g,review,"Check in-game FG","DLSS FG files found. FrameDeck won’t start LSFG for this game. A saved rule can still activate if Lossless Scaling is open.");
        if(g.Scaling!=null&&g.Scaling.NeedsProof)
            return new SetupResult(g,play,"Find renderer","Play through your launcher so FrameDeck can identify the game window.");
        if(g.Scaling!=null&&g.Scaling.Matched){
            return new SetupResult(g,ok,"LSFG"+(g.Scaling.Target>0?"  ·  "+g.Scaling.Target+" target":""),
                (g.Scaling.Shared?"Shared profile. ":"External profile. ")+(restricted?"Check publisher rules before use.":"Use borderless or windowed mode. Check capture in play."));
        }
        if(external)return new SetupResult(g,review,"Unverified LSFG rule","Check the executable and profile in Lossless Scaling.");
        if(restricted)return new SetupResult(g,other,"Online or protected","Use in-game controls or a permitted external profile. No automatic mod installation.");
        if(g.Recomp&&g.RecompMode=="native")return new SetupResult(g,ok,"Built-in FG","The game has its own generator selected. Keep external scaling off.");
        if(g.Preference!=null&&g.Preference.ReaderIssue!="")return new SetupResult(g,review,"Override unavailable",g.Preference.ReaderIssue);
        if(saved){
            if(!GameFrameSettings.RouteAvailable(g,gpu))
                return new SetupResult(g,review,"Check DLSS FG support","A saved switch was found. This hardware or plugin setup still needs review.");
            return new SetupResult(g,ok,g.HasEncore?"Encore  ·  FG saved":"Native FG saved",
                g.HasEncore?"Use Session report after play to check observed frames.":"Confirm generation in the game’s overlay.");
        }
        if(g.FGEditsPaused||g.FGState==FgSetting.Preserved)
            return new SetupResult(g,other,"Choice preserved","Automatic preference edits are on hold. Review your choice in Game setup.");
        if(notice!=null)return new SetupResult(g,other,"Game watch",notice.Detail);
        if(GameFrameSettings.RouteAvailable(g,gpu)){
            if(g.FGState==FgSetting.WaitingFile)return new SetupResult(g,play,"First launch needed","Play once and exit normally so the game can create its graphics settings.");
            if(g.FGState==FgSetting.Ready)return new SetupResult(g,review,"DLSS FG available","A supported switch is off. Check automatic setup and your saved choice.");
            if(g.FGState==FgSetting.Unsupported)return new SetupResult(g,other,"No verified switch","Use the in-game graphics menu. FrameDeck checks for supported settings after exit.");
        }
        if(g.HasEncore||g.ListedManaged||g.OtherGenerator)return new SetupResult(g,review,"Check generator","Generator files were found. Confirm the in-game setting before enabling another.");
        if(gpu.Native&&g.FoundFG)return new SetupResult(g,review,"Check native DLSS FG","Check the in-game option first. Native DLSS FG is preferred on this adapter.");
        if(gpu.Legacy&&g.Info.Eligible&&(g.EncoreReady||g.Upgrade!=null))return new SetupResult(g,review,"Review Encore","Open Game setup for plugin compatibility, backups and available actions.");
        return new SetupResult(g,other,"No verified profile",gpu.Guide(g));
    }
}

// Read-only verification uses the same identity and stable double read as
// the session report. No log parsing, game writes, installs or process launch.
sealed class PreferenceAudit {
    internal readonly Game Game;
    readonly string installation,key;
    readonly GameFrameSettings.Preference prior;
    internal GameFrameSettings.Preference Result;
    internal bool Failed;
    readonly InstallWatch monitor;
    readonly WatchNotice notice;
    readonly long revision;
    internal PreferenceAudit(Game g,InstallWatch watch){
        Game=g;installation=g.CheckedFiles;key=g.Install.Key;prior=g.Preference;
        monitor=watch;
        if(watch!=null)notice=watch.Notice(key,out revision);
    }
    internal bool Apply(InstallWatch watch){
        if(Failed||Result==null||watch!=monitor||!Current()||
            watch!=null&&watch.Notice(key)==WatchNotice.BuildChanged)return false;
        if(!Result.Same(prior))Game.ShowPreference(Result);
        if(watch!=null)watch.ReadBack(key,revision,notice);
        return true;
    }
    internal static bool Eligible(Game g){
        return g.CheckedFiles!=null&&PostPlay.Eligible(g)&&GameFrameSettings.Known(g);
    }
    internal bool Current(){
        return Eligible(Game)&&Game.CheckedFiles==installation&&Game.Install.Key==key&&Game.Preference==prior;
    }
    internal void Read(CancellationToken token){
        token.ThrowIfCancellationRequested();
        try{
            if(!Current()){Failed=true;return;}
            Result=PostPlay.Read(Game,false,false,true,token).Setting;
            Failed=Result==null;
        }catch(OperationCanceledException){throw;}
        catch(Exception ex){if(Game.DiskFault(ex))throw;Failed=true;}
    }
}

partial class Deck {
    const int HealthPage=3;
    const int HealthBatch=12;
    int healthGroup=-1,healthOffset;
    string healthQuery="";
    CancellationTokenSource auditToken;
    readonly HashSet<Game> failedChecks=new HashSet<Game>();
    Action redrawHealth,refreshHealthRows,refreshAfterAudit;
    void StopAudit(){
        if(auditToken!=null)auditToken.Cancel();
        auditToken=null;
        redrawHealth=refreshHealthRows=refreshAfterAudit=null;
        failedChecks.Clear();
    }
    void StartAudit(TextBlock progress,Button check){
        if(page!=HealthPage||busy||diskStopped||checkingLaunch||auditToken!=null)return;
        if(WatchPlaying){progress.Text="Close the game to check saved preferences.";return;}
        var inventory=games;
        var work=inventory.Where(PreferenceAudit.Eligible).Select(g=>new PreferenceAudit(g,steamWatch)).ToArray();
        if(work.Length==0){progress.Text="No verified DLSS settings to check in this library.";return;}
        var source=auditToken=new CancellationTokenSource();
        var token=source.Token;
        source.CancelAfter(45000);
        var dispatcher=view.Dispatcher;
        check.IsEnabled=false;
        progress.Text="Checking saved preferences for "+work.Length+" games…";
        ThreadPool.QueueUserWorkItem(delegate{
            string issue=null;bool stopped=false;
            try{
                if(InstallWatch.ActiveGame(inventory))issue="Close the game to check saved preferences.";
                else foreach(var item in work)item.Read(token);
            }catch(OperationCanceledException){issue="Check stopped. Try again when the library is idle.";}
            catch(Exception ex){stopped=Game.DiskFault(ex);issue="Couldn’t finish the library check.";}
            if(dispatcher.HasShutdownStarted){source.Dispose();return;}
            dispatcher.BeginInvoke(new Action(delegate{
                bool cancelled=token.IsCancellationRequested;
                bool current=auditToken==source;
                if(current)auditToken=null;
                source.Dispose();
                if(IsDisposed||Disposing)return;
                if(stopped){HaltMonitoring();return;}
                if(!current)return;
                check.IsEnabled=true;
                if(page!=HealthPage||busy||diskStopped||inventory!=games||cancelled||WatchPlaying||!Visible||
                   WindowState==System.Windows.Forms.FormWindowState.Minimized){
                    progress.Text="Library check paused. Check again when the library is idle.";return;
                }
                if(issue!=null){progress.Text=issue;return;}
                failedChecks.Clear();
                int applied=0;
                foreach(var item in work){
                    if(!item.Apply(steamWatch)){failedChecks.Add(item.Game);continue;}
                    applied++;
                }
                progress.Text=applied+" of "+work.Length+" settings checked   ·   "+DateTime.Now.ToString("t")+
                    (failedChecks.Count>0?"   ·   "+failedChecks.Count+" need review":"");
                if(refreshAfterAudit!=null)refreshAfterAudit();
            }));
        });
    }
    void LibraryHealth(){
        StopAudit();
        globalBody.Children.Clear();
        var progress=Txt("Saved choices and profile matches. Confirm generated frames during play.",13,Muted);
        Button check=null;
        check=Btn("Check DLSS settings","\uE72C",()=>StartAudit(progress,check),true,false,"Read verified DLSS settings across the library without applying changes");
        Put(globalBody,Pair(CopyBlock("LIBRARY   /   "+Hardware.Current.Name,""),check));
        Put(globalBody,Txt("Setup health",30,White,true));Gap(globalBody,5);Put(globalBody,progress);Gap(globalBody,20);
        if(busy||diskStopped||!inventoryLoaded){
            check.IsEnabled=false;
            progress.Text=diskStopped?"Disk error. Review your drives before continuing.":busy?"Loading the library…":"Choose your libraries in Settings.";
            return;
        }
        var filters=Stack(true);Put(globalBody,filters);Gap(globalBody,14);
        string[] names={"All","Review","Play once","Configured","Other"};
        var tabs=new List<Button>();
        var input=new TextBox{Text=healthQuery,Background=Dark,Foreground=White,CaretBrush=White,BorderBrush=LineColor,Padding=new Thickness(12,7,12,7),FontSize=14,MaxLength=100};
        AutomationProperties.SetName(input,"Filter by game, launcher or setup status");
        var field=new Grid();Put(field,input);
        var placeholder=Put(field,Txt("Search games, launchers and settings",14,Subtle));
        placeholder.Margin=new Thickness(14,0,0,0);placeholder.IsHitTestVisible=false;
        ShowPart(placeholder,input.Text=="");
        var searchRow=Stack(true);
        Put(searchRow,Btn("Clear",null,()=>{input.Clear();input.Focus();},false,true));
        Put(searchRow,Btn("Game watch","\uE713",()=>OpenSettings(0),false,true));
        Put(globalBody,Pair(field,searchRow));Gap(globalBody,12);
        var rows=Put(globalBody,Stack());
        var pager=Stack(true);
        var range=Txt("",13,Muted);Put(globalBody,Pair(range,pager));
        Action reset=delegate{healthOffset=0;Get<ScrollViewer>("globalPage").ScrollToTop();redrawHealth();};
        for(int i=0;i<names.Length;i++){
            int select=i-1;
            var b=Btn("",null,()=>{healthGroup=select;reset();});
            b.Padding=new Thickness(13,8,13,8);b.Margin=new Thickness(0,0,8,0);tabs.Add(Put(filters,b));
        }
        var previous=Put(pager,Btn("Previous",null,()=>{healthOffset-=HealthBatch;Get<ScrollViewer>("globalPage").ScrollToTop();redrawHealth();}));
        var next=Put(pager,Btn("Next",null,()=>{healthOffset+=HealthBatch;Get<ScrollViewer>("globalPage").ScrollToTop();redrawHealth();}));
        next.Margin=new Thickness(8,0,0,0);
        var seen=new Dictionary<Game,Tuple<ScalingLink,WatchNotice,GameFrameSettings.Preference,bool,string>>();
        List<Tuple<SetupResult,SearchKey>> snapshot=null;
        refreshHealthRows=delegate{
            if(rows.IsKeyboardFocusWithin||rows.IsMouseOver||busy||diskStopped)return;
            if(seen.Count!=games.Count){snapshot=null;redrawHealth();return;}
            foreach(var g in games){
                Tuple<ScalingLink,WatchNotice,GameFrameSettings.Preference,bool,string> last;
                if(seen.TryGetValue(g,out last)&&last.Item1==g.Scaling&&last.Item3==g.Preference&&last.Item4==g.RecompCrash&&
                   last.Item2==(steamWatch==null||last.Item5==null?null:steamWatch.Notice(last.Item5)))continue;
                snapshot=null;redrawHealth();break;
            }
        };
        redrawHealth=delegate{
            if(page!=HealthPage||diskStopped||busy)return;
            if(snapshot==null){
                seen.Clear();
                foreach(var g in games){
                    string id=g.Install==null?null:g.Install.Key;
                    var note=steamWatch==null||id==null?null:steamWatch.Notice(id);
                    seen[g]=Tuple.Create(g.Scaling,note,g.Preference,g.RecompCrash,id);
                }
                snapshot=games.Where(SetupResult.Include).Select(g=>SetupResult.Describe(g,Hardware.Current,seen[g].Item2,failedChecks.Contains(g)))
                    .OrderBy(x=>x.Group).ThenBy(x=>x.Game.Name,StringComparer.CurrentCultureIgnoreCase)
                    .Select(x=>Tuple.Create(x,new SearchKey(x.Game.Name+" "+x.Game.Platform+" "+x.Title+" "+x.Detail))).ToList();
            }
            var terms=new Terms(input.Text);
            var results=snapshot.Where(x=>terms.Raw.Length==0||x.Item2.Matches(terms)).Select(x=>x.Item1).ToList();
            for(int i=0;i<tabs.Count;i++){
                int number=i==0?results.Count:results.Count(x=>(int)x.Group==i-1);
                bool selected=healthGroup==i-1;
                string label=names[i]+"    "+number;
                var tab=tabs[i];tab.Content=label;tab.Foreground=selected?Dark:White;tab.Background=selected?Purple:Surface;
                AutomationProperties.SetName(tab,label);AutomationProperties.SetItemStatus(tab,selected?"Selected":"");
            }
            if(healthGroup!=-1)results.RemoveAll(x=>(int)x.Group!=healthGroup);
            healthOffset=Math.Max(0,Math.Min(healthOffset,(results.Count-1)/HealthBatch*HealthBatch));
            rows.Children.Clear();
            foreach(var item in results.Skip(healthOffset).Take(HealthBatch))HealthRow(rows,item);
            if(results.Count==0){
                Put(rows,Box(CopyBlock("No matches",input.Text!=""?"Clear the search or choose another group.":"Choose another group to see more games.")));
                Gap(rows);
            }
            previous.IsEnabled=healthOffset>0;next.IsEnabled=healthOffset+HealthBatch<results.Count;
            range.Text=results.Count==0?"0 games":(healthOffset+1)+"–"+Math.Min(results.Count,healthOffset+HealthBatch)+" of "+results.Count+" games";
        };
        refreshAfterAudit=delegate{snapshot=null;redrawHealth();};
        input.TextChanged+=delegate{healthQuery=input.Text;ShowPart(placeholder,input.Text=="");reset();};
        redrawHealth();
    }
    void HealthRow(StackPanel rows,SetupResult item){
        var g=item.Game;
        var action=Stack(true);
        if(item.CanPlay){
            var play=Put(action,Btn("Play","\uE768",()=>{ShowGame(g,0);ActivateGame(g);},false,true));
            AutomationProperties.SetName(play,"Play "+g.Name);
        }
        var open=Put(action,Btn("Setup","\uE76C",()=>ShowGame(g,SetupTab)));
        AutomationProperties.SetName(open,"Game setup for "+g.Name);
        var text=Stack();text.Margin=new Thickness(12,0,14,0);
        var accent=item.Group==SetupGroup.Review?Amber:item.Group==SetupGroup.Configured?Green:item.Group==SetupGroup.Play?Purple:Subtle;
        var heading=Txt(g.Name,15,White,true);heading.TextWrapping=TextWrapping.NoWrap;heading.TextTrimming=TextTrimming.CharacterEllipsis;
        heading.ToolTip=g.Name;
        Put(text,heading);Gap(text,4);
        Put(text,Txt(g.Platform+"    /    "+item.Title,13,accent,true));Gap(text,4);
        Put(text,Txt(item.Detail,13,Muted));
        var cover=new Border{Width=49,Height=66,CornerRadius=new CornerRadius(6),Background=g.TileBrush,ClipToBounds=true};
        var picture=new Image{Stretch=Stretch.UniformToFill,Width=49,Height=66,DataContext=g};
        picture.SetBinding(Image.SourceProperty,"Artwork");cover.Child=picture;
        var line=new DockPanel();Put(line,cover);Put(line,Pair(text,action));
        Put(rows,Box(line,14));Gap(rows,8);
    }
}
