using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

// Each visible page owns a gate. The worker advances a copy, so a discarded
// callback (navigation, a scan or a hidden window) cannot consume an update.
sealed class PostPlayGate {
    string accepted,pending;
    bool played;
    DateTime retryAt;
    int failures;
    string locked,unreadable;
    int timingRetries;
    DateTime inventoryDue;
    DateTime reviewedContent;
    internal bool ReviewContent(string stamp,DateTime now) {
        if(played || String.IsNullOrEmpty(stamp) || accepted!=stamp || pending!=null ||
            reviewedContent==default(DateTime))return false;
        if(now>=reviewedContent && now-reviewedContent<TimeSpan.FromSeconds(30))return false;
        reviewedContent=now;
        return true;
    }
    // Only this page's selected game. Check names infrequently, then include
    // new files in BOTH stability samples until the full reader accepts them.
    // Arrays are replaced, never mutated, so a discarded Copy is harmless.
    internal string[] Discovered {get;private set;}
    internal void CheckInventory(Game g,GameFrameSettings.Preference setting,DateTime now,int budget=512){
        if(setting==null||g.AppId=="3669870"||now<inventoryDue)return;
        bool overLimit=setting.Inputs.Length==0&&setting.State==FgSetting.Conflict;
        if(!overLimit&&setting.Inputs.Length==0&&setting.State!=FgSetting.WaitingFile)return;
        inventoryDue=now.AddSeconds(30);
        var added=new List<string>();
        try{
            foreach(var file in GraphicsSwitch.PlayerFiles(g,budget).Except(setting.Inputs,StringComparer.OrdinalIgnoreCase))
                added.Add(file);
            if(overLimit)played=true; // Back under the limit, possibly zero files.
        }catch(GraphicsSwitch.ProbeLimit){
            // Keep earlier hits as hints only. The normal reader always
            // checks the full set before exposing an action.
            if(overLimit||added.Count==0)return;
        }catch(GraphicsSwitch.SettingsConflict){
            if(!overLimit)played=true;
            return;
        }catch(Exception ex){
            // An inconclusive quick search cannot invalidate a known session.
            // The normal exit check still runs even if this directory is large.
            if(Game.DiskFault(ex))throw;
            return;
        }
        Discovered=added.Count==0?null:added.ToArray();
    }
    internal PostPlayGate Copy(){return (PostPlayGate)MemberwiseClone();}
    internal bool Due(string stamp,bool running,bool explicitRead,DateTime now){
        if(running){played=true;pending=null;retryAt=DateTime.MinValue;timingRetries=0;locked=null;}
        if(explicitRead)return true;
        if(running)return false;
        if(!played&&accepted==stamp){pending=null;return false;}
        if(pending!=stamp){pending=stamp;return false;}
        return now>=retryAt;
    }
    internal void Complete(string stamp){
        accepted=stamp;pending=null;played=false;failures=0;retryAt=DateTime.MinValue;
        locked=unreadable=null;timingRetries=0;Discovered=null;
    }
    internal bool RetrySettingsOnly(string stamp){return locked!=null&&stamp==locked;}
    internal void Finish(PostPlay data,string stamp,DateTime now){
        // A locked preference must not cause another 64 MB timing parse on
        // every retry. Retry torn timing twice, then wait for a changed file.
        if(data==null||data.SettingsUnavailable){
            locked=stamp;Failed(now);return;
        }
        if(data.TimingIncomplete){
            if(unreadable!=stamp){unreadable=stamp;timingRetries=0;}
            if(++timingRetries<=2){Failed(now);return;}
        }
        Complete(stamp);
        reviewedContent=now;
    }
    internal bool Stable(string before,string after,bool started){
        if(!started&&before==after)return true;
        played=true;pending=null;
        return false;
    }
    internal void Failed(DateTime now){
        played=true;pending=null;
        failures=Math.Min(4,failures+1);
        retryAt=now.AddSeconds(5*(1<<failures));
    }
}

