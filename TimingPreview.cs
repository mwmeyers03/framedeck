using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;

// Version 1 compares bounded software intervals. It cannot identify generated frames.
struct RateWindows {
    internal const int Version=1;
    readonly bool? aligned;
    RateWindows(bool? value){aligned=value;}
    internal static RateWindows From(int version,bool? same){
        if(version!=Version||!same.HasValue)return default(RateWindows);
        var rule=DiagnosticRules.FramePair.Resolve(true,true,same,true,true);
        if(rule=="PAIR"&&same.Value)return new RateWindows(true);
        if(rule=="UNALIGNED"&&!same.Value)return new RateWindows(false);
        return default(RateWindows);
    }
    internal static RateWindows Read(TimingPreview preview){
        return preview==null||preview.Chart==null||preview.CsvOnly?default(RateWindows):
            From(Version,preview.Chart.MatchesWindow(preview.Scene));
    }
    internal bool? Same {get{return aligned;}}
    internal bool Paired {get{return aligned==true;}}
    internal RateWindows Include(RateWindows next){
        if(aligned==false||next.aligned==false)return new RateWindows(false);
        return Paired&&next.Paired?this:default(RateWindows);
    }
    internal string Summary {get{return MeasurementEvidence.Windows(aligned);}}
    internal string History {get{return Paired?"All sampled windows matched.":
        aligned==false?"Some windows differed. Compare each rate separately.":
        "Window alignment unknown. Compare each rate separately.";}}
}

// UI thread only. Coalesce concurrent requests for the same timer tick.
// An accepted result lives here only until the deferred view refresh returns.
sealed class PreviewExchange {
    bool pending;
    TimingPreview offer;
    internal bool TryServe(Game game,bool probing,Action<TimingPreview> show){
        if(probing){pending=true;return true;}
        if(offer==null||!offer.Belongs(game))return false;
        var current=offer;offer=null;
        show(current);return true;
    }
    internal void Complete(TimingPreview accepted,Action refresh){
        if(!pending)return;
        pending=false;
        if(refresh==null)return;
        offer=accepted;
        try{refresh();}finally{offer=null;}
    }
}

// Keep only small file fingerprints between polls. Never pin a game's log
// between reads or use a path, length and write time alone as its identity.
sealed class TimingPreview {
    internal Live State;
    internal bool Running,Waiting,CsvOnly,StableStatus;
    internal Insights Scene;
    internal SessionChart Chart;
    internal int Target;
    Mark log,csv,chartSource;
    DateTime origin;
    Game owner;
    string build,exe,dir,files;
    Hardware gpu;
    // The single retained parse is only a candidate for reusing calculations.
    // Both consumers always reopen the status and telemetry under their own checks.
    internal bool Belongs(Game game){
        return game!=null&&owner==game&&exe==game.Exe&&dir==game.Dir&&files==game.CheckedFiles&&
            build==(game.Install==null?null:game.Install.Key)&&gpu==Hardware.Current;
    }
    internal bool Reusable {get{return !Waiting&&StableStatus&&State!=null&&Chart!=null;}}

    // A chart can be useful for history without supporting a current FPS claim.
    // Keep the live threshold identical for the spotlight and session archive.
    internal string EvidenceIssue(DateTime now,bool allowHeld=false){
        SourceDispute ignored;
        return EvidenceIssue(now,allowHeld,out ignored);
    }
    internal string EvidenceIssue(DateTime now,bool allowHeld,out SourceDispute dispute){
        dispute=SourceDispute.None;
        if(!Running||State==null||State.process==null||State.state!="running")
            return "Waiting for Encore to report this launch.";
        if(!StableStatus)return "Graphics settings changed during the check. Retrying automatically.";
        if(Waiting)return "Waiting for timing files from the same launch.";
        if(CsvOnly)return "The timing file has no matching launch record.";
        if(Scene==null||Scene.Samples<25)return "Keep the game in focus for about 40 seconds to collect a sample.";
        if(Scene.Interrupted&&!allowHeld)return "Focus or timing changed. Keep the game in focus for a new sample.";
        if(Scene.End>now.AddSeconds(2)||!allowHeld&&now-Scene.End>TimeSpan.FromSeconds(10))
            return "Waiting for a fresh sample from the focused game.";
        if(Chart==null)return "Waiting for 30 seconds of consistent frame timestamps and render timings.";
        if(State.smoothMotion!=null&&State.smoothMotion.state=="active"){
            if(State.frameGeneration!=null&&State.frameGeneration.state=="active")dispute=SourceDispute.OtherGenerator;
            return "Smooth Motion is active. FrameDeck cannot isolate Encore output.";
        }
        var fg=State.frameGeneration;
        if(fg==null||fg.state!="active")return "Encore has not confirmed active frame generation.";
        if(Scene.Factor<1||Scene.Factor>6||fg.multiplier!=Scene.Factor||Chart.Min!=Scene.Factor||Chart.Max!=Scene.Factor){
            if(Scene.Factor>=1&&Scene.Factor<=6&&fg.multiplier>=1&&fg.multiplier<=6&&
                Chart.Min>=1&&Chart.Max>=Chart.Min&&Chart.Max<=6)dispute=SourceDispute.Multipliers;
            return "The multiplier changed. Waiting for a consistent sample.";
        }
        if(Scene.Batches<5||!(Scene.BatchFps>0&&Scene.BatchFps<=2000))
            return "Waiting for five presentation batches in a focused sample.";
        return null;
    }
    internal string DashboardIssue(DateTime now,out bool held){
        held=false;
        if(!Running)return null;
        var issue=EvidenceIssue(now,true);
        held=issue==null&&(Scene.Interrupted||now-Scene.End>TimeSpan.FromSeconds(10));
        return issue;
    }

