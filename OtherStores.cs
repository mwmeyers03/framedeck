using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

// Resolve launcher products without sending the library, account names or paths anywhere.
static class OtherStores {
    static bool Eq(string a,string b){return String.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
    static string Plain(string s){return Regex.Replace((s??"").ToLowerInvariant(),"[^a-z0-9]","");}
    internal static bool Scoped(string file,string[] drives){
        return !String.IsNullOrEmpty(file)&&Regex.IsMatch(file,@"^[a-zA-Z]:\\")&&file.Length<=256&&
            file.IndexOfAny(new[]{';','*','?','"','|','<','>'})<0&&file.IndexOf(':',2)<0&&
            !file.Split('\\').Skip(1).Any(x=>x.Length==0||x.Trim()!=x||x.EndsWith("."))&&
            drives.Any(d=>Catalog.Under(file,d))&&!file.Split('\\').Contains("steamapps",StringComparer.OrdinalIgnoreCase)&&
            !Catalog.Under(file,Environment.GetFolderPath(Environment.SpecialFolder.Windows));
    }
    internal static bool RenderName(string exe){
        string stem=Path.GetFileNameWithoutExtension(exe).ToLowerInvariant();
        return Eq(Path.GetExtension(exe),".exe")&&stem.Length>0&&!Game.ProtectionMarker(stem+".exe")&&
            !new[]{"overlay","eosservice","epiconlineservices","easy_anti_cheat","helper","redist","server","tool","launch","updat","patcher","anticheat","crash","unins","install","setup","reporter","bootstrap","diagnostic","benchmark","config","protected","activation","vc_redist","unitybug","eossdk","prereq","editor","easyanticheat","losslessscaling","commandlet","powershell","framedeck"}.Any(stem.Contains)&&
            !new[]{"cmd","rundll32","explorer","eden","lichii","vodka","gta5","steam","msedge","chrome","firefox","discord","javaw","python","dotnet"}.Contains(stem);
    }
    internal static IEnumerable<string> ShortcutFiles(byte[] input){
        // Read only the NUL-terminated executable field, never options, tokens or arguments.
        var text=Encoding.UTF8.GetString(input);
        foreach(Match m in Regex.Matches(text,"\\x01exe\\x00\"?([a-z]:\\\\[^\\x00\"]{1,248}\\.exe)\"?\\x00",RegexOptions.IgnoreCase))
            yield return m.Groups[1].Value;
    }
    static IEnumerable<LauncherEntry> Shortcuts(string common,string[] drives){
        var users=Path.GetFullPath(Path.Combine(common,@"..\..\userdata"));
        if(!drives.Any(d=>Catalog.Under(users,d))||!Directory.Exists(users))yield break;
        Game.CheckPath(users);
        foreach(var user in Directory.EnumerateDirectories(users).Where(x=>Regex.IsMatch(Path.GetFileName(x),@"^\d+$")).Take(50)){
            string dir=Path.Combine(user,"config");
            if(!Directory.Exists(dir))continue;
            Game.CheckPath(dir);
            string file=Path.Combine(dir,"shortcuts.vdf");
            if(!SteamInstall.Regular(file)||new FileInfo(file).Length>4194304)continue;
            foreach(string exe in ShortcutFiles(File.ReadAllBytes(file))){
                if(!Scoped(exe,drives)||!RenderName(exe))continue;
                string root=Path.GetDirectoryName(exe);
                if(Directory.GetParent(root)==null||Regex.IsMatch(root,@"\\(Desktop|Downloads|Documents|AppData|Program Files( \(x86\))?|Games|Users|Pictures|Temp)$",RegexOptions.IgnoreCase)||
                    Regex.IsMatch(root,@"\\(Windows|AppData|ProgramData|WindowsApps)\\",RegexOptions.IgnoreCase))continue;
                if(!Directory.Exists(root))continue;
                Game.CheckPath(root);
                if(SteamInstall.Regular(exe))yield return new LauncherEntry{Root=root,Exe=exe,Name=Path.GetFileNameWithoutExtension(exe),Store="Shortcut"};
            }
        }
    }
    internal static SteamInstall Map(LauncherEntry a){
        string identity=a.Store+"\n"+a.Root.ToUpperInvariant();
        string version=(a.Id??"")+"\n"+a.Name+"\n"+a.Build+"\n"+Directory.GetCreationTimeUtc(a.Root).Ticks;
        if(a.Exe!=null){
            var exe=new FileInfo(a.Exe);
            if(a.Store=="GOG"||a.Store=="Epic"){
                foreach(string n in new[]{"nvngx_dlssg.dll","sl.dlss_g.dll"}){
                    string dll=Path.Combine(exe.DirectoryName,n);
                    if(SteamInstall.Regular(dll))version+="\n"+n+File.GetLastWriteTimeUtc(dll).Ticks;
                }
            }
            if(exe.Exists)version+="\n"+a.Exe+"\n"+exe.Length+"\n"+exe.LastWriteTimeUtc.Ticks;
        }
        using(var sha=SHA256.Create()){
            // Separate numeric namespace for per-install test history. Never presented as a Steam ID.
            uint id=BitConverter.ToUInt32(sha.ComputeHash(Encoding.UTF8.GetBytes(identity)),0)|0xc0000000U;
            return (new SteamInstall{Launcher=a,Id=id.ToString(),Root=a.Root,Name=a.Name,Build=BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(version)))}).FromDiscovery();
        }
    }
    internal static List<SteamInstall> Read(string common,string[] drives,List<Game> notices=null,ScanRun.IndexTrace trace=null){
        var raw=LauncherIndex.Read(common,drives,notices,trace);
        if(trace!=null)trace.Enter(ScanRun.IndexTrace.Source.Mapping);
        var result=ResolveRoots(raw.Concat(Shortcuts(common,drives)),drives);
        if(trace!=null)trace.End(System.Diagnostics.Stopwatch.GetTimestamp());
        return result;
    }
    // The same two roots meet repeatedly during one serial planning pass.
    // Memoize only their ordinal spelling and lexical expansion, never a
    // file result, a launch decision, an installation or a security check.
    internal sealed class RootComparisons {
        sealed class Normal {
            internal readonly string Full,Prefix;
            internal Normal(string path){
                Full=Path.GetFullPath(path);
                Prefix=Catalog.FolderPrefix(Full);
            }
        }
        readonly Dictionary<string,Normal> paths=new Dictionary<string,Normal>(StringComparer.Ordinal);
        internal int Count {get{return paths.Count;}}
        Normal Lookup(string path){
            Normal normal;
            if(paths.TryGetValue(path,out normal))return normal;
            normal=new Normal(path);
            // Preserve drive-relative, device, UNC and short-name handling
            // by expanding these inputs at every comparison.
            if(paths.Count<1024&&path.Length>=3&&path.Length<=260&&path[1]==':'&&path[2]=='\\'&&
                (path[0]>='A'&&path[0]<='Z'||path[0]>='a'&&path[0]<='z')&&path.IndexOf('~')<0)
                paths.Add(path,normal);
            return normal;
        }
        internal bool Under(string dir,string root){
            var prefix=Lookup(root).Prefix;
            return Lookup(dir).Full.StartsWith(prefix,StringComparison.OrdinalIgnoreCase);
        }
    }
    internal static List<SteamInstall> ResolveRoots(IEnumerable<LauncherEntry> rows,string[] drives){
        var chosen=new Dictionary<string,LauncherEntry>(StringComparer.OrdinalIgnoreCase);
        var roots=new RootComparisons();
        foreach(var item in rows.OrderBy(a=>a.Store=="Shortcut"?2:a.Store=="Local"?1:0)){
            if(!Scoped(item.Root,drives)||String.IsNullOrWhiteSpace(item.Name)||!Directory.Exists(item.Root))continue;
            if(item.Store=="Epic"&&item.Id==null&&Directory.Exists(Path.Combine(item.Root,@".egstore\bps")))continue;
            LauncherEntry prior;
            if(chosen.TryGetValue(item.Root,out prior)){
                if(item.Store=="Shortcut"||item.Store=="Local")continue;
            }else if(chosen.Keys.Any(p=>roots.Under(item.Root,p)||roots.Under(p,item.Root)))continue;
            Game.CheckPath(item.Root);
            if(item.Exe!=null&&(!Scoped(item.Exe,drives)||!Catalog.Under(item.Exe,item.Root)))continue;
            if(item.Exe!=null&&Directory.Exists(Path.GetDirectoryName(item.Exe)))Game.CheckPath(Path.GetDirectoryName(item.Exe));
            chosen[item.Root]=prior==null?item:LauncherEntry.Resolve(prior,item);
        }
        return chosen.Values.Select(Map).ToList();
    }
    [DataContract] sealed class GogInfo {
        [DataMember] public string gameId {get;set;}
        [DataMember] public string rootGameId {get;set;}
        [DataMember] public string name {get;set;}
    }
    internal static bool Offline(LauncherEntry a,string target,string steamBase){
        if(target==null||!Eq(target,a.Exe)||!Catalog.Under(target,a.Root))return false;
        if(a.Store=="GOG"){
            if(!Regex.IsMatch(a.Id??"",@"^\d+$"))return false;
            var path=Path.Combine(a.Root,"goggame-"+a.Id+".info");
            if(!SteamInstall.Regular(path)||new FileInfo(path).Length>1048576)return false;
            GogInfo product;
            try{using(var f=File.OpenRead(path))product=(GogInfo)new DataContractJsonSerializer(typeof(GogInfo)).ReadObject(f);}
            catch(SerializationException){return false;}
            if(product==null||a.Id!=product.gameId||a.Id!=product.rootGameId||Plain(product.name)!=Plain(a.Name))return false;
            if(a.Id=="1423049311"&&Plain(a.Name)=="cyberpunk2077"&&Eq(target,Path.Combine(a.Root,@"bin\x64\Cyberpunk2077.exe")))return true;
            if(a.Id=="1495134320"&&Plain(a.Name).StartsWith("thewitcher3wildhunt")&&Eq(target,Path.Combine(a.Root,@"bin\x64_dx12\witcher3.exe")))return true;
        }else if(a.Store!="Epic"||String.IsNullOrEmpty(a.Id)||!Directory.Exists(Path.Combine(a.Root,".egstore")))return false;
        // Cross-store records are evidence only when title AND the reviewed renderer agree.
        string id;
        if(steamBase==null||!Game.Reviewed.TryGetValue(Path.GetFileName(target),out id))return false;
        SteamInfo info;
        return SteamInfo.Load(steamBase,new HashSet<string>{id}).TryGetValue(id,out info)&&info.Eligible&&
            Plain(a.Name).Length>=4&&Plain(info.Name)==Plain(a.Name)&&
            info.LaunchFiles.Any(p=>Eq(p.Replace('/','\\'),target.Substring(a.Root.Length+1)));
    }
    internal static void Current(Game g){
        var fresh=Read(Path.Combine(g.SteamBase,@"steamapps\common"),new[]{Path.GetPathRoot(g.Root),Path.GetPathRoot(g.SteamBase)}).SingleOrDefault(x=>x.Id==g.AppId);
        if(!MatchesCurrent(g,fresh))throw new IOException("The launcher registration changed. Check the install location and press F5 to rescan.");
    }
    internal static bool MatchesCurrent(Game g,SteamInstall fresh){
        if(g.Install==null||g.Install.Discovery==null||!g.Install.Discovery.Matches(g)||fresh==null||
            fresh.Launcher==null||fresh.Launcher.Conflict||fresh.Id!=g.AppId||fresh.Key!=g.Install.Key||!Eq(fresh.Root,g.Root))return false;
        return g.Install.Discovery.Matches(new Game{Root=fresh.Root,AppId=fresh.Id,Install=fresh});
    }
    internal static Game Inspect(string common,SteamInstall item,Lossless ls,bool browse=false){
        var g=Create(common,item,browse);
        InspectFolder(g);
        MatchProfile(g,ls);
        return g;
    }
    static Game Create(string common,SteamInstall item,bool browse){
        var g=new Game{Install=item,Name=item.Name,Root=item.Root,Library=item.Library,AppId=item.Id,Inferred=true,
            BrowseOnly=browse,SteamBase=common==null?null:Path.GetFullPath(Path.Combine(common,@"..\..")),Info=new SteamInfo{Id=item.Id,Name=item.Name,Type="Game"}};
        if(g.StoreConflict){
            g.Ambiguous=g.Blocked=true;
            g.Features="Registration conflict";
            g.Reason=g.Launcher.ConflictDetail;
        }
        return g;
    }
    static void InspectFolder(Game g){
        if(g.StoreConflict)return;
        g.Inspect(true);
        if(g.Recomp)try{g.LastRun=RecompSession.Read(g,null);}catch(Exception ex){if(Game.DiskFault(ex))throw;}
    }
    static void MatchProfile(Game g,Lossless ls){
        if(g.StoreConflict)return;
        if(ls!=null)g.Name=ls.LauncherName(g);g.ReadProfile(ls);
    }
    // A plain folder scan often precedes a richer store record. Never drop
    // a Steam manifest, a desktop profile or a managed installation.
    internal static bool Placeholder(Game g,SteamInstall item){
        if(g.Root==null||g.AppId!=null||g.Install!=null||g.Desktop||g.HasEncore||g.ListedManaged||
           g.Current!=0||g.CanChange||g.RestoreOriginals||g.Ambiguous||g.Incomplete)return false;
        return Eq(g.Root,item.Root)||g.Deferred&&Catalog.Under(g.Root,item.Root)||
            item.Launcher.Store=="Xbox"&&g.Exe==null&&Eq(Path.GetDirectoryName(item.Root),g.Root)&&
            Eq(Path.GetFileName(item.Root),"Content");
    }
    internal static bool CanReplacePlaceholder(Game g,Game changed){
        return changed.Launcher!=null&&changed.Root!=null&&changed.Install.Root!=null&&
            Placeholder(g,changed.Install)&&(g.External==""||changed.External!="")&&(!g.Blocked||changed.Blocked);
    }
    // A library search does not enroll games in setup, watch or live tests.
    // Always build the replacement separately. Keep the existing inventory on error.
    internal static List<Game> Browse(string common,string[] drives,IEnumerable<Game> current,
        IEnumerable<SteamInstall> items,IEnumerable<Game> notices,Lossless ls){
        var result=current.Where(g=>!g.BrowseOnly).ToList();
        string metadata=drives.Any(d=>Catalog.Under(common,d))?common:null;
        var roots=new RootComparisons();
        foreach(var item in items){
            if(item.Launcher==null||!Scoped(item.Root,drives)||result.Any(g=>g.AppId==item.Id))continue;
            var overlap=result.Where(g=>g.Root!=null&&(Eq(g.Root,item.Root)||roots.Under(item.Root,g.Root)||roots.Under(g.Root,item.Root))).ToArray();
            if(overlap.Any(g=>!Placeholder(g,item)))continue;
            var game=Inspect(metadata,item,ls,true);
            Deck.SnapshotMod(game);
            if(overlap.Any(g=>g.External!=""&&game.External==""||g.Blocked&&!game.Blocked))continue;
            foreach(var old in overlap)result.Remove(old);
            result.Add(game);
        }
        foreach(var g in notices.Where(g=>g.RecompListing&&g.Deferred)){
            g.BrowseOnly=true;result.Add(g);
        }
        return result;
    }
    internal static List<Game> Browse(string common,string[] drives,IEnumerable<Game> current){
        var notices=new List<Game>();
        var items=Read(common,drives,notices);
        var ls=File.Exists(Lossless.FileName)?Lossless.Survey(Lossless.FileName):null;
        return Browse(common,drives,current,items,notices,ls);
    }
    internal static void Merge(string common,List<Game> games,IEnumerable<SteamInstall> items){
        MergeWithProgress(common,games,items,null);
    }
    internal static void MergeWithProgress(string common,List<Game> games,IEnumerable<SteamInstall> items,ScanRun progress){
        var entries=items.ToList();
        if(entries.Count==0)return;
        long started=System.Diagnostics.Stopwatch.GetTimestamp();
        var ls=File.Exists(Lossless.FileName)?Lossless.Survey(Lossless.FileName):null;
        MergeBatch(common,games,entries,ls,progress,InspectFolder,started);
    }
    // Only independent, unpublished game objects go to the folder workers.
    // Keep the profile reader single-threaded, and preserve discovery order.
    internal static void MergeBatch(string common,List<Game> games,List<SteamInstall> items,
        Lossless ls,ScanRun progress,Action<Game> inspect,long started=0){
        var roots=new RootComparisons();
        MergeCore(common,games,items,ls,progress,inspect,started,roots.Under);
    }
