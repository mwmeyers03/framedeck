using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml.Linq;

// Compiled only into FrameDeck.Tests. No process control, real LS XML or
// signed-plugin substitute. All files belong to a unique synthetic library.
partial class Lossless {
    internal Action<string,bool> Interleave;
    partial void BeforeProfileWrite(bool reverting){
        if(Interleave!=null)Interleave(path,reverting);
    }
}
sealed partial class InstallWatch {
    internal HealthRepair QueuedRepair(string key){return repairs[key];}
}
static class HealthRepairTests {
    static void Check(bool ok,string why){if(!ok)throw new Exception("Health repair: "+why);}
    static void Reject(Action attempt,string why,string expected=null){
        try{attempt();}catch(IOException ex){if(expected!=null&&ex.Message!=expected)throw;return;}
        throw new Exception("Health repair allowed "+why);
    }
    const string Empty="<Settings><GameProfiles><Profile><Title>Default</Title><AutoScale>false</AutoScale><FrameGeneration>LSFG4</FrameGeneration><LSFG3Mode1>FIXED</LSFG3Mode1><LSFG3Target>120</LSFG3Target><ScalingType>Off</ScalingType></Profile></GameProfiles></Settings>";
    static string Profile {get{return Lossless.FileName;}}
    static Lossless Read(){return new Lossless(Profile);}
    static void SetupBoundaries(string home,Game g,string exe){
        var consent=AutoInstall.Load(home);
        var before=File.ReadAllBytes(Profile);
        var plan=new Router.SetupPlan(g,Route.Adaptive,Read());
        Check(plan.Renderer==exe&&plan.EditsProfiles&&Router.Choose(home,g,Read())==Route.Adaptive,"automatic route fixture");
        // Measure only the two reads and identity checks on the warm
        // disposable test executable, never a user's game or profile.
        var proofFixture=Read();
        var timer=Stopwatch.StartNew();
        for(int sample=0;sample<6;sample++){
            timer.Restart();
            var pendingProof=new Router.SetupPlan(g,Route.Adaptive,proofFixture);
            double previewMs=timer.Elapsed.TotalMilliseconds;
            timer.Restart();
            pendingProof.Protected(delegate{});
            timer.Stop();
            if(sample>0)Console.WriteLine(String.Format(System.Globalization.CultureInfo.InvariantCulture,
                "SETUPPROOF sample={0} bytes={1} plan_ms={2:F3} approval_ms={3:F3}",
                sample,new FileInfo(exe).Length,previewMs,timer.Elapsed.TotalMilliseconds));
        }
        var warnings=new List<string>();
        try{
            Lossless.FixtureHelperOpen=true;
            Check(Router.Run(home,null,new List<Game>{g},warnings)==0&&warnings.Count==1&&
                g.Decision==Lossless.ProfileWait&&File.ReadAllBytes(Profile).SequenceEqual(before),"busy helper defers writes");
        }finally{Lossless.FixtureHelperOpen=false;}

        var independent=new Game{AppId="12345",Name="Elsewhere",Root=Path.Combine(home,"Another"),Decision="Independent"};
        var keep=new Router.SetupPlan(independent,Route.Encore,null);
        var existing=Read();
        existing.EditSelected(g,exe,240);
        var detach=new Router.SetupPlan(g,Route.Upgrade,existing);
        var mixed=new List<Router.SetupPlan>{plan,keep,detach};
        warnings.Clear();
        Check(Router.DeferProfileEdits(mixed,warnings)==2&&mixed.SequenceEqual(new[]{keep})&&
            warnings.Count==1&&independent.Decision=="Independent","preserve unrelated setup and report once");
        var noRule=new Router.SetupPlan(g,Route.Encore,Read());
        Reject(()=>noRule.RequireRule(existing),"new rule substituted under independent plan");
        Reject(()=>detach.RequireRule(Read()),"rule vanished before detach");
        var replacement=Read();
        replacement.EditSelected(g,exe,144);
        Reject(()=>detach.RequireRule(replacement),"target changed before detach");

        var backups=Directory.GetFiles(home,"*.bak").Length;
        SharedScalingTests.Rewrite(exe,delegate{
            Reject(()=>plan.AddProfile(home,consent,Read(),240,false),"same metadata before automatic addition",RendererReceipt.Changed);
            Reject(()=>plan.AddProfile(home,consent,Read(),240,false),"retry cannot reset approval",RendererReceipt.Changed);
        });
        using(File.Open(exe,FileMode.Open,FileAccess.Write,FileShare.ReadWrite|FileShare.Delete)){
            Reject(()=>plan.AddProfile(home,consent,Read(),240,false),"editor open before approval");
        }
        Check(File.ReadAllBytes(Profile).SequenceEqual(before)&&Directory.GetFiles(home,"*.bak").Length==backups,
            "early conflict leaves XML and backup set untouched");
        foreach(var route in new[]{Route.Encore,Route.Upgrade}){
            var install=new Game{AppId=g.AppId,Root=g.Root,Install=g.Install,Exe=exe,Dir=Path.GetDirectoryName(exe)};
            var switchPlan=new Router.SetupPlan(install,route,existing);
            bool entered=false;
            SharedScalingTests.Rewrite(exe,delegate{
                Reject(()=>switchPlan.Protected(()=>entered=true),"same metadata before switch",RendererReceipt.Changed);
            });
            Check(!entered,"changed renderer cannot detach a rule");
            Reject(()=>switchPlan.Protected(delegate{
                entered=true;
                switchPlan.RequireRenderer();
                Reject(()=>File.Move(exe,exe+".other"),"replacement between detachment and install");
                Reject(()=>{using(File.OpenWrite(exe)){}},"writer during switch");
                Reject(()=>switchPlan.Protected(()=>{}),"nested action");
                try{throw new IOException("simulated switch error");}
                finally{Reject(()=>{using(File.OpenWrite(exe)){}},"writer during recovery");}
            }),"switch veto","simulated switch error");
            Check(entered,"switch passed proof on original bytes");
            using(File.Open(exe,FileMode.Open,FileAccess.Write,FileShare.None)){}
        }
        Reject(()=>keep.Protected(()=>{}),"unbound independent route");
        Console.WriteLine("PASS Automatic setup guards same-stamp rewrites, switch, recovery, reentry and release");
        Action<Action> conflict=mutate=>{
            var pending=Read();
            bool reached=false;
            pending.Interleave=delegate{reached=true;mutate();};
            Reject(()=>plan.AddProfile(home,consent,pending,240,false),"automatic setup changed at commit");
            Check(reached&&!pending.Saved&&File.ReadAllBytes(Profile).SequenceEqual(before),"late conflict leaves XML untouched");
        };
        conflict(()=>AutoInstall.Hold(home,g,true));
        Check(AutoInstall.Held(home,g),"manual choice kept");
        AutoInstall.Hold(home,g,false);
        conflict(()=>AutoInstall.Save(home,null));
        Check(!AutoInstall.Full(home),"disabled automation preserved");
        AutoInstall.External(home);
        conflict(()=>DiscoveryTests.Manifest(g.Install.FileName,"90"));
        DiscoveryTests.Manifest(g.Install.FileName,g.Install.Build);
        string marker=Path.Combine(g.Root,"optiscaler.ini");
        conflict(()=>File.WriteAllText(marker,"user"));
        Check(File.ReadAllText(marker)=="user","competing generator preserved");
        File.Delete(marker);
        var copy=Path.Combine(home,"other-renderer.exe");
        File.Copy(exe,copy);
        using(var writer=File.Open(copy,FileMode.Open,FileAccess.Write,FileShare.ReadWrite|FileShare.Delete))
            Reject(()=>AdaptiveCoverage.SaveRules(Read(),new[]{exe,copy},delegate{throw new Exception("admitted writer");}),"second renderer busy");
        using(File.Open(exe,FileMode.Open,FileAccess.Write,FileShare.None)){}
        var batch=Read();
        batch.EditSelected(g,exe,240);
        AdaptiveCoverage.SaveRules(batch,new[]{exe,copy,exe},delegate{
            foreach(var path in new[]{exe,copy})Reject(()=>{using(File.OpenWrite(path)){}}, "renderer changed at commit");
        });
        batch.RevertLastSave();
        using(File.Open(copy,FileMode.Open,FileAccess.Write,FileShare.None)){}
        var valid=Read();
        valid.Interleave=delegate{Reject(()=>{using(File.OpenWrite(exe)){}}, "renderer unlocked before commit");};
        plan.AddProfile(home,consent,valid,240,false);
        Check(Read().OwnedTarget(g)==240&&Read().OwnedPath(g)==exe,"automatic setup succeeds after fresh checks");
        var approved=File.ReadAllBytes(Profile);
        SharedScalingTests.Rewrite(exe,delegate{
            Reject(valid.RevertLastSave,"changed renderer before automatic rollback",RendererReceipt.Changed);
            Check(valid.Saved&&File.ReadAllBytes(Profile).SequenceEqual(approved),"blocked rollback leaves saved rule");
        });
        valid.RevertLastSave();
        g.ReadProfile(Read());
        Check(File.ReadAllBytes(Profile).SequenceEqual(before),"test restored original profile");
        var original=File.ReadAllBytes(exe);
        var written=File.GetLastWriteTimeUtc(exe);
        try{
            using(var large=File.OpenWrite(exe))large.SetLength(HealthRepair.MaxRendererBytes+1);
            warnings.Clear();
            Check(Router.Run(home,null,new List<Game>{g},warnings)==0&&warnings.Count==1&&
                warnings[0].Contains("128 MiB")&&g.AutomaticSetupStopped,"oversize held with manual action");
            Check(!AdaptiveCoverage.Eligible(home,g,Hardware.Current)&&File.ReadAllBytes(Profile).SequenceEqual(before),
                "failed setup cannot fall through to another writer");
            using(File.Open(exe,FileMode.Open,FileAccess.Write,FileShare.None)){}
            warnings.Clear();
            try{
                Lossless.FixtureHelperOpen=true;
                Check(Router.Run(home,null,new List<Game>{g},warnings)==0&&warnings.Count==1&&
                    warnings[0].Contains(Lossless.ProfileWait),"busy helper defers before content read");
            }finally{Lossless.FixtureHelperOpen=false;}
        }finally{
            File.WriteAllBytes(exe,original);
            File.SetLastWriteTimeUtc(exe,written);
        }
        Check(!g.AutomaticSetupStopped&&AdaptiveCoverage.Eligible(home,g,Hardware.Current),"new pass can recover");
        Console.WriteLine("PASS Automatic setup size boundary, no secondary writer, helper wait and fresh retry");
        Console.WriteLine("PASS Independent setup, rule drift, late choice, disabled automation, moved build and generator at commit");
        Console.WriteLine("PASS Batch holds all renderers across validation and releases on admission failure and success");
    }
    static void FailedSwitch(string home,Game g,string exe){
        var previous=g.Exe;
        var dir=g.Dir;
        bool scope=g.AutoScaleScope;
        var held=g.SetupBlocked;
        var file=Path.Combine(home,"switch-recovery.xml");
        try{
            g.AutoScaleScope=false;
            var seed=Read();
            seed.EditSelected(g,exe,240);
            File.WriteAllBytes(file,seed.SerializeSettings());
            g.Exe=exe;g.Dir=Path.GetDirectoryName(exe);
            var original=File.ReadAllBytes(file);
            var ls=new Lossless(file);
            Check(ls.Enabled(g)&&!ls.IsShared(g)&&ls.OwnedPath(g)==exe,"individual recovery fixture");
            var plan=new Router.SetupPlan(g,Route.Encore,ls);
            plan.Protected(delegate{
                Action verify=delegate{
                    plan.RequireRenderer();
                    if(AutoInstall.Held(home,g))throw new IOException("New manual hold.");
                };
                ls.BindRenderer(exe);
                ls.Edit(g,exe,0,true);
                ls.Save(verify);
                var detached=File.ReadAllBytes(file);
                Check(ls.Saved&&!new Lossless(file).Enabled(g),"rule detached for switch");
                Action recover=()=>Router.RecoverSwitch(g,false,ls,exe,verify);
                Action<Action,string> refused=(change,why)=>{
                    bool reached=false;
                    ls.Interleave=delegate(string path,bool undo){
                        Check(undo&&path==file,"recovery boundary");
                        reached=true;
                        change();
                    };
                    try{recover();throw new Exception("Unsafe switch restore "+why);}
                    catch(Router.RecoveryHeld ex){
                        Check(reached&&ex.Message.Contains("LSFG restore held")&&ls.Saved&&
                            File.ReadAllBytes(file).SequenceEqual(detached),"hold preserves detached XML "+why);
                        g.StopAutomaticSetup(ex);
                    }finally{ls.Interleave=null;}
                };
                foreach(string name in new[]{"optiscaler.ini","version.dll","FrameDeck-Encore.txt"}){
                    string path=Path.Combine(g.Dir,name);
                    Check(!File.Exists(path),"clean generator fixture");
                    refused(()=>File.WriteAllText(path,"external"),name);
                    Check(File.ReadAllText(path)=="external","generator untouched");
                    File.Delete(path);
                }
                var row=SetupResult.Describe(g,Hardware.Current,null);
                Check(row.Finding==SetupFinding.RecoveryHeld&&row.Detail.Contains("LSFG"),"actionable recovery state");
                refused(()=>AutoInstall.Hold(home,g,true),"manual choice");
                Check(AutoInstall.Held(home,g),"late pause preserved");
                AutoInstall.Hold(home,g,false);
                var build=g.Install.Build;
                refused(()=>DiscoveryTests.Manifest(g.Install.FileName,"901"),"updated install");
                DiscoveryTests.Manifest(g.Install.FileName,build);
                using(var self=Process.GetCurrentProcess()){
                    var other=self.MainModule.FileName;
                    try{refused(()=>g.Shipping.Add(other),"running game");}
                    finally{g.Shipping.Remove(other);}
                }
                try{refused(()=>Lossless.FixtureHelperOpen=true,"helper opened");}
                finally{Lossless.FixtureHelperOpen=false;}
                string marker=Path.Combine(Directory.CreateDirectory(RuntimeSet.Backup(g)).FullName,"active.txt");
                Check(!File.Exists(marker),"no earlier runtime marker");
                refused(()=>File.WriteAllText(marker,"different update"),"pending runtime");
                Check(File.ReadAllText(marker)=="different update","foreign runtime preserved");
                File.Delete(marker);
                File.AppendAllText(file," ");
                var external=File.ReadAllBytes(file);
                Reject(recover,"edited XML");
                Check(ls.Saved&&File.ReadAllBytes(file).SequenceEqual(external),"external XML preserved");
                File.WriteAllBytes(file,detached);
                recover();
                Check(!ls.Saved&&File.ReadAllBytes(file).SequenceEqual(original)&&new Lossless(file).OwnedTarget(g)==240,
                    "verified restore returns exact rule");
            });
            using(File.Open(exe,FileMode.Open,FileAccess.Write,FileShare.None)){}
        }finally{g.Exe=previous;g.Dir=dir;g.AutoScaleScope=scope;g.SetupBlocked=held;}
        Console.WriteLine("PASS Interrupted switch rechecks generator, runtime, install, hold, process and XML before exact recovery");
    }
    static void LateGenerator(string home,InstallWatch watch,Game g,string exe){
        string before=File.ReadAllText(Profile);
        var proposed=Read();
        g.AutoScaleScope=true;
        string identity=SettingsSweep.Identity(exe);
        Action validate=()=>AdaptiveCoverage.VerifyAddition(home,watch,g,proposed,exe,identity);
        proposed.EditSelected(g,exe,240);
        foreach(string marker in new[]{"optiscaler.ini","version.dll"}){
            string file=Path.Combine(g.Root,marker);
            proposed.Interleave=delegate{File.WriteAllText(file,"existing");};
            Reject(()=>proposed.Save(validate),
                "competing generator after profile lock","Automatic setup or generation settings changed before saving.");
            Check(File.ReadAllText(Profile)==before&&File.ReadAllText(file)=="existing"&&!proposed.Saved,"late files untouched");
            File.Delete(file);
        }
        string build=g.Install.Build;
        proposed.Interleave=delegate{DiscoveryTests.Manifest(g.Install.FileName,"901");};
        Reject(()=>proposed.Save(validate),"late manifest update");
        DiscoveryTests.Manifest(g.Install.FileName,build);
        var renderer=File.ReadAllBytes(exe);
        var time=File.GetLastWriteTimeUtc(exe);
        proposed.Interleave=delegate{
            File.WriteAllBytes(exe,new byte[renderer.Length]);
            File.SetLastWriteTimeUtc(exe,time);
        };
        Reject(()=>proposed.Save(validate),"non executable with restored size and timestamp");
        File.WriteAllBytes(exe,renderer);File.SetLastWriteTimeUtc(exe,time);
        proposed.Interleave=delegate{
            File.WriteAllBytes(exe+".new",renderer);File.SetLastWriteTimeUtc(exe+".new",time);
            File.Replace(exe+".new",exe,null);
        };
        Reject(()=>proposed.Save(validate),"renderer replaced with same bytes");
        Check(!proposed.Saved&&File.ReadAllText(Profile)==before,"file races preserve XML");
        identity=SettingsSweep.Identity(exe);
        proposed.Interleave=null;
        Action overwrite=delegate{
            using(var writer=File.Open(exe,FileMode.Open,FileAccess.Write,FileShare.ReadWrite|FileShare.Delete)){
                writer.Position=renderer.Length-1;
                writer.WriteByte((byte)(renderer[renderer.Length-1]^1));
            }
        };
        Action move=()=>File.Move(exe,exe+".moved");
        using(var writer=File.Open(exe,FileMode.Open,FileAccess.Write,FileShare.ReadWrite|FileShare.Delete)){
            Reject(()=>AdaptiveCoverage.SaveRules(proposed,new[]{exe},delegate{throw new Exception("writer reached validation");}),
                "existing writer at missing-rule commit");
        }
        Reject(()=>AdaptiveCoverage.SaveRules(proposed,new[]{exe},delegate{
            validate();
            Reject(overwrite,"late edit before aborted save");
            throw new IOException("late veto");
        }),"ignored late veto","late veto");
        Check(!proposed.Saved&&File.ReadAllText(Profile)==before,"missing-rule veto preserves XML");
        using(File.Open(exe,FileMode.Open,FileAccess.Write,FileShare.None)){}
        bool checkedFinal=false;
        AdaptiveCoverage.SaveRules(proposed,new[]{exe},delegate{
            validate();
            Reject(overwrite,"in-place edit after final addition check");
            Reject(move,"replacement after final addition check");
            checkedFinal=true;
        });
        using(File.Open(exe,FileMode.Open,FileAccess.Write,FileShare.None)){}
        Check(checkedFinal&&Read().Enabled(g)&&File.ReadAllBytes(exe).SequenceEqual(renderer),"clear retry succeeds");
        Console.WriteLine("PASS missing-rule repair denies writers and replacement through the final save and releases on veto or success");
        proposed.RevertLastSave();
        Check(File.ReadAllText(Profile)==before,"revert after clear");
        Console.WriteLine("PASS repair locked XML rechecks generator, loader, Steam build, PE header and renderer identity before retry");
    }
    static void SharedConflict(Game g,InstallWatch watch,List<Game> games,Func<int> poll,string user){
        g.CheckedFiles=PostPlay.Installation(g);
        g.ShowPreference(GameFrameSettings.Capture(g));
        string saved=File.ReadAllText(Profile);
        Check(g.FGState==FgSetting.WaitingFile,"initial switch missing");
        File.WriteAllText(user,"[/Script/Test.TestGameUserSettings]\nbUseFSR3FrameGeneration=True\n");
        Check(poll()==0&&watch.Notice(g.Install.Key)==WatchNotice.SettingsChanged&&g.FGState==FgSetting.WaitingFile,
            "conflict noticed before UI refresh");
        var audit=watch.ReadChanges(games).Single();
        int invalidations=0;
        Action<Game> changed=game=>{Check(game==g,"correct link invalidated");invalidations++;};
        Check(audit.Apply(watch,changed)&&invalidations==1&&g.FGState==FgSetting.Conflict&&
            SetupResult.Describe(g,Hardware.Current,null).Title=="Conflicting settings","shared conflict published");
        Check(poll()==0&&watch.Notice(g.Install.Key)==null,"no recurring conflict notification");
        File.Delete(user);
        var manual=new PreferenceAudit(g,watch);
        manual.Read(System.Threading.CancellationToken.None);
        Check(manual.Apply(watch,changed)&&invalidations==2&&poll()==0&&g.FGState==FgSetting.WaitingFile,
            "shared conflict clears automatically");
        var unchanged=new PreferenceAudit(g,watch);
        unchanged.Read(System.Threading.CancellationToken.None);
        Check(unchanged.Apply(watch,changed)&&invalidations==2,"unchanged audits leave link cache intact");
        Check(File.ReadAllText(Profile)==saved&&!File.Exists(user),"readback never writes preferences");
        var home=RuntimeSet.Home;
        GameFrameSettings.SetAutomatic(home,false);
        AutoInstall.HoldGraphics(home,g,true);
        File.WriteAllText(user,"[/Script/Test.TestGameUserSettings]\nbEnableDLSSFG=True\n");
        string installation=g.CheckedFiles;
        g.CheckedFiles="obsolete";
        Check(poll()==0&&watch.ReadChanges(games).Single().Failed&&watch.Notice(g.Install.Key)==WatchNotice.Unreadable,
            "failed current audit surfaces stale installation");
        g.CheckedFiles=installation;
        Check(poll()==0&&watch.ReadChanges(games).Single().Apply(watch)&&g.FGState==FgSetting.Saved&&
            poll()==0&&poll()==0&&File.ReadAllText(Profile)==saved,"manual FG visible under holds without removing shared rule");
        File.Delete(user);
        AutoInstall.HoldGraphics(home,g,false);
        GameFrameSettings.SetAutomatic(home,true);
        Check(poll()==0&&watch.ReadChanges(games).Single().Apply(watch)&&g.FGState==FgSetting.WaitingFile,"readback after resume");
        var pending=Enumerable.Range(0,19).Select(i=>new Game()).ToList();
        var all=Enumerable.Range(0,3).SelectMany(i=>watch.NextReads(pending)).Distinct().Count();
        Check(all==pending.Count&&!watch.NextReads(new List<Game>()).Any(),"failed first batch cannot starve later rows");
        Console.WriteLine("PASS repair settings readback under manual holds, stale installation failure, recovery and fair rotation");
        Console.WriteLine("PASS repair shared LSFG conflict detected, refreshed and cleared without XML changes");
    }
    static void Diagnostics(string home,InstallWatch watch){
        var unavailable=new Game{Name="Unverified | game",Incomplete=true};
        var cached=new Game{Name="Cached\r\ngame",Deferred=true};
        var helper=new Game{Name="Helper",AppId="993090"};
        var text=new StringWriter();
        MonitorHealth.ReportRows(new[]{unavailable,cached,helper},home,watch,text);
        var lines=text.ToString().Split(new[]{Environment.NewLine},StringSplitOptions.RemoveEmptyEntries);
        Check(lines.Length==4&&lines[1].Contains("Unverified   game | Review | Check installation")&&
            lines[2].Contains("Cached  game | Other | Cached entry")&&
            lines[3]=="health_review=1 play_once=0 configured=0 other=1","diagnostic includes skipped identities");
        Console.WriteLine("PASS health report includes incomplete records and cached games, excludes helper and escapes separators");
    }
    static void Linked(string home,string root,string exe,Func<List<SteamInstall>> poll){
        string link=Path.Combine(root,"LinkedData");
        string other=Directory.CreateDirectory(Path.Combine(home,"Unrelated")).FullName;
        string marker=Path.Combine(other,"untouched.ini");
        File.WriteAllText(marker,"preserve");
        var index=new SteamInstall.ManifestIndex();
        Directory.CreateDirectory(Path.Combine(link,@"steamapps\common\Future"));
        var probe=Path.Combine(link,@"steamapps\appmanifest_987654321.acf");
        DiscoveryTests.Manifest(probe,"17");
        Check(SteamInstall.Read(probe,false,index)!=null,"cache ordinary fixture");
        Directory.Move(Path.Combine(link,"steamapps"),Path.Combine(other,"steamapps"));
        Directory.Delete(link);
        var ps=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe"),
            "-NoProfile -NonInteractive -Command \"New-Item -ItemType Junction -Path $env:FD_LINK -Target $env:FD_TARGET -ErrorAction Stop | Out-Null\""){
            UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,RedirectStandardError=true};
        ps.EnvironmentVariables["FD_LINK"]=link;
        ps.EnvironmentVariables["FD_TARGET"]=other;
        using(var tool=Process.Start(ps)){
            Check(tool.WaitForExit(90000),"isolated junction helper timed out");
            if(tool.ExitCode!=0)throw new Exception("Junction test "+tool.ExitCode+" "+tool.StandardError.ReadToEnd());
        }
        Check((File.GetAttributes(link)&FileAttributes.ReparsePoint)!=0,"real junction");
        try{
            var scan=new Game{Root=root,AppId="987654321",Info=new SteamInfo{Id="987654321",Type="Game"}};
            scan.Inspect(true);
            Check(scan.Incomplete&&!scan.CanSelectExternal,"linked scan excluded");
            Check(scan.Gap==Game.ScanGap.Linked,"junction child reason");
            foreach(string folder in new[]{link,Path.Combine(link,"steamapps")}){
                var linkedRoot=new Game{Root=folder};
                linkedRoot.Inspect(true);
                Check(linkedRoot.Incomplete&&linkedRoot.Gap==Game.ScanGap.Linked&&!linkedRoot.Ready&&
                    !linkedRoot.CanChange&&linkedRoot.WalkFolders==0&&!linkedRoot.Reason.Contains(folder),
                    "linked installation and linked ancestor blocked before enumeration");
            }
            Console.WriteLine("PASS Scan rejects a real junction at the game root, above it and below it");
            Reject(()=>Game.CheckPath(link),"junction parent chain");
            var paths=new SettingsPathProbe();
            string absent=Path.Combine(root,"AbsentSettings","nested","options.ini");
            Check(paths.FilePresent(marker) && !paths.FilePresent(absent) && !paths.Folder(Path.GetDirectoryName(absent)),
                "ordinary files and absent folders stay usable");
            Reject(()=>paths.Folder(marker),"file in place of a settings folder");
            Reject(()=>paths.FilePresent(other),"folder in place of a settings file");
            Reject(()=>paths.FilePresent(Path.Combine(link,"AbsentSettings","options.ini")),"hidden junction on missing file");
            Reject(()=>GraphicsSwitch.Files(new[]{Path.Combine(link,"Missing")}).ToArray(),"missing settings below junction");
            Reject(()=>paths.Folder(Path.Combine(root,"..","nested")),"relative settings traversal");
            foreach(int code in new[]{5,21,32,53,87,123,206,1117,1167}) {
                bool held=false;
                try {SettingsPathProbe.Accept(UInt32.MaxValue,code,true,false);}
                catch(IOException ex){held=(ex.HResult&65535)==code;}
                Check(held,"preserve native settings access failure "+code);
            }
            Check(!SettingsPathProbe.Accept(UInt32.MaxValue,2,false,false) &&
                !SettingsPathProbe.Accept(UInt32.MaxValue,3,true,false),"only absent descendants are optional");
            Reject(()=>SettingsPathProbe.Accept(UInt32.MaxValue,3,true,true),"missing drive treated as optional");
            Reject(()=>SettingsPathProbe.Accept((uint)(FileAttributes.Offline|FileAttributes.Directory),0,true,false),"offline folder");
            Console.WriteLine("PASS Settings paths distinguish absent leaves, denied access, missing drives, real junction ancestors, wrong types and offline folders");
            Reject(()=>SteamInstall.Read(probe,false,index),"junction after warm manifest");
            Check(index.Hits==0,"linked manifest fails before cache lookup");
            Console.WriteLine("PASS manifest cache rejects replacement junction before reuse");
            Reject(()=>RendererFG.RecoveryFolder(link,Path.Combine(link,"pacing"),true),"linked Lichii recovery");
            Check(!Directory.Exists(Path.Combine(other,"pacing")),"no writes through recovery junction");
            Reject(()=>Lossless.Snapshot(Path.Combine(link,Path.GetFileName(marker))),"linked profile");
            string cfg=Path.Combine(Directory.CreateDirectory(Path.Combine(other,"config")).FullName,"qt-config.ini");
            string ini="[Renderer]\nbackend=1\nnvidia_dlss=false\nnvidia_dlss\\default=false\nframe_gen=false\nframe_gen\\default=false\nframe_gen_type=2\nframe_gen_type\\default=false\nframe_gen_target_rate=60\nframe_gen_target_rate\\default=false\n";
            File.WriteAllText(cfg,ini);
            string backups=Path.Combine(home,"alias-backup");
            Action<bool> alias=delegate{RendererFG.CheckAlias(link,other);};
            Reject(()=>RendererFG.StreamSave(backups,Path.Combine(link,@"config\qt-config.ini"),false,RendererFG.StreamMode.Adaptive,alias),"unresolved alias");
            Reject(()=>new RendererFG.ProfilePlan(false,false,Path.Combine(link,@"config\qt-config.ini"),Path.Combine(backups,"before.ini")),"unresolved FG-only alias");
            Directory.CreateDirectory(Path.Combine(home,@"wrong\config"));
            Reject(()=>RendererFG.CheckAlias(link,Path.Combine(home,"wrong")),"unknown target");
            RendererFG.StreamSave(backups,cfg,false,RendererFG.StreamMode.Adaptive,alias);
            Check(File.ReadAllText(cfg)==RendererFG.StreamTune(ini,RendererFG.StreamMode.Adaptive),"shared settings written once");
            RendererFG.StreamSave(backups,cfg,true,RendererFG.StreamMode.Unavailable,alias);
            Check(File.ReadAllText(cfg)==ini,"shared settings restored");
            string legacy=Path.Combine(backups,"before.ini");
            new RendererFG.ProfilePlan(false,false,cfg,legacy).Commit(alias);
            Check(File.ReadAllText(cfg)==RendererFG.Tune(false,ini),"resolved FG-only alias");
            new RendererFG.ProfilePlan(false,true,cfg,legacy).Commit(alias);
            Check(File.ReadAllText(cfg)==ini,"shared FG-only restore");
            Console.WriteLine("PASS Lichii synthetic junction target verification under exclusive lock, shared setup and rollback");
            Check(poll().Count==0&&poll().Count==0&&File.ReadAllText(marker)=="preserve","linked data preserved");
        }finally{Directory.Delete(link,false);}
        Check(File.ReadAllText(marker)=="preserve"&&SteamInstall.Regular(exe),"unrelated files unchanged");
        Console.WriteLine("PASS repair real Windows junction: incomplete scan, linked profile rejected and unrelated data unchanged");
    }
    static void Interleaving(Game g,string exe){
        string before=File.ReadAllText(Profile);
        int saves=0,undo=0;
        var edit=Read();edit.Edit(g,exe,0,true);
        edit.Interleave=delegate(string file,bool reverting){
            // These run after the final comparison, before the first write.
            // A second handle cannot write, delete or rename over the live one.
            string rival=file+".other";
            File.WriteAllText(rival,Empty);
            Reject(()=>File.WriteAllText(file,Empty),"late overwrite");
            Reject(()=>File.Replace(rival,file,null),"late replacement");
            Check(File.Exists(rival),"replacement was not committed");
            File.Delete(rival);
            if(reverting)undo++;else saves++;
        };
        edit.Save();
        string after=File.ReadAllText(Profile);
        byte[] afterBytes=File.ReadAllBytes(Profile);
        Check(saves==1&&before!=after&&!Read().Enabled(g),"locked save");
        File.AppendAllText(Profile," ");
        Reject(edit.RevertLastSave,"undo over prior edit");
        Check(File.ReadAllText(Profile)==after+" ","prior external edit retained");
        File.WriteAllBytes(Profile,afterBytes);
        edit.RevertLastSave();
        Check(undo==1&&File.ReadAllText(Profile)==before,"locked undo");
        var stale=Read();stale.Edit(g,exe,0,true);
        File.AppendAllText(Profile," ");
        Reject(stale.Save,"save over prior edit");
        Check(File.ReadAllText(Profile)==before+" ","prior write retained");
        File.WriteAllText(Profile,before);
        var corrupt=Read();corrupt.Edit(g,exe,0,true);
        var backups=Directory.GetFiles(Path.GetDirectoryName(Profile),"*.bak");
        corrupt.Save();
        string backup=Directory.GetFiles(Path.GetDirectoryName(Profile),"*.bak").Except(backups).Single();
        Check(File.ReadAllText(backup)==before,"durable preimage");
        File.WriteAllText(backup,Empty);
        Reject(corrupt.RevertLastSave,"tampered backup");
        Check(File.ReadAllText(Profile)==after,"no write from tampered backup");
        File.WriteAllText(Profile,before);
        Console.WriteLine("PASS repair interleaving: denied write + File.Replace inside Save and RevertLastSave, prior edits and changed backup preserved");
    }
    // The fixture substitutes only the signed-plugin validation step.
    static void FixtureCommit(this HealthRepair repair,Game g,string home,InstallWatch watch,Lossless ls,Action enable,List<Game> inventory=null){
        repair.Commit(g,home,watch,ls,delegate{},enable,inventory);
    }
    static void GameSettings(string home,Game g,InstallWatch watch,string exe){
        Hardware.Current=Hardware.Classify("NVIDIA GeForce RTX 5060");
        GameFrameSettings.SetAutomatic(home,true);
        foreach(var name in new[]{"nvngx_dlssg.dll","sl.dlss_g.dll"})File.Copy(exe,Path.Combine(g.Root,name));
        g.Inspect(true);g.LayoutMatched=true;g.Exe=exe;g.Dir=g.Plugin=g.Root;
        string user=Path.Combine(Directory.CreateDirectory(Path.Combine(g.Root,@"Saved\Config\Windows")).FullName,"GameUserSettings.ini");
        const string off="[/Script/Test.TestGameUserSettings]\nbEnableDLSSFG=False\nMusic=7\n";
        string on=off.Replace("False","True");
        string shared=File.ReadAllText(Profile);
        Func<HealthRepair> candidate=()=>HealthRepair.Candidate(home,watch,g,Hardware.Current,Read(),GameFrameSettings.Automatic(home));
        Func<HealthRepair> plan=delegate{
            var found=candidate();
            return found==null?null:found.Plan(new List<Game>{g});
        };
        var builds=new List<SteamInstall>{g.Install};
        var games=new List<Game>{g};
        Func<int> poll=()=>watch.Changes(builds,games,home).Count;
        g.ReadProfile(Read());
        Check(GameFrameSettings.Known(g)&&poll()==0&&plan()==null,"no switch until game creates file");
        SharedConflict(g,watch,games,poll,user);
        File.WriteAllText(user,off);
        Check(poll()==0&&poll()==1&&watch.Notice(g.Install.Key)==WatchNotice.Repair,"delayed preference enqueued");
        var enable=plan();
        Check(enable!=null&&enable.Action==HealthRepair.Kind.EnableFG,"disabled native preference");
        Reject(()=>enable.Run(home,watch,g,games),"unsigned fixture passed production validation");
        g.Inspect(true);g.LayoutMatched=true;g.Exe=exe;g.Dir=g.Plugin=g.Root;
        Check(enable.Matches(plan()),"restored synthetic metadata");
        Check(File.ReadAllText(user)==off&&File.ReadAllText(Profile)==shared,"failed validation preserved both files");
        File.WriteAllText(user,off.Replace("Music=7","Music=9"));
        Check(!enable.Matches(plan()),"changed preference fingerprint");
        Reject(()=>enable.FixtureCommit(g,home,watch,Read(),delegate{}),"changed setting after observation");
        File.WriteAllText(user,off);
        AutoInstall.HoldGraphics(home,g,true);Check(plan()==null,"manual FG pause");
        bool retry;WatchAction outcome;
        GameFrameSettings.Configure(g,home,out retry,out outcome);
        Check(!retry&&outcome==WatchAction.Preserved&&File.ReadAllText(user)==off,"held switch reports preservation");
        AutoInstall.HoldGraphics(home,g,false);
        GameFrameSettings.SetAutomatic(home,false);Check(plan()==null,"global preference pause");GameFrameSettings.SetAutomatic(home,true);
        AutoInstall.Hold(home,g,true);Check(plan()==null,"manual generator preference");AutoInstall.Hold(home,g,false);
        g.Info.Protected=true;Check(plan()==null,"protected game");g.Info.Protected=false;
        Check(enable.Matches(plan()),"same eligible choice resumed");
        Check(File.ReadAllText(Profile)==shared,"no edits while on hold");
        Console.WriteLine("PASS repair delayed graphics file, stable queue, unsigned plugin refusal, changed preference, holds and protected game");
        // Exercise the post-validation transaction separately. The synthetic
        // plugin pair above is unsigned and cannot authorize live edits.
        Reject(()=>enable.FixtureCommit(g,home,watch,Read(),delegate{throw new IOException("busy");}),"failed switch","busy");
        Check(File.ReadAllText(Profile)==shared&&File.ReadAllText(user)==off,"restore exact shared rule on failed switch");
        foreach(string marker in new[]{"optiscaler.ini","version.dll"}){
            string conflict=Path.Combine(g.Root,marker);
            var transaction=Read();
            string detached=null;
            transaction.Interleave=delegate(string file,bool reverting){
                if(reverting)File.WriteAllText(conflict,"existing");
            };
            Reject(()=>enable.FixtureCommit(g,home,watch,transaction,delegate{
                detached=File.ReadAllText(Profile);
                throw new IOException("busy");
            }),"generator appearing during rollback","Review frame generation before restoring Auto Scale. The original profile backup was kept.");
            Check(transaction.Saved&&!Read().Enabled(g)&&File.ReadAllText(Profile)==detached&&
                File.ReadAllText(conflict)=="existing"&&File.ReadAllText(user)==off,"late conflict leaves siblings, game and backup intact");
            File.Delete(conflict);
            File.WriteAllText(Profile,shared);g.ReadProfile(Read());
        }
        var replacement=Read();
        var stamp=File.GetLastWriteTimeUtc(exe);
        byte[] original=File.ReadAllBytes(exe);
        Action<int> mutate=offset=>{
            using(var writer=File.Open(exe,FileMode.Open,FileAccess.Write,FileShare.ReadWrite|FileShare.Delete)){
                writer.Position=offset;
                writer.WriteByte((byte)(original[offset]^1));
            }
            File.SetLastWriteTimeUtc(exe,stamp);
        };
        Action edit=()=>mutate(original.Length-1);
        var prior=SettingsSweep.Identity(exe);
        Action unexpected=delegate{throw new Exception("Unexpected callback without verified renderer");};
        Reject(()=>candidate().Commit(g,home,watch,replacement,unexpected,unexpected),"unproved candidate");
        var round=new InstallWatch();
        Check(String.Concat(Enumerable.Range(0,6).Select(i=>round.NextProof(new[]{"b","c","a"})))=="abcabc","fair proof rotation");
        using(var me=Process.GetCurrentProcess()){
            var busy=new List<Game>{new Game{Exe=me.MainModule.FileName}};
            Reject(()=>candidate().Plan(busy),"proof during gameplay");
            Reject(()=>enable.Commit(g,home,watch,replacement,unexpected,unexpected,busy),"commit during gameplay");
        }
        using(var large=File.OpenWrite(exe))large.SetLength(HealthRepair.MaxRendererBytes+1);
        Reject(()=>plan(),"oversized renderer",HealthRepair.TooLarge);
        Check(poll()==0&&watch.Notice(g.Install.Key).Detail==HealthRepair.TooLarge,"size hold cannot fall through");
        File.WriteAllBytes(exe,original);File.SetLastWriteTimeUtc(exe,stamp);
        Check(poll()==0,"fresh first observation after oversized hold");
        foreach(int offset in new[]{original.Length/2,original.Length-1}){
            mutate(offset);
            Check(SettingsSweep.Identity(exe)==prior&&Game.X64(exe,false),"metadata-preserving fixture is still a valid PE");
            Check(!enable.Matches(plan()),"different bytes invalidate the preview");
            Check(poll()==1&&watch.QueuedRepair(g.Install.Key).Matches(enable),"confirmation retained the first digest");
            var queued=watch.QueuedRepair(g.Install.Key);
            Reject(()=>queued.Commit(g,home,watch,replacement,unexpected,unexpected),"same-stamp edit",HealthRepair.RendererChanged);
            Check(!replacement.Saved&&File.ReadAllText(Profile)==shared&&File.ReadAllText(user)==off&&
                File.ReadAllBytes(exe)[offset]==(byte)(original[offset]^1),"content refusal leaves renderer and profiles untouched");
            File.WriteAllBytes(exe,original);File.SetLastWriteTimeUtc(exe,stamp);
        }
        Console.WriteLine("PASS full renderer digest rejects same-stamp middle and end edits before callbacks, busy and oversized holds, fair observation");
        edit();
        var changed=File.ReadAllBytes(exe);
        var fresh=plan();
        using(var writer=File.Open(exe,FileMode.Open,FileAccess.Write,FileShare.ReadWrite|FileShare.Delete)){
            Reject(()=>enable.Commit(g,home,watch,replacement,unexpected,unexpected),"permissive writer before validation");
        }
        Reject(()=>fresh.Commit(g,home,watch,replacement,delegate{
            Check(File.ReadAllBytes(exe).SequenceEqual(changed),"validator sees current bytes");
            Reject(edit,"interleaved write during failed validation");
            throw new IOException("fixture veto");
        },unexpected),"ignored validation failure","fixture veto");
        Check(!replacement.Saved&&File.ReadAllText(Profile)==shared&&File.ReadAllText(user)==off&&
            File.ReadAllBytes(exe).SequenceEqual(changed),"validation failure leaves newer edit and both profiles untouched");
        File.WriteAllBytes(exe,original);File.SetLastWriteTimeUtc(exe,stamp);
        Check(enable.Matches(plan()),"failed validation released the renderer");
        Console.WriteLine("PASS repair defers to an open writer and honors a final veto after a metadata-preserving edit");
        int stages=0;
        replacement.Interleave=delegate(string file,bool reverting){
            Reject(edit,"same-file edit inside locked XML write");
            Reject(()=>File.Move(exe,exe+".old"),"late renderer replacement");
            stages|=reverting?2:1;
        };
        Reject(()=>enable.Commit(g,home,watch,replacement,delegate{
            Reject(edit,"edit during final validation");
        },delegate{
            Reject(edit,"edit between detach and rollback");
            throw new IOException("switch failed");
        }),"unexpected switch","switch failed");
        Check(stages==3&&File.ReadAllBytes(exe).SequenceEqual(original)&&File.ReadAllText(Profile)==shared,
            "both writes protected, exact rollback");
        using(var writer=File.Open(exe,FileMode.Open,FileAccess.Write,FileShare.ReadWrite|FileShare.Delete)){
            Reject(()=>enable.FixtureCommit(g,home,watch,Read(),delegate{}),"existing renderer writer");
        }
        File.Move(exe,exe+".old");
        Reject(()=>enable.FixtureCommit(g,home,watch,Read(),delegate{}),"missing renderer");
        File.Copy(exe+".old",exe);
        Check(File.ReadAllText(Profile)==shared&&!enable.Matches(plan()),"replacement invalidates repair");
        File.Delete(exe);File.Move(exe+".old",exe);
        Check(enable.Matches(plan()),"original renderer remains eligible after release");
        Console.WriteLine("PASS repair excludes in-place writes through rollback, defers on existing writer or missing renderer and releases the handle");
        Console.WriteLine("PASS repair rejects a replacement renderer and keeps LSFG detached on a late generator or loader during rollback");
        Reject(()=>enable.FixtureCommit(g,home,watch,Read(),delegate{File.Delete(user);throw new IOException("missing");}),"missing switch","missing");
        Check(!Read().Enabled(g),"vanished setting leaves backup only");
        File.WriteAllText(Profile,shared);File.WriteAllText(user,off);
        Reject(()=>enable.FixtureCommit(g,home,watch,Read(),delegate{File.WriteAllText(user,on);throw new IOException("late failure");}),"late failure","late failure");
        Check(!Read().Enabled(g)&&File.ReadAllText(user)==on,"never re-enable after late success");
        File.WriteAllText(Profile,shared);g.ReadProfile(Read());
        var saved=plan();
        Check(saved!=null&&saved.Action==HealthRepair.Kind.SavedFG,"duplicate generator");
        var race=Read();
        using(var me=Process.GetCurrentProcess()){
            race.Interleave=delegate{games.Add(new Game{Exe=me.MainModule.FileName});};
            Reject(()=>saved.FixtureCommit(g,home,watch,race,delegate{},games),"late game start","Game or watch settings changed. Retrying later.");
            games.RemoveAt(1);
            Check(File.ReadAllText(Profile)==shared,"late process recheck preserved original");
        }
        Console.WriteLine("PASS repair final idle recheck rejects a process appearing after profile lock before write");
        saved.FixtureCommit(g,home,watch,Read(),delegate{throw new Exception("unexpected game edit");});
        Check(!Read().Enabled(g)&&File.ReadAllText(user)==on&&plan()==null&&poll()==0&&poll()==0,"duplicate removed once");
        GameFrameSettings.Configure(g,home,out retry,out outcome);
        Check(!retry&&outcome==WatchAction.SavedFG,"already enabled switch read back");
        var identified=GraphicsSwitch.Find(g);
        identified.ReaderIssue="Missing settings reader";
        bool verified;
        GraphicsSwitch.Status(identified,g.AppId,out verified);
        Check(!verified,"unavailable reader cannot report saved FG");
        string pending=user+".FrameDeck-DLSSFG-"+g.AppId+".bak.pending";
        File.WriteAllText(pending,"fixture");
        try{
            GameFrameSettings.Configure(g,home,out retry,out outcome);
            Check(!retry&&outcome==WatchAction.Checked,"unfinished override is not a verified request");
        }finally{File.Delete(pending);}
        Console.WriteLine("PASS watch outcome for held and saved switch, missing reader and interrupted override");
        File.WriteAllText(user,off);File.WriteAllText(Profile,shared);g.ReadProfile(Read());
        enable.FixtureCommit(g,home,watch,Read(),delegate{
            Check(GraphicsSwitch.Write(GraphicsSwitch.Find(g),g.AppId,false,delegate{}),"isolated graphics write");
        });
        Check(File.ReadAllText(user)==on&&!Read().Enabled(g)&&plan()==null&&poll()==0&&poll()==0,"switch readback and idle reruns");
        Console.WriteLine("PASS repair transaction: duplicate removed once, failed switch rollback, vanished settings, late success, verified FG readback and idle reruns");
    }
    internal static void Run(){
        string home=Path.GetDirectoryName(Profile);
        Check(Path.GetFileName(home).StartsWith("FrameDeck-LS-")&&!Directory.Exists(home),"unique isolated root");
        string old=RuntimeSet.Home;
        var gpu=Hardware.Current;
        try{
            Directory.CreateDirectory(home);RuntimeSet.Home=home;
            Hardware.Current=Hardware.Classify("NVIDIA GeForce RTX 3080");
            string apps=Path.Combine(home,"steamapps"),common=Path.Combine(apps,"common");
            string root=Directory.CreateDirectory(Path.Combine(common,"Future")).FullName;
            string exe=Path.Combine(root,"RepairFixture.exe");
            File.Copy(Assembly.GetExecutingAssembly().Location,exe);
            string manifest=Path.Combine(apps,"appmanifest_987654321.acf");
            DiscoveryTests.Manifest(manifest,"17");
            DiscoveryTests.Cache(home,Path.GetFileName(exe));
            File.WriteAllText(Path.Combine(apps,"libraryfolders.vdf"),"\"libraryfolders\"\n{\n\"path\" \""+home.Replace(@"\",@"\\")+"\"\n}\n");
            File.WriteAllText(Profile,Empty);
            AutoInstall.External(home);AdaptiveCoverage.Set(home,true);
            var watch=new InstallWatch{Drives=new[]{Path.GetPathRoot(home)}};
            watch.RememberResults(true);
            var entry=watch.Snapshot(common).Single();
            watch.Save(home);
            var info=SteamInfo.Load(home,new HashSet<string>{entry.Id})[entry.Id];
            var g=watch.Inspect(common,entry,info);
            var inventory=new List<Game>{g};
            Func<List<SteamInstall>> poll=()=>watch.Changes(watch.Snapshot(common),inventory,home);
            Game update=null;
            Func<List<SteamInstall>,string> scan=q=>watch.Scan(common,home,inventory,out update,q);
            Check(poll().Count==0&&poll().Count==1,"fresh install stable");
            string initial=scan(poll());
            Check(watch.Result(entry.Key).Action==WatchAction.VerifiedRule&&InstallWatch.Load(home).Result(entry.Key)==null,
                "verified setup history is local to this watch");
            Check(update!=null&&Read().IsShared(g)&&Read().OwnedTarget(g)==240&&InstallWatch.Load(home).Done.Contains(entry.Key),
                "first automatic install "+initial);
            inventory[0]=g=update;
            Check(poll().Count==0,"fresh installation idempotent");
            Console.WriteLine("PASS repair newly installed game: two sightings, automatic setup, persisted build and idle next check");
            File.WriteAllText(Profile,Empty);
            try{
                Lossless.FixtureHelperOpen=true;
                Check(poll().Count==0&&watch.Notice(entry.Key).Detail==Lossless.ProfileWait&&
                    WatchNotice.Reason(Lossless.ProfileWait)==Lossless.ProfileWait&&File.ReadAllText(Profile)==Empty,
                    "open helper waits with specific guidance");
            }finally{Lossless.FixtureHelperOpen=false;}
            Check(poll().Count==0,"first observation never writes");
            var queue=poll();
            Check(queue.Count==1&&watch.Notice(entry.Key)==WatchNotice.Repair,"stable missing rule");
            Check(SetupResult.Describe(g,Hardware.Current,watch.Notice(entry.Key)).Title=="Auto repair queued","health progress");
            var firstRule=watch.QueuedRepair(entry.Key);
            var pristine=File.ReadAllBytes(exe);
            var writtenAt=File.GetLastWriteTimeUtc(exe);
            var fileId=SettingsSweep.Identity(exe);
            var changed=(byte[])pristine.Clone();
            changed[changed.Length-1]^=1;
            File.WriteAllBytes(exe,changed);
            File.SetLastWriteTimeUtc(exe,writtenAt);
            Check(SettingsSweep.Identity(exe)==fileId&&Game.X64(exe,false),"same metadata and executable format");
            Reject(()=>firstRule.Run(home,watch,g,inventory),"missing rule accepted changed bytes",HealthRepair.RendererChanged);
            Check(File.ReadAllText(Profile)==Empty&&File.ReadAllBytes(exe).SequenceEqual(changed),"preserve earlier edit");
            File.WriteAllBytes(exe,pristine);
            File.SetLastWriteTimeUtc(exe,writtenAt);
            Console.WriteLine("PASS Missing rule recovery rejects same-size, same-stamp renderer edits before profile changes");
            using(var me=Process.GetCurrentProcess()){
                inventory.Add(new Game{Exe=me.MainModule.FileName});
                Check(scan(queue).Contains("Waiting")&&File.ReadAllText(Profile)==Empty,"active game");
                inventory.RemoveAt(1);
            }
            AutoInstall.Hold(home,g,true);
            Check(scan(queue).Contains("changed")&&File.ReadAllText(Profile)==Empty,"hold after scheduling");
            Check(watch.Result(entry.Key).Action==WatchAction.Recheck,"stale repair not reported as successful");
            Check(poll().Count==0&&poll().Count==0,"held choice idempotent");
            AutoInstall.Hold(home,g,false);
            File.WriteAllText(Profile,Empty.Replace("<ScalingType>Off</ScalingType>",""));
            Reject(()=>Read().EditSelected(g,exe,240),"incomplete profile format");
            File.WriteAllText(Profile,Empty);
            Check(poll().Count==0,"resume requires confirmation");queue=poll();
            string result=scan(queue);
            Check(watch.Result(entry.Key).Action==WatchAction.RestoredRule,"restored profile outcome");
            Check(update!=null&&Read().IsShared(g)&&Read().OwnedTarget(g)==240&&Read().OwnedPath(g)==exe,"first save "+result);
            inventory[0]=g=update;
            string configured=File.ReadAllText(Profile);
            int count=Directory.GetFiles(home,"*.bak").Length;
            Check(poll().Count==0&&poll().Count==0&&File.ReadAllText(Profile)==configured&&Directory.GetFiles(home,"*.bak").Length==count,"steady state");
            File.WriteAllText(Profile,Empty);
            Check(poll().Count==0&&poll().Count==1,"deleted profile rediscovered despite cached link");
            using(var locked=File.Open(Profile,FileMode.Open,FileAccess.Read,FileShare.Read)){
                result=scan(poll());
                Check(result.Contains("Retrying")&&update==null&&File.ReadAllText(Profile)==Empty,"locked profile retry "+result);
                Check(watch.Result(entry.Key).Action==WatchAction.Retry&&watch.Result(entry.Key).Failures==1,"failed write supersedes old result");
            }
            result=scan(poll());
            Check(update!=null&&File.ReadAllText(Profile)==configured&&watch.Notice(entry.Key)==null,"retry success "+result);
            Check(watch.Result(entry.Key).Action==WatchAction.RestoredRule&&watch.Result(entry.Key).Failures==1,
                "restoration after failed attempt");
            Console.WriteLine("PASS watch results from actual isolated setup, changed choice, restored rule, write failure, retry and session isolation");
            inventory[0]=g=update;
            Check(poll().Count==0&&poll().Count==0&&Directory.GetFiles(home,"*.bak").Length==count+1,"repair exactly once");
            Console.WriteLine("PASS repair Steam snapshot -> Health -> idle scan -> LSFG 4 shared 240, running process hold, deleted rule, lock retry, zero duplicate writes");
            Interleaving(g,exe);
            string custom=configured.Replace(Lossless.SharedTitle,"Personal profile");
            File.WriteAllText(Profile,custom);
            Check(poll().Count==0&&poll().Count==0&&File.ReadAllText(Profile)==custom,"custom profile");
            File.WriteAllText(Profile,"<broken>");
            Check(poll().Count==0&&File.ReadAllText(Profile)=="<broken>","malformed profile");
            File.WriteAllText(Profile,Empty);
            string mod=Path.Combine(root,"optiscaler.ini");File.WriteAllText(mod,"existing");
            Check(poll().Count==0&&poll().Count==0&&File.ReadAllText(mod)=="existing","new mod preserved");File.Delete(mod);
            g.Incomplete=true;Check(poll().Count==0&&poll().Count==0,"incomplete");g.Incomplete=false;
            g.Deferred=true;Check(poll().Count==0&&poll().Count==0,"excluded drive");g.Deferred=false;
            DiscoveryTests.Manifest(manifest,"17","6");Check(poll().Count==0&&poll().Count==0,"incomplete manifest");
            DiscoveryTests.Manifest(manifest,"17");
            var flags=File.GetAttributes(exe);
            try{
                File.SetAttributes(exe,flags|FileAttributes.Offline);
                Check(!SteamInstall.Regular(exe)&&poll().Count==0&&poll().Count==0,"offline exe");
            }finally{File.SetAttributes(exe,flags);}
            Check(File.ReadAllText(Profile)==Empty,"blocked states preserved");
            LateGenerator(home,watch,g,exe);
            Diagnostics(home,watch);
            Linked(home,root,exe,delegate{g.Inspect(true);return poll();});
            g.Inspect(true);
            Console.WriteLine("PASS repair preserves custom XML, malformed profiles, late mod, incomplete build, deferred drive and offline renderer");
            g.ReadProfile(Read());
            SetupBoundaries(home,g,exe);
            FailedSwitch(home,g,exe);
            var before=watch.Result(entry.Key);
            var batch=new InstallWatch.SetupBatch(watch);
            var untouched=File.ReadAllBytes(Profile);
            var noteList=new List<string>();
            var competing=new Game{Exe=exe.ToUpperInvariant()};
            var competingInventory=new List<Game>(inventory){competing};
            Check(AdaptiveCoverage.Apply(home,watch,inventory,competingInventory,noteList,batch:batch)==0&&
                noteList.Any(x=>x.Contains("Check duplicate installs"))&&!batch.Any&&
                File.ReadAllBytes(Profile).SequenceEqual(untouched),"shared automatic renderer must wait");
            var otherRoot=new Game{AppId=g.AppId,Root=Path.Combine(home,"Moved")};
            noteList.Clear();
            Check(AdaptiveCoverage.Apply(home,watch,inventory,new List<Game>(inventory){otherRoot},noteList,batch:batch)==0&&
                noteList.Any(x=>x.Contains("Check duplicate installs"))&&!batch.Any,"same game ID at another root must wait");
            var oldSnapshot=new Game{AppId=g.AppId,Root=g.Root,Install=g.Install,Exe=exe};
            var refreshed=new List<Game>(inventory){oldSnapshot};
            int backupCount=Directory.GetFiles(home,"*.bak").Length;
            int checks=0;
            AdaptiveCoverage.SelectionReady=delegate {
                checks++;
                Reject(()=>{using(File.OpenWrite(exe)){}}, "write during automatic selection");
                if(checks==1)inventory.Add(competing);
            };
            try {
                try {
                    Reject(()=>AdaptiveCoverage.Apply(home,watch,inventory,inventory,new List<string>(),true,batch:batch),
                        "second installation after selection");
                } finally { inventory.Remove(competing); }
                Check(checks==1&&!batch.Any&&watch.Result(entry.Key)==before&&
                    Directory.GetFiles(home,"*.bak").Length==backupCount&&
                    File.ReadAllBytes(Profile).SequenceEqual(untouched),"late duplicate preserved settings and batch");
                using(File.Open(exe,FileMode.Open,FileAccess.Write,FileShare.None)){}
                using(File.Open(exe,FileMode.Open,FileAccess.Write,FileShare.ReadWrite|FileShare.Delete)){
                    Reject(()=>AdaptiveCoverage.Apply(home,watch,inventory,inventory,new List<string>(),true,batch:batch),
                        "existing writer at selection");
                }
                Check(checks==1&&!batch.Any&&File.ReadAllBytes(Profile).SequenceEqual(untouched),"writer preserved automatic setup");
                Check(Directory.GetFiles(home,"*.bak").Length==backupCount,"no backup from deferred selection");
                Check(AdaptiveCoverage.Apply(home,watch,inventory,refreshed,new List<string>(),batch:batch)==1&&
                    batch.Any&&Read().OwnedPath(g)==exe&&Read().OwnedTarget(g)==240&&watch.Result(entry.Key)==before,
                    "bulk outcome waits for inventory publication");
                Check(checks==2,"one clean retry under lease");
                Check(Directory.GetFiles(home,"*.bak").Length==backupCount+1,"one backup from clean save after refresh");
            } finally { AdaptiveCoverage.SelectionReady=null; }
            using(File.Open(exe,FileMode.Open,FileAccess.Write,FileShare.None)){}
            Console.WriteLine("PASS automatic selection excludes writers, holds shared executables and late duplicates, releases and retries");
            batch.Publish(watch,true);
            var recorded=watch.Result(entry.Key);
            Check(recorded!=null&&recorded.FromScan&&recorded.Action==WatchAction.VerifiedRule&&recorded!=before,
                "bulk verified rule recorded");
            var again=new InstallWatch.SetupBatch(watch);
            Check(AdaptiveCoverage.Apply(home,watch,inventory,inventory,new List<string>(),batch:again)==0&&!again.Any,
                "idle scan never invents an outcome");
            again.Publish(watch,true);batch.Publish(watch,true);
            Check(watch.Result(entry.Key)==recorded,"single publication");
            Console.WriteLine("PASS batch automatic LSFG readback, inventory publication, unchanged scan and no duplicate result");
            File.WriteAllText(Profile,configured);
            // Eight total paths exercise the indexed watch snapshot. Repair
            // and rollback must still re-read a separate mutable profile.
            string siblings=String.Join(";",Enumerable.Range(1,7).Reverse().Select(i=>Path.Combine(home,"Sibling"+i,"Other.exe")));
            var pair=XDocument.Load(Profile);
            pair.Descendants("Path").Single().Value+=";"+siblings;
            pair.Save(Profile);
            GameSettings(home,g,watch,exe);
            Check(XDocument.Load(Profile).Descendants("Path").Single().Value==siblings,"sibling rules and order unchanged");
            Console.WriteLine("PASS repair indexed watch, rollback and removal preserve seven unrelated shared filters in order");
        }finally{
            Hardware.Current=gpu;RuntimeSet.Home=old;
            Directory.Delete(home,true);
        }
    }
}
