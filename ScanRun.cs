using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Input;

// The UI receives copied titles and immutable manifest identifiers. A game,
// renderer or launch command never crosses over from an unfinished scan.
sealed partial class ScanRun {
    readonly Stopwatch clock=Stopwatch.StartNew();
    readonly object gate=new object();
    internal sealed class StageTime {
        internal readonly string Label;
        internal readonly long Milliseconds;
        internal StageTime(string stage,long elapsed){ Label=stage; Milliseconds=elapsed; }
        public override string ToString(){return Label+"  "+Milliseconds+" ms";}
    }
    readonly List<StageTime> splits=new List<StageTime>();
    internal IEnumerable<StageTime> Stages {get{return splits.AsReadOnly();}}
    internal string Advice,Notes;
    // Work time overlaps across readers and stages. Never record a title,
    // file name, path, launch command or individual profile here.
    // Completion order need not match start order. Include only real tree
    // walks in the interval so a later cached record cannot hide a long tail.
    internal struct FolderWindow {
        long first,last,finish;
        bool seen;
        internal void Include(long start,long end){
            if(!seen||start<first)first=start;
            if(!seen||start>last)last=start;
            if(!seen||end>finish)finish=end;
            seen=true;
        }
        internal long Elapsed {get{return finish-first;}}
        internal long Tail {get{return finish-last;}}
        internal long End {get{return finish;}}
    }
    internal sealed class Work {
        FolderWindow window;
        FolderWindow system,other;
        int onSystem,onOther;
        internal bool PrioritizeSystem(bool retained){
            lock(this){
                if(onSystem==0||onOther==0)return false;
                // Avoid alternating queue order after a successful overlap.
                // Retire a move when the serial side clearly finishes later.
                long gap=Ms(system.End-other.End);
                return retained?gap>-5:gap>=5;
            }
        }
        string DriveSplit(bool detail){
            if(onSystem==0||onOther==0)return "";
            long gap=Ms(Math.Abs(system.End-other.End));
            string last=system.End>other.End?"System drive":"Other drives";
            if(!detail)return gap<100?"":"\n"+(system.End>other.End?"Checks on the system drive":"Checks on other drives")+" finished "+gap+" ms later. See Technical details for both groups.";
            return "\nSystem drive    "+onSystem+(onSystem==1?" check spanning ":" checks spanning ")+Ms(system.Elapsed)+" ms"+
                "\nOther drives    "+onOther+(onOther==1?" check spanning ":" checks spanning ")+Ms(other.Elapsed)+" ms"+
                (gap==0?"":"\n"+last+" finished "+gap+" ms later.")+
                " Group spans can overlap and include work between checks.";
        }
        long totalTicks,slowest;
        int count;
        long slowWalk,visited,entries,walkTotal,reused;
        int trees;
        // Keep only two bounded display labels in memory for the local dialog.
        // No Game objects, filenames or identifiers are added to timing output.
        long latest,second,lastStarted;
        string longestName,finalName;
        static string LocalLabel(Game item){
            string name=item==null?null:item.Name;
            if(String.IsNullOrWhiteSpace(name)||name.IndexOfAny(new[]{'\\','/'})>=0||
                name.Any(c=>Char.IsControl(c)||Char.GetUnicodeCategory(c)==System.Globalization.UnicodeCategory.Format))return null;
            name=name.Trim();
            if(name.Length<=48)return name;
            return name.Substring(0,Char.IsHighSurrogate(name[46])?46:47)+"…";
        }
        internal void Record(long since,Game measured=null){
            RecordInterval(since,Stopwatch.GetTimestamp(),measured);
        }
        internal void RecordInterval(long since,long until,Game measured){
            long ticks=until-since;
            lock(this){
                totalTicks+=ticks;count++;
                if(until>latest){
                    second=latest; latest=until; lastStarted=since;
                    finalName=LocalLabel(measured);
                } else if(until>second)second=until;
                bool walked=measured!=null&&!measured.Deferred&&measured.WalkFolders>0;
                if(walked){
                    window.Include(since,since+ticks);
                    var local=Catalog.SystemWalk(measured);
                    if(local==true){system.Include(since,since+ticks);onSystem++;}
                    if(local==false){other.Include(since,since+ticks);onOther++;}
                    trees++;visited+=measured.WalkFolders;entries+=measured.WalkEntries;reused+=measured.WalkReused;
                    walkTotal+=measured.WalkTicks;
                }
                if(ticks>slowest){
                    slowest=ticks;
                    longestName=LocalLabel(measured);
                    slowWalk=walked?Math.Min(ticks,measured.WalkTicks):0;
                }
            }
        }
        internal long FinishedAt {get{lock(this)return latest;}}
        internal string LocalChecks(){
            lock(this){
                if(count==0||Ms(slowest)==0)return "";
                string text="Longest   ·   "+(longestName??"Unlabelled check")+"   ·   "+Ms(slowest).ToString("N0")+" ms";
                if(slowWalk>0)text+="\n"+Ms(slowWalk)+" ms walking folders   ·   "+Ms(slowest-slowWalk)+" ms other checks";
                long alone=Ms(latest-Math.Max(lastStarted,second));
                if(count>1&&alone>0)
                    text+="\n"+(finalName??"One check")+" ran alone for the final "+alone+" ms.";
                return text+DriveSplit(false);
            }
        }
        internal string Line(string label){
            lock(this){
                if(count==0)return "";
                string summary="\n"+label+"  "+count+(count==1?" check, ":" checks, ")+Ms(totalTicks)+" ms total, "+Ms(slowest)+" ms longest";
                if(trees==0)return summary;
                string portion=slowWalk>0?"  ·  slowest check spent "+Ms(slowWalk)+" ms walking folders and "+
                    Ms(slowest-slowWalk)+" ms on other checks":"";
                return summary+"\n  "+visited+" folders, "+entries+" entries  ·  "+Ms(walkTotal)+" ms walking"+(reused>0?"  ·  "+reused+" repeated asset names":"")+portion+
                    "\n  Checks spanned "+Ms(window.Elapsed)+" ms · "+Ms(window.Tail)+" ms from last start to final completion"+DriveSplit(true);
            }
        }
    }
    internal readonly Work PreviewWork=new Work(),PreviewWait=new Work();
    internal readonly Work Manifests=new Work(),Metadata=new Work();
    internal readonly Work Folders=new Work(),Profiles=new Work(),Snapshots=new Work(),Handoff=new Work(),Readers=new Work(),AdapterWait=new Work();
    internal readonly Work StoreFolders=new Work(),StoreProfiles=new Work();
    internal bool CanOverlapLaunchers {
        get { lock(gate)return entry>0&&startAllowed&&!failedStart&&!claimed&&finishedAt==0; }
    }
    int assisted;
    internal int Assisted {get{return System.Threading.Volatile.Read(ref assisted);}}
    internal void AssistedSnapshot(){System.Threading.Interlocked.Increment(ref assisted);}
    internal string SetupTail {
        get{
            long last=Folders.FinishedAt,until=Snapshots.FinishedAt;
            if(last<=0||until<last)return "";
            string lag=Ms(until-last).ToString("N0");
            return "Setup checks finished "+lag+" ms after the last folder check.";
        }
    }
    int compactBatches,groupedListings;
    internal void LauncherGroup(bool paired,int replacements){
        if(paired)compactBatches++;
        groupedListings+=replacements;
    }
    string LauncherPlan(){
        if(compactBatches==0&&groupedListings==0)return "";
        return "\nLocal launcher groups · "+compactBatches+" with a two-reader limit · "+
            groupedListings+" existing listings checked in order";
    }
    string mergeDetail="";
    internal string MergeWait {get;private set;}
    // Synchronous intervals on the merge thread. Count each inspection
    // group from dispatch through join, regardless of its worker count.
    internal void RecordMerge(long load,long inspect,long publish,long elapsed){
        mergeDetail="";
        MergeWait="";
        if(load<0||inspect<0||publish<0||elapsed<load||elapsed-load<inspect||elapsed-load-inspect<publish)return;
        long other=elapsed-load-inspect-publish;
        mergeDetail="\n\nChecking other launchers   ·   "+Ms(elapsed)+" ms elapsed"+
            "\nOpening scaling settings   "+Ms(load)+" ms"+
            "\nFolder checks including worker waits   "+Ms(inspect)+" ms"+
            "\nMatching profiles and applying entries   "+Ms(publish)+" ms"+
            "\nChecking overlaps and other work   "+Ms(other)+" ms";
        if(Ms(elapsed)<100)return;
        long peak=Math.Max(Math.Max(load,inspect),Math.Max(publish,other));
        string label=peak==inspect?"Folder checks and worker waits":
            peak==publish?"Profile matching and applying entries":
            peak==load?"Opening scaling settings":"Overlap checks and other work";
        MergeWait=label+" took "+Ms(peak)+" of "+Ms(elapsed)+" ms.";
    }
    internal void LauncherBatch(int count){
        lock(gate){done=0;total=count;}
    }
    static long Ms(long ticks){return ticks*1000/Stopwatch.Frequency;}
    string inventory="";
    bool movedInMixedQueue;
    internal bool PreferSystemWalk {get{return !Failed&&Folders.PrioritizeSystem(movedInMixedQueue);}}
    internal void InventoryWorkers(int local,int other,int cached,int limit,int prioritized=0){
        movedInMixedQueue=other>0&&prioritized>0;
        inventory="\nFolder queue · "+local+" system drive, "+other+" other, "+cached+
            " index only · up to "+limit+(limit==1?" worker":" workers")+
            (prioritized==0?"":prioritized==1?"\nOne long folder check from the last scan moved forward. All folders are checked again.":
                "\n"+prioritized+" long folder checks from the last scan moved forward. All folders are checked again.");
    }
    // One serial index reader and one UI observer. Keep only fixed source
    // categories and clock boundaries. No title, drive or registry data.
    internal sealed class IndexTrace {
        internal enum Source { Registrations, EpicLibrary, EpicManifests, Recomp, Folders, Mapping }
        static readonly string[] names={"GOG and Ubisoft registrations","Epic library","Epic manifests",
            "Recomp library","Launcher folders","Shortcuts and install matching"};
        readonly long[] start=new long[names.Length],finish=new long[names.Length];
        volatile string reading;
        int last=-1;
        bool sealedRead,invalid;
        internal string Summary {get;private set;}
        internal string Detail {get;private set;}
        internal string StageTitle(string stage){
            string label=reading;
            if(label==null||(stage!="Waiting for launcher indexes"&&stage!="Reading launcher indexes"))return stage;
            return "Checking "+label;
        }
        internal void Enter(Source source){ Enter(source,Stopwatch.GetTimestamp()); }
        internal void Enter(Source source,long at){
            int i=(int)source;
            if(sealedRead||invalid||i<=last||i>=names.Length||at<0||last>=0&&at<start[last]){
                invalid=true;
                reading=null;
                return;
            }
            if(last>=0)finish[last]=at;
            last=i;
            start[i]=at;
            reading=names[i];
        }
        internal void End(long at){
            reading=null;
            if(sealedRead||last<0||at<start[last])invalid=true;
            sealedRead=true;
            if(!invalid)finish[last]=at;
        }
        // Joined only after both readers return. Clip each span at catalog
        // completion. A late worker start or uninstrumented gap is separate.
        internal void Describe(long catalog,long begin,long end,bool parallel){
            Summary=Detail="";
            if(!sealedRead||invalid||end<begin||catalog<0||begin<0)return;
            long boundary=parallel?catalog:begin;
            long peak=0,unassigned=Math.Max(0,end-boundary);
            int winner=-1;
            var lines=new List<string>();
            for(int i=0;i<=last;i++){
                if(finish[i]==0&&start[i]==0&&i!=last)continue;
                if(start[i]<begin||finish[i]>end)return;
                long elapsed=finish[i]-start[i];
                long tail=Math.Max(0,finish[i]-Math.Max(boundary,start[i]));
                unassigned-=tail;
                if(tail>peak){peak=tail;winner=i;}
                lines.Add(names[i]+"   "+Ms(elapsed)+" ms"+(parallel?"   ·   "+Ms(tail)+" ms after catalog":""));
            }
            if(unassigned<0)return;
            Detail="\n\nLauncher sources"+(parallel?"   ·   Reads can overlap the main library.":"   ·   Sequential checks.")+
                "\n"+String.Join("\n",lines);
            if(Ms(unassigned)>0)Detail+="\nOutside source checks   "+Ms(unassigned)+" ms";
            if(Ms(Math.Max(0,end-boundary))<100)return;
            string wait=parallel?Ms(end-boundary)+" ms after the main library finished.":Ms(end-begin)+" ms of sequential index checks.";
            if(winner<0||unassigned>=peak){
                Summary=wait+"\n"+Ms(unassigned)+" ms outside timed sources. Compare another scan before changing settings.";
                return;
            }
            string hint=winner==(int)Source.Folders||winner==(int)Source.Mapping?
                "If this repeats, check drive access in Manage libraries.":
                "If this repeats, check the launcher for pending updates or moved installs.";
            Summary=wait+"\nLongest part of that wait   ·   "+names[winner]+"   "+Ms(peak)+" ms\n"+hint;
        }
    }
    internal readonly IndexTrace Indexes=new IndexTrace();
    string join="";
    internal void ReadIndexes(Action catalogRead,Action indexRead){
        long catalogDone=0,indexStart=0,indexDone=0;
        try {
            System.Threading.Tasks.Parallel.Invoke(
                delegate {
                    catalogRead();
                    catalogDone=Stopwatch.GetTimestamp();
                    // Stop charging a slow launcher index to the previous catalog stage.
                    if(System.Threading.Interlocked.Read(ref indexDone)==0)
                        Stage("Waiting for launcher indexes");
                },
                delegate {
                    indexStart=Stopwatch.GetTimestamp();
                    indexRead();
                    System.Threading.Interlocked.Exchange(ref indexDone,Stopwatch.GetTimestamp());
                });
            Indexes.Describe(catalogDone,indexStart,indexDone,true);
            ParallelRead(indexDone-indexStart,indexDone-catalogDone);
        } catch(AggregateException ex){
            var errors=ex.Flatten().InnerExceptions;
            throw errors.FirstOrDefault(Game.DiskFault)??errors[0];
        }
    }
    internal void ParallelRead(long indexes,long afterCatalog){
        join="\nLauncher indexes  "+Ms(indexes)+" ms. Wait after catalog  "+Ms(Math.Max(0,afterCatalog))+" ms.";
    }
    internal const string FinalChecks="Finalizing the library",WaitForWindow="Waiting for the interface";
    internal StageTime[] OverviewStages(){
        int at=splits.FindLastIndex(s=>s.Label==FinalChecks);
        if(at<0||at==splits.Count-1)return splits.ToArray();
        long total=splits.Skip(at).Sum(s=>s.Milliseconds);
        if(total>=100)return splits.ToArray();
        return splits.Take(at).Concat(new[]{new StageTime("Finishing the library",total)}).ToArray();
    }
    internal void AwaitWindow(bool skippedPreview=false){
        skippedSave=skippedPreview;
        Stage(WaitForWindow);
    }
    internal void ReceiveInventory(){
        Stage("Applying the library");
    }
    bool skippedSave;
    string Breakdown(){
        var work=PreviewWork.Line("Preview read")+PreviewWait.Line("Preview wait")+Manifests.Line("Manifest batches")+Metadata.Line("Steam metadata")+
            AdapterWait.Line("Adapter wait")+inventory+Folders.Line("Folders")+Readers.Line("Reader setup")+
            Profiles.Line("Profiles")+Handoff.Line("Queue handoff")+LauncherPlan()+StoreFolders.Line("Launcher folders")+StoreProfiles.Line("Launcher profiles")+Snapshots.Line("Setup snapshots")+
                (Assisted==0?"":"\n  Shared with a folder reader · "+Assisted+" setup "+(Assisted==1?"check":"checks"))+
                (SetupTail==""?"":"\n  "+SetupTail);
        return join+Indexes.Detail+mergeDetail+(skippedSave?"\nSkipped saving the preview. The scan matched the recent preview read at startup.":"")+(work==""?"":"\n\nWorker time overlaps. Do not add these times."+work);
    }
    long start;
    string stage="Reading library indexes";
    int done,total;
    // Use a stable, distinct reference to revoke both displayed title sets
    // immediately on failure, even before the next dispatcher paint.
    static readonly string[] FailedTitles=new string[0];
    string[] names=new string[0];
    bool previous;
    internal string Summary,Details;
    internal PlayReopen Reopen;
    internal bool Failed,Partial;
    // Only roots already checked by discovery contribute evidence. A tray
    // scan can finish without checking every configured volume.
    bool? unavailable;
    internal void ObservedRoot(bool accessible){
        if(!accessible)unavailable=true;
        else if(!unavailable.HasValue)unavailable=false;
    }
    internal sealed class Status {
        internal string Stage,Elapsed;
        internal int Done,Total;
        internal bool Previous,PreviewFailed;
        internal string[] Names,Cached;
        internal StartTitle[] Choices;
    }
    internal Status Read(){
        lock(gate)return new Status{Stage=stage,Elapsed=clock.Elapsed.TotalSeconds.ToString("0.0")+" s",Done=done,Total=total,Names=failedStart?FailedTitles:names,
            Cached=failedStart?FailedTitles:cached,Previous=!failedStart&&previous,Choices=choices,PreviewFailed=failedStart};
    }
    // Rescans can show a name-only copy immediately. It never carries a
    // game object, route, saved choice or previous launch command.
    internal void Preview(IEnumerable<Game> library,bool stale){
        var copy=library.Where(SetupResult.Include).Select(g=>g.Name).Where(n=>!String.IsNullOrWhiteSpace(n))
            .OrderBy(n=>n,StringComparer.CurrentCultureIgnoreCase).ToArray();
        lock(gate){
            if(stage!="Reading library indexes"||copy.Length==0)return;
            names=copy;previous=stale;
        }
    }
    internal void Stage(string label,List<Game> games=null,bool counted=true){
        var titles=games==null?null:games.Where(SetupResult.Include).Select(g=>g.Name).Where(n=>!String.IsNullOrWhiteSpace(n))
            .OrderBy(n=>n,StringComparer.CurrentCultureIgnoreCase).ToArray();
        lock(gate){
            long now=clock.ElapsedMilliseconds;
            splits.Add(new StageTime(stage,now-start));
            start=now;stage=label;done=0;total=games==null||!counted?0:games.Count;
            // Keep keyboard focus and avoid rebuilding sixteen buttons on
            // every stage. A stale preview always retires, even on equality.
            if(titles!=null&&(previous||!names.SequenceEqual(titles))){names=titles;previous=false;}
        }
    }
    internal void Advance(){lock(gate)done++;}
    long finishedAt;
    // Written and read on the UI thread. Early search may precede adapter discovery.
    long entry,searchReady,offerReady,playReady,transferStart,transferEnd;
    long firstFilter;
    readonly List<StageTime> uiSteps=new List<StageTime>();
    internal long RecordUi(string label,long start,long end){
        if(entry>0&&start>=entry&&end>=start&&!callbackRecorded&&uiSteps.Count<8)
            uiSteps.Add(new StageTime(label,Ms(end-start)));
        return end;
    }
    internal string SlowUi {
        get {
            if(!HasStartup)return "";
            var peak=uiSteps.OrderByDescending(step=>step.Milliseconds).FirstOrDefault();
            return peak==null||peak.Milliseconds<100?"":"Longest measured UI step · "+peak.Label+" · "+ValueOf(peak);
        }
    }
    string UiReport(){
        if(uiSteps.Count==0)return "";
        return "\n\nMeasured UI work · included in the times above\n"+
            String.Join("\n",uiSteps.Select(step=>step.Label+" · "+ValueOf(step)))+
            "\nSynchronous work only. Queued layout and display time are excluded.";
    }
    long mainFileTime;
    internal int GameCount;
    internal void OpenDesktop(long start,long utcFileTime=0) {
        if(entry==0&&start>0){entry=start;mainFileTime=utcFileTime;}
    }
    internal StartupTiming Reading(){
        if(!HasStartup)return null;
        long early=searchReady>=entry&&searchReady<=finishedAt?Ms(searchReady-entry):-1;
        long offer=early>=0&&offerReady>=searchReady&&offerReady<=finishedAt?Ms(offerReady-entry):-1;
        return new StartupTiming(Deck.ProductRelease,Partial,GameCount,initialArt==null?-1:initialArt.Slots,
            StartupTiming.ProcessPrefix(mainFileTime),early,offer,Ms(finishedAt-entry),
            playReady==0?-1:Ms(playReady-entry),playReady==0||initialArt==null?-1:initialArt.ResultMs);
    }
    internal bool NeedsObservation(bool buttons,bool filters=false) {
        return finishedAt==0&&(searchReady==0||(buttons&&offerReady==0)||(filters&&firstFilter==0));
    }
    internal void ControlsReady(long now,bool offer,bool filter=false) {
        if(finishedAt!=0||now<=0||now<entry)return;
        if(searchReady==0)searchReady=now;
        if(filter&&firstFilter==0&&now>=searchReady)firstFilter=now;
        if(offer&&offerReady==0&&now>=searchReady)offerReady=now;
    }
    // Optional callback, separate from the stable four-stage comparison series.
    internal string FilterObservation {
        get {
            if(!HasStartup||firstFilter==0||firstFilter<entry||firstFilter>finishedAt)return "";
            return "First search-only title · "+Ms(firstFilter-entry).ToString("N0")+" ms";
        }
    }
    internal void InterfaceHandoff(long start,long end) {
        if(transferStart!=0||start<=0||end<start)return;
        transferStart=start;transferEnd=end;
    }
    internal bool HasDesktopEntry {get{return entry>0;}}
    internal bool HasStartup { get { return !Failed&&entry>0&&finishedAt>=entry; } }
    internal long TransferMs { get { return HasStartup&&transferStart>=entry?Ms(transferEnd-transferStart):-1; } }
    internal string CoverSummary { get { return initialArt==null?"First artwork requests were not observed.":initialArt.Describe().Trim(); } }
    internal bool CoversPending { get { return initialArt!=null&&initialArt.Waiting; } }
    internal IEnumerable<StageTime> Startup() {
        if(!HasStartup)yield break;
        bool early=searchReady>=entry&&searchReady<=finishedAt;
        yield return new StageTime(early?"Search enabled":"Search at full Play",early?Ms(searchReady-entry):playReady>0?Ms(playReady-entry):-1);
        yield return new StageTime("Early Check & play button",offerReady>=entry&&offerReady<=finishedAt?Ms(offerReady-entry):-1);
        yield return new StageTime(Partial?"Partial inventory result":"Inventory result",Ms(finishedAt-entry));
        yield return new StageTime("Full Play callback",playReady>0?Ms(playReady-entry):-1);
    }
    internal static string ValueOf(StageTime stage) {
        return stage.Milliseconds<0?"Not observed":stage.Milliseconds.ToString("N0")+" ms";
    }
    string StartupReport() {
        if(!HasStartup)return "";
        return "\n\nPlay startup from app entry\n"+String.Join("\n",Startup().Select(item=>item.Label+" · "+ValueOf(item)))+
            (FilterObservation==""?"":"\n"+FilterObservation)+
            (TransferMs<0?"":"\nInterface handoff · "+TransferMs+" ms on the UI thread")+UiReport();
    }
    internal enum CoverState { Pending,Image,Fallback,Unavailable,Retired }
    internal sealed class InitialArt {
        readonly long callback,entry;
        readonly int total;
        int pending,images,missing,unavailable;
        bool retired;
        long finished;
        internal bool Waiting { get { return pending>0&&!retired; } }
        internal int Slots {get{return total;}}
        internal long ResultMs {get{return retired||finished==0||entry<=0||entry>callback?-1:Ms(finished-entry);}}
        internal InitialArt(int count,long at,long opening){
            total=pending=count;callback=at;entry=opening;
        }
        string lastWait;
        internal static string Delivery(long callback,long now,GameArt.CoverRequest request) {
            if(request==null || callback<=0 || now<=callback || request.Requested<=0 || request.Requested>now)return "";
            if(request.Cached)return "\nLast slot used a memory result. No new file lookup.";
            return SplitWait(callback,request.Requested,request.Started,request.Loaded,now);
        }
        internal static string SplitWait(long callback,long requested,long started,long loaded,long now) {
            if(callback<=0 || requested<=0 || started<=0 || loaded<started || now<loaded || now<requested || now<=callback)return "";
            // A card can join an existing job. Account only for the part of its wait
            // after Play became ready. Shared work can even finish before it joins.
            long from=Math.Max(callback,requested), read=Math.Max(from,started), done=Math.Max(read,loaded);
            long queue=Ms(read-from), work=Ms(done-read), deliver=Ms(now-done);
            string report="\nLast slot after Play callback · "+queue+" ms queued · "+work+" ms finding and decoding art · "+deliver+" ms returning to the UI";
            if(from>callback)report+="\nRequested "+Ms(from-callback)+" ms after the callback.";
            if(work>=250 && work>queue && work>deliver)
                report+="\nThe artwork lookup took longest. Check access to the library drive if this repeats.";
            else if(queue>=250 && queue>work && queue>deliver)
                report+="\nThe slot waited longest for a worker. Other covers share the queue.";
            else if(deliver>=250 && deliver>queue && deliver>work)
                report+="\nThe result waited longest for the UI. Compare with the next scan before changing files.";
            return report;
        }
        internal void Observe(CoverState result,long now,GameArt.CoverRequest request=null) {
            if(retired||pending<=0||result==CoverState.Pending)return;
            if(result==CoverState.Retired||now<callback){retired=true;return;}
            if(result==CoverState.Image)images++;
            else if(result==CoverState.Fallback)missing++;
            else unavailable++;
            if(--pending==0) {
                finished=now;
                if(result==CoverState.Image || result==CoverState.Fallback)
                    lastWait=Delivery(callback,now,request);
            }
        }
        internal string Describe(){
            if(total==0)return "\nNo game artwork slots on the initial Play page.";
            if(retired)return "\nInitial artwork check interrupted when the page changed.";
            if(pending>0)return "\nInitial artwork · "+pending+" of "+total+" slots still waiting";
            string detail="\nInitial artwork · "+images+" with images, "+missing+" fallback, "+unavailable+" unavailable"+
                "\nFirst results for all "+total+" slots · "+Ms(finished-callback)+" ms after Play callback";
            if(entry>0&&entry<=callback)detail+=" · "+Ms(finished-entry)+" ms from app entry";
            if(finished==callback)detail+="\nAll first results were available at the Play callback.";
            return detail+lastWait+"\nIncludes icons and spotlight when shown. Retries and screen presentation are excluded.";
        }
    }
    InitialArt initialArt;
    internal string Report {get{return Details+StartupReport()+(initialArt==null?"":initialArt.Describe());}}
    bool callbackRecorded;
    internal void PlayCallback(long entered,long now,Action<Func<int,InitialArt>> bind=null){
        if(Failed||callbackRecorded||finishedAt==0||now<finishedAt)return;
        callbackRecorded=true;
        if(entry>0&&entered==entry&&HasStartup)playReady=now;
        Details+="\n\nScan end to Play UI callback    "+Ms(now-finishedAt)+" ms";
        if(entered>0&&entered<=finishedAt)
            Details+="\nApp entry to Play UI callback    "+Ms(now-entered)+" ms";
        Details+="\nIncludes queued UI work. Display time is not measured.";
        if(bind!=null)bind(count=>initialArt=new InitialArt(count,now,entered));
    }
    static string Examples(IEnumerable<Game> rows,string label){
        var names=rows.Select(g=>g.Name).Where(n=>!String.IsNullOrWhiteSpace(n)&&
            n.IndexOfAny(new[]{'\\','/'})<0&&!n.Any(Char.IsControl)).Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(4).ToArray();
        if(names.Length==0)return "";
        return label+String.Join(", ",names.Take(3).Select(n=>n.Length<=48?n:n.Substring(0,47)+"…"))+
            (names.Length>3?" and more":"")+"\n";
    }
    internal void DescribePartial(List<Game> games){
        if(games==null||Failed)return;
        var gaps=games.Where(g=>g.Incomplete&&!g.Deferred).GroupBy(g=>g.Gap).ToList();
        string examples="";
        foreach(var group in gaps.Take(3)){
            var reason=group.Key;
            if(reason==null){examples+=Examples(group,"Incomplete · ");continue;}
            string affected=Examples(group,reason.Title+" · ");
            examples+=(affected==""?reason.Title+"\n":affected)+reason.Next+"\n";
        }
        if(gaps.Count>3)examples+="Review other incomplete checks in Play.\n";
        examples+=Examples(games.Where(g=>g.Deferred),"Outside this scan · ");
            Advice=examples+Advice;
            Details=examples+Details;
    }
    internal void Finish(Exception error,List<string> notes,int incomplete=0,int deferred=0){
        finishedAt=Stopwatch.GetTimestamp();
        clock.Stop();Stage("Finished");
        Failed=error!=null;
        bool gaps=incomplete>0||deferred>0;
        string state=DiagnosticRules.Inventory.Resolve(deferred>0,false,gaps,unavailable,!Failed);
        bool drive=state=="OFFLINE";
        Partial=!Failed&&(gaps||notes.Count>0||drive);
        string label=Failed?"Scan stopped":drive?"Drive unavailable":state=="PARTIAL"||incomplete>0?"Partial scan":
            deferred>0?"Cached entries":notes.Count>0?"Scan notes":"Scan report";
        Summary=label+"  ·  "+Read().Elapsed;
        string advice=Failed?"Scan stopped. Verify the library before using earlier results.\n":
            drive?"A selected drive could not be read. Check the connection and access, then rescan with F5.\n":"";
        Advice=advice+(!Failed&&incomplete>0?incomplete+" incomplete. Review affected games before setup. Press F5 to rescan.\n":"")+
            (!Failed&&deferred>0?deferred+(deferred==1?" cached entry":" cached entries")+" outside this scan. Review Manage libraries.\n":"");
        Notes=String.Join("\n",notes);
        Details=Advice+
            String.Join("\n",splits)+Breakdown()+(Failed?"\n\n"+error.Message:notes.Count>0?"\n\n"+String.Join("\n",notes):
            Partial?"":"\n\nNo scan warnings.")+
            "\n\nElapsed time covers the library scan, before rendering results. Counts during inspection include utility entries.";
    }
#if FRAMEDECK_TEST
    internal void FixtureStages(params StageTime[] sample){
        splits.Clear();
        splits.AddRange(sample);
    }
#endif
}