#if FRAMEDECK_TEST
    internal static void MergeDirect(List<Game> games,List<SteamInstall> items,Lossless ls,ScanRun progress,Action<Game> inspect){
        MergeCore(null,games,items,ls,progress,inspect,0,Catalog.Under);
    }
#endif
    static void MergeCore(string common,List<Game> games,List<SteamInstall> items,
        Lossless ls,ScanRun progress,Action<Game> inspect,long started,Func<string,string,bool> under){
        long loaded=System.Diagnostics.Stopwatch.GetTimestamp(),folders=0,ordered=0;
        if(started==0)started=loaded;
        var result=new List<Game>(games);
        var pending=new List<Game>();
        if(progress!=null)progress.LauncherBatch(items.Count);
        // Only overlap extra work for an unclaimed desktop scan on the system volume.
        string system=Path.GetPathRoot(Environment.SystemDirectory);
        bool local=progress!=null&&progress.CanOverlapLaunchers&&Environment.ProcessorCount>=4&&
            items.All(item=>item.Root!=null&&Catalog.Under(item.Root,system));
        var replacements=new Dictionary<Game,Game[]>();
        Action<Game> read=g=>{
            long at=System.Diagnostics.Stopwatch.GetTimestamp();
            try{if(!g.StoreConflict)inspect(g);}
            finally{if(progress!=null)progress.StoreFolders.Record(at,g);}
            if(progress!=null)progress.Advance();
        };
        Action<Game> match=g=>{
            long at=System.Diagnostics.Stopwatch.GetTimestamp();
            try{MatchProfile(g,ls);}
            finally{if(progress!=null)progress.StoreProfiles.Record(at);}
        };
        Action flush=delegate{
            if(pending.Count==0)return;
            bool active=local&&progress.CanOverlapLaunchers;
            bool grouped=active&&pending.Count(g=>!g.StoreConflict)>1;
            if(active&&pending.Count>1)progress.LauncherGroup(grouped&&pending.Count<6,replacements.Count);
            long before=System.Diagnostics.Stopwatch.GetTimestamp();
            if(!active&&replacements.Count!=0){
                foreach(var g in pending)read(g);
            }else Catalog.InspectGames(pending,read,launcherGroup:grouped?progress:null);
            long joined=System.Diagnostics.Stopwatch.GetTimestamp();
            folders+=joined-before;
            // Publish in original order. Never share the profile reader or remove
            // an existing entry before rechecking its preservation requirements.
            foreach(var g in pending){
                match(g);
                Game[] prior;
                if(replacements.TryGetValue(g,out prior)){
                    if(prior.Any(old=>!CanReplacePlaceholder(old,g)))continue;
                    foreach(var old in prior)result.Remove(old);
                }
                result.Add(g);
            }
            ordered+=System.Diagnostics.Stopwatch.GetTimestamp()-joined;
            replacements.Clear();
            pending.Clear();
        };
        foreach(var item in items){
            // Resolve duplicates and nested roots against the actual winning entry.
            if(pending.Any(g=>g.AppId==item.Id||Eq(g.Root,item.Root)||
                under(item.Root,g.Root)||under(g.Root,item.Root)))flush();
            if(result.Any(g=>g.AppId==item.Id||g.AppId!=null&&g.Root!=null&&(Eq(g.Root,item.Root)||under(item.Root,g.Root)))){if(progress!=null)progress.Advance();continue;}
            var overlap=result.Where(g=>g.AppId==null&&g.Root!=null&&(Eq(g.Root,item.Root)||g.Deferred&&under(g.Root,item.Root))).ToArray();
            if(overlap.Any(g=>!Placeholder(g,item))){if(progress!=null)progress.Advance();continue;}
            var changed=Create(common,item,false);
            if(overlap.Length>0){
                // A non-startup replacement stays a one-item barrier. Duplicate IDs
                // and nested roots always drain the previous group above.
                bool group=local&&progress.CanOverlapLaunchers;
                if(!group)flush();
                replacements.Add(changed,overlap);
                pending.Add(changed);
                if(!group)flush();
            }else pending.Add(changed);
        }
        flush();
        games.Clear();
        games.AddRange(result);
        if(progress!=null)progress.RecordMerge(loaded-started,folders,ordered,System.Diagnostics.Stopwatch.GetTimestamp()-started);
    }
}

