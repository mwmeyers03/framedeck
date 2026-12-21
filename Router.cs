using System;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Forms;

enum Route { Skip, Keep, Encore, Upgrade, Adaptive, Recover }
static class Router {
    public const string Consent="FrameDeck / Auto setup v5 / Encore 2.7.0 / Streamline 2.14.16 / LSFG";
    static bool GameType(Game g){
        return String.Equals(g.Info.Type,"Game",StringComparison.OrdinalIgnoreCase)||String.Equals(g.Info.Type,"Demo",StringComparison.OrdinalIgnoreCase);
    }
    public static string RenderExe(Game g){
        if(g.Deferred||g.Root==null)return null;
        if(g.Launcher!=null)return g.ExternalTarget?g.Exe:null;
        if(g.Exe!=null)return g.Exe;
        if(g.Shipping.Count==1)return g.Shipping[0];
        if(g.Shipping.Count>1)return null;
        var list=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(string raw in g.Info.LaunchFiles){
            string rel=raw.Replace('/','\\').TrimStart('\\');
            if(Game.ProtectionPath(rel)||rel.IndexOf(':')>=0||rel.Contains("..")||rel.IndexOfAny(Path.GetInvalidPathChars())>=0)continue;
            string file=Path.Combine(g.Root,rel);
            string n=Path.GetFileName(file).ToLowerInvariant();
            if(new[]{"server","launcher","editor","config","uninstall","updater","crash","diagnostic","bootstrap","soundtrack","artwork","benchmark","redist","setup","helper"}.Any(n.Contains))continue;
            if(Catalog.Under(file,g.Root)&&File.Exists(file))list.Add(file);
        }
        return list.Count==1?list.First():null;
    }
    static Route Decide(Game g,Route kind,string why){g.Decision=why;return kind;}
    public static Route Choose(string home,Game g,Lossless ls){
        if(g.BrowseOnly)return Decide(g,Route.Keep,"Library only. No automatic changes.");
        if(g.Deferred)return Decide(g,Route.Skip,"Cached only. No game changes.");
        if(g.Ambiguous||g.Incomplete||g.Blocked||g.Info.Protected||g.Root==null)return Decide(g,Route.Skip,"Protected or incomplete. Left untouched.");
        if(g.RecompCrash)return Decide(g,Route.Keep,"RecompLauncher reported a fatal error. Automatic setup skipped.");
        if(g.Recomp&&(!g.ExternalTarget||!g.GenerationClear()))return Decide(g,Route.Keep,g.RecompReason());
        if(g.Launcher!=null&&!g.Watched&&!g.HasEncore)return Decide(g,Route.Keep,g.Reason);
        if(g.HasEncore)return Decide(g,Route.Keep,"Encore installed. Check the live session for activation.");
        if(Package.Managed(g))return Decide(g,Route.Keep,"Existing SM86 configuration retained.");
        if(RuntimeSet.Active(g))return Decide(g,Route.Recover,"Interrupted update. Restore the saved runtime files.");
        if(!GameType(g)||g.AppId==null||g.AppId!=g.Info.Id)return Decide(g,Route.Skip,"No verified game launch record.");
        if(AutoInstall.Held(home,g))return Decide(g,Route.Keep,"Manual choice preserved.");
        if(g.TuningPaused)return Decide(g,Route.Keep,"Tuning paused. No automatic setup changes.");
        if(ls!=null&&(ls.Custom(g)||ls.StaleShared(g)||ls.SharedBlocked||ls.OwnedPath(g)!=null&&!ls.Enabled(g)))return Decide(g,Route.Keep,"Custom Lossless Scaling profile preserved.");
        if(g.OtherGenerator)return Decide(g,Route.Skip,"Another frame generator is already present.");
        var gpu=Hardware.Current;
        if(gpu.AvoidExternal(g))return Decide(g,Route.Keep,gpu.Guide(g));
        var preference=AutoInstall.Load(home);
        if(preference.Invalid)return Decide(g,Route.Keep,"Check Auto setup in Settings.");
        bool mods=gpu.Legacy&&!preference.External;
        if(mods&&g.EncoreReady){
            if(g.Watched&&g.Info.Eligible&&InstallWatch.Allowed(home,g))
                return Decide(g,Route.Encore,"Launcher record and signed NVIDIA plugins match.");
            return Decide(g,Route.Skip,"Encore ready. Use Install Encore Dynamic to change this existing setup.");
        }
        if(mods&&g.Ready&&g.Info.Eligible&&Encore.Candidate(g))
            return Decide(g,Route.Encore,"Use the installed DLSS-G and Streamline pair.");
        if(mods&&preference.Full&&RuntimeSet.UpgradeCandidate(g)&&InstallWatch.Allowed(home,g))
            return Decide(g,Route.Upgrade,g.Upgrade.Summary+" Originals will be backed up.");
        if(g.External!="")return Decide(g,Route.Keep,"LSFG Adaptive already configured.");
        if(g.OtherGenerator||g.UnresolvedLoader||Encore.KnownLayout(g))return Decide(g,Route.Skip,"Existing mods need review. Automatic changes skipped.");
        if(ls==null)return Decide(g,Route.Skip,"Lossless Scaling is unavailable.");
        if(ls.SharedBlocked)return Decide(g,Route.Keep,"Review the shared games profile in Lossless Scaling before adding games.");
        if(RenderExe(g)==null)return Decide(g,Route.Skip,"Waiting for gameplay to identify the rendering executable.");
        return Decide(g,Route.Adaptive,"Set up external LSFG Adaptive.");
    }

