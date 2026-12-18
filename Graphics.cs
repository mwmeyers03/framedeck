using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

// Read and replace only existing, recognized graphics values. Never open save
// data, create game keys, edit drivers, or infer paths from benchmark history.
static class GameGraphics {
    const string Bond="3768760", Key=@"Software\IO Interactive\007 First Light";
    static readonly string[] bond={"ShadowQuality","VolumetricFogQuality","LevelOfDetail","TextureResolution","GlobalIlluminationQuality","QualityProfile","SimulationQuality","DLSSQuality","DLSSFrameGen","ResolutionWidth","ResolutionHeight","RTPathTracingMode","VSync"};
    static readonly string[] unreal={"sg.ShadowQuality","sg.EffectsQuality","sg.ViewDistanceQuality","sg.FoliageQuality","sg.TextureQuality","sg.PostProcessQuality","sg.AntiAliasingQuality","sg.ShadingQuality"};
    internal static bool Supported(string id){return id==Bond||id=="1903340"||id=="2272250"||id=="2909400";}
    internal static string IniPath(string id){
        switch(id){
            case "1903340":return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"Sandfall\Saved\Config\Windows\GameUserSettings.ini");
            case "2272250":return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"FMF2\Saved\Config\Windows\GameUserSettings.ini");
            case "2909400":return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),@"My Games\FINAL FANTASY VII REBIRTH\Saved\Config\WindowsNoEditor\GameUserSettings.ini");
            default:throw new IOException("No reviewed settings path.");
        }
    }
    static string ReadIni(string path){
        Game.CheckPath(Path.GetDirectoryName(path));
        var f=new FileInfo(path);
        if(f.Length>524288||(f.Attributes&(FileAttributes.Offline|FileAttributes.ReparsePoint|FileAttributes.Encrypted))!=0)
            throw new IOException("Skipping nonlocal or custom settings.");
        string s=new UTF8Encoding(false,true).GetString(File.ReadAllBytes(path));
        if(s.Contains("\0"))throw new IOException("Unsupported settings encoding.");
        return s;
    }
    internal static Dictionary<string,int> Parse(string text){
        var result=new Dictionary<string,int>();
        bool inside=false,seen=false;
        foreach(string line in text.TrimStart('\uFEFF').Split('\n')){
            string t=line.Trim();
            if(t.StartsWith("[")){
                inside=t.Equals("[ScalabilityGroups]",StringComparison.OrdinalIgnoreCase);
                if(inside&&seen)throw new IOException("Duplicate scalability section.");
                if(inside)seen=true;
            }else if(inside){
                int eq=t.IndexOf('=');
                if(eq<1)continue;
                string k=t.Substring(0,eq).Trim();
                if(!unreal.Contains(k,StringComparer.OrdinalIgnoreCase))continue;
                int n;
                if(!unreal.Contains(k)||result.ContainsKey(k)||!int.TryParse(t.Substring(eq+1).Trim(),out n)||n<0||n>4)
                    throw new IOException("Custom scalability entries preserved.");
                result.Add(k,n);
            }
        }
        return result;
    }
    internal static string Edit(string text,string key,int from,int to){
        int old;
        if(!Parse(text).TryGetValue(key,out old)||old!=from)throw new IOException("Unexpected INI value.");
        var re=new Regex(@"(?im)^([ \t]*"+Regex.Escape(key)+@"[ \t]*=[ \t]*)"+from+@"(?=[ \t]*\r?$)");
        if(re.Matches(text).Count!=1)throw new IOException("Ambiguous INI entry.");
        string changed=re.Replace(text,m=>m.Groups[1].Value+to);
        if(Parse(changed)[key]!=to)throw new IOException("Unable to verify INI edit.");
        return changed;
    }
    internal static Dictionary<string,int> Read(string id){
        var result=new Dictionary<string,int>();
        if(id==Bond){
            using(var reg=Registry.CurrentUser.OpenSubKey(Key,false)){
                if(reg==null)return result;
                foreach(string k in bond){
                    object v=reg.GetValue(k);
                    if(v is int&&reg.GetValueKind(k)==RegistryValueKind.DWord)result.Add(k,(int)v);
                }
            }
        }else if(Supported(id)){
            string path=IniPath(id);
            if(File.Exists(path))return Parse(ReadIni(path));
        }
        return result;
    }
    internal static string Signature(Dictionary<string,int> values){
        return String.Join("|",values.OrderBy(x=>x.Key,StringComparer.Ordinal).Select(x=>x.Key+"="+x.Value));
    }
    internal static bool Allowed(string id,string name,int original){
        if(!Supported(id)||original<3||original>4)return false;
        if(id==Bond)return name=="ShadowQuality"||name=="VolumetricFogQuality"||name=="LevelOfDetail"&&original==3;
        return name=="sg.ShadowQuality"||name=="sg.EffectsQuality"||name=="sg.ViewDistanceQuality"||name=="sg.FoliageQuality";
    }
    // Keep an existing Ultra shadow selection in 007. Restoring an earlier
    // FrameDeck trial back to Ultra is still permitted.
    internal static bool Protected(string id,string name,int original){
        return id==Bond&&name=="ShadowQuality"&&original==4;
    }
    internal static string Pick(string id,string limit,Dictionary<string,int> values,IEnumerable<string> used){
        if(!Supported(id)||limit!="CPU likely"&&limit!="GPU likely")return null;
        bool gpu=limit=="GPU likely";
        var options=id==Bond?(gpu?new[]{"VolumetricFogQuality","ShadowQuality"}:new[]{"LevelOfDetail"}):
            (gpu?new[]{"sg.ShadowQuality","sg.EffectsQuality"}:new[]{"sg.ViewDistanceQuality","sg.FoliageQuality"});
        return options.FirstOrDefault(k=>values.ContainsKey(k)&&Allowed(id,k,values[k])&&!Protected(id,k,values[k])&&!used.Contains(k));
    }
    internal static void Apply(Game g,GraphicsStep item,bool undo){
        if(!Allowed(g.AppId,item.Name,item.Original))throw new IOException("Unknown graphics setting.");
        if(!undo&&Protected(g.AppId,item.Name,item.Original))throw new IOException("Ultra shadows preserved.");
        var values=Read(g.AppId);
        int from=item.Original-(undo?1:0),to=item.Original-(undo?0:1);
        if(!values.ContainsKey(item.Name)||values[item.Name]!=from||Signature(values)!=(undo?item.After:item.Before))
            throw new IOException("Graphics settings changed. Preserving your edit.");
        string dir=Path.Combine(RuntimeSet.Home,"Benchmarks","Graphics");
        Directory.CreateDirectory(dir);Game.CheckPath(dir);
        string backup=Path.Combine(dir,g.AppId+"-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N"));
        if(g.AppId==Bond){
            File.WriteAllText(backup+".txt",Key+"\r\n"+item.Name+" DWORD "+from+"\r\n"+Signature(values),Encoding.UTF8);
            using(var reg=Registry.CurrentUser.OpenSubKey(Key,true)){
                g.Guard(true);
                if(reg==null||!Equals(reg.GetValue(item.Name),from)||reg.GetValueKind(item.Name)!=RegistryValueKind.DWord)
                    throw new IOException("Graphics registry value changed.");
                reg.SetValue(item.Name,to,RegistryValueKind.DWord);
            }
        }else{
            string path=IniPath(g.AppId),input=ReadIni(path);
            string next=Edit(input,item.Name,from,to),temp=path+"."+Guid.NewGuid().ToString("N");
            File.WriteAllText(backup+".ini",input,new UTF8Encoding(false));
            try{
                File.WriteAllText(temp,next,new UTF8Encoding(false));
                g.Guard(true);
                if(ReadIni(path)!=input)throw new IOException("Settings changed during the trial.");
                File.Replace(temp,path,null);
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }
        if(Signature(Read(g.AppId))!=(undo?item.Before:item.After))throw new IOException("Graphics verification failed. Check the local backup.");
    }
}

