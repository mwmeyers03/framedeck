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
    static IEnumerable<string> OffLog(int from=1){
        foreach(var line in Log(false)){
            if(line.Contains("[FLIP-METERING]"))continue;
            yield return Game.TelemetryInt(line,"sample")>=from?
                line.Replace("fg_actual_multiplier=4 fg_on=1","fg_actual_multiplier=1 fg_on=0"):line;
        }
    }
    static IEnumerable<string> OffCsv(int from=1){
        int frame=0;
        foreach(string line in Csv(false)){
            yield return frame*20+1000>=from*1000?line.Replace(",4,Ada,",",1,Ada,"):line;
            frame++;
        }
    }
    static SessionHistory ParseOff(IEnumerable<string> log,IEnumerable<string> csv,bool off=true){
        return SessionHistory.Parse(Owner(),log,csv,false,CancellationToken.None,240,null,off);
    }
    static void NoOff(IEnumerable<string> log,IEnumerable<string> csv,string label,bool off=true){
        try{Check(ParseOff(log,csv,off).OffSeconds==0,label);}catch(IOException){}
    }
    static void OffEvidence(){
        string[] log=OffLog().ToArray(),csv=OffCsv().ToArray();
        var end=ParseOff(log,csv);
        DateTime launch=Launch.ToUniversalTime();
        Check(end.OffSeconds>40&&!end.HasMetrics&&end.ObservedFactor==0&&end.Events.Length==0&&
            end.Target==0&&end.Presented<0&&end.Batches==0&&end.Dominant==null,"off-only evidence has no metrics");
        Check(GenerationRequest.Describe(launch.AddSeconds(-9),launch,end).Contains("reported FG off")&&
            !GenerationRequest.Describe(launch,launch,end).Contains("reported FG off")&&
            GenerationRequest.Describe(null,launch,end).Contains("Session history"),"off evidence respects request boundary");
        var transition=ParseOff(OffLog(31),OffCsv(31));
        Check(transition.HasMetrics&&transition.ObservedFactor==4&&transition.LaterChange&&transition.OffSeconds>=20&&
            transition.Seconds<30&&Near(transition.Rendered,50)&&Near(transition.Estimated,200)&&
            GenerationRequest.Describe(null,launch,transition).Contains("Earlier, 4×"),"earlier metrics remain distinct");
        var resumed=ParseOff(log.Take(25).Concat(Log(false).Where(x=>Game.TelemetryInt(x,"sample")>=24)),
            csv.Take(1150).Concat(Csv(false).Skip(1150)));
        Check(resumed.OffSeconds==0&&resumed.ObservedFactor==4,"later active run supersedes off");
        Console.WriteLine("PASS focused FG-off interval, earlier generation metrics, later recovery and saved request boundary");

        NoOff(log,csv,"missing off status",false);
        foreach(string flag in new[]{"menu=1","menu=0 menu=1","paused=1","loading=1","gameplay=0","gameplay=bad",
            "idle=1","dynamic_idle=1","fg_idle=1","fg_mode=dynamic","fg_dynamic=1","fg_reason=standby",
            "foreground=1","fg_on=0","fg_actual_multiplier=1"})
            NoOff(log.Select(x=>x+" "+flag),csv,"excluded "+flag);
        foreach(var pair in new[]{new[]{"fg_on=0","fg_on=1"},new[]{"fg_on=0","other=0"},new[]{"foreground=1","foreground=0"},
            new[]{"fg_actual_multiplier=1","fg_actual_multiplier=4"},new[]{"fg_actual_multiplier=1","fg_applied_multiplier=1"}})
            NoOff(log.Select(x=>x.Replace(pair[0],pair[1])),csv,"unconfirmed "+pair[1]);
        NoOff(log.Where(x=>!x.Contains("sample=56 ")),csv,"sample gap near exit");
        NoOff(log.Select(x=>x.Contains("sample=61 ")?x+" paused=1":x),csv,"last sample paused");
        NoOff(log.Concat(new[]{At(59800)+"[FLIP-METERING] window factor=3x presents=300 meanMs=5.000"}),csv,"contradictory presentation batch");
        NoOff(log.Concat(new[]{At(59800)+"[FLIP-METERING] window factor=1x factor=3x presents=300 meanMs=5.000"}),csv,"conflicting presentation fields");
        NoOff(log,Csv(false),"no CSV agreement");
        NoOff(log,csv.Take(2850),"missing tail");
        NoOff(log,csv.Where((x,i)=>i!=2850),"interrupted CSV");
        NoOff(log,csv.Select((x,i)=>i==2900?x.Replace(",20,1,",",350,1,"):x),"stall near exit");
        NoOff(log,csv.Concat(new[]{"broken"}),"malformed last row");
        NoOff(log,csv.Take(csv.Length-1).Concat(new[]{csv.Last()+",extra"}),"extra CSV column");
        NoOff(log,csv.Take(csv.Length-1).Concat(new[]{csv.Last().Replace("NA,NA,",",NA,")}),"empty CSV column");
        NoOff(log.Take(25),csv.Take(1101),"short launch");
        NoOff(log.Skip(1),csv,"missing identity");
        NoOff(log.Select(x=>x.Replace("pid=456","pid=999")),csv,"PID mismatch");
        Console.WriteLine("PASS no off verdict for dynamic idle, startup, mixed evidence, sparse rows, menus, stalls or stale samples");

        var live=new Live{frameGeneration=new Live.Feature{state="off",multiplier=1}};
        Check(OffWindow.ReportedOff(live)&&live.GenerationLabel()=="Off in sample","explicit snapshot");
        foreach(string mode in new[]{"dynamic","idle","standby","dynamic-idle","unrecognized"}){
            live.frameGeneration.reason=mode;
            Check(!OffWindow.ReportedOff(live)&&live.GenerationLabel()=="Unverified","idle reason");
            live.frameGeneration.reason=null;live.frameGeneration.mode=mode;
            Check(!OffWindow.ReportedOff(live)&&live.GenerationLabel()=="Unverified","idle mode");
            live.frameGeneration.mode=null;
        }
        live.frameGeneration.multiplier=3;
        Check(!OffWindow.ReportedOff(live),"conflicting status multiplier");
        live.frameGeneration.multiplier=1;
        foreach(var state in new[]{null,"unavailable","idle","starting","active"}){
            live.frameGeneration.state=state;
            Check(!OffWindow.ReportedOff(live)&&!live.GenerationLabel().Contains("Off"),"unverified status "+state);
        }
        live.frameGeneration.mode="dynamic";
        Check(live.GenerationLabel().StartsWith("Dynamic")&&live.Guidance(null).Contains("single reading"),"1x dynamic sample guidance");
        Console.WriteLine("PASS active, idle, unavailable and contradictory live FG state labels");
    }
    static void AfterOff(Game game,string binding,string dir,string original){
        string file=Path.Combine(dir,"rtx-encore.log"),timing=Path.Combine(dir,"rtx-encore_perf.csv"),
            status=Path.Combine(dir,"rtx-encore-status.json");
        string off=original.Insert(1,"\"frameGeneration\":{\"state\":\"off\",\"multiplier\":1},");
        File.WriteAllLines(file,OffLog());File.WriteAllLines(timing,OffCsv());
        Func<bool> confirmed=()=>game.SessionProof(binding,CancellationToken.None).Contains("reported FG off");
        Check(!confirmed(),"status missing frameGeneration");
        File.WriteAllText(status,off.Replace("\"off\"","\"active\""));
        Check(!confirmed(),"status veto");
        File.WriteAllText(status,off.Replace("\"off\"","\"off\",\"mode\":\"dynamic\""));
        Check(!confirmed(),"dynamic idle veto");
        File.WriteAllText(status,off);
        File.WriteAllLines(timing,OffCsv().Take(1101));
        File.WriteAllLines(file,OffLog().Take(25));
        Check(game.SessionProof(binding,CancellationToken.None).Contains("No sustained FG evidence"),"too short to confirm");
        File.WriteAllLines(file,OffLog());
        File.WriteAllLines(timing,OffCsv());
        var brief=PostPlay.Read(game,false,true,true,CancellationToken.None);
        var full=PostPlay.Read(game,true,true,true,CancellationToken.None);
        Check(brief.Evidence.Contains("After the saved request")&&brief.Evidence.Contains("reported FG off")&&
            full.Evidence==brief.Evidence&&!full.Report.HasMetrics&&full.Setting.State==FgSetting.Saved&&
            !full.TimingIncomplete&&!brief.TimingIncomplete,"brief and full checks agree without changing preference");
        string settings=full.Setting.File,old=File.ReadAllText(settings);
        try{
            File.WriteAllText(settings,old.Replace("bEnableDLSSFG=True","bEnableDLSSFG=False"));
            var reset=PostPlay.Read(game,true,true,true,CancellationToken.None);
            Check(reset.Setting.State==FgSetting.Preserved&&!reset.Setting.Request&&reset.Setting.Binding==null&&
                reset.Evidence.Contains("Session history")&&!reset.Evidence.Contains("After the saved request"),"manual or game reset stays separate");
        }finally{File.WriteAllText(settings,old);}
        File.AppendAllText(timing,"3001,60020,20,4");
        Check(!confirmed(),"torn CSV tail");
        File.AppendAllText(timing,new string('x',17000)+"\n");
        Check(!confirmed(),"oversized CSV tail");
        File.WriteAllLines(timing,OffCsv());
        File.AppendAllText(file,At(62000)+"[GPU-PERF] sample=62 foreground=1 fg_on=1");
        Check(!confirmed(),"torn log tail");
        File.AppendAllText(file,new string('x',17000)+"\n");
        Check(!confirmed(),"oversized log tail");
        File.WriteAllText(status,original);File.WriteAllLines(file,Log(false));File.WriteAllLines(timing,Csv(false));
        Console.WriteLine("PASS session status veto, saved-on vs reset, torn files and matching brief and full off readback");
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
        AfterOff(game,binding,dir,json);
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
    internal static void PreviewCosts(){
        string home=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"fd-cost-"+Guid.NewGuid().ToString("N"))).FullName;
        try{
            string dir=Directory.CreateDirectory(Path.Combine(home,"rtx-encore-logs")).FullName;
            var game=new Game{Dir=home,Root=home,HasEncore=true,Exe=Path.Combine(home,"Test.exe")};
            string file=Path.Combine(dir,"rtx-encore.log"),timing=Path.Combine(dir,"rtx-encore_perf.csv"),
                status=Path.Combine(dir,"rtx-encore-status.json");
            File.WriteAllText(status,"{\"process\":{\"id\":456,\"executable\":\"Test.exe\",\"startedAt\":\""+Owner().startedAt+"\"}}");
            File.WriteAllLines(file,Log(false));File.WriteAllLines(timing,Csv(false));
            foreach(var path in new[]{status,file,timing})File.SetLastWriteTimeUtc(path,Launch.ToUniversalTime().AddSeconds(62));
            var first=TimingPreview.Read(game,null,CancellationToken.None);
            Check(first.Scene!=null&&first.Chart!=null&&!first.Running,"synthetic stopped session");
            foreach(bool reuse in new[]{false,true}){
                PlayProbeTests.Measure(reuse?"validated repeat / 3000 rows":"fresh parse / 3000 rows",6,delegate{
                    var sample=TimingPreview.Read(game,reuse?first:null,CancellationToken.None);
                    Check(sample.Chart!=null&&sample.Chart.Estimated==200&&sample.Scene!=null&&
                        (sample.Chart==first.Chart)==reuse,"paired observation");
                });
            }
            var exchange=new PreviewExchange();
            foreach(bool together in new[]{false,true}){
                PlayProbeTests.Measure(together?"paired handoff / 3000 rows":"independent pair / 3000 rows",4,delegate{
                    TimingPreview dashboard=null;
                    Action<TimingPreview> show=current=>dashboard=current;
                    if(together)exchange.TryServe(game,true,show);
                    var sample=TimingPreview.Read(game,first,CancellationToken.None);
                    if(together)exchange.Complete(sample,()=>exchange.TryServe(game,false,show));
                    else dashboard=TimingPreview.Read(game,first,CancellationToken.None);
                    Check(dashboard!=null&&dashboard.Chart.Estimated==200&&(sample==dashboard)==together,"same-tick delivery");
                });
            }
        }finally{Directory.Delete(home,true);}
    }
    static void CheckPreview(Game game,string file,string timing,string status){
        var start=Launch.ToUniversalTime();
        var end=start.AddSeconds(62);
        string original=File.ReadAllText(status);
        Action restore=delegate{
            File.WriteAllText(status,original);
            File.WriteAllLines(file,Log(false));File.WriteAllLines(timing,Csv(false));
            foreach(string path in new[]{file,timing,status})File.SetLastWriteTimeUtc(path,end);
        };
        Func<TimingPreview,TimingPreview> read=old=>TimingPreview.Read(game,old,CancellationToken.None);
        restore();
        var first=read(null);
        Check(!first.Running&&first.Scene!=null&&first.Chart!=null&&first.Chart.Estimated==200&&
            !first.CsvOnly&&!first.Waiting,"preview matches focused launch");
        Check(first.Reusable&&first.Belongs(game)&&!first.Belongs(null),"scoped preview candidate");
        Check(first.Chart.Rendered.Count>0&&first.Chart.Rendered.Count==first.Chart.Values.Count&&
            first.Chart.Rendered.All(x=>Near(x,50))&&first.Chart.Values.All(x=>Near(x,200)),"rendered vs estimated plot");
        int paints=0,refreshes=0;
        var exchange=new PreviewExchange();
        Action<TimingPreview> show=p=>{Check(p==first,"same paired capture");paints++;};
        Check(exchange.TryServe(game,true,show)&&exchange.TryServe(game,true,show)&&paints==0,"defer duplicate dashboard reads");
        exchange.Complete(first,delegate{
            refreshes++;
            Check(exchange.TryServe(game,false,show)&&!exchange.TryServe(game,false,show),"single consumption");
        });
        exchange.Complete(first,delegate{refreshes++;});
        Check(refreshes==1&&paints==1&&!exchange.TryServe(game,false,show),"no retained handoff");
        exchange.TryServe(game,true,show);exchange.Complete(first,null);
        Check(!exchange.TryServe(game,false,show),"hidden dashboard discards result");
        exchange.TryServe(game,true,show);
        exchange.Complete(null,()=>Check(!exchange.TryServe(game,false,show),"failed foreground read permits independent retry"));
        exchange.TryServe(game,true,show);
        exchange.Complete(first,delegate{
            var gpu=Hardware.Current;
            try{
                Hardware.Current=Hardware.Classify("NVIDIA GeForce RTX 5060");
                Check(!exchange.TryServe(game,false,show),"new GPU between background read and UI dispatch");
            }finally{Hardware.Current=gpu;}
        });
        Check(paints==1&&!exchange.TryServe(game,false,show),"mismatch cannot reappear");
        Console.WriteLine("PASS paired foreground and dashboard handoff, one-shot delivery, cancellation, GPU change and rendered-only graph");
        var alias=new Game{Root=game.Root,Dir=game.Dir,Exe=game.Exe,HasEncore=true};
        Check(!first.Belongs(alias)&&TimingPreview.Read(alias,first,CancellationToken.None).Chart!=first.Chart,
            "new inventory object cannot borrow previous preview");
        var priorFiles=game.CheckedFiles;game.CheckedFiles="new fixture";
        Check(!first.Belongs(game)&&read(first).Chart!=first.Chart,"plugin change drops cache");
        game.CheckedFiles=priorFiles;
        var install=game.Install;
        game.Install=new SteamInstall{Root=game.Root,Id="45",Build="1"};
        var installed=read(first);
        Check(!first.Belongs(game)&&installed.Belongs(game),"bind to build");
        game.Install.Build="2";
        Check(!installed.Belongs(game)&&read(installed).Chart!=installed.Chart,"same renderer, new build");
        game.Install=install;
        string rows=File.ReadAllText(timing),edited=rows.Replace("2000,40000,20,4,","2000,40000,20,2,");
        Check(edited!=rows&&rows.Length==edited.Length,"edit one middle multiplier");
        File.WriteAllText(timing,edited);File.SetLastWriteTimeUtc(timing,end);
        Check(read(first).Chart==null,"same file ID, size, time and anchors with different CSV payload");
        File.AppendAllText(timing,"3001,60020,20,4,Ada,dlssg-getstate,NA,NA,NA,NA,NA\n");
        File.SetLastWriteTimeUtc(timing,end.AddSeconds(1));
        Check(read(first).Chart==null,"append cannot conceal middle rewrite");
        restore();first=read(null);
        string logText=File.ReadAllText(file);
        File.WriteAllText(file,logText.Replace("sample=30 foreground=1","sample=30 foreground=0"));
        File.SetLastWriteTimeUtc(file,end);
        Check(read(first).Scene==null,"same-time in-place log change");
        restore();
        using(var f=new FileStream(timing,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
            var mark=new TimingPreview.Mark(f);
            File.WriteAllText(timing,edited);File.SetLastWriteTimeUtc(timing,end);
            try{mark.Verify(f);throw new Exception("Missed mid-read edit");}catch(IOException){}
            try{new TimingPreview.Mark(f,false,new CancellationToken(true));throw new Exception("Missed cancellation");}
            catch(OperationCanceledException){}
        }
        restore();first=read(null);
        var status1=Live.Read(game);
        Check(status1.SameStatus(Live.Read(game)),"status stable");
        File.WriteAllText(status,original.Replace("{\"process\"","{\"frameGeneration\":{\"multiplier\":2},\"process\""));
        File.SetLastWriteTimeUtc(status,end);
        Check(!status1.SameStatus(Live.Read(game)),"status changed without timestamp change");
        Console.WriteLine("PASS preview same-timestamp edits in CSV, log and status, masked append, mid-read mutation, cancellation and scope");
        File.WriteAllText(status,original.Replace("{\"process\"","{\"api\":\"test\",\"process\""));
        File.SetLastWriteTimeUtc(status,end);
        var cached=read(first);
        Check(cached.Chart==first.Chart&&cached.Scene==first.Scene&&cached.State.api=="test","reuse timings only");
        File.AppendAllText(timing,"3001,60020,20,4,Ada,dlssg-getstate,NA,NA,NA,NA,NA\n");
        File.SetLastWriteTimeUtc(timing,end.AddSeconds(1));
        var held=read(cached);
        Check(held.Chart==cached.Chart,"held focus with continuous append");
        Check(read(read(held)).Chart==first.Chart,"repeated reuse of validated append");
        var rolling=held;
        long captured=new FileInfo(timing).Length;
        for(int part=0;part<7;part++){
            int startIndex=3002+part*3200;
            File.AppendAllLines(timing,Enumerable.Range(startIndex,3200)
                .Select(i=>i+","+(i*20)+",20,4,Ada,dlssg-getstate,NA,NA,NA,NA,NA"));
            File.SetLastWriteTimeUtc(timing,end.AddSeconds(65*(part+1)));
            rolling=read(rolling);
            Check(rolling.Chart==first.Chart,"held sample survives verified later rows");
        }
        Check(new FileInfo(timing).Length>captured+1024*1024,"sample outside current tail");
        var stamp=File.GetLastWriteTimeUtc(timing);
        var prefix=System.Text.Encoding.UTF8.GetBytes(edited);
        using(var writer=File.OpenWrite(timing))writer.Write(prefix,0,prefix.Length);
        File.SetLastWriteTimeUtc(timing,stamp);
        Check(read(rolling).Chart==null,"original sample changed outside latest tail");
        Console.WriteLine("PASS held chart verifies its original rows after more than 1 MiB of continuous appends");
        restore();first=read(null);
        File.AppendAllText(timing,"3001,60020,20,4,Ada,dlssg-getstate,NA,NA,NA,NA,NA\n");
        File.SetLastWriteTimeUtc(timing,end.AddSeconds(1));held=read(first);
        // Same size, same timestamps and identical first and last rows. Only a middle row changed.
        string changed=File.ReadAllText(timing).Replace("2000,40000,20,4,","2000,40000,20,2,");
        File.Move(timing,timing+".prior");
        File.WriteAllText(timing,changed);File.SetLastWriteTimeUtc(timing,end.AddSeconds(1));
        Check(read(held).Chart==null,"replacement cannot borrow chart of same focused interval");
        File.Delete(timing);
        var missing=read(held);
        Check(missing.Scene!=null&&missing.Chart==null,"missing timing clears held chart");
        restore();first=read(null);
        File.Move(file,file+".prior");
        File.WriteAllLines(file,Log(false).Select(line=>line.Replace("sample=30 foreground=1","sample=30 foreground=0")));
        File.SetLastWriteTimeUtc(file,end);
        var rotated=read(first);
        Check(rotated.Scene==null&&rotated.Chart!=null&&rotated.Chart!=first.Chart,"replaced diagnosis log");
        File.WriteAllLines(file,Log(false).Select(line=>line.Replace("pid=456","pid=789")));
        File.SetLastWriteTimeUtc(file,end);
        Check(read(rotated).Waiting&&read(rotated).Chart==null,"explicit mismatch forbids standalone preview");
        restore();first=read(null);
        File.WriteAllText(status,original.Replace("456","457"));
        Check(read(first).Waiting,"PID changed");
        File.WriteAllText(status,original.Replace(Owner().startedAt,Owner(456,1).startedAt));
        Check(read(first).Waiting,"owner start changed");
        File.WriteAllText(status,original.Replace("Test.exe","Other.exe"));
        Check(read(first).State==null,"executable changed");
        restore();
        File.WriteAllLines(file,Log(false).Concat(Log(false).Take(2)));
        Check(read(first).Waiting,"duplicate launch markers");
        restore();first=read(null);
        File.AppendAllText(timing,"3001,600000,20,4,Ada,dlssg-getstate,NA,NA,NA,NA,NA\n");
        File.SetLastWriteTimeUtc(timing,end.AddSeconds(1));
        Check(read(first).Chart==null&&read(null).Chart==null,"reject impossible append with and without cache");
        restore();first=read(null);
        File.AppendAllText(timing,"3001,59000,20,4,Ada,dlssg-getstate,NA,NA,NA,NA,NA\n");
        File.SetLastWriteTimeUtc(timing,end.AddSeconds(1));
        Check(read(first).Chart==null&&read(null).Chart==null,"held window cannot hide reversed time after focus");
        restore();first=read(null);
        File.AppendAllText(timing,"3001,60020,20,");
        File.SetLastWriteTimeUtc(timing,end.AddSeconds(1));
        held=read(first);
        File.AppendAllText(timing,"4,Ada,dlssg-getstate,NA,NA,NA,NA,NA\n");
        File.SetLastWriteTimeUtc(timing,end.AddSeconds(2));
        Check(held.Chart==first.Chart&&read(held).Chart==first.Chart,"held window during split append");
        restore();
        using(var f=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
            var mark=new TimingPreview.Mark(f);
            File.WriteAllText(file,File.ReadAllText(file).Replace("pid=456","pid=123")+"append\n");
            try{mark.Verify(f);throw new Exception("Changed launch header accepted during growth");}catch(IOException){}
        }
        restore();
        File.Delete(file);
        var raw=read(first);
        Check(raw.Scene==null&&raw.CsvOnly&&raw.Chart!=null&&raw.Chart!=first.Chart,"label CSV without launch confirmation");
        File.SetLastWriteTimeUtc(timing,start.AddSeconds(12));
        Check(read(raw).Chart==null,"elapsed time beyond CSV timestamp");
        restore();
        Console.WriteLine("PASS preview owner, focus, append, rotation, missing timing, duplicate launch, elapsed time and fresh status");
    }
    static void CheckTail(string timing){
        Func<long,double,SessionChart> read=(limit,through)=>{
            using(var f=new FileStream(timing,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                return SessionChart.Read(f,limit<0?f.Length:limit,null,CancellationToken.None,through);
        };
        // Each row is valid in isolation. The last one must have a newline to count.
        var slow=Enumerable.Range(1,300).Select(i=>i+","+(i*100)+",100,4,Ada,dlssg-getstate,NA,NA,NA,NA,NA").ToArray();
        File.WriteAllText(timing,String.Join("\n",slow));
        Check(read(-1,30000)==null,"plausible torn final row");
        File.AppendAllText(timing,"\n");
        Check(read(-1,30000).Real==10,"exact complete window");
        long length=new FileInfo(timing).Length;
        using(var f=new FileStream(timing,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
            var mark=new TimingPreview.Mark(f);
            File.AppendAllText(timing,"301,30100,100,1,Ada,dlssg-getstate,NA,NA,NA,NA,NA\n");
            mark.Verify(f);
            Check(SessionChart.Read(f,length,null,CancellationToken.None,31000).Min==4&&read(-1,31000).Min==1,"fixed EOF during append");
            try{SessionChart.Read(f,length,null,new CancellationToken(true),31000);throw new Exception("Missed chart cancellation");}
            catch(OperationCanceledException){}
        }
        File.WriteAllLines(timing,slow.Take(150).Concat(new[]{new string('a',18000)}).Concat(slow.Skip(150)));
        Check(read(-1,30000)==null,"no joining across overlong row");
        File.WriteAllLines(timing,slow.Concat(new[]{"bad"}));
        Check(read(-1,30000)==null,"complete malformed row splits preview");
        File.WriteAllLines(timing,slow.Select(x=>x+new string('a',1024)));
        Check(read(-1,30000).Real==10,"expand past 256 KiB");
        File.WriteAllLines(timing,slow.Select(x=>x+new string('a',4096)));
        Check(read(-1,30000)==null,"do not read beyond 1 MiB");
        Console.WriteLine("PASS fixed preview boundary, cancellation, torn and oversized rows, small and expanded read budgets");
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
            CheckPreview(game,file,timing,status);
            CheckTail(timing);
            File.WriteAllLines(timing,Csv(false));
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
                Check(!SessionHistory.VerifyStream(stream,size,anchor),"appended stream cannot confirm the final interval");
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
        var meter=Log(false).First(x=>x.Contains("window"));
        var replay=SessionHistory.Parse(Owner(),Log(false).Concat(Enumerable.Repeat(meter,8)),Csv(false),false,CancellationToken.None,240);
        Check(replay.Batches==2&&Near(replay.Presented,225)&&Near(replay.TargetPercent,50),"repeated meter rows");
        var collision=SessionHistory.Parse(Owner(),Log(false).Concat(new[]{meter.Replace("4.000","3.000")}),Csv(false),false,CancellationToken.None,240);
        Check(collision.Batches==1&&Near(collision.Presented,200)&&Near(collision.TargetPercent,0),"conflicting stamp");
        var drift=Csv(false).Select((line,i)=>{
            if(i==0)return line;
            var parts=line.Split(',');
            parts[1]=(i*19.9).ToString("F1",Invariant);
            return String.Join(",",parts);
        });
        Reject(Owner(),Log(false),drift,"drifting timestamps");
        Console.WriteLine("PASS Session history applies the live frame clock and presentation batch contract");
        var unknown=SessionHistory.Parse(Owner(),Log(false),Csv(false),false,CancellationToken.None);
        Check(unknown.TargetPercent<0&&Near(unknown.Presented,225)&&unknown.Detail.Contains("unverified"),"unknown target preserves rates only");
        var lower=SessionHistory.Parse(Owner(),Log(false),Csv(false),false,CancellationToken.None,165);
        Check(lower.TargetPercent==100&&lower.Target==165,"report uses the observed game target");
        var mixed=SessionHistory.Parse(Owner(),Log(true),Csv(true),false,CancellationToken.None,240);
        CheckEvidence(normal,mixed);
        OffEvidence();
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
