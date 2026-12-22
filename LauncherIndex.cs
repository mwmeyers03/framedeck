using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Win32;

// Launcher evidence is inventory only. It confers no permission to modify a title.
sealed class LauncherEntry {
    internal string Store,Id,Name,Root,Exe,Build,Expected,Repo,Release,EpicInstall,EpicImage,EpicCover;
    internal bool EstimatedBuild;
    internal string[] ConflictingStores;
    internal string[] ReusedProviders;
    internal string ConflictTitle { get { return ReusedProviders==null?"Conflicting registrations":"Multiple install folders"; } }
    internal bool Conflict { get { return ConflictingStores!=null; } }
    internal string ConflictDetail {
        get {
            if(!Conflict)return "";
            if(ReusedProviders!=null)
                return String.Join(" and ",ReusedProviders)+(ReusedProviders.Length==1?" lists":" list")+
                    " the same game ID in multiple folders. Confirm the current install location in the launcher, then press F5 to rescan.";
            string reason=ConflictingStores.Length>1?String.Join(" and ",ConflictingStores)+" claim the same folder.":
                ConflictingStores[0]+" has different registrations for the same folder.";
            return reason+" Check the install location in each launcher, then press F5 to rescan.";
        }
    }
    int Priority {
        get {
            if(Store=="Shortcut")return 0;
            if(Store=="Local"||Store=="Epic"&&String.IsNullOrEmpty(Id))return 1;
            return 2;
        }
    }
    // Keep real registrations ahead of folder hints. A conflicting pair cannot
    // regain launch authority when a later record repeats one of the claims.
    internal static LauncherEntry Resolve(LauncherEntry a,LauncherEntry b){
        if(!String.Equals(a.Root,b.Root,StringComparison.OrdinalIgnoreCase))throw new ArgumentException("Different folders");
        if(a.Priority!=b.Priority)return a.Priority>b.Priority?a:b;
        if(a.Priority<2)return a;
        if(!a.Conflict&&!b.Conflict&&a.Store==b.Store&&a.Id==b.Id&&
            (a.EpicInstall==null||b.EpicInstall==null||a.EpicInstall==b.EpicInstall)&&
            (a.EstimatedBuild||b.EstimatedBuild||a.Build==b.Build)&&
            String.Equals(a.Exe,b.Exe,StringComparison.OrdinalIgnoreCase)){
            if(a.EstimatedBuild!=b.EstimatedBuild)return a.EstimatedBuild?b:a;
            if((a.EpicInstall==null)!=(b.EpicInstall==null))return a.EpicInstall==null?b:a;
            return String.CompareOrdinal(a.Name,b.Name)<=0?a:b;
        }
        var sources=(a.ConflictingStores??new[]{a.Store}).Concat(b.ConflictingStores??new[]{b.Store})
            .Distinct(StringComparer.Ordinal).OrderBy(x=>x,StringComparer.Ordinal).ToArray();
        string root=String.CompareOrdinal(a.Root,b.Root)<=0?a.Root:b.Root;
        return new LauncherEntry { Root=root,Store="Store conflict",Name=Path.GetFileName(root),
            Build="held",ConflictingStores=sources };
    }
}

