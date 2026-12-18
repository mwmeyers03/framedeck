using System;
using System.IO;
using System.Reflection;
using System.Linq;
using System.Xml.Linq;

static class ScalingTests {
    static void Check(bool ok,string why){if(!ok)throw new Exception("LSFG readiness: "+why);}
    static void ManualScaling(string home,Game scan,string file){
        int value;
        Check(FlowDialog.TargetValid("240",out value)&&value==240,"manual rate");
        foreach(var bad in new[]{"","0","29","601","1e2","240.5"," 240","-60"})
            Check(!FlowDialog.TargetValid(bad,out value),"target validation");
        var g=new Game{Root=scan.Root,Install=scan.Install,Name="Example online game",Library=scan.Library,AppId=scan.AppId,
            Info=new SteamInfo{Id=scan.AppId,Type="Game",Protected=true,Tags={1}},BrowseOnly=true};
        g.Inspect(true);
        Check(g.HasInputProxy&&Deck.LoaderHelp(g).Contains("dinput8.dll")&&g.SuggestedRenderer()==file,"proxy explained and renderer found");
        Check(g.CanSelectExternal&&!g.Info.Eligible,"external-only path");
        string settings=Path.Combine(home,"test-external.xml");
        File.WriteAllText(settings,"<Settings><GameProfiles><Profile><Title>Default</Title><FrameGeneration>Off</FrameGeneration><AutoScale>false</AutoScale><LSFG3Target>120</LSFG3Target><LSFG3Mode1>FIXED</LSFG3Mode1><ScalingType>Off</ScalingType></Profile></GameProfiles></Settings>");
        var before=File.ReadAllBytes(settings);
        var ls=new Lossless(settings);
        // No Save here. It checks for a real helper process. Inspect the in-memory candidate.
        g.OtherGenerator=true;
        try{ls.EditSelected(g,file,240);throw new Exception("Stacked generation");}catch(IOException){}
        g.OtherGenerator=false;
        try{ls.EditSelected(g,file+"-not-scanned",240);throw new Exception("Unknown renderer");}catch(IOException){}
        string late=Path.Combine(g.Root,"optiscaler.ini");
        File.WriteAllText(late,"existing");
        try{ls.EditSelected(g,file,240);throw new Exception("Late conflicting mod");}catch(IOException){}
        File.Delete(late);
        ls.EditSelected(g,file,240);
        string root=Directory.CreateDirectory(Path.Combine(home,"Second")).FullName;
        string next=Path.Combine(root,Path.GetFileName(file));
        File.Copy(file,next);
        var second=new Game{Root=root,AppId="99009",Name="Different game",Install=new SteamInstall{Root=root,Id="99009"},
            Info=new SteamInfo{Id="99009",Type="Game",Protected=true},BrowseOnly=true};
        second.Inspect(true);ls.EditSelected(second,next,240);
        Check(ls.OwnedTarget(second)==240&&ls.OwnedPath(second)==next,"same filename in separate titles");
        ls.Edit(second,next,0,true);
        Check(ls.OwnedPath(second)==null,"remove one profile");
        Check(ls.OwnedPath(g)==file&&ls.OwnedTarget(g)==240&&ls.Enabled(g),"adaptive exact path");
        g.ReadProfile(ls);
        Check(g.ManualScaling&&g.ReviewScaling&&Deck.Badge(g).Contains("240"),"manual start visible");
        Check(!ls.CanStart(g)&&!g.Info.Eligible&&File.ReadAllBytes(settings).SequenceEqual(before),"no unattended protected writes");
        Check(File.ReadAllText(Path.Combine(g.Root,"dinput8.dll"))=="unknown loader","loader unchanged");
        Console.WriteLine("PASS explicit external-only 240 FPS profile, loader preservation and no automatic protected launch");
    }
    internal static void Run(){
        var now=DateTime.UtcNow;
        var session=new ScalingSession();
        session.Wait(now,"check");
        Check(!session.Due(now)&&session.Due(now.AddSeconds(21)),"temporary failure retries");
        session.Sent(now);
        session.Observe(now.AddSeconds(29),false);
        Check(!session.Failed&&!session.Due(now.AddHours(1)),"one request");
        session.Observe(now.AddSeconds(31),false);
        Check(session.Failed&&!session.Due(now.AddHours(1)),"unconfirmed start");
        session.Observe(now.AddSeconds(32),true);
        session.Observe(now.AddMinutes(1),false);
        Check(!session.Failed&&!session.Due(now.AddHours(1)),"manual exit");
        session=new ScalingSession();session.Observe(now,true);
        Check(!session.Due(now),"existing app");
        string previous=RuntimeSet.Home,home=Path.Combine(Path.GetTempPath(),"fds-"+Guid.NewGuid().ToString("N").Substring(0,14));
        try{
            RuntimeSet.Home=home;
            Check(!ScalingApp.Enabled(home)&&ScalingApp.Uri=="steam://rungameid/993090","independent startup defaults off");
            ScalingApp.Set(home,true);
            Check(ScalingApp.Enabled(home),"standalone startup with no watch or game");
            ScalingApp.Set(home,false);
            Check(!ScalingApp.Enabled(home),"startup disabled");
            var invalid=Path.Combine(home,"open-lossless-at-start-v1.txt");
            File.WriteAllText(invalid,"true");
            Check(!ScalingApp.Enabled(home),"unknown format");
            ScalingApp.Set(home,false);
            Check(File.ReadAllText(invalid)=="true","unrecognized setting preserved");
            ScalingApp.Set(home,true);
            Check(ScalingApp.Enabled(home)&&File.ReadAllText(Directory.GetFiles(home,"*.bak").Single())=="true","recover interrupted startup setting with backup");
            ScalingApp.Set(home,false);
            Console.WriteLine("PASS standalone Lossless Scaling preference independent of GPU, library and game watch");
            string apps=Path.Combine(home,"steamapps"),root=Path.Combine(apps,@"common\Future"),exe=Path.Combine(root,"Future.exe");
            Directory.CreateDirectory(root);
            File.Copy(Assembly.GetExecutingAssembly().Location,exe);
            string manifest=Path.Combine(apps,"appmanifest_987654321.acf");
            DiscoveryTests.Manifest(manifest,"16");
            var entry=SteamInstall.Read(manifest);
            var g=new Game{Install=entry,Root=root,AppId=entry.Id,Library=entry.Library,Name=entry.Name,
                Info=new SteamInfo{Id=entry.Id,Type="Game"}};
            g.Info.Tags.Add(2);g.Info.LaunchFiles.Add("Future.exe");
            g.Inspect(true);
            string file=Path.Combine(home,"settings.xml");
            var profile=new XElement("Profile",new XElement("Title","FrameDeck "+entry.Id+" - "+entry.Name),
                new XElement("Path",exe),new XElement("FrameGeneration","LSFG3"),new XElement("LSFG3Mode1","ADAPTIVE"),
                new XElement("LSFG3Target","240"),new XElement("AutoScale",true));
            var defaults=new XElement("Profile",new XElement("AutoScale",false));
            var list=new XElement("GameProfiles",defaults,profile);
            var doc=new XDocument(new XElement("Settings",list));
            Func<bool> ready=delegate{doc.Save(file);g.ReadProfile(new Lossless(file));return g.Scaling!=null&&g.Scaling.Ready;};
            Check(ready()&&g.Exe==null&&g.Scaling.File==exe&&g.Scaling.Target==240,"Steam manifest without learned EXE");
            var first=g.Scaling;
            Check(Compare.MatchScaling(new[]{g},exe.ToUpperInvariant())==g&&Compare.MatchScaling(new[]{g,g},exe)==null&&
                Compare.MatchScaling(new[]{g},Path.Combine(home,"Future.exe"))==null,"full path and unambiguous game");
            var dup=new XElement(profile);dup.SetElementValue("Path","Future.exe");list.Add(dup);
            Check(!ready()&&g.ReviewScaling,"bare name conflict");dup.Remove();
            defaults.SetElementValue("AutoScale",true);Check(!ready(),"global Auto Scale");defaults.SetElementValue("AutoScale",false);
            profile.SetElementValue("LSFG3Target","601");Check(!ready(),"invalid target");
            profile.SetElementValue("LSFG3Target","144");Check(ready()&&!first.Same(g.Scaling),"target changed");
            profile.SetElementValue("LSFG3Target","240");
            string title=(string)profile.Element("Title");
            profile.SetElementValue("Title","My game");Check(!ready(),"foreign profile");profile.SetElementValue("Title",title);
            profile.SetElementValue("Path",Path.Combine(root,"Missing.exe"));Check(!ready(),"missing EXE");profile.SetElementValue("Path",exe);
            profile.SetElementValue("Path",Path.Combine(home,"Old","Future.exe"));Check(!ready()&&g.ReviewScaling&&new Lossless(file).Custom(g),"moved installation");
            profile.SetElementValue("Path",exe);
            g.Info.LaunchFiles[0]="Start.exe";Check(!ready()&&g.Scaling.NeedsProof,"launcher needs foreground proof");
            g.Info.LaunchFiles[0]="Future.exe";
            g.Info.Protected=true;Check(!ready(),"protected");g.Info.Protected=false;
            g.OtherGenerator=true;Check(!ready(),"competing generator");g.OtherGenerator=false;
            g.Ambiguous=true;Check(!ready(),"ambiguous game");g.Ambiguous=false;
            var proxy=Path.Combine(root,"version.dll");File.WriteAllText(proxy,"test");
            Check(!ready()&&g.Scaling.Issue.Contains("version.dll"),"late loader");File.Delete(proxy);
            var guard=Path.Combine(root,"EasyAntiCheat");Directory.CreateDirectory(guard);
            Check(!ready(),"late protection");Directory.Delete(guard);
            Check(ready()&&first.Same(g.Scaling),"restored setup");
            var unresolved=Path.Combine(root,"dinput8.dll");
            File.WriteAllText(unresolved,"unknown loader");
            Check(!ready()&&g.Scaling.Issue.Contains("dinput8.dll"),"unknown loader requires review");
            ManualScaling(home,g,exe);
            File.Delete(unresolved);
            var dbg=Path.Combine(root,"dbghelp.dll");
            File.Copy(exe,dbg);
            Check(!NvidiaFile.WindowsDebugHelper(dbg)&&!ready()&&g.Scaling.Issue.Contains("dbghelp.dll"),"unsigned proxy remains blocked");
            File.Delete(dbg);
            Check(!NvidiaFile.WindowsDebugHelper(exe),"unrelated file cannot qualify");
            File.AppendAllText(exe,"update");Check(ready()&&!first.Same(g.Scaling),"file change invalidates pending request");
            profile.SetElementValue("AutoScale",false);Check(!ready()&&g.Scaling==null&&g.External=="","disabled Auto Scale");
            // Epic folder fallback has no authoritative launch path. Only a
            // verified, existing rule can wait for the renderer to be observed.
            File.Copy(exe,Path.Combine(root,"Alternate.exe"));
            var item=OtherStores.Map(new LauncherEntry{Store="Epic",Name="Future",Root=root});
            profile.SetElementValue("AutoScale",true);profile.SetElementValue("Title","FrameDeck Epic - Future");
            doc.Save(file);
            var ls=new Lossless(file);
            Func<Game> inspect=()=>OtherStores.Inspect(Path.GetDirectoryName(root),item,ls);
            var epic=inspect();
            Check(epic.Exe==null&&epic.Scaling.NeedsProof&&!epic.Scaling.Ready,"ambiguous Epic waits for proof");
            item.Launcher.Exe=Path.Combine(root,"Alternate.exe");
            Check(inspect().ReviewScaling,"Epic manifest disagreement blocks observation");
            item.Launcher.Exe=null;
            epic.RememberRenderer(exe);
            var learned=inspect();
            Check(learned.Learned&&learned.Scaling.Ready&&!learned.EncoreReady&&!learned.Info.Eligible,"confirmed Epic target external only");
            File.AppendAllText(exe,"changed");
            Check(inspect().Scaling.NeedsProof,"changed Epic target requires new evidence");
            File.WriteAllText(proxy,"test");
            Check(inspect().ReviewScaling,"extra loader blocks Epic profile");
            File.Delete(proxy);
            item.Launcher.Exe=exe;
            var exact=inspect();
            exact.UnresolvedLoader=true;exact.ExternalTarget=false;exact.ReadProfile(ls);
            Check(exact.ReviewScaling,"exact manifest alone cannot override a loader block");
            Console.WriteLine("PASS LSFG startup, focus identity, conflicts, build changes, retry, timeout and manual exit");
        }finally{RuntimeSet.Home=previous;if(Directory.Exists(home))Directory.Delete(home,true);}
    }
}
