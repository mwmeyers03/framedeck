using System;
using System.IO;
using System.Linq;
using System.Threading;

static class RebirthTests {
    static void Check(bool result,string why){if(!result)throw new Exception("Rebirth: "+why);}
    internal static void Run(Game g,string home){
        string file=g.At("xinput1_3.dll");
        var bytes=File.ReadAllBytes(file);
        using(File.Open(file,FileMode.Open,FileAccess.Read,FileShare.None))
            Check(GraphicsSwitch.RebirthLayoutIssue(g).Contains("read"),"locked loader");
        File.WriteAllText(file,"FFVIIHook");
        Check(GraphicsSwitch.RebirthLayoutIssue(g).Contains("64-bit"),"marker in non-PE file");
        File.WriteAllBytes(file,bytes);
        string plugin=g.Plugin;
        g.Plugin=g.Dir;
        Check(GraphicsSwitch.RebirthLayoutIssue(g).Contains("Streamline"),"plugin layout");
        g.Plugin=plugin;
        string exe=g.Exe;
        g.Exe=Path.Combine(g.Dir,"Other.exe");
        Check(GraphicsSwitch.RebirthLayoutIssue(g).Contains("executable"),"renderer");
        g.Exe=exe;
        g.Install.Build="123456";
        Check(GraphicsSwitch.RebirthLayoutIssue(g).Contains("123456"),"numeric build");
        g.Install.Build=home;
        Check(!GraphicsSwitch.RebirthLayoutIssue(g).Contains(home),"no path in message");
        g.Install.Build="23447986";
        var dir=Directory.CreateDirectory(Path.Combine(home,@"Fixture\Saved\Config\WindowsNoEditor")).FullName;
        var user=Path.Combine(dir,"GameUserSettings.ini");
        var engine=Path.Combine(dir,"Engine.ini");
        var both=new[]{user,engine};
        Check(GraphicsSwitch.RebirthLocation(both,user)==""&&GraphicsSwitch.RebirthLocation(new[]{user},user)=="","single matching folder");
        Check(GraphicsSwitch.RebirthLocation(new[]{engine},user).Contains("Play once"),"first exit");
        Check(GraphicsSwitch.RebirthLocation(new[]{user,user},user).Contains("Multiple"),"ambiguous user");
        Check(GraphicsSwitch.RebirthLocation(new[]{user,Path.Combine(home,"Engine.ini")},user).Contains("single"),"unrelated engine file");
        string other=Path.Combine(home,"Video.ini"),wrong=Path.Combine(home,"GameUserSettings.ini");
        string before=PostPlay.RelatedStamp(g,other,user);
        string absent=PostPlay.RelatedStamp(g,null,user);
        string stray=PostPlay.RelatedStamp(g,wrong,user);
        File.WriteAllText(user,"[/Script/Fixture.GameUserSettings]\nMusic=5\n");
        Check(before!=PostPlay.RelatedStamp(g,other,user)&&absent!=PostPlay.RelatedStamp(g,null,user)&&
            stray!=PostPlay.RelatedStamp(g,wrong,user),"detect expected user file alongside unrelated or misplaced settings");
        Check(GraphicsSwitch.RelatedFiles(g,other,user).Contains(engine),"watch expected Engine.ini before discovery");
        var local=GraphicsSwitch.Find(g,new[]{user});
        Check(local.ReaderIssue.Contains("WindowsNoEditor")&&!local.Insert&&!File.Exists(engine),"wrong root never edits");
        Console.WriteLine("PASS Rebirth build, executable, plugin, first use, ambiguous roots, locked and unrecognized hook diagnostics");

        string full=PostPlay.RelatedStamp(g,user);
        Check(GraphicsSwitch.RelatedFiles(g,user).Contains(file),"reader tracked");
        using(File.Open(file,FileMode.Open,FileAccess.Read,FileShare.None))
            Check(full!=PostPlay.RelatedStamp(g,user),"access change");
        File.Delete(file);
        var missing=PostPlay.RelatedStamp(g,user);
        Check(missing!=full,"removed hook");
        File.WriteAllBytes(file,bytes);
        Check(missing!=PostPlay.RelatedStamp(g,user),"late hook");
        const string key="r.Streamline.DLSSG.Enable";
        var plan=GraphicsSwitch.Plan(engine,"",key,"1","ConsoleVariables","fixture",true);
        Check(GraphicsSwitch.Write(plan,g.AppId,false,delegate{}),"synthetic owned override");
        g.HasEncore=true;
        var saved=GraphicsSwitch.Find(both);
        Check(GraphicsSwitch.RequestKey(g,saved)!=null,"receipt can identify original request");
        string archive=engine+".FrameDeck-DLSSFG-"+g.AppId+".bak";
        File.Move(archive+".receipt",archive+".pending");
        var interrupted=new GameFrameSettings.Preference();
        var status=GameFrameSettings.DescribeSwitch(g,saved,interrupted);
        Check(interrupted.Undo&&interrupted.Binding==null&&interrupted.State==FgSetting.Preserved&&
            status.Contains("interrupted"),"unfinished request has no session linkage");
        File.Move(archive+".pending",archive+".receipt");
        var held=GraphicsSwitch.Find(g,both);
        var snapshot=new GameFrameSettings.Preference();
        snapshot.Text=GameFrameSettings.DescribeSwitch(g,held,snapshot);
        Check(snapshot.State==FgSetting.Unsupported&&snapshot.Binding==null&&snapshot.Undo&&!snapshot.Request&&
            snapshot.Text.Contains("activation unverified")&&held.GeneratorRisk,"broken reader never linked to timings");
        File.AppendAllText(user,"bUseFSR3FrameGeneration=True\n");
        Check(GraphicsSwitch.Find(g,both).Conflict&&GraphicsSwitch.Find(g,both).Problem.Contains("Another"),"generator conflict takes priority");
        File.WriteAllText(user,"[/Script/Fixture.GameUserSettings]\n");
        Check(GraphicsSwitch.Write(held,g.AppId,true,delegate{})&&!File.Exists(engine),"rollback after reader issue");
        File.WriteAllText(engine,"[ConsoleVariables]\n"+key+"=0\n");
        var off=GraphicsSwitch.Find(g,both);
        Check(!GraphicsSwitch.Pending(off,g.AppId)&&!GraphicsSwitch.Write(off,g.AppId,false,delegate{}),"disabled override stays off");
        File.AppendAllText(engine,"[consolevariables]\nOther=1\n");
        Check(GraphicsSwitch.Find(g,both).Problem.Contains("multiple ConsoleVariables")&&
            GraphicsSwitch.Find(g,both).GeneratorRisk,"ambiguous console section");
        g.HasEncore=false;
        Console.WriteLine("PASS Rebirth late hook, blocked override, timing separation, conflict, LSFG risk and retained undo");
    }

