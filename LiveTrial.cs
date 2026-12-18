using System;
using System.IO;
using System.Linq;
using System.Text;

// Only verified Encore controls. No in-game clicks, injected code or forced launches.
// A request on disk is provisional until a fresh session report shows both fields.
sealed partial class Quality {
    const string LiveConsent="FrameDeck 9 / verified live SR trials";
    static string LivePref {get{return Path.Combine(RuntimeSet.Home,"live-sr.txt");}}
    internal static bool LiveEnabled {get;private set;}
    internal static void LoadLive(){
        LiveEnabled=ReadOption(LivePref)==LiveConsent;
    }
    internal static bool MayWriteLive(){return LiveEnabled&&ReadOption(LivePref)==LiveConsent;}
    internal static void EnableLive(bool yes){
        LoadLive();
        if(yes&&!LiveEnabled){
            Directory.CreateDirectory(RuntimeSet.Home);Game.CheckPath(RuntimeSet.Home);
            using(var f=new FileStream(LivePref,FileMode.CreateNew))using(var w=new StreamWriter(f))w.Write(LiveConsent);
        }else if(!yes&&LiveEnabled)File.Delete(LivePref);
        LoadLive();
    }
    internal readonly LoadMeter meter=new LoadMeter();
    DateTime requested,ready,lastSeen;
    Compare.TimingCursor liveOffset;
    int matches;
    static string Key(Live s){return s.process.id+"|"+s.process.startedAt;}
    internal static bool Matches(QualityPlan p,Live s,TrialOutput output){
        return s!=null&&s.process!=null&&p.BoundTo(output)&&p.Queued!=null&&Key(s)==p.Run&&output.Run==p.Run&&Compare.Mode(s).HasValue&&
            QualityPlan.Detect(s.superResolution)==p.Target&&Context(s)==p.Context;
    }
    // Freeze the trial on any manual change. Never replay settings from a saved file.
    void LiveWrite(string input,string from,string to,Live s){
        if(!QualityPlan.Valid(from)||QualityPlan.Pair(input)!=from||!Neural.Managed(g)||!Neural.Eligible(g)||
           AutoNR.Pending(g)!=null||Lossless.Active(g)||AutoNR.Saved(input)!=g.Comparison.Selected)
            throw new IOException("Settings or eligibility changed. Live trial stopped.");
        Encore.Verify(g);
        var updated=QualityPlan.Edit(input,to);
        string file=g.At(Neural.Config),part=file+"."+Guid.NewGuid().ToString("N");
        try{
            File.WriteAllText(part,updated,new UTF8Encoding(false));
            var check=Live.Read(g);
            if(check==null||!check.Running(g)||Key(check)!=Key(s)||Compare.Focus(new[]{g})==null||
               Compare.Mode(check)!=g.Comparison.Selected||QualityPlan.Detect(check.superResolution)!=QualityPlan.Detect(s.superResolution)||
               !Allowed(plan.Hz)||!plan.BoundTo(TrialOutput.Foreground(check))||ReadConsent()!=(Follow?FollowConsent:Consent)||
               (to!=plan.Current&&(!MayWriteLive()||!AutoNR.Authorized()))||
               Context(check)!=plan.Context||Neural.Settings(g)!=input)throw new IOException("Waiting for steady foreground gameplay.");
            File.Replace(part,file,g.At("FrameDeck-DLSS-"+Guid.NewGuid().ToString("N")+".bak"));
        }finally{if(File.Exists(part))File.Delete(part);}
    }
    internal void Accept(){
        plan.Current=plan.Queued;plan.Queued=plan.AfterReturn;plan.AfterReturn=null;plan.Pending=false;plan.Verified=null;
        if(plan.StopAfterReturn){plan.StopAfterReturn=false;plan.Paused=true;}
        Clear();Save();
    }
    internal static bool MaySwap(QualityPlan p){
        if(p.MonitorOnly||p.Paused||p.Queued==null||p.BlockLive||p.Swaps>=4)return false;
        if(p.Expected.Split('/')[0]==p.Target.Split('/')[0])return true;
        // Reserve a return to the winner. Some D3D12 paths only allow four model changes.
        return p.ModelsChanged<(p.Final||p.AfterReturn!=null?4:3);
    }
    // If the provisional request disappeared, an external edit or failed write
    // may have restored the previous selection. Never reapply it at game exit.
    bool CancelRevertedRequest(string pair){
        if(!plan.Pending||pair!=plan.Current)return false;
        plan.Pending=false;plan.Queued=plan.AfterReturn=null;
        Hold("Live request reverted or interrupted. Current settings preserved.");
        return true;
    }
    internal static bool ReadyForSwap(TrialResult recent){
        return recent!=null&&recent.MinFactor>=2&&recent.Render>=25;
    }
    string TryLive(Live s,TrialOutput output,string input,string actual,DateTime now){
        if(!plan.Pending&&!MayWriteLive())return null;
        string run=Key(s),pair=QualityPlan.Pair(input);
        if(plan.Pending){
            if(pair!=plan.Queued&&pair!=plan.Current){
                plan.Pending=false;Hold("External change preserved. Trial stopped.");return null;
            }
            if(CancelRevertedRequest(pair))return null;
            if(Matches(plan,s,output)&&LiveEnabled){
                if(++matches<2)return null;
                string verified=plan.Target;
                Accept();
                return Progress=QualityPlan.Name(verified)+" confirmed live.";
            }
            matches=0;
            if(run==plan.Run&&LiveEnabled&&now-requested<TimeSpan.FromSeconds(18))return null;
            // App restart or interrupted switch: require a matching new observation
            // or undo the two fields before allowing an exit-only fallback.
            if(run!=plan.Run&&actual==plan.Target&&Context(s)==plan.Context){
                Accept();return null;
            }
            if(Context(s)!=plan.Context){plan.Pending=false;Hold("Profile changed. Check saved DLSS settings.");return null;}
            LiveWrite(input,plan.Queued,plan.Current,s);
            if(plan.Target.Split('/')[0]!=plan.Expected.Split('/')[0])plan.ModelsChanged++;
            plan.Pending=false;plan.BlockLive=true;Clear();Save();
            return Progress="Live change not confirmed. Restored the request. Next trial on normal launch.";
        }
        if(pair!=plan.Current){Hold("Manual settings preserved.");return null;}
        if(Context(s)!=plan.Context||actual!=plan.Expected){
            ready=DateTime.MinValue;Progress="Waiting for the original profile before switching.";return null;
        }
        if(plan.Run!=run){
            plan.Run=run;plan.BlockLive=false;plan.Swaps=0;
            DateTime began;
            plan.ModelsChanged=DateTime.TryParse(s.process.startedAt,out began)&&now-began.ToUniversalTime()>TimeSpan.FromMinutes(6)?2:0;
            ready=DateTime.MinValue;Save();
        }
        if(!MaySwap(plan)){
            Progress="Keeping the current setting until the next normal launch.";return null;
        }
        if(ready==DateTime.MinValue||now-lastSeen>TimeSpan.FromSeconds(5)){
            liveOffset=Compare.BeginTiming(g,s);
            ready=liveOffset==null?DateTime.MinValue:now;
        }
        lastSeen=now;
        if(liveOffset==null||now-ready<TimeSpan.FromSeconds(12)||meter.GPU<0&&meter.Thread<0)return null;
        if(!ReadyForSwap(Compare.Read(g,plan.Goal,s.Resolution(),liveOffset,true))){
            ready=DateTime.MinValue;
            Progress="Waiting for stable gameplay with frame generation active.";return null;
        }
        g.RequireOffline();
        plan.Pending=true;plan.Swaps++;
        if(plan.Target.Split('/')[0]!=plan.Expected.Split('/')[0])plan.ModelsChanged++;
        matches=0;requested=now;Save();
        witness=null;
        LiveWrite(input,plan.Current,plan.Queued,s);
        Progress="Checking model and actual render size in Encore…";
        return null;
    }
}
