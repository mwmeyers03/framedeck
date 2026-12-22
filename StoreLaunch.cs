using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;
enum StoreProvider { Unknown, Steam, Ubisoft, Epic, Gog, Recomp }

// A discovery receipt lives only as long as its installation. It never substitutes
// for the provider's fresh manifest, registration, client and renderer checks.
sealed class StoreDiscovery {
    internal readonly StoreProvider Provider;
    internal readonly int Version;
    readonly string app,root,build,manifest,name;
    readonly bool registered;
    readonly string store,id,title,folder,exe,release,epic,repo,tag,expected;

    internal static StoreProvider Identify(LauncherEntry row){
        if(row==null)return StoreProvider.Steam;
        switch(row.Store){
            case "Ubisoft":return StoreProvider.Ubisoft;
            case "Epic":return StoreProvider.Epic;
            case "GOG":return StoreProvider.Gog;
            case "RecompLauncher":return StoreProvider.Recomp;
            default:return StoreProvider.Unknown;
        }
    }
    internal StoreDiscovery(SteamInstall install){
        var row=install.Launcher;
        Provider=Identify(row);Version=1;
        app=install.Id;root=install.Root;build=install.Build;manifest=install.FileName;name=install.Name;
        registered=row!=null;
        if(!registered)return;
        store=row.Store;id=row.Id;title=row.Name;folder=row.Root;exe=row.Exe;release=row.Build;
        epic=row.EpicInstall;repo=row.Repo;tag=row.Release;expected=row.Expected;
    }
    static bool PathMatches(string a,string b){
        return String.Equals(a,b,StringComparison.OrdinalIgnoreCase);
    }
    internal bool Matches(Game game){
        if(game==null||game.Install==null||app!=game.AppId||!PathMatches(root,game.Root))return false;
        if(game.StoreConflict)return false;
        var install=game.Install;
        if(app!=install.Id||build!=install.Build||name!=install.Name||
            !PathMatches(root,install.Root)||!PathMatches(manifest,install.FileName))return false;
        var row=install.Launcher;
        if(!registered)return row==null;
        return row!=null&&store==row.Store&&id==row.Id&&title==row.Name&&release==row.Build&&
            PathMatches(folder,row.Root)&&PathMatches(folder,root)&&PathMatches(exe,row.Exe)&&
            epic==row.EpicInstall&&repo==row.Repo&&tag==row.Release&&expected==row.Expected;
    }
    internal static bool Changed(Game game){
        var found=game==null||game.Install==null?null:game.Install.Discovery;
        return found!=null&&!found.Matches(game);
    }
    internal bool Supports(StoreAdapter source){
        return source!=null&&Provider!=StoreProvider.Unknown&&Provider==source.Provider&&
            Version==1&&source.ContractVersion==Version;
    }
}


// Selection and route formatting do no I/O. Policy, runtime checks, helper
// choices and dispatch remain with GamePlay and the existing Play pipeline.
abstract class StoreAdapter {
    internal abstract StoreProvider Provider { get; }
    internal abstract int ContractVersion { get; }
    internal abstract string Route(Game game);
    internal abstract StoreObservation Observe(Game game);
    // A provider may acquire the ticket's competing-registration watch inside
    // its own change window. Other providers keep their original ordering.
    internal virtual StoreObservation ObserveWithClaims(Game game,Func<StoreObservation> acquire){
        return Observe(game);
    }

    internal static readonly StoreAdapter Steam=new SteamStore();
    internal static readonly StoreAdapter Ubisoft=new UbisoftStore(LauncherIndex.Index.UbisoftRecords);
    internal static readonly StoreAdapter Epic=new EpicStore(EpicStore.Location);

    internal static StoreAdapter For(Game game){
        switch(StoreDiscovery.Identify(game.Launcher)){
            case StoreProvider.Steam:return Steam;
            case StoreProvider.Ubisoft:return Ubisoft;
            case StoreProvider.Epic:return Epic;
            default:return null;
        }
    }
    // Direct launch is a separate capability. A client route must not
    // automatically grant a scaling or settings adapter.
    internal static StoreAdapter ForPlay(Game game,string[] drives=null){
        var protocol=For(game);
        if(protocol!=null)return protocol;
        var provider=StoreDiscovery.Identify(game.Launcher);
        return provider==StoreProvider.Recomp||provider==StoreProvider.Gog?
            new DirectStore(provider==StoreProvider.Recomp,drives):null;
    }
}

