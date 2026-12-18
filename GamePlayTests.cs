using System;
using System.IO;

static class GamePlayTests {
    static void Check(bool ok,string name){if(!ok)throw new Exception("Play: "+name);}
    internal static void Run(){
        var home=Path.Combine(Path.GetTempPath(),"FrameDeck-"+Guid.NewGuid().ToString("N"));
        var root=Path.Combine(home,@"steamapps\common\Future");
        Directory.CreateDirectory(root);
        try{
            var file=Path.Combine(home,@"steamapps\appmanifest_987654321.acf");
            DiscoveryTests.Manifest(file,"1");
            var install=SteamInstall.Read(file);
            var game=new Game{AppId=install.Id,Install=install,Root=root,Blocked=true};
            Check(GamePlay.Verify(game)=="steam://rungameid/987654321","store route independent of mod eligibility");
            game.HasEncore=true;Check(GamePlay.Route(game)==null,"unsafe modified game");
            game.HasEncore=false;game.ListedManaged=true;Check(GamePlay.Route(game)==null,"invalid managed profile");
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
            Console.WriteLine("PASS Steam, Epic and Ubisoft Play requests and changed-install guards");
        }finally{Directory.Delete(home,true);}
    }
}
