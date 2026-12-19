using System;
using System.Linq;
using System.IO;
using System.Collections.Generic;

// Compile as /main:BenchTests alongside the app sources. The test never launches a game.
class BenchTests {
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
        Check(ls.Contains("frame_gen_type=0")&&ls.Contains("frame_gen_target_rate=240")&&RendererFG.Undo(false,li,ls+"keep=1")==li+"keep=1","Lichii restore after unrelated edits");
        foreach(var bad in new[]{li+"frame_gen=true",li.Replace("type=2","type=99"),li+"FRAME_GEN=false"}){
            bool refused=false;try{RendererFG.Tune(false,bad);}catch(IOException){refused=true;}Check(refused,"reject ambiguous FG config");
        }
        bool conflict=false;try{RendererFG.Undo(false,li,ls.Replace("type=0","type=1"));}catch(IOException){conflict=true;}Check(conflict,"preserve manual FG edit");
        string report="Frame generation (LSFG up to 4x towards 240 FPS) generating: 60 game FPS + 178 generated";
        Check(RendererFG.Generating(RendererFG.Activity(report))&&!RendererFG.Generating(RendererFG.Activity(report.Replace("178","0")))&&
            !RendererFG.Generating(RendererFG.Activity(report+"\nFrame generation (LSFG) idle"))&&!RendererFG.Generating(RendererFG.Activity(ls)),"generation evidence");
        Console.WriteLine("PASS • launcher profiles, scoped rollback, confirmed generation, menu matches and 8-second slowdown guard");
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
        var src=String.Join("\n",Enumerable.Range(1,2500).Select(i=>i+","+(i*20)+",20,4,Ada,dlssg-getstate,NA,NA,NA,NA,NA"));
        Check(SessionChart.Parse(src.Split('\n'),report)!=null,"chart matches focused telemetry");
        report.Factor=2;Check(SessionChart.Parse(src.Split('\n'),report)==null,"unrelated graph withheld");
        Console.WriteLine("PASS • focused timing, limit evidence, presentation batches and chart alignment");
    }
    static void DashboardTests(){
        var lines=Enumerable.Range(1,1500).Select(i=>i+","+(i*20)+",20,4,Ada,dlssg-getstate,NA,NA,NA,NA,NA").ToArray();
        var good=SessionChart.Parse(lines);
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
        HardwareTests.Run();DisplayTests.Run();TrialOutputTests.Run();LongshotTests.Run();GamePlayTests.Run();CaptureTests.Run();GameArtTests.Run();LauncherPlayTests.Run();FrameReportTests.Run();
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
