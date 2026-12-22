using System;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

// Read local Steam game metadata only. Unknown formats are display-only.
class SteamInfo {
    public List<string> LaunchFiles=new List<string>();
    public string Name="", Type="", Id="";
    public bool OfflineEvidence,NeedsNetwork,Protected;
    internal bool DuplicateRecord;
    public HashSet<int> Tags=new HashSet<int>();
    static readonly int[] onlineTags={1,9,20,24,27,36,37,38,39,47,48,49};
    public bool Multiplayer {get{
        if(Tags.Count==0||Tags.Count==1&&Single)return false;
        foreach(var tag in onlineTags)if(Tags.Contains(tag))return true;
        return false;
    }}
    public bool Single {get{return Tags.Contains(2);}}
    public bool Eligible {get{return Single&&!Multiplayer&&!Protected&&!NeedsNetwork&&OfflineEvidence&&String.Equals(Type,"game",StringComparison.OrdinalIgnoreCase);}}
    public string Mode {get{
        if(Protected)return "Anti-cheat listed";
        if(NeedsNetwork)return "Internet required";
        if(Multiplayer)return Single?"Mixed modes":"Multiplayer";
        if(Single)return OfflineEvidence?"Offline likely":"Single-player";
        return "Unknown";
    }}
    void Field(string key,string value){
        if(key.StartsWith("appinfo/config/launch/")&&key.EndsWith("/executable")&&value.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))LaunchFiles.Add(value);
        switch(key){
            case "appinfo/appid": Id=value;break;
            case "appinfo/common/name": Name=value;break;
            case "appinfo/common/type": Type=value;break;
        }
        const string prefix="appinfo/common/category/category_";
        if(key.StartsWith(prefix)&&value=="1"){
            int n;if(int.TryParse(key.Substring(prefix.Length),out n)){Tags.Add(n);if(n==8)Protected=true;}
        }
        if(key.EndsWith("/requires_internet_for_singleplayer")){
            if(value=="0")OfflineEvidence=true;
            else NeedsNetwork=true;
        }
        if((key.Contains("anticheat")||key.Contains("anti_cheat")||key.EndsWith("/vacenabled"))&&value!="0"&&value!="")Protected=true;
    }
    static string CString(BinaryReader r){
        var b=new List<byte>();byte x;
        while((x=r.ReadByte())!=0){if(b.Count>=65536)throw new InvalidDataException();b.Add(x);}
        return Encoding.UTF8.GetString(b.ToArray());
    }
    // A key table belongs to one open shard. Validate every separator before
    // reading any record, but only materialize keys used by requested games.
    sealed class RecordKeys {
        readonly string[] names;
        readonly byte[] raw;
        readonly int[] offsets;
        internal RecordKeys(string[] text){names=text;}
        internal RecordKeys(byte[] table,int count){
            raw=table;
            offsets=new int[count+1];
            for(int i=0;i<count;i++){
                int start=offsets[i];
                int end=Array.IndexOf(table,(byte)0,start);
                if(end<0||end-start>65536)throw new InvalidDataException();
                offsets[i+1]=end+1;
            }
            if(offsets[count]!=table.Length)throw new InvalidDataException();
            names=new string[count];
        }
        internal string Get(int index){
            if(index<0||index>=names.Length)throw new InvalidDataException();
            string name=names[index];
            if(raw!=null){
                if(name!=null)return name;
                name=Encoding.UTF8.GetString(raw,offsets[index],offsets[index+1]-offsets[index]-1);
            }
            if(name.Length>1024)throw new InvalidDataException();
            name=name.ToLowerInvariant();
            if(raw!=null)names[index]=name;
            return name;
        }
#if FRAMEDECK_TEST
        internal bool Previous;
#endif
    }
    static string ReadValue(BinaryReader r,byte[] record){
        int start=(int)r.BaseStream.Position;
        int end=Array.IndexOf(record,(byte)0,start,Math.Min(65537,record.Length-start));
        if(end<0)throw new InvalidDataException();
        r.BaseStream.Position=end+1;
        return Encoding.UTF8.GetString(record,start,end-start);
    }
    void ReadObject(BinaryReader r,RecordKeys keys,string prefix,int depth,byte[] record){
        if(depth>32)throw new InvalidDataException();
        for(;;){
            byte type=r.ReadByte();if(type==8)return;
            string key=prefix+keys.Get(r.ReadInt32());
            switch(type){
                case 0:ReadObject(r,keys,key+"/",depth+1,record);break;
                case 1:
#if FRAMEDECK_TEST
                    if(keys.Previous){Field(key,CString(r));break;}
#endif
                    Field(key,ReadValue(r,record));break;
                case 2:Field(key,r.ReadInt32().ToString());break;
                case 7:r.ReadUInt64();break;
                default:throw new InvalidDataException();
            }
        }
    }
    static void Record(BinaryReader reader,RecordKeys keys,long start,int len,uint id,Dictionary<string,SteamInfo> result){
        if(len<8||len>8388608||start<0||start+len>reader.BaseStream.Length)return;
        reader.BaseStream.Position=start;
        byte[] record=reader.ReadBytes(len);
        if(record.Length!=len)return;
        using(var sub=new BinaryReader(new MemoryStream(record,false))){
            var info=new SteamInfo();
            info.ReadObject(sub,keys,"",0,record);
            if(info.Id==id.ToString()&&sub.BaseStream.Position==len)Include(result,info.Id,info);
        }
    }
    static RecordKeys Keys(BinaryReader r,int count){
        if(count<1||count>250000)throw new InvalidDataException();
        var keys=new string[count];
        for(int i=0;i<count;i++)keys[i]=CString(r);
        return new RecordKeys(keys);
    }
    // Shards repeat the key table. Read the fixed-width directory once,
    // then decode keys only for shards containing requested applications.
    // Don't cache mutable metadata between inventory and launch checks.
    // Build once per load, then read concurrently in both cache formats.
    // Only canonical decimal names may match a binary ID. Preserve custom
    // comparer semantics by retaining the original string lookup for them.
    internal sealed class RequestedIds {
        readonly HashSet<uint> numbers;
        readonly HashSet<string> text;
#if FRAMEDECK_TEST
        internal bool Previous;
#endif
        internal RequestedIds(HashSet<string> source){
            var comparer=source.Comparer;
            if(comparer!=EqualityComparer<string>.Default&&comparer!=StringComparer.Ordinal&&
                comparer!=StringComparer.OrdinalIgnoreCase){
                text=source;
                return;
            }
            numbers=new HashSet<uint>();
            foreach(string value in source){
                uint id;
                if(uint.TryParse(value,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out id)&&
                    id.ToString()==value)numbers.Add(id);
            }
        }
        internal bool Contains(uint id){
            return numbers!=null?numbers.Contains(id):text.Contains(id.ToString());
        }
    }
