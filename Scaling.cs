using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;

// Opening the standalone Steam app is separate from choosing a game profile.
// This path never takes a game path, changes a profile, or starts a renderer.
static class ScalingApp {
    internal const string Uri="steam://rungameid/993090";
    const string Consent="open-lossless-at-start-v1.txt";
    const string Choice="Steam 993090 on FrameDeck startup v1";
    internal static bool Enabled(string folder){return Enabled(folder,Consent,Choice);}
    internal static bool AtStartup(string home,bool stopped){return !stopped&&Enabled(home);}
    internal static bool Enabled(string folder,string name,string value){
        string path=Path.Combine(folder,name);
        return LauncherIndex.Check(path,false)&&SteamInstall.Regular(path)&&new FileInfo(path).Length<=128&&File.ReadAllText(path)==value;
    }
    internal static void Set(string folder,bool enable){Set(folder,enable,Consent,Choice);}
    internal static void Set(string folder,bool enable,string name,string value){
        if(!LauncherIndex.Check(folder,true)){
            if(!LauncherIndex.Check(Path.GetDirectoryName(folder),true))throw new IOException("Check the settings folder.");
            Directory.CreateDirectory(folder);
        }
        if(!LauncherIndex.Check(folder,true))throw new IOException("Check the settings folder.");
        string path=Path.Combine(folder,name);
        if(!enable){if(Enabled(folder,name,value))File.Delete(path);return;}
        if(Enabled(folder,name,value))return;
        string temp=path+"."+Guid.NewGuid().ToString("N");
        using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write))
        using(var writer=new StreamWriter(file))writer.Write(value);
        try{
            if(LauncherIndex.Check(path,false)&&SteamInstall.Regular(path)&&new FileInfo(path).Length<=128)
                File.Replace(temp,path,temp+".bak");
            else File.Move(temp,path);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    const string Quiet="lsfg-background-only-v1.txt";
    const string QuietChoice="Only launch a matched helper minimized v1";
    // Build 149 wrote a hold for On and no file for Off. Neither grants
    // visible startup. Only explicit consent in the current format does.
    const string AllowWindow="Allow automatic Steam window fallback v2";
    internal static bool QuietOnly(string home){
        try{return !Enabled(home,Quiet,AllowWindow);}
        catch(IOException ex){if(Game.DiskFault(ex))throw;return true;}
        catch(UnauthorizedAccessException){return true;}
    }
    internal static void SetQuietOnly(string home,bool enable){
        if(enable==QuietOnly(home))return;
        if(!enable){
            try{
                File.GetAttributes(Path.Combine(home,Quiet));
                if(!Enabled(home,Quiet,QuietChoice))throw new IOException("Unknown Lossless Scaling preference. Background only stays on.");
            }catch(FileNotFoundException){}catch(DirectoryNotFoundException){}
        }
        Set(home,!enable,Quiet,AllowWindow);
    }
    internal enum Launch { None, Manual, Background, Steam }
    internal static Launch StartupRequest(string home,bool stopped,bool queuedClick){
        if(stopped)return Launch.None;
        if(queuedClick)return Launch.Manual;
        if(!AtStartup(home,false))return Launch.None;
        return QuietOnly(home)?Launch.Background:Launch.Steam;
    }
    internal static string Registration(){
#if FRAMEDECK_TEST
        return null;
#else
        using(var key=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run",false)){
            var value=key==null?null:key.GetValue("LosslessScaling",null,Microsoft.Win32.RegistryValueOptions.DoNotExpandEnvironmentNames);
            return value==null?null:value as string??"";
        }
#endif
    }
    // The Run value is only corroboration. Never execute or parse its command.
    // Use the revalidated Steam installation and a fixed, argument-free path.
    internal static bool Registered(string file,string value){
        return !String.IsNullOrEmpty(file)&&file.Length>3&&file[1]==':'&&file[2]=='\\'&&
            file.EndsWith(@"\Lossless Scaling\LosslessScaling.exe",StringComparison.OrdinalIgnoreCase)&&
            file.IndexOfAny(new[]{'"','\r','\n','%'})<0&&Path.GetFullPath(file)==file&&
            String.Equals(value,"\""+file+"\" -StartMinimized",StringComparison.OrdinalIgnoreCase);
    }
    internal static ProcessStartInfo Minimized(string file){
        return new ProcessStartInfo(file,"-StartMinimized"){UseShellExecute=false,
            WorkingDirectory=Path.GetDirectoryName(file),WindowStyle=ProcessWindowStyle.Minimized};
    }
    internal static bool Plan(string file,string registration,bool quietOnly){
        if(Registered(file,registration))return true;
        if(quietOnly||registration!=null)throw new IOException("Minimized startup unavailable. Open LSFG manually or check the helper’s Windows startup entry.");
        return false;
    }
    internal static void StartMatched(string home,Game helper,string file,string identity,bool startup=false,Action<int> exited=null){
        if(Pending||Lossless.Running("LosslessScaling"))return;
        if(startup&&!AtStartup(home,false))return;
        bool quiet=Plan(file,Registration(),startup||QuietOnly(home));
        if(quiet!=(identity!=null))throw new IOException("Startup preference changed. Waiting to recheck.");
        if(!quiet){Open();return;}
        if(helper==null||helper.Install==null||helper.Install.Id!="993090"||!InstallWatch.Allowed(home,helper)||
            !String.Equals(Path.Combine(helper.Install.Root,"LosslessScaling.exe"),file,StringComparison.OrdinalIgnoreCase))
            throw new IOException("Check the helper installation and watched drive.");
        helper.Install.RequireCurrent(helper);
        using(var guard=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read)){
            if(!SteamInstall.Regular(file)||identity!=SettingsSweep.Identity(file)||!Registered(file,Registration()))
                throw new IOException("Lossless Scaling changed. Rescan before starting.");
            if(Pending||Lossless.Running("LosslessScaling")||startup&&!AtStartup(home,false))return;
            QuietWindow.Start(Minimized(file),exited);
            last=Stopwatch.StartNew();
        }
    }
    static volatile Stopwatch last;
    internal static bool Pending {get{return last!=null&&last.Elapsed<TimeSpan.FromSeconds(15);}}
    internal static string Open(){
        if(Lossless.Running("LosslessScaling"))return "Lossless Scaling is running. Use its tray icon to open settings.";
        if(Pending)return "Startup already requested. Give Lossless Scaling a moment to open.";
        using(Process.Start(new ProcessStartInfo(Uri){UseShellExecute=true})){}
        last=Stopwatch.StartNew();
        return "Asked Steam to open Lossless Scaling. Existing Auto Scale rules can activate when you focus a game.";
    }
}

