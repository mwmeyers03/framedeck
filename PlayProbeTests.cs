using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;

partial class Game {
    internal void PairFixture(){
        fgFiles.Add(Path.Combine(Dir,"nvngx_dlssg.dll"));
        slFiles.Add(Path.Combine(Dir,"sl.dlss_g.dll"));
        Plugin=Dir;Discovered=true;FoundFG=true;
    }
    internal void ResetProbeFixture(){StartProbe();}
    internal string[] ProbeFiles(){return binaries.ToArray();}
}

// Synthetic inventory. Only the opt-in cost harness builds an offscreen page.
static class PlayProbeTests {
    static void Check(bool ok,string label){
        if(!ok)throw new Exception("Play probe: "+label);
    }
    static Game Title(int n,int files){
        string id=(100000+n).ToString(),root=@"C:\Synthetic\Library\Game"+id;
        var g=new Game{Root=root,Name="Game "+id,Dir=root,AppId=id,Exe=root+@"\Play"+id+".exe",
            Install=new SteamInstall{Id=id,Root=root,FileName="mock.acf",Build="5"},
            Info=new SteamInfo{Id=id,Type="game",Tags={2},OfflineEvidence=true},Blocked=n%4==0};
        g.SurveyFixture(g.Exe);
        for(int i=1;i<files;i++)g.SurveyFixture(root+@"\Support\Tool"+i+".exe");
        return g;
    }
    static PlaySession Evidence(Game g,DateTime at){
        return new PlaySession{Key=PlayShelf.Key(g),Build=g.Install.Key,RendererPath=g.Exe,Started=at,
            Seen=at,Run="500-"+at.Ticks,Pid=500};
    }
    internal static void Run(){
        var paths=new[]{null,"","C:",@"C:\","/","Adventure.exe","adventurE.EXE","Adventure.exe.bak",
            @"C:\bin\MyAdventure.exe",@"D:\bin\Adventure.exe","C:/日本語/Adventure.exe",
            @"C:\adventure.exe\",@"C:\Αθήνα\ΠΑΙΧΝΊΔΙ.exe","παιχνίδι.EXE","Launcher:Adventure.exe","Runner.exe"};
        foreach(var path in paths)foreach(var name in paths)
            Check(Compare.SameName(path,name)==String.Equals(Path.GetFileName(path),name,StringComparison.OrdinalIgnoreCase),
                "basename equivalence");
        var other=Title(2,1);other.ResetProbeFixture();
        string one=other.Root+@"\bin\Runner.exe",two=other.Root+@"\old\RUNNER.exe";
        var files=new[]{one,two,one};
        foreach(var path in files)other.SurveyFixture(path);
        Check(other.ProbeFiles().SequenceEqual(files)&&other.CouldRun("rUNNER.exe")&&!other.CouldRun("ner.exe")&&
            other.HasBinary(one.ToUpperInvariant())&&other.HasBinary(two)&&!other.HasBinary(other.Root+@"\Runner.exe"),
            "duplicate names, case and exact renderer path");
        other.ResetProbeFixture();
        for(int n=0;n<files.Length;n++)other.SurveyFixture(other.Exe);
        Check(!other.CouldRun("Runner.exe")&&!other.HasBinary(one)&&other.CouldRun(Path.GetFileName(other.Exe)),
            "same-size rescan replaces all names");
        Console.WriteLine("PASS Play filename equivalence, ordered duplicates, exact renderer path and rescan invalidation");

        var g=Title(1,2);var library=new List<Game>{g,other};
        var watch=new InstallWatch{Drives=new[]{@"C:\"}};
        var now=DateTime.UtcNow;var session=Evidence(g,now);
        var timeline=new PlayTimeline();var ticket=LaunchTicket.Create(g,null,library,true,now);
        var passive=timeline.Probe(library,watch);
        timeline.Sent(ticket);
        var direct=timeline.Probe(library,watch);
        string exe=Path.GetFileName(g.Exe).ToUpperInvariant(),collision=other.Root+"\\"+exe;
        Action<bool> expect=allowed=>{
            Check(passive.MayInspect(exe,500)==allowed&&passive.Current(session)==allowed&&
                direct.MayInspect(exe,500)==allowed&&direct.Allows(Evidence(g,now),now)==allowed&&
                ticket.Current(library,watch)==allowed,"live collision and build checks");
        };
        expect(true);
        watch.Drives=new[]{@"D:\"};
        Check(!passive.MayInspect(exe,500)&&!passive.Current(session),"drive removed from scope");
        watch.Drives=new[]{@"C:\"};
        var old=other.Exe;other.Exe=collision;other.Info.Protected=true;expect(false);
        other.Exe=old;expect(true);other.Info.Protected=false;
        other.Scaling=new ScalingLink{ExternalOnly=true,File=collision};other.AutoScaleScope=true;
        expect(false);Check(Compare.AppHint(library,exe)==other,"external hint only");
        g.Scaling=new ScalingLink{ExternalOnly=true,File=g.Exe};g.AutoScaleScope=true;
        Check(Compare.AppHint(library,exe)==null,"ambiguous external hints");g.Scaling=null;
        other.Scaling=null;other.QueuedForScaling=other.Install;expect(true);
        other.SurveyFixture(collision);expect(false);other.QueuedForScaling=null;
        other.Blocked=true;expect(false);other.ResetProbeFixture();expect(true);
        watch.FixtureBuildChanged(g.Install.Key);expect(false);
        timeline.Reconcile(library,watch);
        Check(!ticket.Checking&&ticket.Phase==LaunchPhase.Changed,"pending handoff invalidated");
        Console.WriteLine("PASS Play live blocked, protected, queued, external, ambiguous, drive and build changes on retained probes");
    }
    internal static void Measure(string label,int iterations,Action task){
        var method=typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread",Type.EmptyTypes);
        var bytes=method==null?(Func<long>)(()=>0):(Func<long>)Delegate.CreateDelegate(typeof(Func<long>),method);
        var times=new double[3];long allocation=0;
        var timer=new Stopwatch();
        for(int i=0;i<3;i++)task();
        for(int i=0;i<times.Length;i++){
            long before=bytes();timer.Restart();
            for(int k=0;k<iterations;k++)task();
            timer.Stop();allocation+=bytes()-before;
            times[i]=timer.Elapsed.TotalMilliseconds*1000/iterations;
        }
        Array.Sort(times);
        Console.WriteLine("PASS Play cost {0}   {1} us/cycle   {2} bytes/cycle",label,
            times[1].ToString("F1",CultureInfo.InvariantCulture),method==null?"n/a":(allocation/(iterations*times.Length)).ToString());
    }
    internal static void Costs(){
        const int count=768,files=16;
        var library=Enumerable.Range(0,count).Select(i=>Title(i,files)).ToList();
        var watch=new InstallWatch{Drives=new[]{@"C:\"}};
        var at=new DateTime(2026,12,19,12,0,0,DateTimeKind.Utc);
        var timeline=new PlayTimeline();
        var game=library.Last();var session=Evidence(game,at);
        string name=Path.GetFileName(game.Exe);
        Measure("idle 768 games / 12288 files",30,delegate{
            var scope=timeline.Probe(library,watch);
            Check(!scope.MayInspect("Notes.exe",515),"unrelated window");
        });
        Measure("renderer name miss across library",15,delegate{
            Check(!library.Any(g=>g.CouldRun("Notes.exe")),"unrelated executable");
        });
        foreach(var g in library.Where(g=>!g.Blocked).Reverse().Take(4))
            timeline.Sent(LaunchTicket.Create(g,null,library,true,at));
        Check(timeline.Activity.Count()==4,"four requests");
        Measure("four pending / foreground / acceptance",12,delegate{
            timeline.Reconcile(library,watch);
            var scope=timeline.Probe(library,watch);
            Check(scope.MayInspect(name,500)&&PlaySession.Exact(library,game.Exe)==game&&scope.Allows(session,at)
                &&timeline.Probe(library,watch).Allows(session,at),"delayed handoff");
        });
        timeline.Clear();
        Check(timeline.Match(session,timeline.Probe(library,watch),at),"accepted foreground");
        Measure("active / foreground / acceptance",15,delegate{
            var scope=timeline.Probe(library,watch);
            Check(scope.Current(session)&&scope.MayInspect(name,500)&&PlaySession.Exact(library,game.Exe)==game&&
                scope.Allows(session,at)&&timeline.Probe(library,watch).Allows(session,at),"active foreground");
        });
        Deck.MeasurePlayRefresh();
    }
}

partial class Deck {
    internal static void MeasurePlayRefresh(){
        string home=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"FrameDeck-Cost-"+Guid.NewGuid().ToString("N"))).FullName;
        var previous=Hardware.Current;string old=RuntimeSet.Home;
        try{
            Hardware.Current=Hardware.Classify("NVIDIA GeForce RTX 3080");RuntimeSet.Home=home;
            using(var deck=new Deck(home,true))deck.CostRefresh();
        }finally{Hardware.Current=previous;RuntimeSet.Home=old;Directory.Delete(home,true);}
    }
    void CostRefresh(){
        games=Enumerable.Range(1,768).Select(ExampleTitle).ToList();
        refreshHome();
        ExpectPlay(HomeControl("Show Longshot")!=null&&HomeControl("Show Example 1")!=null,"large library");
        PlayProbeTests.Measure("idle UI / 768 games",15,refreshHome);
        PlayProbeTests.Measure("Longshot detail / 768 games",3,delegate{
            shotStatus=shotStatus=="One"?"Two":"One";refreshHome();
        });
        var time=DateTime.UtcNow;
        var a=Evidence(games[0],time,time);var b=Evidence(games[767],time,time);
        PlayProbeTests.Measure("foreground switch / 768 games",3,delegate{
            played=played==a?b:a;refreshHome();
        });
        ExpectPlay(HomeControl("Review "+(played==a?"Example 1":"Example 768"))!=null,"follow in large library");
        PlayProbeTests.Measure("recent game / 768 games",3,delegate{
            played=played==a?b:a;time=time.AddSeconds(1);shelf.Record(played.Key,time);refreshHome();
        });
        ExpectPlay(HomeControl("Show Example 768")!=null,"new recents in large library");
        steamWatch=new InstallWatch();
        steamWatch.RememberResults(true);
        Navigate(HealthPage);
        string key=games[0].Install.Key;
        PlayProbeTests.Measure("rebuild Health / 768 games",1,delegate{
            steamWatch.Completed(key,WatchAction.Checked);LibraryHealth();
        });
        var retained=HomeControl("Game setup for Example 10");
        PlayProbeTests.Measure("one Health result / 768 games",6,delegate{
            steamWatch.Completed(key,WatchAction.Checked);refreshHealthRows();
        });
        ExpectPlay(retained!=null&&HomeControl("Game setup for Example 10")==retained,"unchanged Health row retained");
        PlayProbeTests.Measure("idle Health / 768 games",15,refreshHealthRows);
        PlayProbeTests.Measure("rebuild and first folded Health query / 768 games",2,delegate{
            healthQuery="example768";LibraryHealth();
        });
        ExpectPlay(HomeControl("Game setup for Example 768")!=null&&HomeControl("All    1")!=null,"folded lookup");
        PlayProbeTests.Measure("repeat folded Health query / 768 games",12,redrawHealth);
        steamWatch=null;
        previewPortable=true;
        Navigate(PlayPage);Reindex();
        PlayProbeTests.Measure("open Quick Find before Library / 768 games",3,delegate{indexed=null;QuickFind();CloseFind();});
        PlayProbeTests.Measure("pre-Library exact Lichii updates / 768 games",3,delegate{
            indexed=null;QuickFind();
            FinderControl<System.Windows.Controls.TextBox>(finder).Text="Lichii updates";
            ExpectPlay(FinderControl<System.Windows.Controls.ListBox>(finder).SelectedItem!=null,"available portable section");
            CloseFind();
        });
        Reindex();
        PlayProbeTests.Measure("open Quick Find / 768 games",2,delegate{QuickFind();CloseFind();});
        LayoutForPlay(1050,640);
        PlayProbeTests.Measure("Quick Find first layout / 768 games",4,delegate{
            QuickFind();LayoutForPlay(1050,640);CloseFind();
        });
        PlayProbeTests.Measure("Quick Find interactive search / 768 games",2,delegate{
            QuickFind();LayoutForPlay(1050,640);
            var typed=FinderControl<System.Windows.Controls.TextBox>(finder);
            foreach(char c in "Lichii 4x"){typed.Text+=c;LayoutForPlay(1050,640);}
            CloseFind();
        });
        foreach(string query in new[]{"Open Lichii","Example 725","play example 725"}){
            PlayProbeTests.Measure("open and search "+query+" / 768 games",2,delegate{
                QuickFind();
                FinderControl<System.Windows.Controls.TextBox>(finder).Text=query;
                CloseFind();
            });
        }
        PlayProbeTests.Measure("open and type Open Lichii / 768 games",2,delegate{
            QuickFind();
            var typed=FinderControl<System.Windows.Controls.TextBox>(finder);
            foreach(char c in "Open Lichii")typed.Text+=c;
            CloseFind();
        });
        QuickFind();
        var input=FinderControl<System.Windows.Controls.TextBox>(finder);
        PlayProbeTests.Measure("exact Quick Find / 768 games",3,delegate{
            input.Text=input.Text=="play example 725"?"play example 726":"play example 725";
        });
        PlayProbeTests.Measure("broad Quick Find / 768 games",4,delegate{
            input.Text=input.Text=="Example"?"Exampl":"Example";
        });
        CloseFind();
    }
}
