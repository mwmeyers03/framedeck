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
    void ReadObject(BinaryReader r,string[] keys,string prefix,int depth){
        if(depth>32)throw new InvalidDataException();
        for(;;){
            byte type=r.ReadByte();if(type==8)return;
            string name=keys[r.ReadInt32()];
            if(name.Length>1024)throw new InvalidDataException();
            string key=prefix+name.ToLowerInvariant();
            switch(type){
                case 0:ReadObject(r,keys,key+"/",depth+1);break;
                case 1:Field(key,CString(r));break;
                case 2:Field(key,r.ReadInt32().ToString());break;
                case 7:r.ReadUInt64();break;
                default:throw new InvalidDataException();
            }
        }
    }
    static void Record(BinaryReader reader,string[] keys,long start,int len,uint id,Dictionary<string,SteamInfo> result){
        if(len<8||len>8388608||start<0||start+len>reader.BaseStream.Length)return;
        reader.BaseStream.Position=start;
        using(var sub=new BinaryReader(new MemoryStream(reader.ReadBytes(len)))){
            var info=new SteamInfo();
            info.ReadObject(sub,keys,"",0);
            if(info.Id==id.ToString()&&sub.BaseStream.Position==len)result[info.Id]=info;
        }
    }
    static string[] Keys(BinaryReader r,int count){
        if(count<1||count>250000)throw new InvalidDataException();
        var keys=new string[count];
        for(int i=0;i<count;i++)keys[i]=CString(r);
        return keys;
    }
    public static Dictionary<string,SteamInfo> Load(string steam,HashSet<string> ids){
        var result=new Dictionary<string,SteamInfo>();
        var cache=Path.Combine(steam,"appcache");
        var folder=Path.Combine(cache,"appinfo");
        var files=Directory.Exists(folder)?Directory.GetFiles(folder,"appinfo_??.vdf"):new[]{Path.Combine(cache,"appinfo.vdf")};
        foreach(var file in files){
            try{
                using(var fs=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                using(var r=new BinaryReader(fs)){
                    uint magic=r.ReadUInt32();
                    if(r.ReadUInt32()!=1)continue;
                    if(magic==0x0756442A){
                        r.ReadUInt32();r.ReadUInt32();
                        int count=r.ReadInt32(),indexBytes=r.ReadInt32(),n=r.ReadInt32(),tableBytes=r.ReadInt32();
                        if(count<1||count>50000||indexBytes!=count*80||tableBytes<1)continue;
                        fs.Position=44+indexBytes;
                        var keys=Keys(r,n);long data=fs.Position;
                        if(data!=44L+indexBytes+tableBytes)continue;
                        for(int i=0;i<count;i++){
                            fs.Position=44+i*80;
                            uint id=r.ReadUInt32(),offset=r.ReadUInt32();int len=r.ReadInt32();
                            if(ids.Contains(id.ToString()))try{Record(r,keys,data+offset+20,len-20,id,result);}catch(Exception ex){if(Game.DiskFault(ex))throw;}
                        }
                    }else if(magic==0x07564429){
                        long table=r.ReadInt64();fs.Position=table;
                        var keys=Keys(r,r.ReadInt32());
                        for(long at=16;at+8<table;){
                            fs.Position=at;uint id=r.ReadUInt32();int size=r.ReadInt32();
                            if(id==0||size<=60||at+8+size>table)break;
                            if(ids.Contains(id.ToString()))try{Record(r,keys,at+68,size-60,id,result);}catch(Exception ex){if(Game.DiskFault(ex))throw;}
                            at+=size+8;
                        }
                    }
                }
            }catch(Exception ex){if(Game.DiskFault(ex))throw;} // Missing, locked or unsupported cache stays unknown.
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
    public static bool Under(string dir,string root){
        string prefix=Path.GetFullPath(root).TrimEnd('\\')+"\\";
        return Path.GetFullPath(dir).StartsWith(prefix,StringComparison.OrdinalIgnoreCase);
    }
    static void Discover(string root,HashSet<string> active,List<string> warnings){
        try{
            if(!Directory.Exists(root)){warnings.Add(root+" unavailable");return;}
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
    public static List<Game> Read(string steamCommon,string chosen){
        return Scan(steamCommon,new List<string>{Path.GetPathRoot(steamCommon)},chosen==null?new List<string>():new List<string>{chosen},new List<string>(),false);
    }
    public static List<Game> Scan(string steamCommon,List<string> drives,List<string> extra,List<string> warnings,bool discover=true){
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
        if(discover)foreach(string drive in drives)Discover(drive,active,warnings);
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

            if(!Directory.Exists(common))continue;
            Game.CheckPath(common);
            var parent=Directory.GetParent(common);
            if(parent!=null&&parent.Name.Equals("steamapps",StringComparison.OrdinalIgnoreCase)){
                var manifests=Directory.GetFiles(parent.FullName,"appmanifest_*.acf");
                var inspected=SteamInstall.InspectBatch(parent.FullName,manifests,true);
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
                    }catch(Exception ex){if(Game.DiskFault(ex))throw;}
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
        var infos=new Dictionary<string,SteamInfo>();
        if(allowCache)try{infos=SteamInfo.Load(steam,new HashSet<string>(byId.Keys));}catch(Exception ex){if(Game.DiskFault(ex))throw;warnings.Add("Steam metadata unavailable");}
        var list=byRoot.Values.Concat(byId.Values).Distinct().ToList();
        Lossless ls=null;
        try{if(File.Exists(Lossless.FileName))ls=Lossless.Survey(Lossless.FileName);}catch(Exception ex){if(Game.DiskFault(ex))throw;warnings.Add("Could not read LSFG profiles.");}
        foreach(Game g in list){
            SteamInfo i;
            if(g.AppId!=null&&infos.TryGetValue(g.AppId,out i)){
                g.Info=i;
                if(g.Deferred&&i.Name.Length>0)g.Name=i.Name;
            }
            g.Inspect(true);g.ReadProfile(ls);
        }
        if(ls!=null&&allowCache&&drives.Contains(Path.GetPathRoot(steam),StringComparer.OrdinalIgnoreCase))ls.AddListings(list);
        return list.OrderBy(g=>g.Rank).ThenBy(g=>g.Name).ToList();
    }
}
