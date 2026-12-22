using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

// Game-specific settings are opt-in through the corresponding setup action.
// Never guess at an enum or rewrite a whole JSON file using a serializer.
static class GameFrameSettings {
    const string Native="native-game-fg.txt",OptIn="Enable signed native DLSS FG settings v1";
    const string Pause="pause-game-fg.txt",OptOut="Keep automatic game preferences off v1";
    internal static bool Automatic(string home){return Automatic(home,AutoInstall.Load(home));}
    internal static bool Automatic(string home,AutoInstall.Preference preference){
        return preference.Full&&(preference.External?
            Hardware.Current.Native&&ScalingApp.Enabled(home,Native,OptIn):
            !Game.Exists(Path.Combine(home,Pause)));
    }
    internal static void SetAutomatic(string home,bool enable){
        if(AutoInstall.ExternalOnly(home)){
            if(!Hardware.Current.Native)throw new IOException("Native DLSS FG is unavailable on this GPU.");
            ScalingApp.Set(home,enable,Native,OptIn);
        }else ScalingApp.Set(home,!enable,Pause,OptOut);
    }
    internal static string ControlFile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        @"Remedy\CONTROLResonant\renderer.ini");
    internal static bool Known(Game g){
        if(g==null||g.AppId=="3669870")return Control(g);
        return g.Install!=null&&g.Install.Id==g.AppId&&g.AppId==g.Info.Id&&g.Info.Eligible&&
            g.Exe!=null&&g.Dir!=null&&g.Plugin!=null&&g.Root!=null&&g.FGPair&&(g.Identified||g.LayoutMatched)&&
            !g.Learned&&!g.Desktop&&!g.Recomp&&!g.Deferred&&!g.BrowseOnly&&!g.Incomplete&&!g.Blocked&&
            !g.Ambiguous&&!g.Info.Protected&&!g.Info.Multiplayer&&!g.Info.NeedsNetwork&&
            (g.Launcher==null||g.Launcher.Store!="Xbox");
    }
    internal static bool RouteAvailable(Game g,Hardware gpu){
        return SupportsGamePath(g,gpu)&&g.External=="";
    }
    internal static bool SupportsGamePath(Game g,Hardware gpu){
        return Known(g)&&(g.HasEncore?gpu.Legacy&&g.OnlyEncoreConfig:
            gpu.Native&&!g.OtherGenerator&&!g.UnresolvedLoader);
    }
    static bool Control(Game g){
        return g!=null&&g.AppId=="3669870"&&g.Install!=null&&g.Install.Id==g.AppId&&g.Install.Build=="27132321"&&
            g.Launcher==null&&g.Info.Id==g.AppId&&!g.Deferred&&!g.BrowseOnly&&!g.Ambiguous&&!g.Incomplete&&
            !g.Blocked&&g.Info.Eligible&&RuntimeSet.Trial(g);
    }
    static string Value(string input,string name){
        string key="\""+name+"\"";
        var matches=Regex.Matches(input,"(?m)^[ \\t]*"+key+"[ \\t]*:[ \\t]*(\"[a-zA-Z:]+\"|[0-9]+(?:\\.[0-9]+)?)[ \\t]*,?[ \\t]*\\r?$");
        if(matches.Count!=1||input.IndexOf(key,StringComparison.Ordinal)!=input.LastIndexOf(key,StringComparison.Ordinal))
            throw new IOException("Graphics settings changed. Check DLSS Frame Generation in the game.");
        return matches[0].Groups[1].Value;
    }
    static string Set(string input,string key,string value){
        string old=Value(input,key);
        int at=input.IndexOf(old,input.IndexOf("\""+key+"\"",StringComparison.Ordinal)+key.Length+2,StringComparison.Ordinal);
        return input.Remove(at,old.Length).Insert(at,value);
    }
    internal static string Edit(string input,int target,string original=null){
        if(input.Length>65536||!input.Trim().StartsWith("{")||!input.Trim().EndsWith("}")||
            Value(input,"objectType")!="\"rend::UserRendererSettings\""||Value(input,"objectVersion")!="58"||
            Value(input,"m_eSSAAMethod")!="2"||Value(input,"m_eFSRFGMode")!="0"||target<60||target>600)
            throw new IOException("Use DLSS upscaling and turn off FSR generation first. Other settings are preserved.");
        string mode=Value(input,"m_eDLSSFGMode");
        string rate=target.ToString(System.Globalization.CultureInfo.InvariantCulture)+".0";
        if(original==null){
            if(mode!="0")return input;
            return Set(Set(input,"m_eDLSSFGMode","1"),"m_fDLSSFGTargetFrameRate",rate);
        }
        if(mode!="1"||Value(input,"m_fDLSSFGTargetFrameRate")!=rate||
            Value(original,"m_eDLSSFGMode")!="0")return input;
        return Set(Set(input,"m_eDLSSFGMode","0"),"m_fDLSSFGTargetFrameRate",Value(original,"m_fDLSSFGTargetFrameRate"));
    }
    static byte[] Bytes(string file){
        Game.CheckPath(Path.GetDirectoryName(file));
        if(!SteamInstall.Regular(file)||new FileInfo(file).Length>65536)throw new IOException("Unexpected graphics settings file.");
        return File.ReadAllBytes(file);
    }
    static string Read(byte[] data){
        return new UTF8Encoding(false,true).GetString(data).TrimStart('\uFEFF');
    }
    internal static bool Write(string path,int target,bool restore,Action recheck){
        string backup=path+".FrameDeck-DLSS-"+target+".bak";
        if(restore!=File.Exists(backup))return false;
        byte[] before=Bytes(path);
        string input=Read(before);
        byte[] prior=restore?Bytes(backup):null;
        string result=Edit(input,target,restore?Read(prior):null);
        if(input==result)return false;
        if(!restore&&Game.Exists(backup))return false;
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            bool bom=before.Take(3).SequenceEqual(Encoding.UTF8.GetPreamble());
            using(var stream=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write))
            using(var writer=new StreamWriter(stream,new UTF8Encoding(bom,true)))writer.Write(result);
            recheck();
            if(!before.SequenceEqual(Bytes(path))||(restore?!prior.SequenceEqual(Bytes(backup)):Game.Exists(backup)))throw new IOException("Settings changed. Retry after exit.");
            File.Replace(tmp,path,restore?tmp+".bak":backup);
            if(Read(Bytes(path))!=result)throw new IOException("Could not verify the graphics setting. Check the saved backup.");
            if(restore)File.Move(backup,backup+"."+Guid.NewGuid().ToString("N"));
            return true;
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
    internal static string ReadSetting(Game g){
        string unused;
        return ReadSetting(g,out unused);
    }
    // Workers capture settings without mutating the displayed game.
    internal sealed class Preference {
        internal bool Undo,Request,Held;
        internal FgSetting State;
        internal string Binding,Text,File,ReaderIssue="";
        internal string Fingerprint;
        // Retain names only. A second file can change eligibility even if
        // the selected switch and its displayed text have not changed.
        internal string[] Inputs=new string[0];
        internal void Apply(Game g){
            g.CanUndoFG=Undo;g.CanRequestFG=Request;g.FGEditsPaused=Held;
            g.FGState=State;
        }
        internal bool Same(Preference other){
            return other!=null&&Undo==other.Undo&&Request==other.Request&&Held==other.Held&&
                State==other.State&&Text==other.Text&&Binding==other.Binding&&File==other.File&&ReaderIssue==other.ReaderIssue&&
                Inputs.SequenceEqual(other.Inputs,StringComparer.OrdinalIgnoreCase);
        }
        // Actions can stay the same after an unrelated edit. Evidence tied to
        // an earlier input must still be invalidated.
        internal bool SameSnapshot(Preference other) {
            return Same(other) && Fingerprint==other.Fingerprint;
        }
        internal void RequireSnapshot(Preference other) {
            if(!SameSnapshot(other))throw new IOException("Settings changed during refresh. Check again before using this result.");
        }
    }
    internal static Preference Capture(Game g){
        var snapshot=new Preference();
        snapshot.Text=Inspect(g,snapshot);
        return snapshot;
    }
    internal static string ReadSetting(Game g,out string binding){
        var snapshot=Capture(g);
        binding=snapshot.Binding;
        snapshot.Apply(g);
        return snapshot.Text;
    }
    internal static string CurrentBinding(Game g){
        var snapshot=new Preference();
        Inspect(g,snapshot);
        return snapshot.Binding;
    }
    internal static string DescribeSwitch(Game g,GraphicsSwitch.MatchFile entry,Preference snapshot){
        snapshot.Fingerprint=TrialOutput.Digest(entry.Path,entry.Key,entry.Text,entry.Section,entry.Declaration,
            entry.Evidence,entry.Before,entry.On,entry.XmlEdit,String.Join("\n",snapshot.Inputs));
        snapshot.File=entry.Path;
        snapshot.ReaderIssue=entry.ReaderIssue;
        snapshot.Undo=GraphicsSwitch.CanRestore(entry,g.AppId);
        snapshot.Request=GraphicsSwitch.Pending(entry,g.AppId);
        snapshot.State=State(entry,snapshot.Request,g.AppId);
        snapshot.Binding=snapshot.Undo&&g.HasEncore?GraphicsSwitch.RequestKey(g,entry):null;
        return GraphicsSwitch.Status(entry,g.AppId,snapshot.Undo);
    }
    static string Inspect(Game g,Preference snapshot){
        if(!Known(g))return "";
        snapshot.Held=AutoInstall.GraphicsHeld(RuntimeSet.Home,g);
        if(!Control(g)){
            GraphicsSwitch.MatchFile entry;
            try{
                snapshot.Inputs=GraphicsSwitch.PlayerFiles(g).ToArray();
                entry=GraphicsSwitch.Find(g,snapshot.Inputs);
            }catch(GraphicsSwitch.SettingsConflict ex){
                // Display a conflict without granting any action. Writers
                // and external scaling checks still reject the ambiguity.
                snapshot.File=snapshot.Inputs.FirstOrDefault();
                snapshot.State=FgSetting.Conflict;
                return ex.Message;
            }
            return DescribeSwitch(g,entry,snapshot);
        }
        snapshot.File=ControlFile;
        if(!new SettingsPathProbe().FilePresent(ControlFile)){
            snapshot.State=FgSetting.WaitingFile;
            return "Waiting for the game's first graphics settings file.";
        }
        string input=Read(Bytes(ControlFile));
        snapshot.Fingerprint=TrialOutput.Digest(ControlFile,input);
        var mode=ControlMode(input);
        int rate=BackupRate();
        snapshot.Undo=rate!=0&&mode=="1"&&Edit(input,rate,Read(Bytes(ControlFile+".FrameDeck-DLSS-"+rate+".bak")))!=input;
        snapshot.Request=rate==0&&mode=="0";
        snapshot.State=mode=="1"?FgSetting.Saved:snapshot.Request?FgSetting.Ready:FgSetting.Preserved;
        if(snapshot.Undo&&g.HasEncore)snapshot.Binding=GenerationRequest.Bind(g,ControlFile,"m_eDLSSFGMode","58","1/"+rate,
            ControlFile+".FrameDeck-DLSS-"+rate+".bak");
        return mode=="1"?"Saved in game · DLSS FG on · "+Value(input,"m_fDLSSFGTargetFrameRate").Replace(".0","")+" FPS target":
            mode=="0"?"Saved in game · DLSS FG off":"Check the generation mode in game.";
    }
    static int BackupRate(){
        if(!File.Exists(ControlFile)&&!Directory.Exists(Path.GetDirectoryName(ControlFile)))return 0;
        Game.CheckPath(Path.GetDirectoryName(ControlFile));
        var files=Directory.GetFiles(Path.GetDirectoryName(ControlFile),Path.GetFileName(ControlFile)+".FrameDeck-DLSS-*.bak");
        if(files.Length==0)return 0;
        int rate;
        if(files.Length!=1||!Int32.TryParse(Regex.Match(files[0],@"-DLSS-(\d{2,3})\.bak$").Groups[1].Value,out rate)||rate<60||rate>600)
            throw new IOException("Review the existing DLSS settings backups.");
        return rate;
    }
    static string ControlMode(string input){
        // Exercise the same schema, upscaler and competing-generator checks
        // as the writer without applying the resulting text.
        Edit(input,240);
        var mode=Value(input,"m_eDLSSFGMode");
        if(mode=="1")Value(input,"m_fDLSSFGTargetFrameRate");
        return mode;
    }
    static FgSetting State(GraphicsSwitch.MatchFile entry,bool pending,string id){
        return entry.Conflict?FgSetting.Conflict:entry.Path==null?FgSetting.WaitingFile:
            entry.Key==null||entry.Problem!=""||entry.ReaderIssue!=""?FgSetting.Unsupported:
            entry.Enabled&&!GraphicsSwitch.Unfinished(entry,id)?FgSetting.Saved:
            pending?FgSetting.Ready:FgSetting.Preserved;
    }
    internal static FgSetting Observe(Game g,string home,string[] files=null){
        if(!Known(g)||AutoInstall.GraphicsHeld(home,g))return FgSetting.Unchecked;
        if(!Control(g)){
            try{
                var entry=files==null?GraphicsSwitch.Find(g):GraphicsSwitch.Find(g,files);
                return State(entry,GraphicsSwitch.Pending(entry,g.AppId),g.AppId);
            }catch(GraphicsSwitch.SettingsConflict){return FgSetting.Conflict;}
        }
        if(!new SettingsPathProbe().FilePresent(ControlFile))return FgSetting.WaitingFile;
        var mode=ControlMode(Read(Bytes(ControlFile)));
        return mode=="1"?FgSetting.Saved:mode=="0"&&BackupRate()==0?FgSetting.Ready:FgSetting.Preserved;
    }
    internal static bool Pending(Game g,string home){return Observe(g,home)==FgSetting.Ready;}
    internal static string Configure(Game g,string autoHome=null){
        bool retry;
        return Configure(g,autoHome,out retry);
    }
    internal static string Configure(Game g,string autoHome,out bool retry,Action verifyChoice=null){
        WatchAction ignored;
        return Configure(g,autoHome,out retry,out ignored,verifyChoice);
    }
    internal static string Configure(Game g,string autoHome,out bool retry,out WatchAction outcome,Action verifyChoice=null){
        outcome=WatchAction.Checked;
        retry=false;
        try{
            if(!Known(g))return "";
            outcome=WatchAction.Preserved;
            if(AutoInstall.GraphicsHeld(autoHome??RuntimeSet.Home,g))return "DLSS FG edits paused for this game. Use Allow edits in Game setup.";
            if(autoHome!=null&&!Automatic(autoHome))return "Automatic graphics preferences are off.";
            bool edited=false;
            if(!Control(g)){
                var entry=GraphicsSwitch.Find(g);
                if(!GraphicsSwitch.Pending(entry,g.AppId)){
                    bool saved;
                    string detail=GraphicsSwitch.Status(entry,g.AppId,out saved);
                    if(saved)outcome=WatchAction.SavedFG;
                    else if(entry.Path==null&&!entry.Conflict)outcome=WatchAction.FirstLaunch;
                    else if(entry.Conflict||entry.ReaderIssue!=""||entry.Problem!=""||entry.Enabled)outcome=WatchAction.Checked;
                    return detail;
                }
                if(!Change(g,entry,false,autoHome,false,null,verifyChoice))return "Existing graphics preference preserved.";
                edited=true;
            }else if(Pending(g,autoHome??RuntimeSet.Home)){
                var display=DisplayTarget.Primary(false);
                if(!display.Known||display.Target<60||display.Target>600){
                    retry=true;return "Waiting for a supported display refresh rate.";
                }
                edited=Apply(g,display.Target,false,autoHome,verifyChoice);
                if(!edited&&Pending(g,autoHome??RuntimeSet.Home)){
                    retry=true;return "The graphics setting was busy. Waiting for a fresh check.";
                }
            }
            string binding;
            var status=ReadSetting(g,out binding);
            outcome=g.FGState==FgSetting.Saved?(edited?WatchAction.SavedSwitch:WatchAction.SavedFG):
                g.FGState==FgSetting.WaitingFile?WatchAction.FirstLaunch:
                !edited&&g.FGState==FgSetting.Preserved?WatchAction.Preserved:WatchAction.Recheck;
            if(edited&&g.HasEncore&&!GenerationRequest.Record(g,binding,DateTime.UtcNow))
                return status+" Could not save the time of this request. Session evidence will be shown separately.";
            return status;
        }catch(Exception ex){if(Game.DiskFault(ex))throw;retry=true;return "Graphics settings unchanged or need review. "+ex.Message;}
    }
    internal static void RequireExternalClear(Game g,int budget=Int32.MaxValue){
        if(!Known(g))return;
        if(Control(g)){
            if(!new SettingsPathProbe().FilePresent(ControlFile))return;
            string input=Read(Bytes(ControlFile));
            if(Value(input,"m_eDLSSFGMode")=="0"&&Value(input,"m_eFSRFGMode")=="0")return;
        }else{
            var entry=GraphicsSwitch.Find(g,GraphicsSwitch.PlayerFiles(g,budget).ToArray());
            if(!entry.GeneratorRisk)return;
            if(entry.Conflict)throw new IOException(entry.Problem);
            if(GraphicsSwitch.CanRestore(entry,g.AppId))
                throw new IOException("Use Undo DLSS FG in Game setup before saving an LSFG profile.");
        }
        throw new IOException("Check the saved frame generation mode. Turn off in-game generation before saving an LSFG profile.");
    }
    // A settings-only rollback is available even after a GPU change. Leave
    // existing generator choices intact and pause before changing the file.
    static string ControlRestoreDetail(int rate,out string receipt){
        if(rate==0||rate!=BackupRate())throw new IOException("No matching FrameDeck edit remains. Settings preserved.");
        string backup=ControlFile+".FrameDeck-DLSS-"+rate+".bak";
        byte[] current=Bytes(ControlFile),prior=Bytes(backup);
        string text=Read(current),after=Edit(text,rate,Read(prior));
        const string target="m_fDLSSFGTargetFrameRate";
        if(after==text||!Regex.IsMatch(Value(after,target),@"\A[0-9]+(?:\.[0-9]+)?\z"))
            throw new IOException("The saved graphics values cannot be restored safely.");
        receipt=TrialOutput.Digest(ControlFile,SettingsSweep.Identity(ControlFile),Convert.ToBase64String(current),
            backup,SettingsSweep.Identity(backup),Convert.ToBase64String(prior));
        return "m_eDLSSFGMode   1 → 0\n"+target+"   "+Value(text,target)+" → "+Value(after,target);
    }
    static void RequireReviewTarget(Game game,string build,string exe){
        if(!Known(game)||game.Install.Key!=build||String.IsNullOrWhiteSpace(game.Install.Build)||
            !String.Equals(game.Install.Root,game.Root,StringComparison.OrdinalIgnoreCase)||game.Info.DuplicateRecord||
            game.Exe!=exe||InstallWatch.ActiveGame(new[]{game}))
            throw new IOException("The installation changed or the game is running. Close it and rescan.");
        Check(game,true,null);
    }
    internal sealed class ResumeReview:IDisposable {
        readonly Game game;
        readonly string home,build,exe;
        readonly AutoInstall.GraphicsPauseReview pause;
        readonly AutoInstall.ReviewedChoice choice;
        readonly Preference current;
        readonly string settingIdentity;
        static string SettingIdentity(Preference state){
            if(state.State==FgSetting.Conflict||state.State==FgSetting.Unsupported||!String.IsNullOrEmpty(state.ReaderIssue))
                throw new IOException("The graphics setting could not be verified. Resolve the conflict or access issue before removing the pause.");
            return state.State==FgSetting.WaitingFile||String.IsNullOrEmpty(state.File)?null:SettingsSweep.Identity(state.File);
        }
        readonly bool automatic;
        internal readonly RendererReceipt Renderer;
        internal readonly string Description;
        const string Changed="The pause, game or setup changed. Refresh Game setup and review the pause again.";
        internal ResumeReview(Game g,string folder,bool dialog=true){
            if(!Known(g)||folder!=RuntimeSet.Home)throw new IOException(Changed);
            game=g;home=folder;build=g.Install.Key;exe=g.Exe;
            RequireReviewTarget(game,build,exe);
            pause=new AutoInstall.GraphicsPauseReview(home,g);
            if(!pause.Held)throw new IOException(Changed);
            choice=new AutoInstall.ReviewedChoice(home,g,exe);
            current=Capture(g);
            if(!current.Held)throw new IOException(Changed);
            settingIdentity=SettingIdentity(current);
            automatic=Automatic(home);
            string effect=choice.Value==ScalingChoice.PreferGame?
                "In-game controls stay manual. Use Enable DLSS FG for a one-time change.":
                choice.Value!=ScalingChoice.Auto?"Your other setup preference stays in effect.":
                automatic?"Game watch can edit supported settings after the game closes if this game is included.":
                "Automatic graphics edits are off. This removes the game pause for any future checks.";
            Description=g.Name+"\n"+exe+"\n\nDLSS FG edits for this game    Remove pause\n"+
                effect+"\n\nOnly the pause is removed. This action leaves game settings, backups, generator choice and scaling profiles in place.";
            Renderer=new RendererReceipt(exe,SettingsSweep.Identity(exe),dialog);
        }
        internal void Apply(){
            using(Renderer.Require()){
                if(home!=RuntimeSet.Home||automatic!=Automatic(home))throw new IOException(Changed);
                RequireReviewTarget(game,build,exe);
                var latest=Capture(game);
                current.RequireSnapshot(latest);
                if(SettingIdentity(latest)!=settingIdentity||InstallWatch.ActiveGame(new[]{game}))throw new IOException(Changed);
                choice.Require(choice.FileName);
                pause.Set(home,game,false);
            }
        }
        public void Dispose(){Renderer.Dispose();}
    }
    internal sealed class UndoReview:IDisposable {
        readonly Game game;
        readonly string home,build,exe,receipt;
        readonly AutoInstall.GraphicsPauseReview pause;
        readonly int rate;
        readonly GraphicsSwitch.MatchFile entry;
        readonly AutoInstall.ReviewedChoice choice;
        internal readonly RendererReceipt Renderer;
        internal readonly string Description;
        const string Changed="The game, settings or backup changed. Review undo again.";
        internal UndoReview(Game g,string folder,bool dialog=true,bool fromSession=false){
            if(!Known(g))throw new IOException("Rescan this game before restoring settings.");
            game=g;home=folder;build=g.Install.Key;exe=g.Exe;
            CheckCurrent();
            choice=new AutoInstall.ReviewedChoice(home,g,exe);
            pause=new AutoInstall.GraphicsPauseReview(home,g);
            bool paused=pause.Held;
            if(fromSession&&(paused||choice.Value!=ScalingChoice.Auto))
                throw new IOException("A manual choice or pause is active. Review the current setting in Setup.");
            entry=Control(g)?null:GraphicsSwitch.Find(g);
            rate=entry==null?BackupRate():0;
            string detail=entry==null?ControlRestoreDetail(rate,out receipt):GraphicsSwitch.RestoreDetail(entry,g.AppId,out receipt);
            Description=Describe(g.Name,exe,entry==null?ControlFile:entry.Path,detail,paused);
            Renderer=new RendererReceipt(exe,SettingsSweep.Identity(exe),dialog);
        }
        internal static string Describe(string title,string executable,string file,string detail,bool held){
            return title+"\n"+executable+"\n\nGame settings\n"+file+"\n"+detail+
                "\n\nAutomatic edits to this switch   "+(held?"Stay paused":"Pause for this game")+
                "\nOther graphics values, mods and scaling profiles stay as they are. Backup files are archived."+
                "\nIf saving stops after the pause, the pause stays on. Use Allow edits in Setup to resume.";
        }
        void CheckCurrent(){RequireReviewTarget(game,build,exe);}
        void CheckFiles(){
            choice.Require(choice.FileName);
            string current;
            if(entry==null)ControlRestoreDetail(rate,out current);
            else GraphicsSwitch.RestoreDetail(entry,game.AppId,out current);
            if(current!=receipt)throw new IOException(Changed);
        }
        internal string Apply(){
            using(Renderer.Require()){
                CheckCurrent();
                if(entry!=null){
                    var now=GraphicsSwitch.Find(game);
                    RequireSame(entry,now);
                    if(!entry.Inputs.SequenceEqual(now.Inputs,StringComparer.OrdinalIgnoreCase)||entry.ReaderIssue!=now.ReaderIssue)
                        throw new IOException(Changed);
                }
                CheckFiles();
                pause.Set(home,game,true);
                try{
                    Action verify=delegate{
                        if(!Known(game)||game.Install.Key!=build||game.Exe!=exe||InstallWatch.ActiveGame(new[]{game}))
                            throw new IOException(Changed);
                        using(Renderer.Require())CheckFiles();
                    pause.RequirePause(home,game);
                    };
                    bool restored=entry==null?GameFrameSettings.Apply(game,rate,true,null,verify):
                        Change(game,entry,true,null,false,null,verify);
                    return restored?"Previous DLSS FG setting restored. Automatic setting edits are paused for this game.":
                        "Your current setting was preserved. Automatic DLSS FG edits are paused for this game.";
                }catch(Exception ex){
                    if(Game.DiskFault(ex))throw;
                    throw new IOException("Check the graphics pause and saved setting. "+ex.Message,ex);
                }
            }
        }
        public void Dispose(){Renderer.Dispose();}
    }
