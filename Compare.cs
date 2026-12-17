using System;
using System.Collections.Generic;
using System.Globalization;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.IO;
using System.Linq;
using System.Text;

// Watch only the foreground Encore game. The CSV alone doesn't tell us whether NR ran.
sealed class Compare {
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint id);
    public static Game Focus(IEnumerable<Game> games){
        uint id;GetWindowThreadProcessId(GetForegroundWindow(),out id);
        if(id==0)return null;
        try{
            using(var p=Process.GetProcessById((int)id)){
                string name=p.ProcessName+".exe";
                return games.FirstOrDefault(g=>!g.Deferred&&g.HasEncore&&!g.Incomplete&&!g.Blocked&&g.Info.Eligible&&
                    string.Equals(Path.GetFileName(g.Exe),name,StringComparison.OrdinalIgnoreCase)&&
                    string.Equals(g.Exe,p.MainModule.FileName,StringComparison.OrdinalIgnoreCase));
            }
        }catch{return null;}
    }
    public static TrialResult Sample(TextReader reader,int target,string size,List<double> history=null){
        var frames=new Queue<Tuple<double,int>>();
        double duration=0,previousTime=0;int previous=-1;
        string line;
        while((line=reader.ReadLine())!=null){
            if(reader.Peek()<0&&line.Split(',').Length<11)break;
            var f=line.Split(',');
            int index,m;double dt,time;
            if(f.Length<11||!int.TryParse(f[0],out index)||!int.TryParse(f[3],out m)||m<2||m>6||
                !double.TryParse(f[1],NumberStyles.Float,CultureInfo.InvariantCulture,out time)||!(time>=0&&time<1e12)||
                !double.TryParse(f[2],NumberStyles.Float,CultureInfo.InvariantCulture,out dt)||!(dt>0&&dt<=2000)||
                f[5]!="dlssg-getstate"){
                frames.Clear();previous=-1;duration=0;continue;
            }
            if(previous>=0&&(index!=previous+1||Math.Abs(time-previousTime-dt)>1)){
                frames.Clear();duration=0;
            }
            previous=index;previousTime=time;
            duration+=dt;frames.Enqueue(Tuple.Create(dt,m));
            if(history!=null&&duration>=30000){
                if(frames.Count>=300)history.Add(1000*frames.Count/duration);
                frames.Clear();duration=0;continue;
            }
            while(frames.Count>1&&duration-frames.Peek().Item1>=30000)duration-=frames.Dequeue().Item1;
        }
        if(frames.Count<300||duration<29950)return null;
        var result=TrialResult.Measure(frames.Select(x=>x.Item1).ToList(),1,target,"Encore",size);
        result.Output=1000*frames.Sum(x=>x.Item2)/duration;
        result.MaxFactor=frames.Max(x=>x.Item2);
        return result;
    }
    public static string History(Game game){
        string dir=game.At("rtx-encore-logs");
        if(!Directory.Exists(dir))return "Play a scene to measure real FPS and frame pacing.";
        Game.CheckPath(dir);
        var f=new DirectoryInfo(dir).GetFiles("*perf*.csv").OrderByDescending(x=>x.LastWriteTimeUtc).FirstOrDefault();
        if(f==null||(f.Attributes&FileAttributes.ReparsePoint)!=0)return "No prior frame timing.";
        var rates=new List<double>();
        using(var stream=new FileStream(f.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
            if(stream.Length>8*1024*1024)stream.Seek(-8*1024*1024,SeekOrigin.End);
            using(var r=new StreamReader(stream)){
                if(stream.Position!=0)r.ReadLine();
                Sample(r,0,"",rates);
            }
        }
        if(rates.Count==0)return "Waiting for 30 seconds of uninterrupted generation during gameplay.";
        rates.Sort();
        int n=rates.Count,hz=Lossless.Nominal(Benchmark.Rate());
        double median=(rates[n/2]+rates[(n-1)/2])/2;
        string recommendation=median*.9<Math.Max(hz/4.0,Math.Min(60,hz))?
            "Leave NR off. There is little headroom at "+hz+" Hz.":"There may be room for NR. Compare both modes before deciding.";
        return "Earlier gameplay   /   "+n+" × 30 s   /   "+median.ToString("F1")+" median real FPS\n"+recommendation+
            "\nTiming alone cannot identify the active model or measure the cost of NR.";
    }
    static TrialResult Read(Game g,int target,string size){
        string folder=g.At("rtx-encore-logs");
        Game.CheckPath(folder);
        var f=new DirectoryInfo(folder).GetFiles("*perf*.csv").OrderByDescending(x=>x.LastWriteTimeUtc).FirstOrDefault();
        if(f==null||(f.Attributes&FileAttributes.ReparsePoint)!=0||DateTime.UtcNow-f.LastWriteTimeUtc>TimeSpan.FromSeconds(6))return null;
        using(var stream=new FileStream(f.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
            if(stream.Length>4*1024*1024)stream.Seek(-4*1024*1024,SeekOrigin.End);
            using(var reader=new StreamReader(stream)){if(stream.Position!=0)reader.ReadLine();return Sample(reader,target,size);}
        }
    }
    public static bool Worth(TrialResult off,TrialResult on){
        return off!=null&&on!=null&&TrialResult.Comparable(off,on)&&on.Render>=Math.Max(Math.Min(60,on.Hz),on.Hz/4.0)&&
            on.Output>=on.Hz*.95&&on.Render>=off.Render*.90&&on.Low>=Math.Max(Math.Min(40,on.Hz*.65),off.Low*.85)&&on.Tail<=off.Tail*1.20;
    }
    public static string Verdict(TrialResult off,TrialResult on){
        if(off==null||on==null||!TrialResult.Comparable(off,on))return "Need matched samples with Neural Rendering off and on.";
        string choice=Worth(off,on)?"NR fits your target. Keep it if you like the image.":"Leave NR off for smoother play.";
        return choice+"  "+(on.Render/off.Render-1).ToString("+0%;-0%;0%")+" real FPS at a "+on.Hz+" Hz target.";
    }
    static string Stats(string label,TrialResult row){
        return label+"   "+row.Render.ToString("F0")+" real FPS    /    "+row.Low.ToString("F0")+" low    /    "+row.Tail.ToString("F1")+" ms P99    /    "+row.Output.ToString("F0")+" est. FPS";
    }
    string key;
    bool? current;
    int target;
    DateTime started,last,first;
    TrialResult off,on;
    public string Progress="Play the same scene for about 40 seconds per mode. Switch NR once after the chime.";
    public string Result="";
    readonly Game game;
    string Report{
        get{
            uint id;
            if(!uint.TryParse(game.AppId,out id))throw new IOException("No profile ID.");
            return Path.Combine(RuntimeSet.Home,"Benchmarks","Neural-"+id+".txt");
        }
    }
    public Compare(Game g){
        game=g;
        try{
            string p=Report;
            if(File.Exists(p)&&new FileInfo(p).Length<4096){
                Game.CheckPath(Path.GetDirectoryName(p));
                if((File.GetAttributes(p)&FileAttributes.ReparsePoint)==0)Result=File.ReadAllText(p);
            }
        }catch{}
    }
    public void Reset(){
        key=null;off=on=null;current=null;Result="";
        Progress="Ready. Focus the game and keep the same scene for 40 seconds per mode.";
    }
    void Save(){
        string file=Report;
        Directory.CreateDirectory(Path.GetDirectoryName(file));Game.CheckPath(Path.GetDirectoryName(file));
        string part=file+"."+Guid.NewGuid().ToString("N");
        try{
            File.WriteAllText(part,Result);
            if(File.Exists(file))File.Replace(part,file,null);else File.Move(part,file);
        }finally{if(File.Exists(part))File.Delete(part);}
    }
    public void Pause(){current=null;}
    public static bool? Mode(Live s){
        if(s==null||s.superResolution==null||s.superResolution.state!="active"||s.frameGeneration==null||
            s.frameGeneration.state!="active"||s.neuralRendering==null||s.smoothMotion!=null&&s.smoothMotion.state=="active")return null;
        if(s.neuralRendering.state=="active")return true;
        if(s.neuralRendering.state=="off"||s.neuralRendering.state=="disabled"||
            s.neuralRendering.state=="inactive"&&s.neuralRendering.reason=="disabled")return false;
        return null;
    }
    public string Tick(){
        var s=Live.Read(game);
        var mode=Mode(s);
        var now=DateTime.UtcNow;
        if(!mode.HasValue||!s.Running(game)||s.superResolution.output==null||s.superResolution.output.Length!=2||
            s.superResolution.render==null||s.superResolution.render.Length!=2){
            Pause();Progress="Waiting for live DLSS, Frame Generation and a known NR state during gameplay.";return null;
        }
        string size=s.Resolution();
        string session=s.process.id+"|"+s.process.startedAt+"|"+size+"|"+s.api+"|"+s.superResolution.preset+"|"+s.frameGeneration.mode;
        if(key!=session||(off==null||on==null)&&first!=default(DateTime)&&now-first>TimeSpan.FromMinutes(4)){
            string previous=Result;
            Reset();key=session;first=now;target=Lossless.Nominal(Benchmark.Rate());
            if(previous.Contains("\nOFF"))Result=previous;
        }
        if(on!=null&&off!=null){Progress="Comparison complete. Choose Retest for another scene.";return null;}
        if(current!=mode||now-last>TimeSpan.FromSeconds(6)){current=mode;started=now;}
        last=now;
        if((mode.Value?on:off)!=null){Progress="First sample saved. Toggle Neural Rendering once in the same scene.";return null;}
        int elapsed=(int)(now-started).TotalSeconds;
        string label=mode.Value?"ON":"OFF";
        if(elapsed<38){Progress="Measuring NR "+label+"    /    "+(38-elapsed)+" s left. Stay in the game.";return null;}
        TrialResult row=Read(game,target,size);
        var check=Live.Read(game);
        if(row==null||Mode(check)!=mode||!check.Running(game)||check.process.id!=s.process.id||check.Resolution()!=size||
            Focus(new[]{game})==null){Progress="Waiting for 30 seconds of continuous foreground frame timing.";Pause();return null;}
        if(mode.Value)on=row;else off=row;
        if(off!=null&&on!=null){
            string verdict=Verdict(off,on);
            Result=verdict+"\n"+Stats("OFF",off)+"\n"+Stats("ON  ",on)+"\n"+DateTime.Now.ToString("g")+"    /    "+size;
            Progress="Comparison complete. Choose Retest for another scene.";Save();
            return verdict+(mode.Value&&!Worth(off,on)?" "+Neural.Shortcuts(game,true)+" to turn NR off.":"");
        }
        Result=Stats(label,row);
        string hotkey=Neural.Shortcuts(game,true);
        Progress="First sample saved. "+hotkey+" once, then play the same scene for 40 seconds.";
        return Progress;
    }
}
