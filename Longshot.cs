using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

// Only the stable 4.1 default profile is qualified. Never change an existing
// plugin, a launcher receipt or a game archive. Install the loader last.
sealed class Longshot {
    const string Archive="004A22747FD00AA0EA906B5D9A6F2F7EF35578631B7F3849DA73CBA811CD1222";
    const string Mod="AE31D1D40AD47C017E7A61C94B40EE828475EBC544BF4A84711C70B7FA46DB7C";
    const string Overlay="[Overlay]\r\nFirstLaunchMenuShown=1\r\nToggleKey=135\r\n";
    const string Pref="RTX40MFG-UI.ini";
    const string Proxy="winmm.dll";
    const string Fg="frame_generation",By="frame_generation_by",Multiplier="frame_generation_multiplier";
    static readonly string[] Fields={Fg,By,Multiplier};
    static readonly string[][] Files={
        new[]{"7B6F23E7D6F3AD6292F9308D2B42CDC3D82AE4E9B2ABB55F230279D83BEDD43D","license.txt","LICENSE-NVIDIA-STREAMLINE.txt"},
        new[]{"3027F23CA5A46DD9CB8183FBD522983A86F64D7DAAC5982912BF9F214671F294","nvngx_dlss.license.txt","LICENSE-NVIDIA-DLSS-FG.txt"},
        new[]{"EBF83C07FB3B2939908C3795D887AFDE3161C89A28BA391724EFC784CE1BDABE","reflex.license.txt","LICENSE-NVIDIA-REFLEX.txt"},
        new[]{"2A77DC3E1C724B7EEA5755BE0AE7423752E79A2459FAE72181A9F00E3507E5D6","NvLowLatencyVk.dll","NvLowLatencyVk.dll"},
        new[]{"38EEA3B4209AFC455636EA372B5933D65FCC13BECEC6C84D101DCFC4D8648F75","sl.common.dll","sl.common.dll"},
        new[]{"3ED9538DF724993BEA8A050195A6A78B9C8C8A566D5B05ADE477AAB3C390E90F","sl.dlss_g.dll","sl.dlss_g.dll"},
        new[]{"B1D7395AEBD7B9722841D64DCF7433680020B6A8E421F851C16D5BA0C2182EDF","sl.interposer.dll","sl.interposer.dll"},
        new[]{"5698C38E722318681F215C9FE68E45B9BEDD51378ACC699D8EEE26E961E57770","sl.pcl.dll","sl.pcl.dll"},
        new[]{"443577E869352436FF7EC8F4D9C90418D3E95368436CE219261E0F4F07A38122","sl.reflex.dll","sl.reflex.dll"},
        new[]{"8D59D49B36410DD6B62FEF2503A5871D347415BD85D943FA0848563A95DD50C7","nvngx_dlssg.dll","nvngx_dlssg.dll"}
    };
    static readonly UTF8Encoding Utf=new UTF8Encoding(false,true);
    static readonly string Local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    static readonly string Root=Path.Combine(Local,"Longshot");
    internal static string Index {get{return Path.Combine(Local,@"LongshotLauncher\library.json");}}
    readonly string id,dir,settings,backup,profile;
    static string Read(string file){
        Game.CheckPath(Path.GetDirectoryName(file));
        if(!SteamInstall.Regular(file)||new FileInfo(file).Length>1024*1024)throw new IOException("Missing or invalid "+Path.GetFileName(file));
        return Utf.GetString(File.ReadAllBytes(file));
    }
    static string DefaultId(){
        var m=Regex.Matches(Read(Index),"\"default\"\\s*:\\s*\"([a-f0-9]{16})\"");
        if(m.Count!=1)throw new IOException("Default Longshot build not identified.");
        return m[0].Groups[1].Value;
    }
    internal Longshot(){
        id=DefaultId();
        dir=Path.Combine(Root,@"data\versions",id,@"builds\default");
        profile=Path.Combine(Root,@"data\profiles\default");
        settings=Path.Combine(profile,@"settings\settings.toml");
        backup=Path.Combine(RuntimeSet.Home,"Longshot-"+id);
    }
    string At(string file){return Path.Combine(dir,file);}
    string Saved(string file){return Path.Combine(backup,file);}
    internal bool Managed {get{return File.Exists(Saved("receipt.txt"));}}
    static bool Running(){return Lossless.Running("longshot-game")||Lossless.Running("Longshot");}
    static void Require(bool ok,string msg){if(!ok)throw new IOException(msg);}
    internal static string Change(string text,string original=null){
        // Preserve all unrelated keys, including controls and new graphics options.
        string nl=text.Contains("\r\n")?"\r\n":"\n";
        var lines=text.Split('\n').ToList();
        string section="[\"system/graphics\"]";
        Require(lines.Count(x=>x.Trim()==section)==1,"Unexpected graphics section.");
        int start=lines.FindIndex(x=>x.Trim()==section)+1;
        int end=lines.FindIndex(start,x=>x.TrimStart().StartsWith("["));
        if(end<0)end=lines.Count;
        var keys=new Dictionary<string,string>();
        for(int i=start;i<end;i++){
            var m=Regex.Match(lines[i],@"^\s*([a-z0-9_]+)\s*=\s*(.*?)\s*$");
            if(!m.Success){Require(lines[i].Trim()==""||lines[i].TrimStart().StartsWith("#"),"Unrecognized graphics option.");continue;}
            string key=m.Groups[1].Value;
            Require(!keys.ContainsKey(key),"Duplicate graphics option.");
            keys.Add(key,m.Groups[2].Value);
        }
        if(original==null){
            Require(keys.ContainsKey("dlss")&&keys["dlss"].StartsWith("\"nvidia-")&&keys["dlss"]!="\"nvidia-off\"","Select NVIDIA DLSS or DLAA first.");
            Require(!keys.ContainsKey("frame_rate_cap")&&!keys.ContainsKey("frame_generation_target")&&!keys.ContainsKey("dlss_fg_through"),"Custom timing or backend found. Preserving it.");
            Require(keys.ContainsKey(Fg)&&keys[Fg]=="\"auto\""&&keys.ContainsKey(By)&&keys[By]=="\"built-in-fg\""&&!keys.ContainsKey(Multiplier),"Existing generation preference preserved.");
        }
        if(original!=null&&(!keys.ContainsKey(Fg)||keys[Fg]!="\"fixed\""||!keys.ContainsKey(By)||keys[By]!="\"dlss-fg\""||
            !keys.ContainsKey(Multiplier)||keys[Multiplier]!="4"))return text; // user edit or crash reset
        string[] set=original==null?new[]{Fg+" = \"fixed\"",By+" = \"dlss-fg\"",Multiplier+" = 4"}:
            original.Split('\n').SkipWhile(x=>x.Trim()!=section).Skip(1).TakeWhile(x=>!x.TrimStart().StartsWith("[")).Where(x=>Fields.Any(k=>Regex.IsMatch(x,@"^\s*"+k+@"\s*="))).Select(x=>x.TrimEnd('\r')).ToArray();
        Require(set.Length==(original==null?3:2),"Original graphics backup needs review.");
        for(int i=end-1;i>=start;i--)if(Fields.Any(k=>Regex.IsMatch(lines[i],@"^\s*"+k+@"\s*=")))lines.RemoveAt(i);
        lines.InsertRange(start,set.Select(x=>x+nl.TrimEnd('\n')));
        return String.Join("\n",lines.ToArray());
    }
    static void MatchFile(string path,string hash){
        Require(SteamInstall.Regular(path)&&RuntimeSet.Hash(path)==hash,"File verification failed for "+Path.GetFileName(path));
    }
    string Source(string[] file){return Path.Combine(Root,@"cache\longshot-builder\runtimes",file[0].ToLowerInvariant()+"-"+file[1]);}
    void Identity(){
        Require(DefaultId()==id,"Longshot version changed.");
        Game.CheckPath(dir);Game.CheckPath(Path.GetDirectoryName(settings));
        Require(Regex.IsMatch(Read(At("longshot_version.txt")),@"(?m)^version=v4\.1\.0\s*$")&&
            SteamInstall.Regular(At("longshot-game.exe"))&&SteamInstall.Regular(At("longshot_vk.dll")),"Requires the default Longshot 4.1.0 build.");
    }
    internal void Check(string archive){
        Identity();
        Hardware.RequireLegacy();
        var screen=DisplayTarget.Primary(false);
        Require(screen.Known&&screen.Target==240,"This preset requires a 240 Hz primary display.");
        Require(!Managed&&!Directory.Exists(backup),"An existing trial or backup needs review.");
        string config=Read(Path.Combine(profile,"profile.json"));
        Require(Regex.IsMatch(config,"\"streamline\"\\s*:\\s*\"625db07d4bca5abc67d781c42af7e7fb0761f1b6\""),"No matching Streamline license receipt.");
        Require(new Game().LoaderName(dir)==null&&!Game.Exists(At(Pref))&&!Lossless.NewConflict(new Game{Root=dir},At("longshot-game.exe")),"An existing loader or configuration needs review.");
        Require(String.IsNullOrEmpty(Environment.GetEnvironmentVariable("RX_VK_DLSSG"))&&!Game.Exists(At("longshot_env.txt")),"Custom launch options found.");
        Game.CheckPath(At("ngx"));
        CheckExternal();
        MatchFile(At(@"ngx\nvngx_dlssg.dll"),Files.Last()[0]);
        MatchFile(At(@"ngx\nvngx_dlss.dll"),"D00B5B0AB29C3CA101B70C3A5ECB3A01B7EF33766A3383A28A18623083E6123E");
        foreach(var f in Files){
            MatchFile(Source(f),f[0]);
            Require(!Game.Exists(At(f[2])),"Existing runtime left unchanged.");
        }
        MatchFile(archive,Archive);
        Change(Read(settings));
    }
    void CheckExternal(){
        Lossless.CheckConflict(new Game{Name="Longshot",Root=dir,Exe=At("longshot-game.exe")});
    }
    void Safe(){
        Require(!Running(),"Longshot is still running. No changes allowed.");
        Identity();
    }
    internal void Install(string archive){
        Safe();Check(archive);
        var original=Read(settings);var next=Change(original);
        Directory.CreateDirectory(backup);Game.CheckPath(backup);
        File.Copy(settings,Saved("original.toml"));
        Require(Read(Saved("original.toml"))==original,"Backup mismatch.");
        File.WriteAllText(Saved("trial.toml"),next,Utf);
        using(var z=ZipFile.OpenRead(archive)){
            var item=z.Entries.Single();
            Require(item.FullName=="MFGUnlocker.dll"&&item.Length==15880704,"Unexpected mod archive.");
            item.ExtractToFile(Saved("trial.dll"));
        }
        MatchFile(Saved("trial.dll"),Mod);
        string marker=RuntimeSet.Hash(Saved("original.toml"))+" "+RuntimeSet.Hash(Saved("trial.toml"));
        File.WriteAllText(Saved("receipt.txt"),marker,Utf);
        var made=new List<string>();
        try{
            Safe();
            foreach(var f in Files){
                File.Copy(Source(f),At(f[2]));made.Add(f[2]);MatchFile(At(f[2]),f[0]);
            }
            using(var w=new StreamWriter(new FileStream(At(Pref),FileMode.CreateNew),Utf)){made.Add(Pref);w.Write(Overlay);}
            Safe();
            Require(Read(settings)==original,"Longshot settings changed during setup.");
            CheckExternal();Replace(next);
            File.Copy(Saved("trial.dll"),At(Proxy));made.Add(Proxy);
            MatchFile(At(Proxy),Mod);
            Require(Read(settings)==next,"Settings verification failed.");
            File.WriteAllText(Saved("installed.txt"),DateTime.UtcNow.ToString("o"));
        }catch{
            if(!Running()){
                foreach(var name in made.AsEnumerable().Reverse())if(File.Exists(At(name)))File.Move(At(name),Saved("failed-"+name));
                if(Read(settings)==next)Replace(original);
                File.Move(Saved("receipt.txt"),Saved("failed.txt"));
                Directory.Move(backup,backup+"-failed-"+Guid.NewGuid().ToString("N"));
            }
            throw;
        }
    }
    void Replace(string text){
        var tmp=settings+"."+Guid.NewGuid().ToString("N")+".tmp";
        File.WriteAllText(tmp,text,Utf);File.Replace(tmp,settings,null);
    }
    internal void Restore(){
        Safe();Game.CheckPath(backup);
        var original=Read(Saved("original.toml"));var trial=Read(Saved("trial.toml"));
        Require(Read(Saved("receipt.txt"))==RuntimeSet.Hash(Saved("original.toml"))+" "+RuntimeSet.Hash(Saved("trial.toml"))&&Change(original)==trial,"Backup mismatch.");
        if(Game.Exists(At(Proxy)))MatchFile(At(Proxy),Mod);
        foreach(var f in Files)if(Game.Exists(At(f[2])))MatchFile(At(f[2]),f[0]);
        bool ownedPref=Game.Exists(At(Pref))&&Read(At(Pref))==Overlay;
        var now=Read(settings);var target=now==trial?original:now==original?now:Change(now,original);
        string folder=Saved("restored-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        File.Copy(settings,Path.Combine(folder,"before-restore.toml"));
        Safe();
        Require(Read(settings)==now,"Longshot options changed. Retry after exit.");
        foreach(string name in (ownedPref?new[]{Proxy,Pref}:new[]{Proxy}).Concat(Files.Select(x=>x[2])))
            if(File.Exists(At(name)))File.Move(At(name),Path.Combine(folder,name));
        Safe();
        Require(Read(settings)==now,"Settings changed during restore. Backup retained.");
        if(now!=target)Replace(target);
        Require(Read(settings)==target,"Restore failed. Backup retained.");
        Directory.Move(backup,backup+"-restored-"+Guid.NewGuid().ToString("N"));
    }
    internal static string Evidence(string log){
        var m=Regex.Matches(log,@"(?i)\b(\d{1,8})\s+of\s+(?:the\s+last\s+)?(\d{1,8})\s+game presents with DLSS-G on\b");
        if(m.Count==0)return "No DLSS-G presentation counts in the launch log.";
        var sample=m[m.Count-1];
        int count=int.Parse(sample.Groups[1].Value),total=int.Parse(sample.Groups[2].Value);
        if(total<=0||count>total)return "No valid DLSS-G presentation counts.";
        return "Last log    ·    DLSS-G on for "+count+" of "+total+" game presents. Output FPS unmeasured.";
    }
    internal static string LastReport(){
        string log=Path.Combine(Local,@"LongshotLauncher\logs\last-launch.log");
        if(!SteamInstall.Regular(log))return "Waiting for a launch report.";
        Game.CheckPath(Path.GetDirectoryName(log));
        using(var file=new FileStream(log,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
            file.Position=Math.Max(0,file.Length-131072);
            var bytes=new byte[131072];int length=file.Read(bytes,0,bytes.Length);
            return Evidence(Encoding.UTF8.GetString(bytes,0,length));
        }
    }
    internal string Status(){
        Identity();
        string text=Read(settings);
        string state=Managed?File.Exists(Saved("installed.txt"))&&SteamInstall.Regular(At(Proxy))?"Experimental trial":"Incomplete trial · restore backup":Hardware.Current.Family==GpuFamily.RTX50?"Native DLSS FG candidate":"Longshot 4.1";
        bool fixed4=Regex.IsMatch(text,"(?m)^frame_generation = \"fixed\"\\s*$")&&Regex.IsMatch(text,@"(?m)^frame_generation_multiplier = 4\s*$");
        return state+"    ·    "+(text.Contains("frame_generation_by = \"dlss-fg\"")?"DLSS FG requested":text.Contains("frame_generation_by = \"built-in-fg\"")?"Built-in FG selected":"Check in-game provider")+
            (fixed4?"    ·    4× requested":"")+"    ·    "+(Running()?"Running":"Closed")+"\n"+LastReport();
    }
    const string CancelName=@"Local\FrameDeck.Longshot.Cancel";
    internal static bool Queued(bool cancel=false){
        EventWaitHandle request;
        if(!EventWaitHandle.TryOpenExisting(CancelName,out request))return false;
        using(request){if(cancel)request.Set();return true;}
    }
    internal static int Command(string[] args){
        try{
            if(args.Length==1&&args[0]=="--longshot-cancel")return Queued(true)?0:3;
            Hardware.Detect();var game=new Longshot();
            if(args.Length==1&&args[0]=="--longshot-status"){Console.WriteLine(game.Status());return 0;}
            if(args.Length==1&&args[0]=="--longshot-restore"){game.Restore();Console.WriteLine("Longshot restored.");return 0;}
            if(args.Length!=2||args[0]!="--longshot-check"&&args[0]!="--longshot-after-exit")return 2;
            string archive=Path.GetFullPath(args[1]);
            game.Check(archive);
            Console.WriteLine("Longshot preflight passed. "+game.Status());
            if(args[0]=="--longshot-check")return 0;
            bool first;
            using(var stop=new EventWaitHandle(false,EventResetMode.ManualReset,CancelName,out first)){
            Require(first,"A Longshot trial is already queued.");
            Console.WriteLine("Waiting for the game to close. Deadline 12 hours.");Console.Out.Flush();
            var deadline=Stopwatch.StartNew();
            while(Running()){
                if(deadline.Elapsed.TotalHours>=12)return 4;
                if(stop.WaitOne(4000))return 3;
            }
            if(stop.WaitOne(4000))return 3;
            Hardware.Detect();if(stop.WaitOne(0))return 3;
            game.Install(archive);Console.WriteLine("Backup and requested settings verified. "+game.Status());return 0;
            }
        }catch(Exception e){Console.WriteLine(e.Message);return 1;}
    }
}
