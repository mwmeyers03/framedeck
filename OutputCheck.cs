using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using Forms=System.Windows.Forms;

// A snapshot of an already validated interval. Never persist it or derive a
// generated rate by subtracting values with different sampling windows.
sealed class OutputSample {
    readonly string files,run;
    readonly int pid;
    readonly System.Diagnostics.Stopwatch age=System.Diagnostics.Stopwatch.StartNew();
    readonly DateTime captured=DateTime.UtcNow;
    static readonly TimeSpan Lifetime=TimeSpan.FromSeconds(10);
    // A slow or rolled-back UTC clock must not buy another ten seconds.
    // Charge the time already spent collecting the sample before capture.
    internal static bool TooOld(DateTime end,DateTime captured,DateTime now,TimeSpan elapsed){
        return now-end>Lifetime||elapsed>Lifetime-(captured>end?captured-end:TimeSpan.Zero);
    }
    internal bool Expired(DateTime now){return TooOld(End,captured,now,age.Elapsed);}
    // A delayed tick must retire the snapshot before walking the library.
    // The lookup itself may also run past the deadline.
    internal bool StillCurrent(Func<OutputSample> lookup,DateTime now){
        if(now<End||Expired(now)||lookup()!=this)return false;
        var after=DateTime.UtcNow;
        return after>=End&&!Expired(after);
    }
    internal readonly DateTime End;
    internal readonly double Base,Presented,Tail;
    internal readonly int Hitches,Batches;
    internal readonly bool? SameWindow;
    internal readonly bool Paired;
    internal readonly string WindowSummary;
    internal string NextCheck {
        get{return Paired?
            "Replay the same scene and compare rendered P99 across runs. Lower P99 means shorter frame times at the slow end.":
            "Keep the game in focus for 40 seconds without changing graphics settings. Reopen this check for a matching interval.";}
    }
    internal OutputSample(TimingPreview p,string binding,string launch){
        files=binding;run=launch;End=p.Scene.End;pid=p.State.process.id;
        Base=p.Chart.Real;Presented=p.Scene.BatchFps;Tail=p.Chart.Tail;
        Hitches=p.Chart.Hitches;Batches=p.Scene.Batches;
        var windows=RateWindows.Read(p);
        SameWindow=windows.Same; Paired=windows.Paired;
        WindowSummary=windows.Summary;
        if(Paired)WindowSummary+="   ·   "+((p.Scene.ToMs-p.Scene.FromMs)/1000).ToString("0.#")+" s";
    }
    internal bool Current(Game g,PlaySession s,DateTime now){
        bool expired;
        return Current(g,s,now,out expired);
    }
    bool MatchesSession(PlaySession s,DateTime now){
        return s!=null&&s.Output==this&&s.Recent(now)&&!s.ChangedProfile&&s.Sampled==End&&
            pid>0&&s.Pid==pid&&End>=s.Started&&End<=now&&!String.IsNullOrEmpty(run)&&s.Run==run;
    }
    internal bool ValidReadings {
        get {return Base>0&&Base<=2000&&Tail>0&&!Double.IsInfinity(Tail)&&Presented>0&&Presented<=2000&&
            Hitches>=0&&Batches>=5;}
    }
    internal bool Current(Game g,PlaySession s,DateTime now,out bool expired){
        bool matched=MatchesSession(s,now)&&s.Fits(g)&&PlaySession.Observable(g)&&
            String.Equals(s.RendererPath,PlaySession.Renderer(g),StringComparison.OrdinalIgnoreCase)&&
            PerformanceRun.Id(files)&&files==g.CheckedFiles&&!String.IsNullOrWhiteSpace(g.Install.Build)&&
            ValidReadings;
        expired=matched&&Expired(now);
        return matched&&!expired;
    }
    internal OutputSample ForReview(Game g,PlaySession active,System.Collections.Generic.IEnumerable<Game> games,
        DateTime now,bool card,out bool expired){
        expired=false;
        // Old cards can report only the absence of fresh timing. Avoid hashing
        // keys and scanning the library unless a rate or exact reason is needed.
        if(card&&Expired(now)){
            expired=MatchesSession(active,now);
            return null;
        }
        bool old;
        if(!Current(g,active,now,out old)){
            if(!old)return null;
            if(card){expired=true;return null;}
        }
        if(PlaySession.Exact(games,active.RendererPath)!=g)return null;
        // A large renderer inventory can itself take us past the deadline.
        var after=DateTime.UtcNow;
        if(!MatchesSession(active,after))return null;
        expired=old||Expired(after);
        return expired?null:this;
    }
}

