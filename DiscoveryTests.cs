using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;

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
            Manifest(manifest,"18");var next=watch.Snapshot(common);
            Check(watch.Changes(next).Count==0&&watch.Changes(next.Concat(next).ToList()).Count==0,"first observation and duplicates");
            Check(watch.Changes(next).Count==0&&watch.Changes(next).Single().Key!=game.Key,"two stable observations");
            var entry=next.Single();
            var g=new Game{AppId=entry.Id,Name=entry.Name,Root=root,Install=entry,SteamBase=home,Library=common};
            Reject(()=>game.RequireCurrent(g),"stale manifest");
            string exe=Path.Combine(root,"Future.exe");File.Copy(Assembly.GetExecutingAssembly().Location,exe);
            Cache(home,"Future.exe");
            g.Info=SteamInfo.Load(home,new HashSet<string>{entry.Id})[entry.Id];
            Check(g.Info.Eligible&&g.LaunchTarget()==exe,"new x64 title");InstallWatch.RequireEvidence(g);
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
