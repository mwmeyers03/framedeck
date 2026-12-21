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
        run.PlayCallback(1,System.Diagnostics.Stopwatch.GetTimestamp());
        var detail=run.Details;
        run.PlayCallback(1,System.Diagnostics.Stopwatch.GetTimestamp());
        Check(run.Details==detail&&detail.Contains("App entry to Play UI callback")&&detail.Contains("Display time"),
            "single labeled callback boundary");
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
