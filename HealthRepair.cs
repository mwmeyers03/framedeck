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
    readonly string fingerprint,rendererIdentity,rendererDigest;
    readonly int? target;
    HealthRepair(Kind action,string file,Hardware hardware,int? fps,string setting=null){
        fingerprint=setting;rendererIdentity=SettingsSweep.Identity(file);
        Action=action;Renderer=file;gpu=hardware.Family.ToString();target=fps;
    }
    HealthRepair(HealthRepair candidate,string digest){
        Action=candidate.Action;Renderer=candidate.Renderer;gpu=candidate.gpu;target=candidate.target;
        fingerprint=candidate.fingerprint;rendererIdentity=candidate.rendererIdentity;rendererDigest=digest;
    }
    internal bool Matches(HealthRepair other){
        return SameCandidate(other)&&rendererDigest==other.rendererDigest;
    }
    internal bool SameCandidate(HealthRepair other){
        return other!=null&&Action==other.Action&&gpu==other.gpu&&target==other.target&&fingerprint==other.fingerprint&&
            rendererIdentity==other.rendererIdentity&&String.Equals(Renderer,other.Renderer,StringComparison.OrdinalIgnoreCase);
    }
    internal static Lossless Profiles(string home,InstallWatch watch){
        return home!=null&&AdaptiveCoverage.Active(home,watch)&&File.Exists(Lossless.FileName)?
            new Lossless(Lossless.FileName):null;
    }
    internal static HealthRepair Candidate(string home,InstallWatch watch,Game g,Hardware hardware,Lossless ls,bool automatic,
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
            return file==null?null:new HealthRepair(Kind.MissingRule,file,hardware,null);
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
        if(!SameCandidate(Candidate(home,watch,g,Hardware.Current,ls,GameFrameSettings.Automatic(home))))
            return "Setup changed. Checking again automatically.";
        if(Action==Kind.MissingRule){
            // Pin the first sighting through the whole profile transaction.
            // A valid PE header, file ID and timestamps cannot prove equal bytes.
            if(rendererDigest==null)throw new IOException("Missing game executable proof.");
            RequireIdle(inventory);
            Lossless.RequireProfileIdle();
            using(var stream=HoldRenderer(Renderer)){
                VerifyRenderer(stream);
                RequireIdle(inventory);
                    if(AdaptiveCoverage.Apply(home,watch,new[]{g},inventory,new List<string>(),true,Renderer,rendererIdentity)!=1)
                        throw new IOException("Waiting for a stable Lossless Scaling profile.");
            }
            outcome=InstallWatch.SetupBatch.RuleResult(g,true);
            if(outcome!=WatchAction.RestoredRule)return "Rule saved. Check the renderer in Game setup.";
            return "Restored LSFG Adaptive for this game.";
        }
        Commit(g,home,watch,null,delegate{
            GameFrameSettings.CheckRepair(g,home);
            Lossless.RequireProfileIdle();
            GameFrameSettings.CheckRepair(g,home);
            if(InstallWatch.ActiveGame(inventory.Concat(new[]{g}))||Lossless.ActiveProfileRunning())
                throw new IOException("Game or Lossless Scaling changed during the check.");
        },delegate{
            bool retry;
            string message=GameFrameSettings.Configure(g,home,out retry,delegate{RequireChoice(g);});
            if(retry)throw new IOException(message);
        },inventory);
        outcome=Action==Kind.SavedFG?WatchAction.RemovedDuplicate:WatchAction.Switched;
        return Action==Kind.SavedFG?"Kept saved DLSS FG and removed duplicate Auto Scale.":"Switched from shared LSFG to DLSS FG. Saved setting verified.";
    }
    void RequireChoice(Game g){
        if(!SameChoice(g))throw new IOException("The graphics file changed during setup.");
    }
    // A file ID and last-write time cannot detect a same-size edit followed by
    // a timestamp restore. Deny writers and replacement from the final offline
    // check through any rollback. Never retain handles during watch polling.
    internal static FileStream HoldRenderer(string path){
        Game.CheckPath(Path.GetDirectoryName(path));
        if(!SteamInstall.Regular(path))throw new IOException("Game executable unavailable. Scan again.");
        return new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.SequentialScan);
    }
    internal const long MaxRendererBytes=128L*1024*1024;
    internal const string TooLarge="Automatic repair is limited to game executables up to 128 MiB. Review this game manually.";
    sealed class SizeLimit : IOException {internal SizeLimit():base(TooLarge){}}
    internal static WatchNotice ProofIssue(Exception ex){
        if(ex is Lossless.ProfileBusy)return WatchNotice.HelperOpen;
        return ex is SizeLimit?new WatchNotice(TooLarge):WatchNotice.Unreadable;
    }
    internal const string RendererChanged="Game executable changed since the repair preview. Scan again.";
    // Match the identity format used by SettingsSweep, using the actual
    // stream about to be hashed. Check the path separately after reading.
    internal static void RequireHeldIdentity(FileStream stream,string rendererIdentity){
        Compare.FileId id;
        if(!Compare.GetFileInformationByHandle(stream.SafeFileHandle,out id))
            throw new IOException("Cannot identify the game executable.",System.Runtime.InteropServices.Marshal.GetHRForLastWin32Error());
        if(id.volume+"/"+id.indexHigh+"/"+id.indexLow+"/"+id.created+"/"+id.written+"/"+
           id.sizeHigh+"/"+id.sizeLow+"/"+id.attributes!=rendererIdentity)throw new IOException(RendererChanged);
    }
    string Digest(FileStream stream){
        if(stream.Length>MaxRendererBytes)throw new SizeLimit();
        return RendererDigest(stream,Renderer,rendererIdentity,null);
    }
    // The same handle that supplies the bytes must also identify the reviewed file.
    internal static string RendererDigest(FileStream stream,string path,string identity,Action<int> progress){
        RequireHeldIdentity(stream,identity);
        long length=stream.Length;
        if(length<=0||stream.Position!=0)throw new IOException(RendererChanged);
        string digest;
        if(progress==null)digest=RuntimeSet.Sum(stream);
        else using(var hash=new System.Security.Cryptography.SHA256Cng()){
            // Manual review is cancellable, including for executables over the automatic limit.
            byte[] chunk=new byte[256*1024];
            long remaining=length;
            while(remaining>0){
                progress((int)(100.0*(length-remaining)/length));
                int count=stream.Read(chunk,0,(int)Math.Min(remaining,chunk.Length));
                if(count<=0)throw new IOException(RendererChanged);
                hash.TransformBlock(chunk,0,count,null,0);
                remaining-=count;
            }
            hash.TransformFinalBlock(chunk,0,0);
            digest=BitConverter.ToString(hash.Hash).Replace("-","");
            progress(100);
        }
        if(stream.Position!=length||stream.Length!=length||SettingsSweep.Identity(path)!=identity)
            throw new IOException(RendererChanged);
        RequireHeldIdentity(stream,identity);
        return digest;
    }
    void VerifyRenderer(FileStream stream){
        if(Digest(stream)!=rendererDigest)throw new IOException(RendererChanged);
    }
    void RequireIdle(List<Game> inventory){
        if(inventory!=null&&InstallWatch.ActiveGame(inventory)||Lossless.ActiveProfileRunning()||
            Lossless.Running(Path.GetFileNameWithoutExtension(Renderer)))
            throw new IOException("Waiting for the game or active scaling to close.");
    }
    // Bound the first observation to one idle repair candidate per sweep.
    // The second sweep retains this immutable proof, never a new baseline.
    internal HealthRepair Plan(List<Game> inventory){
        Lossless.RequireProfileIdle();
        RequireIdle(inventory);
        using(var stream=HoldRenderer(Renderer))return new HealthRepair(this,Digest(stream));
    }
    internal void Commit(Game g,string home,InstallWatch watch,Lossless ls,System.Action validate,System.Action enable,List<Game> inventory=null){
        if(Action==Kind.MissingRule||rendererDigest==null)throw new IOException("Missing game executable proof.");
        RequireIdle(inventory);
        using(var stream=HoldRenderer(Renderer)){
            VerifyRenderer(stream);
            RequireIdle(inventory);
            validate();
            CommitHeld(g,home,watch,ls??Profiles(home,watch),enable,inventory);
        }
    }
    void CommitHeld(Game g,string home,InstallWatch watch,Lossless ls,System.Action enable,List<Game> inventory){
        if(Action==Kind.MissingRule||!AdaptiveCoverage.Active(home,watch)||
            !SameCandidate(Candidate(home,watch,g,Hardware.Current,ls,GameFrameSettings.Automatic(home))))
            throw new IOException("The settings changed during setup.");
        g.Install.RequireCurrent(g);
        ls.Edit(g,Renderer,0,true);
        System.Action checkIdle=delegate{
            if(!AdaptiveCoverage.Active(home,watch)||!GameFrameSettings.Automatic(home)||AutoInstall.Held(home,g)||
                g.TuningPaused||inventory!=null&&InstallWatch.ActiveGame(inventory))
                throw new IOException("Game or watch settings changed. Retrying later.");
            RequireChoice(g);
            Lossless.CheckExe(g,Renderer);
            if(SettingsSweep.Identity(Renderer)!=rendererIdentity)
                throw new IOException("Game executable changed during setup. Scan again.");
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
                // Restoring this filter enables a generator. Recheck the build
                // and competing files under the same lock as the XML write.
                ls.RevertLastSave(delegate{
                    g.Install.RequireCurrent(g);
                    checkIdle();
                    if(!g.GenerationClear()||RuntimeSet.Active(g)||!AdaptiveCoverage.ExternalClear(g,Renderer,true))
                        throw new IOException("Review frame generation before restoring Auto Scale. The original profile backup was kept.");
                });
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
    string lastProof;
    // Rotate by build key. A permanently locked or oversized file must
    // neither monopolize the read budget nor trigger another setup route.
    internal string NextProof(IEnumerable<string> keys){
        var order=keys.OrderBy(k=>k,StringComparer.Ordinal).ToArray();
        return lastProof=order.FirstOrDefault(k=>String.CompareOrdinal(k,lastProof)>0)??order.FirstOrDefault();
    }
    void ObserveOne(Dictionary<string,HealthRepair> pending,Dictionary<string,HealthRepair> next,
        List<Game> inventory,Dictionary<string,WatchNotice> findings){
        // A confirmed shared repair already needs a full read in Scan.
        if(pending.Count==0||repairs.Count!=0)return;
        var key=NextProof(pending.Keys);
        try{next[key]=pending[key].Plan(inventory);}
        catch(Exception ex){
            if(Game.DiskFault(ex))throw;
            findings[key]=HealthRepair.ProofIssue(ex);
        }
    }
    bool ConfirmRepair(string key,HealthRepair candidate,Dictionary<string,HealthRepair> next,
        Dictionary<string,HealthRepair> pending){
        if(candidate==null)return false;
        HealthRepair previous;
        if(observations.TryGetValue(key,out previous)&&candidate.SameCandidate(previous)){
            next[key]=repairs[key]=previous;
            return true;
        }
        pending[key]=candidate;

        return false;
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
