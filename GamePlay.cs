using System;
using System.IO;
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
    bool cancelled,finished;
    internal LaunchCheck(int source,Game game){page=source;selected=game;}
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
    static bool Number(string value){
        uint id;
        return value!=null&&Regex.IsMatch(value,@"\A[1-9][0-9]{0,9}\z")&&UInt32.TryParse(value,out id);
    }
    // No disk reads here. The game hero and quick finder use this while rendering.
    internal static string Route(Game g){
        if(g==null||g.Install==null||g.Deferred||g.Ambiguous||g.Incomplete||g.Desktop||g.RecompListing||
           String.IsNullOrEmpty(g.Root)||g.Install.Id!=g.AppId||String.IsNullOrEmpty(g.AppId)||
           !String.Equals(g.Root,g.Install.Root,StringComparison.OrdinalIgnoreCase))return null;
        if(g.ReviewLaunch)return null;
        var entry=g.Launcher;
        if(entry==null){
            if(!Number(g.AppId)||g.AppId=="228980"||String.IsNullOrEmpty(g.Install.FileName)||
               !String.IsNullOrEmpty(g.Info.Id)&&g.Info.Id!=g.AppId||
               !String.IsNullOrEmpty(g.Info.Type)&&!Regex.IsMatch(g.Info.Type,@"\A(game|demo)\z",RegexOptions.IgnoreCase))return null;
            return "steam://rungameid/"+g.AppId;
        }
        // Non-Steam AppId is a synthetic key for local history, never a store ID.
        if(!String.Equals(g.Root,entry.Root,StringComparison.OrdinalIgnoreCase))return null;
        if(entry.Store=="Ubisoft"&&Number(entry.Id))return "uplay://launch/"+entry.Id+"/0";
        if(entry.Store=="Epic"&&Regex.IsMatch(entry.Id??"",@"\A[A-Za-z0-9][A-Za-z0-9_.-]{0,127}\z"))
            return "com.epicgames.launcher://apps/"+entry.Id+"?action=launch&silent=true";
        return null;
    }
    internal static string Verify(Game g){
        string url=Route(g);
        if(url==null)throw new IOException("No verified game launch record. Rescan the library with F5.");
        if(g.Launcher==null)g.Install.RequireCurrent(g);
        else if(!LauncherIndex.Index.CurrentForPlay(g.Launcher))
            throw new IOException("The launcher installation changed. Rescan the library with F5.");
        if(!g.HasEncore&&RuntimeSet.Active(g))
            throw new IOException("Unfinished graphics update. Choose Restore originals before playing.");
        if(g.HasEncore!=Encore.Managed(g)||!g.HasEncore&&g.ListedManaged!=Package.Managed(g))
            throw new IOException("The installed mod changed. Rescan the library with F5.");
        if(g.HasEncore||g.ListedManaged)VerifyModified(g);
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
    internal static void VerifyModified(Game g){
        var fresh=new Game{Install=g.Install,Name=g.Name,AppId=g.AppId,Library=g.Library,Root=g.Root,
            SteamBase=g.SteamBase,Watched=g.Watched};
        if(g.Launcher==null){
            fresh.Info=g.Info;
            InstallWatch.RequireEvidence(fresh); // replaces Info with freshly read Steam metadata
            fresh.BindLayout();
        }else{
            fresh.Inferred=true;
            fresh.Info=new SteamInfo{Id=g.AppId,Name=g.Name,Type="Game"};
        }
        fresh.Inspect(true);
        if(fresh.Blocked||fresh.Info.Protected)throw new IOException("Protection detected. Review the mod before playing.");
        if(fresh.Incomplete||!fresh.Info.Eligible||!Hardware.Current.Legacy||
           fresh.Exe==null||!String.Equals(fresh.Exe,g.Exe,StringComparison.OrdinalIgnoreCase)||
           fresh.HasEncore!=g.HasEncore||(g.HasEncore?!Deck.VerifiedEncore(fresh):!fresh.CanChange||fresh.Current!=g.Current))
            throw new IOException("The mod, GPU or game eligibility changed. Press F5 and review the installation before playing.");
    }
}

internal static partial class LauncherIndex {
    internal sealed partial class Index {
        internal static bool EpicCurrent(LauncherEntry a,string folder){
            string root=Absolute(a.Root);
            if(root==null||a.Store!="Epic")return false;
            var index=new Index(new[]{Path.GetDirectoryName(folder),Path.GetDirectoryName(root)});
            index.Manifests(folder);
            LauncherEntry current;
            return !index.incomplete.Contains(root)&&index.entries.TryGetValue(root,out current)&&current.Id==a.Id&&current.Build==a.Build;
        }
        // Recheck just this store, without scanning other libraries or launching the executable.
        internal static bool CurrentForPlay(LauncherEntry a){
            string root=Absolute(a.Root);
            if(root==null||!Check(root,true))return false;
            if(a.Store=="Epic"){
                string data=Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData,Environment.SpecialFolderOption.DoNotVerify);
                if(String.IsNullOrEmpty(data))return false;
                return EpicCurrent(a,Path.Combine(data,@"Epic\EpicGamesLauncher\Data\Manifests"));
            }
            if(a.Store!="Ubisoft")return false;
            foreach(var hive in new[]{RegistryHive.LocalMachine,RegistryHive.CurrentUser})
            foreach(var view in new[]{RegistryView.Registry32,RegistryView.Registry64}){
                using(var machine=RegistryKey.OpenBaseKey(hive,view))
                using(var game=machine.OpenSubKey(@"SOFTWARE\Ubisoft\Launcher\Installs\"+a.Id,false)){
                    if(game!=null&&Paths.Equals(Absolute(Value(game,"path","InstallDir","InstallLocation")),root))return true;
                }
            }
            return false;
        }
    }
}
