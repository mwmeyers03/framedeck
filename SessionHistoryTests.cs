using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

// Synthetic sessions. File tests use only disposable workspace fixtures.
static class SessionHistoryTests {
    static readonly DateTime Launch=new DateTime(2020,8,20,23,59,40,DateTimeKind.Local);
    static readonly CultureInfo Invariant=CultureInfo.InvariantCulture;
    static Live.Owner Owner(int pid=456,int offset=0){
        return new Live.Owner{id=pid,executable="Test.exe",startedAt=Launch.AddMinutes(offset).ToUniversalTime().ToString("o",Invariant)};
    }
    static string At(int ms){
        return "["+Launch.AddMilliseconds(ms).ToString("yyyy-MM-dd HH:mm:ss.fff",Invariant)+"] [tid=5 tick=11] ";
    }
    static int Factor(int ms,bool mixed){return !mixed||ms<30000?4:ms<38000?1:3;}
    static IEnumerable<string> Log(bool mixed){
        yield return At(250)+"[GPU-PERF] enabled schema=1 pid=456 interval_ms=1000";
        yield return At(1000)+@"[PERF] Test\rtx-encore_perf.csv: QPC frequency 10000000 Hz";
        for(int ms=1000;ms<=61000;ms+=1000){
            int m=Factor(ms,mixed);
            yield return At(ms)+"[GPU-PERF] sample="+ms/1000+" foreground="+(mixed&&ms==15000?0:1)+
                " fg_actual_multiplier="+m+" fg_on=1 latency_state=fresh latency_sim_ms=8.5 latency_gpu_ms=18.2 gpu_pct="+
                (mixed&&ms==50000?70:99);
            if(mixed&&ms==52000){
                yield return At(ms+40)+"[SL diagnostic] [processFrame] Pacer flush has timed out on frame 981.";
                yield return At(ms+50)+"[SL diagnostic] [flush] Worker thread 'nv.sl.dlss_g.thread.pacer' timed out.";
            }
            if(ms==9000||ms==24000||mixed&&(ms==15000||ms==29000||ms==33000||ms==39000||ms==55000))
                yield return At(ms)+"[FLIP-METERING] window api=D3D12 factor="+m+"x presents=300 meanMs="+(ms==24000?"5.000":"4.000")+" class=smooth";
        }
    }
    static IEnumerable<string> Csv(bool mixed,int seconds=60){
        yield return "FrameIndex,TimeMs,DeltaMs,Multiplier,KernelMode,Source,Api,PresentEnterQpc,PresentExitQpc,XefgPresents,XefgVulkanPresents";
        var spikes=new HashSet<int>{8000,10000,15000,20000,22000,29000,33000,39000,44000,47000,50000,52000};
        int index=1;
        for(int ms=1000;ms<seconds*1000+1000;){
            int dt=mixed&&spikes.Contains(ms)?(ms==8000?240:100):20;
            ms+=dt;
            yield return (index++)+","+(ms-1000)+","+dt+","+Factor(ms,mixed)+",Ada,dlssg-getstate,NA,NA,NA,NA,NA";
        }
    }
    static void Check(bool ok,string name){
        if(!ok)throw new Exception("Session report failed: "+name);
    }
    static bool Near(double a,double b){return Math.Abs(a-b)<.001;}
    static void Reject(Live.Owner owner,IEnumerable<string> log,IEnumerable<string> csv,string name){
        try{SessionHistory.Parse(owner,log,csv,false,CancellationToken.None);}
        catch(IOException){return;}
        throw new Exception("Session report accepted "+name);
    }
    static void CheckEvidence(SessionHistory normal,SessionHistory mixed){
        Check(normal.ObservedFactor==4&&normal.ObservedSeconds>40&&!normal.LaterChange,"sustained 4x in focus");
        Check(mixed.ObservedFactor==3&&mixed.ObservedSeconds>10,"most recent steady factor wins");
        DateTime started=Launch.ToUniversalTime();
        Check(!GenerationRequest.Describe(started,started,normal).Contains("observed")&&
            !GenerationRequest.Describe(started.AddSeconds(1),started,normal).Contains("observed"),"strictly after request");
        Check(GenerationRequest.Describe(null,started,normal).Contains("Session history")&&
            GenerationRequest.Describe(started.AddSeconds(-1),started,normal).Contains("After the saved request"),"separate history from a later launch");
        Func<IEnumerable<string>,IEnumerable<string>,SessionHistory> parse=(log,csv)=>
            SessionHistory.Parse(Owner(),log,csv,false,CancellationToken.None);
        var warmup=Log(false).Where(line=>!line.Contains("] sample=")||String.CompareOrdinal(line,At(16000))<0);
        Check(parse(warmup,Csv(false,15)).ObservedFactor==0,"startup evidence excluded");
        var sparse=Enumerable.Range(1,12).Select(i=>i+","+i*5000+",5000,4,Ada,dlssg-getstate,NA,NA,NA,NA,NA");
        Check(parse(Log(false),sparse).ObservedFactor==0,"sparse five-second stalls");
        var off=Log(false).Select(x=>x.Contains(" sample=61 ")?x.Replace("fg_on=1","fg_on=0"):x);
        Check(parse(off,Csv(false)).LaterChange,"last sample switched off");
        var on=Log(false).First(x=>x.Contains(" sample="));
        Check(Game.Evidence(on+" fg_on=0")==0&&Game.Evidence(on+" fg_actual_multiplier=2")==0&&
            Game.Evidence(on.Replace("multiplier=4","multiplier=4.25"))==0,"ambiguous evidence");
        Reject(Owner(),Log(false).Select(x=>x.Replace("sample=30 ","sample=1 ")),Csv(false),"restarted telemetry counter");
        Reject(Owner(),Log(false).Select(x=>x.Replace("pid=456 ","pid=456 pid=9 ")),Csv(false),"contradictory launch header");
        Reject(Owner(),Log(false).Select(x=>x.Replace("foreground=1","foreground=1 foreground=0")),Csv(false),"duplicate foreground");
        Reject(Owner(),Log(false).Select(x=>x+" in_menu=1"),Csv(false),"explicit menu samples");
        var interrupted=Log(false).Select(x=>x.Contains(" sample=")&&
            Game.TelemetryInt(x,"sample")%8==0?x.Replace("foreground=1","foreground=0"):x);
        Check(parse(interrupted,Csv(false)).ObservedFactor==0,"short runs cannot be combined for activation");
        try{
            SessionHistory.Parse(Owner(),Log(false),Csv(false),false,CancellationToken.None,0,started.AddSeconds(30));
            throw new Exception("Future samples accepted");
        }catch(IOException){}
        Console.WriteLine("PASS post-request timing, stale launches, duplicate tokens, counter resets, startup, stalls and later changes");
    }
    internal static void AfterRequest(Game game,string binding){
        DateTime start=Launch.ToUniversalTime();
        string dir=Directory.CreateDirectory(game.At("rtx-encore-logs")).FullName;
        string json="{\"process\":{\"id\":456,\"executable\":\""+Path.GetFileName(game.Exe)+"\",\"startedAt\":\""+Owner().startedAt+"\"}}";
        File.WriteAllText(Path.Combine(dir,"rtx-encore-status.json"),json);
        string file=Path.Combine(dir,"rtx-encore.log");
        File.WriteAllLines(file,Log(false));
        File.WriteAllLines(Path.Combine(dir,"rtx-encore_perf.csv"),Csv(false));
        Check(GenerationRequest.Record(game,binding,start.AddSeconds(-10))&&
            game.SessionProof(binding,CancellationToken.None).Contains("After the saved request"),"saved setting through launch verification");
        PostPlayTests.Encore(game,binding);
        string manifest=game.Install.FileName,prior=File.ReadAllText(manifest);
        try{
            DiscoveryTests.Manifest(manifest,"102");
            Check(!game.SessionProof(binding,CancellationToken.None).Contains("observed"),"manifest changed after scan");
        }finally{File.WriteAllText(manifest,prior);}
        // The start and end of an oversized log must never be joined into one run.
        File.WriteAllLines(file,Log(false).Take(35).Concat(new[]{new string('x',1100000)}).Concat(Log(false).Skip(60)));
        Check(!game.SessionProof(binding,CancellationToken.None).Contains("observed"),"history only in clipped header");
        File.WriteAllLines(file,Log(false).Take(2).Concat(new[]{new string('x',1100000)}).Concat(Log(false).Skip(2)));
        Check(game.SessionProof(binding,CancellationToken.None).Contains("After the saved request"),"independent tail with matching launch");
        Check(GenerationRequest.Record(game,binding,start.AddSeconds(1))&&
            game.SessionProof(binding,CancellationToken.None).Contains("later launch"),"new request cannot reuse previous log");
        Console.WriteLine("PASS saved request through actual synthetic session files, build drift, clipped history and stale launch");
    }
    static void CheckFiles(){
        string home=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"fge-"+Guid.NewGuid().ToString("N"))).FullName;
        try{
            string dir=Directory.CreateDirectory(Path.Combine(home,"rtx-encore-logs")).FullName;
            var game=new Game{Dir=home,Root=home,HasEncore=true,Exe=Path.Combine(home,"Test.exe")};
            string file=Path.Combine(dir,"rtx-encore.log"),timing=Path.Combine(dir,"rtx-encore_perf.csv"),
                status=Path.Combine(dir,"rtx-encore-status.json");
            var owner=Owner();
            File.WriteAllText(status,"{\"process\":{\"id\":456,\"executable\":\"Test.exe\",\"startedAt\":\""+owner.startedAt+"\"}}");
            File.WriteAllLines(file,Log(false));
            File.WriteAllLines(timing,Csv(false));
            // Use historical sample dates even if this suite runs on a different year.
            Check(game.SessionProof(null,CancellationToken.None).Contains("4× FG observed"),"bounded report joins matching log, status and CSV");
            File.WriteAllText(status,File.ReadAllText(status).Replace("Test.exe","Other.exe"));
            Check(!game.SessionProof(null,CancellationToken.None).Contains("observed"),"foreign executable");
            File.WriteAllText(status,"{");
            Check(!game.SessionProof(null,CancellationToken.None).Contains("observed"),"torn status");
            File.WriteAllText(file,"complete\nincomplete");
            using(var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                long size=stream.Length;
                var anchor=Compare.Anchor(stream,size);
                Check(SessionHistory.Block(stream,0,(int)size,CancellationToken.None).Single()=="complete","torn tail");
                File.AppendAllText(file," append");
                SessionHistory.VerifyStream(stream,size,anchor);
                File.Move(file,file+".old");
                File.Copy(file+".old",file);
                try{SessionHistory.VerifyStream(stream,size,anchor);throw new Exception("Replacement accepted");}catch(IOException){}
            }
            using(var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                long size=stream.Length;
                var anchor=Compare.Anchor(stream,size);
                File.WriteAllText(file,new string('x',(int)size));
                try{SessionHistory.VerifyStream(stream,size,anchor);throw new Exception("Regrown stream accepted");}catch(IOException){}
            }
            Console.WriteLine("PASS bounded Encore evidence, mismatched owner, incomplete rows, append, replacement and regrowth");
        }finally{Directory.Delete(home,true);}
    }
    public static void Run(){
        var normal=SessionHistory.Parse(Owner(),Log(false),Csv(false),true,CancellationToken.None,240);
        Check(normal.Partial&&normal.Seconds>53&&normal.Seconds<55&&normal.Hitches==0&&normal.Events.Length==0,"stable partial sample");
        Check(Near(normal.Rendered,50)&&Near(normal.Estimated,200),"source throughput");
        Check(normal.CommonFactor==4&&Near(normal.GpuMedian,18.2)&&Near(normal.SimMedian,8.5)&&Near(normal.LoadMedian,99),"uniform factor and medians");
        Check(normal.Batches==2&&Near(normal.Presented,225)&&Near(normal.TargetPercent,50),"300-present batches");
        var unknown=SessionHistory.Parse(Owner(),Log(false),Csv(false),false,CancellationToken.None);
        Check(unknown.TargetPercent<0&&Near(unknown.Presented,225)&&unknown.Detail.Contains("unverified"),"unknown target preserves rates only");
        var lower=SessionHistory.Parse(Owner(),Log(false),Csv(false),false,CancellationToken.None,165);
        Check(lower.TargetPercent==100&&lower.Target==165,"report uses the observed game target");
        var mixed=SessionHistory.Parse(Owner(),Log(true),Csv(true),false,CancellationToken.None,240);
        CheckEvidence(normal,mixed);
        CheckFiles();
        Check(mixed.Hitches==8&&mixed.Events.Length==5&&!mixed.Partial,"excludes focus, 1x and transitions");
        Check(mixed.CommonFactor==0&&mixed.WorstEvents.Length==5&&mixed.WorstEvents[0].Contains("240.0 ms")&&mixed.WorstEvents[1]==mixed.Events[0],"worst vs newest and mixed factor");
        Check(mixed.Events[0].Contains("00:00:32.100")&&mixed.Events[0].Contains("Pacer")&&mixed.PacerOverlaps==1,"midnight and duplicate timeouts");
        Check(mixed.Events[1].Contains("GPU dip to 70%")&&mixed.Evidence.Contains("18.2 ms")&&mixed.Evidence.Contains("8.5 ms"),"GPU and simulation evidence");
        Check(mixed.Estimated>mixed.Rendered*3&&mixed.Estimated<mixed.Rendered*4,"observed factors");
        Check(mixed.Batches==3&&Near(mixed.Presented,250)&&Near(mixed.TargetPercent,200.0/3),"exclude transitional batches");
        var missing=SessionHistory.Parse(Owner(),Log(false).Where(x=>!x.Contains("window")).Select(x=>x.Replace("fresh","stale")),Csv(false),false,CancellationToken.None);
        Check(missing.Batches==0&&missing.Presented<0&&missing.TargetPercent<0&&!missing.Evidence.Contains("18.2 ms"),"no proxy for missing data");
        Check(missing.GpuMedian<0&&missing.SimMedian<0&&missing.LoadMedian==99,"stale timings excluded");
        Reject(null,Log(false),Csv(false),"missing process");
        Reject(Owner(42),Log(false),Csv(false),"wrong PID");
        Reject(Owner(456,-8),Log(false),Csv(false),"reused PID");
        Reject(Owner(),Log(false).Skip(1),Csv(false),"missing launch");
        Reject(Owner(),Log(false).Where(x=>!x.Contains("QPC")),Csv(false),"missing clock");
        Reject(Owner(),Log(false),Csv(false,30),"stale CSV");
        Reject(Owner(),Log(false),Csv(false).Concat(Csv(false)),"CSV restart");
        Reject(Owner(),Log(false).Select(x=>x.Replace("foreground=1","foreground=0")),Csv(false),"background-only session");
        Reject(Owner(),Log(false),Csv(false).Select(x=>x.Replace("dlssg-getstate","other")),"unknown source");
        bool cancelled=false;
        try{SessionHistory.Parse(Owner(),Log(false),Csv(false),false,new CancellationToken(true));}
        catch(OperationCanceledException){cancelled=true;}
        Check(cancelled,"cancellation");
        Console.WriteLine("PASS session history, foreground, hitches, launch identity and pacing");
    }
}
