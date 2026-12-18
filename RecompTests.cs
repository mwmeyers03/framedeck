using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

static class RecompTests {
    static void Check(bool ok,string label){if(!ok)throw new Exception("RecompLauncher: "+label);}
    static string Json(string path){return path.Replace("\\","\\\\");}
    internal static void Run(){
        var home=Path.Combine(Path.GetTempPath(),"fr-"+Guid.NewGuid().ToString("N").Substring(0,9));
        string old=RuntimeSet.Home;
        try{
            RuntimeSet.Home=home;
            string root=Path.Combine(home,"Library"),game=Path.Combine(root,"example");
            string common=Path.Combine(home,@"steamapps\common"),file=Path.Combine(home,"library.json");
            var drives=new[]{Path.GetPathRoot(home)};
            string dir=Path.Combine(game,"Game");Directory.CreateDirectory(dir);
            string exe=Path.Combine(dir,"Render.exe"),setup=Path.Combine(game,"Setup.exe");
            File.Copy(Assembly.GetExecutingAssembly().Location,setup);
            string manifest=Path.Combine(game,"recomplauncher.json");
            File.WriteAllText(manifest,"{\"start\":{\"program\":[\"Game/Render.exe\",\"Game/Render\",\"Setup.exe\",\"../escape.exe\",\"tools/Compiler.exe\"]}}");
            File.WriteAllText(file,"{\"format\":4,\"settings\":{\"library_dir\":\""+Json(root)+"\",\"library_dirs\":[]},\"installed\":{\"example\":{\"id\":\"example\",\"name\":\"Example\",\"path\":\""+Json(game)+"\",\"exe\":\"Setup.exe\",\"version\":\"1.0\"},\"shared\":{\"id\":\"shared\",\"name\":\"Shared\",\"path\":\""+Json(home)+"\",\"files_in_place\":true,\"exe\":\"Wrong.exe\"}}}");
            var disabled=new LauncherIndex.Index(new string[0]);disabled.Recomp(file);
            Check(disabled.Results().Count==0,"excluded metadata");
            Func<SteamInstall> read=delegate{
                var idx=new LauncherIndex.Index(drives);var notices=new List<Game>();idx.Recomp(file,notices);
                Check(notices.Count==1&&notices[0].RecompListing&&notices[0].Root==null&&notices[0].Deferred,"shared folder is display-only");
                return OtherStores.Map(idx.Results().Single());
            };
            var waiting=read();var g=OtherStores.Inspect(common,waiting,null);
            Check(g.Recomp&&g.Exe==null&&!g.CanObserve&&!g.ExternalTarget&&g.Reason.Contains("Render.exe"),"no setup targeting");
            File.Copy(setup,exe);
            var ready=read();
            g=OtherStores.Inspect(common,ready,null);
            Check(ready.Key!=waiting.Key&&g.ExternalTarget&&g.Exe==exe&&!g.Info.Eligible&&g.GenerationClear(),"game compiled");
            var watch=new InstallWatch{Drives=drives,Other=true};
            watch.Done.Add(ready.Key);
            string ini=Path.ChangeExtension(exe,"ini");File.WriteAllText(ini,"[dlss]\r\nframe_gen = fsr3\r\n");
            var native=read();
            Check(!g.GenerationClear()&&native.Key!=ready.Key,"live generation guard");
            g=OtherStores.Inspect(common,native,null);g.Watched=true;
            Check(g.OtherGenerator&&!g.ExternalTarget&&Router.Choose(home,g,null)==Route.Keep,"avoid stacking");
            File.WriteAllText(ini,"frame_gen=0\n");
            var list=new List<SteamInstall>{read()};var inventory=new List<Game>{g};
            Check(watch.Changes(list,inventory).Count==0&&watch.Changes(list,inventory).Single().Key==ready.Key,"old mode revisited");
            File.WriteAllText(ini,"frame_gen=0\nframe_gen=fsr3\n");
            Check(!g.GenerationClear(),"ambiguous generation");
            File.WriteAllText(ini,"frame_gen=0\n");
            File.WriteAllText(Path.Combine(dir,"EasyAntiCheat.exe"),"fixture");
            g=OtherStores.Inspect(common,read(),null);Check(g.Blocked&&!g.ExternalTarget,"protection");
            string before="# test\r\n[display]\r\n# upscaling = off\r\nupscaling = auto\r\nframe_generation_method = fsr3\r\n\r\n[audio]\r\nvolume = 13\r\n";
            string changed=Astral.Edit(before);
            Check(changed.Contains("upscaling = dlss")&&changed.Contains("upscaling_quality = quality")&&changed.Contains("frame_generation_method = fsr3")&&Astral.Edit(changed,before)==before,"upscaler-only restore");
            Check(Astral.Edit(changed.Replace("13","16"),before)==before.Replace("13","16"),"preserve other preferences");
            var fake=RecompSession.Parse(new StringReader("[host] dlaa: NGX up; DLSS available\n[host] dlssg: frame generation auto; using NVIDIA DLSS Frame Generation\n"));
            Check(fake.Generator==null&&fake.Scale==null,"capabilities do not prove FG");
            const string sample="[host] dlaa: DLSS feature created at 1280x720, preset K, test\n"+
                "[host] dlaa: DLSS, 32 frames resolved (scene 1280x720, output 1920x1080; 0 resets)\n"+
                "[host] dlssg: frame generation runs, 2x, AMD FSR 3 frame generation\n"+
                "[host] ffxfg: GPU time per frame made, mean of 60: 1.53 ms (test)\n"+
                "[host] frametime: 60 s: 3600 frames in 60.0 s, mean 60.0 fps, 1% low 50.0 fps, over 25 ms 3, 50 ms 0, 100 ms 0\n"+
                "[host] frametime: exit: 500 frames in 10.0 s, mean 50.0 fps, 1% low 48.0 fps, over 25 ms 1, 50 ms 0, 100 ms 0\n";
            var report=RecompSession.Parse(new StringReader(sample));
            var noisy=RecompSession.Parse(new StringReader(sample+"unrelated\n"));noisy.Length=2345;
            Check(report.SamePanel(noisy),"unrelated log growth does not repaint");
            noisy.Paused=true;Check(!report.SamePanel(noisy),"pause updates panel");
            noisy.Paused=false;noisy.Last.Low="40.0";Check(!report.SamePanel(noisy),"timing change updates panel");
            Check(report.Preset=="K"&&report.Frames=="32"&&report.Scale.Contains("1280")&&report.Generator.Contains("2×")&&report.Cost=="1.53","observed scaling");
            Check(report.Last.Final&&report.First.Slow=="3"&&report.Last.Mean=="50.0"&&report.Last.Low=="48.0","separate time windows");
            Check(RecompSession.Parse(new StringReader(sample+"[host] dlssg: frame generation paused: menu\nFATAL: test\n")).Fatal,"fatal overrides past results");
            Check(RecompSession.Preference("# upscaling_quality = quality\nupscaling_quality = native\n")=="native","saved quality");
            Console.WriteLine("PASS runtime evidence, crash detection, render dimensions, generation, timing windows and saved quality");
            Console.WriteLine("PASS RecompLauncher inventory, pending builds, settings, external eligibility, overlapping generators and rollback");
        }finally{RuntimeSet.Home=old;if(Directory.Exists(home))Directory.Delete(home,true);}
    }
}
