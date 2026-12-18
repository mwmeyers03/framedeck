using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Text.RegularExpressions;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using System.Drawing;
using System.Windows.Forms;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

// The renderer owns FG for both profiles. Never attach a second generator.
static class RendererFG {
    static string Local {get{return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);}}
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern uint GetFinalPathNameByHandle(SafeFileHandle handle,StringBuilder path,uint size,uint flags);
    internal static bool Shared {
        get{
            var root=Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string link=Path.Combine(root,"lichii");
            if(!Directory.Exists(link)||(File.GetAttributes(link)&FileAttributes.ReparsePoint)==0)return false;
            string eden=Path.Combine(root,"eden");
            Game.CheckPath(Path.Combine(eden,"config"));
            const string relative=@"config\qt-config.ini";
            using(var f=File.OpenRead(Path.Combine(link,relative))){
                var name=new StringBuilder(1024);
                uint count=GetFinalPathNameByHandle(f.SafeFileHandle,name,1024,0);
                if(count==0||count>=1024||!String.Equals(name.ToString(),@"\\?\"+Path.Combine(eden,relative),StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Unknown Lichii link target. No changes.");
            }
            return true;
        }
    }
    static string Lichii {get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),Shared?"eden":"lichii");}}
    static string Release {get{return Path.Combine(Local,@"AmericasLauncher\sources\vodka\target\release");}}
    static string FileFor(bool gta){return gta?Path.Combine(Local,@"larp\data\7952987A\settings.ini"):Path.Combine(Lichii,@"config\qt-config.ini");}
    internal static string Backup(bool gta){return Path.Combine(RuntimeSet.Home,gta?"before-vodka.ini":"before-lichii.ini");}
    static string Read(string path){
        Game.CheckPath(Path.GetDirectoryName(path));
        var file=new FileInfo(path);
        if(!file.Exists||file.Length>1048576||(file.Attributes&(FileAttributes.ReparsePoint|FileAttributes.Offline))!=0)
            throw new IOException("No recognized local settings file.");
        var content=new UTF8Encoding(false,true).GetString(File.ReadAllBytes(path));
        if(content.Contains('\0'))throw new IOException("Unsupported encoding.");
        return content;
    }
    static string Replace(string input,string section,string key,string value,string allowed){
        string which="";int found=0;
        var lines=input.Split('\n');
        for(int i=0;i<lines.Length;i++){
            string t=lines[i].TrimStart('\uFEFF').Trim();
            if(t.StartsWith("["))which=t;
            if(which!=section)continue;
            Match m=Regex.Match(lines[i],@"^([ \t]*"+Regex.Escape(key)+@"[ \t]*=[ \t]*)([^ \t\r\n]+)([ \t\r]*)$");
            if(!m.Success){
                if(Regex.IsMatch(t,@"^"+Regex.Escape(key)+@"\s*=",RegexOptions.IgnoreCase))throw new IOException("Ambiguous "+key+" entry.");
                continue;
            }
            if(!allowed.Split('|').Contains(m.Groups[2].Value))throw new IOException("Unknown "+key+" value.");
            lines[i]=m.Groups[1].Value+value+m.Groups[3].Value;found++;
        }
        if(found!=1)throw new IOException("Missing or duplicate "+key+".");
        return String.Join("\n",lines);
    }
    internal static string Tune(bool gta,string input){
        if(gta){
            input=Replace(input,"[picture]","upscaler","dlss","default|dlss");
            input=Replace(input,"[picture]","frame_generator","dlss","default|dlss");
            input=Replace(input,"[picture]","frame_rate","60","default|30|40|60");
            return Replace(input,"[picture]","frame_generation","4x","default|2x|3x|4x");
        }
        input=Replace(input,"[Renderer]","frame_gen","true","true|false");
        input=Replace(input,"[Renderer]","frame_gen_type","0","0|1|2|3");
        input=Replace(input,"[Renderer]","frame_gen_target_rate","240","0|60|90|120|144|165|180|240");
        foreach(string name in new[]{"frame_gen","frame_gen_type","frame_gen_target_rate"})
            input=Replace(input,"[Renderer]",name+@"\default","false","true|false");
        return input;
    }
    internal static string Undo(bool gta,string backup,string current){
        string configured=Tune(gta,backup);
        if(Tune(gta,current)!=current)throw new IOException("Frame generation settings changed. Kept your edits and backup.");
        // Qt rewrites unrelated keys when it exits. Merge only the settings we own.
        var old=backup.Split('\n');var next=configured.Split('\n');
        string section=gta?"[picture]":"[Renderer]";
        for(int i=0;i<old.Length;i++){
            if(old[i]==next[i])continue;
            var parts=old[i].Trim().Split('=');
            var expected=next[i].Trim().Split('=');
            current=Replace(current,section,parts[0].Trim(),parts[1].Trim(),expected[1].Trim());
        }
        return current;
    }
    internal static void Check(bool gta){
        if(gta){
            if(!File.Exists(Path.Combine(Release,"vodka.exe"))||!File.Exists(Path.Combine(Release,@"mfg\MFGUnlocker.dll"))||
               !File.Exists(Path.Combine(Release,@"streamline\sl.dlss_g.dll")))throw new IOException("Missing VODKA runtime files.");
            var s=ReadStatus();
            if(!s.appliedFrameGenerationOn||s.activeFrameGeneration!="dlss"||s.actualFramesPresented<2||s.wrapperNativeMaximumMultiplier<4||s.mode!="follow")
                throw new IOException("Need a working DLSS FG session in Follow mode with 4× capability.");
        }else{
            if(!File.Exists(Path.Combine(Lichii,@"lossless\Lossless.dll")))throw new IOException("Lichii has no LSFG runtime.");
            if(!Regex.IsMatch(Read(FileFor(false)),@"(?m)^backend=1\r*$"))throw new IOException("Lichii must be using Vulkan.");
        }
        if(File.Exists(Lossless.FileName)){
            var doc=System.Xml.Linq.XDocument.Parse(Read(Lossless.FileName).TrimStart('\uFEFF'));
            foreach(var p in doc.Descendants("Profile")){
                if(!String.Equals((string)p.Element("AutoScale"),"true",StringComparison.OrdinalIgnoreCase))continue;
                string path=(string)p.Element("Path")??"";
                if(path==""||path.IndexOf(gta?"vodka.exe":"lichii.exe",StringComparison.OrdinalIgnoreCase)>=0)
                    throw new IOException("External Auto Scale also matches. Avoid double generation.");
            }
        }
    }
    static void Closed(bool gta){
        if((gta?new[]{"AmericasLauncher","vodka","game_scarlett_master"}:new[]{"lichii","lichii-cmd","eden"}).Any(Lossless.Running))
            throw new IOException("Close the launcher and renderer first.");
    }
    public static string Apply(bool gta,bool restore){
        Closed(gta);
        string file=FileFor(gta),backup=Backup(gta),original=Read(file),next;
        if(restore){
            next=Undo(gta,Read(backup),original);
        }else{
            Check(gta);
            next=Tune(gta,original);
            if(original==next)return "Already configured.";
            Directory.CreateDirectory(RuntimeSet.Home);Game.CheckPath(RuntimeSet.Home);
            if(File.Exists(backup)){
                if(Undo(gta,Read(backup),next)!=original)throw new IOException("Existing backup preserved. Review frame generation settings.");
            }else{
                using(var f=new FileStream(backup,FileMode.CreateNew))using(var w=new StreamWriter(f,new UTF8Encoding(false)))w.Write(original);
                if(Read(backup)!=original)throw new IOException("Backup mismatch.");
            }
        }
        string tmp=file+"."+Guid.NewGuid().ToString("N");
        try{
            File.WriteAllText(tmp,next,new UTF8Encoding(false));
            Closed(gta);
            if(Read(file)!=original||Read(tmp)!=next)throw new IOException("Settings changed. Try again.");
            File.Replace(tmp,file,null);
            if(Read(file)!=next)throw new IOException("Readback mismatch. Backup preserved.");
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
        return restore?"Original FG settings restored.":"Verified settings. Launch normally to check actual generation.";
    }
    [DataContract] sealed class Status {
        [DataMember] public int pid {get;set;}
        [DataMember] public bool appliedFrameGenerationOn {get;set;}
        [DataMember] public string activeFrameGeneration {get;set;}
        [DataMember] public string mode {get;set;}
        [DataMember] public int actualFramesPresented {get;set;}
        [DataMember] public int wrapperNativeMaximumMultiplier {get;set;}
        [DataMember] public int appliedMultiplier {get;set;}
    }
    static string StatusPath {get{return Path.Combine(Release,"RTXMFG-Universal.status.json");}}
    static Status ReadStatus(){
        using(var data=new MemoryStream(Encoding.UTF8.GetBytes(Read(StatusPath))))
            return (Status)new DataContractJsonSerializer(typeof(Status)).ReadObject(data);
    }
    internal static string Activity(string text){
        var matches=Regex.Matches(text,@"(?im)Frame generation \(([^)\r\n]{1,85})\) (?:generating: (\d+) game FPS \+ (\d+) generated|(idle))");
        if(matches.Count==0)return "Waiting for a generation report.";
        var m=matches[matches.Count-1];
        if(m.Groups[4].Success)return "FG idle in the last sample.";
        return m.Groups[1].Value+"   /   "+m.Groups[2].Value+" real + "+m.Groups[3].Value+" generated FPS";
    }
    public static string Report(bool gta){
        string ignored;
        return Report(gta,out ignored);
    }
    internal static string Report(bool gta,out string session){
        session=null;
        try{
            string cfg=Read(FileFor(gta));
            string line=Tune(gta,cfg)==cfg?(gta?"DLSS FG 4× requested   /   60 FPS base cap":"Integrated LSFG requested   /   240 FPS target"):"Other settings active";
            if(gta){
                var s=ReadStatus();
                bool live=false;
                try{using(var p=Process.GetProcessById(s.pid)){
                    var stamp=File.GetLastWriteTimeUtc(StatusPath);
                    live=p.ProcessName.Equals("vodka",StringComparison.OrdinalIgnoreCase)&&stamp>=p.StartTime.ToUniversalTime()&&
                         DateTime.UtcNow-stamp<TimeSpan.FromSeconds(95)&&p.MainModule.FileName.Equals(Path.Combine(Release,"vodka.exe"),StringComparison.OrdinalIgnoreCase);
                }}catch{}
                if(live&&s.appliedFrameGenerationOn&&s.actualFramesPresented>1&&s.appliedMultiplier>1&&s.activeFrameGeneration=="dlss")
                    session="vodka-"+s.pid;
                return line+"\n"+(live?"Current session":"Previous session")+"   /   "+(s.appliedFrameGenerationOn?s.activeFrameGeneration+" "+s.appliedMultiplier+"×   /   "+s.actualFramesPresented+" presented per frame":"FG off");
            }
            string root=Path.Combine(Lichii,"log");Game.CheckPath(root);
            var log=new[]{"eden_log.txt","eden_log_2.txt"}.Select(n=>new FileInfo(Path.Combine(root,n)))
                .Where(f=>f.Exists&&(f.Attributes&(FileAttributes.ReparsePoint|FileAttributes.Offline))==0)
                .OrderByDescending(f=>f.LastWriteTimeUtc).FirstOrDefault();
            if(log==null)return line+"\nNo session log yet.";
            string activity,header;
            using(var stream=new FileStream(log.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                using(var reader=new StreamReader(stream)){
                    var first=new char[4096];header=new string(first,0,reader.ReadBlock(first,0,first.Length));
                    stream.Position=Math.Max(0,stream.Length-262144);reader.DiscardBufferedData();
                    activity=Activity(reader.ReadToEnd());
                }
            }
            bool current=false;
            foreach(var p in Process.GetProcessesByName("lichii"))using(p){
                if(header.Contains("Lichii Version:")&&log.LastWriteTimeUtc>=p.StartTime.ToUniversalTime()&&
                    (DateTime.UtcNow-log.LastWriteTimeUtc).Duration()<TimeSpan.FromSeconds(95)){
                    current=true;
                    if(Generating(activity))session="lichii-"+p.Id;
                }
            }
            return line+"\n"+(current?"Session   /   ":"Last log   /   ")+activity;
        }catch(Exception ex){session=null;return ex.Message;}
    }
    internal static bool Generating(string activity){
        return Regex.IsMatch(activity,@"^LSFG\b.+?  /   [1-9]\d* real \+ [1-9]\d* generated FPS$",RegexOptions.IgnoreCase);
    }
}

sealed class RendererMonitor {
    readonly string[] announced=new string[2];
    internal string Poll(bool gta){
        try{
            int i=gta?0:1;
            if(!File.Exists(RendererFG.Backup(gta)))return null;
            if(!Lossless.Running(gta?"vodka":"lichii")){announced[i]=null;return null;}
            string session;
            string report=RendererFG.Report(gta,out session);
            if(session==null||announced[i]==session)return null;
            announced[i]=session;
            return report.Split('\n').Last();
        }catch{return null;}
    }
}

sealed class RendererView : Form {
    readonly Timer timer=new Timer{Interval=5000};
    public RendererView(){
        Text="FrameDeck   /   Launcher frame generation";
        ClientSize=new Size(680,425);StartPosition=FormStartPosition.CenterParent;MaximizeBox=false;FormBorderStyle=FormBorderStyle.FixedDialog;
        BackColor=Color.FromArgb(16,21,29);ForeColor=Color.White;Font=new Font("Segoe UI",10);
        foreach(bool gta in new[]{true,false}){
            int y=gta?20:213;
            var label=new Label{Text=gta?"AMERICAS   /   VODKA":"LICHII   /   VULKAN",ForeColor=Color.FromArgb(140,246,192),AutoSize=true,Left=25,Top=y};
            Controls.Add(label);
            var status=new Label{Left=25,Top=y+32,Width=625,Height=57};Controls.Add(status);
            EventHandler show=delegate{status.Text=RendererFG.Report(gta);};timer.Tick+=show;show(null,null);
            foreach(bool undo in new[]{false,true}){
                var b=new Button{Text=undo?"Restore backup":"Configure FG",Left=undo?210:25,Top=y+97,Width=175,Height=38,BackColor=Color.FromArgb(28,36,48),FlatStyle=FlatStyle.Flat};
                b.Click+=delegate{try{
                    if(!gta&&RendererFG.Shared&&MessageBox.Show(this,"Lichii shares its global configuration with Eden. Apply this change to both?","Shared profile",MessageBoxButtons.OKCancel)!=DialogResult.OK)return;
                    MessageBox.Show(this,RendererFG.Apply(gta,undo));show(null,null);}catch(Exception ex){MessageBox.Show(this,ex.Message);}};
                Controls.Add(b);
            }
        }
        Controls.Add(new Label{Top=368,Left=25,Width=630,Height=50,Text="Close the corresponding app before changing settings. The status above comes from the renderer. A configured target does not confirm actual FPS."});
        timer.Start();
    }
    protected override void Dispose(bool disposing){if(disposing)timer.Dispose();base.Dispose(disposing);}
}
