using System;
using System.IO;
using System.Linq;
using System.Text;

static class JsonPreferenceTests {
    const string Saved="{\r\n  \"UseDLSS\": true,\r\n  \"VSync\": false,\r\n  \"TextureQuality\": \"High\"\r\n}\r\n";
    const string Defaults="{\"UseDLSS\":true,\"TextureQuality\":\"Low\",\"VSync\":true,\"DLSS_FG_Enabled\":false}";
    const string Id="900100";
    static void Check(bool ok,string why){if(!ok)throw new Exception("JSON preference: "+why);}
    static void Reject(Action edit,string why){
        try{edit();}catch(IOException){return;}
        throw new Exception("Expected JSON edit refusal: "+why);
    }
    static void Refuse(Func<GraphicsSwitch.MatchFile> find,string why){
        try{Check(!GraphicsSwitch.Pending(find(),Id),why);}catch(IOException){}
    }
    internal static void Run(string home){
        string root=Directory.CreateDirectory(Path.Combine(home,"JsonGame")).FullName;
        string config=Directory.CreateDirectory(Path.Combine(root,"Config")).FullName;
        string dir=Directory.CreateDirectory(Path.Combine(home,"JsonUser")).FullName;
        string user=Path.Combine(dir,"GraphicsSettings.json");
        string source=Path.Combine(config,"DefaultGraphicsSettings.json");
        var game=new Game{Root=root,AppId=Id};
        var files=new[]{user};
        Func<GraphicsSwitch.MatchFile> find=()=>GraphicsSwitch.Find(game,files);
        string backup=user+".FrameDeck-DLSSFG-"+Id+".bak";
        var bom=new UTF8Encoding(true);
        File.WriteAllText(user,Saved,bom);
        Refuse(find,"no declaration");
        foreach(var bad in new[]{
            Defaults.Replace("DLSS_FG_Enabled","FrameGeneration"),
            Defaults.Replace("false","0"),Defaults.Replace("false","\"false\""),
            Defaults.Replace("true","false"),Defaults.Replace("VSync","vSync"),
            Defaults.Replace("TextureQuality","Music"),Defaults.Replace("\"Low\"","2"),
            Defaults.Replace("false","false,\"DLSSFGEnabled\":false"),
            Defaults.Replace("false","false,\"FSR3FG\":false"),
            Defaults.Replace("false","false,\"DefaultProfile\":\"Ultra\""),
            Defaults.Replace("false","false,\"VSync\":true"),
            Defaults.Replace("false","false,"),Defaults.Replace("true","[true]"),
            Defaults.Replace("false","false,\"EnableFrameInterpolation\":true"),
            Defaults.Replace("\"DLSS_FG_Enabled\":false","\"Graphics\":{\"DLSS_FG_Enabled\":false}")}){
            File.WriteAllText(source,bad);
            Refuse(find,"unsafe defaults "+bad);
        }
        File.WriteAllText(source,Defaults.Replace("false","true"));
        Check(find().GeneratorRisk&&!find().Enabled&&!find().Insert,"default on cannot prove user setting or allow stacking");
        foreach(var value in new[]{"FSR3FG","XeSS","Smooth Motion","Frame_Interpolation","LSFG","AFMF","DLSS-G","DLSS FG"}){
            string mode="\"Mode\":\""+value+"\",";
            File.WriteAllText(source,Defaults.Insert(1,mode));
            File.WriteAllText(user,Saved.Insert(1,mode));
            Check(find().GeneratorRisk&&!find().Insert,"conflicting scalar in both files "+value);
            File.WriteAllText(source,Defaults.Insert(1,"\"Mode\":\"Native\","));
            Check(find().GeneratorRisk&&!find().Insert,"user selected a competing mode "+value);
        }
        File.WriteAllText(source,Defaults.Insert(1,"\"DLSSQuality\":\"Balanced\","));
        File.WriteAllText(user,Saved.Insert(1,"\"DLSSQuality\":\"Quality\","));
        Check(find().Insert,"preserve existing quality mode");
        File.WriteAllText(user,Saved.Insert(1,"\"DLSSQuality\":\"Off\","));
        Refuse(find,"disabled quality");
        Console.WriteLine("PASS matched JSON schemas with competing string modes and existing DLSS quality choices");
        File.WriteAllText(source,Defaults);
        foreach(string bad in new[]{
            Saved.Replace("true","false"),Saved.Replace("\"High\"","null"),Saved.Replace("VSync","V_Sync"),
            Saved.Replace("false","0"),Saved.Replace("UseDLSS","UseFSR"),
            Saved.Replace("true","true,\"Use_DLSS\":true"),Saved.Replace("true","true,\"XeFG\":false"),
            Saved.Replace("true","true,\"DLSSFrameGenerationMode\":0"),Saved.Replace("true","true,\"FG\":1"),
            Saved.Replace("true","true,\"Preset\":\"high\""),Saved.Replace("true","true,\"Music\":3"),
            Saved.Replace("true","true,\"Escaped\":\"\\u0040\""),Saved.Replace("true","true,\"Other\":{}"),
            Saved.Replace("true","true,\"Other\":[1]"),new string(' ',65536)+Saved}){
            File.WriteAllText(user,bad);
            Refuse(find,"unsupported user shape");
        }
        File.WriteAllText(user,Saved,bom);
        string inside=Path.Combine(root,"GraphicsSettings.json");
        File.WriteAllText(inside,Saved);
        Check(!GraphicsSwitch.Find(game,new[]{inside}).Insert,"exclude factory folders");
        string other=Path.Combine(dir,"video.ini");
        File.WriteAllText(other,"VSync=True");
        Check(!GraphicsSwitch.Find(game,new[]{user,other}).Insert,"two plausible user files");
        game.AppId="2909400";Refuse(find,"Rebirth keeps dedicated rule");game.AppId=Id;
        game.Dir=Path.Combine(root,@"Demo\Binaries\Win64");
        string second=Path.Combine(Directory.CreateDirectory(Path.Combine(root,@"Demo\Config")).FullName,Path.GetFileName(source));
        File.WriteAllText(second,Defaults);
        Check(GraphicsSwitch.Declarations(game,files).Count()==2&&find().Conflict,"nested project ambiguity");
        File.Delete(second);
        Check(!File.Exists(backup+".pending"),"no staged write during discovery");
        Console.WriteLine("PASS strict JSON defaults, typed display neighbors, alternate generators, duplicate keys and project ambiguity");

        var plan=find();
        Check(plan.Insert&&plan.Key=="DLSS_FG_Enabled"&&GraphicsSwitch.Status(plan,Id).Contains("DefaultGraphicsSettings.json"),"matched schema");
        Reject(()=>GraphicsSwitch.Write(plan,Id,false,delegate{
            File.WriteAllText(source,Defaults.Replace("Low","Medium"));
            GameFrameSettings.RequireSame(plan,find());
        }),"same key but changed source");
        Check(!File.Exists(backup+".pending")&&File.ReadAllText(user)==Saved,"source change preserved settings");
        File.WriteAllText(source,Defaults);
        Reject(()=>GraphicsSwitch.Write(plan,Id,false,()=>File.AppendAllText(user," ")),"user changed during write");
        File.WriteAllText(user,Saved,bom);
        using(var locked=new FileStream(user,FileMode.Open,FileAccess.Read,FileShare.Read))
            Reject(()=>GraphicsSwitch.Write(find(),Id,false,delegate{}),"locked file");
        Check(File.Exists(backup+".pending")&&GraphicsSwitch.Pending(find(),Id),"interrupted edit retry");
        File.WriteAllText(source,Defaults+" ");
        Refuse(find,"different source after interruption");
        File.WriteAllText(source,Defaults);
        Check(GraphicsSwitch.Write(find(),Id,false,delegate{}),"retry with original source");
        string enabled=Saved.Insert(1,"\r\n  \"DLSS_FG_Enabled\": true,");
        Check(File.ReadAllText(user)==enabled&&File.ReadAllBytes(user).Take(3).SequenceEqual(bom.GetPreamble())&&
            File.ReadAllText(backup+".inserted")==Saved&&File.ReadAllText(source)==Defaults,"surgical edit and BOM");
        File.Move(backup+".receipt",backup+".pending");
        Check(GraphicsSwitch.CanRestore(find(),Id),"interruption after commit");
        File.Move(backup+".pending",backup+".receipt");
        GraphicsSwitch.RequireJsonFallback(game,find());
        File.WriteAllText(source,Defaults.Replace("false","true"));
        Reject(()=>GraphicsSwitch.RequireJsonFallback(game,find()),"LSFG switch would expose an active default");
        File.WriteAllText(source,Defaults);
        File.WriteAllText(backup+".inserted",Saved.Replace("High","Low"),bom);
        Check(!GraphicsSwitch.CanRestore(find(),Id),"tampered backup");
        File.WriteAllText(backup+".inserted",Saved,bom);
        File.WriteAllText(user,enabled.Replace(": true,",":true,"),bom);
        Check(!GraphicsSwitch.CanRestore(find(),Id),"reformatted property");
        File.WriteAllText(user,enabled.Replace("Enabled\": true","Enabled\": false"),bom);
        Refuse(find,"manual off preserved");
        File.WriteAllText(user,"{\r\n  \"DLSS_FG_Enabled\": true,\"Unrelated\":7}",bom);
        Check(!GraphicsSwitch.CanRestore(find(),Id),"same prefix in a replacement layout");
        File.WriteAllText(user,enabled.Replace("\"High\"","4"),bom);
        Check(!GraphicsSwitch.CanRestore(find(),Id),"changed property type");
        File.Delete(source);
        File.WriteAllText(user,enabled,bom);
        Reject(()=>GraphicsSwitch.RequireJsonFallback(game,find()),"missing default before LSFG switch");
        string edited=Saved.Replace("High","Ultra").Replace("false,","false,\"Brightness\":75,");
        File.WriteAllText(user,enabled.Replace("High","Ultra").Replace("false,","false,\"Brightness\":75,"),bom);
        Check(GraphicsSwitch.CanRestore(find(),Id)&&GraphicsSwitch.Write(find(),Id,true,delegate{})&&
            File.ReadAllText(user)==edited&&File.ReadAllBytes(user).Take(3).SequenceEqual(bom.GetPreamble()),
            "selective undo without defaults");
        Console.WriteLine("PASS JSON source drift, lock retry, BOM, manual override, receipt validation and selective undo");

        const string tiny="{\"Upscaler\":\"DLSS\",\"ResolutionX\":2560,\"ResolutionY\":1440}";
        File.WriteAllText(user,tiny);
        File.WriteAllText(second,tiny.Insert(1,"\"EnableDLSSFrameGeneration\":false,"));
        Check(GraphicsSwitch.Write(find(),Id,false,delegate{})&&File.ReadAllText(user)==tiny.Insert(1,"\"EnableDLSSFrameGeneration\":true,")&&
            GraphicsSwitch.Write(find(),Id,true,delegate{})&&File.ReadAllText(user)==tiny,"compact project declaration");
        Console.WriteLine("PASS compact JSON, nested project defaults, exact property spelling and round trip");
    }
    internal static void Native(Game game,string home){
        string file=Path.Combine(Directory.CreateDirectory(Path.Combine(home,"JsonFixture")).FullName,"video.json");
        string source=Path.Combine(game.Root,@"Config\Defaultvideo.json");
        File.WriteAllText(file,Saved);
        var pref=new GameFrameSettings.Preference{File=file};
        Func<string> stamp=()=>PostPlay.Fingerprint(game,pref,false,null);
        Func<FgSetting> state=()=>GameFrameSettings.Observe(game,home,new[]{file});
        try{
            var before=stamp();
            Check(state()==FgSetting.Unsupported&&GraphicsSwitch.Declarations(game,new[]{file}).Single()==source,"waiting for schema");
            File.WriteAllText(source,Defaults);
            var after=stamp();
            Check(after!=before&&state()==FgSetting.Ready,"late declaration");
            AutoInstall.HoldGraphics(home,game,true);
            Check(state()==FgSetting.Unchecked,"honor graphics pause");
            AutoInstall.HoldGraphics(home,game,false);
            game.Info.Protected=true;
            Check(state()==FgSetting.Unchecked,"protected");
            game.Info.Protected=false;
            File.WriteAllText(source,Defaults.Replace("false","true"));
            Check(state()==FgSetting.Conflict&&stamp()!=after,"updated default invalidates hint");
            File.Delete(source);
            Check(stamp()==before&&state()==FgSetting.Unsupported,"removed declaration");
        }finally{game.Info.Protected=false;if(File.Exists(source))File.Delete(source);}
        Console.WriteLine("PASS JSON Game watch and post-play dependencies, missing and changed defaults, pause and protection");
    }
}
