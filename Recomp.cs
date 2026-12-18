using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text.RegularExpressions;

// RecompLauncher v4. Only deserialize installation fields. Never follow setup
// scripts, CLI arguments, ROM inputs, asset URLs or a shared downloads folder.
internal static partial class LauncherIndex {
    [DataContract] sealed class RecompLibrary {
        [DataMember] public int format {get;set;}
        [DataMember] public Dictionary<string,RecompTitle> installed {get;set;}
        [DataMember] public Locations settings {get;set;}
    }
    [DataContract] sealed class Locations {
        [DataMember] public string library_dir {get;set;}
        [DataMember] public string[] library_dirs {get;set;}
    }
    [DataContract] sealed class RecompTitle {
        [DataMember] public string id {get;set;}
        [DataMember] public string name {get;set;}
        [DataMember] public string path {get;set;}
        [DataMember] public string exe {get;set;}
        [DataMember] public string version {get;set;}
        [DataMember] public string repo {get;set;}
        [DataMember] public bool files_in_place {get;set;}
    }
    [DataContract] sealed class RecompManifest {
        [DataMember] public Start start {get;set;}
    }
    [DataContract] sealed class Start {
        [DataMember] public string[] program {get;set;}
    }
    static T RecompJson<T>(string path,long limit) where T:class{
        if(!Check(path,false)||!SteamInstall.Regular(path))return null;
        using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete)){
            if(stream.Length>limit)return null;
            var settings=new DataContractJsonSerializerSettings{UseSimpleDictionaryFormat=true,MaxItemsInObjectGraph=500000};
            return new DataContractJsonSerializer(typeof(T),settings).ReadObject(stream) as T;
        }
    }
    internal sealed partial class Index {
        internal void Recomp(string file,List<Game> notices=null,string onlyId=null){
            file=Absolute(file);
            if(file==null||!scope.Any(d=>Under(file,d)))return;
            var data=RecompJson<RecompLibrary>(file,16777216);
            if(data==null||data.format!=4||data.installed==null||data.installed.Count>4096||data.settings==null)return;
            var roots=new HashSet<string>(Paths);
            foreach(var raw in new[]{data.settings.library_dir}.Concat(data.settings.library_dirs??new string[0])){
                var dir=Absolute(raw);
                if(dir!=null&&OtherStores.Scoped(dir,scope))roots.Add(dir);
            }
            foreach(var pair in data.installed)Attempt(delegate{
                if(onlyId!=null&&pair.Key!=onlyId)return;
                var item=pair.Value;
                if(item==null||pair.Key!=item.id||!Plain(item.name)||!Plain(item.id)||
                    !Regex.IsMatch(item.id,@"^[A-Za-z0-9][A-Za-z0-9_.-]{0,127}$"))return;
                var path=Absolute(item.path);
                if(path==null||!OtherStores.Scoped(path,scope))return;
                if(item.files_in_place||!roots.Contains(Path.GetDirectoryName(path))||!Paths.Equals(Path.GetFileName(path),item.id)){
                    // Location-only listing. Never pass a shared directory to the scanner or router.
                    if(notices!=null)notices.Add(new Game{RecompListing=true,Deferred=true,Name=item.name,Library=Path.GetPathRoot(path),
                        Features="RecompLauncher",Reason="This entry uses a shared or unmanaged location. Use a dedicated RecompLauncher game folder so its game EXE can be verified."});
                    return;
                }
                if(Folder(path)==null||entries.ContainsKey(path))return;
                string manifest=Path.Combine(path,"recomplauncher.json");
                string[] programs=null;
                if(Game.Exists(manifest)){
                    var record=RecompJson<RecompManifest>(manifest,1048576);
                    if(record==null)return;
                    if(record.start!=null)programs=record.start.program;
                }
                // The generated program may not exist until setup completes.
                // Never fall back to a launcher, setup tool or bundled compiler.
                var candidates=(programs??new[]{item.exe}).Where(p=>Plain(p)&&p.Length<241&&
                    !Path.IsPathRooted(p)&&p.IndexOfAny(Path.GetInvalidPathChars())<0&&
                    !p.Contains(":")&&!p.Contains("..")&&OtherStores.RenderName(p)&&
                    !Regex.IsMatch(p,@"(^|[\\/])(binutils|tools|compiler|llvm|python|installer|runtime|redist|setup|scripts)[\\/]|_xlate\.exe$",RegexOptions.IgnoreCase))
                    .Select(p=>Absolute(Path.Combine(path,p.Replace('/','\\'))))
                    .Where(p=>Under(p,path)&&OtherStores.Scoped(p,scope)).Distinct(Paths).ToArray();
                var present=candidates.Where(p=>Check(p,false)&&SteamInstall.Regular(p)).ToArray();
                string target=present.Length==1?present[0]:present.FirstOrDefault(p=>Paths.Equals(p,Target(path,item.exe)));
                var version=(item.version??"")+"|"+(item.repo??"")+"|"+(target==null?"waiting":RecompSupport.Engine(item.id,target));
                Add("RecompLauncher",item.id,item.name,path,target,version);
                LauncherEntry result;
                if(entries.TryGetValue(path,out result)&&result.Store=="RecompLauncher"){
                    result.Expected=target==null&&candidates.Length==1?Path.GetFileName(candidates[0]):null;
                    result.Repo=item.repo;result.Release=item.version;
                }
            });
        }
    }
}