// A broad match is enough to warn about stacking. Only one exact managed rule
// bound to an executable from the game scan is eligible to start the helper.
sealed class ScalingLink {
    internal string File,Issue="",Stamp;
    internal int Target;
    internal bool NeedsProof,ManualOnly,ExternalOnly,Shared;
    internal bool Matched {get{return Ready||ExternalOnly;}}
    internal bool Ready {get{return !ExternalOnly&&Issue==""&&!NeedsProof&&File!=null;}}
    internal ScalingLink Block(string why){Issue=why;return this;}
    internal bool Same(ScalingLink other){
        return other!=null&&Ready&&other.Ready&&Target==other.Target&&Stamp==other.Stamp&&
            String.Equals(File,other.File,StringComparison.OrdinalIgnoreCase);
    }
}

partial class Game {
    internal ScalingLink Scaling;
    internal bool AutoScaleScope;
    internal bool ManualScaling {get{return Scaling!=null&&Scaling.ManualOnly;}}
    internal bool ReviewScaling {get{return Scaling!=null&&Scaling.Issue!="";}}
    internal string ScannedBinary(string path){
        return binaries.FirstOrDefault(b=>SamePath(b,path)&&HasBinary(b));
    }
    internal bool DirectRenderer(string path){
        if(Launcher!=null)return ExternalTarget&&SamePath(path,Exe);
        if(Exe!=null)return SamePath(Exe,path);
        if(Shipping.Count!=0)return Shipping.Count==1&&SamePath(Shipping[0],path);
        return Info.LaunchFiles.Any(x=>{
            string file=x.Replace('/','\\');
            if(file.StartsWith(@".\"))file=file.Substring(2);
            return SamePath(file,path.Substring(Root.Length+1));
        });
    }
}

partial class Lossless {
    internal static bool NewConflict(Game g,string path,bool checkProtection=true,bool verifiedOff=false){
        foreach(var dir in new[]{g.Root,Path.GetDirectoryName(path)}.Distinct(StringComparer.OrdinalIgnoreCase)){
            Game.CheckPath(dir);
            foreach(string entry in Directory.EnumerateFileSystemEntries(dir)){
                var name=Path.GetFileName(entry).ToLowerInvariant();
                if(checkProtection&&Game.ProtectionMarker(name))return true;
                // Only the exact managed INI just verified Off may coexist.
                if(verifiedOff&&name=="dlssg_sm86.ini"&&Equal(entry,g.At("dlssg_sm86.ini")))continue;
                switch(name){
                    case "rtx-encore.jsonc":case "dlssg_sm86.ini":case "dlssg_to_fsr3.dll":case "dlssg_to_fsr3.ini":
                    case "optiscaler.ini":case "optiscaler.dll":case "lsfg.dll":case "framedeck-encore.txt":return true;
                }
            }
        }
        return false;
    }
    // The foreground name is a hint, never proof of a renderer. Read the
    // current profile even when a replacement XML kept its old timestamp.
    // Only eligible offline games get a game-side settings check.
    internal bool MatchesHint(Game g,ScalingLink hint){
        if(hint==null||hint.Issue!=""||!g.AutoScaleScope||hint.File==null||
           !(hint.ExternalOnly||hint.NeedsProof)||g.HasEncore||g.ListedManaged||g.OtherGenerator||g.Current!=0)return false;
        var profile=Own(g);
        if(profile==null||!Auto(profile)||!Equal(Value(profile,"Path"),hint.File)||hint.Target!=OwnedTarget(g)||
           hint.Shared!=Shared(profile)||StaleShared(g)||Overlaps(g,hint.File))return false;
        if(!GameFrameSettings.Known(g))return true;
        g.Install.RequireCurrent(g);
        var current=InspectLink(g);
        return current.Issue==""&&current.ExternalOnly==hint.ExternalOnly&&current.NeedsProof==hint.NeedsProof&&
            current.Stamp==hint.Stamp&&Equal(current.File,hint.File);
    }
    internal ScalingLink InspectLink(Game g){
        var s=new ScalingLink();
        var identity=g.Install??(g.AutoScaleScope?g.QueuedForScaling:null);
        if(g.Deferred||g.Root==null||identity==null||g.Ambiguous||g.Incomplete||g.Info.Id!=g.AppId||
            identity.Id!=g.AppId||!Equal(g.Root,identity.Root)||(!Equal(g.Info.Type,"Game")&&!Equal(g.Info.Type,"Demo")))
            return s.Block("Waiting for one complete, verified game installation. Check for a pending update.");
        if(g.HasEncore||g.Current!=0||g.OtherGenerator||g.ListedManaged)
            return s.Block("Another generator or mod is present. Keep only one frame generator enabled.");
        var own=Own(g);
        if(StaleShared(g))return s.Block("The shared profile points to an EXE missing from this scan. Review Shared games before replacing that filter in Lossless Scaling.");
        if(own==null&&ForGame(g).Any(p=>Value(p,"Title")==Title(g)))
            return s.Block("The saved profile points outside this installation. Review its path in Lossless Scaling.");
        if(own==null)return s.Block("This profile is managed in Lossless Scaling. FrameDeck will leave it alone.");
        s.Shared=Shared(own);
        string raw=Value(own,"Path");
        if(!Auto(own)||!OwnedTarget(g).HasValue||raw.Contains(";"))return s.Block("Review Auto Scale, Adaptive mode and the FPS target in Lossless Scaling.");
        s.File=g.ScannedBinary(raw);
        if(s.File==null)return s.Block("The saved EXE could not be verified in this installation. Check the game path.");
        s.Target=OwnedTarget(g).Value;
        if(Overlaps(g,s.File))
            return s.Block("More than one filter may apply. Review duplicate profiles and default Auto Scale.");
        try{GameFrameSettings.RequireExternalClear(g);}
        catch(Exception ex){
            if(Game.DiskFault(ex))throw;
            return s.Block("Review the existing Auto Scale rule in Lossless Scaling. "+ex.Message);
        }
        try{
            string dir=Path.GetDirectoryName(s.File);
            Game.CheckPath(dir);
            if(!SteamInstall.Regular(s.File))return s.Block("The game EXE changed. Check the installation.");
            bool queued=g.Install==null&&g.QueuedForScaling!=null;
            if(g.AutoScaleScope&&(queued||g.Blocked||g.Info.Protected||g.HasInputProxy&&SteamInstall.Regular(Path.Combine(dir,"dinput8.dll")))&&
                (queued||g.CanSelectExternal)&&!g.ReviewLaunch&&g.GenerationClear()&&
                !NewConflict(g,s.File,false)&&g.RendererOptions().Contains(s.File,StringComparer.OrdinalIgnoreCase)){
                s.ExternalOnly=true;
                return s;
            }
            if(queued)return s.Block("Update queued. Waiting for the installed game window.");
            if(g.Blocked||g.Info.Protected){
                s.ManualOnly=true;
                return s.Block("External profile saved. Check publisher rules before opening Lossless Scaling. Automatic external setup is off or needs review.");
            }
            bool helper;
            string loader=g.LoaderName(dir,true,out helper);
            if(loader!=null&&g.HasInputProxy&&Equal(loader,"dinput8.dll"))s.ManualOnly=true;
            if(loader!=null)return s.Block("Found "+loader+" beside the game. Check whether it loads another frame generator.");
            // ResolveLauncher also flags the same file at discovery time. A
            // signed helper alone is acceptable for an exact manifest target.
            bool directHelper=helper&&g.UnresolvedLoader&&g.Launcher!=null&&!g.Recomp&&
                Equal(g.Launcher.Exe,s.File)&&Equal(g.Exe,s.File)&&g.Info.LaunchFiles.Count==1&&
                Equal(g.Info.LaunchFiles[0],s.File.Substring(g.Root.Length+1));
            if(g.UnresolvedLoader&&!directHelper)return s.Block("A loader needs review. Recheck the game after any mod changes.");
            if(!g.GenerationClear()||NewConflict(g,s.File))return s.Block("Check for protection or another generator before using LSFG.");
            if(!directHelper&&!g.DirectRenderer(s.File)){
                if(g.Exe!=null||!g.CanObserve||g.Launcher!=null&&
                    (g.Launcher.Store!="Epic"||g.Launcher.Exe!=null||!g.CandidateRenderer(s.File)))
                    return s.Block("The launcher and profile do not identify the same game EXE.");
                s.NeedsProof=true;
            }
            s.Stamp=g.Stamp(s.File);
        }catch(Exception ex){
            if(Game.DiskFault(ex))throw;
            return s.Block("Cannot verify the game EXE. Check file access and rescan.");
        }
        return s;
    }
    internal bool CanStart(Game g){return InspectLink(g).Ready;}
}

// Session identity includes the start timestamp. A manual close stays closed
// even when the game loses focus, is rescanned or its PID is reused later.
sealed class ScalingSession {
    internal string Key,Message;
    internal RefreshGate.Sample Above;
    DateTime aboveAt;
    System.Diagnostics.Stopwatch aboveAge;
    internal bool AboveCurrent(DateTime now){
        var sample=Above;
        if(sample==null||sample.Display==null||aboveAge==null)return false;
        bool fresh=now>=aboveAt&&now<Next&&now-aboveAt<TimeSpan.FromSeconds(4)&&
            aboveAge.Elapsed<TimeSpan.FromSeconds(4);
        return DiagnosticRules.Refresh.Resolve(fresh,sample.Display.Known,
            sample.Rate>sample.Display.Hz,false,false)=="ABOVE";
    }
    internal void DeferStart(DateTime now,RefreshGate.Sample sample){
        aboveAt=now;aboveAge=System.Diagnostics.Stopwatch.StartNew();
        Above=sample;Message=sample.Detail;Next=now.AddSeconds(4);
    }
    internal DateTime Next,Requested,Seen;
    ScalingLink lastRule;
    internal void BindRule(ScalingLink current){
        if(lastRule!=null&&lastRule!=current&&!Consumed){
            Above=null;Next=DateTime.MinValue;transientFailures=0;Message=null;
        }
        lastRule=current;
    }
    int transientFailures;
    // Retry only a read blocked by a sharing/lock violation. Never retry
    // a start, a negative policy decision or a manual close on this path.
    internal void ReadFailure(DateTime now,Exception error){
        Wait(now,"Waiting to recheck. "+error.Message);
        var code=error.HResult&65535;
        if(!Consumed&&error is IOException&&(code==32||code==33)&&transientFailures<3)
            Next=now.AddSeconds(1<<transientFailures++);
    }
    internal bool Running,Failed;
    internal bool Consumed {get{return Running||Requested!=default(DateTime);}}
    internal bool Due(DateTime now){return !Consumed&&now>=Next;}
    internal void Wait(DateTime now,string message){
        Above=null;Message=message;Next=now.AddSeconds(20);
    }
    internal void Sent(DateTime now,bool quiet=false){
        Above=null;Requested=now;Message=quiet?"Requested minimized Lossless Scaling startup…":"Asked Steam to start Lossless Scaling…";
    }
    internal void Observe(DateTime now,bool present){
        if(present){Running=true;Message="Game matched   ·   Lossless Scaling is running";Failed=false;}
        else if(Running)Message="Lossless Scaling closed. It will stay closed for this game session.";
        else if(Consumed&&(now-Requested).TotalSeconds>=30){
            Failed=true;Message="Helper launch unconfirmed. Open Lossless Scaling from LSFG settings.";
        }
    }
}

sealed class ScalingStatus {
    internal readonly string Title,Detail;
    internal readonly bool Warning;
    ScalingStatus(string title,string detail,bool warning=false){Title=title;Detail=detail;Warning=warning;}
    internal static ScalingStatus Describe(ScalingLink link,string issue,bool running,ScalingSession session,DateTime now){
        if(issue!="")return new ScalingStatus(running?"Lossless Scaling is open   ·   Auto start paused":"Automatic start paused",
            issue+(running?" Existing Auto Scale rules can still run.":""),true);
        if(running)return new ScalingStatus("Lossless Scaling is open",
            "Optical-flow fallback. Capture and generated FPS are unknown. Check both counters in the FPS overlay during borderless play. If capture stalls and LS still shows Unscale, unscale once and refocus the game. Keep other generators off.");
        if(session!=null){
            if(session.Running)return new ScalingStatus("Closed for this session","Open Lossless Scaling directly to use it again before restarting the game.");
            if(session.Failed)return new ScalingStatus("Helper launch unconfirmed",session.Message??"Check Lossless Scaling.",true);
            if(session.Consumed)return new ScalingStatus("Start requested",session.Message);
            if(session.Above!=null&&!session.AboveCurrent(now))
                return new ScalingStatus("Refresh check expired","Return to the game for a fresh display check.");
            if(session.Above!=null)return new ScalingStatus("Native  ·  Above display refresh",session.Above.Detail);
            if(session.Next>now)return new ScalingStatus("Waiting to retry",session.Message,true);
        }
        if(link.NeedsProof)return new ScalingStatus("Waiting for gameplay","Keep the game in focus so FrameDeck can verify 3D activity from the saved executable.");
        return new ScalingStatus("Ready to start with the game",link.ExternalOnly?
            "Lossless Scaling checks the game window against its saved path. Minimized startup is preferred.":
            "FrameDeck prefers minimized startup once when the game gets focus.");
    }
}

partial class Deck {
    // Refresh only the profile bindings when Lossless Scaling saves preferences.
    // Never run Auto setup or a full library scan in response to an XML edit.
    DateTime profileWrite,nextProfileCheck;
    bool readingProfiles;
    // XML alone does not determine a link's status. A manual check, an
    // automatic audit and a post-play read can each change the game setting.
    long preferenceRevision;
    void PreferenceUpdated(Game game){
        if(game.Scaling==null&&game.External=="")return;
        preferenceRevision++;
        profileWrite=nextProfileCheck=DateTime.MinValue;
    }
    void RefreshScaling(){
        if(ScalingApp.Pending||readingProfiles||checkingScale||polling||busy||!Enabled||finder!=null||games.Count==0||DateTime.UtcNow<nextProfileCheck)return;
        nextProfileCheck=DateTime.UtcNow.AddSeconds(6);
        DateTime stamp=File.GetLastWriteTimeUtc(Lossless.FileName);
        long revision=preferenceRevision;
        if(profileWrite==stamp||stamp>DateTime.UtcNow.AddSeconds(-2)&&stamp<=DateTime.UtcNow)return;
        var inventory=games;
        var current=inventory.Where(g=>!g.Deferred&&(g.Install!=null||g.QueuedForScaling!=null)).ToArray();
        var original=current.Select(g=>g.Scaling).ToArray();
        var labels=new string[current.Length];
        var links=new ScalingLink[current.Length];
        readingProfiles=true;
        var worker=new BackgroundWorker();
        worker.DoWork+=delegate{
            var ls=File.Exists(Lossless.FileName)?Lossless.Survey(Lossless.FileName):null;
            for(int i=0;i<current.Length;i++){
                var g=current[i];
                labels[i]=ls==null?"":ls.ProfileLabel(g);
                if(labels[i]!="")links[i]=ls.InspectLink(g);
            }
        };
        worker.RunWorkerCompleted+=delegate(object sender,RunWorkerCompletedEventArgs e){
            worker.Dispose();readingProfiles=false;
            if(IsDisposed||diskStopped)return;
            if(e.Error!=null){
                if(Game.DiskFault(e.Error)){HaltMonitoring();return;}
                nextProfileCheck=DateTime.UtcNow.AddSeconds(30);
                Notify("Cannot refresh Lossless Scaling profiles. "+e.Error.Message);return;
            }
            if(busy||!Enabled||games!=inventory||revision!=preferenceRevision||!original.SequenceEqual(current.Select(g=>g.Scaling)))return;
            profileWrite=stamp;
            bool changed=false;
            for(int i=0;i<current.Length;i++){
                var g=current[i];var before=original[i];var after=links[i];
                if(g.External==labels[i]&&(before==after||before!=null&&after!=null&&before.Issue==after.Issue&&
                    before.Shared==after.Shared&&before.ExternalOnly==after.ExternalOnly&&before.ManualOnly==after.ManualOnly&&before.NeedsProof==after.NeedsProof&&before.Stamp==after.Stamp&&before.File==after.File&&before.Target==after.Target))continue;
                g.External=labels[i];g.Scaling=after;changed=true;
            }
            if(changed){
                indexed=null;
                if(Visible&&view!=null&&finder==null){Filter();if(page==2)SettingsPage();}
            }
        };
        worker.RunWorkerAsync();
    }
    bool scalingStartup,scalingQueued;
    void StartScalingIfDue(){
        if(!scalingStartup&&!scalingQueued)return;
        bool requested=scalingQueued;
        scalingStartup=scalingQueued=false;
        // A queued click is independent of both startup and profile coverage.
        var request=ScalingApp.StartupRequest(Home,diskStopped,requested);
        if(request==ScalingApp.Launch.None)return;
        if(request==ScalingApp.Launch.Manual){OpenScalingApp();return;}
        if(ScalingApp.Pending||Lossless.Running("LosslessScaling"))return;
        if(request==ScalingApp.Launch.Steam){
            if(ScalingApp.StartupRequest(Home,diskStopped,false)==ScalingApp.Launch.Steam)OpenScalingApp();
            return;
        }
        Game helper;
        var file=HelperFile(games,out helper);
        if(!ScalingApp.Registered(file,ScalingApp.Registration())||!InstallWatch.Allowed(Home,helper)){
            Notify("Background start unavailable. Check the Lossless Scaling installation or use LSFG to open it manually.");
            return;
        }
        ScalingApp.StartMatched(Home,helper,file,SettingsSweep.Identity(file),true,code=>HelperStopped(null,code));
    }
    void HelperStopped(ScalingSession session,int code){
        if(IsDisposed||Disposing||!IsHandleCreated)return;
        BeginInvoke(new Action(delegate{
            if(IsDisposed||Disposing||Lossless.Running("LosslessScaling"))return;
            string detail=code==0?"Lossless Scaling closed during startup. It will stay closed.":
                "Lossless Scaling exited during startup (code "+code+"). Open LSFG manually to check the error.";
            if(session!=null){session.Failed=true;session.Message=detail;}
            Notify(detail);
        }));
    }
    void ToggleQuietOnly(){
        bool next=!ScalingApp.QuietOnly(Home);
        if(!next&&!Ask("Allow automatic startup to open a Lossless Scaling window through Steam? This can happen at startup or when a matching game gets focus.","Allow visible startup"))return;
        ScalingApp.SetQuietOnly(Home,next);
        if(ScalingApp.QuietOnly(Home)!=next)Notify("Check the background startup preference. It could not be changed.");
    }
    void OpenScalingApp(){
        if(busy){
            if(diskStopped){Notify("Wait for the drive check to finish before opening Lossless Scaling.");return;}
            scalingQueued=true;
            Notify("Lossless Scaling will open when the current operation finishes.");
            return;
        }
        scalingStartup=scalingQueued=false;
        string message;
        try{message=ScalingApp.Open();}
        catch(Exception){message="Couldn’t open Lossless Scaling. Check that Steam is installed and signed in.";}
        if(Visible&&view!=null)Notify(message);
        else if(tray.Visible)tray.ShowBalloonTip(4000,"FrameDeck",message,System.Windows.Forms.ToolTipIcon.Info);
    }
    void ToggleCoverage(){
        bool enable=!AdaptiveCoverage.Enabled(Home);
        if(enable&&(!AutoInstall.Full(Home)||steamWatch==null)){Notify("Enable Auto setup and Watch Steam installs first.");return;}
        if(enable&&!Ask("Combine identical FrameDeck rules into one games profile and include new games and online titles? Startup settings stay separate. Custom rules stay separate. Lossless Scaling may restart while games are closed. Check publisher rules and leave other frame generation off.","Enable Auto Scale"))return;
        AdaptiveCoverage.Set(Home,enable);
        if(steamWatch!=null)LoadLibrary(true);
        if(!enable)Notify("Automatic profile setup stopped. Saved rules remain in Lossless Scaling.");
    }
    void ToggleScalingStartup(){
        bool enable=!ScalingApp.Enabled(Home);
        if(enable&&!Ask("Start Lossless Scaling once with FrameDeck, including at sign-in? Background only applies even without a game. Existing Auto Scale rules can activate, including in online games. Check publisher rules and keep other frame generators off.","Open with FrameDeck"))return;
        ScalingApp.Set(Home,enable);
        if(!enable)scalingStartup=false;
    }
    const string ScalingOff="disable-ls-start.txt";
    bool ScalingEnabled {get{return !File.Exists(Path.Combine(Home,ScalingOff));}}
    void ToggleScaling(){
        string path=Path.Combine(Home,ScalingOff);
        if(ScalingEnabled){
            Directory.CreateDirectory(Home);Game.CheckPath(Home);
            using(File.Open(path,FileMode.CreateNew,FileAccess.Write)){}
        }else if(SteamInstall.Regular(path)){Game.CheckPath(Home);File.Delete(path);}
    }
    static string HelperFile(IEnumerable<Game> inventory,out Game helper){
        var items=inventory.Where(g=>g.AppId=="993090").ToArray();
        helper=items.Length==1?items[0]:null;
        if(helper==null||helper.Launcher!=null||helper.Install==null||helper.Ambiguous||helper.Deferred||helper.Incomplete||
            helper.Root==null||!helper.CouldRun("LosslessScaling.exe")||helper.Install.Id!="993090"||!String.Equals(helper.Install.Root,helper.Root,StringComparison.OrdinalIgnoreCase))return null;
        return Path.Combine(helper.Root,"LosslessScaling.exe");
    }
    internal static bool HelperRunning(string exe){
        if(exe==null)return false;
        var list=Process.GetProcessesByName("LosslessScaling");
        try{
            using(var local=Process.GetCurrentProcess())
                return list.Length==1&&list[0].SessionId==local.SessionId&&
                    String.Equals(list[0].MainModule.FileName,exe,StringComparison.OrdinalIgnoreCase);
        }catch(InvalidOperationException){return false;}catch(Win32Exception){return false;}
        finally{foreach(var p in list)p.Dispose();}
    }
    internal static string VerifyStart(Game g,Game helper,string exe,string home,ScalingLink link){
        if(Hardware.Current.AvoidExternal(g))return Hardware.Current.Guide(g);
        if(exe==null||!InstallWatch.Allowed(home,helper)||!SteamInstall.Regular(exe))return "Check the Steam installation of Lossless Scaling and its drive.";
        if(!AutoInstall.Full(home)||!InstallWatch.Allowed(home,g)||!AutoInstall.AllowsFocus(home,g,link)||g.TuningPaused)
            return "Automatic setup is paused or this game is outside the watched drives.";
        helper.Install.RequireCurrent(helper);
        g.Install.RequireCurrent(g);
        if(!link.Same(new Lossless(Lossless.FileName).InspectLink(g)))return "The profile or game changed. Review LSFG settings.";
        return null;
    }

    readonly Dictionary<string,ScalingSession> scalingSessions=new Dictionary<string,ScalingSession>(StringComparer.OrdinalIgnoreCase);
    bool checkingScale;
    ScalingSession Latest(Game g){
        ScalingSession session;
        return g.Scaling!=null&&g.Scaling.File!=null&&scalingSessions.TryGetValue(g.Scaling.File,out session)?session:null;
    }
    void CheckRequests(){
        var pending=scalingSessions.Values.Where(x=>x.Consumed&&!x.Running&&!x.Failed).ToArray();
        if(pending.Length==0)return;
        Game helper;
        bool found=HelperRunning(HelperFile(games,out helper));
        foreach(var session in pending){
            session.Observe(DateTime.UtcNow,found);
            if(session.Failed)Notify(session.Message);
        }
    }
    static bool CanHint(string home,InstallWatch watch,Game g,ScalingLink link){
        return link!=null&&g.AutoScaleScope&&(link.ExternalOnly||link.NeedsProof)&&
            AdaptiveCoverage.Active(home,watch)&&!g.TuningPaused&&AutoInstall.AllowsFocus(home,g,link)&&
            (g.QueuedForScaling!=null?watch.Includes(g,true):InstallWatch.Allowed(home,g));
    }
    void EnsureLossless(Game expected=null){
        if(checkingScale||readingProfiles||diskStopped||busy||finder!=null||!Enabled||steamWatch==null)return;
        CheckRequests();
        string key;Game hint;
        var g=Compare.ExternalFocus(games,out key,out hint);
        if(hint!=null)g=hint;
        if(g==null||expected!=null&&expected!=g||g.RecompCrash||Hardware.Current.AvoidExternal(g))return;
        var trace=TraceFor(g);
        if(trace!=null&&trace.SessionKey!=null&&trace.SessionKey!=key)trace=null;
        if(trace!=null)trace.Mark("Matched focused scaling rule");
        var link=g.Scaling;
        var session=Latest(g);
        var now=DateTime.UtcNow;
        if(session==null||session.Key!=key){
            session=new ScalingSession{Key=key};scalingSessions[link.File]=session;
        }
        session.BindRule(link);session.Seen=now;
        Game helper;
        string exe=HelperFile(games,out helper);
        bool wasFailed=session.Failed;
        session.Observe(now,HelperRunning(exe));
        if(!wasFailed&&session.Failed)Notify(g.Name+"   ·   "+session.Message);
        if(!session.Due(now))return;
        if(!ScalingEnabled){if(trace!=null)trace.Mark("Automatic scaling off");return;}
        if(profileWrite!=File.GetLastWriteTimeUtc(Lossless.FileName)){
            if(trace!=null)trace.Mark("Settings changed");
            RefreshScaling();return;
        }
        if(hint!=null&&(ScalingApp.Pending||Lossless.Running("LosslessScaling")||!CanHint(Home,steamWatch,hint,link)||
            profileWrite!=File.GetLastWriteTimeUtc(Lossless.FileName)))return;
        var inventory=games;var watch=steamWatch;
        string home=Home;
        string launchIdentity=null,verifiedProfile=null;
        RefreshGate.Sample above=null;
        session.Message="Checking the focused game and its profile…";
        if(trace!=null)trace.Mark("Profile check queued");
        checkingScale=true;
        var check=new BackgroundWorker();
        check.DoWork+=delegate(object sender,DoWorkEventArgs e){
            if(trace!=null)trace.Mark("Profile worker running");
            // Repeat only the lightweight process counter while staying native.
            // Run full profile and installation validation before a launch.
            if(hint==null&&!ScalingApp.Pending&&!Lossless.Running("LosslessScaling")&&
                RefreshGate.Eligible(g,link,AutoInstall.Choice(home,g,link.File))&&
                RefreshGate.Enabled(home)&&AutoInstall.Full(home)&&InstallWatch.Allowed(home,g)){
                if(trace!=null)trace.Mark("Refresh sample started");
                above=RefreshGate.Read(key,link.File,trace);
                if(trace!=null)trace.Mark(above==null?"No sustained above-refresh sample":"Above refresh");
                if(above!=null)return;
            }
            if(trace!=null)trace.Mark("Verifying current game and profile");
            verifiedProfile=ScalingStamp();
            if(hint==null)e.Result=VerifyStart(g,helper,exe,home,link);
            else if(!new Lossless(Lossless.FileName).MatchesHint(g,link))
                e.Result="Profile or graphics settings changed. Check Game setup before starting LSFG.";
            if(e.Result==null&&ScalingApp.Plan(exe,ScalingApp.Registration(),ScalingApp.QuietOnly(home))){
                if(helper==null||!InstallWatch.Allowed(home,helper)||!SteamInstall.Regular(exe))
                    throw new IOException("Review the Lossless Scaling installation.");
                helper.Install.RequireCurrent(helper);
                launchIdentity=SettingsSweep.Identity(exe);
            }
        };
        check.RunWorkerCompleted+=delegate(object sender,RunWorkerCompletedEventArgs e){
            check.Dispose();checkingScale=false;
            if(trace!=null)trace.Mark(e.Error!=null||e.Result!=null?"Verification held":"Profile check returned");
            if(IsDisposed)return;
            if(e.Error!=null&&Game.DiskFault(e.Error)){HaltMonitoring();return;}
            if(diskStopped||busy||g.RecompCrash||inventory!=games||watch!=steamWatch||g.Scaling!=link||!Enabled||finder!=null)return;
            try{
                if(e.Error!=null){session.ReadFailure(DateTime.UtcNow,e.Error);Notify(g.Name+"   ·   "+session.Message);return;}
                if(e.Result!=null){session.Wait(DateTime.UtcNow,(string)e.Result);return;}
                string confirm;
                if(profileWrite!=File.GetLastWriteTimeUtc(Lossless.FileName)||!ScalingEnabled||Hardware.Current.AvoidExternal(g))return;
                if(hint!=null){
                    Game confirmHint;
                    if(!CanHint(home,watch,hint,link))return;
                    Compare.ExternalFocus(inventory,out confirm,out confirmHint);
                    if(confirmHint!=hint||confirm!=key)return;
                }else if(!AutoInstall.Full(home)||!InstallWatch.Allowed(home,g)||!AutoInstall.AllowsFocus(home,g,link)||g.TuningPaused||
                    Compare.ExternalFocus(inventory,out confirm)!=g||confirm!=key)return;
                if(Lossless.Running("LosslessScaling")){
                    if(HelperRunning(exe))session.Observe(DateTime.UtcNow,true);
                    else session.Wait(DateTime.UtcNow,"A different Lossless Scaling instance is open. Check Steam.");
                    return;
                }
                if(ScalingApp.Pending){session.Wait(DateTime.UtcNow,"Waiting for Lossless Scaling to open.");return;}
                if(above!=null){
                    if(RefreshGate.Enabled(home)&&RefreshGate.Eligible(g,link,AutoInstall.Choice(home,g,link.File))){
                        session.DeferStart(DateTime.UtcNow,above);
                    }
                    return;
                }
                if(verifiedProfile==null||verifiedProfile!=ScalingStamp()){
                    if(trace!=null)trace.Mark("Settings changed");
                    profileWrite=nextProfileCheck=DateTime.MinValue;
                    Notify("Scaling settings changed. Rechecking before automatic startup.");return;
                }
                if(trace!=null)trace.Mark("Helper requested");
                session.Sent(DateTime.UtcNow,launchIdentity!=null);
                ScalingApp.StartMatched(home,helper,exe,launchIdentity,false,code=>{
                    if(trace!=null)trace.Mark("Helper exited during startup");
                    HelperStopped(session,code);
                });
                if(trace!=null)trace.Mark("Helper start returned");
                Notify(g.Name+"   ·   "+session.Message);
            }catch(Exception ex){
                if(Game.DiskFault(ex)){HaltMonitoring();return;}
                if(trace!=null)trace.Mark("Helper start failed");
                if(session.Consumed)session.Failed=true;
                session.Wait(DateTime.UtcNow,"Could not start Lossless Scaling. "+ex.Message);
                Notify(g.Name+"   ·   "+session.Message);
            }
        };
        check.RunWorkerAsync();
    }
}
