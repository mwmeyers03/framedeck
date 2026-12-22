using System;
using System.IO;
using System.Linq;

static partial class AutoInstall {
    internal enum SetupEffect { Install, Pause, Fallback }
    internal sealed class SetupChoice : IDisposable {
        readonly string home,id,root,exe,dir,build;
        readonly Game game;
        readonly ReviewedChoice before;
        readonly SetupEffect effect;
        readonly bool keep;
        bool completed;
        internal readonly string Summary;
        internal readonly RendererReceipt Renderer;

        internal SetupChoice(string folder,Game g,SetupEffect change){
            home=folder;game=g;id=g.AppId;root=g.Root;exe=g.Exe;
            if(String.IsNullOrEmpty(exe))throw new IOException("No verified rendering executable. Rescan before changing game setup.");
            dir=g.Dir;
            Renderer=new RendererReceipt(exe,SettingsSweep.Identity(exe),true);
            build=g.Install==null?null:g.Install.Key;
            effect=change;
            before=new ReviewedChoice(home,g,exe);
            if(before.FileName==null){
                if(change==SetupEffect.Fallback)throw new IOException(ChoiceChanged);
                Summary="";
                return;
            }
            var prior=before.Require(before.FileName);
            bool plain=prior!=null&&prior.Bytes.SequenceEqual(PauseBytes);
            bool unknown=prior!=null&&!plain&&before.Value==ScalingChoice.Paused;
            if(unknown&&change!=SetupEffect.Pause)
                throw new IOException("Setup is paused by an unrecognized choice. Review Game setup and use Resume auto before changing it.");
            keep=change==SetupEffect.Pause&&(plain||unknown);
            string label=prior==null?"Automatic":plain?"Paused":unknown?"Unrecognized hold":
                before.Value==ScalingChoice.PreferGame?"In-game controls":
                before.Value==ScalingChoice.PreferExternal?"Keep LSFG":"Changed LSFG path";
            string result=change==SetupEffect.Install?"Automatic":
                change==SetupEffect.Fallback?"Keep LSFG (optical flow)":
                keep?label:"Paused";
            Summary="\n\nGame setup   ·   "+(label==result?label+" stays in effect":label+" → "+result)+
                (change==SetupEffect.Fallback?"\nSetup pauses first. Output remains unverified.":"");
        }
        internal RendererReviewDialog Review(string prompt){
            return CreateDialog(Renderer,game.Name,prompt+Summary+"\n\n"+exe,effect);
        }
        internal static RendererReviewDialog CreateDialog(RendererReceipt proof,string name,string body,SetupEffect effect){
            string action=effect==SetupEffect.Fallback?"Switch to LSFG":
                effect==SetupEffect.Install?"Install":"Apply changes";
            return new RendererReviewDialog(proof,name,body,action,
                "Review game setup and the selected executable");
        }
        // Return the lease before Execute opens its result notice or refreshes the game.
        internal string ApplyReviewed(Func<SetupChoice,string> action){
            try{
                Require();
                return action(this);
            }finally{Dispose();}
        }
        public void Dispose(){Renderer.Dispose();}

        internal void Require(){
            if(completed||game.AppId!=id||game.Root!=root||game.Exe!=exe||game.Dir!=dir||
                (game.Install==null?null:game.Install.Key)!=build)throw new IOException(ChoiceChanged);
            Renderer.RequireHeld();
            if(game.Install!=null)game.Install.RequireCurrent(game);
            before.Require(String.IsNullOrEmpty(id)?null:HoldPath(home,game));
        }
        internal void CheckTarget(string folder,Game g,SetupEffect change){
            if(folder!=home||g!=game||change!=effect)throw new IOException(ChoiceChanged);
            Require();
        }
        internal ReviewedChoice Commit(){
            Require();
            completed=true;
            string path=before.FileName;
            if(path==null||keep)return before;
            var exact=ReplaceChoice(path,before.Require(path),effect==SetupEffect.Install?null:PauseBytes);
            // The next transaction must use our receipt, never resnapshot a newer choice.
            return new ReviewedChoice(path,exact);
        }
        internal void Installed(){
            if(effect!=SetupEffect.Install)throw new IOException(ChoiceChanged);
            try{Commit();}
            catch(IOException ex){
                if(Game.DiskFault(ex))throw;
                throw new IOException("Mod installed. Automatic setup could not be confirmed. Review Game setup before playing.",ex);
            }
        }
    }

