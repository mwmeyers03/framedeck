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
    static void FolderInventory(string home){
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
        Directory.Delete(root,true);game.Inspect(true);
        Check(game.Incomplete&&!game.FoundFG&&!game.OtherGenerator,"vanished folder must retire scan evidence");
        Console.WriteLine("PASS Unicode game paths, mixed-case plugins, shipping binary, generator conflict, protection and removal");
    }
    static void IndexedMetadata(string home){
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
            g.AutoScaleScope=true;
            Check(!ls.MatchesHint(g,new ScalingLink{File=exe,Target=240,ExternalOnly=true}),"foreground hint cannot override saved FG");
            g.AutoScaleScope=false;
            Reject(()=>ls.Edit(g,exe,240,false,true),"LSFG write while DLSS FG is on");
            ls.Edit(g,exe,0,true);
            Check(ls.OwnedPath(g)==null&&!ls.Saved,"removing a conflicting profile is still possible");
            Hardware.Current=Hardware.Classify("AMD Radeon RX 7900 XT");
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
            File.AppendAllText(user,"bUseFSR3FrameGeneration=True\nDLSS=Off\n");
            Reject(()=>GameFrameSettings.RequireExternalClear(g),"competing generator after disabled upscaling");
            g.Info.Protected=true;
            Check(!watch.Revisit(home,g)&&!GameFrameSettings.Known(g),"protected game untouched");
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
            FolderInventory(home);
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
            Manifest(manifest,"18","1028");Reject(()=>entry.RequireCurrent(g),"install resumed");
            InstallWatch.Disable(home);
            Console.WriteLine("PASS Steam watch, offline identity, stable builds, signatures, orphan recovery, pauses and drive exclusions");
        }finally{
            RuntimeSet.Home=old;
            if(Path.GetDirectoryName(home).TrimEnd('\\')==Path.GetTempPath().TrimEnd('\\')&&Path.GetFileName(home).StartsWith("FrameDeck-"))Directory.Delete(home,true);
        }
    }
}