// Metadata is a change hint only. Recheck the selected installation and use
// the normal settings and session readers before displaying any new evidence.
sealed class PostPlay {
    internal GameFrameSettings.Preference Setting;
    internal SessionHistory Report;
    internal Live Session;
    internal string Evidence,Warning;
    internal bool SettingsUnavailable,TimingIncomplete;
    internal static bool Eligible(Game g){
        return g!=null&&g.Install!=null&&g.Install.Id==g.AppId&&g.Info.Id==g.AppId&&g.Info.Eligible&&
            !g.Blocked&&!g.Ambiguous&&!g.Deferred&&!g.BrowseOnly&&!g.Incomplete&&!g.Recomp&&!g.Desktop&&
            !g.Info.Protected&&g.FoundFG&&g.Root!=null&&g.Exe!=null&&g.Dir!=null&&g.Plugin!=null&&
            String.Equals(g.Root,g.Install.Root,StringComparison.OrdinalIgnoreCase)&&
            String.Equals(Path.GetDirectoryName(g.Exe),g.Dir,StringComparison.OrdinalIgnoreCase)&&
            Catalog.Under(g.Exe,g.Root)&&Catalog.Under(Path.Combine(g.Plugin,"nvngx_dlssg.dll"),g.Root)&&
            (GameFrameSettings.Known(g)||Deck.VerifiedEncore(g));
    }
    static string Stamp(string path,bool required=false){
        if(path==null)return "-";
        FileAttributes a;
        try{a=File.GetAttributes(path);}
        catch(FileNotFoundException){if(required)throw;return "-";}
        catch(DirectoryNotFoundException){if(required)throw;return "-";}
        if((a&(FileAttributes.ReparsePoint|FileAttributes.Directory|FileAttributes.Offline|FileAttributes.System))!=0)
            throw new IOException("Expected a regular local file.");
        Game.CheckPath(Path.GetDirectoryName(path));
        var info=new FileInfo(path);
        return info.Length+"/"+info.CreationTimeUtc.Ticks+"/"+info.LastWriteTimeUtc.Ticks;
    }
    internal static string Installation(Game g){
        if(!Eligible(g))throw new IOException("Rescan the installation.");
        return TrialOutput.Digest(g.Install.Key,g.Exe,g.Plugin,Stamp(g.Exe,true),
            Stamp(Path.Combine(g.Plugin,"sl.dlss_g.dll"),true),Stamp(Path.Combine(g.Plugin,"nvngx_dlssg.dll"),true),
            g.HasEncore?Stamp(g.At("FrameDeck-Encore.txt")):null);
    }
    static string OptionalStamp(string path){
        try{return Stamp(path);}
        catch(Exception ex){if(Game.DiskFault(ex))throw;return "unavailable";}
    }
    static string SettingStamp(string path){
        if(path==null)return "-";
        try{return SettingsSweep.Identity(path);}
        catch(FileNotFoundException){return "-";}
        catch(DirectoryNotFoundException){return "-";}
        catch(IOException ex){if(Game.DiskFault(ex))throw;return "unavailable";}
        catch(UnauthorizedAccessException){return "unavailable";}
    }
    internal static string RelatedStamp(Game g,string file,string expected=null,string[] inputs=null){
        return String.Join("|",GraphicsSwitch.RelatedFiles(g,file,expected,inputs)
            .Distinct(StringComparer.OrdinalIgnoreCase).Select(path=>path+"="+SettingStamp(path)));
    }
    internal static string Fingerprint(Game g,GameFrameSettings.Preference setting,bool timing,WatchNotice notice,
        PostPlayGate gate=null,bool probe=false){
        if(g.CheckedFiles==null||Installation(g)!=g.CheckedFiles)throw new IOException("Game files changed.");
        if(probe)gate.CheckInventory(g,setting,DateTime.UtcNow);
        var discovered=gate==null?null:gate.Discovered;
        string file=setting==null?null:setting.File;
        var inputs=setting==null?null:setting.Inputs;
        if(discovered!=null)inputs=inputs==null?discovered:inputs.Concat(discovered).ToArray();
        string prefix=timing?g.At("rtx-encore-logs"):null;
        return TrialOutput.Digest(g.CheckedFiles,g.Launcher==null?Stamp(g.Install.FileName,true):null,
            RelatedStamp(g,file,g.AppId=="2909400"?GameGraphics.IniPath(g.AppId):null,inputs),
            file,SettingStamp(file),notice==WatchNotice.SettingsChanged?"change":notice==WatchNotice.Unreadable?"locked":null,
            timing?OptionalStamp(Path.Combine(prefix,"rtx-encore-status.json")):null,
            timing?OptionalStamp(Path.Combine(prefix,"rtx-encore.log")):null,
            timing?OptionalStamp(Path.Combine(prefix,"rtx-encore_perf.csv")):null,
            timing?OptionalStamp(Path.Combine(RuntimeSet.Home,"fg-request-"+g.AppId+".txt")):null);
    }
    static void Verify(Game g){
        if(g.CheckedFiles==null||Installation(g)!=g.CheckedFiles)throw new IOException("Game files changed.");
        if(g.Launcher==null)g.Install.RequireCurrent(g);
        else{
            // Compare the recorded launcher and executable metadata without
            // starting a whole-library scan from this page.
            var item=g.Launcher;
            if(!String.Equals(item.Root,g.Root,StringComparison.OrdinalIgnoreCase)||
               item.Exe!=null&&!Catalog.Under(item.Exe,g.Root))throw new IOException("Launcher target changed.");
            if(item.Exe!=null)Stamp(item.Exe,true);
            if(OtherStores.Map(item).Key!=g.Install.Key)throw new IOException("Launcher files changed.");
        }
    }
    internal static PostPlay Read(Game g,bool full,bool timing,bool verified,CancellationToken cancel,bool retrySettingsOnly=false){
        cancel.ThrowIfCancellationRequested();
        var result=new PostPlay();
        if(verified){
            Verify(g);
            cancel.ThrowIfCancellationRequested();
            try{result.Setting=GameFrameSettings.Capture(g);}
            catch(Exception ex){
                if(Game.DiskFault(ex)||!timing)throw;
                if(retrySettingsOnly)return null;
                result.SettingsUnavailable=true;
            }
        }
        string binding=verified?(result.Setting==null?null:result.Setting.Binding):g.CheckedFGKey;
        cancel.ThrowIfCancellationRequested();
        if(timing){
            if(!full)result.Evidence=g.SessionProof(binding,cancel,out result.TimingIncomplete);
            else try{
                var request=GenerationRequest.When(g,binding);
                var state=result.Session=Live.Read(g);
                if(state==null)result.Warning="Play with Encore first. A report needs a matching session status and timing logs.";
                else{
                    result.Report=SessionHistory.Read(g,state,cancel);
                    try{result.Evidence=g.DescribeFG(binding,request,SessionHistory.Start(state.process),result.Report);}
                    catch(Exception ex){if(Game.DiskFault(ex))throw;result.Evidence="Saved DLSS FG request could not be confirmed.";}
                }
            }catch(OperationCanceledException){throw;}
            catch(SessionHistory.Insufficient ex){result.TimingIncomplete=true;result.Warning=ex.Message;}
            catch(Exception ex){
                if(Game.DiskFault(ex))throw;
                result.TimingIncomplete=true;
                result.Warning="Waiting for complete timing files from one matching Encore launch.";
            }
        }
        cancel.ThrowIfCancellationRequested();
        if(verified){
            Verify(g);
            if(result.Setting!=null)result.Setting.RequireSnapshot(GameFrameSettings.Capture(g));
        }
        return result;
    }
    internal static PostPlay Poll(Game g,PostPlayGate gate,GameFrameSettings.Preference prior,WatchNotice notice,
        bool full,bool timing,bool force,Func<bool> active,CancellationToken token,out bool running){
        token.ThrowIfCancellationRequested();
        running=active();
        string stamp=running&&!force?"":Fingerprint(g,prior,timing,notice,gate,!force);
        token.ThrowIfCancellationRequested();
        var now=DateTime.UtcNow;
        if(!gate.Due(stamp,running,force,now)) {
            // Metadata is a fast change hint. While the selected session is on
            // screen, occasionally verify the parsed preference even if timestamps
            // and file length stayed fixed. Skip the timing logs on a match.
            if(running || prior==null || !gate.ReviewContent(stamp,now))return null;
            token.ThrowIfCancellationRequested();
            Verify(g);
            var current=GameFrameSettings.Capture(g);
            token.ThrowIfCancellationRequested();
            running=active();
            if(running){gate.Stable(stamp,stamp,true);return null;}
            if(current.SameSnapshot(prior))return null;
        }
        var data=Read(g,full,timing,true,token,!force&&gate.RetrySettingsOnly(stamp));
        token.ThrowIfCancellationRequested();
        if(running)return data; // Explicit live snapshot, still due after exit.
        string accepted=data==null||data.SettingsUnavailable?stamp:Fingerprint(g,data.Setting,timing,null);
        string after=Fingerprint(g,prior,timing,notice,gate);
        running=active();
        if(!gate.Stable(stamp,after,running))return null;
        gate.Finish(data,accepted,DateTime.UtcNow);
        return data;
    }
}

