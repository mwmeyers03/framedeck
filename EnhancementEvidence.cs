using System;

// Scan evidence only. No file reads, launch permission or inferred frame counts.
// A profile and a game switch describe independent inputs, never capture.
enum EnhancementSignal { Unknown, FileHint, Off, Saved, ProfileOnly }

enum EnhancementSource { Unknown, NativeSwitch, OpticalProfile }

interface IEnhancementReader {
    EnhancementSource Source {get;}
    int Version {get;}
    EnhancementSignal Read(Game game,Hardware gpu);
}

sealed class NativeSwitchReader : IEnhancementReader {
    public EnhancementSource Source {get{return EnhancementSource.NativeSwitch;}}
    public int Version {get{return 1;}}
      internal static bool SupportsSwitch(Game g) {
        return !g.HasEncore&&!g.Recomp&&!g.OtherGenerator&&!g.UnresolvedLoader&&!g.ListedManaged&&GameFrameSettings.Known(g);
      }
    public EnhancementSignal Read(Game g,Hardware gpu) {
        if(!SupportsSwitch(g))return g.FoundFG?EnhancementSignal.FileHint:EnhancementSignal.Unknown;
        if(g.FGState==FgSetting.Ready)return EnhancementSignal.Off;
        if(g.FGState==FgSetting.Saved&&gpu.Native&&GameFrameSettings.SupportsGamePath(g,gpu))
            return EnhancementSignal.Saved;
        return g.FoundFG?EnhancementSignal.FileHint:EnhancementSignal.Unknown;
    }
}

sealed class OpticalProfileReader : IEnhancementReader {
    public EnhancementSource Source {get{return EnhancementSource.OpticalProfile;}}
    public int Version {get{return 1;}}
    public EnhancementSignal Read(Game g,Hardware gpu) {
        var link=g.Scaling;
        if(link==null||!link.Matched||link.Issue!=""||link.NeedsProof||String.IsNullOrWhiteSpace(link.File))
            return EnhancementSignal.Unknown;
        if(!link.Ready||link.ManualOnly||gpu.AvoidExternal(g)||g.UnresolvedLoader)
            return EnhancementSignal.ProfileOnly;
        return EnhancementSignal.Saved;
    }
}

struct EnhancementEvidence {
    static readonly IEnhancementReader native=new NativeSwitchReader(),optical=new OpticalProfileReader();
    internal const string Overlap="Two generation paths";
    internal const string ResolveOverlap="An LSFG rule may overlap with another generator. Check the in-game setting and Auto Scale. Keep only one active.";
    internal const string UnavailableTitle="Recheck FG support";
    internal const string UnavailableDetail="FrameDeck could not verify both settings readers. Rescan before choosing a generator.";
    internal const string UnknownAuto="A default or unrecognized Auto Scale rule may enable frame generation. Check Lossless Scaling, keep one generator enabled, then press F5.";
    internal const string ChangedAuto="An automatic scaling rule now matches this game. Check Auto Scale and press F5 before launching.";
    internal static string LaunchHold(Game g){
        if(g==null)return null;
        if(Overlapping(g))return ResolveOverlap;
        if(g.FGState==FgSetting.Conflict&&(g.Scaling!=null||!String.IsNullOrEmpty(g.External)))
            return "Check the conflicting in-game settings and Auto Scale. Keep only one generator enabled, then press F5.";
        if(g.Scaling!=null&&g.Scaling.AutomaticRisk)
            return String.IsNullOrEmpty(g.Scaling.Issue)?UnknownAuto:g.Scaling.Issue;
        return null;
    }
    internal static void RequireSafeLaunch(Game g){
        string hold=LaunchHold(g);
        if(hold!=null)throw new System.IO.IOException(hold);
    }
    internal static string ConflictDetail(Game g){
        return ResolveOverlap+(g.ReviewScaling?"\nProfile check   ·   "+g.Scaling.Issue:"");
    }
    // This contract describes settings only. Neither provider can attest to output.
    static bool Accepts(IEnhancementReader reader,EnhancementSource source){
        return reader!=null&&reader.Source==source&&reader.Version==1;
    }
    internal readonly bool Checked,Unavailable;
    internal string NativeLabel { get {
        return Native==EnhancementSignal.Saved?"Requested in game":
            Native==EnhancementSignal.Off?"Game switch off":
            Native==EnhancementSignal.FileHint?"Files found · support unverified":"No verified switch";
    }}
    internal string OpticalLabel { get {
        return Optical==EnhancementSignal.ProfileOnly?"Profile only · check manually":
            Optical==EnhancementSignal.Saved?"Profile matched · capture unknown":"No verified profile";
    }}
    internal bool HasDetails {get{return Checked&&(Native!=EnhancementSignal.Unknown||Matched);}}
    internal readonly EnhancementSignal Native,Optical;
    internal readonly bool Conflict;
    internal bool Matched { get { return Optical==EnhancementSignal.Saved||Optical==EnhancementSignal.ProfileOnly; } }