[DataContract] sealed class GraphicsStep {
    [DataMember] internal string Name,Before,After;
    [DataMember] internal int Original;
    [DataMember] internal bool Started,Applied,Kept;
    [DataMember] internal QualityRow Baseline,Result;
    internal string Label {get{return Name.Replace("sg.","").Replace("Quality","")+" "+Original+" → "+(Original-1);}}
}
[DataContract] sealed class GraphicsTrial {
    [DataMember] internal List<GraphicsStep> Steps=new List<GraphicsStep>();
    [DataMember] internal string Phase,Note;
    [DataMember] internal bool Severe;
    internal bool MatchesEdit(string signature,string request,string actual){
        return Phase=="Queued"&&Steps.Count>0&&!Step.Started&&Step.After==signature&&
            Step.Baseline.Request==request&&Step.Baseline.Actual==actual;
    }
    internal bool MatchesApplied(string signature){
        return Phase=="Testing"&&Steps.Count>0&&Step.Started&&Step.Applied&&
            !String.IsNullOrEmpty(signature)&&Step.After==signature;
    }
    internal bool Slow(double fps){return Phase=="Testing"&&fps>0&&fps<Math.Min(25,Step.Baseline.Real*.5);}
    internal GraphicsStep Step {get{return Steps.Last();}}
    internal bool Active {get{return Phase=="Queued"||Phase=="Testing"||Phase=="Revert"||Phase=="Restore";}}
    internal static bool Improve(QualityRow before,QualityRow after){
        if(before==null||after==null||after.Goal!=before.Goal||after.Actual!=before.Actual||after.Request!=before.Request||
           before.HasCoverage&&(!after.HasCoverage||after.Coverage<before.Coverage-5)||
           after.Low<before.Low*.95||after.Tail>before.Tail*1.08||after.Stalls>before.Stalls+.3||
           after.Real<before.Real*.98||after.Output<before.Output*.98)return false;
        return after.Pass&&!before.Pass||after.Real>=before.Real*1.03||after.Output>=before.Output*1.03||
            after.Low>=before.Low*1.08&&after.Tail<=before.Tail*.95;
    }
    internal bool Queue(string id,QualityRow basis,Dictionary<string,int> values){
        if(Steps.Count>=2||basis==null||basis.Pass||!basis.Measured)return false;
        string name=GameGraphics.Pick(id,basis.Limit,values,Steps.Select(x=>x.Name));
        if(name==null)return false;
        var next=new Dictionary<string,int>(values);
        next[name]--;
        Steps.Add(new GraphicsStep{Name=name,Original=values[name],Before=GameGraphics.Signature(values),
            After=GameGraphics.Signature(next),Baseline=basis});
        Phase="Queued";Note=Step.Label+"   /   "+basis.Limit+"   /   Keep "+QualityPlan.Name(basis.Actual);
        return true;
    }
}

