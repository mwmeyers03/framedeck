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

class Deck : Form {
    static Color Ink=Color.FromArgb(16,21,29),PanelColor=Color.FromArgb(28,36,48),Mint=Color.FromArgb(140,246,192),Dim=Color.FromArgb(187,200,218),Gold=Color.FromArgb(255,201,120);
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
        return Add(new ComboBox{BackColor=Color.White,ForeColor=Ink,DropDownStyle=ComboBoxStyle.DropDownList,FlatStyle=FlatStyle.Flat,Font=new Font("Segoe UI",12)},x,y,w,34);
    }
    List<Game> games=new List<Game>();
    List<string> drives=new List<string>(),extra=new List<string>();
    ListBox list;
    ComboBox filter,factor;
    TextBox search;
    Label count,title,details,reason,activity,setting,location,notice;
    Button primary,undo,remove,choose,open,scan,add,volumes;
    bool busy,rendering;
    readonly string prefs=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"FrameDeck","exclude.txt");
    Game Selected {get{return list.SelectedItem as Game;}}
    string Home {get{return Path.GetDirectoryName(prefs);}}
    Button automatic;
    void UpdateAuto(){
        automatic.Text=AutoInstall.Read(Home)==null?"Auto 2x  ·  Off":"Auto 2x  ·  On";
        automatic.ForeColor=AutoInstall.Read(Home)==null?Color.White:Mint;
    }
    bool SetAuto(bool enable){
        if(!enable){AutoInstall.Save(Home,null);UpdateAuto();return true;}
        if(!File.Exists(zip))Pick(null,EventArgs.Empty);
        if(!File.Exists(zip))return false;
        string note="Automatically install the unofficial 2x mod on each eligible game when you launch FrameDeck or scan selected drives?\n\n"+zip+"\n\nOnly proceed if you trust this archive and have permission to mod the games. Third-party code can crash or add lag. Use offline, never with anti-cheat. Existing setups are skipped. New eligible games will be included without another prompt.";
        if(MessageBox.Show(this,note,"Enable automatic installation",MessageBoxButtons.OKCancel,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.OK)return false;
        AutoInstall.Save(Home,zip);UpdateAuto();return true;
    }
    void ToggleAuto(object sender,EventArgs e){
        if(busy)return;
        try{
            bool enable=AutoInstall.Read(Home)==null;
            if(!SetAuto(enable))return;
            if(enable)Scan();else notice.Text="Automatic installation off. Existing game files are unchanged.";
        }catch(Exception ex){MessageBox.Show(this,ex.Message,"Automatic installation");}
    }


    public Deck(){
        Text="FrameDeck   /   Library   •   v3";
        Font=new Font("Segoe UI",10); BackColor=Ink;ForeColor=Color.White;
        FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;AutoScroll=true;
        StartPosition=FormStartPosition.CenterScreen;ClientSize=new Size(1010,680);
        Line("FrameDeck",24,13,385,53,26,Color.White,true);
        automatic=ActionButton("Auto 2x",375,22,167,ToggleAuto);
        zip=AutoInstall.Read(Home)??zip;UpdateAuto();
        FormClosing+=delegate(object sender,FormClosingEventArgs e){if(busy&&e.CloseReason==CloseReason.UserClosing){e.Cancel=true;notice.Text="Wait for the scan to finish before closing.";}};
        volumes=ActionButton("Drives",554,22,118,delegate{ChooseDrives();});
        add=ActionButton("Add library",684,22,148,Browse);
        scan=ActionButton("Rescan",844,22,140,delegate{Scan();});
        count=Line("Select local drives to get started.",28,72,947,27,10.5f,Dim);
        Line("SEARCH LIBRARY",28,117,205,26,10,Mint,true);
        Line("FILTER",270,117,155,26,10,Mint,true);
        Line("GAME DETAILS",490,117,305,26,10,Mint,true);
        search=Add(new TextBox{AccessibleName="Search library",Font=new Font("Segoe UI",12)},28,150,230,32);
        filter=Drop(270,150,183);filter.AccessibleName="Filter library";
        filter.Items.AddRange(new object[]{"All games","Installed","Can install","DLSS detected","Blocked","Cached only"});
        filter.SelectedIndex=0;
        list=Add(new ListBox{AccessibleName="Games",BackColor=PanelColor,BorderStyle=BorderStyle.None,DrawMode=DrawMode.OwnerDrawFixed,ItemHeight=55,IntegralHeight=false},28,193,425,385);
        list.DrawItem+=DrawGame;
        Line("Ctrl+F  Search     •     Esc  Clear     •     F5  Rescan",28,591,425,24,9.5f,Dim);
        notice=Line("",28,619,425,50,9.5f,Gold);
        title=Line("Game library",490,144,490,66,17,Color.White,true);
        details=Line("",490,214,491,45,10.5f,Mint,true);
        reason=Line("",490,265,491,67,10.5f,Color.White);
        activity=Line("",490,336,491,60,10,Dim);
        setting=Line("Frame Generation",490,402,490,25,10,Gold,true);
        factor=Drop(490,438,95);factor.AccessibleName="Requested multiplier";
        factor.Items.AddRange(new object[]{"2x","3x","4x"});factor.SelectedIndex=0;
        primary=ActionButton("Install",596,432,216,Apply,true);
        undo=ActionButton("Undo",823,432,159,delegate{Change(true);});
        choose=ActionButton("Choose ZIP",490,486,144,Pick);
        open=ActionButton("Game folder",645,486,161,OpenFolder);
        remove=ActionButton("Remove mod",817,486,165,Remove);
        location=Line("",490,535,492,44,9,Dim);
        ActionButton("NVIDIA App",490,600,141,OpenNvidia);
        Line("Graphics → Program Settings → DLSS Override → Model Presets. For Super Resolution choose K if offered, then apply and restart.",643,587,342,89,9.5f,Dim);
        list.SelectedIndexChanged+=delegate{RefreshDetails();};
        filter.SelectedIndexChanged+=delegate{Filter();};search.TextChanged+=delegate{Filter();};
        factor.SelectedIndexChanged+=delegate{if(!rendering)RefreshDetails(false);};
        KeyPreview=true;
        KeyDown+=delegate(object sender,KeyEventArgs e){
            if(e.Control&&e.KeyCode==Keys.F){search.Focus();search.SelectAll();}
            else if(e.KeyCode==Keys.Escape){search.Clear();filter.SelectedIndex=0;}
            else if(e.KeyCode==Keys.F5)Scan();
            else return;
            e.SuppressKeyPress=true;
        };
        RefreshDetails();
        Shown+=delegate{
            drives=Catalog.Volumes();
            if(!File.Exists(prefs)){drives.Clear();ChooseDrives();return;}
            try{drives=drives.Except(File.ReadAllLines(prefs),StringComparer.OrdinalIgnoreCase).ToList();Scan();}
            catch{drives.Clear();ChooseDrives();}
        };
    }
    void ChooseDrives(){
        if(busy)return;
        var volumesFound=Catalog.Volumes();
        using(var d=new Form{Text="Local drives  /  FrameDeck",ClientSize=new Size(500,454),StartPosition=FormStartPosition.CenterParent,BackColor=Ink,ForeColor=Color.White,Font=Font,FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false}){
            var explain=new Label{Text="Choose drives to scan for games",Font=new Font("Segoe UI",15,FontStyle.Bold),Left=22,Top=19,Width=460,Height=36};
            var hint=new Label{Text="Uncheck any failing drive. Excluded libraries can still appear as cached entries from the Steam index. Network shares are skipped.",Left=24,Top=65,Width=455,Height=67,ForeColor=Gold};
            var boxes=new CheckedListBox{Left=24,Top=134,Width=452,Height=141,CheckOnClick=true,BackColor=PanelColor,ForeColor=Color.White,Font=new Font("Segoe UI",12)};
            foreach(string drive in volumesFound)boxes.Items.Add(drive,drives.Contains(drive)||drives.Count==0&&!File.Exists(prefs));
            var keep=new CheckBox{Text="Remember excluded drive letters on this PC",Checked=true,Left=24,Top=282,Width=456,Height=34};
            bool wasAuto=AutoInstall.Read(Home)!=null;
            var doAuto=new CheckBox{Text="Auto-install 2x for eligible single-player games",Checked=wasAuto,ForeColor=Mint,Left=24,Top=323,Width=455,Height=32};
            var ok=new Button{Text="Scan selected",Left=264,Top=386,Width=210,Height=42,BackColor=Mint,ForeColor=Ink,FlatStyle=FlatStyle.Flat};
            ok.Click+=delegate{if(boxes.CheckedItems.Count>0)d.DialogResult=DialogResult.OK;else MessageBox.Show(d,"Choose at least one local drive.");};
            var cancel=new Button{Text="Cancel",Left=24,Top=386,Width=129,Height=42,FlatStyle=FlatStyle.Flat,DialogResult=DialogResult.Cancel};
            d.CancelButton=cancel;d.Controls.AddRange(new Control[]{explain,hint,boxes,keep,doAuto,ok,cancel});
            if(d.ShowDialog(this)!=DialogResult.OK)return;
            if(doAuto.Checked!=wasAuto){
                try{if(!SetAuto(doAuto.Checked))notice.Text="Auto disabled. Scan only.";}
                catch(Exception ex){MessageBox.Show(this,ex.Message,"Auto setting unchanged");if(wasAuto)return;}
            }
            drives=boxes.CheckedItems.Cast<string>().ToList();
            try{
                if(keep.Checked){Directory.CreateDirectory(Path.GetDirectoryName(prefs));File.WriteAllLines(prefs,volumesFound.Except(drives));}
                else if(File.Exists(prefs))File.Delete(prefs);
            }catch{MessageBox.Show("These choices apply to this session only.");}
            Scan();
        }
    }
    void Scan(){
        if(busy)return;
        if(drives.Count==0){ChooseDrives();return;}
        var warnings=new List<string>();
        busy=true;automatic.Enabled=scan.Enabled=add.Enabled=volumes.Enabled=false;
        count.Text="Checking libraries on "+String.Join(", ",drives)+" …";RefreshDetails();
        var worker=new System.ComponentModel.BackgroundWorker();
        worker.DoWork+=delegate(object sender,System.ComponentModel.DoWorkEventArgs e){var found=Catalog.Scan(DefaultRoot(),drives,extra,warnings);
            AutoInstall.Run(Home,found,warnings);
            e.Result=found;};
        worker.RunWorkerCompleted+=delegate(object sender,System.ComponentModel.RunWorkerCompletedEventArgs e){
            if(IsDisposed)return;
            busy=false;automatic.Enabled=scan.Enabled=add.Enabled=volumes.Enabled=true;
            games=e.Error==null?(List<Game>)e.Result:new List<Game>();
            notice.Text=e.Error!=null?e.Error.Message:warnings.Count>0?String.Join(" · ",warnings.Take(2)):"Offline single-player only. Never use with anti-cheat. Mode estimates cannot guarantee compatibility.";
            Filter();
        };
        worker.RunWorkerAsync();
    }
    void Browse(object sender,EventArgs e){
        if(busy)return;
        using(var d=new FolderBrowserDialog{Description="Choose a local Steam library or parent folder of games.",ShowNewFolderButton=false}){
            if(d.ShowDialog()!=DialogResult.OK)return;
            if(!drives.Any(r=>Catalog.Under(d.SelectedPath,r))||Directory.GetParent(d.SelectedPath)==null){
                MessageBox.Show("Use Drives to enable the local disk, then choose a library folder.");return;
            }
            if(!extra.Contains(d.SelectedPath))extra.Add(d.SelectedPath);
            search.Clear();filter.SelectedIndex=0;Scan();
        }
    }
    void DrawGame(object sender,DrawItemEventArgs e){
        if(e.Index<0||e.Index>=list.Items.Count)return;
        var g=(Game)list.Items[e.Index];
        bool selected=(e.State&DrawItemState.Selected)!=0;
        var rect=e.Bounds;
        using(var brush=new SolidBrush(selected?Color.FromArgb(32,78,74):PanelColor))e.Graphics.FillRectangle(brush,rect);
        const TextFormatFlags flags=TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix;
        using(var f=new Font("Segoe UI",10.5f,FontStyle.Bold))TextRenderer.DrawText(e.Graphics,g.Name,f,new Rectangle(rect.X+9,rect.Y+5,rect.Width-20,23),Color.White,flags);
        TextRenderer.DrawText(e.Graphics,Badge(g)+"    /    "+g.Info.Mode+"    /    "+Drive(g),Font,new Rectangle(rect.X+9,rect.Y+28,rect.Width-20,23),selected||g.Ready?Mint:Dim,flags);
        if((e.State&DrawItemState.Focus)!=0)e.DrawFocusRectangle();
    }
    static string Drive(Game g){return Path.GetPathRoot(g.Library??g.Root).TrimEnd('\\');}
    static string Badge(Game g){
        if(g.Deferred)return "Cached";
        if(Package.Managed(g))return g.Current==0?"Check files":"Installed "+g.Current+"x";
        if(g.Ready)return "Can install";
        if(g.FoundFG)return "FG blocked";
        return g.FoundSR?"SR only":"No FG";
    }
    void Filter(){
        var prev=Selected;
        list.BeginUpdate();list.Items.Clear();
        foreach(var g in games){
            bool installed=Package.Managed(g);
            int f=filter.SelectedIndex;
            if(f==1&&!installed||f==2&&!g.Ready||f==3&&!g.FoundSR&&!g.FoundFG||f==4&&(!g.FoundFG||g.Ready||installed)||f==5&&!g.Deferred)continue;
            if((g.Name+" "+Drive(g)+" "+g.Info.Mode+" "+Badge(g)+" "+g.Features+" "+g.AppId).IndexOf(search.Text.Trim(),StringComparison.OrdinalIgnoreCase)>=0)list.Items.Add(g);
        }
        int index=0;
        if(prev!=null)for(int i=0;i<list.Items.Count;i++){var g=(Game)list.Items[i];if(g.Name==prev.Name&&g.AppId==prev.AppId&&g.Library==prev.Library)index=i;}
        if(list.Items.Count>0)list.SelectedIndex=index;
        list.EndUpdate();
        if(!busy)count.Text=list.Items.Count+" of "+games.Count+" entries     /     "+games.Count(g=>Package.Managed(g))+" installed     /     "+games.Count(g=>g.Ready)+" can install     /     "+games.Count(g=>g.Deferred)+" cached     /     Drives  "+String.Join("  ",drives);
        RefreshDetails();
    }


    void RefreshDetails(bool reset=true){
        var g=Selected;bool installed=Package.Managed(g),canEdit=installed&&g.CanChange;
        rendering=true;
        if(reset)factor.SelectedIndex=canEdit?g.Current-2:0;
        rendering=false;
        title.Text=g==null?(busy?"Scanning…":"No matching games"):g.Name;
        details.Text=g==null?"":g.Info.Mode+"    /    "+g.Features+"    /    "+(g.AppId==null?"Local folder":"Steam "+g.AppId);
        reason.Text=g==null?"Clear your search or review the Drives selection.":g.Reason;
        activity.Text=g==null?"":installed?g.Activity:g.Ready?(File.Exists(zip)?"Package: "+Path.GetFileName(zip)+" • verified on install":"Choose "+Package.ZipName):"";
        location.Text=g==null?"":g.Exe??g.Root??g.Library;
        setting.Text=installed?(g.Current>0?"Configured "+g.Current+"x    •    Restart after changes":"Installation needs attention"):"Frame Generation   /   experimental";
        factor.Enabled=!busy&&(canEdit||g!=null&&g.Ready);
        int next=factor.SelectedIndex+2;
        primary.Text=installed?(!canEdit?"Settings locked":next==g.Current?"Already set to "+next+"x":"Apply "+next+"x"):"Install "+next+"x mod";
        primary.Enabled=factor.Enabled&&(canEdit?next!=g.Current:File.Exists(zip));
        undo.Enabled=!busy&&canEdit&&g.Previous>=2&&g.Previous!=g.Current;
        undo.Text=undo.Enabled?"Undo to "+g.Previous+"x":"Undo";
        open.Enabled=!busy&&g!=null&&!g.Deferred&&g.Root!=null&&Directory.Exists(g.Root);
        remove.Enabled=!busy&&installed;
        choose.Enabled=!busy&&!installed;
    }
    void OpenFolder(object sender,EventArgs e){
        var g=Selected;
        if(g==null||g.Deferred)return;
        try{string path=g.Dir??g.Root;Game.CheckPath(path);if(Directory.Exists(path))Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),"\""+path+"\"");}
        catch(Exception ex){MessageBox.Show(ex.Message);}
    }
    void Pick(object sender,EventArgs e){
        using(var d=new OpenFileDialog{Filter="Mod archive (*.zip)|*.zip",Title="Select "+Package.ZipName})
            if(d.ShowDialog()==DialogResult.OK){
                try{
                    if(AutoInstall.Read(Home)!=null)AutoInstall.Save(Home,d.FileName);
                    zip=d.FileName;RefreshDetails(false);
                }catch(Exception ex){MessageBox.Show(this,ex.Message,"ZIP unchanged");}
            }
    }
    void OpenNvidia(object sender,EventArgs e){
        string file=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),@"NVIDIA Corporation\NVIDIA App\CEF\NVIDIA App.exe");
        try{if(!File.Exists(file))throw new IOException();Process.Start(file);}
        catch{MessageBox.Show("Open NVIDIA App from the Start menu, then select Graphics.");}
    }
    bool Confirm(Game g,string question){
        return MessageBox.Show(this,question+"\n\n"+g.Exe,"FrameDeck · "+g.Name,MessageBoxButtons.OKCancel,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.OK;
    }
    void Execute(Game g,Func<string> action){
        try{UseWaitCursor=true;string msg=action();if(msg!=null)MessageBox.Show(this,msg,"FrameDeck");}
        catch(Exception ex){MessageBox.Show(this,ex.Message,"Operation stopped");}
        finally{UseWaitCursor=false;g.Inspect();Filter();}
    }
    void Apply(object sender,EventArgs e){
        var g=Selected;if(busy||g==null)return;
        if(Package.Managed(g)){Change(false);return;}
        int next=factor.SelectedIndex+2;
        if(!g.Ready||!Confirm(g,"Install "+next+"x for offline single-player use?\n\n"+zip+"\n\nThe mod runs third-party code. It can cause crashes or input lag. Use only where allowed, with no anti-cheat. A hash match checks identity only. Adds version.dll, dlssg_sm86.ini and dlssg_sm86."))return;
        Execute(g,delegate{Package.Install(g,zip,next);AutoInstall.Hold(Home,g,false);return "Installed. Start normally in DX12, enable Frame Generation in game, then rescan after playing.";});
    }
    void Change(bool revert){
        var g=Selected;if(busy||g==null||!g.CanChange)return;
        int next=revert?g.Previous:factor.SelectedIndex+2;
        if(!Confirm(g,"Change the configured multiplier from "+g.Current+"x to "+next+"x? Close the game first. The previous setting is kept for one-step undo."))return;
        Execute(g,delegate{Package.Change(g,g.Current,next,revert);return null;});
    }
    void Remove(object sender,EventArgs e){
        var g=Selected;
        if(busy||!Package.Managed(g)||!Confirm(g,"Remove the mod? Its files, configuration and logs will move to a dated backup beside the game."))return;
        Execute(g,delegate{AutoInstall.Hold(Home,g,true);return "Automatic installation paused for this title. Backup saved in\n"+Package.Remove(g);});
    }
    [STAThread] public static void Main(){
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);Application.Run(new Deck());
    }
}



