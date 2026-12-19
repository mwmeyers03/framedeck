using System;

// This is evidence about the last complete interval of one launch, never a
// verdict on the saved preference. It cannot authorize a generator switch.
sealed class OffWindow {
    static readonly string[] Excluded={"menu","in_menu","paused","loading","idle","dynamic_idle","fg_idle","fg_dynamic_idle",
        "standby","fg_standby","dynamic","fg_dynamic"};
    double focus=-1,frames=-1,lastBatch=-1;
    internal static bool ReportedOff(Live status){
        var fg=status==null?null:status.frameGeneration;
        if(fg==null||fg.state!="off"||fg.multiplier.HasValue&&fg.multiplier!=1||
            status.smoothMotion!=null&&status.smoothMotion.state=="active")return false;
        // A dynamic generator may idle at 1x. Unknown modes and reasons
        // cannot disambiguate that state from a disabled generator.
        return OffOrEmpty(fg.mode)&&OffOrEmpty(fg.reason);
    }
    static bool OffOrEmpty(string value){
        return String.IsNullOrEmpty(value)||value=="off"||value=="disabled";
    }
    internal static bool Sample(string line){
        if(Game.TelemetryInt(line,"foreground")!=1||Game.TelemetryInt(line,"fg_on")!=0||
            Game.TelemetryInt(line,"fg_actual_multiplier")!=1)return false;
        // Optional markers must be unambiguous whenever present.
        foreach(var key in Excluded)
            if(line.Contains(" "+key+"=")&&Game.TelemetryInt(line,key)!=0)return false;
        return !line.Contains(" fg_mode=")&&!line.Contains(" fg_reason=")&&
            (!line.Contains(" gameplay=")||Game.TelemetryInt(line,"gameplay")==1);
    }
    internal void Observe(string line,double time,bool gap){
        if(!Sample(line)){focus=-1;return;}
        if(focus<0||gap)focus=time;
    }
    internal void GeneratedBatch(double time){lastBatch=Math.Max(lastBatch,time);}
    internal bool Candidate {get{return focus>=0;}}
    internal void BreakFrames(){frames=-1;}
    internal void Frame(double time,bool gap,bool single,double ms){
        if(!single||ms>250){BreakFrames();return;}
        if(frames<0||gap)frames=time;
    }
    internal double Seconds(double lastSample,double lastFrame){
        if(focus<0||frames<0||Math.Abs(lastSample-lastFrame)>2.5)return 0;
        // Both tails must still agree. Discard startup, telemetry boundaries,
        // multiplier transitions and any contradictory metering window.
        double start=Math.Max(Math.Max(15,lastBatch+3),Math.Max(focus+2,frames+3));
        double end=Math.Min(lastSample-2,lastFrame-3);
        return end-start>=13?end-start:0;
    }
}
