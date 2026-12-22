using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

// Session observations are presentation-only. Neither setup nor the tuner
// reads them. Keep individual Longshot counter samples distinct from Encore
// windows, and never infer an output rate from a requested multiplier.
sealed class PerformancePoint {
    internal string Scope;
    internal DateTime At;
    internal int Target,Factor;
    internal double Base,Output,Tail,Hit;
    internal bool Counter;
    internal RateWindows Windows;
    internal TimingPressure Pressure;
    internal static PerformancePoint Encore(TimingPreview preview,TrialOutput output,DateTime now){
        if(preview==null||output==null||preview.EvidenceIssue(now)!=null)return null;
        var s=preview.State;var scene=preview.Scene;var chart=preview.Chart;
        var sr=s.superResolution;
        if(output.Run!=s.process.id+"|"+s.process.startedAt||s.neuralRendering==null||
           s.Stamp<SessionHistory.Start(s.process).AddSeconds(-1)||s.Stamp>now.AddSeconds(2)||
           String.IsNullOrWhiteSpace(s.neuralRendering.state)||
           sr==null||String.IsNullOrWhiteSpace(sr.state)||sr.render==null||sr.render.Length!=2||sr.render.Any(n=>n<=0)||
           preview.Target!=output.Hz||scene.Target!=output.Hz)return null;
        var key=TrialOutput.Digest("encore-summary-v1",output.Scope,sr.state,sr.preset,sr.mode,
            String.Join("x",sr.render),s.neuralRendering.state);
        var point=new PerformancePoint{Scope=key,At=scene.End,Target=scene.Target,Factor=scene.Factor,
            Windows=RateWindows.Read(preview),
            Base=chart.Real,Output=scene.BatchFps,Tail=chart.Tail,Hit=scene.HitRate,Pressure=scene.Pressure};
        return point.Valid()?point:null;
    }
    internal static PerformancePoint LongshotPoint(RendererFG.Status s,int pid,long birth,DateTime now,
        string build,string profile,Hardware gpu,DisplayTarget display){
        string key=TrialOutput.Key(gpu,display);
        if(key==null||String.IsNullOrEmpty(build)||String.IsNullOrEmpty(profile))return null;
        var reading=new RendererFG.CounterReading(s,pid,birth,now);
        if(!reading.Comparable)return null;
        DateTime sampled=reading.Sampled;
        var point=new PerformancePoint{Counter=true,Scope=TrialOutput.Digest("longshot-summary-v1",
            key,build,profile,s.mode,s.followGame.ToString()),At=sampled,Target=display.Target,Factor=s.appliedMultiplier,
            Base=s.realFpsMilli/1000.0,Output=s.dlssFpsMilli/1000.0,Tail=0,Hit=-1};
        return point.Valid()?point:null;
    }
    internal bool Valid(){
        return PerformanceRun.Id(Scope)&&Factor>=2&&Factor<=6&&Target>=30&&Target<=600&&
            Base>0&&Base<=2000&&Output>0&&Output<=2000&&
            SessionSource.For(Counter).AcceptsTail(Tail)&&!SessionSource.For(Counter).Conflict(Base,Output,Factor)&&
            (Counter?Hit==-1&&Pressure==TimingPressure.Unknown:Hit>=0&&Hit<=100);
    }
}

// The existing journal bit selects how to interpret an observation, never
// whether a generator ran. Both sources report software-side rates only.
// A verified contradiction can invalidate a comparison. Missing, pending,
// stale and unsupported reports supply no such evidence.
enum SourceDispute { None, AppliedCount, RateLimit, Multipliers, OtherGenerator }

enum SessionQuality { Invalid, Conflict, Changed, Collecting, Ready }

sealed class SessionSource {
    static readonly SessionSource Counters=new SessionSource(5,"renderer counters",
        "Renderer counters may include menus. Display output and generated FPS are unknown.");
    static readonly SessionSource Windows=new SessionSource(30,"frame timing windows",
        "¹ Mean of presentation medians. Historical windows may differ. Display output and generated FPS are unknown.");
    internal static SessionSource For(bool counter){return counter?Counters:Windows;}
    internal readonly int Spacing;
    internal readonly string Label,Limits;
    SessionSource(int seconds,string label,string limits){Spacing=seconds;Label=label;Limits=limits;}

