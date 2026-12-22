using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

// Observational only. No UI objects, tuning actions or changes to game files.
// Source frame estimates, software presentations and Reflex timings are distinct.
enum TimingPressure { Unknown,Gpu,Simulation,Both }
sealed class Insights {
    public DateTime End;
    public double FromMs,ToMs;
    public double Gpu,Sim,Util,P90,BatchFps,HitRate,Vram;
    public int Samples,Batches,Factor;
    public int Target;
    internal bool Interrupted;
    public double Budget {get{return Target>0?1000.0*Factor/Target:0;}}
    internal TimingPressure Pressure {
        get{
            if(Target<=0||Factor<=0)return TimingPressure.Unknown;
            if(Gpu>Budget&&Sim>Budget)return TimingPressure.Both;
            if(Gpu>Budget&&Util>=92)return TimingPressure.Gpu;
            if(Sim>Budget&&Gpu<Budget&&Util<92)return TimingPressure.Simulation;
            return TimingPressure.Unknown;
        }
    }
    public string Limit {
        get{
            if(Target<=0)return "Target unverified";
            switch(Pressure){
                case TimingPressure.Both:return "Mixed load";
                case TimingPressure.Gpu:return "Likely GPU limit";
                case TimingPressure.Simulation:return "Simulation pressure";
            }
            if(Batches>=5&&HitRate>=90)return "Near target";
            return "No clear limit";
        }
    }
    public string Advice(string id){
        if(Target<=0)return "No single display target was verified for this session. Frame times and presentation rates are still available.";
        if(Limit=="Likely GPU limit")return "GPU timing exceeded the frame budget. Compare one lighter effects setting in the same scene. Restore it if rendered FPS and 1% lows do not improve.";
        if(Limit=="Mixed load")return "Both timings exceed the budget. Test one change at a time in a repeatable scene.";
        if(Limit=="Simulation pressure")return "Lowering render resolution alone may have little effect. Check crowd or simulation detail first.";
        if(Limit=="Near target")return "Most presentation batches met the goal. Keep the current profile and check for isolated hitches.";
        return "Check a sustained gameplay scene and any frame cap before lowering image quality.";
    }
    struct Point {public DateTime At;public int Factor;public double Gpu,Sim,Util,Vram;}
    static double Number(string line,string key){
        int i=line.IndexOf(key,StringComparison.Ordinal);
        if(i<0)return -1;i+=key.Length;
        int j=i;while(j<line.Length&&((line[j]>='0'&&line[j]<='9')||line[j]=='.'))j++;
        double n;
        return j>i&&j-i<=18&&(j==line.Length||line[j]==' '||line[j]=='x')&&
            double.TryParse(line.Substring(i,j-i),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out n)?n:-1;
    }
    static DateTime Stamp(string line){
        DateTime t;
        return line.Length>25&&line[0]=='['&&DateTime.TryParseExact(line.Substring(1,23),"yyyy-MM-dd HH:mm:ss.fff",
            CultureInfo.InvariantCulture,DateTimeStyles.AssumeLocal|DateTimeStyles.AdjustToUniversal,out t)?t:DateTime.MinValue;
    }
    static double Percentile(IEnumerable<double> values,double q=.5){
        var a=values.OrderBy(x=>x).ToArray();return a.Length==0?0:a[(int)Math.Ceiling(a.Length*q)-1];
    }
    // Never combine measurements across a focus change, stale gap or multiplier switch.
    internal static Insights Parse(TextReader reader,DateTime start,DateTime end,DateTime origin,int target=0){
        return Parse(Lines(reader),start,end,origin,target);
    }
    static IEnumerable<string> Lines(TextReader r){
        string line;while((line=r.ReadLine())!=null)yield return line;
    }
    static Insights Parse(IEnumerable<string> rows,DateTime start,DateTime end,DateTime origin,int target){
        var segment=new List<Point>();var batches=new List<SessionHistory.Batch>();var usable=new List<Point>();
        int lastSample=-1;
        bool interrupted=false;
        foreach(string line in rows){
            bool batch=line.Contains("[FLIP-METERING] window ");
            if(!batch&&!line.Contains("[GPU-PERF] sample="))continue;
            var at=Stamp(line);
            if(at<start||at>end||at<end.AddMinutes(-3))continue;
            if(batch){
                SessionHistory.Batch reading;
                if(SessionHistory.Batch.TryRead(line,at,out reading))batches.Add(reading);
                continue;
            }
            int sample=Game.TelemetryInt(line,"sample");
            if(sample<0||sample<=lastSample)return null;
            bool missing=lastSample>=0&&sample!=lastSample+1;
            lastSample=sample;
            int m=Game.Evidence(line);
            double gpu=Number(line," latency_gpu_ms="),sim=Number(line," latency_sim_ms="),util=Number(line," gpu_pct=");
            if(!line.Contains(" latency_state=fresh ")||Game.TelemetryInt(line,"foreground")!=1||
                m==0||gpu<=0||gpu>500||sim<0||sim>500||util<0||util>100){
                segment.Clear();interrupted=true;continue;
            }
            if(segment.Count>0){
                var last=segment.Last();double gap=(at-last.At).TotalSeconds;
                if(missing||gap<.5||gap>2.25||last.Factor!=m){segment.Clear();interrupted=true;}
            }
            double total=Number(line," vram_total_bytes="),used=Number(line," vram_used_bytes=");
            segment.Add(new Point{At=at,Factor=(int)m,Gpu=gpu,Sim=sim,Util=util,Vram=total>0&&used>0&&used<=total?100*used/total:0});
            if(segment.Count>=30){
                // Leave a two-sample margin at both ends and retain the last good window when tabbed out.
                DateTime through=segment[segment.Count-3].At;
                if((through-segment[2].At).TotalSeconds<30)continue;
                var recent=segment.Where(x=>x.At>through.AddSeconds(-30)&&x.At<=through).ToList();
                if(recent.Count>=25){usable=recent;interrupted=false;}
            }
        }
        if(usable.Count==0)return null;
        var first=usable.First();var lastAt=usable.Last().At;var windowStart=lastAt.AddSeconds(-30);
        var rates=SessionHistory.Batch.DistinctReadings(batches)
            .Where(x=>x.Factor==first.Factor&&x.At<=lastAt&&(x.At-windowStart).TotalSeconds>=300/x.Rate)
            .Select(x=>x.Rate).ToArray();
        return new Insights{Target=target,Interrupted=interrupted,End=lastAt,Samples=usable.Count,Factor=first.Factor,
            FromMs=(windowStart-origin).TotalMilliseconds,ToMs=(lastAt-origin).TotalMilliseconds,
            Gpu=Percentile(usable.Select(x=>x.Gpu)),Sim=Percentile(usable.Select(x=>x.Sim)),
            P90=Percentile(usable.Select(x=>x.Gpu),.90),Util=Percentile(usable.Select(x=>x.Util)),
            Vram=Percentile(usable.Select(x=>x.Vram)),BatchFps=Percentile(rates),Batches=rates.Length,
            HitRate=target<=0?-1:rates.Length==0?0:100.0*rates.Count(x=>x>=target)/rates.Length};
    }
    // A missing log can still leave a labelled CSV preview. An explicit
    // conflict must never fall through to that less certain path.
    sealed class Launch {
        internal DateTime Enabled,Origin;
        internal bool Invalid;
        internal IEnumerable<string> Check(IEnumerable<string> lines,int pid,DateTime start,DateTime end,bool header){
            bool seen=false,clock=false;
            foreach(string line in lines){
                if(line.Contains("[GPU-PERF] enabled ")){
                    var time=Stamp(line);
                    if(seen||Game.TelemetryInt(line,"pid")!=pid||time<start.AddSeconds(-1)||time>start.AddSeconds(120)||
                        time>end||!header&&time!=Enabled)Invalid=true;
                    seen=true;Enabled=time;
                }
                if(line.Contains("[PERF] ")&&line.Contains("rtx-encore_perf.csv: QPC frequency")){
                    var time=Stamp(line);
                    if(clock||time<start||time>start.AddMinutes(10)||time>end||!header&&time!=Origin)Invalid=true;
                    clock=true;Origin=time;
                }
                if(Invalid)yield break;
                yield return line;
            }
        }
    }
    internal static bool Read(FileStream stream,long size,int pid,DateTime start,DateTime end,CancellationToken token,
        int target,out DateTime origin,out Insights scene){
        var launch=new Launch();
        scene=null;
        Action skip=delegate{launch.Invalid=true;};
        var header=SessionHistory.Block(stream,0,(int)Math.Min(size,384*1024),token,skip);
        foreach(var line in launch.Check(header,pid,start,end,true)){}
        origin=launch.Origin;
        if(launch.Invalid)return false;
        foreach(int cap in new[]{256*1024,1024*1024}){
            int bytes=(int)Math.Min(size,cap);
            var rows=SessionHistory.Block(stream,size-bytes,bytes,token,skip);
            var result=Parse(launch.Check(rows,pid,start,end,false),start,end,origin,target);
            if(launch.Invalid)return false;
            if(launch.Enabled==DateTime.MinValue||origin==DateTime.MinValue){
                origin=DateTime.MinValue;
                return true;
            }
            if(result!=null||bytes==size){scene=result;break;}
        }
        return true;
    }
}
