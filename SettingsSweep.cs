using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

// One generation per inventory check. A hit can only defer another parse.
// Never cache an instruction to change a setting, a failure or a file body.
sealed class SettingsSweep {
    sealed class Entry {
        internal string Stamp;
        internal DateTime ReadAt;
        internal FgSetting State;
    }
    const int Limit=256;
    readonly Dictionary<string,Entry> entries=new Dictionary<string,Entry>();
    readonly string scope;
    readonly DateTime now;
    internal readonly bool Automatic;
    internal int Parsed,Reused;
    internal int Count {get{return entries.Count;}}
    internal string Summary {
        get{return Parsed+Reused==0?"":"Last DLSS FG check    ·    "+Reused+" results reused    ·    "+Parsed+" fresh checks";}
    }
    internal SettingsSweep(InstallWatch watch,string home,AutoInstall.Preference consent,DateTime time){
        now=time;
        Automatic=consent!=null&&consent.Full&&GameFrameSettings.Automatic(home,consent);
        if(!Automatic)return;
        var gpu=Hardware.Current;
        scope=TrialOutput.Digest(home,consent.Kind,consent.Zip,watch.Other.ToString(),
            String.Join("|",watch.Drives??new string[0]),gpu.Family.ToString(),gpu.Name,gpu.DriverKey);
    }
    internal void Forget(string key){entries.Remove(key);}
    internal FgSetting Observe(SettingsSweep previous,Game g,string home){
        if(!Automatic||!GameFrameSettings.RouteAvailable(g,Hardware.Current)||AutoInstall.GraphicsHeld(home,g))
            return FgSetting.Unchecked;
        if(entries.Count>=Limit){
            Parsed++;
            return GameFrameSettings.Observe(g,home);
        }
        var key=g.Install.Key;
        // A fresh collection drops entries for disabled, ambiguous, removed
        // and newly excluded installs without carrying any paths forward.
        string[] files;
        string before=Fingerprint(g,out files);
        Entry cached;
        if(before!=null&&previous!=null&&previous.entries.TryGetValue(key,out cached)&&cached.Stamp==before&&
            now>=cached.ReadAt&&now-cached.ReadAt<TimeSpan.FromMinutes(2)){
            entries[key]=cached;
            Reused++;
            return cached.State;
        }
        Parsed++;
        var state=GameFrameSettings.Observe(g,home,files);
        if(before!=null&&state!=FgSetting.Ready&&state!=FgSetting.Unchecked&&state!=FgSetting.WaitingFile){
            string[] ignored;
            if(before==Fingerprint(g,out ignored))
                entries[key]=new Entry{Stamp=before,ReadAt=now,State=state};
        }
        return state;
    }
    string Fingerprint(Game g,out string[] files){
        files=null;
        var values=new List<string>{scope,g.Install.Key,g.Name,g.Root,g.Dir,g.Exe,g.Plugin,g.HasEncore.ToString(),
            g.ListedTitle.ToString(),g.Launcher==null?null:g.Launcher.Store};
        try{
            if(g.AppId=="3669870"){
                var file=GameFrameSettings.ControlFile;
                Add(values,file);
                // CONTROL's FPS target is part of the backup file name.
                foreach(string backup in Directory.EnumerateFiles(Path.GetDirectoryName(file),Path.GetFileName(file)+".FrameDeck-DLSS-*.bak").Take(2))
                    Add(values,backup);
            }else{
                var backups=new List<string>();
                files=GraphicsSwitch.Inventory(g,backups);
                if(files.Length==0)return null;
                foreach(var file in files)Add(values,file);
                foreach(var backup in backups)Add(values,backup);
                foreach(var extra in GraphicsSwitch.Declarations(g,files)){
                    try{Add(values,extra);}
                    catch(FileNotFoundException){}
                    catch(DirectoryNotFoundException){}
                }
            }
            return TrialOutput.Digest(values.ToArray());
        }catch(IOException ex){
            if(Game.DiskFault(ex))throw;
        }catch(UnauthorizedAccessException){}
        // Metadata is optional. Use the complete normal reader if unavailable.
        files=null;return null;
    }
    static void Add(List<string> values,string path){
        values.Add(path);
        values.Add(Identity(path));
    }
    internal static string Identity(string path){
        var flags=File.GetAttributes(path);
        if((flags&(FileAttributes.Offline|FileAttributes.System|FileAttributes.ReparsePoint|FileAttributes.Directory))!=0)
            throw new IOException("Cannot reuse this observation.");
        Game.CheckPath(Path.GetDirectoryName(path));
        // Check sharing and permissions without reading any bytes. In particular
        // an exclusive lock must never be hidden by an unchanged timestamp.
        using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete,1)){
            Compare.FileId id;
            if(!Compare.GetFileInformationByHandle(stream.SafeFileHandle,out id))
                throw new IOException("Cannot identify the settings file.",Marshal.GetHRForLastWin32Error());
            return id.volume+"/"+id.indexHigh+"/"+id.indexLow+"/"+id.created+"/"+id.written+"/"+
                id.sizeHigh+"/"+id.sizeLow+"/"+id.attributes;
        }
    }
}