    internal bool Owns(SourceDispute issue){
        return this==Counters?issue==SourceDispute.AppliedCount||issue==SourceDispute.RateLimit:
            issue==SourceDispute.Multipliers||issue==SourceDispute.OtherGenerator;
    }
    internal static string Explain(SourceDispute issue){
        switch(issue){
        case SourceDispute.AppliedCount:return "Applied and presented frame counts disagree. Check the multiplier and repeat in a new launch.";
        case SourceDispute.RateLimit:return "Renderer rates exceed the applied multiplier. Repeat in a new launch with one generator.";
        case SourceDispute.Multipliers:return "The timing window and active multiplier disagree. Keep one multiplier through the next launch.";
        case SourceDispute.OtherGenerator:return "Smooth Motion and Encore both reported active. Check that only one generator is enabled before relaunching.";
        default:return null;
        }
    }
    internal bool AcceptsTail(double ms){return this==Counters?ms==0:ms>0&&ms<=2000;}
    internal bool Conflict(double game,double output,int factor){
        // Window medians are not the renderer's paired counters. Applying a
        // multiplier test to those different statistics would be misleading.
        return this==Counters&&!RendererFG.Status.Plausible(game,output,factor);
    }
}

sealed class PerformanceRun {
    internal string GameKey,Launch,Scope;
    // Kept in memory only. The historical scope digest cannot be split
    // into a game build and a renderer configuration after restart.
    internal string ObservedBuild {get;private set;}
    internal DateTime Started,First,Last;
    internal int Count,Target,Factor;
    int gpu,sim,both;
    internal bool Counter,Mixed;
    internal SourceDispute Dispute;
    // The 18-field journal predates aligned clocks. Never infer alignment from a saved average.
    internal RateWindows Windows {get;private set;}
    internal string RateLimits {get{return Counter?Source.Limits:
        "¹ Mean of presentation medians. "+Windows.History+" Display output and generated FPS are unknown.";}}
    internal double Base,Output,Tail,Hit;
    internal static bool Id(string id){
        return id!=null&&id.Length==64&&Regex.IsMatch(id,@"\A[0-9A-F]{64}\z");
    }
    internal static string LaunchId(PlaySession game){
        return TrialOutput.Digest("play-launch",game.Key,game.Run);
    }
    internal static PerformanceRun Create(PlaySession session,PerformancePoint point){
        return new PerformanceRun{GameKey=session.Key,Launch=LaunchId(session),Started=session.Started,
            First=point.At,Scope=Context(session,point),Target=point.Target,Factor=point.Factor,Counter=point.Counter};
    }
    static string Context(PlaySession s,PerformancePoint point){
        return TrialOutput.Digest("play-context",s.Build,point.Scope);
    }
    // One cumulative mean for all accepted observations. Repeated heartbeats
    // and overlapping 30 s windows cannot count as additional evidence.
    internal bool Add(PlaySession session,PerformancePoint p){
        if(p.At<=Last)return false;
        if(p.Counter!=Counter||p.Target!=Target||p.Factor!=Factor||Context(session,p)!=Scope){
            if(Mixed)return false;
            Mixed=true;return true;
        }
        if(Mixed||Count>=100000||Count>0&&p.At-Last<TimeSpan.FromSeconds(Source.Spacing))return false;
        if(!Counter&&Id(session.Build))ObservedBuild=session.Build;
        if(!Counter)Windows=Count==0?p.Windows:Windows.Include(p.Windows);
        Last=p.At;Count++;
        switch(p.Pressure){
            case TimingPressure.Gpu:gpu++;break;
            case TimingPressure.Simulation:sim++;break;
            case TimingPressure.Both:both++;break;
        }
        Base+=(p.Base-Base)/Count;
        Output+=(p.Output-Output)/Count;
        Tail+=(p.Tail-Tail)/Count;
        double hit=Counter?(p.Output>=Target?100:0):p.Hit;
        Hit+=(hit-Hit)/Count;
        return true;
    }
    const int MinimumSamples=3,MinimumSpan=60;
    internal SessionSource Source {get{return SessionSource.For(Counter);}}
    internal bool ValidSummary(){
        return Started.Year>=2000&&First>=Started&&Last>=First&&Last.Year<=9900&&Count>=1&&Count<=100000&&
            (Last-First).TotalSeconds>=(Count-1)*Source.Spacing&&
            Target>=30&&Target<=600&&Factor>=2&&Factor<=6&&
            gpu>=0&&sim>=0&&both>=0&&(long)gpu+sim+both<=(Counter?0:Count)&&
            Base>0&&Base<=2000&&Output>0&&Output<=2000&&Hit>=0&&Hit<=100&&Source.AcceptsTail(Tail);
    }
    internal SessionQuality Quality(DateTime now){
        if(Last>now||!ValidSummary())return SessionQuality.Invalid;
        if(Dispute!=SourceDispute.None||Source.Conflict(Base,Output,Factor))return SessionQuality.Conflict;
        if(Mixed)return SessionQuality.Changed;
        if(Count<MinimumSamples||(Last-First).TotalSeconds<MinimumSpan)return SessionQuality.Collecting;
        return SessionQuality.Ready;
    }
    internal bool Eligible {get{return Quality(DateTime.UtcNow)==SessionQuality.Ready;}}
    internal string Progress {
        get{
            int span=(int)Math.Min(MinimumSpan,Math.Max(0,(Last-First).TotalSeconds));
            string samples=Count<MinimumSamples?Count+" of "+MinimumSamples+" samples":Count+" samples";
            return samples+"   ·   Sample span "+span+" of "+MinimumSpan+" s";
        }
    }
    internal bool Matches(PerformanceRun earlier){
        return earlier!=null&&earlier.Last<Started&&Launch!=earlier.Launch&&
            Id(GameKey)&&Id(Scope)&&Id(Launch)&&Id(earlier.Launch)&&Counter==(GameKey==PlayShelf.LongshotKey)&&
            (ObservedBuild==null||earlier.ObservedBuild==null||ObservedBuild==earlier.ObservedBuild)&&Eligible&&earlier.Eligible&&
            GameKey==earlier.GameKey&&Scope==earlier.Scope&&Counter==earlier.Counter&&
            Factor==earlier.Factor&&Target==earlier.Target;
    }
    internal string Coverage {get{return Count+(Counter?" counter reading":" focused window")+(Count==1?"":"s");}}
    internal string PressureHint(bool suggest=true){
        int most=Math.Max(gpu,Math.Max(sim,both));
        if(!Eligible||Counter||most<3||most<=Count/2)return "";
        string budget=(1000.0*Factor/Target).ToString("F1")+" ms";
        string prefix=most+" of "+Count+" windows   ·   "+budget+" base frame budget   ·   ";
        if(most==gpu)return prefix+"Likely GPU limit."+(suggest?" Try lowering effects one step in the same scene.":"");
        if(most==sim)return prefix+"Simulation pressure."+(suggest?" Check crowd or simulation detail before reducing resolution.":"");
        return prefix+"GPU and simulation both over budget."+(suggest?" Compare one change at a time.":"");
    }
    internal string ConflictAdvice {get{return SessionSource.Explain(Dispute)??"Counter rates disagree with the multiplier. Excluded from comparisons. Record another run.";}}
    internal string Hint(PerformanceRun previous){
        switch(Quality(DateTime.UtcNow)){
            case SessionQuality.Invalid:
                return "Invalid or future readings. Check the clock and collect new samples.";
            case SessionQuality.Conflict:
                return ConflictAdvice;
            case SessionQuality.Changed:
                return "Setup changed or readings disagreed. Repeat with one unchanged setup to measure this game.";
            case SessionQuality.Collecting:
                return Progress+". Session rates need three readings spanning at least one minute.";
        }
        if(!Matches(previous))return "Baseline recorded. Play again with the same setup to compare.";
        return Relative(Output,previous.Output)+(Counter?" renderer":" presented")+"   ·   "+
            Relative(Base,previous.Base)+" game   ·   "+Advice(previous);
    }
    static string Relative(double value,double older){
        double delta=100*(value/older-1);
        return Math.Abs(delta)>99999?"Large change in":delta.ToString("+0.0;-0.0;0.0")+"%";
    }
    static string RateDrop(string label,double before,double after){
        double lost=before-after;
        return label+" down "+(lost<0.1?"<0.1":lost.ToString("F1",Invariant))+" FPS";
    }
    internal string Advice(PerformanceRun previous){
        if(!Matches(previous))return "Choose an earlier complete launch with the same setup.";
        if(!Counter&&Tail>=previous.Tail*1.20&&Tail-previous.Tail>=2)
            return "Slower worst frames. Mean P99 rose by "+(Tail-previous.Tail).ToString("F1",Invariant)+" ms. Repeat the same scene and check for hitches.";
        bool game=Base<=previous.Base*0.9,other=Output<=previous.Output*0.9;
        if(game||other){
            string detail=game?RateDrop("Game",previous.Base,Base):"";
            if(other){
                string source=Counter?"Renderer":"Presentation";
                detail+=(game?", ":"")+RateDrop(game?source.ToLowerInvariant():source,previous.Output,Output);
            }
            string action=Counter?"Compare gameplay outside menus.":game?"Repeat the same scene before changing settings.":"Repeat with the same cap and check frame pacing.";
            return "Lower rate. "+detail+". "+action;
        }
        if(Hit<previous.Hit-15)
            return "Hit rate fell "+(previous.Hit-Hit).ToString("F0",Invariant)+" points. "+
                (Counter?"Compare gameplay outside menus at the same target.":"Check the cap and frame pacing in the same scene.");
        return "Compare similar scenes before attributing a change to settings.";
    }
    static readonly CultureInfo Invariant=CultureInfo.InvariantCulture;
    internal string Row(){
        return String.Join(" ",GameKey,Launch,Scope,Started.Ticks.ToString(Invariant),Last.Ticks.ToString(Invariant),
            Count.ToString(Invariant),Target.ToString(Invariant),Factor.ToString(Invariant),Counter?"1":"0",Mixed?"1":"0",
            Base.ToString("R",Invariant),Output.ToString("R",Invariant),Tail.ToString("R",Invariant),Hit.ToString("R",Invariant),First.Ticks.ToString(Invariant),
            gpu.ToString(Invariant),sim.ToString(Invariant),both.ToString(Invariant));
    }
    internal static PerformanceRun Parse(string text){
        string[] v=text.Split(' ');
        if(v.Length!=18||!Id(v[0])||!Id(v[1])||!Id(v[2])||v.Skip(8).Take(2).Any(x=>x!="0"&&x!="1"))
            throw new IOException("Invalid performance entry.");
        var r=new PerformanceRun{GameKey=v[0],Launch=v[1],Scope=v[2],
            Started=new DateTime(long.Parse(v[3],Invariant),DateTimeKind.Utc),Last=new DateTime(long.Parse(v[4],Invariant),DateTimeKind.Utc),
            Count=int.Parse(v[5],Invariant),Target=int.Parse(v[6],Invariant),Factor=int.Parse(v[7],Invariant),
            Counter=v[8]=="1",Mixed=v[9]=="1",Base=double.Parse(v[10],Invariant),Output=double.Parse(v[11],Invariant),
            Tail=double.Parse(v[12],Invariant),Hit=double.Parse(v[13],Invariant),First=new DateTime(long.Parse(v[14],Invariant),DateTimeKind.Utc),
            gpu=int.Parse(v[15],Invariant),sim=int.Parse(v[16],Invariant),both=int.Parse(v[17],Invariant)};
        if(!r.ValidSummary()||r.Counter!=(r.GameKey==PlayShelf.LongshotKey)||text!=r.Row())throw new IOException("Invalid performance values.");
        return r;
    }
}