partial class Deck {
    bool historyBusy;
    // Reuse the dashboard timer. No open file watchers, game launches, input,
    // library resets or changes to preferences on disk.
    Action FollowSession(Game g,bool full,Action<PostPlay> show,Action<bool> waiting){
        CancelHistory();
        historyRead=new CancellationTokenSource();
        var token=historyRead.Token;
        var dispatcher=view.Dispatcher;
        var gate=new PostPlayGate();
        int tab=section;
        bool timing=full||g.CanCheckSession,changedBuild=false;
        bool automatic=g.CheckedFiles!=null&&PostPlay.Eligible(g);
        string key=automatic?g.Install.Key:null,exe=g.Exe,files=g.CheckedFiles;
        var due=DateTime.MinValue;
        int request=1,finished=0;
        Func<bool> current=()=>!token.IsCancellationRequested&&Visible&&WindowState!=System.Windows.Forms.FormWindowState.Minimized&&!busy&&!diskStopped&&Enabled&&
            !checkingLaunch&&finder==null&&profile==g&&Selected==g&&page==0&&section==tab&&
            g.Exe==exe&&g.CheckedFiles==files&&(!automatic||PostPlay.Eligible(g)&&g.Install.Key==key);
        Action tick=delegate{
            if(historyBusy||!current()||request==finished&&(!automatic||DateTime.UtcNow<due))return;
            var prior=g.Preference;
            var watch=steamWatch;
            long pass=0;
            var notice=watch==null||!automatic?null:watch.Notice(key,out pass);
            if(WatchNotice.Invalidates(notice)){
                if(!changedBuild){changedBuild=true;gate=new PostPlayGate();show(new PostPlay{Warning=notice.Detail});waiting(false);}
                finished=request;return;
            }
            changedBuild=false;
            int reading=request;
            bool force=reading!=finished;
            var next=gate.Copy();
            historyBusy=true;
            ThreadPool.QueueUserWorkItem(delegate{
                PostPlay data=null;Exception error=null;
                bool running=false;
                try{
                    if(automatic)data=PostPlay.Poll(g,next,prior,notice,full,timing,force,
                        ()=>Lossless.Running(Path.GetFileNameWithoutExtension(exe)),token,out running);
                    else data=PostPlay.Read(g,full,timing,false,token);
                }catch(Exception ex){error=ex;data=null;next.Failed(DateTime.UtcNow);}
                if(dispatcher.HasShutdownStarted)return;
                dispatcher.BeginInvoke(new Action(delegate{
                    historyBusy=false;
                    if(IsDisposed||Disposing)return;
                    if(error!=null&&Game.DiskFault(error)){HaltMonitoring();return;}
                    if(!current()||prior!=g.Preference||watch!=steamWatch||request!=reading)return;
                    if(watch!=null&&automatic&&WatchNotice.Invalidates(watch.Notice(key)))return;
                    finished=reading;gate=next;
                    due=DateTime.UtcNow.AddSeconds(error==null?4:12);
                    if(error!=null)data=new PostPlay{Warning=automatic?
                        "Couldn’t verify this snapshot. FrameDeck will retry. Press F5 if the game was updated.":
                        "Couldn’t verify the session files. Check the installation and refresh."};
                    if(data!=null){
                        if(data.Setting!=null){
                            if(!data.Setting.SameSnapshot(prior)){
                                g.ShowPreference(data.Setting);
                                PreferenceUpdated(g);
                            }
                            if(watch!=null)watch.ReadBack(key,pass,notice);
                        }
                        show(data);
                    }
                    waiting(running);
                }));
            });
        };
        updatePage+=tick;
        tick();
        return delegate{request++;tick();};
    }
}