sealed class LaunchTimingDialog:FlowDialog {
    internal LaunchTimingDialog(LaunchTrace.Handoff timing,bool remember)
        :base("Last launch timing",timing==null?"Play activity":timing.Route+"   ·   "+timing.When,650,timing==null?335:650){
        if(timing==null){
            var empty=Card(remember?"No recent handoff":"History is off");
            Add(empty,TextLine(remember?
                "This view shows the last game or launcher request that returned from Windows within five minutes. Cancelled or failed checks do not replace it.":
                "Timing is unavailable while recent games are off or history is paused. Review Play preferences to change this.",14,Muted));
        }else{
            var checks=Card("Before dispatch");
            Add(checks,Pair(TextLine("From the selection check",14,Bright),TextLine(timing.Before,16,Violet,true)));
            if(timing.Checks!=""){
                Space(checks);
                Add(checks,TextLine(timing.Checks,14,Muted));
            }
            var os=Card("Windows handoff");
            Add(os,Pair(TextLine(timing.Client?"Launcher call":"Store call",14,Bright),TextLine(timing.Windows,16,Violet,true)));
            Space(os);
            Add(os,TextLine(timing.Guidance,13,Muted));
            var after=Card(timing.Client?"Choose the game in the launcher":"After Windows returned");
            Add(after,TextLine(timing.Observed,14,Bright));
            Space(after);
            Add(after,TextLine(timing.Client?
                "No game launch or output is verified.":
                "First sightings include polling delay. They do not measure game readiness, capture, generated FPS or latency.",13,Muted));
            Add(Body,TextLine("Snapshot of the last returned request. Missing intervals are omitted. Reopen for an updated view.",13,Muted));
        }
        var close=ActionButton(Footer,"Done",Close,true);
        Shown+=delegate{close.Focus();};
    }
}


