using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Diagnostics;

// The first snapshot is inventory, never an install request. Only a completed,
// stable build or a previously missed, opted-in FG candidate can enter the queue.
sealed partial class InstallWatch {
    const string Consent="FrameDeck 14 / new Steam builds / offline Encore or external LSFG";
    const string All="FrameDeck 15 / Steam plus verified external games / offline Encore or external LSFG";
    internal bool Other;
    const string Book="steam-watch-v14.txt";
    internal string[] Drives;
    internal HashSet<string> Done=new HashSet<string>();
    internal string Status="Waiting for new Steam games.";
    readonly HashSet<string> prior=new HashSet<string>();
    internal bool AwaitingConfirmation {get;private set;}
    internal DateTime ConfirmationDue(DateTime now,DateTime scheduled,bool occupied){
        var sooner=now.AddSeconds(4);
        return AwaitingConfirmation&&!occupied&&scheduled>sooner?sooner:scheduled;
    }
    readonly Dictionary<string,int> attempts=new Dictionary<string,int>();
    readonly Dictionary<string,DateTime> backoff=new Dictionary<string,DateTime>();
    internal bool HasDeferred {get{return backoff.Count!=0;}}
    internal SteamInstall Next(IEnumerable<SteamInstall> queue){
        return queue.OrderBy(x=>attempts.ContainsKey(x.Key)?attempts[x.Key]:0).First();
    }
    internal void Retry(string key,string message=null){
        int count;attempts.TryGetValue(key,out count);
        attempts[key]=Math.Min(5,count+1);
        if(count>=4)backoff[key]=DateTime.UtcNow.AddMinutes(15);
        DateTime until;backoff.TryGetValue(key,out until);
        lock(noticeGate){
            notices[key]=new WatchNotice(WatchNotice.Reason(message),until);
            RecordResult(key,WatchAction.Retry,message);
        }
    }

