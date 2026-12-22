using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

sealed class SessionCompareDialog:FlowDialog {
    readonly Func<bool> attached;
    readonly SessionComparison[] pairs;
    readonly string[] dates;
    readonly string selected;
    readonly Button older,newer,preview;
    readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer {Interval=750};
    int index;
    bool expired;
    ReportPreview openReport;
    static string When(PerformanceRun r){
        return r.Started.ToLocalTime().ToString("g");
    }
    internal SessionCompareDialog(string title,PerformanceJournal journal,PerformanceRun run,Func<bool> valid)
        :base("Compare runs",title,740,650){
        attached=valid;
        selected=When(run);
        var matches=journal.Baselines(run);
        pairs=matches.Select(x=>journal.CompareRuns(run,x)).ToArray();
        dates=matches.Select(When).ToArray();
        older=ActionButton(Footer,"Older",()=>MoveBaseline(1));
        newer=ActionButton(Footer,"Newer",()=>MoveBaseline(-1));
        AutomationProperties.SetName(older,"Choose older baseline");
        AutomationProperties.SetName(newer,"Choose newer baseline");
        preview=ActionButton(Footer,"Export…",Preview);
        AutomationProperties.SetName(preview,"Preview redacted comparison");
        ActionButton(Footer,"Done",Close,true);
        timer.Tick+=delegate{Recheck();};
        Shown+=delegate{if(Recheck())timer.Start();};
        Disposed+=delegate{timer.Dispose();};
        Draw();
    }
    void Preview(){
        if(!Recheck())return;
        var pair=pairs[index];
        using(var report=new ReportPreview(new CheckReport(pair),()=>!expired&&attached()&&pair.Current)){
            openReport=report;
            try{report.ShowDialog(this);}finally{openReport=null;}
        }
        Recheck();
    }
    internal bool Recheck(){
        if(expired)return false;
        if(attached()&&index<pairs.Length&&pairs[index]!=null&&pairs[index].Current)return true;
        expired=true;timer.Stop();
        older.IsEnabled=newer.IsEnabled=preview.IsEnabled=false;
        Body.Children.Clear();
        Add(Card("Sessions changed"),TextLine("Close this view and choose Compare runs again for the latest samples."));
        if(openReport!=null&&openReport.Visible)openReport.Close();
        return false;
    }
    void MoveBaseline(int step){
        if(!Recheck()||index+step<0||index+step>=pairs.Length)return;
        index+=step;Draw();Viewport.ScrollToTop();
    }
    static void Row(Grid grid,params string[] cells){
        int row=grid.RowDefinitions.Count;
        grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        for(int c=0;c<cells.Length;c++){
            var cell=Add(grid,TextLine(cells[c],row==0?13:14,row==0?Muted:c==3?Violet:Bright,row==0||c==3));
            cell.Margin=new Thickness(0,5,5,5);
            if(c>0)cell.TextAlignment=TextAlignment.Right;
            Grid.SetColumn(cell,c);Grid.SetRow(cell,row);
        }
    }
    void Draw(){
        if(!Recheck())return;
        var pair=pairs[index];
        older.IsEnabled=index+1<pairs.Length;newer.IsEnabled=index>0;
        Body.Children.Clear();
        var card=Card("Baseline "+(index+1)+" of "+pairs.Length+"   ·   "+pair.Context);
        Add(card,TextLine("Baseline    "+dates[index]+"    ·    "+pair.Baseline,14,Muted));
        Add(card,TextLine("Selected    "+selected+"    ·    "+pair.Selected,14,Bright));
        Space(card);
        var table=Add(card,new Grid());
        foreach(double weight in new[]{1.2,1,1,1})
            table.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(weight,GridUnitType.Star)});
        Row(table,"Metric","Baseline","Selected","Change");
        foreach(var m in pair.Metrics)Row(table,m.Name,m.Before,m.After,m.Delta);
        Space(card);
        Add(card,TextLine(pair.Next,14,Violet,true));
        var limits=Card("Reading these samples");
        Add(limits,TextLine(pair.Limits,13,Muted));
    }
}