// Local opt-in. Never use a cached, mixed-mode, unreviewed, or already installed title.
static class AutoInstall {
    const string Consent="FrameDeck / SM86 0.4.2 / automatic 2x";
    public static string Read(string home){
        try{
            var lines=File.ReadAllLines(Path.Combine(home,"auto.txt"));
            if(lines.Length==2&&lines[0]==Consent&&System.Text.RegularExpressions.Regex.IsMatch(lines[1],@"^[A-Za-z]:\\"))return lines[1];
        }catch(IOException){}catch(UnauthorizedAccessException){}
        return null;
    }
    public static void Save(string home,string zip){
        string file=Path.Combine(home,"auto.txt");
        if(zip==null){File.Delete(file);return;}
        if(!System.Text.RegularExpressions.Regex.IsMatch(zip,@"^[A-Za-z]:\\")||!File.Exists(zip))throw new IOException("Choose a local copy of "+Package.ZipName+" before enabling automatic installs.");
        Package.CheckArchive(zip);
        Directory.CreateDirectory(home);
        File.WriteAllLines(file,new[]{Consent,zip});
    }
    static string HoldPath(string home,Game g){
        if(String.IsNullOrEmpty(g.AppId)||!System.Text.RegularExpressions.Regex.IsMatch(g.AppId,@"^\d+$"))throw new IOException("Unknown Steam ID.");
        return Path.Combine(home,"skip-"+g.AppId+".txt");
    }
    public static void Hold(string home,Game g,bool hold){
        if(String.IsNullOrEmpty(g.AppId))return;
        string path=HoldPath(home,g);
        if(hold){Directory.CreateDirectory(home);File.WriteAllText(path,"Removed manually. Use Install to include this title again.");}
        else if(File.Exists(path))File.Delete(path);
    }
    public static int Run(string home,List<Game> games,List<string> warnings){
        string zip=Read(home);
        if(zip==null)return 0;
        int done=0;
        foreach(var g in games){
            if(!g.Ready||g.Deferred||Package.Managed(g)||!g.Info.Eligible||g.Blocked||g.Incomplete||!g.FoundFG)continue;
            try{
                if(File.Exists(HoldPath(home,g))){g.Reason="Auto-install paused after manual removal. Use Install to add this title again.";continue;}
                if(!File.Exists(zip)){warnings.Add("Auto paused. Choose the trusted ZIP again.");break;}
                Package.Install(g,zip,2);
                done++;
            }catch(Exception ex){warnings.Add(g.Name+" • "+ex.Message);}
            g.Inspect();
        }
        if(done>0)warnings.Insert(0,"Auto-installed 2x for "+done+" game(s). See Installed.");
        return done;
    }
}
