using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

sealed partial class InstallWatch {
    const int MaxBook=2097152;
    const string Excluded="exclude.txt";
    const string Pending=Book+".pending";
    const string ChangedMessage="Settings changed. Restart FrameDeck and check Game watch and Manage libraries.";
    const string InterruptedMessage="Game watch save interrupted. Close FrameDeck and review "+Book+" and "+Pending+" before enabling Game watch.";
    sealed class Receipt {
        internal string Path;
        internal byte[] Bytes;
        internal Compare.FileId Id;
        internal bool Same(Receipt next){
            return next!=null&&String.Equals(Path,next.Path,StringComparison.OrdinalIgnoreCase)&&
                Id.Same(next.Id)&&Bytes.SequenceEqual(next.Bytes);
        }
    }
    Receipt original;
    string[] selectedDrives;
    internal bool SameConsent(InstallWatch saved){
        return saved!=null&&original!=null&&original.Same(saved.original)&&saved.Other==Other&&
            Drives.SequenceEqual(saved.Drives,StringComparer.OrdinalIgnoreCase);
    }

    // Open the leaf itself. Deny normal writers and replacement for the duration of each read.
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true,SetLastError=true)]
    static extern SafeFileHandle CreateFileW(string path,uint access,uint share,IntPtr security,uint mode,uint flags,IntPtr template);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool SetFileInformationByHandle(SafeFileHandle file,int kind,byte[] info,uint size);
    static IOException LedgerFault(int code){
        return new IOException("Cannot access FrameDeck settings. Check file access and Manage libraries. Windows error "+code+".",
            unchecked((int)0x80070000)|code);
    }
    // Preference edits use the same exclusive open and handle disposition
    // as the watch ledger. A rewrite also needs write access on an existing file.
    internal static FileStream OpenChoiceFile(string path,bool edit=false,bool create=false,bool remove=false){
        return OpenBookFile(path,edit,create,edit&&!remove);
    }
    internal static void DeleteOpenedChoice(FileStream file){Discard(file);}
    static FileStream OpenBookFile(string path,bool edit=false,bool create=false,bool rewrite=false){
        uint access=0x80000000u|(edit?0x10000u:0u)|(create||rewrite?0x40000000u:0u);
        var h=CreateFileW(path,access,edit?0u:1u,IntPtr.Zero,create?1u:3u,0x00200080u,IntPtr.Zero);
        if(h.IsInvalid){
            int code=Marshal.GetLastWin32Error();
            h.Dispose();
            if(!create&&code==2)return null;
            throw LedgerFault(code);
        }
        try{return new FileStream(h,create||rewrite?FileAccess.ReadWrite:FileAccess.Read);}
        catch{h.Dispose();throw;}
    }
    static Receipt ReadBookFile(string path,FileStream stream,int max){
        Compare.FileId id;
        if(!Compare.GetFileInformationByHandle(stream.SafeFileHandle,out id)||id.links!=1||
            (id.attributes&(uint)(FileAttributes.Directory|FileAttributes.ReparsePoint|FileAttributes.Offline|FileAttributes.System))!=0||
            stream.Length>max)throw new IOException("Unsafe or oversized settings file. Check the folder and file access.");
        var bytes=new byte[(int)stream.Length];
        stream.Position=0;
        for(int read=0;read<bytes.Length;){
            int n=stream.Read(bytes,read,bytes.Length-read);
            if(n<=0)throw new IOException(ChangedMessage);
            read+=n;
        }
        return new Receipt{Path=path,Bytes=bytes,Id=id};
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true,SetLastError=true)]
    static extern uint GetFileAttributesW(string path);
    static bool ExistsStrict(string path){
        if(GetFileAttributesW(path)!=UInt32.MaxValue)return true;
        int code=Marshal.GetLastWin32Error();
        if(code==2)return false;
        throw LedgerFault(code);
    }
    static void CheckLedger(string home){
        Game.CheckPath(home);
        if(ExistsStrict(System.IO.Path.Combine(home,Pending)))throw new IOException(InterruptedMessage);
        if(ExistsStrict(Path.Combine(home,Excluded+".pending")))
            throw new IOException("Drive settings need review. Close FrameDeck and check exclude.txt and exclude.txt.pending before resuming Game watch.");
    }
    static bool Drive(string root){
        return root.Length==3&&root[0]>='A'&&root[0]<='Z'&&root[1]==':'&&root[2]=='\\';
    }
    static string[] ApplyExclusions(string[] drives,string path,FileStream blocked){
        if(blocked==null)return drives.ToArray();
        var data=ReadBookFile(path,blocked,16384);
        using(var text=new StreamReader(new MemoryStream(data.Bytes),new UTF8Encoding(false,true),true)){
            var lines=new List<string>();
            string line;
            while((line=text.ReadLine())!=null)lines.Add(line);
            var omitted=ParseExclusions(lines);
            return drives.Where(x=>!omitted.Contains(x)).ToArray();
        }
    }
    static HashSet<string> ParseExclusions(IEnumerable<string> lines){
        var excluded=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var line in lines){
            if(line.Length==0)continue;
            if(!Drive(line.ToUpperInvariant()))throw new IOException("Check the excluded drives in Manage libraries.");
            excluded.Add(line);
        }
        return excluded;
    }
    static void ConfirmMissing(string path,FileStream file){
        if(file==null&&ExistsStrict(path))throw new IOException(ChangedMessage);
    }
    static InstallWatch DecodeBook(Receipt input){
        using(var text=new StreamReader(new MemoryStream(input.Bytes),new UTF8Encoding(false,true),true)){
            var mode=text.ReadLine();
            var roots=text.ReadLine();
            var status=text.ReadLine();
            if(mode!=Consent&&mode!=All||String.IsNullOrEmpty(roots)||roots.Length>103||status==null)
                throw new IOException("Incomplete Game watch settings. Review Game watch.");
            var selected=roots.Split('|');
            if(!selected.All(Drive)||selected.Distinct().Count()!=selected.Length)
                throw new IOException("Check Game watch drive selections in Manage libraries.");
            var watch=new InstallWatch{original=input,selectedDrives=selected,Other=mode==All,Status=status};
            string key;
            while((key=text.ReadLine())!="end"){
                if(key==null||key.Length!=64||!Regex.IsMatch(key,"^[0-9A-F]{64}$"))
                    throw new IOException("Incomplete Game watch progress. Review Game watch.");
                watch.Done.Add(key);
            }
            if(text.ReadLine()!=null)throw new IOException("Unexpected Game watch data. Review Game watch.");
            return watch;
        }
    }
    internal static InstallWatch Load(string home){
        return ReadWatch(home,null);
    }
    static InstallWatch ReadWatch(string home,Action duringRead){
        try{File.GetAttributes(home);}
        catch(FileNotFoundException){return null;}
        catch(DirectoryNotFoundException){return null;}
        CheckLedger(home);
        string path=Path.GetFullPath(Path.Combine(home,Book)),exclusions=Path.Combine(home,Excluded);
        using(var file=OpenBookFile(path)){
            if(file==null)return null;
            var watch=DecodeBook(ReadBookFile(path,file,MaxBook));
            using(var blocked=OpenBookFile(exclusions)){
                watch.Drives=ApplyExclusions(watch.selectedDrives,exclusions,blocked);
                if(duringRead!=null)duringRead();
                ConfirmMissing(exclusions,blocked);
                CheckLedger(home);
                return watch.Drives.Length==0?null:watch;
            }
        }
    }
    // Both moves refuse existing destinations. Always rename or retire the handle we verified.
    static void MoveBook(FileStream file,string path){
        var name=Encoding.Unicode.GetBytes(path);
        int size=2*IntPtr.Size;
        var data=new byte[size+4+name.Length+2];
        BitConverter.GetBytes(name.Length).CopyTo(data,size);
        name.CopyTo(data,size+4);
        if(!SetFileInformationByHandle(file.SafeFileHandle,3,data,(uint)data.Length))
            throw LedgerFault(Marshal.GetLastWin32Error());
    }
    static void Discard(FileStream file){
        if(!SetFileInformationByHandle(file.SafeFileHandle,4,BitConverter.GetBytes(1),4))
            throw LedgerFault(Marshal.GetLastWin32Error());
    }
    void CheckOriginal(string path,FileStream file){
        if(file==null?original!=null:original==null||
                (File.GetAttributes(path)&FileAttributes.ReadOnly)!=0||!original.Same(ReadBookFile(path,file,MaxBook)))
            throw new IOException(ChangedMessage);
    }
    byte[] EncodeBook(string[] roots){
        using(var bytes=new MemoryStream()){
            using(var writer=new StreamWriter(bytes,new UTF8Encoding(false,true),4096,true)){
                writer.WriteLine(Other?All:Consent);
                writer.WriteLine(String.Join("|",roots));
                writer.WriteLine(Regex.Replace(Status??"",@"[\r\n]+"," "));
                foreach(string key in Done.OrderBy(x=>x))writer.WriteLine(key);
                writer.WriteLine("end");
            }
            if(bytes.Length>MaxBook)throw new IOException("Game watch progress is too large to save.");
            return bytes.ToArray();
        }
    }
    internal void Save(string home){SaveBook(home,null);}
    void SaveBook(string home,Action<int> step){
        CheckLedger(home);
        var path=Path.GetFullPath(Path.Combine(home,Book));
        var pending=path+".pending";
        var exclusions=Path.Combine(home,Excluded);
        var roots=selectedDrives??Drives.ToArray();
        byte[] bytes=EncodeBook(roots);
        DecodeBook(new Receipt{Bytes=bytes});
        using(var next=OpenBookFile(path+"."+Guid.NewGuid().ToString("N")+".tmp",true,true)){
            bool published=false;
            try{
                next.Write(bytes,0,bytes.Length);next.Flush(true);
                var staged=ReadBookFile(path,next,MaxBook);
                if(!bytes.SequenceEqual(staged.Bytes))throw new IOException(ChangedMessage);
                if(step!=null)step(0);
                using(var current=OpenBookFile(path,true))
                using(var blocked=OpenBookFile(exclusions)){
                    CheckOriginal(path,current);
                    if(!ApplyExclusions(roots,exclusions,blocked).SequenceEqual(Drives))throw new IOException(ChangedMessage);
                    if(step!=null)step(1);
                    CheckLedger(home);
                    ConfirmMissing(exclusions,blocked);
                    if(current!=null)MoveBook(current,pending);
                    try{
                        if(step!=null)step(2);
                        ConfirmMissing(exclusions,blocked);
                        MoveBook(next,path);
                        published=true;
                    }catch{
                        if(current!=null){
                            try{MoveBook(current,path);}
                            catch(IOException){throw new IOException(InterruptedMessage);}
                        }
                        throw;
                    }
                    if(current!=null)Discard(current);
                    original=ReadBookFile(path,next,MaxBook);
                    selectedDrives=roots;
                }
            }finally{if(!published)Discard(next);}
        }
    }
    // An explicit off request must not depend on an unrelated watch ledger being writable.
    // Keep the original bytes and file identity across modal dialogs. An absent
    // file means create-only. A pending copy requires review before any retry.
    internal sealed class Choice {
        const string Changed="Settings changed while this window was open. Reopen Settings or Manage libraries and review the current choices.";
        readonly string path;
        readonly Receipt original;
        string PendingPath {get{return path+".pending";}}
        string Interrupted {get{return "Save interrupted. Close FrameDeck and review "+Path.GetFileName(path)+" and "+Path.GetFileName(PendingPath)+" in the FrameDeck settings folder before retrying.";}}
        internal bool Exists {get{return original!=null;}}
        internal string[] Lines {
            get{
                if(!Exists)return new string[0];
                using(var text=new StreamReader(new MemoryStream(original.Bytes),new UTF8Encoding(false,true),true)){
                    var lines=new List<string>();
                    string line;
                    while((line=text.ReadLine())!=null)lines.Add(line);
                    return lines.ToArray();
                }
            }
        }
        void CheckFolder(){
            Game.CheckPath(Path.GetDirectoryName(path));
            if(ExistsStrict(PendingPath))throw new IOException(Interrupted);
        }
        Choice(string name,Receipt stored){path=name;original=stored;}
        internal Choice(string home,bool drives){
            path=Path.GetFullPath(Path.Combine(home,drives?Excluded:"auto.txt"));
            try{File.GetAttributes(home);}
            catch(FileNotFoundException){return;}
            catch(DirectoryNotFoundException){return;}
            CheckFolder();
            using(var file=OpenBookFile(path)){
                if(file!=null)original=ReadBookFile(path,file,16384);
                CheckFolder();
                ConfirmMissing(path,file);
            }
        }
        internal void Require(string home,bool drives){
            var full=Path.GetFullPath(Path.Combine(home,drives?Excluded:"auto.txt"));
            if(!String.Equals(path,full,StringComparison.OrdinalIgnoreCase))throw new IOException(Changed);
        }
        void Verify(FileStream file){
            if(file==null?Exists:!Exists||!original.Same(ReadBookFile(path,file,16384)))
                throw new IOException(Changed);
        }
        internal void Check(){
            if(!Exists){
                try{File.GetAttributes(Path.GetDirectoryName(path));}
                catch(FileNotFoundException){return;}
                catch(DirectoryNotFoundException){return;}
            }
            CheckFolder();
            using(var current=OpenBookFile(path)){
                Verify(current);
                CheckFolder();
                ConfirmMissing(path,current);
            }
        }
        internal Choice Commit(string[] lines,Action guard=null,Action<int> step=null){
            if(Exists||lines==null)CheckFolder();
            else{
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                CheckFolder();
            }
            var bytes=lines==null?null:new UTF8Encoding(false,true).GetBytes(
                String.Concat(lines.Select(x=>x+Environment.NewLine)));
            if(bytes!=null&&bytes.Length>16384)throw new IOException("Preference is too large.");
            using(var next=bytes==null?null:OpenBookFile(path+"."+Guid.NewGuid().ToString("N")+".tmp",true,true)){
                bool published=false;
                try{
                    if(next!=null){
                        next.Write(bytes,0,bytes.Length);next.Flush(true);
                        if(!ReadBookFile(path,next,16384).Bytes.SequenceEqual(bytes))throw new IOException(Changed);
                    }
                    if(step!=null)step(0);
                    using(var current=OpenBookFile(path,true)){
                        Verify(current);
                        if(current!=null&&(File.GetAttributes(path)&FileAttributes.ReadOnly)!=0)throw new IOException("Settings are read-only.");
                        if(step!=null)step(1);
                        CheckFolder();
                        if(guard!=null)guard();
                        if(next==null){
                            if(current!=null)Discard(current);
                            else ConfirmMissing(path,current);
                            return null;
                        }
                        if(current!=null)MoveBook(current,PendingPath);
                        try{
                            if(step!=null)step(2);
                            if(current==null)CheckFolder();
                            if(guard!=null)guard();
                            MoveBook(next,path);
                            published=true;
                        }catch{
                            if(current!=null){
                                try{MoveBook(current,path);}
                                catch(IOException){throw new IOException(Interrupted);}
                            }
                            throw;
                        }
                        if(current!=null)Discard(current);
                        return new Choice(path,ReadBookFile(path,next,16384));
                    }
                }finally{if(next!=null&&!published)Discard(next);}
            }
        }
    }

    internal sealed class DriveSelection {
        Choice source;
        readonly HashSet<string> omitted;
        internal bool Saved {get{return source.Exists;}}
        internal DriveSelection(string home){
            source=new Choice(home,true);
            omitted=ParseExclusions(source.Lines);
        }
        internal List<string> Included(IEnumerable<string> drives){
            return drives.Where(x=>!omitted.Contains(x)).ToList();
        }
        internal bool Allows(string drive){return Saved&&!omitted.Contains(drive);}
        internal void Check(){source.Check();}
        internal void Save(IEnumerable<string> shown,IEnumerable<string> chosen,bool remember,Action guard=null){
            var found=shown.ToArray();
            var selected=chosen.ToArray();
            var comparer=StringComparer.OrdinalIgnoreCase;
            if(selected.Length==0||!found.All(Drive)||selected.Except(found,comparer).Any())
                throw new IOException("The available drives changed. Reopen Manage libraries.");
            if(!remember){
                // A one-time scan must not silently erase previous drive exclusions.
                if(guard!=null)guard();
                source.Check();
                return;
            }
            var keep=omitted.Except(found,comparer).Concat(found.Except(selected,comparer));
            var lines=keep.Select(x=>x.ToUpperInvariant()).Distinct().OrderBy(x=>x,StringComparer.Ordinal).ToArray();
            if(Saved&&omitted.SetEquals(lines)){
                if(guard!=null)guard();
                source.Check();
                return;
            }
            source=source.Commit(lines,guard);
            omitted.Clear();
            omitted.UnionWith(lines);
        }
    }

    internal static Action PrepareSetupOff(string home,AutoInstall.Preference policy){
        if(!policy.Enabled)return null;
        return delegate{
            policy.CheckedSource(home).Commit(null);
        };
    }
    internal static void DisableSetup(Action reviewed,string home,InstallWatch watch){
        if(reviewed==null)throw new IOException("Review Auto setup before turning it off.");
        reviewed();
        try{Disable(home,watch);}
        catch(Exception ex){
            if(Game.DiskFault(ex)||!(ex is IOException||ex is UnauthorizedAccessException))throw;
            throw new IOException("Auto setup is off. The Game watch file could not be retired. Review it before enabling Auto setup again. "+ex.Message,ex);
        }
    }
    internal static void CheckBeforeEnable(string home){
        try{File.GetAttributes(home);}
        catch(FileNotFoundException){return;}
        catch(DirectoryNotFoundException){return;}
        CheckLedger(home);
        if(ExistsStrict(Path.Combine(home,Book)))
            throw new IOException("A previous Game watch file remains. Review "+Book+" in the FrameDeck data folder before enabling Auto setup.");
    }
    internal static void Disable(string home,InstallWatch expected){
        CheckLedger(home);
        var path=Path.GetFullPath(Path.Combine(home,Book));
        using(var current=OpenBookFile(path,true)){
            if(current==null)return;
            if(expected==null)throw new IOException(ChangedMessage);
            expected.CheckOriginal(path,current);
            Discard(current);
        }
    }

