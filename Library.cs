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
    Button lsfg,benchmark,primary,undo,remove,choose,open,scan,add,volumes;
    bool busy,rendering;
    readonly string prefs=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"FrameDeck","exclude.txt");
    Game Selected {get{return list.SelectedItem as Game;}}
    string Home {get{return Path.GetDirectoryName(prefs);}}
    Button automatic,neural;
    readonly Timer watch=new Timer{Interval=2000};
    readonly NotifyIcon tray=new NotifyIcon{Text="FrameDeck  •  Click to open",Icon=SystemIcons.Application};
    Game lastGame;
    DateTime recoveryDue;
    bool announced,primaryOnly;
    static System.Threading.EventWaitHandle wake;
    static bool playNow;
    void RestoreDeck(){
        if(IsDisposed)return;
        Show();WindowState=FormWindowState.Normal;Activate();
    }
    void MinimizeDeck(){
        tray.Visible=true;Hide();
        if(!announced){
            tray.ShowBalloonTip(3000,"FrameDeck is in the tray","Click the tray icon to reopen. Encore keeps logging with the game overlay hidden.",ToolTipIcon.Info);
            announced=true;
        }
    }
    readonly RendererMonitor launchers=new RendererMonitor();
    void ShowLaunchers(object sender,EventArgs e){
        RestoreDeck();
        using(var d=new RendererView())d.ShowDialog(this);
    }
    void WatchGame(object sender,EventArgs e){
        if(wake!=null&&wake.WaitOne(0))RestoreDeck();
        if(!busy&&DateTime.UtcNow>=recoveryDue){
            recoveryDue=DateTime.UtcNow.AddSeconds(8);
            foreach(bool gta in new[]{true,false}){
                var report=launchers.Poll(gta);
                if(report==null)continue;
                tray.Visible=true;
                tray.ShowBalloonTip(6000,gta?"FrameDeck   /   VODKA":"FrameDeck   /   Lichii",report,ToolTipIcon.Info);
                notice.Text=report;
            }
            foreach(var g in games.Where(x=>x.HasEncore&&!x.Deferred&&!x.Blocked&&x.Info.Eligible)){
                try{
                    if(AutoNR.Pending(g)!=null&&AutoNR.Recover(g)){
                        g.Comparison.Recovered();
                        notice.Text=g.Name+" • Interrupted NR test restored.";
                    }
                    if(Neural.Enrolled&&AutoNR.Enabled&&Quality.Enabled&&!g.Incomplete&&Neural.Managed(g))g.Tuning.Closed();
                }catch(Exception ex){notice.Text=ex.Message;g.PauseTuning(ex.Message);if(Game.DiskFault(ex)){watch.Stop();return;}}
            }
        }
        var active=busy||!Neural.Enrolled||!AutoNR.Enabled?null:Compare.Focus(games);
        if(lastGame!=null&&lastGame!=active){lastGame.Comparison.Pause();lastGame.PauseTuning();}
        lastGame=active;
        if(active==null)return;
        try{
            if(active.Tuning.Held)return;
            var tuning=Quality.Enabled?active.Tuning:null;
            string msg=tuning!=null&&tuning.OwnsNR()?null:active.Comparison.Tick();
            if(tuning!=null&&msg==null&&active.Comparison.Selected.HasValue&&!active.Comparison.InProgress)
                msg=tuning.Tick();
            if(msg==null)return;
            tray.Visible=true;
            tray.ShowBalloonTip(6000,"FrameDeck   /   "+active.Name,msg,ToolTipIcon.Info);
            if(!busy&&list.Items.Contains(active))list.SelectedItem=active;
            notice.Text=msg;
        }catch(Exception ex){
            active.Comparison.Pause();active.Comparison.Progress=ex.Message;active.PauseTuning(ex.Message);
            if(Game.DiskFault(ex)){watch.Stop();notice.Text="Disk error. Live monitoring stopped.";}
        }
    }
    void ToggleNeural(object sender,EventArgs e){
        if(busy)return;
        bool enable=!Neural.Enabled(Home)||!AutoNR.Enabled;
        string msg=enable?"Enable automatic Neural Rendering tests for managed Encore games?\n\n• Install the pinned NR runtime where needed (254 MiB per game). Request preset K, hide the overlay and back up the settings.\n• Assign F7 to stats and F8 to NR unless custom bindings conflict.\n• While a supported game has focus, send its F8 shortcut, verify the change and keep the better setting. Check that F8 is free in the game.\n\nClose games before setup. Use only for permitted offline play.":"Pause Neural setup and automatic comparisons? Saved choices and shortcuts stay installed. Unfinished trials recover after game exit.";
        if(MessageBox.Show(this,msg,"FrameDeck   /   Neural setup",MessageBoxButtons.OKCancel,MessageBoxIcon.Information)!=DialogResult.OK)return;
        try{
            Neural.Enroll(Home,enable);AutoNR.Enable(enable);UpdateAuto();
            if(enable)Scan();else notice.Text="Neural setup and comparisons paused.";
        }catch(Exception ex){MessageBox.Show(this,ex.Message);}
    }
    string encoreZip=Encore.DefaultZip();
    bool SelectEncore(){
        if(File.Exists(encoreZip))return true;
        using(var d=new OpenFileDialog{Title="Select "+Encore.ZipName,Filter="Encore package|"+Encore.ZipName,RestoreDirectory=true}){
            if(d.ShowDialog(this)==DialogResult.OK){encoreZip=d.FileName;return true;}
        }
        if(MessageBox.Show(this,"Open the RTX Encore 2.7.0 release page? Save the original ZIP beside FrameDeck or in Downloads.","Encore",MessageBoxButtons.YesNo)==DialogResult.Yes)Process.Start(Encore.Release);
        return false;
    }
    void SwitchEncore(){
        var g=Selected;
        bool coexist=Encore.KnownLayout(g);
        if(busy||g==null||!(g.Ready||g.CanChange||coexist)||!Encore.Candidate(g))return;
        try{if(!SelectEncore())return;}catch(Exception ex){MessageBox.Show(this,ex.Message);return;}
        if(coexist&&!Confirm(g,"This game already uses UE4SS or an ASI loader. Add Encore alongside it without replacing the existing mods? They can conflict. Remove Encore if the game stops working."))return;
        if(!Confirm(g,"Use RTX Encore 2.7.0 Dynamic following the game monitor? Any managed SM86 installation will be backed up for rollback. This third-party DLL runs inside the game and can crash or add lag. Only use where permitted in offline games without anti-cheat. Timing logs stay local.\n\n"+encoreZip))return;
        Execute(g,delegate{Encore.Install(g,encoreZip,coexist);AutoInstall.Hold(Home,g,false);g.Inspect();
            var notes=new List<string>();Neural.Run(Home,new[]{g},notes);
            return "Dynamic requested. Enable DLSS Frame Generation in game. Insert opens the menu.\n"+String.Join("\n",notes);});
    }
    void RestoreRuntime(bool fallback){
        var g=Selected;if(busy||g==null)return;
        string note=(g.HasEncore?"Back up and remove Encore. ":"")+(RuntimeSet.Active(g)?"Restore the original NVIDIA DLLs. ":"")+
            (fallback?"Switch to LSFG Adaptive. Lossless Scaling may restart. Turn off in-game FG.":"Leave generation off.")+
            "\n\nAuto setup will respect this choice. Close the game first.";
        if(!Confirm(g,note))return;
        Execute(g,delegate{Router.Restore(g,Home,fallback);return fallback?"LSFG Adaptive configured. Use borderless mode.":"Original files restored. This title is paused for Auto setup.";});
    }
    void RemoveEncore(bool restore){
        var g=Selected;
        if(RuntimeSet.Active(g)){RestoreRuntime(false);return;}
        if(g==null||!g.HasEncore||busy||!Confirm(g,restore?"Back up Encore and restore the previous verified SM86 installation?":"Move Encore and its settings and logs to a backup? Automatic installation will pause for this game."))return;
        Execute(g,delegate{AutoInstall.Hold(Home,g,true);string folder=Encore.Remove(g,restore);return (restore?"SM86 restored. ":"")+"Encore backup saved in\n"+folder;});
    }
    void UpdateAuto(){
        Neural.Enrolled=Neural.Enabled(Home);
        AutoNR.Load();Quality.Load();
        neural.Text=Neural.Enrolled&&AutoNR.Enabled?"Auto NR · On":"Auto NR · Off";
        neural.ForeColor=Neural.Enrolled&&AutoNR.Enabled?Mint:Color.White;
        automatic.Text=AutoInstall.Full(Home)?"Auto setup · On":AutoInstall.Read(Home)==null?"Auto setup · Off":"Upgrade auto setup";
        automatic.ForeColor=AutoInstall.Read(Home)==null?Color.White:Mint;
    }
    bool SetAuto(bool enable){
        if(!enable){AutoInstall.Save(Home,null);UpdateAuto();return true;}
        if(!SelectEncore())return false;
        string note="Automatically choose the frame generator on each scan?\n\n• Use Encore Dynamic in reviewed offline games.\n• For supported old runtime sets, download a verified NVIDIA SDK and back up originals before upgrading.\n• Add LSFG Adaptive profiles for eligible fallback games. Lossless Scaling may restart to load changes.\n\nOnly proceed if you trust this release and the games permit mods. Protected titles, custom profiles and excluded drives are skipped.\n\n"+encoreZip;
        if(MessageBox.Show(this,note,"Enable automatic installation",MessageBoxButtons.OKCancel,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.OK)return false;
        AutoInstall.Save(Home,encoreZip,true,true);UpdateAuto();return true;
    }
    void ToggleAuto(object sender,EventArgs e){
        if(busy)return;
        try{
            bool enable=AutoInstall.Read(Home)==null;
            if(!enable&&!AutoInstall.Full(Home)){
                var answer=MessageBox.Show(this,"Upgrade to Auto setup? Select No to turn automation off, or Cancel to keep the previous mode.","Auto setup",MessageBoxButtons.YesNoCancel);
                if(answer==DialogResult.Cancel)return;
                enable=answer==DialogResult.Yes;
            }
            if(!SetAuto(enable))return;
            if(enable)Scan();else notice.Text="Automatic installation off. Existing game files are unchanged.";
        }catch(Exception ex){MessageBox.Show(this,ex.Message,"Automatic installation");}
    }


    public Deck(){
        Text="FrameDeck   /   Library   •   v11";
        Font=new Font("Segoe UI",10); BackColor=Ink;ForeColor=Color.White;
        FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;AutoScroll=true;
        StartPosition=FormStartPosition.CenterScreen;ClientSize=new Size(1010,680);
        Line("FrameDeck",24,13,222,53,25,Color.White,true);
        automatic=ActionButton("Auto setup",251,22,173,ToggleAuto);
        neural=ActionButton("Auto NR",434,22,179,ToggleNeural);
        if(AutoInstall.Dynamic(Home))encoreZip=AutoInstall.Read(Home)??encoreZip;else zip=AutoInstall.Read(Home)??zip;UpdateAuto();
        FormClosing+=delegate(object sender,FormClosingEventArgs e){if(busy&&e.CloseReason==CloseReason.UserClosing){e.Cancel=true;notice.Text="Wait for the scan to finish before closing.";}};
        volumes=ActionButton("Drives",623,22,96,delegate{ChooseDrives();});
        add=ActionButton("Add library",729,22,132,Browse);
        scan=ActionButton("Rescan",871,22,113,delegate{Scan();});
        count=Line("Select local drives to get started.",28,72,947,27,10.5f,Dim);
        Line("SEARCH LIBRARY",28,117,205,26,10,Mint,true);
        Line("FILTER",270,117,155,26,10,Mint,true);
        Line("GAME DETAILS",490,117,144,26,10,Mint,true);
        lsfg=ActionButton("LSFG Adaptive",639,99,160,OpenLossless);
        benchmark=ActionButton("Benchmark",810,99,172,RunBenchmark,true);
        search=Add(new TextBox{AccessibleName="Search library",Font=new Font("Segoe UI",12)},28,150,230,32);
        filter=Drop(270,150,183);filter.AccessibleName="Filter library";
        filter.Items.AddRange(new object[]{"All games","Installed","Can install","DLSS detected","Blocked","Cached only","LSFG profiles","Encore installed"});
        filter.SelectedIndex=0;
        list=Add(new ListBox{AccessibleName="Games",BackColor=PanelColor,BorderStyle=BorderStyle.None,DrawMode=DrawMode.OwnerDrawFixed,ItemHeight=55,IntegralHeight=false},28,193,425,385);
        list.DrawItem+=DrawGame;
        Line("Ctrl+F  Search   •   F5  Rescan",28,602,233,24,9.5f,Dim);
        ActionButton("Minimize to tray",270,587,183,delegate{MinimizeDeck();});
        notice=Line("",28,631,425,47,9.5f,Gold);
        title=Line("Game library",490,144,490,66,17,Color.White,true);
        details=Line("",490,214,491,45,10.5f,Mint,true);
        reason=Line("",490,265,491,67,10.5f,Color.White);
        activity=Line("",490,336,491,60,10,Dim);
        setting=Line("Frame Generation",490,402,490,25,10,Gold,true);
        factor=Drop(490,438,95);factor.AccessibleName="Requested multiplier";
        factor.Items.AddRange(new object[]{"2x","3x","4x"});factor.SelectedIndex=0;
        primary=ActionButton("Install",596,432,216,Apply,true);
        undo=ActionButton("Undo",823,432,159,delegate{if(RuntimeSet.Active(Selected))RestoreRuntime(false);else if(Selected!=null&&Selected.HasEncore)RemoveEncore(true);else if(CanResume(Selected))ResumeAuto();else Change(true);});
        choose=ActionButton("Choose ZIP",490,486,144,delegate{if(Selected!=null&&Selected.HasEncore)RestoreRuntime(true);else if(Selected!=null&&Package.Managed(Selected))SwitchEncore();else Pick(null,EventArgs.Empty);});
        open=ActionButton("Game folder",645,486,161,OpenFolder);
        remove=ActionButton("Remove mod",817,486,165,Remove);
        location=Line("",490,535,492,44,9,Dim);
        ActionButton("NVIDIA App",490,600,141,OpenNvidia);
        ActionButton("GTA + Lichii FG",643,600,175,ShowLaunchers);
        Line("Settings and live generation checks",830,592,154,70,9f,Dim);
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
        var menu=new ContextMenuStrip();
        menu.Items.Add("Open FrameDeck",null,delegate{RestoreDeck();});
        menu.Items.Add("GTA + Lichii FG",null,ShowLaunchers);
        menu.Items.Add("Auto tune results",null,delegate{
            RestoreDeck();
            var candidate=lastGame??(Selected!=null&&Selected.HasEncore?Selected:games.FirstOrDefault(x=>x.HasEncore&&!x.Deferred));
            if(candidate==null||busy){notice.Text="Choose a managed Encore game first.";return;}
            try{using(var d=new QualityView(candidate))d.ShowDialog(this);}
            catch(Exception ex){MessageBox.Show(this,ex.Message);}
        });
        menu.Items.Add("In-game shortcuts",null,delegate{
            try{
                var keys=games.Where(x=>x.HasEncore&&!x.Deferred).Select(x=>x.Name+"\n"+Neural.Shortcuts(x,false)).ToArray();
                MessageBox.Show(keys.Length==0?"No managed Encore games loaded.":String.Join("\n\n",keys),"FrameDeck   /   In-game shortcuts");
            }catch(Exception ex){MessageBox.Show(ex.Message,"In-game shortcuts");}
        });
        menu.Items.Add("Exit FrameDeck",null,delegate{RestoreDeck();Close();});
        tray.ContextMenuStrip=menu;
        tray.MouseClick+=delegate(object sender,MouseEventArgs e){if(e.Button==MouseButtons.Left)RestoreDeck();};
        tray.BalloonTipClicked+=delegate{RestoreDeck();};
        Resize+=delegate{if(WindowState==FormWindowState.Minimized)MinimizeDeck();else if(Visible)tray.Visible=false;};
        watch.Tick+=WatchGame;
        FormClosed+=delegate{watch.Dispose();tray.Visible=false;tray.Dispose();menu.Dispose();};
        RefreshDetails();
        Shown+=delegate{
            watch.Start();
            if(playNow){
                // Start quietly with the primary Steam library only. No setup or preference writes.
                MinimizeDeck();
                try{
                    string steam=DefaultRoot(),drive=Path.GetPathRoot(steam);
                    if(!File.Exists(prefs)||File.ReadAllLines(prefs).Contains(drive,StringComparer.OrdinalIgnoreCase)){
                        notice.Text="Choose Drives to load your library.";return;
                    }
                    drives=new List<string>{drive};primaryOnly=true;
                    games=Catalog.Read(steam,null);
                    Filter();notice.Text="Tray session • Primary Steam library. Rescan checks all selected drives.";
                }catch(Exception ex){notice.Text=ex.Message;}
                return;
            }
            drives=Catalog.Volumes();
            if(!File.Exists(prefs)){drives.Clear();ChooseDrives();return;}
            try{drives=drives.Except(File.ReadAllLines(prefs),StringComparer.OrdinalIgnoreCase).ToList();Scan();}
            catch{drives.Clear();ChooseDrives();}
        };
    }
    void ChooseDrives(){
        if(busy)return;
        var volumesFound=Catalog.Volumes();
        if(primaryOnly){drives=volumesFound.Except(File.ReadAllLines(prefs),StringComparer.OrdinalIgnoreCase).ToList();primaryOnly=false;}
        using(var d=new Form{Text="Local drives  /  FrameDeck",ClientSize=new Size(500,454),StartPosition=FormStartPosition.CenterParent,BackColor=Ink,ForeColor=Color.White,Font=Font,FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false}){
            var explain=new Label{Text="Choose drives to scan for games",Font=new Font("Segoe UI",15,FontStyle.Bold),Left=22,Top=19,Width=460,Height=36};
            var hint=new Label{Text="Uncheck any failing drive. Excluded libraries can still appear as cached entries from the Steam index. Network shares are skipped.",Left=24,Top=65,Width=455,Height=67,ForeColor=Gold};
            var boxes=new CheckedListBox{Left=24,Top=134,Width=452,Height=141,CheckOnClick=true,BackColor=PanelColor,ForeColor=Color.White,Font=new Font("Segoe UI",12)};
            foreach(string drive in volumesFound)boxes.Items.Add(drive,drives.Contains(drive)||drives.Count==0&&!File.Exists(prefs));
            var keep=new CheckBox{Text="Remember excluded drive letters on this PC",Checked=true,Left=24,Top=282,Width=456,Height=34};
            bool wasAuto=AutoInstall.Read(Home)!=null;
            var doAuto=new CheckBox{Text=wasAuto&&!AutoInstall.Full(Home)?"Previous automation enabled (upgrade in library)":"Auto setup • Encore Dynamic or LSFG Adaptive",Checked=wasAuto,ForeColor=Mint,Left=24,Top=323,Width=455,Height=32};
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
        if(primaryOnly){
            try{drives=Catalog.Volumes().Except(File.ReadAllLines(prefs),StringComparer.OrdinalIgnoreCase).ToList();primaryOnly=false;}
            catch(Exception ex){notice.Text=ex.Message;return;}
        }
        if(drives.Count==0){ChooseDrives();return;}
        var warnings=new List<string>();
        busy=true;neural.Enabled=automatic.Enabled=scan.Enabled=add.Enabled=volumes.Enabled=false;
        count.Text="Checking libraries on "+String.Join(", ",drives)+" …";RefreshDetails();
        var worker=new System.ComponentModel.BackgroundWorker();
        worker.DoWork+=delegate(object sender,System.ComponentModel.DoWorkEventArgs e){var found=Catalog.Scan(DefaultRoot(),drives,extra,warnings);
            AutoInstall.Run(Home,found,warnings);
            e.Result=found;};
        worker.RunWorkerCompleted+=delegate(object sender,System.ComponentModel.RunWorkerCompletedEventArgs e){
            if(IsDisposed)return;
            busy=false;neural.Enabled=automatic.Enabled=scan.Enabled=add.Enabled=volumes.Enabled=true;
            games=e.Error==null?(List<Game>)e.Result:new List<Game>();
            notice.Text=e.Error!=null?(Game.DiskFault(e.Error)?"Disk error. Scan stopped. Exclude the affected drive before retrying. ":"")+e.Error.Message:warnings.Count>0?String.Join(" · ",warnings.Take(2)):"Offline single-player only. Never use with anti-cheat. Mode estimates cannot guarantee compatibility.";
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
        if(g.External!="")return g.External+(g.Deferred?" (cached)":"");
        if(g.Deferred)return "Cached";
        if(g.HasEncore)return "RTX Encore";
        if(Package.Managed(g))return g.Current==0?"Check files":g.Current<0?"Trial active":"Installed "+TrialResult.Name(g.Current);
        if(g.Ready)return "Can install";
        if(g.FoundFG)return "FG blocked";
        return g.FoundSR?"SR only":"No FG";
    }
    void Filter(){
        var prev=Selected;
        list.BeginUpdate();list.Items.Clear();
        foreach(var g in games){
            bool installed=Package.Managed(g)||g.HasEncore;
            int f=filter.SelectedIndex;
            if(f==1&&!installed||f==2&&(!g.Ready||g.External!="")||f==3&&!g.FoundSR&&!g.FoundFG||f==4&&(!g.FoundFG||g.Ready||installed)||f==5&&!g.Deferred||f==6&&g.External==""||f==7&&!g.HasEncore)continue;
            if((g.Name+" "+Drive(g)+" "+g.Info.Mode+" "+Badge(g)+" "+g.Features+" "+g.AppId).IndexOf(search.Text.Trim(),StringComparison.OrdinalIgnoreCase)>=0)list.Items.Add(g);
        }
        int index=0;
        if(prev!=null)for(int i=0;i<list.Items.Count;i++){var g=(Game)list.Items[i];if(g.Name==prev.Name&&g.AppId==prev.AppId&&g.Library==prev.Library)index=i;}
        if(list.Items.Count>0)list.SelectedIndex=index;
        list.EndUpdate();
        if(!busy)count.Text=list.Items.Count+" of "+games.Count+" entries     /     "+games.Count(g=>Package.Managed(g)||g.HasEncore)+" installed     /     "+games.Count(g=>g.Ready&&g.External=="")+" can install     /     "+games.Count(g=>g.External!="")+" LSFG     /     "+games.Count(g=>g.Deferred)+" cached     /     Drives  "+String.Join("  ",drives);
        RefreshDetails();
    }


    void RefreshDetails(bool reset=true){
        var g=Selected;bool installed=Package.Managed(g),canEdit=installed&&g.CanChange;
        bool coexist=Encore.KnownLayout(g);
        bool dynamicEligible=g!=null&&(g.Ready||coexist)&&Encore.Candidate(g);
        rendering=true;
        if(reset){
            factor.Items.Clear();
            if(installed)factor.Items.Add("Off");
            factor.Items.AddRange(new object[]{"2x","3x","4x"});
            if(installed)factor.Items.Add("Game");
            if(dynamicEligible)factor.Items.Add("Dynamic");
            factor.SelectedIndex=canEdit?g.Current-1:installed?1:dynamicEligible?3:0;
        }
        lsfg.Enabled=!busy&&g!=null&&!g.Deferred&&g.Root!=null&&g.Current>=0&&g.AppId!="993090";
        benchmark.BackColor=Mint;benchmark.ForeColor=Ink;
        benchmark.Enabled=!busy&&installed&&(canEdit||g.Current<0);
        benchmark.Text=installed&&g.Current<0?"Restore trial":"Benchmark";
        rendering=false;
        title.Text=g==null?(busy?"Scanning…":"No matching games"):g.Name;
        details.Text=g==null?"":g.Info.Mode+"    /    "+g.Features+"    /    "+(g.AppId==null?"Local folder":"Steam "+g.AppId);
        reason.Text=g==null?"Clear your search or review the Drives selection.":g.Reason;
        activity.Text=g==null?"":installed?g.Activity:g.Ready?(File.Exists(zip)?"Package: "+Path.GetFileName(zip)+" • verified on install":"Choose "+Package.ZipName):"";
        location.Text=g==null?"":g.Exe??g.Root??g.Library;
        setting.Text=installed?(g.Current>0?"Configured "+TrialResult.Name(g.Current)+"    •    Restart after changes":"Installation needs attention"):"Frame Generation   /   experimental";
        if(canEdit&&factor.SelectedIndex==4)activity.Text="Game lets the game choose the multiplier. Use Dynamic only if the game offers it. There is no forced FPS target.";
        if(canEdit&&g.Current==1&&factor.SelectedIndex==0)activity.Text="Mod generation is off. The loader remains installed. Disable in-game generation before using LSFG.";
        factor.Enabled=!busy&&(canEdit||g!=null&&g.Ready);
        int next=factor.SelectedIndex+(installed?1:2);
        primary.Text=installed?(!canEdit?"Settings locked":next==g.Current?"Already set to "+TrialResult.Name(next):"Apply "+TrialResult.Name(next)):"Install "+next+"x mod";
        primary.Enabled=factor.Enabled&&(canEdit?next!=g.Current:File.Exists(zip));
        undo.Enabled=!busy&&canEdit&&g.Previous>=1&&g.Previous!=g.Current;
        undo.Text=undo.Enabled?"Undo to "+TrialResult.Name(g.Previous):"Undo";
        open.Enabled=!busy&&g!=null&&!g.Deferred&&g.Root!=null&&Directory.Exists(g.Root);
        remove.Enabled=!busy&&installed&&g.Current>=0;
        choose.Enabled=!busy&&(!installed||canEdit&&Encore.Candidate(g));
        choose.Text=installed?"Use Encore":"SM86 ZIP";
        factor.Visible=choose.Visible=g==null||!g.HasEncore;
        primary.Left=596;primary.Width=216;
        if(g!=null&&!installed&&!g.Deferred)activity.Text=Encore.DynamicReason(g);
        if(dynamicEligible&&factor.SelectedIndex==3){
            primary.Text="Install Encore";primary.Enabled=!busy;
            activity.Text=Encore.DynamicReason(g);
            if(coexist){
                primary.Text="Add Encore alongside";factor.Enabled=false;
                reason.Text="Existing mods detected. You can add Encore separately. Check compatibility in game and use Remove mod for rollback.";
            }
        }
        if(g!=null&&g.External!=""&&!g.HasEncore){
            setting.Text=g.External+"   /   Auto Scale profile";
            if(!installed){
                primary.Left=490;primary.Width=322;primary.Text="LSFG settings";primary.Enabled=lsfg.Enabled;
                factor.Visible=choose.Visible=false;
                if(!g.Deferred)reason.Text="External profile configured. Keep Lossless Scaling open, use borderless or windowed mode, and turn off other frame generation.";
                else activity.Text="Cached profile. The executable was not rechecked.";
            }
        }
        if(g!=null&&g.HasEncore){
            setting.Text="RTX Encore   /   Enable DLSS Frame Generation in game";
            activity.Text=g.Activity;
            primary.Left=490;primary.Width=322;primary.Text="Live results   /   Auto NR";primary.Enabled=!busy;
            undo.Text="Restore SM86";undo.Enabled=!busy&&g.CanRestore;
            remove.Enabled=!busy;
            choose.Visible=true;choose.Text="Use LSFG";choose.Enabled=!busy;
            benchmark.Text="Auto tune · 240";benchmark.Enabled=!busy&&!g.Blocked&&!g.Incomplete&&g.Info.Eligible;
        }
        if(RuntimeSet.Active(g)){
            undo.Text="Restore originals";undo.Enabled=!busy;
            if(!g.HasEncore){activity.Text="Unfinished update. Restore the originals before playing.";primary.Enabled=factor.Enabled=false;}
            else activity.Text="NVIDIA set upgraded   /   "+g.Activity;
        }
        if(g!=null&&g.Decision!=""&&!g.HasEncore&&!g.Deferred&&g.External=="")reason.Text=g.Decision;
        if(g!=null&&g.HasEncore&&!g.Deferred&&!g.Blocked&&g.Info.Eligible&&!g.Incomplete){
            try{
                string model=Neural.Setting(Neural.Settings(g),"dlssSrPreset","game").ToUpperInvariant();
                bool ready=File.Exists(g.At(Neural.FileName));
                activity.Text="SR request   "+model+"    /    "+(ready?"NR file present":"NR file absent")+(RuntimeSet.Active(g)?"    /    Upgraded runtime":"")+"\n"+Neural.Shortcuts(g,false);
                if(g.NeuralStatus!=""&&g.NeuralStatus!="Already set up"&&!g.NeuralStatus.StartsWith("NR file ready"))activity.Text=g.NeuralStatus;
                if(g.Reason.StartsWith("Encore verified"))reason.Text="Play offline in DX12 with DLSS Frame Generation on. Auto NR compares both settings. Auto DLSS checks which model and scale can sustain 240 FPS.";
            }catch(Exception ex){activity.Text=ex.Message;}
        }
        if(CanResume(g)){undo.Text="Resume auto";undo.Enabled=!busy;}
    }
    bool CanResume(Game g){
        return g!=null&&!g.Deferred&&!g.HasEncore&&!Package.Managed(g)&&!RuntimeSet.Active(g)&&
            !String.IsNullOrEmpty(g.AppId)&&g.AppId.All(Char.IsDigit)&&AutoInstall.Full(Home)&&AutoInstall.Held(Home,g);
    }
    void ResumeAuto(){
        var g=Selected;
        if(busy||!CanResume(g)||!Confirm(g,"Let Auto setup choose again for this game? This will rescan your selected libraries."))return;
        try{AutoInstall.Hold(Home,g,false);Scan();}catch(Exception ex){MessageBox.Show(this,ex.Message);}
    }
    void OpenLossless(object sender,EventArgs e){
        var g=Selected;if(busy||g==null)return;
        if(g.HasEncore){RestoreRuntime(true);return;}
        try{using(var dialog=new Fallback(g))dialog.ShowDialog(this);}
        catch(Exception ex){MessageBox.Show(this,ex.Message,"LSFG Adaptive");}
        finally{g.Inspect();Filter();}
    }
    void RunBenchmark(object sender,EventArgs e){
        var g=Selected;if(busy||g==null)return;
        if(g.HasEncore){
            try{using(var d=new QualityView(g))d.ShowDialog(this);RefreshDetails();}
            catch(Exception ex){MessageBox.Show(this,ex.Message);}
            return;
        }
        if(!Package.Managed(g))return;
        try{using(var dialog=new Benchmark(g,Home))dialog.ShowDialog(this);}
        catch(Exception ex){MessageBox.Show(this,ex.Message,"Benchmark");}
        finally{g.Inspect();Filter();}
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
                    if(AutoInstall.Read(Home)!=null&&!AutoInstall.Dynamic(Home))AutoInstall.Save(Home,d.FileName);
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
        finally{UseWaitCursor=false;g.Decision="";g.Inspect();Filter();}
    }
    void Apply(object sender,EventArgs e){
        var g=Selected;if(busy||g==null)return;
        if(g.HasEncore){using(var report=new EncoreReport(g))if(report.ShowDialog(this)==DialogResult.Ignore)MinimizeDeck();return;}
        if(Package.Managed(g)){Change(false);return;}
        if(g.External!=""){OpenLossless(sender,e);return;}
        if(factor.SelectedIndex==3){SwitchEncore();return;}
        int next=factor.SelectedIndex+2;
        if(!g.Ready||!Confirm(g,"Install "+next+"x for offline single-player use?\n\n"+zip+"\n\nThe mod runs third-party code. It can cause crashes or input lag. Use only where allowed, with no anti-cheat. A hash match checks identity only. Adds version.dll, dlssg_sm86.ini and dlssg_sm86."))return;
        Execute(g,delegate{Package.Install(g,zip,next);AutoInstall.Hold(Home,g,false);return "Installed. Start normally in DX12, enable Frame Generation in game, then rescan after playing.";});
    }
    void Change(bool revert){
        var g=Selected;if(busy||g==null||!g.CanChange)return;
        int next=revert?g.Previous:factor.SelectedIndex+1;
        if(!Confirm(g,"Change the configured multiplier from "+TrialResult.Name(g.Current)+" to "+TrialResult.Name(next)+"? Close the game first. The previous setting is kept for one-step undo."))return;
        Execute(g,delegate{Package.Change(g,g.Current,next,revert);return null;});
    }
    void Remove(object sender,EventArgs e){
        var g=Selected;
        if(g!=null&&g.HasEncore){RemoveEncore(false);return;}
        if(busy||!Package.Managed(g)||!Confirm(g,"Remove the mod? Its files, configuration and logs will move to a dated backup beside the game."))return;
        Execute(g,delegate{AutoInstall.Hold(Home,g,true);return "Automatic installation paused for this title. Backup saved in\n"+Package.Remove(g);});
    }
    [STAThread] public static void Main(){
        // Keep the v7 event name so older shortcuts wake the current monitor.
        bool first;
        using(var signal=new System.Threading.EventWaitHandle(false,System.Threading.EventResetMode.AutoReset,@"Local\FrameDeck7.Open",out first)){
            if(!first){signal.Set();return;}
            wake=signal;playNow=Environment.GetCommandLineArgs().Skip(1).Contains("--primary-tray");
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);Application.Run(new Deck());
        }
    }
}



// Local opt-in. Never use a cached, mixed-mode, unreviewed, or already installed title.
static class AutoInstall {
    const string DynamicConsent="FrameDeck / RTX Encore 2.7.0 / automatic Dynamic";
    public static bool Full(string home){
        try{return File.ReadLines(Path.Combine(home,"auto.txt")).FirstOrDefault()==Router.Consent;}catch{return false;}
    }
    public static bool Dynamic(string home){
        try{return Full(home)||File.ReadLines(Path.Combine(home,"auto.txt")).FirstOrDefault()==DynamicConsent;}catch{return false;}
    }
    const string Consent="FrameDeck / SM86 0.4.2 / automatic 2x";
    public static string Read(string home){
        try{
            var lines=File.ReadAllLines(Path.Combine(home,"auto.txt"));
            if(lines.Length==2&&(lines[0]==Consent||lines[0]==DynamicConsent||lines[0]==Router.Consent)&&System.Text.RegularExpressions.Regex.IsMatch(lines[1],@"^[A-Za-z]:\\"))return lines[1];
        }catch(IOException){}catch(UnauthorizedAccessException){}
        return null;
    }
    public static void Save(string home,string zip,bool dynamicMode=false,bool full=false){
        string file=Path.Combine(home,"auto.txt");
        if(zip==null){File.Delete(file);return;}
        if(!System.Text.RegularExpressions.Regex.IsMatch(zip,@"^[A-Za-z]:\\")||!File.Exists(zip))throw new IOException("Choose a local copy of "+Package.ZipName+" before enabling automatic installs.");
        if(dynamicMode||full)Encore.CheckZip(zip);else Package.CheckArchive(zip);
        Directory.CreateDirectory(home);
        File.WriteAllLines(file,new[]{full?Router.Consent:dynamicMode?DynamicConsent:Consent,zip});
    }
    static string HoldPath(string home,Game g){
        if(String.IsNullOrEmpty(g.AppId)||!System.Text.RegularExpressions.Regex.IsMatch(g.AppId,@"^\d+$"))throw new IOException("Unknown Steam ID.");
        return Path.Combine(home,"skip-"+g.AppId+".txt");
    }
    public static bool Held(string home,Game g){return File.Exists(HoldPath(home,g));}
    public static void Hold(string home,Game g,bool hold){
        if(String.IsNullOrEmpty(g.AppId))return;
        string path=HoldPath(home,g);
        if(hold){Directory.CreateDirectory(home);File.WriteAllText(path,"Removed manually. Use Install to include this title again.");}
        else if(File.Exists(path))File.Delete(path);
    }
    public static int Run(string home,List<Game> games,List<string> warnings){
        string zip=Read(home);
        if(zip==null){Neural.Run(home,games,warnings);return 0;}
        if(Full(home)){
            int changed=Router.Run(home,zip,games,warnings);
            Neural.Run(home,games,warnings);
            return changed;
        }
        bool dynamicMode=Dynamic(home);
        int done=0;
        foreach(var g in games){
            if(!g.Ready||g.Deferred||Package.Managed(g)||!g.Info.Eligible||g.Blocked||g.Incomplete||!g.FoundFG)continue;
            try{
                if(File.Exists(HoldPath(home,g))){g.Reason="Auto-install paused after manual removal. Use Install to add this title again.";continue;}
                if(!File.Exists(zip)){warnings.Add("Auto paused. Choose the trusted ZIP again.");break;}
                if(Lossless.Active(g)){g.Reason="Auto-install paused for Lossless Scaling Auto Scale.";continue;}
                if(dynamicMode){
                    if(!Encore.Candidate(g)){g.Reason="No compatible Dynamic version detected. Try LSFG Adaptive.";continue;}
                    Encore.Install(g,zip);
                }else Package.Install(g,zip,2);
                done++;
            }catch(Exception ex){warnings.Add(g.Name+" • "+ex.Message);}
            g.Inspect();
        }
        Neural.Run(home,games,warnings);
        if(done>0)warnings.Insert(0,"Auto-installed "+(dynamicMode?"Dynamic":"2x")+" for "+done+" game(s). See Installed.");
        return done;
    }
}