sealed class OutputReview:FlowDialog {
    OutputSample displayed;
    Action withdraw;
    // A check can lose its evidence, never silently acquire another sample.
    internal bool RetainTiming(Func<OutputSample> lookup,DateTime now){
        if(displayed==null||IsDisposed||Disposing)return false;
        bool keep=displayed.StillCurrent(lookup,now);
        if(IsDisposed||Disposing||displayed==null)return false;
        if(keep)return true;
        displayed=null;
        withdraw();
        withdraw=null;
        return false;
    }
    internal void OfferReport(Func<CheckReport> read,Func<bool> current=null){
        var preview=export=ActionButton(Secondary,"Export…",delegate{
            var report=read();
            if(report==null||retired||current!=null&&!current()){
                Notice(this,"Check changed","Return to Play and reopen Output check for the current setup.");
                return;
            }
            using(var dialog=new ReportPreview(report,current,current!=null))dialog.ShowDialog(this);
        });
        AutomationProperties.SetName(preview,"Preview a redacted local report");
        preview.ToolTip="Preview a local text report without game names, paths or identifiers.";
    }
    bool retired;
    Button export,setupButton;
    internal bool RetainCheck(Func<bool> current){
        if(retired||IsDisposed||Disposing)return false;
        if(current==null||current())return true;
        retired=true;displayed=null;withdraw=null;
        if(export!=null)export.IsEnabled=false;
        setupButton.IsEnabled=false;setupButton.Visibility=Visibility.Collapsed;
        Body.Children.Clear();
        var changed=Card("This check changed");
        Add(changed,TextLine("The launch, game match or evidence changed. Refresh to see the latest observations before exporting.",14,Muted));
        var refresh=ActionButton(Footer,"Refresh check",()=>DialogResult=Forms.DialogResult.Retry,true);
        AutomationProperties.SetHelpText(refresh,"Recheck this game without starting it or changing any settings.");
        Viewport.ScrollToTop();
        return false;
    }
    internal void WatchTiming(Func<OutputSample> current,Func<bool> valid=null){
        if((displayed==null&&valid==null)||IsDisposed||Disposing)return;
        var timer=new Forms.Timer{Interval=250};
        Func<bool> check=delegate{
            if(!RetainCheck(valid))return false;
            if(displayed!=null)RetainTiming(current,DateTime.UtcNow);
            return valid!=null||displayed!=null;
        };
        timer.Tick+=delegate{if(!check())timer.Stop();};
        Load+=delegate{if(check())timer.Start();};
        Disposed+=delegate{timer.Dispose();displayed=null;withdraw=null;current=null;valid=null;};
    }
    internal OutputReview(string name,string state,string reason,string next,OutputSample sample,bool drives,LaunchTrace trace,bool expired,EnhancementEvidence paths)
        :base("Output check",name,650,trace!=null?690:sample==null?(paths.HasDetails?560:460):620){
        var setup=Card(state);
        Add(setup,TextLine(reason,14,Bright));
        if(paths.HasDetails){
            Space(setup,12);
            Add(setup,TextLine("Settings at last check",13,Violet,true));
            Space(setup,5);
            Add(setup,Pair(TextLine("NVIDIA DLSS FG",14,Muted),TextLine(paths.NativeLabel,14,Bright,true)));
            Space(setup,3);
            Add(setup,Pair(TextLine("Optical flow (LSFG)",14,Muted),TextLine(paths.OpticalLabel,14,Bright,true)));
        }
        StackPanel numbers=null;
        if(sample!=null){
            numbers=Card("Encore timing observed   ·   "+sample.End.ToLocalTime().ToString("G"));
            Add(numbers,TextLine(sample.WindowSummary,14,sample.Paired?Mint:Gold,true));
            Space(numbers,6);
            Add(numbers,TextLine(sample.Base.ToString("F1")+" FPS rendered average"+(sample.Paired?"     /     ":"\n")+
                sample.Presented.ToString("F1")+" FPS presented median",16,Bright,true));
            Space(numbers,6);
            Add(numbers,TextLine("Rendered P99   "+sample.Tail.ToString("F1")+" ms     ·     "+sample.Hitches+(sample.Hitches==1?" interval":" intervals")+
                " ≥ 50 ms\nEncore recorded "+sample.Batches+" software presentation batches. Generated FPS and display output remain unknown. Input latency is unmeasured.",13,Muted));

        }
        var check=Card("Output unknown   /   Next check");
        if(expired){
            Add(check,TextLine("Timing expired. The game was seen in focus, but the sample is over 10 seconds old.",14,Gold));
            Space(check,6);
        }
        var action=Add(check,TextLine(next,14,Bright));
        Space(check,8);
        var note=Add(check,TextLine(sample!=null?"Rates expire 10 seconds after the recorded time or sooner if the session changes.":
            "Use one generator. A target, multiplier or single FPS counter cannot verify generated frames.",13,Muted));
        if(sample!=null){
            displayed=sample;
            withdraw=delegate{
                numbers.Children.Clear();
                Add(numbers,TextLine("Timing expired or no longer matched",16,Gold,true));
                action.Text="Return to the game and keep it in focus for 40 seconds. Reopen this check for fresh Encore timing.";
                note.Text="Only a matching sample up to 10 seconds old can show rates.";
            };
        }
        if(trace!=null){
            var evidence=trace.Evidence();
            var stages=Card("Last Play   ·   "+trace.Started.ToLocalTime().ToString("T")+"   /   "+(evidence.Mismatch==null?trace.Observation():evidence.Mismatch.Reason));
            if(evidence.Mismatch!=null){
                Add(stages,TextLine(evidence.Mismatch.Next,14,Gold,true));
                Space(stages);
                Add(stages,TextLine("Game and helper observations are withheld. Open Last launch timing in Play to review the Windows call.",13,Muted));
            }else{
                if(evidence.HelperSummary!=""){
                    Add(stages,TextLine(evidence.HelperSummary,14,
                        evidence.Exited||evidence.Helper=="FAILED"?Gold:Bright,true));
                    Space(stages,6);
                }
                string spans=trace.Intervals();
                if(spans!=""){Add(stages,TextLine(spans,14,Violet,true));Space(stages,6);}
                Add(stages,TextLine("FrameDeck records first sightings for up to 90 seconds and keeps them for 5 minutes. Reopen to refresh. A process or window cannot verify generated frames.",13,Muted));
                Space(stages,8);
                Add(stages,TextLine(trace.Details(),13,Muted));
            }
        }
        var close=ActionButton(Footer,"Done",Close);
        setupButton=ActionButton(Footer,drives?"Manage libraries":"Game setup",()=>DialogResult=Forms.DialogResult.OK,true);
        Shown+=delegate{close.Focus();};
    }
}

