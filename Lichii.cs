using System;
using System.Globalization;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Text;
using System.Diagnostics;
using System.Collections.Generic;
using System.Text.RegularExpressions;

// Lichii uses Streamline for two independent features. A saved choice, an
// initialized plugin and a frame actually presented carry different evidence.
sealed class LichiiStatus {
    internal static string Setting(string input,string key){
        bool renderer=false,section=false;
        string result=null;
        foreach(string raw in input.Split('\n')){
            string line=raw.TrimStart('\uFEFF').Trim();
            if(line.StartsWith("[")){
                renderer=line.Equals("[Renderer]",StringComparison.OrdinalIgnoreCase);
                if(renderer){
                    if(section||line!="[Renderer]")throw new IOException("Ambiguous renderer section.");
                    section=true;
                }
            }
            if(!renderer)continue;
            int eq=line.IndexOf('=');
            if(eq<0)continue;
            string name=line.Substring(0,eq).Trim();
            if(!name.Equals(key,StringComparison.OrdinalIgnoreCase))continue;
            if(name!=key||result!=null)throw new IOException("Ambiguous "+key+" setting.");
            result=line.Substring(eq+1).Trim();
        }
        return result??"";
    }
    static bool Explicit(string cfg,string key,string value){
        return Setting(cfg,key)==value&&Setting(cfg,key+@"\default")=="false";
    }
    internal static string Configuration(string cfg,Hardware gpu){
        string dlss=Explicit(cfg,"nvidia_dlss","true")?"DLSS upscaling requested":"";
        string prefix=dlss==""?"":dlss+"   /   ";
        if(Setting(cfg,"backend")!="1")return "Check Vulkan in Lichii";
        if(Explicit(cfg,"frame_gen","false"))return prefix+"FG off";
        if(!Explicit(cfg,"frame_gen","true"))return prefix+"Check FG defaults";
        if(Explicit(cfg,"frame_gen_type","2")){
            string multiplier=Setting(cfg,"frame_gen_multiplier");
            bool known=Regex.IsMatch(multiplier,@"^[234]$")&&Explicit(cfg,"frame_gen_multiplier",multiplier);
            string fg=(gpu.Native?"DLSS-G":"Streamline FG")+(known?" "+multiplier+"×":"")+" requested";
            if(dlss=="")return fg+"   /   Check Use NVIDIA DLSS";
            if(gpu.Uncertain)return fg+"   /   Check graphics adapter";
            if(!gpu.Native)return fg+"   /   Native FG needs RTX 40 or newer";
            if(gpu.Family==GpuFamily.RTX40&&known&&multiplier!="2")return fg+"   /   RTX 40 supports 2×";
            return "Streamline   /   "+fg;
        }
        if(Explicit(cfg,"frame_gen_type","0")||Explicit(cfg,"frame_gen_type","1")||Explicit(cfg,"frame_gen_type","3")){
            string name=Setting(cfg,"frame_gen_type")=="0"?"LSFG":Setting(cfg,"frame_gen_type")=="1"?"Optical Flow":"FlyHigh";
            string rate=Setting(cfg,"frame_gen_target_rate");
            string multiplier=Setting(cfg,"frame_gen_multiplier");
            string mode="";
            if(Regex.IsMatch(rate,@"^[1-9][0-9]{1,2}$")&&int.Parse(rate)<=240&&Explicit(cfg,"frame_gen_target_rate",rate))
                mode="   /   "+rate+" FPS target";
            else if(rate=="0"&&new[]{"true","false"}.Contains(Setting(cfg,@"frame_gen_target_rate\default"))&&
                    Regex.IsMatch(multiplier,@"^[234]$")&&Explicit(cfg,"frame_gen_multiplier",multiplier))
                mode="   /   Fixed "+multiplier+"×";
            return prefix+name+" requested"+mode;
        }
        return prefix+"Other FG settings";
    }

