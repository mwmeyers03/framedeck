using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

[assembly:System.Reflection.AssemblyTitle("FrameDeck")]
[assembly:System.Reflection.AssemblyProduct("FrameDeck")]
[assembly:System.Reflection.AssemblyVersion(Deck.ProductRelease+".0")]
[assembly:System.Reflection.AssemblyInformationalVersion(Deck.ProductRelease)]
[assembly:System.Reflection.AssemblyFileVersion("2.6.165.0")]
[assembly:System.Reflection.AssemblyDescription(Deck.FileIdentity)]

sealed class MonitorHealth {
    internal DateTime Last;
    internal int Checks,Gaps;
    internal bool Failed,Deferred;
    DateTime resumed;
    // Wake the first pass after a hold, preserving an error's retry deadline.
    internal DateTime NextCheck(DateTime now,DateTime due,bool playing){
        if(!Deferred||playing||resumed!=default(DateTime))return due;
        resumed=now;
        return Failed?due:now;
    }
    internal void Record(DateTime now,bool skipped){
        if(skipped){Deferred=true;resumed=default(DateTime);return;}
        if(Overdue(now))Gaps++;
        resumed=default(DateTime);
        Last=now;Checks++;Failed=Deferred=false;
    }
    internal bool Overdue(DateTime now){
        var since=Deferred?resumed:Last;
        return since!=default(DateTime)&&now-since>TimeSpan.FromMinutes(2);
    }
    internal string State(DateTime now,bool enabled,bool stopped,bool playing,bool scanning){
        if(stopped)return "Stopped after a disk error";
        if(!enabled)return "Off";
        if(Failed)return "Check failed";
        if(playing&&Deferred)return "Waiting for gameplay to finish";
        if(Overdue(now))return "Check overdue";
        if(scanning)return "Scanning";
        if(Deferred)return "Resuming after gameplay";
        return Checks==0?"Waiting for first check":"Watching";
    }
    internal string Summary(){
        if(Checks==0)return "No completed checks this session.";
        return "Last checked "+Last.ToLocalTime().ToString("T")+"    ·    "+Checks+" completed this session    ·    "+Gaps+" gaps over 2 min";
    }
    internal static int Bounded(Func<int> work,int timeout){
        int code=1;
        var worker=new Thread(new ThreadStart(delegate{
            try{code=work();}
            catch(Exception e){Console.WriteLine(Game.DiskFault(e)?"status=disk_error":"status=error");}
        })){IsBackground=true};
        worker.Start();
        if(worker.Join(timeout))return code;
        Console.WriteLine("status=timeout");return 4;
    }
    internal static int Check(){return Check(false);}
    internal static int Check(bool details){
        if(details)Hardware.Detect();
        string home=RuntimeSet.Home;
        var watch=InstallWatch.Load(home);
        if(watch==null||!AutoInstall.Full(home)){Console.WriteLine("status=disabled");return 2;}
        string common=Deck.DefaultRoot();
        if(!File.Exists(Path.Combine(home,"exclude.txt"))||!watch.Drives.Contains(Path.GetPathRoot(common),StringComparer.OrdinalIgnoreCase)){
            Console.WriteLine("status=review_drives");return 1;
        }
        var warnings=new List<string>();
        var notices=new List<Game>();
        var entries=watch.Snapshot(common,notices);
        var games=Catalog.Scan(common,watch.Drives.ToList(),new List<string>(),warnings,false);
        games.AddRange(notices);
        if(watch.Other)OtherStores.Merge(common,games,entries.Where(x=>x.Launcher!=null));
        if(details)ReportRows(games,home,watch,Console.Out);
        bool partial=warnings.Count!=0||!games.Any(g=>!g.Deferred&&g.Install!=null&&!g.Incomplete);
        Console.WriteLine("status="+(partial?"incomplete":"checked")+" drives="+watch.Drives.Length+
            " other_stores="+watch.Other+" entries="+games.Count+" deferred="+games.Count(g=>g.Deferred)+
            " encore_verified="+games.Count(Deck.VerifiedEncore)+" encore_review="+games.Count(g=>g.HasEncore&&!Deck.VerifiedEncore(g))+
            " lsfg_matched="+games.Count(g=>g.Scaling!=null&&g.Scaling.Matched)+
            " lsfg_review="+games.Count(g=>g.ReviewScaling)+" lsfg_waiting="+games.Count(g=>g.Scaling!=null&&g.Scaling.NeedsProof)+
            " recomp="+games.Count(g=>g.Recomp||g.RecompListing)+" fatal_reports="+games.Count(g=>g.RecompCrash)+
            " warnings="+warnings.Count);
        return partial?1:0;
    }
    static string Line(string value){
        return new string((value??"").Select(c=>Char.IsControl(c)||c=='|'?' ':c).ToArray());
    }
    internal static void ReportRows(IEnumerable<Game> games,string home,InstallWatch watch,TextWriter output){
        var ls=File.Exists(Lossless.FileName)?Lossless.Survey(Lossless.FileName):null;
        bool coverage=AdaptiveCoverage.Active(home,watch);
        output.WriteLine("GPU="+Hardware.Current.Family+" AutoLSFG="+coverage+" AutoFG="+GameFrameSettings.Automatic(home));
        int review=0,play=0,configured=0,other=0;
        foreach(var g in games.Where(SetupResult.Include)){
            // An unavailable entry still belongs in Health. Describe it
            // from the inventory, without following a link or loading a DLL.
            if(!g.Deferred&&!g.Incomplete&&!g.Ambiguous&&!g.Desktop&&g.Install!=null){
                Deck.SnapshotMod(g);
                g.AutoScaleScope=coverage&&AdaptiveCoverage.Scope(home,watch,g,ls);
                g.ReadProfile(ls);
            }
            var row=SetupResult.Describe(g,Hardware.Current,null);
            if(row.Group==SetupGroup.Configured){configured++;continue;}
            if(row.Group==SetupGroup.Review)review++;
            else if(row.Group==SetupGroup.Play)play++;
            else other++;
            output.WriteLine("{0} | {1} | {2} | {3}",Line(g.Name),row.Group,Line(row.Title),Line(row.Detail));
        }
        output.WriteLine("health_review="+review+" play_once="+play+" configured="+configured+" other="+other);
    }
}

