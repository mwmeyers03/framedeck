using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Diagnostics;

static class AutoNR {
    const string Opt="FrameDeck 7 / compare and keep NR / focused Encore F8";
    const string Backup="FrameDeck-before-keys.jsonc";
    static string Pref{get{return Path.Combine(RuntimeSet.Home,"nr-pilot.txt");}}
    public static bool Enabled{get;private set;}
    public static void Load(){Enabled=Quality.ReadOption(Pref)==Opt;}
    internal static bool Confirmed(){return Enabled&&Quality.ReadOption(Pref)==Opt;}
    internal static bool Authorized(){
        return Confirmed()&&Neural.Enrolled&&Neural.Enabled(RuntimeSet.Home)&&AutoInstall.Load(RuntimeSet.Home).AllowNeural;
    }
    public static void Enable(bool yes){
        Load();
        if(yes&&!Enabled){
            Directory.CreateDirectory(RuntimeSet.Home);Game.CheckPath(RuntimeSet.Home);
            using(var f=new FileStream(Pref,FileMode.CreateNew))using(var w=new StreamWriter(f))w.Write(Opt);
        }else if(!yes&&Enabled)File.Delete(Pref);
        Load();
    }
    static bool Uses(string input,string key,string except){
        foreach(Match m in Regex.Matches(input,"(?m)^\\s*\"(hotkey\\w+)\"\\s*:\\s*\"([^\"]*)\""))
            if(m.Groups[1].Value!=except&&m.Groups[2].Value.Split(',').Any(x=>x.Trim().Equals(key,StringComparison.OrdinalIgnoreCase)))return true;
        return false;
    }
    static bool Disabled(string input){return Regex.IsMatch(input,"\"disableKeybinds\"\\s*:\\s*true");}
    public static bool Bound(string input){
        return !Disabled(input)&&!Uses(input,"F8","hotkeyToggleNr")&&Neural.Setting(input,"hotkeyToggleNr","").Split(',').Any(k=>k.Trim()=="F8");
    }
    public static string Bind(string input){
        if(Disabled(input))throw new IOException("Encore shortcuts disabled. Keeping your settings.");
        if(!input.Contains("\"keyboardShortcuts\"")){
            if(!input.TrimStart().StartsWith("{")||input.Contains("\"hotkey"))throw new IOException("Custom shortcuts left intact.");
            return input.Insert(input.IndexOf('{')+1,"\r\n  \"keyboardShortcuts\": {\r\n    \"hotkeyOverlay\": \"F7, Ctrl+Alt+O\",\r\n    \"hotkeyToggleNr\": \"F8, Ctrl+Alt+N\"\r\n  },");
        }
        foreach(string action in new[]{"hotkeyOverlay","hotkeyToggleNr"}){
            string orig=action=="hotkeyOverlay"?"Ctrl+Alt+O":"Ctrl+Alt+N",key=action=="hotkeyOverlay"?"F7":"F8";
            if(Uses(input,key,action)||Neural.Setting(input,action,"")!=orig)continue;
            var pattern=new Regex("(?m)^(\\s*\""+action+"\"\\s*:\\s*\")"+Regex.Escape(orig)+"\"");
            if(pattern.Matches(input).Count==1)input=pattern.Replace(input,m=>m.Groups[1].Value+key+", "+orig+"\"");
        }
        if(!Bound(input))throw new IOException("Custom or conflicting F8 shortcut. Automatic NR paused.");
        return input;
    }
    internal static void Replace(Game g,string old,string next,string backup){
        if(next==old)return;
        string file=g.At(Neural.Config),part=file+"."+Guid.NewGuid().ToString("N");
        try{
            File.WriteAllText(part,next,new UTF8Encoding(false));
            g.Guard(true);
            if(Neural.Settings(g)!=old||Game.Exists(backup))throw new IOException("Encore settings changed. Nothing overwritten.");
            File.Replace(part,file,backup);
            if(Neural.Settings(g)!=next)throw new IOException("Check settings and the backup.");
        }finally{if(File.Exists(part))File.Delete(part);}
    }
    public static void Prepare(Game g){
        if(!Enabled||!Neural.CanAutomate(g)||!Neural.Managed(g)||!File.Exists(g.At(Neural.FileName)))return;
        if(File.Exists(g.At(Backup)))return;
        if(!Neural.Eligible(g))return;
        g.Guard(true);Encore.Verify(g);
        string input=Neural.Settings(g);
        Replace(g,input,Bind(input),g.At(Backup));
    }
    public static IEnumerable<string> Extras(Game g){
        if(File.Exists(g.At(Backup)))yield return Backup;
    }
    static string TrialPath(Game g){
        uint id;
        if(!uint.TryParse(g.AppId,out id))throw new IOException("Missing game ID.");
        return Path.Combine(RuntimeSet.Home,"Benchmarks","Pending-"+id+".txt");
    }
    public static bool? Pending(Game g){
        string p=TrialPath(g);
        if(!File.Exists(p))return null;
        Game.CheckPath(Path.GetDirectoryName(p));
        if(new FileInfo(p).Length>2048||(File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)throw new IOException("Check NR recovery file.");
        var lines=File.ReadAllLines(p);
        if(lines.Length!=2||!String.Equals(lines[0],g.Exe,StringComparison.OrdinalIgnoreCase)||!(lines[1]=="1"||lines[1]=="0"))
            throw new IOException("NR recovery belongs to another installation.");
        return lines[1]=="1";
    }
    public static void Begin(Game g,bool initial){
        string p=TrialPath(g);Directory.CreateDirectory(Path.GetDirectoryName(p));Game.CheckPath(Path.GetDirectoryName(p));
        using(var stream=new FileStream(p,FileMode.CreateNew))using(var w=new StreamWriter(stream)){
            w.WriteLine(g.Exe);w.WriteLine(initial?"1":"0");
        }
    }
    public static void Clear(Game g){if(Pending(g)!=null)File.Delete(TrialPath(g));}
    static readonly Regex nr=new Regex("(?m)^(\\s*\"nrEnabled\"\\s*:\\s*)(true|false)(?=\\s*[,}])");
    public static bool? Saved(string input){
        var matches=nr.Matches(input);
        if(matches.Count==0&&!input.Contains("\"nrEnabled\""))return false;
        return matches.Count==1?(bool?)(matches[0].Groups[2].Value=="true"):null;
    }
    public static string Change(string input,bool desired){
        var saved=Saved(input);
        if(saved==desired)return input;
        if(!saved.HasValue||!nr.IsMatch(input))throw new IOException("Cannot safely edit this NR setting.");
        return nr.Replace(input,m=>m.Groups[1].Value+(desired?"true":"false"));
    }
    public static bool Recover(Game g){
        if(!g.HasEncore||g.Deferred||!Neural.Managed(g))return false;
        var original=Pending(g);
        if(!original.HasValue||Lossless.Running(Path.GetFileNameWithoutExtension(g.Exe)))return false;
        g.Guard(true);Encore.Verify(g);
        string input=Neural.Settings(g);
        Replace(g,input,Change(input,original.Value),g.At("FrameDeck-NR-recovery-"+Guid.NewGuid().ToString("N")+".bak"));
        Clear(g);return true;
    }

    // Only the single, explicit F8 NR binding is automated. Never interpret arbitrary config strings as input.
    [StructLayout(LayoutKind.Explicit,Size=40)]
    struct Key {
        [FieldOffset(0)]public uint type;
        [FieldOffset(8)]public ushort code;
        [FieldOffset(12)]public uint flags;
    }
    [DllImport("user32.dll")]static extern uint SendInput(uint count,Key[] input,int size);
    [DllImport("user32.dll")]static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
    static bool Held(int code){return (GetAsyncKeyState(code)&0x8000)!=0;}
    public static bool Press(Game g,Live previous,bool from,string profile){
        if(!Enabled||!Neural.Enrolled||!Neural.CanAutomate(g)||!Neural.Managed(g)||!Neural.Eligible(g)||!File.Exists(g.At(Neural.FileName))||
            Lossless.Active(g)||AutoInstall.Held(RuntimeSet.Home,g))throw new IOException("Automatic NR unavailable for this profile.");
        Encore.Verify(g);
        string input=Neural.Settings(g);
        if(!Bound(input)||Saved(input)!=from)throw new IOException("Shortcut or NR setting changed.");
        var s=Live.Read(g);
        if(Compare.Mode(s)!=from||!s.Running(g)||s.process.id!=previous.process.id||s.process.startedAt!=previous.process.startedAt||
            profile==null||Compare.Profile(s,TrialOutput.Foreground(s))!=profile||!Authorized()||Compare.Focus(new[]{g})!=g)return false;
        IntPtr hwnd=GetForegroundWindow();uint pid;GetWindowThreadProcessId(hwnd,out pid);
        if(pid!=s.process.id||hwnd==IntPtr.Zero||new[]{0x10,0x11,0x12,0x5B,0x5C,0x77}.Any(Held)||hwnd!=GetForegroundWindow())return false;
        var down=new[]{new Key{type=1,code=0x77}};
        var up=new[]{new Key{type=1,code=0x77,flags=2}};
        if(SendInput(1,down,40)!=1)throw new IOException("Windows declined the NR shortcut.");
        try{System.Threading.Thread.Sleep(95);}
        finally{if(SendInput(1,up,40)!=1)SendInput(1,up,40);}
        return true;
    }
}
