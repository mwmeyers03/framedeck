using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

// An observation can request a fresh inspection. It cannot authorize a write.
// Never pass a mutable UI game, profile or a cached preference to the writer.
sealed class HealthRepair {
    internal enum Kind { MissingRule, SavedFG, EnableFG }
    internal readonly Kind Action;
    internal readonly string Renderer;
    readonly string gpu;
    readonly string fingerprint;
    readonly int? target;
    HealthRepair(Kind action,string file,Hardware hardware,int? fps,string setting=null){
        fingerprint=setting;
        Action=action;Renderer=file;gpu=hardware.Family.ToString();target=fps;
    }
    internal bool Matches(HealthRepair other){
        return other!=null&&Action==other.Action&&gpu==other.gpu&&target==other.target&&fingerprint==other.fingerprint&&
            String.Equals(Renderer,other.Renderer,StringComparison.OrdinalIgnoreCase);
    }
    internal static Lossless Profiles(string home,InstallWatch watch){
        return home!=null&&AdaptiveCoverage.Active(home,watch)&&File.Exists(Lossless.FileName)?
            new Lossless(Lossless.FileName):null;
    }
    internal static HealthRepair Plan(string home,InstallWatch watch,Game g,Hardware hardware,Lossless ls,bool automatic,
        Action<GameFrameSettings.Preference> observe=null){
        if(ls==null||ls.SharedBlocked||hardware.Uncertain||g.Install==null||g.Deferred||g.Desktop||
            g.Ambiguous||g.Incomplete||g.RecompCrash||g.RecompListing||g.ReviewLaunch||g.RestoreOriginals||
            g.AppId!=g.Install.Id||g.AppId!=g.Info.Id||!watch.Includes(g)||
            !String.Equals(g.Root,g.Install.Root,StringComparison.OrdinalIgnoreCase))return null;
        string path=ls.OwnedPath(g);
        if(path!=null&&!GameFrameSettings.Known(g))return null;
        bool allow=AdaptiveCoverage.Scope(home,watch,g,ls)&&!AutoInstall.Held(home,g);
        if(path==null){
            if(!allow)return null;
            string file=AdaptiveCoverage.MissingRule(home,g,hardware,ls);
            return file==null?null:new HealthRepair(Kind.MissingRule,file,hardware,null,SettingsSweep.Identity(file));
        }
        // A separate profile, wildcard or a hold always wins. Only detach one
        // exact member of our shared list after reading the actual game file.
        if(g.Exe==null||!String.Equals(path,g.Exe,StringComparison.OrdinalIgnoreCase)||
            !ls.IsShared(g)||!ls.Enabled(g)||ls.Custom(g)||ls.StaleShared(g)||ls.Overlaps(g,path))return null;
        allow=allow&&automatic&&!AutoInstall.GraphicsHeld(home,g);
        if(!allow&&(observe==null||!PreferenceAudit.Eligible(g)))return null;
        Game.CheckPath(System.IO.Path.GetDirectoryName(path));
        if(!SteamInstall.Regular(path))return null;
        var choice=GameFrameSettings.Capture(g);
        if(observe!=null)observe(choice);
        if(!allow||!GameFrameSettings.SupportsGamePath(g,hardware)||choice.ReaderIssue!=""||
            choice.State!=FgSetting.Saved&&choice.State!=FgSetting.Ready)return null;
        return new HealthRepair(choice.State==FgSetting.Saved?Kind.SavedFG:Kind.EnableFG,path,hardware,ls.OwnedTarget(g),choice.Fingerprint);
    }
    internal string Run(string home,InstallWatch watch,Game g,List<Game> inventory){
        WatchAction unused;
        return Run(home,watch,g,inventory,out unused);
    }
    internal string Run(string home,InstallWatch watch,Game g,List<Game> inventory,out WatchAction outcome){
        outcome=WatchAction.Recheck;
        var ls=Profiles(home,watch);
        if(!Matches(Plan(home,watch,g,Hardware.Current,ls,GameFrameSettings.Automatic(home))))
            return "Setup changed. Checking again automatically.";
        if(Action==Kind.MissingRule){
            if(AdaptiveCoverage.Apply(home,watch,new[]{g},inventory,new List<string>(),true,Renderer,fingerprint)!=1)
                throw new IOException("Waiting for a stable Lossless Scaling profile.");
            outcome=InstallWatch.SetupBatch.RuleResult(g,true);
            if(outcome!=WatchAction.RestoredRule)return "Rule saved. Check the renderer in Game setup.";
            return "Restored LSFG Adaptive for this game.";
        }
        GameFrameSettings.CheckRepair(g,home);
        using(var session=new Router.Session()){
            session.Pause();
            ls=Profiles(home,watch);
            GameFrameSettings.CheckRepair(g,home);
            if(!Matches(Plan(home,watch,g,Hardware.Current,ls,GameFrameSettings.Automatic(home)))||
                InstallWatch.ActiveGame(inventory.Concat(new[]{g}))||Lossless.ActiveProfileRunning())
                throw new IOException("Game or Lossless Scaling changed during the check.");
            Commit(g,home,watch,ls,delegate{
                bool retry;
                string message=GameFrameSettings.Configure(g,home,out retry,delegate{RequireChoice(g);});
                if(retry)throw new IOException(message);
            },inventory);
        }
        outcome=Action==Kind.SavedFG?WatchAction.RemovedDuplicate:WatchAction.Switched;
        return Action==Kind.SavedFG?"Kept saved DLSS FG and removed duplicate Auto Scale.":"Switched from shared LSFG to DLSS FG. Saved setting verified.";
    }
    void RequireChoice(Game g){
        if(!SameChoice(g))throw new IOException("The graphics file changed during setup.");
    }
    internal void Commit(Game g,string home,InstallWatch watch,Lossless ls,System.Action enable,List<Game> inventory=null){
        if(Action==Kind.MissingRule||!AdaptiveCoverage.Active(home,watch)||
            !Matches(Plan(home,watch,g,Hardware.Current,ls,GameFrameSettings.Automatic(home))))
            throw new IOException("The settings changed during setup.");
        g.Install.RequireCurrent(g);
        ls.Edit(g,Renderer,0,true);
        System.Action checkIdle=delegate{
            if(!AdaptiveCoverage.Active(home,watch)||!GameFrameSettings.Automatic(home)||AutoInstall.Held(home,g)||
                g.TuningPaused||inventory!=null&&InstallWatch.ActiveGame(inventory))
                throw new IOException("Game or watch settings changed. Retrying later.");
            RequireChoice(g);
            Lossless.CheckExe(g,Renderer);
        };
        ls.Save(checkIdle);
        try{
            var check=new Lossless(Lossless.FileName);
            if(!ls.MatchesRules(check)||check.Enabled(g)||check.Overlaps(g,Renderer))
                throw new IOException("Lossless Scaling filters changed during setup.");
            g.ReadProfile(check);
            RequireChoice(g);
            if(Action==Kind.EnableFG)enable();
            if(GameFrameSettings.Observe(g,home)!=FgSetting.Saved||Lossless.Active(g))
                throw new IOException("Could not verify the saved graphics setting.");
        }catch(Exception ex){
            // An already-on generator must never be paired with LSFG again.
            // Uncertain or changed state leaves the original XML backup intact.
            if(Action==Kind.EnableFG&&!Game.DiskFault(ex)&&GameFrameSettings.SupportsGamePath(g,Hardware.Current)&&
                AdaptiveCoverage.Active(home,watch)&&!AutoInstall.Held(home,g)&&!g.TuningPaused&&
                SameChoice(g)){
                g.Install.RequireCurrent(g);
                Lossless.CheckExe(g,Renderer);
                GameFrameSettings.RequireExternalClear(g);
                ls.RevertLastSave(checkIdle);
                g.ReadProfile(new Lossless(Lossless.FileName));
            }
            throw;
        }
    }
    bool SameChoice(Game g){
        var choice=GameFrameSettings.Capture(g);
        return !choice.Held&&choice.File!=null&&choice.Fingerprint==fingerprint&&choice.ReaderIssue==""&&
            choice.State==(Action==Kind.SavedFG?FgSetting.Saved:FgSetting.Ready);
    }
}