// A comparison authorizes observation only. Never derive generated frames from
// different counters, even when the sampling windows happen to align.
sealed class SessionComparison {
    internal sealed class Metric {
        internal readonly string Name,Before,After,Delta;
        internal Metric(string name,double before,double after,string units,string changeUnits=null){
            var ci=CultureInfo.InvariantCulture;
            Name=name;
            Before=before.ToString("F1",ci)+units;
            After=after.ToString("F1",ci)+units;
            Delta=(after-before).ToString("+0.0;-0.0;0.0",ci)+(changeUnits??units);
        }
    }
    readonly Func<bool> current;
    internal bool Current { get { return current(); } }
    internal readonly string Context,Baseline,Selected,Limits,Next;
    internal readonly Metric[] Metrics;
    static string Coverage(PerformanceRun r){
        return r.Coverage+" over "+Math.Floor((r.Last-r.First).TotalSeconds).ToString(CultureInfo.InvariantCulture)+" s";
    }
    internal SessionComparison(PerformanceRun a,PerformanceRun b,Func<bool> check){
        current=check;
        Context=b.Source.Label+"   ·   "+b.Target+" FPS target   ·   "+b.Factor+"× setting";
        Baseline=Coverage(a);Selected=Coverage(b);
        var metrics=new List<Metric>{
            new Metric("Game mean",a.Base,b.Base," FPS"),
            new Metric(b.Counter?"Renderer mean":"Presentation¹",a.Output,b.Output," FPS")
        };
        if(!b.Counter)metrics.Add(new Metric("Mean P99",a.Tail,b.Tail," ms"));
        metrics.Add(new Metric(b.Counter?"At target":"Mean hit rate",a.Hit,b.Hit,"%"," pts"));
        Metrics=metrics.ToArray();
        Next=b.Advice(a);
        Limits=(b.Counter?"Renderer counters can include menus. At target counts readings at or above the goal.":
            "¹ Mean of presentation medians. Lower P99 is better. Compare each rate separately.\n"+
            "Baseline · "+a.Windows.History+"\nSelected · "+b.Windows.History)+
            "\nGenerated FPS, display output and latency are unknown.";
    }
}

