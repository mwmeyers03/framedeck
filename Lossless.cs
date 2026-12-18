using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Xml;
using System.Xml.Linq;

class Lossless {
    public static readonly string FileName=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Lossless Scaling","settings.xml");
    readonly string path;
    readonly byte[] initial;
    string previous;byte[] written;
    public bool Custom(Game g){
        var owned=Own(g);
        return Auto(defaults)||profiles.Elements("Profile").Skip(1).Any(x=>Match(x,g)&&(x!=owned||!Auto(x)||Value(x,"FrameGeneration")!="LSFG3"||Value(x,"LSFG3Mode1")!="ADAPTIVE"||Value(x,"Path").Contains(";")));
    }
    public void RevertLastSave(){
        if(previous==null||Running("LosslessScaling")||!written.SequenceEqual(File.ReadAllBytes(path))||!initial.SequenceEqual(File.ReadAllBytes(previous)))
            throw new IOException("Lossless Scaling settings changed. Original backup preserved.");
        string temp=path+"."+Guid.NewGuid().ToString("N");
        try{File.Copy(previous,temp);File.Replace(temp,path,null);}finally{if(File.Exists(temp))File.Delete(temp);}
    }
    readonly XDocument doc;
    readonly XElement profiles,defaults;
    static string Value(XElement p,string key){return (string)p.Element(key)??"";}
    static bool Auto(XElement p){return Value(p,"AutoScale").Equals("true",StringComparison.OrdinalIgnoreCase);}
    static bool Equal(string a,string b){return String.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
    static bool Match(XElement p,Game g){
        foreach(string item in Value(p,"Path").Split(';')){
            string s=item.Trim(' ','*','"');
            if(s.Length==0)continue;
            if(Equal(s,g.Name)||Equal(s,g.Exe)||Equal(s,Path.GetFileName(g.Exe))||
               s.StartsWith(g.Root.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase))return true;
        }
        return false;
    }
    public static int Nominal(int rate){
        foreach(int hz in new[]{60,75,90,100,120,144,165,180,200,240,280,300,360,480,500,540,600})
            if(rate==hz-1)return hz;
        return rate;
    }
    public Lossless(string file){
        path=file;
        if(!File.Exists(path))throw new IOException("Open Lossless Scaling once and save settings before using this feature.");
        Game.CheckPath(Path.GetDirectoryName(path));
        var info=new FileInfo(path);
        if(info.Length>4194304||(info.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("Unexpected Lossless Scaling settings file.");
        initial=File.ReadAllBytes(path);
        using(var data=new MemoryStream(initial))
        using(var reader=XmlReader.Create(data,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=4194304}))
            doc=XDocument.Load(reader);
        profiles=doc.Root.Element("GameProfiles");defaults=profiles==null?null:profiles.Elements("Profile").FirstOrDefault();
        if(doc.Root.Name!="Settings"||defaults==null||Value(defaults,"Path")!="")throw new IOException("Unsupported Lossless Scaling profiles.");
    }
    public string Shortcut {get{return (Value(doc.Root,"HotkeyModifierKeys").Replace(" "," + ")+" + "+Value(doc.Root,"Hotkey")).Trim(' ','+');}}
    static string Title(Game g){return "FrameDeck "+(g.Desktop?"Desktop":g.Launcher!=null?g.Platform:g.AppId)+" - "+g.Name;}
    XElement Own(Game g){return profiles.Elements("Profile").Skip(1).FirstOrDefault(x=>Value(x,"Title")==Title(g)&&Match(x,g));}
    internal string LauncherName(Game g){
        if(g.Launcher==null||g.Platform!="Epic"||g.Launcher.Id!=null||g.Exe==null)return g.Name;
        string prefix="FrameDeck Epic - ";
        var names=profiles.Elements("Profile").Skip(1).Where(p=>Equal(Value(p,"Path"),g.Exe))
            .Select(p=>Value(p,"Title")).Where(t=>t.StartsWith(prefix,StringComparison.Ordinal)&&t.Length>prefix.Length&&t.Length<180).ToArray();
        return names.Length==1?names[0].Substring(prefix.Length):g.Name;
    }
    internal bool CanStart(Game g){
        if(g.Launcher==null&&!g.Learned||g.Exe==null||!g.ExternalTarget||g.HasEncore||g.Blocked||g.Incomplete||
            g.Info.Protected||g.Deferred||g.OtherGenerator||g.UnresolvedLoader||Auto(defaults))return false;
        var matches=profiles.Elements("Profile").Skip(1).Where(p=>Match(p,g)).ToArray();
        if(matches.Length!=1)return false;
        var rule=matches[0];
        return Auto(rule)&&Equal(Value(rule,"Path"),g.Exe)&&Value(rule,"FrameGeneration")=="LSFG3"&&
            Value(rule,"LSFG3Mode1")=="ADAPTIVE"&&Value(rule,"Title").StartsWith("FrameDeck "+(g.Launcher==null?g.AppId:g.Platform)+" - ",StringComparison.Ordinal);
    }
    public string OwnedPath(Game g){var p=Own(g);return p==null?null:Value(p,"Path");}
    internal int? OwnedTarget(Game g){
        var p=Own(g);int fps;
        if(p==null||Value(p,"FrameGeneration")!="LSFG3"||Value(p,"LSFG3Mode1")!="ADAPTIVE"||
            !int.TryParse(Value(p,"LSFG3Target"),out fps)||fps<30||fps>600)return null;
        return fps;
    }
    // Surface external launcher profiles even if their game drive is excluded.
    // No executable checks or directory reads are made from a profile-only path.
    public void AddListings(System.Collections.Generic.List<Game> entries){
        foreach(var p in profiles.Elements("Profile").Skip(1)){
            var name=System.Text.RegularExpressions.Regex.Match(Value(p,"Title"),@"^FrameDeck (Epic|GOG|Ubisoft|Twitch|Desktop|Xbox|Local|Shortcut) - (.+)$");
            string file=Value(p,"Path");
            if(!name.Success||!Auto(p)||!System.Text.RegularExpressions.Regex.IsMatch(file,@"^[A-Za-z]:\\[^:*?""<>|;]+\.exe$",System.Text.RegularExpressions.RegexOptions.IgnoreCase)||
                file.Contains("..")||file.Length>256||entries.Any(g=>!string.IsNullOrEmpty(g.Root)&&file.StartsWith(g.Root.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase)))continue;
            int fps;
            if(!int.TryParse(Value(p,"LSFG3Target"),out fps)||Value(p,"LSFG3Mode1")!="ADAPTIVE"||Value(p,"FrameGeneration")!="LSFG3")continue;
            string root=Path.GetDirectoryName(file);
            entries.Add(new Game{Desktop=name.Groups[1].Value=="Desktop",Name=name.Groups[2].Value,Root=root,Library=root,Deferred=true,External="LSFG Adaptive "+fps,
                Features=name.Groups[1].Value+" profile",Reason="Listed from Lossless Scaling. Manage this external launcher profile in Lossless Scaling."});
        }
    }
    public string ProfileLabel(Game g){
        foreach(var p in profiles.Elements("Profile").Skip(1)){
            string path=Value(p,"Path");
            if(!Auto(p)||Value(p,"FrameGeneration")!="LSFG3")continue;
            if(g.Deferred){
                if(string.IsNullOrEmpty(g.AppId)||string.IsNullOrEmpty(g.Library)||
                   !Value(p,"Title").StartsWith("FrameDeck "+g.AppId+" - ",StringComparison.Ordinal)||
                   !path.StartsWith(g.Library.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase))continue;
            }else if(g.Root==null||!Match(p,g))continue;
            int fps;
            if(Value(p,"LSFG3Mode1")=="ADAPTIVE"&&int.TryParse(Value(p,"LSFG3Target"),out fps))return "LSFG Adaptive "+fps;
            return "LSFG 3";
        }
        return "";
    }
    public bool Enabled(Game g){return Auto(defaults)||profiles.Elements("Profile").Any(p=>Match(p,g)&&Auto(p));}
    public static bool Active(Game g){return File.Exists(FileName)&&new Lossless(FileName).Enabled(g);}
    public static void CheckConflict(Game g){
        if(Active(g))throw new IOException("Lossless Scaling Auto Scale matches this game. Remove or disable that profile and restart Lossless Scaling before enabling the mod.");
    }
    public string Status(Game g){
        var matched=profiles.Elements("Profile").Skip(1).Where(x=>Match(x,g)).ToList();
        if(matched.Count>1)return "Multiple filters match. Check the profiles in Lossless Scaling.";
        var p=matched.FirstOrDefault()??defaults;
        bool adaptive=Value(p,"FrameGeneration")=="LSFG3"&&Value(p,"LSFG3Mode1")=="ADAPTIVE";
        return (p==defaults?"Default profile":"Game profile")+"   ·   "+(adaptive?"LSFG 3 Adaptive   ·   "+Value(p,"LSFG3Target")+" FPS":"Check mode in Lossless Scaling")+"   ·   Auto Scale "+(Auto(p)?"on":"off");
    }
    internal static bool ActiveProfileRunning(){
        if(!File.Exists(FileName)||!Running("LosslessScaling"))return false;
        var ls=new Lossless(FileName);
        if(Auto(ls.defaults))return true;
        var names=ls.profiles.Elements("Profile").Skip(1).Where(Auto)
            .SelectMany(p=>Value(p,"Path").Split(';')).Select(s=>s.Trim(' ','*','"')).Where(s=>s.Length>0)
            .Select(s=>Path.GetFileNameWithoutExtension(s)).ToArray();
        var all=Process.GetProcesses();
        try{return all.Any(p=>names.Contains(p.ProcessName,StringComparer.OrdinalIgnoreCase));}
        finally{foreach(var p in all)p.Dispose();}
    }
    public static bool Running(string process){
        var list=Process.GetProcessesByName(process);
        foreach(var p in list)p.Dispose();return list.Length>0;
    }
    public static void CheckExe(Game g,string exe){
        if(String.IsNullOrEmpty(exe)||!Catalog.Under(exe,g.Root)||!Equal(Path.GetExtension(exe),".exe")||exe.IndexOfAny(new[]{';','*','?'})>=0||
            !File.Exists(exe)||(File.GetAttributes(exe)&FileAttributes.ReparsePoint)!=0)throw new IOException("Choose the actual game EXE inside this game's folder.");
        Game.CheckPath(Path.GetDirectoryName(exe));
        if(Running(Path.GetFileNameWithoutExtension(exe)))throw new IOException("Close the game first.");
    }
    public void Edit(Game g,string exe,int target,bool remove,bool external=false){
        var old=Own(g);
        if(g.Desktop&&(g.AppId!=null||external||Custom(g)||!Equal(g.Exe,exe)||old!=null&&!Equal(Value(old,"Path"),exe)))
            throw new IOException("This external profile needs review.");
        if(remove){
            if(old==null)throw new IOException("No FrameDeck profile found.");
            old.Remove();return;
        }
        if(target<30||target>600)throw new IOException("Check your target refresh rate.");
        if(external){
            if(g.Blocked||g.Info.Protected||g.Incomplete||g.Deferred||g.OtherGenerator||g.AppId!=g.Info.Id||
               !String.Equals(exe,Router.RenderExe(g),StringComparison.OrdinalIgnoreCase))throw new IOException("Game identity or eligibility changed.");
        }else if(g.Desktop){
            if(g.Blocked||g.Incomplete||g.Deferred||g.OtherGenerator||g.UnresolvedLoader||g.HasLoader(g.Dir))
                throw new IOException("Profile unavailable for this app.");
        }else g.RequireOffline();
        CheckExe(g,exe);
        if(Encore.Managed(g))throw new IOException("Remove Encore before using LSFG.");
        if(Package.Managed(g)&&Package.Verify(g)!=1)throw new IOException("Apply Off to the mod before enabling LSFG.");
        if(Auto(defaults)||profiles.Elements("Profile").Skip(1).Any(p=>p!=old&&(Match(p,g)||Value(p,"Title")==Title(g)||
            Value(p,"Path").Split(';').Any(s=>Equal(s.Trim(' ','*'),Path.GetFileName(exe))))))
            throw new IOException("Existing Lossless Scaling filter or global Auto Scale detected. Manage it in Lossless Scaling.");
        foreach(string key in new[]{"Title","FrameGeneration","LSFG3Mode1","LSFG3Target","AutoScale","ScalingType"})
            if(defaults.Element(key)==null)throw new IOException("Unsupported LSFG profile version.");
        XElement profile=new XElement(old??defaults);
        profile.SetElementValue("Title",Title(g));
        if(profile.Element("Path")==null)profile.Element("Title").AddAfterSelf(new XElement("Path",exe));
        else profile.SetElementValue("Path",exe);
        profile.SetElementValue("AutoScale",true);
        profile.SetElementValue("ScalingType","Off");
        profile.SetElementValue("FrameGeneration","LSFG3");
        profile.SetElementValue("LSFG3Mode1","ADAPTIVE");
        profile.SetElementValue("LSFG3Target",target);
        profile.SetElementValue("DrawFps",true);
        if(old==null)profiles.Add(profile);else old.ReplaceWith(profile);
    }
    public void Save(){
        if(Running("LosslessScaling"))throw new IOException("Exit Lossless Scaling from its tray icon first, then try again.");
        string temp=path+"."+Guid.NewGuid().ToString("N");
        try{
            byte[] intended;
            using(var buffer=new MemoryStream()){doc.Save(buffer);intended=buffer.ToArray();}
            using(var output=new FileStream(temp,FileMode.CreateNew))output.Write(intended,0,intended.Length);
            var check=new Lossless(temp);
            if(!intended.SequenceEqual(check.initial)||!initial.SequenceEqual(File.ReadAllBytes(path))||Running("LosslessScaling"))
                throw new IOException("Settings changed. Reopen this panel.");
            string backup=path+".FrameDeck-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,5)+".bak";
            written=intended;File.Replace(temp,path,backup);previous=backup;
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
}

class Fallback:FrameDialog {
    readonly Game game;
    readonly int displayRate;
    readonly NumericUpDown target;
    readonly Label status,guide,action;
    readonly Button save,remove;
    public Fallback(Game g):base("Lossless Scaling",730,556,652){
        game=g;
        displayRate=Lossless.Nominal(Benchmark.Rate());
        Caption(Body,"LOSSLESS SCALING    /    LSFG 3 ADAPTIVE",26,18,678,24,Accent,9,true);
        Caption(Body,g.Name,24,43,682,44,Color.White,19,true);
        status=Caption(Body,"Checking the game profile…",26,90,678,38,Mint,10,true);
        var rate=Place(Body,new Panel{BackColor=PanelTint},26,142,678,86,Wide);
        Caption(rate,"Target FPS",18,10,470,28,Color.White,12,true);
        Caption(rate,"Auto Scale starts when the game gains focus. Actual FPS can vary.",18,39,492,38,Dim,9.5f);
        target=Target(rate,555,29,displayRate,"LSFG target FPS");
        Tips.SetToolTip(target,"Choose a target between 30 and 600 FPS for your display.");
        Caption(Body,"Before saving",26,244,678,27,Color.White,11,true);
        Caption(Body,"Close the game and exit Lossless Scaling from its tray icon. FrameDeck backs up settings.xml and saves a separate game profile without extra upscaling.",26,271,678,55,Dim);
        Caption(Body,"When playing",26,332,678,27,Color.White,11,true);
        guide=Caption(Body,"Use borderless or windowed mode and keep other frame generators off.",26,359,678,54,Dim);
        action=Caption(Body,"",26,416,678,54,Gold);
        remove=Command(Bar,"Remove profile",24,148,delegate{Change(true);});remove.ForeColor=Rose;
        Command(Bar,"Open Lossless Scaling",300,207,delegate{
            try{
                if(Lossless.Running("LosslessScaling"))Feedback("Already running. Use the Lossless Scaling tray icon to review settings.",Dim);
                else Process.Start("steam://rungameid/993090");
            }catch(Exception ex){Feedback(ex.Message,Gold);}
        },false,true);
        save=Command(Bar,"Save Auto Scale",520,186,delegate{Change(false);},true,true);
        Reload();
        FinishLayout();
    }
    void Feedback(string message,Color color){action.ForeColor=color;action.Text=message;}
    void Reload(){
        save.Enabled=remove.Enabled=target.Enabled=remove.Visible=false;
        try{
            var ls=new Lossless(Lossless.FileName);
            status.Text=ls.Status(game);
            bool owned=ls.OwnedPath(game)!=null;
            target.Value=ls.OwnedTarget(game)??displayRate;
            guide.Text="Use borderless or windowed mode and turn off other frame generation. Open Lossless Scaling and focus the game. "+(ls.Shortcut.Length>0?"Toggle with "+ls.Shortcut+". ":"")+"Check the FPS overlay.";
            remove.Visible=remove.Enabled=owned;
            if(game.HasEncore){
                Feedback("Close the game and remove Encore in the library first. FrameDeck will back it up.",Gold);
                return;
            }
            save.Enabled=target.Enabled=game.Info.Eligible&&!game.Incomplete&&!game.Blocked&&(!Package.Managed(game)||game.CanChange);
            if(!save.Enabled)Feedback(owned?"Change this external profile in Lossless Scaling, or remove it here.":
                "Auto Scale unavailable. Check offline eligibility and mod status. Avoid protected games.",Gold);
            else if(Package.Managed(game)&&game.Current>1)Feedback("Saving switches the managed mod off. You can undo this in the library. Turn off in-game generation too.",Gold);
            else Feedback("Use only where permitted in offline games. Reopen Lossless Scaling after saving.",Dim);
        }catch(Exception ex){status.Text="Profile unavailable";status.ForeColor=Gold;Feedback(ex.Message,Gold);}
    }
    void Change(bool deleting){
        try{
            if(Lossless.Running("LosslessScaling"))throw new IOException("Exit Lossless Scaling from its tray icon before saving or removing a profile.");
            var ls=new Lossless(Lossless.FileName);
            string exe=ls.OwnedPath(game)??game.Exe;
            if(!deleting&&exe==null){
                using(var picker=new OpenFileDialog{InitialDirectory=game.Root,Title="Choose the game's rendering EXE",Filter="Game executable|*.exe",RestoreDirectory=true}){
                    if(picker.ShowDialog(this)!=DialogResult.OK)return;
                    exe=picker.FileName;
                }
            }
            if(!deleting)Lossless.CheckExe(game,exe);
            if(MessageBox.Show(this,deleting?"Remove this FrameDeck Auto Scale profile? This can allow mod installation on the next scan.":
              "Enable LSFG 3 Adaptive at "+target.Value+" FPS for this executable? This turns off managed FG for this game. Turn off all other generation in game.\n\n"+exe,
              "FrameDeck",MessageBoxButtons.OKCancel,MessageBoxIcon.Question)!=DialogResult.OK)return;
            int old=Package.Managed(game)?game.Current:0;
            bool changed=false;
            try{
                if(!deleting&&old>1){Package.Change(game,old,1,false);changed=true;}
                ls.Edit(game,exe,(int)target.Value,deleting);ls.Save();
            }catch{
                if(changed)Package.Change(game,1,old,true);
                throw;
            }
            if(game.Launcher!=null)AutoInstall.Hold(RuntimeSet.Home,game,deleting);
            game.Inspect();game.ReadProfile(new Lossless(Lossless.FileName));Reload();
            Feedback((deleting?"Profile removed":"Profile saved")+" with backup. Reopen Lossless Scaling to load the change.",Mint);
        }catch(Exception ex){Feedback(ex.Message,Gold);}
    }
}