partial class Game {
    internal LauncherEntry Launcher {get{return Install==null?null:Install.Launcher;}}
    internal bool StoreConflict { get { return Launcher!=null&&Launcher.Conflict; } }
    internal string Platform {get{return RecompListing?"RecompLauncher":Launcher!=null?Launcher.Store:AppId==null?"Local":"Steam";}}
    // Discovery and Recomp both populate this list. Keep the scan order
    // (including duplicates) for discovery, and index only the filename.
    // A name match can veto inspection but never proves a renderer path.
    sealed class Executables : IEnumerable<string> {
        readonly List<string> paths=new List<string>();
        readonly HashSet<string> names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        internal void Add(string path){
            string name=Path.GetFileName(path);
            lock(paths){names.Add(name);paths.Add(path);}
        }
        internal void Clear(){
            lock(paths){paths.Clear();names.Clear();}
        }
        internal bool HasName(string name){lock(paths)return names.Contains(name);}
        internal bool HasPath(string path){
            lock(paths){
                foreach(var file in paths)if(SamePath(file,path))return true;
                return false;
            }
        }
        public IEnumerator<string> GetEnumerator(){return paths.GetEnumerator();}
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator(){return GetEnumerator();}
    }
    readonly Executables binaries=new Executables();
    internal bool ExternalTarget;
    internal void ResolveLauncher(){
        ExternalTarget=false;
        string before=Exe;Exe=Dir=Plugin=null;
        Info.LaunchFiles.Clear();Info.Tags.Clear();Info.OfflineEvidence=false;
        var a=Launcher;
        if(Incomplete||Blocked||a==null)return;
        var possible=binaries.Where(OtherStores.RenderName).Where(p=>!Regex.IsMatch(p,@"\\(Engine|Redist|Support|_CommonRedist|Tools|Extras|ThirdParty|\.egstore|__Installer)\\",RegexOptions.IgnoreCase)).ToArray();
        var direct=possible.FirstOrDefault(p=>SamePath(p,a.Exe));
        var top=possible.Where(p=>SamePath(Path.GetDirectoryName(p),Root)).ToArray();
        if(Shipping.Count==1&&possible.Contains(Shipping[0])&&a.Store!="Xbox")direct=Shipping[0];
        else if(Shipping.Count>1)return;
        if(direct==null&&a.Exe==null&&a.Store!="Xbox"&&a.Store!="Shortcut"){
            if(top.Length==1)direct=top[0];
            else if(possible.Length==1)direct=possible[0];
        }
        if(direct==null||!SteamInstall.Regular(direct)||before!=null&&!SamePath(before,direct))return;
        string bin=Path.GetDirectoryName(direct);
        bool engine=Shipping.Count==1||File.Exists(Path.Combine(bin,"UnityPlayer.dll"))||
            Directory.Exists(Path.Combine(bin,Path.GetFileNameWithoutExtension(direct)+"_Data"))||
            File.Exists(Path.Combine(bin,"GameAssembly.dll"))||File.Exists(Path.Combine(bin,"nvngx_dlss.dll"));
        if((a.Store=="Local"||a.Store=="Shortcut")&&!engine)return;
        // Xbox packages can deny binary reads. Only use a single manifest-declared
        // regular file for an external profile, never for a DLL or a launch.
        if(a.Store=="Xbox"){
            if(String.IsNullOrEmpty(a.Id)||!SamePath(a.Exe,direct)||!SteamInstall.Regular(Path.Combine(Root,"MicrosoftGame.config")))return;
        }else if(!X64(direct,false)&&!X86(direct))return;
        Exe=direct;Dir=bin;
        Info.LaunchFiles.Add(direct.Substring(Root.Length+1));
        if(a.Store!="Xbox"&&FoundFG&&OtherStores.Offline(a,direct,SteamBase)){Info.Tags.Add(2);Info.OfflineEvidence=true;}
        UnresolvedLoader=HasLoader(bin);
        ExternalTarget=!UnresolvedLoader&&!OtherGenerator;
    }
    internal static bool X86(string path){
        if(!SteamInstall.Regular(path))return false;
        using(var r=new BinaryReader(File.OpenRead(path))){
            var s=r.BaseStream;if(s.Length<128||r.ReadUInt16()!=0x5a4d)return false;
            s.Position=60;int offset=r.ReadInt32();if(offset<64||offset>s.Length-26)return false;
            s.Position=offset;if(r.ReadUInt32()!=0x4550||r.ReadUInt16()!=0x14c)return false;
            s.Position=offset+22;return (r.ReadUInt16()&8194)==2&&r.ReadUInt16()==0x10b;
        }
    }
}
