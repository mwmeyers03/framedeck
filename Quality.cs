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
    [DataMember] public int Hz;
    // Pre-v28 data was measured exclusively at 240. Never infer its target from today's screen.
    internal int Goal {get{return Hz==0?240:Hz;}}
    public bool Good {get{return Real+1e-6>=TrialResult.RequiredBase(Goal)&&Low>=35&&Tail<=30&&Stalls<=1;}}
    public bool Pass {get{return Good&&Output+1e-6>=Goal&&HasCoverage&&Coverage>=90;}}
    public static QualityRow From(string actual,string request,IList<TrialResult> samples){
        if(samples.Count!=3||samples.Any(x=>x==null||!TrialOutput.Supported(x.Hz)||!TrialResult.Comparable(samples[0],x)))throw new IOException("Need three matched samples.");
        // Use the weakest window. A fast menu or a single spike in throughput can't win.
        var limits=samples.GroupBy(x=>LoadMeter.Limit(x.GpuBusy,x.HotThread)).OrderByDescending(x=>x.Count()).First();
        bool covered=samples.All(x=>x.HasCoverage&&x.Coverage>=0&&x.Coverage<=100);
        return new QualityRow{Actual=actual,Request=request,Measured=true,Hz=samples[0].Hz,
            HasCoverage=covered,Coverage=covered?samples.Min(x=>x.Coverage):0,
            Gpu=samples.OrderBy(x=>x.GpuBusy).ElementAt(1).GpuBusy,Thread=samples.OrderBy(x=>x.HotThread).ElementAt(1).HotThread,
            Memory=samples.OrderBy(x=>x.Vram).ElementAt(1).Vram,Limit=limits.Count()>=2?limits.Key:"Mixed",Output=samples.Min(x=>x.Output),
            Real=samples.Min(x=>x.Render),Low=samples.Min(x=>x.Low),Tail=samples.Max(x=>x.Tail),Stalls=samples.Max(x=>x.Stalls)};
    }
}

