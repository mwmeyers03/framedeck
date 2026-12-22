using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;

internal static partial class LauncherIndex {
    // EGL v2 stores a snapshot followed by updates, including separate DLC
    // installations in the same folder. Never read launch arguments into a route.
    internal static string EpicHome {
        get{
            var dir=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,Environment.SpecialFolderOption.DoNotVerify);
            return String.IsNullOrEmpty(dir)?null:Path.Combine(dir,"com.epicgames.eglv2");
        }
    }
    [DataContract] sealed class Header {
        [DataMember] public int version {get;set;}
        [DataMember] public int? entries {get;set;}
    }
    [DataContract] sealed class Row {
        [DataMember] public string installationId {get;set;}
        [DataMember] public string artifactId {get;set;}
        [DataMember] public string itemId {get;set;}
        [DataMember] public string dir {get;set;}
        [DataMember] public string platform {get;set;}
        [DataMember] public string version {get;set;}
        [DataMember] public string pendingVersion {get;set;}
        [DataMember] public string launchExecutable {get;set;}
        [DataMember] public bool complete {get;set;}
        [DataMember] public bool deleted {get;set;}
    }
    [DataContract] sealed class Products {
        [DataMember] public Dictionary<string,Product> items {get;set;}
    }
    [DataContract] sealed class Product {
        [DataMember] public Details item {get;set;}
    }
    [DataContract] sealed class Details {
        [DataMember] public string id {get;set;}
        [DataMember] public string title {get;set;}
        [DataMember] public Picture[] keyImages {get;set;}
    }
    [DataContract] sealed class Picture {
        [DataMember] public string type {get;set;}
        [DataMember] public string url {get;set;}
        [DataMember] public string md5 {get;set;}
    }
    static T ParseLine<T>(string text,DataContractJsonSerializer parser){
        using(var stream=new MemoryStream(Encoding.UTF8.GetBytes(text)))return (T)parser.ReadObject(stream);
    }
    internal sealed partial class Index {
        static Row[] ActiveInstallations(string home,Action checkpoint=null){
            var latest=new Dictionary<string,Row>(Paths);
            using(var file=Open(Path.Combine(home,"installations.jsonl"))){
                if(file==null)return null;
                using(var reader=new StreamReader(file,new UTF8Encoding(false,true))){
                    string line=reader.ReadLine();
                    if(line==null||line.Length>4096)return null;
                    var header=ParseLine<Header>(line,new DataContractJsonSerializer(typeof(Header)));
                    if(header==null||header.version!=1||!header.entries.HasValue||header.entries<0)return null;
                    var parser=new DataContractJsonSerializer(typeof(Row));
                    int count=0;
                    while((line=reader.ReadLine())!=null){
                        if(checkpoint!=null)checkpoint();
                        if(++count>8192||line.Length>262144)return null;
                        var row=ParseLine<Row>(line,parser);
                        if(row==null||!Plain(row.installationId))return null;
                        latest[row.installationId]=row;
                    }
                    if(count<header.entries)return null;
                }
            }
            return latest.Values.Where(r=>!r.deleted&&Plain(r.launchExecutable)&&Paths.Equals(r.platform,"Windows")).ToArray();
        }
        internal void EpicLibrary(string home,string onlyRoot=null,bool readArt=false){
            EpicLibrary(home,onlyRoot,readArt,null);
        }
        void EpicLibrary(string home,string onlyRoot,bool readArt,Row[] watched){
            if(home==null||!scope.Any(d=>Under(home,d)))return;
            var active=watched??ActiveInstallations(home);
            if(active==null)return;
            Products catalog=null;
            if(onlyRoot==null||readArt)Attempt(delegate{catalog=RecompJson<Products>(Path.Combine(home,@"cache\prod\catalog-cache.json"),8388608);});
            if(onlyRoot!=null){
                var picked=active.FirstOrDefault(r=>Paths.Equals(Absolute(r.dir),onlyRoot));
                if(picked==null||active.Count(r=>Paths.Equals(r.artifactId,picked.artifactId))!=1)return;
            }
            foreach(var group in active
                .GroupBy(r=>Absolute(r.dir),Paths)){
                if(group.Key==null||onlyRoot!=null&&!Paths.Equals(group.Key,onlyRoot))continue;
                string root=Folder(group.Key);
                if(root==null||!OtherStores.Scoped(root,scope)||!Check(Path.Combine(root,".egstore"),true))continue;
                var row=group.First();
                string exe=Target(root,row.launchExecutable);
                if(group.Count()!=1||!row.complete||Plain(row.pendingVersion)||!Plain(row.version)||exe==null||
                   !Regex.IsMatch(row.artifactId??"",@"\A[A-Za-z0-9][A-Za-z0-9_.-]{0,127}\z")||
                   !Regex.IsMatch(row.itemId??"",@"\A[a-fA-F0-9]{32}\z")||Check(Path.Combine(root,@".egstore\bps"),true)){
                    incomplete.Add(root);continue;
                }
                Product product;
                Details info=catalog!=null&&catalog.items!=null&&catalog.items.TryGetValue(row.itemId,out product)&&
                    product!=null&&product.item!=null&&product.item.id==row.itemId?product.item:null;
                var entry=Add("Epic",row.artifactId,info==null?null:info.title,root,exe,row.version,row.installationId);
                if(entry==null)continue;
                if(info!=null&&info.keyImages!=null){
                    // The portrait cache uses the catalog's image digest as its
                    // local filename. Never follow a supplied URL or path.
                    entry.EpicCover=info.keyImages.Where(p=>p!=null&&(p.type=="DieselGameBoxTall"||p.type=="OfferImageTall")&&
                        Regex.IsMatch(p.md5??"",@"\A[a-fA-F0-9]{32}\z")).OrderBy(p=>p.type=="DieselGameBoxTall"?0:1)
                        .Select(p=>p.md5.ToLowerInvariant()).FirstOrDefault();
                    var art=info.keyImages.FirstOrDefault(p=>p!=null&&p.type=="DieselGameBox"&&Plain(p.url)&&p.url.StartsWith("https://",StringComparison.Ordinal));
                    // This digest is a local filename in EGL's image cache.
                    if(art!=null)using(var sha=System.Security.Cryptography.SHA1.Create())
                        entry.EpicImage=BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(art.url))).Replace("-","").ToLowerInvariant();
                }
            }
        }
        internal static bool CurrentEpicLibrary(LauncherEntry prior,string home){
            return CurrentEpicLibrary(prior,home,null);
        }
        static bool CurrentEpicLibrary(LauncherEntry prior,string home,Row[] watched){
            if(home==null||prior.EpicInstall==null)return false;
            var index=new Index(new[]{Path.GetPathRoot(home),Path.GetPathRoot(prior.Root)});
            index.EpicLibrary(home,prior.Root,false,watched);
            LauncherEntry now;
            return index.entries.TryGetValue(prior.Root,out now)&&now.EpicInstall==prior.EpicInstall&&
                now.Id==prior.Id&&now.Build==prior.Build&&Paths.Equals(now.Exe,prior.Exe);
        }
    }
}
