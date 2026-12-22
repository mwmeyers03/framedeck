using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Input;
using System.Windows.Automation;
using Forms=System.Windows.Forms;
using W=System.Windows;
using Ui=System.Windows.Controls;
using Media=System.Windows.Media;

partial class Game : System.ComponentModel.INotifyPropertyChanged {
    internal bool ListedManaged;
    internal string ModeLabel {get{return RecompListing?"Location unverified":Recomp&&RecompMode=="native"?"Built-in generation":Launcher==null?Info.Mode:Blocked?"Protected":Incomplete?"Incomplete scan":Info.Eligible?"Offline likely":External!=""||ExternalTarget?"External only":"Renderer unverified";}}
    // Assigned only to the current library view. Never change the catalog
    // title used by launch routes, profile matching, artwork or history.
    internal const string InstallationSeparator="   ·   ";
    string installationDetail="";
    internal string InstallationDetail {get{return installationDetail;}}
    internal bool SetInstallationDetail(string value){
        value=value??"";
        if(InstallationDetail==value)return false;
        installationDetail=value;
        var changed=PropertyChanged;
        if(changed!=null){
            changed(this,new System.ComponentModel.PropertyChangedEventArgs("CardName"));
            changed(this,new System.ComponentModel.PropertyChangedEventArgs("CardSubtitle"));
            changed(this,new System.ComponentModel.PropertyChangedEventArgs("LibraryStatus"));
        }
        return true;
    }
    internal string InstallationTag {get{return InstallationDetail==""?"":InstallationDetail.Substring(InstallationSeparator.Length);}}
    public string CardName {get{return InstallationDetail==""?Name:Name+InstallationDetail;}}
    public string CardSubtitle {get{return InstallationDetail==""?CardStatus:InstallationTag+InstallationSeparator+CardStatus;}}
    string encoreSummary,encoreColor;
    public string LibraryStatus {get{return encoreSummary??CardSubtitle;}}
    public string LibraryDot {get{return encoreColor??Dot;}}
    internal void ShowEncore(SetupResult entry){
        string caption=null,color=null;
        if(entry!=null){
            caption=(InstallationDetail==""?"":InstallationTag+InstallationSeparator)+
                (entry.Group==SetupGroup.Configured?entry.Title:"Encore  ·  "+entry.Title);
            color=entry.Group==SetupGroup.Configured?"#91EBA9":entry.Group==SetupGroup.Play?"#B8B1FF":"#FFBD82";
        }
        if(caption==encoreSummary&&color==encoreColor)return;
        encoreSummary=caption;encoreColor=color;
        var changed=PropertyChanged;
        if(changed!=null){
            changed(this,new System.ComponentModel.PropertyChangedEventArgs("LibraryStatus"));
            changed(this,new System.ComponentModel.PropertyChangedEventArgs("LibraryDot"));
        }
    }
    public string Dot {get{return Deferred?"#777F94":RecompCrash||ReviewScaling||ReviewLaunch?"#FFBD82":HasEncore||Recomp&&RecompMode=="native"||External!=""||CanChange?"#91EBA9":Ready||EncoreReady||Upgrade!=null?"#B8B1FF":Blocked?"#FFBD82":"#828A9D";}}
    public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;
    internal void RefreshArtwork(){
        var changed=PropertyChanged;
        if(changed!=null)changed(this,new System.ComponentModel.PropertyChangedEventArgs("Artwork"));
    }
    public ImageSource Artwork {get{return GameArt.Read(this,false,image=>RefreshArtwork());}}
}

