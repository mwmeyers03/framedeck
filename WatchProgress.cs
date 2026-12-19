using System;
using System.Collections.Generic;
using System.Linq;

// The monitor owns all scheduling state. Only immutable, path-free notices and
// requests for the next pass cross the worker/UI boundary.
sealed class WatchNotice {
    internal readonly string Detail;
    internal readonly DateTime Until;
    internal static readonly WatchNotice Queued=new WatchNotice("Waiting for the next setup check.");
    internal static readonly WatchNotice Closing=new WatchNotice("Waiting for games or active scaling to close.");
    internal static readonly WatchNotice BuildChanged=new WatchNotice("The game was updated. This view still shows the previous build. Press F5 to rescan.");
    internal static readonly WatchNotice SettingsChanged=new WatchNotice("The graphics file changed. Checking again after the game closes.");
    internal static readonly WatchNotice Unreadable=new WatchNotice("The graphics file could not be checked safely. Close the game to allow another check.");
    internal WatchNotice(string detail,DateTime until=default(DateTime)){Detail=detail;Until=until;}
    internal static string Reason(string message){
        // Never echo a file name, store response or exception into the card.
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
sealed partial class InstallWatch {
    readonly object noticeGate=new object();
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
        lock(noticeGate){resume.Add(key);notices.Remove(key);}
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
    void Publish(List<SteamInstall> queue,Dictionary<string,WatchNotice> findings){
        var active=new HashSet<string>(queue.Select(x=>x.Key));
        lock(noticeGate){
            pass++;
            foreach(var key in notices.Keys.Where(k=>!active.Contains(k)&&!backoff.ContainsKey(k)).ToList())notices.Remove(key);
            foreach(var item in findings)notices[item.Key]=item.Value;
            foreach(var key in active){
                WatchNotice previous;
                if(!attempts.ContainsKey(key)||!notices.TryGetValue(key,out previous)||previous==WatchNotice.Closing||previous.Until!=default(DateTime))
                    notices[key]=WatchNotice.Queued;
            }
        }
    }
    internal string Waiting(List<SteamInstall> queue){
        var keys=queue.Select(x=>x.Key).ToArray();
        lock(noticeGate)foreach(var key in keys)notices[key]=WatchNotice.Closing;
        return "Setup pending. Waiting for games or active scaling to close.";
    }
    internal void Completed(string key){
        if(LastSweep!=null)LastSweep.Forget(key);
        checkedFG.Add(key);
        attempts.Remove(key);backoff.Remove(key);
        lock(noticeGate)notices.Remove(key);
    }
}
