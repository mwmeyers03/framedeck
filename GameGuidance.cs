using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;

// One read-only decision from the same snapshot that gates Play. Nothing
// here probes a drive, guesses performance from a title or grants a write.
partial class Deck {
    sealed class GameGuidance {
        internal readonly int Priority;
        internal readonly string Action,Reason,Impact,Confidence,CardReason;
        internal GameGuidance(int rank,string action,string reason,string effect,string confidence,string cardReason=null){
            Priority=rank;Action=action;Reason=reason;Impact=effect;Confidence=confidence;CardReason=cardReason;
        }
        internal string Help {get{return Confidence+"  ·  "+Reason+" "+Impact;}}
    }
    static GameGuidance Guidance(SetupResult row,bool pending=false){
        if(row==null)return null;
        var g=row.Game;
        if(row.Finding==SetupFinding.StoreConflict)return new GameGuidance(1,"Check launcher folders",row.Detail,
            "Play and automatic setup are on hold.","Conflicting registrations","Check store registrations");
        if(row.Finding==SetupFinding.StoreChanged)return new GameGuidance(1,"Rescan library",row.Detail,
            "Play is paused until the installation is verified again.","Registration mismatch","Store registration changed");
        if(g==null||g.BrowseOnly||g.Desktop||row.Finding==SetupFinding.Stale||row.Finding==SetupFinding.Pending)return null;
        if(g.RecompListing&&g.Deferred)return new GameGuidance(2,"Review location",
            "The launcher lists a shared or unmanaged folder.",
            "Use a dedicated folder in RecompLauncher and rescan. Automatic changes are held.","Location only");
        if(g.Deferred)return new GameGuidance(2,"Check drive","Only a cached listing is available.",
            "Reconnect the library before checking its setup.","Incomplete scan","Drive not scanned");
        if(g.Ambiguous&&g.Info!=null&&g.Info.DuplicateRecord)
            return new GameGuidance(1,"Check Steam library","Steam lists more than one launch record for this game.",
                "Wait for Steam to finish updating, then rescan. Automatic changes are on hold.","Conflicting records","Steam records conflict");
        if(g.Gap!=null&&!g.Ambiguous)
            return new GameGuidance(1,g.Gap.Action,g.Gap.Reason,g.Gap.Next,"Incomplete scan",g.Gap.Title);
        if(g.Ambiguous||g.Incomplete||g.ReviewLaunch||g.RecompCrash||g.RecompListing)
            return new GameGuidance(1,g.Ambiguous?"Identify install":"Review game files",
                g.Ambiguous?"The game path is ambiguous.":g.Incomplete?"The scan could not read every file.":row.Detail,
                "Check the launcher and refresh before making changes.","Needs verification",g.Ambiguous?"Install path unclear":g.Incomplete?"Some files unreadable":null);
        if(row.Finding==SetupFinding.Conflict)
            return new GameGuidance(1,"Choose one generator",row.Detail,
                "Review both paths to avoid stacking generators. Active output is unknown.","Settings conflict");
        if(g.Scaling!=null&&g.Scaling.AutomaticRisk)
            return new GameGuidance(1,"Review Auto Scale",row.Detail,
                "Direct launch is on hold. Check the default and game profiles, then press F5.","Automatic rule needs review");
        if(row.Finding==SetupFinding.RecoveryHeld)
            return new GameGuidance(1,"Review Game setup",row.Detail,
                "Check for another generator before restoring a rule. Active output is unknown.","Restore held","Switch interrupted");
        // Avoid asking to overturn a choice, duplicate an active repair or
        // sell verification of a saved profile as a performance improvement.
        if(g.ManualStatus!=""||g.TuningPaused||g.FGEditsPaused||g.FGState==FgSetting.Preserved||pending)return null;
        if(row.Finding==SetupFinding.AutomaticHold)
            return g.SetupBlocked==Game.SetupBlock.LargeFile?
                new GameGuidance(2,"Review manually",row.Detail,
                    "Open Game setup to review the executable. Output remains unknown.","Last setup check","Manual review needed"):
                new GameGuidance(1,"Rescan library",row.Detail,
                    "Let any update finish, then press F5 before changing settings.","Last setup check","Executable changed");
        if(row.Finding==SetupFinding.ProfileDeferred)
            return new GameGuidance(2,"Rescan after exit",row.Detail,
                "When you finish playing, exit Lossless Scaling from the tray and press F5.","Last check","Helper was open");
        if(row.Finding==SetupFinding.Unreadable)
            return new GameGuidance(2,"Check file access",row.Detail,"Close the game and retry before changing settings.","Read failed","Settings unreadable");
        if(row.Finding==SetupFinding.CheckInGame)
            return new GameGuidance(2,"Check FG in game",row.Detail,
                "Confirm the in-game choice before using external scaling.","Settings unverified");
        if(g.RuleChanged||g.ReviewScaling)
            return new GameGuidance(2,"Review scaling rule",row.Detail,"Check the exact executable to prevent a wrong match.","Profile check");
        if(g.Blocked||g.Info.Protected||g.Info.NeedsNetwork||g.Info.Multiplayer)return null;
        if(row.Group==SetupGroup.Play){
            if(g.Scaling!=null&&g.Scaling.NeedsProof)
                return new GameGuidance(3,"Identify renderer","The saved rule has no confirmed renderer.",
                    "Play from the launcher so Game watch can match the game window.","Missing evidence","Renderer unconfirmed");
            if(g.FGState==FgSetting.WaitingFile)
                return new GameGuidance(3,"Check graphics settings","No supported settings file was found.",
                    "Save graphics options in game and exit to let FrameDeck check the switch.","File check");
        }
        if(row.Finding==SetupFinding.SwitchOff)
            return new GameGuidance(2,"Review FG switch","The supported switch is off.",
                "Check the saved setting before enabling a second generator.","File check");
        return null;
    }
    static string RouteLabel(SetupResult row){
        var g=row.Game;
        if(row.Group==SetupGroup.Review||g.Deferred||g.Ambiguous||g.Incomplete)return row.Title;
        if(g.SavedChoice==ScalingChoice.PreferGame&&g.Scaling==null)return "In-game controls  ·  Manual";
        if(row.Group!=SetupGroup.Configured)return row.Title;
        switch(RouteFor(row)){
            case Coverage.External:return row.ProfileOnly?"LSFG profile only":"LSFG  ·  Optical flow";
            case Coverage.Encore:return "Encore  ·  FG saved";
            case Coverage.InGame:return g.Recomp?"Built-in FG selected":"Native DLSS FG saved";
            default:return row.Title;
        }
    }
    void GuidancePanel(Game g){
        var row=LibrarySetup(g);
        var suggestion=Guidance(row,steamWatch!=null&&g.Install!=null&&steamWatch.Notice(g.Install.Key)!=null);
        var block=Stack();
        var panel=Put(below,Box(block,16,InkBrush("#142637"),12));
        panel.BorderBrush=InkBrush("#2B4657");panel.BorderThickness=new Thickness(1);
        string title=suggestion==null?RouteLabel(row):suggestion.Action;
        Put(block,Txt(title,17,White,true));
        var note=Put(block,Txt(suggestion==null?g.ManualStatus!=""?"Manual choice preserved. "+g.ManualStatus+".":
            row.Group==SetupGroup.Configured?"Saved configuration. No current output measurement.":row.Detail:
            suggestion.Help,13,Muted));
        note.Margin=new Thickness(0,5,0,0);
        if(suggestion!=null){
            var go=Put(block,Btn(g.RecompListing?"View launchers":g.Deferred?"Manage libraries":"Review game setup","\uE970",()=>{
                if(g!=Selected||busy||diskStopped||checkingLaunch)return;
                if(g.RecompListing)Navigate(1);else if(g.Deferred)ChooseDrives();else Section(SetupTab);
            },false,true));
            go.Foreground=Purple;go.HorizontalAlignment=HorizontalAlignment.Left;go.Padding=new Thickness(0,4,0,0);
            AutomationProperties.SetHelpText(go,suggestion.Help);
        }
        Gap(below,12);
    }
}
