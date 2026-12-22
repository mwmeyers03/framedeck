using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

// Presentation only. A match is evidence about configuration, never output.
enum Coverage { InGame, External, Encore, Unknown, Manual, EncoreFiles, EncoreCheck, OpticalRule, ProfileOnly, All }

partial class Game {
    internal ScalingChoice SavedChoice;
    internal void ReadChoiceStatus(string home){
        SavedChoice=ScalingChoice.Auto;
        if(!BrowseOnly&&!Desktop&&!String.IsNullOrEmpty(AppId)&&AppId.All(c=>c>='0'&&c<='9'))
            SavedChoice=AutoInstall.Choice(home,this,Scaling==null?Exe:Scaling.File);
    }
    internal string ManualStatus {
        get{
            string label=SavedChoice==ScalingChoice.PreferExternal?"Keep LSFG":
                SavedChoice==ScalingChoice.PreferGame?"In-game controls  ·  Manual":
                SavedChoice==ScalingChoice.PathChanged?"Saved path changed":
                SavedChoice==ScalingChoice.Paused?"Setup paused":"";
            string graphics=FGEditsPaused?"DLSS FG edits paused":FGState==FgSetting.Preserved?"Graphics choice preserved":"";
            return label!=""&&graphics!=""?label+"  ·  "+graphics:label+graphics;
        }
    }
}

partial class AutoInstall {
    internal static bool CanPauseSetup(Game g){
        uint id;
        return g!=null&&SetupResult.Include(g)&&!g.Desktop&&!g.Deferred&&!g.BrowseOnly&&!g.Ambiguous&&
            !g.Incomplete&&!g.ReviewLaunch&&!g.HasEncore&&!g.ListedManaged&&g.Current==0&&
            g.Install!=null&&g.Install.Id==g.AppId&&g.Info.Id==g.AppId&&UInt32.TryParse(g.AppId,out id)&&
            id>0&&id.ToString()==g.AppId&&g.Root!=null&&String.Equals(g.Root,g.Install.Root,StringComparison.OrdinalIgnoreCase);
    }
    // Capture before the dialog. Never clear a replacement choice made
    // while the user was reading it. Oversized legacy preferences retain
    // the existing explicit backup-and-reset flow.
    internal static Action PrepareResume(string home,Game g){
        var file=HoldPath(home,g);
        var saved=ReadChoice(file,true);
        if(saved==null)throw new IOException("Preference changed. Refresh Game setup.");
        return ()=>ReplaceChoice(file,saved,null);
    }
    internal static void PauseSetup(string home,Game g,string key){
        if(!CanPauseSetup(g)||g.Install.Key!=key||Package.Managed(g)||RuntimeSet.Active(g))
            throw new IOException("Game details changed. Rescan before pausing setup.");
        g.Install.RequireCurrent(g);
        // Create only. A newer choice, old opt-out or unrecognized hold wins.
        ReplaceChoice(HoldPath(home,g),null,PauseBytes);
    }
}

