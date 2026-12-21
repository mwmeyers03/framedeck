using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

static class SettingsSweepTests {
    static void Check(bool ok,string why){if(!ok)throw new Exception("Settings sweep: "+why);}

    // Deliberately short reads exercise both marker alignments and the point
    // at which a reader can stop, without a real executable or a large DLL.
    sealed class Fragmented : MemoryStream {
        internal int Limit=7;
        internal Fragmented(byte[] bytes):base(bytes){}
        public override int Read(byte[] b,int i,int count){return base.Read(b,i,Math.Min(count,Limit));}
    }
    internal static void Run(){
        foreach(var encoding in new[]{Encoding.ASCII,Encoding.Unicode}){
            var marker=encoding.GetBytes("fFvIiHoOk");
            for(int offset=32768-marker.Length;offset<32770;offset++){
                var bytes=new byte[offset+marker.Length];
                marker.CopyTo(bytes,offset);
                Check(GraphicsSwitch.HookMarker(new MemoryStream(bytes)),"boundary "+offset);
                Check(!GraphicsSwitch.HookMarker(new MemoryStream(bytes,0,bytes.Length-1)),"truncated marker");
            }
            var test=new byte[131072];
            marker.CopyTo(test,13);
            var fragmented=new Fragmented(test);
            Check(GraphicsSwitch.HookMarker(fragmented)&&fragmented.Position<=35,"short reads and early stop");
            test[13+marker.Length-1]=0x41;
            Check(!GraphicsSwitch.HookMarker(new MemoryStream(test)),"near match");
        }
        using(var large=new MemoryStream()){
            large.SetLength(8388609);
            Check(!GraphicsSwitch.HookMarker(large)&&large.Position==0,"size cap before access");
        }
        Console.WriteLine("PASS bounded Rebirth marker scan, alignment, short reads, all block splits and early stop");
    }

