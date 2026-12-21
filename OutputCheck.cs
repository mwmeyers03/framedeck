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
        SameWindow=p.Chart.MatchesWindow(p.Scene);
        // The same diagnostic rule gates both the comparison guidance and
        // the shared duration. A matching process alone cannot pair rates.
        Paired=DiagnosticRules.FramePair.Resolve(true,true,SameWindow,true,true)=="PAIR";
        WindowSummary=MeasurementEvidence.Windows(SameWindow);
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
    internal bool Current(Game g,PlaySession s,DateTime now,out bool expired){
        bool matched=MatchesSession(s,now)&&s.Fits(g)&&PlaySession.Observable(g)&&
            String.Equals(s.RendererPath,PlaySession.Renderer(g),StringComparison.OrdinalIgnoreCase)&&
            PerformanceRun.Id(files)&&files==g.CheckedFiles&&!String.IsNullOrWhiteSpace(g.Install.Build)&&
            Base>0&&Base<=2000&&Tail>0&&!Double.IsInfinity(Tail)&&Presented>0&&Presented<=2000;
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
    internal void OfferReport(Func<CheckReport> read){
        var preview=ActionButton(Secondary,"Export…",delegate{
            var report=read();
            if(report==null){
                Notice(this,"Check changed","Return to Play and reopen Output check for the current setup.");
                return;
            }
            using(var dialog=new ReportPreview(report))dialog.ShowDialog(this);
        });
        AutomationProperties.SetName(preview,"Preview a redacted local report");
        preview.ToolTip="Preview a local text report without game names, paths or identifiers.";
    }
    internal void WatchTiming(Func<OutputSample> current){
        if(displayed==null||IsDisposed||Disposing)return;
        var timer=new Forms.Timer{Interval=200};
        timer.Tick+=delegate{
            if(!RetainTiming(current,DateTime.UtcNow))timer.Stop();
        };
        Load+=delegate{if(RetainTiming(current,DateTime.UtcNow))timer.Start();};
        Disposed+=delegate{timer.Dispose();displayed=null;withdraw=null;current=null;};
    }
    internal OutputReview(string name,string state,string reason,string next,OutputSample sample,bool drives,LaunchTrace trace,bool expired)
        :base("Output check",name,650,trace!=null?690:sample==null?460:620){
        var setup=Card(state);
        Add(setup,TextLine(reason,14,Bright));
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
            var stages=Card("Last Play   ·   "+trace.Started.ToLocalTime().ToString("T")+"   /   "+trace.Observation());
            var events=trace.DiagnosticEvents();
            var evidence=new LaunchEvidence(events,!String.IsNullOrEmpty(trace.SessionKey));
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
        var close=ActionButton(Footer,"Done",Close);
        ActionButton(Footer,drives?"Manage libraries":"Game setup",()=>DialogResult=Forms.DialogResult.OK,true);
        Shown+=delegate{close.Focus();};
    }
}

