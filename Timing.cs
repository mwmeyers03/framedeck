using System;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

// Seconds, frame counts and per-frame milliseconds are kept separate throughout.
public class TrialResult {
    public int Mode, Frames, Hz, MinFactor, MaxFactor;
    public bool HasCoverage;
    public double Coverage;
    public string GPU, Size, Label, Date;
    public double GpuBusy=-1,HotThread=-1,Vram=-1;
    public double Render, Low, Tail, Output, Stalls, Cost, Util;
    public static string Name(int mode){return mode==1?"Off":mode==5?"Game":mode+"x";}
    // Distribute a frame across the one-second boundaries it spans. This prevents
    // boundary rounding from classifying a constant 60 × 4 stream as alternating
    // 59/61 source FPS. Credit only the multiplier observed for that frame.
    internal static double RequiredBase(int hz){return Math.Max(Math.Min(60,hz),hz/4.0);}
    static double TargetCoverage(List<double> values,int mode,int hz,IList<int> factors){
        double elapsed=0,source=0,output=0;
        int bins=0,met=0;
        double floor=RequiredBase(hz);
        for(int i=0;i<values.Count;i++){
            double dt=values[i],remaining=dt;
            int m=factors==null?mode:factors[i];
            while(remaining>1e-8){
                double part=Math.Min(1000-elapsed,remaining);
                remaining-=part;elapsed+=part;source+=part/dt;output+=m*part/dt;
                if(elapsed>=1000-1e-8){
                    bins++;
                    if(source+1e-6>=floor&&output+1e-6>=hz)met++;
                    elapsed=source=output=0;
                }
            }
        }
        // CSV timestamps can drift by a few milliseconds over a 30 s pass.
        if(elapsed>=950){
            bins++;
            if(source*1000/elapsed+1e-6>=floor&&output*1000/elapsed+1e-6>=hz)met++;
        }
        return bins==0?0:100.0*met/bins;
    }
    public static TrialResult Measure(List<double> values,int mode,int hz,string gpu,string size,IList<int> factors=null){
        if(values.Count<300||values.Sum()<29500||values.Any(x=>x<=0||x>2000||double.IsNaN(x)))
            throw new InvalidDataException("Need 30 continuous seconds and at least 300 valid frames. Repeat this pass.");
        if(factors!=null&&(factors.Count!=values.Count||factors.Any(x=>x<1||x>6)))
            throw new InvalidDataException("Incomplete frame generation timing.");
        double avg=values.Average();
        double[] ordered=values.OrderByDescending(x=>x).ToArray();
        int worst=(int)Math.Ceiling(values.Count/100.0);
        bool known=hz>0&&(factors!=null||mode>=1&&mode<=4);
        return new TrialResult{Mode=mode,Hz=hz,Frames=values.Count,Label=Name(mode),GPU=gpu,Size=size,
            HasCoverage=known,Coverage=known?TargetCoverage(values,mode,hz,factors):0,
            Render=1000/avg,Low=1000/ordered.Take(worst).Average(),Tail=ordered[worst-1],
            Stalls=values.Count(x=>x>Math.Max(33.33,avg*2))*100.0/values.Count,
            Output=factors==null?mode*1000/avg:1000*factors.Average()/avg,Cost=-1,Util=-1,Date=DateTime.UtcNow.ToString("u")};
    }
    public static bool Comparable(TrialResult a,TrialResult b){
        return String.Equals(a.GPU,b.GPU,StringComparison.OrdinalIgnoreCase)&&a.Size==b.Size&&a.Hz==b.Hz;
    }
    public static string Reject(TrialResult b,TrialResult r){
        if(!Comparable(b,r))return "Different GPU, resolution or refresh target";
        if(r.Mode==1)return "";
        if(r.Mode==5&&r.MinFactor>=r.MaxFactor)return "No variation seen";
        if(r.Render<40||r.Low<25)return "Slow real frames";
        if(r.Render<b.Render*.80||r.Low<b.Low*.80)return "Real FPS loss >20%";
        if(r.Tail>1.30*b.Tail||r.Stalls>b.Stalls+1.0)return "Frame spikes";
        return "";
    }
    public double Score(){
        double hz=Math.Max(30,Hz);
        // Effective output is a ceiling, not measured scanout. Give real frames and stalls independent weight.
        double output=Math.Min(Output,hz)/hz;
        double target=Math.Min(hz,90);
        return 55*output+22*Math.Min(Render,target)/target+23*Math.Min(Low,target)/target
            -Math.Min(18,Stalls*3)-2.5*(Output/Render-1);
    }
    public static TrialResult Pick(List<TrialResult> trials){
        var baseline=trials.SingleOrDefault(x=>x.Mode==1);
        if(baseline==null||!trials.Any(x=>x.Mode>1&&Comparable(x,baseline)))return null;
        var best=baseline;
        foreach(var row in trials.OrderBy(x=>x.Mode)){
            if(Reject(baseline,row)!="")continue;
            if(row.Score()>best.Score()+3)best=row;
        }
        return best;
    }
}
class FrameReader {
    readonly string exe;
    readonly int mode;
    int hz;
    internal void Retarget(int rate){
        if(armed||Result!=null||rate<30||rate>600)throw new InvalidOperationException();
        hz=rate;
    }
    readonly string file;
    long position;
    string partial="",gpu="",size="";
    int session,seq=-1;
    bool matching,armed;
    double warmup,elapsed,fg;
    int costCount;
    int[] counts=new int[7];
    readonly List<int> factors=new List<int>();
    List<double> times=new List<double>(),util=new List<double>();
    public bool Ready{get{return matching&&session>0&&size.Length>0;}}
    public int Target{get{return hz;}}
    public int Pid{get{return session;}}
    internal long Signals {get;private set;}
    public double Seconds{get{return elapsed/1000;}}
    public bool Recording{get{return armed;}}
    public string Problem="";
    public TrialResult Result;
    static readonly Regex header=new Regex(@"^# =+ session\s+pid\s+(\d+)\s+exe\s+(.+?)\s+started\s+.+?\s+gpu\s+(.+)$",RegexOptions.IgnoreCase);
    static readonly Regex dimensions=new Regex(@"\b(\d{3,5})\s*[xX]\s*(\d{3,5})\b");
    static readonly Regex utilPattern=new Regex(@"\bgpu\s+([\d.]+)%");
    static readonly Regex white=new Regex(@"\s+");
    public FrameReader(string path,string process,int factor,int refresh){
        file=path;exe=process;mode=factor;hz=refresh;
        if(File.Exists(file)){Safe();position=new FileInfo(file).Length;}
    }
    void Safe(){
        Game.CheckPath(Path.GetDirectoryName(file));
        if((File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)throw new IOException("Linked timing file refused.");
    }
    public void Poll(){
        if(Result!=null||!File.Exists(file))return;
        Safe();
        using(var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
            if(stream.Length<position){position=0;matching=false;session=0;partial="";Fail("Timing log restarted. Wait for the next game launch.");}
            if(stream.Length-position>16*1024*1024)throw new IOException("Timing data arrived too late. Restart the benchmark.");
            stream.Position=position;
            using(var reader=new StreamReader(stream,Encoding.UTF8)){
                string text=partial+reader.ReadToEnd();
                position=stream.Position;
                var lines=text.Split('\n');partial=lines.Last();
                if(partial.Length>8192)throw new InvalidDataException("Unexpected timing format.");
                for(int i=0;i<lines.Length-1&&Result==null;i++)Line(lines[i].Trim());
            }
        }
    }
    public void Arm(){
        if(!Ready)throw new IOException("Wait for the game to enter a DLSS scene.");
        times.Clear();factors.Clear();util.Clear();elapsed=fg=warmup=0;costCount=0;Array.Clear(counts,0,counts.Length);seq=-1;armed=true;Problem="";Result=null;
    }
    public void Fail(string error){armed=false;Problem=error;}
    static bool Number(string s,out double d){
        return double.TryParse(s,NumberStyles.Float,CultureInfo.InvariantCulture,out d)&&!Double.IsNaN(d)&&!Double.IsInfinity(d);
    }
    public void Line(string line){
        if(line.Length==0||Result!=null)return;
        if(line.StartsWith("# ===")&&line.Contains("session")){
            if(armed)Fail("Session changed during measurement.");
            var m=header.Match(line);
            matching=m.Success&&Path.GetFileName(m.Groups[2].Value.Trim('"')).Equals(exe,StringComparison.OrdinalIgnoreCase);
            size="";session=0;
            if(matching){int.TryParse(m.Groups[1].Value,out session);gpu=m.Groups[3].Value.Trim();}
            return;
        }
        if(!matching)return;
        if(line.StartsWith("# context")){
            var matches=dimensions.Matches(line);
            if(matches.Count>0){
                // The SR output and FG output share the display dimensions. Use the largest pixel area.
                var d=matches.Cast<Match>().OrderByDescending(x=>(long)int.Parse(x.Groups[1].Value)*int.Parse(x.Groups[2].Value)).First();
                string value=d.Groups[1].Value+"x"+d.Groups[2].Value;
                if(armed&&value!=size)Fail("Output resolution changed. Repeat at the same resolution.");
                size=value;
            }
            return;
        }
        if(line.StartsWith("# end")){
            matching=false;if(armed)Fail("Game exited before the pass finished.");return;
        }
        if(line.StartsWith("# vulkan")||line.StartsWith("# cap")){
            matching=false;Fail("No supported timing data. Use DX12 and restart the game.");return;
        }
        if(!armed&&(!Ready||!Char.IsDigit(line[0])))return;
        if(line.StartsWith("# second")){
            var m=utilPattern.Match(line);double v;
            if(m.Success&&Number(m.Groups[1].Value,out v)&&v>=0&&v<=100)util.Add(v);return;
        }
        if(line.StartsWith("#"))return;
        var fields=white.Split(line);int frame,n;double dt,cost;
        if(fields.Length<6||!int.TryParse(fields[0],out frame)||!Number(fields[2],out dt)||dt<=0||dt>2000){
            if(armed)Fail("Gap or invalid frame. Repeat during continuous gameplay.");
            return;
        }
        if(!armed){
            int generated;
            if(frame>0&&!line.Contains("orphan")&&(fields[5]=="-"?mode==1:int.TryParse(fields[5],out generated)&&generated>=0&&generated<=5&&(mode==5||generated==mode-1)))Signals++;
            return;
        }
        if(seq<0&&frame==0)return;
        if(seq>=0&&frame!=seq+1){Fail("Missing or interleaved frames. Repeat this run.");return;}
        seq=frame;
        if(warmup<2000){warmup+=dt;return;}
        if(!int.TryParse(fields[5],out n)){if(fields[5]=="-")n=0;else{Fail("Unknown frame count.");return;}}
        if(n<0||n>5||(mode!=5&&n!=mode-1)||line.Contains("orphan")){Fail("Expected "+TrialResult.Name(mode)+", saw "+TrialResult.Name(n+1)+". Check the game menu or skip this pass.");return;}
        counts[n+1]++;factors.Add(n+1);
        times.Add(dt);elapsed+=dt;
        if(Number(fields[4],out cost)&&cost>=0){fg+=cost;costCount++;}
        if(elapsed>=30000){
            armed=false;
            try{Result=TrialResult.Measure(times,mode,hz,gpu,size,factors);}
            catch(InvalidDataException ex){Fail(ex.Message);return;}
            if(mode==5){
                // Require sustained use of multiple generated counts. An occasional reset is not enough.
                var seen=Enumerable.Range(2,5).Where(i=>counts[i]>=times.Count*.03).ToList();
                Result.MinFactor=seen.Count==0?0:seen.Min();Result.MaxFactor=seen.Count==0?0:seen.Max();
                Result.Output=1000.0*Enumerable.Range(1,6).Sum(i=>i*counts[i])/elapsed;
            }
            if(costCount>=times.Count*.8)Result.Cost=fg/costCount;
            if(util.Count>0)Result.Util=util.Average();
        }
    }
}