    internal sealed class ReviewedChoice {
        internal readonly string FileName;
        readonly ChoiceReceipt saved;
        internal readonly ScalingChoice Value;
        internal ReviewedChoice(string home,Game game,string exe){
            if(String.IsNullOrEmpty(game.AppId))return;
            FileName=HoldPath(home,game);
            saved=ReadChoice(FileName);
            Value=DecodeChoice(saved==null?null:saved.Bytes,game,exe);
        }
        internal ReviewedChoice(string path,ChoiceReceipt receipt){
            FileName=path;saved=receipt;
            Value=receipt==null?ScalingChoice.Auto:ScalingChoice.Paused;
        }
        internal ChoiceReceipt Require(string path){
            if(FileName!=path)throw new IOException("Game preference moved. Review it again.");
            if(path!=null){
                var now=ReadChoice(path);
                if(saved==null?now!=null:!saved.Same(now))
                    throw new IOException("Automatic setup changed. Review it again.");
            }
            return saved;
        }
    }
}

partial class Lossless {
    string ScopeText(Game game){
        var p=Own(game);
        if(p==null)return "No Auto Scale rule";
        return (IsShared(game)?"Shared ("+profiles.Elements("Profile").Count(Shared)+" paths)":"Individual")+
            "  ·  "+Model(p)+" Adaptive  ·  "+OwnedTarget(game)+" FPS";
    }
    internal string PreviewRule(Game game,string exe,int rate){
        RequireUnchanged();
        if(SharedBlocked||Custom(game)||StaleShared(game))throw new IOException("Review overlapping profiles in Lossless Scaling.");
        var plan=new Lossless(path,initial);
        if(rate==0)plan.Edit(game,exe,0,true);
        else plan.SetRule(game,exe,rate,plan.Own(game));
        var check=new Lossless(path,plan.SerializeSettings());
        if(check.SharedBlocked||!plan.MatchesRules(check)||(rate==0?check.OwnedPath(game)!=null:
            !Equal(check.OwnedPath(game),exe)||check.OwnedTarget(game)!=rate))
            throw new IOException("Cannot verify the proposed rule. Review Lossless Scaling.");
        return ScopeText(game)+"   →   "+check.ScopeText(game);
    }
}

// One dialog owns one reversible target change. The original Keep binding
// must survive byte-for-byte. Never restore a deleted generator or a mod.
// No handle remains open while the user considers the preview. The approval read
// checks the original digest and stays open through the write and any rollback.
sealed class RendererReceipt:IDisposable {
    readonly string path,identity;
    readonly bool interactive;
    internal sealed class AutomaticLimit : IOException {
        internal AutomaticLimit():base("Automatic setup cannot verify an executable above 128 MiB. Review this game manually."){}
    }
    readonly bool automatic;
    string digest;
    volatile FileStream held;
    internal bool Held {get{return held!=null;}}
    internal const string Changed="The game executable changed after review. Rescan and review the game again.";
    internal RendererReceipt(string file,string id,bool dialog,bool bounded=false){
        path=file;identity=id;interactive=dialog;automatic=bounded;
        if(!dialog)Read(false,null);
    }
    // Called serially by the review worker. Reopening for undo cannot reset the baseline.
    internal void Read(bool approving,Action<int> progress){
        if(Held||approving&&digest==null)throw new IOException(Changed);
        var stream=HealthRepair.HoldRenderer(path);
        try{
            if(automatic&&stream.Length>HealthRepair.MaxRendererBytes)
                throw new AutomaticLimit();
            string actual=HealthRepair.RendererDigest(stream,path,identity,progress);
            if(digest!=null&&digest!=actual)throw new IOException(Changed);
            if(approving){held=stream;stream=null;}
            else if(digest==null)digest=actual;
        }finally{if(stream!=null)stream.Dispose();}
    }
    internal void RequireHeld(){
        if(!Held)throw new IOException("Review the executable before applying this change.");
        HealthRepair.RequireHeldIdentity(held,identity);
        if(SettingsSweep.Identity(path)!=identity)throw new IOException(Changed);
    }
    internal IDisposable Require(){
        if(Held){RequireHeld();return null;}
        if(interactive)throw new IOException("Reopen the review before applying this change.");
        Read(true,null);
        return this;
    }
    public void Dispose(){
        var stream=held;held=null;
        if(stream!=null)stream.Dispose();
    }
}

