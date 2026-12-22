using System;
using System.Linq;
using System.Windows.Automation;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

partial class Deck {
    const int SetupTab=4;
    internal static string LoaderHelp(Game g){
        if(g.HasInputProxy&&g.Scaling!=null&&g.Scaling.ExternalOnly)return "Existing dinput8.dll left in place. Auto Scale runs externally. Keep any other frame generator off.";
        if(g.HasInputProxy)return "A local dinput8.dll can handle input or load other mods. Its name alone cannot identify what it loads. FrameDeck leaves it in place and avoids adding a second loader automatically. Check existing mods before enabling external scaling.";
        if(g.UnresolvedLoader)return "An existing loader may already provide frame generation. Check the game’s mods before adding another generator.";
        return "";
    }
    void SetupRow(StackPanel parent,string label,string detail,string verb,Action action,bool main=false){
        if(parent.Children.Count!=0)Divider(parent,14);
        var text=CopyBlock(label,detail);
        if(action==null){Put(parent,text);return;}
        var game=Selected;
        var button=Btn(verb,null,()=>{
            if(!busy&&!checkingLaunch&&!diskStopped&&game!=null&&game==Selected)action();
        },main);
        button.Margin=new Thickness(18,0,0,0);
        System.Windows.Automation.AutomationProperties.SetName(button,label+"   "+verb);
        Put(parent,Pair(text,button));
    }
    void PreferNative(Game g){
        if(busy||checkingLaunch||diskStopped||Selected!=g)return;
        try{
            if(Lossless.Running("LosslessScaling"))throw new System.IO.IOException("Exit Lossless Scaling from its tray first. No settings changed.");
            var plan=ScalingReview.Native(Home,g,new Lossless(Lossless.FileName),true);
            bool applying=false;
            try{
                if(!plan.Confirm(this,"Prefer native","Prefer native",delegate{
                    if(Selected!=g||busy||checkingLaunch||diskStopped)
                        throw new System.IO.IOException("Game selection changed. Review the current setup.");
                    applying=true;
                    plan.ApplyNative();
                }))return;
                FlowDialog.Notice(this,g.Name,"Native rendering selected. Use Resume auto or Set up LSFG to change it.");
            }finally{
                if(applying){g.Decision="";RefreshGame(g);}
            }
        }catch(Exception ex){if(Game.DiskFault(ex))HaltMonitoring();else Notify(ex.Message);}
    }
    void KeepScaling(Game g){
        if(busy||checkingLaunch||diskStopped||Selected!=g)return;
        try{
            AutoInstall.Keep(Home,g,new Lossless(Lossless.FileName));
            g.ReadChoiceStatus(Home);
            RefreshDetails(false);
            Notify("Keeping LSFG for "+g.Name+". You can change that in Game setup.");
        }catch(Exception ex){
            if(Game.DiskFault(ex))HaltMonitoring();
            else Notify("Couldn’t keep LSFG. "+ex.Message);
        }
    }
    bool HasArtwork(Game g){
        try{return GameArt.HasCustom(g);}
        catch(Exception ex){if(Game.DiskFault(ex))HaltMonitoring();return false;}
    }
    void PickArtwork(Game g,bool reset){
        try{
            string source=null;
            if(!reset)using(var file=new System.Windows.Forms.OpenFileDialog{Title="Choose artwork for "+g.Name,
                Filter="Local artwork|*.jpg;*.jpeg;*.png;*.bmp;*.webp",RestoreDirectory=true}){
                if(file.ShowDialog(this)!=System.Windows.Forms.DialogResult.OK||Selected!=g||busy)return;
                source=file.FileName;
            }
            GameArt.Choose(g,source);
            Section(SetupTab,false);
        }catch(Exception ex){if(Game.DiskFault(ex))HaltMonitoring();else Notify("Could not update artwork. "+ex.Message);}
    }
    string InGameResult(Game g,bool request,Action verify){
        if(!request)return "In-game controls selected. "+AutoInstall.InGameOnly;
        bool retry;
        verify();
        return "In-game controls selected. "+GameFrameSettings.Configure(g,null,out retry,verify);
    }
    void ChooseInGame(Game g){
        if(busy||checkingLaunch||diskStopped||Selected!=g)return;
        try{
            if(g.External==""){
                var direct=new AutoInstall.InGamePlan(Home,g);
                if(!Confirm(g,direct.Description))return;
                if(busy||checkingLaunch||diskStopped||Selected!=g)throw new System.IO.IOException("Selection changed. Review Game setup again.");
                Execute(g,()=>InGameResult(g,direct.Request,direct.Apply()));
                return;
            }
            bool request=AutoInstall.RequestInGame(Home,g);
            var plan=ScalingReview.Native(Home,g,new Lossless(Lossless.FileName),true,request);
            bool applying=false;
            string result=null;
            try{
                if(!plan.Confirm(this,"Use in-game controls","Apply",delegate{
                    if(Selected!=g||busy||checkingLaunch||diskStopped||request!=AutoInstall.RequestInGame(Home,g))
                        throw new System.IO.IOException("Setup changed. Review the game again.");
                    applying=true;
                    plan.ApplyNative();
                    result=InGameResult(g,request,plan.VerifySaved);
                }))return;
                FlowDialog.Notice(this,g.Name,result);
            }finally{if(applying){g.Decision="";RefreshGame(g);}}
        }catch(Exception ex){if(Game.DiskFault(ex))HaltMonitoring();else Notify(ex.Message);}
    }
    void ReviewGraphicsUndo(Game game,Func<bool> attached,bool fromSession=false){
        bool changed=false;
        try{
            if(!attached())return;
            string message;
            using(var plan=new GameFrameSettings.UndoReview(game,Home,true,fromSession))
            using(var dialog=new RendererReviewDialog(plan.Renderer,"Undo DLSS FG",plan.Description,"Restore and pause",
                "Review the current game setting and its backup")){
                if(!dialog.Approved(this))return;
                if(!attached())throw new System.IO.IOException("The selection or setup changed. Reopen the review.");
                changed=true;
                message=plan.Apply();
            }
            FlowDialog.Notice(this,game.Name,message);
        }catch(Exception ex){
            if(Game.DiskFault(ex))HaltMonitoring();
            else FlowDialog.Notice(this,"Undo stopped",ex.Message);
        }finally{
            if(changed){game.Decision="";RefreshGame(game);}
        }
    }
    void GraphicsActions(StackPanel options,Game g,bool preferGame){
        if(!GameFrameSettings.Known(g))return;
        if(g.CanUndoFG)
            SetupRow(options,"Restore the previous DLSS FG setting","Preview the exact change and pause automatic edits. Other graphics values and scaling profiles stay in place.",
                "Undo DLSS FG",()=>ReviewGraphicsUndo(g,()=>!busy&&!checkingLaunch&&!diskStopped&&Selected==g&&
                    page==0&&section==SetupTab&&games.Contains(g)&&g.CanUndoFG));
        if(g.FGEditsPaused)
            SetupRow(options,"DLSS FG edits paused","Review the pause for this installation. Your generator choice stays the same.","Allow edits",()=>{
                try{
                    RequireSelection(g);
                    using(var plan=new GameFrameSettings.ResumeReview(g,Home))
                    using(var dialog=new RendererReviewDialog(plan.Renderer,"Allow DLSS FG edits",plan.Description,"Remove pause",
                        "Review future edits for the selected installation")){
                        if(!dialog.Approved(this))return;
                        RequireSelection(g);
                        if(!games.Contains(g)||page!=0||section!=SetupTab||!g.FGEditsPaused)
                            throw new System.IO.IOException("The game selection changed. Reopen the review.");
                        Execute(g,delegate{
                            plan.Apply();
                            Reconsider(g);
                            return "DLSS FG pause removed. Your other setup choices still apply.";
                        });
                    }
                }catch(Exception ex){
                    if(Game.DiskFault(ex))HaltMonitoring();
                    else FlowDialog.Notice(this,"Allow DLSS FG edits",ex.Message);
                }
            });
        else if(g.CanRequestFG&&g.External==""&&(preferGame&&Hardware.Current.Native||g.HasEncore&&Hardware.Current.Legacy))
            SetupRow(options,"Enable saved frame generation","Apply the recognized DLSS FG setting once while the game is closed. Other automatic settings stay as they are.","Enable DLSS FG",()=>{
                if(Confirm(g,"Request DLSS FG once, even if automatic edits are off? FrameDeck backs up the setting and can create Engine.ini for a recognized control. Close the game first."))
                    Execute(g,()=>GameFrameSettings.Configure(g));
            });
    }
    void ChooseEncore(Game g,bool update){
        if(update&&g.Upgrade==null)return;
        // Choose the archive before taking an approved executable lease.
        try{
            RequireSelection(g);
            if(!SelectEncore())return;
            RequireSelection(g);
        }catch(Exception ex){FlowDialog.Notice(this,"Game setup stopped",ex.Message);return;}
        var selectedArchive=encoreZip;
        ReviewSetup(g,AutoInstall.SetupEffect.Install,(update?"Back up and update the detected NVIDIA files and install Encore Dynamic?\n\n"+g.Upgrade.Details+"\n\n":"Use Encore Dynamic for this game? ")+
            "This third-party mod runs inside the game and may cause crashes or artifacts. Use only for permitted offline play. Exit Lossless Scaling before FrameDeck removes a matching rule. This also requests DLSS FG once, even if automatic edits are off. FrameDeck can back up and edit settings or create Engine.ini for a recognized switch. Close the game first.",choice=>{
            RequireSelection(g);
            Router.ManualEncore(Home,g,selectedArchive,update,choice);
            return g.Decision+(GameFrameSettings.Known(g)?"":" Turn on DLSS FG in the game’s graphics menu if it is off.");
        });
    }
    void GameSetup(Game g){
        var options=Stack();
        var current=Stack();Put(below,Box(current,19));
        var gpu=Hardware.Current;
        var display=DisplayTarget.Primary(false);
        var summary=Txt(DisplayBadge(g),19,White,true);
        Put(current,Pair(summary,Chip(display.Known?display.Target+" FPS display target":"Check display",Purple,InkBrush("#292541"))));
        Gap(current,6);
        Put(current,Txt(gpu.Name+"   ·   "+g.Platform+"   ·   "+Drive(g),13,Muted));
        if(g.FGDescription!=""){Gap(current,10);Put(current,Txt(g.FGDescription,14,White));}
        var status=Put(current,Txt(g.GenerationReport,13,Muted));
        status.Margin=new Thickness(0,6,0,0);
        ShowPart(status,g.GenerationReport!="");
        var hint=Put(current,Txt(g.CanCheckSession?"Checking recent Encore timing…":"",13,Muted));
        hint.Margin=new Thickness(0,6,0,0);ShowPart(hint,g.CanCheckSession);
        var afterPlay=Put(current,Txt("Game open. This snapshot will refresh after exit.",13,Purple));
        afterPlay.Margin=new Thickness(0,6,0,0);ShowPart(afterPlay,false);
        bool unavailable=false;
        try{WatchCard(current,options,g,display,()=>unavailable);}
        catch(Exception ex){
            if(Game.DiskFault(ex)){HaltMonitoring();return;}
            Put(current,Txt("Game watch status unavailable. Check the saved preferences in Settings.",13,Amber));
        }
        string caution=LoaderHelp(g);
        if(caution!=""){Gap(current,12);Put(current,Txt(caution,14,Amber));}
        if(g.ReviewScaling){Gap(current,9);Put(current,Txt(g.Scaling.Issue,14,Amber));}
        if(g.Blocked||g.Info.Protected||g.Info.Multiplayer||g.Info.NeedsNetwork){
            Gap(current,9);
            Put(current,Txt("Online or protected game. FrameDeck won’t install an in-game mod. Check the publisher’s rules before using external scaling.",14,Amber));
        }
        Gap(below,14);
        var bodyStack=Stack();
        var switches=Put(bodyStack,Stack());
        Put(bodyStack,options);Put(below,Box(bodyStack,20));
        bool managed=Package.Managed(g);
        bool restore=!g.Deferred&&RuntimeSet.Active(g);
        if(g.Deferred){
            if(g.RecompListing)SetupRow(options,"Open in RecompLauncher",g.Reason,"Launchers",()=>Navigate(1),true);
            else if(g.Desktop)SetupRow(options,"Desktop profile","Choose this executable again to manage its external profile.","Choose app",PickDesktop,true);
            else SetupRow(options,"Check the installation","Select the drive holding the game. Cached entries cannot be changed.","Manage libraries",ChooseDrives,true);
            return;
        }
        bool gameChoice=AutoInstall.CanUseGame(g)&&AutoInstall.Choice(Home,g,g.Exe)==ScalingChoice.PreferGame;
        Action refreshActions=delegate{
            // Replace only the small settings group. Preserve focus on the same
            // action if it still exists, never on a different command.
            var buttons=switches.Children.OfType<DockPanel>().SelectMany(p=>p.Children.OfType<Button>());
            var focused=buttons.FirstOrDefault(b=>b.IsKeyboardFocusWithin);
            switches.Children.Clear();
            GraphicsActions(switches,g,gameChoice);
            if(!gameChoice&&!managed&&!restore&&ScalingReview.CanNative(g))
                SetupRow(switches,"Native rendering","Stop auto scaling for this game. Leave its graphics settings and every other game alone.",
                    "Prefer native",()=>PreferNative(g));
            if((g.FoundFG||!ScalingReview.CanNative(g))&&AutoInstall.CanUseGame(g)&&!gameChoice&&!managed&&!restore&&!(g.CanUndoFG&&g.External==""))
                SetupRow(switches,"In-game controls",gpu.Native&&g.FGPair&&GameFrameSettings.SupportsGamePath(g,gpu)?
                    "Review the scaling rule and whether FrameDeck can request the game’s DLSS FG switch.":
                    "Keep automatic scaling off for this game. Choose a supported option in the game’s graphics menu.",
                    "Review choice",()=>ChooseInGame(g));
            if(switches.Children.Count!=0)Divider(switches,14);
            if(focused!=null){
                var match=buttons.FirstOrDefault(b=>AutomationProperties.GetName(b)==AutomationProperties.GetName(focused));
                if(match!=null)match.Focus();else if(activeGameLink!=null)activeGameLink.Focus();
            }
        };
        refreshActions();
        if(g.CanCheckSession||g.CheckedFiles!=null){
            var shown=g.Preference;
            var card=updatePage;
            FollowSession(g,false,data=>{
                if(data.Warning==null&&shown!=g.Preference){
                    shown=g.Preference;
                    status.Text=g.GenerationReport;ShowPart(status,status.Text!="");
                    refreshActions();
                }
                unavailable=data.Warning!=null||data.SettingsUnavailable;
                switches.IsEnabled=!unavailable;
                ShowPart(status,!unavailable&&status.Text!="");
                hint.Text=data.Warning??(data.SettingsUnavailable?"Settings unavailable. Retrying automatically. ":"")+(data.Evidence??"");
                ShowPart(hint,hint.Text!="");
                if(card!=null)card();
            },running=>ShowPart(afterPlay,running));
        }
        bool update=RuntimeSet.UpgradeCandidate(g);
        if(gpu.Legacy&&!managed&&!restore&&!g.HasEncore&&!g.ReviewLaunch&&!g.BrowseOnly&&!g.Blocked&&!g.Incomplete&&
            !g.Ambiguous&&g.Info.Eligible&&!g.TuningPaused&&g.Install!=null&&!g.OtherGenerator&&
            (update||g.External!=""&&(g.Ready||g.EncoreReady)&&Encore.Candidate(g)))
            SetupRow(options,update?"Update for DLSS FG":"Use DLSS FG with Encore",
                update?g.Upgrade.Summary+" Back up originals and install Encore Dynamic.":
                "Replace this game's LSFG rule with Encore Dynamic for offline play.",update?"Update & enable":"Use Encore",()=>ChooseEncore(g,update),true);
        if(restore&&!g.HasEncore)SetupRow(options,"Interrupted graphics update","Close the game first. Restore the saved NVIDIA files before playing.","Restore originals",()=>RestoreRuntime(false),true);
        else if(managed&&g.Current<0)SetupRow(options,"Interrupted benchmark","Close the game, then restore the settings saved before the test.","Recover trial",()=>RunBenchmark(null,null),true);
        else if(g.ReviewLaunch||g.RecompCrash||g.Incomplete||g.Ambiguous){
            SetupRow(options,"Review installation",g.RecompCrash?"The last launch failed. Review the game report before making changes.":Clean(reason.Text),"Rescan",Scan,true);
        }else if(UsableEncore(g)){
            SetupRow(options,"Automatic tuning","Review matched DLSS trials, pause changes or restore the previous graphics settings.","Auto tune",()=>ChooseGameTab(2),true);
            SetupRow(options,"Performance","See frame times and how often your game reached the target during focused play.","View timing",()=>ChooseGameTab(1));
        }else if(managed&&benchmark.Enabled){
            SetupRow(options,"Compare generation modes","Measure the same scene in each mode. FrameDeck ranks valid samples and keeps the best result.","Benchmark",()=>RunBenchmark(null,null),true);
        }else if(g.Recomp&&g.External==""&&(g.ManagedSR||!g.BrowseOnly&&gpu.Dlss&&g.AstralGame&&g.RecompMode=="native"&&!g.FoundSR&&!g.FoundFG&&g.Launcher.Release=="1.25.1"&&!g.Blocked)){
            SetupRow(options,"Game upscaling","Keep built-in frame generation and manage the signed NVIDIA upscaler.",g.ManagedSR?"Restore upscaler":"Enable DLSS",()=>SwitchSR(g),true);
        }else if(!g.BrowseOnly&&!factor.Enabled&&primary.Enabled&&g.External==""){
            SetupRow(options,"Frame generation",Clean(reason.Text),primary.Text,()=>Apply(null,null),true);
        }else if(!g.BrowseOnly&&factor.Enabled){
            SetupRow(options,"Choose a generation mode","Review available multipliers and the required installation files.","View modes",()=>Section(0),true);
        }else if(g.Recomp&&g.RecompMode!="off"){
            SetupRow(options,"Game graphics",g.RecompReason(),null,null);
        }else if(!g.CanSelectExternal||gpu.Native&&g.FoundFG||gpu.Uncertain){
            SetupRow(options,"Graphics advice",gpu.Guide(g),null,null);
        }
        if(g.HasEncore&&choose.Visible&&choose.Enabled&&!g.BrowseOnly&&!g.ReviewLaunch){
            SetupRow(options,"Switch to external scaling","Back up and remove Encore before using Lossless Scaling. Close the game first.","Switch to LSFG",()=>RestoreRuntime(true));
        }else if(!g.HasEncore&&lsfg.Enabled&&!g.ReviewLaunch&&!g.RecompCrash&&!restore&&
            (g.External!=""||g.CanSelectExternal||managed&&g.CanChange||g.Info.Eligible&&!g.BrowseOnly&&!g.Incomplete)){
            SetupRow(options,"Lossless Scaling",g.Scaling!=null&&g.Scaling.Shared?"Uses the shared games profile. Changing the target here affects only this game.":g.External!=""?"Review the saved target, change the profile or remove it.":
                "Use Adaptive in windowed or borderless mode. A target is a goal. Disable any other frame generator first.",
                g.External!=""?"Manage profile":"Set up LSFG",()=>OpenLossless(null,null),options.Children.Count==0);
        }
        if(AutoInstall.CanKeep(Home,g))
            SetupRow(options,"Keep frame generation","Use the saved rule even above refresh. Useful for a 60 FPS cap. Startup and safety checks still apply.","Keep LSFG",()=>KeepScaling(g));
        if(g.External==""&&!g.HasEncore&&!managed&&g.OtherGenerator)
            SetupRow(options,"Other frame generator detected","Disable the other generator and rescan before adding Lossless Scaling. Running two at once can cause stutter.","Rescan",Scan);
        if(!g.BrowseOnly&&!g.Deferred&&!g.Ambiguous&&!g.RecompListing)
            SetupRow(options,"Check without launching","Refresh installed features, saved profiles and available Encore evidence for this game. This check makes no changes.","Check files",()=>{RefreshGame(g);if(Selected==g&&!diskStopped){Section(SetupTab,false);Notify("Refreshed "+g.Name+" from local files.");}});
        SetupRow(options,"Benchmark report","Read existing frame timings from a CSV without installing a mod or changing the game.","Analyze CSV",()=>AnalyzeFrames(g));
        if(g.BrowseOnly){
            SetupRow(options,"Library only","This entry lasts for this session. An external profile you save separately in Lossless Scaling persists.","Game watch",()=>OpenSettings(0));
        }
        if(undo.Enabled||remove.Enabled||CanResume(g)){
            Gap(below);var changes=Stack();Put(below,Box(changes,19));
            if(CanResume(g)){
                var choice=AutoInstall.Choice(Home,g,g.Scaling==null?null:g.Scaling.File);
                string title=choice==ScalingChoice.PreferGame?"In-game controls  ·  Manual":choice==ScalingChoice.PreferExternal?"Keeping LSFG":choice==ScalingChoice.PathChanged?"Check saved LSFG choice":"Automatic setup paused";
                string detail=choice==ScalingChoice.PreferGame?"FrameDeck leaves frame generation to the game. Resume auto to restore automatic setup.":choice==ScalingChoice.PreferExternal?"FrameDeck keeps this generator through updates. Resume auto lets it choose again.":
                    choice==ScalingChoice.PathChanged?"The saved choice no longer matches. Review the profile and save it again, or let FrameDeck choose.":
                    "Resume auto lets FrameDeck choose a generator on the next scan.";
                if(!AutoInstall.Enabled(Home))detail="Clear this preference to let FrameDeck choose again if you enable Auto setup.";
                SetupRow(changes,title,detail,undo.Text,ResumeAuto);
            }else if(undo.Enabled)SetupRow(changes,"Previous settings","Review the change before applying it.",undo.Text,()=>UndoProfile(g));
            if(remove.Enabled)SetupRow(changes,"Remove installed mod","Move managed files into a backup after closing the game.","Remove mod",()=>Remove(null,null));
        }
        if(GameArt.CanChoose(g)){
            var pictures=Stack();Gap(below);Put(below,Box(pictures,17));
            SetupRow(pictures,"Library artwork","Use a local cover or banner up to 5 MB. FrameDeck keeps a copy outside the game folder.","Choose image",()=>PickArtwork(g,false));
            CoverOptions(pictures,g);
            if(HasArtwork(g))SetupRow(pictures,"Automatic artwork","Remove the FrameDeck copy and use launcher artwork again.","Use automatic",()=>PickArtwork(g,true));
        }
        if(open.Enabled){Gap(below);var folder=Stack();Put(below,Box(folder,17));
            SetupRow(folder,"Installation",location.Text,"Open folder",()=>OpenFolder(null,null));}
    }
    void MeasureGame(Game g){
        if(g==null||busy||checkingLaunch||diskStopped||!games.Contains(g))return;
        if(page!=0||Selected!=g)ShowGame(g,0);
        if(Selected!=g||page!=0)return;
        if(UsableEncore(g))ChooseGameTab(1);
        else if(!g.Deferred&&benchmark.Enabled&&Package.Managed(g))RunBenchmark(null,null);
        else AnalyzeFrames(g);
    }
    void AnalyzeFrames(Game g,bool resume=false){
        if(g!=null&&Selected!=g||busy||checkingLaunch||diskStopped)return;
        LoadShelf();
        if(diskStopped)return;
        using(var dialog=new FrameReport(g,delegate{if(!IsDisposed&&!Disposing)HaltMonitoring();},
            resume?captures:null,shelf.Remember,!resume&&captures!=null)){
            dialog.ShowDialog(this);
            if(IsDisposed||Disposing||diskStopped||!shelf.Remember||dialog.Kept==null)return;
            captures=dialog.Kept;
        }
        if(!busy&&!checkingLaunch)OpenResults(null);
        else Notify("CSV set kept in memory. Open Play → Sessions to review it.");
    }
}