#if FRAMEDECK_TEST
    internal static Dictionary<string,SteamInfo> ReadShardFixture(byte[] data,HashSet<string> ids,bool previous){
        var result=new Dictionary<string,SteamInfo>();
        using(var reader=new BinaryReader(new MemoryStream(data,false))){
            reader.BaseStream.Position=8;
            Indexed(reader,new RequestedIds(ids){Previous=previous},result);
        }
        return result;
    }
#endif
    static void Indexed(BinaryReader r,RequestedIds ids,Dictionary<string,SteamInfo> result){
        r.ReadUInt32();r.ReadUInt32();
        int count=r.ReadInt32(),bytes=r.ReadInt32(),n=r.ReadInt32(),table=r.ReadInt32();
        if(count<1||count>50000||bytes!=count*80||n<1||n>250000||table<n)return;
        long data=44L+bytes+table;
        if(data>r.BaseStream.Length)return;
        r.BaseStream.Position=44;
        var index=r.ReadBytes(bytes);
        if(index.Length!=bytes)return;
        RecordKeys keys=null;
        for(int p=0;p<bytes;p+=80){
            uint id=BitConverter.ToUInt32(index,p);
            if(!ids.Contains(id))continue;
            if(keys==null){
                // Keep the streaming path for unusually large valid tables.
                if(table>8388608){
                    keys=Keys(r,n);
                    if(r.BaseStream.Position!=data)return;
                }else{
                    var raw=r.ReadBytes(table);
                    if(raw.Length!=table)return;
#if FRAMEDECK_TEST
                    if(ids.Previous){
                        int at=0;
                        var all=new string[n];
                        for(int k=0;k<n;k++){
                            int end=Array.IndexOf(raw,(byte)0,at);
                            if(end<0||end-at>65536)return;
                            all[k]=Encoding.UTF8.GetString(raw,at,end-at);
                            at=end+1;
                        }
                        if(at!=table)return;
                        keys=new RecordKeys(all){Previous=true};
                    }else
#endif
                    keys=new RecordKeys(raw,n);
                }
            }
            int size=BitConverter.ToInt32(index,p+8);
            if(size<28||size>8388628)continue;
            try{Record(r,keys,data+BitConverter.ToUInt32(index,p+4)+20,size-20,id,result);}
            catch(Exception ex){if(Game.DiskFault(ex))throw;}
        }
    }
    static void ReadFile(string file,RequestedIds ids,Dictionary<string,SteamInfo> result){
        try{
            using(var fs=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            using(var r=new BinaryReader(fs)){
                uint magic=r.ReadUInt32();
                if(r.ReadUInt32()!=1)return;
                if(magic==0x0756442A){
                    Indexed(r,ids,result);
                }else if(magic==0x07564429){
                    long table=r.ReadInt64();fs.Position=table;
                    var keys=Keys(r,r.ReadInt32());
                    for(long at=16;at+8<table;){
                        fs.Position=at;uint id=r.ReadUInt32();int size=r.ReadInt32();
                        if(id==0||size<=60||at+8+size>table)break;
                        if(ids.Contains(id))try{Record(r,keys,at+68,size-60,id,result);}catch(Exception ex){if(Game.DiskFault(ex))throw;}
                        at+=size+8;
                    }
                }
            }
        }catch(Exception ex){if(Game.DiskFault(ex))throw;} // Missing, locked or unsupported cache stays unknown.
    }
    // A second valid record makes a launch identity uncertain. The result
    // cannot depend on directory ordering or which reader completed first.
    static void Include(Dictionary<string,SteamInfo> result,string id,SteamInfo info){
        result[id]=result.ContainsKey(id)?null:info;
    }
    public static Dictionary<string,SteamInfo> Load(string steam,HashSet<string> ids,bool foreground=false,ISet<string> duplicates=null,Action checkpoint=null){
        var result=new Dictionary<string,SteamInfo>();
        if(ids.Count==0)return result;
        var requested=new RequestedIds(ids);
        if(checkpoint!=null)checkpoint();
        var cache=Path.Combine(steam,"appcache");
        var folder=Path.Combine(cache,"appinfo");
        var files=Directory.Exists(folder)?Directory.GetFiles(folder,"appinfo_??.vdf"):new[]{Path.Combine(cache,"appinfo.vdf")};
        if(foreground&&files.Length>=32&&Environment.ProcessorCount>=4&&
            String.Equals(Path.GetPathRoot(steam),Path.GetPathRoot(Environment.SystemDirectory),StringComparison.OrdinalIgnoreCase)){
            // Local foreground inventory only. Never reuse this result for
            // final launch verification, live polling or another scan.
            try{
                var options=new System.Threading.Tasks.ParallelOptions{MaxDegreeOfParallelism=3};
                System.Threading.Tasks.Parallel.ForEach(files,options,file=>{
                    if(checkpoint!=null)checkpoint();
                    var local=new Dictionary<string,SteamInfo>();
                    ReadFile(file,requested,local);
                    if(local.Count!=0)lock(result)foreach(var item in local)Include(result,item.Key,item.Value);
                });
            }catch(AggregateException ex){
                var errors=ex.Flatten().InnerExceptions;
                throw errors.FirstOrDefault(Game.DiskFault)??errors[0];
            }
        }else foreach(var file in files){
            if(checkpoint!=null)checkpoint();
            ReadFile(file,requested,result);
        }
        foreach(var id in result.Where(row=>row.Value==null).Select(row=>row.Key).ToArray()){
            result.Remove(id);
            if(duplicates!=null)duplicates.Add(id);
        }
        return result;
    }
}
static class Catalog {
    static readonly Regex pair=new Regex("^\\s*\"([^\"]+)\"\\s+\"((?:[^\"\\\\]|\\\\.)*)\"\\s*$");
    static string Unescape(string v){return v.Replace(@"\\",@"\").Replace("\\\"","\"");}
    public static List<string> Volumes(){
        var result=new List<string>();
        foreach(var d in DriveInfo.GetDrives()){
            try{if(d.DriveType==DriveType.Fixed||d.DriveType==DriveType.Removable)result.Add(d.Name);}catch(IOException){}
        }
        return result;
    }
    internal static string FolderPrefix(string full){return full.TrimEnd('\\')+"\\";}
    public static bool Under(string dir,string root){
        string prefix=FolderPrefix(Path.GetFullPath(root));
        return Path.GetFullPath(dir).StartsWith(prefix,StringComparison.OrdinalIgnoreCase);
    }
    static void Discover(string root,HashSet<string> active,List<string> warnings,ScanRun progress){
        try{
            bool accessible=Directory.Exists(root);if(progress!=null)progress.ObservedRoot(accessible);
            if(!accessible){warnings.Add(root+" unavailable");return;}
            Game.CheckPath(root);
            foreach(var tail in new[]{@"Steam\steamapps\common",@"SteamLibrary\steamapps\common",@"Program Files (x86)\Steam\steamapps\common",@"Program Files\Steam\steamapps\common",@"Games\Steam\steamapps\common",@"Games\SteamLibrary\steamapps\common",@"Program Files\Epic Games","Epic Games","GOG Games",@"Program Files (x86)\GOG Galaxy\Games","Games","XboxGames","Ubisoft Game Launcher\\games"}){
                string folder=Path.Combine(root,tail);if(Directory.Exists(folder))active.Add(folder);
            }
            // Pick up renamed libraries at the top of each selected drive.
            foreach(var d in new DirectoryInfo(root).EnumerateDirectories()){
                if((d.Attributes&(FileAttributes.ReparsePoint|FileAttributes.System))!=0)continue;
                var folder=Path.Combine(d.FullName,"steamapps","common");
                if(Directory.Exists(folder))active.Add(folder);
            }
        }catch(Exception ex){if(Game.DiskFault(ex))throw;warnings.Add(root+" partially accessible");}
    }
    // Background scans and mixed-drive reads retain the three-worker limit.
    // The extra readers serve only large local startup batches.
    internal static int FolderReaders(int local,int processors,bool foreground){
        if(local<6||processors<4)return 1;
        if(!foreground||local<48||processors<8)return 3;
        return processors>=12?5:4;
    }
    // A Steam index can include IDs from excluded or disconnected libraries.
    // Only metadata-only rows qualify. Never infer a drive's speed from a name.
    internal static bool IndexOnly(Game g){
        return g.Deferred&&g.Root==null&&g.Install==null&&g.QueuedForScaling==null&&
            g.Exe==null&&g.Dir==null&&!String.IsNullOrEmpty(g.AppId)&&!String.IsNullOrEmpty(g.Library);
    }
    // For timings and ordering only. Classify only absolute drive paths.
    // The live reader partition and launch checks still validate full paths.
    static readonly string systemVolume=Path.GetPathRoot(Environment.SystemDirectory);
    internal static bool? SystemWalk(Game g){
        var path=g.Root;
        if(String.IsNullOrEmpty(path)||path.Length<3||path[1]!=':'||path[2]!='\\'||
            !(path[0]>='A'&&path[0]<='Z'||path[0]>='a'&&path[0]<='z'))return null;
        return path.StartsWith(systemVolume,StringComparison.OrdinalIgnoreCase);
    }