    internal static bool Overlapping(Game g){
        return g!=null&&(!String.IsNullOrEmpty(g.External)||g.Scaling!=null)&&
            (g.FGState==FgSetting.Saved||g.OtherGenerator||g.HasEncore||g.ListedManaged||g.Recomp&&g.RecompMode=="native");
    }
    internal EnhancementEvidence(Game g,Hardware gpu):this(g,gpu,native,optical){}
    internal EnhancementEvidence(Game g,Hardware gpu,IEnhancementReader gameSwitch,IEnhancementReader profile){
        Native=Optical=EnhancementSignal.Unknown;
        Checked=Unavailable=Conflict=false;
        if(g==null||g.Info==null||g.Info.DuplicateRecord||g.Ambiguous||g.Incomplete||g.Deferred||g.BrowseOnly)return;
        // An invalid LSFG rule can itself be the result of another generator being present.
        Conflict=Overlapping(g);
        if(Conflict||gpu==null||gpu.Uncertain||g.RestoreOriginals||g.ReviewTrial||gpu.ReviewMod(g)||
            g.RecompCrash||g.RuleChanged||g.ReviewScaling||g.FGState==FgSetting.Conflict||g.Preference!=null&&
            (!String.IsNullOrEmpty(g.Preference.ReaderIssue)||g.Preference.State!=g.FGState))return;
        EnhancementSignal a,b;
        try {
            if(!Accepts(gameSwitch,EnhancementSource.NativeSwitch)||!Accepts(profile,EnhancementSource.OpticalProfile)){
                Unavailable=true;
                return;
            }
            a=gameSwitch.Read(g,gpu);
            b=profile.Read(g,gpu);
        } catch(Exception ex){
            if(Game.DiskFault(ex)||!(ex is FormatException||ex is NotSupportedException))throw;
            Unavailable=true;
            return;
        }
        bool validNative=a==EnhancementSignal.Unknown||a==EnhancementSignal.FileHint&&g.FoundFG||
            a==EnhancementSignal.Off&&g.FGState==FgSetting.Ready&&NativeSwitchReader.SupportsSwitch(g)||
            a==EnhancementSignal.Saved&&gpu.Native&&g.FGState==FgSetting.Saved&&!g.HasEncore&&!g.Recomp&&
            !g.ListedManaged&&GameFrameSettings.SupportsGamePath(g,gpu);
        bool validOptical=b==EnhancementSignal.Unknown||
            (b==EnhancementSignal.ProfileOnly||b==EnhancementSignal.Saved)&&g.Scaling!=null&&g.Scaling.Matched&&
            !g.Scaling.NeedsProof&&!String.IsNullOrWhiteSpace(g.Scaling.File)&&
            (b!=EnhancementSignal.Saved||g.Scaling.Ready&&!g.Scaling.ManualOnly&&!gpu.AvoidExternal(g)&&!g.UnresolvedLoader);
        if(!validNative||!validOptical||a==EnhancementSignal.Saved&&b!=EnhancementSignal.Unknown){
            Unavailable=true;
            return;
        }
        Native=a;
        Optical=b;
        Checked=true;
    }

    internal CheckReport.Selection Selection(CheckReport.Selection route,bool held) {
        if(!Checked||Conflict||held)return CheckReport.Selection.Unknown;
        if(route==CheckReport.Selection.External&&!Matched)return CheckReport.Selection.Unknown;
        if(route!=CheckReport.Selection.External&&route!=CheckReport.Selection.InGame&&route!=CheckReport.Selection.Enhancement)
            return CheckReport.Selection.Unknown;
        bool? enabled=Native==EnhancementSignal.Saved?(bool?)true:Native==EnhancementSignal.Off?(bool?)false:null;
        var request=DiagnosticRules.Route.Resolve(enabled,Optical==EnhancementSignal.Saved,
            Native==EnhancementSignal.Saved,enabled.HasValue,false);
        if(route==CheckReport.Selection.InGame&&request=="NATIVE_REQUEST")return CheckReport.Selection.Native;
        if(route==CheckReport.Selection.External&&request=="FALLBACK_REQUEST")return CheckReport.Selection.Fallback;
        return route;
    }
}
