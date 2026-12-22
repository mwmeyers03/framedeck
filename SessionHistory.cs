using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

// An on-demand snapshot of a single Encore launch. No persistent handles or timers.
sealed class SessionHistory {
    public string Headline,Detail,Evidence;
    public string[] Events,WorstEvents;
    public bool Partial;
    public double Seconds,Rendered,Estimated,Presented=-1,TargetPercent=-1;
    public int Target;
    public double GpuMedian=-1,SimMedian=-1,LoadMedian=-1;
    public int Batches,Hitches,PacerOverlaps,CommonFactor;
    // Most recent continuous, focused stretch, distinct from the aggregate.
    internal int ObservedFactor;
    internal double ObservedSeconds,ObservedEnd;
    internal double OffSeconds;
    internal bool HasMetrics {get{return Seconds>=5;}}
    internal bool LaterChange;
    public Insights Dominant;
    public double DominantPercent;
    const int LogCap=32*1024*1024,TimingCap=32*1024*1024,HeaderCap=384*1024;
    const string Folder="rtx-encore-logs";
    static readonly CultureInfo Invariant=CultureInfo.InvariantCulture;
    const string Mismatch="Encore logs do not match this launch. Wait for fresh gameplay data.";
    internal sealed class Insufficient : IOException {
        internal Insufficient():base("No sustained FG evidence yet. Keep the game in focus for at least 30 seconds past startup."){}
    }