#if FRAMEDECK_TEST
    internal static string Undo(Game g,string home){
        using(var review=new UndoReview(g,home,false))return review.Apply();
    }
#endif
    // Check before pausing Lossless Scaling. If removing an added setting,
    // carry the expected post-undo layout and default through the whole switch.
    internal static GraphicsSwitch.MatchFile PreviewFallback(Game g){
        if(!Known(g)||Control(g))return null;
        var entry=GraphicsSwitch.Find(g);
        if(!entry.GeneratorRisk)return null;
        if(entry.Conflict)throw new IOException(entry.Problem);
        if(!GraphicsSwitch.CanRestore(entry,g.AppId))
            throw new IOException("No matching FrameDeck backup. Turn off in-game frame generation before switching to LSFG.");
        return GraphicsSwitch.RequireDeclaredOff(g,entry);
    }
    internal static void VerifyFallback(Game g,GraphicsSwitch.MatchFile plan){
        if(plan==null){RequireExternalClear(g);return;}
        if(!Known(g))throw new IOException("Game identity changed during the LSFG switch. Rescan first.");
        g.Install.RequireCurrent(g);
        RequireSame(plan,GraphicsSwitch.Find(g));
    }
    internal static string Restore(Game g,bool fallback){
        return Restore(g,fallback,fallback?PreviewFallback(g):null);
    }
    internal static string Restore(Game g,bool fallback,GraphicsSwitch.MatchFile plan){
        try{
            if(!Control(g)){
                if(plan!=null&&!Known(g))throw new IOException("The installation changed before switching to LSFG.");
                if(!Known(g))return "";
                var entry=GraphicsSwitch.Find(g);
                if(fallback&&entry.Conflict&&entry.GeneratorRisk)throw new IOException(entry.Problem);
                if(plan!=null&&!entry.Enabled)throw new IOException("Frame generation settings changed before the LSFG switch.");
                if(entry.Key!=null&&entry.Enabled){
                    if(fallback)RequirePlan(plan,GraphicsSwitch.RequireDeclaredOff(g,entry));
                    bool restored=Change(g,entry,true,null,fallback,plan);
                    if(!restored&&fallback)throw new IOException("Check in-game DLSS FG before switching to LSFG. Your own setting was preserved.");
                    if(fallback){
                        try{VerifyFallback(g,plan);}
                        catch(IOException ex){
                            if(Game.DiskFault(ex))throw;
                            throw new IOException("The graphics setting was restored. LSFG setup stopped before removing Encore. "+ex.Message,ex);
                        }
                    }
                    return restored?"Graphics preference restored.":"Existing DLSS FG preference preserved.";
                }
                return "";
            }
            int rate=BackupRate();
            bool reset=rate!=0&&File.Exists(ControlFile)&&Apply(g,rate,true);
            if(fallback)RequireExternalClear(g);
            return reset?"Graphics preference restored.":rate!=0?"Edited graphics preference preserved.":"";
        }catch(Exception ex){
            if(fallback||Game.DiskFault(ex))throw;
            return "Graphics rollback needs review. "+ex.Message;
        }
    }
    internal static void CheckRepair(Game g,string home){
        Check(g,false,home,true);
    }
    static void Check(Game g,bool restore,string autoHome,bool beforeDetach=false){
        g.Install.RequireCurrent(g);
        Lossless.CheckExe(g,g.Exe);
        if(restore)return;
        if(AutoInstall.GraphicsHeld(autoHome??RuntimeSet.Home,g))
            throw new IOException("DLSS FG edits paused for this game.");
        if(autoHome!=null&&(!Automatic(autoHome)||
            !InstallWatch.Allowed(autoHome,g)||AutoInstall.Held(autoHome,g)||g.TuningPaused))
            throw new IOException("Automatic setup is paused or excluded.");
        InstallWatch.RequireEvidence(g);
        string exe=g.Exe,plugin=g.Plugin;
        g.RequireOffline();
        if(!Known(g)||exe!=g.Exe||plugin!=g.Plugin||!g.SignedPair())
            throw new IOException("The game or its NVIDIA files changed. Scan again.");
        bool native=Hardware.Current.Native&&!g.HasEncore&&!g.OtherGenerator&&!g.HasLoader(g.Dir)&&!RuntimeSet.Active(g);
        if(!native&&(!g.HasEncore||!Hardware.Current.Legacy||!g.VerifiedPlugins()||!g.OnlyEncoreConfig))
            throw new IOException("Verify the configured generator before editing graphics settings.");
        if(!native){Encore.Verify(g);if(RuntimeSet.Active(g))RuntimeSet.CheckRestore(g);}
        if(!beforeDetach)Lossless.CheckConflict(g);
        Lossless.CheckExe(g,g.Exe);
    }
    static void RequirePlan(GraphicsSwitch.MatchFile expected,GraphicsSwitch.MatchFile actual){
        if(expected==null&&actual==null)return;
        RequireSame(expected,actual);
    }
    static bool Change(Game g,GraphicsSwitch.MatchFile entry,bool restore,string autoHome,bool fallback=false,GraphicsSwitch.MatchFile plan=null,Action verifyChoice=null){
        return GraphicsSwitch.Write(entry,g.AppId,restore,delegate{
            Check(g,restore,autoHome);
            if(!restore&&verifyChoice!=null)verifyChoice();
            var current=GraphicsSwitch.Find(g);
            RequireSame(entry,current);
            if(fallback)RequirePlan(plan,GraphicsSwitch.RequireDeclaredOff(g,current));
            if(restore&&verifyChoice!=null){
                if(entry.ReaderIssue!=current.ReaderIssue||entry.Inputs==null||current.Inputs==null||
                    !entry.Inputs.SequenceEqual(current.Inputs,StringComparer.OrdinalIgnoreCase))
                    throw new IOException("The game settings search changed. Review undo again.");
                verifyChoice();
            }
        });
    }
    internal static void RequireSame(GraphicsSwitch.MatchFile entry,GraphicsSwitch.MatchFile current){
        if(entry==null||current==null||current.Path!=entry.Path||current.Key!=entry.Key||current.Problem!=""||current.Insert!=entry.Insert||
            current.Text!=entry.Text||
            current.Section!=entry.Section||current.Evidence!=entry.Evidence||current.On!=entry.On||
            current.Create!=entry.Create||current.Declaration!=entry.Declaration||current.XmlEdit!=entry.XmlEdit||
            !entry.Enabled&&current.ReaderIssue!="")
            throw new IOException("The active graphics settings or game defaults changed.");
    }
    internal static bool Apply(Game g,int target,bool restore=false,string autoHome=null,Action verifyChoice=null){
        if(!Control(g)||!File.Exists(ControlFile))return false;
        Action check=delegate{
            Check(g,restore,autoHome);
            if(verifyChoice!=null)verifyChoice();
            if(!restore&&BackupRate()!=0)throw new IOException("Existing preference preserved.");
        };
        check();
        return Write(ControlFile,target,restore,check);
    }
}