sealed partial class InstallWatch {
    Dictionary<string,HealthRepair> observations=new Dictionary<string,HealthRepair>();
    readonly Dictionary<string,HealthRepair> repairs=new Dictionary<string,HealthRepair>();
    internal bool ConfirmRepair(string key,HealthRepair plan,Dictionary<string,HealthRepair> next){
        if(plan==null)return false;
        next[key]=plan;
        HealthRepair previous;
        if(!observations.TryGetValue(key,out previous)||!plan.Matches(previous))return false;
        repairs[key]=plan;
        return true;
    }
    // Only read changed settings. Apply on the UI thread using the same
    // revision and installation checks as a user-initiated Health audit.
    int readStart;
    internal IEnumerable<Game> NextReads(List<Game> pending){
        int size=Math.Min(8,pending.Count);
        int start=readStart<pending.Count?readStart:0;
        readStart=size==pending.Count?0:(start+size)%pending.Count;
        return pending.Skip(start).Concat(pending.Take(start)).Take(size);
    }
    internal List<PreferenceAudit> ReadChanges(List<Game> inventory){
        var pending=inventory.Where(g=>PreferenceAudit.Eligible(g)&&Notice(g.Install.Key)==WatchNotice.SettingsChanged).ToList();
        if(pending.Count==0||ActiveGame(inventory))return null;
        var work=NextReads(pending).Select(g=>new PreferenceAudit(g,this)).ToList();
        foreach(var item in work){
            item.Read(System.Threading.CancellationToken.None);
            if(item.Failed&&item.Current()){
                string key=item.Game.Install.Key;
                lock(noticeGate){
                    WatchNotice current;
                    if(notices.TryGetValue(key,out current)&&current==WatchNotice.SettingsChanged)
                        notices[key]=WatchNotice.Unreadable;
                }
            }
        }
        return work;
    }
}
