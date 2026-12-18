using System;
using System.IO;

static class GamePlayTests {
    static void Check(bool ok,string name){if(!ok)throw new Exception("Play: "+name);}
    internal static void Run(){
        var home=Path.Combine(Path.GetTempPath(),"FrameDeck-"+Guid.NewGuid().ToString("N"));
        var root=Path.Combine(home,@"steamapps\common\Future");
        Directory.CreateDirectory(root);
        var before=Hardware.Current;
        string oldHome=RuntimeSet.Home;
        try{
            RuntimeSet.Home=home;
            var interrupted=Path.Combine(home,@"steamapps\appmanifest_2272250.acf");
            DiscoveryTests.Manifest(interrupted,"1");
            File.WriteAllText(interrupted,File.ReadAllText(interrupted).Replace("987654321","2272250"));
            var partial=new Game{AppId="2272250",Install=SteamInstall.Read(interrupted),Root=root,Info=new SteamInfo{Id="2272250",Type="Game"},
                Exe=Path.Combine(root,@"FMF2\Binaries\Win64\FMF2-Win64-Shipping.exe"),Dir=Path.Combine(root,@"FMF2\Binaries\Win64"),
                Plugin=Path.Combine(root,@"FMF2\Plugins\Streamline\Binaries\ThirdParty\Win64")};
            Check(GamePlay.Verify(partial)!=null,"complete runtime");
            var marker=Path.Combine(Directory.CreateDirectory(RuntimeSet.Backup(partial)).FullName,"active.txt");
            File.WriteAllText(marker,"fixture");
            try{GamePlay.Verify(partial);throw new Exception("Unfinished runtime accepted");}
            catch(IOException ex){Check(ex.Message.Contains("Restore originals"),"runtime recovery guidance");}
            File.Delete(marker);
            Check(GamePlay.Verify(partial)!=null,"restored runtime");
            var file=Path.Combine(home,@"steamapps\appmanifest_987654321.acf");
            DiscoveryTests.Manifest(file,"1");
            var install=SteamInstall.Read(file);
            var game=new Game{AppId=install.Id,Install=install,Root=root,Blocked=true};
            Check(GamePlay.Verify(game)=="steam://rungameid/987654321","store route independent of mod eligibility");
            game.HasEncore=true;Check(GamePlay.Route(game)==null,"unsafe modified game");
            game.HasEncore=false;game.ListedManaged=true;Check(GamePlay.Route(game)==null,"invalid managed profile");
            game.Blocked=false;game.Info.Type="Game";game.Info.Id=game.AppId;game.Info.Tags.Add(2);game.Info.OfflineEvidence=true;
            var legacy=Hardware.Classify("NVIDIA GeForce RTX 3080");
            foreach(var gpu in new[]{legacy,Hardware.Classify("NVIDIA GeForce RTX 5060"),Hardware.Classify("AMD Radeon RX 7800 XT"),
                Hardware.Classify(),Hardware.Classify(legacy.Name,"Intel UHD Graphics")}){
                Hardware.Current=gpu;
                game.Current=-2;
                Check(GamePlay.Route(game)==null,"interrupted benchmark requires restore");
                game.Current=2;game.CanChange=true;
                Check((GamePlay.Route(game)!=null)==gpu.Legacy,"SM86 after GPU change");
                game.Current=0;game.CanChange=game.ListedManaged=false;game.HasEncore=true;
                Check((GamePlay.Route(game)!=null)==gpu.Legacy&&Deck.UsableEncore(game)==gpu.Legacy,"Encore after GPU change");
                Check(gpu.Legacy||Deck.Badge(game)=="Review mod","explain missing Play action");
                game.HasEncore=false;Check(GamePlay.Route(game)!=null,"unmodified game unaffected");
                game.ListedManaged=true;
            }
            Hardware.Current=legacy;
            game.ListedManaged=false;game.Deferred=true;Check(GamePlay.Route(game)==null,"deferred");
            game.Deferred=false;game.Ambiguous=true;Check(GamePlay.Route(game)==null,"ambiguous");
            game.Ambiguous=false;game.Info.Type="Tool";Check(GamePlay.Route(game)==null,"tool");
            game.Info.Type="Demo";
            DiscoveryTests.Manifest(file,"2","6");
            try{GamePlay.Verify(game);throw new Exception("Incomplete Steam update accepted");}catch(IOException){}
            foreach(string bad in new[]{"0","002","4294967296","123\n","１２３","123/0","123?x","1:2"}){
                game.AppId=install.Id=bad;Check(GamePlay.Route(game)==null,"invalid Steam ID");
            }
            var entry=new LauncherEntry{Store="Ubisoft",Id="565",Name="Example",Root=root};
            game.Install=OtherStores.Map(entry);game.AppId=game.Install.Id;
            Check(GamePlay.Route(game)=="uplay://launch/565/0","native Ubisoft ID");
            entry.Id="565/1";Check(GamePlay.Route(game)==null,"extra Ubisoft argument");
            entry.Store="Epic";entry.Id="Example_01";
            Check(GamePlay.Route(game)=="com.epicgames.launcher://apps/Example_01?action=launch&silent=true","Epic artifact");
            var folder=Directory.CreateDirectory(Path.Combine(home,"Manifests")).FullName;
            var manifest=Path.Combine(folder,"sample.item");
            entry.Build="1";
            string json="{\"AppName\":\"Example_01\",\"InstallLocation\":\""+root.Replace('\\','/')+"\",\"AppVersionString\":\"1\",\"bIsIncompleteInstall\":false}";
            File.WriteAllText(manifest,json);
            Check(LauncherIndex.Index.EpicCurrent(entry,folder),"current Epic installation");
            File.WriteAllText(manifest,json.Replace("false","true"));
            Check(!LauncherIndex.Index.EpicCurrent(entry,folder),"partial Epic installation");
            foreach(string bad in new[]{null,"../escape","app%3Avalue","app&arg","app?arg","app arg","app\n","app#arg"}){
                entry.Id=bad;Check(GamePlay.Route(game)==null,"invalid Epic ID");
            }
            entry.Store="Local";entry.Id="123";
            Check(GamePlay.Route(game)==null,"synthetic ID cannot cross stores");
            Check(LaunchPadApps.Picker(game)==null,"no arbitrary picker");
            game.Info.Id=game.AppId;
            entry.Store="GOG";
            Check(LaunchPadApps.Picker(game)=="GOG Galaxy","GOG game opens store picker");
            entry.Store="RecompLauncher";
            Check(LaunchPadApps.Picker(game)=="RecompLauncher","RecompLauncher game opens picker");
            game.HasEncore=true;
            Check(LaunchPadApps.Picker(game)==null,"no picker for a modified game");
            game.HasEncore=false;entry.Store="Epic";
            Check(LaunchPadApps.Picker(game)==null&&GamePlay.Route(game)!=null,"prefer direct play");
            entry.Id=null;
            Check(LaunchPadApps.Picker(game)=="Epic Games","Epic without ID opens picker");
            game.Incomplete=true;Check(LaunchPadApps.Picker(game)==null,"skip incomplete record");
            Check(Deck.SearchMatches("Open Switch Home Menu","open switch")&&Deck.SearchMatches("Open RecompLauncher","open recomp"),"find app actions");
            Console.WriteLine("PASS launcher pickers, direct Play precedence and keyboard search");
            Console.WriteLine("PASS Steam, Epic and Ubisoft Play requests and changed-install guards");
        }finally{Hardware.Current=before;RuntimeSet.Home=oldHome;Directory.Delete(home,true);}
    }
}
