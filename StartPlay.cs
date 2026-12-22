using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

sealed partial class ScanRun {
    // Cached names are display-only. The scope is computed first and checked
    // again before saving. Wait for preview faults before exposing any action.
    internal List<Game> ReadAlongsidePreview(Func<string[]> read,Func<Action,List<Game>> inventory,bool parallel){
        Action load=delegate{
            long started=System.Diagnostics.Stopwatch.GetTimestamp();
            try{Cached(read());}finally{PreviewWork.Record(started);}
        };
        if(!parallel){load();return inventory(delegate{});}
        var preview=System.Threading.Tasks.Task.Run(load);
        bool joined=false;
        Action join=delegate{
            if(joined)return;
            joined=true;
            long started=System.Diagnostics.Stopwatch.GetTimestamp();
            try{preview.GetAwaiter().GetResult();}finally{PreviewWait.Record(started);}
        };
        try{
            var result=inventory(join);
            join();
            return result;
        }catch(Exception failure){
            FailStart();
            // Drain the sibling on every exit. Preserve a disk fault from
            // either operation so the caller can stop all monitoring.
            try{join();}catch(Exception other){if(Game.DiskFault(other)&&!Game.DiskFault(failure))throw;}
            throw;
        }
    }

    internal sealed class StartTitle {
        internal readonly string Name,Id,Key,Build,CacheRoot;
        readonly string manifest;
        internal StartTitle(Game game){
            Name=game.Name;Id=game.AppId;CacheRoot=game.SteamBase;Key=PlayShelf.Key(game);Build=game.Install.Key;manifest=game.Install.FileName;
        }
        internal SteamInstall Refresh(InstallWatch watch,string common,Action checkpoint){
            return Resolve(watch.ReadSteam(common,checkpoint,new SteamSelection(Id,manifest)));
        }
        internal SteamInstall Resolve(IEnumerable<SteamInstall> current){
            var found=current.Where(entry=>entry.Id==Id).ToArray();
            if(found.Length!=1||found[0].Launcher!=null||found[0].Key!=Build||found[0].Name!=Name||found[0].Name!=Name||
                current.Count(e=>String.Equals(e.Root,found[0].Root,StringComparison.OrdinalIgnoreCase))!=1)
                throw new IOException("Installation changed or duplicated. Review the refreshed library.");
            return found[0];
        }
    }
    StartTitle[] choices;
    StartTitle selectedOffer;
    long offerVersion;
    bool startAllowed,claimed;
    internal void AllowStart(){lock(gate)startAllowed=!failedStart;}
    internal void Offer(List<Game> list){
        long version;
        lock(gate){
            if(!startAllowed)return;
            // Revoke the old snapshot before rebuilding, even if no title is eligible.
            version=++offerVersion;
            choices=null;
            selectedOffer=null;
        }
        var unique=list.Where(g=>g!=null&&!String.IsNullOrWhiteSpace(g.Name))
            .GroupBy(g=>g.Name,StringComparer.CurrentCultureIgnoreCase).Where(group=>group.Count()==1).Select(group=>group.Single());
        var eligible=unique.Where(g=>SetupResult.Include(g)&&g.Install!=null&&g.Launcher==null&&!g.Deferred&&
            !g.Ambiguous&&!g.Incomplete&&g.AppId==g.Info.Id&&g.Install.Name==g.Name&&
            !String.IsNullOrWhiteSpace(g.Name)&&
            (String.Equals(g.Info.Type,"game",StringComparison.OrdinalIgnoreCase)||
             String.Equals(g.Info.Type,"demo",StringComparison.OrdinalIgnoreCase))&&GamePlay.Route(g)!=null)
            .Select(game=>new StartTitle(game)).OrderBy(g=>g.Name,StringComparer.CurrentCultureIgnoreCase).ToArray();
        lock(gate)if(startAllowed&&version==offerVersion&&eligible.Length!=0)choices=eligible;
    }
    internal bool Claim(StartTitle entry){
        lock(gate){
            if(!startAllowed||choices==null||!choices.Contains(entry))return false;
            claimed=true;selectedOffer=entry;return true;
        }
    }
    internal bool MayDispatch { get { lock(gate)return selectedOffer!=null&&!failedStart; } }
    internal bool StillSelected(StartTitle pick){
        lock(gate)return pick!=null&&pick==selectedOffer&&!failedStart;
    }
    bool failedStart;
    internal void FailStart(){lock(gate){failedStart=true;startAllowed=false;choices=null;}}
    internal bool BeginAutomation(){
        lock(gate){startAllowed=false;choices=null;return !claimed;}
    }
}

