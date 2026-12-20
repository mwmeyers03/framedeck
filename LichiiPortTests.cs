using System;
using System.IO;
using System.IO.Compression;
using System.IO.MemoryMappedFiles;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Security.Cryptography;
using System.Threading;
using Plan=RendererFG.PortPlan;
using App=RendererFG.CurrentFour;

// All paths, support binaries, receipts and startup callbacks here are isolated.
// No test launches the content of a reviewed pack.
static class LichiiPortTests {
    static void Assert(bool ok,string why){if(!ok)throw new Exception("Lichii port: "+why);}
    static void Reject(Action action,string why){
        try{action();}catch(IOException){return;}
        throw new Exception("Expected refusal: "+why);
    }
    static string Hash(byte[] data){using(var input=new MemoryStream(data))return RuntimeSet.Sum(input);}
    static void Seal(string path,string text){
        byte[] data=ProtectedData.Protect(Encoding.ASCII.GetBytes(text),
            Encoding.ASCII.GetBytes("FrameDeck.Lichii.PortReview.v1"),DataProtectionScope.CurrentUser);
        File.WriteAllBytes(path,data);
    }
    static App Create(string root,string folder,string id,Dictionary<string,string> support,bool review,string sameExe=null){
        string pack=Path.Combine(folder,id+".fdpack");
        var exe=Encoding.ASCII.GetBytes("fixture program "+(sameExe??id));
        var switches=Encoding.ASCII.GetBytes("fixture switches "+id);
        using(var output=File.Create(pack))
        using(var archive=new ZipArchive(output,ZipArchiveMode.Create)){
            using(var target=archive.CreateEntry("lichii.exe").Open())target.Write(exe,0,exe.Length);
            using(var target=archive.CreateEntry("nx2_switches.txt").Open())target.Write(switches,0,switches.Length);
        }
        string digest=RuntimeSet.Hash(pack);
        if(review)Seal(Path.ChangeExtension(pack,".fdreview"),"FrameDeck Lichii 4x review 1\n"+id+"\n"+new string('a',40)+"\n"+
            new string('B',64)+"\n"+digest+"\n"+Hash(exe)+"\n"+Hash(switches)+"\n");
        return new App(root,pack,"Build "+id,digest,Hash(exe),Hash(switches),support,true,int.Parse(id.Split('.')[0]));
    }
    static void RunningEdition(string temp,Dictionary<string,string> files){
        var direct=Directory.CreateDirectory(Path.Combine(temp,"Lichii-715-Direct")).FullName;
        string logPath=Path.Combine(direct,"maintenance.jsonl");
        string record="{\"operation\":\"build-731-r1\",\"state\":\"DONE\",\"reason\":\"PRIVATE\"}\n";
        File.WriteAllText(logPath,record);
        Assert(RendererFG.DirectNotice(logPath).Contains("staged"),"no claim of deployment from a build");
        File.AppendAllText(logPath,record.Replace("DONE","HOLD"));
        Assert(RendererFG.DirectNotice(logPath).Contains("held")&&!RendererFG.DirectNotice(logPath).Contains("PRIVATE"),"hold supersedes old success");
        File.AppendAllText(logPath,"{");
        Assert(RendererFG.DirectNotice(logPath).Contains("unclear"),"partial log withheld");
        var entry=Path.Combine(direct,"lichii.exe");
        File.WriteAllText(entry,"fixture only");
        Directory.CreateDirectory(Path.Combine(direct,@"user\log"));
        Assert(RendererFG.DirectReportRoot(1,entry,temp)==null,"no mod marker");
        File.WriteAllText(Path.Combine(direct,"winmm.dll"),"fixture only");
        Assert(RendererFG.DirectReportRoot(1,entry,temp)==direct&&
            RendererFG.DirectReportRoot(2,entry,temp)==null&&
            RendererFG.DirectReportRoot(1,entry,direct)==null&&
            RendererFG.DirectReportRoot(1,Path.Combine(direct,"other.exe"),temp)==null&&
            RendererFG.DirectReportRoot(1,Path.Combine(temp,@"unrelated\lichii.exe"),temp)==null,
            "only one direct sibling with a known layout can supply renderer logs");
        Console.WriteLine("PASS standalone Lichii report location, missing runtime, siblings and ambiguity");
        string root=Directory.CreateDirectory(Path.Combine(temp,"report")).FullName;
        string saved=Directory.CreateDirectory(Path.Combine(root,"reviews")).FullName;
        string inbox=Directory.CreateDirectory(Path.Combine(root,"inbox")).FullName;
        var bundle=Create(root,root,"715",files,false);
        Func<Plan> read=()=>new Plan(bundle,saved,files,inbox);
        var running=Create(root,saved,"715.8",files,true);
        string exe=Path.Combine(running.Edition,"lichii.exe"),note;
        Assert(read().ReportRoot(1,exe,out note)==running.Edition&&note=="","current renderer before delivery");
        // Same executable bytes, different switches and therefore different log paths.
        var update=Create(root,inbox,"715.9",files,true,"715.8");
        var plan=read();
        Assert(plan.ReportRoot(1,exe.ToUpperInvariant(),out note)==running.Edition&&
            note.Contains("revision 8 is running")&&note.Contains("revision 9 is selected")&&
            plan.Resolve().SameRelease(update)&&!Directory.Exists(update.Edition),"new delivery leaves live renderer attached");
        Assert(plan.ReportRoot(1,Path.Combine(bundle.Edition,"lichii.exe"),out note)==bundle.Edition&&
            note.Contains("next launch"),"running bundle also survives redelivery");
        Assert(plan.ReportRoot(2,exe,out note)==null&&plan.ReportRoot(1,null,out note)==null&&
            plan.ReportRoot(1,Path.Combine(temp,"lichii.exe"),out note)==null&&
            plan.ReportRoot(1,Path.Combine(root,@"editions\unreviewed\lichii.exe"),out note)==null&&
            plan.ReportRoot(1,Path.Combine(root,"lichii.exe"),out note)==null,"ambiguous, stock and unknown renderers withheld");
        Assert(plan.ReportRoot(0,null,out note)==update.Edition&&note==""&&
            plan.ReportRoot(1,Path.Combine(update.Edition,"lichii.exe"),out note)==update.Edition&&note=="",
            "exit and restart select the new edition without a stale running label");
        bundle.Select(false,delegate{});
        Assert(read().ReportRoot(1,Path.Combine(root,"lichii.exe"),out note)==root&&
            read().ReportRoot(1,exe,out note)==null,"explicit separate library stays isolated");
        bundle.Select(true,delegate{});
        Create(root,inbox,"715.8",files,true,"different");
        Assert(read().ReportRoot(1,exe,out note)==null,"conflicting historical reviews cannot identify a running edition");
        Console.WriteLine("PASS Lichii running edition across delivery, next launch, exit, separate library and unknown paths");
    }
    static void Redelivery(Func<Plan> resolve,App app,byte[] archive,string saved,Action ready){
        Action idle=delegate{};
        string pack=Path.Combine(saved,Path.GetFileName(app.Pack));
        string marker=Path.ChangeExtension(pack,".fdreview"),receipt=RuntimeSet.Hash(marker);
        string switches=Path.Combine(app.Edition,"nx2_switches.txt");
        string prefs=Path.Combine(app.Edition,"RTX40MFG-UI.ini");
        File.WriteAllText(prefs,"manual option");
        Assert(resolve().Retain(idle).Resolve().Prepare(true,idle,ready)==0&&!File.Exists(pack),
            "working receipt-only release survives missing duplicate");
        File.WriteAllText(app.Pack,"bad copy");
        Assert(resolve().Retain(idle).Resolve().Prepare(true,idle,ready)==0&&!File.Exists(pack)&&
            File.ReadAllText(app.Pack)=="bad copy","working release ignores damaged duplicate without overwriting it");
        File.Delete(switches);
        Reject(()=>resolve().Resolve().Audit(idle),"damaged duplicate cannot repair missing switches");
        File.WriteAllBytes(app.Pack,archive);
        File.WriteAllText(pack,"foreign");
        Reject(()=>resolve().Retain(idle).Resolve().Audit(idle),"occupied retained path is not repairable");
        Assert(File.ReadAllText(pack)=="foreign"&&!File.Exists(switches),"existing archive untouched");
        File.Delete(pack);
        Assert(resolve().Resolve().Audit(idle).Contains("archive verified")&&!File.Exists(pack)&&!File.Exists(switches),
            "audit sees matching redelivery without writing");
        app.Select(false,idle);
        Assert(resolve().Retain(idle).Separate&&!File.Exists(pack),"redelivery respects separate choice");
        app.Select(true,idle);
        using(var cancel=new CancellationTokenSource()){
            bool stopped=false;
            try{resolve().Import(app.Pack,()=>cancel.Cancel(),cancel.Token);}
            catch(OperationCanceledException){stopped=true;}
            Assert(stopped&&!File.Exists(pack),"cancelled redelivery leaves receipt alone");
        }
        bool fault=false;
        try{resolve().Retain(()=>{throw new IOException("fixture I/O error",unchecked((int)0x8007045D));});}
        catch(IOException e){if(!Game.DiskFault(e))throw;fault=true;}
        Assert(fault&&!File.Exists(pack),"redelivery propagates disk errors");
        var stale=resolve();
        var repaired=stale.Retain(idle).Resolve();
        Assert(repaired.Pack==pack&&RuntimeSet.Hash(pack)==Hash(archive)&&repaired.Prepare(true,idle,ready)==1&&
            File.Exists(switches)&&File.ReadAllText(prefs)=="manual option","restore only the missing archive and switches");
        Reject(()=>stale.Recheck(),"only the publishing operation can accept the changed recovery path");
        Assert(resolve().Retain(idle).Resolve().Prepare(true,idle,ready)==0,"redelivery idempotent");
        File.Delete(pack);
        Directory.Move(app.Edition,app.Edition+".hold");
        resolve().SetPinned(true,idle);
        Assert(resolve().Retain(idle).Pinned&&!File.Exists(pack),"pinned bundled version never stages a redelivery");
        resolve().SetPinned(false,idle);
        Assert(resolve().LaunchSummary().Contains("Build 730")&&resolve().Resolve().Audit(idle).Contains("archive verified")&&
            !Directory.Exists(app.Edition)&&!File.Exists(pack),"redelivery ready before a missing edition is recreated");
        Assert(resolve().Retain(idle).Resolve().Prepare(true,idle,ready)==14&&File.Exists(pack)&&
            RuntimeSet.Hash(marker)==receipt&&File.ReadAllText(Path.Combine(app.Edition+".hold","RTX40MFG-UI.ini"))=="manual option",
            "restore missing edition from identical redelivery without changing original receipt or moved installation");
        Console.WriteLine("PASS Lichii receipt-only redelivery, damaged copies, cancellation, disk errors, choices, switches and missing edition");
    }
    // Exercise the production handoff, including migration from the real
    // bundled app and two successive owner-reviewed packages. All donors,
    // preferences and deliveries reside in this disposable fixture.
    static void Deliveries(string temp,Hardware gpu,string baseline,string earlier,string current){
        string root=Directory.CreateDirectory(Path.Combine(temp,"cycle")).FullName;
        string primary=Path.Combine(root,"reviews"),inbox=Path.Combine(temp,"incoming");
        var files=RendererFG.FourFiles();
        foreach(string name in files.Keys.ToArray()){
            string path=Path.Combine(root,name);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path,"mock "+name);
            files[name]=RuntimeSet.Hash(path);
        }
        const string prefs="RTX40MFG-UI.ini";
        File.WriteAllText(Path.Combine(root,prefs),"separate");
        var bundle=RendererFG.BundledLibrary().Fixture(root,baseline,files);
        Func<Plan> select=()=>new Plan(bundle,primary,files,inbox);
        Action<string> deliver=from=>{
            Directory.CreateDirectory(inbox);
            string receipt=Directory.GetFiles(from,"*.fdreview").Single();
            foreach(var item in new[]{Path.ChangeExtension(receipt,".fdpack"),receipt})
                File.Copy(item,Path.Combine(inbox,Path.GetFileName(item)));
        };
        int sent=0;
        Action idle=()=>{};
        Func<int,App> open=expected=>{
            var plan=select().Retain(idle);
            var chosen=plan.Resolve();
            var info=chosen.Info(gpu,false,null);
            int before=sent;
            var e=info.EnvironmentVariables;
            Assert(chosen.Prepare(true,idle,()=>{
                plan.Recheck();
                Assert(info.WorkingDirectory==chosen.Edition&&info.FileName==Path.Combine(chosen.Edition,"lichii.exe")&&
                    e["FRAMEDECK_VK_TARGET"]==info.FileName&&e["LICHII_PORTABLE_4X"]=="1"&&
                    e["LICHII_FRAMEDECK_STOCK_PROFILE"]=="1"&&e["EDEN_APPDATA_ROAMING"]==null&&
                    e["EDEN_STREAMLINE_DIR"]==Path.Combine(chosen.Edition,@"user\streamline")&&
                    !Directory.Exists(Path.Combine(chosen.Edition,@"user\config")),"exact managed launch contract");
                sent++;
            })==expected&&sent==before+1,"real package prepare count and simulated handoff");
            return chosen;
        };
        Assert(open(14)==bundle,"baseline delivery");
        deliver(earlier);
        var first=open(14);
        File.WriteAllText(Path.Combine(first.Edition,prefs),"my keys");
        deliver(current);
        var next=open(14);
        Assert(next.Edition!=first.Edition&&next.Edition!=bundle.Edition&&
            File.ReadAllText(Path.Combine(next.Edition,prefs))=="my keys","new reviewed delivery retains preferences");
        Directory.Move(inbox,inbox+"-retired");
        Assert(open(0).SameRelease(next),"unchanged after retiring the delivery folder");
        select().SetPinned(true,idle);
        Assert(open(0)==bundle,"real bundle rollback");
        select().SetPinned(false,idle);
        Assert(open(0).SameRelease(next),"real reviewed resume");
        File.Delete(Path.Combine(next.Edition,"nx2_switches.txt"));
        Assert(open(1).SameRelease(next)&&sent==7&&File.ReadAllText(Path.Combine(root,prefs))=="separate",
            "recover missing switches while preserving separate preferences");
        Console.WriteLine("PASS bundled Lichii → "+first.Label+" → "+next.Label+", lost inbox, rollback, resume and repair, seven simulated handoffs");
    }
    static void Activity(){
        string name=@"Local\FrameDeck.fixture."+Guid.NewGuid().ToString("N");
        long birth=DateTime.UtcNow.AddMinutes(-2).ToFileTimeUtc();
        Func<LichiiActivity> read=()=>LichiiActivity.Read(name,191,birth,()=>100,()=>birth+120*TimeSpan.TicksPerSecond);
        Assert(read()==null,"older build has no library signal");
        using(var map=MemoryMappedFile.CreateNew(name,32))
        using(var view=map.CreateViewAccessor()){
            view.Write(0,2);view.Write(4,191);view.Write(8,birth);
            view.Write(20,unchecked((uint)-120)); // elapsed ticks wrap
            view.Write(24,birth+58*TimeSpan.TicksPerSecond);
            string lab=@"[  60.140529] Render.Vulkan <Info> video_core\vulkan_common\streamline.cpp:1051:FrameGenAfterPresent: "+
                "Lab DLSS-G: 3.000 s, 180 presents, 720 shown, 180 four, 0 invalid, configured 4x";
            foreach(int phase in new[]{1,2,3,5,6}){
                view.Write(16,phase);
                var state=read();
                Assert((state.AtLaunch(true)!=null)==(phase==5)&&(state.AtLaunch(false)!=null)==(phase!=6),
                    "a visible library cannot confirm a direct game handoff");
                Assert(state.Phase==phase&&!state.Accept(LichiiStatus.Read(lab,true))&&!state.Message.Contains("240"),
                    "non-playing library and pause withhold recent frame claims");
            }
            view.Write(16,4);
            var active=read();
            string stopped=lab+"\n[  61.000000] Frontend <Info> main_window.cpp:20:ShutdownGame: Shutdown requested";
            string off="[  62.000000] Render.Vulkan <Info> streamline.cpp:20:Start: DLSS Frame Generation: no plugin";
            string restart="\n[  62.100000] Render.Vulkan <Info> streamline.cpp:21:Start: NVIDIA Streamline 2.14 started";
            var unavailable=LichiiStatus.Read(off+restart,true);
            Assert(active.Accept(unavailable)&&unavailable.Info.Contains("unavailable"),
                "a current missing-plugin reason survives Streamline startup");
            Assert(active.AtLaunch(true)!=null&&!active.Accept(LichiiStatus.Read(stopped,true))&&
                !active.Accept(LichiiStatus.Read(off.Replace("62.","55."),true))&&active.Accept(LichiiStatus.Read(off,true)),
                "ended and pre-transition activity is withheld but current errors survive");
            Assert(active.SamePlay(read())&&!active.Accept(LichiiStatus.Read(lab,true)),"interval crosses resume");
            var evidence=LichiiStatus.Read(lab+"\n"+lab.Replace("60.140","63.140"),true);
            Assert(active.Accept(evidence)&&evidence.Positive&&evidence.ProgressWindows().Length==1&&evidence.RecentWindows()[0].End>63,
                "new play drops pre-pause samples from the chart");
            view.Write(24,birth+65*TimeSpan.TicksPerSecond);
            Assert(!active.SamePlay(read()),"interrupted play");
            view.Write(24,birth-1);
            Assert(read().Phase==0,"before process");
            view.Write(24,birth+121*TimeSpan.TicksPerSecond);
            Assert(read().Phase==0,"future transition");
            view.Write(24,birth);
            view.Write(0,3);Assert(read().Phase==0,"partial sequence");
            view.Write(0,4);view.Write(4,192);Assert(read().Phase==0,"foreign process");
            view.Write(4,191);view.Write(8,birth+1);view.Write(24,birth+1);Assert(read().Phase==0,"reused pid");
            view.Write(8,birth);view.Write(16,7);
            Assert(read().Message.Contains("unavailable")&&!read().Accept(evidence)&&
                read().AtLaunch(true).Contains("unavailable")&&read().AtLaunch(false).Contains("unavailable"),
                "unavailable at launch never reuses old frames");
            int nextPhase=8;
            foreach(string reason in new[]{"rejected","presentation","too small","frame inputs","Reflex"}){
                view.Write(16,nextPhase++);
                var interrupted=read();
                Assert(interrupted.Message.Contains(reason)&&interrupted.AtLaunch(true).Contains(reason)&&
                    !interrupted.Accept(evidence)&&!interrupted.SamePlay(active),
                    "renderer reason displaces old frames during "+reason);
            }
            view.Write(16,13);Assert(read().Phase==0,"unknown phase");
            view.Write(16,4);view.Write(20,unchecked((uint)-2401));Assert(read().Phase==0,"stale UI");
            string prefix="[  57.140529] Render.Vulkan <Info> streamline_frame_gen.cpp:450:SetMode: DLSS-G: ";
            string retry=prefix+"initial 4x options rejected; using 2x and reconsidering after 600 presents";
            string selected="\n"+prefix+"on, 1 generated frames per frame (up to 3 on this system); swapchain 2560x1440";
            string lower=lab.Replace("720 shown, 180 four","360 shown, 0 four").Replace("configured 4x","configured 2x");
            string history=retry+selected+"\n"+lower+"\n"+lower.Replace("60.140","63.140");
            var configured=LichiiStatus.Read(retry+selected,true);
            var measured=LichiiStatus.Read(history,true);
            var recovered=LichiiStatus.Read(history+"\n"+lab.Replace("60.140","66.140"),true);
            Assert(!configured.Positive&&configured.Info.Contains("Trying FG")&&
                measured.Positive&&measured.Info.Contains("120 FPS")&&measured.Info.Contains("options rejected")&&
                measured.RecentPair()!=null&&measured.RecentPair().Text.Contains("options rejected")&&
                !measured.Info.Contains("capped")&&!measured.CheckOverride&&
                recovered.Positive&&recovered.Info.Contains("4× throughout")&&!recovered.Info.Contains("rejected")&&
                recovered.ProgressWindows().Length==1,"initial rejection differs from a cap and cannot survive recovery");
            Assert(!LichiiStatus.Read(history.Replace("SetMode:","Ignored:"),true).Info.Contains("rejected")&&
                !LichiiStatus.Read(history.Replace("57.140","53.140"),true).Info.Contains("rejected"),
                "old or unrelated retries never classify measured samples");
        }
        Assert(read()==null,"no state retained after exit");
        Console.WriteLine("PASS isolated Lichii UI signal, scanning, visible titles, empty, pause, resume boundaries, identity, stale and fallback");
    }
    internal static void Run(Hardware gpu){
        Activity();
        string temp=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"fd-ports-"+Guid.NewGuid().ToString("N"))).FullName;
        try{
            string root=Directory.CreateDirectory(Path.Combine(temp,"Lichii4x")).FullName;
            string folder=Path.Combine(temp,"Lichii-ports");
            string pref="RTX40MFG-UI.ini";
            var files=RendererFG.FourFiles();
            foreach(string name in files.Keys.ToArray()){
                string component=Path.Combine(root,name);
                Directory.CreateDirectory(Path.GetDirectoryName(component));
                File.WriteAllText(component,"fixture "+name);
                files[name]=RuntimeSet.Hash(component);
            }
            File.WriteAllText(Path.Combine(root,pref),"portable");
            RunningEdition(temp,files);
            string fixture=Path.Combine(root,pref);
            Assert(RendererFG.CheckFourProfile(()=>fixture,null)==fixture,"profile resolved once");
            int probes=0;
            Reject(()=>RendererFG.CheckFourProfile(()=>++probes==1?fixture:fixture+".moved",null),"profile drift in check");
            Reject(()=>RendererFG.CheckFourProfile(()=>fixture,fixture+".previous"),"profile drift between staging and handoff");
            var bundle=Create(root,temp,"715",files,false);
            Func<Plan> load=()=>new Plan(bundle,folder,files);
            int runs=0;
            Action idle=()=>{},ready=()=>runs++,busy=()=>{throw new IOException("emulator busy");};
            Assert(load().Resolve()==bundle,"bundled first run");
            string pacing=Path.Combine(root,"pacing");
            string rescue=Path.Combine(root+".recovery","pacing");
            Directory.CreateDirectory(Path.GetDirectoryName(rescue));
            Directory.Move(pacing,rescue);
            Assert(bundle.Prepare(true,idle,ready)==14&&!Directory.Exists(pacing)&&
                RuntimeSet.Hash(Path.Combine(bundle.Edition,@"pacing\FrameDeckPresent.dll"))==files[@"pacing\FrameDeckPresent.dll"],
                "missing donor directory uses verified backup without touching old edition");
            Directory.Move(rescue,pacing);
            File.WriteAllText(Path.Combine(bundle.Edition,pref),"custom current");
            Directory.CreateDirectory(folder);
            var pending=Create(root,folder,"719.1",files,false);
            Assert(load().Resolve()==bundle,"unsealed archive never selected");
            var first=Create(root,folder,"716.9",files,true);
            var plan=load();
            var next=plan.Resolve();
            Assert(next.Number==716&&first.SameRelease(next)&&next.Selected(),"automatic review selection");
            Assert(next.Prepare(true,idle,ready)==14&&runs==2,"upgraded application");
            Assert(File.ReadAllText(Path.Combine(next.Edition,pref))=="custom current"&&File.ReadAllText(Path.Combine(root,pref))=="portable",
                "preferences inherited from last reviewed edition, separate profile preserved");
            File.WriteAllText(Path.Combine(next.Edition,pref),"manual");
            var second=Create(root,folder,"716.10",files,true);
            Assert(load().Resolve().SameRelease(second),"numeric order across revisions");
            Reject(()=>plan.SetPinned(true,idle),"stale update view");
            int before=runs;
            Reject(()=>next.Prepare(true,idle,()=>{plan.Recheck();ready();}),"mid-launch upgrade");
            Assert(runs==before,"no stale handoff");
            var newest=Create(root,folder,"718.1",files,true);
            var active=load().Resolve();
            Assert(active.SameRelease(newest)&&active.Info(gpu,false,null).WorkingDirectory==newest.Edition,"latest reviewed revision across versions");
            File.WriteAllText(Path.ChangeExtension(second.Pack,".fdreview"),"lost historical receipt");
            Reject(()=>active.Prepare(true,busy,ready),"running session");
            int step=0;
            Reject(()=>active.Prepare(true,()=>{if(++step==12)busy();},ready),"interrupted prepare");
            Assert(runs==before&&active.Prepare(true,idle,ready)>0&&active.Prepare(true,idle,ready)==0,"retry and idempotence");
            Assert(File.ReadAllText(Path.Combine(active.Edition,pref))=="manual","skip an unused predecessor");
            var dataOnly=Create(root,folder,"718.2",files,true,"718.1");
            Assert(dataOnly.Edition!=active.Edition&&load().Resolve().Prepare(true,idle,ready)==14,
                "same exe with different switches gets independent files");
            Assert(active.Prepare(false,idle,null)==0,"old switches left intact");
            File.Delete(Path.ChangeExtension(dataOnly.Pack,".fdreview"));
            Reject(()=>load().SetPinned(true,busy),"rollback deferred");
            load().SetPinned(true,idle);load().SetPinned(true,idle);
            Assert(load().Pinned&&load().Resolve()==bundle&&bundle.Prepare(true,idle,ready)==0,"known fallback without restaging");
            active.Select(false,idle);
            load().SetPinned(false,idle);load().SetPinned(false,idle);
            Assert(load().Separate&&!load().Resolve().Selected()&&load().Proposed.SameRelease(active),"manual separate library survives version change");
            active.Select(true,idle);
            Assert(load().Resolve().SameRelease(active)&&load().Resolve().Selected(),"resume after explicit opt-in");
            Console.WriteLine("PASS Lichii local reviews, numeric upgrades, inherited preferences, stale view, interruption, retry, repeat and fallback");

            string path=Path.ChangeExtension(newest.Pack,".fdreview");
            byte[] original=File.ReadAllBytes(path);
            var damaged=(byte[])original.Clone();
            damaged[damaged.Length-1]^=1;
            File.WriteAllBytes(path,damaged);
            Assert(load().Issue!=null,"corrupt receipt");
            Reject(()=>load().Resolve(),"no unreviewed downgrade");
            load().SetPinned(true,idle);
            Assert(load().Resolve()==bundle,"manual rollback still works");
            Reject(()=>load().SetPinned(false,idle),"damaged update");
            File.WriteAllBytes(path,original);
            load().SetPinned(false,idle);
            string forged=Path.Combine(folder,"720.1.fdreview");
            File.WriteAllBytes(forged,original);
            Reject(()=>load().Resolve(),"record moved between releases");
            Seal(forged,"arbitrary path");
            Reject(()=>load().Resolve(),"invalid protected payload");
            File.WriteAllBytes(forged,new byte[4097]);
            Reject(()=>load().Resolve(),"oversized receipt");
            File.Delete(forged);
            var another=Create(root,folder,"723.1",files,true);
            File.AppendAllText(another.Pack,"changed");
            Reject(()=>load().Resolve().Prepare(true,idle,ready),"archive digest drift");
            Assert(!File.Exists(Path.Combine(another.Edition,"lichii.exe")),"changed package never published");
            File.Delete(another.Pack);
            Reject(()=>load().Resolve().Prepare(true,idle,ready),"missing archive cannot select a portable profile");
            string guard=Path.Combine(root,"FrameDeck.baseline");
            File.WriteAllText(guard,"unowned");
            Reject(()=>load().SetPinned(false,idle),"unknown opt-out preserved");
            Assert(File.ReadAllText(guard)=="unowned","foreign marker unchanged");
            File.Delete(guard); // our isolated obstruction fixture ends here
            Assert(File.Exists(pending.Pack),"unreviewed download preserved");
            Console.WriteLine("PASS Lichii damaged, mislabeled, missing and altered packs or receipts fail closed with rollback");
            string imports=Path.Combine(temp,"imports");
            string review=Path.ChangeExtension(first.Pack,".fdreview");
            string imported=Path.Combine(imports,Path.GetFileName(first.Pack));
            Func<Plan> read=()=>new Plan(bundle,imports,files);
            foreach(string bad in new[]{@"\\server\719.1.fdpack",root,Path.Combine(folder,"715.fdreview"),
                Path.Combine(folder,"716.1.exe"),Path.Combine(folder,"716.1.fdreview.lnk"),Path.Combine(folder,"5.0.fdpack")})
                Assert(!Plan.CanImport(bad),"untrusted import path");
            Reject(()=>read().Import(review,busy,CancellationToken.None),"busy import");
            Reject(()=>read().Import(pending.Pack,idle,CancellationToken.None),"missing receipt");
            Assert(!Directory.Exists(imports),"no work before validating the pair");
            using(var cancel=new CancellationTokenSource()){
                bool stopped=false;
                try{read().Import(review,()=>{if(File.Exists(imported))cancel.Cancel();},cancel.Token);}
                catch(OperationCanceledException){stopped=true;}
                Assert(stopped&&File.Exists(imported)&&read().Latest==null,"cancellation leaves no activation");
            }
            string pendingImport=RuntimeSet.Hash(imported);
            Assert(pendingImport==RuntimeSet.Hash(first.Pack),"orphaned archive is intact");
            read().Import(first.Pack,idle,CancellationToken.None);
            Assert(read().Latest.Number==716,"resume incomplete import");
            read().Import(review,idle,CancellationToken.None);
            Assert(Directory.GetFiles(imports).Length==2&&RuntimeSet.Hash(imported)==pendingImport,"repeat without duplicates");
            var stale=read();
            read().SetPinned(true,idle);
            Reject(()=>stale.Import(newest.Pack,idle,CancellationToken.None),"late pin");
            read().Import(newest.Pack,idle,CancellationToken.None);
            Assert(read().Pinned&&read().Resolve()==bundle&&read().Latest.Number==718,"import while pinned");
            int calls=0;
            Reject(()=>read().SetPinned(false,()=>{
                if(++calls==2)Create(root,imports,"719.9",files,true);
            }),"new release during unpin");
            Assert(calls>=2&&read().Pinned&&read().Resolve()==bundle,"late change preserves rollback");
            File.Delete(Path.Combine(imports,"719.9.fdreview"));
            File.Delete(Path.Combine(imports,"719.9.fdpack"));
            read().SetPinned(false,idle);
            Assert(read().Resolve().Number==718,"resume after pinned import");
            Reject(()=>read().Import(first.Pack,idle,CancellationToken.None),"older build cannot supersede active");
            var conflict=Create(root,folder,"724.1",files,true);
            string foreign=Path.Combine(imports,Path.GetFileName(conflict.Pack));
            File.WriteAllText(foreign,"foreign");
            Reject(()=>read().Import(conflict.Pack,idle,CancellationToken.None),"foreign collision");
            Assert(File.ReadAllText(foreign)=="foreign"&&read().Resolve().Number==718,"collision retained and previous still selected");
            for(int i=1;i<=62;i++)File.WriteAllText(Path.Combine(imports,"715."+i+".fdreview"),"obsolete");
            read().Import(newest.Pack,idle,CancellationToken.None);
            var beyond=Create(root,folder,"725.1",files,true);
            Reject(()=>read().Import(beyond.Pack,idle,CancellationToken.None),"capacity before activating");
            Assert(read().Resolve().Number==718&&Directory.GetFiles(imports,"*.fdreview").Length==64&&
                !File.Exists(Path.Combine(imports,"725.1.fdpack")),"no blocked activation at limit");
            Console.WriteLine("PASS local Lichii import, pair verification, busy, late pin, cancellation boundary, retry and no downgrade");
            string saved=Path.Combine(root,"reviews"),inbox=Directory.CreateDirectory(Path.Combine(temp,"delivery")).FullName;
            Func<Plan> resolve=()=>new Plan(bundle,saved,files,inbox);
            var delivered=Create(root,inbox,"720.2",files,true);
            Assert(resolve().LaunchSummary()=="My library · Build 720 · revision 2"&&!Directory.Exists(saved),
                "status never stages adjacent updates");
            Reject(()=>resolve().Retain(busy),"busy auto-retention");
            Assert(!Directory.Exists(saved),"nothing staged while busy");
            bundle.Select(false,idle);
            Assert(resolve().Retain(idle).LaunchSummary().StartsWith("Separate library")&&!Directory.Exists(saved),"explicit separate choice");
            bundle.Select(true,idle);
            resolve().SetPinned(true,idle);
            Assert(resolve().Retain(idle).Resolve()==bundle&&!Directory.Exists(saved),"pinned bundle never activates adjacent updates");
            resolve().SetPinned(false,idle);
            string retained=Path.Combine(saved,"720.2.fdpack"),seal=Path.ChangeExtension(retained,".fdreview");
            Reject(()=>resolve().Retain(()=>{if(File.Exists(retained))busy();}),"busy between package and receipt");
            Assert(File.Exists(retained)&&!File.Exists(seal),"interrupted retention is inert");
            var accepted=resolve().Retain(idle);
            Assert(accepted.Resolve().Pack==retained&&accepted.Resolve().SamePayload(delivered)&&
                accepted.Resolve().Prepare(true,idle,ready)==14,"retained reviewed delivery");
            Assert(resolve().Retain(busy).Resolve().Pack==retained&&Directory.GetFiles(saved).Length==2,
                "retention is idempotent and has no copy work on a repeat launch");
            Directory.Move(inbox,inbox+"-old");
            Assert(resolve().Resolve().Pack==retained&&resolve().Resolve().Prepare(true,idle,ready)==0,"FrameDeck moved after activation");
            Directory.CreateDirectory(inbox);
            Create(root,inbox,"719.1",files,true);
            Assert(resolve().Resolve().Pack==retained,"an older app folder cannot downgrade");
            var collision=Create(root,inbox,"720.2",files,true,"different");
            Reject(()=>resolve().Resolve(),"conflicting same revision at two locations");
            Reject(()=>resolve().Import(newest.Pack,idle,CancellationToken.None),"conflicted catalog blocks lower import");
            Assert(!File.Exists(Path.Combine(saved,"718.1.fdpack"))&&!File.Exists(Path.Combine(saved,"718.1.fdreview")),
                "no failed lower activation on resolving a conflict");
            Assert(resolve().LaunchSummary()=="Check library and build","unverified summary cannot advertise an active edition");
            File.Delete(Path.ChangeExtension(collision.Pack,".fdreview"));
            var newer=Create(root,inbox,"721.1",files,true);
            string newExe=Path.Combine(newer.Edition,"lichii.exe");
            Directory.CreateDirectory(newer.Edition);
            File.WriteAllText(newExe,"foreign");
            resolve().SetPinned(true,idle);
            Reject(()=>resolve().SetPinned(false,idle),"foreign executable in an incomplete installation");
            Assert(resolve().Pinned&&File.ReadAllText(newExe)=="foreign","pin and unknown file preserved");
            File.Delete(newExe);
            var packed=File.ReadAllBytes(newer.Pack);
            File.AppendAllText(newer.Pack,"drift");
            Reject(()=>resolve().SetPinned(false,idle),"changed incoming archive");
            Assert(resolve().Pinned,"drift leaves pin intact");
            File.WriteAllBytes(newer.Pack,packed);
            resolve().SetPinned(false,idle);
            Assert(resolve().Retain(idle).Resolve().Prepare(true,idle,ready)==14,"next delivery replaces neither prior app nor choices");
            Directory.Move(inbox,inbox+"-second");
            Assert(resolve().Resolve().SamePayload(newer)&&File.Exists(retained),"newest release survives inbox loss twice");
            File.Delete(newExe);
            Assert(resolve().Resolve().Audit(idle).Contains("archive verified")&&!File.Exists(newExe)&&
                resolve().Resolve().Prepare(true,idle,ready)==1,"recovery from retained archive without old app directory");
            File.WriteAllText(guard,"foreign");
            Reject(()=>resolve().Resolve(),"invalid pin cannot trigger automatic switch");
            bundle.Select(false,idle);
            Assert(!resolve().Resolve().Selected()&&File.ReadAllText(guard)=="foreign","separate library escape preserves invalid pin");
            File.Delete(guard);
            bundle.Select(true,idle);
            var missing=new App(root,Path.Combine(temp,"missing.fdpack"),"Missing",new string('A',64),
                new string('B',64),new string('C',64),files,true);
            var empty=new Plan(missing,Path.Combine(temp,"absent"),files);
            Reject(()=>empty.Resolve(),"missing first-launch payload");
            Assert(missing.WantsCurrent()&&empty.LaunchSummary()=="Check library and build","missing package does not toggle the library");
            missing.Select(false,idle);
            Assert(!empty.Resolve().Selected(),"explicit opt-out works with missing package");
            bundle.Select(true,idle);
            Console.WriteLine("PASS retained Lichii upgrades across moves, pin preflight, missing payload, interruption, conflict, recovery and explicit opt-out");
            Directory.CreateDirectory(inbox);
            var legacy=Create(root,inbox,"730.1",files,true);
            var redelivered=File.ReadAllBytes(legacy.Pack);
            legacy.Prepare(true,idle,ready);
            Assert(resolve().LaunchSummary(true).Contains("Roaming profile differs"),"different standard library is visible");
            File.Delete(legacy.Pack);
            string switches=Path.Combine(legacy.Edition,"nx2_switches.txt");
            File.Move(switches,switches+".hold");
            Reject(()=>resolve().Retain(idle),"incomplete legacy payload with no archive");
            Assert(!File.Exists(Path.Combine(saved,"730.1.fdreview")),"no review without complete installed payload");
            File.Move(switches+".hold",switches);
            var restored=resolve().Retain(idle);
            Assert(restored.Resolve().SamePayload(legacy)&&restored.Resolve().Prepare(true,idle,ready)==0&&
                !File.Exists(Path.Combine(saved,"730.1.fdpack")),"retain prior installation from receipt and checked files alone");
            Redelivery(resolve,legacy,redelivered,saved,ready);
            Directory.Move(inbox,inbox+"-third");
            Assert(resolve().Resolve().SamePayload(legacy),"installed release still resolves after moving FrameDeck");
            Console.WriteLine("PASS pre-existing Lichii edition with lost delivery, verified migration and missing-data refusal");
            string models=@"user\streamline\nvidia-app";
            var latest=resolve().Resolve();
            var source=Path.Combine(Directory.CreateDirectory(Path.Combine(newer.Edition,models)).FullName,"nvngx_dlss.dll");
            string cache=Path.Combine(latest.Edition,models),target=Path.Combine(cache,"nvngx_dlss.dll");
            File.WriteAllText(source,"fixture model");
            Assert(latest.Prepare(true,idle,ready)==0&&!File.Exists(target),"production checks reject unsigned fixture");
            Func<string,Version> approved=p=>p==source?new Version(310,1):null;
            Assert(!latest.SeedFixture(idle,p=>new Version(309,9)),"old cached model rejected");
            var extra=Path.Combine(Path.GetDirectoryName(source),"extra.bin");
            File.WriteAllText(extra,"foreign");
            Assert(!latest.SeedFixture(idle,approved),"multiple donor files rejected");
            File.Delete(extra);
            Directory.CreateDirectory(cache);
            int starts=0;
            Reject(()=>latest.SeedFixture(()=>{if(++starts==2)busy();},approved),"late model cancellation");
            Assert(!Directory.EnumerateFileSystemEntries(cache).Any()&&File.Exists(source),"cache is clear on cancellation");
            string better=Path.Combine(Directory.CreateDirectory(Path.Combine(delivered.Edition,models)).FullName,"nvngx_dlss.dll");
            File.WriteAllText(better,"newer model in earlier edition");
            Assert(latest.SeedFixture(idle,p=>p==better?new Version(310,5):approved(p))&&RuntimeSet.Hash(target)==RuntimeSet.Hash(better)&&
                !latest.SeedFixture(busy,approved),"prefer latest model across older editions and keep the original on rerun");
            File.WriteAllText(target,"manual");
            Assert(!latest.SeedFixture(idle,approved)&&File.ReadAllText(target)=="manual","existing cache never replaced");
            Reject(()=>latest.Audit(idle),"unsigned destination");
            File.Delete(target);File.Delete(source);File.Delete(better);
            Console.WriteLine("PASS isolated Lichii model transfer, unsigned input rejection, cancellation, repeat and destination preservation");
            string reviewed=Environment.GetEnvironmentVariable("FRAMEDECK_TEST_LICHII_REVIEW");
            if(!String.IsNullOrEmpty(reviewed)){
                var installed=Path.Combine(temp,"real-pair");
                string chosen=Directory.GetFiles(reviewed,"*.fdreview").Single();
                new Plan(bundle,installed,files).Import(chosen,idle,CancellationToken.None);
                var local=new Plan(bundle,installed,files);
                var app=local.Resolve();
                Assert(local.Latest!=null&&app==local.Latest&&app.Number==715&&
                    app.Audit(idle).Contains("archive verified")&&app.Prepare(true,idle,ready)==14&&
                    app.Prepare(true,idle,ready)==0,"production helper receipt and command handoff");
                Console.WriteLine("PASS PowerShell local review decoded by FrameDeck with production application, isolated donors, zero emulator launches");
                string earlier=Environment.GetEnvironmentVariable("FRAMEDECK_TEST_LICHII_EARLIER");
                if(!String.IsNullOrEmpty(earlier))
                    Deliveries(temp,gpu,Environment.GetEnvironmentVariable("FRAMEDECK_TEST_LICHII_PACK"),earlier,reviewed);
            }
        }finally{Directory.Delete(temp,true);}
    }
}
