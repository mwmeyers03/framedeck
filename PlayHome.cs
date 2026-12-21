using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Controls.Primitives;

partial class Deck {
    const int PlayPage=4,PlayBatch=12;
    PlayShelf shelf;
    bool shelfLocked,probePending,shotPending,shotAvailable,shotReady,shotOpen,shotQueued;
    string shotStatus="",homeQuery="",featured;
    int homeGroup,homeOffset,homeOrder;
    string homeStore;
    static readonly string[] PlayOrders={"Smart","Title A–Z","Store","Last played"};
    // A page turn only changes the visible slice. HomeItems replaces the
    // source list on every rebind. Never carry matches across that boundary.
    sealed class PlayFilter {
        List<PlayItem> source,results;
        string query,store;
        int group,order;
        internal Terms Terms;
        internal int Actions,Exact;
        internal bool Outside;
        internal List<PlayItem> Find(List<PlayItem> items,string text,int tab,string platform,int sort){
            if(source==items&&text==query&&tab==group&&platform==store&&sort==order)return results;
            var terms=Terms!=null&&text==query?Terms:new Terms(text);
            int count;
            var matches=BrowseGames(items,tab,platform,sort,terms,out count);
            Exact=terms.Promote(matches,x=>x.Name);
            Outside=Exact==0&&(platform!=null||tab!=0)&&terms.Full!=""&&items.Any(x=>terms.Exact(x.Name));
            source=items;query=text;group=tab;store=platform;order=sort;
            Terms=terms;Actions=count;results=matches;
            return results;
        }
    }
    static List<PlayItem> BrowseGames(IEnumerable<PlayItem> source,int group,string store,int order,Terms terms,out int actions){
        var found=new List<PlayItem>();
        actions=0;
        foreach(var item in source){
            if(store!=null&&item.Platform!=store)continue;
            bool include=HomeMatch(item,group);
            // Next steps counts across tabs, using the same store and query.
            if(!include&&item.Suggestion==null)continue;
            if(!item.Search.Matches(terms))continue;
            if(item.Suggestion!=null)actions++;
            if(include)found.Add(item);
        }
        if(order==1)return found.OrderBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase).ToList();
        if(order==2)return found.OrderBy(x=>x.Platform).ThenBy(x=>x.Name).ToList();
        if(order==3||group==2)return found.OrderByDescending(x=>x.Last).ToList();
        if(group==6)return found.OrderBy(x=>x.Suggestion.Priority).ThenBy(x=>x.Name).ToList();
        return found;
    }
    PlaySession played;
    DateTime nextProbe,nextShot;
    readonly PlayTimeline timeline=new PlayTimeline();
    int playGeneration;
    bool shortHome,denseHome,gridOnly;
    Action refreshHome;
    Action<RendererMonitor.Reading[],DateTime> playReadings;
    DateTime playReadingUntil;
    void OfferPlayReadings(Action<RendererMonitor.Reading[],DateTime> target,RendererMonitor.Reading[] batch,
        DateTime now,TimeSpan elapsed){
        if(target==null||target!=playReadings||page!=PlayPage||resultsOpen||diskStopped)return;
        target(!busy&&!checkingLaunch&&shelf!=null&&shelf.Remember&&elapsed>=TimeSpan.Zero&&elapsed<=TimeSpan.FromSeconds(2)?batch:null,now);
    }
    void ExpirePlayReadings(DateTime now){
        if(playReadings!=null&&playReadingUntil!=default(DateTime)&&
            (now>=playReadingUntil||now<playReadingUntil.AddSeconds(-12)||shelf==null||!shelf.Remember))
            playReadings(null,now);
    }
    TextBox homeSearch;
    bool homePreview=false;
    // Offscreen rendering path. No session event, tray startup, watchers,
    // launcher discovery, persistent shelf or real library initialization.
    Deck(string home,PlayShelf previewShelf){
        if(previewShelf==null)throw new ArgumentNullException("previewShelf");
        prefs=Path.Combine(home,"exclude.txt");
        homePreview=true;shelf=previewShelf;
        GameArt.Stop();InitializeStudio();
        inventoryLoaded=true;
    }
    bool previewPortable=false;
    readonly HashSet<int> previewReports=new HashSet<int>();
    void LoadShelf(){
        if(shelf!=null)return;
        try{shelf=PlayShelf.Load(Home);}
        catch(Exception e){
            shelf=new PlayShelf{Remember=false};shelfLocked=true;
            if(Game.DiskFault(e))HaltMonitoring();
        }
        if(shelf.Remember&&!diskStopped)LoadResults();
    }
    void SaveShelf(){
        if(shelfLocked)return;
        try{shelf.Save(Home);}
        catch(Exception ex){
            shelfLocked=true;
            if(Game.DiskFault(ex))HaltMonitoring();
            else Notify("Play history is available for this session only. The saved file was preserved.");
        }
    }
    void Pin(string key){
        if(busy||diskStopped||checkingLaunch||key==null)return;
        LoadShelf();if(diskStopped)return;
        shelf.Toggle(key);SaveShelf();
        if(page==PlayPage)PlayHome();
        else Notify(shelf.Pinned(key)?"Pinned to Play.":"Unpinned from Play.");
    }
    void SentToStore(Game game,DateTime at,string longshotPath=null){
        LoadShelf();if(diskStopped)return;
        var item=LaunchTicket.Create(game,longshotPath,games,shelf.Remember,at);
        if(item==null)return;
        playGeneration++;timeline.Sent(item);
        featured=item.Key;nextProbe=DateTime.MinValue;
        if(page==PlayPage&&refreshHome!=null)refreshHome();
    }
    bool Playing(string key,string build){
        return timeline.Playing(key,build);
    }
    bool LaunchHeld(string key,string build){
        if(Playing(key,build)){Notify("Already in game. Switch to its window to continue.");return true;}
        var pending=timeline.Request(key);
        if(pending==null)return false;
        if(pending.Attention){
            if(page!=PlayPage||resultsOpen)Navigate(PlayPage);
            Get<ScrollViewer>("globalPage").ScrollToTop();
        }
        Notify(pending.Title+". "+pending.Help);
        return true;
    }
    void ClearPlay(bool toggle){
        playGeneration++;
        ForgetPortableReadings(DateTime.UtcNow);
        bool turnOff=toggle&&shelf.Remember;
        if(toggle&&!shelf.Remember){
            // A previous opt-out leaves an empty disabled file. Re-bind to
            // that marker without restoring an older opt-in or its records.
            if(!resultsLocked)LoadResults(false);
            if(diskStopped)return;
            if(resultsLocked){
                Notify("Remembering stays off. Close FrameDeck and check performance-v1.txt in the local FrameDeck folder before trying again.");
                return;
            }
        }
        if(toggle)shelf.SetRemember(!shelf.Remember);else shelf.ClearRecent();
        if(steamWatch!=null)steamWatch.RememberResults(shelf.Remember,true);
        ClearTrace();if(toggle)timeline.Clear();else timeline.ClearSamples();
        CancelReads();
        played=null;featured=null;
        SaveShelf();
        if(turnOff){
            IndexPreview.Clear(Home);
            ForgetCaptures();
            journal.Clear();
            if(!diskStopped&&!SaveResults(false))
                Notify("Recent games are off for this session. The performance history file could not be erased. Check performance-v1.txt in the local FrameDeck folder.");
        }
        PlayHome();
    }
    void ObservePlay(){
        if(probePending||sampling||diskStopped||busy||!inventoryLoaded||homePreview||DateTime.UtcNow<nextProbe)return;
        LoadShelf();
        if(diskStopped||!shelf.Remember||steamWatch==null&&!timeline.Waiting&&!timeline.HasActive)return;
        timeline.Reconcile(games,steamWatch);
        int generation=playGeneration;
        var snapshot=games;var watching=steamWatch;
        var scope=timeline.Probe(snapshot,watching);
        var previous=cached;var token=reads.Token;
        TimingPreview freshPreview=null;
        Game sampledGame=null;
        nextProbe=DateTime.UtcNow.AddSeconds(4);probePending=true;
        var worker=new System.ComponentModel.BackgroundWorker();
        var ended=new List<PlaySession>();
        bool closed=false;
        worker.DoWork+=delegate(object o,System.ComponentModel.DoWorkEventArgs e){
            foreach(var run in scope.Active){
                if(!scope.Current(run))ended.Add(run);
                else if(!run.StillRunning()){ended.Add(run);closed=true;}
            }
            e.Result=PlaySession.Read(scope,game=>{
                sampledGame=game;
                return freshPreview=TimingPreview.Read(game,previous,token);
            });
        };
        TimingPreview accepted=null;
        Action<System.ComponentModel.RunWorkerCompletedEventArgs> finish=e=>{
            if(IsDisposed||Disposing||diskStopped)return;
            if(e.Error!=null&&Game.DiskFault(e.Error)){HaltMonitoring();return;}
            if(snapshot!=games||busy||generation!=playGeneration||steamWatch!=watching||!shelf.Remember)return;
            foreach(var run in ended)timeline.End(run);
            if(closed){
                if(journal.Persistent&&!SaveResults(true)&&diskStopped)return;
                if(steamWatch!=null&&!health.Failed)watchDue=DateTime.UtcNow;
            }
            if(e.Error!=null)return;
            var session=e.Result as PlaySession;
            if(session==null||session.Key==null||DateTime.UtcNow-session.Seen>TimeSpan.FromSeconds(10))return;
            if(sampledGame!=null&&(token.IsCancellationRequested||!UsableEncore(sampledGame)||
                freshPreview!=null&&!freshPreview.Belongs(sampledGame)))return;
            var now=DateTime.UtcNow;
            var current=timeline.Probe(snapshot,watching);
            bool fresh=current.Previous(session)==null;
            if(!timeline.Match(session,current,now))return;
            if(sampledGame!=null){
                accepted=freshPreview;
                if(cached==previous)cached=accepted!=null&&accepted.Reusable?accepted:null;
            }
            played=session;
            if(journal.Add(session,DateTime.UtcNow)&&journal.Persistent&&DateTime.UtcNow>=saveResultsAfter){
                SaveResults(true);
                if(diskStopped)return;
            }
            if(fresh){
                if(featured==session.Key)featured=null;
                shelf.Record(session.Key,session.Seen);SaveShelf();
            }
        };
        worker.RunWorkerCompleted+=delegate(object sender,System.ComponentModel.RunWorkerCompletedEventArgs e){
            try{finish(e);}
            finally{worker.Dispose();ResumeDashboard(accepted);}
        };
        worker.RunWorkerAsync();
    }
    // The dashboard only consumes the completed result. File and process
    // checks for the launcher stay off the rendering thread.
    void ProbeLongshot(bool card=false){
        if(preparedPlay||homePreview||shotPending||busy||diskStopped||checkingLaunch||!card&&DateTime.UtcNow<nextShot)return;
        shotPending=true;nextShot=DateTime.UtcNow.AddSeconds(12);
        var state=new ShotSnapshot();
        int generation=shotGeneration;
        var gpu=Hardware.Current;
        var age=System.Diagnostics.Stopwatch.StartNew();
        var ticket=timeline.Request(PlayShelf.LongshotKey);
        var worker=new System.ComponentModel.BackgroundWorker();
        worker.DoWork+=delegate{
            state.Found=SteamInstall.Regular(Longshot.LauncherPath);
            if(!state.Found&&!card)return;
            state.Pending=Longshot.Queued();
            if(state.Pending){
                state.Text="Change queued    ·    Waiting for Longshot to exit";
                return;
            }
            var game=new Longshot();
            state.Renderer=game.RendererPath;
            state.Text=game.Status();
            state.Open=game.Open;
            state.Ready=state.Found&&game.CanPlay&&!state.Open;
            state.Restore=game.Managed&&game.CanEdit;
            state.Repair=state.Restore&&gpu.Legacy&&game.HasNgxOverride;
        };
        worker.RunWorkerCompleted+=delegate(object o,System.ComponentModel.RunWorkerCompletedEventArgs e){
            worker.Dispose();shotPending=false;
            if(IsDisposed||Disposing||diskStopped)return;
            if(e.Error!=null&&Game.DiskFault(e.Error)){HaltMonitoring();return;}
            if(generation!=shotGeneration||checkingLaunch||!gpu.SameAdapter(Hardware.Current)){
                nextShot=DateTime.MinValue;return;
            }
            bool slow=age.Elapsed>TimeSpan.FromSeconds(2);
            if(e.Error!=null||slow)state=new ShotSnapshot{Found=state.Found,Text=slow?
                "Waiting for a newer Longshot report…":"Open Longshot Launcher to review this build."};
            else if(!state.Pending)timeline.CheckLongshot(ticket,state.Renderer);
            shotAvailable=state.Found;shotReady=state.Ready;shotOpen=state.Open;shotQueued=state.Pending;
            shotStatus=state.Text;
            if(shotOpen||shotQueued||slow||card)nextShot=DateTime.UtcNow.AddSeconds(2);
            if(card&&page==1&&longshotStatus!=null)ShowShot(state);
            if(page==PlayPage&&refreshHome!=null&&!busy)refreshHome();
        };
        worker.RunWorkerAsync();
    }
    sealed class PlayItem {
        internal Game Game;
        internal PlayRow Row;
        internal SetupResult Summary;
        internal GameGuidance Suggestion;
        internal string Name,Platform,Key,Title,Detail,Action,Picker,Build;
        internal string Queue="",QueueReason="",QueueDetail="",QueueHelp="";
        internal string Installation="";
        internal string ActionName {get{return Name+Installation;}}
        internal bool CanLaunch,Review,First,Direct,Pinned,Configured,Held;
        internal long Last;
        internal bool Special {get{return Game==null;}}
        internal SearchKey Search;
        internal void Index(PlayShelf state,SearchKey previous=null){
            Pinned=state.Pinned(Key);Last=state.Last(Key);
            string text=Name+" "+Platform+" "+Title+" "+(Game==null?"":Game.AppId)+" "+(Pinned?"pinned":"");
            if(Suggestion!=null)text+=" "+Suggestion.Action+" "+Suggestion.Reason;
            if(Suggestion!=null&&Suggestion.CardReason!=null)text+=" "+Suggestion.CardReason;
            if(Summary!=null)text+=" "+RouteLabel(Summary)+" "+Game.ManualStatus;
            if(Queue!="")text+=" queued "+Queue+" "+QueueReason;
            Search=previous!=null&&previous.Text==text&&previous.Installation==Installation?previous:new SearchKey(text,null,null,Installation);
        }
    }
    // Share only display identities across Play, Health and Quick Find.
    // Avoid retaining retired library entries, settings, actions or notices.
    // Launch dispatch still computes and verifies the current selection.
    sealed class DisplayIdentity {
        readonly string app,root,platform,id,installRoot,version;
        internal readonly string Key,Build;
        internal DisplayIdentity(Game g){
            app=g.AppId;root=g.Root;platform=g.Platform;
            if(g.Install!=null){id=g.Install.Id;installRoot=g.Install.Root;version=g.Install.Build;}
            Key=PlayShelf.Key(g);
            Build=g.Install==null?null:g.Install.Key;
        }
        internal bool Matches(Game g){
            return app==g.AppId&&root==g.Root&&platform==g.Platform&&
                (g.Install==null?Build==null:Build!=null&&id==g.Install.Id&&installRoot==g.Install.Root&&version==g.Install.Build);
        }
    }
    sealed class IdentitySlot {
        internal DisplayIdentity Value;
    }
    readonly System.Runtime.CompilerServices.ConditionalWeakTable<Game,IdentitySlot> displayKeys=
        new System.Runtime.CompilerServices.ConditionalWeakTable<Game,IdentitySlot>();
    DisplayIdentity DisplayKey(Game g){
        var slot=displayKeys.GetValue(g,key=>new IdentitySlot());
        if(slot.Value==null||!slot.Value.Matches(g))slot.Value=new DisplayIdentity(g);
        return slot.Value;
    }
    sealed class PlayRow {
        readonly Game game;
        readonly DisplayIdentity identity;
        readonly bool ruleChanged;
        readonly ScalingChoice savedChoice;
        readonly string name,exe,issue,scaleFile,storeId;
        readonly string storeRoot,storeExe,manifest,mode,dir,infoId,infoType;
        readonly bool desktop,learned,loader,listing,canChange;
        readonly int current;
        readonly ScalingLink link;
        readonly GameFrameSettings.Preference preference;
        readonly string preferenceText,readerIssue;
        readonly FgSetting preferenceState;
        readonly bool eligible,foundSR,encoreReady,upgrade,supported;
        // Only settings that can affect a visible generation choice need
        // the in-memory plugin layout check on the idle refresh path.
        static bool Supported(Game game){
            return (game.FGState==FgSetting.Saved||game.FGState==FgSetting.Ready||
                game.FGState==FgSetting.WaitingFile||game.FGState==FgSetting.Unsupported)&&
                GameFrameSettings.RouteAvailable(game,Hardware.Current);
        }
        readonly FgSetting fg;
        readonly bool crash,blocked,protectedGame,incomplete,ambiguous,duplicateRecord,deferred,browse,proof,externalOnly;
        readonly bool shared,multiplayer,network,encore,otherGenerator,managed,paused,reviewLaunch,foundFG;
        readonly string external;
        readonly int target;
        internal readonly string Key,Build;
        internal readonly WatchNotice Notice;
        internal readonly bool Waiting,Unreadable;
        readonly HashSet<Game> failed;
        internal SearchKey Search;
        internal PlayRow(Deck deck,Game g,InstallWatch watch,PlayRow old=null){
            failed=deck.failedChecks;Unreadable=failed.Contains(g);
            ruleChanged=g.RuleChanged;savedChoice=g.SavedChoice;
            game=g;identity=deck.DisplayKey(g);name=g.Name;exe=g.Exe;
            storeId=g.Launcher==null?null:g.Launcher.Id;
            if(g.Launcher!=null){storeRoot=g.Launcher.Root;storeExe=g.Launcher.Exe;}
            manifest=g.Install==null?null:g.Install.FileName;
            mode=g.RecompMode;listing=g.RecompListing;dir=g.Dir;infoId=g.Info.Id;infoType=g.Info.Type;
            desktop=g.Desktop;learned=g.Learned;loader=g.UnresolvedLoader;current=g.Current;canChange=g.CanChange;
            Key=identity.Key;Build=identity.Build;
            Notice=Build==null||watch==null?null:watch.Notice(Build);
            Waiting=Notice!=null&&Notice.Until>DateTime.UtcNow;
            crash=g.RecompCrash;preference=g.Preference;fg=g.FGState;blocked=g.Blocked;protectedGame=g.Info.Protected;
            eligible=g.Info.Eligible;foundSR=g.FoundSR;encoreReady=g.EncoreReady;upgrade=g.Upgrade!=null;
            supported=Supported(g);
            if(preference!=null){preferenceText=preference.Text;readerIssue=preference.ReaderIssue;preferenceState=preference.State;}
            incomplete=g.Incomplete;ambiguous=g.Ambiguous;duplicateRecord=g.Info.DuplicateRecord;deferred=g.Deferred;browse=g.BrowseOnly;
            external=g.External;encore=g.HasEncore;otherGenerator=g.OtherGenerator;managed=g.ListedManaged;
            reviewLaunch=g.ReviewLaunch;foundFG=g.FoundFG;
            multiplayer=g.Info.Multiplayer;network=g.Info.NeedsNetwork;paused=g.FGEditsPaused;
            link=g.Scaling;
            if(link!=null){issue=link.Issue;scaleFile=link.File;target=link.Target;proof=link.NeedsProof;externalOnly=link.ExternalOnly;shared=link.Shared;}
            if(old!=null)Search=old.Search;
        }
        internal bool SameIdentity(Game g){
            return game==g&&identity.Matches(g);
        }
        internal bool Matches(Game g,InstallWatch watch){
            return SameIdentity(g)&&Unreadable==failed.Contains(g)&&ruleChanged==g.RuleChanged&&savedChoice==g.SavedChoice&&name==g.Name&&exe==g.Exe&&storeId==(g.Launcher==null?null:g.Launcher.Id)&&
                storeRoot==(g.Launcher==null?null:g.Launcher.Root)&&storeExe==(g.Launcher==null?null:g.Launcher.Exe)&&
                manifest==(g.Install==null?null:g.Install.FileName)&&mode==g.RecompMode&&listing==g.RecompListing&&
                dir==g.Dir&&infoId==g.Info.Id&&infoType==g.Info.Type&&desktop==g.Desktop&&learned==g.Learned&&
                loader==g.UnresolvedLoader&&current==g.Current&&canChange==g.CanChange&&
                crash==g.RecompCrash&&preference==g.Preference&&fg==g.FGState&&blocked==g.Blocked&&protectedGame==g.Info.Protected&&
                eligible==g.Info.Eligible&&foundSR==g.FoundSR&&encoreReady==g.EncoreReady&&upgrade==(g.Upgrade!=null)&&
                supported==Supported(g)&&(preference==null||preferenceText==preference.Text&&
                    readerIssue==preference.ReaderIssue&&preferenceState==preference.State)&&
                incomplete==g.Incomplete&&ambiguous==g.Ambiguous&&duplicateRecord==g.Info.DuplicateRecord&&
                deferred==g.Deferred&&browse==g.BrowseOnly&&
                external==g.External&&encore==g.HasEncore&&otherGenerator==g.OtherGenerator&&managed==g.ListedManaged&&
                reviewLaunch==g.ReviewLaunch&&foundFG==g.FoundFG&&
                multiplayer==g.Info.Multiplayer&&network==g.Info.NeedsNetwork&&paused==g.FGEditsPaused&&
                link==g.Scaling&&(link==null||issue==link.Issue&&scaleFile==link.File&&target==link.Target&&
                    proof==link.NeedsProof&&externalOnly==link.ExternalOnly&&shared==link.Shared)&&
                Notice==(watch==null||Build==null?null:watch.Notice(Build))&&
                (Notice==null||Waiting==(Notice.Until>DateTime.UtcNow));
        }
    }
    static bool ReviewBeforePlay(Game g,bool review,bool direct){
        // A shared RecompLauncher location can open the client only.
        return review||g.Incomplete||g.Ambiguous||g.Deferred&&(direct||!g.RecompListing);
    }
    static PlayItem DescribePlay(Game g,WatchNotice note,PlayShelf state,Dictionary<string,string> apps,PlayRow row=null,string installation=null){
        var result=SetupResult.Describe(g,Hardware.Current,note,row!=null&&row.Unreadable);
        bool direct=result.Group==SetupGroup.Play||result.Group==SetupGroup.Configured?
            result.CanPlay:GamePlay.Route(g)!=null;
        string picker=direct?null:LaunchPadApps.Picker(g);
        bool allowed=direct||picker!=null&&apps.ContainsKey(picker);
        bool review=result.Group==SetupGroup.Review;
        // Sending a title with a stale build or competing generators straight
        // to a store skips the one warning the user needs before playing.
        bool stop=ReviewBeforePlay(g,review,direct);
        var item=new PlayItem{Summary=result,Game=g,Row=row,Name=g.Name,Platform=g.Platform,Key=row==null?PlayShelf.Key(g):row.Key,
            Build=row!=null?row.Build:g.Install==null?null:g.Install.Key,Title=result.Title,Detail=result.Detail,
            Review=review,First=result.Group==SetupGroup.Play,Configured=result.Group==SetupGroup.Configured,
            Picker=picker,Direct=direct,CanLaunch=allowed&&!stop,
            Action=stop?"Review":direct?"Play":allowed?"Open":"Setup"};
        if(item.CanLaunch&&!direct)item.Detail="Choose this title in "+picker+". "+item.Detail;
        item.Queue=HealthEntry.QueueText(note,row!=null?row.Waiting:note!=null&&note.Until>DateTime.UtcNow);
        if(item.Queue!=""){
            item.QueueReason=note.Detail;
            item.QueueDetail=item.Detail.Contains(note.Detail)?item.Detail:item.Detail+" "+note.Detail;
            item.QueueHelp=(item.Queue==item.Title?"":item.Title+"   ·   ")+item.Queue+"   ·   "+item.QueueDetail;
        }
        item.Suggestion=Guidance(result,item.Queue!="");
        if(item.Suggestion!=null&&item.Suggestion.CardReason!=null)
            item.Detail=item.Suggestion.Reason+" "+item.Suggestion.Impact;
        item.Installation=installation??"";
        item.Index(state,row==null?null:row.Search);
        if(row!=null)row.Search=item.Search;
        return item;
    }
    List<PlayItem> HomeItems(List<PlayRow> rows){
        var all=new List<PlayItem>(games.Count+1);
        var labels=InstallationLabels(games);
        for(int i=0;i<games.Count;i++){
            var game=games[i];
            var prior=i<rows.Count?rows[i]:null;
            var row=prior!=null&&prior.Matches(game,steamWatch)?prior:new PlayRow(this,game,steamWatch,prior);
            if(i<rows.Count)rows[i]=row;else rows.Add(row);
            if(SetupResult.Include(game)){
                string label;
                labels.TryGetValue(game,out label);
                all.Add(DescribePlay(game,row.Notice,shelf,launcherApps,row,label));
            }
        }
        if(rows.Count>games.Count)rows.RemoveRange(games.Count,rows.Count-games.Count);
        if(shotAvailable){
            var entry=new PlayItem{Key=PlayShelf.LongshotKey,Name="Longshot",Platform="Longshot Launcher",
                CanLaunch=!shotOpen&&!shotQueued,Direct=shotReady&&!shotQueued,Action=shotOpen||shotQueued?"Status":shotReady?"Play":"Open",
                Title=shotQueued?"Change queued":shotOpen?"Game running":shotReady?"Launch available":"Launcher",
                Detail=shotStatus,Review=!shotOpen&&!shotReady};
            entry.Index(shelf);all.Add(entry);
        }
        return all.OrderByDescending(x=>x.Pinned).ThenByDescending(x=>x.Last)
            .ThenByDescending(x=>x.Special).ThenByDescending(x=>x.CanLaunch)
            .ThenByDescending(x=>x.Game!=null&&UsableEncore(x.Game))
            .ThenByDescending(x=>x.Configured).ThenBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase).ToList();
    }
    static bool HomeMatch(PlayItem item,int group){
        return group==0||group==1&&item.Pinned||group==2&&item.Last>0||group==3&&item.First||
            group==4&&item.Review||group==5&&item.CanLaunch&&item.Direct||group==6&&item.Suggestion!=null;
    }
    // A background launch check can outlive a preference or health change.
    // Play and Health both recheck the setup before handing off to a store.
    static bool PlayDispatchAllowed(Game game,string key,string build,InstallWatch watch,bool direct){
        if(key!=PlayShelf.Key(game)||build!=(game.Install==null?null:game.Install.Key))return false;
        var notice=watch==null||build==null?null:watch.Notice(build);
        bool review=SetupResult.Describe(game,Hardware.Current,notice).Group==SetupGroup.Review;
        return !ReviewBeforePlay(game,review,direct)&&
            (direct?GamePlay.Route(game)!=null:LaunchPadApps.Picker(game)!=null);
    }
    void PlayAction(PlayItem item){
        if(page!=PlayPage||diskStopped||busy||checkingLaunch)return;
        if(item.Held){Notify("Setup changed. Select Refresh setup in the spotlight before playing.");return;}
        if(item.CanLaunch&&LaunchHeld(item.Key,item.Build))return;
        if(item.Special){
            if(!item.CanLaunch||!shotAvailable||shotOpen||shotQueued){Navigate(1);return;}
            if(item.Direct!=shotReady){Notify("Longshot changed. Check the refreshed launch option.");return;}
            RunLongshot(!shotReady);return;
        }
        var g=item.Game;
        string label;
        InstallationLabels(games).TryGetValue(g,out label);
        if(!games.Contains(g)||item.Installation!=(label??"")||item.Key!=PlayShelf.Key(g)||(g.Install==null?null:g.Install.Key)!=item.Build){
            Notify("Installation changed. Refresh your library.");return;
        }
        if(item.CanLaunch&&item.Row!=null&&!item.Row.Matches(g,steamWatch)){
            Notify("Setup changed. Check the updated action before playing.");return;
        }
        var now=DescribePlay(g,steamWatch==null||item.Build==null?null:steamWatch.Notice(item.Build),shelf,launcherApps,item.Row);
        if(!item.CanLaunch||!now.CanLaunch||item.Direct!=now.Direct||item.Picker!=now.Picker){ShowGame(g,SetupTab);return;}
        if(item.Direct)PlayGame(g);
        else OpenApp(new KeyValuePair<string,string>(item.Picker,launcherApps[item.Picker]),g);
    }
    static TextBlock OneLine(string value,double size,Brush color,bool bold=false){
        var label=Txt(value,size,color,bold);
        label.TextWrapping=TextWrapping.NoWrap;label.TextTrimming=TextTrimming.CharacterEllipsis;
        label.ToolTip=value;
        return label;
    }
    // Stores can finish fetching covers after a game appears. Retry a miss
    // only while displayed, with increasing delays and a fixed request budget.
    sealed class PlayCover {
        readonly Game game;
        readonly Border target;
        readonly bool hero,small;
        readonly string exe;
        readonly PlayRow row;
        DateTime next;
        int attempts;
        bool painted;
        internal PlayCover(PlayItem item,Border panel,bool banner,bool shelfArt=false){
            game=item.Game;row=item.Row;target=panel;hero=banner;small=shelfArt;
            exe=game==null?null:game.Exe;
            target.Background=Illustrate(item.Name,!hero);
            if((!hero||shelfArt)&&game!=null&&!String.IsNullOrEmpty(item.Name)){
                var fallback=Stack();fallback.VerticalAlignment=VerticalAlignment.Center;
                var mark=Put(fallback,Txt(System.Globalization.StringInfo.GetNextTextElement(item.Name).ToUpperInvariant(),28,White,true));
                mark.HorizontalAlignment=HorizontalAlignment.Center;
                var label=Put(fallback,Txt("NO COVER",10,White,true));label.HorizontalAlignment=HorizontalAlignment.Center;
                target.Child=fallback;target.ToolTip="No cover loaded. Choose artwork in Game setup.";
            }
        }
        internal bool Changed {get{return game!=null&&(exe!=game.Exe||row!=null&&!row.SameIdentity(game));}}
        bool Allowed {get{return game!=null&&!game.Ambiguous&&(!game.Incomplete||game.Launcher==null&&game.SteamBase!=null&&game.AppId!=null&&game.AppId==game.Info.Id&&(game.Install==null||game.AppId==game.Install.Id))&&!Changed;}}
        void Paint(ImageSource image){
            if(image==null||!Allowed)return;
            painted=true;target.Child=null;target.Background=new ImageBrush(image){Stretch=image.Width>=80&&(hero||image.Width<=image.Height)?Stretch.UniformToFill:Stretch.Uniform};
            target.ToolTip=image.Width<80?"Application icon":null;
        }
        internal void Refresh(DateTime now,Func<Game,bool,Action<ImageSource>,ImageSource> read){
            if(painted||attempts>=4||now<next||!Allowed)return;
            next=now.AddSeconds(25<<attempts++);
            Paint(small?GameArt.Read(game,true,Paint,true,true):read(game,hero,Paint));
        }
    }
    static readonly Func<Game,bool,Action<ImageSource>,ImageSource> readCover=GameArt.ReadForPlay;
    Button HomeButton(string text,string icon,Action action,string tip,bool strong=false){
        var b=Btn(text,icon,action,strong,false,tip);
        b.Padding=new Thickness(12,6,12,6);b.MinHeight=32;
        AutomationProperties.SetName(b,tip);return b;
    }
    sealed class AppChoice {
        internal Button Button;
        internal SearchKey Search;
        internal string Name;
        internal bool Compact;
    }
    static AppChoice FirstApp(List<AppChoice> choices,string query){
        var terms=new Terms(query);
        var shown=choices.Where(c=>c.Button.Visibility==Visibility.Visible);
        string target=terms.LichiiTarget();
        if(target!=null)return shown.FirstOrDefault(c=>c.Name==target);
        return shown.FirstOrDefault(c=>terms.Exact(c.Name)||terms.Exact("Open "+c.Name))??shown.FirstOrDefault();
    }
    bool ActiveAppButton(Button button){
        return page==PlayPage&&!resultsOpen&&playApps!=null&&playApps.Parent==globalBody&&
            button.Parent==playApps&&button.Visibility==Visibility.Visible;
    }
    static string StandardAppLabel(string name){
        return name=="Lichii"||name==LaunchPadApps.HomeMenu?name+" · Standard":name;
    }
    string StandardLichiiPath(){
        string path;
        if(!launcherApps.TryGetValue("Lichii",out path)||String.IsNullOrWhiteSpace(path))
            launcherApps.TryGetValue(LaunchPadApps.HomeMenu,out path);
        return path;
    }
    // The selected package is a launch hint only. The launcher resolves and
    // checks it again before starting any game, even if this cache is fresh.
    string fourSummary;
    TextBlock fourHomeSummary;
    Action fourTraySummary;
    int fourSummaryRevision;
    bool fourSummaryPending;
    DateTime fourSummaryDue;
    string FourSummaryLabel {get{return "Lichii 4×   ·   "+(fourSummary??"Checking library and build…");}}
    void DisplayFourSummary(){
        if(IsDisposed||Disposing)return;
        if(page==PlayPage&&!resultsOpen&&fourHomeSummary!=null&&globalBody.IsAncestorOf(fourHomeSummary)){
            fourHomeSummary.Text=FourSummaryLabel;
            fourHomeSummary.ToolTip=FourSummaryLabel;
        }
        if(fourTraySummary!=null)fourTraySummary();
    }
    void InvalidateFourSummary(){
        fourSummaryRevision++;
        fourSummary=null;fourSummaryDue=default(DateTime);
        DisplayFourSummary();
    }
    bool CanReadFourSummary(){
        return !IsDisposed&&!Disposing&&!diskStopped&&!busy&&!checkingLaunch&&!fourRepairing&&
            !fourOpening&&!fourPicking&&!fourChecking&&ReportAvailable(RendererMonitor.Portable);
    }
    void ReadFourSummary(Action<Action<string,Exception>> preview=null){
        // An offscreen preview may only supply a fake completion, while the
        // application always resolves the selected local package itself.
        if(homePreview&&preview==null||!homePreview&&preview!=null)return;
        if(fourSummaryPending||DateTime.UtcNow<fourSummaryDue||!CanReadFourSummary())return;
        int revision=fourSummaryRevision;
        fourSummaryPending=true;
        Action<string,Exception> complete=(text,error)=>{
            fourSummaryPending=false;
            if(IsDisposed||Disposing||diskStopped)return;
            if(error!=null&&Game.DiskFault(error)){HaltMonitoring();return;}
            if(revision!=fourSummaryRevision||!CanReadFourSummary())return;
            fourSummary=error==null&&!String.IsNullOrWhiteSpace(text)?text:"Check library and build in Launchers";
            fourSummaryDue=DateTime.UtcNow.AddSeconds(45);
            DisplayFourSummary();
        };
        if(homePreview){preview(complete);return;}
        string stockPath=StandardLichiiPath();
        var worker=new System.ComponentModel.BackgroundWorker();
        worker.DoWork+=delegate(object sender,System.ComponentModel.DoWorkEventArgs e){
            var plan=RendererFG.CurrentPorts();
            string app=AppDomain.CurrentDomain.BaseDirectory;
            string notice=Directory.Exists(Path.Combine(app,"Lichii-715-Direct"))?
                RendererFG.DirectNotice(Path.GetFullPath(Path.Combine(app,@"..\work\Lichii-3080-lab\maintenance.jsonl"))):"";
            e.Result=plan.LaunchSummary(!plan.Separate&&RendererFG.StockProbe.Read(stockPath).DifferentProfile)+notice;
        };
        worker.RunWorkerCompleted+=(sender,e)=>complete(e.Error==null?(string)e.Result:null,e.Error);
        worker.RunWorkerAsync();
    }
    void ShowFourLibraryOptions(){
        if(!AllowTrayPortable()||finder!=null)return;
        if(page!=1){
            if(homePreview)return;
            Navigate(1);
        }
        if(page!=1||!AllowTrayPortable())return;
        if(fourLibrary!=null&&globalBody.IsAncestorOf(fourLibrary)){
            RevealLauncher(fourLibrary);
        }else if(fourHelp!=null&&globalBody.IsAncestorOf(fourHelp)){
            fourHelp.Focusable=true;
            RevealLauncher(fourHelp);
            Notify("No other Lichii 4× library is available. Check the current build in Launchers.");
        }
    }
    Button PinButton(PlayItem item){
        var b=HomeButton("",item.Pinned?"\uE735":"\uE734",()=>{featured=item.Key;Pin(item.Key);},
            (item.Pinned?"Unpin ":"Pin ")+item.ActionName);
        b.Padding=new Thickness(8,4,8,4);b.Foreground=item.Pinned?Amber:Muted;b.Background=ClearBrush;
        ShowPart(b,item.Key!=null);return b;
    }
    // Retain only the visible page. A result moving up in Recent or surviving
    // another search character keeps its artwork and control identities.
    sealed class PlayTile {
        internal PlayItem Item;
        internal FrameworkElement Frame;
        internal Button Preview;
        internal Action Update;
        internal PlayCover Cover;
        internal bool Fits(PlayItem next){
            return !Cover.Changed&&Item.Game==next.Game&&Item.Key==next.Key&&Item.Build==next.Build&&
                Item.Name==next.Name&&Item.Platform==next.Platform&&Item.Installation==next.Installation&&Item.Pinned==next.Pinned&&
                Item.Direct==next.Direct&&Item.CanLaunch==next.CanLaunch&&Item.Action==next.Action&&
                Item.Review==next.Review&&Item.Configured==next.Configured;
        }
    }
    PlayTile PlayCard(PlayItem item,Action<PlayItem> choose){
        var game=item.Game;
        var card=Stack();
        var row=new DockPanel();
        var frame=Box(row,0,Surface,14);
        frame.BorderBrush=LineColor;frame.BorderThickness=new Thickness(1);
        var tile=new PlayTile{Item=item,Frame=frame};
        frame.Margin=new Thickness(5);
        Action highlight=()=>frame.BorderBrush=frame.IsKeyboardFocusWithin?Purple:
            frame.IsMouseOver?InkBrush("#78739E"):LineColor;
        frame.MouseEnter+=delegate{highlight();};
        frame.MouseLeave+=delegate{highlight();};
        frame.IsKeyboardFocusWithinChanged+=delegate{highlight();};
        bool slim=denseHome||shortHome;
        double artWidth=slim?(denseHome?70:94):Double.NaN;
        var art=new Border{Width=artWidth,CornerRadius=slim?new CornerRadius(13,0,0,13):new CornerRadius(13,13,0,0),
            MinHeight=slim?126:112};
        tile.Cover=new PlayCover(item,art,!slim,!slim);
        var select=new Button{Content=art,Width=artWidth,HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch,
            VerticalAlignment=VerticalAlignment.Stretch,Padding=new Thickness(0),Background=ClearBrush,BorderThickness=new Thickness(0),ToolTip="Show "+item.Name};
        tile.Preview=select;
        AutomationProperties.SetName(select,"Show "+item.ActionName);
        if(item.Installation!="")select.ToolTip=item.ActionName+"   ·   "+game.Root;
        var top=new Grid();
        DockPanel.SetDock(top,slim?System.Windows.Controls.Dock.Left:System.Windows.Controls.Dock.Top);
        Put(row,top);Put(top,select);
        select.Click+=delegate{if(ActivePlayButton(select))choose(tile.Item);};
        Put(row,card);card.VerticalAlignment=VerticalAlignment.Center;
        card.Margin=slim?new Thickness(12,8,10,8):new Thickness(14,10,14,12);
        var platform=OneLine(item.Platform.ToUpperInvariant()+item.Installation,11,slim?Muted:White,true);
        platform.ToolTip=item.ActionName;
        var pin=PinButton(item);
        if(slim){Put(card,platform);Gap(card,3);}
        else{
            var badge=Box(platform,0,InkBrush("#E510111C"),7);
            badge.Padding=new Thickness(8,4,8,4);badge.VerticalAlignment=VerticalAlignment.Center;
            badge.HorizontalAlignment=HorizontalAlignment.Left;badge.IsHitTestVisible=false;
            pin.Background=InkBrush("#E510111C");
            var line=Put(top,Pair(badge,pin));line.Margin=new Thickness(9,8,9,0);
            line.VerticalAlignment=VerticalAlignment.Top;
        }
        var name=Put(card,Txt(item.Name,slim?15:18,White,true));
        name.TextTrimming=TextTrimming.CharacterEllipsis;name.MaxHeight=slim?21:25;name.ToolTip=item.ActionName;
        Gap(card,3);
        var state=Put(card,OneLine(item.Title,12,item.Review?Amber:Muted));
        state.ToolTip=item.Detail;var output=OutputLink(card,tile);Gap(card,slim?3:6);
        var actions=Stack(true);
        Button start=null;
        start=Put(actions,HomeButton(item.Action,item.CanLaunch&&item.Direct?"\uE768":item.CanLaunch?"\uE8A7":null,
            ()=>{if(ActivePlayButton(start))PlayAction(tile.Item);},item.Action+" "+item.ActionName));
        var more=Put(actions,HomeButton("","\uE713",()=>{if(tile.Item.Special)Navigate(1);else ShowGame(game,SetupTab);},"Setup for "+item.ActionName));
        more.Padding=new Thickness(8,4,8,4);more.Background=ClearBrush;more.Foreground=Muted;
        if(slim)Put(card,Pair(actions,pin));
        else{
            actions.Children.Remove(more);actions.Children.Remove(start);
            start.Background=InkBrush("#353154");start.Foreground=White;
            Put(card,Pair(start,more));
        }
        tile.Update=delegate{
            var live=tile.Item;
            output();
            bool launched=Playing(live.Key,live.Build);
            var ticket=timeline.Request(live.Key);
            start.IsEnabled=!live.Held&&(!live.CanLaunch||!launched&&ticket==null);
            bool queue=live.Queue!=""&&!live.Review&&!live.First;
            state.Text=live.Held?"Setup changed":launched?"In game":ticket!=null?ticket.Title:queue?live.Queue:live.Special?live.Title:RouteLabel(live.Summary);
            if(!live.Held&&!launched&&ticket==null&&!queue&&live.Suggestion!=null){
                // Pair the specific cause with the existing action link.
                if(live.Suggestion.CardReason!=null)state.Text=live.Suggestion.CardReason;
                else if(live.Suggestion.Action==state.Text)state.Text=live.Suggestion.Confidence;
            }
            state.Foreground=live.Held||ticket!=null&&ticket.Attention||live.Review?Amber:launched?Green:Muted;
            state.ToolTip=live.Held?"Refresh the setup from the spotlight.":ticket!=null?ticket.Help:
                live.Queue==""?live.Detail:live.QueueHelp;
            AutomationProperties.SetItemStatus(start,state.Text);
            AutomationProperties.SetHelpText(start,(string)state.ToolTip);
            AutomationProperties.SetHelpText(select,(string)state.ToolTip);
        };
        return tile;
    }
    TextBlock FeatureGame(Panel parent,PlayItem item,out PlayCover cover){
        var layout=Columns(1.82,1);
        Put(parent,layout);
        var hero=new Grid();
        var art=Put(hero,new Border{CornerRadius=new CornerRadius(16)});
        cover=new PlayCover(item,art,true);
        if(!item.Held)cover.Refresh(DateTime.UtcNow,readCover);
        Grid.SetColumnSpan(hero,2);Put(layout,hero);
        var shade=(LinearGradientBrush)Gradient("#FC0D0D1A","#300A0A19");
        shade.GradientStops.Add(new GradientStop(((SolidColorBrush)InkBrush("#DF10101D")).Color,.31));
        shade.GradientStops.Add(new GradientStop(((SolidColorBrush)InkBrush("#440C091A")).Color,.66));
        Put(hero,new Border{CornerRadius=new CornerRadius(16),Background=shade});
        var content=Put(layout,Stack());
        content.Margin=shortHome?new Thickness(18,9,16,9):new Thickness(28,22,22,24);
        var focused=timeline.Find(item.Key,item.Build);
        var ticket=timeline.Request(item.Key);
        bool pending=ticket!=null;
        bool recent=Playing(item.Key,item.Build);
        string caption=pending&&ticket.Attention?"CHECK LAUNCH":pending?"LAUNCH SENT":recent?"IN GAME":
            item.Last>0?"PLAY AGAIN":item.Pinned?"PINNED":"SPOTLIGHT";
        var head=Stack(true);
        Put(head,Txt(caption,11,pending&&ticket.Attention?Amber:Green,true));Put(head,Txt("    /    "+item.Platform+item.Installation,12,White,true));
        Put(content,Pair(head,PinButton(item)));Gap(content,shortHome?0:6);
        Put(content,OneLine(item.Name,shortHome?22:item.Name.Length>26?25:32,White,true));Gap(content,shortHome?0:5);
        if(!shortHome){
            string subtitle=item.Special?item.Title:item.Game.ManualStatus!=""?item.Game.ManualStatus:
                item.Review?"Launch held for review":item.Direct?"Launch via "+item.Platform:
                item.CanLaunch?"Choose in launcher":"Setup required";
            Put(content,OneLine(subtitle,14,item.Review?Amber:White));
        }
        Gap(content,shortHome?7:20);
        var buttons=Put(content,new WrapPanel());
        Button play=null;
        play=Put(buttons,HomeButton(recent?"In game":pending&&ticket.Attention?"On hold":pending?"Sent":item.Action,item.CanLaunch&&item.Direct?"\uE768":"\uE8A7",
            ()=>{if(!gridOnly&&ActivePlayButton(play))PlayAction(item);},item.Action+" "+item.ActionName,true));
        play.IsEnabled=!item.Held&&!recent&&!pending;play.Padding=shortHome?new Thickness(19,9,19,9):new Thickness(27,10,27,10);
        play.FontSize=shortHome?13:15;
        if(item.Held||pending)AutomationProperties.SetItemStatus(play,item.Held?"Setup changed":ticket.Title);
        var opts=Put(buttons,HomeButton(item.Special?"Launchers":"Game setup","\uE713",()=>{if(item.Special)Navigate(1);else ShowGame(item.Game,SetupTab);},"Review "+item.ActionName));
        opts.Margin=new Thickness(9,0,0,0);
        if(!item.Special&&UsableEncore(item.Game)){
            var perf=Put(buttons,HomeButton("Report","\uE9D9",()=>ShowGame(item.Game,3),"Session report for "+item.Name));
            perf.Margin=new Thickness(9,0,0,0);
        }

        var box=Stack();
        var panel=Put(layout,Box(box,shortHome?10:16,InkBrush("#DE161527"),12));Grid.SetColumn(panel,1);
        panel.Margin=shortHome?new Thickness(0,7,7,7):new Thickness(0,14,14,14);
        panel.BorderBrush=InkBrush("#40CCEFFF");panel.BorderThickness=new Thickness(1);
        bool launcherOnly=item.Special&&recent&&!pending&&(!Hardware.Current.Legacy||focused!=null&&focused.CounterUnavailable);
        bool measured=!launcherOnly&&!pending&&!item.Review&&focused!=null&&!String.IsNullOrEmpty(focused.Headline)&&
            (item.Special||UsableEncore(item.Game));
        bool collecting=!launcherOnly&&!pending&&!measured&&!item.Review&&recent&&(item.Special||UsableEncore(item.Game));
        var latest=item.Special?null:Latest(item.Game);
        bool helper=latest!=null&&DateTime.UtcNow-latest.Seen<TimeSpan.FromSeconds(12);
        bool queued=item.Queue!=""&&!item.Held&&!pending&&!recent&&!measured&&!item.First&&!helper&&
            (!item.Review||item.Title==item.Queue);
        string label=item.Held?"CHECK SETUP":queued?"GAME WATCH":measured?"LAST SAMPLE    /    "+focused.Sampled.ToLocalTime().ToString(focused.Sampled.ToLocalTime().Date==DateTime.Today?"T":"g"):
            collecting?"PERFORMANCE":pending?"LAUNCH CHECK":item.Review?"NEEDS ATTENTION":item.Special?"LONGSHOT":item.First?"NEXT STEP":"GAME SETUP";
        var advice=!item.Held&&!pending&&!recent&&!measured&&!collecting&&!queued&&!helper?item.Suggestion:null;
        bool nativeChoice=!item.Special&&!item.Review&&!item.Held&&!pending&&!recent&&!measured&&!queued&&!helper&&
            item.Game.SavedChoice==ScalingChoice.PreferGame&&item.Game.Scaling==null;
        if(nativeChoice)label="SAVED CHOICE";
        else if(advice!=null)label=advice.Confidence.ToUpperInvariant();
        else if(!item.Special&&!pending&&!recent&&!item.Held&&!measured&&!queued&&!helper&&item.Configured)label="SAVED SETUP";
        Put(box,Txt(label,11,item.Review?Amber:Purple,true));Gap(box,shortHome?4:10);
        string text=measured?focused.Headline:pending?"Sent at "+ticket.Sent.ToLocalTime().ToString("T"):item.Title;
        string desc=measured?focused.Detail:pending?ticket.Phase==LaunchPhase.Store?ticket.Help:
            ticket.Phase==LaunchPhase.Changed?"Refresh with F5 before playing again.":
            ticket.CanDismiss?"Checking again never relaunches. Dismiss unlocks Play.":
            "Looking for "+Path.GetFileName(ticket.Renderer)+" in the foreground.":item.Detail;
        if(queued){
            text=item.Queue;desc=item.QueueDetail;
        }else if(launcherOnly){
            text="Launcher session";desc=Longshot.CounterHelp;
        }else if(collecting){
            text="Waiting for a sample";
            desc=focused!=null&&focused.ReadingNote!=null?focused.ReadingNote:item.Special?
                "Waiting for fresh Longshot renderer counters.":"Keep the game in focus for about 40 seconds. FrameDeck checks automatically.";
        }else if(!pending&&!measured&&!item.Review&&helper){
            text="LSFG status";desc=(latest.Message??"Waiting for the helper.")+"  Generated frames unconfirmed.";
        }
        if(advice!=null){
            // For a blocked launch preserve the actual diagnostic verbatim.
            // The link carries the action separately from the reason.
            text=item.Review?(advice.CardReason??item.Title):advice.Action;
            desc=item.Review&&!item.Game.Incomplete?item.Detail:advice.Reason+" "+advice.Impact;
        }
        else if(!item.Special&&!item.Held&&!pending&&!recent&&!measured&&!collecting&&!queued&&!helper&&item.Configured){
            text=item.Title;
            desc=RouteFor(item.Summary)==Coverage.External?"External optical flow. Capture and output are unknown until checked in motion.":"Saved settings only. No current output measurement.";
        }
        if(item.Summary!=null&&item.Summary.Finding==SetupFinding.Unverified&&advice==null&&!item.Held&&
            !pending&&!recent&&!collecting&&!measured&&!queued&&!helper&&!item.Configured)
            desc="Output unknown. Check the game’s graphics menu before adding optical-flow FG.";
        if(nativeChoice){
            text="Use in-game controls";
            desc="FrameDeck will leave automatic LSFG off for this game. Output is unverified.";
        }
        if(item.Held){text="Setup changed";desc="Refresh to see the latest setup. This won’t launch a game.";}
        var top=Put(box,Txt(text,shortHome?15:17,White,true));top.MaxHeight=shortHome?22:48;top.TextTrimming=TextTrimming.CharacterEllipsis;top.ToolTip=text;
        Gap(box,6);
        var note=Put(box,Txt(desc,13,Muted));note.ToolTip=desc;note.MaxHeight=shortHome?54:87;note.TextTrimming=TextTrimming.CharacterEllipsis;
        Gap(box,8);
        bool prior=advice==null&&!launcherOnly&&!pending&&!item.Review&&journal.Runs.Any(x=>x.GameKey==item.Key);
        bool progress=recent&&!launcherOnly&&!pending&&!item.Review&&(item.Special||UsableEncore(item.Game));
        bool held=item.Held;
        string link=held?"Refresh setup":queued?"Watch queue":prior?"Compare sessions":progress?"Session status":
            item.Special?"Launcher details":measured?"Performance":advice!=null?item.Game.RecompListing?"View launchers":item.Game.Deferred?"Manage libraries":item.Review&&advice.Action!=item.Title?advice.Action:"Review setup":"View details";
        var go=Put(box,Btn(link+"  ›",null,()=>{
            if(held)RefreshPlaySetup();
            else if(queued)OpenHealthGroup(QueueGroup,item.Game);
            else if(prior||progress)OpenResults(item.Key);
            else if(item.Special)Navigate(1);
            else if(advice!=null&&item.Game.RecompListing)Navigate(1);
            else if(advice!=null&&item.Game.Deferred)ChooseDrives();
            else ShowGame(item.Game,advice==null?0:SetupTab);
        },false,true));
        if(advice!=null){go.ToolTip=advice.Help;AutomationProperties.SetHelpText(go,advice.Help);}
        if(held||queued)AutomationProperties.SetName(go,link+" for "+item.Name);
        else if(prior)AutomationProperties.SetName(go,"Compare sessions for "+item.Name);
        else if(progress)AutomationProperties.SetName(go,"Session status for "+item.Name);
        go.Foreground=Purple;go.MinHeight=24;go.Padding=new Thickness(0);go.HorizontalAlignment=HorizontalAlignment.Left;
        return item.Special&&!pending&&!measured&&!collecting&&!launcherOnly&&!item.Held?note:null;
    }
    bool refreshRequested;
    void RefreshPlaySetup(){
        if(page!=PlayPage||resultsOpen||busy||diskStopped||checkingLaunch||refreshHome==null)return;
        refreshRequested=true;
        try{refreshHome();}
        finally{refreshRequested=false;}
        if(homeSearch!=null)homeSearch.Focus();
    }
    bool expandPlayCoverage;
    // Focus can move from search to a card, or to the opposite arrow at a
    // page boundary, before the user releases the original activation key.
    static bool ConsumePlayRepeat(Key key,bool repeat,bool inSearch){
        return repeat&&(key==Key.Enter||key==Key.Space&&!inSearch);
    }
    static void GuardPlayRepeat(object sender,KeyEventArgs e){
        if(ConsumePlayRepeat(e.Key,e.IsRepeat,sender is TextBox))e.Handled=true;
    }
    bool ActivePlayButton(Button button){
        return page==PlayPage&&!resultsOpen&&!busy&&!checkingLaunch&&!diskStopped&&
            button!=null&&button.IsEnabled&&button.Visibility==Visibility.Visible&&globalBody.IsAncestorOf(button);
    }
    static PlayTile PreviewTarget(List<PlayTile> tiles,int slot){
        return slot<0||tiles.Count==0?null:tiles[Math.Min(slot,tiles.Count-1)];
    }
    static int PlayPageStep(Key key,System.Windows.Input.ModifierKeys modifiers){
        if(modifiers!=System.Windows.Input.ModifierKeys.None)return 0;
        return key==Key.PageDown?1:key==Key.PageUp?-1:0;
    }
    internal static int ShelfColumns(double width,bool dense){
        return Math.Max(1,Math.Min(dense?5:4,(int)(width/(dense?258:310))));
    }
    void PlayHome(){PlayHome(null);}
    void PlayHome(Func<bool> interacting){
        globalBody.Children.Clear();refreshHome=null;homeSearch=null;playApps=null;
        fourHomeSummary=null;
        playReadings=null;playReadingUntil=default(DateTime);
        paintScan=null;
        if(busy&&activeScan!=null){DrawScan(activeScan);return;}
        // The first paint precedes Shown. Never build the first-run welcome
        // page or probe optional launchers when a watched scan is underway.
        if(startupCatalog!=null&&!diskStopped&&!inventoryLoaded){
            activeScan=startupCatalog.Progress;
            GameArt.Configure(steamWatch.Drives,HaltMonitoring);
            DrawScan(activeScan);return;
        }
        if(busy||diskStopped||!inventoryLoaded&&!resultsOpen){
            if(lastScan!=null&&lastScan.Failed&&!busy)Put(globalBody,ScanReport()).HorizontalAlignment=HorizontalAlignment.Left;
            Gap(globalBody,22);
            Put(globalBody,Txt(busy?"Finding your games":diskStopped?"Monitoring paused":"Welcome to FrameDeck",29,White,true));
            Gap(globalBody,8);
            Put(globalBody,Txt(busy?"Reading your game library and matching available launchers…":
                diskStopped?"A drive reported an error. Check the affected drive before resuming.":"Choose where to look for games.",15,Muted));
            if(!busy){
                Gap(globalBody);var choices=Put(globalBody,new WrapPanel());
                Put(choices,Btn("Manage libraries","\uEDA2",ChooseDrives,true));
                if(!diskStopped){
                    var launchersLink=Put(choices,Btn("Launchers","\uECAA",()=>Navigate(1)));
                    launchersLink.Margin=new Thickness(10,0,0,0);
                    var historyLink=Put(choices,Btn("Sessions","\uE9D9",()=>OpenResults(null)));
                    historyLink.Margin=new Thickness(10,0,0,0);
                    Gap(globalBody);
                    Put(globalBody,Txt("Sessions can compare local CSV captures before you add a library.",14,Muted));
                    if(ReportAvailable(RendererMonitor.Portable)){
                        Gap(globalBody,18);
                        var portable=Put(globalBody,Stack());
                        var welcomeGpu=Hardware.Current;
                        Put(portable,CopyBlock("Lichii 4×",RendererFG.SupportsFour(welcomeGpu)?
                            "This experimental mod can use optical flow. DLSS upscaling is separate. Check real and generated FPS while playing.":
                            RendererFG.FourAdvice(welcomeGpu)));
                        fourHomeSummary=Put(portable,OneLine(FourSummaryLabel,13,Muted,true));
                        ReadFourSummary();
                        Gap(portable,10);
                        var options=Put(portable,new WrapPanel());
                        Func<bool> currentWelcome=()=>page==PlayPage&&!resultsOpen&&!inventoryLoaded&&
                            portable.Parent==globalBody&&!busy&&!checkingLaunch&&!diskStopped;
                        if(RendererFG.OfferFour(welcomeGpu))Put(options,Btn("Open Lichii 4×","\uE768",()=>{if(currentWelcome())OpenLichiiFour();}));
                        Put(options,Btn(LaunchPadApps.LibraryOptions,null,()=>{
                            if(currentWelcome())ShowFourLibraryOptions();
                        })).Margin=new Thickness(10,0,0,0);
                        var report=Put(options,Btn("Renderer report",null,()=>{
                            if(currentWelcome())ShowReport(RendererMonitor.Portable);
                        }));
                        report.Margin=new Thickness(10,0,0,0);
                        AutomationProperties.SetName(report,"View Lichii 4× renderer report");
                    }
                }
            }
            return;
        }
        LoadShelf();if(diskStopped)return;
        shortHome=view.ActualHeight>0&&view.ActualHeight<685;
        if(resultsOpen){DrawResults();return;}
        if(!homePreview&&!preparedPlay){ReadApps(false);ProbeLongshot();}
        var scroller=Get<ScrollViewer>("globalPage");
        var statusBar=Stack(true);
        Put(statusBar,Txt("Play",26,White,true));
        var number=Put(statusBar,Txt("",14,Muted));number.Margin=new Thickness(12,4,0,0);
        var tools=new WrapPanel();
        var history=Put(tools,Btn("Sessions","\uE9D9",()=>OpenResults(null)));
        history.Padding=new Thickness(11,6,11,6);
        int destination=-1;
        var status=Put(tools,Btn("",null,()=>OpenHealthGroup(destination),false,true));
        status.Padding=new Thickness(10,5,10,5);
        var watchLink=Put(tools,Btn(steamWatch!=null?"Game watch":"Watch off","\uE713",()=>OpenSettings(0),false,true));
        watchLink.Foreground=steamWatch==null?Muted:Green;
        Button menu=null;
        menu=Put(tools,Btn("","\uE712",()=>{
            ActionsMenu(menu,new[]{
                Entry("Manage libraries",ChooseDrives),
                Entry(LightMode()?"Prepare Play when idle at sign-in":"Load Play on first open at sign-in",TogglePreparation),
                Entry("Clear recent games",()=>ClearPlay(false)),
                Entry(shelf.Remember?"Stop remembering games…":"Remember recent games",()=>{
                    if(!shelf.Remember||Ask("Stop collecting recent games and clear recent entries, performance summaries and the in-memory CSV set? Pinned titles stay in place.","Stop remembering games"))ClearPlay(true);
                })
            });
        },false,true,"Play preferences"));
        if(lastScan!=null){
            var report=Put(tools,ScanReport());
            if(shortHome){
                report.Content=lastScan.Partial?(object)Txt("Scan notes",12,Amber,true):Glyph("\uE9D9",16,Muted);
                report.Padding=new Thickness(8);
            }
        }
        Put(globalBody,Pair(statusBar,tools));Gap(globalBody,shortHome?6:12);
        var searchRow=Put(globalBody,new DockPanel{Margin=new Thickness(0,0,0,shortHome?8:14)});
        var coverageArea=Stack();
        var updateCoverage=CoverageBar(coverageArea,OpenCoverage,false);
        var toggle=Btn("Coverage","\uE9D2",()=>{
            expandPlayCoverage=!expandPlayCoverage;
            ShowPart(coverageArea,expandPlayCoverage);
        },false,true);
        toggle.ToolTip="See saved routes, manual choices and unverified setups.";
        tools.Children.Insert(1,toggle);
        ShowPart(coverageArea,expandPlayCoverage);
        var caption=Put(coverageArea,Txt("",13,Muted));
        caption.Margin=new Thickness(0,6,0,shortHome?6:12);
        var updateLaunches=LaunchChecks(globalBody);
        var spotlight=Put(globalBody,Stack());spotlight.Margin=new Thickness(0,0,0,shortHome?4:14);
        Put(globalBody,coverageArea);
        var apps=playApps=Put(globalBody,new WrapPanel());
        var selectedLibrary=fourHomeSummary=Put(globalBody,OneLine(FourSummaryLabel,13,Muted,true));
        ShowPart(selectedLibrary,false);
        Gap(globalBody,shortHome?6:14);
        var recentOutput=Put(globalBody,OneLine("",13,Green,true));
        recentOutput.Margin=new Thickness(0,0,0,8);
        ShowPart(recentOutput,false);
        var appChoices=new List<AppChoice>();
        Button expandApps=null;
        bool expanded=false;
        Action<string,Action,string,bool> addApp=delegate(string name,Action open,string description,bool compact){
            bool guide=LaunchPadApps.IsPortable(name)&&!LaunchPadApps.IsSection(name)&&!RendererFG.OfferFour(Hardware.Current);
            string label=guide?"View "+name+" setup":"Open "+name+(name=="Lichii 4×"?"   ·   Experimental":"");
            if(name==LaunchPadApps.LibraryOptions)label=name;
            if(name==LaunchPadApps.PortableGame&&!guide)label="Play a file in Lichii 4×";
            if(LaunchPadApps.IsSection(name))label="View "+name;
            if(guide){
                open=()=>ShowReport(RendererMonitor.Portable);
                description=label;
            }
            // Preserve the old search term without advertising native FG on an RTX 3080.
            string keywords=name==LaunchPadApps.PortableLibrary?" portable dlss fg optical flow":"";
            var choice=new AppChoice{Name=name,Compact=compact,Search=new SearchKey(label+keywords,LaunchPadApps.Aliases(name))};
            choice.Button=Put(apps,HomeButton(guide?name+" setup":StandardAppLabel(name),null,()=>{
                if(ActiveAppButton(choice.Button)&&appChoices.Contains(choice))
                    open();
            },description));
            choice.Button.Margin=new Thickness(0,2,7,2);
            if(!guide&&(name==LaunchPadApps.PortableLibrary||name==LaunchPadApps.PortableGame))
                AllowPortableDrop(choice.Button,()=>ActiveAppButton(choice.Button)&&appChoices.Contains(choice));
            appChoices.Add(choice);
        };
        Func<Terms,int> filterApps=terms=>{
            bool searching=!String.IsNullOrWhiteSpace(homeQuery);
            string target=terms.LichiiTarget();
            int shown=0;
            foreach(var choice in appChoices){
                bool showApp=target!=null?choice.Name==target||
                    target==LaunchPadApps.PortableLibrary&&choice.Name==LaunchPadApps.LibraryOptions:searching?choice.Search.Matches(terms):
                    !LaunchPadApps.IsSection(choice.Name)&&(expanded||choice.Compact);
                ShowPart(choice.Button,showApp);
                if(showApp)shown++;
            }
            ShowPart(selectedLibrary,appChoices.Any(c=>c.Button.Visibility==Visibility.Visible&&
                (LaunchPadApps.IsPortable(c.Name)||c.Name==LaunchPadApps.LibraryOptions)));
            if(expandApps!=null){
                string title=expanded?"Show fewer":"All apps ("+appChoices.Count(c=>!LaunchPadApps.IsSection(c.Name))+")";
                expandApps.Content=title;
                AutomationProperties.SetName(expandApps,expanded?"Collapse launcher shortcuts":"All launcher shortcuts");
                ShowPart(expandApps,!searching&&appChoices.Any(c=>!c.Compact&&!LaunchPadApps.IsSection(c.Name)));
            }
            return searching?shown:0;
        };
        var filters=new WrapPanel();
        var field=new Grid{MinHeight=shortHome?36:43};
        var input=homeSearch=Put(field,new TextBox{Text=homeQuery,FontSize=15,Padding=new Thickness(40,6,40,6),MaxLength=100,
            Background=Surface,Foreground=White,CaretBrush=White,BorderBrush=LineColor,VerticalContentAlignment=VerticalAlignment.Center});
        input.Style=(Style)view.Resources["PlaySearch"];
        AutomationProperties.SetName(input,"Search Play by game, app, platform or status");
        input.ToolTip="Ctrl+Enter focuses a matching app. Enter opens the spotlight game or focuses the grid when the spotlight is hidden.";
        var lens=Put(field,Glyph("\uE721",16,Muted));lens.IsHitTestVisible=false;lens.HorizontalAlignment=HorizontalAlignment.Left;lens.Margin=new Thickness(14,0,0,0);
        var prompt=Put(field,Txt("Search games, apps or settings    ·    Ctrl F",14,Muted));
        prompt.Margin=new Thickness(40,0,0,0);prompt.IsHitTestVisible=false;
        var clear=Put(field,Btn("","\uE711",()=>{input.Clear();input.Focus();},false,true,"Clear Play search"));
        clear.MinHeight=25;clear.Padding=new Thickness(6);clear.HorizontalAlignment=HorizontalAlignment.Right;
        var browse=Stack(true);
        List<PlayItem> items=null;
        Action draw=null;
        // A menu can outlive its Play view. Check ownership before changing
        // the shared filters, not just before redrawing their controls.
        Func<bool> activeBrowse=()=>input==homeSearch&&page==PlayPage&&!resultsOpen&&!diskStopped&&!busy&&!checkingLaunch;
        Action<string,int> browseChanged=(platform,sort)=>{
            if(!activeBrowse())return;
            homeStore=platform;homeOrder=sort;
            homeOffset=0;featured=null;draw();scroller.ScrollToTop();input.Focus();
        };
        Button store=null,order=null;
        store=Put(browse,Btn("",null,()=>{
            if(items==null)return;
            var choices=new List<Tuple<string,Action>>{Entry("All stores   "+items.Count,()=>browseChanged(null,homeOrder))};
            foreach(var storeGroup in items.GroupBy(x=>x.Platform).OrderBy(x=>x.Key)){
                string key=storeGroup.Key;
                choices.Add(Entry(key+"   "+storeGroup.Count(),()=>browseChanged(key,homeOrder)));
            }
            ActionsMenu(store,choices);
        },false,false,"Filter games by store"));
        order=Put(browse,Btn("",null,()=>{
            ActionsMenu(order,PlayOrders.Select((title,i)=>Entry(title,()=>browseChanged(homeStore,i))));
        },false,false,"Sort games"));
        foreach(var control in new[]{store,order}){
            control.Padding=new Thickness(10,5,10,5);control.Margin=new Thickness(0,0,8,0);
            control.MaxWidth=shortHome?112:150;
        }
        AutomationProperties.SetName(store,"Filter games by store");
        AutomationProperties.SetName(order,"Sort games");
        var density=Put(browse,Btn("",denseHome?"\uE80A":"\uE8FD",()=>{
            if(busy||checkingLaunch||page!=PlayPage||homeSearch!=input)return;
            denseHome=!denseHome;PlayHome();homeSearch.Focus();homeSearch.CaretIndex=homeSearch.Text.Length;
        },false,false,denseHome?"Switch to game covers":"Switch to compact game list"));
        density.Margin=new Thickness(0,0,6,0);
        Button fold=null;
        Action updateFold=()=>{
            fold.Content=Glyph(gridOnly?"\uE70D":"\uE70E",15,gridOnly?Purple:White);
            fold.ToolTip=gridOnly?"Show spotlight":"Hide spotlight for more games";
            AutomationProperties.SetName(fold,(string)fold.ToolTip);
            ShowPart(spotlight,!gridOnly&&spotlight.Children.Count!=0);
        };
        fold=Put(browse,Btn("",null,()=>{
            if(busy||checkingLaunch||page!=PlayPage||homeSearch!=input)return;
            gridOnly=!gridOnly;updateFold();scroller.ScrollToTop();
        }));
        fold.MinWidth=36;updateFold();
        DockPanel.SetDock(browse,System.Windows.Controls.Dock.Right);Put(searchRow,browse);Put(searchRow,field);
        browse.Margin=new Thickness(10,0,0,0);
        var pageTools=Stack(true);
        Put(globalBody,Pair(filters,pageTools));Gap(globalBody,8);
        bool outside=false,duplicates=false;
        Action<bool> showAll=reset=>{
            if(!activeBrowse()||!reset&&!outside)return;
            homeGroup=homeOffset=0;homeStore=null;featured=null;
            // Clear raises TextChanged synchronously, which draws the unfiltered page.
            if(reset&&input.Text.Length!=0)input.Clear();else draw();
            scroller.ScrollToTop();input.Focus();
        };
        var otherGroup=Put(globalBody,Btn("Exact title outside this filter   ·   Show in All",null,()=>showAll(false)));
        otherGroup.Margin=new Thickness(0,0,0,8);
        AutomationProperties.SetName(otherGroup,"Reveal exact title in All");
        var pickInstall=Put(globalBody,Txt("Several installations match. Choose a game card below.",13,Muted));
        pickInstall.Margin=new Thickness(0,0,0,8);
        var cards=Put(globalBody,new UniformGrid{Columns=2,Margin=new Thickness(-5,0,-5,0)});
        cards.SizeChanged+=delegate{cards.Columns=ShelfColumns(cards.ActualWidth,denseHome);};
        KeyboardNavigation.SetDirectionalNavigation(cards,KeyboardNavigationMode.Contained);
        cards.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
            if(e.Key==Key.Escape){e.Handled=true;input.Focus();input.SelectAll();}
        };
        var emptyCopy=Stack();
        var emptyTitle=Put(emptyCopy,Txt("No games here",17,White,true));
        var emptyHint=Put(emptyCopy,Txt("",14,Muted));
        Gap(emptyCopy,9);
        var recovery=Put(emptyCopy,new WrapPanel());
        var empty=Put(globalBody,Box(null));
        Func<bool> activeEmpty=()=>activeBrowse()&&empty.Child==emptyCopy;
        Put(recovery,Btn("Reset Play filters",null,()=>{if(activeEmpty())showAll(true);}));
        Put(recovery,Btn("Manage libraries",null,()=>{if(activeEmpty())ChooseDrives();})).Margin=new Thickness(8,0,0,0);
        var appHint=Put(globalBody,Box(CopyBlock("Matching apps above","Choose an app or press Enter to focus the first match. Game filters apply only to games.")));
        var pager=Stack(true);
        var range=Txt("",13,Muted);
        Gap(globalBody,12);Put(globalBody,Pair(range,pager));Gap(globalBody,10);
        var buttons=new List<Button>();
        var tiles=new List<PlayTile>();
        var names=new[]{"All","Pinned","Recent","Play once","Review","Direct play","Next steps"};
        PlayItem current=null,longshot=null;
        TextBlock longshotNote=null;
        PlayCover banner=null;
        string oldSample=null;
        Func<string> sampleStamp=delegate{
            var helper=current==null||current.Special?null:Latest(current.Game);
            return timeline.Revision+"|"+(current!=null&&journal.Runs.Any(r=>r.GameKey==current.Key))+"|"+
                (current!=null&&Playing(current.Key,current.Build))+"|"+
                (helper!=null&&DateTime.UtcNow-helper.Seen<TimeSpan.FromSeconds(12)?helper.Message??"pending":"");
        };
        Func<PlayItem> foregroundItem=()=>homeStore==null&&homeOrder==0&&homeGroup==0&&homeQuery==""&&homeOffset==0&&played!=null&&!played.Closed?
            items.FirstOrDefault(x=>x.Key==played.Key&&(x.Special||played.Fits(x.Game))):null;
        foreach(var region in new UIElement[]{input,apps,spotlight,cards,pageTools,pager,filters})
            region.PreviewKeyDown+=GuardPlayRepeat;
        Action<int> focusPreview=slot=>{
            var tile=PreviewTarget(tiles,slot);
            // A rebind can leave no usable preview. Never fall through to
            // a different title or its primary action in that case.
            if(tile!=null&&ActivePlayButton(tile.Preview)&&tile.Preview.Focusable&&tile.Preview.Focus())
                tile.Frame.BringIntoView();
            else if(input==homeSearch&&page==PlayPage&&!resultsOpen)input.Focus();
        };
        Action<int> turn=null;
        var back=Put(pageTools,Btn("","\uE76B",()=>turn(-1),false,false,"Previous game page"));
        var pageLabel=Put(pageTools,OneLine("",13,Muted,true));
        pageLabel.Margin=new Thickness(10,0,10,0);
        var forward=Put(pageTools,Btn("","\uE76C",()=>turn(1),false,false,"Next game page"));
        var previous=Put(pager,Btn("Previous",null,()=>turn(-1)));
        var next=Put(pager,Btn("Next",null,()=>turn(1)));
        next.Margin=new Thickness(8,0,0,0);
        foreach(var b in new[]{back,forward,previous,next}){
            bool up=b==back||b==previous;
            AutomationProperties.SetAcceleratorKey(b,up?"Page Up":"Page Down");
            b.ToolTip=up?"Previous game page   ·   PgUp":"Next game page   ·   PgDn";
        }
        turn=step=>{
            if(page!=PlayPage||homeSearch!=input||busy||checkingLaunch||diskStopped||resultsOpen||
                !(step<0?back:forward).IsEnabled)return;
            int slot=tiles.FindIndex(t=>t.Frame.IsKeyboardFocusWithin);
            bool paging=pageTools.IsKeyboardFocusWithin||pager.IsKeyboardFocusWithin;
            homeOffset+=step*PlayBatch;
            draw();
            // Stay in the same grid position, but never transfer focus to a
            // different game's launch action. The last page may be shorter.
            if(slot>=0)focusPreview(slot);
            else{
                if(paging){
                    var target=step<0?back:forward;
                    if(!target.IsEnabled)target=step<0?forward:back;
                    target.Focus();
                }
                scroller.ScrollToTop();
            }
        };
        KeyEventHandler pageKey=delegate(object sender,KeyEventArgs e){
            int step=PlayPageStep(e.Key,Keyboard.Modifiers);
            if(step==0||pageTools.Visibility!=Visibility.Visible)return;
            e.Handled=true;
            if(!e.IsRepeat)turn(step);
        };
        input.PreviewKeyDown+=pageKey;cards.PreviewKeyDown+=pageKey;
        pageTools.PreviewKeyDown+=pageKey;pager.PreviewKeyDown+=pageKey;
        Func<PlayItem,bool> heldSetup=null;
        for(int i=0;i<names.Length;i++){
            int tab=i;
            var b=Put(filters,Btn(names[i],null,()=>{if(!activeBrowse())return;homeGroup=tab;homeOffset=0;draw();}));
            b.Style=(Style)view.Resources["PageLink"];b.FontSize=13;
            b.Padding=new Thickness(10,5,10,5);b.MinHeight=36;b.Margin=new Thickness(0,0,3,0);buttons.Add(b);
        }
        Action<PlayItem> show=item=>{
            current=item;spotlight.Children.Clear();
            banner=null;longshotNote=item==null?null:FeatureGame(spotlight,item,out banner);
            oldSample=sampleStamp();updateFold();
        };
        var matches=new PlayFilter();
        string displayedStore=null;int displayedOrder=-1;
        buttons[6].ToolTip="Includes actionable setup reviews, first launches and unavailable installs. One step per game.";
        AutomationProperties.SetHelpText(buttons[6],(string)buttons[6].ToolTip);
        draw=delegate{
            if(page!=PlayPage||items==null)return;
            bool paging=pageTools.IsKeyboardFocusWithin||pager.IsKeyboardFocusWithin;
            var results=matches.Find(items,homeQuery,homeGroup,homeStore,homeOrder);
            if(displayedOrder<0||displayedStore!=homeStore){
                displayedStore=homeStore;
                store.Content=OneLine((homeStore??"All stores")+"  ▾",13,homeStore==null?White:Purple,true);
                AutomationProperties.SetItemStatus(store,homeStore??"All stores");
            }
            if(displayedOrder!=homeOrder){
                displayedOrder=homeOrder;
                order.Content=OneLine(PlayOrders[homeOrder]+"  ▾",13,homeOrder==0?White:Purple,true);
                AutomationProperties.SetItemStatus(order,PlayOrders[homeOrder]);
            }
            int appMatches=filterApps(matches.Terms);
            buttons[6].Content="Next steps   "+matches.Actions;
            duplicates=matches.Exact>1||matches.Terms.Ordinal!=null&&matches.Exact==0&&results.Count>0;
            ShowPart(pickInstall,duplicates);
            outside=matches.Outside;
            ShowPart(otherGroup,outside);
            number.Text=results.Count==items.Count?items.Count.ToString():results.Count+" of "+items.Count;
            ShowPart(prompt,homeQuery=="");ShowPart(clear,homeQuery!="");
            for(int n=0;n<buttons.Count;n++){
                bool selected=homeGroup==n;
                buttons[n].BorderBrush=selected?Purple:ClearBrush;buttons[n].Foreground=selected?Purple:Muted;
                AutomationProperties.SetItemStatus(buttons[n],selected?"Selected":"");
            }
            homeOffset=Math.Max(0,Math.Min(homeOffset,Math.Max(0,(results.Count-1)/PlayBatch*PlayBatch)));
            var visible=results.Skip(homeOffset).Take(PlayBatch).ToList();
            var nextTiles=new List<PlayTile>();
            foreach(var item in visible){
                // Paging can reveal a setup that changed during a held refresh.
                item.Held=heldSetup!=null&&heldSetup(item);
                var tile=tiles.FirstOrDefault(t=>t.Fits(item));
                if(tile==null)tile=PlayCard(item,picked=>{if(homeSearch!=input||busy||checkingLaunch)return;gridOnly=false;featured=picked.Key;show(picked);scroller.ScrollToTop();});
                else{tiles.Remove(tile);tile.Item=item;}
                nextTiles.Add(tile);
            }
            foreach(var retired in tiles)cards.Children.Remove(retired.Frame);
            tiles=nextTiles;
            for(int i=0;i<tiles.Count;i++){
                var frame=tiles[i].Frame;
                AutomationProperties.SetItemStatus(tiles[i].Preview,"Game "+(homeOffset+i+1)+" of "+results.Count);
                if(i>=cards.Children.Count||cards.Children[i]!=frame){
                    if(frame.Parent==cards)cards.Children.Remove(frame);
                    cards.Children.Insert(i,frame);
                }
                tiles[i].Update();
                if(!tiles[i].Item.Held)tiles[i].Cover.Refresh(DateTime.UtcNow,readCover);
            }
            var pick=featured==null?null:visible.FirstOrDefault(x=>x.Key==featured);
            var nextPick=pick??foregroundItem()??visible.FirstOrDefault();
            // Reuse the focused spotlight only while the actual row object and
            // session evidence are unchanged. Rebinding creates fresh objects.
            if(current!=nextPick||current==null||current.Held||oldSample!=sampleStamp())show(nextPick);
            // Keep empty-state commands out of the logical and automation
            // trees while games are present, including after recent reorders.
            bool noResults=!outside&&visible.Count==0&&appMatches==0;
            emptyTitle.Text=homeGroup==6&&homeQuery==""?"No next steps":"No games here";
            emptyHint.Text=homeGroup==6&&homeQuery==""?"No current findings require an action. Output can still be unverified.":"Try another filter or clear the search. Use the star to pin games.";
            empty.Child=noResults?emptyCopy:null;
            ShowPart(empty,noResults);
            ShowPart(appHint,!outside&&visible.Count==0&&appMatches>0);
            range.Text=results.Count==0?"":results.Count==1?"1 game":(homeOffset+1)+"–"+(homeOffset+visible.Count)+" of "+results.Count+" games";
            back.IsEnabled=previous.IsEnabled=homeOffset>0;
            forward.IsEnabled=next.IsEnabled=homeOffset+PlayBatch<results.Count;
            pageLabel.Text=results.Count==0?"":"Page "+(homeOffset/PlayBatch+1)+" of "+((results.Count+PlayBatch-1)/PlayBatch);
            pageLabel.ToolTip=range.Text+"   ·   PgUp / PgDn";
            foreach(var b in new[]{back,forward,previous,next})AutomationProperties.SetItemStatus(b,pageLabel.Text+", "+range.Text);
            ShowPart(pageTools,results.Count>PlayBatch);
            ShowPart(pager,results.Count>PlayBatch);
            if(paging&&results.Count<=PlayBatch&&homeSearch==input)input.Focus();
        };
        input.TextChanged+=delegate{
            if(input!=homeSearch||page!=PlayPage||resultsOpen)return;
            homeQuery=input.Text;homeOffset=0;featured=null;draw();
        };
        input.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
            if(input!=homeSearch||page!=PlayPage||resultsOpen)return;
            if(e.Key==Key.Escape){input.Clear();e.Handled=true;}
            if(e.Key==Key.Down&&tiles.Count!=0){
                e.Handled=true;focusPreview(0);return;
            }
            if(e.Key!=Key.Enter||e.IsRepeat)return;
            bool appShortcut=(Keyboard.Modifiers&System.Windows.Input.ModifierKeys.Control)!=0;
            string target=new Terms(homeQuery).LichiiTarget();
            if(target!=null&&(appShortcut||Keyboard.Modifiers==System.Windows.Input.ModifierKeys.None)){
                e.Handled=true;
                var app=FirstApp(appChoices,homeQuery);
                if(app==null)Notify(LaunchPadApps.IsPortable(target)||target==LaunchPadApps.LibraryOptions?"Lichii 4× unavailable. Check the setup in Launchers.":
                    "Standard shortcut unavailable. Refresh shortcuts in Launchers.");
                else{app.Button.Focus();app.Button.BringIntoView();}
                return;
            }
            if(outside&&Keyboard.Modifiers==System.Windows.Input.ModifierKeys.None){e.Handled=true;showAll(false);return;}
            if((duplicates||gridOnly&&current!=null)&&Keyboard.Modifiers==System.Windows.Input.ModifierKeys.None){
                e.Handled=true;
                focusPreview(0);
                return;
            }
            if(appShortcut||current==null){
                e.Handled=true;
                if(String.IsNullOrWhiteSpace(homeQuery))return;
                var first=FirstApp(appChoices,homeQuery);
                if(first!=null){first.Button.Focus();first.Button.BringIntoView();}
            }else if(Keyboard.Modifiers==System.Windows.Input.ModifierKeys.None){e.Handled=true;PlayAction(current);}
        };
        int rev=-1;string oldApps=null,oldForeground=null;
        bool ready=false,openGame=false,changeQueued=false;
        Hardware gpu=null;
        var known=new List<PlayRow>();
        List<Game> source=null;
        if(interacting==null)interacting=()=>cards.IsMouseOver||cards.IsKeyboardFocusWithin||
            spotlight.IsMouseOver||spotlight.IsKeyboardFocusWithin;
        // Use the existing tray batch. Never poll a renderer or infer a rate
        // from a saved setting here. Avoid moving visible keyboard targets.
        Action placeOutput=delegate{
            bool showOutput=recentOutput.Text!="";
            if(showOutput==(recentOutput.Visibility==Visibility.Visible))return;
            if(!busy&&!checkingLaunch&&finder==null&&(openMenu==null||!openMenu.IsOpen)&&
                !interacting()&&!filters.IsMouseOver&&!field.IsMouseOver&&!pager.IsMouseOver&&!pageTools.IsMouseOver&&
                !filters.IsKeyboardFocusWithin&&!field.IsKeyboardFocusWithin&&!pager.IsKeyboardFocusWithin&&!pageTools.IsKeyboardFocusWithin)
                ShowPart(recentOutput,showOutput);
        };
        playReadings=delegate(RendererMonitor.Reading[] reports,DateTime now){
            string details;
            RendererMonitor.PlayTone tone;
            string line=RendererMonitor.PlaySummary(reports,now,out details,out tone);
            playReadingUntil=line==""?default(DateTime):now.AddSeconds(12);
            recentOutput.Foreground=tone==RendererMonitor.PlayTone.Neutral?Muted:tone==RendererMonitor.PlayTone.Shortfall?Amber:Green;
            recentOutput.Text=line;recentOutput.ToolTip=line==""?null:details;
            AutomationProperties.SetName(recentOutput,details);
            placeOutput();
        };
        Func<PlayItem,bool> stale=item=>item.CanLaunch&&(source!=games||gpu==null||!gpu.SameAdapter(Hardware.Current)||
            (item.Special?ready!=shotReady||openGame!=shotOpen||changeQueued!=shotQueued:
                !item.Row.Matches(item.Game,steamWatch)||!games.Contains(item.Game)));
        refreshHome=delegate{
            if(page!=PlayPage||busy||diskStopped||checkingLaunch||finder!=null||items!=null&&openMenu!=null&&openMenu.IsOpen)return;
            placeOutput();
            ProbeLongshot();
            bool first=items==null;
            if(first||source!=games)timeline.Reconcile(games,steamWatch);
            updateLaunches();
            bool fourAvailable=homePreview?previewPortable:RendererFG.HasFour;
            if(fourAvailable&&!preparedPlay)ReadFourSummary();
            else if(fourSummary!=null||fourSummaryPending)InvalidateFourSummary();
            string shortcuts=String.Join("|",launcherApps.OrderBy(x=>x.Key).Select(x=>x.Key+"="+x.Value))+"|"+shotAvailable+"|"+fourAvailable+"|"+shotQueued;
            if(fourAvailable)shortcuts+="|"+RendererFG.OfferFour(Hardware.Current);
            if(oldApps!=shortcuts){
                oldApps=shortcuts;apps.Children.Clear();appChoices.Clear();
                var all=Put(apps,Btn("Launchers","\uECAA",()=>Navigate(1),false,true));
                all.Foreground=Purple;all.Padding=new Thickness(6,5,12,5);
                if(fourAvailable){
                    addApp(LaunchPadApps.PortableLibrary,OpenLichiiFour,"Open the selected Lichii 4× library",true);
                    addApp(LaunchPadApps.LibraryOptions,ShowFourLibraryOptions,"Choose the Lichii 4× library on Launchers",true);
                }
                if(shotAvailable){
                    addApp("Longshot",()=>{
                        if(shotQueued)Navigate(1);else RunLongshot(true);
                    },shotQueued?"Review queued Longshot change":"Open Longshot Launcher",true);
                }
                int position=0;
                foreach(var pair in launcherApps.OrderByDescending(x=>x.Key=="RecompLauncher"||x.Key=="Lichii"||x.Key=="Americas Launcher").ThenBy(x=>x.Key)){
                    if(LaunchPadApps.IsPortable(pair.Key))continue;
                    var app=pair;
                    addApp(app.Key,()=>OpenApp(app),"Open "+app.Key,position++<5);
                }
                if(fourAvailable)addApp(LaunchPadApps.PortableMenu,OpenPortableMenu,"Open Switch Home Menu in Lichii 4×",false);
                if(fourAvailable)
                    addApp(LaunchPadApps.PortableGame,PickPortableGame,"Play a local file in Lichii 4×",false);
                if(fourAvailable)foreach(string name in new[]{LaunchPadApps.PortableUpdates,LaunchPadApps.PortableRecovery})
                    addApp(name,()=>ShowPortableSection(name),"View "+name,false);
                expandApps=Put(apps,Btn("All apps",null,()=>{expanded=!expanded;filterApps(new Terms(homeQuery));},false,true));
                expandApps.Padding=new Thickness(8,5,8,5);
                filterApps(new Terms(homeQuery));
                source=null;
            }
            // Counter text can change on every launcher poll. Leave the card
            // grid, keyboard targets, artwork and any measured sample intact.
            if(longshot!=null&&longshot.Detail!=shotStatus){
                longshot.Detail=shotStatus;
                if(longshotNote!=null){longshotNote.Text=shotStatus;longshotNote.ToolTip=shotStatus;}
            }
            string foreground=played==null||played.Closed?null:played.Key+"|"+played.Run;
            bool follow=featured==null&&homeStore==null&&homeOrder==0&&homeGroup==0&&homeQuery==""&&homeOffset==0&&oldForeground!=foreground;
            bool changed=source!=games||ready!=shotReady||openGame!=shotOpen||changeQueued!=shotQueued||rev!=shelf.Revision||
                gpu==null||!gpu.SameAdapter(Hardware.Current)||known.Count!=games.Count;
            for(int i=0;!changed&&i<games.Count;i++)changed=!known[i].Matches(games[i],steamWatch);
            // Keep targets in place under the pointer or keyboard. Don't let
            // that delay withdrawing a launch that needs a new assessment.
            bool hold=!first&&!refreshRequested&&interacting();
            heldSetup=hold&&changed?stale:null;
            bool wasHeld=current!=null&&current.Held;
            foreach(var tile in tiles){
                tile.Item.Held=hold&&changed&&stale(tile.Item);
                tile.Update();
                if(!changed)tile.Cover.Refresh(DateTime.UtcNow,readCover);
            }
            if(current!=null)current.Held=hold&&changed&&stale(current);
            if(!changed&&banner!=null)banner.Refresh(DateTime.UtcNow,readCover);
            bool sampleChanged=current!=null&&oldSample!=sampleStamp();
            if(hold){
                if(sampleChanged||current!=null&&current.Held!=wasHeld){
                    var active=spotlight.IsKeyboardFocusWithin?Keyboard.FocusedElement as Button:null;
                    string saved=active==null?null:AutomationProperties.GetName(active);
                    show(current);
                    if(saved!=null)RestorePlayFocus(spotlight,saved);
                }
                return;
            }
            if(changed){
                rev=shelf.Revision;source=games;ready=shotReady;openGame=shotOpen;changeQueued=shotQueued;gpu=Hardware.Current;
                items=HomeItems(known);
                var routes=items.Where(x=>!x.Special).Select(x=>x.Summary).ToList();
                updateCoverage(routes);
                caption.Text=routes.Count==0?"No game setups to inspect. Choose Manage libraries in the Play menu.":
                    routes.Count(x=>RouteFor(x)!=Coverage.Unknown)+" of "+routes.Count+" games have a saved setup   ·   Manual choices overlap. Verify output in play.";
                longshot=items.FirstOrDefault(x=>x.Special);
                int attention=items.Count(x=>x.Review&&!x.Special);
                int queued=items.Count(x=>x.Queue!="");
                destination=attention>0?(int)SetupGroup.Review:queued>0?QueueGroup:-1;
                status.Content=(attention>0?attention+(attention==1?" setup review":" setup reviews")+(queued>0?"  ·  "+queued+" queued":""):
                    queued>0?queued+" queued":"Setup health")+"  ›";
                status.Foreground=attention>0?Amber:queued>0?Purple:Muted;
                status.ToolTip=attention>0?"Health reviews may also appear in Next steps, which includes first launches and offline drives.":queued>0?"Open the Game watch queue":"Open Setup health";
                AutomationProperties.SetName(status,"Setup health, "+attention+" to review, "+queued+" queued");
                AutomationProperties.SetHelpText(status,(string)status.ToolTip);
                draw();
            }else if(follow)show(foregroundItem()??items.FirstOrDefault());
            else if(sampleChanged||wasHeld)show(current);
            oldForeground=foreground;
        };
        refreshHome();
    }
    static bool RestorePlayFocus(DependencyObject node,string name){
        var button=node as Button;
        if(button!=null&&button.IsEnabled&&AutomationProperties.GetName(button)==name)return button.Focus();
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)
            if(RestorePlayFocus(VisualTreeHelper.GetChild(node,i),name))return true;
        return false;
    }
}
