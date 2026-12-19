using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

// A scheduling hint only. No module paths, window titles, process handles
// kept open, or decisions about renderer identity or setup permission.
sealed class PlayGuard {
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr window,out int pid);
    static readonly char[] Invalid=Path.GetInvalidPathChars();
    static readonly HashSet<string> Players=new HashSet<string>(StringComparer.OrdinalIgnoreCase){
        "longshot-game.exe","lichii.exe","lichii-cmd.exe","eden.exe","vodka.exe","game_scarlett_master.exe","GTA5.exe"
    };
    static readonly HashSet<string> Shells=new HashSet<string>(StringComparer.OrdinalIgnoreCase){
        "game.exe","main.exe","client.exe","player.exe","start.exe","win64.exe","application.exe",
        "game-win64-shipping.exe","longshot.exe","galaxyclient.exe","eadesktop.exe","steamwebhelper.exe",
        "ubisoftconnect.exe","upc.exe","battle.net.exe","gamingservices.exe","xboxpcapp.exe","msedgewebview2.exe"
    };
    static bool Same(string file,string name){
        return !String.IsNullOrEmpty(file)&&file.IndexOfAny(Invalid)<0&&
            String.Equals(Path.GetFileName(file),name,StringComparison.OrdinalIgnoreCase);
    }
    internal static bool Matches(IEnumerable<Game> inventory,string name){
        if(String.IsNullOrEmpty(name)||name.IndexOfAny(Invalid)>=0||Path.GetFileName(name)!=name)return false;
        if(Players.Contains(name))return true;
        if(Shells.Contains(name)||!OtherStores.RenderName(name))return false;
        foreach(var g in inventory){
            if(g.AppId=="993090"||g.Desktop||g.Deferred)continue;
            bool title=String.Equals(g.Info.Type,"Game",StringComparison.OrdinalIgnoreCase)||
                String.Equals(g.Info.Type,"Demo",StringComparison.OrdinalIgnoreCase);
            if(!title&&!String.IsNullOrEmpty(g.Info.Type))continue;
            var scaling=g.Scaling;
            var launcher=g.Launcher;
            if(Same(g.Exe,name)||scaling!=null&&Same(scaling.File,name)||
                launcher!=null&&Same(launcher.Exe,name))return true;
            foreach(var f in g.Shipping)if(Same(f,name))return true;
            if(title)foreach(var f in g.Info.LaunchFiles)if(Same(f,name))return true;
        }
        return false;
    }

    readonly IntPtr window;
    readonly int pid;
    DateTime focused;
    internal PlayGuard(IntPtr window,int pid,DateTime now){this.window=window;this.pid=pid;focused=now;}
    static int Owner(IntPtr handle){
        int id;
        return handle==IntPtr.Zero||GetWindowThreadProcessId(handle,out id)==0?0:id;
    }
    // Worker only. Ignore a window that disappears or loses focus during the check.
    static PlayGuard Foreground(IEnumerable<Game> inventory){
        var handle=GetForegroundWindow();
        int id=Owner(handle);
        if(id<=0)return null;
        try{
            using(var process=Process.GetProcessById(id)){
                if(Matches(inventory,process.ProcessName+".exe")&&GetForegroundWindow()==handle&&Owner(handle)==id)
                    return new PlayGuard(handle,id,DateTime.UtcNow);
            }
        }catch(InvalidOperationException){}catch(ArgumentException){}catch(System.ComponentModel.Win32Exception){}
        return null;
    }
    internal static PlayGuard Observe(IEnumerable<Game> inventory,PlayGuard prior){
        var game=Foreground(inventory);
        // Focus can change between the timer and this worker. A recent
        // match survives only while the same window still has the same PID.
        if(game==null&&prior!=null&&prior.Recent(Owner(prior.window),DateTime.UtcNow))return prior;
        return game;
    }
    // On the UI timer only compare window ownership. Bridge brief focus
    // changes, but wake immediately if the original window has gone away.
    internal bool Holding(DateTime now){return Holding(GetForegroundWindow(),Owner(window),now);}
    internal bool Recent(int owner,DateTime now){
        return owner==pid&&now>=focused&&now-focused<TimeSpan.FromSeconds(8);
    }
    internal bool Holding(IntPtr foreground,int owner,DateTime now){
        if(window==foreground&&owner==pid&&now>=focused)focused=now;
        return Recent(owner,now);
    }
}

// The watcher has already checked saved consent and drives. A skipped pass
// must not advance the two-snapshot inventory, retry state or readiness.
sealed class WatchPass {
    internal PlayGuard Play;
    internal List<SteamInstall> Queue;
    internal bool RetryCoverage,Waiting;
    internal void Record(MonitorHealth health,DateTime now){
        if(Queue!=null)health.Record(now,false);
        if(Queue==null||Play!=null)health.Record(now,true);
    }
    internal static WatchPass Check(bool tuning,Func<PlayGuard> observe,Func<List<SteamInstall>> inventory,
        Func<bool> coverageDue,Func<bool> occupied){
        var pass=new WatchPass();
        pass.Play=observe();
        if(tuning||pass.Play!=null)return pass;
        pass.Queue=inventory();
        if(pass.Queue.Count==0&&!coverageDue())return pass;
        // A game may have started during store discovery. Avoid even the
        // adapter query while occupied. Scan retains all its final guards.
        pass.Play=observe();
        pass.Waiting=pass.Play!=null||occupied();
        pass.RetryCoverage=pass.Queue.Count==0&&!pass.Waiting;
        return pass;
    }
}
