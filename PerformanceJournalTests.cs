using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;

static class PerformanceJournalTests {
    static void Check(bool value,string why){if(!value)throw new Exception("Session journal: "+why);}
    static void Reject(Action action,string why){
        try{action();}
        catch(IOException){return;}
        throw new Exception("Accepted "+why);
    }
    static Hardware GPU(string version="32.0.15.0"){
        return Hardware.Classify("NVIDIA GeForce RTX 3080").WithDriver(@"PCI\VEN_10DE&DEV_2206\sample",version);
    }
    static DisplayTarget Display(string monitor="monitor"){
        return new DisplayTarget("device","NVIDIA GeForce RTX 3080",2560,1440,240,monitor);
    }
    static readonly DateTime Start=new DateTime(2026,1,1,10,0,0,DateTimeKind.Utc);
    static long Seconds(DateTime now){return (long)(now-new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc)).TotalSeconds;}
    static void CounterTest(){
        var status=new RendererFG.Status{pid=10,processBirth=Start.ToFileTimeUtc(),followGame=true,mode="follow",
            fpsOutputSource=4,realFpsMilli=59400,dlssFpsMilli=237600,appliedMultiplier=4,actualFramesPresented=4,
            appliedFrameGenerationOn=true,activeFrameGeneration="dlss",requestRevision=2,appliedRevision=2,
            fpsSampleAgeMs=100,heartbeat=Seconds(Start)+100};
        var now=Start.AddSeconds(100);
        Func<PerformancePoint> read=()=>PerformancePoint.LongshotPoint(status,10,Start.ToFileTimeUtc(),now,"build","profile",GPU(),Display());
        var journal=new PerformanceJournal();
        var s=new PlaySession{Run="run1",Key=PlayShelf.LongshotKey,Started=Start,Point=read()};
        Check(s.Point!=null&&s.Point.Output==237.6&&journal.Add(s,now),"MFG counters");
        DateTime sampled;
        Check(RendererFG.SampleTime(status,status.processBirth,now.AddSeconds(4),out sampled)&&sampled==now.AddMilliseconds(-100),"actual counter time");
        Check(!RendererFG.SampleTime(status,status.processBirth,now.AddSeconds(9),out sampled),"stale Play headline");
        Check(!journal.Add(s,now.AddSeconds(15)),"heartbeat counted twice");
        for(int i=0;i<2;i++){
            status.heartbeat+=5;now=now.AddSeconds(5);s.Point=read();
            Check(journal.Add(s,now),"independent observation");
        }
        Check(!journal.Runs.Single().Eligible,"old process with short observation set");
        Check(journal.ForLaunch(s).Progress.Contains("10 of 60 s")&&!journal.ForLaunch(s).Progress.Contains("of 3"),
            "three readings still need a minute");
        now=now.AddSeconds(50);status.heartbeat+=50;s.Point=read();
        Check(journal.Add(s,now)&&journal.Runs.Single().Eligible,"one minute of observations");
        var older=PerformanceRun.Parse(journal.Runs.Single().Row());
        older.Output=300;
        var conflict=PerformanceRun.Parse(older.Row());
        Check(!conflict.Eligible&&conflict.Hint(null).Contains("Excluded")&&journal.Runs.Single().Eligible,
            "impossible historical means remain readable but never provide a baseline");
        Check(RendererFG.Status.Plausible(60,240.05,4)&&!RendererFG.Status.Plausible(60,240.051,4),
            "counter tolerance is limited to half a displayed tenth");
        var key=s.Point.Scope;
        Check(key!=PerformancePoint.LongshotPoint(status,10,status.processBirth,now,"build","profile",GPU("32.0.16.1"),Display()).Scope,"driver");
        Check(key!=PerformancePoint.LongshotPoint(status,10,status.processBirth,now,"build","profile",GPU(),Display("other")).Scope,"monitor");
        Check(key!=PerformancePoint.LongshotPoint(status,10,status.processBirth,now,"build","new profile",GPU(),Display()).Scope,"profile");
        Check(PerformancePoint.LongshotPoint(status,10,status.processBirth,now,"build","profile",Hardware.Classify(),Display())==null,"unknown GPU");
        status.requestRevision=3;Check(read()==null,"pending");
        status.appliedRevision=3;status.processBirth++;Check(read()==null,"reused PID");status.processBirth--;
        status.actualFramesPresented=2;Check(read()==null,"presentation mismatch");
        status.actualFramesPresented=4;status.dlssFpsMilli=300000;Check(read()==null,"impossible output rejected in history");
        status.dlssFpsMilli=237600;
        status.actualFramesPresented=4;status.fpsSampleAgeMs=null;Check(read()==null,"missing counter age");
        status.fpsSampleAgeMs=90;status.heartbeat-=10;Check(read()==null,"stale heartbeat");
        const string graphics="[\"system/graphics\"]\nfg=4\n";
        Check(Longshot.GraphicsSection(graphics+"[\"system/audio\"]\nlevel=50\n")==Longshot.GraphicsSection(graphics),"unrelated settings");
        Check(Longshot.GraphicsSection(graphics+graphics)=="","ambiguous profile");
        s.ChangedProfile=true;s.Point=null;
        Check(journal.Add(s,now)&&journal.Runs.Single().Mixed&&!journal.Add(s,now),"late display change without new counter");
        Console.WriteLine("PASS Sessions Longshot counter identity, hardware and profile scope, duplicate samples, expiry and minimum observation span");
    }
    static void WindowTest(string home){
        var state=new Live{state="running",api="d3d12",process=new Live.Owner{executable="demo.exe",id=27,startedAt=Start.ToString("o")},
            superResolution=new Live.Feature{state="active",preset="K",render=new[]{1280,720},output=new[]{2560,1440},dll="1"},
            frameGeneration=new Live.Feature{state="active",mode="dynamic",dll="2",multiplier=4},
            neuralRendering=new Live.Feature{state="off",dll="3"}};
        var g=new Game{Root=home,Dir=home,Exe=Path.Combine(home,"demo.exe")};
        string dir=Directory.CreateDirectory(Path.Combine(home,"rtx-encore-logs")).FullName;
        string path=Path.Combine(dir,"rtx-encore-status.json");
        using(var f=File.Create(path))new DataContractJsonSerializer(typeof(Live)).WriteObject(f,state);
        File.SetLastWriteTimeUtc(path,Start);
        var now=Start.AddMinutes(2);
        var p=new TimingPreview{State=Live.Read(g),StableStatus=true,Running=true,Target=240,
            Scene=new Insights{End=now.AddSeconds(-2),Samples=29,Factor=4,Batches=14,BatchFps=241,Target=240,HitRate=82},
            Chart=new SessionChart{Min=4,Max=4,Real=61,Tail=24}};
        Func<PerformancePoint> read=()=>PerformancePoint.Encore(p,TrialOutput.From(GPU(),Display(),p.State),now);
        var point=read();Check(point!=null&&point.Tail==24,"Encore window");
        bool held;
        Check(p.DashboardIssue(now,out held)==null&&!held&&p.DashboardIssue(now.AddSeconds(10),out held)==null&&held,
            "valid historical dashboard sample");
        Action unavailable=delegate{
            Check(p.DashboardIssue(now,out held)!=null&&!held&&p.DashboardIssue(now.AddSeconds(10),out held)!=null&&!held,
                "age cannot promote an invalid sample");
        };
        var matching=Live.Read(g);
        Check(matching.SameStatus(p.State),"equal graphics snapshot");
        matching.superResolution.render[1]++;
        Check(!matching.SameStatus(p.State),"status dimensions changed");
        matching=Live.Read(g);matching.neuralRendering.state="active";
        Check(!matching.SameStatus(p.State),"NR changed at identical file time");
        matching=Live.Read(g);matching.frameGeneration.multiplier=2;
        Check(!matching.SameStatus(p.State),"FG changed at identical file time");
        var chart=p.Chart;p.Chart=null;Check(read()==null,"no paired timing");unavailable();p.Chart=chart;
        p.State.frameGeneration.multiplier=2;Check(read()==null,"counter and status mismatch");unavailable();p.State.frameGeneration.multiplier=4;
        p.Scene.Gpu=20;p.Scene.Sim=6;p.Scene.Util=94;
        Check(read().Pressure==TimingPressure.Gpu,"GPU budget evidence");
        p.Scene.Sim=20;Check(read().Pressure==TimingPressure.Both,"mixed pressure");
        p.Scene.Gpu=12;p.Scene.Util=70;Check(read().Pressure==TimingPressure.Simulation,"simulation budget evidence");
        p.CsvOnly=true;Check(read()==null,"CSV only");p.CsvOnly=false;
        p.StableStatus=false;Check(read()==null,"status changed during preview");p.StableStatus=true;
        p.Chart.Min=3;Check(read()==null,"mixed multiplier");p.Chart.Min=4;
        p.State.smoothMotion=new Live.Feature{state="active"};Check(read()==null,"second generator");unavailable();p.State.smoothMotion=null;
        Console.WriteLine("PASS dashboard held sample preserves pairing, multiplier and generator checks beyond ten seconds");
        p.Scene.Batches=4;Check(read()==null,"too few presentations");p.Scene.Batches=14;
        p.Scene.End=now.AddSeconds(-20);Check(read()==null,"old data");p.Scene.End=now;
        p.State.superResolution.preset="A";Check(point.Scope!=read().Scope,"preset isolation");
        p.State.neuralRendering.state="active";Check(point.Scope!=read().Scope,"NR isolation");
        File.SetLastWriteTimeUtc(path,Start.AddDays(-1));p.State=Live.Read(g);Check(read()==null,"prior status");
        var prior=new PlaySession{Point=new PerformancePoint{At=now.AddSeconds(-42),Scope=point.Scope,Factor=4,Target=240},Checked=now.AddSeconds(-40)};
        prior.ConfirmProfile(null,prior.Checked);Check(prior.Point==null,"initial probe");
        var middle=new PlaySession{Point=new PerformancePoint{At=now.AddSeconds(-22),Scope=point.Scope,Factor=4,Target=240},Checked=now.AddSeconds(-20)};
        middle.ConfirmProfile(prior,middle.Checked);Check(middle.Point==null,"short profile");
        var end=new PlaySession{Point=point,Checked=now};
        end.ConfirmProfile(middle,now);Check(end.Point==point,"observed profile over window");
        end.ConfirmProfile(prior,now);Check(end.Point==null,"sampling gap");
        var changed=new PlaySession{Point=new PerformancePoint{At=now,Scope=TrialOutput.Digest("changed"),Factor=4,Target=240}};
        changed.ConfirmProfile(middle,now);
        Check(changed.Point==null&&changed.ChangedProfile,"mid-window change blocks comparison");
        var gap=new PlaySession();
        gap.ContinueRun(middle);gap.Checked=now.AddSeconds(20);
        var resumed=new PlaySession{Point=point};
        resumed.ConfirmProfile(gap,now.AddSeconds(40));
        Check(!resumed.ChangedProfile&&resumed.Point==null&&resumed.ProfileSince==now.AddSeconds(40),"gap resets continuous observation");
        var book=new PerformanceJournal();
        string title=TrialOutput.Digest("early switch");
        for(int i=1;i<=6;i++){
            var step=Fixture(title,0,i,230);
            step.ContinueRun(changed);
            step.Checked=now.AddSeconds(i*20);step.Point.At=step.Checked;step.Point.Scope=TrialOutput.Digest("changed");
            Check(step.Point.At>=step.Started&&step.Point.Valid(),"valid normal observation time and values");
            Check(step.ChangedProfile,"mixed before first accepted row stays mixed across ticks");
            step.ConfirmProfile(changed,step.Checked);
            Check(step.Point==null&&!book.Add(step,step.Checked),"later stable spans do not revive a mixed launch");
            changed=step;
        }
        Check(!book.Runs.Any(),"no journal row for early switch");
        var clean=Fixture(title,1,0,230);
        clean.Checked=clean.Point.At;
        Check(book.Add(clean,clean.Checked)&&book.Runs.Count()==1,"a later launch starts clean");
        Console.WriteLine("PASS profile changes before the first archived window survive later steady samples and read gaps");
        Console.WriteLine("PASS Sessions Encore measured windows, profile continuity, mixed multiplier and stale status isolation");
    }
    internal static PlaySession Fixture(string key,int launch,int index,double output){
        var start=Start.AddHours(launch);
        return new PlaySession{Started=start,Run="launch"+launch,Key=key,Build=TrialOutput.Digest("v1"),
            Point=new PerformancePoint{Scope=TrialOutput.Digest("test"),At=start.AddSeconds(60+30*index),
                Base=output/4,Output=output,Tail=20,Target=240,Factor=4,Hit=70}};
    }
    static void History(string home){
        string key=TrialOutput.Digest("sample game");
        var book=new PerformanceJournal();book.Load(home);
        Func<PlaySession,bool> add=s=>book.Add(s,s.Point.At);
        for(int i=0;i<3;i++){
            Check(add(Fixture(key,0,i,240)),"first session");
            var overlap=Fixture(key,0,i,180);overlap.Point.At=overlap.Point.At.AddSeconds(5);
            Check(!add(overlap),"overlapping window");
        }
        for(int i=0;i<3;i++)Check(add(Fixture(key,1,i,216)),"second session");
        var second=book.Runs.First();var first=book.Previous(second);
        Check(first!=null&&first.Output==240&&second.Hint(first).Contains("Lower rate"),"10% lower output");
        var hit=PerformanceRun.Parse(second.Row());
        hit.Output=first.Output;hit.Base=first.Base;hit.Hit-=16;
        Check(hit.Hint(first).Contains("Hit rate fell 16"),"sustained hit-rate loss");
        for(int i=0;i<3;i++){
            var changed=Fixture(key,2,i,230);changed.Build=TrialOutput.Digest("new build");
            Check(add(changed),"new build");
        }
        Check(book.Previous(book.Runs.First())==null,"version change");
        var updated=book.Runs.First();
        Check(book.ComparisonHint(updated,null).Contains("different build"),"hashed context is not attributed to a particular setting");
        var variant=PerformanceRun.Parse(updated.Row());
        variant.Factor=2;
        Check(book.ComparisonHint(variant,null).Contains("4× multiplier"),"previous multiplier");
        variant.Target=144;
        Check(book.ComparisonHint(variant,null).Contains("240 FPS target"),"previous refresh target");
        variant.GameKey=TrialOutput.Digest("other game");
        Check(book.ComparisonHint(variant,null)==variant.Hint(null),"no comparison across games");
        Console.WriteLine("PASS Sessions explains scope, multiplier and target differences without comparing incompatible launches");
        var mixed=Fixture(key,2,4,180);
        Check(add(mixed)&&book.Runs.First().Mixed&&!book.Runs.First().Eligible,"mid-session change");
        for(int i=0;i<3;i++){
            var pacing=Fixture(key,3,i,240);pacing.Point.Tail=34;pacing.Point.Pressure=TimingPressure.Gpu;add(pacing);
            if(i<2)Check(book.Runs.First().PressureHint()=="","no premature diagnosis");
        }
        var last=book.Runs.First();
        Check(book.Previous(last)==second&&last.Hint(second).Contains("Slower worst"),"nearest eligible earlier launch");
        Check(last.PressureHint().Contains("Likely GPU limit")&&last.PressureHint().Contains("3 of 3"),"sustained GPU pressure");
        string path=Path.Combine(home,"performance-v1.txt");
        Check(!File.Exists(path),"memory only default");
        book.Save(home,true);
        var saved=File.ReadAllText(path);
        Check(!saved.Contains("sample game")&&!saved.Contains("launch")&&!saved.Contains(home),"no names or paths");
        var next=new PerformanceJournal();next.Load(home);
        var disarmed=new PerformanceJournal();
        Reject(()=>disarmed.Load(home,false),"unexpected opt-in after forgetting");
        Check(!disarmed.Persistent&&!disarmed.Runs.Any(),"no resurrection");
        Check(next.Persistent&&next.Runs.Count()==4&&next.Previous(next.Runs.First()).Output==216,"reload");
        Check(next.Runs.First().PressureHint()==last.PressureHint(),"pressure retained");
        for(int i=3;i<6;i++)add(Fixture(key,3,i,200));
        Check(last.PressureHint()=="","no majority");
        next.Clear();
        using(File.Open(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
            Reject(()=>next.Save(home,true),"writer lock");
        Check(File.ReadAllText(path)==saved,"locked cache preserved");
        File.AppendAllText(path,"invalid");
        Reject(()=>next.Save(home,true),"external modification");
        Check(File.ReadAllText(path)==saved+"invalid","external change retained");
        File.WriteAllText(path,saved);book.Save(home,false);
        Check(!book.Persistent&&!book.Runs.Any()&&!File.ReadAllText(path).Contains(key),"remove opt-in and summaries");
        book=new PerformanceJournal();book.Load(home,false);
        book.Save(home,true);Check(book.Persistent&&!File.ReadAllText(path).Contains(key),"opt back in after a restart");
        File.WriteAllText(path,saved.Replace("\nend","\n"+saved.Split('\n')[1]+"\nend"));
        Reject(()=>new PerformanceJournal().Load(home),"duplicate launch");
        File.WriteAllText(path,saved.Replace(" 240 4 "," 240 9 "));
        Reject(()=>new PerformanceJournal().Load(home),"invalid factor");
        File.WriteAllText(path,saved.Replace(" 3 0 0\n"," 3 1 0\n"));
        Reject(()=>new PerformanceJournal().Load(home),"pressure counts exceed samples");
        File.WriteAllText(path,saved.Substring(0,saved.Length-4));
        Reject(()=>new PerformanceJournal().Load(home),"incomplete save");
        for(int i=0;i<70;i++)add(Fixture(key,i,1,200));
        Check(book.Runs.Count()==64&&book.Runs.Last().Started==Start.AddHours(6),"bounded archive");
        Console.WriteLine("PASS Sessions cross-launch baseline, timing regressions, build change, retention, opt-out, archive limits and competing edits");
    }
    static void EvidenceContract(){
        var now=DateTime.UtcNow;
        foreach(bool counter in new[]{false,true}){
            var run=new PerformanceRun{Started=now.AddMinutes(-3),First=now.AddMinutes(-2),Last=now.AddMinutes(-1),
                Counter=counter,Tail=counter?0:18,Factor=4,Count=3,Target=240,Hit=85,Base=59.7,Output=238.8};
            Action<SessionQuality,string> verify=(expected,label)=>{
                var report=new CheckReport(run,now).Text;
                bool ready=expected==SessionQuality.Ready;
                Check(run.Quality(now)==expected&&run.Eligible==ready,label+" eligibility");
                Check(report.Contains("Mean game rate")==ready&&report.Contains("Generated FPS, display output and latency"),
                    label+" redaction and uncertainty");
                Check(run.Hint(null).Contains("Baseline recorded")==ready,label+" card guidance");
            };
            Check(run.Source.Spacing==(counter?5:30)&&new CheckReport(run,now).Text.Contains(run.Source.Label),"source identity");
            verify(SessionQuality.Ready,"exact observation boundary");
            run.Mixed=true; verify(SessionQuality.Changed,"changed profile"); run.Mixed=false;
            run.Last=now.AddHours(1); verify(SessionQuality.Invalid,"clock rollback");
            run.Last=now.AddMinutes(-1);
            run.Count=2; verify(SessionQuality.Collecting,"insufficient readings");
            run.Count=3;
            run.First=run.Last.AddSeconds(-2*run.Source.Spacing).AddTicks(1);
            verify(SessionQuality.Invalid,"overlapping observations");
            run.First=now.AddMinutes(-2);
            run.Tail=counter?18:0; verify(SessionQuality.Invalid,"wrong tail provenance"); run.Tail=counter?0:18;
            run.Hit=double.NaN; verify(SessionQuality.Invalid,"invalid hit rate"); run.Hit=85;
            run.Output=255; verify(counter?SessionQuality.Conflict:SessionQuality.Ready,"counter-only consistency");
        }
        Console.WriteLine("PASS Sessions and export share renderer and window evidence checks for clock, setup changes, sample span and rates");
    }
    static void TestSessionReport(){
        var now=DateTime.UtcNow;
        var r=new PerformanceRun{Started=now.AddMinutes(-3),First=now.AddMinutes(-2),Last=now.AddSeconds(-10),
            Count=3,Base=59.75,Output=118.25,Factor=2,Target=120,Tail=21.25,
            GameKey="secret-id",Scope="secret-scope",Launch="secret-launch"};
        var report=new CheckReport(r,now);
        Check(report.Text.Contains("Mean of presentation medians")&&report.Text.Contains("3 samples over 110 s")&&
            report.Text.Contains("Mean window P99")&&report.Text.Contains("59.")&&!report.Text.Contains("secret")&&
            report.Text.Contains("latency    unknown"),"session report excludes identifiers and uses invariant numbers");
        r.Mixed=true;
        Check(!new CheckReport(r,now).Text.Contains("59.")&&report.Text.Contains("59."),"mixed report refused and preview immutable");
        r.Mixed=false;r.Count=2;
        Check(!new CheckReport(r,now).Text.Contains("59."),"short sessions cannot imply output");
        r.Count=3;r.Counter=true;r.Tail=0;r.Output=119.5;
        var pair=new CheckReport(r,now);
        Check(pair.Text.Contains("Mean renderer rate")&&!pair.Text.Contains("P99")&&!pair.Text.Contains("secret"),
            "renderer counter labels and redaction");
        r.Output=15;
        Check(!new CheckReport(r,now).Text.Contains("Mean renderer"),"conflicting counter withheld");
        r.Output=119.5;
        Check(!new CheckReport(r,now.AddHours(-1)).Text.Contains("Mean renderer"),"clock skew");
        r.Base=Double.NaN;
        Check(!new CheckReport(r,now).Text.Contains("Mean renderer"),"non-finite session evidence");
        Console.WriteLine("PASS redacted history, mixed profiles, insufficient samples, counter conflict, clock skew and stable preview");
    }
    internal static void Run(){
        string home=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"FrameDeck-Journal-"+Guid.NewGuid().ToString("N"))).FullName;
        var original=CultureInfo.CurrentCulture;
        try{
            System.Threading.Thread.CurrentThread.CurrentCulture=CultureInfo.GetCultureInfo("fr-FR");
            CounterTest();WindowTest(home);History(home);TestSessionReport();EvidenceContract();
        }finally{System.Threading.Thread.CurrentThread.CurrentCulture=original;Directory.Delete(home,true);}
    }
}
