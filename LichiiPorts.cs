using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

static partial class RendererFG {
    // Read only the local maintenance log. No command, URL or free-form
    // message in a log can authorize a launch, install or profile change.
    internal static string DirectNotice(string log){
        string hold=" · Standalone status unclear. Check maintenance history.";
        try{
            if(!File.Exists(log))return "";
            Game.CheckPath(Path.GetDirectoryName(log));
            if(!SteamInstall.Regular(log))return hold;
            string tail;
            using(var file=new FileStream(log,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                long count=file.Length;
                file.Position=Math.Max(0,count-65536);
                byte[] raw=new BinaryReader(file).ReadBytes((int)(count-file.Position));
                if(file.Length!=count||file.Position!=count)return hold;
                tail=Encoding.UTF8.GetString(raw);
            }
            if(!tail.EndsWith("\n"))return hold;
            foreach(string line in tail.Split('\n').Reverse()){
                var m=Regex.Match(line,@"""operation"":""(build|adopt|direct-Prepare|direct-Apply|direct-Undo)-(?:d-out)?([1-9][0-9]{2,4})-r[0-9]+"",""state"":""([A-Z]+)""");
                if(!m.Success)continue;
                string prefix=" · Standalone "+m.Groups[2].Value;
                switch(m.Groups[3].Value){
                    case "HOLD":return prefix+" held. Check compatibility and running apps before retrying.";
                    case "START":return prefix+" check started. Await a verified result.";
                    case "REUSE":case "DONE":
                        if(m.Groups[1].Value=="direct-Undo")return prefix+" rollback recorded. Verify next launch.";
                        if(m.Groups[1].Value=="direct-Apply")return prefix+" swap recorded. Verify next launch.";
                        return prefix+" staged. Review before switching.";
                    default:return hold;
                }
            }
            return hold;
        }catch(Exception ex){if(Game.DiskFault(ex))throw;return hold;}
    }
    // The direct shortcut keeps its original directory name across updates.
    // This is a read-only reporting boundary. It grants no install or launch rights.
    internal static string DirectReportRoot(int count,string exe,string home){
        if(count!=1||String.IsNullOrEmpty(exe))return null;
        string root=Path.GetDirectoryName(exe);
        if(String.IsNullOrEmpty(root)||!Regex.IsMatch(Path.GetFileName(root),@"\ALichii-[1-9][0-9]{2,4}-Direct\z",RegexOptions.IgnoreCase)||
            !String.Equals(exe,Path.Combine(home,Path.GetFileName(root),"lichii.exe"),StringComparison.OrdinalIgnoreCase))return null;
        Game.CheckPath(root);
        if(!SteamInstall.Regular(exe)||!SteamInstall.Regular(Path.Combine(root,"winmm.dll")))return null;
        var folder=Path.Combine(root,@"user\log");
        if(!Directory.Exists(folder))return null;
        Game.CheckPath(folder);
        return root;
    }
    // A review is local to the Windows user who built and tested the port.
    // It is NOT a publisher signature. Another process running as that user
    // can also create a receipt. Never import manifests from the game folder.
    internal sealed class PortPlan {
        internal readonly CurrentFour Bundle,Latest;
        internal readonly bool Pinned;
        internal readonly string Issue;
        readonly CurrentFour duplicate;
        readonly bool needsPack;
        CurrentFour Upgrade {get{return needsPack?duplicate:Latest;}}
        internal CurrentFour Proposed {get{return Pinned||Latest==null?Bundle:Upgrade;}}
        internal bool HasUpdate {get{return Latest!=null||Issue!=null;}}
        internal string SwitchLabel {get{return Pinned?"Resume upgrades":"Use bundled "+Bundle.Label;}}
        internal string Description {
            get {
                if(Pinned)return "Staying on "+Bundle.Label+". Resume upgrades to use newer reviewed ports.";
                if(Issue!=null)return Issue;
                if(Latest!=null)return Latest.Label+" · Local review found. Files are checked again at launch.";
                return "Reviewed local upgrades apply on the next 4× launch.";
            }
        }
        readonly string folder,inbox;
        readonly int records,offers;
        readonly IGrouping<int,string>[] earlier;
        readonly bool unreadablePin;
        readonly Dictionary<string,string> support;
        static readonly byte[] Entropy=Encoding.ASCII.GetBytes("FrameDeck.Lichii.PortReview.v1");
        static readonly byte[] PauseRecord=Encoding.ASCII.GetBytes("FrameDeck Lichii 4x\nKeep bundled edition\n1\n");
        string PinFile {get{return Path.Combine(Bundle.Root,"FrameDeck.baseline");}}
        static readonly Regex Stamp=new Regex(@"\A([1-9][0-9]{0,4})\.([1-9][0-9]{0,3})\z",RegexOptions.CultureInvariant);
        static int Order(string file){
            var match=Stamp.Match(Path.GetFileNameWithoutExtension(file));
            if(!match.Success)return -1;
            int build=int.Parse(match.Groups[1].Value);
            return build>65535?-1:build*10000+int.Parse(match.Groups[2].Value);
        }
        static bool Marked(string path,byte[] record){
            if(FourMissing(path))return false;
            RequireLocal(path);
            using(var file=File.OpenRead(path)){
                FourBuild.SameFile(file,path);
                LocalProfile(file,record);
            }
            return true;
        }
        internal bool Separate {get{return Bundle.ExplicitSeparate();}}
        internal CurrentFour Resolve(){
            if(!Directory.Exists(Bundle.Root))return Bundle;
            if(Separate)return Bundle;
            if(!Pinned&&Issue!=null)throw new IOException(Issue);
            var current=Proposed;
            if(!current.Available)
                throw new IOException("Missing "+current.Label+" package. Restore the reviewed files or choose another library on Launchers.");
            return current;
        }
        internal string LaunchSummary(bool differentProfile=false){
            if(!Directory.Exists(Bundle.Root))return "Check library and build";
            if(Separate)return "Separate library · portable";
            if(Issue!=null&&!Pinned||!Proposed.Available)return "Check library and build";
            return (differentProfile?"Roaming profile differs · ":"My library · ")+Proposed.Label;
        }
        // A new delivery changes the next launch, not the renderer already in
        // memory. Never derive a log directory from an arbitrary process path.
        internal string ReportRoot(int count,string exe,out string note){
            note="";
            if(count==0){
                var chosen=Resolve();
                return chosen.Selected()?chosen.Edition:Bundle.Root; // last log only
            }
            if(count!=1||String.IsNullOrEmpty(exe))return null;
            var direct=DirectReportRoot(count,exe,AppDomain.CurrentDomain.BaseDirectory);
            if(direct!=null){
                note="   ·   Standalone session";
                return direct;
            }
            Func<string,bool> runs=root=>String.Equals(exe,Path.Combine(root,"lichii.exe"),StringComparison.OrdinalIgnoreCase);
            if(Separate)return runs(Bundle.Root)?Bundle.Root:null;
            if(Issue!=null&&!Pinned)return null;
            if(runs(Proposed.Edition))return Proposed.Edition;
            if(!exe.StartsWith(Path.Combine(Bundle.Root,"editions")+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
                return null;
            var active=runs(Bundle.Edition)?Bundle:Latest!=null&&runs(Latest.Edition)?Latest:null;
            // Only examine older receipts when the process is in another
            // managed edition. The common path does no extra receipt reads.
            if(active==null&&earlier!=null)foreach(var group in earlier){
                try{
                    var old=Read(group.First());
                    if(!runs(old.Edition))continue;
                    if(group.Skip(1).Any(f=>!Read(f).SamePayload(old)))return null;
                    active=old;
                    break;
                }catch(Exception ex){if(!Unusable(ex))throw;}
            }
            if(active==null)return null;
            note=" "+active.Label+" is running. "+Proposed.Label+" is selected for the next launch.";
            return active.Edition;
        }
        static string[] Reviews(string directory){
            if(directory==null)return new string[0];
            Game.CheckPath(Path.GetDirectoryName(directory));
            if(FourMissing(directory))return new string[0];
            Game.CheckPath(directory);
            var files=Directory.EnumerateFiles(directory,"*.fdreview").Take(65).ToArray();
            if(files.Length>64)throw new IOException("Too many local versions.");
            return files;
        }
        internal PortPlan(CurrentFour bundle,string directory,Dictionary<string,string> support,string inbox=null)
            :this(bundle,directory,support,inbox,null){}
        PortPlan(CurrentFour bundle,string directory,Dictionary<string,string> support,string inbox,FileStream lockedPin){
            Bundle=bundle;
            this.support=support;
            folder=directory;
            this.inbox=inbox;
            if(!Directory.Exists(Bundle.Root))return;
            Game.CheckPath(Bundle.Root);
            try{
                if(lockedPin!=null){
                    FourBuild.SameFile(lockedPin,PinFile);
                    Pinned=true; // Contents already checked under exclusive ownership.
                }else Pinned=Marked(PinFile,PauseRecord);
            }catch(Exception ex){
                if(!Unusable(ex))throw;
                unreadablePin=true;
                Issue="Cannot verify the saved Lichii build choice. Restore FrameDeck.baseline or use the separate library.";
                return;
            }
            try{
                var saved=Reviews(folder);
                records=saved.Length;
                var incoming=Reviews(inbox);
                offers=incoming.Length;
                // Stable sort keeps the retained package first for identical
                // releases. A conflicting top revision must never win by path.
                var sorted=saved.Concat(incoming).Where(f=>Order(f)>=bundle.Number*10000)
                    .GroupBy(Order).OrderByDescending(g=>g.Key).ToArray();
                if(sorted.Length==0)return;
                var newest=Read(sorted[0].First());
                foreach(string file in sorted[0].Skip(1)){
                    var other=Read(file);
                    if(!other.SamePayload(newest))throw new IOException("Conflicting review names.");
                    if(String.Equals(Path.GetDirectoryName(newest.Pack),folder,StringComparison.OrdinalIgnoreCase)&&
                       String.Equals(Path.GetDirectoryName(file),inbox,StringComparison.OrdinalIgnoreCase))
                        duplicate=other;
                }
                // A receipt-only v139 migration can regain its exact archive.
                // Preview and audit the same source that launch will retain.
                needsPack=duplicate!=null&&FourMissing(newest.Pack);
                Latest=newest;
                earlier=sorted.Skip(1).ToArray();
                Latest.Previous=()=>Previous(earlier.Select(g=>g.First()));
                if(duplicate!=null)duplicate.Previous=Latest.Previous;
            }catch(Exception ex){
                if(!Unusable(ex))throw;
                Issue="A local Lichii 4× update could not be verified. Restore its review or choose the bundled build on Launchers.";
            }
        }
        internal static bool Unusable(Exception ex){
            return !Game.DiskFault(ex)&&(ex is IOException||ex is UnauthorizedAccessException||
                ex is CryptographicException||ex is System.Security.SecurityException);
        }
        IEnumerable<CurrentFour> Previous(IEnumerable<string> files){
            foreach(string file in files){
                CurrentFour previous;
                try{previous=Read(file);}
                catch(Exception ex){if(!Unusable(ex))throw;continue;}
                yield return previous;
            }
            yield return Bundle;
        }
        CurrentFour Read(string file){
            RequireLocal(file);
            byte[] data;
            using(var input=File.OpenRead(file)){
                FourBuild.SameFile(input,file);
                if(input.Length<1||input.Length>4096)throw new IOException("Invalid review size.");
                data=new BinaryReader(input).ReadBytes((int)input.Length);
                if(data.Length!=input.Length)throw new IOException("Incomplete review.");
            }
            string[] fields=Encoding.ASCII.GetString(ProtectedData.Unprotect(data,Entropy,DataProtectionScope.CurrentUser)).Split('\n');
            var id=Path.GetFileNameWithoutExtension(file);
            if(fields.Length!=8||fields[0]!="FrameDeck Lichii 4x review 1"||fields[1]!=id||
               !Regex.IsMatch(fields[2],@"\A[0-9a-f]{40}\z")||fields[7]!=""||
               fields.Skip(3).Take(4).Any(hash=>!Regex.IsMatch(hash,@"\A[0-9A-F]{64}\z")))
                throw new IOException("Invalid review fields.");
            int version=Order(file)/10000;
            return new CurrentFour(Bundle.Root,Path.ChangeExtension(file,".fdpack"),
                "Build "+version+" · revision "+Order(file)%10000,fields[4],fields[5],fields[6],support,true,version);
        }
        internal void Recheck(){Recheck(null);}
        void Recheck(FileStream lockedPin,bool restored=false){
            var next=new PortPlan(Bundle,folder,support,inbox,lockedPin);
            if(records!=next.records||offers!=next.offers||Pinned!=next.Pinned||Issue!=next.Issue||
                (needsPack&&!restored)!=next.needsPack||
                (Latest==null?next.Latest!=null:next.Latest==null||!Latest.SameRelease(next.Latest))||
                (duplicate==null?next.duplicate!=null:next.duplicate==null||!duplicate.SameRelease(next.duplicate)))
                throw new IOException("The Lichii release changed. Open Launchers again.");
        }
        // Only called inside the launch gate. Keep an executable-adjacent
        // delivery with the user's editions before handing it to the renderer.
        // Replacing FrameDeck or moving its folder then cannot revert this port.
        internal PortPlan Retain(Action idle){
            if(inbox==null||Pinned||Separate||Latest==null||
                !needsPack&&String.Equals(Path.GetDirectoryName(Latest.Pack),folder,StringComparison.OrdinalIgnoreCase))return this;
            var chosen=Resolve();
            Action check=()=>{idle();if(Separate)throw new IOException("Library choice changed.");};
            bool legacy=false;
            if(Directory.Exists(chosen.Edition)){
                // A v139 activation may outlive its delivery archive. In this
                // case accept only the installed program AND switches bound
                // by the receipt, without copying any damaged archive.
                try{using(chosen.VerifiedPack(chosen.Pack)){}}
                catch(Exception ex){if(!Unusable(ex))throw;legacy=true;}
            }
            // The receipt is already retained. A missing or damaged duplicate
            // must not displace a working installation or republish its marker.
            if(legacy&&needsPack)return this;
            if(legacy)RetainInstalled(chosen,check);
            else Import(chosen.Pack,check,CancellationToken.None);
            var retained=new PortPlan(Bundle,folder,support,inbox);
            if(retained.Pinned||retained.Separate||!retained.Resolve().SamePayload(chosen)||
                !String.Equals(Path.GetFileName(retained.Proposed.Pack),Path.GetFileName(chosen.Pack),StringComparison.OrdinalIgnoreCase))
                throw new IOException("The selected Lichii build changed. Open Launchers again.");
            return retained;
        }
        void RetainInstalled(CurrentFour chosen,Action idle){
            if(records>=64)throw new IOException("Local release storage is full.");
            string source=Path.ChangeExtension(chosen.Pack,".fdreview");
            string marker=Path.Combine(folder,Path.GetFileName(source));
            Action check=()=>{idle();FourBuild.RequireStable(Bundle.Root);Recheck();};
            check();
            RequireLocal(source);
            using(var receipt=File.OpenRead(source)){
                FourBuild.SameFile(receipt,source);
                if(!Read(source).SameRelease(chosen))throw new IOException("The Lichii review changed.");
                chosen.ValidateTarget(delegate{},()=>{
                    check();
                    if(FourMissing(folder))Directory.CreateDirectory(folder);
                    Game.CheckPath(folder);
                    string digest=RuntimeSet.Sum(receipt);
                    receipt.Position=0;
                    PublishFour(receipt,marker,digest,()=>{check();CheckFourPaths(new[]{receipt});});
                },true);
            }
        }
        internal static bool CanImport(string file){
            if(!LaunchPadApps.LocalPath(file)||file.Length>240||!LaunchPadApps.LongDirectoryNames(file)||
                !String.Equals(Path.GetFullPath(file),file,StringComparison.OrdinalIgnoreCase)||Order(file)<7150000)return false;
            string ext=Path.GetExtension(file);
            return String.Equals(ext,".fdreview",StringComparison.OrdinalIgnoreCase)||
                String.Equals(ext,".fdpack",StringComparison.OrdinalIgnoreCase);
        }
        // Commit only after checking the local review and every archived component.
        // An interrupted import leaves at most a verified archive. Only publishing
        // its receipt activates the release. A retry reuses the untouched archive.
        internal string Import(string path,Action idle,CancellationToken stop){
            if(Issue!=null)throw new IOException(Issue);
            if(!CanImport(path)||new DriveInfo(Path.GetPathRoot(path)).DriveType!=DriveType.Fixed)
                throw new IOException("Choose the numbered .fdreview or .fdpack from a reviewed local Lichii build.");
            string review=Path.ChangeExtension(path,".fdreview");
            string marker=Path.Combine(folder,Path.GetFileName(review));
            string dest=Path.ChangeExtension(marker,".fdpack");
            bool restored=false;
            Action check=delegate{
                stop.ThrowIfCancellationRequested();
                idle();
                FourBuild.RequireStable(Bundle.Root);
                Recheck(null,restored);
            };
            check();
            if(records>64||records==64&&FourMissing(marker))
                throw new IOException("Local release storage is full. Archive an older review and its package before adding another.");
            if(Order(review)<Bundle.Number*10000||Latest!=null&&Order(review)<Order(Latest.Pack))
                throw new IOException("A newer release is already available. Use the bundled build for rollback.");
            if(FourMissing(review)||FourMissing(Path.ChangeExtension(path,".fdpack")))
                throw new IOException("Keep the original numbered .fdreview and .fdpack together.");
            RequireLocal(review);
            using(var receipt=File.OpenRead(review)){
                FourBuild.SameFile(receipt,review);
                var update=Read(review);
                if(Latest!=null&&Order(review)==Order(Latest.Pack)&&!Latest.SamePayload(update))
                    throw new IOException("This revision already exists with different files. Keep both builds separate.");
                using(var data=update.VerifiedPack(update.Pack)){
                    update.VerifyEntries(data,stop.ThrowIfCancellationRequested);
                    Action verify=delegate{
                        check();
                        CheckFourPaths(new[]{receipt,data});
                        Game.CheckPath(Path.GetDirectoryName(folder));
                    };
                    verify();
                    if(FourMissing(folder))Directory.CreateDirectory(folder);
                    Game.CheckPath(folder);
                    if(!FourMissing(marker)&&!Read(marker).SamePayload(update))
                        throw new IOException("This revision already exists with different files. Keep both builds separate.");
                    if(FourMissing(dest)){
                        update.PublishPack(data,dest,verify);
                        restored=needsPack&&String.Equals(dest,Latest.Pack,StringComparison.OrdinalIgnoreCase);
                    }
                    using(var copy=update.VerifiedPack(dest)){
                        verify();
                        CheckFourPaths(new[]{copy});
                        if(FourMissing(marker)){
                            if(records>=64)throw new IOException("Local release storage is full.");
                            string digest=RuntimeSet.Sum(receipt);
                            receipt.Position=0;
                            PublishFour(receipt,marker,digest,()=>{verify();CheckFourPaths(new[]{copy});});
                        }
                        var latest=new PortPlan(Bundle,folder,support,inbox).Latest;
                        if(latest==null||!latest.SamePayload(update)||!String.Equals(latest.Pack,dest,StringComparison.OrdinalIgnoreCase))
                            throw new IOException("A different release was found during import. Refresh Launchers.");
                        return update.Label;
                    }
                }
            }
        }
        internal string Import(string path,CancellationToken stop){
            bool owner;
            using(var gate=new Mutex(false,FourGate,out owner)){
                if(!owner)throw new IOException("Wait for Lichii setup to finish first.");
                return Import(path,()=>Closed(false),stop);
            }
        }
        internal void SetPinned(bool use,Action idle){
            if(unreadablePin)throw new IOException(Issue);
            idle();
            FourBuild.RequireStable(Bundle.Root);
            Recheck();
            if(use==Pinned)return;
            if(use&&!Bundle.Available)throw new IOException("Restore the bundled Lichii package first.");
            if(!use&&Issue!=null)throw new IOException(Issue);
            if(!use&&Latest!=null&&!Upgrade.Available)throw new IOException("Restore the new package before resuming upgrades.");
            var target=use||Latest==null?Bundle:Upgrade;
            target.ValidateTarget(idle,()=>{Recheck();CommitPin(use,idle);});
        }
        void CommitPin(bool use,Action idle){
            Action check=delegate{idle();FourBuild.RequireStable(Bundle.Root);};
            if(use){
                using(var input=new MemoryStream(PauseRecord,false)){
                    string digest=RuntimeSet.Sum(input);input.Position=0;
                    PublishFour(input,PinFile,digest,()=>{check();Recheck();});
                }
            }else{
                var held=new List<FileStream>();
                try{
                    var file=FourBuild.Hold(PinFile,held);
                    LocalProfile(file,PauseRecord);
                    check();
                    Recheck(file);
                    if(Latest!=null&&!Upgrade.Available)throw new IOException("The new package is no longer available.");
                    FourBuild.SameFile(file,PinFile);
                    if(!SetFileInformationByHandle(file.SafeFileHandle,4,new byte[]{1},1))
                        throw new IOException("Could not resume upgrades. Try again when idle.");
                }finally{foreach(var file in held)file.Dispose();}
            }
        }
        internal void SetPinned(bool use,CancellationToken stop){
            bool owner;
            using(var gate=new Mutex(false,FourGate,out owner)){
                if(!owner)throw new IOException("Wait for Lichii setup to finish first.");
                SetPinned(use,()=>{stop.ThrowIfCancellationRequested();Closed(false);});
            }
        }
    }
    internal static PortPlan CurrentPorts(){
        var bundle=BundledLibrary();
        return new PortPlan(bundle,Path.Combine(bundle.Root,"reviews"),FourFiles(),
            Path.Combine(Path.GetDirectoryName(bundle.Pack),"Lichii-ports"));
    }
    internal static CurrentFour CurrentLibrary(){return CurrentPorts().Resolve();}
}
