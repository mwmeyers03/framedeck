using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using System.Xml.Linq;

static class DiscoveryTests {
    static void Check(bool ok,string name){if(!ok)throw new Exception("Steam watch failed: "+name);}
    static void Reject(Action a,string name){try{a();}catch(IOException){return;}throw new Exception("Accepted "+name);}
    internal static void Manifest(string file,string build,string state="4"){
        File.WriteAllText(file,"\"AppState\"\n{\n\"appid\" \"987654321\"\n\"name\" \"Future game\"\n\"installdir\" \"Future\"\n"+
            "\"StateFlags\" \""+state+"\"\n\"buildid\" \""+build+"\"\n\"UpdateResult\" \"0\"\n}\n");
    }
    internal static void Cache(string steam,string exe){
        // Minimal local appinfo v29 with a category, offline flag and launch record.
        var keys=new List<string>();
        Directory.CreateDirectory(Path.Combine(steam,"appcache"));
        using(var ms=new MemoryStream())
        using(var w=new BinaryWriter(ms)){
            Action<string,string> put=(k,v)=>{
                keys.Add(k);w.Write((byte)(v==null?0:1));w.Write(keys.Count-1);
                if(v!=null){w.Write(Encoding.UTF8.GetBytes(v));w.Write((byte)0);}
            };
            Action end=()=>w.Write((byte)8);
            put("appinfo",null);put("appid","987654321");put("common",null);put("type","Game");
            put("requires_internet_for_singleplayer","0");put("category",null);put("category_2","1");end();end();
            put("config",null);put("launch",null);put("0",null);put("executable",exe);end();end();end();end();end();
            using(var f=new BinaryWriter(File.Create(Path.Combine(steam,@"appcache\appinfo.vdf")))){
                f.Write(0x07564429);f.Write(1);f.Write(84L+ms.Length);f.Write(987654321);f.Write(60+(int)ms.Length);
                f.Write(new byte[60]);f.Write(ms.ToArray());f.Write(keys.Count);
                foreach(var key in keys){f.Write(Encoding.UTF8.GetBytes(key));f.Write((byte)0);}
            }
        }
    }
    static void PreviewOverlap(){
        var run=new ScanRun();
        using(var began=new System.Threading.ManualResetEventSlim())
        using(var reading=new System.Threading.ManualResetEventSlim()){
            var games=new List<Game>();
            var result=run.ReadAlongsidePreview(()=>{
                began.Set();
                if(!reading.Wait(5000))throw new IOException("inventory was not admitted");
                return new[]{"Cached"};
            },join=>{
                reading.Set();
                Check(began.Wait(5000),"parallel preview started");
                join();
                Check(run.Read().Cached.SequenceEqual(new[]{"Cached"})&&run.Read().Choices==null,"names confer no Play rights");
                return games;
            },true);
            Check(result==games,"current inventory wins");
        }
        var serial=new ScanRun();
        serial.ReadAlongsidePreview(()=>new[]{"Prior"},join=>{
            Check(serial.Read().Cached.Length==1,"serial preview on smaller machines");
            return new List<Game>();
        },false);
        var retired=new ScanRun();
        using(var release=new System.Threading.ManualResetEventSlim()){
            retired.ReadAlongsidePreview(()=>{
                if(!release.Wait(5000))throw new IOException("late cache timeout");
                return new[]{"Expired"};
            },join=>{
                retired.RetireCache();release.Set();join();
                return new List<Game>();
            },true);
            Check(retired.Read().Cached.Length==0,"no stale cache resurrection");
        }
        var stopped=new ScanRun();stopped.AllowStart();
        bool passed=false;
        Reject(()=>stopped.ReadAlongsidePreview(()=>{throw new IOException("cache unavailable");},join=>{
            join();passed=true;return new List<Game>();
        },true),"cache error stops early launch");
        Check(!passed&&stopped.Read().Choices==null&&!stopped.MayDispatch,"cache fault holds offers");
        bool drained=false;
        Reject(()=>new ScanRun().ReadAlongsidePreview(()=>{drained=true;return null;},join=>{
            throw new IOException("catalog failed");
        },true),"inventory fault");
        Check(drained,"cache worker drained on failed catalog");
        var disk=new IOException("device error",unchecked((int)0x8007045d));
        try{
            new ScanRun().ReadAlongsidePreview(()=>{throw disk;},join=>{throw new IOException("catalog failed");},true);
            throw new Exception("lost preview error");
        }catch(IOException e){Check(e==disk,"disk fault preserved across task failure");}
        Console.WriteLine("PASS Display-only preview overlaps index reads, waits before offers, drains on failure and preserves disk faults");
    }
    static void CachedBatch(string home){
        var root=Directory.CreateDirectory(Path.Combine(home,"queue-fixture"));
        try{
            const int titles=64,folders=8;
            var paths=new List<string>();
            for(int i=0;i<titles;i++){
                string folder=Directory.CreateDirectory(Path.Combine(root.FullName,"title"+i)).FullName;
                paths.Add(folder);
                for(int j=0;j<folders;j++){
                    string leaf=Directory.CreateDirectory(Path.Combine(folder,"data"+j)).FullName;
                    File.WriteAllText(Path.Combine(leaf,"archive.dat"),"fixture");
                }
            }
            // Both runs use the production queue and identical directory
            // work. The bounded background policy reproduces the old
            // foreground budget when a single deferred Steam ID was present.
            Func<bool,double> read=foreground=>{
                var tasks=paths.Select(path=>new Game{Root=path,Library=root.FullName,Name="Fixture"}).ToList();
                var missing=new Game{AppId="812345",Deferred=true,Library=root.FullName,Name="Index only"};
                tasks.Add(missing);
                var report=new ScanRun();
                var elapsed=System.Diagnostics.Stopwatch.StartNew();
                Catalog.InspectGames(tasks,g=>g.Inspect(true),foreground,report);
                elapsed.Stop();
                Check(tasks.Take(titles).All(g=>!g.Incomplete&&g.WalkFolders==folders+1&&g.WalkEntries==folders*2)&&
                      missing.WalkFolders==0&&missing.Features=="Cached listing"&&missing.Deferred&&!missing.Ready,
                      "complete local walks and held cached ID");
                report.Finish(null,new List<string>(),0,1);
                Check(report.Partial&&!report.Details.Contains(root.FullName)&&!report.Details.Contains(missing.AppId),
                      "partial result with redacted worker details");
                return elapsed.Elapsed.TotalMilliseconds;
            };
            bool local=String.Equals(Path.GetPathRoot(root.FullName),Path.GetPathRoot(Environment.SystemDirectory),StringComparison.OrdinalIgnoreCase);
            Console.WriteLine("QUEUE local="+local+" processors="+Environment.ProcessorCount+" games="+titles+" folders="+(titles*(folders+1)));
            read(false);read(true);
            var culture=System.Globalization.CultureInfo.InvariantCulture;
            for(int i=0;i<10;i++){
                double first=read(i%2!=0),second=read(i%2==0);
                Console.WriteLine("QUEUE pair="+i+" prior_ms="+(i%2==0?first:second).ToString("F2",culture)+
                    " foreground_ms="+(i%2==0?second:first).ToString("F2",culture));
            }
            Console.WriteLine("PASS Every local directory visited and cached entry held in paired folder checks");
            WalkOrder(home,paths,local);
        }finally{root.Delete(true);}
    }

