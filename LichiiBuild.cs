using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;

// Only a reviewed frontend with the same program layout, user profile and
// supporting hashes can replace another. Stock binaries are never modified.
static partial class RendererFG {
    internal sealed class FourBuild {
        internal readonly string From,To,Selected;
        internal readonly bool Pending,Undo;
        internal bool SameBuild {get{return From==To;}}
        internal static string Guidance {get{return GuidanceFor(ApprovedFour());}}
        internal static string GuidanceFor(FourReleases catalog){
            var ids=catalog.Editions.ToArray();
            return ids.Length==1?"Only "+ids[0].Substring(0,8)+" is reviewed. Check a local file against this build. Stock updates stay separate.":
                ids.Length+" reviewed builds. Check compatibility before switching. Stock updates stay separate.";
        }
        internal FourBuild[] IncludeUpdate(FourBuild[] options){
            if(Selected==null||SameBuild||options.Any(o=>o.Pending||o.Target==Target))return options;
            return new[]{this}.Concat(options).ToArray();
        }
        internal string Target {get{return Undo?From:To;}}
        internal string Label {get{return (Pending?(Undo?"Restore ":"Finish "):Selected!=null?"Switch to ":"Use build ")+Target.Substring(0,8);}}
        internal string Prompt {get{return Label+" in portable Lichii 4×? This switches lichii.exe in both local copies. "+
            "The other build stays available here. Both builds use the same portable profile. Back up saves before trying a new version. "+
            "Close Lichii and Eden first. No game will open.";}}
        FourBuild(string from,string to,string selected,bool pending=false,bool undo=false){
            From=from;To=to;Selected=selected;Pending=pending;Undo=undo;
        }
        static string Marker(string root){return Path.Combine(root,"FrameDeck.switch");}
        static string Park(string root,string id,bool backup){
            return Path.Combine(root+".recovery",id+(backup?".backup.bin":".portable.bin"));
        }
        static string Program(string root,bool backup){
            return Path.Combine(backup?root+".recovery":root,FourReleases.Program);
        }
        internal static void RequireStable(string root){
            Game.CheckPath(root);
            if(!FourMissing(Marker(root)))throw new IOException("A portable build switch is unfinished. Choose Finish or Restore under Launchers.");
        }
        static void Compatible(FourReleases catalog,string from,string to){
            var first=catalog.Identify(from);
            var next=catalog.Identify(to);
            if(from==to)throw new IOException("This portable build is already in place. Your shortcuts still work.");
            if(first.Any(item=>item.Key!=FourReleases.Program&&item.Value!=next[item.Key]))
                throw new IOException("This build needs a different runtime package. The installed files were kept.");
        }
        internal static bool CandidateName(string file){
            return LaunchPadApps.LocalPath(file)&&file.Length<260&&
                (String.Equals(Path.GetFileName(file),FourReleases.Program,StringComparison.OrdinalIgnoreCase)||
                 String.Equals(Path.GetExtension(file),".zip",StringComparison.OrdinalIgnoreCase));
        }
        // Bound the central directory before ZipArchive allocates its entry
        // list. Accept a single ordinary ZIP with no archive comment or ZIP64.
        static void ZipLimits(FileStream file){
            byte[] end=new byte[22];
            if(file.Length<end.Length||file.Length>512L*1024*1024)
                throw new IOException("Choose a ZIP up to 512 MiB or select lichii.exe directly.");
            file.Position=file.Length-end.Length;
            if(file.Read(end,0,end.Length)!=end.Length||BitConverter.ToUInt32(end,0)!=0x06054b50||
               BitConverter.ToUInt32(end,4)!=0||BitConverter.ToUInt16(end,20)!=0||
               BitConverter.ToUInt16(end,8)!=BitConverter.ToUInt16(end,10)||BitConverter.ToUInt16(end,10)>2048||
               BitConverter.ToUInt32(end,12)>2097152||
               (long)BitConverter.ToUInt32(end,12)+BitConverter.ToUInt32(end,16)!=file.Position-end.Length)
                throw new IOException("Unsupported ZIP layout. Select lichii.exe directly.");
            file.Position=0;
        }
        // Never extract archive paths, supporting DLLs, settings or profiles.
        // Read only the selected frontend and cap even a false declared size.
        static MemoryStream ZipProgram(string file,Action check){
            RequireLocal(file);
            try{
                using(var input=File.OpenRead(file)){
                    CheckFourPaths(new[]{input});
                    ZipLimits(input);
                    using(var archive=new ZipArchive(input,ZipArchiveMode.Read,true)){
                        var entries=archive.Entries.Where(e=>String.Equals(e.FullName.Replace('\\','/').Split('/').Last(),
                            FourReleases.Program,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
                        if(entries.Length!=1)throw new IOException("Choose a ZIP with exactly one lichii.exe.");
                        var entry=entries[0];
                        string[] parts=entry.FullName.Split('/','\\');
                        if(parts.Length>2||parts.Any(p=>p.Length==0||p.Trim()!=p||p.EndsWith(".")||p.IndexOfAny(Path.GetInvalidFileNameChars())>=0)||
                            entry.Length<=0||entry.Length>134217728)
                            throw new IOException("Choose lichii.exe at the ZIP root or one folder inside, up to 128 MiB.");
                        check();
                        var data=new byte[(int)entry.Length];
                        using(var content=entry.Open()){
                            int pos=0;
                            while(pos<data.Length){
                                check();
                                int count=content.Read(data,pos,Math.Min(1048576,data.Length-pos));
                                if(count<=0)throw new InvalidDataException();
                                pos+=count;
                            }
                            if(content.ReadByte()!=-1)throw new InvalidDataException();
                        }
                        CheckFourPaths(new[]{input});
                        return new MemoryStream(data,false);
                    }
                }
            }catch(InvalidDataException){throw new IOException("Could not read the ZIP. Choose the original portable build.");}
        }
        static Stream Candidate(string file,FourReleases catalog,out string id,Action check){
            check();
            if(!CandidateName(file)||
               Path.GetFullPath(file)!=file||new DriveInfo(Path.GetPathRoot(file)).DriveType!=DriveType.Fixed)
                throw new IOException("Select a local portable lichii.exe or ZIP.");
            Game.CheckPath(Path.GetDirectoryName(file));
            string found=null;
            Func<string,bool> accept=digest=>{
                if(!catalog.Editions.Contains(digest))
                    throw new IOException("This executable has no reviewed portable 4× build in FrameDeck. Keep stock updates separate. Your current 4× shortcuts stay in place.");
                found=digest;return true;
            };
            Stream stream;
            if(file.EndsWith(".zip",StringComparison.OrdinalIgnoreCase)){
                stream=ZipProgram(file,check);
                try{check();accept(RuntimeSet.Sum(stream));check();stream.Position=0;}
                catch{stream.Dispose();throw;}
            }else stream=FourComponent(file,accept);
            id=found;return stream;
        }
        // Only the two fixed filenames are considered. Discovery never creates
        // a directory, scans downloads, starts a process or switches builds.
        internal static string Discover(string root,FourReleases catalog,string current,Action<FourBuild> offer,Action check=null){
            if(check==null)check=delegate{};
            check();
            string folder=root+".update",path=Path.Combine(folder,FourReleases.Program);
            FourBuild found;
            try{
                if(!RecoveryFolder(folder,folder,false))return "";
                string zip=Path.Combine(folder,"lichii.zip");
                bool program=!FourMissing(path),packed=!FourMissing(zip);
                if(!program&&!packed)return "";
                if(program&&packed)return " Two local updates found. Choose Check a build to pick one.";
                if(packed)path=zip;
                string target;
                using(Candidate(path,catalog,out target,check)){
                    check();
                    if(target==current)return " The local update matches this edition.";
                    Compatible(catalog,current,target);
                    found=new FourBuild(current,target,path);
                }
            }catch(Exception ex){
                if(Game.DiskFault(ex)||AuditIssue(ex,false)==null&&!(ex is ArgumentException||ex is NotSupportedException))throw;
                return " Local update unavailable. Choose Check a build for details.";
            }
            check();
            offer(found);
            return " A reviewed edition is available under Portable updates.";
        }
        internal FourBuild Recheck(string root,FourReleases catalog,Action check){
            var plan=Inspect(root,catalog,Selected,Selected==null?Target:null,check);
            if(plan.Target!=Target||From!=null&&plan.From!=From)
                throw new IOException("The portable build changed. Choose Check files to refresh the list.");
            return plan;
        }
        internal FourBuild Recheck(CancellationToken stop){
            return Recheck(FourRoot,ApprovedFour(),stop.ThrowIfCancellationRequested);
        }
        internal static FourBuild Inspect(string root,FourReleases catalog,string selected,string parked,Action check){
            check();
            if((selected==null)==(parked==null))throw new IOException("Choose one portable build.");
            string to=parked;
            using(var candidate=selected==null?null:Candidate(selected,catalog,out to,check)){
                var active=new FourRecovery();
                WithFour(root,catalog,false,check,null,true,active,null,check);
                if(active.Restored+active.BackedUp!=0)throw new IOException("Choose Repair copies before switching builds.");
                if(selected!=null&&active.ProgramId==to)return new FourBuild(to,to,selected);
                Compatible(catalog,active.ProgramId,to);
                if(parked!=null){
                    foreach(bool backup in new[]{false,true}){
                        check();
                        using(FourComponent(Park(root,to,backup),to)){}
                    }
                }
                return new FourBuild(active.ProgramId,to,selected);
            }
        }
        internal static FourBuild Inspect(string selected,string parked,CancellationToken stop){
            return Inspect(FourRoot,ApprovedFour(),selected,parked,stop.ThrowIfCancellationRequested);
        }
        internal static object Work(CancellationToken stop,Func<object> execute,Action refresh){
            stop.ThrowIfCancellationRequested();
            object result;
            try{result=execute();}
            catch(Exception ex){
                if(!stop.IsCancellationRequested&&!(ex is OperationCanceledException)&&!Game.DiskFault(ex))refresh();
                throw;
            }
            stop.ThrowIfCancellationRequested();
            refresh();
            return result;
        }
        internal static FourBuild[] Options(string root,FourReleases catalog){
            Game.CheckPath(root);
            string marker=Marker(root);
            if(!FourMissing(marker)){
                RequireLocal(marker);
                byte[] bytes=new byte[129];
                using(var record=File.OpenRead(marker)){
                    CheckFourPaths(new[]{record});
                    if(record.Length!=bytes.Length||record.Read(bytes,0,bytes.Length)!=bytes.Length)
                        throw new IOException("Unrecognized switch record. No files changed.");
                }
                var ids=Encoding.ASCII.GetString(bytes).Split('\n');
                if(ids.Length!=2)throw new IOException("Unrecognized switch record. No files changed.");
                Compatible(catalog,ids[0],ids[1]);
                return new[]{new FourBuild(ids[0],ids[1],null,true),new FourBuild(ids[0],ids[1],null,true,true)};
            }
            if(catalog.Editions.Count()<2||!RecoveryFolder(root+".recovery",root+".recovery",false))return new FourBuild[0];
            return catalog.Editions.Where(id=>!FourMissing(Park(root,id,false))&&!FourMissing(Park(root,id,true)))
                .Select(id=>new FourBuild(null,id,null)).ToArray();
        }
        internal static FourBuild[] Options(){return Options(FourRoot,ApprovedFour());}
        byte[] Record {get{return Encoding.ASCII.GetBytes(From+"\n"+To);}}

        // A locked file is identified by both name and digest. Rename the
        // open handle into an empty slot, never replace a path by name.
        internal static void SameFile(FileStream file,string path){
            Game.CheckPath(Path.GetDirectoryName(path));
            Compare.FileId info;
            var actual=new StringBuilder(1024);
            uint n=GetFinalPathNameByHandle(file.SafeFileHandle,actual,1024,0);
            if(n==0||n>=1024||!String.Equals(actual.ToString(),@"\\?\"+path,StringComparison.OrdinalIgnoreCase)||
               !Compare.GetFileInformationByHandle(file.SafeFileHandle,out info)||info.links!=1)
                throw new IOException("Portable file identity changed. Check both copies.");
        }
        internal static FileStream Hold(string path,List<FileStream> held){
            RequireLocal(path);
            var rights=System.Security.AccessControl.FileSystemRights.Read|System.Security.AccessControl.FileSystemRights.Delete;
            var file=new FileStream(path,FileMode.Open,rights,FileShare.None,65536,FileOptions.None);
            held.Add(file);
            SameFile(file,path);
            if(file.Length>134217728)throw new IOException("Unexpected portable file size.");
            return file;
        }
        sealed class Slot {
            internal string Active,Current,Desired,OldPark,NewPark;
            internal FileStream Old,Next;
            internal void Move(Action check){
                if(Current==Desired)return;
                if(Current!=null){
                    check();SameFile(Old,Active);
                    RenameFour(Old,OldPark);
                }
                check();SameFile(Next,NewPark);
                RenameFour(Next,Active);
            }
            internal void Verify(){
                SameFile(Next,Active);SameFile(Old,OldPark);
                if(!FourMissing(NewPark))throw new IOException("Portable version storage changed. Check both copies.");
            }
        }
        Slot OpenSlot(string root,bool backup,List<FileStream> held){
            string other=Undo?To:From;
            var slot=new Slot{Active=Program(root,backup),Desired=Target,
                OldPark=Park(root,other,backup),NewPark=Park(root,Target,backup)};
            if(!FourMissing(slot.Active)){
                var live=Hold(slot.Active,held);
                slot.Current=RuntimeSet.Sum(live);
                if(slot.Current==other)slot.Old=live;
                else if(slot.Current==Target)slot.Next=live;
                else throw new IOException("The installed portable build changed. Check files again.");
            }
            if(!Pending&&slot.Current!=From)throw new IOException("The current build changed. Choose Check files.");
            if(slot.Old==null){
                slot.Old=Hold(slot.OldPark,held);
                if(RuntimeSet.Sum(slot.Old)!=other)throw new IOException("The previous portable build could not be verified.");
            }else if(!FourMissing(slot.OldPark))throw new IOException("Unexpected previous build file. Both copies were kept.");
            if(slot.Next==null){
                if(!FourMissing(slot.NewPark)){
                    slot.Next=Hold(slot.NewPark,held);
                    if(RuntimeSet.Sum(slot.Next)!=Target)throw new IOException("The saved portable build could not be verified.");
                }else if(Selected==null)throw new IOException("The selected portable build is missing.");
            }else if(!FourMissing(slot.NewPark))throw new IOException("An extra portable build appeared. Both copies were kept.");
            return slot;
        }
        internal string Apply(string root,FourReleases catalog,Action check,CancellationToken stop=default(CancellationToken)){
            if(From==null)throw new IOException("Check the build again before switching.");
            Compatible(catalog,From,To);
            var held=new List<FileStream>();
            Stream source=null;
            try{
                check();
                if(!Pending)RequireStable(root);
                FourLayout(root,catalog);
                string cache=root+".recovery";
                Game.CheckPath(cache);
                var manifest=catalog.Identify(From);
                var support=new List<FileStream>();
                foreach(var item in manifest){
                    if(item.Key==FourReleases.Program)continue;
                    foreach(string folder in new[]{root,cache}){
                        stop.ThrowIfCancellationRequested();
                        string path=Path.Combine(folder,item.Key);
                        Game.CheckPath(Path.GetDirectoryName(path));
                        var part=FourComponent(path,item.Value);
                        held.Add(part);support.Add(part);
                    }
                }
                if(Selected!=null){
                    stop.ThrowIfCancellationRequested();
                    string id;
                    source=Candidate(Selected,catalog,out id,stop.ThrowIfCancellationRequested);
                    if(id!=To)throw new IOException("Selected file changed. Check the new build again.");
                }
                stop.ThrowIfCancellationRequested();
                var copy=OpenSlot(root,true,held);
                stop.ThrowIfCancellationRequested();
                var slots=new[]{copy,OpenSlot(root,false,held)};
                foreach(var slot in slots){
                    if(slot.Next!=null)continue;
                    check();
                    source.Position=0;
                    PublishFour(source,slot.NewPark,Target,check);
                    slot.Next=Hold(slot.NewPark,held);
                    if(RuntimeSet.Sum(slot.Next)!=Target)throw new IOException("Staged build changed. No switch started.");
                }
                string marker=Marker(root);
                if(!Pending){
                    check();
                    using(var record=new MemoryStream(Record,false)){
                        string hash=RuntimeSet.Sum(record);
                        record.Position=0;PublishFour(record,marker,hash,check);
                    }
                }
                var journal=Hold(marker,held);
                LocalProfile(journal,Record);
                // Keep all 26 support files read-locked. Check the full
                // layout at both ends and the affected paths at each move.
                FourLayout(root,catalog);
                CheckFourPaths(support);
                Action guard=delegate{
                    check();
                    SameFile(journal,marker);
                };
                foreach(var slot in slots)slot.Move(guard);
                guard();
                FourLayout(root,catalog);
                CheckFourPaths(support);
                foreach(var slot in slots)slot.Verify();
                LocalProfile(journal,Record);
                check();
                if(!SetFileInformationByHandle(journal.SafeFileHandle,4,new byte[]{1},1))
                    throw new IOException("Build verified. Choose Finish or Restore again to complete the switch.");
                return "Portable "+Target.Substring(0,8)+" verified in both copies. Your profile and shortcuts stay in place. Check the renderer during play.";
            }finally{if(source!=null)source.Dispose();foreach(var file in held)file.Dispose();}
        }
        internal string Apply(Hardware gpu,CancellationToken stop){
            bool owner;
            using(var gate=new Mutex(false,FourGate,out owner)){
                if(!owner)throw new IOException("Another portable operation is in progress.");
                // Finishing or reversing an interrupted, approved move does
                // not launch anything. Recovery survives a change of GPU.
                if(!Pending)FourInfo(FourRoot,gpu);
                return Apply(FourRoot,ApprovedFour(),delegate{
                    stop.ThrowIfCancellationRequested();
                    Closed(false);
                    stop.ThrowIfCancellationRequested();
                },stop);
            }
        }
    }
}
