using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;

enum FgSetting { Unchecked, WaitingFile, Unsupported, Conflict, Preserved, Ready, Saved }

sealed class WatchGuide {
    internal const string Auto="Auto setup",Steam="Watch Steam installs",Stores="Watch non-Steam games",
        Graphics="Enable DLSS FG in game settings",Coverage="Auto LSFG for all games",Startup="Start Lossless Scaling with games";
    internal readonly string Title,Detail,Setting;
    internal readonly bool Sooner;
    internal WatchGuide(string title,string detail,string setting=null,bool sooner=false){
        Title=title;Detail=detail;Setting=setting;Sooner=sooner;
    }
    // Build once per selected profile. No routing, file reads or permission
    // changes on the dashboard timer. A queue entry is never an approval.
    internal sealed class Snapshot {
        internal bool Invalid,Full,External,Watching,Other,Included,Monitor,Paused,Automatic,AllGames,Profiles,Start,Display,Compatible;
        internal ScalingChoice Choice;
        internal static Snapshot Read(Game g,string home,InstallWatch watch,DisplayTarget display,bool start){
            var setup=AutoInstall.Load(home);
            bool paused=g.TuningPaused;
            return new Snapshot{
                Invalid=setup.Invalid,Full=setup.Full,External=setup.External,Watching=watch!=null,
                Other=watch!=null&&watch.Other,Included=watch!=null&&watch.Includes(g,true),
                Choice=AutoInstall.Choice(home,g,g.Scaling==null?g.Exe:g.Scaling.File),
                Paused=paused,Monitor=paused&&g.Tuning.MonitorOnly,Automatic=GameFrameSettings.Automatic(home),
                Compatible=Hardware.Current.Legacy&&g.Info.Eligible&&!g.Blocked&&
                    (g.Ready&&Encore.Candidate(g)||RuntimeSet.UpgradeCandidate(g)),
                AllGames=AdaptiveCoverage.Enabled(home),Profiles=File.Exists(Lossless.FileName),Start=start,
                Display=display.Known&&display.Target>=60&&display.Target<=600
            };
        }
        internal WatchGuide Describe(Game g,Hardware gpu,WatchNotice notice,DateTime now,bool failed=false,bool overdue=false,bool unavailable=false){
        if(g.StoreConflict||notice==WatchNotice.StoreConflict)
            return new WatchGuide(g.StoreConflict?g.Launcher.ConflictTitle:"Conflicting registrations",g.StoreConflict?g.Launcher.ConflictDetail:notice.Detail);
            if(notice==WatchNotice.BuildChanged)return new WatchGuide("New build detected",notice.Detail);
            if(g.Incomplete||g.Ambiguous||g.RecompCrash||g.RestoreOriginals||g.ReviewTrial||g.HasEncore&&!Deck.VerifiedEncore(g))
                return new WatchGuide("Review installation","Resolve the installation or launch warning before automatic setup.");
            if(gpu.ReviewMod(g))return new WatchGuide("Check installed mod",gpu.Guide(g));
            if(gpu.Uncertain)return new WatchGuide("GPU check needed",gpu.Guide(g));
            if(g.Scaling!=null&&g.Scaling.AutomaticRisk&&!EnhancementEvidence.Overlapping(g))
                return new WatchGuide("Review Auto Scale",EnhancementEvidence.LaunchHold(g));
            if(g.ReviewScaling&&!EnhancementEvidence.Overlapping(g)&&g.FGState!=FgSetting.Conflict&&notice!=WatchNotice.Repair&&notice!=WatchNotice.SettingsChanged)
                return new WatchGuide("Review LSFG","Check the profile warning below before switching generators.");
            if(Monitor)return new WatchGuide("Monitoring only","Automatic tests and setup are paused for this game. Other safety pauses stay in place when you leave monitor mode.");
            if(Paused)return new WatchGuide("Automatic tests paused","A saved tuning pause blocks setup. Review the previous test before making changes.");
            if(Choice==ScalingChoice.PreferGame)return new WatchGuide("In-game controls  ·  Manual","FrameDeck leaves rendering to the game. Use Resume auto to let FrameDeck choose again.");
            if(Choice==ScalingChoice.PreferExternal)return new WatchGuide("Keeping LSFG","This game keeps its saved LSFG preference. Resume auto lets FrameDeck choose again.");
            if(Choice!=ScalingChoice.Auto)return new WatchGuide("Paused for this game",Choice==ScalingChoice.PathChanged?
                "The saved LSFG preference no longer matches the game path.":"A saved choice prevents automatic changes. Review this game’s options below.");
            if(g.FGEditsPaused)return new WatchGuide("DLSS FG edits paused","Use Allow edits below to include this game again.");
            if(Invalid||!Full)return new WatchGuide(Invalid?"Check Auto setup":"Background setup off",
                Invalid?"Review the saved preference in Settings.":"Enable Auto setup to let Game watch configure eligible games.",Auto);
            if(!Watching)return new WatchGuide("Game watch off","Choose the drives to watch for installs and updates.",Steam);
            if(g.Launcher!=null&&!Other)return new WatchGuide("This launcher isn’t watched","Include games outside Steam on the selected drives.",Stores);
            if(!Included)return new WatchGuide("Outside Game watch","Review the watched drives and check the game’s installation.",Steam);
            if(failed||overdue)return new WatchGuide(failed?"Watch check failed":"Watch check overdue","Check the latest library status in Settings.",Steam);
            if(notice!=null){
                if(notice==WatchNotice.HelperOpen)return new WatchGuide("Profile edit deferred",notice.Detail);
                if(notice==WatchNotice.Repair)return new WatchGuide("Auto repair queued",notice.Detail);
                if(notice==WatchNotice.SettingsChanged)return new WatchGuide("Refreshing settings",notice.Detail);
                if(notice==WatchNotice.Unreadable)
                    return new WatchGuide("Check graphics files",notice.Detail);
                bool later=notice.Until>now;
                string title=later?"Retry after "+notice.Until.ToLocalTime().ToString("T"):
                    notice==WatchNotice.Closing?"Waiting for exit":notice==WatchNotice.Queued?"Queued for review":"Retry pending";
                return new WatchGuide(title,notice.Detail,null,later);
            }
            var paths=new EnhancementEvidence(g,gpu);
            if(paths.Conflict)return new WatchGuide(EnhancementEvidence.Overlap,EnhancementEvidence.ConflictDetail(g));
            if(paths.Unavailable)return new WatchGuide(EnhancementEvidence.UnavailableTitle,EnhancementEvidence.UnavailableDetail);
            if(g.Recomp&&g.RecompMode=="native")return new WatchGuide("Built-in generation selected","Leave external generation off for this game.");
            if(g.Scaling!=null&&g.FGState==FgSetting.Conflict)
                return new WatchGuide("Conflicting settings","Check the saved in-game generator before using the external profile.");
            bool restricted=g.Blocked||g.Info.Protected||g.Info.Multiplayer||g.Info.NeedsNetwork;
            if(!restricted&&GameFrameSettings.RouteAvailable(g,gpu)){
                if(unavailable)return new WatchGuide("Waiting for settings","The most recent check couldn’t confirm the saved preference.");
                if(GraphicsSwitch.CheckInGame(g))return new WatchGuide("Check FG in game",GraphicsSwitch.RebirthGuide);
                if(g.Preference!=null&&g.Preference.State==g.FGState&&g.Preference.ReaderIssue!="")
                    return new WatchGuide(g.Preference.Undo?"Override needs review":"Override unavailable",
                        g.Preference.ReaderIssue+(g.Preference.Undo?" Undo DLSS FG is still available.":""));
                if(g.FGState==FgSetting.Saved){
                    if(!g.HasEncore&&paths.Native!=EnhancementSignal.Saved)
                        return new WatchGuide("Recheck graphics settings","Rescan to confirm the saved game setting and adapter.");
                    return new WatchGuide(g.HasEncore?"Encore FG requested":"DLSS FG requested",g.HasEncore?
                        "Encore uses the game’s saved switch. Check Session report after play.":
                        "The native NVIDIA setting is saved. Keep external generation off and verify output in motion.");
                }
                if(g.FGState==FgSetting.Conflict||g.FGState==FgSetting.Preserved)
                    return new WatchGuide("Settings preserved","Check the existing graphics choices above before making changes.");
                if(g.FGState==FgSetting.Unsupported)return new WatchGuide("No verified switch","The detected file has no safe edit. FrameDeck checks again when supported settings appear.");
                if(g.FGState==FgSetting.Unchecked)return new WatchGuide("Check graphics files","The saved preference could not be verified. Review the file check above.");
                if(gpu.Legacy&&External)return new WatchGuide("External profiles only","Your current Auto setup preference excludes automatic Encore graphics edits.",Auto);
                if(!Automatic)return new WatchGuide("Automatic DLSS FG edits off","Allow Game watch to back up and request supported graphics settings.",Graphics);
                if(g.FGState==FgSetting.WaitingFile)return new WatchGuide("Waiting for graphics settings","Play normally and exit. Game watch checks again for a supported file.");
                if(g.AppId=="3669870"&&!Display)return new WatchGuide("Check display","FrameDeck needs a display target between 60 and 600 FPS for this setting.");
                return new WatchGuide("DLSS FG available","Game watch can request this setting after exit if the installation still passes its checks.");
            }
            if(g.HasEncore||g.ListedManaged||g.OtherGenerator)
                return new WatchGuide("Existing generator detected","Keep other generators off. Review the current installation before changing settings.");
            if(gpu.AvoidExternal(g))return new WatchGuide(gpu.Native?"Check in-game support":"LSFG setup held",
                "DLSS FG files were found. FrameDeck can’t confirm a safe automatic switch and avoids adding another generator.");
            if(!Start&&g.Scaling!=null&&g.Scaling.ExternalOnly)
                return new WatchGuide("Check LSFG startup","Automatic startup is off. Verify the renderer before relying on this external rule.",Startup);
            if(paths.Matched){
                if(paths.Optical==EnhancementSignal.ProfileOnly)return new WatchGuide("LSFG profile only","Check the renderer and startup manually. Capture and output are unknown.");
                if(!Start)return new WatchGuide("LSFG profile matched","Automatic startup with games is off. Lossless Scaling can still use its own rules.",Startup);
                return new WatchGuide("LSFG profile matched","Check startup on Overview. A saved match alone cannot confirm capture.");
            }
            if(g.External!="")return new WatchGuide("Existing LSFG rule","Review the saved profile and renderer before changing generators.");
            if(g.UnresolvedLoader)return new WatchGuide("Check existing loader","Another loader could already generate frames. Its files are preserved.");
            if(!restricted&&gpu.Legacy&&g.FoundFG&&g.Info.Eligible&&(g.EncoreReady||Compatible))
                return External?new WatchGuide("External profiles only","Encore installation isn’t included in your Auto setup choice.",Auto):
                    new WatchGuide("Encore candidate","Game watch rechecks offline eligibility, files and existing generators before installation.");
            if(!AllGames)return new WatchGuide(restricted?"External profiles only":"Shared LSFG setup off",
                "Enable Auto LSFG to check eligible games for a shared external profile.",Coverage);
            if(!Profiles)return new WatchGuide("Waiting for Lossless Scaling","Open Lossless Scaling once so it can create its settings.");
            if(!Display)return new WatchGuide("Check display","FrameDeck needs the primary display’s refresh rate for a new profile.");
            if(g.Exe==null&&g.CanObserve)return new WatchGuide("Waiting for the game window","Play normally so FrameDeck can identify the rendering process.");
            return new WatchGuide(restricted?"External profiles only":"No automatic match yet",
                "LSFG needs a confirmed renderer and no conflicting generator or custom rule.");
        }
    }
}

