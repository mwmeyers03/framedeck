using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

class Game {
    public string Name, Root, Dir, Exe, Plugin;
    public string Library,AppId,Reason="",Features="";
    public SteamInfo Info=new SteamInfo();
    public bool Deferred,Ready,Blocked,Incomplete,FoundFG,FoundSR;
    public int Rank { get { return Ready?0:Package.Managed(this)?1:FoundFG?2:FoundSR?3:Deferred?5:4; } }
    public override string ToString(){return Name+"    ·    "+(Package.Managed(this)?"Installed":Ready?"Mod candidate":Info.Mode)+(Deferred?"    ·    "+Library.Substring(0,2):"");}
    // Rendering EXE paths are curated separately from the inventory.
    public static readonly Dictionary<string,string> Reviewed=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase){
      {"Cyberpunk2077.exe","1091500"},{"witcher3.exe","292030"},{"HogwartsLegacy.exe","990080"},
      {"HorizonForbiddenWest.exe","2420110"},{"RiftApart.exe","1895880"},{"GoWR.exe","2322010"},
      {"Spider-Man2.exe","2651280"},{"ff7rebirth_.exe","2909400"},{"SandFall-Win64-Shipping.exe","1903340"},
      {"FMF2-Win64-Shipping.exe","2272250"},{"007FirstLight.exe","3768760"}
    };
    void Probe(){
        FoundFG=FoundSR=Incomplete=Blocked=false;
        if(Deferred||String.IsNullOrEmpty(Root)||!Directory.Exists(Root)){Incomplete=true;return;}
        CheckPath(Root);
        var todo=new Queue<string>();todo.Enqueue(Root);int visited=0;
        while(todo.Count!=0){
            if(++visited>8000){Incomplete=true;break;}
            string path=todo.Dequeue();
            try{
                foreach(var item in new DirectoryInfo(path).EnumerateFileSystemInfos()){
                    string file=item.FullName;
                    string n=Path.GetFileName(file).ToLowerInvariant();
                    if(n.Contains("easyanticheat")||n.Contains("easy_anti_cheat")||n.Contains("battleye")||n.Contains("anticheat")||n.Contains("anti-cheat")||n=="start_protected_game.exe"||n.StartsWith("beservice")||n.Contains("gameguard")||n=="vgk.sys"||n=="faceitclient.exe"||n=="equ8"||n=="xigncode"||n=="mhyprot2.sys")Blocked=true;
                    if(n=="nvngx_dlssg.dll")FoundFG=true;
                    if(n=="nvngx_dlss.dll")FoundSR=true;
                    if(n.StartsWith("framedeck-off-")||n.StartsWith(".framedeck-")||n=="dlssg_sm86")continue;
                    var flags=item.Attributes;
                    if((flags&FileAttributes.Directory)==0)continue;
                    if((flags&FileAttributes.ReparsePoint)!=0){Incomplete=true;continue;}
                    todo.Enqueue(file);
                }
            }catch(Exception){Incomplete=true;}
        }
    }
    public void Inspect(){
        Ready=false;
        if(Deferred){Features="Cached listing";Reason="This library is on "+Library.Substring(0,2)+". To check game files, select its steamapps\\common folder with Add library. No access to this drive yet.";return;}
        try{
            Probe();Features=(FoundSR?"DLSS SR  ":"")+(FoundFG?"DLSS FG":"");
            if(Features=="")Features=Incomplete?"Unverified":"No DLSS files seen";
            if(Package.Managed(this)){Reason=Blocked||Info.Protected||Info.Multiplayer||Info.NeedsNetwork?"Remove the mod before playing. Check detected protected or online features.":AppId=="3768760"?"Installed. Offline campaign only after initial online setup. Avoid online features. Check the log after playing.":"Managed install. Remove before changing multipliers or updating the game.";return;}
            Validate(false);Ready=true;
            Reason=AppId=="3768760"?"Offline campaign only after initial online setup. Avoid online features. Start with 2x.":"Single-player with offline metadata and native FG files. Start at 2x. Compatibility remains experimental.";
        }catch(Exception ex){Reason=ex.Message;}
    }
    public void Guard(bool remove){
        if(!remove)Probe();
        Validate(remove);
    }
    void Validate(bool remove){
        if(!remove){
            if(Deferred)throw new IOException("Load this library before installation.");
            if(Blocked||Info.Protected)throw new IOException("Anti-cheat detected. Mod installation blocked.");
            if(Info.NeedsNetwork||Info.Multiplayer)throw new IOException("Online or multiplayer features listed. No mod installation, even if a solo mode exists.");
            if(Incomplete)throw new IOException("Incomplete folder scan or linked directory. Mod installation blocked.");
            if(!FoundFG)throw new IOException(FoundSR?"Super Resolution only. Use the NVIDIA App guide.":"No native DLSS Frame Generation library found. This mod cannot add it.");
            if(!Info.Eligible)throw new IOException("No clear single-player and offline evidence in Steam. Use only official options.");
            string id;
            if(Exe==null||!Reviewed.TryGetValue(Path.GetFileName(Exe),out id)||id!=AppId||Info.Id!=id)throw new IOException("Frame Generation detected, but the game ID and render path need review. Mod installation blocked.");
        }

        Basic(remove);
    }
    static readonly string[] layouts = {
        @"Cyberpunk 2077|bin\x64\Cyberpunk2077.exe|bin\x64",
        @"The Witcher 3|bin\x64_dx12\witcher3.exe|bin\x64_dx12",
        @"Hogwarts Legacy|Phoenix\Binaries\Win64\HogwartsLegacy.exe|Engine\Plugins\Runtime\Nvidia\Streamline\Binaries\ThirdParty\Win64",
        @"Alan Wake 2|AlanWake2.exe|.",
        @"Horizon Forbidden West Complete Edition|HorizonForbiddenWest.exe|.",
        @"Ratchet & Clank - Rift Apart|RiftApart.exe|.",
        @"God of War Ragnarok|GoWR.exe|.",
        @"Marvel's Spider-Man 2|Spider-Man2.exe|.",
        @"FINAL FANTASY VII REBIRTH|End\Binaries\Win64\ff7rebirth_.exe|Engine\Plugins\StreamlineSubset\Binaries\ThirdParty\Win64",
        @"Expedition 33|Sandfall\Binaries\Win64\SandFall-Win64-Shipping.exe|Sandfall\Plugins\NVIDIA\StreamlineCore\Binaries\ThirdParty\Win64",
        @"Forgive Me Father 2|FMF2\Binaries\Win64\FMF2-Win64-Shipping.exe|FMF2\Plugins\Streamline\Binaries\ThirdParty\Win64",
        @"007 First Light|Retail\007FirstLight.exe|Retail"
    };
    public static IEnumerable<Game> Find(string library){
        foreach(string entry in layouts){
            string[] p=entry.Split('|');
            string root=Path.Combine(library,p[0]);
            string file=Path.Combine(root,p[1]);
            if(File.Exists(file)) yield return new Game{Name=p[0],Root=root,Exe=file,Dir=Path.GetDirectoryName(file),Plugin=Path.GetFullPath(Path.Combine(root,p[2]))};
        }
    }
    public string At(string f){return Path.Combine(Dir,f);}
    void Basic(bool remove){
        if(!File.Exists(Exe)) throw new IOException("Cannot find the rendering EXE. Rescan your library.");
        if(Dir.StartsWith(@"\\")||new DriveInfo(Path.GetPathRoot(Dir)).DriveType!=DriveType.Fixed)throw new IOException("Choose a local fixed disk.");
        CheckPath(Dir);
        if(Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Exe)).Length!=0) throw new IOException("Close the game completely first.");
        if(remove)return;
        CheckPath(Plugin);
        foreach(string f in new[]{"nvngx_dlssg.dll","sl.dlss_g.dll"})
            if(!File.Exists(Path.Combine(Plugin,f))) throw new IOException("Missing "+f+". Frame Generation support could not be verified.");
        foreach(string folder in new[]{Root,Dir,Plugin})
            foreach(string f in new[]{"EasyAntiCheat","EasyAntiCheat_EOS","BattlEye","start_protected_game.exe","BEService.exe","EasyAntiCheat_EOS_Setup.exe","GameGuard","EAAntiCheat.GameServiceLauncher.exe"})
                if(Exists(Path.Combine(folder,f)))throw new IOException("Anti-cheat marker found. Use the official NVIDIA option only.");
        foreach(string f in new[]{"version.dll","winmm.dll","dbghelp.dll","dinput8.dll","dxgi.dll","d3d12.dll","dsound.dll","dwmapi.dll","winhttp.dll","OptiScaler.ini","dlssg_sm86","dlssg_sm86.ini","ue4ss"})
            if(Exists(At(f)))throw new IOException("Existing "+f+" detected. Leave this setup intact and use the official route.");
        if(Directory.GetFiles(Dir,"*.asi").Length>0)throw new IOException("Existing ASI mod detected. Use the official route.");
    }
    public static bool Exists(string s){return File.Exists(s)||Directory.Exists(s);}
    public static void CheckPath(string dir){
        for(var d=new DirectoryInfo(dir);d!=null;d=d.Parent)
            if((d.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("Links and junctions are unsupported.");
    }
}
static class Package {
    public const string ZipName="dlssg-release-0.4.2-x64.zip";
    const string Fingerprint="492BBD0C8429AF27CF74DABCD51F733C56993D0E2CCF176C503C19EF090B2133";
    const string LoaderHash="8363E97250F1F4345CBF3E75344A5508262C9BBAFEA5AD7A7F0E2ED97742369A";
    const string Data="dlssg_sm86",Ini="dlssg_sm86.ini",Loader="version.dll",Stamp=@"dlssg_sm86\framedeck.txt";
    static readonly string[] payload={"backend/sm86_backend.dll","kernels/fg_kernels.dll","runtime/nvngx_dlssg.dll","xefg/xefg_kernels.dll","sr/nvngx_dlss.dll","sr/sr_kernels.dll"};
    static string Hash(Stream s){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(s)).Replace("-","");}
    static string Hash(string p){using(var s=File.OpenRead(p))return Hash(s);}
    public static bool Managed(Game g){return g!=null&&g.Dir!=null&&!g.Deferred&&File.Exists(g.At(Stamp))&&File.Exists(g.At(Loader));}
    static void Save(string p,string content){using(var f=new FileStream(p,FileMode.CreateNew))using(var w=new StreamWriter(f,Encoding.ASCII))w.Write(content);}
    public static void Install(Game g,string zip,int factor){
        g.Guard(false);
        if(factor<2||factor>4)throw new ArgumentException("Select 2x, 3x or 4x.");
        using(var stream=File.OpenRead(zip)){
            if(Hash(stream)!=Fingerprint)throw new IOException("ZIP mismatch. Only the original 0.4.2 x64 release is accepted.");
            stream.Position=0;
            using(var archive=new ZipArchive(stream,ZipArchiveMode.Read)){
                string stage=g.At(".framedeck-"+Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(stage);
                try {
                    foreach(string key in payload.Select(s=>Data+"/"+s).Concat(new[]{Loader})){
                        var entry=archive.GetEntry(key);
                        if(entry==null)throw new IOException("Incomplete package.");
                        string dest=Path.Combine(stage,key.Replace('/','\\'));
                        Directory.CreateDirectory(Path.GetDirectoryName(dest));
                        using(var input=entry.Open())using(var output=new FileStream(dest,FileMode.CreateNew))input.CopyTo(output);
                        using(var check=entry.Open())if(Hash(check)!=Hash(dest))throw new IOException("Copy verification failed.");
                    }
                    Save(Path.Combine(stage,Ini),"[General]\r\nEnabled=1\r\n[FrameGeneration]\r\nEngine=DLSS\r\nMaxGeneratedFrames="+(factor-1)+"\r\n[DLSSG]\r\nOptimized=1\r\nPreset=A\r\n[Logging]\r\nLevel=2\r\nDirectory=dlssg_sm86\\logs\r\n[Runtime]\r\nMode=Bundled\r\n[SuperResolution]\r\nMode=Off\r\n");
                    Save(Path.Combine(stage,Stamp),Fingerprint+" "+factor+"x");
                    g.Guard(false);
                    MoveSet(stage,g.Dir,false);
                } finally {
                    // Only the newly created staging directory, with fixed file names.
                    if(Directory.Exists(stage))Directory.Delete(stage,true);
                }
            }
        }
    }
    // Put the loader in last and take it out first. Move never replaces another file.
    static void MoveSet(string src,string dst,bool removing){
        var names=new[]{Data,Ini,Loader};
        if(removing)Array.Reverse(names);
        var done=new Stack<string>();
        try{
            foreach(var n in names){
                var a=Path.Combine(src,n);var b=Path.Combine(dst,n);
                if(n==Data)Directory.Move(a,b);else File.Move(a,b);
                done.Push(n);
            }
        } catch {
            foreach(string n in done){
                var a=Path.Combine(dst,n);var b=Path.Combine(src,n);
                if(n==Data)Directory.Move(a,b);else File.Move(a,b);
            }
            throw;
        }
    }
    public static string Remove(Game g){
        g.Guard(true);
        Game.CheckPath(g.At(Data));
        if(!Managed(g)||Hash(g.At(Loader))!=LoaderHash||!File.Exists(g.At(Ini))||
           !new[]{"2x","3x","4x"}.Any(f=>File.ReadAllText(g.At(Stamp))==Fingerprint+" "+f))
           throw new IOException("The managed files are incomplete or the loader changed. Left untouched.");
        string backup=g.At("FrameDeck-off-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,5));
        Directory.CreateDirectory(backup);
        MoveSet(g.Dir,backup,true);
        return backup;
    }
}

class Deck : Form {
    static Color Ink=Color.FromArgb(16,21,29),PanelColor=Color.FromArgb(28,36,48),Mint=Color.FromArgb(140,246,192),Dim=Color.FromArgb(187,200,218),Gold=Color.FromArgb(255,201,120);
    ComboBox games,factor;
    Label state,folder,package;
    Button apply;
    TextBox search; Label summary; List<Game> library=new List<Game>(); string extra;
    string zip=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads",Package.ZipName);
    public static string DefaultRoot(){
        string steam=null;
        try {steam=Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam","SteamPath",null) as string;}
        catch(System.Security.SecurityException){}catch(UnauthorizedAccessException){}
        if(String.IsNullOrEmpty(steam))steam=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),"Steam");
        return Path.GetFullPath(Path.Combine(steam,"steamapps","common"));
    }
    T Add<T>(T c,int x,int y,int w,int h) where T:Control{
        c.SetBounds(x,y,w,h);Controls.Add(c);c.BringToFront();return c;
    }
    Label Line(string s,int x,int y,int w,int h,float size,Color color,bool bold=false){
        return Add(new Label{Text=s,Font=new Font("Segoe UI",size,bold?FontStyle.Bold:FontStyle.Regular),ForeColor=color,BackColor=BackColor,AutoEllipsis=true,UseMnemonic=false},x,y,w,h);
    }
    Button ActionButton(string s,int x,int y,int w,EventHandler click,bool main=false){
        var b=Add(new Button{Text=s,BackColor=main?Mint:PanelColor,ForeColor=main?Ink:Color.White,FlatStyle=FlatStyle.Flat,Cursor=Cursors.Hand,Font=new Font("Segoe UI",10,FontStyle.Bold)},x,y,w,40);
        b.FlatAppearance.BorderSize=0;b.Click+=click;return b;
    }
    ComboBox Drop(int x,int y,int w){
        return Add(new ComboBox{BackColor=PanelColor,ForeColor=Color.White,DropDownStyle=ComboBoxStyle.DropDownList,FlatStyle=FlatStyle.Flat,Font=new Font("Segoe UI",12)},x,y,w,34);
    }
    public Deck(){
        Text="FrameDeck   /   RTX 30 series";
        Font=new Font("Segoe UI",10); BackColor=Ink;ForeColor=Color.White;
        FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;
        StartPosition=FormStartPosition.CenterScreen;ClientSize=new Size(704,710);
        AutoScroll=true;
        Line("FrameDeck",28,15,405,52,26,Color.White,true);
        Line("RTX 30   /   WINDOWS",487,31,192,28,11,Mint,true);
        Line("01    DLSS 4  /  Super Resolution",32,85,445,28,15,Mint,true);
        ActionButton("Open NVIDIA App",492,83,178,OpenNvidia);
        Line("In Graphics → Program Settings, choose your game. Under DLSS Override – Model Presets, choose Super Resolution → K if offered. Apply, restart the game and select DLSS Quality. This route works without the ZIP.",33,130,638,78,10.5f,Dim);
        Line("02    Library  /  Frame Generation",32,219,630,35,15,Gold,true);
        summary=Line("Reading local Steam library…",33,260,640,26,10,Dim);
        search=Add(new TextBox{Font=new Font("Segoe UI",11),AccessibleName="Filter by game or mode"},117,291,383,30);
        Line("Search",33,294,78,26,10.5f,Dim,true);
        ActionButton("Add library",514,284,156,Browse);
        games=Drop(33,338,469);games.AccessibleName="Game";games.DropDownWidth=580;games.MaxDropDownItems=15;
        factor=Drop(514,338,156);factor.AccessibleName="Frame multiplier";
        factor.Items.AddRange(new object[]{"2x","3x","4x"});factor.SelectedIndex=0;
        folder=Line("",33,380,635,66,9.5f,Dim);
        state=Line("",33,452,634,68,10.5f,Mint,true);
        package=Line("",33,521,477,44,10,Color.White);
        ActionButton("Choose ZIP",514,516,156,Pick);
        Line("Offline single-player only. Detection can miss online services and anti-cheat. Never use the mod in a protected game or an online session.",33,574,640,46,10,Gold);
        apply=ActionButton("Install 2x",33,638,230,Apply,true);apply.Enabled=false;
        ActionButton("Rescan",279,638,185,delegate { Scan(extra); });
        ActionButton("Read mod log",477,638,193,Log);
        factor.SelectedIndexChanged+=delegate{RefreshState();};
        search.TextChanged+=delegate{Filter();};
        games.SelectedIndexChanged+=delegate{RefreshState();};
        Shown+=delegate{Scan(null);};
    }
    bool busy;
    void Scan(string chosen){
        if(busy)return;
        busy=true;apply.Enabled=false;extra=chosen;
        var selected=games.SelectedItem as Game;
        summary.Text="Reading local game metadata and checking installed files…";
        var worker=new System.ComponentModel.BackgroundWorker();
        worker.DoWork+=delegate(object o,System.ComponentModel.DoWorkEventArgs a){a.Result=Catalog.Read(DefaultRoot(),chosen);};
        worker.RunWorkerCompleted+=delegate(object o,System.ComponentModel.RunWorkerCompletedEventArgs a){
            if(IsDisposed)return;busy=false;
            if(a.Error!=null){library.Clear();Filter();state.Text=a.Error.Message;return;}
            library=(List<Game>)a.Result;Filter();
            if(selected!=null)foreach(Game game in games.Items)if(game.AppId==selected.AppId&&game.Name==selected.Name){games.SelectedItem=game;break;}
        };
        worker.RunWorkerAsync();
    }
    void Filter(){
        games.BeginUpdate();games.Items.Clear();
        foreach(Game g in library)if((g.ToString()+" "+g.Info.Mode+" "+g.Features+" "+g.AppId).IndexOf(search.Text.Trim(),StringComparison.OrdinalIgnoreCase)>=0)games.Items.Add(g);
        if(games.Items.Count>0)games.SelectedIndex=0;
        games.EndUpdate();
        if(!busy)summary.Text=games.Items.Count+" of "+library.Count+" listed    /    "+library.Count(g=>g.Ready)+" mod candidates    /    "+library.Count(g=>g.Deferred)+" cached on other drives";
        RefreshState();
    }
    void Browse(object sender,EventArgs e){
        if(busy)return;
        using(var d=new FolderBrowserDialog{Description=@"Choose a Steam library, steamapps\common or another folder containing game folders. Only choose healthy drives.",ShowNewFolderButton=false})
            if(d.ShowDialog()==DialogResult.OK){search.Clear();Scan(d.SelectedPath);}
    }
    void Pick(object sender,EventArgs e){
        using(var d=new OpenFileDialog{Filter="Mod archive (*.zip)|*.zip",Title="Select "+Package.ZipName})
            if(d.ShowDialog()==DialogResult.OK){zip=d.FileName;RefreshState();}
    }

    void OpenNvidia(object sender,EventArgs e){
        string file=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),@"NVIDIA Corporation\NVIDIA App\CEF\NVIDIA App.exe");
        try{if(!File.Exists(file))throw new IOException(); Process.Start(file);}
        catch{MessageBox.Show("Open NVIDIA App from the Start menu, then select Graphics.","FrameDeck");}
    }
    void RefreshState(){
        Game g=games.SelectedItem as Game;
        package.Text=File.Exists(zip)?Path.GetFileName(zip)+"\nSHA-256 checked before any install.":"Missing ZIP. Choose "+Package.ZipName;
        bool managed=g!=null&&Package.Managed(g);
        folder.Text=g==null?"Search by title, Steam ID or mode. Clear the search to see all games.":g.Info.Mode+"    /    "+g.Features+"    /    "+(g.AppId==null?"Local folder":"Steam "+g.AppId)+"\n"+(g.Exe??g.Root??g.Library);
        apply.Text=managed?"Remove mod":"Install "+factor.Text+" mod";
        state.ForeColor=managed||g!=null&&g.Ready?Mint:Gold;
        apply.Enabled=!busy&&g!=null&&(managed||g.Ready&&File.Exists(zip));
        factor.Enabled=g!=null&&g.Ready&&!managed;
        state.Text=g==null?"No selection. Try Add library or Rescan.":g.Reason;
    }

    void Apply(object sender,EventArgs e){
        var g=games.SelectedItem as Game;
        if(g==null)return;
        bool remove=Package.Managed(g);
        if(!remove&&!g.Ready)return;
        string question=remove?"Move FrameDeck's files, settings and logs to a dated backup beside the game?":("Install the unofficial "+factor.Text+" mod? Offline single-player only.\nThird-party code can crash, add input lag or conflict with updates. Never use online or with anti-cheat. Make sure you trust the ZIP and have permission to mod this game.\n\n"+zip+"\n\nAdds version.dll, dlssg_sm86.ini and dlssg_sm86 next to the rendering EXE. The hash checks identity only. This mod is not endorsed by NVIDIA.");
        if(MessageBox.Show(this,question+"\n\n"+g.Exe,"FrameDeck · "+g.Name,MessageBoxButtons.OKCancel,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.OK)return;
        try{
            UseWaitCursor=true;
            if(remove)MessageBox.Show("Removed from the active game folder. Backup saved in\n"+Package.Remove(g),"FrameDeck");
            else{Package.Install(g,zip,factor.SelectedIndex+2);MessageBox.Show("Files installed. Start the game normally with DX12. Enable Frame Generation in graphics settings. If unavailable, remove the mod here.","FrameDeck");}
        }catch(Exception ex){MessageBox.Show(ex.Message,"FrameDeck · Operation stopped");}
        finally{UseWaitCursor=false;g.Inspect();RefreshState();}
    }
    void Log(object sender,EventArgs e){
        var g=games.SelectedItem as Game;
        if(!Package.Managed(g))return;
        try{
            string log=g.At(@"dlssg_sm86\logs\dlssg_sm86.log");
            if(!Package.Managed(g)||!File.Exists(log))throw new IOException("No active mod log yet. Play once, turn on Frame Generation, then exit.");
            Game.CheckPath(Path.GetDirectoryName(log));
            var lines=File.ReadLines(log).Where(l=>l.IndexOf(Path.GetFileName(g.Exe),StringComparison.OrdinalIgnoreCase)>=0).ToList();
            string status=lines.Any(l=>l.Contains("runtime_redirect"))?"The game has loaded the mod runtime. This alone cannot confirm generated frames.":"No runtime redirect found for this EXE. If the option is missing, remove the mod.";
            var errors=lines.LastOrDefault(l=>l.Contains("unavailable")||l.Contains("unsupported")||l.Contains("configuration_invalid")||l.Contains("refused"));
            MessageBox.Show(status+(errors==null?"":"\n\nLast matching warning\n"+errors.Substring(0,Math.Min(460,errors.Length))),"FrameDeck · Log history");
        }catch(Exception ex){MessageBox.Show(ex.Message,"FrameDeck · Log");}
    }
    [STAThread] public static void Main(){
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);Application.Run(new Deck());
    }
}
