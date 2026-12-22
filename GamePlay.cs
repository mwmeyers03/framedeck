using System;
using System.Diagnostics;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using System.Text.RegularExpressions;
using Microsoft.Win32;

// The snapshot is for search and action visibility. Verify reads the actual
// installation again before handing a launch request to the store.
partial class Game {
    internal bool RestoreOriginals,BrowseOnly;
    internal bool ReviewTrial {get{return Current<0||ListedManaged&&(Current==0||!CanChange)||
        Current>0&&!ListedManaged;}}
    internal bool ReviewLaunch {get{return RestoreOriginals||ReviewTrial||Hardware.Current.ReviewMod(this)||
        HasEncore&&!Deck.VerifiedEncore(this);}}
}

// A cancelled request stays cancelled even after returning to the same game.
sealed class LaunchCheck {
    readonly int page;
    readonly Game selected;
    readonly System.Diagnostics.Stopwatch timer=System.Diagnostics.Stopwatch.StartNew();
    // UI owns Cancel and Finish. Readers only observe the stop signal.
    volatile bool cancelled,finished;
    internal bool Cancelled { get{return cancelled;} }
    internal void Checkpoint(){
        if(cancelled||finished||Expired)throw new OperationCanceledException();
    }
    internal LaunchCheck(int source,Game game){page=source;selected=game;}
    internal bool Expired { get{return timer.ElapsedMilliseconds>=30000;} }
    internal bool Cancel(){
        if(cancelled||finished)return false;
        cancelled=true;return true;
    }
    internal bool Finish(int current,Game game,bool ready){
        return Finish(current,game,ready,timer.Elapsed);
    }
    internal bool Finish(int current,Game game,bool ready,TimeSpan elapsed){
        if(finished)return false;
        finished=true;
        return ready&&!cancelled&&elapsed>=TimeSpan.Zero&&elapsed<TimeSpan.FromSeconds(30)&&page==current&&selected==game;
    }
}

