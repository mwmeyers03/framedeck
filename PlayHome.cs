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
    int homeGroup,homeOffset;
    PlaySession played;
    DateTime nextProbe,nextShot;
    readonly PlayTimeline timeline=new PlayTimeline();
    int playGeneration;
    bool shortHome;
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
        if(toggle)timeline.Clear();else timeline.ClearSamples();
        CancelReads();
        played=null;featured=null;
        SaveShelf();
        if(turnOff){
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
        if(homePreview||shotPending||busy||diskStopped||checkingLaunch||!card&&DateTime.UtcNow<nextShot)return;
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
        readonly bool crash,blocked,protectedGame,incomplete,ambiguous,deferred,browse,proof,externalOnly;
        readonly bool shared,multiplayer,network,encore,otherGenerator,managed,paused,reviewLaunch,foundFG;
        readonly string external;
        readonly int target;
        internal readonly string Key,Build;
        internal readonly WatchNotice Notice;
        internal readonly bool Waiting;
        internal SearchKey Search;
        internal PlayRow(Deck deck,Game g,InstallWatch watch,PlayRow old=null){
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
            incomplete=g.Incomplete;ambiguous=g.Ambiguous;deferred=g.Deferred;browse=g.BrowseOnly;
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
            return SameIdentity(g)&&name==g.Name&&exe==g.Exe&&storeId==(g.Launcher==null?null:g.Launcher.Id)&&
                storeRoot==(g.Launcher==null?null:g.Launcher.Root)&&storeExe==(g.Launcher==null?null:g.Launcher.Exe)&&
                manifest==(g.Install==null?null:g.Install.FileName)&&mode==g.RecompMode&&listing==g.RecompListing&&
                dir==g.Dir&&infoId==g.Info.Id&&infoType==g.Info.Type&&desktop==g.Desktop&&learned==g.Learned&&
                loader==g.UnresolvedLoader&&current==g.Current&&canChange==g.CanChange&&
                crash==g.RecompCrash&&preference==g.Preference&&fg==g.FGState&&blocked==g.Blocked&&protectedGame==g.Info.Protected&&
                eligible==g.Info.Eligible&&foundSR==g.FoundSR&&encoreReady==g.EncoreReady&&upgrade==(g.Upgrade!=null)&&
                supported==Supported(g)&&(preference==null||preferenceText==preference.Text&&
                    readerIssue==preference.ReaderIssue&&preferenceState==preference.State)&&
                incomplete==g.Incomplete&&ambiguous==g.Ambiguous&&deferred==g.Deferred&&browse==g.BrowseOnly&&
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
        var result=SetupResult.Describe(g,Hardware.Current,note);
        bool direct=result.Group==SetupGroup.Play||result.Group==SetupGroup.Configured?
            result.CanPlay:GamePlay.Route(g)!=null;
        string picker=direct?null:LaunchPadApps.Picker(g);
        bool allowed=direct||picker!=null&&apps.ContainsKey(picker);
        bool review=result.Group==SetupGroup.Review;
        // Sending a title with a stale build or competing generators straight
        // to a store skips the one warning the user needs before playing.
        bool stop=ReviewBeforePlay(g,review,direct);
        var item=new PlayItem{Game=g,Row=row,Name=g.Name,Platform=g.Platform,Key=row==null?PlayShelf.Key(g):row.Key,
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
            group==4&&item.Review||group==5&&item.CanLaunch&&item.Direct;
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
        var now=DescribePlay(g,steamWatch==null||item.Build==null?null:steamWatch.Notice(item.Build),shelf,launcherApps);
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
        readonly bool hero;
        readonly string exe;
        readonly PlayRow row;
        DateTime next;
        int attempts;
        bool painted;
        internal PlayCover(PlayItem item,Border panel,bool banner){
            game=item.Game;row=item.Row;target=panel;hero=banner;
            exe=game==null?null:game.Exe;
            target.Background=Illustrate(item.Name,!hero);
        }
        internal bool Changed {get{return game!=null&&(exe!=game.Exe||row!=null&&!row.SameIdentity(game));}}
        bool Allowed {get{return game!=null&&!game.Incomplete&&!game.Ambiguous&&!Changed;}}
        void Paint(ImageSource image){
            if(image==null||!Allowed)return;
            painted=true;target.Background=new ImageBrush(image){Stretch=Stretch.UniformToFill};
        }
        internal void Refresh(DateTime now,Func<Game,bool,Action<ImageSource>,ImageSource> read){
            if(painted||attempts>=4||now<next||!Allowed)return;
            next=now.AddSeconds(25<<attempts++);
            Paint(read(game,hero,Paint));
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
        var frame=Box(card,10,Surface,12);
        var tile=new PlayTile{Item=item,Frame=frame};
        frame.Margin=new Thickness(5);
        var art=new Border{Height=shortHome?43:82,CornerRadius=new CornerRadius(8)};
        tile.Cover=new PlayCover(item,art,false);
        var photo=new Grid();
        Put(photo,art);
        var platform=Put(photo,Chip(item.Platform+item.Installation,White,InkBrush("#DD10131F")));
        platform.Margin=new Thickness(6);platform.HorizontalAlignment=HorizontalAlignment.Left;platform.VerticalAlignment=VerticalAlignment.Bottom;
        var select=Put(card,new Button{Content=photo,HorizontalContentAlignment=HorizontalAlignment.Stretch,Padding=new Thickness(0),Background=ClearBrush,BorderThickness=new Thickness(0),ToolTip="Show "+item.Name});
        photo.Width=60;
        select.SizeChanged+=delegate{photo.Width=Math.Max(1,select.ActualWidth-2);};
        AutomationProperties.SetName(select,"Show "+item.ActionName);
        if(item.Installation!="")select.ToolTip=item.ActionName+"   ·   "+game.Root;
        select.Click+=delegate{choose(tile.Item);};
        Gap(card,8);
        var name=Put(card,OneLine(item.Name,14,White,true));
        name.Margin=new Thickness(2,0,0,0);Gap(card,3);
        var state=Put(card,OneLine(item.Title,12,item.Review?Amber:item.Configured?Green:Muted));
        state.ToolTip=item.Detail;state.Margin=new Thickness(2,0,0,0);Gap(card,9);
        var actions=Stack(true);
        var start=Put(actions,HomeButton(item.Action,item.CanLaunch&&item.Direct?"\uE768":item.CanLaunch?"\uE8A7":null,
            ()=>PlayAction(tile.Item),item.Action+" "+item.ActionName));
        var more=Put(actions,HomeButton("","\uE713",()=>{if(tile.Item.Special)Navigate(1);else ShowGame(game,SetupTab);},"Setup for "+item.ActionName));
        more.Padding=new Thickness(8,4,8,4);more.Background=ClearBrush;more.Foreground=Muted;
        Put(card,Pair(actions,PinButton(item)));
        tile.Update=delegate{
            var live=tile.Item;
            bool launched=Playing(live.Key,live.Build);
            var ticket=timeline.Request(live.Key);
            start.IsEnabled=!live.Held&&(!live.CanLaunch||!launched&&ticket==null);
            bool queue=live.Queue!=""&&!live.Review&&!live.First;
            state.Text=live.Held?"Setup changed":launched?"In game":ticket!=null?ticket.Title:queue?live.Queue:live.Title;
            state.Foreground=live.Held||ticket!=null&&ticket.Attention||live.Review?Amber:launched||live.Configured?Green:Muted;
            state.ToolTip=live.Held?"Refresh the setup from the spotlight.":ticket!=null?ticket.Help:
                live.Queue==""?live.Detail:live.QueueHelp;
            AutomationProperties.SetItemStatus(start,state.Text);
            AutomationProperties.SetHelpText(start,(string)state.ToolTip);
        };
        return tile;
    }
    TextBlock FeatureGame(Panel parent,PlayItem item,out PlayCover cover){
        var layout=Columns(1.93,1);
        Put(parent,layout);
        var hero=new Grid();
        var art=Put(hero,new Border{CornerRadius=new CornerRadius(16)});
        cover=new PlayCover(item,art,true);
        if(!item.Held)cover.Refresh(DateTime.UtcNow,readCover);
        Put(hero,new Border{CornerRadius=new CornerRadius(16),Background=Gradient("#F30D101B","#4410131D")});
        var content=Put(hero,Stack());
        content.Margin=shortHome?new Thickness(18,8,16,10):new Thickness(24,21,22,20);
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
        if(!shortHome)Put(content,OneLine(item.Title,14,item.Review?Amber:White));Gap(content,shortHome?7:20);
        var buttons=Put(content,new WrapPanel());
        var play=Put(buttons,HomeButton(recent?"In game":pending&&ticket.Attention?"On hold":pending?"Sent":item.Action,item.CanLaunch&&item.Direct?"\uE768":"\uE8A7",
            ()=>PlayAction(item),item.Action+" "+item.ActionName,true));
        play.IsEnabled=!item.Held&&!recent&&!pending;play.Padding=new Thickness(19,9,19,9);
        if(item.Held||pending)AutomationProperties.SetItemStatus(play,item.Held?"Setup changed":ticket.Title);
        var opts=Put(buttons,HomeButton(item.Special?"Launchers":"Game setup","\uE713",()=>{if(item.Special)Navigate(1);else ShowGame(item.Game,SetupTab);},"Review "+item.ActionName));
        opts.Margin=new Thickness(9,0,0,0);
        if(!item.Special&&UsableEncore(item.Game)){
            var perf=Put(buttons,HomeButton("Report","\uE9D9",()=>ShowGame(item.Game,3),"Session report for "+item.Name));
            perf.Margin=new Thickness(9,0,0,0);
        }
        Put(layout,hero);hero.Margin=new Thickness(0,0,14,0);
        var box=Stack();
        var panel=Put(layout,Box(box,shortHome?11:18,Surface,16));Grid.SetColumn(panel,1);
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
        if(item.Held){text="Setup changed";desc="Refresh to see the latest setup. This won’t launch a game.";}
        var top=Put(box,Txt(text,shortHome?15:17,White,true));top.MaxHeight=shortHome?22:48;top.TextTrimming=TextTrimming.CharacterEllipsis;top.ToolTip=text;
        Gap(box,6);
        var note=Put(box,Txt(desc,13,Muted));note.ToolTip=desc;note.MaxHeight=shortHome?37:87;note.TextTrimming=TextTrimming.CharacterEllipsis;
        Gap(box,8);
        bool prior=!launcherOnly&&!pending&&!item.Review&&journal.Runs.Any(x=>x.GameKey==item.Key);
        bool progress=recent&&!launcherOnly&&!pending&&!item.Review&&(item.Special||UsableEncore(item.Game));
        bool held=item.Held;
        string link=held?"Refresh setup":queued?"Watch queue":prior?"Compare sessions":progress?"Session status":
            item.Special?"Launcher details":measured?"Performance":"View details";
        var go=Put(box,Btn(link+"  ›",null,()=>{
            if(held)RefreshPlaySetup();
            else if(queued)OpenHealthGroup(QueueGroup,item.Game);
            else if(prior||progress)OpenResults(item.Key);
            else if(item.Special)Navigate(1);
            else ShowGame(item.Game,0);
        },false,true));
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
    void PlayHome(){PlayHome(null);}
    void PlayHome(Func<bool> interacting){
        globalBody.Children.Clear();refreshHome=null;homeSearch=null;playApps=null;
        fourHomeSummary=null;
        playReadings=null;playReadingUntil=default(DateTime);
        if(busy||diskStopped||!inventoryLoaded&&!resultsOpen){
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
        if(!homePreview){ReadApps(false);ProbeLongshot();}
        var scroller=Get<ScrollViewer>("globalPage");
        var statusBar=Stack(true);
        Put(statusBar,Txt("Your games",23,White,true));
        var number=Put(statusBar,Txt("",14,Muted));number.Margin=new Thickness(12,4,0,0);
        var tools=Stack(true);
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
                Entry("Clear recent games",()=>ClearPlay(false)),
                Entry(shelf.Remember?"Stop remembering games…":"Remember recent games",()=>{
                    if(!shelf.Remember||Ask("Stop collecting recent games and clear recent entries, performance summaries and the in-memory CSV set? Pinned titles stay in place.","Stop remembering games"))ClearPlay(true);
                })
            });
        },false,true,"Play preferences"));
        Put(globalBody,Pair(statusBar,tools));Gap(globalBody,shortHome?4:13);
        var updateLaunches=LaunchChecks(globalBody);
        var spotlight=Put(globalBody,Stack());Gap(globalBody,shortHome?4:12);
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
            choice.Button.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
                if(e.Key==Key.Enter&&e.IsRepeat)e.Handled=true;
            };
            choice.Button.Margin=new Thickness(0,2,7,2);
            if(!guide&&(name==LaunchPadApps.PortableLibrary||name==LaunchPadApps.PortableGame))
                AllowPortableDrop(choice.Button,()=>ActiveAppButton(choice.Button)&&appChoices.Contains(choice));
            appChoices.Add(choice);
        };
        Func<int> filterApps=delegate{
            bool searching=!String.IsNullOrWhiteSpace(homeQuery);
            var terms=new Terms(homeQuery);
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
        var filters=Stack(true);
        var field=new Grid{Width=225};
        var input=homeSearch=Put(field,new TextBox{Text=homeQuery,Padding=new Thickness(12,6,30,6),MaxLength=100,
            Background=Dark,Foreground=White,CaretBrush=White,BorderBrush=LineColor,VerticalContentAlignment=VerticalAlignment.Center});
        AutomationProperties.SetName(input,"Search Play by game, app, platform or status");
        input.ToolTip="Ctrl+Enter focuses the first matching app. Enter opens the featured game.";
        var prompt=Put(field,Txt("Games and apps   ·   Ctrl F",13,Subtle));
        prompt.Margin=new Thickness(12,0,0,0);prompt.IsHitTestVisible=false;
        var clear=Put(field,Btn("","\uE711",()=>{input.Clear();input.Focus();},false,true,"Clear Play search"));
        clear.MinHeight=25;clear.Padding=new Thickness(6);clear.HorizontalAlignment=HorizontalAlignment.Right;
        Put(globalBody,Pair(filters,field));Gap(globalBody,10);
        Action draw=null;
        bool outside=false,duplicates=false;
        Action showAll=delegate{
            homeGroup=homeOffset=0;featured=null;draw();scroller.ScrollToTop();input.Focus();
        };
        var otherGroup=Put(globalBody,Btn("Exact title outside this filter   ·   Show in All",null,()=>showAll()));
        otherGroup.Margin=new Thickness(0,0,0,8);
        AutomationProperties.SetName(otherGroup,"Reveal exact title in All");
        var pickInstall=Put(globalBody,Txt("Several installations match. Choose a game card below.",13,Muted));
        pickInstall.Margin=new Thickness(0,0,0,8);
        var cards=Put(globalBody,new UniformGrid{Columns=4,Margin=new Thickness(-5,0,-5,0)});
        cards.SizeChanged+=delegate{cards.Columns=cards.ActualWidth<850?3:4;};
        var empty=Put(globalBody,Box(CopyBlock("No games here","Try another filter or clear the search. Use the star to pin games.")));
        var appHint=Put(globalBody,Box(CopyBlock("Matching apps above","Choose an app or press Enter to focus the first match. Game filters apply only to games.")));
        var pager=Stack(true);
        var range=Txt("",13,Muted);
        Gap(globalBody,12);Put(globalBody,Pair(range,pager));Gap(globalBody,10);
        var buttons=new List<Button>();
        var tiles=new List<PlayTile>();
        var names=new[]{"All","Pinned","Recent","Play once","Review","Direct play"};
        List<PlayItem> items=null;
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
        Func<PlayItem> foregroundItem=()=>homeGroup==0&&homeQuery==""&&homeOffset==0&&played!=null&&!played.Closed?
            items.FirstOrDefault(x=>x.Key==played.Key&&(x.Special||played.Fits(x.Game))):null;
        var previous=Put(pager,Btn("Previous",null,()=>{homeOffset=Math.Max(0,homeOffset-PlayBatch);draw();scroller.ScrollToTop();}));
        var next=Put(pager,Btn("Next",null,()=>{homeOffset+=PlayBatch;draw();scroller.ScrollToTop();}));
        next.Margin=new Thickness(8,0,0,0);
        for(int i=0;i<names.Length;i++){
            int tab=i;
            var b=Put(filters,Btn(names[i],null,()=>{homeGroup=tab;homeOffset=0;draw();}));
            b.Padding=new Thickness(12,6,12,6);b.MinHeight=33;b.Margin=new Thickness(0,0,5,0);buttons.Add(b);
        }
        Action<PlayItem> show=item=>{
            current=item;spotlight.Children.Clear();
            banner=null;longshotNote=item==null?null:FeatureGame(spotlight,item,out banner);
            oldSample=sampleStamp();
        };
        draw=delegate{
            if(page!=PlayPage||items==null)return;
            var terms=new Terms(homeQuery);
            var results=items.Where(x=>HomeMatch(x,homeGroup)&&x.Search.Matches(terms)).ToList();
            int appMatches=filterApps();
            if(homeGroup==2)results=results.OrderByDescending(x=>x.Last).ToList();
            int exact=terms.Promote(results,x=>x.Name);
            duplicates=exact>1||terms.Ordinal!=null&&exact==0&&results.Count>0;
            ShowPart(pickInstall,duplicates);
            outside=exact==0&&homeGroup!=0&&terms.Full!=""&&items.Any(x=>terms.Exact(x.Name));
            ShowPart(otherGroup,outside);
            number.Text=results.Count==items.Count?items.Count.ToString():results.Count+" of "+items.Count;
            ShowPart(prompt,homeQuery=="");ShowPart(clear,homeQuery!="");
            for(int n=0;n<buttons.Count;n++){
                bool selected=homeGroup==n;
                buttons[n].Background=selected?Purple:Surface;buttons[n].Foreground=selected?Dark:Muted;
                AutomationProperties.SetItemStatus(buttons[n],selected?"Selected":"");
            }
            homeOffset=Math.Max(0,Math.Min(homeOffset,Math.Max(0,(results.Count-1)/PlayBatch*PlayBatch)));
            var visible=results.Skip(homeOffset).Take(PlayBatch).ToList();
            var nextTiles=new List<PlayTile>();
            foreach(var item in visible){
                var tile=tiles.FirstOrDefault(t=>t.Fits(item));
                if(tile==null)tile=PlayCard(item,picked=>{featured=picked.Key;show(picked);scroller.ScrollToTop();});
                else{tiles.Remove(tile);tile.Item=item;}
                nextTiles.Add(tile);
            }
            foreach(var retired in tiles)cards.Children.Remove(retired.Frame);
            tiles=nextTiles;
            for(int i=0;i<tiles.Count;i++){
                var frame=tiles[i].Frame;
                if(i>=cards.Children.Count||cards.Children[i]!=frame){
                    if(frame.Parent==cards)cards.Children.Remove(frame);
                    cards.Children.Insert(i,frame);
                }
                tiles[i].Update();
                if(!tiles[i].Item.Held)tiles[i].Cover.Refresh(DateTime.UtcNow,readCover);
            }
            var pick=featured==null?null:visible.FirstOrDefault(x=>x.Key==featured);
            show(pick??foregroundItem()??visible.FirstOrDefault());
            ShowPart(empty,!outside&&visible.Count==0&&appMatches==0);
            ShowPart(appHint,!outside&&visible.Count==0&&appMatches>0);
            range.Text=results.Count==0?"":(homeOffset+1)+"–"+(homeOffset+visible.Count)+" of "+results.Count+" games";
            previous.IsEnabled=homeOffset>0;next.IsEnabled=homeOffset+PlayBatch<results.Count;
            ShowPart(pager,results.Count>PlayBatch);
        };
        input.TextChanged+=delegate{homeQuery=input.Text;homeOffset=0;featured=null;draw();};
        input.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
            if(e.Key==Key.Escape){input.Clear();e.Handled=true;}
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
            if(outside&&Keyboard.Modifiers==System.Windows.Input.ModifierKeys.None){e.Handled=true;showAll();return;}
            if(duplicates&&Keyboard.Modifiers==System.Windows.Input.ModifierKeys.None){
                e.Handled=true;
                if(tiles.Count!=0)tiles[0].Frame.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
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
                !interacting()&&!filters.IsMouseOver&&!field.IsMouseOver&&!pager.IsMouseOver&&
                !filters.IsKeyboardFocusWithin&&!field.IsKeyboardFocusWithin&&!pager.IsKeyboardFocusWithin)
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
            if(fourAvailable)ReadFourSummary();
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
                expandApps=Put(apps,Btn("All apps",null,()=>{expanded=!expanded;filterApps();},false,true));
                expandApps.Padding=new Thickness(8,5,8,5);
                filterApps();
                source=null;
            }
            // Counter text can change on every launcher poll. Leave the card
            // grid, keyboard targets, artwork and any measured sample intact.
            if(longshot!=null&&longshot.Detail!=shotStatus){
                longshot.Detail=shotStatus;
                if(longshotNote!=null){longshotNote.Text=shotStatus;longshotNote.ToolTip=shotStatus;}
            }
            string foreground=played==null||played.Closed?null:played.Key+"|"+played.Run;
            bool follow=featured==null&&homeGroup==0&&homeQuery==""&&homeOffset==0&&oldForeground!=foreground;
            bool changed=source!=games||ready!=shotReady||openGame!=shotOpen||changeQueued!=shotQueued||rev!=shelf.Revision||
                gpu==null||!gpu.SameAdapter(Hardware.Current)||known.Count!=games.Count;
            for(int i=0;!changed&&i<games.Count;i++)changed=!known[i].Matches(games[i],steamWatch);
            // Keep targets in place under the pointer or keyboard. Don't let
            // that delay withdrawing a launch that needs a new assessment.
            bool hold=!first&&!refreshRequested&&interacting();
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
                longshot=items.FirstOrDefault(x=>x.Special);
                int attention=items.Count(x=>x.Review&&!x.Special);
                int queued=items.Count(x=>x.Queue!="");
                destination=attention>0?(int)SetupGroup.Review:queued>0?QueueGroup:-1;
                status.Content=(attention>0?attention+" to review"+(queued>0?"  ·  "+queued+" queued":""):
                    queued>0?queued+" queued":"Setup health")+"  ›";
                status.Foreground=attention>0?Amber:queued>0?Purple:Muted;
                status.ToolTip=attention>0?"Review game setups in Health":queued>0?"Open the Game watch queue":"Open Setup health";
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