    internal static void Control(Game game,string input,string enabled){
        var gpu=Hardware.Current;
        string previous=GameFrameSettings.ControlFile,oldRoot=game.Install.Root;
        string home=Directory.CreateDirectory(Path.Combine(game.Root,"ControlSweep")).FullName;
        string file=Path.Combine(home,"renderer.ini");
        try{
            Hardware.Current=Hardware.Classify("NVIDIA GeForce RTX 5060");
            game.Install.Root=game.Root;
            GameFrameSettings.ControlFile=file;
            AutoInstall.External(home);
            GameFrameSettings.SetAutomatic(home,true);
            var watch=new InstallWatch{Drives=new[]{Path.GetPathRoot(home)}};
            SettingsSweep prior=null;
            Func<FgSetting> read=delegate{
                var sweep=new SettingsSweep(watch,home,AutoInstall.Load(home),DateTime.UtcNow);
                var value=sweep.Observe(prior,game,home);
                prior=sweep;return value;
            };
            Check(read()==FgSetting.WaitingFile&&prior.Count==0,"CONTROL first exit");
            File.WriteAllText(file,enabled);
            Check(read()==FgSetting.Saved&&read()==FgSetting.Saved&&prior.Reused==1,"CONTROL stable");
            var stamp=File.GetLastWriteTimeUtc(file);
            string replacement=file+".next";
            File.WriteAllText(replacement,enabled.Replace("77","99"));
            File.SetLastWriteTimeUtc(replacement,stamp);
            File.Replace(replacement,file,null);
            Check(read()==FgSetting.Saved&&prior.Parsed==1,"replacement with restored length and time");
            File.WriteAllText(file,input);
            var backup=file+".FrameDeck-DLSS-240.bak";
            File.WriteAllText(backup,input);
            Check(read()==FgSetting.Preserved&&read()==FgSetting.Preserved&&prior.Reused==1,"CONTROL target backup");
            File.Delete(backup);
            Check(read()==FgSetting.Ready&&prior.Count==0,"CONTROL backup removed");
            Console.WriteLine("PASS CONTROL first-run, file replacement identity and rate-specific backups");
        }finally{
            Hardware.Current=gpu;GameFrameSettings.ControlFile=previous;game.Install.Root=oldRoot;
        }
    }
    internal static void Native(Game game,string home,string user,string defaults,string section){
        var watch=new InstallWatch{Drives=new[]{Path.GetPathRoot(home)}};
        string key=game.Install.Key;
        watch.Done.Add(key);
        var games=new List<Game>{game};
        var installs=new List<SteamInstall>{game.Install};
        var gpu=Hardware.Current;
        string original=File.ReadAllText(user),source=File.ReadAllText(defaults);
        string other=Path.Combine(Path.GetDirectoryName(user),"video.ini");
        string backup=user+".FrameDeck-DLSSFG-"+game.AppId+".bak";
        Func<bool> due=()=>watch.Changes(installs,games,home).Count!=0;
        Func<bool> parsed=()=>watch.LastSweep.Parsed==1&&watch.LastSweep.Reused==0;
        Func<bool> skipped=()=>watch.LastSweep.Count==0&&watch.LastSweep.Parsed==0&&watch.LastSweep.Reused==0;
        try{
            var previousState=game.FGState;
            bool held=game.FGEditsPaused;
            try{
                foreach(bool pause in new[]{true,false}){
                    var initialPass=new InstallWatch{Drives=watch.Drives};
                    initialPass.Done.Add(key);
                    game.FGState=FgSetting.Ready;game.FGEditsPaused=pause;
                    Check(initialPass.Changes(installs,games,home).Count==0&&initialPass.AwaitingConfirmation==!pause,
                        "only an unheld ready setting requests an early second check");
                    Check(File.ReadAllText(user)==original,"earlier confirmation never writes a preference");
                }
            }finally{game.FGState=previousState;game.FGEditsPaused=held;}
            Check(!due()&&skipped()&&!due()&&parsed(),"initial parse after two checks");
            for(int i=0;i<8;i++)Check(!due()&&watch.LastSweep.Parsed==0&&watch.LastSweep.Reused==1,"unchanged");
            Check(watch.Notice(key)==WatchNotice.SettingsChanged,"repeat notice retained");
            // Archives from old restores, other game IDs and unrelated names
            // are never opened, even when there are more than 128 of them.
            var archives=Enumerable.Range(0,129).Select(i=>backup+".inserted."+i)
                .Concat(new[]{user+".FrameDeck-DLSSFG-5.bak",user+".other.FrameDeck-DLSSFG-"+game.AppId+".bak"}).ToArray();
            foreach(string file in archives)File.WriteAllText(file,"archived");
            try{
                var tracking=new List<string>();
                GraphicsSwitch.Inventory(game,tracking);
                Check(tracking.Count==0&&!due()&&watch.LastSweep.Reused==1,"archives outside active dependencies");
            }finally{foreach(string file in archives)File.Delete(file);}
            Console.WriteLine("PASS watch ignores 129 rollback archives, unrelated files and other game IDs");
            using(var locked=File.Open(user,FileMode.Open,FileAccess.Read,FileShare.None)){
                Check(!due()&&watch.LastSweep.Count==0&&watch.Notice(key)==WatchNotice.Unreadable,"exclusive lock");
            }
            Check(!due()&&parsed()&&!due()&&watch.LastSweep.Reused==1,"recheck after unlock");
            watch.RequestReview(key);Check(!due()&&parsed(),"explicit review");
            AutoInstall.HoldGraphics(home,game,true);
            Check(!due()&&skipped(),"per-game graphics pause");
            AutoInstall.HoldGraphics(home,game,false);Check(!due()&&parsed(),"resume graphics");
            AutoInstall.Hold(home,game,true);Check(!due()&&skipped(),"manual generator choice");
            AutoInstall.Hold(home,game,false);Check(!due()&&parsed(),"resume auto");
            GameFrameSettings.SetAutomatic(home,false);Check(!due()&&skipped(),"global pause");
            GameFrameSettings.SetAutomatic(home,true);Check(!due()&&parsed(),"global resume");
            game.Info.Protected=true;Check(!due()&&skipped(),"protected");
            game.Info.Protected=false;Check(!due()&&parsed(),"protection changed");
            foreach(var unsupported in new[]{Hardware.Classify("AMD Radeon RX 7900 XT"),Hardware.Classify("Intel Arc A770"),
                Hardware.Classify("Intel UHD","NVIDIA GeForce RTX 5060"),Hardware.Classify()}){
                Hardware.Current=unsupported;Check(!due()&&skipped(),"unsupported GPU");
            }
            Hardware.Current=gpu;Check(!due()&&parsed(),"adapter restored");
            Hardware.Current=Hardware.Classify("NVIDIA GeForce RTX 4090");Check(!due()&&parsed(),"native GPU changed");
            Hardware.Current=gpu;watch.Other=true;Check(!due()&&parsed(),"store coverage changed");
            watch.Other=false;Check(!due()&&parsed(),"scope narrowed");
            Check(!watch.Changes(new List<SteamInstall>(),games,home).Any()&&skipped(),"retired");
            Check(!due()&&skipped()&&!due()&&parsed(),"return needs stable observations");
            Console.WriteLine("PASS watch reuses 8 unchanged checks, detects file locks and invalidates on consent, GPU, protection and scope changes");

            File.WriteAllText(user,section+"bEnableDLSSFG=1\n");
            var start=DateTime.UtcNow;
            var consent=AutoInstall.Load(home);
            Func<int,SettingsSweep> sweep=seconds=>new SettingsSweep(watch,home,consent,start.AddSeconds(seconds));
            var first=sweep(0);
            Check(first.Observe(null,game,home)==FgSetting.Saved,"warm");
            DateTime saved=File.GetLastWriteTimeUtc(user);
            using(var stream=File.OpenWrite(user)){stream.Position=stream.Length-2;stream.WriteByte((byte)'0');}
            File.SetLastWriteTimeUtc(user,saved);
            Check(watch.Revisit(home,game),"scan preflight always reads current contents");
            var second=sweep(119);
            Check(second.Observe(first,game,home)==FgSetting.Saved&&second.Reused==1,"metadata preserved");
            var third=sweep(120);
            Check(third.Observe(second,game,home)==FgSetting.Ready&&third.Count==0,"non-sliding expiry");
            Check(sweep(-1).Observe(first,game,home)==FgSetting.Ready,"clock moved backwards");
            Check(due()&&watch.LastSweep.Count==0&&due()&&parsed(),"actionable states are never reused");

            File.WriteAllText(other,"bEnableFSR3FrameGeneration=True");
            Check(!due()&&parsed()&&!due()&&watch.LastSweep.Reused==1,"new conflicting file");
            File.Delete(other);Check(due(),"conflict cleared");
            File.WriteAllText(backup,"previous");
            Check(!due()&&parsed()&&!due()&&watch.LastSweep.Reused==1,"backup prevents repeated edits");
            File.Delete(backup);Check(due(),"backup gone");
            foreach(string suffix in new[]{".inserted",".created",".pending",".receipt"}){
                File.WriteAllText(backup+suffix,"held");
                Check(!due()&&parsed()&&!due()&&watch.LastSweep.Reused==1,"live backup "+suffix);
                File.Delete(backup+suffix);Check(due(),"live backup removed "+suffix);
            }
            File.WriteAllText(user,section+"Music=5\n");
            File.WriteAllText(defaults,section+"Unknown=False\n");
            Check(!due()&&parsed()&&!due()&&watch.LastSweep.Reused==1,"no recognized default");
            File.WriteAllText(defaults,source);Check(due(),"newly supported default");
            File.Delete(user);Check(!due()&&watch.LastSweep.Count==0,"missing settings");
            File.WriteAllText(user,section+"Music=5\n");Check(due(),"first-run settings creation");
            Console.WriteLine("PASS watch rechecks before edits, expires identical metadata and discovers conflicts, backups, defaults and late files");
        }finally{
            Hardware.Current=gpu;game.Info.Protected=false;
            File.WriteAllText(user,original);File.WriteAllText(defaults,source);
        }
    }
}
