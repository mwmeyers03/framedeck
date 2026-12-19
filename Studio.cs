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
    public string CardName {get{return Name;}}
    public string Dot {get{return Deferred?"#777F94":RecompCrash||ReviewScaling||ReviewLaunch?"#FFBD82":HasEncore||Recomp&&RecompMode=="native"||External!=""||CanChange?"#63E6BB":Ready||EncoreReady||Upgrade!=null?"#BAACFF":Blocked?"#FFBD82":"#828A9D";}}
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
    static readonly Brush White=InkBrush("#F5F5FA"),Muted=InkBrush("#AEB6CA"),Subtle=InkBrush("#939BB1"),Purple=InkBrush("#BAACFF"),Surface=InkBrush("#171B26"),LineColor=InkBrush("#282E3D"),Green=InkBrush("#63E6BB"),Amber=InkBrush("#FFD397"),ClearBrush=Brushes.Transparent,Dark=InkBrush("#12141B");
    static Brush InkBrush(string hex){var brush=(SolidColorBrush)new BrushConverter().ConvertFromString(hex);brush.Freeze();return brush;}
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
        body.IsEnabled=globalBody.IsEnabled=false;
        Notify(message+"    ·    Esc to cancel");
        var cancel=Get<Button>("cancelCheck");
        ShowPart(Get<Button>("dismiss"),false);ShowPart(cancel,true);cancel.Focus();
        return launchCheck;
    }
    void CancelLaunch(){
        if(launchCheck!=null&&launchCheck.Cancel())Notify("Cancelled. Finishing the background check.");
    }
    bool FinishLaunch(LaunchCheck request){
        if(request!=launchCheck||IsDisposed||Disposing)return false;
        launchCheck=null;
        body.IsEnabled=globalBody.IsEnabled=true;
        var cancel=Get<Button>("cancelCheck");
        if(cancel.IsKeyboardFocused)navigation[page].Focus();
        ShowPart(cancel,false);ShowPart(Get<Button>("dismiss"),true);
        bool allowed=request.Finish(page,page==0?Selected:null,!busy&&!diskStopped&&Enabled&&Visible&&
            WindowState!=Forms.FormWindowState.Minimized&&finder==null&&OwnedForms.Length==0);
        if(!busy&&!diskStopped)Notify(allowed?"":"Action cancelled.");
        return allowed;
    }
    bool RefreshHardwareIfChanged(Hardware before){
        if(before.Family==Hardware.Current.Family&&before.Name==Hardware.Current.Name&&before.DriverKey==Hardware.Current.DriverKey)return false;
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
    void PlayGame(Game g){
        if(busy||checkingLaunch||diskStopped||page!=0||g!=Selected||DateTime.UtcNow-lastLaunch<TimeSpan.FromSeconds(2))return;
        var scope=drives.ToArray();
        var request=BeginLaunch("Checking "+g.Platform+"…");
        var previous=Hardware.Current;
        var dispatcher=view.Dispatcher;
        System.Threading.ThreadPool.QueueUserWorkItem(delegate{
            string uri=null;System.Diagnostics.ProcessStartInfo command=null;Exception error=null;
            try{
                if(g.HasEncore||g.ListedManaged)Hardware.Detect();
                command=GamePlay.Prepare(g,scope,out uri);
            }catch(Exception ex){error=ex;}
            if(dispatcher.HasShutdownStarted)return;
            dispatcher.BeginInvoke(new Action(delegate{
                bool allowed=FinishLaunch(request);
                if(IsDisposed||Disposing)return;
                if(error!=null&&Game.DiskFault(error)){HaltMonitoring();return;}
                if(RefreshHardwareIfChanged(previous)||busy||diskStopped)return;
                if(!allowed||!games.Contains(g))return;
                if(error!=null){Notify(error.Message);return;}
                if(command==null||!scope.SequenceEqual(drives,StringComparer.OrdinalIgnoreCase)||uri==null||uri!=GamePlay.Route(g)){Notify("Game details changed. Rescan with F5.");return;}
                try{
                    using(var client=System.Diagnostics.Process.Start(command)){}
                    lastLaunch=DateTime.UtcNow;
                    Notify("Sent "+g.Name+" to "+g.Platform+".");
                }catch(Exception ex){
                    if(Game.DiskFault(ex))HaltMonitoring();
                    else Notify("Couldn’t open "+g.Platform+". Check that the launcher is installed and signed in.");
                }
            }));
        });
    }
    static void ShowPart(UIElement node,bool yes){node.Visibility=yes?Visibility.Visible:Visibility.Collapsed;}
    string pendingNotice;
    void Notify(string text){
        if(view==null){pendingNotice=text;return;}
        if(checkingLaunch&&String.IsNullOrWhiteSpace(text))return;
        Get<TextBlock>("notice").Text=text??"";
        ShowPart(Get<Border>("alert"),!String.IsNullOrWhiteSpace(text));
    }
    [DllImport("user32.dll")]static extern bool SetProcessDPIAware();
    [DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(IntPtr hwnd,int flag,ref int value,int len);
    static void EnableDpi(){try{SetProcessDPIAware();}catch{}}
    void InitializeStudio(){
        Text="FrameDeck";BackColor=StudioSurface.Back;ForeColor=System.Drawing.Color.White;
        Font=new System.Drawing.Font("Segoe UI",10);AutoScaleMode=Forms.AutoScaleMode.None;
        StartPosition=Forms.FormStartPosition.CenterScreen;
        var area=Forms.Screen.FromPoint(Forms.Cursor.Position).WorkingArea;
        double dpi;
        using(var g=System.Drawing.Graphics.FromHwnd(IntPtr.Zero))dpi=g.DpiX/96.0;
        double scale=Math.Min(1,Math.Min((area.Width-32)/(960*dpi),(area.Height-54)/(570*dpi)));
        MinimumSize=new System.Drawing.Size((int)(955*dpi*scale),(int)(550*dpi*scale));
        ClientSize=new System.Drawing.Size(Math.Min(area.Width-30,(int)(1240*dpi)),Math.Min(area.Height-57,(int)(804*dpi)));
        HandleCreated+=delegate{try{int flag=1;DwmSetWindowAttribute(Handle,20,ref flag,4);}catch{}};
        System.Windows.Media.RenderOptions.ProcessRenderMode=System.Windows.Interop.RenderMode.SoftwareOnly;
        using(var stream=typeof(Deck).Assembly.GetManifestResourceStream("Studio.xaml"))
            view=(Grid)System.Windows.Markup.XamlReader.Load(stream);
        if(scale<1)view.LayoutTransform=new ScaleTransform(scale,scale);
        var host=StudioSurface.Create(view);
        Controls.Add(host);
        list=Get<Ui.ListBox>("gamesList");search=Get<TextBox>("search");count=Get<TextBlock>("count");
        body=Get<StackPanel>("body");globalBody=Get<StackPanel>("globalBody");
        var tabs=Get<StackPanel>("nav");
        navigation.Add(Put(tabs,Btn("Library","\uE8F1",()=>Navigate(0))));
        navigation.Add(Put(tabs,Btn("Launchers","\uECAA",()=>Navigate(1))));
        navigation.Add(Put(tabs,Btn("Settings","\uE713",()=>Navigate(2))));
        navigation.Add(Put(tabs,Btn("Health","\uE9D9",()=>Navigate(HealthPage))));
        foreach(var b in navigation)PageLink(b,false,true);
        var tools=Get<StackPanel>("utilities");
        var scaling=Put(tools,Btn("LSFG","\uE8A7",OpenScalingApp,false,false,"Open Lossless Scaling via Steam. Existing Auto Scale rules can activate."));
        scaling.Padding=new Thickness(9,5,9,5);scaling.Margin=new Thickness(0,0,8,0);
        AutomationProperties.SetName(scaling,"Open Lossless Scaling");
        var find=Put(tools,Btn("Quick find","\uE721",QuickFind,false,false,"Search games and pages (Ctrl+K)"));
        find.Background=Dark;find.BorderBrush=LineColor;find.Foreground=Muted;find.Padding=new Thickness(11,5,7,5);
        var key=Put((StackPanel)find.Content,Chip("Ctrl K",Muted,InkBrush("#252937")));
        key.Margin=new Thickness(17,0,0,0);key.Padding=new Thickness(6,2,6,2);
        var hide=Put(tools,Btn("To tray","\uE896",MinimizeDeck,false,true,"Hide FrameDeck and keep monitoring"));
        hide.Margin=new Thickness(6,0,0,0);
        view.SizeChanged+=delegate{
            bool roomy=view.ActualWidth>=1110;
            ShowPart(key,roomy);
            foreach(var button in new[]{find,hide}){
                var row=(StackPanel)button.Content;
                ShowPart(row.Children[1],roomy);
                ((TextBlock)row.Children[0]).Margin=new Thickness(0,0,roomy?9:0,0);
            }
        };
        Get<Button>("clearFilter").Click+=delegate{if(!busy){filter=0;Filter();search.Focus();}};
        var side=Get<StackPanel>("libraryTools");
        scanning.Add(Put(side,Btn("","\uE72C",Scan,false,true,"Rescan selected drives (F5)")));
        scanning.Add(Put(side,Btn("","\uE710",()=>Browse(null,null),false,true,"Add a game library")));
        scanning.Add(Put(Get<StackPanel>("libraryBottom"),Btn("Manage libraries","\uEDA2",ChooseDrives,false,true)));
        Get<Button>("dismiss").Click+=delegate{Notify("");};
        Get<Button>("cancelCheck").Click+=delegate{CancelLaunch();};
        typing=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(135)};
        typing.Tick+=delegate{typing.Stop();Filter();};
        list.SelectionChanged+=delegate{if(page==0)CancelLaunch();if(filling||busy)return;section=0;RefreshDetails();};
        search.TextChanged+=delegate{ShowPart(Get<TextBlock>("placeholder"),search.Text.Length==0);ShowPart(Get<TextBlock>("keyHint"),search.Text.Length==0);ScheduleFilter();};
        view.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
            if(checkingLaunch&&e.IsRepeat&&(e.Key==Key.Enter||e.Key==Key.Space)){e.Handled=true;return;}
            if(e.Key==Key.Escape&&checkingLaunch){CancelLaunch();e.Handled=true;return;}
            if(Keyboard.Modifiers==System.Windows.Input.ModifierKeys.Control&&e.Key==Key.K){QuickFind();e.Handled=true;return;}
            if(finder!=null)return;
            if(Keyboard.Modifiers==System.Windows.Input.ModifierKeys.Control&&e.Key>=Key.D1&&e.Key<=Key.D4&&page==0&&!busy&&UsableEncore(Selected)){
                ChooseGameTab(new[]{0,1,3,2}[(int)e.Key-(int)Key.D1]);
            }else if(Keyboard.Modifiers==System.Windows.Input.ModifierKeys.Control&&e.Key==Key.F){Navigate(0);search.Focus();search.SelectAll();}
            else if(e.Key==Key.Escape){if(page!=0)Navigate(0);else if(search.Text!=""||filter!=0)ClearSearch();else Section(0);}
            else if(e.Key==Key.F5)Scan();
            else if(e.Key==Key.Enter&&list.IsKeyboardFocusWithin&&Keyboard.Modifiers==System.Windows.Input.ModifierKeys.None){
                if(!e.IsRepeat)ActivateGame(Selected);
            }
            else if((e.Key==Key.Down||e.Key==Key.Enter)&&search.IsFocused){
                FlushSearch();if(list.Items.Count==0){e.Handled=true;return;}
                list.SelectedIndex=0;list.Focus();list.ScrollIntoView(Selected);
                var item=list.ItemContainerGenerator.ContainerFromIndex(0) as ListBoxItem;if(item!=null)item.Focus();
            }else return;
            e.Handled=true;
        };
        Navigate(0);FilterBar();
        if(pendingNotice!=null){Notify(pendingNotice);pendingNotice=null;}
    }
    void Navigate(int index){
        if(page==HealthPage&&index!=page)StopAudit();
        if(index!=page)CancelLaunch();
        FlushSearch();CloseFind();
        bool revisit=page!=0&&index==0&&section==SetupTab;
        if(index!=0&&page==0&&(section==3||section==SetupTab))CancelHistory();
        page=index;
        ShowPart(Get<Grid>("library"),page==0);ShowPart(Get<ScrollViewer>("globalPage"),page!=0);
        for(int i=0;i<navigation.Count;i++)SelectLink(navigation[i],i==index);
        Get<ScrollViewer>("globalPage").ScrollToTop();
        if(index==1)LauncherPage();
        else if(index==2)SettingsPage();
        else if(index==HealthPage)LibraryHealth();
        else if(Selected!=null&&profile!=Selected)RefreshDetails();
        else if(!busy&&Visible){
            if(revisit)Section(SetupTab,false);
            else if(section==3&&Selected!=null&&historyRead==null)Section(3);
            else UpdateDashboard();
        }
    }
    void BusyState(){
        if(view==null)return;
        foreach(var b in scanning)b.IsEnabled=!busy;
        Get<Button>("clearFilter").IsEnabled=list.IsEnabled=search.IsEnabled=Get<StackPanel>("filters").IsEnabled=!busy;
        if(page==2)SettingsPage();else if(page==1)LauncherPage();else if(page==HealthPage)LibraryHealth();
    }
    static string Fold(string phrase){
        return Regex.Replace((phrase??"").ToLowerInvariant(),@"[^\p{L}\p{N}]","");
    }
    sealed class Terms {
        public readonly string[] Raw,Plain;
        public Terms(string text){
            Raw=(text??"").Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
            Plain=Array.ConvertAll(Raw,Fold);
        }
    }
    // Index acronyms and punctuation-free variants once per library snapshot.
    // A query only folds the typed terms. Matching never opens game files.
    sealed class SearchKey {
        public readonly string Text;
        readonly string flat,initials,shortName,aliases;
        readonly string[] pairs;
        public SearchKey(string text){
            Text=text??"";
            aliases=Text.StartsWith("Open ")&&Text.Contains("   ·   Choose ")?"play":
                Text=="Open Lossless Scaling"?"lsfg launch start":
                Text.StartsWith("Compare CSV")?"analyze report timing frametime frametimes benchmark stutter spikes presentmon capframex":
                Text.StartsWith("Session report   ·")?"spike spikes stutter hitches hitch freezes drops history session timeline slowest worst":
                Text.StartsWith("Performance   ·")?"fps frame time gpu cpu latency pacing timing monitor graph live":
                Text.StartsWith("Auto tune   ·")?"dlss tune tests trials benchmark quality model settings optimization":"";
            var words=Regex.Matches(Text.ToLowerInvariant(),@"[\p{L}\p{N}]+").Cast<Match>().Select(m=>m.Value).ToArray();
            flat=String.Concat(words);
            initials=new string(words.Select(x=>x[0]).ToArray());
            shortName=String.Concat(words.Select(x=>Regex.IsMatch(x,"^[ivx]+$")?x:x.Substring(0,1)));
            pairs=new string[Math.Max(0,words.Length-1)];
            for(int i=0;i<pairs.Length;i++)pairs[i]=words[i][0]+words[i+1];
        }
        public bool Matches(Terms terms){
            for(int i=0;i<terms.Raw.Length;i++){
                if(Text.IndexOf(terms.Raw[i],StringComparison.OrdinalIgnoreCase)>=0||terms.Raw[i].Length>=3&&aliases.IndexOf(terms.Raw[i],StringComparison.OrdinalIgnoreCase)>=0)continue;
                string part=terms.Plain[i];
                if(part.Length<2||!(flat.Contains(part)||initials.Contains(part)||shortName.Contains(part)||Array.IndexOf(pairs,part)>=0))return false;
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
            Library=new SearchKey(g.Name+" "+(g.Recomp?Path.GetFileName(g.Exe):"")+" "+Drive(g)+" "+g.ModeLabel+" "+badge+" "+DisplayBadge(g)+" "+(g.Scaling!=null?Path.GetFileName(g.Scaling.File):"")+" "+g.Features+" "+g.Platform+" "+g.AppId);
            Quick=new SearchKey(g.Name+"   ·   "+g.CardStatus);
        }
    }
    List<Game> indexed;
    List<Listing> listings;
    int shownFilter=-1;
    System.Windows.Threading.DispatcherTimer typing;
    void Reindex(){
        listings=games.OrderBy(x=>x.HasEncore?0:x.CanChange?1:x.External!=""?2:x.Ready||x.EncoreReady||x.Upgrade!=null?3:4)
            .ThenBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase).Select(g=>new Listing(g)).ToList();
        indexed=games;
    }
    void ScheduleFilter(){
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
        Grid.SetRowSpan(finder,3);Put(view,finder);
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
        Put(panel,Txt("Type “play” and a game, or “open” and a launcher",13,Muted));Gap(panel,10);
        var choices=Put(panel,new ListBox{Background=ClearBrush,BorderThickness=new Thickness(0),Height=Math.Floor(FinderHeight(view.ActualHeight)/39)*39});
        AutomationProperties.SetName(choices,"Games and actions");
        ScrollViewer.SetHorizontalScrollBarVisibility(choices,ScrollBarVisibility.Disabled);
        Divider(panel,9);
        Put(panel,Txt("↑ ↓    Navigate             Enter    Select             Esc    Close",12,Subtle));
        Action select=delegate{
            var picked=choices.SelectedItem as ListBoxItem;
            if(picked==null||picked.Tag==null)return;
            var run=(Action)picked.Tag;CloseFind();
            try{run();}catch(Exception ex){if(Game.DiskFault(ex))HaltMonitoring();else Notify(ex.Message);}
        };
        var items=new List<Tuple<SearchKey,Action>>();
        Game current=Selected;
        if(current!=null)items.Add(Tuple.Create(new SearchKey("Game setup   ·   "+current.Name),(Action)(()=>ShowGame(current,SetupTab))));
        if(UsableEncore(current)){
            items.Add(Tuple.Create(new SearchKey("Performance   ·   "+current.Name),(Action)(()=>ShowGame(current,1))));
            items.Add(Tuple.Create(new SearchKey("Session report   ·   "+current.Name),(Action)(()=>ShowGame(current,3))));
            if(current.Info.Eligible)items.Add(Tuple.Create(new SearchKey("Auto tune   ·   "+current.Name),(Action)(()=>ShowGame(current,2))));
        }
        items.Add(Tuple.Create(new SearchKey("Open Lossless Scaling"),(Action)OpenScalingApp));
        if(!diskStopped)items.Add(Tuple.Create(new SearchKey("Compare CSV   ·   Frame pacing"),(Action)(()=>AnalyzeFrames(null))));
        items.Add(Tuple.Create(new SearchKey("Launchers   ·   Longshot, Steam, Epic, Recomp, GTA, Lichii & Eden"),(Action)(()=>Navigate(1))));
        if(!diskStopped&&File.Exists(Longshot.LauncherPath)){
            if(Longshot.CanOfferPlay())items.Add(Tuple.Create(new SearchKey("Play Longshot"),(Action)(()=>RunLongshot(false))));
            items.Add(Tuple.Create(new SearchKey("Open Longshot Launcher"),(Action)(()=>RunLongshot(true))));
        }
        items.Add(Tuple.Create(new SearchKey("Settings   ·   General and Game watch"),(Action)(()=>OpenSettings(0))));
        items.Add(Tuple.Create(new SearchKey("Setup health   ·   Check settings, conflicts and configured games"),(Action)(()=>Navigate(HealthPage))));
        items.Add(Tuple.Create(new SearchKey("Settings   ·   Libraries, tools and shortcuts"),(Action)(()=>OpenSettings(2))));
        if(Hardware.Current.Legacy)items.Add(Tuple.Create(new SearchKey("Settings   ·   Auto tune, DLSS and Neural Rendering"),(Action)OpenTuningSettings));
        if(games.Any(g=>g.Recomp||g.RecompListing))
            items.Add(Tuple.Create(new SearchKey("RecompLauncher   ·   Games and session reports"),(Action)ShowRecomp));
        items.Add(Tuple.Create(new SearchKey("Check LSFG   ·   Review startup issues"),(Action)ShowScaling));
        if(!diskStopped)items.Add(Tuple.Create(new SearchKey("Shared games   ·   Check LSFG filters and paths"),(Action)ReviewShared));
        items.Add(Tuple.Create(new SearchKey("LSFG   ·   Add or remove desktop app EXE"),(Action)PickDesktop));
        items.Add(Tuple.Create(new SearchKey("Library   ·   All games"),(Action)(()=>{Navigate(0);ClearSearch();})));
        if(indexed!=games)Reindex();
        foreach(var item in listings)items.Add(Tuple.Create(item.Quick,(Action)(()=>ShowGame(item.Game,0))));
        int initial=items.Count;
        var shortcuts=new List<Tuple<SearchKey,Action>>();
        var bindings=new Dictionary<Tuple<Game,string,string>,Action>();
        var playItems=new List<Tuple<SearchKey,Action>>();
        foreach(var item in listings.Where(x=>!diskStopped&&GamePlay.Route(x.Game)!=null)){
            var game=item.Game;
            playItems.Add(Tuple.Create(new SearchKey("Play "+game.Name+"   ·   "+game.Platform),(Action)(()=>{ShowGame(game,0);PlayGame(game);})));
        }
        foreach(var game in games.Where(x=>!x.Deferred)){
            if(game.CanSelectExternal||game.External!="")
                items.Add(Tuple.Create(new SearchKey("LSFG   ·   Lossless Scaling   ·   "+game.Name),(Action)(()=>{
                    ShowGame(game,SetupTab);
                    if(game==Selected&&page==0&&lsfg.Enabled&&!game.ReviewLaunch&&!game.HasEncore)OpenLossless(null,null);
                })));
            items.Add(Tuple.Create(new SearchKey("Benchmark   ·   "+game.Name),(Action)(()=>MeasureGame(game))));
            items.Add(Tuple.Create(new SearchKey("Analyze CSV   ·   "+game.Name),(Action)(()=>{ShowGame(game,SetupTab);AnalyzeFrames(game);})));
        }
        foreach(var game in games.Where(x=>x!=current))items.Add(Tuple.Create(new SearchKey("Game setup   ·   "+game.Name),(Action)(()=>ShowGame(game,SetupTab))));
        foreach(var g in games.Where(x=>x!=current&&UsableEncore(x))){
            items.Add(Tuple.Create(new SearchKey("Performance   ·   "+g.Name),(Action)(()=>ShowGame(g,1))));
            items.Add(Tuple.Create(new SearchKey("Session report   ·   "+g.Name),(Action)(()=>ShowGame(g,3))));
            if(g.Info.Eligible)items.Add(Tuple.Create(new SearchKey("Auto tune   ·   "+g.Name),(Action)(()=>ShowGame(g,2))));
        }
        Action refresh=delegate{
            string query=input.Text;
            ShowPart(placeholder,query.Length==0);choices.Items.Clear();
            var terms=new Terms(query);
            var pool=Regex.IsMatch(query,@"^\s*play(?:\s|$)",RegexOptions.IgnoreCase)?playItems.Concat(shortcuts).Concat(items):items.Concat(shortcuts);
            var results=String.IsNullOrWhiteSpace(query)?items.Take(initial):
                pool.Where(t=>t.Item1.Matches(terms)).OrderByDescending(t=>t.Item1.Text.StartsWith(query,StringComparison.OrdinalIgnoreCase));
            foreach(var entry in results.Take(45)){
                var item=new ListBoxItem{Content=FinderRow(entry.Item1.Text),Tag=entry.Item2,Height=35};
                AutomationProperties.SetName(item,entry.Item1.Text);
                item.PreviewMouseLeftButtonUp+=delegate{choices.SelectedItem=item;select();};
                choices.Items.Add(item);
            }
            if(choices.Items.Count==0)choices.Items.Add(new ListBoxItem{Content=Txt(readingApps?"Checking launcher shortcuts…":"No results. Try another name.",14,Muted),IsEnabled=false});
            else{choices.SelectedIndex=0;choices.ScrollIntoView(choices.SelectedItem);}
        };
        input.TextChanged+=delegate{refresh();};
        finder.PreviewKeyDown+=delegate(object o,KeyEventArgs e){
            if(e.Key==Key.Escape)CloseFind();
            else if(e.Key==Key.Enter&&close.IsKeyboardFocused)CloseFind();
            else if(e.Key==Key.Enter){if(!e.IsRepeat)select();}
            else if(e.Key==Key.Up||e.Key==Key.Down){
                choices.SelectedIndex=Math.Max(0,Math.Min(choices.Items.Count-1,choices.SelectedIndex+(e.Key==Key.Down?1:-1)));
                choices.ScrollIntoView(choices.SelectedItem);
            }else return;
            e.Handled=true;
        };
        Action<Game,KeyValuePair<string,string>> addShortcut=delegate(Game game,KeyValuePair<string,string> app){
            var identity=Tuple.Create(game,app.Key,app.Value);
            Action action;
            if(!bindings.TryGetValue(identity,out action)){
                action=delegate{if(game!=null)ShowGame(game,0);OpenApp(app,game);};
                bindings.Add(identity,action);
            }
            string label=game==null?"Open "+app.Key:LaunchPadApps.ChoiceLabel(game,app.Key);
            shortcuts.Add(Tuple.Create(new SearchKey(label),action));
        };
        updateFinder=delegate{
            var previous=choices.SelectedItem as ListBoxItem;
            var saved=previous==null?null:previous.Tag;
            bool focus=choices.IsKeyboardFocusWithin;
            shortcuts.Clear();
            if(!diskStopped){
                foreach(var app in launcherApps)addShortcut(null,app);
                foreach(var game in games){
                    string picker=LaunchPadApps.Picker(game),file;
                    if(picker==null||!launcherApps.TryGetValue(picker,out file))continue;
                    addShortcut(game,new KeyValuePair<string,string>(picker,file));
                }
            }
            refresh();
            if(saved!=null){
                var match=choices.Items.Cast<ListBoxItem>().FirstOrDefault(x=>x.Tag==saved);
                choices.SelectedItem=match;
                if(match!=null)choices.ScrollIntoView(match);
            }
            if(focus)input.Focus();
        };
        ReadApps(false);updateFinder();input.Focus();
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
        var recent=games.Where(x=>Latest(x)!=null&&DateTime.UtcNow-Latest(x).Seen<TimeSpan.FromSeconds(12)).OrderByDescending(x=>Latest(x).Seen).FirstOrDefault();
        if(recent!=null)return recent;
        foreach(var g in games.Where(x=>x.HasEncore&&!x.Deferred&&!x.Incomplete&&!x.Blocked)){
            try{var s=Live.Read(g);if(s!=null&&s.Running(g))return g;}catch(Exception e){if(Game.DiskFault(e)){HaltMonitoring();break;}}
        }
        return null;
    }
    void FollowGame(){
        if(finder!=null||page!=0||busy||filter!=0||search.Text!="")return;
        var current=RunningGame();
        if(current!=null&&current!=Selected)ShowGame(current,0);else UpdateDashboard();
    }
    const int ReviewFilter=13,WaitingFilter=14,MatchedFilter=15,VerifiedFilter=16,StoreFilter=17;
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
    readonly string[] filterNames={"All games","Mod installed","Ready to install","DLSS detected","Blocked","Cached only","LSFG profiles","Encore installed","Configured","Encore ready","Non-Steam games","Check LSFG","RecompLauncher","Needs review","Waiting for gameplay","Matched LSFG profiles","Verified Encore"};
    internal static bool HealthMatch(Game g,int which){
        bool review=g.ReviewScaling||g.RecompCrash||g.RecompListing||g.ReviewLaunch;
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
    static bool SameGame(Game candidate,Game previous){
        return previous!=null&&candidate.AppId==previous.AppId&&candidate.Name==previous.Name&&
            String.Equals(candidate.Library,previous.Library,StringComparison.OrdinalIgnoreCase)&&
            String.Equals(candidate.Root,previous.Root,StringComparison.OrdinalIgnoreCase);
    }
    internal static Game Replacement(IEnumerable<Game> games,Game previous){
        if(previous==null||previous.Install==null)return null;
        var matches=games.Where(x=>x.Install!=null&&x.AppId==previous.AppId&&
            x.Install.Key==previous.Install.Key).Take(2).ToArray();
        return matches.Length==1?matches[0]:null;
    }
    Game preferred;
    void Filter(bool preserveProfile=false){
        if(filling||busy||list==null)return;
        typing.Stop();filling=true;
        Game prev=Selected;
        bool rebuilt=indexed!=games;
        bool changeFilter=filter!=shownFilter;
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
                if(f==1&&!installed||f==2&&(!g.Ready&&!g.EncoreReady&&g.Upgrade==null||g.External!="")||f==3&&!g.FoundSR&&!g.FoundFG||f==4&&(!g.FoundFG||g.Ready||g.EncoreReady||g.Upgrade!=null||installed)||f==5&&!g.Deferred||f==6&&g.External==""||f==7&&!g.HasEncore||f==8&&!installed&&g.External==""&&!(g.Recomp&&g.RecompMode=="native")||f==9&&!g.EncoreReady&&g.Upgrade==null||f==10&&g.Launcher==null&&!g.RecompListing||f==11&&!g.ReviewScaling||f==12&&!g.Recomp&&!g.RecompListing)continue;
                if(item.Library.Matches(terms))results.Add(g);
            }
            var match=results.FirstOrDefault(x=>x==prev||SameGame(x,preferred));
            var replacement=match==null&&preserveProfile?Replacement(results,prev):null;
            if(replacement!=null)match=replacement;
            preferred=null;
            if(match==null&&rebuilt&&prev==null&&search.Text==""&&filter==0)match=RunningGame();
            if(rebuilt||!results.SequenceEqual(list.Items.Cast<Game>())){
                list.ItemsSource=results;
                if(results.Count>0){
                    list.SelectedItem=match??results[0];
                    list.ScrollIntoView(list.SelectedItem);
                }
            }
            if(prev!=Selected&&(replacement==null||replacement!=Selected||section!=SetupTab&&!(section==3&&UsableEncore(replacement))))section=0;
            count.Text=results.Count==games.Count?games.Count.ToString():results.Count+" / "+games.Count;
            count.ToolTip=FilterLabel()+" · "+String.Join("  ",drives);
        }finally{filling=false;}
        if(changeFilter)FilterBar();
        if(rebuilt&&!preserveProfile||prev!=Selected||Selected==null||profile!=Selected)RefreshDetails();
    }
    void RetireLibrary(){
        playWindow=null;
        appGeneration++;appsLoaded=false;updatePicker=null;launcherApps.Clear();
        if(typing!=null)typing.Stop();
        lastGame=null;profile=null;updatePage=null;section=0;
        games=new List<Game>();indexed=null;listings=null;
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