    // Close only the user's existing LS instance, politely, when we actually need to edit XML.
    internal sealed class Session:IDisposable {
        string restart=null;
        string restartIdentity=null;
        bool minimized=false;
        internal static ProcessStartInfo RestartPlan(string path,string identity,bool expectedMinimized,string registration,bool quietOnly){
            if(!SteamInstall.Regular(path)||SettingsSweep.Identity(path)!=identity||
                ScalingApp.Plan(path,registration,quietOnly)!=expectedMinimized)
                throw new IOException("Lossless Scaling changed. Check the helper before reopening.");
            return expectedMinimized?ScalingApp.Minimized(path):new ProcessStartInfo(path){
                UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(path),WindowStyle=ProcessWindowStyle.Hidden};
        }
        public void Pause(){
#if !FRAMEDECK_TEST
            if(ScalingApp.Pending)throw new IOException("Lossless Scaling is starting. Wait a moment before changing profiles.");
            var apps=Process.GetProcessesByName("LosslessScaling");
            try{
                if(apps.Length==0)return;
                if(apps.Length!=1)throw new IOException("Close duplicate Lossless Scaling sessions.");
                if(Lossless.ActiveProfileRunning())
                    throw new IOException("An Auto Scale filter may be active. Exit Lossless Scaling from the tray when finished, then try again.");
                var ls=apps[0];string path=ls.MainModule.FileName;
                // Do not close an existing helper if it cannot be reopened quietly.
                minimized=ScalingApp.Plan(path,ScalingApp.Registration(),ScalingApp.QuietOnly(RuntimeSet.Home));
                restartIdentity=SettingsSweep.Identity(path);
                if(!path.EndsWith(@"\Lossless Scaling\LosslessScaling.exe",StringComparison.OrdinalIgnoreCase)||
                    ls.SessionId!=Process.GetCurrentProcess().SessionId||!ls.CloseMainWindow()||!ls.WaitForExit(7000))
                    throw new IOException("Lossless Scaling is busy. Exit it from the tray, then rescan.");
                restart=path;
            }finally{foreach(var p in apps)p.Dispose();}
#endif
        }
        public void Dispose(){
            if(restart==null||Lossless.Running("LosslessScaling"))return;
            using(var guard=new FileStream(restart,FileMode.Open,FileAccess.Read,FileShare.Read)){
                var info=RestartPlan(restart,restartIdentity,minimized,ScalingApp.Registration(),ScalingApp.QuietOnly(RuntimeSet.Home));
                if(!Lossless.Running("LosslessScaling")){
                    if(minimized)QuietWindow.Start(info);
                    else using(Process.Start(info)){}
                }
            }
        }
    }
    static Lossless Read(){return File.Exists(Lossless.FileName)?new Lossless(Lossless.FileName):null;}
    static void SaveExternal(string home,Game g,string exe,int target,Lossless expected=null,GraphicsSwitch.MatchFile plan=null){
        var ls=expected??Read();
        if(ls==null)throw new IOException("Open Lossless Scaling once to create settings.");
        if(ls.SharedBlocked)throw new IOException("Review the shared games profile in Lossless Scaling first.");
        if(ls.Custom(g)||ls.StaleShared(g)||expected==null&&ls.OwnedPath(g)!=null)
            throw new IOException("The saved filters changed. Review the game profile before continuing.");
        ls.Edit(g,exe,ls.PreferredTarget(g,target),false,true);
        if(expected==null)ls.Save();
        else AutoInstall.SaveManual(home,g,ls,exe,false,delegate{
            GameFrameSettings.VerifyFallback(g,plan);
            ls.Save();
        });
        g.ReadProfile(Read());
    }
    internal static void ManualEncore(string home,Game g,string zip,bool trial){
        Hardware.RequireLegacy();
        if(g.BrowseOnly||g.Deferred||g.Ambiguous||g.Blocked||g.Incomplete||g.HasEncore||!g.Info.Eligible||
            g.Install==null||g.Recomp||g.OtherGenerator||g.TuningPaused||RuntimeSet.Active(g)||Package.Managed(g))
            throw new IOException("Review the game and existing graphics settings before switching.");
        InstallWatch.RequireEvidence(g);
        if(trial)RuntimeSet.CheckSnapshot(g);else {g.GuardEncore();if(!g.VerifiedPlugins())throw new IOException("Verify the NVIDIA plugins first.");}
        Encore.CheckZip(zip);
        string sdk=trial?RuntimeSet.Acquire():null;
        var ls=Read();
        if(ls!=null&&(ls.Custom(g)||ls.StaleShared(g)||ls.SharedBlocked||ls.Enabled(g)&&!String.Equals(ls.OwnedPath(g),g.Exe,StringComparison.OrdinalIgnoreCase)))
            throw new IOException("Review the saved filters in Lossless Scaling. Only this game's exact rule can be replaced.");
        using(var session=new Session()){
            if(ls!=null&&ls.Enabled(g))session.Pause();
            ToEncore(g,zip,sdk,delegate{InstallWatch.RequireEvidence(g);});
            AutoInstall.Hold(home,g,false);
        }
        var notes=new List<string>();
        Neural.Run(home,new[]{g},notes);
        if(notes.Count!=0)g.Decision+=" "+String.Join(" ",notes);
    }
    internal static void EnsureConsent(string home,Game g,AutoInstall.Preference preference,bool background){
        if(!preference.Full||preference.External||!preference.Matches(home)||g.TuningPaused||AutoInstall.Held(home,g)||
            background&&!g.Watched||(background||g.Upgrade!=null)&&!InstallWatch.Allowed(home,g))
            throw new IOException("Automatic setup changed. Existing game files will be preserved.");
        InstallWatch.RequireEvidence(g);
    }
    static void ToEncore(Game g,string zip,string sdk,Action recheck,string autoHome=null){
        bool upgrade=sdk!=null;
        Hardware.RequireLegacy();
        if(upgrade)RuntimeSet.Preflight(g);
        else g.GuardEncore();
        recheck();
        Encore.CheckZip(zip);
        var ls=Read();string old=null;
        if(ls!=null&&(ls.Custom(g)||ls.StaleShared(g)||ls.SharedBlocked||ls.OwnedPath(g)!=null&&!ls.Enabled(g)))throw new IOException("Custom Lossless Scaling settings changed.");
        if(ls!=null&&ls.Enabled(g)){
            old=ls.OwnedPath(g);
            if(old==null||!String.Equals(old,g.Exe,StringComparison.OrdinalIgnoreCase))throw new IOException("Existing profile targets a different executable.");
            ls.Edit(g,old,0,true);ls.Save();
        }
        try{
            if(upgrade)RuntimeSet.Apply(g,sdk,recheck);
            recheck();
            Encore.Install(g,zip);
        }catch{
            if(!Encore.Managed(g)){
                if(upgrade&&RuntimeSet.Active(g))RuntimeSet.Restore(g);
                if(old!=null)ls.RevertLastSave();
            }
            throw;
        }
        g.Inspect(true);g.ReadProfile(Read());
        g.Decision=upgrade?"Encore Dynamic with upgraded NVIDIA files. Use Restore originals to undo.":"Encore Dynamic installed.";
        if(GameFrameSettings.Known(g))g.Decision+=" "+GameFrameSettings.Configure(g,autoHome);
    }
    internal static void CheckFallback(Game g,string exe,Lossless settings,int rate){
        if(settings==null||g.Install==null||String.IsNullOrEmpty(g.AppId)||!g.AppId.All(Char.IsDigit)||g.Install.Id!=g.AppId||!String.Equals(g.Install.Root,g.Root,StringComparison.OrdinalIgnoreCase)||
            g.BrowseOnly||g.Desktop||g.Deferred||g.Ambiguous||g.Incomplete||g.Blocked||g.RecompCrash||
            !g.Info.Eligible||g.Info.Id!=g.AppId||String.IsNullOrEmpty(exe)||!String.Equals(exe,g.Exe,StringComparison.OrdinalIgnoreCase)||
            !String.Equals(Path.GetDirectoryName(exe),g.Dir,StringComparison.OrdinalIgnoreCase)||g.ScannedBinary(exe)==null)
            throw new IOException("Review Lossless Scaling settings, the installation and offline eligibility.");
        Lossless.CheckExe(g,exe);
        if(!g.GenerationClear()||Package.Managed(g)||g.OtherGenerator&&!g.OnlyEncoreConfig)
            throw new IOException("Another generator may remain after switching. Check the game folder first.");
        settings.PreviewFallback(g,exe,rate);
    }
    public static void Restore(Game g,string home,bool fallback){
        g.Guard(true);
        bool updated=RuntimeSet.Active(g);
        if(updated)RuntimeSet.CheckRestore(g);
        if(g.HasEncore)Encore.Verify(g);
        using(var session=new Session()){
            string exe=g.Exe;
            int rate=0;
            Lossless settings=null;
            GraphicsSwitch.MatchFile plan=null;
            if(fallback){
                if(!g.HasEncore)throw new IOException("Rescan the installed Encore setup before switching generators.");
                rate=Lossless.Nominal(Benchmark.Rate());
                settings=Read();
                CheckFallback(g,exe,settings,rate);
                plan=GameFrameSettings.PreviewFallback(g);
                settings.RequireUnchanged();
                session.Pause();
                // The helper can rewrite filters on exit. Recheck the install
                // and keep this exact snapshot for Save's concurrency check.
                g.Install.RequireCurrent(g);
                g.Inspect(true);
                settings=Read();
                CheckFallback(g,exe,settings,rate);
                if(!g.HasEncore||!g.OnlyEncoreConfig||RuntimeSet.Active(g)!=updated)
                    throw new IOException("The installed generator changed. Rescan before switching.");
                string leaving=Encore.VerifiedLoader(g);
                bool helper;
                if(g.LoaderName(g.Dir,g.Launcher==null,out helper,leaving)!=null)
                    throw new IOException("Another loader will remain. Review it before switching generators.");
                if(updated)RuntimeSet.CheckRestore(g);
                settings.RequireUnchanged();
                if(ScalingApp.Pending||Lossless.Running("LosslessScaling"))
                    throw new IOException("Exit Lossless Scaling from the tray before switching generators.");
            }
            string graphics="";
            if(GameFrameSettings.Known(g)||plan!=null)graphics=GameFrameSettings.Restore(g,fallback,plan);
            else if(fallback&&g.AppId=="3669870")throw new IOException("This CONTROL build changed. Restore originals and check in-game FG first.");
            AutoInstall.Hold(home,g,true);
            string backup=g.HasEncore?Encore.Remove(g,false):null;
            try{
                if(updated)RuntimeSet.Restore(g);
                g.Inspect(true);
                if(fallback){
                    if(!String.Equals(exe,g.Exe,StringComparison.OrdinalIgnoreCase)||Lossless.NewConflict(g,exe))
                        throw new IOException("The game changed. Review the installation before using LSFG.");
                    SaveExternal(home,g,exe,rate,settings,plan);
                }
            }catch(Exception ex){
                if(!fallback||backup==null)throw;
                // If external settings or the game changed, redeploying a DLL
                // could stack generators. Keep it off and identify the backup.
                throw new IOException("Encore was removed. The switch to LSFG could not be confirmed. Check the saved profile before playing.\n"+
                    ex.Message+"\n\nEncore backup\n"+backup,ex);
            }
            g.Decision=("Manual choice preserved. "+graphics).Trim();
        }
    }
    public static int Run(string home,string zip,List<Game> games,List<string> warnings,bool background=false,InstallWatch.SetupBatch batch=null){
        var preference=AutoInstall.Load(home);
        if(!preference.Full||preference.Zip!=zip){warnings.Add("Auto setup changed. Scan again.");return 0;}
        var ls=Read();
        var plans=new List<Tuple<Game,Route>>();string sdk=null;
        foreach(var g in games){
            try{
                var choice=Choose(home,g,ls);
                if(choice==Route.Upgrade){
                    EnsureConsent(home,g,preference,background);
                    RuntimeSet.CheckSnapshot(g);
                    if(sdk==null)sdk=RuntimeSet.Acquire();
                }
                if(choice==Route.Encore||choice==Route.Adaptive||choice==Route.Upgrade)plans.Add(Tuple.Create(g,choice));
            }catch(Exception ex){if(Game.DiskFault(ex))throw;g.Decision=ex.Message;warnings.Add(g.Name+" • "+ex.Message);}
        }
        if(plans.Count==0)return 0;
        int count=0;
        using(var session=new Session()){
            bool edits=plans.Any(t=>t.Item2==Route.Adaptive||ls!=null&&ls.Enabled(t.Item1));
            if(edits){
                if(background&&Lossless.ActiveProfileRunning()){warnings.Add("An LSFG game is running.");return 0;}
                if(games.Any(g=>!g.Deferred&&g.External!=""&&ls!=null&&ls.OwnedPath(g)!=null&&Lossless.Running(Path.GetFileNameWithoutExtension(ls.OwnedPath(g))))){
                    warnings.Add("An LSFG game is running. Rescan after exit.");return 0;
                }
                if(!preference.Matches(home)){warnings.Add("Auto setup changed. Scan again.");return 0;}
                try{session.Pause();}
                catch(Exception ex){warnings.Add(ex.Message);return 0;}
            }
            int rate=Lossless.Nominal(Benchmark.Rate());
            foreach(var p in plans){
                var g=p.Item1;
                try{
                    if(background)InstallWatch.Recheck(home,g);
                    var current=Read();
                    if(Choose(home,g,current)!=p.Item2)continue;
                    if(!preference.Matches(home)){warnings.Add("Auto setup changed. Scan again.");break;}
                    if(p.Item2==Route.Adaptive){
                        if(background)InstallWatch.CheckExternal(g,preference.External);
                        SaveExternal(home,g,RenderExe(g),rate);
                        g.Decision="Auto Scale enabled.";
                    }else ToEncore(g,zip,p.Item2==Route.Upgrade?sdk:null,delegate{EnsureConsent(home,g,preference,background);},home);
                    count++;
                    if(batch!=null)batch.Record(g,InstallWatch.SetupBatch.RouteResult(p.Item2,g));
                }catch(Exception ex){
                    if(Game.DiskFault(ex))throw;
                    g.Inspect(true);g.ReadProfile(Read());g.Decision=ex.Message;
                    warnings.Add(g.Name+" • "+ex.Message);
                }
            }
        }
        if(count>0)warnings.Insert(0,"Auto setup configured "+count+" game(s).");
        return count;
    }
}
