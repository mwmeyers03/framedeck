using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

// Runs belong to a local display history. This view never runs scans,
// launches a game or feeds a recommendation into automatic settings.
partial class Deck {
    readonly PerformanceJournal journal=new PerformanceJournal();
    bool resultsLocked,resultsOpen,portableFirst;
    DateTime saveResultsAfter;
    string resultGame;
    int resultOffset;
    const int ResultPageSize=6;
    void LoadResults(bool allowSaved=true){
        try{journal.Load(Home,allowSaved);}
        catch(Exception ex){
            resultsLocked=true;
            if(Game.DiskFault(ex))HaltMonitoring();
        }
    }
    bool SaveResults(bool enabled,bool closing=false){
        if(resultsLocked)return false;
        try{
            journal.Save(Home,enabled);
            saveResultsAfter=DateTime.UtcNow.AddMinutes(3);
            return true;
        }catch(Exception ex){
            resultsLocked=true;
            if(!closing){
                if(Game.DiskFault(ex))HaltMonitoring();
                else Notify("Couldn’t save performance history. Check performance-v1.txt in the local FrameDeck folder.");
            }
            return false;
        }
    }
    void OpenResults(string key,bool showPortableFirst=false){
        if(busy||diskStopped||checkingLaunch)return;
        if(page!=PlayPage)Navigate(PlayPage);
        portableFirst=showPortableFirst&&key==null&&HasTrayRecap();
        resultGame=key;resultOffset=0;resultsOpen=true;
        PlayHome();Get<ScrollViewer>("globalPage").ScrollToTop();
    }
    void CloseResults(){
        resultsOpen=false;resultGame=null;
        Navigate(PlayPage);
    }
    void ChangeRetention(){
        if(!shelf.Remember||resultsLocked||diskStopped||busy)return;
        bool keep=!journal.Persistent;
        if(!Ask(keep?
            "Save up to 64 Encore and Longshot launches on this PC? The file contains hashed identifiers, times and performance numbers. No game names, paths or raw logs are saved. The Lichii sample always stays in memory.":
            "Erase saved and in-memory performance summaries? Future summaries will stay in memory until FrameDeck exits. Pinned and recent games stay in place.",
            keep?"Keep performance history":"Stop saving performance history"))return;
        playGeneration++;
        if(!keep)ForgetPortableReadings(DateTime.UtcNow);
        SaveResults(keep);
        if(!diskStopped)PlayHome();
    }
    // The last foreground observation explains why a detected game may
    // still have no saved run. Never add a placeholder row to the journal.
    sealed class CollectionStatus {
        internal readonly string Stage,Detail;
        internal readonly bool Ready,Paused;
        CollectionStatus(string stage,string detail,bool ready=false,bool paused=false){
            Stage=stage;Detail=detail;Ready=ready;Paused=paused;
        }
        internal static CollectionStatus Describe(PlaySession session,PerformanceJournal history){
            var run=history.ForLaunch(session);
            if(session.IsLongshot&&(session.CounterUnavailable||!Hardware.Current.Legacy))
                return new CollectionStatus("Launcher session",Longshot.CounterHelp);
            if(session.ChangedProfile||run!=null&&run.Mixed){
                var issue=session.CounterNotice??session.ReadingNote;
                return new CollectionStatus("Comparison paused",String.IsNullOrEmpty(issue)?
                    "Graphics or display settings changed. Keep one setup through the next launch to compare.":
                    issue+" This launch has mixed settings.",false,true);
            }
            if(session.IsLongshot&&!String.IsNullOrEmpty(session.CounterNotice))
                return new CollectionStatus("Longshot frame generation",session.CounterNotice,false,true);
            if(!String.IsNullOrEmpty(session.ReadingNote))
                return new CollectionStatus("Waiting for timings",session.ReadingNote);
            if(run!=null){
                var quality=run.Quality(DateTime.UtcNow);
                if(quality==SessionQuality.Conflict||quality==SessionQuality.Invalid)
                    return new CollectionStatus(quality==SessionQuality.Conflict?"Conflicting counters":"Check sample time",run.Hint(null),false,true);
                if(quality==SessionQuality.Collecting)return new CollectionStatus("Collecting samples",run.Progress+
                    (run.Counter?". Keep playing for fresh counter readings.":". Keep the game focused for separate 30-second windows."));
                var previous=history.Previous(run);
                return new CollectionStatus(previous==null?"Baseline ready":"Comparison ready",
                    previous==null?history.ComparisonHint(run,null):"Matched the launch from "+previous.Started.ToLocalTime().ToString("g")+". See this session for the change in FPS.",true);
            }
            if(session.IsLongshot)return new CollectionStatus("Checking Longshot",session.Headline==null?
                "Waiting for the renderer to report fresh DLSS counters. Keep the game in focus.":
                "A counter is visible. Saving a comparison needs a matched renderer, display and graphics profile.");
            if(session.ObservedProfile!=null&&session.ProfileSince!=default(DateTime))
                return new CollectionStatus("Checking consistency","FrameDeck needs 30 seconds of matching graphics settings before counting the first window.");
            if(session.Headline!=null)
                return new CollectionStatus("Reading only","The FPS reading is available. History still needs a verified build, display and graphics profile.");
            return new CollectionStatus("Collecting timings","Keep the game in focus for about 40 seconds. FrameDeck checks automatically.");
        }
    }
    Action CollectionPanel(Dictionary<string,Game> titles){
        var content=Stack();
        var panel=Put(globalBody,Box(content,14,Surface,12));
        panel.Margin=new Thickness(0,0,0,12);
        var title=OneLine("",15,White,true);
        var seen=Txt("",12,Muted);
        Put(content,Pair(title,seen));Gap(content,6);
        var detail=Put(content,Txt("",13,White));
        PlaySession prior=null;
        Hardware priorGpu=null;
        int revision=-1;
        return delegate{
            var active=shelf.Remember&&inventoryLoaded?timeline.LatestActive(resultGame):null;
            Game game=null;
            if(active==null||!active.IsLongshot&&(!titles.TryGetValue(active.Key,out game)||!games.Contains(game)||!UsableEncore(game))||
                !timeline.Probe(games,steamWatch).Current(active)){
                if(prior!=null){
                    title.Text=seen.Text=detail.Text="";title.ToolTip=detail.ToolTip=null;
                    AutomationProperties.SetName(panel,"");prior=null;
                }
                ShowPart(panel,false);return;
            }
            if(prior==active&&revision==journal.Revision&&priorGpu==Hardware.Current)return;
            prior=active;revision=journal.Revision;priorGpu=Hardware.Current;
            var status=CollectionStatus.Describe(active,journal);
            title.Text=status.Stage+"   ·   "+(game==null?"Longshot":game.Name);title.ToolTip=title.Text;
            title.Foreground=status.Paused?Amber:status.Ready?Green:Purple;
            seen.Text="Last seen "+active.Seen.ToLocalTime().ToString("T");
            detail.Text=status.Detail;detail.ToolTip=detail.Text;
            AutomationProperties.SetName(panel,title.Text+". "+seen.Text+". "+detail.Text);
            ShowPart(panel,true);
        };
    }
    // Portable readings have no reliable game identity. Keep them separate
    // from comparisons and never create a journal row or a title link.
    Func<bool> PortableSessionPanel(){
        if(resultGame!=null)return ()=>false;
        var slot=Put(globalBody,Stack());
        TextBlock detail=null;
        return delegate{
            string sample=shelf.Remember?measuredFour.Recap:null;
            if(sample==null){
                if(detail!=null){slot.Children.Clear();detail=null;}
                return false;
            }
            if(detail==null){
                var body=Stack();
                var card=Put(slot,Box(body,16));Gap(slot,12);
                Func<bool> current=()=>resultsOpen&&page==PlayPage&&resultGame==null&&slot.Parent==globalBody&&
                    card.Parent==slot&&!busy&&!diskStopped&&!checkingLaunch&&shelf.Remember&&detail!=null;
                var buttons=Stack(true);
                Put(buttons,Btn("Renderer report",null,()=>{if(current())ShowReport(RendererMonitor.Portable);},
                    false,true,"Open the Lichii 4× report in Launchers"));
                Put(buttons,Btn("Clear sample",null,()=>{
                    if(!current())return;
                    ForgetPortableReadings(DateTime.UtcNow);
                    refreshHome();
                },false,true,"Forget the Lichii sample and live chart. Other sessions stay in place."));
                Put(body,Pair(Txt("Lichii 4×   ·   Memory only",16,White,true),buttons));
                Gap(body,6);
                detail=Put(body,Txt("",14,White));
                Gap(body,7);
                Put(body,Txt("Renderer counters can include menus. This sample stays separate from game comparisons and cannot confirm display output.",13,Muted));
            }
            if(detail.Text!=sample){detail.Text=sample;detail.ToolTip=sample;}
            return true;
        };
    }
    // History is keyed by installation, never by title. Recheck every record,
    // including hidden or incomplete entries, before opening the current setup.
    static bool CanOpenSessionSetup(System.Collections.Generic.IEnumerable<Game> inventory,
        Game shown,string key,string build){
        if(shown==null||String.IsNullOrEmpty(key)||String.IsNullOrEmpty(build)||shown.Install==null||
            shown.Install.Key!=build||shown.Deferred||shown.Incomplete||shown.Ambiguous||
            shown.Info==null||shown.Info.DuplicateRecord||shown.RecompListing||PlayShelf.Key(shown)!=key)return false;
        bool found=false;
        foreach(var candidate in inventory){
            if(PlayShelf.Key(candidate)!=key)continue;
            if(found||!Object.ReferenceEquals(shown,candidate))return false;
            found=true;
        }
        return found;
    }
    void DrawResults(){
        var scroller=Get<ScrollViewer>("globalPage");
        var bar=Stack(true);
        var back=Put(bar,Btn("Play","\uE72B",CloseResults,false,true));
        back.Foreground=Purple;back.Padding=new Thickness(0,5,16,5);
        Put(bar,Txt("Sessions",25,White,true));
        var actions=Stack(true);
        var save=Put(actions,Btn(resultsLocked?"File unavailable":journal.Persistent?"Saving locally":"Keep across restarts",
            journal.Persistent?"\uE73E":"\uE74E",ChangeRetention,false,false,
            journal.Persistent?"Stop saving and erase performance history":"Save numeric session summaries on this PC"));
        save.IsEnabled=shelf.Remember&&!resultsLocked;
        var compare=Put(actions,Btn("Compare CSV","\uE9D9",()=>AnalyzeFrames(null)));
        compare.Margin=new Thickness(10,0,0,0);
        Put(globalBody,Pair(bar,actions));Gap(globalBody,7);
        string privacy=resultsLocked?"Saving paused. Check performance-v1.txt in the local FrameDeck folder before restarting.":
            !shelf.Remember?"Remembering games is off. Enable it from the Play menu to collect samples.":
            journal.Persistent?"Up to 64 summaries are kept on this PC. Choose Saving locally to erase them.":
            "Summaries stay in memory until you close FrameDeck.";
        var retention=Put(globalBody,Txt(privacy,13,Muted));Gap(globalBody,15);
        // A tray jump should reveal the sample even above six journal rows
        // and a saved CSV set. Normal history opens with its usual ordering.
        var updatePortable=portableFirst?PortableSessionPanel():null;
        CaptureSummary();
        var titles=games.Where(g=>inventoryLoaded&&SetupResult.Include(g)).Select(g=>new{Id=PlayShelf.Key(g),Game=g})
            .Where(x=>x.Id!=null).GroupBy(x=>x.Id).Where(x=>x.Count()==1)
            .ToDictionary(x=>x.Key,x=>x.First().Game);
        Func<string,string> name=id=>id==PlayShelf.LongshotKey?"Longshot":titles.ContainsKey(id)?titles[id].Name:"Game outside this library";
        var updateCollection=CollectionPanel(titles);
        var filter=Stack(true);
        var all=Put(filter,Btn("All games",null,()=>OpenResults(null)));
        all.Padding=new Thickness(11,4,11,4);all.MinHeight=30;
        var heading=Put(filter,OneLine("",14,Purple,true));heading.Margin=new Thickness(12,0,0,0);heading.MaxWidth=485;
        Game selected=null;
        string selectedKey=resultGame;
        if(selectedKey!=null)titles.TryGetValue(selectedKey,out selected);
        string selectedBuild=selected==null||selected.Install==null?null:selected.Install.Key;
        if(selectedKey!=null&&selectedKey!=PlayShelf.LongshotKey){
            heading.MaxWidth=300;
            var setup=Put(filter,Btn("Game setup",null,delegate{
                if(busy||checkingLaunch||diskStopped||page!=PlayPage||!resultsOpen||!inventoryLoaded||
                    resultGame!=selectedKey||!globalBody.IsAncestorOf(filter))return;
                if(!CanOpenSessionSetup(games,selected,selectedKey,selectedBuild)){
                    Notify("The install changed. Refresh the library before opening setup.");return;
                }
                ShowGame(selected,SetupTab);
            },false,true));
            setup.Margin=new Thickness(10,0,0,0);
            setup.IsEnabled=CanOpenSessionSetup(games,selected,selectedKey,selectedBuild);
            setup.ToolTip=setup.IsEnabled?"Open the current install. Older sessions can use different settings.":
                "No unique current install. Refresh the library and check the installation folder.";
            ToolTipService.SetShowOnDisabled(setup,true);
            AutomationProperties.SetHelpText(setup,(string)setup.ToolTip);
        }
        var state=Stack(true);
        var counter=Put(state,Txt("",13,Muted));
        var newer=Put(state,Btn("New sessions",null,()=>{resultOffset=0;PlayHome();scroller.ScrollToTop();}));
        newer.Padding=new Thickness(11,4,11,4);newer.MinHeight=30;
        ShowPart(newer,false);Put(globalBody,Pair(filter,state));Gap(globalBody,11);
        var rows=Put(globalBody,Stack());
        var pager=Stack(true);pager.HorizontalAlignment=HorizontalAlignment.Right;
        var prev=Put(pager,Btn("Previous",null,()=>{resultOffset-=ResultPageSize;PlayHome();scroller.ScrollToTop();}));
        var next=Put(pager,Btn("Next",null,()=>{resultOffset+=ResultPageSize;PlayHome();scroller.ScrollToTop();}));
        next.Margin=new Thickness(8,0,0,0);Put(globalBody,pager);Gap(globalBody,10);
        if(updatePortable==null)updatePortable=PortableSessionPanel();
        bool hadPortable=false;
        var help=Stack();
        Put(help,Txt("How comparisons work",15,White,true));Gap(help,6);
        Put(help,Txt("Encore uses focused 30-second windows. Output is the mean of window medians, base is rendered FPS and P99 is the mean of the windows’ 99th-percentile frame times. Longshot uses separate MFG counter readings. The bars show average output relative to display refresh.",13,Muted));
        Gap(help,7);
        Put(help,Txt("Session rates and comparisons require at least three separate samples spanning a minute in each launch. FrameDeck matches the game, reported build, adapter, driver, display, multiplier and observed profile. Different scenes can still change results. These software readings cannot confirm delivery at the panel.",13,Muted));
        Put(globalBody,Box(help,16));
        int revision=-1;
        DateTime checkedAt=DateTime.MinValue;
        var cards=new List<Action>();
        var visible=new List<PerformanceRun>();
        refreshHome=delegate{
            if(!resultsOpen||page!=PlayPage||diskStopped||busy)return;
            if(resultsLocked&&save.IsEnabled){
                save.IsEnabled=false;
                retention.Text="Saving paused. Check performance-v1.txt in the local FrameDeck folder before restarting.";
            }
            updateCollection();
            bool portable=updatePortable();
            if(visible.Count==0&&portable!=hadPortable){
                ShowPart(rows,!portable);
                counter.Text=portable?"Renderer sample only":"No samples";
            }
            hadPortable=portable;
            var now=DateTime.UtcNow;
            if(revision==journal.Revision){
                // Clock correction can hide or release a row without a file change.
                bool changed=false;
                foreach(var row in visible)if((row.Last>checkedAt)!=(row.Last>now)){changed=true;break;}
                checkedAt=now;
                if(!changed)return;
            }
            checkedAt=now;
            var launches=journal.Runs.Where(r=>resultGame==null||r.GameKey==resultGame).ToList();
            resultOffset=Math.Max(0,Math.Min(resultOffset,(launches.Count-1)/ResultPageSize*ResultPageSize));
            var shown=launches.Skip(resultOffset).Take(ResultPageSize).ToList();
            bool same=revision>=0&&visible.SequenceEqual(shown);
            if(!same&&visible.Count>0&&(rows.IsMouseOver||rows.IsKeyboardFocusWithin||newer.IsKeyboardFocusWithin)){
                ShowPart(counter,false);ShowPart(newer,true);return;
            }
            revision=journal.Revision;
            ShowPart(newer,false);ShowPart(counter,true);
            heading.Text=resultGame!=null?name(resultGame):"Latest first";heading.ToolTip=heading.Text;
            all.IsEnabled=resultGame!=null;
            ShowPart(rows,shown.Count!=0||!portable);
            counter.Text=launches.Count==0?(portable?"Renderer sample only":"No samples"):
                (resultOffset+1)+"–"+(resultOffset+shown.Count)+" of "+launches.Count+" launches";
            if(!same){
                visible=shown;
                rows.Children.Clear();cards.Clear();
                foreach(var run in shown){
                    cards.Add(ResultCard(rows,run,name(run.GameKey)));
                    Gap(rows,12);
                }
            }
            foreach(var update in cards)update();
            if(!same&&shown.Count==0){
                var empty=Stack();
                Put(empty,Heading("Waiting for performance samples","\uE9D9"));Gap(empty,10);
                Put(empty,Txt(!shelf.Remember?"Return to Play and choose Remember recent games in the menu to allow collection.":
                    !Hardware.Current.Legacy?"Automatic history requires a recognized RTX 30 series adapter. Compare CSV works independently of GPU model.":
                    "Play a supported Encore game or Longshot with Game watch enabled, or start it from Play. For Lichii 4× keep FrameDeck running to see the latest continuous sample here under All games.",14,White));
                Gap(empty,8);
                Put(empty,Txt("A saved profile or an open Lossless Scaling window cannot supply measured FPS. For other games, use Compare CSV with a timing capture.",13,Muted));
                Put(rows,Box(empty,22));Gap(rows);
            }
            ShowPart(pager,launches.Count>ResultPageSize);
            prev.IsEnabled=resultOffset>0;next.IsEnabled=resultOffset+ResultPageSize<launches.Count;
        };
        refreshHome();
    }
    Action ResultCard(Panel rows,PerformanceRun run,string title){
        var slot=Stack();Put(rows,Box(slot,16,Surface,13));
        var titleButton=Btn("",null,delegate {
            if(!resultsOpen||page!=PlayPage||busy||diskStopped||checkingLaunch||!globalBody.IsAncestorOf(slot)||
                (resultGame!=null&&resultGame!=run.GameKey)||!journal.Runs.Contains(run))return;
            OpenResults(run.GameKey);
        },false,true);
        titleButton.HorizontalAlignment=HorizontalAlignment.Left;
        titleButton.Padding=new Thickness(0);titleButton.MinHeight=24;
        var label=OneLine(title,17,White,true);label.MaxWidth=300;titleButton.Content=label;
        titleButton.ToolTip="Show sessions for this game";
        AutomationProperties.SetName(titleButton,"Sessions for "+title);
        var when=Txt("",12,Muted);
        var headerTools=Stack(true);when.VerticalAlignment=VerticalAlignment.Center;
        Put(headerTools,when);
        var export=Put(headerTools,Btn("Export…",null,delegate{
            if(!resultsOpen||page!=PlayPage||busy||diskStopped||!globalBody.IsAncestorOf(slot)||
                !journal.Runs.Contains(run)||(resultGame!=null&&resultGame!=run.GameKey)){
                Notify("Session changed. Reopen Sessions before exporting.");return;
            }
            using(var preview=new ReportPreview(new CheckReport(run,DateTime.UtcNow)))preview.ShowDialog(this);
        },false,true));
        export.Margin=new Thickness(10,0,0,0);
        export.ToolTip="Preview a local summary without titles, dates, paths or identifiers.";
        AutomationProperties.SetName(export,"Preview a redacted report for this session");
        Put(slot,Pair(titleButton,headerTools));Gap(slot,9);
        var body=Put(slot,Stack());
        int count=0;bool mixed=false;
        PerformanceRun last=null;string lastHint=null;
        return delegate{
            var previous=journal.Previous(run);
            string hint=journal.ComparisonHint(run,previous);
            if(count==run.Count&&mixed==run.Mixed&&previous==last&&hint==lastHint)return;
            count=run.Count;mixed=run.Mixed;last=previous;lastHint=hint;
            when.Text=run.Started.ToLocalTime().ToString("g")+"    ·    "+run.Coverage;
            body.Children.Clear();ResultNumbers(body,run,previous,hint);
        };
    }
    void ResultNumbers(Panel slot,PerformanceRun run,PerformanceRun previous,string hint){
        var quality=run.Quality(DateTime.UtcNow);
        if(quality!=SessionQuality.Ready){
            Put(slot,Txt(run.Hint(null),14,quality==SessionQuality.Collecting?Muted:Amber,true));
            return;
        }
        var metrics=Put(slot,new System.Windows.Controls.Primitives.UniformGrid{Columns=5});
        AddResultMetric(metrics,run.Output.ToString("F1")+" FPS",run.Counter?"Renderer mean":"Presentation¹",Purple);
        AddResultMetric(metrics,run.Base.ToString("F1")+" FPS","Game mean",White);
        AddResultMetric(metrics,run.Factor+"×",run.Counter?"MFG":"Encore",White);
        if(run.Counter)AddResultMetric(metrics,run.Target+" Hz","Refresh goal",White);
        else AddResultMetric(metrics,run.Tail.ToString("F1")+" ms","Mean P99",White);
        AddResultMetric(metrics,run.Hit.ToString("F0")+"%",(run.Counter?"Readings at ":"Mean hit rate at ")+run.Target+" FPS",White);
        Gap(slot,10);
        var bars=Put(slot,Columns(Math.Min(1,run.Output/run.Target),Math.Max(0,1-run.Output/run.Target)));
        bars.Background=LineColor;
        Put(bars,new Border{Height=4,Background=run.Output>=run.Target?Green:Purple});
        Gap(slot,9);
        Put(slot,Txt(run.Source.Limits,12,Muted));
        Gap(slot,6);
        string reference=previous==null?"":"Compared with "+previous.Started.ToLocalTime().ToString("g")+"    ·    ";
        Put(slot,Txt(reference+hint,13,run.Mixed?Amber:Muted));
        var pressure=run.PressureHint();
        if(pressure!=""){Gap(slot,6);Put(slot,Txt(pressure,13,White));}
    }
    static void AddResultMetric(Panel panel,string value,string caption,Brush color){
        var cell=Put(panel,Stack());
        Put(cell,OneLine(value,17,color,true));Gap(cell,2);
        Put(cell,OneLine(caption,12,Muted));
    }
}
