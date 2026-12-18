using System;
using System.Linq;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;

// Astral Chain has a native Vulkan upscaler. Use only the production SR file.
// No proxy, Streamline, DLSS-G, registry edits or synthetic input.
static class Astral {
    internal const string Ini="astralchain.ini",Runtime="nvngx_dlss.dll",Backup=".FrameDeck-DLSS";
    static readonly string[] Keys={"upscaling","upscaling_quality"};
    static readonly string[] Values={"dlss","quality"};
    static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);
    static string Display(string ini){
        var sections=Regex.Matches(ini,@"(?im)^\[display\][ \t]*\r?\n(?:[^\[\r\n][^\r\n]*\r?\n|\r?\n|[^\[\r\n][^\r\n]*\z)*");
        if(sections.Count!=1)throw new IOException("Expected one display section.");
        return sections[0].Value;
    }
    static string Setting(string section,string name){
        var matches=Regex.Matches(section,@"(?im)^[ \t]*"+name+@"[ \t]*=[^\r\n]*");
        if(matches.Count>1)throw new IOException("Duplicate setting: "+name);
        return matches.Count==0?null:matches[0].Value;
    }
    internal static string Edit(string input,string original=null){
        string before=Display(input),after=before,source=original==null?null:Display(original);
        string nl=input.Contains("\r\n")?"\r\n":"\n";
        for(int i=0;i<Keys.Length;i++){
            string line=Setting(after,Keys[i]);
            string next=source==null?Keys[i]+" = "+Values[i]:Setting(source,Keys[i]);
            var pattern=@"(?im)^[ \t]*"+Keys[i]+@"[ \t]*=[^\r\n]*";
            if(next==null){after=Regex.Replace(after,pattern+@"(?:\r?\n|\z)","");continue;}
            if(line!=null)after=Regex.Replace(after,pattern,m=>next);
            else after+=(after.EndsWith("\n")?"":nl)+next+nl;
        }
        int start=input.IndexOf(before,StringComparison.Ordinal);
        return input.Substring(0,start)+after+input.Substring(start+before.Length);
    }
    static string Read(string file){
        if(!SteamInstall.Regular(file)||new FileInfo(file).Length>524288)throw new IOException("Cannot verify "+Path.GetFileName(file));
        return Utf8.GetString(File.ReadAllBytes(file));
    }
    static void Closed(Game g){
        if(!g.AstralGame||g.Dir==null||!String.Equals(g.Exe,g.Launcher.Exe,StringComparison.OrdinalIgnoreCase)||
            !String.Equals(g.Dir,Path.GetDirectoryName(g.Exe),StringComparison.OrdinalIgnoreCase)||!SteamInstall.Regular(g.Exe))
            throw new IOException("Review the Astral Chain installation.");
        Game.CheckPath(g.Dir);
        if(Lossless.Running("astralchain")||Lossless.Running("Astral Chain-Setup"))throw new IOException("Close Astral Chain and its installer first.");
    }
    static void Verify(string path){
        if(!SteamInstall.Regular(path)||RuntimeSet.Hash(path)!=RuntimeSet.ProductionHash(Runtime)||!NvidiaFile.Trusted(path))
            throw new IOException("The NVIDIA Super Resolution runtime could not be verified.");
    }
    static void Guard(Game g){
        Closed(g);
        if(g.Launcher.Release!="1.25.1"||g.Incomplete||g.Blocked||g.HasLoader(g.Dir)||Lossless.NewConflict(g,g.Exe)||
           !Game.X64(g.Exe,false)||Game.Exists(g.At(Runtime))||Game.Exists(g.At(Backup))||Game.Exists(g.At("nvngx_dlssg.dll"))||
           RecompSupport.Engine(g.Launcher.Id,g.Exe)!="native"||
           !Regex.IsMatch(Read(g.At(Ini)),@"(?im)^\s*frame_generation_method\s*=\s*fsr3\s*$"))
            throw new IOException("Requires the clean 1.25.1 installation with built-in FSR 3 generation.");
        Lossless.CheckConflict(g);
    }
    static void Write(string file,string text){
        using(var stream=new FileStream(file,FileMode.CreateNew))
        using(var output=new StreamWriter(stream,Utf8))output.Write(text);
    }
    internal static void Install(Game g,string sdk){
        if(!Hardware.Current.Dlss)throw new IOException("A single supported GeForce RTX adapter is required for DLSS.");
        g.Install.RequireCurrent(g);Guard(g);
        string folder=g.At(Backup),stage=g.At(".framedeck-"+Guid.NewGuid().ToString("N"));
        string original=Read(g.At(Ini)),updated=Edit(original);
        Directory.CreateDirectory(stage);Game.CheckPath(stage);
        try{
            using(var stream=File.OpenRead(sdk)){
                if(RuntimeSet.Hash(sdk)!=RuntimeSet.Digest)throw new IOException("NVIDIA package checksum mismatch.");
                using(var archive=new ZipArchive(stream,ZipArchiveMode.Read))
                    archive.GetEntry("bin/x64/"+Runtime).ExtractToFile(Path.Combine(stage,Runtime));
            }
            Verify(Path.Combine(stage,Runtime));
            Write(Path.Combine(stage,"updated.ini"),updated);
            Write(Path.Combine(stage,"receipt.txt"),RuntimeSet.Hash(g.At(Ini)));
            g.Install.RequireCurrent(g);Guard(g);
            if(original!=Read(g.At(Ini)))throw new IOException("Settings changed. Retry when the game is closed.");
            Directory.Move(stage,folder);
            string backup=Path.Combine(folder,"original.ini");
            try{
                File.Replace(Path.Combine(folder,"updated.ini"),g.At(Ini),backup);
                if(Read(backup)!=original||Read(g.At(Ini))!=updated)throw new IOException("Settings verification failed.");
                Closed(g);File.Move(Path.Combine(folder,Runtime),g.At(Runtime));
            }catch{
                if(File.Exists(backup)&&Read(g.At(Ini))==updated)File.Replace(backup,g.At(Ini),Path.Combine(folder,"rejected.ini"));
                Directory.Move(folder,g.At("FrameDeck-off-SR-"+Guid.NewGuid().ToString("N")));
                throw;
            }
        }finally{
            if(Directory.Exists(stage)){
                foreach(var n in new[]{Runtime,"updated.ini","receipt.txt"}){
                    string file=Path.Combine(stage,n);if(File.Exists(file))File.Delete(file);
                }
                if(!Directory.EnumerateFileSystemEntries(stage).Any())Directory.Delete(stage);
            }
        }
    }
    internal static string Restore(Game g){
        Closed(g);
        string folder=g.At(Backup);Game.CheckPath(folder);
        var old=Path.Combine(folder,"original.ini");
        if(Read(Path.Combine(folder,"receipt.txt"))!=RuntimeSet.Hash(old))throw new IOException("Backup checksum mismatch.");
        bool present=Game.Exists(g.At(Runtime));
        if(present)Verify(g.At(Runtime));
        string original=Read(old),current=Read(g.At(Ini));
        string restored=current==Edit(original)?original:Edit(current,original);
        string backup=g.At("FrameDeck-off-SR-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(backup);Game.CheckPath(backup);
        Write(Path.Combine(backup,"restore.ini"),restored);
        Closed(g);
        if(current!=Read(g.At(Ini)))throw new IOException("Settings changed during restore.");
        if(present)File.Move(g.At(Runtime),Path.Combine(backup,Runtime));
        try{
            File.Replace(Path.Combine(backup,"restore.ini"),g.At(Ini),Path.Combine(backup,"previous.ini"));
            Directory.Move(folder,Path.Combine(backup,"backup"));
        }catch{
            if(File.Exists(Path.Combine(backup,"previous.ini")))File.Replace(Path.Combine(backup,"previous.ini"),g.At(Ini),null);
            if(present)File.Move(Path.Combine(backup,Runtime),g.At(Runtime));
            throw;
        }
        return backup;
    }
}
