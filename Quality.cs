using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

// A candidate is always a pair of named Encore settings. Measure the actual
// preset and input dimensions separately, even when the game chose the scale.
[DataContract] sealed class QualityRow {
    [DataMember] public string Actual, Request;
    [DataMember] public double Output, Real, Low, Tail, Stalls;
    public bool Good {get{return Real>=60 && Low>=35 && Tail<=30 && Stalls<=1;}}
    public bool Pass {get{return Good && Output>=240;}}
    public static QualityRow From(string actual,string request,IList<TrialResult> samples){
        if(samples.Count!=3||samples.Any(x=>x.Hz!=240||!TrialResult.Comparable(samples[0],x)))throw new IOException("Need three matched samples.");
        // Use the weakest window. A fast menu or a single spike in throughput can't win.
        return new QualityRow{Actual=actual,Request=request,Output=samples.Min(x=>x.Output),
            Real=samples.Min(x=>x.Render),Low=samples.Min(x=>x.Low),Tail=samples.Max(x=>x.Tail),Stalls=samples.Max(x=>x.Stalls)};
    }
}

[DataContract] sealed class QualityPlan {
    [DataMember] public string Original,Current,Queued,Context,Base,Verified;
    [DataMember] public bool Modern,Final,Paused;
    [DataMember] public List<QualityRow> Rows=new List<QualityRow>();
    [DataMember] public List<string> Ignored=new List<string>();
    internal static readonly string[] Modes={"ultra-performance","performance","balanced","quality","ultra","dlaa"};
    static readonly double[] Ratios={1.0/3,.5,.58,2.0/3,.75,1};
    internal static string Name(string pair){
        if(pair==null)return "Waiting";
        var p=pair.Split('/');
        return p[0].ToUpperInvariant()+"  "+(p[1]=="dlaa"?"DLAA":p[1]=="ultra"?"Ultra 75%":p[1]=="game"?"Game scale":Char.ToUpperInvariant(p[1][0])+p[1].Substring(1));
    }
    static int Index(string pair){return Array.IndexOf(Modes,pair.Split('/')[1]);}
    internal static bool Valid(string pair){
        if(String.IsNullOrEmpty(pair))return false;
        var p=pair.Split('/');
        return p.Length==2&&new[]{"j","k","m","l"}.Contains(p[0])&&(p[1]=="game"||Modes.Contains(p[1]));
    }
    internal static string Detect(Live.Feature sr){
        if(sr==null||String.IsNullOrEmpty(sr.preset)||sr.output==null||sr.render==null||
           sr.output.Length!=2||sr.render.Length!=2||sr.output.Any(x=>x<=0))return null;
        for(int i=0;i<Modes.Length;i++){
            if(Enumerable.Range(0,2).All(d=>Math.Abs(sr.render[d]-sr.output[d]*Ratios[i])<=Math.Max(4,sr.output[d]*.008))){
                var value=sr.preset.ToLowerInvariant()+"/"+Modes[i];
                return Valid(value)?value:null;
            }
        }
        return null;
    }
    internal static string Pair(string config){
        string result=Neural.Setting(config,"dlssSrPreset","game")+"/"+Neural.Setting(config,"dlssRenderScale","game");
        if(!Valid(result))throw new IOException("Custom DLSS settings preserved. Start with a named scale and preset K.");
        return result;
    }
    internal static string Edit(string input,string pair){
        if(!Valid(pair))throw new IOException("Unknown DLSS pair.");
        var p=pair.Split('/');
        string result=Neural.Set(input,"dlssSrPreset","\""+p[0]+"\"","dlssPresets");
        result=Neural.Set(result,"dlssRenderScale","\""+p[1]+"\"","dlssSuperResolution");
        if(Pair(result)!=pair)throw new IOException("Could not verify DLSS settings.");
        return result;
    }
    IEnumerable<string> Models(int i){
        if(Modern&&i<=1)yield return i==0?"l":"m";
        yield return "k";
        if(Modern&&i>=2&&i<=3)yield return "m";
        yield return "j";
    }
    int Rank(string pair){
        int i=Index(pair);
        int order=Models(i).ToList().IndexOf(pair.Split('/')[0]);
        return 10*i+(order<0?0:5-order);
    }
    // Prefer input detail, then the mode-specific model. If nothing qualifies,
    // count pacing and real-frame headroom, with a small penalty for reduced detail.
    internal QualityRow Best(){
        return Rows.OrderByDescending(x=>x.Pass)
            .ThenByDescending(x=>x.Pass?Rank(x.Actual):Math.Min(240,x.Output)+Math.Min(60,x.Real)+Math.Min(40,x.Low)
                -Math.Max(0,x.Tail-25)-3*x.Stalls+3*Index(x.Actual)).FirstOrDefault();
    }
    string Untested(int i){
        if(i<0||i>=Modes.Length)return null;
        foreach(var model in Models(i)){
            string a=model+"/"+Modes[i];
            if(!Rows.Any(x=>x.Actual==a)&&!Ignored.Contains(a))return a;
        }
        return null;
    }
    internal string Expected {get{return Current.EndsWith("/game")?Current.Split('/')[0]+"/"+Base:Current;}}
    internal void Choose(){
        var best=Best();
        string next=null;
        if(best!=null){
            int i=Index(best.Actual);
            if(best.Pass){
                // Probe higher detail until a whole tier fails. Also try a
                // preferred model at the winning tier before accepting it.
                next=Untested(i+1);
                if(next==null){
                    var same=Untested(i);
                    if(same!=null&&Rank(same)>Rank(best.Actual))next=same;
                }
            }else{
                // Find a viable floor quickly, then climb back up.
                int floor=Rows.Min(x=>Index(x.Actual));
                for(int j=floor-1;j>=1&&next==null;j--)
                    if(!Rows.Any(x=>Index(x.Actual)==j))next=Untested(j);
                for(int j=Math.Max(floor,1);j<=Rows.Max(x=>Index(x.Actual))&&next==null;j++)next=Untested(j);
                if(next==null)next=Untested(0);
            }
        }
        Final=next==null;
        Queued=next??(best==null?Original:best.Request);
        if(Queued==Current){Queued=null;Verified=best==null?null:best.Actual;}
    }
    internal void Validate(){
        if(!Valid(Current)||!Valid(Original)||Queued!=null&&!Valid(Queued)||!Modes.Contains(Base)||
           Rows==null||Ignored==null||Rows.Count>24||Ignored.Count>24||
           Rows.Any(x=>x==null||!Valid(x.Actual)||Index(x.Actual)<0||!Valid(x.Request))||
           Ignored.Any(x=>!Valid(x)))throw new IOException("Invalid local DLSS history.");
    }
}