    static ScanRun SetupRun(){
        var run=new ScanRun();
        run.OpenDesktop(System.Diagnostics.Stopwatch.GetTimestamp());
        run.AllowStart();
        return run;
    }
    static void SetupQueue(string home){
        string root=Directory.CreateDirectory(Path.Combine(home,"SetupQueue")).FullName;
        bool local=String.Equals(Path.GetPathRoot(root),Path.GetPathRoot(Environment.SystemDirectory),StringComparison.OrdinalIgnoreCase);
        int cpus=Environment.ProcessorCount;
        var data=Enumerable.Range(0,64).Select(i=>QueueGame(Directory.CreateDirectory(Path.Combine(root,"item"+i)).FullName,i)).ToList();
        string system=Path.GetPathRoot(Environment.SystemDirectory);
        var scope=Enumerable.Range(0,12).Select(i=>QueueGame(Path.Combine(system,"fixture"+i),i)).ToList();
        var idle=SetupRun();
        Check(new Catalog.InspectionBatch(scope).ShareSetup(idle,8)&&!new Catalog.InspectionBatch(scope).ShareSetup(idle,4)&&
            !new Catalog.InspectionBatch(scope.Take(11).ToList()).ShareSetup(idle,8)&&!new Catalog.InspectionBatch(scope).ShareSetup(new ScanRun(),8)&&
            !new Catalog.InspectionBatch(scope.Concat(new[]{scope[0]}).ToList()).ShareSetup(idle,8),"setup sharing bounds and unique ownership");
        var cached=new Game{Deferred=true,AppId="751",Library=@"Z:\absent"};
        scope.Add(cached);
        Check(new Catalog.InspectionBatch(scope).ShareSetup(idle,8),"index-only row");
        cached.Root=cached.Library;
        Check(!new Catalog.InspectionBatch(scope).ShareSetup(idle,8),"uncertain path serialized");
        cached.Deferred=false;cached.Root=system.StartsWith("D",StringComparison.OrdinalIgnoreCase)?@"E:\fake":@"D:\fake";
        Check(!new Catalog.InspectionBatch(scope).ShareSetup(idle,8),"mixed drive serialized");
        scope.Remove(cached);
        idle.FailStart();
        Check(!new Catalog.InspectionBatch(scope).ShareSetup(idle,8),"retired startup");
        if(cpus>=8){
            // No sleeps. Hold each reader only until its partner starts. The
            // original consumer must still drain after a failed helper.
            foreach(bool fail in new[]{false,true}){
                var run=SetupRun();
                var inspected=new HashSet<Game>();
                var complete=new HashSet<Game>();
                var readers=new HashSet<int>();
                int live=0,peak=0;
                bool fault=false;
                using(var both=new System.Threading.ManualResetEventSlim()){
                    try{
                        Catalog.Pipeline(scope,g=>{
                            lock(inspected){
                                readers.Add(System.Threading.Thread.CurrentThread.ManagedThreadId);
                                Check(inspected.Add(g),"duplicate inspection");
                            }
                        },g=>{
                            bool helper;
                            lock(inspected){
                                helper=readers.Contains(System.Threading.Thread.CurrentThread.ManagedThreadId);
                                Check(inspected.Contains(g)&&complete.Add(g),"unordered setup or duplicate");
                                peak=Math.Max(peak,++live);
                                if(live==2)both.Set();
                            }
                            try{
                                Check(both.Wait(5000),"second setup reader never started");
                                if(helper){
                                    run.FailStart();
                                    if(fail)throw new IOException("fixture device",unchecked((int)0x8007045D));
                                }
                            }finally{lock(inspected)live--;}
                        },run,true);
                    }catch(IOException ex){if(!Game.DiskFault(ex))throw;fault=true;}
                    Check(peak==2&&live==0&&fault==fail&&
                        (fail||complete.SetEquals(scope)&&run.Assisted==1),"bounded assist, cancellation, disk error and quiescence");
                }
            }
        }
        string hold=Path.Combine(home,"skip-"+data[0].AppId+".txt");
        File.WriteAllText(hold,"preserve this manual hold");
        try{
            foreach(bool dense in new[]{false,true}){
                int help=-1;
                if(dense)foreach(var g in data.Skip(1))File.WriteAllText(Path.Combine(home,"skip-"+g.AppId+".txt"),"preserve this manual hold");
                Func<bool,double> runBatch=share=>{
                    var report=SetupRun();
                    var games=data.Select((g,i)=>QueueGame(g.Root,i)).ToList();
                    int done=0;
                    var clock=System.Diagnostics.Stopwatch.StartNew();
                    Catalog.Pipeline(games,g=>g.Inspect(true),g=>{
                        Deck.SnapshotMod(g);
                        System.Threading.Interlocked.Increment(ref done);
                    },report,share);
                    clock.Stop();
                    Check(done==games.Count&&games.All(g=>g.WalkFolders==1&&!g.Incomplete)&&
                        games[0].SavedChoice==ScalingChoice.Paused&&games.Skip(1).All(g=>g.SavedChoice==(dense?ScalingChoice.Paused:ScalingChoice.Auto))&&
                        (share&&local&&cpus>=8||report.Assisted==0),"real folder and independent setup reads, manual hold");
                    if(share)help=report.Assisted;
                    return clock.Elapsed.TotalMilliseconds;
                };
                runBatch(false);runBatch(true);
                for(int i=0;i<10;i++){
                    bool reverse=i%2!=0;
                    double a=runBatch(reverse),b=runBatch(!reverse);
                    Console.WriteLine(String.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "SETUP local={0} pair={1} serial_ms={2:F3} shared_ms={3:F3} dense={4} helped={5}",local,i,reverse?b:a,reverse?a:b,dense,help));
                }
                Check(File.ReadAllText(hold)=="preserve this manual hold","the readers cannot write a preference");
                if(dense)foreach(var g in data.Skip(1)){
                    var path=Path.Combine(home,"skip-"+g.AppId+".txt");
                    Check(File.ReadAllText(path)=="preserve this manual hold","other manual holds");
                    File.Delete(path);
                }
            }
        }finally{File.Delete(hold);}
        Console.WriteLine("PASS Setup queue bounds, per-game reads, unchanged manual hold and drain, concurrent fixture="+(cpus>=8));
    }
    static Game QueueGame(string path,int n){
        string name="Queue fixture "+n,id=(7000000+n).ToString();
        var item=new SteamInstall{Id=id,Name=name,Root=path,Build="1"};
        return new Game{AppId=id,Install=item,Root=path,Library=Path.GetDirectoryName(path),Name=name};
    }
    static void WalkOrder(string home,List<string> paths,bool local){
        string dir=Directory.CreateDirectory(Path.Combine(home,"order-cache")).FullName;
        const int extra=144;
        for(int i=0;i<extra;i++)Directory.CreateDirectory(Path.Combine(paths.Last(),"deep"+i));
        var games=paths.Select((p,i)=>QueueGame(p,i)).ToArray();
        var last=games.Last();
        var names=games.Select(g=>g.Name).ToArray();
        string scope=TrialOutput.Digest("queue scope");
        foreach(var g in games){g.WalkFolders=9;g.WalkTicks=10;}
        last.WalkFolders+=extra;
        var when=DateTime.UtcNow;
        var run=new ScanRun();
        IndexPreview.Save(dir,scope,games,when);
        Check(IndexPreview.Read(dir,scope,when,run).SequenceEqual(names)&&run.TakeWalks()==null,
            "legacy names remain valid, no priority for a uniform scan");
        last.WalkTicks=250;
        string header=IndexPreview.Header(scope,names,games);
        Check(header==scope+"|first-walk-v1|63","queue header stores one numeric position only");
        string[] suggestion;
        foreach(string bad in new[]{"-1","003","64","2|3","1 ","","999999999999","1.0"})
            Check(!IndexPreview.DecodeHeader(scope+"|first-walk-v1|"+bad,scope,names,out suggestion)&&suggestion==null,"invalid queue header");
        Check(IndexPreview.Header(scope,names,games.Concat(new[]{last}).ToArray())==scope,"old duplicate ignored");
        IndexPreview.Save(dir,scope,games,when);
        Check(IndexPreview.Read(dir,scope,when.AddDays(3),run)==null&&IndexPreview.Read(dir,scope+"2",when,run)==null&&
            run.TakeWalks()==null,"scope and age invalidate prior order");
        var cached=IndexPreview.Read(dir,scope,when,run);
        Check(cached.SequenceEqual(names)&&run.TakeWalks().Single()==last.Name&&run.TakeWalks()==null&&run.Read().Choices==null,"order is single use without Play rights");
        run.SuggestWalk(last.Name);run.RetireCache();run.SuggestWalk(last.Name);
        Check(run.TakeWalks()==null,"retirement defeats late hint");
        run=new ScanRun();run.SuggestWalk(last.Name);run.FailStart();
        Check(run.TakeWalks()==null,"failed preview has no authority");
        var all=games.ToList();var queue=games.ToList();
        Check(Catalog.PrioritizeWalks(queue,all,new[]{last.Name},5)==1&&queue[0]==last&&queue.Skip(1).SequenceEqual(all.Take(all.Count-1))&&
            all.SequenceEqual(games)&&Catalog.PrioritizeWalks(queue,all,new[]{last.Name},5)==0,"stable worker-only order");
        queue=games.ToList();
        Check(Catalog.PrioritizeWalks(queue,all,new[]{last.Name},1)==0&&Catalog.PrioritizeWalks(queue,all,new[]{"renamed"},5)==0,"serial and renamed");
        all.Add(new Game{Name=last.Name.ToUpperInvariant(),Deferred=true});
        Check(Catalog.PrioritizeWalks(queue,all,new[]{last.Name},5)==0,"current duplicate");
        all.RemoveAt(all.Count-1);
        foreach(Action<Game> hold in new Action<Game>[]{
            g=>g.Deferred=true,g=>g.Incomplete=true,g=>g.Ambiguous=true,g=>g.Install=null,
            g=>g.AppId="changed",g=>g.Install.Root+="2",g=>g.Install.Name="new name",g=>g.Info.DuplicateRecord=true
        }){
            var stale=QueueGame(paths.Last(),games.Length-1);
            hold(stale);all[all.Count-1]=stale;queue=all.ToList();
            Check(Catalog.PrioritizeWalks(queue,all,new[]{last.Name},5)==0&&queue.SequenceEqual(all),"held game cannot move forward");
        }
        var hidden=new PlayShelf();hidden.SetRemember(false);hidden.Save(dir);
        Check(IndexPreview.Read(dir,scope,when,new ScanRun())==null,"opt-out disables existing queue hint");
        hidden.SetRemember(true);hidden.Save(dir);
        bool eligible=local&&Environment.ProcessorCount>=4;
        Func<bool,double> read=priority=>{
            var list=paths.Select((p,i)=>QueueGame(p,i)).ToList();
            var report=new ScanRun();
            if(priority)Check(IndexPreview.Read(dir,scope,when,report).SequenceEqual(names),"protected preview read");
            var elapsed=System.Diagnostics.Stopwatch.StartNew();
            Catalog.InspectGames(list,g=>g.Inspect(true),true,report);
            elapsed.Stop();
            Check(list.Select(g=>g.Name).SequenceEqual(names)&&list.All(g=>!g.Incomplete&&!g.Ready)&&
                list.Take(list.Count-1).All(g=>g.WalkFolders==9&&g.WalkEntries==16)&&
                list.Last().WalkFolders==9+extra&&list.Last().WalkEntries==16+extra,
                "fresh inspection for every game regardless of order");
            report.Finish(null,new List<string>());
            Check(report.Details.Contains("moved forward")==(priority&&eligible)&&!report.Details.Contains(last.Name)&&
                !report.Details.Contains(last.Root),"order evidence in scan details is redacted");
            return elapsed.Elapsed.TotalMilliseconds;
        };
        read(false);read(true);
        Console.WriteLine("ORDER local="+local+" eligible="+eligible+" games="+games.Length+" extra="+extra);
        for(int i=0;i<8;i++){
            double a=read(i%2!=0),b=read(i%2==0);
            Console.WriteLine("ORDER pair="+i+" fifo_ms="+(i%2==0?a:b).ToString("F2",System.Globalization.CultureInfo.InvariantCulture)+
                " priority_ms="+(i%2==0?b:a).ToString("F2",System.Globalization.CultureInfo.InvariantCulture));
        }
        MixedWalks(paths,extra,dir);
        RefreshWalks(paths,local,games,extra);
        PreviewSaves(home,games,names,scope,when);
        WalkGroup(dir,paths,local,games,names,scope,when,extra);
        // A new protection marker must win even after loading an old queue hint.
        var fresh=paths.Select((p,i)=>QueueGame(p,i)).ToList();
        run=new ScanRun();IndexPreview.Read(dir,scope,when,run);
        File.WriteAllText(Path.Combine(paths.Last(),"deep143","battleye.ini"),"");
        Catalog.InspectGames(fresh,g=>g.Inspect(true),true,run);
        Check(fresh.Last().Blocked&&!fresh.Last().Ready,"queued game sees new protection marker");
        Console.WriteLine("PASS startup queue preserves preview order, opt-out, scope, uniqueness, fresh inspection and holds");
    }

    static void MixedWalks(List<string> paths,int extra,string dir){
        // Logical drive labels steer only the scheduler. Every actual read
        // goes to a distinct disposable fixture tree on this same disk.
        const int count=64,local=30;
        string primary=Path.GetPathRoot(Environment.SystemDirectory);
        string second=primary.StartsWith("Q",StringComparison.OrdinalIgnoreCase)?@"R:\":@"Q:\";
        Func<List<Game>> fresh=()=>Enumerable.Range(0,count)
            .Select(i=>QueueGame(Path.Combine(i<local?primary:second,"queue-fixture-"+i),i)).ToList();
        var prior=fresh();
        for(int i=0;i<count;i++){
            bool expensive=i==local-1||i>=local&&i<local+3;
            prior[i].WalkTicks=expensive?(i>=local?500:250):10;
            prior[i].WalkFolders=expensive?153:9;
        }
        var name=prior[local-1].Name;
        var names=prior.Select(g=>g.Name).ToArray();
        string[] hint;
        string header=IndexPreview.Header("mixed",names,prior.ToArray(),true);
        Check(IndexPreview.DecodeHeader(header,"mixed",names,out hint)&&hint.SequenceEqual(new[]{name}),
            "three slower secondary rows must not displace local priority");
        var when=DateTime.UtcNow;
        string scope=TrialOutput.Digest("mixed scope");
        var cached=new ScanRun();
        IndexPreview.Save(dir,scope,prior,when);
        Check(IndexPreview.Read(dir,scope,when,cached).SequenceEqual(names)&&cached.TakeWalks(true)==null,
            "old hint has no mixed queue authority");
        IndexPreview.Save(dir,scope,prior,when,null,true);
        Check(IndexPreview.Read(dir,scope,when,cached).SequenceEqual(names)&&cached.TakeWalks(true).Single()==name&&
            cached.TakeWalks(true)==null,"protected mixed order is single use");
        string[] invalid;
        Check(!IndexPreview.DecodeHeader(header+",0","mixed",names,out invalid),"mixed order has one slot");
        cached.SuggestRefresh(prior,true);
        Check(cached.TakeRefresh(fresh(),true)==null,"no mixed refresh without both completion times");
        var batch=new Catalog.InspectionBatch(fresh());
        Check(batch.Local.Count==local&&batch.Secondary.Count==count-local,"mixed drive classification");
        var refresh=new ScanRun();
        refresh.SuggestRefresh(prior,true,true);
        var changed=fresh();
        changed[local-1].Install.Build="new";
        Check(refresh.TakeRefresh(changed,true).Length==0,"mixed refresh build changed");
        var queue=batch.Local.ToList();
        Check(Catalog.PrioritizeWalks(queue,batch.All,new[]{names[local],name,names[local-2]},2)==1&&
            queue[0].Name==name&&queue[1].Name==names[0]&&batch.Secondary.Select(g=>g.Name).SequenceEqual(names.Skip(local)),
            "one local move, no serial reordering");
        var sample=new ScanRun.Work();
        long hz=System.Diagnostics.Stopwatch.Frequency;
        sample.RecordInterval(hz,4*hz,prior[local]);
        sample.RecordInterval(0,3*hz,prior[0]);
        sample.RecordInterval(2*hz,3*hz,prior[local+1]);
        var missing=new Game{Deferred=true,Root=primary+"excluded",WalkFolders=100};
        sample.RecordInterval(8*hz,9*hz,missing);
        var detail=sample.Line("Test");
        Check(detail.Contains("1 check spanning 3000 ms")&&detail.Contains("2 checks spanning 3000 ms")&&
            detail.Contains("Other drives finished 1000 ms later")&&sample.LocalChecks().Contains("Checks on other drives finished 1000 ms later")&&
            !detail.Contains("queue-fixture")&&!detail.Contains(name)&&!detail.Contains(primary)&&!detail.Contains(second),
            "out-of-order mixed completion, cached exclusion and redaction");
        Check(!sample.PrioritizeSystem(false)&&!sample.PrioritizeSystem(true),"retire a slower serial queue");
        sample.RecordInterval(3*hz,5*hz,prior[2]);
        Check(sample.LocalChecks().Contains("Checks on the system drive finished 1000 ms later"),"reverse group completion");
        Check(sample.PrioritizeSystem(false),"local group lag");
        sample.RecordInterval(4*hz,5*hz,prior[local+2]);
        Check(!sample.LocalChecks().Contains("ms later")&&Catalog.SystemWalk(new Game{Root="relative"})==null,
            "no false tail for a tie or unknown root");
        Check(!sample.PrioritizeSystem(false)&&sample.PrioritizeSystem(true)&&
            !new ScanRun.Work().PrioritizeSystem(true),"no fresh move on a tie or absent evidence");
        var roots=paths.Take(local-1).Concat(paths.Skip(count-1)).Concat(paths.Skip(local-1).Take(count-local)).ToArray();
        string[] physical=null;
        int wide=0;
        double gap=0;
        bool useHint=false;
        ScanRun measured=null;
        bool eligible=Environment.ProcessorCount>=4;
        Func<bool,bool,double> read=(priority,startup)=>{
            var list=fresh();
            var run=new ScanRun();
            if(priority){
                if(startup)run.SuggestOrder(hint,useHint);else run.SuggestRefresh(prior,true,useHint);
            }
            var actual=physical.Select(p=>new Game{Root=p,Name="fixture"}).ToArray();
            var ids=list.Select((g,i)=>new{g,i}).ToDictionary(x=>x.g,x=>x.i);
            var serial=new List<int>();
            int busy=0;
            var seen=new int[count];
            var end=new double[count];
            var clock=System.Diagnostics.Stopwatch.StartNew();
            Catalog.InspectGames(list,g=>{
                int i=ids[g];
                Check(System.Threading.Interlocked.Increment(ref seen[i])==1,"mixed duplicate");
                if(i>=local){
                    Check(System.Threading.Interlocked.Increment(ref busy)==1,"secondary overlap");
                    serial.Add(i);
                }
                actual[i].Inspect(true);
                end[i]=clock.Elapsed.TotalMilliseconds;
                if(i>=local)System.Threading.Interlocked.Decrement(ref busy);
            },startup,run);
            clock.Stop();
            Check(seen.All(n=>n==1)&&serial.SequenceEqual(Enumerable.Range(local,count-local))&&
                list.Select(g=>g.Name).SequenceEqual(names)&&actual.All(g=>!g.Incomplete&&!g.Ready)&&
                actual.Sum(g=>g.WalkFolders)==(local+wide)*9+(count-local-wide)+extra&&
                actual.Sum(g=>g.WalkEntries)==(local+wide)*16+(count-local-wide)+extra,"same work and catalog order");
            gap=end.Take(local).Max()-end.Skip(local).Max();
            measured=run;
            for(int i=0;i<count;i++)
                measured.Folders.RecordInterval(0,(long)(end[i]*hz/1000),prior[i]);
            run.Finish(null,new List<string>());
            Check(run.Details.Contains("moved forward")== (eligible&&priority&&useHint)&&(!eligible||
                run.Details.Contains("30 system drive, 34 other")&&run.Details.Contains("up to 3 workers")),
                "mixed startup and explicit scan only prioritize local walks");
            return clock.Elapsed.TotalMilliseconds;
        };
        // Preserve the original interleaved case and bracket it with the
        // same primary workload and lighter / heavier serial queues.
        foreach(int breadth in new[]{17,0,34}){
            wide=breadth;
            physical=roots.Select((p,i)=>i<local||wide==34||wide==17&&i%2==0?p:Path.Combine(p,"data0")).ToArray();
            Check(physical.Distinct().Count()==count,"unique isolated work");
            useHint=false;
            read(false,true);
            useHint=measured.PreferSystemWalk;
            read(true,true);read(true,false);
            string label=wide==17?"MIXED":wide==0?"LIGHTSERIAL":"HEAVYSERIAL";
            Console.WriteLine(label+" eligible="+eligible+" system=30 other=34 folders="+(304+wide*8+extra));
            Console.WriteLine(label+" policy="+useHint);
            for(int i=0;i<10;i++){
                bool reverse=i%2!=0;
                double a=read(reverse,true),first=gap,b=read(!reverse,true),secondGap=gap;
                Console.WriteLine(String.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "{0} pair={1} fifo_ms={2:F3} priority_ms={3:F3} fifo_gap={4:F3} priority_gap={5:F3}",
                    label,i,reverse?b:a,reverse?a:b,reverse?secondGap:first,reverse?first:secondGap));
            }
        }
        string marker=Path.Combine(roots[local-1],"deep143","Battleye.ini");
        try{
            File.WriteAllText(marker,"");
            var changedRun=new ScanRun();
            changedRun.SuggestOrder(hint,true);
            var list=fresh();
            var target=list[local-1];
            var game=new Game{Root=roots[local-1]};
            Catalog.InspectGames(list,g=>{if(g==target)game.Inspect(true);},true,changedRun);
            Check(game.Blocked&&!game.Ready,"mixed priority never grants eligibility");
        }finally{File.Delete(marker);}
        Console.WriteLine("PASS Mixed inventory keeps secondary work serial, reports drive spans and rechecks every game");
    }
    static void RefreshWalks(List<string> paths,bool local,Game[] measured,int extra){
        var previous=measured.ToList();
        Func<List<Game>> fresh=()=>paths.Select((p,i)=>QueueGame(p,i)).ToList();
        var last=previous.Last();
        var disabled=new ScanRun();disabled.SuggestRefresh(previous,false);
        Check(disabled.TakeRefresh(fresh())==null,"refresh opt-out");
        var shortList=new ScanRun();shortList.SuggestRefresh(previous.Skip(previous.Count-11).ToList(),true);
        Check(shortList.TakeRefresh(fresh())==null,"small refresh");
        var duplicate=new ScanRun();duplicate.SuggestRefresh(previous.Concat(new[]{last}).ToList(),true);
        Check(duplicate.TakeRefresh(fresh())==null,"duplicate previous title");
        foreach(Action<ScanRun> cancel in new Action<ScanRun>[] {s=>s.FailStart(),s=>s.RetireCache()}){
            var run=new ScanRun();run.SuggestRefresh(previous,true);cancel(run);
            Check(run.TakeRefresh(fresh())==null,"retired refresh");
        }
        foreach(Action<List<Game>> drift in new Action<List<Game>>[]{
            list=>list.Last().Install.Build="updated",list=>list.Last().Install.Build="",
            list=>list.Last().Root=list.Last().Install.Root=Path.Combine(paths.Last(),"moved"),
            list=>list.Last().AppId=list.Last().Install.Id="17000001",
            list=>list.Last().Info.DuplicateRecord=true,list=>list.Last().Incomplete=true,
            list=>list.Last().Name=list.Last().Install.Name="changed",
            list=>list.Add(new Game{Name=last.Name.ToUpperInvariant(),Deferred=true})
        }){
            var run=new ScanRun();run.SuggestRefresh(previous,true);
            var list=fresh();drift(list);
            Check(run.TakeRefresh(list).Length==0&&run.TakeRefresh(previous)==null,
                "changed refresh identity has no scheduling hint");
        }
        var exact=new ScanRun();exact.SuggestRefresh(previous,true);
        var old=last.Install.Build;
        try{
            last.Install.Build="external";
            Check(exact.TakeRefresh(fresh()).Single()==last.Name&&exact.TakeRefresh(fresh())==null&&
                exact.Read().Choices==null,"single-use immutable refresh schedule without launch rights");
        }finally{last.Install.Build=old;}
        bool eligible=local&&Environment.ProcessorCount>=4;
        Func<bool,double> read=use=>{
            var list=fresh();
            var run=new ScanRun();
            var elapsed=System.Diagnostics.Stopwatch.StartNew();
            run.SuggestRefresh(previous,use);
            Catalog.InspectGames(list,g=>g.Inspect(true),false,run);
            elapsed.Stop();
            Check(list.Select(g=>g.Root).SequenceEqual(paths)&&list.All(g=>!g.Incomplete&&!g.Ready)&&
                list.Take(list.Count-1).All(g=>g.WalkFolders==9&&g.WalkEntries==16)&&
                list.Last().WalkFolders==9+extra&&list.Last().WalkEntries==16+extra,"refresh inspections and display order");
            run.Finish(null,new List<string>());
            Check(run.Details.Contains("moved forward")==(use&&eligible)&&!run.Details.Contains(last.Name)&&
                !run.Details.Contains(last.Root),"no names or locations in refresh queue summary");
            return elapsed.Elapsed.TotalMilliseconds;
        };
        read(false);read(true);
        Console.WriteLine("REFRESH local="+local+" eligible="+eligible+" games="+paths.Count+" extra="+extra);
        for(int i=0;i<10;i++){
            bool reverse=i%2!=0;
            double a=read(reverse),b=read(!reverse);
            Console.WriteLine(String.Format(System.Globalization.CultureInfo.InvariantCulture,
                "REFRESH pair={0} fifo={1:F3} priority={2:F3}",i,reverse?b:a,reverse?a:b));
        }
        var verify=new ScanRun();verify.SuggestRefresh(previous,true);
        string marker=Path.Combine(paths.Last(),"Battleye.ini");
        try{
            File.WriteAllText(marker,"");
            var changed=fresh();
            Catalog.InspectGames(changed,g=>g.Inspect(true),false,verify);
            Check(changed.Last().Blocked&&!changed.Last().Ready,"new marker overrides refresh schedule");
        }finally{File.Delete(marker);}
        Console.WriteLine("PASS Repeat scan uses measured installation order only and rechecks unchanged paths");
    }
    static void WalkGroup(string dir,List<string> paths,bool local,Game[] games,string[] names,string scope,DateTime when,int extra){
        var samples=paths.Select((path,i)=>QueueGame(path,i)).ToArray();
        int n=samples.Length;
        var more=new[]{extra,extra-12,extra-24};
        for(int i=0;i<n;i++){
            int rank=n-i-1;
            samples[i].WalkFolders=9+(rank<3?more[rank]:0);
            samples[i].WalkTicks=rank<3?250-10*rank:10;
            if(rank==1||rank==2)
                for(int j=0;j<more[rank];j++)Directory.CreateDirectory(Path.Combine(paths[i],"wide"+j));
        }
        var wanted=names.Reverse().Take(3).ToArray();
        string header=IndexPreview.Header(scope,names,samples);
        string[] order;
        Check(header==scope+"|walks-v2|63,62,61"&&IndexPreview.DecodeHeader(header,scope,names,out order)&&
            order.SequenceEqual(wanted),"three measured outliers");
        Check(IndexPreview.DecodeHeader(scope,scope,names,out order)&&order==null,"name-only preview");
        foreach(string bad in new[]{"63","63,","63,62,61,60","63,63","63,-1","63,062","62,64","61, 62","2|3","61,,62"})
            Check(!IndexPreview.DecodeHeader(scope+"|walks-v2|"+bad,scope,names,out order)&&order==null,"invalid group");
        var duplicate=(string[])names.Clone();duplicate[62]=names[63].ToUpperInvariant();
        Check(!IndexPreview.DecodeHeader(header,scope,duplicate,out order)&&order==null,"ambiguous cached group");
        var all=games.ToList();
        var queue=all.ToList();
        Check(Catalog.PrioritizeWalks(queue,all,wanted,3)==2&&queue.Take(2).Select(g=>g.Name).SequenceEqual(wanted.Take(2))&&
            queue.Skip(2).SequenceEqual(all.Take(n-2))&&all.SequenceEqual(games),"keep a reader for ordinary games");
        queue=all.ToList();
        Check(Catalog.PrioritizeWalks(queue,all,new[]{names[4],names[63],names[62]},5)==2&&queue[0]==games[4]&&
            queue[1]==games[63]&&queue[2]==games[62],"avoid displacing a qualifying early game");
        queue=all.ToList();
        all.Add(new Game{Name=wanted[0],Deferred=true});
        Check(Catalog.PrioritizeWalks(queue,all,wanted,5)==2&&queue[0]==games[62]&&queue[1]==games[61]&&
            queue.Last()==games[63],"ambiguous entry skipped without trusting the name");
        IndexPreview.Save(dir,scope,samples,when);
        var preview=new ScanRun();
        Check(IndexPreview.Read(dir,scope,when,preview).SequenceEqual(names)&&preview.TakeWalks().SequenceEqual(wanted)&&
            preview.TakeWalks()==null&&preview.Read().Choices==null,"group round trip is scheduling only");
        IndexPreview.Read(dir,scope,when,preview);
        preview.RetireCache();
        Check(preview.TakeWalks()==null,"no work hints survive retirement");
        int readers=Catalog.FolderReaders(n,Environment.ProcessorCount,true);
        int expected=local?Math.Min(readers-1,3):0;
        Func<bool,double> read=multi=>{
            var list=paths.Select((path,i)=>QueueGame(path,i)).ToList();
            var report=new ScanRun();
            Check(IndexPreview.Read(dir,scope,when,report).SequenceEqual(names),"read current hint");
            if(!multi)report.SuggestWalk(report.TakeWalks()[0]);
            var elapsed=System.Diagnostics.Stopwatch.StartNew();
            Catalog.InspectGames(list,g=>g.Inspect(true),true,report);
            elapsed.Stop();
            Check(list.Select(g=>g.Name).SequenceEqual(names)&&list.All(g=>!g.Incomplete&&!g.Ready)&&
                list.Select((g,i)=>g.WalkFolders==samples[i].WalkFolders&&g.WalkEntries==g.WalkFolders+7).All(x=>x),
                "inspect all folders and retain display order");
            report.Finish(null,new List<string>());
            Check(report.Details.Contains("long folder checks")==(multi&&expected>1)&&
                !report.Details.Contains(names.Last())&&!report.Details.Contains(paths.Last()),"report moved count without library details");
            return elapsed.Elapsed.TotalMilliseconds;
        };
        read(false);read(true);
        Console.WriteLine("WALKS local="+local+" readers="+readers+" moved="+expected+" games="+n);
        for(int i=0;i<10;i++){
            double a=read(i%2!=0),b=read(i%2==0);
            Console.WriteLine("WALKS pair="+i+" single_ms="+(i%2==0?a:b).ToString("F3",System.Globalization.CultureInfo.InvariantCulture)+
                " group_ms="+(i%2==0?b:a).ToString("F3",System.Globalization.CultureInfo.InvariantCulture));
        }
        Console.WriteLine("PASS Folder group scheduling, legacy headers, ambiguity, bounded readers, redaction and fresh inspections");
    }
    static void PreviewSaves(string folder,Game[] games,string[] names,string scope,DateTime when){
        string home=Directory.CreateDirectory(Path.Combine(folder,"preview-saves")).FullName;
        string file=Path.Combine(home,IndexPreview.FileName);
        IndexPreview.Save(home,scope,games,when);
        var saved=File.ReadAllBytes(file);
        var proof=new IndexPreview.Receipt();
        Check(IndexPreview.Read(home,scope,when,null,proof).SequenceEqual(names),"verified startup preview");
        IndexPreview.Save(home,scope,games,when.AddHours(11),proof);
        Check(proof.Skipped&&saved.SequenceEqual(File.ReadAllBytes(file))&&
            IndexPreview.Read(home,scope,when.AddHours(49))==null,"unchanged preview keeps ciphertext and original expiry");
        Check(!proof.CanSkip(home,"","",when),"receipt is single use");
        IndexPreview.Read(home,scope,when,null,proof);
        IndexPreview.Save(home,scope,games,when.AddHours(12),proof);
        Check(!proof.Skipped&&!saved.SequenceEqual(File.ReadAllBytes(file))&&
            IndexPreview.Read(home,scope,when.AddHours(49)).SequenceEqual(names),"bounded renewal");
        when=when.AddHours(12);
        IndexPreview.Read(home,scope,when,null,proof);
        var header=IndexPreview.Header(scope,names,games);
        string titles=String.Join("\n",names);
        Check(!proof.CanSkip(home,header,titles,when.AddTicks(-1)),"clock reversal");
        IndexPreview.Read(home,scope,when,null,proof);
        Check(!proof.CanSkip(home+"-other",header,titles,when),"another home");
        IndexPreview.Read(home,scope,when,null,proof);
        Check(!proof.CanSkip(home,scope,titles,when)&&header!=scope,"updated walk hints");
        IndexPreview.Read(home,scope,when,null,proof);
        Check(IndexPreview.Read(home,scope+"2",when,null,proof)==null&&!proof.CanSkip(home,header,titles,when),
            "invalid read clears eligibility");
        IndexPreview.Read(home,scope,when,null,proof);
        IndexPreview.Save(home,scope,games.Reverse(),when,proof);
        Check(!proof.Skipped&&IndexPreview.Read(home,scope,when).SequenceEqual(names.Reverse()),"order changed");
        IndexPreview.Read(home,scope,when,null,proof);
        IndexPreview.Save(home,scope,games,when,proof);
        Check(!proof.Skipped,"revert preview order");
        var clock=new System.Diagnostics.Stopwatch();
        Func<bool,double> cycle=skip=>{
            var prior=skip?new IndexPreview.Receipt():null;
            clock.Restart();
            var read=IndexPreview.Read(home,scope,when,null,prior);
            IndexPreview.Save(home,scope,games,when,prior);
            clock.Stop();
            Check(read.SequenceEqual(names)&&(!skip||prior.Skipped),"compare equivalent preview results");
            return clock.Elapsed.TotalMilliseconds;
        };
        cycle(true);cycle(false);
        for(int i=0;i<10;i++){
            double a=cycle(i%2!=0),b=cycle(i%2==0);
            Console.WriteLine("PREVIEW pair="+i+" rewrite_ms="+(i%2==0?a:b).ToString("F3",System.Globalization.CultureInfo.InvariantCulture)+
                " reuse_ms="+(i%2==0?b:a).ToString("F3",System.Globalization.CultureInfo.InvariantCulture));
        }
        IndexPreview.Read(home,scope,when,null,proof);
        IndexPreview.Clear(home);
        IndexPreview.Save(home,scope,games,when,proof);
        Check(proof.Skipped&&!File.Exists(file),"no recreation after external removal on a no-op");
        var shelf=new PlayShelf();
        shelf.SetRemember(false);shelf.Save(home);
        IndexPreview.Save(home,scope,games,when);
        Check(!File.Exists(file)&&IndexPreview.Read(home,scope,when,null,proof)==null,"respect remember-off");
        Console.WriteLine("PASS Preview reuse, original expiry, changed order, path, opt-out and clear");
    }
    static bool PreviousMarker(string n){
        return n.Contains("easyanticheat")||n.Contains("easy_anti_cheat")||n.Contains("battleye")||n.Contains("anticheat")||n.Contains("anti-cheat")||n=="start_protected_game.exe"||n.StartsWith("beservice")||n.Contains("gameguard")||n=="vgk.sys"||n=="faceitclient.exe"||n=="equ8"||n=="xigncode"||n=="mhyprot2.sys"||
            n.Contains("easy-anti-cheat")||n.Contains("anti_cheat")||n.StartsWith("xigncode")||n.StartsWith("nprotect")||n.StartsWith("vgk.")||n.StartsWith("denuvoanticheat");
    }
    static void CheckScanNames(){
        int unchanged=0,checkedNames=0;
        var random=new Random(2142);
        string[] samples={"asset_01.pak","BATTLEYE","beservice_x","vgk.sys","xigncode","equ8","mhyprot2.sys",
            "nProtect","antiCheat","anti-cheat","anti_cheat","easy_anti_cheat","easy-anti-cheat","easyanticheat",
            "denuvoanticheat","gameguard","start_protected_game.exe","FACEITCLIENT.EXE","vgk.kernel",
            "Sl.DLSS_G.DLL","世界.DLL","İSTANBUL","Straße","be\u00adservice","🎮GAME","a🚀mod.dll","unprotected.dat"};
        foreach(string prefix in new[]{"","unrelated_","İ","東京","♫"})
        foreach(string sample in samples)
        foreach(string suffix in new[]{"","-64",".exe",".bin","中文"}){
            string input=prefix+sample+suffix;
            string expected=input.ToLowerInvariant(),key=Game.ScanName(input);
            Check(key==expected&&Game.ProtectionMarker(key)==PreviousMarker(expected),"scan key or marker parity");
            checkedNames++;
        }
        for(int i=0;i<4096;i++){
            string input="asset_"+random.Next(100000).ToString(System.Globalization.CultureInfo.InvariantCulture)+".dat";
            string key=Game.ScanName(input);
            if(Object.ReferenceEquals(key,input))unchanged++;
            Check(!Game.ProtectionMarker(key),"asset name classified as protection");
        }
        Check(unchanged==4096,"ASCII name reuse");
        Console.WriteLine("PASS folder name classification matches prior checks for "+checkedNames+" variants and reuses "+unchanged+" lowercase asset strings");
    }
    static void AssetReuse(string home){
        string root=Directory.CreateDirectory(Path.Combine(home,"LeafTest")).FullName;
        try{
            string[] folders=Enumerable.Range(0,8).Select(i=>Directory.CreateDirectory(Path.Combine(root,"part"+i)).FullName).ToArray();
            foreach(var dir in folders){
                for(int i=0;i<20;i++)File.WriteAllText(Path.Combine(dir,"Texture_"+i+".dat"),"");
                File.WriteAllText(Path.Combine(dir,"demo-Win64-Shipping.exe"),"");
            }
            var game=new Game{Root=root,Name="fixture"};
            game.Inspect(true);
            Check(game.WalkEntries==176&&game.WalkFolders==9&&game.WalkReused>0&&game.Shipping.Count==8&&
                !game.Blocked&&!game.Incomplete,"only plain asset labels reused, every entry and executable inspected");
            var work=new ScanRun.Work();
            work.Record(System.Diagnostics.Stopwatch.GetTimestamp()-game.WalkTicks,game);
            string report=work.Line("Fixture");
            Check(report.Contains(game.WalkReused+" repeated asset names")&&!report.Contains("Texture_")&&!report.Contains(root),"local reuse aggregate");
            string nested=Path.Combine(folders.Last(),"Texture_3.dat");
            File.Delete(nested);Directory.CreateDirectory(nested);
            File.WriteAllText(Path.Combine(nested,"NVNGX_DLSSG.dll"),"");
            File.WriteAllText(Path.Combine(nested,"optiscaler.ini"),"");
            game.Inspect(true);
            Check(game.WalkFolders==10&&game.WalkEntries==178&&game.FoundFG&&game.OtherGenerator&&!game.Blocked,"asset name reused for a real folder");
            File.WriteAllText(Path.Combine(nested,"anti_cheat.pak"),"");
            game.Inspect(true);
            Check(game.Blocked&&game.WalkEntries==179&&game.FoundFG,"fresh protection marker on rescan");
            Directory.Delete(root,true);
            game.Inspect(true);
            Check(game.WalkReused==0&&game.Incomplete,"no retired reuse evidence");
        }finally{if(Directory.Exists(root))Directory.Delete(root,true);}
        string marker="Battleye.exe";
        string collision=Enumerable.Range(0,100000).Select(i=>"asset_"+i+".bin").First(n=>(n.GetHashCode()&511)==(marker.GetHashCode()&511));
        var guarded=new Game();guarded.VisitFixture(Enumerable.Repeat(collision,72).Concat(new[]{marker}).ToArray(),true);
        Check(guarded.WalkReused>0&&guarded.Blocked,"hash collision must not mask protection");
        var repeated=new Game();
        repeated.VisitFixture(Enumerable.Repeat("tile.png",80).ToArray(),true);
        int first=repeated.WalkReused;
        repeated.VisitFixture(new[]{"tile.png","Tile.png","Tile.png"},true);
        Check(first>0&&repeated.WalkReused==first+1,"per-walk ordinal key");
        foreach(bool shared in new[]{true,false}){
            var files=Enumerable.Range(0,24576).Select(i=>"Texture_asset_"+(shared?i%64:i)+".png").ToArray();
            Func<bool,double> measure=reuse=>{
                var sample=new Game();
                var sw=System.Diagnostics.Stopwatch.StartNew();
                sample.VisitFixture(files,reuse);
                sw.Stop();
                Check(sample.WalkEntries==files.Length&&!sample.Blocked&&!sample.Incomplete&&
                    (shared&&reuse?sample.WalkReused>files.Length/2:sample.WalkReused==0),"leaf classification count or identity");
                return sw.Elapsed.TotalMilliseconds;
            };
            measure(false);measure(true);
            for(int i=0;i<10;i++){
                bool reverse=i%2!=0;
                double a=measure(reverse),b=measure(!reverse);
                Console.WriteLine(String.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "ASSET shared={0} pair={1} prior_ms={2:F3} reuse_ms={3:F3}",shared,i,reverse?b:a,reverse?a:b));
            }
        }
        Console.WriteLine("PASS Asset names bounded per walk, directory replacement, hash collision, exact casing, fresh markers and redaction");
    }
    static void ScanGapChecks(string home){
        var name="Fixture gap";
        var root=Directory.CreateDirectory(Path.Combine(home,"gap-checks")).FullName;
        var game=new Game{Name=name,Root=root};
        string sub=Directory.CreateDirectory(Path.Combine(root,"test-private-folder")).FullName;
        File.WriteAllText(Path.Combine(sub,"nvngx_dlssg.dll"),"");
        Action<Exception,Game.ScanGap> simulate=(failure,expected)=>{
            int call=0;
            game.Inspect(true,delegate{if(++call==2)throw failure;});
            Check(call>=2&&game.Incomplete&&game.Gap==expected&&!game.Ready&&!game.CanChange&&
                !game.FoundFG,"late enumeration issue "+expected.Title);
            var run=new ScanRun();
            run.Finish(null,new List<string>(),1);
            run.DescribePartial(new List<Game>{game});
            Check(run.Partial&&run.Report.Contains(expected.Title)&&run.Advice.Contains(expected.Next)&&
                !run.Report.Contains(root)&&!run.Advice.Contains("test-private-folder"),"private path or missing guidance");
        };
        simulate(new UnauthorizedAccessException(sub),Game.ScanGap.Denied);
        simulate(new IOException(sub,unchecked((int)0x80070005)),Game.ScanGap.Denied);
        simulate(new IOException(sub,unchecked((int)0x80070020)),Game.ScanGap.Busy);
        simulate(new DirectoryNotFoundException(sub),Game.ScanGap.Missing);
        simulate(new PathTooLongException(sub),Game.ScanGap.Invalid);
        simulate(new IOException(sub),Game.ScanGap.Unreadable);
        var device=new IOException(sub,unchecked((int)0x8007045D));
        int calls=0;
        try{
            game.Inspect(true,delegate{if(++calls==2)throw device;});
            throw new Exception("media fault swallowed");
        }catch(IOException ex){Check(ex==device&&game.Gap==Game.ScanGap.Storage,"device error preserved");}
        calls=0;
        try{
            game.Inspect(true,delegate{if(++calls==2)throw new OperationCanceledException();});
            throw new Exception("late cancellation swallowed");
        }catch(OperationCanceledException){
            Check(game.Gap==null&&game.Incomplete&&!game.Ready&&!game.CanRestore,"cancellation retires previous advice");
        }
        Check(game.FixtureWalkLimit==8000,"folder ceiling unchanged");
        game.FixtureWalkLimit=1;
        game.Inspect(true);
        Check(game.WalkFolders==1&&game.Gap==Game.ScanGap.Limit&&!game.FoundFG,"limit holds partial inspection");
        game.FixtureWalkLimit=8000;
        var attributes=File.GetAttributes(sub);
        try{
            File.SetAttributes(sub,attributes|FileAttributes.Offline);
            game.Inspect(true);
            Check(game.Gap==Game.ScanGap.Offline&&!game.FoundFG&&game.WalkFolders==1,"offline directory skipped");
        }finally{File.SetAttributes(sub,attributes);}
        game.Inspect(true);
        Check(game.Gap==null&&!game.Incomplete&&game.FoundFG&&game.WalkFolders==2,"fresh retry clears issue");
        Directory.Delete(root,true);
        game.Inspect(true);
        Check(game.Gap==Game.ScanGap.Missing&&game.WalkFolders==0&&!game.FoundFG&&!game.Reason.Contains(root),
            "absent root and retired evidence");
        Console.WriteLine("PASS Folder gaps classify missing, denied, locked, offline, path and limit errors, preserve device faults and cancel safely");
    }
    static void FolderInventory(string home){
        CheckScanNames();
        ScanGapChecks(home);
        string root=Directory.CreateDirectory(Path.Combine(home,"世界")).FullName;
        string path=Directory.CreateDirectory(Path.Combine(root,"engine")).FullName;
        string backup=Directory.CreateDirectory(Path.Combine(root,".FrameDeck-check")).FullName;
        File.WriteAllText(Path.Combine(backup,"Battleye.ini"),"");
        foreach(var n in new[]{"nvngx_DLSSG.dll","sl.dlss_g.dll","NVNGX_dlss.dll","client-Win64-Shipping.exe","optiscaler.ini","unused.dat"})
            File.WriteAllText(Path.Combine(path,n),"");
        var game=new Game{Name="fixture",Root=root};
        game.Inspect(true);
        Check(!game.Blocked&&game.FoundSR&&game.FGPair&&game.FoundFG&&game.OtherGenerator&&game.Shipping.Single()==
            Path.Combine(path,"client-Win64-Shipping.exe"),"preserve paths, ignore backups and detect competing generators");
        Directory.CreateDirectory(Path.Combine(path,"EasyAntiCheat"));
        game.Inspect(true);
        Check(game.Blocked,"directory protection markers survive filtering");
        Check(game.FoundSR&&game.FGPair&&game.OtherGenerator&&game.Shipping.Count==1,
            "finding a protection marker does not stop renderer or generator discovery");
        var timing=new ScanRun.Work();
        timing.Record(System.Diagnostics.Stopwatch.GetTimestamp()-game.WalkTicks,game);
        var line=timing.Line("Folders");
        Check(game.WalkFolders==3&&game.WalkEntries==9&&line.Contains("3 folders, 9 entries")&&
            !line.Contains(game.Name)&&!line.Contains(root)&&!line.Contains("Battleye"),"folder costs are aggregated without file identity");
        Directory.Delete(root,true);game.Inspect(true);
        Check(game.Incomplete&&!game.FoundFG&&!game.OtherGenerator,"vanished folder must retire scan evidence");
        Console.WriteLine("PASS Unicode game paths, mixed-case plugins, shipping binary, generator conflict, protection and removal");
    }
    static byte[] DenseShard(int count,int extra,int fields,int valueSize,int invalid){
        using(var ms=new MemoryStream())
        using(var w=new BinaryWriter(ms)){
            string[] names={"AppInfo","AppId","Common","Type","Name","Category","category_2",
                "requires_internet_for_singleplayer","Config","Launch","0","Executable","unused","anti_cheat","VACEnabled"};
            w.Write(0x0756442A);w.Write(1);w.Write(0L);
            w.Write(count);w.Write(count*80);w.Write(names.Length+extra);w.Write(0);w.Write(new byte[12+count*80]);
            Action<string> text=s=>{w.Write(Encoding.UTF8.GetBytes(s));w.Write((byte)0);};
            foreach(string key in names)text(key);
            for(int i=0;i<extra;i++)text("unused_key_"+i);
            long data=ms.Position;
            ms.Position=28;w.Write((int)data-44-count*80);ms.Position=data;
            Action<byte,int> item=(type,index)=>{w.Write(type);w.Write(index);};
            string payload=new string('x',valueSize);
            for(int i=0;i<count;i++){
                int id=111000+i;
                long start=ms.Position;
                w.Write(new byte[20]);
                item(0,0);item(2,1);w.Write(id);item(0,2);
                item(1,3);text("Game");item(1,4);text("Série / 世界 "+i);
                item(0,5);item(2,6);w.Write(1);w.Write((byte)8);
                item(1,7);text("0");item(7,12);w.Write(1234L);
                if(i%3==1){item(1,13);text("on");}
                if(i%3==2){item(2,14);w.Write(1);}
                for(int j=0;j<fields;j++){item(1,12);text(payload);}
                w.Write((byte)8);
                item(0,8);item(0,9);item(0,10);item(1,11);text("bin/Spiel"+i+".exe");
                // action, launch, config, appinfo and the root object
                for(int j=0;j<5;j++)w.Write((byte)8);
                if(i==0&&invalid==1){ms.Position=start+21;w.Write(-1);}
                if(i==0&&invalid==2){ms.Position=start+21;w.Write(names.Length+extra);}
                if(i==0&&invalid==3){ms.Position=ms.Length-6;w.Write(new byte[]{90,90,90,90,90,90});}
                long end=ms.Length;
                ms.Position=44+i*80;w.Write(id);w.Write((uint)(start-data));w.Write((int)(end-start));
                ms.Position=end;
            }
            return ms.ToArray();
        }
    }
    static void ShardReads(){
        const int count=51;
        var ids=new HashSet<string>(Enumerable.Range(111000,count).Select(i=>i.ToString()));
        foreach(bool prior in new[]{true,false}){
            var max=SteamInfo.ReadShardFixture(DenseShard(1,2,1,65536,0),ids,prior);
            Check(max.Count==1&&max.Single().Value.Eligible,"exact value bound");
            Check(SteamInfo.ReadShardFixture(DenseShard(1,2,1,65537,0),ids,prior).Count==0,"oversize field");
            for(int invalid=1;invalid<=3;invalid++){
                var held=SteamInfo.ReadShardFixture(DenseShard(2,1,1,0,invalid),ids,prior);
                Check(held.Count==1&&held.ContainsKey("111001"),"bad key or unterminated value stays inside one record");
            }
        }
        var corrupt=DenseShard(2,18,1,0,0);
        corrupt[44+2*80+BitConverter.ToInt32(corrupt,28)-1]=7;
        try{
            Check(SteamInfo.ReadShardFixture(corrupt,ids,false).Count==0,"unrequested key still validated");
        }catch(InvalidDataException){}
        foreach(int extra in new[]{0,16384}){
            byte[] shard=DenseShard(count,extra,128,112,0);
            Func<bool,double> measure=prior=>{
                var sw=System.Diagnostics.Stopwatch.StartNew();
                var result=SteamInfo.ReadShardFixture(shard,ids,prior);
                sw.Stop();
                Check(result.Count==count,"all fixture games read");
                for(int i=0;i<count;i++){
                    var game=result[(111000+i).ToString()];
                    Check(game.Name=="Série / 世界 "+i&&game.Protected==(i%3!=0)&&game.Eligible==(i%3==0)&&
                        game.LaunchFiles.Single()=="bin/Spiel"+i+".exe"&&game.Tags.SetEquals(new[]{2})&&
                        game.OfflineEvidence&&!game.NeedsNetwork,"shard launch, UTF-8, flags, tags or eligibility");
                }
                return sw.Elapsed.TotalMilliseconds;
            };
            measure(false);measure(true);
            for(int i=0;i<10;i++){
                bool reverse=i%2!=0;
                double a=measure(!reverse),b=measure(reverse);
                Console.WriteLine(String.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "SHARD extra={0} pair={1} prior_ms={2:F3} bounded_ms={3:F3}",extra,i,reverse?b:a,reverse?a:b));
            }
        }
        Console.WriteLine("PASS Steam shard bounds, unused key validation, record isolation, protection flags and renderer identity");
    }
    static void IndexedMetadata(string home){
        ShardReads();
        // A decimal normalization must not grant an alias access to a different record.
        foreach(var comparer in new IEqualityComparer<string>[] {EqualityComparer<string>.Default,
            StringComparer.Ordinal,StringComparer.OrdinalIgnoreCase,StringComparer.InvariantCulture}){
            var requested=new HashSet<string>(new[]{"0","321","4294967295","0001"," 2","3 ","+4",
                "5\0","4294967296","-1",null,""},comparer);
            var lookup=new SteamInfo.RequestedIds(requested);
            foreach(uint candidate in new uint[]{0,1,2,3,4,5,321,322,uint.MaxValue})
                Check(lookup.Contains(candidate)==requested.Contains(candidate.ToString()),"binary Steam ID exact membership");
        }
        Console.WriteLine("PASS Steam metadata numeric membership, canonical names, uint bounds and comparer fallback");
        Check(SteamInstall.ManifestReaders(true,true,90,12)==5&&SteamInstall.ManifestReaders(true,true,90,8)==4&&
            SteamInstall.ManifestReaders(true,true,90,4)==3&&SteamInstall.ManifestReaders(true,true,90,2)==1&&
            SteamInstall.ManifestReaders(true,false,90,12)==1&&SteamInstall.ManifestReaders(true,true,23,12)==1&&
            SteamInstall.ManifestReaders(true,true,63,12)==3&&SteamInstall.ManifestReaders(false,true,90,12)==3,
            "bounded foreground reads, watch limits and serial secondary drives");
        string steam=Path.Combine(home,"indexed");
        const string exe=@"bin\王国.exe";
        Cache(steam,exe);
        byte[] old=File.ReadAllBytes(Path.Combine(steam,@"appcache\appinfo.vdf"));
        int table=(int)BitConverter.ToInt64(old,8);
        string path=Path.Combine(Directory.CreateDirectory(Path.Combine(steam,@"appcache\appinfo")).FullName,"appinfo_01.vdf");
        using(var w=new BinaryWriter(File.Create(path))){
            w.Write(0x0756442A);w.Write(1);w.Write(0L);
            w.Write(2);w.Write(160);w.Write(BitConverter.ToInt32(old,table));w.Write(old.Length-table-4);
            w.Write(new byte[12]);
            w.Write(123);w.Write(UInt32.MaxValue);w.Write(999);w.Write(new byte[68]);
            w.Write(987654321);w.Write(0);w.Write(20+table-84);w.Write(new byte[68]);
            w.Write(old,table+4,old.Length-table-4);
            w.Write(new byte[20]);w.Write(old,84,table-84);
        }
        var ids=new HashSet<string>{"987654321","123"};
        var result=SteamInfo.Load(steam,ids);
        Check(result.Count==1&&result.Single().Value.Eligible&&result.Single().Value.LaunchFiles.Single()==exe,"indexed launch metadata");
        Check(SteamInfo.Load(steam,new HashSet<string>{"456"}).Count==0,"foreign shard");
        // A cache rebuild may leave a second shard behind. Neither order
        // nor concurrent discovery may grant authority to a duplicate ID.
        var folder=Path.GetDirectoryName(path);
        for(int i=2;i<=32;i++)File.WriteAllBytes(Path.Combine(folder,"appinfo_"+i.ToString("x2")+".vdf"),new byte[0]);
        Check(SteamInfo.Load(steam,ids,true).Single().Value.LaunchFiles.Single()==exe,"foreground shard match");
        var duplicate=Path.Combine(folder,"appinfo_ef.vdf");
        File.Copy(path,duplicate);
        var duplicates=new HashSet<string>();
        Check(SteamInfo.Load(steam,ids,true,duplicates).Count==0&&SteamInfo.Load(steam,ids).Count==0&&
            duplicates.SetEquals(new[]{"987654321"}),"duplicate shard held in inventory and at launch");
        File.Delete(duplicate);
        Check(SteamInfo.Load(steam,ids,true).Count==1,"fresh inventory recovers after cache rebuild");
        byte[] valid=File.ReadAllBytes(path);
        foreach(int pos in new[]{28,128,132,204+old.Length-table-5}){
            byte[] broken=(byte[])valid.Clone();broken[pos]=255;
            File.WriteAllBytes(path,broken);
            Check(SteamInfo.Load(steam,ids).Count==0,"malformed table, offset, size or missing terminator");
        }
        File.WriteAllBytes(path,valid.Take(123).ToArray());
        Check(SteamInfo.Load(steam,ids).Count==0,"short directory");
        Console.WriteLine("PASS indexed metadata, malformed shard, UTF-8 renderer and truncated index");
    }
    static void Components(string root){
        var g=new Game{Root=root,Plugin=root};
        foreach(string n in new[]{"sl.dlss_g.dll","sl.common.dll","nvngx_dlssg.dll"})
            g.RuntimeFiles.Add(Path.Combine(root,n));
        Reject(()=>RuntimeSet.Inventory(g),"missing interposer");
        g.RuntimeFiles.Add(Path.Combine(root,"SL.Interposer.dll"));
        var set=RuntimeSet.Inventory(g);
        Check(set.Length==4&&set.All(x=>x.After.Length==64)&&set.Count(x=>x.Name=="nvngx_dlssg.dll")==1,"minimal unlisted FG set");
        foreach(string extra in new[]{"sl.custom.dll","sl.dlss_d.dll","sl.common.dll",@"separate\nvngx_dlss.dll",@"..\nvngx_dlss.dll"}){
            g.RuntimeFiles.Add(Path.Combine(root,extra));
            Reject(()=>RuntimeSet.Inventory(g),"unknown, incomplete, duplicate or out-of-tree DLL");
            g.RuntimeFiles.RemoveAt(g.RuntimeFiles.Count-1);
        }
        g.Plugin=Path.Combine(root,@"Future\Plugins\NVIDIA\StreamlineCore\Binaries\ThirdParty\Win64");
        g.RuntimeFiles.Clear();
        foreach(var p in set)g.RuntimeFiles.Add(Path.Combine(g.Plugin,p.Name));
        g.RuntimeFiles.Add(Path.Combine(root,@"Future\Plugins\NVIDIA\DLSS\Binaries\ThirdParty\Win64\nvngx_dlss.dll"));
        g.RuntimeFiles.Add(Path.Combine(g.Plugin,"sl.dlss.dll"));
        Check(RuntimeSet.Inventory(g).Length==6&&!RuntimeSet.Component("nvngx_dlssnr.dll"),"sibling upscaler and NR isolation");
        Func<string,string,Version,bool> valid=(name,id,v)=>RuntimeSet.Identity(name,"NVIDIA STREAMLINE PRODUCTION",id,"PLUGIN - PRODUCTION",v);
        var old=new Version(2,11,3,0);
        Check(valid("sl.dlss_g.dll","SL.DLSS_G",old)&&!valid("sl.dlss_g.dll","SL.REFLEX",old)&&
            !valid("sl.dlss_g.dll","SL.DLSS_G",new Version(2,15,0,0))&&
            !valid("sl.dlss_g.dll","SL.DLSS_G",new Version(1,5,0,0)),"component identity and no downgrade");
        Check(RuntimeSet.Identity("nvngx_dlssg.dll","NVIDIA DLSS-G","DLSS-G","DVS PRODUCTION",new Version(3,7,0,0))&&
            !RuntimeSet.Identity("nvngx_dlssg.dll","NVIDIA DLSS-G","DLSS-G","DEVELOPMENT",new Version(3,7,0,0)),
            "production DLSS-G only");
        Console.WriteLine("PASS unlisted Streamline inventories, sibling paths, version ceilings and component identity");
    }
    static void Rebirth(string home){
        string root=Directory.CreateDirectory(Path.Combine(home,"RebirthFixture")).FullName;
        string dir=Directory.CreateDirectory(Path.Combine(root,@"End\Binaries\Win64")).FullName;
        var game=new Game{AppId="2909400",Install=new SteamInstall{Id="2909400",Root=root,Build="23447986"},Root=root,Dir=dir,
            Exe=Path.Combine(dir,"ff7rebirth_.exe"),Plugin=Path.Combine(root,@"Engine\Plugins\StreamlineSubset\Binaries\ThirdParty\Win64")};
        Check(GraphicsSwitch.RebirthLayoutIssue(game).Contains("No xinput1_3.dll"),"missing INI reader");
        // Only an inert header and a name marker. Nothing is loaded.
        string file=game.At("xinput1_3.dll");
        using(var w=new BinaryWriter(File.Create(file))){
            w.Write((ushort)0x5a4d);w.BaseStream.Position=60;w.Write(64);
            w.Write(0x4550);w.Write((ushort)0x8664);w.BaseStream.Position=86;
            w.Write((ushort)0x2002);w.Write((ushort)0x20b);w.BaseStream.SetLength(129);
        }
        Check(GraphicsSwitch.RebirthLayoutIssue(game).Contains("no FFVIIHook marker"),"foreign reader filename");
        using(var w=new BinaryWriter(File.Open(file,FileMode.Append)))w.Write(Encoding.Unicode.GetBytes("FFVIIHook"));
        Check(GraphicsSwitch.RebirthLayoutIssue(game)=="","recognized reader layout");
        RebirthTests.Run(game,home);
        game.Install.Build="future";
        Check(GraphicsSwitch.RebirthLayoutIssue(game).Contains("23447986"),"untested Rebirth build");
        Console.WriteLine("PASS Rebirth layout, INI reader marker, unrelated controller proxy and build change");
    }
    static void DisplayDefault(string home){
        var game=new Game{Root=Directory.CreateDirectory(Path.Combine(home,"OtherEngine")).FullName,AppId="9876129"};
        string source=Path.Combine(Directory.CreateDirectory(Path.Combine(game.Root,"Config")).FullName,"DefaultVideo.cfg");
        string user=Path.Combine(Directory.CreateDirectory(Path.Combine(home,"OtherPrefs")).FullName,"Video.cfg");
        string original="[Display]\nVSync=False\nTextureQuality=Ultra\n";
        string defaults="[Display]\nVSync=True\nTextureQuality=High\nDLSSFGEnabled=Off\n";
        File.WriteAllText(user,original);
        var noKey=GraphicsSwitch.Find(new[]{user});
        Func<GraphicsSwitch.MatchFile> infer=()=>GraphicsSwitch.Missing(game,new[]{user},noKey);
        File.WriteAllText(source,defaults.Replace("VSync","Unrelated"));
        Check(infer()==noKey,"one common key insufficient");
        File.WriteAllText(source,defaults.Replace("[Display]","[Video]"));
        Check(infer()==noKey,"different graphics section");
        File.WriteAllText(source,defaults);
        foreach(string disabled in new[]{"DLSS=Off","bDLSS=Disabled","EnableDLSS=False"}){
            File.WriteAllText(user,original+disabled+"\n");
            Check(GraphicsSwitch.Find(new[]{user}).Conflict&&infer()==noKey,"preserve explicitly disabled upscaler");
        }
        File.WriteAllText(user,original);
        var option=infer();
        Check(option.Insert&&GraphicsSwitch.Write(option,game.AppId,false,delegate{}),"match non-Unreal setting");
        Check(File.ReadAllText(user)=="[Display]\nDLSSFGEnabled=On\nVSync=False\nTextureQuality=Ultra\n"&&
            File.ReadAllText(source)==defaults,"copy only the declared control");
        Check(GraphicsSwitch.Write(GraphicsSwitch.Find(new[]{user}),game.AppId,true,delegate{})&&
            File.ReadAllText(user)==original,"restore display file");
        Console.WriteLine("PASS cross-engine graphics defaults, neighboring settings, section mismatch and rollback");
    }
    static void Missing(string home){
        string root=Directory.CreateDirectory(Path.Combine(home,"MissingSetting")).FullName;
        string dir=Directory.CreateDirectory(Path.Combine(root,@"Saved\Config\WindowsNoEditor")).FullName;
        string user=Path.Combine(dir,"GameUserSettings.ini"),engine=Path.Combine(dir,"Engine.ini");
        string section="[/Script/Future.FutureGameUserSettings]\r\n";
        string defaults=section+"bEnableDLSSFrameGeneration=False\r\n",original=section+"Volume=31\r\n";
        string id="9876123";
        File.WriteAllText(user,original,new UTF8Encoding(true));
        var game=new Game{AppId=id,Dir=root,Root=root};
        var noKey=GraphicsSwitch.Find(new[]{user});
        Check(noKey.Key==null&&!noKey.Enabled&&!noKey.Conflict,"absence is not activation");
        Func<GraphicsSwitch.MatchFile> infer=()=>GraphicsSwitch.Missing(game,new[]{user},noKey);
        Check(infer()==noKey,"no project evidence");
        game.AppId="2909400";
        Check(infer().ReaderIssue.Contains("Steam installation")&&!File.Exists(engine),"unrecognized Rebirth setup left alone");
        game.AppId=id;
        string sources=Directory.CreateDirectory(Path.Combine(root,"Config")).FullName;
        string first=Path.Combine(sources,"DefaultGameUserSettings.ini"),second=Path.Combine(sources,"DefaultEngine.ini");
        File.WriteAllText(second,"[ConsoleVariables]\nr.Streamline.DLSSG.Enable=0\n");
        Check(infer().Create&&infer().Path==engine,"project declares a Streamline override");
        File.WriteAllText(first,defaults);
        Check(infer().GeneratorRisk&&!infer().Insert,"two defaults conflict");
        File.WriteAllText(second,"[Other]\nSize=3\n");
        var plan=infer();
        Check(plan!=null&&plan.Insert&&GraphicsSwitch.Pending(plan,id),"missing setting inferred from declared default");
        Check(GraphicsSwitch.FromDefaults(user,original,defaults.Replace("Future.","Different."))==null,"wrong section");
        Reject(()=>GraphicsSwitch.FromDefaults(user,original,defaults.Replace("False","2")),"unknown mode");
        Check(GraphicsSwitch.FromDefaults(user,original+";bEnableDLSSFrameGeneration=False",defaults)==null,"commented override preserved");
        Check(GraphicsSwitch.FromDefaults(user,original,defaults+"bUseFSR3FrameGeneration=True\r\n")==null,"conflicting default");
        Check(GraphicsSwitch.Write(plan,id,false,delegate{}),"append one declared key");
        Check(File.ReadAllText(user)==section+"bEnableDLSSFrameGeneration=True\r\nVolume=31\r\n","exact insertion");
        Check(File.ReadAllText(first)==defaults,"factory defaults preserved");
        var snapshot=File.ReadAllText(user);
        File.WriteAllText(user,snapshot.Replace("bEnable","bUse"));
        var renamed=GraphicsSwitch.Parse(user,File.ReadAllText(user));
        Check(!GraphicsSwitch.CanRestore(renamed,id)&&GraphicsSwitch.Status(renamed,id).Contains("no longer matches"),"no false undo for renamed switch");
        Reject(()=>GraphicsSwitch.Write(GraphicsSwitch.Parse(user,File.ReadAllText(user)),id,true,delegate{}),"changed key");
        File.WriteAllText(user,snapshot,new UTF8Encoding(true));
        File.AppendAllText(user,"Brightness=2\r\n");
        var active=GraphicsSwitch.Parse(user,File.ReadAllText(user));
        Check(GraphicsSwitch.CanRestore(active,id)&&GraphicsSwitch.Write(active,id,true,delegate{})&&
            File.ReadAllText(user)==original+"Brightness=2\r\n","unrelated edits retained");
        const string cvar="r.Streamline.DLSSG.Enable";
        var fresh=GraphicsSwitch.Plan(engine,"",cvar,"1","ConsoleVariables","fixture",true);
        Check(GraphicsSwitch.Plan(engine,"","other.command","1","ConsoleVariables","fixture",true)==null,"no foreign commands");
        Check(GraphicsSwitch.Plan(engine,"; "+cvar+"=0",cvar,"1","ConsoleVariables","fixture",false)==null,"commented Streamline command preserved");
        Check(GraphicsSwitch.Write(fresh,id,false,delegate{})&&File.ReadAllText(engine)=="[ConsoleVariables]\r\n"+cvar+"=1\r\n","new Engine.ini");
        var created=GraphicsSwitch.Parse(engine,File.ReadAllText(engine));
        Check(GraphicsSwitch.Write(created,id,true,delegate{})&&!File.Exists(engine),"archive unchanged created file");
        Reject(()=>GraphicsSwitch.Write(fresh,id,false,()=>File.WriteAllText(engine,"new user settings")),"new file race");
        Check(File.ReadAllText(engine)=="new user settings","never overwrite a concurrently created file");
        string old="[ConsoleVariables]\nOther=3\n";
        File.WriteAllText(engine,old.ToLowerInvariant());
        var lower=GraphicsSwitch.Plan(engine,File.ReadAllText(engine),cvar,"1","ConsoleVariables","fixture",false);
        Check(GraphicsSwitch.Write(lower,id,false,delegate{})&&
            GraphicsSwitch.Write(GraphicsSwitch.Parse(engine,File.ReadAllText(engine)),id,true,delegate{})&&
            File.ReadAllText(engine)==old.ToLowerInvariant(),"case-insensitive section receipt");
        File.WriteAllText(engine,old);
        var add=GraphicsSwitch.Plan(engine,old,cvar,"1","ConsoleVariables","fixture",false);
        Check(GraphicsSwitch.Write(add,id,false,delegate{})&&File.ReadAllText(engine)=="[ConsoleVariables]\n"+cvar+"=1\nOther=3\n","existing section and line endings");
        File.WriteAllText(engine,old);
        Check(!GraphicsSwitch.Pending(add,id)&&GraphicsSwitch.Status(add,id).Contains("paused"),"manual key removal held");
        File.WriteAllText(engine,"bUseFSR3FrameGeneration=True");
        Check(GraphicsSwitch.Find(new[]{user,engine}).Conflict,"competing-only file blocks insertion");
        string xml=Path.Combine(dir,"video.xml"),json=Path.Combine(dir,"settings.json");
        File.WriteAllText(xml,"<video><FSR3FrameGeneration value='true'/></video>");
        File.WriteAllText(json,"{\"FrameGeneration\":{\"enabled\":true}}");
        Check(GraphicsSwitch.Find(new[]{user,xml}).Conflict&&GraphicsSwitch.Find(new[]{user,json}).Conflict,"nested and custom competing controls");
        Reject(()=>GraphicsSwitch.Parse(user,"[Defaults]\nDLSSFG=False"),"defaults section");
        Reject(()=>GraphicsSwitch.Parse("settings.json","{\"defaults\":{\"DLSSFG\":false}}"),"default graphics JSON");
        Console.WriteLine("PASS missing DLSS FG key, Engine.ini creation, concurrent changes, manual removal and selective rollback");
    }
    static void Interrupted(string home){
        string dir=Directory.CreateDirectory(Path.Combine(home,"Locked")).FullName;
        string path=Path.Combine(dir,"GameUserSettings.ini"),id="77";
        string marker=path+".FrameDeck-DLSSFG-"+id+".bak";
        string section="[/Script/Test.TestGameUserSettings]\r\n";
        string original=section+"Music=42\r\n",defaults=section+"bUseDLSSFG=False\r\n";
        File.WriteAllText(path,original);
        Func<GraphicsSwitch.MatchFile> plan=()=>GraphicsSwitch.FromDefaults(path,File.ReadAllText(path),defaults);
        using(var locked=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
            Reject(()=>GraphicsSwitch.Write(plan(),id,false,delegate{}),"locked settings");
        Check(File.Exists(marker+".pending")&&!File.Exists(marker+".receipt")&&File.ReadAllText(path)==original&&
            GraphicsSwitch.Pending(plan(),id)&&GraphicsSwitch.Status(plan(),id).Contains("retry"),"retry locked write");
        File.AppendAllText(path,"Brightness=2\r\n");
        Check(!GraphicsSwitch.Pending(plan(),id),"preserve intervening edits");
        Reject(()=>GraphicsSwitch.Write(plan(),id,false,delegate{}),"stale intent");
        File.WriteAllText(path,original);
        Check(GraphicsSwitch.Write(plan(),id,false,delegate{})&&!File.Exists(marker+".pending")&&
            File.ReadAllText(marker+".inserted")==original,"retry after file unlocked");
        File.Move(marker+".receipt",marker+".pending");
        var after=GraphicsSwitch.Find(new[]{path});
        Check(GraphicsSwitch.CanRestore(after,id)&&GraphicsSwitch.Write(after,id,true,delegate{})&&
            File.ReadAllText(path)==original,"restore interrupted commit");
        File.WriteAllText(marker+".receipt","old receipt");
        Check(!GraphicsSwitch.Pending(plan(),id),"never overwrite completed receipt");
        Console.WriteLine("PASS interrupted DLSS FG write, locked file retry, changed data hold and mid-commit rollback");
    }
    static void UndoReviewChecks(Game g,string home,string user){
        string backup=user+".FrameDeck-DLSSFG-"+g.AppId+".bak.inserted";
        string before=File.ReadAllText(user);
        var original=File.ReadAllBytes(backup);
        Func<GameFrameSettings.UndoReview> open=()=>new GameFrameSettings.UndoReview(g,home,false);
        using(var plan=open()){
            Check(plan.Description.Contains(user)&&plan.Description.Contains(g.Exe)&&plan.Description.Contains("remove the added override")&&
                plan.Description.Contains("Pause for this game")&&!plan.Description.Contains("Contrast=")&&!AutoInstall.GraphicsHeld(home,g),
                "undo review names exact target and leaves unrelated values private");
        }
        Check(File.ReadAllText(user)==before&&!AutoInstall.GraphicsHeld(home,g),"cancel is read only");
        using(var plan=open()){
            DateTime at=File.GetLastWriteTimeUtc(user);
            string external=before.Replace("Contrast=3","Contrast=9");
            Check(external!=before,"changed fixture");
            File.WriteAllText(user,external);File.SetLastWriteTimeUtc(user,at);
            Reject(()=>plan.Apply(),"same-size setting edit after preview");
            Check(File.ReadAllText(user)==external&&!AutoInstall.GraphicsHeld(home,g),"external edit survives stale review");
            File.WriteAllText(user,before);
        }
        using(var plan=open()){
            string temp=backup+".new";
            File.WriteAllBytes(temp,original);File.Replace(temp,backup,null);
            Reject(()=>plan.Apply(),"replaced backup despite identical contents");
            Check(File.ReadAllBytes(backup).SequenceEqual(original)&&!AutoInstall.GraphicsHeld(home,g),"replacement untouched");
        }
        using(var plan=open()){
            var prior=g.Install.Build;
            g.Install.Build="review-drift";
            try{Reject(()=>plan.Apply(),"changed installation");}finally{g.Install.Build=prior;}
        }
        using(var plan=open()){
            AutoInstall.HoldGraphics(home,g,true);
            Reject(()=>plan.Apply(),"manual pause changed");
            Check(AutoInstall.GraphicsHeld(home,g),"manual pause survives");
            Reject(()=>{using(new GameFrameSettings.UndoReview(g,home,false,true)){}},"pause since the Sessions card was drawn");
            using(var explicitReview=open())Check(explicitReview.Description.Contains("Stay paused"),"explicit review keeps the pause");
            string pauseFile=Path.Combine(home,"skip-"+g.AppId+".txt.graphics");
            Action replacePause=delegate{
                var temp=pauseFile+".new";
                var stamp=File.GetLastWriteTimeUtc(pauseFile);
                File.WriteAllBytes(temp,File.ReadAllBytes(pauseFile));
                File.Replace(temp,pauseFile,null);
                File.SetLastWriteTimeUtc(pauseFile,stamp);
            };
            using(var stale=open()){
                replacePause();
                Reject(()=>stale.Apply(),"newer identical graphics pause during undo");
                Check(File.ReadAllText(user)==before&&AutoInstall.GraphicsHeld(home,g),"new pause survives stale undo");
            }
            Func<GameFrameSettings.ResumeReview> resume=()=>new GameFrameSettings.ResumeReview(g,home,false);
            using(var review=resume()){
                Check(review.Description.Contains(g.Exe)&&review.Description.Contains("Remove pause")&&
                    !review.Description.Contains("Contrast="),"resume preview names the installation without unrelated settings");
                replacePause();
                Reject(review.Apply,"renewed pause during consent");
            }
            using(var review=resume()){
                AutoInstall.Hold(home,g,true);
                try{Reject(review.Apply,"new manual hold during consent");}
                finally{AutoInstall.Hold(home,g,false);}
            }
            using(var review=resume()){
                var build=g.Install.Build;
                g.Install.Build="changed";
                try{Reject(review.Apply,"new build during consent");}finally{g.Install.Build=build;}
            }
            using(var review=resume()){
                var stamp=File.GetLastWriteTimeUtc(user);
                File.WriteAllText(user,before.Replace("Contrast=3","Contrast=9"));
                File.SetLastWriteTimeUtc(user,stamp);
                try{Reject(review.Apply,"same-stamp settings edit during consent");}
                finally{File.WriteAllText(user,before);}
            }
            using(var review=resume()){
                var stamp=File.GetLastWriteTimeUtc(user);
                string next=user+".replacement";
                File.WriteAllBytes(next,File.ReadAllBytes(user));
                File.Replace(next,user,null);
                File.SetLastWriteTimeUtc(user,stamp);
                Reject(review.Apply,"identical graphics file replaced during consent");
            }
            var originalGpu=Hardware.Current;
            try{
                Hardware.Current=Hardware.Classify("NVIDIA GeForce RTX 5060");
                using(var review=resume()){
                    bool enabled=GameFrameSettings.Automatic(home);
                    try{
                        GameFrameSettings.SetAutomatic(home,!enabled);
                        Check(GameFrameSettings.Automatic(home)!=enabled,"graphics policy changed in fixture");
                        Reject(review.Apply,"automatic switch changed during consent");
                    }finally{GameFrameSettings.SetAutomatic(home,enabled);}
                }
            }finally{Hardware.Current=originalGpu;}
            using(var review=resume()){
                var stamp=File.GetLastWriteTimeUtc(g.Exe);
                var bytes=File.ReadAllBytes(g.Exe);
                var change=(byte[])bytes.Clone();
                change[change.Length-1]^=1;
                try{
                    File.WriteAllBytes(g.Exe,change);File.SetLastWriteTimeUtc(g.Exe,stamp);
                    Reject(review.Apply,"same-stamp renderer edit during consent");
                }finally{File.WriteAllBytes(g.Exe,bytes);File.SetLastWriteTimeUtc(g.Exe,stamp);}
            }
            Check(AutoInstall.GraphicsHeld(home,g)&&File.ReadAllText(user)==before,"late changes leave edits paused");
            using(var review=resume())review.Apply();
            Check(!AutoInstall.GraphicsHeld(home,g)&&File.ReadAllText(user)==before&&
                File.ReadAllBytes(backup).SequenceEqual(original),"reviewed resume removes only the graphics pause");
            File.WriteAllText(pauseFile,"user hold");
            Reject(()=>{using(resume()){}},"unknown pause during consent");
            Check(File.ReadAllText(pauseFile)=="user hold","unrecognized graphics pause retained");
            File.Delete(pauseFile);
            Console.WriteLine("PASS Graphics pause review checks replacement, setting, executable, installation, manual choice and unknown hold");
        }
        using(var plan=open()){
            AutoInstall.Hold(home,g,true);
            Reject(()=>plan.Apply(),"manual game choice changed");
            Check(AutoInstall.Held(home,g)&&!AutoInstall.GraphicsHeld(home,g),"manual choice survives");
            Reject(()=>{using(new GameFrameSettings.UndoReview(g,home,false,true)){}},"manual choice since the Sessions card was drawn");
            AutoInstall.Hold(home,g,false);
        }
        using(var plan=open()){
            var when=File.GetLastWriteTimeUtc(g.Exe);
            byte[] old=File.ReadAllBytes(g.Exe),changed=(byte[])old.Clone();
            changed[changed.Length-1]^=1;
            try{
                File.WriteAllBytes(g.Exe,changed);File.SetLastWriteTimeUtc(g.Exe,when);
                Reject(()=>plan.Apply(),"renderer rewrite after preview");
            }finally{File.WriteAllBytes(g.Exe,old);File.SetLastWriteTimeUtc(g.Exe,when);}
        }
        Check(File.ReadAllText(user)==before&&!AutoInstall.GraphicsHeld(home,g),"all stale decisions stop before pause");
        using(var session=new GameFrameSettings.UndoReview(g,home,false,true))
            Check(session.Description.Contains(user),"eligible Sessions review shares the same setting preview");
        Console.WriteLine("PASS undo review exact override, cancel, sibling edit, backup replacement, build, choice, pause and renderer drift");
    }
    static void RestoreValueChecks(string home){
        string file=Path.Combine(home,"graphics.ini"),id="177777";
        File.WriteAllText(file,"[Renderer]\nbEnableDLSSFrameGeneration=False\nVolume=5\n");
        var setting=GraphicsSwitch.Find(new[]{file});
        Check(GraphicsSwitch.Write(setting,id,false,delegate{}),"explicit switch setup");
        var on=GraphicsSwitch.Find(new[]{file});
        string proof;
        var detail=GraphicsSwitch.RestoreDetail(on,id,out proof);
        Check(detail.Contains("True → False")&&!detail.Contains("Volume")&&proof.Length==64,"exact original token");
        Check(GraphicsSwitch.Write(on,id,true,delegate{})&&File.ReadAllText(file).Contains("Volume=5"),"restored switch leaves sibling");
        string json=Path.Combine(home,"fixture-renderer.json");
        string input="{\n 'objectType': 'rend::UserRendererSettings',\n 'objectVersion': 58,\n 'm_eSSAAMethod': 2,\n 'm_eFSRFGMode': 0,\n 'm_eDLSSFGMode': 0,\n 'm_fDLSSFGTargetFrameRate': 120.0\n}".Replace('\'','"');
        File.WriteAllText(json,input);
        Check(GameFrameSettings.Write(json,240,false,delegate{}),"paired setting fixture");
        string prior=json+".FrameDeck-DLSS-240.bak";
        string held=File.ReadAllText(json);
        Reject(()=>GameFrameSettings.Write(json,240,true,()=>File.WriteAllText(prior,input.Replace("120.0","144.0"))),"late backup change");
        Check(File.ReadAllText(json)==held&&File.ReadAllText(prior).Contains("144.0"),"paired setting and newer backup preserved");
        Console.WriteLine("PASS undo preview existing token and paired-setting backup changes during restore");
    }
    static void UndoPreference(string scratch){
        string home=Directory.CreateDirectory(Path.Combine(scratch,"Undo")).FullName;
        string root=Directory.CreateDirectory(Path.Combine(home,@"steamapps\common\Game")).FullName;
        string manifest=Path.Combine(home,@"steamapps\appmanifest_987654321.acf");
        Manifest(manifest,"99");
        File.WriteAllText(manifest,File.ReadAllText(manifest).Replace("Future","Game"));
        var install=SteamInstall.Read(manifest);
        string exe=Path.Combine(root,"SyntheticRendererFixture.exe");
        File.Copy(Assembly.GetExecutingAssembly().Location,exe);
        foreach(var name in new[]{"nvngx_dlssg.dll","sl.dlss_g.dll"})File.Copy(exe,Path.Combine(root,name));
        var g=new Game{Name="Game",Root=root,Install=install,AppId=install.Id,SteamBase=home,Info=new SteamInfo{Id=install.Id,OfflineEvidence=true,Type="game"}};
        g.Info.Tags.Add(2);g.Info.LaunchFiles.Add(Path.GetFileName(exe));
        string dir=Directory.CreateDirectory(Path.Combine(root,@"Saved\Config\Windows")).FullName;
        string user=Path.Combine(dir,"GameUserSettings.ini");
        string defaults=Path.Combine(Directory.CreateDirectory(Path.Combine(root,"Config")).FullName,"DefaultGameUserSettings.ini");
        string section="[/Script/Test.TestGameUserSettings]\n";
        File.WriteAllText(defaults,section+"bEnableDLSSFG=False\n");
        string previous=RuntimeSet.Home;
        var gpu=Hardware.Current;
        try{
            RuntimeSet.Home=home;
            Hardware.Current=Hardware.Classify("NVIDIA GeForce RTX 5060");
            AutoInstall.External(home);
            GameFrameSettings.SetAutomatic(home,true);
            g.Inspect(true);
            // Synthetic inventory only. No trust bypass or vendor DLL execution.
            g.LayoutMatched=true;g.Exe=exe;g.Dir=g.Plugin=root;
            var watch=new InstallWatch{Drives=new[]{Path.GetPathRoot(home)}};
            Check(GameFrameSettings.Known(g)&&!watch.Revisit(home,g),"waiting for first use");
            var settings=new WatchGuide.Snapshot{Full=true,Watching=true,Included=true,Automatic=true,Display=true};
            Func<WatchGuide> guide=delegate{
                GameFrameSettings.ReadSetting(g);
                return settings.Describe(g,Hardware.Current,null,DateTime.UtcNow);
            };
            Check(guide().Title=="Waiting for graphics settings","missing file guide");
            var builds=new List<SteamInstall>{install};
            var games=new List<Game>{g};
            watch.Done.Add(install.Key);
            watch.Changes(builds,games,home);
            File.WriteAllText(user,section+"bEnableDLSSFG=True\n");
            Check(!watch.Changes(builds,games,home).Any()&&watch.Notice(install.Key)==WatchNotice.SettingsChanged&&
                g.FGState==FgSetting.WaitingFile,"watch observes without mutating the visible profile");
            PostPlayTests.Native(g,user,home,watch);
            RebirthTests.Follow(g,user);
            JsonPreferenceTests.Native(g,home);
            XmlPreferenceTests.Native(g,home);
            IniPreferenceTests.Native(g,home,user,defaults,section);
            SettingsSweepTests.Native(g,home,user,defaults,section);
            using(var blocked=File.Open(user,FileMode.Open,FileAccess.Read,FileShare.None)){
                Check(!watch.Changes(builds,games,home).Any()&&watch.Notice(install.Key)==WatchNotice.Unreadable,"locked settings have an explanation");
            }
            File.WriteAllText(user,section+"Music=12\n");
            Check(watch.Changes(builds,games,home).Single()==install&&watch.Notice(install.Key)==WatchNotice.Queued,"eligible after unlock");
            Check(watch.Revisit(home,g),"revisit missing control after first exit");
            Check(guide().Title=="DLSS FG available","recognized schema guide");
            settings.Automatic=false;
            Check(guide().Setting==WatchGuide.Graphics,"settings opt-in link");
            settings.Automatic=true;
            var request=GraphicsSwitch.Find(g);
            Check(request.Insert&&GraphicsSwitch.Write(request,g.AppId,false,delegate{}),"inferred switch fixture");
            File.AppendAllText(user,"Contrast=3\n");
            Check(GameFrameSettings.ReadSetting(g).Contains("on")&&g.CanUndoFG&&!watch.Revisit(home,g),"native undo offered");
            Check(guide().Title=="DLSS FG requested","saved does not imply gameplay");
            Check(settings.Describe(g,Hardware.Current,null,DateTime.UtcNow,false,false,true).Title=="Waiting for settings","stale saved state hidden");
            Reject(()=>GameFrameSettings.RequireExternalClear(g),"native DLSS FG plus LSFG");
            string file=Path.Combine(home,"profile.xml");
            var rule=new XElement("Profile",new XElement("Title","FrameDeck "+g.AppId+" - "+g.Name),
                new XElement("Path",exe),new XElement("FrameGeneration","LSFG4"),new XElement("LSFG3Mode1","ADAPTIVE"),
                new XElement("LSFG3Target","240"),new XElement("AutoScale",true));
            new XDocument(new XElement("Settings",new XElement("GameProfiles",new XElement("Profile",new XElement("AutoScale",false)),rule))).Save(file);
            var ls=new Lossless(file);
            var link=ls.InspectLink(g);
            Check(!link.Ready&&link.Issue.Contains("Undo DLSS FG"),"warn for an existing LSFG profile. "+link.Issue);
            var historySample=PerformanceJournalTests.Fixture(PlayShelf.Key(g),0,0,200);
            historySample.Build=g.Install.Key;
            var reviews=new PerformanceJournal();
            Check(reviews.Add(historySample,historySample.Point.At),"sample for review");
            var savedLink=g.Scaling;var savedChoice=g.SavedChoice;
            try{
                g.Scaling=link;
                var run=reviews.Runs.Single();
                var restore=Deck.SessionReview.For(run,g);
                Check(restore.Label=="Review undo"&&restore.Tab!=1&&restore.Undo,"current conflicting profile can lead to restore review");
                g.ProfileDeferred=true;
                Check(!Deck.SessionReview.For(run,g).Undo,"deferred profile blocks quick undo");
                g.ProfileDeferred=false;
                var held=g.FGEditsPaused;g.FGEditsPaused=true;
                Check(!Deck.SessionReview.For(run,g).Undo,"paused setting blocks quick undo");
                g.FGEditsPaused=held;
                g.SavedChoice=ScalingChoice.Paused;
                Check(Deck.SessionReview.For(run,g).Label!="Review undo","manual choice suppresses restore suggestion");
                g.SavedChoice=savedChoice;
                Check(Deck.SessionReview.For(PerformanceRun.Parse(run.Row()),g).Label!="Review undo","old history cannot suggest restore");
            }finally{g.Scaling=savedLink;g.SavedChoice=savedChoice;}
            Check(GameFrameSettings.ReadSetting(g).Contains("on")&&g.CanUndoFG,"review leaves the saved switch intact");
            Console.WriteLine("PASS Session restore review requires a matching build and an undoable current conflict");
            g.AutoScaleScope=true;
            Check(!ls.MatchesHint(g,new ScalingLink{File=exe,Target=240,ExternalOnly=true}),"foreground hint cannot override saved FG");
            g.AutoScaleScope=false;
            Reject(()=>ls.Edit(g,exe,240,false,true),"LSFG write while DLSS FG is on");
            ls.Edit(g,exe,0,true);
            Check(ls.OwnedPath(g)==null&&!ls.Saved,"removing a conflicting profile is still possible");
            Hardware.Current=Hardware.Classify("AMD Radeon RX 7900 XT");
            UndoReviewChecks(g,home,user);
            Check(GameFrameSettings.Undo(g,home).Contains("restored")&&File.ReadAllText(user)==section+"Music=12\nContrast=3\n","restore after GPU change");
            GameFrameSettings.RequireExternalClear(g);
            Hardware.Current=Hardware.Classify("NVIDIA GeForce RTX 5060");
            Check(AutoInstall.GraphicsHeld(home,g)&&!AutoInstall.Held(home,g)&&!watch.Revisit(home,g)&&
                GameFrameSettings.Configure(g).Contains("paused"),"per-game pause independent of generator");
            AutoInstall.HoldGraphics(home,g,false);
            Check(watch.Revisit(home,g),"explicit resume");
            foreach(var other in new[]{Hardware.Classify("Intel Arc A770"),Hardware.Classify("AMD Radeon RX 7900 XT"),
                Hardware.Classify("Intel UHD","NVIDIA GeForce RTX 5060"),Hardware.Classify()}){
                Hardware.Current=other;
                Check(!watch.Revisit(home,g),"no native write on unsupported or hybrid GPUs");
            }
            AutoInstall.Hold(home,g,true);
            AutoInstall.HoldGraphics(home,g,true);
            AutoInstall.HoldGraphics(home,g,false);
            Check(AutoInstall.Held(home,g),"resume leaves unrelated generator pause intact");
            AutoInstall.Hold(home,g,false);
            Hardware.Current=Hardware.Classify("NVIDIA GeForce RTX 3080");
            File.WriteAllLines(Path.Combine(home,"auto.txt"),new[]{Router.Consent,Path.Combine(home,"Encore.zip")});
            File.WriteAllText(Path.Combine(root,"rtx-encore.jsonc"),"{}");
            g.Inspect(true);g.LayoutMatched=true;g.Exe=exe;g.Dir=g.Plugin=root;g.HasEncore=true;
            Check(watch.Revisit(home,g),"legacy watcher recognizes missing control");
            settings.External=true;settings.Automatic=false;
            Check(guide().Setting==WatchGuide.Auto,"legacy external-only preference has a visible settings link");
            settings.External=false;settings.Automatic=true;
            var add=GraphicsSwitch.Find(g);
            Check(add.Insert&&GraphicsSwitch.Write(add,g.AppId,false,delegate{}),"prepare owned Encore edit");
            string key=GameFrameSettings.CurrentBinding(g);
            DateTime saved=DateTime.UtcNow.AddMinutes(-2);
            Check(key!=null&&GenerationRequest.Record(g,key,saved)&&GenerationRequest.When(g,key)==saved,"owned request timestamp");
            string marker=Path.Combine(home,"fg-request-"+g.AppId+".txt");
            Check(!File.ReadAllText(marker).Contains(home)&&!File.ReadAllText(marker).Contains(add.Key),"no private file paths or setting text");
            File.AppendAllText(user,"Brightness=3\n");
            Check(GameFrameSettings.CurrentBinding(g)==key,"unrelated edits preserved");
            g.Install.Build="100";
            Check(GenerationRequest.When(g,GameFrameSettings.CurrentBinding(g))==null,"changed build invalidates request");
            g.Install.Build="99";
            Check(GenerationRequest.Record(g,key,saved.AddSeconds(20))&&GenerationRequest.When(g,key)==saved.AddSeconds(20),"new request replaces boundary");
            SessionHistoryTests.AfterRequest(g,key);
            File.WriteAllText(marker,"partial");
            Check(!GenerationRequest.Record(g,key,saved)&&GenerationRequest.When(g,key)==null&&File.ReadAllText(marker)=="partial","malformed request preserved");
            Check(GraphicsSwitch.Write(GraphicsSwitch.Find(g),g.AppId,true,delegate{})&&GameFrameSettings.CurrentBinding(g)==null,"rollback invalidates binding");
            Console.WriteLine("PASS owned FG request marker, privacy, unrelated edits, changed builds, replacement, corruption and restore");
            File.WriteAllText(user,section+"bEnableDLSSFG=True\n");
            Reject(()=>GameFrameSettings.Undo(g,home),"unowned switch");
            Reject(()=>GameFrameSettings.RequireExternalClear(g),"unowned active generation");
            File.WriteAllText(user,section+"DLSS=Off\n");
            GameFrameSettings.RequireExternalClear(g);
            Reject(()=>GameFrameSettings.RequireExternalClear(g,0),"exhausted graphics check must hold");
            File.AppendAllText(user,"bUseFSR3FrameGeneration=True\nDLSS=Off\n");
            Reject(()=>GameFrameSettings.RequireExternalClear(g),"competing generator after disabled upscaling");
            g.Info.Protected=true;
            Check(!watch.Revisit(home,g)&&!GameFrameSettings.Known(g),"protected game untouched");
            RestoreValueChecks(home);
            Console.WriteLine("PASS LSFG 4 saved profile conflict, removable rule and Intel, Radeon, hybrid and unknown GPU exclusions");
        }finally{RuntimeSet.Home=previous;Hardware.Current=gpu;}
        Console.WriteLine("PASS native and Encore watch, missing setting, selective undo after GPU change, pause, resume and LSFG conflict");
    }
    static void Generation(string home){
        var folder=Directory.CreateDirectory(Path.Combine(home,"GraphicsFixture")).FullName;
        string ini=Path.Combine(folder,"GameUserSettings.ini"),json=Path.Combine(folder,"graphics.json");
        Func<GraphicsSwitch.MatchFile> find=()=>GraphicsSwitch.Find(GraphicsSwitch.Files(new[]{folder}));
        Check(find().Path==null,"wait for first run");
        string baseText="[Graphics]\r\nbEnableDLSSFrameGeneration = False ; original\r\nOther=7\r\nbUseFSR3FrameGeneration=False\r\n";
        File.WriteAllText(ini,baseText,new UTF8Encoding(true));
        Check(GraphicsSwitch.Pending(find(),"101"),"recognize late file");
        Reject(()=>GraphicsSwitch.Write(find(),"101",false,()=>File.AppendAllText(ini,"User=3\r\n")),"concurrent edit");
        Check(GraphicsSwitch.Write(find(),"101",false,delegate{})&&find().Enabled&&
            File.ReadAllText(ini)==baseText.Replace(" = False"," = True")+"User=3\r\n"&&File.ReadAllBytes(ini).Take(3).SequenceEqual(Encoding.UTF8.GetPreamble()),"selective INI switch with BOM");
        File.WriteAllText(ini,File.ReadAllText(ini).Replace("Other=7","Other=8"));
        Check(GraphicsSwitch.Write(find(),"101",true,delegate{})&&File.ReadAllText(ini).Contains("Other=8")&&!find().Enabled,"restore only FG");
        File.WriteAllText(json,"{\"graphics\":{\"DLSS_Frame_Generation\":false},\"volume\":1}");
        Reject(()=>find(),"ambiguous files");
        File.Delete(ini);
        Check(GraphicsSwitch.Write(find(),"101",false,delegate{})&&find().Enabled&&File.ReadAllText(json).Contains("\"volume\":1"),"JSON switch");
        File.WriteAllText(json,File.ReadAllText(json).Replace("true","false"));
        Check(!GraphicsSwitch.Pending(find(),"101"),"keep later manual change");
        Check(GraphicsSwitch.Parse(ini,"r.Streamline.DLSSG.Enable=0").On=="1","explicit console variable");
        Check(GraphicsSwitch.Parse(ini,"bEnableDLSSFrameGeneration=False\nbEnableFSR3FrameGeneration=True").Problem!="","competing generator");
        Check(GraphicsSwitch.Parse(ini,"bEnableDLSSFrameGeneration=False\nbEnableDLSS=false").Problem!="","manual upscaler choice");
        Check(GraphicsSwitch.Parse(ini,"DLSSQuality=3\nFrameGeneration=Off\n; DLSSFG=false")==null,"no ambiguous switch");
        Reject(()=>GraphicsSwitch.Parse(ini,"DLSSFG=2"),"unknown numeric mode");
        Reject(()=>GraphicsSwitch.Parse(json,"{\"DLSSFG\":false,\"DLSSFG\":true}"),"duplicate switch");
        Check(GraphicsSwitch.Parse("video.xml","<Video><DLSSFrameGeneration value=\"false\" /></Video>").On=="true","XML attribute");
        Check(GraphicsSwitch.Parse("video.xml","<Video><DLSSFG>Off</DLSSFG></Video>").On=="On","XML text");
        Reject(()=>GraphicsSwitch.Parse("video.xml","<!DOCTYPE x><x><DLSSFG>Off</DLSSFG></x>"),"XML DTD");
        File.WriteAllText(ini,"bEnableFSR3FrameGeneration=True");
        Check(find().Problem!="","cross-file generator conflict");
        var gpu=Hardware.Current;
        string native=Directory.CreateDirectory(Path.Combine(home,"Native")).FullName;
        try{
            Hardware.Current=Hardware.Classify("NVIDIA GeForce RTX 5060");
            AutoInstall.External(native);
            Check(!GameFrameSettings.Automatic(native),"external only has no preference access");
            GameFrameSettings.SetAutomatic(native,true);
            Check(GameFrameSettings.Automatic(native)&&AutoInstall.ExternalOnly(native),"native graphics only");
            GameFrameSettings.SetAutomatic(native,false);
            Check(!GameFrameSettings.Automatic(native),"native consent revoked");
        }finally{Hardware.Current=gpu;}
        Console.WriteLine("PASS graphics file discovery, late INI, JSON, rollback, concurrent writes and conflicts");
        string sample="[GPU-PERF] fg_on=1 fg_actual_multiplier=2 fg_requested_multiplier=4";
        Check(Game.Evidence(sample)==2&&Game.Evidence(sample.Replace("fg_on=1","fg_on=0"))==0&&
            Game.Evidence(sample.Replace("fg_actual_multiplier","fg_applied_multiplier"))==0,"actual generation evidence");
        string path=Path.Combine(home,"renderer.ini");
        string input="{\r\n\"objectType\": \"rend::UserRendererSettings\",\r\n\"objectVersion\": 58,\r\n"+
            "\"m_eSSAAMethod\": 2,\r\n\"m_eFSRFGMode\": 0,\r\n\"m_eDLSSFGMode\": 0,\r\n"+
            "\"m_fDLSSFGTargetFrameRate\": 360.0,\r\n\"other\": 77\r\n}";
        string expected=input.Replace("DLSSFGMode\": 0","DLSSFGMode\": 1").Replace("360.0","240.0");
        Check(GameFrameSettings.Edit(input,240)==expected,"preserve unrelated settings");
        Reject(()=>GameFrameSettings.Edit(input.Replace("FSRFGMode\": 0","FSRFGMode\": 1"),240),"stacking FG");
        Reject(()=>GameFrameSettings.Edit(input.Replace("58","59"),240),"unknown renderer version");
        Reject(()=>GameFrameSettings.Edit(input.Replace("other","m_eDLSSFGMode"),240),"duplicate graphics key");
        File.WriteAllText(path,input,Encoding.UTF8);
        Reject(()=>GameFrameSettings.Write(path,240,false,()=>File.AppendAllText(path," ")),"concurrent settings save");
        File.WriteAllText(path,input,Encoding.UTF8);
        Check(GameFrameSettings.Write(path,240,false,delegate{})&&File.ReadAllText(path)==expected&&
            File.ReadAllText(path+".FrameDeck-DLSS-240.bak")==input,"graphics write and backup");
        Check(!GameFrameSettings.Write(path,240,false,delegate{}),"no second edit");
        File.WriteAllText(path,expected.Replace("77","78"));
        Check(GameFrameSettings.Write(path,240,true,delegate{})&&File.ReadAllText(path)==input.Replace("77","78"),"selective rollback");
        string previous=GameFrameSettings.ControlFile;
        try{
            var control=new Game{AppId="3669870",Root=home,Dir=home,Plugin=home,Exe=Path.Combine(home,"CONTROLResonant.exe"),
                Install=new SteamInstall{Id="3669870",Build="27132321"},Info=new SteamInfo{Id="3669870",Type="game",OfflineEvidence=true}};
            control.Info.Tags.Add(2);
            GameFrameSettings.ControlFile=Path.Combine(home,"FirstRun","renderer.ini");
            Check(GameFrameSettings.Known(control)&&GameFrameSettings.Restore(control,true)=="","CONTROL before first play");
            GameFrameSettings.ControlFile=path;
            File.WriteAllText(path,input.Replace("FSRFGMode\": 0","FSRFGMode\": 1"));
            Reject(()=>GameFrameSettings.Restore(control,true),"FSR already on before removal");
            Reject(()=>GameFrameSettings.Observe(control,home),"CONTROL competing generator is not ready");
            File.WriteAllText(path,expected.Replace("58","59"));
            Reject(()=>GameFrameSettings.Observe(control,home),"CONTROL outdated schema is not saved");
            File.WriteAllText(path,expected.Replace("m_fDLSSFGTargetFrameRate","missing"));
            Reject(()=>GameFrameSettings.Observe(control,home),"CONTROL saved target missing");
            File.WriteAllText(path,input.Replace("SSAAMethod\": 2","SSAAMethod\": 1"));
            Reject(()=>GameFrameSettings.Observe(control,home),"CONTROL different upscaler");
            File.WriteAllText(path,expected);
            Check(GameFrameSettings.Observe(control,home)==FgSetting.Saved,"CONTROL observed switch on");
            Reject(()=>GameFrameSettings.RequireExternalClear(control),"CONTROL native FG");
            File.WriteAllText(path,input);
            Check(GameFrameSettings.Observe(control,home)==FgSetting.Ready,"CONTROL observed switch off");
            GameFrameSettings.RequireExternalClear(control);
            SettingsSweepTests.Control(control,input,expected);
            Console.WriteLine("PASS CONTROL watch validates the graphics schema, target, upscaler and competing generator");
        }finally{GameFrameSettings.ControlFile=previous;}
        Console.WriteLine("PASS DLSS settings, rollback, stale writes and actual frame generation evidence");
    }
    internal static void Run(){
        string old=RuntimeSet.Home;
        string home=Path.Combine(Path.GetTempPath(),"FrameDeck-"+Guid.NewGuid().ToString("N"));
        string apps=Path.Combine(home,"steamapps"),common=Path.Combine(apps,"common"),root=Path.Combine(common,"Future");
        string manifest=Path.Combine(apps,"appmanifest_987654321.acf");
        Directory.CreateDirectory(root);
        try{
            RuntimeSet.Home=home;
            IndexedMetadata(home);
            SetupQueue(home);
            AssetReuse(home);
            FolderInventory(home); PreviewOverlap();
            CachedBatch(home);
            Rebirth(home);
            DisplayDefault(home);
            JsonPreferenceTests.Run(home);
            XmlPreferenceTests.Run(home);
            IniPreferenceTests.Run(home);
            StructuredFallbackTests.Run(home);
            Missing(home);
            Interrupted(home);
            UndoPreference(home);
            Components(root);
            Generation(home);
            InstallWatch.CheckLedgerFixture(home);
            string drive=Path.GetPathRoot(home);
            var watch=new InstallWatch{Drives=new[]{drive}};
            var index=Path.Combine(apps,"libraryfolders.vdf");
            Reject(()=>watch.Snapshot(common),"missing Steam index");
            File.WriteAllText(index,"\"libraryfolders\"\n{\n\"path\" \""+home.Replace(@"\",@"\\")+"\"\n}\n");
            Manifest(manifest,"17","6");Check(watch.Snapshot(common).Count==0,"updating");
            Manifest(manifest,"17");var game=watch.Snapshot(common).Single();
            watch.Done.Add(game.Key);watch.Save(home);
            watch=InstallWatch.Load(home);
            Check(watch.Changes(watch.Snapshot(common)).Count==0&&watch.Changes(watch.Snapshot(common)).Count==0,"baseline persisted");
            Check(!watch.AwaitingConfirmation,"settled baseline stays quiet");
            Manifest(manifest,"18");var next=watch.Snapshot(common);
            Check(watch.Changes(next).Count==0&&watch.Changes(next.Concat(next).ToList()).Count==0,"first observation and duplicates");
            Check(!watch.AwaitingConfirmation,"duplicate titles never accelerate setup");
            var pendingWatch=new InstallWatch();
            DateTime seen=DateTime.UtcNow;
            Check(pendingWatch.Changes(next).Count==0&&pendingWatch.AwaitingConfirmation&&
                pendingWatch.ConfirmationDue(seen,seen.AddSeconds(30),false)==seen.AddSeconds(4)&&
                pendingWatch.ConfirmationDue(seen,seen.AddSeconds(30),true)==seen.AddSeconds(30)&&
                pendingWatch.ConfirmationDue(seen,seen,false)==seen,"expedite only the second idle observation");
            Check(pendingWatch.Changes(next).Count==1&&!pendingWatch.AwaitingConfirmation,"confirmation doesn't loop");
            Console.WriteLine("PASS quicker automatic setup confirmation, busy deferral and duplicate suppression");
            Check(watch.Changes(next).Count==0&&watch.Changes(next).Single().Key!=game.Key,"two stable observations");
            var entry=next.Single();
            var g=new Game{AppId=entry.Id,Name=entry.Name,Root=root,Install=entry,SteamBase=home,Library=common};
            Reject(()=>game.RequireCurrent(g),"stale manifest");
            string exe=Path.Combine(root,"Future.exe");File.Copy(Assembly.GetExecutingAssembly().Location,exe);
            Cache(home,"Future.exe");
            g.Info=SteamInfo.Load(home,new HashSet<string>{entry.Id})[entry.Id];
            Check(g.Info.Eligible&&g.LaunchTarget()==exe,"new x64 title");InstallWatch.RequireEvidence(g);
            var early=new ScanRun.StartTitle(g);
            // The flat inventory fixture above has no library record. The
            // early check must reject it just like the final launch check.
            Reject(()=>Deck.InspectStart(early,common,home,watch.Drives,watch),"unscoped Steam path cannot authorize Quick Play");
            GamePlayTests.LibraryIndex(home);
            var checkedGame=Deck.InspectStart(early,common,home,watch.Drives,watch);
            Check(checkedGame!=g&&checkedGame.Install.Key==entry.Key&&GamePlay.Verify(checkedGame)=="steam://rungameid/987654321","verified startup route");
            Reject(()=>early.Resolve(new[]{entry,entry}),"duplicate startup installation");
            Reject(()=>early.Resolve(new[]{game}),"stale startup build");
            Reject(()=>Deck.InspectStart(early,common,home,new string[0],watch),"changed startup drives");
            Manifest(manifest,"19");
            Reject(()=>Deck.InspectStart(early,common,home,watch.Drives,watch),"startup changed during inspection");
            Manifest(manifest,"18");
            Console.WriteLine("PASS startup Steam preflight without dispatch, duplicate, changed build and revoked scope");
            g.Info.LaunchFiles.Add(@"profile\Game_x64_prof.exe");
            g.Info.LaunchFiles.Add(@"development\Game_x64_dev.exe");
            Check(g.LaunchTarget()==exe,"absent development builds do not hide the retail game");
            Directory.CreateDirectory(Path.Combine(root,"profile"));
            File.Copy(exe,Path.Combine(root,g.Info.LaunchFiles[1]));
            Check(g.LaunchTarget()==null,"installed alternate executable is ambiguous");
            g.Info.LaunchFiles.Clear();g.Info.LaunchFiles.Add("Future.exe");
            g.Info.LaunchFiles.Add("Other.exe");Check(g.LaunchTarget()==null,"ambiguous");
            Reject(()=>InstallWatch.RequireEvidence(g),"changed Steam metadata");
            g.Info.LaunchFiles.Clear();g.Info.LaunchFiles.Add(@"..\Future.exe");Check(g.LaunchTarget()==null,"escape");
            g.Info.LaunchFiles[0]="Future.exe";
            g.Info.Tags.Add(1);Check(!g.Info.Eligible,"mixed");g.Info.Tags.Remove(1);
            g.Info.OfflineEvidence=false;Check(!g.Info.Eligible,"offline evidence");g.Info.OfflineEvidence=true;
            var rotation=new InstallWatch();
            rotation.Retry(game.Key);
            Check(rotation.Next(new[]{game,entry})==entry,"retry must not starve other installs");
            for(int i=0;i<4;i++)rotation.Retry(game.Key);
            Check(rotation.HasDeferred,"retry backoff");
            var folder=Directory.CreateDirectory(Path.Combine(home,"DesktopFixture")).FullName;
            string app=Path.Combine(folder,"Future.exe");
            File.Copy(exe,app);
            var desktop=Game.DesktopApp(app,new[]{drive});
            Reject(()=>Game.DesktopApp(app,new string[0]),"desktop drive exclusion");
            Reject(()=>Game.DesktopApp(exe,new[]{drive}),"Steam game as desktop app");
            var xml=Path.Combine(home,"settings.xml");
            File.WriteAllText(xml,"<Settings><GameProfiles><Profile><Title>Default</Title><FrameGeneration>Off</FrameGeneration><LSFG3Mode1>FIXED</LSFG3Mode1><LSFG3Target>60</LSFG3Target><AutoScale>false</AutoScale><ScalingType>Off</ScalingType></Profile></GameProfiles></Settings>");
            var ls=new Lossless(xml);
            ls.Edit(desktop,app,240,false);
            var profiles=new List<Game>();ls.AddListings(profiles);
            Check(profiles.Single().Desktop&&ls.OwnedTarget(desktop)==240,"desktop LSFG profile");
            ls.Edit(desktop,app,0,true);
            Check(ls.OwnedTarget(desktop)==null,"remove desktop LSFG");
            string upscaler=Path.Combine(root,"nvngx_dlss.dll"),slSR=Path.Combine(root,"sl.dlss.dll");
            File.Copy(exe,upscaler);File.Copy(exe,slSR);g.Inspect(true);
            Check(g.FoundSR&&!g.FoundFG&&!g.FGPair&&g.FGDescription.Contains("Streamline")&&!RuntimeSet.UpgradeCandidate(g),"Streamline SR alone cannot be upgraded to FG");
            File.Delete(slSR);g.Inspect(true);
            Check(!g.FGDescription.Contains("Streamline"),"no stale Streamline evidence");
            File.Delete(upscaler);
            string fg=Path.Combine(root,"nvngx_dlssg.dll");
            File.Copy(exe,fg);File.Copy(exe,Path.Combine(root,"sl.dlss_g.dll"));
            g.Inspect(true);Check(!g.Ready&&!g.EncoreReady&&!NvidiaFile.Trusted(fg)&&g.Exe==exe,"reject unsigned or wrong architecture");
            Reject(()=>g.Guard(false),"generic SM86");
            File.WriteAllText(Path.Combine(root,"EasyAntiCheat.exe"),"");g.Inspect(true);
            Check(g.Blocked&&Router.Choose(home,g,null)==Route.Skip,"protection");
            g.Blocked=false;g.HasEncore=true;
            try{GamePlay.VerifyModified(g);throw new Exception("Missed a new protection marker at launch");}
            catch(IOException ex){Check(ex.Message.StartsWith("Protection detected"),"fresh protection check");}
            Check(!g.Blocked&&g.HasEncore,"launch check leaves inventory untouched");
            File.Delete(Path.Combine(root,"EasyAntiCheat.exe"));g.Inspect(true);
            g.EncoreReady=true;
            Check(g.FGPair&&g.FGDescription.Contains("Streamline"),"independent plugin inventory");
            var inventory=new List<Game>{g};
            watch.Done.Add(entry.Key);
            string auto=Path.Combine(home,"auto.txt");
            File.WriteAllLines(auto,new[]{Router.Consent,Path.Combine(home,"Encore.zip")});
            Check(watch.Changes(next,inventory,home).Count==1,"missed FG revisited");
            watch.Completed(entry.Key);
            Check(watch.Changes(next,inventory,home).Count==0,"completed build does not loop");
            AutoInstall.Hold(home,g,true);
            watch.RequestReview(entry.Key);
            Check(watch.Changes(next,inventory,home).Count==0&&watch.Done.Contains(entry.Key),"review respects hold and inventory");
            AutoInstall.Hold(home,g,false);
            Check(watch.Changes(next,inventory,home).Count==1,"resume reconsiders the same eligible build");
            var permission=AutoInstall.Load(home);
            g.Watched=true;Router.EnsureConsent(home,g,permission,true);
            AutoInstall.Hold(home,g,true);
            Reject(()=>Router.EnsureConsent(home,g,permission,true),"late hold during SDK preparation");
            AutoInstall.Hold(home,g,false);g.Watched=false;
            Check(!RuntimeSet.UpgradeCandidate(g),"no unknown runtime surgery");
            AutoInstall.Hold(home,g,true);
            Check(watch.Changes(next,inventory,home).Count==0,"hold prevents revisit");
            AutoInstall.Hold(home,g,false);
            AutoInstall.External(home);
            Check(watch.Changes(next,inventory,home).Count==0,"external-only install never promotes");
            Reject(()=>Router.EnsureConsent(home,g,permission,false),"revoked upgrade consent");
            File.Delete(auto);
            Check(Router.Choose(home,g,null)==Route.Skip,"bulk rescan cannot promote baseline");
            g.Watched=true;Check(Router.Choose(home,g,null)==Route.Encore,"verified queue route");
            AutoInstall.Hold(home,g,true);Check(Router.Choose(home,g,null)==Route.Keep,"manual hold");AutoInstall.Hold(home,g,false);
            g.Tuning.plan=new QualityPlan{MonitorOnly=true};Check(Router.Choose(home,g,null)==Route.Keep,"monitor only");
            g.Tuning.plan=null;
            File.WriteAllText(Path.Combine(home,"exclude.txt"),drive);
            Check(InstallWatch.Load(home)==null&&!InstallWatch.Allowed(home,g),"scope revoked");
            File.WriteAllText(Path.Combine(root,"FrameDeck-Encore.txt"),"unverified");
            g=new Game{Name="Renamed",Root=root,AppId=entry.Id};
            g.Inspect(true);Check(g.HasEncore&&g.Incomplete&&!g.Ready&&!g.EncoreReady,"orphan marker");
            Check(g.Gap==Game.ScanGap.Layout,"orphan marker distinguished from denied access");
            Manifest(manifest,"18","1028");Reject(()=>entry.RequireCurrent(g),"install resumed");
            InstallWatch.Disable(home,watch);
            Console.WriteLine("PASS Steam watch, offline identity, stable builds, signatures, orphan recovery, pauses and drive exclusions");
        }finally{
            RuntimeSet.Home=old;
            if(Path.GetDirectoryName(home).TrimEnd('\\')==Path.GetTempPath().TrimEnd('\\')&&Path.GetFileName(home).StartsWith("FrameDeck-"))Directory.Delete(home,true);
        }
    }
}