// A maintenance client may ask only its own running build to exit. The server
// rechecks the request on the UI thread after all slow process checks.
sealed class IdleRequest : IDisposable {
    EventWaitHandle request;
    RegisteredWaitHandle registration;
    static string Name(int pid){return @"Local\FrameDeck.Idle."+pid;}
    internal static bool Permit(int pid){
        EventWaitHandle pending;
        if(!EventWaitHandle.TryOpenExisting(Name(pid)+".pending",out pending))return false;
        using(pending)return pending.WaitOne(0);
    }
    internal IdleRequest(Action notify){
        using(var self=Process.GetCurrentProcess())
            request=new EventWaitHandle(false,EventResetMode.AutoReset,Name(self.Id));
        registration=ThreadPool.RegisterWaitForSingleObject(request,delegate{
            try{notify();}catch(InvalidOperationException){}
        },null,Timeout.Infinite,false);
    }
    public void Dispose(){registration.Unregister(null);request.Dispose();}
    internal static int Send(int pid,Func<bool> wait){
        EventWaitHandle server;
        if(!EventWaitHandle.TryOpenExisting(Name(pid),out server))return 3;
        bool first;
        using(server)
        using(var permit=new EventWaitHandle(true,EventResetMode.AutoReset,Name(pid)+".pending",out first)){
            if(!first)return 3;
            try{server.Set();return wait()?0:3;}
            finally{permit.Reset();}
        }
    }
    internal static int Contact(bool exit){
        using(var self=Process.GetCurrentProcess()){
            var all=Process.GetProcessesByName(self.ProcessName);
            try{
                foreach(var p in all){
                    if(p.Id==self.Id||p.SessionId!=self.SessionId||
                        !String.Equals(p.MainModule.FileName,Application.ExecutablePath,StringComparison.OrdinalIgnoreCase))continue;
                    if(!exit)return WatchPulse.Report(p.Id);
                    return Send(p.Id,()=>p.WaitForExit(4000));
                }
            }finally{foreach(var p in all)p.Dispose();}
        }
        return 3;
    }
}

enum UpdateState { Unknown, Window, Busy, Gameplay, Watcher, Candidate }

partial class Deck {
    // The installer compares FileBuildPart, and the watch protocol uses the same integer.
    internal const int BuildNumber=165;
    internal const string ProductRelease="2.6.0";
    internal const string ReleaseLabel="FrameDeck "+ProductRelease;
    internal const string FileIdentity=ReleaseLabel+" · build 165";
    internal const string TrayLabel="FrameDeck "+ProductRelease;
    MonitorHealth health=new MonitorHealth();
    IdleRequest idleListener;
    WatchPulse pulse;
    void PublishPulse(){
        if(pulse==null)return;
        try{pulse.Publish(health,steamWatch!=null,diskStopped,WatchPlaying,busy||polling,UpdateReadiness());}
        catch(Exception){pulse.Dispose();pulse=null;}
    }
    // A candidate still needs the process checks below immediately before exit.
    UpdateState UpdateReadiness(){
        if(IsDisposed||Disposing)return UpdateState.Unknown;
        if(Visible||!Enabled||finder!=null||OwnedForms.Length!=0||openMenu!=null&&openMenu.IsOpen||
           tray.ContextMenuStrip!=null&&tray.ContextMenuStrip.Visible)return UpdateState.Window;
        if(busy||polling||readingProfiles||readingRecomp||checkingScale||checkingLaunch||auditToken!=null||
           readingApps||readingRenderers||fourOpening||fourChecking||fourPicking||streamChecking||shotPending)return UpdateState.Busy;
        if(WatchPlaying)return UpdateState.Gameplay;
        if(diskStopped||!inventoryLoaded||games.Count==0||steamWatch==null||watchReady==null||health.Failed||health.Deferred||
            health.Checks==0||health.Overdue(DateTime.UtcNow))return UpdateState.Watcher;
        return UpdateState.Candidate;
    }
    bool IdleForUpdate(){return UpdateReadiness()==UpdateState.Candidate;}
    void TryIdleExit(){
        try{
            if(!IdleForUpdate()||InstallWatch.ActiveGame(games)||Lossless.ActiveProfileRunning()||
                Lossless.Running("Lichii")||Lossless.Running("Eden")||Lossless.Running("vodka")||Lossless.Running("longshot-game"))return;
            using(var self=Process.GetCurrentProcess())
                if(IdleForUpdate()&&IdleRequest.Permit(self.Id))Close();
        }catch(Exception e){if(Game.DiskFault(e))HaltMonitoring();}
    }
}

