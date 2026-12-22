using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

// Frozen v1 reader from 2.5.0. Keep its row parser independent of newer
// writers so a shared format bug cannot make downgrade tests pass.
sealed class LegacySessionReader {
    internal sealed class PerformanceRun {
        internal string GameKey,Launch,Scope;
        internal DateTime Started,First,Last;
        internal int Count,Target,Factor;
        int gpu,sim,both;
        internal bool Counter,Mixed;
        internal double Base,Output,Tail,Hit;
        internal static bool Id(string id){
            return id!=null&&id.Length==64&&Regex.IsMatch(id,@"\A[0-9A-F]{64}\z");
        }
        static readonly CultureInfo Invariant=CultureInfo.InvariantCulture;
        internal string Row(){
            return String.Join(" ",GameKey,Launch,Scope,Started.Ticks.ToString(Invariant),Last.Ticks.ToString(Invariant),
                Count.ToString(Invariant),Target.ToString(Invariant),Factor.ToString(Invariant),Counter?"1":"0",Mixed?"1":"0",
                Base.ToString("R",Invariant),Output.ToString("R",Invariant),Tail.ToString("R",Invariant),Hit.ToString("R",Invariant),First.Ticks.ToString(Invariant),
                gpu.ToString(Invariant),sim.ToString(Invariant),both.ToString(Invariant));
        }
        internal static PerformanceRun Parse(string text){
            string[] v=text.Split(' ');
            if(v.Length!=18||!Id(v[0])||!Id(v[1])||!Id(v[2])||v.Skip(8).Take(2).Any(x=>x!="0"&&x!="1"))
                throw new IOException("Invalid performance entry.");
            var r=new PerformanceRun{GameKey=v[0],Launch=v[1],Scope=v[2],
                Started=new DateTime(long.Parse(v[3],Invariant),DateTimeKind.Utc),Last=new DateTime(long.Parse(v[4],Invariant),DateTimeKind.Utc),
                Count=int.Parse(v[5],Invariant),Target=int.Parse(v[6],Invariant),Factor=int.Parse(v[7],Invariant),
                Counter=v[8]=="1",Mixed=v[9]=="1",Base=double.Parse(v[10],Invariant),Output=double.Parse(v[11],Invariant),
                Tail=double.Parse(v[12],Invariant),Hit=double.Parse(v[13],Invariant),First=new DateTime(long.Parse(v[14],Invariant),DateTimeKind.Utc),
                gpu=int.Parse(v[15],Invariant),sim=int.Parse(v[16],Invariant),both=int.Parse(v[17],Invariant)};
            if(r.Started.Year<2000||r.First<r.Started||r.Last<r.First||r.Last.Year>9900||r.Count<1||r.Count>100000||
                (r.Last-r.First).TotalSeconds<(r.Count-1)*(r.Counter?5:30)||r.Counter!=(r.GameKey==PlayShelf.LongshotKey)||
                r.Target<30||r.Target>600||r.Factor<2||r.Factor>6||
                r.gpu<0||r.sim<0||r.both<0||(long)r.gpu+r.sim+r.both>(r.Counter?0:r.Count)||
                !(r.Base>0&&r.Base<=2000&&r.Output>0&&r.Output<=2000&&r.Hit>=0&&r.Hit<=100)||
                !(r.Counter?r.Tail==0:r.Tail>0&&r.Tail<=2000)||text!=r.Row())throw new IOException("Invalid performance values.");
            return r;
        }
    }
        const int Limit=64;
        readonly List<PerformanceRun> rows=new List<PerformanceRun>();
        internal IEnumerable<PerformanceRun> Runs {get{return rows.OrderByDescending(x=>x.Started);}}
        internal int Revision;
        const string Header="FrameDeck performance summaries 1";
        internal bool Persistent {get;private set;}
        string original;
        static string FileFor(string home){return Path.Combine(home,"performance-v1.txt");}
        static readonly Encoding Utf=new UTF8Encoding(false,true);
        static string Read(string home,FileStream stream){
            Game.CheckPath(home);
            Compare.FileId info;
            if(!SteamInstall.Regular(FileFor(home))||stream.Length>32768||
               !Compare.GetFileInformationByHandle(stream.SafeFileHandle,out info)||info.links!=1)
                throw new IOException("Unsafe performance history.");
            stream.Position=0;
            var bytes=new byte[(int)stream.Length];
            for(int i=0;i<bytes.Length;){
                int n=stream.Read(bytes,i,bytes.Length-i);
                if(n==0)throw new IOException("Incomplete performance history.");
                i+=n;
            }
            return Utf.GetString(bytes);
        }
        internal void Load(string home,bool allowSaved=true){
            string path=FileFor(home);
            if(!File.Exists(path))return;
            Game.CheckPath(home);
            if(!SteamInstall.Regular(path))throw new IOException("Unsafe performance history.");
            string text;
            using(var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))text=Read(home,input);
            if(!text.EndsWith("\nend",StringComparison.Ordinal))throw new IOException("Incomplete performance history.");
            string[] lines=text.Substring(0,text.Length-4).Split('\n');
            if(lines.Length>Limit+1||lines[0]!=Header&&lines[0]!=Header+" off"||
               lines[0]!=Header&&lines.Length!=1)throw new IOException("Unknown performance history.");
            if(!allowSaved&&lines[0]!=Header+" off")throw new IOException("Previous retention could not be confirmed off.");
            var parsed=lines.Skip(1).Select(PerformanceRun.Parse).ToList();
            if(parsed.Select(x=>x.Launch).Distinct().Count()!=parsed.Count)throw new IOException("Duplicate launch.");
            rows.Clear();rows.AddRange(parsed);original=text;Persistent=lines[0]==Header;Revision++;
        }
    internal bool Exact(string text){return original==text;}
}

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
    static void ProviderConflict(){
        long birth=Start.ToFileTimeUtc();
        var status=new RendererFG.Status{pid=10,processBirth=birth,followGame=true,mode="auto",
            fpsOutputSource=4,realFpsMilli=59400,dlssFpsMilli=237600,appliedMultiplier=4,actualFramesPresented=4,
            appliedFrameGenerationOn=true,activeFrameGeneration="dlss",requestRevision=2,appliedRevision=2,fpsSampleAgeMs=100};
        var book=new PerformanceJournal();
        var now=Start;
        PlaySession prior=null;
        Func<int,bool> receive=seconds=>{
            now=Start.AddSeconds(seconds);
            status.heartbeat=Seconds(now);
            var s=new PlaySession{Run="10-"+Start.Ticks,Pid=10,Started=Start,Key=PlayShelf.LongshotKey,Seen=now};
            if(prior!=null)s.ContinueRun(prior);
            RendererFG.CounterReading reading;
            var line=RendererFG.DescribeCounter(status,10,birth,now,false,false,out reading);
            s.Point=PerformancePoint.LongshotPoint(status,10,birth,now,"fixture","preset",GPU(),Display());
            s.ApplyCounter(line,reading);
            prior=s;
            return book.Add(s,now);
        };
        Check(receive(40)&&receive(70)&&receive(100),"collect matching renderer reports");
        var run=book.Runs.Single();
        var export=book.EvidenceCheck(run,now);
        Check(run.Eligible&&export(now)&&new CheckReport(run,now).Text.Contains("Mean renderer rate"),"eligible live baseline");
        status.requestRevision=status.appliedRevision=null;
        Check(!receive(105)&&prior.Headline!=null&&run.Eligible,"legacy report cannot extend history");
        Check(prior.Headline.Contains("59.4 base")&&prior.Headline.Contains("237.6 renderer FPS")&&
            prior.Detail.Contains("Generated FPS unknown"),"separate software counters from generated FPS");
        bool labelled=(prior.Detail??"").Contains("revision");
        status.requestRevision=status.appliedRevision=3;
        status.actualFramesPresented=2;
        bool revoked=receive(110);
        bool numbers=new CheckReport(run,now).Text.Contains("Mean renderer rate");
        Console.WriteLine("PROVIDER legacy_label="+labelled+" conflict_revoked="+revoked+" stale_export="+export(now)+" numbers="+numbers);
        Check(labelled&&revoked&&!export(now)&&!numbers&&!run.Eligible&&prior.Headline==null,"live conflict must also retire history and report");
        Check(run.Quality(now)==SessionQuality.Conflict&&run.Mixed&&run.Hint(null).Contains("disagree")&&
            new CheckReport(run,now).Text.Contains("disagree"),"counter conflict history and export agree");
        status.actualFramesPresented=4;
        Check(!receive(115)&&prior.Headline!=null&&!run.Eligible&&run.Count==3,"live recovery cannot unlock a disputed comparison");
        var restored=PerformanceRun.Parse(run.Row());
        Check(restored.Mixed&&!restored.Eligible&&!new CheckReport(restored,now).Text.Contains("Mean renderer rate"),
            "old history format retains exclusion");
        status.dlssFpsMilli=300000;
        Func<SourceDispute> reason=()=>new RendererFG.CounterReading(status,10,birth,now).Conflict;
        Check(reason()==SourceDispute.RateLimit,"counter rate contradiction");
        Check(new RendererFG.CounterReading(status,10,birth,now,99).Conflict==SourceDispute.None&&
            !new RendererFG.CounterReading(status,11,birth,now).Current&&
            !new RendererFG.CounterReading(status,10,birth+1,now).Current,"counter identity and schema");
        status.fpsOutputSource=0;Check(reason()==SourceDispute.None,"wrong source");status.fpsOutputSource=4;
        status.fpsSampleAgeMs=null;Check(reason()==SourceDispute.None,"missing age");status.fpsSampleAgeMs=100;
        status.appliedRevision=4;Check(reason()==SourceDispute.None,"pending");status.appliedRevision=3;
        status.heartbeat-=10;Check(reason()==SourceDispute.None,"old counter");
        TimingConflict();
        Console.WriteLine("PASS Provider conflict revokes comparisons, keeps legacy rates separate and preserves independent launches");
    }
    static void TimingConflict(){
        var book=new PerformanceJournal();
        var key=TrialOutput.Digest("timing-conflict");
        PlaySession s=null;
        for(int launch=0;launch<2;launch++)for(int i=0;i<3;i++){
            s=Fixture(key,launch,i,228);
            s.Pid=27;s.Run=s.Pid+"-"+s.Started.Ticks;s.Seen=s.Point.At;
            Check(book.Add(s,s.Seen),"collect timing history");
        }
        var last=book.ForLaunch(s);
        var other=book.Previous(last);
        var pair=book.CompareRuns(last,other);
        Check(pair!=null&&pair.Current,"baseline before collision");
        var now=s.Seen=s.Seen.AddSeconds(1);
        var preview=new TimingPreview{Running=true,StableStatus=true,
            State=new Live{state="running",frameGeneration=new Live.Feature{state="active",multiplier=4},
                process=new Live.Owner{id=27,startedAt=s.Started.ToString("o")}},
            Scene=new Insights{End=now,Factor=4,Samples=30,Batches=18,Target=240,BatchFps=228,HitRate=91},
            Chart=new SessionChart{Min=2,Max=4,Real=57,Tail=24}};
        string binding=TrialOutput.Digest("bind");
        s.DisputedAt=now;
        s.Dispute=SourceDispute.AppliedCount;
        Check(!book.Add(s,now)&&pair.Current,"wrong source cannot revoke an independent run");
        s.Dispute=SourceDispute.Multipliers;
        string build=s.Build;s.Build=TrialOutput.Digest("other");
        Check(!book.Add(s,now)&&pair.Current,"changed installation cannot revoke another build");
        s.Build=build;
        Check(!book.Add(s,now.AddSeconds(13))&&pair.Current,"late report cannot revoke a comparison");
        s.DisputedAt=last.Last.AddTicks(-1);
        Check(!book.Add(s,now)&&pair.Current,"earlier sample cannot revoke newer evidence");
        s.DisputedAt=default(DateTime);s.Dispute=SourceDispute.None;
        Action absent=()=>Check(!s.Capture(preview,27,now,"27",binding)&&!book.Add(s,now)&&pair.Current,"untrusted mismatch");
        preview.Waiting=true;absent();preview.Waiting=false;
        preview.State.process.id=28;absent();preview.State.process.id=27;
        preview.Scene.End=now.AddSeconds(-11);absent();preview.Scene.End=now;
        preview.State.smoothMotion=new Live.Feature{state="active"};
        SourceDispute kind;
        Check(preview.EvidenceIssue(now,false,out kind)!=null&&kind==SourceDispute.OtherGenerator,"simultaneous providers");
        preview.State.smoothMotion=null;
        Check(!s.Capture(preview,27,now,"27",binding)&&s.Dispute==SourceDispute.Multipliers&&
            book.Add(s,now)&&!book.Add(s,now)&&!pair.Current&&other.Eligible&&!last.Eligible,"withhold only the disputed run");
        var text=new CheckReport(last,now).Text;
        Check(text.Contains("conflicting timing sources")&&text.Contains("multiplier")&&!text.Contains("Mean game rate")&&
            !text.Contains(binding)&&!text.Contains(key)&&!text.Contains(s.Run),"redacted conflict and no stale metrics");
    }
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
        p.Scene.Interrupted=true;
        Check(read()==null&&p.DashboardIssue(now,out held)==null&&held,"interrupted focus cannot seed a journal entry");
        p.Scene.Interrupted=false;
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
    static void RetentionBoundaryTests(string home,string saved){
        string path=Path.Combine(home,"performance-v1.txt");
        const string off="FrameDeck performance summaries 1 off\nend";
        string key=TrialOutput.Digest("temporary journal example");
        var shelf=new PlayShelf();
        shelf.Save(home);
        // Run with both an absent file and an existing opt-out record.
        foreach(bool existing in new[]{false,true}){
            foreach(int step in new[]{4,5,1,2,3}){
                if(existing&&step>=4)continue;
                File.Delete(path);
                if(existing)File.WriteAllText(path,off);
                var writing=new PerformanceJournal();writing.Load(home);
                var session=Fixture(key,2,0,220);
                Check(writing.Add(session,session.Point.At),"opt-in sample");
                var expected=writing.Runs.Single().Row();
                bool stopped=false;
                writing.Interruption=n=>{if(n==step){stopped=true;throw new IOException("interrupted consent");}};
                Reject(()=>writing.Save(home,true),"partial opt-in");
                Check(stopped,"reached opt-in boundary "+step);
                var raw=File.ReadAllText(path);
                var read=new PerformanceJournal();
                var old=new LegacySessionReader();
                if(step==4){
                    Check(raw==""&&!writing.Persistent,"created but never enabled");
                    Reject(()=>read.Load(home),"empty file must not enable retention");
                    Reject(()=>old.Load(home),"old reader rejects unfinished creation");
                    var repair=read.ReviewCleanup(home,true);
                    Check(repair.Description.Contains("empty"),"explain empty file");
                    repair.Confirm();
                    old.Load(home,false);
                    Check(!old.Persistent&&old.Exact(off)&&!read.Persistent,"empty reset stays off");
                }else if(step==5){
                    read.Load(home,false);old.Load(home,false);
                    Check(!read.Persistent&&!old.Persistent&&old.Exact(off)&&!raw.Contains(key),"durable off before consent payload");
                }else{
                    Reject(()=>read.Load(home,false),"global opt-out blocks even a complete update");
                    read.Load(home);
                    Check(read.Persistent&&read.Runs.Single().Row()==expected&&read.Recovered==(step<3),"recover complete first save");
                    if(step<3)Reject(()=>old.Load(home),"older reader must reject pending data");
                    read.Save(home,true);old.Load(home);
                    Check(old.Persistent&&old.Runs.Single().Row()==expected&&old.Exact(File.ReadAllText(path)),"canonical downgrade");
                }
            }
        }
        foreach(int step in new[]{6,7}){
            File.WriteAllText(path,saved);
            var writing=new PerformanceJournal();writing.Load(home);
            writing.Interruption=n=>{if(n==step)throw new IOException("interrupted erase");};
            Reject(()=>writing.Save(home,false),"interrupted erase");
            Check(File.ReadAllText(path)==(step==6?"":off),"no old summary bytes after truncation");
            var read=new PerformanceJournal();
            if(step==6){
                Reject(()=>read.Load(home,false),"interrupted marker must be reviewed");
                var reset=read.ReviewCleanup(home,false);
                reset.Confirm();
            }
            read.Load(home,false);
            var old=new LegacySessionReader();old.Load(home,false);
            Check(!old.Persistent&&old.Exact(off)&&!read.Persistent&&!read.Runs.Any(),"disabled in both readers");
        }
        Check(Directory.GetFiles(home,"performance-v1.txt*").Length==1,"single journal after all boundaries");
        Console.WriteLine("PASS First opt-in, re-enable and erase interruption boundaries with frozen 2.5.0 reader");
    }
    static void CleanupTests(string home,string saved){
        string path=Path.Combine(home,"performance-v1.txt");
        File.WriteAllText(path,saved);
        var owner=new PerformanceJournal();
        var shelf=PlayShelf.Load(home);shelf.Save(home);
        Reject(()=>owner.ReviewCleanup(home,false),"remembering still on");
        shelf.SetRemember(false);shelf.Save(home);
        Reject(()=>owner.ReviewCleanup(home,true),"no active journal reset");
        var change=owner.ReviewCleanup(home,false);
        Check(!owner.Runs.Any()&&!owner.Persistent&&!change.Description.Contains(home)&&
              !change.Description.Contains(saved.Split('\n')[1].Split(' ')[0])&&File.ReadAllText(path)==saved,
              "review exposes neither identifiers nor summaries");
        shelf.SetRemember(true);shelf.Save(home);
        Reject(()=>change.Confirm(),"preference changed");
        shelf.SetRemember(false);shelf.Save(home);
        var replaced=owner.ReviewCleanup(home,false);
        File.Move(path,path+".other");
        try{
            File.WriteAllText(path,saved);
            Reject(()=>replaced.Confirm(),"identical journal replacement");
        }finally{File.Delete(path+".other");}
        var modified=owner.ReviewCleanup(home,false);
        var stamp=File.GetLastWriteTimeUtc(path);
        File.WriteAllText(path,saved.Replace(" 240 4 "," 241 4 "));
        File.SetLastWriteTimeUtc(path,stamp);
        Check(File.ReadAllText(path)!=saved,"content edit fixture");
        Reject(()=>modified.Confirm(),"same-time content edit");
        File.WriteAllText(path,saved);
        var busy=owner.ReviewCleanup(home,false);
        using(File.Open(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
            Reject(()=>busy.Confirm(),"journal busy");
        var sameShelf=owner.ReviewCleanup(home,false);
        shelf.Save(home);
        Reject(()=>sameShelf.Confirm(),"preference replaced without changing contents");
        var changedOwner=owner.ReviewCleanup(home,false);
        owner.Clear();
        Reject(()=>changedOwner.Confirm(),"owner revision");
        Check(File.ReadAllText(path)==saved,"all conflicts preserve data");
        File.WriteAllText(path,saved+"!");
        Reject(()=>owner.ReviewCleanup(home,false),"unknown file contents");
        Check(File.ReadAllText(path)==saved+"!","no automatic cleanup");
        File.WriteAllText(path,saved);
        var pending=new PerformanceJournal();pending.Load(home);pending.Clear();
        pending.Interruption=n=>{if(n==1)throw new IOException("pending");};
        Reject(()=>pending.Save(home,true),"pending");
        var erase=owner.ReviewCleanup(home,false);
        Check(erase.Description.Contains("0 summaries")&&erase.Description.Contains("recovery data"),"explain both pages");
        erase.Confirm();
        Reject(()=>erase.Confirm(),"replay");
        Check(owner.ReviewCleanup(home,false)==null&&!PlayShelf.Load(home).Remember,"no resurrection");
        var earlier=new LegacySessionReader();earlier.Load(home,false);
        Check(earlier.Exact("FrameDeck performance summaries 1 off\nend"),"off record after confirmed erasure");
        Console.WriteLine("PASS History cleanup vetoes locked, replaced, edited, stale, repeated and re-enabled targets");
    }
    static void InterruptedHistory(string home,string saved){
        string path=Path.Combine(home,"performance-v1.txt");
        const string empty="FrameDeck performance summaries 1\nend";
        for(int stage=1;stage<=3;stage++){
            File.WriteAllText(path,saved);
            var writing=new PerformanceJournal();writing.Load(home);
            writing.Clear();
            bool reached=false;
            writing.Interruption=n=>{if(n==stage){reached=true;throw new IOException("simulated shutdown");}};
            Reject(()=>writing.Save(home,true),"interrupted write");
            Check(reached,"journal interruption hook "+stage);
            var raw=File.ReadAllText(path);
            var resumed=new PerformanceJournal();resumed.Load(home);
            Check(resumed.Persistent&&!resumed.Runs.Any()&&resumed.Recovered==(stage<3)&&
                File.ReadAllText(path)==raw,"restart without changing history "+stage);
            Reject(()=>new PerformanceJournal().Load(home,false),"recovery with disabled history");
            if(stage<3){
                File.WriteAllText(path,"!"+raw.Substring(1));
                Reject(()=>new PerformanceJournal().Load(home),"unknown primary after interruption");
                Reject(()=>resumed.Save(home,true),"late edit during recovery");
                Check(File.ReadAllText(path)=="!"+raw.Substring(1),"preserve unknown primary");
                File.WriteAllText(path,raw.Substring(0,raw.Length-1));
                Reject(()=>new PerformanceJournal().Load(home),"truncated recovery");
                File.WriteAllText(path,raw);
                var disabled=new PerformanceJournal();disabled.Load(home);disabled.Save(home,false);
                Check(File.ReadAllText(path)=="FrameDeck performance summaries 1 off\nend","erase pending history on opt-out");
                File.WriteAllText(path,raw);
                resumed=new PerformanceJournal();resumed.Load(home);
            }
            resumed.Save(home,true);
            Check(File.ReadAllText(path)==empty,"v1 rollback reader sees canonical rows");
        }
        File.WriteAllText(path,saved);
        File.WriteAllText(path,empty);
        var growing=new PerformanceJournal();growing.Load(home);
        for(int i=0;i<3;i++){
            var session=Fixture(TrialOutput.Digest("recovery fixture"),0,i,228);
            Check(growing.Add(session,session.Point.At),"collect interrupted row");
        }
        var row=growing.Runs.Single().Row();
        growing.Interruption=n=>{if(n==1)throw new IOException("interrupted growing file");};
        Reject(()=>growing.Save(home,true),"before updating primary");
        var read=new PerformanceJournal();read.Load(home);
        Check(read.Recovered&&read.Runs.Single().Row()==row,"non-empty row recovered exactly");
        read.Save(home,true);
        var expected="FrameDeck performance summaries 1\n"+row+"\nend";
        Check(File.ReadAllText(path)==expected,"compatible v1 bytes after growth");
        var reopened=new PerformanceJournal();reopened.Load(home);
        Check(!reopened.Recovered&&reopened.Runs.Single().Row()==row,"second restart sees a clean v1 file");
        File.WriteAllText(path,saved);
        var edited=new PerformanceJournal();edited.Load(home);edited.Clear();
        var displaced=path+".displaced";
        File.Move(path,displaced);
        File.WriteAllText(path,saved);
        Reject(()=>edited.Save(home,true),"byte-identical replaced file");
        Check(File.ReadAllText(path)==saved,"replacement not overwritten");
        File.Delete(displaced);
        Console.WriteLine("PASS Session history recovers at three save boundaries, guards file identity and preserves retention opt-out");
    }
    internal static PerformanceJournal ComparisonFixture(bool counter=false){
        var book=new PerformanceJournal();
        string id=counter?PlayShelf.LongshotKey:TrialOutput.Digest("compare-private");
        for(int n=0;n<3;n++)for(int j=0;j<3;j++){
            var s=Fixture(id,n,j,240-12*n);
            s.Point.Tail=counter?0:19+n;
            s.Point.Hit=counter?-1:90-10*n;
            s.Point.Windows=RateWindows.From(1,n!=2);
            s.Point.Counter=counter;
            Check(book.Add(s,s.Point.At),"comparison sample");
        }
        return book;
    }
    static void ComparisonGuidanceTest(){
        var book=ComparisonFixture();
        var current=book.Runs.First();
        var prior=book.Runs.Last();
        var pair=book.CompareRuns(current,prior);
        string both=pair.Next;
        Check(both.Contains("Game down 6.0 FPS, presentation down 24.0 FPS")&&current.Hint(prior).Contains(both)
            &&new CheckReport(pair).Text.Contains(both),"same independent rate changes in card, comparison and report");
        current.Base=prior.Base;
        var single=book.CompareRuns(current,prior);
        Check(!pair.Current&&single.Next.Contains("Presentation down 24.0 FPS")&&single.Next.Contains("same cap")
            &&!single.Next.Contains("Game down")&&!single.Next.Contains("generated"),"presentation-only decline");
        current.Output=prior.Output;
        current.Base=prior.Base*0.9;
        Check(current.Advice(prior).Contains("Game down 6.0 FPS.")&&!current.Advice(prior).Contains("presentation"),"game-only decline");
        current.Base+=0.01;
        Check(current.Advice(prior).Contains("Hit rate fell 20"),"below threshold uses next evidence");
        current.Hit=prior.Hit-15;
        Check(!current.Advice(prior).Contains("fell"),"unchanged hit threshold");
        current.Tail=prior.Tail+5;
        current.Base=prior.Base/2;
        Check(current.Advice(prior).Contains("Mean P99 rose by 5.0 ms"),"timing regression takes priority");
        current.Mixed=true;
        Check(!current.Advice(prior).Contains("P99")&&book.CompareRuns(current,prior)==null,"no advice on changed setup");
        book=ComparisonFixture(true);
        current=book.Runs.First();
        prior=book.Runs.Last();
        pair=book.CompareRuns(current,prior);
        Check(pair.Next.Contains("renderer down 24.0 FPS")&&pair.Next.Contains("outside menus")
            &&!pair.Next.Contains("presentation")&&!pair.Next.Contains("P99"),"renderer-specific gameplay check");
        Console.WriteLine("PASS Sessions names affected rates and shares source-specific checks across cards, comparisons and reports");
    }
    static void ComparisonTest(){
        var book=ComparisonFixture();
        var rows=book.Runs.ToArray();
        var current=rows[0];var first=rows[2];
        Check(book.Baselines(current).SequenceEqual(rows.Skip(1))&&book.CompareRuns(first,current)==null,"baseline order");
        var a=book.CompareRuns(current,first);
        Check(a.Current&&a.Metrics.Length==4&&a.Metrics[0].Delta=="-6.0 FPS"&&a.Metrics[1].Delta=="-24.0 FPS"&&
            a.Metrics[2].Delta=="+2.0 ms"&&a.Metrics[3].Delta=="-20.0 pts","absolute changes and units under fr-FR");
        var report=new CheckReport(a).Text;
        Check(report.Contains("windows matched")&&report.Contains("windows differed")&&report.Contains("latency are unknown")&&
            report.Contains("Lower rate")&&!report.Contains("2026")&&!report.Contains("compare-private")&&
            !report.Contains(current.GameKey)&&!report.Contains(first.Launch)&&!report.Contains(current.Launch)&&
            !report.Contains(current.Scope)&&!report.Contains(current.ObservedBuild),"comparison privacy and independent windows");
        Check(current.Hint(first).Contains("% presented")&&!current.Hint(first).Contains("% output"),"rate labels");
        var other=PerformanceRun.Parse(first.Row());
        Check(book.CompareRuns(current,other)==null&&book.Baselines(other).Length==0,"detached row");
        foreach(Action<PerformanceRun> change in new Action<PerformanceRun>[]{
            r=>r.Launch=current.Launch,r=>r.Launch=null,r=>r.Scope=null,r=>r.GameKey=null,
            r=>r.Last=current.Started,r=>r.Target++,r=>r.Factor--,r=>r.Mixed=true,r=>r.Counter=true,
            r=>r.Last=DateTime.UtcNow.AddMinutes(1),r=>r.Scope=TrialOutput.Digest("other profile")
        }){
            var test=PerformanceRun.Parse(first.Row());change(test);
            Check(!current.Matches(test),"comparison rejects conflicting identity, setup or time");
        }
        var missing=PerformanceRun.Parse(current.Row());missing.Scope=other.Scope=null;
        Check(!missing.Matches(other),"missing context cannot match missing context");
        var at=DateTime.UtcNow;
        var single=book.EvidenceCheck(current,at);
        Check(single(at)&&!single(current.Last.AddTicks(-1))&&!book.EvidenceCheck(other,at)(at),
            "single report requires the current clock, launch and source row");
        double rate=current.Base;
        current.Base=rate-1;
        Check(!single(at),"same count with changed rate");
        current.Base=rate;
        var unaffected=book.EvidenceCheck(first,at);
        var next=Fixture(current.GameKey,2,3,200);
        Check(book.Add(next,next.Point.At)&&!a.Current,"new evidence withdraws comparison");
        Check(!single(at)&&unaffected(at),"a later observation retires only the affected preview");
        Console.WriteLine("PASS Session exports expire on changed rates, replaced rows, new readings and clock rollback");
        bool blocked=false;
        try{new CheckReport(a);}catch(InvalidOperationException){blocked=true;}
        Check(blocked,"stale report blocked");
        a=book.CompareRuns(current,first);
        first.Mixed=true;
        Check(!a.Current&&book.Baselines(current).Length==1,"changed baseline");
        var b=book.CompareRuns(current,rows[1]);book.Clear();
        Check(!b.Current&&book.CompareRuns(current,rows[1])==null,"erasure withdraws comparison");
        book=ComparisonFixture(true);current=book.Runs.First();
        a=book.CompareRuns(current,book.Runs.Last());
        report=new CheckReport(a).Text;
        Check(a.Metrics.Length==3&&report.Contains("Renderer mean")&&!report.Contains("P99")&&
            !report.Contains("windows")&&a.Metrics[2].Delta=="-100.0 pts","counter semantics");
        Console.WriteLine("PASS session comparison scope, changes, stale evidence, privacy and counter semantics");
    }
    static void History(string home){
        ComparisonTest();
        ComparisonGuidanceTest();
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
        Check(second.ObservedBuild==Fixture(key,1,0,220).Build,"accepted build stays with its session");
        var legacyRow=PerformanceRun.Parse(second.Row());
        Check(legacyRow.ObservedBuild==null&&legacyRow.Row()==second.Row(),"historical scope cannot identify an installed build");
        var rejected=Fixture(key,1,2,222);
        Check(!legacyRow.Add(rejected,rejected.Point)&&legacyRow.ObservedBuild==null,"a stale sample cannot identify a build");
        var resumed=Fixture(key,1,3,221);
        Check(legacyRow.Add(resumed,resumed.Point)&&legacyRow.ObservedBuild==resumed.Build,"a matching new sample restores context");
        var mismatch=PerformanceRun.Parse(second.Row());
        resumed.Build=TrialOutput.Digest("replaced");
        Check(mismatch.Add(resumed,resumed.Point)&&mismatch.Mixed&&mismatch.ObservedBuild==null,"a changed context never restores the old build");
        Console.WriteLine("PASS Session build evidence requires an accepted sample and leaves the v1 journal unchanged");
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
        Check(last.PressureHint(false).Contains("Likely GPU limit")&&!last.PressureHint(false).Contains("Try lowering"),
            "keep historical evidence without advice about different settings");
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
        var restored=next.Runs.First();
        var pair=next.CompareRuns(restored,next.Previous(restored));
        Check(pair.Current&&new CheckReport(pair).Text.Split(new[]{"alignment unknown"},StringSplitOptions.None).Length==3,
            "restored baselines disclose unknown alignment for both runs");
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
        ReviewReloadTests(home,saved);
        InterruptedHistory(home,saved);
        RetentionBoundaryTests(home,saved);
        CleanupTests(home,saved);
        File.WriteAllText(path,saved.Substring(0,saved.Length-4));
        Reject(()=>new PerformanceJournal().Load(home),"incomplete save");
        for(int i=0;i<70;i++)add(Fixture(key,i,1,200));
        Check(book.Runs.Count()==64&&book.Runs.Last().Started==Start.AddHours(6),"bounded archive");
        Console.WriteLine("PASS Sessions cross-launch baseline, timing regressions, build change, retention, opt-out, archive limits and competing edits");
    }
    static void ReviewReloadTests(string home,string saved){
        string path=Path.Combine(home,"performance-v1.txt");
        File.WriteAllText(path,saved);
        var owner=new PerformanceJournal();
        Check(owner.ReviewReload(home,false)==null&&!owner.Runs.Any(),"disabled Play does not offer to import history");
        var replaced=owner.ReviewReload(home,true);
        var displaced=path+".old";
        File.Move(path,displaced);
        File.WriteAllText(path,saved);
        Reject(()=>replaced.Confirm(),"byte identical replacement");
        File.Delete(displaced);
        var edited=owner.ReviewReload(home,true);
        var when=File.GetLastWriteTimeUtc(path);
        var row=saved.IndexOf('\n')+1;
        var different=saved.Substring(0,row)+(saved[row]=='A'?"B":"A")+saved.Substring(row+1);
        File.WriteAllText(path,different);
        File.SetLastWriteTimeUtc(path,when);
        Check(File.GetLastWriteTimeUtc(path)==when,"fixture restores timestamp");
        Reject(()=>edited.Confirm(),"same length rewrite with restored timestamp");
        Check(!owner.Persistent&&!owner.Runs.Any()&&File.ReadAllText(path)==different,"held reload changes neither side");
        File.WriteAllText(path,saved);
        var busy=owner.ReviewReload(home,true);
        using(File.Open(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
            Reject(()=>busy.Confirm(),"reload contention");
        Reject(()=>busy.Confirm(),"blocked review cannot be replayed");
        var stale=owner.ReviewReload(home,true);
        owner.Clear();
        Reject(()=>stale.Confirm(),"stale live summaries");
        var writer=new PerformanceJournal();writer.Load(home);writer.Clear();
        writer.Interruption=n=>{if(n==1)throw new IOException("interrupted");};
        Reject(()=>writer.Save(home,true),"stage pending snapshot");
        string pending=File.ReadAllText(path);
        var completed=owner.ReviewReload(home,true);
        Check(completed.Description.Contains("recovery record")&&!completed.Description.Contains(home),"redacted pending recovery");
        completed.Confirm();
        Check(owner.Persistent&&owner.Recovered&&!owner.Runs.Any()&&File.ReadAllText(path)==pending,
            "reload adopts the verified pending snapshot without committing");
        Reject(()=>completed.Confirm(),"reload is single use");
        owner.Save(home,true);
        Check(!owner.Recovered&&owner.Persistent,"completed save retires recovery state");
        owner.Save(home,false);
        var off=new PerformanceJournal();
        off.ReviewReload(home,false).Confirm();
        Check(!off.Persistent&&!off.Recovered&&!off.Runs.Any(),"off stays off");
        File.WriteAllText(path,saved);
        Console.WriteLine("PASS History reload reviews pending data without writes and rejects replacement, metadata-preserving edits, races and replay");
    }
    static void WindowContract(){
        var id=TrialOutput.Digest("window-contract");
        var book=new PerformanceJournal();
        var yes=RateWindows.From(1,true);
        var no=RateWindows.From(1,false);
        var unknown=RateWindows.From(2,true);
        Check(yes.Paired&&no.Same==false&&unknown.Same==null&&yes.Include(unknown).Same==null&&
            unknown.Include(yes).Same==null&&no.Include(yes).Same==false,"incompatible or differing intervals never upgrade");
        for(int i=0;i<3;i++){
            var session=Fixture(id,0,i,234);
            session.Point.Windows=yes;
            Check(book.Add(session,session.Point.At),"aligned point");
        }
        var run=book.Runs.Single();
        Func<PerformanceRun,string> report=r=>new CheckReport(r,r.Last).Text;
        Check(run.Windows.Paired&&run.RateLimits.Contains("windows matched")&&report(run).Contains("windows matched"),"history and report agree");
        var loaded=PerformanceRun.Parse(run.Row());
        Check(loaded.Row()==run.Row()&&loaded.Windows.Same==null&&report(loaded).Contains("alignment unknown"),"old format never implies paired timing");
        var other=Fixture(id,0,3,234);
        other.Point.Windows=no;
        Check(book.Add(other,other.Point.At)&&run.Windows.Same==false&&run.RateLimits.Contains("windows differed")&&
            report(run).Contains("windows differed"),"one offset window invalidates whole-run pairing");
        var game=new Game{HasEncore=true,External="LSFG"};
        other.Headline="old sample"; other.Sampled=other.Point.At;
        Check(other.HoldOverlappingTiming(game)&&other.ChangedProfile&&other.Headline==null&&other.Point==null&&
            other.ReadingNote==EnhancementEvidence.ResolveOverlap&&book.Add(other,run.Last)&&run.Mixed&&
            !report(run).Contains("Mean game rate"),"a second generator withdraws the sample and pauses comparisons");
        Console.WriteLine("PASS timing provider version, merged window alignment, older journal, conflict and redacted report agreement");
    }
    static void EvidenceContract(){
        WindowContract();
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
            ProviderConflict();CounterTest();WindowTest(home);History(home);TestSessionReport();EvidenceContract();
        }finally{System.Threading.Thread.CurrentThread.CurrentCulture=original;Directory.Delete(home,true);}
    }
}