// The store owns the launch. Never run a renderer, saved command line or arbitrary shortcut.
static class GamePlay {
    internal static bool Number(string value){
        uint id;
        return value!=null&&Regex.IsMatch(value,@"\A[1-9][0-9]{0,9}\z")&&UInt32.TryParse(value,out id);
    }
    // No disk reads here. The game hero and quick finder use this while rendering.
    internal static string Route(Game g){
        if(g==null||g.Install==null||g.Deferred||g.Ambiguous||g.Incomplete||g.Desktop||g.RecompListing||
           String.IsNullOrEmpty(g.Root)||g.Install.Id!=g.AppId||String.IsNullOrEmpty(g.AppId)||
           !String.Equals(g.Root,g.Install.Root,StringComparison.OrdinalIgnoreCase))return null;
        if(StoreDiscovery.Changed(g)||g.ReviewLaunch)return null;
        var entry=g.Launcher;
        if(entry!=null&&!String.Equals(g.Root,entry.Root,StringComparison.OrdinalIgnoreCase))return null;
        var adapter=StoreAdapter.ForPlay(g);
        return adapter==null?null:adapter.Route(g);
    }
    internal static ProcessStartInfo Prepare(Game g,string[] drives,out string route,out StoreTicket ticket,Action checkpoint=null){
        EnhancementEvidence.RequireSafeLaunch(g);
        route=Verify(g,drives,out ticket,checkpoint,true);
        if(checkpoint!=null)checkpoint();
        if(ticket.Protocol)
            return new ProcessStartInfo(route){UseShellExecute=true};
        string name=g.Recomp?"RecompLauncher":"GOG Galaxy";
        string file;
        if(!LaunchPadApps.Find(name,drives,true,checkpoint).TryGetValue(name,out file))
            throw new IOException("No verified "+name+" shortcut. Check selected drives in Launchers or open "+name+" yourself.");
        if(checkpoint!=null)checkpoint();
        CheckClientRunning(g.Exe);
        return ticket.PrepareClient(g,file);
    }
    internal static void CheckClientRunning(string file){
        // Several titles can share a generic process name such as Game.exe.
        var processes=Process.GetProcessesByName(Path.GetFileNameWithoutExtension(file));
        try{
            foreach(var process in processes){
                try{
                    if(!String.Equals(process.MainModule.FileName,file,StringComparison.OrdinalIgnoreCase))continue;
                }catch(InvalidOperationException){continue;} // closed during the check
                catch(System.ComponentModel.Win32Exception){
                    throw new IOException("Another process named "+Path.GetFileName(file)+" is running. Check it before playing.");
                }
                throw new IOException(Path.GetFileName(file)+" is already running. Switch back to its window to continue.");
            }
        }finally{foreach(var process in processes)process.Dispose();}
    }
    internal static string Verify(Game g,string[] drives=null){
        StoreTicket ticket=null;
        try{return Verify(g,drives,out ticket);}finally{if(ticket!=null)ticket.Dispose();}
    }
    static string Verify(Game g,string[] drives,out StoreTicket ticket,Action checkpoint=null,bool preparing=false){
        if(checkpoint!=null)checkpoint();
        string url=Route(g);
        if(url==null)throw new IOException("No verified game launch record. Rescan the library with F5.");
        var source=StoreAdapter.ForPlay(g,drives);
        if(source==null)throw new IOException("No verified store adapter. Rescan with F5.");
        Func<Game,StoreObservation> competitors=null;
        if(g.Launcher!=null)competitors=game=>LauncherIndex.Index.Claims.Current(game,drives,checkpoint);
        else if(preparing)competitors=game=>SteamLaunchLibraries.Capture(game,drives,checkpoint);
        ticket=new StoreTicket(source,g,competitors);
        ticket.Recheck(g);
        if(checkpoint!=null)checkpoint();
        if(!g.HasEncore&&RuntimeSet.Active(g))
            throw new IOException("Unfinished graphics update. Choose Restore originals before playing.");
        if(g.HasEncore!=Encore.Managed(g)||!g.HasEncore&&g.ListedManaged!=Package.Managed(g))
            throw new IOException("The installed mod changed. Rescan the library with F5.");
        if(g.HasEncore||g.ListedManaged)VerifyModified(g,checkpoint);
        if(g.HasEncore)CheckRunning(g);
        return url;
    }
    // All Play entry points share this background check. A status file alone
    // cannot prove the game is running. Match the EXE, process and fresh timing.
    internal static void CheckRunning(Game game){
        Live state;
        try{state=Live.Read(game);}
        catch(System.Runtime.Serialization.SerializationException){return;} // incomplete or old telemetry
        if(state!=null&&state.Running(game))
            throw new IOException("This game is already running. Switch back to its window to continue.");
    }
    // Probe a separate game. Discovery resets mutable fields used by the live library.
    internal static void VerifyModified(Game g,Action checkpoint=null){
        if(checkpoint!=null)checkpoint();
        var fresh=new Game{Install=g.Install,Name=g.Name,AppId=g.AppId,Library=g.Library,Root=g.Root,
            SteamBase=g.SteamBase,Watched=g.Watched};
        if(g.Launcher==null){
            fresh.Info=g.Info;
            InstallWatch.RequireEvidence(fresh,checkpoint); // replaces Info with freshly read Steam metadata
            fresh.BindLayout();
        }else{
            fresh.Inferred=true;
            fresh.Info=new SteamInfo{Id=g.AppId,Name=g.Name,Type="Game"};
        }
        fresh.Inspect(true,checkpoint);
        if(checkpoint!=null)checkpoint();
        if(fresh.Blocked||fresh.Info.Protected)throw new IOException("Protection detected. Review the mod before playing.");
        if(fresh.Incomplete||!fresh.Info.Eligible||!Hardware.Current.Legacy||
           fresh.Exe==null||!String.Equals(fresh.Exe,g.Exe,StringComparison.OrdinalIgnoreCase)||
           fresh.HasEncore!=g.HasEncore||(g.HasEncore?!Deck.VerifiedEncore(fresh):!fresh.CanChange||fresh.Current!=g.Current))
            throw new IOException("The mod, GPU or game eligibility changed. Press F5 and review the installation before playing.");
    }
}

