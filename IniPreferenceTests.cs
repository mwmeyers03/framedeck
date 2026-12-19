using System;
using System.IO;
using System.Linq;

// Workspace-only graphics files. Never start either a game or the helper.
static class IniPreferenceTests {
    static void Check(bool ok,string why){if(!ok)throw new Exception("INI defaults: "+why);}
    static void Reject(Action action,string why){
        try{action();}catch(IOException){return;}
        throw new Exception("Expected INI refusal: "+why);
    }
    internal static void Run(string home){
        const string id="981055";
        string root=Directory.CreateDirectory(Path.Combine(home,"CfgGame")).FullName;
        var game=new Game{Root=root,Dir=Path.Combine(root,@"Future\Binaries\Win64"),AppId=id};
        string user=Path.Combine(Directory.CreateDirectory(Path.Combine(home,"CfgPlayer")).FullName,"Video.cfg");
        string source=Path.Combine(Directory.CreateDirectory(Path.Combine(root,"Config")).FullName,"DefaultVideo.cfg");
        string second=Path.Combine(Directory.CreateDirectory(Path.Combine(root,@"Future\Config")).FullName,"DefaultVideo.cfg");
        const string original="[display]\nVSync=False\nTextureQuality=High\n";
        const string off="[Display]\nVSync=True\nTextureQuality=Low\nDLSSFGEnabled=Off\n";
        string on=off.Replace("=Off","=On");
        Func<GraphicsSwitch.MatchFile> read=()=>GraphicsSwitch.Find(game,new[]{user});
        File.WriteAllText(user,original);
        Check(!read().GeneratorRisk&&!read().Insert,"plain settings with no default");
        Check(GraphicsSwitch.Declarations(game,new[]{user}).Contains(second),"watch project display default");
        foreach(string unsafeDefault in new[]{on,off+"DLSSFGEnabled=Off\n",off+"[Display]\n",
            off.Replace("Off","Auto"),off+"EnableSmoothMotion=true\n",off+"Mode=LSFG\n",off+"FSR3FG=On\n",
            off+"Mode=DLSS Frame Generation\n",off+"Mode=FSR3 Frame Generation\n",off+"FGEnabled=True\n"}){
            File.WriteAllText(source,unsafeDefault);
            Check(read().GeneratorRisk&&!read().Insert,"active or uncertain CFG declaration");
        }
        File.WriteAllText(user,original+"DLSS=Off\n");
        File.WriteAllText(source,on);
        Check(read().GeneratorRisk,"upscaler choice cannot hide default-on");
        File.WriteAllText(user,original+"DLSSFGEnabled=Off\n");
        Check(!read().GeneratorRisk,"explicit off overrides matching default");
        string alternate=Path.Combine(Directory.CreateDirectory(Path.Combine(home,"OtherPlayer")).FullName,"Video.cfg");
        File.WriteAllText(alternate,original);
        Check(GraphicsSwitch.Find(game,new[]{user,alternate}).GeneratorRisk,"off applies to only one of two matching profiles");
        File.AppendAllText(user,"[Display]\nVSync=True\n");
        Check(read().GeneratorRisk,"duplicate sections cannot settle the active override");
        File.WriteAllText(user,original+"DLSSFGEnabled=Off\n");
        foreach(var different in new[]{on.Replace("DLSSFGEnabled","UseDLSSFG"),on.Replace("[Display]","[Video]"),
            on.Replace("=On","=True"),off+"FSR3FG=On\n",off+"Mode=DLSS Frame Generation\n"}){
            File.WriteAllText(source,different);
            Check(read().GeneratorRisk&&!GraphicsSwitch.Pending(read(),id),"explicit off only overrides the same control");
        }
        File.WriteAllText(source,off+"r.Streamline.DLSSG.TargetFPS=240\nUpscaler=FSR3\nLSFGEnabled=False\n");
        Check(!read().GeneratorRisk,"timing fields, disabled providers and upscaling are not generation");
        Check(GraphicsSwitch.Write(read(),id,false,delegate{}),"explicit preference fixture");
        File.WriteAllText(source,off+"FSR3FG=On\n");
        Reject(()=>GraphicsSwitch.RequireDeclaredOff(game,read()),"competing mode before explicit restore");
        Check(GraphicsSwitch.Write(read(),id,true,delegate{}),"explicit manual undo despite changed default");
        Console.WriteLine("PASS explicit off matches only its own provider, section and type while preserving direct undo");
        File.WriteAllText(user,original);
        File.WriteAllText(source,off);File.WriteAllText(second,off);
        Check(read().GeneratorRisk,"multiple project defaults");
        File.Delete(source);
        var plan=read();
        Check(plan.Insert&&plan.Section=="display"&&plan.Declaration!=null,"project-only declaration");
        Reject(()=>GraphicsSwitch.Write(plan,id,false,delegate{
            File.WriteAllText(second,off.Replace("Low","Medium"));
            GameFrameSettings.RequireSame(plan,read());
        }),"changed declaration during insertion");
        File.WriteAllText(second,off);
        using(var locked=new FileStream(user,FileMode.Open,FileAccess.Read,FileShare.Read))
            Reject(()=>GraphicsSwitch.Write(read(),id,false,delegate{}),"interrupted before commit");
        File.WriteAllText(second,off+"; changed\n");
        Check(!GraphicsSwitch.Pending(read(),id),"changed intent cannot retry");
        File.WriteAllText(second,off);
        Check(GraphicsSwitch.Pending(read(),id)&&GraphicsSwitch.Write(read(),id,false,delegate{}),"retry matching default");
        File.AppendAllText(user,"Gamma=2\n");
        var active=read();
        string before=File.ReadAllText(user);
        var restore=GraphicsSwitch.RequireDeclaredOff(game,active);
        Check(restore!=null&&restore.Text==original+"Gamma=2\n","simulate actual removal");
        foreach(string changed in new[]{on,off.Replace("DLSSFGEnabled","DLSSFG"),off.Replace("Off","False"),
            off.Replace("[Display]","[Video]"),off.Replace("VSync","Unrelated"),off+"LSFG=On\n"}){
            File.WriteAllText(second,changed);
            Reject(()=>GraphicsSwitch.RequireDeclaredOff(game,read()),"unsafe CFG fallback");
        }
        File.Delete(second);
        Reject(()=>GraphicsSwitch.RequireDeclaredOff(game,read()),"lost CFG default");
        Check(File.ReadAllText(user)==before&&GraphicsSwitch.CanRestore(read(),id)&&
            GraphicsSwitch.Write(read(),id,true,delegate{})&&File.ReadAllText(user)==original+"Gamma=2\n","standalone undo after source loss");
        Console.WriteLine("PASS CFG project defaults, active and ambiguous declarations, source-bound retry, fallback and independent undo");
    }
    internal static void Native(Game g,string home,string user,string defaults,string section){
        string prior=File.ReadAllText(user),off=File.ReadAllText(defaults);
        string on=off.Replace("=False","=True");
        string engine=Path.Combine(Path.GetDirectoryName(user),"Engine.ini");
        string factory=Path.Combine(g.Root,@"Config\DefaultEngine.ini");
        string marker=user+".FrameDeck-DLSSFG-"+g.AppId+".bak";
        const string cvar="[ConsoleVariables]\nr.Streamline.DLSSG.Enable=0\n";
        string original=section+"Music=12\n";
        Func<GraphicsSwitch.MatchFile> read=()=>GraphicsSwitch.Find(g);
        try{
            File.WriteAllText(user,original);
            File.WriteAllText(defaults,on);
            Check(read().GeneratorRisk&&GameFrameSettings.Observe(g,home)==FgSetting.Conflict,"default-on is a watch conflict");
            Reject(()=>GameFrameSettings.RequireExternalClear(g),"default-on external scaling");
            Reject(()=>GameFrameSettings.PreviewFallback(g),"before helper pause");
            File.WriteAllText(defaults,off);
            GameFrameSettings.RequireExternalClear(g);
            File.WriteAllText(user,original+"bEnableDLSSFG=False\n");
            File.WriteAllText(defaults,section);
            File.WriteAllText(factory,cvar.Replace("=0","=1"));
            Reject(()=>GameFrameSettings.RequireExternalClear(g),"explicit user OFF cannot hide active engine default");
            string alternate=Path.Combine(Directory.CreateDirectory(Path.Combine(home,@"Alt\Saved\Config\Windows")).FullName,"Engine.ini");
            File.WriteAllText(alternate,cvar);
            File.WriteAllText(user,original);
            Check(GraphicsSwitch.Find(g,new[]{user,alternate}).GeneratorRisk,"different Unreal profiles cannot override one another");
            File.WriteAllText(engine,cvar);
            Check(!read().GeneratorRisk,"sibling Engine.ini explicitly overrides the engine default");
            File.Delete(engine);
            File.Delete(factory);
            File.WriteAllText(defaults,off);
            var fresh=read();
            Check(fresh.Insert&&GraphicsSwitch.Write(fresh,g.AppId,false,delegate{}),"owned UE insertion");
            File.AppendAllText(user,"Volume=5\n");
            string active=File.ReadAllText(user);
            var preview=GameFrameSettings.PreviewFallback(g);
            File.WriteAllText(defaults,off+"; changed while helper paused\n");
            Reject(()=>GameFrameSettings.Restore(g,true,preview),"default changed before rollback");
            File.WriteAllText(factory,cvar);
            Reject(()=>GameFrameSettings.PreviewFallback(g),"ambiguous sibling declaration");
            File.Delete(factory);
            File.WriteAllText(defaults,on);
            Reject(()=>GameFrameSettings.Restore(g,true),"default changed to on");
            File.Delete(defaults);
            Reject(()=>GameFrameSettings.Restore(g,true),"missing default");
            Check(File.ReadAllText(user)==active&&File.Exists(marker+".receipt"),"refusal preserves active setting and backup");
            File.WriteAllText(defaults,off);
            Check(GameFrameSettings.Restore(g,true,preview).Contains("restored")&&File.ReadAllText(user)==original+"Volume=5\n",
                "stable switch retains later edits");
            GameFrameSettings.VerifyFallback(g,preview);
            File.Delete(defaults);
            Reject(()=>GameFrameSettings.VerifyFallback(g,preview),"source disappearance after rollback");
            File.WriteAllText(defaults,on);
            Reject(()=>GameFrameSettings.VerifyFallback(g,preview),"late default-on after rollback");
            File.WriteAllText(defaults,off);
            g.Info.Protected=true;
            Reject(()=>GameFrameSettings.VerifyFallback(g,preview),"no verification after eligibility loss");
            g.Info.Protected=false;
            var legacy=GraphicsSwitch.FromDefaults(user,File.ReadAllText(user),off);
            Check(GraphicsSwitch.Write(legacy,g.AppId,false,delegate{})&&File.ReadAllText(marker+".receipt").Length==64&&
                GraphicsSwitch.CanRestore(read(),g.AppId),"legacy receipt");
            File.WriteAllText(defaults,on);
            Reject(()=>GameFrameSettings.Restore(g,true),"legacy receipt requires current default for LSFG");
            Check(GameFrameSettings.Restore(g,false).Contains("restored"),"legacy standalone restore");
            Console.WriteLine("PASS INI LSFG preflight, stable selective rollback, post-rollback drift, eligibility loss and legacy receipts");

            File.Delete(defaults);
            File.WriteAllText(factory,cvar);
            foreach(bool create in new[]{true,false}){
                string old="[consolevariables]\nOther=4\n";
                if(!create)File.WriteAllText(engine,old);
                var plan=read();
                Check(plan.Create==create&&plan.Path==engine&&GraphicsSwitch.Write(plan,g.AppId,false,delegate{}),"Engine.ini insertion");
                var expected=GameFrameSettings.PreviewFallback(g);
                Check(expected.Create==create&&expected.Path==engine,"Engine.ini rollback preview");
                File.WriteAllText(factory,cvar.Replace("=0","=1"));
                Reject(()=>GameFrameSettings.Restore(g,true),"new Engine.ini default on");
                File.WriteAllText(factory,cvar);
                File.WriteAllText(user,"[Unrelated]\nVolume=5\n");
                Reject(()=>GameFrameSettings.PreviewFallback(g),"missing sibling layout");
                File.WriteAllText(user,original);
                Check(GameFrameSettings.Restore(g,true,expected).Contains("restored"),"verified Engine.ini removal");
                Check(create?!File.Exists(engine):File.ReadAllText(engine)==old,"recover exact engine file");
            }
            Console.WriteLine("PASS created and existing Engine.ini, sibling validation, Streamline defaults and case-preserving restore");
        }finally{
            g.Info.Protected=false;File.WriteAllText(user,prior);File.WriteAllText(defaults,off);
            if(File.Exists(factory))File.Delete(factory);
            if(File.Exists(engine))File.Delete(engine);
        }
    }
}
