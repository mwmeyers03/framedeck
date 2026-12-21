using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

// Selection and route formatting do no I/O. Policy, runtime checks, helper
// choices and dispatch remain with GamePlay and the existing Play pipeline.
abstract class StoreAdapter {
    internal abstract string Route(Game game);
    internal abstract StoreObservation Observe(Game game);

    internal static readonly StoreAdapter Steam=new SteamStore();
    internal static readonly StoreAdapter Ubisoft=new UbisoftStore(LauncherIndex.Index.UbisoftRecords);
    internal static readonly StoreAdapter Epic=new EpicStore(EpicStore.Location);

    internal static StoreAdapter For(Game game){
        if(game.Launcher==null)return Steam;
        return game.Launcher.Store=="Ubisoft"?Ubisoft:game.Launcher.Store=="Epic"?Epic:null;
    }
}

sealed class SteamStore:StoreAdapter {
    internal override string Route(Game g){
        if(g.Launcher!=null||!GamePlay.Number(g.AppId)||g.AppId=="228980"||String.IsNullOrEmpty(g.Install.FileName)||
            !String.IsNullOrEmpty(g.Info.Id)&&g.Info.Id!=g.AppId||
            !String.IsNullOrEmpty(g.Info.Type)&&!Regex.IsMatch(g.Info.Type,@"\A(game|demo)\z",RegexOptions.IgnoreCase))return null;
        return "steam://rungameid/"+g.AppId;
    }
    internal override StoreObservation Observe(Game game){game.Install.RequireCurrent(game);return null;}
}

sealed class UbisoftStore:StoreAdapter {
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

abstract class StoreObservation:IDisposable {
    internal abstract void Check(Game game);
    public abstract void Dispose();
}

// Keep one immutable selection across the background check and UI handoff.
// A matching URL alone is insufficient when a launcher moves an installation.
sealed class StoreTicket:IDisposable {
    StoreObservation observation;
    bool closed;
    public void Dispose(){
        if(closed)return;
        closed=true;
        if(observation!=null)observation.Dispose();
    }
    readonly StoreAdapter adapter;
    readonly string route,build,manifest;
    internal StoreTicket(StoreAdapter source,Game game){
        adapter=source;
        route=source.Route(game);
        build=game.Install.Key;
        manifest=game.Install.FileName;
    }
    internal void Recheck(Game game){
        if(closed||game==null||game.Install==null||game.Deferred||game.Incomplete||game.Ambiguous||
           game.Install.Id!=game.AppId||String.IsNullOrEmpty(game.Root)||
           !String.Equals(game.Root,game.Install.Root,StringComparison.OrdinalIgnoreCase)||
           game.Launcher!=null&&!String.Equals(game.Root,game.Launcher.Root,StringComparison.OrdinalIgnoreCase)||
           route==null||adapter.Route(game)!=route||manifest!=game.Install.FileName||build!=game.Install.Key)
            throw new IOException("Game selection or installation changed. Rescan with F5 and choose the game again.");
        // Some stores supply a change signal. Others must reread on each check.
        if(observation==null)observation=adapter.Observe(game);
        if(observation!=null)observation.Check(game);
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
