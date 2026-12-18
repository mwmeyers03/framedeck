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
    [DataMember] public double Coverage;
    [DataMember] public bool HasCoverage;
    [DataMember] public bool Measured;
    [DataMember] public double Gpu,Thread,Memory;
    [DataMember] public string Limit;
    public bool Good {get{return Real>=60 && Low>=35 && Tail<=30 && Stalls<=1;}}
    public bool Pass {get{return Good&&Output>=240&&HasCoverage&&Coverage>=90;}}
    public static QualityRow From(string actual,string request,IList<TrialResult> samples){
        if(samples.Count!=3||samples.Any(x=>x.Hz!=240||!TrialResult.Comparable(samples[0],x)))throw new IOException("Need three matched samples.");
        // Use the weakest window. A fast menu or a single spike in throughput can't win.
        var limits=samples.GroupBy(x=>LoadMeter.Limit(x.GpuBusy,x.HotThread)).OrderByDescending(x=>x.Count()).First();
        bool covered=samples.All(x=>x.HasCoverage&&x.Coverage>=0&&x.Coverage<=100);
        return new QualityRow{Actual=actual,Request=request,Measured=true,
            HasCoverage=covered,Coverage=covered?samples.Min(x=>x.Coverage):0,
            Gpu=samples.OrderBy(x=>x.GpuBusy).ElementAt(1).GpuBusy,Thread=samples.OrderBy(x=>x.HotThread).ElementAt(1).HotThread,
            Memory=samples.OrderBy(x=>x.Vram).ElementAt(1).Vram,Limit=limits.Count()>=2?limits.Key:"Mixed",Output=samples.Min(x=>x.Output),
            Real=samples.Min(x=>x.Render),Low=samples.Min(x=>x.Low),Tail=samples.Max(x=>x.Tail),Stalls=samples.Max(x=>x.Stalls)};
    }
}