sealed partial class Quality {
    const string GraphicsConsent="FrameDeck 10 / measured native graphics / closed offline games";
    static string GraphicsPref {get{return Path.Combine(RuntimeSet.Home,"native-graphics.txt");}}
    internal static bool GraphicsEnabled {get;private set;}
    static void LoadGraphics(){
        GraphicsEnabled=ReadOption(GraphicsPref)==GraphicsConsent;
    }
    internal static bool MayChangeGraphics(){return GraphicsEnabled&&ReadOption(GraphicsPref)==GraphicsConsent;}
    internal static void EnableGraphics(bool yes){
        LoadGraphics();
        if(yes&&!GraphicsEnabled){
            Directory.CreateDirectory(RuntimeSet.Home);Game.CheckPath(RuntimeSet.Home);
            using(var f=new FileStream(GraphicsPref,FileMode.CreateNew))using(var w=new StreamWriter(f))w.Write(GraphicsConsent);
        }else if(!yes&&GraphicsEnabled)File.Delete(GraphicsPref);
        LoadGraphics();
    }
    internal GraphicsTrial Trial {get{return plan==null?null:plan.Graphics;}}
    internal bool BusyGraphics {get{return Trial!=null&&Trial.Active;}}
    internal string GraphicsSummary {
        get{
            if(!GameGraphics.Supported(g.AppId))return "No reviewed graphics settings for this game.";
            if(Trial!=null)return Trial.Phase+"   /   "+Trial.Note;
            if(!GraphicsEnabled)return "Graphics tests are off. Existing settings stay in place.";
            return "Waiting for a measured CPU or GPU limit below target.";
        }
    }
    internal bool CanTestMenu {get{return Observed(DateTime.UtcNow)&&GraphicsEnabled&&BusyGraphics&&Trial.Phase=="Queued"&&!plan.Pending&&
        !GameGraphics.Protected(g.AppId,Trial.Step.Name,Trial.Step.Original);}}
    internal void TestMenu(GraphicsStep selected){
        if(!CanTestMenu||!MayChangeGraphics()||Trial.Step!=selected||!Neural.Enrolled||!AutoNR.Enabled||!Neural.Managed(g)||
            !Neural.Eligible(g)||AutoNR.Pending(g)!=null||!g.Comparison.Selected.HasValue||g.Comparison.InProgress)
            throw new IOException("This graphics trial is unavailable.");
        var s=Live.Read(g);
        var config=Neural.Settings(g);
        if(s==null||!s.Running(g)||Compare.Mode(s)!=g.Comparison.Selected||Compare.Mode(s)!=AutoNR.Saved(config)||
            !CanApply(DateTime.UtcNow)||!witness.Same(TrialOutput.From(Hardware.Current,DisplayTarget.GameWindow(s.process.id),s))||
            Context(s)!=plan.Context||plan.Current!=QualityPlan.Pair(config)||Lossless.Active(g)||
            !Trial.MatchesEdit(GameGraphics.Signature(GameGraphics.Read(g.AppId)),plan.Current,QualityPlan.Detect(s.superResolution)))
            throw new IOException("Could not verify the exact menu edit and live profile. No change made.");
        selected.Started=selected.Applied=true;
        Trial.Phase="Testing";Trial.Note="Menu edit matched. Return to gameplay for timing.";
        Clear();Save();
    }
    internal bool PlanGraphics(){
        if(!GraphicsEnabled||plan==null||plan.Pending||Held||Trial!=null||!GameGraphics.Supported(g.AppId)||!MayChangeGraphics())return false;
        var best=plan.Best();
        if(best==null||best.Pass||!best.Measured||!best.HasCoverage||best.Request!=plan.Current||best.Actual!=plan.Expected||
           best.Limit!="GPU likely"&&best.Limit!="CPU likely")return false;
        if(plan.Queued!=null&&LiveEnabled&&MaySwap(plan))return false;
        if(plan.Target!=null&&plan.Target.Split('/')[1]==best.Actual.Split('/')[1])return false;
        var values=GameGraphics.Read(g.AppId);
        var trial=new GraphicsTrial();
        if(!trial.Queue(g.AppId,best,values)){
            trial.Phase="Skipped";trial.Note=values.Count==0?"No supported settings file yet.":"No high-cost option above its quality floor.";
            plan.Graphics=trial;Save();return false;
        }
        plan.Graphics=trial;Clear();Save();return true;
    }
    // The underlying SR queue stays intact until an isolated graphics test wins.
    // Even a launch that ignores its settings cannot count as a graphics success.
    string RecordGraphics(string actual,IList<TrialResult> samplesIn){
        var t=Trial;var step=t.Step;
        if(GameGraphics.Signature(GameGraphics.Read(g.AppId))!=step.After){
            StopGraphics("Game or user changed settings. No score.");return t.Note;
        }
        var result=QualityRow.From(actual,plan.Current,samplesIn);
        step.Result=result;Clear();
        if(!GraphicsTrial.Improve(step.Baseline,result)){
            t.Phase="Revert";t.Note=step.Label+"   /   No clear gain. Restore on exit.";Save();return t.Note;
        }
        step.Kept=true;
        plan.Rows.Clear();plan.Rows.Add(result);plan.Ignored.Clear();
        plan.Queued=plan.AfterReturn=null;
        if(result.Pass){
            plan.Final=true;plan.Verified=actual;plan.Reason=plan.Goal+" target met with "+step.Label;
        }else plan.Optimize();
        t.Phase="Kept";t.Note=step.Label+"   /   "+result.Output.ToString("F1")+" estimated FPS";
        if(!result.Pass)t.Queue(g.AppId,result,GameGraphics.Read(g.AppId));
        Save();return GraphicsSummary;
    }
    void StopGraphics(string reason){
        plan.Queued=plan.AfterReturn=null;
        Trial.Phase="Paused";Trial.Note=reason;Hold(reason);
    }
    bool VerifyGraphics(){
        if(!BusyGraphics||Trial.Phase!="Testing")return true;
        if(Trial.MatchesApplied(GameGraphics.Signature(GameGraphics.Read(g.AppId))))return true;
        StopGraphics("Graphics settings changed. Manual choices preserved and samples discarded.");
        return false;
    }
    internal bool GraphicsExit(){
        if(Held||!BusyGraphics)return false;
        if(Lossless.Running(Path.GetFileNameWithoutExtension(g.Exe)))return true;
        var t=Trial;
        if(t.Phase=="Testing"&&GraphicsEnabled){VerifyGraphics();return true;}
        Safe();
        string input=Neural.Settings(g);
        if(QualityPlan.Pair(input)!=plan.Current||AutoNR.Saved(input)!=g.Comparison.Selected){
            StopGraphics("Manual DLSS or NR edit preserved.");return true;
        }
        if(t.Phase=="Restore"){RestoreGraphics();return true;}
        if(!GraphicsEnabled&&t.Phase=="Testing")t.Phase="Revert";
        if(!GraphicsEnabled&&t.Phase=="Queued"&&t.Step.Started){RestoreGraphics();return true;}
        if(!GraphicsEnabled&&t.Phase=="Queued"){
            t.Phase="Paused";t.Note="Queued change cancelled.";Save();return true;
        }
        var step=t.Step;
        string sig=GameGraphics.Signature(GameGraphics.Read(g.AppId));
        if(sig!=step.Before&&sig!=step.After){StopGraphics("Other settings changed. Manual choices preserved.");return true;}
        if(t.Phase=="Revert"){
            if(sig==step.After)GameGraphics.Apply(g,step,true);
            witness=null;
            step.Applied=step.Started=false;
            t.Phase="Restored";t.Note=step.Label+"   /   Original value restored.";
            if(t.Severe){
                plan.Queued=plan.AfterReturn=null;
                StopGraphics("Major slowdown. Original value restored. Retest to resume.");return true;
            }
            if(GraphicsEnabled)t.Queue(g.AppId,step.Baseline,GameGraphics.Read(g.AppId));
            Save();return true;
        }
        if(t.Phase=="Queued"){
            if(!ExitMatches()||!MayChangeGraphics())return true;
            if(GameGraphics.Protected(g.AppId,step.Name,step.Original)){
                StopGraphics("Old shadow trial cancelled. Retest to keep Ultra and try fog first.");return true;
            }
            if(sig==step.After&&!step.Started){StopGraphics("External graphics edit preserved.");return true;}
            if(sig==step.Before){
                step.Started=true;Save();
                GameGraphics.Apply(g,step,false);
            }
            witness=null;
            step.Applied=true;t.Phase="Testing";t.Note=step.Label+"   /   Waiting for matched gameplay.";
            Clear();Save();
        }
        return true;
    }
    internal void RestoreGraphics(){
        if(MonitorOnly)throw new IOException("Turn off monitoring-only mode before restoring graphics.");
        var t=Trial;
        if(t==null)return;
        if(plan.Pending||plan.StopAfterReturn)throw new IOException("An outstanding DLSS change needs Restore & pause.");
        Safe();
        t.Phase="Restore";Save();
        foreach(var step in t.Steps.AsEnumerable().Reverse()){
            if(!step.Applied&&!step.Started)continue;
            string sig=GameGraphics.Signature(GameGraphics.Read(g.AppId));
            if(sig==step.After)GameGraphics.Apply(g,step,true);
            else if(sig!=step.Before){StopGraphics("External settings changed. Backups preserved.");throw new IOException(t.Note);}
            step.Applied=step.Started=step.Kept=false;Save();
        }
        t.Phase="Paused";t.Note="Graphics restored. Retest to enable for this game.";
        plan.Queued=plan.AfterReturn=null;plan.Final=true;plan.Verified=null;plan.Reason=t.Note;
        plan.Rows.Clear();
        if(t.Steps.Count>0&&plan.Current==t.Steps[0].Baseline.Request)plan.Rows.Add(t.Steps[0].Baseline);
        else plan.Paused=true;
        Clear();Save();
    }
}