static class RecompSupport {
    internal const string Astral="astral-chain-pc-recomp";
    internal static string Engine(string id,string exe){
        if(exe==null)return "waiting";
        string dir=Path.GetDirectoryName(exe);
        Game.CheckPath(dir);

        string ini=Path.ChangeExtension(exe,".ini");
        bool sensitive=id==Astral||Game.Exists(Path.Combine(dir,"nvngx_dlssg.dll"))||Game.Exists(Path.Combine(dir,"sl.dlss_g.dll"));
        if(!Game.Exists(ini))return sensitive?"unknown":"off";
        if(!SteamInstall.Regular(ini)||new FileInfo(ini).Length>524288)return "unknown";
        var entries=File.ReadLines(ini).Select(line=>Regex.Match(line,@"^\s*(?:dlss/)?(?:frame_?gen(?:eration)?|frame_interpolation)\s*=\s*([^;#]*)",RegexOptions.IgnoreCase))
            .Where(m=>m.Success).Select(m=>m.Groups[1].Value.Trim().ToLowerInvariant()).ToArray();
        if(entries.Length==0)return sensitive?"unknown":"off";
        if(entries.Length!=1)return "unknown";
        return new[]{"off","0","false","none","disabled"}.Contains(entries[0])?"off":"native";
    }

}

partial class Game {
    internal bool RecompListing;
    internal bool Recomp {get{return Launcher!=null&&Launcher.Store=="RecompLauncher";}}
    internal bool AstralGame {get{return Recomp&&Launcher.Id==RecompSupport.Astral&&
        Launcher.Repo=="captainj-sparrow/astral-chain-pc-recomp"&&
        SamePath(Launcher.Exe,Path.Combine(Root,@"Astral Chain\astralchain.exe"));}}
    internal bool ManagedSR;
    internal string RecompMode="";
    internal void ProbeRecomp(){
        Exe=Dir=Plugin=null;ManagedSR=false;Info.LaunchFiles.Clear();RecompMode="waiting";
        var file=Launcher.Exe;
        if(file==null||!Catalog.Under(file,Root)||!OtherStores.RenderName(file))return;
        var dir=Path.GetDirectoryName(file);CheckPath(dir);
        if(!SteamInstall.Regular(file)||(!X64(file,false)&&!X86(file))){Incomplete=true;return;}
        // Inspect launch locations only. Recomp packages often contain an entire
        // compiler toolchain and extracted game assets beside the runtime.
        foreach(string folder in new[]{Root,dir}.Distinct(StringComparer.OrdinalIgnoreCase)){
            foreach(var item in new DirectoryInfo(folder).EnumerateFileSystemInfos()){
                string n=item.Name.ToLowerInvariant();
                if(n=="dinput8.dll")HasInputProxy=true;
                if(ProtectionMarker(n))Blocked=true;
                if(n=="nvngx_dlss.dll")FoundSR=true;
                if(n=="nvngx_dlssg.dll")FoundFG=true;
            }
        }
        Exe=file;Dir=dir;binaries.Add(file);Info.LaunchFiles.Add(file.Substring(Root.Length+1));
        RecompMode=RecompSupport.Engine(Launcher.Id,file);
        ManagedSR=AstralGame&&Directory.Exists(At(Astral.Backup));
        OtherGenerator=RecompMode!="off"||Lossless.NewConflict(this,file);
        UnresolvedLoader=HasLoader(dir);
        ExternalTarget=!Blocked&&!OtherGenerator&&!UnresolvedLoader;
    }
    internal string RecompReason(){
        if(Blocked||Incomplete)return "Protected or incomplete game. Automatic setup skipped.";
        if(Exe==null)return "Waiting for "+(Launcher.Expected??"a single game EXE")+". Finish the game's setup in RecompLauncher. FrameDeck will check again automatically.";
        if(RecompMode=="native")return "Built-in frame generation is selected. FrameDeck will skip LSFG startup. Keep Auto Scale off for this game.";
        if(RecompMode!="off"||UnresolvedLoader||OtherGenerator)return "Check built-in generation and other loaders before using external scaling.";
        return "Game EXE verified. Game watch can prepare LSFG after the game closes.";
    }
}