    // Only the worker queue changes. Never skip inspection, reorder the
    // catalog or offer an action on the strength of an old display name.
    internal static Game MatchWalk(List<Game> all,string name){
        if(String.IsNullOrEmpty(name))return null;
        var matches=all.Where(g=>String.Equals(g.Name,name,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        if(matches.Length!=1)return null;
        var game=matches[0];
        if(game.Deferred||game.Incomplete||game.Ambiguous||game.BrowseOnly||game.Desktop||game.Launcher!=null||
            game.Install==null||game.Info.DuplicateRecord||!SetupResult.Include(game)||game.Name!=name||
            game.Install.Name!=name||game.AppId==null||game.AppId!=game.Install.Id||String.IsNullOrEmpty(game.Root)||
            !String.Equals(game.Root,game.Install.Root,StringComparison.OrdinalIgnoreCase))return null;
        return game;
    }
    // Use only a bounded part of the initial reader group. A stale hint
    // cannot consume all readers or push a higher-ranked walk out of it.
    internal static int PrioritizeWalks(List<Game> local,List<Game> all,string[] names,int readers){
        if(names==null||names.Length==0||names.Length>IndexPreview.WalkLimit||local.Count<12||readers<2)return 0;
        var group=new List<Game>();
        int moved=0;
        foreach(string name in names){
            var game=MatchWalk(all,name);
            if(game==null||group.Contains(game))continue;
            int at=local.IndexOf(game);
            if(at<0)continue;
            if(at>=readers)moved++;
            group.Add(game);
            if(group.Count>=readers-1)break;
        }
        if(moved==0)return 0;
        foreach(var game in group)local.Remove(game);
        local.InsertRange(0,group);
        return moved;
    }
    // One partition for both folder scheduling and setup eligibility. Nothing
    // from this batch survives the scan or grants permission to launch.
    internal sealed class InspectionBatch {
        internal readonly List<Game> All;
        internal readonly List<Game> Local=new List<Game>(),Secondary=new List<Game>();
        internal readonly int Cached;
        internal InspectionBatch(List<Game> games){
            All=games;
            string system=Path.GetPathRoot(Environment.SystemDirectory);
            foreach(var g in games){
                if(!g.Deferred&&g.Root!=null&&Under(g.Root,system))Local.Add(g);
                else{Secondary.Add(g);if(IndexOnly(g))Cached++;}
            }
        }
        internal bool ShareSetup(ScanRun progress,int processors){
            return processors>=8&&Local.Count>=12&&Secondary.Count==Cached&&progress!=null&&
                progress.CanOverlapLaunchers&&new HashSet<Game>(All).Count==All.Count;
        }
    }
    internal static void InspectGames(List<Game> games,Action<Game> inspect,bool startup=false,ScanRun report=null,ScanRun launcherGroup=null){
        bool pair=launcherGroup!=null&&games.Count>=2&&games.Count<6&&Environment.ProcessorCount>=4;
        if(!pair&&(games.Count<6||Environment.ProcessorCount<4)){
            foreach(var game in games)inspect(game);
            return;
        }
        InspectBatch(new InspectionBatch(games),inspect,startup,report,launcherGroup,pair);
    }
    static void InspectBatch(InspectionBatch batch,Action<Game> inspect,bool startup,ScanRun report,ScanRun launcherGroup,bool pair){
        var games=batch.All;
        var pending=batch.Local;
        var secondary=batch.Secondary;
        int cached=batch.Cached,other=secondary.Count-cached;
        bool foreground=startup&&other==0;
        int readers=FolderReaders(pending.Count,Environment.ProcessorCount,foreground);
        int prioritized=0;
        if(report!=null&&launcherGroup==null){
            // Keep one reader exclusively in serial order until the other
            // drives finish. Move at most one local check in a mixed batch.
            var walks=startup?report.TakeWalks(other!=0):report.TakeRefresh(games,other!=0);
            prioritized=PrioritizeWalks(pending,games,walks,other==0?readers:readers-1);
        }
        var local=new System.Collections.Concurrent.ConcurrentQueue<Game>(pending);
        int stopped=0;
        Action<Game> read=g=>{
            try{inspect(g);}
            catch{System.Threading.Interlocked.Exchange(ref stopped,1);throw;}
        };
        Action<bool> consume=extra=>{
            Game next;
            while(System.Threading.Thread.VolatileRead(ref stopped)==0&&
                (!extra||launcherGroup==null||launcherGroup.CanOverlapLaunchers)&&local.TryDequeue(out next))read(next);
        };
        Action drain=()=>consume(false);
        Action serial=()=>{
            foreach(var g in secondary){
                if(System.Threading.Thread.VolatileRead(ref stopped)!=0)return;
                read(g);
            }
            drain();
        };
        int workers=pair?2:local.Count==0?1:Math.Min(Math.Max(readers,3),local.Count+(secondary.Count==0?0:1));
        if(report!=null)report.InventoryWorkers(local.Count,other,cached,workers,prioritized);
        try{
            if(local.Count==0)serial();
            else{
                // One worker still handles every serial row before helping
                // drain local work, even when the foreground plan expands.
                // The primary drains every remaining folder. Retire extra launcher
                // readers between items when the user takes a Quick Play offer.
                Action extra=()=>consume(true);
                var jobs=Enumerable.Repeat(extra,workers).ToArray();
                jobs[0]=secondary.Count==0?drain:serial;
                System.Threading.Tasks.Parallel.Invoke(jobs);
            }
        }catch(AggregateException ex){
            var errors=ex.Flatten().InnerExceptions;
            throw errors.FirstOrDefault(Game.DiskFault)??errors[0];
        }
    }
    // A folder reader can help the one setup reader when a backlog develops.
    // Callers opt in only with a per-game read. No extra threads or writes.
    internal static void Pipeline(List<Game> list,Action<Game> inspect,Action<Game> snapshot,
                                  ScanRun progress=null,bool independent=false){
        if(list.Count<6||Environment.ProcessorCount<4){
            foreach(var g in list){inspect(g);snapshot(g);}
            return;
        }
        var batch=new InspectionBatch(list);
        bool share=independent&&batch.ShareSetup(progress,Environment.ProcessorCount);
        int assisting=0;
        using(var queue=new System.Collections.Concurrent.BlockingCollection<Game>(32)){
            Exception failed=null;
            var consumer=System.Threading.Tasks.Task.Factory.StartNew(delegate{
                foreach(var g in queue.GetConsumingEnumerable()){
                    if(failed!=null)continue;
                    try{snapshot(g);}catch(Exception ex){System.Threading.Volatile.Write(ref failed,ex);}
                }
            },System.Threading.CancellationToken.None,System.Threading.Tasks.TaskCreationOptions.LongRunning,
                System.Threading.Tasks.TaskScheduler.Default);
            try{
                InspectBatch(batch,g=>{
                    var error=System.Threading.Volatile.Read(ref failed);
                    if(error!=null)throw error;
                    inspect(g);
                    long at=System.Diagnostics.Stopwatch.GetTimestamp();
                    try{queue.Add(g);}finally{if(progress!=null)progress.Handoff.Record(at);}
                    // Keep the last check for the regular consumer. Release the
                    // slot on every exit and stop sharing after a Quick Play claim.
                    // A single wave of up to five folder completions should not divert a reader.
                    if(share&&queue.Count>=8&&System.Threading.Interlocked.CompareExchange(ref assisting,1,0)==0){
                        try{
                            Game ready;
                            while(queue.Count>1&&System.Threading.Volatile.Read(ref failed)==null&&
                                  progress.CanOverlapLaunchers&&queue.TryTake(out ready)){
                                snapshot(ready);
                                progress.AssistedSnapshot();
                            }
                        }finally{System.Threading.Interlocked.Exchange(ref assisting,0);}
                    }
                },progress!=null,progress,null,false);
            }finally{
                queue.CompleteAdding();consumer.GetAwaiter().GetResult();
                if(failed!=null&&Game.DiskFault(failed))throw failed;
            }
            if(failed!=null)throw failed;
        }
    }
    public static List<Game> Read(string steamCommon,string chosen){
        return Scan(steamCommon,new List<string>{Path.GetPathRoot(steamCommon)},chosen==null?new List<string>():new List<string>{chosen},new List<string>(),false);
    }
    public static List<Game> Scan(string steamCommon,List<string> drives,List<string> extra,List<string> warnings,bool discover=true,ScanRun progress=null,Action<Game> prepared=null,Action ready=null,Action beforeOffers=null,
            Action<Game> independentSetup=null){
        if(independentSetup!=null&&prepared==null)throw new ArgumentNullException("prepared");
        var steam=Path.GetFullPath(Path.Combine(steamCommon,@"..\.."));
        bool allowCache=drives.Any(d=>Under(steam,d));
        string vdf=Path.Combine(steam,"steamapps","libraryfolders.vdf");
        var byId=new Dictionary<string,Game>();
        var byRoot=new Dictionary<string,Game>(StringComparer.OrdinalIgnoreCase);
        var active=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string library=null;
        if(allowCache){
            active.Add(steamCommon);
            try{
                if(File.Exists(vdf))foreach(string line in File.ReadLines(vdf)){
                    var m=pair.Match(line);if(!m.Success)continue;
                    string key=m.Groups[1].Value,value=Unescape(m.Groups[2].Value);
                    if(key=="path"){
                        library=Regex.IsMatch(value,@"^[a-zA-Z]:\\")?Path.GetFullPath(Path.Combine(value,"steamapps","common")):null;
                        if(library!=null&&drives.Any(d=>Under(library,d)))active.Add(library);
                    }else if(library!=null&&Regex.IsMatch(key,@"^\d+$")&&key!="228980")
                        byId[key]=new Game{AppId=key,Library=library,Name="Steam #"+key,Deferred=true,SteamBase=steam};
                }
            }catch(Exception ex){if(Game.DiskFault(ex))throw;warnings.Add("Steam index incomplete");}
        }
        if(discover)foreach(string drive in drives)Discover(drive,active,warnings,progress);
        foreach(string selected in extra){
            try{
                string chosen=Path.GetFullPath(selected);
                if(!drives.Any(d=>Under(chosen,d))||Directory.GetParent(chosen)==null)continue;
                Game.CheckPath(chosen);
                if(Path.GetFileName(chosen).Equals("steamapps",StringComparison.OrdinalIgnoreCase))chosen=Path.Combine(chosen,"common");
                else if(Directory.Exists(Path.Combine(chosen,"steamapps","common")))chosen=Path.Combine(chosen,"steamapps","common");
                active.Add(chosen);
            }catch(Exception ex){if(Game.DiskFault(ex))throw;warnings.Add("Custom library unavailable");}
        }
        foreach(var common in active){
            try{

            // Directory.Exists hides access denial and device errors.
            try{File.GetAttributes(common);}
            catch(DirectoryNotFoundException){continue;}
            catch(FileNotFoundException){continue;}
            Game.CheckPath(common);
            var parent=Directory.GetParent(common);
            if(parent!=null&&parent.Name.Equals("steamapps",StringComparison.OrdinalIgnoreCase)){
                long started=System.Diagnostics.Stopwatch.GetTimestamp();
                var manifests=Directory.GetFiles(parent.FullName,"appmanifest_*.acf");
                var inspected=SteamInstall.InspectBatch(parent.FullName,manifests,true,prepared!=null);
                if(progress!=null)progress.Manifests.Record(started);
                for(int manifestIndex=0;manifestIndex<manifests.Length;manifestIndex++){
                    string manifest=manifests[manifestIndex];
                    try{
                        // A verified complete install supplies all display fields in
                        // one pass. Keep incomplete installs visible without giving
                        // their permissive presentation parser authority to act.
                        SteamInstall complete=inspected[manifestIndex];
                        if(complete!=null){
                            var installed=new Game{Name=complete.Name,AppId=complete.Id,Root=complete.Root,Library=common,
                                SteamBase=allowCache?steam:null,Install=complete};
                            Game prior;
                            if(byId.TryGetValue(complete.Id,out prior)&&!prior.Deferred)prior.Ambiguous=installed.Ambiguous=true;
                            if(byRoot.TryGetValue(complete.Root,out prior))prior.Ambiguous=installed.Ambiguous=true;
                            byId[complete.Id]=installed;byRoot[complete.Root]=installed;
                            continue;
                        }
                        if(!SteamInstall.Regular(manifest))continue;
                        Game.CheckPath(parent.FullName);
                        var fields=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
                        foreach(var line in File.ReadLines(manifest)){
                            var m=pair.Match(line);if(!m.Success)continue;
                            string key=m.Groups[1].Value;
                            if(!fields.ContainsKey(key))fields[key]=Unescape(m.Groups[2].Value);
                        }
                        string id=fields["appid"],dir=fields["installdir"];
                        if(id=="228980"||!Regex.IsMatch(id,@"^\d+$")||Path.GetFileName(manifest)!="appmanifest_"+id+".acf"||
                           dir==""||dir=="."||dir==".."||dir.IndexOfAny(Path.GetInvalidFileNameChars())>=0||dir.Trim()!=dir)continue;
                        string root=Path.Combine(common,dir);
                        var g=new Game{Name=fields["name"],AppId=id,Root=root,Library=common};
                        Game previous;
                        if(byId.TryGetValue(id,out previous)&&!previous.Deferred){previous.Ambiguous=g.Ambiguous=true;}
                        if(byRoot.TryGetValue(root,out previous)){previous.Ambiguous=g.Ambiguous=true;}
                        byId[id]=g;byRoot[root]=g;
                        g.SteamBase=allowCache?steam:null;
                        if(fields.ContainsKey("StateFlags")&&fields["StateFlags"]=="6")
                            g.QueuedForScaling=SteamInstall.Read(manifest,true);
                    }catch(Exception ex){
                        if(Game.DiskFault(ex))throw;
                        if(ex is UnauthorizedAccessException||ex is IOException)
                            warnings.Add("Steam manifest unavailable. Close any installer and rescan.");
                    }
                }
            }
            foreach(Game candidate in Game.Find(common)){
                Game g;
                if(byRoot.TryGetValue(candidate.Root,out g)){g.Exe=candidate.Exe;g.Dir=candidate.Dir;g.Plugin=candidate.Plugin;}
                else byRoot[candidate.Root]=candidate;
            }
            if(parent!=null&&!parent.Name.Equals("steamapps",StringComparison.OrdinalIgnoreCase)){
                foreach(string root in Directory.GetDirectories(common)){
                    if(byRoot.ContainsKey(root)||Directory.Exists(Path.Combine(root,"steamapps")))continue;
                    try{
                        Game.CheckPath(root);
                        if(Directory.GetFiles(root,"*.exe").Length==0&&!Directory.Exists(Path.Combine(root,"Engine"))&&!Directory.Exists(Path.Combine(root,"Content"))&&!Directory.Exists(Path.Combine(root,"bin")))continue;
                        byRoot[root]=new Game{Name=Path.GetFileName(root),Root=root,Library=common};
                    }catch(Exception ex){if(Game.DiskFault(ex))throw;}
                }
            }
            }catch(Exception ex){if(Game.DiskFault(ex))throw;warnings.Add(common+" unavailable");}
        }
        if(progress!=null)progress.Preview(byRoot.Values,false);
        var infos=new Dictionary<string,SteamInfo>();
        var duplicates=new HashSet<string>();
        if(allowCache){
            long at=System.Diagnostics.Stopwatch.GetTimestamp();
            try{infos=SteamInfo.Load(steam,new HashSet<string>(byId.Keys),prepared!=null,duplicates);}
            catch(Exception ex){if(Game.DiskFault(ex))throw;warnings.Add("Steam metadata unavailable");}
            finally{if(progress!=null)progress.Metadata.Record(at);}
        }
        var list=byRoot.Values.Concat(byId.Values).Distinct().ToList();
        Lossless ls=null;
        try{if(File.Exists(Lossless.FileName))ls=Lossless.Survey(Lossless.FileName);}catch(Exception ex){if(Game.DiskFault(ex))throw;warnings.Add("Could not read LSFG profiles.");}
        foreach(Game g in list){
            SteamInfo i;
            if(g.AppId!=null&&duplicates.Contains(g.AppId)){
                g.Ambiguous=true;
                g.Info.DuplicateRecord=true;
            }else if(g.AppId!=null&&infos.TryGetValue(g.AppId,out i)){
                g.Info=i;
                if(g.Deferred&&i.Name.Length>0)g.Name=i.Name;
            }
        }
        if(beforeOffers!=null)beforeOffers();
        if(progress!=null&&warnings.Count==0)progress.Offer(list);
        if(progress!=null)progress.Stage("Inspecting game folders",list);
        if(ready!=null){
            long at=System.Diagnostics.Stopwatch.GetTimestamp();
            try{ready();}finally{if(progress!=null)progress.AdapterWait.Record(at);}
        }
        Action<Game> inspect=g=>{
            long at=System.Diagnostics.Stopwatch.GetTimestamp();
            try{g.Inspect(true);}finally{if(progress!=null)progress.Folders.Record(at,g);}
            if(progress!=null)progress.Advance();
        };
        Action<Game,Lossless> match=(g,view)=>{
            long at=System.Diagnostics.Stopwatch.GetTimestamp();
            try{g.ReadProfile(view);}finally{if(progress!=null)progress.Profiles.Record(at);}
        };
        Action<Game> snapshot=g=>{
            long at=System.Diagnostics.Stopwatch.GetTimestamp();
            try{(independentSetup??prepared)(g);}finally{if(progress!=null)progress.Snapshots.Record(at);}
        };
        if(prepared==null){
            InspectGames(list,inspect,false,progress);
            if(progress!=null)progress.Stage("Matching scaling profiles");
            foreach(Game g in list)match(g,ls);
        }else if(list.Count>=12&&Environment.ProcessorCount>=4&&ls!=null&&ls.SmallSurvey){
            // Reuse the bounded inspection workers. Secondary drives retain
            // their one reader. Keep the prepared set single-writer.
            var create=ls.SurveyFactory();
            using(var views=new System.Threading.ThreadLocal<Lossless>(()=>{
                long at=System.Diagnostics.Stopwatch.GetTimestamp();
                try{return create();}finally{if(progress!=null)progress.Readers.Record(at);}
            }))
                Pipeline(list,g=>{inspect(g);match(g,views.Value);},snapshot,progress,independentSetup!=null);
        }else Pipeline(list,inspect,g=>{match(g,ls);snapshot(g);},progress,independentSetup!=null&&ls==null);
        // Publish exactly once, in catalog order, only after successful reads.
        if(independentSetup!=null)foreach(var game in list)prepared(game);
        if(ls!=null&&allowCache&&drives.Contains(Path.GetPathRoot(steam),StringComparer.OrdinalIgnoreCase))ls.AddListings(list);
        return list.OrderBy(g=>g.Rank).ThenBy(g=>g.Name).ToList();
    }
}