sealed class PerformanceJournal {
    const int Limit=64;
    readonly List<PerformanceRun> rows=new List<PerformanceRun>();
    internal IEnumerable<PerformanceRun> Runs {get{return rows.OrderByDescending(x=>x.Started);}}
    internal int Revision;
    internal bool Add(PlaySession session,DateTime now){
        var p=session==null?null:session.Point;
        if(session!=null&&session.Dispute!=SourceDispute.None){
            var disputed=ForLaunch(session);
            if(session.ValidProcess&&disputed!=null&&!disputed.Mixed&&disputed.Counter==session.IsLongshot&&
                (disputed.ObservedBuild==null||disputed.ObservedBuild==session.Build)&&
                disputed.Source.Owns(session.Dispute)&&session.DisputedAt>=disputed.Last&&
                session.DisputedAt<=now&&now-session.DisputedAt<=TimeSpan.FromSeconds(12)){
                // Persist the existing mixed flag so older versions also exclude
                // the run. The more specific explanation is local to this process.
                disputed.Dispute=session.Dispute;
                disputed.Mixed=true;
                Revision++;
                return true;
            }
            if(!session.ChangedProfile)return false;
        }
        if(session!=null&&session.ChangedProfile){
            var launch=PerformanceRun.LaunchId(session);
            var previous=rows.FirstOrDefault(x=>x.Launch==launch);
            if(previous!=null&&!previous.Mixed){previous.Mixed=true;Revision++;return true;}
            return false;
        }
        if(p==null||!p.Valid()||!PerformanceRun.Id(session.Key)||String.IsNullOrWhiteSpace(session.Run)||
            session.IsLongshot!=p.Counter||!p.Counter&&!PerformanceRun.Id(session.Build)||
            p.At<session.Started||p.At>now.AddSeconds(2)||now-p.At>TimeSpan.FromSeconds(12))return false;
        var id=PerformanceRun.LaunchId(session);
        var row=rows.FirstOrDefault(x=>x.Launch==id);
        if(row==null){
            row=PerformanceRun.Create(session,p);
            if(rows.Count>=Limit)rows.Remove(Runs.Last());
            rows.Add(row);
        }
        if(row.Started!=session.Started||!row.Add(session,p))return false;
        Revision++;return true;
    }
    internal bool Contains(PerformanceRun run){return run!=null&&rows.Contains(run);}
    internal bool HasSessions(string key){return key!=null&&rows.Any(r=>r.GameKey==key);}
    // Keep a preview pinned to the actual reading, including details absent from v1 storage.
    internal Func<DateTime,bool> EvidenceCheck(PerformanceRun run,DateTime at){
        if(run==null||!rows.Contains(run))return now=>false;
        var raw=run.Row();
        var alignment=run.Windows.Same;
        var build=run.ObservedBuild;
        var quality=run.Quality(at);
        return now=>rows.Contains(run)&&run.Quality(now)==quality&&run.Windows.Same==alignment&&
            run.ObservedBuild==build&&run.Row()==raw;
    }
    internal PerformanceRun Previous(PerformanceRun current){return Runs.FirstOrDefault(current.Matches);}
    internal PerformanceRun[] Baselines(PerformanceRun selected){
        return selected!=null&&rows.Contains(selected)?Runs.Where(selected.Matches).ToArray():new PerformanceRun[0];
    }
    internal SessionComparison CompareRuns(PerformanceRun selected,PerformanceRun earlier){
        if(selected==null||!rows.Contains(selected)||!rows.Contains(earlier)||!selected.Matches(earlier))return null;
        var stamp=DateTime.UtcNow;
        var baseline=EvidenceCheck(earlier,stamp);
        var current=EvidenceCheck(selected,stamp);
        return new SessionComparison(earlier,selected,()=>{
            var now=DateTime.UtcNow;
            return baseline(now)&&current(now)&&selected.Matches(earlier);
        });
    }
    internal PerformanceRun ForLaunch(PlaySession session){
        string id=PerformanceRun.LaunchId(session);
        return rows.FirstOrDefault(x=>x.Launch==id&&x.Started==session.Started&&x.GameKey==session.Key);
    }
    // Explain only differences the archive can establish. A scope hash
    // cannot tell us which individual setting or driver changed.
    internal string ComparisonHint(PerformanceRun current,PerformanceRun match,bool guide=true){
        if(!current.Eligible||current.Matches(match))return current.Hint(match);
        var earlier=Runs.Where(x=>x.GameKey==current.GameKey&&x.Started<current.Started&&x.Launch!=current.Launch).ToArray();
        if(earlier.Length==0)return guide?current.Hint(null):"No earlier session for this installation.";
        var reference=earlier.FirstOrDefault(x=>x.Eligible&&x.Last<current.Started);
        if(reference==null){
            if(earlier.All(x=>x.Last>=current.Started))return "Earlier readings overlap this launch. Compare separate launches.";
            return "Baseline recorded. Earlier sessions were too short or changed setup. Repeat this setup to compare.";
        }
        string difference=reference.Counter!=current.Counter?"a different measurement source":
            reference.Target!=current.Target?"a "+reference.Target+" FPS target":
            reference.Factor!=current.Factor?"a "+reference.Factor+"× multiplier":
            "a different build, graphics profile, driver or display setup";
        return "Baseline recorded. The last complete session used "+difference+".";
    }
    internal void Clear(){rows.Clear();Revision++;}
    internal void Detach(){
        Clear();
        original=null;identity=default(Compare.FileId);
        Persistent=false;Recovered=false;
    }
    const string Header="FrameDeck performance summaries 1";
    internal bool Persistent {get;private set;}
    string original;
    static string FileFor(string home){return Path.Combine(home,"performance-v1.txt");}
    static readonly Encoding Utf=new UTF8Encoding(false,true);
    static string Read(string home,FileStream stream){
        Compare.FileId unused;
        return Read(home,stream,out unused);
    }
    static string Read(string home,FileStream stream,out Compare.FileId info){
        Game.CheckPath(home);
        info=default(Compare.FileId);
        if(!SteamInstall.Regular(FileFor(home))||stream.Length>2*Page+Pending.Length+2*DigestLength||
           !Compare.GetFileInformationByHandle(stream.SafeFileHandle,out info)||info.links!=1)
            throw new IOException("Unsafe performance history.");
        stream.Position=0;
        var bytes=new byte[(int)stream.Length];
        for(int i=0;i<bytes.Length;){
            int n=stream.Read(bytes,i,bytes.Length-i);
            if(n==0)throw new IOException("Incomplete performance history.");
            i+=n;
        }
        return Utf.GetString(bytes);
    }
    const int Page=32768;
    const string Pending="\nFrameDeck pending summaries 1\n";
    const int DigestLength=64;
    Compare.FileId identity;
    internal bool Recovered {get;private set;}
    static string Digest(string text){
        using(var hash=System.Security.Cryptography.SHA256.Create())
            return BitConverter.ToString(hash.ComputeHash(Utf.GetBytes(text))).Replace("-","");
    }
    // Only canonical ASCII v1 summaries may be staged. The marker is a
    // corruption check, not authentication or evidence of edit history.
    static string Padded(string text){
        if(text.Length>Page||text.Any(c=>c==0||c>127))throw new IOException("Invalid session summary.");
        return text.PadRight(Page,'\0');
    }
    static string PendingText(string raw){
        if(raw.Length<=Page)return raw;
        int offset=Page+Pending.Length;
        if(raw.Length<=offset+2*DigestLength||String.CompareOrdinal(raw,Page,Pending,0,Pending.Length)!=0)
            throw new IOException("Incomplete session update.");
        string before=raw.Substring(offset,DigestLength);
        string seal=raw.Substring(offset+DigestLength,DigestLength);
        string next=raw.Substring(offset+2*DigestLength);
        string primary=raw.Substring(0,Page);
        if(!next.StartsWith(Header+"\n",StringComparison.Ordinal)||seal!=Digest(before+next)||
           (primary!=Padded(next)&&Digest(primary)!=before))
            throw new IOException("Session update differs from the recorded save.");
        return next;
    }
#if FRAMEDECK_TEST
    internal Action<int> Interruption;
#endif
    void Boundary(int stage){
#if FRAMEDECK_TEST
        if(Interruption!=null)Interruption(stage);
#endif
    }
    static void WriteAt(FileStream stream,int offset,string text){
        var bytes=Utf.GetBytes(text);
        stream.Position=offset;
        stream.Write(bytes,0,bytes.Length);
        stream.Flush(true);
    }
    void FinishPage(FileStream stream,string home,string next){
        WriteAt(stream,0,Padded(next));
        Boundary(2);
        string written=Read(home,stream);
        if(PendingText(written)!=next||!written.StartsWith(Padded(next),StringComparison.Ordinal))throw new IOException("Session update verification failed.");
        stream.SetLength(next.Length);
        stream.Flush(true);
        Boundary(3);
        if(Read(home,stream)!=next)throw new IOException("Saved session verification failed.");
    }
    void Commit(FileStream stream,string home,string text){
        if(text.Length>Page||Utf.GetByteCount(text)!=text.Length)throw new IOException("Session summary exceeds its format.");
        // Complete a validated prior operation before starting a newer one.
        // The same exclusive handle protects the check, commit and readback.
        string current=PendingText(original??Off);
        if(original!=null&&original.Length>Page){
            FinishPage(stream,home,current);
            if(text==current)return;
        }
        string before=Digest(Padded(current));
        WriteAt(stream,Page,Pending+before+Digest(before+text)+text);
        Boundary(1);
        if(PendingText(Read(home,stream))!=text)throw new IOException("Staged session verification failed.");
        FinishPage(stream,home,text);
    }
    internal void Load(string home,bool allowSaved=true){
        string path=FileFor(home);
        if(!Present(path))return;
        Game.CheckPath(home);
        if(!SteamInstall.Regular(path))throw new IOException("Unsafe performance history.");
        string raw;Compare.FileId observed;
        using(var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))raw=Read(home,input,out observed);
        bool enabled;
        var parsed=ParseSnapshot(PendingText(raw),allowSaved,out enabled);
        rows.Clear();rows.AddRange(parsed);original=raw;identity=observed;Recovered=raw.Length>Page;Persistent=enabled;Revision++;
    }
    static List<PerformanceRun> ParseSnapshot(string text,bool allowSaved,out bool enabled){
        if(!text.EndsWith("\nend",StringComparison.Ordinal))throw new IOException("Incomplete performance history.");
        string[] lines=text.Substring(0,text.Length-4).Split('\n');
        if(lines.Length>Limit+1||lines[0]!=Header&&lines[0]!=Header+" off"||
           lines[0]!=Header&&lines.Length!=1)throw new IOException("Unknown performance history.");
        if(!allowSaved&&lines[0]!=Header+" off")throw new IOException("Previous retention could not be confirmed off.");
        var parsed=lines.Skip(1).Select(PerformanceRun.Parse).ToList();
        if(parsed.Select(x=>x.Launch).Distinct().Count()!=parsed.Count)throw new IOException("Duplicate launch.");
        enabled=lines[0]==Header;
        return parsed;
    }
    const string Off=Header+" off\nend";
    static bool Present(string path){
        try{File.GetAttributes(path);return true;}
        catch(FileNotFoundException){return false;}
        catch(DirectoryNotFoundException){return false;}
    }
    void Erase(FileStream stream){
        // Discard both pages first. An interrupted erase must never leave an
        // off header in front of recoverable private rows.
        stream.SetLength(0);stream.Flush(true);
        Boundary(6);
        WriteAt(stream,0,Off);
        Boundary(7);
    }

    // No rows are loaded into the live journal during review. Keep only a
    // fingerprint until confirmation and take fresh handles for the commit.
    internal sealed class Cleanup {
        readonly PerformanceJournal owner;
        readonly string home,seal;
        readonly Compare.FileId file;
        readonly int revision;
        readonly bool empty;
        Compare.FileId shelfFile;
        byte[] shelfSeal;
        int shelfChanges;
        bool used;
        internal readonly string Description;

        internal Cleanup(PerformanceJournal journal,string folder,Compare.FileId observed,string raw,int count){
            owner=journal;revision=journal.Revision;home=folder;file=observed;seal=Digest(raw);
            empty=raw.Length==0;
            Description=empty?
                "The local session file is empty. Reset it to saving off? No summaries will be written.":
                "Remembering games is off. The last complete snapshot contains "+count+
                (count==1?" summary.":" summaries.")+
                " Erase the session file contents, including any recovery data? This cannot be undone.";
            if(!empty)using(var held=GuardShelf(true)){}
        }
        FileStream GuardShelf(bool preview){
            string path=PlayShelf.Location(home);
            Game.CheckPath(home);
            if(!SteamInstall.Regular(path))throw Changed();
            var held=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
            try{
                Compare.FileId current;
                if(held.Length>16384||!Compare.GetFileInformationByHandle(held.SafeFileHandle,out current)||
                   current.links!=1||PlayShelf.Load(home).Remember)throw Changed();
                byte[] stamp;
                using(var sha=System.Security.Cryptography.SHA256.Create())stamp=sha.ComputeHash(held);
                if(preview){shelfFile=current;shelfSeal=stamp;shelfChanges=PlayShelf.Changes;}
                else if(!current.Same(shelfFile)||current.written!=shelfFile.written||
                    shelfChanges!=PlayShelf.Changes||!stamp.SequenceEqual(shelfSeal))throw Changed();
                return held;
            }catch{held.Dispose();throw;}
        }
        static IOException Changed(){
            return new IOException("History or the remembering preference changed. Review the local file again.");
        }
        internal void Confirm(){
            if(used||revision!=owner.Revision)throw Changed();
            used=true;
            string path=FileFor(home);
            Game.CheckPath(home);
            if(!SteamInstall.Regular(path))throw Changed();
            using(var preference=empty?null:GuardShelf(false))
            using(var stream=new FileStream(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
                Compare.FileId actual;
                string raw=Read(home,stream,out actual);
                if(!file.Same(actual)||seal!=Digest(raw))throw Changed();
                owner.Erase(stream);
                if(Read(home,stream,out actual)!=Off||!actual.Same(file))throw Changed();
                owner.identity=actual;
                owner.original=Off;owner.Persistent=false;owner.Recovered=false;
                if(!empty)owner.Clear();
            }
        }
    }
    internal Cleanup ReviewCleanup(string home,bool remembering){
        string path=FileFor(home);
        if(!Present(path))return null;
        Game.CheckPath(home);
        if(!SteamInstall.Regular(path))throw new IOException("Cannot verify the session file.");
        Compare.FileId observed;
        string raw;
        using(var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))raw=Read(home,input,out observed);
        if(original!=null&&(raw!=original||!identity.Same(observed)))
            throw new IOException("History changed outside FrameDeck. Check the local file before restarting.");
        if(raw==Off)return null;
        if(raw.Length==0)return new Cleanup(this,home,observed,raw,0);
        if(remembering)throw new IOException("Restart FrameDeck to verify the saved history before changing it.");
        bool enabled;
        var checkedRows=ParseSnapshot(PendingText(raw),true,out enabled);
        if(!enabled)throw new IOException("Unexpected session recovery record.");
        return new Cleanup(this,home,observed,raw,checkedRows.Count);
    }
    // Reload never writes the file. Publish the parsed snapshot only while the same file
    // is open for reading and the caller holds the reviewed Play preferences.
    internal sealed class Reload {
        readonly PerformanceJournal owner;
        readonly int revision;
        readonly string home,raw;
        readonly Compare.FileId identity;
        readonly bool enabled;
        readonly List<PerformanceRun> loaded;
        bool used;
        internal readonly string Description;
        internal Reload(PerformanceJournal journal,string folder,string contents,Compare.FileId observed,bool remembering){
            owner=journal;revision=journal.Revision;home=folder;raw=contents;identity=observed;
            loaded=ParseSnapshot(PendingText(raw),remembering,out enabled);
            var saved=new HashSet<string>(loaded.Select(x=>x.Row()));
            int unsaved=owner.rows.Count(x=>!saved.Contains(x.Row()));
            Description=(enabled?"Reload "+loaded.Count+(loaded.Count==1?" saved summary":" saved summaries")+
                " and resume local saving?":"Reload the file with saving off?")+
                (contents.Length>Page?" The file has a complete recovery record.":"")+
                "\n\nThis replaces the current session list. "+
                (unsaved==0?"All current summaries are in the file.":unsaved+(unsaved==1?" local summary differs or is absent and will be lost.":
                " local summaries differ or are absent and will be lost."))+
                "\n\nReloading leaves the file, recent games and pins unchanged.";
        }
        internal void Confirm(){
            if(used||owner.Revision!=revision)throw new IOException("Sessions changed. Review again.");
            used=true;
            Game.CheckPath(home);
            var file=FileFor(home);
            if(!SteamInstall.Regular(file))throw new IOException("History file unavailable.");
            using(var input=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read)){
                Compare.FileId current;
                if(Read(home,input,out current)!=raw||!current.Same(identity)||current.written!=identity.written)
                    throw new IOException("The reviewed file changed.");
                owner.rows.Clear();owner.rows.AddRange(loaded);
                owner.original=raw;owner.identity=current;
                owner.Persistent=enabled;owner.Recovered=raw.Length>Page;
                owner.Revision++;
            }
        }
    }
    internal Reload ReviewReload(string home,bool remembering){
        var path=FileFor(home);
        if(!Present(path))return null;
        Game.CheckPath(home);
        if(!SteamInstall.Regular(path))throw new IOException("History file unavailable.");
        Compare.FileId observed;
        string raw;
        using(var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))raw=Read(home,input,out observed);
        if(raw.Length==0||!remembering&&raw!=Off)return null;
        return new Reload(this,home,raw,observed,remembering);
    }
    // A separate opt-in file keeps the original pin list readable by older
    // builds. Default and disabled sessions never create a performance file.
    internal void Save(string home,bool enabled){
        if(!enabled&&!Persistent)return;
        string text=(enabled?String.Join("\n",new[]{Header}.Concat(Runs.Select(x=>x.Row()))):Header+" off")+"\nend";
        if(text==original)return;
        Directory.CreateDirectory(home);Game.CheckPath(home);
        string path=FileFor(home);
        if(original!=null&&!SteamInstall.Regular(path))throw new IOException("Performance history moved or unavailable.");
        // Compare, update and verify through the same exclusive handle.
        // A first save starts from a durable empty, disabled v1 record.
        using(var stream=new FileStream(path,original==null?FileMode.CreateNew:FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
            Compare.FileId found;
            if(Read(home,stream,out found)!=(original??"")||original!=null&&!identity.Same(found))
                throw new IOException("Session history changed. Restart before saving again.");
            if(enabled){
                if(original==null){
                    Boundary(4);
                    WriteAt(stream,0,Off);
                    Boundary(5);
                    if(Read(home,stream)!=Off)throw new IOException("Could not initialize the session file.");
                }
                Commit(stream,home,text);
            }else Erase(stream);
            if(Read(home,stream,out identity)!=text)throw new IOException("Incomplete performance save.");
        }
        original=text;Persistent=enabled;Recovered=false;
        if(!enabled)Clear();
    }
}