    internal static DateTime Start(Live.Owner owner){
        DateTime time;
        if(owner==null||owner.id<=0||owner.startedAt==null||owner.startedAt.Length<19||owner.startedAt[4]!='-'||
            owner.startedAt[7]!='-'||!DateTime.TryParse(owner.startedAt,Invariant,
            DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out time)||time.Year<2000||time.Year>9900)throw new IOException(Mismatch);
        return time;
    }
    static FileInfo LocalFile(string dir,string name){
        var file=new FileInfo(Path.Combine(dir,name));
        if(!file.Exists||(file.Attributes&(FileAttributes.Offline|FileAttributes.ReparsePoint))!=0)
            throw new IOException("Waiting for regular local Encore logs.");
        return file;
    }
    static Live Verify(Game g,string dir,Live.Owner expected,DateTime start){
        Game.CheckPath(dir);
        LocalFile(dir,"rtx-encore-status.json");
        var actual=Live.Read(g);
        if(actual==null||actual.process.id!=expected.id||Start(actual.process)!=start||
            !String.Equals(actual.process.executable,expected.executable,StringComparison.OrdinalIgnoreCase))throw new IOException(Mismatch);
        return actual;
    }
    // Appends are expected. A replaced file, or a truncated and regrown
    // stream at the same path, invalidates the original snapshot.
    internal static bool VerifyStream(FileStream opened,long size,byte[] anchor,byte[] head=null){
        Compare.FileId a,b;
        if(anchor==null||opened.Length<size||!Compare.GetFileInformationByHandle(opened.SafeFileHandle,out a)||
            !SteamInstall.Regular(opened.Name))throw new IOException(Mismatch);
        using(var current=new FileStream(opened.Name,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
            if(current.Length<size||!Compare.GetFileInformationByHandle(current.SafeFileHandle,out b)||!a.Same(b))
                throw new IOException(Mismatch);
            if(head!=null){
                var prefix=Compare.Anchor(current,head.Length);
                if(prefix==null||!head.SequenceEqual(prefix))throw new IOException(Mismatch);
            }
            var tail=Compare.Anchor(current,size);
            if(tail==null||!anchor.SequenceEqual(tail))throw new IOException(Mismatch);
            return current.Length==size;
        }
    }
    public static SessionHistory Read(Game g,Live session,CancellationToken cancel,bool brief=false){
        cancel.ThrowIfCancellationRequested();
        if(g==null||g.Deferred||g.Blocked||g.Incomplete||!g.HasEncore||String.IsNullOrEmpty(g.Dir)||
            String.IsNullOrEmpty(g.Exe)||g.Dir.Length<3||g.Dir[1]!=':'||g.Dir[2]!='\\'||!Path.IsPathRooted(g.Exe)||
            !String.Equals(Path.GetFullPath(g.Dir).TrimEnd('\\'),Path.GetDirectoryName(Path.GetFullPath(g.Exe)),StringComparison.OrdinalIgnoreCase))
            throw new IOException("Choose a checked local Encore game first.");
        var owner=session==null?null:session.process;
        DateTime start=Start(owner);
        string dir=g.At(Folder);
        var before=Verify(g,dir,owner,start);
        var log=LocalFile(dir,"rtx-encore.log");
        var csv=LocalFile(dir,"rtx-encore_perf.csv");
        DateTime end=DateTime.UtcNow.AddSeconds(5);
        if(csv.LastWriteTimeUtc<start.AddSeconds(-1)||csv.LastWriteTimeUtc>end||
            log.LastWriteTimeUtc<start.AddSeconds(-1)||log.LastWriteTimeUtc>end||
            session.Stamp<start.AddSeconds(-1)||session.Stamp>end)throw new IOException(Mismatch);
        int logLimit=brief?1024*1024:LogCap,csvLimit=brief?768*1024:TimingCap;
        const FileShare share=FileShare.ReadWrite|FileShare.Delete;
        using(var a=new FileStream(log.FullName,FileMode.Open,FileAccess.Read,share))
        using(var b=new FileStream(csv.FullName,FileMode.Open,FileAccess.Read,share)){
            long la=a.Length,lb=b.Length;
            byte[] anchorA=Compare.Anchor(a,la),anchorB=Compare.Anchor(b,lb);
            bool off=OffWindow.ReportedOff(session)&&OffWindow.ReportedOff(before)&&before.Stamp==session.Stamp&&
                anchorA!=null&&anchorA.LastOrDefault()==10&&anchorB!=null&&anchorB.LastOrDefault()==10;
            bool oversized=false;
            Action skipped=off?(Action)delegate{oversized=true;}:null;
            var result=Parse(owner,Lines(a,la,logLimit,HeaderCap,cancel,skipped),Lines(b,lb,csvLimit,0,cancel,skipped),
                la>logLimit||lb>csvLimit,cancel,brief?0:g.ReportTarget(session,session.Running(g)),end,off);
            cancel.ThrowIfCancellationRequested();
            Game.CheckPath(dir);
            bool unchanged=VerifyStream(a,la,anchorA);
            unchanged&=VerifyStream(b,lb,anchorB);
            var after=Verify(g,dir,owner,start);
            // Unlike an earlier generated stretch, a verdict about the end
            // of the sample needs both complete, unchanged tails.
            if(result.OffSeconds>0&&(oversized||!unchanged||a.Length!=la||b.Length!=lb||
                !OffWindow.ReportedOff(after)||after.Stamp!=before.Stamp)){
                if(!result.HasMetrics)throw new IOException(Mismatch);
                result.OffSeconds=0;
            }
            return result;
        }
    }
    // A long session needs its launch markers plus a bounded tail. Ignore torn final
    // records and refuse to allocate an arbitrarily long line from a malformed log.
    static IEnumerable<string> Lines(FileStream f,long length,int limit,int header,CancellationToken cancel,Action skipped){
        if(length>limit&&header>0){
            // Keep launch identity and the CSV origin only. Never splice
            // foreground samples from the start into an unrelated tail.
            foreach(var line in Block(f,0,header,cancel))
                if(line.Contains("[GPU-PERF] enabled ")||line.Contains("rtx-encore_perf.csv: QPC frequency"))yield return line;
        }
        int size=length>limit?limit-header:(int)length;
        foreach(var line in Block(f,length-size,size,cancel,skipped))yield return line;
    }
    internal static IEnumerable<string> Block(FileStream f,long position,int length,CancellationToken cancel,Action skipped=null){
        f.Position=position;
        var bytes=new byte[32768];var line=new byte[16384];
        int n=0;bool skip=position!=0;
        while(length>0){
            cancel.ThrowIfCancellationRequested();
            int have=f.Read(bytes,0,Math.Min(bytes.Length,length));
            if(have==0)throw new IOException(Mismatch);
            length-=have;
            for(int i=0;i<have;i++){
                if(bytes[i]==10){
                    if(!skip&&n>0)yield return Encoding.UTF8.GetString(line,0,n);
                    n=0;skip=false;
                }else if(bytes[i]!=13&&!skip){
                    if(n==line.Length){skip=true;if(skipped!=null)skipped();}
                    else line[n++]=bytes[i];
                }
            }
        }
    }
    struct Point {public double Time,Gpu,Sim,Util;public int Factor;}
    // An accepted row can be within 1 ms of its predecessor while the whole
    // sequence drifts. Anchor to an observed timestamp, never the sum alone.
    internal struct FrameClock {
        internal double Start {get;private set;}
        double elapsed;
        public bool Accept(Frame frame,bool restart){
            if(restart||elapsed==0){
                Start=frame.Time-frame.Ms;
                elapsed=0;
            }
            elapsed+=frame.Ms;
            return Math.Abs(frame.Time-Start-elapsed)<=1.0;
        }
        internal bool Full {get{return elapsed>=30000;}}
    }

    internal struct Batch {
        internal DateTime At;
        internal double Mean;
        internal int Factor;
        internal bool MayGenerate;
        internal double Rate {get{return 1000/Mean;}}
        static double Field(string row,string key,bool multiplier=false){
            int i=row.IndexOf(key,StringComparison.Ordinal);
            if(i<0||row.IndexOf(key,i+key.Length,StringComparison.Ordinal)>=0)return -1;
            int from=i+key.Length,end=row.IndexOf(' ',from);
            if(end<0)end=row.Length;
            if(multiplier&&end>from&&row[end-1]=='x')end--;
            return DecimalField(row,from,end);
        }
        internal static bool TryRead(string row,DateTime at,out Batch batch){
            double value=Field(row," factor=",true);
            int multiplier=SessionHistory.Factor(value);
            double mean=Field(row," meanMs=");
            batch=new Batch{At=at,Factor=multiplier,Mean=mean,MayGenerate=value!=1};
            return multiplier!=0&&mean>=.5&&mean<=500&&Field(row," presents=")==300;
        }
        // Duplicate stamps cannot establish additional independent samples.
        // If two readings disagree at one stamp neither is usable.
        internal static IEnumerable<Batch> DistinctReadings(List<Batch> rows){
            rows.Sort((a,b)=>a.At.CompareTo(b.At));
            for(int i=0;i<rows.Count;){
                var first=rows[i++];
                bool conflict=false;
                while(i<rows.Count&&rows[i].At==first.At){
                    var other=rows[i++];
                    if(first.Factor!=other.Factor||first.Mean!=other.Mean)conflict=true;
                }
                if(!conflict)yield return first;
            }
        }
    }
    internal struct Frame {public double Time,Ms;public int Factor;}
    // Keep large CSVs in small chunks. Resizing a single list of hundreds of
    // thousands of structs would copy the entire sample with each capacity bump.
    sealed class Frames {
        const int Chunk=2048;
        readonly List<Frame[]> chunks=new List<Frame[]>();
        int count;
        public void Add(Frame f){
            if(count%Chunk==0)chunks.Add(new Frame[Chunk]);
            chunks[count/Chunk][count%Chunk]=f;
            count++;
        }
        public IEnumerable<Frame> All(){
            for(int i=0;i<count;i++)yield return chunks[i/Chunk][i%Chunk];
        }
    }
    sealed class Span {
        public int Factor;
        public double Start,End;
        public Span(double t,int m){Start=End=t;Factor=m;}
    }
    // Encore writes unsigned ASCII decimal fields. Parse in place so the CSV
    // needs no Split, temporary strings or culture-specific conversions.
    static double DecimalField(string line,int from,int end,bool integer=false){
        if(end<=from||end-from>17)return -1;
        double value=0,scale=1;
        bool fraction=false;
        for(int i=from;i<end;i++){
            int digit=line[i]-'0';
            if(digit>=0&&digit<=9){
                value=value*10+digit;
                if(fraction)scale*=10;
            }else if(!integer&&!fraction&&line[i]=='.'&&i>from&&i<end-1)fraction=true;
            else return -1;
        }
        return value/scale;
    }
    static double Number(string line,string key){
        int i=line.IndexOf(key,StringComparison.Ordinal);
        if(i<0)return -1;
        i+=key.Length;int j=i;
        while(j<line.Length&&(line[j]>='0'&&line[j]<='9'||line[j]=='.'))j++;
        if(j<line.Length&&line[j]!=' '&&line[j]!='x')return -1;
        return DecimalField(line,i,j);
    }
    static int Factor(double n){return n>=2&&n<=6&&n==Math.Truncate(n)?(int)n:0;}
    static double Median(List<double> values){
        if(values.Count==0)return -1;
        values.Sort();return (values[(values.Count-1)/2]+values[values.Count/2])*.5;
    }
    static string Metric(double value,string suffix){return value<0?"—":value.ToString("F1",Invariant)+suffix;}
    internal static bool FrameRow(string line,out int index,out Frame frame,bool allowOne=false,bool strictOne=false){
        frame=new Frame();index=0;
        int a=line.IndexOf(',');if(a<1||a>12)return false;
        int b=line.IndexOf(',',a+1);if(b<0)return false;
        int c=line.IndexOf(',',b+1);if(c<0)return false;
        int d=line.IndexOf(',',c+1);if(d!=c+2)return false;
        int e=line.IndexOf(',',d+1);
        const string source=",dlssg-getstate,";
        if(e<0||String.CompareOrdinal(line,e,source,0,source.Length)!=0)return false;
        bool single=allowOne&&line[c+1]=='1';
        if(strictOne&&single&&e==d+1)return false;
        int k=e+source.Length;
        for(int column=6;column<10;column++){
            int separator=line.IndexOf(',',k);
            if(separator<0||strictOne&&single&&separator==k)return false;
            k=separator+1;
        }
        if(k>=line.Length||strictOne&&single&&line.IndexOf(',',k)>=0)return false;
        frame.Factor=single?1:Factor(line[c+1]-'0');
        double seq=DecimalField(line,0,a,true);
        if(seq<0||seq>Int32.MaxValue)return false;
        index=(int)seq;
        frame.Time=DecimalField(line,a+1,b);frame.Ms=DecimalField(line,b+1,c);
        return frame.Time>=0&&frame.Time<1e12&&frame.Ms>0&&frame.Ms<=5000;
    }
    // Times below are seconds relative to process start, including across midnight.
    internal static SessionHistory Parse(Live.Owner owner,IEnumerable<string> log,IEnumerable<string> csv,bool partial,CancellationToken token,int target=0,DateTime? throughUtc=null,bool offStatus=false){
        token.ThrowIfCancellationRequested();
        DateTime start=Start(owner);
        var points=new List<Point>();var batches=new List<Batch>();var timeouts=new List<double>();
        var spans=new List<Span>();Span span=null;
        var off=offStatus?new OffWindow():null;
        bool matched=false;
        double origin=-1,lastPoint=-1;
        int rows=0,lastSample=-1;
        foreach(string line in log){
            if((++rows&127)==0)token.ThrowIfCancellationRequested();
            if(rows>500000)throw new IOException("Excessive diagnostic records.");
            if(line.Length<25||line[0]!='['){
                if(line.Contains("[GPU-PERF]"))throw new IOException(Mismatch);
                continue;
            }
            bool perf=line.Contains("[GPU-PERF] "),clock=line.Contains("[PERF] "),batch=line.Contains("[FLIP-METERING] window ");
            bool timeout=!perf&&!clock&&!batch&&line.IndexOf("timed out",StringComparison.OrdinalIgnoreCase)>=0&&
                line.IndexOf("pacer",StringComparison.OrdinalIgnoreCase)>=0;
            if(!perf&&!clock&&!batch&&!timeout)continue;
            DateTime stamp;
            if(line[24]!=']'||!DateTime.TryParseExact(line.Substring(1,23),"yyyy-MM-dd HH:mm:ss.fff",
                Invariant,DateTimeStyles.None,out stamp)||TimeZoneInfo.Local.IsAmbiguousTime(stamp)||TimeZoneInfo.Local.IsInvalidTime(stamp)){
                if(perf||clock)throw new IOException(Mismatch);
                continue;
            }
            stamp=stamp.ToUniversalTime();
            if(throughUtc.HasValue&&stamp>throughUtc.Value)throw new IOException(Mismatch);
            double t=(stamp-start).TotalSeconds;
            if(line.Contains("[GPU-PERF] enabled ")){
                if(matched||Game.TelemetryInt(line,"pid")!=owner.id||t< -1||t>120)throw new IOException(Mismatch);
                matched=true;
            }else if(clock&&line.Contains("rtx-encore_perf.csv: QPC frequency")){
                if(origin>=0||t<0||t>600)throw new IOException(Mismatch);
                origin=t;
            }else if(line.Contains("[GPU-PERF] sample=")){
                int sample=Game.TelemetryInt(line,"sample");
                if(!matched||t<=lastPoint||t<0||sample<0||sample<=lastSample)throw new IOException(Mismatch);
                if(off!=null)off.Observe(line,t,sample!=lastSample+1||t-lastPoint>2.5);
                if(sample!=lastSample+1)span=null;
                lastPoint=t;lastSample=sample;
                int m=Game.Evidence(line);
                if(m==0||Game.TelemetryInt(line,"foreground")!=1){span=null;continue;}
                if(span==null||span.Factor!=m||t-span.End>2.5){span=new Span(t,m);spans.Add(span);}
                span.End=t;
                bool fresh=line.Contains(" latency_state=fresh ");
                double util=Number(line," gpu_pct=");
                double gpu=fresh?Number(line," latency_gpu_ms="):-1,sim=fresh?Number(line," latency_sim_ms="):-1;
                points.Add(new Point{Time=t,Factor=m,Util=util<=100?util:-1,Gpu=gpu>0&&gpu<=500?gpu:-1,Sim=sim<=500?sim:-1});
            }else if(batch){
                Batch reading;
                if(Batch.TryRead(line,stamp,out reading))batches.Add(reading);
                if(off!=null&&reading.MayGenerate)off.GeneratedBatch(t);
            }else if(timeout)timeouts.Add(t);
        }
        if(!matched||origin<0)throw new IOException(Mismatch);
        if(points.Count==0&&(off==null||!off.Candidate))throw new Insufficient();
        var finalFocus=span;
        var frames=new Frames();var segments=new List<Span>();
        int prev=-1;double last=-1;span=null;
        var clockCheck=new FrameClock();
        rows=0;
        foreach(string line in csv){
            if((++rows&255)==0)token.ThrowIfCancellationRequested();
            if(rows>1000000)throw new IOException("Excessive frame records.");
            Frame f;int index;
            if(!FrameRow(line,out index,out f,off!=null,true)){
                span=null;if(off!=null)off.BreakFrames();continue;
            }
            if(f.Time<=last||index<=prev)throw new IOException(Mismatch);
            double t=origin+f.Time*.001;
            bool gap=span==null||span.Factor!=f.Factor||index!=prev+1||Math.Abs(f.Time-last-f.Ms)>1;
            if(!clockCheck.Accept(f,gap||clockCheck.Full))
                throw new IOException("Frame timestamps disagree with elapsed time. Record another focused session.");
            if(off!=null)off.Frame(t,gap,f.Factor==1,f.Ms);
            if(gap){
                span=new Span(t,f.Factor);segments.Add(span);
            }
            span.End=t;prev=index;last=f.Time;
            if(f.Factor<2)continue;
            f.Time=t;frames.Add(f);
        }
        if(last<0||Math.Abs(origin+last*.001-lastPoint)>20||
           throughUtc.HasValue&&origin+last*.001>(throughUtc.Value-start).TotalSeconds)throw new IOException(Mismatch);
        double offSeconds=off==null?0:off.Seconds(lastPoint,origin+last*.001);
        // Intersect continuous CSV runs with corroborated foreground generation.
        // Exclude 3 s at a multiplier transition and 2 s around lost focus.
        var valid=new List<Span>();
        int si=0;
        foreach(var a in segments){
            if((++rows&255)==0)token.ThrowIfCancellationRequested();
            if(a.Factor<2)continue;
            while(si<spans.Count&&spans[si].End<a.Start)si++;
            for(int i=si;i<spans.Count&&spans[i].Start<=a.End;i++){
                var b=spans[i];if(a.Factor!=b.Factor)continue;
                double lo=Math.Max(a.Start+3,b.Start+2),hi=Math.Min(a.End-3,b.End-2);
                if(hi>lo)valid.Add(new Span(lo,a.Factor){End=hi});
            }
        }
        var result=Summarize(start,partial,frames,points,batches,timeouts,valid,token,target,offSeconds);
        result.OffSeconds=offSeconds;
        if(!result.HasMetrics)return result;
        result.LaterChange=lastPoint-result.ObservedEnd>4||origin+last*.001-result.ObservedEnd>4||
            span==null||span.Factor!=result.ObservedFactor||span.Start>result.ObservedEnd||
            finalFocus==null||finalFocus.Start>result.ObservedEnd||points[points.Count-1].Time!=lastPoint;
        return result;
    }
    static bool Inside(List<Span> spans,ref int i,double from,double through,int m){
        while(i<spans.Count&&spans[i].End<through)i++;
        return i<spans.Count&&spans[i].Start<=from&&spans[i].Factor==m;
    }
    // In a very slow session a large share of frames may be hitches. Format only
    // the ten surviving entries instead of allocating text for every candidate.
    struct Hitch {
        public Frame Sample;
        public Point Nearest;
        public bool Timeout;
        public string Describe(DateTime start,double loadMedian){
            Frame f=Sample;Point p=Nearest;
            string why="No matching timing signal";
            if(Timeout)why="Pacer timeout overlap";
            else if(Math.Abs(p.Time-(f.Time-f.Ms*.0005))<=1.35&&p.Factor==f.Factor){
                var notes=new List<string>();
                if(p.Util>=0&&p.Util<=85&&loadMedian-p.Util>=10)notes.Add("GPU dip to "+p.Util.ToString("F0",Invariant)+"%");
                if(p.Gpu>0||p.Sim>=0)notes.Add("GPU "+Metric(p.Gpu," ms")+" · Sim "+Metric(p.Sim," ms"));
                if(notes.Count>0)why=String.Join(" · ",notes);
            }
            return start.AddSeconds(f.Time).ToLocalTime().ToString("HH:mm:ss.fff",Invariant)+"   ·   "+
                f.Ms.ToString("F1",Invariant)+" ms   ·   "+f.Factor+"×   ·   "+why;
        }
    }
    static SessionHistory Summarize(DateTime start,bool partial,Frames frames,List<Point> points,List<Batch> batches,
                                      List<double> timeouts,List<Span> spans,CancellationToken token,int target,double offSeconds){
        var result=new SessionHistory{Partial=partial,Target=target};
        var byFactor=new int[7];
        var util=new List<double>();var gpu=new List<double>();var sim=new List<double>();
        int i=0,n=0;
        foreach(var p in points){
            if((++n&255)==0)token.ThrowIfCancellationRequested();
            if(!Inside(spans,ref i,p.Time,p.Time,p.Factor))continue;
            byFactor[p.Factor]++;
            if(p.Util>=0)util.Add(p.Util);if(p.Gpu>0)gpu.Add(p.Gpu);if(p.Sim>=0)sim.Add(p.Sim);
        }
        result.LoadMedian=Median(util);result.GpuMedian=Median(gpu);result.SimMedian=Median(sim);
        var events=new Queue<Hitch>(6);
        var worst=new List<Hitch>(6);
        timeouts.Sort();
        int count=0,multiplied=0,pi=0,activeSpan=-1,consecutive=0;
        double since=0;
        i=0;
        foreach(var f in frames.All()){
            if((++n&255)==0)token.ThrowIfCancellationRequested();
            double from=f.Time-f.Ms*.001;
            if(!Inside(spans,ref i,from,f.Time,f.Factor))continue;
            // A long hang counts in the hitch report but cannot establish
            // continuous generation. Ignore startup and isolated bursts.
            if(from<15||f.Ms>250)activeSpan=-1;
            else{
                if(i!=activeSpan){activeSpan=i;since=from;consecutive=0;}
                if(++consecutive>=50&&f.Time-since>=5){
                    result.ObservedFactor=f.Factor;
                    result.ObservedSeconds=f.Time-since;
                    result.ObservedEnd=f.Time;
                }
            }
            if(count==0)result.CommonFactor=f.Factor;
            else if(result.CommonFactor!=f.Factor)result.CommonFactor=0;
            count++;multiplied+=f.Factor;result.Seconds+=f.Ms*.001;
            if(f.Ms<50)continue;
            result.Hitches++;
            int find=timeouts.BinarySearch(from-.05);if(find<0)find=~find;
            bool timeout=find<timeouts.Count&&timeouts[find]<=f.Time+.05;
            if(timeout)result.PacerOverlaps++;
            double midpoint=(from+f.Time)*.5;
            while(pi+1<points.Count&&Math.Abs(points[pi+1].Time-midpoint)<=Math.Abs(points[pi].Time-midpoint))pi++;
            var hitch=new Hitch{Sample=f,Nearest=points[pi],Timeout=timeout};
            events.Enqueue(hitch);
            if(events.Count>5)events.Dequeue();
            int pos=0;
            while(pos<worst.Count&&worst[pos].Sample.Ms>f.Ms)pos++;
            if(pos<5){
                worst.Insert(pos,hitch);
                if(worst.Count>5)worst.RemoveAt(5);
            }
        }
        if(result.Seconds<5){
            if(offSeconds>0)return new SessionHistory{Partial=partial,Events=new string[0],WorstEvents=new string[0]};
            throw new Insufficient();
        }
        result.Rendered=count/result.Seconds;result.Estimated=multiplied/result.Seconds;
        result.Events=events.Reverse().Select(x=>x.Describe(start,result.LoadMedian)).ToArray();
        result.WorstEvents=worst.Select(x=>x.Describe(start,result.LoadMedian)).ToArray();
        var rates=new List<double>();
        i=0;
        foreach(var b in Batch.DistinctReadings(batches)){
            if((++n&255)==0)token.ThrowIfCancellationRequested();
            double time=(b.At-start).TotalSeconds;
            if(Inside(spans,ref i,time-.300*b.Mean,time,b.Factor))rates.Add(b.Rate);
        }
        result.Batches=rates.Count;
        if(rates.Count>0){
            result.Presented=Median(rates);
            if(target>0)result.TargetPercent=100.0*rates.Count(x=>x>=target)/rates.Count;
        }
        int factor=Array.IndexOf(byFactor,byFactor.Max());
        if(factor>=2&&byFactor[factor]>=30){
            result.DominantPercent=100.0*byFactor[factor]/byFactor.Sum();
            if(result.DominantPercent>=75){
                var focus=new List<Point>();i=0;
                foreach(var p in points)if(p.Factor==factor&&p.Gpu>0&&p.Util>=0&&p.Sim>=0&&Inside(spans,ref i,p.Time,p.Time,p.Factor))focus.Add(p);
                if(focus.Count>=30){
                    result.Dominant=new Insights{Target=target,Factor=factor,Gpu=Median(focus.Select(x=>x.Gpu).ToList()),Sim=Median(focus.Select(x=>x.Sim).ToList()),
                        Util=Median(focus.Select(x=>x.Util).ToList()),Batches=result.CommonFactor==factor?result.Batches:0,HitRate=result.TargetPercent};
                }
            }
        }
        result.Headline=(partial?"Partial · ":"")+Metric(result.Seconds/60," min")+" sampled   ·   "+Metric(result.Rendered," rendered FPS")+
            "   ·   "+result.Hitches+" at 50 ms or longer";
        result.Detail=rates.Count==0?"No matching presentation batches. Estimated output "+Metric(result.Estimated," FPS"):
            Metric(result.Presented," median presented FPS")+"   ·   "+(target>0?Metric(result.TargetPercent,"%")+" of "+rates.Count+" batches reached "+target+" FPS":"Target unverified");
        result.Evidence="Medians   ·   "+Metric(result.LoadMedian,"% GPU load")+"   ·   GPU "+Metric(result.GpuMedian," ms")+"   ·   Simulation "+Metric(result.SimMedian," ms")+
            "\nHitches near a pacer timeout (±50 ms)   ·   "+result.PacerOverlaps+" of "+result.Hitches;
        return result;
    }
}
