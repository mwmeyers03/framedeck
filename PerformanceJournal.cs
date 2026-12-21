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
            Base=chart.Real,Output=scene.BatchFps,Tail=chart.Tail,Hit=scene.HitRate,Pressure=scene.Pressure};
        return point.Valid()?point:null;
    }
    internal static PerformancePoint LongshotPoint(RendererFG.Status s,int pid,long birth,DateTime now,
        string build,string profile,Hardware gpu,DisplayTarget display){
        string key=TrialOutput.Key(gpu,display);
        if(key==null||String.IsNullOrEmpty(build)||String.IsNullOrEmpty(profile)||s==null||pid<=0||birth<=0||
           s.pid!=pid||!s.Measured||s.requestRevision<=0||!s.requestRevision.HasValue)return null;
        DateTime sampled;
        if(!RendererFG.SampleTime(s,birth,now,out sampled))return null;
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

    internal bool AcceptsTail(double ms){return this==Counters?ms==0:ms>0&&ms<=2000;}
    internal bool Conflict(double game,double output,int factor){
        // Window medians are not the renderer's paired counters. Applying a
        // multiplier test to those different statistics would be misleading.
        return this==Counters&&!RendererFG.Status.Plausible(game,output,factor);
    }
}

sealed class PerformanceRun {
    internal string GameKey,Launch,Scope;
    internal DateTime Started,First,Last;
    internal int Count,Target,Factor;
    int gpu,sim,both;
    internal bool Counter,Mixed;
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
        if(Source.Conflict(Base,Output,Factor))return SessionQuality.Conflict;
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
        return earlier!=null&&Eligible&&earlier.Eligible&&earlier.Last<Started&&Launch!=earlier.Launch&&
            GameKey==earlier.GameKey&&Scope==earlier.Scope&&Counter==earlier.Counter&&
            Factor==earlier.Factor&&Target==earlier.Target;
    }
    internal string Coverage {get{return Count+(Counter?" counter reading":" focused window")+(Count==1?"":"s");}}
    internal string PressureHint(){
        int most=Math.Max(gpu,Math.Max(sim,both));
        if(!Eligible||Counter||most<3||most<=Count/2)return "";
        string budget=(1000.0*Factor/Target).ToString("F1")+" ms";
        string prefix=most+" of "+Count+" windows   ·   "+budget+" base frame budget   ·   ";
        if(most==gpu)return prefix+"Likely GPU limit. Try lowering effects one step in the same scene.";
        if(most==sim)return prefix+"Simulation pressure. Check crowd or simulation detail before reducing resolution.";
        return prefix+"GPU and simulation both over budget. Compare one change at a time.";
    }
    internal string Hint(PerformanceRun previous){
        switch(Quality(DateTime.UtcNow)){
            case SessionQuality.Invalid:
                return "Invalid or future readings. Check the clock and collect new samples.";
            case SessionQuality.Conflict:
                return "Counter rates disagree with the multiplier. Excluded from comparisons. Record another run.";
            case SessionQuality.Changed:
                return "Profile or display changed. Repeat with one unchanged setup to measure this game.";
            case SessionQuality.Collecting:
                return Progress+". Session rates need three readings spanning at least one minute.";
        }
        if(!Matches(previous))return "Baseline recorded. Play again with the same setup to compare.";
        double rate=100*(Output/previous.Output-1),real=100*(Base/previous.Base-1);
        string changes=rate.ToString("+0.0;-0.0;0.0")+"% output   ·   "+real.ToString("+0.0;-0.0;0.0")+"% base";
        string message=!Counter&&Tail>=previous.Tail*1.20&&Tail-previous.Tail>=2?
            "Slower worst frames. P99 rose by "+(Tail-previous.Tail).ToString("F1")+" ms. Check for hitches.":
            Output<=previous.Output*0.9||Base<=previous.Base*0.9?"Lower rate. Repeat the same scene before changing settings.":
            Hit<previous.Hit-15?"Hit rate fell "+(previous.Hit-Hit).ToString("F0")+" points. Check the cap and frame pacing.":
            "Compare similar scenes before attributing a change to settings.";
        return changes+"   ·   "+message;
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

sealed class PerformanceJournal {
    const int Limit=64;
    readonly List<PerformanceRun> rows=new List<PerformanceRun>();
    internal IEnumerable<PerformanceRun> Runs {get{return rows.OrderByDescending(x=>x.Started);}}
    internal int Revision;
    internal bool Add(PlaySession session,DateTime now){
        var p=session==null?null:session.Point;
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
    internal PerformanceRun Previous(PerformanceRun current){return Runs.FirstOrDefault(current.Matches);}
    internal PerformanceRun ForLaunch(PlaySession session){
        string id=PerformanceRun.LaunchId(session);
        return rows.FirstOrDefault(x=>x.Launch==id&&x.Started==session.Started&&x.GameKey==session.Key);
    }
    // Explain only differences the archive can establish. A scope hash
    // cannot tell us which individual setting or driver changed.
    internal string ComparisonHint(PerformanceRun current,PerformanceRun match){
        if(!current.Eligible||current.Matches(match))return current.Hint(match);
        var earlier=Runs.Where(x=>x.GameKey==current.GameKey&&x.Started<current.Started&&x.Launch!=current.Launch).ToArray();
        if(earlier.Length==0)return current.Hint(null);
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
    const string Header="FrameDeck performance summaries 1";
    internal bool Persistent {get;private set;}
    string original;
    static string FileFor(string home){return Path.Combine(home,"performance-v1.txt");}
    static readonly Encoding Utf=new UTF8Encoding(false,true);
    static string Read(string home,FileStream stream){
        Game.CheckPath(home);
        Compare.FileId info;
        if(!SteamInstall.Regular(FileFor(home))||stream.Length>32768||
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
    internal void Load(string home,bool allowSaved=true){
        string path=FileFor(home);
        if(!File.Exists(path))return;
        Game.CheckPath(home);
        if(!SteamInstall.Regular(path))throw new IOException("Unsafe performance history.");
        string text;
        using(var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))text=Read(home,input);
        if(!text.EndsWith("\nend",StringComparison.Ordinal))throw new IOException("Incomplete performance history.");
        string[] lines=text.Substring(0,text.Length-4).Split('\n');
        if(lines.Length>Limit+1||lines[0]!=Header&&lines[0]!=Header+" off"||
           lines[0]!=Header&&lines.Length!=1)throw new IOException("Unknown performance history.");
        if(!allowSaved&&lines[0]!=Header+" off")throw new IOException("Previous retention could not be confirmed off.");
        var parsed=lines.Skip(1).Select(PerformanceRun.Parse).ToList();
        if(parsed.Select(x=>x.Launch).Distinct().Count()!=parsed.Count)throw new IOException("Duplicate launch.");
        rows.Clear();rows.AddRange(parsed);original=text;Persistent=lines[0]==Header;Revision++;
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
        // This optional cache is disposable. Never keep a second private copy.
        using(var stream=new FileStream(path,original==null?FileMode.CreateNew:FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
            if(Read(home,stream)!=(original??""))throw new IOException("Performance history changed outside FrameDeck.");
            var bytes=Utf.GetBytes(text);
            stream.SetLength(0);
            stream.Position=0;stream.Write(bytes,0,bytes.Length);stream.Flush(true);
            if(Read(home,stream)!=text)throw new IOException("Incomplete performance save.");
        }
        original=text;Persistent=enabled;
        if(!enabled)Clear();
    }
}