partial class Deck {
    void Reconsider(Game g){
        if(steamWatch==null||g.Install==null)return;
        steamWatch.RequestReview(g.Install.Key);
        watchDue=DateTime.MinValue;
    }
    void WatchCard(StackPanel parent,StackPanel options,Game g,DisplayTarget display,Func<bool> unavailable){
        uint id;
        if(g.Deferred||g.Desktop||g.BrowseOnly||g.Install==null||!UInt32.TryParse(g.AppId,out id)||g.AppId=="993090")return;
        var watch=steamWatch;
        string key=g.Install.Key;
        var state=WatchGuide.Snapshot.Read(g,Home,watch,display,ScalingEnabled);
        if(state.Monitor&&!UsableEncore(g)&&!g.ReviewTrial&&!g.RestoreOriginals&&!g.Incomplete&&!g.Ambiguous)
            SetupRow(options,"Monitoring only","Allow automatic setup and eligible tests again.","Leave monitor mode",()=>{
                if(polling||lastGame!=null){Notify("Wait for gameplay and the current check to finish.");return;}
                if(!Confirm(g,"Allow automatic setup and eligible tests for this game again? Any separate safety pause stays in place."))return;
                Execute(g,delegate{g.Tuning.SetMonitorOnly(false);Reconsider(g);return "Monitor mode cleared. Other preferences are unchanged.";});
            });
        Divider(parent,13);
        var lines=Stack();
        var title=Put(lines,Txt("",15,Purple,true));Gap(lines,4);
        var detail=Put(lines,Txt("",13,Muted));
        WatchNotice shown=null;
        GameFrameSettings.Preference saved=null;
        WatchGuide card=null;
        var action=Btn("Settings",null,delegate{
            if(busy||diskStopped||Selected!=g||checkingLaunch||watch!=steamWatch||card==null)return;
            if(card.Sooner){
                if(watch!=null&&watch.TrySooner(key,shown)){
                    watchDue=DateTime.MinValue;
                    Notify("Retry requested. All game and safety checks still apply.");
                }
            }else if(card.Setting!=null){
                string name=card.Setting;
                OpenSettings(0);
                Button toggle;
                if(settingButtons.TryGetValue(name,out toggle)){toggle.Focus();toggle.BringIntoView();}
            }
        });
        action.Margin=new Thickness(14,0,0,0);
        Put(parent,Pair(lines,action));
        bool failed=false,overdue=false,expired=false,stale=false;
        updatePage=delegate{
            if(profile!=g||Selected!=g||watch!=steamWatch)return;
            var notice=watch==null?null:watch.Notice(key);
            var now=DateTime.UtcNow;
            bool late=!WatchPlaying&&!polling&&!busy&&health.Overdue(now);
            bool elapsed=notice!=null&&notice.Until<=now;
            if(card!=null&&stale==unavailable()&&saved==g.Preference&&shown==notice&&failed==health.Failed&&overdue==late&&elapsed==expired)return;
            saved=g.Preference;stale=unavailable();
            shown=notice;failed=health.Failed;overdue=late;expired=elapsed;
            card=state.Describe(g,Hardware.Current,notice,now,failed,overdue,stale);
            title.Text="Game watch   ·   "+card.Title;detail.Text=card.Detail;
            string verb=card.Sooner?"Check sooner":"Settings";
            action.Content=verb;
            action.ToolTip=card.Sooner?"Request a normal check before the retry deadline":card.Setting;
            AutomationProperties.SetName(action,verb+"   "+(card.Setting??g.Name));
            AutomationProperties.SetHelpText(action,card.Detail);
            ShowPart(action,card.Sooner||card.Setting!=null);
        };
        updatePage();
    }
}
