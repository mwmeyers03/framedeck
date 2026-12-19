using System;
using System.IO;
using System.Linq;
using System.Text;

// Inject only synthetic player paths. Use the normal receipt, selective
// undo and plan comparison routines without launching any software.
static class StructuredFallbackTests {
    const string Id="986056";
    static void Check(bool ok,string why){if(!ok)throw new Exception("Structured fallback: "+why);}
    static void Reject(Action action,string why){
        try{action();}catch(IOException){return;}
        throw new Exception("Expected refusal: "+why);
    }
    static string PathIn(string root,string directory,string name){
        return Path.Combine(Directory.CreateDirectory(Path.Combine(root,directory)).FullName,name);
    }
    static void Cases(string home,bool xml){
        string ext=xml?"xml":"json",file="Video."+ext;
        string root=Directory.CreateDirectory(Path.Combine(home,"Factory-"+ext)).FullName;
        var game=new Game{Root=root,AppId=Id,Dir=Path.Combine(root,@"Demo\Binaries\Win64")};
        string user=PathIn(home,"Player",file),other=PathIn(home,"Second",file);
        string source=PathIn(root,"Config","Default"+file),second=PathIn(root,@"Demo\Config","Default"+file);
        string original=xml?"<Video><UseDLSS>true</UseDLSS><VSync>false</VSync><TextureQuality>High</TextureQuality></Video>":
            "{\"UseDLSS\":true,\"VSync\":false,\"TextureQuality\":\"High\"}";
        string flag=xml?"<DLSSFG value=\"false\" />":"\"DLSSFG\":false,";
        string off=original.Insert(xml?7:1,flag),on=off.Replace(flag,flag.Replace("false","true"));
        string disabled=original.Replace("true","false");
        string changed=off.Replace("High","Low");
        Func<GraphicsSwitch.MatchFile> read=()=>GraphicsSwitch.Find(game,new[]{user});
        Func<GraphicsSwitch.MatchFile> many=()=>GraphicsSwitch.Find(game,new[]{other,user});
        Func<GraphicsSwitch.MatchFile> preview=()=>GraphicsSwitch.RequireDeclaredOff(game,read());
        File.WriteAllText(user,original);File.WriteAllText(other,original);
        Check(!read().GeneratorRisk&&!many().GeneratorRisk,"absence alone does not block ordinary external games");
        foreach(string inactive in xml?new[]{
            "<Video><Upscaler>FSR3</Upscaler></Video>","<Video><UpscalingMethod value=\"XeSS\" /></Video>",
            "<Video><Upscaler>AMD FSR 3.1</Upscaler></Video>","<Video><UpscalingMethod value=\"Intel XeSS 2\" /></Video>",
            "<Video><LSFG>false</LSFG><SmoothMotion enabled=\"false\" /></Video>"
        }:new[]{"{\"Upscaler\":\"FSR3\"}","{\"UpscalingMethod\":\"XeSS\"}","{\"Upscaler\":\"AMD FSR 3.1\"}","{\"LSFG\":false,\"SmoothMotion\":false}"}){
            File.WriteAllText(user,off);File.WriteAllText(source,inactive);
            Check(!read().GeneratorRisk&&!many().GeneratorRisk,"inactive provider does not conflict with explicit off");
            File.WriteAllText(user,original);
            Check(!read().Insert&&!read().GeneratorRisk&&!many().GeneratorRisk,"inactive default is not insertion evidence");
            File.Delete(source);File.WriteAllText(user,inactive);
            Check(!read().GeneratorRisk&&!many().GeneratorRisk,"inactive player provider");
        }
        File.WriteAllText(user,original);
        foreach(var unsafeMode in xml?new[]{
            "<Video><Upscaler>FSR3FG</Upscaler></Video>","<Video><LSFG>true</LSFG></Video>",
            "<Video><SmoothMotion enabled=\"false\" />"
        }:new[]{"{\"Upscaler\":\"FSR3 Frame Generation\"}","{\"LSFG\":true}","{\"SmoothMotion\":false"}){
            File.WriteAllText(source,unsafeMode);
            Check(read().GeneratorRisk&&many().GeneratorRisk,"active or malformed competing defaults");
        }
        File.WriteAllText(source,on);
        Check(read().GeneratorRisk&&many().GeneratorRisk,"active default without override");
        Check(GraphicsSwitch.Declarations(game,new[]{user,other}).Count()==2,"watch each project source once");
        File.WriteAllText(user,disabled);
        Check(read().GeneratorRisk,"disabled upscaler cannot hide active default");
        File.WriteAllText(user,off);
        Check(!read().GeneratorRisk&&read().Key=="DLSSFG"&&many().GeneratorRisk,"only one matching player can override");
        File.WriteAllText(source,on.Replace("DLSSFG","EnableDLSSFrameGeneration"));
        Check(read().GeneratorRisk,"off overrides only the same control");
        File.WriteAllText(source,xml?on.Replace("value=","enabled="):on.Replace("VSync","Fullscreen"));
        Check(read().GeneratorRisk,"mismatched default layout");
        File.WriteAllText(source,on);
        File.WriteAllText(second,on);
        Check(read().GeneratorRisk,"ambiguous project sources");
        File.Delete(second);
        Check(GraphicsSwitch.Write(read(),Id,false,delegate{}),"existing token fixture");
        Check(preview()==null,"explicit off will be restored");
        File.WriteAllText(source,on.Replace("DLSSFG","EnableDLSSFrameGeneration"));
        Reject(()=>preview(),"different provider under an explicit token");
        Check(GraphicsSwitch.Write(read(),Id,true,delegate{})&&File.ReadAllText(user)==off,"direct explicit undo survives changed defaults");
        Console.WriteLine("PASS "+ext+" explicit off, competing defaults, duplicate player profiles and disabled upscaling");

        File.WriteAllText(user,original,new UTF8Encoding(true));File.WriteAllText(source,off);
        Check(read().Insert&&GraphicsSwitch.Write(read(),Id,false,delegate{}),"missing preference fixture");
        string active=File.ReadAllText(user).Replace("High","Ultra");
        File.WriteAllText(user,active,new UTF8Encoding(true));
        var plan=preview();
        Check(plan!=null&&plan.Insert&&plan.Declaration!=null&&plan.Text==original.Replace("High","Ultra"),
            "simulate removal with later value edit retained");
        Reject(()=>GraphicsSwitch.RequireDeclaredOff(game,many()),"ambiguous backup target");
        File.WriteAllText(source,changed);
        Reject(()=>GameFrameSettings.RequireSame(plan,preview()),"factory change during helper pause");
        File.WriteAllText(source,off);
        File.WriteAllText(user,active.Replace("Ultra","Low"));
        Reject(()=>GameFrameSettings.RequireSame(plan,preview()),"different player content during helper pause");
        File.WriteAllText(user,active,new UTF8Encoding(true));
        if(xml){
            File.WriteAllText(source,off.Replace("value=","enabled="));
            Reject(()=>preview(),"XML attribute changed");
            File.WriteAllText(source,off.Replace(flag,"").Replace("</Video>",flag+"</Video>"));
            Reject(()=>preview(),"XML slot changed");
            File.WriteAllText(source,off);
        }
        Reject(()=>GraphicsSwitch.Write(read(),Id,true,delegate{
            File.WriteAllText(source,on);
            GameFrameSettings.RequireSame(plan,preview());
        }),"factory switched on immediately before rollback");
        Check(File.ReadAllText(user)==active&&GraphicsSwitch.CanRestore(read(),Id),"late refusal retained backup and player file");
        File.WriteAllText(source,off);
        Check(GraphicsSwitch.Write(read(),Id,true,()=>GameFrameSettings.RequireSame(plan,preview())),"stable rollback");
        Check(File.ReadAllText(user)==plan.Text&&File.ReadAllBytes(user).Take(3).SequenceEqual(Encoding.UTF8.GetPreamble()),
            "preserve actual contents and encoding");
        GameFrameSettings.RequireSame(plan,read());
        File.Delete(source);
        Check(!read().GeneratorRisk,"new external-only check can still work without a default");
        Reject(()=>GameFrameSettings.RequireSame(plan,read()),"missing source invalidates in-progress switch");
        File.WriteAllText(source,changed);
        Reject(()=>GameFrameSettings.RequireSame(plan,read()),"off source edited before final save");
        File.Delete(source);File.WriteAllText(second,off);
        Reject(()=>GameFrameSettings.RequireSame(plan,read()),"identical source relocated to project root");
        File.Delete(second);File.WriteAllText(source,off);
        Reject(()=>GameFrameSettings.RequireSame(plan,many()),"extra player file after rollback");
        GameFrameSettings.RequireSame(plan,read());
        Console.WriteLine("PASS "+ext+" selective rollback plan, paused helper, source edits, missing or moved defaults and final recheck");
    }
    internal static void Run(string home){
        Cases(home,false);Cases(home,true);
        string root=Directory.CreateDirectory(Path.Combine(home,"MixedDefaults")).FullName;
        var game=new Game{Root=root,AppId=Id};
        string json=PathIn(home,"MixedPlayer","Graphics.json");
        string xml=PathIn(home,"MixedPlayer","Video.xml");
        string cfg=PathIn(home,"MixedPlayer","Renderer.cfg");
        File.WriteAllText(xml,"<Video><VSync>true</VSync></Video>");
        File.WriteAllText(cfg,"[Display]\nDLSSFGEnabled=Off\n");
        File.WriteAllText(json,"{\"UseDLSS\":true}");
        string source=PathIn(root,"Config","DefaultGraphics.json");
        File.WriteAllText(source,"{\"DLSSFG\":true}");
        Check(GraphicsSwitch.Find(game,new[]{xml,json,cfg}).GeneratorRisk,"different format cannot mask active default");
        Check(GraphicsSwitch.Declarations(game,new[]{xml,json,cfg}).Contains(source),"multi-format watch dependency");
        File.Delete(source);
        foreach(string field in new[]{"\"Mode\":\"LSFG\"","\"Mode\":\"DLSS Frame Generation\"","\"SmoothMotion\":true",
            "\"Mode\":\"LSFG Adaptive\"","\"Mode\":\"DLSS-G 4x\"","\"Mode\":\"NVIDIA Smooth Motion\"",
            "\"EnableFG\":1","\"LSFG\":{\"Active\":true}","\"AFMF\":true","\"Interpolation\":\"FSR3 Frame Generation\""}){
            File.WriteAllText(json,"{\"UseDLSS\":false,"+field+"}");
            Check(GraphicsSwitch.Find(game,new[]{json}).GeneratorRisk,"JSON mode "+field);
        }
        File.WriteAllText(json,"{\"SmoothMotion\":false,\"LSFG\":false,\"Upscaler\":\"FSR3\"}");
        Check(!GraphicsSwitch.Find(game,new[]{json}).GeneratorRisk,"disabled providers and standalone upscaler");
        Console.WriteLine("PASS mixed default dependencies, explicit JSON generator keys, nested modes and inactive providers");
    }
}
