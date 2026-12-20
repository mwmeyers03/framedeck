using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;

// A current-library preview is a separate application directory. It shares
// normal Lichii data on a user launch. Never copy the profile. A privately
// supplied current package can be preferred, with a durable portable opt-out.
static partial class RendererFG {
    internal sealed class CurrentFour {
        internal readonly string Root,Edition,Pack,Label;
        internal readonly int Number;
        internal const string FirstProgram="4A99B93A9C9C2BFE85B4118C4C216DD9AF69707144175C0AA9D8AE75FC83AF20";
        internal const string FirstSwitches="44AE900CA30164EDD76BD7FD7530E01BB2B28BDE535B813C8FA51A9B14E23B3E";
        internal Func<IEnumerable<CurrentFour>> Previous;
        readonly string archiveHash;
        readonly bool preferCurrent;
        readonly Dictionary<string,string> hashes;
        const string Switches="nx2_switches.txt",Preferences="RTX40MFG-UI.ini";
        internal CurrentFour(string root,string pack,string label,string archive,string program,string switches,
            Dictionary<string,string> support,bool preferCurrent=false,int number=715){
            Root=root;Pack=pack;Label=label;archiveHash=archive;
            Number=number;
            this.preferCurrent=preferCurrent;
            // Preserve v138's original directory. Later releases can change
            // the data file independently of the executable.
            string key=program.Substring(0,16);
            if(program!=FirstProgram||switches!=FirstSwitches)key+="-"+switches.Substring(0,16);
            Edition=Path.Combine(root,"editions",key);
            hashes=new Dictionary<string,string>(support,StringComparer.OrdinalIgnoreCase);
            hashes.Remove("nxformat.dll"); // 715 links the NX converter statically.
            hashes[FourReleases.Program]=program;
            hashes[Switches]=switches;
        }
        string Choice {get{return Path.Combine(Root,"FrameDeck.library");}}
        internal bool SameRelease(CurrentFour other){
            return Pack==other.Pack&&SamePayload(other);
        }
        internal bool SamePayload(CurrentFour other){
            return archiveHash==other.archiveHash&&Number==other.Number&&
                hashes[FourReleases.Program]==other.hashes[FourReleases.Program]&&hashes[Switches]==other.hashes[Switches];
        }
        internal FileStream VerifiedPack(string path){return FourComponent(path,archiveHash);}
        internal void PublishPack(Stream input,string path,Action check){PublishFour(input,path,archiveHash,check);}
        internal bool ExplicitSeparate(){
            if(!preferCurrent||!Directory.Exists(Root))return false;
            Game.CheckPath(Root);
            return !FourMissing(Choice)&&!Selected();
        }
        byte[] Record {get{return Encoding.ASCII.GetBytes(preferCurrent?
            "FrameDeck Lichii 4x\nKeep separate library\n1\n":"FrameDeck Lichii 4x\nUse existing Lichii library\n1\n");}}
        internal bool Selected(){
            bool use=WantsCurrent();
            if(use&&preferCurrent&&!Available)
                throw new IOException("Missing "+Label+" package. Restore the reviewed files or choose another library on Launchers.");
            return use;
        }
        // A missing package is never an instruction to change profiles.
        internal bool WantsCurrent(){
            if(!Directory.Exists(Root)){
                try{File.GetAttributes(Root);}
                catch(FileNotFoundException){return false;}
                catch(DirectoryNotFoundException){return false;}
                throw new IOException("The Lichii installation is inaccessible.");
            }
            Game.CheckPath(Root);
            if(FourMissing(Choice))return preferCurrent;
            RequireLocal(Choice);
            using(var file=File.OpenRead(Choice)){
                CheckFourPaths(new[]{file});
                LocalProfile(file,Record);
            }
            return !preferCurrent;
        }
        internal bool Available {get{
            // An incomplete installation still belongs to the selected edition.
            // Never substitute the older app just because its replacement lost a file.
            if(!FourMissing(Root)){
                Game.CheckPath(Root);
                string parent=Path.GetDirectoryName(Edition);
                if(!FourMissing(parent)){
                    if(!Directory.Exists(parent))throw new IOException("Check the Lichii editions folder.");
                    if(!FourMissing(Edition)){
                        if(!Directory.Exists(Edition))throw new IOException("Check the Lichii application folder.");
                        return true;
                    }
                }
            }
            Game.CheckPath(Path.GetDirectoryName(Pack));
            if(FourMissing(Pack))return false;
            if(!File.Exists(Pack))throw new IOException("Check the current Lichii package.");
            return true;
        }}
        internal void Select(bool use,Action idle){
            idle();
            if(WantsCurrent()==use)return;
            if(use&&!Available)throw new IOException("The current Lichii package is missing.");
            if(use!=preferCurrent){
                using(var input=new MemoryStream(Record,false)){
                    string hash=RuntimeSet.Sum(input);input.Position=0;
                    PublishFour(input,Choice,hash,idle);
                }
            }else{
                // An unknown or replaced file is never removed by name.
                var held=new List<FileStream>();
                try{
                    var file=FourBuild.Hold(Choice,held);
                    LocalProfile(file,Record);
                    idle();
                    FourBuild.SameFile(file,Choice);
                    if(!SetFileInformationByHandle(file.SafeFileHandle,4,new byte[]{1},1))
                        throw new IOException("Could not change libraries. Try again when idle.");
                }finally{foreach(var file in held)file.Dispose();}
            }
        }
        internal void Select(bool use,CancellationToken stop){
            bool owner;
            using(var gate=new Mutex(false,FourGate,out owner)){
                if(!owner)throw new IOException("Wait for Lichii setup to finish first.");
                var plan=CurrentPorts();
                if(!SameRelease(plan.Proposed))throw new IOException("Lichii changed. Reopen Launchers.");
                if(use&&plan.Issue!=null&&!plan.Pinned)throw new IOException(plan.Issue);
                Action idle=()=>{stop.ThrowIfCancellationRequested();Closed(false);FourBuild.RequireStable(Root);plan.Recheck();};
                if(use)ValidateTarget(stop.ThrowIfCancellationRequested,()=>Select(true,idle));
                else Select(false,idle);
            }
        }
        internal ProcessStartInfo Info(Hardware gpu,bool menu,string title){
            var info=FourInfo(Edition,gpu,menu,title);
            info.EnvironmentVariables["LICHII_FRAMEDECK_STOCK_PROFILE"]="1";
            info.EnvironmentVariables.Remove("EDEN_APPDATA_ROAMING");
            return info;
        }
#if FRAMEDECK_TEST
        internal CurrentFour Fixture(string root,string pack,Dictionary<string,string> support){
            return new CurrentFour(root,pack,Label,archiveHash,hashes[FourReleases.Program],hashes[Switches],support,preferCurrent);
        }
#endif
        static void Folder(string path,Action idle){
            Game.CheckPath(Path.GetDirectoryName(path));
            if(FourMissing(path)){
                idle();Game.CheckPath(Path.GetDirectoryName(path));
                Directory.CreateDirectory(path);
            }
            Game.CheckPath(path);
            if(!Directory.Exists(path))throw new IOException("A file blocks the Lichii preview folder.");
        }
        static void CheckWritable(string path){
            if(FourMissing(path))return;
            Game.CheckPath(Path.GetDirectoryName(path));
            using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
                Compare.FileId id;
                if(!Compare.GetFileInformationByHandle(file.SafeFileHandle,out id)||id.links!=1)
                    throw new IOException("Linked Lichii output file. No launch.");
            }
        }
        void CheckLayout(bool incomplete=false){
            FourLayout(Edition,hashes.Keys,incomplete,true);
            string logs=Path.Combine(Edition,@"user\log");
            if(!FourMissing(Path.Combine(Edition,"user"))&&!FourMissing(logs)){
                Game.CheckPath(logs);
                foreach(string name in new[]{"eden_log.txt","eden_log_2.txt","eden_log.txt.old.txt","eden_log_2.txt.old.txt"})
                    CheckWritable(Path.Combine(logs,name));
            }
            foreach(string name in new[]{Preferences,"RTXMFG-Universal.status.json","RTXMFG-Universal.log"})
                CheckWritable(Path.Combine(Edition,name));
            // Qt and the system loader can also search application-relative
            // folders. This build links Qt statically.
            foreach(string folder in new[]{"platforms","plugins","imageformats","styles","lichii.exe.local","streamline"})
                if(!FourMissing(Path.Combine(Edition,folder)))
                    throw new IOException("Unexpected folder in the current Lichii package. Nothing was launched.");
        }
        string Donor(string name){
            string source=Path.Combine(Root,name);
            string donor=Path.GetDirectoryName(source);
            if((donor!=Root&&!FourFolder(Root,donor,true))||FourMissing(source))
                source=Path.Combine(Root+".recovery",name);
            return source;
        }
        bool HasEdition(){
            string parent=Path.GetDirectoryName(Edition);
            if(FourMissing(parent))return false;
            Game.CheckPath(parent);
            if(!Directory.Exists(parent))throw new IOException("Check the Lichii editions folder.");
            if(FourMissing(Edition))return false;
            if(!Directory.Exists(Edition))throw new IOException("Check the Lichii application folder.");
            CheckLayout(true);
            return true;
        }
        bool Missing(string path){
            string parent=Path.GetDirectoryName(path);
            if(parent!=Edition){
                if(parent==Path.Combine(Edition,@"user\streamline")&&FourMissing(Path.Combine(Edition,"user")))return true;
                if(!FourFolder(Edition,parent,true))return true;
            }
            return FourMissing(path);
        }
        // This also works before first launch, without creating any files.
        // Validate what would actually be used, including partial installations,
        // and keep checked inputs open through the choice change.
        internal string ValidateTarget(Action check,Action commit,bool requireInstalledPayload=false){
            check();
            FourBuild.RequireStable(Root);
            var held=new List<FileStream>();
            var missing=new List<string>();
            try{
                bool installed=HasEdition(),archive=false;
                foreach(string name in hashes.Keys.Concat(new[]{Preferences})){
                    check();
                    string path=Path.Combine(Edition,name);
                    if(!installed||Missing(path)){
                        missing.Add(path);
                        if(name==FourReleases.Program||name==Switches){
                            if(requireInstalledPayload)throw new IOException("Restore the reviewed Lichii application package.");
                            if(!archive){
                                var input=VerifiedPack(Pack);
                                held.Add(input);
                                VerifyEntries(input,check);
                                archive=true;
                            }
                            continue;
                        }
                        path=name==Preferences?PreviousPreferences():Donor(name);
                    }
                    if(name==Preferences){
                        RequireLocal(path);
                        var prefs=File.OpenRead(path);
                        held.Add(prefs);
                        if(prefs.Length>1048576)throw new IOException("Check the Lichii mod preferences.");
                    }else held.Add(FourComponent(path,hashes[name]));
                }
                check();
                FourBuild.RequireStable(Root);
                if(HasEdition()!=installed||installed&&missing.Any(path=>!Missing(path)))
                    throw new IOException("The Lichii application changed. Check again.");
                CheckFourPaths(held);
                if(commit!=null)commit();
                return Label+(archive?" archive verified. Opening prepares the application.":
                    missing.Count>0?" recovery files verified. Opening restores missing files.":
                    " application files verified. Output requires gameplay.");
            }finally{foreach(var file in held)file.Dispose();}
        }
        internal string Audit(Action check){
            return ValidateTarget(()=>{check();if(!Selected())throw new IOException("Lichii selection changed. Check again.");},null);
        }
        internal void VerifyEntries(Stream input,Action check){
            using(var zip=new ZipArchive(input,ZipArchiveMode.Read,true)){
                if(zip.Entries.Count!=2)throw new IOException("Unexpected Lichii preview archive.");
                foreach(string name in new[]{FourReleases.Program,Switches}){
                    check();
                    var item=zip.GetEntry(name);
                    if(item==null||item.Length<=0||item.Length>134217728)
                        throw new IOException("Missing or oversized Lichii component.");
                    using(var stream=item.Open())
                        if(RuntimeSet.Sum(stream)!=hashes[name])throw new IOException("Lichii package mismatch.");
                }
            }
            input.Position=0;
        }
        string PreviousPreferences(){
            if(Previous!=null){
                foreach(var old in Previous()){
                    try{
                        if(old.Edition==Edition||FourMissing(old.Edition))continue;
                        Game.CheckPath(old.Edition);
                        string prefs=Path.Combine(old.Edition,Preferences);
                        if(FourMissing(prefs))continue;
                        CheckWritable(prefs);
                        RequireLocal(prefs);
                        using(FourComponent(Path.Combine(old.Edition,FourReleases.Program),old.hashes[FourReleases.Program]))
                            return prefs;
                    }catch(Exception ex){if(!PortPlan.Unusable(ex))throw;}
                }
            }
            return Path.Combine(Root,Preferences);
        }
        const string Models=@"user\streamline\nvidia-app",Model="nvngx_dlss.dll";
        static Version TrustedModel(string source){
            if(!Game.X64(source,true)||!NvidiaFile.Trusted(source))return null;
            var version=FileVersionInfo.GetVersionInfo(source);
            if(!String.Equals(version.OriginalFilename,Model,StringComparison.OrdinalIgnoreCase))return null;
            return new Version(version.FileMajorPart,version.FileMinorPart,version.FileBuildPart,version.FilePrivatePart);
        }
        // Only the SR cache moves across versions. Never use the folder as
        // a source of plugins, settings, or other unversioned components.
        IEnumerable<string> ModelSources(){
            if(Previous!=null)foreach(var old in Previous())
                if(old.Edition!=Edition)yield return old.Edition;
            yield return Root;
        }
        static FileStream CachedModel(string directory,Func<string,Version> trusted,ref Version best){
            try{
                foreach(string part in new[]{"","user",@"user\streamline",Models}){
                    string folder=Path.Combine(directory,part);
                    if(FourMissing(folder))return null;
                    Game.CheckPath(folder);
                }
                var paths=Directory.EnumerateFileSystemEntries(Path.Combine(directory,Models)).Take(2).ToArray();
                if(paths.Length!=1||Path.GetFileName(paths[0])!=Model)return null;
                string source=paths[0];
                RequireLocal(source);
                var input=File.OpenRead(source);
                try{
                    CheckFourPaths(new[]{input});
                    var candidate=input.Length<=134217728?trusted(source):null;
                    if(candidate!=null&&candidate.Major>=310&&(best==null||candidate>best)){
                        best=candidate;
                        return input;
                    }
                }catch{input.Dispose();throw;}
                input.Dispose();
            }catch(Exception ex){if(!PortPlan.Unusable(ex))throw;}
            return null;
        }
        bool SeedModel(Action idle,Func<string,Version> trusted){
            var cache=Path.Combine(Edition,Models);
            var target=Path.Combine(cache,Model);
            Game.CheckPath(Path.GetDirectoryName(cache));
            if(!FourMissing(cache)&&Directory.EnumerateFileSystemEntries(cache).Any())return false;
            FileStream source=null;
            Version best=null;
            try{
                foreach(string dir in ModelSources()){
                    var candidate=CachedModel(dir,trusted,ref best);
                    if(candidate==null)continue;
                    if(source!=null)source.Dispose();
                    source=candidate;
                }
                if(source==null)return false;
                string digest=RuntimeSet.Sum(source);source.Position=0;
                Folder(cache,idle);
                Action guard=()=>{
                    idle();
                    CheckFourPaths(new[]{source});
                    Game.CheckPath(cache);
                    if(Directory.EnumerateFileSystemEntries(cache).Any())
                        throw new IOException("Lichii model cache changed. Try again.");
                };
                guard();
                PublishFour(source,target,digest,guard,Path.Combine(Edition,"user"));
                return true;
            }finally{if(source!=null)source.Dispose();}
        }
#if FRAMEDECK_TEST
        internal bool SeedFixture(Action idle,Func<string,Version> trusted){return SeedModel(idle,trusted);}
#endif
        // Only the two exact files in the verified archive may be published.
        // Never extract by entry name or fetch anything during a launch.
        void Supply(string name,string target,Action idle){
            if(name==FourReleases.Program||name==Switches){
                using(var input=FourComponent(Pack,archiveHash))
                using(var zip=new ZipArchive(input,ZipArchiveMode.Read,true)){
                    var entry=zip.GetEntry(name);
                    if(zip.Entries.Count!=2||entry==null||entry.Length<=0||entry.Length>134217728)
                        throw new IOException("Unexpected Lichii preview archive.");
                    using(var stream=entry.Open())PublishFour(stream,target,hashes[name],idle);
                }
                return;
            }
            string source=Path.Combine(Root,name);
            if(name==Preferences){
                source=PreviousPreferences();
                RequireLocal(source);
                using(var prefs=File.OpenRead(source)){
                    CheckFourPaths(new[]{prefs});
                    if(prefs.Length>1048576)throw new IOException("Check the Lichii mod preferences.");
                    string digest=RuntimeSet.Sum(prefs);prefs.Position=0;
                    PublishFour(prefs,target,digest,idle);
                }
                return;
            }
            using(var verified=FourComponent(Donor(name),hashes[name]))PublishFour(verified,target,hashes[name],idle);
        }
        internal int Prepare(bool launch,Action idle,Action ready){
            idle();
            FourBuild.RequireStable(Root);
            if(!Selected())throw new IOException("The Lichii library selection changed.");
            var held=new List<FileStream>();
            int count=0;
            try{
                if(launch){
                    foreach(string folder in new[]{Path.GetDirectoryName(Edition),Edition,Path.Combine(Edition,"user"),
                        Path.Combine(Edition,@"user\streamline"),Path.Combine(Edition,"pacing")})Folder(folder,idle);
                }
                CheckLayout();
                foreach(string name in hashes.Keys.Concat(new[]{Preferences})){
                    var target=Path.Combine(Edition,name);
                    if(FourMissing(target)){
                        if(!launch)throw new IOException("Open Lichii 4× once to prepare missing preview files.");
                        idle();Supply(name,target,idle);count++;
                    }
                    if(name==Preferences){
                        RequireLocal(target);
                        if(new FileInfo(target).Length>1048576)throw new IOException("Check the Lichii mod preferences.");
                    }else held.Add(FourComponent(target,hashes[name]));
                }
                if(launch&&SeedModel(idle,TrustedModel))count++;
                CheckLayout();
                CheckFourPaths(held);
                FourBuild.RequireStable(Root);
                if(!Selected())throw new IOException("The Lichii library selection changed.");
                idle();
                if(launch)ready();
                return count;
            }finally{foreach(var file in held)file.Dispose();}
        }
    }
    // Keep unmeasured ports separate from the normal portable catalog.
    internal static CurrentFour BundledLibrary(){
        // Known fallback, independent of future user-reviewed builds.
        string folder=Path.GetDirectoryName(typeof(RendererFG).Assembly.Location);
        return new CurrentFour(FourRoot,Path.Combine(folder,"Lichii-715.fdpack"),"Build 715",
            "0AAEF1DB69239A6228A2F732CEEBC0AC8CAA7B4B28BA25BEA79A3FC032FDDB06",
            CurrentFour.FirstProgram,CurrentFour.FirstSwitches,FourFiles(),true);
    }
}
