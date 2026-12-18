using System;
using System.Collections.Generic;
using System.IO;

static class DisplayTests {
    static void Check(bool ok,string name){if(!ok)throw new Exception("Display target: "+name);}
    internal static void Run(){
        const string primary=@"\\.\DISPLAY1",game=@"\\.\DISPLAY2";
        var integrated=new KeyValuePair<string,string>(primary,"Intel Graphics");
        var discrete=new KeyValuePair<string,string>(game,"NVIDIA GeForce RTX 5060");
        var unrelated=new KeyValuePair<string,string>(@"\\.\DISPLAY3","NVIDIA GeForce RTX 3080");
        var outputs=new[]{unrelated,discrete,integrated};
        Check(DisplayTarget.MatchAdapter(primary,outputs)==integrated.Value,"primary integrated output");
        Check(DisplayTarget.MatchAdapter(game.ToLowerInvariant(),outputs)==discrete.Value,"exact game screen");
        Check(DisplayTarget.MatchAdapter(game,new[]{discrete,discrete})=="","ambiguous adapter");
        Check(DisplayTarget.MatchAdapter("unknown",outputs)=="","missing adapter");
        var screen=new DisplayTarget(game,"AMD Radeon",2560,1440,239);
        Check(screen.Target==240&&screen.CaptureTarget(60,false)==240,"game display overrides default");
        Check(screen.CaptureTarget(144,true)==144,"manual target preserved");
        Check(screen.SameMode(new DisplayTarget(game,"",2560,1440,239)),"same mode without adapter lookup");
        Check(!screen.SameMode(new DisplayTarget(primary,"AMD Radeon",2560,1440,239)),"distinct displays on one GPU");
        Check(!screen.SameMode(new DisplayTarget(game,"",2560,1440,144)),"refresh changed");
        Check(!screen.SameMode(new DisplayTarget(game,"",1920,1080,239)),"resolution changed");
        Check(new DisplayTarget(game,"",2560,1440,720).Target==600,"target ceiling");
        Check(new DisplayTarget(game,"",1920,1080,359).Target==360,"high refresh");
        Check(new DisplayTarget(game,"",1920,1080,1).Target==60,"driver default");
        Check(!new DisplayTarget(null,"",2560,1440,240).Known,"missing screen identity");
        var reader=new FrameReader(Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")),"Example.exe",1,60);
        reader.Line("# ==== session pid 43 exe Example.exe started now gpu Test");
        reader.Line("# context sr 1920x1080");
        reader.Retarget(screen.Target);reader.Arm();
        bool refused=false;
        try{reader.Retarget(144);}catch(InvalidOperationException){refused=true;}
        Check(refused&&reader.Target==240,"cannot change scoring target mid-sample");
        Console.WriteLine("PASS display identity, hybrid adapters, refresh limits, manual targets and capture locks");
    }
}
