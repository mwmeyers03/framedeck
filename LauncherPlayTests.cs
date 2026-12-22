using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;

// No launcher discovery, registry reads, process starts or real game metadata.
using Claims=LauncherIndex.Index.Claims;
static class LauncherPlayTests {
    static void Check(bool ok,string label){if(!ok)throw new Exception("Launcher Play: "+label);}
    static void Refuse(Action action,string label){
        try{action();}catch(IOException){return;}
        throw new Exception("Accepted "+label);
    }
    static string Binary(string folder,string name){
        string path=Path.Combine(Directory.CreateDirectory(folder).FullName,name);
        File.Copy(Assembly.GetExecutingAssembly().Location,path);
        return path;
    }
    static Game Snapshot(LauncherIndex.Index index){
        var install=OtherStores.Map(index.Results().Single());
        var game=new Game{Install=install,Name=install.Name,Root=install.Root,AppId=install.Id,
            Inferred=true,BrowseOnly=true,Info=new SteamInfo{Id=install.Id,Name=install.Name,Type="Game"}};
        game.Inspect(true);Deck.SnapshotMod(game);return game;
    }
    sealed class Incompatible:StoreAdapter {
        readonly StoreProvider provider;
        readonly int version;
        internal Incompatible(StoreProvider expected,int implemented){provider=expected;version=implemented;}
        internal override StoreProvider Provider { get { return provider; } }
        internal override int ContractVersion { get { return version; } }
        internal override string Route(Game game){return GamePlay.Route(game);}
        internal override StoreObservation Observe(Game game){throw new Exception("Unexpected provider access");}
    }
    static void Contract(Game game,StoreTicket ticket,ProcessStartInfo command,bool protocol){
        var install=game.Install;
        var stamp=install.Discovery;
        Check(stamp!=null&&stamp.Supports(StoreAdapter.ForPlay(game))&&ticket.Protocol==protocol,
            "typed provider and command match discovery");
        foreach(var wrong in new[]{new Incompatible(stamp.Provider,2),
            new Incompatible(stamp.Provider==StoreProvider.Steam?StoreProvider.Epic:StoreProvider.Steam,1),
            new Incompatible(StoreProvider.Unknown,1)})
            using(var invalid=new StoreTicket(wrong,game))
                Refuse(()=>invalid.Recheck(game),"unrecognized contract with identical route");
        string before=GamePlay.Route(game),title=install.Name;
        install.Name=title+" changed";
        Check(StoreDiscovery.Changed(game)&&GamePlay.Route(game)==null&&!PlaySession.Observable(game),
            "discovery record changed without a new build");
        var review=SetupResult.Describe(game,Hardware.Current,null);
        Check(review.Group==SetupGroup.Review&&review.Finding==SetupFinding.StoreChanged&&
            !review.CanPlay&&review.Detail.Contains("F5"),"explain the required rescan");
        Refuse(()=>ticket.RecheckDispatch(game,command),"mutated name from discovery");
        install.Name=title;
        if(install.Launcher!=null){
            var row=install.Launcher;
            string id=row.Id,store=row.Store,version=row.Build,location=row.EpicInstall;
            row.Store=store=="Epic"?"Ubisoft":"Epic";
            Check(StoreDiscovery.Changed(game)&&GamePlay.Route(game)==null,"provider drift");
            Refuse(()=>ticket.Recheck(game),"switched registration");
            row.Store=store;row.Id="55678";
            Check(StoreDiscovery.Changed(game)&&GamePlay.Route(game)==null,"syntactically valid replacement ID");
            Refuse(()=>ticket.Recheck(game),"replacement ID");
            row.Id=id;row.Build="updated";
            Refuse(()=>ticket.Recheck(game),"replacement build");
            row.Build=version;row.EpicInstall="other location";
            Refuse(()=>ticket.Recheck(game),"replaced registration source");
            row.EpicInstall=location;
        }else{
            install.Launcher=new LauncherEntry{Id="123",Root=game.Root,Store="Ubisoft"};
            Check(GamePlay.Route(game)==null,"Steam manifest cannot become a provider registration");
            Refuse(()=>ticket.Recheck(game),"cross-store Steam manifest");
            install.Launcher=null;
        }
        game.Install=new SteamInstall{Id=install.Id,Root=install.Root,Name=install.Name,Build=install.Build,
            FileName=install.FileName,Launcher=install.Launcher};
        Refuse(()=>ticket.Recheck(game),"unverified replacement with identical fields");
        game.Install=install;
        game.Desktop=true;
        Refuse(()=>ticket.RecheckDispatch(game,command),"no longer eligible at dispatch");
        game.Desktop=false;
        Check(!StoreDiscovery.Changed(game)&&GamePlay.Route(game)==before,"original registered route restored");
        ticket.RecheckDispatch(game,command);
        Console.WriteLine("PASS Store discovery contract v1 • "+stamp.Provider+" registration, version, dispatch and review");
    }
    static void ClientContract(Game g,DirectStore adapter,string file,Action change,Action restore){
        Check(StoreAdapter.ForPlay(g) is DirectStore&&StoreAdapter.For(g)==null&&
            adapter.Route(g)==GamePlay.Route(g),"direct selection without scaling authority");
        var ticket=new StoreTicket(adapter,g);
        try{
            Refuse(()=>ticket.PrepareClient(g,file),"command before worker verification");
            ticket.Recheck(g);
            Refuse(()=>ticket.RecheckDispatch(g,null),"dispatch without client");
            var cmd=ticket.PrepareClient(g,file);
            ticket.RecheckDispatch(g,cmd);
            Contract(g,ticket,cmd,false);
            Refuse(()=>ticket.PrepareClient(g,file),"second client");
            string args=cmd.Arguments,folder=cmd.WorkingDirectory;
            cmd.UseShellExecute=true;
            Refuse(()=>ticket.RecheckDispatch(g,cmd),"client sent through shell");
            cmd.UseShellExecute=false;cmd.Arguments=args+" /other";
            Refuse(()=>ticket.RecheckDispatch(g,cmd),"client arguments changed");
            cmd.Arguments=args;cmd.WorkingDirectory=g.Root;
            Refuse(()=>ticket.RecheckDispatch(g,cmd),"client working directory changed");
            cmd.WorkingDirectory=folder;cmd.FileName=g.Exe;
            Refuse(()=>ticket.RecheckDispatch(g,cmd),"client replaced by game");
            cmd.FileName=file;
            Refuse(()=>ticket.RecheckDispatch(g,new ProcessStartInfo(file,args)),"replacement command");
            g.Incomplete=true;
            Refuse(()=>ticket.RecheckDispatch(g,cmd),"partial installation");
            g.Incomplete=false;
            ticket.RecheckDispatch(g,cmd);
            try{change();Refuse(()=>ticket.RecheckDispatch(g,cmd),"store changed before dispatch");}
            finally{restore();}
        }finally{ticket.Dispose();}
        Refuse(()=>ticket.Recheck(g),"closed direct ticket");
        using(var proof=new StoreTicket(adapter,g)){
            proof.Recheck(g);
            var command=proof.PrepareClient(g,file);
            string replaced=file+".old";
            var time=File.GetLastWriteTimeUtc(file);
            File.Move(file,replaced);
            try{
                File.Copy(replaced,file);
                File.SetLastWriteTimeUtc(file,time);
                Refuse(()=>proof.RecheckDispatch(g,command),"same-length client replacement with restored timestamp");
            }finally{File.Delete(file);File.Move(replaced,file);}
        }
    }
    static void Recomp(string home,string[] drives){
        const string id="a-game_1.2";
        string folder=Path.Combine(home,"My Library"),root=Path.Combine(folder,id);
        string library=Path.Combine(home,"library.json"),manifest=Path.Combine(root,"recomplauncher.json");
        string launcher=Binary(home,"RecompLauncher.exe");
        string renderer=Binary(Path.Combine(root,"Game"),"Render.exe");
        string source="{\"format\":4,\"settings\":{\"library_dir\":\""+folder.Replace('\\','/')+"\"},"+
            "\"installed\":{\""+id+"\":{\"id\":\""+id+"\",\"name\":\"Example\",\"exe\":\"Setup.exe\",\"path\":\""+
            root.Replace('\\','/')+"\",\"version\":\"1.0\"}}}";
        File.WriteAllText(library,source);
        OtherClaim(root,drives,null,null,library);
        File.WriteAllText(manifest,"{\"start\":{\"program\":[\"Game/Render.exe\"],\"args\":[\"--untrusted\"]}}");
        Func<LauncherIndex.Index> read=delegate{
            var item=new LauncherIndex.Index(drives);
            item.Recomp(library,null,id);return item;
        };
        var index=read();
        foreach(bool registryFirst in new[]{true,false}){
            var conflicting=new LauncherIndex.Index(drives);
            Action registry=()=>conflicting.Registered("Ubisoft","51",root,"Alternate",null,"1");
            if(registryFirst)registry();
            conflicting.Recomp(library,null,id);
            if(!registryFirst)registry();
            var shared=conflicting.Results().Single();
            Check(shared.Conflict&&shared.Exe==null&&shared.Id==null&&shared.EpicInstall==null&&shared.Repo==null,
                "conflicting Recomp registration stays neutral");
        }
        var g=Snapshot(index);
        string route=GamePlay.Route(g);
        Check(route!=null&&LaunchPadApps.Picker(g)==null&&index.MatchesPlay(g),"ready RecompLauncher entry");
        Check(FrameSeries.CaptureRenderer(g)==renderer,"capture uses manifest renderer, not shortcut or setup");
        var command=LaunchPadApps.GameCommand(g,route,"RecompLauncher",launcher,drives);
        Check(command.FileName==launcher&&!command.UseShellExecute&&command.WorkingDirectory==home&&
              command.Arguments=="--play "+id,"pass only the title ID to RecompLauncher");
        bool fatal=false;
        var adapter=new DirectStore(true,drives,null,()=>library,game=>new RecompSession{Fatal=fatal});
        ClientContract(g,adapter,launcher,()=>File.WriteAllText(library,source.Replace("1.0","2.0")),()=>File.WriteAllText(library,source));
        fatal=true;
        using(var proof=new StoreTicket(adapter,g))Refuse(()=>proof.Recheck(g),"new fatal launcher report");
        fatal=false;
        using(var proof=new StoreTicket(adapter,g)){
            proof.Recheck(g);
            var cmd=proof.PrepareClient(g,launcher);
            string json=File.ReadAllText(manifest);
            File.WriteAllText(manifest,json+" ");
            Refuse(()=>proof.RecheckDispatch(g,cmd),"manifest changed after worker");
            File.WriteAllText(manifest,json);
        }
        Console.WriteLine("PASS direct Recomp ticket, library and manifest drift, fatal report and client replacement");
        Refuse(()=>LaunchPadApps.GameCommand(g,route,"RecompLauncher",renderer,drives),"renderer as launcher");
        Refuse(()=>LaunchPadApps.GameCommand(g,route,"RecompLauncher",null,drives),"missing shortcut");
        Refuse(()=>LaunchPadApps.GameCommand(g,route,"RecompLauncher",launcher,new string[0]),"unselected drive");
        foreach(string value in new[]{"--install","escape/1","game 2","abc\n","b&c","a-game_1.2\" --setup"}){
            g.Launcher.Id=value;
            Check(adapter.Route(g)==null&&GamePlay.Route(g)==null,"invalid RecompLauncher ID");
        }
        g.Launcher.Id=id;
        g.LastRun=new RecompSession{Fatal=true};
        Check(GamePlay.Route(g)==null&&LaunchPadApps.Picker(g)==null,"fatal report");
        g.LastRun=null;
        g.Blocked=true;
        Check(GamePlay.Route(g)==null,"protected");
        g.Blocked=false;
        g.Ambiguous=true;
        Check(GamePlay.Route(g)==null&&LaunchPadApps.Picker(g)==null,"ambiguous");
        g.Ambiguous=false;
        string marker=Path.Combine(root,"EasyAntiCheat.exe");
        File.WriteAllText(marker,"fixture");
        Check(!read().MatchesPlay(g),"added protection");
        File.Delete(marker);
        File.WriteAllText(library,source.Replace("1.0","2.0"));
        Check(!read().MatchesPlay(g),"new version");
        var updated=Snapshot(read());
        Check(GamePlay.Route(updated)!=null&&read().MatchesPlay(updated),"updated entry can play after refresh");
        Refuse(()=>LaunchPadApps.GameCommand(updated,route,"RecompLauncher",launcher,drives),"stale route");
        File.Delete(renderer);
        Check(!read().MatchesPlay(updated),"missing renderer");
        var waiting=Snapshot(read());
        Check(GamePlay.Route(waiting)==null&&LaunchPadApps.Picker(waiting)=="RecompLauncher","setup stays in RecompLauncher");
        Check(FrameSeries.CaptureRenderer(waiting)==null,"missing renderer leaves imports unscoped");
        var replacement=Binary(Path.Combine(root,"Game"),"Graphics.exe");
        File.WriteAllText(manifest,"{\"start\":{\"program\":[\"Game/Graphics.exe\"]}}");
        var refreshed=Snapshot(read());
        Check(!read().MatchesPlay(updated),"launcher refuses obsolete renderer after update");
        Check(FrameSeries.CaptureRenderer(refreshed)==replacement,"changed renderer after launcher update");
        File.WriteAllText(library,source.Replace("\"version\"","\"files_in_place\":true,\"version\""));
        Check(!read().Results().Any(),"shared folder");
        Console.WriteLine("PASS RecompLauncher Play, updates, shortcut validation and picker fallback");
    }
    static void Gog(string home,string[] drives){
        const string id="1234567890";
        string root=Path.Combine(home,"Game & More");
        string exe=Binary(root,"Game.exe"),launcher=Binary(home,"GalaxyClient.exe");
        string path=Path.Combine(root,"goggame-"+id+".info");
        string source="{\"gameId\":\""+id+"\",\"rootGameId\":\""+id+"\"}";
        File.WriteAllText(path,source);
        var index=new LauncherIndex.Index(drives);
        index.Registered("GOG",id,root,"Example",exe,"1");
        var g=Snapshot(index);
        string route=GamePlay.Route(g);
        Check(route!=null&&index.MatchesPlay(g)&&LauncherIndex.Index.GogCurrent(g),"GOG primary product");
        var command=LaunchPadApps.GameCommand(g,route,"GOG Galaxy",launcher,drives);
        Check(command.FileName==launcher&&!command.UseShellExecute&&command.WorkingDirectory==home&&
            command.Arguments=="/command=runGame /gameId="+id+" /path=\""+root+"\"","GOG ID and quoted installation path");
        Func<string,string,LauncherEntry> record=(folder,version)=>new LauncherEntry{
            Store="GOG",Id=id,Root=folder,Name="Example",Exe=exe,Build=version};
        var rows=new[]{record(root,"1")};
        var adapter=new DirectStore(false,drives,game=>rows);
        ClientContract(g,adapter,launcher,()=>rows[0].Build="2",()=>rows[0].Build="1");
        using(var proof=new StoreTicket(new DirectStore(false,new string[0],game=>rows),g))
            Refuse(()=>proof.Recheck(g),"scope removed");
        rows=new[]{record(root,"1"),record(home,"1")};
        using(var proof=new StoreTicket(adapter,g))Refuse(()=>proof.Recheck(g),"conflicting GOG root");
        rows[1]=record(root,"2");
        using(var proof=new StoreTicket(adapter,g))Refuse(()=>proof.Recheck(g),"conflicting GOG build");
        rows[1]=record(root,"1");
        rows[1].Exe="Missing.exe";
        for(int position=0;position<2;position++){
            Check(!new LauncherIndex.Index(drives).GogRegistration(g,rows),"unresolved GOG target in either order");
            using(var proof=new StoreTicket(adapter,g))Refuse(()=>proof.Recheck(g),"GOG executable conflict");
            Array.Reverse(rows);
        }
        rows[1].Exe=Path.GetFileName(exe);
        Check(new LauncherIndex.Index(drives).GogRegistration(g,rows),"equivalent relative GOG executable");
        Console.WriteLine("PASS GOG executable disagreement in either registration order and matching relative paths");
        using(var proof=new StoreTicket(adapter,g)){
            proof.Recheck(g);
            var cmd=proof.PrepareClient(g,launcher);
            proof.RecheckDispatch(g,cmd);
            File.WriteAllText(path,source.Replace("rootGameId","other"));
            Refuse(()=>proof.RecheckDispatch(g,cmd),"changed GOG product file");
            File.WriteAllText(path,source);
        }
        Console.WriteLine("PASS direct GOG ticket, matching and conflicting registrations, product drift and client replacement");
        Refuse(()=>LaunchPadApps.GameCommand(g,route,"RecompLauncher",Path.Combine(home,"RecompLauncher.exe"),drives),"wrong client");
        File.WriteAllText(path,source.Replace("rootGameId","other"));
        Check(!LauncherIndex.Index.GogCurrent(g),"DLC or unrelated product");
        foreach(var bad in new[]{"0","1\" /command=other","/other","12\n","１２","123/4"}){
            g.Launcher.Id=bad;
            Check(adapter.Route(g)==null&&GamePlay.Route(g)==null&&LaunchPadApps.Picker(g)=="GOG Galaxy","invalid GOG ID");
        }
        g.Launcher.Id=id;
        Check(!LaunchPadApps.LocalPath(root+"\" /other")&&!LaunchPadApps.LocalPath(root+"\\..\\Game")&&
              !LaunchPadApps.LocalPath(root+"\\")&&!LaunchPadApps.LocalPath(@"\\host\share"),"ambiguous path");
        File.WriteAllText(launcher,"invalid");
        Refuse(()=>LaunchPadApps.GameCommand(g,route,"GOG Galaxy",launcher,drives),"invalid shortcut target");
        File.Delete(launcher);
        Refuse(()=>LaunchPadApps.GameCommand(g,route,"GOG Galaxy",launcher,drives),"deleted shortcut target");
        Console.WriteLine("PASS GOG Galaxy Play, quoted path, product verification and invalid client rejection");
    }
    // Compare the separate selected-store and owner reads with the joined
    // read. Both routes retain both watches and a real dispatch recheck.
    static void EpicPasses(Game game,EpicStore store,string[] drives,string epic,string items,string format){
        var command=new ProcessStartInfo(GamePlay.Route(game)){UseShellExecute=true};
        Func<bool,double> measure=joined=>{
            int calls=0;
            Claims claims=null;
            var sw=Stopwatch.StartNew();
            using(var ticket=new StoreTicket(store,game,g=>{
                calls++;
                return claims=Claims.Capture(g,c=>c.ReadFiles(drives,epic,items,null,joined));
            })){
                ticket.Recheck(game);
                ticket.RecheckDispatch(game,command);
                sw.Stop();
                Check(calls==1&&claims.UsedSelection==joined&&!claims.ConsumeEpic(game.Launcher,epic??items),
                    "single owner read and one use of the exact selected source");
            }
            Refuse(()=>claims.Check(game),"released joined watch");
            return sw.Elapsed.TotalMilliseconds;
        };
        measure(false);measure(true);
        for(int i=0;i<10;i++){
            bool reverse=i%2!=0;
            double a=measure(reverse),b=measure(!reverse);
            Console.WriteLine(String.Format(System.Globalization.CultureInfo.InvariantCulture,
                "OWNERS format={0} pair={1} separate_ms={2:F3} shared_ms={3:F3}",format,i,reverse?b:a,reverse?a:b));
        }
    }
    static void EpicRegistration(string home){
        string root=Directory.CreateDirectory(Path.Combine(home,"StoreOne")).FullName;
        string other=Directory.CreateDirectory(Path.Combine(home,"StoreTwo")).FullName;
        var folder=Directory.CreateDirectory(Path.Combine(home,"Items")).FullName;
        string exe=Binary(root,"Render.exe");
        Binary(root,"Other.exe");
        string path=Path.Combine(folder,"Current.item"),duplicate=Path.Combine(folder,"Second.item");
        string json="{\"AppName\":\"example_game\",\"InstallLocation\":\""+root.Replace('\\','/')+
            "\",\"LaunchExecutable\":\"Render.exe\",\"AppVersionString\":\"1\",\"bIsIncompleteInstall\":false}";
        File.WriteAllText(path,json);
        OtherClaim(root,new[]{Path.GetPathRoot(root)},null,folder,null);
        var a=new LauncherEntry{Store="Epic",Root=root,Name="Test",Id="example_game",Exe=exe,Build="1"};
        var install=OtherStores.Map(a);
        var game=new Game{Install=install,Root=root,AppId=install.Id};
        var store=new EpicStore(x=>folder);
        Check(StoreAdapter.For(game)==StoreAdapter.Epic&&store.Route(game)==GamePlay.Route(game)&&
            store.Route(game)!=null,"direct Epic adapter");
        string[] drives={Path.GetPathRoot(root)};
        for(int i=0;i<63;i++)
            File.WriteAllText(Path.Combine(folder,i+".item"),json.Replace("example_game","other_"+i)
                .Replace(root.Replace("\\","/"),other.Replace("\\","/")));
        var stopped=new LaunchCheck(0,game);
        int visited=0;
        var cleanup=new MemoryStream();
        using(var proof=new StoreTicket(store,game,g=>Claims.Capture(g,c=>{
            c.Observe(()=>true,cleanup);
            c.ReadFiles(drives,null,folder,null);
        },()=>{
            if(++visited==8)stopped.Cancel();
            stopped.Checkpoint();
        }))){
            try{proof.Recheck(game);throw new Exception("cancelled owner scan completed");}
            catch(OperationCanceledException){}
            Check(visited==8&&!cleanup.CanRead&&!stopped.Finish(0,game,true),
                "partial competing registration read releases ownership and holds launch");
        }
        var disk=new IOException("fixture",unchecked((int)0x8007045d));
        try{
            Claims.Capture(game,c=>{throw disk;},()=>{});
            throw new Exception("lost registration disk fault");
        }catch(IOException failure){
            Check(failure==disk&&Game.DiskFault(failure),"disk fault precedence during ownership check");
        }
        Console.WriteLine("PASS Play registration interruption drains watches and preserves disk faults");
        EpicPasses(game,store,drives,null,folder,"items");
        Func<Game,StoreObservation> claims=g=>Claims.Capture(g,c=>c.ReadFiles(drives,null,folder,null));
        Action joinedReject=()=>{
            using(var proof=new StoreTicket(store,game,claims))Refuse(()=>proof.Recheck(game),"joined manifest conflict");
        };
        var command=new ProcessStartInfo(GamePlay.Route(game)){UseShellExecute=true};
        using(var proof=new StoreTicket(store,game,claims)){
            proof.Recheck(game);
            File.WriteAllText(duplicate,json);
            Refuse(()=>proof.RecheckDispatch(game,command),"joined watch rejects added registration");
        }
        joinedReject();
        File.WriteAllText(duplicate,json.Replace("false","true"));
        joinedReject();
        File.Delete(duplicate);
        File.WriteAllText(path,json.Replace("Render.exe","Other.exe"));
        joinedReject();
        File.WriteAllText(path,json.Replace("example_game","missing"));
        joinedReject();
        File.WriteAllText(path,json);
        using(var proof=new StoreTicket(new EpicStore(x=>other),game,claims))
            Refuse(()=>proof.Recheck(game),"receipt for another directory");
        for(int i=0;i<63;i++)File.Delete(Path.Combine(folder,i+".item"));
        Action reject=()=>{using(var check=new StoreTicket(store,game))Refuse(()=>check.Recheck(game),"ambiguous or changed Epic item");};
        using(var ticket=new StoreTicket(store,game)){
            ticket.Recheck(game);
            ticket.Recheck(game);
            ProtocolContract(ticket,game);
            File.WriteAllText(duplicate,json);
            Refuse(()=>ticket.Recheck(game),"second registration after preflight");
        }
        reject();
        File.WriteAllText(duplicate,json.Replace("example_game","another"));
        reject();
        File.WriteAllText(duplicate,json.Replace(root.Replace('\\','/'),other.Replace('\\','/')));
        reject();
        File.Delete(duplicate);
        File.WriteAllText(path,json.Replace("Render.exe","Other.exe"));
        reject();
        File.WriteAllText(path,json.Replace("false","true"));
        reject();
        File.WriteAllText(path,json);
        using(var ticket=new StoreTicket(store,game)){
            ticket.Recheck(game);
            File.Delete(exe);
            Refuse(()=>ticket.Recheck(game),"Epic target removed after preflight");
        }
        File.Delete(path);
        reject();
        Console.WriteLine("PASS Epic manifest verification rejects ambiguous roots, duplicate IDs, updates and vanished launch targets");
    }
    static void EpicUpdates(string home,string[] drives){
        var epic=Path.Combine(home,"Epic");
        var root=Path.Combine(home,"Fortnite");
        Directory.CreateDirectory(Path.Combine(root,".egstore"));
        string bin=Path.Combine(root,@"FortniteGame\Binaries\Win64");
        string main=Binary(bin,"FortniteClient-Win64-Shipping.exe");
        Binary(bin,"FortniteClient-Win64-Shipping_BE.exe");
        Binary(bin,"FortniteClient-Win64-Shipping_EAC_EOS.exe");
        Binary(bin,"FortniteBootstrapper.exe");
        Binary(Path.Combine(bin,"BattlEye"),"BEService_x64.exe");
        Directory.CreateDirectory(Path.Combine(bin,"EasyAntiCheat"));
        string log=Path.Combine(Directory.CreateDirectory(epic).FullName,"installations.jsonl");
        string row="{\"installationId\":\"test\",\"dir\":\""+root.Replace("\\","/")+"\",\"platform\":\"Windows\",\"itemId\":\""+new string('1',32)+
            "\",\"artifactId\":\"Fortnite\",\"version\":\"1\",\"launchExecutable\":\"FortniteGame/Binaries/Win64/FortniteBootstrapper.exe\",\"complete\":true}";
        string dlc=row.Replace("\"test\"","\"extra\"").Replace("FortniteGame/Binaries/Win64/FortniteBootstrapper.exe","");
        string pending=row.Replace(":true",":false");
        File.WriteAllLines(log,new[]{"{\"version\":1,\"entries\":2}",dlc,pending,row});
        OtherClaim(root,drives,epic,null,null);
        var index=new LauncherIndex.Index(drives);index.EpicLibrary(epic);
        var a=index.Results().Single();
        foreach(bool registryFirst in new[]{true,false}){
            var conflicting=new LauncherIndex.Index(drives);
            Action registry=()=>conflicting.Registered("Ubisoft","51",root,"Alternate",null,"1");
            if(registryFirst)registry();
            conflicting.EpicLibrary(epic);
            if(!registryFirst)registry();
            var shared=conflicting.Results().Single();
            Check(shared.Conflict&&shared.Exe==null&&shared.Id==null&&shared.EpicInstall==null&&shared.Repo==null,
                "conflicting Epic registration stays neutral");
        }
        var game=OtherStores.Inspect(null,OtherStores.Map(a),null,true);
        Deck.SnapshotMod(game);
        Check(game.Blocked&&game.CanSelectExternal&&game.SuggestedRenderer()==main&&game.RendererOptions().Length==1,"protected game selects renderer only");
        Check(AdaptiveCoverage.Renderer(game)==main,"external coverage avoids launchers and services");
        Check(FrameSeries.CaptureRenderer(game)==main&&!PlaySession.Observable(game),"protected CSV renderer only, no automatic observation");
        Check(GamePlay.Route(game)=="com.epicgames.launcher://apps/Fortnite?action=launch&silent=true"&&
            LauncherIndex.Index.CurrentEpicLibrary(a,epic),"EGL v2 latest complete entry");
        string mirrorDir=Directory.CreateDirectory(Path.Combine(home,"CrossFormat")).FullName;
        string mirrorPath=Path.Combine(mirrorDir,"test.item");
        Action<string,string,string,bool> mirror=(location,target,version,updating)=>{
            var text="{\"AppName\":\""+a.Id+"\",\"InstallLocation\":\""+location.Replace('\\','/')+
                "\",\"LaunchExecutable\":\""+target.Replace('\\','/')+"\",\"AppVersionString\":\""+version+
                "\",\"bIsIncompleteInstall\":"+(updating?"true":"false")+"}";
            File.WriteAllText(mirrorPath,text);
        };
        Func<Claims> verify=()=>Claims.Capture(game,c=>c.ReadFiles(drives,epic,mirrorDir,null));
        mirror(root,a.Exe,a.Build,false);
        using(var receipt=verify())receipt.Check(game);
        mirror(home,a.Exe,a.Build,false);
        Refuse(()=>verify(),"artifact in two Epic folders");
        mirror(root,a.Exe,"different",false);
        Refuse(()=>verify(),"Epic sources name different versions");
        mirror(root,main,a.Build,false);
        Refuse(()=>verify(),"Epic sources name different targets");
        mirror(root,a.Exe,a.Build,true);
        Refuse(()=>verify(),"Epic mirror updating");
        Console.WriteLine("PASS Epic cross-format mirrors, different folders, versions, executables and pending installs");
        var store=new EpicStore(x=>epic);
        using(var proof=new StoreTicket(store,game)){
            proof.Recheck(game);
            proof.Recheck(game);
            var changed=row.Replace("\"test\"","\"duplicate\"").Replace(root.Replace("\\","/"),home.Replace("\\","/"));
            File.AppendAllLines(log,new[]{changed});
            Refuse(()=>proof.Recheck(game),"Epic journal changed before dispatch");
            Check(!LauncherIndex.Index.CurrentEpicLibrary(a,epic),"same artifact on another root");
        }
        File.WriteAllLines(log,new[]{"{\"version\":1,\"entries\":1}",row});
        File.WriteAllLines(log,new[]{"{\"version\":1,\"entries\":512}"}.Concat(Enumerable.Repeat(pending,511)).Concat(new[]{row}));
        var stopLog=new LaunchCheck(0,game);
        int lines=0;
        try{
            Claims.Capture(game,c=>c.ReadFiles(drives,epic,null,null),()=>{
                if(++lines==32)stopLog.Cancel();
                stopLog.Checkpoint();
            });
            throw new Exception("cancelled journal completed");
        }catch(OperationCanceledException){}
        Check(lines==32,"journal cancellation before last row");
        using(File.Open(log,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){}
        EpicPasses(game,store,drives,epic,null,"journal");
        Func<Game,StoreObservation> claims=g=>Claims.Capture(g,c=>c.ReadFiles(drives,epic,null,null));
        using(var proof=new StoreTicket(store,game,claims)){
            proof.Recheck(game);
            File.AppendAllLines(log,new[]{pending});
            Refuse(()=>proof.RecheckDispatch(game,new ProcessStartInfo(GamePlay.Route(game)){UseShellExecute=true}),
                "joined journal watch rejects later pending version");
        }
        using(var proof=new StoreTicket(store,game,claims))
            Refuse(()=>proof.Recheck(game),"joined journal pending version");
        File.WriteAllLines(log,new[]{"{\"version\":1,\"entries\":1}",row.Replace("test","replacement")});
        using(var proof=new StoreTicket(store,game,claims))
            Refuse(()=>proof.Recheck(game),"joined journal changed installation");
        File.WriteAllLines(log,new[]{"{\"version\":1,\"entries\":1}",row});
        using(var proof=new StoreTicket(store,game,claims)){
            proof.Recheck(game);
            var bps=Directory.CreateDirectory(Path.Combine(root,".egstore","bps")).FullName;
            Refuse(()=>proof.Recheck(game),"joined journal update after preflight");
            Directory.Delete(bps);
        }
        Console.WriteLine("PASS Epic joined verification exact selected receipt, competing owners, pending update, dispatch invalidation and cleanup");
        using(var proof=new StoreTicket(store,game)){
            proof.Recheck(game);
            var staged=Directory.CreateDirectory(Path.Combine(root,@".egstore\bps")).FullName;
            Refuse(()=>proof.Recheck(game),"update started before dispatch");
            Directory.Delete(staged);
        }
        Console.WriteLine("PASS Epic library ticket rejects a conflicting install and in-progress update at dispatch");
        File.AppendAllLines(log,new[]{pending});
        Check(!LauncherIndex.Index.CurrentEpicLibrary(a,epic),"pending blocks existing Play");
        File.AppendAllLines(log,new[]{row.Replace("\"version\":\"1\"","\"version\":\"2\"")});
        Check(!LauncherIndex.Index.CurrentEpicLibrary(a,epic),"changed build blocks stale launch");
        var listing=new Game{Deferred=true,RecompListing=true};
        Check(GamePlay.Route(listing)==null&&LaunchPadApps.Picker(listing)=="RecompLauncher","shared listing opens client only");
        Console.WriteLine("PASS Epic v2 update log, DLC, protected renderer selection and launcher-only shared locations");
    }
    static void ProtocolContract(StoreTicket ticket,Game game){
        var cmd=new ProcessStartInfo(GamePlay.Route(game)){UseShellExecute=true};
        ticket.RecheckDispatch(game,cmd);
        Contract(game,ticket,cmd,true);
        cmd.FileName+="1";
        Refuse(()=>ticket.RecheckDispatch(game,cmd),"changed store URI");
        cmd.FileName=GamePlay.Route(game);
        cmd.Arguments="/other";
        Refuse(()=>ticket.RecheckDispatch(game,cmd),"extra protocol arguments");
        cmd.Arguments=""; cmd.Verb="other";
        Refuse(()=>ticket.RecheckDispatch(game,cmd),"unexpected shell verb");
        cmd.Verb="";cmd.UseShellExecute=false;
        Refuse(()=>ticket.RecheckDispatch(game,cmd),"unexpected protocol dispatch mode");
    }
    static void OtherClaim(string root,string[] drives,string epic,string items,string library){
        var row=new LauncherEntry{Store="Ubisoft",Root=root,Name="Mirror",Id="123",Build="1"};
        var install=OtherStores.Map(row);
        var g=new Game{Root=root,Install=install,AppId=install.Id};
        var store=new UbisoftStore(a=>new[]{row});
        using(var ticket=new StoreTicket(store,g,game=>Claims.Capture(game,c=>c.ReadFiles(drives,epic,items,library)))){
            Refuse(()=>ticket.Recheck(g),"a different launcher acquired this folder");
        }
    }
    static void Competing(string home,string[] drives){
        string root=Directory.CreateDirectory(Path.Combine(home,"Competing")).FullName;
        var row=new LauncherEntry{Store="Ubisoft",Id="171",Root=root,Name="Fixture",Build="3"};
        var install=OtherStores.Map(row);
        var game=new Game{Root=root,AppId=install.Id,Install=install};
        var source=new UbisoftStore(a=>new[]{row});
        var command=new ProcessStartInfo(GamePlay.Route(game)){UseShellExecute=true};
        string other=Path.Combine(home,"Elsewhere");
        var mirror=new LauncherEntry{Store=row.Store,Id=row.Id,Name=row.Name,Build=row.Build,Root=root};
        Check(OtherStores.MatchesCurrent(game,OtherStores.Map(mirror)),"matching automation registration");
        mirror.Repo="different";
        var drift=OtherStores.Map(mirror);
        Check(drift.Key==install.Key&&!OtherStores.MatchesCurrent(game,drift),"metadata drift with unchanged map key");
        var conflict=new LauncherEntry{Store="GOG",Id="171",Root=root,Name="Other",Build="3"};
        Check(!OtherStores.MatchesCurrent(game,OtherStores.Map(LauncherEntry.Resolve(row,conflict))),
            "setup refuses a disputed registration");
        int reads=0;
        bool current=true;
        var resource=new MemoryStream();
        using(var proof=new StoreTicket(source,game,g=>Claims.Capture(g,c=>{
            reads++;
            c.Observe(()=>current,resource);
            c.Record("Ubisoft","171",root.ToUpperInvariant());
            c.Record("GOG","171",other);
        }))){
            proof.Recheck(game);
            proof.RecheckDispatch(game,command);
            Check(reads==1&&resource.CanRead,"dispatch does not repeat source enumeration");
            current=false;
            Refuse(()=>proof.RecheckDispatch(game,command),"registration changed before dispatch");
            Check(reads==1,"event recheck cannot silently refresh");
        }
        Check(!resource.CanRead,"disposed registration monitor");
        foreach(string store in new[]{"GOG","Ubisoft"}){
            var cleanup=new MemoryStream();
            using(var proof=new StoreTicket(source,game,g=>Claims.Capture(g,c=>{
                c.Observe(()=>true,cleanup);
                c.Record(store,"172",root.Replace('\\','/')+"/");
            })))Refuse(()=>proof.Recheck(game),"overlapping registry owner");
            Check(!cleanup.CanRead,"failed acquisition released");
        }
        Refuse(()=>Claims.Capture(game,c=>{throw new UnauthorizedAccessException();}),"unknown registration state");
        Refuse(()=>Claims.Capture(game,c=>c.Observe(()=>false)),"change during registry enumeration");
        var folder=Path.Combine(home,"NewStore","Items");
        Func<Game,StoreObservation> read=g=>Claims.Capture(g,c=>c.ReadFiles(drives,null,folder,null));
        using(var proof=new StoreTicket(source,game,read)){
            proof.Recheck(game);
            proof.RecheckDispatch(game,command);
            Directory.CreateDirectory(folder);
            Refuse(()=>proof.RecheckDispatch(game,command),"previously absent store appeared");
        }
        string file=Path.Combine(folder,"one.item");
        using(var proof=new StoreTicket(source,game,read)){
            proof.Recheck(game);
            File.WriteAllText(file,"{}");
            Refuse(()=>proof.RecheckDispatch(game,command),"new competing manifest");
        }
        Refuse(()=>read(game),"incomplete unrelated metadata cannot establish ownership");
        File.WriteAllText(file,"{\"AppName\":\"Other\",\"InstallLocation\":\""+other.Replace('\\','/')+"\"}");
        using(var proof=new StoreTicket(source,game,read)){
            proof.Recheck(game);
            proof.RecheckDispatch(game,command);
        }
        Console.WriteLine("PASS Competing store ownership, equivalent mirrors, late registration, unknown source, cleanup and setup identity");
    }
    static void StoreChecks(string home){
        string root=Directory.CreateDirectory(Path.Combine(home,@"steamapps\common\Future")).FullName;
        string file=Path.Combine(home,@"steamapps\appmanifest_987654321.acf");
        DiscoveryTests.Manifest(file,"1");
        var install=SteamInstall.Read(file);
        var steam=new Game{Install=install,AppId=install.Id,Root=root};
        string folder=Directory.CreateDirectory(Path.Combine(home,"Registered")).FullName;
        Func<string,string,LauncherEntry> record=(path,build)=>new LauncherEntry{
            Store="Ubisoft",Id="123",Name="Example",Root=path,Build=build};
        var expected=record(folder,"1");
        var other=OtherStores.Map(expected);
        var ubi=new Game{Install=other,AppId=other.Id,Root=folder};
        var rows=new[]{record(folder,"1")};
        var adapter=new UbisoftStore(a=>rows);
        foreach(var game in new[]{steam,ubi}){
            bool first=game==steam;
            StoreAdapter source=first?StoreAdapter.Steam:adapter;
            string route=first?"steam://rungameid/987654321":"uplay://launch/123/0";
            Check(StoreAdapter.For(game)==(first?StoreAdapter.Steam:StoreAdapter.Ubisoft)&&
                GamePlay.Route(game)==route&&source.Route(game)==route,"store selection");
            var ticket=new StoreTicket(source,game);
            ticket.Recheck(game);
            ProtocolContract(ticket,game);
            game.Ambiguous=true;
            Refuse(()=>ticket.Recheck(game),"ambiguous after preflight");
            game.Ambiguous=false;
            game.Incomplete=true;
            Refuse(()=>ticket.Recheck(game),"partial after preflight");
            game.Incomplete=false;
            string original=game.Root;
            game.Root=Path.Combine(home,"moved");
            Refuse(()=>ticket.Recheck(game),"selection moved");
            game.Root=original;
            string build=game.Install.Build;
            game.Install.Build="replacement";
            Refuse(()=>ticket.Recheck(game),"mutated install");
            game.Install.Build=build;
            if(first)DiscoveryTests.Manifest(file,"2");
            else rows=new[]{record(folder,"2")};
            Refuse(()=>ticket.Recheck(game),"store updated after preflight");
            if(first)File.Delete(file);
            else rows=new LauncherEntry[0];
            Refuse(()=>ticket.Recheck(game),"missing after preflight");
            if(first)DiscoveryTests.Manifest(file,"1");
            else rows=new[]{record(folder,"1")};
            ticket.Recheck(game);
        }
        var held=new StoreTicket(adapter,ubi);
        rows=new[]{record(folder,"1"),record(folder,"1")};
        held.Recheck(ubi);
        var moved=record(root,"1");
        rows=new[]{expected,moved};
        Refuse(()=>held.Recheck(ubi),"conflict after valid registration");
        rows=new[]{moved,expected};
        Refuse(()=>held.Recheck(ubi),"conflict before valid registration");
        rows=new[]{expected,null};
        Refuse(()=>held.Recheck(ubi),"unresolved registration");
        rows=new[]{expected,record(folder,"2")};
        Refuse(()=>held.Recheck(ubi),"conflicting versions");
        rows=new[]{expected};
        expected.Id="124";
        Refuse(()=>held.Recheck(ubi),"same object changed store ID");
        expected.Id="123";
        var raced=new UbisoftStore(a=>{
            var valid=record(folder,"1");
            a.EpicInstall="late switch";
            return new[]{valid};
        });
        using(var proof=new StoreTicket(raced,ubi))
            Refuse(()=>proof.Recheck(ubi),"record changed while the provider was reading");
        expected.EpicInstall=null;
        var denied=new UbisoftStore(a=>{throw new IOException("inaccessible");});
        Refuse(()=>new StoreTicket(denied,ubi).Recheck(ubi),"inaccessible registration");
        Console.WriteLine("PASS Steam and Ubisoft launch contracts recheck identity, missing builds and conflicting registrations");
    }
    internal static void Run(){
        string home=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"fd-play-"+Guid.NewGuid().ToString("N"))).FullName;
        string old=RuntimeSet.Home;
        try{
            RuntimeSet.Home=home;
            string[] drives={Path.GetPathRoot(home)};
            Competing(home,drives);
            StoreChecks(home);Recomp(home,drives);Gog(home,drives);EpicUpdates(home,drives);EpicRegistration(home);
            using(var me=Process.GetCurrentProcess()){
                Refuse(()=>GamePlay.CheckClientRunning(me.MainModule.FileName),"duplicate running game");
                GamePlay.CheckClientRunning(Path.Combine(home,Path.GetFileName(me.MainModule.FileName)));
            }
        }finally{RuntimeSet.Home=old;Directory.Delete(home,true);}
    }
}