// Local tokens identify an installation. Only the verified client command is dispatched.
sealed class DirectStore:StoreAdapter {
    internal override StoreProvider Provider { get { return recomp?StoreProvider.Recomp:StoreProvider.Gog; } }
    internal override int ContractVersion { get { return 1; } }
    readonly bool recomp;
    readonly string[] scope;
    readonly Func<Game,IEnumerable<LauncherEntry>> records;
    readonly Func<string> library;
    readonly Func<Game,RecompSession> session;
    internal DirectStore(bool useRecomp,string[] drives,Func<Game,IEnumerable<LauncherEntry>> read=null,Func<string> locate=null,
                         Func<Game,RecompSession> last=null){
        recomp=useRecomp;
        scope=drives==null?null:(string[])drives.Clone();
        records=read??LauncherIndex.Index.GogRecords;
        library=locate??LibraryFile;
        session=last??(game=>RecompSession.Read(game,game.LastRun));
    }
    static string LibraryFile(){
        string roaming=Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData,Environment.SpecialFolderOption.DoNotVerify);
        return String.IsNullOrEmpty(roaming)?null:Path.Combine(roaming,@"com.recomplauncher.app\library.json");
    }
    internal override string Route(Game g){
        var entry=g.Launcher;
        if(entry==null||g.Recomp!=recomp||!recomp&&g.Platform!="GOG"||g.Info==null)return null;
        if(g.Blocked||g.Info.Protected||g.RecompCrash||g.Learned||
           g.UnresolvedLoader&&!g.HasEncore&&!g.ListedManaged||String.IsNullOrEmpty(g.Install.Build)||
           !LaunchPadApps.LocalPath(g.Root)||!LaunchPadApps.LocalPath(g.Exe)||
           !g.Exe.StartsWith(g.Root+"\\",StringComparison.OrdinalIgnoreCase)||!OtherStores.RenderName(g.Exe)||
           !String.Equals(Path.GetDirectoryName(g.Exe),g.Dir,StringComparison.OrdinalIgnoreCase))return null;
        if(g.Recomp){
            if(!Regex.IsMatch(entry.Id??"",@"\A[A-Za-z0-9][A-Za-z0-9_.-]{0,127}\z")||
               !String.Equals(Path.GetFileName(g.Root),entry.Id,StringComparison.OrdinalIgnoreCase)||
               !String.Equals(g.Exe,entry.Exe,StringComparison.OrdinalIgnoreCase))return null;
        }else if(!GamePlay.Number(entry.Id))return null;
        return entry.Store+"|"+entry.Id+"|"+g.Install.Build+"|"+g.Exe;
    }
    internal static IOException Changed(){
        return new IOException("The game or launcher changed during the check. Finish updates, rescan with F5 and select Play again.");
    }
    internal override StoreObservation Observe(Game game){
        var state=new Snapshot(this);
        try{state.Load(game);return state;}
        catch(SerializationException){state.Dispose();throw Changed();}
        catch{state.Dispose();throw;}
    }
    sealed class Snapshot:StoreObservation {
        readonly DirectStore store;
        readonly Dictionary<string,StoreDirectory> watches=new Dictionary<string,StoreDirectory>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string,string> files=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        string build,exe,library;
        string[] registration;
        internal Snapshot(DirectStore source){store=source;}
        void ObserveFile(string file){
            if(!OtherStores.Scoped(file,store.scope)||!LauncherIndex.Check(file,false)||!SteamInstall.Regular(file))throw Changed();
            var dir=Path.GetDirectoryName(file);
            if(!watches.ContainsKey(dir))watches.Add(dir,new StoreDirectory(dir));
            files[file]=SettingsSweep.Identity(file);
        }
        static string[] Values(IEnumerable<LauncherEntry> rows){
            return rows.SelectMany(r=>new[]{r.Store,r.Id,r.Root,r.Name,r.Exe,r.Build}).ToArray();
        }
        internal void Load(Game g){
            var drives=store.scope;
            if(drives==null||!OtherStores.Scoped(g.Root,drives))throw Changed();
            build=g.Launcher.Build; exe=g.Launcher.Exe;
            ObserveFile(g.Exe);
            var index=new LauncherIndex.Index(drives);
            if(store.recomp){
                library=store.library();
                if(String.IsNullOrEmpty(library))throw Changed();
                ObserveFile(library);
                if(!watches.ContainsKey(g.Root))watches.Add(g.Root,new StoreDirectory(g.Root));
                string manifest=Path.Combine(g.Root,"recomplauncher.json");
                if(Game.Exists(manifest))ObserveFile(manifest);
                index.Recomp(library,null,g.Launcher.Id);
            }else{
                ObserveFile(Path.Combine(g.Root,"goggame-"+g.Launcher.Id+".info"));
                if(!LauncherIndex.Index.GogCurrent(g))throw Changed();
                var rows=store.records(g).ToArray();
                if(!index.GogRegistration(g,rows))throw Changed();
                registration=Values(rows);
            }
            if(!index.MatchesPlay(g))throw Changed();
            if(store.recomp){
                var report=store.session(g);
                if(report!=null&&report.Fatal)throw new IOException("RecompLauncher reported a fatal error. Review the game before playing.");
            }
        }
        internal override void Check(Game g){
            if(g.Launcher.Build!=build||g.Launcher.Exe!=exe||
               (store.recomp?library!=store.library():!registration.SequenceEqual(Values(store.records(g))))||
               files.Any(pair=>SettingsSweep.Identity(pair.Key)!=pair.Value)||
               watches.Any(pair=>!pair.Value.Current))throw Changed();
        }
        public override void Dispose(){foreach(var dir in watches.Values)dir.Dispose();}
    }
    internal sealed class Command:IDisposable {
        readonly StoreDirectory watch;
        readonly string stamp,path,arguments,folder;
        internal readonly ProcessStartInfo Start;
        internal Command(DirectStore store,Game g,string route,string file){
            if(!LaunchPadApps.LocalPath(file)||!OtherStores.Scoped(file,store.scope))throw Changed();
            path=file;
            watch=new StoreDirectory(Path.GetDirectoryName(file));
            try{
                stamp=SettingsSweep.Identity(file);
                Start=LaunchPadApps.GameCommand(g,route,store.recomp?"RecompLauncher":"GOG Galaxy",file,store.scope);
                arguments=Start.Arguments; folder=Start.WorkingDirectory;
            }catch{watch.Dispose();throw;}
        }
        internal void Check(ProcessStartInfo command){
            if(command!=Start||command.UseShellExecute||command.FileName!=path||command.Arguments!=arguments||
               command.WorkingDirectory!=folder||SettingsSweep.Identity(path)!=stamp||!watch.Current)throw Changed();
        }
        public void Dispose(){watch.Dispose();}
    }
}
internal static partial class LauncherIndex {
    internal sealed partial class Index {
        // Per-title replay of inventory evidence. Never walk all launchers or
        // other installs just to start one game. Reject DLC-only GOG records.
        [DataContract] sealed class GogProduct {
            [DataMember] public string gameId {get;set;}
            [DataMember] public string rootGameId {get;set;}
        }
        internal static bool GogCurrent(Game g){
            var id=g.Launcher.Id;
            var product=RecompJson<GogProduct>(Path.Combine(g.Root,"goggame-"+id+".info"),1048576);
            return product!=null&&id==product.gameId&&id==product.rootGameId;
        }
        internal static IEnumerable<LauncherEntry> GogRecords(Game g){
            var id=g.Launcher.Id;
            foreach(var hive in new[]{RegistryHive.LocalMachine,RegistryHive.CurrentUser})
            foreach(var view in new[]{RegistryView.Registry32,RegistryView.Registry64})
            foreach(var branch in new[]{@"SOFTWARE\GOG.com\Games\",@"SOFTWARE\GOG.com\GalaxyClient\Games\"})
                using(var machine=RegistryKey.OpenBaseKey(hive,view))
                using(var game=machine.OpenSubKey(branch+id,false)){
                    if(game==null)continue;
                    string path=Value(game,"path","InstallDir","InstallLocation");
                    if(path==null)continue;
                yield return new LauncherEntry{Store="GOG",Id=id,Root=path,
                    Name=Value(game,"gameName","DisplayName","Name"),Exe=Value(game,"exe","Executable"),
                    Build=Value(game,"buildId","ver","Version")};
            }
        }
        internal bool GogRegistration(Game g,IEnumerable<LauncherEntry> records){
            string exe=null,version=null;
            foreach(var row in records){
                if(row==null||row.Id!=g.Launcher.Id||row.Store!="GOG"||!Paths.Equals(Absolute(row.Root),g.Root))return false;
                if(!String.IsNullOrEmpty(row.Exe)){
                    // Missing evidence is different from a named but unresolved executable.
                    // Keep that distinction even when this registry view is enumerated first.
                    string target=Target(g.Root,row.Exe)??("unresolved:"+row.Exe);
                    if(exe!=null&&!Paths.Equals(exe,target))return false;
                    exe=target;
                }
                if(!String.IsNullOrEmpty(row.Build)){
                    if(version!=null&&version!=row.Build)return false;
                    version=row.Build;
                }
                Registered("GOG",row.Id,row.Root,row.Name,row.Exe,row.Build);
            }
            if(entries.Count==0)Registered("GOG",g.Launcher.Id,g.Root,null,null,null);
            return true;
        }
        internal bool MatchesPlay(Game g){
            LauncherEntry current;
            if(!entries.TryGetValue(g.Root,out current)||current.Id!=g.Launcher.Id||current.Store!=g.Platform||
               !Paths.Equals(current.Exe,g.Launcher.Exe))return false;
            var install=OtherStores.Map(current);
            if(install.Key!=g.Install.Key)return false;
            if(g.HasEncore||g.ListedManaged)return true; // VerifyModified performs a full probe.
            var fresh=new Game{Install=install,Name=install.Name,AppId=install.Id,Root=install.Root,
                Inferred=true,Info=new SteamInfo{Id=install.Id,Name=install.Name,Type="Game"}};
            fresh.Inspect(true);
            if(fresh.Blocked||fresh.Incomplete||fresh.Ambiguous||fresh.UnresolvedLoader||
               fresh.ManagedSR!=g.ManagedSR||!Paths.Equals(fresh.Exe,g.Exe))return false;
            if(fresh.ManagedSR){
                string sr=fresh.At(Astral.Runtime);
                if(!SteamInstall.Regular(sr)||RuntimeSet.Hash(sr)!=RuntimeSet.ProductionHash(Astral.Runtime)||
                   !NvidiaFile.Trusted(sr))return false;
            }
            return true;
        }
    }
}
