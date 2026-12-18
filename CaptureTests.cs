using System;
using System.IO;

static class CaptureTests {
    static void Check(bool ok,string message){if(!ok)throw new Exception("Automatic capture: "+message);}
    const string Session="# ==== session pid 43 exe Example.exe started now gpu Test";
    const string Context="# context from frame 0: sr 1280x720 -> 1920x1080";
    static FrameReader Reader(int mode){
        return new FrameReader(Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")),"Example.exe",mode,144);
    }
    internal static void Run(){
        var r=Reader(2);
        string row="1 10 10 1.0 2.5 1";
        r.Line(Session.Replace("Example.exe","Wrong.exe"));r.Line(Context);r.Line(row);
        r.Line(Session);r.Line(row);
        Check(!r.Ready&&r.Signals==0,"wrong executable or missing context");
        r.Line(Context);
        foreach(string bad in new[]{"# comment","1 missing","0 10 10 1.0 2.5 1","3 10 0 1.0 2.5 1",
            "4 10 NaN 1.0 2.5 1","5 10 10 1.0 2.5 -","6 10 10 1.0 2.5 3",row+" orphan"})r.Line(bad);
        Check(r.Ready&&!r.Recording&&r.Signals==0,"invalid or mismatched frames cannot trigger capture");
        var gate=new CaptureGate();var now=new DateTime(2026,1,1,0,0,0,DateTimeKind.Utc);
        for(int i=0;i<=12;i++){
            r.Line((i+1)+" 10 10 1.0 2.5 1");
            Check(gate.Ready(now.AddSeconds(i),r.Pid,r.Signals)==(i==12),"12 seconds of matching frames");
        }
        Check(!gate.Active&&!gate.Ready(now.AddSeconds(13),43,14),"one trigger per window");
        r.Arm();r.Line(row);
        Check(r.Recording&&r.Signals==13&&r.Seconds==0,"signals do not pollute capture or warmup");
        r.Fail("cancelled");r.Line("# end");r.Line(row);
        Check(!r.Ready&&r.Signals==13,"closed session");
        var baseline=Reader(1);baseline.Line(Session);baseline.Line(Context);baseline.Line("7 10 10 1.0 - -");
        Check(baseline.Signals==1,"generation off");
        var dynamicMode=Reader(5);dynamicMode.Line(Session);dynamicMode.Line(Context);
        dynamicMode.Line(row);dynamicMode.Line("2 10 10 1.0 2.5 2");dynamicMode.Line("3 10 10 1.0 2.5 6");
        Check(dynamicMode.Signals==2,"variable generation with bounded counts");
        foreach(string why in new[]{"lost focus","process changed","missed polls","clock reversed","stale timing","counter reset"}){
            gate.Reset();
            for(int i=0;i<12;i++)Check(!gate.Ready(now.AddSeconds(i),43,100+i),"no early trigger");
            if(why=="lost focus")gate.Ready(now.AddSeconds(11.5),0,111);
            if(why=="process changed")gate.Ready(now.AddSeconds(11.5),88,111);
            if(why=="clock reversed")gate.Ready(now.AddSeconds(10),43,111);
            if(why=="counter reset")gate.Ready(now.AddSeconds(11.5),43,1);
            if(why=="stale timing")for(int i=12;i<=15;i++)Check(!gate.Ready(now.AddSeconds(i),43,111),"stale stream");
            Check(!gate.Ready(now.AddSeconds(why=="missed polls"?14:why=="stale timing"?16:12),43,112)&&gate.Remaining>=9,why);
        }
        Console.WriteLine("PASS automatic capture timing, foreground continuity, stream freshness and game identity");
    }
}