partial class Deck {
    // A watched foreground start can read the same catalog while WPF is
    // loading. No setup worker, profile writes or store launches run here.
    sealed class StartupCatalog {
        internal readonly ScanRun Progress=new ScanRun();
        internal readonly List<string> Warnings=new List<string>();
        internal readonly DateTime Profile=File.GetLastWriteTimeUtc(Lossless.FileName);
        internal string PreviewScope;
        internal readonly IndexPreview.Receipt PreviewReceipt=new IndexPreview.Receipt();
        readonly HashSet<Game> prepared=new HashSet<Game>();
        readonly System.Threading.Tasks.Task adapter;
        internal bool AdapterComplete {get{return adapter.IsCompleted;}}
        internal void AdapterReady(){adapter.GetAwaiter().GetResult();}
        internal bool Prepared(Game g){return prepared.Contains(g);}
        readonly string common;
        readonly List<string> drives;
        readonly System.Threading.Tasks.Task<List<Game>> work;
        Exception fault;
        internal StartupCatalog(string source,string[] scope,string home,bool stores,Action finish){
            common=source;drives=scope.ToList();
            adapter=System.Threading.Tasks.Task.Run(finish??delegate{});
            Progress.AllowStart();
            work=System.Threading.Tasks.Task.Run(()=> {
                try{PreviewScope=IndexPreview.Scope(common,drives,stores);
                    return Progress.ReadAlongsidePreview(()=>IndexPreview.Read(home,PreviewScope,DateTime.UtcNow,Progress,PreviewReceipt),
                        join=>Catalog.Scan(common,drives,new List<string>(),Warnings,false,Progress,
                            g=>prepared.Add(g),AdapterReady,join,independentSetup:SnapshotMod),Environment.ProcessorCount>=4&&PreviewScope!=null);}
                catch(Exception ex){Progress.FailStart();fault=ex;return null;}
            });
        }
        internal List<Game> Complete(string current,List<string> scope){
            var found=work.GetAwaiter().GetResult();
            if(fault!=null)throw fault;
            if(common!=current||!scope.SequenceEqual(drives,StringComparer.OrdinalIgnoreCase))
                throw new IOException("Library selection changed. Refresh Play.");
            return found;
        }
    }
    StartupCatalog startupCatalog;
    void ClearStartupPreview(){
        if(startupCatalog==null)return;
        startupCatalog.Progress.FailStart();
        if(activeScan==startupCatalog.Progress){activeScan=null;GameArt.Stop();}
        startupCatalog=null;
        if(page==PlayPage&&view!=null&&!busy)PlayHome();
    }
    void PrimeCatalog(Action finish){
        if(diskStopped||steamWatch==null)return;
        try{
            string steam=DefaultRoot(),drive=Path.GetPathRoot(steam);
            if(!steamWatch.Drives.Contains(drive,StringComparer.OrdinalIgnoreCase)||
                !new InstallWatch.DriveSelection(Home).Allows(drive))return;
            startupCatalog=new StartupCatalog(steam,steamWatch.Drives,Home,steamWatch.Other,finish);
        }catch(Exception ex){if(Game.DiskFault(ex))HaltMonitoring();}
    }
    static bool HasScalingProfile(){
        try{File.GetAttributes(Lossless.FileName);}
        catch(FileNotFoundException){return false;}
        catch(DirectoryNotFoundException){return false;}
        if(!SteamInstall.Regular(Lossless.FileName))throw new IOException("Check the Lossless Scaling profile.");
        return true;
    }
    static string ScalingStamp(){return HasScalingProfile()?RuntimeSet.Hash(Lossless.FileName):"";}

