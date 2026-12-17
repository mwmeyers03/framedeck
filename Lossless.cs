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
    static string Title(Game g){return "FrameDeck "+g.AppId+" - "+g.Name;}
    XElement Own(Game g){return profiles.Elements("Profile").Skip(1).FirstOrDefault(x=>Value(x,"Title")==Title(g)&&Match(x,g));}
    public string OwnedPath(Game g){var p=Own(g);return p==null?null:Value(p,"Path");}
    // Surface external launcher profiles even if their game drive is excluded.
    // No executable checks or directory reads are made from a profile-only path.
    public void AddListings(System.Collections.Generic.List<Game> entries){
        foreach(var p in profiles.Elements("Profile").Skip(1)){
            var name=System.Text.RegularExpressions.Regex.Match(Value(p,"Title"),@"^FrameDeck (Epic|GOG|Ubisoft|Twitch) - (.+)$");
            string file=Value(p,"Path");
            if(!name.Success||!Auto(p)||!System.Text.RegularExpressions.Regex.IsMatch(file,@"^[A-Za-z]:\\[^:*?""<>|;]+\.exe$",System.Text.RegularExpressions.RegexOptions.IgnoreCase)||
                file.Contains("..")||file.Length>256||entries.Any(g=>!string.IsNullOrEmpty(g.Root)&&file.StartsWith(g.Root.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase)))continue;
            int fps;
            if(!int.TryParse(Value(p,"LSFG3Target"),out fps)||Value(p,"LSFG3Mode1")!="ADAPTIVE"||Value(p,"FrameGeneration")!="LSFG3")continue;
            string root=Path.GetDirectoryName(file);
            entries.Add(new Game{Name=name.Groups[2].Value,Root=root,Library=root,Deferred=true,External="LSFG Adaptive "+fps,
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
        return (p==defaults?"Default":"Game profile")+"   /   "+(adaptive?"LSFG 3 Adaptive   •   "+Value(p,"LSFG3Target")+" FPS":"Check mode in Lossless Scaling")+"   /   Auto Scale "+(Auto(p)?"on":"off");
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
        if(remove){
            if(old==null)throw new IOException("No FrameDeck profile found.");
            old.Remove();return;
        }
        if(target<30||target>600)throw new IOException("Check your target refresh rate.");
        if(external){
            if(g.Blocked||g.Info.Protected||g.Incomplete||g.Deferred||g.OtherGenerator||g.AppId!=g.Info.Id||
               !String.Equals(exe,Router.RenderExe(g),StringComparison.OrdinalIgnoreCase))throw new IOException("Game identity or eligibility changed.");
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

class Fallback:Form {
    readonly Game game;
    NumericUpDown target;
    Label status,guide,action;
    Button save,remove;
    readonly Color mint=Color.FromArgb(140,246,192),ink=Color.FromArgb(16,21,29),dim=Color.FromArgb(196,210,227);
    Label Line(string text,int y,int h,Color color,float size=10,bool bold=false){
        var c=new Label{Text=text,ForeColor=color,UseMnemonic=false,AutoEllipsis=true,Font=new Font("Segoe UI",size,bold?FontStyle.Bold:FontStyle.Regular)};
        c.SetBounds(24,y,631,h);Controls.Add(c);return c;
    }
    Button ButtonAt(string text,int x,int width,EventHandler handler){
        var b=new Button{Text=text,FlatStyle=FlatStyle.Flat,BackColor=mint,ForeColor=ink,Font=new Font("Segoe UI",10,FontStyle.Bold)};
        b.SetBounds(x,426,width,41);b.Click+=handler;Controls.Add(b);return b;
    }
    public Fallback(Game g){
        game=g;Text="FrameDeck   /   Lossless Scaling";BackColor=ink;ForeColor=Color.White;
        ClientSize=new Size(680,492);FormBorderStyle=FormBorderStyle.FixedDialog;StartPosition=FormStartPosition.CenterParent;MaximizeBox=false;AutoScroll=true;
        Line("LSFG ADAPTIVE    /    EXTERNAL FALLBACK",18,26,mint,10,true);
        Line(g.Name,48,44,Color.White,18,true);
        status=Line("",100,45,mint,11,true);
        guide=Line("",148,81,Color.White,10.5f);
        Line("Auto Scale target",236,28,dim,10,true);
        target=new NumericUpDown{Minimum=30,Maximum=600,Value=Lossless.Nominal(Benchmark.Rate()),Font=new Font("Segoe UI",12),AccessibleName="LSFG target FPS"};
        target.SetBounds(180,232,99,35);Controls.Add(target);
        Line("FPS   ·   Change this for a different monitor.",236,33,dim).SetBounds(290,236,370,35);
        Line("Auto Scale activates when the game gains focus. Exit Lossless Scaling from the tray before saving. FrameDeck backs up settings.xml and adds a separate game profile. Restart Lossless Scaling afterward.",279,74,dim);
        action=Line("",354,70,Color.FromArgb(255,201,120));
        save=ButtonAt("Save Auto Scale",24,190,delegate{Change(false);});
        remove=ButtonAt("Remove profile",225,186,delegate{Change(true);});
        ButtonAt("Open Lossless Scaling",422,232,delegate{
            try{if(Lossless.Running("LosslessScaling"))action.Text="Already running. Open its tray icon to review settings.";
                else Process.Start("steam://rungameid/993090");}
            catch(Exception ex){action.Text=ex.Message;}
        });
        Reload();
    }
    void Reload(){
        save.Enabled=remove.Enabled=false;
        try{
            var ls=new Lossless(Lossless.FileName);
            status.Text=ls.Status(game);
            guide.Text="For permitted offline games, turn off other frame generation first. Use borderless or windowed mode. With Lossless Scaling running, focus the game and toggle with "+ls.Shortcut+". Check the FPS overlay.";
            remove.Enabled=ls.OwnedPath(game)!=null;
            if(game.HasEncore){guide.Text="Remove Encore in the library before enabling LSFG. This saves Encore in a backup. Do not run two frame generators together.";action.Text="Close the game and use Remove mod first.";return;}
            save.Enabled=game.Info.Eligible&&!game.Incomplete&&!game.Blocked&&(!Package.Managed(game)||game.CanChange);
            if(!save.Enabled&&remove.Enabled){action.Text="External profile detected. Change its target in Lossless Scaling, or use Remove profile here.";return;}
            action.Text=!save.Enabled?"Auto Scale unavailable. Check offline eligibility and mod status. Avoid protected games.":
                Package.Managed(game)&&game.Current>1?"Saving will switch the managed mod to Off with Undo. Turn off in-game FG too.":"No extra upscaling. The display rate is a target. Actual FPS can be lower.";
        }catch(Exception ex){action.Text=ex.Message;}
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
            game.Inspect();game.ReadProfile(new Lossless(Lossless.FileName));Reload();action.Text="Saved with backup. Open Lossless Scaling to load the new settings.";
        }catch(Exception ex){action.Text=ex.Message;}
    }
}