partial class Deck {
    internal sealed class Option {
        public string Text="";
        public bool Enabled,Visible=true;
    }
    sealed class Factors {
        public List<string> Items=new List<string>();
        public int SelectedIndex;
        public bool Enabled,Visible=true;
    }
    readonly Factors factor=new Factors();
    readonly Option reason=new Option(),activity=new Option(),location=new Option();
    readonly Option lsfg=new Option(),benchmark=new Option(),primary=new Option(),undo=new Option(),remove=new Option(),choose=new Option(),open=new Option();
    internal Grid view;
    Ui.ListBox list;
    TextBox search;
    TextBlock count;
    StackPanel body,globalBody;
    int filter,page,section;
    bool filling;
    readonly List<Button> navigation=new List<Button>();
    readonly List<Button> scanning=new List<Button>();
    static readonly Brush White=InkBrush("#F5F5FA"),Muted=InkBrush("#BEC2D8"),Subtle=InkBrush("#939BB1"),Purple=InkBrush("#B8B1FF"),Surface=InkBrush("#1B1D2C"),LineColor=InkBrush("#393C52"),Green=InkBrush("#91EBA9"),Amber=InkBrush("#FFD397"),ClearBrush=Brushes.Transparent,Dark=InkBrush("#10111C");
    static class ThemeColors {
        internal static readonly Dictionary<string,Brush> Cache=new Dictionary<string,Brush>();
    }
    static Brush InkBrush(string hex){
        lock(ThemeColors.Cache){
            Brush brush;
            if(ThemeColors.Cache.TryGetValue(hex,out brush))return brush;
            brush=(SolidColorBrush)new BrushConverter().ConvertFromString(hex);
            brush.Freeze();
            if(ThemeColors.Cache.Count<256)ThemeColors.Cache.Add(hex,brush);
            return brush;
        }
    }
    T Get<T>(string name) where T:class{return (T)view.FindName(name);}
    static T Put<T>(Panel parent,T child) where T:UIElement{parent.Children.Add(child);return child;}
    static StackPanel Stack(bool row=false){return new StackPanel{Orientation=row?Orientation.Horizontal:Orientation.Vertical};}
    static TextBlock Txt(string text,double size=14,Brush brush=null,bool bold=false){
        return new TextBlock{Text=text??"",FontSize=size,Foreground=brush??White,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap};
    }
    static TextBlock Glyph(string icon,double size=16,Brush brush=null){
        var t=Txt(icon,size,brush);t.FontFamily=new Media.FontFamily("Segoe MDL2 Assets");t.TextWrapping=TextWrapping.NoWrap;return t;
    }
    static Border Box(UIElement child,double pad=20,Brush color=null,int radius=14){
        return new Border{Child=child,Padding=new Thickness(pad),CornerRadius=new CornerRadius(radius),Background=color??Surface,BorderBrush=LineColor,BorderThickness=new Thickness(1)};
    }
    static Grid Columns(double first=1,double second=1){
        var grid=new Grid();grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(first,GridUnitType.Star)});
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(second,GridUnitType.Star)});return grid;
    }
    static DockPanel Pair(UIElement left,UIElement right){
        var row=new DockPanel();DockPanel.SetDock(right,System.Windows.Controls.Dock.Right);Put(row,right);Put(row,left);return row;
    }
    static void Gap(Panel panel,double height=14){Put(panel,new Border{Height=height});}
    static void Divider(Panel panel,double margin=12){Put(panel,new Border{Background=LineColor,Height=1,Margin=new Thickness(0,margin,0,margin)});}
    Button Btn(string name,string icon,Action action,bool accent=false,bool quiet=false,string tip=null){
        var content=Stack(true);
        if(icon!=null){var mark=Put(content,Glyph(icon,16));mark.ClearValue(TextBlock.ForegroundProperty);if(name!="")mark.Margin=new Thickness(0,0,9,0);}
        if(name!="")Put(content,new TextBlock{Text=name,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.NoWrap});
        var b=new Button{Content=content,VerticalAlignment=VerticalAlignment.Center,IsEnabled=action!=null};
        if(accent){b.Background=Purple;b.Foreground=Dark;}
        if(quiet){b.Background=ClearBrush;b.Foreground=Muted;}
        if(tip!=null)b.ToolTip=tip;
        if(name=="")b.Padding=new Thickness(9);
        AutomationProperties.SetName(b,name==""?tip??"Action":name);
        if(action!=null)b.Click+=delegate{try{action();}catch(Exception e){Notify(e.Message);}};
        return b;
    }
    LaunchCheck launchCheck;
    bool checkingLaunch {get{return launchCheck!=null;}}
    DateTime lastLaunch;
    LaunchCheck BeginLaunch(string message){
        launchCheck=new LaunchCheck(page,page==0?Selected:null);
        if(firstPlay!=null){
            firstPlay.Checking(true);
            Notify(message+"    ·    Esc to cancel");
            return launchCheck;
        }
        body.IsEnabled=globalBody.IsEnabled=false;
        Notify(message+"    ·    Esc to cancel");
        var cancel=Get<Button>("cancelCheck");
        ShowPart(Get<Button>("dismiss"),false);ShowPart(cancel,true);cancel.Focus();
        return launchCheck;
    }
    void CancelLaunch(){
        if(launchCheck==null||!launchCheck.Cancel())return;
        // Search can resume immediately. A second launch still has to wait
        // for the owner of this check to drain and report any disk fault.
        if(firstPlay!=null)firstPlay.Checking(false);
        Notify("Cancelled. Waiting for the current read to finish.");
    }
    bool FinishLaunch(LaunchCheck request,ScanRun early=null){
        if(request!=launchCheck||IsDisposed||Disposing)return false;
        launchCheck=null;
        if(firstPlay!=null)firstPlay.Checking(false);
        else{
            body.IsEnabled=globalBody.IsEnabled=true;
            var cancel=Get<Button>("cancelCheck");
            if(cancel.IsKeyboardFocused){
                if(!request.Cancelled||page!=PlayPage||homeSearch==null||!homeSearch.IsVisible||
                    !homeSearch.Focus())navigation[page].Focus();
            }
            ShowPart(cancel,false);ShowPart(Get<Button>("dismiss"),true);
        }
        bool allowed=request.Finish(page,page==0?Selected:null,(!busy||early!=null&&early==activeScan)&&!diskStopped&&Enabled&&Visible&&
            WindowState!=Forms.FormWindowState.Minimized&&finder==null&&OwnedForms.Length==0);
        if(!diskStopped&&(!busy||early!=null&&!allowed))
            Notify(allowed?"":!request.Cancelled&&request.Expired?
                "Verification took too long. Check the drive and try Play again.":"Action cancelled.");
        return allowed;
    }
    bool RefreshHardwareIfChanged(Hardware before){
        if(before.SameAdapter(Hardware.Current))return false;
        foreach(var g in games)g.ForgetTuningOutput();
        RefreshEnrollment();
        indexed=null;
        if(!busy&&!diskStopped&&view!=null&&Visible){
            CloseFind();Filter();BusyState();
            Notify("GPU detection changed. Review the refreshed options before continuing.");
        }
        return true;
    }
    void WithFreshGpu(Action action){
        if(checkingLaunch||busy||diskStopped)return;
        var previous=Hardware.Current;
        var dispatcher=view.Dispatcher;
        var request=BeginLaunch("Checking the graphics adapter…");
        System.Threading.ThreadPool.QueueUserWorkItem(delegate{
            Hardware.Detect();
            if(dispatcher.HasShutdownStarted)return;
            dispatcher.BeginInvoke(new Action(delegate{
                bool allowed=FinishLaunch(request);
                if(IsDisposed||Disposing)return;
                try{
                    if(RefreshHardwareIfChanged(previous)||busy||diskStopped)return;
                    if(allowed)action();
                }catch(Exception ex){if(Game.DiskFault(ex))HaltMonitoring();else Notify(ex.Message);}
            }));
        });
    }
    Action updatePicker,updateFinder;
    TextBlock pickerNote;
    Button playButton;
    void AddPlayButton(WrapPanel actions,Game g){
        updatePicker=null;pickerNote=null;playButton=null;
        if(GamePlay.Route(g)==null){
            string name=LaunchPadApps.Picker(g);
            if(name==null||busy||diskStopped)return;
            string file=null;
            var openApp=Put(actions,Btn("Open "+name,"\uE8A7",()=>OpenApp(new KeyValuePair<string,string>(name,file),g),true,false,"Choose "+g.Name+" in "+name));
            actions.Margin=new Thickness(0,18,0,0);
            openApp.Margin=new Thickness(0,2,8,2);
            AutomationProperties.SetName(openApp,"Open "+name+" to choose "+g.Name);
            var unavailable=Put(actions,Btn("Find launcher","\uE721",()=>Navigate(1),false,false,"Check launcher shortcuts on the selected drives"));
            unavailable.Margin=new Thickness(0,2,8,2);
            updatePicker=delegate{
                if(Selected!=g)return;
                string current=null;
                bool found=LaunchPadApps.Picker(g)==name&&launcherApps.TryGetValue(name,out current);
                if(found){
                    if(openApp.IsKeyboardFocused&&!String.Equals(file,current,StringComparison.OrdinalIgnoreCase))navigation[0].Focus();
                    file=current;
                }
                ShowPart(openApp,found);
                ShowPart(unavailable,!found&&!readingApps);
                if(pickerNote!=null)pickerNote.Text=found?"Choose "+g.Name+" in "+name+".":readingApps?"Checking shortcuts for "+name+"…":
                    "No verified "+name+" shortcut. Open the app yourself or check your selected drives in Launchers.";
            };
            ReadApps(false);updatePicker();
            return;
        }
        string hold=EnhancementEvidence.LaunchHold(g);
        if(hold!=null){
            Put(actions,Btn("Review FG","\uE946",()=>{ShowGame(g,SetupTab);Notify(hold);},true,false,hold));
            return;
        }
        var play=playButton=Put(actions,Btn("Play via "+g.Platform,"\uE768",()=>PlayGame(g),true,false,"Launch through "+g.Platform));
        actions.Margin=new Thickness(0,17,0,0);play.Margin=new Thickness(0,2,9,2);play.Padding=new Thickness(19,9,19,9);play.MinHeight=40;play.FontSize=14;play.IsEnabled=!busy&&!diskStopped;
        AutomationProperties.SetName(play,"Play "+g.Name+" through "+g.Platform);
    }
    void ActivateGame(Game game){
        if(game==null||game!=Selected||page!=0||busy||diskStopped||checkingLaunch)return;
        if(GamePlay.Route(game)!=null){
            if(profile==game&&playButton!=null&&!playButton.IsEnabled){Notify("This game is already running.");return;}
            PlayGame(game);return;
        }
        string picker=LaunchPadApps.Picker(game),file;
        if(picker!=null&&launcherApps.TryGetValue(picker,out file)){
            OpenApp(new KeyValuePair<string,string>(picker,file),game);return;
        }
        Notify(game.ReviewLaunch?"Review "+game.Name+" before playing. "+Badge(game)+".":
            picker==null?"Open this game from its original launcher.":readingApps?"Checking shortcuts. Press Enter again when ready.":
            "Open "+picker+" directly or refresh shortcuts in Launchers.");
    }
    // Quick Find can stay open across queue, shortcut and inventory changes.
    // Bind the displayed action to the row. Recheck again after the worker.
    sealed class GameOffer {
        internal readonly Game Game;
        internal readonly bool Review;
        internal readonly string Label;
        readonly PlayRow row;
        readonly Hardware adapter;
        readonly InstallWatch watch;
        readonly string route,picker,file;
        readonly bool failed;
        internal GameOffer(Deck deck,Game game,string direct,KeyValuePair<string,string> app){
            Game=game;adapter=Hardware.Current;watch=deck.steamWatch;
            row=new PlayRow(deck,game,watch);failed=deck.failedChecks.Contains(game);
            route=direct;picker=app.Key;file=app.Value;
            var setup=SetupResult.Describe(game,adapter,row.Notice,failed);
            Review=direct==null&&picker==null||failed||ReviewBeforePlay(game,setup.Group==SetupGroup.Review,direct!=null);
            Label=direct==null&&picker==null?"Game setup   ·   "+game.Name:
                Review?"Review "+game.Name+"   ·   "+setup.Title:
                direct!=null?"Play "+game.Name+"   ·   "+game.Platform:LaunchPadApps.ChoiceLabel(game,picker);
        }
        internal SearchKey Search(string detail=null){
            return new SearchKey(Label+detail,Review?"play open "+Game.Platform+" "+picker:null,"Play "+Terms.Title(Game.Name),detail);
        }
        internal bool Ready(Deck deck,Game game,bool direct,bool manual=false){
            if(game!=Game||direct!=(route!=null)||deck.busy||deck.diskStopped||deck.auditToken!=null||deck.steamWatch!=watch||
                !adapter.SameAdapter(Hardware.Current)||!deck.games.Contains(game)||!row.Matches(game,watch)||
                failed!=deck.failedChecks.Contains(game))return false;
            if(direct&&EnhancementEvidence.LaunchHold(game)!=null)return false;
            if(!manual&&(Review||!PlayDispatchAllowed(game,row.Key,row.Build,watch,direct)))return false;
            string path;
            return direct?route==GamePlay.Route(game):picker!=null&&picker==LaunchPadApps.Picker(game)&&
                deck.launcherApps.TryGetValue(picker,out path)&&path==file;
        }
        internal void Choose(Deck deck){
            if(!deck.games.Contains(Game)||deck.busy||deck.diskStopped||deck.checkingLaunch)return;
            if(deck.auditToken!=null){deck.Notify("Finish checking DLSS settings before launching.");return;}
            var trace=LaunchTrace.BeginCheck();
            if(Review||!Ready(deck,Game,route!=null)){
                deck.ShowGame(Game,SetupTab);
                deck.Notify("Review "+Game.Name+" in Game setup before playing.");
                return;
            }
            deck.ShowGame(Game,0);
            if(route!=null)deck.PlayGame(Game,null,this,trace);
            else deck.OpenApp(new KeyValuePair<string,string>(picker,file),Game,null,this,trace);
        }
    }
    void PlayGame(Game g,HealthEntry entry=null,GameOffer offer=null,LaunchTrace trace=null){
        if(trace==null)trace=LaunchTrace.BeginCheck();
        if(busy||checkingLaunch||diskStopped||!games.Contains(g)||DateTime.UtcNow-lastLaunch<TimeSpan.FromSeconds(2))return;
        string hold=EnhancementEvidence.LaunchHold(g);
        if(hold!=null){Notify(hold);return;}
        if(entry!=null?!entry.Ready(this,g,true):page!=PlayPage&&(page!=0||g!=Selected))return;
        bool manual=page==0&&offer==null;
        if(entry==null){
            if(offer==null)offer=new GameOffer(this,g,GamePlay.Route(g),default(KeyValuePair<string,string>));
            if(!offer.Ready(this,g,true,manual)){Notify("Check the updated setup before playing.");return;}
        }
        var key=PlayShelf.Key(g);var build=g.Install==null?null:g.Install.Key;
        string renderer=PlaySession.Renderer(g);
        if(LaunchHeld(key,build))return;
        if(!LaunchTicket.SameSelection(g,key,build,renderer,steamWatch)){Notify("Game details changed. Rescan with F5.");return;}
        var scope=drives.ToArray();
        var request=BeginLaunch("Checking "+g.Platform+"…");
        var previous=Hardware.Current;
        var dispatcher=view.Dispatcher;
        trace.Mark("Worker queued");
        System.Threading.ThreadPool.QueueUserWorkItem(delegate{
            trace.Mark("Worker started");DispatchProof proof=null;string uri=null;System.Diagnostics.ProcessStartInfo command=null;Exception error=null; StoreTicket ticket=null;
            try{
                request.Checkpoint();
                if(g.HasEncore||g.ListedManaged)Hardware.Detect();
                request.Checkpoint();
                var profiles=new LaunchProfiles(launchSurvey);
                trace.Mark("Preparing store route");
                command=GamePlay.Prepare(g,scope,out uri,out ticket,request.Checkpoint);
                request.Checkpoint();
                proof=new DispatchProof(g,Home,profiles,ticket);trace.Mark("Worker finished");
            }catch(Exception ex){error=ex;}
            if(dispatcher.HasShutdownStarted){if(ticket!=null)ticket.Dispose();return;}
            var pendingDispatch=dispatcher.BeginInvoke(new Action(delegate{using(ticket){
                trace.Mark("UI resumed");bool allowed=FinishLaunch(request);
                if(IsDisposed||Disposing)return;
                if(error!=null&&Game.DiskFault(error)){HaltMonitoring();return;}
                if(RefreshHardwareIfChanged(previous)||busy||diskStopped)return;
                if(!allowed||!games.Contains(g))return;
                if(error!=null){Notify(error.Message);return;}
                if(command==null||!scope.SequenceEqual(drives,StringComparer.OrdinalIgnoreCase)||uri==null||uri!=GamePlay.Route(g)||
                    !LaunchTicket.SameSelection(g,key,build,renderer,steamWatch)){Notify("Game details changed. Rescan with F5.");return;}
                if(LaunchHeld(key,build))return;
                if(entry!=null?!entry.Ready(this,g,true):!offer.Ready(this,g,true,manual)){
                    Notify("Setup changed. Review "+g.Name+" before playing.");return;
                }
                try{
                    trace.Mark("Final check");proof.Verify(g,Home,command);
                    var sent=DateTime.UtcNow;
                    LaunchTrace.CallWindows(trace,false,delegate{using(var client=System.Diagnostics.Process.Start(command)){}});
                    lastLaunch=DateTime.UtcNow;
                    SentToStore(g,sent,null,proof.RendererStamp,trace);
                    Notify("Sent "+g.Name+" to "+g.Platform+".");
                }catch(Exception ex){
                    if(Game.DiskFault(ex))HaltMonitoring();
                    else if(ex is System.IO.IOException)Notify(ex.Message);
                    else Notify("Couldn’t open "+g.Platform+". Check that the launcher is installed and signed in.");
                }
            }}));
            if(ticket!=null){
                pendingDispatch.Aborted+=delegate{ticket.Dispose();};
                if(pendingDispatch.Status==System.Windows.Threading.DispatcherOperationStatus.Aborted)ticket.Dispose();
            }
        });
    }
    static void ShowPart(UIElement node,bool yes){node.Visibility=yes?Visibility.Visible:Visibility.Collapsed;}
    string pendingNotice;
    long noticeRevision;
    void Notify(string text){
        if(view==null){pendingNotice=text;if(firstPlay!=null)firstPlay.Notice(text);return;}
        if(checkingLaunch&&String.IsNullOrWhiteSpace(text))return;
        noticeRevision++;
        var slot=Get<ContentControl>("noticeLink");
        slot.Content=null;
        ShowPart(slot,false);
        Get<TextBlock>("notice").Text=text??"";
        ShowPart(Get<Border>("alert"),!String.IsNullOrWhiteSpace(text));
    }
    // Only navigation belongs here. A delayed click on a replaced message
    // must never dispatch a new action from the same slot.
    void NotifyLink(string text,string label,Action navigate){
        Notify(text);
        if(view==null||checkingLaunch||busy||diskStopped)return;
        var slot=Get<ContentControl>("noticeLink");
        var revision=noticeRevision;
        var link=Btn(label,null,()=>{
            if(revision!=noticeRevision||IsDisposed||Disposing||checkingLaunch||busy||diskStopped||finder!=null||
                !Enabled||OwnedForms.Length!=0)return;
            Notify("");
            navigate();
        });
        link.Padding=new Thickness(12,3,12,3);link.MinHeight=28;
        slot.Content=link;
        ShowPart(slot,true);
    }
    [DllImport("user32.dll")]static extern bool SetProcessDPIAware();
    [DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(IntPtr hwnd,int flag,ref int value,int len);
    static void EnableDpi(){try{SetProcessDPIAware();}catch{}}
    void LayoutPreparedPlay(){
        if(!preparedPlay||Visible||view==null||ClientSize.Width<=0||ClientSize.Height<=0)return;
        // Hidden ElementHost controls need an explicit first layout. Use logical
        // pixels and let the ordinary resize handler handle monitor changes.
        double scale;
        using(var g=System.Drawing.Graphics.FromHwnd(Handle))scale=g.DpiX/96.0;
        var bounds=new System.Windows.Size(ClientSize.Width/scale,ClientSize.Height/scale);
        view.Measure(bounds);
        view.Arrange(new Rect(bounds));
        view.UpdateLayout();
    }
    double ConfigureWindow(){
        Text=ReleaseLabel;BackColor=StudioSurface.Back;ForeColor=System.Drawing.Color.White;
        Font=new System.Drawing.Font("Segoe UI",10);AutoScaleMode=Forms.AutoScaleMode.None;
        StartPosition=Forms.FormStartPosition.CenterScreen;
        var area=Forms.Screen.FromPoint(Forms.Cursor.Position).WorkingArea;
        double dpi;
        using(var g=System.Drawing.Graphics.FromHwnd(IntPtr.Zero))dpi=g.DpiX/96.0;
        double scale=Math.Min(1,Math.Min((area.Width-32)/(960*dpi),(area.Height-54)/(570*dpi)));
        MinimumSize=new System.Drawing.Size((int)(955*dpi*scale),(int)(550*dpi*scale));
        ClientSize=new System.Drawing.Size(Math.Min(area.Width-30,(int)(1240*dpi)),Math.Min(area.Height-57,(int)(804*dpi)));
        HandleCreated+=delegate{try{int flag=1;DwmSetWindowAttribute(Handle,20,ref flag,4);}catch{}};
        return scale;
    }
    void InitializeStudio(ScanRun timing=null){
        long mark=timing==null?0:System.Diagnostics.Stopwatch.GetTimestamp();
        double scale=windowScale>0?windowScale:ConfigureWindow();
        System.Windows.Media.RenderOptions.ProcessRenderMode=System.Windows.Interop.RenderMode.SoftwareOnly;
        using(var stream=typeof(Deck).Assembly.GetManifestResourceStream("Studio.xaml"))
            view=(Grid)System.Windows.Markup.XamlReader.Load(stream);
        if(timing!=null)mark=timing.RecordUi("Loading interface layout",mark,System.Diagnostics.Stopwatch.GetTimestamp());
        if(scale<1)view.LayoutTransform=new ScaleTransform(scale,scale);
        var host=StudioSurface.Create(view);
        Controls.Add(host);
        if(timing!=null)mark=timing.RecordUi("Attaching interface",mark,System.Diagnostics.Stopwatch.GetTimestamp());
        var release=Get<TextBlock>("releaseNumber");
        release.Text="v"+ProductRelease;
        release.ToolTip=FileIdentity+"\n"+Forms.Application.ExecutablePath;
        AutomationProperties.SetName(release,ReleaseLabel);
        list=Get<Ui.ListBox>("gamesList");search=Get<TextBox>("search");count=Get<TextBlock>("count");
        body=Get<StackPanel>("body");globalBody=Get<StackPanel>("globalBody");
        TrackLauncherPosition(Get<ScrollViewer>("globalPage"));
        var tabs=Get<StackPanel>("nav");
        navigation.Add(Put(tabs,Btn("Library","\uE8F1",()=>Navigate(0))));
        navigation.Add(Put(tabs,Btn("Launchers","\uECAA",()=>Navigate(1))));
        navigation.Add(Put(tabs,Btn("Settings","\uE713",()=>Navigate(2))));
        navigation.Add(Put(tabs,Btn("Health","\uE9D9",()=>Navigate(HealthPage))));
        var playTab=Btn("Play","\uE768",()=>Navigate(PlayPage));
        navigation.Add(playTab);tabs.Children.Insert(0,playTab);
        tabs.Children.Remove(navigation[2]);tabs.Children.Add(navigation[2]);
        foreach(var b in navigation)SelectLink(b,false);
        var tools=Get<StackPanel>("utilities");
        var scaling=Put(tools,Btn("LSFG","\uE8A7",OpenScalingApp,false,false,"Open Lossless Scaling via Steam. Existing Auto Scale rules can activate."));
        scaling.Padding=new Thickness(9,5,9,5);scaling.Margin=new Thickness(0,0,8,0);
        AutomationProperties.SetName(scaling,"Open Lossless Scaling");
        var find=Put(tools,Btn("Quick find","\uE721",QuickFind,false,false,"Search games and pages (Ctrl+K)"));
        find.Background=Dark;find.BorderBrush=LineColor;find.Foreground=Muted;find.Padding=new Thickness(11,5,7,5);
        var key=Put((StackPanel)find.Content,Chip("Ctrl K",Muted,InkBrush("#252937")));
        key.Margin=new Thickness(8,0,0,0);key.Padding=new Thickness(6,2,6,2);
        var hide=Put(tools,Btn("To tray","\uE896",MinimizeDeck,false,true,"Hide FrameDeck and keep monitoring"));
        hide.Margin=new Thickness(6,0,0,0);
        Action<bool> sidebar=roomy=>{
            var rail=Get<Border>("rail");
            rail.Width=roomy?174:74;
            rail.Padding=roomy?new Thickness(10,12,10,12):new Thickness(4,6,4,6);
            Get<ScrollViewer>("globalPage").Padding=roomy?new Thickness(24,20,24,20):new Thickness(12,12,12,12);
            Get<StackPanel>("brand").Orientation=roomy?Orientation.Horizontal:Orientation.Vertical;
            Get<StackPanel>("brandText").Margin=roomy?new Thickness(9,0,0,0):new Thickness(0,4,0,0);
            ShowPart(Get<TextBlock>("brandName"),roomy);
            ShowPart(key,roomy);
            foreach(var b in navigation){
                var row=(StackPanel)b.Content;
                row.Orientation=roomy?Orientation.Horizontal:Orientation.Vertical;
                b.HorizontalContentAlignment=roomy?HorizontalAlignment.Left:HorizontalAlignment.Center;
                b.Margin=new Thickness(0,2,0,2);b.Height=roomy?46:54;
                b.Padding=roomy?new Thickness(14,0,0,0):new Thickness(0);
                b.FontSize=roomy?14:10;
                var icon=(TextBlock)row.Children[0];
                icon.HorizontalAlignment=HorizontalAlignment.Center;icon.FontSize=18;
                icon.Margin=roomy?new Thickness(0,0,13,0):new Thickness(0,0,0,4);
            }
            foreach(var b in new[]{scaling,find,hide}){
                b.Padding=new Thickness(5);b.Margin=new Thickness(0,3,0,0);
                var row=(StackPanel)b.Content;
                ShowPart(row.Children[1],roomy);
                ((TextBlock)row.Children[0]).Margin=new Thickness(0,0,roomy?8:0,0);
            }
            ShowPart(((StackPanel)find.Content).Children[0],!roomy);
            AutomationProperties.SetAcceleratorKey(find,"Ctrl+K");
        };
        sidebar(true);
        view.SizeChanged+=delegate{
            bool roomy=view.ActualWidth>=1160;
            sidebar(roomy);
            if(page==PlayPage&&!resultsOpen&&inventoryLoaded&&!busy&&!diskStopped&&!checkingLaunch&&
                shortHome!=(view.ActualHeight>0&&view.ActualHeight<685)){
                view.Dispatcher.BeginInvoke(new Action(delegate{
                    if(resultsOpen||IsDisposed||Disposing||page!=PlayPage||busy||diskStopped||checkingLaunch||
                       shortHome==(view.ActualHeight>0&&view.ActualHeight<685))return;
                    bool focus=homeSearch!=null&&homeSearch.IsKeyboardFocused;
                    PlayHome();
                    if(focus&&homeSearch!=null){homeSearch.Focus();homeSearch.CaretIndex=homeSearch.Text.Length;}
                }));
            }
        };
        Get<Button>("libraryEncore").Click+=delegate{if(page==0)OpenCoverage(Coverage.EncoreFiles);};
        Get<Button>("clearFilter").Click+=delegate{if(!busy){filter=0;Filter();search.Focus();}};
        var side=Get<StackPanel>("libraryTools");
        scanning.Add(Put(side,Btn("","\uE72C",Scan,false,true,"Rescan selected drives (F5)")));
        scanning.Add(Put(side,Btn("","\uE710",()=>Browse(null,null),false,true,"Add a game library")));
        scanning.Add(Put(Get<StackPanel>("libraryBottom"),Btn("Manage libraries","\uEDA2",ChooseDrives,false,true)));
        Get<Button>("dismiss").Click+=delegate{Notify("");};
        Get<Button>("cancelCheck").Click+=delegate{CancelLaunch();};
        typing=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(135)};
        typing.Tick+=delegate{typing.Stop();Filter();};
        view.PreviewMouseDown+=delegate{CancelLibraryFollow();};
        view.PreviewMouseWheel+=delegate{CancelLibraryFollow();};
        list.SelectionChanged+=delegate{if(page==0){CancelLibraryFollow();CancelLaunch();}if(filling||busy)return;awaitingSelection=false;section=0;RefreshDetails();};
        search.TextChanged+=delegate{ShowPart(Get<TextBlock>("placeholder"),search.Text.Length==0);ShowPart(Get<TextBlock>("keyHint"),search.Text.Length==0);ScheduleFilter();};
        view.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
            CancelLibraryFollow();
            if(checkingLaunch&&e.IsRepeat&&(e.Key==Key.Enter||e.Key==Key.Space)){e.Handled=true;return;}
            if(e.Key==Key.Escape&&checkingLaunch){CancelLaunch();e.Handled=true;return;}
            if(Keyboard.Modifiers==System.Windows.Input.ModifierKeys.Control&&e.Key==Key.K){QuickFind();e.Handled=true;return;}
            if(finder!=null)return;
            if(Keyboard.Modifiers==System.Windows.Input.ModifierKeys.Control&&e.Key>=Key.D1&&e.Key<=Key.D4&&page==0&&!busy&&UsableEncore(Selected)){
                ChooseGameTab(new[]{0,1,3,2}[(int)e.Key-(int)Key.D1]);
            }else if(Keyboard.Modifiers==System.Windows.Input.ModifierKeys.Control&&e.Key==Key.F){
                if(FocusSessionSearch()){e.Handled=true;return;}
                else if(page==PlayPage&&homeSearch!=null){homeSearch.Focus();homeSearch.SelectAll();}
                else if(page==HealthPage&&healthSearch!=null){healthSearch.Focus();healthSearch.SelectAll();}
                else{Navigate(0);search.Focus();search.SelectAll();}
            }
            else if(Keyboard.Modifiers==System.Windows.Input.ModifierKeys.Control&&e.Key==Key.Home)Navigate(PlayPage);
            else if(e.Key==Key.Escape&&page==PlayPage&&resultsOpen){if(!e.IsRepeat&&!ClearHistoryFilter())CloseResults();}
            else if(e.Key==Key.Escape&&page==PlayPage&&visit!=null)RestorePlayResults();
            else if(e.Key==Key.Escape&&page==PlayPage&&homeSearch!=null&&homeSearch.Text!="")homeSearch.Clear();
            else if(e.Key==Key.Escape&&page==HealthPage&&healthSearch!=null&&healthSearch.Text!="")healthSearch.Clear();
            else if(e.Key==Key.Escape){if(page!=0)Navigate(0);else if(search.Text!=""||filter!=0)ClearSearch();else Section(0);}
            else if(e.Key==Key.F5)Scan();
            else if(e.Key==Key.Enter&&list.IsKeyboardFocusWithin&&Keyboard.Modifiers==System.Windows.Input.ModifierKeys.None){
                if(!e.IsRepeat)ActivateGame(Selected);
            }
            else if((e.Key==Key.Down||e.Key==Key.Enter)&&search.IsFocused){
                FlushSearch();if(list.Items.Count==0){e.Handled=true;return;}
                int at=LibraryFocusIndex();
                list.SelectedIndex=at;list.Focus();list.ScrollIntoView(Selected);
                var item=list.ItemContainerGenerator.ContainerFromIndex(at) as ListBoxItem;if(item!=null)item.Focus();
            }else return;
            e.Handled=true;
        };
        if(timing!=null)mark=timing.RecordUi("Preparing navigation",mark,System.Diagnostics.Stopwatch.GetTimestamp());
        Navigate(PlayPage); // The Library builds its filter controls on first navigation.
        if(timing!=null)timing.RecordUi(busy?"Building early Play":"Building Play",mark,System.Diagnostics.Stopwatch.GetTimestamp());
        if(pendingNotice!=null){Notify(pendingNotice);pendingNotice=null;}
    }
    void Navigate(int index){NavigateCore(index,false);}
    void NavigateCore(int index,bool openingHistory){
        EndHistoryVisit();
        CancelLibraryFollow();
        if(index!=PlayPage)EndVisit();
        launcherAnchor=null;
        resultsOpen=false;
        historySearch=null;resetHistory=null;historyReturn=null;historyQuery="";historyView=HistoryView.All;
        reviewTargets.Clear();
        if(page==PlayPage&&index!=page){RetirePlayArt();refreshHome=null;homeSearch=null;playReadings=null;}
        if(page==HealthPage&&index!=page)StopAudit();
        if(index!=page)CancelLaunch();
        FlushSearch();CloseFind();
        bool revisit=page!=0&&index==0&&section==SetupTab;
        if(index!=0&&page==0&&(section==3||section==SetupTab))CancelHistory();
        page=index;
        if(page==0){
            if(shownFilter<0)FilterBar();
            if(!busy&&!diskStopped&&inventoryLoaded&&indexed!=games)Filter();
            else if(filter==8&&!busy&&!diskStopped&&inventoryLoaded)Filter(true);
            else UpdateLibraryEncore();
        }
        globalBody.MaxWidth=index==PlayPage?1160:948;
        ShowPart(Get<Grid>("library"),page==0);ShowPart(Get<ScrollViewer>("globalPage"),page!=0);
        for(int i=0;i<navigation.Count;i++)SelectLink(navigation[i],i==index);
        Get<ScrollViewer>("globalPage").ScrollToTop();
        if(index==1)LauncherPage();
        else if(index==2)SettingsPage();
        else if(index==HealthPage)LibraryHealth();
        // OpenResults draws Sessions immediately after navigation. Skip the unused shelf.
        else if(index==PlayPage){if(!openingHistory)PlayHome();}
        else if(Selected!=null&&profile!=Selected)RefreshDetails();
        else if(!busy&&Visible){
            if(revisit)Section(SetupTab,false);
            else if(section==3&&Selected!=null&&historyRead==null)Section(3);
            else UpdateDashboard();
        }
    }
    void BusyState(bool controlsOnly=false){
        if(view==null)return;
        foreach(var b in scanning)b.IsEnabled=!busy;
        Get<Button>("clearFilter").IsEnabled=list.IsEnabled=search.IsEnabled=Get<StackPanel>("filters").IsEnabled=!busy;
        if(page==0)UpdateLibraryEncore();
        if(controlsOnly)return;
        if(page==2)SettingsPage();else if(page==1)LauncherPage();else if(page==HealthPage)LibraryHealth();else if(page==PlayPage)PlayHome();
    }
    // A single watch operation does not retire the library. Keep the current
    // page mounted but inert until the worker returns and setup is rechecked.
    Action WatchPageRefresh(){
        if(view==null||diskStopped||!inventoryLoaded)return null;
        return page==PlayPage?refreshHome:page==HealthPage&&auditToken==null?refreshHealthRows:null;
    }
    Action BeginWatchSetup(){
        var refresh=WatchPageRefresh();
        var adapter=Hardware.Current;
        var inventory=games;
        var field=page==HealthPage?healthSearch:homeSearch;
        bool focused=field!=null&&field.IsKeyboardFocused;
        busy=true;
        if(refresh!=null){
            if(page==HealthPage&&refreshWatchState!=null)refreshWatchState();
            globalBody.IsEnabled=false;
        }
        BusyState(refresh!=null);
        return delegate{
            busy=false;
            if(refresh!=null)globalBody.IsEnabled=true;
            bool keep=refresh!=null&&refresh==WatchPageRefresh()&&adapter.SameAdapter(Hardware.Current)&&
                (!resultsOpen||inventory==games)&&
                (page!=PlayPage||resultsOpen||shortHome==(view.ActualHeight>0&&view.ActualHeight<685));
            BusyState(keep);
            if(!keep)return;
            refresh();
            if(focused&&ContainsFocus&&Visible&&field.IsVisible&&System.Windows.Input.Keyboard.FocusedElement==null)field.Focus();
        };
    }
    static string Fold(string phrase){
        return Regex.Replace((phrase??"").ToLowerInvariant().Replace('×','x'),@"[^\p{L}\p{N}]","");
    }
    sealed class Terms {
        public readonly string[] Raw,Plain;
        public readonly string Full,Ordinal;
        public Terms(string text){
            Raw=(text??"").Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
            Plain=Array.ConvertAll(Raw,Fold);
            foreach(var token in Raw)if(token.Length>1&&token[0]=='#'&&token.Skip(1).All(Char.IsDigit)){
                Ordinal=Ordinal==null?token:"#invalid";
            }
            Full=(Ordinal==null?String.Join(" ",Raw):String.Join(" ",Raw.Where(x=>x!=Ordinal))).Replace('×','x');
        }
        internal static string Title(string name){
            if(String.IsNullOrWhiteSpace(name))return "";
            if(name.Contains("  ")||name[0]==' '||name[name.Length-1]==' ')
                name=String.Join(" ",name.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries));
            return name.Replace('×','x');
        }
        internal bool Exact(string name){
            return Full!=""&&String.Equals(Full,Title(name),StringComparison.OrdinalIgnoreCase);
        }
        internal string LichiiTarget(){
            if(Ordinal!=null)return null;
            string name=Full.StartsWith("open ",StringComparison.OrdinalIgnoreCase)?Full.Substring(5):Full;
            string edition=name.ToLowerInvariant();
            if(edition.StartsWith("lichii ",StringComparison.Ordinal)||edition.StartsWith("portable lichii ",StringComparison.Ordinal)){
                string topic=edition.Substring(edition.IndexOf("lichii ",StringComparison.Ordinal)+7);
                if(topic.StartsWith("4x ",StringComparison.Ordinal))topic=topic.Substring(3);
                switch(topic){
                    case "library":case "my library":case "choose library":case "use my library":
                    case "games":case "missing games":case "profile":return LaunchPadApps.LibraryOptions;
                    case "update":case "updates":case "build":case "builds":case "version":case "rollback":
                    case "check a build":return LaunchPadApps.PortableUpdates;
                    case "repair":case "backup":case "recover":case "recovery":case "files":case "check files":
                    case "repair copies":return LaunchPadApps.PortableRecovery;
                }
            }
            switch(edition){
                case "choose 4x library":case "use my library":return LaunchPadApps.LibraryOptions;
                case "lichii":case "stock lichii":case "standard lichii":return "Lichii";
                case "switch home menu":case "home menu":case "stock home menu":case "lichii home menu":
                    return LaunchPadApps.HomeMenu;
                case "lichii 4x":case "portable lichii":case "lichii portable":return LaunchPadApps.PortableLibrary;
                case "lichii file":case "lichii 4x file":case "play lichii file":case "play lichii 4x file":
                case "play a file in lichii 4x":return LaunchPadApps.PortableGame;
                case "switch home menu 4x":case "home menu 4x":case "portable home menu":
                case "lichii 4x home menu":case "lichii home menu 4x":return LaunchPadApps.PortableMenu;
                default:return null;
            }
        }
        // Keep the user's existing order within both groups.
        internal int Promote<T>(List<T> results,Func<T,string> name){
            if(Full=="")return 0;
            int count=0;
            for(int i=0;i<results.Count;i++){
                var item=results[i];
                if(!Exact(name(item)))continue;
                if(i!=count){results.RemoveAt(i);results.Insert(count,item);}
                count++;
            }
            return count;
        }
    }
    // Build the optional index only on an indirect match attempt. Keep word
    // offsets instead of allocating a match, word and pair for every token.
    sealed class SearchVariants {
        readonly string flat,initials,shortName;
        readonly int[] starts;
        static bool Word(char c){return Char.IsLetter(c)||Char.IsNumber(c);}
        internal SearchVariants(string text){
            string lower=text.ToLowerInvariant().Replace('×','x');
            var buffer=new char[lower.Length];
            var words=new int[lower.Length/2+2];
            int length=0,count=0;
            for(int i=0;i<lower.Length;i++){
                if(!Word(lower[i]))continue;
                words[count++]=length;
                do{buffer[length++]=lower[i++];}while(i<lower.Length&&Word(lower[i]));
            }
            words[count]=length;
            flat=new string(buffer,0,length);
            Array.Resize(ref words,count+1);
            starts=words;
            for(int i=0;i<count;i++)buffer[i]=flat[words[i]];
            initials=new string(buffer,0,count);
            length=0;
            for(int i=0;i<count;i++){
                int start=words[i],end=words[i+1];
                int p=start;
                while(p<end&&(flat[p]=='i'||flat[p]=='v'||flat[p]=='x'))p++;
                int take=p==end?end-start:1;
                flat.CopyTo(start,buffer,length,take);
                length+=take;
            }
            shortName=length==count?initials:new string(buffer,0,length);
        }
        internal bool Matches(string part){
            if(flat.Contains(part)||initials.Contains(part)||shortName.Contains(part))return true;
            for(int i=1;i<initials.Length;i++){
                if(initials[i-1]==part[0]&&starts[i+1]-starts[i]==part.Length-1&&
                    String.CompareOrdinal(flat,starts[i],part,1,part.Length-1)==0)return true;
            }
            return false;
        }
    }
    sealed class SearchKey {
        public readonly string Text,Command,Installation;
        readonly string aliases;
        SearchVariants variants;
        public SearchKey(string text,string extra=null,string command=null,string installation=null){
            Installation=installation;
            Text=text??"";Command=command;
            aliases=extra??(Text.StartsWith("Open ")&&Text.Contains("   ·   Choose ")?"play":
                Text=="Open Lossless Scaling"?"lsfg launch start":
                Text.StartsWith("Compare CSV")?"analyze report timing frametime frametimes benchmark stutter spikes presentmon capframex":
                Text.StartsWith("Session report   ·")?"spike spikes stutter hitches hitch freezes drops history session timeline slowest worst":
                Text.StartsWith("Performance   ·")?"fps frame time gpu cpu latency pacing timing monitor graph live":
                Text.StartsWith("Auto tune   ·")?"dlss tune tests trials benchmark quality model settings optimization":"");
        }
        public bool Matches(Terms terms){
            if(terms.Ordinal!=null&&(String.IsNullOrEmpty(Installation)||
                !Installation.StartsWith(Game.InstallationSeparator+terms.Ordinal+" ",StringComparison.Ordinal)))return false;
            for(int i=0;i<terms.Raw.Length;i++){
                if(terms.Raw[i]==terms.Ordinal)continue;
                if(Text.IndexOf(terms.Raw[i],StringComparison.OrdinalIgnoreCase)>=0||terms.Raw[i].Length>=3&&aliases.IndexOf(terms.Raw[i],StringComparison.OrdinalIgnoreCase)>=0)continue;
                string part=terms.Plain[i];
                if(part.Length<2)return false;
                if(variants==null)variants=new SearchVariants(Text);
                if(!variants.Matches(part))return false;
            }
            return true;
        }
    }
    internal static bool SearchMatches(string subject,string query){
        return String.IsNullOrWhiteSpace(query)||new SearchKey(subject).Matches(new Terms(query));
    }
    sealed class Listing {
        public readonly Game Game;
        public readonly SearchKey Library,Quick;
        public Listing(Game g){
            Game=g;
            string badge=Badge(g);
            Library=new SearchKey(g.CardName+" "+(g.Recomp?Path.GetFileName(g.Exe):"")+" "+Drive(g)+" "+g.ModeLabel+" "+badge+" "+DisplayBadge(g)+" "+(g.Scaling!=null?Path.GetFileName(g.Scaling.File):"")+" "+g.Features+" "+g.Platform+" "+g.AppId,null,null,g.InstallationDetail);
            Quick=QuickTitle(g);
        }
        internal static SearchKey QuickTitle(Game g){
            return new SearchKey(g.CardName+"   ·   "+g.CardStatus,null,g.Name,g.InstallationDetail);
        }
    }
    List<Game> indexed;
    List<Listing> listings;
    int shownFilter=-1;
    System.Windows.Threading.DispatcherTimer typing;
    void ApplyInstallationLabels(){
        var labels=InstallationLabels(games);
        foreach(var g in games){
            string detail;
            labels.TryGetValue(g,out detail);
            if(g.SetInstallationDetail(detail)&&g==profile&&refreshInstallationHeader!=null)refreshInstallationHeader();
        }
    }
    IEnumerable<Game> OrderedGames(){
        return games.OrderBy(x=>x.HasEncore?0:x.CanChange?1:x.External!=""?2:x.Ready||x.EncoreReady||x.Upgrade!=null?3:4)
            .ThenBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase);
    }
    void Reindex(){
        ApplyInstallationLabels();
        listings=OrderedGames().Select(g=>new Listing(g)).ToList();
        indexed=games;
    }
    void ScheduleFilter(){
        CancelLibraryFollow();
        if(filling||busy)return;
        CancelLaunch();
        typing.Stop();
        if(search.IsKeyboardFocused)typing.Start();else Filter();
    }
    void FlushSearch(){
        if(typing.IsEnabled)Filter();
    }
    Border finder;
    void CloseFind(){
        if(finder==null)return;
        view.Children.Remove(finder);finder=null;updateFinder=null;
        foreach(UIElement item in view.Children){item.IsHitTestVisible=true;KeyboardNavigation.SetTabNavigation(item,KeyboardNavigationMode.Continue);}
        if(page==0)list.Focus();else navigation[page].Focus();
    }
    internal static double FinderHeight(double available){return Math.Max(76,Math.Min(267,available-222));}
    const int FinderLimit=45;
    static bool MoveFinder(ListBox choices,Key key,bool editingQuery=true){
        // Once the keyboard enters the list, WPF must move both focus and
        // selection together. Only page manually while editing the query.
        if(!editingQuery)return false;
        int last=choices.Items.Count-1;
        if(last<0||!(key==Key.Up||key==Key.Down||key==Key.PageUp||key==Key.PageDown))return false;
        if(!((ListBoxItem)choices.Items[0]).IsEnabled)return true;
        int step=key==Key.Up||key==Key.Down?1:Math.Max(1,(int)(choices.Height/39));
        int next=choices.SelectedIndex+(key==Key.Up||key==Key.PageUp?-step:step);
        choices.SelectedIndex=Math.Max(0,Math.Min(last,next));
        choices.ScrollIntoView(choices.SelectedItem);
        return true;
    }
    static IEnumerable<Tuple<SearchKey,Action>> FinderMatches(IEnumerable<Tuple<SearchKey,Action>> pool,
        Terms terms,string query,Tuple<SearchKey,Action> playOnce,Tuple<SearchKey,Action> watchQueue){
        string phrase=String.Join(" ",terms.Raw);
        var preferred=String.Equals(phrase,"Play once",StringComparison.OrdinalIgnoreCase)?playOnce:
            String.Equals(phrase,"Watch queue",StringComparison.OrdinalIgnoreCase)?watchQueue:null;
        // Keep the stable ordering of the full sort. A full partial bucket
        // cannot hide an exact title at the very end of a large inventory.
        var buckets=new List<Tuple<SearchKey,Action>>[5];
        foreach(var item in pool){
            var key=item.Item1;
            int rank=item==preferred?0:(terms.Exact(key.Command)?1:3)+
                (key.Text.StartsWith(query,StringComparison.OrdinalIgnoreCase)?0:1);
            var bucket=buckets[rank];
            if(bucket!=null&&bucket.Count==FinderLimit||!key.Matches(terms))continue;
            if(bucket==null)buckets[rank]=bucket=new List<Tuple<SearchKey,Action>>();
            bucket.Add(item);
        }
        int left=FinderLimit;
        foreach(var bucket in buckets)if(bucket!=null)foreach(var item in bucket){
            yield return item;
            if(--left==0)yield break;
        }
    }
    struct LabelSource {
        internal Game Game;
        internal string Name,Root,Id;
        internal bool Matches(Game g){
            return g==Game&&Name==g.Name&&Root==g.Root&&Id==g.AppId;
        }
    }
    LabelSource[] labelSources;
    Dictionary<Game,string> savedLabels;
    static bool LabelsMatch(LabelSource[] snapshot,List<Game> library){
        if(snapshot==null||snapshot.Length!=library.Count)return false;
        for(int i=0;i<library.Count;i++)if(!snapshot[i].Matches(library[i]))return false;
        return true;
    }
    Dictionary<Game,string> InstallationLabels(List<Game> library){
        if(LabelsMatch(labelSources,library))return savedLabels;
        finderTools=null;toolSources=null;
        if(indexed==library)indexed=null;
        var labels=new Dictionary<Game,string>();
        foreach(var group in library.GroupBy(g=>Terms.Title(g.Name),StringComparer.OrdinalIgnoreCase)){
            if(group.Count()<2)continue;
            int index=0;
            foreach(var game in group){
                var root=game.Root??"";
                string drive=root.Length>=2&&root[1]==':'?root.Substring(0,2)+" ":"";
                string id=!String.IsNullOrEmpty(game.AppId)&&game.AppId.All(Char.IsDigit)?game.AppId:"";
                labels[game]=Game.InstallationSeparator+"#"+(++index)+"  "+drive+id;
            }
        }
        labelSources=library.Select(g=>new LabelSource{Game=g,Name=g.Name,Root=g.Root,Id=g.AppId}).ToArray();
        return savedLabels=labels;
    }
    // Reserve a non-launching command even when discovery is pending or no
    // route is available. "Play Example 1" must not start "Example 10".
    sealed class FinderGames {
        readonly Dictionary<Tuple<Game,string,string>,Tuple<SearchKey,Action>> bindings=
            new Dictionary<Tuple<Game,string,string>,Tuple<SearchKey,Action>>();
        internal readonly List<Tuple<SearchKey,Action>> Direct=new List<Tuple<SearchKey,Action>>();
        internal void Update(Deck deck,List<Tuple<SearchKey,Action>> shortcuts,bool play){
            Direct.Clear();
            shortcuts.Clear();
            if(deck.diskStopped)return;
            var labels=deck.InstallationLabels(deck.games);
            foreach(var game in deck.games){
                if(!play&&game.Launcher==null&&!game.RecompListing)continue;
                string route=GamePlay.Route(game);
                string picker=route==null?LaunchPadApps.Picker(game):null,file=null;
                if(picker!=null&&!deck.launcherApps.TryGetValue(picker,out file))picker=null;
                if(!play&&picker==null)continue;
                var id=Tuple.Create(game,picker,route??file);
                Tuple<SearchKey,Action> binding;
                if(!bindings.TryGetValue(id,out binding)){
                    var offer=new GameOffer(deck,game,route,new KeyValuePair<string,string>(picker,file));
                    string detail;
                    labels.TryGetValue(game,out detail);
                    binding=Tuple.Create(offer.Search(detail),(Action)(()=>offer.Choose(deck)));
                    bindings.Add(id,binding);
                }
                (picker==null?Direct:shortcuts).Add(binding);
            }
        }
    }
    static SearchKey GameCommand(string action,Game game){
        string title=game.InstallationDetail==""?game.Name:game.InstallationTag+Game.InstallationSeparator+game.Name;
        string label=action=="LSFG"?"LSFG   ·   Lossless Scaling":action;
        return new SearchKey(label+Game.InstallationSeparator+title,null,action+" "+game.Name,game.InstallationDetail);
    }
    // Reuse only navigation and tool commands. Reevaluate availability for
    // every search. Launch routes and review decisions stay in FinderGames
    // for the lifetime of a single dialog.
    sealed class FinderTools {
        readonly Deck deck;
        internal readonly Game Game;
        Tuple<SearchKey,Action> Setup,Scale,Benchmark,Analyze,Performance,Report,Tune;
        internal FinderTools(Deck owner,Game game){deck=owner;Game=game;}
        void Scaling(){
            deck.ShowGame(Game,SetupTab);
            if(Game==deck.Selected&&deck.page==0&&deck.lsfg.Enabled&&!Game.ReviewLaunch&&!Game.HasEncore)
                deck.OpenLossless(null,null);
        }
        internal void AddTools(List<Tuple<SearchKey,Action>> items){
            if(Game.Deferred)return;
            if(Game.CanSelectExternal||Game.External!=""){
                if(Scale==null)Scale=Tuple.Create(GameCommand("LSFG",Game),(Action)Scaling);
                items.Add(Scale);
            }
            if(Benchmark==null)Benchmark=Tuple.Create(GameCommand("Benchmark",Game),(Action)(()=>deck.MeasureGame(Game)));
            if(Analyze==null)Analyze=Tuple.Create(GameCommand("Analyze CSV",Game),(Action)(()=>{deck.ShowGame(Game,SetupTab);deck.AnalyzeFrames(Game);}));
            items.Add(Benchmark);items.Add(Analyze);
        }
        internal void AddSetup(List<Tuple<SearchKey,Action>> items){
            if(Setup==null)Setup=Tuple.Create(GameCommand("Game setup",Game),(Action)(()=>deck.ShowGame(Game,SetupTab)));
            items.Add(Setup);
        }
        internal void AddEncore(List<Tuple<SearchKey,Action>> items){
            if(!UsableEncore(Game))return;
            if(Performance==null)Performance=Tuple.Create(GameCommand("Performance",Game),(Action)(()=>deck.ShowGame(Game,1)));
            if(Report==null)Report=Tuple.Create(GameCommand("Session report",Game),(Action)(()=>deck.ShowGame(Game,3)));
            items.Add(Performance);items.Add(Report);
            if(Game.Info.Eligible){
                if(Tune==null)Tune=Tuple.Create(GameCommand("Auto tune",Game),(Action)(()=>deck.ShowGame(Game,2)));
                items.Add(Tune);
            }
        }
    }
    FinderTools[] finderTools;
    LabelSource[] toolSources;
    void AddFinderTools(List<Tuple<SearchKey,Action>> items,Game current,LabelSource[] sources){
        if(toolSources!=sources){
            finderTools=sources.Select(source=>new FinderTools(this,source.Game)).ToArray();
            toolSources=sources;
        }
        foreach(var entry in finderTools)entry.AddTools(items);
        foreach(var entry in finderTools)if(entry.Game!=current)entry.AddSetup(items);
        foreach(var entry in finderTools)if(entry.Game!=current)entry.AddEncore(items);
    }
    void QuickFind(){
        if(busy||checkingLaunch)return;
        FlushSearch();
        if(finder!=null){CloseFind();return;}
        var panel=Stack();var box=Box(panel,20);box.Width=618;
        box.VerticalAlignment=VerticalAlignment.Top;box.HorizontalAlignment=HorizontalAlignment.Center;
        box.Margin=new Thickness(0,Math.Max(8,Math.Min(70,view.ActualHeight*.09)),0,0);
        finder=new Border{Background=InkBrush("#B5080911"),Child=box};
        foreach(UIElement node in view.Children){node.IsHitTestVisible=false;KeyboardNavigation.SetTabNavigation(node,KeyboardNavigationMode.None);}
        KeyboardNavigation.SetTabNavigation(finder,KeyboardNavigationMode.Cycle);
        Grid.SetColumnSpan(finder,view.ColumnDefinitions.Count);
        Grid.SetRowSpan(finder,view.RowDefinitions.Count);Put(view,finder);
        finder.MouseLeftButtonDown+=delegate(object o,MouseButtonEventArgs e){if(e.OriginalSource==finder)CloseFind();};
        var close=Btn("","\uE711",CloseFind,false,true,"Close quick find");
        var input=new TextBox{BorderThickness=new Thickness(0),FontSize=18,CaretBrush=White,Foreground=White,Background=ClearBrush,VerticalContentAlignment=VerticalAlignment.Center};
        AutomationProperties.SetName(input,"Find games and pages");
        var row=Put(panel,new DockPanel());
        Put(row,Glyph("\uE721",18,Purple)).Margin=new Thickness(2,0,13,0);
        DockPanel.SetDock(close,System.Windows.Controls.Dock.Right);Put(row,close);
        var field=Put(row,new Grid());
        var placeholder=Put(field,Txt("Find a game or action…",17,Subtle));placeholder.IsHitTestVisible=false;Put(field,input);
        Divider(panel,11);
        const string findTip="Type “play” and a game, or “open” and a launcher";
        var findHint=Put(panel,Txt(findTip,13,Muted));Gap(panel,10);
        var choices=Put(panel,new ListBox{Background=ClearBrush,BorderThickness=new Thickness(0),Height=Math.Floor(FinderHeight(view.ActualHeight)/39)*39});
        AutomationProperties.SetName(choices,"Games and actions");
        ScrollViewer.SetHorizontalScrollBarVisibility(choices,ScrollBarVisibility.Disabled);
        Divider(panel,9);
        Put(panel,Txt("↑ ↓    Navigate        PgUp / PgDn    Page        Enter    Select        Esc    Close",12,Subtle));
        var inventory=games;
        InstallationLabels(games);
        var sources=labelSources;
        Action select=delegate{
            var picked=choices.SelectedItem as ListBoxItem;
            if(picked==null||picked.Tag==null)return;
            if(inventory!=games||!LabelsMatch(sources,games)){CloseFind();Notify("Library changed. Reopen Quick Find to choose a current installation.");return;}
            var run=(Action)picked.Tag;CloseFind();
            try{run();}catch(Exception ex){if(Game.DiskFault(ex))HaltMonitoring();else Notify(ex.Message);}
        };
        var items=new List<Tuple<SearchKey,Action>>();
        // A new scan can be ready on Play before Library has opened. Only
        // prepare titles here. Filter owns the full index and its selection.
        if(indexed!=games)ApplyInstallationLabels();
        var existing=indexed==games?listings:null;
        var pending=existing==null?OrderedGames().ToArray():null;
        Game current=games.Contains(Selected)?Selected:null;
        if(current!=null)items.Add(Tuple.Create(GameCommand("Game setup",current),(Action)(()=>ShowGame(current,SetupTab))));
        var sessions=page==0?SessionsFor(current):null;
        if(sessions!=null)items.Add(Tuple.Create(GameCommand("Sessions",current),(Action)(()=>OpenGameSessions(sessions))));
        if(UsableEncore(current)){
            items.Add(Tuple.Create(GameCommand("Performance",current),(Action)(()=>ShowGame(current,1))));
            items.Add(Tuple.Create(GameCommand("Session report",current),(Action)(()=>ShowGame(current,3))));
            if(current.Info.Eligible)items.Add(Tuple.Create(GameCommand("Auto tune",current),(Action)(()=>ShowGame(current,2))));
        }
        items.Add(Tuple.Create(new SearchKey("Open Lossless Scaling"),(Action)OpenScalingApp));
        items.Add(Tuple.Create(new SearchKey("Play home   ·   Pinned games, recent sessions and launchers"),(Action)(()=>Navigate(PlayPage))));
        items.Add(Tuple.Create(new SearchKey("Sessions   ·   Compare performance history, FPS and frame pacing"),(Action)(()=>OpenResults(null))));
        if(!diskStopped)items.Add(Tuple.Create(new SearchKey("Compare CSV   ·   Frame pacing"),(Action)(()=>AnalyzeFrames(null))));
        items.Add(Tuple.Create(new SearchKey("Launchers   ·   Longshot, Steam, Epic, Recomp, GTA, Lichii & Eden"),(Action)(()=>Navigate(1))));
        bool longshotAvailable=!homePreview&&!diskStopped&&File.Exists(Longshot.LauncherPath);
        if(longshotAvailable){
            bool queued;
            try{queued=Longshot.Queued();}
            catch(UnauthorizedAccessException){queued=true;}
            catch(IOException ex){if(Game.DiskFault(ex))throw;queued=true;}
            if(queued)
                items.Add(Tuple.Create(new SearchKey("Longshot   ·   Review queued change"),(Action)(()=>Navigate(1))));
            else{
                if(Longshot.CanOfferPlay())items.Add(Tuple.Create(new SearchKey("Play Longshot"),(Action)(()=>RunLongshot(false))));
                items.Add(Tuple.Create(new SearchKey("Open Longshot Launcher"),(Action)(()=>RunLongshot(true))));
            }
        }
        items.Add(Tuple.Create(new SearchKey("Settings   ·   General and Game watch"),(Action)(()=>OpenSettings(0))));
        items.Add(Tuple.Create(new SearchKey("Setup health   ·   Check settings, conflicts and configured games"),(Action)(()=>OpenHealthGroup(-1))));
        items.Add(Tuple.Create(new SearchKey("Manual choices   ·   Paused setup and saved preferences","holds opt out pinned"),(Action)(()=>OpenCoverage(Coverage.Manual))));
        items.Add(Tuple.Create(new SearchKey("Unverified coverage   ·   Inspect graphics evidence"),(Action)(()=>OpenCoverage(Coverage.Unknown))));
        var watchQueue=Tuple.Create(new SearchKey("Watch queue   ·   Pending checks, automatic repairs and retries"),(Action)(()=>OpenHealthGroup(QueueGroup)));
        var playOnce=Tuple.Create(new SearchKey("Play once   ·   Find renderers and create settings"),(Action)(()=>OpenHealthGroup((int)SetupGroup.Play)));
        items.Add(watchQueue);items.Add(playOnce);
        items.Add(Tuple.Create(new SearchKey("Recent checks   ·   Automatic setup results and retries"),(Action)(()=>OpenHealthGroup(RecentChecks))));
        items.Add(Tuple.Create(new SearchKey("Settings   ·   Libraries, tools and shortcuts"),(Action)(()=>OpenSettings(2))));
        if(Hardware.Current.Legacy)items.Add(Tuple.Create(new SearchKey("Settings   ·   Auto tune, DLSS and Neural Rendering"),(Action)OpenTuningSettings));
        if(games.Any(g=>g.Recomp||g.RecompListing))
            items.Add(Tuple.Create(new SearchKey("RecompLauncher   ·   Games and session reports"),(Action)ShowRecomp));
        items.Add(Tuple.Create(new SearchKey("Check LSFG   ·   Review startup issues"),(Action)ShowScaling));
        if(!diskStopped)items.Add(Tuple.Create(new SearchKey("Shared games   ·   Check LSFG filters and paths"),(Action)ReviewShared));
        items.Add(Tuple.Create(new SearchKey("LSFG   ·   Add or remove desktop app EXE"),(Action)PickDesktop));
        items.Add(Tuple.Create(new SearchKey("Library   ·   All games"),(Action)(()=>{Navigate(0);ClearSearch();})));
        int nextTitle=0;
        Action<int> includeTitles=limit=>{
            int count=existing==null?pending.Length:existing.Count;
            while(nextTitle<count&&items.Count<limit){
                int i=nextTitle++;
                Game title=existing==null?pending[i]:existing[i].Game;
                var key=existing==null?Listing.QuickTitle(title):existing[i].Quick;
                items.Add(Tuple.Create(key,(Action)(()=>ShowGame(title,0))));
            }
        };
        includeTitles(FinderLimit);
        int initial=items.Count;
        var shortcuts=new List<Tuple<SearchKey,Action>>();
        // Keep exact launcher requests separate from fuzzy game commands.
        // A game named "Open Lichii" must never stand in for the shortcut.
        var appActions=new Dictionary<string,Tuple<SearchKey,Action>>();
        var bindings=new Dictionary<KeyValuePair<string,string>,Tuple<SearchKey,Action>>();
        var offers=new FinderGames();
        var pickers=new List<Tuple<SearchKey,Action>>();
        bool toolsReady=false,pickersReady=false,directReady=false;
        HashSet<Action> exactCommands=null;
        var rows=new Dictionary<SearchKey,ListBoxItem>();
        Action refresh=delegate{
            string query=input.Text;
            ShowPart(placeholder,query.Length==0);
            var terms=new Terms(query);
            string target=terms.LichiiTarget();
            bool play=Regex.IsMatch(query,@"^\s*play(?:\s|$)",RegexOptions.IgnoreCase);
            if(target==null&&!String.IsNullOrWhiteSpace(query)&&inventory==games&&LabelsMatch(sources,games)){
                if(!toolsReady){
                    includeTitles(Int32.MaxValue);
                    AddFinderTools(items,current,sources);toolsReady=true;
                }
                if(!pickersReady||play&&!directReady){
                    offers.Update(this,pickers,play);
                    pickersReady=true;directReady=play;
                }
            }
            var pool=play?offers.Direct.Concat(shortcuts).Concat(pickers).Concat(items):items.Concat(shortcuts).Concat(pickers);
            Tuple<SearchKey,Action> requested;
            var results=target!=null?(appActions.TryGetValue(target,out requested)?
                new[]{requested}:Enumerable.Empty<Tuple<SearchKey,Action>>() ):
                String.IsNullOrWhiteSpace(query)?appActions.Where(x=>LaunchPadApps.IsPortable(x.Key)&&!LaunchPadApps.IsSection(x.Key)).Select(x=>x.Value).Distinct().Concat(items.Take(initial)):
                FinderMatches(pool,terms,query,playOnce,watchQueue);
            exactCommands=new HashSet<Action>();
            var nextRows=new Dictionary<SearchKey,ListBoxItem>();
            var ordered=new List<ListBoxItem>();
            foreach(var entry in results.Take(FinderLimit)){
                if(target!=null||terms.Exact(entry.Item1.Command))exactCommands.Add(entry.Item2);
                ListBoxItem item;
                if(!rows.TryGetValue(entry.Item1,out item)||!Object.ReferenceEquals(item.Tag,entry.Item2)){
                    item=new ListBoxItem{Content=new FinderContent(entry.Item1.Text),Tag=entry.Item2,Height=35};
                    AutomationProperties.SetName(item,entry.Item1.Text);
                    item.PreviewMouseLeftButtonUp+=delegate{
                        if(finder==null||finder.Child!=box||!choices.Items.Contains(item))return;
                        choices.SelectedItem=item;select();
                    };
                }
                nextRows[entry.Item1]=item;ordered.Add(item);
            }
            rows=nextRows;
            if(!ordered.SequenceEqual(choices.Items.Cast<ListBoxItem>())){
                choices.Items.Clear();
                foreach(var item in ordered)choices.Items.Add(item);
            }
            findHint.Text=exactCommands.Count>1?"Several installations match. Use ↓ to choose one before pressing Enter.":findTip;
            if(choices.Items.Count==0)choices.Items.Add(new ListBoxItem{Content=Txt(
                LaunchPadApps.IsPortable(target)||target==LaunchPadApps.LibraryOptions?"Lichii 4× unavailable. Check the setup in Launchers.":
                readingApps?"Checking launcher shortcuts…":target==null?"No results. Try another name.":
                "Standard shortcut unavailable. Refresh shortcuts in Launchers.",14,Muted),IsEnabled=false});
            else if(String.IsNullOrWhiteSpace(query)||exactCommands.Count>1||terms.Ordinal!=null&&exactCommands.Count==0){
                if(terms.Ordinal!=null&&exactCommands.Count==0)findHint.Text="No exact numbered title. Use ↓ to choose an action.";
                choices.SelectedIndex=-1;
                choices.ScrollIntoView(choices.Items[0]);
            }else{choices.SelectedIndex=0;choices.ScrollIntoView(choices.SelectedItem);}
        };
        input.TextChanged+=delegate{refresh();};
        finder.PreviewKeyDown+=delegate(object o,KeyEventArgs e){
            if(e.Key==Key.Escape)CloseFind();
            else if(e.Key==Key.Enter&&close.IsKeyboardFocused)CloseFind();
            else if(e.Key==Key.Enter){if(!e.IsRepeat)select();}
            else if(!MoveFinder(choices,e.Key,input.IsKeyboardFocusWithin))return;
            e.Handled=true;
        };
        Action<KeyValuePair<string,string>> addShortcut=delegate(KeyValuePair<string,string> app){
            if(LaunchPadApps.IsPortable(app.Key))return;
            Tuple<SearchKey,Action> binding;
            if(!bindings.TryGetValue(app,out binding)){
                    binding=Tuple.Create(new SearchKey("Open "+app.Key,LaunchPadApps.Aliases(app.Key),"Open "+app.Key),(Action)(()=>OpenApp(app)));
                bindings.Add(app,binding);
            }
            appActions[app.Key]=binding;shortcuts.Add(binding);
        };
        var libraryOptions=Tuple.Create(new SearchKey(LaunchPadApps.LibraryOptions,LaunchPadApps.Aliases(LaunchPadApps.LibraryOptions)),(Action)ShowFourLibraryOptions);
        var portableLibrary=Tuple.Create(new SearchKey("Open Lichii 4×   ·   DLSS FG",
            LaunchPadApps.Aliases(LaunchPadApps.PortableLibrary)),(Action)OpenLichiiFour);
        var portableMenu=Tuple.Create(new SearchKey("Open Home Menu 4×   ·   Lichii",
            LaunchPadApps.Aliases(LaunchPadApps.PortableMenu)),(Action)OpenPortableMenu);
        var portableGame=Tuple.Create(new SearchKey("Play a file in Lichii 4×   ·   XCI, NSP or NRO",
            LaunchPadApps.Aliases(LaunchPadApps.PortableGame)),(Action)PickPortableGame);
        var portableGuide=Tuple.Create(new SearchKey("View Lichii 4× setup   ·   Desktop RTX 3080 required",
            "portable home menu switch"),(Action)(()=>ShowReport(RendererMonitor.Portable)));
        var portableSections=new[]{LaunchPadApps.PortableUpdates,LaunchPadApps.PortableRecovery}.ToDictionary(
            key=>key,key=>Tuple.Create(new SearchKey("View "+key,LaunchPadApps.Aliases(key)),(Action)(()=>ShowPortableSection(key))));
        var reports=new Dictionary<int,Tuple<SearchKey,Action>>();
        Action<int> addReport=delegate(int index){
            Tuple<SearchKey,Action> binding;
            if(!reports.TryGetValue(index,out binding)){
                var label="Renderer report   ·   "+ReportName(index);
                string terms="fps output check performance status frames generation "+
                    (index==RendererMonitor.Portable?"portable 3080":index==RendererMonitor.Standard?"stock":"");
                binding=Tuple.Create(new SearchKey(label,terms),(Action)(()=>ShowReport(index)));
                reports.Add(index,binding);
            }
            shortcuts.Add(binding);
        };
        updateFinder=delegate{
            var previousExact=exactCommands;
            var previous=choices.SelectedItem as ListBoxItem;
            var saved=previous==null?null:previous.Tag;
            bool focus=choices.IsKeyboardFocusWithin;
            shortcuts.Clear();appActions.Clear();
            if(!diskStopped){
                if(ReportAvailable(RendererMonitor.Portable)){
                    if(RendererFG.OfferFour(Hardware.Current)){
                        appActions[LaunchPadApps.PortableLibrary]=portableLibrary;
                        appActions[LaunchPadApps.PortableMenu]=portableMenu;
                        appActions[LaunchPadApps.PortableGame]=portableGame;
                        shortcuts.Add(portableLibrary);shortcuts.Add(portableMenu);shortcuts.Add(portableGame);
                    }else{
                        appActions[LaunchPadApps.PortableLibrary]=appActions[LaunchPadApps.PortableMenu]=
                            appActions[LaunchPadApps.PortableGame]=portableGuide;
                        shortcuts.Add(portableGuide);
                    }
                    addReport(RendererMonitor.Portable);
                    appActions[LaunchPadApps.LibraryOptions]=libraryOptions;
                    shortcuts.Add(libraryOptions);
                    foreach(var section in portableSections){
                        appActions[section.Key]=section.Value;shortcuts.Add(section.Value);
                    }
                }
                foreach(var app in launcherApps)addShortcut(app);
                if(ReportAvailable(LongshotReport))addReport(LongshotReport);
                if(ReportAvailable(RendererMonitor.Standard))addReport(RendererMonitor.Standard);
                if(ReportAvailable(RendererMonitor.Vodka))addReport(RendererMonitor.Vodka);
            }
            pickersReady=directReady=false;
            refresh();
            // Discovery may replace a partial hit with an exact command.
            // Do not activate either target on the user's next Enter.
            if(previousExact!=null&&(saved==null||!previousExact.SetEquals(exactCommands))){
                choices.SelectedItem=null;
                if(!String.IsNullOrWhiteSpace(input.Text)&&choices.Items.Count>0&&choices.Items[0] is ListBoxItem&&((ListBoxItem)choices.Items[0]).IsEnabled)
                    findHint.Text="Results changed. Use ↓ to choose an action.";
            }else if(saved!=null){
                var match=choices.Items.Cast<ListBoxItem>().FirstOrDefault(x=>x.Tag==saved);
                choices.SelectedItem=match;
                if(match!=null)choices.ScrollIntoView(match);
            }
            if(focus)input.Focus();
        };
        if(!homePreview)ReadApps(false);
        updateFinder();input.Focus();
    }
    void ShowRecomp(){
        if(busy)return;
        Navigate(0);filter=12;filling=true;search.Clear();filling=false;Filter();
        var latest=games.Where(g=>g.Recomp&&g.LastRun!=null).OrderByDescending(g=>g.LastRun.WriteTime).FirstOrDefault();
        if(latest!=null)ShowGame(latest,0);
    }
    void ShowScaling(){
        if(busy)return;
        Navigate(0);filter=11;filling=true;search.Clear();filling=false;Filter();
    }
    void ClearSearch(){if(busy)return;filter=0;filling=true;search.Clear();filling=false;Filter();}
    void ShowGame(Game game,int tab){
        if(busy||game==null||!games.Contains(game))return;
        if(page!=0)Navigate(0);
        if(!list.Items.Contains(game))ClearSearch();
        if(!list.Items.Contains(game))return;
        list.SelectedItem=game;list.ScrollIntoView(game);if(section!=tab)Section(tab);
    }
    Game RunningGame(){
        if(busy||diskStopped)return null;
        var game=lastScalingFocus==null?null:lastScalingFocus.Game;
        return RecentScaling(game,DateTime.UtcNow)==null?null:game;
    }
    // Only reads game status. This operation can select a profile, never launch or edit it.
    sealed class LibraryFollow {
        internal readonly List<Game> Inventory;
        internal readonly Game Selection;
        internal readonly int Section;
        internal readonly System.Diagnostics.Stopwatch Age=System.Diagnostics.Stopwatch.StartNew();
        internal volatile bool Cancelled;
        sealed class Candidate {
            internal Game Game,Source;
            internal SessionTarget Target;
        }
        readonly List<Candidate> entries=new List<Candidate>();
        Candidate match;
        internal LibraryFollow(List<Game> games,Game selection,int section){
            Inventory=games;Selection=selection;Section=section;
            foreach(var g in games){
                if(!Eligible(g))continue;
                entries.Add(new Candidate{Game=g,Target=new SessionTarget(g),Source=new Game{Dir=g.Dir,Exe=g.Exe}});
            }
        }
        static bool Eligible(Game g){
            return g!=null&&g.HasEncore&&!g.Deferred&&!g.Incomplete&&!g.Blocked&&!g.Ambiguous&&
                !String.IsNullOrWhiteSpace(g.Dir)&&!String.IsNullOrWhiteSpace(g.Exe);
        }
        internal bool Any {get{return entries.Count>0;}}
        internal void Read(Func<Game,bool> running){
            foreach(var item in entries){
                if(Cancelled||Age.ElapsedMilliseconds>=2000)return;
                try{if(running(item.Source)){match=item;return;}}
                catch(Exception ex){if(Game.DiskFault(ex))throw;}
            }
        }
        internal Game Resolve(List<Game> games,Game selected,int section){
            if(Cancelled||Age.ElapsedMilliseconds>=2000||match==null||games!=Inventory||
                selected!=Selection||section!=Section||!Eligible(match.Game)||match.Game.Dir!=match.Source.Dir||
                match.Game.Exe!=match.Source.Exe||match.Target.Issue(games,match.Game)!=null)return null;
            return match.Game;
        }
    }
    LibraryFollow following;
    void CancelLibraryFollow(){if(following!=null)following.Cancelled=true;}
    bool AllowLibraryFollow(){
        return !IsDisposed&&!Disposing&&!homePreview&&Visible&&Enabled&&WindowState!=Forms.FormWindowState.Minimized&&
            page==0&&!busy&&inventoryLoaded&&!diskStopped&&!checkingLaunch&&!awaitingSelection&&
            finder==null&&filter==0&&search.Text==""&&!search.IsKeyboardFocused&&!typing.IsEnabled&&
            (openMenu==null||!openMenu.IsOpen)&&OwnedForms.Length==0;
    }
    void FindRunningGame(){
        if(following!=null||!AllowLibraryFollow())return;
        var request=new LibraryFollow(games,Selected,section);
        if(!request.Any)return;
        following=request;
        var worker=new System.ComponentModel.BackgroundWorker();
        worker.DoWork+=delegate{request.Read(g=>{
            var live=Live.Read(g);
            return live!=null&&live.Running(g);
        });};
        worker.RunWorkerCompleted+=delegate(object sender,System.ComponentModel.RunWorkerCompletedEventArgs result){
            worker.Dispose();
            if(following!=request)return;
            following=null;
            if(IsDisposed||Disposing)return;
            if(result.Error!=null){if(Game.DiskFault(result.Error))HaltMonitoring();return;}
            if(!AllowLibraryFollow()||Forms.Form.ActiveForm!=this||RunningGame()!=null)return;
            var current=request.Resolve(games,Selected,section);
            if(current!=null&&current!=Selected)ShowGame(current,0);
        };
        worker.RunWorkerAsync();
    }
    void FollowGame(){
        if(finder!=null||page!=0||busy||awaitingSelection||filter!=0||search.Text!="")return;
        var current=RunningGame();
        if(current!=null&&current!=Selected)ShowGame(current,0);else UpdateDashboard();
        if(current==null)FindRunningGame();
    }
    const int ReviewFilter=13,WaitingFilter=14,MatchedFilter=15,VerifiedFilter=16,ProfileFilter=17,StoreFilter=18;
    string selectedStore;
    internal static bool StoreMatch(Game g,string store){
        return !g.Deferred&&!g.Desktop&&g.Install!=null&&g.Platform==store;
    }
    void ShowStore(string store){
        if(busy||checkingLaunch||diskStopped)return;
        selectedStore=store;shownFilter=-1;
        HealthFilter(StoreFilter);
        search.Focus();
    }
    string FilterLabel(){return filter==StoreFilter?selectedStore:filterNames[filter];}
    readonly string[] filterNames={"All games","Mod installed","Ready to install","DLSS detected","Blocked","Cached only","LSFG profiles","Encore installed","Configured","Encore ready","Non-Steam games","Check LSFG","RecompLauncher","Needs review","Waiting for gameplay","Matched LSFG profiles","Verified Encore","Mods and profiles"};
    internal static bool HealthMatch(Game g,int which){
        bool review=g.RuleChanged||g.ReviewScaling||g.RecompCrash||g.RecompListing||g.ReviewLaunch;
        switch(which){
            case ReviewFilter:return review;
            case WaitingFilter:return !review&&!g.BrowseOnly&&g.Scaling!=null&&g.Scaling.NeedsProof;
            case MatchedFilter:return !review&&g.Scaling!=null&&g.Scaling.Matched;
            case VerifiedFilter:return !review&&VerifiedEncore(g);
            default:return true;
        }
    }
    void HealthFilter(int which){
        if(busy||diskStopped)return;
        Navigate(0);filter=which;filling=true;search.Clear();filling=false;Filter();
    }
    System.Windows.Controls.Primitives.Popup openMenu;
    internal static int MenuIndex(int current,int count,Key key){
        if(count<=0)return -1;
        if(key==Key.Home)return 0;
        if(key==Key.End)return count-1;
        if(key==Key.Up)return current<=0?count-1:current-1;
        if(key==Key.Down)return (current+1)%count;
        return -1;
    }
    void ActionsMenu(Button anchor,IEnumerable<Tuple<string,Action>> choices){
        var panel=Stack();panel.Resources=view.Resources;panel.SetValue(TextBlock.FontFamilyProperty,new Media.FontFamily("Segoe UI"));
        foreach(var choice in choices){
            if(choice==null)continue;
            var current=Selected;
            var b=Btn(choice.Item1,null,()=>{if(!busy&&Selected==current)choice.Item2();},false,true);b.Foreground=White;b.MinWidth=168;
            ((StackPanel)b.Content).HorizontalAlignment=HorizontalAlignment.Left;
            Put(panel,b);
        }
        var choicesView=new ScrollViewer{Content=panel,MaxHeight=Math.Min(420,Math.Max(150,view.ActualHeight-260)),
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Focusable=false};
        var popup=new System.Windows.Controls.Primitives.Popup{PlacementTarget=anchor,Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom,AllowsTransparency=true,StaysOpen=false,Child=Box(choicesView,6,Surface,10),VerticalOffset=5};
        panel.AddHandler(Button.ClickEvent,new RoutedEventHandler(delegate{popup.IsOpen=false;}),true);
        KeyboardNavigation.SetTabNavigation(panel,KeyboardNavigationMode.Cycle);
        panel.PreviewKeyDown+=delegate(object o,KeyEventArgs e){
            if(e.Key==Key.Escape){popup.IsOpen=false;anchor.Focus();e.Handled=true;return;}
            var buttons=panel.Children.OfType<Button>().Where(x=>x.IsEnabled).ToList();
            int i=MenuIndex(buttons.FindIndex(x=>x.IsKeyboardFocusWithin),buttons.Count,e.Key);
            if(i>=0){buttons[i].Focus();buttons[i].BringIntoView();e.Handled=true;}
        };
        openMenu=popup;popup.Closed+=delegate{if(openMenu==popup)openMenu=null;};
        popup.IsOpen=true;panel.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
    }
    static Tuple<string,Action> Entry(string text,Action action){return Tuple.Create(text,action);}
    void FilterBar(){
        shownFilter=filter;
        var clear=Get<Button>("clearFilter");
        ShowPart(clear,filter!=0&&filter!=8);
        clear.Content=FilterLabel()+"     ×";
        AutomationProperties.SetName(clear,"Clear filter "+FilterLabel());
        clear.IsEnabled=!busy;
        string prompt="Search games";
        Get<TextBlock>("placeholder").Text=prompt;
        AutomationProperties.SetName(search,prompt);
        var p=Get<StackPanel>("filters");p.Children.Clear();
        foreach(int n in new[]{0,8,-1}){
            Button b=null;bool active=n<0?filter!=0&&filter!=8:filter==n;
            b=Btn(n==0?"All":n==8?"Configured":"Filters",n<0?"\uE71C":null,delegate{
                if(n<0)ActionsMenu(b,filterNames.Select((s,i)=>Entry((i==filter?"✓  ":"")+s,()=>{filter=i;Filter();})));
                else{filter=n;Filter();}
            },false,true,n<0?FilterLabel():null);
            b.Padding=new Thickness(10,5,10,5);b.MinHeight=30;b.FontSize=12;b.Margin=new Thickness(0,0,3,0);
            if(active){b.Background=InkBrush("#2C293F");b.Foreground=Purple;}
            Put(p,b);
        }
    }
    // Keep the selection tied to one installation. Two editions may have
    // identical display names, especially when one of the drives is excluded.
    int LibraryFocusIndex(){
        return Selected!=null&&new Terms(search.Text).Exact(Selected.Name)?list.SelectedIndex:0;
    }
    static Game RescannedSelection(List<Game> inventory,Game previous){
        if(previous==null||previous.Ambiguous||String.IsNullOrWhiteSpace(previous.Root))return null;
        bool store=!String.IsNullOrEmpty(previous.AppId);
        var matches=inventory.Where(g=>g.AppId==previous.AppId&&g.Platform==previous.Platform&&
            (store||g.Name==previous.Name&&String.Equals(g.Root,previous.Root,StringComparison.OrdinalIgnoreCase)&&
                String.Equals(g.Exe,previous.Exe,StringComparison.OrdinalIgnoreCase))).Take(2).ToArray();
        if(matches.Length!=1||matches[0].Ambiguous)return null;
        var candidate=matches[0];
        // Non-Steam inventory IDs identify the store and folder. Verify
        // the product too before carrying a selection across a new scan.
        var old=previous.Launcher;var next=candidate.Launcher;
        if(old!=null||next!=null){
            if(old==null||next==null||old.Id!=next.Id)return null;
            if(String.IsNullOrWhiteSpace(old.Id)&&
                (String.IsNullOrWhiteSpace(previous.Exe??old.Exe)||previous.Name!=candidate.Name||
                 !String.Equals(old.Exe,next.Exe,StringComparison.OrdinalIgnoreCase)||
                 !String.Equals(previous.Exe,candidate.Exe,StringComparison.OrdinalIgnoreCase)))return null;
        }
        return String.Equals(candidate.Library,previous.Library,StringComparison.OrdinalIgnoreCase)&&
            String.Equals(candidate.Root,previous.Root,StringComparison.OrdinalIgnoreCase)?candidate:null;
    }
    internal static Game Replacement(IEnumerable<Game> games,Game previous){
        if(previous==null||previous.Install==null)return null;
        var matches=games.Where(x=>x.Install!=null&&x.AppId==previous.AppId&&
            x.Install.Key==previous.Install.Key).Take(2).ToArray();
        return matches.Length==1?matches[0]:null;
    }
    Game preferred;
    bool preferredSetup;
    bool awaitingSelection;
    void Filter(bool preserveProfile=false){
        if(filling||busy||list==null)return;
        if(ApplyFilter(preserveProfile))RefreshDetails();
    }
    // Keep identity resolution and the list update separate from file-backed
    // profile checks. Only a completed selection can start a details refresh.
    bool ApplyFilter(bool preserveProfile){
        typing.Stop();filling=true;
        Game prev=Selected;
        bool rebuilt=indexed!=games||!LabelsMatch(labelSources,games);
        bool changeFilter=filter!=shownFilter;
        bool follow=false;
        try{
            if(rebuilt)Reindex();
            var terms=new Terms(search.Text);
            var results=new List<Game>();int f=filter;
            foreach(var item in listings){
                var g=item.Game;
                if(g.BrowseOnly&&(f==2||f==9))continue;
                if(f==StoreFilter&&!StoreMatch(g,selectedStore))continue;
                if(f>=ReviewFilter&&!HealthMatch(g,f))continue;
                bool installed=g.ListedManaged||g.HasEncore;
                if(f==1&&!installed||f==2&&(!g.Ready&&!g.EncoreReady&&g.Upgrade==null||g.External!="")||f==3&&!g.FoundSR&&!g.FoundFG||f==4&&(!g.FoundFG||g.Ready||g.EncoreReady||g.Upgrade!=null||installed)||f==5&&!g.Deferred||f==6&&g.External==""||f==7&&!EncoreInstalled(g)||f==8&&!LibraryConfigured(g)||f==ProfileFilter&&!installed&&g.External==""&&!(g.Recomp&&g.RecompMode=="native")||f==9&&!g.EncoreReady&&g.Upgrade==null||f==10&&g.Launcher==null&&!g.RecompListing||f==11&&!g.RuleChanged&&!g.ReviewScaling||f==12&&!g.Recomp&&!g.RecompListing)continue;
                if(item.Library.Matches(terms))results.Add(g);
            }
            int exact=terms.Promote(results,g=>g.Name);
            var candidates=exact>0&&search.IsKeyboardFocused?results.GetRange(0,exact):results;
            bool restoring=preferred!=null||rebuilt&&prev!=null&&(preserveProfile||!games.Contains(prev));
            var prior=preferred??prev;
            var match=restoring?RescannedSelection(games,prior):prev;
            if(match!=null&&!candidates.Contains(match))match=null;
            bool setup=preferred!=null?preferredSetup:section==SetupTab;
            bool preserveSession=preferred==null&&section==3&&match!=null&&UsableEncore(match)&&
                (match==prev||match==Replacement(candidates,prev));
            preferred=null;preferredSetup=false;
            if(!restoring&&match==null&&rebuilt&&prev==null&&!awaitingSelection&&search.Text==""&&filter==0){match=RunningGame();follow=match==null;}
            if(rebuilt||!results.SequenceEqual(list.Items.Cast<Game>())||exact>0&&match!=prev&&search.IsKeyboardFocused){
                awaitingSelection=match==null&&(restoring||awaitingSelection&&prev==null);
                list.ItemsSource=results;
                if(results.Count>0){
                    list.SelectedItem=awaitingSelection?null:match??results[0];
                    if(list.SelectedItem!=null)list.ScrollIntoView(list.SelectedItem);
                }
            }
            if(prev!=Selected)section=match==Selected&&match!=null&&restoring?
                (setup?SetupTab:preserveSession?3:0):0;
            count.Text=results.Count==games.Count?games.Count.ToString():results.Count+" / "+games.Count;
            int titles=games.Count(SetupResult.Include);
            count.ToolTip=FilterLabel()+" · "+String.Join("  ",drives)+(titles==games.Count?"":"\n"+titles+" games in Play. Library also includes "+(games.Count-titles)+" utility entries.");
            AutomationProperties.SetHelpText(count,(string)count.ToolTip);
        }finally{filling=false;}
        if(page==0)UpdateLibraryEncore();
        if(changeFilter)FilterBar();
        if(follow)FindRunningGame();
        return rebuilt&&!preserveProfile||prev!=Selected||Selected==null||profile!=Selected;
    }
    void RetireLibrary(){
        playWindow=null;
        appGeneration++;appsLoaded=false;updatePicker=null;launcherApps.Clear();
        if(typing!=null)typing.Stop();
        lastGame=null;profile=null;updatePage=null;section=0;
        games=new List<Game>();indexed=null;listings=null;
        labelSources=null;savedLabels=null;
        if(view==null)return;
        CloseFind();
        if(openMenu!=null)openMenu.IsOpen=false;
        filling=true;
        try{list.ItemsSource=null;count.Text="…";count.ToolTip=null;}
        finally{filling=false;}
        heroSlot=below=null;
        DrawProfile(true);
    }
}
