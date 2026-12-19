using System;
using System.IO;
using System.Linq;
using System.Threading;

// Keep only small file fingerprints between polls. Never pin a game's log
// between reads or use a path, length and write time alone as its identity.
sealed class TimingPreview {
    internal Live State;
    internal bool Running,Waiting,CsvOnly;
    internal Insights Scene;
    internal SessionChart Chart;
    internal int Target;
    Mark log,csv;
    DateTime origin;

    internal sealed class Mark {
        internal readonly long Size;
        internal readonly DateTime Written;
        readonly Compare.FileId id;
        readonly byte[] head,tail;
        internal Mark(FileStream f){
            if(!Compare.GetFileInformationByHandle(f.SafeFileHandle,out id))throw new IOException("Cannot identify telemetry.");
            Size=((long)id.sizeHigh<<32)|id.sizeLow;
            Written=DateTime.FromFileTimeUtc(id.written);
            head=Compare.Anchor(f,Math.Min(Size,256));
            tail=Compare.Anchor(f,Size);
            if(head==null||tail==null)throw new IOException("Incomplete telemetry.");
        }
        internal bool Matches(Mark prior){
            return prior!=null&&id.Same(prior.id)&&Size==prior.Size&&Written==prior.Written&&
                head.SequenceEqual(prior.head)&&tail.SequenceEqual(prior.tail);
        }
        internal bool Continues(FileStream f,Mark prior){
            if(prior==null||prior.Size<256||Size<=prior.Size||Written<prior.Written||!id.Same(prior.id)||!head.SequenceEqual(prior.head))return false;
            var anchor=Compare.Anchor(f,prior.Size);
            return anchor!=null&&anchor.SequenceEqual(prior.tail);
        }
        internal void Verify(FileStream f){
            if(SessionHistory.VerifyStream(f,Size,tail,head)){
                Compare.FileId after;
                if(!Compare.GetFileInformationByHandle(f.SafeFileHandle,out after)||after.written!=id.written)
                    throw new IOException("Telemetry changed during preview.");
            }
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
        var p=new TimingPreview{State=Live.Read(game)};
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
            if(a!=null)p.log=new Mark(a);
            if(b!=null)p.csv=new Mark(b);
            if(old==null||old.Waiting||!SameRun(p.State,old.State)||p.Target!=old.Target)old=null;
            p.Sample(a,b,start,old,token);
            token.ThrowIfCancellationRequested();
            Game.CheckPath(dir);
            if(a!=null)p.log.Verify(a);
            if(b!=null)p.csv.Verify(b);
            if(a==null&&File.Exists(logPath)||b==null&&File.Exists(csvPath))
                throw new IOException("Telemetry just appeared.");
            var latest=Live.Read(game);
            if(!SameRun(p.State,latest)||latest.Stamp<start.AddSeconds(-1)||latest.Stamp>DateTime.UtcNow.AddSeconds(2)||
                p.Running!=latest.Running(game))
                throw new IOException("Launch changed during preview.");
            p.State=latest;
            token.ThrowIfCancellationRequested();
            return p;
        }
    }
    void Sample(FileStream a,FileStream b,DateTime start,TimingPreview old,CancellationToken token){
        var now=DateTime.UtcNow;
        var end=now.AddSeconds(2);
        if(State.Stamp<start.AddSeconds(-1)||State.Stamp>end||
            log!=null&&(log.Written<start.AddSeconds(-1)||log.Written>end)){
            Waiting=true;return;
        }
        // Stopped games still get the freshly read status and display goal.
        if(!Running&&old!=null&&!old.Running&&Same(log,old.log)&&Same(csv,old.csv)){
            Scene=old.Scene;Chart=old.Chart;CsvOnly=old.CsvOnly;origin=old.origin;return;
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
            (log.Matches(old.log)||log.Continues(a,old.log))&&(csv.Matches(old.csv)||
            csv.Continues(b,old.csv)&&SessionChart.LaterRows(b,old.csv.Size,csv.Size,Scene.ToMs,through,token))){
            Chart=old.Chart;return;
        }
        Chart=SessionChart.Read(b,csv.Size,Scene,token,through);
    }
}