    static readonly Regex Stamp=new Regex(@"^\[\s*(\d{1,8}\.\d{1,9})\]\s+[^\r\n]{1,100}<(?:Info|Warning|Error|Critical)>\s+");
    // Recognize the frontend's actual boot record. Keep only the elapsed
    // timestamp, never the game ID, title, version or an arbitrary log line.
    static readonly Regex GameStart=new Regex(@"^\[\s*\d{1,8}\.\d{1,9}\]\s+Frontend <Info>\s+(?:[^\r\n]{0,160}[\\/])?main_window\.cpp:\d+:BootGame: Booting game: [0-9a-fA-F]{16} \| ");
    internal struct Observation {
        internal double Boot,End;
        internal bool NewGame(double prior,double first){
            return prior>0&&Boot>prior&&Boot<=End&&Boot<=first+.05&&first<=End;
        }
    }
    double boot;
    internal Observation Observed {get{return Positive?new Observation{Boot=boot,End=stamp}:new Observation();}}
    static readonly Regex Shown=new Regex(@"DLSS-G: on, status (?:ok|OK|0|0x0+), presented ([1-9]\d?) frames for 1 \(last ([1-9]\d?) s: ([1-9]\d{0,6}) real, ([1-9]\d{0,6}) shown, ([0-9]{1,4}\.[0-9]) fps shown\), up to ([1-9]\d?) generated, estimated VRAM \d+ MiB\s*$");
    static readonly Regex Flow=new Regex(@"Frame generation \((LSFG|FSR3|Lichii Optical Flow|Optical Flow|optical flow|FlyHigh)(?: (?:up to )?([234])x(?: towards [1-9][0-9]{0,2} FPS)?)?\) generating: ([0-9]{1,4}) game FPS \+ ([0-9]{1,4}) generated(?:, ([0-3]\.[0-9]) per game frame)?\s*$");
    static readonly Regex Interval=new Regex(@"(?:^|[ \\/])streamline(?:_frame_gen)?\.cpp:[0-9]+:FrameGenAfterPresent: Lab DLSS-G: ([34]\.[0-9]{3}) s, ([1-9][0-9]{0,4}) presents, ([1-9][0-9]{0,5}) shown, ([0-9]{1,5}) four, 0 invalid, configured ([234])x\s*$");
    static string Number(double value){return value.ToString("0.###",CultureInfo.InvariantCulture);}
    static string Rate(int frames,double seconds){return LichiiTimeline.Rate(frames,(long)Math.Round(seconds*1000));}
    internal static string Ratio(long total,long real){
        // Never round a near miss to 4×.
        return (100L*total/real/100.0).ToString("0.##",CultureInfo.InvariantCulture)+"×";
    }
    // The renderer logs durations to the millisecond. Retain at most five
    // contiguous samples from this read only. Include valid 1× intervals
    // so losing generation cannot improve the average.
    internal sealed class Window {
        internal double End,Seconds;
        internal int Real,Shown,Four,Configured,Asked;
        internal bool InitialRetry;
        internal string Mode {get{return InitialRetry?"2× configured · initial 4× options rejected":Asked>Configured?
            Configured+"× configured · last reported request "+Asked+"× (capped)":Configured+"× configured";}}
        internal long Milliseconds {get{return (long)Math.Round(Seconds*1000);}}
        internal bool OnTarget {get{return Shown*1000L>=240*Milliseconds;}}
        internal bool Same(Window other){
            return End==other.End&&Seconds==other.Seconds&&Real==other.Real&&Shown==other.Shown&&
                Four==other.Four&&Configured==other.Configured&&Asked==other.Asked&&InitialRetry==other.InitialRetry;
        }
    }
    readonly Queue<Window> windows=new Queue<Window>(5);
    internal Window[] RecentWindows(){return Positive?windows.ToArray():null;}
    internal Window[] ProgressWindows(){return windows.ToArray();}
    // The library can remain open across games and pauses. Suppress any
    // interval crossing the last transition, including in the history chart.
    double activityAt=-1;
    internal bool AfterTransition(double seconds){
        if(windows.Count==0)return !Positive&&activityAt>=seconds;
        while(windows.Count!=0&&windows.Peek().End-windows.Peek().Seconds<seconds)windows.Dequeue();
        if(timingStart<seconds)delay="";
        return windows.Count!=0;
    }
    double intervalFloor;
    // Streamline reports cumulative counts at presents 1, 301, 601, ...,
    // but timing averages only for the latest batch. Never use the final
    // present or the cumulative counts as evidence of the multiplier.
    static readonly Regex Timing=new Regex(
        @"^\[\s*[0-9]{1,8}\.[0-9]{1,9}\]\s+Render\.Vulkan <Info>\s+(?:[^\r\n]{0,160}[\\/])?streamline\.cpp:[0-9]+:FrameGenAfterPresent: "+
        @"DLSS Frame Generation: ([0-9]{1,9}) of ([1-9][0-9]{0,8}) rendered frames presented with generated ones \(last: ([1-4]) presented\); "+
        @"per frame: present call ([0-9]{1,3}\.[0-9]{2}) ms, present interval ([0-9]{1,3}\.[0-9]{2}) ms, "+
        @"worker waits \(inputs fence \+ tagging\) ([0-9]{1,3}\.[0-9]{2}) ms, render wait \+ acquire ([0-9]{1,3}\.[0-9]{2}) ms, "+
        @"renderer waits for a free frame ([0-9]{1,3}\.[0-9]{2}) ms\s*$");
    double timingStart,timingEnd;
    int timingCount,timingGenerated,batchGenerated,lastPresented;
    string delay="";
    void ClearIntervals(){
        windows.Clear();
        timingCount=0;
        delay="";
    }
    void RecordTiming(string line,Match time){
        int prior=timingCount;
        timingCount=0;
        delay="";
        var m=Timing.Match(line);
        if(!m.Success)return;
        double end=double.Parse(time.Groups[1].Value,CultureInfo.InvariantCulture);
        int total=int.Parse(m.Groups[2].Value),generated=int.Parse(m.Groups[1].Value);
        lastPresented=m.Groups[3].Value[0]-'0';
        bool lastGenerated=lastPresented>1;
        if(total%300!=1||generated>total||end<intervalFloor-.05||
            (lastGenerated?generated==0:generated==total))return;
        int delta=generated-timingGenerated;
        double elapsed=end-timingEnd;
        timingStart=timingEnd;batchGenerated=delta;
        timingEnd=end;timingGenerated=generated;timingCount=total;
        if(prior==0||total-prior!=300||delta<0||delta>300||
            (lastGenerated?delta==0:delta==300))return;
        double interval=double.Parse(m.Groups[5].Value,CultureInfo.InvariantCulture);
        if(interval<=16.84||Math.Abs(elapsed-interval*.3)>.05)return;
        string[] names={"present call","input fence and tagging","render wait and acquire","waiting for a free frame"};
        int best=-1;
        var fields=new[]{4,6,7,8};
        double longest=0;
        for(int i=0;i<fields.Length;i++){
            double value=double.Parse(m.Groups[fields[i]].Value,CultureInfo.InvariantCulture);
            if(value>longest){longest=value;best=i;}
        }
        if(longest>=1&&longest<=interval)
            delay="\n300 presents averaged "+Number(interval)+" ms apart. Largest reported delay was "+
                Number(longest)+" ms per frame ("+names[best]+").";
    }
    internal string TimingHint(double elapsed){
        if(delay==""||!Fresh(elapsed,8)||elapsed<timingEnd||elapsed-timingEnd>8||
            Math.Abs(stamp-timingEnd)>4||windows.Count<2)return "";
        foreach(var w in windows.Skip(windows.Count-2))
            if(w.Configured!=4||!LichiiTimeline.BelowBand(4L*w.Real,w.Milliseconds))return "";
        // Bound counts in both directions. Non-four presents contribute
        // 0, 1 or 2 extra frames. Give rounded durations 1 ms of latitude.
        int inside=0,minGenerated=0,minPlain=0,cover=0,maxGenerated=0,maxPlain=0;
        bool coversStart=false,coversEnd=false;
        foreach(var w in windows){
            double start=w.End-w.Seconds;
            if(start>=timingEnd-.001||w.End<=timingStart+.001)continue;
            int extra=w.Shown-w.Real-3*w.Four;
            int flexible=w.Real-w.Four,known=w.Four;
            if(start<timingEnd-.001&&w.End>=timingEnd-.001){
                if(lastPresented==4){if(w.Four==0)return "";}
                else{
                    flexible--;extra-=lastPresented-1;
                    if(extra<0||extra>2*flexible)return "";
                    if(lastPresented>1)known++;
                }
            }
            int min=known+(extra+1)/2,max=known+Math.Min(extra,flexible);
            if(start>=timingStart-.001&&w.End<=timingEnd+.001){
                inside+=w.Real;minGenerated+=min;minPlain+=w.Real-max;
            }
            coversStart|=start<=timingStart+.001;
            coversEnd|=w.End>=timingEnd-.001;
            cover+=w.Real;maxGenerated+=max;maxPlain+=w.Real-min;
        }
        if(cover==0||inside>300||minGenerated>batchGenerated||minPlain>300-batchGenerated||
            coversStart&&coversEnd&&(cover<300||maxGenerated<batchGenerated||maxPlain<300-batchGenerated))return "";
        return delay;
    }
    int asked,capped;
    bool playerOff;
    static readonly Regex PortableCap=new Regex(@"streamline\.cpp:[0-9]+:FrameGenBeforePresent: DLSS Frame Generation: ([34])x asked, this GPU does ([23])x\s*$");
    static readonly Regex CurrentCap=new Regex(@"(?:^|[ \\/])streamline_frame_gen\.cpp:[0-9]+:SetMode: DLSS-G: ([34])x asked, this system does up to ([23])x \(numFramesToGenerateMax [0-9]+\)\s*$");
    static readonly Regex CurrentStart=new Regex(@"(?:^|[ \\/])streamline_frame_gen\.cpp:[0-9]+:SetMode: DLSS-G: on, ([123]) generated frames per frame \(up to [0-9]+ on this system\); swapchain ");
    static readonly Regex LowerRetry=new Regex(@"(?:^|[ \\/])streamline_frame_gen\.cpp:[0-9]+:SetMode: DLSS-G: initial 4x options rejected; using 2x and reconsidering after [1-9][0-9]{0,4} presents\s*$");
    bool initialRetry;
    void ForgetCap(){asked=capped=0;initialRetry=false;}
    string PortableEvent(string line,Match time){
        // Lab counters say "configured" after the renderer clamps the request.
        // Only an explicit warning can identify the higher requested mode.
        var cap=PortableCap.Match(line);
        if(!cap.Success)cap=CurrentCap.Match(line);
        string message=null;
        if(line.Contains("DLSS Frame Generation off by the player"))playerOff=true;
        if(line.Contains("DLSS Frame Generation on")||cap.Success)playerOff=false;
        if(LowerRetry.IsMatch(line)){
            asked=4;capped=2;initialRetry=true;
            message="Initial 4× options rejected. Trying FG at 2×. Waiting for measured output.";
        }else if(cap.Success&&cap.Groups[1].Value[0]>cap.Groups[2].Value[0]){
            initialRetry=false;
            asked=cap.Groups[1].Value[0]-'0';capped=cap.Groups[2].Value[0]-'0';
            message=asked+"× requested, capped at "+capped+"× by the renderer. Waiting for measured output.";
        }else{
            // 715 logs its options and initial status immediately after the
            // clamp. Neither confirms generation. Retain only a matching cap.
            if(capped!=0&&windows.Count==0&&line.Contains("streamline_frame_gen.cpp:")){
                var start=CurrentStart.Match(line);
                double delta=double.Parse(time.Groups[1].Value,CultureInfo.InvariantCulture)-intervalFloor;
                if(delta>=0&&delta<=.25&&(start.Success&&start.Groups[1].Value[0]-'0'+1==capped||
                    Regex.IsMatch(line,@"streamline_frame_gen\.cpp:\d+:FrameGenAfterPresent: DLSS-G: status ok\s*$")))
                    return null;
            }
            if(line.Contains("DLSS Frame Generation: no plugin")||line.Contains("sl.interposer.dll (NVIDIA Streamline) is not in"))
                message="A Streamline plugin was unavailable. Choose Check files in Lichii 4×.";
            else if(line.Contains("DLSS Frame Generation is not available")||line.Contains("NVIDIA Streamline failed to start"))
                message="Streamline could not enable FG. Check files and reopen Lichii.";
            else if(line.Contains("DLSS Frame Generation is off: the device has no optical flow queue family"))
                message="FG off. Vulkan reported no optical flow queue.";
            else if(line.Contains("DLSS Frame Generation is off: the device lacks some of its extensions"))
                message="FG off. Required Vulkan device extensions were unavailable.";
            else if(playerOff&&line.Contains("DLSS Frame Generation off"))
                message="FG switched off in Lichii.";
            else if(line.Contains("DLSS-G: off, no DLSS inputs"))
                message="FG off. The renderer did not supply frame inputs for this scene.";
            else if(line.Contains("DLSS-G: off (swapchain under"))
                message="FG off. The output window is too small. Increase its size before checking again.";
            else if(line.Contains("DLSS-G: off, frame generation was turned off"))
                message="FG switched off in Lichii.";
            else if(line.Contains("DLSS-G unavailable:"))
                message="Streamline could not enable FG. Check the program files, Vulkan support and display mode.";
            else if(line.Contains("DLSS Frame Generation off")||line.Contains("DLSS Frame Generation is off")||
                    line.Contains("DLSS-G disabled")||line.Contains("DLSS Frame Generation disabled")||
                    line.Contains("DLSS-G unavailable")||line.Contains("DLSS-G: off"))
                message="FG off. Keep the game focused.";
            else if(line.Contains("DLSS Frame Generation: tagging failed")||line.Contains("DLSS Frame Generation: inputs fence"))
                message="FG input error. Waiting for a clean interval.";
            else if(line.Contains("DLSS Frame Generation on")||line.Contains("DLSS Frame Generation status")||
                    line.Contains("DLSS Frame Generation is available")||line.Contains("x asked, this GPU does")||
                    line.Contains("Frame generation")||line.Contains("Disabling DLSS-G")||line.Contains("DLSS-G:"))
                message="Waiting for a clean FG interval.";
            if(message==null)return null;
            ForgetCap();
        }
        Positive=false;
        Boundary(time);
        ClearIntervals();
        return message;
    }
    void Boundary(Match time){
        intervalFloor=Math.Max(intervalFloor,double.Parse(time.Groups[1].Value,CultureInfo.InvariantCulture));
    }
    string Portable(string line,double end){
        Positive=false;
        var m=Interval.Match(line);
        const string unknown="FG interval unconfirmed. Keep the game focused.";
        if(!m.Success){ClearIntervals();ForgetCap();return unknown;}
        double seconds=double.Parse(m.Groups[1].Value,CultureInfo.InvariantCulture);
        int real=int.Parse(m.Groups[2].Value),shown=int.Parse(m.Groups[3].Value),
            four=int.Parse(m.Groups[4].Value),configured=int.Parse(m.Groups[5].Value);
        // Every reported four contributes exactly four. Each other present
        // contributes at least one and at most three. Reject inconsistent sums.
        if(end-seconds<intervalFloor-.05||seconds>4||four>real||shown<real+3*four||shown>3*real+four||
           shown>configured*real||configured<4&&four>0){ClearIntervals();ForgetCap();return unknown;}
        if(configured!=capped||windows.Count==0&&end-seconds>intervalFloor+.25)ForgetCap();
        playerOff=false;
        if(windows.Count>0){
            var previous=windows.Last();
            if(previous.Configured!=configured||Math.Abs(end-previous.End-seconds)>.05){ClearIntervals();ForgetCap();}
        }
        if(windows.Count==5)windows.Dequeue();
        var sample=new Window{End=end,Seconds=seconds,Real=real,Shown=shown,Four=four,Configured=configured,Asked=asked,InitialRetry=initialRetry};
        windows.Enqueue(sample);
        Positive=shown>real;
        string result=Positive?Ratio(shown,real)+(four==real?" throughout":" average"):"1× · keep the game focused";
        return PortableRoute+"   /   "+Rate(shown,seconds)+" FPS · "+result+"   /   "+Rate(real,seconds)+
            " real + "+Rate(shown-real,seconds)+" generated FPS over "+Number(seconds)+" s   ·   "+sample.Mode;
    }
    bool optical;
    string PortableRoute {get{return optical?"Optical flow (mod)":"Experimental FG";}}
    internal string Trend {get{return Summary("");}}
    // A single interval can be a brief burst during startup. Use two
    // complete adjacent intervals for a tray report and keep their extent
    // so a correction cannot reuse frames from an earlier announcement.
    internal sealed class Pair {
        internal double Start,End;
        internal RendererFG.TwoReason Limit;
        internal string Timing;
        internal string PlayLine;
        internal Observation Observed;
        internal int Band;
        internal string Text;
    }
    // Missing counters cannot show a failure. Three clean, adjacent 1×
    // intervals do establish that the renderer reported no added frames.
    // Keep this separate from positive evidence and the performance chart.
    internal bool MayReportBase {get{return !Positive&&windows.Count>=3;}}
    internal Pair BaseReading(double elapsed){
        if(Positive||windows.Count<3||stamp<0||elapsed<stamp||elapsed-stamp>8)return null;
        var recent=windows.Skip(windows.Count-3).ToArray();
        if(recent.Any(w=>w.Shown!=w.Real||w.Real<15*w.Seconds))return null;
        double seconds=recent.Sum(w=>w.Seconds);
        int real=recent.Sum(w=>w.Real);
        string mode=recent.Last().Configured+"× configured";
        return new Pair{Band=1,Start=recent[0].End-recent[0].Seconds,End=stamp,Observed=new Observation{Boot=boot,End=stamp},
            PlayLine=PortableRoute+" · "+Rate(real,seconds)+" real FPS · 0 generated over "+Number(seconds)+" s · "+mode,
            Text=PortableRoute+" "+mode+" · no extra frames reported over "+Number(seconds)+" s\n"+
                Rate(real,seconds)+" real FPS · 0 generated\nMenus or lost focus can pause generation. Check again during gameplay."};
    }
    // Only explain a confirmed zero-output run. Never synthesize FPS from a
    // mod status file, a requested multiplier or a previous game in this PID.
    internal Pair ExplainHold(RendererFG.Status s,int pid,long birth,DateTime now){
        if(birth<=0||birth>now.ToFileTimeUtc())return null;
        DateTime start=DateTime.FromFileTimeUtc(birth),sample;
        Pair pair=BaseReading((now-start).TotalSeconds);
        if(pair==null||pid<=0||s==null||s.pid!=pid||!RendererFG.SampleTime(s,birth,now,out sample)||
           (sample-start).TotalSeconds<pair.Start||s.ampereAdmissionUnavailable!=true||
           s.ampereStartupFailureMask!=128||s.ampereFirstFailure!=170||s.restartRequired!=true||
           s.appliedFrameGenerationOn||s.actualFramesPresented>1)return pair;
        const string fix="FG startup failed (170). After saving, exit Lichii completely and reopen it.";
        pair.Text=pair.Text.Substring(0,pair.Text.LastIndexOf('\n')+1)+fix;
        pair.PlayLine+=" · "+fix;
        return pair;
    }
    internal Pair RecentPair(string windowNote="",RendererFG.TwoReason reason=RendererFG.TwoReason.Unknown,double elapsed=-1){
        if(!Positive||windows.Count<2)return null;
        var pair=windows.Skip(windows.Count-2).ToArray();
        if(pair.Any(w=>w.Shown<=w.Real))return null;
        double seconds=pair.Sum(w=>w.Seconds);
        int request=Math.Max(pair[1].Configured,pair[1].Asked),real=pair.Sum(w=>w.Real),shown=pair.Sum(w=>w.Shown);
        bool full=pair.All(w=>w.Real==w.Four);
        bool half=pair.All(w=>w.Shown==2*w.Real&&w.Four==0);
        string hint="";
        if(CheckOverride&&reason==RendererFG.TwoReason.Fixed)hint="\nMod fixed at 2×. Select Follow game in MFG Unlocker.";
        else if(CheckOverride&&reason==RendererFG.TwoReason.Reuse)hint="\nLimited to 2× after repeated frames.";
        else if(full&&pair.All(w=>w.Real/w.Seconds>=29&&w.Real/w.Seconds<=31))
            hint="\n30 FPS × 4 ≈ 120. For 240, use 60 real FPS or adaptive 8× alone if supported.";
        else if(full&&pair.All(w=>LichiiTimeline.BelowBand(4L*w.Real,w.Milliseconds)))
            hint="\n240 FPS needs 60 real FPS at 4×. Check the base cap.";
        string ratio=Ratio(shown,real)+(full?" throughout":" average")+" over "+Number(seconds)+" s";
        string fps=Rate(shown,seconds)+" FPS";
        string split=Rate(real,seconds)+" real + "+Rate(shown-real,seconds)+" generated";
        string text=PortableRoute+" "+pair[1].Mode+" · "+ratio+"\n"+fps+" · "+split+hint;
        if(windowNote!=""){
            string display="\n"+windowNote.TrimStart(' ','·');
            // Keep the measured breakdown and the fix on short Windows
            // notifications. The full display note remains on Launchers.
            if(text.Length+display.Length<=255)text+=display;
        }
        return new Pair{Start=pair[0].End-pair[0].Seconds,End=pair[1].End,Observed=Observed,
            Band=request!=4?0:full?4:half?2:0,
            Limit=CheckOverride?reason:RendererFG.TwoReason.Unknown,
            Timing=elapsed<0?"":TimingHint(elapsed),
            PlayLine=PortableRoute+" "+fps+" · "+ratio+" · "+split+" · "+pair[1].Mode,
            Text=text};
    }
    internal bool CheckOverride {get{
        return Positive&&windows.Count>=2&&windows.Skip(windows.Count-2).All(w=>
            w.Configured==4&&w.Four==0&&w.Shown==w.Real*2);
    }}
    internal string WithOverride(RendererFG.Status status,int pid,long birth,DateTime now){
        RendererFG.TwoReason ignored;
        return WithOverride(status,pid,birth,now,out ignored);
    }
    internal string WithOverride(RendererFG.Status status,int pid,long birth,DateTime now,out RendererFG.TwoReason reason){
        reason=RendererFG.TwoReason.Unknown;
        DateTime sample;
        if(!CheckOverride||!RendererFG.SampleTime(status,birth,now,out sample)||pid<=0||status.pid!=pid||
            !Fresh((now-DateTime.FromFileTimeUtc(birth)).TotalSeconds,8)||
            !status.Measured||status.appliedMultiplier!=2||status.requestRevision==null)return Trend;
        double elapsed=(sample-DateTime.FromFileTimeUtc(birth)).TotalSeconds;
        var last=windows.Last();
        if(elapsed<stamp-last.Seconds||elapsed>stamp+1)return Trend;
        // The mod's rate covers a different span. A final 2× present can
        // coexist with much lower measured output or a changed base rate.
        // Require at least 95% of 2× and a base within 10% of this interval.
        double expected=1000.0*last.Real/last.Seconds;
        if(status.dlssFpsMilli<1.9*status.realFpsMilli||
            Math.Abs(status.realFpsMilli-expected)>expected*.1)return Trend;
        reason=RendererFG.TwoCause(status,true);
        return Summary(RendererFG.TwoLimit(reason,"Lichii"));
    }
    string Summary(string limit){
        if(windows.Count<2)return "";
        int real=windows.Sum(w=>w.Real),shown=windows.Sum(w=>w.Shown),four=windows.Sum(w=>w.Four);
        double seconds=windows.Sum(w=>w.Seconds);
        int request=windows.Peek().Configured;
        string summary=Number(seconds)+" s average   ·   "+Rate(shown,seconds)+" FPS   ·   "+
            Rate(real,seconds)+" real + "+Rate(shown-real,seconds)+" generated   ·   "+
            Ratio(shown,real)+" measured";
        if(request!=4)return summary+"   ·   "+windows.Peek().Mode;
        summary+="   ·   4× on "+four+" of "+real+" presents";
        if(limit!="")return summary+"\n"+limit;
        long ms=windows.Sum(w=>w.Milliseconds);
        if(LichiiTimeline.BelowBand(4L*real,ms))return summary+"\n240 FPS at 4× needs 60 real FPS. Check the game’s base cap.";
        if(LichiiTimeline.BelowBand(shown,ms)&&four<real)return summary+"\nKeep the game focused and check Follow game in MFG Unlocker.";
        return summary;
    }
    internal string Info="Waiting for a generation report.";
    internal bool Positive;
    double stamp=-1;
    internal bool Fresh(double elapsed,double window=30){
        return Positive&&stamp>=0&&elapsed>=stamp&&elapsed-stamp<=window;
    }
    // Give actionable explanations without copying arbitrary log text, paths
    // or game identifiers into the launcher's card or a Windows notification.
    static string Reason(string line){
        if(Regex.IsMatch(line,"HAGS|hardware.accelerated GPU scheduling",RegexOptions.IgnoreCase))return "check GPU scheduling";
        if(line.Contains("scRGB"))return "scRGB output";
        if(line.Contains("sl.")&&line.Contains(".dll"))return "check Streamline files";
        if(line.Contains("Use NVIDIA DLSS")&&line.Contains("off"))return "enable NVIDIA DLSS";
        if(Regex.IsMatch(line,"RTX 40|not supported on this GPU|unsupported device|not supported on current hardware",RegexOptions.IgnoreCase))return "check GPU and driver support";
        if(Regex.IsMatch(line,"program id|only.*Ocarina|not supported for this game|game does not",RegexOptions.IgnoreCase))return "game support required";
        if(line.Contains("motion vectors")||line.Contains("no DLSS inputs"))return "missing game inputs";
        return "";
    }
    internal static LichiiStatus Read(string tail,bool portable=false){
        var result=new LichiiStatus();
        string sr="",fallback="",activity="",limit="";
        int lastCap=0;
        double missingPlugin=-1;
        bool ended=false;
        foreach(string line in tail.Split('\n')){
            if(line.Length>2048||(!line.Contains("DLSS")&&!line.Contains("Frame generation")&&!line.Contains("Streamline")&&!line.Contains("FlyHigh")&&
                !line.Contains("Shutdown requested")&&!line.Contains("Booting game:")))continue;
            var time=Stamp.Match(line);
            if(!time.Success)continue;
            if(line.Contains("Shutdown requested")||line.Contains("NVIDIA Streamline stopped")){
                missingPlugin=-1;
                result.activityAt=-1;
                result.Positive=false;
                result.ClearIntervals();
                ended=true;
                continue;
            }
            if(line.Contains("Booting game:")||line.Contains("NVIDIA Streamline ")&&line.Contains(" started")){
                // A plugin warning can be followed immediately by a successful
                // Streamline startup with DLSS upscaling only.
                double started=double.Parse(time.Groups[1].Value,CultureInfo.InvariantCulture);
                if(!portable||line.Contains("Booting game:")||missingPlugin<0||
                    started<missingPlugin||started-missingPlugin>2)activity="";
                double retained=activity==""?-1:missingPlugin;
                missingPlugin=-1;
                sr=fallback=limit="";
                double bootAt=line.Contains("Booting game:")?(GameStart.IsMatch(line)?started:0):ended?0:result.boot;
                lastCap=0;ended=false;
                result=new LichiiStatus{boot=bootAt,activityAt=retained};
                if(portable)result.Boundary(time);
                continue;
            }
            if(ended||!line.Contains("Render.Vulkan <"))continue;
            if(portable){
                if(line.Contains("TagGenericFrameGen: DLSS Frame Generation without the game's motion: optical flow only at ")){
                    result.optical=true;
                    continue;
                }
                missingPlugin=line.Contains("DLSS Frame Generation: no plugin")?
                    double.Parse(time.Groups[1].Value,CultureInfo.InvariantCulture):-1;
                if(line.Contains("rendered frames presented with generated ones")){
                    result.RecordTiming(line,time);
                }else if(line.Contains("Lab DLSS-G:")){
                    result.stamp=double.Parse(time.Groups[1].Value,CultureInfo.InvariantCulture);
                    result.activityAt=result.stamp;
                    activity=result.Portable(line,result.stamp);
                    result.intervalFloor=Math.Max(result.intervalFloor,result.stamp);
                }else{
                    string update=result.PortableEvent(line,time);
                    if(update!=null){
                        activity=update;
                        result.activityAt=double.Parse(time.Groups[1].Value,CultureInfo.InvariantCulture);
                    }
                }
                continue;
            }
            if(line.Contains("NVIDIA DLSS (Streamline):")&&line.Contains(" -> "))sr="DLSS evaluation logged";
            if(line.Contains("NVIDIA DLSS unavailable")||line.Contains("NVIDIA DLSS evaluation unavailable")||
                line.Contains("disabling DLSS")||line.Contains("using FSR 3.1"))sr="DLSS unavailable";
            bool positive=false;
            var shown=Shown.Match(line);
            var flow=Flow.Match(line);
            if(line.Contains("FlyHigh stopped for this session")||line.Contains("FlyHigh initialization failed")||
               line.Contains("Frame generation: FlyHigh")||line.Contains("this build has no FlyHigh")){
                limit=activity="";
                fallback="FlyHigh unavailable · waiting for fallback frames";
            }else if(line.Contains("NVIDIA DLSS-G unavailable")||line.Contains("NVIDIA DLSS Frame Generation is off")||line.Contains("Disabling DLSS-G")){
                string why=Reason(line);
                fallback="DLSS-G unavailable"+(why==""?"":" · "+why)+(line.Contains("using ")?" · fallback selected":"");
                limit="";
                activity="";
            }else if(line.Contains("x asked, this system does up to")){
                var cap=Regex.Match(line,@"DLSS-G: ([234])x asked, this system does up to ([1234])x \(numFramesToGenerateMax ([0-3])\)");
                limit=cap.Success&&int.Parse(cap.Groups[1].Value)>int.Parse(cap.Groups[2].Value)&&
                    int.Parse(cap.Groups[2].Value)==1+int.Parse(cap.Groups[3].Value)?
                    "Requested "+cap.Groups[1].Value+"× · capped at "+cap.Groups[2].Value+"×":"";
                lastCap=limit==""?0:int.Parse(cap.Groups[2].Value);
                activity="Waiting for measured frames";
                fallback="";
            }else if(line.Contains("DLSS-G: off")||line.Contains("Frame generation is on but not running")||
                line.Contains("Frame generation (")&&line.Contains(") idle")){
                limit="";
                activity="FG idle in the last sample.";
            }else if(shown.Success){
                int presented=int.Parse(shown.Groups[1].Value),real=int.Parse(shown.Groups[3].Value),total=int.Parse(shown.Groups[4].Value);
                double fps=double.Parse(shown.Groups[5].Value,CultureInfo.InvariantCulture);
                int maximum=int.Parse(shown.Groups[6].Value)+1;
                if(lastCap!=maximum||presented>lastCap)limit="";
                double seconds=int.Parse(shown.Groups[2].Value);
                positive=presented>=2&&presented<=maximum&&maximum<=4&&total>real&&total<=real*maximum&&fps>0&&
                    (seconds-.5)*(fps-.05)<=total&&total<=(seconds+.5)*(fps+.05);
                fallback="";
                activity=positive?"DLSS-G   /   "+shown.Groups[5].Value+" FPS shown · "+Ratio(total,real)+" average · "+real+" real, "+total+" shown over "+shown.Groups[2].Value+" s":"DLSS-G output unconfirmed";
            }else if(flow.Success){
                limit="";
                int real=int.Parse(flow.Groups[3].Value),generated=int.Parse(flow.Groups[4].Value);
                int max=flow.Groups[2].Success?int.Parse(flow.Groups[2].Value):4;
                string name=flow.Groups[1].Value=="optical flow"?"Optical Flow":flow.Groups[1].Value;
                if(fallback.StartsWith("FlyHigh"))fallback=name=="Optical Flow"?"FlyHigh unavailable":"";
                // Both rates round to integers. The optional generated ratio
                // comes from the original counts and rounds to one decimal.
                positive=real>0&&generated>0&&generated-.5<=(real+.5)*(max-1);
                if(flow.Groups[5].Success){
                    double per=double.Parse(flow.Groups[5].Value,CultureInfo.InvariantCulture);
                    positive=positive&&per<=max-1&&(real-.5)*(per-.05)<=generated+.5&&(real+.5)*(per+.05)>=generated-.5;
                }
                activity=positive?name+"   /   ≈"+(real+generated)+" FPS · "+real+" real + "+generated+" generated FPS":name+" output unconfirmed";
            }else if(line.Contains("DLSS-G:")&&(line.Contains("failed")||line.Contains("returned ")||
                line.Contains("no frame token")||line.Contains("DLSS-G: status ")&&!line.Contains("DLSS-G: status ok"))){
                limit="";
                activity="DLSS-G reported a runtime error";
            }else if(line.Contains("DLSS-G: on,")||line.Contains("Frame generation on:")||
                line.Contains("Frame generation (")||activity.StartsWith("DLSS-G")&&
                (line.Contains("disabling DLSS")||line.Contains("NVIDIA DLSS evaluation unavailable")||line.Contains("NVIDIA DLSS unavailable"))){
                fallback="";
                limit="";
                activity="Waiting for measured frames";
            }else continue;
            result.Positive=positive;
            result.stamp=double.Parse(time.Groups[1].Value,CultureInfo.InvariantCulture);
            if(positive&&result.stamp<result.boot){
                result.Positive=false;
                activity="Waiting for a sample after game start.";
            }
        }
        if(activity!=""||sr!=""||fallback!="")
            result.Info=String.Join("   /   ",new[]{sr,fallback,limit,activity}.Where(t=>t!=""));
        if(ended)result.Info=activity==""?"Session ended.":"Session ended   /   "+result.Info;
        return result;
    }
}

