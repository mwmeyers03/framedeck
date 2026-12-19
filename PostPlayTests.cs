using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

static class PostPlayTests {
    static void Check(bool ok,string why){if(!ok)throw new Exception("Post-play refresh: "+why);}
    static void Reject(Action read,string why){
        try{read();}catch(IOException){return;}
        throw new Exception("Unexpected refresh: "+why);
    }
    internal static void Run(){
        var gate=new PostPlayGate();
        var now=DateTime.UtcNow;
        Check(gate.Due("start",false,true,now),"initial read");
        gate.Complete("start");
        for(int i=0;i<100;i++)Check(!gate.Due("start",false,false,now),"no repeated idle parses");
        Check(!gate.Due("",true,false,now),"playing");
        Check(!gate.Due("new",false,false,now),"first exit");
        Check(!gate.Due("",true,false,now),"game restarted");
        for(int i=0;i<100;i++)Check(!gate.Due("writing"+i,false,false,now),"still changing");
        Check(!gate.Due("settled",false,false,now),"wait for flush");
        var discarded=gate.Copy();
        Check(discarded.Due("settled",false,false,now),"ready");
        discarded.Complete("settled");
        Check(gate.Due("settled",false,false,now),"hidden callback cannot consume the update");
        gate.Complete("settled");
        Check(!gate.Due("settled",false,false,now),"once");
        Check(!gate.Due("other",false,false,now)&&!gate.Due("settled",false,false,now),"transient change ignored");
        Check(!gate.Due("",true,false,now)&&!gate.Due("settled",false,false,now)&&gate.Due("settled",false,false,now),"exit even with stale status file");
        gate.Failed(now);
        Check(!gate.Due("settled",false,false,now)&&!gate.Due("settled",false,false,now.AddSeconds(4))&&
            gate.Due("settled",false,false,now.AddSeconds(11)),"retry delay");
        Check(gate.Due("live",true,true,now),"explicit refresh during gameplay");
        gate.Complete("settled");
        Check(!gate.Stable("a","b",false)&&!gate.Due("settled",false,false,now)&&gate.Due("settled",false,false,now),"data drift during initial or manual read");
        Check(!gate.Stable("a","a",true)&&gate.Stable("a","a",false),"launch during read");
        Console.WriteLine("PASS post-exit debounce, stable files, cancelled callbacks, retry delay and explicit refresh");
        var retry=new PostPlayGate();
        retry.Finish(new PostPlay{SettingsUnavailable=true},"history",now);
        Check(retry.RetrySettingsOnly("history")&&!retry.RetrySettingsOnly("another"),"unchanged timing kept while settings locked");
        retry.Complete("history");
        Check(!retry.RetrySettingsOnly("history"),"recovered");
        for(int i=0;i<3;i++)retry.Finish(new PostPlay{TimingIncomplete=true},"bad",now);
        Check(!retry.Due("bad",false,false,now.AddDays(1))&&!retry.Due("bad",false,false,now.AddDays(1))&&
            !retry.Due("fresh",false,false,now.AddDays(1))&&retry.Due("fresh",false,false,now.AddDays(1)),"bounded retries, fresh file resets");
        Console.WriteLine("PASS locked settings retain timing, malformed sessions stop reparsing and late logs recover");
    }
    internal static void Native(Game g,string user,string home,InstallWatch watch){
        var builds=new List<SteamInstall>{g.Install};
        var games=new List<Game>{g};
        Check(PostPlay.Eligible(g),"native fixture");
        var early=new PostPlayGate();early.Complete("no-file");
        var waiting=new GameFrameSettings.Preference{State=FgSetting.WaitingFile};
        var now=DateTime.UtcNow;
        Reject(()=>GraphicsSwitch.PlayerFiles(g,0).Any(),"quick search budget exhausted");
        early.CheckInventory(g,waiting,now,0);
        early.CheckInventory(g,waiting,now.AddSeconds(5));
        Check(early.Discovered==null&&!early.Due("no-file",false,false,now),"budget miss preserves current report and delays rediscovery");
        early.CheckInventory(g,waiting,now.AddSeconds(31));
        Check(early.Discovered.Single()==user,"discover first settings file even if exit was missed");
        g.CheckedFiles=PostPlay.Installation(g);
        var first=PostPlay.Fingerprint(g,waiting,false,null,early);
        Check(first!=PostPlay.Fingerprint(g,waiting,false,null)&&!early.Due(first,false,false,now)&&early.Due(first,false,false,now),"debounce first file");
        long before;var hint=watch.Notice(g.Install.Key,out before);
        var data=PostPlay.Read(g,false,false,true,CancellationToken.None);
        Check(g.FGState==FgSetting.WaitingFile&&data.Setting.State==FgSetting.Saved&&
            !data.Setting.Undo&&!data.Setting.Request&&data.Evidence==null,"no mutation on worker");
        watch.Changes(builds,games,home);
        watch.ReadBack(g.Install.Key,before,hint);
        long current;
        Check(watch.Notice(g.Install.Key,out current)==WatchNotice.SettingsChanged,"ignore stale acknowledgment");
        watch.ReadBack(g.Install.Key,current,hint);
        Check(watch.Notice(g.Install.Key)==null,"acknowledge exact notice");
        string stamp=PostPlay.Fingerprint(g,data.Setting,false,null);
        var old=File.ReadAllText(user);
        var poll=new PostPlayGate();
        bool running=false,playing=false;
        Func<bool,PostPlay> tick=force=>PostPlay.Poll(g,poll,data.Setting,null,false,false,force,()=>playing,CancellationToken.None,out running);
        Check(tick(true)!=null&&tick(false)==null,"manual then idle");
        playing=true;Check(tick(false)==null&&running,"in game");
        File.WriteAllText(user,old.Replace("True","False"));
        Check(tick(false)==null,"no setting reads during play");
        playing=false;
        Check(tick(false)==null&&!running,"wait once after exit");
        var next=tick(false);
        Check(next!=null&&next.Setting.Request&&next.Setting.State==FgSetting.Ready&&tick(false)==null,"post-exit preference published once");
        File.WriteAllText(user,old);
        int seen=0;
        Check(PostPlay.Poll(g,poll,data.Setting,null,false,false,true,()=>++seen==2,CancellationToken.None,out running)==null&&running,
            "reject relaunch during manual read");
        Check(tick(false)==null&&tick(false)!=null,"recheck after relaunch");
        Console.WriteLine("PASS end-to-end simulated game exit, preference change, explicit refresh race and relaunch");
        File.AppendAllText(user,"Music=6\n");
        Check(stamp!=PostPlay.Fingerprint(g,data.Setting,false,null)&&
            PostPlay.Read(g,false,false,true,CancellationToken.None).Setting.Same(data.Setting),"unrelated change keeps actions");
        File.WriteAllText(user,old);
        using(var token=new CancellationTokenSource()){
            token.Cancel();
            try{PostPlay.Read(g,false,false,true,token.Token);throw new Exception("Cancelled read");}
            catch(OperationCanceledException){}
        }
        g.Blocked=true;Check(!PostPlay.Eligible(g),"blocked");g.Blocked=false;
        g.Info.Tags.Add(1);Check(!PostPlay.Eligible(g),"mixed");g.Info.Tags.Remove(1);
        g.BrowseOnly=true;Check(!PostPlay.Eligible(g),"browse only");g.BrowseOnly=false;
        var dll=Path.Combine(g.Plugin,"sl.dlss_g.dll");
        var time=File.GetLastWriteTimeUtc(dll);
        try{
            File.SetLastWriteTimeUtc(dll,time.AddSeconds(-15));
            Reject(()=>PostPlay.Read(g,false,false,true,CancellationToken.None),"runtime changed");
        }finally{File.SetLastWriteTimeUtc(dll,time);}
        Check(File.ReadAllText(user)==old&&Directory.GetFiles(Path.GetDirectoryName(user)).Length==1,"no edit or backup");
        Console.WriteLine("PASS native post-play readback, exact notice, cancellation, scope and changed runtime");
        Siblings(g,user,home);
        var check=new PreferenceAudit(g,watch);
        var prior=g.Preference;
        var state=g.FGState;
        check.Read(CancellationToken.None);
        Check(!check.Failed&&check.Result.State==FgSetting.Saved&&g.Preference==prior,"health read is isolated");
        Check(!check.Apply(new InstallWatch())&&check.Apply(watch)&&!check.Apply(watch),"accept only one current selection");
        Check(SetupResult.Describe(g,Hardware.Current,null).Group==SetupGroup.Configured,"native saved preference grouped");
        g.Info.Protected=true;
        Check(!PreferenceAudit.Eligible(g),"never audit protected games");
        g.Info.Protected=false;
        g.Preference=prior;g.FGState=state;
        using(var token=new CancellationTokenSource()){
            token.Cancel();
            try{new PreferenceAudit(g,watch).Read(token.Token);throw new Exception("expected cancelled audit");}
            catch(OperationCanceledException){}
        }
        Console.WriteLine("PASS library-wide preference audit, watch replacement, snapshot isolation, cancellation and scope");
        var previous=g.Install;
        try{
            foreach(var store in new[]{"Epic","GOG"}){
                var item=new LauncherEntry{Store=store,Name=g.Name,Root=g.Root,Exe=g.Exe,Build="12",Id="1111"};
                g.Install=OtherStores.Map(item);
                g.AppId=g.Info.Id=g.Install.Id;
                g.CheckedFiles=PostPlay.Installation(g);
                var readback=PostPlay.Read(g,false,false,true,CancellationToken.None);
                Check(readback.Setting.State==FgSetting.Saved,"launcher setting");
                item.Build="13";
                Reject(()=>PostPlay.Read(g,false,false,true,CancellationToken.None),"launcher build changed");
            }
        }finally{
            g.Install=previous;g.AppId=g.Info.Id=previous.Id;g.CheckedFiles=PostPlay.Installation(g);
        }
        Console.WriteLine("PASS Epic and GOG post-exit settings and launcher identity change");
    }
    static void Siblings(Game g,string user,string home){
        string dir=Path.GetDirectoryName(user),other=Path.Combine(dir,"Video.json");
        string unused=Path.Combine(dir,"savegame.json"),old=File.ReadAllText(user);
        string alternate=Directory.CreateDirectory(Path.Combine(g.Root,@"Saved\Config\WindowsClient")).FullName;
        string duplicate=Path.Combine(alternate,Path.GetFileName(user));
        var gate=new PostPlayGate();
        var prior=GameFrameSettings.Capture(g);
        bool running;
        Func<bool,PostPlay> tick=force=>PostPlay.Poll(g,gate,prior,null,false,false,force,()=>false,CancellationToken.None,out running);
        try{
            Check(tick(true).Setting.Same(prior),"initial read");
            File.WriteAllText(unused,"unrelated");
            var copy=gate.Copy();
            copy.CheckInventory(g,prior,DateTime.UtcNow);
            Check(copy.Discovered==null,"unrelated name ignored");
            File.WriteAllText(other,@"{""FrameGeneration"":true}");
            copy.CheckInventory(g,prior,DateTime.UtcNow.AddSeconds(31));
            Check(copy.Discovered.Single()==other&&gate.Discovered==null,"discarded probe cannot consume new sibling");
            Check(tick(false)==null&&gate.Discovered.Single()==other,"new sibling waits");
            File.WriteAllText(other,@"{""FrameGeneration"":false}");
            Check(tick(false)==null,"sibling still changing");
            var saved=tick(false).Setting;
            Check(saved.State==FgSetting.Saved&&saved.Text==prior.Text&&!saved.Same(prior)&&saved.Inputs.Length==2,"attach secondary despite identical visible text");
            prior=saved;
            Check(gate.Discovered==null&&tick(false)==null,"accepted once");
            File.WriteAllText(other,@"{""FrameGeneration"":true}");
            Check(tick(false)==null,"conflict waits");
            prior=tick(false).Setting;
            Check(prior.State==FgSetting.Conflict&&!prior.Undo&&!prior.Request&&prior.Binding==null&&tick(false)==null,"secondary conflict withdraws controls");
            Check(prior.File==user&&prior.Text.StartsWith("Video.json"),"name the source of the conflict without redirecting the primary preference");
            Reject(()=>GameFrameSettings.RequireExternalClear(g),"conflict blocks external generator");
            string xml=Path.Combine(dir,"Graphics.xml");
            try{
                File.WriteAllText(xml,@"<Graphics version=""1""><DLSSFG>false</DLSSFG></Graphics>");
                var custom=GraphicsSwitch.Find(new[]{xml,other});
                Check(custom.ProblemFile==other&&custom.ReaderIssue!=""&&GraphicsSwitch.Status(custom,g.AppId).StartsWith("Graphics.xml"),
                    "a primary XML reader warning retains its own label alongside a JSON conflict");
            }finally{File.Delete(xml);}
            File.Delete(other);
            Check(tick(false)==null,"disappearance waits");
            prior=tick(false).Setting;
            Check(prior.State==FgSetting.Saved&&prior.Inputs.Length==1&&tick(false)==null,"recovers after removal");
            Console.WriteLine("PASS secondary preference discovery, stable metadata, conflict and removal without relaunch");
            File.WriteAllText(user,old.Replace("True","False"));
            prior=tick(true).Setting;
            Check(prior.Request,"single switch ready");
            File.WriteAllText(other,@"{""DLSSFrameGeneration"":true}");
            gate.CheckInventory(g,prior,DateTime.UtcNow.AddMinutes(1));
            Check(tick(false)==null,"multiple switches wait");
            prior=tick(false).Setting;
            Check(prior.State==FgSetting.Conflict&&!prior.Request&&!prior.Undo&&prior.Text.Contains("Video.json")&&
                prior.Text.Contains("GameUserSettings.ini")&&tick(false)==null,"identify both conflicting switches");
            Reject(()=>GraphicsSwitch.Find(g),"normal writer still rejects duplicate");
            Reject(()=>GameFrameSettings.RequireExternalClear(g),"duplicate blocks external generator");
            var watch=new InstallWatch{Drives=new[]{Path.GetPathRoot(home)}};
            watch.Done.Add(g.Install.Key);
            var entries=new List<SteamInstall>{g.Install};
            var games=new List<Game>{g};
            watch.Changes(entries,games,home);
            Check(!watch.Changes(entries,games,home).Any()&&watch.Notice(g.Install.Key)==WatchNotice.SettingsChanged,"watch identifies change");
            var originalState=g.FGState;
            try{
                g.FGState=prior.State;
                Check(!watch.Changes(entries,games,home).Any()&&watch.Notice(g.Install.Key)==null&&watch.LastSweep.Reused==1,
                    "stable conflict doesn't repeatedly wake the page or hide its explanation");
            }finally{g.FGState=originalState;}
            File.Delete(other);
            File.WriteAllText(duplicate,old);
            gate.CheckInventory(g,prior,DateTime.UtcNow.AddMinutes(2));
            Check(tick(false)==null,"new profile waits");
            prior=tick(false).Setting;
            Check(prior.State==FgSetting.Conflict&&prior.Text.Contains("Multiple profiles")&&!prior.Request,"two profiles");
            File.Delete(duplicate);
            Check(tick(false)==null&&tick(false).Setting.Request,"recover action");
            Console.WriteLine("PASS duplicate switch explanation, secondary player profiles, writer refusal and recovery");
            File.Delete(unused);
            File.WriteAllText(other,@"{""DLSSFrameGeneration"":true}");
            var quick=new PostPlayGate();
            var waiting=new GameFrameSettings.Preference{State=FgSetting.WaitingFile};
            quick.Complete(PostPlay.Fingerprint(g,waiting,false,null));
            quick.CheckInventory(g,waiting,DateTime.UtcNow,1);
            Func<PostPlay> sample=()=>PostPlay.Poll(g,quick,waiting,null,false,false,false,()=>false,CancellationToken.None,out running);
            Check(quick.Discovered.Length==1&&sample()==null&&sample().Setting.State==FgSetting.Conflict,
                "truncated hint still checks all switches before offering an action");
            File.Delete(other);
            File.WriteAllText(user,old+old);
            Check(GameFrameSettings.Capture(g).State==FgSetting.Conflict&&GameFrameSettings.Observe(g,home)==FgSetting.Conflict,
                "single file with duplicate controls");
            File.WriteAllText(user,old);
            prior=tick(true).Setting;
            var excess=(from name in new[]{"graphics","VideoSettings","settings","options","user","config"}
                        from ext in new[]{"ini","json","cfg","xml"} select Path.Combine(dir,name+"."+ext)).ToArray();
            try{
                foreach(string file in excess)File.WriteAllText(file,"");
                gate.CheckInventory(g,prior,DateTime.UtcNow.AddMinutes(3));
                Check(tick(false)==null,"over limit waits for readback");
                prior=tick(false).Setting;
                Check(prior.State==FgSetting.Conflict&&prior.Text.Contains("24")&&prior.Inputs.Length==0&&!prior.Request&&
                    GameFrameSettings.Observe(g,home)==FgSetting.Conflict,"too many files disable actions without losing report");
                gate.CheckInventory(g,prior,DateTime.UtcNow.AddMinutes(4));
                Check(tick(false)==null&&tick(false)==null,"over limit stays quiet");
                Reject(()=>GameFrameSettings.RequireExternalClear(g),"over limit blocks external");
            }finally{foreach(string file in excess)File.Delete(file);}
            gate.CheckInventory(g,prior,DateTime.UtcNow.AddMinutes(5));
            Check(tick(false)==null&&tick(false).Setting.State==FgSetting.Saved,"below limit refresh");
            Console.WriteLine("PASS first hit within a limited search, complete validation, over-limit hold and recovery");
            File.WriteAllText(user,old.Replace("True","False"));
            var secondary=Path.Combine(home,"Video.json");
            var source=Path.Combine(g.Root,@"Config\DefaultVideo.json");
            var setting=new GameFrameSettings.Preference{File=user,Inputs=new[]{user,secondary}};
            File.WriteAllText(secondary,"{}");
            try{
                var before=PostPlay.Fingerprint(g,setting,false,null);
                Check(GameFrameSettings.Observe(g,home,setting.Inputs)==FgSetting.Ready,"primary switch is off before late default");
                File.WriteAllText(source,@"{""DLSSFrameGeneration"":true}");
                Check(before!=PostPlay.Fingerprint(g,setting,false,null)&&
                    GameFrameSettings.Observe(g,home,setting.Inputs)==FgSetting.Conflict,"secondary default changes eligibility");
                File.Delete(source);
                Check(before==PostPlay.Fingerprint(g,setting,false,null),"default removed");
                using(File.Open(secondary,FileMode.Open,FileAccess.Read,FileShare.None))
                    Check(before!=PostPlay.Fingerprint(g,setting,false,null),"secondary locked");
                Check(before==PostPlay.Fingerprint(g,setting,false,null),"secondary unlocked");
            }finally{File.Delete(source);File.Delete(secondary);}
            Console.WriteLine("PASS secondary shipped defaults, lock changes and removal invalidate visible snapshot");
        }finally{
            File.Delete(duplicate);File.Delete(other);File.Delete(unused);
            File.WriteAllText(user,old);
        }
    }
    internal static void Encore(Game game,string binding){
        game.CheckedFiles=PostPlay.Installation(game);
        var current=GameFrameSettings.Capture(game);
        var stamp=PostPlay.Fingerprint(game,current,true,null);
        var status=PostPlay.Read(game,false,true,true,CancellationToken.None);
        Check(status.Setting.Binding==binding&&status.Evidence.Contains("After the saved request")&&status.Report==null,"brief status");
        var full=PostPlay.Read(game,true,true,true,CancellationToken.None);
        Check(full.Report.ObservedFactor==4&&full.Evidence.Contains("After the saved request")&&
            full.Session.process.id==456&&full.Report.Target==0,"full local report, no assumed monitor");
        var other=Path.Combine(Path.GetDirectoryName(current.File),"graphics.xml");
        try{
            File.WriteAllText(other,"<Graphics><DLSSFG>false</DLSSFG></Graphics>");
            var history=PostPlay.Read(game,true,true,true,CancellationToken.None);
            Check(history.Report.ObservedFactor==4&&history.Evidence.Contains("Session history")&&!history.SettingsUnavailable&&
                history.Setting.State==FgSetting.Conflict&&!history.Setting.Undo&&history.Setting.Binding==null,
                "conflicting XML retains history, withdraws undo and separates timing from the prior request");
        }finally{File.Delete(other);}
        Check(GameFrameSettings.Capture(game).Same(current),"original request eligible after duplicate gone");
        Console.WriteLine("PASS competing XML separates session history from saved Encore request and preserves rollback");
        using(var locked=File.Open(current.File,FileMode.Open,FileAccess.Read,FileShare.None)){
            var history=PostPlay.Read(game,true,true,true,CancellationToken.None);
            Check(history.Report.ObservedFactor==4&&history.Evidence.Contains("Session history")&&history.SettingsUnavailable&&
                history.Setting==null,"locked settings preserve timing without claiming a matching request");
            Check(PostPlay.Read(game,true,true,true,CancellationToken.None,true)==null,"retry avoids reparsing unchanged logs while locked");
        }
        game.ShowPreference(full.Setting);
        Check(game.FGState==FgSetting.Saved&&game.CanUndoFG&&game.CheckedFGKey==binding,"apply snapshot");
        string log=game.At(@"rtx-encore-logs\rtx-encore.log");
        File.AppendAllText(log,"\r\n");
        Check(PostPlay.Fingerprint(game,current,true,null)!=stamp,"detect log tail");
        string manifest=game.Install.FileName,previous=File.ReadAllText(manifest);
        try{
            DiscoveryTests.Manifest(manifest,"101");
            Reject(()=>PostPlay.Read(game,true,true,true,CancellationToken.None),"changed installation");
        }finally{File.WriteAllText(manifest,previous);}
        Console.WriteLine("PASS post-play Encore timing, saved request, full report, log growth and changed build");
    }
}
