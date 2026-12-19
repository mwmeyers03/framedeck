using System;
using System.IO;
using System.Threading;

partial class Game {
    internal string GenerationReport="";
    internal FgSetting FGState;
    internal bool CanUndoFG,CanRequestFG,FGEditsPaused,CanCheckSession;
    internal string CheckedFGKey;
    internal string CheckedFiles;
    internal GameFrameSettings.Preference Preference;
    string installationReport;
    internal void ShowPreference(GameFrameSettings.Preference value){
        value.Apply(this);
        CheckedFGKey=value.Binding;
        GenerationReport=installationReport+(value.Text==""?"":"\n"+value.Text);
        Preference=value;
    }
    // Accept only one complete integer field. Requested/applied factors are
    // separate from what the plugin actually observed.
    internal static int TelemetryInt(string line,string name){
        string field=" "+name+"=";
        int at=line.IndexOf(field,StringComparison.Ordinal);
        if(at<0||line.IndexOf(field,at+field.Length,StringComparison.Ordinal)>=0)return -1;
        at+=field.Length;
        int end=at;long value=0;
        while(end<line.Length&&line[end]>='0'&&line[end]<='9'){
            value=value*10+line[end++]-'0';
            if(value>Int32.MaxValue)return -1;
        }
        return end==at||end<line.Length&&line[end]!=' '?-1:(int)value;
    }
    internal static int Evidence(string line){
        if(!line.Contains("[GPU-PERF] ")||TelemetryInt(line,"fg_on")!=1)return 0;
        // Exclude explicit non-play hints when present. Focus alone cannot
        // identify an unmarked menu, so keep the qualification in the UI.
        if(TelemetryInt(line,"menu")==1||TelemetryInt(line,"in_menu")==1||TelemetryInt(line,"paused")==1||
           TelemetryInt(line,"loading")==1||TelemetryInt(line,"gameplay")==0)return 0;
        int actual=TelemetryInt(line,"fg_actual_multiplier");
        return actual>=2&&actual<=6?actual:0;
    }
    internal string DescribeFG(string binding,DateTime? request,DateTime launch,SessionHistory report){
        if(request.HasValue){
            Install.RequireCurrent(this);
            if(binding!=GameFrameSettings.CurrentBinding(this)||GenerationRequest.When(this,binding)!=request)
                return "The saved setting changed. Use Check files to refresh.";
        }
        return GenerationRequest.Describe(request,launch,report);
    }
    internal string SessionProof(string binding,CancellationToken cancel){
        bool retry;
        return SessionProof(binding,cancel,out retry);
    }
    internal string SessionProof(string binding,CancellationToken cancel,out bool retry){
        retry=false;
        cancel.ThrowIfCancellationRequested();
        DateTime? request=GenerationRequest.When(this,binding);
        try{
            string dir=At("rtx-encore-logs");
            if(!Directory.Exists(dir))return GenerationRequest.Describe(request,null,null);
            CheckPath(dir);
            if(!SteamInstall.Regular(Path.Combine(dir,"rtx-encore-status.json")))
                return GenerationRequest.Describe(request,null,null);
            var live=Live.Read(this);
            if(live==null)return GenerationRequest.Describe(request,null,null);
            DateTime launch=SessionHistory.Start(live.process);
            if(request.HasValue&&launch<=request.Value)
                return GenerationRequest.Describe(request,launch,null);
            var report=SessionHistory.Read(this,live,cancel,true);
            return DescribeFG(binding,request,launch,report);
        }catch(OperationCanceledException){throw;}
        catch(SessionHistory.Insufficient ex){retry=true;return ex.Message;}
        catch(Exception ex){
            if(DiskFault(ex))throw;
            retry=true;
            return "No matching focused FG timing yet. Waiting for complete session files.";
        }
    }
    internal void CheckGeneration(){
        GenerationReport="";
        FGState=FgSetting.Unchecked;
        CanUndoFG=CanRequestFG=FGEditsPaused=CanCheckSession=false;
        CheckedFGKey=CheckedFiles=installationReport=null;
        Preference=null;
        if(Deferred||BrowseOnly||Incomplete||Blocked||Info.Protected||Ambiguous||!FoundFG)return;
        try{
            if(!FGPair)return;
            if(!SignedPair()){GenerationReport="Check NVIDIA file signatures before using a mod.";return;}
            GenerationReport="Streamline "+Encore.Version3(System.Diagnostics.FileVersionInfo.GetVersionInfo(slFiles[0]))+
                " · DLSS FG "+Encore.Version3(System.Diagnostics.FileVersionInfo.GetVersionInfo(fgFiles[0]))+" · NVIDIA signatures verified.";
            bool managed=HasEncore&&Deck.VerifiedEncore(this);
            if(managed){
                if(RuntimeSet.Active(this))RuntimeSet.CheckRestore(this);
                GenerationReport+=" Encore installation verified.";
            }else if(!HasEncore&&Hardware.Current.Legacy&&!Encore.Candidate(this)&&Info.Eligible)
                GenerationReport+="\n"+(Upgrade!=null?Upgrade.Summary+"\n"+Upgrade.Details:
                    UpgradeNote!=""?UpgradeNote:"This plugin pair needs review for Encore.");
            installationReport=GenerationReport;
            CanCheckSession=managed;
            if(PostPlay.Eligible(this)){
                try{CheckedFiles=PostPlay.Installation(this);}
                catch(Exception ex){if(DiskFault(ex))throw;}
            }
            ShowPreference(GameFrameSettings.Capture(this));
        }catch(Exception ex){
            if(Game.DiskFault(ex))throw;
            GenerationReport+="\nCheck installation or settings. "+ex.Message;
        }
    }
}