// An in-memory snapshot permits an independent health check with no game I/O.
// The single writer changes the sequence before and after every update.
sealed class WatchPulse : IDisposable {
    MemoryMappedFile map;
    MemoryMappedViewAccessor data;
    int sequence;
    static string Name(int pid){return @"Local\FrameDeck.WatchPulse."+pid;}
    internal WatchPulse(){
        using(var self=Process.GetCurrentProcess())map=MemoryMappedFile.CreateNew(Name(self.Id),64);
        try{data=map.CreateViewAccessor();}
        catch{map.Dispose();throw;}
    }
    internal static int Code(MonitorHealth health,bool enabled,bool stopped,bool playing,bool scanning,DateTime now){
        if(stopped)return 1;
        if(!enabled)return 2;
        if(health.Failed)return 3;
        if(!health.Deferred)return scanning?5:0;
        if(playing)return 4;
        // Last remains the last real inventory. During resume the age of
        // that check includes play, so use the independent resume deadline.
        return health.Overdue(now)?7:6;
    }
    internal void Publish(MonitorHealth health,bool enabled,bool stopped,bool playing,bool scanning,UpdateState update=UpdateState.Unknown){
        DateTime now=DateTime.UtcNow;
        data.Write(0,++sequence);Thread.MemoryBarrier();
        data.Write(8,now.Ticks);data.Write(16,health.Last.Ticks);
        data.Write(24,health.Checks);data.Write(28,health.Gaps);
        data.Write(32,Code(health,enabled,stopped,playing,scanning,now));
        data.Write(36,Deck.BuildNumber);data.Write(40,(int)update);
        Thread.MemoryBarrier();data.Write(0,++sequence);
    }
    internal static string Status(int state,long pulseAge,long checkAge){
        if(pulseAge<0||pulseAge>15)return "unresponsive";
        if(state==1)return "disk_stopped";
        if(state==2)return "disabled";
        if(state==3)return "failed";
        if(state==4)return "playing";
        if(state==6)return "scanning";
        if(state==7||checkAge>120)return "overdue";
        if(state==5)return "scanning";
        return checkAge<0?"starting":"watching";
    }
    internal static string UpdateLabel(string status,int build,UpdateState update){
        if(build!=Deck.BuildNumber||status=="unresponsive"||!Enum.IsDefined(typeof(UpdateState),update))return "unknown";
        if(update==UpdateState.Candidate&&status!="watching")return "watcher";
        return update.ToString().ToLowerInvariant();
    }
    internal static int Report(int pid){
        using(var m=MemoryMappedFile.OpenExisting(Name(pid),MemoryMappedFileRights.Read))
        using(var view=m.CreateViewAccessor(0,64,MemoryMappedFileAccess.Read)){
            for(int i=0;i<10;i++){
                int seq=view.ReadInt32(0);
                if(seq==0||(seq&1)!=0){Thread.Sleep(10);continue;}
                Thread.MemoryBarrier();
                long time=view.ReadInt64(8),last=view.ReadInt64(16);
                int count=view.ReadInt32(24),gaps=view.ReadInt32(28),state=view.ReadInt32(32);
                int build=view.ReadInt32(36),update=view.ReadInt32(40);
                Thread.MemoryBarrier();
                if(seq!=view.ReadInt32(0))continue;
                long now=DateTime.UtcNow.Ticks;
                long age=(now-time)/TimeSpan.TicksPerSecond,elapsed=last==0?-1:(now-last)/TimeSpan.TicksPerSecond;
                string status=Status(state,age,elapsed);
                Console.WriteLine("status="+status+" heartbeat_seconds="+age+" check_seconds="+elapsed+" checks="+count+" gaps="+gaps+
                    " build="+build+" update="+UpdateLabel(status,build,(UpdateState)update));
                return count>0&&(status=="watching"||status=="playing"||status=="scanning")?0:1;
            }
        }
        return 3;
    }
    public void Dispose(){data.Dispose();map.Dispose();}
}