partial class Deck {
    Coverage coverageFilter=Coverage.All;
    static readonly string[] coverageNames={"In-game FG","LSFG fallback","Encore FG","Unverified","Manual choices","Encore installed","Encore to check","LSFG rule linked","LSFG profile only"};
    static readonly string[] coverageHints={
        "A supported in-game setting is saved. Check the game’s own overlay during play.",
      "All matching optical-flow profiles, including profile-only matches. Capture and generated FPS are unknown.",
        "Encore and a saved FG request were found. Check the Session report after play.",
        "No confirmed setup route. Open Guide for missing evidence and safe next steps.",
        "Saved preferences and setup holds overlap the other groups. Review them in Game setup.",
        "Every Encore installation in Library. Check the status on each game before relying on FG.",
        "Encore is installed. A saved FG request could not be verified. Review each game’s next step.",
      "A rule matches the renderer. Startup and capture still need an in-game check.",
      "These profiles need a manual check. Open Guide for the reason before using LSFG."
    };
    static Coverage RouteFor(SetupResult item){
        if(item.Group!=SetupGroup.Configured)return Coverage.Unknown;
        var g=item.Game;
      if(item.Optical==EnhancementSignal.Saved||item.ProfileOnly){
        var link=g.Scaling;
        if(link==null||!link.Matched||link.Issue!=""||link.NeedsProof||String.IsNullOrWhiteSpace(link.File)||
            g.RuleChanged||EnhancementEvidence.Overlapping(g)||!item.ProfileOnly&&(link.ManualOnly||!link.Ready||g.UnresolvedLoader))
          return Coverage.Unknown;
        return Coverage.External;
      }
      if(g.Scaling!=null)return Coverage.Unknown;
        if(g.Recomp&&g.RecompMode=="native")return Coverage.InGame;
        if(g.FGState!=FgSetting.Saved)return Coverage.Unknown;
        return g.HasEncore?Coverage.Encore:Coverage.InGame;
    }
    static bool Covers(SetupResult item,Coverage group){
        if(group==Coverage.EncoreFiles)return EncoreInstalled(item.Game);
        if(group==Coverage.EncoreCheck)return EncoreInstalled(item.Game)&&RouteFor(item)!=Coverage.Encore;
      if(group==Coverage.ProfileOnly||group==Coverage.OpticalRule)
        return RouteFor(item)==Coverage.External&&item.ProfileOnly==(group==Coverage.ProfileOnly);
        return group==Coverage.All||(group==Coverage.Manual?item.Game.ManualStatus!="":RouteFor(item)==group);
    }
    // File inventory is independent of the mutually exclusive setup routes.
    // Count the same games as the Library filter, even during a setup hold.
    static bool EncoreInstalled(Game g){return SetupResult.Include(g)&&g.HasEncore;}
    sealed class EncoreTotals {
        internal int Installed,Saved;
        internal int Pending {get{return Installed-Saved;}}
        internal void Count(SetupResult item,Coverage route){
            if(!EncoreInstalled(item.Game))return;
            Installed++;
            if(route==Coverage.Encore)Saved++;
        }
        internal string Label {get{return "Encore   ·   "+Installed+" installed   /   "+Saved+" FG saved";}}
    }
    SetupResult LibrarySetup(Game g){
        var notice=g.Install==null||steamWatch==null?null:steamWatch.Notice(g.Install.Key);
        return SetupResult.Describe(g,Hardware.Current,notice,failedChecks.Contains(g));
    }
    bool LibraryConfigured(Game g){
        return SetupResult.Include(g)&&RouteFor(LibrarySetup(g))!=Coverage.Unknown;
    }
    void UpdateLibraryEncore(){
        var link=Get<Button>("libraryEncore");
        if(busy||diskStopped||!inventoryLoaded){ShowPart(link,false);return;}
        var totals=new EncoreTotals();
        foreach(var g in games){
            if(!EncoreInstalled(g)){g.ShowEncore(null);continue;}
            var entry=LibrarySetup(g);
            g.ShowEncore(entry);
            totals.Count(entry,RouteFor(entry));
        }
        ShowPart(link,totals.Installed!=0);
        string label=totals.Label;
        if(AutomationProperties.GetName(link)==label)return;
        link.Content=label+"   ›";
        AutomationProperties.SetName(link,label);
        var help="All libraries, before search. Review "+totals.Pending+" without a verified FG request in Health.";
        link.ToolTip=help;AutomationProperties.SetHelpText(link,help);
    }
    Action<int[],bool> CoverageBreakdown(WrapPanel parent,string heading,Coverage[] routes,string[] captions,bool detail,Action<Coverage> chooseCoverage){
      var band=Put(parent,Stack(true));
      band.Margin=new Thickness(0,7,14,0);
      var title=Put(band,Txt(heading,13,Purple,true));
      title.Margin=new Thickness(0,4,10,0);
      var links=new List<Button>();
      foreach(var filter in routes){
        var route=filter;
        var link=Put(band,Btn("",null,delegate{
          if(globalBody.IsAncestorOf(band)&&band.Visibility==Visibility.Visible)chooseCoverage(route);
        },false,true,coverageHints[(int)route]));
        link.Padding=new Thickness(9,3,9,3);link.Margin=new Thickness(0,0,6,0);link.MinHeight=26;
        AutomationProperties.SetHelpText(link,coverageHints[(int)route]);
        links.Add(link);
      }
      return (counts,show)=>{
        ShowPart(band,show);
        for(int i=0;i<links.Count;i++){
          var link=links[i];bool active=detail&&coverageFilter==routes[i];
          string caption=routes[i]==Coverage.OpticalRule&&counts[i]==1?"rule linked":captions[i];
          string label=counts[i]+" "+caption;
          link.Content=label+"   ›";link.Background=active?Purple:Surface;
          link.Foreground=active?Dark:i==links.Count-1&&counts[i]>0?Amber:White;
          AutomationProperties.SetName(link,heading+" "+label);
          AutomationProperties.SetItemStatus(link,active?"Selected":"");
        }
      };
    }
    void OpenCoverage(Coverage group){
        if(busy||diskStopped||checkingLaunch)return;
        coverageFilter=group;
        healthGroup=-1;healthOffset=0;healthQuery="";
        Navigate(HealthPage);
    }
    Action<IEnumerable<SetupResult>> CoverageBar(StackPanel parent,Action<Coverage> choose,bool detail,TextBlock summary=null){
        var strip=Put(parent,new UniformGrid{Columns=5,Margin=new Thickness(-4,0,-4,0)});
        var stripe=Put(parent,new Grid{Height=4,Margin=new Thickness(0,7,0,0)});
        var buttons=new List<Button>();
        var counts=new List<TextBlock>();
        Brush[] colors={Green,InkBrush("#7FCEFF"),Purple,Amber,InkBrush("#F3ADCE")};
        string[] icons={"\uE7FC","\uE7F4","\uE945","\uE9CE","\uE713"};
        for(int i=0;i<colors.Length;i++){
            var route=(Coverage)i;
            var b=Put(strip,Btn("",null,()=>choose(route),false,false,coverageHints[i]));
            b.Padding=new Thickness(9,6,9,6);b.Margin=new Thickness(4,0,4,0);
            b.Background=Gradient("#202636","#161B27");
            var line=Stack(true);
            var symbol=Put(line,Glyph(icons[i],16,colors[i]));symbol.Margin=new Thickness(0,0,9,0);
            counts.Add(Put(line,Txt("",21,colors[i],true)));
            var label=Put(line,Txt(coverageNames[i],13,White,true));label.Margin=new Thickness(8,0,0,0);
            if(i==4)label.Text="Manual";
            b.Content=line;buttons.Add(b);
            if(i<4){
                stripe.ColumnDefinitions.Add(new ColumnDefinition());
                var part=Put(stripe,new Border{Background=colors[i],CornerRadius=new CornerRadius(2),Margin=new Thickness(0,0,2,0),ToolTip=coverageNames[i]});
                Grid.SetColumn(part,i);
            }
            AutomationProperties.SetHelpText(b,coverageHints[i]);
        }
      var bands=Put(parent,new WrapPanel());
      var encore=CoverageBreakdown(bands,"Encore",new[]{Coverage.EncoreFiles,Coverage.Encore,Coverage.EncoreCheck},
        new[]{"installed","FG saved","to check"},detail,choose);
      var optical=CoverageBreakdown(bands,"LSFG",new[]{Coverage.OpticalRule,Coverage.ProfileOnly},
        new[]{"rules linked","profile only"},detail,choose);
        return entries=>{
            var totals=new EncoreTotals();
            int[] values=new int[buttons.Count];
        int profiles=0;
            foreach(var item in entries){
                var route=RouteFor(item);
                totals.Count(item,route);
          values[(int)route]++;
          if(route==Coverage.External&&item.ProfileOnly)profiles++;
                if(Covers(item,Coverage.Manual))values[(int)Coverage.Manual]++;
            }
        encore(new[]{totals.Installed,totals.Saved,totals.Pending},totals.Installed>0);
        int external=values[(int)Coverage.External];
        optical(new[]{external-profiles,profiles},external>0);
            if(summary!=null){
                int linked=values[(int)Coverage.InGame]+values[(int)Coverage.Encore]+external-profiles;
                int unknown=values[(int)Coverage.Unknown];
                summary.Text=linked+profiles+unknown==0?"No game setups to inspect. Choose Manage libraries in the Play menu.":
                    "Saved or linked "+linked+"   ·   Profile only "+profiles+"   ·   Unverified "+unknown+
                    "   ·   Manual choices overlap. Check output in game.";
            }
            for(int i=0;i<values.Length;i++){
                if(i<4)stripe.ColumnDefinitions[i].Width=new GridLength(values[i],GridUnitType.Star);
                bool selected=detail&&(int)coverageFilter==i;
                var b=buttons[i];
                counts[i].Text=values[i].ToString();
                b.BorderBrush=selected?colors[i]:LineColor;
                AutomationProperties.SetName(b,"Coverage "+coverageNames[i]+", "+values[i]);
                AutomationProperties.SetItemStatus(b,selected?"Selected":"");
            }
        };
    }