    internal sealed class Mark {
        internal readonly long Size;
        internal readonly DateTime Written;
        readonly Compare.FileId id;
        readonly byte[] head,tail,content;
        readonly bool header;
        [ThreadStatic] static byte[] scratch;
        // Fingerprint the same bounded regions used by Insights and SessionChart.
        // NTFS identity and the first and last rows alone miss edits in place.
        internal Mark(FileStream f,bool includeHeader=false,CancellationToken token=default(CancellationToken)){
            header=includeHeader;
            if(!Compare.GetFileInformationByHandle(f.SafeFileHandle,out id))throw new IOException("Cannot identify telemetry.");
            Size=((long)id.sizeHigh<<32)|id.sizeLow;
            Written=DateTime.FromFileTimeUtc(id.written);
            head=Compare.Anchor(f,Math.Min(Size,256));
            tail=Compare.Anchor(f,Size);
            if(head==null||tail==null)throw new IOException("Incomplete telemetry.");
            content=Digest(f,token);
        }
        byte[] Digest(FileStream f,CancellationToken token){
            long from=Math.Max(0,Size-1024*1024);
            using(var hash=new SHA256CryptoServiceProvider()){
                var buffer=scratch??(scratch=new byte[16384]);
                try{
                    if(header&&from>0)Feed(f,0,Math.Min(from,384*1024),hash,buffer,token);
                    Feed(f,from,Size-from,hash,buffer,token);
                    hash.TransformFinalBlock(buffer,0,0);
                    return hash.Hash;
                }finally{Array.Clear(buffer,0,buffer.Length);}
            }
        }
        static void Feed(FileStream f,long offset,long count,HashAlgorithm hash,byte[] buffer,CancellationToken token){
            f.Position=offset;
            while(count>0){
                token.ThrowIfCancellationRequested();
                int n=f.Read(buffer,0,(int)Math.Min(count,buffer.Length));
                if(n<=0)throw new IOException("Incomplete telemetry.");
                hash.TransformBlock(buffer,0,n,null,0);
                count-=n;
            }
        }
        internal bool Matches(Mark prior){
            return prior!=null&&id.Same(prior.id)&&Size==prior.Size&&Written==prior.Written&&
                head.SequenceEqual(prior.head)&&tail.SequenceEqual(prior.tail)&&content.SequenceEqual(prior.content);
        }
        internal bool Continues(FileStream f,Mark prior,CancellationToken token){
            if(prior==null||prior.Size<256||Size<=prior.Size||Written<prior.Written||!id.Same(prior.id)||!head.SequenceEqual(prior.head))return false;
            var anchor=Compare.Anchor(f,prior.Size);
            return anchor!=null&&anchor.SequenceEqual(prior.tail)&&prior.content.SequenceEqual(prior.Digest(f,token));
        }
        internal void Verify(FileStream f,CancellationToken token=default(CancellationToken)){
            if(SessionHistory.VerifyStream(f,Size,tail,head)){
                Compare.FileId after;
                if(!Compare.GetFileInformationByHandle(f.SafeFileHandle,out after)||after.written!=id.written)
                    throw new IOException("Telemetry changed during preview.");
            }
            if(!content.SequenceEqual(Digest(f,token)))throw new IOException("Telemetry changed during preview.");
        }
    }
    static FileStream Open(string path){
        if(!File.Exists(path))return null;
        if(!SteamInstall.Regular(path))throw new IOException("Waiting for local telemetry.");
        return new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
    }
    static bool Same(Mark a,Mark b){return a==null?b==null:a.Matches(b);}
    static bool SameRun(Live a,Live b){
        return a!=null&&b!=null&&a.process.id==b.process.id&&a.process.startedAt==b.process.startedAt&&
            String.Equals(a.process.executable,b.process.executable,StringComparison.OrdinalIgnoreCase);
    }
    internal static TimingPreview Read(Game game,TimingPreview old,CancellationToken token){
        token.ThrowIfCancellationRequested();
        var p=new TimingPreview{owner=game,exe=game.Exe,dir=game.Dir,files=game.CheckedFiles,
            build=game.Install==null?null:game.Install.Key,gpu=Hardware.Current,State=Live.Read(game)};
        if(p.State==null)return p;
        p.Running=p.State.Running(game);
        token.ThrowIfCancellationRequested();
        p.Target=game.ReportTarget(p.State,p.Running);
        var start=SessionHistory.Start(p.State.process);
        string dir=game.At("rtx-encore-logs");
        string logPath=Path.Combine(dir,"rtx-encore.log"),csvPath=Path.Combine(dir,"rtx-encore_perf.csv");
        Game.CheckPath(dir);
        using(var a=Open(logPath))
        using(var b=Open(csvPath)){
            if(a!=null)p.log=new Mark(a,true,token);
            if(b!=null)p.csv=new Mark(b,false,token);
            if(old==null||!old.Reusable||!old.Belongs(game)||!SameRun(p.State,old.State)||p.Target!=old.Target||
                p.Running!=old.Running||p.Running&&!p.State.SameStatus(old.State))old=null;
            p.Sample(a,b,start,old,token);
            token.ThrowIfCancellationRequested();
            Game.CheckPath(dir);
            if(a!=null)p.log.Verify(a,token);
            if(b!=null)p.csv.Verify(b,token);
            if(a==null&&File.Exists(logPath)||b==null&&File.Exists(csvPath))
                throw new IOException("Telemetry just appeared.");
            var latest=Live.Read(game);
            if(!p.Belongs(game)||!SameRun(p.State,latest)||latest.Stamp<start.AddSeconds(-1)||latest.Stamp>DateTime.UtcNow.AddSeconds(2)||
                p.Running!=latest.Running(game))
                throw new IOException("Launch changed during preview.");
            p.StableStatus=p.State.SameStatus(latest);
            p.State=latest;
            if(!p.StableStatus){p.Waiting=true;p.Scene=null;p.Chart=null;}
            token.ThrowIfCancellationRequested();
            return p;
        }
    }
    bool ChartUnchanged(TimingPreview old,FileStream stream,CancellationToken token){
        if(old.chartSource==null||old.csv==null)return false;
        if(!csv.Matches(old.csv)&&(!csv.Continues(stream,old.csv,token)||
            !SessionChart.LaterRows(stream,old.csv.Size,csv.Size,Scene.ToMs,
                (csv.Written-origin).TotalMilliseconds+2000,token)))return false;
        // A held interval may have scrolled out of the current tail.
        if(old.chartSource!=old.csv&&!csv.Continues(stream,old.chartSource,token))return false;
        chartSource=csv.Size==old.chartSource.Size?csv:old.chartSource;
        return true;
    }
    void Sample(FileStream a,FileStream b,DateTime start,TimingPreview old,CancellationToken token){
        var now=DateTime.UtcNow;
        var end=now.AddSeconds(2);
        if(State.Stamp<start.AddSeconds(-1)||State.Stamp>end||
            log!=null&&(log.Written<start.AddSeconds(-1)||log.Written>end)){
            Waiting=true;return;
        }
        // Stopped games still get the freshly read status and display goal.
        if(!Running&&old!=null&&!old.Running&&Same(log,old.log)&&Same(csv,old.csv)&&
            (old.chartSource==null||old.chartSource==old.csv||csv.Continues(b,old.chartSource,token))){
            Scene=old.Scene;Chart=old.Chart;CsvOnly=old.CsvOnly;origin=old.origin;
            chartSource=old.chartSource==old.csv?csv:old.chartSource;return;
        }
        if(a!=null&&!Insights.Read(a,log.Size,State.process.id,start,Running?now:log.Written,token,Target,out origin,out Scene)){
            Waiting=true;return;
        }
        token.ThrowIfCancellationRequested();
        if(b==null)return;
        if(csv.Written<start||csv.Written>end||Running&&csv.Written<now.AddSeconds(-6)){
            Waiting=true;return;
        }
        CsvOnly=origin==DateTime.MinValue;
        double through=(csv.Written-(CsvOnly?start:origin)).TotalMilliseconds+2000;
        // When focus changes, a held 30-second window can drift out of
        // the tail. Reuse it only while both original streams continue.
        if(Scene!=null&&old!=null&&old.Scene!=null&&old.Chart!=null&&Scene.End==old.Scene.End&&
            Scene.Factor==old.Scene.Factor&&Scene.FromMs==old.Scene.FromMs&&Scene.ToMs==old.Scene.ToMs&&
            (log.Matches(old.log)||log.Continues(a,old.log,token))&&ChartUnchanged(old,b,token)){
            Chart=old.Chart;return;
        }
        Chart=SessionChart.Read(b,csv.Size,Scene,token,through);
        if(Chart!=null)chartSource=csv;
    }
}
