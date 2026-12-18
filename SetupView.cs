using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

partial class Deck {
    const int SetupTab=4;
    internal static string LoaderHelp(Game g){
        if(g.HasInputProxy&&g.Scaling!=null&&g.Scaling.ExternalOnly)return "Existing dinput8.dll left in place. Auto Scale runs externally. Keep any other frame generator off.";
        if(g.HasInputProxy)return "A local dinput8.dll can handle input or load other mods. Its name alone cannot identify what it loads. FrameDeck leaves it in place and avoids adding a second loader automatically. Check existing mods before enabling external scaling.";
        if(g.UnresolvedLoader)return "An existing loader may already provide frame generation. Check the game’s mods before adding another generator.";
        return "";
    }
    void SetupRow(StackPanel parent,string label,string detail,string verb,Action action,bool main=false){
        if(parent.Children.Count!=0)Divider(parent,14);
        var text=CopyBlock(label,detail);
        if(action==null){Put(parent,text);return;}
        var game=Selected;
        var button=Btn(verb,null,()=>{
            if(!busy&&!checkingLaunch&&!diskStopped&&game!=null&&game==Selected)action();
        },main);
        button.Margin=new Thickness(18,0,0,0);
        System.Windows.Automation.AutomationProperties.SetName(button,label+"   "+verb);
        Put(parent,Pair(text,button));
    }
    void KeepScaling(Game g){
        if(busy||checkingLaunch||diskStopped||Selected!=g)return;
        try{
            AutoInstall.Keep(Home,g,new Lossless(Lossless.FileName));
            RefreshDetails(false);
            Notify("Keeping LSFG for "+g.Name+". You can change that in Game setup.");
        }catch(Exception ex){
            if(Game.DiskFault(ex))HaltMonitoring();
            else Notify("Couldn’t keep LSFG. "+ex.Message);
        }
    }
    void GameSetup(Game g){
        var options=Stack();
        var current=Stack();Put(below,Box(current,19));
        var gpu=Hardware.Current;
        var display=DisplayTarget.Primary(false);
        var summary=Txt(DisplayBadge(g),19,White,true);
        Put(current,Pair(summary,Chip(display.Known?display.Target+" FPS display target":"Check display",Purple,InkBrush("#292541"))));
        Gap(current,6);
        Put(current,Txt(gpu.Name+"   ·   "+g.Platform+"   ·   "+Drive(g),13,Muted));
        string caution=LoaderHelp(g);
        if(caution!=""){Gap(current,12);Put(current,Txt(caution,14,Amber));}
        if(g.ReviewScaling){Gap(current,9);Put(current,Txt(g.Scaling.Issue,14,Amber));}
        if(g.Blocked||g.Info.Protected||g.Info.Multiplayer||g.Info.NeedsNetwork){
            Gap(current,9);
            Put(current,Txt("Online or protected game. FrameDeck won’t install an in-game mod. Check the publisher’s rules before using external scaling.",14,Amber));
        }
        Gap(below,14);
        Put(below,Box(options,20));
        bool managed=Package.Managed(g);
        bool restore=!g.Deferred&&RuntimeSet.Active(g);
        if(g.Deferred){
            if(g.RecompListing)SetupRow(options,"Open in RecompLauncher",g.Reason,"Launchers",()=>Navigate(1),true);
            else if(g.Desktop)SetupRow(options,"Desktop profile","Choose this executable again to manage its external profile.","Choose app",PickDesktop,true);
            else SetupRow(options,"Check the installation","Select the drive holding the game. Cached entries cannot be changed.","Manage libraries",ChooseDrives,true);
            return;
        }
        if(restore&&!g.HasEncore)SetupRow(options,"Interrupted graphics update","Close the game first. Restore the saved NVIDIA files before playing.","Restore originals",()=>RestoreRuntime(false),true);
        else if(managed&&g.Current<0)SetupRow(options,"Interrupted benchmark","Close the game, then restore the settings saved before the test.","Recover trial",()=>RunBenchmark(null,null),true);
        else if(g.ReviewLaunch||g.RecompCrash||g.Incomplete||g.Ambiguous){
            SetupRow(options,"Review installation",g.RecompCrash?"The last launch failed. Review the game report before making changes.":Clean(reason.Text),"Rescan",Scan,true);
        }else if(UsableEncore(g)){
            SetupRow(options,"Automatic tuning","Review matched DLSS trials, pause changes or restore the previous graphics settings.","Auto tune",()=>ChooseGameTab(2),true);
            SetupRow(options,"Performance","See frame times and how often your game reached the target during focused play.","View timing",()=>ChooseGameTab(1));
        }else if(managed&&benchmark.Enabled){
            SetupRow(options,"Compare generation modes","Measure the same scene in each mode. FrameDeck ranks valid samples and keeps the best result.","Benchmark",()=>RunBenchmark(null,null),true);
        }else if(g.Recomp&&g.External==""&&(g.ManagedSR||!g.BrowseOnly&&gpu.Dlss&&g.AstralGame&&g.RecompMode=="native"&&!g.FoundSR&&!g.FoundFG&&g.Launcher.Release=="1.25.1"&&!g.Blocked)){
            SetupRow(options,"Game upscaling","Keep built-in frame generation and manage the signed NVIDIA upscaler.",g.ManagedSR?"Restore upscaler":"Enable DLSS",()=>SwitchSR(g),true);
        }else if(!g.BrowseOnly&&!factor.Enabled&&primary.Enabled&&g.External==""){
            SetupRow(options,"Frame generation",Clean(reason.Text),primary.Text,()=>Apply(null,null),true);
        }else if(!g.BrowseOnly&&factor.Enabled){
            SetupRow(options,"Choose a generation mode","Review available multipliers and the required installation files.","View modes",()=>Section(0),true);
        }else if(g.Recomp&&g.RecompMode!="off"){
            SetupRow(options,"Game graphics",g.RecompReason(),null,null);
        }else if(!g.CanSelectExternal||gpu.Native&&g.FoundFG||gpu.Uncertain){
            SetupRow(options,"Graphics advice",gpu.Guide(g),null,null);
        }
        if(g.HasEncore&&choose.Visible&&choose.Enabled&&!g.BrowseOnly&&!g.ReviewLaunch){
            SetupRow(options,"Switch to external scaling","Back up and remove Encore before using Lossless Scaling. Close the game first.","Switch to LSFG",()=>RestoreRuntime(true));
        }else if(!g.HasEncore&&lsfg.Enabled&&!g.ReviewLaunch&&!g.RecompCrash&&!restore&&
            (g.External!=""||g.CanSelectExternal||managed&&g.CanChange||g.Info.Eligible&&!g.BrowseOnly&&!g.Incomplete)){
            SetupRow(options,"Lossless Scaling",g.Scaling!=null&&g.Scaling.Shared?"Uses the shared games profile. Changing the target here affects only this game.":g.External!=""?"Review the saved target, change the profile or remove it.":
                "Use Adaptive in windowed or borderless mode. A target is a goal. Disable any other frame generator first.",
                g.External!=""?"Manage profile":"Set up LSFG",()=>OpenLossless(null,null),options.Children.Count==0);
        }
        if(AutoInstall.CanKeep(Home,g))
            SetupRow(options,"Generator preference","Keep this game on LSFG through updates. Your startup settings still apply.","Keep LSFG",()=>KeepScaling(g));
        if(g.External==""&&!g.HasEncore&&!managed&&g.OtherGenerator)
            SetupRow(options,"Other frame generator detected","Disable the other generator and rescan before adding Lossless Scaling. Running two at once can cause stutter.","Rescan",Scan);
        SetupRow(options,"Benchmark report","Read existing frame timings from a CSV without installing a mod or changing the game.","Analyze CSV",()=>AnalyzeFrames(g));
        if(g.BrowseOnly){
            SetupRow(options,"Library only","This entry lasts for this session. An external profile you save separately in Lossless Scaling persists.","Game watch",()=>OpenSettings(0));
        }
        if(undo.Enabled||remove.Enabled||CanResume(g)){
            Gap(below);var changes=Stack();Put(below,Box(changes,19));
            if(CanResume(g)){
                var choice=AutoInstall.Choice(Home,g,g.Scaling==null?null:g.Scaling.File);
                string title=choice==ScalingChoice.PreferExternal?"Keeping LSFG":choice==ScalingChoice.PathChanged?"Check saved LSFG choice":"Automatic setup paused";
                string detail=choice==ScalingChoice.PreferExternal?"FrameDeck keeps this generator through updates. Resume auto lets it choose again.":
                    choice==ScalingChoice.PathChanged?"The saved choice no longer matches. Review the profile and save it again, or let FrameDeck choose.":
                    "Resume auto lets FrameDeck choose a generator on the next scan.";
                if(!AutoInstall.Enabled(Home))detail="Clear this preference to let FrameDeck choose again if you enable Auto setup.";
                SetupRow(changes,title,detail,undo.Text,ResumeAuto);
            }else if(undo.Enabled)SetupRow(changes,"Previous settings","Review the change before applying it.",undo.Text,()=>UndoProfile(g));
            if(remove.Enabled)SetupRow(changes,"Remove installed mod","Move managed files into a backup after closing the game.","Remove mod",()=>Remove(null,null));
        }
        if(open.Enabled){Gap(below);var folder=Stack();Put(below,Box(folder,17));
            SetupRow(folder,"Installation",location.Text,"Open folder",()=>OpenFolder(null,null));}
    }
    void MeasureGame(Game g){
        if(g==null||busy||checkingLaunch||diskStopped||!games.Contains(g))return;
        if(page!=0||Selected!=g)ShowGame(g,0);
        if(Selected!=g||page!=0)return;
        if(UsableEncore(g))ChooseGameTab(1);
        else if(!g.Deferred&&benchmark.Enabled&&Package.Managed(g))RunBenchmark(null,null);
        else AnalyzeFrames(g);
    }
    void AnalyzeFrames(Game g){
        if(g!=null&&Selected!=g||busy||checkingLaunch||diskStopped)return;
        using(var dialog=new FrameReport(g,delegate{if(!IsDisposed&&!Disposing)HaltMonitoring();}))dialog.ShowDialog(this);
    }
}
