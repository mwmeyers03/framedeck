using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

partial class Game {
    public string Name, Root, Dir, Exe, Plugin;
    public string Library,AppId,Reason="",Features="";
    public SteamInfo Info=new SteamInfo();
    public bool Deferred,Ready,Blocked,Incomplete,FoundFG,FoundSR;
    public int Current,Previous;
    public bool CanChange,HasEncore,CanRestore;
    public string Activity="",External="",Decision="",NeuralStatus="";
    Compare comparison;
    Quality tuning;
    internal void ForgetTuningOutput(){if(tuning!=null)tuning.ForgetOutput();}
    public void PauseTuning(string reason=null){
        if(tuning==null)return;
        if(reason==null)tuning.Pause();else tuning.ForgetOutput();
        if(reason!=null)tuning.Progress=reason;
    }
    public Quality Tuning {get{return tuning??(tuning=new Quality(this));}}
    // A paused plan survives a change in plugin layout or a Steam update.
    internal bool TuningPaused {
        get{return !Deferred&&AppId!=null&&(tuning!=null||Discovered||HasEncore||Reviewed.ContainsValue(AppId)||Install!=null)&&Tuning.Held;}
    }
    public Compare Comparison {get{return comparison??(comparison=new Compare(this));}}
    public List<string> Shipping=new List<string>();
    public bool OtherGenerator;
    string singleGenerator;
    internal bool OnlyEncoreConfig {get{
        return OtherGenerator&&Dir!=null&&SamePath(singleGenerator,At("rtx-encore.jsonc"));
    }}
    public void ReadProfile(Lossless ls){
        RuleChanged=false;
        External=ls==null?"":ls.ProfileLabel(this);
        Scaling=External==""||Deferred?null:ls.InspectLink(this);
    }
    public int Rank { get { return Ready?0:HasEncore||Package.Managed(this)?1:FoundFG?2:FoundSR?3:Deferred?5:4; } }
    public override string ToString(){return Name+"    ·    "+(ListedManaged?"Installed":Ready?"Mod candidate":Info.Mode)+(Deferred?"    ·    "+Library.Substring(0,2):"");}
    // Rendering EXE paths are curated separately from the inventory.
    public static readonly Dictionary<string,string> Reviewed=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase){
      {"Cyberpunk2077.exe","1091500"},{"witcher3.exe","292030"},{"HogwartsLegacy.exe","990080"},
      {"HorizonForbiddenWest.exe","2420110"},{"RiftApart.exe","1895880"},{"GoWR.exe","2322010"},
      {"Spider-Man2.exe","2651280"},{"ff7rebirth_.exe","2909400"},{"SandFall-Win64-Shipping.exe","1903340"},
      {"FMF2-Win64-Shipping.exe","2272250"},{"007FirstLight.exe","3768760"},
      {"CONTROLResonant.exe","3669870"},{"NINJAGAIDEN4-Steam.exe","2627260"}
    };
    public static bool DiskFault(Exception ex){
        for(;ex!=null;ex=ex.InnerException){
            if(!(ex is IOException))continue;
            switch(ex.HResult&65535){
                case 21:case 23:case 25:case 27:case 29:case 30:case 31:
                case 1117:case 1167:case 1392:case 1393:return true;
            }
        }
        return false;
    }
    internal static bool ProtectionMarker(string n){
        return n.Contains("easyanticheat")||n.Contains("easy_anti_cheat")||n.Contains("battleye")||n.Contains("anticheat")||n.Contains("anti-cheat")||n=="start_protected_game.exe"||n.StartsWith("beservice")||n.Contains("gameguard")||n=="vgk.sys"||n=="faceitclient.exe"||n=="equ8"||n=="xigncode"||n=="mhyprot2.sys"||
            n.Contains("easy-anti-cheat")||n.Contains("anti_cheat")||n.StartsWith("xigncode")||n.StartsWith("nprotect")||n.StartsWith("vgk.")||n.StartsWith("denuvoanticheat");
    }
    // Exclude the protection component itself even when a sibling game
    // window is eligible for a standalone external profile.
    internal static bool ProtectionPath(string relative){
        return relative.ToLowerInvariant().Split('\\','/').Any(ProtectionMarker);
    }
    // A scan needs a name and attributes, not a FileSystemInfo object and
    // normalized absolute path for every texture, sound and workshop file.
    // Keep the managed path for extended paths and unusual providers.
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern IntPtr FindFirstFileEx(string path,int level,IntPtr data,int search,IntPtr filter,int flags);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool FindNextFile(IntPtr handle,IntPtr data);
    [DllImport("kernel32.dll")]
    static extern bool FindClose(IntPtr handle);
    static void FolderError(int error){
        throw new IOException("Game folder enumeration failed.",unchecked((int)0x80070000)|error);
    }
    void Visit(string path,string name,FileAttributes flags,Queue<string> todo){
        string n=name.ToLowerInvariant();
        if(ProtectionMarker(n))Blocked=true;
        if(n.EndsWith(".dll",StringComparison.Ordinal)||n.EndsWith(".exe",StringComparison.Ordinal)||
            n=="framedeck-encore.txt"||n=="optiscaler.ini"||n=="dlssg_sm86.ini"||n=="rtx-encore.jsonc"||n=="dlssg_to_fsr3.ini"){
            string file=Path.Combine(path,name);
            Collect(n,file);
            if(n=="lsfg.dll"||n=="dlssg_to_fsr3.dll"||n=="optiscaler.dll"||n=="optiscaler.ini"||n=="dlssg_sm86.ini"||n=="rtx-encore.jsonc"||n=="dlssg_to_fsr3.ini"){
                singleGenerator=OtherGenerator?null:file;
                OtherGenerator=true;
            }
            if(n.EndsWith("-win64-shipping.exe")&&!n.Contains("server")&&(flags&(FileAttributes.Directory|FileAttributes.ReparsePoint))==0)Shipping.Add(file);
            if(n=="nvngx_dlssg.dll")FoundFG=true;
            if(n=="nvngx_dlss.dll")FoundSR=true;
        }
        if((flags&FileAttributes.Directory)==0||n.StartsWith("framedeck-off-")||n.StartsWith(".framedeck-")||n=="dlssg_sm86")return;
        if((flags&(FileAttributes.ReparsePoint|FileAttributes.Offline))!=0){Incomplete=true;return;}
        todo.Enqueue(Path.Combine(path,name));
    }
    void ReadFolder(string path,IntPtr data,Queue<string> todo){
        if(path.Length<245&&path.Length>2&&path[1]==':'&&path[2]=='\\'){
            var handle=FindFirstFileEx(Path.Combine(path,"*"),1,data,0,IntPtr.Zero,0);
            if(handle!=new IntPtr(-1)){
                try{
                    do{
                        // WIN32_FIND_DATAW starts with dwFileAttributes. The
                        // fixed-size cFileName array begins after 44 bytes.
                        var name=Marshal.PtrToStringUni(IntPtr.Add(data,44));
                        if(name=="."||name=="..")continue;
                        if(name.Length==0||name.EndsWith(".",StringComparison.Ordinal)||name.EndsWith(" ",StringComparison.Ordinal)){
                            Incomplete=true;continue;
                        }
                        Visit(path,name,(FileAttributes)Marshal.ReadInt32(data),todo);
                    }while(FindNextFile(handle,data));
                    int end=Marshal.GetLastWin32Error();
                    if(end!=18)FolderError(end);
                }finally{FindClose(handle);}
                return;
            }
            int error=Marshal.GetLastWin32Error();
            if(error!=2&&error!=87&&error!=50)FolderError(error);
        }
        foreach(var item in new DirectoryInfo(path).EnumerateFileSystemInfos())Visit(path,item.Name,item.Attributes,todo);
    }
    void Probe(){
        StartProbe();Shipping.Clear();OtherGenerator=false;singleGenerator=null;
        FoundFG=FoundSR=Incomplete=Blocked=false;
        if(Deferred||String.IsNullOrEmpty(Root)||!Directory.Exists(Root)){Incomplete=true;return;}
        CheckPath(Root);
        if(Recomp){ProbeRecomp();return;}
        var todo=new Queue<string>();todo.Enqueue(Root);int visited=0;
        IntPtr data=Marshal.AllocHGlobal(592); // sizeof(WIN32_FIND_DATAW)
        try{
            while(todo.Count!=0){
                if(++visited>8000){Incomplete=true;break;}
                string path=todo.Dequeue();
                try{ReadFolder(path,data,todo);}
                catch(Exception ex){if(DiskFault(ex))throw;Incomplete=true;}
            }
        }finally{Marshal.FreeHGlobal(data);}
        if(Launcher!=null)ResolveLauncher();
        try{DiscoverEncore();}finally{RecoverMarker();}
        BindRenderer();
        if(Watched&&Launcher==null&&!Incomplete&&!Learned){
            string target=LaunchTarget();
            if(target!=null&&HasLoader(Path.GetDirectoryName(target)))UnresolvedLoader=true;
        }
    }
    public void Inspect(bool stopOnDiskFault=false){
        Upgrade=null;UpgradeNote="";
        Ready=CanChange=CanRestore=HasEncore=false;Current=Previous=0;Activity="";
        if(Deferred){Features="Cached listing";Reason="This library is on "+Library.Substring(0,2)+". Only Steam metadata is available. Check Drives or add a library folder to inspect game files.";return;}
        try{
            Probe();Features=(FoundSR?"DLSS SR  ":"")+(FoundFG?"DLSS FG":"");
            if(Features=="")Features=Incomplete?"Unverified":"No DLSS files seen";
            if(Recomp){Reason=RecompReason();return;}
            HasEncore=Encore.Managed(this);
            if(HasEncore){
                var backup=Encore.Verify(this);
                CanRestore=backup!=null&&Directory.Exists(backup);
                Activity=Encore.Mode(this)+"    •    Insert opens Encore in game.";
                if(!Info.Eligible||Blocked||Incomplete||Ambiguous||AppId!=Info.Id||!Identified||!Encore.Candidate(this)){
                    Incomplete=true;
                    Reason=Exe==null?"An Encore marker remains but the launch target changed. Review the game folder before playing.":"Eligibility changed. Avoid launch and remove the mod before playing.";return;
                }
                Reason="Encore verified. Use DX12 offline and enable DLSS Frame Generation in game. Check the overlay to confirm activation.";
                return;
            }
            if(Package.Managed(this)){
                Current=Package.Verify(this);
                Previous=Package.UndoValue(this);
                if(Current<0){Reason="Benchmark configuration active. Use Benchmark to restore your previous settings.";return;}
                try{Validate(false,true);CanChange=true;}
                catch(Exception ex){if(DiskFault(ex))throw;Reason="Settings locked. "+ex.Message;return;}
                Reason=AppId=="3768760"?"Offline campaign only after initial online setup. Avoid online modes.":"Files verified. Close the game before changing settings.";
                try{Activity=Package.LogStatus(this);}catch(Exception ex){if(DiskFault(ex))throw;Activity="Log unavailable.";}
                return;
            }
            if(Learned){
                Reason=RendererProof+" for "+Path.GetFileName(Exe)+". External LSFG only.";return;
            }
            if(FGPair&&!Discovered){
                RuntimeSet.Discover(this);
                if(Upgrade!=null){Reason=UpgradeNote;return;}
            }
            if(Discovered){
                if(OtherGenerator)throw new IOException("Another generator is present. Existing setup preserved.");
                Basic(false,false,false);EncoreReady=true;
                Reason="The launch target and signed NVIDIA plugins match. Encore Dynamic can be installed for permitted offline play.";return;
            }
            if(DiscoveryNote!=""&&(UnresolvedLoader||Info.Eligible&&!Blocked&&!Incomplete))throw new IOException(DiscoveryNote);
            if(Launcher!=null){
                Reason=Blocked||Incomplete?"Protected or incomplete game. Setup skipped.":UnresolvedLoader||OtherGenerator?"Existing loader or frame generator detected.":!ExternalTarget?"No single verified rendering executable.":!FoundFG?"No native DLSS Frame Generation. External LSFG is available.":"Offline single-player evidence is missing. Only external LSFG is available.";
                return;
            }
            Validate(false);Ready=true;
            Reason=AppId=="3768760"?"Offline campaign only after initial online setup. Avoid online features. Start with 2x.":"Single-player with offline metadata and native FG files. Check the Dynamic compatibility result below.";
        }catch(Exception ex){
            if(ex is UnauthorizedAccessException||ex is System.Security.SecurityException)Incomplete=true;
            if(DiskFault(ex)){if(stopOnDiskFault)throw;Incomplete=true;Ready=CanChange=false;}
            // Retain the marker for recovery, but never treat it alone as
            // a verified installation or offer trials against this payload.
            if(HasEncore){Incomplete=true;CanRestore=false;Reason="Encore check failed. "+ex.Message;}
            else Reason=ex.Message;
        }
    }
    public void RequireOffline(){
        Probe();
        if(Deferred||Incomplete||Blocked||!Info.Eligible||AppId!=Info.Id)
            throw new IOException("Only verified local offline single-player profiles are supported.");
    }
    public void Guard(bool remove,bool tuning=false,bool coexist=false){
        if(!remove)Probe();
        Validate(remove,tuning,coexist);
    }
    void Validate(bool remove,bool tuning=false,bool coexist=false){
        if(!remove){
            if(Ambiguous)throw new IOException("Multiple Steam records match this game.");
            if(Deferred)throw new IOException("Load this library before installation.");
            if(Blocked||Info.Protected)throw new IOException("Anti-cheat detected. Mod installation blocked.");
            if(Info.NeedsNetwork||Info.Multiplayer)throw new IOException("Online or multiplayer features listed. No mod installation, even if a solo mode exists.");
            if(Incomplete)throw new IOException("Incomplete folder scan or linked directory. Mod installation blocked.");
            if(!FoundFG)throw new IOException(FoundSR?"Super Resolution only. Use the NVIDIA App guide.":"No native DLSS Frame Generation library found. Use LSFG Adaptive.");
            if(!Info.Eligible)throw new IOException("No clear single-player and offline evidence in Steam. Use official options.");
            string id;
            if(Inferred||Exe==null||!Reviewed.TryGetValue(Path.GetFileName(Exe),out id)||id!=AppId||Info.Id!=id)throw new IOException("Frame Generation detected, but the game ID and render path need review. Mod installation blocked.");
        }

        Basic(remove,tuning,coexist);
    }
    static readonly string[] layouts = {
        @"Cyberpunk 2077|bin\x64\Cyberpunk2077.exe|bin\x64",
        @"The Witcher 3|bin\x64_dx12\witcher3.exe|bin\x64_dx12",
        @"Hogwarts Legacy|Phoenix\Binaries\Win64\HogwartsLegacy.exe|Engine\Plugins\Runtime\Nvidia\Streamline\Binaries\ThirdParty\Win64",
        @"Alan Wake 2|AlanWake2.exe|.",
        @"Horizon Forbidden West Complete Edition|HorizonForbiddenWest.exe|.",
        @"Ratchet & Clank - Rift Apart|RiftApart.exe|.",
        @"God of War Ragnarok|GoWR.exe|.",
        @"Marvel's Spider-Man 2|Spider-Man2.exe|.",
        @"FINAL FANTASY VII REBIRTH|End\Binaries\Win64\ff7rebirth_.exe|Engine\Plugins\StreamlineSubset\Binaries\ThirdParty\Win64",
        @"Expedition 33|Sandfall\Binaries\Win64\SandFall-Win64-Shipping.exe|Sandfall\Plugins\NVIDIA\StreamlineCore\Binaries\ThirdParty\Win64",
        @"Forgive Me Father 2|FMF2\Binaries\Win64\FMF2-Win64-Shipping.exe|FMF2\Plugins\Streamline\Binaries\ThirdParty\Win64",
        @"CONTROL Resonant|CONTROLResonant.exe|.",
        @"NINJAGAIDEN4|NINJAGAIDEN4-Steam.exe|.",
        @"007 First Light|Retail\007FirstLight.exe|Retail"
    };
    internal void BindLayout(){
        foreach(string entry in layouts){
            var p=entry.Split('|');
            if(!String.Equals(Path.Combine(Library,p[0]),Root,StringComparison.OrdinalIgnoreCase))continue;
            var file=Path.Combine(Root,p[1]); if(!File.Exists(file))break;
            Exe=file;Dir=Path.GetDirectoryName(file);Plugin=Path.GetFullPath(Path.Combine(Root,p[2]));break;
        }
    }
    public static IEnumerable<Game> Find(string library){
        foreach(string entry in layouts){
            string[] p=entry.Split('|');
            string root=Path.Combine(library,p[0]);
            string file=Path.Combine(root,p[1]);
            if(File.Exists(file)) yield return new Game{Name=p[0],Root=root,Exe=file,Dir=Path.GetDirectoryName(file),Plugin=Path.GetFullPath(Path.Combine(root,p[2]))};
        }
    }
    public string At(string f){return Path.Combine(Dir,f);}
    void Basic(bool remove,bool tuning,bool coexist){
        if(!File.Exists(Exe)) throw new IOException("Cannot find the rendering EXE. Rescan your library.");
        if(Dir.StartsWith(@"\\")||new DriveInfo(Path.GetPathRoot(Dir)).DriveType!=DriveType.Fixed)throw new IOException("Choose a local fixed disk.");
        CheckPath(Dir);
        if(Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Exe)).Length!=0) throw new IOException("Close the game completely first.");
        if(remove)return;
        CheckPath(Plugin);
        foreach(string f in new[]{"nvngx_dlssg.dll","sl.dlss_g.dll"})
            if(!File.Exists(Path.Combine(Plugin,f))) throw new IOException("Missing "+f+". Frame Generation support could not be verified.");
        foreach(string folder in new[]{Root,Dir,Plugin})
            foreach(string f in new[]{"EasyAntiCheat","EasyAntiCheat_EOS","BattlEye","start_protected_game.exe","BEService.exe","EasyAntiCheat_EOS_Setup.exe","GameGuard","EAAntiCheat.GameServiceLauncher.exe"})
                if(Exists(Path.Combine(folder,f)))throw new IOException("Anti-cheat marker found. Use the official NVIDIA option only.");
        if(coexist&&!Encore.KnownLayout(this))throw new IOException("Existing loaders do not match a reviewed layout.");
        foreach(string f in new[]{"version.dll","winmm.dll","dbghelp.dll","dinput8.dll","dxgi.dll","d3d12.dll","dsound.dll","dwmapi.dll","winhttp.dll","OptiScaler.ini","dlssg_sm86","dlssg_sm86.ini","ue4ss"})
            if(!(coexist&&(f=="dwmapi.dll"||f=="ue4ss"||AppId=="1903340"&&f=="dsound.dll"))&&!(tuning&&(f=="version.dll"||f=="dlssg_sm86"||f=="dlssg_sm86.ini"))&&Exists(At(f)))throw new IOException("Existing "+f+" detected. Leave this setup intact and use the official route.");
        if(!coexist&&Directory.GetFiles(Dir,"*.asi").Length>0)throw new IOException("Existing ASI mod detected. Use the official route.");
    }
    public static bool Exists(string s){return File.Exists(s)||Directory.Exists(s);}
    public static void CheckPath(string dir){
        for(var d=new DirectoryInfo(dir);d!=null;d=d.Parent)
            if((d.Attributes&(FileAttributes.ReparsePoint|FileAttributes.Offline))!=0)throw new IOException("Links, junctions and offline folders are unsupported.");
    }
}
static class Package {
    public const string ZipName="dlssg-release-0.4.2-x64.zip";
    const string Fingerprint="492BBD0C8429AF27CF74DABCD51F733C56993D0E2CCF176C503C19EF090B2133";
    const string LoaderHash="8363E97250F1F4345CBF3E75344A5508262C9BBAFEA5AD7A7F0E2ED97742369A";
    const string Data="dlssg_sm86",Ini="dlssg_sm86.ini",Loader="version.dll",Stamp=@"dlssg_sm86\framedeck.txt";
    static readonly string[] payload={"backend/sm86_backend.dll","kernels/fg_kernels.dll","runtime/nvngx_dlssg.dll","xefg/xefg_kernels.dll","sr/nvngx_dlss.dll","sr/sr_kernels.dll"};
    static string Hash(Stream s){return RuntimeSet.Sum(s);}
    static string Hash(string p){using(var s=File.OpenRead(p))return Hash(s);}
    public static bool Managed(Game g){return g!=null&&g.Dir!=null&&!g.Deferred&&File.Exists(g.At(Stamp))&&File.Exists(g.At(Loader));}
    static void Save(string p,string content){using(var f=new FileStream(p,FileMode.CreateNew))using(var w=new StreamWriter(f,Encoding.ASCII))w.Write(content);}
    public static bool CanFollow(Game g){
        try{
            var v=FileVersionInfo.GetVersionInfo(Path.Combine(g.Plugin,"sl.dlss_g.dll"));
            return v.FileMajorPart==2&&v.FileMinorPart>=11;
        }catch{return false;}
    }
    // Internal mode 5 means follow the game (0), never a forced 5x or 6x.
    static string Config(int factor){return "[General]\r\nEnabled="+(factor==1?"0":"1")+"\r\n[FrameGeneration]\r\nEngine=DLSS\r\nMaxGeneratedFrames="+(factor==5?0:Math.Max(1,factor-1))+"\r\n[DLSSG]\r\nOptimized=1\r\nPreset=A\r\n[Logging]\r\nLevel=2\r\nDirectory=dlssg_sm86\\logs\r\n[Runtime]\r\nMode=Bundled\r\n[SuperResolution]\r\nMode=Off\r\n";}
    static string Trial(int factor,int original){
        return "; FrameDeck temporary benchmark. Restore "+TrialResult.Name(original)+"\r\n"+Config(factor).Replace("[Logging]\r\n","[Logging]\r\nFrameTiming=1\r\n");
    }
    public static int Original(Game g){
        string file=g.At(Ini);
        int active=ReadFactor(file);
        if(active>=0)throw new IOException("No active benchmark configuration.");
        for(int i=1;i<=5;i++)if(File.ReadAllText(file)==Trial(-active,i))return i;
        throw new IOException("Unrecognized benchmark configuration.");
    }
    // Only canonical settings can be swapped. Keep the normal undo slot intact until a winner is chosen.
    public static void Stage(Game g,int expected,int original,int trial){
        if(original<1||original>5||trial<0||trial>5||expected==0||expected>0&&expected!=original)
            throw new IOException("Invalid benchmark transition.");
        if(trial==5&&!CanFollow(g))throw new IOException("Dynamic trial needs Streamline 2.11 or later.");
        if(trial>0)Lossless.CheckConflict(g);
        g.Guard(trial==0,true);
        string file=g.At(Ini);
        string before=expected<0?Trial(-expected,original):Config(original);
        if(Verify(g)!=expected||File.ReadAllText(file)!=before)
            throw new IOException("Game settings changed. Rescan before continuing.");
        string next=trial==0?Config(original):Trial(trial,original);
        string temp=g.At(Data+"\\test-"+Guid.NewGuid().ToString("N")+".tmp");
        try{
            Save(temp,next);
            if(File.ReadAllText(temp)!=next||File.ReadAllText(file)!=before)throw new IOException("Settings changed before save.");
            g.Guard(trial==0,true);
            File.Replace(temp,file,null);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    // These hashes identify the six files from the pinned release in payload order.
    static readonly string[] payloadHashes={
        "93A1B4AC1AE0DD0853C45B59B16C3698035CC8E3A749E34C232EB579E602B8E2",
        "9882A01F30DD65F36EA1FC6223827E6F86679B99EB09E108EACC51556EEA4E18",
        "CADEE1AA6DB3907BABDC3285DA2AEBC4553D92B89C38BA3EAE8ABD8BBA1BEA72",
        "1D9719D347E423B59400F5912FEA87E6C801932810B79E74921B1A30BA7B5318",
        "858CCFF96360C3098DB9264CD6F13D04A027E09B6CE7AD5BBC297570E824B4F2",
        "EA06F9E605B06F9E2644139100D38F86B976C8884C7AD05C76652F16021BB6EE"
    };
    static void RequireFile(string file){
        Game.CheckPath(Path.GetDirectoryName(file));
        if(!File.Exists(file)||(File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)
            throw new IOException("Missing or linked file: "+Path.GetFileName(file)+". No settings changed.");
    }
    static int ReadFactor(string file){
        RequireFile(file);
        if(new FileInfo(file).Length<=2048){
            var bytes=File.ReadAllBytes(file);
            for(int i=1;i<=5;i++){
                if(bytes.SequenceEqual(Encoding.ASCII.GetBytes(Config(i))))return i;
                for(int original=1;original<=5;original++)
                    if(bytes.SequenceEqual(Encoding.ASCII.GetBytes(Trial(i,original))))return -i;
            }
        }
        throw new IOException("Custom or damaged INI. FrameDeck will not replace manual edits.");
    }
    public static int Verify(Game game){
        if(!Managed(game))throw new IOException("No complete FrameDeck install was detected.");
        RequireFile(game.At(Stamp));RequireFile(game.At(Loader));
        if(new FileInfo(game.At(Stamp)).Length>100||!new[]{2,3,4}.Any(i=>File.ReadAllText(game.At(Stamp))==Fingerprint+" "+i+"x"))
            throw new IOException("Unrecognized installation marker.");
        if(Hash(game.At(Loader))!=LoaderHash)throw new IOException("The installed loader has changed.");
        for(int i=0;i<payload.Length;i++){
            string file=game.At(Data+"\\"+payload[i].Replace('/','\\'));
            RequireFile(file);
            if(Hash(file)!=payloadHashes[i])throw new IOException("Changed package file: "+Path.GetFileName(file));
        }
        return ReadFactor(game.At(Ini));
    }
    // The stamp records the original install. The live INI determines the active factor.
    static string Previous(Game g){return g.At(Data+"\\framedeck.previous.ini");}
    public static int UndoValue(Game g){
        try{return ReadFactor(Previous(g));}catch{return 0;}
    }
    public static void Change(Game g,int expected,int next,bool undo){
        if(expected<1||next<1||next>5||expected==next)throw new IOException("Select a different multiplier.");
        if(next!=1)Lossless.CheckConflict(g);
        g.Guard(false,true);
        if(Verify(g)!=expected)throw new IOException("Settings changed since the last scan. Rescan before continuing.");
        string old=Previous(g),ini=g.At(Ini);
        if(Game.Exists(old))ReadFactor(old);
        if(undo&&UndoValue(g)!=next)throw new IOException("Undo data changed. Rescan and try again.");
        string temp=g.At(Data+"\\framedeck-"+Guid.NewGuid().ToString("N")+".tmp");
        try{
            Save(temp,Config(next));
            if(ReadFactor(temp)!=next||ReadFactor(ini)!=expected)throw new IOException("Settings changed before save. Rescan first.");
            // One atomic swap on the game volume. Only the previous FrameDeck setting is retained.
            File.Replace(temp,ini,old);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    public static string LogStatus(Game g){
        string log=g.At(Data+@"\logs\dlssg_sm86.log");
        if(!File.Exists(log))return "No run recorded. Start the game in DX12, enable Frame Generation, then rescan.";
        RequireFile(log);
        string latest=null;
        using(var stream=new FileStream(log,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
            if(stream.Length>524288)stream.Seek(-524288,SeekOrigin.End);
            using(var reader=new StreamReader(stream)){
                string line;
                while((line=reader.ReadLine())!=null){
                    if(line.IndexOf(Path.GetFileName(g.Exe),StringComparison.OrdinalIgnoreCase)<0)continue;
                    if(line.Contains("configuration_invalid")||line.Contains("unavailable")||line.Contains("unsupported")||line.Contains("refused"))
                        latest="A recent log entry reports a problem. Check settings or remove the mod.";
                    else if(line.Contains("runtime_redirect"))latest="Runtime loaded. This does not measure generated FPS.";
                }
            }
        }
        if(File.GetLastWriteTimeUtc(log)<File.GetLastWriteTimeUtc(g.At(Ini)))return "Settings changed since the last log. Restart the game to test them.";
        return latest??"No recent runtime confirmation for this game.";
    }


    public static void CheckArchive(string zip){
        if(Hash(zip)!=Fingerprint)throw new IOException("Choose the original 0.4.2 x64 release. Archive hash mismatch.");
    }
    public static void Install(Game g,string zip,int factor){
        Hardware.RequireLegacy();
        Lossless.CheckConflict(g);
        g.Guard(false);
        if(factor<2||factor>4)throw new ArgumentException("Select 2x, 3x or 4x.");
        using(var stream=File.OpenRead(zip)){
            if(Hash(stream)!=Fingerprint)throw new IOException("ZIP mismatch. Only the original 0.4.2 x64 release is accepted.");
            stream.Position=0;
            using(var archive=new ZipArchive(stream,ZipArchiveMode.Read)){
                string stage=g.At(".framedeck-"+Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(stage);
                try {
                    foreach(string key in payload.Select(s=>Data+"/"+s).Concat(new[]{Loader})){
                        var entry=archive.GetEntry(key);
                        if(entry==null)throw new IOException("Incomplete package.");
                        string dest=Path.Combine(stage,key.Replace('/','\\'));
                        Directory.CreateDirectory(Path.GetDirectoryName(dest));
                        using(var input=entry.Open())using(var output=new FileStream(dest,FileMode.CreateNew))input.CopyTo(output);
                        using(var check=entry.Open())if(Hash(check)!=Hash(dest))throw new IOException("Copy verification failed.");
                    }
                    Save(Path.Combine(stage,Ini),Config(factor));
                    Save(Path.Combine(stage,Stamp),Fingerprint+" "+factor+"x");
                    g.Guard(false);
                    MoveSet(stage,g.Dir,false);
                } finally {
                    // Only the newly created staging directory, with fixed file names.
                    if(Directory.Exists(stage))Directory.Delete(stage,true);
                }
            }
        }
    }
    // Put the loader in last and take it out first. Move never replaces another file.
    static void MoveSet(string src,string dst,bool removing){
        var names=new[]{Data,Ini,Loader};
        if(removing)Array.Reverse(names);
        var done=new Stack<string>();
        try{
            foreach(var n in names){
                var a=Path.Combine(src,n);var b=Path.Combine(dst,n);
                if(n==Data)Directory.Move(a,b);else File.Move(a,b);
                done.Push(n);
            }
        } catch {
            foreach(string n in done){
                var a=Path.Combine(dst,n);var b=Path.Combine(src,n);
                if(n==Data)Directory.Move(a,b);else File.Move(a,b);
            }
            throw;
        }
    }
    public static void CheckBackup(Game g,string path){
        if(!string.Equals(Path.GetDirectoryName(path),g.Dir,StringComparison.OrdinalIgnoreCase)||
           !System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(path),@"^FrameDeck-off-\d{8}-\d{6}-[0-9a-f]{5}$"))
            throw new IOException("Unexpected backup path.");
        Game.CheckPath(path);
        if(Verify(new Game{Dir=path})<=0)throw new IOException("Invalid SM86 backup.");
    }
    public static void Restore(Game g,string path){
        CheckBackup(g,path);
        g.Guard(false);
        MoveSet(path,g.Dir,false);
    }
    public static string Remove(Game g){
        g.Guard(true);
        Game.CheckPath(g.At(Data));
        RequireFile(g.At(Loader));RequireFile(g.At(Stamp));RequireFile(g.At(Ini));
        if(!Managed(g)||Hash(g.At(Loader))!=LoaderHash||!File.Exists(g.At(Ini))||
           !new[]{"2x","3x","4x"}.Any(f=>File.ReadAllText(g.At(Stamp))==Fingerprint+" "+f))
           throw new IOException("The managed files are incomplete or the loader changed. Left untouched.");
        string backup=g.At("FrameDeck-off-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,5));
        Directory.CreateDirectory(backup);
        MoveSet(g.Dir,backup,true);
        return backup;
    }
}
