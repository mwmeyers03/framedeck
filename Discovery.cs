using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Runtime.InteropServices;

// An app ID alone is insufficient. Bind to the manifest, directory and completed build.
sealed class SteamInstall {
    public string Id,Name,Root,FileName,Build;
    internal LauncherEntry Launcher;
    internal StoreDiscovery Discovery { get; private set; }
    internal SteamInstall FromDiscovery(){
        if(Discovery!=null)throw new InvalidOperationException("Installation was already indexed.");
        Discovery=new StoreDiscovery(this);
        return this;
    }
    public string Library {get{return Path.GetDirectoryName(Root);}}
    public string Key {get{
        using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(
            Id+"\n"+Root.ToUpperInvariant()+"\n"+Build))).Replace("-","");
    }}
    internal static bool Regular(string path){
        var f=new FileInfo(path);
        return f.Exists&&(f.Attributes&(FileAttributes.ReparsePoint|FileAttributes.Offline|FileAttributes.System))==0;
    }
    static readonly Regex Field=new Regex("^\"([a-zA-Z0-9_]+)\"\\s+\"([^\"]*)\"$");
    internal static SteamInstall Read(string path){return Read(path,false);}
    // Cache the parser result, never a trusted install. File bytes, the complete
    // path chain and the game directory are checked even on a warm hit. No
    // timestamps, directory events or cached permission decisions are trusted.
    internal sealed class ManifestIndex {
        sealed class Entry {internal byte[] Content;internal Dictionary<string,string> Fields;}
        readonly Dictionary<string,Entry> items=new Dictionary<string,Entry>(StringComparer.OrdinalIgnoreCase);
        int bytes;
        internal int Hits,Misses;
        internal Dictionary<string,string> Parse(string path,FileStream stream){
            if(stream.Length>65536)return Fields(stream);
            byte[] raw=new BinaryReader(stream).ReadBytes((int)stream.Length);
            if(raw.Length!=stream.Length)throw new IOException("Incomplete manifest.");
            lock(items){
                Entry old;
                if(items.TryGetValue(path,out old)){
                    int n=0;
                    if(raw.Length==old.Content.Length){
                        while(n<raw.Length&&raw[n]==old.Content[n])n++;
                        if(n==raw.Length){Hits++;return old.Fields;}
                    }
                    bytes-=old.Content.Length;
                    items.Remove(path);
                }
                Misses++;
                Dictionary<string,string> parsed;
                using(var memory=new MemoryStream(raw,false))parsed=Fields(memory);
                if(parsed!=null&&items.Count<4096&&bytes+raw.Length<=16*1024*1024){
                    items[path]=new Entry{Content=raw,Fields=parsed};
                    bytes+=raw.Length;
                }
                return parsed;
            }
        }
    }
    internal static readonly ManifestIndex LibraryIndex=new ManifestIndex();
    // Bound parallel reads to a large local system-drive library. Other drives
    // stay serial. Never run discovery callbacks or mutations on these workers.
    internal static int ManifestReaders(bool foreground,bool systemDrive,int count,int cores){
        if(!systemDrive||count<24||cores<4)return 1;
        // Keep polling and final launch checks at their original budget. Only
        // a large foreground batch may borrow up to half of the logical CPUs.
        return foreground&&count>=64?Math.Min(5,Math.Max(3,cores/2)):3;
    }
    internal static SteamInstall[] InspectBatch(string dir,string[] files,bool browse,bool foreground=false,Action checkpoint=null){
        var results=new SteamInstall[files.Length];
        Action<int> inspect=i=>{
            if(checkpoint!=null)checkpoint();
            try{results[i]=Read(files[i],false,LibraryIndex);}
            catch(Exception ex){if(!browse||Game.DiskFault(ex))throw;}
        };
        int readers=ManifestReaders(foreground&&browse,
            String.Equals(Path.GetPathRoot(dir),Path.GetPathRoot(Environment.SystemDirectory),StringComparison.OrdinalIgnoreCase),
            files.Length,Environment.ProcessorCount);
        if(readers==1){
            for(int i=0;i<files.Length;i++)inspect(i);
        }else{
            try{
                var options=new System.Threading.Tasks.ParallelOptions{MaxDegreeOfParallelism=readers};
                System.Threading.Tasks.Parallel.For(0,files.Length,options,inspect);
            }catch(AggregateException ex){
                var errors=ex.Flatten().InnerExceptions;
                throw errors.FirstOrDefault(e=>Game.DiskFault(e))??errors[0];
            }
        }
        return results;
    }
    // Queued updates only qualify for matching a previously saved external
    // profile. Never return them as an install candidate or a launch record.
    internal static SteamInstall Read(string path,bool queued,ManifestIndex index=null){
        var dir=Directory.GetParent(path);
        if(dir==null||!dir.Name.Equals("steamapps",StringComparison.OrdinalIgnoreCase)||!Regular(path))return null;
        Game.CheckPath(dir.FullName);
        Dictionary<string,string> fields;
        using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete))
            fields=index==null?Fields(stream):index.Parse(path,stream);
        if(fields==null)return null;
        return Validate(fields,dir,path,queued);
    }
    static Dictionary<string,string> Fields(Stream stream){
        var fields=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        using(var reader=new StreamReader(stream)){
            if(stream.Length>1024*1024)return null;
            int depth=0;string line;bool header=false,done=false;
            while((line=reader.ReadLine())!=null){
                var t=line.Trim();if(t=="")continue;
                if(done)return null;
                if(!header){if(t!="\"AppState\"")return null;header=true;continue;}
                if(t=="{"){depth++;continue;}
                if(t=="}"){if(--depth<0)return null;if(depth==0)done=true;continue;}
                if(depth!=1)continue;
                var m=Field.Match(t);if(!m.Success)continue;
                if(fields.ContainsKey(m.Groups[1].Value))return null;
                fields.Add(m.Groups[1].Value,m.Groups[2].Value);
            }
            if(!done)return null;
        }
        return fields;
    }
    static SteamInstall Validate(Dictionary<string,string> fields,DirectoryInfo dir,string path,bool queued){
        string id,title,folder,build,flags,change;
        if(!fields.TryGetValue("appid",out id)||!Regex.IsMatch(id,@"^[1-9][0-9]{0,9}$")||id=="228980"||
            Path.GetFileName(path)!="appmanifest_"+id+".acf"||!fields.TryGetValue("name",out title)||String.IsNullOrWhiteSpace(title)||
            !fields.TryGetValue("installdir",out folder)||folder.Length==0||folder.Trim()!=folder||folder.EndsWith(".")||
            folder.IndexOfAny(Path.GetInvalidFileNameChars())>=0||!fields.TryGetValue("buildid",out build)||
            !Regex.IsMatch(build,@"^[1-9][0-9]*$")||!fields.TryGetValue("StateFlags",out flags)||flags!=(queued?"6":"4")||
            fields.TryGetValue("UpdateResult",out change)&&change!="0"||
            !queued&&fields.TryGetValue("TargetBuildID",out change)&&change!="0"&&change!=build)return null;
        if(queued&&(!fields.TryGetValue("TargetBuildID",out change)||!Regex.IsMatch(change,@"^[1-9][0-9]*$")||change==build))return null;
        var root=Path.Combine(dir.FullName,"common",folder);
        if(!Directory.Exists(root))return null;
        Game.CheckPath(root);
        return (new SteamInstall{FileName=path,Id=id,Name=title,Root=root,Build=build}).FromDiscovery();
    }
    public void RequireCurrent(Game g){RequireCurrent(g,false);}
    internal void RequireCurrent(Game g,bool requireName){
        if(Discovery!=null&&!Discovery.Matches(g))
            throw new IOException("The store record changed. Rescan the library before continuing.");
        if(Launcher!=null){OtherStores.Current(g);return;}
        var now=Read(FileName);
        if(now==null||now.Key!=Key||(requireName&&now.Name!=Name)||Id!=g.AppId||!String.Equals(Root,g.Root,StringComparison.OrdinalIgnoreCase))
            throw new IOException("Steam install changed. Waiting for a complete scan.");
    }
}

