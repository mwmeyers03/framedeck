using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

// Installation and settings edits stay on the original 4.1 profile. A
// qualified update may launch with an existing receipt. Never change an existing
// plugin, a launcher receipt or a game archive. Install the loader last.
sealed partial class Longshot {
    const string Archive="004A22747FD00AA0EA906B5D9A6F2F7EF35578631B7F3849DA73CBA811CD1222";
    const string Mod="AE31D1D40AD47C017E7A61C94B40EE828475EBC544BF4A84711C70B7FA46DB7C";
    const string Overlay="[Overlay]\r\nFirstLaunchMenuShown=1\r\nToggleKey=135\r\n";
    const string Pref="RTX40MFG-UI.ini";
    const string CpuPacing=Overlay+"\r\n[Compatibility]\r\nRtx30FlipMetering=0\r\n";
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
    internal static string DataRoot {get{return Root;}}
    internal string RendererPath {get{return At("longshot-game.exe");}}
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
    static readonly string LayerFolder=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Longshot4x");
    internal static bool HasLayer {get{return File.Exists(Path.Combine(LayerFolder,"FrameDeckPresent.dll"));}}
    internal static string GraphicsSection(string text){
        var sections=Regex.Matches(text,@"(?m)^\s*\[""system/graphics""\]\s*$");
        if(sections.Count!=1)return "";
        var section=text.Substring(sections[0].Index+sections[0].Length);
        return Regex.Split(section,@"(?m)^[ \t]*\[")[0];
    }
    internal static bool FixedDlss(string text){
        var section=GraphicsSection(text);
        var keys=new Dictionary<string,string>();
        foreach(string raw in section.Split('\n')){
            var line=raw.Trim();
            if(line.Length==0||line.StartsWith("#"))continue;
            var m=Regex.Match(line,@"^([a-z0-9_]+)\s*=\s*(.+)$");
            if(!m.Success||keys.ContainsKey(m.Groups[1].Value))return false;
            keys.Add(m.Groups[1].Value,m.Groups[2].Value);
        }
        // Longshot omits its default DLSS FG provider when it saves the graphics menu.
        return keys.ContainsKey(Fg)&&keys[Fg]=="\"fixed\""&&keys.ContainsKey(Multiplier)&&keys[Multiplier]=="4"&&
            (!keys.ContainsKey(By)||keys[By]=="\"dlss-fg\"")&&!keys.ContainsKey("dlss_fg_through")&&
            keys.ContainsKey("dlss")&&Regex.IsMatch(keys["dlss"],"^\"nvidia-(dlaa|quality|balanced|performance|ultra-performance)\"$");
    }
    internal static string LauncherPath {get{return Path.Combine(Local,@"Programs\LongshotLauncher\LongshotLauncher.exe");}}
    internal static string NormalArguments(bool window,bool needsReview){
        return window||needsReview?"":"--play";
    }
    internal static bool TrialPresent(string marker,string proxy){
        return SteamInstall.Regular(marker)&&SteamInstall.Regular(proxy);
    }
    internal static bool PlaySupported(string version,bool managed,bool layer,Hardware gpu){
        if(version!="4.1.0"&&version!="4.2.0")return false;
        if(managed&&layer)return gpu.Name=="NVIDIA GeForce RTX 3080";
        return version=="4.1.0"&&(!managed||gpu.Legacy);
    }
    // Fast check for the dashboard and search. Play4x still verifies every
    // pinned file, the receipt, settings and competing profiles at launch.
    string PlayIssue(string version,string text){
        bool managed=Managed,layer=HasLayer;
        if(managed&&!TrialPresent(Saved("installed.txt"),At(Proxy)))
            return "Incomplete DLSS FG trial. Use Open Launcher to review the installation.";
        if(!managed&&Game.Exists(At(Proxy)))return "Unverified loader. Use Open Launcher to review the installation.";
        if(!PlaySupported(version,managed,layer,Hardware.Current)&&!CarryPlayable(version,managed,layer,Hardware.Current))
            return "Review the GPU and 4× layer before playing. Open Launcher is available.";
        if(managed&&layer){
            if(!SteamInstall.Regular(Path.Combine(LayerFolder,"FrameDeck.json"))||
               !SteamInstall.Regular(Path.Combine(LayerFolder,"FrameDeckPresent.dll")))
                return "Incomplete 4× layer. Use Open Launcher to review the installation.";
            if(!FixedDlss(text))return "Use Open Launcher to select DLAA or DLSS, Streamline and fixed 4× DLSS FG.";
        }
        return "";
    }
    internal static bool CanOfferPlay(){
        try{
            if(Queued()||Running()||!SteamInstall.Regular(LauncherPath))return false;
            var game=new Longshot();
            string version=game.Identity(true);
            return game.PlayIssue(version,Read(game.settings))=="";
        }catch(IOException){return false;}catch(UnauthorizedAccessException){return false;}catch(DecoderFallbackException){return false;}
    }
    const string CarryHold="longshot-carryover.pause",CarryChoice="Pause managed Longshot carryover v1";
    internal static bool CarryEnabled(string home){
        try{Game.CheckPath(home);File.GetAttributes(Path.Combine(home,CarryHold));return false;}
        catch(FileNotFoundException){return true;}
        catch(Exception ex){if(Game.DiskFault(ex))throw;return false;}
    }
    internal static void SetCarry(string home,bool enable){
        if(enable&&!ScalingApp.Enabled(home,CarryHold,CarryChoice))throw new IOException("Check the Longshot carryover hold file.");
        ScalingApp.Set(home,!enable,CarryHold,CarryChoice);
    }
    internal static string TryCarry(string home,Func<bool> idle){
        if(!HasLayer||!CarryEnabled(home)||!AutoInstall.Full(home)||InstallWatch.Load(home)==null||
            Running()||Queued()||Lossless.Running("LongshotLauncher"))return "";
        return CheckCarryover(home,()=>CarryEnabled(home)&&AutoInstall.Full(home)&&InstallWatch.Load(home)!=null&&
            !Running()&&!Queued()&&!Lossless.Running("LongshotLauncher")&&!Lossless.ActiveProfileRunning()&&idle());
    }
    internal bool Carried {get{return Present(Saved(CarryRecord));}}
    internal static string Launch(bool window,out string renderer){
        renderer=null;
        Require(!Queued(),"A Longshot change is still pending.");
        Require(window||!Running(),"Longshot is already running.");
        string reason=null;
        try{
            TryCarry(RuntimeSet.Home,()=>!Running()&&!Queued());
            var game=new Longshot();
            renderer=game.RendererPath;
            if(game.Managed){
                Require(Hardware.Current.Legacy,"Review the installed mod after the GPU change.");
                if(HasLayer){
                    bool alreadyOpen=Lossless.Running("LongshotLauncher");
                    game.Play4x(false,window);
                    if(alreadyOpen)return "Longshot Launcher was already open. It keeps its original launch environment. Check the live multiplier.";
                    return window?"Opening Longshot Launcher with 4× support. Press Play there.":"Launching with 4× support. Check output during gameplay.";
                }
                game.Installed();
            }else{
                Game.CheckPath(game.dir);
                Require(!Game.Exists(game.At(Proxy)),"Unverified Longshot loader. Review the game files.");
            }
        }catch(IOException ex){
            if(Game.DiskFault(ex))throw;
            reason=ex.Message;
        }
        // Keep the normal launcher usable after an update, without passing the Vulkan environment.
        Game.CheckPath(Path.GetDirectoryName(LauncherPath));
        Require(SteamInstall.Regular(LauncherPath),"Longshot Launcher not found.");
        Require(window||!Running(),"Longshot is already running.");
        Require(!Queued(),"A Longshot change is still pending.");
        using(var p=Process.Start(new ProcessStartInfo(LauncherPath,NormalArguments(window,reason!=null)){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(LauncherPath)}))
            Require(p!=null,"Could not start Longshot Launcher.");
        return reason==null?"Opening Longshot normally.":"Launcher only. "+reason;
    }
    internal void Play4x(bool checkOnly,bool launcherWindow=false){
        string version=Installed(false,true);
        Require(Hardware.Current.Name=="NVIDIA GeForce RTX 3080","This Vulkan fix was tested on the desktop RTX 3080 only.");
        Require(FixedDlss(Read(settings)),"Select DLAA or DLSS, Streamline and fixed 4× DLSS FG first. Settings were preserved.");
        Game.CheckPath(LayerFolder);
        Require(LayerFolder.IndexOf(';')<0&&Directory.GetFiles(LayerFolder,"*.json").Length==1,"Unexpected Vulkan layer folder.");
        MatchFile(Path.Combine(LayerFolder,"FrameDeck.json"),"A6F95E1A29D51CBCB6BC6026A8A968614CD0012D7AB5B76F05ECE49B4750D44A");
        MatchFile(Path.Combine(LayerFolder,"FrameDeckPresent.dll"),"B678384355939DA3047FAC447181BE86B1FAFEA6D86EF508F979BDC2C3E9F0A7");
        MatchFile(At("longshot-game.exe"),LaunchRendererHash(version));
        string launcher=LauncherPath;
        Game.CheckPath(Path.GetDirectoryName(launcher));
        // The launcher updates independently. The layer is scoped to the verified renderer.
        Require(SteamInstall.Regular(launcher),"Install Longshot Launcher first.");
        var info=new ProcessStartInfo(launcher,launcherWindow?"":"--play"){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(launcher)};
        RendererFG.PacingEnvironment(info.EnvironmentVariables,At("longshot-game.exe"),LayerFolder);
        if(checkOnly)return;
        Require(!Queued(),"Wait for the queued change to finish.");
        Require(launcherWindow||!Running(),"Longshot is already running.");
        Require(Identity(true)==version&&FixedDlss(Read(settings)),"Longshot or its graphics profile changed before launch.");
        using(var p=Process.Start(info))Require(p!=null,"Could not start Longshot Launcher.");
    }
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
        if(original!=null&&(!keys.ContainsKey(Fg)||keys[Fg]!="\"fixed\""||
            (keys.ContainsKey(By)?keys[By]!="\"dlss-fg\"":!FixedDlss(text))||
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
    internal static string RendererHash(string version){
        if(version=="4.1.0")return "5C4EC3B19B363E708E2E32FEB89FE6F18AF39D757781EFD8BB05D9AAB6C701E3";
        if(version=="4.2.0")return "04DA2DD7E98CA46B70A5EDC6BD75E7053FA72E223E55E866568F48F85F415378";
        throw new IOException("Unrecognized Longshot renderer. Existing settings preserved.");
    }
    internal static string VersionFor(string text,bool managedRead){
        var versions=Regex.Matches(text,@"(?m)^[ \t]*version[ \t]*=([^\r\n]*)");
        Require(versions.Count==1,"Unexpected Longshot version metadata.");
        string tag=versions[0].Groups[1].Value.Trim();
        Require(tag=="v4.1.0"||managedRead&&tag=="v4.2.0",
            "Requires Longshot 4.1.0 for profile edits, or the managed 4.2.0 build for play and status.");
        return tag.Substring(1);
    }
    string Identity(bool launchOrStatus=false){
        Require(DefaultId()==id,"Longshot version changed.");
        Game.CheckPath(dir);Game.CheckPath(Path.GetDirectoryName(settings));
        string version=ManagedVersion(launchOrStatus);
        Require(SteamInstall.Regular(At("longshot-game.exe"))&&SteamInstall.Regular(At("longshot_vk.dll")),"Missing the default Longshot renderer.");
        return version;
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
        if(RestoreCarried())return;
        Safe();Game.CheckPath(backup);
        var original=Read(Saved("original.toml"));var trial=Read(Saved("trial.toml"));
        Require(Read(Saved("receipt.txt"))==RuntimeSet.Hash(Saved("original.toml"))+" "+RuntimeSet.Hash(Saved("trial.toml"))&&Change(original)==trial,"Backup mismatch.");
        if(Game.Exists(At(Proxy)))MatchFile(At(Proxy),Mod);
        foreach(var f in Files)if(Game.Exists(At(f[2])))MatchFile(At(f[2]),f[0]);
        string prefs=Game.Exists(At(Pref))?Read(At(Pref)):"";
        bool ownedPref=prefs==Overlay||(prefs==CpuPacing&&SteamInstall.Regular(Saved("before-pacing.ini"))&&Read(Saved("before-pacing.ini"))==Overlay);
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
    internal static string RepairText(string text){
        var lines=text.Split('\n').ToList();
        const string section="[\"system/graphics\"]";
        Require(lines.Count(x=>x.Trim()==section)==1,"Unexpected graphics section.");
        int start=lines.FindIndex(x=>x.Trim()==section)+1;
        int end=lines.FindIndex(start,x=>x.TrimStart().StartsWith("["));
        if(end<0)end=lines.Count;
        int through=-1,provider=-1,mode=-1,mult=-1;
        var keys=new HashSet<string>();
        for(int i=start;i<end;i++){
            string line=lines[i].Trim();
            if(line.Length==0||line.StartsWith("#"))continue;
            var m=Regex.Match(line,@"^([a-z0-9_]+)\s*=\s*(.+)$");
            Require(m.Success&&keys.Add(m.Groups[1].Value),"Unknown or duplicate graphics option.");
            var value=m.Groups[2].Value;
            switch(m.Groups[1].Value){
                case "dlss":Require(value.StartsWith("\"nvidia-")&&value!="\"nvidia-off\"","Select DLSS or DLAA first.");break;
                case "dlss_fg_through":Require(value=="\"ngx\"","NGX override no longer present.");through=i;break;
                case By:Require(value=="\"built-in-fg\""||value=="\"dlss-fg\"","Custom provider preserved.");provider=i;break;
                case Fg:Require(value=="\"fixed\""||value=="\"auto\"","Generation disabled. Review first.");mode=i;break;
                case Multiplier:Require(value=="4","Custom multiplier preserved.");mult=i;break;
                case "frame_rate_cap":case "frame_generation_target":throw new IOException("Custom target preserved.");
            }
        }
        Require(mode>=0&&through>=0&&mult>=0&&keys.Contains("dlss"),"No matching NGX trial to repair.");
        string cr=lines[mode].EndsWith("\r")?"\r":"";
        lines[mode]=Fg+" = \"fixed\""+cr;
        if(provider>=0)lines[provider]=By+" = \"dlss-fg\""+cr;
        if(provider<0)lines[through]=By+" = \"dlss-fg\""+cr;
        else lines.RemoveAt(through); // The installed build's default is Streamline.
        return String.Join("\n",lines.ToArray());
    }
    string Installed(bool restoring=false,bool launch=false){
        string version=Identity(launch);
        if(!restoring)Hardware.RequireLegacy();
        Require(Managed&&SteamInstall.Regular(Saved("installed.txt")),"No installed trial.");
        Require(Read(Saved("receipt.txt"))==RuntimeSet.Hash(Saved("original.toml"))+" "+RuntimeSet.Hash(Saved("trial.toml")),"Unexpected backup.");
        MatchFile(At(Proxy),Mod);
        foreach(var f in Files)MatchFile(At(f[2]),f[0]);
        CheckExternal();
        return version;
    }
    internal static string PacingText(string text,bool undo){
        Require(text==(undo?CpuPacing:Overlay),"Unexpected or custom mod preferences preserved.");
        return undo?Overlay:CpuPacing;
    }
    internal void Pacing(bool checkOnly,bool undo){
        Installed(undo);
        var path=At(Pref);string current=Read(path),target=PacingText(current,undo);
        string original=Saved("before-pacing.ini");
        if(undo||Game.Exists(original))Require(Read(original)==Overlay,"Original pacing backup missing or changed.");
        if(!undo){
            string profileText=Read(settings);
            Require(profileText.Contains("frame_generation = \"fixed\"")&&Regex.IsMatch(profileText,@"(?m)^frame_generation_multiplier = 4\s*$")&&
                !profileText.Contains("dlss_fg_through")&&!profileText.Contains("frame_rate_cap")&&
                (!profileText.Contains(By)||profileText.Contains("frame_generation_by = \"dlss-fg\"")),"Expected the fixed Streamline trial. Existing graphics options preserved.");
        }
        if(checkOnly)return;
        Safe();
        if(!Game.Exists(original))File.Copy(path,original);
        Require(Read(original)==Overlay,"Could not verify the original pacing backup.");
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        File.WriteAllText(temp,target,Utf);
        Safe();
        Require(Read(path)==current,"Mod preferences changed.");
        File.Replace(temp,path,null);
        Require(Read(path)==target,"Could not verify the pacing change.");
    }
    internal void Repair(bool checkOnly){
        Installed();
        var current=Read(settings);var target=RepairText(current);
        if(checkOnly)return;
        Safe();
        string snapshot=Saved("before-ngx-repair-"+Guid.NewGuid().ToString("N")+".toml");
        File.Copy(settings,snapshot);
        Require(Read(snapshot)==current&&Read(settings)==current,"Settings changed. Backup retained.");
        Safe();Replace(target);
        Require(Read(settings)==target,"Could not verify the repaired profile.");
    }
    internal static string Evidence(string log){
        // Only describe observed game presents. A requested multiplier never measures output FPS.
        var flags=Regex.Matches(log,@"(?i)Streamline DLSS Frame Generation: (on|off)\b|DLSS Frame Gen \(NGX\): the feature was not made|DLSS FG does not make frames now");
        var counts=Regex.Matches(log,@"(?i)\b(?:(?<on>\d{1,8}) of (?:the last )?(?<total>\d{1,8}) game presents|of the last (?<total>\d{1,8}) game presents (?<on>\d{1,8})) with DLSS-G on\b");
        var rate=Regex.Matches(log,@"vi: \d+ frames presented \((\d{1,3}(?:\.\d{1,2})?) fps over");
        string fps=rate.Count==0?"":"   ·   "+rate[rate.Count-1].Groups[1].Value+" base FPS";
        if(flags.Count>0){
            var last=flags[flags.Count-1];
            if(last.Value.Contains("NGX"))return "NGX failed to create DLSS FG.";
            if(last.Value.Contains("does not make"))return "DLSS FG inactive. Check the selected backend.";
            if(last.Groups[1].Value=="off")return "Streamline FG paused or off"+fps;
            if(counts.Count==0||last.Index>counts[counts.Count-1].Index)return "Streamline on, waiting for game presents"+fps;
        }
        if(counts.Count==0)return "No DLSS-G presentation counts yet"+fps;
        var sample=counts[counts.Count-1];
        int count=int.Parse(sample.Groups["on"].Value),total=int.Parse(sample.Groups["total"].Value);
        if(total<=0||count>total)return "No valid DLSS-G presentation counts.";
        return "DLSS-G on for "+count+" of "+total+" game presents"+fps;
    }
    internal bool MatchesRenderer(string path){
        return String.Equals(path,RendererPath,StringComparison.OrdinalIgnoreCase);
    }
    internal const string CounterHelp="Automatic Longshot counters need a supported managed RTX 30 setup. Use Sessions → Compare CSV for a local recording.";
    internal string SessionMeasurement(int pid,long birth,out PerformancePoint point,out RendererFG.CounterReading reading,out bool available){
        available=false;
        point=null;
        reading=default(RendererFG.CounterReading);
        if(!Hardware.Current.Legacy||!Managed)return "";
        string version=Identity(true);
        if(!TrialPresent(Saved("installed.txt"),At(Proxy)))return "";
        available=true;
        string path=At("RTXMFG-Universal.status.json");
        if(!SteamInstall.Regular(path))return "";
        var status=RendererFG.ReadStatus(path);
        var now=DateTime.UtcNow;
        DateTime sampled;
        if(!RendererFG.SampleTime(status,birth,now,out sampled))return "";
        var profile=Read(settings);
        var line=RendererFG.DescribeCounter(status,pid,birth,now,false,FixedDlss(profile),out reading);
        if(reading.Comparable){
            var exe=new FileInfo(At("longshot-game.exe"));
            var key=TrialOutput.Digest(id,version,exe.Length.ToString(),exe.LastWriteTimeUtc.Ticks.ToString());
            point=PerformancePoint.LongshotPoint(status,pid,birth,now,key,GraphicsSection(profile),Hardware.Current,DisplayTarget.Foreground(pid));
        }
        return line;
    }
    string RecentSample(bool requested4){
        var path=At("RTXMFG-Universal.status.json");
        if(!SteamInstall.Regular(path))return "";
        try{
            var s=RendererFG.ReadStatus(path);
            if(s==null||s.pid<=0)return "";
            using(var proc=Process.GetProcessById(s.pid)){
                if(!String.Equals(proc.MainModule.FileName,At("longshot-game.exe"),StringComparison.OrdinalIgnoreCase))return "";
                bool measured;return RendererFG.Measurement(s,proc.Id,proc.StartTime.ToFileTimeUtc(),DateTime.UtcNow,false,requested4,out measured);
            }
        }catch(Exception ex){if(Game.DiskFault(ex))throw;return "";}
    }
    string LastReport(){
        string log=At(@"diagnostics\logs\longshot_log.txt");
        if(!SteamInstall.Regular(log))log=Path.Combine(Local,@"LongshotLauncher\logs\last-launch.log");
        if(!SteamInstall.Regular(log))return "Waiting for a launch report.";
        Game.CheckPath(Path.GetDirectoryName(log));
        using(var file=new FileStream(log,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
            int size=(int)Math.Min(file.Length,262144);
            file.Position=file.Length-size;
            var bytes=new byte[size];int length=file.Read(bytes,0,size);
            return "Last log   ·   "+Evidence(Encoding.UTF8.GetString(bytes,0,length));
        }
    }
    internal bool HasNgxOverride {get;private set;}
    internal bool Open {get;private set;}
    internal bool CanEdit {get;private set;}
    internal bool CanPlay {get;private set;}
    internal string Status(){
        string version=Identity(true);
        CanEdit=version=="4.1.0";
        string text=Read(settings);
        string issue=PlayIssue(version,text);
        CanPlay=issue=="";
        Open=Running();
        if(Managed&&!Hardware.Current.Legacy)return "Review the installed RTX 30 mod before playing. Press F5 to refresh GPU detection.";
        HasNgxOverride=Regex.IsMatch(text,"(?m)^dlss_fg_through = \"ngx\"\\s*$");
        string state=Managed?"Managed DLSS FG trial":Hardware.Current.Family==GpuFamily.RTX50?"Native DLSS FG candidate":"Longshot 4.1";
        bool fixed4=Regex.IsMatch(text,"(?m)^frame_generation = \"fixed\"\\s*$")&&Regex.IsMatch(text,@"(?m)^frame_generation_multiplier = 4\s*$");
        string report=LastReport(),sample=Open?RecentSample(FixedDlss(text)):"";
        if(report.Contains("paused or off")||report.Contains("NGX failed")||report.Contains("inactive")||report.Contains("on for 0 of")||report.Contains("waiting for game presents"))sample="";
        if(Open&&sample!="")return sample+"\n"+report;
        if(!CanPlay)return issue+"\n"+report;
        if(!Open&&Managed&&HasLayer&&FixedDlss(text))return "Fixed 4× selected   ·   "+(text.Contains("vsync = \"off\"")?"V-Sync off":"V-Sync may limit output")+"\n"+report;
        return state+"   ·   "+(text.Contains("frame_generation_by = \"dlss-fg\"")?"DLSS FG requested":text.Contains("frame_generation_by = \"built-in-fg\"")?"Built-in FG selected":"Game default provider")+
            (HasNgxOverride?"   ·   NGX override":"")+(fixed4?"   ·   4× requested":"")+"   ·   "+(Open?"Running":"Closed")+"\n"+report+
            (sample==""?"\nOutput FPS unverified":"\n"+sample);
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
            Hardware.Detect();
            if(args.Length==1&&(args[0]=="--longshot-play-4x"||args[0]=="--longshot-launcher")){
                string renderer;
                Console.WriteLine(Launch(args[0]=="--longshot-launcher",out renderer));return 0;
            }
            var game=new Longshot();
            if(args.Length==1&&args[0]=="--longshot-check-4x"){
                game.Play4x(true);
                Console.WriteLine("Longshot 4x preflight passed.");return 0;
            }
            if(args.Length==1&&args[0]=="--longshot-status"){Console.WriteLine(game.Status());return 0;}
            if(args.Length==1&&(args[0]=="--longshot-repair"||args[0]=="--longshot-cpu-pacing"||args[0]=="--longshot-reset-pacing")){
                bool repair=args[0]=="--longshot-repair",undo=args[0]=="--longshot-reset-pacing";
                if(repair)game.Repair(true);else game.Pacing(true,undo);
                Console.WriteLine("Verified the installed trial. Waiting for game exit.");Console.Out.Flush();
                bool fresh;
                using(var stop=new EventWaitHandle(false,EventResetMode.ManualReset,CancelName,out fresh)){
                    Require(fresh,"Another request is queued.");
                    var elapsed=Stopwatch.StartNew();
                    while(Running()){
                        if(elapsed.Elapsed.TotalHours>=2)return 4;
                        if(stop.WaitOne(1200))return 3;
                    }
                    if(stop.WaitOne(1800))return 3;
                    if(!repair){
                        game.Pacing(false,undo);
                        Console.WriteLine(undo?"Default mod pacing restored.":"CPU pacing requested and verified. Check runtime output after launch.");return 0;
                    }
                    game.Repair(false);
                    Console.WriteLine("Verified Streamline default and fixed DLSS FG 4x. Previous settings backed up.");return 0;
                }
            }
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
        }catch(Exception e){
            Console.WriteLine(e.Message);
            if(args.Length==1&&(args[0]=="--longshot-play-4x"||args[0]=="--longshot-launcher")){
                System.Windows.Forms.MessageBox.Show(e.Message,"FrameDeck · Longshot");
            }
            return 1;
        }
    }
}
