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
    static void CommitConflicts(string folder){
        string home=Directory.CreateDirectory(Path.Combine(folder,"choice-conflicts")).FullName;
        var game=new Game{AppId="777171"};
        string file=Path.Combine(home,"skip-"+game.AppId+".txt");
        bool deleted=false,overwritten=false,ordinary=false,large=false;
        foreach(bool remove in new[]{true,false}){
            File.WriteAllText(file,"baseline");
            var when=File.GetLastWriteTimeUtc(file);
            bool ran=false,edited=false;
            AutoInstall.ChoiceCommitPoint=delegate(string path){
                Check(path==file,"isolated choice target");
                ran=true;
                try{
                    File.WriteAllText(path,"external");edited=true;
                    File.SetLastWriteTimeUtc(path,when);
                }catch(IOException){}catch(UnauthorizedAccessException){}
            };
            try{AutoInstall.Hold(home,game,!remove);}
            catch(IOException){if(!edited)throw;}
            finally{AutoInstall.ChoiceCommitPoint=null;}
            Check(ran,"commit boundary reached");
            if(edited&&(!File.Exists(file)||File.ReadAllText(file)!="external")){
                if(remove)deleted=true;else overwritten=true;
            }
        }
        foreach(int bytes in new[]{8,1025}){
            File.WriteAllText(file,new string('q',bytes));
            Action resume=AutoInstall.PrepareResume(home,game);
            var when=File.GetLastWriteTimeUtc(file);
            string next=file+".fresh";
            File.Copy(file,next);File.SetLastWriteTimeUtc(next,when);
            File.Replace(next,file,null);
            bool refused=false;
            try{resume();}catch(IOException){refused=true;}
            bool lost=!refused||!File.Exists(file)||File.ReadAllText(file)!=new string('q',bytes);
            if(bytes>1024)large=lost;else ordinary=lost;
        }
        Console.WriteLine("CHOICE late_delete="+deleted+" late_overwrite="+overwritten+" replaced_clear="+ordinary+" oversized_clear="+large);
        Check(!deleted&&!overwritten&&!ordinary&&!large,"newer choices must survive every commit");
        Console.WriteLine("PASS Choice commit protects late edits and same-content replacements including oversized holds");
    }
    [System.Runtime.InteropServices.DllImport("kernel32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode,SetLastError=true)]
    static extern bool CreateHardLink(string link,string existing,IntPtr reserved);
    static void InterruptedChoice(string folder){
        string home=Directory.CreateDirectory(Path.Combine(folder,"choice-interrupted")).FullName;
        var game=new Game{AppId="777172"};
        string file=Path.Combine(home,"skip-"+game.AppId+".txt");
        foreach(bool existing in new[]{false,true})foreach(int boundary in new[]{1,2}){
            if(existing)File.WriteAllText(file,"FrameDeck / Use in-game generation v1");
            bool reached=false;
            AutoInstall.ChoiceWriteStep=step=>{
                if(step!=boundary)return;
                reached=true;
                throw new IOException("interrupted write");
            };
            try{Reject(()=>AutoInstall.Hold(home,game,true),"interrupted choice");}
            finally{AutoInstall.ChoiceWriteStep=null;}
            Check(reached&&File.Exists(file)&&File.ReadAllBytes(file)[0]==0&&AutoInstall.Held(home,game)&&
                AutoInstall.Choice(home,game,null)==ScalingChoice.Paused&&!AutoInstall.AllowsScaling(home,game,null),
                "interrupted state must keep automation off");
            AutoInstall.PrepareResume(home,game)();
            Check(!File.Exists(file),"explicit interrupted hold recovery");
        }
        File.WriteAllText(file,"before");
        var resume=AutoInstall.PrepareResume(home,game);
        DateTime stamp=File.GetLastWriteTimeUtc(file);
        File.WriteAllText(file,"change");File.SetLastWriteTimeUtc(file,stamp);
        Reject(resume,"same length and restored timestamp");
        Check(File.ReadAllText(file)=="change","rewritten bytes retained");
        var review=new AutoInstall.ReviewedChoice(home,game,null);
        string next=file+".next";
        File.Copy(file,next);File.Replace(next,file,null);
        Reject(()=>review.Require(file),"same bytes under new identity");
        string link=file+".linked";
        Check(CreateHardLink(link,file,IntPtr.Zero),"real hard link fixture");
        try{
            Reject(()=>AutoInstall.Hold(home,game,false),"linked choice clear");
            Reject(()=>AutoInstall.Hold(home,game,true),"linked choice rewrite");
            Check(File.ReadAllText(link)=="change"&&File.ReadAllText(file)=="change","hard link contents unchanged");
        }finally{File.Delete(link);}
        File.SetAttributes(file,FileAttributes.ReadOnly);
        try{
            Reject(()=>AutoInstall.Hold(home,game,false),"read-only choice");
            Check(File.ReadAllText(file)=="change","read-only retained");
        }finally{File.SetAttributes(file,FileAttributes.Normal);}
        File.WriteAllText(file,new string('p',1048577));
        Reject(()=>AutoInstall.PrepareResume(home,game),"unbounded recovery preview");
        Reject(()=>AutoInstall.Hold(home,game,false),"unbounded recovery commit");
        Check(new FileInfo(file).Length==1048577&&AutoInstall.Held(home,game),"oversized hold retained");
        File.WriteAllText(file,new string('s',1025));
        var reset=AutoInstall.PrepareResume(home,game);
        reset();
        string backup=Directory.GetFiles(home,Path.GetFileName(file)+".*.bak").Single();
        Check(!File.Exists(file)&&File.ReadAllText(backup)==new string('s',1025),"verified recovery copy");
        Console.WriteLine("PASS Choice recovery interrupted stages, same-stamp rewrite, real hard link, read-only and bounded backup");
    }
    static void SetupProtection(string home,Game game,string marker,string file,string exe){
        var saved=File.ReadAllBytes(file);
        Check(!File.Exists(marker),"clean setup receipt");
        foreach(var effect in new[]{AutoInstall.SetupEffect.Install,AutoInstall.SetupEffect.Pause,AutoInstall.SetupEffect.Fallback}){
            using(var plan=new AutoInstall.SetupChoice(home,game,effect)){
                bool reached=false;
                Reject(()=>plan.ApplyReviewed(p=>{reached=true;return "";}),"unapproved setup must not execute");
                Check(!reached,"unapproved callback excluded");
            }
            using(var plan=new AutoInstall.SetupChoice(home,game,effect)){
                plan.Renderer.Read(false,null);
                Reject(()=>plan.Commit(),"preview only cannot change a hold");
                SharedScalingTests.Rewrite(exe,delegate{
                    Reject(()=>plan.Renderer.Read(true,null),"same-length same-time executable edit after preview");
                    Reject(()=>plan.Commit(),"no hold change after executable mismatch");
                });
                Check(!plan.Renderer.Held&&!File.Exists(marker)&&saved.SequenceEqual(File.ReadAllBytes(file)),
                    "rewrite held without editing policy or profile");
            }
            using(var plan=new AutoInstall.SetupChoice(home,game,effect)){
                plan.Renderer.Read(false,null);
                using(var writer=File.Open(exe,FileMode.Open,FileAccess.Write,FileShare.ReadWrite|FileShare.Delete))
                    Reject(()=>plan.Renderer.Read(true,null),"existing writer refuses approval");
                plan.Renderer.Read(true,null);
                string dir=game.Dir;
                try{game.Dir=home;Reject(plan.Require,"changed setup directory");}
                finally{game.Dir=dir;}
                bool entered=false;
                Reject(()=>plan.ApplyReviewed(p=>{
                    p.CheckTarget(home,game,effect);
                    entered=true;
                    Reject(()=>{using(File.OpenWrite(exe)){}},"write after setup approval");
                    Reject(()=>File.Move(exe,exe+".moved"),"rename during setup");
                    throw new IOException("fixture veto");
                }),"setup callback failure");
                Check(entered&&!plan.Renderer.Held,"lease released before error display");
                Reject(plan.Require,"replay after failure");
            }
            using(File.Open(exe,FileMode.Open,FileAccess.Write,FileShare.None)){}
        }
        using(var plan=new AutoInstall.SetupChoice(home,game,AutoInstall.SetupEffect.Pause)){
            plan.Renderer.Read(false,null);
            plan.Renderer.Read(true,null);
            string result=plan.ApplyReviewed(p=>{
                p.Commit();
                Reject(()=>{using(File.OpenWrite(exe)){}},"lease through work after pause");
                return "saved";
            });
            Check(result=="saved"&&!plan.Renderer.Held&&File.Exists(marker),"lease released before success display");
            using(File.Open(exe,FileMode.Open,FileAccess.Write,FileShare.None)){}
        }
        AutoInstall.PrepareResume(home,game)();
        Console.WriteLine("PASS Setup renderer proof for install removal and fallback rejects rewrites and protects the entire action");
    }
    static void ReviewSetup(string home,Game g,string marker,string file,string exe){
        var install=AutoInstall.SetupEffect.Install;
        var pause=AutoInstall.SetupEffect.Pause;
        var fallback=AutoInstall.SetupEffect.Fallback;
        string previous=g.Exe,previousDir=g.Dir;
        var leases=new System.Collections.Generic.List<AutoInstall.SetupChoice>();
        try{
            g.Exe=null;
            Reject(()=>new AutoInstall.SetupChoice(home,g,install),"missing renderer");
            g.Exe=exe;g.Dir=Path.GetDirectoryName(exe);
            SetupProtection(home,g,marker,file,exe);
            Func<AutoInstall.SetupEffect,AutoInstall.SetupChoice> approved=effect=>{
                var choice=new AutoInstall.SetupChoice(home,g,effect);
                leases.Add(choice);
                choice.Renderer.Read(false,null);
                choice.Renderer.Read(true,null);
                return choice;
            };
            var review=approved(install);
            Check(review.Summary.Contains("Automatic stays"),"install scope shown");
            Reject(()=>review.CheckTarget(home,g,fallback),"wrong action");
            Reject(()=>review.CheckTarget(home+"-other",g,install),"wrong home");
            string original=g.Exe;
            try{
                g.Exe=original+".changed";
                Reject(review.Require,"changed rendering path");
            }finally{g.Exe=original;}
            review.Require();
            AutoInstall.Hold(home,g,true);
            Reject(review.Require,"new hold after preview");
            Reject(review.Installed,"late hold after payload");
            Check(File.Exists(marker),"hold retained after installation conflict");
            var resume=approved(install);
            Check(resume.Summary.Contains("Paused → Automatic"),"explicit return to automatic");
            var replacement=marker+".swap";
            File.Copy(marker,replacement);
            File.Replace(replacement,marker,null);
            Reject(resume.Require,"same-content hold replacement");
            approved(install).Installed();
            Check(!File.Exists(marker),"reviewed install clears original hold");
            var removal=approved(pause);
            Check(removal.Summary.Contains("Automatic → Paused"),"removal effect");
            File.WriteAllText(marker,"external hold");
            Reject(()=>removal.Commit(),"new hold during removal");
            Reject(()=>approved(install),"cannot silently clear unknown hold");
            var keep=approved(pause);
            Check(keep.Summary.Contains("Unrecognized hold stays"),"existing hold shown");
            keep.Commit();
            Check(File.ReadAllText(marker)=="external hold","manual hold survives removal");
            Reject(()=>keep.Commit(),"no repeated commit");
            AutoInstall.PrepareResume(home,g)();
            var adaptive=approved(fallback);
            Check(adaptive.Summary.Contains("optical flow")&&adaptive.Summary.Contains("unverified"),"fallback scope");
            var paused=adaptive.Commit();
            paused.Require(marker);
            var bytes=File.ReadAllBytes(file);
            var ls=new Lossless(file);
            File.WriteAllText(marker,"manual change");
            bool invoked=false;
            Reject(()=>AutoInstall.SaveManual(home,g,ls,exe,false,null,false,paused,delegate{invoked=true;}),"fallback after replaced pause");
            Check(!invoked&&File.ReadAllText(marker)=="manual change"&&File.ReadAllBytes(file).SequenceEqual(bytes),"no stale fallback write");
            AutoInstall.PrepareResume(home,g)();
            Console.WriteLine("PASS Setup review installation, pause, changed identity and fallback receipt");
        }finally{
            foreach(var lease in leases)lease.Dispose();
            g.Exe=previous;g.Dir=previousDir;
        }
    }

    internal static void Run(string home,Game g,string file,string exe){
        CommitConflicts(home);
        InterruptedChoice(home);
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
        ReviewSetup(home,g,marker,file,exe);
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
        SharedScalingTests.Rewrite(exe,delegate{
            Reject(stale.ApplyNative,"executable content changed before native preference");
            Check(File.ReadAllBytes(file).SequenceEqual(before)&&!AutoInstall.Held(home,g),"stale native request preserved setup");
        });
        Console.WriteLine("PASS prefer native keeps profile and game choice after same-stamp executable rewrite");
        AutoInstall.Hold(home,g,true);
        Reject(stale.ApplyNative,"late user edit after native preview");
        Check(File.ReadAllBytes(file).SequenceEqual(before)&&AutoInstall.Held(home,g),"manual edit survives");
        AutoInstall.Hold(home,g,false);
        stale=ScalingReview.Native(home,g,new Lossless(file));
        File.AppendAllText(file," ");
        Reject(stale.ApplyNative,"late rule edit after native preview");
        Check(!AutoInstall.Held(home,g)&&File.ReadAllBytes(file).Length==before.Length+1,"new rule survives");
        File.WriteAllBytes(file,before);
        var matching=ScalingReview.Native(home,g,new Lossless(file));
        matching.ApplyNative();
        matching.VerifySaved();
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
        g.ReadProfile(null);
        g.Info.Protected=true;
        try{
            var plan=new AutoInstall.InGamePlan(home,g);
            Check(!plan.Request&&plan.Description.Contains("Automatic")&&plan.Description.Contains("Output remains unverified")&&
                !plan.Description.Contains("DLSS FG"),"manual plan cannot promise a native generator");
            File.WriteAllText(marker,"manual preference");
            Reject(()=>plan.Apply(),"new hold after confirmation");
            Check(File.ReadAllText(marker)=="manual preference","late hold retained");
            var stalePlan=new AutoInstall.InGamePlan(home,g);
            g.ReadProfile(ls);
            Reject(()=>stalePlan.Apply(),"changed rule after confirmation");
            g.ReadProfile(null);
            var currentPlan=new AutoInstall.InGamePlan(home,g);
            var verify=currentPlan.Apply();
            verify();
            Check(AutoInstall.Choice(home,g,null)==ScalingChoice.PreferGame,"confirmed in-game preference");
            File.WriteAllText(marker,"other preference");
            Reject(verify,"post-choice change before graphics request");
            Check(File.ReadAllText(marker)=="other preference","follow-up never restores a replaced choice");
            AutoInstall.PrepareResume(home,g)();
        }finally{g.Info.Protected=false;g.ReadProfile(ls);}
        Console.WriteLine("PASS Choice review rejects late holds, changed profiles and graphics follow-up drift");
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
        foreach(bool abort in new[]{false,true}){
            byte[] replacement=null;
            Reject(()=>AutoInstall.SaveManual(home,g,ls,exe,false,delegate{
                replacement=File.ReadAllBytes(marker);
                var copy=marker+".swap";
                File.WriteAllBytes(copy,replacement);
                File.Replace(copy,marker,null);
                if(abort)throw new IOException("profile failed after replacement");
            }),"new incarnation during profile commit or rollback");
            Check(replacement!=null&&File.ReadAllBytes(marker).SequenceEqual(replacement)&&
                AutoInstall.Choice(home,g,exe)==ScalingChoice.Paused,"replacement survives profile completion or rollback");
            AutoInstall.Hold(home,g,false);
        }
        Console.WriteLine("PASS Choice commit and rollback retain byte-identical external replacement");
        File.WriteAllBytes(marker,saved);
        AutoInstall.Hold(home,g,false);
        Check(!AutoInstall.Held(home,g)&&AutoInstall.Choice(home,g,exe)==ScalingChoice.Auto,"resume auto");
        Console.WriteLine("PASS preference isolation, stale and invalid filters, removal, rollback, legacy pause and resume");
    }
}
