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
    [DataMember] public bool Measured;
    [DataMember] public double Gpu,Thread,Memory;
    [DataMember] public string Limit;
    public bool Good {get{return Real>=60 && Low>=35 && Tail<=30 && Stalls<=1;}}
    public bool Pass {get{return Good && Output>=240;}}
    public static QualityRow From(string actual,string request,IList<TrialResult> samples){
        if(samples.Count!=3||samples.Any(x=>x.Hz!=240||!TrialResult.Comparable(samples[0],x)))throw new IOException("Need three matched samples.");
        // Use the weakest window. A fast menu or a single spike in throughput can't win.
        var limits=samples.GroupBy(x=>LoadMeter.Limit(x.GpuBusy,x.HotThread)).OrderByDescending(x=>x.Count()).First();
        return new QualityRow{Actual=actual,Request=request,Measured=true,
            Gpu=samples.OrderBy(x=>x.GpuBusy).ElementAt(1).GpuBusy,Thread=samples.OrderBy(x=>x.HotThread).ElementAt(1).HotThread,
            Memory=samples.OrderBy(x=>x.Vram).ElementAt(1).Vram,Limit=limits.Count()>=2?limits.Key:"Mixed",Output=samples.Min(x=>x.Output),
            Real=samples.Min(x=>x.Render),Low=samples.Min(x=>x.Low),Tail=samples.Max(x=>x.Tail),Stalls=samples.Max(x=>x.Stalls)};
    }
}

[DataContract] sealed class QualityPlan {
    [DataMember] public GraphicsTrial Graphics;
    [DataMember] public string Original,Current,Queued,Context,Base,Verified;
    [DataMember] public bool Modern,Final,Paused,Pending,BlockLive,FixedScale;
    [DataMember] public string Run,Reason,AfterReturn;
    [DataMember] public int Swaps,ModelsChanged;
    internal string Target {get{return Queued==null?null:Queued.EndsWith("/game")?Queued.Split('/')[0]+"/"+Base:Queued;}}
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
    // Budget a small number of informative trials. Change one variable at a time
    // when possible and never chase a likely thread limit by dropping detail.
    internal void Optimize(){
        var best=Best();
        if(best==null){Choose();return;}
        var last=Rows.Last();
        int level=Index(best.Actual);
        string next=null;
        Reason="";
        bool limited=last.Limit=="CPU likely"||last.Limit=="Cap / wait?";
        bool flat=Rows.Any(x=>Index(x.Actual)>Index(last.Actual)&&
            x.Actual.Split('/')[0]==last.Actual.Split('/')[0]&&last.Real<=x.Real*1.03&&last.Gpu>=0&&last.Gpu<90);
        if(!last.Pass&&(limited||flat)){
            Reason=last.Limit=="CPU likely"?"Busy game thread. Preserving detail.":"Little benefit expected from a lower scale. Check frame caps or waits.";
        }else if(Rows.Count>=4||Ignored.Count>=2){
            Reason="Trial budget reached. Keeping the best measured option.";
        }else{
            string model=best.Actual.Split('/')[0];
            bool near=best.Output>=222&&best.Real>=55;
            string alternate=Untested(level);
            if(best.Pass){
                if(!FixedScale&&level<5&&!Rows.Any(x=>Index(x.Actual)>level)&&!Ignored.Any(x=>Index(x)>level))
                    next=model+"/"+Modes[level+1];
                else if(alternate!=null&&Rank(alternate)>Rank(best.Actual))next=alternate;
            }else if(alternate!=null&&(FixedScale||near)&&Rows.Count(x=>Index(x.Actual)==level)<2)
                next=alternate;
            else if(!FixedScale){
                int floor=Rows.Min(x=>Index(x.Actual));
                if(floor>0){
                    string lower=model+"/"+Modes[floor-1];
                    if(!Ignored.Contains(lower))next=lower;
                }
                if(next==null&&Rows.Count<3)next=Untested(floor);
            }
            if(next!=null&&Ignored.Contains(next))next=null;
            if(next!=null&&Current.EndsWith("/game")&&next.EndsWith("/"+Base))next=next.Split('/')[0]+"/game";
        }
        Final=next==null;Queued=next??best.Request;
        // Return to a proven model before trying a scale change. A game
        // that ignores the scale then remains on the better model.
        AfterReturn=null;
        if(next!=null&&Current!=best.Request&&Target.Split('/')[0]!=Expected.Split('/')[0]&&Target.Split('/')[1]!=Expected.Split('/')[1]){
            AfterReturn=next;Queued=best.Request;
        }
        if(Queued==Current){Queued=null;Verified=best.Actual;}
    }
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
        if(Graphics!=null&&(Graphics.Steps==null||Graphics.Steps.Count>2||Graphics.Active&&Graphics.Steps.Count==0||
            Graphics.Steps.Any(x=>x==null||x.Baseline==null||x.Name==null)))throw new IOException("Invalid graphics trial.");
        if(Swaps<0||ModelsChanged<0||AfterReturn!=null&&!Valid(AfterReturn)||Pending&&Queued==null||!Valid(Current)||!Valid(Original)||Queued!=null&&!Valid(Queued)||!Modes.Contains(Base)||
           Rows==null||Ignored==null||Rows.Count>24||Ignored.Count>24||
           Rows.Any(x=>x==null||!Valid(x.Actual)||Index(x.Actual)<0||!Valid(x.Request))||
           Ignored.Any(x=>!Valid(x)))throw new IOException("Invalid local DLSS history.");
    }
}

