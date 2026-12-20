using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Diagnostics;
using C=System.Windows.Controls;
using W=System.Windows;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Xml;
using System.Xml.Serialization;

static class BenchHistory {
    static string PathFor(string home,Game game){
        uint id;
        if(!uint.TryParse(game.AppId,out id))throw new IOException("No Steam ID.");
        return Path.Combine(home,"Benchmarks",id+".xml");
    }
    public static List<TrialResult> Load(string home,Game game){
        string file=PathFor(home,game);
        if(!File.Exists(file))return new List<TrialResult>();
        using(var xml=XmlReader.Create(file,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=32768})){
            var rows=(List<TrialResult>)new XmlSerializer(typeof(List<TrialResult>)).Deserialize(xml);
            if(rows.Count>5||rows.Any(r=>r==null||r.Mode<1||r.Mode>5)||rows.Select(r=>r.Mode).Distinct().Count()!=rows.Count)
                throw new InvalidDataException("Invalid benchmark history.");
            return rows;
        }
    }
    public static void Save(string home,Game game,List<TrialResult> rows){
        string file=PathFor(home,game);
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        Game.CheckPath(Path.GetDirectoryName(file));
        string temp=file+"."+Guid.NewGuid().ToString("N");
        try{
            using(var stream=new FileStream(temp,FileMode.CreateNew))new XmlSerializer(typeof(List<TrialResult>)).Serialize(stream,rows);
            if(File.Exists(file))File.Replace(temp,file,null);else File.Move(temp,file);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
}

// Each pass starts at the end of the previous log. Only samples from this run may drive a settings change.
class TuneRun {
    readonly Game game;
    readonly int original;
    int hz;
    internal DisplayTarget Output {get;private set;}
    internal bool SelectOutput(DisplayTarget output,bool manual){
        if(output.Device=="")return false;
        if(Rows.Count>0)return output.SameMode(Output);
        int next=output.CaptureTarget(hz,manual);
        Reader.Retarget(next);
        hz=next;Output=output;
        return true;
    }
    public readonly List<TrialResult> Rows=new List<TrialResult>();
    public int Passes{get{return Package.CanFollow(game)?5:4;}}
    public int Mode{get;private set;}
    public FrameReader Reader{get;private set;}
    public bool Recorded {get{return Rows.Any(x=>x.Mode==Mode);}}
    public TuneRun(Game g,int refresh){
        game=g;hz=refresh;
        original=g.Current<0?Package.Original(g):g.Current;
        Mode=Math.Max(0,-g.Current);
    }
    public void Next(){
        int next=Mode+1;
        if(next>Passes||Mode==1&&!Recorded)throw new IOException("Record the Off pass first.");
        var reader=new FrameReader(game.At(@"dlssg_sm86\logs\frame_timing.txt"),Path.GetFileName(game.Exe),next,hz);
        Package.Stage(game,Mode==0?original:-Mode,original,next);
        Mode=next;Reader=reader;
    }
    public void Record(){
        var row=Reader.Result;
        if(row==null||row.Mode!=Mode||Recorded)throw new IOException("Missing or duplicate benchmark.");
        if(Rows.Count>0&&!TrialResult.Comparable(Rows[0],row))throw new IOException("GPU, resolution or target changed. Restore and repeat with the same settings.");
        Rows.Add(row);
    }
    public void Restore(){
        if(Mode>0)Package.Stage(game,-Mode,original,0);
        Mode=0;Reader=null;
    }
    public TrialResult Finish(){
        var best=TrialResult.Pick(Rows);
        Restore();
        if(best!=null&&best.Mode!=original)Package.Change(game,original,best.Mode,false);
        return best;
    }
}

// Read a single named Windows output. The desktop adapter may be different
// from the game's rendering GPU on a hybrid laptop or a multi-GPU desktop.
sealed class DisplayTarget {
    internal readonly string Device,Adapter,Monitor;
    internal readonly int Width,Height,Hz;
    internal bool Known {get{return Device!=""&&Width>0&&Height>0&&Hz>=30&&Hz<=2000;}}
    internal int Target {get{return Known?Math.Min(600,Lossless.Nominal(Hz)):60;}}
    internal string Label {get{
        if(!Known)return "Refresh unavailable   ·   Check your target before testing.";
        return (Adapter==""?"Display":"Output via "+Adapter)+"   ·   "+Width+" × "+Height+"   ·   "+Hz+" Hz"+
            (Hz>600?"   ·   600 FPS limit":"");
    }}
    internal DisplayTarget(string device,string adapter,int width,int height,int hz,string monitor=null){
        Device=device??"";Adapter=adapter??"";Width=width;Height=height;Hz=hz;Monitor=monitor??"";
    }
    internal int CaptureTarget(int requested,bool manual){return manual?requested:Target;}
    static readonly DisplayTarget Unknown=new DisplayTarget(null,null,0,0,0);
    internal bool SameMode(DisplayTarget other){
        return other!=null&&Device!=""&&String.Equals(Device,other.Device,StringComparison.OrdinalIgnoreCase)&&
            Width==other.Width&&Height==other.Height&&Hz==other.Hz;
    }
    [StructLayout(LayoutKind.Explicit,Size=220)]
    struct Mode {
        [FieldOffset(68)]internal ushort size;
        [FieldOffset(172)]internal int width;
        [FieldOffset(176)]internal int height;
        [FieldOffset(184)]internal int frequency;
    }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Output {
        internal int size;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)]internal string device;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)]internal string adapter;
        internal uint flags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)]internal string id;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)]internal string key;
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern bool EnumDisplaySettings(string device,int index,ref Mode mode);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern bool EnumDisplayDevices(string device,uint index,ref Output output,uint flags);
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    [DllImport("user32.dll")]static extern IntPtr MonitorFromWindow(IntPtr hwnd,uint flags);
    [DllImport("user32.dll")]static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr hwnd);
    internal static string MatchAdapter(string device,IEnumerable<KeyValuePair<string,string>> outputs){
        if(String.IsNullOrEmpty(device))return "";
        var matches=outputs.Where(x=>String.Equals(x.Key,device,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        return matches.Length==1?matches[0].Value??"":"";
    }
    static IEnumerable<KeyValuePair<string,string>> Outputs(){
        for(uint i=0;i<128;i++){
            var d=new Output{size=Marshal.SizeOf(typeof(Output))};
            if(!EnumDisplayDevices(null,i,ref d,0))yield break;
            if((d.flags&1)!=0&&(d.flags&8)==0)yield return new KeyValuePair<string,string>(d.device,d.adapter);
        }
    }
    // A display number can be reassigned following a dock or monitor change.
    // A cloned output with more than one active monitor is ambiguous.
    static string MonitorPath(string device){
        string result="";
        for(uint i=0;i<128;i++){
            var d=new Output{size=Marshal.SizeOf(typeof(Output))};
            if(!EnumDisplayDevices(device,i,ref d,1))return result;
            if((d.flags&1)==0)continue;
            if(result!=""||String.IsNullOrWhiteSpace(d.id))return "";
            result=d.id;
        }
        return "";
    }
    static DisplayTarget Read(Screen screen,bool identify){
        if(screen==null||String.IsNullOrEmpty(screen.DeviceName))return Unknown;
        var mode=new Mode{size=220};
        string device=screen.DeviceName;
        if(!EnumDisplaySettings(device,-1,ref mode))return new DisplayTarget(device,null,0,0,0);
        string adapter=identify?MatchAdapter(device,Outputs()):"";
        return new DisplayTarget(device,adapter,mode.width,mode.height,mode.frequency,identify?MonitorPath(device):null);
    }
    internal static DisplayTarget Attached(string device){
        try{return Read(Screen.AllScreens.SingleOrDefault(s=>String.Equals(s.DeviceName,device,StringComparison.OrdinalIgnoreCase)),true);}
        catch{return Unknown;}
    }
    internal static DisplayTarget GameWindow(int processId){
        try{
            using(var p=Process.GetProcessById(processId)){
                IntPtr window=p.MainWindowHandle;uint pid;
                if(window==IntPtr.Zero||GetWindowThreadProcessId(window,out pid)==0||pid!=processId||
                   MonitorFromWindow(window,0)==IntPtr.Zero)return Unknown;
                return Read(Screen.FromHandle(window),true);
            }
        }catch{return Unknown;}
    }
    // This is only a hint for a live report. Use the same process handle
    // as the renderer check, even when FrameDeck itself has the focus.
    internal static DisplayTarget ReportWindow(Process process){
        try{
            IntPtr window=process.MainWindowHandle;uint pid;
            if(window==IntPtr.Zero||!IsWindowVisible(window)||IsIconic(window)||
                GetWindowThreadProcessId(window,out pid)==0||pid!=process.Id)return Unknown;
            IntPtr monitor=MonitorFromWindow(window,0);
            if(monitor==IntPtr.Zero)return Unknown;
            var mode=Read(Screen.FromHandle(window),false);
            return IsWindowVisible(window)&&!IsIconic(window)&&MonitorFromWindow(window,0)==monitor&&
                GetWindowThreadProcessId(window,out pid)!=0&&pid==process.Id&&!process.HasExited?mode:Unknown;
        }catch{return Unknown;}
    }
    internal static DisplayTarget Primary(bool identify=true){
        try{return Read(Screen.PrimaryScreen,identify);}catch{return Unknown;}
    }
    // Only consulted for a matched renderer on a slower display. Do not
    // resolve adapters or monitor identifiers for this suggestion.
    internal static DisplayTarget Other240(DisplayTarget current){
        try{
            foreach(var screen in Screen.AllScreens.OrderByDescending(s=>s.Primary)){
                if(String.Equals(current.Device,screen.DeviceName,StringComparison.OrdinalIgnoreCase))continue;
                var mode=Read(screen,false);
                if(mode.Known&&mode.Target>=240)return mode;
            }
        }catch{}
        return Unknown;
    }
    internal static DisplayTarget Foreground(int processId,bool identify=true){
        if(processId<=0)return Unknown;
        try{
            IntPtr window=GetForegroundWindow();uint pid;
            if(window==IntPtr.Zero||GetWindowThreadProcessId(window,out pid)==0||pid!=processId||
               MonitorFromWindow(window,0)==IntPtr.Zero)return Unknown;
            var mode=Read(Screen.FromHandle(window),identify);
            return window==GetForegroundWindow()&&GetWindowThreadProcessId(window,out pid)!=0&&pid==processId?mode:Unknown;
        }catch{return Unknown;}
    }
}


// A timing header can remain visible after the game stops sending frames.
// Require continuous foreground identity and fresh updates before each capture.
sealed class CaptureGate {
    int pid;
    long frames;
    DateTime started,lastPoll,lastData;
    internal int Remaining {get;private set;}
    internal bool Active {get;private set;}
    internal void Reset(){pid=0;Remaining=12;Active=false;}
    internal bool Ready(DateTime now,int process,long signals){
        if(process<=0||signals<0){Reset();return false;}
        if(pid!=process||now<lastPoll||(now-lastPoll).TotalSeconds>2||signals<frames||
           (now-lastData).TotalSeconds>3){
            pid=process;frames=signals;started=lastData=lastPoll=now;Remaining=12;Active=false;return false;
        }
        lastPoll=now;
        bool fresh=signals>frames;
        if(fresh){frames=signals;lastData=now;Active=true;}
        Remaining=Math.Max(0,(int)Math.Ceiling(12-(now-started).TotalSeconds));
        if(!fresh||Remaining>0)return false;
        Reset();return true;
    }
}

class Benchmark : FlowDialog {
    [DllImport("user32.dll")]static extern bool RegisterHotKey(IntPtr h,int id,uint mods,uint key);
    [DllImport("user32.dll")]static extern bool UnregisterHotKey(IntPtr h,int id);
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
    const int Hotkey=312;
    readonly Game game;
    readonly string home;
    readonly Timer timer=new Timer{Interval=400};
    readonly CaptureGate gate=new CaptureGate();
    readonly C.TextBlock[,] cells=new C.TextBlock[5,8];
    C.TextBlock state,hint,summary,outputLabel,step;
    readonly C.StackPanel guide,results;
    C.Button start,stop,skip,play,delayed,external;
    C.TextBox target;
    C.CheckBox follow,automatic;
    C.ProgressBar meter;
    TuneRun run;
    bool registered,paused;
    DateTime countdown=DateTime.MaxValue,progressAt,launchUntil;
    int displayPasses;
    double lastSeconds;
    protected override bool CanDismiss {get{return run==null;}}
    public static int Rate(){return DisplayTarget.Primary(false).Target;}
    static void ShowPart(W.UIElement item,bool visible){item.Visibility=visible?W.Visibility.Visible:W.Visibility.Collapsed;}
    void Progress(double fraction){meter.Value=Math.Max(0,Math.Min(1,fraction));}
    void Actions(bool launch=false,bool capture=false,bool canSkip=false){
        bool idle=run==null;
        ShowPart(start,idle);ShowPart(external,idle);ShowPart(stop,!idle);
        ShowPart(play,!idle&&launch);ShowPart(delayed,!idle&&capture);
        ShowPart(skip,!idle&&canSkip&&run.Mode>1);
        follow.IsEnabled=idle&&Hardware.Current.Legacy;
        target.IsEnabled=follow.IsEnabled&&follow.IsChecked!=true;
        automatic.IsEnabled=idle?Hardware.Current.Legacy:!paused&&!run.Recorded&&!run.Reader.Recording;
    }
    public Benchmark(Game g,string folder):base("Frame generation benchmark",g.Name,980,800){
        game=g;home=folder;
        var display=DisplayTarget.Primary();
        var top=Card();
        step=Add(top,TextLine("",12,Violet,true));Space(top,4);
        state=Add(top,TextLine("",20,Bright,true));Space(top,7);
        hint=Add(top,TextLine("",14,Muted));Space(top,12);
        meter=Add(top,new C.ProgressBar{Minimum=0,Maximum=1,Height=5,Background=Line,Foreground=Violet,BorderThickness=new W.Thickness(0)});
        System.Windows.Automation.AutomationProperties.SetName(meter,"Overall benchmark progress");
        var options=Card();
        var left=new C.StackPanel();var number=new C.StackPanel();
        Add(options,Pair(left,number));
        follow=Choice(left,"Match the game display on first capture",true);
        outputLabel=Add(left,TextLine(display.Label,12,Muted));
        Add(number,TextLine("Target FPS",12,Muted,true));
        target=Number(number,display.Target,"Benchmark target FPS");
        target.ToolTip="30 to 600 FPS. The score caps output credit at this target.";
        Space(options,12);
        automatic=Choice(options,"Capture automatically after 12 seconds of active timing",false);
        Add(options,TextLine("Menus can trigger capture too. For a precise start, leave this off and use Ctrl + Alt + B in gameplay.",12,Muted));
        follow.Checked+=delegate{target.Text=DisplayTarget.Primary(false).Target.ToString();target.IsEnabled=false;};
        follow.Unchecked+=delegate{target.IsEnabled=run==null&&Hardware.Current.Legacy;};
        automatic.Unchecked+=delegate{gate.Reset();};
        guide=Card("How the comparison works");
        GuideStep("01","Record a baseline","Turn frame generation off for the first pass. Keep DLSS Super Resolution on.");
        GuideStep("02","Compare multipliers","After the chime, exit the game. FrameDeck prepares the next pass. You can skip unsupported modes.");
        GuideStep("03","Keep the smoothest result","FrameDeck checks rendered FPS, frame pacing and estimated output. If no mode qualifies, it restores your settings.");
        results=Card("Pass results");
        Table(results);
        Space(results,9);
        Add(results,TextLine("Est. FPS includes generated frames. On target shows the share of one-second intervals meeting output and base FPS goals. Displayed FPS and latency are unmeasured.",12,Muted));
        Space(results,9);summary=Add(results,TextLine("",13,Bright));
        external=ActionButton(Secondary,"Lossless Scaling",delegate{
            if(run!=null)return;
            game.Inspect();using(var f=new Fallback(game))f.ShowDialog(this);
            Close();
        });
        stop=ActionButton(Secondary,"Stop and restore",Stop);stop.Foreground=Rose;
        skip=ActionButton(Footer,"Skip pass",Skip);
        start=ActionButton(Footer,"Start benchmark",Begin,true);
        play=ActionButton(Footer,"Launch via Steam",Launch,true);
        delayed=ActionButton(Footer,"Capture in 8 s",Delay,true);
        timer.Tick+=Tick;
        FormClosing+=ClosingTrial;
        FormClosed+=delegate{Release();timer.Dispose();};
        Idle();
        History();
        if(g.Current<0){
            run=new TuneRun(g,display.Target);
            Pause("A previous test was interrupted. Close the game normally, then restore your original settings.");
        }
    }
    void GuideStep(string number,string title,string note){
        var grid=Add(guide,new C.Grid{Margin=new W.Thickness(0,6,0,6)});
        grid.ColumnDefinitions.Add(new C.ColumnDefinition{Width=new W.GridLength(40)});
        grid.ColumnDefinitions.Add(new C.ColumnDefinition());
        Add(grid,TextLine(number,15,Violet,true)).VerticalAlignment=W.VerticalAlignment.Top;
        var info=Add(grid,new C.StackPanel());C.Grid.SetColumn(info,1);
        Add(info,TextLine(title,14,Bright,true));Space(info,3);
        Add(info,TextLine(note,13,Muted));
    }
    void Table(C.Panel panel){
        var table=Add(panel,new C.Grid());
        string[] headers={"Mode","Real FPS","1% low","P99 ms","Est. FPS","FG ms","On target","Decision"};
        string[] tips={"Off is the baseline.","Rendered frames per second.","Average rate of the slowest 1% of frames.",
            "99% of frame times were at or below this value. Lower is better.","Estimated FPS including generated frames.",
            "GPU time spent on frame generation.","Time at the target with enough rendered frames.",
            "The best stable result is applied after the final pass."};
        foreach(int weight in new[]{10,11,10,10,11,9,12,27})table.ColumnDefinitions.Add(new C.ColumnDefinition{Width=new W.GridLength(weight,W.GridUnitType.Star)});
        for(int j=0;j<6;j++){
            table.RowDefinitions.Add(new C.RowDefinition{Height=W.GridLength.Auto});
            for(int i=0;i<8;i++){
                var c=TextLine(j==0?headers[i]:"—",j==0?12:13,Muted,j==0||i==0);
                c.Padding=new W.Thickness(5,7,4,7);c.VerticalAlignment=W.VerticalAlignment.Stretch;
                if(j==0){c.ToolTip=tips[i];c.Background=Line;}else cells[j-1,i]=c;
                C.Grid.SetRow(c,j);C.Grid.SetColumn(c,i);Add(table,c);
            }
        }
    }
    void History(){
        try{ShowRows(BenchHistory.Load(home,game),true);}
        catch{ShowRows(new List<TrialResult>(),false);summary.Text="Previous results unavailable. Start a fresh test.";}
    }
    void Idle(){
        bool supported=Hardware.Current.Legacy;
        start.IsEnabled=supported;
        Actions();Progress(0);
        step.Text="SETUP    /    "+(Package.CanFollow(game)?"5":"4")+" PASSES    ·    30 SEC EACH";
        state.Foreground=supported?Bright:Gold;
        state.Text=supported?"Find the smoothest multiplier":"This test requires a compatible RTX 30 series GPU";
        hint.Text=supported?"Start with the game closed. Replay the same offline DX12 scene each time. Keep the resolution and graphics settings fixed.":Hardware.Current.Guide(game);
        summary.Text="Exit normally after each capture. Stop and restore returns the original settings.";
    }
    void ShowRows(List<TrialResult> rows,bool history){
        bool empty=run==null&&rows.Count==0;
        ShowPart(guide.Parent as W.UIElement,empty);ShowPart(results.Parent as W.UIElement,!empty);
        var best=TrialResult.Pick(rows);
        var baseline=rows.FirstOrDefault(x=>x.Mode==1);
        bool dynamicMode=Package.CanFollow(game);
        for(int i=0;i<5;i++){
            var r=rows.FirstOrDefault(x=>x.Mode==i+1);
            bool active=run!=null&&i+1==run.Mode&&r==null;
            string why="";
            string[] values={TrialResult.Name(i+1),"—","—","—","—","—","—",active?"Current pass":
                i==4&&!dynamicMode?"Needs SL 2.11+":run!=null&&run.Mode>i+1?"Skipped":"—"};
            if(r!=null){
                why=baseline==null?"Missing baseline":TrialResult.Reject(baseline,r);
                values=new[]{TrialResult.Name(i+1),r.Render.ToString("F1"),r.Low.ToString("F1"),r.Tail.ToString("F1"),
                    r.Output.ToString("F1"),r.Cost<0?"—":r.Cost.ToString("F2"),r.HasCoverage?r.Coverage.ToString("F0")+"%":"—",
                    why!=""?"Rejected · "+why:r==best?(history?"Previous pick":run==null?"Selected":"Best so far"):i==0?"Baseline":"Accepted"};
                if(i==4&&r.MaxFactor>r.MinFactor)values[0]=r.MinFactor+"–"+r.MaxFactor+"×";
            }
            for(int k=0;k<8;k++){
                var c=cells[i,k];c.Text=values[k];
                c.Foreground=why!=""&&k==7?Gold:r!=null&&r==best?Mint:active?Violet:r==null&&k>0?Muted:Bright;
                c.Background=active?Line:null;
            }
        }
        if(baseline==null)return;
        string note=baseline.Render<60?(baseline.Util>=90?"GPU load was high. Try DLSS Balanced or lower ray tracing, then retest.":baseline.Util<0?"Try DLSS Balanced and retest before increasing generation.":"Check frame caps or CPU load before reducing detail."):"Keep graphics settings fixed for comparable results.";
        summary.Text=(history?"Last test  ·  "+baseline.Date+"  ·  ":"")+baseline.GPU+"  /  "+baseline.Size+"  /  "+baseline.Hz+" Hz"+
            (baseline.Util>=0?"  /  "+baseline.Util.ToString("F0")+"% GPU at baseline":"")+"\n"+note;
    }
    void Begin(){
        if(run!=null)return;
        try{
            Hardware.RequireLegacy();
            int hz=follow.IsChecked==true?Rate():ReadTarget(target);
            game.Inspect();
            if(!game.CanChange)throw new IOException(game.Reason);
            var candidate=new TuneRun(game,hz);
            candidate.Next();run=candidate;
            registered=RegisterHotKey(Handle,Hotkey,0x4003,(uint)Keys.B);
            summary.Text="Captures are saved locally. Switching away from the game discards the active sample.";
            Prepared();
        }catch(Exception ex){if(run!=null)Pause(ex.Message);else hint.Text=ex.Message;}
    }
    string Instructions(){
        return run.Mode==5?"Select Dynamic in game and set "+run.Reader.Target+" FPS if available. Otherwise close the game and skip. ":
            "Use DX12 and DLSS Super Resolution. Set frame generation "+(run.Mode==1?"off":"to "+run.Mode+"× if offered")+". ";
    }
    void Prepared(){
        paused=false;gate.Reset();
        state.Foreground=Bright;
        displayPasses=run.Passes;
        Progress((run.Mode-1.0)/displayPasses);
        countdown=DateTime.MaxValue;launchUntil=DateTime.MinValue;
        step.Text="PASS "+run.Mode+" OF "+displayPasses+"    /    "+TrialResult.Name(run.Mode);
        state.Text="Launch the game and load the same save";
        hint.Text=Instructions()+Prompt();
        Actions(true,false,true);ShowRows(run.Rows,false);timer.Start();
    }
    string Prompt(){
        return automatic.IsChecked==true?"Stay in the game for 12 seconds of active timing. Wait for the chime before exiting.":
            registered?"Press Ctrl + Alt + B in gameplay. Wait for the chime before exiting.":
            "Return to FrameDeck, choose Capture in 8 s and switch back to the game.";
    }
    void Launch(){
        if(run==null||paused||run.Recorded||run.Reader.Recording||DateTime.UtcNow<launchUntil)return;
        try{
            Hardware.RequireLegacy();
            uint id;if(!uint.TryParse(game.AppId,out id)||Package.Verify(game)!=-run.Mode)throw new IOException("Settings changed. Restore the trial first.");
            game.Guard(false,true);
            Process.Start("steam://rungameid/"+id);
            launchUntil=DateTime.UtcNow.AddSeconds(20);Actions();
            state.Text="Waiting for Steam";hint.Text=Instructions()+Prompt();
        }catch(Exception ex){hint.Text=ex.Message;}
    }
    bool Running(){
        var processes=Process.GetProcessesByName(Path.GetFileNameWithoutExtension(game.Exe));
        foreach(var p in processes)p.Dispose();
        return processes.Length>0;
    }
    bool GameFocused(){
        uint pid;GetWindowThreadProcessId(GetForegroundWindow(),out pid);
        if(pid!=run.Reader.Pid||pid==0)return false;
        try{using(var p=Process.GetProcessById((int)pid))return string.Equals(p.MainModule.FileName,game.Exe,StringComparison.OrdinalIgnoreCase);}
        catch{return false;}
    }
    void Delay(){gate.Reset();countdown=DateTime.UtcNow.AddSeconds(8);Actions();}
    protected override void WndProc(ref Message m){
        if(m.Msg==0x312&&m.WParam.ToInt32()==Hotkey&&registered){StartSample();return;}
        base.WndProc(ref m);
    }
    void Discard(string reason){
        automatic.IsChecked=false;gate.Reset();countdown=DateTime.MaxValue;
        run.Reader.Fail(reason);
        state.Text="Capture paused";state.Foreground=Gold;
        hint.Text=reason+" "+Prompt();
        System.Media.SystemSounds.Hand.Play();
    }
    void StartSample(){
        countdown=DateTime.MaxValue;gate.Reset();
        if(paused||run==null||run.Recorded||run.Reader.Recording)return;
        try{
            var r=run.Reader;r.Poll();
            if(!r.Ready||!GameFocused()){Discard("Wait for DLSS timing and bring the game to the foreground.");return;}
            var output=DisplayTarget.Foreground(r.Pid);
            if(!run.SelectOutput(output,follow.IsChecked!=true)){
                Discard(output.Device==""?"Game display unavailable. Return to gameplay and retry.":"Return to the first display and refresh rate, then retry.");return;
            }
            outputLabel.Text=output.Label;target.Text=r.Target.ToString();
            r.Arm();Actions();progressAt=DateTime.UtcNow;lastSeconds=0;
            System.Media.SystemSounds.Beep.Play();
        }catch(Exception ex){Pause(ex.Message);}
    }
    bool restorePending;
    void Tick(object sender,EventArgs e){
        if(run==null)return;
        try{
            if(restorePending){if(!Running())Stop();return;}
            if(paused)return;
            var r=run.Reader;
            if(run.Recorded){if(!Running())Advance();return;}
            DateTime now=DateTime.UtcNow;
            bool capturing=r.Recording;
            if(capturing&&!GameFocused())r.Fail("Game left the foreground. Retry this pass.");
            if(r.Recording&&!run.Output.SameMode(DisplayTarget.Foreground(r.Pid,false)))
                r.Fail("Display changed. Retry on the same screen.");
            r.Poll();
            if(r.Result!=null){
                run.Record();ShowRows(run.Rows,false);Actions();
                Progress((double)run.Mode/displayPasses);state.Foreground=Mint;
                state.Text=TrialResult.Name(run.Mode)+" recorded    ·    Close the game normally";
                hint.Text=run.Mode<run.Passes?"FrameDeck will prepare the next mode after exit.":"FrameDeck will apply the best valid result after exit.";
                System.Media.SystemSounds.Asterisk.Play();return;
            }
            if(r.Recording&&r.Seconds>lastSeconds){lastSeconds=r.Seconds;progressAt=now;}
            if(r.Recording&&(now-progressAt).TotalSeconds>10)r.Fail("Timing stopped. Check DX12 and the in-game overlay.");
            if(r.Recording){
                Progress((run.Mode-1+r.Seconds/30.0)/displayPasses);
                state.Foreground=Bright;
                state.Text=r.Seconds==0?"Warming up":TrialResult.Name(run.Mode)+"   ·   Recording   ·   "+r.Seconds.ToString("F1")+" of 30 s";
                hint.Text="Play the same scene until the chime. The first two seconds are discarded.";
                return;
            }
            if(capturing)Discard(r.Problem);
            if(countdown!=DateTime.MaxValue){
                if(now>=countdown)StartSample();
                else state.Text="Return to gameplay   ·   "+Math.Ceiling((countdown-now).TotalSeconds)+" s";
                return;
            }
            Progress((run.Mode-1.0)/displayPasses);
            bool live=Running();
            if(live)launchUntil=DateTime.MinValue;
            bool waiting=!live&&now<launchUntil;
            Actions(!live&&!waiting,live&&r.Ready,!live&&!waiting);
            bool observe=live&&r.Ready&&automatic.IsChecked==true&&GameFocused();
            if(gate.Ready(now,observe?r.Pid:0,r.Signals)){StartSample();return;}
            if(observe&&!gate.Active){
                state.Text="Waiting for matching frame timing";
                hint.Text=Instructions()+"Check the in-game multiplier if timing does not start.";return;
            }
            if(observe){
                state.Text=gate.Remaining==0?"Waiting for fresh frames":"Auto capture in "+gate.Remaining+" s";
                state.Foreground=Violet;hint.Text="Stay in the same scene. If the menu is still open, turn off auto capture.";return;
            }
            state.Foreground=r.Problem!=""?Gold:Bright;
            state.Text=waiting?"Waiting for Steam":!live?(r.Problem!=""||r.Ready?"Relaunch to retry":"Launch the game and load the same save"):
                !r.Ready?"Waiting for DLSS timing":r.Problem==""?"Ready to capture":"Retry this pass";
            hint.Text=(r.Problem!=""?r.Problem+" ":Instructions())+Prompt();
        }catch(Exception ex){Pause(ex.Message);}
    }
    void Advance(){
        if(run.Mode<run.Passes){run.Next();Prepared();return;}
        var rows=run.Rows;
        var best=run.Finish();
        End();Progress(1);
        ShowRows(rows,false);
        step.Text="FINISHED    /    "+rows.Count+" RECORDED";
        state.Foreground=best==null?Gold:Mint;
        state.Text=best==null?"Original restored":"Selected "+TrialResult.Name(best.Mode);
        hint.Text=best==null?"At least one matching generation pass is required. Try another run.":
            (best.Mode==1?"Generation added too little benefit or missed the stability limits. Leave frame generation off.":
             best.Mode==5?"Use the same Dynamic setting in game. The changing multiplier alone cannot prove display target tracking.":
             "Set frame generation to "+TrialResult.Name(best.Mode)+" in game if offered. The score favors real frames and smoothness.")+
             " Launch again to play with this setting.";
        try{BenchHistory.Save(home,game,rows);}catch{summary.Text+=" Results could not be saved.";}
    }
    void Skip(){
        if(paused||run==null||run.Mode<=1||run.Recorded||run.Reader.Recording)return;
        try{if(Running()){hint.Text="Close the game before skipping.";return;}Advance();}
        catch(Exception ex){Pause(ex.Message);}
    }
    void Pause(string why){
        paused=true;restorePending=false;timer.Stop();Release();gate.Reset();
        automatic.IsChecked=false;Actions();Progress(0);state.Foreground=Gold;
        step.Text="RECOVERY";state.Text="Restore original settings";hint.Text=why;
        if(run!=null&&run.Mode==0){End();state.Text="Original restored   ·   No new setting applied";hint.Text=why;}
    }
    void Release(){if(registered){UnregisterHotKey(Handle,Hotkey);registered=false;}}
    void End(){
        timer.Stop();Release();run=null;paused=restorePending=false;gate.Reset();Idle();
    }
    void Stop(){
        if(run==null)return;
        try{
            if(Running()){
                Pause("Exit the game normally. FrameDeck will restore the original settings after it closes.");
                state.Text="Waiting to restore";restorePending=true;timer.Start();return;
            }
            run.Restore();End();state.Text="Original restored   ·   Test cancelled";History();
        }catch(Exception ex){if(run!=null)Pause(ex.Message);else hint.Text="History unavailable.";}
    }
    void ClosingTrial(object sender,FormClosingEventArgs e){
        if(run!=null&&e.CloseReason==CloseReason.UserClosing){
            Stop();
            if(run!=null){
                timer.Stop();
                e.Cancel=!FlowDialog.Confirm(this,"Leave temporary settings active?",
                    "FrameDeck could not restore yet. Stay here and close the game normally to restore your original settings. If you leave, use Restore trial in the library later.","Leave trial active");
                if(e.Cancel&&restorePending)timer.Start();
            }
        }
    }
}