    // Reuse only immutable, bounded XML. Every click still opens the file
    // and compares its complete contents. Dispatch checks the stamp again.
    readonly Lossless.SurveyCache launchSurvey=new Lossless.SurveyCache();
    // Read and identify the very same bytes. Checking only the XML hash
    // after preparation misses rules added between inventory and the click.
    sealed class LaunchProfiles {
        internal readonly string Stamp="";
        readonly Lossless view;
        internal LaunchProfiles(Lossless.SurveyCache cache=null){
            try{
                if(!HasScalingProfile()){
                    if(cache!=null)lock(cache)cache.Clear();
                    return;
                }
                if(cache==null)view=Lossless.Survey(Lossless.FileName);
                else lock(cache)view=cache.Read(Lossless.FileName);
                Stamp=view.SurveyStamp();
            }
            catch(System.Xml.XmlException ex){
                throw new IOException("Cannot read Auto Scale settings. Check Lossless Scaling and press F5.",ex);
            }
        }
        internal void Check(Game game,ScalingLink expected){
            EnhancementEvidence.RequireSafeLaunch(game);
            string label;
            var fresh=view==null?null:view.ProfileFor(game,out label);
            if(expected!=null){
                if(!expected.SameDispatch(fresh))
                    throw new IOException("The scaling rule, renderer or in-game setting changed. Rescan with F5 before launching.");
            }else if(fresh!=null&&(fresh.AutomaticRisk||fresh.Issue==""))
                throw new IOException(fresh.Issue==Lossless.AmbiguousRule?Lossless.AmbiguousRule:EnhancementEvidence.ChangedAuto);
        }
    }
    // Keep the expensive discovery work off the dispatcher. Bind the
    // validated snapshot to the selected executable and profile revision.
    sealed class DispatchProof {
        readonly string profile,path,file,build;
        internal string RendererStamp {get{return file;}}
        readonly StoreTicket store;
        readonly ScalingChoice choice;
        readonly System.Diagnostics.Stopwatch ready;
        readonly ScalingLink optical;
        readonly bool checksSwitch;
        internal DispatchProof(Game game,string home,LaunchProfiles original,StoreTicket ticket){
            store=ticket;
            build=game.Install.Key;
            path=PlaySession.Renderer(game);
            if(!String.IsNullOrEmpty(path))file=SettingsSweep.Identity(path);
            profile=original.Stamp;
            optical=ScalingLink.ForDispatch(game);
            if(optical!=null)checksSwitch=GameFrameSettings.Known(game);
            original.Check(game,optical);
            choice=AutoInstall.Choice(home,game,game.Scaling==null?game.Exe:game.Scaling.File);
            if(game.SavedChoice!=choice)throw new IOException("Your per-game choice changed. Refresh Play.");
            ready=System.Diagnostics.Stopwatch.StartNew();
        }
        internal void Verify(Game game,string home,ProcessStartInfo command){
            if(game.Install==null||game.Install.Key!=build||PlaySession.Renderer(game)!=path||
                file!=null&&SettingsSweep.Identity(path)!=file||
                choice!=AutoInstall.Choice(home,game,game.Scaling==null?game.Exe:game.Scaling.File)||
                profile!=ScalingStamp())
                throw new IOException("Game or scaling settings changed. Refresh Play before launching.");
            if(store==null)throw new IOException("Launch verification expired. Select Play again.");
            store.RecheckDispatch(game,command);
            if(game.ReviewLaunch||game.Ambiguous||game.Incomplete||game.Deferred||
                game.HasEncore!=Encore.Managed(game)||!game.HasEncore&&(RuntimeSet.Active(game)||game.ListedManaged!=Package.Managed(game)))
                throw new IOException("Game setup changed. Review the installation before launching.");
            if(file!=null)GamePlay.CheckClientRunning(path);
            EnhancementEvidence.RequireSafeLaunch(game);
            var current=ScalingLink.ForDispatch(game);
            if(optical==null?current!=null:!optical.SameDispatch(current) || checksSwitch!=GameFrameSettings.Known(game) ||
                optical.Stamp!=(String.Equals(optical.File,path,StringComparison.OrdinalIgnoreCase)?file:SettingsSweep.Identity(optical.File)))
                throw new IOException("The selected optical-flow path changed. Rescan with F5 before launching.");
            if(optical!=null) {
                try { ScalingTarget.RequireClear(game,optical.File); }
                catch(IOException ex) {
                    if(Game.DiskFault(ex))throw;
                    throw new IOException("Could not rule out overlapping frame generation. Review the game and Lossless Scaling settings, then rescan with F5.",ex);
                }
            }
            if(ready.ElapsedMilliseconds>750)throw new IOException("The final launch check expired. Try Play again.");
        }
    }
    internal static Game InspectStart(ScanRun.StartTitle pick,string common,string home,string[] scope,InstallWatch watch,Action checkpoint=null){
        if(checkpoint!=null)checkpoint();
        var saved=InstallWatch.Load(home);
        if(saved==null||!scope.SequenceEqual(saved.Drives,StringComparer.OrdinalIgnoreCase)||watch.Other!=saved.Other)
            throw new IOException("Library selection changed. Check Drives.");
        var fresh=new InstallWatch{Drives=scope};
        // Overlap independent reads only. No launch route or permissions
        // are reused from the in-flight inventory.
        var steam=Path.GetFullPath(Path.Combine(common,@"..\.."));
        SteamInstall entry=null;
        SteamInfo info=null;
        try{
            System.Threading.Tasks.Parallel.Invoke(
                ()=>entry=pick.Refresh(fresh,common,checkpoint),
                ()=>SteamInfo.Load(steam,new HashSet<string>{pick.Id},false,null,checkpoint).TryGetValue(pick.Id,out info));
        }catch(AggregateException ex){
            var errors=ex.Flatten().InnerExceptions;
            throw errors.FirstOrDefault(Game.DiskFault)??errors[0];
        }
        if(checkpoint!=null)checkpoint();
        if(info==null||
            info.Id!=pick.Id||!String.Equals(info.Type,"game",StringComparison.OrdinalIgnoreCase)&&
            !String.Equals(info.Type,"demo",StringComparison.OrdinalIgnoreCase))throw new IOException("Steam metadata changed. Review this installation.");
        var game=fresh.Inspect(common,entry,info,checkpoint);
        if(checkpoint!=null)checkpoint();
        SnapshotMod(game);
        if(!saved.Includes(game)||!LaunchTicket.SameSelection(game,pick.Key,pick.Build,PlaySession.Renderer(game),watch)||
            game.Ambiguous||game.Incomplete||game.ReviewLaunch||game.TuningPaused||game.ManualStatus!=""||
            !PlayDispatchAllowed(game,pick.Key,pick.Build,watch,true))
            throw new IOException("Review "+pick.Name+" in Play when the checks finish.");
        return game;
    }
    void StartSelected(ScanRun run,ScanRun.StartTitle pick){
        var trace=LaunchTrace.BeginCheck();
        if(activeScan!=run||!busy||page!=PlayPage||diskStopped||checkingLaunch||steamWatch==null||
            DateTime.UtcNow-lastLaunch<TimeSpan.FromSeconds(2)||LaunchHeld(pick.Key,pick.Build))return;
        if(!run.Claim(pick)){Notify("Finishing setup. Use Play when the library opens.");return;}
        var watch=steamWatch;var scope=drives.ToArray();var gpu=Hardware.Current;string home=Home;
        var request=BeginLaunch("Checking "+pick.Name+" before opening Steam…");
        var dispatcher=System.Windows.Threading.Dispatcher.CurrentDispatcher;
        trace.Mark("Worker queued");
        System.Threading.ThreadPool.QueueUserWorkItem(delegate{
            trace.Mark("Worker started");DispatchProof proof=null;Game game=null;ProcessStartInfo command=null;string route=null,renderer=null;Exception error=null; StoreTicket ticket=null;
            try{
                Action checkpoint=()=>{
                    request.Checkpoint();
                    if(!run.StillSelected(pick))throw new OperationCanceledException();
                };
                checkpoint();
                var profiles=new LaunchProfiles(launchSurvey);
                game=InspectStart(pick,DefaultRoot(),home,scope,watch,checkpoint);trace.Mark("Fresh inventory match");
                checkpoint();
                renderer=PlaySession.Renderer(game);
                if(game.HasEncore||game.ListedManaged)Hardware.Detect();
                checkpoint();
                trace.Mark("Preparing store route");
                command=GamePlay.Prepare(game,scope,out route,out ticket,checkpoint);
                checkpoint();
                if(ScalingStamp()!=profiles.Stamp||InstallWatch.ActiveGame(new[]{game})||!InstallWatch.Allowed(home,game))
                    throw new IOException("Game or scaling setup changed. Check the refreshed library.");
                game.Install.RequireCurrent(game);
                checkpoint();
                proof=new DispatchProof(game,home,profiles,ticket);
            }catch(Exception ex){error=ex;}
            trace.Mark("Worker finished");
            if(dispatcher.HasShutdownStarted){if(ticket!=null)ticket.Dispose();return;}
            var pendingDispatch=dispatcher.BeginInvoke(new Action(delegate {using(ticket){
                trace.Mark("UI resumed");
                bool ok=FinishLaunch(request,run);
                if(IsDisposed||Disposing)return;
                // A scan can finish during the check. Its first paint was
                // held until FinishLaunch released the controls, even on Esc.
                if(!busy&&page==PlayPage&&refreshHome!=null)refreshHome();
                if(error!=null&&Game.DiskFault(error)){HaltMonitoring();return;}
                if(!ok||!run.StillSelected(pick)||RefreshHardwareIfChanged(gpu)||diskStopped||steamWatch!=watch||
                    !scope.SequenceEqual(drives,StringComparer.OrdinalIgnoreCase))return;
                if(error!=null){Notify(error.Message);return;}
                if(activeScan!=run){
                    var matches=games.Where(g=>PlayShelf.Key(g)==pick.Key).ToArray();
                    if(lastScan!=run||run.Failed||!inventoryLoaded||matches.Length!=1){Notify("Library changed. Choose the game again.");return;}
                    game=matches[0];
                }
                if(command==null||route!=GamePlay.Route(game)||!LaunchTicket.SameSelection(game,pick.Key,pick.Build,renderer,watch)||
                    failedChecks.Contains(game)||!PlayDispatchAllowed(game,pick.Key,pick.Build,watch,true)||LaunchHeld(pick.Key,pick.Build)){
                    Notify("Setup changed. Review the game in Play.");return;
                }
                try{
                    trace.Mark("Final check");proof.Verify(game,home,command);
                    var now=DateTime.UtcNow;
                    LaunchTrace.CallWindows(trace,false,delegate{using(Process.Start(command)){}});
                    lastLaunch=now;SentToStore(game,now,null,proof.RendererStamp,trace);Notify("Sent "+pick.Name+" to Steam.");
                }catch(Exception ex){if(Game.DiskFault(ex))HaltMonitoring();else Notify(ex.Message);}
            }}));
            if(ticket!=null) {
                pendingDispatch.Aborted+=delegate {ticket.Dispose();};
                if(pendingDispatch.Status==System.Windows.Threading.DispatcherOperationStatus.Aborted)ticket.Dispose();
            }
        });
    }
}
