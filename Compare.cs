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
    public static TrialResult Sample(TextReader reader,int target,string size,List<double> history=null,bool guard=false){
        int durationMs=guard?8000:30000;
        var frames=new Queue<Tuple<double,int>>();
        double duration=0,previousTime=0;int previous=-1;
        string line;
        while((line=reader.ReadLine())!=null){
            if(reader.Peek()<0&&line.Split(',').Length<11)break;
            var f=line.Split(',');
            int index,m;double dt,time;
            if(f.Length<11||!int.TryParse(f[0],out index)||!int.TryParse(f[3],out m)||m<(guard?1:2)||m>6||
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
            while(frames.Count>1&&duration-frames.Peek().Item1>=durationMs)duration-=frames.Dequeue().Item1;
        }
        if(guard)return frames.Count>=32&&duration>=durationMs-50?new TrialResult{Render=1000*frames.Count/duration}:null;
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
    internal static long Cursor(Game g){
        string folder=g.At("rtx-encore-logs");
        Game.CheckPath(folder);
        var f=new DirectoryInfo(folder).GetFiles("*perf*.csv").OrderByDescending(x=>x.LastWriteTimeUtc).FirstOrDefault();
        return f==null?0:f.Length;
    }
    internal static TrialResult Read(Game g,int target,string size,long offset,bool guard=false){
        string folder=g.At("rtx-encore-logs");
        Game.CheckPath(folder);
        var f=new DirectoryInfo(folder).GetFiles("*perf*.csv").OrderByDescending(x=>x.LastWriteTimeUtc).FirstOrDefault();
        if(f==null||(f.Attributes&FileAttributes.ReparsePoint)!=0||DateTime.UtcNow-f.LastWriteTimeUtc>TimeSpan.FromSeconds(6))return null;
        using(var stream=new FileStream(f.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
            if(offset>=stream.Length)return null;
            stream.Seek(Math.Max(offset,stream.Length-(guard?192*1024:4*1024*1024)),SeekOrigin.Begin);
            using(var reader=new StreamReader(stream)){if(stream.Position!=0)reader.ReadLine();return Sample(reader,target,size,null,guard);}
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
    string session,context,locked,stopped;
    bool? current,expected,winner,original;
    bool swapped;
    int target;
    DateTime started,last,switched,first,ackStamp;
    long offset;
    TrialResult off,on;
    public string Progress="Ready. Play normally with DLSS and FG on. Both passes run automatically.";
    public string Result="";
    internal bool? Selected { get {return winner;} }
    internal bool Matches(Live s){return locked==Profile(s,240);}
    public bool InProgress {get{return original.HasValue;}}
    readonly Game game;
    string Report{
        get{
            uint id;
            if(!uint.TryParse(game.AppId,out id))throw new IOException("No profile ID.");
            return Path.Combine(RuntimeSet.Home,"Benchmarks","AutoNR-"+id+".txt");
        }
    }
    public Compare(Game g){
        game=g;
        string p=Report;
        if(File.Exists(p)&&new FileInfo(p).Length<4096){
            Game.CheckPath(Path.GetDirectoryName(p));
            if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)throw new IOException("Linked result file.");
            var lines=File.ReadAllLines(p);
            if(lines.Length>=3&&lines[0].Length==64&&(lines[1]=="1"||lines[1]=="0")){
                locked=lines[0];winner=lines[1]=="1";Result=String.Join("\n",lines.Skip(2));
                Progress="Saved for this game. Use Retest NR to compare again.";
            }
        }
    }
    public void Reset(){
        if(InProgress||AutoNR.Pending(game)!=null){Progress="Finish the active comparison or close the game to restore first.";return;}
        if(File.Exists(Report))File.Delete(Report);
        ClearPasses();session=context=locked=stopped=null;winner=null;Result="";
        Progress="Queued. Play normally. FrameDeck will test both modes.";
    }
    void ClearPasses(){
        off=on=null;expected=original=current=null;first=DateTime.MinValue;swapped=false;
    }
    public void Recovered(){ClearPasses();session=null;Progress="Previous setting restored. A new session can be tested.";}
    void Save(bool keep){
        string file=Report;
        Directory.CreateDirectory(Path.GetDirectoryName(file));Game.CheckPath(Path.GetDirectoryName(file));
        string part=file+"."+Guid.NewGuid().ToString("N");
        try{
            File.WriteAllText(part,context+"\n"+(keep?"1":"0")+"\n"+Result);
            if(File.Exists(file))File.Replace(part,file,null);else File.Move(part,file);
        }finally{if(File.Exists(part))File.Delete(part);}
        locked=context;winner=keep;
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
    internal static string Profile(Live s,int hz){
        string description=hz+"|"+s.Resolution()+"|"+s.api+"|"+s.superResolution.preset+"|"+s.superResolution.dll+"|"+
            s.frameGeneration.mode+"|"+s.frameGeneration.dll+"|"+s.neuralRendering.dll+"|"+
            (s.gpu==null?"":s.gpu.architecture+"|"+s.gpu.driver);
        using(var sha=System.Security.Cryptography.SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(description))).Replace("-","");
    }
    string Stop(string why){
        stopped=session;Pause();Progress=why+(InProgress?" Original NR is queued for recovery on exit.":"");
        return Progress;
    }
    // A test seam for a synthetic clock, status stream and shortcut acknowledgement.
    internal Func<Live,bool,bool> Send {get;set;}
    internal Func<TrialResult> Fixture {get;set;}
    bool Switch(Live s,bool from,DateTime now){
        if(!original.HasValue){
            AutoNR.Begin(game,from);original=from;
        }
        bool sent;
        try{sent=Send==null?AutoNR.Press(game,s,from):Send(s,from);}
        catch(Exception ex){Stop(ex.Message);throw;}
        if(!sent){
            Progress="Waiting for foreground gameplay with modifier keys released.";return false;
        }
        expected=!from;switched=now;ackStamp=s.Stamp;current=null;
        Progress="Checking that Encore switched NR "+(expected.Value?"on":"off")+"…";
        return true;
    }
    string Finish(bool keep){
        Result="NR "+(keep?"ON":"OFF")+"   /   "+(on.Render/off.Render-1).ToString("+0%;-0%;0%")+" real FPS   /   "+on.Hz+" Hz target\n"+
            Stats("OFF",off)+"\n"+Stats("ON  ",on)+"\n"+DateTime.Now.ToString("g")+"    /    "+on.Size;
        Save(keep);AutoNR.Clear(game);ClearPasses();
        Progress="Saved and verified. F8 overrides this choice. Retest NR runs a new comparison.";
        return keep?"NR on • The effect fits your performance target.":"NR off • Prioritizing frame rate and pacing.";
    }
    public string Tick(){
        if(!AutoNR.Enabled||!Neural.Enrolled||!Neural.Managed(game)||!Neural.Eligible(game))return null;
        var s=Live.Read(game);
        if(s==null||!s.Running(game)){Pause();return null;}
        var input=Neural.Settings(game);
        if(!AutoNR.Bound(input)){Pause();Progress="F8 isn't assigned to NR. Check for a shortcut conflict.";return null;}
        return Advance(s,DateTime.UtcNow,AutoNR.Saved(input));
    }
    internal string Advance(Live s,DateTime now,bool? saved){
        string id=s.process.id+"|"+s.process.startedAt;
        if(id==stopped)return null;
        if(session!=id){
            ClearPasses();session=id;context=null;
            target=Fixture==null?Lossless.Nominal(Benchmark.Rate()):240;
            if(AutoNR.Pending(game)!=null){
                original=AutoNR.Pending(game);
                return Stop("Previous test interrupted.");
            }
        }
        bool? mode=Mode(s);
        if(expected.HasValue&&(now-switched).TotalSeconds>28)return Stop("Encore did not confirm the switch. No repeat shortcut sent.");
        if(!mode.HasValue||s.superResolution.output==null||s.superResolution.output.Length!=2||
           s.superResolution.render==null||s.superResolution.render.Length!=2){
            Pause();Progress="Waiting for live DLSS, Frame Generation and a usable NR runtime.";return null;
        }
        string profile=Profile(s,target);
        if(profile==locked&&!InProgress){
            Progress=mode==winner?"Saved NR choice active. No retest needed.":"Manual override respected. Choose Retest NR to resume.";
            return null;
        }
        if(context!=profile){
            if(InProgress)return Stop("Render settings changed. Unmatched samples discarded.");
            ClearPasses();context=profile;
        }
        if(expected.HasValue){
            if(mode!=expected||saved!=expected||s.Stamp<=ackStamp&&Fixture==null)return null;
            expected=null;current=null;swapped=true;
        }
        if(saved!=mode){Pause();Progress="Waiting for the saved switch and live NR state to agree.";return null;}
        if(first==DateTime.MinValue)first=now;
        if((now-first).TotalMinutes>4){
            if(InProgress)return Stop("Test expired.");
            first=now;Pause();off=on=null;
        }
        bool enabled=mode.Value;
        if(off!=null&&on!=null){
            bool keep=Worth(off,on);
            if(enabled==keep)return Finish(keep);
            Switch(s,enabled,now);return null;
        }
        if(InProgress&&mode==original&&swapped){
            AutoNR.Clear(game);ClearPasses();return Stop("Manual override respected.");
        }
        if((enabled?on:off)!=null){
            Switch(s,enabled,now);return null;
        }
        if(current!=mode||now-last>TimeSpan.FromSeconds(6)){
            current=mode;started=now;offset=Fixture==null?Cursor(game):0;
        }
        last=now;
        int elapsed=(int)(now-started).TotalSeconds;
        if(elapsed<38){
            Progress="Pass "+(off==null&&on==null?"1":"2")+" of 2   /   NR "+(enabled?"on":"off")+"   /   "+(38-elapsed)+" s left";
            return null;
        }
        TrialResult row;
        if(Fixture!=null)row=Fixture();
        else{
            row=Read(game,target,s.Resolution(),offset);
            var check=Live.Read(game);
            if(Mode(check)!=mode||!check.Running(game)||check.process.id!=s.process.id||Profile(check,target)!=context||
               Focus(new[]{game})==null||AutoNR.Saved(Neural.Settings(game))!=mode){Pause();return null;}
        }
        if(row==null){Progress="Waiting for 30 continuous seconds of frame timing.";Pause();return null;}
        if(enabled)on=row;else off=row;
        if(on!=null&&off!=null&&Worth(off,on)==enabled)return Finish(enabled);
        Result=Stats(enabled?"ON":"OFF",row);
        Switch(s,enabled,now);return null;
    }
}