sealed class SteamStore:StoreAdapter {
    internal override StoreProvider Provider { get { return StoreProvider.Steam; } }
    internal override int ContractVersion { get { return 1; } }
    internal override string Route(Game g){
        if(g.Launcher!=null||!GamePlay.Number(g.AppId)||g.AppId=="228980"||String.IsNullOrEmpty(g.Install.FileName)||
            !String.IsNullOrEmpty(g.Info.Id)&&g.Info.Id!=g.AppId||
            !String.IsNullOrEmpty(g.Info.Type)&&!Regex.IsMatch(g.Info.Type,@"\A(game|demo)\z",RegexOptions.IgnoreCase))return null;
        return "steam://rungameid/"+g.AppId;
    }
    internal override StoreObservation Observe(Game game){game.Install.RequireCurrent(game,true);return null;}
    internal override StoreObservation ObserveWithClaims(Game game,Func<StoreObservation> acquire){
        if(acquire!=null)acquire();
        return Observe(game);
    }
}

sealed class UbisoftStore:StoreAdapter {
    internal override StoreProvider Provider { get { return StoreProvider.Ubisoft; } }
    internal override int ContractVersion { get { return 1; } }
    readonly Func<LauncherEntry,IEnumerable<LauncherEntry>> records;
    internal UbisoftStore(Func<LauncherEntry,IEnumerable<LauncherEntry>> read){records=read;}
    internal override string Route(Game game){
        var a=game.Launcher;
        return a!=null&&a.Store=="Ubisoft"&&GamePlay.Number(a.Id)?"uplay://launch/"+a.Id+"/0":null;
    }
    internal override StoreObservation Observe(Game game){
        var expected=game.Launcher;
        bool found=false;
        foreach(var row in records(expected)){
            // Mirrored registrations are fine only when every view agrees.
            if(row==null||row.Store!=expected.Store||row.Id!=expected.Id||
               !String.Equals(row.Root,expected.Root,StringComparison.OrdinalIgnoreCase)||
               !String.Equals(row.Exe,expected.Exe,StringComparison.OrdinalIgnoreCase)||row.Build!=expected.Build||
               OtherStores.Map(row).Key!=game.Install.Key)
                throw new IOException("Ubisoft Connect records disagree or changed. Verify the install in Ubisoft Connect, then rescan with F5.");
            found=true;
        }
        if(!found)throw new IOException("Ubisoft Connect no longer lists this installation. Check the drive and rescan with F5.");
        return null;
    }
}

