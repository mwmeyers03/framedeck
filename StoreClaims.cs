using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
using System.Runtime.Serialization.Json;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

// A short-lived observation for the interval between checking a secondary store
// and dispatching its command. Never enumerate the rest of the library on the UI.
internal static partial class LauncherIndex {
    internal sealed partial class Index {
        internal sealed class Claims:StoreObservation {
            readonly LauncherEntry selected;
            readonly string root;
            readonly List<Func<bool>> checks=new List<Func<bool>>();
            readonly List<IDisposable> resources=new List<IDisposable>();
            Action checkpoint;
            bool disposed;
            int remaining=4096;
            // A positive receipt is local to this selected registration and
            // watched directory. Never cache it across tickets or dispatches.
            string confirmedEpic;
#if FRAMEDECK_TEST
            internal bool UsedSelection;
#endif
            internal bool ConsumeEpic(LauncherEntry entry,string path){
                if(confirmedEpic==null)return false;
                if(disposed||entry!=selected||!String.Equals(confirmedEpic,path,StringComparison.Ordinal))throw Review();
#if FRAMEDECK_TEST
                UsedSelection=true;
#endif
                confirmedEpic=null;
                return true;
            }
            Claims(Game game){
                root=game.Root;
                selected=game.Launcher;
            }
            sealed class Conflict:IOException {
                internal Conflict(string store):base("Another "+store+" registration points to this folder. Check which launcher owns this installation, then press F5 to rescan."){}
                internal Conflict(string store,bool moved):base(store+(moved?
                    " lists this game in multiple folders. Confirm the current install location and press F5 to rescan.":
                    " has conflicting or incomplete records. Finish updates and verify the game files, then press F5 to rescan.")){}
            }
            static IOException Review(){
                return new IOException("Launcher registrations changed or could not be verified. Check the install location in your launchers and press F5 to rescan.");
            }
            internal static Claims Capture(Game game,Action<Claims> read,Action checkpoint=null){
                var result=new Claims(game){checkpoint=checkpoint};
                try {
                    if(checkpoint!=null)checkpoint();
                    read(result);
                    if(checkpoint!=null)checkpoint();
                    result.checkpoint=null;
                    result.Check(game);
                    return result;
                }catch(Exception e){
                    result.Dispose();
                    if(Game.DiskFault(e)||e is Conflict||e is OperationCanceledException)throw;
                    throw Review();
                }
            }
            internal static StoreObservation Current(Game game,string[] scope,Action checkpoint=null){
                if(scope==null||!OtherStores.Scoped(game.Root,scope))throw Review();
                return Capture(game,c=>{
                    EachRegistry(c.Registry);
                    c.ReadFiles(scope,EpicHome,ManifestDirectory(),RecompFile());
                },checkpoint);
            }
            public override void Dispose(){
                if(disposed)return;
                disposed=true;
                for(int i=resources.Count-1;i>=0;i--)resources[i].Dispose();
            }
            internal override void Check(Game game){
                if(disposed||game.Launcher!=selected||!Paths.Equals(root,game.Root))throw Review();
                try {
                    foreach(var valid in checks)if(!valid())throw Review();
                }catch(Exception e){
                    if(Game.DiskFault(e))throw;
                    throw Review();
                }
            }
            internal void Observe(Func<bool> valid,IDisposable lifetime=null){
                if(lifetime!=null)resources.Add(lifetime);
                checks.Add(valid);
            }
            internal bool Record(string store,string id,string path){
                bool same=selected.Store==store&&Paths.Equals(selected.Id,id);
                if(!Paths.Equals(root,Absolute(path))){
                    if(same)throw new Conflict(store,true);
                    return false;
                }
                if(!same)throw new Conflict(store);
                return true;
            }
            void EpicRecord(string id,string path,string launch,string build,bool pending,string installation){
                if(!Record("Epic",id,path))return;
                if(pending||id!=selected.Id||!Paths.Equals(Target(root,launch),selected.Exe)||
                    Plain(launch)&&selected.Exe==null||Plain(build)&&build!=selected.Build||
                    installation!=null&&selected.EpicInstall!=null&&installation!=selected.EpicInstall)
                    throw new Conflict("Epic",false);
            }
            [DllImport("advapi32.dll")]
            static extern int RegNotifyChangeKeyValue(SafeRegistryHandle key,bool subtree,uint filter,SafeWaitHandle signal,bool asynchronous);
            static RegistryKey OpenBranch(RegistryHive hive,RegistryView view,string subkey){
                using(var machine=RegistryKey.OpenBaseKey(hive,view))return machine.OpenSubKey(subkey,false);
            }
            void Registry(RegistryHive hive,RegistryView view,string store,string branch){
                if(checkpoint!=null)checkpoint();
                var key=OpenBranch(hive,view,branch);
                if(key==null){
                    Observe(()=>{using(var current=OpenBranch(hive,view,branch))return current==null;});
                    return;
                }
                resources.Add(key);
                var signal=new EventWaitHandle(false,EventResetMode.ManualReset);
                Observe(()=>!signal.WaitOne(0),signal);
                // Thread-agnostic subtree subscription. The worker can return
                // before the dispatcher checks the manual-reset event.
                if(RegNotifyChangeKeyValue(key.Handle,true,0x1000000f,signal.SafeWaitHandle,true)!=0)throw Review();
                if(key.SubKeyCount>remaining)throw Review();
                foreach(string id in key.GetSubKeyNames()){
                    if(checkpoint!=null)checkpoint();
                    if(--remaining<0)throw Review();
                    if(!Plain(id)||!Regex.IsMatch(id,@"^[0-9]+$"))continue;
                    using(var item=key.OpenSubKey(id,false)){
                        if(item==null)throw Review();
                        Record(store,id,Value(item,"path","InstallDir","InstallLocation"));
                    }
                }
            }
            static bool Absent(string path){
                try {File.GetAttributes(path);return false;}
                catch(FileNotFoundException){return true;}
                catch(DirectoryNotFoundException){return true;}
            }
            bool Watch(string path,bool directory){
                if(Absolute(path)==null)throw Review();
                string parent=Path.GetPathRoot(path);
                foreach(string name in path.Substring(parent.Length).Split('\\')){
                    parent=Path.Combine(parent,name);
                    if(Absent(parent)){
                        string missing=parent;
                        Observe(()=>Absent(missing));
                        return false;
                    }
                    var attrs=File.GetAttributes(parent);
                    if((attrs&(FileAttributes.Offline|FileAttributes.ReparsePoint))!=0||
                        ((attrs&FileAttributes.Directory)!=0)!=(!Paths.Equals(parent,path)||directory))throw Review();
                }
                var watch=new StoreDirectory(directory?path:Path.GetDirectoryName(path));
                Observe(()=>watch.Current&&LauncherIndex.Check(path,directory),watch);
                return true;
            }
            internal void ReadFiles(string[] scope,string epic,string manifests,string recomp,bool confirmSelection=true){
                bool verify=confirmSelection&&selected.Store=="Epic";
                Func<string,bool> included=path=>path!=null&&scope.Any(d=>Under(path,d));
                if(checkpoint!=null)checkpoint();
                if(included(epic)&&Watch(Path.Combine(epic,"installations.jsonl"),false)){
                    var active=ActiveInstallations(epic,checkpoint);
                    if(active==null)throw Review();
                    foreach(var row in active)
                        EpicRecord(row.artifactId,row.dir,row.launchExecutable,row.version,
                            !row.complete||Plain(row.pendingVersion)||!Plain(row.version),row.installationId);
                    if(verify&&selected.EpicInstall!=null){
                        if(!CurrentEpicLibrary(selected,epic,active))throw new Conflict("Epic",false);
                        confirmedEpic=epic;
                    }
                }
                if(checkpoint!=null)checkpoint();
                if(included(manifests)&&Watch(manifests,true)){
                    var primary=verify&&selected.EpicInstall==null?
                        new Index(new[]{Path.GetDirectoryName(selected.Root)}):null;
                    int count=0;
                    long bytes=0;
                    foreach(var file in Directory.EnumerateFiles(manifests,"*.item")){
                        if(checkpoint!=null)checkpoint();
                        if(!Paths.Equals(Path.GetExtension(file),".item"))continue;
                        if(++count>4096)throw Review();
                        using(var f=Open(file)){
                            if(f==null||(bytes+=f.Length)>16777216)throw Review();
                            var row=(EpicItem)new DataContractJsonSerializer(typeof(EpicItem)).ReadObject(f);
                            if(row==null||!Plain(row.AppName))throw Review();
                            if(primary!=null&&!primary.AcceptEpic(row,selected))throw new Conflict("Epic",false);
                            if(Plain(row.MainGameAppName)&&!Paths.Equals(row.MainGameAppName,row.AppName))continue;
                            if(row.bIsApplication==false)continue;
                            EpicRecord(row.AppName,row.InstallLocation,row.LaunchExecutable,
                                row.AppVersionString,row.bIsIncompleteInstall,null);
                        }
                    }
                    if(primary!=null){
                        if(!primary.MatchesEpic(selected))throw new Conflict("Epic",false);
                        confirmedEpic=manifests;
                    }
                }
                if(checkpoint!=null)checkpoint();
                if(included(recomp)&&Watch(recomp,false)){
                    var data=RecompJson<RecompLibrary>(recomp,16777216);
                    if(data==null||data.format!=4||data.installed==null||data.installed.Count>4096||data.settings==null)throw Review();
                    foreach(var pair in data.installed){
                        if(checkpoint!=null)checkpoint();
                        var item=pair.Value;
                        if(item==null||item.files_in_place)continue;
                        Record("RecompLauncher",item.id,item.path);
                    }
                }
            }
        }
    }
}