// Runs belong to a local display history. This view never runs scans,
// launches a game or feeds a recommendation into automatic settings.
partial class Deck {
    readonly PerformanceJournal journal=new PerformanceJournal();
    bool resultsLocked,resultsOpen,portableFirst;
    DateTime saveResultsAfter;
    string resultGame;
    // A redraw, resize or results page turn is not a new selection.
    enum HistoryView { All,Comparable,Short,Excluded,Unlinked }
    HistoryView historyView;
    string historyQuery="";
    TextBox historySearch;
    Action resetHistory;
    sealed class HistoryPosition {
        internal string Query;
        internal HistoryView Filter;
        internal int Offset;
    }
    HistoryPosition historyReturn;
    // Temporary navigation only. The journal remains the sole owner of saved readings.
    sealed class HistoryVisit {
        internal Game Game;
        internal SessionTarget Target;
        internal HistoryPosition Position,Parent;
        internal string FilterKey;
        internal WeakReference Anchor;
        internal Button Back;
        internal bool Current(Deck deck){
            if(deck.page!=0||deck.Selected!=Game||deck.profile!=Game||!deck.inventoryLoaded||
                deck.shelf==null||!deck.shelf.Remember||Target.Issue(deck.games,Game)!=null)return false;
            if(Anchor==null)return deck.journal.HasSessions(Target.Key);
            var run=Anchor.Target as PerformanceRun;
            return deck.journal.Contains(run)&&run.GameKey==Target.Key;
        }
    }
    // A season or sequel number must not match an unrelated entry's timestamp.
    static Terms HistoryTerms(string query,out string date){
        var terms=new Terms(query);
        date=null;
        List<string> words=null;
        for(int i=0;i<terms.Raw.Length;i++){
            string token=terms.Raw[i];
            if((token.Length==10||token.Length==7)&&token[4]=='-'&&
                System.Text.RegularExpressions.Regex.IsMatch(token,@"^[0-9]{4}-[0-9]{2}(-[0-9]{2})?$")){
                if(words==null)words=terms.Raw.Take(i).ToList();
                if(date==null||token.StartsWith(date,StringComparison.Ordinal))date=token;
                else if(!date.StartsWith(token,StringComparison.Ordinal))date="invalid";
            }else if(words!=null)words.Add(token);
        }
        return words==null?terms:new Terms(String.Join(" ",words));
    }
    HistoryVisit historyVisit;
    // This request exists only during the synchronous first render of a return trip.
    sealed class HistoryLanding {
        internal PerformanceRun Run;
        internal Button Title;
    }
    HistoryLanding historyLanding;
    void EndHistoryVisit(){
        var visit=historyVisit;historyVisit=null;
        if(visit!=null&&visit.Back!=null){
            var host=visit.Back.Parent as Panel;
            if(host!=null)host.Children.Remove(visit.Back);
            visit.Back=null;
        }
    }
    void VisitSessionSetup(Game game,int tab,SessionTarget target,PerformanceRun run=null){
        var visit=new HistoryVisit{Game=game,Target=target,FilterKey=resultGame,Parent=historyReturn,
            Anchor=run==null?null:new WeakReference(run),
            Position=new HistoryPosition{Query=historyQuery,Filter=historyView,Offset=resultOffset}};
        ShowGame(game,tab);
        if(section!=tab||!visit.Current(this))return;
        historyVisit=visit;
        AttachHistoryReturn();
        if(activeGameLink!=null)activeGameLink.Focus();
    }
    void AttachHistoryReturn(){
        var visit=historyVisit;
        if(visit==null||heroSlot==null||visit.Game!=Selected||profile!=Selected)return;
        var host=activeGameLink==null?null:activeGameLink.Parent as Panel;
        Button back=null;
        string label=visit.Anchor==null?"Back to sessions":"Return to run";
        back=Btn(label,"\uE72B",delegate{
            if(historyVisit!=visit||visit.Back!=back||heroSlot==null||!heroSlot.IsAncestorOf(back)||
                page!=0||busy||checkingLaunch||diskStopped)return;
            if(!visit.Current(this)){
                Notify("This installation or session changed. Open Sessions from Play to review current matches.");
                EndHistoryVisit();
                return;
            }
            OpenResults(visit.FilterKey,resume:visit);
        },false,true);
        visit.Back=back;
        if(host==null)heroSlot.Children.Insert(0,back);
        else host.Children.Add(back);
        back.MinHeight=34;back.Margin=new Thickness(4,4,4,4);
        back.Padding=new Thickness(11,4,11,4);
        back.HorizontalAlignment=HorizontalAlignment.Left;
        back.Foreground=Purple;
        back.ToolTip="Restore your session search and filters. Readings will be checked again.";
        AutomationProperties.SetName(back,label);
        AutomationProperties.SetHelpText(back,(string)back.ToolTip);
    }
    bool FocusSessionSearch(){
        if(page!=PlayPage||!resultsOpen||historySearch==null||!globalBody.IsAncestorOf(historySearch))return false;
        historySearch.Focus();historySearch.SelectAll();historySearch.BringIntoView();
        return true;
    }
    bool ClearHistoryFilter(){
        if(historySearch==null||resetHistory==null||!resultsOpen||page!=PlayPage||
            !globalBody.IsAncestorOf(historySearch)||busy||checkingLaunch||diskStopped)return false;
        if(historySearch.Text.Length>0){historySearch.Clear();historySearch.Focus();return true;}
        if(historyView==HistoryView.All)return false;
        resetHistory();
        return true;
    }
    bool MatchesHistory(PerformanceRun row,DateTime now,bool linked){
        switch(historyView){
        case HistoryView.Comparable:return journal.Previous(row)!=null;
        case HistoryView.Short:return row.Quality(now)==SessionQuality.Collecting;
        case HistoryView.Excluded:
            var quality=row.Quality(now);
            return quality!=SessionQuality.Collecting&&quality!=SessionQuality.Ready;
        case HistoryView.Unlinked:return !linked;
        default:return true;
        }
    }
    readonly Dictionary<string,SessionTarget> reviewTargets=new Dictionary<string,SessionTarget>();
    SessionTarget ReviewTarget(string key,Game game){
        if(!resultsOpen||key==null||game==null)return new SessionTarget(game);
        SessionTarget saved;
        if(!reviewTargets.TryGetValue(key,out saved))reviewTargets[key]=saved=new SessionTarget(game);
        return saved;
    }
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
        if(resultsLocked||shelfLocked||shelf==null||enabled&&!shelf.Remember)return false;
        System.IO.FileStream preference;
        try {preference=shelf.Guard(Home,shelf.Remember);}
        catch(Exception ex){HoldShelf(ex,closing);return false;}
        try {
            using(preference)journal.Save(Home,enabled);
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
    void OpenResults(string key,bool showPortableFirst=false,bool followHistory=false,HistoryVisit resume=null){
        if(busy||diskStopped||checkingLaunch)return;
        EndVisit();
        if(page!=PlayPage)NavigateCore(PlayPage,true);
        portableFirst=showPortableFirst&&key==null&&HasTrayRecap();
        reviewTargets.Clear();
        var prior=followHistory&&key==null?historyReturn:null;
        if(!followHistory||key==null)historyReturn=null;
        else if(resultGame==null)
            historyReturn=new HistoryPosition{Query=historyQuery,Filter=historyView,Offset=resultOffset};
        historyView=prior==null?HistoryView.All:prior.Filter;
        historyQuery=prior==null?"":prior.Query;
        resultGame=key;resultOffset=prior==null?0:prior.Offset;resultsOpen=true;
        if(resume!=null){
            historyReturn=resume.Parent;
            historyView=resume.Position.Filter;
            historyQuery=resume.Position.Query;
            resultOffset=resume.Position.Offset;
            if(resume.Anchor!=null)historyLanding=new HistoryLanding{Run=resume.Anchor.Target as PerformanceRun};
        }
        try{
            PlayHome();
            Get<ScrollViewer>("globalPage").ScrollToTop();
            if(resume==null)return;
            if(historyLanding!=null&&historyLanding.Title!=null){
                var title=historyLanding.Title;
                title.Focus();title.BringIntoView();
            }else{
                if(historyLanding!=null)Notify("This launch no longer matches your filters. Showing current sessions.");
                if(historySearch!=null)historySearch.Focus();
            }
        }finally{historyLanding=null;}
    }
    void CloseResults(){
        historySearch=null;resetHistory=null;historyQuery="";historyView=HistoryView.All;
        resultsOpen=false;resultGame=null;
        Navigate(PlayPage);
    }
    bool ReviewHistoryFile(Func<bool> attached,Func<string,bool> approve){
        if(!attached()||shelfLocked||shelf==null||shelf.Remember&&!resultsLocked)return false;
        var target=journal;var preferences=shelf;
        int version=preferences.Revision,changes=PlayShelf.Changes;
        bool locked=resultsLocked,remembering=preferences.Remember;
        Func<bool> current=()=>attached()&&!shelfLocked&&shelf==preferences&&preferences.Revision==version&&
            preferences.Remember==remembering&&journal==target&&resultsLocked==locked&&PlayShelf.Changes==changes;
        try{
            if(locked&&preferences.HasSnapshot){
                PerformanceJournal.Reload reload;
                using(preferences.Guard(Home,remembering))reload=target.ReviewReload(Home,remembering);
                if(reload!=null){
                    if(timeline.HasActive){ Notify("Wait for the current session to finish before replacing history.");return false; }
                    if(!approve(reload.Description))return false;
                    if(!current()||timeline.HasActive)return false;
                    using(preferences.Guard(Home,remembering))reload.Confirm();
                    playGeneration++;resultsLocked=false;
                    saveResultsAfter=DateTime.UtcNow.AddMinutes(3);
                    return true;
                }
            }
            var review=target.ReviewCleanup(Home,preferences.Remember);
            if(review==null){
                Notify(locked?"History is still paused. Check the local file and reopen FrameDeck.":"No saved session summaries to erase.");
                return false;
            }
            if(!approve(review.Description))return false;
            if(!current())return false;
            review.Confirm();
            resultsLocked=false;
            playGeneration++;
            return true;
        }catch(Exception ex){
            if(Game.DiskFault(ex))HaltMonitoring();
            else Notify("History review paused. Reopen Sessions and check that performance-v1.txt is available and unchanged.");
            return false;
        }
    }
    bool ReviewRetention(Func<bool> attached,Func<string,string,bool> approve){
        if(!attached()||shelf==null||!shelf.Remember||shelfLocked||resultsLocked||diskStopped||busy||checkingLaunch)return false;
        bool keep=!journal.Persistent;
        int revision=journal.Revision,version=shelf.Revision;
        var preferences=shelf;
        int count=journal.Runs.Count();
        string detail=keep?
            "Save up to 64 Encore and Longshot launches on this PC? The file contains hashed identifiers, times and performance numbers. No game names, paths or raw logs are saved. The Lichii sample always stays in memory.":
            "Erase saved and in-memory performance summaries? Future summaries will stay in memory until FrameDeck exits. Pinned and recent games stay in place.";
        detail+="\n\n"+count+(count==1?" summary in the current session list.":" summaries in the current session list.");
        if(!approve(detail,keep?"Keep performance history":"Stop saving performance history"))return false;
        if(!attached()||busy||checkingLaunch||diskStopped||shelfLocked||resultsLocked||shelf!=preferences||
            shelf.Revision!=version||!shelf.Remember||journal.Revision!=revision||journal.Persistent==keep){
            if(attached())Notify("Sessions or preferences changed. Review the list before confirming.");
            return false;
        }
        playGeneration++;
        if(!SaveResults(keep))return false;
        if(!keep)ForgetPortableReadings(DateTime.UtcNow);
        return true;
    }
    // The last foreground observation explains why a detected game may
    // still have no saved run. Never add a placeholder row to the journal.
    sealed class CollectionStatus {
        internal readonly string Stage,Detail;
        internal readonly bool Ready,Paused;
        CollectionStatus(string stage,string detail,bool ready=false,bool paused=false){
            Stage=stage;Detail=detail;Ready=ready;Paused=paused;
        }
        internal enum Freshness { Current, Foreground, Clock, OldSample }
        internal static Freshness Check(PlaySession session,PerformanceRun run,DateTime now){
            if(session.Seen>now||run!=null&&run.Last>now)return Freshness.Clock;
            if(!session.Recent(now))return Freshness.Foreground;
            if(run!=null&&now-run.Last>=TimeSpan.FromMinutes(1))return Freshness.OldSample;
            return Freshness.Current;
        }
        internal static CollectionStatus Describe(PlaySession session,PerformanceJournal history){
            var run=history.ForLaunch(session);
            return Describe(session,history,run,Check(session,run,DateTime.UtcNow));
        }
        internal static CollectionStatus Describe(PlaySession session,PerformanceJournal history,PerformanceRun run,Freshness state){
            if(state==Freshness.Clock)return new CollectionStatus("Check sample time",
                "The last check is in the future. Check the clock and wait for a new reading.",false,true);
            if(state==Freshness.Foreground)return new CollectionStatus("Foreground check paused",
                "No recent foreground check. Return to the game to resume observation. Current output is unknown.",false,true);
            if(session.IsLongshot&&(session.CounterUnavailable||!Hardware.Current.Legacy))
                return new CollectionStatus("Launcher session",Longshot.CounterHelp);
            var dispute=run!=null&&run.Dispute!=SourceDispute.None?run.Dispute:session.Dispute;
            if(dispute!=SourceDispute.None)return new CollectionStatus("Comparison paused",run!=null&&run.Dispute!=SourceDispute.None?
                "This launch is excluded from comparisons. Its rates are hidden in Sessions and session reports.":SessionSource.Explain(dispute),false,true);
            if(session.ChangedProfile||run!=null&&run.Mixed){
                var issue=session.CounterNotice??session.ReadingNote;
                return new CollectionStatus("Comparison paused",String.IsNullOrEmpty(issue)?
                    "Setup changed or readings disagreed. Keep one setup through the next launch to compare.":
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
                if(state==Freshness.OldSample)return new CollectionStatus("Waiting for a new sample",
                    "No accepted sample in the last minute. Earlier readings describe this launch only. Current output is unknown.",false,true);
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
        PerformanceRun latest=null;
        var freshness=CollectionStatus.Freshness.Current;
        DateTime checkedAt=DateTime.MinValue;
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
            bool changed=prior!=active||revision!=journal.Revision||priorGpu!=Hardware.Current;
            if(changed)latest=journal.ForLaunch(active);
            var state=CollectionStatus.Check(active,latest,DateTime.UtcNow);
            if(!changed&&freshness==state&&checkedAt==active.Seen)return;
            freshness=state;checkedAt=active.Seen;
            prior=active;revision=journal.Revision;priorGpu=Hardware.Current;
            var status=CollectionStatus.Describe(active,journal,latest,state);
            title.Text=status.Stage+"   ·   "+(game==null?"Longshot":game.Name);title.ToolTip=title.Text;
            title.Foreground=status.Paused?Amber:status.Ready?Green:Purple;
            seen.Text="Last seen "+active.Seen.ToLocalTime().ToString("T")+
                (latest==null?"":"   ·   Sample "+latest.Last.ToLocalTime().ToString("T"));
            seen.ToolTip=latest==null?active.Seen.ToLocalTime().ToString("G"):
                "Last accepted sample "+latest.Last.ToLocalTime().ToString("G");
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
    // A session can survive an update. Its old controls cannot follow a reassigned executable.
    internal sealed class SessionTarget {
        internal readonly string Key,Build;
        readonly string executable,renderer;
        readonly StoreDiscovery registration;
        internal const string Missing="No unique install to review. Check library access and rescan with F5.";
        internal const string Registered="Store registration changed. Check the installation in its launcher and rescan with F5.";
        const string Changed="This installation changed. Rescan with F5 and reopen Sessions.";
        const string Shared="Multiple games claim this executable. Check the game paths in Library and rescan with F5.";
        internal SessionTarget(Game game){
            Key=PlayShelf.Key(game);
            if(Key==null)return;
            Build=game.Install.Key;
            executable=game.Exe;
            renderer=PlaySession.Renderer(game);
            registration=new StoreDiscovery(game.Install);
        }
#if FRAMEDECK_TEST
        internal int Inspections;
#endif
        internal string Issue(System.Collections.Generic.IEnumerable<Game> inventory,Game game){
#if FRAMEDECK_TEST
            Inspections++;
#endif
            if(registration==null||game==null||game.Install==null)return Missing;
            if(game.StoreConflict||StoreDiscovery.Changed(game)||!registration.Matches(game))return Registered;
            if(!String.Equals(executable,game.Exe,StringComparison.OrdinalIgnoreCase)||
                !String.Equals(renderer,PlaySession.Renderer(game),StringComparison.OrdinalIgnoreCase))return Changed;
            return Problem(inventory,game,Key,Build);
        }
        internal static string Problem(System.Collections.Generic.IEnumerable<Game> inventory,Game shown,string key,string build){
            if(shown==null||String.IsNullOrEmpty(key)||String.IsNullOrEmpty(build)||shown.Install==null||
                PlayShelf.Key(shown)!=key||String.IsNullOrWhiteSpace(shown.Install.Build)||shown.Install.Key!=build||
                shown.Deferred||shown.Incomplete||shown.Ambiguous||shown.Info==null||shown.Info.DuplicateRecord||
                shown.RecompListing||shown.BrowseOnly||shown.Desktop)return Missing;
            if(shown.StoreConflict||StoreDiscovery.Changed(shown))return Registered;
            string renderer=PlaySession.Renderer(shown);
            bool found=false;
            foreach(var candidate in inventory){
                if(Object.ReferenceEquals(shown,candidate)){
                    if(found)return Missing;
                    found=true;
                }else if(candidate!=null){
                    if(candidate.AppId==shown.AppId&&String.Equals(candidate.Root,shown.Root,StringComparison.OrdinalIgnoreCase))return Missing;
                    if(PlaySession.ClaimsExecutable(candidate,renderer)||PlaySession.ClaimsExecutable(candidate,shown.Exe))return Shared;
                }
            }
            return found?null:Missing;
        }
    }
    static bool CanOpenSessionSetup(System.Collections.Generic.IEnumerable<Game> inventory,
        Game shown,string key,string build){
        return SessionTarget.Problem(inventory,shown,key,build)==null;
    }
    // A session filter is per installation. Build and object identity guard
    // the navigation request, not the age of the records in that filter.
    sealed class SessionLink {
        internal readonly Game Game;
        internal readonly string Key;
        readonly SessionTarget target;
        internal readonly int Count;
        internal SessionLink(Game g,string key,int count){
            Game=g;Key=key;target=new SessionTarget(g);Count=count;
        }
        internal bool Valid(Deck deck){
            return deck.inventoryLoaded&&deck.shelf!=null&&deck.shelf.Remember&&
                target.Key==Key&&target.Issue(deck.games,Game)==null&&deck.journal.Runs.Any(r=>r.GameKey==Key);
        }
    }
    SessionLink SessionsFor(Game game){
        if(!inventoryLoaded||shelf==null||!shelf.Remember||game==null||game.Install==null)return null;
        string key=PlayShelf.Key(game);
        if(key==null)return null;
        int count=journal.Runs.Count(r=>r.GameKey==key);
        if(count==0||!CanOpenSessionSetup(games,game,key,game.Install.Key))return null;
        return new SessionLink(game,key,count);
    }
    void OpenGameSessions(SessionLink link){
        if(link==null||page!=0||busy||checkingLaunch||diskStopped||Selected!=link.Game)return;
        if(!link.Valid(this)){
            Notify("This game's installation or history changed. Select it again to review sessions.");
            return;
        }
        OpenResults(link.Key);
    }
    void AddSessionLink(Panel actions,Game game){
        var link=SessionsFor(game);
        if(link==null)return;
        var button=Put(actions,Btn("Sessions · "+link.Count,"\uE9D9",()=>{
            if(heroSlot!=null&&heroSlot.IsAncestorOf(actions))OpenGameSessions(link);
        },false,true,"Review local summaries for this installation. Earlier builds may be included."));
        button.Margin=new Thickness(0,2,9,2);button.MinHeight=40;
        AutomationProperties.SetName(button,"Sessions for "+game.CardName);
    }
    void DrawResults(Func<bool> interacting=null){
        var scroller=Get<ScrollViewer>("globalPage");
        var bar=Stack(true);
        Func<bool> attached=()=>resultsOpen&&page==PlayPage&&!busy&&!checkingLaunch&&!diskStopped&&globalBody.IsAncestorOf(bar);
        var back=Put(bar,Btn("Play","\uE72B",()=>{if(attached())CloseResults();},false,true));
        back.Foreground=Purple;back.Padding=new Thickness(0,5,16,5);
        Put(bar,Txt("Sessions",25,White,true));
        var actions=Stack(true);
        bool reviewFile=!shelf.Remember||resultsLocked;
        var save=Put(actions,Btn(reviewFile?"Review file…":journal.Persistent?"Saving locally":"Keep across restarts",
            reviewFile?"\uE8A5":journal.Persistent?"\uE73E":"\uE74E",delegate{
                if(!attached())return;
                if(!reviewFile){
                    if(ReviewRetention(attached,(text,title)=>Ask(text,title))&&!diskStopped)PlayHome();
                    else if(attached()&&resultsLocked)PlayHome();
                    return;
                }
                if(ReviewHistoryFile(attached,text=>Ask(text,"Review local history"))){
                    PlayHome();
                    Notify(journal.Persistent?"History reloaded. Local saving has resumed.":
                        "Session saving is off. No summaries remain in the local file.");
                }
            },false,false,reviewFile?"Preview recovery options for the local session file":
            journal.Persistent?"Stop saving and erase performance history":"Save numeric session summaries on this PC"));
        save.IsEnabled=reviewFile?!shelfLocked:shelf.Remember&&!resultsLocked;
        var compare=Put(actions,Btn("Compare CSV","\uE9D9",()=>{if(attached())AnalyzeFrames(null);}));
        compare.Margin=new Thickness(10,0,0,0);
        Put(globalBody,Pair(bar,actions));Gap(globalBody,7);
        PreferenceWarning();
        string privacy=reviewFile&&shelfLocked?"Saving is paused until preferences are reloaded.":
            resultsLocked?"Saving paused. Review file to reload a valid copy or check an interrupted erase. You can cancel before changes.":
            !shelf.Remember?"Remembering games is off. Review local history or enable remembering from Play.":
            journal.Recovered&&journal.Persistent?"Recovered a complete session update after an interrupted save. Choose Saving locally to erase saved summaries.":
            journal.Persistent?"Up to 64 summaries are kept on this PC. Choose Saving locally to erase them.":
            "Summaries stay in memory until you close FrameDeck.";
        var retention=Put(globalBody,Txt(privacy,13,Muted));Gap(globalBody,15);
        // A tray jump should reveal the sample even above six journal rows
        // and a saved CSV set. Normal history opens with its usual ordering.
        var updatePortable=portableFirst?PortableSessionPanel():null;
        CaptureSummary();
        var titles=games.Where(g=>inventoryLoaded).Select(g=>new{Id=PlayShelf.Key(g),Game=g})
            .Where(x=>x.Id!=null).GroupBy(x=>x.Id).Where(x=>x.Count()==1&&SetupResult.Include(x.First().Game))
            .ToDictionary(x=>x.Key,x=>x.First().Game);
        var installLabels=InstallationLabels(games);
        Func<string,string> name=id=>{
            if(id==PlayShelf.LongshotKey)return "Longshot";
            Game found;
            if(!titles.TryGetValue(id,out found))return "Game outside this library";
            string suffix;
            return found.Name+(installLabels.TryGetValue(found,out suffix)?suffix:"");
        };
        var updateCollection=CollectionPanel(titles);
        var field=new Grid{MinHeight=36};
        var input=historySearch=Put(field,new TextBox{Text=historyQuery,FontSize=14,Padding=new Thickness(36,5,32,5),MaxLength=100,
            Background=Surface,Foreground=White,CaretBrush=White,BorderBrush=LineColor,VerticalContentAlignment=VerticalAlignment.Center});
        input.Style=(Style)view.Resources["PlaySearch"];
        AutomationProperties.SetName(input,"Search sessions");
        AutomationProperties.SetAcceleratorKey(input,"Ctrl+F");
        input.ToolTip="Search by title, store, installation number or local date (YYYY-MM-DD). Esc clears search, then the filter.";
        AutomationProperties.SetHelpText(input,(string)input.ToolTip);
        var lens=Put(field,Glyph("\uE721",15,Muted));
        lens.IsHitTestVisible=false;lens.HorizontalAlignment=HorizontalAlignment.Left;lens.Margin=new Thickness(12,0,0,0);
        var prompt=Put(field,OneLine("Search sessions   ·   Ctrl F",13,Muted));
        prompt.Margin=new Thickness(36,0,6,0);prompt.IsHitTestVisible=false;prompt.VerticalAlignment=VerticalAlignment.Center;
        var clear=Put(field,Btn("","\uE711",()=>{if(attached()){input.Clear();input.Focus();}},false,true,"Clear session search"));
        clear.MinHeight=25;clear.Padding=new Thickness(6);clear.HorizontalAlignment=HorizontalAlignment.Right;
        var tabs=Stack(true);
        var options=new List<Button>();
        Action<HistoryView> choose=null;
        Action<HistoryView,string,string> option=(group,label,helpText)=>{
            var b=Put(tabs,Btn(label,null,()=>{if(attached())choose(group);}));
            b.Style=(Style)view.Resources["PageLink"];b.FontSize=13;
            b.Padding=new Thickness(9,5,9,5);b.MinHeight=36;b.Margin=new Thickness(3,0,0,0);
            b.ToolTip=helpText;AutomationProperties.SetHelpText(b,helpText);
            AutomationProperties.SetName(b,"Filter sessions by "+label);options.Add(b);
        };
        option(HistoryView.All,"All","Every recorded launch in this view.");
        option(HistoryView.Comparable,"Comparable","Has an earlier matching launch. Comparison does not prove generated frames.");
        option(HistoryView.Short,"Short runs","Too few separate samples or less than one minute of coverage.");
        option(HistoryView.Excluded,"Excluded","Changed setup, conflicting readings or invalid timing.");
        option(HistoryView.Unlinked,"Unlinked","No unique installation in this scan. Historical comparisons may still be available.");
        Put(globalBody,Pair(field,tabs));Gap(globalBody,9);
        var filter=new WrapPanel();
        var all=Put(filter,Btn("All games",null,()=>{if(attached())OpenResults(null,followHistory:true);}));
        if(historyReturn!=null){
            all.ToolTip="Return to the previous search, filter and page across all games.";
            AutomationProperties.SetHelpText(all,(string)all.ToolTip);
        }
        all.Padding=new Thickness(11,4,11,4);all.MinHeight=30;
        var heading=Put(filter,OneLine("",14,Purple,true));heading.Margin=new Thickness(12,0,0,0);heading.MaxWidth=485;
        Game selected=null;
        string selectedKey=resultGame;
        if(selectedKey!=null)titles.TryGetValue(selectedKey,out selected);
        Action refreshSelection=delegate{};
        if(selectedKey!=null&&selectedKey!=PlayShelf.LongshotKey){
            heading.MaxWidth=300;
            var selection=ReviewTarget(selectedKey,selected);
            Func<string> blocker=()=>{
                if(!inventoryLoaded||shelf==null||!shelf.Remember||!journal.HasSessions(selectedKey))
                    return "Session unavailable. Reopen Sessions after a library scan.";
                return selection.Key==selectedKey?selection.Issue(games,selected):SessionTarget.Missing;
            };
            var setup=Put(filter,Btn("Game setup",null,delegate{
                if(busy||checkingLaunch||diskStopped||page!=PlayPage||!resultsOpen||!inventoryLoaded||
                    resultGame!=selectedKey||!globalBody.IsAncestorOf(filter))return;
                string reason=blocker();
                if(reason!=null){ Notify(reason);refreshSelection();return; }
                VisitSessionSetup(selected,SetupTab,selection);
            },false,true));
            setup.Margin=new Thickness(10,0,0,0);
            var show=AddShowInPlay(filter,selected,true,()=>attached()&&resultGame==selectedKey&&
                globalBody.IsAncestorOf(filter)&&blocker()==null);
            string previousReason=String.Empty;
            refreshSelection=delegate{
                string reason=blocker();
                if(previousReason==reason)return;
                previousReason=reason;
                setup.IsEnabled=reason==null;
                setup.ToolTip=reason??"Open the current install. Older sessions can use different settings.";
                ToolTipService.SetShowOnDisabled(setup,true);
                AutomationProperties.SetHelpText(setup,(string)setup.ToolTip);
                if(show!=null)ShowPart(show,reason==null);
            };
            refreshSelection();
        }
        var state=Stack(true);
        var counter=Put(state,Txt("",13,Muted));
        var newer=Put(state,Btn("New sessions",null,()=>{if(!attached())return;resultOffset=0;PlayHome();scroller.ScrollToTop();}));
        newer.Padding=new Thickness(11,4,11,4);newer.MinHeight=30;
        ShowPart(newer,false);Put(globalBody,Pair(filter,state));Gap(globalBody,11);
        var rows=Put(globalBody,Stack());
        var pager=Stack(true);pager.HorizontalAlignment=HorizontalAlignment.Right;
        var prev=Put(pager,Btn("Previous",null,()=>{if(!attached())return;resultOffset-=ResultPageSize;PlayHome();scroller.ScrollToTop();}));
        var next=Put(pager,Btn("Next",null,()=>{if(!attached())return;resultOffset+=ResultPageSize;PlayHome();scroller.ScrollToTop();}));
        next.Margin=new Thickness(8,0,0,0);Put(globalBody,pager);Gap(globalBody,10);
        if(updatePortable==null)updatePortable=PortableSessionPanel();
        bool hadPortable=false;
        var help=Stack();
        Put(help,Txt("How comparisons work",15,White,true));Gap(help,6);
        Put(help,Txt("Encore reports the mean of presentation medians from focused 30-second windows. Game FPS counts rendered frames. Mean P99 averages the 99th-percentile frame times across windows. Longshot uses renderer counters that may include menus. The bar compares the presentation or renderer mean with the target, capped at 100%.",13,Muted));
        Gap(help,7);
        Put(help,Txt("Each launch needs three separate samples spanning at least a minute. Comparisons match the installation, reported build, adapter, driver, display, multiplier and observed profile. Repeat the same scene. These readings cannot confirm generated FPS, display output or latency.",13,Muted));
        Put(globalBody,Box(help,16));
        var clockRows=new List<PerformanceRun>();
        int revision=-1;
        DateTime checkedAt=DateTime.MinValue;
        var cards=new List<Action>();
        // One identity check per installation for this refresh only. Clicks always check again.
        var cardChecks=new Dictionary<SessionTarget,string>();
        var visible=new List<PerformanceRun>();
        Action updateTools=delegate{
            ShowPart(prompt,input.Text.Length==0);ShowPart(clear,input.Text.Length!=0);
            for(int i=0;i<options.Count;i++){
                bool chosen=(int)historyView==i;
                options[i].BorderBrush=chosen?Purple:ClearBrush;
                options[i].Foreground=chosen?Purple:Muted;
                AutomationProperties.SetItemStatus(options[i],chosen?"Selected":"");
            }
        };
        string lastEmpty=null;
        bool filtered=false,refining=false;
        Action apply=delegate{
            if(!attached()||historySearch!=input)return;
            historyQuery=input.Text;
            resultOffset=0;refining=true;
            try{updateTools();refreshHome();}finally{refining=false;}
        };
        choose=group=>{historyView=group;apply();};
        resetHistory=delegate{
            if(!attached()||historySearch!=input)return;
            historyView=HistoryView.All;
            if(input.Text.Length>0)input.Clear();else apply();
            input.Focus();
        };
        input.TextChanged+=delegate{apply();};
        updateTools();
        refreshHome=delegate{
            if(!resultsOpen||page!=PlayPage||diskStopped||busy)return;
            if(!reviewFile&&resultsLocked&&save.IsEnabled){
                save.IsEnabled=false;
                retention.Text="Saving paused. Reopen Sessions to review the local file.";
            }
            cardChecks.Clear();
            refreshSelection();
            updateCollection();
            bool portable=updatePortable();
            if(visible.Count==0&&portable!=hadPortable){
                ShowPart(rows,filtered||!portable);
                if(!filtered)counter.Text=portable?"Renderer sample only":"No samples";
            }
            hadPortable=portable;
            var now=DateTime.UtcNow;
            if(!refining&&revision==journal.Revision){
                // Clock correction can hide or release a row without a file change.
                bool changed=false;
                foreach(var row in clockRows)if((row.Last>checkedAt)!=(row.Last>now)){changed=true;break;}
                checkedAt=now;
                if(!changed){
                    foreach(var update in cards)update();
                    return;
                }
            }
            checkedAt=now;
            clockRows.Clear();
            string date;
            var terms=HistoryTerms(historyQuery,out date);
            bool searching=terms.Raw.Length!=0||date!=null;
            filtered=searching||historyView!=HistoryView.All;
            var launches=journal.Runs.Where(r=>{
                if(resultGame!=null&&r.GameKey!=resultGame)return false;
                Game g;
                bool linked=titles.TryGetValue(r.GameKey,out g)||r.GameKey==PlayShelf.LongshotKey;
                clockRows.Add(r);
                if(!MatchesHistory(r,now,linked))return false;
                if(!searching)return true;
                string suffix=null;
                if(g!=null)installLabels.TryGetValue(g,out suffix);
                if(date!=null&&!r.Started.ToLocalTime().ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture)
                    .StartsWith(date,StringComparison.Ordinal))return false;
                string caption=name(r.GameKey)+" "+(g==null?"":g.Platform);
                return new SearchKey(caption,"",null,suffix).Matches(terms);
            }).ToList();
            if(historyLanding!=null){
                int index=launches.IndexOf(historyLanding.Run);
                if(index>=0)resultOffset=index/ResultPageSize*ResultPageSize;
            }
            resultOffset=Math.Max(0,Math.Min(resultOffset,(launches.Count-1)/ResultPageSize*ResultPageSize));
            var shown=launches.Skip(resultOffset).Take(ResultPageSize).ToList();
            string emptyMessage=null;
            var alternative=HistoryView.All;
            if(shown.Count==0&&filtered){
                if(searching)emptyMessage="Try another title, store or local date, or clear the filters to see all launches in this view.";
                else if(clockRows.Count==0)emptyMessage="There are no recorded launches in this view. Clear the filter to check how session recording works.";
                else if(historyView==HistoryView.Comparable){
                    emptyMessage="No two launches have enough matching evidence. Repeat the same setup and collect three separate samples over at least one minute in each launch.";
                    if(clockRows.Any(r=>r.Quality(now)==SessionQuality.Conflict||r.Quality(now)==SessionQuality.Changed||r.Quality(now)==SessionQuality.Invalid))
                        alternative=HistoryView.Excluded;
                    else if(clockRows.Any(r=>r.Quality(now)==SessionQuality.Collecting))alternative=HistoryView.Short;
                }else if(historyView==HistoryView.Short)emptyMessage="No launches are waiting for more samples. Check Comparable for matched runs.";
                else if(historyView==HistoryView.Excluded)emptyMessage="No launches were excluded for changed setup, conflicting readings or invalid timing.";
                else emptyMessage="No unmatched games in this view. If a game moved, rescan with F5 to update the library.";
            }
            string emptyState=emptyMessage==null?null:alternative+" "+emptyMessage;
            bool same=revision>=0&&visible.SequenceEqual(shown)&&lastEmpty==emptyState;
            if(!same&&!refining&&revision>=0&&visible.Count>0&&visible.All(journal.Contains)&&(interacting!=null&&interacting()||rows.IsMouseOver||rows.IsKeyboardFocusWithin||newer.IsKeyboardFocusWithin)){
                // Hold the order under the pointer, never the old evidence.
                foreach(var update in cards)update();
                ShowPart(counter,false);ShowPart(newer,true);return;
            }
            lastEmpty=emptyState;
            revision=journal.Revision;
            ShowPart(newer,false);ShowPart(counter,true);
            heading.Text=resultGame!=null?name(resultGame):"Latest first";heading.ToolTip=heading.Text;
            all.IsEnabled=resultGame!=null;
            ShowPart(rows,shown.Count!=0||filtered||!portable);
            counter.Text=launches.Count==0?(filtered?"No matches":portable?"Renderer sample only":"No samples"):
                launches.Count==1?"1 launch":
                (resultOffset+1)+"–"+(resultOffset+shown.Count)+" of "+launches.Count+" launches";
            if(!same){
                visible=shown;
                rows.Children.Clear();cards.Clear();
                foreach(var run in shown){
                    Game candidate;
                    titles.TryGetValue(run.GameKey,out candidate);
                    cards.Add(ResultCard(rows,run,name(run.GameKey),candidate,cardChecks));
                    Gap(rows,12);
                }
            }
            foreach(var update in cards)update();
            if(!same&&shown.Count==0&&filtered){
                var empty=Stack();
                Put(empty,Txt("No matching sessions",16,White,true));Gap(empty,6);
                Put(empty,Txt(emptyMessage,14,Muted));Gap(empty,10);
                var choices=Put(empty,new WrapPanel());
                if(alternative!=HistoryView.All){
                    var follow=Put(choices,Btn(alternative==HistoryView.Excluded?"Review excluded runs":"Review short runs",null,()=>{
                        if(!attached()||!rows.IsAncestorOf(empty))return;
                        choose(alternative);
                        options[(int)alternative].Focus();
                    }));
                    follow.Margin=new Thickness(0,0,10,0);
                }
                Put(choices,Btn("Clear session filters",null,()=>{if(attached()&&rows.IsAncestorOf(empty))resetHistory();},false,alternative!=HistoryView.All));
                Put(rows,Box(empty,18));Gap(rows);
            }else if(!same&&shown.Count==0){
                var empty=Stack();
                Put(empty,Heading(shelfLocked?"Session history paused":"Waiting for performance samples","\uE9D9"));Gap(empty,10);
                Put(empty,Txt(shelfLocked?"Choose Reload preferences to check your saved history choice. If the file is still unavailable, restore it before trying again.":
                        !shelf.Remember?"Return to Play and choose Remember recent games in the menu to allow collection.":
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
    // Review uses the scan in memory. History never grants permission to
    // launch a process, write a profile or restore a previous setting.
    internal sealed class SessionReview {
        internal readonly string Label,Detail;
        internal readonly int Tab;
        internal readonly bool Undo;
        internal SessionReview(string label,string detail,int tab=SetupTab,bool undo=false){
            Label=label;Detail=detail;Tab=tab;Undo=undo;
        }
        internal static SessionReview For(PerformanceRun run,Game game){
            if(run.Counter||run.GameKey==PlayShelf.LongshotKey)return null;
            if(game==null||game.Install==null||String.IsNullOrWhiteSpace(game.Root)||String.IsNullOrWhiteSpace(game.Install.Build)||
               game.AppId!=game.Install.Id||game.Deferred||game.Incomplete||game.Ambiguous||game.RecompListing||
               game.Info==null||game.Info.DuplicateRecord||game.BrowseOnly||game.Desktop||PlayShelf.Key(game)!=run.GameKey)
                return new SessionReview(null,SessionTarget.Missing);
            if(game.StoreConflict||StoreDiscovery.Changed(game))return new SessionReview(null,SessionTarget.Registered);
            return ForCurrent(run,game,game.Install.Key);
        }
        internal static SessionReview ForCard(PerformanceRun run,Game game,SessionTarget selection,
            List<Game> inventory,Dictionary<SessionTarget,string> checks){
            if(run.Counter||run.GameKey==PlayShelf.LongshotKey)return null;
            if(game==null||selection.Key!=run.GameKey)return new SessionReview(null,SessionTarget.Missing);
            string issue;
            if(checks==null||!checks.TryGetValue(selection,out issue)){
                issue=selection.Issue(inventory,game);
                if(checks!=null)checks[selection]=issue;
            }
            return issue!=null?new SessionReview(null,issue):ForCurrent(run,game,selection.Build);
        }
        static SessionReview ForCurrent(PerformanceRun run,Game game,string build){
            if(game.SavedChoice==ScalingChoice.PathChanged)
                return new SessionReview("Review path","The saved game path changed. Check the current executable first.");
            if(run.ObservedBuild==null)
                return new SessionReview("Current setup","Session build unknown. Check the current setup before comparing.");
            if(run.ObservedBuild!=build)
                return new SessionReview("Current setup","Different build. Check the new setup and record a fresh baseline.");
            if(game.CanUndoFG&&game.FGState==FgSetting.Saved&&GameFrameSettings.Known(game)&&
               (game.ReviewScaling||!String.IsNullOrEmpty(game.External))&&game.ManualStatus==""&&!game.KnownTuningHold&&
                !game.ReviewLaunch&&!game.RuleChanged&&!game.RecompCrash&&!game.ProfileDeferred)
                return new SessionReview("Review undo","A saved FG request may overlap a scaling profile. Preview the setting and its backup.",SetupTab,true);
            if(game.ReviewLaunch||game.RuleChanged||game.ReviewScaling||game.RecompCrash||
               game.OtherGenerator&&!game.OnlyEncoreConfig||
               game.FGState==FgSetting.Conflict||EnhancementEvidence.Overlapping(game))
                return new SessionReview("Review setup","Setup needs review. Check the active generator before another run.");
            if(game.ProfileDeferred)
                return new SessionReview("Review setup","The profile edit was deferred. Check its status before trying again.");
            if(game.ManualStatus!="")
                return new SessionReview("Review choice","Manual settings retained. Review the current choice before comparing.");
            if(game.KnownTuningHold)
                return new SessionReview("Review hold","Tuning is on hold. Check the current setup before comparing.");
            if(!UsableEncore(game))
                return new SessionReview("Current setup","The timing source is unavailable for this setup. Check the current route.");
            var quality=run.Quality(DateTime.UtcNow);
            if(quality==SessionQuality.Changed||quality==SessionQuality.Conflict||quality==SessionQuality.Invalid)
                return new SessionReview("Review setup","Check the current profile and display before collecting a new baseline.");
            return new SessionReview("View timing",quality==SessionQuality.Collecting?
                "Same scanned build. Open timing to check sample coverage.":
                "Same scanned build. Check the timing log against this run.",1);
        }
        internal bool Same(SessionReview other){
            return other!=null&&Undo==other.Undo&&Tab==other.Tab&&Label==other.Label&&Detail==other.Detail;
        }
    }
    // Each card owns its target. Re-evaluate it on click even if the card
    // stayed on screen while newer history waited for keyboard focus to move.
    Action<SessionReview> SessionReviewRow(Panel slot,PerformanceRun run,string title,Game game,SessionTarget selection){
        if(run.Counter||run.GameKey==PlayShelf.LongshotKey)return delegate{};

        var row=Put(slot,Stack());
        SessionReview shown=null;
        return review=>{
            if(review==null||review.Same(shown))return;
            shown=review;
            row.Children.Clear();
            Gap(row,10);
            var detail=Txt(review.Detail,13,Muted);
            detail.VerticalAlignment=VerticalAlignment.Center;
            if(review.Label==null){Put(row,detail);return;}
            var button=Btn(review.Label,null,delegate{
                Func<bool> current=()=>page==PlayPage&&resultsOpen&&!busy&&!checkingLaunch&&!diskStopped&&
                    globalBody.IsAncestorOf(row)&&shown==review&&(resultGame==null||resultGame==run.GameKey)&&
                    inventoryLoaded&&shelf!=null&&shelf.Remember&&journal.Runs.Contains(run)&&
                    selection.Key==run.GameKey&&selection.Issue(games,game)==null&&review.Same(SessionReview.For(run,game));
                if(!current()){
                    Notify("Session or setup changed. Reopen Sessions before reviewing.");return;
                }
                if(review.Undo){ReviewGraphicsUndo(game,current,true);return;}
                VisitSessionSetup(game,review.Tab,selection,run);
            });
            button.Margin=new Thickness(12,0,0,0);
            button.MinHeight=32;
            button.Padding=new Thickness(11,4,11,4);
            button.ToolTip=review.Detail+" Opens a review without applying changes.";
            AutomationProperties.SetName(button,review.Label+" for "+title);
            AutomationProperties.SetHelpText(button,run.Started.ToLocalTime().ToString("g")+" · "+button.ToolTip);
            Put(row,Pair(detail,button));
        };
    }
    Action ResultCard(Panel rows,PerformanceRun run,string title,Game game=null,Dictionary<SessionTarget,string> checks=null){
        var slot=Stack();Put(rows,Box(slot,16,Surface,13));
        var titleButton=Btn("",null,delegate {
            if(!resultsOpen||page!=PlayPage||busy||diskStopped||checkingLaunch||!globalBody.IsAncestorOf(slot)||
                (resultGame!=null&&resultGame!=run.GameKey)||!journal.Runs.Contains(run))return;
            OpenResults(run.GameKey,followHistory:true);
        },false,true);
        titleButton.HorizontalAlignment=HorizontalAlignment.Left;
        titleButton.Padding=new Thickness(0);titleButton.MinHeight=24;
        var label=OneLine(title,17,White,true);label.MaxWidth=300;titleButton.Content=label;
        titleButton.ToolTip="Show sessions for this game";
        AutomationProperties.SetName(titleButton,"Sessions for "+title);
        if(historyLanding!=null&&historyLanding.Run==run)historyLanding.Title=titleButton;
        var when=Txt("",12,Muted);
        var headerTools=Stack(true);when.VerticalAlignment=VerticalAlignment.Center;
        Put(headerTools,when);
        Func<DateTime,bool> reviewed=null;
        Func<bool> attached=()=>resultsOpen&&page==PlayPage&&!busy&&!checkingLaunch&&!diskStopped&&
            globalBody.IsAncestorOf(slot)&&(resultGame==null||resultGame==run.GameKey)&&journal.Contains(run);
        var export=Put(headerTools,Btn("Export…",null,delegate{
            var now=DateTime.UtcNow;
            var evidence=reviewed;
            if(!attached()||evidence==null||!evidence(now)){
                Notify("Session changed. Review the latest reading before exporting.");return;
            }
            using(var preview=new ReportPreview(new CheckReport(run,now),()=>attached()&&evidence(DateTime.UtcNow),true))
                preview.ShowDialog(this);
        },false,true));
        export.Margin=new Thickness(10,0,0,0);
        export.ToolTip="Preview a local summary without titles, dates, paths or identifiers.";
        AutomationProperties.SetName(export,"Preview a redacted report for this session");
        Put(slot,Pair(titleButton,headerTools));Gap(slot,9);
        var body=Put(slot,Stack());
        var selection=ReviewTarget(run.GameKey,game);
        var updateReview=SessionReviewRow(slot,run,title,game,selection);
        int count=0;bool mixed=false,lastSuggest=false;
        PerformanceRun last=null;string lastHint=null;

        var compare=Put(slot,Btn("Compare runs",null,delegate{
            if(!attached()||last==null||count!=run.Count||journal.Previous(run)!=last){
                Notify("Sessions changed. Select a matching baseline again.");return;
            }
            using(var dialog=new SessionCompareDialog(title,journal,run,attached))dialog.ShowDialog(this);
        },false,true));
        compare.HorizontalAlignment=HorizontalAlignment.Left;
        compare.Margin=new Thickness(0,8,0,0);
        AutomationProperties.SetName(compare,"Compare runs for "+title);
        AutomationProperties.SetHelpText(compare,"Compare sampled rates with earlier sessions using the same setup.");
        ShowPart(compare,false);
        int lastRevision=-1;
        SessionQuality lastQuality=default(SessionQuality);
        return delegate{
            var direction=SessionReview.ForCard(run,game,selection,games,checks);
            updateReview(direction);
            bool suggest=direction!=null&&direction.Tab==1;
            var now=DateTime.UtcNow;
            var quality=run.Quality(now);
            bool unchanged=lastQuality==quality&&count==run.Count&&mixed==run.Mixed;
            if(lastRevision==journal.Revision&&unchanged&&lastSuggest==suggest)return;
            if(!unchanged||reviewed==null||!reviewed(now))reviewed=journal.EvidenceCheck(run,now);
            lastRevision=journal.Revision;lastQuality=quality;
            var previous=journal.Previous(run);
            string hint=journal.ComparisonHint(run,previous,direction==null||suggest);
            if(unchanged&&suggest==lastSuggest&&count==run.Count&&mixed==run.Mixed&&previous==last&&hint==lastHint)return;
            count=run.Count;mixed=run.Mixed;last=previous;lastHint=hint;
            ShowPart(compare,previous!=null);
            when.Text=run.Started.ToLocalTime().ToString("g")+"    ·    "+run.Coverage;
            lastSuggest=suggest;
            body.Children.Clear();ResultNumbers(body,run,previous,hint,suggest);
        };
    }
    void ResultNumbers(Panel slot,PerformanceRun run,PerformanceRun previous,string hint,bool suggest){
        var quality=run.Quality(DateTime.UtcNow);
        if(quality!=SessionQuality.Ready){
            Put(slot,Txt(run.Hint(null),14,quality==SessionQuality.Collecting?Muted:Amber,true));
            return;
        }
        var metrics=Put(slot,new System.Windows.Controls.Primitives.UniformGrid{Columns=5});
        AddResultMetric(metrics,run.Output.ToString("F1")+" FPS",run.Counter?"Renderer mean":"Presentation¹",Purple);
        AddResultMetric(metrics,run.Base.ToString("F1")+" FPS","Game mean",White);
        AddResultMetric(metrics,run.Factor+"×",run.Counter?"MFG setting":"Encore setting",White);
        if(run.Counter)AddResultMetric(metrics,run.Target+" Hz","Refresh goal",White);
        else AddResultMetric(metrics,run.Tail.ToString("F1")+" ms","Mean P99",White);
        AddResultMetric(metrics,run.Hit.ToString("F0")+"%",(run.Counter?"Readings at ":"Mean hit rate at ")+run.Target+" FPS",White);
        Gap(slot,10);
        var bars=Put(slot,Columns(Math.Min(1,run.Output/run.Target),Math.Max(0,1-run.Output/run.Target)));
        bars.Background=LineColor;
        Put(bars,new Border{Height=4,Background=run.Output>=run.Target?Green:Purple});
        Gap(slot,9);
        Put(slot,Txt(run.RateLimits,12,Muted));
        Gap(slot,6);
        string reference=previous==null?"":"Compared with "+previous.Started.ToLocalTime().ToString("g")+"    ·    ";
        Put(slot,Txt(reference+hint,13,run.Mixed?Amber:Muted));
        var pressure=run.PressureHint(suggest);
        if(pressure!=""){Gap(slot,6);Put(slot,Txt(pressure,13,White));}
    }
    static void AddResultMetric(Panel panel,string value,string caption,Brush color){
        var cell=Put(panel,Stack());
        Put(cell,OneLine(value,17,color,true));Gap(cell,2);
        Put(cell,OneLine(caption,12,Muted));
    }
}