    static string EvidenceFiles(Game g){
        if(g.Deferred)return "Cached listing only. Select its drive to inspect the installation.";
        if(g.Ambiguous)return "Multiple installations match. Verify the game folder before making changes.";
        if(g.Incomplete)return "File access or installation checks are incomplete. Check the drive and game files.";
        if(g.Recomp)return "The launcher supplies this game’s graphics mode.";
        if(g.FoundFG)return g.FGPair?"DLSS FG and Streamline files found. A file pair cannot establish activation.":
            "DLSS FG file found without a unique Streamline pair. Check the game’s graphics options.";
        if(g.FoundSR)return "DLSS upscaling files found. This does not establish frame generation.";
        return "No DLSS FG file found. Check for other built-in options in the graphics menu.";
    }
    static string OutputStep(SetupResult item){
        switch(RouteFor(item)){
            case Coverage.External:return item.ProfileOnly?item.ProfileCheck:"Use borderless or windowed mode. Turn off other generators and compare the base and output counters in the Lossless Scaling overlay during motion.";
            case Coverage.InGame:return "Keep external scaling off. Compare base and generated counters in the game’s overlay during motion, if available.";
            case Coverage.Encore:return "Play an offline scene, then open Session report and check for focused samples from that launch.";
            default:return "Resolve setup warnings first. Check one generator in a moving scene. An FPS target or upscaling option cannot confirm output.";
        }
    }
    static string NextStep(SetupResult item){
        var g=item.Game;
        if(g.Deferred||g.Incomplete||g.Ambiguous)return null;
        if(g.FGState==FgSetting.Conflict||EnhancementEvidence.Overlapping(g))
            return "Choose one generator. If you keep in-game FG, remove or disable the matching Auto Scale rule. Close the game before changing settings.";
        if(g.RuleChanged)return "Compare the executable and target in Lossless Scaling. Check LSFG again after saving. Use F5 to load intentional changes.";
        if(g.ReviewScaling)return "Check the exact game executable in the saved Auto Scale rule. Resolve duplicate paths before you save or switch generators.";
        if(g.Blocked||g.Info.Protected||g.Info.Multiplayer||g.Info.NeedsNetwork)return "Check the publisher’s rules before using an external tool. Leave in-game mods off.";
      if(item.ProfileOnly&&g.ManualStatus=="")return "Check for other generators first. Leave automatic settings unchanged until you verify the rule.";
        if(g.ManualStatus!="")return null;
        if(EncoreInstalled(g)){
            if(item.Group==SetupGroup.Play&&g.FGState==FgSetting.WaitingFile)
                return "Save your graphics preferences and exit. With automatic edits on, Game watch checks for a supported FG switch. If still missing, use Check DLSS settings in Health.";
            if(GraphicsSwitch.CheckInGame(g)&&item.Detail==GraphicsSwitch.RebirthGuide)
                return "Keep LSFG and driver generation off. In an offline scene, check the game’s FG option and Encore overlay. Do not add a second generator.";
            if(item.Group==SetupGroup.Review&&g.Preference!=null&&g.Preference.ReaderIssue!=""&&item.Detail==g.Preference.ReaderIssue)
                return "Keep other generators off. Check the in-game setting and review the override in Game setup before retrying.";
        }
        if(item.Group==SetupGroup.Other&&g.CanSelectExternal&&!g.UnresolvedLoader&&!Hardware.Current.AvoidExternal(g))
            return "Check the game’s own generator first. If none is available, review the LSFG executable and target in Game setup. Disable other generators before enabling scaling.";
        return null;
    }
    StackPanel GameGuide(HealthEntry entry){
        var item=entry.Setup;
        var g=item.Game;
        var panel=Stack();
        Divider(panel,12);
        Action<string,string> fact=(label,value)=>{
            var line=new DockPanel();
            var title=Put(line,Txt(label,13,Purple,true));title.Width=156;
            Put(line,Txt(value,13,White));Put(panel,line);Gap(panel,8);
        };
        var step=NextStep(item);
        if(step!=null)fact("Next step",step);
        fact("Files",EvidenceFiles(g));
        var route=RouteFor(item);
        if(route==Coverage.External){
            var link=g.Scaling;
            fact("Matched profile",(link.Shared?"Shared":"Individual")+"  ·  "+Path.GetFileName(link.File)+
                (link.Target>0?"  ·  "+link.Target+" FPS target":"")+(link.ExternalOnly?"  ·  External only":""));
        }
        if(g.ManualStatus!="")fact("Your choice",g.ManualStatus+". Review in Game setup before resuming automatic changes.");
        if(g.CanUndoFG)fact("Recovery","Undo DLSS FG can restore the backed-up preference and pause further edits.");
        if(g.RestoreOriginals)fact("Recovery","Review Restore originals in Game setup before launching.");
        fact("Output unverified",OutputStep(item));
        var actions=Put(panel,new WrapPanel());
        Action<string,Action> add=(label,action)=>{
            var b=Put(actions,Btn(label,null,()=>{
                if(page!=HealthPage||busy||checkingLaunch||diskStopped||auditToken!=null||!games.Contains(g)||
                    !entry.Current(this,DateTime.UtcNow)||!entry.SameInstallation(this)){
                    Notify("Setup changed or a check is running. Refresh Health before continuing.");return;
                }
                action();
            }));
            AutomationProperties.SetName(b,label+" for "+g.Name+entry.Installation);
            b.Margin=new Thickness(0,3,8,0);
        };
        if(g.Deferred)add("Manage libraries",ChooseDrives);
        else{
            if(g.Scaling!=null&&!g.HasEncore&&!g.ReviewLaunch&&!g.Ambiguous&&!g.Incomplete&&g.Install!=null)
                add("Review LSFG",()=>{
                    ShowGame(g,SetupTab);
                    if(page==0&&Selected==g&&lsfg.Enabled&&!homePreview)OpenLossless(null,null);
                });
            if(UsableEncore(g))add("Session report",()=>ShowGame(g,3));
            if(AutoInstall.CanPauseSetup(g)&&g.SavedChoice==ScalingChoice.Auto)
                add("Pause setup",()=>PauseFromHealth(entry));
            if(g.ManualStatus!="")add("Review choices",()=>ShowGame(g,SetupTab));
            if(entry.Pending)add("Watch settings",()=>OpenSettings(0));
        }
        return panel;
    }
    void PauseFromHealth(HealthEntry entry){
        var g=entry.Setup.Game;
        if(homePreview||polling||WatchPlaying){Notify("Wait for the game and current check to finish.");return;}
        if(!Confirm(g,"Pause automatic setup for this title across updates? This saves a FrameDeck preference only. Existing game files and Lossless Scaling rules stay in place and can still run. Use Resume auto or Clear choice in Game setup to reverse this."))return;
        if(page!=HealthPage||busy||checkingLaunch||diskStopped||auditToken!=null||polling||WatchPlaying||
           !games.Contains(g)||!entry.Current(this,DateTime.UtcNow)||!entry.SameInstallation(this)){
            Notify("Setup changed. Review the game again.");return;
        }
        try{
            AutoInstall.PauseSetup(Home,g,entry.Row.Build);
            g.ReadChoiceStatus(Home);
            Notify("Automatic setup paused for "+g.Name+". Review it under Manual.");
        }catch(Exception ex){
            if(Game.DiskFault(ex)){HaltMonitoring();return;}
            Notify("Could not pause setup. "+ex.Message);
        }
        if(refreshAfterAudit!=null)refreshAfterAudit();
    }
}