// Optional local UI status. It can withhold an old renderer sample but it
// never supplies frame counts, authenticates a package or controls a launch.
sealed class LichiiActivity {
    internal readonly int Phase;
    readonly int pid;
    readonly long birth,since;
    LichiiActivity(int phase,int process,long start,long changed){
        Phase=phase;pid=process;birth=start;since=changed;
    }
    internal string Message {
        get{
            switch(Phase){
                case 1:return "Lichii is scanning your library. FG waits for gameplay.";
                case 2:return "Lichii found games. Start one to measure FG.";
                case 3:return "No games visible in Lichii. Check filters and game folders in the standard app.";
                case 4:return "Lichii is running content. Waiting for a fresh FG sample.";
                case 5:return "Lichii is paused. Resume for a fresh FG sample.";
                case 6:return "Lichii is closing the current session.";
                case 7:return "Lichii reports FG unavailable. Check its in-game status for the reason.";
                case 8:return "Streamline rejected the FG options. Check Lichii for retry timing.";
                case 9:return "Streamline could not confirm a clean presentation. Check Lichii for details.";
                case 10:return "The output window is too small for FG. Enlarge it to retry.";
                case 11:return "FG is waiting for frame inputs. Check again during gameplay.";
                case 12:return "NVIDIA Reflex setup failed. Reopen Lichii to retry FG.";
                default:return "Waiting for Lichii to respond.";
            }
        }
    }
    internal bool Accept(LichiiStatus evidence){
        return Phase==4&&evidence.AfterTransition((since-birth)/(double)TimeSpan.TicksPerSecond);
    }
    internal string AtLaunch(bool direct){
        if(direct&&Phase!=4&&Phase!=5&&Phase<7)return null;
        switch(Phase){
            case 1:return "Lichii opened and started scanning your library.";
            case 2:return "Lichii opened with games visible. See the renderer report during play.";
            case 3:return "No games were visible at launch. Check filters and folders if the list stays empty.";
            case 4:return "Lichii started a session. See the renderer report for measured output.";
            case 5:return "Lichii opened a paused session. Resume to measure FG.";
            case 7:return "Lichii reported FG unavailable at launch. Check its in-game status.";
            case 8:return "FG options were rejected at launch. See the renderer report for the retry.";
            case 9:return "FG presentation was unconfirmed at launch. Check the renderer report.";
            case 10:return "The output window was too small for FG at launch. Try a larger window.";
            case 11:return "Lichii opened without frame inputs. Check the renderer report during gameplay.";
            case 12:return "NVIDIA Reflex failed at launch. Reopen Lichii to retry FG.";
            default:return null;
        }
    }
    internal bool SamePlay(LichiiActivity other){
        return Phase==4&&other!=null&&other.Phase==4&&pid==other.pid&&birth==other.birth&&since==other.since;
    }
    internal static LichiiActivity Read(string name,int pid,long birth,Func<uint> tick,Func<long> now){
        var waiting=new LichiiActivity(0,pid,birth,0);
        try{
            using(var map=MemoryMappedFile.OpenExisting(name,MemoryMappedFileRights.Read))
            using(var view=map.CreateViewAccessor(0,32,MemoryMappedFileAccess.Read)){
                int sequence=view.ReadInt32(0);
                System.Threading.Thread.MemoryBarrier();
                int process=view.ReadInt32(4),phase=view.ReadInt32(16);
                long start=view.ReadInt64(8),changed=view.ReadInt64(24);
                uint written=view.ReadUInt32(20);
                System.Threading.Thread.MemoryBarrier();
                if(sequence==0||(sequence&1)!=0||sequence!=view.ReadInt32(0)||
                    process!=pid||start!=birth||changed<birth||changed>now()||
                    unchecked(tick()-written)>2500||phase<1||phase>12)return waiting;
                return new LichiiActivity(phase,pid,birth,changed);
            }
        }catch(FileNotFoundException){return null;} // Earlier editions have no UI signal.
        catch(Exception){return waiting;}
    }
    internal static LichiiActivity Find(RendererFG.PortPlan plan,out string root,out string note,string expected=null){
        root=null;note="";
        var processes=Process.GetProcessesByName("lichii");
        try{
            var p=processes.Length==1?processes[0]:null;
            string exe=p==null?null:p.MainModule.FileName;
            if(expected==null)root=plan.ReportRoot(processes.Length,exe,out note);
            else if(String.Equals(exe,Path.Combine(expected,"lichii.exe"),StringComparison.OrdinalIgnoreCase))root=expected;
            if(root==null||p==null||root==plan.Bundle.Root)return null;
            var state=Read(@"Local\FrameDeck.Lichii4x.UI.1."+p.Id.ToString(CultureInfo.InvariantCulture),
                p.Id,p.StartTime.ToUniversalTime().ToFileTimeUtc(),()=>unchecked((uint)Environment.TickCount),()=>DateTime.UtcNow.ToFileTimeUtc());
            if(!p.HasExited)return state;
            root=null;return null;
        }catch(Exception ex){if(Game.DiskFault(ex))throw;root=null;return null;}
        finally{foreach(var p in processes)p.Dispose();}
    }
}

