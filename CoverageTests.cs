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
    void TestFirstFilters(){
        var scan=new ScanRun();
        var g=ExampleTitle(1);
        g.Install.Name=g.Name;
        var live=new System.Collections.Generic.List<Game>{g};
        activeScan=scan;busy=true;
        try{
            using(var first=firstPlay=new FirstPlay(this,scan)){
                first.Size=new System.Drawing.Size(800,480);
                scan.Cached(new[]{"Stardust","STARDUST",g.Name,new string('x',101),"bad\nlabel"});
                first.UpdateOffers(true);
                var cached=first.FirstResult;
                ExpectCoverage(cached!=null&&cached.Text=="Stardust"&&cached.Tag==null&&first.Count==0&&
                    cached.AccessibleName=="Filter cached title Stardust"&&
                    first.Controls.OfType<System.Windows.Forms.Button>().Count(b=>b.Enabled&&b.AccessibleDescription!=null&&
                        b.AccessibleDescription.StartsWith("Search only"))==2,
                    "cached titles are bounded unique filters, never eligible controls");
                first.ObserveControls();
                ExpectCoverage(scan.NeedsObservation(false),"a detached cached filter must not count as a ready control");
                first.Choose(cached);
                ExpectCoverage(!checkingLaunch&&lastLaunch==default(DateTime)&&first.Query.Text=="",
                    "filter cannot invoke launch");
                first.FilterTitle(cached);
                ExpectCoverage(first.Query.Text=="Stardust"&&first.Query.SelectionStart==8&&first.Count==0,
                    "selecting a cached result fills search only");
                first.Query.Clear();
                scan.Preview(live,false);
                first.FilterTitle(cached);
                ExpectCoverage(first.Query.Text=="","new title generation retires a pending filter click");
                first.UpdateOffers(false);
                var pending=first.FirstResult;
                ExpectCoverage(pending.Text==g.Name&&pending.AccessibleName=="Filter incoming title "+g.Name&&
                    pending.Tag==null&&first.Count==0,"fresh name without an offer stays search only");
                scan.AllowStart();scan.Offer(live);
                first.FilterTitle(pending);
                ExpectCoverage(first.Query.Text=="","offer arrival invalidates the prior title filter");
                first.UpdateOffers(false);
                var offer=first.FirstResult;
                ExpectCoverage(first.Count==1&&offer!=pending&&offer.Tag is ScanRun.StartTitle&&!pending.Enabled,
                    "fresh offer uses a distinct control");
                var neighbor=first.MoveResult(offer,System.Windows.Forms.Keys.Right) as System.Windows.Forms.Button;
                ExpectCoverage(neighbor!=null&&neighbor.Text=="Stardust"&&neighbor.Tag==null&&
                    first.MoveResult(neighbor,System.Windows.Forms.Keys.Left)==offer&&
                    first.MoveResult(pending,System.Windows.Forms.Keys.Up)==null,"mixed grid skips a retired button");
                first.FilterTitle(pending);first.FilterTitle(offer);first.Choose(pending);
                ExpectCoverage(first.Query.Text==""&&!checkingLaunch&&lastLaunch==default(DateTime),
                    "stale clicks cannot transfer between filters and launch offers");
                first.Query.Text="star";
                var late=first.FirstResult;
                ExpectCoverage(late!=null&&late.Text=="Stardust"&&late.AccessibleName.Contains("cached")&&first.Count==0,
                    "an incoming store list does not hide other cached results");
                first.Size=new System.Drawing.Size(940,560);
                ExpectCoverage(late.Right<=first.Width&&late.Bottom<=first.Height&&late.CanSelect==first.Visible,
                    "filter stays within the resized first window");
                scan.RetireCache();first.FilterTitle(late);first.UpdateOffers(false);
                ExpectCoverage(first.Query.Text=="star"&&first.FirstResult==null&&!late.Enabled,"retired cache stays inert");
                first.Query.Clear();scan.FailStart();first.UpdateOffers(false);
                ExpectCoverage(first.FirstResult==null&&first.Count==0&&!checkingLaunch&&lastLaunch==default(DateTime),
                    "a failed preview cannot reappear as filter or launch");
            }
        }finally{busy=false;activeScan=null;firstPlay=null;}
        Console.WriteLine("PASS First Play filter-only titles survive other stores, retire on drift and never become launch controls");
    }

    void TestFirstPlay(string folder){
        TestFirstFilters();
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
            var top=first.FirstResult;
            var below=first.MoveResult(top,System.Windows.Forms.Keys.Down) as System.Windows.Forms.Button;
            var across=first.MoveResult(top,System.Windows.Forms.Keys.Right) as System.Windows.Forms.Button;
            ExpectCoverage(below!=null&&across!=null&&below.TabIndex==top.TabIndex+3&&across.TabIndex==top.TabIndex+1&&
                first.MoveResult(below,System.Windows.Forms.Keys.Up)==top&&first.MoveResult(top,System.Windows.Forms.Keys.Up)==first.Query&&
                first.MoveResult(across,System.Windows.Forms.Keys.Left)==top&&first.MoveResult(below,System.Windows.Forms.Keys.Down)==below,
                "arrow keys follow the grid and Up returns to search");
            first.Query.Text="Example 1";
            var target=first.Controls.OfType<System.Windows.Forms.Button>().First(b=>b.Enabled&&b.Tag!=null);
            ExpectCoverage(target.Text=="Example 1"&&first.Count==4,"exact cold hit before similar names");
            int indexed=first.Indexed;
            first.Query.Text="example";
            first.Query.Text="Example 1";
            first.ObserveControls();
            ExpectCoverage(indexed==input.Count&&first.Indexed==indexed&&first.Count==4&&scan.NeedsObservation(false),
                "reuse title keys across queries without reporting disconnected controls");
            var req=BeginLaunch("Test check");
            ExpectCoverage(first.Count==0&&!first.Query.Enabled,"cold launch locks input");
            CancelLaunch();
            ExpectCoverage(req.Cancelled&&checkingLaunch&&first.Query.Enabled&&first.Count==0,
                "search reopens on Escape before the worker returns without enabling another launch");
            first.Query.Text="Example 2";
            first.UpdateOffers(true);
            ExpectCoverage(first.Count==0&&lastLaunch==default(DateTime),"typing while cancelled cannot launch");
            ExpectCoverage(!FinishLaunch(req,scan)&&first.Query.Enabled,"cold cancellation restores search");
            ExpectCoverage(first.Query.Text=="Example 2"&&first.Count>0&&!checkingLaunch,
                "new query survives worker cleanup and can offer a fresh check");
            var replacement=BeginLaunch("Replacement");
            ExpectCoverage(!FinishLaunch(req,scan)&&checkingLaunch&&!first.Query.Enabled,"late completion cannot unlock replacement");
            CancelLaunch();
            ExpectCoverage(!FinishLaunch(replacement,scan)&&first.Query.Enabled,"replacement cancellation");
            first.Query.Text="Example 1";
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
        picks.OpenDesktop(System.Diagnostics.Stopwatch.GetTimestamp());
        ExpectCoverage(picks.CanOverlapLaunchers,"desktop can group unclaimed launcher folders");
        var choice=picks.Read().Choices.Single();
        ExpectCoverage(choice.Name=="Example 1"&&!picks.Claim(new ScanRun.StartTitle(candidates[0])),"only current unique games");
        ExpectCoverage(picks.Claim(choice)&&!picks.CanOverlapLaunchers&&!picks.BeginAutomation()&&!picks.Claim(choice),"launch wins, writes wait");
        ExpectCoverage(picks.MayDispatch,"claimed launch survives automatic handoff");
        picks.FailStart();ExpectCoverage(!picks.MayDispatch,"fault cancels launch");
        picks=new ScanRun();picks.AllowStart();picks.Offer(candidates);choice=picks.Read().Choices.Single();
        ExpectCoverage(picks.BeginAutomation()&&!picks.Claim(choice),"automation wins, detached choices inert");
        var replaced=new ScanRun();
        replaced.AllowStart();replaced.Offer(candidates);
        var original=replaced.Read().Choices.Single();
        ExpectCoverage(replaced.Claim(original)&&replaced.StillSelected(original),"claim exactly one live instance");
        replaced.Offer(new List<Game>());
        ExpectCoverage(replaced.Read().Choices==null&&!replaced.Claim(original)&&!replaced.MayDispatch&&
            !replaced.StillSelected(original),"empty refresh retires both selection and running check");
        replaced.Offer(candidates);
        var refreshed=replaced.Read().Choices.Single();
        ExpectCoverage(refreshed!=original&&!replaced.Claim(original)&&replaced.Claim(refreshed)&&
            !replaced.StillSelected(original)&&replaced.StillSelected(refreshed),"same title and build cannot revive a previous check");
        replaced.FailStart();
        ExpectCoverage(!replaced.StillSelected(refreshed)&&!replaced.BeginAutomation(),"failed check stays held");
        Console.WriteLine("PASS Quick Play replaces offers atomically and invalidates obsolete checks");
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
        var window=new ScanRun.FolderWindow();
        window.Include(60,88);window.Include(35,102);window.Include(10,45);window.Include(73,81);
        ExpectCoverage(window.Elapsed==92&&window.Tail==29,"out-of-order starts and straggler");
        var offline=new Game{Deferred=true,AppId="457123",Library="Q:\\missing library",Name="Never print title"};
        ExpectCoverage(Catalog.IndexOnly(offline),"folderless ID");
        offline.Root=offline.Library;
        ExpectCoverage(!Catalog.IndexOnly(offline),"rooted record is not index only");
        offline.Root=null;offline.Deferred=false;
        ExpectCoverage(!Catalog.IndexOnly(offline),"unknown path is not index only");
        offline.Deferred=true;
        var queued=new List<Game>(batch){offline};
        var cachedRun=new ScanRun();
        var written=new HashSet<Game>();
        Catalog.Pipeline(queued,g=>{},g=>ExpectCoverage(written.Add(g),"repeated snapshot"),cachedRun);
        cachedRun.Finish(null,new List<string>(),0,1);
        ExpectCoverage(written.SetEquals(queued)&&cachedRun.Partial&&!cachedRun.Details.Contains(offline.Library)&&
            !cachedRun.Details.Contains(offline.AppId)&&!cachedRun.Details.Contains(offline.Name),"complete and redacted");
        if(Environment.ProcessorCount>=4){
            int expected=Catalog.FolderReaders(batch.Count,Environment.ProcessorCount,true);
            ExpectCoverage(cachedRun.Details.Contains("64 system drive, 0 other, 1 index only")&&
                cachedRun.Details.Contains("up to "+expected+" workers"),"local startup budget with a deferred ID");
            var bg=new ScanRun();
            Catalog.InspectGames(queued,g=>{},false,bg);
            bg.Finish(null,new List<string>());
            ExpectCoverage(bg.Details.Contains("up to 3 workers"),"background budget");
            string second=Path.GetPathRoot(Environment.SystemDirectory).StartsWith("Q:",StringComparison.OrdinalIgnoreCase)?"R:":"Q:";
            var others=Enumerable.Range(0,5).Select(n=>new Game{Root=second+"\\other"+n}).ToArray();
            var mixed=new ScanRun();
            var combined=queued.Concat(others).ToList();
            int usingOther=0;
            written.Clear();
            Catalog.InspectGames(combined,g=>{
                bool external=others.Contains(g);
                if(external)ExpectCoverage(System.Threading.Interlocked.Increment(ref usingOther)==1,"secondary drive concurrency");
                lock(written)ExpectCoverage(written.Add(g),"duplicate mixed row");
                if(external){Thread.Sleep(1);System.Threading.Interlocked.Decrement(ref usingOther);}
            },true,mixed);
            mixed.Finish(null,new List<string>());
            ExpectCoverage(written.SetEquals(combined)&&usingOther==0&&mixed.Details.Contains("5 other, 1 index only")&&
                mixed.Details.Contains("up to 3 workers"),"physical secondary work stays serial");
            bool cachedError=false;
            try{Catalog.Pipeline(queued,g=>{if(g==offline)throw new IOException("disk",unchecked((int)0x8007045D));},g=>{},new ScanRun());}
            catch(Exception ex){cachedError=Game.DiskFault(ex);}
            ExpectCoverage(cachedError,"do not swallow a fault from the serial worker");
        }
        Console.WriteLine("PASS Cache-only startup budget, out-of-order scan tail, secondary serialization and fault propagation");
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
        var beforeFocus=dispatch.Concat(new[]{"Renderer detected","Helper process present","Game in foreground","Scaling window observed"}).ToArray();
        ExpectCoverage(new LaunchEvidence(beforeFocus,true).Helper=="UNKNOWN"&&
            new LaunchEvidence(seen.Concat(new[]{"Helper process present"}).ToArray(),true,2).Helper=="UNKNOWN"&&
            !observed(new[]{"Helper exited during startup"}).Exited&&
            !observed(new[]{"Helper exited during startup","Helper requested"}).Exited,
            "a helper before focus, unknown contract or unattributed exit cannot establish session state");
        foreach(var pair in new[]{
            new {Events=new[]{"Helper requested"},Expected="Check the tray"},
            new {Events=new[]{"Helper process present"},Expected="Check Auto Scale"},
            new {Events=new[]{"Helper process present","Scaling window observed"},Expected="Compare both overlay counters"},
            new {Events=new[]{"Helper requested","Helper start failed"},Expected="startup error"},
            new {Events=new[]{"Helper requested","Helper exited during startup"},Expected="scaling helper exited"}
        }){
            var reading=observed(pair.Events);
            var optical=new CheckReport(false,false,false,false,false,true,CheckReport.Selection.External,"UNKNOWN",reading);
            ExpectCoverage(optical.Text.Contains(pair.Expected)&&optical.Text.Contains("Generated FPS".PadRight(21)+"unknown"),
                "helper phase chooses a specific optical check without generated frames");
            var requested=new CheckReport(false,false,false,false,false,true,CheckReport.Selection.Fallback,"UNKNOWN",reading);
            ExpectCoverage(requested.Text.Contains(pair.Expected)&&requested.Text.Contains("optical-flow fallback requested")&&
                requested.Text.Contains("Generated FPS".PadRight(21)+"unknown"),
                "an explicit fallback request keeps the same optical next step");
            var other=new CheckReport(false,false,false,false,false,true,CheckReport.Selection.InGame,"UNKNOWN",reading);
            if(!reading.Exited&&reading.Helper!="FAILED")
                ExpectCoverage(!other.Text.Contains(pair.Expected),"do not transfer optical setup advice to the in-game route");
        }
        Console.WriteLine("PASS Requested optical route preserves all five helper actions without a generated rate");
        Console.WriteLine("PASS Optical evidence v1 checks focus, version, causal order, unknown FPS and actionable reports");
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
    void TimingCardChecks(string folder,TimingPreview snapshot,DateTime now){
        var grid=new System.Windows.Controls.StackPanel();
        var display=RatePanel(grid,true);
        bool held;
        Func<DateTime,string> reason=time=>snapshot.DashboardIssue(time,out held);
        snapshot.Running=snapshot.StableStatus=true;
        snapshot.Chart.Estimated=1700;
        display(snapshot,true,false,reason(now));
        ExpectCoverage(ContainsCopy(grid,"Rendered FPS")&&ContainsCopy(grid,"Presentation FPS")&&
            ContainsCopy(grid,"matching interval")&&ContainsCopy(grid,50.0.ToString("F1"))&&
            ContainsCopy(grid,100.0.ToString("F1"))&&!ContainsCopy(grid,"1700")&&ContainsCopy(grid,"display output unknown"),
            "dashboard reads renderer timings and measured batch median, never calculated output");
        RenderCheck(grid,folder,"Rates-aligned",340,376,1);
        RenderCheck(grid,folder,"Rates-aligned-150",340,376,1.5);
        var later=now.AddSeconds(11);
        var old=snapshot.DashboardIssue(later,out held);
        display(snapshot,true,held,old);
        ExpectCoverage(held&&ContainsCopy(grid,"Last focused")&&!ContainsCopy(grid,"Live"),"held is not live");
        snapshot.Scene.FromMs=75;
        display(snapshot,true,false,reason(now));
        ExpectCoverage(!ContainsCopy(grid,100.0.ToString("F1"))&&ContainsCopy(grid,"Different windows"),"unmatched intervals stay separate");
        snapshot.Scene.FromMs=0;
        snapshot.CsvOnly=true;
        string csv=reason(now);
        display(snapshot,true,false,csv);
        ExpectCoverage(csv!=null&&ContainsCopy(grid,"CSV only")&&ContainsCopy(grid,"launch unverified")&&
            !ContainsCopy(grid,100.0.ToString("F1"))&&!ContainsCopy(grid,"1700"),"unbound chart has no presentation or estimate");
        RenderCheck(grid,folder,"Rates-unverified",340,376,1);
        snapshot.CsvOnly=false;
        display(snapshot,true,false,EnhancementEvidence.ResolveOverlap);
        ExpectCoverage(ContainsCopy(grid,"Unverified")&&!ContainsCopy(grid,100.0.ToString("F1")),"overlap withholds paired rate");
        display(null,false,false,null);
        ExpectCoverage(!ContainsCopy(grid,50.0.ToString("F1"))&&!ContainsCopy(grid,"matching interval"),"source removed clears both metrics");
        snapshot.Running=snapshot.StableStatus=false;
        Console.WriteLine("PASS dashboard real timing, aligned batch median, CSV-only, held, mismatch, overlap and withdrawal");
    }
    void VerifyReviewDialog(string folder){
        string path=Path.Combine(Path.GetTempPath(),"fd-approval-"+Guid.NewGuid().ToString("N")+".bin");
        File.WriteAllBytes(path,new byte[524288]);
        try{
            foreach(bool cancelAtHandoff in new[]{true,false})
            using(var receipt=new RendererReceipt(path,SettingsSweep.Identity(path),true))
            using(var dialog=new RendererReviewDialog(receipt,"Save Adaptive profile",
                "Example game\nGame.exe\n\nShared (2 paths) · 144 FPS → Individual · 120 FPS\nOther paths keep their settings. A backup will be saved.\n\nUndo is available until you close this editor or save again.","Save profile")){
                var approve=ActionsIn(dialog.Root).Single(b=>Object.Equals(b.Content,"Save profile"));
                ExpectCoverage(!approve.IsEnabled&&approve.Focusable,"save disabled before initial review");
                var old=SynchronizationContext.Current;
                try{
                    SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
                    Action drain=delegate{
                        var frame=new System.Windows.Threading.DispatcherFrame();
                        var timeout=System.Diagnostics.Stopwatch.StartNew();
                        var tick=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(15)};
                        tick.Tick+=delegate{if(!dialog.Checking||timeout.ElapsedMilliseconds>5000)frame.Continue=false;};
                        try{tick.Start(); System.Windows.Threading.Dispatcher.PushFrame(frame);}finally{tick.Stop();}
                        ExpectCoverage(!dialog.Checking,"bounded approval worker");
                    };
                    dialog.BeginPreview();drain();
                    ExpectCoverage(approve.IsEnabled&&!receipt.Held&&ContainsCopy(dialog.Root,"Review changes")&&
                        ContainsCopy(dialog.Root,"recheck the executable"),"ready preview leaves renderer unlocked");
                    if(!cancelAtHandoff){
                        RenderCheck(dialog.Root,folder,"Scaling-review",640,535,1);
                        RenderCheck(dialog.Root,folder,"Scaling-review-150",640,535,1.5);
                    }
                    approve.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    if(cancelAtHandoff){
                        // Delay dispatcher delivery until the read has completed, then simulate Escape.
                        ExpectCoverage(SpinWait.SpinUntil(()=>receipt.Held,5000),"worker completed off dispatcher");
                        dialog.CancelCheck();
                        drain();
                        ExpectCoverage(!receipt.Held&&dialog.DialogResult==System.Windows.Forms.DialogResult.Cancel,
                            "cancellation wins even after worker success");
                        continue;
                    }
                    drain();
                    ExpectCoverage(!approve.IsEnabled&&receipt.Held&&dialog.DialogResult==System.Windows.Forms.DialogResult.OK,
                        "asynchronous approval hands off verified handle");
                }finally{SynchronizationContext.SetSynchronizationContext(old);}
            }
            var change=GameFrameSettings.UndoReview.Describe("Amber Coast",@"D:\Library\Amber Coast\Game.exe",
                @"D:\Profiles\Amber Coast\Saved\Config\Windows\GameUserSettings.ini","bEnableDLSSFrameGeneration   True → False",false);
            using(var proof=new RendererReceipt(path,SettingsSweep.Identity(path),true))
            using(var review=new RendererReviewDialog(proof,"Undo DLSS FG",change,"Restore and pause","Review the current game setting and its backup")){
                var old=SynchronizationContext.Current;
                try{
                    SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
                    review.BeginPreview();
                    var frame=new System.Windows.Threading.DispatcherFrame();
                    var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(15)};
                    var watch=System.Diagnostics.Stopwatch.StartNew();
                    timer.Tick+=delegate{if(!review.Checking||watch.ElapsedMilliseconds>5000)frame.Continue=false;};
                    try{timer.Start();System.Windows.Threading.Dispatcher.PushFrame(frame);}finally{timer.Stop();}
                    var action=ActionsIn(review.Root).Single(b=>Object.Equals(b.Content,"Restore and pause"));
                    ExpectCoverage(action.IsEnabled&&action.Focusable&&!proof.Held&&ContainsCopy(review.Root,"True → False")&&
                        ContainsCopy(review.Root,"Allow edits")&&ContainsCopy(review.Root,"GameUserSettings.ini"),"precise undo preview");
                    RenderCheck(review.Root,folder,"Undo-review",640,535,1);
                    RenderCheck(review.Root,folder,"Undo-review-150",510,490,1.5);
                }finally{SynchronizationContext.SetSynchronizationContext(old);}
            }
            using(var proof=new RendererReceipt(path,SettingsSweep.Identity(path),true))
            using(var review=AutoInstall.SetupChoice.CreateDialog(proof,"Amber Coast",
                "Back up and remove Encore. Switch to LSFG Adaptive after verifying the game is closed."+
                "\n\nGame setup   ·   Automatic → Keep LSFG (optical flow)"+
                "\nSetup pauses first. Output remains unverified.\n\nD:\\Library\\Amber Coast\\Game.exe",AutoInstall.SetupEffect.Fallback)){
                var prior=SynchronizationContext.Current;
                try{
                    SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
                    var action=ActionsIn(review.Root).Single(b=>Object.Equals(b.Content,"Switch to LSFG"));
                    ExpectCoverage(!action.IsEnabled&&action.Focusable,"no setup approval before a baseline");
                    review.BeginPreview();
                    var frame=new System.Windows.Threading.DispatcherFrame();
                    var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(15)};
                    var watch=System.Diagnostics.Stopwatch.StartNew();
                    timer.Tick+=delegate{if(!review.Checking||watch.ElapsedMilliseconds>5000)frame.Continue=false;};
                    try{timer.Start();System.Windows.Threading.Dispatcher.PushFrame(frame);}finally{timer.Stop();}
                    ExpectCoverage(action.IsEnabled&&!proof.Held&&ContainsCopy(review.Root,"optical flow")&&
                        ContainsCopy(review.Root,"unverified")&&ContainsCopy(review.Root,"Game.exe"),
                        "setup review shows the route, scope and executable before approval");
                    RenderCheck(review.Root,folder,"Setup-proof",640,535,1);
                    RenderCheck(review.Root,folder,"Setup-proof-150",510,490,1.5);
                }finally{SynchronizationContext.SetSynchronizationContext(prior);}
            }
            Console.WriteLine("PASS undo exact setting, recovery and keyboard-ready review at compact and normal size");
            using(File.Open(path,FileMode.Open,FileAccess.Write,FileShare.None)){}
        }finally{File.Delete(path);}
        Console.WriteLine("PASS offscreen scaling review, async approval, unlocked decision, bounded handoff and release");
    }
    void TestStartupReport(string folder) {
        long sec=System.Diagnostics.Stopwatch.Frequency;
        long start=System.Diagnostics.Stopwatch.GetTimestamp()-sec*3;
        var run=new ScanRun();
        run.ControlsReady(start+sec/4,false);
        run.OpenDesktop(start);
        run.ControlsReady(start-1,true);
        ExpectCoverage(!run.NeedsObservation(false)&&run.NeedsObservation(true),"search is independent of actionable offers");
        ExpectCoverage(run.NeedsObservation(false,true),"a usable search box is separate from a title filter");
        run.ControlsReady(start+sec*3/8,false,true);
        run.ControlsReady(start+sec*4/8,false,true);
        ExpectCoverage(!run.NeedsObservation(false,true)&&run.NeedsObservation(true,true),
            "search-only observations cannot qualify as a Check and play button");
        run.ControlsReady(start+sec/2,true);
        run.ControlsReady(start+sec,true);
        run.InterfaceHandoff(start+sec,start+sec+sec/4);
        run.InterfaceHandoff(start+sec,start+sec);
        run.RecordUi("Before launch",start-1,start+sec*2);
        run.RecordUi("Reversed",start+sec,start);
        run.RecordUi("Attaching interface",start+sec,start+sec+sec/5);
        run.RecordUi("Building early Play",start+sec+sec/5,start+sec+sec/4);
        run.Finish(null,new List<string>(),1);
        var first=run.Startup().ToArray();
        ExpectCoverage(run.FilterObservation=="First search-only title · 375 ms"&&first.Length==4&&
            run.Report.Contains(run.FilterObservation),"first title callback is separate from the comparable series");
        ExpectCoverage(run.HasStartup&&first[0].Milliseconds==250&&first[1].Milliseconds==500&&
            first[2].Milliseconds>=3000&&first[2].Label.Contains("Partial")&&first[3].Milliseconds<0&&run.TransferMs==250&&
            !run.NeedsObservation(true)&&ScanRun.ValueOf(first[3])=="Not observed","partial inventory, first observations, no inferred callback");
        long now=System.Diagnostics.Stopwatch.GetTimestamp();
        ScanRun.InitialArt art=null;
        run.PlayCallback(start,now,create=>art=create(2));
        run.PlayCallback(start,now+sec);
        run.RecordUi("After callback",start,now);
        ExpectCoverage(run.SlowUi.Contains("Attaching interface")&&run.SlowUi.Contains("200 ms")&&
            !run.Report.Contains("Before launch")&&!run.Report.Contains("Reversed")&&!run.Report.Contains("After callback")&&
            run.Report.Contains("Building early Play"),"ignore invalid UI intervals and show longest measured step");
        ExpectCoverage(run.CoversPending&&run.Startup().Last().Milliseconds==(now-start)*1000/sec,
            "one full callback with artwork still pending");
        art.Observe(ScanRun.CoverState.Image,now+sec/4);
        art.Observe(ScanRun.CoverState.Fallback,now+sec/2);
        ExpectCoverage(!run.CoversPending&&run.CoverSummary.Contains("1 fallback")&&run.Report.Contains("Play startup from app entry"),
            "art is separate from controls and inventory");
        using(var dialog=new ScanDetailsDialog(run)) {
            ExpectCoverage(ContainsCopy(dialog.Root,run.FilterObservation)&&ContainsCopy(dialog.Root,"Filters fill"),
                "startup report distinguishes title filters from verification");
            ExpectCoverage(ContainsCopy(dialog.Root,"Early Check")&&ContainsCopy(dialog.Root,"Typing can pause")&&
                ContainsCopy(dialog.Root,"1 fallback"),"startup overview explains handoff and covers");
            ExpectCoverage(ContainsCopy(dialog.Root,"Longest measured UI step"),"visible UI work warning");
            RenderCheck(dialog.Root,folder,"Play-startup",690,730,1);
            RenderCheck(dialog.Root,folder,"Play-startup-150",510,510,1.5);
            ActionsIn(dialog.Root).Single(b=>Object.Equals(b.Content,"Technical details")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ExpectCoverage(ContainsCopy(dialog.Root,"Play startup from app entry"),"technical timing report");
        }
        var late=new ScanRun();
        late.OpenDesktop(start);
        late.RecordUi("Small",start,start+sec/20);
        late.Finish(null,new List<string>());
        late.ControlsReady(System.Diagnostics.Stopwatch.GetTimestamp(),true);
        late.ControlsReady(System.Diagnostics.Stopwatch.GetTimestamp(),false,true);
        ExpectCoverage(late.FilterObservation=="","late title callbacks must not invent a timestamp");
        late.PlayCallback(start,System.Diagnostics.Stopwatch.GetTimestamp());
        ExpectCoverage(late.SlowUi=="","no warning on short measured work");
        var rows=late.Startup().ToArray();
        ExpectCoverage(rows[0].Label.Contains("full Play")&&rows[0].Milliseconds==rows[3].Milliseconds&&
            rows[1].Milliseconds<0&&late.TransferMs<0,"full search callback cannot invent an early offer");
        var hidden=new ScanRun();
        hidden.OpenDesktop(0);
        hidden.ControlsReady(now,true);
        hidden.Finish(null,new List<string>());
        hidden.PlayCallback(0,System.Diagnostics.Stopwatch.GetTimestamp());
        ExpectCoverage(!hidden.HasStartup&&!hidden.Startup().Any()&&!hidden.Report.Contains("Play startup"),"tray and repeat scans");
        var failed=new ScanRun();
        failed.OpenDesktop(start);
        failed.Finish(new IOException("test"),new List<string>());
        ExpectCoverage(!failed.HasStartup,"failed scans cannot imply a usable library");
        VerifyStartupComparison(folder,run,hidden,failed);
        Console.WriteLine("PASS Title filter callback independent from search, fresh checks, late arrivals and startup comparisons");
        Console.WriteLine("PASS Play startup controls, inventory, handoff, callback, covers and missing evidence");
    }
    void VerifyStartupComparison(string folder,ScanRun run,ScanRun manual,ScanRun failed){
        long sec=TimeSpan.TicksPerSecond;
        ExpectCoverage(StartupTiming.Prefix(sec,sec+sec/4)==250&&StartupTiming.Prefix(0,sec)<0&&
          StartupTiming.Prefix(sec,sec-1)<0&&StartupTiming.Prefix(sec,sec*122)<0,"process clock boundaries");
        long current=StartupTiming.ProcessPrefix(DateTime.UtcNow.ToFileTimeUtc());
        using(var process=System.Diagnostics.Process.GetCurrentProcess()){
            var age=DateTime.UtcNow-process.StartTime.ToUniversalTime();
            ExpectCoverage(current>=0?Math.Abs(current-age.TotalMilliseconds)<2000:age.TotalSeconds>=120,
              "Windows creation time for this isolated runner");
        }
        var observed=run.Reading();
        ExpectCoverage(observed.Partial&&observed.Complete&&observed.Lead<0&&observed.Times[0]==250&&observed.Times[1]==500&&
          observed.Times[4]-observed.Times[3]==500&&observed.Slots==2&&manual.Reading()==null&&failed.Reading()==null,
          "first results include fallback, never invent tray or failed observations");
        var previous=lastScan;var prior=desktopTiming;
        try{
            lastScan=null;desktopTiming=null;
            ReplaceReport(run);ReplaceReport(manual);ReplaceReport(failed);
            ExpectCoverage(desktopTiming!=null&&desktopTiming.Row==observed.Row&&lastScan==failed,
              "rescan retains original numeric desktop snapshot");
            using(var report=new ScanDetailsDialog(failed,desktopTiming))
                ExpectCoverage(ActionsIn(report.Root).Any(b=>Object.Equals(b.Content,"Compare starts")&&b.IsTabStop),
                  "failed rescan keeps original comparison accessible");
        }finally{lastScan=previous;desktopTiming=prior;}
        var frozen=new StartupTiming("2.6.0",false,51,7,80,112,240,2050,2410,2900);
        var before=new StartupTiming("2.5.1",false,51,7,100,200,424,3010,3500,4500);
        var later=new StartupTiming("2.5.1",false,51,7,150,-1,-1,3010,3700,4800);
        var combined=before.Row+"\r\n"+later.Row;
        List<StartupTiming> rows;
        ExpectCoverage(frozen.Compare(combined,out rows)==""&&rows.Count==2&&
          StartupTiming.Range(rows,4,true)==StartupTiming.Ms(4775)+"  ("+4600.ToString("N0")+"–"+4950.ToString("N0")+")"&&
          StartupTiming.Range(rows,0,false)=="Incomplete"&&frozen.At(3,true)==2490,"median and limits use like clocks");
        var five=Enumerable.Range(1,5).Select(i=>new StartupTiming("2.5.1",false,51,7,80,112,240,2050,2410,2700+i*100)).ToList();
        ExpectCoverage(frozen.Compare(String.Join("\n",five.Select(r=>r.Row)),out rows)==""&&
          rows.Count==5&&frozen.Difference(rows,true).Contains("100 ms earlier")&&
          five.Last().Difference(rows,false).Contains("200 ms later")&&five[2].Difference(rows,true).Contains("Same as"),
          "five-run median and direction use a single clock");
        var noArt=new StartupTiming("2.6.0",false,0,0,-1,-1,-1,110,130,-1);
        var emptyEarlier=new StartupTiming("2.6.0",false,0,0,10,-1,-1,110,160,-1);
        ExpectCoverage(noArt.Compare(emptyEarlier.Row,out rows)==""&&noArt.Difference(rows,false).Contains("Full Play callback")&&
          noArt.Difference(rows,false).Contains("30 ms earlier"),"empty page compares only the Play callback");
        foreach(string bad in new[]{frozen.Row,before.Row+"\n"+before.Row,combined.Replace("2.5.1","../"),
            before.Row.Replace(" 51 "," 52 "),before.Row.Replace(" 7 "," 5 "),before.Row.Replace(" 0 51 "," 1 51 "),
            before.Row.Replace(" 3010 "," 9999 "),before.Row.Replace(" 200 "," -1 "),before.Row+"\n"+later.Row.Replace("2.5.1","2.5.0"),
            before.Row.Replace(" 100 "," 120001 "),before.Row+"\n"+new string('a',2049),before.Row+" private-data",
            before.Row.Replace(" 200 "," +200 "),before.Row.Replace(" 200 "," 92233720368547758070 ")})
            ExpectCoverage(frozen.Compare(bad,out rows)!=""&&rows==null,"no misleading partial comparison");
        var missing=new StartupTiming("2.6.0",false,51,7,50,300,400,2400,2700,-1);
        ExpectCoverage(missing.Row==null&&missing.Compare(before.Row,out rows)!=""&&rows==null,"unfinished art has no export");
        using(var dialog=new StartupDialog(frozen)){
            var input=FindTimingInput(dialog.Root);
            ExpectCoverage(input!=null&&input.IsTabStop&&input.MaxLength==2048&&
              AutomationProperties.GetName(input)=="Earlier FrameDeck timing rows","accessible bounded import");
            input.Text=combined;
            ExpectCoverage(ContainsCopy(dialog.Root,"Windows process")&&ContainsCopy(dialog.Root,"2 earlier")&&
                ContainsCopy(dialog.Root,StartupTiming.Ms(4775))&&ContainsCopy(dialog.Root,"Incomplete")&&
              ContainsCopy(dialog.Root,"Simulated timing rows")&&ContainsCopy(dialog.Root,"earlier than the previous median"),"comparison UI");
            RenderCheck(dialog.Root,folder,"Starts",730,710,1);
            RenderCheck(dialog.Root,folder,"Starts-compact",510,515,1.5);
            input.Text=before.Row.Replace(" 100 "," -1 ");
            ExpectCoverage(ContainsCopy(dialog.Root,"Process lead-in excluded")&&
              !ContainsCopy(dialog.Root,StartupTiming.Ms(4775))&&ContainsCopy(dialog.Root,StartupTiming.Ms(4500)),"switch all rows to app entry");
            input.Text="broken";
            ExpectCoverage(ContainsCopy(dialog.Root,"unedited")&&!ContainsCopy(dialog.Root,StartupTiming.Ms(4500)),
              "invalid paste retires earlier chart");
        }
        Console.WriteLine("PASS startup process boundary, cover completion, preserved rescan, timing comparison and incompatible rows");
    }
    static TextBox FindTimingInput(DependencyObject root){
        return root as TextBox??LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>()
            .Select(FindTimingInput).FirstOrDefault(box=>box!=null);
    }
    static void VerifyIndexWait(){
        const string waiting="Waiting for launcher indexes";
        long t=System.Diagnostics.Stopwatch.Frequency;
        var read=new ScanRun.IndexTrace();
        read.Enter(ScanRun.IndexTrace.Source.Registrations,t);
        ExpectCoverage(read.StageTitle(waiting).Contains("GOG")&&
            read.StageTitle("Inspecting game folders")=="Inspecting game folders","source only during a known index wait");
        read.Enter(ScanRun.IndexTrace.Source.EpicLibrary,4*t);
        read.Enter(ScanRun.IndexTrace.Source.EpicManifests,5*t);
        read.Enter(ScanRun.IndexTrace.Source.Recomp,7*t);
        read.Enter(ScanRun.IndexTrace.Source.Folders,8*t);
        read.Enter(ScanRun.IndexTrace.Source.Mapping,9*t);
        read.End(10*t);
        read.Describe(6*t,t,10*t,true);
        ExpectCoverage(read.StageTitle(waiting)==waiting&&read.Summary.Contains("4000 ms after")&&
            read.Summary.Contains("Epic manifests   1000 ms")&&!read.Summary.Contains("GOG")&&
            read.Detail.Contains("Epic manifests   2000 ms   ·   1000 ms after")&&
            read.Detail.Contains("GOG and Ubisoft registrations   3000 ms   ·   0 ms after"),
            "clip crossing and covered sources at the catalog return, stable ties");
        read.Describe(11*t,t,10*t,true);
        ExpectCoverage(read.Summary==""&&read.Detail.Contains("0 ms after"),"fully hidden work cannot blame a launcher");
        read.Describe(t,t,10*t,false);
        ExpectCoverage(read.Summary.Contains("9000 ms of sequential")&&!read.Detail.Contains("after catalog"),
            "sequential discovery has no overlap claim");
        var late=new ScanRun.IndexTrace();
        late.Enter(ScanRun.IndexTrace.Source.Folders,5*t);
        late.End(6*t);
        late.Describe(t,5*t,6*t,true);
        ExpectCoverage(late.Summary.Contains("4000 ms outside")&&!late.Summary.Contains("Launcher folders"),
            "delayed worker start not attributed to the source");
        late.Describe(6*t-t/20,5*t,6*t,true);
        ExpectCoverage(late.Summary==""&&late.Detail.Contains("Launcher folders"),"small waits stay in details");
        var fault=new ScanRun.IndexTrace();
        fault.Enter(ScanRun.IndexTrace.Source.Mapping,2*t);
        fault.Describe(t,t,3*t,true);
        ExpectCoverage(fault.Summary==""&&fault.Detail=="","no completed attribution on interruption");
        fault.Enter(ScanRun.IndexTrace.Source.Folders,t);
        fault.End(3*t);
        fault.Describe(t,t,3*t,true);
        ExpectCoverage(fault.Detail=="","invalid order withheld");
        var empty=new ScanRun.IndexTrace();
        string secret="FD-INDEX-SENTINEL";
        string fake=Path.Combine(Path.GetTempPath(),secret,"steamapps","common");
        long from=System.Diagnostics.Stopwatch.GetTimestamp();
        var records=OtherStores.Read(fake,new string[0],null,empty);
        empty.Describe(from,from,System.Diagnostics.Stopwatch.GetTimestamp(),false);
        ExpectCoverage(records.Count==0&&empty.Detail.Contains("Shortcuts and install matching")&&
            !empty.Detail.Contains(secret)&&!empty.Detail.Contains("Epic"),"empty scope records no private path or phantom provider");
        Console.WriteLine("PASS Launcher source wait clips overlap, separates worker delay and withholds interrupted data");
    }
    void VerifyScanDetails(string folder){
        TestStartupReport(folder);
        VerifyIndexWait();
        var delayed=new ScanRun();
        using(var started=new System.Threading.ManualResetEventSlim()){
            bool waiting=false;
            delayed.ReadIndexes(
                delegate {
                    delayed.Stage("Inspecting game folders");
                    ExpectCoverage(started.Wait(5000),"index worker started");
                },
                delegate {
                delayed.Indexes.Enter(ScanRun.IndexTrace.Source.EpicManifests);
                    started.Set();
                    waiting=System.Threading.SpinWait.SpinUntil(()=>delayed.Read().Stage=="Waiting for launcher indexes",5000);
                waiting=waiting&&delayed.Indexes.StageTitle(delayed.Read().Stage)=="Checking Epic manifests";
                delayed.Indexes.End(System.Diagnostics.Stopwatch.GetTimestamp());
                });
            delayed.Stage("Checking other launchers");
            delayed.Finish(null,new List<string>());
            ExpectCoverage(waiting&&delayed.Stages.Count(t=>t.Label=="Waiting for launcher indexes")==1&&
                delayed.Details.Contains("Wait after catalog"),"live index wait bounded and reported separately");
        }
        ExpectCoverage(delayed.Details.Contains("Epic manifests")&&
            delayed.Indexes.StageTitle("Waiting for launcher indexes")=="Waiting for launcher indexes","live source retires after join");
        var handoff=new ScanRun();
        handoff.Stage("Checking automatic scaling");
        handoff.Stage("Finalizing the library");
        handoff.AwaitWindow(true);
        ExpectCoverage(handoff.Read().Stage=="Waiting for the interface","worker completion retires the scaling label");
        handoff.ReceiveInventory();
        ExpectCoverage(handoff.Read().Stage=="Applying the library","inventory application starts at UI receipt");
        handoff.Finish(null,new List<string>());
        var tail=handoff.Stages.Skip(1).Select(t=>t.Label).ToArray();
        ExpectCoverage(tail.SequenceEqual(new[]{"Checking automatic scaling","Finalizing the library",
            "Waiting for the interface","Applying the library"})&&handoff.Details.Contains("Skipped saving")&&
            handoff.Stages.All(t=>t.Milliseconds>=0),"handoff timing stages and skipped preview");
        var stop=new ScanRun();
        stop.Stage("Reading a folder");
        stop.Finish(new IOException("stopped"),new List<string>());
        ExpectCoverage(!stop.Details.Contains("Waiting for the interface")&&!stop.Details.Contains("Skipped saving"),
            "fault did not complete a handoff");
        Console.WriteLine("PASS Inventory handoff separates worker completion, interface wait and publication");
        var early=new ScanRun();
        bool fault=false;
        try {
            early.ReadIndexes(()=>{throw new InvalidOperationException("catalog");},
                ()=>{throw new IOException("device",unchecked((int)0x8007045D));});
        } catch(IOException ex){fault=Game.DiskFault(ex);}
        ExpectCoverage(fault,"parallel index disk error priority");

        long unit=System.Diagnostics.Stopwatch.Frequency;
        var run=new ScanRun();
        var longest=new Game{Name="Amber Coast",WalkFolders=600,WalkEntries=2100,WalkTicks=unit/2};
        var last=new Game{Name="Stone Circuit",WalkFolders=160,WalkEntries=700,WalkTicks=unit/4};
        run.Folders.RecordInterval(unit,unit*7/4,last);
        run.Folders.RecordInterval(0,unit,longest);
        run.Folders.RecordInterval(unit/2,unit*3/2,new Game{Name="River North",WalkFolders=1});
        longest.Name="Changed";
        string checks=run.Folders.LocalChecks();
        ExpectCoverage(checks.Contains("Amber Coast")&&!checks.Contains("Changed")&&checks.Contains("Stone Circuit")&&
            checks.Contains("ran alone for the final 250 ms")&&checks.Contains("500 ms walking folders"),"longest and last differ, out-of-order completion");
        var gaps=new ScanRun.Work();
        gaps.RecordInterval(0,unit,new Game{Name=@"X:\private\file.exe"});
        gaps.RecordInterval(unit*3,unit*4,new Game{Name="control\nname"});
        ExpectCoverage(gaps.LocalChecks().Contains("ran alone for the final 1000 ms")&&!gaps.LocalChecks().Contains("private")&&
            !gaps.LocalChecks().Contains("control"),"exclude scheduling gaps, paths and controls");
        gaps.RecordInterval(unit*3,unit*4,last);
        ExpectCoverage(!gaps.LocalChecks().Contains("ran alone"),"ties have no isolated tail");
        ExpectCoverage(run.SetupTail=="","unknown setup tail");
        run.Snapshots.RecordInterval(unit,unit*2,null);
        run.Snapshots.RecordInterval(unit,unit*3/2,null);
        run.AssistedSnapshot();run.AssistedSnapshot();
        ExpectCoverage(run.SetupTail.Contains("250 ms")&&run.Assisted==2,"last setup return minus last folder finish");
        run.Indexes.Enter(ScanRun.IndexTrace.Source.EpicManifests,unit);
        run.Indexes.Enter(ScanRun.IndexTrace.Source.Folders,2*unit);
        run.Indexes.End(2*unit+unit*195/1000);
        run.Indexes.Describe(2*unit,unit,2*unit+unit*195/1000,true);
        run.RecordMerge(unit/100,unit/4,unit/25,unit*32/100);
        ExpectCoverage(run.MergeWait.Contains("250 of 320 ms"),"parallel group contributes elapsed join time once");
        var invalid=new ScanRun();
        invalid.RecordMerge(0,unit,unit,unit);
        ExpectCoverage(invalid.MergeWait=="","overlapping merge intervals withheld");
        invalid.RecordMerge(0,unit/100,0,unit/80);
        ExpectCoverage(invalid.MergeWait=="","small merge stays in details");
        run.Finish(null,new List<string>(),1,0);
        ExpectCoverage(run.Report.Contains("2 setup checks"),"report includes setup assistance");
        var partialGame=new Game{Name="Quiet Harbor"};
        partialGame.NoteGap(Game.ScanGap.Linked);
        run.DescribePartial(new List<Game>{partialGame});
        ExpectCoverage(run.Advice.Contains("Linked folder")&&run.Advice.Contains("direct local folder")&&
            !run.Advice.Contains("Check folder access"),"scan guidance reflects link instead of guessing permissions");
        run.FixtureStages(new ScanRun.StageTime("Reading library indexes",140),
            new ScanRun.StageTime("Inspecting game folders",1860),new ScanRun.StageTime("Waiting for launcher indexes",195),
            new ScanRun.StageTime("Checking other launchers",320),new ScanRun.StageTime("Verifying graphics settings",50),
            new ScanRun.StageTime("Checking automatic scaling",235),new ScanRun.StageTime(ScanRun.FinalChecks,2),
            new ScanRun.StageTime("Preparing the saved preview",7),new ScanRun.StageTime(ScanRun.WaitForWindow,6),
            new ScanRun.StageTime("Applying the library",4));
        ExpectCoverage(run.OverviewStages().Length==7&&run.OverviewStages().Last().Milliseconds==19&&
            run.OverviewStages().Sum(s=>s.Milliseconds)==run.Stages.Sum(s=>s.Milliseconds),"short closing steps retain exact total");
        run.Summary="Partial scan  ·  2.8 s";
        ExpectCoverage(!run.Report.Contains("Amber Coast")&&!run.Report.Contains("Stone Circuit"),"local labels stay out of timing output");
        using(var dialog=new ScanDetailsDialog(run,null,true)){
            ExpectCoverage(ContainsCopy(dialog.Root,"Quiet Harbor")&&ContainsCopy(dialog.Root,"Linked folder")&&ContainsCopy(dialog.Root,"Amber Coast")&&
                ContainsCopy(dialog.Root,"Waiting for launcher indexes"),"overview stage, owner and partial");
            ExpectCoverage(ContainsCopy(dialog.Root,"Setup checks finished 250 ms"),"visible setup tail");
            ExpectCoverage(ContainsCopy(dialog.Root,"Launcher folders   195 ms")&&
                !ContainsCopy(dialog.Root,"Epic manifests"),"only the extra wait is featured");
            ExpectCoverage(ContainsCopy(dialog.Root,"Folder checks and worker waits took 250 of 320 ms"),
                "checking other launchers distinct from index read");
            RenderCheck(dialog.Root,folder,"Scan-overview",690,730,1);
            RenderCheck(dialog.Root,folder,"Scan-compact-150",510,510,1.5);
            ExpectCoverage(dialog.ShowEndForTest(),"compact scan report reaches final check");
            RenderCheck(dialog.Root,folder,"Scan-compact-tail-150",510,510,1.5);
            var swap=ActionsIn(dialog.Root).Single(b=>Object.Equals(b.Content,"Technical details"));
            ExpectCoverage(swap.Focusable,"keyboard detail access");
            swap.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ExpectCoverage(ContainsCopy(dialog.Root,"Elapsed time")&&!ContainsCopy(dialog.Root,"Amber Coast"),"technical breakdown");
            ExpectCoverage(ContainsCopy(dialog.Root,"Epic manifests")&&ContainsCopy(dialog.Root,"0 ms after catalog"),
                "details retain hidden source time");
            ExpectCoverage(ContainsCopy(dialog.Root,"Checking overlaps and other work   20 ms")&&
                ContainsCopy(dialog.Root,"Matching profiles and applying entries   40 ms"),"launcher phase wall time breakdown");
            swap.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ExpectCoverage(ContainsCopy(dialog.Root,"Amber Coast"),"return to overview");
            var retry=ActionsIn(dialog.Root).Single(b=>Object.Equals(b.Content,"Rescan (F5)"));
            ExpectCoverage(retry.Focusable&&AutomationProperties.GetAcceleratorKey(retry)=="F5"&&
                AutomationProperties.GetHelpText(retry).Contains("automatic setup")&&
                ContainsCopy(dialog.Root,"Rescan uses your current automatic setup"),"rescan scope visible and accessible");
            retry.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ExpectCoverage(dialog.DialogResult==System.Windows.Forms.DialogResult.Retry,"button returns only a retry request");
        }
        var initialReport=lastScan;
        var oldCheck=launchCheck;
        bool oldBusy=busy,oldStop=diskStopped,oldPolling=polling;
        try{
            lastScan=run;
            ExpectCoverage(CanRetryScan(run),"current idle report eligible");
            lastScan=new ScanRun();
            ExpectCoverage(!CanRetryScan(run),"replaced report cannot rescan");
            lastScan=run;
            busy=true;ExpectCoverage(!CanRetryScan(run),"busy retry");busy=false;
            launchCheck=new LaunchCheck(page,null);ExpectCoverage(!CanRetryScan(run),"launch retry");launchCheck=null;
            polling=true;ExpectCoverage(!CanRetryScan(run),"watch retry");polling=false;
            diskStopped=true;ExpectCoverage(!CanRetryScan(run),"media fault retry");
        }finally{
            lastScan=initialReport;busy=oldBusy;launchCheck=oldCheck;diskStopped=oldStop;polling=oldPolling;
        }
        using(var keys=new ScanDetailsDialog(run,null,true)){
            ExpectCoverage(!keys.RescanKey(Key.F5,System.Windows.Input.ModifierKeys.Control,false)&&
                keys.RescanKey(Key.F5,System.Windows.Input.ModifierKeys.None,true)&&
                keys.DialogResult==System.Windows.Forms.DialogResult.None&&
                keys.RescanKey(Key.F5,System.Windows.Input.ModifierKeys.None,false)&&
                keys.DialogResult==System.Windows.Forms.DialogResult.Retry,"plain F5 requests one rescan");
        }
        using(var held=new ScanDetailsDialog(run)){
            ExpectCoverage(!held.RescanKey(Key.F5,System.Windows.Input.ModifierKeys.None,false)&&
                !ActionsIn(held.Root).Any(b=>Object.Equals(b.Content,"Rescan (F5)")),"no retry while held");
        }
        Console.WriteLine("PASS Partial scan button and F5 request a fresh scan only when offered");
        var queued=new ScanRun();
        queued.Finish(null,new List<string>());
        queued.Summary="Scan report  ·  1.2 s";
        queued.FixtureStages(new ScanRun.StageTime("Inspecting game folders",360),
            new ScanRun.StageTime("Verifying graphics settings",160),
            new ScanRun.StageTime("Checking automatic scaling",88),
            new ScanRun.StageTime(ScanRun.FinalChecks,28),
            new ScanRun.StageTime("Preparing the saved preview",12),
            new ScanRun.StageTime(ScanRun.WaitForWindow,520),
            new ScanRun.StageTime("Applying the library",32));
        ExpectCoverage(queued.OverviewStages().Length==7,"keep slow application steps separate");
        using(var dialog=new ScanDetailsDialog(queued)){
            ExpectCoverage(ContainsCopy(dialog.Root,ScanRun.WaitForWindow)&&ContainsCopy(dialog.Root,"background scan had finished"),
                "a delayed UI callback is distinguished from a slow scan stage");
            RenderCheck(dialog.Root,folder,"Scan-handoff",690,730,1);
            RenderCheck(dialog.Root,folder,"Scan-handoff-150",510,510,1.5);
        }
        Console.WriteLine("PASS scan overview isolates launcher wait, longest and last, ties, schedule gaps, local-only names and keyboard details");
    }

    void CheckSessionComparison(string folder){
        var book=PerformanceJournalTests.ComparisonFixture();
        var run=book.Runs.First();
        bool attached=true;
        using(var d=new SessionCompareDialog("Amber Coast",book,run,()=>attached)){
            RenderCheck(d.Root,folder,"Sessions-compare",740,650,1);
            var older=ActionsIn(d.Root).Single(x=>Object.Equals(x.Content,"Older"));
            var newer=ActionsIn(d.Root).Single(x=>Object.Equals(x.Content,"Newer"));
            var preview=ActionsIn(d.Root).Single(x=>Object.Equals(x.Content,"Export…"));
            ExpectCoverage(older.Focusable&&older.IsEnabled&&!newer.IsEnabled&&preview.Focusable&&
                ContainsCopy(d.Root,"-12.0 FPS")&&AutomationProperties.GetName(older).Contains("baseline"),"comparison default");
            older.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            RenderCheck(d.Root,folder,"Sessions-compare-150",520,510,1.5);
            ExpectCoverage(!older.IsEnabled&&newer.IsEnabled&&ContainsCopy(d.Root,"-24.0 FPS")&&
                ContainsCopy(d.Root,"-20.0 pts")&&ContainsCopy(d.Root,"windows differed"),"older baseline at compact width");
            newer.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ExpectCoverage(ContainsCopy(d.Root,"-12.0 FPS"),"return to latest baseline");
            attached=false;
            ExpectCoverage(!d.Recheck()&&!preview.IsEnabled&&!older.IsEnabled&&!ContainsCopy(d.Root,"-12.0 FPS")&&
                ContainsCopy(d.Root,"Sessions changed"),"detached page withdraws comparison");
        }
        using(var d=new SessionCompareDialog("Amber Coast",book,run,()=>true)){
            book.Clear();
            ExpectCoverage(!d.Recheck()&&!ContainsCopy(d.Root,"Presentation"),"clear while open");
        }
        Console.WriteLine("PASS Sessions baseline navigation, compact comparison and withdrawal");
    }
    void ObservedCheck(string folder){
        CheckSessionComparison(folder);
        TestPrivateReport(folder);
        VerifyReviewDialog(folder);
        VerifyScanDetails(folder);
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
        var unknownHistory=new CheckReport(history,when);
        ExpectCoverage(unknownHistory.Text.Contains("alignment unknown")&&!unknownHistory.Text.Contains("matched historical"),
            "legacy session export never implies matching timing windows");
        using(var pview=new ReportPreview(unknownHistory)){
            RenderCheck(pview.Root,folder,"Session-preview",610,570,1);
        }
        var cardPanel=Stack();
        var drawCard=ResultCard(cardPanel,history,"Simulated history with a deliberately long game title for compact screens",g);
        drawCard();
        RenderCheck(cardPanel,folder,"Session-card",756,280,1);
        RenderCheck(cardPanel,folder,"Session-card-150",756,280,1.5);
        ExpectCoverage(ContainsCopy(cardPanel,"No earlier session")&&!ContainsCopy(cardPanel,"Play again with the same setup"),
            "unverified history cannot recommend repeating an unknown setup");
        var historyButton=ActionsIn(cardPanel).Single(x=>AutomationProperties.GetName(x).StartsWith("Current setup for "));
        ExpectCoverage(historyButton.Focusable&&AutomationProperties.GetHelpText(historyButton).Contains("Session build unknown")&&
            historyButton.TranslatePoint(new Point(historyButton.ActualWidth,historyButton.ActualHeight),cardPanel).X<=756&&
            historyButton.TranslatePoint(new Point(0,historyButton.ActualHeight),cardPanel).Y<=280,"compact session review fits and explains unverified build");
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
        var savedExternal=g.External;
        g.External="LSFG";
        ExpectCoverage(FreshOutput(item)==null,"late scaling overlap hides even an otherwise fresh sample");
        g.External=savedExternal;
        var handoff=new PlayTimeline();
        var late=Evidence(g,when.AddMinutes(-2),when);
        ExpectCoverage(late.Capture(p,late.Pid,when,g.AppId,g.CheckedFiles),"pre-handoff reading");
        g.External="LSFG";
        late.Point=new PerformancePoint();
        ExpectCoverage(handoff.Match(late,handoff.Probe(games,watch),when)&&handoff.LatestActive(key)==late&&
            late.ChangedProfile&&late.Point==null&&late.Output==null&&late.Headline==null&&
            late.ReadingNote==EnhancementEvidence.ResolveOverlap,"current session remains, conflicting timing retired before storage");
        Console.WriteLine("PASS late generator conflict at UI handoff keeps the session and withdraws the reading");
        g.External=savedExternal;
        ExpectCoverage(FreshOutput(item)==s.Output,"current sample returns after test conflict is removed");
        using(var d=BuildOutputReview(item,FreshOutput(item))){
            var secret="fixture-user-private-token";
            var originalName=item.Name;
            var originalDetail=item.Detail;
            item.Name=secret;item.Detail=secret;
            var snapshot=ReportFor(item,s.Output,false,null);
            item.Name=originalName;item.Detail=originalDetail;
            ExpectCoverage(!snapshot.Text.Contains(secret)&&!snapshot.Text.Contains(g.CheckedFiles)&&
                snapshot.Text.Contains("matched sample at preview"),"export excludes raw identifiers and text");
            ExpectCoverage(snapshot.Text.Contains("Rendered average".PadRight(21)+"60.0 FPS")&&
                snapshot.Text.Contains("Presentation median".PadRight(21)+"118.0 FPS")&&
                snapshot.Text.Contains("Rendered P99".PadRight(21)+"22.0 ms")&&
                snapshot.Text.Contains("Intervals >= 50 ms".PadRight(21)+"1")&&
                snapshot.Text.Contains("Software batches".PadRight(21)+"12")&&
                snapshot.Text.Contains("Window match unknown")&&snapshot.Text.Contains("Do not compare rates")&&
                snapshot.Text.Contains("Display output".PadRight(21)+"unknown")&&
                snapshot.Text.Contains("Generated FPS".PadRight(21)+"unknown")&&
                snapshot.Text.Contains("Input latency".PadRight(21)+"unknown")&&
                !snapshot.Text.Contains(s.Run)&&!snapshot.Text.Contains(g.Root)&&!snapshot.Text.Contains("58.0 FPS"),
                "redacted report includes only reviewed software rates and separate quality indicators");
            foreach(var masked in new[]{
                ReportFor(item,s.Output,true,null),ReportFor(item,s.Output,false,null,true),
                ReportFor(item,s.Output,false,null,dispute:SourceDispute.Multipliers),
                new CheckReport(false,false,false,false,true,true,CheckReport.Selection.Enhancement,"CURRENT",null,reviewed:s.Output),
                new CheckReport(false,false,false,false,false,true,CheckReport.Selection.Fallback,"CURRENT",null,reviewed:s.Output),
                new CheckReport(false,false,false,true,false,true,CheckReport.Selection.Enhancement,"CURRENT",null,reviewed:s.Output),
                new CheckReport(false,false,false,false,false,true,CheckReport.Selection.Enhancement,"CURRENT",null,conflict:true,reviewed:s.Output)
            })ExpectCoverage(!masked.Text.Contains("Rendered average")&&!masked.Text.Contains("118.0 FPS")&&
                !masked.Text.Contains("Rendered P99")&&!masked.Text.Contains("matched sample at preview"),
                "retired, conflicting, mismatched or held reports reveal no readings");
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
        TimingCardChecks(folder,preview,when);
        var paired=new OutputSample(preview,g.CheckedFiles,s.Run);
        ExpectCoverage(paired.Paired&&paired.WindowSummary.Contains("30 s"),"verified matched duration");
        var timingReport=ReportFor(item,paired,false,null);
        ExpectCoverage(timingReport.Text.Contains("Same sample window")&&timingReport.Text.Contains("compare rendered P99")&&
            timingReport.Text.Contains("Presentation median".PadRight(21)+"100.0 FPS"),"matched report tells how to compare repeat runs");
        bool linkedReading=true;
        using(var share=new ReportPreview(timingReport,()=>paired.StillCurrent(()=>linkedReading?paired:null,DateTime.UtcNow),true)){
            ExpectCoverage(share.Recheck()&&ContainsCopy(share.Root,timingReport.Text),"report preview shows exact numeric snapshot");
            RenderCheck(share.Root,folder,"Software-report-150",610,570,1.5);
            linkedReading=false;
            ExpectCoverage(!share.Recheck()&&!ContainsCopy(share.Root,"100.0 FPS")&&
                !ActionsIn(share.Root).Single(b=>Object.Equals(b.Content,"Save text…")).IsEnabled,"lost timing retires preview and save");
            linkedReading=true;
            ExpectCoverage(!share.Recheck(),"a later match cannot resurrect the preview");
        }
        using(var d=BuildOutputReview(item,paired)){
            RenderCheck(d.Root,folder,"Timing-matched",650,620,1);
            ExpectCoverage(ContainsCopy(d.Root,"Same sample window")&&ContainsCopy(d.Root,"compare rendered P99")&&
                !ContainsCopy(d.Root,"40 seconds"),"paired interval offers a repeatable check");
            ExpectCoverage(!d.RetainTiming(()=>null,when)&&!ContainsCopy(d.Root,"30 s")&&
                !ContainsCopy(d.Root,"compare rendered P99"),"withdraw the paired duration and action with the reading");
        }
        interval.FromMs=75;
        var shifted=new OutputSample(preview,g.CheckedFiles,s.Run);
        var separate=ReportFor(item,shifted,false,null);
        ExpectCoverage(separate.Text.Contains("Different windows")&&separate.Text.Contains("Do not compare rates")&&
            separate.Text.Contains("40 s")&&!separate.Text.Contains("compare rendered P99"),"unaligned rates require a retry");
        foreach(var stamp in new[]{when.AddSeconds(-30),when.AddMinutes(1)}){
            var invalid=new OutputSample(new TimingPreview{State=p.State,Chart=chart,
                Scene=new Insights{End=stamp,Factor=2,Samples=30,Batches=12,BatchFps=100}},g.CheckedFiles,s.Run);
            var rejected=new CheckReport(false,false,false,false,false,true,CheckReport.Selection.Enhancement,"CURRENT",null,reviewed:invalid);
            ExpectCoverage(!rejected.Text.Contains("Rendered average")&&!rejected.Text.Contains("matched sample at preview"),
                "timestamp bounds are rechecked even when the status label is current");
        }
        Console.WriteLine("PASS Redacted software timing preview, window limits, conflicts, clock bounds and withdrawal");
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
        trace.Mark("Run ambiguous");
        using(var d=BuildOutputReview(item,null,trace)){
            ExpectCoverage(ContainsCopy(d.Root,"Multiple game processes")&&ContainsCopy(d.Root,"observations are withheld")&&
                !ContainsCopy(d.Root,"Game seen in focus")&&!ContainsCopy(d.Root,"Store → renderer"),"withdraw earlier intervals on identity loss");
        }
        var changing=LaunchTrace.BeginCheck();
        LaunchTrace.CallWindows(changing,false,delegate{});
        var sentAt=DateTime.UtcNow;
        ExpectCoverage(changing.MatchRenderer("test-run",sentAt,sentAt,"test",()=>"test",()=>true,()=>false),"bind launch review");
        changing.Mark("Game window detected");changing.Mark("Game in foreground");
        changing.Mark("Helper requested");changing.Mark("Helper process present");
        var token=new LaunchTrace.Receipt(changing);
        var empty=new LaunchTrace.Receipt(null);
        Func<bool> valid=()=>token.Current(changing);
        ExpectCoverage(empty.Current(null)&&!empty.Current(changing)&&!token.Current(null)&&!token.Current(new LaunchTrace()),
            "cannot acquire or swap a launch during review");
        var helperReport=new CheckReport(false,false,false,false,false,true,CheckReport.Selection.External,"UNKNOWN",changing.Evidence());
        using(var d=BuildOutputReview(item,null,changing))
        using(var activePreview=new ReportPreview(helperReport,valid,true)){
            d.OfferReport(()=>helperReport,valid);
            var save=ActionsIn(activePreview.Root).Single(b=>Object.Equals(b.Content,"Save text…"));
            changing.Mark("Helper process present");
            ExpectCoverage(activePreview.Recheck()&&save.IsEnabled&&d.RetainCheck(valid)&&ContainsCopy(d.Root,"helper was present"),
                "repeated observations leave the same report valid");
            changing.Mark("Helper exited during startup");
            ExpectCoverage(!d.RetainCheck(valid)&&ContainsCopy(d.Root,"This check changed")&&!ContainsCopy(d.Root,"helper was present")&&
                !activePreview.Recheck()&&!save.IsEnabled&&!ContainsCopy(activePreview.Root,"process observed")&&
                !d.RetainCheck(()=>true)&&!activePreview.Recheck(),"late startup exit retracts stale check and export");
            RenderCheck(d.Root,folder,"Helper-withdrawn",650,500,1);
        }
        using(var updated=BuildOutputReview(item,null,changing)){
            ExpectCoverage(ContainsCopy(updated.Root,"exited during startup"),"a fresh check includes the failure");
            var second=new LaunchTrace.Receipt(changing);
            changing.Mark("Run changed");
            ExpectCoverage(!second.Current(changing)&&changing.Evidence().Mismatch!=null&&
                !updated.RetainCheck(()=>second.Current(changing)),"identity loss retires a reviewed failure too");
        }
        Console.WriteLine("PASS Helper changes retire open output checks and report previews without adopting newer evidence");
        shelf.SetRemember(false);ExpectCoverage(FreshOutput(item)==null,"opt-out");
        shelf.SetRemember(true);games.Add(ExampleTitle(45));
        ExpectCoverage(FreshOutput(item)==null,"duplicate renderer");
        games.RemoveAt(games.Count-1);timeline.End(s);
        ExpectCoverage(FreshOutput(item)==null,"retire at end");
        games.Remove(g);timeline.Clear();Hardware.Current=original;
        Console.WriteLine("PASS matched Encore dialog, separate rates, opt-out, duplicate renderer and retired observation");
    }
    void CheckRunIdentity(string folder){
        var sent=DateTime.UtcNow;
        const string file=@"C:\fixture\game.exe";
        Func<LaunchTrace> begin=delegate{
            var t=LaunchTrace.BeginCheck();LaunchTrace.CallWindows(t,false,delegate{});return t;
        };
        Func<LaunchTrace,string,bool> match=(t,id)=>t.OneCandidate(1)&&
            t.MatchRenderer(id,sent,sent,file,()=>file.ToUpperInvariant(),()=>true,()=>false);
        Func<LaunchTrace,LaunchEvidence> evidence=t=>new LaunchEvidence(t.DiagnosticEvents(),t.SessionKey!=null);
        var trace=begin();
        ExpectCoverage(!trace.OneCandidate(0)&&trace.Observation()=="No renderer seen"&&!trace.OneCandidate(2)&&
            trace.Observation()=="Multiple game processes"&&trace.SessionKey==null&&evidence(trace).Launch=="UNKNOWN","missing versus ambiguous renderer");
        ExpectCoverage(match(trace,"one")&&trace.Observation()=="Renderer seen"&&evidence(trace).Launch=="PROCESS","later unique match after early ambiguity");
        trace.Mark("Game in foreground");trace.Mark("Helper process present");trace.Mark("Scaling window observed");
        ExpectCoverage(evidence(trace).Helper=="SURFACE","positive control before contention");
        ExpectCoverage(!trace.OneCandidate(2)&&!match(trace,"one")&&trace.BindingLost&&trace.Advice().Contains("Sessions"),"second collision cannot reuse a bound trace");
        var withheld=evidence(trace);
        ExpectCoverage(withheld.Uncertain&&withheld.Helper=="UNKNOWN"&&withheld.Launch=="UNKNOWN"&&
            !trace.Timing().Observed.Contains("Renderer to focus")&&trace.Timing().Observed.Contains("Multiple game processes"),"withdraw ambiguous timing and helper evidence");
        var report=new CheckReport(false,false,false,false,false,true,CheckReport.Selection.External,"UNKNOWN",withheld);
        ExpectCoverage(report.Text.Contains("Multiple game processes")&&report.Text.Contains("Sessions")&&
            !report.Text.Contains("scaling window observed")&&!report.Text.Contains(file),"report omits prior helper and path");
        using(var d=new LaunchTimingDialog(trace.Timing(),true)){
            ExpectCoverage(ContainsCopy(d.Root,"Multiple game processes")&&!ContainsCopy(d.Root,"Scaling window seen"),"timing withholds invalid sightings");
            RenderCheck(d.Root,folder,"Handoff-Overlap",570,525,1.5);
        }
        var old=begin();
        ExpectCoverage(!old.MatchRenderer("old",sent.AddTicks(-1),sent,file,()=>{throw new IOException();},()=>true,()=>false)&&
            old.Observation()=="Earlier process seen"&&match(old,"new"),"previous process ignored before path access");
        ExpectCoverage(!match(old,"reused")&&old.Observation()=="Game process changed"&&!match(old,"new"),"PID or start time drift is terminal");
        var other=begin();
        ExpectCoverage(!other.MatchRenderer("b",sent,sent,file,()=>@"D:\other\game.exe",()=>true,()=>false)&&
            other.Observation()=="Different folder seen"&&match(other,"a"),"other install held until exact process");
        var replaced=begin();
        ExpectCoverage(match(replaced,"game"),"file drift control");
        replaced.Mark("Helper process present");
        ExpectCoverage(!replaced.MatchRenderer("game",sent,sent,file,()=>file,()=>false,()=>false)&&
            evidence(replaced).Helper=="UNKNOWN"&&replaced.Observation()=="Renderer changed"&&!match(replaced,"game"),"executable replacement withdraws helper");
        int reads=0;
        var gone=begin();
        ExpectCoverage(!gone.MatchRenderer("exit",sent,sent,file,()=>file,()=>true,()=>++reads==2)&&
            !gone.Has("Renderer detected")&&gone.SessionKey==null,"exit during file check");
        var lost=begin();ExpectCoverage(match(lost,"ok"),"inventory control");lost.Mark("Launch match lost");
        ExpectCoverage(evidence(lost).Launch=="UNKNOWN"&&!match(lost,"ok")&&lost.Timing().Observed.Contains("rescan"),"lost inventory cannot retain evidence");
        Console.WriteLine("PASS Launch attribution holds early mismatches, withdraws broken runs, helper and report evidence");
    }
    void ExerciseRequestTiming(string folder){
        var game=new LaunchTrace();
        game.MarkAt("Play check started",0);game.MarkAt("Worker queued",20);
        game.MarkAt("Worker started",30);game.MarkAt("Fresh inventory match",90);
        game.MarkAt("Worker finished",830);game.MarkAt("UI resumed",845);
        game.MarkAt("Final check",850);game.MarkAt("Store dispatch",900);
        game.MarkAt("Store returned",1200);game.MarkAt("Store returned",1300);
        game.MarkAt("Renderer detected",3700);game.MarkAt("Game in foreground",4200);
        game.MarkAt("Helper requested",4600);game.MarkAt("Helper start returned",4700);
        game.MarkAt("Scaling window observed",6800);game.MarkAt("private diagnostic",6900);
        RememberHandoff(game);
        var report=LastTiming();
        ExpectCoverage(report!=null&&!report.Client&&report.Route=="Quick Play"&&
            report.Before=="900 ms"&&report.Windows=="300 ms"&&report.Checks.Contains("Game and store checks   800 ms")&&
            report.Checks.Contains("Worker queue   10 ms")&&report.Checks.Contains("Waiting for Play   15 ms")&&
            report.Checks.Contains("Final verification   50 ms")&&report.Guidance.Contains("scan report"),"separate selection, checks and Windows return");
        ExpectCoverage(report.Observed.Contains("Return to renderer sighting   2,500 ms")&&
            report.Observed.Contains("Helper start call   100 ms")&&report.Observed.Contains("Return to scaling window   2,100 ms"),"after-return boundaries");
        using(var d=new LaunchTimingDialog(report,true)){
            ExpectCoverage(ContainsCopy(d.Root,"generated FPS")&&!ContainsCopy(d.Root,"private diagnostic"),"observation limits and fixed labels");
            RenderCheck(d.Root,folder,"Handoff-Game",650,650,1);
        }
        var client=LaunchTrace.BeginCheck();
        LaunchTrace.CallWindows(client,true,delegate{
            ExpectCoverage(client.Has("Client dispatch")&&client.Timing()==null,"pending launcher call");
        });
        RememberHandoff(client);
        var receipt=LastTiming();
        ExpectCoverage(receipt!=null&&receipt.Client&&receipt.Observed.Contains("No game observation")&&
            !client.Has("Store dispatch")&&latestLaunch==null&&observedLaunch==null,"launcher only, no game probe");
        using(var d=new LaunchTimingDialog(receipt,true)){
            ExpectCoverage(ContainsCopy(d.Root,"No game launch or output is verified"),"client verification limit");
            RenderCheck(d.Root,folder,"Handoff-Client-150",550,510,1.5);
        }
        var failed=LaunchTrace.BeginCheck();
        bool threw=false;
        try{LaunchTrace.CallWindows(failed,false,delegate{throw new IOException();});}catch(IOException){threw=true;}
        ExpectCoverage(threw&&failed.Has("Store dispatch")&&!failed.Has("Store returned")&&failed.Timing()==null,"failed call has no returned receipt");
        var reverse=new LaunchTrace();
        reverse.MarkAt("Play check started",0);reverse.MarkAt("Store dispatch",30);reverse.MarkAt("Store returned",20);
        ExpectCoverage(reverse.Timing()==null,"reversed Windows return");
        var missing=new LaunchTrace();
        missing.MarkAt("Play check started",0);missing.MarkAt("Worker started",16);
        missing.MarkAt("Renderer detected",50);missing.MarkAt("Store dispatch",100);
        missing.MarkAt("Store returned",400);missing.MarkAt("Worker finished",450);missing.MarkAt("Game in foreground",600);
        var partial=missing.Timing();
        ExpectCoverage(partial!=null&&partial.Checks==""&&!partial.Observed.Contains(" ms")&&partial.Guidance.Contains("Windows call"),"unknown gaps and invalid ordering");
        missing.MarkAt("Client dispatch",700);missing.MarkAt("Client returned",800);
        ExpectCoverage(missing.Timing()==null,"mixed dispatch types are ambiguous");
        shelf.SetRemember(false);
        ExpectCoverage(LastTiming()==null,"forget on opt-out");RememberHandoff(game);shelf.SetRemember(true);
        ExpectCoverage(LastTiming()==null,"no history replay");
        RememberHandoff(game);ClearTrace();ExpectCoverage(LastTiming()==null,"clear on reset");
        using(var d=new LaunchTimingDialog(null,false))ExpectCoverage(ContainsCopy(d.Root,"History is off"),"history disabled");
        Console.WriteLine("PASS Play timing separates selection, worker, dispatch, observations, client-only, failure and reset");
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
        games[3].Scaling.ManualOnly=true;
        games[4].Scaling.ExternalOnly=true;
        games[0].SavedChoice=ScalingChoice.PreferExternal;
        games[8].FGState=FgSetting.Conflict;
        games[9].SavedChoice=ScalingChoice.Paused;
        games[10].FoundSR=true;
        games[11].Info.Protected=true;
        // A worker can fail after both sets of chips were drawn. There is a
        // gap before the dispatcher repaints. Neither old click may edit search.
        var failedFilters=new ScanRun();
        failedFilters.Cached(new[]{"Lost Horizon"});
        failedFilters.Preview(games,false);
        StartProgress(failedFilters);busy=true;PlayHome();
        try{
            var oldLive=HomeControl("Filter incoming titles by Bright Harbor");
            var oldCache=HomeControl("Filter cached title Lost Horizon");
            ExpectCoverage(oldLive!=null&&oldCache!=null,"both kinds of title visible before failure");
            failedFilters.FailStart();
            InvokeControl(oldLive);InvokeControl(oldCache);
            ExpectCoverage(homeSearch.Text==""&&!checkingLaunch,"failed title clicks inert before repaint");
            failedFilters.Preview(games,true);
            failedFilters.Stage("Inspecting game folders",games);
            var stopped=failedFilters.Read();
            ExpectCoverage(stopped.PreviewFailed&&stopped.Names.Length==0&&stopped.Cached.Length==0&&!stopped.Previous,
                "late preview and stage cannot republish failed results");
            paintScan();
            ExpectCoverage(HomeControl("Filter incoming titles by Bright Harbor")==null&&
                HomeControl("Filter cached title Lost Horizon")==null&&ContainsCopy(globalBody,"Early results unavailable"),
                "failed scan clears both kinds of chips and explains why");
        }finally{EndProgress(failedFilters,new IOException("fixture preview failure"),new List<string>());busy=false;}
        Console.WriteLine("PASS Failed scan withdraws both title filters before redraw and rejects late preview callbacks");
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
        homeSearch.Text="Bright Har";
        var chip=HomeControl("Filter incoming titles by Bright Harbor");
        homeSearch.Text="Bright Harb";
        ExpectCoverage(chip!=null&&chip==HomeControl("Filter incoming titles by Bright Harbor"),"reuse chips for the same visible matches");
        homeSearch.Text="";
        preview=HomeControl("Filter incoming titles by Bright Harbor");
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
        const string brightCheck="Check and play Bright Harbor via Steam";
        var kept=HomeControl(brightCheck);
        var keptRequest=kept.Tag as GameArt.CoverRequest;
        foreach(var q in new[]{"rig","righ","right","Bright","Bright Har","Bright Harbor","ri"}){
            homeSearch.Text=q;
            ExpectCoverage(keptRequest!=null&&HomeControl(brightCheck)==kept&&kept.Tag==keptRequest,
                "unchanged offer reuses its control and cannot requeue artwork");
        }
        scan.Offer(games);paintScan();
        ExpectCoverage(HomeControl(brightCheck)!=null&&HomeControl(brightCheck)!=kept&&
            !keptRequest.Active&&kept.Parent==null,"matching name in a new snapshot requires a fresh control");
        InvokeControl(kept);
        ExpectCoverage(!checkingLaunch&&homeSearch.Text=="ri","detached action is inert");
        var replacedCard=HomeControl(brightCheck);
        scan.Offer(new List<Game>());paintScan();
        ExpectCoverage(HomeControl(brightCheck)==null&&replacedCard.Parent==null,"empty refresh clears visible buttons");
        scan.Offer(games);paintScan();
        ExpectCoverage(HomeControl(brightCheck)!=null&&HomeControl(brightCheck)!=replacedCard,"empty list cannot resurrect a selection");
        Console.WriteLine("PASS Quick Play search preserves visible cards and retires replaced artwork and controls");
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
        var coverageToggle=HomeControl("Coverage");
        int beforeCoverage=ActionsIn(globalBody).Count();
        ExpectCoverage(coverageToggle!=null&&coverageToggle.IsTabStop&&AutomationProperties.GetItemStatus(coverageToggle)=="Collapsed"
            &&HomeControl("Coverage In-game FG, 3")==null&&HomeControl("LSFG 2 profile only")==null,"no hidden route controls on Play startup");
        InvokeControl(coverageToggle);
        int addedControls=ActionsIn(globalBody).Count()-beforeCoverage;
        ExpectCoverage(addedControls==10&&AutomationProperties.GetItemStatus(coverageToggle)=="Expanded","coverage creates ten controls only on demand");
        ExpectCoverage(ContainsCopy(globalBody,"Saved or linked 6   ·   Profile only 2   ·   Unverified 4"),
            "two profile-only matches and overlapping holds cannot inflate the saved or linked count");
        var beforeResize=HomeControl("LSFG 2 profile only");
        LayoutForPlay(940,560);
        RenderCheck(view,folder,"Play-Coverage-150",940,560,1.5);
        LayoutForPlay(1240,804);
        var restoredToggle=HomeControl("Coverage");
        ExpectCoverage(restoredToggle!=null&&coverageToggle!=restoredToggle&&beforeResize!=HomeControl("LSFG 2 profile only")
            &&AutomationProperties.GetItemStatus(restoredToggle)=="Expanded","crossing compact height replaces controls and restores expanded Coverage");
        InvokeControl(coverageToggle);InvokeControl(beforeResize);
        ExpectCoverage(page==PlayPage&&expandPlayCoverage&&HomeControl("Coverage")==restoredToggle,
            "retired expansion and route are inert across compact transition");
        coverageToggle=restoredToggle;
        ExpectCoverage(HomeControl("Coverage In-game FG, 3")!=null&&HomeControl("Coverage Manual choices, 2")!=null,"coverage distribution");
        var searchProfile=DescribePlay(games[3],null,shelf,launcherApps);
        ExpectCoverage(searchProfile.Search.Matches(new Terms("optical flow"))&&
          searchProfile.Search.Matches(new Terms("profile only")),"profile-only cards remain searchable by both route and state");
        var formerProfile=HomeControl("LSFG 2 profile only");
        ExpectCoverage(formerProfile!=null&&formerProfile.IsTabStop,"Play offers profile-only filter");
        InvokeControl(coverageToggle);
        InvokeControl(formerProfile);
        ExpectCoverage(page==PlayPage&&!expandPlayCoverage,"collapsed coverage cannot open a filter");
        InvokeControl(coverageToggle);
        ExpectCoverage(HomeControl("LSFG 2 profile only")==formerProfile&&ActionsIn(globalBody).Count()==beforeCoverage+addedControls,
            "reuse the first expansion without duplicate actions");
        Console.WriteLine("PASS Play defers "+addedControls+" Coverage buttons, restores keyboard links and rejects hidden filters");
        InvokeControl(HomeControl("Coverage LSFG fallback, 5"));
        ExpectCoverage(page==HealthPage&&HomeControl("Guide for Kepler")==null,"cross-page routing");
        InvokeControl(coverageToggle);
        ExpectCoverage(page==HealthPage&&expandPlayCoverage,"retired page cannot toggle the next view");
        var only=HomeControl("LSFG 2 profile only");
        ExpectCoverage(only!=null&&only.IsTabStop&&HomeControl("LSFG 3 rules linked")!=null,
          "matching LSFG profiles split without double counting");
        InvokeControl(only);
        ExpectCoverage(coverageFilter==Coverage.ProfileOnly&&HomeControl("Guide for Drift Signal")!=null&&
          HomeControl("Guide for Echo Lake")!=null&&HomeControl("Guide for Aurora Ridge")==null&&
          AutomationProperties.GetItemStatus(only)=="Selected","profile-only drilldown with keyboard status");
        ExpectCoverage(ContainsCopy(globalBody,"Manual check needed")&&ContainsCopy(globalBody,"External rule only"),
          "profile-only rows show the reason before opening the guide");
        InvokeControl(formerProfile);
        ExpectCoverage(coverageFilter==Coverage.ProfileOnly&&HomeControl("LSFG 2 profile only")==only,
          "retired Play filter cannot rebuild Health");
        CaptureCoverage(folder,"Optical-Profiles",1240,804);
        CaptureCoverage(folder,"Optical-Compact",940,560);
        ExpectCoverage(only.TranslatePoint(new Point(only.ActualWidth,only.ActualHeight),view).X<=940&&
          only.TranslatePoint(new Point(0,only.ActualHeight),view).Y<560,"compact LSFG filters visible");
        InvokeControl(HomeControl("LSFG 3 rules linked"));
        ExpectCoverage(coverageFilter==Coverage.OpticalRule&&HomeControl("Guide for Aurora Ridge")!=null&&
          HomeControl("Guide for Drift Signal")==null&&HomeControl("Guide for Echo Lake")==null,
          "linked rule filter excludes profile-only entries");
        games[3].Scaling.ManualOnly=false;refreshAfterAudit();
        ExpectCoverage(HomeControl("LSFG 4 rules linked")!=null&&HomeControl("LSFG 1 profile only")!=null&&
          HomeControl("Guide for Drift Signal")!=null,"a profile change refreshes both filters and selected rows");
        games[3].Scaling.ManualOnly=true;refreshAfterAudit();
        LayoutForPlay(1240,804);
        InvokeControl(HomeControl("Coverage LSFG fallback, 5"));
        Console.WriteLine("PASS LSFG coverage partition, refreshed filters and compact keyboard access");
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
        InvokeControl(HomeControl("Coverage"));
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
        InvokeControl(HomeControl("Coverage"));
        games[0].FGState=FgSetting.Saved;refreshHome();
        InvokeControl(HomeControl("Coverage"));
        ExpectCoverage(HomeControl("Encore 2 FG saved")!=null&&HomeControl("Encore 2 to check")!=null&&HomeControl("Encore 1 FG saved")==null,
            "reopening uses current counts after a hidden update");
        ExpectCoverage(ContainsCopy(globalBody,"Saved or linked 2   ·   Profile only 0   ·   Unverified 3"),
            "summary and expanded Encore filters use the same snapshot");
        Console.WriteLine("PASS Coverage summary partitions saved or linked, profile-only and unverified games without double-counting holds");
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
        ScalingTarget.CheckAge(750);
        session=new ScalingSession();
        foreach(int seconds in new[]{1,2,4,20}){
            try{ScalingTarget.CheckAge(751);throw new Exception("expired game proof accepted");}
            catch(ScalingTarget.Expired ex){session.ReadFailure(now,ex);}
            ExpectCoverage(!session.Consumed&&!session.Due(now.AddSeconds(seconds).AddMilliseconds(-1))&&
                           session.Due(now.AddSeconds(seconds)),"expired proof must be reacquired with bounded retries");
            now=now.AddSeconds(seconds);
        }
        session.Sent(now,true);
        session.ReadFailure(now,new ScalingTarget.Expired());
        ExpectCoverage(!session.Due(now.AddDays(1)),"late expiry cannot retry a helper request");
        Console.WriteLine("PASS Expired game checks back off without issuing or retrying a helper request");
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
    sealed class ReaderProbe:IEnhancementReader {
        public EnhancementSource Source {get;private set;}
        public int Version {get;private set;}
        readonly EnhancementSignal signal;
        internal int Calls;
        internal ReaderProbe(EnhancementSource source,int version,EnhancementSignal value){
            Source=source; Version=version; signal=value;
        }
        internal Exception Error;
        public EnhancementSignal Read(Game g,Hardware gpu){
            Calls++;
            if(Error!=null)throw Error;
            return signal;
        }
    }
    static void ReaderContracts(Game native,Game optical,Hardware gpu,Hardware legacy){
        var first=new NativeSwitchReader();
        var second=new OpticalProfileReader();
        var nativeProbe=new ReaderProbe(EnhancementSource.NativeSwitch,1,EnhancementSignal.Saved);
        var profileProbe=new ReaderProbe(EnhancementSource.OpticalProfile,1,EnhancementSignal.Saved);
        var future=new ReaderProbe(EnhancementSource.NativeSwitch,2,EnhancementSignal.Saved);
        var missing=new ReaderProbe(EnhancementSource.OpticalProfile,0,EnhancementSignal.Unknown);
        Action<EnhancementEvidence> unavailable=paths=>{
            ExpectCoverage(!paths.Checked&&paths.Unavailable&&!paths.Matched&&!paths.HasDetails&&
                paths.Native==EnhancementSignal.Unknown&&paths.Optical==EnhancementSignal.Unknown&&
                paths.Selection(CheckReport.Selection.InGame,false)==CheckReport.Selection.Unknown&&
                paths.Selection(CheckReport.Selection.External,false)==CheckReport.Selection.Unknown,
                "incompatible reader pair failed closed");
        };
        foreach(var item in new[]{native,optical}){
            unavailable(new EnhancementEvidence(item,gpu,null,profileProbe));
            unavailable(new EnhancementEvidence(item,gpu,nativeProbe,null));
            unavailable(new EnhancementEvidence(item,gpu,profileProbe,nativeProbe));
            unavailable(new EnhancementEvidence(item,gpu,future,profileProbe));
            unavailable(new EnhancementEvidence(item,gpu,nativeProbe,missing));
            unavailable(new EnhancementEvidence(item,gpu,first,first));
            unavailable(new EnhancementEvidence(item,gpu,second,second));
        }
        ExpectCoverage(nativeProbe.Calls+profileProbe.Calls+future.Calls+missing.Calls==0,"no calls into incompatible readers");
        unavailable(new EnhancementEvidence(native,legacy,nativeProbe,second));
        unavailable(new EnhancementEvidence(optical,gpu,nativeProbe,second));
        unavailable(new EnhancementEvidence(native,gpu,first,profileProbe));
        unavailable(new EnhancementEvidence(optical,gpu,new ReaderProbe(EnhancementSource.NativeSwitch,1,EnhancementSignal.ProfileOnly),second));
        unavailable(new EnhancementEvidence(native,gpu,first,new ReaderProbe(EnhancementSource.OpticalProfile,1,EnhancementSignal.Off)));
        unavailable(new EnhancementEvidence(native,gpu,first,new ReaderProbe(EnhancementSource.OpticalProfile,1,(EnhancementSignal)900)));
      var off=new ReaderProbe(EnhancementSource.NativeSwitch,1,EnhancementSignal.Off);
      var alternate=ExampleTitle(82);alternate.PairFixture();alternate.FGState=FgSetting.Ready;
      alternate.OtherGenerator=true;
      var invalidOff=new EnhancementEvidence(alternate,gpu,off,second);
      ExpectCoverage(!invalidOff.Checked&&invalidOff.Native==EnhancementSignal.Unknown&&
        invalidOff.Selection(CheckReport.Selection.InGame,false)==CheckReport.Selection.Unknown,
        "another generator excludes a provider claim that native FG is safely off");
        var broken=new ReaderProbe(EnhancementSource.OpticalProfile,1,EnhancementSignal.Unknown);
        broken.Error=new FormatException("bad data");
        unavailable(new EnhancementEvidence(native,gpu,first,broken));
        broken.Error=new NotSupportedException("unsupported");
        unavailable(new EnhancementEvidence(native,gpu,first,broken));
        broken.Error=new IOException("device",unchecked((int)0x8007045D));
        bool media=false;
        try { new EnhancementEvidence(native,gpu,first,broken); }
        catch(IOException fault){media=Game.DiskFault(fault);}
        ExpectCoverage(media,"reader contract must propagate disk faults");
        var good=new EnhancementEvidence(native,gpu,first,second);
        ExpectCoverage(good.Checked&&good.Selection(CheckReport.Selection.InGame,false)==CheckReport.Selection.Native&&
            good.Selection(CheckReport.Selection.External,false)==CheckReport.Selection.Unknown&&
            good.Selection(CheckReport.Selection.InGame,true)==CheckReport.Selection.Unknown&&
            good.Selection(CheckReport.Selection.Fallback,false)==CheckReport.Selection.Unknown,"typed request needs current evidence");
        optical.Scaling.ManualOnly=true;
        unavailable(new EnhancementEvidence(optical,gpu,first,profileProbe));
        optical.Scaling.ManualOnly=false;
        optical.Ambiguous=true;
        ExpectCoverage(!new EnhancementEvidence(optical,gpu,first,second).Checked,"inactive ambiguous provider pair");
        Console.WriteLine("PASS enhancement reader v1 native and optical conformance, missing, incompatible, swapped, invalid, held and ambiguous");
    }
    void TestEnhancementReaders(string folder){
        var rtx=Hardware.Classify("NVIDIA GeForce RTX 4070");
        var old=Hardware.Classify("NVIDIA GeForce RTX 3080");
        var original=Hardware.Current;
        try{
            Hardware.Current=rtx;
            Func<Game> game=delegate {
                var g=ExampleTitle(82);g.PairFixture();g.FGState=FgSetting.Saved;
                return g;
            };
            Func<Game> profile=delegate {
                var g=ExampleTitle(83);g.External="LSFG";
                g.Scaling=new ScalingLink{File=g.Exe,Target=240};
                return g;
            };
            var watch=new WatchGuide.Snapshot{Full=true,Watching=true,Included=true,Automatic=true,AllGames=true,Profiles=true,Start=true,Display=true};
            Func<Game,WatchGuide> guide=g=>watch.Describe(g,Hardware.Current,null,DateTime.UtcNow);
            Func<Game,string> report=g=>ReportFor(DescribePlay(g,null,shelf,launcherApps),null,false,null).Text;
            ReaderContracts(game(),profile(),rtx,old);
            var changed=profile();
            var fromScan=new PlayRow(this,changed,null);
            changed.Scaling.Stamp="replacement";
            ExpectCoverage(!fromScan.Matches(changed,null),"renderer receipt change retires Play check");
            var fromProfile=new PlayRow(this,changed,null);
            changed.CheckedFiles="different generation snapshot";
            ExpectCoverage(!fromProfile.Matches(changed,null),"game check change retires Play check");
            changed.Preference=new GameFrameSettings.Preference{State=changed.FGState,Fingerprint="first"};
            var settingsRead=new PlayRow(this,changed,null);
            ExpectCoverage(settingsRead.Matches(changed,null),"fresh game setting receipt");
            changed.Preference.Fingerprint="second";
            ExpectCoverage(!settingsRead.Matches(changed,null),"changed receipt with unchanged option retires Play check");
            var fromSettings=new PlayRow(this,changed,null);
            changed.Tuning.plan=new QualityPlan{Paused=true};
            ExpectCoverage(!fromSettings.Matches(changed,null),"tuning pause retires Play check");
            var fromPause=new PlayRow(this,changed,null);
            Hardware.Current=old;
            ExpectCoverage(!fromPause.Matches(changed,null),"adapter switch retires profile-only Play check");
            Hardware.Current=rtx;
            var global=ExampleTitle(90);
            global.Scaling=new ScalingLink{AutomaticRisk=true}.Block(EnhancementEvidence.UnknownAuto);
            var globalCard=DescribePlay(global,null,shelf,launcherApps);
            var globalGuide=guide(global);
            ExpectCoverage(!globalCard.CanLaunch&&!globalCard.Configured&&globalCard.Review&&
                globalCard.Title=="Review Auto Scale"&&globalCard.Suggestion!=null&&globalCard.Suggestion.Action==globalCard.Title&&
                globalGuide.Title==globalCard.Title&&RouteFor(globalCard.Summary)==Coverage.Unknown&&
                !report(global).Contains("fallback requested")&&!report(global).Contains("native NVIDIA DLSS FG requested"),
                "unknown Auto Scale agrees in Play, coverage, guidance and report");
            global.FGState=FgSetting.Saved;
            ExpectCoverage(guide(global).Title==EnhancementEvidence.Overlap&&report(global).Contains("possible generator overlap")&&
                !DescribePlay(global,null,shelf,launcherApps).CanLaunch,"default plus game setting cannot grant native output");
            Console.WriteLine("PASS Unknown Auto Scale stays unconfigured across Play, Health, Game watch and report");
            var disputed=profile();
            disputed.OtherGenerator=true;
            disputed.Scaling.Block("Existing generator in the game folder");
            var blocked=DescribePlay(disputed,null,shelf,launcherApps);
            ExpectCoverage(!blocked.CanLaunch&&blocked.Title==EnhancementEvidence.Overlap&&
                blocked.Summary.Detail.Contains(disputed.Scaling.Issue)&&guide(disputed).Title==EnhancementEvidence.Overlap&&
                CheckAction(blocked)=="Choose one generator"&&NextStep(blocked.Summary).Contains("Choose one generator")&&
                report(disputed).Contains("possible generator overlap")&&!report(disputed).Contains("fallback requested"),
                "blocked profile must not hide conflicting paths");
            using(var dialog=BuildOutputReview(blocked,null)){
                ExpectCoverage(ContainsCopy(dialog.Root,"Choose one generator")&&!ContainsCopy(dialog.Root,"Profile matched"),
                    "conflict gets one safe action");
                RenderCheck(dialog.Root,folder,"Output-conflict",650,460,1);
            }
            var manual=profile();
            manual.Scaling.ManualOnly=true;
            var manualItem=DescribePlay(manual,null,shelf,launcherApps);
            var manualReport=report(manual);
            ExpectCoverage(manualItem.Configured&&manualItem.Title.Contains("profile only")&&
                manualReport.Contains("Profile only · check manually")&&!manualReport.Contains("fallback requested")&&
                !manualReport.Contains(manual.Name)&&!manualReport.Contains(manual.Exe),"manual evidence is local and redacted");
        ExpectCoverage(RouteLabel(manualItem.Summary)=="LSFG profile only"&&
          Covers(manualItem.Summary,Coverage.ProfileOnly)&&!Covers(manualItem.Summary,Coverage.OpticalRule)&&
          OutputStep(manualItem.Summary).Contains("Auto Scale")&&manualReport.Contains("fallback (profile only)"),
          "manual profile has one explanation across Play, Coverage, guide and export");
        var linked=profile();
        var linkedItem=DescribePlay(linked,null,shelf,launcherApps);
        ExpectCoverage(!Covers(linkedItem.Summary,Coverage.ProfileOnly)&&Covers(linkedItem.Summary,Coverage.OpticalRule)&&
          report(linked).Contains("rule linked, in-game FG unverified")&&!report(linked).Contains("fallback requested"),
          "renderer link alone cannot prove the game switch is off");
        linkedItem.Queue="Checking";
        var pendingReport=ReportFor(linkedItem,null,false,null).Text;
        ExpectCoverage(pendingReport.Contains("waiting for checks")&&pendingReport.Contains("Selected route".PadRight(21)+"unknown")&&
          !pendingReport.Contains("rule linked"),"no selected route while still checking");
        linked.Scaling.ManualOnly=true;
        ExpectCoverage(RouteFor(linkedItem.Summary)==Coverage.Unknown,"a changed link cannot remain classified as ready");
        linked.Scaling.ManualOnly=false;linked.Scaling.ExternalOnly=true;linked.Info.Protected=true;
        var limited=SetupResult.Describe(linked,rtx,null);
        ExpectCoverage(Covers(limited,Coverage.ProfileOnly)&&OutputStep(limited).Contains("publisher"),
          "external-only protected profile keeps publisher check first");
        Console.WriteLine("PASS native reader guard, linked and profile-only LSFG labels, changed link and pending report");
            using(var dialog=BuildOutputReview(manualItem,null)){
                ExpectCoverage(ContainsCopy(dialog.Root,"Profile only · check manually")&&ContainsCopy(dialog.Root,"No verified switch")&&
                    ContainsCopy(dialog.Root,"Capture and generated FPS are unknown"),"separate settings rows");
                RenderCheck(dialog.Root,folder,"Output-profile",650,560,1);
                RenderCheck(dialog.Root,folder,"Output-profile-150",560,480,1.5);
            }
            using(var dialog=BuildOutputReview(DescribePlay(game(),null,shelf,launcherApps),null)){
                ExpectCoverage(ContainsCopy(dialog.Root,"Requested in game")&&ContainsCopy(dialog.Root,"No verified profile")&&
                    ContainsCopy(dialog.Root,"Output unknown"),"requested native is not a measured result");
                RenderCheck(dialog.Root,folder,"Output-native",650,560,1);
            }
            Console.WriteLine("PASS held overlap survives profile errors, renderer and adapter drift invalidate Play, setup and report separate requests from output");
            foreach(var make in new[]{game,profile}){
                foreach(var stale in new Action<Game>[]{
                    x=>x.Deferred=true,x=>x.Incomplete=true,x=>x.Ambiguous=true,x=>x.Info.DuplicateRecord=true,
                    x=>x.RuleChanged=true,x=>x.FGState=FgSetting.Conflict,
                    x=>x.Preference=new GameFrameSettings.Preference{State=x.FGState,ReaderIssue="unreadable"},
                    x=>x.Preference=new GameFrameSettings.Preference{State=FgSetting.Preserved}
                }){
                    var g=make();stale(g);
                    var evidence=new EnhancementEvidence(g,rtx);
                    ExpectCoverage(evidence.Native==EnhancementSignal.Unknown&&!evidence.Matched,"stale enhancement input");
                }
                var current=make();
                var unknown=new EnhancementEvidence(current,Hardware.Classify());
                ExpectCoverage(!unknown.Matched&&unknown.Native==EnhancementSignal.Unknown,"unknown GPU");
                current.FGEditsPaused=true;
                ExpectCoverage(!report(current).Contains("FG requested")&&!report(current).Contains("fallback requested"),"manual hold");
            }
            var native=game();
            ExpectCoverage(new EnhancementEvidence(native,rtx).Native==EnhancementSignal.Saved&&
                report(native).Contains("native NVIDIA DLSS FG requested")&&report(native).Contains("Generated FPS".PadRight(21)+"unknown"),"native request only");
            ExpectCoverage(new EnhancementEvidence(native,old).Native!=EnhancementSignal.Saved,"older GPU");
            foreach(var choice in new[]{ScalingChoice.Paused,ScalingChoice.PathChanged}){
                native.SavedChoice=choice;
                ExpectCoverage(report(native).Contains("on hold")&&!report(native).Contains("FG requested"),"paused or changed path");
            }
            native.SavedChoice=ScalingChoice.Auto;
            native.OtherGenerator=true;
            ExpectCoverage(new EnhancementEvidence(native,rtx).Native!=EnhancementSignal.Saved,"other generator");
            var hint=ExampleTitle(84);hint.FoundFG=true;
            ExpectCoverage(new EnhancementEvidence(hint,rtx).Native==EnhancementSignal.FileHint&&
                !report(hint).Contains("FG requested")&&rtx.Guide(hint).Contains("alone"),"DLL hint only");
            var rule=profile();
            ExpectCoverage(report(rule).Contains("external optical-flow fallback")&&!report(rule).Contains("fallback requested"),"native switch unknown");
            var row=new PlayRow(this,rule,null);
            ExpectCoverage(row.Matches(rule,null),"current profile");
            rule.Scaling.ManualOnly=true;
            ExpectCoverage(!row.Matches(rule,null),"invalidate Play on manual mode change");
            ExpectCoverage(new EnhancementEvidence(rule,rtx).Optical==EnhancementSignal.ProfileOnly&&
                guide(rule).Title=="LSFG profile only","manual profile");
            rule.Scaling.NeedsProof=true;
            ExpectCoverage(!new EnhancementEvidence(rule,rtx).Matched,"missing renderer proof");
            rule=profile();rule.Scaling.ExternalOnly=true;
            ExpectCoverage(new EnhancementEvidence(rule,rtx).Optical==EnhancementSignal.ProfileOnly,"external rule only");
            rule=profile();rule.Scaling.File=" ";
            ExpectCoverage(!new EnhancementEvidence(rule,rtx).Matched,"blank renderer");
            rule=profile();rule.FGState=FgSetting.Saved;
            ExpectCoverage(SetupResult.Describe(rule,rtx,null).Title==EnhancementEvidence.Overlap&&
                guide(rule).Title==EnhancementEvidence.Overlap&&report(rule).Contains("possible generator overlap")&&
                !DescribePlay(rule,null,shelf,launcherApps).CanLaunch,"agree on overlapping paths");
            watch.Choice=ScalingChoice.PreferGame;
            ExpectCoverage(guide(rule).Title.Contains("In-game controls")&&!guide(rule).Title.Contains("Native"),"choice is not capability");
            Hardware.Current=old;
            rule=profile();rule.PairFixture();rule.FGState=FgSetting.Ready;
            ExpectCoverage(report(rule).Contains("optical-flow fallback requested"),"confirmed off with profile");
            rule.FGState=FgSetting.Preserved;
            ExpectCoverage(!report(rule).Contains("fallback requested"),"preserved does not prove off");
            var incomplete=ExampleTitle(82);
            incomplete.NoteGap(Game.ScanGap.Denied);
            var deniedRow=new PlayRow(this,incomplete,null);
            var deniedCard=DescribePlay(incomplete,null,shelf,launcherApps);
            ExpectCoverage(deniedCard.Review&&!deniedCard.CanLaunch&&!deniedCard.Configured&&
                deniedCard.Title==Game.ScanGap.Denied.Title&&deniedCard.Suggestion!=null&&
                deniedCard.Suggestion.Action==Game.ScanGap.Denied.Action&&deniedCard.Detail.Contains("F5")&&
                RouteFor(deniedCard.Summary)==Coverage.Unknown,"access denied is actionable without launch or FG");
            incomplete.NoteGap(Game.ScanGap.Storage);
            var storage=SetupResult.Describe(incomplete,rtx,null);
            ExpectCoverage(!deniedRow.Matches(incomplete,null)&&storage.Title==Game.ScanGap.Storage.Title&&
                Guidance(storage).Action=="Check drive","reason change invalidates the card while still incomplete");
            incomplete.Deferred=true;
            ExpectCoverage(incomplete.Gap==null&&SetupResult.Describe(incomplete,rtx,null).Title=="Cached entry",
                "cached listing has no current folder diagnosis");
            Console.WriteLine("PASS Play and Health keep folder evidence current without granting launch or output");
            var deferred=ExampleTitle(85);
            var originalRow=new PlayRow(this,deferred,null);
            deferred.DeferProfile();
            var summary=SetupResult.Describe(deferred,rtx,null);
            var step=Guidance(summary);
            ExpectCoverage(!originalRow.Matches(deferred,null)&&RouteFor(summary)==Coverage.Unknown&&
                step!=null&&step.Action=="Rescan after exit"&&step.Impact.Contains("tray")&&step.Impact.Contains("F5"),
                "in-place helper deferral refresh and next step");
            var card=DescribePlay(deferred,null,shelf,launcherApps);
            ExpectCoverage(!card.Configured&&card.Suggestion!=null&&card.Title=="Profile edit deferred"&&
                HealthEntry.QueueText(WatchNotice.HelperOpen,false)==card.Title,"same deferred state on Play and Health");
            deferred.SavedChoice=ScalingChoice.Paused;
            ExpectCoverage(Guidance(SetupResult.Describe(deferred,rtx,null))==null,"hold suppresses retry suggestion");
            var held=ExampleTitle(86);
            var initialRow=new PlayRow(this,held,null);
            held.StopAutomaticSetup(new RendererReceipt.AutomaticLimit());
            var manualCard=DescribePlay(held,null,shelf,launcherApps);
            ExpectCoverage(!initialRow.Matches(held,null)&&!manualCard.Configured&&manualCard.Suggestion!=null&&
                manualCard.Suggestion.Action=="Review manually"&&manualCard.Detail.Contains("128 MiB")&&
                manualCard.Detail.Contains("unknown"),"large automatic target has a manual next step");
            var largeRow=new PlayRow(this,held,null);
            held.StopAutomaticSetup(new System.IO.IOException(RendererReceipt.Changed));
            var changedCard=DescribePlay(held,null,shelf,launcherApps);
            ExpectCoverage(!largeRow.Matches(held,null)&&changedCard.Suggestion!=null&&
                changedCard.Suggestion.Action=="Rescan library"&&changedCard.Detail.Contains("F5"),
                "new automatic hold replaces prior reason even while still held");
            held.SavedChoice=ScalingChoice.Paused;
            ExpectCoverage(Guidance(SetupResult.Describe(held,rtx,null))==null,"respect manual setup opt-out");
            Console.WriteLine("PASS Automatic setup holds show distinct manual and refresh actions and respect a prior opt-out");
            Console.WriteLine("PASS Enhancement evidence, shared invalidation, manual and conflicting routes");
        }finally{Hardware.Current=original;}
    }
    internal static void TestCoverage(){
        string home=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"fd-"+Guid.NewGuid().ToString("N"))).FullName;
        string old=RuntimeSet.Home;var gpu=Hardware.Current;
        try{
            RuntimeSet.Home=home;
            ChoiceTests(home);ScanTests();LaunchBoundaryTests(home);
        using(var deck=new Deck(home,true)){deck.CheckRunIdentity(Environment.GetEnvironmentVariable("FRAMEDECK_PREVIEWS"));}
        using(var deck=new Deck(home,true)){deck.ExerciseRequestTiming(Environment.GetEnvironmentVariable("FRAMEDECK_PREVIEWS"));}
        using(var deck=new Deck(home,true)){deck.TestEnhancementReaders(Environment.GetEnvironmentVariable("FRAMEDECK_PREVIEWS"));deck.TestFirstPlay(home);}
            using(var deck=new Deck(home,true))deck.ExerciseEncoreParity(Environment.GetEnvironmentVariable("FRAMEDECK_PREVIEWS"));
            using(var deck=new Deck(home,true))deck.ExerciseCoverage(Environment.GetEnvironmentVariable("FRAMEDECK_PREVIEWS"));
        }finally{RuntimeSet.Home=old;Hardware.Current=gpu;Directory.Delete(home,true);}
    }
}