sealed class ScanDetailsDialog:FlowDialog {
    readonly ScanRun scan;
    readonly Button toggle;
    readonly bool canRescan;
    internal bool RescanKey(Key key,System.Windows.Input.ModifierKeys modifiers,bool repeat){
        if(!canRescan||key!=Key.F5||modifiers!=System.Windows.Input.ModifierKeys.None)return false;
        if(!repeat)DialogResult=System.Windows.Forms.DialogResult.Retry;
        return true;
    }
    bool detailed;
    TextBlock progressText;
    readonly DispatcherTimer update=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(300) };
    void UpdateProgress() {
        if(progressText!=null)progressText.Text=detailed?scan.Report:scan.CoverSummary;
        if(!scan.CoversPending)update.Stop();
    }
    void DrawStartup() {
        if(!scan.HasStartup)return;
        var panel=Card("Play startup");
        Add(panel,TextLine("From app entry to each UI callback. These times overlap.",13,Muted));
        Space(panel,8);
        foreach(var step in scan.Startup()) {
            var value=TextLine(ScanRun.ValueOf(step),14,step.Milliseconds<0?Muted:Bright,true);
            value.Margin=new Thickness(12,0,0,0);
            Add(panel,Pair(TextLine(step.Label,14,Bright),value));
            Space(panel,4);
        }
        if(scan.FilterObservation!=""){
            Add(panel,TextLine(scan.FilterObservation,14,Bright,true));
            Add(panel,TextLine("Filters fill the search field. Only Check & play starts verification.",13,Muted));
        }
        if(scan.TransferMs>=0) {
            Space(panel,4);
            Add(panel,TextLine("Interface handoff · "+scan.TransferMs+" ms on the UI thread",14,scan.TransferMs>=100?Gold:Muted,true));
            if(scan.TransferMs>=100)Add(panel,TextLine("Typing can pause while the full interface opens.",13,Muted));
        }
        if(scan.SlowUi!=""){
            Space(panel,5);
            Add(panel,TextLine(scan.SlowUi,13,Gold,true));
        }
        Space(panel,8);
        progressText=Add(panel,TextLine(scan.CoverSummary,13,Bright));
        Space(panel,6);
        Add(panel,TextLine("Times exclude process startup and do not measure display or game launch.",13,Muted));
    }
    internal ScanDetailsDialog(ScanRun run,StartupTiming previous=null,bool allowRescan=false)
        :base(run.Summary,"Scan time excludes the final Play layout and cover loading.",690,730){
        scan=run;
        canRescan=allowRescan&&run.Partial&&!run.Failed;
        update.Tick+=delegate { UpdateProgress(); };
        Shown+=delegate { UpdateProgress(); if(scan.CoversPending)update.Start(); };
        Disposed+=delegate { update.Stop(); };
        Viewport.Focusable=true;
        AutomationProperties.SetName(Viewport,"Scan report");
        Root.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
            if(RescanKey(e.Key,Keyboard.Modifiers,e.IsRepeat)){e.Handled=true;return;}
            if(Keyboard.Modifiers!=System.Windows.Input.ModifierKeys.None)return;
            if(e.Key==Key.PageDown)Viewport.PageDown();
            else if(e.Key==Key.PageUp)Viewport.PageUp();
            else if(e.Key==Key.Home)Viewport.ScrollToTop();
            else if(e.Key==Key.End)Viewport.ScrollToBottom();
            else return;
            e.Handled=true;
        };
        toggle=ActionButton(Secondary,"Technical details",delegate {
            detailed=!detailed;
            toggle.Content=detailed?"Overview":"Technical details";
            Draw();
        });
        if(scan.HasStartup||previous!=null){
            var compare=ActionButton(Secondary,"Compare starts",delegate{
                if(IsDisposed)return;
                var reading=scan.HasStartup?scan.Reading():previous;
                if(reading!=null)using(var dialog=new StartupDialog(reading))dialog.ShowDialog(this);
            });
            string tip=scan.HasStartup?"Compare this startup with earlier timings":"View the original desktop start, before this scan";
            compare.ToolTip=tip;AutomationProperties.SetHelpText(compare,tip);
        }
        if(canRescan){
            var retry=ActionButton(Footer,"Rescan (F5)",()=>DialogResult=System.Windows.Forms.DialogResult.Retry);
            retry.ToolTip="Repeat the library scan with your current automatic setup settings.";
            AutomationProperties.SetHelpText(retry,(string)retry.ToolTip);
            AutomationProperties.SetAcceleratorKey(retry,"F5");
        }
        ActionButton(Footer,"Done",Close,true);
        Draw();
    }
    void Draw(){
        Body.Children.Clear();
        progressText=null;
        if(detailed||scan.Failed){
            toggle.Visibility=scan.Failed?Visibility.Collapsed:Visibility.Visible;
            progressText=Add(Card(),TextLine(scan.Report,14,Bright));
        } else {
            if(scan.Partial){
                var issues=Card();
                Add(issues,TextLine("What needs attention",16,Gold,true));
                Space(issues,6);
                Add(issues,TextLine((scan.Advice+scan.Notes).Trim()));
                if(canRescan){
                    Space(issues,5);
                    Add(issues,TextLine("Rescan uses your current automatic setup settings.",13,Muted));
                }else{
                    Space(issues,5);
                    Add(issues,TextLine("Close this report and retry from Play when the library is idle.",13,Muted));
                }
            }
            if(scan.Reopen!=null){
                var opened=Card("Last Play activation");
                Add(opened,TextLine(scan.Reopen.Summary,15,Violet,true));
                Space(opened,5);Add(opened,TextLine(scan.Reopen.Limits,13,Muted));
            }
            DrawStartup();
            var steps=scan.OverviewStages();
            if(steps.Length!=0){
                var chart=Card("Where the time went");
                long peak=steps.Max(s=>s.Milliseconds);
                foreach(var step in steps){
                    bool high=peak>0&&step.Milliseconds==peak;
                    var value=TextLine(step.Milliseconds.ToString("N0")+" ms",14,high?Mint:Bright,true);
                    value.Margin=new Thickness(12,0,0,0);
                    Add(chart,Pair(TextLine(step.Label,14,high?Mint:Bright,high),value));
                    Space(chart,3);
                    var track=Add(chart,new Grid{Height=4,Background=Line});
                    track.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(step.Milliseconds,GridUnitType.Star)});
                    track.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(Math.Max(1,peak)-step.Milliseconds,GridUnitType.Star)});
                    if(step.Milliseconds>0)Add(track,new Border{Background=high?Mint:Violet,CornerRadius=new CornerRadius(2)});
                    Space(chart,5);
                }
                if(steps.Any(s=>s.Label==ScanRun.WaitForWindow&&s.Milliseconds>=100)){
                    Space(chart,5);
                    Add(chart,TextLine("The background scan had finished. This wait ended when the window began applying the results.",13,Muted));
                }
            }
            if(!String.IsNullOrEmpty(scan.Indexes.Summary)){
                var wait=Card("Launcher index wait");
                Add(wait,TextLine(scan.Indexes.Summary,14,Bright));
                Space(wait,5);
                Add(wait,TextLine("Already included above. See Technical details for each source.",13,Muted));
            }
            var catalog=scan.Folders.LocalChecks();
            var launchers=scan.StoreFolders.LocalChecks();
            if(!String.IsNullOrEmpty(scan.MergeWait))
                launchers=scan.MergeWait+(launchers==""?"":"\n"+launchers);
            if(catalog!=""||launchers!=""||scan.SetupTail!=""){
                var checks=Card("Game folder checks");
                foreach(var entry in new[]{new{Label="Main library",Body=catalog},new{Label="Other launchers",Body=launchers}}){
                    if(entry.Body=="")continue;
                    Add(checks,TextLine(entry.Label,14,Violet,true));
                    Space(checks,3);
                    Add(checks,TextLine(entry.Body));
                    Space(checks,5);
                }
                if(scan.SetupTail!=""){
                    Add(checks,TextLine(scan.SetupTail,14,Bright));
                    Space(checks,5);
                }
                Add(checks,TextLine("These checks can overlap and are included in the scan time above.",13,Muted));
            }
        }
        Viewport.ScrollToTop();
    }
