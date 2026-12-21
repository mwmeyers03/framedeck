using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows.Input;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

partial class Game {
    internal void SampleRoute(){
        PairFixture();HasEncore=OtherGenerator=true;
        singleGenerator=At("rtx-encore.jsonc");
        CheckedFiles=new string('A',64);FGState=FgSetting.Saved;
    }
}

partial class Deck {
    static void ExpectCoverage(bool ok,string message){
        if(!ok)throw new Exception("Coverage: "+message);
    }
    static void MustRefuse(Action attempt){
        try{attempt();}catch(IOException){return;}
        throw new Exception("Expected a safe stop");
    }
    static void ChoiceTests(string home){
        var apps=Directory.CreateDirectory(Path.Combine(home,"steamapps")).FullName;
        var root=Directory.CreateDirectory(Path.Combine(apps,@"common\Future")).FullName;
        var manifest=Path.Combine(apps,"appmanifest_987654321.acf");
        DiscoveryTests.Manifest(manifest,"17");
        var install=SteamInstall.Read(manifest);
        var game=new Game{Name=install.Name,Install=install,AppId=install.Id,Root=root,Info=new SteamInfo{Id=install.Id}};
        var key=install.Key;
        Action pause=()=>AutoInstall.PauseSetup(home,game,key);
        DiscoveryTests.Manifest(manifest,"18");MustRefuse(pause);
        DiscoveryTests.Manifest(manifest,"17");
        var path=Path.Combine(home,"skip-"+game.AppId+".txt");
        File.WriteAllText(path,"prior opt out");MustRefuse(pause);
        using(File.Open(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
            game.ReadChoiceStatus(home);ExpectCoverage(game.SavedChoice==ScalingChoice.Paused,"locked choice");
            MustRefuse(pause);
        }
        ExpectCoverage(File.ReadAllText(path)=="prior opt out","preserve changed preference");
        File.Delete(path);
        AutoInstall.HoldGraphics(home,game,true);
        pause();game.ReadChoiceStatus(home);
        ExpectCoverage(game.ManualStatus=="Setup paused"&&AutoInstall.Held(home,game),"new pause");
        var clear=AutoInstall.PrepareResume(home,game);
        File.WriteAllText(path,"changed during confirmation");
        MustRefuse(clear);
        ExpectCoverage(File.ReadAllText(path)=="changed during confirmation","stale reset preserved");
        AutoInstall.PrepareResume(home,game)();game.ReadChoiceStatus(home);
        ExpectCoverage(game.ManualStatus==""&&AutoInstall.GraphicsHeld(home,game),"independent graphics hold");
        game.Incomplete=true;MustRefuse(pause);
        Directory.Delete(root);game.Incomplete=false;MustRefuse(pause);
        Console.WriteLine("PASS create-only pause, locked file, replaced build, old opt-out, independent recovery and vanished install");
    }
    void TestFirstPlay(string folder){
        var scan=new ScanRun();
        var input=Enumerable.Range(1,12).Select(ExampleTitle).ToList();
        foreach(var game in input)game.Install.Name=game.Name;
        activeScan=scan;busy=true;
        using(var first=firstPlay=new FirstPlay(this,scan)){
            first.Size=new System.Drawing.Size(940,560);
            scan.Cached(new[]{"Example 1"});
            first.UpdateOffers(true);
            ExpectCoverage(first.Count==0,"cold cache is never actionable");
            scan.Preview(input,false);scan.AllowStart();scan.Offer(input);
            first.UpdateOffers(false);
            ExpectCoverage(first.Count==6,"six live slots");
            first.Query.Text="Example 1";
            var target=first.Controls.OfType<System.Windows.Forms.Button>().First(b=>b.Enabled&&b.Tag!=null);
            ExpectCoverage(target.Text=="Example 1"&&first.Count==4,"exact cold hit before similar names");
            var req=BeginLaunch("Test check");
            ExpectCoverage(first.Count==0&&!first.Query.Enabled,"cold launch locks input");
            CancelLaunch();
            ExpectCoverage(!FinishLaunch(req,scan)&&first.Query.Enabled,"cold cancellation restores search");
            scan.FailStart();first.Choose(target);first.UpdateOffers(false);
            ExpectCoverage(first.Count==0&&!checkingLaunch&&lastLaunch==default(DateTime),"revoked startup offer stays inert");
            var fresh=new ScanRun();activeScan=fresh;
            first.UpdateOffers(true);
            ExpectCoverage(first.Count==0,"stale surface stays inert");
            firstPlay=null;
        }
        busy=false;activeScan=null;
        Console.WriteLine("PASS first Play cached names, six live offers, exact ranking, cancellation and late invalidation");
    }
    static void ScanTests(){
        ExpectCoverage(!AdaptiveCoverage.GroupNow(false,true,()=>true)&&AdaptiveCoverage.GroupNow(false,true,()=>false)&&
            !AdaptiveCoverage.GroupNow(true,true,()=>{throw new Exception("background process probe");})&&!AdaptiveCoverage.GroupNow(false,false,()=>false),"never restart an open helper for optional grouping");
        var bytes=new byte[65539];new Random(2).NextBytes(bytes);
        using(var reference=System.Security.Cryptography.SHA256.Create())
            foreach(int length in new[]{0,1,4095,4096,65535,65536,65539}){
                using(var stream=new MemoryStream(bytes,0,length)){
                    string expected=BitConverter.ToString(reference.ComputeHash(stream)).Replace("-","");
                    stream.Position=0;
                    ExpectCoverage(RuntimeSet.Sum(stream)==expected&&stream.Position==length,"full verification digest");
                }
            }
        Console.WriteLine("PASS complete file verification across buffer boundaries and no helper restart for optional grouping");
        var run=new ScanRun();
        var data=Enumerable.Range(1,96).Select(ExampleTitle).ToList();
        for(int i=0;i<12;i++)data[i].Root=@"D:\Synthetic";
        var picks=new ScanRun();
        var candidates=Enumerable.Range(1,5).Select(ExampleTitle).ToList();
        candidates[1].Name=candidates[2].Name;candidates[1].Deferred=true;
        candidates[3].Ambiguous=true;candidates[4].Info.Type="tool";
        foreach(var game in candidates)game.Install.Name=game.Name;
        picks.Offer(candidates);ExpectCoverage(picks.Read().Choices==null,"rescans cannot start games");
        picks.AllowStart();picks.Offer(candidates);
        var choice=picks.Read().Choices.Single();
        ExpectCoverage(choice.Name=="Example 1"&&!picks.Claim(new ScanRun.StartTitle(candidates[0])),"only current unique games");
        ExpectCoverage(picks.Claim(choice)&&!picks.BeginAutomation()&&!picks.Claim(choice),"launch wins, writes wait");
        ExpectCoverage(picks.MayDispatch,"claimed launch survives automatic handoff");
        picks.FailStart();ExpectCoverage(!picks.MayDispatch,"fault cancels launch");
        picks=new ScanRun();picks.AllowStart();picks.Offer(candidates);choice=picks.Read().Choices.Single();
        ExpectCoverage(picks.BeginAutomation()&&!picks.Claim(choice),"automation wins, detached choices inert");
        Console.WriteLine("PASS early Play launch versus profile writes, stale choices, tools and duplicate titles");
        run.Stage("Inspect",data);
        data[0].Name="changed";
        var seen=new HashSet<Game>();int active=0,secondary=0;
        Catalog.InspectGames(data,g=>{
            bool other=g.Root.StartsWith("D:");
            lock(seen){
                ExpectCoverage(seen.Add(g)&&++active<=3,"bounded single ownership");
                if(other)ExpectCoverage(++secondary==1,"serial secondary");
            }
            run.Advance();Thread.Sleep(1);
            lock(seen){active--;if(other)secondary--;}
        });
        var state=run.Read();
        ExpectCoverage(state.Names.Contains("Example 1")&&seen.Count==96&&state.Done==state.Total&&state.Total==96,"stable preview");
        ExpectCoverage(Catalog.FolderReaders(90,12,true)==5&&Catalog.FolderReaders(48,8,true)==4&&
            Catalog.FolderReaders(47,12,true)==3&&Catalog.FolderReaders(90,12,false)==3&&
            Catalog.FolderReaders(90,4,true)==3&&Catalog.FolderReaders(90,2,true)==1,
            "foreground limits must not increase polling or small batches");
        var batch=Enumerable.Range(0,64).Select(n=>new Game{Root=Path.Combine(Path.GetPathRoot(Environment.SystemDirectory),
            "FrameDeck-fixture-"+n)}).ToList();
        int concurrent=0,peak=0,done=0;
        var completed=new HashSet<Game>();
        Catalog.Pipeline(batch,g=>{
            lock(completed){peak=Math.Max(peak,++concurrent);}
            Thread.Sleep(1);
            lock(completed){concurrent--;ExpectCoverage(completed.Add(g),"repeat reader");}
        },g=>{
            lock(completed){ExpectCoverage(completed.Remove(g),"snapshot before inspection");done++;}
        },new ScanRun());
        ExpectCoverage(peak>0&&peak<=Catalog.FolderReaders(64,Environment.ProcessorCount,true)&&
            done==64&&completed.Count==0,"bounded startup workers and exactly one snapshot per item");
        Console.WriteLine("PASS foreground reader limits, inspected handoff and unchanged background cap");
        bool fault=false;
        try{Catalog.InspectGames(data,g=>{throw new IOException("media",unchecked((int)0x8007045D));});}
        catch(Exception ex){fault=Game.DiskFault(ex);}
        ExpectCoverage(fault,"device error must stop scan");
        run.Finish(new UnauthorizedAccessException("access denied"),new List<string>());
        ExpectCoverage(run.Failed&&run.Details.Contains("access denied"),"diagnostics");
        Console.WriteLine("PASS bounded folder workers, serial secondary reads, media fault, immutable preview and failed scan report");
    }
    void CaptureCoverage(string folder,string name,int width=1240,int height=804){
        LayoutForPlay(width,height);
        if(String.IsNullOrEmpty(folder))return;
        RenderCheck(view,folder,name,width,height,1);
    }
    static void RenderCheck(FrameworkElement element,string folder,string name,int width,int height,double scale){
        element.Measure(new Size(width,height));element.Arrange(new Rect(0,0,width,height));element.UpdateLayout();
        var target=new RenderTargetBitmap((int)(width*scale),(int)(height*scale),96*scale,96*scale,PixelFormats.Pbgra32);
        target.Render(element);
        ExpectCoverage(target.PixelWidth==(int)(width*scale),"scaled surface");
        if(String.IsNullOrEmpty(folder))return;
        var png=new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(target));
        using(var file=File.Create(Path.Combine(folder,name+".png")))png.Save(file);
    }
    static double Luminance(Brush brush){
        var c=((SolidColorBrush)brush).Color;
        Func<double,double> part=x=>x<=.04045?x/12.92:Math.Pow((x+.055)/1.055,2.4);
        return .2126*part(c.R/255.0)+.7152*part(c.G/255.0)+.0722*part(c.B/255.0);
    }
    static bool ContainsCopy(DependencyObject root,string phrase){
        var text=root as TextBlock;
        return text!=null&&text.Text.Contains(phrase)||LogicalTreeHelper.GetChildren(root)
            .OfType<DependencyObject>().Any(child=>ContainsCopy(child,phrase));
    }
    static string ExpectedDiagnostic(int table,int bits){
        bool a=(bits&16)!=0,b=(bits&8)!=0,c=(bits&4)!=0,d=(bits&2)!=0,e=(bits&1)!=0;
        switch(table){
            case 0: return !a||!d||!e?"UNKNOWN":!b?"GAME_ONLY":c?"PAIR":"UNALIGNED";
            case 1: return a&&b&&d&&e?(c?"COUNTER_POSITIVE":"COUNTER_ZERO"):"UNKNOWN";
            case 2: return a&&b&&d&&e?(c?"PAIRED":"UNPAIRED"):"UNKNOWN";
            case 3: return e?"MANUAL":!a||!b?"UNKNOWN":c&&d?"CONFLICT":c?"ABOVE":d?"CAPPED":"UNKNOWN";
            case 5: return d?"OFFLINE":c?"PARTIAL":b?"REFRESHING":e?"CURRENT":"UNKNOWN";
            default: return a?"HELD":b?"BUSY":d?"CONFLICT":c&&e?"PREVIEW":"UNKNOWN";
        }
    }
    static void TestMeasurementEvidence(string folder){
        var tables=new[]{DiagnosticRules.FramePair,DiagnosticRules.Generation,DiagnosticRules.Latency,
            DiagnosticRules.Refresh,DiagnosticRules.Repair,DiagnosticRules.Inventory};
        for(int n=0;n<243;n++){
            var facts=new bool?[5];
            int mask=0,bits=0,value=n;
            for(int k=0;k<5;k++,value/=3){
                if(value%3==2)continue;
                facts[k]=value%3==1;
                mask|=16>>k;
                if(facts[k].Value)bits|=16>>k;
            }
            for(int t=0;t<tables.Length;t++){
                string expected=null;
                for(int j=0;j<32;j++){
                    if((j&mask)!=bits)continue;
                    string label=ExpectedDiagnostic(t,j);
                    if(expected!=null&&label!=expected){expected="UNKNOWN";break;}
                    expected=label;
                }
                ExpectCoverage(tables[t].Resolve(facts[0],facts[1],facts[2],facts[3],facts[4])==expected,
                    "uncertain evidence table "+t+" case "+n);
            }
        }
        ExpectCoverage(MeasurementEvidence.EditAdvice(false,null,true,false,true)==null&&
            MeasurementEvidence.EditAdvice(true,true,true,true,true).Contains("paused")&&
            MeasurementEvidence.EditAdvice(false,true,true,true,true).Contains("Close")&&
            MeasurementEvidence.EditAdvice(false,false,true,true,true).Contains("conflicting"),"action priority");
        var fresh=new CheckReport(false,false,false,false,false,true,CheckReport.Selection.Enhancement,
            "CURRENT",null,false,true,false,true);
        var held=new CheckReport(false,false,true,true,false,true,CheckReport.Selection.Enhancement,
            "CURRENT",null,false,true,true,true);
        ExpectCoverage(fresh.Text.Contains("Same sample window")&&fresh.Text.Contains("Close the game")&&
            fresh.Text.Contains("no generated-frame counter")&&fresh.Text.Contains("no paired input/display events")&&held.Text.Contains("paused")&&
            !held.Text.Contains("Same sample window"),"only current reports can compare software windows");
        ExpectCoverage(fresh.Text.Contains("Compare matched game"),"matched software window guidance");
        foreach(bool? pairing in new bool?[]{false,null}){
            var independent=new CheckReport(false,false,false,false,false,true,CheckReport.Selection.Enhancement,
                "CURRENT",null,sameWindow:pairing,manual:false,playing:true);
            ExpectCoverage(independent.Text.Contains("40 s")&&!independent.Text.Contains("Compare matched game"),
                "unknown or different timing windows require a new sample");
        }
        using(var preview=new ReportPreview(fresh)){
            RenderCheck(preview.Root,folder,"Paired-window",610,570,1);
        }
        Console.WriteLine("PASS  Six evidence tables, 1458 complete and partial inputs, report freshness and edit priority");
    }
    static void TestDiagnosticRules(string folder){
        TestMeasurementEvidence(folder);
        for(int i=0;i<32;i++){
            bool a=(i&16)!=0,b=(i&8)!=0,c=(i&4)!=0,d=(i&2)!=0,e=(i&1)!=0;
            string route=a&&b&&d?"CONFLICT":e?"HELD":a&&!b&&c&&d?"NATIVE_REQUEST":!a&&b&&d?"FALLBACK_REQUEST":"UNKNOWN";
            string timing=!a||e?"UNKNOWN":!b||!c?"UNMATCHED":d?"CURRENT":"EXPIRED";
            string launch=i==30?"FOCUSED":i==28?"WINDOW":i==24?"PROCESS":i==16?"DISPATCH":"UNKNOWN";
            string helper=!e?"UNKNOWN":a&&d?"FAILED":d?"UNKNOWN":b&&c?"SURFACE":b?"PROCESS":a&&!c?"REQUEST":"UNKNOWN";
            ExpectCoverage(DiagnosticRules.Route.Resolve(a,b,c,d,e)==route&&DiagnosticRules.Timing.Resolve(a,b,c,d,e)==timing&&
                DiagnosticRules.Launch.Resolve(a,b,c,d,e)==launch&&DiagnosticRules.Helper.Resolve(a,b,c,d,e)==helper,"reviewed rule matrix "+i);
        }
        ExpectCoverage(DiagnosticRules.Route.Resolve(true,false,null,true,false)=="UNKNOWN"&&
            DiagnosticRules.Timing.Resolve(true,true,null,true,false)=="UNKNOWN"&&
            DiagnosticRules.Helper.Resolve(true,true,true,false,null)=="UNKNOWN"&&
            DiagnosticRules.Launch.Resolve(true,true,true,true,null)=="UNKNOWN"&&
            new DiagnosticTable("Launch",DiagnosticRules.IdentityPin).Resolve(true,true,true,true,false)=="UNKNOWN",
            "partial facts or altered pin cannot authorize a positive report");
        var dispatch=new[]{"Store dispatch","Store returned"};
        var seen=dispatch.Concat(new[]{"Renderer detected","Game window detected","Game in foreground"}).ToArray();
        Func<string[],LaunchEvidence> observed=x=>new LaunchEvidence(seen.Concat(x).ToArray(),true);
        var surface=observed(new[]{"Helper process present","Scaling window observed"});
        ExpectCoverage(new LaunchEvidence(dispatch,false).Launch=="DISPATCH"&&
            new LaunchEvidence(seen,false).Launch=="UNKNOWN"&&surface.Launch=="FOCUSED"&&surface.Helper=="SURFACE"&&
            observed(new[]{"Scaling window observed"}).Helper=="UNKNOWN"&&
            observed(new[]{"Helper start failed"}).Helper=="UNKNOWN"&&
            observed(new[]{"Helper requested","Helper start failed"}).Helper=="FAILED"&&
            observed(new[]{"Helper requested","Helper exited during startup"}).Exited&&
            observed(new[]{"Helper process present","Process ended or changed"}).Helper=="UNKNOWN"&&
            new LaunchEvidence(new[]{"Store dispatch","Store returned","Helper requested","Renderer detected"},true).Helper=="UNKNOWN",
            "launch ordering, PID binding, pre-existing helper and uncertain observations");
        ExpectCoverage(surface.HelperSummary.Contains("generated FPS remain unknown")&&
            observed(new[]{"Helper requested","Helper start failed"}).HelperSummary.Contains("exit was not confirmed")&&
            observed(new[]{"Helper process present","Observation unavailable"}).HelperSummary=="",
            "visible helper explanation honors failed observation and startup uncertainty");
        var masked=new CheckReport(false,false,false,false,false,true,CheckReport.Selection.External,"UNMATCHED",surface);
        using(var preview=new ReportPreview(masked))RenderCheck(preview.Root,folder,"Helper-evidence",610,570,1);
        ExpectCoverage(masked.Text.Contains("scaling window observed")&&masked.Text.Contains("sample replaced")&&
            masked.Text.Contains("Generated FPS".PadRight(21)+"unknown"),"scaling surface never proves capture");
        Console.WriteLine("PASS 128 route, timing, launch and helper classifications, pin mismatch, missing facts and causal event order");
    }
    static void TestPrivateReport(string folder){
        TestDiagnosticRules(folder);
        for(int i=0;i<32;i++){
            var actual=DiagnosticRules.Identity.Resolve((i&16)!=0,(i&8)!=0,(i&4)!=0,(i&2)!=0,(i&1)!=0);
            string expected=(i&8)!=0?"AMBIGUOUS":(i&4)==0?"OFFLINE":i==23?"IDENTIFIED":(i&1)==0?"RESCAN":"UNKNOWN";
            ExpectCoverage(actual==expected,"report identity evidence "+i);
        }
        ExpectCoverage(DiagnosticTable.Decode("?????=IDENTIFIED",DiagnosticRules.IdentityPin)==null&&
            DiagnosticRules.Identity.Resolve(null,false,null,null,null)=="UNKNOWN"&&
            DiagnosticRules.Identity.Resolve(null,true,null,null,null)=="AMBIGUOUS"&&
            DiagnosticRules.Identity.Resolve(true,false,true,null,true)=="UNKNOWN","unapproved or uncertain diagnostic input");
        var report=new CheckReport(false,false,false,false,false,true,CheckReport.Selection.External,"UNKNOWN",
            new LaunchEvidence(new[]{"Store dispatch","Store returned","Renderer detected","Game window detected"},true));
        ExpectCoverage(report.Text.Contains("external optical-flow fallback")&&report.Text.Contains("window observed")&&
            report.Text.Contains("Generated FPS".PadRight(21)+"unknown")&&report.Text.Contains("Input latency".PadRight(21)+"unknown")&&
            report.Text.Contains("no verified sample"),"surface is not evidence of generation");
        var conflict=new CheckReport(true,false,false,true,false,true,CheckReport.Selection.External,"CURRENT",null);
        ExpectCoverage(conflict.Text.Contains("conflicting records")&&!conflict.Text.Contains("fallback")&&
            !conflict.Text.Contains("matched sample"),"conflicting identity withheld");
        using(var preview=new ReportPreview(report)){
            ExpectCoverage(ContainsCopy(preview.Root,report.Text),"report preview must show exact payload");
            RenderCheck(preview.Root,folder,"Local-report",610,570,1);
            RenderCheck(preview.Root,folder,"Local-report-150",610,570,1.5);
        }
        var temp=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")));
        string file=Path.Combine(temp.FullName,"Fixture-DoNotExport.txt");
        try{
            report.SaveNew(file);
            bool refused=false;
            try{conflict.SaveNew(file);}catch(IOException){refused=true;}
            ExpectCoverage(refused&&File.ReadAllText(file)==report.Text&&!report.Text.Contains("DoNotExport"),
                "report changed or overwrote another file");
            refused=false;
            try{report.SaveNew(file+":other.txt");}catch(IOException){refused=true;}catch(NotSupportedException){refused=true;}
            ExpectCoverage(refused,"refuse alternate report streams");
        }finally{if(File.Exists(file))File.Delete(file);temp.Delete();}
        Console.WriteLine("PASS private diagnostic preview, 32 identity states, uncertain evidence, exact export and collision refusal");
    }
    void ObservedCheck(string folder){
        TestPrivateReport(folder);
        var original=Hardware.Current;
        Hardware.Current=Hardware.Classify("NVIDIA GeForce RTX 3080");
        var g=ExampleTitle(45);g.Name="Simulated timing fixture";g.SampleRoute();
        games.Add(g);
        var when=DateTime.UtcNow;
        var key=PlayShelf.Key(g);
        string build=g.Install.Key;
        var copy=ExampleTitle(45);copy.SampleRoute();
        ExpectCoverage(CanOpenSessionSetup(new[]{g},g,key,build)&&
            !CanOpenSessionSetup(new[]{g,copy},g,key,build)&&
            !CanOpenSessionSetup(new[]{copy},g,key,build)&&
            !CanOpenSessionSetup(new[]{g},g,key,build+"changed"),"session setup requires same unique installation and build");
        bool flag=g.Info.DuplicateRecord;g.Info.DuplicateRecord=true;
        ExpectCoverage(!CanOpenSessionSetup(new[]{g},g,key,build),"conflicting records held in Sessions");
        g.Info.DuplicateRecord=flag;
        Console.WriteLine("PASS Sessions rechecks installation, duplicate records, instance replacement and changed build");
        var history=new PerformanceRun{GameKey=key,Started=when.AddMinutes(-3),First=when.AddMinutes(-2),
            Last=when.AddSeconds(-5),Target=120,Factor=2,Base=60,Output=118,Tail=22,Hit=92,Count=3};
        using(var pview=new ReportPreview(new CheckReport(history,when))){
            RenderCheck(pview.Root,folder,"Session-preview",610,570,1);
        }
        var cardPanel=Stack();
        var drawCard=ResultCard(cardPanel,history,"Simulated history with a deliberately long game title for compact screens");
        drawCard();
        RenderCheck(cardPanel,folder,"Session-card",756,280,1);
        RenderCheck(cardPanel,folder,"Session-card-150",756,280,1.5);
        var s=Evidence(g,when.AddMinutes(-2),when);
        var p=new TimingPreview{Running=true,StableStatus=true,State=new Live{state="running",
            frameGeneration=new Live.Feature{state="active",multiplier=2},
            process=new Live.Owner{id=s.Pid,startedAt=s.Started.ToString("o")}},
            Scene=new Insights{End=when,Factor=2,Samples=30,Batches=12,BatchFps=118},
            Chart=new SessionChart{Real=60,Tail=22,Hitches=1,Min=2,Max=2}};
        var item=DescribePlay(g,null,shelf,launcherApps);
        ExpectCoverage(RouteFor(item.Summary)==Coverage.Encore&&s.Capture(p,s.Pid,when,g.AppId,g.CheckedFiles),"eligible sample");
        var watch=new InstallWatch{Drives=new[]{Path.GetPathRoot(g.Root)}};
        ExpectCoverage(timeline.Match(s,timeline.Probe(games,watch),when)&&FreshOutput(item)==s.Output,"current sample");
        using(var d=BuildOutputReview(item,FreshOutput(item))){
            var secret="fixture-user-private-token";
            var originalName=item.Name;
            var originalDetail=item.Detail;
            item.Name=secret;item.Detail=secret;
            var snapshot=ReportFor(item,s.Output,false,null);
            item.Name=originalName;item.Detail=originalDetail;
            ExpectCoverage(!snapshot.Text.Contains(secret)&&!snapshot.Text.Contains(g.CheckedFiles)&&
                snapshot.Text.Contains("matched sample at preview"),"export excludes raw identifiers and text");
            d.OfferReport(()=>snapshot);
            RenderCheck(d.Root,folder,"Timing-example",650,620,1);
            ExpectCoverage(ContainsCopy(d.Root,"FPS rendered average")&&ContainsCopy(d.Root,"FPS presented median")&&
                ContainsCopy(d.Root,"Generated FPS and display output remain unknown")&&ContainsCopy(d.Root,"Saved setup")&&
                ContainsCopy(d.Root,"Encore timing observed")&&ContainsCopy(d.Root,"10 seconds"),"setup and bounded timing separate from output");
            ExpectCoverage(ContainsCopy(d.Root,"Window match unknown")&&ContainsCopy(d.Root,"40 seconds")&&
                !ContainsCopy(d.Root,"compare rendered P99")&&ContainsCopy(d.Root,"Input latency is unmeasured"),
                "an unknown interval offers a focused retry without a comparison");
        }
        var chart=SessionChart.Parse(Enumerable.Range(1,1500).Select(n=>n+","+(n*20)+",20,2,Ada,dlssg-getstate,na,na,na,na,na"));
        var interval=new Insights{End=when,Factor=2,Samples=30,Batches=12,BatchFps=100,FromMs=0,ToMs=30000};
        var preview=new TimingPreview{State=p.State,Chart=chart,Scene=interval};
        var paired=new OutputSample(preview,g.CheckedFiles,s.Run);
        ExpectCoverage(paired.Paired&&paired.WindowSummary.Contains("30 s"),"verified matched duration");
        using(var d=BuildOutputReview(item,paired)){
            RenderCheck(d.Root,folder,"Timing-matched",650,620,1);
            ExpectCoverage(ContainsCopy(d.Root,"Same sample window")&&ContainsCopy(d.Root,"compare rendered P99")&&
                !ContainsCopy(d.Root,"40 seconds"),"paired interval offers a repeatable check");
            ExpectCoverage(!d.RetainTiming(()=>null,when)&&!ContainsCopy(d.Root,"30 s")&&
                !ContainsCopy(d.Root,"compare rendered P99"),"withdraw the paired duration and action with the reading");
        }
        interval.FromMs=75;
        var shifted=new OutputSample(preview,g.CheckedFiles,s.Run);
        using(var d=BuildOutputReview(item,shifted)){
            ExpectCoverage(!shifted.Paired&&ContainsCopy(d.Root,"Different windows")&&ContainsCopy(d.Root,"40 seconds")&&
                !ContainsCopy(d.Root,"compare rendered P99")&&!ContainsCopy(d.Root,"30 s"),"mismatched windows stay separate");
        }
        Console.WriteLine("PASS aligned timing duration, independent streams, retry guidance and paired withdrawal");
        bool expired;
        ExpectCoverage(FreshOutput(item,when.AddSeconds(10),out expired)==s.Output&&!expired,"inclusive freshness limit");
        using(var d=BuildOutputReview(item,s.Output)){
            int reads=0;
            Func<OutputSample> read=()=>{reads++;return s.Output;};
            ExpectCoverage(d.RetainTiming(read,when.AddSeconds(10))&&reads==1,"open snapshot at boundary");
            ExpectCoverage(!d.RetainTiming(read,when.AddSeconds(10).AddTicks(1))&&
                !d.RetainTiming(read,when)&&reads==1&&!ContainsCopy(d.Root,"FPS rendered average")&&
                !ContainsCopy(d.Root,"FPS presented median")&&!ContainsCopy(d.Root,"Rendered P99")&&
                !ContainsCopy(d.Root,"matching interval")&&ContainsCopy(d.Root,"Timing expired")&&
                ContainsCopy(d.Root,"Output unknown")&&ContainsCopy(d.Root,"Return to the game"),"open snapshot retires once");
        }
        using(var d=BuildOutputReview(item,s.Output)){
            var replacement=new OutputSample(p,g.CheckedFiles,s.Run);
            ExpectCoverage(!d.RetainTiming(()=>replacement,when)&&!ContainsCopy(d.Root,"FPS presented median"),
                "same end time cannot substitute a different sample");
        }
        using(var d=BuildOutputReview(item,s.Output)){
            s.Pid++;
            ExpectCoverage(FreshOutput(item,when,out expired)==null&&!expired&&
                !d.RetainTiming(()=>FreshOutput(item),when)&&!ContainsCopy(d.Root,"FPS rendered average"),"wrong PID withdraws open snapshot");
            s.Pid--;
        }
        Func<OutputSample> unexpected=()=>{throw new Exception("retired timing triggered a library lookup");};
        using(var d=BuildOutputReview(item,s.Output)){
            ExpectCoverage(!d.RetainTiming(unexpected,when.AddTicks(-1))&&!ContainsCopy(d.Root,"FPS rendered average"),"future interval withdrawn");
        }
        using(var d=BuildOutputReview(item,s.Output)){
            d.WatchTiming(unexpected);
            d.Dispose();
            ExpectCoverage(!d.RetainTiming(unexpected,when),"disposed dialog ignores a queued tick");
        }
        using(var d=BuildOutputReview(item,s.Output)){
            var started=s.Started;var run=s.Run;
            s.Started=started.AddMinutes(1);s.Run=s.Pid+"-"+s.Started.Ticks;
            ExpectCoverage(!d.RetainTiming(()=>FreshOutput(item),when)&&!ContainsCopy(d.Root,"FPS presented median"),
                "reused PID and changed process start invalidate the original timing");
            s.Started=started;s.Run=run;
        }
        Console.WriteLine("PASS delayed and disposed checks skip library lookups, reused PID retires timing");
        ExpectCoverage(!OutputSample.TooOld(when,when.AddSeconds(7),when.AddSeconds(7),TimeSpan.FromSeconds(3))&&
            OutputSample.TooOld(when,when.AddSeconds(7),when.AddSeconds(6),TimeSpan.FromSeconds(3).Add(TimeSpan.FromTicks(1)))&&
            OutputSample.TooOld(when,when,when,TimeSpan.FromSeconds(11)),"capture age and monotonic expiry under skew");
        Console.WriteLine("PASS open timing retirement, clock skew, PID changes and frozen snapshot identity");
        var stale=when.AddSeconds(10).AddTicks(1);
        ExpectCoverage(FreshOutput(item,stale,out expired)==null&&expired,"withdraw rates after ten seconds");
        using(var d=BuildOutputReview(item,null,null,expired)){
            RenderCheck(d.Root,folder,"Expired-timing",650,460,1);
            ExpectCoverage(ContainsCopy(d.Root,"Timing expired")&&ContainsCopy(d.Root,"Output unknown")&&
                ContainsCopy(d.Root,"Return to the game")&&!ContainsCopy(d.Root,"FPS presented median"),"expired action without stale FPS");
        }
        ExpectCoverage(FreshOutput(item,when.AddSeconds(10),out expired,true)==s.Output&&!expired,"card deadline inclusive");
        var noRead=games.Select<Game,Game>(game=>{throw new Exception("stale card walked the inventory");});
        ExpectCoverage(s.Output.ForReview(g,s,noRead,stale,true,out expired)==null&&expired,"old card skips inventory");
        ExpectCoverage(s.Output.ForReview(g,s,noRead,when.AddSeconds(12),true,out expired)==null&&!expired,"retired session skips inventory");
        ExpectCoverage(s.Output.ForReview(g,s,noRead,when.AddTicks(-1),true,out expired)==null&&!expired,"future sample skips inventory");
        s.ChangedProfile=true;
        ExpectCoverage(FreshOutput(item,stale,out expired,true)==null&&!expired,"changed profile cannot label old timing");
        s.ChangedProfile=false;
        games.Add(ExampleTitle(45));
        ExpectCoverage(FreshOutput(item,when,out expired,true)==null&&!expired&&
            FreshOutput(item,stale,out expired)==null&&!expired,"duplicate blocks live card and detailed expiry claim");
        games.RemoveAt(games.Count-1);
        Console.WriteLine("PASS card timing deadline, skipped stale inventory and unique renderer detail");
        s.ChangedProfile=true;
        ExpectCoverage(FreshOutput(item,stale,out expired)==null&&!expired,"changed profile cannot claim expired timing");
        s.ChangedProfile=false;
        ExpectCoverage(FreshOutput(item,when.AddSeconds(12),out expired)==null&&!expired,"foreground observation expired");
        observedLaunch=LaunchTicket.Create(g,null,games,true,s.Started.AddSeconds(-1));
        latestLaunch=new LaunchTrace();
        ExpectCoverage(TraceFor(g)==latestLaunch&&OutputTrace(item)==null,"unbound launch trace cannot accompany active timing");
        var originalKey=item.Key;item.Key="stale";
        ExpectCoverage(OutputTrace(item)==null,"rebound card cannot inherit old trace");
        item.Key=originalKey;
        ClearTrace();
        var trace=new LaunchTrace();
        trace.Mark("Play check started");trace.Mark("Store dispatch");trace.Mark("Store returned");
        trace.Mark("Renderer detected");trace.Mark("Game in foreground");
        using(var d=BuildOutputReview(item,null,trace)){
            RenderCheck(d.Root,folder,"Launch-detail-fixture",650,690,1);
            ExpectCoverage(ContainsCopy(d.Root,"Store dispatch")&&ContainsCopy(d.Root,"Output unknown")&&
                ContainsCopy(d.Root,"Game seen in focus")&&ContainsCopy(d.Root,"Store → renderer")&&ContainsCopy(d.Root,"5 minutes")&&
                !ContainsCopy(d.Root,"FPS presented median"),"mere launch has no measured rate");
        }
        shelf.SetRemember(false);ExpectCoverage(FreshOutput(item)==null,"opt-out");
        shelf.SetRemember(true);games.Add(ExampleTitle(45));
        ExpectCoverage(FreshOutput(item)==null,"duplicate renderer");
        games.RemoveAt(games.Count-1);timeline.End(s);
        ExpectCoverage(FreshOutput(item)==null,"retire at end");
        games.Remove(g);timeline.Clear();Hardware.Current=original;
        Console.WriteLine("PASS matched Encore dialog, separate rates, opt-out, duplicate renderer and retired observation");
    }
    void OutputTests(string folder){
        var version=Get<TextBlock>("releaseNumber");
        ExpectCoverage(version.Text=="v"+ProductRelease&&version.ToolTip.ToString().Contains(FileIdentity)&&
            Text==ReleaseLabel&&version.ActualWidth>0&&version.ActualHeight>0&&tray.Text.Contains(ProductRelease),"visible build and tray");
        var check=HomeControl("Output check for Aurora Ridge");
        ExpectCoverage(check!=null&&check.IsTabStop&&check.Focusable&&AutomationProperties.GetItemStatus(check).Contains("Verify"),"verification keyboard target");
        foreach(var color in new[]{Purple,Muted,Green,Amber,White})
            ExpectCoverage((Luminance(color)+.05)/(Luminance(Surface)+.05)>=4.5,"card contrast");
        FocusManager.SetFocusedElement(view,check);
        refreshHome();
        ExpectCoverage(HomeControl("Output check for Aurora Ridge")==check&&FocusManager.GetFocusedElement(view)==check,"refresh retains logical focus");
        var game=games[0];
        Func<PlayItem> card=()=>DescribePlay(game,null,shelf,launcherApps);
        using(var d=BuildOutputReview(card(),null)){
            RenderCheck(d.Root,folder,"Verify",650,460,1);
            ExpectCoverage(ContainsCopy(d.Root,"Output unknown")&&ContainsCopy(d.Root,"LSFG is an external fallback"),"unmeasured LSFG guide");
        }
        var launch=new LaunchTrace();
        launch.Mark("Store dispatch");launch.Mark("Process observation unavailable");
        using(var d=BuildOutputReview(card(),null,launch)){
            ExpectCoverage(ContainsCopy(d.Root,"Observation unavailable")&&ContainsCopy(d.Root,"Check the running executable")&&
                !ContainsCopy(d.Root,"Use borderless mode"),"one diagnostic for unavailable observation");
        }
        game.Info.Protected=true;game.FGState=FgSetting.Saved;
        ExpectCoverage(CheckAction(card())=="Choose one generator"&&!card().CanLaunch,"protected overlapping setup");
        game.Info.Protected=false;game.FGState=FgSetting.Unchecked;
        game.Deferred=true;
        ExpectCoverage(CheckAction(card())=="Check drive"&&!card().CanLaunch,"cached action");
        game.Deferred=false;
        var scan=new ScanRun();scan.Finish(null,new List<string>(),1,3);
        ExpectCoverage(scan.Partial&&scan.Details.Contains("1 incomplete")&&scan.Details.Contains("3 cached"),"partial status");
        ExpectCoverage(!scan.Details.Contains("No scan warnings")&&scan.Details.Contains("F5"),"partial scan provides a single next step");
        var offline=new ScanRun();offline.ObservedRoot(false);offline.ObservedRoot(true);
        offline.Finish(null,new List<string>(),0,1);
        ExpectCoverage(offline.Partial&&offline.Summary.StartsWith("Drive unavailable")&&offline.Details.Contains("1 cached entry")&&
            !offline.Details.Contains("No scan warnings"),"missing drive survives successful second root");
        var cachedOnly=new ScanRun();cachedOnly.Finish(null,new List<string>(),0,1);
        ExpectCoverage(cachedOnly.Partial&&cachedOnly.Summary.StartsWith("Cached entries")&&!cachedOnly.Details.Contains("Drive unavailable"),
            "unknown drive status with cached records");
        var stopped=new ScanRun();stopped.ObservedRoot(false);stopped.Finish(new IOException("test stop"),new List<string>(),1,2);
        ExpectCoverage(stopped.Failed&&stopped.Summary.StartsWith("Scan stopped")&&stopped.Details.Contains("test stop")&&
            !stopped.Details.Contains("2 cached"),"failed scan does not claim counts from a previous scan");
        var clean=new ScanRun();clean.ObservedRoot(true);clean.Finish(null,new List<string>());
        ExpectCoverage(!clean.Partial&&clean.Details.Contains("No scan warnings"),"clean scan report");
        Console.WriteLine("PASS Inventory reports missing drives, cached gaps and stopped scans without contradictory advice");
        homeSearch.Text="Aurora";
        var host=Controls.OfType<System.Windows.Forms.Integration.ElementHost>().Single();
        var handle=host.Handle;
        var source=PresentationSource.FromVisual(view);
        ExpectCoverage(source!=null,"WPF input source");
        var escape=new KeyEventArgs(Keyboard.PrimaryDevice,source,Environment.TickCount,Key.Escape){RoutedEvent=Keyboard.PreviewKeyDownEvent};
        homeSearch.RaiseEvent(escape);
        ExpectCoverage(escape.Handled&&homeSearch.Text=="","Escape clears query");
        Console.WriteLine("PASS output guide, stacked routes, drive hold, keyboard Escape, tab stop, logical focus, card contrast and partial scan");
    }
    void ExerciseCoverage(string folder){
        Hardware.Current=Hardware.Classify("NVIDIA GeForce RTX 5060");
        shotAvailable=false;
        string[] titles={"Aurora Ridge","Bright Harbor","Crimson Trails","Drift Signal","Echo Lake","Frost Circuit","Glass Valley","Halcyon","Ion Runner","Juniper","Kepler","Last Light"};
        games=games.Take(titles.Length).ToList();
        ObservedCheck(folder);
        for(int i=0;i<titles.Length;i++){
            var game=games[i];game.Name=titles[i];
            if(i<5){
                game.External="LSFG";game.Scaling=new ScalingLink{Target=144,File=game.Exe,Shared=i<3};
            }else if(i<8){game.PairFixture();game.FGState=FgSetting.Saved;}
        }
        games[0].SavedChoice=ScalingChoice.PreferExternal;
        games[8].FGState=FgSetting.Conflict;
        games[9].SavedChoice=ScalingChoice.Paused;
        games[10].FoundSR=true;
        games[11].Info.Protected=true;
        var scan=new ScanRun();
        scan.Preview(games,true);
        StartProgress(scan);busy=true;PlayHome();
        CaptureCoverage(folder,"Rescan",940,560);
        var staleTitle=HomeControl("Filter incoming titles by Aurora Ridge");
        ExpectCoverage(staleTitle!=null&&scan.Read().Previous&&ContainsCopy(globalBody,"Out of date"),"stale preview label");
        scan.Preview(games,false);
        InvokeControl(staleTitle);
        ExpectCoverage(homeSearch.Text==""&&!scan.Read().Previous,"old snapshot inert");
        scan.Stage("Inspecting game folders",games);
        for(int i=0;i<7;i++)scan.Advance();
        paintScan();
        var preview=HomeControl("Filter incoming titles by Bright Harbor");
        scan.Stage("Checking other launchers",games,false);paintScan();
        ExpectCoverage(preview==HomeControl("Filter incoming titles by Bright Harbor"),"same fresh titles retain keyboard targets across phases");
        InvokeControl(preview);
        ExpectCoverage(homeSearch.Text=="Bright Harbor"&&HomeControl("Play Bright Harbor")==null&&!checkingLaunch,"filter without launch");
        homeSearch.Text="Echo";InvokeControl(preview);
        ExpectCoverage(homeSearch.Text=="Echo","detached title inert");
        Console.WriteLine("PASS immediate rescan preview, manifest refresh, stale title rejection and search-only interaction");
        homeSearch.Text="ri";paintScan();
        CaptureCoverage(folder,"Scan");
        ExpectCoverage(homeQuery=="ri"&&HomeControl("Play Aurora Ridge")==null,"read-only scan search");
        foreach(var game in games)game.Install.Name=game.Name;
        scan.AllowStart();scan.Offer(games);paintScan();
        ExpectCoverage(HomeControl("Check and play Bright Harbor via Steam")!=null&&
            HomeControl("Filter incoming titles by Bright Harbor")==null,"startup shortcut visible without a duplicate chip");
        CaptureCoverage(folder,"QuickPlay");
        var quickClear=HomeControl("Clear startup search");
        InvokeControl(quickClear);
        ExpectCoverage(homeSearch.Text==""&&quickClear.Visibility==Visibility.Collapsed&&!checkingLaunch&&
            HomeControl("Check and play Aurora Ridge via Steam")!=null,"clear startup query without dispatch");
        CaptureCoverage(folder,"QuickPlay-Compact",940,560);
        homeSearch.Text="ri";
        scan.BeginAutomation();paintScan();
        ExpectCoverage(HomeControl("Check and play Bright Harbor via Steam")==null,"review window closed");
        EndProgress(scan,null,new List<string>());busy=false;PlayHome();
        InvokeControl(quickClear);
        ExpectCoverage(homeSearch.Text=="ri","carry query");
        Console.WriteLine("PASS startup search clear, six choices, handoff and detached controls");
        homeSearch.Text="no such item in fixture";
        var reset=HomeControl("Reset Play filters");
        InvokeControl(reset);
        ExpectCoverage(homeSearch.Text==""&&HomeControl("Reset Play filters")==null,"recovery removed from real results");
        homeSearch.Text="Bright Harbor";InvokeControl(reset);
        ExpectCoverage(homeSearch.Text=="Bright Harbor","detached recovery cannot reset a later search");
        homeSearch.Clear();
        Console.WriteLine("PASS Play empty-state recovery mounted only for zero matches, detached reset inert");
        InvokeControl(HomeControl("Pin Aurora Ridge"));
        OutputTests(folder);
        CaptureCoverage(folder,"Play");
        CaptureCoverage(folder,"Compact",940,560);
        InvokeControl(HomeControl("Switch to compact game list"));
        ExpectCoverage(denseHome&&HomeControl("Switch to game covers")!=null,"list mode mounted");
        CaptureCoverage(folder,"List",940,560);
        QuickFind();
        CaptureCoverage(folder,"QuickFind",940,560);
        ExpectCoverage(finder!=null&&Math.Abs(finder.ActualWidth-view.ActualWidth)<1&&
            Math.Abs(finder.ActualHeight-view.ActualHeight)<1&&
            Get<Border>("rail").ActualWidth<90,"finder spans both columns without resizing navigation");
        CloseFind();
        Console.WriteLine("PASS compact Quick Find covers the whole window without moving the sidebar");
        InvokeControl(HomeControl("Switch to game covers"));
        ExpectCoverage(!denseHome&&HomeControl("Switch to compact game list")!=null,"covers restored");
        RenderCheck(view,folder,"Compact-150",940,560,1.5);
        var primary=HomeControl("Play Aurora Ridge");
        ExpectCoverage(primary!=null&&primary.TranslatePoint(new Point(0,primary.ActualHeight),view).Y<540,"compact actions visible");
        LayoutForPlay(1240,804);
        ExpectCoverage(HomeControl("Coverage In-game FG, 3")!=null&&HomeControl("Coverage Manual choices, 2")!=null,"coverage distribution");
        InvokeControl(HomeControl("Coverage LSFG fallback, 5"));
        ExpectCoverage(page==HealthPage&&HomeControl("Guide for Kepler")==null,"cross-page routing");
        InvokeControl(HomeControl("Guide for Aurora Ridge"));
        CaptureCoverage(folder,"Guide");
        ExpectCoverage(HomeControl("Review choices for Aurora Ridge")!=null&&HomeControl("Pause setup for Aurora Ridge")==null,"existing choice protected");
        InvokeControl(HomeControl("Coverage Manual choices, 2"));
        ExpectCoverage(HomeControl("Guide for Juniper")!=null&&HomeControl("Guide for Bright Harbor")==null,"overlap filter");
        InvokeControl(HomeControl("Coverage Unverified, 4"));
        healthSearch.Text="Kepler";InvokeControl(HomeControl("Guide for Kepler"));
        ExpectCoverage(HomeControl("Pause setup for Kepler")!=null,"pause discoverable");
        games[10].SavedChoice=ScalingChoice.Paused;refreshAfterAudit();
        InvokeControl(HomeControl("Guide for Kepler"));
        ExpectCoverage(HomeControl("Pause setup for Kepler")==null,"withdraw stale pause");
        healthSearch.Clear();
        OpenHealthGroup(-1);
        CaptureCoverage(folder,"Health");
        CaptureCoverage(folder,"Health-compact",940,560);
        var audit=HomeControl("Check LSFG");
        ExpectCoverage(audit!=null&&audit.TranslatePoint(new Point(audit.ActualWidth,0),view).X<940,"compact audit visible");
        InvokeControl(audit);
        ExpectCoverage(auditToken!=null,"rule audit started");
        Navigate(PlayPage);
        ExpectCoverage(auditToken==null,"audit cancelled on navigation");
        LayoutForPlay(1240,804);
        var g=games[0];
        ExpectCoverage(!g.RuleChanged,"detached audit cannot apply");
        var stale=new HealthEntry(this,g,DateTime.UtcNow);
        g.RuleChanged=true;
        ExpectCoverage(!stale.Current(this,DateTime.UtcNow)&&!HealthMatch(g,15)&&HealthMatch(g,13)&&
            RouteFor(SetupResult.Describe(g,Hardware.Current,null))==Coverage.Unknown,"rule drift reaches Play and Library");
        g.RuleChanged=false;
        g.FGState=FgSetting.Saved;
        ExpectCoverage(RouteFor(SetupResult.Describe(g,Hardware.Current,null))==Coverage.Unknown,"conflict not counted");
        g.FGState=FgSetting.Unchecked;g.Scaling.NeedsProof=true;
        ExpectCoverage(RouteFor(SetupResult.Describe(g,Hardware.Current,null))==Coverage.Unknown,"proof pending");
        var native=games[5];
        ExpectCoverage(RouteFor(SetupResult.Describe(native,Hardware.Classify(),null))==Coverage.Unknown,"uncertain adapter");
        ExpectCoverage(RouteFor(SetupResult.Describe(native,Hardware.Current,null,true))==Coverage.Unknown,"inaccessible setting");
        Console.WriteLine("PASS dashboard counts, combined filters, guide, hold withdrawal, conflict, unverified output and scan search handoff");
    }
    void ExerciseEncoreParity(string folder){
        Hardware.Current=Hardware.Classify("NVIDIA GeForce RTX 3080");
        shotAvailable=false;
        games=Enumerable.Range(31,5).Select(ExampleTitle).ToList();
        string[] titles={"Aurora Ridge","Bright Harbor","Crimson Trails","Drift Signal","Echo Lake"};
        for(int i=0;i<games.Count;i++){
            games[i].Name=titles[i];
            if(i<4)games[i].SampleRoute();
        }
        games[1].FGState=games[2].FGState=FgSetting.WaitingFile;
        games[3].FGState=FgSetting.Unsupported;
        games[3].Preference=new GameFrameSettings.Preference{ReaderIssue="Check the settings file before applying an override.",State=FgSetting.Unsupported};
        var r=ExampleTitle(201);r.SampleRoute();r.AppId=r.Info.Id=r.Install.Id="2909400";
        r.FGState=FgSetting.Unsupported;
        r.Preference=new GameFrameSettings.Preference{ReaderIssue=GraphicsSwitch.MissingRebirthHook,State=r.FGState};
        var review=LibrarySetup(r);
        ExpectCoverage(review.Group==SetupGroup.Review&&review.Title=="Check FG in game"&&
            review.Detail.Contains("optional")&&RouteFor(review)==Coverage.Unknown&&!review.CanPlay,"Rebirth hook applies only to override");
        r.Preference.Undo=true;
        ExpectCoverage(!GraphicsSwitch.CheckInGame(r),"existing undo preserved");
        r.Preference.Undo=false;r.FGState=FgSetting.Conflict;
        ExpectCoverage(LibrarySetup(r).Title=="Conflicting settings","stacking warning still takes priority");
        foreach(string id in new[]{"1903340","2272250"}){
            var g=ExampleTitle(202);g.SampleRoute();g.AppId=g.Info.Id=g.Install.Id=id;g.FGState=FgSetting.WaitingFile;
            g.Name=id=="1903340"?"Clair Obscur: Expedition 33":"Forgive Me Father 2";
            var card=DescribePlay(g,null,shelf,launcherApps);
            ExpectCoverage(card.Title=="Settings file missing"&&card.First&&!card.Configured,"absence cannot establish first use");
            using(var dialog=BuildOutputReview(card,null)){
                RenderCheck(dialog.Root,folder,"Settings-"+id,650,460,1);
                ExpectCoverage(ContainsCopy(dialog.Root,id=="1903340"?"Sandfall":"FMF2")&&ContainsCopy(dialog.Root,"Check DLSS settings"),"show expected profile and next action");
            }
        }
        Console.WriteLine("PASS missing game settings, expected locations, optional Rebirth override and competing generation hold");
        Navigate(PlayPage);
        ExpectCoverage(NextStep(LibrarySetup(games[1])).Contains("Check DLSS settings")&&
            NextStep(LibrarySetup(games[3])).Contains("override"),"actionable missing file and override");
        CaptureCoverage(folder,"Encore-Play");
        ExpectCoverage(HomeControl("Encore 4 installed")!=null&&HomeControl("Encore 1 FG saved")!=null&&
            HomeControl("Encore 3 to check")!=null&&HomeControl("Coverage Unverified, 4")!=null,"distinct file and request counts");
        ExpectCoverage(HomeControl("Encore 4 installed").IsTabStop,"keyboard Encore breakdown");
        InvokeControl(HomeControl("Encore 4 installed"));
        ExpectCoverage(page==HealthPage&&coverageFilter==Coverage.EncoreFiles&&games.Take(4).All(x=>HomeControl("Guide for "+x.Name)!=null)&&
            HomeControl("Guide for Echo Lake")==null,"all and only Encore files");
        CaptureCoverage(folder,"Encore-Health",1100,900);
        InvokeControl(HomeControl("Encore 3 to check"));
        ExpectCoverage(HomeControl("Guide for Aurora Ridge")==null&&games.Skip(1).Take(3).All(x=>HomeControl("Guide for "+x.Name)!=null)&&
            HomeControl("Guide for Echo Lake")==null,"pending excludes saved and unrelated");
        CaptureCoverage(folder,"Encore-Compact",940,560);
        InvokeControl(HomeControl("Encore 1 FG saved"));
        ExpectCoverage(HomeControl("Guide for Aurora Ridge")!=null&&games.Skip(1).All(x=>HomeControl("Guide for "+x.Name)==null),"saved subset");
        Navigate(0);filter=8;Filter();
        ExpectCoverage(list.Items.Count==1&&list.Items[0]==games[0],"Configured counts only saved routes");
        filter=ProfileFilter;Filter();
        ExpectCoverage(list.Items.Count==4,"retained file inventory filter");
        filter=7;Filter();
        CaptureCoverage(folder,"Encore-Library",1040,752);
        ExpectCoverage(games[1].LibraryStatus.Contains("Settings file missing")&&games[3].LibraryStatus.Contains("Override unavailable")&&
            games[0].LibraryDot!=games[1].LibraryDot&&games[0].LibraryDot!=games[3].LibraryDot,"per-game reasons");
        var shortcut=Get<Button>("libraryEncore");
        ExpectCoverage(list.Items.Count==4&&shortcut.IsVisible==count.IsVisible&&shortcut.Visibility==Visibility.Visible&&
            AutomationProperties.GetName(shortcut)=="Encore   ·   4 installed   /   1 FG saved","Library filter parity");
        InvokeControl(shortcut);
        ExpectCoverage(page==HealthPage&&coverageFilter==Coverage.EncoreFiles&&HomeControl("Encore 1 FG saved")!=null,"Library drilldown");
        failedChecks.Add(games[0]);refreshAfterAudit();
        ExpectCoverage(HomeControl("Encore 0 FG saved")!=null,"unreadable audit withdraws request");
        Navigate(PlayPage);LayoutForPlay(1240,804);
        ExpectCoverage(HomeControl("Encore 4 to check")!=null&&HomeControl("Encore 0 FG saved")!=null,"failure persists on Play");
        Navigate(0);
        ExpectCoverage(AutomationProperties.GetName(shortcut).Contains("0 FG saved"),"failure persists in Library");
        failedChecks.Remove(games[0]);games[1].FGState=FgSetting.Saved;
        Navigate(PlayPage);LayoutForPlay(1240,804);
        ExpectCoverage(HomeControl("Encore 2 FG saved")!=null&&HomeControl("Encore 2 to check")!=null,"recovered read and new saved request");
        games[0].FGState=FgSetting.Conflict;refreshHome();
        ExpectCoverage(HomeControl("Encore 1 FG saved")!=null&&HomeControl("Encore 3 to check")!=null,"conflict removes saved credit");
        Console.WriteLine("PASS Encore parity across Play, Library and Health, 4 installed / 1 saved, drilldowns, audit failure, recovery and conflict");
    }
    static void LaunchBoundaryTests(string home){
        ExpectCoverage(RefreshGate.Evidence(240,0,0,.5).Contains("unavailable")&&
            RefreshGate.Evidence(240,1,31,.5).Contains("below")&&RefreshGate.Evidence(240,1,151,.5).Contains("above")&&
            RefreshGate.Evidence(240,101,1,.5).Contains("unavailable"),"submission evidence distinct from FG");
        var trace=new LaunchTrace();
        trace.Mark("Helper process present");trace.Mark("Helper process present");
        ExpectCoverage(trace.Details().Split('\n').Length==1&&trace.Advice().Contains("unknown"),"first observation only");
        trace.Mark("Scaling window observed");
        ExpectCoverage(trace.Advice().Contains("unknown"),"surface cannot prove generation");
        trace.Mark("Helper requested");
        ExpectCoverage(trace.Intervals()==""&&trace.Observation()=="Scaling window seen","no invented time for reversed or missing stages");
        var ordered=new LaunchTrace();
        ordered.Mark("Play check started");ordered.Mark("Store dispatch");ordered.Mark("Renderer detected");
        ordered.Mark("Game in foreground");ordered.Mark("Helper requested");ordered.Mark("Scaling window observed");
        ExpectCoverage(ordered.Intervals().Split('·').Length==4&&!ordered.Intervals().Contains("FPS"),"ordered first observation intervals only");
        trace.Mark("Helper exited during startup");
        ExpectCoverage(trace.Advice().Contains("stopped"),"early failure takes priority");
        ExpectCoverage(LaunchTrace.Interval(-1)==0&&LaunchTrace.Interval(0)==250&&LaunchTrace.Interval(29999)==250&&
            LaunchTrace.Interval(30000)==1000&&LaunchTrace.Interval(90000)==0,"bounded foreground probes");
        var now=DateTime.UtcNow;var session=new ScalingSession();
        var locked=new IOException("locked",unchecked((int)0x80070020));
        foreach(int seconds in new[]{1,2,4,20}){
            session.ReadFailure(now,locked);
            ExpectCoverage(!session.Due(now.AddSeconds(seconds).AddMilliseconds(-1))&&session.Due(now.AddSeconds(seconds)),"sharing delay");
            now=now.AddSeconds(seconds);
        }
        session=new ScalingSession();session.ReadFailure(now,new UnauthorizedAccessException());
        ExpectCoverage(!session.Due(now.AddSeconds(5)),"access denied never accelerates");
        session.BindRule(new ScalingLink());session.BindRule(new ScalingLink());
        ExpectCoverage(session.Due(now),"refreshed rule clears prior retry wait");
        session.Sent(now,true);session.Observe(now,true);session.Observe(now,false);session.ReadFailure(now,locked);
        session.BindRule(new ScalingLink());
        ExpectCoverage(!session.Due(now.AddDays(1)),"manual exit stays closed");
        Console.WriteLine("PASS launch boundaries, no FPS inference, failure priority, bounded probes, sharing backoff and manual exit");
        var root=Directory.CreateDirectory(Path.Combine(home,"index-test","common")).FullName;
        string path=Path.Combine(home,"index-test","libraryfolders.vdf");
        File.WriteAllText(path,"libraryA");
        string original=IndexPreview.Scope(root,new[]{"C:"},true);
        File.WriteAllText(path,"libraryB");
        ExpectCoverage(original!=null&&IndexPreview.Scope(root,new[]{"C:"},true)!=original,"same-size library move");
        var data=Enumerable.Range(1,100).Select(i=>ExampleTitle(i)).ToList();
        var complete=new HashSet<Game>();var consumed=new HashSet<Game>();
        Catalog.Pipeline(data,g=>{lock(complete)complete.Add(g);},g=>{
            lock(complete)ExpectCoverage(complete.Contains(g)&&consumed.Add(g),"snapshot ownership");
        });
        ExpectCoverage(consumed.Count==100,"every item prepared once");
        bool media=false;
        try{Catalog.Pipeline(data,g=>{},g=>{throw new IOException("fault",unchecked((int)0x8007045D));});}
        catch(IOException e){media=Game.DiskFault(e);}
        ExpectCoverage(media,"consumer failure cancels queued work");
        MustRefuse(()=>Catalog.Pipeline(data,g=>{throw new IOException("stale");},g=>{}));
        Console.WriteLine("PASS index revision, bounded profile pipeline, handoff ordering, producer errors and media failure");
    }
    internal static void TestCoverage(){
        string home=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"fd-"+Guid.NewGuid().ToString("N"))).FullName;
        string old=RuntimeSet.Home;var gpu=Hardware.Current;
        try{
            RuntimeSet.Home=home;
            ChoiceTests(home);ScanTests();LaunchBoundaryTests(home);
            using(var deck=new Deck(home,true))deck.TestFirstPlay(home);
            using(var deck=new Deck(home,true))deck.ExerciseEncoreParity(Environment.GetEnvironmentVariable("FRAMEDECK_PREVIEWS"));
            using(var deck=new Deck(home,true))deck.ExerciseCoverage(Environment.GetEnvironmentVariable("FRAMEDECK_PREVIEWS"));
        }finally{RuntimeSet.Home=old;Hardware.Current=gpu;Directory.Delete(home,true);}
    }
}