// Both editions use lichii.exe. Match the profile and process before treating
// a renderer sample as recent. Never retain paths or arbitrary log messages.
sealed class LichiiLog {
    internal LichiiStatus Evidence;
    string programRoot;
    bool portable,eligible;
    DateTime written;
    Compare.FileId identity;
    long bytes;
    // A Windows writer can flush new records while the file timestamp still
    // reflects an earlier write. Track numeric evidence only. Require two
    // snapshots of the same process and file, with overlapping measurements.
    internal sealed class Progress {
        Compare.FileId id;
        int pid;
        DateTime birth,seen;
        long length;
        LichiiStatus.Window last;
        bool advanced;
        internal bool Observe(LichiiLog log,int process,DateTime start,DateTime now){
            var records=log.Evidence.ProgressWindows();
            if(process<=0||records.Length==0)return false;
            var current=records[records.Length-1];
            lock(this){
                bool same=last!=null&&pid==process&&birth==start&&id.Same(log.identity)&&
                    now>=seen&&now<=seen.AddSeconds(8)&&log.bytes>=length;
                advanced=same&&(current.Same(last)?advanced:
                    log.bytes>length&&current.End>last.End&&records.Any(r=>r.Same(last)));
                pid=process;birth=start;seen=now;id=log.identity;length=log.bytes;last=current;
                return advanced;
            }
        }
    }
    static readonly Progress live=new Progress();
    static byte[] ReadBytes(FileStream file,long start,int size){
        var bytes=new byte[size];
        file.Position=start;
        for(int count=0;count<size;){
            int n=file.Read(bytes,count,size-count);
            if(n==0)throw new EndOfStreamException();
            count+=n;
        }
        return bytes;
    }
    internal static LichiiLog Load(string folder,bool portable,string root=null){
        if(!Directory.Exists(folder))return null;
        Game.CheckPath(folder);
        var logs=new[]{"eden_log.txt","eden_log_2.txt"}.Select(n=>new FileInfo(Path.Combine(folder,n)))
            .Where(f=>f.Exists&&(f.Attributes&(FileAttributes.ReparsePoint|FileAttributes.Offline))==0)
            .OrderByDescending(f=>f.LastWriteTimeUtc).ToArray();
        if(logs.Length==0)return null;
        var log=logs[0];
        using(var file=new FileStream(log.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
            Compare.FileId id;
            if(!Compare.GetFileInformationByHandle(file.SafeFileHandle,out id)||id.links!=1)
                throw new IOException("Cannot identify the Lichii log.");
            long size=file.Length;
            byte[] head=ReadBytes(file,0,(int)Math.Min(4096,size));
            string header=Encoding.UTF8.GetString(head);
            int length=(int)Math.Min(262144,size);
            byte[] data=ReadBytes(file,size-length,length);
            int first=size==length?0:Array.IndexOf(data,(byte)10)+1;
            int end=Array.LastIndexOf(data,(byte)10)+1;
            string text=end<=first?"":Encoding.UTF8.GetString(data,first,end-first);
            var evidence=LichiiStatus.Read(text,portable);
            bool stable=SessionHistory.VerifyStream(file,size,data.Skip(Math.Max(0,length-256)).ToArray(),head.Take(256).ToArray());
            return new LichiiLog{Evidence=evidence,portable=portable,programRoot=root??RendererFG.FourRoot,written=log.LastWriteTimeUtc,
                identity=id,bytes=size,
                eligible=stable&&end==length&&header.Contains("Lichii Version:")&&
                    (logs.Length==1||logs[1].LastWriteTimeUtc<log.LastWriteTimeUtc)};
        }
    }
    internal bool Matches(string exe,string fourRoot,DateTime start,DateTime now,bool acceptBase=false,Progress progress=null,int pid=0){
        int window=portable?8:30;
        double elapsed=(now-start).TotalSeconds;
        if(!eligible||start>written||written>now||
           String.IsNullOrEmpty(exe)||!Evidence.Fresh(elapsed,window)&&
           !(portable&&acceptBase&&Evidence.BaseReading(elapsed)!=null))return false;
        if(portable){
            if(!String.Equals(exe,Path.Combine(fourRoot,"lichii.exe"),StringComparison.OrdinalIgnoreCase))return false;
            bool moving=progress!=null&&progress.Observe(this,pid,start,now);
            return moving||(now-written).TotalSeconds<=window;
        }
        if((now-written).TotalSeconds>window)return false;
        if(!LaunchPadApps.StandardRenderer(exe,fourRoot))return false;
        // Only an absent user directory selects Roaming. Access errors must
        // not turn an unknown portable profile into a stock match.
        try{File.GetAttributes(Path.Combine(Path.GetDirectoryName(exe),"user"));return false;}
        catch(FileNotFoundException){return true;}
    }
    internal string WindowNote {get;private set;}
    string Session(out int pid,out long birth){
        WindowNote="";
        pid=0;birth=0;
        if(!eligible||!Evidence.Positive&&(!portable||!Evidence.MayReportBase))return null;
        var list=Process.GetProcessesByName("lichii");
        try{
            if(list.Length!=1||RendererFG.OtherEmulators.Any(Lossless.Running))return null;
            var p=list[0];
            DateTime start=p.StartTime.ToUniversalTime();
            if(Matches(p.MainModule.FileName,programRoot,start,DateTime.UtcNow,true,live,p.Id)){
                var screen=Evidence.Positive?DisplayTarget.ReportWindow(p):DisplayTarget.Foreground(p.Id,false);
                if(!Evidence.Positive&&!screen.Known)return null;
                string note=RendererMonitor.DisplayNote(screen,portable,DisplayTarget.Other240);
                if(p.HasExited||!Matches(p.MainModule.FileName,programRoot,start,DateTime.UtcNow,true,live,p.Id))return null;
                WindowNote=note;
                pid=p.Id;birth=start.ToFileTimeUtc();
                return "lichii-"+p.Id+"-"+start.Ticks;
            }
        }catch(Exception ex){if(Game.DiskFault(ex))throw;}
        finally{foreach(var p in list)p.Dispose();}
        return null;
    }
    internal string Describe(out string session){
        string unused;
        LichiiStatus.Pair pair;
        return Describe(out session,out unused,out pair);
    }
    internal string Describe(out string session,out string trend,out LichiiStatus.Pair pair){
        int pid;long birth;
        session=Session(out pid,out birth);
        trend=Evidence.Trend;
        if(session!=null&&!Evidence.Positive){
            RendererFG.Status status=null;
            try{status=RendererFG.ReadStatus(Path.Combine(programRoot,"RTXMFG-Universal.status.json"));}
            catch(Exception ex){if(Game.DiskFault(ex))throw;}
            pair=Evidence.ExplainHold(status,pid,birth,DateTime.UtcNow);
            if(pair!=null){
                trend="";
                return "Recent check   /   "+pair.Text.Replace("\n","   ·   ")+WindowNote;
            }
            session=null;
        }
        var reason=RendererFG.TwoReason.Unknown;
        // Optional corroboration, never a replacement for renderer counts.
        if(portable&&session!=null&&Evidence.CheckOverride){
            try{
                string path=Path.Combine(programRoot,"RTXMFG-Universal.status.json");
                var status=RendererFG.ReadStatus(path);
                trend=Evidence.WithOverride(status,pid,birth,DateTime.UtcNow,out reason);
            }catch(Exception ex){if(Game.DiskFault(ex))throw;}
        }
        pair=null;
        if(portable&&session!=null){
            double elapsed=(DateTime.UtcNow-DateTime.FromFileTimeUtc(birth)).TotalSeconds;
            pair=Evidence.RecentPair(WindowNote,reason,elapsed);
            trend+=pair==null?Evidence.TimingHint(elapsed):pair.Timing;
        }
        return (session==null?"Last log":"Recent sample")+"   /   "+Evidence.Info+WindowNote;
    }
}

static partial class RendererFG {
    internal enum StreamMode { Unavailable, Adaptive, Native2, Native4 }
    internal sealed class StreamPreview {
        internal readonly bool Shared,Ready;
        internal readonly StreamMode Mode;
        internal readonly string Summary,Identity,SettingsKey;
        internal string RuntimeKey;
        internal StreamPreview(string root,string cfg,bool shared,StreamMode mode,bool hasBackup){
            Mode=mode;Shared=shared;
            string next=StreamTune(cfg,mode);
            Identity=TrialOutput.Digest(root,cfg,mode.ToString());
            SettingsKey=TrialOutput.Digest(root,cfg);
            Ready=next==cfg;
            if(Ready){
                Summary="Saved settings match. Check the renderer report during play.";
                return;
            }
            if(hasBackup)throw new IOException("Review the existing Streamline backup before changing profiles.");
            var changes=new System.Collections.Generic.List<string>();
            foreach(string field in new[]{"nvidia_dlss","frame_gen","frame_gen_type",mode==StreamMode.Adaptive?"frame_gen_target_rate":"frame_gen_multiplier"}){
                if(LichiiStatus.Setting(cfg,field)==LichiiStatus.Setting(next,field)&&
                    LichiiStatus.Setting(cfg,field+@"\default")==LichiiStatus.Setting(next,field+@"\default"))continue;
                switch(field){
                    case "nvidia_dlss":changes.Add("enable NVIDIA DLSS");break;
                    case "frame_gen":changes.Add("enable frame generation");break;
                    case "frame_gen_type":changes.Add(mode==StreamMode.Adaptive?"select integrated LSFG":"select DLSS-G");break;
                    case "frame_gen_target_rate":changes.Add("target 240 FPS");break;
                    case "frame_gen_multiplier":changes.Add(mode==StreamMode.Native2?"set 2×":"set 4×");break;
                }
            }
            Summary=(shared?"Lichii and Eden will ":"Lichii will ")+String.Join(", ",changes)+".";
        }
    }
    internal static StreamPreview PreviewStream(StreamMode mode){
        string root=Lichii;
        bool shared=Shared;
        string cfg=Read(Path.Combine(root,@"config\qt-config.ini"));
        var preview=new StreamPreview(root,cfg,shared,mode,StreamBackup(RuntimeSet.Home)!=null);
        using(var files=new StreamGuard())preview.RuntimeKey=files.Inspect(root,mode);
        CheckExternal(false);
        if(root!=Lichii||shared!=Shared)throw new IOException("Lichii storage changed. Check again.");
        return preview;
    }
    internal static StreamMode StreamPlan(Hardware gpu){
        return !gpu.Dlss?StreamMode.Unavailable:gpu.Family==GpuFamily.RTX50?StreamMode.Native4:
            gpu.Native?StreamMode.Native2:StreamMode.Adaptive;
    }
    internal static string StreamName(StreamMode mode){
        switch(mode){
            case StreamMode.Adaptive:return "DLSS + LSFG · target 240";
            case StreamMode.Native2:return "DLSS + DLSS-G 2×";
            case StreamMode.Native4:return "DLSS + DLSS-G 4×";
            default:return "Streamline unavailable";
        }
    }
    internal static string StreamTune(string cfg,StreamMode mode){
        if(mode!=StreamMode.Adaptive&&mode!=StreamMode.Native2&&mode!=StreamMode.Native4)
            throw new IOException("Choose one supported RTX adapter.");
        if(LichiiStatus.Setting(cfg,"backend")!="1")throw new IOException("Choose Vulkan in Lichii.");
        foreach(string name in new[]{"nvidia_dlss","frame_gen","frame_gen_type",
            mode==StreamMode.Adaptive?"frame_gen_target_rate":"frame_gen_multiplier"}){
            // Check ambiguous sections and casing even on keys which Qt rewrites.
            LichiiStatus.Setting(cfg,name);
            LichiiStatus.Setting(cfg,name+@"\default");
            cfg=Replace(cfg,"[Renderer]",name+@"\default","false","true|false");
        }
        cfg=Replace(cfg,"[Renderer]","nvidia_dlss","true","true|false");
        cfg=Replace(cfg,"[Renderer]","frame_gen","true","true|false");
        cfg=Replace(cfg,"[Renderer]","frame_gen_type",mode==StreamMode.Adaptive?"0":"2","0|1|2|3");
        return mode==StreamMode.Adaptive?
            Replace(cfg,"[Renderer]","frame_gen_target_rate","240","0|60|90|120|144|165|180|240"):
            Replace(cfg,"[Renderer]","frame_gen_multiplier",mode==StreamMode.Native2?"2":"4","2|3|4");
    }
    internal static string StreamUndo(string backup,string cfg,StreamMode mode){
        string applied=StreamTune(backup,mode);
        if(StreamTune(cfg,mode)!=cfg)throw new IOException("Streamline settings changed. Kept your edits and backup.");
        string[] old=backup.Split('\n'),after=applied.Split('\n');
        for(int i=0;i<old.Length;i++){
            if(old[i]==after[i])continue;
            var parts=old[i].Trim().Split('=');
            cfg=Replace(cfg,"[Renderer]",parts[0].Trim(),parts[1].Trim(),after[i].Trim().Split('=')[1].Trim());
        }
        return cfg;
    }
    // Inspect installed files only. Version resources cannot prove that the
    // driver or the current title will actually load these plugins.
    internal static void StreamFiles(string root,StreamMode mode,Func<string,string> version,Action<string> inspect=null){
        string dir=Path.Combine(root,"streamline");
        string release=null;
        foreach(string name in new[]{"sl.interposer","sl.common","sl.dlss","sl.dlss_g","sl.reflex","sl.pcl"}){
            string path=Path.Combine(dir,name+".dll");
            if(!File.Exists(path)&&mode==StreamMode.Adaptive&&(name=="sl.dlss_g"||name=="sl.reflex"||name=="sl.pcl"))continue;
            RequireLocal(path);
            if(inspect!=null)inspect(path);
            string actual=version(path);
            if(String.IsNullOrWhiteSpace(actual)||release!=null&&release!=actual)
                throw new IOException("Repair the mixed Streamline release in Lichii Graphics.");
            release=actual;
        }
        string dlss=Path.Combine(dir,"nvngx_dlss.dll");
        var required=new List<string>{File.Exists(dlss)?dlss:Path.Combine(dir,@"nvidia-app\nvngx_dlss.dll")};
        if(mode==StreamMode.Adaptive)required.Add(Path.Combine(root,@"lossless\Lossless.dll"));
        if(mode!=StreamMode.Adaptive||File.Exists(Path.Combine(dir,"nvngx_dlssg.dll")))required.Add(Path.Combine(dir,"nvngx_dlssg.dll"));
        if(mode!=StreamMode.Adaptive||File.Exists(Path.Combine(dir,"NvLowLatencyVk.dll")))required.Add(Path.Combine(dir,"NvLowLatencyVk.dll"));
        foreach(string path in required){
            RequireLocal(path);
            if(inspect!=null)inspect(path);
        }
    }
    // Run the offline trust check on the preview worker. At apply time
    // compare the exact bytes and keep read handles through the INI commit.
    internal sealed class StreamGuard : IDisposable {
        readonly List<FileStream> held=new List<FileStream>();
        readonly List<string> parts=new List<string>();
        bool disposed;
        internal string Inspect(string root,StreamMode mode,string expected=null){
            if(disposed||held.Count!=0)throw new InvalidOperationException("Already checked.");
            StreamFiles(root,mode,p=>FileVersionInfo.GetVersionInfo(p).FileVersion,delegate(string path){
                var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
                held.Add(stream);
                string name=Path.GetFileName(path);
                if(stream.Length>268435456||!Game.X64(path,true))throw new IOException("Check the x64 copy of "+name+" in Lichii.");
                if(expected==null&&name!="Lossless.dll"&&!NvidiaFile.Trusted(path))
                    throw new IOException("Cannot verify the NVIDIA signature on "+name+". Check Lichii Graphics.");
                parts.Add(path);
                parts.Add(RuntimeSet.Hash(path));
            });
            string key=TrialOutput.Digest(parts.ToArray());
            if(expected!=null&&expected!=key)throw new IOException("Lichii runtime files changed. Check again.");
            return key;
        }
        internal void CheckPaths(string root,StreamMode mode){
            if(disposed||held.Count==0)throw new IOException("Streamline check expired. Check again.");
            int count=0;
            StreamFiles(root,mode,p=>FileVersionInfo.GetVersionInfo(p).FileVersion,delegate(string path){
                if(count>=held.Count||held[count++].Name!=path)throw new IOException("Lichii runtime selection changed. Check again.");
            });
            if(count!=held.Count)throw new IOException("Lichii runtime selection changed. Check again.");
        }
        public void Dispose(){disposed=true;foreach(var file in held)file.Dispose();}
    }
    static void RequireLocal(string path){
        if(!SteamInstall.Regular(path))throw new IOException("Missing or linked "+Path.GetFileName(path)+". Check Lichii Graphics.");
        Game.CheckPath(Path.GetDirectoryName(path));
        if(new FileInfo(path).Length==0)throw new IOException("Empty "+Path.GetFileName(path)+". Check Lichii Graphics.");
    }
    const string Prefix="before-lichii-streamline-";
    internal static string StreamBackup(string home){
        if(!Directory.Exists(home))return null;
        Game.CheckPath(home);
        var files=Directory.EnumerateFiles(home,Prefix+"*.ini").Take(2).ToArray();
        if(files.Length>1)throw new IOException("Multiple Lichii backups. Check the FrameDeck folder.");
        return files.FirstOrDefault();
    }
    static string StreamPath(string home,string file,string backup,StreamMode mode){
        return Path.Combine(home,Prefix+TrialOutput.Digest(file,backup,mode.ToString())+".ini");
    }
    internal static string RestoreStream(bool shared){
        return CommitStream(Lichii,true,shared,StreamMode.Unavailable,null,null);
    }
    // Only the checksum pass and device query run on the worker. The caller
    // must accept this exact preview on the dispatcher before any write.
    internal static Func<string> PrepareStream(StreamGuard files,bool shared,StreamMode mode,StreamPreview preview){
        if(preview==null||preview.Ready||preview.Shared!=shared||preview.Mode!=mode||String.IsNullOrEmpty(preview.RuntimeKey))
            throw new IOException("Lichii setup changed. Check again.");
        string root=Lichii;
        Closed(false);
        files.Inspect(root,mode,preview.RuntimeKey);
        Hardware.Detect();
        return delegate{
            files.CheckPaths(root,mode);
            return CommitStream(root,false,shared,mode,preview,files);
        };
    }
    static string CommitStream(string root,bool restore,bool shared,StreamMode mode,StreamPreview preview,StreamGuard files){
        Action<bool> check=delegate(bool fgOff){
            if(Shared!=shared||root!=Lichii)throw new IOException("Lichii storage changed. Reopen Launchers.");
            Game.CheckPath(Path.Combine(root,"config"));
            if(!restore){
                if(mode!=StreamPlan(Hardware.Current))throw new IOException("Adapter changed. Reopen Launchers.");
                files.CheckPaths(root,mode);
            }
            if(!fgOff)CheckExternal(false);
            Closed(false);
        };
        Closed(false);
        return StreamSave(RuntimeSet.Home,Path.Combine(root,@"config\qt-config.ini"),restore,mode,check,restore?null:preview.Identity);
    }
    internal static string StreamSave(string home,string file,bool restore,StreamMode mode,Action<bool> check,string identity=null){
        string original=Read(file),next,prior=null;
        if(identity!=null&&identity!=TrialOutput.Digest(Path.GetDirectoryName(Path.GetDirectoryName(file)),original,mode.ToString()))
            throw new IOException("Lichii settings changed. Check again to see the new plan.");
        Directory.CreateDirectory(home);Game.CheckPath(home);
        string backup=StreamBackup(home);
        if(restore){
            if(backup==null)throw new IOException("No Streamline backup.");
            prior=Read(backup);
            mode=new[]{StreamMode.Adaptive,StreamMode.Native2,StreamMode.Native4}
                .FirstOrDefault(m=>StreamPath(home,file,prior,m)==backup);
            if(mode==StreamMode.Unavailable)throw new IOException("Backup or Lichii folder changed.");
            // If the original values are already back (e.g. an interrupted
            // archive), retire the receipt without rewriting a manual edit.
            next=StreamUndo(prior,StreamTune(original,mode),mode)==original?original:StreamUndo(prior,original,mode);
        }else{
            next=StreamTune(original,mode);
            if(original==next){check(false);return "Already requested. Check the renderer report during play.";}
            if(backup!=null)throw new IOException("Review the existing Streamline backup before changing profiles.");
            backup=StreamPath(home,file,original,mode);
        }
        bool fgOff=restore&&LichiiStatus.Setting(next,"frame_gen")=="false"&&LichiiStatus.Setting(next,@"frame_gen\default")=="false";
        SaveLauncher(file,backup,original,next,prior,restore,"lichii-",()=>check(fgOff));
        return restore?"Lichii settings restored.":StreamName(mode)+" requested. Check the renderer report during play.";
    }
}

// Retain whole renderer intervals only. Two reads can be joined only when
// the newer tail contains the exact end of the older tail. A gap, title
// change or mode transition replaces the series instead of filling it in.
sealed class LichiiTimeline {
    readonly List<LichiiStatus.Window> points=new List<LichiiStatus.Window>();
    // The chart is capped at one minute. Keep only scalar totals for the
    // contiguous stretch and a timestamped summary after the chart expires.
    long spanMs,hitMs,baseFrames,outputFrames,fourPresents,samples;
    long lowBaseMs,modeMs,missingFramesMs;
    string recapSession;
    double recapEnd;
    DateTime erased;
    internal string Recap {get;private set;}
    string previousStretch;
    string pausedSession;
    double pausedEnd;
    internal bool HasLongerSample {get{return samples>points.Count;}}
    string session;
    DateTime last;
    internal int Revision {get;private set;}
    internal int Count {get{return points.Count;}}
    internal IEnumerable<LichiiStatus.Window> Points {get{return points;}}
    internal long Duration {get{return points.Sum(p=>p.Milliseconds);}}
    internal long Hit {get{return points.Where(p=>p.OnTarget).Sum(p=>p.Milliseconds);}}
    internal void Clear(){
        if(Recap!=null){Recap=null;Revision++;}
        recapSession=null;recapEnd=0;previousStretch=null;
        pausedSession=null;pausedEnd=0;
        Break();
    }
    internal void Forget(DateTime now){Clear();erased=now;}
    void Break(){
        if(points.Count!=0)Revision++;
        points.Clear();session=null;
        spanMs=hitMs=baseFrames=outputFrames=fourPresents=samples=0;
        lowBaseMs=modeMs=missingFramesMs=0;
    }
    internal void Expire(DateTime now){
        if(now<last)Clear();
        else if(now-last>=TimeSpan.FromSeconds(12))Break();
    }
    internal void Observe(RendererMonitor.Reading sample,DateTime now){
        Expire(now);
        // Only the foreground-validated three-interval path emits band 1.
        // Keep a dated note separate from the positive chart and averages.
        if(sample!=null&&!String.IsNullOrEmpty(sample.Session)&&sample.Pair!=null&&
           sample.Pair.Band==1&&sample.Intervals==null){
            var pair=sample.Pair;
            var id=TrialOutput.Digest(sample.Session);
            if(recapSession==id&&pair.End<=recapEnd)return;
            Break();
            if(erased!=default(DateTime)){
                if(now<erased){erased=now;return;}
                if((now-erased).TotalSeconds<31)return;
            }
            if(id!=recapSession)previousStretch=null;
            recapSession=id;recapEnd=pair.End;last=now;
            pausedSession=id;pausedEnd=pair.End;
            Recap="Checked "+now.ToLocalTime().ToString("G")+"   ·   4× configured, 0 generated frames over "+
                Seconds((long)Math.Round((pair.End-pair.Start)*1000))+". Menus or lost focus can pause generation."+
                OutputContext(sample,null)+
                (previousStretch==null?"":"\nEarlier reading from this emulator process, possibly a different game\n"+previousStretch);
            Revision++;
            return;
        }
        if(sample==null||String.IsNullOrEmpty(sample.Session)||sample.Intervals==null||sample.Intervals.Length==0){
            Break();return;
        }
        var next=sample.Intervals;
        // A fresh renderer record can already be eight seconds old, plus
        // up to two seconds for delivery. Do not reconstruct erased history
        // from the tail of the still-running emulator's log.
        if(erased!=default(DateTime)){
            double since=(now-erased).TotalSeconds;
            if(since<0){erased=now;Break();return;}
            if(since>31)erased=default(DateTime);
            else{
                double floor=next.Last().End-since+10;
                next=next.SkipWhile(w=>w.End-w.Seconds<floor).ToArray();
                if(next.Length==0){Break();return;}
            }
        }
        if(recapSession!=null&&next.Last().End<=recapEnd&&
            recapSession==TrialOutput.Digest(sample.Session))return;
        // A recovering log tail can still contain the confirmed pause.
        // Only cut at a verified boundary, retaining isolated 1× dips.
        if(pausedSession!=null&&pausedSession==TrialOutput.Digest(sample.Session)){
            next=next.SkipWhile(w=>w.End<=pausedEnd).ToArray();
            if(next.Length==0)return;
        }
        int overlap=-1;
        if(session==sample.Session&&Count!=0){
            overlap=Array.FindIndex(next,w=>w.Same(points[Count-1]));
            if(overlap>=0){
                for(int k=1;k<=overlap&&k<Count;k++){
                    if(!next[overlap-k].Same(points[Count-1-k])){overlap=-1;break;}
                }
            }
        }
        if(overlap<0)Break();
        if(overlap==next.Length-1)return;
        session=sample.Session;last=now;
        for(int i=overlap+1;i<next.Length;i++){
            var point=next[i];
            points.Add(point);
            samples++;spanMs+=point.Milliseconds;
            if(point.OnTarget)hitMs+=point.Milliseconds;
            // Test the arithmetic ceilings in order for each distinct
            // interval. Faster intervals cannot cancel slower ones.
            if(BelowBand(point.Shown,point.Milliseconds)){
                if(BelowBand(4L*point.Real,point.Milliseconds))lowBaseMs+=point.Milliseconds;
                else if(BelowBand((long)point.Configured*point.Real,point.Milliseconds))modeMs+=point.Milliseconds;
                else missingFramesMs+=point.Milliseconds;
            }
            baseFrames+=point.Real;outputFrames+=point.Shown;fourPresents+=point.Four;
        }
        if(samples>=2){
            recapSession=TrialOutput.Digest(sample.Session);
            recapEnd=next.Last().End;
            Recap=previousStretch="Last continuous sample   ·   "+Seconds(spanMs)+"   ·   Checked "+now.ToLocalTime().ToString("G")+
                "\n"+next.Last().Mode+"   ·   "+LichiiStatus.Ratio(outputFrames,baseFrames)+" measured on average"+
                "\n"+Rate(outputFrames,spanMs)+" FPS average   ·   "+Rate(baseFrames,spanMs)+" real + "+
                Rate(outputFrames-baseFrames,spanMs)+" generated   ·   4× on "+fourPresents+" of "+baseFrames+" presents"+
                "\nIntervals averaging at least 240 FPS covered "+(hitMs*100/spanMs)+"% of this sample."+
                TargetGuide(next.Last())+OutputContext(sample,next.Last());
        }
        while(Duration>60000)points.RemoveAt(0);
        Revision++;
    }
    // A screen observation describes one check, never the whole stretch.
    // Use only formatted diagnostics corroborated by this tail.
    static string OutputContext(RendererMonitor.Reading sample,LichiiStatus.Window point){
        string note=String.IsNullOrEmpty(sample.DisplayNote)?"":"\n"+sample.DisplayNote.TrimStart(' ','·');
        var pair=sample.Pair;
        if(point==null||pair==null||pair.End!=point.End||point.Configured!=4)return note;
        if(!String.IsNullOrEmpty(pair.Timing)&&BelowBand(4L*point.Real,point.Milliseconds))
            note+=pair.Timing+" Waits can overlap.";
        if(pair.Band!=2||
            point.Shown!=2*point.Real||point.Four!=0)return note;
        if(pair.Limit==RendererFG.TwoReason.Fixed)
            return note+"\nAt the last check MFG Unlocker was fixed at 2×. Select Follow game under Frame generation in the mod menu.";
        if(pair.Limit==RendererFG.TwoReason.Reuse)
            return note+"\nAt the last check the mod limited output to 2× after repeated frames. A higher request won’t override that limit.";
        return note;
    }
    static string Seconds(long ms){return (ms/1000m).ToString("0.###",CultureInfo.InvariantCulture)+" s";}
    string TargetGuide(LichiiStatus.Window lastPoint){
        int mode=lastPoint.Configured;
        if(lowBaseMs+modeMs+missingFramesMs==0)
            return hitMs==spanMs?"":" Every interval reached at least 99% of target.";
        var lines=new List<string>{"Intervals below 237.6 FPS (99% of target)"};
        if(lowBaseMs>0)lines.Add(Seconds(lowBaseMs)+" below 59.4 real FPS. Even full 4× would fall short. Check the game’s base frame cap.");
        if(modeMs>0)lines.Add(Seconds(modeMs)+" with enough base FPS for 99% at 4×, but too little for "+mode+"×. "+
            (lastPoint.InitialRetry?"The initial 4× options were rejected. Lichii can retry automatically.":
             lastPoint.Asked>mode?"The renderer reported a cap on the higher request.":"Check the configured multiplier."));
        if(missingFramesMs>0)lines.Add(Seconds(missingFramesMs)+" with enough base FPS for 99% at "+mode+"×. Fewer frames were generated. Check the renderer report during play.");
        return "\n"+String.Join("\n",lines);
    }
    // Show the same rate on every surface. A miss on a 239.97 Hz panel
    // should never round up to the 240 FPS threshold.
    internal static string Rate(long frames,long ms){
        decimal fps=frames*1000m/ms;
        if(fps>=239.95m&&fps<240m||fps>=59.95m&&fps<60m||
           fps>=119.95m&&fps<120m||fps>=79.95m&&fps<80m||
           fps>=118.75m&&fps<118.8m||fps>=79.15m&&fps<79.2m||
           fps>=237.55m&&fps<237.6m||fps>=59.35m&&fps<59.4m)
            return (Math.Floor(fps*100)/100).ToString("0.00",CultureInfo.InvariantCulture);
        return fps.ToString("0.#",CultureInfo.InvariantCulture);
    }
    internal static string Detail(LichiiStatus.Window w){
        return w.Seconds.ToString("0.###",CultureInfo.InvariantCulture)+" s   ·   "+Rate(w.Shown,w.Milliseconds)+
            " FPS   ·   "+Rate(w.Real,w.Milliseconds)+" real + "+Rate(w.Shown-w.Real,w.Milliseconds)+
            " generated   ·   "+w.Four+" of "+w.Real+" presents at 4×";
    }
    internal static bool BelowBand(long frames,long ms){return frames*10000L<2376*ms;}
    internal string Assessment(){
        if(Count<2)return "";
        if(Hit==Duration)return points.All(w=>w.Real==w.Four)
            ?"Every interval reached 240 FPS with full 4×."
            :"Every interval reached 240 FPS, even without continuous 4×.";
        // Ignore small deviations like a 239.97 Hz cap when explaining dips.
        // A low base rate and incomplete generation can occur in the same interval.
        var dips=points.Where(w=>BelowBand(w.Shown,w.Milliseconds)).ToArray();
        if(dips.Length==0)return "";
        int request=dips[0].Configured;
        if(request!=4)return dips[0].Mode+". Reaching 240 FPS at "+request+"× needs at least "+(240/request)+" real FPS.";
        int low=dips.Count(w=>BelowBand(4L*w.Real,w.Milliseconds));
        int shortfall=dips.Count(w=>w.Four<w.Real);
        if(shortfall==0)return "4× held through the dips. Reaching 240 FPS needs 60 real FPS. Check the game’s frame cap.";
        if(low==0)return "Generation fell short of 4×. Full 4× would have reached at least 99% of target at this base rate. Check the renderer report above.";
        return "Intervals below 99% of target   ·   "+dips.Length+" total   ·   "+low+" below 59.4 real FPS   ·   "+shortfall+" below full 4×. These can overlap.";
    }
    internal string Summary(){
        if(Count<2)return "";
        long duration=Duration;
        var low=points.OrderBy(w=>w.Shown/w.Seconds).First();
        return "Intervals averaging at least 240 FPS covered "+(100*Hit/duration)+"% of "+
            (duration/1000.0).ToString("0.###",CultureInfo.InvariantCulture)+" s\n"+
            Rate(points.Sum(w=>w.Shown),duration)+" FPS average   ·   "+Rate(low.Shown,low.Milliseconds)+" FPS lowest interval"+
            (!low.OnTarget&&!BelowBand(low.Shown,low.Milliseconds)?"\nEvery interval reached at least 99% of the target.":"");
    }
}

// The portable renderer is built separately. Never substitute a launcher-discovered
// binary, apply a stock profile or load a DLL from a newly downloaded version.
static partial class RendererFG {
    internal const string FourLaunch="--lichii-4x",FourCheck="--lichii-4x-check",FourMenu="--lichii-4x-home";
    internal const string FourSend="--lichii-4x-send";
    internal static string FourRoot {get{return Path.Combine(RuntimeSet.Home,"Lichii4x");}}
    internal static string FourReport(out string session,out string trend,out LichiiStatus.Pair pair,out LichiiStatus.Window[] intervals,out string displayNote){
        session=null;
        pair=null;intervals=null;displayNote="";
        var ports=CurrentPorts();
        string root,note;
        var state=LichiiActivity.Find(ports,out root,out note);
        trend="";
        if(root==null)return "No single Lichii 4× session confirmed. Check the running edition.";
        if(state!=null&&state.Phase!=4)return state.Message+note;
        var log=LichiiLog.Load(Path.Combine(root,@"user\log"),true,root);
        if(state!=null&&(log==null||!state.Accept(log.Evidence)))return state.Message+note;
        if(log==null)return "Start a game in Lichii 4× for a frame count."+note;
        string report=log.Describe(out session,out trend,out pair);
        if(state!=null){
            string checkedRoot,unused;
            var latest=LichiiActivity.Find(ports,out checkedRoot,out unused,root);
            if(!state.SamePlay(latest)){
                session=null;pair=null;trend="";
                return latest==null?"Lichii session no longer confirmed.":latest.Message+note;
            }
        }
        if(session!=null){
            intervals=log.Evidence.RecentWindows();
            displayNote=log.WindowNote;
        }
        return report+note;
    }
    internal static bool HasFour {get{return Directory.Exists(FourRoot);}}
    internal static Dictionary<string,string> FourFiles(){
        var files=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase){
            {"lichii.exe","B4EEC1EDB0B585C4DCEA14F24A5ABE6CD6CA38DBF9AD872F8753290AC27C4404"},
            {"winmm.dll","AE31D1D40AD47C017E7A61C94B40EE828475EBC544BF4A84711C70B7FA46DB7C"},
            {"nxformat.dll","B7A3EA797B01E7E4FB8FC6374EA535FD0D9C6D12877B706F367B745B9C37FE18"},
            {"nx2_switches.txt","CCEA398DAA25919687441C4F1FA588F1C71936AD926ECA14D8F76D85D9710AF7"},
            {@"pacing\FrameDeck.json","A6F95E1A29D51CBCB6BC6026A8A968614CD0012D7AB5B76F05ECE49B4750D44A"},
            {@"pacing\FrameDeckPresent.dll","B678384355939DA3047FAC447181BE86B1FAFEA6D86EF508F979BDC2C3E9F0A7"},
            {@"user\streamline\NvLowLatencyVk.dll","2A77DC3E1C724B7EEA5755BE0AE7423752E79A2459FAE72181A9F00E3507E5D6"},
            {@"user\streamline\sl.dlss.dll","18871EEA87C90345DA97D8109FAA81EA7D5840E8D99B51B55B0E46CFA177F84E"},
            // The portable renderer is a fixed unit. Changes to the general
            // game SDK catalog must never silently change this manifest.
            {@"user\streamline\nvngx_dlssg.dll","8D59D49B36410DD6B62FEF2503A5871D347415BD85D943FA0848563A95DD50C7"},
            {@"user\streamline\sl.common.dll","38EEA3B4209AFC455636EA372B5933D65FCC13BECEC6C84D101DCFC4D8648F75"},
            {@"user\streamline\sl.dlss_g.dll","3ED9538DF724993BEA8A050195A6A78B9C8C8A566D5B05ADE477AAB3C390E90F"},
            {@"user\streamline\sl.interposer.dll","B1D7395AEBD7B9722841D64DCF7433680020B6A8E421F851C16D5BA0C2182EDF"},
            {@"user\streamline\sl.pcl.dll","5698C38E722318681F215C9FE68E45B9BEDD51378ACC699D8EEE26E961E57770"},
            {@"user\streamline\sl.reflex.dll","443577E869352436FF7EC8F4D9C90418D3E95368436CE219261E0F4F07A38122"}
        };
        return files;
    }
    // Keep old packages usable across FrameDeck releases. Only source-reviewed
    // sets with the same launch contract belong here. Never read a manifest
    // from a downloaded folder or take independent allowlists for each DLL.
    static FourReleases ApprovedFour(){return FourReleases.Frontends(FourFiles());}
    internal sealed class FourReleases {
        internal const string Program="lichii.exe";
        readonly Dictionary<string,Dictionary<string,string>> builds=new Dictionary<string,Dictionary<string,string>>();
        internal IEnumerable<string> Editions {get{return builds.Keys;}}
        readonly string[] paths;
        internal IEnumerable<string> Paths {get{return paths;}}
        internal int Count {get{return paths.Length;}}
        // Each reviewed frontend inherits the full fixed runtime manifest.
        // A runtime change requires its own complete, separately reviewed set.
        internal static FourReleases Frontends(Dictionary<string,string> original,params string[] ids){
            var sets=new List<Dictionary<string,string>>{original};
            foreach(string id in ids){
                var edition=new Dictionary<string,string>(original);
                edition[Program]=id;
                sets.Add(edition);
            }
            return new FourReleases(sets.ToArray());
        }
        internal FourReleases(params Dictionary<string,string>[] sets){
            paths=FourFiles().Keys.OrderBy(name=>name==Program?0:1).ToArray();
            foreach(var set in sets){
                if(set.Count!=paths.Length||paths.Any(name=>!set.ContainsKey(name)||!Regex.IsMatch(set[name]??"",@"\A[0-9A-F]{64}\z"))||
                    builds.Keys.Any(id=>id.Substring(0,8)==set[Program].Substring(0,8)))throw new IOException("Invalid or ambiguous portable release list.");
                builds.Add(set[Program],paths.ToDictionary(name=>name,name=>set[name],StringComparer.OrdinalIgnoreCase));
            }
            if(builds.Count==0)throw new IOException("No reviewed portable releases.");
        }
        internal Dictionary<string,string> Identify(string hash){
            Dictionary<string,string> match;
            if(!builds.TryGetValue(hash,out match))
                throw new IOException("Unrecognized portable lichii.exe. Keep standard updates separate. No files replaced.");
            return new Dictionary<string,string>(match,StringComparer.OrdinalIgnoreCase);
        }
    }
    // A single positional file is supported by the portable Qt frontend.
    // Keep switches, shell commands, network targets and devices out of it.
    internal static bool FourGamePath(string path){
        if(!LaunchPadApps.LocalPath(path)||path.Length>=260||
            !new[]{".xci",".nsp",".nro"}.Contains(Path.GetExtension(path),StringComparer.OrdinalIgnoreCase))return false;
        if(Regex.IsMatch(path,@"\\(?:CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|(?:COM|LPT)[0-9¹²³]) *(?:\.|\\|$)",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))return false;
        try{return Path.GetFullPath(path)==path;}
        catch(ArgumentException){return false;}
        catch(IOException){return false;}
        catch(NotSupportedException){return false;}
    }
    internal static string FourArgument(string path){
        if(!FourGamePath(path))throw new IOException("Choose one local XCI, NSP or NRO game file.");
        return "\""+path+"\"";
    }
    internal static FileStream LockFourGame(string path){
        if(!FourGamePath(path)||new DriveInfo(Path.GetPathRoot(path)).DriveType!=DriveType.Fixed)
            throw new IOException("Choose a game on a local fixed drive.");
        Game.CheckPath(Path.GetDirectoryName(path));
        RequireLocal(path);
        var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        try{CheckFourPaths(new[]{file});return file;}
        catch{file.Dispose();throw;}
    }
    internal static bool SupportsFour(Hardware gpu){
        return String.Equals(gpu.Name,"NVIDIA GeForce RTX 3080",StringComparison.OrdinalIgnoreCase);
    }
    internal static bool OfferFour(Hardware gpu){return SupportsFour(gpu)||gpu.Uncertain;}
    internal static string FourAdvice(Hardware gpu){
        if(SupportsFour(gpu))return "Experimental optical flow is available on this GPU. Keep Lichii focused while checking FPS.";
        if(gpu.Uncertain)return "Portable 4× needs a desktop RTX 3080. Opening the portable edition rechecks the adapter.";
        switch(StreamPlan(gpu)){
            case StreamMode.Native4:return "RTX 50 series   ·   Use standard Lichii for native DLSS-G up to 4× in supported games.";
            case StreamMode.Native2:return "RTX 40 series   ·   Use standard Lichii for native DLSS-G up to 2× in supported games.";
            case StreamMode.Adaptive:return "Use standard Lichii for DLSS and integrated LSFG targeting 240 FPS. This portable edition needs a desktop RTX 3080.";
            default:return "Use standard Lichii and its built-in graphics options. The experimental portable mod needs a desktop RTX 3080.";
        }
    }
    static string FourRequirement(string root,Hardware gpu){
        if(!SupportsFour(gpu))return "This portable edition was tested on a desktop RTX 3080 only.";
        if(root.Contains(";")||Path.Combine(root,"lichii.exe").Length>=1024)return "Unsupported Lichii folder.";
        return null;
    }
    internal static ProcessStartInfo FourInfo(string root,Hardware gpu,bool menu=false,string title=null){
        string requirement=FourRequirement(root,gpu);
        if(requirement!=null)throw new IOException(requirement);
        var info=new ProcessStartInfo(Path.Combine(root,"lichii.exe")){WorkingDirectory=root,UseShellExecute=false};
        if(menu&&title!=null)throw new IOException("Choose a game or Home Menu.");
        if(title!=null)info.Arguments=FourArgument(title);
        if(menu)info.Arguments="-qlaunch";
        PacingEnvironment(info.EnvironmentVariables,info.FileName,Path.Combine(root,"pacing"),Path.Combine(root,@"user\streamline"));
        info.EnvironmentVariables["LICHII_FRAMEDECK_STOCK_PROFILE"]="0";
        info.EnvironmentVariables["EDEN_APPDATA_ROAMING"]=Path.Combine(root,"user");
        return info;
    }
    // A missing binary directory can be recreated from the private recovery
    // package. Never infer absence from denied access or a broken link.
    static bool FourMissing(string path){
        try{
            var attr=File.GetAttributes(path);
            if((attr&(FileAttributes.ReparsePoint|FileAttributes.Offline|FileAttributes.System))!=0)
                throw new IOException("Linked or offline Lichii component. No changes.");
            return false;
        }catch(FileNotFoundException){return true;}
    }
    static bool FourFolder(string root,string folder,bool allowMissing){
        if(folder!=Path.Combine(root,"pacing")&&folder!=Path.Combine(root,@"user\streamline"))
            throw new IOException("Unknown portable folder.");
        Game.CheckPath(Path.GetDirectoryName(folder));
        if(allowMissing&&FourMissing(folder))return false;
        Game.CheckPath(folder);
        if(!Directory.Exists(folder))throw new IOException("Lichii component folder unavailable.");
        return true;
    }
    static void FourLayout(string root,FourReleases releases,bool recover=false){
        FourLayout(root,releases.Paths,recover,false);
    }
    static void FourLayout(string root,IEnumerable<string> paths,bool recover,bool current){
        Game.CheckPath(root);
        if(!current)Game.CheckPath(Path.Combine(root,@"user\config"));
        bool stream=!(current&&recover&&FourMissing(Path.Combine(root,"user")))&&
            FourFolder(root,Path.Combine(root,@"user\streamline"),recover);
        bool pacing=FourFolder(root,Path.Combine(root,"pacing"),recover);
        // Lichii caches NVIDIA App's signed SR model separately. It can change
        // on a driver update, so check its publisher instead of fixing a version.
        string cache=Path.Combine(root,@"user\streamline\nvidia-app");
        if(stream&&!FourMissing(cache)){
            Game.CheckPath(cache);
            if(current&&Directory.EnumerateDirectories(cache).Any())
                throw new IOException("Unexpected folder in the Lichii model cache.");
            foreach(string path in Directory.EnumerateFiles(cache)){
                RequireLocal(path);
                if(current)CheckCachedFile(path);
                if(Path.GetFileName(path)!="nvngx_dlss.dll"||!Game.X64(path,true)||!NvidiaFile.Trusted(path))
                    throw new IOException("Unrecognized cached DLSS model in Lichii 4×.");
                if(current&&FileVersionInfo.GetVersionInfo(path).FileMajorPart<310)
                    throw new IOException("Lichii 4× needs a cached DLSS model version 310 or later.");
            }
        }
        foreach(var dir in new[]{"","pacing",@"user\streamline",@"user\config"}){
            if(current&&dir==@"user\config")continue;
            if(dir=="pacing"&&!pacing||dir==@"user\streamline"&&!stream)continue;
            string full=Path.Combine(root,dir);
            Game.CheckPath(full);
            foreach(string path in Directory.EnumerateFiles(full)){
                string name=Path.GetFileName(path);
                if(paths.Contains(Path.Combine(dir,name),StringComparer.OrdinalIgnoreCase))continue;
                if(Regex.IsMatch(name,@"\.(dll|exe|asi|local|manifest)$",RegexOptions.IgnoreCase)||
                    dir=="pacing"&&name.EndsWith(".json",StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Unexpected component in Lichii 4×. No launch.");
            }
        }
        if(!current)foreach(string name in new[]{@"user\config\qt-config.ini","RTX40MFG-UI.ini"})
            RequireLocal(Path.Combine(root,name));
    }
    static void CheckCachedFile(string path){
        using(var file=File.OpenRead(path))CheckFourPaths(new[]{file});
    }
    static FileStream FourComponent(string source,string hash){
        return FourComponent(source,digest=>digest==hash);
    }
    static FileStream FourComponent(string source,Func<string,bool> accept){
        RequireLocal(source);
        var file=new FileStream(source,FileMode.Open,FileAccess.Read,FileShare.Read);
        try{
            Compare.FileId id;
            if(!Compare.GetFileInformationByHandle(file.SafeFileHandle,out id)||id.links!=1||
                file.Length>134217728||!accept(RuntimeSet.Sum(file)))
                throw new IOException("Check "+Path.GetFileName(source)+". Keep stock updates in the regular Lichii folder.");
            file.Position=0;
            return file;
        }catch{file.Dispose();throw;}
    }
    static void CheckFourPaths(IEnumerable<FileStream> held){
        foreach(var file in held){
            RequireLocal(file.Name);
            using(var current=File.OpenRead(file.Name)){
                Compare.FileId before,after;
                if(!Compare.GetFileInformationByHandle(file.SafeFileHandle,out before)||
                   !Compare.GetFileInformationByHandle(current.SafeFileHandle,out after)||after.links!=1||!before.Same(after))
                    throw new IOException("Portable component changed. Check the files again.");
            }
        }
    }
    internal static int PreviewFour(string root,FourReleases files,Hardware gpu,Action check){
        FourInfo(root,gpu);
        return WithFour(root,files,false,check,null,true);
    }
    static string AuditIssue(Exception e,bool external){
        if(Game.DiskFault(e))return null;
        string subject=external?"Lossless Scaling settings":"Portable files";
        if(e is UnauthorizedAccessException||e is System.Security.SecurityException)return subject+" could not be accessed.";
        if(e is DecoderFallbackException)return subject+" could not be read as UTF-8.";
        if(!(e is IOException))return null;
        return e.GetType()==typeof(IOException)&&e.HResult==new IOException().HResult?e.Message:
            subject+" could not be verified. Check for missing files or locks.";
    }
    internal static string CheckCopies(string root,FourReleases files,Hardware gpu,Action check,bool deep,
        System.Collections.Specialized.StringDictionary environment=null,Action<string> identified=null){
        // Only this read-only audit can continue after a launch conflict.
        // A disk error anywhere still takes priority over all other results.
        var problems=new List<string>();
        string requirement=FourRequirement(root,gpu);
        string pacing=PacingConflict(environment??new ProcessStartInfo().EnvironmentVariables,true);
        if(requirement!=null)problems.Add(requirement);
        if(pacing!=null)problems.Add(pacing);
        Action recheck=delegate{
            try{check();}
            catch(Exception e){
                string issue=AuditIssue(e,true);
                if(issue==null)throw;
                if(!problems.Contains(issue))problems.Add(issue);
            }
        };
        string report;
        try{report=AuditCopies(root,files,recheck,deep,requirement==null&&pacing==null,()=>problems.Count==0,identified);}
        catch(Exception e){
            report=AuditIssue(e,false);
            if(report==null)throw;
            if(problems.Count==0)throw new IOException(report,e);
        }
        if(problems.Count!=0)throw new IOException(String.Join("\n",problems)+"\n"+report);
        return report;
    }
    static string AuditCopies(string root,FourReleases files,Action check,bool deep,bool canRepair,Func<bool> canOpen,Action<string> identified){
        string action=canRepair?" Choose Repair copies.":" Repair requires a compatible launch setup.";
        if(deep){
            var result=new FourRecovery{Count=files.Count};
            WithFour(root,files,false,check,null,true,result);
            if(identified!=null)identified(result.ProgramId);
            if(result.Restored==0&&result.BackedUp==0)return result.Edition+"Both copies verified. "+result.Count+" program files in each folder.";
            return result.Edition+"Missing program files   ·   "+result.Restored+" in portable   ·   "+result.BackedUp+
                " in recovery."+action+" No files changed.";
        }
        string edition=null;
        int missing=WithFour(root,files,false,check,null,true,identified:id=>edition=id);
        if(identified!=null)identified(edition);
        string summary=FourSummary(missing,canOpen());
        if(missing!=0&&canRepair&&!canOpen())summary+=action;
        // Don't hash an extra emulator and SDK on every visit. Check for
        // missing backup names here and verify contents on explicit request.
        string cache=root+".recovery";
        try{
            int gaps=0;
            foreach(string name in files.Paths){
                var path=Path.Combine(cache,name);
                if(!RecoveryFolder(cache,Path.GetDirectoryName(path),false)||FourMissing(path))gaps++;
                else if(!SteamInstall.Regular(path))return summary+" Recovery is blocked at "+Path.GetFileName(path)+". Use Check files for details.";
            }
            return summary+(gaps==0?" Use Check files to verify both copies.":
                " Recovery is missing "+gaps+(gaps==1?" file.":" files.")+action);
        }catch(Exception e){
            if(Game.DiskFault(e))throw;
            return summary+" Could not inspect the recovery folder. Use Check files for details.";
        }
    }
    internal static string CheckFourProfile(Func<string> resolve,string expected){
        string path=resolve();
        if(expected!=null&&!String.Equals(path,expected,StringComparison.OrdinalIgnoreCase))
            throw new IOException("Lichii profile changed. Check the standard setup.");
        RequireLocal(path);
        using(var input=File.OpenRead(path))CheckFourPaths(new[]{input});
        if(!String.Equals(path,resolve(),StringComparison.OrdinalIgnoreCase))
            throw new IOException("Lichii profile changed. Check the standard setup.");
        return path;
    }
    internal static string CheckCopies(Hardware gpu,bool deep,Action<FourBuild> offer,System.Threading.CancellationToken stop,string stockPath=null){
        string id=null;
        var releases=ApprovedFour();
        stop.ThrowIfCancellationRequested();
        var ports=CurrentPorts();
        var current=ports.Resolve();
        bool managed=current.Selected();
        string standard=StockProbe.Read(stockPath).Describe(managed?current.Number:0);
        string active="";
        if(managed){
            current.Info(gpu,false,null);
            CheckFourProfile(()=>FileFor(false),null);
            CheckExternal(false);
            active=(deep?current.Audit(stop.ThrowIfCancellationRequested):current.Label+" selected. Check files to verify the current edition.")+
                "\nSeparate library and recovery: ";
        }
        string report;
        try{
            report=CheckCopies(FourRoot,releases,gpu,()=>{
                stop.ThrowIfCancellationRequested();CheckExternal(false);
            },deep,identified:digest=>id=digest);
        }catch(IOException ex){
            if(!managed||Game.DiskFault(ex))throw;
            throw new IOException(standard+"\n"+active+ex.Message,ex);
        }
        ports.Recheck();
        if(managed!=current.Selected())throw new IOException("Library choice changed. Check again.");
        return standard+"\n"+active+(deep?"":"Portable "+id.Substring(0,8)+"   ·   ")+report+
            FourBuild.Discover(FourRoot,releases,id,offer,stop.ThrowIfCancellationRequested);
    }
    internal static string FourSummary(int missing,bool canOpen=true){
        if(missing==0)return "Files checked. Opening rechecks this package and Auto Scale rules.";
        if(!canOpen)return "Portable files missing   ·   "+missing+". Verified recovery sources available.";
        return "Open to restore "+missing+(missing==1?" missing file":" missing files")+" from the verified local copy. Your profile stays in place.";
    }
    // Only the explicit maintenance action can populate the backup. Opening
    // the emulator does not depend on an intact second copy of a healthy file.
    internal sealed class FourRecovery {
        internal int Restored,BackedUp,Count;
        internal string Edition,ProgramId;
        internal string Summary(){
            string result=Edition+"Verified "+Count+" program files in each folder. ";
            return result+(Restored+BackedUp==0?"Both copies were complete.":
                "Restored "+Restored+" in the portable package and "+BackedUp+" in recovery.");
        }
    }
    internal static bool RecoveryFolder(string cache,string parent,bool create){
        Game.CheckPath(Path.GetDirectoryName(cache));
        var dirs=new List<string>{cache};
        if(parent==Path.Combine(cache,"pacing"))dirs.Add(parent);
        else if(parent==Path.Combine(cache,@"user\streamline")){
            dirs.Add(Path.Combine(cache,"user"));dirs.Add(parent);
        }else if(parent!=cache)throw new IOException("Unexpected recovery folder.");
        foreach(string dir in dirs){
            if(FourMissing(dir)){
                if(!create)return false;
                Game.CheckPath(Path.GetDirectoryName(dir));
                Directory.CreateDirectory(dir);
            }
            Game.CheckPath(dir);
            if(!Directory.Exists(dir))throw new IOException("A file blocks the recovery folder.");
        }
        return true;
    }
    // A manually selected backup contributes only the reviewed program
    // components. Never enumerate its folders or inspect player data.
    internal sealed class FourSource : IDisposable {
        internal readonly Dictionary<string,FileStream> Parts=new Dictionary<string,FileStream>();
        internal readonly string Id;
        internal FourSource(string selected,FourReleases releases){
            if(!LaunchPadApps.LocalPath(selected)||selected.Length>=260||
                !String.Equals(Path.GetFileName(selected),FourReleases.Program,StringComparison.OrdinalIgnoreCase)||
                !String.Equals(Path.GetFullPath(selected),selected,StringComparison.OrdinalIgnoreCase)||
                new DriveInfo(Path.GetPathRoot(selected)).DriveType!=DriveType.Fixed)
                throw new IOException("Choose lichii.exe in a complete portable backup on a local drive.");
            var folder=Path.GetDirectoryName(selected);
            Game.CheckPath(folder);
            Dictionary<string,string> manifest=null;
            try{
                Parts.Add(FourReleases.Program,FourComponent(selected,digest=>{
                    manifest=releases.Identify(digest);
                    return true;
                }));
                Id=manifest[FourReleases.Program];
                foreach(string name in releases.Paths){
                    if(name==FourReleases.Program)continue;
                    string path=Path.Combine(folder,name);
                    Game.CheckPath(Path.GetDirectoryName(path));
                    Parts.Add(name,FourComponent(path,manifest[name]));
                }
                CheckFourPaths(Parts.Values);
            }catch{Dispose();throw;}
        }
        public void Dispose(){foreach(var part in Parts.Values)part.Dispose();}
    }
    internal static FourRecovery RepairFourCopies(string root,FourReleases files,Action idle,string selected=null){
        var recovery=new FourRecovery{Count=files.Count};
        if(selected!=null)idle();
        using(var source=selected==null?null:new FourSource(selected,files))
            WithFour(root,files,true,idle,null,false,recovery,source);
        return recovery;
    }
    const string FourGate=@"Local\FrameDeck.Lichii4x.Open";
    internal static FourRecovery RepairFourCopies(Hardware gpu,System.Threading.CancellationToken stop,string selected=null){
        bool owner;
        using(var gate=new System.Threading.Mutex(false,FourGate,out owner)){
            if(!owner)throw new IOException("Lichii 4× is already starting or checking its backup.");
            FourInfo(FourRoot,gpu);
            return RepairFourCopies(FourRoot,ApprovedFour(),delegate{
                stop.ThrowIfCancellationRequested();
                Closed(false);
                stop.ThrowIfCancellationRequested();
            },selected);
        }
    }
    [System.Runtime.InteropServices.DllImport("kernel32.dll",SetLastError=true)]
    static extern bool SetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle file,
        int type,byte[] data,uint size);
    static void RenameFour(FileStream output,string file){
        Game.CheckPath(Path.GetDirectoryName(file));
        var name=Encoding.Unicode.GetBytes(Path.GetFullPath(file));
        int lengthOffset=2*IntPtr.Size;
        var data=new byte[lengthOffset+4+name.Length+2];
        BitConverter.GetBytes(name.Length).CopyTo(data,lengthOffset);
        name.CopyTo(data,lengthOffset+4);
        if(!SetFileInformationByHandle(output.SafeFileHandle,3,data,(uint)data.Length)){
            int error=System.Runtime.InteropServices.Marshal.GetLastWin32Error();
            throw new IOException("Could not add "+Path.GetFileName(file)+" (Windows "+error+"). Check for a new file or a lock.",
                unchecked((int)0x80070000)|error);
        }
    }
    // FILE_RENAME_INFO with ReplaceIfExists=false, RootDirectory=NULL and
    // an absolute UTF-16 destination. Keep the verified file exclusively
    // open across the last process check, rename and failed-stage cleanup.
    static void PublishFour(Stream source,string file,string hash,Action idle,string stage=null){
        const int disposition=4;
        if(stage!=null)Game.CheckPath(stage);
        string temp=(stage==null?file:Path.Combine(stage,Path.GetFileName(file)))+"."+Guid.NewGuid().ToString("N")+".partial";
        var rights=System.Security.AccessControl.FileSystemRights.Read|
            System.Security.AccessControl.FileSystemRights.Write|System.Security.AccessControl.FileSystemRights.Delete;
        using(var output=new FileStream(temp,FileMode.CreateNew,rights,FileShare.None,65536,FileOptions.None)){
            bool published=false;
            try{
                source.CopyTo(output);output.Flush(true);output.Position=0;
                if(RuntimeSet.Sum(output)!=hash)throw new IOException("Copy failed verification.");
                idle();
                RenameFour(output,file);
                published=true;
            }finally{
                // Failure to mark the stage for deletion may leave a .partial
                // file. Never reopen its old name to delete an unknown file.
                if(!published)SetFileInformationByHandle(output.SafeFileHandle,disposition,new byte[]{1},1);
            }
        }
    }
    // Check the entire package before restoring anything. A preview checks
    // the same missing components and sources but has no launch or write path.
    internal static int WithFour(string root,FourReleases releases,bool repair,Action idle,Action ready,bool preview=false,FourRecovery recovery=null,FourSource extra=null,Action beforeRead=null,Action<string> identified=null){
        if(preview&&(repair||ready!=null)||recovery!=null&&(!repair&&!preview||ready!=null))throw new InvalidOperationException();
        if(extra!=null&&(!repair||recovery==null))throw new InvalidOperationException();
        string cache=root+".recovery";
        var held=new List<FileStream>();
        var missing=new Dictionary<string,FileStream>();
        try{
            idle();
            FourBuild.RequireStable(root);
            FourLayout(root,releases,repair||preview);
            Dictionary<string,string> files=extra==null?null:releases.Identify(extra.Id);
            if(extra!=null)recovery.Edition="Portable "+extra.Id.Substring(0,8)+"   ·   ";
            foreach(string name in releases.Paths){
                if(beforeRead!=null)beforeRead();
                string file=Path.Combine(root,name);
                string parent=Path.GetDirectoryName(file);
                bool absent=parent!=root&&!FourFolder(root,parent,repair||preview)||FourMissing(file);
                if(absent&&!repair&&!preview)throw new IOException("Component missing. Open Lichii 4× to restore it.");
                string backup=Path.Combine(cache,name);
                bool needBackup=recovery!=null&&(!RecoveryFolder(cache,Path.GetDirectoryName(backup),false)||FourMissing(backup));
                if(absent&&needBackup){
                    if(extra==null)throw new IOException("Both copies of "+Path.GetFileName(file)+" are missing. Choose Recover from backup to use a separate portable copy.");
                    missing.Add(file,extra.Parts[name]);
                    missing.Add(backup,extra.Parts[name]);
                    recovery.Restored++;recovery.BackedUp++;
                    continue;
                }
                string source=absent?backup:file;
                // Hash the executable exactly once while acquiring the same
                // read lock held until launch. Its build pins every later file.
                var stream=name==FourReleases.Program&&extra==null?FourComponent(source,digest=>{
                    files=releases.Identify(digest);
                    if(identified!=null)identified(digest);
                    if(recovery!=null){
                        recovery.ProgramId=digest;
                        recovery.Edition="Portable "+digest.Substring(0,8)+"   ·   ";
                    }
                    return true;
                }):FourComponent(source,files[name]);
                held.Add(stream);
                if(absent){
                    missing.Add(file,stream);
                    if(recovery!=null)recovery.Restored++;
                }else if(needBackup){
                    missing.Add(backup,stream);
                    recovery.BackedUp++;
                }else if(recovery!=null){
                    if(beforeRead!=null)beforeRead();
                    try{held.Add(FourComponent(backup,files[name]));}
                    catch(IOException e){
                        if(Game.DiskFault(e))throw;
                        throw new IOException("Cannot verify "+Path.GetFileName(file)+" in recovery. Existing files were kept.",e);
                    }
                }
            }
            if(preview){
                idle();
                FourLayout(root,releases,true);
                CheckFourPaths(held);
                foreach(string target in missing.Keys){
                    string parent=Path.GetDirectoryName(target);
                    bool backup=target.StartsWith(cache+Path.DirectorySeparatorChar,StringComparison.Ordinal);
                    if((backup?RecoveryFolder(cache,parent,false):parent==root||FourFolder(root,parent,true))&&!FourMissing(target))
                        throw new IOException("Portable files changed. Check again.");
                }
                return missing.Count;
            }
            if(recovery!=null)CheckFourPaths(held);
            if(extra!=null)CheckFourPaths(extra.Parts.Values);
            foreach(var item in missing){
                string file=item.Key;
                idle();
                string parent=Path.GetDirectoryName(file);
                bool toBackup=recovery!=null&&file.StartsWith(cache+Path.DirectorySeparatorChar,StringComparison.Ordinal);
                if(toBackup)RecoveryFolder(cache,parent,true);
                else if(parent!=root&&!FourFolder(root,parent,true)){
                    Directory.CreateDirectory(parent);
                    FourFolder(root,parent,false);
                }
                Game.CheckPath(parent);
                if(!FourMissing(file))throw new IOException("A component appeared during repair. Check again.");
                string hash=files[file.Substring((toBackup?cache:root).Length+1)];
                item.Value.Position=0;
                PublishFour(item.Value,file,hash,idle);
                held.Add(FourComponent(file,hash));
            }
            idle();
            FourLayout(root,releases);
            idle();
            FourBuild.RequireStable(root);
            CheckFourPaths(held);
            if(recovery==null)ready();
            return missing.Count;
        }finally{foreach(var s in held)s.Dispose();}
    }
    internal static string SaveFourShortcut(string folder,string target,string title,Action recheck){
        return SaveFourLink(folder,target,title,FourLaunch+" "+FourArgument(title),recheck);
    }
    internal static string SaveFourSendTo(string folder,string target,Action recheck){
        return SaveFourLink(folder,target,null,FourSend,recheck);
    }
    internal static string SaveFourLibraryShortcut(string folder,string target,Action recheck){
        return SaveFourLink(folder,target,null,FourLaunch,recheck);
    }
    static string SaveFourLink(string folder,string target,string title,string args,Action recheck){
        if(!LaunchPadApps.LocalPath(target)||!LaunchPadApps.LocalPath(folder)||
            !String.Equals(Path.GetFileName(target),"FrameDeck.exe",StringComparison.OrdinalIgnoreCase)||
            target.Contains("%")||title!=null&&title.Contains("%")||folder.Contains("%")||
            new DriveInfo(Path.GetPathRoot(folder)).DriveType!=DriveType.Fixed||
            new DriveInfo(Path.GetPathRoot(target)).DriveType!=DriveType.Fixed)
            throw new IOException("Use a local shortcut folder and a stable FrameDeck.exe path without percent signs.");
        bool library=args==FourLaunch;
        string file=Path.Combine(folder,library?"Lichii 4x - FrameDeck.lnk":
            title==null?"Lichii 4x.lnk":"Play "+Path.GetFileNameWithoutExtension(title)+" - Lichii 4x.lnk");
        if(file.Length>205||target.Length>=260)
            throw new IOException("Use shorter local paths for the shortcut.");
        Game.CheckPath(folder);
        Game.CheckPath(Path.GetDirectoryName(target));
        RequireLocal(target);
        if(!FourMissing(file))throw new IOException(library?
            "Lichii 4x - FrameDeck already exists on the desktop. If it points to an older copy, rename it and try again.":
            title==null?"Lichii 4x already exists in Send to. No changes.":"That desktop name is already in use. No changes.");
        using(var app=File.OpenRead(target))
        using(var game=title==null?null:LockFourGame(title)){
            recheck();
            CheckFourPaths(new[]{app});
            byte[] bytes=LaunchPadApps.GameLink(target,args);
            string digest;
            using(var data=new MemoryStream(bytes,false))digest=RuntimeSet.Sum(data);
            Game.CheckPath(folder);
            using(var memory=new MemoryStream(bytes,false))PublishFour(memory,file,digest,delegate{
                recheck();
                if(game!=null)CheckFourPaths(new[]{game});
                RequireLocal(target);
                CheckFourPaths(new[]{app});
            });
        }
        return file;
    }
    internal static bool FourArguments(string[] args){
        return args.Length==1&&(args[0]==FourLaunch||args[0]==FourCheck||args[0]==FourMenu)||
            args.Length==2&&(args[0]==FourLaunch||args[0]==FourSend)&&FourGamePath(args[1]);
    }
    internal static int FourCommand(string[] args,Action<string> usage=null){
        if(!FourArguments(args)){
            if(usage!=null&&args.Length>0&&args[0]==FourSend)
                usage("Select one local XCI, NSP or NRO file, then choose Send to → Lichii 4x.");
            return 2;
        }
        string title=args.Length==2?args[1]:null;
        bool launch=args[0]!=FourCheck;
        try{
            bool owner;
            using(var gate=new System.Threading.Mutex(false,FourGate,out owner)){
                if(!owner)throw new IOException("Lichii 4× is already starting.");
                Hardware.Detect();
                var ports=CurrentPorts();
                var current=ports.Resolve();
                bool useCurrent=current!=null&&current.Selected();
                var info=useCurrent?current.Info(Hardware.Current,args[0]==FourMenu,title):
                    FourInfo(FourRoot,Hardware.Current,args[0]==FourMenu,title);
                int count;
                using(var game=title==null?null:LockFourGame(title)){
                    string profile=null;
                    Action idle=delegate{
                        if(launch)Closed(false);
                    };
                    Action preflight=delegate{
                        idle();
                        CheckExternal(false);
                        if(useCurrent)profile=CheckFourProfile(()=>FileFor(false),profile);
                    };
                    preflight();
                    if(launch&&useCurrent){
                        ports=ports.Retain(idle);
                        current=ports.Resolve();
                    }
                    Action ready=delegate{
                        if(!launch)return;
                        ports.Recheck();
                        if(useCurrent!=current.Selected())throw new IOException("The selected Lichii library changed. Try again.");
                        preflight();
                        if(game!=null)CheckFourPaths(new[]{game});
                        using(var process=Process.Start(info)){
                            if(process==null)throw new IOException("Could not open the selected Lichii build.");
                        }
                    };
                    count=useCurrent?current.Prepare(launch,idle,ready):WithFour(FourRoot,ApprovedFour(),launch,preflight,ready);
                    if(!launch){preflight();ports.Recheck();}
                }
                Console.WriteLine(launch?"Lichii 4x launch sent. Restored files: "+count:"Lichii 4x files verified. No launch.");
                return 0;
            }
        }catch(Exception e){
            Console.WriteLine(e.Message);
            if(launch)System.Windows.Forms.MessageBox.Show(e.Message,"FrameDeck · Lichii 4×");
            return 1;
        }
    }
}