sealed partial class Quality {
    const string Consent="FrameDeck 8 / Auto DLSS 240 / managed offline Encore games";
    static string Pref {get{return Path.Combine(RuntimeSet.Home,"dlss-240.txt");}}
    public static bool Enabled {get;private set;}
    public static void Load(){LoadLive();LoadGraphics();Enabled=File.Exists(Pref)&&new FileInfo(Pref).Length<256&&File.ReadAllText(Pref)==Consent;}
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
    public string Progress="",LastLoad="";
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
    public void Pause(){matches=0;start=DateTime.MinValue;ready=DateTime.MinValue;meter.Reset();}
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
        plan.Rows.Add(row);if(LiveEnabled)plan.Optimize();else plan.Choose();Save();Clear();
        if(PlanGraphics())return Progress=GraphicsSummary;
        Progress=QualityPlan.Name(actual)+"   •   "+row.Output.ToString("F1")+" estimated FPS   •   "+(row.Pass?"meets target":"below target or pacing limit");
        return Progress+(plan.Queued==null?"":". Next trial · "+QualityPlan.Name(plan.Queued));
    }
    DateTime nextGuard;
    public string Tick(){
        if(!Enabled||Held||!Neural.Managed(g)||!Neural.Eligible(g)||AutoNR.Pending(g)!=null)return null;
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
        meter.Poll(s.process.id);
        if(meter.GPU>=0||meter.Thread>=0)LastLoad=DateTime.Now.ToString("T")+"    /    "+meter.Reading;
        if(plan!=null&&plan.Graphics==null&&plan.Current==request&&plan.Expected==actual&&Context(s)==plan.Context&&PlanGraphics())return GraphicsSummary;
        if(BusyGraphics&&(Trial.Phase!="Testing"||!GraphicsEnabled))return null;
        if(!BusyGraphics&&plan!=null&&plan.Queued!=null){
            if(LiveEnabled&&!plan.Pending&&plan.Run==null&&plan.Rows.Count==1&&!plan.Rows[0].Measured&&!plan.Final){
                plan.Optimize();Save();
                if(plan.Queued==null)return null;
            }
            return TryLive(s,config,actual,DateTime.UtcNow);
        }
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
        if(!BusyGraphics&&plan.Final&&plan.Verified!=null&&confirmedSession==id)return null;
        if(id!=session){Clear();session=id;}
        if(now-last>TimeSpan.FromSeconds(6))Pause();
        last=now;
        if(start==DateTime.MinValue){start=now;offset=Compare.Cursor(g);}
        int elapsed=(int)(now-start).TotalSeconds;
        if(BusyGraphics&&elapsed>=9&&now>=nextGuard&&actual==plan.Expected&&Context(s)==plan.Context){
            nextGuard=now.AddSeconds(3);
            var recent=Compare.Read(g,240,s.Resolution(),offset,true);
            if(recent!=null&&Trial.Slow(recent.Render)){
                Trial.Severe=true;Trial.Phase="Revert";
                Trial.Note="Major slowdown. Trials stopped. Restore on normal exit, then pause.";
                plan.Queued=plan.AfterReturn=null;Clear();Save();return Progress=Trial.Note;
            }
        }
        if(elapsed<38){
            Progress="Checking "+QualityPlan.Name(plan.Expected)+"   /   Sample "+(samples.Count+1)+" of 3   /   "+(38-elapsed)+" s";return null;
        }
        TrialResult r=Compare.Read(g,240,s.Resolution(),offset);
        if(r!=null){r.GpuBusy=meter.GPU;r.HotThread=meter.Thread;r.Vram=meter.Memory;}
        Pause();
        var check=Live.Read(g);
        if(r==null||check==null||!check.Running(g)||check.process.id!=s.process.id||Compare.Mode(check)!=Compare.Mode(s)||
           Compare.Profile(check,240)!=Compare.Profile(s,240)||Compare.Focus(new[]{g})==null){
            Progress="Waiting for uninterrupted foreground frame timing.";return null;
        }
        if(Context(s)!=plan.Context){
            if(Trial!=null&&Trial.Steps.Any(x=>x.Applied)){
                StopGraphics("Profile changed during graphics testing. Use Restore graphics.");return null;
            }
            // Start afresh after a sustained hardware/profile change. Keep the
            // original undo point and let Auto NR check the new profile first.
            string original=plan.Original;
            if(actual!=plan.Expected){Hold("Setup changed. Left your current settings alone.");return null;}
            var next=Begin(s,request,actual);next.Original=original;
            Clear();plan=next;Save();g.Comparison.Reset();
            return Progress="Display, driver or runtime changed. Starting a fresh comparison.";
        }
        if(actual!=plan.Expected){
            if(BusyGraphics){StopGraphics("Unmatched DLSS settings. Use Restore graphics.");return null;}
            if(plan.Final||plan.Current.EndsWith("/game")){Hold("Saved model or render size was not confirmed. Check the game settings.");return null;}
            plan.Ignored.Add(plan.Current);
            if(LiveEnabled){
                if(actual!=null&&actual.Split('/')[1]!=plan.Expected.Split('/')[1])plan.FixedScale=true;
                plan.Optimize();plan.BlockLive=true;
            }else plan.Choose();
            Save();Clear();
            return Progress="Override not confirmed. Skipped without scoring.";
        }
        if(BusyGraphics){
            samples.Add(r);
            return samples.Count==3?RecordGraphics(actual,samples):null;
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
        if(Enabled&&!Held&&BusyGraphics&&GraphicsExit())return;
        if(!Enabled||Held||plan==null||plan.Queued==null||!g.Comparison.Selected.HasValue||Lossless.Running(Path.GetFileNameWithoutExtension(g.Exe)))return;
        Safe();
        string input=Neural.Settings(g),pair=QualityPlan.Pair(input);
        if(AutoNR.Saved(input)!=g.Comparison.Selected||pair!=plan.Current&&pair!=plan.Queued){
            Hold("Manual change detected. Left your settings alone.");return;
        }
        if(plan.AfterReturn!=null&&!plan.Pending&&pair==plan.Current){
            plan.Queued=plan.AfterReturn;plan.AfterReturn=null;Save();
        }
        if(pair!=plan.Queued)Change(input,plan.Queued);
        Accept();
        Progress="Ready for the next launch.";
    }
    internal void Reset(bool restore){
        Safe();
        if(Trial!=null){
            if(Trial.Steps.Count>0)RestoreGraphics();
            plan.Graphics=null;
        }
        if(plan!=null&&!restore&&QualityPlan.Pair(Neural.Settings(g))==plan.Current){
            plan.Rows.Clear();plan.Ignored.Clear();plan.Final=plan.Paused=plan.Pending=plan.BlockLive=plan.FixedScale=false;plan.Reason=plan.AfterReturn=null;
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
    bool LiveBudget(){return plan.Queued!=null&&MaySwap(plan);}
    public string Summary(){
        if(!Enabled)return "Auto DLSS is off.";
        if(!Neural.Enrolled||!AutoNR.Enabled)return "Enable Auto NR first. DLSS trials hold its choice steady.";
        if(Held)return "Paused for this game. Retest starts from your current settings.";
        if(plan==null)return "Play normally. Auto DLSS starts once Auto NR has saved its choice.";
        if(BusyGraphics)return "Graphics   /   "+Trial.Phase+"   /   "+Trial.Step.Label;
        if(plan.Pending)return "Verifying live change   /   "+QualityPlan.Name(plan.Target);
        bool live=LiveEnabled&&LiveBudget();
        var b=plan.Best();
        if(plan.Final&&b!=null)return (b.Pass?"Meets 240":"Closest tested fit · 240 missed")+"   /   "+QualityPlan.Name(b.Actual)+
            (plan.Queued!=null?(live?"   /   Applying live":"   /   Applies on exit"):plan.Verified==null?"   /   Awaiting verification":"   /   Verified");
        return plan.Queued!=null?(live?"Next live trial   /   ":"Next launch   /   ")+QualityPlan.Name(plan.Target):"Testing "+QualityPlan.Name(plan.Expected)+" on this launch";
    }
}

sealed class QualityView : Form {
    readonly Quality q;
    readonly Label status,detail,load,graphics;
    readonly Button hot,native,restoreNative,menuTrial;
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
        b.FlatAppearance.BorderSize=0;b.SetBounds(x,593,width,40);
        b.Click+=delegate{try{action();Draw();}catch(Exception e){MessageBox.Show(this,e.Message,"Auto DLSS");}};
        Controls.Add(b);return b;
    }
    public QualityView(Game g){
        q=g.Tuning;Text="FrameDeck   /   Auto tune   /   "+g.Name;
        ClientSize=new Size(766,656);BackColor=Color.FromArgb(16,21,29);StartPosition=FormStartPosition.CenterParent;
        FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;Font=new Font("Segoe UI",10);
        Line("AUTO TUNE     /     240 FPS                                      "+g.Name,21,25,10,mint,true);
        status=Line("",53,35,14,Color.White,true);
        detail=Line("",94,47,10,dim);
        table=new ListView{View=View.Details,BorderStyle=BorderStyle.None,FullRowSelect=true,BackColor=panel,ForeColor=Color.White};
        load=Line("",140,28,10,mint,true);
        table.SetBounds(26,177,714,188);Controls.Add(table);
        foreach(var c in new[]{"Preset & scale","Est. FPS","Real","1% low","P99 ms","Limit","Result"})table.Columns.Add(c);
        int[] widths={158,76,60,72,73,114,135};
        for(int i=0;i<widths.Length;i++)table.Columns[i].Width=widths[i];
        Line("Three 30-second foreground samples per setting. Estimated FPS includes generated frames. Limits are inferred from NVIDIA GPU load and the busiest CPU thread in the game.",380,52,10,dim);
        Line("Live trials verify both model and input size. If a game ignores a change, FrameDeck retries on a normal launch. A brief hitch is possible during a switch.",433,50,10,dim);
        hot=Action("",26,210,delegate{
            if(!Quality.LiveEnabled&&MessageBox.Show(this,"Allow live DLSS model and scale changes in managed offline games? A switch can hitch. Each edit has a backup. Unconfirmed requests fall back to normal launches.","Live trials",MessageBoxButtons.OKCancel)!=DialogResult.OK)return;
            Quality.EnableLive(!Quality.LiveEnabled);
        });
        hot.Top=482;
        var caption=Line("Applies to all eligible games. Esc returns to the library.",492,28,10,dim);caption.Left=246;caption.Width=494;
        toggle=Action("",26,210,delegate{
            if(!Quality.Enabled&&MessageBox.Show(this,"Enable automatic model and scale changes for managed offline Encore games? Auto NR must be enabled. Live trials are controlled separately.","Auto DLSS",MessageBoxButtons.OKCancel)!=DialogResult.OK)return;
            Quality.Enable(!Quality.Enabled);q.Clear();
        });
        toggle.ForeColor=mint;
        Action("Retest game",246,142,delegate{q.Reset(false);});
        Action("Restore && pause",398,171,delegate{q.Reset(true);});
        menuTrial=Action("",579,161,delegate{
            if(!q.CanTestMenu){System.Diagnostics.Process.Start("https://github.com/SilyNoMeta/rtx-encore/blob/v2.7.0/docs/SETTINGS.md");return;}
            var step=q.Trial.Step;
            if(MessageBox.Show(this,"Already applied "+step.Label+" in the game menu? Test the exact saved edit now and allow rollback on exit if it underperforms. Some games only save on exit. A live change may cause a stall.","Test menu edit",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes)
                q.TestMenu(step);
        });
        native=Action("",26,210,delegate{
            if(!Quality.GraphicsEnabled&&MessageBox.Show(this,"Automatically test one graphics setting at a time in supported offline games? FrameDeck edits existing per-user game settings after exit, saves backups and rolls back weak results. The DLSS and NR monitors must be on.","Game graphics",MessageBoxButtons.OKCancel)!=DialogResult.OK)return;
            Quality.EnableGraphics(!Quality.GraphicsEnabled);
        });
        native.Top=536;native.Enabled=GameGraphics.Supported(g.AppId);
        restoreNative=Action("Restore graphics",550,190,delegate{q.RestoreGraphics();});restoreNative.Top=536;
        graphics=Line("",531,55,9,dim);graphics.Left=246;graphics.Width=295;
        KeyPreview=true;
        KeyDown+=delegate(object sender,KeyEventArgs e){if(e.KeyCode==Keys.Escape)Close();};
        timer.Tick+=delegate{Draw();};Draw();timer.Start();
    }
    protected override void Dispose(bool disposing){if(disposing)timer.Dispose();base.Dispose(disposing);}
    void Draw(){
        menuTrial.Text=q.CanTestMenu?"Test menu edit":"Encore guide";
        status.Text=q.Summary();detail.Text=q.BusyGraphics&&q.Trial.Phase=="Queued"?"Applies on normal exit. To test sooner, change only this option in the game, then select Test menu edit.":q.Progress;
        graphics.Text=q.BusyGraphics?q.Trial.Step.Baseline.Limit+"   /   "+QualityPlan.Name(q.Trial.Step.Baseline.Actual)+"\nTextures and output preserved":q.GraphicsSummary;native.Text=Quality.GraphicsEnabled?"Auto graphics · On":"Auto graphics · Off";
        native.ForeColor=Quality.GraphicsEnabled?mint:Color.White;
        restoreNative.Enabled=q.Trial!=null&&q.Trial.Steps.Count>0&&!q.plan.Pending;
        if(!q.Held&&!q.BusyGraphics&&q.Trial!=null&&q.Trial.Steps.Count>0&&q.Trial.Step.Result!=null){
            var st=q.Trial.Step;
            detail.Text=st.Label+"    /    "+st.Baseline.Output.ToString("F1")+" → "+st.Result.Output.ToString("F1")+" est. FPS    /    1% low "+st.Baseline.Low.ToString("F1")+" → "+st.Result.Low.ToString("F1");
        }
        hot.Text=Quality.LiveEnabled?"Live trials · On":"Live trials · Off";
        hot.ForeColor=Quality.LiveEnabled?mint:Color.White;
        load.Text=q.LastLoad==""?"Load readings appear during focused gameplay.":q.LastLoad;
        if(q.Trial==null&&q.plan!=null&&q.plan.Final&&!String.IsNullOrEmpty(q.plan.Reason))detail.Text=q.plan.Reason;
        if(q.plan!=null&&load.Text.StartsWith("Load readings")){
            var last=q.BusyGraphics?q.Trial.Step.Baseline:q.plan.Rows.LastOrDefault(r=>r.Measured);
            if(last!=null)load.Text="Last test    /    "+last.Limit+"    /    GPU "+LoadMeter.Value(last.Gpu)+"    /    Busiest thread "+LoadMeter.Value(last.Thread)+"    /    VRAM "+LoadMeter.Value(last.Memory);
        }
        if(detail.Text==""&&q.plan!=null&&q.plan.Rows.Count>0){
            var best=q.plan.Best();
            detail.Text="Best so far    /    "+QualityPlan.Name(best.Actual)+"    /    "+best.Output.ToString("F1")+" estimated FPS    /    "+q.plan.Rows.Count+" tested";
        }
        toggle.Text=Quality.Enabled?"Pause auto tuning":"Enable auto tuning";
        string key=q.plan==null?"":q.plan.Rows.Count+"|"+q.plan.Ignored.Count+"|"+q.plan.Final;
        if((string)table.Tag==key)return;
        table.Tag=key;table.BeginUpdate();table.Items.Clear();
        if(q.plan!=null){
            var best=q.plan.Best();
            foreach(var r in q.plan.Rows){
                var row=new ListViewItem(new[]{QualityPlan.Name(r.Actual),r.Output.ToString("F1"),r.Real.ToString("F1"),r.Low.ToString("F1"),r.Tail.ToString("F1"),r.Limit??"—",
                    (best==r?(q.plan.Final?"Pick · ":"Best · "):"")+(r.Pass?"Pass":r.Output<240?"Below 240":"Pacing")});
                if(r==best)row.ForeColor=mint;table.Items.Add(row);
            }
            foreach(var a in q.plan.Ignored)table.Items.Add(new ListViewItem(new[]{QualityPlan.Name(a),"—","—","—","—","—","Unconfirmed"}));
        }
        table.EndUpdate();
    }
}