    internal bool Includes(Game g,bool allowQueued=false){
        return g!=null&&!g.StoreConflict&&!g.BrowseOnly&&(g.Launcher==null||Other)&&(g.Install!=null||allowQueued&&g.QueuedForScaling!=null)&&
            g.Root!=null&&Drives.Any(d=>Catalog.Under(g.Root,d))&&
            (g.Launcher==null||g.Install.Root!=null&&Notice(g.Install.Key)!=WatchNotice.StoreConflict);
    }
    internal static bool Allowed(string home,Game g){
        var watch=Load(home);
        return watch!=null&&watch.Includes(g);
    }
    internal static InstallWatch Enable(string home,string steamCommon,IEnumerable<string> selected,AutoInstall.Preference policy){
        if(!policy.Full||!policy.Matches(home))throw new IOException("Automatic setup changed. Review Game watch before enabling.");
        string zip=policy.Zip;
        if(!policy.External){
            if(zip==null)throw new IOException("Select the verified Encore package first.");
            Encore.CheckZip(zip);
        }
        var roots=selected.Select(x=>x.ToUpperInvariant()).Distinct().ToArray();
        if(!roots.Any(d=>Catalog.Under(steamCommon,d))||roots.Any(d=>!Regex.IsMatch(d,@"^[A-Z]:\\$")||new DriveInfo(d).DriveType!=DriveType.Fixed))
            throw new IOException("Select the primary Steam drive and local fixed drives only.");
        var w=new InstallWatch{Drives=roots};
        CheckLedger(home);
        var exclusions=Path.Combine(home,Excluded);
        using(var blocked=OpenBookFile(exclusions)){
            if(!ApplyExclusions(roots,exclusions,blocked).SequenceEqual(roots))
                throw new IOException("Choose drives included in Manage libraries.");
            ConfirmMissing(exclusions,blocked);
        }
        var snapshot=w.Snapshot(steamCommon);
        foreach(var entry in snapshot)w.Done.Add(entry.Key);
        w.Status="Watching for new builds. "+w.Done.Count+" complete installs recorded without changes.";
        if(!policy.Matches(home))throw new IOException("Automatic setup changed. Check the setting and try again.");
        w.Save(home);return w;
    }
    static string SteamRoot(string common){return Path.GetFullPath(Path.Combine(common,@"..\.."));}
    internal HashSet<string> SteamFolders(string common,Action checkpoint,SteamSelection selected=null){
        if(checkpoint!=null)checkpoint();
        if(!Drives.Any(d=>Catalog.Under(common,d)))throw new IOException("Primary Steam library excluded.");
        var apps=Directory.GetParent(common).FullName;
        Game.CheckPath(apps);
        var folders=new HashSet<string>(StringComparer.OrdinalIgnoreCase){apps};
        var index=Path.Combine(apps,"libraryfolders.vdf");
        if(!SteamInstall.Regular(index))throw new IOException("Waiting for the Steam library index.");
        if(selected!=null&&new FileInfo(index).Length>1048576)throw new IOException("Steam library index too large to verify. Check Steam Storage and rescan with F5.");
        {
            int depth=0;bool primary=false;
            string key=selected==null?null:"\""+selected.Id+"\"";
            bool owner=false,hasPath=false;
            foreach(var line in File.ReadLines(index)){
                if(line.Trim()=="{")depth++;
                if(line.Trim()=="}"&&--depth<0)throw new IOException("Incomplete Steam library index.");
                if(selected!=null){
                    if(depth<2)owner=hasPath=false;
                    if(depth>=3&&!owner&&line.TrimStart().StartsWith(key,StringComparison.Ordinal))
                        throw new IOException("Steam lists this game in a different library. Finish the move and rescan with F5.");
                }
                var m=Regex.Match(line,"^\\s*\"path\"\\s+\"([^\"]+)\"\\s*$");
                if(selected!=null&&line.TrimStart().StartsWith("\"path\"",StringComparison.OrdinalIgnoreCase)){
                    if(!m.Success||depth!=2||hasPath)throw new IOException("Cannot verify Steam Storage. Refresh Steam and rescan with F5.");
                    hasPath=true;
                }
                if(!m.Success)continue;
                var root=m.Groups[1].Value.Replace(@"\\",@"\");
                if(selected!=null&&!Regex.IsMatch(root,@"^[A-Za-z]:\\"))throw new IOException("Steam library path is invalid. Check Steam Storage and rescan with F5.");
                if(!Regex.IsMatch(root,@"^[A-Za-z]:\\")||!Drives.Any(d=>Catalog.Under(root,d)))continue;
                var appDir=Path.GetFullPath(Path.Combine(root,"steamapps"));
                if(selected!=null)owner=String.Equals(appDir,Path.GetDirectoryName(selected.FileName),StringComparison.OrdinalIgnoreCase);
                if(String.Equals(appDir,apps,StringComparison.OrdinalIgnoreCase))primary=true;
                folders.Add(appDir);
                if(selected!=null&&folders.Count>64)throw new IOException("Too many Steam libraries to verify. Check Steam Storage and rescan with F5.");
            }
            if(depth!=0||!primary)throw new IOException("Incomplete Steam library index.");
        }
        return folders;
    }

    internal List<SteamInstall> Snapshot(string common,List<Game> notices=null,Action checkpoint=null){
        var result=ReadSteam(common,checkpoint,null);
        if(Other)result.AddRange(OtherStores.Read(common,Drives,notices));
        return result;
    }

    internal List<SteamInstall> ReadSteam(string common,Action checkpoint,SteamSelection selected){
        var folders=SteamFolders(common,checkpoint,selected);
        var result=new List<SteamInstall>();
        foreach(var dir in folders){
            if(checkpoint!=null)checkpoint();
            if(!Drives.Any(d=>Catalog.Under(dir,d))||new DriveInfo(Path.GetPathRoot(dir)).DriveType!=DriveType.Fixed)
                throw new IOException("Unsupported Steam library drive.");
            Game.CheckPath(dir);
            if(selected!=null&&!selected.SelectDirectory(dir))continue;
            foreach(var entry in SteamInstall.InspectBatch(dir,Directory.GetFiles(dir,"appmanifest_*.acf"),false,false,checkpoint)){
                if(entry!=null)result.Add(entry);
            }
        }
        return result;
    }
    readonly HashSet<string> checkedFG=new HashSet<string>();
    internal volatile SettingsSweep LastSweep;
    readonly Lossless.SurveyCache surveyCache=new Lossless.SurveyCache();
    internal bool Revisit(string home,Game g,Dictionary<string,WatchNotice> findings=null,SettingsSweep sweep=null){
        if(!g.FoundFG||!Includes(g)||g.Deferred||!g.Info.Eligible||g.Ambiguous||g.Blocked||g.Incomplete||
            g.TuningPaused||AutoInstall.Held(home,g)||g.Install.Id!=g.AppId||g.Info.Id!=g.AppId)return false;
        if(GameFrameSettings.RouteAvailable(g,Hardware.Current)){
            // First-run files can appear only after exit. A backup records an applied choice.
            try{
                // Only the inventory poll can reuse a non-actionable result.
                // Scan calls this again with no sweep before it considers edits.
                if(sweep==null&&!GameFrameSettings.Automatic(home))return false;
                var observed=sweep==null?GameFrameSettings.Observe(g,home):sweep.Observe(LastSweep,g,home);
                if(observed==FgSetting.Ready)return true;
                if(findings!=null&&observed!=FgSetting.Unchecked&&g.FGState!=FgSetting.Unchecked&&g.FGState!=observed)
                    findings[g.Install.Key]=WatchNotice.SettingsChanged;
            }catch(Exception ex){
                if(Game.DiskFault(ex))throw;
                if(findings!=null)findings[g.Install.Key]=WatchNotice.Unreadable;
            }
            return false;
        }
        return !checkedFG.Contains(g.Install.Key)&&Hardware.Current.Legacy&&!g.HasEncore&&!g.ListedManaged&&
            !g.OtherGenerator&&!g.UnresolvedLoader&&(g.EncoreReady||g.Ready&&Encore.Candidate(g)||RuntimeSet.UpgradeCandidate(g))&&
            (g.External==""||g.Scaling!=null&&g.Scaling.Shared&&g.Scaling.Issue==""&&
                String.Equals(g.Exe,g.Scaling.File,StringComparison.OrdinalIgnoreCase));
    }
    internal List<SteamInstall> Changes(List<SteamInstall> entries,List<Game> inventory=null,string home=null){
        var duplicates=new HashSet<string>(entries.GroupBy(x=>x.Id).Where(set=>set.Count()>1).Select(set=>set.Key));
        var ambiguous=new HashSet<string>(entries.GroupBy(x=>x.Root,StringComparer.OrdinalIgnoreCase).Where(set=>set.Count()>1).Select(set=>set.Key),StringComparer.OrdinalIgnoreCase);
        var conflicts=new HashSet<string>(entries.Where(x=>x.Launcher!=null&&x.Launcher.Conflict)
            .Select(x=>x.Root),StringComparer.OrdinalIgnoreCase);
        ambiguous.UnionWith(conflicts);
        var valid=entries.Where(x=>!duplicates.Contains(x.Id)&&!ambiguous.Contains(x.Root)).ToArray();
        var current=valid.ToDictionary(x=>x.Id);
        var keys=new HashSet<string>(valid.Select(x=>x.Key));
        var findings=new Dictionary<string,WatchNotice>();
        var now=DateTime.UtcNow;
        BeginCheck(keys,now);
        // A renderer can be generated after setup or return to a previous FG mode.
        // Reconcile that listing even if this exact build was seen on a prior launch.
        var missed=new HashSet<string>();
        var consent=home==null?null:AutoInstall.Load(home);
        var sweep=new SettingsSweep(this,home,consent,now);
        Lossless profiles=null;
        try{
            if(inventory!=null&&home!=null&&AdaptiveCoverage.Active(home,this)&&File.Exists(Lossless.FileName))
                profiles=surveyCache.Read(Lossless.FileName);
            else surveyCache.Clear();
        }catch(Exception ex){surveyCache.Clear();if(Game.DiskFault(ex))throw;}
        var next=new Dictionary<string,HealthRepair>();
        var pendingProof=new Dictionary<string,HealthRepair>();
        repairs.Clear();
        bool revisit=consent!=null&&consent.Full&&(!consent.External||sweep.Automatic);
        if(inventory!=null)foreach(var g in inventory){
            if(g.Install==null||g.Install.Id==null)continue;
            if(conflicts.Contains(g.Root)){
                findings[g.Install.Key]=WatchNotice.StoreConflict;
                continue;
            }
            SteamInstall build;
            if(!current.TryGetValue(g.Install.Id,out build)){
                // A missing or unmounted registration is not proof that the conflict cleared.
                if(g.Launcher!=null&&g.Install.Root!=null&&Notice(g.Install.Key)==WatchNotice.StoreConflict)
                    findings[g.Install.Key]=WatchNotice.StoreConflict;
                continue;
            }
            string key=g.Install.Key;
            if(!keys.Contains(key)){
                if(String.Equals(build.Root,g.Install.Root,StringComparison.OrdinalIgnoreCase))
                    findings[key]=WatchNotice.BuildChanged;
                continue;
            }
            if(!Done.Contains(key)||backoff.ContainsKey(key))continue;
            if(profiles!=null){
                try{
                    var plan=HealthRepair.Candidate(home,this,g,Hardware.Current,profiles,sweep.Automatic,choice=>{
                        // A shared rule can outlive a preference change. Refresh
                        // Health even when a conflict prevents any repair.
                        if(PreferenceAudit.Eligible(g)&&!choice.Same(g.Preference))
                            findings[key]=WatchNotice.SettingsChanged;
                    });
                    if(ConfirmRepair(key,plan,next,pendingProof)&&prior.Contains(key)){
                        missed.Add(key);
                        continue;
                    }
                    if(plan!=null)continue;
                }catch(Exception ex){
                    if(Game.DiskFault(ex))throw;
                    findings[key]=WatchNotice.Unreadable;
                    continue;
                }
            }
            if(revisit&&prior.Contains(key)&&Revisit(home,g,findings,sweep))
                missed.Add(key);
        }
        ObserveOne(pendingProof,next,inventory,findings);
        observations=next;
        var due=valid.Where(x=>prior.Contains(x.Key)&&!backoff.ContainsKey(x.Key)&&(!Done.Contains(x.Key)||missed.Contains(x.Key)||
            inventory!=null&&x.Launcher!=null&&x.Launcher.Store=="RecompLauncher"&&
            !inventory.Any(g=>g.Recomp&&g.Install.Key==x.Key))).ToList();
        // Only expedite a fresh, unambiguous build's second observation.
        // Keep retry deadlines, completed installs and unstable duplicates out.
        AwaitingConfirmation=keys.Any(k=>!prior.Contains(k)&&!Done.Contains(k)&&!backoff.ContainsKey(k))||
            revisit&&sweep.Automatic&&inventory!=null&&inventory.Any(g=>g.Install!=null&&g.FGState==FgSetting.Ready&&
                keys.Contains(g.Install.Key)&&!prior.Contains(g.Install.Key)&&!backoff.ContainsKey(g.Install.Key)&&
                !g.FGEditsPaused&&!g.TuningPaused&&Includes(g)&&!AutoInstall.Held(home,g));
        prior.Clear();prior.UnionWith(keys);
        LastSweep=sweep;
        Publish(due,findings,inventory!=null);
        return due;
    }
    internal static void RequireEvidence(Game g,Action checkpoint=null){
        if(g.Install==null||g.SteamBase==null)throw new IOException("Missing launcher identity.");
        g.Install.RequireCurrent(g);
        if(g.Launcher!=null){
            if(!g.Info.Eligible||!OtherStores.Offline(g.Launcher,g.Exe,g.SteamBase))throw new IOException("Launcher identity or offline evidence changed.");
            return;
        }
        SteamInfo fresh;
        if(!SteamInfo.Load(g.SteamBase,new HashSet<string>{g.AppId},false,null,checkpoint).TryGetValue(g.AppId,out fresh)||
            !fresh.Eligible||fresh.Id!=g.AppId||!fresh.LaunchFiles.SequenceEqual(g.Info.LaunchFiles,StringComparer.OrdinalIgnoreCase))
            throw new IOException("Steam eligibility or launch details changed. Setup cancelled.");
        g.Info=fresh;
    }
    internal static void Recheck(string home,Game g){
        if(!AutoInstall.Full(home)||!Allowed(home,g)||g.TuningPaused||AutoInstall.Held(home,g))
            throw new IOException("Automatic setup paused or excluded.");
        g.Install.RequireCurrent(g);
        if(RuntimeSet.UpgradeCandidate(g)){
            RequireEvidence(g);
            if(!g.SignedPair())throw new IOException("Cannot verify the original NVIDIA pair.");
        }else if(g.EncoreReady||g.Ready&&Encore.Candidate(g)){
            RequireEvidence(g);
            if(!g.VerifiedPlugins())throw new IOException("The NVIDIA plugin pair changed or is unsigned.");
        }
    }
    internal static void CheckExternal(Game g,bool externalOnly){
        g.Install.RequireCurrent(g);
        if(g.Launcher!=null){
            string old=g.Exe;g.Inspect(true);
            if(old==null||!String.Equals(old,g.Exe,StringComparison.OrdinalIgnoreCase)||!g.ExternalTarget||g.HasEncore||!externalOnly&&(g.EncoreReady||RuntimeSet.UpgradeCandidate(g))||
                g.Blocked||g.Incomplete||g.OtherGenerator||Package.Managed(g))throw new IOException("The launcher target or game files changed.");
            return;
        }
        SteamInfo fresh;
        if(!SteamInfo.Load(g.SteamBase,new HashSet<string>{g.AppId}).TryGetValue(g.AppId,out fresh)||fresh.Protected||
            (!fresh.Single&&!fresh.Multiplayer)||!fresh.Type.Equals("game",StringComparison.OrdinalIgnoreCase)&&!fresh.Type.Equals("demo",StringComparison.OrdinalIgnoreCase))
            throw new IOException("Steam details changed. Waiting for a fresh scan.");
        if(g.Learned){
            var old=g.Exe;g.Info=fresh;g.Inspect(true);
            if(!g.Learned||!g.ExternalTarget||!String.Equals(g.Exe,old,StringComparison.OrdinalIgnoreCase)||g.UnresolvedLoader||g.HasEncore||Package.Managed(g))
                throw new IOException("Renderer evidence changed. Waiting for another session.");
            return;
        }
        string target=g.LaunchTarget();
        g.Info=fresh;g.Inspect(true);
        if(g.UnresolvedLoader||target==null||!String.Equals(target,g.LaunchTarget(),StringComparison.OrdinalIgnoreCase)||g.HasEncore||
            !externalOnly&&(g.EncoreReady||g.Ready&&Encore.Candidate(g)||RuntimeSet.UpgradeCandidate(g))||g.Blocked||g.Incomplete||g.OtherGenerator||Package.Managed(g))
            throw new IOException("Game files or launch target changed. Waiting for a fresh scan.");
    }
    internal Game Inspect(string common,SteamInstall entry,SteamInfo info,Action checkpoint=null){
        if(checkpoint!=null)checkpoint();
        if(entry.Launcher!=null){
            var local=OtherStores.Inspect(common,entry,File.Exists(Lossless.FileName)?new Lossless(Lossless.FileName):null);
            local.Watched=true;return local;
        }
        var g=new Game{Install=entry,AppId=entry.Id,Name=entry.Name,Info=info,Library=entry.Library,Root=entry.Root,SteamBase=SteamRoot(common),Watched=true};
        g.BindLayout();g.Inspect(true,checkpoint);
        if(checkpoint!=null)checkpoint();
        g.ReadProfile(File.Exists(Lossless.FileName)?new Lossless(Lossless.FileName):null);
        return g;
    }
    internal static bool ActiveGame(IEnumerable<Game> games){
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var g in games){
            if(g.AppId=="993090")continue;
            if(g.Exe!=null)names.Add(Path.GetFileNameWithoutExtension(g.Exe));
            foreach(var f in g.Shipping)names.Add(Path.GetFileNameWithoutExtension(f));
            if(!g.Info.Type.Equals("Game",StringComparison.OrdinalIgnoreCase)&&!g.Info.Type.Equals("Demo",StringComparison.OrdinalIgnoreCase))continue;
            foreach(var f in g.Info.LaunchFiles)if(f.IndexOfAny(Path.GetInvalidPathChars())<0)names.Add(Path.GetFileNameWithoutExtension(f));
        }
        var all=Process.GetProcesses();
        try{
            foreach(var p in all)try{if(names.Contains(p.ProcessName))return true;}catch(InvalidOperationException){}
            return false;
        }finally{foreach(var p in all)p.Dispose();}
    }
    internal string Scan(string common,string home,List<Game> inventory,out Game update,List<SteamInstall> pending=null){
        update=null;
        var saved=Load(home);
        if(!AutoInstall.Full(home)||!SameConsent(saved))return null;
        var queue=pending??Changes(Snapshot(common));
        if(queue.Count==0)return null;
        if(ActiveGame(inventory)||Lossless.ActiveProfileRunning())return Waiting(queue);
        var entry=Next(queue);
        string key=entry.Key;int tries;attempts.TryGetValue(key,out tries);
        var outcome=WatchAction.Checked;
        var notes=new List<string>();
        bool retry=false;
        string message;
        try{
            SteamInfo info=null;
            if(entry.Launcher==null&&!SteamInfo.Load(SteamRoot(common),new HashSet<string>{entry.Id}).TryGetValue(entry.Id,out info)){
                message="Waiting for Steam metadata.";retry=true;
            }else{
                var g=Inspect(common,entry,info);
                if(ActiveGame(new[]{g}))return Waiting(queue);
                update=g;
                // Choose once for this snapshot. Run re-reads the profile and checks consent before any changes.
                var route=Router.Choose(home,g,File.Exists(Lossless.FileName)?new Lossless(Lossless.FileName):null);
                bool promote=route==Route.Encore||route==Route.Upgrade;
                HealthRepair repair;
                if(repairs.TryGetValue(key,out repair)){
                    message=repair.Run(home,this,g,inventory,out outcome);
                }else if(Done.Contains(key)&&(entry.Launcher==null||entry.Launcher.Store!="RecompLauncher")&&!Revisit(home,g)){
                    // The choice or capabilities changed between the two snapshots.
                    message="Existing setup preserved.";outcome=WatchAction.Preserved;
                }else if(GameFrameSettings.RouteAvailable(g,Hardware.Current)&&GameFrameSettings.Automatic(home)&&
                    !g.TuningPaused&&!AutoInstall.Held(home,g)){
                    RequireEvidence(g);
                    message=GameFrameSettings.Configure(g,home,out retry,out outcome);
                }else if(!promote&&AdaptiveCoverage.Apply(home,this,new[]{g},inventory,notes,true)>0){
                    outcome=SetupBatch.RuleResult(g);
                    message=outcome==WatchAction.VerifiedRule?g.Decision:"Rule saved. Check the renderer in Game setup.";
                }
                else if(!promote&&g.Scaling!=null&&g.Scaling.ExternalOnly)message="LSFG Adaptive already configured.";
                else if(g.Incomplete||g.Blocked||g.Info.Protected)message=g.Reason;
                else if(g.Info.Id!=entry.Id||entry.Id=="993090")message="Not an eligible Steam game.";
                else if(g.TuningPaused||AutoInstall.Held(home,g)){
                    message="Paused. Existing settings preserved.";outcome=WatchAction.Preserved;
                }
                else if(Hardware.Current.Uncertain){message=Hardware.Current.Guide(g);retry=true;}
                else if(g.HasEncore){
                    message="Encore installation checked.";
                }else if(!g.Info.Type.Equals("Game",StringComparison.OrdinalIgnoreCase)&&!g.Info.Type.Equals("Demo",StringComparison.OrdinalIgnoreCase))
                    message="Software or tool. No automatic graphics changes.";
                else{
                    if(route==Route.Adaptive&&!g.Learned&&g.Launcher==null&&(!g.Info.Single&&!g.Info.Multiplayer||g.LaunchTarget()==null||
                       !String.Equals(g.LaunchTarget(),Router.RenderExe(g),StringComparison.OrdinalIgnoreCase))){
                        message="Waiting for gameplay to identify the rendering executable.";
                        outcome=WatchAction.NeedsRenderer;
                    }else if(route==Route.Upgrade||route==Route.Encore||route==Route.Adaptive){
                        Recheck(home,g);
                        if(ActiveGame(inventory.Concat(new[]{g}))||Lossless.ActiveProfileRunning())return Waiting(queue);
                        var batch=new SetupBatch(null);
                        int changed=Router.Run(home,AutoInstall.Read(home),new List<Game>{g},notes,true,batch);
                        if(changed==1&&batch.Latest==WatchAction.Encore){
                            Neural.Run(home,new[]{g},notes);
                            outcome=WatchAction.Encore;
                            message=g.Decision;
                            if(notes.Count>1)message+=" Check Neural Rendering in Performance.";
                        }else if(changed==1&&batch.Latest==WatchAction.External){message="LSFG Adaptive configured.";outcome=WatchAction.External;}
                        else if(changed==1){message="Check the installed generator in Game setup.";outcome=WatchAction.Recheck;}
                        else{retry=true;message=notes.FirstOrDefault()??g.Decision;}
                    }else message=g.Decision;
                }
            }
        }catch(Exception ex){
            if(Game.DiskFault(ex))throw;
            // A failed commit needs a fresh observation, including after a
            // content mismatch that kept the same file ID and timestamps.
            HealthRepair failed;
            if(repairs.TryGetValue(key,out failed)&&failed.Action!=HealthRepair.Kind.MissingRule)
                observations.Remove(key);
            retry=true;message=ex.Message;update=null;
        }
        if(update!=null)update.Watched=false;
        if(retry){
            Retry(key,message);
            return entry.Name+" · "+message+(tries<4?" Retrying.":" Retrying in 15 minutes.");
        }
        Status=DateTime.Now.ToString("g")+" · "+entry.Name+" · "+message;
        bool added=Done.Add(key);
        try{Save(home);}catch{
            if(added)Done.Remove(key);
            lock(noticeGate)RecordResult(key,WatchAction.RecordFailed);
            throw;
        }
        Completed(key,outcome);
        return Status;
    }
}
