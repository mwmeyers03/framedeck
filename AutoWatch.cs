using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows.Forms;

partial class Deck {
    InstallWatch steamWatch;
    DateTime watchDue;
    bool polling;
    System.Threading.EventWaitHandle watchReady;
    void MarkWatchReady(bool ready){
        if(!ready){
            if(watchReady!=null){watchReady.Dispose();watchReady=null;}
            return;
        }
        if(watchReady==null)watchReady=new System.Threading.EventWaitHandle(true,System.Threading.EventResetMode.ManualReset,
            @"Local\FrameDeck.GameWatch16."+System.Diagnostics.Process.GetCurrentProcess().Id);
    }
    string watchStatus="",lastReport="";
    void LoadWatch(){
        try{steamWatch=AutoInstall.Full(Home)?InstallWatch.Load(Home):null;}
        catch(Exception ex){watchStatus=ex.Message;if(Game.DiskFault(ex))HaltMonitoring();}
    }
    void StopWatch(){
        InstallWatch.Disable(Home);MarkWatchReady(false);steamWatch=null;watchStatus=lastReport="";
        tray.Text="FrameDeck  •  Click to open";
    }
    void ToggleWatch(){
        if(busy)return;
        if(steamWatch!=null){StopWatch();return;}
        if(!AutoInstall.Full(Home)){Notify("Turn on Auto setup first, then enable Steam watch.");return;}
        if(!Ask("Watch new and updated Steam games on "+String.Join(", ",drives)+" while FrameDeck is running?\n\nEligible offline single-player games can receive the verified third-party Encore DLL. Other eligible games can get an external LSFG profile. Lossless Scaling may restart. Steam metadata cannot guarantee mod permission. Use only where permitted.\n\nCurrent completed builds are recorded without changes.","Watch Steam installs"))return;
        steamWatch=InstallWatch.Enable(Home,DefaultRoot(),drives);
        watchStatus=lastReport="";watchDue=DateTime.MinValue;
    }
    void ToggleStores(){
        if(busy||polling){Notify("Wait a moment for the library check to finish.");return;}
        if(steamWatch==null){Notify("Enable Steam watch first to select the drives to monitor.");return;}
        bool enable=!steamWatch.Other;
        if(enable&&!Ask("Check existing and future non-Steam games on "+String.Join(", ",steamWatch.Drives)+"?\n\nEligible offline games can receive the third-party Encore DLL. Other eligible games can get external LSFG profiles. Lossless Scaling may restart. Steam may open it when a game with a managed profile gets focus. Close games before setup and use only where permitted.","Watch other launchers"))return;
        steamWatch.Other=enable;
        try{steamWatch.Save(Home);}catch{steamWatch.Other=!enable;throw;}
        watchDue=DateTime.MinValue;
        LoadLibrary(true);
    }
    string WatchDescription(){
        if(steamWatch==null)return watchStatus!=""?watchStatus:"Check new installs and updates in the background. Existing builds stay as they are.";
        if(rendererWatch.Status!="")return rendererWatch.Status;
        return String.Join("  ",steamWatch.Drives)+"   ·   "+(watchStatus!=""?watchStatus:steamWatch.Status);
    }
    void ReportWatch(string value,bool alert){
        if(value==lastReport)return;
        lastReport=value;
        if(alert){
            Notify(value);
            if(!Visible)tray.ShowBalloonTip(6000,"FrameDeck   /   Game watch",value,ToolTipIcon.Info);
        }
        if(view!=null&&page==2&&Visible)SettingsPage();
    }
    void WatchError(Exception error){
        MarkWatchReady(false);watchStatus="Game watch paused. "+error.Message;
        if(Game.DiskFault(error))HaltMonitoring();
        watchDue=DateTime.UtcNow.AddMinutes(2);
        ReportWatch(watchStatus,true);
    }
    readonly RendererWatch rendererWatch=new RendererWatch();
    void TrackRenderer(){
        if(steamWatch==null||polling||busy||diskStopped||lastGame!=null)return;
        string path;
        var g=rendererWatch.Poll(games,steamWatch,Home,out path);
        if(g==null||!AutoInstall.Full(Home)||!InstallWatch.Allowed(Home,g)||AutoInstall.Held(Home,g)||g.TuningPaused)return;
        if(g.External!=""&&!String.Equals(path,g.Exe,StringComparison.OrdinalIgnoreCase))return;
        g.Install.RequireCurrent(g);
        g.RememberRenderer(path);
        bool needsSetup=g.External=="";
        if(needsSetup)steamWatch.Done.Remove(g.Install.Key);
        steamWatch.Status=g.Name+"   ·   "+Path.GetFileName(path)+" confirmed by foreground 3D activity."+(needsSetup?" Checking LSFG after exit.":"");
        steamWatch.Save(Home);watchDue=DateTime.MinValue;
        g.RendererProof="Observed foreground 3D activity";g.Exe=path;g.Dir=Path.GetDirectoryName(path);g.ExternalTarget=true;
        ReportWatch(steamWatch.Status,false);
    }
    readonly HashSet<uint> observed=new HashSet<uint>();
    void EnsureLossless(){
        uint pid;
        var g=Compare.ExternalFocus(games,out pid);
        if(g==null||!observed.Add(pid)||Lossless.Running("LosslessScaling")||!File.Exists(Lossless.FileName))return;
        if(!AutoInstall.Full(Home)||!InstallWatch.Allowed(Home,g)||AutoInstall.Held(Home,g)||g.TuningPaused||!g.GenerationClear()||
            !new Lossless(Lossless.FileName).CanStart(g))return;
        // Never execute the game, launcher record or profile path. Let Steam start
        // its installed LS app once, respecting a manual exit during this session.
        if(!games.Any(x=>x.AppId=="993090"&&!x.Deferred&&x.Install!=null))return;
        g.Install.RequireCurrent(g);
        uint confirm;
        if(Compare.ExternalFocus(games,out confirm)!=g||confirm!=pid||Lossless.Running("LosslessScaling"))return;
        System.Diagnostics.Process.Start("steam://rungameid/993090");
        Notify("Asked Steam to open Lossless Scaling for "+g.Name+".");
    }
    void PollSteam(){
        if(steamWatch==null||polling||busy||diskStopped||finder!=null||!Enabled||DateTime.UtcNow<watchDue)return;
        var current=steamWatch;var inventory=games;string common=DefaultRoot(),home=Home;
        watchDue=DateTime.UtcNow.AddSeconds(30);polling=true;
        var check=new BackgroundWorker();
        check.DoWork+=delegate(object sender,DoWorkEventArgs e){
            var saved=InstallWatch.Load(home);
            if(!AutoInstall.Full(home)||saved==null||current.Other!=saved.Other||!current.Drives.SequenceEqual(saved.Drives))
                throw new IOException("Review Auto setup and selected drives.");
            if(lastGame!=null&&current.Other&&watchReady!=null){e.Result=null;return;}
            e.Result=current.Changes(current.Snapshot(common));
        };
        check.RunWorkerCompleted+=delegate(object sender,RunWorkerCompletedEventArgs e){
            check.Dispose();polling=false;
            if(IsDisposed||steamWatch!=current||diskStopped||busy||games!=inventory)return;
            if(e.Error!=null){WatchError(e.Error);return;}
            if(e.Result==null)return;
            MarkWatchReady(true);
            var queue=(List<SteamInstall>)e.Result;
            tray.Text="FrameDeck  •  Game watch  •  "+DateTime.Now.ToString("HH:mm:ss");
            if(queue.Count==0){
                watchStatus=current.HasDeferred?"Waiting to retry a game. Other games are still checked.":"";ReportWatch(watchStatus==""?current.Status:watchStatus,false);return;
            }
            if(lastGame!=null){
                watchStatus="New game build detected. Waiting for games to close.";
                ReportWatch(watchStatus,false);return;
            }
            if(finder!=null||!Enabled||OwnedForms.Length!=0||openMenu!=null&&openMenu.IsOpen)return;
            busy=true;BusyState();
            var work=new BackgroundWorker();Game changed=null;
            work.DoWork+=delegate(object unused,DoWorkEventArgs result){
                result.Result=current.Scan(common,home,inventory,out changed,queue);
                if(changed!=null)SnapshotMod(changed);
            };
            work.RunWorkerCompleted+=delegate(object unused,RunWorkerCompletedEventArgs result){
                work.Dispose();if(IsDisposed)return;
                busy=false;
                if(result.Error==null&&changed!=null){
                    games=inventory.Where(x=>x.AppId!=changed.AppId&&!(changed.Launcher!=null&&x.AppId==null&&x.Root!=null&&(String.Equals(x.Root,changed.Root,StringComparison.OrdinalIgnoreCase)||x.Deferred&&Catalog.Under(x.Root,changed.Root)))).Concat(new[]{changed}).ToList();
                    indexed=null;
                    if(view!=null&&Visible)Filter();
                }
                BusyState();
                if(result.Error!=null){WatchError(result.Error);return;}
                watchStatus=(string)result.Result??"";
                if(watchStatus!="")ReportWatch(watchStatus,watchStatus==current.Status&&
                    (changed==null||changed.Launcher==null||watchStatus.Contains("installed.")||watchStatus.Contains("configured.")&&!watchStatus.Contains("already")));
                if(queue.Count>1&&watchStatus==current.Status)watchDue=DateTime.UtcNow.AddSeconds(3);
            };
            work.RunWorkerAsync();
        };
        check.RunWorkerAsync();
    }
}
