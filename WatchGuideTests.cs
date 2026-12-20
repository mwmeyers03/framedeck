using System;
using System.Collections.Generic;
using System.Linq;

static class WatchGuideTests {
    static void Check(bool valid,string reason){if(!valid)throw new Exception("Game watch guide: "+reason);}
    static WatchGuide.Snapshot Enabled(){
        return new WatchGuide.Snapshot{Full=true,Watching=true,Included=true,Automatic=true,AllGames=true,Profiles=true,Start=true,Display=true};
    }
    static SteamInstall Install(string id,string build="12"){
        return new SteamInstall{Id=id,Root=@"C:\Fixtures\Game"+id,Build=build};
    }
    static Game Sample(string id="17",string build="12"){
        var install=Install(id,build);
        var g=new Game{AppId=id,Root=install.Root,Install=install,Decision="keep"};
        g.Info.Type="Game";g.Info.Id=id;g.Info.OfflineEvidence=true;g.Info.Tags.Add(2);
        return g;
    }
    static void Queue(){
        var w=new InstallWatch();
        var a=Install("1");var b=Install("2");
        var both=new List<SteamInstall>{a,b};
        Check(!w.Changes(both).Any()&&w.Notice(a.Key)==null,"first observation");
        var due=w.Changes(both);
        Check(due.Count==2&&w.Notice(a.Key)==WatchNotice.Queued,"queued");
        w.Waiting(due);
        Check(w.Notice(a.Key)==WatchNotice.Closing&&w.Notice(b.Key)==WatchNotice.Closing,"exit");
        for(int i=0;i<5;i++){
            w.Retry(a.Key,@"Unable to access C:\private\private.ini");
            w.Retry(b.Key,"Waiting for Steam metadata.");
        }
        var retry=w.Notice(a.Key);
        Check(!retry.Detail.Contains("private")&&retry.Until>DateTime.UtcNow&&w.Notice(b.Key).Detail.Contains("Steam"),"safe retry notice");
        Check(!w.Changes(both).Any()&&w.Notice(a.Key)==retry&&w.HasDeferred,"empty queue retains reason");
        var s=Enabled();var gpu=Hardware.Classify("NVIDIA GeForce RTX 3080");
        Check(s.Describe(Sample("1"),gpu,retry,DateTime.UtcNow).Sooner&&!s.Describe(Sample("1"),gpu,retry,retry.Until).Sooner,"deadline");
        Check(!w.TrySooner(b.Key,retry)&&w.TrySooner(a.Key,retry)&&!w.TrySooner(a.Key,retry),"exact snapshot only");
        Check(w.Changes(both).Single()==a&&w.HasDeferred,"expedite isolated");
        Check(w.Next(new[]{a,Install("3")})!=a,"new games keep priority");
        w.Retry(a.Key);
        Check(w.Notice(a.Key).Until>DateTime.UtcNow,"one early check only");
        w.Done.Add(a.Key);w.Completed(a.Key);
        Check(w.Notice(a.Key)==null&&!w.Changes(both).Any(),"success clears status");
        var replacement=Install("2","13");
        var next=new List<SteamInstall>{a,replacement};
        var inventory=new List<Game>{Sample("2")};
        Check(!w.Changes(next,inventory).Any()&&w.Notice(b.Key)==WatchNotice.BuildChanged&&!w.HasDeferred,"retire old build");
        Check(!w.TrySooner(b.Key,w.Notice(b.Key))&&s.Describe(inventory[0],gpu,w.Notice(b.Key),DateTime.UtcNow).Title=="New build detected","no cross-build actions");
        Check(w.Changes(next).Single()==replacement,"stable new build");
        Check(w.Notice(b.Key)==null,"drop superseded profile");
        Check(!w.Changes(new List<SteamInstall>{a,replacement,replacement}).Any()&&w.Notice(replacement.Key)==null,"ambiguous");
        Console.WriteLine("PASS Game watch isolates retries, deadlines and installation changes");
    }
    static void Routing(){
        var now=DateTime.UtcNow;
        var legacy=Hardware.Classify("NVIDIA GeForce RTX 3080");
        var native=Hardware.Classify("NVIDIA GeForce RTX 5060");
        var state=Enabled();var g=Sample();g.FoundFG=true;g.EncoreReady=true;
        Check(state.Describe(g,legacy,null,now).Title=="Encore candidate","legacy");
        g.EncoreReady=false;g.Ready=state.Compatible=true;
        Check(state.Describe(g,legacy,null,now).Title=="Encore candidate","reviewed legacy");
        state.External=true;
        Check(state.Describe(g,legacy,null,now).Setting==WatchGuide.Auto,"no mod consent");
        state.External=false;
        Check(state.Describe(g,native,null,now).Title=="Check in-game support","DLL alone");
        foreach(var gpu in new[]{Hardware.Classify("AMD Radeon RX 7900"),Hardware.Classify("Intel Arc A770"),Hardware.Classify("NVIDIA GeForce RTX 2080")}){
            Check(state.Describe(g,gpu,null,now).Title=="LSFG setup held","non-native file conflict");
        }
        foreach(var gpu in new[]{Hardware.Classify("AMD Radeon","NVIDIA GeForce RTX 5060"),Hardware.Classify()}){
            Check(state.Describe(g,gpu,WatchNotice.Queued,now).Title=="GPU check needed","unconfirmed GPU");
        }
        g.Info.Protected=true;
        Check(state.Describe(g,legacy,null,now).Title=="External profiles only","protected");
        g.Info.Protected=false;g.Info.Tags.Add(1);state.AllGames=false;
        Check(state.Describe(g,legacy,null,now).Setting==WatchGuide.Coverage,"mixed modes");
        g.Scaling=new ScalingLink{ExternalOnly=true};state.Start=false;
        Check(state.Describe(g,legacy,null,now).Setting==WatchGuide.Startup,"helper guidance");
        Check(g.Decision=="keep","diagnostics do not route");
        Console.WriteLine("PASS Game watch hardware, protected games and LSFG guidance");
    }
    static void Holds(){
        var s=Enabled();var g=Sample();
        Func<WatchGuide> view=()=>s.Describe(g,Hardware.Classify("NVIDIA GeForce RTX 5060"),null,DateTime.UtcNow);
        s.Invalid=true;Check(view().Setting==WatchGuide.Auto,"invalid consent");s.Invalid=false;
        s.Watching=false;Check(view().Setting==WatchGuide.Steam,"watch off");s.Watching=true;
        g.Install.Launcher=new LauncherEntry{Store="GOG"};Check(view().Setting==WatchGuide.Stores,"other stores");
        s.Other=true;s.Included=false;Check(view().Setting==WatchGuide.Steam,"scope");
        s.Monitor=true;Check(view().Title=="Monitoring only","monitor");s.Monitor=false;
        s.Paused=true;Check(view().Title=="Automatic tests paused","independent pause");s.Paused=false;
        s.Choice=ScalingChoice.PreferGame;Check(view().Title.Contains("In-game"),"preference");
        s.Choice=ScalingChoice.Auto;g.FGEditsPaused=true;Check(view().Title=="DLSS FG edits paused","undo");
        var updated=Sample();var another=Sample("18");var newer=Sample("17","13");
        Check(Deck.Replacement(new[]{another,updated},g)==updated&&Deck.Replacement(new[]{another,newer},g)==null&&
            Deck.Replacement(new[]{updated,Sample()},g)==null,"only unique replacement");
        Console.WriteLine("PASS Game watch links, independent pauses and selection identity");
    }
    internal static void Run(){Queue();Routing();Holds();HealthGroups();}
    static void HealthGroups(){
        var g=Sample();
        var old=Hardware.Current;
        try{
            var gpu=Hardware.Current=Hardware.Classify("NVIDIA GeForce RTX 3080");
            Func<SetupResult> read=()=>SetupResult.Describe(g,gpu,null);
            g.Install.FileName="fixture.acf";g.Name="Fixture";
            g.External="LSFG Adaptive";g.Scaling=new ScalingLink{File="fixture.exe",Target=240,Shared=true};
            Check(read().Group==SetupGroup.Configured&&read().CanPlay&&read().Title.Contains("240"),"profile and play action");
            g.Scaling.NeedsProof=true;
            Check(read().Group==SetupGroup.Play,"unverified renderer");
            g.FGState=FgSetting.Conflict;
            Check(read().Group==SetupGroup.Review&&!read().CanPlay,"conflict before renderer");
            var guide=Enabled();
            Check(guide.Describe(g,gpu,null,DateTime.UtcNow).Title==read().Title,"conflict matches Health");
            g.Scaling.Block("Saved generator conflicts with Auto Scale.");
            Check(guide.Describe(g,gpu,null,DateTime.UtcNow).Title==read().Title,"conflict matches after LSFG refresh");
            foreach(var notice in new[]{WatchNotice.Repair,WatchNotice.SettingsChanged})
                Check(guide.Describe(g,gpu,notice,DateTime.UtcNow).Title==SetupResult.Describe(g,gpu,notice).Title,"health queue guidance");
            g.Scaling.Issue="";
            g.FGState=FgSetting.Saved;g.Scaling.NeedsProof=false;
            Check(read().Group==SetupGroup.Review&&read().Title.Contains("Two"),"stacking warning");
            g.FGState=FgSetting.Unchecked;g.Info.Protected=true;g.FoundFG=true;
            gpu=Hardware.Current=Hardware.Classify("NVIDIA GeForce RTX 5060");
            Check(read().Group==SetupGroup.Review&&!read().CanPlay,"restricted native and LSFG startup mismatch");
            g.FoundFG=false;
            Check(read().Group==SetupGroup.Configured&&read().Detail.Contains("publisher"),"protected external only");
            g.Info.Protected=false;
            Check(SetupResult.Describe(g,gpu,WatchNotice.BuildChanged).Group==SetupGroup.Review,"changed build");
            Check(SetupResult.Describe(g,gpu,null,true).Group==SetupGroup.Review,"failed audit");
            gpu=Hardware.Current=Hardware.Classify("Intel UHD","NVIDIA GeForce RTX 5060");
            Check(read().Group==SetupGroup.Review,"hybrid routing");
            g.External="";g.Scaling=null;
            foreach(var name in new[]{"AMD Radeon RX 7900 XT","Intel Arc A770"}){
                gpu=Hardware.Current=Hardware.Classify(name);
                Check(read().Group==SetupGroup.Other&&!read().CanPlay&&read().Detail.Contains(gpu.Family==GpuFamily.Arc?"XeSS":"FSR"),"vendor guidance");
            }
            g.Deferred=true;
            Check(read().Group==SetupGroup.Other&&!read().CanPlay&&!SetupResult.Include(Sample("993090")),"cached and helper separation");
        }finally{Hardware.Current=old;}
        Console.WriteLine("PASS setup health across GPU families, conflicts, verified launch routes, protected and cached entries");
    }
}