#if FRAMEDECK_TEST
    internal static void CheckLedgerFixture(string parent){
        string home=Directory.CreateDirectory(Path.Combine(parent,"WatchLedger")).FullName;
        var file=Path.Combine(home,Book);
        var pending=Path.Combine(home,Pending);
        var exclusions=Path.Combine(home,Excluded);
        Action<bool,string> expect=(ok,why)=>{if(!ok)throw new Exception("Watch ledger: "+why);};
        Action<Action,string> refused=(operation,why)=>{
            try{operation();}
            catch(IOException){return;}
            catch(UnauthorizedAccessException){return;}
            throw new Exception("Watch ledger accepted "+why);
        };
        var watch=new InstallWatch{Drives=new[]{@"C:\",@"D:\"},Status="first"};
        watch.Done.Add(new string('A',64));
        expect(Load(home)==null,"empty settings");
        watch.Save(home);
        string[] legacy=File.ReadAllLines(file);
        expect(legacy.SequenceEqual(new[]{Consent,@"C:\|D:\","first",new string('A',64),"end"}),"v1 bytes");
        File.WriteAllText(exclusions,@"d:\");
        var checkedWatch=ReadWatch(home,delegate{
            refused(()=>File.WriteAllText(file,"replacement"),"book write during read");
            refused(()=>File.Delete(file),"book removal during read");
            refused(()=>File.WriteAllText(exclusions,""),"exclusion change during read");
        });
        expect(checkedWatch.Drives.SequenceEqual(new[]{@"C:\"})&&!checkedWatch.Other&&checkedWatch.Done.SetEquals(watch.Done),
            "one source and exclusions");
        checkedWatch.Other=true;
        checkedWatch.Save(home);
        var refreshed=Load(home);
        expect(refreshed.SameConsent(checkedWatch)&&refreshed.Other&&refreshed.Drives.Length==1&&
            File.ReadAllLines(file)[1]==legacy[1],"preserve filtered drive selection");
        refused(()=>watch.Save(home),"stale writer");
        refused(()=>Disable(home,watch),"stale disable");
        var current=File.ReadAllBytes(file);
        refused(()=>new InstallWatch{Drives=new[]{@"C:\"}}.Save(home),"unreviewed takeover");
        expect(File.ReadAllBytes(file).SequenceEqual(current),"new settings intact");
        using(File.Open(exclusions,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
            refused(()=>Load(home),"locked exclusions");
            refused(()=>refreshed.Save(home),"save against locked exclusions");
        }
        using(File.Open(file,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
            refused(()=>Load(home),"locked book");
            refused(()=>refreshed.Save(home),"save against locked book");
        }
        File.WriteAllText(exclusions,"wrong");
        refused(()=>Load(home),"malformed exclusions");
        File.Delete(exclusions);
        Directory.CreateDirectory(exclusions);
        refused(()=>Load(home),"exclusion directory");
        Directory.Delete(exclusions);
        refused(()=>ReadWatch(home,()=>File.WriteAllText(exclusions,@"C:\")),"late exclusion");
        expect(Load(home).Drives.SequenceEqual(new[]{@"D:\"}),"late exclusion retained");
        refused(()=>refreshed.Save(home),"scope change during status update");
        File.Delete(exclusions);
        expect(File.ReadAllBytes(file).SequenceEqual(current),"excluded save preserved");
        Console.WriteLine("PASS Game watch single snapshot, locked and late exclusions, stale consent and legacy reader");

        var writer=Load(home);
        var clock=File.GetLastWriteTimeUtc(file);
        byte[] edited=(byte[])current.Clone();
        int at=Encoding.UTF8.GetString(edited).IndexOf("first",StringComparison.Ordinal);
        expect(at>0,"status fixture");
        edited[at]=(byte)'F';
        refused(()=>writer.SaveBook(home,n=>{
            if(n==0){File.WriteAllBytes(file,edited);File.SetLastWriteTimeUtc(file,clock);}
        }),"same-time rewrite");
        expect(File.ReadAllBytes(file).SequenceEqual(edited)&&File.GetLastWriteTimeUtc(file)==clock,"external edit retained");
        writer=Load(home);
        string displaced=file+".fixture";
        File.Move(file,displaced);
        refused(()=>writer.Save(home),"recreate removed ledger");
        expect(!File.Exists(file),"no resurrection");
        File.WriteAllBytes(file,edited);File.SetLastWriteTimeUtc(file,clock);
        refused(()=>writer.Save(home),"replacement with identical bytes");
        writer=Load(home);
        writer.Status="later";
        refused(()=>writer.SaveBook(home,n=>{
            if(n==1){
                refused(()=>File.WriteAllText(file,"race"),"competing overwrite");
                refused(()=>File.Delete(file),"competing deletion");
            }
            if(n==2)throw new IOException("simulated publish failure");
        }),"interrupted publish");
        expect(!File.Exists(pending)&&File.ReadAllBytes(file).SequenceEqual(edited),"restore exact baseline");
        writer.Save(home);
        expect(Load(home).Status=="later"&&!Directory.GetFiles(home,"*.tmp").Any(),"retry cleanly");
        var last=File.ReadAllBytes(file);
        refused(()=>writer.SaveBook(home,n=>{
            if(n==2)File.WriteAllText(file,"external");
        }),"occupied destination");
        expect(File.ReadAllText(file)=="external"&&File.ReadAllBytes(pending).SequenceEqual(last),"protect both files");
        refused(()=>Load(home),"unresolved recovery");
        refused(()=>Disable(home,writer),"remove ambiguous state");
        File.Delete(file);File.Move(pending,file);
        var final=Load(home);
        Disable(home,final);
        expect(Load(home)==null&&!Directory.GetFiles(home,"*.tmp").Any(),"disable only verified file");
        File.WriteAllText(file,Consent+"\r\nC:\\\r\nstatus\r\n");
        refused(()=>Load(home),"missing end");
        using(var f=File.OpenWrite(file))f.SetLength(MaxBook+1);
        refused(()=>Load(home),"oversized progress");
        refused(()=>new InstallWatch{Drives=new[]{@"C:\"}}.Save(home),"overwrite oversized settings");
        expect(new FileInfo(file).Length==MaxBook+1,"invalid settings preserved for review");
        Console.WriteLine("PASS Game watch replaced bytes and identity, rollback, collision recovery and verified disable");
        CheckSetupOffFixture(Directory.CreateDirectory(Path.Combine(parent,"SetupOff")).FullName);
        CheckChoiceFixture(parent);
    }
    static void CheckChoiceFixture(string parent){
        var home=Directory.CreateDirectory(Path.Combine(parent,"SetupChoice")).FullName;
        var file=Path.Combine(home,"auto.txt");
        var book=Path.Combine(home,Book);
        var exclusions=Path.Combine(home,Excluded);
        var prior=file+".pending";
        Action<bool,string> expect=(ok,why)=>{if(!ok)throw new Exception("Preference review: "+why);};
        Action<Action,string> refused=(change,why)=>{
            try{change();}catch(IOException){return;}catch(UnauthorizedAccessException){return;}
            throw new Exception("Unreviewed preference change: "+why);
        };
        var initial=AutoInstall.Load(home);
        var selection=new DriveSelection(home);
        var active=new InstallWatch{Drives=new[]{@"C:\"}};
        active.Save(home);
        refused(()=>AutoInstall.EnableExternal(home,initial),"late watch");
        expect(!File.Exists(file),"late watch blocked");
        Disable(home,active);
        File.WriteAllText(exclusions,@"D:\");
        refused(()=>AutoInstall.EnableExternal(home,initial,selection.Check),"changed drives");
        expect(!File.Exists(file),"late drive edit blocked");
        File.Delete(exclusions);
        AutoInstall.EnableExternal(home,initial,selection.Check);
        expect(AutoInstall.Full(home),"verified activation");
        refused(()=>AutoInstall.EnableExternal(home,initial),"file appeared");
        var first=AutoInstall.Load(home);
        var bytes=File.ReadAllBytes(file);
        var clock=File.GetLastWriteTimeUtc(file);
        var changed=(byte[])bytes.Clone();
        changed[0]^=1;
        File.WriteAllBytes(file,changed);
        File.SetLastWriteTimeUtc(file,clock);
        refused(()=>AutoInstall.EnableExternal(home,first),"unchanged timestamp");
        refused(()=>PrepareSetupOff(home,first)(),"stale off");
        expect(File.ReadAllBytes(file).SequenceEqual(changed)&&AutoInstall.Load(home).Invalid,"malformed retained");
        refused(()=>AutoInstall.EnableExternal(home,AutoInstall.Load(home)),"unrecognized policy");
        File.Move(file,file+".older");
        File.WriteAllBytes(file,bytes);
        refused(()=>AutoInstall.EnableExternal(home,first),"same bytes new identity");
        var valid=AutoInstall.Load(home);
        refused(()=>AutoInstall.EnableExternal(parent,valid),"wrong home");
        using(File.Open(file,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
            expect(AutoInstall.Load(home).Invalid,"locked");
            refused(()=>AutoInstall.EnableExternal(home,valid),"locked activation");
        }
        var source=valid.CheckedSource(home);
        refused(()=>source.Commit(new[]{"fixture"},()=>CheckBeforeEnable(home),stage=>{
            if(stage==1)refused(()=>File.Delete(file),"delete reserved file");
            if(stage==2)File.WriteAllText(book,"external");
        }),"late watch during publication");
        expect(!File.Exists(prior)&&File.ReadAllBytes(file).SequenceEqual(bytes),"restored previous policy");
        File.Delete(book);
        refused(()=>source.Commit(new[]{"fixture"},null,stage=>{
            if(stage==2)File.WriteAllBytes(file,bytes);
        }),"destination collision");
        expect(File.ReadAllBytes(file).SequenceEqual(bytes)&&File.ReadAllBytes(prior).SequenceEqual(bytes)&&
            AutoInstall.Load(home).Invalid,"both policies retained, paused");
        File.Delete(prior);
        expect(AutoInstall.Full(home),"reviewed recovery");
        Console.WriteLine("PASS Setup review rejects late watch and drive changes, locked or replaced files, detects collision and restores safely");

        var shown=new[]{@"C:\",@"D:\"};
        var chosen=new[]{@"C:\"};
        File.WriteAllLines(exclusions,new[]{@"z:\",@"c:\"});
        selection=new DriveSelection(home);
        expect(selection.Included(shown).SequenceEqual(new[]{@"D:\"}),"current selection");
        selection.Save(shown,chosen,false);
        expect(File.ReadAllLines(exclusions).SequenceEqual(new[]{@"z:\",@"c:\"}),"one-time keeps choices");
        selection.Save(shown,chosen,true);
        selection.Check();
        expect(selection.Allows(@"C:\")&&!selection.Allows(@"D:\")&&!selection.Allows(@"Z:\")&&
            File.ReadAllLines(exclusions).SequenceEqual(new[]{@"D:\",@"Z:\"}),"offline exclusions survive");
        refused(()=>selection.Save(shown,new[]{@"Z:\"},true),"unknown drive");
        var earlier=File.ReadAllBytes(exclusions);
        refused(()=>selection.Save(shown,shown,true,delegate{throw new IOException("drive removed");}),"removal during confirmation");
        expect(earlier.SequenceEqual(File.ReadAllBytes(exclusions)),"guard retained choices");
        File.WriteAllText(exclusions,@"C:\");
        refused(()=>selection.Save(shown,shown,true),"stale remembered");
        refused(()=>selection.Save(shown,chosen,false),"stale one-time");
        expect(File.ReadAllText(exclusions)==@"C:\","other drive choice retained");
        File.WriteAllText(exclusions+".pending",@"D:\");
        refused(()=>new DriveSelection(home),"interrupted preferences");
        refused(()=>Load(home),"pending exclusion blocks watch");
        File.Delete(exclusions+".pending");
        File.Delete(exclusions);
        var missing=new DriveSelection(home);
        missing.Save(shown,shown,true);
        expect(missing.Saved&&File.ReadAllBytes(exclusions).Length==0&&missing.Allows(@"C:\"),"empty saved list");
        expect(!Directory.EnumerateFiles(home,"*.tmp").Any(),"no temp files");
        Console.WriteLine("PASS Drive review preserves detached exclusions and one-time choices, rejects stale saves and interrupted settings");
    }
    static void CheckSetupOffFixture(string home){
        var file=Path.Combine(home,Book);
        Action<bool,string> expect=(ok,why)=>{if(!ok)throw new Exception("Setup off: "+why);};
        Action<Action,string> refused=(operation,why)=>{
            try{operation();}catch(IOException){return;}
            throw new Exception("Setup off accepted "+why);
        };
        AutoInstall.External(home);
        var auto=Path.Combine(home,"auto.txt");
        var off=PrepareSetupOff(home,AutoInstall.Load(home));
        var originalBytes=File.ReadAllBytes(auto);
        File.Move(auto,auto+".prior");
        File.WriteAllBytes(auto,originalBytes);
        refused(off,"stale Auto setup opt-out");
        expect(AutoInstall.Full(home),"replaced Auto setup preserved");
        var opt=new InstallWatch{Drives=new[]{@"C:\"}};
        opt.Save(home);
        var stale=Load(home);
        opt.Other=true;opt.Save(home);
        var expectedBook=File.ReadAllBytes(file);
        var disable=PrepareSetupOff(home,AutoInstall.Load(home));
        refused(()=>DisableSetup(disable,home,stale),"stale watch conflict after Auto setup off");
        expect(!File.Exists(auto)&&expectedBook.SequenceEqual(File.ReadAllBytes(file)),"watch conflict does not block opt-out");
        refused(()=>CheckBeforeEnable(home),"reactivating stale watch permissions");
        Disable(home,opt);
        CheckBeforeEnable(home);
        AutoInstall.External(home);
        var lockedOff=PrepareSetupOff(home,AutoInstall.Load(home));
        var locked=new InstallWatch{Drives=new[]{@"C:\"}};
        locked.Save(home);
        using(File.Open(file,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
            refused(()=>DisableSetup(lockedOff,home,locked),"locked watch conflict after Auto setup off");
        expect(!File.Exists(auto)&&Load(home)!=null,"locked watch never keeps Auto setup enabled");
        Disable(home,locked);
        Console.WriteLine("PASS Auto setup opt-out preserves changed settings and survives locked or conflicting Game watch state");
    }
#endif
}
