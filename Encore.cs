using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Drawing;
using System.Globalization;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Windows.Forms;

static class Encore {
    public const string ZipName="RTX-Encore-v2.7.0.zip";
    public const string Release="https://github.com/SilyNoMeta/rtx-encore/releases/tag/v2.7.0";
    const string Archive="299B898CFD699C1040F2CA90AE194D5827A6479D6EE1E9F1EE5B6A002ACE67C8";
    const string Payload="A057C195AAD08059DCD5CF94938BD67945045B01861728FCA8D9963329A9B2BE";
    const string Marker="FrameDeck-Encore.txt",Config="rtx-encore.jsonc",Loader="version.dll",Logs="rtx-encore-logs";
    const string Asi="rtx-encore.asi",AsiHash="D20715D29E74391B7B42C55317B8AD82363CB0DAFEFC97922265B4AC96E021E9";
    // Side-by-side installation requires a separate explicit choice. Never replace a loader.
    public static bool KnownLayout(Game g){
        if(g==null||g.Deferred||g.Dir==null||!g.Info.Eligible||g.Blocked||g.Incomplete||
            (g.AppId!="1903340"&&g.AppId!="2909400")||!Candidate(g))return false;
        try{
            Require(g.At("dwmapi.dll"));Game.CheckPath(g.At("ue4ss"));
            if(FileVersionInfo.GetVersionInfo(g.At("dwmapi.dll")).FileDescription!="UE4SS Injection Proxy")return false;
            if(Game.Exists(g.At("version.dll"))||Game.Exists(g.At(Asi))||Game.Exists(g.At(Marker)))return false;
            var plugins=Directory.GetFiles(g.Dir,"*.asi");
            if(g.AppId=="2909400")return plugins.Length==0&&!Game.Exists(g.At("dsound.dll"));
            Require(g.At("dsound.dll"));Require(g.At("ClairObscurFix.asi"));
            return plugins.Length==1&&FileVersionInfo.GetVersionInfo(g.At("dsound.dll")).FileDescription=="Ultimate ASI Loader";
        }catch{return false;}
    }
    const string Settings=@"{
  ""frameGeneration"": {
    ""mode"": ""dynamic"",
    ""dynamicTargetFrameRate"": 0,
    ""dynamicExperimental56"": false,
    ""flipMeteringBypass"": ""auto""
  },
  ""overlay"": {
    ""showOverlay"": true,
    ""overlayShowSourceFps"": true,
    ""overlayShowFps"": true,
    ""overlayShowFramePacing"": true
  },
  ""diagnostics"": {
    ""logPerformance"": true,
    ""logFilesKept"": 3,
    ""crashDetails"": false
  }
}";
    public static string DefaultZip(){
        string local=Path.Combine(Application.StartupPath,ZipName);
        return File.Exists(local)?local:Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads",ZipName);
    }
    static string Hash(Stream stream){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","");}
    static void Require(string file){
        Game.CheckPath(Path.GetDirectoryName(file));
        if(!File.Exists(file)||(File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)throw new IOException("Missing or linked "+Path.GetFileName(file));
    }
    public static void CheckZip(string zip){
        using(var stream=File.OpenRead(zip))if(Hash(stream)!=Archive)throw new IOException("Expected the original "+ZipName+" from the project release.");
    }
    public static bool Managed(Game g){return g!=null&&!g.Deferred&&g.Dir!=null&&File.Exists(g.At(Marker));}
    public static bool Candidate(Game g){
        if(g==null||g.Plugin==null||g.Deferred)return false;
        try{
            var sl=FileVersionInfo.GetVersionInfo(Path.Combine(g.Plugin,"sl.dlss_g.dll"));
            var fg=FileVersionInfo.GetVersionInfo(Path.Combine(g.Plugin,"nvngx_dlssg.dll"));
            return sl.FileMajorPart==2&&sl.FileMinorPart>=7&&fg.FileMajorPart==310;
        }catch{return false;}
    }
    public static string DynamicReason(Game g){
        if(g==null)return "";
        if(g.Deferred)return "Drive excluded. Compatibility unchecked.";
        if(g.Blocked||g.Info.Protected)return "Protected title. No in-game mod.";
        if(g.HasEncore)return "Encore installed.";
        if(!g.FoundFG)return "No native DLSS-G pair. Use LSFG Adaptive.";
        if(g.Plugin==null)return "No reviewed offline render path. Use external scaling only where permitted.";
        try{
            var sl=FileVersionInfo.GetVersionInfo(Path.Combine(g.Plugin,"sl.dlss_g.dll"));
            var fg=FileVersionInfo.GetVersionInfo(Path.Combine(g.Plugin,"nvngx_dlssg.dll"));
            return "Streamline "+sl.FileMajorPart+"."+sl.FileMinorPart+"."+sl.FileBuildPart+"  /  DLSS-G "+fg.FileMajorPart+"."+fg.FileMinorPart+"."+fg.FileBuildPart+"  •  "+
                (!Candidate(g)?"Outside the Dynamic range. Use LSFG Adaptive.":KnownLayout(g)?"Existing loaders. Side-by-side is experimental.":"Dynamic candidate. Verify in game.");
        }catch{return "Cannot verify plugin versions.";}
    }
    static string[] Files(bool asi){return new[]{Marker,Config,asi?Asi:Loader};}
    static bool IsAsi(Game g){
        Require(g.At(Marker));
        if(new FileInfo(g.At(Marker)).Length>256)throw new IOException("Unrecognized Encore marker.");
        return File.ReadLines(g.At(Marker)).FirstOrDefault()==AsiHash;
    }
    // Each move is same-volume and refuses replacement. Undeploy the loader first and deploy it last.
    static void Transfer(string from,string to,bool disable,bool asi){
        var files=Files(asi).AsEnumerable();
        if(disable){
            files=files.Reverse();
            if(Directory.Exists(Path.Combine(from,Logs)))files=files.Concat(new[]{Logs});
        }
        var moved=new Stack<string>();
        try{
            foreach(var n in files){
                Move(from,to,n);moved.Push(n);
            }
        }catch{
            while(moved.Count!=0)Move(to,from,moved.Pop());
            throw;
        }
    }
    static void Move(string from,string to,string n){
        var a=Path.Combine(from,n);var b=Path.Combine(to,n);
        if(n==Logs)Directory.Move(a,b);else File.Move(a,b);
    }
    public static string Verify(Game g){
        bool asi=IsAsi(g);
        foreach(string n in Files(asi))Require(g.At(n));
        if(new FileInfo(g.At(Marker)).Length>256)throw new IOException("Unrecognized Encore marker.");
        string[] lines=File.ReadAllLines(g.At(Marker));
        if(lines.Length!=2||lines[0]!=(asi?AsiHash:Payload)||!(lines[1]=="none"||Regex.IsMatch(lines[1],@"^FrameDeck-off-\d{8}-\d{6}-[0-9a-f]{5}$")))
            throw new IOException("Invalid Encore backup marker.");
        using(var s=File.OpenRead(g.At(asi?Asi:Loader)))if(Hash(s)!=(asi?AsiHash:Payload))throw new IOException("Encore loader changed. Review files manually.");
        return lines[1]=="none"?null:g.At(lines[1]);
    }
    public static string Install(Game g,string zip,bool coexist=false){
        bool asi=coexist&&g.AppId=="1903340";
        string hash=asi?AsiHash:Payload;
        bool prior=Package.Managed(g);
        if(prior&&coexist)throw new IOException("Cannot combine managed loaders.");
        g.Guard(false,prior,coexist);
        Lossless.CheckConflict(g);
        if(!Candidate(g))throw new IOException("Needs a newer native Streamline and DLSS-G pair. Use LSFG Adaptive.");
        foreach(string n in new[]{Marker,Config,Logs,"rtx-encore.dll","RTX-Unlocker.json","RTX-Unlocker.jsonc","DLSSG-Transfusion.json"})
            if(Game.Exists(g.At(n)))throw new IOException("Existing "+n+" detected. Leave this setup intact.");
        if(prior&&Package.Verify(g)<=0)throw new IOException("Restore the benchmark first.");
        string stage=g.At(".framedeck-"+Guid.NewGuid().ToString("N")),backup=null;
        Directory.CreateDirectory(stage);
        try{
            string dll=Path.Combine(stage,asi?Asi:Loader);
            using(var stream=File.OpenRead(zip)){
                if(Hash(stream)!=Archive)throw new IOException("Archive hash mismatch. Select "+ZipName);
                stream.Position=0;
                using(var z=new ZipArchive(stream,ZipArchiveMode.Read)){
                    using(var input=z.GetEntry(asi?"alternative-proxies/rtx-encore.asi":"rtx-encore.dll").Open())
                    using(var output=new FileStream(dll,FileMode.CreateNew))input.CopyTo(output);
                }
            }
            using(var s=File.OpenRead(dll))if(Hash(s)!=hash)throw new IOException("Incorrect Encore payload.");
            File.WriteAllText(Path.Combine(stage,Config),Settings);
            if(prior){
                if(Package.Verify(g)!=g.Current)throw new IOException("SM86 changed. Rescan.");
                backup=Package.Remove(g);
            }
            File.WriteAllLines(Path.Combine(stage,Marker),new[]{hash,backup==null?"none":Path.GetFileName(backup)});
            g.Guard(false,false,coexist);
            Lossless.CheckConflict(g);
            Transfer(stage,g.Dir,false,asi);
            try{
                if(Verify(g)!=backup||File.ReadAllText(g.At(Config))!=Settings)throw new IOException("Encore verification failed.");
            }catch{Transfer(g.Dir,stage,true,asi);throw;}
            return backup;
        }catch{
            if(backup!=null)Package.Restore(g,backup);
            throw;
        }finally{
            foreach(string n in Files(asi)){
                string file=Path.Combine(stage,n);
                if(File.Exists(file))File.Delete(file);
            }
            if(!Directory.EnumerateFileSystemEntries(stage).Any())Directory.Delete(stage);
        }
    }
    public static string Remove(Game g,bool restore){
        g.Guard(true);
        var prior=Verify(g);
        if(restore){
            if(prior==null)throw new IOException("No SM86 backup.");
            Lossless.CheckConflict(g);
            Package.CheckBackup(g,prior);
        }
        if(Directory.Exists(g.At(Logs)))Game.CheckPath(g.At(Logs));
        string backup=g.At("FrameDeck-off-Encore-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(backup);
        bool asi=IsAsi(g);
        Transfer(g.Dir,backup,true,asi);
        if(restore){
            try{Package.Restore(g,prior);}
            catch{
                if(Directory.Exists(Path.Combine(backup,Logs)))Move(backup,g.Dir,Logs);
                Transfer(backup,g.Dir,false,asi);throw;
            }
        }
        return backup;
    }
    public static string Mode(Game g){
        Require(g.At(Config));
        if(new FileInfo(g.At(Config)).Length>1048576)return "Check settings in game.";
        string input=Regex.Replace(File.ReadAllText(g.At(Config)),@"(?m)//.*$","");
        var part=Regex.Match(input,"\"frameGeneration\"\\s*:\\s*\\{([^{}]*)\\}").Groups[1].Value;
        var mode=Regex.Match(part,"\"mode\"\\s*:\\s*\"(dynamic|fixed|game)\"").Groups[1].Value;
        var target=Regex.Match(part,"\"dynamicTargetFrameRate\"\\s*:\\s*(\\d+)").Groups[1].Value;
        if(mode=="dynamic")return "Dynamic   /   "+(target=="0"?"Monitor refresh":target==""?"Check target":target+" FPS");
        return mode==""?"Check settings in game":"Mode   /   "+mode;
    }
    public static string Analyze(Game g){
        string dir=g.At(Logs);
        if(!Directory.Exists(dir))return "No Encore session yet. Play an offline scene with DLSS FG on, then refresh.";
        Game.CheckPath(dir);
        var file=new DirectoryInfo(dir).GetFiles("*perf*.csv").OrderByDescending(f=>f.LastWriteTimeUtc).FirstOrDefault();
        if(file==null)return "No performance CSV found. Check Log performance in Encore.";
        Require(file.FullName);
        using(var stream=new FileStream(file.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
            if(stream.Length>8*1024*1024)stream.Seek(-8*1024*1024,SeekOrigin.End);
            using(var reader=new StreamReader(stream)){
                if(stream.Position!=0)reader.ReadLine();
                return file.LastWriteTime.ToString("g")+"   /   "+AnalyzeRows(reader);
            }
        }
    }
    public static string AnalyzeRows(TextReader reader){
        var queue=new Queue<Tuple<double,int>>();double duration=0;
        int previous=-1;string line;
        while((line=reader.ReadLine())!=null){
            var f=line.Split(',');int frame,m;double dt;
            if(f.Length<6||f[0]=="FrameIndex")continue;
            if(!int.TryParse(f[0],out frame)||!double.TryParse(f[2],NumberStyles.Float,CultureInfo.InvariantCulture,out dt)||
               !int.TryParse(f[3],out m)||m<1||m>6||!(dt>0&&dt<=2000)||f[5]!="dlssg-getstate"){
                queue.Clear();duration=0;previous=-1;continue;
            }
            if(previous>=0&&frame!=previous+1){queue.Clear();duration=0;}
            previous=frame;
            queue.Enqueue(Tuple.Create(dt,m));duration+=dt;
            while(duration>30000&&queue.Count>1){duration-=queue.Dequeue().Item1;}
        }
        if(duration<29500||queue.Count<300)return "Need 30 continuous seconds of supported DLSS-G timing. Refresh during gameplay.";
        var t=TrialResult.Measure(queue.Select(x=>x.Item1).ToList(),1,60,"","");
        var seen=queue.GroupBy(x=>x.Item2).Where(x=>x.Count()>=queue.Count*.03).OrderBy(x=>x.Key).Select(x=>x.Key+"x").ToArray();
        return "Last 30 s of timing\nLogged cadence "+t.Render.ToString("F1")+" FPS     /     1% low "+t.Low.ToString("F1")+"     /     P99 "+t.Tail.ToString("F1")+" ms\n"+
            "Observed "+String.Join(", ",seen)+"    •    "+(seen.Length>1?"Multiplier varied":"No sustained change")+"\n"+
            (t.Low<35?"Try DLSS Balanced or lower ray tracing and retest.":"Check the overlay for source and output FPS before changing quality.");
    }
}
class EncoreReport:Form {
    public EncoreReport(Game game){
        Text="FrameDeck   /   Encore benchmark";ClientSize=new Size(690,432);
        StartPosition=FormStartPosition.CenterParent;BackColor=Color.FromArgb(16,21,29);ForeColor=Color.White;
        Font=new Font("Segoe UI",11);FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;AutoScroll=true;
        var title=new Label{Text=game.Name,Left=24,Top=20,Width=640,Height=44,AutoEllipsis=true,Font=new Font("Segoe UI",18,FontStyle.Bold)};
        var profile=new Label{Left=25,Top=72,Width=640,Height=30,ForeColor=Color.FromArgb(140,246,192)};
        var help=new Label{Left=25,Top=109,Width=640,Height=99,Text="Play a repeatable scene offline in DX12 with DLSS Frame Generation on. Press Insert → Frame rate to verify Dynamic. Refresh here during play after 30 seconds. The CSV shows timing and multiplier changes. It cannot establish displayed FPS or input latency."};
        var result=new Label{Left=25,Top=218,Width=640,Height=139,ForeColor=Color.FromArgb(255,209,134)};
        var refresh=new Button{Text="Refresh results",Left=25,Top=365,Width=198,Height=42,BackColor=profile.ForeColor,ForeColor=BackColor,FlatStyle=FlatStyle.Flat};
        Controls.AddRange(new Control[]{title,profile,help,result,refresh});
        EventHandler read=delegate{try{profile.Text=Encore.Mode(game);result.Text=Encore.Analyze(game);}catch(Exception ex){result.Text=ex.Message;}};
        refresh.Click+=read;read(null,EventArgs.Empty);
    }
}