[DataContract] sealed class QualityPlan {
    [DataMember] public string Scope;
    [DataMember] public int Hz;
    internal int Goal {get{return Hz==0?240:Hz;}}
    internal bool BoundTo(TrialOutput output){return output!=null&&Scope==output.Scope&&Hz==output.Hz;}
    internal bool HasEdits {get{return Pending||StopAfterReturn||Graphics!=null&&Graphics.Steps.Any(step=>step.Applied||step.Started);}}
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
            .ThenByDescending(x=>x.Pass?Rank(x.Actual):Math.Min(Goal,x.Output)+Math.Min(TrialResult.RequiredBase(Goal),x.Real)+Math.Min(40,x.Low)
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
    // A game can silently ignore an override. Only return to the measured
    // winner if that exact pair is still being rendered. Never score a miss.
    internal bool ReturningIgnored {get{return Final&&BlockLive&&!Pending&&!StopAfterReturn&&Queued!=null&&AfterReturn==null&&
        Ignored.Contains(Current)&&Rows.Any(r=>r.Measured&&r.Request==Queued&&r.Actual==Target);}}
    internal bool ReturnFromIgnored(string actual){
        var best=Best();
        if(best==null||!best.Measured||best.Actual!=actual||best.Request==Current||Final||Pending||Queued!=null||AfterReturn!=null||
           actual==Expected||Current.EndsWith("/game")||Ignored.Contains(Current)||Ignored.Count>=24)return false;
        Ignored.Add(Current);Queued=best.Request;Final=BlockLive=true;Verified=null;
        Reason="Override ignored. Returning to the measured setting already active in game.";
        return true;
    }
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
        bool uncertain=last.Limit=="Unknown"||last.Limit=="Mixed";
        bool pressure=last.Memory>=95&&last.Memory<=100&&last.Tail>30;
        bool flat=Rows.Any(x=>Index(x.Actual)>Index(last.Actual)&&
            x.Actual.Split('/')[0]==last.Actual.Split('/')[0]&&last.Real<=x.Real*1.03&&last.Gpu>=0&&last.Gpu<90);
        if(!last.Pass&&uncertain){
            Reason="GPU limit unconfirmed. Keeping the measured detail level.";
        }else if(!last.Pass&&(limited||flat)){
            Reason=last.Limit=="CPU likely"?"Busy game thread. Preserving detail.":"Little benefit expected from a lower scale. Check frame caps or waits.";
        }else if(Rows.Count>=4||Ignored.Count>=2){
            Reason="Trial budget reached. Keeping the best measured option.";
        }else{
            string model=best.Actual.Split('/')[0];
            bool near=best.Output>=Goal*.925&&best.Real>=TrialResult.RequiredBase(Goal)*.917;
            string alternate=Untested(level);
            if(best.Pass){
                if(!FixedScale&&level<5&&!Rows.Any(x=>Index(x.Actual)>level)&&!Ignored.Any(x=>Index(x)>level))
                    next=model+"/"+Modes[level+1];
                else if(alternate!=null&&Rank(alternate)>Rank(best.Actual))next=alternate;
            }else if(!pressure&&alternate!=null&&(FixedScale||near)&&Rows.Count(x=>Index(x.Actual)==level)<2)
                next=alternate;
            else if(!FixedScale){
                int floor=Rows.Min(x=>Index(x.Actual));
                if(floor>0){
                    string lower=model+"/"+Modes[floor-1];
                    if(!Ignored.Contains(lower))next=lower;
                }
                if(next==null&&!pressure&&Rows.Count<3)next=Untested(floor);
                if(pressure)Reason="High VRAM use and slow frames. Avoiding extra model swaps.";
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
    bool SameGoal(QualityRow row){return row!=null&&row.Goal==Goal&&(Scope==null||row.Hz==Hz);}
    internal void Validate(){
        if(Context==null&&(Scope!=null||Pending||Queued!=null||AfterReturn!=null||Graphics!=null||Rows!=null&&Rows.Count!=0))
            throw new IOException("DLSS history is missing its profile.");
        if(Scope==null?Hz!=0:!TrialOutput.Supported(Hz)||!System.Text.RegularExpressions.Regex.IsMatch(Scope,@"\A[A-F0-9]{64}\z"))
            throw new IOException("Invalid display target in DLSS history.");
        if(MonitorOnly){
            if(Pending||Queued!=null||AfterReturn!=null||Graphics!=null&&Graphics.Active)
                throw new IOException("A monitor-only profile cannot have pending edits.");
            if(Current==null&&Original==null&&Context==null&&Graphics==null&&Rows!=null&&Rows.Count==0&&
                Ignored!=null&&Ignored.Count==0&&!Paused&&!Final)return;
        }
        if(Graphics!=null&&(Graphics.Steps==null||Graphics.Steps.Count>2||Graphics.Active&&Graphics.Steps.Count==0||
            Graphics.Steps.Any(x=>x==null||!SameGoal(x.Baseline)||x.Result!=null&&!SameGoal(x.Result)||x.Name==null)))throw new IOException("Invalid graphics trial.");
        if(StopAfterReturn&&(Queued==null||!Final||Pending||AfterReturn!=null||!BlockLive||Rows==null||
            !Rows.Any(x=>x!=null&&x.Request==Queued)))throw new IOException("Invalid recovery request.");
        if(Swaps<0||ModelsChanged<0||AfterReturn!=null&&!Valid(AfterReturn)||Pending&&Queued==null||!Valid(Current)||!Valid(Original)||Queued!=null&&!Valid(Queued)||!Modes.Contains(Base)||
           Rows==null||Ignored==null||Rows.Count>24||Ignored.Count>24||
           Rows.Any(x=>!SameGoal(x)||!Valid(x.Actual)||Index(x.Actual)<0||!Valid(x.Request)||!(x.Coverage>=0&&x.Coverage<=100))||
           Ignored.Any(x=>!Valid(x)))throw new IOException("Invalid local DLSS history.");
    }
}

sealed partial class Quality {
    const string Consent="FrameDeck 8 / Auto DLSS 240 / managed offline Encore games";
    const string FollowConsent="FrameDeck 28 / Auto DLSS 60-360 / game display / managed offline Encore games";
    static string Pref {get{return Path.Combine(RuntimeSet.Home,"dlss-240.txt");}}
    public static bool Enabled {get;private set;}
    internal static bool Follow {get;private set;}
    internal static bool Allowed(int hz){return Enabled&&TrialOutput.Supported(hz)&&(Follow||hz==240);}
    internal static string ReadOption(string file){
        if(!SteamInstall.Regular(file)||new FileInfo(file).Length>=256)return null;
        Game.CheckPath(Path.GetDirectoryName(file));
        return File.ReadAllText(file);
    }
    static string ReadConsent(){return ReadOption(Pref);}
    public static void Load(){
        LoadLive();LoadGraphics();
        string saved=ReadConsent();
        Follow=saved==FollowConsent;Enabled=Follow||saved==Consent;
    }
    internal static void SetFollow(bool follow){
        Load();
        if(!Enabled)throw new IOException("Enable Auto DLSS first.");
        if(Follow==follow)return;
        string part=Pref+"."+Guid.NewGuid().ToString("N");
        try{
            File.WriteAllText(part,follow?FollowConsent:Consent);
            if(ReadConsent()!=(Follow?FollowConsent:Consent))throw new IOException("Auto DLSS preference changed.");
            File.Replace(part,Pref,null);
        }finally{if(File.Exists(part))File.Delete(part);}
        Load();
    }
    public static void Enable(bool yes){
        Load();
        if(yes&&!Enabled){
            Directory.CreateDirectory(RuntimeSet.Home);Game.CheckPath(RuntimeSet.Home);
            using(var f=new FileStream(Pref,FileMode.CreateNew))using(var w=new StreamWriter(f))w.Write(FollowConsent);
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
    internal void Save(bool archive=false){
        plan.Validate();
        string dir=Path.GetDirectoryName(file);
        Directory.CreateDirectory(dir);Game.CheckPath(dir);
        string part=file+"."+Guid.NewGuid().ToString("N");
        try{
            using(var f=new FileStream(part,FileMode.CreateNew))new DataContractJsonSerializer(typeof(QualityPlan)).WriteObject(f,plan);
            if(File.Exists(file))File.Replace(part,file,archive?file+"."+Guid.NewGuid().ToString("N")+".bak":null);else File.Move(part,file);
        }finally{if(File.Exists(part))File.Delete(part);}
    }
    internal static string Context(Live s){
        return String.Join("|",s.api,String.Join("x",s.superResolution.output),s.superResolution.dll,
            s.frameGeneration.dll,s.frameGeneration.mode,s.gpu==null?"":s.gpu.architecture+"-"+s.gpu.driver,
            s.neuralRendering.dll,Compare.Mode(s));
    }
    internal static QualityPlan Begin(Live s,string request,string actual,TrialOutput output=null){
        Version v;
        if(!Version.TryParse(s.superResolution.dll,out v)||v.Major!=310||v.Minor<2)
            throw new IOException("Unknown SR runtime. Auto DLSS paused.");
        return new QualityPlan{Original=request,Current=request,Context=Context(s),Modern=v.Minor>=5,Base=actual.Split('/')[1],
            Scope=output==null?null:output.Scope,Hz=output==null?0:output.Hz};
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
        ForgetOutput();
        Progress=value?"Monitoring only. Automatic tuning is off for this game.":Held?"Tuning remains paused.":"";
    }
    public void Pause(){matches=0;start=DateTime.MinValue;ready=DateTime.MinValue;meter.Reset();}
    public void Clear(){Pause();samples.Clear();session=null;}
    void Hold(string why){
        Clear();Progress=why;
        if(plan!=null){plan.Paused=true;Save();}
    }
    public bool OwnsNR(){
        return Enabled&&!Held&&plan!=null&&plan.Context!=null&&!waitingForDisplay&&g.Comparison.Selected.HasValue&&!g.Comparison.InProgress&&AutoNR.Pending(g)==null;
    }
    internal string Record(string actual,IList<TrialResult> rows){
        if(actual!=plan.Expected||plan.Queued!=null||plan.Final||plan.Rows.Any(x=>x.Actual==actual)||rows.Any(x=>x.Hz!=plan.Goal))
            throw new IOException("DLSS trial no longer matches its request.");
        var row=QualityRow.From(actual,plan.Current,rows);
        plan.Rows.Add(row);if(LiveEnabled)plan.Optimize();else plan.Choose();Save();Clear();
        if(PlanGraphics())return Progress=GraphicsSummary;
        Progress=QualityPlan.Name(actual)+"   •   "+row.Output.ToString("F1")+" estimated FPS   •   "+(row.Pass?"meets target":"below target or pacing limit");
        return Progress+(plan.Queued==null?"":". Next trial · "+QualityPlan.Name(plan.Queued));
    }
    // Never deserialize permission to write. Only a matching foreground observation
    // in this instance can authorize the next exit-time change.
    TrialOutput witness;
    string witnessedPair;
    DateTime witnessedAt,changedAt,changedSeen;
    string changedProfile;
    bool waitingForDisplay;
    internal void ForgetOutput(){
        witness=null;confirmedSession=null;changedProfile=null;waitingForDisplay=false;
        LastLoad="";Clear();
    }
    internal bool Observed(DateTime now){
        return !Held&&plan!=null&&plan.BoundTo(witness)&&Allowed(plan.Hz)&&now>=witnessedAt&&now-witnessedAt<=TimeSpan.FromSeconds(45);
    }
    bool CanApply(DateTime now){
        return Observed(now)&&witness.Attached()&&ReadConsent()==(Follow?FollowConsent:Consent)&&AutoNR.Authorized();
    }
    internal bool FinalStatusMatches(Live status,Hardware gpu,DisplayTarget screen){
        if(witness==null||!witness.Same(TrialOutput.From(gpu,screen,status))||Context(status)!=plan.Context)return false;
        string actual=QualityPlan.Detect(status.superResolution);
        return actual!=null&&actual==witnessedPair&&actual==(plan.Pending||plan.ReturningIgnored?plan.Target:plan.Expected);
    }
    bool ExitMatches(){
        if(!Observed(DateTime.UtcNow))return false;
        var lastStatus=Live.Read(g);
        return FinalStatusMatches(lastStatus,Hardware.Current,DisplayTarget.Attached(witness.Device))&&
            ReadConsent()==(Follow?FollowConsent:Consent)&&AutoNR.Authorized();
    }
    internal bool Observe(TrialOutput output,Live s,string request,string actual,DateTime now){
        if(Held)return false;
        if(output==null||!Allowed(output.Hz)){
            ForgetOutput();
            waitingForDisplay=output!=null&&!Allowed(output.Hz);
            Progress=output==null?"Waiting for the game display and a verified RTX 30 driver.":
                Follow?"Auto DLSS supports 60–360 Hz.":"Auto DLSS is set to 240 Hz only. Enable Follow game display in Settings.";
            return false;
        }
        waitingForDisplay=false;
        if(witness!=null&&!witness.Same(output)){witness=null;confirmedSession=null;Clear();}
        if(plan!=null&&plan.Context!=null&&(!plan.BoundTo(output)||plan.Context!=Context(s))){
            witness=null;confirmedSession=null;Clear();
            string candidate=output.Run+"|"+output.Scope+"|"+Context(s)+"|"+request+"|"+actual;
            if(candidate!=changedProfile||now<changedSeen||now-changedSeen>TimeSpan.FromSeconds(5)){
                changedProfile=candidate;changedAt=now;
            }
            changedSeen=now;
            Progress="Display or runtime changed. Waiting for a stable profile.";
            if(now-changedAt<TimeSpan.FromSeconds(10))return false;
            if(plan.HasEdits){
                if(Trial!=null&&(Trial.Phase=="Revert"||Trial.Phase=="Restore"))return false;
                Hold("Profile changed with a pending edit. Check the backup or restore before retesting.");return false;
            }
            if(request!=plan.Current||actual==null||(!request.EndsWith("/game")&&request!=actual)||
                request.Split('/')[0]!=actual.Split('/')[0]){
                Hold("Setup changed. Your current settings were preserved.");return false;
            }
            // Retain the undo point but never carry a score or queue to a new output.
            var previous=plan;
            plan=new QualityPlan{Original=previous.Original,Current=request,Base=actual.Split('/')[1]};
            try{Save(true);}catch{plan=previous;throw;}
            changedProfile=null;
            Progress="Previous results archived. Checking Neural Rendering for this display.";
            return false;
        }
        changedProfile=null;
        if(plan!=null&&plan.BoundTo(output)&&
           (request==plan.Current&&actual==(plan.ReturningIgnored?plan.Target:plan.Expected)||plan.Pending&&request==plan.Queued&&actual==plan.Target)){
            witness=output;witnessedAt=now;witnessedPair=actual;
        }else witness=null;
        return true;
    }
    DateTime nextGuard;
    public string Tick(){
        if(!Enabled||Held||!Neural.Managed(g)||!Neural.Eligible(g)||AutoNR.Pending(g)!=null)return null;
        var s=Live.Read(g);
        if(s==null||!s.Running(g)||!Compare.Mode(s).HasValue||s.frameGeneration.mode!="dynamic"||
           s.superResolution.output==null||s.superResolution.output.Length!=2||s.superResolution.output[1]<720){
            ForgetOutput();Progress="Waiting for active DLSS and Dynamic FG at 720p or higher.";return null;
        }
        var output=TrialOutput.Foreground(s);
        g.RememberOutput(output);
        var config=Neural.Settings(g);
        if(output!=null&&!Encore.MatchesTarget(config,output.Hz)){
            ForgetOutput();Progress="Custom Encore target preserved. DLSS tuning is on hold.";return null;
        }
        if(Compare.Mode(s)!=g.Comparison.Selected||AutoNR.Saved(config)!=Compare.Mode(s)){
            ForgetOutput();Progress="Waiting for the saved NR choice. Manual changes take precedence.";return null;
        }
        string request=QualityPlan.Pair(config),actual=QualityPlan.Detect(s.superResolution);
        if(!Observe(output,s,request,actual,DateTime.UtcNow))return null;
        int display=output.Hz;
        if(!VerifyGraphics())return Progress;
        // Confirmed winners need only the lightweight profile checks. Stop enumerating
        // game threads and querying NVML once there is no further measurement.
        if(plan!=null&&plan.Final&&!BusyGraphics&&plan.Verified!=null&&plan.Queued==null&&
            plan.Current==request&&plan.Expected==actual&&Context(s)==plan.Context&&
            confirmedSession==output.Run+"|"+Compare.Profile(s,output))return null;
        meter.Poll(s.process.id);
        if(meter.GPU>=0||meter.Thread>=0)LastLoad=DateTime.Now.ToString("T")+"    /    "+meter.Reading;
        if(plan!=null&&plan.StopAfterReturn){
            Progress="Major slowdown. Returning to the best measured DLSS settings on exit.";return null;
        }
        if(plan!=null&&plan.Graphics==null&&plan.Current==request&&plan.Expected==actual&&Context(s)==plan.Context&&PlanGraphics())return GraphicsSummary;
        if(BusyGraphics&&(Trial.Phase!="Testing"||!GraphicsEnabled))return null;
        if(!BusyGraphics&&plan!=null&&plan.Queued!=null){
            if(plan.ReturningIgnored){
                Progress=witness!=null?plan.Reason:"Waiting for the previously measured setting. Restore & pause can undo the request.";
                return null;
            }
            if(LiveEnabled&&!plan.Pending&&plan.Run==null&&plan.Rows.Count==1&&!plan.Rows[0].Measured&&!plan.Final){
                plan.Optimize();Save();
                if(plan.Queued==null)return null;
            }
            return TryLive(s,output,config,actual,DateTime.UtcNow);
        }
        if(plan==null||plan.Context==null){
            if(!g.Comparison.Matches(s,output)||actual==null||!request.StartsWith(actual.Split('/')[0]+"/")||
               !request.EndsWith("/game")&&request!=actual){Pause();Progress="Waiting for a verified starting model and scale.";return null;}
            if(Lossless.Active(g))throw new IOException("LSFG profile conflict.");
            var next=Begin(s,request,actual,output);
            if(plan!=null)next.Original=plan.Original;
            plan=next;Save();
        }
        if(plan.Current!=request){Hold("DLSS override changed. Your settings were preserved.");return null;}
        var now=DateTime.UtcNow;
        string id=output.Run+"|"+Compare.Profile(s,output);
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
            var recent=Compare.Read(g,display,s.Resolution(),offset,true);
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
        TrialResult r=Compare.Read(g,display,s.Resolution(),offset);
        if(r!=null){r.GpuBusy=meter.GPU;r.HotThread=meter.Thread;r.Vram=meter.Memory;}
        Pause();
        var check=Live.Read(g);
        if(check==null||!check.Running(g)||check.process.id!=s.process.id||check.process.startedAt!=s.process.startedAt||Compare.Mode(check)!=Compare.Mode(s)||
           Compare.Profile(check,TrialOutput.Foreground(check))!=Compare.Profile(s,output)||Compare.Focus(new[]{g})==null){
            ForgetOutput();Progress="Waiting for uninterrupted foreground frame timing.";return null;
        }
        if(r==null){Progress="Waiting for a continuous timing window. Completed samples retained.";return null;}
        if(actual!=plan.Expected){
            if(BusyGraphics){StopGraphics("Unmatched DLSS settings. Use Restore graphics.");return null;}
            if(plan.Final||plan.Current.EndsWith("/game")){Hold("Saved model or render size was not confirmed. Check the game settings.");return null;}
            if(!plan.ReturnFromIgnored(actual)){
                Hold("The game ignored the override. Check its DLSS settings before retesting.");return Progress;
            }
            Save();Clear();
            return Progress=plan.Reason;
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
        if(!Enabled||Held||plan==null||(!BusyGraphics&&plan.Queued==null)||Lossless.Running(Path.GetFileNameWithoutExtension(g.Exe)))return;
        bool rollback=BusyGraphics&&(Trial.Phase=="Revert"||Trial.Phase=="Restore"||!GraphicsEnabled);
        if(!rollback&&(!ExitMatches()||!Encore.MatchesTarget(Neural.Settings(g),plan.Goal))){
            Progress=plan.StopAfterReturn?"Recovery needs a matching session. Use Restore & pause to return to the original settings.":
                "Waiting for gameplay on the matching display before applying changes.";return;
        }
        if(BusyGraphics&&GraphicsExit())return;
        if(plan.Queued==null||!g.Comparison.Selected.HasValue)return;
        Safe();
        string input=Neural.Settings(g),pair=QualityPlan.Pair(input);
        if(CancelRevertedRequest(pair))return;
        if(AutoNR.Saved(input)!=g.Comparison.Selected||pair!=plan.Current&&pair!=plan.Queued){
            Hold("Manual change detected. Left your settings alone.");return;
        }
        if(plan.AfterReturn!=null&&!plan.Pending&&pair==plan.Current){
            plan.Queued=plan.AfterReturn;plan.AfterReturn=null;Save();
        }
        if(!ExitMatches())return;
        if(pair!=plan.Queued)Change(input,plan.Queued);
        witness=null;
        Accept();
        Progress=Held?"Previous DLSS setting restored. Tuning paused.":"Ready for the next launch.";
    }
    // Resolve any provisional pair before changing a graphics journal that can
    // also reference it. The persisted pause makes a partial restore restartable.
    internal void PrepareReset(string pair,bool restore){
        if(plan==null)return;
        if(!restore&&pair!=plan.Current&&!plan.HasEdits&&QualityPlan.Valid(pair)){
            // A deliberate retest may start from a new manual choice. Never
            // restore the previous baseline over it or abandon a rollback.
            var previous=plan;
            plan=new QualityPlan{Current=pair,Original=pair,Base="quality",Paused=true};
            try{Save(true);}catch{plan=previous;throw;}
            ForgetOutput();return;
        }
        if(!CanRestorePair(plan,pair))throw new IOException("Settings changed outside FrameDeck. Left them alone.");
        if(!plan.Pending&&!plan.StopAfterReturn)return;
        if(!restore)throw new IOException("A request is still pending. Choose Restore & pause first.");
        plan.Current=pair;plan.Pending=plan.StopAfterReturn=false;
        plan.Verified=plan.Queued=plan.AfterReturn=null;plan.Paused=true;
        Save(true);
    }
    internal void Reset(bool restore){
        if(MonitorOnly)throw new IOException("Turn off monitoring-only mode before changing this profile.");
        Safe();
        PrepareReset(QualityPlan.Pair(Neural.Settings(g)),restore);
        if(Trial!=null){
            if(Trial.Steps.Count>0)RestoreGraphics();
            plan.Graphics=null;
        }
        ForgetOutput();
        if(plan!=null&&!restore){
            if(QualityPlan.Pair(Neural.Settings(g))!=plan.Current)throw new IOException("Settings changed. Retest cancelled.");
            plan.Rows.Clear();plan.Ignored.Clear();plan.Final=plan.Paused=plan.Pending=plan.BlockLive=plan.FixedScale=plan.StopAfterReturn=false;plan.Reason=plan.AfterReturn=null;
            plan.Verified=plan.Queued=null;plan.Context=plan.Scope=null;plan.Hz=0;Clear();Save(true);
            Progress="Retest queued. Play normally.";return;
        }
        if(plan!=null&&restore){
            string input=Neural.Settings(g);
            if(!CanRestorePair(plan,QualityPlan.Pair(input)))throw new IOException("Settings changed outside FrameDeck. Left them alone.");
            Change(input,plan.Original);
        }
        if(restore){
            var pair=QualityPlan.Pair(Neural.Settings(g));
            plan=new QualityPlan{Original=pair,Current=pair,Base="quality",Paused=true};Save(true);
        }
        Clear();Progress="";
    }
    internal static bool CanRestorePair(QualityPlan p,string pair){return pair==p.Current||p.Pending&&pair==p.Queued;}
    bool LiveBudget(){return plan.Queued!=null&&MaySwap(plan);}
    public string Summary(){
        if(MonitorOnly)return "Monitoring only. Automatic tuning is off for this game.";
        if(!Enabled)return "Auto DLSS is off.";
        if(!Neural.Enrolled||!AutoNR.Enabled)return "Enable Auto NR first. DLSS trials hold its choice steady.";
        if(Held)return "Paused for this game. Retest starts from your current settings.";
        if(plan==null||plan.Context==null)return "Play normally. Auto DLSS starts once Auto NR has saved its choice.";
        if(plan.StopAfterReturn&&!Observed(DateTime.UtcNow))return "Recovery on hold. Choose Restore & pause to restore your original settings.";
        if(plan.Scope==null)return "Previous 240 FPS results. Waiting for a fresh display check.";
        if(!Observed(DateTime.UtcNow))return "Saved trials   /   "+plan.Goal+" FPS   /   Waiting for matching gameplay";
        if(BusyGraphics)return "Graphics   /   "+Trial.Phase+"   /   "+Trial.Step.Label;
        if(plan.StopAfterReturn)return "Major slowdown. Restore the best tested DLSS settings on exit, then pause.";
        if(plan.Pending)return "Verifying live change   /   "+QualityPlan.Name(plan.Target);
        bool live=LiveEnabled&&LiveBudget();
        var b=plan.Best();
        if(plan.Final&&b!=null&&!b.HasCoverage)return "Previous test   /   Retest to measure sustained "+plan.Goal+" FPS.";
        if(plan.Final&&b!=null)return (b.Pass?"Meets "+plan.Goal+" FPS estimate":"Closest tested fit · "+plan.Goal+" missed")+"   /   "+QualityPlan.Name(b.Actual)+
            (plan.Queued!=null?(live?"   /   Applying live":"   /   Applies on exit"):plan.Verified==null||confirmedSession==null?"   /   Awaiting verification":"   /   Verified");
        return plan.Queued!=null?(live?"Next live trial   /   ":"Next launch   /   ")+QualityPlan.Name(plan.Target):"Testing "+QualityPlan.Name(plan.Expected)+" on this launch";
    }
}
