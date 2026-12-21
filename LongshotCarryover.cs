using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;
using System.Xml.Linq;

// Carry an existing managed trial to a compatible launcher rebuild. No downloads,
// stock DLL replacements, launcher database edits or shared profile writes.
// Local launcher metadata is consistency evidence, not a publisher signature.
sealed partial class Longshot {
    const string CarryRecord="carry-v1.txt", PendingCarry="carry-pending.txt";
    const string CarryControl="RTXMFG-Universal.json";
    // The mod ignores the manual multiplier while following the game. Exact known working file.
    const string FollowGame="{\"followGame\":true,\"mode\":\"follow\",\"multiplier\":2}";
    const string ReviewedVk="9879E41D99857A14F5EDF28F2B65B23BEDFF1E5E4E44047EA3A360D7F89545B5";
    const string ReviewedSr="D00B5B0AB29C3CA101B70C3A5ECB3A01B7EF33766A3383A28A18623083E6123E";
    const string ReviewedNr="936ED1416A59C7F2E0CBDA0B1C92334587F292999E3FC91DEF59410871C44F72";
    const string ReviewedHost="17962948CD7452039542D9F20FFB72DB80D7CA068F96D4C992E777D9F81E9FA4";
    static readonly Regex CarryTag=new Regex(@"\Av4\.(?:[2-9]|[1-9][0-9]{1,2})\.(?:0|[1-9][0-9]{0,3})\z");
    static bool Present(string p){
        try{var a=File.GetAttributes(p);Require((a&(FileAttributes.Offline|FileAttributes.ReparsePoint))==0,"Linked or offline Longshot file.");return true;}
        catch(FileNotFoundException){return false;}catch(DirectoryNotFoundException){return false;}
    }
    static string DigestText(string s){using(var stream=new MemoryStream(Utf.GetBytes(s)))return RuntimeSet.Sum(stream);}
    static string CarryVersion(string contents){
        var matches=Regex.Matches(contents,@"(?m)^[ \t]*version[ \t]*=([^\r\n]*)");
        Require(matches.Count==1&&CarryTag.IsMatch(matches[0].Groups[1].Value.Trim()),"Unreviewed Longshot channel or release family.");
        return matches[0].Groups[1].Value.Trim().Substring(1);
    }
    static XElement CarryJson(string text){
        try{
            using(var reader=JsonReaderWriterFactory.CreateJsonReader(Utf.GetBytes(text),
                new XmlDictionaryReaderQuotas{MaxDepth=24,MaxStringContentLength=1048576,MaxNameTableCharCount=262144})){
                var root=XElement.Load(reader);
                Require((string)root.Attribute("type")=="object","Expected an object.");
                foreach(var obj in root.DescendantsAndSelf().Where(e=>(string)e.Attribute("type")=="object")){
                    var keys=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach(var e in obj.Elements())Require(keys.Add((string)e.Attribute("item")??e.Name.LocalName),"Ambiguous Longshot manifest.");
                }
                return root;
            }
        }catch(XmlException){throw new IOException("Malformed Longshot manifest.");}
    }
    static XElement Part(XElement node,string name,string type="object"){
        var e=node.Elements().FirstOrDefault(x=>((string)x.Attribute("item")??x.Name.LocalName)==name);
        Require(e!=null&&(string)e.Attribute("type")==type,"Unexpected launcher metadata: "+name);
        return e;
    }
    static string FieldValue(XElement node,string name,string type="string"){return Part(node,name,type).Value;}
    static string Declared(XElement files,string name){
        var digest=FieldValue(Part(files,name),"sha256").ToUpperInvariant();
        Require(Regex.IsMatch(digest,@"\A[0-9A-F]{64}\z"),"Missing build hash for "+name);
        return digest;
    }
    static void WriteNew(string path,string text){
        using(var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
            var bytes=Utf.GetBytes(text);stream.Write(bytes,0,bytes.Length);stream.Flush(true);
        }
    }
    sealed class CarryPlan {
        internal string Home,LocalDir,Id,Dir,Profile,Source,Version,Renderer,Stamp;
        internal string ModHash=Mod,Vk=ReviewedVk,Sr=ReviewedSr,Nr=ReviewedNr;
        internal string[][] Payload=Files;
        internal Func<bool> Idle;
        internal Action External;
        internal string B(string file){return Path.Combine(Home,"Longshot-"+Id,file);}
        internal string D(string file){return Path.Combine(Dir,file);}
        internal string V(string file){return Path.Combine(LocalDir,@"Longshot\data\versions",Id,file);}
        internal string L(string file){return Path.Combine(LocalDir,"LongshotLauncher",file);}
        internal string S(string file){return Path.Combine(Source,file);}
        internal string Settings{get{return Path.Combine(Profile,@"settings\settings.toml");}}
        internal string SourceAsset(string[] f){return Path.Combine(LocalDir,@"Longshot\cache\longshot-builder\runtimes",f[0].ToLowerInvariant()+"-"+f[1]);}
        internal void Active(){
            Require(Idle(),"Close Longshot and its launcher. Automatic setup will retry.");
            Require(FieldValue(CarryJson(Read(L("library.json"))),"default")==Id,"Default build changed.");
            Require(FixedDlss(Read(Settings)),"Keeping your graphics preference. Select fixed 4× Streamline to resume.");
            External();
        }
        internal string Inspect(bool full,bool hashRenderer=true){
            Game.CheckPath(Dir);Game.CheckPath(Home);Game.CheckPath(Profile);
            var text=Read(D("longshot_version.txt"));
            var tag="v"+CarryVersion(text);
            var version=CarryJson(Read(V("version.json")));
            var release=CarryJson(Read(V("longshot_release.json")));
            var build=CarryJson(Read(D("longshot_build.json")));
            var profile=CarryJson(Read(Path.Combine(Profile,"profile.json")));
            var license=Part(profile,"licenses");
            Require(FieldValue(version,"format","number")=="1"&&FieldValue(version,"channel")=="stable"&&
                FieldValue(version,"version")==tag&&FieldValue(version,"id")==Id&&FieldValue(version,"dlss","boolean")=="true"&&
                String.Equals(FieldValue(version,"home"),L("").TrimEnd('\\'),StringComparison.OrdinalIgnoreCase)&&
                Part(Part(version,"build"),"Windows","array").Elements().Select(x=>x.Value).SequenceEqual(new[]{"100","101","102","97","117","108","116"})&&
                FieldValue(release,"v","number")=="1"&&FieldValue(release,"version")==tag&&FieldValue(release,"channel")=="stable"&&
                FieldValue(release,"platform")=="windows-x64"&&FieldValue(release,"program")=="Longshot.exe"&&
                FieldValue(build,"format","number")=="1"&&FieldValue(build,"builder")==tag&&
                FieldValue(profile,"version")==Id&&FieldValue(license,"streamline")=="625db07d4bca5abc67d781c42af7e7fb0761f1b6"&&
                FieldValue(license,"nvidia")=="9981c6350dc58c0ce21f024fd65e31e851c31689","Launcher, profile or license records changed.");
            var features=Part(build,"features","array").Elements().Select(x=>x.Value).ToArray();
            Require(new[]{"managed_profile_id","organized_build","settings_folder","launcher_startup"}.All(features.Contains)&&
                Part(build,"upscalers","array").Elements().Any(e=>e.Value=="dlss")&&
                !Part(Part(build,"mods"),"mods","array").Elements().Any(),"Unknown build layout or custom mods.");
            var files=Part(build,"files");
            Renderer=Declared(files,"longshot-game.exe");
            if(tag=="v4.2.0")Require(Renderer==RendererHash("4.2.0"),"Unrecognized 4.2.0 renderer.");
            var stamps=Part(release,"stamps");
            foreach(var key in new[]{"compiler","translator"}){
                var stamp=FieldValue(stamps,key);
                var matches=Regex.Matches(text,@"(?m)^"+key+@"_stamp=([^\r\n]*)");
                Require(Regex.IsMatch(stamp,key=="compiler"?@"\A[a-f0-9]{64}\z":@"\A[a-f0-9]{16}\z")&&
                    matches.Count==1&&matches[0].Groups[1].Value==stamp,"Different compiler or translator records.");
            }
            Require(Declared(files,"longshot_vk.dll")==Vk&&Declared(files,"ngx/nvngx_dlss.dll")==Sr&&
                Declared(files,"ngx/nvngx_dlssg.dll")==Payload.Last()[0]&&Declared(files,"longshot_nvngx.dll_nr.dll")==Nr,
                "Graphics components changed. Keep the current build until reviewed.");
            var record=Part(release,"full");
            var host=FieldValue(record,"sha256").ToUpperInvariant();
            Require(Regex.IsMatch(host,@"\A[0-9A-F]{64}\z")&&FieldValue(record,"name")=="longshot-builder-"+tag+"-windows-x64.exe","Unknown launcher package.");
            if(full){
                var owner=Read(V(".longshot-launcher-owner")).Trim();
                var loc=L("version-locations");Game.CheckPath(loc);
                Require(owner.Length>=5&&Directory.GetFiles(loc,"*.json").Count(file=>{
                    var item=CarryJson(Read(file));
                    return FieldValue(item,"owner")==owner&&String.Equals(FieldValue(item,"folder"),@"\\?\"+V("").TrimEnd('\\'),StringComparison.OrdinalIgnoreCase);
                })==1,"Launcher ownership changed.");
                var exe=V("Longshot.exe");
                Require(new FileInfo(exe).Length.ToString(System.Globalization.CultureInfo.InvariantCulture)==FieldValue(record,"size","number"),"Launcher package size changed.");
                // 4.2.0 has a locally prepared host. Never reuse that exception on a new release.
                if(host== "92A8CC095A2854A17392245808D5A2EB46C6CBE5B1C9D2BB7E0B51F07F8CA5D8"&&tag=="v4.2.0"&&RuntimeSet.Hash(exe)==ReviewedHost)host=ReviewedHost;
                MatchFile(exe,host);
                if(hashRenderer)MatchFile(D("longshot-game.exe"),Renderer);
                MatchFile(D("longshot_vk.dll"),Vk);
                MatchFile(D("longshot_nvngx.dll_nr.dll"),Nr);
                MatchFile(D(@"ngx\nvngx_dlss.dll"),Sr);
                MatchFile(D(@"ngx\nvngx_dlssg.dll"),Payload.Last()[0]);
                foreach(string leaf in new[]{"SDL2.dll","SDL3.dll","openxr_loader.dll"})MatchFile(D(leaf),Declared(files,leaf));
            }
            Version=tag.Substring(1);
            Stamp=Id+" "+Version+" "+Renderer+" "+RuntimeSet.Hash(D("longshot_build.json"))+" "+RuntimeSet.Hash(V("longshot_release.json"));
            return Stamp;
        }

        internal void VerifyOrigin(){
            Game.CheckPath(Source);
            Require(SteamInstall.Regular(S("installed.txt"))&&
                Read(S("receipt.txt"))==RuntimeSet.Hash(S("original.toml"))+" "+RuntimeSet.Hash(S("trial.toml"))&&
                Change(Read(S("original.toml")))==Read(S("trial.toml")),"Managed backup changed.");
            MatchFile(S("trial.dll"),ModHash);
        }
        internal void ClearForCarry(bool fresh){
            Require(!Present(D("longshot_env.txt"))&&String.IsNullOrEmpty(Environment.GetEnvironmentVariable("RX_VK_DLSSG")),"Custom launch options preserved.");
            var allowed=new HashSet<string>(Payload.Select(f=>f[2]),StringComparer.OrdinalIgnoreCase);
            foreach(string name in new[]{"longshot_vk.dll","longshot_nvngx.dll_nr.dll","SDL2.dll","SDL3.dll","openxr_loader.dll"})allowed.Add(name);
            if(!fresh)allowed.Add(Proxy);
            foreach(var item in Directory.EnumerateFileSystemEntries(Dir)){
                var leaf=Path.GetFileName(item);
                Require(!Game.ProtectionMarker(leaf.ToLowerInvariant())&&
                    !(leaf.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)&&!allowed.Contains(leaf))&&
                    !leaf.EndsWith(".asi",StringComparison.OrdinalIgnoreCase),"Other loader or protected build. No changes.");
            }
            if(Present(D(Pref)))Require(!fresh&&new[]{Overlay,CpuPacing}.Contains(Read(D(Pref))),"Custom mod settings preserved.");
            var control=D(CarryControl);
            if(Present(control)){
                var json=CarryJson(Read(control));
                Require(!fresh&&FieldValue(json,"mode")=="follow"&&FieldValue(json,"followGame","boolean")=="true","Manual frame generation mode preserved.");
            }
        }
        internal Dictionary<string,string> Targets(){
            var expected=Payload.ToDictionary(f=>f[2],f=>f[0],StringComparer.OrdinalIgnoreCase);
            expected.Add(Pref,DigestText(Overlay));expected.Add(CarryControl,DigestText(FollowGame));expected.Add(Proxy,ModHash);
            return expected;
        }
        internal string Apply(){
            bool fresh=!Present(B("receipt.txt"));
            Game.CheckPath(Home);
            if(fresh)Require(!Present(B("").TrimEnd('\\')),"Existing backup folder preserved.");
            else Game.CheckPath(B(""));
            Active();
            VerifyOrigin();
            string proof=Inspect(true);
            var prior=Present(B(CarryRecord))?Read(B(CarryRecord)):"";
            Require(!Present(B(PendingCarry)),"Unfinished upgrade. Review backup before retry.");
            if(prior.StartsWith(proof+"\n",StringComparison.Ordinal))return "";
            var expected=Targets();
            if(prior!=""){
                var lines=prior.Split('\n');var fields=lines[0].Split(' ');
                Require(fields.Length==5&&fields[0]==Id&&CarryTag.IsMatch("v"+fields[1])&&
                    System.Version.Parse(Version)>System.Version.Parse(fields[1]),"Changed or older build needs review.");
                Require(lines.Skip(1).Where(x=>x.Length!=0).All(expected.ContainsKey),"Unrecognized prior receipt.");
            }else if(!fresh)Require(Version!="4.2.0"&&
                Part(CarryJson(Read(V("version.json"))),"previousTags","array").Elements().Any(e=>e.Value=="v4.2.0"),"No verified upgrade history.");
            ClearForCarry(fresh);
            var add=new List<string>();
            foreach(var f in Payload){
                if(Present(D(f[2])))MatchFile(D(f[2]),f[0]);
                else {MatchFile(SourceAsset(f),f[0]);add.Add(f[2]);}
            }
            if(!Present(D(Pref)))add.Add(Pref);
            if(!Present(D(CarryControl)))add.Add(CarryControl);
            if(Present(D(Proxy)))MatchFile(D(Proxy),ModHash);else add.Add(Proxy);
            string key="carry-"+Guid.NewGuid().ToString("N");
            var stage=Path.Combine(Home,key);
            var made=new List<string>();
            bool committed=false,registered=false;
            Directory.CreateDirectory(stage);Game.CheckPath(stage);
            try{
                foreach(var name in add){
                    var temp=Path.Combine(stage,name);
                    if(name==Pref)WriteNew(temp,Overlay);
                    else if(name==CarryControl)WriteNew(temp,FollowGame);
                    else File.Copy(name==Proxy?S("trial.dll"):SourceAsset(Payload.Single(x=>x[2]==name)),temp);
                    MatchFile(temp,expected[name]);
                }
                // A subsequent launcher update can itself supply any of the same files.
                // Undo only what was absent immediately before this transaction.
                string record=proof+"\n"+String.Join("\n",add)+"\n";
                WriteNew(Path.Combine(stage,"proposed.txt"),record);
                File.Copy(Settings,Path.Combine(stage,"settings.before.toml"));
                string settingsHash=RuntimeSet.Hash(Path.Combine(stage,"settings.before.toml"));
                if(fresh){
                    var temp=Path.Combine(stage,"receipt");Directory.CreateDirectory(temp);
                    foreach(var leaf in new[]{"original.toml","trial.toml","receipt.txt","trial.dll"}){
                        File.Copy(S(leaf),Path.Combine(temp,leaf));MatchFile(Path.Combine(temp,leaf),RuntimeSet.Hash(S(leaf)));
                    }
                    WriteNew(Path.Combine(temp,"installed.txt"),DateTime.UtcNow.ToString("o"));
                    WriteNew(Path.Combine(temp,PendingCarry),key);
                }
                // Stage outside the game. Re-read identity and settings; hold launch inputs read-only through commit.
                Active();VerifyOrigin();ClearForCarry(fresh);
                var guards=new List<FileStream>();
                try{
                    foreach(var input in new[]{Settings,L("library.json"),D("longshot_version.txt"),D("longshot_build.json"),V("version.json"),V("longshot_release.json"),V("Longshot.exe"),D("longshot-game.exe"),D("longshot_vk.dll"),D(@"ngx\nvngx_dlss.dll"),D(@"ngx\nvngx_dlssg.dll"),D("longshot_nvngx.dll_nr.dll"),Path.Combine(Profile,"profile.json")})
                        guards.Add(File.OpenRead(input));
                    foreach(var input in new[]{V(".longshot-launcher-owner"),D("SDL2.dll"),D("SDL3.dll"),D("openxr_loader.dll")}
                        .Concat(expected.Keys.Except(add).Select(D)))guards.Add(File.OpenRead(input));
                    Require(Inspect(true)==proof&&RuntimeSet.Hash(Settings)==settingsHash,"Build or options changed while preparing.");
                    Active();ClearForCarry(fresh);VerifyOrigin();
                    if(fresh)Directory.Move(Path.Combine(stage,"receipt"),B("").TrimEnd('\\'));
                    else WriteNew(B(PendingCarry),key);
                    registered=true;
                    foreach(var f in Payload)if(!add.Contains(f[2]))MatchFile(D(f[2]),f[0]);
                    if(!add.Contains(Proxy))MatchFile(D(Proxy),ModHash);
                    foreach(string name in add){
                        Require(Idle(),"Game started. Upgrade paused.");
                        Game.CheckPath(Dir);
                        if(name==Proxy){Active();ClearForCarry(false);Require(Present(D(CarryControl)),"Follow game selection changed.");}
                        MatchFile(Path.Combine(stage,name),expected[name]);
                        File.Move(Path.Combine(stage,name),D(name));
                        made.Add(name);
                        guards.Add(File.OpenRead(D(name)));
                        MatchFile(D(name),expected[name]);
                    }
                    Active();ClearForCarry(false);
                    Require(Present(D(CarryControl))&&Present(D(Pref)),"Missing mod preferences.");
                    foreach(var f in Payload)MatchFile(D(f[2]),f[0]);
                    MatchFile(D(Proxy),ModHash);
                    var history=B(key);Directory.Move(stage,history);
                    stage=history;
                    if(prior=="")File.Move(Path.Combine(history,"proposed.txt"),B(CarryRecord));
                    else{
                        Require(Read(B(CarryRecord))==prior,"Receipt changed.");
                        File.Replace(Path.Combine(history,"proposed.txt"),B(CarryRecord),Path.Combine(history,"previous.txt"));
                    }
                    committed=true;
                    File.Move(B(PendingCarry),Path.Combine(history,"complete.txt"));
                }finally{foreach(var file in guards)file.Dispose();}
            }catch{
                if(!committed&&registered&&(made.Count==0||Idle())){
                    foreach(var name in made.AsEnumerable().Reverse()){
                        Require(Idle(),"Busy. Review pending upgrade.");
                        MatchFile(D(name),expected[name]);
                        File.Move(D(name),Path.Combine(stage,"rolled-back-"+name));
                    }
                    if(fresh)Directory.Move(B("").TrimEnd('\\'),Path.Combine(stage,"cancelled"));
                    else File.Move(B(PendingCarry),Path.Combine(stage,"cancelled.txt"));
                    registered=false;
                }
                if(!registered)DiscardStage(stage,add);
                throw;
            }
            return "Longshot 4× carried to "+Version+". Open it from FrameDeck to verify output.";
        }
        static void DiscardStage(string dir,List<string> add){
            // Never recursively remove a tree or follow a substituted junction.
            try{
                Game.CheckPath(dir);
                foreach(string child in new[]{"receipt","cancelled"}){
                    var sub=Path.Combine(dir,child);
                    if(!Present(sub))continue;
                    Game.CheckPath(sub);
                    foreach(var file in new[]{"original.toml","trial.toml","receipt.txt","trial.dll","installed.txt",PendingCarry})
                        File.Delete(Path.Combine(sub,file));
                    Directory.Delete(sub);
                }
                foreach(var file in add.Concat(add.Select(x=>"rolled-back-"+x)).Concat(new[]{"proposed.txt","settings.before.toml","cancelled.txt"}))
                    File.Delete(Path.Combine(dir,file));
                Directory.Delete(dir);
            }catch(Exception ex){if(Game.DiskFault(ex))throw;}
        }
    }