    internal static void Follow(Game g,string user){
        string dir=Path.GetDirectoryName(user);
        string engine=Path.Combine(dir,"Engine.ini");
        string backup=engine+".FrameDeck-DLSSFG-"+g.AppId+".bak";
        string defaults=Path.Combine(g.Root,@"Config\DefaultEngine.ini");
        var setting=new GameFrameSettings.Preference{File=user};
        Func<string> stamp=()=>PostPlay.Fingerprint(g,setting,false,null);
        string initial=stamp();
        using(File.Open(user,FileMode.Open,FileAccess.Read,FileShare.None))
            Check(stamp()!=initial,"unavailable primary file");
        Check(stamp()==initial,"primary file recovered");
        var copy=user+".replacement";
        File.Copy(user,copy);
        File.SetCreationTimeUtc(copy,File.GetCreationTimeUtc(user));
        File.SetLastWriteTimeUtc(copy,File.GetLastWriteTimeUtc(user));
        File.Replace(copy,user,null);
        Check(stamp()!=initial,"primary replacement with matching timestamps and length");
        initial=stamp();
        Console.WriteLine("PASS post-play detects primary file replacement, exclusive lock and unlock");
        foreach(string path in new[]{engine,defaults,backup,backup+".inserted",backup+".created",backup+".receipt",backup+".pending"}){
            File.WriteAllText(path,"fixture");
            Check(stamp()!=initial,"changed "+Path.GetExtension(path));
            File.Delete(path);
            Check(stamp()==initial,"removed dependency");
        }
        File.WriteAllText(backup+".receipt.archive","fixture");
        Check(stamp()==initial,"archives ignored");
        File.Delete(backup+".receipt.archive");
        Check(GraphicsSwitch.RelatedFiles(g,engine).Contains(user)&&GraphicsSwitch.RelatedFiles(g,user).Count()<=15,"bounded bidirectional dependencies");
        var gate=new PostPlayGate();
        var prior=GameFrameSettings.Capture(g);
        bool running;
        Func<bool,bool,PostPlay> tick=(force,playing)=>PostPlay.Poll(g,gate,prior,null,false,false,force,()=>playing,CancellationToken.None,out running);
        Check(tick(true,false)!=null&&tick(false,false)==null,"idle");
        File.WriteAllText(engine,"[ConsoleVariables]\nbUseFSR3FrameGeneration=True\n");
        Check(tick(false,true)==null&&tick(false,false)==null&&tick(false,false).Setting.State==FgSetting.Conflict,"late competing engine file");
        File.Delete(engine);
        Check(tick(false,false)==null&&tick(false,false).Setting.State==FgSetting.Saved,"recovered without another launch");
        var snapshot=new GameFrameSettings.Preference{ReaderIssue="Fixture issue",State=FgSetting.Unsupported,Undo=true};
        var guide=new WatchGuide.Snapshot{Full=true,Watching=true,Included=true,Automatic=true};
        var old=g.Preference;
        var state=g.FGState;
        g.Preference=snapshot;g.FGState=snapshot.State;
        var card=guide.Describe(g,Hardware.Current,null,DateTime.UtcNow);
        Check(card.Detail.Contains("Fixture issue")&&card.Detail.Contains("Undo DLSS FG"),"watch explains held request");
        g.Preference=old;g.FGState=state;
        Console.WriteLine("PASS visible settings follow late Engine.ini, defaults and active receipts with debounced conflict recovery");
    }
}