[DataContract] sealed class QualityPlan {
    [DataMember] public GraphicsTrial Graphics;
    [DataMember] public string Original,Current,Queued,Context,Base,Verified;
    [DataMember] public bool Modern,Final,Paused,Pending,BlockLive,FixedScale;
    [DataMember] public bool MonitorOnly,StopAfterReturn;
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
        return Rows.OrderByDescending(x=>x.Pass).ThenByDescending(x=>x.HasCoverage)
            .ThenByDescending(x=>x.Pass?Rank(x.Actual):Math.Min(240,x.Output)+Math.Min(60,x.Real)+Math.Min(40,x.Low)
                -Math.Max(0,x.Tail-25)-3*x.Stalls+3*Index(x.Actual)+.20*x.Coverage).FirstOrDefault();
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
    internal bool ScheduleRecovery(TrialResult recent){
        if(Final||Pending||Queued!=null||Paused||MonitorOnly||Graphics!=null&&Graphics.Active)return false;
        var best=Best();
        if(best==null||best.Request==Current||best.Actual==Expected||!Compare.Severe(best.Real,recent))return false;
        Queued=best.Request;AfterReturn=null;BlockLive=Final=StopAfterReturn=true;
        Reason="Severe slowdown during DLSS comparison.";
        return true;
    }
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
        if(MonitorOnly){
            if(Pending||Queued!=null||AfterReturn!=null||Graphics!=null&&Graphics.Active)
                throw new IOException("A monitor-only profile cannot have pending edits.");
            if(Current==null&&Original==null&&Context==null&&Graphics==null&&Rows!=null&&Rows.Count==0&&
                Ignored!=null&&Ignored.Count==0&&!Paused&&!Final)return;
        }
        if(Graphics!=null&&(Graphics.Steps==null||Graphics.Steps.Count>2||Graphics.Active&&Graphics.Steps.Count==0||
            Graphics.Steps.Any(x=>x==null||x.Baseline==null||x.Name==null)))throw new IOException("Invalid graphics trial.");
        if(StopAfterReturn&&(Queued==null||!Final||Pending||AfterReturn!=null||!BlockLive||Rows==null||
            !Rows.Any(x=>x!=null&&x.Request==Queued)))throw new IOException("Invalid recovery request.");
        if(Swaps<0||ModelsChanged<0||AfterReturn!=null&&!Valid(AfterReturn)||Pending&&Queued==null||!Valid(Current)||!Valid(Original)||Queued!=null&&!Valid(Queued)||!Modes.Contains(Base)||
           Rows==null||Ignored==null||Rows.Count>24||Ignored.Count>24||
           Rows.Any(x=>x==null||!Valid(x.Actual)||Index(x.Actual)<0||!Valid(x.Request)||!(x.Coverage>=0&&x.Coverage<=100))||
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
    Compare.TimingCursor offset;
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
    public bool MonitorOnly {get{return plan!=null&&plan.MonitorOnly;}}
    public bool Held {get{return MonitorOnly||plan!=null&&plan.Paused;}}
    public void SetMonitorOnly(bool value){
        if(value==MonitorOnly)return;
        if(g.Comparison.Measuring||AutoNR.Pending(g)!=null||BusyGraphics||
            plan!=null&&(plan.Pending||plan.Queued!=null||plan.AfterReturn!=null))
            throw new IOException("Finish the active test or pending change before switching monitoring mode.");
        if(!value&&plan.Current==null){
            // An opt-out before the first measurement has no model or settings to restore.
            Game.CheckPath(Path.GetDirectoryName(file));
            if(File.Exists(file))File.Delete(file);
            plan=null;
        }else{
            var previous=plan;
            if(plan==null)plan=new QualityPlan();
            plan.MonitorOnly=value;
            try{Save();}catch{plan.MonitorOnly=!value;plan=previous;throw;}
        }
        Clear();confirmedSession=null;
        Progress=value?"Monitoring only. Automatic tuning is off for this game.":Held?"Tuning remains paused.":"";
    }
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
        int display=g.Comparison.TargetFor(s);
        if(!Hardware.Current.Legacy||display!=240){Pause();Progress="Automatic DLSS trials need a 240 Hz display and an eligible RTX 30 GPU.";return null;}
        if(!VerifyGraphics())return Progress;
        var config=Neural.Settings(g);
        if(Compare.Mode(s)!=g.Comparison.Selected||AutoNR.Saved(config)!=Compare.Mode(s)){
            Pause();Progress="Waiting for the saved NR choice. Manual changes take precedence.";return null;
        }
        string request=QualityPlan.Pair(config),actual=QualityPlan.Detect(s.superResolution);
        // Confirmed winners need only the lightweight profile checks. Stop enumerating
        // game threads and querying NVML once there is no further measurement.
        if(plan!=null&&plan.Final&&!BusyGraphics&&plan.Verified!=null&&plan.Queued==null&&
            plan.Current==request&&plan.Expected==actual&&Context(s)==plan.Context&&
            confirmedSession==s.process.id+"|"+s.process.startedAt+"|"+Compare.Profile(s,g.Comparison.TargetFor(s)))return null;
        meter.Poll(s.process.id);
        if(meter.GPU>=0||meter.Thread>=0)LastLoad=DateTime.Now.ToString("T")+"    /    "+meter.Reading;
        if(plan!=null&&plan.StopAfterReturn){
            Progress="Major slowdown. Returning to the best measured DLSS settings on exit.";return null;
        }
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
        string id=s.process.id+"|"+s.process.startedAt+"|"+Compare.Profile(s,display);
        if(!BusyGraphics&&plan.Final&&plan.Verified!=null&&confirmedSession==id&&plan.Expected==actual&&Context(s)==plan.Context)return null;
        if(id!=session){Clear();session=id;}
        if(now-last>TimeSpan.FromSeconds(6))Pause();
        last=now;
        if(start==DateTime.MinValue){
            offset=Compare.BeginTiming(g,s);
            if(offset==null){Progress="Waiting for current frame timing.";return null;}
            start=now;
        }
        int elapsed=(int)(now-start).TotalSeconds;
        if((BusyGraphics||!plan.Final&&plan.Rows.Count>0)&&elapsed>=9&&now>=nextGuard&&actual==plan.Expected&&Context(s)==plan.Context){
            nextGuard=now.AddSeconds(3);
            var recent=Compare.Read(g,240,s.Resolution(),offset,true);
            if(!BusyGraphics&&plan.ScheduleRecovery(recent)){
                Clear();Save();return Progress="Major slowdown. DLSS tests stopped. The best measured setting will return after normal exit.";
            }
            if(BusyGraphics&&recent!=null&&Trial.Slow(recent.Render)){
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
        if(r==null||check==null||!check.Running(g)||check.process.id!=s.process.id||check.process.startedAt!=s.process.startedAt||Compare.Mode(check)!=Compare.Mode(s)||
           Compare.Profile(check,g.Comparison.TargetFor(check))!=Compare.Profile(s,display)||Compare.Focus(new[]{g})==null){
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
            if(!VerifyGraphics())return Progress;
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
        if(!Hardware.Current.Legacy||Benchmark.Rate()!=240)return;
        if(Enabled&&!Held&&BusyGraphics&&GraphicsExit())return;
        if(!Enabled||Held||plan==null||plan.Queued==null||!g.Comparison.Selected.HasValue||Lossless.Running(Path.GetFileNameWithoutExtension(g.Exe)))return;
        Safe();
        string input=Neural.Settings(g),pair=QualityPlan.Pair(input);
        if(CancelRevertedRequest(pair))return;
        if(AutoNR.Saved(input)!=g.Comparison.Selected||pair!=plan.Current&&pair!=plan.Queued){
            Hold("Manual change detected. Left your settings alone.");return;
        }
        if(plan.AfterReturn!=null&&!plan.Pending&&pair==plan.Current){
            plan.Queued=plan.AfterReturn;plan.AfterReturn=null;Save();
        }
        if(pair!=plan.Queued)Change(input,plan.Queued);
        Accept();
        Progress=Held?"Previous DLSS setting restored. Tuning paused.":"Ready for the next launch.";
    }
    internal void Reset(bool restore){
        if(MonitorOnly)throw new IOException("Turn off monitoring-only mode before changing this profile.");
        Safe();
        if(Trial!=null){
            if(Trial.Steps.Count>0)RestoreGraphics();
            plan.Graphics=null;
        }
        if(plan!=null&&!restore&&QualityPlan.Pair(Neural.Settings(g))==plan.Current){
            plan.Rows.Clear();plan.Ignored.Clear();plan.Final=plan.Paused=plan.Pending=plan.BlockLive=plan.FixedScale=plan.StopAfterReturn=false;plan.Reason=plan.AfterReturn=null;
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
        if(MonitorOnly)return "Monitoring only. Automatic tuning is off for this game.";
        if(!Enabled)return "Auto DLSS is off.";
        if(!Neural.Enrolled||!AutoNR.Enabled)return "Enable Auto NR first. DLSS trials hold its choice steady.";
        if(Held)return "Paused for this game. Retest starts from your current settings.";
        if(plan==null)return "Play normally. Auto DLSS starts once Auto NR has saved its choice.";
        if(BusyGraphics)return "Graphics   /   "+Trial.Phase+"   /   "+Trial.Step.Label;
        if(plan.StopAfterReturn)return "Major slowdown. Restore the best tested DLSS settings on exit, then pause.";
        if(plan.Pending)return "Verifying live change   /   "+QualityPlan.Name(plan.Target);
        bool live=LiveEnabled&&LiveBudget();
        var b=plan.Best();
        if(plan.Final&&b!=null&&!b.HasCoverage)return "Previous test   /   Retest to measure sustained 240 FPS.";
        if(plan.Final&&b!=null)return (b.Pass?"Meets 240":"Closest tested fit · 240 missed")+"   /   "+QualityPlan.Name(b.Actual)+
            (plan.Queued!=null?(live?"   /   Applying live":"   /   Applies on exit"):plan.Verified==null?"   /   Awaiting verification":"   /   Verified");
        return plan.Queued!=null?(live?"Next live trial   /   ":"Next launch   /   ")+QualityPlan.Name(plan.Target):"Testing "+QualityPlan.Name(plan.Expected)+" on this launch";
    }
}