#if FRAMEDECK_TEST
    internal bool ShowEndForTest(){
        Viewport.ScrollToBottom();
        Root.UpdateLayout();
        return Viewport.VerticalOffset>0&&Viewport.VerticalOffset>=Viewport.ScrollableHeight-1;
    }
#endif
}

partial class Deck {
    ScanRun activeScan,lastScan;
    StartupTiming desktopTiming;
    void ReplaceReport(ScanRun run){
        // Keep only numeric timing data after a rescan, never the old catalog or title cache.
        if(lastScan!=null&&lastScan.HasStartup)desktopTiming=lastScan.Reading();
        lastScan=run;
    }
    DispatcherTimer scanTick;
    Action paintScan;

    void StartProgress(ScanRun run){
        activeScan=run;
        scanTick=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(view==null?125:40)};
        var timer=scanTick;
        timer.Tick+=delegate{
            if(IsDisposed||Disposing||activeScan!=run){timer.Stop();return;}
            if(activeScan==run&&paintScan!=null&&page==PlayPage){
                paintScan();
                if(run.Read().Names.Length!=0)timer.Interval=TimeSpan.FromMilliseconds(125);
            }
        };
        scanTick.Start();
    }
    void EndProgress(ScanRun run,Exception error,List<string> notes){
        if(run!=activeScan)return;
        scanTick.Stop();scanTick=null;paintScan=null;
        if(run.HasDesktopEntry)run.GameCount=games.Count(SetupResult.Include);
        run.Finish(error,notes,games.Count(g=>g.Incomplete),games.Count(g=>g.Deferred));ReplaceReport(run);activeScan=null;
        if(error==null)run.DescribePartial(games);
    }
    bool CanRetryScan(ScanRun report){
        return report!=null&&report==lastScan&&report.Partial&&!report.Failed&&
            !IsDisposed&&!Disposing&&!busy&&!polling&&!diskStopped&&!checkingLaunch&&activeScan==null;
    }
    Button ScanReport(){
        var scan=lastScan;
        var b=Btn(scan.Summary,"\uE9D9",()=>{
            using(var dialog=new ScanDetailsDialog(scan,desktopTiming,CanRetryScan(scan))){
                if(dialog.ShowDialog(this)!=System.Windows.Forms.DialogResult.Retry)return;
            }
            // The report may have become stale during its modal message loop.
            if(CanRetryScan(scan))Scan();
            else if(!IsDisposed&&!Disposing)Notify("The library changed or is busy. Check the latest scan before retrying.");
        },false,true,"View scan stages and warnings");
        b.Foreground=scan.Failed||scan.Partial?Amber:Muted;
        AutomationProperties.SetName(b,scan.Summary);
        b.ToolTip=scan.Summary+"   ·   View stages and warnings";
        return b;
    }
    void DrawScan(ScanRun run){
        var content=Stack();
        Put(globalBody,Box(content,13,Surface,12));
        var elapsed=Txt("",16,Purple,true);
        Put(content,Pair(Txt("Play    /    Updating library",15,White,true),elapsed));Gap(content,7);
        var title=Put(content,Txt("",18,White,true));Gap(content,8);
        var bar=Put(content,new ProgressBar{Minimum=0,Maximum=1,Height=4,BorderThickness=new Thickness(0),Background=LineColor,Foreground=Purple});
        AutomationProperties.SetName(bar,"Current scan stage");
        Gap(content,8);
        var info=Put(content,Txt("Search while the library loads. Setup stays locked during checks.",14,White));
        Gap(globalBody,16);
        var searchBox=Put(globalBody,new Grid());
        var field=homeSearch=Put(searchBox,new TextBox{Text=homeQuery,Background=Dark,Foreground=White,CaretBrush=White,
            BorderBrush=LineColor,Padding=new Thickness(40,10,40,10),FontSize=16,MaxLength=100});
        field.Style=(Style)view.Resources["PlaySearch"];field.Background=Surface;
        var glass=Put(searchBox,Glyph("\uE721",16,Muted));
        glass.Margin=new Thickness(14,0,0,0);glass.HorizontalAlignment=HorizontalAlignment.Left;glass.IsHitTestVisible=false;
        var placeholder=Put(searchBox,Txt("Find a game as it loads     ·     Ctrl F",15,Muted));
        placeholder.Margin=new Thickness(42,0,0,0);placeholder.IsHitTestVisible=false;
        var clear=Put(searchBox,Btn("","\uE711",()=>{
            if(activeScan==run&&field==homeSearch&&!checkingLaunch){field.Clear();field.Focus();}
        },false,true,"Clear startup search"));
        clear.HorizontalAlignment=HorizontalAlignment.Right;clear.Margin=new Thickness(0,0,5,0);
        AutomationProperties.SetName(field,"Search incoming titles");
        var hint=Put(globalBody,Txt("",13,Muted));hint.Margin=new Thickness(0,12,0,12);
        var early=Put(globalBody,new System.Windows.Controls.Primitives.UniformGrid{Columns=3,Margin=new Thickness(-5,0,-5,10)});
        var more=Put(globalBody,Txt("More titles   /   Select to filter",13,Muted,true));
        more.Margin=new Thickness(0,4,0,10);
        var titles=Put(globalBody,new WrapPanel());
        var filter=new TitleFilter();
        bool observationQueued=false;
        // Scope both controls and artwork to immutable offers, never to a name or app id.
        var previews=new Dictionary<ScanRun.StartTitle,Game>();
        var offers=new Dictionary<ScanRun.StartTitle,Button>();
        Action<Button> retire=button=>{
            var request=button.Tag as GameArt.CoverRequest;
            if(request!=null)request.Retire();
            if(button.IsMouseCaptured)button.ReleaseMouseCapture();
            early.Children.Remove(button);
        };
        retirePlayArt=delegate {
            foreach(var button in offers.Values)retire(button);
            offers.Clear();previews.Clear();
        };
        string[] chipNames=null,chipCache=null;
        string[] liveChips=null,oldChips=null;
        string[] prior=null,lastCache=null;
        ScanRun.StartTitle[] picks=null;
        paintScan=delegate{
            if(activeScan!=run||field!=homeSearch)return;
            var now=run.Read();
            title.Text=run.Indexes.StageTitle(now.Stage)+(now.Total==0?"":"   ·   "+now.Done+" / "+now.Total);
            elapsed.Text=now.Elapsed;
            bar.IsIndeterminate=now.Total==0;
            bar.Value=now.Total==0?0:(double)now.Done/now.Total;
            if(!observationQueued&&run.NeedsObservation(now.Choices!=null&&now.Choices.Length>0,!now.PreviewFailed&&(titles.Children.Count>0||now.Names!=prior||now.Cached!=lastCache))) {
                observationQueued=true;
                field.Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(delegate {
                    observationQueued=false;
                    if(activeScan!=run||!busy||!SearchReady(field))return;
                    var snapshot=run.Read();
                    bool filterReady=!snapshot.PreviewFailed&&snapshot.Names==prior&&snapshot.Cached==lastCache&&
                        titles.Children.OfType<Button>().Any(b=>b.IsVisible&&b.IsHitTestVisible&&b.Focusable&&b.IsEnabled);
                    bool offer=picks!=null&&snapshot.Choices==picks&&
                        early.Children.OfType<Button>().Any(b=>b.IsVisible&&b.IsHitTestVisible&&b.Focusable&&b.IsEnabled);
                    run.ControlsReady(Stopwatch.GetTimestamp(),offer,filterReady);
                }));
            }
            if(now.Names==prior&&picks==now.Choices&&now.Cached==lastCache)return;
            lastCache=now.Cached;
            if(picks!=now.Choices)previews.Clear();
            prior=now.Names;picks=now.Choices;
            var terms=new Terms(field.Text);
            var matches=terms.Raw.Length==0?prior.ToList():prior.Where(n=>filter.Matches(n,terms)).ToList();
            ShowPart(clear,field.Text.Length>0);ShowPart(placeholder,field.Text.Length==0);
            bool returnFocus=early.IsKeyboardFocusWithin||titles.IsKeyboardFocusWithin;
            var ordered=picks==null?new ScanRun.StartTitle[0]:EarlyChoices(picks,matches,terms,shelf);
            foreach(var gone in offers.Keys.Where(key=>!ordered.Contains(key)).ToArray()){
                retire(offers[gone]);offers.Remove(gone);
            }
            var offered=new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
            info.Text="Search while the library loads. Setup stays locked during checks.";
            for(int slot=0;slot<ordered.Length;slot++){
                var pick=ordered[slot];
                offered.Add(pick.Name);
                Button b;
                if(!offers.TryGetValue(pick,out b)){
                    b=Put(early,Btn("",null,delegate{
                        if(field==homeSearch&&activeScan==run&&early.Children.Contains(b)&&run.Read().Choices==picks)
                            StartSelected(run,pick);
                    },false,false,"Verify the current installation and launch through Steam"));
                    b.Margin=new Thickness(5);b.Padding=new Thickness(9);
                    b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                    b.Background=Surface;b.BorderBrush=LineColor;
                    var row=Stack();
                    var head=Stack(true);
                    bool pinned=shelf!=null&&shelf.Pinned(pick.Key);
                    var tag=pinned?"PINNED":shelf!=null&&shelf.Last(pick.Key)>0?"RECENT":"STEAM";
                    Put(head,Glyph(pinned?"\uE735":"\uE7FC",13,pinned?Amber:Muted));
                    Put(head,Txt("   "+tag,11,pinned?Amber:Muted,true));
                    Put(row,head);Gap(row,4);
                    Put(row,OneLine(pick.Name,16,White,true));
                    Gap(row,5);
                    var act=Put(row,Stack(true));Put(act,Glyph("\uE768",13,Purple));
                    Put(act,Txt("   Check & play",13,Purple,true));
                    // A cache-only art key has no install, command or path to game files.
                    Game preview;
                    if(!previews.TryGetValue(pick,out preview))
                        previews[pick]=preview=new Game{AppId=pick.Id,SteamBase=pick.CacheRoot,Deferred=true};
                    var panel=new DockPanel();
                    var cover=Put(panel,new Border{Width=48,Height=72,Margin=new Thickness(0,0,10,0),
                        CornerRadius=new CornerRadius(5),Background=Dark});
                    var monogram=Txt(System.Globalization.StringInfo.GetNextTextElement(pick.Name),20,Purple,true);
                    monogram.HorizontalAlignment=HorizontalAlignment.Center;
                    cover.Child=monogram;
                    var art=new GameArt.CoverRequest((img,attempted)=>{
                        if(!attempted||img==null||activeScan!=run||field!=homeSearch||!early.Children.Contains(b)||
                            run.Read().Choices!=picks)return;
                        cover.Child=null;cover.Background=new System.Windows.Media.ImageBrush(img){
                            Stretch=img.Width>img.Height?System.Windows.Media.Stretch.Uniform:System.Windows.Media.Stretch.UniformToFill};
                    });
                    b.Tag=art;offers.Add(pick,b);
                    GameArt.Read(preview,false,null,true,false,art);
                    row.VerticalAlignment=VerticalAlignment.Center;Put(panel,row);
                    b.Content=panel;AutomationProperties.SetName(b,"Check and play "+pick.Name+" via Steam");
                }
                if(early.Children[slot]!=b){
                    if(b.IsMouseCaptured)b.ReleaseMouseCapture();
                    early.Children.Remove(b);
                    early.Children.Insert(slot,b);
                }
            }
            if(early.Children.Count!=0)info.Text="Check one game now while the rest load. Press ↓ from search to focus the first result.";
            ShowPart(early,early.Children.Count!=0);
            hint.Text=now.PreviewFailed?"Early results unavailable. Your search will carry over.":prior.Length==0?"Waiting for titles…":now.Previous?matches.Count+" from the last scan   ·   Out of date until checked":matches.Count==0?"No matches yet. Other launchers may still be loading.":
                matches.Count+" provisional titles   ·   Ctrl+F to search   ·   Results may change";
            var live=matches.Where(n=>!offered.Contains(n)).Take(picks==null?16:10).ToArray();
            var cached=new string[0];
            if(now.Cached.Length!=0){
                var knownTitles=new HashSet<string>(prior,StringComparer.OrdinalIgnoreCase);
                var old=now.Cached.Where(n=>!knownTitles.Contains(n)&&(terms.Raw.Length==0||
                    filter.Matches(n,terms))).ToList();
                if(old.Count>0){
                    hint.Text=(prior.Length==0?"":matches.Count+" provisional   ·   ")+old.Count+" cached   ·   Search only until rechecked";
                    cached=old.Take(6).ToArray();
                }
            }
            if(prior!=chipNames||now.Cached!=chipCache||!live.SequenceEqual(liveChips)||!cached.SequenceEqual(oldChips)){
                chipNames=prior;chipCache=now.Cached;liveChips=live;oldChips=cached;
                titles.Children.Clear();
                foreach(string name in live){
                    var captured=prior;
                    Button chip=null;
                    chip=Put(titles,Btn("",null,delegate{
                        if(!titles.Children.Contains(chip)||activeScan!=run||field!=homeSearch||run.Read().Names!=captured||name.Length>field.MaxLength)return;
                        field.Text=name;field.CaretIndex=field.Text.Length;field.Focus();
                    },false,true,"Filter by title only"));
                    chip.IsEnabled=name.Length>0&&name.Length<=field.MaxLength;
                    var text=OneLine(name,14,White,true);text.MaxWidth=235;
                    chip.Content=text;chip.Margin=new Thickness(0,0,8,8);
                    chip.Background=Surface;chip.Padding=new Thickness(12,9,12,9);
                    AutomationProperties.SetName(chip,"Filter incoming titles by "+name);
                    AutomationProperties.SetHelpText(chip,"Search only. Wait for verification before launching.");
                }
                foreach(string name in cached){
                    Button chip=null;
                    chip=Put(titles,Btn("",null,delegate{
                        if(!titles.Children.Contains(chip)||activeScan!=run||homeSearch!=field||name.Length>field.MaxLength||
                            run.Read().Cached!=now.Cached||run.Read().Names!=now.Names||lastCache!=now.Cached||prior!=now.Names)return;
                        field.Text=name;field.CaretIndex=name.Length;field.Focus();
                    },false,true,"Cached title only. Wait for a new check to play."));
                    chip.IsEnabled=name.Length<=field.MaxLength;
                    var titleText=OneLine("Cached   ·   "+name,13,Muted);
                    titleText.MaxWidth=230;chip.Content=titleText;
                    AutomationProperties.SetName(chip,"Filter cached title "+name);
                }
            }
            ShowPart(more,early.Children.Count!=0&&titles.Children.Count!=0);
            if(returnFocus&&!early.IsKeyboardFocusWithin&&!titles.IsKeyboardFocusWithin&&!checkingLaunch&&field.IsVisible)field.Focus();
        };
        field.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
            if(e.Key!=Key.Down||e.IsRepeat||Keyboard.Modifiers!=System.Windows.Input.ModifierKeys.None||activeScan!=run||
                field!=homeSearch||checkingLaunch||run.Read().Choices!=picks)return;
            var first=early.Children.OfType<Button>().Concat(titles.Children.OfType<Button>()).FirstOrDefault(b=>b.IsEnabled);
            if(first!=null){e.Handled=true;first.Focus();first.BringIntoView();}
        };
        field.TextChanged+=delegate{
            if(activeScan!=run||field!=homeSearch)return;
            homeGroup=homeOffset=0;homeStore=null;featured=null;homeQuery=field.Text;prior=null;paintScan();
        };
        paintScan();
    }
}
