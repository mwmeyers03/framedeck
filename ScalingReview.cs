using System;
using System.IO;
using System.Linq;

static partial class AutoInstall {
    internal sealed class ReviewedChoice {
        internal readonly string FileName;
        readonly byte[] bytes;
        internal readonly ScalingChoice Value;
        internal ReviewedChoice(string home,Game game,string exe){
            if(String.IsNullOrEmpty(game.AppId))return;
            FileName=HoldPath(home,game);
            bytes=ReadChoice(FileName);
            Value=DecodeChoice(bytes,game,exe);
        }
        internal byte[] Require(string path){
            if(FileName!=path)throw new IOException("Game preference moved. Review it again.");
            if(path!=null){
                var now=ReadChoice(path);
                if(bytes==null?now!=null:now==null||!bytes.SequenceEqual(now))
                    throw new IOException("Automatic setup changed. Review it again.");
            }
            return bytes;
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
sealed class ScalingReview {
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
    internal static ScalingReview Native(string home,Game g,Lossless ls){
        if(!CanNative(g)||!String.Equals(g.Scaling.File,ls.OwnedPath(g),StringComparison.OrdinalIgnoreCase)||
            ls.InspectLink(g).Stamp!=g.Scaling.Stamp)throw new IOException("The saved profile changed. Check files before switching.");
        return new ScalingReview(home,g,ls,g.Scaling.File,0,false,1,true);
    }
    internal void ApplyNative(){
        if(!native)throw new InvalidOperationException();
        BeforeChange();
        if(!CanNative(game)||Package.Managed(game)||RuntimeSet.Active(game)||Encore.Managed(game))
            throw new IOException("Review the existing generator first.");
        settings.Edit(game,exe,0,true);
        if(settings.Enabled(game))throw new IOException("Another Auto Scale rule matches this game.");
        AutoInstall.SaveManual(home,game,settings,exe,true,settings.Save,true,choice,()=>Check(false));
    }
    internal ScalingReview(string folder,Game g,Lossless ls,string path,int target,bool selected,int mode,bool preferNative=false){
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
            (native?"\nAutomatic setup pauses for this game. Graphics settings stay unchanged. Use Resume auto to undo.":"")+
            (target==0?"":"\nAuto Scale can start when Lossless Scaling is open. Keep other generators off.")+
            (mode>1&&target!=0?"\nManaged SM86 mode "+mode+" will switch off.":"")+
            (TargetOnly?"\nUndo is available until you close this editor or save again.":"");
        string advice=MeasurementEvidence.EditAdvice(
            choice.Value==ScalingChoice.Paused||g.TuningPaused||g.FGEditsPaused,false,true,
            choice.Value==ScalingChoice.PathChanged||g.FGState==FgSetting.Conflict,true);
        if(advice!=null)Description+="\n\n"+advice;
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
        settings.RequireUnchanged();
        choice.Require(choice.FileName);
        Check(false);
    }
    internal void Commit(){
        AutoInstall.SaveManual(home,game,settings,exe,rate==0,settings.Save,false,choice,()=>Check(rate!=0));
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
        settings.RevertLastSave(delegate{
            Check(true);
            choice.Require(choice.FileName);
            if(AutoInstall.Choice(home,game,exe)!=ScalingChoice.PreferExternal)
                throw new IOException("The preferred renderer changed. Backup preserved.");
        });
    }
}