sealed class ScalingReview {
    readonly RendererReceipt renderer;
    internal bool Confirm(System.Windows.Forms.Form owner,string title,string accept,Action apply,bool undo=false){
        using(renderer)
        using(var dialog=new RendererReviewDialog(renderer,title,undo?Reverse:Description,accept)){
            if(!dialog.Approved(owner))return false;
            using(renderer.Require())apply();
            return true;
        }
    }
    readonly Game game;
    readonly Lossless settings;
    readonly string home,exe,identity,install;
    readonly int rate;
    readonly bool manual;
    readonly AutoInstall.ReviewedChoice choice;
    internal readonly string Description,Reverse;
    internal readonly bool TargetOnly;
    readonly bool native;
    internal static bool CanNative(Game g){
        return AutoInstall.CanUseGame(g)&&g.Scaling!=null&&g.Scaling.Matched&&!g.Scaling.NeedsProof&&
            !g.Scaling.ManualOnly&&g.Scaling.File!=null&&g.Scaling.Issue=="";
    }
    internal static ScalingReview Native(string home,Game g,Lossless ls,bool dialog=false,bool requestSwitch=false){
        if(!CanNative(g)||!String.Equals(g.Scaling.File,ls.OwnedPath(g),StringComparison.OrdinalIgnoreCase)||
            ls.InspectLink(g).Stamp!=g.Scaling.Stamp)throw new IOException("The saved profile changed. Check files before switching.");
        return new ScalingReview(home,g,ls,g.Scaling.File,0,false,1,true,dialog,requestSwitch);
    }
    internal Action VerifySaved {get;private set;}
    internal void ApplyNative(){
        if(!native)throw new InvalidOperationException();
        using(renderer.Require()){
            BeforeChange();
            if(!CanNative(game)||Package.Managed(game)||RuntimeSet.Active(game)||Encore.Managed(game))
                throw new IOException("Review the existing generator first.");
            settings.Edit(game,exe,0,true);
            if(settings.Enabled(game))throw new IOException("Another Auto Scale rule matches this game.");
            settings.BindRenderer(exe,identity);
            var receipt=AutoInstall.SaveManual(home,game,settings,exe,true,settings.Save,true,choice,()=>Check(false));
            VerifySaved=AutoInstall.VerifySavedChoice(choice.FileName,receipt);
        }
    }
    internal ScalingReview(string folder,Game g,Lossless ls,string path,int target,bool selected,int mode,bool preferNative=false,bool dialog=false,bool requestSwitch=false){
        native=preferNative;
        home=folder;game=g;settings=ls;exe=path;rate=target;manual=selected;
        Lossless.CheckExe(game,exe);
        identity=SettingsSweep.Identity(exe);
        install=g.Install==null?null:g.Install.Key;
        choice=new AutoInstall.ReviewedChoice(home,g,exe);
        Check(false);
        TargetOnly=target!=0&&mode<=1&&ls.OwnedTarget(g).HasValue&&ls.OwnedTarget(g)!=target&&
            String.Equals(ls.OwnedPath(g),exe,StringComparison.OrdinalIgnoreCase)&&choice.Value==ScalingChoice.PreferExternal;
        string prior=choice.Value==ScalingChoice.Auto?"Automatic":choice.Value==ScalingChoice.PreferGame?"In-game controls":
            choice.Value==ScalingChoice.PreferExternal?"Keep LSFG":choice.Value==ScalingChoice.PathChanged?"Changed path":"Paused";
        var change=ls.PreviewRule(g,exe,target);
        Reverse=g.Name+"\n"+exe+"\n\nRestore the original rule\n"+change.Split('→')[0].Trim()+
            "\n\nKeep LSFG stays selected. If settings changed, FrameDeck will leave them alone.";
        Description=g.Name+"\n"+exe+"\n\n"+change+
            "\nOther paths keep their settings. A backup will be saved."+
            (choice.FileName==null?"":"\nGame setup   ·   "+prior+"   →   "+(native?"Prefer native":target==0?"Paused":"Keep LSFG"))+
            (native?"\nAutomatic setup pauses for this game. "+(requestSwitch?AutoInstall.InGameRequest:"Graphics settings stay unchanged.")+" Use Resume auto to undo.":"")+
            (target==0?"":"\nAuto Scale can start when Lossless Scaling is open. Keep other generators off.")+
            (mode>1&&target!=0?"\nManaged SM86 mode "+mode+" will switch off.":"")+
            (TargetOnly?"\nUndo is available until you close this editor or save again.":"");
        string advice=MeasurementEvidence.EditAdvice(
            choice.Value==ScalingChoice.Paused||g.TuningPaused||g.FGEditsPaused,false,true,
            choice.Value==ScalingChoice.PathChanged||g.FGState==FgSetting.Conflict,true);
        if(advice!=null)Description+="\n\n"+advice;
        renderer=new RendererReceipt(exe,identity,dialog);
    }
    internal void Check(bool activating){
        if(game.Ambiguous||game.Incomplete||game.Deferred||(!game.Desktop&&(install==null||game.Install==null||game.Install.Key!=install)))
            throw new IOException("Installation changed. Rescan before editing.");
        if(game.Install!=null)game.Install.RequireCurrent(game);
        Lossless.CheckExe(game,exe);
        if(identity!=SettingsSweep.Identity(exe)||InstallWatch.ActiveGame(new[]{game}))
            throw new IOException("Game started or executable changed. Close the game and rescan.");
        if(activating){
            bool managed=Package.Managed(game);
            if(!game.GenerationClear()||managed&&Package.Verify(game)!=1||Lossless.NewConflict(game,exe,!manual,managed)||Encore.Managed(game))
                throw new IOException("Generator files changed. Check the game before saving.");
            GameFrameSettings.RequireExternalClear(game);
        }
    }
    internal void BeforeChange(){
        using(renderer.Require()){
            settings.RequireUnchanged();
            choice.Require(choice.FileName);
            Check(false);
            Lossless.RequireProfileIdle();
        }
    }
    internal void Commit(){
        using(renderer.Require()){
            settings.RequireUnchanged();
            choice.Require(choice.FileName);
            Check(rate!=0);
            settings.BindRenderer(exe,identity);
            AutoInstall.SaveManual(home,game,settings,exe,rate==0,settings.Save,false,choice,()=>Check(rate!=0));
        }
    }
    internal string UndoIssue(){
        if(!TargetOnly||!settings.Saved)return "No saved target to undo. Reopen game setup.";
        try{
            bool busy=Lossless.Running("LosslessScaling")||ScalingApp.Pending||InstallWatch.ActiveGame(new[]{game});
            switch(settings.ReviewRecovery(busy)){
                case "BUSY": return "Wait for the game and Lossless Scaling to exit before undoing.";
                case "CONFLICT": return "The profile or backup changed. Keep the newer files and review game setup.";
                case "REVIEW":
                    Check(true);
                    choice.Require(choice.FileName);
                    if(AutoInstall.Choice(home,game,exe)!=ScalingChoice.PreferExternal)
                        return "Your scaling choice changed. Reopen game setup.";
                    return null;
                default: return "The saved profile and backup could not be verified. Reopen game setup.";
            }
        }catch(Exception){
            return "Cannot verify this undo. Check the game, scaling choice and file access in game setup.";
        }
    }
    internal void Undo(){
        if(!TargetOnly||!settings.Saved)throw new IOException("No reversible target change.");
        using(renderer.Require())settings.RevertLastSave(delegate{
            Check(true);
            choice.Require(choice.FileName);
            if(AutoInstall.Choice(home,game,exe)!=ScalingChoice.PreferExternal)
                throw new IOException("The preferred renderer changed. Backup preserved.");
        });
    }
}
