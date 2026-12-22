using System;
using System.Linq;
using System.IO;
using System.IO.Compression;
using System.Collections.Generic;
using System.Windows.Threading;

// Compile as /main:BenchTests alongside the app sources. The test never launches a game.
class BenchTests {
    static void DetectionFixture(){
        var gate=new Hardware.Detector();
        var old=Hardware.Classify("NVIDIA GeForce RTX 3080");
        var fresh=Hardware.Classify("NVIDIA GeForce RTX 5060");
        Hardware seen=old;
        int calls=0,writes=0;
        Action<Hardware> publish=h=>{seen=h;writes++;};
        using(var release=new System.Threading.ManualResetEvent(false))
        using(var entered=new System.Threading.ManualResetEvent(false)){
            System.Threading.Thread first=null;
            Func<Hardware> delayed=()=>{first=System.Threading.Thread.CurrentThread;calls++;entered.Set();release.WaitOne(5000);return old;};
            var join=gate.Begin(delayed,5,publish);
            Check(entered.WaitOne(3000),"worker started");
            join();
            Check(seen.Uncertain,"timeout clears old GPU");
            for(int n=0;n<50;n++)gate.Begin(delayed,5,publish)();
            Check(calls==1&&seen.Uncertain,"blocked WMI bounded to one worker");
            release.Set();Check(first.Join(3000)&&seen.Uncertain,"late worker cannot publish");
            gate.Begin(()=>fresh,3000,publish)();
            int before=writes;
            join();Check(seen==fresh&&writes==before,"obsolete completion ignored");
            gate.Begin(()=>{throw new IOException();},3000,publish)();
            Check(seen.Uncertain,"query failure clears old GPU");
        }
        Console.WriteLine("PASS bounded hardware worker, 50 retries, timeout, late publication and recovery");
    }
    static void IndexFixture(bool cost){
        DetectionFixture();
        string home=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"fd-index-"+Guid.NewGuid().ToString("N"))).FullName;
        try{
            string apps=Directory.CreateDirectory(Path.Combine(home,"steamapps")).FullName;
            string folder=Directory.CreateDirectory(Path.Combine(apps,@"common\Future")).FullName;
            string file=Path.Combine(apps,"appmanifest_987654321.acf");
            DiscoveryTests.Manifest(file,"17");
            var cache=new SteamInstall.ManifestIndex();
            Func<SteamInstall> read=()=>SteamInstall.Read(file,false,cache);
            string source=File.ReadAllText(file);
            var stamp=File.GetLastWriteTimeUtc(file);
            var prior=read();prior.Build="bad";
            Check(read().Build=="17"&&cache.Hits==1,"immutable parsed data");
            DiscoveryTests.Manifest(file,"18");File.SetLastWriteTimeUtc(file,stamp);
            Check(read().Build=="18"&&cache.Misses==2,"same size timestamp");
            File.Delete(file);Check(read()==null,"deleted manifest");
            DiscoveryTests.Manifest(file,"19");File.SetLastWriteTimeUtc(file,stamp);
            Check(read().Build=="19","replacement");
            using(var locked=File.Open(file,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
                bool refused=false;try{read();}catch(IOException){refused=true;}
                Check(refused,"inaccessible manifest cannot reuse old data");
            }
            File.AppendAllText(file,"garbage");Check(read()==null,"malformed tail");
            File.WriteAllText(file,source);Check(read()!=null,"restored manifest");
            Directory.Delete(folder);Check(read()==null,"directory missing on cache hit");
            Directory.CreateDirectory(folder);Check(read()!=null,"directory recreated");
            var game=new Game{Root=folder,AppId="987654321"};
            var install=read();DiscoveryTests.Manifest(file,"21");
            bool changed=false;try{install.RequireCurrent(game);}catch(IOException){changed=true;}
            Check(changed,"live mutation guard ignores warm index");
            Console.WriteLine("PASS manifest content, replacement, deletion, exclusive writer, malformed, live root and action recheck");
            var repeated=Enumerable.Repeat(file,36).ToArray();
            repeated[15]=Path.Combine(apps,"appmanifest_9.acf");
            var inspected=SteamInstall.InspectBatch(apps,repeated,false);
            Check(inspected[15]==null&&inspected.Count(g=>g!=null&&g.Build=="21")==35&&
                inspected[0]!=inspected[1],"batch index order and independent objects");
            using(var locked=File.Open(file,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
                bool refused=false;try{SteamInstall.InspectBatch(apps,repeated,false);}catch(IOException){refused=true;}
                Check(refused,"watch aborts on unreadable batch");
            }
            Console.WriteLine("PASS ordered manifest batches, missing record isolation and writer contention");
            if(!cost)return;
            string[] files=new string[240];
            for(int i=0;i<files.Length;i++){
                string id=(300000+i).ToString();
                files[i]=Path.Combine(apps,"appmanifest_"+id+".acf");
                File.WriteAllText(files[i],source.Replace("987654321",id).TrimEnd().TrimEnd('}')+
                    "\"InstalledDepots\"\n{\n"+String.Concat(Enumerable.Repeat("\"1\" \"123456789\"\n",80))+"}\n}\n");
            }
            Func<bool,double> measure=warm=>{
                var sw=System.Diagnostics.Stopwatch.StartNew();
                foreach(var path in files)Check(SteamInstall.Read(path,false,warm?cache:null)!=null,"scan");
                return sw.Elapsed.TotalMilliseconds;
            };
            measure(false);measure(true);
            var before=new List<double>();var after=new List<double>();
            for(int trial=0;trial<9;trial++){
                if(trial%2==0){before.Add(measure(false));after.Add(measure(true));}
                else{after.Add(measure(true));before.Add(measure(false));}
            }
            before.Sort();after.Sort();
            Console.WriteLine("240 manifest reads, 9 paired runs, medians uncached {0:0.00} ms warm {1:0.00} ms",before[4],after[4]);
        }finally{Directory.Delete(home,true);}
    }
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);}
    static TrialResult Sample(int mode,int hz,double dt){
        return TrialResult.Measure(Enumerable.Repeat(dt,(int)Math.Ceiling(30000/dt)).ToList(),mode,hz,"Test GPU","2560x1440");
    }
    const string Header="# ==== session  pid 22288  exe Cyberpunk2077.exe  started 2026-10-21T18:58:09.203Z  gpu Test GPU\n# context from frame 0: sr 1707x960 -> 2560x1440 preset K kernels game\n";
    static string Row(int i,int dt,int mode){
        return i+" "+(i*dt)+" "+dt+" 1.0 "+(mode==1?"-":"2.5")+" "+(mode==1?"-":(mode-1).ToString())+" - - - - -";
    }
    static void Feed(FrameReader reader,int mode,int dt){
        reader.Line(Header.Split('\n')[0]);reader.Line(Header.Split('\n')[1]);reader.Arm();
        reader.Line("# second 1 gpu 95% fb 21%");
        for(int i=1;i*dt<35000;i++)reader.Line(Row(i,dt,mode));
        Check(reader.Result!=null&&reader.Result.Size=="2560x1440"&&reader.Result.Util==95,"log parsing");
    }
    static void AutoTests(){
        var utc=DateTime.UtcNow;
        Check(Live.Fresh(utc,utc.AddMinutes(-2),utc.AddMinutes(-1),utc.AddSeconds(-1)),"stable status with fresh performance data");
        Check(!Live.Fresh(utc,utc.AddMinutes(-2),utc.AddMinutes(-1),utc.AddSeconds(-30)),"stale status and log");
        Check(!Live.Fresh(utc,utc.AddSeconds(-10),utc.AddMinutes(-1),utc),"previous session");
        string config="{\n  \"nrEnabled\": false, // note\n  \"frameGeneration\": {}\n}";
        string keys=AutoNR.Bind(config);
        Check(AutoNR.Bound(keys)&&AutoNR.Bind(keys)==keys&&keys.Contains("F7, Ctrl+Alt+O"),"two shortcuts");
        Check(!AutoNR.Bound(keys.Replace("Ctrl+Alt+O","F8"))&&!AutoNR.Bound(keys.Replace("F8, ","")),"conflicts");
        Check(AutoNR.Saved(AutoNR.Change(keys,true))==true&&AutoNR.Change(AutoNR.Change(keys,true),false)==keys,"recovery edit");
        string home=RuntimeSet.Home;
        string path=Path.GetFullPath("auto-fixture-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);RuntimeSet.Home=path;
        try{
            foreach(bool initial in new[]{false,true})foreach(bool fits in new[]{false,true}){
                string id=(100+(initial?1:0)+(fits?2:0)).ToString();
                var g=new Game{AppId=id,Exe=Path.Combine(path,id+".exe")};
                var s=new Live{api="d3d12",process=new Live.Owner{id=111,startedAt="a"},
                    frameGeneration=new Live.Feature{state="active",mode="dynamic"},
                    superResolution=new Live.Feature{state="active",render=new[]{1485,835},output=new[]{2560,1440}},
                    neuralRendering=new Live.Feature{state=initial?"active":"off"}};
                int sends=0,passes=0;
                bool mode=initial;
                var c=new Compare(g){OutputFixture=x=>TrialOutputTests.Output(x,144)};
                c.Fixture=delegate{passes++;return Sample(4,144,mode?(fits?14:24):13);};
                c.Send=delegate(Live live,bool from){Check(mode==from,"toggle direction");sends++;return true;};
                DateTime now=DateTime.UtcNow;
                Action<int> tick=delegate(int seconds){s.neuralRendering.state=mode?"active":"off";c.Advance(s,now.AddSeconds(seconds),mode);};
                for(int i=0;i<=40;i+=2)tick(i);
                Check(passes==1&&sends==1&&AutoNR.Pending(g)==initial,"first measurement, toggle once and journal");
                mode=!initial;
                for(int i=42;i<=82;i+=2)tick(i);
                if(fits==initial){mode=initial;tick(84);}
                Check(passes==2&&sends==(fits==initial?2:1)&&AutoNR.Pending(g)==null,"two passes and verify final state");
                Check(c.Result.StartsWith(fits?"NR ON":"NR OFF"),"winner");
                var reload=new Compare(g){Fixture=c.Fixture,Send=c.Send,OutputFixture=c.OutputFixture};
                s.process.id++;
                for(int i=90;i<=144;i+=2)reload.Advance(s,now.AddSeconds(i),mode);
                Check(passes==2&&reload.Result==c.Result,"no repeat at next launch");
                Check(reload.Matches(s,TrialOutputTests.Output(s,144)),"saved comparison at 144 Hz");
                Check(!reload.Matches(s,TrialOutputTests.Output(s,239))&&!reload.Matches(s,null),"new or unknown monitor");
                reload.OutputFixture=x=>TrialOutputTests.Output(x,144);reload.Reset();mode=initial;c=reload;
                for(int i=150;i<=220;i+=2)tick(i);
                Check(sends==(fits==initial?3:2)&&AutoNR.Pending(g)==initial&&c.Progress.Contains("did not confirm"),"no blind retries");
                AutoNR.Clear(g);
                c.Reset();s.process.id++;
                for(int i=222;i<=260;i+=2)tick(i);
                s.superResolution.output=new[]{1920,1080};tick(262);
                Check(c.Progress.Contains("discarded")&&AutoNR.Pending(g)==initial,"settings mismatch");
                AutoNR.Clear(g);
                c.Reset();mode=initial;s.process.id++;sends=0;
                c.Send=delegate{sends++;return false;};
                for(int i=300;i<=338;i+=2)tick(i);
                Check(sends==1&&AutoNR.Pending(g)==null,"no pending journal on refused first send");
                c.Send=delegate{sends++;return true;};tick(340);mode=!initial;tick(342);
                c.Pause();mode=initial;tick(344);
                Check(sends==2&&AutoNR.Pending(g)==null&&c.Progress.Contains("Manual"),"preserve user NR override after focus returns");
                c.Reset();mode=initial;s.process.id++;sends=0;
                c.Fixture=()=>Sample(4,144,15);
                c.GuardFixture=()=>new TrialResult{Render=12};
                for(int i=400;i<=438;i+=2)tick(i);
                mode=!initial;for(int i=440;i<=450;i+=2)tick(i);
                Check(sends==2&&AutoNR.Pending(g)==initial,"NR collapse returns once");
                mode=initial;tick(452);tick(490);
                Check(sends==2&&AutoNR.Pending(g)==null&&c.Progress.Contains("Major slowdown")&&!c.Selected.HasValue,"NR recovery verified without score");
            }
            string telemetry="[2026-01-01 12:00:00.000] [GPU-PERF] sample=1 foreground=";
            Check(!Compare.GameplayLine(telemetry+"0",DateTime.MinValue,false),"lost focus invalidates benchmark");
            Check(!Compare.GameplayLine(telemetry+"1 fg_actual_multiplier=1",DateTime.MinValue,false)&&
                Compare.GameplayLine(telemetry+"1 fg_actual_multiplier=1",DateTime.MinValue,true),"slowdown guard still sees 1x");
            Console.WriteLine("PASS • shortcut bindings, NR on/off wins from both initial states, verified switches, stale transitions, interrupted trials and restart memory");
        }finally{RuntimeSet.Home=home;Directory.Delete(path,true);}
    }
    static void QualityTests(){
        var sr=new Live.Feature{output=new[]{2560,1440},render=new[]{1485,835},preset="K",dll="310.7.128"};
        var live=new Live{superResolution=sr,neuralRendering=new Live.Feature{state="off"},frameGeneration=new Live.Feature{mode="dynamic",state="active"}};
        string config=Neural.Tune("{\n  \"other\": true // keep\n}",true);
        Check(QualityPlan.Detect(sr)=="k/balanced"&&QualityPlan.Pair(config)=="k/game","observed vs requested");
        sr.render[0]=1700;Check(QualityPlan.Detect(sr)==null,"both axes required");sr.render[0]=1485;
        string updated=QualityPlan.Edit(config,"m/performance");
        Check(QualityPlan.Pair(updated)=="m/performance"&&updated.Contains("// keep")&&QualityPlan.Pair(QualityPlan.Edit(updated,"k/game"))=="k/game","edit/restore");
        bool rejected=false;
        try{QualityPlan.Edit(updated,"m/custom");}catch(IOException){rejected=true;}
        Check(rejected,"custom scale");
        var good=Sample(4,240,16);var miss=Sample(4,240,17);
        var pass=new[]{good,good,good};var fail=new[]{good,miss,good};
        Check(!QualityRow.From("k/balanced","k/game",fail).Pass,"one weak window");
        var slow=QualityRow.From("m/performance","m/performance",pass);slow.Low=30;Check(!slow.Pass,"pacing floor");
        string home=RuntimeSet.Home;
        string path=Path.GetFullPath("quality-fixture-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);RuntimeSet.Home=path;
        try{
            var g=new Game{AppId="1122"};var q=g.Tuning;
            q.SetMonitorOnly(true);
            Check(new Quality(g).MonitorOnly&&q.Held,"monitor preference persists before tuning");
            q.SetMonitorOnly(false);Check(new Quality(g).plan==null,"clean release before first measurement");
            var fake=new Game{AppId="3768760",Root=path,Dir=path,Exe=Path.Combine(path,"007FirstLight.exe")};
            fake.Tuning.plan=Quality.Begin(live,"k/game","k/balanced");
            fake.Tuning.plan.Paused=true;fake.Tuning.Save();
            fake.Tuning.SetMonitorOnly(true);fake.Tuning.SetMonitorOnly(false);
            var copy=new Game{AppId=fake.AppId,Exe=fake.Exe,Root=path,Dir=path,Plugin=path};
            copy.Info.Id=copy.AppId;copy.Info.Type="Game";
            Check(copy.TuningPaused&&Router.Choose(path,copy,null)==Route.Keep,"preserve separate pause on rescan");
            copy.HasEncore=copy.FoundSR=copy.Info.OfflineEvidence=true;copy.Info.Tags.Add(2);
            var warnings=new List<string>();Neural.Enroll(path,true);
            Check(!Neural.CanAutomate(copy),"paused setup not eligible");
            Neural.Run(path,new[]{copy},warnings);
            Check(warnings.Count==0&&copy.NeuralStatus=="","skip paused neural setup");
            File.WriteAllText(Path.Combine(path,"FrameDeck-Encore.txt"),"invalid");
            copy.Inspect();Check(copy.HasEncore&&copy.Incomplete&&!copy.CanRestore&&copy.Reason.Contains("Encore check failed"),"unverified backup");
            var factors=Enumerable.Range(0,2500).Select(i=>i*12/1000%2==0?4:2).ToList();
            var jitter=TrialResult.Measure(Enumerable.Repeat(12.0,2500).ToList(),4,240,"G","R",factors);
            Check(jitter.Output>240&&jitter.Coverage>45&&jitter.Coverage<55&&
                !QualityRow.From("k/game","k/game",new[]{jitter,jitter,jitter}).Pass,"fast mean cannot mask weak seconds");
            Check(Sample(4,240,1000.0/60).Coverage==100,"60 FPS bin boundary");
            q.plan=Quality.Begin(live,"k/game","k/balanced");
            q.Record("k/balanced",fail);
            var p=new Quality(g).plan;
            Check(p.Queued=="m/performance"&&p.Rows.Count==1,"next trial after restart");
            p.Current=p.Queued;p.Queued=null;
            p.Rows.Add(QualityRow.From(p.Current,p.Current,pass));p.Choose();
            Check(p.Queued=="m/balanced","test higher detail with another model");
            p.Ignored.Add(p.Queued);p.Choose();Check(p.Queued=="j/balanced","skip unapplied model");
            p.Current=p.Queued;p.Rows.Add(QualityRow.From(p.Current,p.Current,fail));p.Choose();
            Check(p.Final&&p.Queued=="m/performance","return to winner");
            foreach(bool modern in new[]{true,false})foreach(int target in new[]{-1,0,1,2,3,4,5}){
                var plan=Quality.Begin(live,"k/game","k/balanced");plan.Modern=modern;
                for(int i=0;i<25&&!plan.Final;i++){
                    string a=plan.Expected;
                    Check(modern||a.StartsWith("k/")||a.StartsWith("j/"),"old runtime guard");
                    Check(!plan.Rows.Any(x=>x.Actual==a),"no repeated trials");
                    bool fits=Array.IndexOf(QualityPlan.Modes,a.Split('/')[1])<=target;
                    plan.Rows.Add(QualityRow.From(a,plan.Current,fits?pass:fail));plan.Choose();plan.Validate();
                    if(plan.Queued!=null)plan.Current=plan.Queued;
                }
                Check(plan.Final&&plan.Best().Pass==(target>=0),"finite search including no pass");
                if(target>=0)Check(plan.Best().Actual.EndsWith("/"+QualityPlan.Modes[target]),"highest passing tier");
            }
            Console.WriteLine("PASS • DLSS model and scale detection, timing floor, ranking, ignored requests, persistence, recovery, old runtimes and all target tiers");
        }finally{RuntimeSet.Home=home;Directory.Delete(path,true);}
    }
    static void AmpereTests(){
        var gpu=Hardware.Classify("NVIDIA GeForce RTX 3080");
        var newer=Hardware.Classify("NVIDIA GeForce RTX 5060");
        var version=new Version(310,9,16);
        string json="{\n  \"dlssSuperResolution\": {\n    \"dlssRenderScale\": \"game\",\n"+
            "    \"fastSuperResolution\": false // preserve\n  },\n  \"frameGeneration\": {\n    \"dynamicTargetFrameRate\": 0\n  }\n}";
        string result=Neural.Ampere(json,gpu,version);
        Check(result==json.Replace("false","true")&&Neural.Ampere(result,gpu,version)==result,"Ampere comment and repeat");
        Check(Neural.Ampere(json,newer,version)==json&&Neural.Ampere(json,gpu,new Version(310,7,128))==json,"unsupported SR unchanged");
        var minimal=Neural.Ampere(Neural.Tune("{\n  \"existing\": true\n}",true),gpu,version);
        Check(QualityPlan.Pair(minimal)=="k/game"&&QualityPlan.Pair(QualityPlan.Edit(minimal,"m/performance"))=="m/performance","fast path preserves tunable scale");
        Check(Encore.MatchesTarget(json,240)&&Encore.MatchesTarget(json.Replace(": 0",": 240"),240)&&
            !Encore.MatchesTarget(json.Replace(": 0",": 120"),240)&&!Encore.MatchesTarget(json.Replace(": 0",": 240.5"),240),"display and custom target guards");
        var baseRow=Sample(4,240,16);
        var near=Sample(4,240,17);
        Check(!Compare.Worth(baseRow,near),"NR cannot lose target");
        var uneven=Sample(4,240,16);
        uneven.Coverage=50;Check(!Compare.Worth(baseRow,uneven),"unstable NR");
        uneven.Coverage=100;uneven.Stalls=2;Check(!Compare.Worth(baseRow,uneven),"stuttering NR");
        foreach(var limit in new[]{"Unknown","Mixed","GPU likely"}){
            var q=new QualityPlan{Modern=true,Current="k/game",Base="balanced",Hz=240};
            q.Rows.Add(new QualityRow{Actual="k/balanced",Request=q.Current,Limit=limit,Output=225,Real=56,Memory=98,Tail=34,Hz=240});
            q.Optimize();
            Check(limit=="GPU likely"?q.Queued=="k/performance":q.Final&&q.Queued==null,"memory and load guard "+limit);
        }
        Console.WriteLine("PASS Ampere SR, comment preservation, target cap, VRAM pressure, sustained NR and ambiguous load");
    }
    static void LiveTests(){
        var s=new Live{api="d3d12",process=new Live.Owner{id=42,startedAt="now"},
            superResolution=new Live.Feature{output=new[]{2560,1440},render=new[]{1485,835},preset="K",dll="310.7.128",state="active"},
            neuralRendering=new Live.Feature{state="off"},frameGeneration=new Live.Feature{mode="dynamic",state="active"}};
        var p=Quality.Begin(s,"k/game","k/balanced",TrialOutputTests.Output(s,240));
        p.Run="42|now";
        var miss=Sample(4,240,17);miss.GpuBusy=99;miss.HotThread=51;miss.Vram=92;
        var rows=new[]{miss,miss,miss};
        var baseline=QualityRow.From("k/balanced","k/game",rows);p.Rows.Add(baseline);p.Optimize();
        var rescue=Quality.Begin(s,"k/game","k/balanced");rescue.Rows.Add(baseline);
        Check(!rescue.ScheduleRecovery(new TrialResult{Render=12}),"skip current winner");
        rescue.Current="m/performance";
        Check(!rescue.ScheduleRecovery(null)&&!rescue.ScheduleRecovery(new TrialResult{Render=42}),"no noisy restore");
        Check(rescue.ScheduleRecovery(new TrialResult{Render=12})&&rescue.StopAfterReturn&&rescue.Queued=="k/game"&&!Quality.MaySwap(rescue),"severe DLSS exit-only recovery");
        rescue.Validate();
        Check(baseline.Limit=="GPU likely"&&p.Queued=="m/game"&&p.Target=="m/balanced","single variable trial");
        Check(!Quality.Matches(p,s,TrialOutputTests.Output(s,240))&&Quality.MaySwap(p),"verify live model");
        s.superResolution.preset="M";
        Check(Quality.Matches(p,s,TrialOutputTests.Output(s,240)),"confirmed live model");
        s.process.id=43;Check(!Quality.Matches(p,s,TrialOutputTests.Output(s,240)),"wrong process");s.process.id=42;
        s.neuralRendering.state="active";Check(!Quality.Matches(p,s,TrialOutputTests.Output(s,240)),"NR changed");s.neuralRendering.state="off";
        p.ModelsChanged=3;Check(!Quality.MaySwap(p),"reserve rollback");
        p.Current=p.Queued;
        var slower=Sample(4,240,20);slower.GpuBusy=99;slower.HotThread=40;
        p.Rows.Add(QualityRow.From("m/balanced","m/game",new[]{slower,slower,slower}));p.Optimize();
        Check(p.Queued=="k/game"&&p.AfterReturn=="k/performance"&&Quality.MaySwap(p),"restore before scale");
        p.Current="k/game";p.Queued=p.AfterReturn;p.AfterReturn=null;p.ModelsChanged=4;
        s.superResolution.preset="K";
        Check(!Quality.Matches(p,s,TrialOutputTests.Output(s,240))&&Quality.MaySwap(p),"reject unchanged scale");
        s.superResolution.render=new[]{1280,720};Check(Quality.Matches(p,s,TrialOutputTests.Output(s,240)),"both dimensions verified");
        p.BlockLive=true;Check(!Quality.MaySwap(p),"no repeat after timeout");
        p.Current="k/performance";p.Rows.Add(QualityRow.From("k/performance",p.Current,rows));p.Optimize();
        Check(p.Best().Actual=="k/balanced","preserve detail on tie");
        foreach(var limit in new[]{"CPU likely","Cap / wait?"}){
            p=Quality.Begin(s,"k/game","k/balanced");
            miss.GpuBusy=71;miss.HotThread=limit=="CPU likely"?96:43;
            var r=QualityRow.From("k/balanced","k/game",rows);p.Rows.Add(r);p.Optimize();
            Check(r.Limit==limit&&p.Final&&p.Queued==null&&!p.Best().Pass,"avoid needless resolution drop");
        }
        Check(LoadMeter.Limit(-1,95)=="Unknown"&&LoadMeter.Limit(97,94)=="Mixed","ambiguous signals");
        Console.WriteLine("PASS • live model and scale verification, CPU/GPU/cap paths, rollback, session guard and trial limits");
    }
    static void GraphicsTests(){
        string txt="\uFEFF[ScalabilityGroups]\r\nsg.ShadowQuality=1\r\nsg.EffectsQuality=3\r\nsg.ViewDistanceQuality=3\r\nsg.TextureQuality=3\r\n[/Script/Engine.GameUserSettings]\r\nResolutionSizeX=2560\r\n";
        var v=GameGraphics.Parse(txt);var empty=new string[0];
        foreach(string id in new[]{"2272250","2909400","1903340"}){
            Check(GameGraphics.Pick(id,"GPU likely",v,empty)=="sg.EffectsQuality","protect medium shadows");
            Check(GameGraphics.Pick(id,"CPU likely",v,empty)=="sg.ViewDistanceQuality","CPU route");
            Check(!GameGraphics.Allowed(id,"sg.TextureQuality",3)&&!GameGraphics.Allowed(id,"sg.EffectsQuality",2),"quality floor");
        }
        Check(GameGraphics.Pick("0000","GPU likely",v,empty)==null,"unknown game");
        string next=GameGraphics.Edit(txt,"sg.EffectsQuality",3,2);
        Check(next.Contains("sg.EffectsQuality=2")&&GameGraphics.Edit(next,"sg.EffectsQuality",2,3)==txt,"exact INI round trip");
        bool bad=false;try{GameGraphics.Parse(txt+"\n[ScalabilityGroups]\nsg.EffectsQuality=1");}catch(IOException){bad=true;}Check(bad,"duplicate sections");
        v=new Dictionary<string,int>{{"ShadowQuality",4},{"VolumetricFogQuality",3},{"LevelOfDetail",1},{"TextureResolution",3}};
        foreach(string label in new[]{"Mixed","Unknown","Cap / wait?","CPU likely"})Check(GameGraphics.Pick("3768760",label,v,empty)==null,"skip ambiguous loads and low detail");
        var basis=new QualityRow{Actual="k/balanced",Request="k/game",Real=55,Output=220,Low=39,Tail=23,Measured=true,Limit="GPU likely"};
        var trial=new GraphicsTrial();
        Check(trial.Queue("3768760",basis,v)&&trial.Step.Name=="VolumetricFogQuality"&&v["ShadowQuality"]==4,"one GPU step");
        Check(trial.MatchesEdit(trial.Step.After,basis.Request,basis.Actual)&&
            !trial.MatchesEdit(trial.Step.After,"j/game",basis.Actual)&&
            !trial.MatchesEdit(trial.Step.Before,basis.Request,basis.Actual),"exact live menu trial");
        var rows=Enumerable.Range(0,110).Select(i=>i+","+(i*80)+",80,"+(i<40?1:4)+",Ada,dlssg-getstate,NA,NA,NA,NA,NA").ToArray();
        var drop=Compare.Sample(new StringReader(String.Join("\n",rows)),240,"",null,true);
        trial.Phase="Testing";
        Check(drop!=null&&!Quality.ReadyForSwap(drop)&&trial.Slow(drop.Render)&&!trial.Slow(33)&&
            Compare.Sample(new StringReader(String.Join("\n",rows.Take(70))),240,"",null,true)==null&&
            Compare.Sample(new StringReader(String.Join("\n",rows)),240,"")==null,"slowdown guard isolated from scoring");
        trial.Phase="Queued";
        Check(!trial.Queue("3768760",basis,v),"preserve Ultra shadows");
        v["ShadowQuality"]=3;trial=new GraphicsTrial();
        Check(trial.Queue("3768760",basis,v)&&trial.Queue("3768760",basis,v)&&trial.Step.Name=="ShadowQuality"&&!trial.Queue("3768760",basis,v),"bounded fallback");
        var result=new QualityRow{Actual=basis.Actual,Request=basis.Request,Real=61,Output=244,Low=42,Tail=22};
        Check(GraphicsTrial.Improve(basis,result),"keep a clear gain");
        result.Low=34;Check(!GraphicsTrial.Improve(basis,result),"reject bad lows");
        result.Low=42;result.Actual="k/performance";Check(!GraphicsTrial.Improve(basis,result),"isolate DLSS");
        Check(!GraphicsTrial.Improve(basis,basis),"reject noise");
        Console.WriteLine("PASS • graphics selection, texture protection, quality floors, UTF-8 rollback, mixed loads and matched trials");
    }
    static void RendererTests(){
        string gta="[picture]\r\nupscaler = default\r\nframe_generator = dlss\r\nframe_rate = default\r\nframe_generation = 2x\r\n[other]\r\nframe_rate = 30";
        string fg=RendererFG.Tune(true,gta);
        Check(fg.Contains("frame_generation = 4x")&&fg.Contains("frame_rate = 60")&&fg.EndsWith("frame_rate = 30")&&RendererFG.Undo(true,gta,fg)==gta,"VODKA round trip");
        string li="[Renderer]\nframe_gen=true\nframe_gen_type=2\nframe_gen_target_rate=60\nframe_gen\\default=false\nframe_gen_type\\default=true\nframe_gen_target_rate\\default=true\n";
        string ls=RendererFG.Tune(false,li);
        LauncherCommit(true,gta);
        LauncherCommit(false,li.Replace("frame_gen=true","frame_gen=false"));
        Check(ls.Contains("frame_gen_type=0")&&ls.Contains("frame_gen_target_rate=240")&&RendererFG.Undo(false,li,ls+"keep=1")==li+"keep=1","Lichii restore after unrelated edits");
        foreach(var bad in new[]{li+"frame_gen=true",li.Replace("type=2","type=99"),li+"FRAME_GEN=false"}){
            bool refused=false;try{RendererFG.Tune(false,bad);}catch(IOException){refused=true;}Check(refused,"reject ambiguous FG config");
        }
        bool conflict=false;try{RendererFG.Undo(false,li,ls.Replace("type=0","type=1"));}catch(IOException){conflict=true;}Check(conflict,"preserve manual FG edit");
        const string stamp="[  60.140529] Render.Vulkan <Info> renderer.cpp:40:Present: ";
        string report=stamp+"Frame generation (LSFG up to 4x towards 240 FPS) generating: 60 game FPS + 178 generated";
        Check(LichiiStatus.Read(report).Fresh(62)&&!LichiiStatus.Read(report.Replace("178","0")).Positive&&
            !LichiiStatus.Read(report+"\n"+stamp+"Frame generation (LSFG) idle").Positive&&!LichiiStatus.Read(ls).Positive,"generation evidence");
        string stream=li.Replace("type\\default=true","type\\default=false")+"backend=1\nnvidia_dlss=true\nnvidia_dlss\\default=false\nframe_gen_multiplier=4\nframe_gen_multiplier\\default=false\n";
        Hardware ampere=Hardware.Classify("NVIDIA GeForce RTX 3080"),ada=Hardware.Classify("NVIDIA GeForce RTX 4080"),blackwell=Hardware.Classify("NVIDIA GeForce RTX 5060");
        Check(LichiiStatus.Configuration(stream,ampere).Contains("Native FG needs")&&LichiiStatus.Configuration(stream,ada).Contains("supports 2×")&&
            LichiiStatus.Configuration(stream,blackwell).Contains("4× requested")&&LichiiStatus.Configuration(RendererFG.Tune(false,stream),ampere).Contains("240 FPS target"),"Streamline hardware and target");
        string init=stamp+"NVIDIA DLSS (Streamline): 1280x720 -> 1920x1080, mode Quality, preset M, HDR\n"+
            stamp+"Frame generation on: NVIDIA DLSS-G 4x (numFramesToGenerateMax 3), presenting 4x\n";
        string sample=stamp+"DLSS-G: on, status ok, presented 4 frames for 1 (last 1 s: 60 real, 239 shown, 239.1 fps shown), up to 3 generated, estimated VRAM 220 MiB";
        string fallback=stamp+"Frame generation: NVIDIA DLSS-G unavailable (unsupported device), using Optical Flow 2x, presenting 2x";
        var active=LichiiStatus.Read(init+sample);
        foreach(string warning in new[]{"DLSS-G: no frame token for frame 123","DLSS-G: status resolution too low"})
            Check(!LichiiStatus.Read(sample+"\n"+stamp+warning).Positive,"a failed presentation invalidates the last DLSS-G sample");
        Check(active.Fresh(61)&&!active.Fresh(91)&&!active.Fresh(58)&&active.Info.Contains("239.1 FPS shown")&&active.Info.Contains("DLSS evaluation"),"measured Streamline output only");
        foreach(string bad in new[]{init,init+fallback,init+sample+"\n"+fallback,sample.Replace("239 shown","60 shown"),sample.Replace("4 frames","1 frames"),
            sample.Replace("status ok","status failed"),sample.Replace("up to 3","up to 1"),sample.Replace("up to 3","up to 0"),
            report+"\n"+report.Replace("LSFG","unknown"),sample+"\n"+sample.Replace("status ok","status failed"),
            sample.Replace("239.1","0.0"),sample.Substring(0,sample.Length-2),sample.Replace(stamp,""),sample+"\n"+stamp+"DLSS-G: off, frame generation was turned off"})
            Check(!LichiiStatus.Read(bad).Positive,"reject incomplete, disabled, fallback and stale DLSS-G reports");
        var flow=LichiiStatus.Read(fallback+"\n"+report.Replace("LSFG","Optical Flow"));
        string cap=stamp+"DLSS-G: 4x asked, this system does up to 2x (numFramesToGenerateMax 1)";
        Check(!LichiiStatus.Read(sample+"\n"+cap).Positive&&LichiiStatus.Read(cap).Info.Contains("capped at 2×")&&
            !LichiiStatus.Read(cap.Replace("Max 1","Max 0")).Info.Contains("capped"),"reported cap distinct from presented output");
        foreach(string later in new[]{sample,init,stamp+"DLSS-G: off",stamp+"DLSS-G: slDLSSGGetState failed, result 1",report})
            Check(!LichiiStatus.Read(cap+"\n"+later).Info.Contains("capped"),"new evidence retires old cap");
        var limited=LichiiStatus.Read(cap+"\n"+sample.Replace("4 frames","2 frames").Replace("239","119").Replace("up to 3","up to 1"));
        Check(limited.Positive&&limited.Info.Contains("capped at 2×"),"retain matching cap");
        foreach(string reason in new[]{"scRGB","unsupported device","HAGS","sl.pcl.dll missing","Use NVIDIA DLSS off","program id","motion vectors"}){
            var hint=LichiiStatus.Read(fallback.Replace("unsupported device",reason+" private-path"));
            Check(!hint.Positive&&!hint.Info.Contains("private-path")&&hint.Info.Split('·').Length==3,"bounded fallback reason");
        }
        var separate=LichiiStatus.Read(report+"\n"+stamp.Replace("60.","80.")+"NVIDIA DLSS evaluation unavailable (test)");
        Check(separate.Fresh(81)&&!separate.Fresh(91)&&separate.Info.Contains("LSFG")&&separate.Info.Contains("DLSS unavailable"),"independent timing and generator");
        Check(flow.Fresh(62)&&flow.Info.Contains("DLSS-G unavailable")&&flow.Info.Contains("Optical Flow"),"actual fallback generator identity");
        Console.WriteLine("PASS Lichii Streamline configuration, architecture limits, fallback, measured presentation, idle and stale logs");
        RendererReports(stamp,stream,ampere);
        RendererPolling();
        Check(Deck.SearchMatches("Open Lichii 4×   ·   Portable DLSS FG","lichii 4x")&&
            Deck.SearchMatches("Launch 4x","4×")&&!Deck.SearchMatches("Lichii","4x"),"quick find multiplier spelling");
        StreamFixtures(stream,ampere,ada,blackwell);
        PortableFourFixtures(ampere,ada);
        LichiiStockTests.Run();
        LichiiPortTests.Run(ampere);
        Console.WriteLine("PASS • launcher profiles, scoped rollback, confirmed generation, menu matches and 8-second slowdown guard");
    }
    static void LauncherCommit(bool gta,string original){
        string folder=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"fd-profile-"+Guid.NewGuid().ToString("N"))).FullName;
        try{
            string file=Path.Combine(folder,"settings.ini"),backup=Path.Combine(folder,"backups","before.ini");
            string rival=Path.Combine(folder,"rival.ini");
            string configured=RendererFG.Tune(gta,original),edit="\n[custom]\nmanual=1";
            File.WriteAllText(file,original);
            File.WriteAllText(rival,"external");
            Func<bool,RendererFG.ProfilePlan> plan=restore=>new RendererFG.ProfilePlan(gta,restore,file,backup);
            Action<bool> ok=delegate{};
            var before=plan(false);
            Check(!File.Exists(backup)&&File.ReadAllText(file)==original,"confirmation preview does not save");
            File.AppendAllText(file,edit);
            StreamRefuse(()=>before.Commit(ok));
            Check(File.ReadAllText(file)==original+edit&&!File.Exists(backup),"concurrent edit after preview preserved");
            File.WriteAllText(file,original);
            int calls=0;
            StreamRefuse(()=>plan(false).Commit(delegate{if(++calls==3)throw new IOException("process started");}));
            Check(calls==3&&File.ReadAllText(file)==original&&!File.Exists(backup),"late process stops before receipt promotion");
            Action<bool> locked=delegate(bool off){
                calls++;
                if(calls<2)return;
                StreamRefuse(()=>File.AppendAllText(file,edit));
                StreamRefuse(()=>File.Replace(rival,file,null));
                if(calls==4){
                    StreamRefuse(()=>File.AppendAllText(backup,edit));
                    StreamRefuse(()=>File.Replace(rival,backup,null));
                }
            };
            calls=0;plan(false).Commit(locked);
            Check(calls==4&&File.ReadAllText(file)==configured&&File.ReadAllText(backup)==original&&File.ReadAllText(rival)=="external",
                "exclusive save through final check");
            var stamp=File.GetLastWriteTimeUtc(file);
            Check(plan(false).Commit(ok).Contains("Already")&&stamp==File.GetLastWriteTimeUtc(file),"idempotent apply");
            var restorePlan=plan(true);
            File.AppendAllText(backup,edit);
            StreamRefuse(()=>restorePlan.Commit(ok));
            Check(File.ReadAllText(file)==configured&&File.ReadAllText(backup)==original+edit,"changed receipt blocks restore");
            File.WriteAllText(backup,original);
            File.WriteAllText(file,gta?configured.Replace("4x","3x"):configured.Replace("type=0","type=1"));
            StreamRefuse(()=>plan(true).Commit(ok));
            StreamRefuse(()=>plan(false).Commit(ok));
            File.WriteAllText(file,configured+edit);
            calls=0;
            StreamRefuse(()=>plan(true).Commit(delegate{if(++calls==4)throw new IOException("late conflict");}));
            Check(File.ReadAllText(file)==configured+edit&&File.ReadAllText(backup)==original,"final conflict preserves both versions");
            calls=0;
            plan(true).Commit(off=>{Check(off==!gta,"only explicit off bypasses external check");locked(off);});
            Check(calls==4&&File.ReadAllText(file)==original+edit&&File.ReadAllText(backup)==original&&
                Directory.GetFiles(Path.GetDirectoryName(backup),"*.recovery").Any(p=>File.ReadAllText(p)==configured+edit),
                "restore preserves unrelated fields and keeps a restore preimage");
            Check(plan(true).Commit(ok).Contains("already restored"),"restore retry no-op");
            plan(false).Commit(ok);
            Check(File.ReadAllText(file)==configured+edit&&File.ReadAllText(backup)==original,"reapply keeps first backup");
            Console.WriteLine("PASS "+(gta?"VODKA":"Lichii FG")+" exclusive apply and restore, backup races, late process, retry and manual changes");
        }finally{Directory.Delete(folder,true);}
    }
    static void RendererPolling(){
        var monitor=new RendererMonitor();
        int[] calls=new int[3];
        int queries=0;
        Func<int,RendererMonitor.Reading> read=delegate(int i){
            calls[i]++;
            return new RendererMonitor.Reading{Report="report "+i,Session="sample "+i,
                Pair=i==RendererMonitor.Portable?new LichiiStatus.Pair{Text="two intervals",Band=4,Start=1,End=7}:null};
        };
        Func<int,bool> managed=delegate(int i){queries++;return i!=0;};
        var dash=RendererMonitor.Capture(new[]{true,false,true},false,managed,read);
        Check(queries==0&&calls.SequenceEqual(new[]{1,0,1})&&monitor.Notice(2,dash[2])==null,"dashboard skips unneeded readers and tray checks");
        var batch=RendererMonitor.Capture(new[]{true,true,false},true,managed,read);
        Check(calls.SequenceEqual(new[]{2,1,2})&&queries==3&&monitor.Notice(0,batch[0])==null&&
            monitor.Notice(1,batch[1])=="report 1"&&monitor.Notice(2,batch[2])=="two intervals","one read per edition and managed notices only");
        var tray=RendererMonitor.Capture(new bool[3],true,managed,read);
        Check(calls.SequenceEqual(new[]{2,2,3})&&tray[0]==null&&monitor.Notice(2,tray[2])==null,"tray skips inactive and previously announced samples");
        tray[2].Session=null;Check(monitor.Notice(2,tray[2])==null,"no session");
        tray[2].Session="new";Check(monitor.Notice(2,tray[2])=="two intervals","fresh process");
        var partial=RendererMonitor.Capture(new[]{true,true,false},true,i=>{
            if(i==0)throw new IOException("ambiguous");return true;
        },i=>{if(i==1)throw new IOException("private");return read(i);});
        Check(!partial[0].Notify&&partial[0].Report=="report 0"&&partial[1].Session==null&&!partial[1].Report.Contains("private")&&
            partial[2].Report=="report 2","report failure stays local and private");
        int count=0;
        try{
            RendererMonitor.Capture(new[]{true,true,true},false,managed,i=>{
                count++;throw new IOException("device error",unchecked((int)0x8007045D));
            });
            throw new Exception("ignored disk fault");
        }catch(IOException ex){Check(Game.DiskFault(ex)&&count==1,"stop remaining reads on device error");}
        Console.WriteLine("PASS shared renderer reads, tray deduplication, current sessions, failure isolation and disk stop");
    }
    static void RendererReports(string stamp,string stream,Hardware ampere){
        string ls=stream.Replace("type=2","type=0").Replace("target_rate=60","target_rate=0");
        Check(LichiiStatus.Configuration(ls,ampere).Contains("Fixed 4×")&&
            !LichiiStatus.Configuration(ls.Replace("target_rate=0","target_rate=120"),ampere).Contains("Fixed")&&
            !LichiiStatus.Configuration(ls.Replace("multiplier\\default=false","multiplier\\default=true"),ampere).Contains("Fixed"),
            "fixed request needs known rate and multiplier");
        string blocked=stamp+"Frame generation: NVIDIA DLSS-G unavailable (no game motion vectors for PRIVATE), using optical flow up to 4x towards 240 FPS, presenting VK_FORMAT_B8G8R8A8_UNORM";
        string flow=stamp+"Frame generation (optical flow up to 4x towards 240 FPS) generating: 60 game FPS + 90 generated, 1.5 per game frame";
        var observed=LichiiStatus.Read(blocked+"\n"+flow);
        Check(observed.Fresh(62)&&observed.Info.Contains("Optical Flow")&&observed.Info.Contains("150 FPS")&&
            observed.Info.Contains("missing game inputs")&&!observed.Info.Contains("PRIVATE"),"reported fallback rate and privacy");
        string fixedLs=flow.Replace("optical flow up to 4x towards 240 FPS","LSFG 4x").Replace("90 generated","87 generated");
        foreach(string warning in new[]{"FlyHigh initialization failed","FlyHigh stopped for this session",
            "Frame generation: this build has no FlyHigh","Frame generation: FlyHigh needs SDR output and the model"}){
            string failure=flow.Replace("optical flow","FlyHigh")+"\n"+stamp+warning+"; using optical flow";
            Check(!LichiiStatus.Read(failure).Positive&&LichiiStatus.Read(failure+"\n"+flow).Fresh(62)&&
                !LichiiStatus.Read(failure+"\n"+flow).Info.Contains("waiting"),"FlyHigh handoff requires new optical flow evidence");
        }
        Check(LichiiStatus.Read(fixedLs).Info.Contains("147 FPS")&&!LichiiStatus.Read(fixedLs).Info.Contains("240"),"rounded LSFG output distinct from target");
        foreach(string bad in new[]{flow.Replace("4x","2x"),flow.Replace("90 generated","999 generated"),flow.Replace("1.5","1.0"),
            flow.Replace("optical flow","unknown"),flow.Replace("Render.Vulkan","Frontend"),flow.Replace("60 game","0 game")})
            Check(!LichiiStatus.Read(bad).Positive,"impossible flow sample");
        string stop=stamp+"NVIDIA Streamline stopped (result 0)",restart=stamp+"NVIDIA Streamline 2.14.16 started from PRIVATE";
        string exit=stamp+"Shutdown requested; waiting for emulation thread",boot=stamp+"Booting game: PRIVATE";
        foreach(string boundary in new[]{stop,exit,boot,restart}){
            var after=LichiiStatus.Read(blocked+"\n"+flow+"\n"+boundary);
            Check(!after.Positive&&!after.Info.Contains("PRIVATE"),"retire previous game output");
        }
        var next=LichiiStatus.Read(blocked+"\n"+flow+"\n"+exit+"\n"+flow+"\n"+stop+"\n"+restart+"\n"+boot+"\n"+fixedLs);
        Check(next.Fresh(62)&&next.Info.Contains("LSFG")&&!next.Info.Contains("unavailable"),"new game clears old fallback");
        Console.WriteLine("PASS Lichii fixed requests, real LSFG and optical flow rates, shutdown and same-process game changes");
        string lab=stamp.Replace("renderer.cpp:40:Present:",@"video_core\vulkan_common\streamline.cpp:1051:FrameGenAfterPresent:")+
            "Lab DLSS-G: 3.000 s, 180 presents, 720 shown, 180 four, 0 invalid, configured 4x";
        var full=LichiiStatus.Read(lab,true);
        Check(full.Fresh(62,8)&&!full.Fresh(69,8)&&full.Info.Contains("4× throughout")&&full.Info.Contains("240 FPS")&&
            full.Info.Contains("60 real + 180 generated")&&!LichiiStatus.Read(lab).Positive&&!LichiiStatus.Read(flow,true).Positive,"profile-specific interval");
        var half=LichiiStatus.Read(lab.Replace("720 shown, 180 four","360 shown, 0 four"),true);
        var part=LichiiStatus.Read(lab.Replace("720 shown, 180 four","719 shown, 179 four"),true);
        var none=LichiiStatus.Read(lab.Replace("720 shown, 180 four","180 shown, 0 four"),true);
        Check(half.Positive&&half.Info.Contains("2× average")&&half.Info.Contains("120 FPS")&&half.Info.Contains("4× configured")&&!half.Info.Contains("4× throughout")&&
            part.Info.Contains("3.99× average")&&!none.Positive&&none.Info.Contains("1×"),"configured 4x cannot certify generated output");
        foreach(string bad in new[]{lab.Replace("0 invalid","1 invalid"),lab.Replace("720 shown","721 shown"),lab.Replace("720 shown","719 shown"),
            lab.Replace("180 four","181 four"),lab.Replace("180 four","179 four"),lab.Replace("180 presents","0 presents"),lab.Replace("4x","2x"),
            lab.Replace("3.000","4.001"),lab.Replace("3.000","2.999"),lab.Replace("FrameGenAfterPresent","Other"),lab.Replace("4x","4"),
            exit,stop,restart,boot,stamp+"DLSS Frame Generation off (4x, GPU max 4x) (result 0)",stamp+"DLSS Frame Generation status 0x10",
            stamp+"DLSS Frame Generation: tagging failed (result 3)",stamp+"DLSS Frame Generation on (4x, GPU max 4x) (result 0)"})
            Check(!LichiiStatus.Read(lab+"\n"+bad,true).Positive,"invalid interval or transition retires portable reading");
        Console.WriteLine("PASS portable DLSS-G 4x, 3.99x, 2x and 1x counters, rejected timing, mode and invalid intervals");
        Func<string,int,string> at=(line,t)=>line.Replace("60.140529",t+".140529");
        string slowLab=lab.Replace("180 presents, 720 shown, 180 four","150 presents, 600 shown, 150 four");
        string timing=lab.Substring(0,lab.IndexOf("Lab DLSS-G:"))+
            "DLSS Frame Generation: 301 of 301 rendered frames presented with generated ones (last: 4 presented); "+
            "per frame: present call 0.35 ms, present interval 20.00 ms, worker waits (inputs fence + tagging) 0.80 ms, "+
            "render wait + acquire 2.40 ms, renderer waits for a free frame 5.20 ms";
        string firstTiming=timing.Replace("301 of 301","1 of 1").Replace("20.00","0.00");
        string slowPair=at(slowLab,63)+"\n"+at(slowLab,66);
        string timed=firstTiming+"\n"+slowPair+"\n"+at(timing,66);
        var delayed=LichiiStatus.Read(timed,true);
        Check(delayed.TimingHint(67).Contains("20 ms apart")&&delayed.TimingHint(67).Contains("5.2 ms per frame (waiting for a free frame)")&&
            delayed.TimingHint(66)==""&&delayed.TimingHint(75)==""&&delayed.Info.Contains("200 FPS")&&
            !LichiiStatus.Read(firstTiming+"\n"+at(timing,66),true).Positive,"timing labels are not generation evidence");
        foreach(string badTiming in new[]{timed.Replace("20.00","21.00"),timed.Replace("301 of 301","302 of 301"),
            timed.Replace("301 of 301","601 of 601"),timed.Replace("last: 4","last: 1"),timed.Replace("20.00","PRIVATE"),
            timed.Replace("301 of 301","2 of 301"),timed.Replace(firstTiming,firstTiming.Replace("last: 4","last: 1")),
            timed.Replace("last: 4","last: 3"),
            timed.Replace("150 presents, 600 shown, 150 four","120 presents, 480 shown, 120 four"),
            timed.Replace("150 presents, 600 shown, 150 four","160 presents, 640 shown, 160 four"),
            timed.Replace("600 shown, 150 four","200 shown, 0 four"),
            timed.Replace("600 shown, 150 four","300 shown, 0 four").Replace("last: 4","last: 3"),
            timed.Replace("5.20","40.20"),timed.Replace(slowLab.Substring(slowLab.IndexOf("Lab DLSS-G:")),lab.Substring(lab.IndexOf("Lab DLSS-G:"))),
            timed.Replace(firstTiming,firstTiming+"\n"+restart),slowPair+"\n"+at(timing,66),timed+"\n"+at(timing,67),
            timed+"\n"+at(timing,67).Replace("5.20","PRIVATE"),timed+"\n"+at(stop,67)})
            Check(LichiiStatus.Read(badTiming,true).TimingHint(68)=="","reject inconsistent, unpaired, reset or uncorroborated timing");
        Check(LichiiStatus.Read(firstTiming+"\n"+at(slowLab,64)+"\n"+at(timing,66)+"\n"+at(slowLab,67),true).TimingHint(68)!=""&&
            LichiiStatus.Read(timed.Replace("600 shown, 150 four","375 shown, 0 four").Replace("last: 4","last: 3"),true).TimingHint(68)!="",
            "allow partial overlap and feasible mixed multipliers");
        Check(LichiiStatus.Read(timed.Replace("0.35","7.00"),true).TimingHint(67).Contains("(present call)")&&
            LichiiStatus.Read(timed.Replace("0.80","7.00"),true).TimingHint(67).Contains("(input fence and tagging)")&&
            LichiiStatus.Read(timed.Replace("2.40","7.00"),true).TimingHint(67).Contains("(render wait and acquire)")&&
            LichiiStatus.Read(timed,true).Trend==LichiiStatus.Read(slowPair,true).Trend,"only largest delay and no change to readings");
        Console.WriteLine("PASS portable pacing waits require an adjacent 300-present batch and two recent slow base intervals");
        string idle=lab.Replace("720 shown, 180 four","180 shown, 0 four");
        string slower=lab.Replace("3.000","4.000").Replace("180 presents, 720 shown, 180 four","120 presents, 480 shown, 120 four");
        var weighted=LichiiStatus.Read(lab+"\n"+at(slower,64),true);
        Check(full.Trend==""&&weighted.Trend.Contains("7 s average")&&weighted.Trend.Contains("171.4 FPS")&&
            weighted.Trend.Contains("42.9 real")&&weighted.Trend.Contains("4× on 300 of 300")&&
            weighted.Trend.Contains("needs 60 real")&&!weighted.Trend.Contains("Follow game"),"weighted base limit");
        var lost=LichiiStatus.Read(lab+"\n"+at(idle,63),true);
        Check(lost.Trend.Contains("150 FPS")&&lost.Trend.Contains("2.5× measured")&&
            lost.Trend.Contains("Follow game")&&!lost.Positive,"include 1x in trend without certifying current generation");
        var line2x=lab.Replace("720 shown, 180 four","360 shown, 0 four").Replace("4x","2x");
        var changed=LichiiStatus.Read(lab+"\n"+at(line2x,63)+"\n"+at(line2x,66),true);
        Check(changed.Trend.Contains("6 s average")&&changed.Trend.Contains("2× configured")&&!changed.Trend.Contains("4×"),"mode reset");
        string ceiling=stamp.Replace("renderer.cpp:40:Present:",@"vulkan_common\streamline.cpp:975:FrameGenBeforePresent:")+
            "DLSS Frame Generation: 4x asked, this GPU does 2x";
        string cappedLines=at(line2x,63)+"\n"+at(line2x,66);
        var capped=LichiiStatus.Read(ceiling+"\n"+cappedLines,true);
        Check(!LichiiStatus.Read(ceiling,true).Positive&&capped.Positive&&capped.Info.Contains("2× configured · last reported request 4× (capped)")&&
            capped.Trend.Contains("2× measured")&&capped.Trend.Contains("120 FPS")&&
            capped.RecentPair().Text.Contains("last reported request 4× (capped)")&&capped.RecentPair().Band==2&&!capped.CheckOverride,
            "a renderer limit is distinct from a fixed mod override or a deliberate 2x choice");
        string modern=lab.Replace("streamline.cpp","streamline_frame_gen.cpp");
        string currentPrefix=stamp.Replace("renderer.cpp:40:Present:","streamline_frame_gen.cpp:241:SetMode:");
        string currentLimit=currentPrefix+"DLSS-G: 4x asked, this system does up to 2x (numFramesToGenerateMax 1)";
        string currentOn=currentPrefix+"DLSS-G: on, 1 generated frames per frame (up to 1 on this system); swapchain 2560x1440";
        string currentOK=currentPrefix.Replace("SetMode","FrameGenAfterPresent")+"DLSS-G: status ok";
        string startup=currentLimit+"\n"+currentOn+"\n"+currentOK;
        string currentPairs=cappedLines.Replace("streamline.cpp","streamline_frame_gen.cpp");
        var clamped=LichiiStatus.Read(startup+"\n"+currentPairs,true);
        Check(!LichiiStatus.Read(startup,true).Positive&&clamped.Positive&&clamped.RecentPair().Band==2&&
            clamped.Info.Contains("2× configured · last reported request 4× (capped)")&&!clamped.CheckOverride,
            "715 startup options and status preserve current renderer limit without reporting generation");
        Check(LichiiStatus.Read(modern,true).Info==full.Info&&!LichiiStatus.Read(modern,false).Positive&&
            !LichiiStatus.Read(modern.Replace("streamline_frame","badstreamline_frame"),true).Positive&&
            !LichiiStatus.Read(modern.Replace("0 invalid","1 invalid"),true).Positive,"715 validated portable intervals only");
        foreach(string prefix in new[]{startup.Replace("1 generated","2 generated"),startup.Replace("SetMode","Other"),
            currentLimit+"\n"+at(currentOK,61),startup+"\n"+currentPrefix+"DLSS-G: status bad"})
            Check(!LichiiStatus.Read(prefix+"\n"+currentPairs,true).Info.Contains("request"),"no superseded 715 cap");
        foreach(string message in new[]{"off, no DLSS inputs for 15 frames","off (swapchain under 540 pixels)",
            "off, frame generation was turned off"}){
            var problem=LichiiStatus.Read(modern+"\n"+at(currentPrefix,61)+"DLSS-G: "+message+" PRIVATE",true);
            Check(!problem.Positive&&!problem.Info.Contains("PRIVATE")&&!problem.Info.Contains("Keep the game focused"),
                "specific 715 stop replaces old evidence");
        }
        var unavailable=LichiiStatus.Read(modern+"\n"+at(stamp,61)+"DLSS Frame Generation: no plugin (result 2)\n"+
            at(stamp,62)+"DLSS-G unavailable: PRIVATE",true);
        Check(!unavailable.Positive&&unavailable.Info.Contains("Streamline")&&!unavailable.Info.Contains("focused")&&
            !unavailable.Info.Contains("PRIVATE"),"715 startup failure must not suggest refocusing");
        var clampedAgain=LichiiStatus.Read(startup+"\n"+currentPairs+"\n"+at(currentPrefix,67)+"DLSS-G: off, no DLSS inputs\n"+
            at(startup,68)+"\n"+at(line2x.Replace("streamline.cpp","streamline_frame_gen.cpp"),71),true);
        Check(clampedAgain.Positive&&clampedAgain.Info.Contains("(capped)")&&clampedAgain.RecentPair()==null,"fresh 715 clamp after losing inputs");
        Console.WriteLine("PASS Lichii 715 renderer intervals, startup limit, status, no input and output size failures");
        foreach(string prefix in new[]{ceiling.Replace("4x asked","2x asked"),ceiling.Replace("cpp:975","cpp:invalid"),
            ceiling.Replace("2x","3x"),at(ceiling,50),ceiling+"\n"+boot,ceiling+"\n"+restart,ceiling+"\n"+stamp+"DLSS-G: off"})
            Check(!LichiiStatus.Read(prefix+"\n"+cappedLines,true).Info.Contains("request"),"no stale or uncorroborated cap");
        foreach(string problem in new[]{"DLSS Frame Generation is not available (Streamline result 3, functions missing)",
            "DLSS Frame Generation: no plugin (result 2)","NVIDIA Streamline failed to start (result 4)",
            "DLSS Frame Generation is off: the device has no optical flow queue family",
            "DLSS Frame Generation is off: the device lacks some of its extensions","DLSS Frame Generation off by the player"}){
            var stopped=LichiiStatus.Read(lab+"\n"+at(lab,63)+"\n"+at(stamp,64)+problem+" PRIVATE",true);
            Check(!stopped.Positive&&stopped.Trend==""&&stopped.RecentPair()==null&&!stopped.Info.Contains("PRIVATE")&&
                !stopped.Info.Contains("focused")&&!stopped.Info.Contains("Waiting"),"retire stale success with a specific failure");
        }
        string manualOff=lab+"\n"+at(lab,63)+"\n"+at(stamp,64)+"DLSS Frame Generation off by the player; Reflex mode 0 (result 0)";
        string genericOff=at(stamp,64)+"DLSS Frame Generation off (1x, GPU max 4x) (result 0)";
        var disabled=LichiiStatus.Read(manualOff+"\n"+genericOff,true);
        Check(!disabled.Positive&&disabled.Info.Contains("switched off in Lichii")&&disabled.Trend==""&&
            !LichiiStatus.Read(manualOff+"\n"+at(stamp,64)+"DLSS Frame Generation on by the player\n"+genericOff,true).Info.Contains("switched off")&&
            !LichiiStatus.Read(manualOff+"\n"+at(boot,64)+"\n"+genericOff,true).Info.Contains("switched off"),"manual off survives the renderer acknowledgement only");
        string missing=stamp+"DLSS Frame Generation: no plugin (result 2)";
        Check(LichiiStatus.Read(missing+"\n"+restart,true).Info.Contains("Check files")&&
            !LichiiStatus.Read(missing+"\n"+at(restart,70),true).Info.Contains("Check files")&&
            !LichiiStatus.Read(missing+"\n"+boot,true).Info.Contains("Check files"),"adjacent upscaling-only start preserves plugin warning");
        Console.WriteLine("PASS renderer caps, configured versus requested rates, plugin and device failures, mode boundaries and diagnostic privacy");
        var roll=LichiiStatus.Read(idle+"\n"+String.Join("\n",Enumerable.Range(1,5).Select(i=>at(lab,60+3*i))),true);
        Check(roll.Trend.Contains("15 s average")&&roll.Trend.Contains("240 FPS")&&roll.Trend.Contains("900 of 900"),"last five only");
        foreach(string interrupt in new[]{stop,exit,boot,restart,lab.Replace("0 invalid","2 invalid"),stamp+"DLSS-G unavailable",
            stamp+"DLSS-G: slDLSSGGetState failed",stamp+"DLSS-G: query returned 1",stamp+"DLSS-G: no frame token",
            stamp+"DLSS-G: off",stamp+"DLSS Frame Generation off",flow,stamp+"DLSS Frame Generation status 0x3"}){
            var interrupted=LichiiStatus.Read(lab+"\n"+at(lab,63)+"\n"+at(interrupt,64),true);
            Check(!interrupted.Positive&&interrupted.Trend=="","event clears both interval and rolling evidence");
            var split=LichiiStatus.Read(lab+"\n"+at(interrupt,61)+"\n"+at(lab,63),true);
            Check(split.Trend=="","never bridge generation transition");
        }
        foreach(int end in new[]{55,60,61,64,77})
            Check(LichiiStatus.Read(lab+"\n"+at(lab,end),true).Trend=="","gap, overlap or duplicate");
        Check(LichiiStatus.Read(lab+"\n"+at(lab,63)+"\n"+at(exit,64),true).Trend=="","clear on exit");
        Console.WriteLine("PASS Lichii 4x weighted output, drops, base cap, five intervals, discontinuities, transitions and retirement");
        string limitedLine=lab.Replace("720 shown, 180 four","360 shown, 0 four");
        var two=LichiiStatus.Read(limitedLine+"\n"+at(limitedLine,63),true);
        var notifications=new RendererMonitor();
        var sample=new RendererMonitor.Reading{Report="current",Session="private-process-id",Notify=true};
        Func<LichiiStatus,string> notify=value=>{
            sample.Pair=value.RecentPair();
            return notifications.Notice(RendererMonitor.Portable,sample);
        };
        Func<string,int,LichiiStatus> pairAt=(line,t)=>LichiiStatus.Read(at(line,t-3)+"\n"+at(line,t),true);
        var first=pairAt(lab,63);
        var slowScreen=new DisplayTarget("private device","private adapter",1920,1080,60);
        string slowNote=RendererMonitor.DisplayNote(slowScreen,true);
        var measuredOnSlow=first.RecentPair(slowNote);
        Check(measuredOnSlow.Text.Contains("240 FPS")&&measuredOnSlow.Text.Contains("\nDisplay at check 1920×1080 at 60 Hz")&&
            measuredOnSlow.Text.Contains("full target")&&measuredOnSlow.Band==4&&!measuredOnSlow.Text.Contains("private")&&
            !first.RecentPair().Text.Contains("Hz"),"a 60 Hz screen cannot alter measured output or persist into the next read");
        Check(!RendererMonitor.DisplayNote(slowScreen,false).Contains("target")&&
            RendererMonitor.DisplayNote(new DisplayTarget("A","",1920,1080,1),true)==""&&
            RendererMonitor.DisplayNote(null,true)=="","no assumed target or default 60 Hz");
        foreach(int rate in new[]{239,240,360}){
            string note=RendererMonitor.DisplayNote(new DisplayTarget("A","",2560,1440,rate),true);
            Check(note.Contains(rate+" Hz")&&!note.Contains("target"),"nominal 240 or faster");
        }
        Console.WriteLine("PASS renderer window mode at check, 60 Hz advisory independent of 240 FPS, nominal refresh and unknown mode");
        int probes=0;
        var alternative=new DisplayTarget("other","private",2560,1440,239,"private id");
        Func<DisplayTarget,DisplayTarget> suggest=current=>{probes++;return alternative;};
        string otherNote=RendererMonitor.DisplayNote(slowScreen,true,suggest);
        Check(otherNote.Contains("60 Hz")&&otherNote.Contains("2560×1440 display at 239 Hz")&&!otherNote.Contains("private")&&
            first.RecentPair(otherNote).Text.Contains("239 Hz")&&first.RecentPair(otherNote).Band==4,"distinct fast display at check");
        RendererMonitor.DisplayNote(slowScreen,false,suggest);
        RendererMonitor.DisplayNote(alternative,true,suggest);
        RendererMonitor.DisplayNote(null,true,suggest);
        Check(probes==1,"only consult alternate screens below target");
        foreach(var other in new[]{null,new DisplayTarget("PRIVATE DEVICE","",3840,2160,240),
            new DisplayTarget("other","",0,0,240),new DisplayTarget("other","",3840,2160,238)})
            Check(RendererMonitor.DisplayNote(slowScreen,true,current=>other)==slowNote,"no unavailable or duplicate display");
        Console.WriteLine("PASS alternate display recommendation only for below-target checks, no identifiers or duplicate device");
        Check(!LichiiStatus.Read(at(lab,1),true).Positive&&pairAt(lab,4).RecentPair()==null&&
            pairAt(lab,6).RecentPair()!=null,"a pair cannot begin before process birth");
        var changing=LichiiStatus.Read(at(lab.Replace("720 shown, 180 four","360 shown, 0 four"),60)+"\n"+at(lab,63),true);
        Check(changing.Info.Contains("240 FPS")&&changing.RecentPair().PlayLine.Contains("180 FPS · 3× average over 6 s")&&
            changing.RecentPair().PlayLine.Contains("60 real + 120 generated · 4× configured")&&
            first.RecentPair().PlayLine.Contains("240 FPS · 4× throughout over 6 s"),"Play pair accounts for early changes");
        foreach(string boundary in new[]{boot,restart,stamp+"DLSS-G: off",stamp+"DLSS-G: status 0x10"}){
            Check(LichiiStatus.Read(boundary+"\n"+at(lab,62)+"\n"+at(lab,65),true).RecentPair()==null&&
                LichiiStatus.Read(boundary+"\n"+at(lab,63)+"\n"+at(lab,66),true).RecentPair()!=null,
                "both intervals must start after transition");
        }
        Console.WriteLine("PASS portable intervals cannot precede process birth, boot or renderer transition");
        var timeline=new LichiiTimeline();
        DateTime readAt=new DateTime(2026,1,1,0,0,0,DateTimeKind.Utc);
        Action<LichiiStatus,int> feed=(value,atSecond)=>{
            sample.Intervals=value.RecentWindows();
            timeline.Observe(sample,readAt.AddSeconds(atSecond));
        };
        feed(weighted,0);
        Check(timeline.Count==2&&timeline.Duration==7000&&timeline.Hit==3000&&timeline.Summary().Contains("42% of 7 s")&&
            timeline.Summary().Contains("171.4 FPS average")&&timeline.Summary().Contains("120 FPS lowest"),"time weighting vs sample count");
        var revision=timeline.Revision;
        var firstSummary=timeline.Recap;
        feed(weighted,1);
        Check(revision==timeline.Revision&&timeline.Count==2&&firstSummary==timeline.Recap&&
            firstSummary.Contains("171.4 FPS average")&&firstSummary.Contains("42.9 real + 128.6 generated")&&
            firstSummary.Contains("42%")&&!firstSummary.Contains("private"),"repeat read costs no duplicate frames or timestamp change");
        timeline.Clear();
        Check(timeline.Recap==null,"forget the last stretch");
        for(int n=1;n<=24;n++){
            string batch=String.Join("\n",Enumerable.Range(Math.Max(1,n-4),Math.Min(n,5)).Select(i=>at(lab,60+3*i)));
            feed(LichiiStatus.Read(batch,true),3*n);
        }
        Check(timeline.Count==20&&timeline.Hit==60000&&timeline.Duration==60000&&timeline.Summary().Contains("100% of 60 s"),
            "up to one minute of unique whole intervals");
        Check(timeline.HasLongerSample&&timeline.Recap.Contains("72 s")&&timeline.Recap.Contains("4320 of 4320")&&
            timeline.Recap.Contains("100%")&&timeline.Recap.Contains("240 FPS average"),"whole sample extends beyond the rolling minute");
        var recap=timeline.Recap;
        feed(pairAt(lab,129),73);
        Check(timeline.Count==20&&timeline.Recap==recap,"older readings cannot replace an active sample");
        timeline.Observe(null,readAt.AddSeconds(73));
        timeline.Observe(sample,readAt.AddSeconds(74));
        Check(timeline.Count==0&&timeline.Recap==recap,"stale tail after a busy poll cannot shorten or redate the recap");
        feed(pairAt(limitedLine,138),78);
        Check(timeline.Duration==6000&&timeline.Hit==0&&!timeline.HasLongerSample&&timeline.Recap.Contains("0 of 360")&&
            timeline.Recap.Contains("120 FPS average")&&!timeline.Recap.Contains("4320"),"no matching overlap starts a new series");
        sample.Session="another";
        feed(pairAt(limitedLine,141),81);
        Check(timeline.Count==2,"process identity changes retire prior intervals");
        timeline.Expire(readAt.AddSeconds(93));
        Check(timeline.Count==0&&timeline.Recap.Contains("0 of 360"),"chart expires while volatile recap remains");
        feed(LichiiStatus.Read(idle+"\n"+at(lab,63),true),94);
        Check(timeline.Count==0&&timeline.Recap.Contains("0 of 360"),"same process cannot replay older readings after expiry");
        feed(LichiiStatus.Read(at(idle,144)+"\n"+at(lab,147),true),95);
        Check(timeline.Count==2&&timeline.Hit==3000&&timeline.Summary().Contains("150 FPS average"),"base-only contribution");
        feed(none,97);Check(timeline.Count==0,"inactive latest interval releases chart");
        sample.Session=null;feed(first,98);
        Check(timeline.Count==0&&timeline.Recap.Contains("150 FPS average")&&timeline.Recap.Contains("50%"),"historical log has no live chart and cannot replace the recap");
        Console.WriteLine("PASS portable recap keeps just the last measured stretch, handles overlaps, longer play, gap and privacy");
        sample.Session="private-process-id";
        Console.WriteLine("PASS Lichii 240 chart time weighting, exact overlap, one-minute cap, dropout, session and expiry");
        var near=pairAt(lab.Replace("3.000","3.017").Replace("180 presents, 720 shown, 180 four","181 presents, 724 shown, 181 four"),63);
        feed(near,100);
        Check(near.Info.Contains("239.97 FPS")&&near.Trend.Contains("239.97 FPS")&&near.RecentPair().Text.Contains("239.97 FPS")&&
            timeline.Hit==0&&timeline.Summary().Contains("239.97 FPS")&&timeline.Summary().Contains("at least 99%")&&
            LichiiTimeline.Rate(14399,60000)=="239.98","near misses are consistent in the report, chart and tray");
        Console.WriteLine("PASS portable near-240 thresholds agree across all measured rate surfaces");
        Check(timeline.Assessment()=="","no intervention recommended just below target");
        Check(timeline.Recap.Contains("at least 99%")&&!timeline.Recap.Contains("Check the game"),"no false alarm around nominal refresh");
        timeline.Clear();feed(first,101);
        Check(timeline.Assessment().Contains("full 4×"),"sustained target with 4x");
        Check(timeline.Recap.Contains("4× measured on average")&&!timeline.Recap.Contains("below 237.6"),"all intervals on target");
        timeline.Clear();feed(weighted,102);
        Check(timeline.Assessment().Contains("4× held through the dips"),"full generation with a slow base");
        Check(timeline.Recap.Contains("4 s below 59.4")&&!timeline.Recap.Contains("Fewer frames"),"full 4x base shortfall");
        timeline.Clear();feed(two,103);
        Check(timeline.Assessment().Contains("Generation fell short"),"60 real with 2x output");
        Check(timeline.Recap.Contains("4× configured")&&timeline.Recap.Contains("2× measured on average")&&
            timeline.Recap.Contains("6 s with enough base")&&timeline.Recap.Contains("Fewer frames"),"separate request and actual multiplier");
        timeline.Clear();feed(changed,104);
        Check(timeline.Assessment().Contains("2× configured")&&timeline.Assessment().Contains("120 real"),"different configured rate");
        timeline.Clear();feed(capped,104);
        Check(timeline.Assessment().Contains("last reported request 4× (capped)")&&timeline.Assessment().Contains("120 real"),"chart explains cap");
        Check(timeline.Recap.Contains("last reported request 4× (capped)")&&timeline.Recap.Contains("too little for 2×")&&
            timeline.Recap.Contains("reported a cap")&&!timeline.Recap.Contains("Fewer frames"),"a lower configured ceiling differs from reduced delivery");
        Check(LichiiTimeline.Rate(358,3014)=="118.77"&&LichiiTimeline.Rate(239,3018)=="79.19"&&
            LichiiTimeline.Rate(594,5000)=="118.8"&&LichiiTimeline.Rate(396,5000)=="79.2","2x and 3x base rates just below and at the 99% boundary");
        timeline.Clear();feed(LichiiStatus.Read(limitedLine+"\n"+at(slower,64),true),105);
        Check(timeline.Assessment().Contains("1 below 59.4 real FPS   ·   1 below full 4×"),"different limits across intervals");
        Check(timeline.Recap.Contains("4 s below 59.4")&&timeline.Recap.Contains("3 s with enough base"),"non-overlapping time across mixed bottlenecks");
        timeline.Clear();feed(pairAt(lab.Replace("180 presents, 720 shown, 180 four","168 presents, 672 shown, 168 four"),63),105);
        Check(timeline.Recap.Contains("224 FPS average")&&timeline.Recap.Contains("56 real")&&timeline.Recap.Contains("6 s below 59.4")&&
            timeline.Recap.Contains("4× measured on average"),"56 real times 4 does not mean 240");
        Console.WriteLine("PASS portable target guide separates base limits, lower configured ceilings, incomplete generation and near-240 averages");
        timeline.Clear();feed(pairAt(limitedLine.Replace("180 presents, 360 shown","360 presents, 720 shown"),63),106);
        Check(timeline.Assessment().Contains("without continuous 4×"),"target met at 2x");
        timeline.Clear();feed(full,107);
        Check(timeline.Assessment()=="","no guidance on a single interval");
        timeline.Clear();feed(pairAt(limitedLine.Replace("180 presents, 360 shown","90 presents, 180 shown"),63),108);
        Check(timeline.Assessment().Contains("2 below 59.4 real FPS   ·   2 below full 4×"),"overlapping limits");
        var lowNear=pairAt(limitedLine.Replace("3.000","3.001"),63);
        timeline.Clear();feed(lowNear,109);
        Check(lowNear.Trend.Contains("59.98 real")&&lowNear.Trend.Contains("Follow game")&&
            timeline.Assessment().Contains("Generation fell short"),"59.98 real should not distract from missing generation");
        var edge=pairAt(lab.Replace("720 shown, 180 four","713 shown, 173 four"),63);
        timeline.Clear();feed(edge,110);
        Check(timeline.Summary().Contains("at least 99%")&&timeline.Assessment()==""&&!edge.Trend.Contains("Follow game")&&
            LichiiTimeline.Rate(5937,100000)=="59.37"&&LichiiTimeline.Rate(23757,100000)=="237.57",
            "237.67 FPS chart and trend agree");
        Console.WriteLine("PASS portable 240 FPS dips distinguish requested mode, base rate, incomplete generation and mixed limits");
        Check(notify(full)==null&&notify(lost)==null&&notify(LichiiStatus.Read(idle+"\n"+at(lab,63),true))==null&&
            notify(LichiiStatus.Read(lab+"\n"+at(lab,66),true))==null,"no transient, interrupted or base-only tray alert");
        string result=notify(first);
        Check(result.Contains("4× configured")&&result.Contains("4× throughout")&&result.Contains("240 FPS")&&
            result.Contains("60 real + 180 generated")&&!result.Contains("private")&&notify(first)==null,"measured portable pair once");
        Check(notify(two)==null&&notify(pairAt(limitedLine,66))==null,"overlapping or backwards correction rejected");
        var correction=notify(pairAt(limitedLine,69));
        Check(correction.Contains("2× average")&&correction.Contains("4× configured")&&correction.Contains("120 FPS")&&
            notify(pairAt(limitedLine,75))==null&&notify(pairAt(line2x,81))==null,"confirmed 2x ceiling and no repeat on mode change");
        Check(notify(pairAt(lab,84)).Contains("4× throughout")&&notify(pairAt(limitedLine,90))==null,"recovery with bounded follow-ups");
        sample.Session="second";
        sample.Notify=false;Check(notify(weighted)==null,"dashboard-only samples stay quiet");sample.Notify=true;
        Check(notify(weighted).Contains("171.4 FPS")&&weighted.RecentPair().Text.Contains("42.9 real")&&
            weighted.RecentPair().Text.Contains("7 s"),"new process resets with weighted duration");
        var close=pairAt(lab.Replace("720 shown, 180 four","719 shown, 179 four"),90).RecentPair();
        Check(close.Text.Contains("3.99× average")&&close.Band==0&&changed.RecentPair().Band==0,"no rounding or false correction");
        Console.WriteLine("PASS portable tray waits for two valid intervals, measured rates, 4x to 2x correction, recovery and session reset");
        string titleStart=stamp.Replace("Render.Vulkan","Frontend").Replace("renderer.cpp:40:Present:",@"yuzu\main_window.cpp:2360:BootGame:")+
            "Booting game: ABCD012345678901 | PRIVATE GAME | 1.0";
        var sameProcess=new RendererMonitor();
        Func<string,bool,string> noticeFor=(text,portable)=>{
            var evidence=LichiiStatus.Read(text,portable);
            return sameProcess.Notice(portable?RendererMonitor.Portable:RendererMonitor.Standard,
                new RendererMonitor.Reading{Report=evidence.Info,Session="same emulator",Notify=true,
                    Pair=evidence.RecentPair(),Observed=evidence.Observed});
        };
        foreach(bool portable in new[]{true,false}){
            Func<int,string> lines=n=>portable?at(lab,n)+"\n"+at(lab,n+3):at(flow,n);
            string prior=lines(60),newGame=at(titleStart,70)+"\n"+at(restart,71)+"\n"+lines(74);
            Check(noticeFor(prior,portable)!=null&&noticeFor(at(restart,65)+"\n"+lines(68),portable)==null,
                "no repeat just because Streamline restarted");
            Check(noticeFor(at(boot,70)+"\n"+lines(74),portable)==null&&
                noticeFor(at(titleStart.Replace("ABCD","xxxx"),70)+"\n"+lines(74),portable)==null,
                "unrecognized log prefixes or malformed boot IDs cannot trigger extra notifications");
            string early=at(titleStart,70).Replace("70.140529","70.160529")+"\n"+at(flow,70);
            if(!portable)Check(!LichiiStatus.Read(early).Positive&&noticeFor(early,false)==null&&
                !new LichiiStatus.Observation{Boot=70.16,End=70.14}.NewGame(60,70.14),
                "a standard reading 20 ms before the new game cannot re-arm notifications");
            string again=noticeFor(newGame,portable);
            Check(again!=null&&!again.Contains("PRIVATE")&&!again.Contains("ABCD")&&noticeFor(newGame,portable)==null&&
                noticeFor(lines(80),portable)==null&&noticeFor(at(titleStart,60)+"\n"+lines(82),portable)==null,
                "second game with same output gets one fresh reading even after the boot record leaves the tail");
            Check(noticeFor(at(titleStart,90)+"\n"+at(lab,93),portable)==null,"wait for enough new evidence");
            Check(noticeFor(at(titleStart,90)+"\n"+lines(93),portable)!=null,"subsequent same-process game");
        }
        Console.WriteLine("PASS standard and portable Lichii same-process game changes, stable output, short samples, log truncation and privacy");
        string zero=at(idle,54)+"\n"+at(idle,57)+"\n"+idle;
        var silent=LichiiStatus.Read(zero,true);
        var initial=silent.BaseReading(62);
        Check(initial!=null&&initial.Band==1&&initial.Text.Contains("0 generated")&&initial.Text.Contains("60 real FPS")&&
            initial.Text.Contains("9 s")&&!silent.Positive&&!silent.Fresh(62)&&silent.RecentPair()==null&&silent.RecentWindows()==null&&
            silent.BaseReading(69)==null&&silent.BaseReading(60)==null,"base-only help cannot certify positive evidence");
        foreach(var invalid in new[]{at(idle,57)+"\n"+idle,zero+"\n"+stop,zero+"\n"+restart,
            zero.Replace("180 presents, 180 shown","42 presents, 42 shown"),zero.Replace(at(idle,57),at(idle,57).Replace("4x","2x")),
            zero.Replace("57.140529","56.140529"),zero.Replace("0 invalid","1 invalid"),zero.Replace(at(idle,57),at(lab,57))})
            Check(LichiiStatus.Read(invalid,true).BaseReading(62)==null,"short, slow, expired or mixed output is not a base-only run");
        var held=LichiiStatus.Read(zero.Replace("4x","2x"),true);
        DateTime startedAt=new DateTime(2026,12,1,1,1,1,DateTimeKind.Utc);
        long bornAt=startedAt.ToFileTimeUtc(),unix=(startedAt.Ticks-621355968000000000L)/10000000;
        var denied=new RendererFG.Status{pid=44,processBirth=bornAt,heartbeat=unix+61,ampereAdmissionUnavailable=true,
            ampereStartupFailureMask=128,ampereFirstFailure=170,restartRequired=true,actualFramesPresented=1};
        Func<int,bool> explained=id=>held.ExplainHold(denied,id,bornAt,startedAt.AddSeconds(62)).Text.Contains("exit Lichii completely");
        Check(explained(44)&&!explained(45)&&held.BaseReading(62).Text.Contains("2× configured")&&
            !held.Positive&&held.RecentWindows()==null&&full.ExplainHold(denied,44,bornAt,startedAt.AddSeconds(62))==null,"2x startup hold with real zero-output samples");
        denied.heartbeat-=12;Check(!explained(44),"stale heartbeat");
        denied.heartbeat+=12;denied.processBirth++;Check(!explained(44),"wrong session");
        denied.processBirth--;denied.restartRequired=false;Check(!explained(44),"no restart flag");
        denied.restartRequired=true;denied.appliedFrameGenerationOn=true;Check(!explained(44),"conflicting state");
        denied.appliedFrameGenerationOn=false;denied.ampereFirstFailure=null;Check(!explained(44),"unknown failure");
        string thirty=lab.Replace("180 presents, 720 shown, 180 four","90 presents, 360 shown, 90 four");
        string generic=at(stamp,55)+"TagGenericFrameGen: DLSS Frame Generation without the game's motion: optical flow only at 1920x1080\n";
        var cappedThirty=LichiiStatus.Read(generic+at(thirty,57)+"\n"+thirty,true).RecentPair();
        Check(cappedThirty.Text.Contains("Optical flow")&&cappedThirty.Text.Contains("120 FPS")&&
            cappedThirty.Text.Contains("adaptive 8× alone")&&!cappedThirty.Text.Contains("DLSS-G")&&
            !LichiiStatus.Read(generic+at(boot,56)+"\n"+lab,true).Info.Contains("Optical flow"),"30 Hz optical path and boot reset");
        Console.WriteLine("PASS Lichii 30 to 120 FPS, same-process startup failure 170, stale and conflicting status rejected");
        var help=new RendererMonitor();
        Func<LichiiStatus.Pair,string> ping=p=>help.Notice(RendererMonitor.Portable,new RendererMonitor.Reading{
            Session="fixture",Report="local",Notify=true,Pair=p});
        Check(ping(initial)!=null&&ping(initial)==null&&ping(pairAt(lab,63).RecentPair())==null&&
            ping(pairAt(lab,66).RecentPair()).Contains("4× throughout"),"one early hint then wait for new measured frames");
        var pause=LichiiStatus.Read(at(idle,69)+"\n"+at(idle,72)+"\n"+at(idle,75),true);
        Check(ping(pause.BaseReading(76))==null&&ping(pairAt(limitedLine,81).RecentPair()).Contains("2× average")&&
            ping(pairAt(lab,87).RecentPair()).Contains("4× throughout"),"pausing stays quiet and early hint does not consume corrections");
        var reboot=LichiiStatus.Read(at(titleStart,90)+"\n"+at(idle,93)+"\n"+at(idle,96)+"\n"+at(idle,99),true);
        Check(ping(reboot.BaseReading(100))!=null&&ping(reboot.BaseReading(100))==null,"new boot can show one new hint");
        Console.WriteLine("PASS portable no-generation help requires three clean base-only intervals and preserves later positive alerts");
        var afterPlay=new LichiiTimeline();
        var quiet=new RendererMonitor.Reading{Session="anonymous",Pair=initial};
        afterPlay.Observe(quiet,readAt);
        var quietNote=afterPlay.Recap;
        afterPlay.Observe(quiet,readAt.AddSeconds(1));
        Check(quietNote.Contains("0 generated frames over 9 s")&&!quietNote.Contains("FPS average")&&
            !quietNote.Contains("anonymous")&&afterPlay.Recap==quietNote&&afterPlay.Count==0,"base-only note without positive chart or redating");
        var activeReading=new RendererMonitor.Reading{Session="anonymous",
            Intervals=LichiiStatus.Read(zero+"\n"+at(lab,63)+"\n"+at(lab,66),true).RecentWindows()};
        afterPlay.Observe(activeReading,readAt.AddSeconds(6));
        Check(activeReading.Intervals.Length==5&&afterPlay.Duration==6000,"exclude previously confirmed pause in rolling log");
        afterPlay.Observe(quiet,readAt.AddSeconds(7));
        Check(afterPlay.Count==2&&afterPlay.Recap.Contains("240 FPS average")&&!afterPlay.Recap.Contains("0 generated frames over"),"older pause cannot replace measured recovery");
        quiet.Pair=pause.BaseReading(76);
        afterPlay.Observe(quiet,readAt.AddSeconds(15));
        Check(afterPlay.Count==0&&afterPlay.Recap.Contains("0 generated frames over")&&afterPlay.Recap.Contains("Earlier reading")&&
            afterPlay.Recap.Contains("240 FPS average"),"later pause separate from earlier counters");
        quiet.Session="new";
        afterPlay.Observe(quiet,readAt.AddSeconds(16));
        Check(!afterPlay.Recap.Contains("Earlier reading"),"new process discards earlier performance");
        afterPlay.Forget(readAt.AddSeconds(17));afterPlay.Observe(quiet,readAt.AddSeconds(18));
        Check(afterPlay.Recap==null,"clear blocks replay of earlier base-only events");
        afterPlay.Observe(quiet,readAt.AddSeconds(50));
        Check(afterPlay.Recap!=null&&!afterPlay.Recap.Contains("Earlier reading"),"fresh base-only check after clear");
        Console.WriteLine("PASS dated no-generation check separate from earlier portable output, stale replay, process change and selective clear");
        var when=new DateTime(2026,12,19,12,0,0,DateTimeKind.Utc);
        long birth=when.AddSeconds(-64).ToFileTimeUtc();
        long beat=(long)(when-new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc)).TotalSeconds;
        var mod=new RendererFG.Status{pid=71,processBirth=birth,heartbeat=beat-1,requestRevision=3,appliedRevision=3,
            mode="fixed",followGame=false,multiplier=2,appliedMultiplier=2,actualFramesPresented=2,safeMaximumMultiplier=4,
            appliedFrameGenerationOn=true,activeFrameGeneration="dlss",fpsSampleAgeMs=120,fpsOutputSource=4,
            realFpsMilli=60000,dlssFpsMilli=120000};
        Func<string> reason=()=>two.WithOverride(mod,71,birth,when);
        Func<int,string> trayReason=id=>{
            RendererFG.TwoReason cause;
            two.WithOverride(mod,id,birth,when,out cause);
            return two.RecentPair(slowNote,cause).Text;
        };
        Check(trayReason(71).Contains("Follow game")&&trayReason(71).Contains("120 FPS")&&trayReason(71).Length<=255&&
            !trayReason(72).Contains("Follow game")&&!two.RecentPair().Text.Contains("Follow game")&&
            !capped.RecentPair("",RendererFG.TwoReason.Fixed).Text.Contains("Follow game"),"mod advice requires matching live process and 4x mode");
        Check(delayed.RecentPair().Text.Contains("60 real FPS at 4×")&&!weighted.RecentPair().Text.Contains("base cap")&&
            !first.RecentPair().Text.Contains("base cap")&&!two.RecentPair().Text.Contains("base cap")&&
            delayed.RecentPair(new string('x',260)).Text==delayed.RecentPair().Text,"tray base advice needs both slow intervals and full generation");
        Check(reason().Contains("fixed at 2×")&&reason().Contains("120 FPS")&&reason().Contains("Lichii")&&
            !reason().Contains("Longshot")&&two.WithOverride(mod,72,birth,when)==two.Trend&&
            two.WithOverride(mod,71,birth+1,when)==two.Trend&&half.WithOverride(mod,71,birth,when)==half.Trend&&
            changed.WithOverride(mod,71,birth,when)==changed.Trend,"only matching 4x request and confirmed 2x");
        mod.heartbeat=beat-5;Check(reason()==two.Trend,"status outside latest interval");mod.heartbeat=beat-1;
        mod.appliedRevision=4;Check(reason()==two.Trend,"pending status");mod.appliedRevision=3;
        mod.actualFramesPresented=4;Check(reason()==two.Trend,"conflicting mod");mod.actualFramesPresented=2;
        mod.dlssFpsMilli=65000;Check(reason()==two.Trend,"two on last present but measured rate near base");
        mod.realFpsMilli=30000;mod.dlssFpsMilli=60000;Check(reason()==two.Trend,"two at unrelated base rate");
        mod.realFpsMilli=60000;mod.dlssFpsMilli=119700;Check(reason().Contains("fixed at 2×"),"near two with matched base");
        mod.followGame=true;Check(reason()==two.Trend,"follow game selected");
        mod.safeMaximumMultiplier=2;mod.ampereOutputReuseLatches=1;
        Check(trayReason(71).Contains("repeated frames")&&!trayReason(71).Contains("Follow game")&&
            !trayReason(72).Contains("repeated frames"),"confirmed safety limit reaches tray without fixed override advice");
        Console.WriteLine("PASS tray distinguishes fixed 2x, repeated-frame limit and sustained base cap from uncorroborated readings");
        Check(reason().Contains("repeated frames")&&!reason().Contains("Follow game"),"honor reuse limit");
        Console.WriteLine("PASS Lichii corroborates fixed 2x or repeated-frame limit only with same-process recent matching counters");
        var context=new LichiiTimeline();
        var recent=new RendererMonitor.Reading{Session="private",DisplayNote=slowNote,
            Pair=two.RecentPair(slowNote,RendererFG.TwoReason.Fixed),Intervals=two.RecentWindows()};
        context.Observe(recent,readAt);
        Check(context.Recap.Contains("1920×1080 at 60 Hz")&&context.Recap.Contains("Follow game")&&
            !context.Recap.Contains("private")&&context.Recap.Contains("120 FPS average"),"display at check and fixed override");
        recent.DisplayNote=RendererMonitor.DisplayNote(new DisplayTarget("other","private",2560,1440,239),true);
        context.Observe(recent,readAt.AddSeconds(1));
        Check(!context.Recap.Contains("1440"),"duplicate reading cannot reassign the measurement to another screen");
        var nextPair=pairAt(limitedLine,66);
        recent.Intervals=nextPair.RecentWindows();
        recent.Pair=nextPair.RecentPair("",RendererFG.TwoReason.Reuse);
        context.Observe(recent,readAt.AddSeconds(3));
        Check(context.Recap.Contains("2560×1440 at 239 Hz")&&!context.Recap.Contains("Use a 240")&&
            !context.Recap.Contains("Follow game")&&context.Recap.Contains("repeated frames"),"later display and renderer limit replace both hints");
        recent.Intervals=pairAt(limitedLine,69).RecentWindows();recent.DisplayNote="";
        context.Observe(recent,readAt.AddSeconds(6));
        Check(!context.Recap.Contains("repeated frames")&&!context.Recap.Contains("Display at check"),"no older diagnostic evidence carried forward");
        recent.Pair=pause.BaseReading(76);recent.Intervals=null;recent.DisplayNote=slowNote;
        context.Observe(recent,readAt.AddSeconds(12));
        Check(context.Recap.Contains("0 generated frames")&&context.Recap.Contains("60 Hz"),"pause has its own screen check");
        context.Clear();Check(context.Recap==null,"clear display context");
        Console.WriteLine("PASS after-play display snapshot, distinct fixed and repeated-frame limits, stale rejection and clearing");
        var pacing=new RendererMonitor.Reading{Session="paced",DisplayNote=otherNote,
            Pair=delayed.RecentPair(elapsed:67),Intervals=delayed.RecentWindows()};
        context.Observe(pacing,readAt);
        Check(context.Recap.Contains("5.2 ms per frame")&&context.Recap.Contains("Waits can overlap")&&
            context.Recap.Contains("200 FPS average")&&context.Recap.Contains("239 Hz")&&!context.Recap.Contains("private"),
            "corroborated pacing is separate from generation and display");
        pacing.Intervals=pairAt(slowLab,69).RecentWindows();
        context.Observe(pacing,readAt.AddSeconds(3));
        Check(!context.Recap.Contains("per frame")&&delayed.RecentPair(elapsed:75).Timing=="","stale timings expire independently");
        context.Clear();
        Console.WriteLine("PASS after-play 300-present pacing attribution, separate renderer and screen rates, expiry");
        string root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"fd-log-"+Guid.NewGuid().ToString("N"))).FullName;
        try{
            var now=DateTime.UtcNow;
            var start=now.AddSeconds(-62);
            string folder=Directory.CreateDirectory(Path.Combine(root,"log")).FullName;
            string path=Path.Combine(folder,"eden_log.txt"),second=Path.Combine(folder,"eden_log_2.txt");
            string four=Path.Combine(root,"portable"),portableExe=Path.Combine(four,"lichii.exe"),stock=Path.Combine(root,"lichii.exe");
            string head="[   0.100000] Frontend <Info> qt_common.cpp:245:Startup: Lichii Version: TEST\n"+new string('z',280000)+"\n";
            Check(LichiiLog.Load(folder,true)==null,"no portable log");
            File.WriteAllText(path,head+zero+"\n");File.SetLastWriteTimeUtc(path,now.AddSeconds(-1));
            var noExtra=LichiiLog.Load(folder,true);
            Check(!noExtra.Matches(portableExe,four,start,now)&&noExtra.Matches(portableExe,four,start,now,true)&&
                !noExtra.Matches(stock,four,start,now,true)&&!noExtra.Matches(portableExe,four,start,now.AddSeconds(9),true),
                "base-only info requires current portable identity and explicit diagnostic mode");
            File.WriteAllText(path,head+lab+"\n");File.SetLastWriteTimeUtc(path,now.AddSeconds(-1));
            var snap=LichiiLog.Load(folder,true);
            Check(snap.Matches(portableExe,four,start,now)&&!snap.Matches(stock,four,start,now)&&
                !snap.Matches(portableExe,four,start,now.AddSeconds(10))&&!snap.Matches(portableExe,four,now,now),"session identity and recency");
            var progress=new LichiiLog.Progress();
            DateTime stale=now.AddSeconds(-20);
            File.SetLastWriteTimeUtc(path,stale);
            Func<int,int,bool> advancing=(pid,sec)=>LichiiLog.Load(folder,true).Matches(
                portableExe,four,start,now.AddSeconds(sec),true,progress,pid);
            Check(!advancing(10,0),"old timestamp alone never live");
            File.AppendAllText(path,"other text\n");File.SetLastWriteTimeUtc(path,stale);
            Check(!advancing(10,1),"unrelated append is not a new measurement");
            File.AppendAllText(path,at(lab,63)+"\n");File.SetLastWriteTimeUtc(path,stale);
            Check(advancing(10,3)&&advancing(10,3)&&!advancing(10,11),"overlapping samples advance and expire with stale write time");
            Check(!advancing(11,3),"a new process cannot inherit progress");
            File.Move(path,path+".retired");
            File.WriteAllText(path,head+lab+"\n"+at(lab,63)+"\n"+at(lab,66)+"\n");File.SetLastWriteTimeUtc(path,stale);
            Check(!advancing(11,6),"a new file cannot inherit progress");
            File.AppendAllText(path,at(lab,72)+"\n");File.SetLastWriteTimeUtc(path,stale);
            Check(!advancing(11,12),"a missing measurement cannot establish continuity");
            File.WriteAllText(path,head+lab+"\n");File.SetLastWriteTimeUtc(path,now.AddSeconds(-1));
            Console.WriteLine("PASS Lichii delayed file timestamps, actual interval progress, stale ages, changed process and rotation");
            File.AppendAllText(path,stop);
            Check(!LichiiLog.Load(folder,true).Matches(portableExe,four,start,DateTime.UtcNow),"partial final line never current");
            File.AppendAllText(path,"\n"+lab);
            Check(!LichiiLog.Load(folder,true).Evidence.Positive,"partial interval ignored after shutdown");
            File.WriteAllText(second,head+flow+"\n");File.SetLastWriteTimeUtc(path,now.AddMinutes(-1));File.SetLastWriteTimeUtc(second,now.AddSeconds(-1));
            var normal=LichiiLog.Load(folder,false);
            Check(normal.Matches(stock,four,start,now)&&!normal.Matches(portableExe,four,start,now),"rotated log matches stock only");
            foreach(string edition in new[]{four+".UpDaTe",four+".recovery",Path.Combine(four,"nested"),Path.Combine(root,"LICHII~1.UPD")}){
                Directory.CreateDirectory(edition);
                string candidate=Path.Combine(edition,"lichii.exe");
                Check(!normal.Matches(candidate,four,start,now)&&!snap.Matches(candidate,four,start,now),
                    "update, backup and short names have no live log attribution");
            }
            var sibling=Directory.CreateDirectory(four+".updates").FullName;
            Check(normal.Matches(Path.Combine(sibling,"lichii.exe"),four,start,now),"separate sibling with similar name");
            Console.WriteLine("PASS active Lichii reports exclude the staging and recovery trees even without a portable user directory");
            Directory.CreateDirectory(Path.Combine(root,"user"));
            Check(!normal.Matches(stock,four,start,now),"arbitrary portable emulator excluded");
            File.SetLastWriteTimeUtc(path,File.GetLastWriteTimeUtc(second));
            Check(!LichiiLog.Load(folder,false).Matches(Path.Combine(folder,"lichii.exe"),four,start,now),"ambiguous log pair");
        }finally{Directory.Delete(root,true);}
        Console.WriteLine("PASS Lichii bounded log snapshots, edition identity, rotation, partial lines, ambiguous logs and age");
    }
    static void StreamRefuse(Action run){
        try{run();}catch(IOException){return;}
        throw new Exception("Uncertain Lichii setup was allowed");
    }
    [System.Runtime.InteropServices.DllImport("kernel32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode,SetLastError=true)]
    static extern bool CreateHardLink(string target,string existing,IntPtr reserved);
    static void CurrentLibraryFixtures(string root,Hardware ampere,Hardware ada,Dictionary<string,string> hashes){
        string pack=root+".fdpack",program="lichii.exe",switches="nx2_switches.txt",prefs="RTX40MFG-UI.ini";
        var digests=new Dictionary<string,string>();
        using(var output=File.Create(pack))
        using(var archive=new ZipArchive(output,ZipArchiveMode.Create)){
            foreach(var entry in new[]{program,switches}){
                byte[] data=System.Text.Encoding.UTF8.GetBytes("new build "+entry);
                using(var input=new MemoryStream(data))digests[entry]=RuntimeSet.Sum(input);
                using(var dest=archive.CreateEntry(entry).Open())dest.Write(data,0,data.Length);
            }
        }
        var current=new RendererFG.CurrentFour(root,pack,"Build fixture",RuntimeSet.Hash(pack),digests[program],digests[switches],hashes);
        string exe=Path.Combine(current.Edition,program),marker=Path.Combine(root,"FrameDeck.library");
        int starts=0;
        Action idle=()=>{},busy=()=>{throw new IOException("busy");},ready=()=>starts++;
        string candidate=Environment.GetEnvironmentVariable("FRAMEDECK_TEST_LICHII_PACK");
        if(!String.IsNullOrEmpty(candidate)){
            var real=RendererFG.BundledLibrary().Fixture(root,candidate,hashes);
            int requests=0;
            Action handoff=()=>requests++;
            Check(real.Selected()&&real.Audit(idle).Contains("archive verified"),"reviewed pack recognized by production hashes");
            Check(real.Prepare(true,idle,handoff)==14&&requests==1,"real archive, fixture support files and no process");
            Check(real.Prepare(true,idle,handoff)==0&&requests==2&&real.Audit(idle).Contains("application files verified"),
                "production package repeat and file verification");
            Check(real.Info(ampere,false,null).EnvironmentVariables["LICHII_FRAMEDECK_STOCK_PROFILE"]=="1","reviewed default uses normal library");
            real.Select(false,idle);
            Check(!real.Selected(),"production opt out");
            real.Select(true,idle);
            Check(real.Selected(),"production return");
            Console.WriteLine("PASS current Lichii production pack, synthetic dependencies, no launch, repeat, profile choice and return");
        }
        var preferred=new RendererFG.CurrentFour(root,pack,"Build fixture",RuntimeSet.Hash(pack),digests[program],digests[switches],hashes,true);
        Check(preferred.Selected()&&!File.Exists(marker),"private current build defaults to the existing library without writing");
        string blocked=preferred.Edition;
        Directory.CreateDirectory(Path.GetDirectoryName(blocked));
        File.WriteAllText(blocked,"foreign");
        StreamRefuse(()=>preferred.Selected());
        Check(File.ReadAllText(blocked)=="foreign","edition obstruction cannot silently change libraries");
        File.Delete(blocked);
        preferred.Select(false,idle);preferred.Select(false,idle);
        Check(!preferred.Selected()&&File.Exists(marker),"portable opt-out persists");
        var upgrade=new RendererFG.CurrentFour(root,pack,"Next build",RuntimeSet.Hash(pack),new string('F',64),digests[switches],hashes,true);
        Check(!upgrade.Selected()&&upgrade.Edition!=preferred.Edition,"a future edition respects the separate profile");
        preferred.Select(true,idle);preferred.Select(true,idle);
        Check(preferred.Selected()&&!File.Exists(marker),"restore automatic current library");
        Check(!current.Selected()&&current.Available,"current library opt-in");
        StreamRefuse(()=>current.Select(true,busy));
        Check(!File.Exists(marker),"busy selection leaves profile alone");
        current.Select(true,idle);current.Select(true,idle);
        Check(current.Selected()&&File.Exists(marker),"current choice saved");
        Check(current.Audit(idle).Contains("archive verified"),"first use package preflight");
        StreamRefuse(()=>current.Prepare(false,idle,ready));
        Check(!Directory.Exists(current.Edition)&&starts==0,"dry audit never stages or launches");
        var menu=current.Info(ampere,true,null);
        Check(menu.Arguments=="-qlaunch"&&menu.FileName==exe&&menu.WorkingDirectory==current.Edition&&
            menu.EnvironmentVariables["EDEN_APPDATA_ROAMING"]==null&&menu.EnvironmentVariables["LICHII_FRAMEDECK_STOCK_PROFILE"]=="1"&&
            menu.EnvironmentVariables["FRAMEDECK_VK_TARGET"]==exe&&menu.EnvironmentVariables["LICHII_PORTABLE_4X"]=="1"&&
            menu.EnvironmentVariables["EDEN_STREAMLINE_DIR"]==Path.Combine(current.Edition,@"user\streamline"),"current child reads installed profile with private libraries");
        StreamRefuse(()=>current.Info(ada,false,null));
        var original=File.ReadAllBytes(pack);
        File.AppendAllText(pack,"drift");
        StreamRefuse(()=>current.Audit(idle));
        StreamRefuse(()=>current.Prepare(true,idle,ready));
        Check(starts==0&&!File.Exists(exe),"altered archive refused");
        File.WriteAllBytes(pack,original);
        int steps=0;
        StreamRefuse(()=>current.Prepare(true,()=>{if(++steps==6)busy();},ready));
        Check(starts==0,"interrupted staging cannot start");
        string win=Path.Combine(root,"winmm.dll");
        string restored=Path.Combine(current.Edition,"winmm.dll");
        File.Delete(restored);
        File.Delete(win);
        Check(!File.Exists(win)&&!File.Exists(restored),"recovery is the only winmm donor");
        int added=current.Prepare(true,idle,ready);
        Check(added>0&&starts==1&&RuntimeSet.Hash(exe)==digests[program]&&
            RuntimeSet.Hash(Path.Combine(current.Edition,"winmm.dll"))==hashes["winmm.dll"]&&
            !File.Exists(Path.Combine(current.Edition,"nxformat.dll"))&&
            !Directory.Exists(Path.Combine(current.Edition,@"user\config")),"independent current layout and backup donor");
        File.Copy(Path.Combine(root+".recovery","winmm.dll"),win);
        string profile=Path.Combine(current.Edition,prefs);
        Check(File.ReadAllText(profile)=="custom keys","initial local mod preferences");
        File.WriteAllText(profile,"custom current keys");
        File.Delete(pack);
        Check(current.Audit(idle).Contains("application files verified"),"read-only after staging");
        var log=Path.Combine(Directory.CreateDirectory(Path.Combine(current.Edition,@"user\log")).FullName,"eden_log.txt");
        var donor=Path.Combine(root,"linked-fixture.txt");
        File.WriteAllText(donor,"do not touch");
        Check(CreateHardLink(log,donor,IntPtr.Zero),"isolated writable log hardlink");
        StreamRefuse(()=>current.Prepare(true,idle,ready));
        File.Delete(log);
        Check(File.ReadAllText(donor)=="do not touch"&&starts==1,"linked logs never opened for writing");
        File.Delete(donor);
        Check(current.Available&&current.Prepare(false,idle,ready)==0&&starts==1&&current.Prepare(true,idle,ready)==0&&starts==2,
            "verified rerun needs no archive and audit does not start");
        string extra=Path.Combine(current.Edition,"unexpected.dll");
        File.WriteAllText(extra,"foreign");
        StreamRefuse(()=>current.Prepare(true,idle,ready));
        File.Delete(extra);
        File.WriteAllText(exe,"replacement");
        StreamRefuse(()=>current.Prepare(true,idle,ready));
        Check(starts==2&&File.ReadAllText(exe)=="replacement"&&File.ReadAllText(profile)=="custom current keys"&&
            File.ReadAllText(Path.Combine(root,prefs))=="custom keys"&&RuntimeSet.Hash(Path.Combine(root,program))==hashes[program],
            "unreviewed replacement refused and choices preserved");
        File.Delete(exe);
        Check(current.Available,"missing application still keeps its edition");
        StreamRefuse(()=>current.Prepare(true,idle,ready));
        StreamRefuse(()=>current.Select(false,busy));
        Check(current.Selected(),"busy switch preserved");
        current.Select(false,idle);current.Select(false,idle);
        StreamRefuse(()=>current.Prepare(true,idle,ready));
        Check(!File.Exists(marker)&&!current.Selected()&&File.Exists(profile),"return to separate profile without deletion");
        File.WriteAllText(marker,"unknown");
        StreamRefuse(()=>current.Select(false,idle));
        Check(File.ReadAllText(marker)=="unknown","foreign marker retained");
        File.Delete(marker);
        Console.WriteLine("PASS Lichii current library opt-in, isolated renderer, recovery donor, restart, interruption, drift and rollback");
    }
    static void PortableFourFixtures(Hardware ampere,Hardware ada){
        string top=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"fd-portable-"+Guid.NewGuid().ToString("N"))).FullName;
        try{
            string root=Path.Combine(top,"Lichii4x"),cache=root+".recovery";
            var hashes=RendererFG.FourFiles();
            Check(hashes.Count==14&&hashes.Values.All(v=>v.Length==64),"portable manifest");
            Check(hashes[@"user\streamline\nvngx_dlssg.dll"]=="8D59D49B36410DD6B62FEF2503A5871D347415BD85D943FA0848563A95DD50C7",
                "tested portable runtime remains independent of game SDK updates");
            foreach(string dir in new[]{root,cache}){
                foreach(string sub in new[]{@"user\config",@"user\streamline","pacing"})Directory.CreateDirectory(Path.Combine(dir,sub));
                foreach(string file in hashes.Keys)File.WriteAllText(Path.Combine(dir,file),"fixture "+file);
            }
            foreach(string file in hashes.Keys.ToArray())hashes[file]=RuntimeSet.Hash(Path.Combine(root,file));
            var files=new RendererFG.FourReleases(hashes);
            var ini=Path.Combine(root,@"user\config\qt-config.ini");
            File.WriteAllText(ini,"private choices");
            File.WriteAllText(Path.Combine(root,"RTX40MFG-UI.ini"),"custom keys");
            CurrentLibraryFixtures(root,ampere,ada,hashes);
            var app=RendererFG.FourInfo(root,ampere);
            var env=app.EnvironmentVariables;
            Check(!app.UseShellExecute&&app.WorkingDirectory==root&&app.Arguments==""&&env["FRAMEDECK_VK_TARGET"]==Path.Combine(root,"lichii.exe")
                &&env["EDEN_STREAMLINE_DIR"]==Path.Combine(root,@"user\streamline")&&env["LICHII_PORTABLE_4X"]=="1"
                &&env["VK_ADD_IMPLICIT_LAYER_PATH"]==Path.Combine(root,"pacing"),"portable child targets only the tested app");
            StreamRefuse(()=>RendererFG.FourInfo(root,ada));
            StreamRefuse(()=>RendererFG.FourInfo(root+";extra",ampere));
            var child=new System.Collections.Specialized.StringDictionary();
            var experiments=new[]{"","_PRESENT_WAIT","_COPY","_VSYNC","_WAIT","_REFLEX","_REFLEX_SLEEP",
                "_PRESENT_ID","_IMAGES","_BLOCK","_INSET","_PRESENT_QUEUE"};
            foreach(string suffix in experiments)child["lichii_dlss_fg"+suffix]="0";
            child["LICHII_DLSS_FG_CUSTOM"]="keep";child["FRAMEDECK_VK_LOG"]="old";
            RendererFG.PacingEnvironment(child,app.FileName,"pacing","stream");
            Check(experiments.All(suffix=>!child.ContainsKey("LICHII_DLSS_FG"+suffix))&&
                child["LICHII_DLSS_FG_CUSTOM"]=="keep"&&!child.ContainsKey("FRAMEDECK_VK_LOG")&&
                child["LICHII_PORTABLE_4X"]=="1"&&child["EDEN_STREAMLINE_DIR"]=="stream","fresh portable pacing");
            child.Clear();child["LICHII_DLSS_FG"]="0";
            RendererFG.PacingEnvironment(child,"longshot-game.exe","layers");
            Check(child["LICHII_DLSS_FG"]=="0"&&child["FRAMEDECK_VK_TARGET"]=="longshot-game.exe"&&
                child["FRAMEDECK_VK_TEST"]=="1"&&child["VK_ADD_IMPLICIT_LAYER_PATH"]=="layers"&&
                !child.ContainsKey("LICHII_PORTABLE_4X")&&!child.ContainsKey("EDEN_STREAMLINE_DIR"),"Longshot targets only its renderer");
            foreach(string conflict in new[]{"FRAMEDECK_VK_DISABLE","VK_ADD_IMPLICIT_LAYER_PATH","VK_IMPLICIT_LAYER_PATH",
                "VK_INSTANCE_LAYERS","VK_LAYER_PATH","EDEN_STREAMLINE_DIR"}){
                child.Clear();child[conflict]="user";child["LICHII_DLSS_FG"]="0";
                StreamRefuse(()=>RendererFG.PacingEnvironment(child,app.FileName,"pacing","stream"));
                if(conflict=="FRAMEDECK_VK_DISABLE")StreamRefuse(()=>RendererFG.PacingEnvironment(child,"longshot-game.exe","layers"));
                Check(child.Count==2&&child[conflict]=="user"&&child["LICHII_DLSS_FG"]=="0","conflicts preserve the entire environment");
            }
            Console.WriteLine("PASS scoped Lichii experiment reset, custom environment conflicts and Longshot renderer isolation");
            const string disable="VK_LOADER_LAYERS_DISABLE";
            foreach(string filter in new[]{"*","~all~","~implicit~","VK_LAYER_FRAMEDECK_longshot","VK_LAYER_FRAME*","*longshot","*deck_*"}){
                child.Clear();child[disable]="private,"+filter;
                var why=RendererFG.PacingConflict(child,true);
                Check(why!=null&&why.Contains(disable)&&!why.Contains("private")&&RendererFG.PacingConflict(child,false)==null,
                    "Lichii pacing filter is private and scoped");
                StreamRefuse(()=>RendererFG.PacingEnvironment(child,app.FileName,"pacing","stream"));
                Check(child.Count==1&&child[disable]=="private,"+filter,"pacing filters preserved");
                foreach(string key in new[]{"VK_LOADER_LAYERS_ALLOW","VK_LOADER_LAYERS_ENABLE"}){
                    child[key]="VK_LAYER_other,*longshot";
                    Check(RendererFG.PacingConflict(child,true)==null,"explicit pacing exception");
                    child.Remove(key);
                }
            }
            child.Clear();child[disable]="~explicit~,VK_LAYER_OTHER*,*debug";
            Check(RendererFG.PacingConflict(child,true)==null,"unrelated filters remain valid");
            Console.WriteLine("PASS Lichii Vulkan pacing disable, whitelist exceptions and no override mutation");
            Check(RendererFG.FourCommand(new[]{RendererFG.FourLaunch,"--arbitrary"})==2,"reject extra arguments");
            var menu=RendererFG.FourInfo(root,ampere,true);
            Check(menu.Arguments=="-qlaunch"&&app.Arguments==""&&!menu.UseShellExecute&&menu.FileName==app.FileName&&
                menu.WorkingDirectory==root&&menu.EnvironmentVariables["LICHII_PORTABLE_4X"]=="1"&&
                menu.EnvironmentVariables["VK_ADD_IMPLICIT_LAYER_PATH"]==env["VK_ADD_IMPLICIT_LAYER_PATH"]&&
                menu.EnvironmentVariables["EDEN_STREAMLINE_DIR"]==env["EDEN_STREAMLINE_DIR"]&&
                menu.EnvironmentVariables["FRAMEDECK_VK_TARGET"]==app.FileName,"portable Home Menu uses exact launch profile");
            StreamRefuse(()=>RendererFG.FourInfo(root,ada,true));
            Check(RendererFG.FourCommand(new[]{RendererFG.FourMenu,"-f"})==2&&
                RendererFG.FourCommand(new[]{RendererFG.FourMenu+"-extra"})==2&&
                !LaunchPadApps.Allowed(LaunchPadApps.PortableMenu,app.FileName,"-qlaunch"),
                "portable menu rejects extra arguments and generic shortcuts");
            Console.WriteLine("PASS portable Home Menu fixed argument, pinned target, per-process pacing and rejection of generic shortcuts");
            foreach(string ext in new[]{".XCI",".nsp",".nro"}){
                string game=Path.Combine(top,"Test & 遊ぶ (1)"+ext);
                File.WriteAllText(game,"fixture only");
                var direct=RendererFG.FourInfo(root,ampere,false,game);
                Check(RendererFG.FourArguments(new[]{RendererFG.FourLaunch,game})&&
                    direct.Arguments=="\""+game+"\""&&!direct.UseShellExecute&&direct.FileName==app.FileName&&
                    direct.EnvironmentVariables["LICHII_PORTABLE_4X"]=="1"&&direct.WorkingDirectory==root&&
                    direct.EnvironmentVariables["VK_ADD_IMPLICIT_LAYER_PATH"]==env["VK_ADD_IMPLICIT_LAYER_PATH"],"one quoted game argument");
                StreamRefuse(()=>RendererFG.FourInfo(root,ampere,true,game));
                using(var locked=RendererFG.LockFourGame(game)){
                    StreamRefuse(()=>File.OpenWrite(game).Dispose());
                    StreamRefuse(()=>File.Delete(game));
                }
                File.WriteAllText(game,"");
                StreamRefuse(()=>RendererFG.LockFourGame(game).Dispose());
                File.Delete(game);
                StreamRefuse(()=>RendererFG.LockFourGame(game).Dispose());
                Check(!RendererFG.FourArguments(new[]{RendererFG.FourLaunch,game,game})&&
                      !RendererFG.FourArguments(new[]{RendererFG.FourMenu,game})&&
                      !RendererFG.FourArguments(new[]{RendererFG.FourCheck,game}),"home and audit never accept paths");
            }
            foreach(string arg in new[]{"--program","relative.xci",@"C:\..\game.nsp",@"C:\x.exe",@"C:\NUL.nro",
                @"C:\users\com1\game.nro",@"\\host\share\file.nsp",@"C:\a.nsp:stream.nsp",@"C:\a.nsp"" -c ""cfg.nsp",
                @"C:\foo.xci.lnk",@"C:\foo.nsp ","C:\\line\nbreak.nro",@"C:\folder\.\foo.xci"}){
                Check(!RendererFG.FourArguments(new[]{RendererFG.FourLaunch,arg})&&
                    !RendererFG.FourArguments(new[]{RendererFG.FourSend,arg}),"unsupported game target");
                StreamRefuse(()=>RendererFG.FourInfo(root,ampere,false,arg));
            }
            Console.WriteLine("PASS Lichii file launches preserve portable environment, one quoted title, locked metadata and rejection of switches or unsafe paths");
            string desk=Directory.CreateDirectory(Path.Combine(top,"desktop")).FullName;
            string stub=Path.Combine(top,"FrameDeck.exe"),demo=Path.Combine(top,"Test & demo.nro");
            File.WriteAllText(stub,"inert fixture");File.WriteAllText(demo,"homebrew fixture");
            Action stable=delegate{};
            string link=RendererFG.SaveFourShortcut(desk,stub,demo,stable);
            Check(File.Exists(link)&&Path.GetDirectoryName(link)==desk&&Path.GetExtension(link)==".lnk","local shortcut in isolated folder");
            var shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            object actual=null;
            try{
                actual=shell.GetType().InvokeMember("CreateShortcut",System.Reflection.BindingFlags.InvokeMethod,null,shell,new object[]{link});
                Func<string,string> get=name=>(string)actual.GetType().InvokeMember(name,System.Reflection.BindingFlags.GetProperty,null,actual,null);
                Check(String.Equals(get("TargetPath"),stub,StringComparison.OrdinalIgnoreCase)&&
                    String.Equals(get("WorkingDirectory"),top,StringComparison.OrdinalIgnoreCase)&&get("Arguments")=="--lichii-4x \""+demo+"\"","independent Windows shell readback");
            }finally{
                if(actual!=null)System.Runtime.InteropServices.Marshal.ReleaseComObject(actual);
                System.Runtime.InteropServices.Marshal.ReleaseComObject(shell);
            }
            string digest=RuntimeSet.Hash(link);
            StreamRefuse(()=>RendererFG.SaveFourShortcut(desk,stub,demo,stable));
            StreamRefuse(()=>RendererFG.SaveFourShortcut(desk,app.FileName,demo,stable));
            StreamRefuse(()=>RendererFG.SaveFourShortcut(desk,stub,"--arbitrary",stable));
            Check(RuntimeSet.Hash(link)==digest&&Directory.GetFiles(desk).Length==1,"existing shortcut stays byte-identical");
            File.Delete(link);
            int late=0;
            StreamRefuse(()=>RendererFG.SaveFourShortcut(desk,stub,demo,delegate{
                if(++late==2){
                    File.WriteAllText(link,"manual");
                }
            }));
            Check(File.ReadAllText(link)=="manual"&&Directory.GetFiles(desk).Length==1,"manual shortcut wins at final publish");
            File.Delete(link);late=0;
            StreamRefuse(()=>RendererFG.SaveFourShortcut(desk,stub,demo,delegate{
                if(++late==2)throw new IOException("cancel");
            }));
            Check(Directory.GetFiles(desk).Length==0,"canceled link leaves no partial file");
            Console.WriteLine("PASS in-memory game shortcut, independent Windows link readback, exact target and arguments, collision and cancellation");
            string send=RendererFG.SaveFourSendTo(desk,stub,stable);
            var guidance=new List<string>();
            Check(RendererFG.FourCommand(new[]{RendererFG.FourSend,demo,demo},guidance.Add)==2&&
                RendererFG.FourCommand(new[]{RendererFG.FourSend,stub},guidance.Add)==2&&
                RendererFG.FourCommand(new[]{RendererFG.FourLaunch,stub},guidance.Add)==2&&
                guidance.Count==2&&guidance.All(t=>t.Contains("one local")&&!t.Contains(top)),"only Send to gets selection guidance");
            Check(send==Path.Combine(desk,"Lichii 4x.lnk")&&File.Exists(send),"Send to shortcut in isolated folder");
            shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            actual=null;
            try{
                actual=shell.GetType().InvokeMember("CreateShortcut",System.Reflection.BindingFlags.InvokeMethod,null,shell,new object[]{send});
                Func<string,string> get=name=>(string)actual.GetType().InvokeMember(name,System.Reflection.BindingFlags.GetProperty,null,actual,null);
                string action=get("Arguments");
                Check(String.Equals(get("TargetPath"),stub,StringComparison.OrdinalIgnoreCase)&&
                    String.Equals(get("WorkingDirectory"),top,StringComparison.OrdinalIgnoreCase)&&action=="--lichii-4x-send"&&
                    RendererFG.FourArguments(new[]{action,demo})&&RendererFG.FourCommand(new[]{action})==2&&
                    RendererFG.FourCommand(new[]{action,demo,demo})==2&&RendererFG.FourCommand(new[]{action,"--health"})==2,
                    "Send to accepts only one explicit game and has no saved title or fallback launch");
            }finally{
                if(actual!=null)System.Runtime.InteropServices.Marshal.ReleaseComObject(actual);
                System.Runtime.InteropServices.Marshal.ReleaseComObject(shell);
            }
            digest=RuntimeSet.Hash(send);
            StreamRefuse(()=>RendererFG.SaveFourSendTo(desk,stub,stable));
            Check(RuntimeSet.Hash(send)==digest,"Send to creation keeps existing file");
            File.Delete(send);late=0;
            StreamRefuse(()=>RendererFG.SaveFourSendTo(desk,stub,delegate{if(++late==2)File.WriteAllText(send,"manual");}));
            Check(File.ReadAllText(send)=="manual"&&Directory.GetFiles(desk).Length==1,"preserve competing Send to entry");
            Console.WriteLine("PASS Explorer Send to link, isolated shell readback, one file only, no game path, collision and late manual shortcut");
            string libraryDesk=Directory.CreateDirectory(Path.Combine(top,"library-links")).FullName;
            string originalLink=Path.Combine(libraryDesk,"Lichii 4x.lnk");
            File.WriteAllText(originalLink,"prior shortcut");
            string viaDeck=RendererFG.SaveFourLibraryShortcut(libraryDesk,stub,stable);
            shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            actual=null;
            try{
                actual=shell.GetType().InvokeMember("CreateShortcut",System.Reflection.BindingFlags.InvokeMethod,null,shell,new object[]{viaDeck});
                Func<string,string> get=name=>(string)actual.GetType().InvokeMember(name,System.Reflection.BindingFlags.GetProperty,null,actual,null);
                Check(Path.GetFileName(viaDeck)=="Lichii 4x - FrameDeck.lnk"&&
                    String.Equals(get("TargetPath"),stub,StringComparison.OrdinalIgnoreCase)&&
                    String.Equals(get("WorkingDirectory"),top,StringComparison.OrdinalIgnoreCase)&&
                    get("Arguments")=="--lichii-4x"&&RendererFG.FourArguments(new[]{get("Arguments")}),
                    "stable library shortcut binds only the FrameDeck entry point");
            }finally{
                if(actual!=null)System.Runtime.InteropServices.Marshal.ReleaseComObject(actual);
                System.Runtime.InteropServices.Marshal.ReleaseComObject(shell);
            }
            digest=RuntimeSet.Hash(viaDeck);
            StreamRefuse(()=>RendererFG.SaveFourLibraryShortcut(libraryDesk,stub,stable));
            Check(RuntimeSet.Hash(viaDeck)==digest&&File.ReadAllText(originalLink)=="prior shortcut"&&
                Directory.GetFiles(libraryDesk).Length==2,"no second library shortcut and original link untouched");
            File.Delete(viaDeck);late=0;
            StreamRefuse(()=>RendererFG.SaveFourLibraryShortcut(libraryDesk,stub,delegate{
                if(++late==2)File.WriteAllText(viaDeck,"manual");
            }));
            Check(File.ReadAllText(viaDeck)=="manual","keep manual shortcut that arrived late");
            Console.WriteLine("PASS stable Lichii library link, isolated shell readback, no game or version pin, preservation and collision");
            foreach(string managed in new[]{RendererFG.FourRoot,RendererFG.FourRoot.ToUpperInvariant()+".RECOVERY",
                RendererFG.FourRoot+".update",Path.Combine(RendererFG.FourRoot+".UPDATE","nested"),
                Path.Combine(RuntimeSet.Home,"LICHII~1.UPD"),Path.Combine(RuntimeSet.Home,"LICHII~1.REC")}){
                var target=Path.Combine(managed,"lichii.exe");
                Check(!LaunchPadApps.Allowed("Lichii",target,"")&&
                    !LaunchPadApps.Allowed("Switch Home Menu",target,"-f -qlaunch")&&
                    LaunchPadApps.Choose("Lichii",new[]{target,@"C:\Games\lichii.exe"},p=>true)==@"C:\Games\lichii.exe",
                    "stock links cannot open portable or recovered components");
                var stale=new KeyValuePair<string,string>("Lichii",target);
                Check(!LaunchPadApps.Matches(stale,new Dictionary<string,string>{{stale.Key,target}})&&
                    LaunchPadApps.ResolveKnown("Lichii",new[]{"link"},linkName=>target,
                        path=>{throw new Exception("managed target probed");},true)==null,"blocked before availability or dispatch");
            }
            Check(!LaunchPadApps.Allowed("Eden",Path.Combine(RendererFG.FourRoot+".update","eden.exe"),"")&&
                LaunchPadApps.Allowed("Lichii",Path.Combine(RendererFG.FourRoot+".updater","lichii.exe"),""),"reserve only the designated folders");
            foreach(string alias in new[]{Path.Combine(RuntimeSet.Home,@"LICHII~1.UPD\eden.exe"),
                Path.Combine(Path.GetDirectoryName(RuntimeSet.Home),@"FRAMED~1\Lichii4x.update\legacy\eden.exe")})
                Check(LaunchPadApps.ResolveKnown("Eden",new[]{"link"},name=>alias,
                    path=>{throw new Exception("managed alias probed");},true)==null,"ambiguous update aliases cannot route another launcher");
            Check(LaunchPadApps.Allowed("Eden",Path.Combine(RuntimeSet.Home,@"elsewhere\EDEN~1\eden.exe"),""),
                "unrelated short name outside managed folders");
            Console.WriteLine("PASS ordinary launch routes reject portable, staged and recovery targets at selection and dispatch");
            string dll=Path.Combine(root,"winmm.dll"),exe=app.FileName;
            int calls=0;
            Action ok=delegate{},launch=delegate{calls++;StreamRefuse(()=>File.OpenWrite(dll).Dispose());};
            File.Delete(dll);
            StreamRefuse(()=>RendererFG.WithFour(root,files,false,ok,launch));
            File.WriteAllText(exe,"stock upgrade");
            StreamRefuse(()=>RendererFG.WithFour(root,files,true,ok,launch));
            Check(!File.Exists(dll)&&File.ReadAllText(exe)=="stock upgrade","changed builds preserved before recovery");
            File.Copy(Path.Combine(cache,"lichii.exe"),exe,true);
            int checks=0;
            StreamRefuse(()=>RendererFG.WithFour(root,files,true,delegate{if(++checks==2)throw new IOException("running");},launch));
            Check(!File.Exists(dll)&&calls==0,"no repair during emulator start");
            checks=0;
            StreamRefuse(()=>RendererFG.WithFour(root,files,true,delegate{if(++checks==3)throw new IOException("late process");},launch));
            Check(!File.Exists(dll)&&!Directory.EnumerateFiles(root,"*.partial").Any()&&calls==0,"staged repair cancelled and removed");
            string cached=Directory.CreateDirectory(Path.Combine(root,@"user\streamline\nvidia-app")).FullName;
            string model=Path.Combine(cached,"nvngx_dlss.dll");
            File.WriteAllText(model,"unsigned");
            StreamRefuse(()=>RendererFG.WithFour(root,files,true,ok,launch));
            File.Delete(model);
            Check(RendererFG.WithFour(root,files,true,ok,launch)==1&&RuntimeSet.Hash(dll)==hashes["winmm.dll"],"restore missing component");
            Check(RendererFG.WithFour(root,files,true,ok,launch)==0&&calls==2&&File.ReadAllText(ini)=="private choices","idempotent and isolated");
            string streamDir=Path.Combine(root,@"user\streamline"),pacingDir=Path.Combine(root,"pacing");
            string oldStream=Path.Combine(top,"untouched-streamline"),oldPacing=Path.Combine(top,"untouched-pacing");
            Directory.Move(streamDir,oldStream);
            Directory.Move(pacingDir,oldPacing);
            int expected=hashes.Keys.Count(k=>k.Contains("\\"));
            Check(RendererFG.PreviewFour(root,files,ampere,ok)==expected&&!Directory.Exists(streamDir)&&!Directory.Exists(pacingDir)&&
                File.ReadAllText(ini)=="private choices"&&calls==2,"preview checks recovery without recreating folders");
            checks=0;
            StreamRefuse(()=>RendererFG.PreviewFour(root,files,ampere,delegate{
                if(++checks==2){
                    Directory.CreateDirectory(pacingDir);
                    File.WriteAllText(Path.Combine(pacingDir,"FrameDeck.json"),"manual");
                }
            }));
            Check(File.ReadAllText(Path.Combine(pacingDir,"FrameDeck.json"))=="manual","late component invalidates stale preview");
            Directory.Move(pacingDir,Path.Combine(top,"arrived-late"));
            StreamRefuse(()=>RendererFG.PreviewFour(root,files,ada,ok));
            StreamRefuse(()=>RendererFG.PreviewFour(root,files,ampere,()=>{throw new IOException("Auto Scale");}));
            StreamRefuse(()=>RendererFG.WithFour(root,files,false,ok,launch));
            string source=Path.Combine(cache,@"user\streamline\sl.reflex.dll");
            string original=File.ReadAllText(source);
            File.WriteAllText(source,"changed");
            StreamRefuse(()=>RendererFG.WithFour(root,files,true,ok,launch));
            StreamRefuse(()=>RendererFG.PreviewFour(root,files,ampere,ok));
            Check(!Directory.Exists(pacingDir)&&!Directory.Exists(streamDir)&&calls==2,"validate all recovery files before creating anything");
            File.WriteAllText(source,original);
            File.WriteAllText(pacingDir,"manual");
            StreamRefuse(()=>RendererFG.WithFour(root,files,true,ok,launch));
            Check(File.ReadAllText(pacingDir)=="manual"&&!Directory.Exists(streamDir),"a file blocking a directory is preserved");
            File.Delete(pacingDir);
            checks=0;
            StreamRefuse(()=>RendererFG.WithFour(root,files,true,delegate{if(++checks==4)throw new IOException("emulator started");},launch));
            Check(calls==2&&RendererFG.PreviewFour(root,files,ampere,ok)==expected-1,"partial repair never launches and next preview counts only remaining binaries");
            Check(RendererFG.WithFour(root,files,true,ok,launch)==expected-1&&calls==3&&
                RendererFG.PreviewFour(root,files,ampere,ok)==0&&RendererFG.WithFour(root,files,true,ok,launch)==0&&calls==4,
                "retry from missing directories followed by idempotent launch");
            Check(hashes.All(item=>RuntimeSet.Hash(Path.Combine(root,item.Key))==item.Value)&&File.ReadAllText(ini)=="private choices"&&
                File.ReadAllText(Path.Combine(root,"RTX40MFG-UI.ini"))=="custom keys"&&
                RendererFG.FourSummary(1).Contains("1 missing file ")&&RendererFG.FourSummary(0).Contains("Files checked"),"verified recovery with settings intact");
            File.Move(ini,ini+".saved");
            StreamRefuse(()=>RendererFG.WithFour(root,files,true,ok,launch));
            Check(!File.Exists(ini)&&calls==4,"never manufacture a new profile");
            File.Move(ini+".saved",ini);
            Console.WriteLine("PASS portable read-only preflight, missing folders, blocked recovery, partial retry and isolated settings");
            string parked=Path.Combine(top,"original-recovery");
            Directory.Move(cache,parked);
            child.Clear();child["vk_instance_layers"]="PRIVATE";child["EDEN_STREAMLINE_DIR"]="OTHER_PRIVATE";
            string diagnostics="";
            try{RendererFG.CheckCopies(root,files,ada,()=>{throw new IOException("Auto Scale conflict.");},true,child);}
            catch(IOException e){diagnostics=e.Message;}
            Check(diagnostics.Contains("3080")&&diagnostics.Contains("VK_INSTANCE_LAYERS")&&diagnostics.Contains("EDEN_STREAMLINE_DIR")&&
                !diagnostics.Contains("PRIVATE")&&diagnostics.Contains("14 in recovery")&&diagnostics.Contains("Auto Scale conflict.")&&
                diagnostics.IndexOf("Auto Scale")==diagnostics.LastIndexOf("Auto Scale")&&!Directory.Exists(cache)&&child.Count==2,
                "one read-only report includes hardware, keys, scale and backup gaps");
            bool hardStop=false;
            try{RendererFG.CheckCopies(root,files,ada,()=>{throw new IOException("disk",unchecked((int)0x8007045D));},true,child);}
            catch(IOException e){hardStop=Game.DiskFault(e)&&e.Message=="disk";}
            Check(hardStop,"preserve hard disk failure over unrelated launch warnings");
            File.WriteAllText(exe,"unknown");
            diagnostics="";
            try{RendererFG.CheckCopies(root,files,ampere,ok,false,child);}
            catch(IOException e){diagnostics=e.Message;}
            Check(diagnostics.Contains("VK_INSTANCE_LAYERS")&&diagnostics.Contains("Unrecognized portable")&&
                !diagnostics.Contains("PRIVATE")&&File.ReadAllText(exe)=="unknown","package failures remain visible with custom settings");
            File.Copy(Path.Combine(parked,"lichii.exe"),exe,true);
            Console.WriteLine("PASS combined Lichii audit for incompatible GPU, private environment, Auto Scale and unrecognized packages");
            Check(RendererFG.CheckCopies(root,files,ampere,ok,false).Contains("missing 14 files")&&
                RendererFG.CheckCopies(root,files,ampere,ok,true).Contains("14 in recovery")&&!Directory.Exists(cache),
                "automatic missing backup warning and full audit never recreate folders");
            checks=0;
            StreamRefuse(()=>RendererFG.CheckCopies(root,files,ampere,delegate{
                if(++checks==2)Directory.Move(parked,cache);
            },true));
            foreach(bool deepCheck in new[]{false,true}){
                string edition=null;
                RendererFG.CheckCopies(root,files,ampere,ok,deepCheck,identified:id=>edition=id);
                Check(edition==hashes["lichii.exe"],"both checks report the verified edition");
            }
            Check(checks==2&&RendererFG.CheckCopies(root,files,ampere,ok,true).Contains("Both copies verified"),
                "backup arrival invalidates stale counts");
            Directory.Move(cache,parked);
            StreamRefuse(()=>RendererFG.RepairFourCopies(root,files,()=>{throw new IOException("running");}));
            Check(!Directory.Exists(cache),"running emulator blocks even directory creation");
            var copied=RendererFG.RepairFourCopies(root,files,ok);
            Check(copied.Restored==0&&copied.BackedUp==hashes.Count&&copied.Summary().Contains("14")&&
                Directory.EnumerateFiles(cache,"*",SearchOption.AllDirectories).Count()==hashes.Count&&
                hashes.All(f=>RuntimeSet.Hash(Path.Combine(cache,f.Key))==f.Value),"rebuild only the manifest");
            var before=File.GetLastWriteTimeUtc(source);
            Check(RendererFG.RepairFourCopies(root,files,ok).Summary().Contains("complete")&&File.GetLastWriteTimeUtc(source)==before,
                "repeat does not rewrite backup");
            string backupDll=Path.Combine(cache,"winmm.dll");
            File.Delete(dll);
            foreach(Exception failure in new Exception[]{new UnauthorizedAccessException("PRIVATE"),
                new System.Text.DecoderFallbackException("PRIVATE"),new System.Security.SecurityException("PRIVATE"),
                new FileNotFoundException("PRIVATE"),new IOException("Auto Scale conflict.")}){
                diagnostics="";
                try{RendererFG.CheckCopies(root,files,ampere,()=>{throw failure;},false);}
                catch(IOException e){diagnostics=e.Message;}
                Check(diagnostics.Contains("Repair copies")&&!diagnostics.Contains("Open to restore")&&
                    !diagnostics.Contains("PRIVATE")&&!File.Exists(dll),"read issues preserve a usable repair path");
            }
            File.Copy(backupDll,dll);
            File.Move(backupDll,backupDll+".parked");
            Directory.CreateDirectory(backupDll);
            Check(RendererFG.CheckCopies(root,files,ampere,ok,false).Contains("blocked at winmm.dll"),"directory blocks a backup slot");
            StreamRefuse(()=>RendererFG.CheckCopies(root,files,ampere,ok,true));
            Directory.Move(backupDll,Path.Combine(top,"preserved-directory"));
            File.Move(backupDll+".parked",backupDll);
            File.Delete(dll);File.Delete(source);
            foreach(bool deep in new[]{false,true}){
                string warning="";
                try{RendererFG.CheckCopies(root,files,ampere,()=>{throw new IOException("Auto Scale conflict.");},deep);}
                catch(IOException e){warning=e.Message;}
                Check(warning.Contains("Auto Scale conflict.")&&warning.Contains("Repair copies")&&
                    !File.Exists(dll)&&!File.Exists(source),"Auto Scale warning and repair diagnostics together");
            }
            string broken=Path.Combine(cache,@"pacing\FrameDeck.json");
            File.WriteAllText(broken,"manual change");
            Check(RendererFG.CheckCopies(root,files,ampere,ok,false).Contains("missing 1 file."),"light check counts backup gaps");
            StreamRefuse(()=>RendererFG.CheckCopies(root,files,ampere,ok,true));
            Check(!File.Exists(dll)&&!File.Exists(source)&&File.ReadAllText(broken)=="manual change","audit detects changed unused backup without writes");
            File.Copy(Path.Combine(parked,@"pacing\FrameDeck.json"),broken,true);
            Check(RendererFG.CheckCopies(root,files,ampere,ok,true).Contains("1 in portable   ·   1 in recovery")&&
                !File.Exists(dll)&&!File.Exists(source),"report both repair directions without changing either copy");
            File.WriteAllText(broken,"manual change");
            Console.WriteLine("PASS portable automatic backup gap check and full read-only audit, new folder, changed backup and both repair directions");
            StreamRefuse(()=>RendererFG.RepairFourCopies(root,files,ok));
            Check(!File.Exists(dll)&&!File.Exists(source)&&File.ReadAllText(broken)=="manual change",
                "check both complete sets before first write");
            File.Copy(Path.Combine(parked,@"pacing\FrameDeck.json"),broken,true);
            File.Delete(backupDll);
            StreamRefuse(()=>RendererFG.RepairFourCopies(root,files,ok));
            Check(!File.Exists(dll)&&!File.Exists(backupDll)&&!File.Exists(source),"both missing blocks all writes");
            File.Copy(Path.Combine(parked,"winmm.dll"),backupDll);
            copied=RendererFG.RepairFourCopies(root,files,ok);
            Check(copied.Restored==1&&copied.BackedUp==1&&RuntimeSet.Hash(dll)==hashes["winmm.dll"]&&
                File.ReadAllText(source)==original&&File.ReadAllText(ini)=="private choices"&&calls==4,"two-way repair without launch");
            File.Delete(backupDll);
            checks=0;
            StreamRefuse(()=>RendererFG.RepairFourCopies(root,files,delegate{
                if(++checks==3)File.WriteAllText(backupDll,"late file");
            }));
            Check(File.ReadAllText(backupDll)=="late file"&&!Directory.EnumerateFiles(cache,"*.partial").Any(),
                "a new destination wins without a stale staging file");
            File.Delete(backupDll);
            checks=0;
            StreamRefuse(()=>RendererFG.RepairFourCopies(root,files,delegate{
                if(++checks==3)throw new IOException("late process");
            }));
            Check(!File.Exists(backupDll)&&RendererFG.RepairFourCopies(root,files,ok).BackedUp==1&&calls==4,
                "late process stops repair and manual retry completes it");
            File.Delete(backupDll);
            checks=0;
            bool protectedStage=false;
            copied=RendererFG.RepairFourCopies(root,files,delegate{
                if(++checks!=3)return;
                string stage=Directory.EnumerateFiles(cache,"*.partial").Single();
                StreamRefuse(()=>File.WriteAllText(stage,"changed"));
                StreamRefuse(()=>File.Move(stage,stage+".other"));
                StreamRefuse(()=>File.Delete(stage));
                protectedStage=true;
            });
            Check(protectedStage&&copied.BackedUp==1&&RuntimeSet.Hash(backupDll)==hashes["winmm.dll"]&&
                !Directory.EnumerateFiles(cache,"*.partial*").Any(),"exclusive stage through final process check and handle rename");
            File.Delete(dll);
            checks=0;
            try{
                RendererFG.RepairFourCopies(root,files,delegate{
                    if(++checks==3)throw new OperationCanceledException();
                });
                throw new Exception("canceled repair published a component");
            }catch(OperationCanceledException){}
            Check(!File.Exists(dll)&&!Directory.EnumerateFiles(root,"*.partial").Any()&&
                RendererFG.RepairFourCopies(root,files,ok).Restored==1,"cancellation before publish and retry");
            Console.WriteLine("PASS portable exclusive staging through late write, rename, deletion and cancellation");
            Console.WriteLine("PASS portable backup rebuild, two-way repair, conflict, late arrivals, interruption and idempotent retry");
            string extra=Path.Combine(root,"pacing","unexpected.json");
            File.WriteAllText(extra,"{}");
            StreamRefuse(()=>RendererFG.WithFour(root,files,true,ok,launch));
            File.Delete(extra);File.Delete(dll);File.WriteAllText(Path.Combine(cache,"winmm.dll"),"unverified");
            StreamRefuse(()=>RendererFG.WithFour(root,files,true,ok,launch));
            Check(!File.Exists(dll)&&calls==4,"reject unexpected modules and untrusted recovery");
            Console.WriteLine("PASS portable Lichii 4x process scope, hardware, integrity, repair, rerun and running emulator");
            var next=new Dictionary<string,string>(hashes);
            string oldExe=File.ReadAllText(exe);
            File.WriteAllText(exe,"next portable fixture");
            next["lichii.exe"]=RuntimeSet.Hash(exe);
            File.WriteAllText(dll,"second loader fixture");
            next["winmm.dll"]=RuntimeSet.Hash(dll);
            StreamRefuse(()=>new RendererFG.FourReleases(hashes,hashes));
            var invalid=new Dictionary<string,string>(next);
            invalid.Remove("winmm.dll");invalid.Add(@"..\extra.dll",next["winmm.dll"]);
            StreamRefuse(()=>new RendererFG.FourReleases(hashes,invalid));
            invalid=new Dictionary<string,string>(next);invalid["winmm.dll"]="bad";
            StreamRefuse(()=>new RendererFG.FourReleases(invalid));
            var both=new RendererFG.FourReleases(hashes,next);
            next["winmm.dll"]=hashes["winmm.dll"]; // cannot edit the catalog after construction
            int opened=0;
            Action openBuild=delegate{
                StreamRefuse(()=>File.OpenWrite(exe).Dispose());
                StreamRefuse(()=>File.OpenWrite(dll).Dispose());
                opened++;
            };
            Check(RendererFG.WithFour(root,both,true,ok,openBuild)==0&&opened==1,"second reviewed package can open despite stale backup");
            StreamRefuse(()=>RendererFG.WithFour(root,files,true,ok,openBuild));
            StreamRefuse(()=>RendererFG.RepairFourCopies(root,both,ok));
            File.Copy(Path.Combine(parked,"winmm.dll"),backupDll,true);
            File.Copy(backupDll,dll,true);
            StreamRefuse(()=>RendererFG.WithFour(root,both,true,ok,openBuild));
            File.Delete(dll);
            StreamRefuse(()=>RendererFG.WithFour(root,both,true,ok,openBuild));
            Check(opened==1&&!File.Exists(dll),"old loader cannot fill a new build or launch alongside it");
            File.WriteAllText(backupDll,"second loader fixture");
            File.Copy(exe,Path.Combine(cache,"lichii.exe"),true);
            File.Delete(exe);
            Check(RendererFG.CheckCopies(root,both,ampere,ok,true).Contains(next["lichii.exe"].Substring(0,8))&&
                !File.Exists(exe)&&!File.Exists(dll),"preview identifies recovery build without changes");
            Check(RendererFG.WithFour(root,both,true,ok,openBuild)==2&&opened==2&&
                RendererFG.RepairFourCopies(root,both,ok).Summary().Contains("complete"),"repair pinned to recovery executable");
            File.WriteAllText(exe,"unknown update");
            StreamRefuse(()=>RendererFG.WithFour(root,both,true,ok,openBuild));
            Check(File.ReadAllText(exe)=="unknown update"&&opened==2,"unknown active build never replaced");
            File.WriteAllText(exe,oldExe);
            File.Copy(Path.Combine(parked,"winmm.dll"),dll,true);
            Check(RendererFG.WithFour(root,both,true,ok,openBuild)==0&&opened==3&&File.ReadAllText(ini)=="private choices",
                "previous portable release remains usable after rollback");
            Console.WriteLine("PASS two portable releases, exclusive executable identity, mismatched backup, mixed loaders, restore and rollback");
            string donorExe=Path.Combine(parked,"lichii.exe"),donorDll=Path.Combine(parked,"winmm.dll");
            File.WriteAllText(Path.Combine(parked,"unknown.dll"),"extra");
            File.WriteAllText(Path.Combine(parked,@"user\config\qt-config.ini"),"other profile");
            File.Delete(exe);File.Delete(dll);
            StreamRefuse(()=>RendererFG.RepairFourCopies(root,both,ok,donorExe));
            Check(!File.Exists(exe)&&!File.Exists(dll)&&opened==3,"another reviewed version cannot fill gaps");
            File.Delete(Path.Combine(cache,"lichii.exe"));File.Delete(backupDll);
            File.WriteAllText(donorDll,"changed");
            StreamRefuse(()=>RendererFG.RepairFourCopies(root,both,ok,donorExe));
            Check(!File.Exists(exe)&&!File.Exists(dll),"verify the complete backup before adding files");
            File.WriteAllText(donorDll,"fixture winmm.dll");
            foreach(var badChoice in new[]{donorDll,@"\\host\package\lichii.exe",donorExe+".lnk",Path.Combine(parked,@"..\lichii.exe")})
                StreamRefuse(()=>RendererFG.RepairFourCopies(root,both,ok,badChoice));
            checks=0;
            StreamRefuse(()=>RendererFG.RepairFourCopies(root,both,delegate{
                if(++checks==4){
                    StreamRefuse(()=>File.OpenWrite(donorExe).Dispose());
                    StreamRefuse(()=>File.OpenWrite(donorDll).Dispose());
                    throw new IOException("emulator opened");
                }
            },donorExe));
            Check(checks==4&&!File.Exists(exe)&&!File.Exists(backupDll)&&!File.Exists(dll),"running emulator and held backup inputs");
            copied=RendererFG.RepairFourCopies(root,both,ok,donorExe);
            Check(copied.BackedUp==2&&copied.Restored==2&&copied.Summary().Contains(hashes["lichii.exe"].Substring(0,8))&&
                hashes.All(h=>RuntimeSet.Hash(Path.Combine(cache,h.Key))==h.Value&&RuntimeSet.Hash(Path.Combine(root,h.Key))==h.Value)&&
                !File.Exists(Path.Combine(root,"unknown.dll"))&&File.ReadAllText(ini)=="private choices"&&
                File.ReadAllText(Path.Combine(parked,@"user\config\qt-config.ini"))=="other profile"&&
                RendererFG.RepairFourCopies(root,both,ok,donorExe).Summary().Contains("complete")&&opened==3,
                "third copy restores only missing files twice, no settings replaced, no launch");
            Console.WriteLine("PASS complete local portable backup recovery when both copies are missing files, locks, rerun and mixed releases");
            PortableBuildChecks(root,top,hashes,both,ini);
        }finally{Directory.Delete(top,true);}
    }
    internal static void PackFrontend(string file,string content,params string[] names){
        using(var output=File.Create(file))
        using(var zip=new System.IO.Compression.ZipArchive(output,System.IO.Compression.ZipArchiveMode.Create))
            foreach(string name in names){
                using(var part=zip.CreateEntry(name).Open()){
                    var bytes=System.Text.Encoding.UTF8.GetBytes(name.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)?content:"unrelated");
                    part.Write(bytes,0,bytes.Length);
                }
            }
    }
    static void PortableBuildChecks(string root,string top,Dictionary<string,string> hashes,RendererFG.FourReleases mismatched,string ini){
        string file="lichii.exe",live=Path.Combine(root,file),backup=Path.Combine(root+".recovery",file);
        string selected=Path.Combine(Directory.CreateDirectory(Path.Combine(top,"new-build")).FullName,file);
        string marker=Path.Combine(root,"FrameDeck.switch");
        string from=hashes[file];
        Action idle=delegate{};
        File.WriteAllText(selected,"next portable fixture");
        var update=new Dictionary<string,string>(hashes);
        string to=update[file]=RuntimeSet.Hash(selected);
        var catalog=RendererFG.FourReleases.Frontends(hashes,to);
        StreamRefuse(()=>RendererFG.FourReleases.Frontends(hashes,from));
        StreamRefuse(()=>RendererFG.FourReleases.Frontends(hashes,from.Substring(0,8)+to.Substring(8)));
        StreamRefuse(()=>RendererFG.FourReleases.Frontends(hashes,"invalid"));
        Check(update.All(pair=>catalog.Identify(to)[pair.Key]==pair.Value),"verified runtime inherited for later editions");
        StreamRefuse(()=>RendererFG.FourBuild.Inspect(root,mismatched,selected,null,idle));
        var current=RendererFG.FourBuild.Inspect(root,catalog,live,null,idle);
        Check(current.SameBuild&&current.Target==from&&RendererFG.FourBuild.GuidanceFor(new RendererFG.FourReleases(hashes)).Contains(from.Substring(0,8))&&
            RendererFG.FourBuild.GuidanceFor(catalog).Contains("2 reviewed builds"),"verified no-op and single/multiple build guidance");
        StreamRefuse(()=>current.Apply(root,catalog,idle));
        using(var cancel=new System.Threading.CancellationTokenSource()){
            int reads=0,refresh=0;
            try{
                RendererFG.FourBuild.Work(cancel.Token,()=>RendererFG.FourBuild.Inspect(root,catalog,selected,null,delegate{
                    if(++reads==6)cancel.Cancel();
                    cancel.Token.ThrowIfCancellationRequested();
                }),()=>refresh++);
                throw new Exception("inspection ignored cancellation");
            }catch(OperationCanceledException){}
            Check(reads==6&&refresh==0,"cancel during inspection stops between files and skips option scan");
        }
        using(var cancel=new System.Threading.CancellationTokenSource()){
            bool queried=false;
            try{
                RendererFG.FourBuild.Work(cancel.Token,delegate{cancel.Cancel();return current;},()=>queried=true);
                throw new Exception("late cancellation ignored");
            }catch(OperationCanceledException){}
            StreamRefuse(()=>RendererFG.FourBuild.Work(System.Threading.CancellationToken.None,
                delegate{throw new IOException("disk",unchecked((int)0x8007045D));},()=>queried=true));
            Check(!queried,"late cancel and disk errors do not scan versions");
        }
        Console.WriteLine("PASS portable build check handles the installed version, mid-read and late cancellation and disk stop");
        StreamRefuse(()=>RendererFG.FourBuild.Inspect(root,catalog,null,to,idle));
        var plan=RendererFG.FourBuild.Inspect(root,catalog,selected,null,idle);
        Func<RendererFG.FourBuild[]> options=()=>RendererFG.FourBuild.Options(root,catalog);
        Func<string,bool> verified=id=>RuntimeSet.Hash(live)==id&&RuntimeSet.Hash(backup)==id&&
            !File.Exists(marker)&&File.ReadAllText(ini)=="private choices"&&
            File.ReadAllText(Path.Combine(root,"RTX40MFG-UI.ini"))=="custom keys";
        Check(verified(from)&&options().Length==0&&plan.Prompt.Contains(to.Substring(0,8)),"read-only update preview");
        var archive=Path.Combine(top,"New Edition.ZIP");
        Func<RendererFG.FourBuild> inspectZip=()=>RendererFG.FourBuild.Inspect(root,catalog,archive,null,idle);
        File.WriteAllText(archive,"not an archive");
        StreamRefuse(()=>inspectZip());
        foreach(string[] names in new[]{new[]{"nothing.txt"},new[]{"lichii.exe","sub/LICHII.EXE"},
            new[]{"../lichii.exe"},new[]{"a/b/lichii.exe"},new[]{"C:/lichii.exe"}}){
            PackFrontend(archive,"next portable fixture",names);
            StreamRefuse(()=>inspectZip());
        }
        PackFrontend(archive,"unrecognized","lichii.exe");StreamRefuse(()=>inspectZip());
        PackFrontend(archive,"next portable fixture","lichii.exe");
        var zipped=inspectZip();
        Check(zipped.Target==to&&verified(from),"ZIP preview is read only");
        var valid=File.ReadAllBytes(archive);
        foreach(int delta in new[]{-1,1}){
            var wrong=(byte[])valid.Clone();
            int directory=BitConverter.ToInt32(wrong,wrong.Length-6);
            wrong[directory+24]=(byte)(wrong[directory+24]+delta);
            File.WriteAllBytes(archive,wrong);
            StreamRefuse(()=>inspectZip());
        }
        PackFrontend(archive,"unrecognized","lichii.exe");
        StreamRefuse(()=>zipped.Apply(root,catalog,idle));
        Check(verified(from)&&options().Length==0,"changed archive before approval cannot install");
        PackFrontend(archive,"next portable fixture","portable/LICHII.EXE","portable/winmm.dll","user/secret.txt");
        int zipChecks=0;
        try{
            RendererFG.FourBuild.Inspect(root,catalog,archive,null,delegate{
                if(++zipChecks==4)throw new OperationCanceledException();
            });
            throw new Exception("ZIP read did not stop");
        }catch(OperationCanceledException){}
        using(File.Open(archive,FileMode.Open,FileAccess.Read,FileShare.None))StreamRefuse(()=>inspectZip());
        var snapshot=RuntimeSet.Hash(archive);
        inspectZip().Apply(root,catalog,idle);
        Check(verified(to)&&RuntimeSet.Hash(archive)==snapshot&&!File.Exists(Path.Combine(root,@"user\secret.txt"))&&
            RuntimeSet.Hash(Path.Combine(root,"winmm.dll"))==hashes["winmm.dll"],"only the recognized executable is used");
        File.Delete(archive);
        options().Single().Recheck(root,catalog,idle).Apply(root,catalog,idle);
        Check(verified(from),"ZIP rollback after the archive is gone");
        foreach(string suffix in new[]{".portable.bin",".backup.bin"}){
            string parkedCopy=Path.Combine(root+".recovery",to+suffix);
            Check(RuntimeSet.Hash(parkedCopy)==to,"ZIP fixture parked frontend");
            File.Delete(parkedCopy);
        }
        Console.WriteLine("PASS portable ZIP switch, locked source, invalid entry, size mismatch, changed archive, unrelated files, cancellation and undo");
        RendererFG.FourBuild staged=null;
        string inbox=root+".update",local=Path.Combine(inbox,file);
        Func<string> discover=()=>RendererFG.FourBuild.Discover(root,catalog,from,item=>staged=item);
        Check(discover()==""&&staged==null&&!Directory.Exists(inbox),"no creation of an update folder");
        Directory.CreateDirectory(inbox);
        File.WriteAllText(Path.Combine(inbox,"ignore.exe"),"unrelated");
        Check(discover()==""&&staged==null,"exact update name only");
        string localZip=Path.Combine(inbox,"lichii.zip");
        PackFrontend(localZip,new string('x',1100000),"lichii.exe");
        int blocks=0;
        try{
            RendererFG.FourBuild.Discover(root,catalog,from,item=>staged=item,delegate{
                if(++blocks==5)throw new OperationCanceledException();
            });
            throw new Exception("ZIP discovery ignored cancellation");
        }catch(OperationCanceledException){}
        Check(blocks==5&&staged==null&&verified(from),"cancel discovery while reading the second ZIP block");
        PackFrontend(localZip,"next portable fixture","lichii.exe");
        Check(discover().Contains("reviewed")&&staged.Selected==localZip&&staged.Recheck(root,catalog,idle).Target==to&&
            verified(from),"local ZIP discovery and fresh inspection without switching");
        staged=null;
        File.Copy(selected,local);
        Check(discover().Contains("Two local updates")&&staged==null&&verified(from),"no implicit choice between local updates");
        File.Delete(local);
        File.WriteAllText(localZip,"partial");
        Check(discover().Contains("unavailable")&&staged==null&&verified(from),"partial ZIP does not prevent normal setup");
        File.Delete(localZip);
        Console.WriteLine("PASS local ZIP discovery, competing update names and incomplete downloads");
        File.WriteAllText(local,"unreviewed");
        Check(discover().Contains("unavailable")&&staged==null,"reject unknown local update");
        File.Copy(live,local,true);
        Check(discover().Contains("matches")&&staged==null,"do not offer the active release");
        File.Copy(selected,local,true);
        using(File.Open(local,FileMode.Open,FileAccess.Read,FileShare.None))
            Check(discover().Contains("unavailable")&&staged==null,"blocked local update cannot block recovery");
        Check(RendererFG.FourBuild.Discover(root,mismatched,from,item=>staged=item).Contains("unavailable")&&
            staged==null,"no update offered for different runtime");
        Check(discover().Contains("reviewed")&&staged.Selected==local&&staged.Target==to&&
            staged.Recheck(root,catalog,idle).Target==to&&verified(from),"discover and recheck before confirming");
        File.Copy(live,local,true);
        StreamRefuse(()=>staged.Recheck(root,catalog,idle));
        File.Copy(selected,local,true);
        var confirmed=staged.Recheck(root,catalog,idle);
        Check(staged.IncludeUpdate(options()).Single()==staged,"cancelled preview leaves the local update available");
        File.WriteAllText(local,"unreviewed after confirmation");
        StreamRefuse(()=>confirmed.Apply(root,catalog,idle));
        Check(verified(from)&&options().Length==0,"no writes to either program on drift");
        File.Copy(selected,local,true);
        staged.Recheck(root,catalog,idle).Apply(root,catalog,idle);
        Check(verified(to)&&RuntimeSet.Hash(local)==to,"switch from the local update folder");
        options().Single().Recheck(root,catalog,idle).Apply(root,catalog,idle);
        Check(verified(from)&&options().Single().Target==to,"reverse the local update");
        Check(staged.IncludeUpdate(options()).Single().Selected==null,"parked build takes priority without duplicate actions");
        foreach(string suffix in new[]{".portable.bin",".backup.bin"}){
            string parkedCopy=Path.Combine(root+".recovery",to+suffix);
            Check(RuntimeSet.Hash(parkedCopy)==to,"fixture parked frontend");
            File.Delete(parkedCopy);
        }
        Console.WriteLine("PASS reviewed portable update discovery, manual confirmation, source drift, preserved originals and rollback");
        File.WriteAllText(selected,"unrecognized stock");
        StreamRefuse(()=>plan.Apply(root,catalog,idle));
        StreamRefuse(()=>RendererFG.FourBuild.Inspect(root,catalog,selected,null,idle));
        File.WriteAllText(selected,"next portable fixture");
        using(File.OpenRead(live))StreamRefuse(()=>plan.Apply(root,catalog,idle));
        StreamRefuse(()=>plan.Apply(root,catalog,()=>{throw new IOException("busy");}));
        Check(verified(from)&&options().Length==0,"busy or changed source never staged");
        Check(plan.Apply(root,catalog,idle).Contains(to.Substring(0,8))&&verified(to)&&options().Single().Target==from&&
            RuntimeSet.Hash(selected)==to,"new executable in both slots, previous build kept");
        StreamRefuse(()=>plan.Apply(root,catalog,idle));
        File.Delete(selected);
        Func<string,RendererFG.FourBuild> parked=id=>RendererFG.FourBuild.Inspect(root,catalog,null,id,idle);
        parked(from).Apply(root,catalog,idle);
        Check(verified(from)&&options().Single().Target==to,"rollback requires no access to selected file");
        Console.WriteLine("PASS reviewed portable frontend switch, stale selection, stock refusal, runtime mismatch, busy session and offline rollback");
        // Interrupt before and after every handle rename. Recover in either
        // direction from disk alone, as in a new process after a power loss.
        foreach(bool undo in new[]{true,false})for(int halt=1;halt<=6;halt++){
            int seen=0;
            try{
                parked(to).Apply(root,catalog,delegate{
                    if(File.Exists(marker)&&++seen==halt)throw new OperationCanceledException();
                });
                throw new Exception("missing build interruption "+halt);
            }catch(OperationCanceledException){}
            var pending=options();
            Check(staged.IncludeUpdate(pending)==pending,"an interrupted switch always takes priority");
            Check(pending.Length==2&&pending.All(p=>p.Pending)&&pending[0].Target==to&&pending[1].Target==from,"durable recovery choices");
            StreamRefuse(()=>RendererFG.WithFour(root,catalog,true,idle,()=>{throw new Exception("launched mid-switch");}));
            StreamRefuse(()=>RendererFG.RepairFourCopies(root,catalog,idle));
            pending.Single(p=>p.Undo==undo).Apply(root,catalog,idle);
            Check(verified(undo?from:to),"finish or roll back each intermediate state");
            if(!undo)parked(from).Apply(root,catalog,idle);
        }
        File.WriteAllText(marker,"manual");
        StreamRefuse(()=>options());
        StreamRefuse(()=>RendererFG.RepairFourCopies(root,catalog,idle));
        Check(File.ReadAllText(marker)=="manual","unknown marker preserved");File.Delete(marker);
        bool blocked=false;
        StreamRefuse(()=>parked(to).Apply(root,catalog,delegate{
            if(File.Exists(marker)&&!File.Exists(backup)){
                File.WriteAllText(backup,"manual");
                blocked=true;
            }
        }));
        Check(blocked&&File.ReadAllText(backup)=="manual","late arrival wins over handle rename");
        StreamRefuse(()=>options()[1].Apply(root,catalog,idle));
        Check(File.ReadAllText(backup)=="manual","resume refuses unknown component");
        File.Delete(backup);options()[1].Apply(root,catalog,idle);
        Check(verified(from)&&RendererFG.RepairFourCopies(root,catalog,idle).Summary().Contains("complete"),"resume after conflict clears");
        Console.WriteLine("PASS portable update cancellation at six boundaries, restart, roll forward, undo, competing file, malformed record and launch hold");
    }
    static void StreamDispatch(string root,string inventory,string file){
        var ui=Dispatcher.CurrentDispatcher;
        var plan=RendererFG.StreamMode.Adaptive;
        foreach(string scenario in new[]{"apply","cancel","left","failure","expired","slow commit"}){
            var frame=new DispatcherFrame();
            var request=new LaunchCheck(1,null);
            int delivered=0,commits=0;
            bool delayed=scenario=="expired"||scenario=="slow commit";
            var timeout=TimeSpan.FromMilliseconds(delayed?250:5000);
            var deadline=new DispatcherTimer{Interval=TimeSpan.FromSeconds(8)};
            deadline.Tick+=delegate{frame.Continue=false;};
            System.Threading.Tasks.Task job=null;
            Func<RendererFG.StreamGuard,Func<string>> inspect=delegate(RendererFG.StreamGuard files){
                Check(!ui.CheckAccess(),"runtime hashing must be off dispatcher");
                files.Inspect(root,plan,inventory);
                if(scenario=="failure")throw new IOException("test failure");
                return delegate{
                    Check(ui.CheckAccess(),"commit must be on dispatcher");
                    if(scenario=="slow commit")Check(job.Wait(3000),"worker timeout during commit");
                    files.CheckPaths(root,plan);
                    StreamRefuse(()=>File.AppendAllText(file,"locked"));
                    commits++;
                    return "ok";
                };
            };
            Action<Func<string>,Exception> complete=delegate(Func<string> commit,Exception error){
                delivered++;
                Check(ui.CheckAccess(),"UI callback dispatcher");
                if(scenario=="expired"||scenario=="failure"){
                    Check(commit==null&&error is IOException,"no late or failed apply");
                }else{
                    Check(commit!=null&&error==null,"successful worker handoff");
                    if(request.Finish(scenario=="left"?0:1,null,true))commit();
                }
                frame.Continue=false;
            };
            job=System.Threading.Tasks.Task.Run(()=>Deck.VerifyStream(ui,inspect,complete,timeout));
            if(scenario=="cancel")request.Cancel();
            if(scenario=="expired"){
                Check(job.Wait(5000),"expired callback released by worker");
                using(File.OpenWrite(file)){}
            }
            deadline.Start();
            try{Dispatcher.PushFrame(frame);}finally{deadline.Stop();}
            Check(job.Wait(5000)&&delivered==1&&commits==(scenario=="apply"||scenario=="slow commit"?1:0),"stream delivery "+scenario);
            using(File.OpenWrite(file)){}
        }
        var stopped=System.Threading.Tasks.Task.Run(delegate{
            var dispatcher=Dispatcher.CurrentDispatcher;
            dispatcher.InvokeShutdown();
            Deck.VerifyStream(dispatcher,files=>{
                files.Inspect(root,plan,inventory);
                return ()=>"blocked";
            },(commit,error)=>{throw new Exception("shutdown callback");},TimeSpan.FromSeconds(1));
        });
        Check(stopped.Wait(4000),"worker returned after dispatcher shutdown");
        using(File.OpenWrite(file)){}
        Console.WriteLine("PASS Streamline worker handoff, cancellation, departure, failure, expiry, slow commit and shutdown release");
    }
    static void StreamFixtures(string input,Hardware ampere,Hardware ada,Hardware blackwell){
        var adaptive=RendererFG.StreamMode.Adaptive;
        var two=RendererFG.StreamMode.Native2;
        var four=RendererFG.StreamMode.Native4;
        Check(RendererFG.StreamPlan(ampere)==adaptive&&RendererFG.StreamPlan(ada)==two&&RendererFG.StreamPlan(blackwell)==four&&
            RendererFG.StreamPlan(Hardware.Classify())==RendererFG.StreamMode.Unavailable,"per-GPU Streamline plan");
        string root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"fd-lichii-"+Guid.NewGuid().ToString("N"))).FullName;
        try{
            string ini=Path.Combine(Directory.CreateDirectory(Path.Combine(root,"config")).FullName,"qt-config.ini"),home=Path.Combine(root,"backups");
            string before="\uFEFF"+input.Replace("frame_gen=true","frame_gen=false").Replace("nvidia_dlss=true","nvidia_dlss=false")+
                "nvidia_dlss_quality=1\nnvidia_dlss_preset=0\n[General]\nname=élan\n";
            string extra="unrelated=7\n";
            foreach(var mode in new[]{adaptive,two,four}){
                string edited=RendererFG.StreamTune(before,mode);
                Check(edited.Contains("nvidia_dlss=true")&&edited.Contains("nvidia_dlss_quality=1\nnvidia_dlss_preset=0")&&
                    edited.Contains(mode==adaptive?"frame_gen_type=0":"frame_gen_type=2")&&
                    edited.Contains(mode==adaptive?"frame_gen_target_rate=240":mode==two?"frame_gen_multiplier=2":"frame_gen_multiplier=4"),"profile selection");
                Check(RendererFG.StreamTune(edited,mode)==edited&&RendererFG.StreamUndo(before,edited+extra,mode)==before+extra,"per-plan idempotence and scoped restore");
            }
            foreach(string bad in new[]{before.Replace("backend=1","backend=0"),before.Replace("nvidia_dlss=false",""),before+"[Renderer]\n",
                before.Replace("frame_gen_type=2","frame_gen_type=2\nFrame_gen_type=1"),before.Replace("nvidia_dlss=false","nvidia_dlss=1")})
                StreamRefuse(()=>RendererFG.StreamTune(bad,adaptive));
            const string defaults="<Profile><Title>Default</Title><AutoScale>false</AutoScale></Profile>";
            string xml="<Settings><GameProfiles>"+defaults+"<Profile><AutoScale>true</AutoScale><Path>other.exe;eden.exe</Path></Profile></GameProfiles></Settings>";
            StreamRefuse(()=>RendererFG.CheckExternal(false,xml));
            StreamRefuse(()=>RendererFG.CheckExternal(false,xml.Replace("eden.exe","lichii.exe")));
            RendererFG.CheckExternal(false,xml.Replace("true","false"));
            foreach(bool gta in new[]{false,true}){
                foreach(string token in new[]{"*.exe","vodka*.exe","v?dka.exe",gta?"VODKA.EXE":"LICHII-CMD.EXE",gta?"vodka.exe":"eden-cli.exe"}){
                    string rule=xml.Replace("eden.exe",token);
                    StreamRefuse(()=>RendererFG.CheckExternal(gta,rule));
                    StreamRefuse(()=>RendererFG.CheckExternal(gta,rule.Replace("true","1")));
                    RendererFG.CheckExternal(gta,rule.Replace("true","false"));
                }
                string other=xml.Replace("eden.exe","application.exe");
                RendererFG.CheckExternal(gta,other);
                StreamRefuse(()=>RendererFG.CheckExternal(gta,other.Replace(defaults,"")));
                StreamRefuse(()=>RendererFG.CheckExternal(gta,other.Replace("false","true")));
                foreach(string badPath in new[]{";","   ","other.exe;window title","Lichii","vodka",@"C:\folder\",gta?@"C:\Games\Vodka.exe":"eden-cmd.exe"})
                    StreamRefuse(()=>RendererFG.CheckExternal(gta,other.Replace("other.exe;application.exe",badPath)));
                foreach(string bad in new[]{"<Settings/>","<!DOCTYPE Settings>"+other,other.Replace("true","unknown"),
                    other.Replace("<Path>","<AutoScale>false</AutoScale><Path>")})
                    StreamRefuse(()=>RendererFG.CheckExternal(gta,bad));
            }
            Console.WriteLine("PASS VODKA and Lichii Auto Scale exact, wildcard, disabled, malformed and ambiguous profiles");
            string folder=Directory.CreateDirectory(Path.Combine(root,"streamline")).FullName;
            Func<string,string> version=p=>"2,14,16,0";
            foreach(string path in new[]{"sl.common.dll","sl.interposer.dll","sl.dlss.dll",@"nvidia-app\nvngx_dlss.dll",@"..\lossless\Lossless.dll"}){
                string path2=Path.GetFullPath(Path.Combine(folder,path));
                Directory.CreateDirectory(Path.GetDirectoryName(path2));File.WriteAllText(path2,"fixture");
            }
            RendererFG.StreamFiles(root,adaptive,version);
            StreamRefuse(()=>RendererFG.StreamFiles(root,four,version));
            foreach(string name in new[]{"sl.dlss_g.dll","sl.pcl.dll","sl.reflex.dll","nvngx_dlssg.dll","NvLowLatencyVk.dll"})
                File.WriteAllText(Path.Combine(folder,name),"fixture");
            RendererFG.StreamFiles(root,four,version);
            StreamRefuse(()=>RendererFG.StreamFiles(root,two,p=>p.EndsWith("sl.pcl.dll")?"old":version(p)));
            using(var guard=new RendererFG.StreamGuard())StreamRefuse(()=>guard.Inspect(root,adaptive));
            // An unrelated Windows library has a real version resource, but
            // cannot pass NVIDIA verification. Never load any fixture DLL.
            var paths=new List<string>();
            RendererFG.StreamFiles(root,adaptive,version,paths.Add);
            Check(paths.Count==10,"full local runtime set");
            foreach(string path in paths)File.Copy(Path.Combine(Environment.SystemDirectory,"version.dll"),path,true);
            using(var guard=new RendererFG.StreamGuard()){
                bool rejected=false;
                try{guard.Inspect(root,adaptive);}catch(IOException ex){rejected=ex.Message.Contains("NVIDIA signature");}
                Check(rejected,"other publisher cannot pass preview");
            }
            // Exercise the separate apply-time content check without any
            // settings action, NVIDIA dependency or synthetic trust assertion.
            string inventory=TrialOutput.Digest(paths.SelectMany(path=>new[]{path,RuntimeSet.Hash(path)}).ToArray());
            StreamDispatch(root,inventory,paths.Last());
            using(var guard=new RendererFG.StreamGuard()){
                Check(guard.Inspect(root,adaptive,inventory)==inventory,"same content");
                guard.CheckPaths(root,adaptive);
                StreamRefuse(()=>File.AppendAllText(paths.Last(),"busy"));
                string preferred=Path.Combine(folder,"nvngx_dlss.dll");
                File.WriteAllText(preferred,"new path");
                StreamRefuse(()=>guard.CheckPaths(root,adaptive));
                File.Delete(preferred);
            }
            File.AppendAllText(paths.Last(),"changed");
            using(var guard=new RendererFG.StreamGuard())StreamRefuse(()=>guard.Inspect(root,adaptive,inventory));
            Console.WriteLine("PASS Lichii runtime architecture and publisher rejection, content drift, locked modules and DLSS path change");
            File.WriteAllBytes(ini,System.Text.Encoding.UTF8.GetBytes(before));
            var preview=new RendererFG.StreamPreview(root,before,true,adaptive,false);
            Check(!preview.Ready&&preview.Summary.Contains("Eden")&&preview.Summary.Contains("select integrated LSFG")&&
                preview.Summary.Contains("target 240 FPS")&&!Directory.Exists(home),"read-only shared preview");
            var ready=new RendererFG.StreamPreview(root,RendererFG.StreamTune(before,adaptive),true,adaptive,true);
            Check(ready.Ready&&!ready.Summary.Contains("verified"),"configured only");
            StreamRefuse(()=>new RendererFG.StreamPreview(root,before,true,adaptive,true));
            StreamRefuse(()=>RendererFG.StreamSave(home,ini,false,adaptive,delegate{},ready.Identity));
            StreamRefuse(()=>RendererFG.StreamSave(home,ini,false,two,delegate{},preview.Identity));
            Check(!Directory.Exists(home),"no backup on stale plan");
            int checks=0;
            StreamRefuse(()=>RendererFG.StreamSave(home,ini,false,adaptive,delegate{
                if(++checks==2)throw new IOException("Just started");
            }));
            Check(checks==2&&RendererFG.StreamBackup(home)==null,"late start leaves no active backup");
            File.AppendAllText(ini,extra);
            StreamRefuse(()=>RendererFG.StreamSave(home,ini,false,adaptive,delegate{},preview.Identity));
            var fresh=new RendererFG.StreamPreview(root,before+extra,true,adaptive,false);
            Check(fresh.Identity!=preview.Identity,"unrelated edits invalidate preview");
            Action<bool> active=delegate(bool off){
                Check(!off,"enabled guard");
                StreamRefuse(()=>File.AppendAllText(ini,"racing edit"));
            };
            RendererFG.StreamSave(home,ini,false,adaptive,active,fresh.Identity);
            string backup=RendererFG.StreamBackup(home);
            var contents=File.ReadAllBytes(backup);
            Check(contents.SequenceEqual(System.Text.Encoding.UTF8.GetBytes(before+extra)),"flushed original");
            RendererFG.StreamSave(home,ini,false,adaptive,delegate{});
            Check(RendererFG.StreamBackup(home)==backup,"stable backup");
            byte[] saved=File.ReadAllBytes(ini);
            File.AppendAllText(backup,"damage");
            StreamRefuse(()=>RendererFG.StreamSave(home,ini,true,two,delegate{}));
            Check(saved.SequenceEqual(File.ReadAllBytes(ini)),"backup integrity");
            File.WriteAllBytes(backup,contents);
            File.WriteAllText(ini,System.Text.Encoding.UTF8.GetString(saved).Replace("frame_gen_type=0","frame_gen_type=3"));
            StreamRefuse(()=>RendererFG.StreamSave(home,ini,true,adaptive,delegate{}));
            File.WriteAllBytes(ini,saved);
            File.AppendAllText(ini,"keep=1\n");
            RendererFG.StreamSave(home,ini,true,two,off=>Check(off,"explicitly off rollback"));
            Check(RendererFG.StreamBackup(home)==null&&File.ReadAllBytes(ini).SequenceEqual(System.Text.Encoding.UTF8.GetBytes(before+extra+"keep=1\n")),"roundtrip plus unrelated changes");
            File.WriteAllBytes(backup,contents);
            RendererFG.StreamSave(home,ini,true,adaptive,delegate{});
            Check(RendererFG.StreamBackup(home)==null,"interrupted archive retry");
            Console.WriteLine("PASS Lichii Streamline plans, runtime sets, shared Auto Scale, late launch, locked save, retry, tamper and rollback");
            Console.WriteLine("PASS Lichii read-only preview, changed profile, settings drift, bounded fallback explanation and multiplier cap");
        }finally{Directory.Delete(root,true);}
    }
    static void InsightTests(){
        var start=new DateTime(2026,1,1,0,0,0,DateTimeKind.Utc);
        var lines=new List<string>();
        for(int i=0;i<45;i++){
            string stamp="["+start.AddSeconds(i).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss.fff",System.Globalization.CultureInfo.InvariantCulture)+"] ";
            lines.Add(stamp+"[GPU-PERF] sample="+i+" foreground=1 fg_actual_multiplier=4 fg_on=1 latency_state=fresh latency_gpu_ms=19 latency_sim_ms=6 gpu_pct=98 vram_total_bytes=100 vram_used_bytes=80");
            lines.Add(stamp+"[FLIP-METERING] window api=D3D12 factor=4x presents=300 meanMs="+(i%2==1?"4.00":"5.00"));
        }
        string log=String.Join("\n",lines);
        Func<string,Insights> parse=(value)=>Insights.Parse(new StringReader(value),start,start.AddSeconds(50),start,240);
        var unknown=Insights.Parse(new StringReader(log),start,start.AddSeconds(50),start);
        var lower=Insights.Parse(new StringReader(log),start,start.AddSeconds(50),start,165);
        Check(unknown.HitRate<0&&unknown.Limit=="Target unverified"&&lower.HitRate==100&&lower.Limit=="Near target","target-aware diagnosis");
        var report=parse(log);
        Check(report!=null&&report.Limit=="Likely GPU limit"&&report.Factor==4&&report.Batches>=25&&report.Vram==80&&
            Math.Abs(report.HitRate-50)<3&&report.ToMs-report.FromMs==30000,"focused meters and batch coverage");
        Check(parse(log.Replace("gpu_ms=19","gpu_ms=13").Replace("sim_ms=6","sim_ms=20").Replace("gpu_pct=98","gpu_pct=75")).Limit=="Simulation pressure","avoid GPU rule for simulation");
        Check(parse(log.Replace("sim_ms=6","sim_ms=18")).Limit=="Mixed load","mixed diagnosis");
        Check(parse(log.Replace("sample=21 foreground=1","sample=21 foreground=0"))==null,"focus loss splits evidence");
        Check(parse(log.Replace("sample=21 ","sample=21 menu=1 "))==null,"explicit menu splits focused preview");
        Check(parse(log.Replace("sample=21 ","sample=21 foreground=1 "))==null,"ambiguous focus flag splits preview");
        Check(parse(log.Replace("latency_state=fresh","latency_state=old"))==null,"stale telemetry");
        Check(parse(log.Replace("sample=17 foreground=1 fg_actual_multiplier=4","sample=17 foreground=1 fg_actual_multiplier=2"))==null,"generation switch splits evidence");
        Check(parse(log.Replace("presents=300","presents=15")).Batches==0,"unsupported batches");
        Check(Insights.Parse(new StringReader(log),start,start.AddMinutes(5),start)==null,"stale snapshot age");
        Check(parse(log.Replace("factor=4x","factor=4.5x")).Batches==0&&
            parse(log.Replace("meanMs=","factor=4x meanMs=")).Batches==0,"reject fractional or duplicate factors");
        var focus=lines.Where(x=>x.Contains("sample=")).ToArray();
        var batch=lines.First(x=>x.Contains("window")&&x.StartsWith(focus[30].Substring(0,25)));
        Check(parse(String.Join("\n",focus.Concat(Enumerable.Repeat(batch,9)))).Batches==1,"one stamp counts once");
        var different=batch.Replace("meanMs=5.00","meanMs=3.00");
        Check(different!=batch&&parse(String.Join("\n",focus.Concat(new[]{batch,different}))).Batches==0,"timestamp conflict");
        Check(parse(log.Replace("sample=21 ","sample=20 "))==null,"replayed sample");
        Check(parse(log.Replace("sample=21 ","sample=23 "))==null,"non-monotonic sample");
        Check(parse(String.Join("\n",lines.Where(x=>!x.Contains("sample=21 "))))==null,"missing focused sample");
        var lost=parse(log.Replace("sample=44 foreground=1","sample=44 foreground=0"));
        Check(!report.Interrupted&&lost!=null&&lost.Interrupted,"late focus break holds previous sample");
        Console.WriteLine("PASS Timing provider rejects fractional factors, replay and conflicting batches and marks interrupted focus");
        var src=String.Join("\n",Enumerable.Range(1,2500).Select(i=>i+","+(i*20)+",20,4,Ada,dlssg-getstate,NA,NA,NA,NA,NA"));
        Check(SessionChart.Parse(src.Split('\n'),report)!=null,"chart matches focused telemetry");
        report.Factor=2;Check(SessionChart.Parse(src.Split('\n'),report)==null,"unrelated graph withheld");
        Console.WriteLine("PASS • focused timing, limit evidence, presentation batches and chart alignment");
    }
    static void DashboardTests(){
        var lines=Enumerable.Range(1,1500).Select(i=>i+","+(i*20)+",20,4,Ada,dlssg-getstate,NA,NA,NA,NA,NA").ToArray();
        var good=SessionChart.Parse(lines);
        var interval=new Insights{FromMs=0,ToMs=30000,Factor=4,Batches=3};
        Check(good!=null&&good.MatchesWindow(interval)==true,"matching 30 second software sample windows");
        Func<Func<int,double>,SessionChart> shifted=clock=>SessionChart.Parse(lines.Select((row,index)=>{
            var fields=row.Split(',');
            fields[1]=clock(index+1).ToString("0.000",System.Globalization.CultureInfo.InvariantCulture);
            return String.Join(",",fields);
        }),interval);
        Check(shifted(n=>30000-(1500-n)*19.9)==null,"cumulative drift cannot reconstruct an aligned window");
        Check(shifted(n=>20*n+.1*Math.Min(n-1,1500-n))==null,"interior drift even with matching endpoints");
        var rounded=shifted(n=>20*n+(n%2)*.4);
        Check(rounded!=null&&rounded.MatchesWindow(interval)==true,"submillisecond rounding");
        interval.FromMs=1.3;
        Check(rounded.MatchesWindow(interval)==true,"first recorded frame anchors alignment");
        interval.FromMs=0;
        Console.WriteLine("PASS Frame evidence checks observed start, interior drift, cumulative drift and bounded rounding");
        interval.FromMs=75;
        Check(good.MatchesWindow(interval)==false,"shorter window cannot be treated as paired");
        interval.FromMs=0;interval.Factor=2;
        Check(good.MatchesWindow(interval)==false,"different cadence is not aligned");
        interval.Factor=4;interval.ToMs=Double.NaN;
        Check(!good.MatchesWindow(interval).HasValue&&!new SessionChart().MatchesWindow(null).HasValue,
            "absent timing boundaries remain unknown");
        Check(good!=null&&good.Real==50&&good.Estimated==200&&good.Tail==20&&good.Low==50&&good.Mode.StartsWith("4×"),"timing preview");
        string single=String.Join("\n",lines).Replace("4,Ada","1,Ada");
        var off=SessionChart.Parse(single.Split('\n'));
        Check(off.Estimated==off.Real&&off.Mode=="1× sample","unmultiplied menu sample does not establish FG off");
        lines[720]=lines[720].Replace("4,Ada","1,Ada");
        Check(SessionChart.Parse(lines).Mode.Contains("Mixed"),"mixed FG");
        lines[750]="bad";
        Check(SessionChart.Parse(lines)==null,"ignore discontinuous preview");
        Check(Deck.SearchMatches("Performance · FINAL FANTASY VII REBIRTH","performance ffvii")&&Deck.SearchMatches("007 First Light","firstlight")&&!Deck.SearchMatches("Settings","007"),"quick find");
        Check(Deck.SearchMatches("Session report   ·   007 First Light","spikes 007")&&
            Deck.SearchMatches("Performance   ·   007 First Light","fps 007")&&!Deck.SearchMatches("Session report   ·   007 First Light","fps"),"page aliases");
        Console.WriteLine("PASS • dashboard timing, incomplete data, mixed frame generation, aliases and search");
    }
    [STAThread] public static void Main(string[] args){
        if(args.Length==1&&(args[0]=="--status"||args[0]=="--exit-if-idle")){Deck.Main();return;}
        try{RunAll(args);Console.WriteLine("All test groups completed.");}
        catch(Exception ex){Console.Error.WriteLine(ex);Environment.ExitCode=1;}
    }
    static void RunAll(string[] args){
        if(args.Length==1&&args[0]=="--index-cost"){IndexFixture(true);return;}
        if(args.Length==1&&args[0]=="--lichii-ports"){
            LichiiStockTests.Run();
            LichiiPortTests.Run(Hardware.Classify("NVIDIA GeForce RTX 3080"));
            return;
        }
        if(args.Length==1&&args[0]=="--lichii"){RendererTests();return;}
        if(args.Length==1&&args[0]=="--probe-cost"){PlayProbeTests.Costs();return;}
        if(args.Length==1&&args[0]=="--preview-cost"){SessionHistoryTests.PreviewCosts();return;}
        if(args.Length==1&&args[0]=="--scaling"){ScalingTests.Run();return;}
        Deck.TestCoverage();
        if(args.Length==1&&args[0]=="--coverage")return;
        PerformanceJournalTests.Run();
        Deck.TestPlay();
        PlayProbeTests.Run();
        if(args.Length==1&&args[0]=="--session-progress"){LongshotTests.Run();return;}
        if(args.Length==1&&args[0]=="--timing-evidence"){SessionHistoryTests.Run();return;}
        if(args.Length==1&&args[0]=="--play-home")return;
        if(args.Length==1&&args[0]=="--capture-series"){FrameReportTests.Run();LauncherPlayTests.Run();return;}
        ProfileSurveyTests.Run();
        if(args.Length==1&&args[0]=="--surveys"){LongshotTests.Run();return;}
        IndexFixture(false);
        HealthRepairTests.Run();
        if(args.Length==1&&args[0]=="--repairs")return;
        HardwareTests.Run();DisplayTests.Run();TrialOutputTests.Run();LongshotTests.Run();LongshotCarryoverTests.Run();GamePlayTests.Run();CaptureTests.Run();GameArtTests.Run();LauncherPlayTests.Run();FrameReportTests.Run();
        Hardware.Current=Hardware.Classify("NVIDIA GeForce RTX 3080");
        MonitorHealthTests.Run();
        RecompTests.Run();ScalingTests.Run();global::RendererTests.Run();LauncherIndexTests.Run();DiscoveryTests.Run();WatchGuideTests.Run();PostPlayTests.Run();SettingsSweepTests.Run();PlayGuardTests.Run();InsightTests();SessionHistoryTests.Run();DashboardTests();
        RendererTests();
        GraphicsTests();
        AmpereTests();LiveTests();
        QualityTests();
        AutoTests();
        string settings="{\n  \"overlay\": {\n    \"showOverlay\": true, // keep this comment\n    \"overlayGraph\": true\n  }\n}";
        string tuned=Neural.Tune(settings,true);
        Check(tuned.Contains("\"showOverlay\": false")&&tuned.Contains("\"menuFirstLaunchShown\": true")&&
            tuned.Contains("// keep this comment")&&Neural.Setting(tuned,"dlssSrPreset","missing")=="k"&&Neural.Tune(tuned,true)==tuned,"quiet launch");
        string custom=tuned.Replace("\"k\"","\"m\"");
        Check(Neural.Tune(custom,true)==custom,"user model");
        Check(!Neural.Eligible(new Game{Deferred=true,HasEncore=true})&&!Neural.Eligible(new Game{Blocked=true,HasEncore=true}),"NR guards");
        var live=new Live{frameGeneration=new Live.Feature{state="active"},superResolution=new Live.Feature{state="active"},neuralRendering=new Live.Feature{state="unavailable"}};
        Check(Compare.Mode(live)==null,"unavailable NR");
        live.neuralRendering.state="active";Check(Compare.Mode(live)==true,"live NR");
        live.neuralRendering.state="off";Check(Compare.Mode(live)==false,"off NR");
        string data=string.Join("\n",Enumerable.Range(1,3000).Select(x=>x+","+(x*10)+",10,3,Ada,dlssg-getstate,NA,NA,NA,NA,NA"));
        var measured=Compare.Sample(new StringReader(data),240,"1440p");
        Check(measured.Render==100&&measured.Output==300,"dynamic CSV");
        Check(Compare.Sample(new StringReader(data.Replace("\n2000,","\n2002,")),240,"1440p")==null,"gap");
        var history=new List<double>();Compare.Sample(new StringReader(data),0,"",history);
        Check(history.Count==1&&history[0]==100,"playback summary");
        var candidate=Sample(3,240,10.5);candidate.Size="1440p";candidate.GPU="Encore";
        Check(Compare.Worth(measured,candidate),"small NR cost");
        candidate.Low=30;Check(!Compare.Worth(measured,candidate),"pacing penalty");
        candidate.Low=95;candidate.Hz=120;Check(!Compare.Worth(measured,candidate),"changed target");
        candidate.Hz=240;candidate.Render=78;Check(!Compare.Worth(measured,candidate),"high NR cost");
        Console.WriteLine("PASS • NR state, quiet setup, custom SR choices, timing, missing frames and comparison thresholds");
        Check(Game.DiskFault(new IOException("crc",unchecked((int)0x80070017)))&&
            Game.DiskFault(new IOException("io",unchecked((int)0x8007045d)))&&!Game.DiskFault(new FileNotFoundException()),"disk fault stop");
        Check(Encore.Supported("2272250","2.14.16","310.9.16")&&Encore.Supported("3768760","2.12.128","310.7.128"),"reviewed pairs");
        Check(!Encore.Supported("2272250","2.12.128","310.7.128")&&!Encore.Supported("2272250","2.14.16","310.99.0")&&
            !Encore.Supported("2272250","1.3.3","310.9.16"),"unknown pairs");
        var status=new Live{superResolution=new Live.Feature{render=new[]{1280,800},output=new[]{1280,800}}};
        Check(status.Guidance(null).Contains("outputting 800p"),"low display resolution");
        status.superResolution.output=new[]{2560,1440};
        Check(status.Guidance(null).Contains("upscaling")&&status.Resolution().Contains("1440"),"internal resolution");
        Console.WriteLine("PASS • runtime pair checks and render vs output");
        var rows=new List<TrialResult>{Sample(1,239,10)};
        Check(TrialResult.Pick(rows)==null,"requires comparison");
        rows.Add(Sample(2,239,11));rows.Add(Sample(3,239,12));rows.Add(Sample(4,239,14));
        Check(TrialResult.Pick(rows).Mode==3&&TrialResult.Reject(rows[0],rows[3])!="","reject high generation with low real FPS");
        rows[2].GPU="Other";
        Check(TrialResult.Pick(rows).Mode==2,"reject different card");
        rows[1].Size="1280x720";rows[3].Hz=60;
        Check(TrialResult.Pick(rows)==null,"reject display changes");
        Check(TrialResult.Pick(new List<TrialResult>{Sample(1,60,12),Sample(2,60,13)}).Mode==1,"avoid excess at low refresh");
        var spike=TrialResult.Measure(Enumerable.Repeat(10d,3000).Concat(Enumerable.Repeat(90d,40)).ToList(),4,239,"Test GPU","2560x1440");
        Check(spike.Tail==90&&spike.Low<12&&TrialResult.Reject(rows[0],spike)!="","spikes and lows");
        Console.WriteLine("PASS • stutter rejection, matching hardware, display cap, score and baseline");
        string scratch=Path.GetFullPath("bench-fixture-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(scratch);
        try{
            string log=Path.Combine(scratch,"sample.txt");
            File.WriteAllText(log,Header);
            var r=new FrameReader(log,"Cyberpunk2077.exe",2,239);r.Poll();Check(!r.Ready,"reject stale session");
            File.AppendAllText(log,Header.Replace("Cyberpunk2077.exe","another.exe"));r.Poll();Check(!r.Ready,"ignore other game");
            File.AppendAllText(log,Header+"1 23");r.Poll();Check(r.Ready&&r.Pid==22288,"active session");
            File.AppendAllText(log," 23 - - -\n");r.Poll();r.Arm();
            r.Line(Row(1,12,2));r.Line(Row(3,12,2));Check(!r.Recording,"missing frames");
            r.Arm();r.Line("# context from frame 4: fg x2 1920x1080 route ours");Check(!r.Recording,"resolution change");
            r.Arm();for(int i=0;i<200;i++)r.Line(Row(i,12,3));
            Check(!r.Recording&&r.Problem.Contains("Expected"),"wrong multiplier");
            var auto=new FrameReader(log,"Cyberpunk2077.exe",5,240);
            auto.Line(Header.Split('\n')[0]);auto.Line(Header.Split('\n')[1]);auto.Arm();
            for(int i=1;i<=3200;i++)auto.Line(Row(i,10,i<=1700?2:3));
            Check(auto.Result.MinFactor==2&&auto.Result.MaxFactor==3&&Math.Abs(auto.Result.Output-250)<.01,"weighted adaptive output");
            auto.Arm();for(int i=1;i<=3200;i++)auto.Line(Row(i,10,4));
            Check(TrialResult.Reject(Sample(1,240,10),auto.Result)=="No variation seen","fixed multiplier is not dynamic");
            Console.WriteLine("PASS • stale sessions, incomplete rows, missing frames, display changes, variable and fixed counts");
        }finally{Directory.Delete(scratch,true);}
        if(args.Length==0)return;
        scratch=Path.GetFullPath("bench-game-"+Guid.NewGuid().ToString("N"));
        try{
            string bin=Path.Combine(scratch,@"Cyberpunk 2077\bin\x64");Directory.CreateDirectory(bin);
            foreach(string f in new[]{"Cyberpunk2077.exe","nvngx_dlssg.dll","sl.dlss_g.dll"})File.WriteAllText(Path.Combine(bin,f),"fixture");
            var g=Game.Find(scratch).Single();g.AppId=g.Info.Id="1091500";g.Info.Type="Game";g.Info.Tags.Add(2);g.Info.OfflineEvidence=true;
            Package.Install(g,args[0],2);g.Inspect();
            var run=new TuneRun(g,239);
            int[] dt={10,11,12,14};
            for(int i=1;i<=4;i++){
                run.Next();Check(Package.Verify(g)==-i&&Package.Original(g)==2,"trial config");
                Feed(run.Reader,i,dt[i-1]);run.Record();
            }
            Check(run.Finish().Mode==3&&Package.Verify(g)==3&&Package.UndoValue(g)==2,"apply best");
            BenchHistory.Save(scratch,g,run.Rows);Check(TrialResult.Pick(BenchHistory.Load(scratch,g)).Mode==3,"history");
            Package.Change(g,3,2,true);g.Inspect();
            var another=new TuneRun(g,60);another.Next();
            Feed(another.Reader,1,12);another.Record();another.Next();Feed(another.Reader,2,13);another.Record();
            Check(another.Finish().Mode==1&&Package.Verify(g)==1,"apply Off");
            g.Inspect();Check(g.CanChange&&g.Previous==2,"undo Off");
            var original=File.ReadAllBytes(g.At("dlssg_sm86.ini"));
            var interrupted=new TuneRun(g,239);interrupted.Next();g.Inspect();
            Check(g.Current==-1&&!g.CanChange,"lock interrupted trial");
            new TuneRun(g,239).Restore();
            Check(original.SequenceEqual(File.ReadAllBytes(g.At("dlssg_sm86.ini")))&&Package.UndoValue(g)==2,"recover exact original");
            Package.Change(g,1,5,false);
            Check(Package.Verify(g)==5&&File.ReadAllText(g.At("dlssg_sm86.ini")).Contains("MaxGeneratedFrames=0"),"follow game");
            Package.Stage(g,5,5,1);Package.Stage(g,-1,5,0);Check(Package.Verify(g)==5,"restore game mode");
            Package.Change(g,5,1,true);g.Inspect();
            string copy=Path.Combine(scratch,"settings.xml");
            if(args.Length>1)File.Copy(args[1],copy);
            else File.WriteAllText(copy,"<Settings><GameProfiles><Profile><Title>Default</Title><FrameGeneration>Off</FrameGeneration><LSFG3Target>144</LSFG3Target><LSFG3Mode1>FIXED</LSFG3Mode1><AutoScale>false</AutoScale><ScalingType>Off</ScalingType></Profile></GameProfiles></Settings>");
            var saved=File.ReadAllBytes(copy);
            var ls=new Lossless(copy);
            var fallback=new Game{Root=bin,Exe=g.Exe,Name="Example",AppId="1234"};
            fallback.Info.Id=fallback.AppId;fallback.Info.Type="Game";
            Check(Router.Choose(scratch,fallback,ls)==Route.Adaptive,"external route");
            fallback.Blocked=true;Check(Router.Choose(scratch,fallback,ls)==Route.Skip,"protected route");
            fallback.Blocked=false;fallback.Deferred=true;Check(Router.Choose(scratch,fallback,ls)==Route.Skip,"excluded drive");
            fallback.Deferred=false;AutoInstall.Hold(scratch,fallback,true);
            Check(Router.Choose(scratch,fallback,ls)==Route.Keep,"respect manual choice");
            AutoInstall.Hold(scratch,fallback,false);
            Check(Router.Choose(scratch,fallback,ls)==Route.Adaptive,"resume auto");
            Check(!ls.Enabled(g)&&Lossless.Nominal(239)==240,"default target");
            ls.Edit(g,g.Exe,240,false);
            Check(ls.Enabled(g)&&ls.OwnedPath(g)==g.Exe&&ls.OwnedTarget(g)==240&&ls.Status(g).Contains("240 FPS"),"auto scale profile");
            if(!Lossless.Running("LosslessScaling")){
                ls.Save();
                Check(File.ReadAllBytes(Directory.GetFiles(scratch,"*.bak").Single()).SequenceEqual(saved),"backup");
                ls=new Lossless(copy);
                Check(ls.Enabled(g)&&ls.OwnedPath(g)==g.Exe,"saved profile");
            }
            ls.Edit(g,g.Exe,240,true);
            Check(!ls.Enabled(g)&&ls.OwnedPath(g)==null,"remove profile");
            Console.WriteLine("PASS • Game mode, 239 to 240, LSFG profile, removal");
            Console.WriteLine("PASS • full trial cycle, winner, history, undo, Off, interruption recovery");
        }finally{if(Directory.Exists(scratch))Directory.Delete(scratch,true);}
    }
}
