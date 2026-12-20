using System;
using System.IO;
using System.Linq;

static class TrialOutputTests {
    static void Check(bool ok,string msg){if(!ok)throw new Exception("Trial display: "+msg);}
    static void Reject(Action action,string msg){
        try{action();}catch(IOException){return;}
        throw new Exception("Accepted "+msg);
    }
    const string Device=@"\\.\DISPLAY2",Adapter="NVIDIA GeForce RTX 3080",Card=@"PCI\VEN_10DE&DEV_2206\fixture";
    static Hardware Gpu(string driver="32.0.15.0001",string name=Adapter,string device=Card){
        return Hardware.Classify(name).WithDriver(device,driver);
    }
    static DisplayTarget Screen(int hz,string monitor="screen-a",string name=Adapter){
        return new DisplayTarget(Device,name,2560,1440,hz,monitor);
    }
    internal static TrialOutput Output(Live s,int hz){return TrialOutput.From(Gpu(),Screen(hz),s);}
    static Live Session(){
        return new Live{api="d3d12",process=new Live.Owner{id=42,startedAt="test"},
            gpu=new Live.Card{architecture="Ampere",driver="555.00"},
            frameGeneration=new Live.Feature{state="active",mode="dynamic",dll="310.7.0"},
            neuralRendering=new Live.Feature{state="off",dll="310.8.0"},
            superResolution=new Live.Feature{output=new[]{2560,1440},render=new[]{1485,835},preset="K",dll="310.7.128",state="active"}};
    }
    static TrialResult Row(int hz,int fps){
        return TrialResult.Measure(Enumerable.Repeat(1000.0/fps,30*fps).ToList(),4,hz,"G","R");
    }
    static QualityRow Score(int hz,int fps){
        var r=Row(hz,fps);
        return QualityRow.From("k/balanced","k/game",new[]{r,r,r});
    }
    internal static void Run(){
        var s=Session();var a=Output(s,240);
        var report=new Game();
        Check(report.ObservedTarget(s)==0,"no implicit history goal");
        report.RememberOutput(a);Check(report.ObservedTarget(s)==240,"observed goal");
        report.RememberOutput(Output(s,165));report.RememberOutput(a);
        Check(report.ObservedTarget(s)==0&&report.MixedDisplay(s),"mixed displays withhold comparisons");
        s.process.id++;report.RememberOutput(Output(s,144));
        Check(report.ObservedTarget(s)==144&&report.ObservedTarget(Session())==0&&!report.MixedDisplay(s),"distinct launch");
        s=Session();
        Check(a.Hz==240&&a.StillAttached(Gpu(),Screen(240)),"current output");
        Check(!a.Same(Output(s,239))&&!a.Same(Output(s,144))&&Output(s,239).Hz==240,"nominal and raw modes");
        Check(!a.StillAttached(Gpu(),Screen(240,"replacement"))&&!a.StillAttached(Gpu(),new DisplayTarget("other",Adapter,2560,1440,240,"screen-a")),"monitor or port change");
        Check(!a.StillAttached(Gpu("32.0.15.0002"),Screen(240))&&!a.StillAttached(Gpu(device:Card+"2"),Screen(240)),"driver and adapter swap");
        Check(!a.StillAttached(Gpu(name:"NVIDIA GeForce RTX 3070"),Screen(240,name:"NVIDIA GeForce RTX 3070")),"same architecture");
        Check(Output(s,0)==null&&TrialOutput.From(Gpu(),null,s)==null&&TrialOutput.From(Gpu(),Screen(240,""),s)==null&&
            TrialOutput.From(Gpu(""),Screen(240),s)==null&&TrialOutput.From(Gpu(),Screen(240,name:"Intel"),s)==null&&
            TrialOutput.From(Hardware.Classify(Adapter,"AMD Radeon"),Screen(240),s)==null,"unknown and ambiguous are not 60 Hz");
        s.gpu.driver="555.01";Check(!a.Same(Output(s,240)),"live driver");
        s.gpu.architecture="Ada";Check(Output(s,240)==null,"reject contradictory renderer");
        s=Session();s.superResolution.output[0]=1920;Check(!a.Same(Output(s,240)),"output resolution");
        s=Session();s.superResolution.preset="M";s.superResolution.render=new[]{1280,720};
        Check(a.Same(Output(s,240))&&Compare.Profile(s,a)!=Compare.Profile(Session(),a),"planned model and input changes keep display, separate NR");
        s=Session();s.process.id++;
        Check(!a.Same(Output(s,240))&&a.Scope==Output(s,240).Scope,"session guard without process-specific history");
        Console.WriteLine("PASS trial identity, driver, adapter, output, resolution and unknown display");
        var home=RuntimeSet.Home;
        var dir=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"trial-"+Guid.NewGuid().ToString("N"))).FullName;
        try{
            RuntimeSet.Home=dir;s=Session();
            AutoNR.Enable(true);Check(AutoNR.Enabled,"NR pilot opt-in");
            File.WriteAllText(Path.Combine(dir,"nr-pilot.txt"),"revoked");
            Check(!AutoNR.Confirmed(),"NR revocation despite cached state");AutoNR.Load();
            Quality.Enable(true);
            Check(Quality.Follow&&Quality.Allowed(144)&&!Quality.Allowed(0)&&!Quality.Allowed(480),"new consent");
            Quality.SetFollow(false);
            Check(!Quality.Follow&&Quality.Allowed(240)&&!Quality.Allowed(165),"240-only preference");
            Quality.SetFollow(true);
            Quality.EnableGraphics(true);Quality.EnableLive(true);
            Check(Quality.MayChangeGraphics()&&Quality.MayWriteLive(),"independent action opt-ins");
            File.WriteAllText(Path.Combine(dir,"native-graphics.txt"),"revoked");
            File.WriteAllText(Path.Combine(dir,"live-sr.txt"),"revoked");
            Check(!Quality.MayChangeGraphics()&&!Quality.MayWriteLive(),"revocation despite cached state");
            Quality.Load();
            foreach(int hz in new[]{60,120,144,165,240,360}){
                int floor=(int)TrialResult.RequiredBase(hz);
                var score=Score(hz,floor);
                Check(score.Pass&&score.Coverage==100&&!Score(hz,floor-1).Pass,"sustained pacing at "+hz);
                var game=new Game{AppId=(9000+hz).ToString()};var q=game.Tuning;
                var output=Output(s,hz);
                q.plan=Quality.Begin(s,"k/game","k/balanced",output);
                q.plan.Rows.Add(score);q.plan.Optimize();q.Save();
                Check(q.plan.Queued!=null,"queued quality step");
                var copy=new Quality(game);var now=DateTime.UtcNow;
                Check(copy.plan.Goal==hz&&copy.plan.BoundTo(output)&&copy.plan.Best().Pass&&!copy.Observed(now),"stored target without write authority");
                Check(copy.Observe(output,s,"k/game","k/balanced",now)&&copy.Observed(now)&&!copy.Observed(now.AddMinutes(1)),"recent evidence");
                Check(copy.FinalStatusMatches(s,Gpu(),Screen(hz)),"same output at exit");
                var changed=Session();changed.superResolution.output=new[]{1280,800};changed.superResolution.render=new[]{742,464};
                Check(!copy.FinalStatusMatches(changed,Gpu(),Screen(hz)),"same launch changed from 1440p to 800p at exit");
                changed=Session();changed.neuralRendering.state="active";
                Check(!copy.FinalStatusMatches(changed,Gpu(),Screen(hz)),"late NR edit");
                changed=Session();changed.superResolution.preset="M";
                Check(!copy.FinalStatusMatches(changed,Gpu(),Screen(hz)),"late preset change");
                changed=Session();changed.process.startedAt="later";
                Check(!copy.FinalStatusMatches(changed,Gpu(),Screen(hz))&&!copy.FinalStatusMatches(null,Gpu(),Screen(hz)),"other launch or absent status");
                Check(!copy.Observe(null,s,"k/game","k/balanced",now)&&!copy.Observed(now),"unknown cancels exit permission");
                copy.plan.Rows[0].Hz=hz==240?144:240;
                Reject(copy.plan.Validate,"row from another target");
                Check(!GraphicsTrial.Improve(score,copy.plan.Rows[0]),"graphics cross-target rejection");
            }
            var r=Row(144,60);
            Reject(()=>QualityRow.From("k/game","k/game",new[]{r,r,Row(240,60)}),"mixed samples");
            Check(new QualityRow().Goal==240,"legacy scores always 240");
            Console.WriteLine("PASS 60, 120, 144, 165, 240 and 360 Hz timing, plan persistence, consent and restart guards");
            Migration(s);
            Quality.Enable(false);
        }finally{RuntimeSet.Home=home;Directory.Delete(dir,true);}
    }
    static void Migration(Live s){
        var g=new Game{AppId="7733"};
        var q=g.Tuning;
        q.plan=Quality.Begin(s,"k/game","k/balanced");q.plan.Original="j/game";
        var legacy=Score(240,60);legacy.Hz=0;q.plan.Rows.Add(legacy);q.plan.Queued="k/quality";q.Save();
        var now=DateTime.UtcNow;var output=Output(s,165);
        Check(!q.Observe(output,s,"k/game","k/balanced",now)&&!q.Observed(now)&&q.plan.Rows.Count==1,"transient observation");
        Check(!q.Observe(output,s,"k/game","k/balanced",now.AddSeconds(12))&&q.plan.Rows.Count==1,"gap cannot confirm change");
        for(int i=14;i<=22;i+=2)Check(!q.Observe(output,s,"k/game","k/balanced",now.AddSeconds(i)),"migrate");
        var saved=new Quality(g).plan;
        Check(saved.Context==null&&saved.Original=="j/game"&&saved.Rows.Count==0&&saved.Queued==null,"fresh start retains undo");
        var path=Path.Combine(RuntimeSet.Home,"Benchmarks");
        Check(Directory.GetFiles(path,"DLSS240-7733.json.*.bak").Length==1,"archived unscoped history");
        q.plan=Quality.Begin(s,"k/game","k/balanced",output);q.plan.Queued="m/game";q.plan.Pending=true;
        Check(Quality.CanRestorePair(q.plan,"m/game")&&!Quality.CanRestorePair(q.plan,"j/game"),"only tracked provisional edit is restorable");
        var other=Output(s,240);
        for(int i=0;i<=10;i+=2)q.Observe(other,s,"m/game","m/balanced",now.AddSeconds(i));
        Check(q.Held&&q.plan.Pending&&q.plan.BoundTo(output)&&!q.Observed(now),"keep provisional recovery");
        q.plan.Graphics=new GraphicsTrial{Phase="Kept"};
        q.plan.Graphics.Steps.Add(new GraphicsStep{Name="prior",Baseline=Score(165,60),Started=true,Applied=true});
        Reject(()=>q.PrepareReset("j/game",true),"untracked edit during combined restore");
        Reject(()=>q.PrepareReset("m/game",false),"retest over a pending change");
        q.PrepareReset("m/game",true);
        var interrupted=new Quality(g);
        Check(interrupted.Held&&!interrupted.plan.Pending&&interrupted.plan.Current=="m/game"&&interrupted.plan.Original=="k/game"&&
            interrupted.Trial.Step.Applied&&interrupted.plan.Queued==null,"combined graphics and provisional pair recovery");
        q=new Quality(new Game{AppId="7734"});
        q.plan=Quality.Begin(s,"k/game","k/balanced",output);
        q.plan.Graphics=new GraphicsTrial{Phase="Queued"};
        q.plan.Graphics.Steps.Add(new GraphicsStep{Name="test",Baseline=Score(165,60),Started=true});
        for(int i=0;i<=10;i+=2)q.Observe(other,s,"k/game","k/balanced",now.AddSeconds(i));
        Check(q.Held&&q.Trial.Step.Started&&q.plan.BoundTo(output),"retain incomplete graphics rollback");
        Reject(()=>q.PrepareReset("j/game",false),"retest over incomplete graphics rollback");
        q=new Quality(new Game{AppId="7735"});
        q.plan=Quality.Begin(s,"k/game","k/balanced",output);
        q.plan.Rows.Add(Score(165,60));q.Save();
        Reject(()=>q.PrepareReset("j/game",true),"restore over explicit manual choice");
        q.PrepareReset("j/game",false);
        Check(q.plan.Current=="j/game"&&q.plan.Original=="j/game"&&q.plan.Rows.Count==0&&q.Held,"retest from a manual choice");
        q.plan.Queued="k/game";Reject(q.plan.Validate,"unscoped queued edit");
        q=new Quality(new Game{AppId="7736"});
        q.plan=Quality.Begin(s,"k/game","k/balanced",output);
        q.plan.Rows.Add(Score(165,60));q.plan.Current="m/quality";
        Check(!q.plan.ReturnFromIgnored("j/quality")&&!q.plan.ReturnFromIgnored(null),"unknown fallback cannot schedule a return");
        Check(q.plan.ReturnFromIgnored("k/balanced")&&q.plan.ReturningIgnored&&!Quality.MaySwap(q.plan),"only return to the active measured winner");
        q.Save();q=new Quality(new Game{AppId="7736"});
        Check(q.plan.ReturningIgnored&&!q.Observed(now),"ignored request needs fresh evidence");
        q.Observe(output,s,"m/quality","k/balanced",now);
        Check(q.Observed(now)&&q.FinalStatusMatches(s,Gpu(),Screen(165)),"matching fallback can return");
        q.Observe(output,s,"j/quality","k/balanced",now);
        Check(!q.Observed(now),"external edit cancels fallback");
        Console.WriteLine("PASS previous plan archive, preserved undo and interrupted edit recovery");
    }
}
