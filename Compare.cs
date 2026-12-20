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
    // Most foreground windows aren't games. Reject unrelated suffixes
    // without allocating a basename for every installed executable.
    // Keep the original filename check for all possible matches.
    internal static bool SameName(string path,string name){
        if(path==null||name==null)return path==name;
        return path.EndsWith(name,StringComparison.OrdinalIgnoreCase)&&
            String.Equals(Path.GetFileName(path),name,StringComparison.OrdinalIgnoreCase);
    }
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint id);
    internal static Game MatchScaling(IEnumerable<Game> games,string path){
        var matches=games.Where(g=>g.Scaling!=null&&g.Scaling.Ready&&
            String.Equals(g.Scaling.File,path,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        return matches.Length==1?matches[0]:null;
    }
    // A name is only a hint to open the standalone Steam app. It is never
    // evidence of a renderer, gameplay, or permission to open a game process.
    internal static Game AppHint(IEnumerable<Game> games,string name){
        var matches=games.Where(g=>g.Scaling!=null&&(g.Scaling.Matched||g.Scaling.NeedsProof&&g.Scaling.Issue=="")&&
            SameName(g.Scaling.File,name)).Take(2).ToArray();
        if(matches.Length!=1)return null;
        var g0=matches[0];
        return g0.AutoScaleScope&&(g0.Scaling.ExternalOnly||g0.Scaling.NeedsProof)&&!g0.BrowseOnly&&!g0.Deferred&&!g0.RecompCrash?g0:null;
    }
    // The same basename can identify a regular renderer and a protected or
    // pending game. Never query a module path to disambiguate these cases.
    internal static bool RestrictedName(IEnumerable<Game> games,string name){
        return games.Any(g=>(g.Blocked||g.Info.Protected||g.QueuedForScaling!=null||g.Scaling!=null&&g.Scaling.ExternalOnly)&&
            (g.CouldRun(name)||SameName(g.Exe,name)||g.Scaling!=null&&SameName(g.Scaling.File,name)));
    }
    public static Game ExternalFocus(IEnumerable<Game> games,out string key){
        Game hint;
        return ExternalFocus(games,out key,out hint);
    }
    internal static Game ExternalFocus(IEnumerable<Game> games,out string key,out Game hint){
        hint=null;key=null;uint pid;var window=GetForegroundWindow();
        GetWindowThreadProcessId(window,out pid);
        if(pid==0)return null;
        try{
            using(var p=Process.GetProcessById((int)pid)){
                string name=p.ProcessName+".exe";
                var candidate=AppHint(games,name);
                if(candidate!=null){
                    if(GetForegroundWindow()==window){hint=candidate;key="external|"+pid;}
                    return null;
                }
                if(!games.Any(g=>g.Scaling!=null&&g.Scaling.Ready&&
                    SameName(g.Scaling.File,name)))return null;
                if(RestrictedName(games,name))return null;
                var game=MatchScaling(games,p.MainModule.FileName);
                if(game==null||p.HasExited||GetForegroundWindow()!=window)return null;
                key=pid+"|"+p.StartTime.ToUniversalTime().Ticks;
                return game;
            }
        }catch(InvalidOperationException){}catch(ArgumentException){}catch(System.ComponentModel.Win32Exception){}
        return null;
    }
    public static Game Focus(IEnumerable<Game> games){
        uint id;GetWindowThreadProcessId(GetForegroundWindow(),out id);
        if(id==0)return null;
        try{
            using(var p=Process.GetProcessById((int)id)){
                string name=p.ProcessName+".exe";
                return games.FirstOrDefault(g=>!g.BrowseOnly&&!g.Deferred&&g.HasEncore&&!g.Incomplete&&!g.Blocked&&g.Info.Eligible&&
                    SameName(g.Exe,name)&&
                    !RestrictedName(games,name)&&string.Equals(g.Exe,p.MainModule.FileName,StringComparison.OrdinalIgnoreCase));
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
        if(guard)return frames.Count>=32&&duration>=durationMs-50?new TrialResult{Render=1000*frames.Count/duration,
            MinFactor=frames.Min(x=>x.Item2),MaxFactor=frames.Max(x=>x.Item2)}:null;
        if(frames.Count<300||duration<29950)return null;
        var result=TrialResult.Measure(frames.Select(x=>x.Item1).ToList(),1,target,"Encore",size,frames.Select(x=>x.Item2).ToList());
        result.Output=1000*frames.Sum(x=>x.Item2)/duration;
        result.MinFactor=frames.Min(x=>x.Item2);
        result.MaxFactor=frames.Max(x=>x.Item2);
        return result;
    }
    public static string History(Game game){
        string dir=game.At("rtx-encore-logs");
        if(!Directory.Exists(dir))return "Play a scene to measure real FPS and frame pacing.";
        var f=TimingFile(game);
        if(f==null)return "No prior frame timing.";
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
        int n=rates.Count;
        double median=(rates[n/2]+rates[(n-1)/2])/2;
        return "Earlier gameplay   /   "+n+" × 30 s   /   "+median.ToString("F1")+" median real FPS"+
            "\nTiming alone cannot identify the active model or measure the cost of NR.";
    }
    static FileInfo TimingFile(Game g){
        var file=new FileInfo(g.At(@"rtx-encore-logs\rtx-encore_perf.csv"));
        if(!file.Exists||(file.Attributes&(FileAttributes.ReparsePoint|FileAttributes.Offline))!=0)return null;
        Game.CheckPath(file.DirectoryName);
        return file;
    }
    internal static long Cursor(Game g){
        var file=TimingFile(g);return file==null?0:file.Length;
    }
    // File replacement and truncation can both leave a longer CSV at the same path.
    // Check the Windows file ID and a short byte anchor preceding the sample.
    [StructLayout(LayoutKind.Sequential,Pack=4)]
    internal struct FileId {
        public uint attributes;
        public long created,accessed,written;
        public uint volume,sizeHigh,sizeLow,links,indexHigh,indexLow;
        internal bool Same(FileId b){
            return volume==b.volume&&indexHigh==b.indexHigh&&indexLow==b.indexLow&&created==b.created;
        }
    }
    [DllImport("kernel32.dll",SetLastError=true)]
    internal static extern bool GetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle file,out FileId info);
    internal sealed class TimingCursor {
        internal long offset;
        internal byte[] anchor;
        internal FileId id;
        internal DateTime began;
    }
    internal static byte[] Anchor(FileStream stream,long offset){
        byte[] data=new byte[(int)Math.Min(256L,offset)];
        stream.Position=offset-data.Length;
        return stream.Read(data,0,data.Length)==data.Length?data:null;
    }
    internal static TimingCursor BeginTiming(Game g,Live current=null){
        var f=TimingFile(g);if(f==null)return null;
        if(current!=null){
            DateTime start;
            if(current.process==null||!DateTime.TryParse(current.process.startedAt,CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out start)||f.LastWriteTimeUtc<start)return null;
        }
        using(var stream=new FileStream(f.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
            var c=new TimingCursor{offset=stream.Length,began=DateTime.UtcNow};
            if(c.offset==0||!GetFileInformationByHandle(stream.SafeFileHandle,out c.id))return null;
            c.anchor=Anchor(stream,c.offset);
            return c.anchor==null?null:c;
        }
    }
    internal static bool GameplayLine(string line,DateTime fromUtc,bool guard){
        if(line.Length<25||line.IndexOf("[GPU-PERF] sample=",StringComparison.Ordinal)<0)return true;
        DateTime at;
        if(!DateTime.TryParseExact(line.Substring(1,23),"yyyy-MM-dd HH:mm:ss.fff",CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeLocal|DateTimeStyles.AdjustToUniversal,out at)||at<fromUtc)return true;
        string fields=line+" ";
        return !fields.Contains(" foreground=0 ")&&(guard||!(
            fields.Contains(" fg_on=0 ")||fields.Contains(" fg_actual_multiplier=1 ")||fields.Contains(" fg_actual_multiplier=0 ")));
    }
    // Optional one-second telemetry catches brief focus loss between UI ticks.
    // Do not demand a GPU log from builds that only write the CSV.
    static bool Gameplay(Game g,DateTime fromUtc,bool guard){
        var log=new FileInfo(g.At(@"rtx-encore-logs\rtx-encore.log"));
        if(!log.Exists||(log.Attributes&(FileAttributes.ReparsePoint|FileAttributes.Offline))!=0)return true;
        using(var stream=new FileStream(log.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
            stream.Position=Math.Max(0,stream.Length-(guard?65536:262144));
            using(var reader=new StreamReader(stream)){
                if(stream.Position>0)reader.ReadLine();
                string line;while((line=reader.ReadLine())!=null)if(!GameplayLine(line,fromUtc,guard))return false;
            }
        }
        return true;
    }
    internal static TrialResult Read(Game g,int target,string size,TimingCursor cursor,bool guard=false){
        return cursor==null?null:ReadWindow(g,target,size,cursor.offset,cursor,guard);
    }
    // Legacy read-only probes use an unbound byte offset. Scored trials always use BeginTiming.
    internal static TrialResult Read(Game g,int target,string size,long offset,bool guard=false){
        return ReadWindow(g,target,size,offset,null,guard);
    }
    static TrialResult ReadWindow(Game g,int target,string size,long offset,TimingCursor cursor,bool guard){
        var f=TimingFile(g);
        if(f==null||offset<0||(DateTime.UtcNow-f.LastWriteTimeUtc).Duration()>TimeSpan.FromSeconds(6))return null;
        using(var stream=new FileStream(f.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
            long length=stream.Length;
            if(offset>=length)return null;
            if(cursor!=null){
                FileId id;
                if(!GetFileInformationByHandle(stream.SafeFileHandle,out id)||!cursor.id.Same(id))return null;
                byte[] anchor=Anchor(stream,offset);
                if(anchor==null||!cursor.anchor.SequenceEqual(anchor))return null;
                DateTime from=f.LastWriteTimeUtc.AddSeconds(guard?-8:-30);
                if(!Gameplay(g,from>cursor.began?from:cursor.began,guard))return null;
            }
            long pos=Math.Max(offset,length-(guard?192*1024:4*1024*1024));
            stream.Position=Math.Max(0,pos-1);
            bool partial=pos>0&&stream.ReadByte()!='\n';
            using(var reader=new StreamReader(stream)){
                if(partial)reader.ReadLine();
                return Sample(reader,target,size,null,guard);
            }
        }
    }
    public static bool Worth(TrialResult off,TrialResult on){
        return off!=null&&on!=null&&TrialResult.Comparable(off,on)&&on.Render>=TrialResult.RequiredBase(on.Hz)&&
            on.Output+1e-6>=on.Hz&&on.HasCoverage&&on.Coverage>=90&&on.Coverage<=100&&
            (!off.HasCoverage||on.Coverage>=off.Coverage-5)&&on.Tail<=30&&on.Stalls<=1&&
            on.Render>=off.Render*.90&&on.Low>=Math.Max(Math.Min(40,on.Hz*.65),off.Low*.85)&&on.Tail<=off.Tail*1.20;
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
    bool? current,expected,winner,original,observed;
    int target;
    DateTime started,last,switched,first,ackStamp;
    TimingCursor offset;
    TrialResult off,on;
    bool returning;
    DateTime nextGuard;
    internal Func<TrialResult> GuardFixture {get;set;}
    internal static bool Severe(double baseline,TrialResult recent){
        return baseline>=30&&recent!=null&&recent.Render>0&&recent.Render<Math.Min(25,baseline*.5);
    }
    public string Progress="Ready. Play normally with DLSS and FG on. Both passes run automatically.";
    public string Result="";
    internal bool? Selected { get {return winner;} }
    internal Func<Live,TrialOutput> OutputFixture {get;set;}
    TrialOutput OutputFor(Live s){
        return OutputFixture==null?TrialOutput.Foreground(s):OutputFixture(s);
    }
    internal bool Matches(Live s,TrialOutput output){
        return locked!=null&&Mode(s).HasValue&&locked==Profile(s,output);
    }
    public bool InProgress {get{return original.HasValue;}}
    internal bool Measuring {get{return InProgress||current.HasValue||off!=null||on!=null;}}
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
        returning=false;nextGuard=DateTime.MinValue;off=on=null;expected=original=current=observed=null;first=DateTime.MinValue;offset=null;
    }
    public void Recovered(){ClearPasses();session=null;Progress="Previous setting restored. A new session can be tested.";}
    void Save(bool keep){
        string file=Report;
        Directory.CreateDirectory(Path.GetDirectoryName(file));Game.CheckPath(Path.GetDirectoryName(file));
        string part=file+"."+Guid.NewGuid().ToString("N");
        try{
            File.WriteAllText(part,context+"\n"+(keep?"1":"0")+"\n"+Result);
            if(File.Exists(file))File.Replace(part,file,locked!=context?file+"."+Guid.NewGuid().ToString("N")+".bak":null);else File.Move(part,file);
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
    internal static string Profile(Live s,TrialOutput output){
        return output==null?null:TrialOutput.Digest(output.Scope,s.Resolution(),s.superResolution.preset);
    }
    string Stop(string why){
        stopped=session;Pause();Progress=why+(InProgress?" Original NR is queued for recovery on exit.":"");
        return Progress;
    }
    string Manual(){
        if(InProgress)AutoNR.Clear(game);
        ClearPasses();
        return Stop("Manual NR override preserved. Use Retest NR to run a new comparison.");
    }
    // A test seam for a synthetic clock, status stream and shortcut acknowledgement.
    internal Func<Live,bool,bool> Send {get;set;}
    internal Func<TrialResult> Fixture {get;set;}
    bool Switch(Live s,bool from,DateTime now){
        if(Profile(s,OutputFor(s))!=context){
            if(InProgress)Stop("Display changed during the comparison.");
            else{ClearPasses();Progress="Waiting for a stable game display.";}
            return false;
        }
        bool firstAttempt=!original.HasValue;
        if(firstAttempt){
            AutoNR.Begin(game,from);original=from;
        }
        bool sent;
        try{sent=Send==null?AutoNR.Press(game,s,from,context):Send(s,from);}
        catch(Exception ex){
            if(firstAttempt){AutoNR.Clear(game);original=null;}
            Stop(ex.Message);throw;
        }
        if(!sent){
            // A failed foreground/key guard must never claim a user edit on exit.
            if(firstAttempt){AutoNR.Clear(game);original=null;}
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
        return Advance(s,DateTime.UtcNow,AutoNR.Saved(input),input);
    }
    internal string Advance(Live s,DateTime now,bool? saved,string config=null){
        string id=s.process.id+"|"+s.process.startedAt;
        if(id==stopped)return null;
        if(session!=id){
            ClearPasses();session=id;context=null;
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
        var output=OutputFor(s);
        game.RememberOutput(output);
        if(output==null){
            if(InProgress)return Stop("Game display could not be verified.");
            ClearPasses();context=null;Progress="Waiting for a known game display and graphics driver.";return null;
        }
        target=output.Hz;
        if(config!=null&&!Encore.MatchesTarget(config,target)){
            if(InProgress)return Stop("Custom Encore target. NR comparison stopped.");
            Pause();ClearPasses();Progress="Custom Encore target preserved. NR tests are on hold.";return null;
        }
        string profile=Profile(s,output);
        // A persisted change with matching live telemetry that we did not request
        // wins, even if the foreground was lost while the user changed it.
        if(!expected.HasValue&&saved==mode&&observed.HasValue&&observed!=mode)return Manual();
        if(profile==locked&&!InProgress){
            Progress=mode==winner?"Saved NR choice active. No retest needed.":"Manual override respected. Choose Retest NR to resume.";
            return null;
        }
        if(!InProgress&&winner.HasValue&&saved==mode&&mode!=winner)return Manual();
        if(context!=profile){
            if(InProgress)return Stop("Render settings changed. Unmatched samples discarded.");
            ClearPasses();context=profile;
        }
        if(expected.HasValue){
            if(mode!=expected||saved!=expected||s.Stamp<=ackStamp&&Fixture==null)return null;
            expected=null;current=null;
            if(returning){
                if(original!=mode)return Stop("Return could not be verified.");
                AutoNR.Clear(game);ClearPasses();Result="";
                return Stop("Major slowdown. Restored the starting NR state. Tests stopped for this launch.");
            }
        }
        if(saved!=mode){Pause();Progress="Waiting for the saved switch and live NR state to agree.";return null;}
        observed=mode;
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
        if((enabled?on:off)!=null){
            Switch(s,enabled,now);return null;
        }
        if(current!=mode||now-last>TimeSpan.FromSeconds(6)){
            offset=Fixture==null?BeginTiming(game,s):null;
            if(Fixture==null&&offset==null){Pause();Progress="Waiting for current frame timing.";return null;}
            current=mode;started=now;
        }
        last=now;
        int elapsed=(int)(now-started).TotalSeconds;
        if(elapsed>=9&&now>=nextGuard&&original.HasValue&&mode!=original){
            nextGuard=now.AddSeconds(4);
            var baseline=original.Value?on:off;
            var recent=Fixture==null?Read(game,target,s.Resolution(),offset,true):GuardFixture==null?null:GuardFixture();
            if(baseline!=null&&Severe(baseline.Render,recent)){
                // Reuse the existing verified return path. Never score a truncated pass.
                if(!Switch(s,enabled,now))return Stop("Major slowdown. Could not safely switch back.");
                returning=true;Progress="Major slowdown. Checking the return to the original NR setting.";
                return null;
            }
        }
        if(elapsed<38){
            Progress="Pass "+(off==null&&on==null?"1":"2")+" of 2   /   NR "+(enabled?"on":"off")+"   /   "+(38-elapsed)+" s left";
            return null;
        }
        TrialResult row;
        if(Fixture!=null)row=Fixture();
        else{
            row=Read(game,target,s.Resolution(),offset);
            var check=Live.Read(game);
            if(Mode(check)!=mode||!check.Running(game)||check.process.id!=s.process.id||check.process.startedAt!=s.process.startedAt||Profile(check,OutputFor(check))!=context||
               Focus(new[]{game})==null||AutoNR.Saved(Neural.Settings(game))!=mode){Pause();return null;}
        }
        if(row==null||row.Hz!=target){Progress="Waiting for 30 continuous seconds of frame timing.";Pause();return null;}
        if(enabled)on=row;else off=row;
        if(on!=null&&off!=null&&Worth(off,on)==enabled)return Finish(enabled);
        Result=Stats(enabled?"ON":"OFF",row);
        Switch(s,enabled,now);return null;
    }
}
