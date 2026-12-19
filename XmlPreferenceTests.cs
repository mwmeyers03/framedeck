using System;
using System.IO;
using System.Linq;
using System.Text;

static class XmlPreferenceTests {
    const string Id="902054";
    const string Header="<?xml version=\"1.0\" encoding=\"UTF-8\"?>\r\n<Settings>\r\n<Graphics>";
    const string Dlss="<UseDLSS>true</UseDLSS>";
    const string Sync="<VSync value=\"false\" />";
    const string Quality="<TextureQuality>High</TextureQuality>";
    const string Indent="\r\n  ";
    const string Saved=Header+Indent+Dlss+Indent+Sync+Indent+Quality+"\r\n</Graphics>\r\n</Settings>\r\n";
    const string Flag="<DLSS_FG_Enabled value=\"false\" />";
    const string Active="<DLSS_FG_Enabled value=\"true\" />";
    static readonly string Defaults=Saved.Replace(Sync,Flag+Indent+Sync).Replace("High","Low");
    static readonly string Enabled=Saved.Replace(Sync,Active+Indent+Sync);
    static void Check(bool ok,string why){if(!ok)throw new Exception("XML preference: "+why);}
    static void Reject(Action action,string why){
        try{action();}catch(IOException){return;}
        throw new Exception("Expected XML refusal: "+why);
    }
    static void Refuse(Func<GraphicsSwitch.MatchFile> find,string why){
        try{Check(!GraphicsSwitch.Pending(find(),Id),why);}catch(IOException){}
    }
    internal static void Run(string home){
        string root=Directory.CreateDirectory(Path.Combine(home,"XmlGame")).FullName;
        string config=Directory.CreateDirectory(Path.Combine(root,"Config")).FullName;
        string dir=Directory.CreateDirectory(Path.Combine(home,"XmlUser")).FullName;
        string user=Path.Combine(dir,"GraphicsSettings.xml"),source=Path.Combine(config,"DefaultGraphicsSettings.xml");
        var game=new Game{Root=root,AppId=Id};
        var files=new[]{user};
        Func<GraphicsSwitch.MatchFile> find=()=>GraphicsSwitch.Find(game,files);
        string backup=user+".FrameDeck-DLSSFG-"+Id+".bak";
        var bom=new UTF8Encoding(true);
        File.WriteAllText(user,Saved,bom);
        Check(!find().Insert&&find().Problem.Contains("DefaultGraphicsSettings.xml"),"missing default explanation");
        foreach(var legacy in new[]{"<Settings><DLSSFG>Off</DLSSFG></Settings>",
            "<Video><LSFG>false</LSFG><DLSSFG>false</DLSSFG></Video>",
            "<Video><SmoothMotion enabled=\"false\" /><DLSSFG>false</DLSSFG></Video>",
            "<CustomVideo><!-- options --><DLSSFG value=\"false\" /></CustomVideo>"}){
            File.WriteAllText(user,legacy);
            Check(GraphicsSwitch.Pending(find(),Id)&&GraphicsSwitch.Write(find(),Id,false,delegate{})&&
                GraphicsSwitch.CanRestore(find(),Id)&&GraphicsSwitch.Write(find(),Id,true,delegate{})&&
                File.ReadAllText(user)==legacy,"preserve existing explicit XML round trip");
        }
        foreach(var mode in new[]{"<Video><UseDLSS>false</UseDLSS><Mode>FSR3</Mode><DLSSFG>false</DLSSFG></Video>",
            "<Video><LSFG>true</LSFG><DLSSFG>false</DLSSFG></Video>",
            "<Video><SmoothMotion enabled=\"true\" /></Video>",
            "<Video SmoothMotion=\"true\" />","<Video LSFG=\"true\" />","<Video LSFG=\"Auto\" />",
            "<Video><Modes SmoothMotion=\"1\" /></Video>",
            "<Video><Interpolation active=\"yes\" /></Video>",
            "<Video><LSFG>false</LSFG><SmoothMotion>On</SmoothMotion></Video>",
            "<Video><Mode>LSFG</Mode></Video>","<Video><Mode value=\"XeSS\" /></Video>"}){
            File.WriteAllText(user,mode);
            Check(find().GeneratorRisk&&!GraphicsSwitch.Pending(find(),Id),"mode conflict without defaults");
        }
        File.WriteAllText(user,"<Video LSFG=\"false\" SmoothMotion=\"OFF\" />");
        Check(!find().GeneratorRisk,"explicitly inactive generator attributes");
        File.WriteAllText(user,Saved,bom);
        foreach(string bad in new[]{
            Defaults.Replace("DLSS_FG_Enabled","FrameGeneration"),Defaults.Replace(Flag,Flag+Flag),
            Defaults.Replace(Flag,Flag+"<DLSSFG>false</DLSSFG>"),Defaults.Replace(Flag,"<DLSSFG>0</DLSSFG>"),
            Defaults.Replace(Flag,"<DLSSFG>Off</DLSSFG>"),Defaults.Replace("Graphics","Video"),
            Defaults.Replace("Settings","Configuration"),Defaults.Replace(Flag,"<!--"+Flag+"-->"),
            Defaults.Replace(Flag,Flag.Replace("value=","preset=")),Defaults.Replace(Sync,"<VSync>false</VSync>"),
            Defaults.Replace("VSync","Vsync"),Defaults.Replace("Low","2"),
            Defaults.Replace(Flag+Indent+Sync,Sync+Indent+Flag).Replace(Dlss+Indent+Sync,Sync+Indent+Dlss),
            Defaults.Replace(Flag,"<Preset>"+Flag+"</Preset>"),Defaults.Replace("UTF-8","ISO-8859-1"),
            Defaults.Replace(Flag,"<DLSSFG>&#102;alse</DLSSFG>"),Defaults.Replace("true","false"),
            Defaults.Replace("<Graphics>","<Graphics xmlns=\"urn:test\">"),Defaults.Replace(Flag,Flag+"<V_Sync>true</V_Sync>"),
            Defaults.Replace(Flag,Flag+"<UseFSR3>false</UseFSR3>"),Defaults.Replace(Flag,Flag+"<Mode>LSFG</Mode>"),
            Defaults.Replace("<Settings>","<!DOCTYPE Settings><Settings>"),new string(' ',65536)+Defaults}){
            Check(bad!=Defaults,"invalid default fixture must differ");
            File.WriteAllText(source,bad);
            Refuse(find,"unsafe declaration "+bad.Substring(0,Math.Min(260,bad.Length)));
        }
        File.WriteAllText(source,Defaults.Replace(Flag,Active));
        Check(find().GeneratorRisk&&!find().Insert,"active default blocks a second generator");
        File.WriteAllText(source,Defaults);
        foreach(string bad in new[]{Saved.Replace(Dlss,"<UseDLSS>false</UseDLSS>"),Saved.Replace("High","1"),
            Saved.Replace("Graphics","Display"),Saved.Replace(Sync,Sync+Sync),Saved.Replace(Sync,Sync+"<!-- note -->"),
            Saved.Replace(Sync,Sync+"<Mode>FSR3</Mode>"),Saved.Replace(Sync,Sync+"<Interpolation>On</Interpolation>"),
            Saved.Replace(Sync,"<VSync enabled=\"false\" />"),Saved.Replace(Sync,"<VSync>0</VSync>"),
            Saved.Replace(Dlss,"<Profile>"+Dlss+"</Profile>"),Saved.Replace("High","<![CDATA[High]]>"),
            Saved.Replace("High","H&#105;gh"),Saved.Replace("High","XeSS"),Saved.Replace(Sync,Sync+"<Brightness>5</Brightness>")}){
            File.WriteAllText(user,bad);Refuse(find,"unsupported player XML");
        }
        foreach(string extra in new[]{"<Mode>FSR3</Mode>","<Mode>LSFG</Mode>","<Preset>High</Preset>",Sync}){
            File.WriteAllText(user,Defaults.Replace(Sync,Sync+extra));
            Refuse(find,"existing XML control with ambiguous siblings");
        }
        File.WriteAllText(user,Saved,bom);
        string inside=Path.Combine(root,"GraphicsSettings.xml");
        File.WriteAllText(inside,Saved);
        Check(!GraphicsSwitch.Find(game,new[]{inside}).Insert,"never write installation defaults");
        string other=Path.Combine(dir,"video.ini");
        File.WriteAllText(other,"VSync=True");
        Check(!GraphicsSwitch.Find(game,new[]{user,other}).Insert,"ambiguous player files");
        foreach(var id in new[]{"2909400","3669870"}){game.AppId=id;Refuse(find,"dedicated editor");}
        game.AppId=Id;
        game.Dir=Path.Combine(root,@"Demo\Binaries\Win64");
        string second=Path.Combine(Directory.CreateDirectory(Path.Combine(root,@"Demo\Config")).FullName,Path.GetFileName(source));
        File.WriteAllText(second,Defaults);
        Check(GraphicsSwitch.Declarations(game,files).Count()==2&&find().Conflict,"ambiguous project source");
        File.Delete(second);
        Check(!File.Exists(backup+".pending")&&File.ReadAllText(user)==Saved,"read-only discovery");
        Console.WriteLine("PASS XML schema, parent, type, order, generator conflicts, dedicated editors and ambiguous roots");

        var plan=find();
        Check(plan.Insert&&plan.Key=="DLSS_FG_Enabled"&&GraphicsSwitch.Status(plan,Id).Contains("DefaultGraphicsSettings.xml"),"valid plan");
        Reject(()=>GraphicsSwitch.Write(plan,Id,false,delegate{
            File.WriteAllText(source,Defaults.Replace("Low","Medium"));
            GameFrameSettings.RequireSame(plan,find());
        }),"declaration drift");
        File.WriteAllText(source,Defaults);
        Reject(()=>GraphicsSwitch.Write(plan,Id,false,()=>File.AppendAllText(user," ")),"player edit before commit");
        File.WriteAllText(user,Saved,bom);
        using(var locked=new FileStream(user,FileMode.Open,FileAccess.Read,FileShare.Read))
            Reject(()=>GraphicsSwitch.Write(find(),Id,false,delegate{}),"locked file");
        Check(File.Exists(backup+".pending")&&GraphicsSwitch.Pending(find(),Id),"recoverable attempt");
        File.WriteAllText(source,Defaults+" ");
        Refuse(find,"changed declaration during retry");
        File.WriteAllText(source,Defaults);
        Check(GraphicsSwitch.Write(find(),Id,false,delegate{}),"retry");
        Check(File.ReadAllText(user)==Enabled&&File.ReadAllText(source)==Defaults&&File.ReadAllText(backup+".inserted")==Saved&&
            File.ReadAllBytes(user).Take(3).SequenceEqual(bom.GetPreamble()),"exact middle insertion with BOM");
        File.Move(backup+".receipt",backup+".pending");
        Check(GraphicsSwitch.CanRestore(find(),Id),"undo after interrupted commit");
        File.Move(backup+".pending",backup+".receipt");
        GraphicsSwitch.RequireDeclaredOff(game,find());
        foreach(string bad in new[]{Defaults.Replace(Flag,Active),Defaults.Replace("Graphics","Video"),
            Defaults.Replace(Flag,"<DLSS_FG_Enabled>false</DLSS_FG_Enabled>"),Defaults.Replace("Low","XeSS")}){
            File.WriteAllText(source,bad);
            Reject(()=>GraphicsSwitch.RequireDeclaredOff(game,find()),"unsafe LSFG fallback");
        }
        File.WriteAllText(source,Defaults);
        var current=find();
        Reject(()=>GraphicsSwitch.Write(current,Id,true,delegate{
            File.WriteAllText(source,Defaults.Replace(Flag,Active));
            GraphicsSwitch.RequireDeclaredOff(game,find());
        }),"late default-on at LSFG switch");
        Check(File.ReadAllText(user)==Enabled,"LSFG preflight preserved request");
        File.WriteAllText(source,Defaults);
        File.WriteAllText(backup+".inserted",Saved.Replace("High","Low"),bom);
        Check(!GraphicsSwitch.CanRestore(find(),Id),"backup changed");
        File.WriteAllText(backup+".inserted",Saved,bom);
        foreach(var bad in new[]{Enabled.Replace("Graphics","Video"),Enabled.Replace(Active,Active.Replace("value","enabled")),
            Enabled.Replace(Active,Active.Replace(" />","/>")),Saved.Replace(Quality,Active+Indent+Quality),
            Enabled.Replace("High","2"),Enabled.Replace(Sync,"<Sound>false</Sound>")}){
            File.WriteAllText(user,bad,bom);
            Check(!GraphicsSwitch.CanRestore(find(),Id),"changed element or layout");
        }
        File.WriteAllText(user,Enabled.Replace(Active,Flag),bom);Refuse(find,"manual off");
        File.WriteAllText(user,Saved,bom);Refuse(find,"manual removal");
        File.Delete(source);
        File.WriteAllText(user,Enabled,bom);
        Reject(()=>GraphicsSwitch.RequireDeclaredOff(game,find()),"default gone before LSFG");
        string edited=Enabled.Replace(Quality,"<TextureQuality>Ultra</TextureQuality><Gamma>2</Gamma>");
        File.WriteAllText(user,edited,bom);
        Check(GraphicsSwitch.CanRestore(find(),Id)&&GraphicsSwitch.Write(find(),Id,true,delegate{})&&
            File.ReadAllText(user)==edited.Replace(Indent+Active,"")&&File.ReadAllBytes(user).Take(3).SequenceEqual(bom.GetPreamble()),"selective undo after update");
        Console.WriteLine("PASS XML retry, schema drift, LSFG preflight, position and tag ownership, BOM and selective rollback");

        const string compact="<Video><Upscaler>DLSS</Upscaler><ResolutionX>1920</ResolutionX><ResolutionY>1080</ResolutionY></Video>";
        File.WriteAllText(user,compact);
        foreach(string flag in new[]{"<EnableDLSSFrameGeneration>false</EnableDLSSFrameGeneration>","<DLSSFG enabled=\"false\" />"}){
            int index=flag.Contains("enabled=")?compact.IndexOf("</Video>",StringComparison.Ordinal):"<Video>".Length;
            File.WriteAllText(second,compact.Insert(index,flag));
            Check(GraphicsSwitch.Write(find(),Id,false,delegate{})&&File.ReadAllText(user)==compact.Insert(index,flag.Replace("false","true"))&&
                GraphicsSwitch.Write(find(),Id,true,delegate{})&&File.ReadAllText(user)==compact,"compact first and last slot");
        }
        Console.WriteLine("PASS compact XML text and enabled attributes, nested project declarations and exact round trip");
    }
    internal static void Native(Game game,string home){
        string file=Path.Combine(Directory.CreateDirectory(Path.Combine(home,"XmlPlayer")).FullName,"video.xml");
        string source=Path.Combine(game.Root,@"Config\Defaultvideo.xml");
        File.WriteAllText(file,Saved);
        var pref=new GameFrameSettings.Preference{File=file};
        Func<string> stamp=()=>PostPlay.Fingerprint(game,pref,false,null);
        Func<FgSetting> state=()=>GameFrameSettings.Observe(game,home,new[]{file});
        try{
            string before=stamp();
            Check(state()==FgSetting.Unsupported&&GraphicsSwitch.Declarations(game,new[]{file}).Single()==source,"await XML default");
            File.WriteAllText(source,Defaults);
            string after=stamp();
            Check(before!=after&&state()==FgSetting.Ready,"late XML declaration");
            AutoInstall.HoldGraphics(home,game,true);
            Check(state()==FgSetting.Unchecked,"honor graphics pause");
            AutoInstall.HoldGraphics(home,game,false);
            game.Info.Protected=true;
            Check(state()==FgSetting.Unchecked,"protected game");
            game.Info.Protected=false;
            File.WriteAllText(source,Defaults.Replace(Flag,Active));
            Check(stamp()!=after&&state()==FgSetting.Conflict,"changed default");
            File.Delete(source);
            Check(stamp()==before&&state()==FgSetting.Unsupported,"removed default");
        }finally{game.Info.Protected=false;if(File.Exists(source))File.Delete(source);}
        Console.WriteLine("PASS XML watch eligibility, post-play refresh, protection and pause");
    }
}