internal static partial class LauncherIndex {
    [DataContract]
    sealed class EpicItem {
        [DataMember] public string AppName {get;set;}
        [DataMember] public string DisplayName {get;set;}
        [DataMember] public string InstallLocation {get;set;}
        [DataMember] public string LaunchExecutable {get;set;}
        [DataMember] public string AppVersionString {get;set;}
        [DataMember] public string MainGameAppName {get;set;}
        [DataMember] public bool bIsIncompleteInstall {get;set;}
        [DataMember] public bool? bIsApplication {get;set;}
    }
    static readonly StringComparer Paths=StringComparer.OrdinalIgnoreCase;
    static void Attempt(Action work){
        try{work();}
        catch(Exception e){
            if(Game.DiskFault(e))throw;
            if(!(e is IOException||e is UnauthorizedAccessException||e is SecurityException||
                 e is ArgumentException||e is NotSupportedException||e is SerializationException||
                 e is XmlException||e is FormatException))throw;
        }
    }
    static bool Plain(string value){
        return !String.IsNullOrWhiteSpace(value)&&value.Length<=512&&!value.Any(Char.IsControl);
    }
    static string Absolute(string path){
        if(!Plain(path))return null;
        path=path.Replace('/','\\');
        if(!Regex.IsMatch(path,@"^[A-Za-z]:\\"))return null;
        path=path.TrimEnd('\\');
        if(path.Length<4||path.Substring(3).Split('\\').Any(s=>s==""||s!=s.Trim()||s.EndsWith(".")||
            s.IndexOfAny(Path.GetInvalidFileNameChars())>=0))return null;
        return Path.GetFullPath(path);
    }
    static bool Under(string file,string folder){
        return file!=null&&file.StartsWith(folder.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase);
    }
    // Inspect each component in order. Checking only the final entry could follow a
    // junction on an included volume onto an excluded drive before detecting it.
    internal static bool Check(string path,bool folder){
        if(path==null)return false;
        string here=Path.GetPathRoot(path);
        foreach(string part in path.Substring(here.Length).Split('\\')){
            here=Path.Combine(here,part);
            FileAttributes attr;
            try{attr=File.GetAttributes(here);}
            catch(FileNotFoundException){return false;}
            catch(DirectoryNotFoundException){return false;}
            if((attr&(FileAttributes.ReparsePoint|FileAttributes.Offline))!=0||
                ((attr&FileAttributes.Directory)!=0)!=(!Paths.Equals(here,path)||folder))return false;
        }
        return true;
    }
    internal sealed partial class Index {
        readonly string[] scope;
        readonly Dictionary<string,LauncherEntry> entries=new Dictionary<string,LauncherEntry>(Paths);
        // Record accepted routes before merging a folder. A second provider in that
        // folder must not hide the original ID if it also points somewhere else.
        readonly Dictionary<string,string> firstFolder=new Dictionary<string,string>(Paths);
        readonly Dictionary<string,HashSet<string>> reused=new Dictionary<string,HashSet<string>>(Paths);
        void MarkReused(string root,string store){
            HashSet<string> providers;
            if(!reused.TryGetValue(root,out providers))reused[root]=providers=new HashSet<string>(StringComparer.Ordinal);
            providers.Add(store);
        }
        void RegisterRoute(LauncherEntry entry){
            if(entry.Id==null)return;
            switch(StoreDiscovery.Identify(entry)){
                case StoreProvider.Ubisoft: case StoreProvider.Gog: case StoreProvider.Epic: case StoreProvider.Recomp:break;
                default:return;
            }
            string key=entry.Store+"\n"+entry.Id,first;
            if(!firstFolder.TryGetValue(key,out first))firstFolder.Add(key,entry.Root);
            else if(!Paths.Equals(first,entry.Root)){
                MarkReused(first,entry.Store);
                MarkReused(entry.Root,entry.Store);
            }
        }
        LauncherEntry ForInventory(LauncherEntry row){
            HashSet<string> providers;
            if(!reused.TryGetValue(row.Root,out providers))return row;
            var stores=providers.OrderBy(x=>x,StringComparer.Ordinal).ToArray();
            return new LauncherEntry{Root=row.Root,Store="Store conflict",Name=Path.GetFileName(row.Root),
                Build="held",ConflictingStores=(row.ConflictingStores??new[]{row.Store}).Union(stores)
                    .OrderBy(x=>x,StringComparer.Ordinal).ToArray(),ReusedProviders=stores};
        }
        internal Index(string[] roots){scope=roots;}
        internal List<LauncherEntry> Results(){
            return entries.Values.Select(ForInventory).OrderBy(x=>x.Root,Paths).ToList();
        }
        string Folder(string path){
            string root=Absolute(path);
            return root!=null&&scope.Any(d=>Under(root,d))&&Check(root,true)?root:null;
        }
        static string Target(string root,string name){
            if(!Plain(name)||!name.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))return null;
            name=name.Replace('/','\\');
            if(name.StartsWith(@".\"))name=name.Substring(2);
            string exe=Absolute(Path.IsPathRooted(name)?name:Path.Combine(root,name));
            return Under(exe,root)&&Check(exe,false)?exe:null;
        }
        LauncherEntry Add(string store,string id,string name,string root,string exe,string version,string epicInstall=null){
            if(root==null)return null;
            if(store=="Epic"&&Regex.IsMatch(Path.GetFileName(root),@"^(Epic Online Services|Launcher|Epic Games Launcher|UE_\d.*|Unreal Engine.*|EOS)$",RegexOptions.IgnoreCase))return null;
            if(!Plain(name))name=Path.GetFileName(root);
            if(!Plain(id))id=null;
            bool estimated=!Plain(version);
            if(estimated){
                // Adding a log, mod or save must not look like a new game build.
                version=exe==null?Directory.GetCreationTimeUtc(root).Ticks.ToString(CultureInfo.InvariantCulture):
                    File.GetLastWriteTimeUtc(exe).Ticks.ToString(CultureInfo.InvariantCulture);
            }
            var candidate=new LauncherEntry{Store=store,Id=id,Name=name.Trim(),Root=root,Exe=exe,Build=version,
                EstimatedBuild=estimated,EpicInstall=epicInstall};
            RegisterRoute(candidate);
            LauncherEntry prior;
            var selected=entries.TryGetValue(root,out prior)?LauncherEntry.Resolve(prior,candidate):candidate;
            entries[root]=selected;
            return selected==candidate?candidate:null;
        }
        internal void Registered(string store,string id,string path,string name,string launch,string version){
            if(!Plain(id)||!Regex.IsMatch(id,@"^[0-9]+$"))return;
            string root=Folder(path);
            if(root==null)return;
            if(store=="GOG"){
                switch(id){
                    case "1207658924":launch=@"System\witcher.exe";break;
                    case "1207658930":launch=@"bin\witcher2.exe";break;
                    case "1423049311":launch=@"bin\x64\Cyberpunk2077.exe";break;
                    case "1495134320":launch=Target(root,@"bin\x64_dx12\witcher3.exe")??@"bin\x64\witcher3.exe";break;
                }
            }
            Add(store,id,name,root,Target(root,launch),version);
        }
        static string Value(RegistryKey key,params string[] fields){
            foreach(string field in fields){
                object raw=key.GetValue(field,null,RegistryValueOptions.DoNotExpandEnvironmentNames);
                if(raw is string||raw is int||raw is long){
                    var text=Convert.ToString(raw,CultureInfo.InvariantCulture);
                    if(Plain(text))return text;
                }
            }
            return null;
        }
        internal void RegistryGames(RegistryHive hive,RegistryView view,string store,string subkey){
            using(var machine=RegistryKey.OpenBaseKey(hive,view))
            using(var games=machine.OpenSubKey(subkey,false)){
                if(games==null)return;
                foreach(var id in games.GetSubKeyNames())Attempt(delegate{
                    using(var game=games.OpenSubKey(id,false)){
                        if(game==null)return;
                        string path=Value(game,"path","InstallDir","InstallLocation");
                        if(path==null)return;
                        Registered(store,id,path,Value(game,"gameName","DisplayName","Name"),
                            Value(game,"exe","Executable"),Value(game,"buildId","ver","Version"));
                    }
                });
            }
        }
        static FileStream Open(string file){
            if(!Check(file,false))return null;
            var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
            try{if(stream.Length>0&&stream.Length<=2097152)return stream;}
            catch{stream.Dispose();throw;}
            stream.Dispose();return null;
        }
        readonly HashSet<string> incomplete=new HashSet<string>(Paths);
        bool Epic(string file,LauncherEntry expected=null){
            using(var f=Open(file)){
                if(f==null)return expected==null;
                var item=(EpicItem)new DataContractJsonSerializer(typeof(EpicItem)).ReadObject(f);
                return AcceptEpic(item,expected);
            }
        }
        bool AcceptEpic(EpicItem item,LauncherEntry expected){
            if(item==null||!Plain(item.AppName))return expected==null;
            if(Plain(item.MainGameAppName)&&!Paths.Equals(item.MainGameAppName,item.AppName))return true;
            if(expected!=null){
                bool sameRoot=Paths.Equals(Absolute(item.InstallLocation),expected.Root);
                bool sameId=Paths.Equals(item.AppName,expected.Id);
                if(!sameRoot&&!sameId)return true;
                if(!sameRoot||!sameId||entries.ContainsKey(expected.Root))return false;
            }
            string root=Folder(item.InstallLocation);
            if(root==null)return expected==null;
            if(incomplete.Contains(root)||item.bIsIncompleteInstall||item.bIsApplication==false){incomplete.Add(root);return expected==null;}
            string exe=Target(root,item.LaunchExecutable);
            if(expected!=null&&Plain(item.LaunchExecutable)&&exe==null)return false;
            Add("Epic",item.AppName,item.DisplayName,root,exe,item.AppVersionString);
            return true;
        }
        internal void Manifests(string folder){
            Attempt(delegate{
                string dir=Folder(folder);
                if(dir==null)return;
                foreach(string file in Directory.EnumerateFiles(dir,"*.item"))
                    if(Paths.Equals(Path.GetExtension(file),".item"))Attempt(delegate{Epic(file);});
            });
        }
        static string Attr(XElement node,string key){return node==null?null:(string)node.Attribute(key);}
        void Xbox(string folder){
            string root=Folder(Path.Combine(folder,"Content"));
            if(root==null)return;
            using(var f=Open(Path.Combine(root,"MicrosoftGame.config"))){
                if(f==null)return;
                var settings=new XmlReaderSettings{XmlResolver=null,DtdProcessing=DtdProcessing.Prohibit,MaxCharactersInDocument=2097152};
                using(var reader=XmlReader.Create(f,settings)){
                    var game=XDocument.Load(reader).Root;
                    if(game==null||game.Name.LocalName!="Game")return;
                    XNamespace ns=game.Name.Namespace;
                    var identity=game.Element(ns+"Identity");
                    string id=Attr(identity,"Name");
                    if(!Plain(id))return;
                    string title=Attr(game.Element(ns+"ShellVisuals"),"DefaultDisplayName");
                    if(!Plain(title)||title.StartsWith("ms-resource:",StringComparison.OrdinalIgnoreCase))title=Path.GetFileName(folder);
                    var names=game.Elements(ns+"ExecutableList").Elements(ns+"Executable")
                        .Select(x=>Attr(x,"Name")).Distinct(Paths).Take(2).ToArray();
                    Add("Xbox",id,title,root,names.Length==1?Target(root,names[0]):null,Attr(identity,"Version"));
                }
            }
        }
        void Child(string folder,bool xbox,bool local){
            string root=Folder(folder);
            if(root==null||entries.ContainsKey(root)||incomplete.Contains(root))return;
            if(xbox){Xbox(root);return;}
            if(Check(Path.Combine(root,".egstore"),true)){
                Add("Epic",null,null,root,null,null);return;
            }
            if(!local||Check(Path.Combine(root,"steamapps"),true))return;
            foreach(string file in Directory.EnumerateFiles(root,"goggame-*.info")){
                var m=Regex.Match(Path.GetFileName(file),@"^goggame-([0-9]+)\.info$",RegexOptions.IgnoreCase);
                if(!m.Success||!Check(file,false))continue;
                Registered("GOG",m.Groups[1].Value,root,null,null,null);return;
            }
            // No recursive search of arbitrary user folders. Generic titles remain
            // unresolved unless there is direct local evidence of a game install.
            if(Check(Path.Combine(root,"Engine"),true)&&Directory.EnumerateFiles(root,"*.exe").Any(f=>Check(f,false))||
               Directory.EnumerateDirectories(root,"*_Data").Any(d=>Check(d,true)&&Check(d.Substring(0,d.Length-5)+".exe",false)))
                Add("Local",null,null,root,null,null);
        }
        void Library(string folder,bool xbox,bool local){
            Attempt(delegate{
                var path=Folder(folder);
                if(path==null)return;
                foreach(var child in Directory.EnumerateDirectories(path))Attempt(delegate{Child(child,xbox,local);});
            });
        }
        internal void Folders(string drive){
            Library(Path.Combine(drive,"XboxGames"),true,false);
            foreach(string tail in new[]{"Epic Games",@"Program Files\Epic Games",@"Program Files (x86)\Epic Games",@"Games\Epic Games"})
                Library(Path.Combine(drive,tail),false,false);
            foreach(string tail in new[]{"Games","GOG Games",@"Games\GOG Games",@"Program Files (x86)\GOG Galaxy\Games",@"Program Files\GOG Galaxy\Games",
                @"Ubisoft Game Launcher\games",@"Program Files (x86)\Ubisoft\Ubisoft Game Launcher\games"})
                Library(Path.Combine(drive,tail),false,true);
        }
    }
    static void EachRegistry(Action<RegistryHive,RegistryView,string,string> visit){
        foreach(var hive in new[]{RegistryHive.LocalMachine,RegistryHive.CurrentUser})
        foreach(var view in new[]{RegistryView.Registry32,RegistryView.Registry64}){
            visit(hive,view,"GOG",@"SOFTWARE\GOG.com\Games");
            visit(hive,view,"GOG",@"SOFTWARE\GOG.com\GalaxyClient\Games");
            visit(hive,view,"Ubisoft",@"SOFTWARE\Ubisoft\Launcher\Installs");
        }
    }
    internal static string ManifestDirectory(){
        string data=Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData,Environment.SpecialFolderOption.DoNotVerify);
        return String.IsNullOrEmpty(data)?null:Path.Combine(data,@"Epic\EpicGamesLauncher\Data\Manifests");
    }
    static string RecompFile(){
        string roaming=Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData,Environment.SpecialFolderOption.DoNotVerify);
        return String.IsNullOrEmpty(roaming)?null:Path.Combine(roaming,@"com.recomplauncher.app\library.json");
    }
    internal static List<LauncherEntry> Read(string steamCommon,string[] drives,List<Game> notices=null,ScanRun.IndexTrace trace=null){
        var roots=(drives??new string[0]).Where(d=>d!=null&&Regex.IsMatch(d,@"^[A-Za-z]:\\$"))
            .Distinct(Paths).Where(d=>new DriveInfo(d).DriveType==DriveType.Fixed).ToArray();
        var index=new Index(roots);
        if(roots.Length==0)return index.Results();
        if(trace!=null)trace.Enter(ScanRun.IndexTrace.Source.Registrations);
        EachRegistry((hive,view,store,branch)=>Attempt(delegate{index.RegistryGames(hive,view,store,branch);}));
        if(trace!=null)trace.Enter(ScanRun.IndexTrace.Source.EpicLibrary);
        Attempt(delegate{index.EpicLibrary(EpicHome);});
        if(trace!=null)trace.Enter(ScanRun.IndexTrace.Source.EpicManifests);
        var folder=ManifestDirectory();
        if(folder!=null)index.Manifests(folder);
        if(trace!=null)trace.Enter(ScanRun.IndexTrace.Source.Recomp);
        var file=RecompFile();
        if(file!=null)Attempt(delegate{index.Recomp(file,notices);});
        if(trace!=null)trace.Enter(ScanRun.IndexTrace.Source.Folders);
        foreach(var drive in roots)index.Folders(drive);
        return index.Results();
    }
}
