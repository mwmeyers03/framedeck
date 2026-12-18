using System;
using System.IO;
using System.Reflection;
using System.Linq;
using System.Xml.Linq;

static class ScalingTests {
    static void Check(bool ok,string why){if(!ok)throw new Exception("LSFG readiness: "+why);}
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