// Check the embedded signature locally, with no network retrieval. A signed file
// still needs the correct filename, architecture, version and game layout.
static class NvidiaFile {
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct FileData { public uint size;[MarshalAs(UnmanagedType.LPWStr)] public string path; public IntPtr handle,known; }
    [StructLayout(LayoutKind.Sequential)]
    struct TrustData {
        public uint size;public IntPtr policy,sip;public uint ui,revocation,choice;public IntPtr file;
        public uint action;public IntPtr state,url;public uint flags,context;public IntPtr settings;
    }
    [DllImport("wintrust.dll",ExactSpelling=true)]
    static extern int WinVerifyTrust(IntPtr h,ref Guid action,ref TrustData data);
    public static bool Trusted(string path){
        return SignedBy(path,false);
    }
    // This distinction is only for validating an existing external scaling
    // profile. It never authorizes an install or an in-game DLL replacement.
    internal static bool WindowsDebugHelper(string path){
        try{
            if(!String.Equals(Path.GetFileName(path),"dbghelp.dll",StringComparison.OrdinalIgnoreCase)||
                !SteamInstall.Regular(path)||new FileInfo(path).Length>16777216)return false;
            return SignedBy(path,true);
        }catch(Exception ex){if(Game.DiskFault(ex))throw;return false;}
    }
    static bool SignedBy(string path,bool debugHelper){
        if(!SteamInstall.Regular(path))return false;
        using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
            if(stream.Length<1024)return false;
            var file=new FileData{size=(uint)Marshal.SizeOf(typeof(FileData)),path=path,handle=stream.SafeFileHandle.DangerousGetHandle()};
            var data=new TrustData{size=(uint)Marshal.SizeOf(typeof(TrustData)),ui=2,choice=1,flags=0x1000};
            var guid=new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");
            data.file=Marshal.AllocHGlobal((int)file.size);
            try{
                Marshal.StructureToPtr(file,data.file,false);
                if(WinVerifyTrust(new IntPtr(-1),ref guid,ref data)!=0)return false;
                using(var cert=X509Certificate.CreateFromSignedFile(path))
                using(var signer=new X509Certificate2(cert)){
                    if(debugHelper){
                        var name=signer.GetNameInfo(X509NameType.SimpleName,false);
                        if((name!="Microsoft Corporation"&&name!="Microsoft Windows"&&name!="Microsoft Windows Publisher")||
                           !signer.Subject.Split(',').Any(part=>part.Trim()=="O=Microsoft Corporation"))return false;
                        var info=System.Diagnostics.FileVersionInfo.GetVersionInfo(path);
                        return String.Equals(info.OriginalFilename,"dbghelp.dll",StringComparison.OrdinalIgnoreCase)&&
                            info.CompanyName=="Microsoft Corporation"&&info.FileDescription=="Windows Image Helper";
                    }
                    return signer.GetNameInfo(X509NameType.SimpleName,false).Equals("NVIDIA Corporation",StringComparison.OrdinalIgnoreCase);
                }
            }finally{Marshal.DestroyStructure(data.file,typeof(FileData));Marshal.FreeHGlobal(data.file);GC.KeepAlive(stream);}
        }
    }
}
partial class Game {
    internal SteamInstall Install,QueuedForScaling;
    internal bool Watched,UnresolvedLoader;
    internal void RecoverMarker(){
        if(markers.Count==0)return;
        if(markers.Count!=1){NoteGap(ScanGap.Layout);UnresolvedLoader=true;DiscoveryNote="Multiple Encore markers. Check game files before launch.";return;}
        string path=Path.GetDirectoryName(markers[0]);
        if(Dir!=null&&SamePath(path,Dir))return;
        // Keep a changed layout visible, never infer a new installation target from a marker.
        NoteGap(ScanGap.Layout);UnresolvedLoader=true;
        Dir=path;Exe=null;Discovered=EncoreReady=false;
        DiscoveryNote="Encore marker found but the launch path changed. Verify game files before playing.";
    }
    internal bool HasLoader(string dir){return LoaderName(dir)!=null;}
    internal string LoaderName(string dir){bool helper;return LoaderName(dir,false,out helper);}
    internal string LoaderName(string dir,bool externalProfile,out bool helper,string leaving=null){
        helper=false;
        if(dir==null)return null;
        foreach(var name in new[]{"version.dll","winmm.dll","dbghelp.dll","dinput8.dll","dxgi.dll","d3d12.dll","dsound.dll","dwmapi.dll","winhttp.dll","ue4ss","rtx-encore.dll","RTX-Unlocker.json","RTX-Unlocker.jsonc","DLSSG-Transfusion.json"}){
            string path=Path.Combine(dir,name);
            if(!Exists(path)||SamePath(leaving,path))continue;
            if(externalProfile&&name=="dbghelp.dll"&&NvidiaFile.WindowsDebugHelper(path)){helper=true;continue;}
            return name;
        }
        return Directory.EnumerateFiles(dir,"*.asi").Where(p=>!SamePath(leaving,p)&&(!externalProfile||!AudioCodec(p))).Select(Path.GetFileName).FirstOrDefault();
    }
    // Miles codecs use the ASI extension too. Only the standalone external
    // scaler may discount these. In-game loader checks remain unchanged.
    internal static bool AudioCodec(string path){
        if(!new[]{"binkawin.asi","mssmp3.asi","mssvoice.asi"}.Contains(Path.GetFileName(path),StringComparer.OrdinalIgnoreCase)||
            !SteamInstall.Regular(path)||new FileInfo(path).Length>524288||
            !SteamInstall.Regular(Path.Combine(Path.GetDirectoryName(path),"mss32.dll")))return false;
        string data=System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(path));
        return data.StartsWith("MZ",StringComparison.Ordinal)&&data.Contains("ASI_stream_open")&&
            data.Contains("ASI_stream_process")&&data.Contains("ASI_stream_close");
    }
    internal string SteamBase;
    internal bool Discovered,EncoreReady,Ambiguous,Inferred;
    internal string DiscoveryNote="",SrFile;
    bool streamlineSR;
    readonly List<string> fgFiles=new List<string>(),slFiles=new List<string>(),srFiles=new List<string>(),markers=new List<string>();
    internal bool FGPair {get{return fgFiles.Count==1&&slFiles.Count==1&&
        SamePath(Path.GetDirectoryName(fgFiles[0]),Path.GetDirectoryName(slFiles[0]));}}
    internal bool SignedPair(){
        return FGPair&&fgFiles.Concat(slFiles).All(f=>SteamInstall.Regular(f)&&X64(f,true)&&NvidiaFile.Trusted(f));
    }
    internal string FGDescription {get{
        if(Deferred||Incomplete||Ambiguous)return "";
        if(FoundFG)return FGPair?"DLSS Frame Generation and Streamline files found.":"DLSS FG library found. No unique matching Streamline pair.";
        if(FoundSR&&AppId=="2627260"&&Install!=null&&Install.Build=="22187166")
            return "DLSS upscaling only. Updating Streamline cannot add this game's missing FG integration. Use LSFG Adaptive.";
        if(FoundSR&&streamlineSR)return "DLSS upscaling and Streamline found. Encore skips added FG here. Use LSFG Adaptive if no other generator is active.";
        return FoundSR?"DLSS upscaling found. No DLSS FG library detected.":"";
    }}
    internal bool ListedTitle {get{string id;return !Inferred&&Exe!=null&&Reviewed.TryGetValue(Path.GetFileName(Exe),out id)&&id==AppId;}}
    internal bool Identified {get{return ListedTitle||Discovered;}}
    void StartProbe(){
        RuntimeFiles.Clear();LayoutMatched=false;
        if(Learned){Exe=Dir=Plugin=null;RendererProof="";}
        binaries.Clear();ExternalTarget=false;fgFiles.Clear();slFiles.Clear();srFiles.Clear();markers.Clear();
        streamlineSR=HasInputProxy=false;SrFile=null;DiscoveryNote="";UnresolvedLoader=Discovered=EncoreReady=false;
    }
    void Collect(string name,string path){
        if(RuntimeSet.Component(name))RuntimeFiles.Add(path);
        if(name=="dinput8.dll")HasInputProxy=true;
        if((Install!=null||QueuedForScaling!=null)&&name.EndsWith(".exe")&&SteamInstall.Regular(path))binaries.Add(path);
        if(name=="nvngx_dlssg.dll")fgFiles.Add(path);
        if(name=="sl.dlss_g.dll")slFiles.Add(path);
        if(name=="sl.dlss.dll"||name=="sl.interposer.dll")streamlineSR=true;
        if(name=="nvngx_dlss.dll")srFiles.Add(path);
        if(name=="framedeck-encore.txt")markers.Add(path);
    }
    internal static bool X64(string path,bool dll){
        if(!SteamInstall.Regular(path))return false;
        CheckPath(Path.GetDirectoryName(path));
        using(var r=new BinaryReader(File.OpenRead(path)))return X64(r,dll);
    }
    internal static bool X64(BinaryReader r,bool dll){
        var s=r.BaseStream;if(s.Length<128||r.ReadUInt16()!=0x5a4d)return false;
        s.Position=60;int offset=r.ReadInt32();if(offset<64||offset>s.Length-26)return false;
        s.Position=offset;if(r.ReadUInt32()!=0x4550||r.ReadUInt16()!=0x8664)return false;
        s.Position=offset+22;int flags=r.ReadUInt16();
        return (flags&2)!=0&&((flags&8192)!=0)==dll&&r.ReadUInt16()==0x20b;
    }
    static bool SamePath(string a,string b){return String.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
    internal string LaunchTarget(){
        var files=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var raw in Info.LaunchFiles){
            var rel=raw.Replace('/','\\');
            if(rel.StartsWith(@".\"))rel=rel.Substring(2);
            // Some Unreal manifests name both a root stub and its exact shipping EXE.
            // Compare against the scanned path, never combine a rooted manifest path.
            if(Shipping.Count==1&&Catalog.Under(Shipping[0],Root)&&
                SamePath(rel.TrimStart('\\'),Shipping[0].Substring(Root.TrimEnd('\\').Length+1))&&
                !rel.StartsWith(@"\\")&&Info.LaunchFiles.Any(f=>f.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)&&
                    f.IndexOfAny(Path.GetInvalidFileNameChars())<0&&SamePath(rel.TrimStart('\\'),
                    Path.GetFileNameWithoutExtension(f)+@"\Binaries\Win64\"+Path.GetFileNameWithoutExtension(f)+"-Win64-Shipping.exe")))continue;
            if(Path.IsPathRooted(rel)||rel.Split('\\').Any(x=>x.Length==0||x.EndsWith(".")||x!=x.Trim()||x.IndexOfAny(Path.GetInvalidFileNameChars())>=0))return null;
            string name=Path.GetFileName(rel).ToLowerInvariant();
            if(!name.EndsWith(".exe")||new[]{"server","launch","editor","setup","uninstall","config","tool","crash","update","redist","benchmark","helper","anticheat","shipping_cmd","protected","bootstrap","diagnostic","cmd.exe","powershell"}.Any(name.Contains))return null;
            var path=Path.Combine(Root,rel);
            if(!Catalog.Under(path,Root))return null;
            // Steam can list absent internal profiling builds next to the retail EXE.
            // Unknown alternatives and installed debug builds still require review.
            if((SamePath(rel,@"profile\Game_x64_prof.exe")||SamePath(rel,@"development\Game_x64_dev.exe"))&&
                !Exists(Path.GetDirectoryName(path)))continue;
            files.Add(path);
        }
        if(files.Count!=1||Shipping.Count>1)return null;
        string direct=files.Single();
        if(!X64(direct,false))return null;
        if(Shipping.Count==0||SamePath(Shipping[0],direct))return direct;
        // Unreal's launcher stub and a single matching project binary.
        var exe=Shipping[0];string project=Path.GetFileNameWithoutExtension(direct);
        var expected=Path.Combine(Root,project,@"Binaries\Win64",project+"-Win64-Shipping.exe");
        return SamePath(Path.GetDirectoryName(direct),Root)&&SamePath(exe,expected)&&X64(exe,false)?exe:null;
    }
    internal string MatchLayout(){
        if(Install==null||Ambiguous||Deferred||Incomplete||AppId!=Info.Id)return "A unique, fully installed game build is required.";
        if(Launcher==null)Install.RequireCurrent(this);
        else if(Launcher.Store=="Xbox")return "Xbox package. External LSFG only.";
        string target=LaunchTarget();
        if(target==null)return "The launcher did not identify one x64 game executable.";
        string dir=Path.GetDirectoryName(target);
        if(markers.Count>1||markers.Count==1&&!SamePath(markers[0],Path.Combine(dir,"FrameDeck-Encore.txt")))return "An existing Encore marker needs review.";
        if(Exe!=null&&!SamePath(target,Exe))return "The game executable changed. Rescan before setup.";
        Inferred=true;Exe=target;Dir=dir;
        if(!Info.Eligible||Blocked)return "Requires offline-only single-player evidence without anti-cheat.";
        if(fgFiles.Count!=1||slFiles.Count!=1||!SamePath(Path.GetDirectoryName(fgFiles[0]),Path.GetDirectoryName(slFiles[0])))
            return "Needs one matching Streamline and DLSS-G folder.";
        string plugin=Path.GetDirectoryName(fgFiles[0]);
        string rel=plugin.Substring(Root.Length).Trim('\\');
        if(!SamePath(plugin,dir)&&!SamePath(plugin,Path.Combine(dir,"Streamline"))&&
            !SamePath(plugin,Path.Combine(dir,@"Streamline\x64"))&&
            !Regex.IsMatch(rel,@"^(?:[^\\]+\\)?Plugins\\(?:Runtime\\)?(?:NVIDIA\\)?Streamline(?:Core|Subset)?\\Binaries\\ThirdParty\\Win64$",RegexOptions.IgnoreCase))
            return "Plugin path needs review.";
        Plugin=plugin;
        if(!X64(slFiles[0],true)||!X64(fgFiles[0],true))return "Unverified x64 graphics runtime.";
        if(srFiles.Count==1&&X64(srFiles[0],true)&&NvidiaFile.Trusted(srFiles[0]))SrFile=srFiles[0];
        return "";
    }
    void DiscoverEncore(){
        if(!ListedTitle&&Install!=null&&markers.Count!=0)Inferred=true;
        if(ListedTitle||(!FoundFG&&markers.Count==0)||Install==null)return;
        DiscoveryNote=MatchLayout();
        if(DiscoveryNote!="")return;
        LayoutMatched=true;
        if(!Encore.Candidate(this)){DiscoveryNote="The installed plugin versions are outside Encore’s supported range.";return;}
        if(!NvidiaFile.Trusted(slFiles[0])||!NvidiaFile.Trusted(fgFiles[0])){
            DiscoveryNote="Could not verify the NVIDIA signatures on both plugins.";return;
        }
        Discovered=true;
    }
    internal bool VerifiedPlugins(){
        if(!Encore.Candidate(this))return false;
        foreach(var file in new[]{"nvngx_dlssg.dll","sl.dlss_g.dll"}){
            string path=Path.Combine(Plugin,file);
            if(!X64(path,true)||!NvidiaFile.Trusted(path))return false;
        }
        return true;
    }
    internal void GuardEncore(bool prior=false,bool coexist=false){
        if(Learned)throw new IOException("Observed renderers only support external profiles.");
        if(ListedTitle){
            Guard(false,prior,coexist);
            if(Watched&&!VerifiedPlugins())throw new IOException("Both NVIDIA signatures are required for automatic installation.");
            return;
        }
        if(prior||coexist||Install==null)throw new IOException("Existing loaders require review.");
        string original=Exe;
        Probe();
        if(!Discovered||!SamePath(Exe,original)||!Info.Eligible||Blocked||Incomplete||OtherGenerator||markers.Count!=0)
            throw new IOException(DiscoveryNote!=""?DiscoveryNote:"Game identity, eligibility or loader state changed.");
        Basic(false,false,false);
    }
}
