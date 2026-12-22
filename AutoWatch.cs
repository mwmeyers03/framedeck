using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows.Forms;

partial class Deck {
    // Keep the slot of an updated installation. Appending a replacement
    // renumbers unrelated copies of the same title on every idle repair.
    internal static List<Game> UpdatedInventory(List<Game> inventory,Game changed){
        var result=new List<Game>(inventory.Count+1);
        bool inserted=false;
        bool replacing=inventory.Any(g=>g==changed||!String.IsNullOrEmpty(changed.AppId)&&g.AppId==changed.AppId&&
            g.Platform==changed.Platform&&String.Equals(g.Root,changed.Root,StringComparison.OrdinalIgnoreCase));
        foreach(var g in inventory){
            bool id=!String.IsNullOrEmpty(changed.AppId)&&g.AppId==changed.AppId&&g.Platform==changed.Platform;
            bool same=g==changed||id&&String.Equals(g.Root,changed.Root,StringComparison.OrdinalIgnoreCase);
            if(id&&!same&&!g.Deferred)g.Ambiguous=changed.Ambiguous=true;
            bool placeholder=OtherStores.CanReplacePlaceholder(g,changed);
            if(!same&&!placeholder){result.Add(g);continue;}
            if(!same&&replacing)continue;
            if(!inserted){result.Add(changed);inserted=true;}
        }
        if(!inserted)result.Add(changed);
        return result;
    }
    InstallWatch steamWatch;
    DateTime watchDue,coverageDue=DateTime.MaxValue;
    volatile bool checkingLongshotUpdate;
    bool polling,waitingForProfiles;
    bool inventoryLoaded;
    PlayGuard playWindow;
    bool WatchPlaying {get{return lastGame!=null||playWindow!=null;}}
    System.Threading.EventWaitHandle watchReady;
    void MarkWatchReady(bool ready){
        if(!ready){
            health.Failed=true;
            if(watchReady!=null){watchReady.Dispose();watchReady=null;}
            return;
        }
        if(watchReady==null)watchReady=new System.Threading.EventWaitHandle(true,System.Threading.EventResetMode.ManualReset,
            @"Local\FrameDeck.GameWatch"+BuildNumber+"."+System.Diagnostics.Process.GetCurrentProcess().Id);
    }
    string watchStatus="",lastReport="";
    void LoadWatch(AutoInstall.Preference policy){
        try{steamWatch=policy.Full?InstallWatch.Load(Home):null;}
        catch(Exception ex){watchStatus=ex.Message;if(Game.DiskFault(ex))HaltMonitoring();}
    }
    void StopWatch(){
        InstallWatch.Disable(Home,steamWatch);
        ForgetWatch();
    }
    void ForgetWatch(){
        var previous=steamWatch;
        steamWatch=null;
        if(previous!=null)previous.RememberResults(false);
        MarkWatchReady(false);
        IndexPreview.Clear(Home);
        AdaptiveCoverage.Set(Home,false);
        playWindow=null;
        coverageDue=DateTime.MaxValue;waitingForProfiles=false;
        foreach(var game in games.Where(g=>g.AutoScaleScope)){
            game.AutoScaleScope=false;
            if(game.Scaling!=null&&game.Scaling.ExternalOnly){
                game.Scaling.ExternalOnly=false;game.Scaling.ManualOnly=true;
                game.Scaling.Block("External profile saved. Automatic startup with Game watch is off.");
            }
        }
        watchStatus=lastReport="";
        tray.Text=TrayLabel+"  •  Click to open";
    }
    string WatchConsent(AutoInstall.Preference policy){
        return Hardware.Current.Legacy&&!policy.External?
            "FrameDeck can install the verified third-party Encore DLL in eligible offline single-player games, including missed installs on shared LSFG. Supported graphics settings can be backed up and enabled automatically.":
            Hardware.Current.Native&&GameFrameSettings.Automatic(Home)?"FrameDeck can enable built-in DLSS FG on supported builds with a backup. Game DLLs stay unchanged.":"Only eligible external LSFG profiles can be added. Game DLLs stay unchanged.";
    }
    void ToggleWatch(){
        if(busy)return;
        if(steamWatch!=null){StopWatch();return;}
        var policy=AutoInstall.Load(Home);
        if(!policy.Full){Notify("Turn on Auto setup first, then enable Steam watch.");return;}
        if(!Ask("Watch new and updated Steam games on "+String.Join(", ",drives)+" while FrameDeck is running?\n\n"+WatchConsent(policy)+" Profile edits wait for Lossless Scaling to exit. Steam metadata cannot guarantee mod permission. Use only where permitted.\n\nManual choices are preserved. Auto LSFG for all games can add missing external profiles when enabled.","Watch Steam installs"))return;
        steamWatch=InstallWatch.Enable(Home,DefaultRoot(),drives,policy);
        health=new MonitorHealth();
        watchStatus=lastReport="";watchDue=DateTime.MinValue;
        if(AdaptiveCoverage.Enabled(Home))LoadLibrary(true);
    }
    void ToggleStores(){
        if(busy||polling){Notify("Wait a moment for the library check to finish.");return;}
        if(steamWatch==null){Notify("Enable Steam watch first to select the drives to monitor.");return;}
        var policy=AutoInstall.Load(Home);
        if(!policy.Full){Notify("Check automatic setup before changing Game watch.");return;}
        bool enable=!steamWatch.Other;
        if(enable&&!Ask("Check existing and future non-Steam games on "+String.Join(", ",steamWatch.Drives)+"?\n\n"+WatchConsent(policy)+" Profile edits wait for Lossless Scaling to exit. A matching game can request a minimized start or open it through Steam. Close games before setup and use only where permitted.","Watch other launchers"))return;
        if(!policy.Matches(Home)){Notify("Automatic setup changed. Review it before changing Game watch.");return;}
        steamWatch.Other=enable;
        try{steamWatch.Save(Home);}catch{steamWatch.Other=!enable;throw;}
        watchDue=DateTime.MinValue;
        LoadLibrary(true);
    }
    string WatchDescription(){
        if(steamWatch==null)return watchStatus!=""?watchStatus:"Check installs, updates and missed DLSS FG setups in the background.";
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
        playWindow=null;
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
        if(g==null||!AutoInstall.Full(Home)||!InstallWatch.Allowed(Home,g)||!AutoInstall.AllowsObservation(Home,g,path)||g.TuningPaused)return;
        if(g.External!=""&&!String.Equals(path,g.Scaling==null?null:g.Scaling.File,StringComparison.OrdinalIgnoreCase))return;
        g.Install.RequireCurrent(g);
        if(!AutoInstall.CurrentObservation(Home,g,path,File.Exists(Lossless.FileName)?new Lossless(Lossless.FileName):null))return;
        g.RememberRenderer(path);
        bool needsSetup=g.External=="";
        if(needsSetup)steamWatch.Done.Remove(g.Install.Key);
        steamWatch.Status=g.Name+"   ·   "+Path.GetFileName(path)+" confirmed by foreground 3D activity."+(needsSetup?" Checking LSFG after exit.":"");
        steamWatch.Save(Home);watchDue=DateTime.MinValue;
        g.RendererProof="Observed foreground 3D activity";g.Exe=path;g.Dir=Path.GetDirectoryName(path);g.ExternalTarget=true;
        if(!needsSetup){
            g.ReadProfile(new Lossless(Lossless.FileName));
            indexed=null;
            if(view!=null&&Visible&&finder==null)Filter();
        }
        ReportWatch(steamWatch.Status,false);
    }
    void PollSteam(){
        if(!inventoryLoaded||steamWatch==null||polling||busy||diskStopped)return;
        DateTime now=DateTime.UtcNow;
        if(playWindow!=null&&!playWindow.Holding(now))playWindow=null;
        watchDue=health.NextCheck(now,watchDue,WatchPlaying);
        if(finder!=null||!Enabled||now<watchDue)return;
        var current=steamWatch;var inventory=games;string common=DefaultRoot(),home=Home;
        watchDue=now.AddSeconds(30);polling=true;
        var check=new BackgroundWorker();
        bool tuning=lastGame!=null;
        var prior=playWindow;
        string longshotNote="";
        List<PreferenceAudit> updates=null;
        check.DoWork+=delegate(object sender,DoWorkEventArgs e){
            var saved=InstallWatch.Load(home);
            if(!AutoInstall.Full(home)||!current.SameConsent(saved))
                throw new IOException("Review Auto setup and selected drives.");
            var pass=WatchPass.Check(tuning,()=>PlayGuard.Observe(inventory,prior),
                ()=>current.Changes(current.Snapshot(common),inventory,home),
                ()=>DateTime.UtcNow>=coverageDue||waitingForProfiles&&File.Exists(Lossless.FileName),
                ()=>InstallWatch.ActiveGame(inventory)||Lossless.ActiveProfileRunning());
            if(pass.Queue!=null&&pass.Queue.Count==0&&!pass.RetryCoverage&&!pass.Waiting){
                updates=current.ReadChanges(inventory);
                if(Longshot.HasLayer){
                    checkingLongshotUpdate=true;
                    try{
                        Func<bool> idle=()=>!busy&&!diskStopped&&!checkingLaunch&&!IsDisposed&&games==inventory&&
                            steamWatch==current&&!InstallWatch.ActiveGame(inventory);
                        try{
                            if(!checkingLaunch&&!busy)longshotNote=Longshot.TryCarry(home,idle);
                        }catch(Exception ex){if(Game.DiskFault(ex))throw;longshotNote="Longshot 4× needs review in Game setup.";}
                        try{
                            LauncherShortcut.CheckInstalled(home,()=>idle()&&!Lossless.ActiveProfileRunning());
                        }catch(Exception ex){if(Game.DiskFault(ex))throw;}
                    }finally{checkingLongshotUpdate=false;}
                }
            }
            e.Result=pass;
        };
        check.RunWorkerCompleted+=delegate(object sender,RunWorkerCompletedEventArgs e){
            check.Dispose();polling=false;
            if(IsDisposed||steamWatch!=current||diskStopped||busy||games!=inventory)return;
            if(e.Error!=null){WatchError(e.Error);return;}
            var pass=(WatchPass)e.Result;
            playWindow=pass.Play;
            var queue=pass.Queue;
            pass.Record(health,DateTime.UtcNow);
            if(queue==null)return;
            if(queue.Count==0&&!pass.RetryCoverage)
                watchDue=current.ConfirmationDue(DateTime.UtcNow,watchDue,WatchPlaying||pass.Waiting);
            if(updates!=null&&!WatchPlaying){
                foreach(var item in updates)if(item.Apply(current,PreferenceUpdated))failedChecks.Remove(item.Game);
                if(refreshHealthRows!=null)refreshHealthRows();
            }
            if(view!=null&&Visible&&page==0&&filter==8&&!WatchPlaying&&!checkingLaunch&&finder==null&&
                Enabled&&OwnedForms.Length==0&&!typing.IsEnabled)Filter(true);
            MarkWatchReady(true);
            tray.Text=TrayLabel+"  •  Game watch  •  "+DateTime.Now.ToString("HH:mm:ss");
            if(queue.Count==0&&pass.RetryCoverage&&!WatchPlaying&&!checkingLaunch&&finder==null&&Enabled&&OwnedForms.Length==0&&
                (openMenu==null||!openMenu.IsOpen)){
                LoadLibrary(true);return;
            }
            if(queue.Count==0){
                if(playNow&&view==null&&!pass.Waiting&&pass.Play==null)PrepareAfterWatch();
                watchStatus=current.HasDeferred?"Waiting to retry a game. Other games are still checked.":longshotNote??"";ReportWatch(watchStatus==""?current.Status:watchStatus,false);return;
            }
            if(WatchPlaying||pass.Waiting){
                watchStatus=current.Waiting(queue);
                ReportWatch(watchStatus,false);return;
            }
            if(checkingLaunch||finder!=null||!Enabled||OwnedForms.Length!=0||openMenu!=null&&openMenu.IsOpen)return;
            current.RememberResults(shelf!=null&&shelf.Remember);
            var finishSetup=BeginWatchSetup();
            var work=new BackgroundWorker();Game changed=null;var previous=Hardware.Current;
            work.DoWork+=delegate(object unused,DoWorkEventArgs result){
                Hardware.Detect();
                result.Result=current.Scan(common,home,inventory,out changed,queue);
                if(changed!=null)SnapshotMod(changed);
            };
            work.RunWorkerCompleted+=delegate(object unused,RunWorkerCompletedEventArgs result){
                work.Dispose();if(IsDisposed)return;
                busy=false;
                try{
                    if(result.Error!=null&&Game.DiskFault(result.Error)){WatchError(result.Error);return;}
                    RefreshHardwareIfChanged(previous);
                    if(result.Error!=null){WatchError(result.Error);return;}
                    if(changed!=null){
                        games=UpdatedInventory(inventory,changed);
                        indexed=null;
                        if(view!=null&&Visible)Filter(true);
                    }
                }finally{finishSetup();}
                watchStatus=(string)result.Result??"";
                if(watchStatus!="")ReportWatch(watchStatus,watchStatus==current.Status&&
                    (changed==null||changed.Launcher==null||watchStatus.Contains("installed.")||watchStatus.Contains("configured.")&&!watchStatus.Contains("already")));
                if(queue.Count>1&&watchStatus==current.Status)watchDue=DateTime.UtcNow.AddSeconds(3);
            };
            try{work.RunWorkerAsync();}
            catch{work.Dispose();finishSetup();throw;}
        };
        check.RunWorkerAsync();
    }
}
