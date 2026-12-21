using System;
using System.Collections.Generic;

static class PlayGuardTests {
    static void Check(bool ok,string reason){if(!ok)throw new Exception("Play guard: "+reason);}
    static void Names(){
        var game=new Game{Exe=@"C:\Games\Rebirth\ff7rebirth_.exe",Info=new SteamInfo{Type="Game"}};
        game.Info.LaunchFiles.Add(null);
        game.Info.LaunchFiles.Add("invalid\0name.exe");
        game.Info.LaunchFiles.Add("folder/AlternateDX12.exe");
        game.Shipping.Add(@"D:\Foo\Action-Win64-Shipping.exe");
        var listing=new Game{Install=new SteamInstall{Launcher=new LauncherEntry{Store="RecompLauncher",Exe=@"D:\Foo\AstralChain.exe"}}};
        var protectedGame=new Game{Blocked=true,Info=new SteamInfo{Protected=true},Scaling=new ScalingLink{File=@"D:\Test\FortniteClient-Win64-Shipping.exe",ExternalOnly=true}};
        var games=new[]{game,listing,protectedGame};
        foreach(string name in new[]{"FF7Rebirth_.EXE","AlternateDx12.exe","action-win64-shipping.exe","AstralChain.exe",
            "FortniteClient-Win64-Shipping.exe","Lichii.exe","lichii-cmd.exe","eden.exe","GTA5.exe","vodka.exe","longshot-game.exe"})
            Check(PlayGuard.Matches(games,name),"recognized "+name);
        Check(protectedGame.Blocked&&protectedGame.Scaling.ExternalOnly&&protectedGame.Exe==null,"no new authority");
        foreach(string name in new[]{"steam.exe","RecompLauncher.exe","EpicGamesLauncher.exe","Longshot.exe","LosslessScaling.exe",
            "GalaxyClient.exe","steamwebhelper.exe","GOGLauncher.exe","game.exe","main.exe","start_protected_game.exe",
            "EADesktop.exe","anticheat.exe","FrameDeck.exe","setup.exe","game-win64-shipping.exe","launcher.exe","explorer.exe",
            "invalid\0name.exe","folder/AlternateDX12.exe","ff7rebirth_.dll"}){
            game.Info.LaunchFiles.Add(name);
            Check(!PlayGuard.Matches(games,name),"ignored "+name);
        }
        var tool=new Game{Exe="VideoEditorApp.exe",Info=new SteamInfo{Type="Tool"}};
        foreach(var excluded in new[]{tool,new Game{AppId="993090"},new Game{Deferred=true},new Game{Desktop=true}}){
            excluded.Exe="FixtureShell.exe";
            Check(!PlayGuard.Matches(new[]{excluded},excluded.Exe),"non-game entry");
        }
        Check(!PlayGuard.Matches(games,"ff7rebirth.exe")&&!PlayGuard.Matches(games,"AlternateDX.exe"),"no substring");
        Console.WriteLine("PASS Game watch foreground hints, protected games, launcher players and shell exclusions");
    }
    static void Schedule(){
        var now=new DateTime(2026,1,1,1,0,0,DateTimeKind.Utc);
        var handle=new IntPtr(22);
        var window=new PlayGuard(handle,7,now);
        Check(window.Holding(handle,7,now.AddHours(1)),"still in focus");
        now=now.AddHours(1);
        Check(window.Holding(IntPtr.Zero,7,now.AddSeconds(6))&&window.Recent(7,now.AddSeconds(7)),"alt-tab before worker");
        Check(window.Holding(handle,7,now.AddSeconds(7))&&window.Recent(7,now.AddSeconds(10)),"focus returns");
        Check(!window.Holding(new IntPtr(30),7,now.AddSeconds(15)),"background bounded");
        Check(!window.Holding(handle,8,now.AddSeconds(8))&&!window.Holding(IntPtr.Zero,0,now.AddSeconds(8)),"exit or recycled handle");
        Check(!window.Holding(handle,7,now),"clock reversal invalidates");
        var health=new MonitorHealth();
        health.Record(now,true);
        Check(health.Checks==0&&health.Last==default(DateTime)&&health.State(now,true,false,true,false).StartsWith("Waiting for gameplay"),"no fake readiness");
        health.Record(now,false);
        health.Record(now.AddSeconds(30),true);
        var wake=now.AddHours(1);
        var due=wake.AddSeconds(20);
        Check(health.NextCheck(wake,due,true)==due&&WatchPulse.Code(health,true,false,true,false,wake)==4,"focused during long pause");
        Check(health.NextCheck(wake,due,false)==wake&&WatchPulse.Code(health,true,false,false,true,wake)==6,"resume on next tick");
        Check(!health.Overdue(now.AddHours(1))&&health.Checks==1&&health.Last==now,"no false gap");
        Check(health.NextCheck(now.AddHours(2),due,false)==due&&WatchPulse.Code(health,true,false,false,true,now.AddHours(2))==7,"only one grace per resume");
        health.Record(now.AddHours(2),false);
        Check(health.Gaps==1&&!health.Deferred,"real gap counted");
        Check(WatchPulse.Status(6,1,7200)=="scanning"&&WatchPulse.Status(7,1,-1)=="overdue"&&
            WatchPulse.Status(6,18,7200)=="unresponsive","resume heartbeat precedence");
        health.Failed=true;
        health.Record(wake,true);
        Check(health.NextCheck(wake,due,false)==due&&WatchPulse.Code(health,true,false,true,false,wake)==3&&
            WatchPulse.Code(health,true,true,true,false,wake)==1,"error priority and retry backoff");
        Console.WriteLine("PASS Game watch exit, brief focus changes and delayed resume diagnostics");
    }
    static void Work(){
        var game=new Game{Exe=@"C:\Games\Sample\SampleRPG.exe"};
        var play=new PlayGuard(new IntPtr(55),77,DateTime.UtcNow);
        int scans=0,coverage=0,checks=0;
        var queue=new List<SteamInstall>();
        Func<List<SteamInstall>> inventory=delegate{scans++;return queue;};
        Func<bool> retry=delegate{coverage++;return true;};
        Func<bool> idle=delegate{checks++;return false;};
        var before=Hardware.Current;
        try{
            foreach(var gpu in new[]{Hardware.Classify("NVIDIA GeForce RTX 3080"),Hardware.Classify("NVIDIA GeForce RTX 5060"),
                Hardware.Classify("AMD Radeon RX 9070 XT"),Hardware.Classify("Intel Arc B580 Graphics"),
                Hardware.Classify("Intel UHD Graphics","NVIDIA GeForce RTX 5060"),Hardware.Classify()}){
                Hardware.Current=gpu;
                for(int i=0;i<120;i++){
                    var pass=WatchPass.Check(false,()=>PlayGuard.Matches(new[]{game},"SampleRPG.exe")?play:null,inventory,retry,idle);
                    Check(pass.Queue==null&&pass.Play==play&&!pass.RetryCoverage,"skip before snapshot");
                }
            }
            Check(WatchPass.Check(true,()=>null,inventory,retry,idle).Queue==null,"tuning fallback");
            Check(scans==0&&coverage==0&&checks==0,"no inventory or profile checks");
            var after=WatchPass.Check(false,()=>null,inventory,retry,idle);
            Check(scans==1&&coverage==1&&checks==1&&after.RetryCoverage,"coverage resumes");
            queue.Add(new SteamInstall());
            var pending=WatchPass.Check(false,()=>null,inventory,retry,()=>true);
            Check(pending.Waiting&&pending.Queue==queue&&!pending.RetryCoverage,"active profile before adapter query");
            int probes=0;
            var late=WatchPass.Check(false,()=>++probes==1?null:play,inventory,retry,idle);
            Check(late.Waiting&&late.Play==play&&checks==1&&coverage==1,"game launched during check");
            var health=new MonitorHealth();
            var start=DateTime.UtcNow;
            late.Record(health,start);
            Check(health.Deferred&&health.Last==start&&health.Checks==1,"record only real work before late launch");
            var held=WatchPass.Check(false,()=>play,inventory,retry,idle);
            held.Record(health,start.AddMinutes(30));
            var end=start.AddHours(2);
            Check(health.Checks==1&&health.NextCheck(end,end.AddSeconds(25),false)==end,"no readiness inflation");
            var ready=WatchPass.Check(false,()=>null,inventory,retry,idle);
            Check(!ready.Waiting&&ready.Queue==queue&&checks==2&&scans==4,"queue preserved");
            ready.Record(health,end.AddSeconds(2));
            Check(health.Checks==2&&health.Gaps==0&&!health.Deferred,"real scan ends hold");
        }finally{Hardware.Current=before;}
        Console.WriteLine("PASS Game watch skips 720 inventory passes across GPU families and rechecks before setup");
    }
    static void DiagnosticSnapshot(){
        var trace=new LaunchTrace();
        trace.Mark("Helper requested");trace.Mark("Renderer detected");trace.Mark("Helper requested");
        var names=trace.DiagnosticEvents();
        Check(names.Length==2&&names[0]=="Helper requested"&&names[1]=="Renderer detected",
            "pre-binding request stays before renderer, duplicate cannot promote it");
        names[0]="changed";trace.Mark("Helper start failed");
        var later=trace.DiagnosticEvents();
        Check(names.Length==2&&later.Length==3&&later[0]=="Helper requested"&&later[2]=="Helper start failed",
            "diagnostic snapshots preserve original keys and own their arrays");
    }
    static void LaunchObservations(){
        var t=new LaunchTrace();
        t.Mark("Store dispatch");t.Mark("Store returned");
        Check(t.Observation()=="No renderer seen","store return alone cannot confirm launch");
        t.Mark("Renderer detected");
        Check(t.Observation()=="Renderer seen","renderer need not have a window");
        t.Mark("Game window detected");
        Check(t.Observation()=="Game window seen"&&!t.Has("Game in foreground"),"window alone cannot establish focus");
        t.Mark("Game in foreground");
        Check(t.Observation()=="Game seen in focus"&&t.Advice().Contains("unknown"),"focus cannot establish helper state");
        foreach(string error in new[]{"Process ended or changed","Process observation unavailable","Observation unavailable"}){
            var missed=new LaunchTrace();missed.Mark(error);
            Check(missed.ObservationUnavailable()&&missed.Observation()=="Observation unavailable","missing observations stay unknown");
            missed.Mark("Game in foreground");
            Check(missed.Observation()=="Game seen in focus"&&missed.Advice().Contains("unknown"),"probe failure preserves first sighting");
        }
        var held=new LaunchTrace();held.Mark("Helper start failed");
        Check(!held.Has("Helper requested")&&!held.Advice().Contains("stopped")&&held.Details().Contains("Helper startup error"),
            "setup error must not imply a request or process exit");
        t.Mark("Helper requested");t.Mark("Helper start returned");
        Check(t.Observation()=="Game seen in focus"&&!t.Has("Helper process present"),"helper API return cannot prove startup");
        t.Mark("Helper process present");
        Check(t.Observation()=="Helper process seen"&&t.Advice().Contains("unknown"),"process alone cannot prove capture");
        t.Mark("Scaling window observed");
        Check(t.Observation()=="Scaling window seen"&&t.Advice().Contains("unknown"),"surface alone cannot prove capture");
        t.Mark("Helper start failed");
        Check(!t.Advice().Contains("stopped"),"late startup error cannot imply exit");
        t.Mark("Helper exited during startup");
        Check(t.Advice().Contains("stopped"),"explicit exit takes priority");
        Console.WriteLine("PASS launch observation boundaries, missing probes and startup error versus confirmed exit");
    }
    internal static void Run(){Names();LaunchObservations();DiagnosticSnapshot();Schedule();Work();}
}
