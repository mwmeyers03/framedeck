using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

// This opt-in writes only Lossless Scaling's per-game Auto Scale rules. It never
// grants the mod installer, telemetry or renderer learner any extra permissions.
static class AdaptiveCoverage {
    const string FileKey="auto-lsfg-all-v1.txt";
    const string Choice="Adaptive external profiles including online games v1";
    internal static bool Enabled(string home){return ScalingApp.Enabled(home,FileKey,Choice);}
    internal static void Set(string home,bool on){ScalingApp.Set(home,on,FileKey,Choice);}
    internal static bool Active(string home,InstallWatch watch){
        if(watch==null||!Enabled(home)||!AutoInstall.Full(home))return false;
        var saved=InstallWatch.Load(home);
        return saved!=null&&saved.Other==watch.Other&&watch.Drives.SequenceEqual(saved.Drives);
    }
    static string Key(string name){return Regex.Replace(name.ToLowerInvariant(),"[^a-z0-9]","");}
    internal static string Renderer(Game g){
        var options=g.RendererOptions();
        if(g.IsLantern&&!g.Learned)return null;
        if(g.Launcher!=null&&!g.ExternalTarget&&new[]{"Local","Shortcut","Xbox"}.Contains(g.Platform))return null;
        if(g.Exe!=null&&options.Contains(g.Exe,StringComparer.OrdinalIgnoreCase))return g.Exe;
        var launches=options.Where(p=>g.Info.LaunchFiles.Any(f=>{
            string file=f.Replace('/','\\');
            if(file.StartsWith(@".\"))file=file.Substring(2);
            return String.Equals(file,p.Substring(g.Root.Length+1),StringComparison.OrdinalIgnoreCase);
        })).ToList();
        if(launches.Count==1)return launches[0];
        if(launches.Count>1){
            var title=Key(g.Name);
            var named=launches.Where(p=>title.Length>=4&&Key(Path.GetFileNameWithoutExtension(p))==title).ToArray();
            if(named.Length==1)return named[0];
        }
        return g.SuggestedRenderer();
    }
    internal static bool Eligible(string home,Game g,Hardware gpu){
        return !g.BrowseOnly&&g.CanSelectExternal&&!g.RestoreOriginals&&
            (String.Equals(g.Info.Type,"Game",StringComparison.OrdinalIgnoreCase)||String.Equals(g.Info.Type,"Demo",StringComparison.OrdinalIgnoreCase))&&
            !gpu.AvoidExternal(g)&&!(g.FoundFG&&!g.Blocked&&!g.Info.Protected&&(g.EncoreReady||g.Ready&&Encore.Candidate(g)||RuntimeSet.UpgradeCandidate(g)&&!AutoInstall.ExternalOnly(home))&&g.Info.Eligible)&&
            !g.TuningPaused&&!AutoInstall.Held(home,g)&&g.GenerationClear()&&!RuntimeSet.Active(g);
    }
    internal static string Candidate(string home,Game g,Hardware gpu,Lossless ls){
        return g.AutoScaleScope?MissingRule(home,g,gpu,ls):null;
    }
    internal static string MissingRule(string home,Game g,Hardware gpu,Lossless ls){
        if(ls==null||ls.SharedBlocked||ls.OwnedPath(g)!=null||ls.Custom(g)||ls.StaleShared(g)||!g.CanSelectExternal)return null;
        Game.CheckPath(g.Root);
        string exe=Renderer(g);
        if(exe==null||ls.Overlaps(g,exe))return null;
        return ClearForScaling(home,g,gpu,exe)?exe:null;
    }
    // Safe to run again under the settings.xml lock. Never reopen that
    // profile here, and never treat a previously scanned renderer as proof.
    static bool ClearForScaling(string home,Game g,Hardware gpu,string exe){
        Game.CheckPath(Path.GetDirectoryName(exe));
        return SteamInstall.Regular(exe)&&Eligible(home,g,gpu)&&ExternalClear(g,exe,false);
    }
    // Automatic additions can include protected games by explicit opt-in.
    // A failed offline switch must still be offline-safe at rollback.
    internal static bool ExternalClear(Game g,string exe,bool checkProtection){
        if(Lossless.NewConflict(g,exe,checkProtection))return false;
        bool helper;
        var dir=Path.GetDirectoryName(exe);
        if(g.LoaderName(dir,true,out helper)!=null||g.UnresolvedLoader&&!helper)return false;
        try{GameFrameSettings.RequireExternalClear(g);}
        catch(Exception ex){if(Game.DiskFault(ex))throw;return false;}
        return true;
    }
    internal static void VerifyAddition(string home,InstallWatch watch,Game g,Lossless proposed,string exe,string identity){
        if(g.Launcher==null)g.Install.RequireCurrent(g);
        else if(OtherStores.Map(g.Launcher).Key!=g.Install.Key)throw new IOException("Launcher build changed before saving.");
        if(!Scope(home,watch,g,proposed)||AutoInstall.Held(home,g)||
            !String.Equals(exe,proposed.OwnedPath(g),StringComparison.OrdinalIgnoreCase)||
            SettingsSweep.Identity(exe)!=identity||!Game.X64(exe,false)&&!Game.X86(exe)||
            !ClearForScaling(home,g,Hardware.Current,exe))
            throw new IOException("Automatic setup or generation settings changed before saving.");
        Lossless.CheckExe(g,exe);
    }
    // A watch repair names exactly one renderer. Keep its file stable from
    // the final validation through XML write and readback, without holding
    // files during discovery, helper shutdown or ordinary batch setup.
    internal static void SaveRules(Lossless ls,string repairRenderer,Action validate){
        using(repairRenderer==null?null:HealthRepair.HoldRenderer(repairRenderer))
            ls.Save(validate);
    }
    internal static bool Scope(string home,InstallWatch watch,Game g,Lossless ls){
        if(watch==null||ls==null||!watch.Includes(g,true)||g.Deferred||
            String.IsNullOrEmpty(g.AppId)||!g.AppId.All(Char.IsDigit)||g.TuningPaused)return false;
        return !AutoInstall.Held(home,g)||AutoInstall.AllowsScaling(home,g,ls.OwnedPath(g));
    }
    // Folding identical profiles is optional housekeeping. Do not restart
    // an open helper solely for this, even during a foreground library scan.
    internal static bool GroupNow(bool background,bool known,Func<bool> running){
        return !background&&known&&!running();
    }
    internal static int Apply(string home,InstallWatch watch,IEnumerable<Game> selected,List<Game> inventory,List<string> notes,bool background=false,string expectedRenderer=null,string expectedIdentity=null,InstallWatch.SetupBatch batch=null){
        if(!Active(home,watch)||!File.Exists(Lossless.FileName))return 0;
        // Use the exact-path index only for the read-only planning pass.
        // All writes below re-open the current settings and recheck each addition.
        var ls=Lossless.Survey(Lossless.FileName);
        var todo=new Dictionary<Game,string>();
        var identities=new Dictionary<Game,string>();
        foreach(var g in selected){
            bool previous=g.AutoScaleScope;
            g.AutoScaleScope=Scope(home,watch,g,ls);
            if(!g.AutoScaleScope){
                if(previous)g.ReadProfile(ls);
                continue;
            }
            if(g.External!=""||ls.OwnedPath(g)!=null){
                if(!previous||g.Scaling==null||!g.Scaling.Ready)g.ReadProfile(ls);
                continue;
            }
            var file=Candidate(home,g,Hardware.Current,ls);
            if(file!=null&&(expectedRenderer==null||String.Equals(file,expectedRenderer,StringComparison.OrdinalIgnoreCase))){
                var identity=SettingsSweep.Identity(file);
                if(expectedIdentity!=null&&expectedIdentity!=identity)continue;
                identities.Add(g,identity);
                todo.Add(g,file);
            }
        }
#if FRAMEDECK_TEST
        var display=new DisplayTarget("Fixture","Test",2560,1440,240);
#else
        var display=DisplayTarget.Primary(false);
#endif
        bool compact=GroupNow(background,display.Known,()=>Lossless.Running("LosslessScaling"))&&
            ls.WouldGroup(selected,display.Target);
        if(todo.Count==0&&!compact)return 0;
        if(!display.Known||ScalingApp.Pending||InstallWatch.ActiveGame(inventory.Concat(todo.Keys))||Lossless.ActiveProfileRunning())
            throw new IOException("Waiting for the display, games and Lossless Scaling to settle.");
        using(var session=new Router.Session()){
            // If a helper appeared after the initial check, the normal save
            // guard will defer grouping. Never ask it to exit for grouping.
            if(todo.Count!=0)session.Pause();
            var stores=todo.Keys.Any(g=>g.Launcher!=null)?OtherStores.Read(Deck.DefaultRoot(),watch.Drives):new List<SteamInstall>();
            ls=new Lossless(Lossless.FileName);
            int grouped=compact?ls.GroupIdentical(selected,display.Target):0;
            int target=ls.SharedTarget(display.Target);
            var added=new List<Game>();
            foreach(var pair in todo){
                var g=pair.Key;
                try{
                    if(g.Launcher==null)g.Install.RequireCurrent(g);
                    else if(stores.Count(e=>e.Id==g.AppId)!=1||!stores.Any(e=>e.Key==g.Install.Key&&String.Equals(e.Root,g.Root,StringComparison.OrdinalIgnoreCase)))
                        throw new IOException("Launcher record changed.");
                    if(!Scope(home,watch,g,ls)||Candidate(home,g,Hardware.Current,ls)!=pair.Value)continue;
                    ls.EditSelected(g,pair.Value,target);
                    added.Add(g);
                }catch(Exception ex){
                    if(Game.DiskFault(ex)||background)throw;
                    notes.Add(g.Name+" · "+ex.Message);
                }
            }
            if(added.Count==0&&grouped==0)return 0;
            if(!Active(home,watch)||InstallWatch.ActiveGame(inventory.Concat(added)))throw new IOException("Game or watch settings changed. Retrying later.");
            SaveRules(ls,expectedRenderer,delegate{
                foreach(var g in added)VerifyAddition(home,watch,g,ls,todo[g],identities[g]);
                if(!Active(home,watch)||InstallWatch.ActiveGame(inventory.Concat(added)))
                    throw new IOException("Game or watch settings changed. Retrying later.");
            });
            var check=new Lossless(Lossless.FileName);
            foreach(var g in added){
                if(check.OwnedTarget(g)!=target||check.OwnedPath(g)!=todo[g]||!check.Enabled(g))
                    throw new IOException("Could not verify the new Auto Scale profile.");
                g.ReadProfile(check);
                g.Decision="LSFG Adaptive configured.";
                if(batch!=null)batch.Record(g,InstallWatch.SetupBatch.RuleResult(g));
            }
            if(grouped>0)notes.Add("Combined "+grouped+" identical rules into the shared games profile.");
            if(added.Count>0)notes.Add("Adaptive "+target+" FPS set for "+added.Count+" game"+(added.Count==1?"":"s")+".");
            return added.Count;
        }
    }
}

partial class Lossless {
    // LS supports * and ? filters. Resolve them without a regular-expression
    // backtracking budget per game. Never turn a wildcard into ownership.
    static bool Glob(string pattern,string text){
        if(text==null)return false;
        if(pattern.Length>512)return true; // Uncertain overlap. Preserve the rule.
        int p=0,t=0,star=-1,next=0;
        while(t<text.Length){
            if(p<pattern.Length&&pattern[p]=='*'){star=p++;next=t;}
            else if(p<pattern.Length&&(pattern[p]=='?'||
                Char.ToUpperInvariant(pattern[p])==Char.ToUpperInvariant(text[t]))){p++;t++;}
            else if(star>=0){p=star+1;t=++next;}
            else return false;
        }
        while(p<pattern.Length&&pattern[p]=='*')p++;
        return p==pattern.Length;
    }
    internal static bool FilterMatches(string raw,string exe){
        if(String.IsNullOrEmpty(exe))return false;
        foreach(var item in raw.Split(';')){
            string pattern=item.Trim().Trim('"').Replace('/','\\');
            if(pattern=="")continue;
            string file=pattern.Contains("\\")?exe:Path.GetFileName(exe);
            if(Equal(pattern,file)||pattern.IndexOfAny(new[]{'*','?'})>=0&&Glob(pattern,file))return true;
        }
        return false;
    }
    internal bool Overlaps(Game g,string exe){
        var own=Own(g);
        return Auto(defaults)||ForGame(g,exe).Any(p=>p!=own&&
            (Match(p,g)||Equal(Value(p,"Title"),Title(g))||FilterMatches(Value(p,"Path"),exe)));
    }
}
