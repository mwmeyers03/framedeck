using System;
using System.IO;

static class LongshotTests {
    static void Check(bool ok,string msg){if(!ok)throw new Exception("Longshot: "+msg);}
    static string Measurement(RendererFG.Status s,int pid,long birth,long now,bool requested4=false){
        bool measured;
        return Measurement(s,pid,birth,now,requested4,out measured);
    }
    static string Measurement(RendererFG.Status s,int pid,long birth,long now,bool requested4,out bool measured){
        return RendererFG.Measurement(s,pid,birth,new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc).AddSeconds(now),false,requested4,out measured);
    }
    static void Reject(string text){
        try{Longshot.Change(text);throw new Exception("Invalid Longshot graphics profile accepted");}
        catch(IOException){}
    }
    static void VodkaCounters(){
        var now=new DateTime(2026,12,19,12,0,0,DateTimeKind.Utc);
        long birth=now.AddMinutes(-1).ToFileTimeUtc();
        long beat=(long)(now-new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc)).TotalSeconds;
        string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            @"AmericasLauncher\sources\vodka\target\release\vodka.exe");
        var s=new RendererFG.Status{pid=70,processBirth=birth,heartbeat=beat,requestRevision=3,appliedRevision=3,
            mode="fixed",followGame=false,multiplier=2,appliedMultiplier=2,actualFramesPresented=2,safeMaximumMultiplier=4,
            appliedFrameGenerationOn=true,activeFrameGeneration="dlss",fpsSampleAgeMs=120,fpsOutputSource=4,
            realFpsMilli=60000,dlssFpsMilli=120000};
        string session=null;
        Func<string> read=()=>RendererFG.VodkaReport(s,path,70,birth,now,true,out session);
        string first=read();
        Check(first.Contains("120.0 FPS")&&first.Contains("VODKA is set")&&!first.Contains("Longshot")&&!first.Contains("\n")&&
            session=="vodka-70-"+birth,"VODKA fixed override and session identity");
        foreach(var exe in new[]{path+".bak","vodka.exe",null})
            Check(!RendererFG.VodkaReport(s,exe,70,birth,now,true,out session).Contains("120")&&session==null,"wrong executable");
        s.pid=71;Check(!read().Contains("120")&&session==null,"renderer mismatch");s.pid=70;
        s.processBirth=birth+1;Check(!read().Contains("120")&&session==null,"PID reuse");s.processBirth=birth;
        foreach(long invalid in new[]{beat+1,beat-9,0,long.MaxValue}){
            s.heartbeat=invalid;Check(!read().Contains("120")&&session==null,"expired or future status");
        }
        s.heartbeat=beat;s.appliedRevision=null;
        Check(read().Contains("pending")&&session==null,"unapplied revision");
        s.appliedRevision=3;s.actualFramesPresented=4;
        Check(read().Contains("disagree")&&session==null,"disagreeing presented and applied counts");
        s.actualFramesPresented=2;s.fpsOutputSource=0;
        Check(read().Contains("unverified")&&session==null,"no matching source");
        s.fpsOutputSource=4;s.fpsSampleAgeMs=null;
        Check(read().Contains("unverified")&&session==null,"missing sample age");
        s.fpsSampleAgeMs=100;s.dlssFpsMilli=240000;
        Check(read().Contains("unverified")&&session==null,"counter impossible at 2x");
        s.multiplier=4;s.actualFramesPresented=s.appliedMultiplier=4;
        Check(read().Contains("240.0 FPS output from 60.0 base")&&session!=null,"measured 4x");
        s.appliedFrameGenerationOn=false;Check(read().Contains("FG off")&&session==null,"new off replaces prior success");
        Console.WriteLine("PASS VODKA renderer birth and path, stale counters, revision, fixed override, 2x and 4x measured output");
    }
    static void ShortcutTests(){
        var home=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"FrameDeck-link-"+Guid.NewGuid().ToString("N"))).FullName;
        string app=Path.Combine(home,"FrameDeck.exe"),launcher=Path.Combine(home,"LongshotLauncher.exe");
        string path=Path.Combine(home,"Longshot Launcher.lnk");
        try{
            Check(Longshot.CarryEnabled(home),"default carryover still needs managed setup");
            Longshot.SetCarry(home,false);
            Check(!Longshot.CarryEnabled(home)&&LauncherShortcut.Enabled(home),"carryover hold separate from shortcut preference");
            Longshot.SetCarry(home,true);
            Check(Longshot.CarryEnabled(home),"release carryover hold");
            File.WriteAllText(app,"stand-in");File.WriteAllText(launcher,"original");
            var check=new LauncherShortcut(home,path,app,launcher);
            Action<bool,string> write=(managed,arguments)=>{
                File.Delete(path);
                dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true));
                dynamic item=shell.CreateShortcut(path);
                try{
                    item.TargetPath=managed?app:launcher;
                    item.WorkingDirectory=home;
                    if(arguments!="")item.Arguments=arguments;
                    item.IconLocation=launcher+",0";
                    item.Description=managed?"Open Longshot Launcher with the FrameDeck 4x helper":"Longshot Launcher";
                    item.Save();
                }finally{
                    System.Runtime.InteropServices.Marshal.ReleaseComObject(item);
                    System.Runtime.InteropServices.Marshal.ReleaseComObject(shell);
                }
            };
            var now=DateTime.UtcNow.AddMinutes(-1);
            write(false,"");
            Check(!check.Check(()=>true),"stock alone never opts in");
            write(true,"--longshot-launcher");
            string enrolled=RuntimeSet.Hash(path);
            Check(!check.Check(()=>false)&&!File.Exists(Path.Combine(home,"longshot-link-v1.dat")),"missing receipt");
            Check(!check.Check(()=>true)&&File.Exists(Path.Combine(home,"longshot-link-v1.dat")),"adopt exact managed shortcut");
            string record=Path.Combine(home,"longshot-link-v1.dat");
            byte[] originalChoice=File.ReadAllBytes(record);
            File.Move(launcher,launcher+".old");File.WriteAllText(launcher,"updated");
            File.SetLastWriteTimeUtc(launcher,now);
            write(false,"--custom");File.SetLastWriteTimeUtc(path,now.AddSeconds(1));
            Check(!check.Check(()=>true)&&!File.Exists(record),"custom arguments revoke eligibility");
            File.WriteAllBytes(record,originalChoice);
            write(false,"");string stock=RuntimeSet.Hash(path);
            File.SetLastWriteTimeUtc(path,now.AddSeconds(27));
            Check(!check.Check(()=>true)&&!File.Exists(record),"manual rewrite outside update");
            File.WriteAllBytes(record,originalChoice);
            File.SetLastWriteTimeUtc(path,now.AddSeconds(1));
            Check(!check.Check(()=>false)&&RuntimeSet.Hash(path)==stock,"busy");
            LauncherShortcut.Set(home,false);
            Check(!check.Check(()=>true)&&!LauncherShortcut.Enabled(home)&&!File.Exists(record),"opt-out clears authorization");
            LauncherShortcut.Set(home,true);
            Check(!check.Check(()=>true),"resuming cannot resurrect a previous choice");
            File.WriteAllBytes(record,originalChoice);
            File.WriteAllText(launcher+".old","wrong");
            Check(!check.Check(()=>true),"wrong prior launcher");
            File.WriteAllText(launcher+".old","original");
            Check(check.Check(()=>true)&&RuntimeSet.Hash(path)==enrolled,"restore prior shortcut after verified update");
            Check(RuntimeSet.Hash(Directory.GetFiles(home,"*.bak")[0])==stock,"preserve stock rollback");
            Check(!check.Check(()=>true)&&!check.Check(()=>true),"stable adoption");
            var saved=File.ReadAllBytes(path);
            Check(!LauncherShortcut.Restore(path,saved,new byte[]{0},()=>{File.WriteAllText(path,"manual");return true;})&&
                File.ReadAllText(path)=="manual","late user edit retained");
            File.Delete(path);
            Check(!check.Check(()=>true)&&!File.Exists(path),"deleted shortcut stays deleted");
            Console.WriteLine("PASS disposable Longshot shortcut adoption, verified update, backup, opt-out, custom and racing edits");
        }finally{Directory.Delete(home,true);}
    }
    internal static void Run(){
        ShortcutTests();
        VodkaCounters();
        var desktop=Hardware.Classify("NVIDIA GeForce RTX 3080");
        Check(Longshot.PlaySupported("4.2.0",true,true,desktop)&&
            !Longshot.PlaySupported("4.2.0",false,true,desktop)&&!Longshot.PlaySupported("4.2.0",true,false,desktop)&&
            !Longshot.PlaySupported("4.2.0",true,true,Hardware.Classify("NVIDIA GeForce RTX 3070"))&&
            !Longshot.PlaySupported("4.2.1",true,true,desktop)&&Longshot.PlaySupported("4.1.0",true,false,desktop),
            "only offer managed 4.2 with the required GPU and layer");
        Check(Longshot.VersionFor("version=v4.1.0",false)=="4.1.0"&&
            Longshot.VersionFor("version=v4.2.0\r\n",true)=="4.2.0"&&
            Longshot.RendererHash("4.2.0")!=Longshot.RendererHash("4.1.0"),"renderer pins per release");
        foreach(var version in new[]{"v4.2.0","v4.2.1","v4.2.0-dev","v4.1.0\nversion=v4.2.0"}){
            try{Longshot.VersionFor("version="+version,false);throw new Exception("unknown build allowed edits");}catch(IOException){}
            if(version!="v4.2.0")try{Longshot.VersionFor("version="+version,true);throw new Exception("unreviewed launch");}catch(IOException){}
        }
        string status=Path.Combine(Path.GetTempPath(),"FrameDeck-Longshot-"+Guid.NewGuid().ToString("N")+".json");
        RendererFG.Status override2;
        try{
            Check(!Longshot.TrialPresent(status,status),"missing trial");
            File.WriteAllText(status,@"{""pid"":66,""processBirth"":11,""heartbeat"":48,""appliedFrameGenerationOn"":true,
                ""activeFrameGeneration"":""dlss"",""mode"":""fixed"",""followGame"":false,""multiplier"":2,""actualFramesPresented"":2,
                ""appliedMultiplier"":2,""safeMaximumMultiplier"":6,""requestRevision"":1,""appliedRevision"":1,
                ""fpsOutputSource"":4,""fpsSampleAgeMs"":300,""realFpsMilli"":61000,""dlssFpsMilli"":122000}");
            override2=RendererFG.ReadStatus(status);
            var original=File.ReadAllText(status);
            try{
                RendererFG.ReadStatus(status,()=>File.WriteAllText(status,original.Replace("61000","61001")));
                throw new Exception("changed status accepted");
            }catch(IOException){}
            string moved=status+".previous";
            try{
                RendererFG.ReadStatus(status,()=>{File.Move(status,moved);File.Copy(moved,status);});
                throw new Exception("replaced status accepted");
            }catch(IOException){Check(File.Exists(moved)&&File.Exists(status),"replacement fixture completed");}
            finally{if(File.Exists(moved))File.Delete(moved);}
            Check(RendererFG.ReadStatus(status).realFpsMilli==61001,"next stable reading recovers");
            Console.WriteLine("PASS launcher status rejects same-length mutation and identical replacement, then recovers");
            Check(Longshot.TrialPresent(status,status)&&!Longshot.TrialPresent(status,status+".missing")&&
                !Longshot.TrialPresent(status+".missing",status),"both trial files required");
        }finally{File.Delete(status);}
        Func<string> measured=()=>Measurement(override2,66,11,50,true);
        var live=new PlaySession{Key=PlayShelf.LongshotKey};
        Action update=delegate{
            bool valid;
            var line=Measurement(override2,66,11,50,true,out valid);
            live.Sampled=DateTime.UtcNow;
            live.ApplyCounter(line,valid);
        };
        update();
        Check(live.CounterNotice.Contains("Follow game")&&live.Headline.Contains("122.0 FPS"),"actionable 2x counter");
        Check(measured().Contains("Follow game")&&measured().Contains("122.0 FPS")&&
            !Measurement(override2,66,11,50).Contains("Follow game"),"fixed mod override only with 4x game request");
        override2.actualFramesPresented=3;
        update();
        Check(!measured().Contains("Follow game")&&!measured().Contains("122.0 FPS")&&live.Headline==null&&
            live.ReadingNote.Contains("disagree"),"conflicting presentation count");
        override2.actualFramesPresented=2;override2.appliedRevision=null;
        update();
        Check(live.Headline==null&&live.ReadingNote.Contains("pending")&&live.Sampled==default(DateTime)&&
            live.CounterNotice==null,"pending message clears earlier sample and warning");
        Check(measured().Contains("pending"),"missing applied revision");
        override2.appliedRevision=1;override2.followGame=true;override2.requestRevision=2;
        Check(measured().Contains("pending")&&!measured().Contains("122"),"do not report stale output while a switch is pending");
        override2.appliedRevision=2;override2.appliedMultiplier=4;override2.actualFramesPresented=4;
        override2.realFpsMilli=59893;override2.dlssFpsMilli=239572;
        update();
        Check(live.Headline.Contains("239.6 FPS")&&live.ReadingNote==null&&live.CounterNotice==null,"recovered counter");
        live.ApplyCounter("",false);
        Check(live.Headline==null&&live.Sampled==default(DateTime)&&live.ReadingNote.Contains("Waiting"),"missing counter");
        Console.WriteLine("PASS Longshot separates pending and conflicting readings from measured 2x and 4x counters");
        Check(measured().Contains("239.6 FPS")&&!measured().Contains("Follow game"),"follow game uses live presentations");
        Console.WriteLine("PASS Longshot 4.2 managed launch gate, pinned renderer, explicit 2x override and pending vs applied changes");
        const string menu="Switch Home Menu",lichii=@"C:\Games\Lichii.exe";
        Check(LaunchPadApps.Allowed(menu,lichii,"-f -qlaunch")&&LaunchPadApps.Arguments(menu)=="-f -qlaunch"&&
            LaunchPadApps.Arguments("Lichii")==""&&!LaunchPadApps.Allowed("Lichii",lichii,"-f -qlaunch")&&
            !LaunchPadApps.Allowed(menu,@"C:\Games\eden.exe","-f -qlaunch"),"dedicated Lichii menu action");
        foreach(string args in new[]{"","-f","-qlaunch -f","-f -qlaunch test","-f -qlaunch\n","-f -qlaunch & exit","-f -qlaunch \"file\""})
            Check(!LaunchPadApps.Allowed(menu,lichii,args),"reject other menu commands");
        Check(Longshot.NormalArguments(false,false)=="--play"&&Longshot.NormalArguments(false,true)==""&&
            Longshot.NormalArguments(true,false)==""&&Longshot.NormalArguments(true,true)=="","review never auto-plays");
        Check(LaunchPadApps.Allowed("Steam",@"C:\Games\Steam.exe","")&&!LaunchPadApps.Allowed("Steam",@"C:\Games\Steam.exe","--test")&&
            !LaunchPadApps.Allowed("Steam",@"\\remote\share\Steam.exe","")&&!LaunchPadApps.Allowed("Steam",@"C:\Games\other.exe",""),"known launchers only");
        const string ini="[Overlay]\r\nFirstLaunchMenuShown=1\r\nToggleKey=135\r\n";
        var alt=Longshot.PacingText(ini,false);
        Check(alt.Contains("[Compatibility]\r\nRtx30FlipMetering=0")&&Longshot.PacingText(alt,true)==ini,"lossless pacing rollback");
        try{Longshot.PacingText(ini+"Other=1",false);throw new Exception("Custom settings overwritten");}catch(IOException){}
        const string log="Streamline DLSS Frame Generation: on, 4x\nvi: 2200 frames presented (60.0 fps over the last 5.0 s, interval 1)\nStreamline DLSS Frame Generation: of the last 600 game presents 599 with DLSS-G on, 599 of them given the HUD-less picture";
        Check(Longshot.Evidence(log).Contains("599 of 600")&&Longshot.Evidence(log).Contains("60.0 base")&&!Longshot.Evidence(log).Contains("240"),"native coverage");
        Check(Longshot.Evidence(log+"\nStreamline DLSS Frame Generation: off (the Insert menu is open)").Contains("paused"),"menu");
        Check(Longshot.Evidence(log+"\nDLSS Frame Gen (NGX): the feature was not made").Contains("NGX failed"),"provider failure");
        var sample=new RendererFG.Status{pid=18,processBirth=123,heartbeat=300,appliedFrameGenerationOn=true,activeFrameGeneration="dlss",actualFramesPresented=2,appliedMultiplier=2,safeMaximumMultiplier=2,ampereOutputReuseLatches=1,realFpsMilli=59984,dlssFpsMilli=119967,fpsOutputSource=4,fpsSampleAgeMs=96};
        string output=Measurement(sample,18,123,305);
        Check(output.Contains("120.0 FPS")&&output.Contains("Limited to 2")&&!output.Contains("240"),"4x requested but 2x applied");
        Check(Measurement(sample,18,122,305)==""&&Measurement(sample,18,123,355)==""&&Measurement(sample,17,123,305)=="","reject stale and unrelated samples");
        sample.fpsSampleAgeMs=4294967295L;
        Check(Measurement(sample,18,123,305).Contains("unverified"),"expired FPS");
        sample.fpsSampleAgeMs=50;sample.appliedMultiplier=sample.actualFramesPresented=sample.safeMaximumMultiplier=4;sample.dlssFpsMilli=239960;
        Check(Measurement(sample,18,123,305).Contains("240.0 FPS"),"4x applied");
        sample.appliedFrameGenerationOn=false;
        Check(Measurement(sample,18,123,305)=="","inactive");
        Check(Longshot.Evidence("NGX extensions loaded").StartsWith("No DLSS-G"),"runtime alone is insufficient");
        Check(Longshot.Evidence("600 of the last 600 game presents with DLSS-G on").Contains("600 of 600"),"present evidence");
        Check(Longshot.Evidence("700 of the last 600 game presents with DLSS-G on").StartsWith("No valid"),"reject broken counter");
        foreach(string nl in new[]{"\n","\r\n"}){
            string original=String.Join(nl,new[]{"[\"system/controls\"]","sensitivity = 5","[\"system/graphics\"]",
                "frame_generation = \"auto\"","frame_generation_by = \"built-in-fg\"","dlss = \"nvidia-dlaa\"",
                "nvidia_reflex = \"on\"","[\"system/interface\"]","language = \"fr\"",""});
            string trial=Longshot.Change(original);
            Check(Longshot.FixedDlss(trial)&&Longshot.FixedDlss(trial.Replace("frame_generation_by = \"dlss-fg\""+nl,"")),"explicit and implicit DLSS provider");
            Check(!Longshot.FixedDlss(original)&&!Longshot.FixedDlss(trial.Replace("dlss-fg","built-in-fg"))&&!Longshot.FixedDlss(trial+trial),"preserve other providers and ambiguous settings");
            string ngx=original.Replace("frame_generation = \"auto\"","frame_generation = \"fixed\""+nl+"frame_generation_multiplier = 4"+nl+"dlss_fg_through = \"ngx\"").Replace("nvidia_reflex = \"on\"","nvidia_reflex = \"on-boost\"");
            string repaired=Longshot.RepairText(ngx);
            Check(!Longshot.FixedDlss(ngx)&&Longshot.FixedDlss(repaired),"only Streamline launches");
            Check(!repaired.Contains("dlss_fg_through")&&repaired.Contains("\"dlss-fg\"")&&repaired.Contains("\"on-boost\""),"restore Streamline without resetting Reflex");
            try{Longshot.RepairText(repaired);throw new Exception("Repair overwrote fresh choice");}catch(IOException){}
            Check(trial.Contains("frame_generation_by = \"dlss-fg\""+nl)&&trial.Contains("frame_generation_multiplier = 4"+nl),"4x");
            Check(trial.Contains("dlss = \"nvidia-dlaa\""+nl)&&trial.Contains("nvidia_reflex = \"on\""),"preserve quality");
            Check(Longshot.Change(trial,original)==original,"round trip");
            string implicitTrial=trial.Replace("frame_generation_by = \"dlss-fg\""+nl,"").Replace("sensitivity = 5","sensitivity = 8");
            Check(Longshot.Change(implicitTrial,original)==original.Replace("sensitivity = 5","sensitivity = 8"),"restore omitted provider after menu save");
            foreach(string edited in new[]{trial.Replace("dlss-fg","built-in-fg"),implicitTrial.Replace("multiplier = 4","multiplier = 2"),
                implicitTrial.Replace("nvidia-dlaa","off"),implicitTrial.Replace("dlss = ","dlss_fg_through = \"ngx\""+nl+"dlss = ")})
                Check(Longshot.Change(edited,original)==edited,"preserve changed provider, backend or multiplier");
            string disabled=trial.Replace("\"fixed\"","\"off\"");
            Check(Longshot.Change(disabled,original)==disabled,"respect crash reset or manual edit");
            Check(Longshot.Change(trial.Replace("sensitivity = 5","sensitivity = 8"),original)==original.Replace("sensitivity = 5","sensitivity = 8"),"keep controls");
            Reject(original.Replace("dlss = ","dlss_fg_through = \"ngx\""+nl+"dlss = "));
            Reject(original.Replace("dlss = ","frame_rate_cap = 120"+nl+"dlss = "));
            Reject(original.Replace("built-in-fg","fsr"));
            Reject(original.Replace("nvidia-dlaa","off"));
            Reject(original.Replace("system/graphics","other"));
            Reject(original+original);
            Reject(trial);
        }
        Console.WriteLine("PASS Longshot profile, 4x settings, rollback, custom options and duplicate guards");
    }
}
