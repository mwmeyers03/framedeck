using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Diagnostics;
using System.Drawing;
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

// Shared, DPI-scaled surfaces for the two native setup dialogs.
// Keep the action bar reachable even when the content needs to scroll.
abstract class FrameDialog : Form {
    protected static readonly Color Ink=Color.FromArgb(15,17,23),PanelTint=Color.FromArgb(25,28,37),
        Raised=Color.FromArgb(39,43,56),Accent=Color.FromArgb(178,161,255),Mint=Color.FromArgb(99,230,187),
        Dim=Color.FromArgb(168,175,191),Gold=Color.FromArgb(255,206,130),Rose=Color.FromArgb(255,163,174);
    protected const AnchorStyles Wide=AnchorStyles.Left|AnchorStyles.Top|AnchorStyles.Right;
    protected const AnchorStyles Edge=AnchorStyles.Top|AnchorStyles.Right;
    protected readonly Panel Body=new Panel(),Bar=new Panel();
    protected readonly ToolTip Tips=new ToolTip{AutoPopDelay=12000,InitialDelay=400,ReshowDelay=100};
    protected FrameDialog(string title,int width,int height,int minWidth){
        SuspendLayout();
        AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
        Text=title+"  ·  FrameDeck";StartPosition=FormStartPosition.CenterParent;
        BackColor=Ink;ForeColor=Color.White;Font=new Font("Segoe UI",10);
        ClientSize=new Size(width,height);MinimumSize=SizeFromClientSize(new Size(minWidth,410));
        var viewport=new Panel{AutoScroll=true,Dock=DockStyle.Fill,Size=new Size(width,height-76)};
        Bar.Dock=DockStyle.Bottom;Bar.Size=new Size(width,76);Bar.BackColor=PanelTint;
        Controls.Add(viewport);Controls.Add(Bar);
        Body.Size=new Size(width,height-Bar.Height);Body.MinimumSize=new Size(minWidth-20,height-Bar.Height);
        viewport.Controls.Add(Body);
        viewport.Resize+=delegate{Body.Width=Math.Max(viewport.ClientSize.Width,Body.MinimumSize.Width);};
        FormClosed+=delegate{Tips.Dispose();};
    }
    protected void FinishLayout(){
        ResumeLayout(true);
        var work=Screen.FromControl(this).WorkingArea;
        if(Height>work.Height)Height=work.Height;
        if(Width>work.Width)Width=work.Width;
    }
    protected override bool ProcessCmdKey(ref Message msg,Keys keyData){
        if(keyData!=Keys.Escape)return base.ProcessCmdKey(ref msg,keyData);
        if(CanDismiss)Close();return true;
    }
    protected virtual bool CanDismiss {get{return true;}}
    static System.Drawing.Drawing2D.GraphicsPath Shape(Rectangle r,int diameter){
        var p=new System.Drawing.Drawing2D.GraphicsPath();
        p.AddArc(r.Left,r.Top,diameter,diameter,180,90);
        p.AddArc(r.Right-diameter,r.Top,diameter,diameter,270,90);
        p.AddArc(r.Right-diameter,r.Bottom-diameter,diameter,diameter,0,90);
        p.AddArc(r.Left,r.Bottom-diameter,diameter,diameter,90,90);
        p.CloseFigure();return p;
    }
    sealed class KeyButton:Button {
        bool hover,down;
        protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hover=true;Invalidate();}
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=down=false;Invalidate();}
        protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);down=true;Invalidate();}
        protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);down=false;Invalidate();}
        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics;
            g.Clear(Parent.BackColor);g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            Color fill=!Enabled?Raised:down?ControlPaint.Dark(BackColor,.06f):hover?ControlPaint.Light(BackColor,.15f):BackColor;
            using(var path=Shape(new Rectangle(1,1,Width-3,Height-3),Math.Max(4,Height/2-3)))
            using(var brush=new SolidBrush(fill)){
                g.FillPath(brush,path);
                if(Focused&&ShowFocusCues)using(var p=new Pen(Color.White,2))g.DrawPath(p,path);
            }
            TextRenderer.DrawText(g,Text,Font,ClientRectangle,Enabled?ForeColor:Dim,TextFormatFlags.HorizontalCenter|
                TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
        }
    }
    protected static T Place<T>(Control host,T child,int x,int y,int w,int h,AnchorStyles anchor) where T:Control{
        child.SetBounds(x,y,w,h);host.Controls.Add(child);child.Anchor=anchor;return child;
    }
    protected static Label Caption(Control host,string text,int x,int y,int w,int h,Color color,float size=10,
                                    bool bold=false,AnchorStyles anchor=Wide){
        return Place(host,new Label{Text=text,ForeColor=color,Font=new Font(bold?"Segoe UI Semibold":"Segoe UI",size),
            TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false,AutoEllipsis=true},x,y,w,h,anchor);
    }
    protected static Button Command(Control host,string text,int x,int width,EventHandler click,bool primary=false,bool right=false){
        var b=new KeyButton{Text=text,Font=new Font("Segoe UI Semibold",10),FlatStyle=FlatStyle.Flat,
            Cursor=Cursors.Hand,BackColor=primary?Accent:Raised,ForeColor=primary?Ink:Color.White};
        b.Click+=click;
        return Place(host,b,x,17,width,42,right?Edge:AnchorStyles.Top|AnchorStyles.Left);
    }
    protected static NumericUpDown Target(Control host,int x,int y,int value,string name){
        var n=new NumericUpDown{Minimum=30,Maximum=600,Value=value,BackColor=Raised,ForeColor=Color.White,
            Font=new Font("Segoe UI Semibold",13),TextAlign=HorizontalAlignment.Center,AccessibleName=name,BorderStyle=BorderStyle.None};
        return Place(host,n,x,y,98,34,Edge);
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
    internal static DisplayTarget Primary(bool identify=true){
        try{return Read(Screen.PrimaryScreen,identify);}catch{return Unknown;}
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

class Benchmark : FrameDialog {
    [DllImport("user32.dll")]static extern bool RegisterHotKey(IntPtr h,int id,uint mods,uint key);
    [DllImport("user32.dll")]static extern bool UnregisterHotKey(IntPtr h,int id);
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
    const int Hotkey=312;
    readonly Game game;
    readonly string home;
    readonly Timer timer=new Timer{Interval=400};
    readonly Label[,] cells=new Label[5,7];
    Label state,hint,summary;
    Button start,stop,skip,play,delayed;
    NumericUpDown target;
    TuneRun run;
    bool registered,paused,manualTarget;
    DateTime countdown=DateTime.MaxValue;
    Label outputLabel;
    int hz,displayPasses;
    double shownProgress;
    protected override bool CanDismiss {get{return run==null;}}
    public static int Rate(){return DisplayTarget.Primary(false).Target;}
    readonly Panel stage=new Panel{BackColor=Raised},meter=new Panel{BackColor=Accent};
    void Progress(double fraction){
        shownProgress=Math.Max(0,Math.Min(1,fraction));
        meter.Width=(int)Math.Round(stage.ClientSize.Width*shownProgress);
        stage.Visible=run!=null;
    }
    void Actions(){
        start.Visible=run==null;
        play.Visible=run!=null&&play.Enabled;
        delayed.Visible=run!=null&&delayed.Enabled;
        stop.Visible=run!=null;
        skip.Visible=run!=null&&skip.Enabled;
    }
    public Benchmark(Game g,string folder):base("Benchmark",934,664,820){
        game=g;home=folder;var display=DisplayTarget.Primary();hz=display.Target;
        Caption(Body,"FRAME GENERATION    /    BENCHMARK",26,16,590,23,Accent,9,true);
        Caption(Body,g.Name,24,40,714,44,Color.White,20,true);
        outputLabel=Caption(Body,display.Label,26,84,712,25,Dim);
        Caption(Body,"Target Hz",798,26,108,26,Dim,10,true,Edge);
        target=Target(Body,798,58,hz,"Target refresh rate");
        target.ValueChanged+=delegate{if(run==null)manualTarget=true;};
        Tips.SetToolTip(target,"The first capture uses the game's display. Edit this field to lock a custom target.");
        var card=Place(Body,new Panel{BackColor=PanelTint},26,124,882,112,Wide);
        state=Caption(card,"",18,9,846,32,Accent,13,true);
        hint=Caption(card,"",18,42,846,60,Color.White);
        Place(card,stage,0,108,882,4,Wide);
        meter.Dock=DockStyle.Left;stage.Controls.Add(meter);
        stage.SizeChanged+=delegate{Progress(shownProgress);};
        var table=Place(Body,new TableLayoutPanel{ColumnCount=7,RowCount=6,BackColor=PanelTint,Margin=Padding.Empty},
            26,252,882,204,Wide);
        table.SuspendLayout();
        for(int j=0;j<6;j++)table.RowStyles.Add(new RowStyle(SizeType.Percent,100f/6));
        string[] headers={"Mode","Real FPS","1% low","P99 ms","Est. FPS","FG ms","Result"};
        string[] help={"Off is the baseline.","Rendered frames per second.","Average rate of the slowest 1% of frames.",
            "99% of frame times were at or below this value. Lower is better.","Estimated FPS including generated frames.",
            "GPU time spent on frame generation.","The best valid result is applied after the final pass."};
        int[] widths={10,14,12,12,13,11,28};
        for(int i=0;i<7;i++){
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,widths[i]));
            for(int j=0;j<6;j++){
                var c=new Label{Text=j==0?headers[i]:"",Font=new Font(j==0||i==0?"Segoe UI Semibold":"Segoe UI",j==0?9:10),
                    TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false,AutoEllipsis=true,Padding=new Padding(12,0,0,0),
                    BackColor=j==0?Raised:PanelTint,ForeColor=Dim,Margin=Padding.Empty,Dock=DockStyle.Fill};
                table.Controls.Add(c,i,j);
                if(j>0)cells[j-1,i]=c;
                else Tips.SetToolTip(c,help[i]);
            }
        }
        table.ResumeLayout();
        Caption(Body,"Est. FPS includes generated frames. Displayed FPS and input latency are unmeasured. FG ms is GPU time.",
            26,460,882,42,Dim,9.5f);
        summary=Caption(Body,"",26,506,882,70,Color.White);
        Command(Bar,"LSFG fallback",24,155,delegate{
            if(run!=null){
                if(MessageBox.Show(this,"Cancel this benchmark and restore the original configuration first?","Switch to LSFG",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
                Stop(null,EventArgs.Empty);if(run!=null)return;
            }
            game.Inspect();using(var f=new Fallback(game))f.ShowDialog(this);
            Close();
        });
        stop=Command(Bar,"Stop + restore",199,155,Stop);stop.ForeColor=Rose;
        skip=Command(Bar,"Skip pass",590,126,Skip,false,true);
        start=Command(Bar,"Start auto tune",728,182,Begin,true,true);
        play=Command(Bar,"Play via Steam",728,182,Launch,true,true);
        delayed=Command(Bar,"Capture in 8 s",728,182,Delay,true,true);
        foreach(var button in new[]{play,delayed,skip})button.EnabledChanged+=delegate{Actions();};
        timer.Tick+=Tick;
        FormClosing+=ClosingTrial;
        FormClosed+=delegate{Release();timer.Dispose();};
        Idle();
        try{ShowRows(BenchHistory.Load(home,g),true);}
        catch{ShowRows(new List<TrialResult>(),false);summary.Text="Previous results unavailable. Start a fresh test.";}
        if(g.Current<0){
            run=new TuneRun(g,hz);
            Pause("A previous test was interrupted. Close the game and choose Stop + restore.");
        }
        FinishLayout();
    }
    void Idle(){
        start.Enabled=target.Enabled=Hardware.Current.Legacy;
        stop.Enabled=play.Enabled=delayed.Enabled=skip.Enabled=false;
        Actions();Progress(0);
        state.ForeColor=Accent;
        state.Text=Package.CanFollow(game)?"Five 30-second passes, including game-controlled FG":"Four 30-second passes";
        hint.Text="Close the game before starting. Replay the same offline DX12 scene with DLSS Super Resolution on. Keep resolution and graphics fixed. FrameDeck applies the best valid result automatically.";
        summary.Text="Start with DLSS Quality. You handle each launch, exit and in-game change. FrameDeck changes the mod’s multiplier. To revert, choose Undo in the library.";
    }
    void ShowRows(List<TrialResult> rows,bool history){
        var best=TrialResult.Pick(rows);
        var baseline=rows.FirstOrDefault(x=>x.Mode==1);
        for(int i=0;i<5;i++){
            var r=rows.FirstOrDefault(x=>x.Mode==i+1);
            string[] values={TrialResult.Name(i+1),"—","—","—","—","—",run!=null&&run.Mode==i+1?"Testing":"—"};
            if(i==4&&!Package.CanFollow(game))values[6]="Needs SL 2.11+";
            if(r!=null){
                string why=baseline==null?"":TrialResult.Reject(baseline,r);
                values=new[]{TrialResult.Name(i+1),r.Render.ToString("F1"),r.Low.ToString("F1"),r.Tail.ToString("F1"),
                    r.Output.ToString("F1"),r.Cost<0?"—":r.Cost.ToString("F2"),why!=""?why:r==best?"Best so far":i==0?"Baseline":"Valid"};
                if(i==4&&r.MaxFactor>r.MinFactor){
                    values[0]=r.MinFactor+"–"+r.MaxFactor+"x";
                    if(why==""&&r!=best)values[6]="Variable count";
                }
                if(r==best&&run==null)values[6]=history?"Previous pick":"Selected";
            }
            for(int k=0;k<7;k++){
                var c=cells[i,k];c.Text=values[k];
                bool active=run!=null&&i+1==run.Mode;
                c.ForeColor=r!=null&&r==best?Mint:active?Accent:r==null&&k>0?Dim:Color.White;
                c.BackColor=active?Color.FromArgb(40,35,59):i%2==0?PanelTint:Color.FromArgb(29,32,42);
            }
        }
        if(baseline==null)return;
        string note=baseline.Render<60?(baseline.Util>=90?"GPU load was high. Try DLSS Balanced or lower ray tracing, then retest.":baseline.Util<0?"Try DLSS Balanced and retest before increasing generation.":"Check frame caps or CPU load before reducing detail."):"Keep the same graphics settings for comparable results.";
        summary.Text=(history?"Last test  ·  "+baseline.Date+"  ·  ":"")+baseline.GPU+"  /  "+baseline.Size+"  /  "+baseline.Hz+" Hz"+
            (baseline.Util>=0?"  /  "+baseline.Util.ToString("F0")+"% GPU at baseline":"")+"\n"+note;
    }
    void Begin(object sender,EventArgs e){
        if(run!=null)return;
        try{
            Hardware.RequireLegacy();
            game.Inspect();
            if(!game.CanChange)throw new IOException(game.Reason);
            var candidate=new TuneRun(game,(int)target.Value);
            candidate.Next();
            run=candidate;
            registered=RegisterHotKey(Handle,Hotkey,0x4003,(uint)Keys.B);
            summary.Text="This test saves the latest comparison locally. Wait for the completion sound, then exit the game normally to advance. Alt+Tab during capture discards that sample.";
            Prepared();
        }catch(Exception ex){if(run!=null)Pause(ex.Message);else hint.Text=ex.Message;}
    }
    void Prepared(){
        paused=false;stop.Enabled=true;target.Enabled=start.Enabled=false;
        state.ForeColor=Accent;
        displayPasses=run.Passes;
        Progress((run.Mode-1.0)/displayPasses);
        countdown=DateTime.MaxValue;play.Enabled=true;delayed.Enabled=false;skip.Enabled=run.Mode>1;
        state.Text="Pass "+run.Mode+" / "+displayPasses+"    ·    "+TrialResult.Name(run.Mode)+"    ·    Ready to launch";
        hint.Text="Launch the game in DX12. Turn DLSS Super Resolution on and Frame Generation "+(run.Mode==1?"off":"on at "+run.Mode+"x if offered")+". Load the same save. "+Prompt();
        if(run.Mode==5)hint.Text="Choose Dynamic FG in game and set "+run.Reader.Target+" FPS if available. Otherwise close the game and skip. "+Prompt();
        Actions();ShowRows(run.Rows,false);timer.Start();
    }
    string Prompt(){return registered?"Press Ctrl + Alt + B in gameplay. Wait for the chime, then exit normally.":"Alt+Tab to FrameDeck, choose Capture in 8 s and return to gameplay.";}
    void Launch(object sender,EventArgs e){
        try{
            Hardware.RequireLegacy();
            uint id;if(!uint.TryParse(game.AppId,out id)||Package.Verify(game)!=-run.Mode)throw new IOException("Settings changed. Restore the trial first.");
            game.Guard(false,true);
            Process.Start("steam://rungameid/"+id);play.Enabled=false;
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
    void Delay(object sender,EventArgs e){countdown=DateTime.UtcNow.AddSeconds(8);delayed.Enabled=false;}
    protected override void WndProc(ref Message m){
        if(m.Msg==0x312&&m.WParam.ToInt32()==Hotkey&&registered){StartSample();return;}
        base.WndProc(ref m);
    }
    void StartSample(){
        countdown=DateTime.MaxValue;
        if(paused||run==null||run.Recorded||run.Reader.Recording)return;
        try{
            var r=run.Reader;r.Poll();
            if(!r.Ready||!GameFocused()){hint.Text="Wait for DLSS timing and bring the game to the foreground. "+Prompt();System.Media.SystemSounds.Hand.Play();return;}
            var output=DisplayTarget.Foreground(r.Pid);
            if(!run.SelectOutput(output,manualTarget)){
                hint.Text=output.Device==""?"Game display unavailable. Return to gameplay and retry.":"Return to the first display and refresh rate, then retry.";
                System.Media.SystemSounds.Hand.Play();return;
            }
            outputLabel.Text=output.Label;target.Value=r.Target;
            r.Arm();delayed.Enabled=false;System.Media.SystemSounds.Beep.Play();
        }catch(Exception ex){Pause(ex.Message);}
    }
    void Tick(object sender,EventArgs e){
        if(run==null||paused)return;
        try{
            var r=run.Reader;
            if(!run.Recorded){
                if(!r.Ready&&!r.Recording&&!play.Enabled&&!Running())play.Enabled=true;
                if(r.Recording&&!GameFocused())r.Fail("Game left the foreground. Retry this pass.");
                if(r.Recording&&!run.Output.SameMode(DisplayTarget.Foreground(r.Pid,false)))
                    r.Fail("Game display or refresh rate changed. Retry on the same screen.");
                bool capturing=r.Recording;
                r.Poll();
                if(r.Result!=null){
                    run.Record();ShowRows(run.Rows,false);delayed.Enabled=skip.Enabled=play.Enabled=false;
                    Progress((double)run.Mode/displayPasses);state.ForeColor=Mint;
                    state.Text=TrialResult.Name(run.Mode)+" recorded    ·    Close the game normally";
                    hint.Text=run.Mode<run.Passes?"The next mode will be prepared automatically after exit.":"After exit, FrameDeck will apply the best valid result.";
                    System.Media.SystemSounds.Asterisk.Play();
                }else if(r.Recording){
                    Progress((run.Mode-1+r.Seconds/30.0)/displayPasses);
                    state.Text=TrialResult.Name(run.Mode)+"   ·   Recording   ·   "+r.Seconds.ToString("F1")+" of 30 s";
                    hint.Text="Stay in gameplay until the chime. The first two seconds are discarded.";
                }else if(countdown!=DateTime.MaxValue){
                    if(DateTime.UtcNow>=countdown)StartSample();
                    else state.Text="Return to gameplay   ·   "+Math.Ceiling((countdown-DateTime.UtcNow).TotalSeconds)+" s";
                }else if(r.Ready||r.Problem!=""){
                    if(capturing)System.Media.SystemSounds.Hand.Play();
                    Progress((run.Mode-1.0)/displayPasses);
                    bool live=Running();
                    play.Enabled=!live;delayed.Enabled=live&&r.Ready;
                    state.Text=TrialResult.Name(run.Mode)+"   ·   "+(!live?"Relaunch to retry":r.Problem==""?"Ready to capture":"Sample discarded");
                    hint.Text=r.Problem+" "+Prompt();
                }
                return;
            }
            if(!Running())Advance();
        }catch(Exception ex){Pause(ex.Message);}
    }
    void Advance(){
        if(run.Mode<run.Passes){run.Next();Prepared();return;}
        var rows=run.Rows;
        var best=run.Finish();
        End();
        ShowRows(rows,false);
        state.ForeColor=best==null?Gold:Mint;
        state.Text=best==null?"No valid comparison   ·   Original restored":"Applied "+TrialResult.Name(best.Mode)+"   ·   "+rows.Count+" measured passes";
        hint.Text=best==null?"At least one matching generation pass is required.":(best.Mode==1?"Generation added too little benefit or missed the stability limits. Keep in-game FG off.":best.Mode==5?"The generation count varied. Use the same in-game Dynamic setting. This observation cannot confirm target tracking.":"Set in-game Frame Generation to "+TrialResult.Name(best.Mode)+" if the menu offers it. The score favors real frames and smoothness, with output credit capped at your target.")+" Restart to use this setting.";
        try{BenchHistory.Save(home,game,rows);}catch{summary.Text+=" Results could not be saved.";}
    }
    void Skip(object sender,EventArgs e){
        if(run==null||run.Mode<=1||run.Recorded)return;
        try{if(Running()){hint.Text="Close the game before skipping.";return;}Advance();}
        catch(Exception ex){Pause(ex.Message);}
    }
    void Pause(string why){
        paused=true;timer.Stop();Release();
        start.Enabled=play.Enabled=target.Enabled=delayed.Enabled=skip.Enabled=false;stop.Enabled=true;
        Actions();Progress(0);state.ForeColor=Gold;
        state.Text="Test stopped   ·   Restore original settings";hint.Text=why;
        if(run!=null&&run.Mode==0){End();state.Text="Original restored   ·   No new setting applied";hint.Text=why;}
    }
    void Release(){if(registered){UnregisterHotKey(Handle,Hotkey);registered=false;}}
    void End(){
        timer.Stop();Release();run=null;paused=false;Idle();
    }
    void Stop(object sender,EventArgs e){
        if(run==null)return;
        try{run.Restore();End();state.Text="Original restored   ·   Test cancelled";ShowRows(BenchHistory.Load(home,game),true);}
        catch(Exception ex){if(run!=null)Pause(ex.Message);else hint.Text="History unavailable.";}
    }
    void ClosingTrial(object sender,FormClosingEventArgs e){
        if(run!=null&&e.CloseReason==CloseReason.UserClosing){
            Stop(sender,e);
            if(run!=null)e.Cancel=MessageBox.Show(this,"Could not restore. Close the game first. Exit anyway and leave the temporary trial active until you use Restore trial?","Benchmark",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes;
        }
    }
}
