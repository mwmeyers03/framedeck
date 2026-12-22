using System;
using System.IO;
using System.Linq;

static class LauncherIndexTests {
    static void Check(bool ok,string label){if(!ok)throw new Exception("Launcher discovery failed: "+label);}
    static string Put(string root,string relative,string text=""){
        var file=Path.Combine(root,relative);
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        File.WriteAllText(file,text);
        return file;
    }
    static string Item(string root,bool pending){
        return "{\"AppName\":\"epic-test\",\"DisplayName\":\"Epic Test\",\"AppVersionString\":\"19\","+
            "\"LaunchExecutable\":\"Bin/Test.exe\",\"InstallLocation\":\""+root.Replace('\\','/')+
            "\",\"bIsIncompleteInstall\":"+(pending?"true":"false")+"}";
    }
    static void ReusedRoutes(string home){
        string scope=Path.Combine(home,"Routes");
        string[] drives={scope};
        var roots=new[]{"One","Two","Three"}.Select(name=>Path.Combine(scope,name)).ToArray();
        foreach(string root in roots)Put(root,"Game.exe");
        foreach(string store in new[]{"Ubisoft","GOG"})foreach(bool reverse in new[]{false,true}){
            var index=new LauncherIndex.Index(drives);
            string other=store=="GOG"?"Ubisoft":"GOG";
            Action<string> add=r=>index.Registered(store,"51",r,"Game","Game.exe","7");
            add(roots[1]);
            add(roots[1]);
            var prior=index.Results().Single();
            Check(!prior.Conflict,"same route mirrors");
            var scanned=OtherStores.Map(prior);
            var saved=new Game{Install=scanned,Root=prior.Root,AppId=scanned.Id,Exe=prior.Exe,Name=prior.Name};
            foreach(string root in reverse?roots.Reverse():roots.AsEnumerable())add(root);
            var rows=index.Results();
            Check(rows.Count==3&&rows.All(r=>r.Conflict&&r.Id==null&&r.Exe==null&&r.ConflictDetail.Contains(store)&&
                r.ConflictDetail.Contains("multiple folders")&&r.ConflictDetail.Contains("F5")&&!r.ConflictDetail.Contains(scope)),
                "every duplicated route held, in either order");
            var installs=OtherStores.ResolveRoots(rows,drives);
            var watch=new InstallWatch{Other=true,Drives=drives};
            Check(installs.Count==3&&watch.Changes(installs,new System.Collections.Generic.List<Game>{saved}).Count==0&&
                watch.Notice(saved.Install.Key)==WatchNotice.StoreConflict,"retire previous selection on a second installation");
            foreach(var install in installs){
                var g=OtherStores.Inspect(null,install,null);
                var setup=SetupResult.Describe(g,Hardware.Current,null);
                var guide=new WatchGuide.Snapshot().Describe(g,Hardware.Current,null,DateTime.UtcNow);
                Check(!setup.CanPlay&&setup.Finding==SetupFinding.StoreConflict&&setup.Title=="Multiple install folders"&&
                    guide.Title==setup.Title&&guide.Detail==setup.Detail&&!watch.Includes(g)&&GamePlay.Route(g)==null,
                    "shared route held across Setup, Watch and Play");
            }
            index=new LauncherIndex.Index(drives);
            if(reverse)index.Registered(other,"52",roots[0],"Second","Game.exe","2");
            add(roots[0]);add(roots[1]);
            if(!reverse)index.Registered(other,"52",roots[0],"Second","Game.exe","2");
            index.Registered(other,"52",roots[2],"Second","Game.exe","2");
            Check(index.Results().All(r=>r.Conflict)&&index.Results().Single(r=>r.Root==roots[0]).ReusedProviders.Length==2,
                "competing registrations cannot conceal a reused route");
            index=new LauncherIndex.Index(drives);
            add(roots[0]);
            index.Registered(other,"51",roots[1],"Game","Game.exe","7");
            index.Registered(store,"52",roots[2],"Game","Game.exe","7");
            add(Path.Combine(scope,"Missing"));
            Check(index.Results().Count==3&&index.Results().All(r=>!r.Conflict),"distinct editions, providers and absent folder");
        }
        string records=Path.Combine(scope,"items");
        foreach(string root in roots)Put(root,@"Bin\Test.exe");
        Put(records,"first.item",Item(roots[0],false));
        Put(records,"second.item",Item(roots[1],false).Replace("epic-test","Epic-Test"));
        Put(records,"pending.item",Item(roots[2],true));
        var epic=new LauncherIndex.Index(drives);
        epic.Manifests(records);
        Check(epic.Results().Count==2&&epic.Results().All(x=>x.Conflict&&x.ConflictDetail.Contains("Epic")),
            "case-insensitive Epic artifact conflict with pending record excluded");
        Console.WriteLine("PASS Reused launcher IDs across folders, overlapping claims, separate stores and editions, watch and Play holds");
    }
    static void SharedRoots(string home){
        string scope=Path.Combine(home,"Conflicts"),root=Path.Combine(scope,"Example");
        string exe=Put(root,"Game.exe"),alt=Put(root,"Second.exe");
        string[] drives={scope};
        var direct=new LauncherEntry{Store="Ubisoft",Root=root,Id="51",Exe=exe,Name="Game",Build="7"};
        var install=OtherStores.Map(direct);
        var original=new Game{Install=install,Root=root,AppId=install.Id,Exe=exe,Name="Game"};
        string selected=PlayShelf.Key(original),build=install.Key;
        var manifest=Put(scope,"records\\base.item",Item(root,false));
        Put(root,@"Bin\Test.exe");
        foreach(bool reverse in new[]{false,true}){
            var index=new LauncherIndex.Index(drives);
            Action first=()=>index.Registered("Ubisoft","51",root,"Game",exe,"7");
            Action second=()=>index.Registered("GOG","52",root,"Other provider",exe,"7");
            if(reverse){second();first();}else{first();second();}
            first();
            var row=index.Results().Single();
            Check(row.Conflict&&row.Id==null&&row.Exe==null&&row.ConflictDetail.Contains("GOG and Ubisoft")&&
                row.ConflictDetail.Contains("F5")&&!row.ConflictDetail.Contains(root),"order-independent shared folder");
            var conflicted=OtherStores.Map(row);
            var game=OtherStores.Inspect(null,conflicted,null);
            var report=SetupResult.Describe(game,Hardware.Current,null);
            Check(game.Ambiguous&&game.Blocked&&game.Exe==null&&game.Scaling==null&&
                GamePlay.Route(game)==null&&LaunchPadApps.Picker(game)==null&&!PlaySession.Observable(game)&&
                report.Finding==SetupFinding.StoreConflict&&!report.CanPlay&&report.Detail==row.ConflictDetail,
                "a held game stays visible without a guessed action");
            var merged=new System.Collections.Generic.List<Game>();
            var list=new System.Collections.Generic.List<SteamInstall>{conflicted};
            var progress=new ScanRun();
            OtherStores.MergeBatch(null,merged,list,null,progress,g=>{throw new Exception("inspected conflicting folder");});
            Check(merged.Single().StoreConflict&&progress.Read().Done==1,"merge counts held entry without probing renderer");
            var browse=OtherStores.Browse(Path.Combine(scope,@"steamapps\common"),drives,new Game[0],list,new Game[0],null);
            Check(browse.Single().StoreConflict&&browse.Single().BrowseOnly,"browse conflict visible");
            var watch=new InstallWatch{Other=true,Drives=drives};
            var prior=new System.Collections.Generic.List<Game>{original};
            Check(LaunchTicket.SameSelection(original,selected,build,exe,watch),"original selected");
            for(int i=0;i<2;i++){
                Check(watch.Changes(list,prior).Count==0&&!watch.Includes(game),"conflict never queues");
                Check(watch.Notice(build)==WatchNotice.StoreConflict&&
                    !LaunchTicket.SameSelection(original,selected,build,exe,watch)&&
                    SetupResult.Describe(original,Hardware.Current,watch.Notice(build)).Finding==SetupFinding.StoreConflict,
                    "retire earlier selection while registrations conflict");
            }
            watch.RequestReview(build);
            Check(watch.Notice(build)==WatchNotice.StoreConflict&&!watch.Includes(original,true),"review cannot undo a watch conflict");
            var empty=new System.Collections.Generic.List<SteamInstall>();
            watch.Changes(empty);
            Check(watch.Notice(build)==WatchNotice.StoreConflict,"inventory-free pass cannot clear a conflict");
            watch.Changes(empty,prior);
            Check(watch.Notice(build)==WatchNotice.StoreConflict&&!watch.Includes(original),
                "an unavailable drive does not resolve a conflict");
            var clean=new System.Collections.Generic.List<SteamInstall>{install};
            Check(watch.Changes(clean,prior).Count==0&&watch.Notice(build)==null,"clean rescan requires confirmation");
            Check(watch.Changes(clean,prior).Single()==install,"fresh consistent observation restores normal queue");
            Check(watch.Includes(original)&&LaunchTicket.SameSelection(original,selected,build,exe,watch),
                "clean registration can be checked again");

            foreach(var pair in new[]{new[]{"51",exe,"7"},new[]{"52",exe,"7"},new[]{"51",alt,"7"},new[]{"51",exe,"8"}}){
                index=new LauncherIndex.Index(drives);
                Action other=()=>index.Registered("Ubisoft",pair[0],root,"Game",pair[1],pair[2]);
                if(reverse){other();first();}else{first();other();}
                bool same=pair[0]=="51"&&pair[1]==exe&&pair[2]=="7";
                Check(index.Results().Single().Conflict!=same,"same store ID, target and build checks");
            }
            index=new LauncherIndex.Index(drives);
            index.Registered("GOG","52",root,"Game","Game.exe","7");
            index.Registered("GOG","52",root,"Game",exe,"7");
            Check(!index.Results().Single().Conflict,"relative and absolute mirrors");
            index=new LauncherIndex.Index(drives);
            if(reverse){first();index.Manifests(Path.GetDirectoryName(manifest));}else{index.Manifests(Path.GetDirectoryName(manifest));first();}
            Check(index.Results().Single().Conflict,"Epic manifest and registry share root");
            var weak=new[]{new LauncherEntry{Store="Shortcut",Name="Hint",Root=root,Exe=alt},
                new LauncherEntry{Store="Local",Name="Hint",Root=root},direct};
            var preferred=OtherStores.ResolveRoots(reverse?weak.Reverse():weak.AsEnumerable(),drives).Single();
            Check(preferred.Launcher==direct&&preferred.Key==install.Key,"hints never displace registered title");
        }
        Console.WriteLine("PASS Shared launcher roots, mirrors, conflicting identities, watch hold and rescan recovery");
    }
    static ScanRun LauncherStartup(){
        var scan=new ScanRun();
        scan.AllowStart();
        scan.OpenDesktop(System.Diagnostics.Stopwatch.GetTimestamp());
        return scan;
    }
    static void MergePaths(string home){
        string root=Path.Combine(home,"Merge");
        var paths=new OtherStores.RootComparisons();
        string one=Path.Combine(root,"Game");
        var names=new[]{root,one,one.ToUpperInvariant(),one+" II",one+"\\",Path.Combine(one,"Data"),
            Path.Combine(one,"Data","..","Game.exe"),one.Replace('\\','/'),Path.Combine(root,"ゲーム")};
        foreach(string dir in names)foreach(string parent in names)
            Check(paths.Under(dir,parent)==Catalog.Under(dir,parent),"same path boundary as direct expansion");
        int held=paths.Count;
        foreach(var uncertain in new[]{"Game",@".\Game",Path.Combine(root,"LONGNA~1")}){
            Check(paths.Under(uncertain,root)==Catalog.Under(uncertain,root),"direct comparison for unstable path");
            Check(paths.Count==held,"no relative or short name retained");
        }
        var capped=new OtherStores.RootComparisons();
        for(int i=0;i<1050;i++){
            string name=Path.Combine(root,"Game"+i);
            Check(capped.Under(name,root)&&!capped.Under(root,name),"compare beyond retention cap");
        }
        Check(capped.Count<=1024,"bounded path count");
        Console.WriteLine("PASS Launcher root boundaries, case, siblings, relative and short paths, retention cap");

        // 15 existing titles plus 36 installations. Inspection walks real
        // folders on every pass. Root comparison is the only difference.
        var items=Enumerable.Range(0,36).Select(i=>{
            string folder=Path.Combine(root,"Game"+i);
            for(int j=0;j<4;j++)Put(folder,Path.Combine("Data",j.ToString(),"level.pak"));
            return OtherStores.Map(new LauncherEntry{Store=i%2==0?"GOG":"Epic",Root=folder,
                Id=(6000+i).ToString(),Name="Example "+i,Build="1"});
        }).ToList();
        var first=items[0];
        string profile=Path.Combine(home,"merge-profile.xml");
        var entry=new Game{Name=first.Name,Root=first.Root,Install=first,AppId=first.Id};
        ScalingTests.DispatchProfile(entry,Path.Combine(first.Root,"Game.exe")).Save(profile);
        var view=Lossless.Survey(profile);
        var nested=OtherStores.Map(new LauncherEntry{Store="Epic",Id="child",Name="Child",
            Root=Path.Combine(first.Root,"Data"),Build="1"});
        var input=items.Concat(new[]{nested,items[1]}).ToList();
        var culture=System.Globalization.CultureInfo.InvariantCulture;
        string[] baseline=null;
        Func<bool,double> measure=direct=>{
            var games=Enumerable.Range(0,15).Select(i=>new Game{AppId=(1000+i).ToString(),
                Name="Present "+i,Root=Path.Combine(root,"Existing"+i)}).ToList();
            games.Add(new Game{Root=items[2].Root,Deferred=true,Name="Cached"});
            var run=LauncherStartup();
            Action<Game> inspect=g=>g.Inspect(true);
            var clock=System.Diagnostics.Stopwatch.StartNew();
            if(direct)OtherStores.MergeDirect(games,input,view,run,inspect);
            else OtherStores.MergeBatch(null,games,input,view,run,inspect);
            clock.Stop();
            Check(games.Count==51&&run.Read().Done==input.Count&&
                games.Skip(15).Select(g=>g.Install.Key).SequenceEqual(items.Select(x=>x.Key))&&
                games.Skip(15).All(g=>!g.Incomplete&&g.WalkFolders==6&&g.WalkEntries==9),
                "every launcher tree inspected and ordered after replacement, nested and duplicate checks");
            var signature=games.Select(g=>String.Join("|",g.AppId,g.Name,g.Root,g.Exe,g.Features,g.External,g.Reason,
                g.Ambiguous.ToString(),g.Blocked.ToString(),g.Scaling==null?"":g.Scaling.Issue)).ToArray();
            if(baseline==null)baseline=signature;
            else Check(signature.SequenceEqual(baseline),"identical ordered identities, profile results and holds");
            run.Finish(null,new System.Collections.Generic.List<string>());
            Check(run.Details.Contains("Checking overlaps and other work")&&!run.Details.Contains(root),
                "merged time visible without revealing roots");
            return clock.Elapsed.TotalMilliseconds;
        };
        measure(true);measure(false);
        for(int i=0;i<10;i++){
            double a=measure(i%2==0),b=measure(i%2!=0);
            Console.WriteLine("MERGEPATH pair="+i+" direct_ms="+(i%2==0?a:b).ToString("F3",culture)+
                " reuse_ms="+(i%2==0?b:a).ToString("F3",culture));
        }
        Console.WriteLine("PASS Launcher merge equivalent 51 titles, 36 folder inspections, profile survey and overlap barriers");
    }
    static void StoreGroups(string home){
        string scope=Path.Combine(home,"Store groups");
        var items=Enumerable.Range(0,5).Select(i=>{
            string root=Path.Combine(scope,"Game"+i);
            for(int j=0;j<18;j++){
                string dir=Path.Combine("Data",j.ToString());
                Put(root,Path.Combine(dir,"level.pak"));
                Put(root,Path.Combine(dir,"index.bin"));
            }
            return OtherStores.Map(new LauncherEntry{Store="Epic",Id="artifact"+i,Name="Game "+i,Root=root,Build="1"});
        }).ToList();
        var sameVolume=String.Equals(Path.GetPathRoot(scope),Path.GetPathRoot(Environment.SystemDirectory),StringComparison.OrdinalIgnoreCase);
        bool eligible=sameVolume&&Environment.ProcessorCount>=4;
        Check(!new ScanRun().CanOverlapLaunchers,"background has no desktop permission");
        var hidden=new ScanRun();
        hidden.AllowStart();
        Check(!hidden.CanOverlapLaunchers,"an offer without the desktop clock is insufficient");
        var retired=LauncherStartup();
        Check(retired.CanOverlapLaunchers,"initial desktop read");
        retired.FailStart();
        Check(!retired.CanOverlapLaunchers,"failed startup cannot add work");
        var closed=LauncherStartup();
        closed.BeginAutomation();
        Check(!closed.CanOverlapLaunchers,"closed offer interval");
        var placeholders=new[]{1,3}.Select(i=>new Game{Name="Placeholder",Root=items[i].Root,Deferred=true}).ToList();
        var hold=new Game{Name="Preserve protection",Root=items[2].Root,Blocked=true,Deferred=true};
        var list=placeholders.Concat(new[]{hold}).ToList();
        var expected=items.Where(x=>x!=items[2]).Select(x=>x.Id);
        var current=LauncherStartup();
        object gate=new object();
        int running=0,peak=0;
        var seen=new System.Collections.Generic.HashSet<string>();
        var duplicate=items.Concat(new[]{items[1]}).ToList();
        OtherStores.MergeBatch(null,list,duplicate,null,current,g=>{
            lock(gate){
                Check(seen.Add(g.AppId),"duplicate route inspected twice");
                peak=Math.Max(peak,++running);
            }
            try { System.Threading.Thread.Sleep(4); }
            finally { lock(gate)running--; }
        });
        Check(peak<=(eligible?2:1)&&peak>=1&&running==0&&seen.Count==items.Count&&
            list.First()==hold&&list.Skip(1).Select(g=>g.AppId).SequenceEqual(expected)&&
            current.Read().Done==duplicate.Count,"bounded workers, retained protection, stable merge and progress");
        current.Finish(null,new System.Collections.Generic.List<string>());
        Check(!current.CanOverlapLaunchers&&current.Details.Contains("1 with a two-reader limit")==eligible&&
            !current.Details.Contains(scope),"local-only schedule and private scan details");
        var interrupted=LauncherStartup();
        var partial=placeholders.ToList();
        int calls=0;
        OtherStores.MergeBatch(null,partial,items,null,interrupted,g=>{
            if(System.Threading.Interlocked.Increment(ref calls)==1)interrupted.BeginAutomation();
        });
        Check(!interrupted.CanOverlapLaunchers&&calls==items.Count&&
            partial.Select(g=>g.AppId).SequenceEqual(items.Select(i=>i.Id)),"retire extra readers without dropping work");
        var changed=LauncherStartup();
        var lateHold=placeholders.ToList();
        OtherStores.MergeBatch(null,lateHold,items,null,changed,g=>{
            if(g.AppId==items[1].Id)placeholders[0].Incomplete=true;
        });
        Check(lateHold.Contains(placeholders[0])&&lateHold.All(g=>g.AppId!=items[1].Id),"recheck placeholder at publication");
        placeholders[0].Incomplete=false;
        var saved=placeholders.ToList();
        bool failed=false;
        try {
            OtherStores.MergeBatch(null,saved,items,null,LauncherStartup(),g=>{
                if(g.AppId==items[3].Id)throw new IOException("fixture disk fault",unchecked((int)0x8007045D));
            });
        }catch(IOException ex){failed=Game.DiskFault(ex);}
        Check(failed&&saved.SequenceEqual(placeholders),"fault leaves the previous inventory untouched");
        var parent=items[0];
        var nested=Path.Combine(parent.Root,"Data");
        var child=OtherStores.Map(new LauncherEntry{Store="Epic",Id="child",Name="Child",Root=nested,Build="1"});
        var ancestor=new Game{Name="Previously cached",Deferred=true,Root=nested};
        var old=new System.Collections.Generic.List<Game>{ancestor};
        OtherStores.MergeBatch(null,old,new[]{items[1],parent,child}.ToList(),null,LauncherStartup(),
            g=>Check(g.Root!=nested,"child bypassed parent barrier"));
        Check(old.Count==2&&old[1].AppId==parent.Id,"parent absorbs nested listing before next route");
        Console.WriteLine("PASS Local launcher groups, preserved placeholders, nested roots, duplicates, disk faults and startup retirement");
        var culture=System.Globalization.CultureInfo.InvariantCulture;
        Func<bool,double> measure=foreground=>{
            var games=placeholders.Select(g=>new Game{Name=g.Name,Root=g.Root,Deferred=true}).ToList();
            var scan=foreground?LauncherStartup():new ScanRun();
            var clock=System.Diagnostics.Stopwatch.StartNew();
            OtherStores.MergeBatch(null,games,items,null,scan,g=>g.Inspect(true));
            clock.Stop();
            Check(games.Select(g=>g.AppId).SequenceEqual(items.Select(i=>i.Id))&&
                games.All(g=>!g.Incomplete&&g.WalkFolders==20&&g.WalkEntries==55)&&
                scan.Read().Done==items.Count,"all launcher folders and entries examined");
            return clock.Elapsed.TotalMilliseconds;
        };
        measure(false);measure(true);
        Console.WriteLine("STOREGROUP eligible="+eligible+" processors="+Environment.ProcessorCount+" peak="+peak);
        for(int i=0;i<10;i++){
            var first=measure(i%2!=0);
            var second=measure(i%2==0);
            Console.WriteLine("STOREGROUP pair="+i+" prior_ms="+(i%2==0?first:second).ToString("F2",culture)+
                " desktop_policy_ms="+(i%2==0?second:first).ToString("F2",culture));
        }
        Console.WriteLine("PASS Launcher folder policy comparison, identical ordered results and full inspection counts");
    }
    static void Batch(string home){
        var items=Enumerable.Range(0,18).Select(i=>{
            var root=Path.Combine(home,"Batch",i.ToString());
            Directory.CreateDirectory(root);
            return OtherStores.Map(new LauncherEntry{Store="Epic",Id="sample"+i,Name="Sample "+i,Root=root});
        }).ToList();
        var baseGame=new Game{Name="Already here",AppId=items[1].Id,Root=items[1].Root};
        var games=new System.Collections.Generic.List<Game>{baseGame};
        var run=new ScanRun();
        run.Stage("Checking other launchers");
        var seen=new System.Collections.Generic.HashSet<string>();
        var input=items.Concat(new[]{items[5],items[0]}).ToList();
        OtherStores.MergeBatch(null,games,input,null,run,g=>{
            lock(seen)Check(seen.Add(g.AppId),"duplicate work or identity");
            if(g.AppId==items[0].Id)System.Threading.Thread.Sleep(15);
            if(g.AppId==items[4].Id)g.Incomplete=true;
        });
        Check(games[0]==baseGame&&seen.Count==items.Count-1&&!seen.Contains(baseGame.AppId)&&
            games.Skip(1).Select(g=>g.AppId).SequenceEqual(items.Where(x=>x.Id!=baseGame.AppId).Select(x=>x.Id)),
            "launcher merge preserves input order, existing records and duplicate suppression");
        var progress=run.Read();
        Check(progress.Total==input.Count&&progress.Done==input.Count,"launcher progress includes skipped rows");
        run.Finish(null,new System.Collections.Generic.List<string>(),1,1);
        games.Add(new Game{Name="Cached sample",Deferred=true});
        games.Add(new Game{Name=home,Incomplete=true});
        run.DescribePartial(games);
        Check(run.Details.Contains("Launcher folders")&&run.Details.Contains("Launcher profiles")&&
            run.Details.Contains("Sample 4")&&run.Details.Contains("Cached sample")&&!run.Details.Contains(home),
            "launcher worker breakdown and partial scan titles without paths");
        long moment=System.Diagnostics.Stopwatch.GetTimestamp();
        ScanRun.InitialArt initial=null;
        run.PlayCallback(1,moment,begin=>initial=begin(3));
        var detail=run.Details;
        run.PlayCallback(1,System.Diagnostics.Stopwatch.GetTimestamp());
        Check(run.Details==detail&&detail.Contains("App entry to Play UI callback")&&detail.Contains("Display time"),
            "single labeled callback boundary");
        Check(initial!=null&&run.Report.Contains("3 of 3 slots still waiting"),"pending first page");
        long second=System.Diagnostics.Stopwatch.Frequency;
        initial.Observe(ScanRun.CoverState.Image,moment);
        initial.Observe(ScanRun.CoverState.Unavailable,moment+second);
        Check(run.Report.Contains("1 of 3 slots still waiting"),"pending tail");
        initial.Observe(ScanRun.CoverState.Fallback,moment+2*second);
        string completed=run.Report;
        initial.Observe(ScanRun.CoverState.Retired,moment+3*second);
        Check(completed==run.Report&&completed.Contains("1 with images, 1 fallback, 1 unavailable")&&
            completed.Contains("2000 ms after Play callback")&&completed.Contains(" ms from app entry"),"first slot outcomes and elapsed time");
        Check(new ScanRun.InitialArt(0,moment,0).Describe().Contains("No game artwork"),"empty page");
        Console.WriteLine("PASS first-page artwork observation boundaries and zero slots");
        var retry=new System.Collections.Generic.List<Game>{baseGame};
        bool failed=false;
        try{
            OtherStores.MergeBatch(null,retry,input,null,null,g=>{
                if(g.AppId==items[6].Id)throw new IOException("simulated media fault",unchecked((int)0x8007045D));
            });
        }catch(IOException ex){failed=Game.DiskFault(ex);}
        Check(failed&&retry.Count==1&&retry[0]==baseGame,"a failed folder cannot publish a partial batch");
        var hold=new Game{Name="Keep",Root=items[2].Root,Incomplete=true};
        var kept=new System.Collections.Generic.List<Game>{hold};
        OtherStores.MergeBatch(null,kept,items,null,null,g=>Check(g.Root!=hold.Root,"do not inspect a held overlap"));
        Check(kept[0]==hold&&kept.Count==items.Count,"held overlap survives launcher merge");
        var removed=items[8];
        Directory.Delete(removed.Root);
        var missing=new System.Collections.Generic.List<Game>();
        OtherStores.MergeBatch(null,missing,new System.Collections.Generic.List<SteamInstall>{removed},null,null,g=>g.Inspect(true));
        Check(missing.Single().Incomplete&&!missing.Single().ExternalTarget,"vanished store root is not a verified launch");
        Console.WriteLine("PASS launcher batch order, progress, partial titles, overlap, vanished root and media faults");
    }
    internal static void Run(){
        string temp=Path.GetFullPath(Path.GetTempPath());
        string home=Path.Combine(temp,"FrameDeck-launcher-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(home);
        try{
            Batch(home);
            StoreGroups(home);
            MergePaths(home);
            SharedRoots(home);
            ReusedRoutes(home);
            string scope=Path.Combine(home,"Allowed");
            var index=new LauncherIndex.Index(new[]{scope});
            string gog=Path.Combine(scope,"GOG Games","RPG");
            string dx11=Put(gog,@"bin\x64\witcher3.exe");
            Put(gog,"launcher.exe");
            index.Registered("GOG","1495134320",gog,"RPG","launcher.exe","3");
            Check(index.Results().Single().Exe==dx11,"GOG DX11 fallback");
            var next=new LauncherIndex.Index(new[]{scope});
            string dx12=Put(gog,@"bin\x64_dx12\witcher3.exe");
            next.Registered("GOG","1495134320",gog,"RPG","launcher.exe","4");
            Check(next.Results().Single().Exe==dx12,"GOG prefers DX12");
            string outside=Path.Combine(home,"AllowedElsewhere");
            string outExe=Put(outside,"Bad.exe");
            index.Registered("Ubisoft","15",outside,"Outside",outExe,"1");
            index.Registered("GOG","12",Path.Combine(scope,@"..\AllowedElsewhere"),"Traversal","Bad.exe","1");
            Check(index.Results().Count==1,"root boundaries");
            string ubi=Path.Combine(scope,"Ubisoft");
            Directory.CreateDirectory(ubi);
            index.Registered("Ubisoft","17",ubi,"Example",outExe,null);
            Check(index.Results().Single(x=>x.Store=="Ubisoft").Exe==null,"external target rejected");
            string epic=Path.Combine(scope,@"Epic Games\Test");
            string exe=Put(epic,@"Bin\Test.exe");
            Directory.CreateDirectory(Path.Combine(epic,".egstore"));
            string pending=Path.Combine(scope,@"Epic Games\Partial");
            Directory.CreateDirectory(Path.Combine(pending,".egstore"));
            Directory.CreateDirectory(Path.Combine(scope,@"Program Files\Epic Games\Offline\.egstore"));
            Directory.CreateDirectory(Path.Combine(scope,@"Epic Games\Empty"));
            string items=Path.Combine(scope,"Manifests");
            Put(items,"bad.item","{");
            Put(items,"full.item",Item(epic,false));
            Put(items,"pending.item",Item(pending,true));
            Put(items,"outside.item",Item(outside,false));
            index.Manifests(items);
            string config="<Game xmlns='urn:test'><Identity Name='Studio.Game' Version='1.2.3.4'/>"+
                "<ShellVisuals DefaultDisplayName='ms-resource:Title'/><ExecutableList><Executable Name='bin/Game.exe'/>{0}</ExecutableList></Game>";
            string xbox=Path.Combine(scope,@"XboxGames\Example\Content");
            string game=Put(xbox,@"bin\Game.exe");
            Put(xbox,"MicrosoftGame.config",String.Format(config,""));
            Put(scope,@"XboxGames\Multiple\Content\MicrosoftGame.config",String.Format(config,"<Executable Name='Tools.exe'/>"));
            Put(scope,@"XboxGames\Unsafe\Content\MicrosoftGame.config","<!DOCTYPE Game [<!ENTITY x 'test'>]>"+String.Format(config,""));
            Put(scope,@"Games\Unknown\Updater.exe");
            Put(scope,@"Games\Local\Local.exe");
            Directory.CreateDirectory(Path.Combine(scope,@"Games\Local\Local_Data"));
            Directory.CreateDirectory(Path.Combine(scope,@"Epic Games\Epic Online Services\.egstore"));
            index.Folders(scope);
            var entries=index.Results();
            Check(entries.Count==7,"deduplicate and omit incomplete or unrelated entries");
            Check(entries.Any(x=>x.Store=="Epic"&&x.Exe==exe&&x.Build=="19"&&x.Id=="epic-test"),"Epic item");
            Check(entries.Any(x=>x.Store=="Epic"&&x.Name=="Offline"&&x.Exe==null),"Epic marker without launcher");
            Check(entries.Any(x=>x.Store=="Xbox"&&x.Name=="Example"&&x.Exe==game&&x.Build=="1.2.3.4"),"Xbox title");
            Check(entries.Any(x=>x.Store=="Xbox"&&x.Name=="Multiple"&&x.Exe==null),"ambiguous Xbox target");
            Check(entries.Any(x=>x.Store=="Local"&&x.Name=="Local"),"local game folder");
            Check(!OtherStores.RenderName("EOSOverlayRenderer-Win64-Shipping.exe")&&!OtherStores.RenderName("GameLaunchHelper.exe"),"overlay and helper exclusion");
            var raw=System.Text.Encoding.UTF8.GetBytes("\x01"+"Exe\0\"C:\\Games\\Example\\Game.exe\"\0\x01"+"LaunchOptions\0--args\0");
            Check(OtherStores.ShortcutFiles(raw).Single()==@"C:\Games\Example\Game.exe","only read shortcut executable");
            var xboxEntry=entries.Single(x=>x.Store=="Xbox"&&x.Name=="Example");
            var actual=OtherStores.Inspect(Path.Combine(home,@"steamapps\common"),OtherStores.Map(xboxEntry),null);
            Check(actual.ExternalTarget&&!actual.Info.Eligible&&!actual.EncoreReady&&actual.Exe==game,"Xbox manifest only authorizes external route");
            var link=Path.Combine(home,"settings.xml");
            File.WriteAllText(link,"<Settings><GameProfiles><Profile><Title>Default</Title><FrameGeneration>Off</FrameGeneration><LSFG3Mode1>FIXED</LSFG3Mode1><LSFG3Target>60</LSFG3Target><AutoScale>false</AutoScale><ScalingType>Off</ScalingType></Profile></GameProfiles></Settings>");
            var ls=new Lossless(link);ls.Edit(actual,actual.Exe,240,false,true);
            Check(ls.CanStart(actual)&&ls.OwnedTarget(actual)==240,"full path Xbox filter");
            Put(xbox,"EasyAntiCheat.exe");actual.Inspect(true);
            Check(!ls.CanStart(actual)&&actual.Blocked,"anti-cheat blocks external launch");
            var store=new LauncherEntry{Store="GOG",Id="1495134320",Root=gog,Exe=dx12,Name="The Witcher 3 Wild Hunt"};
            Put(gog,"goggame-1495134320.info","{\"gameId\":\"1495134320\",\"rootGameId\":\"1495134320\",\"name\":\"The Witcher 3 Wild Hunt\"}");
            Check(OtherStores.Offline(store,dx12,null)&&!OtherStores.Offline(store,dx11,null),"offline store and renderer evidence");
            store.Name="A different product";
            Check(!OtherStores.Offline(store,dx12,null),"mismatched product");
            Console.WriteLine("PASS launcher manifests, registry paths, overlay exclusions, offline evidence and external profile conflicts");
            Check(entries.All(x=>Path.IsPathRooted(x.Root)&&!String.IsNullOrEmpty(x.Build)),"absolute paths and stable builds");
        }finally{
            if(String.Equals(Path.GetDirectoryName(Path.GetFullPath(home)),temp.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase)
                &&Path.GetFileName(home).StartsWith("FrameDeck-launcher-",StringComparison.Ordinal))Directory.Delete(home,true);
        }
    }
}
