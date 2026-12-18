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
            AutoInstall.Save(home,null);
            Check(!AutoInstall.Full(home)&&!AutoInstall.Enabled(home),"disable");
            Console.WriteLine("PASS GPU policy, native generation, hybrid fallback and archive-free setup");
        }finally{Hardware.Current=before;Directory.Delete(home,true);}
    }
}
