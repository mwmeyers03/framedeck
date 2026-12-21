using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

sealed partial class ScanRun {
    internal sealed class StartTitle {
        internal readonly string Name,Id,Key,Build,CacheRoot;
        internal StartTitle(Game game){
            Name=game.Name;Id=game.AppId;CacheRoot=game.SteamBase;Key=PlayShelf.Key(game);Build=game.Install.Key;
        }
        internal SteamInstall Resolve(IEnumerable<SteamInstall> current){
            var found=current.Where(entry=>entry.Id==Id).ToArray();
            if(found.Length!=1||found[0].Launcher!=null||found[0].Key!=Build||found[0].Name!=Name||
                current.Count(e=>String.Equals(e.Root,found[0].Root,StringComparison.OrdinalIgnoreCase))!=1)
                throw new IOException("Installation changed or duplicated. Review the refreshed library.");
            return found[0];
        }
    }
    StartTitle[] choices;
    bool startAllowed,claimed;
    internal void AllowStart(){lock(gate)startAllowed=!failedStart;}
    internal void Offer(List<Game> list){
        lock(gate)if(!startAllowed)return;
        var unique=list.Where(g=>g!=null&&!String.IsNullOrWhiteSpace(g.Name))
            .GroupBy(g=>g.Name,StringComparer.CurrentCultureIgnoreCase).Where(group=>group.Count()==1).Select(group=>group.Single());
        var eligible=unique.Where(g=>SetupResult.Include(g)&&g.Install!=null&&g.Launcher==null&&!g.Deferred&&
            !g.Ambiguous&&!g.Incomplete&&g.AppId==g.Info.Id&&g.Install.Name==g.Name&&
            !String.IsNullOrWhiteSpace(g.Name)&&
            (String.Equals(g.Info.Type,"game",StringComparison.OrdinalIgnoreCase)||
             String.Equals(g.Info.Type,"demo",StringComparison.OrdinalIgnoreCase))&&GamePlay.Route(g)!=null)
            .Select(game=>new StartTitle(game)).OrderBy(g=>g.Name,StringComparer.CurrentCultureIgnoreCase).ToArray();
        lock(gate)if(startAllowed&&eligible.Length!=0)choices=eligible;
    }
    internal bool Claim(StartTitle entry){
        lock(gate){
            if(!startAllowed||choices==null||!choices.Contains(entry))return false;
            claimed=true;return true;
        }
    }
    internal bool MayDispatch {get{lock(gate)return claimed&&!failedStart;}}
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
                    Progress.Cached(IndexPreview.Read(home,PreviewScope,DateTime.UtcNow));
                    return Catalog.Scan(common,drives,new List<string>(),Warnings,false,Progress,
                        g=>{SnapshotMod(g);prepared.Add(g);},AdapterReady);}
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
                !File.Exists(prefs)||File.ReadAllLines(prefs).Contains(drive,StringComparer.OrdinalIgnoreCase))return;
            startupCatalog=new StartupCatalog(steam,steamWatch.Drives,Home,steamWatch.Other,finish);
        }catch(Exception ex){if(Game.DiskFault(ex))HaltMonitoring();}
    }
    static string ScalingStamp(){
        try{File.GetAttributes(Lossless.FileName);}
        catch(FileNotFoundException){return "";}
        catch(DirectoryNotFoundException){return "";}
        if(!SteamInstall.Regular(Lossless.FileName))throw new IOException("Check the Lossless Scaling profile.");
        return RuntimeSet.Hash(Lossless.FileName);
    }
    // Keep the expensive discovery work off the dispatcher. Bind the
    // validated snapshot to the selected executable and profile revision.
    sealed class DispatchProof {
        readonly string profile,path,file,build;
        readonly StoreTicket store;
        readonly ScalingChoice choice;
        readonly System.Diagnostics.Stopwatch ready;
        internal DispatchProof(Game game,string home,string original,StoreTicket ticket){
            store=ticket;
            build=game.Install.Key;
            path=PlaySession.Renderer(game);
            if(!String.IsNullOrEmpty(path))file=SettingsSweep.Identity(path);
            profile=original;
            if(game.Scaling!=null&&game.Scaling.Ready&&
                !game.Scaling.Same(new Lossless(Lossless.FileName).InspectLink(game)))
                throw new IOException("The scaling rule or renderer changed. Refresh Play before launching.");
            choice=AutoInstall.Choice(home,game,game.Scaling==null?game.Exe:game.Scaling.File);
            if(game.SavedChoice!=choice)throw new IOException("Your per-game choice changed. Refresh Play.");
            ready=System.Diagnostics.Stopwatch.StartNew();
        }
        internal void Verify(Game game,string home){
            if(game.Install==null||game.Install.Key!=build||PlaySession.Renderer(game)!=path||
                file!=null&&SettingsSweep.Identity(path)!=file||
                choice!=AutoInstall.Choice(home,game,game.Scaling==null?game.Exe:game.Scaling.File)||
                profile!=ScalingStamp())
                throw new IOException("Game or scaling settings changed. Refresh Play before launching.");
            if(store!=null)store.Recheck(game);
            else if(StoreAdapter.For(game)!=null)throw new IOException("Missing store verification. Repeat Check & play.");
            if(game.ReviewLaunch||game.Ambiguous||game.Incomplete||game.Deferred||
                game.HasEncore!=Encore.Managed(game)||!game.HasEncore&&(RuntimeSet.Active(game)||game.ListedManaged!=Package.Managed(game)))
                throw new IOException("Game setup changed. Review the installation before launching.");
            if(file!=null)GamePlay.CheckClientRunning(path);
            if(ready.ElapsedMilliseconds>750)throw new IOException("The final launch check expired. Try Play again.");
        }
    }
    internal static Game InspectStart(ScanRun.StartTitle pick,string common,string home,string[] scope,InstallWatch watch){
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
                ()=>entry=pick.Resolve(fresh.Snapshot(common)),
                ()=>SteamInfo.Load(steam,new HashSet<string>{pick.Id}).TryGetValue(pick.Id,out info));
        }catch(AggregateException ex){
            var errors=ex.Flatten().InnerExceptions;
            throw errors.FirstOrDefault(Game.DiskFault)??errors[0];
        }
        if(info==null||
            info.Id!=pick.Id||!String.Equals(info.Type,"game",StringComparison.OrdinalIgnoreCase)&&
            !String.Equals(info.Type,"demo",StringComparison.OrdinalIgnoreCase))throw new IOException("Steam metadata changed. Review this installation.");
        var game=fresh.Inspect(common,entry,info);
        SnapshotMod(game);
        if(!saved.Includes(game)||!LaunchTicket.SameSelection(game,pick.Key,pick.Build,PlaySession.Renderer(game),watch)||
            game.Ambiguous||game.Incomplete||game.ReviewLaunch||game.TuningPaused||game.ManualStatus!=""||
            !PlayDispatchAllowed(game,pick.Key,pick.Build,watch,true))
            throw new IOException("Review "+pick.Name+" in Play when the checks finish.");
        return game;
    }
    void StartSelected(ScanRun run,ScanRun.StartTitle pick){
        if(activeScan!=run||!busy||page!=PlayPage||diskStopped||checkingLaunch||steamWatch==null||
            DateTime.UtcNow-lastLaunch<TimeSpan.FromSeconds(2)||LaunchHeld(pick.Key,pick.Build))return;
        if(!run.Claim(pick)){Notify("Finishing setup. Use Play when the library opens.");return;}
        var watch=steamWatch;var scope=drives.ToArray();var gpu=Hardware.Current;string home=Home;
        var trace=new LaunchTrace();trace.Mark("Play check started");
        var request=BeginLaunch("Checking "+pick.Name+" before opening Steam…");
        var dispatcher=System.Windows.Threading.Dispatcher.CurrentDispatcher;
        System.Threading.ThreadPool.QueueUserWorkItem(delegate{
            trace.Mark("Worker started");DispatchProof proof=null;Game game=null;ProcessStartInfo command=null;string route=null,renderer=null;Exception error=null;
            try{
                string stamp=ScalingStamp();
                game=InspectStart(pick,DefaultRoot(),home,scope,watch);trace.Mark("Fresh inventory match");
                renderer=PlaySession.Renderer(game);
                if(game.HasEncore||game.ListedManaged)Hardware.Detect();
                trace.Mark("Preparing store route");
                StoreTicket ticket;command=GamePlay.Prepare(game,scope,out route,out ticket);
                if(ScalingStamp()!=stamp||InstallWatch.ActiveGame(new[]{game})||!InstallWatch.Allowed(home,game))
                    throw new IOException("Game or scaling setup changed. Check the refreshed library.");
                game.Install.RequireCurrent(game);
                proof=new DispatchProof(game,home,stamp,ticket);
            }catch(Exception ex){error=ex;}
            trace.Mark("Worker finished");
            if(dispatcher.HasShutdownStarted)return;
            dispatcher.BeginInvoke(new Action(delegate{
                trace.Mark("UI resumed");
                bool ok=FinishLaunch(request,run);
                if(IsDisposed||Disposing)return;
                // A scan can finish during the check. Its first paint was
                // held until FinishLaunch released the controls, even on Esc.
                if(!busy&&page==PlayPage&&refreshHome!=null)refreshHome();
                if(error!=null&&Game.DiskFault(error)){HaltMonitoring();return;}
                if(!ok||!run.MayDispatch||RefreshHardwareIfChanged(gpu)||diskStopped||steamWatch!=watch||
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
                    trace.Mark("Final check");proof.Verify(game,home);
                    trace.Mark("Store dispatch");var now=DateTime.UtcNow;
                    using(Process.Start(command)){}
                    trace.Mark("Store returned");TrackLaunch(trace,game,now);
                    lastLaunch=now;SentToStore(game,now);Notify("Sent "+pick.Name+" to Steam.");
                }catch(Exception ex){if(Game.DiskFault(ex))HaltMonitoring();else Notify(ex.Message);}
            }));
        });
    }
}
