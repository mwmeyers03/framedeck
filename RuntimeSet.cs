using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;
using System.Net;

// Pinned production SDK and the v40 backup format. New plans are selected by component.
static partial class RuntimeSet {
    public const string ArchiveName="streamline-sdk-v2.14.16.zip";
    public const string Digest="32041E51DB0CAB709A271B72A352281B690C2ABBD669A827809401A5DD23956B";
    static readonly string[][] Rules={
        new[]{"nvngx_deepdvc.dll","DEA101C815697080EB095A7B94B9C2756C3FE37958871C8948D165C19BCD3217","306556A9E64B90E9F94A6645C9425980A74A6EE47AE895BC10E3937EDFA77419"},
        new[]{"nvngx_dlss.dll","8BEA8EEE99861D0CDC9B8B90E1FB915F5D96750C2D575ED8D2417452105581DF","D00B5B0AB29C3CA101B70C3A5ECB3A01B7EF33766A3383A28A18623083E6123E"},
        new[]{"nvngx_dlssg.dll","A362B115F717B739C098123B3E54713946F032F2C40DAD41D6398D9A09ACD59E","8D59D49B36410DD6B62FEF2503A5871D347415BD85D943FA0848563A95DD50C7"},
        new[]{"sl.common.dll","CE3CEE16ECBBE2FF15FD17AB0F394C68527A7F1EEFCA5AA410DCCEA209BA44FB","38EEA3B4209AFC455636EA372B5933D65FCC13BECEC6C84D101DCFC4D8648F75"},
        new[]{"sl.deepdvc.dll","433D204A14C7AA2D9351C3562CA4837C5148B7AE3DD21AA2EC2D06DDCBDB7B62","2D493DCCFEFDC0580DEB85AFC65E70AE36ADF77C6DD3C745C60623D9B8AC54F9"},
        new[]{"sl.dlss_g.dll","83068EA138AA794E3CB87EB88658436AE10242D7A7BB837D7304333CEC7C2218","3ED9538DF724993BEA8A050195A6A78B9C8C8A566D5B05ADE477AAB3C390E90F"},
        new[]{"sl.interposer.dll","78C1696BA125F5C7656510481B38035A4F1E9D7A8928705DBA45933075608260","B1D7395AEBD7B9722841D64DCF7433680020B6A8E421F851C16D5BA0C2182EDF"},
        new[]{"sl.pcl.dll","FDF56E4463051A8F4396FCDEBF9EF3BDFC90962E7ABF2573261B3A9A5D6E8B43","5698C38E722318681F215C9FE68E45B9BEDD51378ACC699D8EEE26E961E57770"},
        new[]{"sl.reflex.dll","BB11D3B0CA9AD48C2E75BD2C220608ED8B7BE50F088DCEA50944918F6D84D6C8","443577E869352436FF7EC8F4D9C90418D3E95368436CE219261E0F4F07A38122"},
    };
    internal static string ProductionHash(string name){return Rules.Single(x=>x[0]==name)[2];}
    public static string Home=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"FrameDeck");
    // Use Windows CNG for large files on .NET Framework. Always hash the
    // entire supplied stream, including backups. Never reuse a prior digest.
    internal static string Sum(Stream stream){
        using(var alg=new SHA256Cng())return BitConverter.ToString(alg.ComputeHash(stream)).Replace("-","");
    }
    public static string Hash(string file){
        Game.CheckPath(Path.GetDirectoryName(file));
        if((File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)throw new IOException("Linked file refused.");
        using(var s=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.SequentialScan))return Sum(s);
    }
    static bool Layout(Game g){
        return Trial(g)||g!=null&&!g.Deferred&&g.AppId=="2272250"&&g.Info.Id==g.AppId&&g.Dir!=null&&g.Plugin!=null&&
            String.Equals(g.Plugin,Path.Combine(g.Root,@"FMF2\Plugins\Streamline\Binaries\ThirdParty\Win64"),StringComparison.OrdinalIgnoreCase)&&
            String.Equals(g.Exe,Path.Combine(g.Root,@"FMF2\Binaries\Win64\FMF2-Win64-Shipping.exe"),StringComparison.OrdinalIgnoreCase);
    }
    static string PathFor(Game g,string[] rule){
        return Path.Combine(!Trial(g)&&rule[0]=="nvngx_dlss.dll"?Path.Combine(g.Root,@"FMF2\Plugins\DLSS\Binaries\ThirdParty\Win64"):g.Plugin,rule[0]);
    }
    public static string Backup(Game g){
        if(!HasKey(g))throw new IOException("Missing game identity for runtime backup.");
        using(var m=new MemoryStream(Encoding.UTF8.GetBytes(g.Root.ToUpperInvariant())))
            return Path.Combine(Home,"RuntimeBackups",g.AppId+"-"+Sum(m).Substring(0,16));
    }
    static string Marker(Game g){return Path.Combine(Backup(g),"active.txt");}
    static bool HasKey(Game g){
        return g!=null&&!g.Deferred&&!String.IsNullOrEmpty(g.Root)&&!String.IsNullOrEmpty(g.AppId)&&
            g.AppId.Length<=32&&g.AppId.All(c=>c>='0'&&c<='9');
    }
    public static bool Active(Game g){return HasKey(g)&&File.Exists(Marker(g));}
    public static string Cache(){
        string dir=Path.Combine(Home,"Packages");Directory.CreateDirectory(dir);Game.CheckPath(dir);
        return Path.Combine(dir,ArchiveName);
    }
    public static string Acquire(){
        string file=Cache();
        if(!File.Exists(file)){
            string temp=file+"."+Guid.NewGuid().ToString("N");
            try{
                using(var client=new WebClient())client.DownloadFile("https://github.com/NVIDIA-RTX/Streamline/releases/download/v2.14.16/"+ArchiveName,temp);
                if(Hash(temp)!=Digest)throw new IOException("NVIDIA SDK checksum mismatch.");
                File.Move(temp,file);
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }
        if(Hash(file)!=Digest)throw new IOException("NVIDIA SDK checksum mismatch.");
        return file;
    }
    static void Replace(Game g,string file,string source,string from,string to){
        string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            File.Copy(source,temp);
            if(Hash(temp)!=to||Hash(file)!=from)throw new IOException("Runtime changed during preparation.");
            g.Guard(true);
            File.Replace(temp,file,null);
            if(Hash(file)!=to)throw new IOException("Runtime verification failed.");
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    public static void Apply(Game g,string sdk,Action recheck){
        Hardware.RequireLegacy();
        CheckSnapshot(g);
        var plan=g.Upgrade;
        string label=Prefix+plan.Id,dir=Path.Combine(Backup(g),label);
        Game.CheckPath(Home);
        foreach(string folder in new[]{Path.GetDirectoryName(Backup(g)),Backup(g),dir}){
            Directory.CreateDirectory(folder);Game.CheckPath(folder);
        }
        string stage=Path.Combine(dir,Guid.NewGuid().ToString("N"));Directory.CreateDirectory(stage);
        string pending=Path.Combine(stage,"active.tmp");
        try{
            using(var stream=File.OpenRead(sdk)){
                if(Sum(stream)!=Digest)throw new IOException("Wrong SDK archive.");
                stream.Position=0;
                using(var zip=new ZipArchive(stream,ZipArchiveMode.Read)){
                    foreach(var part in plan.Items){
                        string backup=Path.Combine(dir,part.Name);
                        if(!File.Exists(backup))File.Copy(part.Path,backup);
                        if(Hash(backup)!=part.Before)throw new IOException("Original backup mismatch.");
                        if(!part.Change)continue;
                        string update=Path.Combine(stage,part.Name);
                        zip.GetEntry("bin/x64/"+part.Name).ExtractToFile(update);
                        if(Hash(update)!=part.After||!NvidiaFile.Trusted(update)||!Game.X64(update,true))
                            throw new IOException("NVIDIA production DLL verification failed.");
                    }
                }
            }
            File.WriteAllText(pending,label);
            Preflight(g);
            recheck();
            Lossless.CheckConflict(g);
            File.Move(pending,Marker(g));
            try{
                foreach(var part in plan.Items.Where(p=>p.Change))
                    Replace(g,part.Path,Path.Combine(stage,part.Name),part.Before,part.After);
                if(!g.VerifiedPlugins())throw new IOException("Update did not pass version and signature checks.");
            }catch{Restore(g);throw;}
        }finally{
            foreach(var part in plan.Items){var temp=Path.Combine(stage,part.Name);if(File.Exists(temp))File.Delete(temp);}
            if(File.Exists(pending))File.Delete(pending);
            Directory.Delete(stage);
        }
    }
    static Plan CheckBackup(Game g){
        g.Guard(true);
        if(!Active(g)||!SteamInstall.Regular(Marker(g))||new FileInfo(Marker(g)).Length>128)
            throw new IOException("No verified runtime backup marker.");
        Game.CheckPath(Backup(g));
        string marker=File.ReadAllText(Marker(g)).Trim();
        if(marker.StartsWith(Prefix,StringComparison.Ordinal))return Recovery(g,marker);
        if(marker!=Digest||!Layout(g))throw new IOException("Unrecognized legacy runtime backup.");
        foreach(var rule in Files(g)){
            string current=Hash(PathFor(g,rule));
            if(current!=rule[1]&&current!=rule[2])throw new IOException("Game update or manual change detected. Nothing restored.");
            if(Hash(Path.Combine(Backup(g),rule[0]))!=rule[1])throw new IOException("Original backup changed.");
        }
        return null;
    }
    public static void CheckRestore(Game g){CheckBackup(g);}
    public static void Restore(Game g){
        var plan=CheckBackup(g);
        if(plan!=null){
            string dir=Path.Combine(Backup(g),Prefix+plan.Id);
            foreach(var part in plan.Items.Reverse())
                if(Hash(part.Path)!=part.Before)Replace(g,part.Path,Path.Combine(dir,part.Name),part.After,part.Before);
        }else foreach(var rule in Files(g).Reverse()){
            string path=PathFor(g,rule);
            if(Hash(path)!=rule[1])Replace(g,path,Path.Combine(Backup(g),rule[0]),rule[2],rule[1]);
        }
        File.Delete(Marker(g));
    }
}
