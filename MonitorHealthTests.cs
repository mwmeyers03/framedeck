using System;
using System.Diagnostics;
using System.Threading;

static class MonitorHealthTests {
    static int Client(string action){
        using(var me=Process.GetCurrentProcess())
        using(var client=Process.Start(new ProcessStartInfo(me.MainModule.FileName,action){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true})){
            Check(client.WaitForExit(8500),"maintenance client timed out");
            return client.ExitCode;
        }
    }
    static void Check(bool result,string label){if(!result)throw new Exception("Game watch: "+label);}
    internal static void Run(){
        Check(System.Diagnostics.FileVersionInfo.GetVersionInfo(typeof(Deck).Assembly.Location).FileBuildPart==Deck.BuildNumber,"release version metadata matches monitor");
        var metadata=FileVersionInfo.GetVersionInfo(typeof(Deck).Assembly.Location);
        Check(metadata.ProductVersion==Deck.ProductRelease&&typeof(Deck).Assembly.GetName().Version.ToString(3)==Deck.ProductRelease&&
            metadata.FileVersion==new Version(Deck.ProductRelease).ToString(2)+"."+Deck.BuildNumber+".0"&&
            Deck.ReleaseLabel=="FrameDeck "+Deck.ProductRelease&&Deck.FileIdentity==Deck.ReleaseLabel+" · build "+Deck.BuildNumber&&
            metadata.Comments==Deck.FileIdentity,"Explorer, assembly, displayed version and upgrade counter agree");
        Console.WriteLine("PASS product, assembly, file version and installer build identity");
        var linked=new Game{Scaling=new ScalingLink{File="game.exe"}};
        Check(Deck.HealthMatch(linked,15)&&!Deck.HealthMatch(linked,14),"matched filter");
        linked.Scaling.NeedsProof=true;
        Check(!Deck.HealthMatch(linked,15)&&Deck.HealthMatch(linked,14),"pending evidence filter");
        linked.Scaling.Issue="conflict";
        Check(Deck.HealthMatch(linked,13)&&!Deck.HealthMatch(linked,14),"conflict overrides proof");
        Check(Deck.HealthMatch(new Game{RecompListing=true},13),"uncertain launcher");
        var damaged=new Game{HasEncore=true,Incomplete=true};
        Check(Deck.HealthMatch(damaged,13)&&!Deck.HealthMatch(damaged,16),"marker alone insufficient");
        var tracker=new MonitorHealth();
        DateTime now=DateTime.UtcNow;
        Check(tracker.State(now,false,false,false,false)=="Off","disabled");
        Check(tracker.State(now,true,false,false,false)=="Waiting for first check","not ready yet");
        tracker.Record(now,false);
        Check(!tracker.Overdue(now.AddMinutes(2)),"threshold");
        Check(tracker.State(now.AddMinutes(3),true,false,false,false)=="Check overdue","stale poll");
        tracker.Record(now.AddMinutes(3),false);
        Check(tracker.Gaps==1&&tracker.Checks==2,"one interrupted check");
        tracker.Record(now.AddMinutes(4),true);
        Check(tracker.State(now.AddHours(1),true,false,true,false).StartsWith("Waiting for gameplay"),"intentional pause");
        tracker.Record(now.AddHours(2),false);
        Check(tracker.Checks==3&&tracker.Gaps==1&&!tracker.Deferred,"resumed");
        tracker.Failed=true;
        Check(tracker.State(now,true,false,false,false)=="Check failed","error");
        Check(tracker.State(now,true,true,false,true).StartsWith("Stopped"),"disk stop precedence");
        tracker.Record(now.AddHours(2),false);
        Check(!tracker.Failed,"recovered");
        Check(MonitorHealth.Bounded(()=>2,1000)==2,"propagate exit status");
        Check(MonitorHealth.Bounded(()=>{Thread.Sleep(200);return 0;},10)==4,"bounded timeout");
        using(var me=Process.GetCurrentProcess())
        using(var received=new AutoResetEvent(false))
        using(var server=new IdleRequest(()=>received.Set())){
            Check(!IdleRequest.Permit(me.Id),"no unsolicited close");
            Check(IdleRequest.Send(me.Id,()=>{Check(received.WaitOne(2000),"receipt");return false;})==3,"busy");
            Check(!IdleRequest.Permit(me.Id),"cancel queued close after timeout");
            Check(IdleRequest.Send(me.Id,()=>received.WaitOne(2000)&&IdleRequest.Permit(me.Id)&&!IdleRequest.Permit(me.Id))==0,"one use only");
        }
        Check(WatchPulse.Status(0,16,18)=="unresponsive","stale heartbeat");
        Check(WatchPulse.Status(0,0,121)=="overdue","delayed snapshot");
        Check(WatchPulse.Status(4,0,3600)=="playing","playing");
        Check(WatchPulse.UpdateLabel("watching",Deck.BuildNumber,UpdateState.Candidate)=="candidate"&&
            WatchPulse.UpdateLabel("watching",Deck.BuildNumber,UpdateState.Window)=="window"&&
            WatchPulse.UpdateLabel("watching",Deck.BuildNumber,UpdateState.Busy)=="busy","update diagnostics");
        Check(WatchPulse.UpdateLabel("watching",0,UpdateState.Candidate)=="unknown"&&
            WatchPulse.UpdateLabel("unresponsive",Deck.BuildNumber,UpdateState.Candidate)=="unknown"&&
            WatchPulse.UpdateLabel("watching",Deck.BuildNumber,(UpdateState)123)=="unknown"&&
            WatchPulse.UpdateLabel("overdue",Deck.BuildNumber,UpdateState.Candidate)=="watcher","reject expired or incompatible update snapshots");
        using(var me=Process.GetCurrentProcess())
        using(var pulse=new WatchPulse()){
            var first=new MonitorHealth();
            first.Record(now,true);
            pulse.Publish(first,true,false,true,false,UpdateState.Gameplay);
            Check(WatchPulse.Report(me.Id)==1,"paused before first check is not ready");
            first.Record(now.AddHours(-1),false);
            first.Record(now,true);
            pulse.Publish(first,true,false,true,false,UpdateState.Gameplay);
            Check(WatchPulse.Report(me.Id)==0,"long session is an intentional hold");
            first.NextCheck(DateTime.UtcNow,DateTime.UtcNow.AddSeconds(25),false);
            pulse.Publish(first,true,false,false,true,UpdateState.Busy);
            Check(WatchPulse.Report(me.Id)==0,"old inventory age excluded while resuming");
            tracker.Record(DateTime.UtcNow,false);
            pulse.Publish(tracker,true,false,false,false,UpdateState.Candidate);
            Check(WatchPulse.Report(me.Id)==0,"fresh shared snapshot");
            Check(Client("--status")==0,"read active instance");
            pulse.Publish(tracker,true,true,false,false);
            Check(WatchPulse.Report(me.Id)==1,"disk error in shared snapshot");
            Check(Client("--status")==1,"external disk stop");
            using(var busy=new IdleRequest(()=>{})){
                Check(Client("--exit-if-idle")==3&&!IdleRequest.Permit(me.Id),"busy instance stays open");
            }
        }
        Console.WriteLine("PASS Game watch health, timeout and idle exit");
    }
}