static partial class GraphicsSwitch {
    static readonly HashSet<string> liveSuffixes=new HashSet<string>(StringComparer.OrdinalIgnoreCase){
        "",".created",".inserted",".pending",".receipt"
    };
    // Discovery runs on every pass, including when a game's preferences do
    // not exist yet. Track associated backups while listing the same folders.
    internal static string[] Inventory(Game g,List<string> backups){
        var marker=".FrameDeck-DLSSFG-"+g.AppId+".bak";
        var files=Files(Folders(g),Int32.MaxValue,file=>{
            int index=file.LastIndexOf(marker,StringComparison.OrdinalIgnoreCase);
            if(index<0||!liveSuffixes.Contains(file.Substring(index+marker.Length)))return;
            if(backups.Count>=128)throw new IOException("Too many backup files for a quick settings check.");
            backups.Add(file);
        }).ToArray();
        var relevant=new HashSet<string>(files,StringComparer.OrdinalIgnoreCase);
        // An interrupted or rolled-back Engine.ini addition may leave only
        // its receipt beside GameUserSettings.ini.
        foreach(var file in files)if(Eq(Path.GetFileName(file),"GameUserSettings.ini"))
            relevant.Add(Path.Combine(Path.GetDirectoryName(file),"Engine.ini"));
        backups.RemoveAll(path=>!relevant.Contains(path.Substring(0,path.LastIndexOf(marker,StringComparison.OrdinalIgnoreCase))));
        return files;
    }
    internal static IEnumerable<string> Declarations(Game g,string[] files){
        if(g.AppId=="2909400"){
            yield return g.At("xinput1_3.dll");
            yield break;
        }
        foreach(var source in IniSources(g,files))yield return source;
        foreach(var source in files.SelectMany(file=>StructuredSources(g,file)).Distinct(StringComparer.OrdinalIgnoreCase))
            yield return source;
    }
    // A visible page checks only known names. Probe both sides of an
    // Unreal override even if Engine.ini has yet to be created. Never
    // walk a backup directory, or open an archived receipt.
    internal static IEnumerable<string> RelatedFiles(Game g,string file,string expected=null,string[] inputs=null){
        // A launcher may write another file first, or leave a stray profile.
        // Notice the real Rebirth pair even before either file is selected.
        if(g.AppId=="2909400"&&!String.IsNullOrEmpty(expected)&&Path.IsPathRooted(expected)&&!expected.StartsWith(@"\\")&&
            (String.IsNullOrEmpty(file)||!Eq(Path.GetDirectoryName(file),Path.GetDirectoryName(expected))||
             !Eq(Path.GetFileName(file),"GameUserSettings.ini")&&!Eq(Path.GetFileName(file),"Engine.ini"))){
            yield return expected;
            yield return Path.Combine(Path.GetDirectoryName(expected),"Engine.ini");
        }
        if(g.AppId=="3669870")yield break;
        var files=new List<string>();
        if(!String.IsNullOrEmpty(file)&&Path.IsPathRooted(file)){
            files.Add(file);
            string name=Path.GetFileName(file),dir=Path.GetDirectoryName(file);
            if(Eq(name,"GameUserSettings.ini")||Eq(name,"Engine.ini")){
                if(System.Text.RegularExpressions.Regex.IsMatch(dir,@"(?i)\\Saved\\Config\\Windows(?:NoEditor|Client)?$"))
                    files.Add(Path.Combine(dir,Eq(name,"Engine.ini")?"GameUserSettings.ini":"Engine.ini"));
            }
        }
        foreach(var path in files){
            if(path!=file)yield return path;
            string backup=Backup(new MatchFile{Path=path},g.AppId);
            foreach(var suffix in liveSuffixes)yield return backup+suffix;
        }
        // Secondary files affect conflicts and inference. Only the selected
        // preference and Unreal pair need active rollback records checked.
        if(inputs!=null)foreach(var path in inputs){
            if(files.Contains(path,StringComparer.OrdinalIgnoreCase))continue;
            files.Add(path);
            yield return path;
        }
        if(files.Count!=0)foreach(var source in Declarations(g,files.ToArray()))yield return source;
    }
}
