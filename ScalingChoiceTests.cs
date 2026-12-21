using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;

static class ScalingChoiceTests {
    static void Check(bool ok,string label){if(!ok)throw new Exception("Manual LSFG: "+label);}
    static void Reject(Action call,string label){
        try{call();}catch(IOException){return;}
        throw new Exception("Allowed "+label);
    }
    internal static void Run(string home,Game g,string file,string exe){
        var now=DateTime.UtcNow;
        var auto=new ScalingLink{ExternalOnly=true,File=exe,Target=240};
        var closed=new ScalingSession{Running=true};
        Check(ScalingStatus.Describe(auto,"Paused",false,null,now).Warning&&
            ScalingStatus.Describe(auto,"Paused",true,null,now).Detail.Contains("still run"),"open helper and permission stay independent");
        Check(ScalingStatus.Describe(auto,"",false,closed,now).Title.Contains("Closed")&&
            ScalingStatus.Describe(auto,"",false,new ScalingSession{Failed=true},now).Warning,"closed and failed session");
        Check(ScalingStatus.Describe(auto,"",false,null,now).Title.Contains("Ready")&&
            ScalingStatus.Describe(auto,"",true,null,now).Detail.Contains("overlay"),"focus readiness and output check");
        var ls=new Lossless(file);
        var watch=new InstallWatch{Drives=new[]{Path.GetPathRoot(g.Root)}};
        string marker=Path.Combine(home,"skip-"+g.AppId+".txt");
        var link=g.Scaling;
        Check(link.Ready&&!AutoInstall.Held(home,g),"clean fixture");
        Check(AutoInstall.CanKeep(home,g),"offer existing profile");
        var before=File.ReadAllBytes(file);
        Check(RefreshGate.Enabled(home)&&RefreshGate.Eligible(g,link,ScalingChoice.Auto),"automatic above-refresh policy");
        RefreshGate.Toggle(home);Check(!RefreshGate.Enabled(home),"opt out of sampling");
        RefreshGate.Toggle(home);Check(RefreshGate.Enabled(home),"restore automatic sampling");
        Check(!RefreshGate.Eligible(g,link,ScalingChoice.PreferExternal)&&!RefreshGate.Eligible(g,link,ScalingChoice.Paused)&&
            !RefreshGate.Eligible(g,auto,ScalingChoice.Auto),"keep and holds bypass measurement");
        g.Info.Protected=true;
        Check(!RefreshGate.Eligible(g,link,ScalingChoice.Auto),"no protected sampling");
        g.Info.Protected=false;
        g.Info.Tags.Add(1);
        Check(!RefreshGate.Eligible(g,link,ScalingChoice.Auto),"no multiplayer sampling");
        g.Info.Tags.Remove(1);
        Check(RefreshGate.Rate(240,0,850,.5)==1700&&RefreshGate.Rate(240,0,120,.5)==0&&
            RefreshGate.Rate(240,0,30,.5)==0&&RefreshGate.Rate(50,0,30,.5)==0&&
            RefreshGate.Rate(0,0,180,.5)==0&&RefreshGate.Rate(144,32,30,.5)==0&&
            RefreshGate.Rate(144,0,300,1.8)==0&&RefreshGate.Rate(144,0,0,.5)==0,"cap, boundary, stalls, reset and missing data");
        Func<uint[],int> probe=values=>{
            int i=0;return RefreshGate.Check(240,()=>values[i],()=>i++,()=>i*.5);
        };
        Check(probe(new uint[]{0,30})==0&&probe(new uint[]{0,234,264})==0&&
            probe(new uint[]{0,180,356})==352,"two consecutive high readings required, quick low exit");
        var sample=new RefreshGate.Sample(new DisplayTarget("screen","GPU",1920,1080,240),352);
        var active=new ScalingSession();
        active.DeferStart(now,sample);
        Check(!active.Consumed&&!active.Due(now.AddSeconds(2))&&active.Due(now.AddSeconds(5))&&
            ScalingStatus.Describe(link,"",false,active,now).Title.Contains("Native")&&
            !ScalingStatus.Describe(link,"",true,active,now).Title.Contains("Native"),"native recheck and warm helper");
        var expiredRefresh=ScalingStatus.Describe(link,"",false,active,now.AddSeconds(4));
        Check(!active.AboveCurrent(now.AddTicks(-1))&&active.AboveCurrent(now.AddSeconds(3))&&
            expiredRefresh.Title.Contains("expired")&&!expiredRefresh.Detail.Contains(sample.Rate.ToString())&&
            !active.AboveCurrent(now.AddMinutes(2)),"above-refresh observations expire without reusing old rates");
        active.Sent(now.AddSeconds(5),true);
        Check(active.Above==null&&!active.Due(now.AddSeconds(40)),"drop returns to normal one-shot start");
        Console.WriteLine("PASS refresh policy, high rate, 60 cap, unknown, protected, override, recheck and recovery");
        var stale=ScalingReview.Native(home,g,new Lossless(file));
        Check(stale.Description.Contains("Preview only")&&stale.Description.Contains("before saving"),
            "review explains final validation");
        Check(stale.Description.Contains("Prefer native")&&stale.Description.Contains(exe),"native preview");
        AutoInstall.Hold(home,g,true);
        Reject(stale.ApplyNative,"late user edit after native preview");
        Check(File.ReadAllBytes(file).SequenceEqual(before)&&AutoInstall.Held(home,g),"manual edit survives");
        AutoInstall.Hold(home,g,false);
        stale=ScalingReview.Native(home,g,new Lossless(file));
        File.AppendAllText(file," ");
        Reject(stale.ApplyNative,"late rule edit after native preview");
        Check(!AutoInstall.Held(home,g)&&File.ReadAllBytes(file).Length==before.Length+1,"new rule survives");
        File.WriteAllBytes(file,before);
        ScalingReview.Native(home,g,new Lossless(file)).ApplyNative();
        Check(AutoInstall.Choice(home,g,exe)==ScalingChoice.PreferGame&&!new Lossless(file).Enabled(g)&&
            !AutoInstall.AllowsFocus(home,g,link),"native blocks setup and removes only the rule");
        AutoInstall.PrepareResume(home,g)();
        File.WriteAllBytes(file,before);
        Console.WriteLine("PASS native override, resume, newer rule and newer user choice conflicts");
        File.SetAttributes(file,FileAttributes.ReadOnly);
        try{AutoInstall.Keep(home,g,ls);}
        finally{File.SetAttributes(file,FileAttributes.Normal);}
        Check(!AutoInstall.CanKeep(home,g)&&AutoInstall.Choice(home,g,exe)==ScalingChoice.PreferExternal&&
            File.ReadAllBytes(file).SequenceEqual(before),"pin an existing rule without XML changes");
        Reject(()=>AutoInstall.Keep(home,g,ls),"overwriting preference");
        AutoInstall.Hold(home,g,false);
        File.AppendAllText(file," ");
        Reject(()=>AutoInstall.Keep(home,g,ls),"stale settings");
        File.WriteAllBytes(file,before);
        Check(!File.Exists(marker),"stale settings do not pin");
        Console.WriteLine("PASS keep existing LSFG without a helper restart or XML writes, stale snapshot and hold safeguards");
        Check(AutoInstall.CanUseGame(g),"game control override available");
        ls=new Lossless(file);ls.Edit(g,exe,0,true);
        AutoInstall.SaveManual(home,g,ls,exe,true,delegate{},true);
        Check(AutoInstall.Choice(home,g,null)==ScalingChoice.PreferGame&&!AutoInstall.AllowsScaling(home,g,exe)&&
            AutoInstall.Held(home,g),"in-game preference excludes both automated routes");
        AutoInstall.Hold(home,g,false);
        ls=new Lossless(file);
        Action fail=delegate{throw new IOException("simulated XML write failure");};
        Action commit=delegate{
            Check(AutoInstall.Held(home,g)&&!AutoInstall.AllowsFocus(home,g,link),"plain pause during commit");
        };
        Reject(()=>AutoInstall.SaveManual(home,g,ls,exe,false,fail),"failed first save");
        Check(!File.Exists(marker),"failure restores automatic choice");
        AutoInstall.Hold(home,g,true);
        var paused=File.ReadAllBytes(marker);
        Check(!AutoInstall.AllowsFocus(home,g,link)&&!AdaptiveCoverage.Scope(home,watch,g,ls),"old removal hold");
        Reject(()=>AutoInstall.SaveManual(home,g,ls,exe,false,fail),"failed save over pause");
        Check(paused.SequenceEqual(File.ReadAllBytes(marker)),"original hold preserved");
        AutoInstall.SaveManual(home,g,ls,exe,false,commit);
        var saved=File.ReadAllBytes(marker);
        Check(AutoInstall.Held(home,g)&&AutoInstall.Choice(home,g,exe)==ScalingChoice.PreferExternal&&
            AutoInstall.AllowsFocus(home,g,link)&&AdaptiveCoverage.Scope(home,watch,g,ls),"exact held game may request helper");
        Check(!File.ReadAllText(marker).Contains(g.Root),"no raw install path recorded");
        Check(!AdaptiveCoverage.Scope(home,new InstallWatch{Drives=new string[0]},g,ls),"excluded drive");
        g.EncoreReady=true;
        Check(Router.Choose(home,g,ls)==Route.Keep&&Router.Choose(home,g,null)==Route.Keep,"hold prevents rerouting with and without helper");
        g.EncoreReady=false;
        string build=g.Install.Build;
        g.Install.Build="updated";
        Check(AutoInstall.AllowsFocus(home,g,link),"same game updated");
        g.Install.Build=build;
        var install=g.Install;
        g.Install=null;g.QueuedForScaling=install;g.AutoScaleScope=true;
        Check(!watch.Includes(g)&&watch.Includes(g,true),"queued install has no ordinary watch permission");
        g.ReadProfile(ls);
        Check(g.Scaling.ExternalOnly&&AutoInstall.AllowsFocus(home,g,g.Scaling)&&
            !AutoInstall.AllowsObservation(home,g,exe),"queued install retains external hint only");
        g.Install=install;g.QueuedForScaling=null;
        g.Info.Protected=true;
        g.ReadProfile(ls);
        Check(g.Scaling.ExternalOnly&&!g.Scaling.Ready&&AutoInstall.AllowsFocus(home,g,g.Scaling)&&
            !AutoInstall.AllowsObservation(home,g,exe),"protected hint only");
        g.Info.Protected=false;g.AutoScaleScope=false;
        g.Info.LaunchFiles[0]="Launcher.exe";g.ReadProfile(ls);
        Check(g.Scaling.NeedsProof&&AutoInstall.AllowsObservation(home,g,exe)&&
            !AutoInstall.AllowsObservation(home,g,Path.Combine(g.Root,"Else.exe")),"only bound renderer may earn proof");
        Check(AutoInstall.CurrentObservation(home,g,exe,ls)&&!AutoInstall.CurrentObservation(home,g,exe,null),"current proof requires a saved profile");
        var changed=new Lossless(file);changed.Edit(g,exe,0,true);
        Check(!AutoInstall.CurrentObservation(home,g,exe,changed),"rule removed while sampling");
        g.Info.LaunchFiles[0]=Path.GetFileName(exe);g.ReadProfile(ls);
        Check(!AutoInstall.AllowsObservation(home,g,exe),"no unrequested renderer learning");
        Console.WriteLine("PASS manual LSFG preference across auto scans, updates, watched drives, protected hints and renderer proof");

        string renamed=Path.Combine(g.Root,"Renamed.exe");
        File.Copy(exe,renamed);
        try{
            g.Inspect(true);
            Check(g.ScannedBinary(renamed)!=null&&AutoInstall.Choice(home,g,renamed)==ScalingChoice.PathChanged&&
                !AutoInstall.AllowsFocus(home,g,new ScalingLink{File=renamed,Target=240}),"different scanned binary");
            Reject(()=>AutoInstall.SaveManual(home,g,ls,renamed,false,commit),"wrong executable");
            var old=install.Launcher;
            install.Launcher=new LauncherEntry{Store="GOG",Id="different"};
            Check(!AutoInstall.AllowsFocus(home,g,link)&&!watch.Includes(g),"different storefront");
            watch.Other=true;
            Check(watch.Includes(g)&&!AutoInstall.AllowsFocus(home,g,link),"store scope does not override preference");
            watch.Other=false;
            install.Launcher=old;
            g.Ambiguous=true;
            Check(!AutoInstall.AllowsFocus(home,g,link),"ambiguous game");
            g.Ambiguous=false;
            string path=install.Root;
            install.Root=Path.Combine(home,"Moved");
            Check(!AutoInstall.AllowsFocus(home,g,link),"changed installation");
            install.Root=path;
        }finally{File.Delete(renamed);}
        g.Inspect(true);g.ReadProfile(ls);
        Check(g.Scaling.Ready&&AutoInstall.AllowsFocus(home,g,g.Scaling),"original game unaffected");
        var data=XDocument.Load(file);
        var rule=data.Descendants("Profile").Last();
        rule.SetElementValue("AutoScale",false);
        string disabled=Path.Combine(home,"choice-off.xml");data.Save(disabled);
        var off=new Lossless(disabled);g.ReadProfile(off);
        Check(!AutoInstall.AllowsFocus(home,g,g.Scaling),"disabled rule");
        Reject(()=>AutoInstall.SaveManual(home,g,off,exe,false,commit),"disabled preference");
        g.ReadProfile(ls);
        var removed=new Lossless(file);removed.Edit(g,exe,0,true);
        Reject(()=>AutoInstall.SaveManual(home,g,removed,exe,true,fail),"failed removal");
        Check(File.ReadAllBytes(marker).SequenceEqual(saved),"failed removal preserves exact preference");
        AutoInstall.SaveManual(home,g,removed,exe,true,commit);
        Check(AutoInstall.Held(home,g)&&!AutoInstall.AllowsFocus(home,g,g.Scaling),"removal revokes focus immediately");
        File.WriteAllText(marker,"FrameDeck / Keep LSFG v1\nshort");
        Check(AutoInstall.Held(home,g)&&!AutoInstall.AllowsFocus(home,g,link),"truncated choice");
        using(var locked=File.Open(marker,FileMode.Open,FileAccess.Read,FileShare.None)){
            Check(AutoInstall.Held(home,g)&&!AutoInstall.AllowsFocus(home,g,link),"locked preference");
        }
        File.WriteAllText(marker,new string('x',1025));
        Check(AutoInstall.Held(home,g)&&!AutoInstall.AllowsFocus(home,g,link),"oversized preference");
        AutoInstall.Hold(home,g,true);
        Check(AutoInstall.Held(home,g),"damaged hold does not block mod removal");
        AutoInstall.Hold(home,g,false);
        string backup=Directory.GetFiles(home,Path.GetFileName(marker)+".*.bak").Single();
        Check(!File.Exists(marker)&&File.ReadAllText(backup)==new string('x',1025),"reset preserves oversized preference");
        foreach(bool error in new[]{false,true}){
            Reject(()=>AutoInstall.SaveManual(home,g,ls,exe,false,delegate{
                AutoInstall.Hold(home,g,true);
                if(error)throw new IOException("simulated late XML failure");
            }),"overwriting a concurrent hold");
            Check(File.ReadAllBytes(marker).SequenceEqual(paused),"concurrent pause retained");
            AutoInstall.Hold(home,g,false);
        }
        Console.WriteLine("PASS concurrent pause wins, oversized hold recovery and stale learned-renderer prevention");
        File.WriteAllBytes(marker,saved);
        AutoInstall.Hold(home,g,false);
        Check(!AutoInstall.Held(home,g)&&AutoInstall.Choice(home,g,exe)==ScalingChoice.Auto,"resume auto");
        Console.WriteLine("PASS preference isolation, stale and invalid filters, removal, rollback, legacy pause and resume");
    }
}