partial class Deck {
    void ShowLastTiming(){
        if(page!=PlayPage||busy||checkingLaunch||diskStopped||resultsOpen)return;
        using(var dialog=new LaunchTimingDialog(LastTiming(),shelf!=null&&shelf.Remember&&!shelfLocked))
            dialog.ShowDialog(this);
    }
    OutputSample FreshOutput(PlayItem item){
        bool expired;
        return FreshOutput(item,DateTime.UtcNow,out expired);
    }
    OutputSample FreshOutput(PlayItem item,DateTime now,out bool expired,bool card=false){
        expired=false;
        if(!timeline.HasActive||item.Key==null||item.Held||item.Special||!shelf.Remember||item.Review)return null;
        var active=timeline.LatestActive(item.Key);
        var g=item.Game;
        if(active==null||active.Output==null||active.Build!=item.Build||!UsableEncore(g)||
            EnhancementEvidence.Overlapping(g)||
            RouteFor(item.Summary)!=Coverage.Encore||timeline.Request(item.Key)!=null||
            timeline.Find(item.Key,item.Build)!=active)return null;
        return active.Output.ForReview(g,active,games,now,card,out expired);
    }
        PlaySession DisputedOutput(PlayItem item,DateTime now){
            if(!timeline.HasActive||item.Key==null||item.Held||item.Special||!shelf.Remember||item.Review)return null;
            var active=timeline.LatestActive(item.Key);
            if(active==null||active.Dispute==SourceDispute.None||active.Output!=null||active.Build!=item.Build||
               !active.ValidProcess||!active.Recent(now)||active.DisputedAt<active.Started||active.DisputedAt>now||
               now-active.DisputedAt>TimeSpan.FromSeconds(10)||timeline.Request(item.Key)!=null||
               timeline.Find(item.Key,item.Build)!=active)return null;
            var g=item.Game;
            if(g==null||!active.Fits(g)||!PerformanceRun.Id(active.DisputeFiles)||active.DisputeFiles!=g.CheckedFiles||
               !UsableEncore(g)||EnhancementEvidence.Overlapping(g)||PlaySession.Exact(games,active.RendererPath)!=g)return null;
            return active;
        }
        bool SameDispute(PlayItem item,PlaySession seen){
            var latest=DisputedOutput(item,DateTime.UtcNow);
            return latest==null?seen==null:seen!=null&&latest.Run==seen.Run&&
                latest.DisputedAt==seen.DisputedAt&&latest.Dispute==seen.Dispute&&latest.DisputeFiles==seen.DisputeFiles;
        }
    LaunchTrace OutputTrace(PlayItem item){
        // Reject unrelated tiles by their existing display keys. Positive
        // matches still go through the complete live identity checks.
        if(observedLaunch==null||item.Key!=observedLaunch.Key||item.Build!=observedLaunch.Build)return null;
        var trace=TraceFor(item.Game);
        if(trace==null)return null;
        var active=timeline.LatestActive(item.Key);
        // A second launch may still be inside the previous trace's lifetime.
        if(active!=null&&trace.SessionKey!=active.Pid+"|"+active.Started.Ticks)return null;
        return trace;
    }
    static string CheckAction(PlayItem item){
        var g=item.Game;
        if(item.Held)return "Refresh setup";
        if(g.Deferred)return "Check drive";
        if(g.Incomplete||g.Ambiguous||g.ReviewLaunch)return "Resolve install";
        if(item.Title=="Two generation paths"||g.FGState==FgSetting.Conflict)return "Choose one generator";
        if(g.RuleChanged||g.ReviewScaling)return "Check LSFG rule";
        if(item.Review)return EncoreInstalled(g)?"Check Encore":"Review issue";
        if(item.First&&EncoreInstalled(g))return "Encore  ·  Setup guide";
        if(item.Queue!="")return "Why setup waits";
        if(g.SavedChoice==ScalingChoice.PreferGame)return "Review in-game choice";
        if(g.SavedChoice==ScalingChoice.Paused||g.SavedChoice==ScalingChoice.PathChanged||g.FGEditsPaused)return "Review hold";
        if(g.SavedChoice==ScalingChoice.PreferExternal&&item.Configured)return "Keep LSFG  ·  Verify";
        return item.Configured?"Verify output":item.First?"Check first launch":"Check options";
    }
    static OutputReview BuildOutputReview(PlayItem item,OutputSample sample,LaunchTrace trace=null,bool expired=false,SourceDispute dispute=SourceDispute.None){
        var g=item.Game;
        string reason=item.Detail;
        var paths=new EnhancementEvidence(g,Hardware.Current);
        string next=NextStep(item.Summary)??OutputStep(item.Summary);
            if(dispute!=SourceDispute.None)
                return new OutputReview(item.ActionName,"Conflicting readings",
                    "The last check found conflicting timing evidence. This reading cannot verify output.",
                    SessionSource.Explain(dispute),null,false,trace,false,paths);
        if(g.RecompListing&&g.Deferred){
            reason=item.Summary.Detail;
            next="Review the installation in RecompLauncher. Use a dedicated game folder and rescan before setting up FG.";
        }else if(g.Deferred){
            reason="Cached entry. This drive was outside the last scan. The current installation is unverified.";
            next="Connect the drive, include it in Manage libraries and scan again before relying on this setup.";
        }else if(g.Incomplete||g.Ambiguous||g.ReviewLaunch){
            reason=g.Ambiguous?"Multiple installations or renderers match. Automatic changes are held.":"Installation details are incomplete. This entry needs review.";
            next="Check the install folder and launcher, then refresh with F5. Keep automation on hold until the renderer is unique.";
        }else if(item.Configured){
            switch(RouteFor(item.Summary)){
                case Coverage.External:
                    reason=(g.Scaling.Shared?"Shared":"Individual")+" LSFG rule for "+System.IO.Path.GetFileName(g.Scaling.File)+
                    ". LSFG is an external fallback using optical flow. Capture and generated FPS are unknown.";
                    next=paths.Optical==EnhancementSignal.ProfileOnly?
              item.Summary.ProfileCheck+" Keep other generators off before testing capture.":
                        "If permitted, disable in-game and driver FG. Use borderless mode and focus the game. In motion, check capture and both counters in the Lossless Scaling overlay.";
                    break;
                case Coverage.InGame:
                    reason=g.Recomp?"The built-in generator is selected.":"FrameDeck found a supported GPU and an enabled switch in the game’s settings. Generated frames are still unverified.";
                    next="Keep external and driver generation off. Check the in-game FG switch and compare the overlay’s render and output counters during motion. If either is missing, leave output unverified.";
                    break;
                case Coverage.Encore:
                    reason="Encore files and a saved frame generation request were found.";
                    next=sample!=null?sample.NextCheck:
                        "Keep other generators off. Play an offline scene in focus for at least 40 seconds, then reopen this check for Encore timing.";
                    break;
            }
            if(expired)next="Return to the game and keep it in focus for 40 seconds. Reopen this check for fresh Encore timing.";
            else if(sample==null&&trace!=null&&!item.Review&&item.Queue==""&&
                (!trace.Has("Game in foreground")||RouteFor(item.Summary)==Coverage.External))
                next=RouteFor(item.Summary)==Coverage.External?trace.Evidence().OpticalNext??trace.Advice():trace.Advice();
        }else if(item.First)next=item.Summary.Detail;
        if(Covers(item.Summary,Coverage.EncoreCheck)){
            reason="Encore installed. No verified FG request. "+reason;
            if(g.FGState==FgSetting.WaitingFile&&item.First){
                reason="Encore is installed. No supported graphics file was found. The game may store its choice elsewhere.";
                if(g.AppId=="1903340"||g.AppId=="2272250")
                    reason+="\nExpected file   ·   %LOCALAPPDATA%\\"+(g.AppId=="1903340"?"Sandfall":"FMF2")+@"\Saved\Config\Windows\GameUserSettings.ini";
                next=NextStep(item.Summary)??item.Summary.Detail;
            }
        }
        if(item.QueueReason!=""&&!reason.Contains(item.QueueReason))reason+="\nGame watch   ·   "+item.QueueReason;
        if(g.ManualStatus!="")reason+="\nYour choice   ·   "+g.ManualStatus+". Choices can overlap a saved setup.";
        if(!item.Configured&&g.ManualStatus!=""&&!item.Review&&!item.First&&!g.Deferred&&!g.Ambiguous&&!g.Incomplete)
            next="Review the saved choice in Game setup before resuming automation. Existing rules can still activate.";
        return new OutputReview(item.ActionName,(item.Configured?"Saved setup":"Needs verification")+"   /   "+
            (item.Configured&&paths.Native==EnhancementSignal.Saved?"NVIDIA DLSS FG":item.Title),reason,next,sample,g.Deferred,trace,expired,paths);
    }
    static CheckReport ReportFor(PlayItem item,OutputSample sample,bool expired,LaunchTrace trace,bool replaced=false,bool? playing=null,SourceDispute dispute=SourceDispute.None){
        var g=item.Game;
        bool duplicate=g.Ambiguous||(g.Info!=null&&g.Info.DuplicateRecord);
        bool hold=item.Held||g.SavedChoice==ScalingChoice.Paused||g.SavedChoice==ScalingChoice.PathChanged||duplicate||g.Incomplete||g.Deferred||g.TuningPaused||g.FGEditsPaused||g.FGState==FgSetting.Conflict;
        var route=CheckReport.Selection.Unknown;
        if(!hold&&!item.Review&&item.Configured){
            switch(RouteFor(item.Summary)){
                case Coverage.External: route=CheckReport.Selection.External;break;
                case Coverage.InGame: route=CheckReport.Selection.InGame;break;
                case Coverage.Encore: route=CheckReport.Selection.Enhancement;break;
            }
        }
        var paths=new EnhancementEvidence(g,Hardware.Current);
        bool conflict=paths.Conflict;
        if(conflict||paths.Unavailable)hold=true;
        route=paths.Selection(route,hold);
        LaunchEvidence launch=null;
        if(!hold&&trace!=null){
            launch=trace.Evidence();
        }
        bool invalid=sample!=null&&sample.End>DateTime.UtcNow;
        bool stale=expired||(sample!=null&&sample.Expired(DateTime.UtcNow));
        string timing=DiagnosticRules.Timing.Resolve(!hold&&!item.Review&&(sample!=null||expired||replaced),
            !replaced,!replaced,!stale,invalid);
        return new CheckReport(duplicate,g.Incomplete,g.Deferred,hold,!String.IsNullOrEmpty(item.Queue),
            item.Configured,route,timing,launch,conflict,sample==null?(bool?)null:sample.SameWindow,
            g.FGEditsPaused||g.TuningPaused||g.SavedChoice==ScalingChoice.Paused,playing,
            g.FGState==FgSetting.Conflict||g.SavedChoice==ScalingChoice.PathChanged,paths,dispute,sample);
    }
    bool ReviewCurrent(PlayTile tile,PlayItem item){
        return page==PlayPage&&!busy&&!checkingLaunch&&!diskStopped&&!resultsOpen&&tile.Item==item&&
            globalBody.IsAncestorOf(tile.Frame)&&games.Contains(item.Game)&&!item.Held&&
            item.Row!=null&&item.Row.Matches(item.Game,steamWatch);
    }
    void CheckOutput(PlayTile tile){
        var item=tile.Item;
        if(!ReviewCurrent(tile,item)){RefreshPlaySetup();return;}
        if(item.Game.RecompListing&&item.Game.Deferred){Navigate(1);return;}
        while(ReviewCurrent(tile,item)){
            bool expired;
            var sample=FreshOutput(item,DateTime.UtcNow,out expired);
            var observed=OutputTrace(item);
            var receipt=new LaunchTrace.Receipt(observed);
                var issue=DisputedOutput(item,DateTime.UtcNow);
                var dispute=issue==null?SourceDispute.None:issue.Dispute;
                Func<bool> current=()=>ReviewCurrent(tile,item)&&receipt.Current(OutputTrace(item))&&SameDispute(item,issue);
            using(var dialog=BuildOutputReview(item,sample,observed,expired,dispute)){
                bool includesTiming=false;
                Func<bool?> playing=()=>item.Key==null?(bool?)null:Playing(item.Key,item.Build);
                bool? atPreview=null;
                dialog.OfferReport(delegate{
                    if(!current())return null;
                    bool lost;
                    var now=FreshOutput(item,DateTime.UtcNow,out lost);
                    bool keep=sample!=null&&Object.ReferenceEquals(sample,now)&&dialog.RetainTiming(()=>now,DateTime.UtcNow);
                    bool replaced=sample!=null&&now!=null&&!Object.ReferenceEquals(sample,now);
                    includesTiming=keep;
                    atPreview=playing();
                    var report=ReportFor(item,keep?sample:null,!replaced&&(expired||lost),observed,replaced,
                        atPreview,dispute);
                    return current()?report:null;
                },()=>current()&&playing()==atPreview&&
                    (!includesTiming||sample.StillCurrent(()=>FreshOutput(item),DateTime.UtcNow)));
                dialog.WatchTiming(()=>FreshOutput(item),current);
                var result=dialog.ShowDialog(this);
                if(result==Forms.DialogResult.Retry)continue;
                if(result!=Forms.DialogResult.OK)return;
                break;
            }
        }
        if(!ReviewCurrent(tile,item)){Notify("Setup changed. Check the current card again.");return;}
        if(item.Game.Deferred)ChooseDrives();else ShowGame(item.Game,SetupTab);
    }
    Action OutputLink(Panel card,PlayTile tile){
        if(tile.Item.Special)return delegate{};
        var link=Put(card,Btn("",null,()=>CheckOutput(tile),false,true));
        link.MinHeight=22;link.Padding=new Thickness(2,1,2,1);link.HorizontalAlignment=HorizontalAlignment.Left;
        var text=OneLine("",12,Purple,true);link.Content=text;
        AutomationProperties.SetName(link,"Output check for "+tile.Item.ActionName);
        return delegate{
            var item=tile.Item;
            bool expired;
            var sample=FreshOutput(item,DateTime.UtcNow,out expired,true);
            var trace=sample==null&&!expired&&!item.Held&&item.Suggestion==null&&item.Queue==""?OutputTrace(item):null;
                var issue=sample==null?DisputedOutput(item,DateTime.UtcNow):null;
            text.Text=issue!=null?"Conflicting readings  ›":sample!=null?"Timing  ·  "+sample.End.ToLocalTime().ToString("HH:mm:ss")+"  ›":
                expired?"No fresh timing  ›":
                item.Held?"Refresh setup  ›":item.Suggestion!=null?item.Suggestion.Action+"  ›":
                item.Queue!=""?"Watch details  ›":trace!=null?trace.Observation()+"  ›":item.Configured?"Output unknown  ›":
                item.Game.ManualStatus!=""?"Saved choice  ›":"Setup details  ›";
            text.Foreground=issue!=null?Amber:sample!=null?(sample.Paired?Green:Amber):item.Review||item.Held?Amber:item.Suggestion!=null?Purple:Muted;
            string help=issue!=null?SessionSource.Explain(issue.Dispute):sample!=null?"Encore timing at "+sample.End.ToLocalTime().ToString("T")+". "+sample.WindowSummary+" Generated FPS and display output remain unknown.":
                expired?"Output unknown. Open this check to review the latest timing.":
                item.Suggestion!=null?item.Suggestion.Help:item.Queue!=""?item.QueueHelp:
                trace!=null?"Last Play at "+trace.Started.ToLocalTime().ToString("T")+". Generated FPS unknown.":item.Detail;
            link.ToolTip=help;
            AutomationProperties.SetHelpText(link,help);
            AutomationProperties.SetItemStatus(link,item.Configured&&sample==null?"Verify output  ·  "+text.Text:text.Text);
        };
    }
}
