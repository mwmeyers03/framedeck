using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;

static class RendererTests {
    static void Check(bool pass,string description){if(!pass)throw new Exception("Renderer check failed: "+description);}
    static void RunSamples(){
        var start=DateTime.UtcNow;var batch=new SustainedRender();
        for(int i=0;i<8;i++)Check(!batch.Add("launcher",6,start.AddSeconds(2*i)),"low activity");
        for(int i=8;i<13;i++)Check(!batch.Add("game",80,start.AddSeconds(2*i)),"changed process");
        Check(!batch.Add("game",-1,start.AddSeconds(26)),"gap resets");
        for(int i=14;i<20;i++)Check(batch.Add("game",70,start.AddSeconds(2*i))==(i==19),"sustained GPU");
        Check(!batch.Add("game",90,start.AddSeconds(48)),"long stall");
    }
    internal static void Run(){
        RunSamples();
        string previous=RuntimeSet.Home,home=Path.Combine(Path.GetTempPath(),"fdr-"+Guid.NewGuid().ToString("N").Substring(0,16));
        string root=Path.Combine(home,"Example"),dir=Path.Combine(root,@"engine\out"),exe=Path.Combine(dir,"bb-probe.exe");
        string common=Path.Combine(home,@"steamapps\common");
        try{
            Directory.CreateDirectory(dir);RuntimeSet.Home=home;
            string launcher=Path.Combine(root,"Bloodborne.exe");
            File.Copy(Assembly.GetExecutingAssembly().Location,exe);File.Copy(exe,launcher);
            File.WriteAllText(Path.Combine(root,"lantern.ini"),"frame_gen=off\n");
            File.WriteAllText(Path.Combine(dir,"nvngx_dlss.dll"),"fixture");
            var a=OtherStores.Map(new LauncherEntry{Root=root,Name="Example",Store="Shortcut",Exe=launcher});
            var g=OtherStores.Inspect(common,a,null);
            Check(g.CanObserve&&g.CandidateRenderer(exe)&&!g.CandidateRenderer(launcher)&&!g.Learned,"observe only the render app");
            string log="Starting: '"+exe+"' 'fixture'\nGPU: window and Vulkan presenter ready\nLoad: 60.2 FPS (1 over 33 ms)\nbb-probe exited with code 0\n";
            Check(Game.PresenterLog(log,exe)&&!Game.PresenterLog(log,launcher)&&!Game.PresenterLog(log.Replace("ready","failed"),exe),"specific presenter");
            var logs=Directory.CreateDirectory(Path.Combine(root,"logs"));
            File.WriteAllText(Path.Combine(logs.FullName,"last_session.log"),log);
            Check(!g.LanternLogs(exe),"one log is insufficient");
            File.WriteAllText(Path.Combine(logs.FullName,"previous_session.log"),log);
            g.Inspect(true);
            Check(g.Learned&&g.Exe==exe&&g.ExternalTarget&&!g.Info.Eligible&&!g.EncoreReady&&g.RendererProof.Contains("Lantern"),"external only");
            File.WriteAllText(Path.Combine(root,"lantern.ini"),"frame_gen=on\n");
            g.Inspect(true);Check(!g.Learned&&!g.GenerationClear(),"avoid stacking");
            File.WriteAllText(Path.Combine(root,"lantern.ini"),"frame_gen=off\n");
            File.Delete(Path.Combine(logs.FullName,"previous_session.log"));
            g.RememberRenderer(exe);
            g=OtherStores.Inspect(common,a,null);
            Check(g.Learned&&g.Exe==exe&&g.RendererProof.Contains("Observed"),"build-specific evidence");
            File.AppendAllText(exe,"new");
            g.Inspect(true);Check(!g.Learned&&!g.ExternalTarget,"changed binary rejected");
            File.WriteAllText(Path.Combine(dir,"EasyAntiCheat.exe"),"");
            g.Inspect(true);Check(g.Blocked&&!g.CanObserve,"protection blocks learning");
            Console.WriteLine("PASS renderer identity, sustained 3D activity, foreground gaps, log evidence, conflict and update invalidation");
        }finally{
            RuntimeSet.Home=previous;
            if(Path.GetDirectoryName(home)==Path.GetTempPath().TrimEnd('\\')&&Path.GetFileName(home).StartsWith("fdr-"))Directory.Delete(home,true);
        }
    }
}
