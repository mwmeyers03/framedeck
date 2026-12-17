using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Management;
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
    readonly int original,hz;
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

class Benchmark : Form {
    static readonly Color Ink=Color.FromArgb(16,21,29),PanelTint=Color.FromArgb(28,36,48),
        Mint=Color.FromArgb(140,246,192),Dim=Color.FromArgb(187,200,218),Gold=Color.FromArgb(255,201,120);
    [DllImport("user32.dll")]static extern bool RegisterHotKey(IntPtr h,int id,uint mods,uint key);
    [DllImport("user32.dll")]static extern bool UnregisterHotKey(IntPtr h,int id);
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
    const int Hotkey=312;
    readonly Game game;
    readonly string home;
    readonly Timer timer=new Timer{Interval=400};
    readonly Label[,] cells=new Label[5,7];
    Label state,hint,summary,device;
    Button start,stop,skip,play,delayed,fallback;
    NumericUpDown target;
    TuneRun run;
    bool registered,paused;
    DateTime countdown=DateTime.MaxValue;
    string label;
    int hz;
    public static int Rate(){ string name;int rate;Display(out name,out rate);return rate; }
    static void Display(out string label,out int hz){
        label="Check your display target";hz=240;
        try{
            using(var search=new ManagementObjectSearcher("SELECT Name,CurrentRefreshRate,CurrentHorizontalResolution,CurrentVerticalResolution FROM Win32_VideoController"))
            using(var cards=search.Get()){
                foreach(ManagementObject card in cards){
                    string name=Convert.ToString(card["Name"]);
                    int rate=Convert.ToInt32(card["CurrentRefreshRate"]);
                    if(name.IndexOf("NVIDIA",StringComparison.OrdinalIgnoreCase)<0||rate<30||rate>600)continue;
                    hz=Lossless.Nominal(rate);
                    label=name+"    /    "+card["CurrentHorizontalResolution"]+" × "+card["CurrentVerticalResolution"]+"    /    "+rate+" Hz";
                    if(name.Contains("3080"))return;
                }
            }
        }catch{}
    }
    Label TextLine(string s,int x,int y,int w,int h,Color color,float size=10,bool bold=false){
        var c=new Label{Text=s,ForeColor=color,Font=new Font("Segoe UI",size,bold?FontStyle.Bold:FontStyle.Regular),
            UseMnemonic=false,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft};
        c.SetBounds(x,y,w,h);Controls.Add(c);return c;
    }
    Button Action(string s,int x,int w,EventHandler handler,bool main=false){
        var b=new Button{Text=s,BackColor=main?Mint:PanelTint,ForeColor=main?Ink:Color.White,
            FlatStyle=FlatStyle.Flat,Cursor=Cursors.Hand,Font=new Font("Segoe UI",10,FontStyle.Bold)};
        b.SetBounds(x,565,w,42);b.FlatAppearance.BorderSize=0;b.Click+=handler;Controls.Add(b);return b;
    }
    public Benchmark(Game g,string folder){
        game=g;home=folder;Display(out label,out hz);
        Text="FrameDeck   /   Benchmark";BackColor=Ink;ForeColor=Color.White;Font=new Font("Segoe UI",10);
        FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;AutoScroll=true;
        StartPosition=FormStartPosition.CenterParent;ClientSize=new Size(924,636);
        TextLine("AUTO TUNE     /     FRAME GENERATION",25,14,580,23,Mint,10,true);
        TextLine(g.Name,23,39,517,47,Color.White,20,true);
        device=TextLine(label,25,86,688,29,Dim);
        TextLine("Target Hz",736,34,150,24,Dim,10,true);
        target=new NumericUpDown{Minimum=30,Maximum=600,Value=hz,Font=new Font("Segoe UI",13),AccessibleName="Target refresh rate"};
        target.SetBounds(737,63,155,36);Controls.Add(target);
        state=TextLine("",25,130,875,39,Mint,14,true);
        hint=TextLine("",25,170,874,62,Color.White,10.5f);
        int[] cols={26,115,234,339,451,571,684,899};
        var headers=new[]{"MODE","REAL FPS","1% LOW","P99 MS","EST. FPS","FG MS","ASSESSMENT"};
        for(int i=0;i<7;i++){
            TextLine(headers[i],cols[i],244,cols[i+1]-cols[i],26,Dim,9,true);
            for(int j=0;j<5;j++){
                var c=TextLine("",cols[i],275+32*j,cols[i+1]-cols[i],30,Color.White,10,i==0);
                c.BackColor=PanelTint;c.Padding=new Padding(5,0,0,0);cells[j,i]=c;
            }
        }
        TextLine("Est. FPS includes generated frames. Displayed FPS and input latency are unmeasured. FG ms is GPU time.",25,436,874,33,Dim,9.5f);
        summary=TextLine("",25,473,874,76,Gold,10.5f);
        start=Action("Start auto tune",25,174,Begin,true);
        play=Action("Play via Steam",210,164,Launch);
        delayed=Action("Capture in 8 s",385,165,Delay);
        skip=Action("Skip pass",561,137,Skip);
        stop=Action("Stop + restore",709,187,Stop);
        fallback=Action("LSFG fallback",0,158,delegate{
            if(run!=null){
                if(MessageBox.Show(this,"Cancel this benchmark and restore the original configuration first?","Switch to LSFG",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
                Stop(null,EventArgs.Empty);if(run!=null)return;
            }
            game.Inspect();using(var f=new Fallback(game))f.ShowDialog(this);
            Close();
        });
        fallback.SetBounds(548,42,159,36);
        timer.Tick+=Tick;
        FormClosing+=ClosingTrial;
        FormClosed+=delegate{Release();timer.Dispose();};
        Idle();
        try{ShowRows(BenchHistory.Load(home,g),true);}
        catch{summary.Text="Previous results unavailable. Start a fresh test.";}
        if(g.Current<0){
            run=new TuneRun(g,hz);
            Pause("A previous test was interrupted. Close the game and choose Stop + restore.");
        }
    }
    void Idle(){
        start.Enabled=target.Enabled=true;
        stop.Enabled=play.Enabled=delayed.Enabled=skip.Enabled=false;
        state.Text=(Package.CanFollow(game)?"Five passes   /   Includes a test of game-controlled FG":"Four passes")+"   /   30 seconds each";
        hint.Text="Close the game first. Compare Off, 2x, 3x, 4x and Game where available. The best result is applied automatically. Replay the same offline scene each time in DX12 with DLSS Super Resolution on. Keep graphics settings and resolution fixed.";
        summary.Text="Start with DLSS Quality. Only the managed mod setting changes. You control game launches, in-game options and exits. Use Undo in your library to revert a change.";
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
                c.ForeColor=r!=null&&r==best?Mint:Color.White;
                c.BackColor=run!=null&&i+1==run.Mode?Color.FromArgb(32,78,74):PanelTint;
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
        countdown=DateTime.MaxValue;play.Enabled=true;delayed.Enabled=false;skip.Enabled=run.Mode>1;
        state.Text="Pass "+run.Mode+" / "+run.Passes+"    ·    "+TrialResult.Name(run.Mode)+"    ·    Ready to launch";
        hint.Text="Launch the game in DX12. Turn DLSS Super Resolution on and Frame Generation "+(run.Mode==1?"off":"on at "+run.Mode+"x if offered")+". Load the same save. "+Prompt();
        if(run.Mode==5)hint.Text="Choose Dynamic FG in game and set "+run.Reader.Target+" FPS if available. Otherwise close the game and skip. "+Prompt();
        ShowRows(run.Rows,false);timer.Start();
    }
    string Prompt(){return registered?"Press Ctrl + Alt + B in gameplay. Wait for the chime, then exit normally.":"Alt+Tab to FrameDeck, choose Capture in 8 s and return to gameplay.";}
    void Launch(object sender,EventArgs e){
        try{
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
                bool capturing=r.Recording;
                r.Poll();
                if(r.Result!=null){
                    run.Record();ShowRows(run.Rows,false);delayed.Enabled=skip.Enabled=play.Enabled=false;
                    state.Text=TrialResult.Name(run.Mode)+" recorded    /    Close the game normally";
                    hint.Text=run.Mode<run.Passes?"The next mode will be prepared automatically after exit.":"After exit, FrameDeck will apply the best valid result.";
                    System.Media.SystemSounds.Asterisk.Play();
                }else if(r.Recording){
                    state.Text=TrialResult.Name(run.Mode)+"   /   Recording   ·   "+r.Seconds.ToString("F1")+" of 30 s";
                    hint.Text="Stay in gameplay until the chime. The first two seconds are discarded.";
                }else if(countdown!=DateTime.MaxValue){
                    if(DateTime.UtcNow>=countdown)StartSample();
                    else state.Text="Return to gameplay   /   "+Math.Ceiling((countdown-DateTime.UtcNow).TotalSeconds)+" s";
                }else if(r.Ready||r.Problem!=""){
                    if(capturing)System.Media.SystemSounds.Hand.Play();
                    bool live=Running();
                    play.Enabled=!live;delayed.Enabled=live&&r.Ready;
                    state.Text=TrialResult.Name(run.Mode)+"   /   "+(!live?"Relaunch to retry":r.Problem==""?"Ready to capture":"Sample discarded");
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
        state.Text=best==null?"No valid comparison   /   Original restored":"Applied "+TrialResult.Name(best.Mode)+"   /   "+rows.Count+" measured passes";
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
        state.Text="Test stopped   /   Restore original settings";hint.Text=why;
        if(run!=null&&run.Mode==0){End();state.Text="Original restored   /   No new setting applied";hint.Text=why;}
    }
    void Release(){if(registered){UnregisterHotKey(Handle,Hotkey);registered=false;}}
    void End(){
        timer.Stop();Release();run=null;paused=false;Idle();
    }
    void Stop(object sender,EventArgs e){
        if(run==null)return;
        try{run.Restore();End();state.Text="Original restored   /   Test cancelled";ShowRows(BenchHistory.Load(home,game),true);}
        catch(Exception ex){if(run!=null)Pause(ex.Message);else hint.Text="History unavailable.";}
    }
    void ClosingTrial(object sender,FormClosingEventArgs e){
        if(run!=null&&e.CloseReason==CloseReason.UserClosing){
            Stop(sender,e);
            if(run!=null)e.Cancel=MessageBox.Show(this,"Could not restore. Close the game first. Exit anyway and leave the temporary trial active until you use Restore trial?","Benchmark",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes;
        }
    }
}