sealed class StoreDirectory : IDisposable {
    sealed class Signal:SafeHandleZeroOrMinusOneIsInvalid {
        public Signal():base(true){}
        protected override bool ReleaseHandle(){return FindCloseChangeNotification(handle);}
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern Signal FindFirstChangeNotification(string path,bool subtree,uint filter);
    [DllImport("kernel32.dll")]
    static extern bool FindCloseChangeNotification(IntPtr handle);
    [DllImport("kernel32.dll")]
    static extern uint WaitForSingleObject(Signal signal,uint timeout);
    readonly Signal signal;
    internal StoreDirectory(string path){
        if(!LauncherIndex.Check(path,true))throw Changed();
        signal=FindFirstChangeNotification(path,false,0x5f);
        if(signal.IsInvalid){signal.Dispose();throw Changed();}
    }
    static IOException Changed(){return new IOException("Cannot watch this installation. Check folder access and rescan with F5.");}
    internal bool Current {get{return !signal.IsClosed&&WaitForSingleObject(signal,0)==258;}}
    public void Dispose(){signal.Dispose();}
}

abstract class StoreObservation:IDisposable {
    internal abstract void Check(Game game);
    public abstract void Dispose();
}

// A selector is a request to look up an install, never a launch receipt.
// SteamInstall.Validate accepts only a single folder component below common.
// Root conflicts therefore need a full read in the selected library only.
// In other libraries even a pending manifest for this ID blocks dispatch.
sealed class SteamSelection {
    internal readonly string Id,FileName;
    internal SteamSelection(string id,string manifest){
        if(!GamePlay.Number(id)||String.IsNullOrEmpty(manifest)||
           Path.GetFileName(manifest)!="appmanifest_"+id+".acf")
            throw new IOException("Missing Steam installation details. Rescan with F5.");
        Id=id;FileName=manifest;
    }
    internal bool SelectDirectory(string dir){
        string path=Path.Combine(dir,"appmanifest_"+Id+".acf");
        if(String.Equals(path,FileName,StringComparison.OrdinalIgnoreCase))return true;
        try{File.GetAttributes(path);}
        catch(FileNotFoundException){return false;}
        throw new IOException("More than one Steam library has a record for this game. Finish the move in Steam and rescan with F5.");
    }
}

// Steam dispatches by ID, not path. Watch the index and probe only that ID in
// each registered, selected library on the worker. Keep signals until handoff.
sealed class SteamLaunchLibraries:StoreObservation {
    readonly List<StoreDirectory> watches=new List<StoreDirectory>();
    readonly string home;
    readonly SteamSelection selected;
    SteamLaunchLibraries(Game game){
        home=game.SteamBase;selected=new SteamSelection(game.AppId,game.Install.FileName);
    }
    internal static StoreObservation Capture(Game game,string[] drives,Action checkpoint){
        var pending=new SteamLaunchLibraries(game);
        try{
            pending.Read(drives,checkpoint);
            pending.Check(game);
            return pending;
        }catch{pending.Dispose();throw;}
    }
    static IOException Scope(){
        return new IOException("Cannot confirm the Steam library. Check Storage in Steam and selected drives in FrameDeck, then rescan with F5.");
    }
    void Read(string[] drives,Action checkpoint){
        if(String.IsNullOrEmpty(home)||drives==null||
           !drives.Any(d=>Catalog.Under(home,d))||!drives.Any(d=>Catalog.Under(selected.FileName,d)))throw Scope();
        string apps=Path.GetFullPath(Path.Combine(home,"steamapps"));
        watches.Add(new StoreDirectory(apps));
        var watch=new InstallWatch{Drives=drives};
        var folders=watch.SteamFolders(Path.Combine(apps,"common"),checkpoint,selected);
        bool found=false;
        foreach(string dir in folders){
            if(checkpoint!=null)checkpoint();
            if(!drives.Any(d=>Catalog.Under(dir,d)))throw Scope();
            if(!String.Equals(dir,apps,StringComparison.OrdinalIgnoreCase))watches.Add(new StoreDirectory(dir));
            if(selected.SelectDirectory(dir))found=true;
        }
        if(!found)throw Scope();
    }
    internal override void Check(Game game){
        if(watches.Count==0||home!=game.SteamBase||selected.Id!=game.AppId||selected.FileName!=game.Install.FileName||
           watches.Any(watch=>!watch.Current))
            throw new IOException("Steam library changed during launch. Let Steam finish, then rescan with F5.");
    }
    public override void Dispose(){
        foreach(var watch in watches)watch.Dispose();
        watches.Clear();
    }
}

// Keep one immutable selection across the background check and UI handoff.
// A matching URL alone is insufficient when a launcher moves an installation.
sealed class StoreTicket:IDisposable {
    StoreObservation observation,claims;
    readonly Func<Game,StoreObservation> observeClaims;
    bool closed;
    public void Dispose(){
        if(closed)return;
        if(client!=null)client.Dispose();
        closed=true;
        if(observation!=null)observation.Dispose();
        if(claims!=null)claims.Dispose();
    }
    readonly StoreAdapter adapter;
    readonly StoreDiscovery discovery;
    internal bool Protocol { get { return discovery!=null&&discovery.Supports(adapter)&&
        (discovery.Provider==StoreProvider.Steam||discovery.Provider==StoreProvider.Ubisoft||discovery.Provider==StoreProvider.Epic); } }
    readonly string route,build,manifest;
    internal StoreTicket(StoreAdapter source,Game game,Func<Game,StoreObservation> competitors=null){
        observeClaims=competitors;
        adapter=source;
        discovery=game.Install.Discovery;
        route=source.Route(game);
        build=game.Install.Key;
        manifest=game.Install.FileName;
    }
    void ValidateSelection(Game game){
        if(discovery==null||!discovery.Supports(adapter)||!discovery.Matches(game)||
            game.Install.Discovery==null||(game.Install.Discovery!=discovery&&(!game.Install.Discovery.Supports(adapter)||StoreDiscovery.Changed(game))))
            throw new IOException("The store record changed or could not be verified. Rescan the library before continuing.");
        if(closed||game==null||game.Install==null||game.Deferred||game.Incomplete||game.Ambiguous||
           game.Install.Id!=game.AppId||String.IsNullOrEmpty(game.Root)||
           !String.Equals(game.Root,game.Install.Root,StringComparison.OrdinalIgnoreCase)||
           game.Launcher!=null&&!String.Equals(game.Root,game.Launcher.Root,StringComparison.OrdinalIgnoreCase)||
           route==null||adapter.Route(game)!=route||manifest!=game.Install.FileName||build!=game.Install.Key)
            throw new IOException("Game selection or installation changed. Rescan with F5 and choose the game again.");
    }
    StoreObservation AcquireClaims(Game game){
        if(observeClaims==null)return null;
        if(claims==null)claims=observeClaims(game);
        if(claims==null)throw new IOException("Cannot verify the launcher registrations. Press F5 to rescan.");
        return claims;
    }
    internal void Recheck(Game game){
        ValidateSelection(game);
        // Some stores supply a change signal. Others must reread on each check.
        if(observation==null)observation=adapter.ObserveWithClaims(game,()=>AcquireClaims(game));
        if(observation!=null)observation.Check(game);
        if(observeClaims!=null)AcquireClaims(game).Check(game);
        if(!discovery.Matches(game)||!discovery.Supports(adapter)||game.Install.Discovery==null||StoreDiscovery.Changed(game))
            throw new IOException("Registration changed during verification. Rescan the library.");
    }
    DirectStore.Command client;
    internal ProcessStartInfo PrepareClient(Game game,string file){
        var direct=adapter as DirectStore;
        if(closed||direct==null||client!=null||observation==null)throw DirectStore.Changed();
        ValidateSelection(game);
        client=new DirectStore.Command(direct,game,route,file);
        return client.Start;
    }
    internal void RecheckDispatch(Game game,ProcessStartInfo command){
        Recheck(game);
        if(GamePlay.Route(game)!=route)throw new IOException("Play eligibility changed. Rescan and choose the game again.");
        if(adapter is DirectStore){
            if(client==null)throw DirectStore.Changed();
            client.Check(command);
        }else if(!Protocol||command==null||!command.UseShellExecute||command.FileName!=route||
                  command.Arguments!=""||command.WorkingDirectory!=""||command.Verb!="")
            throw new IOException("The store command changed. Select Play again.");
    }
}

internal static partial class LauncherIndex {
    internal sealed partial class Index {
        // Inspect just the requested ID. Never enumerate the library on the UI thread.
        internal static IEnumerable<LauncherEntry> UbisoftRecords(LauncherEntry expected){
            var result=new List<LauncherEntry>();
            foreach(var hive in new[]{RegistryHive.LocalMachine,RegistryHive.CurrentUser})
            foreach(var view in new[]{RegistryView.Registry32,RegistryView.Registry64}){
                LauncherEntry current;
                using(var machine=RegistryKey.OpenBaseKey(hive,view))
                using(var game=machine.OpenSubKey(@"SOFTWARE\Ubisoft\Launcher\Installs\"+expected.Id,false)){
                    if(game==null)continue;
                    var index=new Index(new[]{Path.GetPathRoot(expected.Root)});
                    var root=Absolute(Value(game,"path","InstallDir","InstallLocation"));
                    if(!Paths.Equals(root,expected.Root))result.Add(null);
                    else{
                        index.Registered("Ubisoft",expected.Id,root,Value(game,"gameName","DisplayName","Name"),
                            Value(game,"exe","Executable"),Value(game,"buildId","ver","Version"));
                        index.entries.TryGetValue(root,out current);
                        result.Add(current);
                    }
                }
            }
            return result;
        }
    }
}
