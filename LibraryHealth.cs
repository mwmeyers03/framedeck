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

// Presentation copy can change without changing which actions qualify.
enum SetupFinding { None, Stale, Pending, Unreadable, Conflict, CheckInGame, SwitchOff, ProfileDeferred, Unverified, StoreChanged, StoreConflict, AutomaticHold,RecoveryHeld }

sealed class SetupResult {
    internal readonly SetupFinding Finding;
    internal readonly Game Game;
    internal readonly SetupGroup Group;
    internal readonly string Title,Detail;
    internal readonly string PlayRoute;
    internal bool CanPlay {get{return PlayRoute!=null;}}
    internal readonly EnhancementSignal Optical;
    internal bool ProfileOnly {get{return Optical==EnhancementSignal.ProfileOnly;}}
    internal readonly string ProfileCheck;
    static string OpticalCheck(Game g){
      if(g.Blocked||g.Info.Protected||g.Info.Multiplayer||g.Info.NeedsNetwork)
        return "Check publisher rules before using external scaling.";
      if(g.UnresolvedLoader)
        return "Check the loader for another generator before using LSFG.";
      if(g.Scaling!=null&&g.Scaling.ExternalOnly)
        return "External rule only. Verify the game executable in Lossless Scaling.";
      return "Manual check needed. Confirm the renderer and Auto Scale rule in Lossless Scaling.";
    }
    SetupResult(Game game,SetupGroup group,string title,string detail,SetupFinding finding=SetupFinding.None,EnhancementSignal optical=EnhancementSignal.Unknown){
      Optical=optical;
      if(ProfileOnly)ProfileCheck=OpticalCheck(game);
        Finding=finding;Game=game;Group=group;Title=title;Detail=detail;
        if(group==SetupGroup.Play||group==SetupGroup.Configured)PlayRoute=GamePlay.Route(game);
    }
    internal static bool Include(Game g){
        return g!=null&&g.AppId!="993090"&&g.AppId!="228980";
    }
    internal static SetupResult Describe(Game g,Hardware gpu,WatchNotice notice,bool unreadable=false){
        const SetupGroup review=SetupGroup.Review,play=SetupGroup.Play,ok=SetupGroup.Configured,other=SetupGroup.Other;
        if(g.StoreConflict||notice==WatchNotice.StoreConflict)
            return new SetupResult(g,review,g.StoreConflict?g.Launcher.ConflictTitle:"Conflicting registrations",g.StoreConflict?g.Launcher.ConflictDetail:notice.Detail,SetupFinding.StoreConflict);
        if(notice==WatchNotice.BuildChanged)return new SetupResult(g,review,"Game updated",notice.Detail,SetupFinding.Stale);
        if(g.RecompListing&&g.Deferred)return new SetupResult(g,other,"Shared location",
            "The launcher lists this title in a shared or unmanaged location. Open it in the launcher. Automatic changes stay off.");
        if(g.Deferred)return new SetupResult(g,other,"Cached entry","Include the game’s drive in Settings to check this installation.");
        if(StoreDiscovery.Changed(g))return new SetupResult(g,review,"Store registration changed",
            "The current store record differs from the one scanned. Press F5 to rescan before launching.",SetupFinding.StoreChanged);
        if(g.Gap!=null&&!g.Ambiguous)
            return new SetupResult(g,review,g.Gap.Title,g.Gap.Detail);
        if(g.ReviewLaunch||g.Ambiguous||g.Incomplete||g.RecompCrash||g.RecompListing)
            return new SetupResult(g,review,"Check installation",gpu.ReviewMod(g)?gpu.Guide(g):
                g.RecompCrash?"The last launch failed. Check the launcher report.":"Review the installation and renderer in Game setup.");
        if(unreadable||notice==WatchNotice.Unreadable)
            return new SetupResult(g,review,"Check settings","Close the game and check its files again. The current choice could not be verified.",SetupFinding.Unreadable);
        if(notice==WatchNotice.SettingsChanged)return new SetupResult(g,review,"Refreshing settings",notice.Detail,SetupFinding.Pending);
        if(notice==WatchNotice.Repair)return new SetupResult(g,review,"Auto repair queued",notice.Detail,SetupFinding.Pending);
        if(g.FGState==FgSetting.Conflict)
            return new SetupResult(g,review,"Conflicting settings",g.Preference!=null&&g.Preference.State==g.FGState?g.Preference.Text:"Review the existing generators before switching.",SetupFinding.Conflict);
        if(EnhancementEvidence.Overlapping(g)&&!g.BrowseOnly&&!g.Info.DuplicateRecord)
            return new SetupResult(g,review,EnhancementEvidence.Overlap,EnhancementEvidence.ConflictDetail(g),SetupFinding.Conflict);
        if(g.RuleChanged)return new SetupResult(g,review,"Recheck LSFG rule","The saved filter or executable changed or couldn’t be read. Check the path and target in Lossless Scaling, then check LSFG again.");
        if(g.Scaling!=null&&g.Scaling.AutomaticRisk)
            return new SetupResult(g,review,"Review Auto Scale",EnhancementEvidence.LaunchHold(g));
        if(g.ReviewScaling)return new SetupResult(g,review,"Check LSFG",g.Scaling.Issue);
        if(g.SetupBlocked==Game.SetupBlock.Recovery)
            return new SetupResult(g,review,"Check interrupted switch",
                "The previous LSFG rule could not be safely restored. Check Game setup and the scaling profile.",SetupFinding.RecoveryHeld);
        if(g.BrowseOnly)return new SetupResult(g,other,"Library only","Include the game’s launcher in Game watch to check this installation.");
        if(gpu.Uncertain)return new SetupResult(g,review,"Check graphics adapter",gpu.Guide(g));
        bool restricted=g.Blocked||g.Info.Protected||g.Info.Multiplayer||g.Info.NeedsNetwork;
        bool saved=!restricted&&g.FGState==FgSetting.Saved;
        bool external=g.External!=""||g.Scaling!=null;
        var paths=new EnhancementEvidence(g,gpu);
        if(paths.Unavailable)
            return new SetupResult(g,review,EnhancementEvidence.UnavailableTitle,EnhancementEvidence.UnavailableDetail,SetupFinding.Unreadable);
        if(g.Scaling!=null&&gpu.AvoidExternal(g))
            return new SetupResult(g,review,"Check in-game FG","DLSS FG files found. FrameDeck won’t start LSFG for this game. A saved rule can still activate if Lossless Scaling is open.",SetupFinding.CheckInGame);
        if(g.Scaling!=null&&g.Scaling.NeedsProof)
            return new SetupResult(g,play,"Find renderer","Play through your launcher so FrameDeck can identify the game window.");
        if(paths.Matched)
            return new SetupResult(g,ok,(paths.Optical==EnhancementSignal.ProfileOnly?"LSFG profile only":"LSFG")+(g.Scaling.Target>0?"  ·  "+g.Scaling.Target+" target":""),
          (g.Scaling.Shared?"Shared":"Individual")+" optical-flow profile. "+
          (paths.Optical==EnhancementSignal.ProfileOnly?OpticalCheck(g):
          restricted?"Check publisher rules before use.":"Capture unknown. Check the overlay in motion."),optical:paths.Optical);
        if(external)return new SetupResult(g,review,"Unverified LSFG rule","Check the executable and profile in Lossless Scaling.");
        if(restricted)return new SetupResult(g,other,"Online or protected","Use in-game controls or a permitted external profile. No automatic mod installation.");
        if(g.Recomp&&g.RecompMode=="native")return new SetupResult(g,ok,"Built-in FG","The game has its own generator selected. Keep external scaling off.");
        if(GraphicsSwitch.CheckInGame(g))return new SetupResult(g,review,"Check FG in game",GraphicsSwitch.RebirthGuide,SetupFinding.CheckInGame);
        if(g.Preference!=null&&g.Preference.ReaderIssue!="")return new SetupResult(g,review,"Override unavailable",g.Preference.ReaderIssue);
        if(saved){
            if(!GameFrameSettings.RouteAvailable(g,gpu)||!g.HasEncore&&paths.Native!=EnhancementSignal.Saved)
                return new SetupResult(g,review,"Check DLSS FG support","A saved switch was found. This hardware or plugin setup still needs review.");
            return new SetupResult(g,ok,g.HasEncore?"Encore  ·  FG saved":"Native DLSS FG saved",
                g.HasEncore?"Use Session report after play to check observed frames.":"Saved in game. Keep external FG off and check output in motion.");
        }
        if(g.FGEditsPaused||g.FGState==FgSetting.Preserved)
            return new SetupResult(g,other,"Choice preserved","Automatic preference edits are on hold. Review your choice in Game setup.");
        if((notice==WatchNotice.HelperOpen||notice==null&&g.ProfileDeferred)&&g.ManualStatus==""&&!g.TuningPaused&&
            !g.HasEncore&&!g.ListedManaged&&!g.OtherGenerator)
            return new SetupResult(g,other,"Profile edit deferred","Lossless Scaling was open or starting at the last check. The profile was left unchanged.",SetupFinding.ProfileDeferred);
        if(notice!=null)return new SetupResult(g,other,"Game watch",notice.Detail);
        if(g.AutomaticSetupStopped&&g.ManualStatus==""&&!g.TuningPaused&&!g.HasEncore&&!g.ListedManaged&&!g.OtherGenerator){
            if(g.SetupBlocked==Game.SetupBlock.LargeFile)
                return new SetupResult(g,review,"Review game setup",
                    "The game EXE exceeds the 128 MiB automatic verification limit.",SetupFinding.AutomaticHold);
            if(g.SetupBlocked==Game.SetupBlock.Changed)
                return new SetupResult(g,review,"Game executable changed",
                    "The executable no longer matched the automatic setup check.",SetupFinding.AutomaticHold);
        }
        if(GameFrameSettings.RouteAvailable(g,gpu)){
            if(g.HasEncore&&g.FGState==FgSetting.WaitingFile)
                return new SetupResult(g,play,"Settings file missing","No supported graphics file found. Check DLSS Frame Generation in the game, save the graphics settings and exit normally.");
            if(g.FGState==FgSetting.WaitingFile)return new SetupResult(g,play,"First launch needed","Play once and exit normally so the game can create its graphics settings.");
            if(g.FGState==FgSetting.Ready)return new SetupResult(g,review,"DLSS FG available","A supported switch is off. Check automatic setup and your saved choice.",SetupFinding.SwitchOff);
            if(g.FGState==FgSetting.Unsupported)return new SetupResult(g,other,"No verified switch","Use the in-game graphics menu. FrameDeck checks for supported settings after exit.");
        }
        if(g.HasEncore||g.ListedManaged||g.OtherGenerator)return new SetupResult(g,review,"Check generator","Generator files were found. Confirm the in-game setting before enabling another.",SetupFinding.CheckInGame);
        if(gpu.Native&&g.FoundFG)return new SetupResult(g,review,"Check in-game support","DLSS FG files alone cannot confirm support. Prefer native NVIDIA DLSS FG if offered in Graphics. Keep external FG off while checking.",SetupFinding.CheckInGame);
        if(gpu.Legacy&&g.Info.Eligible&&(g.EncoreReady||g.Upgrade!=null))return new SetupResult(g,review,"Review Encore","Open Game setup for plugin compatibility, backups and available actions.");
        return new SetupResult(g,other,"No verified profile",gpu.Guide(g),SetupFinding.Unverified);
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
    internal bool Apply(InstallWatch watch,Action<Game> changed=null){
        if(Failed||Result==null||watch!=monitor||!Current()||
            watch!=null&&WatchNotice.Invalidates(watch.Notice(key)))return false;
        if(!Result.SameSnapshot(prior)){
            Game.ShowPreference(Result);
            if(changed!=null)changed(Game);
        }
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
    // A queue notice is independent of setup. A configured profile can still
    // be waiting for a retry, and a queued repair is not a verified outcome.
    sealed class HealthEntry {
        internal readonly PlayRow Row;
        internal readonly SetupResult Setup;
        internal readonly WatchResult Last;
        SearchKey search;
        internal readonly string Queue,Picker,File,Installation;
        readonly Hardware gpu;
        readonly InstallWatch watch;
        readonly bool failed,later;
        internal bool Pending {get{return Queue!="";}}
        WatchResult LastCheck(Game g){
            return watch!=null&&!g.Deferred&&!g.Incomplete&&!g.Ambiguous&&g.Install!=null&&
                g.AppId==g.Install.Id&&String.Equals(g.Root,g.Install.Root,StringComparison.OrdinalIgnoreCase)&&
                !WatchNotice.Invalidates(Row.Notice)?watch.Result(Row.Build):null;
        }
        internal bool CanOpen {get{return Picker!=null&&!String.IsNullOrEmpty(File);}}
        internal static string QueueText(WatchNotice note,bool later){
            if(note==null||note==WatchNotice.Unreadable||WatchNotice.Invalidates(note))return "";
            if(note==WatchNotice.Repair)return "Auto repair queued";
            if(note==WatchNotice.SettingsChanged)return "Refreshing settings";
            if(note==WatchNotice.HelperOpen)return "Profile edit deferred";
            if(note==WatchNotice.Closing)return "Waiting for exit";
            if(note==WatchNotice.Queued)return "Check queued";
            // Early retries have no deadline until repeated failures trigger backoff.
            return later?"Retry after "+note.Until.ToLocalTime().ToString("g"):"Retry pending";
        }
        internal HealthEntry(Deck deck,Game g,DateTime now,string installation=null){
            Installation=installation;
            watch=deck.steamWatch;gpu=Hardware.Current;failed=deck.failedChecks.Contains(g);
            Row=new PlayRow(deck,g,watch);
            Last=LastCheck(g);
            var note=Row.Notice;
            later=note!=null&&note.Until>now;
            Queue=QueueText(note,later);
            Setup=SetupResult.Describe(g,gpu,note,failed);
            if(!Setup.CanPlay&&(Setup.Group==SetupGroup.Play||Setup.Group==SetupGroup.Configured)){
                Picker=LaunchPadApps.Picker(g);
                if(Picker!=null)deck.launcherApps.TryGetValue(Picker,out File);
            }
        }
        internal bool Matches(Terms terms){
            if(terms.Raw.Length==0)return true;
            if(search==null){
                var g=Setup.Game;
                search=new SearchKey(g.Name+Installation+" "+g.Platform+" "+g.ManualStatus+(EncoreInstalled(g)?" Encore installed ":" ")+coverageNames[(int)RouteFor(Setup)]+" "+Setup.Title+" "+Setup.Detail+" "+Queue+" "+
                    (Pending?Row.Notice.Detail:"")+" "+Picker+" "+(Last==null?"":(Last.FromScan?"Library scan ":"Game watch ")+Last.Detail),null,null,Installation);
            }
            return search.Matches(terms);
        }
        internal bool Current(Deck deck,DateTime now){
            var g=Setup.Game;
            var current=Hardware.Current;
            string path;
            return watch==deck.steamWatch&&gpu.SameAdapter(current)&&
                failed==deck.failedChecks.Contains(g)&&
                Row.Matches(g,watch)&&later==(Row.Notice!=null&&Row.Notice.Until>now)&&
                Last==LastCheck(g)&&
                (Picker==null||(deck.launcherApps.TryGetValue(Picker,out path)?path:null)==File);
        }
        internal bool SameInstallation(Deck deck){
            string detail;
            deck.InstallationLabels(deck.games).TryGetValue(Setup.Game,out detail);
            return detail==Installation;
        }
        internal bool Ready(Deck deck,Game game,bool direct){
            if(game!=Setup.Game||deck.page!=HealthPage||deck.busy||deck.diskStopped||deck.auditToken!=null||
               !deck.games.Contains(game)||!Current(deck,DateTime.UtcNow)||!SameInstallation(deck)||failed||
               !PlayDispatchAllowed(game,Row.Key,Row.Build,watch,direct))return false;
            var fresh=SetupResult.Describe(game,Hardware.Current,Row.Notice);
            if(fresh.Group!=Setup.Group||fresh.Title!=Setup.Title||fresh.Detail!=Setup.Detail)return false;
            return direct?Setup.CanPlay&&fresh.PlayRoute==Setup.PlayRoute:
                CanOpen&&Picker==LaunchPadApps.Picker(game);
        }
    }
    void LaunchFromHealth(HealthEntry entry){
        if(page!=HealthPage||checkingLaunch||busy||diskStopped)return;
        if(auditToken!=null){Notify("Finish checking DLSS settings before launching.");return;}
        var trace=LaunchTrace.BeginCheck();
        var g=entry.Setup.Game;
        if(!entry.Ready(this,g,entry.Setup.CanPlay)){
            Notify("Setup changed. Check the refreshed launch option.");
            if(refreshAfterAudit!=null)refreshAfterAudit();
            return;
        }
        if(LaunchHeld(entry.Row.Key,entry.Row.Build))return;
        if(entry.Setup.CanPlay)PlayGame(g,entry,null,trace);
        else OpenApp(new KeyValuePair<string,string>(entry.Picker,entry.File),g,entry,null,trace);
    }
    const int HealthPage=3;
    const int HealthBatch=12;
    const int QueueGroup=4,RecentChecks=5;
    int healthGroup=-1,healthOffset;
    string healthQuery="";
    Game healthAnchor;
    void OpenHealthGroup(int group,Game anchor=null){
        coverageFilter=Coverage.All;
        healthGroup=group;healthQuery="";healthOffset=0;
        healthAnchor=anchor;
        try{Navigate(HealthPage);}
        finally{healthAnchor=null;}
    }
    TextBox healthSearch;
    CancellationTokenSource auditToken;
    readonly HashSet<Game> failedChecks=new HashSet<Game>();
    Action redrawHealth,refreshHealthRows,refreshAfterAudit,refreshWatchState;
    void StopAudit(){
        if(auditToken!=null)auditToken.Cancel();
        auditToken=null;healthSearch=null;
        redrawHealth=refreshHealthRows=refreshAfterAudit=refreshWatchState=null;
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
                failedChecks.RemoveWhere(game=>!inventory.Contains(game));
                int applied=0;
                foreach(var item in work){
                    if(!item.Apply(steamWatch,PreferenceUpdated)){failedChecks.Add(item.Game);continue;}
                    failedChecks.Remove(item.Game);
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
        var progress=Txt(steamWatch==null?"Game watch is off. Enable it in Settings for automatic repairs.":
            "Game watch repairs eligible setups when idle. Saved settings don’t confirm generated frames.",13,Muted);
        Button check=null;
        check=Btn("Check DLSS settings","\uE72C",()=>StartAudit(progress,check),true,false,"Read verified DLSS settings across the library without applying changes");
        var identity=CopyBlock("LIBRARY   /   "+Hardware.Current.Name,"");
        Gap(identity,5);
        var pulse=Put(identity,Txt("",13,Muted,true));
        refreshWatchState=delegate{
            var now=DateTime.UtcNow;
            bool enabled=steamWatch!=null;
            string state=health.State(now,enabled,diskStopped,WatchPlaying,polling||busy);
            bool problem=enabled&&(health.Failed||health.Overdue(now));
            string detail=diskStopped||!enabled?"":problem?"   ·   Review Game watch in Settings":
                busy?"   ·   Updating setup":health.Checks>0?"   ·   Last inventory check "+health.Last.ToLocalTime().ToString("T"):"";
            string line="Game watch   ·   "+state+detail;
            if(line==pulse.Text)return;
            pulse.Text=line;pulse.Foreground=problem||diskStopped?Amber:enabled?Purple:Muted;
            AutomationProperties.SetName(pulse,line);
            pulse.ToolTip=enabled?health.Summary():line;
        };
        refreshWatchState();
        var audits=Stack(true);
        Button rules=null;
        rules=Put(audits,Btn("Check LSFG","\uE72C",()=>{
            if(auditToken!=null)return;
            CheckRules(progress,rules);
        },false,false,"Read saved scaling rules, targets and executable paths without changing files"));
        rules.Margin=new Thickness(0,0,10,0);
        Put(audits,check);
        Put(globalBody,Pair(identity,audits));
        Put(globalBody,Txt("Setup health",30,White,true));Gap(globalBody,5);Put(globalBody,progress);Gap(globalBody,20);
        if(busy||diskStopped||!inventoryLoaded){
            rules.IsEnabled=check.IsEnabled=false;
            progress.Text=diskStopped?"Disk error. Review your drives before continuing.":busy?"Loading the library…":"Choose your libraries in Settings.";
            return;
        }
        if(!homePreview)ReadApps(false);
        Action reset=null;
        var updateCoverage=CoverageBar(globalBody,route=>{
            coverageFilter=coverageFilter==route?Coverage.All:route;
            healthGroup=-1;reset();
        },true);
        var clearRoute=Put(globalBody,Btn("",null,()=>{coverageFilter=Coverage.All;reset();},false,true));
        clearRoute.HorizontalAlignment=HorizontalAlignment.Left;clearRoute.Foreground=Purple;
        Gap(globalBody,10);
        var filters=Put(globalBody,new WrapPanel());Gap(globalBody,10);
        string[] names={"All","Review","Play once","Configured","Other","Watch queue","Recent checks"};
        var hint=Put(globalBody,Txt("",13,Muted));Gap(globalBody,10);
        var tabs=new List<Button>();
        var input=new TextBox{Text=healthQuery,Background=Dark,Foreground=White,CaretBrush=White,BorderBrush=LineColor,Padding=new Thickness(12,7,12,7),FontSize=14,MaxLength=100};
        healthSearch=input;
        AutomationProperties.SetName(input,"Filter by game, launcher, setup status or retry reason");
        AutomationProperties.SetAcceleratorKey(input,"Ctrl+F");
        var field=new Grid();Put(field,input);
        var placeholder=Put(field,Txt("Search Health    ·    Ctrl+F",14,Subtle));
        placeholder.Margin=new Thickness(14,0,0,0);placeholder.IsHitTestVisible=false;
        ShowPart(placeholder,input.Text=="");
        var searchRow=Stack(true);
        var refresh=Put(searchRow,Btn("Refresh",null,()=>{if(!busy&&refreshAfterAudit!=null)refreshAfterAudit();},false,true,
            "Update visible results without starting a new scan"));
        AutomationProperties.SetName(refresh,"Refresh visible Health results");
        ShowPart(refresh,false);
        Put(searchRow,Btn("Clear",null,()=>{input.Clear();input.Focus();},false,true));
        Put(searchRow,Btn("Game watch","\uE713",()=>OpenSettings(0),false,true));
        Put(globalBody,Pair(field,searchRow));Gap(globalBody,12);
        var rows=Put(globalBody,Stack());
        var pager=Stack(true);
        var range=Txt("",13,Muted);Put(globalBody,Pair(range,pager));
        reset=delegate{healthOffset=0;Get<ScrollViewer>("globalPage").ScrollToTop();redrawHealth();};
        for(int i=0;i<names.Length;i++){
            int select=i-1;
            var b=Btn("",null,()=>{healthGroup=select;reset();});
            b.Padding=new Thickness(13,8,13,8);b.Margin=new Thickness(0,0,8,0);tabs.Add(Put(filters,b));
        }
        var previous=Put(pager,Btn("Previous",null,()=>{healthOffset-=HealthBatch;Get<ScrollViewer>("globalPage").ScrollToTop();redrawHealth();}));
        var next=Put(pager,Btn("Next",null,()=>{healthOffset+=HealthBatch;Get<ScrollViewer>("globalPage").ScrollToTop();redrawHealth();}));
        next.Margin=new Thickness(8,0,0,0);
        var seen=new Dictionary<Game,HealthEntry>();
        var visible=new Dictionary<HealthEntry,Border>();
        List<HealthEntry> snapshot=null;
        Game[] order=null;
        Func<bool> changed=delegate{
            if(snapshot==null||seen.Count!=games.Count)return true;
            var now=DateTime.UtcNow;
            int position=0;
            foreach(var g in games){
                HealthEntry last;
                if(order[position++]!=g||!seen.TryGetValue(g,out last)||!last.Current(this,now))return true;
            }
            return false;
        };
        refreshHealthRows=delegate{
            refreshWatchState();
            if(busy||diskStopped||checkingLaunch)return;
            bool update=changed();
            if(rows.IsKeyboardFocusWithin||rows.IsMouseOver){ShowPart(refresh,update);return;}
            if(update){snapshot=null;redrawHealth();}
            else ShowPart(refresh,false);
        };
        redrawHealth=delegate{
            if(page!=HealthPage||diskStopped||busy)return;
            ShowPart(refresh,false);
            if(changed()){
                var prior=seen;seen=new Dictionary<Game,HealthEntry>();
                var now=DateTime.UtcNow;
                order=games.ToArray();
                var labels=InstallationLabels(games);
                foreach(var g in games){
                    HealthEntry existing;
                    string detail;
                    labels.TryGetValue(g,out detail);
                    seen[g]=prior.TryGetValue(g,out existing)&&detail==existing.Installation&&existing.Current(this,now)?
                        existing:new HealthEntry(this,g,now,detail);
                }
                snapshot=seen.Values.Where(x=>SetupResult.Include(x.Setup.Game))
                    .OrderBy(x=>x.Setup.Group).ThenBy(x=>x.Setup.Game.Name,StringComparer.CurrentCultureIgnoreCase).ToList();
            }
            updateCoverage(snapshot.Select(x=>x.Setup));
            ShowPart(clearRoute,coverageFilter!=Coverage.All);
            if(coverageFilter!=Coverage.All){
                var label="Clear "+coverageNames[(int)coverageFilter]+" filter   ×";
                clearRoute.Content=label;AutomationProperties.SetName(clearRoute,label);
            }
            var terms=new Terms(input.Text);
            var results=new List<HealthEntry>(snapshot.Count);
            var counts=new int[tabs.Count];
            foreach(var entry in snapshot){
                if(!Covers(entry.Setup,coverageFilter)||!entry.Matches(terms))continue;
                int group=(int)entry.Setup.Group;
                counts[0]++;counts[group+1]++;
                if(entry.Pending)counts[QueueGroup+1]++;
                if(entry.Last!=null)counts[RecentChecks+1]++;
                if(healthGroup==-1||group==healthGroup||healthGroup==QueueGroup&&entry.Pending||
                    healthGroup==RecentChecks&&entry.Last!=null)results.Add(entry);
            }
            for(int i=0;i<tabs.Count;i++){
                bool selected=healthGroup==i-1;
                string label=names[i]+"    "+counts[i];
                var tab=tabs[i];tab.Content=label;tab.Foreground=selected?Dark:White;tab.Background=selected?Purple:Surface;
                AutomationProperties.SetName(tab,label);AutomationProperties.SetItemStatus(tab,selected?"Selected":"");
            }
            hint.Text=coverageFilter!=Coverage.All?coverageHints[(int)coverageFilter]:healthGroup==RecentChecks?"Latest automatic setup attempt per build in this session. Current settings may differ. Saved settings cannot confirm generated frames.":
                healthGroup==QueueGroup?"Pending Game watch checks across all groups. Your setup preferences still apply to retries.":
                healthGroup==(int)SetupGroup.Play?"Play once and exit normally. Open takes you to the launcher to choose the game.":
                healthGroup==(int)SetupGroup.Configured?"A saved profile still needs confirmation in play.":
                "Watch queue shows pending checks, repairs and retries across these groups.";
            if(healthGroup==RecentChecks)results=results.OrderByDescending(x=>x.Last.Sequence).ToList();
            else terms.Promote(results,x=>x.Setup.Game.Name);
            if(healthAnchor!=null){
                int at=results.FindIndex(x=>x.Setup.Game==healthAnchor);
                if(at>=0)healthOffset=at/HealthBatch*HealthBatch;
            }
            healthOffset=Math.Max(0,Math.Min(healthOffset,(results.Count-1)/HealthBatch*HealthBatch));
            var shown=results.Skip(healthOffset).Take(HealthBatch).ToList();
            if(visible.Count==0)rows.Children.Clear();
            foreach(var old in visible.Keys.Except(shown).ToArray()){
                rows.Children.Remove(visible[old]);visible.Remove(old);
            }
            for(int i=0;i<shown.Count;i++){
                var entry=shown[i];
                Border card;
                if(!visible.TryGetValue(entry,out card))visible[entry]=card=HealthRow(entry);
                if(i<rows.Children.Count&&rows.Children[i]==card)continue;
                if(card.Parent==rows)rows.Children.Remove(card);
                rows.Children.Insert(i,card);
            }
            if(results.Count==0){
                bool clear=coverageFilter==Coverage.All&&healthGroup==QueueGroup&&input.Text=="";
                bool history=coverageFilter==Coverage.All&&healthGroup==RecentChecks&&input.Text=="";
                Put(rows,Box(history?CopyBlock("No recent checks",steamWatch==null?"Game watch is off.":
                    shelf==null||!shelf.Remember?"Recent games are off. Automatic setup can still run.":
                    "Results appear after Game watch processes a matching library build. New games may still be waiting for store details."):
                    clear?CopyBlock(steamWatch==null?"Game watch is off":"No pending checks",
                    steamWatch==null?"Use Game watch to review your settings.":"Use Review to see games that need attention."):
                    snapshot.Count==0?CopyBlock("No games found","Choose Manage libraries on Play to add a drive or folder."):
                    coverageFilter!=Coverage.All?CopyBlock("No matches","Clear the route filter or search to see other games."):
                    CopyBlock("No matches",input.Text!=""?"Clear the search or choose another group.":"Choose another group to see more games.")));
                Gap(rows);
            }
            previous.IsEnabled=healthOffset>0;next.IsEnabled=healthOffset+HealthBatch<results.Count;
            range.Text=results.Count==0?"0 games":(healthOffset+1)+"–"+Math.Min(results.Count,healthOffset+HealthBatch)+" of "+results.Count+" games";
        };
        refreshAfterAudit=delegate{seen.Clear();snapshot=null;redrawHealth();};
        input.TextChanged+=delegate{healthQuery=input.Text;ShowPart(placeholder,input.Text=="");reset();};
        redrawHealth();
    }
    Border HealthRow(HealthEntry entry){
        var item=entry.Setup;
        var g=item.Game;
        var action=Stack(true);
        var contents=Stack();
        StackPanel guide=null;
        Button expand=null;
        expand=Put(action,Btn("Guide",null,()=>{
            if(guide==null){guide=Put(contents,GameGuide(entry));}
            else ShowPart(guide,guide.Visibility!=Visibility.Visible);
            bool openGuide=guide.Visibility==Visibility.Visible;
            expand.Content=openGuide?"Hide guide":"Guide";
            AutomationProperties.SetItemStatus(expand,openGuide?"Expanded":"Collapsed");
            if(openGuide)contents.BringIntoView();
        },false,true));
        expand.Foreground=Purple;
        AutomationProperties.SetName(expand,"Guide for "+g.Name+entry.Installation);
        if(item.CanPlay||entry.CanOpen){
            string label=(item.CanPlay?"Play "+g.Name:LaunchPadApps.ChoiceLabel(g,entry.Picker))+entry.Installation;
            var play=Put(action,Btn(item.CanPlay?"Play":"Open",item.CanPlay?"\uE768":"\uE8A7",()=>LaunchFromHealth(entry),false,true,label));
            AutomationProperties.SetName(play,label);
            AutomationProperties.SetHelpText(play,item.Detail);
        }
        var open=Put(action,Btn("Setup","\uE76C",()=>{
            if(page!=HealthPage||busy||diskStopped||checkingLaunch)return;
            if(!games.Contains(g)||!entry.Current(this,DateTime.UtcNow)||!entry.SameInstallation(this)){
                Notify("Setup changed. Check the refreshed row before opening setup.");
                if(refreshAfterAudit!=null)refreshAfterAudit();
                return;
            }
            ShowGame(g,SetupTab);
        }));
        AutomationProperties.SetName(open,"Game setup for "+g.Name+entry.Installation);
        var text=Stack();text.Margin=new Thickness(12,0,14,0);
        var accent=item.ProfileOnly||item.Group==SetupGroup.Review?Amber:item.Group==SetupGroup.Configured?Green:item.Group==SetupGroup.Play?Purple:Subtle;
        var heading=Txt(g.Name,15,White,true);heading.TextWrapping=TextWrapping.NoWrap;heading.TextTrimming=TextTrimming.CharacterEllipsis;
        heading.ToolTip=g.Name+entry.Installation;
        Put(text,heading);Gap(text,4);
        Put(text,Txt(g.Platform+entry.Installation+"    /    "+(Covers(item,Coverage.EncoreCheck)?"Encore installed   ·   ":"")+item.Title,13,accent,true));Gap(text,4);
        Put(text,Txt(item.Detail,13,Muted));
        if(g.ManualStatus!=""){Gap(text,5);Put(text,Txt(g.ManualStatus,13,InkBrush("#F3ADCE"),true));}
        if(entry.Pending&&item.Title!=entry.Queue){
            Gap(text,4);
            string reason=entry.Row.Notice.Detail;
            Put(text,Txt(entry.Queue+(reason==item.Detail?"":"   ·   "+reason),13,Purple,true));
        }
        if(entry.CanOpen){Gap(text,4);Put(text,Txt("Choose this game in "+entry.Picker+".",13,White));}
        if(entry.Last!=null){
            Gap(text,6);
            string description="Last check   ·   "+entry.Last.Label;
            var history=Put(text,Txt(description,13,Muted));
            AutomationProperties.SetName(history,description);
            AutomationProperties.SetHelpText(open,description);
        }
        var cover=new Border{Width=49,Height=66,CornerRadius=new CornerRadius(6),Background=g.TileBrush,ClipToBounds=true};
        var picture=new Image{Stretch=Stretch.UniformToFill,Width=49,Height=66,DataContext=g};
        picture.SetBinding(Image.SourceProperty,"Artwork");cover.Child=picture;
        var line=new DockPanel();Put(line,cover);Put(line,Pair(text,action));
        Put(contents,line);
        var card=Box(contents,14);
        card.Margin=new Thickness(0,0,0,8);
        return card;
    }
}
