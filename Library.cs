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

partial class Deck : Form {
    static Color Ink=Color.FromArgb(15,17,23),PanelColor=Color.FromArgb(25,28,37),Mint=Color.FromArgb(185,169,255),Dim=Color.FromArgb(187,200,218),Gold=Color.FromArgb(255,201,120);
    string zip=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads",Package.ZipName);
    public static string DefaultRoot(){
        string steam=null;
        try {steam=Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam","SteamPath",null) as string;}
        catch(System.Security.SecurityException){}catch(UnauthorizedAccessException){}
        if(String.IsNullOrEmpty(steam))steam=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),"Steam");
        return Path.GetFullPath(Path.Combine(steam,"steamapps","common"));
    }
    List<Game> games=new List<Game>();
    List<string> drives=new List<string>(),extra=new List<string>();
    bool busy;
    readonly string prefs=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"FrameDeck","exclude.txt");
    Game Selected {get{return busy||list==null?null:list.SelectedItem as Game;}}
    string Home {get{return Path.GetDirectoryName(prefs);}}
    readonly Timer watch=new Timer{Interval=2000};
    readonly NotifyIcon tray=new NotifyIcon{Text=TrayLabel+"  •  Click to open",Icon=SystemIcons.Application};
    Game lastGame;
    DateTime recoveryDue;
    bool announced,primaryOnly;
    class TrayTheme:ToolStripProfessionalRenderer {
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e){e.Graphics.Clear(PanelColor);}
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e){
            if(e.Item.Selected)using(var brush=new SolidBrush(Color.FromArgb(62,53,88)))e.Graphics.FillRectangle(brush,0,0,e.Item.Width,e.Item.Height);
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e){e.TextColor=!e.Item.Enabled?Dim:e.Item.Selected?Mint:Color.White;base.OnRenderItemText(e);}
    }
    static System.Threading.EventWaitHandle wake;
    static bool playNow;
    bool preparingPlay,preparedPlay;
    DateTime nextPrep;
    const string LightTray="light-tray.txt",LightChoice="Load Play on demand v1";
    internal static bool AllowPreparation(bool trayOnly,bool loaded,bool pending,bool idle,DateTime now,DateTime due){
        return trayOnly&&!loaded&&!pending&&idle&&now>=due;
    }
    bool LightMode(){return ScalingApp.Enabled(Home,LightTray,LightChoice);}
    void TogglePreparation(){
        try{
            bool light=!LightMode();
            ScalingApp.Set(Home,light,LightTray,LightChoice);
            Notify(light?"Next sign-in: load Play on first open.":"Next sign-in: prepare Play when idle.");
        }catch(Exception e){Notify("Could not change tray preference. "+e.Message);}
    }
    // Never start a scan or wake the tray window just to prepare Play.
    // Check the current watch result on the UI thread on both sides of the worker.
    void PrepareAfterWatch(){
        if(!AllowPreparation(playNow,view!=null,preparingPlay,IdleForUpdate(),DateTime.UtcNow,nextPrep))return;
        var inventory=games;
        nextPrep=DateTime.UtcNow.AddMinutes(1);
        var worker=new System.ComponentModel.BackgroundWorker();
        worker.DoWork+=delegate(object sender,System.ComponentModel.DoWorkEventArgs args){
            args.Result=!LightMode()&&!Lossless.Running("longshot-game")&&!Lossless.Running("Longshot")&&
                !Lossless.Running("Lichii")&&!Lossless.ActiveProfileRunning()&&!InstallWatch.ActiveGame(inventory);
        };
        worker.RunWorkerCompleted+=delegate(object sender,System.ComponentModel.RunWorkerCompletedEventArgs args){
            worker.Dispose();preparingPlay=false;
            if(IsDisposed||Disposing||inventory!=games||args.Error!=null||!(bool)args.Result||
               view!=null||!IdleForUpdate())return;
            preparedPlay=true;
            InitializeStudio();
            BusyState(true);
            LayoutPreparedPlay();
        };
        preparingPlay=true;
        worker.RunWorkerAsync();
    }
    void RestoreDeck(){
        if(IsDisposed||Disposing)return;
        if(firstPlay!=null){
            if(checkingLaunch){PresentWindow(false);return;}
            FinishFirstPlay();
        }
        bool first=view==null;
        if(first){
            InitializeStudio();
            // InitializeStudio already rendered Play, including an active scan.
            BusyState(true);
            if(busy)DrawProfile(true);
        }
        bool ready=preparedPlay;
        preparedPlay=false;
        PresentWindow(first||ready);
        if(ready&&!busy&&!diskStopped&&page==PlayPage){
            if(!homePreview)ReadApps(false);
            if(refreshHome!=null)refreshHome();
        }
        if(!busy&&indexed!=games&&page==0)Filter();else FollowGame();
    }
    void MinimizeDeck(){
        if(auditToken!=null)auditToken.Cancel();
        CancelLaunch();
        if(typing!=null&&typing.IsEnabled){typing.Stop();indexed=null;}
        tray.Visible=true;Hide();
        if(!announced){
            tray.ShowBalloonTip(3000,"FrameDeck is in the tray","Click the tray icon to reopen. Encore keeps logging with the game overlay hidden.",ToolTipIcon.Info);
            announced=true;
        }
    }
    readonly RendererMonitor launchers=new RendererMonitor();
    string trayMeasurement;
    DateTime trayMeasuredAt;
    void RememberPortableCheck(RendererMonitor.Reading[] batch,DateTime now,TimeSpan age,int? generation=null){
        if(generation.HasValue&&generation.Value!=playGeneration)return;
        var reading=batch==null||batch.Length!=RendererMonitor.Count?null:batch[RendererMonitor.Portable];
        bool recent=reading!=null&&reading.Notify&&reading.Pair!=null&&!String.IsNullOrEmpty(reading.Session)&&
            !diskStopped&&age>=TimeSpan.Zero&&age<=TimeSpan.FromSeconds(2);
        // A sign-in session can have no inventory yet. Load the opt-out
        // marker only when there is a usable reading, never assume consent.
        if(recent&&shelf==null)LoadShelf();
        trayMeasurement=recent&&!diskStopped&&shelf!=null&&shelf.Remember?reading.Pair.Text:null;
        trayMeasuredAt=now;
    }
    string PortableCheckLabel(DateTime now){
        if(diskStopped||shelf==null||!shelf.Remember||now<trayMeasuredAt||now-trayMeasuredAt>=TimeSpan.FromSeconds(12))
            trayMeasurement=null;
        return trayMeasurement==null?null:"Checked "+trayMeasuredAt.ToLocalTime().ToString("T")+"\n"+trayMeasurement;
    }
    bool AllowTrayPortable(){
        return !IsDisposed&&!Disposing&&Enabled&&OwnedForms.Length==0&&!busy&&!checkingLaunch&&
            !fourOpening&&!fourRepairing&&!fourPicking&&ReportAvailable(RendererMonitor.Portable);
    }
    bool AllowPortablePlay(){
        var gpu=Hardware.Current;
        return RendererFG.OfferFour(gpu)&&AllowTrayPortable();
    }
    // Launching from the tray leaves the WPF library asleep until requested.
    // This menu never polls a process or reads a log on its own.
    bool HasTrayRecap(){
        return !diskStopped&&shelf!=null&&shelf.Remember&&measuredFour.Recap!=null;
    }
    Action AddPortableTray(ContextMenuStrip menu,Action<bool> open,Action report,Action pick,Action<string> section,Action recap){
        var group=new ToolStripMenuItem("Lichii 4×"){Available=false};
        menu.Items.Add(group);
        var list=new ToolStripDropDownMenu{BackColor=PanelColor,ForeColor=Color.White,ShowImageMargin=false,
            Font=menu.Font,Renderer=new TrayTheme()};
        group.DropDown=list;
        var measured=list.Items.Add("");
        measured.Enabled=false;
        var library=list.Items.Add("Open selected library",null,delegate{if(AllowPortablePlay())open(false);});
        var home=list.Items.Add("Start Home Menu 4×",null,delegate{if(AllowPortablePlay())open(true);});
        var details=list.Items.Add("Renderer report and files",null,delegate{if(AllowTrayPortable())report();});
        var game=list.Items.Add("Play a file…",null,delegate{if(AllowPortablePlay())pick();});
        var wait=list.Items.Add("Waiting for FrameDeck to finish…");wait.Enabled=false;
        var updates=list.Items.Add("Updates and rollback",null,delegate{
            if(AllowTrayPortable())section(LaunchPadApps.PortableUpdates);
        });
        var recovery=list.Items.Add("Files and recovery",null,delegate{
            if(AllowTrayPortable())section(LaunchPadApps.PortableRecovery);
        });
        var sessions=list.Items.Add("Last sample in Sessions",null,delegate{
            if(AllowTrayPortable()&&HasTrayRecap())recap();
        });
        var choice=list.Items.Add(LaunchPadApps.LibraryOptions,null,delegate{
            if(AllowTrayPortable())section(LaunchPadApps.LibraryOptions);
        });
        foreach(ToolStripItem item in list.Items)item.Padding=new Padding(10,6,10,6);
        Action display=delegate{
            if(menu.IsDisposed||group.IsDisposed)return;
            group.Text=group.Available?FourSummaryLabel:"Lichii 4×";
            group.AccessibleDescription=group.Available?group.Text+" "+(wait.Available?wait.Text+" ":"")+measured.Text:"";
        };
        fourTraySummary=display;
        Action sync=delegate{
            if(IsDisposed||Disposing||menu.IsDisposed||group.IsDisposed)return;
            group.Available=ReportAvailable(RendererMonitor.Portable);
            bool ready=group.Available&&AllowTrayPortable();
            details.Enabled=updates.Enabled=recovery.Enabled=choice.Enabled=ready;
            sessions.Available=group.Available&&HasTrayRecap();
            sessions.Enabled=sessions.Available&&ready;
            var gpu=Hardware.Current;
            bool play=ready&&RendererFG.OfferFour(gpu);
            library.Enabled=home.Enabled=game.Enabled=play;
            wait.Available=!play;
            wait.Text=ready?"Lichii 4× needs a desktop RTX 3080. Open the report for options.":"Waiting for FrameDeck to finish…";
            string label=group.Available?PortableCheckLabel(DateTime.UtcNow):null;
            measured.Text=label??"";
            measured.Available=label!=null;
            if(ready)ReadFourSummary();
            else if(!group.Available&&(fourSummary!=null||fourSummaryPending))InvalidateFourSummary();
            display();
        };
        menu.Opening+=delegate{sync();};
        group.DropDownOpening+=delegate{sync();};
        menu.Disposed+=delegate{if(fourTraySummary==display)fourTraySummary=null;list.Dispose();};
        return sync;
    }
    void OpenPortableReport(){
        RestoreDeck();
        CloseFind();
        if(page==1&&fourReading==null)Navigate(1);
        ShowReport(RendererMonitor.Portable);
    }
    void OpenTrayPortableSection(string key){
        RestoreDeck();
        CloseFind();
        if(!AllowTrayPortable())return;
        if(key==LaunchPadApps.LibraryOptions)ShowFourLibraryOptions();
        else ShowPortableSection(key);
    }
    void OpenTrayRecap(){
        RestoreDeck();
        CloseFind();
        if(AllowTrayPortable()&&HasTrayRecap())OpenResults(null,true);
    }
    void ShowLaunchers(object sender,EventArgs e){
        RestoreDeck();
        Navigate(1);
    }
    void OpenTrayTab(int tab){
        RestoreDeck();
        if(busy||diskStopped){Notify("Finish loading your game library first.");return;}
        var candidate=UsableEncore(lastGame)&&games.Contains(lastGame)?lastGame:UsableEncore(Selected)?Selected:games.FirstOrDefault(UsableEncore);
        if(candidate==null){Notify("Choose a verified Encore game first.");return;}
        try{ShowGame(candidate,tab);}
        catch(Exception ex){Notify(ex.Message);if(Game.DiskFault(ex))HaltMonitoring();}
    }
    bool diskStopped;
    void HaltMonitoring(){
        CancelFourRepair();
        trayMeasurement=null;
        measuredFour.Clear();UpdateFourChart(DateTime.UtcNow);
        scalingStartup=scalingQueued=false;
        GameArt.Stop();diskStopped=true;MarkWatchReady(false);CancelReads();updatePage=null;
        if(view!=null&&page==HealthPage)LibraryHealth();
        if(view!=null&&page==PlayPage)PlayHome();
        Notify("Disk error. Monitoring stopped. Exclude the affected drive before scanning again.");
    }
    void WatchGame(object sender,EventArgs e){
        PublishPulse();
        // A popup or background update may suspend the usual Play redraw.
        ExpirePlayReadings(DateTime.UtcNow);
        UpdateFourChart(DateTime.UtcNow);
        if(!diskStopped&&!busy&&!checkingLaunch&&Enabled)try{StartScalingIfDue();}
        catch(Exception ex){
            scalingStartup=scalingQueued=false;
            if(Game.DiskFault(ex)){HaltMonitoring();return;}
            Notify("Check Lossless Scaling startup in Settings.");
        }
        if((busy||diskStopped)&&view!=null&&Visible&&page==2)RefreshHealth();
        if(busy||diskStopped)return;
        if(Visible&&page==PlayPage&&!resultsOpen&&fourHomeSummary!=null&&fourHomeSummary.IsVisible)
            ReadFourSummary();
        timeline.Expire(DateTime.UtcNow);
        ObservePlay();
        PollRecomp();
        bool due=DateTime.UtcNow>=recoveryDue;
        if(due)rendererTrayDue=true;
        if(view!=null&&Visible&&finder==null)UpdateDashboard();
        if(diskStopped)return;
        RefreshAppsWhenDue();
        if(rendererTrayDue)ReadRenderers(false);
        if(due){
            recoveryDue=DateTime.UtcNow.AddSeconds(8);
            RefreshEnrollment();
            foreach(var g in games.Where(g=>!g.BrowseOnly&&VerifiedEncore(g))){
                try{
                    if(AutoNR.Pending(g)!=null&&AutoNR.Recover(g)){
                        g.Comparison.Recovered();
                        Notify(g.Name+" • Interrupted NR test restored.");
                    }
                    if(Neural.Enrolled&&AutoNR.Enabled&&Quality.Enabled&&!g.TuningPaused&&Neural.Managed(g))g.Tuning.Closed();
                }catch(Exception ex){Notify(ex.Message);g.PauseTuning(ex.Message);if(Game.DiskFault(ex)){HaltMonitoring();return;}}
            }
        }
        var active=busy||!Hardware.Current.Legacy||!Neural.Enrolled||!AutoNR.Enabled?null:Compare.Focus(games);
        if(lastGame!=null&&lastGame!=active){lastGame.Comparison.Pause();lastGame.PauseTuning();}
        lastGame=active;
        try{PollSteam();}catch(Exception ex){WatchError(ex);}
        if(active==null){
            if(steamWatch!=null||Visible)try{RefreshScaling();if(steamWatch!=null&&!readingProfiles){TrackRenderer();EnsureLossless();}}catch(Exception ex){if(Game.DiskFault(ex))HaltMonitoring();else Notify(ex.Message);}
            return;
        }
        try{
            if(active.Tuning.Held)return;
            var tuning=Quality.Enabled?active.Tuning:null;
            string msg=tuning!=null&&tuning.OwnsNR()?null:active.Comparison.Tick();
            if(tuning!=null&&msg==null&&active.Comparison.Selected.HasValue&&!active.Comparison.InProgress)
                msg=tuning.Tick();
            if(msg==null)return;
            tray.Visible=true;
            tray.ShowBalloonTip(6000,"FrameDeck   /   "+active.Name,msg,ToolTipIcon.Info);
            Notify(msg);
        }catch(Exception ex){
            active.Comparison.Pause();active.Comparison.Progress=ex.Message;active.PauseTuning(ex.Message);
            if(Game.DiskFault(ex)){HaltMonitoring();Notify("Disk error. Live monitoring stopped.");}
        }
    }
    void ToggleNeural(object sender,EventArgs e){
        if(busy)return;
        if(!Hardware.Current.Legacy||!AutoInstall.Load(Home).AllowNeural)return;
        bool enable=!Neural.Enabled(Home)||!AutoNR.Enabled;
        string msg=enable?"Enable automatic Neural Rendering tests for managed Encore games?\n\n• Install the pinned NR runtime where needed (254 MiB per game). Request preset K, hide the overlay and back up the settings.\n• Assign F7 to stats and F8 to NR unless custom bindings conflict.\n• While a supported game has focus, send its F8 shortcut, verify the change and keep the better setting. Check that F8 is free in the game.\n\nClose games before setup. Use only for permitted offline play.":"Pause Neural setup and automatic comparisons? Saved choices and shortcuts stay installed. Unfinished trials recover after game exit.";
        if(!FlowDialog.Confirm(this,"Neural Rendering tests",msg,enable?"Enable tests":"Pause tests"))return;
        try{
            Neural.Enroll(Home,enable);AutoNR.Enable(enable);UpdateAuto();
            if(enable)Scan();else Notify("Neural setup and comparisons paused.");
        }catch(Exception ex){FlowDialog.Notice(this,"Action stopped",ex.Message);}
    }
    string encoreZip=Encore.DefaultZip();
    bool SelectEncore(){
        if(File.Exists(encoreZip))return true;
        using(var d=new System.Windows.Forms.OpenFileDialog{Title="Select "+Encore.ZipName,Filter="Encore package|"+Encore.ZipName,RestoreDirectory=true}){
            if(d.ShowDialog(this)==DialogResult.OK){encoreZip=d.FileName;return true;}
        }
        if(FlowDialog.Confirm(this,"Get RTX Encore","Open the RTX Encore 2.7.0 release page? Save the original ZIP beside FrameDeck or in Downloads.","Open release"))Process.Start(Encore.Release);
        return false;
    }
    void SwitchEncore(){
        var g=Selected;
        bool coexist=Encore.KnownLayout(g);
        if(busy||g==null||!(g.EncoreReady||g.Ready||g.CanChange||coexist)||!Encore.Candidate(g))return;
        try{if(!Hardware.Current.Legacy||!SelectEncore())return;}catch(Exception ex){FlowDialog.Notice(this,"Action stopped",ex.Message);return;}
        if(coexist&&!Confirm(g,"This game already uses UE4SS or an ASI loader. Add Encore alongside it without replacing the existing mods? They can conflict. Remove Encore if the game stops working."))return;
        if(!Confirm(g,"Use RTX Encore 2.7.0 Dynamic following the game monitor? Any managed SM86 installation will be backed up for rollback. This third-party DLL runs inside the game and can crash or add lag. Only use where permitted in offline games without anti-cheat. Timing logs stay local.\n\n"+encoreZip))return;
        Execute(g,delegate{Encore.Install(g,encoreZip,coexist);AutoInstall.Hold(Home,g,false);g.Inspect();
            var notes=new List<string>();Neural.Run(Home,new[]{g},notes);
            var graphics=GameFrameSettings.Known(g)?GameFrameSettings.Configure(g,Home):"Check the in-game DLSS FG setting.";
            return "Dynamic requested. "+graphics+" Insert opens the menu.\n"+String.Join("\n",notes);});
    }
    void RestoreRuntime(bool fallback){
        var g=Selected;if(busy||g==null)return;
        string note=(g.HasEncore?"Back up and remove Encore. ":"")+(RuntimeSet.Active(g)?"Restore the original NVIDIA DLLs. ":"")+
            (fallback?"Switch to LSFG Adaptive. Lossless Scaling may restart. Turn off in-game FG.":"Leave generation off.")+
            "\n\nAuto setup will respect this choice. Close the game first.";
        if(!Confirm(g,note))return;
        Execute(g,delegate{Router.Restore(g,Home,fallback);return fallback?"LSFG Adaptive configured. Use borderless mode. FrameDeck will keep LSFG for this game. Check the overlay during play.":"Encore and runtime changes removed. Auto setup paused. "+g.Decision;});
    }
    void RemoveEncore(bool restore){
        var g=Selected;
        if(g!=null&&(RuntimeSet.Active(g)||!restore&&g.HasEncore)){RestoreRuntime(false);return;}
        if(g==null||!g.HasEncore||busy||!Confirm(g,restore?"Back up Encore and restore the previous verified SM86 installation?":"Move Encore and its settings and logs to a backup? Automatic installation will pause for this game."))return;
        Execute(g,delegate{AutoInstall.Hold(Home,g,true);string folder=Encore.Remove(g,restore);return (restore?"SM86 restored. ":"")+"Encore backup saved in\n"+folder;});
    }
    void RefreshEnrollment(){
        Neural.Enrolled=Hardware.Current.Legacy&&AutoInstall.Load(Home).AllowNeural&&Neural.Enabled(Home);
    }
    void UpdateAuto(){
        RefreshEnrollment();
        AutoNR.Load();Quality.Load();
        if(page==2)SettingsPage();
    }
    bool SetAuto(bool enable){
        if(!enable){StopWatch();AutoInstall.Save(Home,null);UpdateAuto();return true;}
        if(!Hardware.Current.Legacy){
            if(Hardware.Current.Uncertain){Notify(Hardware.Current.Guide(null));return false;}
            if(!Ask("Keep native graphics options and set up external LSFG profiles for eligible games without a detected DLSS-G plugin? Lossless Scaling may restart. Disable other frame generators first. No mod archive or game DLL changes.","External profiles only"))return false;
            AutoInstall.External(Home);UpdateAuto();return true;
        }
        if(!SelectEncore())return false;
        string note="Automatically choose the frame generator on each scan?\n\n• Use Encore Dynamic in verified offline games, including new titles.\n• On watched drives, back up and update older NVIDIA plugins when needed and enable recognized DLSS FG settings with a backup.\n• Add LSFG Adaptive profiles for eligible fallback games. Lossless Scaling may restart to load changes.\n\nOnly proceed if you trust this release and the games permit mods. Protected titles, custom profiles and excluded drives are skipped.\n\n"+encoreZip;
        if(!FlowDialog.Confirm(this,"Enable Auto setup",note,"Enable Auto setup"))return false;
        AutoInstall.Save(Home,encoreZip,true,true);UpdateAuto();return true;
    }
    void ToggleAuto(object sender,EventArgs e){
        if(busy)return;
        try{
            bool enable=!AutoInstall.Enabled(Home);
            if(!enable&&!AutoInstall.Full(Home)){
                var answer=FlowDialog.Request(this,"Auto setup","Upgrade your previous automation settings or turn them off. Cancel keeps your current settings.","Upgrade","Turn off");
                if(answer==DialogResult.Cancel)return;
                enable=answer==DialogResult.Yes;
            }
            if(!SetAuto(enable))return;
            if(enable)Scan();else Notify("Automatic installation off. Existing game files are unchanged.");
        }catch(Exception ex){FlowDialog.Notice(this,"Automatic installation",ex.Message);}
    }


    public Deck():this(null){}
    Deck(Action finishDetection){
        BackColor=StudioSurface.Back;
        if(playNow){
            // Keep the sign-in path free of WPF layout, decoding and chart work.
            Text=ReleaseLabel;announced=true;
        }
        Icon=System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath)??SystemIcons.Application;
        tray.Icon=Icon;
        if(AutoInstall.Dynamic(Home))encoreZip=AutoInstall.Read(Home)??encoreZip;else zip=AutoInstall.Read(Home)??zip;
        LoadWatch();
        if(!playNow)PrimeCatalog(finishDetection);
        // A foreground watched start can accept search while graphics
        // detection finishes. Setup and launch stay behind the adapter join.
        if(startupCatalog!=null)BeginFirstPlay();
        else{
            if(finishDetection!=null)finishDetection();
            UpdateAuto();
        }
        if(!playNow&&startupCatalog==null)InitializeStudio();
        FormClosing+=delegate(object sender,FormClosingEventArgs e){if((busy||checkingLongshotUpdate)&&e.CloseReason==CloseReason.UserClosing){e.Cancel=true;Notify("Wait for the current check to finish before closing.");}};
        var menu=new ContextMenuStrip{BackColor=PanelColor,ForeColor=Color.White,ShowImageMargin=false,Font=new Font("Segoe UI",10),Renderer=new TrayTheme()};
        menu.Items.Add("Open "+ReleaseLabel,null,delegate{RestoreDeck();});
        menu.Items.Add("Play games",null,delegate{RestoreDeck();Navigate(PlayPage);});
        AddPortableTray(menu,StartPortable,OpenPortableReport,PickPortableGame,OpenTrayPortableSection,OpenTrayRecap);
        menu.Items.Add("Setup health",null,delegate{RestoreDeck();Navigate(HealthPage);});
        menu.Items.Add("Open Lossless Scaling",null,delegate{OpenScalingApp();});
        menu.Items.Add("Game watch & settings",null,delegate{RestoreDeck();OpenSettings(0);});
        menu.Items.Add("RecompLauncher sessions",null,delegate{RestoreDeck();ShowRecomp();});
        menu.Items.Add("Check LSFG",null,delegate{RestoreDeck();ShowScaling();});
        menu.Items.Add("Launchers",null,ShowLaunchers);
        menu.Items.Add("Session report",null,delegate{OpenTrayTab(3);});
        menu.Items.Add("Auto tune results",null,delegate{OpenTrayTab(2);});
        menu.Items.Add("In-game shortcuts",null,delegate{
            try{
                if(busy){Notify("Wait for the scan to finish.");return;}
                var keys=games.Where(VerifiedEncore).Select(x=>x.Name+"\n"+Neural.Shortcuts(x,false)).ToArray();
                FlowDialog.Notice(this,"In-game shortcuts",keys.Length==0?"No managed Encore games loaded.":String.Join("\n\n",keys));
            }catch(Exception ex){MessageBox.Show(ex.Message,"In-game shortcuts");}
        });
        menu.Items.Add("Exit FrameDeck",null,delegate{if(busy)RestoreDeck();Close();});
        foreach(ToolStripItem item in menu.Items)item.Padding=new Padding(12,6,12,6);
        tray.ContextMenuStrip=menu;
        tray.MouseClick+=delegate(object sender,MouseEventArgs e){if(e.Button==MouseButtons.Left)RestoreDeck();};
        tray.BalloonTipClicked+=delegate{RestoreDeck();};
        Resize+=delegate{if(WindowState==FormWindowState.Minimized)CancelLaunch();else if(Visible)tray.Visible=false;};
        watch.Tick+=WatchGame;
        FormClosed+=delegate{ClearTrace();StopAudit();};
        FormClosed+=delegate{if(!diskStopped&&journal.Persistent&&!resultsLocked)SaveResults(true,true);};
        FormClosed+=delegate{CancelFourRepair();GameArt.Stop();rendererWatch.Dispose();StopWake();MarkWatchReady(false);CancelReads();if(typing!=null)typing.Stop();watch.Dispose();tray.Visible=false;tray.Dispose();menu.Dispose();};
        if(!playNow&&startupCatalog==null)RefreshDetails();
        Action startup=delegate{
            StartWake();
            watch.Start();
            if(playNow)MinimizeDeck();
            try{scalingStartup=ScalingApp.AtStartup(Home,diskStopped);}
            catch(Exception ex){if(Game.DiskFault(ex)){HaltMonitoring();return;}Notify("Check Lossless Scaling startup in Settings.");}
            if(!playNow)PlaceWindow(false);
            if(playNow||steamWatch!=null){
                // A normal launch with watch enabled must never run the bulk installer.
                try{
                    string steam=DefaultRoot(),drive=Path.GetPathRoot(steam);
                    if(!File.Exists(prefs)||File.ReadAllLines(prefs).Contains(drive,StringComparer.OrdinalIgnoreCase)){
                        ClearStartupPreview();
                        health.Failed=true;watchStatus="Select Drives to confirm the library before watching.";
                        Notify("Choose Drives to load your library.");return;
                    }
                    drives=steamWatch==null?new List<string>{drive}:steamWatch.Drives.ToList();primaryOnly=true;
                    LoadLibrary(true);
                }catch(Exception ex){ClearStartupPreview();health.Failed=true;if(Game.DiskFault(ex))HaltMonitoring();Notify(ex.Message);}
                return;
            }
            drives=Catalog.Volumes();
            if(!File.Exists(prefs)){drives.Clear();ChooseDrives();return;}
            try{drives=drives.Except(File.ReadAllLines(prefs),StringComparer.OrdinalIgnoreCase).ToList();Scan();}
            catch{drives.Clear();ChooseDrives();}
        };
        if(playNow){
            // Start the pump and tray without first showing a minimized window.
            if(!IsHandleCreated)CreateHandle();
            BeginInvoke(startup);
        }else Shown+=delegate{
            if(firstPlay!=null)firstPlay.Start(startup);
            else startup();
        };
    }
    string[] browseDrives=new string[0];
    internal static string[] BrowseScope(IEnumerable<string> selected,IEnumerable<string> requested){
        return selected.Intersect(requested,StringComparer.OrdinalIgnoreCase).ToArray();
    }
    bool WatchingStores {get{return steamWatch!=null&&steamWatch.Other;}}
    void ChooseDrives(){
        if(busy||checkingLaunch)return;
        var volumesFound=Catalog.Volumes();
        var current=primaryOnly?volumesFound.Except(File.ReadAllLines(prefs),StringComparer.OrdinalIgnoreCase).ToList():drives;
        bool wasAuto=AutoInstall.Enabled(Home);
        var selected=current.Count==0&&!File.Exists(prefs)?volumesFound.ToArray():current.ToArray();
        using(var d=new LibrarySetup(volumesFound.ToArray(),selected,wasAuto,wasAuto&&!AutoInstall.Full(Home),WatchingStores,browseDrives.Length!=0)){
            if(d.ShowDialog(this)!=DialogResult.OK)return;
            if(d.Automatic!=wasAuto){
                try{if(!SetAuto(d.Automatic))Notify("Auto disabled. Scan only.");}
                catch(Exception ex){FlowDialog.Notice(this,"Auto setting unchanged",ex.Message);if(wasAuto)return;}
            }
            primaryOnly=false;drives=d.Selected.ToList();
            browseDrives=d.Browse?drives.ToArray():new string[0];
            if(steamWatch!=null&&steamWatch.Drives.Any(root=>!drives.Contains(root,StringComparer.OrdinalIgnoreCase))){
                StopWatch();Notify("Steam watch stopped. Enable it in Settings to use the revised drives.");
            }
            try{
                IndexPreview.Clear(Home);
                if(d.Remember){Directory.CreateDirectory(Path.GetDirectoryName(prefs));File.WriteAllLines(prefs,volumesFound.Except(drives));}
                else if(File.Exists(prefs))File.Delete(prefs);
            }catch{FlowDialog.Notice(this,"FrameDeck","These choices apply to this session only.");}
            Scan();
        }
    }
    void Scan(){
        if(busy||checkingLaunch)return;
        if(primaryOnly){
            try{drives=Catalog.Volumes().Except(File.ReadAllLines(prefs),StringComparer.OrdinalIgnoreCase).ToList();primaryOnly=false;}
            catch(Exception ex){Notify(ex.Message);return;}
        }
        if(drives.Count==0){ChooseDrives();return;}
        LoadLibrary(false);
    }
    void FindLauncherGames(){
        if(busy||diskStopped||checkingLaunch)return;
        if(WatchingStores){HealthFilter(10);return;}
        if(!inventoryLoaded||drives.Count==0){ChooseDrives();return;}
        LoadLibrary(false,true);
    }
    InstallWatch.SetupBatch NewSetupBatch(bool browseOnly){
        if(browseOnly||steamWatch==null||diskStopped)return null;
        LoadShelf();
        return !diskStopped&&shelf!=null&&shelf.Remember?new InstallWatch.SetupBatch(steamWatch):null;
    }
    void LoadLibrary(bool trayStartup,bool browseOnly=false){
        if(busy)return;
        var previous=games;
        bool stopped=diskStopped;
        var batch=NewSetupBatch(browseOnly);
        if(!stopped&&diskStopped)return;
        var browseScope=WatchingStores||trayStartup?new string[0]:BrowseScope(drives,browseDrives);
        inventoryLoaded=false;
        var pending=trayStartup&&!stopped?startupCatalog:null;
        startupCatalog=null;
        var warnings=pending==null?new List<string>():pending.Warnings;
        profileWrite=pending==null?File.GetLastWriteTimeUtc(Lossless.FileName):pending.Profile;
        var roots=new List<string>(drives);var folders=new List<string>(extra);
        if(Selected!=null){
            preferred=Selected;
            preferredSetup=section==SetupTab;
        }
        var run=pending==null?new ScanRun():pending.Progress;
        long opening=System.Threading.Interlocked.Exchange(ref enteredMain,0);
        if(trayStartup&&view!=null&&!stopped&&steamWatch!=null&&previous.Count==0)run.AllowStart();
        if(!stopped&&previous.Count!=0)run.Preview(previous.Where(g=>
            !g.Deferred&&g.Root!=null&&roots.Any(root=>Catalog.Under(g.Root,root))),true);
        bool mounted=pending!=null&&activeScan==run&&paintScan!=null&&page==PlayPage;
        StartProgress(run);
        if(!mounted)GameArt.Stop();
        busy=true;CancelReads();
        if(!mounted&&trayStartup&&view!=null&&!stopped&&steamWatch!=null&&previous.Count==0)
            GameArt.Configure(roots,HaltMonitoring);
        if(pending==null)RetireLibrary();
        BusyState(mounted);
        if(mounted)paintScan();
        Notify((browseOnly?"Finding launcher games on ":"Checking libraries on ")+String.Join(", ",roots)+" …");
        var worker=new System.ComponentModel.BackgroundWorker();
        worker.DoWork+=delegate(object sender,System.ComponentModel.DoWorkEventArgs e){
            string steam=DefaultRoot();
            if(browseOnly){
                run.Stage("Finding launcher games");
                e.Result=OtherStores.Browse(steam,roots.ToArray(),previous);
                return;
            }
            if(!trayStartup)Hardware.Detect();
            if(trayStartup&&!roots.Contains(Path.GetPathRoot(steam),StringComparer.OrdinalIgnoreCase))
                throw new IOException("Steam moved. Review selected libraries.");
            // Discovery can overlap startup. Only read launcher indexes here,
            // never game settings. Stage notices privately until both succeed.
            var notices=new List<Game>();
            var scoped=steamWatch==null||!steamWatch.Other?null:
                roots.Intersect(steamWatch.Drives,StringComparer.OrdinalIgnoreCase).ToArray();
            var found=new List<Game>();
            List<SteamInstall> stores=null;
            Action catalogRead=()=>found=pending!=null?pending.Complete(steam,roots):
                Catalog.Scan(steam,roots,trayStartup?new List<string>():folders,warnings,!trayStartup,run);
            Action indexRead=()=>stores=OtherStores.Read(steam,scoped,notices);
            if(scoped!=null&&Environment.ProcessorCount>=4){
                long catalogDone=0,indexStart=0,indexDone=0;
                try{
                    System.Threading.Tasks.Parallel.Invoke(
                        ()=>{catalogRead();catalogDone=Stopwatch.GetTimestamp();},
                        ()=>{indexStart=Stopwatch.GetTimestamp();indexRead();indexDone=Stopwatch.GetTimestamp();});
                    run.ParallelRead(indexDone-indexStart,indexDone-catalogDone);
                }
                catch(AggregateException ex){
                    var errors=ex.Flatten().InnerExceptions;
                    throw errors.FirstOrDefault(Game.DiskFault)??errors[0];
                }
            }else catalogRead();
            if(steamWatch!=null&&steamWatch.Other){
                if(stores==null){
                    run.Stage("Reading launcher indexes",found,false);
                    indexRead();
                }
                run.Stage("Checking other launchers",found,false);
                found.AddRange(notices);
                OtherStores.MergeWithProgress(steam,found,stores,run);
            }
            if(!trayStartup){
                run.Stage("Applying your setup preferences",found,false);
                AutoInstall.Run(Home,found,warnings,batch);
            }
            run.RetireCache();
            run.Stage("Verifying graphics settings",found);
            // Only read independent presentation snapshots here. Keep writes and
            // shared profile decisions ordered after every snapshot has finished.
            Catalog.InspectGames(found,g=>{
                if(pending==null||!pending.Prepared(g))SnapshotMod(g);
                run.Advance();
            });
            run.Stage("Checking automatic scaling");
            try{
                waitingForProfiles=AdaptiveCoverage.Active(Home,steamWatch)&&!File.Exists(Lossless.FileName);
                if(run.BeginAutomation()){
                    AdaptiveCoverage.Apply(Home,steamWatch,found,found,warnings,batch:batch);
                    coverageDue=DateTime.MaxValue;
                }else{
                    // An early Play request owns this interval. The ordinary
                    // watcher will recheck activity before attempting writes.
                    coverageDue=DateTime.UtcNow.AddMinutes(1);
                }
            }catch(Exception ex){
                if(Game.DiskFault(ex))throw;
                warnings.Add("Auto LSFG will retry. "+ex.Message);
                coverageDue=DateTime.UtcNow.AddMinutes(2);
            }
            if(browseScope.Length!=0){
                run.Stage("Finding launcher games");
                try{found=OtherStores.Browse(steam,browseScope,found);}
                catch(Exception ex){if(Game.DiskFault(ex))throw;warnings.Add("Launcher search incomplete. Retry from Launchers.");}
            }
            foreach(var g in found)if(g.SavedChoice==ScalingChoice.PreferExternal||g.SavedChoice==ScalingChoice.PathChanged)g.ReadChoiceStatus(Home);
            if(trayStartup&&steamWatch!=null&&!stopped&&warnings.Count==0&&shelf!=null&&shelf.Remember&&
                roots.SequenceEqual(steamWatch.Drives,StringComparer.OrdinalIgnoreCase)){
                var revision=IndexPreview.Scope(steam,roots,steamWatch.Other);
                if(pending==null||pending.PreviewScope==revision)IndexPreview.Save(Home,revision,found,DateTime.UtcNow);
            }
            e.Result=found;
        };
        worker.RunWorkerCompleted+=delegate(object sender,System.ComponentModel.RunWorkerCompletedEventArgs e){
            worker.Dispose();
            if(IsDisposed)return;
            if(e.Error!=null)GameArt.Stop();
            games=e.Error==null?(List<Game>)e.Result:browseOnly?previous:new List<Game>();
            failedChecks.IntersectWith(games);
            RefreshEnrollment();
            if(e.Error==null){diskStopped=false;inventoryLoaded=true;GameArt.Configure(roots,HaltMonitoring);}
            else if(Game.DiskFault(e.Error))HaltMonitoring();
            else if(browseOnly)inventoryLoaded=true;
            else if(steamWatch!=null){
                steamWatch.RememberResults(false);steamWatch=null;
                watchStatus="Review your library before enabling Steam watch again.";MarkWatchReady(false);
            }
            if(browseOnly&&e.Error==null){
                browseDrives=roots.ToArray();
                int total=games.Count(g=>g.BrowseOnly);
                warnings.Add(total==0?"No new launcher games found on the selected drives. Check Manage libraries.":total+" launcher entries in library-only mode.");
                if(total>0&&Visible&&view!=null&&page!=2){
                    filter=10;filling=true;search.Clear();filling=false;Navigate(0);
                }
            }
            if(e.Error==null&&batch!=null&&batch.Any&&steamWatch!=null&&!diskStopped&&shelf!=null){
                steamWatch.RememberResults(shelf.Remember);
                batch.Publish(steamWatch,shelf.Remember);
            }
            bool focused=page==PlayPage&&homeSearch!=null&&homeSearch.IsKeyboardFocused;
            EndProgress(run,e.Error,warnings);
            busy=false;BusyState();
            if(firstPlay!=null&&!checkingLaunch)FinishFirstPlay();
            if(focused&&homeSearch!=null){homeSearch.Focus();homeSearch.CaretIndex=homeSearch.Text.Length;}
            Notify(e.Error!=null?(Game.DiskFault(e.Error)?"Disk error. Scan stopped. Exclude the affected drive before retrying. ":"")+e.Error.Message:warnings.Count>0?String.Join(" · ",warnings.Take(2)):"");
            // First Play already has its own verified rows. Build the hidden
            // Library list and read its selected profile only on first use.
            if(view!=null&&Visible&&(!trayStartup||page==0))Filter();
            if(e.Error==null&&Visible&&view!=null&&page==PlayPage&&!checkingLaunch){
                var surface=view;
                surface.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(delegate{
                    if(!IsDisposed&&Visible&&view==surface&&lastScan==run&&activeScan==null&&!busy&&
                        page==PlayPage&&firstPlay==null&&inventoryLoaded&&homeSearch!=null&&homeSearch.IsVisible)
                        run.PlayCallback(opening,System.Diagnostics.Stopwatch.GetTimestamp());
                }));
            }
        };
        worker.RunWorkerAsync();
    }
    // This snapshot is presentation-only. Mutating actions always check the
    // actual files and game identity through Package and Encore again.
    internal static void SnapshotMod(Game g){
        g.ReadChoiceStatus(RuntimeSet.Home);
        g.CheckGeneration();
        g.RestoreOriginals=!g.HasEncore&&RuntimeSet.Active(g);
        g.ListedManaged=!g.Deferred&&!g.HasEncore&&g.Dir!=null&&
            (g.Current!=0||g.CanChange||Package.Managed(g));
    }
    internal static bool VerifiedEncore(Game g){
        return g!=null&&g.HasEncore&&!g.Blocked&&!g.Deferred&&!g.Incomplete&&g.Info.Eligible;
    }
    internal static bool UsableEncore(Game g){return Hardware.Current.Legacy&&VerifiedEncore(g)&&!g.BrowseOnly;}
    void RefreshGame(Game g){
        if(busy||!games.Contains(g))return;
        try{
            g.Inspect(true);SnapshotMod(g);
            var ls=File.Exists(Lossless.FileName)?new Lossless(Lossless.FileName):null;
            g.AutoScaleScope=AdaptiveCoverage.Active(Home,steamWatch)&&AdaptiveCoverage.Scope(Home,steamWatch,g,ls);
            g.ReadProfile(ls);g.ReadChoiceStatus(Home);
        }catch(Exception ex){if(Game.DiskFault(ex)){HaltMonitoring();return;}Notify(ex.Message);}
        indexed=null;Filter();
    }
    void Browse(object sender,EventArgs e){
        if(busy)return;
        using(var d=new FolderBrowserDialog{Description="Choose a local Steam library or parent folder of games.",ShowNewFolderButton=false}){
            if(d.ShowDialog()!=DialogResult.OK)return;
            if(!drives.Any(r=>Catalog.Under(d.SelectedPath,r))||Directory.GetParent(d.SelectedPath)==null){
                FlowDialog.Notice(this,"FrameDeck","Use Drives to enable the local disk, then choose a library folder.");return;
            }
            if(!extra.Contains(d.SelectedPath))extra.Add(d.SelectedPath);
            filling=true;search.Clear();filling=false;filter=0;Scan();
        }
    }
    static string Drive(Game g){return Path.GetPathRoot(g.Library??g.Root??"").TrimEnd('\\');}
    internal static string Badge(Game g){
        if(g.RestoreOriginals)return "Restore originals";
        if(g.Current<0)return "Restore trial";
        if(g.ReviewLaunch)return g.HasEncore&&Hardware.Current.Legacy?"Check Encore":"Review mod";
        if(g.RecompListing)return "Check location";
        if(g.RecompCrash)return "Launch failed";
        if(g.Recomp&&!g.ReviewScaling){
            if(g.Incomplete||g.Blocked)return "Check files";
            if(g.Exe==null)return "Awaiting setup";
            if(g.RecompMode=="native")return g.ManagedSR&&g.FoundSR?"DLSS + in-game FG":"In-game FG";
        }
        if(g.BrowseOnly&&g.External==""&&!g.HasEncore&&!g.ListedManaged){
            if(g.Incomplete)return "Check files";
            if(g.Blocked||g.Info.Protected)return "Protected";
            if(GamePlay.Route(g)!=null)return g.Platform+"  ·  Play";
            return LaunchPadApps.Picker(g)??"Library only";
        }
        if(!Hardware.Current.Legacy&&g.FoundFG&&Hardware.Current.Native&&!g.HasEncore&&!g.Blocked&&!g.Incomplete&&!g.Deferred&&g.External=="")return "Native DLSS-G candidate";
        if(g.Scaling!=null&&g.Scaling.ExternalOnly)return "LSFG "+g.Scaling.Target+"  ·  Auto Scale";
        if(g.ManualScaling)return "LSFG "+g.Scaling.Target+(g.AutoScaleScope?"  ·  Check loader":"  ·  Manual start");
        if(g.ReviewScaling)return g.HasEncore?"Check Encore + LSFG":"Check LSFG";
        if(g.External!="")return g.External+(g.Deferred?" (cached)":"");
        if(g.Deferred)return "Cached";
        if(!Hardware.Current.Legacy&&(g.EncoreReady||g.Ready))return Hardware.Current.Uncertain?"Check GPU":"Game settings";
        if(g.HasEncore)return VerifiedEncore(g)?"RTX Encore":"Check Encore";
        if(g.ListedManaged||g.Current!=0||g.CanChange)return g.Current==0?"Check files":g.Current<0?"Trial active":"Installed "+TrialResult.Name(g.Current);
        if(g.EncoreReady)return "Encore ready";
        if(g.Upgrade!=null)return "NVIDIA update available";
        if(g.Ready)return "Can install";
        if(g.FoundFG)return "FG blocked";
        return g.FoundSR?"SR only":"No FG";
    }
    void RefreshDetails(bool reset=true){
        if(busy||view==null)return;
        var g=Selected;bool installed=Package.Managed(g),canEdit=installed&&g.CanChange;
        bool coexist=Encore.KnownLayout(g);
        bool dynamicEligible=g!=null&&(g.Ready||coexist)&&Encore.Candidate(g);

        if(reset){
            factor.Items.Clear();
            if(installed)factor.Items.Add("Off");
            factor.Items.AddRange(new[]{"2×","3×","4×"});
            if(installed)factor.Items.Add("Game");
            if(dynamicEligible)factor.Items.Add("Dynamic");
            factor.SelectedIndex=canEdit?g.Current-1:installed?1:dynamicEligible?3:0;
        }
        lsfg.Enabled=!busy&&g!=null&&!g.Deferred&&g.Root!=null&&g.Current>=0&&g.AppId!="993090"&&(!g.Recomp||g.External!=""||g.ExternalTarget);

        benchmark.Enabled=!busy&&installed&&(canEdit||g.Current<0);
        benchmark.Text=installed&&g.Current<0?"Restore trial":"Benchmark";

        reason.Text=g==null?"Clear your search or review the Drives selection.":g.Reason;
        activity.Text=g==null?"":installed?g.Activity:g.Ready?(File.Exists(zip)?"Package: "+Path.GetFileName(zip)+" • verified on install":"Choose "+Package.ZipName):"";
        location.Text=g==null?"":g.Exe??g.Root??g.Library;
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

        if(g!=null&&!installed&&!g.Deferred)activity.Text=Encore.DynamicReason(g);
        if(dynamicEligible&&factor.SelectedIndex==3){
            primary.Text="Install Encore";primary.Enabled=!busy;
            if(coexist){
                primary.Text="Add Encore alongside";factor.Enabled=false;
                reason.Text="Existing mods detected. You can add Encore separately. Check compatibility in game and use Remove mod for rollback.";
            }
        }
        if(g!=null&&g.External!=""&&!g.HasEncore){
            if(!installed){
                primary.Text="LSFG settings";primary.Enabled=lsfg.Enabled;
                factor.Enabled=factor.Visible=choose.Visible=false;
                if(g.Recomp&&g.RecompMode!="off")reason.Text="Check Auto Scale in Lossless Scaling. A saved rule can still run while that app is open.";
                else if(!g.Deferred)reason.Text="Use windowed or borderless mode and turn off other frame generation. Check the Lossless Scaling overlay to confirm generated frames.";
                else activity.Text="Cached profile. The executable was not rechecked.";
            }
        }
        if(g!=null&&g.EncoreReady&&g.External==""){
            factor.Visible=choose.Visible=factor.Enabled=false;
            primary.Text="Install Encore Dynamic";primary.Enabled=true;
        }
        if(g!=null&&g.HasEncore){
            activity.Text=g.Activity;
            primary.Text="Live results   /   Auto NR";primary.Enabled=VerifiedEncore(g);
            undo.Text="Restore SM86";undo.Enabled=!busy&&g.CanRestore;
            remove.Enabled=!busy&&g.Exe!=null;
            choose.Visible=true;choose.Text="Use LSFG";choose.Enabled=VerifiedEncore(g);
            benchmark.Text="Auto tune";benchmark.Enabled=VerifiedEncore(g);
        }
        if(RuntimeSet.Active(g)){
            undo.Text="Restore originals";undo.Enabled=!busy;
            if(!g.HasEncore){activity.Text="Unfinished update. Restore the originals before playing.";primary.Enabled=factor.Enabled=false;}
            else activity.Text="NVIDIA set upgraded   /   "+g.Activity;
        }
        if(g!=null&&g.Decision!=""&&!g.HasEncore&&!g.Deferred&&g.External=="")reason.Text=g.Decision;
        if(g!=null&&g.Recomp)activity.Text="";
        if(CanResume(g)){undo.Text=AutoInstall.Enabled(Home)?"Resume auto":"Clear choice";undo.Enabled=!busy;}
        if(!Hardware.Current.Legacy&&g!=null){
            choose.Enabled=choose.Visible=factor.Visible=factor.Enabled=false;
            if(Hardware.Current.ReviewMod(g)){
                primary.Enabled=false;
                reason.Text=Hardware.Current.Guide(g);
                if(g.Current>=0)activity.Text="";
            }else if(g.External=="")primary.Enabled=false;
            if(g.Current>=0)benchmark.Enabled=false;
            if(!g.Deferred&&!g.Recomp&&g.External==""&&!g.HasEncore&&!installed&&!g.Blocked&&!g.Incomplete){
                reason.Text=Hardware.Current.Guide(g);activity.Text="";
            }
        }
        if(g!=null&&g.BrowseOnly){
            primary.Enabled=choose.Enabled=factor.Enabled=factor.Visible=lsfg.Enabled=false;
            if(!g.RestoreOriginals)undo.Enabled=false;
            lsfg.Enabled=g.CanSelectExternal||!g.Deferred&&g.External!="";
            if(g.Current>=0)benchmark.Enabled=false;
            if(!g.ReviewLaunch&&!g.RecompListing){
                reason.Text=Hardware.Current.Guide(g);activity.Text="";
            }
        }
        DrawProfile(reset);
    }
    bool CanResume(Game g){
        return g!=null&&!g.BrowseOnly&&!g.Deferred&&!g.HasEncore&&!Package.Managed(g)&&!RuntimeSet.Active(g)&&
            !String.IsNullOrEmpty(g.AppId)&&g.AppId.All(Char.IsDigit)&&AutoInstall.Held(Home,g);
    }
    void ResumeAuto(){
        var g=Selected;
        if(busy||!CanResume(g))return;
        bool enabled=AutoInstall.Enabled(Home);
        string prompt=enabled?"Let Auto setup choose again for this game? The next scan can replace its LSFG profile with a compatible mod if you enabled automatic mod installation. This rescans your selected libraries.":
            "Forget this game's preference? Auto setup will stay off. If you enable it later, FrameDeck can choose a generator for this game.";
        try{
            var clear=AutoInstall.PrepareResume(Home,g);
            if(!Confirm(g,prompt))return;
            if(busy||checkingLaunch||diskStopped||Selected!=g||!CanResume(g)||enabled!=AutoInstall.Enabled(Home)){
                Notify("Setup changed. Review the current choice before continuing.");return;
            }
            clear();
            g.ReadChoiceStatus(Home);Reconsider(g);
            if(enabled)Scan();else RefreshDetails(false);
        }catch(Exception ex){FlowDialog.Notice(this,"Action stopped",ex.Message);}
    }
    void OpenLossless(object sender,EventArgs e){
        var g=Selected;if(busy||checkingLaunch||diskStopped||g==null||g.Deferred||!lsfg.Enabled)return;
        if(g.HasEncore){RestoreRuntime(true);return;}
        try{using(var dialog=new Fallback(g))dialog.ShowDialog(this);}
        catch(Exception ex){FlowDialog.Notice(this,"LSFG Adaptive",ex.Message);}
        finally{RefreshGame(g);}
    }
    void RunBenchmark(object sender,EventArgs e){
        var g=Selected;if(busy||g==null)return;
        if(g.HasEncore){
            try{Section(2);}
            catch(Exception ex){FlowDialog.Notice(this,"Action stopped",ex.Message);}
            return;
        }
        if(!Package.Managed(g))return;
        try{using(var dialog=new Benchmark(g,Home))dialog.ShowDialog(this);}
        catch(Exception ex){FlowDialog.Notice(this,"Benchmark",ex.Message);}
        finally{RefreshGame(g);}
    }
    void OpenFolder(object sender,EventArgs e){
        var g=Selected;
        if(g==null||g.Deferred)return;
        try{string path=g.Dir??g.Root;Game.CheckPath(path);if(Directory.Exists(path))Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),"\""+path+"\"");}
        catch(Exception ex){FlowDialog.Notice(this,"Action stopped",ex.Message);}
    }
    void Pick(object sender,EventArgs e){
        using(var d=new System.Windows.Forms.OpenFileDialog{Filter="Mod archive (*.zip)|*.zip",Title="Select "+Package.ZipName})
            if(d.ShowDialog()==DialogResult.OK){
                try{
                    if(AutoInstall.Read(Home)!=null&&!AutoInstall.Dynamic(Home))AutoInstall.Save(Home,d.FileName);
                    zip=d.FileName;RefreshDetails(false);
                }catch(Exception ex){FlowDialog.Notice(this,"ZIP unchanged",ex.Message);}
            }
    }
    void OpenNvidia(object sender,EventArgs e){
        string file=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),@"NVIDIA Corporation\NVIDIA App\CEF\NVIDIA App.exe");
        try{if(!File.Exists(file))throw new IOException();Process.Start(file);}
        catch{FlowDialog.Notice(this,"FrameDeck","Open NVIDIA App from the Start menu, then select Graphics.");}
    }
    bool Confirm(Game g,string question){
        return FlowDialog.Confirm(this,g.Name,question+(g.Exe==null?"":"\n\n"+g.Exe),"Continue");
    }
    void Execute(Game g,Func<string> action){
        try{UseWaitCursor=true;string msg=action();UseWaitCursor=false;if(msg!=null)FlowDialog.Notice(this,g.Name,msg);}
        catch(Exception ex){FlowDialog.Notice(this,"Operation stopped",ex.Message);}
        finally{UseWaitCursor=false;g.Decision="";RefreshGame(g);}
    }
    void Apply(object sender,EventArgs e){
        var g=Selected;if(busy||g==null)return;
        if(g.HasEncore){Section(1);return;}
        if(Package.Managed(g)){Change(false);return;}
        if(g.External!=""){OpenLossless(sender,e);return;}
        if(!Hardware.Current.Legacy)return;
        if(g.EncoreReady||factor.SelectedIndex==3){SwitchEncore();return;}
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
    static long enteredMain;
    [STAThread] public static void Main(){
        enteredMain=System.Diagnostics.Stopwatch.GetTimestamp();
        var args=Environment.GetCommandLineArgs().Skip(1).ToArray();
        if(args.Any(a=>a.StartsWith(RendererFG.FourLaunch,StringComparison.Ordinal))){
            Environment.ExitCode=RendererFG.FourCommand(args,message=>MessageBox.Show(message,"FrameDeck · Lichii 4×"));return;
        }
        if(args.Contains("--health")){
            Environment.ExitCode=args.Length==1?MonitorHealth.Bounded(()=>MonitorHealth.Check(true),60000):2;
            return;
        }
        if(args.Contains("--version")){
            if(args.Length!=1){Environment.ExitCode=2;return;}
            Console.WriteLine(FileIdentity.Replace(" · ", " / "));return;
        }
        if(args.Length==1&&args[0]=="--list-launchers"){
            foreach(var name in LaunchPadApps.Find().Keys)Console.WriteLine(name);
            return;
        }
        if(args.Any(a=>a.StartsWith("--longshot-",StringComparison.Ordinal))){
            Environment.ExitCode=Longshot.Command(args);return;
        }
        if(args.Contains("--hardware")){
            if(args.Length!=1){Environment.ExitCode=2;return;}
            Environment.ExitCode=MonitorHealth.Bounded(Hardware.Report,6000);return;
        }
        if(args.Contains("--check")||args.Contains("--exit-if-idle")||args.Contains("--status")){
            Environment.ExitCode=args.Length!=1?2:args[0]=="--check"?
                MonitorHealth.Bounded(MonitorHealth.Check,45000):MonitorHealth.Bounded(()=>IdleRequest.Contact(args[0]=="--exit-if-idle"),6000);
            return;
        }
        // Keep the v7 event name so older shortcuts wake the current monitor.
        bool first;
        using(var signal=new System.Threading.EventWaitHandle(false,System.Threading.EventResetMode.AutoReset,@"Local\FrameDeck7.Open",out first)){
            playNow=Environment.GetCommandLineArgs().Skip(1).Contains("--primary-tray");
            if(!first){
                if(!playNow){TransferActivation();signal.Set();}
                return;
            }
            var finishDetection=Hardware.BeginDetection();
            wake=signal;
            EnableDpi();Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);Application.Run(new Deck(finishDetection));
        }
    }
}



