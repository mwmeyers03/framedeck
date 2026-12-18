using System;
using System.Linq;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using System.Diagnostics;

// The archive is linked from Encore's 2.7.0 README. Payload pin from the NVIDIA-signed x64 release.
static class Neural {
    internal static bool Enrolled;
    internal const string FileName="nvngx_dlssnr.dll", Config="rtx-encore.jsonc";
    const string Backup="FrameDeck-before-NR.jsonc", Stamp="FrameDeck-NR.txt";
    const string Payload="2BC19BC09A7B89DD44F73E2AC0108FCC586E2154BDD0830F242F4F040E28789F";
    const string Zip="nvngx_dlssnr-310.9.16.zip", Digest="E59E782AC9236353859DF3C708BA48E58EE636FBE68827E1A0FE14BD14D399A9";
    const string Opt="FrameDeck / Neural setup 310.9.16 / Quiet start / RTX 30 preset K";
    static string Pref(string home){return Path.Combine(home,"neural-auto.txt");}
    public static bool Enabled(string home){
        try{return Quality.ReadOption(Pref(home))==Opt;}catch{return false;}
    }
    public static void Enroll(string home,bool value){
        Directory.CreateDirectory(home);Game.CheckPath(home);
        string file=Pref(home);
        if(File.Exists(file)){
            if(!Enabled(home))throw new IOException("Unexpected Neural setup preference.");
            if(!value)File.Delete(file);
        }else if(value)using(var f=new FileStream(file,FileMode.CreateNew))using(var w=new StreamWriter(f))w.Write(Opt);
    }
    static bool Valid(string file){
        return new FileInfo(file).Length==266424944&&RuntimeSet.Hash(file)==Payload;
    }
    public static string Acquire(string home,string localArchive){
        string dir=Path.Combine(home,"Packages","NR-310.9.16");
        Directory.CreateDirectory(dir);Game.CheckPath(dir);
        string cached=Path.Combine(dir,FileName);
        if(File.Exists(cached)){
            if(!Valid(cached))throw new IOException("NR cache mismatch. Check "+dir);
            return cached;
        }
        string part=cached+"."+Guid.NewGuid().ToString("N");
        try{
            if(localArchive==null){
                using(var client=new WebClient())client.DownloadFile("https://encore-dl.nometa.fr/"+Zip,part+".zip");
                localArchive=part+".zip";
            }
            if(RuntimeSet.Hash(localArchive)!=Digest)throw new IOException("Unrecognized Neural Rendering download.");
            using(var zip=ZipFile.OpenRead(localArchive)){
                var item=zip.GetEntry(FileName);
                if(item==null||item.Length!=266424944)throw new IOException("Unexpected NR package.");
                item.ExtractToFile(part);
            }
            if(!Valid(part))throw new IOException("NR runtime checksum mismatch.");
            File.Move(part,cached);return cached;
        }finally{
            if(File.Exists(part))File.Delete(part);
            if(File.Exists(part+".zip"))File.Delete(part+".zip");
        }
    }
    static string Source(Game g){
        if(g.Discovered)return g.SrFile;
        string rel=null;
        switch(g.AppId){
            case "2272250":rel=@"FMF2\Plugins\DLSS\Binaries\ThirdParty\Win64";break;
            case "1903340":rel=@"Sandfall\Plugins\NVIDIA\DLSS\Binaries\ThirdParty\Win64";break;
            case "2909400":rel=@"Engine\Plugins\DLSSSubset\Binaries\ThirdParty\Win64";break;
        }
        string file=Path.Combine(rel==null?g.Dir:Path.Combine(g.Root,rel),"nvngx_dlss.dll");
        if(!File.Exists(file))file=Path.Combine(g.Plugin,"nvngx_dlss.dll");
        if(!File.Exists(file))return null;
        Game.CheckPath(Path.GetDirectoryName(file));
        if((File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)return null;
        return file;
    }
    // Identity and scan results are available in memory. Check them before
    // opening any plugin, profile or settings file.
    static bool ReviewedProfile(Game g){
        return g!=null&&!g.BrowseOnly&&g.HasEncore&&!g.Deferred&&!g.Blocked&&!g.Incomplete&&g.Info.Eligible&&g.AppId==g.Info.Id&&
            g.Exe!=null&&g.Dir!=null&&g.Plugin!=null&&g.FoundSR&&
            g.Identified;
    }
    public static bool Eligible(Game g){
        return ReviewedProfile(g)&&Encore.Candidate(g)&&Source(g)!=null;
    }
    // Keep Eligible independent from pause state so manual restoration
    // and an explicit retest can still validate the installation.
    internal static bool CanAutomate(Game g){
        return ReviewedProfile(g)&&!g.TuningPaused;
    }
    // Edit only known properties of FrameDeck-created settings. Leave JSONC comments and custom keys intact.
    internal static string Set(string json,string key,string value,string section){
        var pattern=new Regex("(?m)^(\\s*\""+key+"\"\\s*:\\s*)(true|false|\"[a-zA-Z0-9_-]+\")(?=\\s*(?:[,}]|//[^\\r\\n]*\\r?\\n\\s*}))");
        int count=pattern.Matches(json).Count;
        if(count==1)return pattern.Replace(json,m=>m.Groups[1].Value+value);
        if(count!=0||json.Contains("\""+key+"\"")||json.Contains("\""+section+"\"")||!json.TrimStart().StartsWith("{"))
            throw new IOException("Custom settings detected. Check "+key+" in Encore.");
        return json.Insert(json.IndexOf('{')+1,"\r\n  \""+section+"\": {\r\n    \""+key+"\": "+value+"\r\n  },");
    }
    public static string Tune(string json,bool useK){
        json=Set(json,"showOverlay","false","overlay");
        json=Set(json,"menuFirstLaunchShown","true","menuState");
        if(useK&&!Regex.IsMatch(json,"\"dlssSrPreset\"\\s*:\\s*\"(?!game\"|default\"|k\")"))
            json=Set(json,"dlssSrPreset","\"k\"","dlssPresets");
        return json;
    }
    // The Ampere path is used by Encore only for DirectX 12 with model M or L.
    // Keep K as the baseline. Never force a model merely to use this optimization.
    internal static string Ampere(string config,Hardware gpu,Version sr){
        if(!gpu.Legacy||sr==null||sr.Major!=310||sr.Minor!=9||sr.Build!=16)return config;
        if(!config.Contains("\"dlssSuperResolution\"")){
            if(config.Contains("\"fastSuperResolution\"")||config.Contains("\"dlssRenderScale\""))return config;
            return Set(config,"fastSuperResolution","true,\r\n    \"dlssRenderScale\": \"game\"","dlssSuperResolution");
        }
        var section=Regex.Matches(config,"\"dlssSuperResolution\"\\s*:\\s*\\{([^{}]*)\\}");
        if(section.Count!=1||Regex.Matches(config,"\"fastSuperResolution\"").Count!=1||
            !section[0].Groups[1].Value.Contains("\"fastSuperResolution\""))return config;
        return Set(config,"fastSuperResolution","true","dlssSuperResolution");
    }
    internal static string Setting(string json,string key,string otherwise){
        var m=Regex.Match(json,"(?m)^\\s*\""+key+"\"\\s*:\\s*\"([^\"]*)\"");
        return m.Success?m.Groups[1].Value:otherwise;
    }
    internal static string Shortcuts(Game g,bool toggle){
        string input=Settings(g);
        if(Regex.IsMatch(input,"\"disableKeybinds\"\\s*:\\s*true"))return toggle?"Use the NR switch":"Hotkeys disabled in Encore";
        string nr=Setting(input,"hotkeyToggleNr","Ctrl+Alt+N").Split(',')[0];
        string overlay=Setting(input,"hotkeyOverlay","Ctrl+Alt+O").Split(',')[0];
        if(toggle)return nr==""?"Use the NR switch":"Press "+nr;
        return "Insert   Menu (default)     /     "+(overlay==""?"Menu":overlay)+"   Stats     /     "+(nr==""?"Menu":nr)+"   NR";
    }
    internal static string Settings(Game g){
        var info=new FileInfo(g.At(Config));
        Game.CheckPath(g.Dir);
        if(info.Length>1048576||(info.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("Unsupported settings.");
        return File.ReadAllText(info.FullName,new UTF8Encoding(false,true));
    }
    internal static bool Managed(Game g){return g!=null&&!g.Deferred&&g.Dir!=null&&File.Exists(g.At(Stamp));}
    public static IEnumerable<string> Extras(Game g){
        if(!Managed(g))yield break;
        var marker=new FileInfo(g.At(Stamp));
        if(marker.Length>128||(marker.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("Check NR marker.");
        string state=File.ReadAllText(marker.FullName);
        if(state==Payload&&File.Exists(g.At(FileName))&&Valid(g.At(FileName)))yield return FileName;
        if(File.Exists(g.At(Backup)))yield return Backup;
        foreach(var file in AutoNR.Extras(g))yield return file;
        yield return Stamp;
    }
    public static string Apply(Game g,string home,ref string cache){
        if(!CanAutomate(g)||!Eligible(g))return "Skipped";
        string file=g.At(FileName),cfg=g.At(Config),marker=g.At(Stamp),backup=g.At(Backup);
        bool installed=Managed(g),present=File.Exists(file);
        if(installed&&present)return "Already set up";
        g.Guard(true);Encore.Verify(g);
        if(Lossless.Active(g))throw new IOException("An LSFG rule also matches this game.");
        string old=Settings(g);
        if(!present&&Regex.IsMatch(old,"\"nrEnabled\"\\s*:\\s*true"))throw new IOException("Turn off NR before adding a missing runtime.");
        if(present&&!Valid(file))throw new IOException("Existing NR file preserved. Verify its version in Encore.");
        var source=Source(g);
        var v=FileVersionInfo.GetVersionInfo(source);
        bool useK=v.FileMajorPart==310&&v.FileMinorPart>=2;
        string next=installed?old:Tune(old,useK);
        if(!installed&&v.FileMajorPart==310&&v.FileMinorPart==9&&v.FileBuildPart==16&&NvidiaFile.Trusted(source))
            next=Ampere(next,Hardware.Current,new Version(v.FileMajorPart,v.FileMinorPart,v.FileBuildPart));
        if(!installed&&Game.Exists(backup))throw new IOException("Existing NR backup preserved.");
        if(!present&&cache==null)cache=Acquire(home,null);
        string temp=cfg+"."+Guid.NewGuid().ToString("N");
        bool added=false,edited=false;
        try{
            if(!present){
                File.Copy(cache,temp+".dll");
                if(!Valid(temp+".dll")||!NvidiaFile.Trusted(temp+".dll"))throw new IOException("NR copy failed verification.");
            }
            if(!installed)File.WriteAllText(temp,next,new UTF8Encoding(false));
            g.Guard(true);Encore.Verify(g);
            if(g.TuningPaused||AutoInstall.Held(home,g)||!Enabled(home)||!AutoInstall.Load(home).AllowNeural||
                Settings(g)!=old||Lossless.Active(g))throw new IOException("Settings changed. Rescan.");
            if(!present){File.Move(temp+".dll",file);added=true;}
            if(!installed){
                File.Replace(temp,cfg,backup);edited=true;
                if(Settings(g)!=next)throw new IOException("Could not verify settings.");
                using(var f=new FileStream(marker,FileMode.CreateNew))using(var w=new StreamWriter(f))w.Write(added?Payload:"existing");
            }
            return "NR file ready • SR "+Setting(next,"dlssSrPreset","game").ToUpperInvariant()+" • quiet start";
        }catch{
            if(edited&&Settings(g)==next)File.Replace(backup,cfg,null);
            if(added&&Valid(file))File.Delete(file);
            throw;
        }finally{
            if(File.Exists(temp))File.Delete(temp);
            if(File.Exists(temp+".dll"))File.Delete(temp+".dll");
        }
    }
    public static void Run(string home,IEnumerable<Game> games,List<string> warnings){
        if(!Hardware.Current.Legacy||!AutoInstall.Load(home).AllowNeural)return;
        if(!Enabled(home))return;
        string cache=null;
        foreach(var g in games.Where(ReviewedProfile)){
            try{
                if(g.TuningPaused||AutoInstall.Held(home,g))continue;
                g.NeuralStatus=Apply(g,home,ref cache);
                AutoNR.Prepare(g);
            }catch(Exception ex){
                if(Game.DiskFault(ex))throw;
                g.NeuralStatus=ex.Message;warnings.Add(g.Name+" • "+ex.Message);
                if(ex is WebException)break;
            }
        }
    }
}
