using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;

// No launcher discovery, registry reads, process starts or real game metadata.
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
        File.WriteAllText(manifest,"{\"start\":{\"program\":[\"Game/Render.exe\"],\"args\":[\"--untrusted\"]}}");
        Func<LauncherIndex.Index> read=delegate{
            var item=new LauncherIndex.Index(drives);
            item.Recomp(library,null,id);return item;
        };
        var index=read();
        var g=Snapshot(index);
        string route=GamePlay.Route(g);
        Check(route!=null&&LaunchPadApps.Picker(g)==null&&index.MatchesPlay(g),"ready RecompLauncher entry");
        Check(FrameSeries.CaptureRenderer(g)==renderer,"capture uses manifest renderer, not shortcut or setup");
        var command=LaunchPadApps.GameCommand(g,route,"RecompLauncher",launcher,drives);
        Check(command.FileName==launcher&&!command.UseShellExecute&&command.WorkingDirectory==home&&
              command.Arguments=="--play "+id,"pass only the title ID to RecompLauncher");
        Refuse(()=>LaunchPadApps.GameCommand(g,route,"RecompLauncher",renderer,drives),"renderer as launcher");
        Refuse(()=>LaunchPadApps.GameCommand(g,route,"RecompLauncher",null,drives),"missing shortcut");
        Refuse(()=>LaunchPadApps.GameCommand(g,route,"RecompLauncher",launcher,new string[0]),"unselected drive");
        foreach(string value in new[]{"--install","escape/1","game 2","abc\n","b&c","a-game_1.2\" --setup"}){
            g.Launcher.Id=value;
            Check(GamePlay.Route(g)==null,"invalid RecompLauncher ID");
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
        Refuse(()=>LaunchPadApps.GameCommand(g,route,"RecompLauncher",Path.Combine(home,"RecompLauncher.exe"),drives),"wrong client");
        File.WriteAllText(path,source.Replace("rootGameId","other"));
        Check(!LauncherIndex.Index.GogCurrent(g),"DLC or unrelated product");
        foreach(var bad in new[]{"0","1\" /command=other","/other","12\n","１２","123/4"}){
            g.Launcher.Id=bad;
            Check(GamePlay.Route(g)==null&&LaunchPadApps.Picker(g)=="GOG Galaxy","invalid GOG ID");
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
        var index=new LauncherIndex.Index(drives);index.EpicLibrary(epic);
        var a=index.Results().Single();
        var game=OtherStores.Inspect(null,OtherStores.Map(a),null,true);
        Deck.SnapshotMod(game);
        Check(game.Blocked&&game.CanSelectExternal&&game.SuggestedRenderer()==main&&game.RendererOptions().Length==1,"protected game selects renderer only");
        Check(AdaptiveCoverage.Renderer(game)==main,"external coverage avoids launchers and services");
        Check(FrameSeries.CaptureRenderer(game)==main&&!PlaySession.Observable(game),"protected CSV renderer only, no automatic observation");
        Check(GamePlay.Route(game)=="com.epicgames.launcher://apps/Fortnite?action=launch&silent=true"&&
            LauncherIndex.Index.CurrentEpicLibrary(a,epic),"EGL v2 latest complete entry");
        File.AppendAllLines(log,new[]{pending});
        Check(!LauncherIndex.Index.CurrentEpicLibrary(a,epic),"pending blocks existing Play");
        File.AppendAllLines(log,new[]{row.Replace("\"version\":\"1\"","\"version\":\"2\"")});
        Check(!LauncherIndex.Index.CurrentEpicLibrary(a,epic),"changed build blocks stale launch");
        var listing=new Game{Deferred=true,RecompListing=true};
        Check(GamePlay.Route(listing)==null&&LaunchPadApps.Picker(listing)=="RecompLauncher","shared listing opens client only");
        Console.WriteLine("PASS Epic v2 update log, DLC, protected renderer selection and launcher-only shared locations");
    }
    internal static void Run(){
        string home=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"fd-play-"+Guid.NewGuid().ToString("N"))).FullName;
        string old=RuntimeSet.Home;
        try{
            RuntimeSet.Home=home;
            string[] drives={Path.GetPathRoot(home)};
            Recomp(home,drives);Gog(home,drives);EpicUpdates(home,drives);
            using(var me=Process.GetCurrentProcess()){
                Refuse(()=>GamePlay.CheckClientRunning(me.MainModule.FileName),"duplicate running game");
                GamePlay.CheckClientRunning(Path.Combine(home,Path.GetFileName(me.MainModule.FileName)));
            }
        }finally{RuntimeSet.Home=old;Directory.Delete(home,true);}
    }
}