    CarryPlan PlanForCarry(string home,Func<bool> idle){
        return new CarryPlan{Home=home,LocalDir=Local,Id=id,Dir=dir,Profile=profile,Idle=idle,External=delegate{
            Require(Hardware.Current.Name=="NVIDIA GeForce RTX 3080","This carryover needs the reviewed desktop RTX 3080.");
            Game.CheckPath(LayerFolder);
            Require(Directory.GetFiles(LayerFolder,"*.json").Length==1,"Unexpected layer folder.");
            MatchFile(Path.Combine(LayerFolder,"FrameDeck.json"),"A6F95E1A29D51CBCB6BC6026A8A968614CD0012D7AB5B76F05ECE49B4750D44A");
            MatchFile(Path.Combine(LayerFolder,"FrameDeckPresent.dll"),"B678384355939DA3047FAC447181BE86B1FAFEA6D86EF508F979BDC2C3E9F0A7");
            Require(!Lossless.NewConflict(new Game{Root=dir},RendererPath),"Another generator is present.");
            CheckExternal();
        }};
    }
#if !FRAMEDECK_TEST
    static readonly object CarryMutex=new object();
    static DateTime carryRetry;
    static string lastCarry;
#endif
    internal static string CheckCarryover(string home,Func<bool> idle){
#if FRAMEDECK_TEST
        return ""; // tests inject disposable plans only
#else
        if(!HasLayer||!String.Equals(home,RuntimeSet.Home,StringComparison.OrdinalIgnoreCase)||!File.Exists(Index)||
            !String.Equals(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'),Path.Combine(home,"App"),StringComparison.OrdinalIgnoreCase))return "";
        if(!Monitor.TryEnter(CarryMutex))return "";
        try{
            if(DateTime.UtcNow<carryRetry)return lastCarry??"";
            lastCarry="";
            Game.CheckPath(home);
            var game=new Longshot();
            var plan=game.PlanForCarry(home,idle);
            if(Present(plan.B(PendingCarry)))return "Longshot 4× paused. Review the incomplete update in its backup.";
            if(game.Managed){
                var tag=Read(plan.D("longshot_version.txt"));
                if(!Present(plan.B(CarryRecord))&&Regex.IsMatch(tag,@"(?m)^version=v4\.[12]\.0\r?$"))return "";
                if(Present(plan.B(CarryRecord))&&Read(plan.B(CarryRecord)).StartsWith(plan.Inspect(false)+"\n",StringComparison.Ordinal))return "";
                plan.Source=game.backup;
            }else{
                var seeds=Directory.GetDirectories(home,"Longshot-*").Where(d=>Regex.IsMatch(Path.GetFileName(d),@"\ALongshot-[a-f0-9]{16}\z")&&
                    SteamInstall.Regular(Path.Combine(d,"receipt.txt"))&&SteamInstall.Regular(Path.Combine(d,"installed.txt"))&&!Present(Path.Combine(d,PendingCarry))).ToArray();
                if(seeds.Length==0)return "";
                plan.Source=seeds.OrderByDescending(d=>File.GetLastWriteTimeUtc(Path.Combine(d,"installed.txt"))).First();
            }
            if(!idle())return "";
            using(var guard=new FileStream(Path.Combine(home,"longshot-carryover.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None)){
                if(!idle())return "";
                return plan.Apply();
            }
        }catch(Exception ex){
            if(Game.DiskFault(ex))throw;
            carryRetry=DateTime.UtcNow.AddSeconds(45);
            lastCarry="Longshot 4× held. "+(ex is IOException&&ex.Message.Length<145&&ex.Message.IndexOf('\\')<0?ex.Message:"Check the build, runtime files and backup.");
            return lastCarry;
        }finally{Monitor.Exit(CarryMutex);}
#endif
    }
    string ManagedVersion(bool launch){
        var text=Read(At("longshot_version.txt"));
        Require(!Present(Saved(PendingCarry)),"Check the incomplete 4× installation before launch.");
        if(!launch||!Managed||!Present(Saved(CarryRecord)))return VersionFor(text,launch&&Managed);
        var plan=PlanForCarry(RuntimeSet.Home,()=>false);
        Require(Read(Saved(CarryRecord)).StartsWith(plan.Inspect(false)+"\n",StringComparison.Ordinal),"Build changed. Close the launcher for a 4× check.");
        return plan.Version;
    }
    bool CarryPlayable(string version,bool managed,bool layer,Hardware gpu){
        return managed&&layer&&gpu.Name=="NVIDIA GeForce RTX 3080"&&CarryTag.IsMatch("v"+version)&&
            Present(Saved(CarryRecord))&&!Present(Saved(PendingCarry));
    }
    string LaunchRendererHash(string version){
        if(!Present(Saved(CarryRecord)))return RendererHash(version);
        var plan=PlanForCarry(RuntimeSet.Home,()=>false);
        var stamp=plan.Inspect(true,false); // Play4x hashes the renderer immediately after this method.
        Require(plan.Version==version&&Read(Saved(CarryRecord)).StartsWith(stamp+"\n",StringComparison.Ordinal),"4× carryover needs a new build check.");
        plan.ClearForCarry(false);Require(Present(At(CarryControl)),"Check the mod's Follow game setting.");plan.External();
        return plan.Renderer;
    }
    bool RestoreCarried(){
        if(!Present(Saved(CarryRecord)))return false;
        var p=PlanForCarry(RuntimeSet.Home,()=>!Running()&&!Lossless.Running("LongshotLauncher"));
        using(var guard=new FileStream(Path.Combine(RuntimeSet.Home,"longshot-carryover.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None)){
            Require(!Present(Saved(PendingCarry))&&p.Idle(),"Exit Longshot and review pending changes first.");
            var record=Read(Saved(CarryRecord)).Split('\n');
            Require(record[0]==p.Inspect(true),"Cannot undo a different Longshot build.");
            var expected=p.Targets();
            var files=record.Skip(1).Where(x=>x.Length>0).Distinct().OrderBy(x=>x==Proxy?0:1).ToArray();
            foreach(var file in files){
                Require(expected.ContainsKey(file),"Unknown receipt item.");
                MatchFile(DestForRestore(p,file),expected[file]);
            }
            var key="undo-"+Guid.NewGuid().ToString("N");
            var archive=Saved(key);
            Directory.CreateDirectory(archive);
            if(CarryEnabled(RuntimeSet.Home))SetCarry(RuntimeSet.Home,false);
            WriteNew(Saved(PendingCarry),key);
            foreach(var file in files){
                Require(p.Idle()&&DefaultId()==id,"Longshot changed. Review the interrupted rollback.");
                MatchFile(DestForRestore(p,file),expected[file]);
                File.Move(DestForRestore(p,file),Path.Combine(archive,file));
            }
            File.Move(Saved(CarryRecord),Path.Combine(archive,CarryRecord));
            File.Move(Saved(PendingCarry),Path.Combine(archive,"complete.txt"));
            if(files.Contains(Proxy))Directory.Move(backup,backup+"-restored-"+Guid.NewGuid().ToString("N"));
        }
        return true;
    }
    static string DestForRestore(CarryPlan p,string file){
        Require(Path.GetFileName(file)==file,"Invalid name.");
        Game.CheckPath(p.Dir);return p.D(file);
    }
}
