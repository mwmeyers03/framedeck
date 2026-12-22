using System;
using System.Linq;
using System.Collections.Generic;
using System.IO;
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
        if(g.Ambiguous||g.Info.DuplicateRecord||g.Incomplete||g.Blocked||g.Info.Protected||g.Root==null)return Decide(g,Route.Skip,"Protected or incomplete. Left untouched.");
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

    static Lossless Read(){
        try{File.GetAttributes(Lossless.FileName);}
        catch(FileNotFoundException){return null;}
        catch(DirectoryNotFoundException){return null;}
        return new Lossless(Lossless.FileName);
    }
    // Pin exactly what the route would change. A later rule for the same
    // game belongs to the user, even if the new rule looks manageable.
    internal sealed class SetupPlan {
        internal readonly Game Title;
        internal readonly Route Pathway;
        internal readonly string Renderer,Rule;
        readonly string installation,identity;
        readonly string root,dir;
        readonly RendererReceipt proof;

        internal SetupPlan(Game game,Route route,Lossless profiles,AutoInstall.SetupChoice manual=null){
            Title=game;Pathway=route;
            Rule=profiles==null?null:profiles.RuleSnapshot(game);
            root=game.Root;dir=game.Dir;
            Renderer=route==Route.Adaptive?RenderExe(game):game.Exe;
            // Manual setup already holds its own approved executable.
            if(manual!=null){manual.Require();return;}
            if(game.Install==null||game.Info.DuplicateRecord||String.IsNullOrEmpty(Renderer)){
                if(route==Route.Adaptive)throw new IOException("Recheck the installation and rendering executable before automatic setup.");
                return; // Rule comparison only. Protected refuses unbound changes.
            }
            installation=game.Install.Key;
            identity=SettingsSweep.Identity(Renderer);
            proof=new RendererReceipt(Renderer,identity,false,true);
        }

        // Only a pending change has a proof. Never keep handles while
        // processing another title or replace a failed baseline on retry.
        internal void Protected(Action change){
            if(proof==null||proof.Held)throw new IOException(RendererReceipt.Changed);
            using(proof.Require()){
                RequireRenderer();
                change();
            }
        }
        internal void RequireRenderer(){
            if(proof==null||Title.Install==null||Title.Install.Key!=installation||Title.Info.DuplicateRecord||
                Title.Root!=root||Title.Dir!=dir||Renderer!=(Pathway==Route.Adaptive?RenderExe(Title):Title.Exe))
                throw new IOException(RendererReceipt.Changed);
            proof.RequireHeld();
        }

        internal bool EditsProfiles {get{return Pathway==Route.Adaptive||Rule!=null;}}
        internal void RequireRule(Lossless current){
            if((current==null?null:current.RuleSnapshot(Title))!=Rule)
                throw new IOException("The game’s scaling rule changed. Rescan to review the new rule.");
        }

        internal void AddProfile(string home,AutoInstall.Preference consent,Lossless current,int rate,bool background){
            Protected(()=>AddHeldProfile(home,consent,current,rate,background));
        }
        void AddHeldProfile(string home,AutoInstall.Preference consent,Lossless current,int rate,bool background){
            if(current==null||Pathway!=Route.Adaptive||Rule!=null||current.SharedBlocked||
                current.Custom(Title)||current.StaleShared(Title))throw new IOException("Review the scaling profile before setup.");
            RequireRule(current);
            Lossless.RequireProfileIdle();
            current.BindAutomatic(Renderer,identity,proof);
            if(background)InstallWatch.CheckExternal(Title,consent.External);
            current.Edit(Title,Renderer,current.PreferredTarget(Title,rate),false,true);
            current.Save(delegate {
                // The XML is exclusively held here. Recheck independent inputs only.
                RequireRenderer();
                if(Title.Install==null||Title.Install.Key!=installation||Title.Info.DuplicateRecord||
                    !String.Equals(Renderer,RenderExe(Title),StringComparison.OrdinalIgnoreCase)||
                    !GameType(Title)||Title.Ambiguous||
                    Title.BrowseOnly||Title.Deferred||Title.Incomplete||Title.Blocked||Title.Info.Protected||
                    Title.HasEncore||Title.ListedManaged||Title.OtherGenerator||Title.UnresolvedLoader||
                    Hardware.Current.AvoidExternal(Title)||!Title.GenerationClear()||
                    !Game.X64(Renderer,false)&&!Game.X86(Renderer)||
                    !AdaptiveCoverage.ExternalClear(Title,Renderer,true))
                    throw new IOException("Game files or generation settings changed. Rescan before setup.");
                Title.Install.RequireCurrent(Title);
                Lossless.CheckExe(Title,Renderer);
                if(!consent.Full||!consent.Matches(home)||AutoInstall.Held(home,Title)||Title.TuningPaused||
                    background&&!InstallWatch.Allowed(home,Title))
                    throw new IOException("Automatic setup changed or paused. No profile was applied.");
            });
            Title.ReadProfile(Read());
        }
    }

    internal static int DeferProfileEdits(List<SetupPlan> plans,List<string> warnings){
        int held=plans.RemoveAll(plan=>{
            if(!plan.EditsProfiles)return false;
            plan.Title.DeferProfile();
            return true;
        });
        if(held>0)warnings.Add(held+" profile "+(held==1?"change waits. ":"changes wait. ")+Lossless.ProfileWait);
        return held;
    }

    static void SaveFallback(string home,Game g,string exe,int target,Lossless ls,GraphicsSwitch.MatchFile plan,AutoInstall.ReviewedChoice paused){
        if(ls==null||ls.SharedBlocked||ls.Custom(g)||ls.StaleShared(g))
            throw new IOException("Review the game’s scaling profile before continuing.");
        ls.Edit(g,exe,ls.PreferredTarget(g,target),false,true);
        AutoInstall.SaveManual(home,g,ls,exe,false,null,false,paused,delegate{
            GameFrameSettings.VerifyFallback(g,plan);
        });
        g.ReadProfile(Read());
    }
    internal static void ManualEncore(string home,Game g,string zip,bool trial,AutoInstall.SetupChoice choice){
        choice.CheckTarget(home,g,AutoInstall.SetupEffect.Install);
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
        if(ls!=null&&ls.Enabled(g))Lossless.RequireProfileIdle();
        ToEncore(new SetupPlan(g,trial?Route.Upgrade:Route.Encore,ls,choice),zip,sdk,delegate{
            choice.Require();InstallWatch.RequireEvidence(g);
        },null,choice);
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
    static void ToEncore(SetupPlan plan,string zip,string sdk,Action recheck,string autoHome=null,AutoInstall.SetupChoice manual=null){
        if(manual!=null){
            manual.Require();
            SwitchGenerator(plan,zip,sdk,recheck,autoHome,manual);
            return;
        }
        plan.Protected(()=>SwitchGenerator(plan,zip,sdk,delegate{
            plan.RequireRenderer();
            recheck();
        },autoHome,null));
    }

    internal sealed class RecoveryHeld : IOException {
        internal RecoveryHeld(Exception cause) : base(
            "Switch interrupted. LSFG restore held. Review Game setup and the saved profile before enabling one generator. "+cause.Message,cause){}
    }

    // RuntimeSet.Apply owns failures before it returns. A marker alone
    // never grants this switch authority over another runtime update.
    internal static void RecoverSwitch(Game g,bool applied,Lossless ls,string old,Action recheck){
        try{
            if(Encore.Managed(g))
                throw new IOException("An Encore marker remains. Check the game folder.");
            if(applied){
                recheck();
                if(!RuntimeSet.Active(g)||InstallWatch.ActiveGame(new[]{g}))
                    throw new IOException("Check the runtime backup and close the game before recovery.");
                RuntimeSet.Restore(g);
            }
            if(old==null)return;
            // Revert already validates the exact XML and backup with both
            // locked. Only inspect independent inputs inside this callback.
            ls.RevertLastSave(delegate {
                recheck();
                if(g.Install==null||g.Deferred||g.Ambiguous||g.Blocked||g.Incomplete||g.Info.DuplicateRecord||
                    g.Info.Protected||g.OtherGenerator||g.HasEncore||g.ListedManaged||
                    !String.Equals(g.Exe,old,StringComparison.OrdinalIgnoreCase)||
                    !String.Equals(g.Dir,Path.GetDirectoryName(old),StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Game identity or setup changed. Rescan the library.");
                g.Install.RequireCurrent(g);
                Lossless.CheckExe(g,old);
                if(RuntimeSet.Active(g)||Encore.Managed(g)||Package.Managed(g)||!g.GenerationClear()||
                    !AdaptiveCoverage.ExternalClear(g,old,true))
                    throw new IOException("Check for a pending update, loader or in-game generator.");
                if(InstallWatch.ActiveGame(new[]{g}))
                    throw new IOException("Close the game before restoring its profile.");
            });
        }catch(Exception ex){
            if(old==null||Game.DiskFault(ex))throw;
            throw new RecoveryHeld(ex);
        }
    }
    static void SwitchGenerator(SetupPlan plan,string zip,string sdk,Action recheck,string autoHome,AutoInstall.SetupChoice manual){
        var g=plan.Title;
        bool upgrade=sdk!=null;
        Hardware.RequireLegacy();
        if(upgrade)RuntimeSet.Preflight(g);
        else g.GuardEncore();
        recheck();
        Encore.CheckZip(zip);
        var ls=Read();string old=null;
        plan.RequireRule(ls);
        if(ls!=null&&(ls.Custom(g)||ls.StaleShared(g)||ls.SharedBlocked||ls.OwnedPath(g)!=null&&!ls.Enabled(g)))throw new IOException("Custom Lossless Scaling settings changed.");
        if(ls!=null&&ls.Enabled(g)){
            old=ls.OwnedPath(g);
            if(old==null||!String.Equals(old,g.Exe,StringComparison.OrdinalIgnoreCase))throw new IOException("Existing profile targets a different executable.");
            ls.BindRenderer(old);
            ls.Edit(g,old,0,true);ls.Save(recheck);
        }
        bool applied=false;
        try{
            if(upgrade){RuntimeSet.Apply(g,sdk,recheck);applied=true;}
            recheck();
            Encore.Install(g,zip,false,manual==null?recheck:(Action)manual.Require);
        }catch{
            if(applied||old!=null)RecoverSwitch(g,applied,ls,old,recheck);
            throw;
        }
        if(manual!=null)manual.Installed();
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
    public static void Restore(Game g,string home,bool fallback,AutoInstall.SetupChoice choice){
        choice.CheckTarget(home,g,fallback?AutoInstall.SetupEffect.Fallback:AutoInstall.SetupEffect.Pause);
        g.Guard(true);
        bool updated=RuntimeSet.Active(g);
        if(updated)RuntimeSet.CheckRestore(g);
        if(g.HasEncore)Encore.Verify(g);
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
            Lossless.RequireProfileIdle();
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
        choice.Require();
        string graphics="";
        if(GameFrameSettings.Known(g)||plan!=null)graphics=GameFrameSettings.Restore(g,fallback,plan);
        else if(fallback&&g.AppId=="3669870")throw new IOException("This CONTROL build changed. Restore originals and check in-game FG first.");
        var paused=choice.Commit();
        string backup=g.HasEncore?Encore.Remove(g,false):null;
        try{
            if(updated)RuntimeSet.Restore(g);
            g.Inspect(true);
            if(fallback){
                if(!String.Equals(exe,g.Exe,StringComparison.OrdinalIgnoreCase)||Lossless.NewConflict(g,exe))
                    throw new IOException("The game changed. Review the installation before using LSFG.");
                SaveFallback(home,g,exe,rate,settings,plan,paused);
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
    public static int Run(string home,string zip,List<Game> games,List<string> warnings,bool background=false,InstallWatch.SetupBatch batch=null){
        var preference=AutoInstall.Load(home);
        if(!preference.Full||preference.Zip!=zip){warnings.Add("Auto setup changed. Scan again.");return 0;}
        var ls=Read();
        var plans=new List<SetupPlan>();string sdk=null;
        bool admissionChecked=false,requestedProfiles=false;
        foreach(var g in games){
            try{
                g.ProfileDeferred=false;
                g.SetupBlocked=Game.SetupBlock.None;
                var choice=Choose(home,g,ls);
                if(choice!=Route.Encore&&choice!=Route.Adaptive&&choice!=Route.Upgrade)continue;
                if(!admissionChecked){
                    if(InstallWatch.ActiveGame(games)){
                        warnings.Add("Automatic setup is waiting for games to exit.");
                        return 0;
                    }
                    admissionChecked=true;
                }
                // Only proposals needing a write get a bounded content check.
                // The ordinary inventory and unchanged profiles never do.
                if(choice==Route.Adaptive||ls!=null&&ls.RuleSnapshot(g)!=null){
                    requestedProfiles=true;
                    Lossless.RequireProfileIdle();
                }
                if(choice==Route.Upgrade){
                    EnsureConsent(home,g,preference,background);
                    RuntimeSet.CheckSnapshot(g);
                    if(sdk==null)sdk=RuntimeSet.Acquire();
                }
                plans.Add(new SetupPlan(g,choice,ls));
            }catch(Lossless.ProfileBusy){
                g.DeferProfile();
                if(!warnings.Contains(Lossless.ProfileWait))warnings.Add(Lossless.ProfileWait);
            }catch(Exception ex){
                if(Game.DiskFault(ex))throw;
                g.StopAutomaticSetup(ex);
                g.Decision=ex.Message;warnings.Add(g.Name+": "+ex.Message);
            }
        }
        if(plans.Count==0)return 0;
        int count=0;
        bool edits=requestedProfiles||plans.Any(p=>p.EditsProfiles);
        if(edits){
            if(background&&Lossless.ActiveProfileRunning()){warnings.Add("An LSFG game is running.");return 0;}
            if(games.Any(g=>!g.Deferred&&g.External!=""&&ls!=null&&ls.OwnedPath(g)!=null&&Lossless.Running(Path.GetFileNameWithoutExtension(ls.OwnedPath(g))))){
                warnings.Add("An LSFG game is running. Rescan after exit.");return 0;
            }
            if(!preference.Matches(home)){warnings.Add("Auto setup changed. Scan again.");return 0;}
            try{Lossless.RequireProfileIdle();}
            catch(Lossless.ProfileBusy){
                // Keep the whole batch on hold for foreground activity, startup
                // or an active rule. Otherwise only independent routes can run.
                DeferProfileEdits(plans,warnings);
                if(plans.Count==0||ScalingApp.Pending||InstallWatch.ActiveGame(games)||Lossless.ActiveProfileRunning())return 0;
            }
            catch(Exception ex){if(Game.DiskFault(ex))throw;warnings.Add(ex.Message);return 0;}
        }
        int rate=plans.Any(p=>p.Pathway==Route.Adaptive)?Lossless.Nominal(Benchmark.Rate()):0;
        foreach(var p in plans){
            var g=p.Title;
            try{
                if(background)InstallWatch.Recheck(home,g);
                var current=Read();
                p.RequireRule(current);
                if(Choose(home,g,current)!=p.Pathway)continue;
                if(!preference.Matches(home)){warnings.Add("Auto setup changed. Scan again.");break;}
                if(p.Pathway==Route.Adaptive){
                    p.AddProfile(home,preference,current,rate,background);
                    g.Decision="Auto Scale enabled.";
                }else{
                    ToEncore(p,zip,p.Pathway==Route.Upgrade?sdk:null,delegate{EnsureConsent(home,g,preference,background);},home);
                }
                count++;
                if(batch!=null)batch.Record(g,InstallWatch.SetupBatch.RouteResult(p.Pathway,g));
            }catch(Exception ex){
                if(Game.DiskFault(ex))throw;
                g.StopAutomaticSetup(ex);
                g.Inspect(true);g.ReadProfile(Read());g.Decision=ex.Message;
                if(ex is Lossless.ProfileBusy)g.DeferProfile();
                warnings.Add(g.Name+" • "+ex.Message);
            }
        }
        if(count>0)warnings.Insert(0,"Auto setup configured "+count+" game(s).");
        return count;
    }
}
