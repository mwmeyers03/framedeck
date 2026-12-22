using System;
using System.IO;
using System.Reflection;
using System.Linq;
using System.Xml.Linq;

static class ScalingTests {
    static void Check(bool ok,string why){if(!ok)throw new Exception("LSFG readiness: "+why);}
    static void ManualScaling(string home,Game scan,string file){
        var open=ScalingStatus.Describe(null,"",true,null,DateTime.UtcNow);
        Check(open.Title=="Lossless Scaling is open"&&open.Detail.Contains("FPS overlay")&&
            open.Detail.Contains("unscale once")&&!open.Detail.Contains("verified"),"opening the helper cannot prove active capture");
        Check(!ScalingStatus.Describe(null,"Manual choice",true,null,DateTime.UtcNow).Detail.Contains("unscale once"),
            "no re-entry suggestion on a held profile");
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
        using(var writer=new FileStream(settings,FileMode.Open,FileAccess.Write,FileShare.ReadWrite|FileShare.Delete)){
            Check(Lossless.Snapshot(settings).SequenceEqual(before)&&new Lossless(settings)!=null,"profile read allows concurrent writer");
        }
        string saving=Path.Combine(home,"saving.xml");File.WriteAllBytes(saving,new byte[0]);
        try{Lossless.Snapshot(saving);throw new Exception("empty snapshot");}catch(IOException){}
        Console.WriteLine("PASS shared profile reads during Lossless Scaling writes and incomplete save handling");
        Check(!AdaptiveCoverage.Enabled(home),"separate opt-in required");
        AdaptiveCoverage.Set(home,true);
        Check(AdaptiveCoverage.Enabled(home)&&!ScalingApp.Enabled(home),"external coverage is independent");
        AdaptiveCoverage.Set(home,false);
        Check(!AdaptiveCoverage.Enabled(home),"disable coverage");
        var ls=new Lossless(settings);
        var legacy=Hardware.Classify("NVIDIA GeForce RTX 3080");
        Check(Lossless.FilterMatches("\"Future.exe\"",file)&&Lossless.FilterMatches("Other.exe;Fu?ur*.exe",file)&&
            !Lossless.FilterMatches(Path.Combine(home,"Other","Future.exe"),file),"quoted and wildcard filter overlap");
        g.AutoScaleScope=true;
        Check(AdaptiveCoverage.Candidate(home,g,legacy,ls)==null,"library-only game excluded");
        g.BrowseOnly=false;
        Check(AdaptiveCoverage.Candidate(home,g,legacy,ls)==null,"unknown loader excluded from unattended creation");
        g.AutoScaleScope=false;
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
        // Use a disposable XML copy. No helper process or live settings.
        var isolated=Path.Combine(home,"helper-contention.xml");
        File.WriteAllBytes(isolated,before);
        var pending=new Lossless(isolated);
        pending.EditSelected(g,file,240);
        try{
            Lossless.FixtureHelperOpen=true;
            try{Lossless.RequireProfileIdle();throw new Exception("open helper ignored");}
            catch(IOException ex){Check(ex.Message.Contains("tray"),"actionable helper hold");}
            try{pending.Save();throw new Exception("edited with helper running");}
            catch(IOException ex){Check(ex.Message.Contains("tray"),"save respects helper");}
            Check(File.ReadAllBytes(isolated).SequenceEqual(before),"existing session untouched");
            Lossless.FixtureHelperOpen=false;
            bool rechecked=false;
            try{
                pending.Save(delegate{rechecked=true;Lossless.FixtureHelperOpen=true;});
                throw new Exception("helper opened at commit");
            }catch(IOException ex){Check(rechecked&&ex.Message.Contains("tray"),"late helper refused");}
            Check(File.ReadAllBytes(isolated).SequenceEqual(before),"late start preserved profile");
            Lossless.FixtureHelperOpen=false;
            pending.Save();
            Check(new Lossless(isolated).OwnedTarget(g)==240,"retry after helper exit");
            var applied=File.ReadAllBytes(isolated);
            Lossless.FixtureHelperOpen=true;
            try{pending.RevertLastSave();throw new Exception("undo while helper running");}
            catch(IOException ex){Check(ex.Message.Contains("tray"),"undo respects helper");}
            Lossless.FixtureHelperOpen=false;
            rechecked=false;
            try{
                pending.RevertLastSave(delegate{rechecked=true;Lossless.FixtureHelperOpen=true;});
                throw new Exception("helper opened during undo");
            }catch(IOException ex){Check(rechecked&&ex.Message.Contains("tray"),"late helper at undo");}
            Check(pending.Saved&&File.ReadAllBytes(isolated).SequenceEqual(applied),"preserved undo receipt");
            Lossless.FixtureHelperOpen=false;
            pending.RevertLastSave();
            Check(!pending.Saved&&File.ReadAllBytes(isolated).SequenceEqual(before),"exact undo after exit");
        }finally{Lossless.FixtureHelperOpen=false;}
        Console.WriteLine("PASS Helper already open, appeared at save or undo, retry and exact recovery after idle");
        string root=Directory.CreateDirectory(Path.Combine(home,"Second")).FullName;
        string next=Path.Combine(root,Path.GetFileName(file));
        File.Copy(file,next);
        var second=new Game{Root=root,AppId="99009",Name="Different game",Install=new SteamInstall{Root=root,Id="99009"},
            Info=new SteamInfo{Id="99009",Type="Game",Protected=true},BrowseOnly=true};
        second.Inspect(true);ls.EditSelected(second,next,240);
        Check(ls.OwnedTarget(second)==240&&ls.OwnedPath(second)==next,"same filename in separate titles");
        var standalone=new Lossless(settings);
        standalone.EditSelected(g,file,240);standalone.EditSelected(second,next,240);
        var guarded=new Lossless(settings);
        guarded.EditSelected(g,file,240);guarded.EditSelected(second,next,240);
        var priorRule=guarded.RuleSnapshot(second);
        Check(priorRule!=null&&!guarded.IsShared(g)&&!guarded.IsShared(second),"two standalone rules before grouping");
        g.AutoScaleScope=second.AutoScaleScope=true;second.BrowseOnly=false;
        second.StopAutomaticSetup(new IOException(RendererReceipt.Changed));
        Check(guarded.GroupIdentical(new[]{g,second},240)==1&&guarded.IsShared(g)&&
            !guarded.IsShared(second)&&guarded.RuleSnapshot(second)==priorRule,"hold excluded from later profile grouping");
        second.SetupBlocked=Game.SetupBlock.None;
        Console.WriteLine("PASS Failed automatic changes stay out of shared grouping without blocking other games");
        Check(standalone.GroupIdentical(new[]{g,second},240)==2,"combine matching legacy profiles");
        string sharedFile=Path.Combine(home,"combined.xml");
        File.WriteAllBytes(sharedFile,standalone.SerializeSettings());
        var disk=XDocument.Load(sharedFile);
        Check(disk.Descendants("Profile").Count()==2&&disk.Descendants("Path").Single().Value==file+";"+next&&
            disk.Descendants("AutoScale").First().Value=="false","one exact list and unchanged default");
        var grouped=new Lossless(sharedFile);
        Check(standalone.MatchesRules(grouped)&&grouped.SharedTarget(120)==240,"lossless round trip and shared target");
        Check(grouped.IsShared(g)&&grouped.IsShared(second)&&!grouped.Custom(g)&&!grouped.Custom(second)&&
            grouped.OwnedPath(g)==file&&grouped.OwnedPath(second)==next,"per-game ownership after reload");
        grouped.EditSelected(second,next,144);
        File.WriteAllBytes(sharedFile,grouped.SerializeSettings());grouped=new Lossless(sharedFile);
        Check(grouped.IsShared(g)&&!grouped.IsShared(second)&&grouped.OwnedTarget(second)==144&&grouped.OwnedTarget(g)==240,
            "changing a target splits one member");
        grouped.EditSelected(second,next,240);
        File.WriteAllBytes(sharedFile,grouped.SerializeSettings());grouped=new Lossless(sharedFile);
        Check(grouped.IsShared(second),"rejoin matching profile");
        grouped.Edit(second,next,0,true);
        File.WriteAllBytes(sharedFile,grouped.SerializeSettings());grouped=new Lossless(sharedFile);
        Check(!grouped.Enabled(second)&&grouped.IsShared(g)&&grouped.OwnedPath(g)==file,"remove only one rule");
        grouped.EditSelected(second,next,240);
        File.WriteAllBytes(sharedFile,grouped.SerializeSettings());
        Check(XDocument.Load(sharedFile).Descendants("Profile").Count()==2,"new rule joins shared filter");
        SharedScalingTests.Run(home,g,second,sharedFile);
        var invalidGroup=XDocument.Load(sharedFile);
        invalidGroup.Descendants("Path").Single().Value+=";*";
        invalidGroup.Save(sharedFile);
        Check(new Lossless(sharedFile).Custom(g)&&!new Lossless(sharedFile).IsShared(g),"mixed filters preserved");
        g.AutoScaleScope=second.AutoScaleScope=false;second.BrowseOnly=true;
        Console.WriteLine("PASS shared profile round trip, exact filters, target overrides, rejoin and per-game removal");
        ls.Edit(second,next,0,true);
        Check(ls.OwnedPath(second)==null,"remove one profile");
        Check(ls.OwnedPath(g)==file&&ls.OwnedTarget(g)==240&&ls.Enabled(g),"adaptive exact path");
        g.ReadProfile(ls);
        Check(g.ManualScaling&&g.ReviewScaling&&Deck.Badge(g).Contains("240"),"manual start visible");
        Check(!ls.CanStart(g)&&!g.Info.Eligible&&File.ReadAllBytes(settings).SequenceEqual(before),"no unattended protected writes");
        Check(File.ReadAllText(Path.Combine(g.Root,"dinput8.dll"))=="unknown loader","loader unchanged");
        var clean=new Lossless(settings);
        second.BrowseOnly=false;
        Check(AdaptiveCoverage.Candidate(home,second,legacy,clean)==null,"outside watch scope");
        second.AutoScaleScope=true;
        Check(AdaptiveCoverage.Candidate(home,second,legacy,clean)==next,"online renderer admitted");
        foreach(string rel in new[]{"Easy-Anti-Cheat.exe","anti_cheat.exe","XIGNCODE.exe","nProtect64.exe","FaceitClient.exe",
            @"GameGuard\Monitor.exe",@"Bin\Easy-Anti-Cheat\Worker.exe",@"Bin\Xigncode3\Engine.exe"}){
            string tool=Path.Combine(root,rel);
            Directory.CreateDirectory(Path.GetDirectoryName(tool));
            File.Copy(next,tool);
            second.Info.LaunchFiles.Add(rel);
            second.Inspect(true);
            Check(second.Blocked&&!second.HasBinary(tool)&&second.RendererOptions().SequenceEqual(new[]{next})&&
                AdaptiveCoverage.Candidate(home,second,legacy,clean)==next,"use the game window instead of "+rel);
            try{Lossless.CheckExe(second,tool);throw new Exception("Accepted protection component "+rel);}catch(IOException){}
            second.Info.LaunchFiles.Clear();
            File.Delete(tool);
            for(var dir=Path.GetDirectoryName(tool);dir!=root;dir=Path.GetDirectoryName(dir))Directory.Delete(dir);
        }
        second.Inspect(true);
        Check(!second.Blocked,"fixture cleanup");
        Console.WriteLine("PASS external-only targeting excludes protection services and nested components beside a real game");
        AutoInstall.Hold(home,second,true);
        Check(AdaptiveCoverage.Candidate(home,second,legacy,clean)==null,"manual removal preserved");
        AutoInstall.Hold(home,second,false);
        second.OtherGenerator=true;
        Check(AdaptiveCoverage.Candidate(home,second,legacy,clean)==null,"no stacking");
        second.OtherGenerator=false;
        second.FoundFG=true;
        Check(AdaptiveCoverage.Candidate(home,second,Hardware.Classify("NVIDIA GeForce RTX 5060"),clean)==null,"prefer native FG");
        second.FoundFG=false;
        var custom=XDocument.Load(settings);
        custom.Root.Element("GameProfiles").Add(new XElement("Profile",new XElement("Path","\"Future.exe\""),new XElement("AutoScale",false)));
        string disabled=Path.Combine(home,"disabled.xml");custom.Save(disabled);
        Check(AdaptiveCoverage.Candidate(home,second,legacy,new Lossless(disabled))==null,"disabled filters protected");
        clean.EditSelected(second,next,240);second.ReadProfile(clean);
        Check(second.Scaling.ExternalOnly&&second.Scaling.Matched&&!second.ReviewScaling&&!second.Scaling.Ready&&
              !clean.CanStart(second)&&!second.Info.Eligible&&Compare.MatchScaling(new[]{second},next)==null,"external only, no protected process matching");
        Check(AdaptiveCoverage.Candidate(home,second,legacy,clean)==null&&Deck.Badge(second).Contains("Auto Scale"),"no duplicate, correct status");
        Check(Compare.AppHint(new[]{second},"FUTURE.EXE")==second&&Compare.AppHint(new[]{second},"launcher.exe")==null&&
            Compare.AppHint(new[]{second,second},"Future.exe")==null,"standalone app hint only for one exact basename");
        second.AutoScaleScope=false;
        Check(Compare.AppHint(new[]{second},"Future.exe")==null,"disabled coverage never hints");
        second.AutoScaleScope=true;
        var opened=new ScalingSession{Key="external|111"};
        opened.Observe(DateTime.UtcNow,true);
        opened.Observe(DateTime.UtcNow.AddMinutes(1),false);
        Check(!opened.Due(DateTime.UtcNow.AddMinutes(2))&&new ScalingSession{Key="external|222"}.Due(DateTime.UtcNow),"restart only on new session");
        Console.WriteLine("PASS external app fallback on focus, manual exit and ambiguous names");
        Console.WriteLine("PASS external Auto Scale for protected games, consent, overlap, held and native FG exclusions");
        Console.WriteLine("PASS explicit external-only 240 FPS profile, loader preservation and no automatic protected launch");
    }
    static void QuietLaunch(string parent){
        Check(QuietWindow.IsMain("Lossless Scaling","HwndWrapper[LosslessScaling.exe;;sample]")&&
            QuietWindow.IsMain("Lossless Scaling","HwndWrapper[LosslessScaling;;sample]")&&
            !QuietWindow.IsMain("Error","HwndWrapper[LosslessScaling.exe;;sample]")&&
            !QuietWindow.IsMain("Lossless Scaling","#32770")&&
            !QuietWindow.IsMain("Lossless Scaling","HwndWrapper[LosslessScalingHelper.exe;;sample]")&&
            QuietWindow.CatchUp(22)&&!QuietWindow.CatchUp(100)&&!QuietWindow.CatchUp(-1)&&
            QuietWindow.Timely(1450,2)&&!QuietWindow.Timely(4000,0)&&!QuietWindow.Timely(1500,500),
            "startup-only main window, late events and dialogs excluded");
        string home=Directory.CreateDirectory(Path.Combine(parent,"quiet")).FullName;
        string exe=Path.Combine(home,@"Lossless Scaling\LosslessScaling.exe");
        string entry="\""+exe+"\" -StartMinimized";
        var preference=Path.Combine(home,"lsfg-background-only-v1.txt");
        Check(ScalingApp.QuietOnly(home)&&!File.Exists(preference),"silent by default without saving anything");
        Check(ScalingApp.Plan(exe,entry,ScalingApp.QuietOnly(home)),"automatic FG stays enabled with a verified command");
        Check(ScalingApp.StartupRequest(home,false,false)==ScalingApp.Launch.None&&
            ScalingApp.StartupRequest(home,false,true)==ScalingApp.Launch.Manual&&
            ScalingApp.StartupRequest(home,true,true)==ScalingApp.Launch.None,"only an explicit click bypasses quiet startup");
        var eventTrace=new LaunchTrace();
        var waiting=new ScalingSession();
        try{
            Lossless.FixtureHelperOpen=true;
            ScalingApp.StartMatched(home,null,exe,null,false,null,()=>waiting.Dispatch(eventTrace,true));
            Check(!waiting.Consumed&&!eventTrace.Has("Helper requested"),"existing process must not fabricate dispatch");
        }finally{Lossless.FixtureHelperOpen=false;}
        waiting.Dispatch(eventTrace,true);
        Check(waiting.Consumed&&eventTrace.Has("Helper requested"),"request recorded at dispatch");
        Console.WriteLine("PASS Existing helper cannot consume a launch or fabricate a request event");
        Directory.CreateDirectory(Path.GetDirectoryName(exe));
        File.WriteAllText(exe,"fixture only");
        var identity=SettingsSweep.Identity(exe);
        var launch=ScalingApp.VerifiedMinimized(exe,identity,entry);
        Check(launch.Arguments=="-StartMinimized"&&!launch.UseShellExecute&&
            launch.WindowStyle==System.Diagnostics.ProcessWindowStyle.Minimized,"verified minimized dispatch");
        try{ScalingApp.VerifiedMinimized(exe,identity,null);throw new Exception("unverified dispatch");}catch(IOException){}
        File.AppendAllText(exe," changed");
        try{ScalingApp.VerifiedMinimized(exe,identity,entry);throw new Exception("changed helper");}catch(IOException){}
        AdaptiveCoverage.Set(home,true);
        Check(!ScalingApp.AtStartup(home,false),"profile consent never requests startup");
        ScalingApp.Set(home,true);
        Check(ScalingApp.AtStartup(home,false)&&!ScalingApp.AtStartup(home,true),"explicit consent and disk stop");
        Check(ScalingApp.StartupRequest(home,false,false)==ScalingApp.Launch.Background,"old startup opt-in never grants visible launch");
        File.WriteAllText(preference,"Only launch a matched helper minimized v1");
        Check(ScalingApp.QuietOnly(home),"build 149 quiet hold");
        File.WriteAllText(preference,"old unknown preference");
        try{ScalingApp.SetQuietOnly(home,false);throw new Exception("overrode unknown hold");}catch(IOException){}
        Check(File.ReadAllText(preference)=="old unknown preference"&&ScalingApp.QuietOnly(home),"unknown preference retained");
        File.Delete(preference);
        ScalingApp.Set(home,false);
        Check(AdaptiveCoverage.Enabled(home)&&!ScalingApp.AtStartup(home,false),"independent profile consent retained");
        Check(!ScalingApp.Plan(exe,null,false)&&ScalingApp.Plan(exe,entry,false),"Steam compatibility and minimized preference");
        var start=ScalingApp.Minimized(exe);
        Check(!start.UseShellExecute&&start.FileName==exe&&start.WorkingDirectory==Path.GetDirectoryName(exe)&&
            start.Arguments=="-StartMinimized"&&start.WindowStyle==System.Diagnostics.ProcessWindowStyle.Minimized,"literal quiet launch");
        Check(QuietWindow.Command(start)==entry,"native first-show command");
        start.Arguments+=" --extra";
        try{QuietWindow.Command(start);throw new Exception("accepted extra flags");}catch(IOException){}
        start=ScalingApp.Minimized(exe);start.WorkingDirectory=parent;
        try{QuietWindow.Command(start);throw new Exception("accepted working directory drift");}catch(IOException){}
        Console.WriteLine("PASS direct minimized command rejects flag and working-directory drift");
        ScalingApp.SetQuietOnly(home,true);
        Check(ScalingApp.QuietOnly(home)&&ScalingApp.Plan(exe,entry,true)&&!ScalingApp.Enabled(home),"quiet-only independent");
        foreach(string stale in new[]{null,"",entry+" -extra",entry.Replace("LosslessScaling.exe","Other.exe"),entry.Replace("-StartMinimized","")}){
            try{ScalingApp.Plan(exe,stale,true);throw new Exception("visible fallback during hold");}catch(IOException){}
        }
        try{ScalingApp.Plan(exe,entry+" -extra",false);throw new Exception("changed registration");}catch(IOException){}
        Check(!ScalingApp.Registered(null,entry)&&!ScalingApp.Registered(exe+"x",entry),"missing or untrusted helper");
        ScalingApp.SetQuietOnly(home,false);
        Check(!ScalingApp.QuietOnly(home)&&AdaptiveCoverage.Enabled(home),"restore without altering coverage");
        using(File.Open(preference,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
            Check(ScalingApp.QuietOnly(home),"locked fallback permission fails closed");
        }
        ScalingApp.Set(home,true);
        Check(ScalingApp.StartupRequest(home,false,false)==ScalingApp.Launch.Steam,"explicit visible exception");
        ScalingApp.SetQuietOnly(home,true);
        Check(ScalingApp.QuietOnly(home)&&!File.Exists(preference)&&ScalingApp.StartupRequest(home,false,false)==ScalingApp.Launch.Background,
            "restoring default removes only the visible exception");
        ScalingApp.Set(home,false);
        Console.WriteLine("PASS background only by default, automatic FG, manual clicks, startup migration, locked consent and restart drift");
        var s=new ScalingSession();var now=DateTime.UtcNow;
        s.Sent(now,true);
        Check(s.Message.Contains("minimized")&&!s.Due(now.AddSeconds(46)),"no delayed retry");
        s.Observe(now,true);s.Observe(now.AddSeconds(1),false);
        Check(!s.Due(now.AddDays(1))&&s.Message.Contains("stay closed"),"manual close respected");
        Console.WriteLine("PASS minimized helper command, independent startup, stale paths, strict fallback hold and manual close");
    }
    static void ExpectScalingHold(ScalingTarget target,Game game,string why){
        try{target.RequireDispatch(game.Scaling);}
        catch(IOException){return;}
        throw new Exception("Expected scaling hold for "+why);
    }
    static void DispatchChecks(Game g,string file,string marker){
        var previousGpu=Hardware.Current;
        try{
            Hardware.Current=Hardware.Classify("NVIDIA GeForce RTX 3080");
            Func<ScalingTarget> prepare=()=>{
                var target=new ScalingTarget(g,g.Scaling,true);
                try{
                    Check(new Lossless(file).MatchesHint(g,g.Scaling,target),"worker accepted saved hint");
                    target.Verified();
                    return target;
                }catch{target.Dispose();throw;}
            };
            using(var unverified=new ScalingTarget(g,g.Scaling,true))ExpectScalingHold(unverified,g,"unchecked target");
            using(var target=prepare()){
                target.RequireDispatch(g.Scaling);
                ExpectScalingHold(target,g,"consumed proof");
            }
            using(var target=prepare()){
                File.WriteAllText(marker,"late");
                try{ExpectScalingHold(target,g,"late generator file");}
                finally{File.Delete(marker);}
            }
            using(var target=prepare()){
                g.OtherGenerator=true;
                try{ExpectScalingHold(target,g,"another generator");}
                finally{g.OtherGenerator=false;}
            }
            using(var target=prepare()){
                g.FGState=FgSetting.Saved;
                try{ExpectScalingHold(target,g,"saved frame generation");}
                finally{g.FGState=FgSetting.Unchecked;}
            }
            using(var target=prepare()){
                g.Info.DuplicateRecord=true;
                try{ExpectScalingHold(target,g,"duplicate identity");}
                finally{g.Info.DuplicateRecord=false;}
            }
            var closed=prepare();closed.Dispose();
            ExpectScalingHold(closed,g,"disposed store check");
            var foreign=OtherStores.Map(new LauncherEntry{Store="Shortcut",Id="test",Root=g.Root,Name="Test"});
            var other=new Game{AppId=foreign.Id,Install=foreign,Root=g.Root};
            using(var target=new ScalingTarget(other,g.Scaling,true)){
                bool held=false;
                try{target.Current();}catch(IOException e){held=e.Message.Contains("saved hint");}
                Check(held,"unscoped hint should not fall back to global discovery");
            }
        }finally{Hardware.Current=previousGpu;}
        Console.WriteLine("PASS Helper dispatch checks proof, duplicate identity, other generators, launcher scope and late files");
    }
    internal static XDocument DispatchProfile(Game entry,string exe) {
            var profile=new XElement("Profile",new XElement("Title","FrameDeck "+entry.AppId+" - "+entry.Name),
                new XElement("Path",exe),new XElement("FrameGeneration","LSFG3"),new XElement("LSFG3Mode1","ADAPTIVE"),
                new XElement("LSFG3Target","240"),new XElement("AutoScale",true));
            var defaults=new XElement("Profile",new XElement("AutoScale",false));
            var list=new XElement("GameProfiles",defaults,profile);
            var doc=new XDocument(new XElement("Settings",list));
        return doc;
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
            QuietLaunch(home);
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
        var doc=DispatchProfile(g,exe);
        var list=doc.Root.Element("GameProfiles");
        var defaults=list.Elements("Profile").First();
        var profile=list.Elements("Profile").Last();
            Func<bool> ready=delegate{doc.Save(file);g.ReadProfile(new Lossless(file));return g.Scaling!=null&&g.Scaling.Ready;};
            Check(ready()&&g.Exe==null&&g.Scaling.File==exe&&g.Scaling.Target==240,"Steam manifest without learned EXE");
            var rule=new RuleAudit(g);
            Action audit=()=>RuleAudit.Read(file,new[]{rule},System.Threading.CancellationToken.None);
            var original=File.ReadAllBytes(file);
            audit();
            Check(rule.Match&&original.SequenceEqual(File.ReadAllBytes(file)),"read-only rule audit");
            var modified=File.GetLastWriteTimeUtc(file);
            profile.Element("LSFG3Target").Value="144";doc.Save(file);File.SetLastWriteTimeUtc(file,modified);audit();
            Check(!rule.Match,"same timestamp changed target");
            profile.Element("LSFG3Target").Value="240";doc.Save(file);
            using(File.Open(file,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
                try{audit();throw new Exception("locked XML should refuse");}catch(IOException){}
            }
            audit();Check(rule.Match,"rule recheck recovery");
            Console.WriteLine("PASS read-only LSFG audit, preserved XML, same-time target drift, exclusive writer and recovery");
            ScalingChoiceTests.Run(home,g,file,exe);
            var first=g.Scaling;
            DiscoveryTests.Manifest(manifest,"16","6");
            File.WriteAllText(manifest,File.ReadAllText(manifest).Replace("}","\"TargetBuildID\" \"17\"\n}"));
            var queued=SteamInstall.Read(manifest,true);
            Check(queued!=null&&SteamInstall.Read(manifest)==null,"queued update is never a completed install");
            g.Install=null;g.QueuedForScaling=queued;g.AutoScaleScope=true;
            g.Inspect(true);g.ReadProfile(new Lossless(file));
            Check(g.Scaling.ExternalOnly&&!g.Scaling.Ready&&!g.CanSelectExternal&&Compare.AppHint(new[]{g},"Future.exe")==g,"queued game can reuse saved Auto Scale only");
            using(var pending=new ScalingTarget(g,g.Scaling,true)){
                Check(new Lossless(file).MatchesHint(g,g.Scaling,pending),"queued selection verified");
                pending.Verified();
                Check(new Lossless(file).MatchesHint(g,g.Scaling),"unchanged queued update");
                DiscoveryTests.Manifest(manifest,"16");
                Check(!new Lossless(file).MatchesHint(g,g.Scaling),"queue transition needs a new hint");
                ExpectScalingHold(pending,g,"queue changed during dispatch");
            }
            g.Install=entry;g.QueuedForScaling=null;g.AutoScaleScope=false;
            DiscoveryTests.Manifest(manifest,"16");g.Inspect(true);Check(ready(),"ready after update");
            Console.WriteLine("PASS queued Steam update reuses existing external profile without authorizing changes");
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
            g.AutoScaleScope=true;
            Check(Compare.AppHint(new[]{g},"Future.exe")==g&&!g.Scaling.Ready,"saved launcher hint does not grant renderer proof");
            Check(new Lossless(file).MatchesHint(g,g.Scaling),"fresh renderer hint");
            profile.SetElementValue("LSFG3Target","120");doc.Save(file);
            Check(!new Lossless(file).MatchesHint(g,g.Scaling),"reject stale target even without timestamp comparison");
            profile.SetElementValue("LSFG3Target","240");doc.Save(file);
            Check(new Lossless(file).MatchesHint(g,g.Scaling),"target restored");
            var lateMod=Path.Combine(root,"optiscaler.ini");
            File.WriteAllText(lateMod,"external");
            Check(!new Lossless(file).MatchesHint(g,g.Scaling),"late generator invalidates renderer hint");
            File.Delete(lateMod);
            g.FGState=FgSetting.Saved;
            Check(!new Lossless(file).MatchesHint(g,g.Scaling),"saved game FG blocks external hint");
            g.FGState=FgSetting.Unchecked;
            var stamp=File.GetLastWriteTimeUtc(exe);
            File.Move(exe,exe+".prior");
            try{
                File.Copy(exe+".prior",exe);File.SetLastWriteTimeUtc(exe,stamp);
                Check(!new Lossless(file).MatchesHint(g,g.Scaling),"same-time replacement invalidates renderer hint");
            }finally{File.Delete(exe);File.Move(exe+".prior",exe);}
            Check(new Lossless(file).MatchesHint(g,g.Scaling),"verified original renderer recovered");
            DispatchChecks(g,file,lateMod);
            Console.WriteLine("PASS Saved hints recheck queued state, concurrent generator and exact renderer file identity");
            Console.WriteLine("PASS fresh LSFG renderer hints reject changed targets without granting renderer proof");
            g.AutoScaleScope=false;
            g.Info.LaunchFiles[0]="Future.exe";
            g.Info.Protected=true;Check(!ready(),"protected");g.Info.Protected=false;
            g.OtherGenerator=true;Check(!ready(),"competing generator");g.OtherGenerator=false;
            g.Ambiguous=true;Check(!ready(),"ambiguous game");g.Ambiguous=false;
            var proxy=Path.Combine(root,"version.dll");File.WriteAllText(proxy,"test");
            Check(!ready()&&g.Scaling.Issue.Contains("version.dll"),"late loader");File.Delete(proxy);
            var guard=Path.Combine(root,"EasyAntiCheat");Directory.CreateDirectory(guard);
            Check(!ready(),"late protection");Directory.Delete(guard);
            Check(ready()&&first.Same(g.Scaling),"restored setup");
            string codec=Path.Combine(root,"mssmp3.asi"),audio=Path.Combine(root,"mss32.dll");
            File.WriteAllText(audio,"test");
            File.WriteAllText(codec,"MZ audio");
            Check(!ready(),"name alone cannot exclude a loader");
            File.WriteAllText(codec,"MZ ASI_stream_open ASI_stream_process ASI_stream_close");
            Check(ready()&&g.HasLoader(root),"codec exception is external only");
            var unknown=Path.Combine(root,"another.asi");File.Copy(codec,unknown);
            Check(!ready(),"other ASI still blocks automatic setup");
            File.Delete(unknown);File.Delete(codec);File.Delete(audio);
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
