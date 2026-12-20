using System;
using System.IO;
static class HardwareTests {
    static void Check(bool ok,string msg){if(!ok)throw new Exception("Hardware policy: "+msg);}
    internal static void Run(){
        string home=Path.Combine(Path.GetTempPath(),"fd-gpu-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(home);
        var before=Hardware.Current;
        try{
            var g=new Game{AppId="123",Name="Fixture",Root=home,FoundFG=true,Ready=true,EncoreReady=true,Info=new SteamInfo{Id="123",Type="Game"}};
            var a=Hardware.Classify("NVIDIA GeForce RTX 3080");
            var b=Hardware.Classify("NVIDIA GeForce RTX 5060 Laptop GPU");
            Check(a.Legacy&&!a.Native&&a.Dlss,"3080");
            Check(!b.Legacy&&b.Native&&b.Dlss,"5060");
            Check(Hardware.Classify("NVIDIA GeForce RTX 4070 Ti SUPER").Native,"4070");
            Check(Hardware.Classify("Intel(R) Arc(TM) B580 Graphics").Family==GpuFamily.Arc,"Arc");
            Check(Hardware.Classify("AMD Radeon RX 9070 XT").Family==GpuFamily.Radeon,"Radeon");
            Check(Hardware.Classify("NVIDIA GeForce RTX 3060","Intel UHD Graphics").Uncertain,"hybrid");
            Check(!Hardware.Classify("unrelated 3080").Legacy,"false positive");
            var rows=new System.Collections.Generic.List<string>();
            string nvidia=@"PCI\VEN_10DE&DEV_2206";
            Check(!Hardware.AddAdapter(rows,a.Name,nvidia,null)&&!Hardware.AddAdapter(rows,a.Name,"",0)&&
                !Hardware.AddAdapter(rows," "+a.Name,@"PCI\VEN_1002&DEV_0001",0)&&
                !Hardware.AddAdapter(rows,a.Name,nvidia,43)&&Hardware.AddAdapter(rows,a.Name,nvidia,22)&&rows.Count==0,"invalid WMI or disabled adapter");
            Check(Hardware.AddAdapter(rows,a.Name,nvidia,0)&&rows.Count==1,"recognized WMI adapter");
            foreach(string bad in new[]{"NVIDIA GeForce RTX 3080Ti","NVIDIA GeForce RTX 3080 Ti Ti","NVIDIA GeForce GTX 1080","NVIDIA RTX A3000"})
                Check(Hardware.Classify(bad).Uncertain&&Hardware.Classify(bad).AvoidExternal(new Game()),"unsupported adapter "+bad);
            var four=new RendererFG.Status{appliedFrameGenerationOn=true,activeFrameGeneration="dlss",mode="follow",
                actualFramesPresented=2,appliedMultiplier=2,wrapperNativeMaximumMultiplier=4,safeMaximumMultiplier=4};
            Check(RendererFG.SupportsFour(four)&&RendererFG.BlockReason(true,a)==null&&RendererFG.BlockReason(true,b)==null,"capable renderer");
            four.followGame=false;Check(!RendererFG.SupportsFour(four),"conflicting mode");
            four.followGame=true;four.requestRevision=3;Check(!RendererFG.SupportsFour(four),"pending switch");
            four.appliedRevision=3;four.actualFramesPresented=1;Check(!RendererFG.SupportsFour(four),"no presented generation");
            four.actualFramesPresented=3;Check(!RendererFG.SupportsFour(four),"conflicting presentation counts");
            four.actualFramesPresented=2;Check(RendererFG.SupportsFour(four),"resolved and capable");
            four.safeMaximumMultiplier=2;Check(!RendererFG.SupportsFour(four),"respect safe maximum");
            four.safeMaximumMultiplier=4;four.ampereOutputReuseLatches=1;Check(!RendererFG.SupportsFour(four),"respect output reuse protection");
            foreach(var gpu in new[]{Hardware.Classify("NVIDIA GeForce RTX 4070"),Hardware.Classify(),Hardware.Classify("AMD Radeon RX 9070 XT"),
                Hardware.Classify("Intel Arc B580"),Hardware.Classify(a.Name,b.Name)})
                Check(RendererFG.BlockReason(true,gpu)!=null&&(RendererFG.BlockReason(false,gpu)!=null)==gpu.Uncertain,"independent renderer capability");
            foreach(var h in new[]{b,Hardware.Classify(),Hardware.Classify("AMD Radeon RX 9070 XT"),Hardware.Classify("Intel Arc A750")}){
                Hardware.Current=h;
                Check(Router.Choose(home,g,null)==Route.Keep,"avoid stacked profile and mod");
                bool denied=false;try{Hardware.RequireLegacy();}catch(InvalidOperationException){denied=true;}
                Check(denied,"deny proxy");
            }
            AutoInstall.External(home);
            Check(AutoInstall.Enabled(home)&&AutoInstall.Full(home)&&AutoInstall.Read(home)==null,"archive-free consent");
            Hardware.Current=a;
            Check(Router.Choose(home,g,null)!=Route.Encore,"external consent survives GPU swap");
            var external=AutoInstall.Load(home);
            Check(!external.AllowNeural&&!external.Dynamic&&external.Matches(home),"external consent restricts neural");
            string file=Path.Combine(home,"auto.txt"),archive=Path.Combine(home,"Encore.zip");
            File.WriteAllLines(file,new[]{Router.Consent,archive});
            var current=AutoInstall.Load(home);
            Check(current.Full&&current.Dynamic&&current.Matches(home)&&current.Zip==archive&&!external.Matches(home),"current mode");
            foreach(var lines in new[]{new[]{Router.Consent},new[]{Router.Consent,""},new[]{"FrameDeck / external profiles only / v1",""},
                new[]{Router.Consent,@"C:\..\test.zip"},new[]{Router.Consent,@"C:\files\test.zip:stream.zip"},
                new[]{Router.Consent,@"\\share\test.zip"},new[]{Router.Consent,archive,"extra"},
                new[]{"FrameDeck / RTX Encore 2.7.0 / automatic Dynamic"},new[]{Router.Consent.Replace("v5","v4"),archive}}){
                File.WriteAllLines(file,lines);
                var invalid=AutoInstall.Load(home);
                Check(invalid.Invalid&&!invalid.AllowNeural&&!invalid.Dynamic&&!invalid.Enabled&&!invalid.Full&&!current.Matches(home),"malformed or stale consent");
                var warnings=new System.Collections.Generic.List<string>();
                Check(AutoInstall.Run(home,new System.Collections.Generic.List<Game>{g},warnings)==0&&warnings.Count==1,"pause malformed consent");
                Check(Router.Run(home,archive,null,warnings)==0&&warnings.Count==2,"revocation before planning");
            }
            AutoInstall.External(home);
            Check(external.Matches(home),"replace invalid preference");
            AutoInstall.Save(home,null);
            Check(!AutoInstall.Full(home)&&!AutoInstall.Enabled(home)&&AutoInstall.Load(home).AllowNeural,"independent neural opt-in when auto is off");
            Console.WriteLine("PASS GPU policy, native generation, hybrid fallback and archive-free setup");
        }finally{Hardware.Current=before;Directory.Delete(home,true);}
    }
}
