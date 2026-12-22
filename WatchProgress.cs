using System;
using System.Collections.Generic;
using System.Linq;

// The monitor owns all scheduling state. Only immutable, path-free notices and
// requests for the next pass cross the worker/UI boundary.
sealed class WatchNotice {
    internal readonly string Detail;
    internal readonly DateTime Until;
    internal static readonly WatchNotice Queued=new WatchNotice("Waiting for the next setup check.");
    internal static readonly WatchNotice Repair=new WatchNotice("Game watch will recheck the files and repair this setup when idle.");
    internal static readonly WatchNotice Closing=new WatchNotice("Waiting for games or active scaling to close.");
    internal static readonly WatchNotice HelperOpen=new WatchNotice(Lossless.ProfileWait);
    internal static readonly WatchNotice BuildChanged=new WatchNotice("The game was updated. This view still shows the previous build. Press F5 to rescan.");
    internal static readonly WatchNotice StoreConflict=new WatchNotice(
        "Launcher records disagree about this installation. Confirm the install location in each launcher, then rescan with F5.");
    internal static bool Invalidates(WatchNotice note){return note==BuildChanged||note==StoreConflict;}
    internal static readonly WatchNotice SettingsChanged=new WatchNotice("The graphics file changed. Checking again after the game closes.");
    internal static readonly WatchNotice Unreadable=new WatchNotice("The graphics file could not be checked safely. Close the game to allow another check.");
    internal WatchNotice(string detail,DateTime until=default(DateTime)){Detail=detail;Until=until;}
    internal static string Reason(string message){
        // Never echo a file name, store response or exception into the card.
        if(message==Lossless.ProfileWait)return Lossless.ProfileWait;
        string text=(message??"").ToLowerInvariant();
        if(text.Contains("steam metadata"))return "Waiting for Steam to provide game details.";
        if(text.Contains("refresh rate"))return "Check the primary display’s refresh rate.";
        if(text.Contains("graphics changes paused"))return "The graphics adapter could not be confirmed.";
        if(text.Contains("graphics setting"))return "The graphics file needs another check.";
        if(text.Contains("lossless scaling"))return "Waiting for the display and Lossless Scaling to be ready.";
        if(text.Contains("signed")||text.Contains("signature"))return "The game’s graphics files could not be verified.";
        if(text.Contains("archive")||text.Contains(".zip"))return "Review the selected package in Auto setup.";
        if(text.Contains("another process")||text.Contains("busy"))return "A required file may be in use.";
        return "Last check incomplete. Close the game and use Check files to review the installation.";
    }
}
// One historical result per exact build. Never reconstruct outcomes from
// queue changes, current settings or the free-form watch status.
enum WatchAction {
    Checked, Preserved, Recheck, NeedsRenderer, FirstLaunch, SavedFG, SavedSwitch,
    VerifiedRule, RestoredRule, RemovedDuplicate, Switched, External, Encore,
    Retry, RecordFailed
}
sealed class WatchResult {
    internal readonly WatchAction Action;
    internal readonly DateTime At;
    internal readonly long Sequence;
    internal readonly int Failures;
    internal readonly bool FromScan;
    internal readonly string Detail;
    internal WatchResult(WatchAction action,long sequence,int failures,string problem,bool fromScan){
        FromScan=fromScan;
        Action=action;Sequence=sequence;At=DateTime.UtcNow;Failures=failures;
        switch(action){
            case WatchAction.Preserved:Detail="Kept the existing setup or pause.";break;
            case WatchAction.Recheck:Detail="Setup changed during the check. Review the current settings.";break;
            case WatchAction.NeedsRenderer:Detail="Waiting for a game window. Play normally to identify the renderer.";break;
            case WatchAction.FirstLaunch:Detail="No graphics file yet. Play once and exit normally.";break;
            case WatchAction.SavedFG:Detail="Read back the saved DLSS FG request.";break;
            case WatchAction.SavedSwitch:Detail="Updated the DLSS FG setting and read it back as on.";break;
            case WatchAction.VerifiedRule:Detail="Added and verified an LSFG Auto Scale rule.";break;
            case WatchAction.RestoredRule:Detail="Restored and verified the missing LSFG rule.";break;
            case WatchAction.RemovedDuplicate:Detail="Removed the duplicate LSFG rule and verified DLSS FG was saved on.";break;
            case WatchAction.Switched:Detail="Removed the shared LSFG rule and verified the saved DLSS FG request.";break;
            case WatchAction.External:Detail="Saved an Auto Scale rule. Check capture in play.";break;
            case WatchAction.Encore:Detail="Set up Encore. Check the in-game generator.";break;
            case WatchAction.Retry:Detail="Check incomplete. "+WatchNotice.Reason(problem);break;
            case WatchAction.RecordFailed:Detail="Could not save the watch record. Check the current setup before retrying.";break;
            default:Detail="Checked the installation. No change confirmed.";break;
        }
    }
    internal string Label {
        get{
            string count=Failures==0?"":"   ·   "+Failures+(Failures==1?" incomplete attempt":" incomplete attempts");
            return (FromScan?"Library scan":"Game watch")+"   ·   "+At.ToLocalTime().ToString("g")+count+"   ·   "+Detail;
        }
    }
}
sealed partial class InstallWatch {
    // A scan can finish several independent writes before its inventory is
    // displayed. Collect only completed actions, never candidates or messages.
    internal sealed class SetupBatch {
        readonly InstallWatch owner;
        readonly Queue<KeyValuePair<string,WatchAction>> entries=new Queue<KeyValuePair<string,WatchAction>>();
        bool consumed;
        internal SetupBatch(InstallWatch watch){owner=watch;}
        internal bool Any {get{return entries.Count>0;}}
        internal WatchAction Latest {get;private set;}
        internal static WatchAction RouteResult(Route route,Game game){
            if(route==Route.Adaptive)return game.Scaling!=null&&game.Scaling.Matched&&game.Scaling.Issue==""&&
                game.Scaling.File!=null&&!game.Scaling.NeedsProof&&!game.HasEncore?
                WatchAction.External:WatchAction.Recheck;
            if(route==Route.Encore||route==Route.Upgrade)return game.HasEncore?WatchAction.Encore:WatchAction.Recheck;
            return WatchAction.Checked;
        }
        internal static WatchAction RuleResult(Game g,bool restored=false){
            if(RouteResult(Route.Adaptive,g)==WatchAction.External)
                return restored?WatchAction.RestoredRule:WatchAction.VerifiedRule;
            return g.Scaling!=null&&g.Scaling.NeedsProof?WatchAction.NeedsRenderer:WatchAction.Recheck;
        }
        internal void Record(Game g,WatchAction action){
            if(consumed)return;
            Latest=action;
            if(owner==null||owner.Drives==null||g==null||g.Install==null||g.Deferred||g.Ambiguous||g.Incomplete||
                String.IsNullOrEmpty(g.AppId)||g.AppId!=g.Install.Id||String.IsNullOrEmpty(g.Install.Build)||
                String.IsNullOrEmpty(g.Root)||!String.Equals(g.Root,g.Install.Root,StringComparison.OrdinalIgnoreCase))return;
            // Invalid scope metadata must not turn a completed write into a retry.
            try{if(!owner.Includes(g))return;}
            catch(ArgumentException){return;}
            catch(NotSupportedException){return;}
            catch(System.IO.PathTooLongException){return;}
            if(entries.Count>=ResultLimit)entries.Dequeue();
            entries.Enqueue(new KeyValuePair<string,WatchAction>(g.Install.Key,action));
        }
        internal void Publish(InstallWatch current,bool remember){
            if(consumed)return;
            consumed=true;
            if(current!=null&&current==owner&&remember){
                lock(current.noticeGate){
                    foreach(var entry in entries)current.RecordResult(entry.Key,entry.Value,null,true);
                }
            }
            entries.Clear();
        }
    }
    readonly object noticeGate=new object();
    internal const int ResultLimit=64;
    readonly Dictionary<string,WatchResult> results=new Dictionary<string,WatchResult>();
    bool rememberResults;
    long sequence;
    internal void RememberResults(bool on,bool clear=false){
        lock(noticeGate){
            rememberResults=on;
            if(!on||clear)results.Clear();
        }
    }
    internal WatchResult Result(string key){
        lock(noticeGate){
            WatchResult result;
            return key!=null&&results.TryGetValue(key,out result)?result:null;
        }
    }
    // Caller holds noticeGate. Key is the digest of ID, root and build.
    void RecordResult(string key,WatchAction action,string problem=null,bool fromScan=false){
        if(!rememberResults||key==null||key.Length!=64||!key.All(Uri.IsHexDigit))return;
        WatchResult last;
        int failures=results.TryGetValue(key,out last)&&(last.Action==WatchAction.Retry||last.Action==WatchAction.RecordFailed)?last.Failures:0;
        if((action==WatchAction.Retry||action==WatchAction.RecordFailed)&&failures<Int32.MaxValue)failures++;
        if(last==null&&results.Count>=ResultLimit)results.Remove(results.OrderBy(x=>x.Value.Sequence).First().Key);
        results[key]=new WatchResult(action,++sequence,failures,problem,fromScan);
    }
    readonly Dictionary<string,WatchNotice> notices=new Dictionary<string,WatchNotice>();
    long pass;
    readonly HashSet<string> resume=new HashSet<string>(),expedite=new HashSet<string>();
    internal WatchNotice Notice(string key){
        long ignored;
        return Notice(key,out ignored);
    }
    internal WatchNotice Notice(string key,out long revision){
        lock(noticeGate){revision=pass;WatchNotice item;return notices.TryGetValue(key,out item)?item:null;}
    }
    internal void ReadBack(string key,long revision,WatchNotice expected){
        if(expected!=WatchNotice.SettingsChanged&&expected!=WatchNotice.Unreadable)return;
        lock(noticeGate){
            WatchNotice item;
            if(pass==revision&&notices.TryGetValue(key,out item)&&item==expected)notices.Remove(key);
        }
    }
    internal void RequestReview(string key){
        lock(noticeGate){
            WatchNotice existing;
            if(notices.TryGetValue(key,out existing)&&WatchNotice.Invalidates(existing))return;
            resume.Add(key);notices.Remove(key);results.Remove(key);
        }
    }
    internal bool TrySooner(string key,WatchNotice expected){
        lock(noticeGate){
            WatchNotice item;
            if(!notices.TryGetValue(key,out item)||expected!=item||item.Until<=DateTime.UtcNow)return false;
            expedite.Add(key);
            notices[key]=WatchNotice.Queued;
            return true;
        }
    }
    void BeginCheck(HashSet<string> keys,DateTime now){
        lock(noticeGate){
            foreach(string key in results.Keys.Where(k=>!keys.Contains(k)).ToArray())results.Remove(key);
            foreach(string key in resume){checkedFG.Remove(key);attempts.Remove(key);expedite.Add(key);}
            // Check sooner grants one retry. Keep other games ahead of a
            // repeatedly failing build and restore the delay if it fails again.
            foreach(string key in expedite){
                backoff.Remove(key);
                if(LastSweep!=null)LastSweep.Forget(key);
            }
            resume.Clear();expedite.Clear();
        }
        foreach(string key in backoff.Keys.Where(k=>backoff[k]<=now||!keys.Contains(k)).ToList())backoff.Remove(key);
        foreach(string key in attempts.Keys.Where(k=>!keys.Contains(k)).ToList())attempts.Remove(key);
    }
    void Publish(List<SteamInstall> queue,Dictionary<string,WatchNotice> findings,bool reviewedInventory=false){
        var active=new HashSet<string>(queue.Select(x=>x.Key));
        lock(noticeGate){
            pass++;
            foreach(var key in notices.Keys.Where(k=>!active.Contains(k)&&!backoff.ContainsKey(k)&&
                (reviewedInventory||notices[k]!=WatchNotice.StoreConflict)).ToList())notices.Remove(key);
            foreach(var item in findings)notices[item.Key]=item.Value;
            foreach(var key in active){
                WatchNotice previous;
                if(!attempts.ContainsKey(key)||!notices.TryGetValue(key,out previous)||previous==WatchNotice.Closing||previous.Until!=default(DateTime))
                    notices[key]=repairs.ContainsKey(key)?WatchNotice.Repair:WatchNotice.Queued;
            }
        }
    }
    internal string Waiting(List<SteamInstall> queue){
        var keys=queue.Select(x=>x.Key).ToArray();
        lock(noticeGate)foreach(var key in keys)notices[key]=WatchNotice.Closing;
        return "Setup pending. Waiting for games or active scaling to close.";
    }
    internal void Completed(string key,WatchAction result=WatchAction.Checked){
        observations.Remove(key);repairs.Remove(key);
        if(LastSweep!=null)LastSweep.Forget(key);
        checkedFG.Add(key);
        attempts.Remove(key);backoff.Remove(key);
        lock(noticeGate){notices.Remove(key);RecordResult(key,result);}
    }
}