sealed class Quality {
    const string Consent="FrameDeck 8 / Auto DLSS 240 / managed offline Encore games";
    static string Pref {get{return Path.Combine(RuntimeSet.Home,"dlss-240.txt");}}
    public static bool Enabled {get;private set;}
    public static void Load(){Enabled=File.Exists(Pref)&&new FileInfo(Pref).Length<256&&File.ReadAllText(Pref)==Consent;}
    public static void Enable(bool yes){
        Load();
        if(yes&&!Enabled){
            Directory.CreateDirectory(RuntimeSet.Home);Game.CheckPath(RuntimeSet.Home);
            using(var f=new FileStream(Pref,FileMode.CreateNew))using(var w=new StreamWriter(f))w.Write(Consent);
        }else if(!yes&&Enabled)File.Delete(Pref);
        Load();
    }
    readonly Game g;
    readonly string file;
    internal QualityPlan plan;
    readonly List<TrialResult> samples=new List<TrialResult>();
    public string Progress="";
    string session,confirmedSession;
    long offset;
    DateTime start,last;
    public Quality(Game game){
        g=game;
        uint id;
        if(!uint.TryParse(g.AppId,out id))throw new IOException("Missing DLSS profile ID.");
        file=Path.Combine(RuntimeSet.Home,"Benchmarks","DLSS240-"+id+".json");
        if(!File.Exists(file))return;
        Game.CheckPath(Path.GetDirectoryName(file));
        if(new FileInfo(file).Length>65536||(File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)throw new IOException("Invalid DLSS history file.");
        using(var f=File.OpenRead(file))plan=(QualityPlan)new DataContractJsonSerializer(typeof(QualityPlan)).ReadObject(f);
        plan.Validate();
    }
    internal void Save(){
        plan.Validate();
        string dir=Path.GetDirectoryName(file);
        Directory.CreateDirectory(dir);Game.CheckPath(dir);
        string part=file+"."+Guid.NewGuid().ToString("N");
        try{
            using(var f=new FileStream(part,FileMode.CreateNew))new DataContractJsonSerializer(typeof(QualityPlan)).WriteObject(f,plan);
            if(File.Exists(file))File.Replace(part,file,null);else File.Move(part,file);
        }finally{if(File.Exists(part))File.Delete(part);}
    }
    internal static string Context(Live s){
        return String.Join("|",s.api,String.Join("x",s.superResolution.output),s.superResolution.dll,
            s.frameGeneration.dll,s.frameGeneration.mode,s.gpu==null?"":s.gpu.architecture+"-"+s.gpu.driver,
            s.neuralRendering.dll,Compare.Mode(s));
    }
    internal static QualityPlan Begin(Live s,string request,string actual){
        Version v;
        if(!Version.TryParse(s.superResolution.dll,out v)||v.Major!=310||v.Minor<2)
            throw new IOException("Unknown SR runtime. Auto DLSS paused.");
        return new QualityPlan{Original=request,Current=request,Context=Context(s),Modern=v.Minor>=5,Base=actual.Split('/')[1]};
    }
    public bool Held {get{return plan!=null&&plan.Paused;}}
    public void Pause(){start=DateTime.MinValue;}
    public void Clear(){Pause();samples.Clear();session=null;}
    void Hold(string why){
        Clear();Progress=why;
        if(plan!=null){plan.Paused=true;Save();}
    }
    public bool OwnsNR(){
        return Enabled&&!Held&&plan!=null&&g.Comparison.Selected.HasValue&&!g.Comparison.InProgress&&AutoNR.Pending(g)==null;
    }
    internal string Record(string actual,IList<TrialResult> rows){
        if(actual!=plan.Expected||plan.Queued!=null||plan.Final||plan.Rows.Any(x=>x.Actual==actual))
            throw new IOException("DLSS trial no longer matches its request.");
        var row=QualityRow.From(actual,plan.Current,rows);
        plan.Rows.Add(row);plan.Choose();Save();Clear();
        Progress=QualityPlan.Name(actual)+"   •   "+row.Output.ToString("F1")+" estimated FPS   •   "+(row.Pass?"meets target":"below target or pacing limit");
        return Progress+(plan.Queued==null?"":". Next launch: "+QualityPlan.Name(plan.Queued));
    }
    public string Tick(){
        if(!Enabled||Held||!Neural.Managed(g)||!Neural.Eligible(g)||AutoNR.Pending(g)!=null)return null;
        if(plan!=null&&plan.Queued!=null)return null;
        var s=Live.Read(g);
        if(s==null||!s.Running(g)||!Compare.Mode(s).HasValue||s.frameGeneration.mode!="dynamic"||
           s.superResolution.output==null||s.superResolution.output.Length!=2||s.superResolution.output[1]<720){
            Pause();Progress="Waiting for active DLSS and Dynamic FG at 720p or higher.";return null;
        }
        var config=Neural.Settings(g);
        if(Compare.Mode(s)!=g.Comparison.Selected||AutoNR.Saved(config)!=Compare.Mode(s)){
            Pause();Progress="Waiting for the saved NR choice. Manual changes take precedence.";return null;
        }
        string request=QualityPlan.Pair(config),actual=QualityPlan.Detect(s.superResolution);
        if(plan==null){
            if(!g.Comparison.Matches(s)||actual==null||!request.StartsWith(actual.Split('/')[0]+"/")||
               !request.EndsWith("/game")&&request!=actual){Pause();Progress="Waiting for a verified starting model and scale.";return null;}
            if(Lossless.Active(g))throw new IOException("LSFG profile conflict.");
            plan=Begin(s,request,actual);Save();
        }
        if(plan.Context==null&&actual!=null&&plan.Current==request){
            string original=plan.Original;
            plan=Begin(s,request,actual);plan.Original=original;Save();
        }
        if(plan.Current!=request){Hold("DLSS override changed. Your settings were preserved.");return null;}
        var now=DateTime.UtcNow;
        string id=s.process.id+"|"+s.process.startedAt+"|"+Compare.Profile(s,240);
        if(plan.Final&&plan.Verified!=null&&confirmedSession==id)return null;
        if(id!=session){Clear();session=id;}
        if(now-last>TimeSpan.FromSeconds(6))Pause();
        last=now;
        if(start==DateTime.MinValue){start=now;offset=Compare.Cursor(g);}
        int elapsed=(int)(now-start).TotalSeconds;
        if(elapsed<38){
            Progress="Checking "+QualityPlan.Name(plan.Expected)+"   /   Sample "+(samples.Count+1)+" of 3   /   "+(38-elapsed)+" s";return null;
        }
        TrialResult r=Compare.Read(g,240,s.Resolution(),offset);
        Pause();
        var check=Live.Read(g);
        if(r==null||check==null||!check.Running(g)||check.process.id!=s.process.id||Compare.Mode(check)!=Compare.Mode(s)||
           Compare.Profile(check,240)!=Compare.Profile(s,240)||Compare.Focus(new[]{g})==null){
            Progress="Waiting for uninterrupted foreground frame timing.";return null;
        }
        if(Context(s)!=plan.Context){
            // Start afresh after a sustained hardware/profile change. Keep the
            // original undo point and let Auto NR check the new profile first.
            string original=plan.Original;
            if(actual!=plan.Expected){Hold("Setup changed. Left your current settings alone.");return null;}
            var next=Begin(s,request,actual);next.Original=original;
            Clear();plan=next;Save();g.Comparison.Reset();
            return Progress="Display, driver or runtime changed. Starting a fresh comparison.";
        }
        if(actual!=plan.Expected){
            if(plan.Final||plan.Current.EndsWith("/game")){Hold("Saved model or render size was not confirmed. Check the game settings.");return null;}
            plan.Ignored.Add(plan.Current);plan.Choose();Save();Clear();
            return Progress="Override not confirmed. Skipped without scoring.";
        }
        if(plan.Final){
            plan.Verified=actual;confirmedSession=id;Save();return Progress="Saved choice verified in game.";
        }
        samples.Add(r);
        return samples.Count==3?Record(actual,samples):null;
    }
    void Safe(){
        g.Guard(true);g.RequireOffline();Encore.Verify(g);
        if(!Neural.Managed(g)||!Neural.Eligible(g)||Lossless.Active(g)||AutoNR.Pending(g)!=null)
            throw new IOException("Check offline eligibility, LSFG and NR status.");
    }
    void Change(string input,string pair){
        AutoNR.Replace(g,input,QualityPlan.Edit(input,pair),g.At("FrameDeck-DLSS-"+Guid.NewGuid().ToString("N")+".bak"));
    }
    internal void Closed(){
        if(!Enabled||Held||plan==null||plan.Queued==null||!g.Comparison.Selected.HasValue||Lossless.Running(Path.GetFileNameWithoutExtension(g.Exe)))return;
        Safe();
        string input=Neural.Settings(g),pair=QualityPlan.Pair(input);
        if(AutoNR.Saved(input)!=g.Comparison.Selected||pair!=plan.Current&&pair!=plan.Queued){
            Hold("Manual change detected. Left your settings alone.");return;
        }
        if(pair!=plan.Queued)Change(input,plan.Queued);
        plan.Current=plan.Queued;plan.Queued=null;plan.Verified=null;Clear();Save();
        Progress="Ready for the next launch.";
    }
    internal void Reset(bool restore){
        Safe();
        if(plan!=null&&!restore&&QualityPlan.Pair(Neural.Settings(g))==plan.Current){
            plan.Rows.Clear();plan.Ignored.Clear();plan.Final=plan.Paused=false;
            plan.Verified=plan.Queued=null;plan.Context=null;Clear();Save();
            Progress="Retest queued. Play normally.";return;
        }
        if(plan!=null&&restore){
            string input=Neural.Settings(g);
            if(QualityPlan.Pair(input)!=plan.Current)throw new IOException("Settings changed outside FrameDeck. Left them alone.");
            Change(input,plan.Original);
        }
        if(File.Exists(file))File.Delete(file);
        Clear();plan=null;Progress="";
        if(restore){
            var pair=QualityPlan.Pair(Neural.Settings(g));
            plan=new QualityPlan{Original=pair,Current=pair,Base="quality",Paused=true};Save();
        }
    }
    public string Summary(){
        if(!Enabled)return "Auto DLSS is off.";
        if(!Neural.Enrolled||!AutoNR.Enabled)return "Enable Auto NR first. DLSS trials hold its choice steady.";
        if(Held)return "Paused for this game. Retest starts from your current settings.";
        if(plan==null)return "Play normally. Auto DLSS starts once Auto NR has saved its choice.";
        var b=plan.Best();
        if(plan.Final&&b!=null)return (b.Pass?"Meets 240":"Closest tested fit · 240 missed")+"   /   "+QualityPlan.Name(b.Actual)+
            (plan.Queued!=null?"   /   Applies on exit":plan.Verified==null?"   /   Awaiting verification":"   /   Verified");
        return plan.Queued!=null?"On exit, prepare "+QualityPlan.Name(plan.Queued):"Testing "+QualityPlan.Name(plan.Expected)+" on this launch";
    }
}

sealed class QualityView : Form {
    readonly Quality q;
    readonly Label status,detail;
    readonly Button toggle;
    readonly ListView table;
    readonly Timer timer=new Timer{Interval=1500};
    static readonly Color mint=Color.FromArgb(140,246,192),dim=Color.FromArgb(187,200,218),panel=Color.FromArgb(28,36,48);
    Label Line(string text,int y,int h,float size,Color color,bool bold=false){
        var l=new Label{Text=text,UseMnemonic=false,AutoEllipsis=true,ForeColor=color,Font=new Font("Segoe UI",size,bold?FontStyle.Bold:FontStyle.Regular)};
        l.SetBounds(26,y,714,h);Controls.Add(l);return l;
    }
    Button Action(string text,int x,int width,System.Action action){
        var b=new Button{Text=text,BackColor=panel,ForeColor=Color.White,FlatStyle=FlatStyle.Flat,Cursor=Cursors.Hand};
        b.FlatAppearance.BorderSize=0;b.SetBounds(x,493,width,40);
        b.Click+=delegate{try{action();Draw();}catch(Exception e){MessageBox.Show(this,e.Message,"Auto DLSS");}};
        Controls.Add(b);return b;
    }
    public QualityView(Game g){
        q=g.Tuning;Text="FrameDeck   /   Auto DLSS   /   "+g.Name;
        ClientSize=new Size(766,556);BackColor=Color.FromArgb(16,21,29);StartPosition=FormStartPosition.CenterParent;
        FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;Font=new Font("Segoe UI",10);
        Line("AUTO DLSS     /     240 FPS                                      "+g.Name,21,25,10,mint,true);
        status=Line("",53,35,14,Color.White,true);
        detail=Line("",94,47,10,dim);
        table=new ListView{View=View.Details,BorderStyle=BorderStyle.None,FullRowSelect=true,BackColor=panel,ForeColor=Color.White};
        table.SetBounds(26,148,714,218);Controls.Add(table);
        foreach(var c in new[]{"Preset & scale","Est. FPS","Real","1% low","P99 ms","Result"})table.Columns.Add(c);
        int[] widths={184,92,78,83,87,160};
        for(int i=0;i<widths.Length;i++)table.Columns[i].Width=widths[i];
        Line("One setting per normal launch. Each trial needs three 30-second samples with the game in focus. Estimates include generated frames. Results show the weakest value for each metric.",380,53,10,dim);
        Line("Higher render detail wins among smooth passes. Model preferences reflect the selected scale. Visual quality is inferred. Settings are backed up and changed only after the game closes.",431,55,10,dim);
        toggle=Action("",26,210,delegate{
            if(!Quality.Enabled&&MessageBox.Show(this,"Enable automatic model and scale changes for managed offline Encore games? Auto NR must be enabled. Close a game normally to prepare its next test.","Auto DLSS",MessageBoxButtons.OKCancel)!=DialogResult.OK)return;
            Quality.Enable(!Quality.Enabled);q.Clear();
        });
        toggle.ForeColor=mint;
        Action("Retest game",246,142,delegate{q.Reset(false);});
        Action("Restore && pause",398,171,delegate{q.Reset(true);});
        Action("Encore guide",579,161,delegate{System.Diagnostics.Process.Start("https://github.com/SilyNoMeta/rtx-encore/blob/v2.7.0/docs/SETTINGS.md");});
        KeyPreview=true;
        KeyDown+=delegate(object sender,KeyEventArgs e){if(e.KeyCode==Keys.Escape)Close();};
        timer.Tick+=delegate{Draw();};Draw();timer.Start();
    }
    protected override void Dispose(bool disposing){if(disposing)timer.Dispose();base.Dispose(disposing);}
    void Draw(){
        status.Text=q.Summary();detail.Text=q.Progress;
        if(detail.Text==""&&q.plan!=null&&q.plan.Rows.Count>0){
            var best=q.plan.Best();
            detail.Text="Best so far    /    "+QualityPlan.Name(best.Actual)+"    /    "+best.Output.ToString("F1")+" estimated FPS    /    "+q.plan.Rows.Count+" tested";
        }
        toggle.Text=Quality.Enabled?"Pause all DLSS trials":"Enable Auto DLSS";
        string key=q.plan==null?"":q.plan.Rows.Count+"|"+q.plan.Ignored.Count+"|"+q.plan.Final;
        if((string)table.Tag==key)return;
        table.Tag=key;table.BeginUpdate();table.Items.Clear();
        if(q.plan!=null){
            var best=q.plan.Best();
            foreach(var r in q.plan.Rows){
                var row=new ListViewItem(new[]{QualityPlan.Name(r.Actual),r.Output.ToString("F1"),r.Real.ToString("F1"),r.Low.ToString("F1"),r.Tail.ToString("F1"),
                    (best==r?(q.plan.Final?"Pick · ":"Lead · "):"")+(r.Pass?"Pass":r.Output<240?"Below 240":"Pacing")});
                if(r==best)row.ForeColor=mint;table.Items.Add(row);
            }
            foreach(var a in q.plan.Ignored)table.Items.Add(new ListViewItem(new[]{QualityPlan.Name(a),"—","—","—","—","Unconfirmed"}));
        }
        table.EndUpdate();
    }
}