// Local opt-in. Never use a cached, mixed-mode, unreviewed, or already installed title.
static partial class AutoInstall {
    const string ExternalConsent="FrameDeck / external profiles only / v1";
    const string DynamicConsent="FrameDeck / RTX Encore 2.7.0 / automatic Dynamic";
    const string Consent="FrameDeck / SM86 0.4.2 / automatic 2x";
    internal sealed class Preference {
        internal readonly string Kind,Zip;
        internal Preference(string kind,string zip=null){Kind=kind;Zip=zip;}
        internal bool Invalid {get{return Kind==null;}}
        internal bool External {get{return Kind==ExternalConsent;}}
        internal bool Full {get{return External||Kind==Router.Consent;}}
        internal bool Dynamic {get{return Kind==DynamicConsent||Kind==Router.Consent;}}
        internal bool Enabled {get{return External||Zip!=null;}}
        // Neural setup has its own opt-in, but an invalid file cannot lift an external-only restriction.
        internal bool AllowNeural {get{return !Invalid&&!External;}}
        internal bool Matches(string home){
            var now=Load(home);
            return Enabled&&now.Kind==Kind&&now.Zip==Zip;
        }
    }
    static bool ArchivePath(string path){
        return path!=null&&path.Length<=4096&&System.Text.RegularExpressions.Regex.IsMatch(path,@"\A[A-Za-z]:\\")&&
            path.EndsWith(".zip",StringComparison.OrdinalIgnoreCase)&&
            path.Substring(3).Split('\\').All(x=>x.Length>0&&x==x.Trim()&&!x.EndsWith(".")&&x.IndexOfAny(Path.GetInvalidFileNameChars())<0);
    }
    internal static Preference Load(string home){
        try{
            string file=Path.Combine(home,"auto.txt");
            var flags=File.GetAttributes(file);
            if((flags&(FileAttributes.Directory|FileAttributes.ReparsePoint|FileAttributes.Offline|FileAttributes.System))!=0||
               new FileInfo(file).Length>16384)return new Preference(null);
            Game.CheckPath(home);
            var lines=File.ReadAllLines(file);
            if(lines.Length==1&&lines[0]==ExternalConsent)return new Preference(ExternalConsent);
            if(lines.Length==2&&(lines[0]==Consent||lines[0]==DynamicConsent||lines[0]==Router.Consent)&&ArchivePath(lines[1]))
                return new Preference(lines[0],lines[1]);
        }catch(FileNotFoundException){return new Preference("");}
        catch(DirectoryNotFoundException){return new Preference("");}
        catch(IOException){}catch(UnauthorizedAccessException){}
        return new Preference(null);
    }
    public static bool ExternalOnly(string home){return Load(home).External;}
    public static bool Enabled(string home){return Load(home).Enabled;}
    public static bool Full(string home){return Load(home).Full;}
    public static bool Dynamic(string home){return Load(home).Dynamic;}
    public static string Read(string home){return Load(home).Zip;}
    public static void External(string home){Store(home,new[]{ExternalConsent});}
    static void Store(string home,string[] lines){
        Directory.CreateDirectory(home);Game.CheckPath(home);
        string file=Path.Combine(home,"auto.txt"),temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            File.WriteAllLines(temp,lines);
            if(SteamInstall.Regular(file))File.Replace(temp,file,null);
            else File.Move(temp,file);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    public static void Save(string home,string zip,bool dynamicMode=false,bool full=false){
        string file=Path.Combine(home,"auto.txt");
        if(zip==null){File.Delete(file);return;}
        if(!ArchivePath(zip)||!File.Exists(zip))throw new IOException("Choose a local ZIP archive before enabling automatic installs.");
        if(dynamicMode||full)Encore.CheckZip(zip);else Package.CheckArchive(zip);
        Store(home,new[]{full?Router.Consent:dynamicMode?DynamicConsent:Consent,zip});
    }
    public static int Run(string home,List<Game> games,List<string> warnings,InstallWatch.SetupBatch batch=null){
        if(games.Any(g=>g.BrowseOnly))games=games.Where(g=>!g.BrowseOnly).ToList();
        var preference=Load(home);
        if(preference.Invalid){warnings.Add("Auto setup paused. Review the saved preference in Settings.");return 0;}
        string zip=preference.Zip;
        if(preference.External)return Router.Run(home,null,games,warnings,false,batch);
        if(!Hardware.Current.Legacy&&!preference.Full)return 0;
        if(zip==null){Neural.Run(home,games,warnings);return 0;}
        if(preference.Full){
            int changed=Router.Run(home,zip,games,warnings,false,batch);
            Neural.Run(home,games,warnings);
            return changed;
        }
        bool dynamicMode=preference.Dynamic;
        int done=0;
        foreach(var g in games){
            if(!g.Ready||g.Deferred||Package.Managed(g)||!g.Info.Eligible||g.Blocked||g.Incomplete||!g.FoundFG)continue;
            try{
                if(!preference.Matches(home)){warnings.Add("Auto setup changed. Scan again.");break;}
                if(Held(home,g)){g.Reason="Manual choice preserved. Automatic mod installation is paused.";continue;}
                if(g.TuningPaused){g.Reason="Tuning paused. No automatic setup changes.";continue;}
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
