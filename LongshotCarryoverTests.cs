using System;
using System.IO;
using System.Linq;

static class LongshotCarryoverTests {
    internal static void Run(){Longshot.ExerciseCarryover();}
}

sealed partial class Longshot {
    static void PutAsset(string path,string value){
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path,value,Utf);
    }
    static void PutManifest(string path,string json){PutAsset(path,json.Replace('\'','"'));}
    static string JsonPath(string path){return path.TrimEnd('\\').Replace("\\","\\\\");}
    static CarryPlan SampleBuild(string root,bool same){
        const string id="123456789abcdeef";
        string local=Path.Combine(root,"local"),home=Path.Combine(root,"fd");
        var p=new CarryPlan{LocalDir=local,Home=home,Id=id,Dir=Path.Combine(local,@"Longshot\data\versions",id,@"builds\default"),
            Profile=Path.Combine(local,@"Longshot\data\profiles\default"),Source=Path.Combine(home,"Longshot-"+(same?id:"abcdef0123456789")),
            Idle=()=>true,External=delegate{},Vk=DigestText("vk"),Sr=DigestText("sr"),Nr=DigestText("nr"),ModHash=DigestText("trial"),
            Payload=new[]{new[]{DigestText("sl"),"sl.common.dll","sl.common.dll"},new[]{DigestText("fg"),"nvngx_dlssg.dll","nvngx_dlssg.dll"}}};
        PutManifest(p.L("library.json"),"{'default':'"+id+"','format':1}");
        PutAsset(p.V(".longshot-launcher-owner"),"owner-1");
        PutManifest(p.L(@"version-locations\a.json"),"{'owner':'owner-1','folder':'"+JsonPath(@"\\?\"+p.V(""))+"'}");
        PutAsset(p.V("Longshot.exe"),"host");
        PutManifest(p.V("version.json"),"{'format':1,'id':'"+id+"','version':'v4.3.0','channel':'stable','dlss':true,'home':'"+JsonPath(p.L(""))+"','build':{'Windows':[100,101,102,97,117,108,116]},'previousTags':['v4.2.0']}");
        PutManifest(p.V("longshot_release.json"),"{'v':1,'version':'v4.3.0','channel':'stable','platform':'windows-x64','program':'Longshot.exe','full':{'sha256':'"+DigestText("host")+"','name':'longshot-builder-v4.3.0-windows-x64.exe','size':4}}");
        PutManifest(Path.Combine(p.Profile,"profile.json"),"{'version':'"+id+"','licenses':{'streamline':'625db07d4bca5abc67d781c42af7e7fb0761f1b6','nvidia':'9981c6350dc58c0ce21f024fd65e31e851c31689'}}");
        string compiler=DigestText("compiler").ToLowerInvariant();
        PutAsset(p.V("longshot_release.json"),Read(p.V("longshot_release.json")).Insert(1,"\"stamps\":{\"compiler\":\""+compiler+"\",\"translator\":\"0123456789abcdef\"},"));
        PutAsset(p.D("longshot_version.txt"),"version=v4.3.0\ncompiler_stamp="+compiler+"\ntranslator_stamp=0123456789abcdef\n");
        var files=new[]{new[]{"longshot-game.exe","renderer"},new[]{"longshot_vk.dll","vk"},new[]{"ngx/nvngx_dlss.dll","sr"},
            new[]{"ngx/nvngx_dlssg.dll","fg"},new[]{"longshot_nvngx.dll_nr.dll","nr"},new[]{"SDL2.dll","a"},new[]{"SDL3.dll","b"},new[]{"openxr_loader.dll","c"}};
        foreach(var f in files)PutAsset(p.D(f[0]),f[1]);
        PutManifest(p.D("longshot_build.json"),"{'format':1,'builder':'v4.3.0','features':['managed_profile_id','organized_build','settings_folder','launcher_startup'],'mods':{'mods':[]},'upscalers':['dlss'],'files':{"+
            String.Join(",",files.Select(f=>"'"+f[0]+"':{'sha256':'"+DigestText(f[1])+"'}"))+"}}");
        string original="[\"system/graphics\"]\ndlss = \"nvidia-dlaa\"\nframe_generation = \"auto\"\nframe_generation_by = \"built-in-fg\"\n";
        string trial=Change(original);
        PutAsset(p.Settings,trial);PutAsset(p.S("trial.dll"),"trial");PutAsset(p.S("installed.txt"),"managed");
        PutAsset(p.S("original.toml"),original);PutAsset(p.S("trial.toml"),trial);
        PutAsset(p.S("receipt.txt"),DigestText(original)+" "+DigestText(trial));
        PutAsset(p.SourceAsset(p.Payload[0]),"sl");PutAsset(p.SourceAsset(p.Payload[1]),"fg");
        return p;
    }
    static void CarryExpect(bool pass,string msg){if(!pass)throw new Exception("Longshot carryover: "+msg);}
    static void CarryReject(CarryPlan p,string name){
        try{p.Apply();throw new Exception("Unexpected carryover: "+name);}catch(IOException){}
    }
    static void NextBuild(CarryPlan p,string from,string to){
        foreach(var path in new[]{p.V("version.json"),p.V("longshot_release.json"),p.D("longshot_build.json"),p.D("longshot_version.txt")})
            PutAsset(path,Read(path).Replace(from,to));
    }
    internal static void ExerciseCarryover(){
        var root=Path.Combine(Path.GetTempPath(),"FD4-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        int count=0;
        Func<bool,CarryPlan> fresh=same=>SampleBuild(Path.Combine(root,(++count).ToString()),same);
        try{
            foreach(bool same in new[]{true,false}){
                var p=fresh(same);
                var initial=Read(p.Settings);
                PutAsset(p.D("sl.common.dll"),"sl");
                CarryExpect(p.Apply().Contains("4.3.0"),"update");
                CarryExpect(Read(p.D(CarryControl))==FollowGame,"follow game");
                p.Source=p.B("").TrimEnd('\\');p.VerifyOrigin();
                var record=Read(p.B(CarryRecord));
                CarryExpect(!record.Contains("sl.common.dll")&&record.Contains(Proxy)&&Read(p.Settings)==initial,"ownership");
                CarryExpect(p.Apply()==""&&Read(p.B(CarryRecord))==record,"idempotence");
                File.Delete(p.D(Proxy));CarryExpect(p.Apply()==""&&!Present(p.D(Proxy)),"manual removal");
                NextBuild(p,"4.3.0","4.4.1");
                CarryExpect(p.Apply().Contains("4.4.1")&&Read(p.D(Proxy))=="trial","second upgrade");
                CarryExpect(!Read(p.B(CarryRecord)).Contains(CarryControl),"preexisting files excluded from undo");
                NextBuild(p,"4.4.1","4.3.0");CarryReject(p,"downgrade");
            }
            Action<string,Action<CarryPlan>> reject=(name,change)=>{
                var p=fresh(false);change(p);var before=Read(p.Settings);
                CarryReject(p,name);
                CarryExpect(!Present(p.D(Proxy))&&!Present(p.B(CarryRecord))&&!Present(p.D(Pref))&&Read(p.Settings)==before,name);
            };
            reject("manual 2x",p=>PutAsset(p.Settings,Read(p.Settings).Replace("multiplier = 4","multiplier = 2")));
            reject("alternate generator",p=>PutAsset(p.Settings,Read(p.Settings).Replace("dlss-fg","built-in-fg")));
            reject("mod conflict",p=>PutAsset(p.D("dinput8.dll"),"keep"));
            reject("missing stock",p=>File.Delete(p.D("SDL3.dll")));
            reject("changed vk",p=>PutAsset(p.D("longshot_vk.dll"),"VK"));
            reject("changed host",p=>PutAsset(p.V("Longshot.exe"),"HOST"));
            reject("changed stamp",p=>PutAsset(p.D("longshot_version.txt"),Read(p.D("longshot_version.txt")).Replace("abcdef","abcded")));
            reject("fixed mod",p=>PutManifest(p.D(CarryControl),"{'followGame':false,'mode':'fixed','multiplier':2}"));
            reject("bad cached dll",p=>PutAsset(p.SourceAsset(p.Payload[0]),"SL"));
            reject("missing cached dll",p=>File.Delete(p.SourceAsset(p.Payload[1])));
            reject("changed receipt",p=>PutAsset(p.S("receipt.txt"),"different"));
            reject("wrong owner",p=>PutAsset(p.V(".longshot-launcher-owner"),"wrong"));
            reject("default moved",p=>PutManifest(p.L("library.json"),"{'default':'other'}"));
            reject("ambiguous metadata",p=>PutManifest(p.L("library.json"),"{'default':'"+p.Id+"','default':'"+p.Id+"'}"));
            reject("major",p=>NextBuild(p,"4.3.0","5.0.0"));
            reject("running",p=>p.Idle=()=>false);
            reject("late start",p=>{int n=0;p.Idle=()=>++n<3;});
            reject("late edit",p=>{int n=0;p.External=()=>{if(++n==2)PutAsset(p.D("SDL2.dll"),"z");};});
            reject("sealed settings",p=>{int n=0;p.External=()=>{if(++n==3)PutAsset(p.Settings,"change");};});
            reject("sealed dependencies",p=>{int n=0;p.External=()=>{if(++n==3)PutAsset(p.D("SDL2.dll"),"X");};});
            reject("late conflict",p=>p.External=()=>{if(Present(p.D(Proxy)))throw new IOException("late conflict");});
            var retry=fresh(true);
            retry.External=()=>{if(Present(retry.D(Proxy)))throw new IOException("rollback");};
            CarryReject(retry,"retry");
            CarryExpect(!Present(retry.B(PendingCarry))&&retry.Targets().Keys.All(f=>!Present(retry.D(f))),"undo partial write");
            CarryExpect(Directory.GetDirectories(retry.Home,"carry-*").Length==0,"no stranded stage");
            retry.External=delegate{};CarryExpect(retry.Apply().Contains("4.3.0"),"retry");
            var manual=fresh(false);PutAsset(manual.D(Proxy),"manual");CarryReject(manual,"manual loader");
            CarryExpect(Read(manual.D(Proxy))=="manual","loader preserved");
            var pending=fresh(true);PutAsset(pending.B(PendingCarry),"held");CarryReject(pending,"pending");
            CarryExpect(Read(pending.B(PendingCarry))=="held","pending preserved");
            Console.WriteLine("Longshot carryover passed "+count+" isolated build fixtures");
        }finally{Directory.Delete(root,true);}
    }
}
