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
        if(!g.AutoScaleScope||ls==null||ls.SharedBlocked||ls.OwnedPath(g)!=null||ls.Custom(g)||!Eligible(home,g,gpu))return null;
        string exe=Renderer(g);
        if(exe==null||ls.Overlaps(g,exe)||Lossless.NewConflict(g,exe,false))return null;
        bool helper;
        var dir=Path.GetDirectoryName(exe);
        if(g.LoaderName(dir,true,out helper)!=null||g.UnresolvedLoader&&!helper)return null;
        try{GameFrameSettings.RequireExternalClear(g);}
        catch(Exception ex){if(Game.DiskFault(ex))throw;return null;}
        return exe;
    }
    internal static bool Scope(string home,InstallWatch watch,Game g,Lossless ls){
        if(watch==null||ls==null||!watch.Includes(g,true)||g.Deferred||
            String.IsNullOrEmpty(g.AppId)||!g.AppId.All(Char.IsDigit)||g.TuningPaused)return false;
        return !AutoInstall.Held(home,g)||AutoInstall.AllowsScaling(home,g,ls.OwnedPath(g));
    }
    internal static int Apply(string home,InstallWatch watch,IEnumerable<Game> selected,List<Game> inventory,List<string> notes,bool background=false){
        if(!Active(home,watch)||!File.Exists(Lossless.FileName))return 0;
        var ls=new Lossless(Lossless.FileName);
        var todo=new Dictionary<Game,string>();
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
            if(file!=null)todo.Add(g,file);
        }
        var display=DisplayTarget.Primary(false);
        bool compact=!background&&display.Known&&ls.GroupIdentical(selected,display.Target)>0;
        if(todo.Count==0&&!compact)return 0;
        if(!display.Known||ScalingApp.Pending||InstallWatch.ActiveGame(inventory.Concat(todo.Keys))||Lossless.ActiveProfileRunning())
            throw new IOException("Waiting for the display, games and Lossless Scaling to settle.");
        var stores=todo.Keys.Any(g=>g.Launcher!=null)?OtherStores.Read(Deck.DefaultRoot(),watch.Drives):new List<SteamInstall>();
        using(var session=new Router.Session()){
            session.Pause();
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
                    if(Candidate(home,g,Hardware.Current,ls)!=pair.Value)continue;
                    ls.EditSelected(g,pair.Value,target);
                    added.Add(g);
                }catch(Exception ex){
                    if(Game.DiskFault(ex)||background)throw;
                    notes.Add(g.Name+" · "+ex.Message);
                }
            }
            if(added.Count==0&&grouped==0)return 0;
            if(!Active(home,watch)||InstallWatch.ActiveGame(inventory.Concat(added)))throw new IOException("Game or watch settings changed. Retrying later.");
            ls.Save();
            var check=new Lossless(Lossless.FileName);
            foreach(var g in added){
                if(check.OwnedTarget(g)!=target||check.OwnedPath(g)!=todo[g]||!check.Enabled(g))
                    throw new IOException("Could not verify the new Auto Scale profile.");
                g.ReadProfile(check);
                g.Decision="LSFG Adaptive configured.";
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
        return Auto(defaults)||profiles.Elements("Profile").Skip(1).Any(p=>p!=own&&
            (Match(p,g)||Equal(Value(p,"Title"),Title(g))||FilterMatches(Value(p,"Path"),exe)));
    }
}