partial class Deck {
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
            RouteFor(item.Summary)!=Coverage.Encore||timeline.Request(item.Key)!=null||
            timeline.Find(item.Key,item.Build)!=active)return null;
        return active.Output.ForReview(g,active,games,now,card,out expired);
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
    static OutputReview BuildOutputReview(PlayItem item,OutputSample sample,LaunchTrace trace=null,bool expired=false){
        var g=item.Game;
        string reason=item.Detail;
        string next=NextStep(item.Summary)??OutputStep(item.Summary);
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
                        ". LSFG is an external fallback. Capture and generated FPS are unknown.";
                    next="If permitted, disable in-game and driver FG. Use borderless mode and focus the game. In motion, check capture and both counters in the Lossless Scaling overlay.";
                    break;
                case Coverage.InGame:
                    reason=g.Recomp?"The built-in generator is selected.":"A supported native DLSS FG setting is saved.";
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
                next=trace.Advice();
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
        return new OutputReview(item.ActionName,(item.Configured?"Saved setup":"Needs verification")+"   /   "+item.Title,reason,next,sample,g.Deferred,trace,expired);
    }
    static CheckReport ReportFor(PlayItem item,OutputSample sample,bool expired,LaunchTrace trace,bool replaced=false,bool? playing=null){
        var g=item.Game;
        bool duplicate=g.Ambiguous||(g.Info!=null&&g.Info.DuplicateRecord);
        bool hold=item.Held||duplicate||g.Incomplete||g.Deferred||g.TuningPaused||g.FGEditsPaused||g.FGState==FgSetting.Conflict;
        var route=CheckReport.Selection.Unknown;
        if(!hold&&!item.Review&&item.Configured){
            switch(RouteFor(item.Summary)){
                case Coverage.External: route=CheckReport.Selection.External;break;
                case Coverage.InGame: route=CheckReport.Selection.InGame;break;
                case Coverage.Encore: route=CheckReport.Selection.Enhancement;break;
            }
        }
        bool eligible=!duplicate&&!g.Deferred&&!g.Incomplete&&!g.Recomp&&!g.HasEncore&&
            (g.Preference==null||String.IsNullOrEmpty(g.Preference.ReaderIssue));
        bool? nativeOn=!eligible?(bool?)null:g.FGState==FgSetting.Saved?true:
            g.FGState==FgSetting.Ready?(bool?)false:null;
        bool external=g.Scaling!=null&&g.Scaling.Ready&&!g.Scaling.NeedsProof;
        bool supported=nativeOn==true&&Hardware.Current.Native&&GameFrameSettings.SupportsGamePath(g,Hardware.Current);
        string request=DiagnosticRules.Route.Resolve(nativeOn,external,supported,nativeOn.HasValue,hold);
        bool conflict=request=="CONFLICT";
        if(request=="NATIVE_REQUEST"&&route==CheckReport.Selection.InGame)route=CheckReport.Selection.Native;
        if(request=="FALLBACK_REQUEST"&&route==CheckReport.Selection.External)route=CheckReport.Selection.Fallback;
        if(conflict||request=="HELD")hold=true;
        LaunchEvidence launch=null;
        if(!hold&&trace!=null){
            var events=trace.DiagnosticEvents();
            launch=new LaunchEvidence(events,!String.IsNullOrEmpty(trace.SessionKey));
        }
        bool invalid=sample!=null&&sample.End>DateTime.UtcNow;
        bool stale=expired||(sample!=null&&sample.Expired(DateTime.UtcNow));
        string timing=DiagnosticRules.Timing.Resolve(!hold&&!item.Review&&(sample!=null||expired||replaced),
            !replaced,!replaced,!stale,invalid);
        return new CheckReport(duplicate,g.Incomplete,g.Deferred,hold,!String.IsNullOrEmpty(item.Queue),
            item.Configured,route,timing,launch,conflict,sample==null?(bool?)null:sample.SameWindow,
            g.FGEditsPaused||g.TuningPaused||g.SavedChoice==ScalingChoice.Paused,playing,
            g.FGState==FgSetting.Conflict||g.SavedChoice==ScalingChoice.PathChanged);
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
        bool expired;
        var sample=FreshOutput(item,DateTime.UtcNow,out expired);
        var observed=OutputTrace(item);
        using(var dialog=BuildOutputReview(item,sample,observed,expired)){
            dialog.OfferReport(delegate{
                if(!ReviewCurrent(tile,item)||!Object.ReferenceEquals(observed,OutputTrace(item)))return null;
                bool lost;
                var now=FreshOutput(item,DateTime.UtcNow,out lost);
                bool keep=sample!=null&&Object.ReferenceEquals(sample,now)&&dialog.RetainTiming(()=>now,DateTime.UtcNow);
                bool replaced=sample!=null&&now!=null&&!Object.ReferenceEquals(sample,now);
                return ReportFor(item,keep?sample:null,!replaced&&(expired||lost),observed,replaced,
                    item.Key==null?(bool?)null:Playing(item.Key,item.Build));
            });
            dialog.WatchTiming(()=>ReviewCurrent(tile,item)?FreshOutput(item):null);
            if(dialog.ShowDialog(this)!=Forms.DialogResult.OK)return;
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
            text.Text=sample!=null?"Timing  ·  "+sample.End.ToLocalTime().ToString("HH:mm:ss")+"  ›":
                expired?"No fresh timing  ›":
                item.Held?"Refresh setup  ›":item.Suggestion!=null?item.Suggestion.Action+"  ›":
                item.Queue!=""?"Watch details  ›":trace!=null?trace.Observation()+"  ›":item.Configured?"Output unknown  ›":
                item.Game.ManualStatus!=""?"Saved choice  ›":"Setup details  ›";
            text.Foreground=sample!=null?(sample.Paired?Green:Amber):item.Review||item.Held?Amber:item.Suggestion!=null?Purple:Muted;
            string help=sample!=null?"Encore timing at "+sample.End.ToLocalTime().ToString("T")+". "+sample.WindowSummary+" Generated FPS and display output remain unknown.":
                expired?"Output unknown. Open this check to review the latest timing.":
                item.Suggestion!=null?item.Suggestion.Help:item.Queue!=""?item.QueueHelp:
                trace!=null?"Last Play at "+trace.Started.ToLocalTime().ToString("T")+". Generated FPS unknown.":item.Detail;
            link.ToolTip=help;
            AutomationProperties.SetHelpText(link,help);
            AutomationProperties.SetItemStatus(link,item.Configured&&sample==null?"Verify output  ·  "+text.Text:text.Text);
        };
    }
}
