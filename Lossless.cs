using System;
using System.Collections.Generic;
using System.Diagnostics;
using C=System.Windows.Controls;
using Brush=System.Windows.Media.Brush;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Xml;
using System.Xml.Linq;

partial class Lossless {
#if FRAMEDECK_TEST
    public static readonly string FileName=Path.Combine(Path.GetTempPath(),"FrameDeck-LS-"+Guid.NewGuid().ToString("N"),"settings.xml");
#else
    public static readonly string FileName=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Lossless Scaling","settings.xml");
#endif
    readonly string path;
    readonly byte[] initial;
    string previous;byte[] written;
    internal bool Saved {get{return previous!=null;}}
    // LSFG 4 keeps the LSFG3Mode1 and LSFG3Target field names. The generator
    // belongs to the profile, so a target edit must never change its version.
    static bool SupportedFG(XElement p){
        string fg=Value(p,"FrameGeneration");
        return fg=="LSFG3"||fg=="LSFG4";
    }
    static string Model(XElement p){return Value(p,"FrameGeneration")=="LSFG4"?"LSFG 4":"LSFG 3";}
    static string AdaptiveLabel(XElement p,int fps){return (Value(p,"FrameGeneration")=="LSFG4"?"LSFG 4":"LSFG")+" Adaptive "+fps;}
    static void SelectFG(XElement p){
        string mode=Value(p,"FrameGeneration");
        if(SupportedFG(p))return;
        if(mode!=""&&!Equal(mode,"Off")&&mode!="LSFG2"&&mode!="LSFG1")
            throw new IOException("Unknown Lossless Scaling version. Profile preserved.");
        p.SetElementValue("FrameGeneration","LSFG3");
    }
    internal string RuleSnapshot(Game g){
        var rule=Own(g);
        return rule==null?null:rule.ToString(SaveOptions.DisableFormatting);
    }
    public bool Custom(Game g){
        var owned=Own(g);
        return AmbiguousAuto(g)||Auto(defaults)||ForGame(g).Any(x=>(Match(x,g)||Value(x,"Title")==Title(g))&&(x!=owned||!Auto(x)||!SupportedFG(x)||Value(x,"LSFG3Mode1")!="ADAPTIVE"||Value(x,"Path").Contains(";")));
    }
    // Read-only preflight. The real undo takes exclusive handles and revalidates both files.
    internal string ReviewRecovery(bool busy){
        if(busy)return DiagnosticRules.Recovery.Resolve(null,null,null,true,null);
        if(!Saved||written==null||initial==null)return "UNKNOWN";
        Game.CheckPath(Path.GetDirectoryName(path));
        if(!SteamInstall.Regular(path)||!SteamInstall.Regular(previous))return "UNKNOWN";
        using(var live=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
        using(var copy=new FileStream(previous,FileMode.Open,FileAccess.Read,FileShare.Read)){
            Compare.FileId id;
            if(!Compare.GetFileInformationByHandle(live.SafeFileHandle,out id)||id.links!=1||
                !Compare.GetFileInformationByHandle(copy.SafeFileHandle,out id)||id.links!=1)return "UNKNOWN";
            bool current=SameBytes(live,written),original=SameBytes(copy,initial);
            return DiagnosticRules.Recovery.Resolve(true,current,!current||!original,false,original);
        }
    }
    public void RevertLastSave(){RevertLastSave(null);}
    internal void RevertLastSave(Action recheck){
        if(previous==null)
            throw new IOException("Lossless Scaling settings changed. Original backup preserved.");
        RequireProfileIdle();
        CommitProfile(written,initial,true,recheck);
        written=null;previous=null;
    }
    readonly XDocument doc;
    readonly XElement profiles,defaults;
    static string Value(XElement p,string key){return (string)p.Element(key)??"";}
    static bool Auto(XElement p){return Value(p,"AutoScale").Equals("true",StringComparison.OrdinalIgnoreCase);}
    static bool Equal(string a,string b){return String.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
    static bool Match(XElement p,Game g){
        return MatchFilter(Value(p,"Path"),g);
    }
    static bool MatchFilter(string filter,Game g){
        foreach(string item in filter.Split(';')){
            string s=item.Trim().Trim('"').Replace('/','\\');
            if(s.Length==0)continue;
            if(Equal(s,g.Name)||Equal(s,g.Exe)||Equal(s,Path.GetFileName(g.Exe))||InRoot(s,g.Root))return true;
            bool wildcard=s.IndexOfAny(new[]{'*','?'})>=0;
            if(wildcard&&(Glob(s,g.Name)||FilterMatches(s,g.Exe)))return true;
            if((wildcard||!s.Contains("\\"))&&g.Root!=null&&g.RendererOptions().Any(path=>FilterMatches(s,path)))return true;
        }
        return false;
    }
    public static int Nominal(int rate){
        foreach(int hz in new[]{60,75,90,100,120,144,165,180,200,240,280,300,360,480,500,540,600})
            if(rate==hz-1)return hz;
        return rate;
    }
    // The helper saves on startup and while switching profiles. Never deny
    // it write or replacement access while observing its settings.
    internal static byte[] Snapshot(string path){
        Game.CheckPath(Path.GetDirectoryName(path));
        if(!SteamInstall.Regular(path))throw new IOException("Unsafe or unavailable Lossless Scaling settings file.");
        DateTime before=File.GetLastWriteTimeUtc(path);
        byte[] bytes;
        using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
            long length=stream.Length;
            if(length<=0||length>4194304)throw new IOException("Waiting for stable Lossless Scaling settings.");
            bytes=new byte[(int)length];
            for(int pos=0;pos<bytes.Length;){
                int n=stream.Read(bytes,pos,bytes.Length-pos);
                if(n==0)throw new IOException("Lossless Scaling settings changed during the read.");
                pos+=n;
            }
            if(stream.Length!=length)throw new IOException("Lossless Scaling settings changed during the read.");
        }
        if(before!=File.GetLastWriteTimeUtc(path))throw new IOException("Lossless Scaling settings changed during the read.");
        return bytes;
    }
    internal string SurveyStamp(){
        if(!survey)throw new InvalidOperationException("Launch checks require a read-only profile survey.");
        using(var stream=new MemoryStream(initial,false))return RuntimeSet.Sum(stream);
    }
    public Lossless(string file):this(file,ReadSettings(file)){}
    static byte[] ReadSettings(string path){
        if(!File.Exists(path))throw new IOException("Open Lossless Scaling once and save settings before using this feature.");
        Game.CheckPath(Path.GetDirectoryName(path));
        var info=new FileInfo(path);
        if(info.Length>4194304||(info.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("Unexpected Lossless Scaling settings file.");
        return Snapshot(path);
    }
    Lossless(string file,byte[] bytes){
        if(bytes.Length>4194304)throw new IOException("Lossless Scaling settings would be too large.");
        path=file;initial=bytes;
        using(var data=new MemoryStream(initial))
        using(var reader=XmlReader.Create(data,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,IgnoreWhitespace=true,MaxCharactersInDocument=4194304}))
            doc=XDocument.Load(reader);
        profiles=doc.Root.Element("GameProfiles");defaults=profiles==null?null:profiles.Elements("Profile").FirstOrDefault();
        if(doc.Root.Name!="Settings"||defaults==null||Value(defaults,"Path")!="")throw new IOException("Unsupported Lossless Scaling profiles.");
        CheckProfileFields();
        ExpandShared();
    }
    public string Shortcut {get{return (Value(doc.Root,"HotkeyModifierKeys").Replace(" "," + ")+" + "+Value(doc.Root,"Hotkey")).Trim(' ','+');}}
    static string Title(Game g){return "FrameDeck "+(g.Desktop?"Desktop":g.Launcher!=null?g.Platform:g.AppId)+" - "+g.Name;}
    XElement Own(Game g){
        if(AmbiguousAuto(g))return null;
        if(g.Deferred||g.Root==null)return null;
        string title=Title(g);
        foreach(var p in ForGame(g)){
            if(invalidRules!=null&&invalidRules.Contains(p))continue;
            string file=Value(p,"Path");
            if(!InRoot(file,g.Root)||!ExactFile(file))continue;
            if(Shared(p)){
                if(!sharedBlocked&&!g.Desktop&&!g.Ambiguous&&(g.Install!=null||g.QueuedForScaling!=null)&&
                    g.ScannedBinary(file)!=null)return p;
            }else if(Value(p,"Title")==title&&p.Elements("Title").Count()==1&&p.Elements("Path").Count()==1)
                return p;
        }
        return null;
    }
    internal string LauncherName(Game g){
        if(g.Launcher==null||g.Platform!="Epic"||g.Launcher.Id!=null||g.Exe==null)return g.Name;
        string prefix="FrameDeck Epic - ";
        var names=ForGame(g).Where(p=>Equal(Value(p,"Path"),g.Exe))
            .Select(p=>Value(p,"Title")).Where(t=>t.StartsWith(prefix,StringComparison.Ordinal)&&t.Length>prefix.Length&&t.Length<180).ToArray();
        return names.Length==1?names[0].Substring(prefix.Length):g.Name;
    }
    public string OwnedPath(Game g){var p=Own(g);return p==null?null:Value(p,"Path");}
    internal int? OwnedTarget(Game g){
        var p=Own(g);int fps;
        if(p==null||!SupportedFG(p)||Value(p,"LSFG3Mode1")!="ADAPTIVE"||
            !int.TryParse(Value(p,"LSFG3Target"),out fps)||fps<30||fps>600)return null;
        return fps;
    }
    // Surface external launcher profiles even if their game drive is excluded.
    // No executable checks or directory reads are made from a profile-only path.
    public void AddListings(System.Collections.Generic.List<Game> entries){
        foreach(var p in profiles.Elements("Profile").Skip(1)){
            if(invalidRules!=null&&invalidRules.Contains(p))continue;
            var name=System.Text.RegularExpressions.Regex.Match(Value(p,"Title"),@"^FrameDeck (Epic|GOG|Ubisoft|Twitch|Desktop|Xbox|Local|Shortcut|RecompLauncher) - (.+)$");
            string file=Value(p,"Path");
            if(!name.Success||!Auto(p)||!System.Text.RegularExpressions.Regex.IsMatch(file,@"^[A-Za-z]:\\[^:*?""<>|;]+\.exe$",System.Text.RegularExpressions.RegexOptions.IgnoreCase)||
                file.Contains("..")||file.Length>256||entries.Any(g=>!string.IsNullOrEmpty(g.Root)&&file.StartsWith(g.Root.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase)))continue;
            int fps;
            if(!int.TryParse(Value(p,"LSFG3Target"),out fps)||Value(p,"LSFG3Mode1")!="ADAPTIVE"||!SupportedFG(p))continue;
            string root=Path.GetDirectoryName(file);
            entries.Add(new Game{Desktop=name.Groups[1].Value=="Desktop",Name=name.Groups[2].Value,Root=root,Library=root,Deferred=true,External=AdaptiveLabel(p,fps),
                Features=name.Groups[1].Value+" profile",Reason="Listed from Lossless Scaling. Manage this external launcher profile in Lossless Scaling."});
        }
    }
    public string ProfileLabel(Game g){
        if(!g.Deferred&&AmbiguousAuto(g))return "";
        bool active,unknown;
        return ProfileLabel(g,out active,out unknown);
    }
    // Keep default and unsupported automatic rules out of coverage totals.
    // They still matter when launching, even if FrameDeck never starts LS.
    internal ScalingLink ProfileFor(Game g,out string label){
        bool active,unknown;
        if(!g.Deferred&&AmbiguousAuto(g)){
            label="";
            return new ScalingLink{AutomaticRisk=true}.Block(AmbiguousRule);
        }
        label=ProfileLabel(g,out active,out unknown);
        if(g.Deferred)return null;
        if(unknown)return new ScalingLink{AutomaticRisk=true}.Block(EnhancementEvidence.UnknownAuto);
        if(label=="")return null;
        var link=InspectLink(g);
        link.AutomaticRisk=active&&link.Issue!="";
        return link;
    }
    static bool PossibleGenerator(XElement profile){
        return Auto(profile)&&!Equal(Value(profile,"FrameGeneration").Trim(),"Off");
    }
    string ProfileLabel(Game g,out bool active,out bool unknown){
        active=false;
        unknown=!g.Deferred&&PossibleGenerator(defaults);
        foreach(var p in ForGame(g)){
            if(invalidRules!=null&&invalidRules.Contains(p))continue;
            string path=Value(p,"Path");
            if(!Auto(p))continue;
            if(!SupportedFG(p)){
                if(!g.Deferred&&g.Root!=null&&PossibleGenerator(p)&&Match(p,g))unknown=true;
                continue;
            }
            if(g.Deferred){
                if(string.IsNullOrEmpty(g.AppId)||string.IsNullOrEmpty(g.Library)||
                   !Value(p,"Title").StartsWith("FrameDeck "+g.AppId+" - ",StringComparison.Ordinal)||
                   !path.StartsWith(g.Library.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase))continue;
            }else if(g.Root==null||!Match(p,g))continue;
            active=true;
            int fps;
            if(Value(p,"LSFG3Mode1")=="ADAPTIVE"&&int.TryParse(Value(p,"LSFG3Target"),out fps))return AdaptiveLabel(p,fps);
            return Model(p);
        }
        if(!g.Deferred&&g.Install!=null&&ForGame(g).Any(p=>Auto(p)&&SupportedFG(p)&&Value(p,"Title")==Title(g)))
            return "LSFG path changed";
        return "";
    }
    public bool Enabled(Game g){return AmbiguousAuto(g)||Auto(defaults)||ForGame(g).Any(p=>Match(p,g)&&Auto(p));}
    public static bool Active(Game g){return File.Exists(FileName)&&new Lossless(FileName).Enabled(g);}
    public static void CheckConflict(Game g){
        if(Active(g))throw new IOException("Lossless Scaling Auto Scale matches this game. Remove or disable that profile and restart Lossless Scaling before enabling the mod.");
    }
    public string Status(Game g){
        if(AmbiguousAuto(g))return AmbiguousRule;
        var matched=ForGame(g).Where(x=>Match(x,g)).ToList();
        if(matched.Count>1)return "Multiple filters match. Check the profiles in Lossless Scaling.";
        var p=matched.FirstOrDefault()??defaults;
        bool adaptive=SupportedFG(p)&&Value(p,"LSFG3Mode1")=="ADAPTIVE";
        return (p==defaults?"Default profile":Shared(p)?"Shared games profile":"Game profile")+"   ·   "+(adaptive?Model(p)+" Adaptive   ·   "+Value(p,"LSFG3Target")+" FPS":"Check mode in Lossless Scaling")+"   ·   Auto Scale "+(Auto(p)?"on":"off");
    }
    // A filter can name a window or a process. A basename match is enough
    // to defer a restart. Never inspect another process to resolve its path.
    internal bool MayBeRunning(System.Collections.Generic.IEnumerable<string> processes){
        if(Auto(defaults)||globalUncertainty||uncertainFilters!=null)return true;
        return MayMatch(profiles.Elements("Profile").Skip(1).Where(Auto).Select(p=>Value(p,"Path")),processes);
    }
    internal static bool MayMatch(System.Collections.Generic.IEnumerable<string> filters,System.Collections.Generic.IEnumerable<string> processes){
        var names=new System.Collections.Generic.HashSet<string>(processes.Select(n=>n+".exe"),StringComparer.OrdinalIgnoreCase);
        foreach(string path in filters){
            bool any=false;
            foreach(string item in path.Split(';')){
                string filter=item.Trim().Trim('"').Replace('/','\\');
                if(filter.Length==0)continue;
                any=true;
                string pattern=filter.Substring(filter.LastIndexOf('\\')+1);
                if(pattern.Length>512||pattern.Length==0)return true;
                if(pattern.IndexOfAny(new[]{'*','?'})>=0){
                    if(names.Any(name=>Glob(pattern,name)))return true;
                    // Window title filters cannot be excluded by process name.
                    if(!pattern.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))return true;
                }else if(!pattern.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)||names.Contains(pattern))return true;
            }
            if(!any)return true;
        }
        return false;
    }
    internal static bool ActiveProfileRunning(){
        if(!File.Exists(FileName)||!Running("LosslessScaling"))return false;
        var ls=new Lossless(FileName);
        var all=Process.GetProcesses();
        try{return ls.MayBeRunning(all.Select(p=>p.ProcessName));}
        finally{foreach(var p in all)p.Dispose();}
    }
    // A running helper may own unsaved settings. Never close or restart it.
    internal const string ProfileWait="Lossless Scaling is open or starting. Profile edits wait for exit. When ready, exit from the tray and rescan.";
    internal sealed class ProfileBusy : IOException {
        internal ProfileBusy():base(ProfileWait){}
    }
    internal static void RequireProfileIdle(){
        if(ScalingApp.Pending||Running("LosslessScaling"))
            throw new ProfileBusy();
    }
#if FRAMEDECK_TEST
    [ThreadStatic] internal static bool FixtureHelperOpen;
#endif
    public static bool Running(string process){
#if FRAMEDECK_TEST
        if(process=="LosslessScaling")return FixtureHelperOpen;
#endif
        var list=Process.GetProcessesByName(process);
        foreach(var p in list)p.Dispose();return list.Length>0;
    }
    public static void CheckExe(Game g,string exe){
        if(String.IsNullOrEmpty(exe)||!Catalog.Under(exe,g.Root)||Game.ProtectionPath(Path.GetFullPath(exe).Substring(Path.GetFullPath(g.Root).Length))||
            !Equal(Path.GetExtension(exe),".exe")||exe.IndexOfAny(new[]{';','*','?'})>=0||
            !File.Exists(exe)||(File.GetAttributes(exe)&FileAttributes.ReparsePoint)!=0)throw new IOException("Choose the actual game EXE inside this game's folder.");
        Game.CheckPath(Path.GetDirectoryName(exe));
        if(Running(Path.GetFileNameWithoutExtension(exe)))throw new IOException("Close the game first.");
    }
    internal void EditSelected(Game g,string exe,int target){
        if(!g.CanSelectExternal||g.RendererOptions().All(p=>!Equal(p,exe))||Custom(g)||!g.GenerationClear()||RuntimeSet.Active(g))
            throw new IOException("Check the selected game, any custom scaling profile and other generators before saving.");
        CheckExe(g,exe);
        if(NewConflict(g,exe,false))throw new IOException("Frame generation files changed. Rescan before saving an external profile.");
        if(!SteamInstall.Regular(exe)||!Game.X64(exe,false)&&!Game.X86(exe))
            throw new IOException("This file is not an installed game executable.");
        WriteProfile(g,exe,target,false,false,true);
    }
    public void Edit(Game g,string exe,int target,bool remove,bool external=false){
        WriteProfile(g,exe,target,remove,external,false);
    }
    void WriteProfile(Game g,string exe,int target,bool remove,bool external,bool selected){
        RequireClearFields();
        var old=Own(g);
        if(g.Desktop&&(g.AppId!=null||external||Custom(g)||!Equal(g.Exe,exe)||old!=null&&!Equal(Value(old,"Path"),exe)))
            throw new IOException("This external profile needs review.");
        if(remove){
            if(old==null||Custom(g)||!Equal(exe,Value(old,"Path")))throw new IOException("Cannot remove this rule. Check the game path or overlapping profiles.");
            old.Remove();return;
        }
        if(target<30||target>600)throw new IOException("Check your target refresh rate.");
        if(external){
            if(g.Blocked||g.Info.Protected||g.Incomplete||g.Deferred||g.OtherGenerator||!g.GenerationClear()||g.AppId!=g.Info.Id||
               !String.Equals(exe,Router.RenderExe(g),StringComparison.OrdinalIgnoreCase))throw new IOException("Game identity or eligibility changed.");
        }else if(g.Desktop){
            if(g.Blocked||g.Incomplete||g.Deferred||g.OtherGenerator||g.UnresolvedLoader||g.HasLoader(g.Dir))
                throw new IOException("Profile unavailable for this app.");
        }else if(!selected)g.RequireOffline();
        CheckExe(g,exe);
        if(Encore.Managed(g))throw new IOException("Remove Encore before using LSFG.");
        if(Package.Managed(g)&&Package.Verify(g)!=1)throw new IOException("Apply Off to the mod before enabling LSFG.");
        GameFrameSettings.RequireExternalClear(g);
        SetRule(g,exe,target,old);
    }
    // Try the exact edit on an isolated copy. A failed switch must not turn
    // off Encore just to discover a disabled profile or an incompatible XML schema.
    internal void RequireUnchanged(bool writing=true){
        if(writing)RequireClearFields();
        if(writing&&(File.GetAttributes(path)&FileAttributes.ReadOnly)!=0)
            throw new IOException("Lossless Scaling settings are read-only. Review the file before switching generators.");
        if(!initial.SequenceEqual(ReadSettings(path)))throw new IOException("Lossless Scaling settings changed. Review this profile again.");
    }
    internal int PreferredTarget(Game g,int display){return OwnedTarget(g)??SharedTarget(display);}
    internal void PreviewFallback(Game g,string exe,int target){
        string owned=OwnedPath(g);
        if(SharedBlocked||Custom(g)||StaleShared(g)||owned!=null&&
            (!Equal(owned,exe)||!OwnedTarget(g).HasValue))
            throw new IOException("Review existing filters in Lossless Scaling before switching generators.");
        int rate=PreferredTarget(g,target);
        if(rate<30||rate>600||String.IsNullOrEmpty(exe)||!ExactFile(exe))throw new IOException("Check the selected game and target refresh rate.");
        var preview=new Lossless(path,initial);
        preview.SetRule(g,exe,rate,preview.Own(g));
        var check=new Lossless(path,preview.SerializeSettings());
        if(check.SharedBlocked||!preview.MatchesRules(check)||!Equal(check.OwnedPath(g),exe)||check.OwnedTarget(g)!=rate)
            throw new IOException("The proposed profile could not be verified. Review Lossless Scaling settings.");
    }
    void SetRule(Game g,string exe,int target,XElement old){
        RequireClearFields();
        if(Overlaps(g,exe))
            throw new IOException("Existing Lossless Scaling filter or global Auto Scale detected. Manage it in Lossless Scaling.");
        foreach(string key in new[]{"Title","FrameGeneration","LSFG3Mode1","LSFG3Target","AutoScale","ScalingType"})
            if(defaults.Element(key)==null)throw new IOException("Unsupported LSFG profile version.");
        var shared=SharedTemplate();
        XElement profile=new XElement(old??(g.Desktop?null:shared)??defaults);
        profile.SetElementValue("Title",Title(g));
        if(profile.Element("Path")==null)profile.Element("Title").AddAfterSelf(new XElement("Path",exe));
        else profile.SetElementValue("Path",exe);
        profile.SetElementValue("AutoScale",true);
        if(old==null&&(shared==null||g.Desktop))profile.SetElementValue("ScalingType","Off");
        SelectFG(profile);
        profile.SetElementValue("LSFG3Mode1","ADAPTIVE");
        profile.SetElementValue("LSFG3Target",target);
        if(old==null&&(shared==null||g.Desktop))profile.SetElementValue("DrawFps",true);
        if(!g.Desktop&&!sharedBlocked&&ExactFile(exe)&&
            (shared!=null&&SameSettings(shared,profile)||shared==null&&old==null&&g.AutoScaleScope))
            profile.SetElementValue("Title",SharedTitle);
        if(old==null)profiles.Add(profile);else old.ReplaceWith(profile);
    }
    public void Save(){Save(null);}
    internal void Save(Action recheck){
        if(survey)throw new InvalidOperationException("An inspection snapshot cannot be saved.");
        RequireClearFields();
        RequireProfileIdle();
        byte[] intended=SerializeSettings();
        if(!MatchesRules(new Lossless(path,intended)))throw new IOException("Profile validation failed.");
        previous=CommitProfile(initial,intended,false,recheck);
        written=intended;
    }
    // File.Replace would require releasing the lock or allowing a rename.
    // Compare and write on one exclusive handle. Keep a durable preimage
    // because an interrupted in-place write is not crash-atomic.
    partial void BeforeProfileWrite(bool reverting);
    // Save and rollback share the selection. No handles persist between calls.
    Dictionary<string,string> renderers;
    RendererReceipt automaticProof;
    internal void BindAutomatic(string file,string identity,RendererReceipt proof){
        if(proof==null||automaticProof!=null&&proof!=automaticProof)throw new IOException(RendererReceipt.Changed);
        proof.RequireHeld();
        BindRenderer(file,identity);
        automaticProof=proof;
    }
    internal void BindRenderer(string file,string identity=null){
        if(Saved)throw new IOException("Reopen the saved profile before editing.");
        if(renderers==null)renderers=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        string prior;
        if(identity==null)identity=SettingsSweep.Identity(file);
        if(renderers.TryGetValue(file,out prior)&&prior!=identity)
            throw new IOException("The renderer changed. Rescan before changing profiles.");
        renderers[file]=identity;
    }
    string CommitProfile(byte[] expected,byte[] desired,bool reverting,Action recheck){
        // A later rollback must reopen and prove the original renderer.
        // During a live transaction Require borrows the caller's held file.
        using(automaticProof==null?null:automaticProof.Require())
            return CommitBound(expected,desired,reverting,recheck);
    }
    string CommitBound(byte[] expected,byte[] desired,bool reverting,Action recheck){
        if(renderers==null)return CommitXml(expected,desired,reverting,recheck);
        var held=new List<FileStream>(renderers.Count);
        try{
            foreach(var renderer in renderers){
                held.Add(HealthRepair.HoldRenderer(renderer.Key));
                if(SettingsSweep.Identity(renderer.Key)!=renderer.Value)
                    throw new IOException("The renderer changed. Rescan before changing profiles.");
            }
            return CommitXml(expected,desired,reverting,recheck);
        }finally{
            foreach(var stream in held)stream.Dispose();
        }
    }
    string CommitXml(byte[] expected,byte[] desired,bool reverting,Action recheck){
        Game.CheckPath(Path.GetDirectoryName(path));
        if(!SteamInstall.Regular(path)||reverting&&!SteamInstall.Regular(previous))
            throw new IOException("Unavailable Lossless Scaling file.");
        using(var live=new FileStream(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
            Compare.FileId id;
            if(!Compare.GetFileInformationByHandle(live.SafeFileHandle,out id)||id.links!=1||
                !SameBytes(live,expected))throw new IOException("Settings changed or linked. Check the profile again.");
            string backup=reverting?previous:path+".FrameDeck-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")+".bak";
            using(var copy=new FileStream(backup,reverting?FileMode.Open:FileMode.CreateNew,
                reverting?FileAccess.Read:FileAccess.ReadWrite,FileShare.None)){
                if(!reverting)WriteVerified(copy,expected);
                else if(!SameBytes(copy,desired))throw new IOException("The original backup changed.");
                BeforeProfileWrite(reverting);
                if(recheck!=null)recheck();
                RequireProfileIdle();
                try{WriteVerified(live,desired);}
                catch(Exception ex){
                    if(!Game.DiskFault(ex))WriteVerified(live,expected);
                    throw;
                }
            }
            return backup;
        }
    }
    internal static bool SameBytes(FileStream file,byte[] bytes){
        if(file.Length!=bytes.Length)return false;
        file.Position=0;
        byte[] block=new byte[16384];
        for(int offset=0;offset<bytes.Length;){
            int count=file.Read(block,0,Math.Min(block.Length,bytes.Length-offset));
            if(count==0)return false;
            for(int i=0;i<count;i++)if(block[i]!=bytes[offset+i])return false;
            offset+=count;
        }
        return true;
    }
    internal static void WriteVerified(FileStream file,byte[] bytes){
        file.Position=0;file.Write(bytes,0,bytes.Length);file.SetLength(bytes.Length);file.Flush(true);
        if(!SameBytes(file,bytes))throw new IOException("Could not verify the saved settings.");
    }
}


partial class Game {
    internal bool HasInputProxy;
    internal bool CanSelectExternal {get{
        return !Deferred&&!Desktop&&!RecompListing&&!Ambiguous&&!Incomplete&&!RecompCrash&&Root!=null&&
            Install!=null&&AppId==Install.Id&&AppId==Info.Id&&SamePath(Install.Root,Root)&&
            !String.IsNullOrEmpty(AppId)&&AppId!="993090"&&!HasEncore&&!ListedManaged&&!ReviewLaunch&&
            !CanChange&&Current==0&&!OtherGenerator;
    }}
    internal string[] RendererOptions(){
        return binaries.Where(HasBinary).Where(x=>!System.Text.RegularExpressions.Regex.IsMatch(x.Substring(Root.Length+1),
            @"(?:^|\\)(?:battleye|easyanticheat|easyanticheat_eos)\\|(?:^|\\)(?:beservice(?:_x64)?|svends|srcds|hlds|createdump)\.exe$",System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            .Where(x=>!System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileNameWithoutExtension(x),
            @"(?:^|[-_])(?:eac|be|eac_eos|battleye|belauncher|anticheat)(?:[-_]|$)",System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x=>x,StringComparer.OrdinalIgnoreCase).ToArray();
    }
    internal string SuggestedRenderer(){
        string[] files=RendererOptions();
        if(files.Length==1)return files[0];
        string[] shipping=files.Where(p=>p.EndsWith("-Win64-Shipping.exe",StringComparison.OrdinalIgnoreCase)).ToArray();
        if(shipping.Length==1)return shipping[0];
        return files.FirstOrDefault(p=>SamePath(p,Exe));
    }
}

class Fallback:FlowDialog {
    readonly Game game;
    readonly C.TextBox target;
    readonly C.TextBlock status,guide,action,renderer;
    readonly C.Button save,remove,choose,sharedTarget,undo;
    ScalingReview lastTarget;
    readonly C.CheckBox permission;
    string selected,shownPath;
    int? shownTarget;
    bool manual;
    public Fallback(Game g):base("Lossless Scaling",g.Name,780,720){
        game=g;
        var display=DisplayTarget.Primary(false);
        var profile=Card();
        status=Add(profile,TextLine("Checking profile…",16,Mint,true));Space(profile,10);
        var details=new C.StackPanel();var right=new C.StackPanel();Add(profile,Pair(details,right));
        Add(details,TextLine("Adaptive frame generation",16,Bright,true));Space(details,5);
        Add(details,TextLine(display.Known?"Primary display   ·   "+display.Width+" × "+display.Height+"   ·   "+display.Hz+" Hz":"No verified display rate. Check your target.",13,Muted));
        Add(right,TextLine("Target FPS",12,Muted,true));target=Number(right,display.Target,"Adaptive target FPS");
        var picks=Add(profile,new C.WrapPanel());Space(profile,5);
        foreach(int rate in new[]{display.Target,120,144,165,240}.Distinct()){
            int fps=rate;
            ActionButton(picks,rate==display.Target&&display.Known?"Display  ·  "+rate:rate.ToString(),()=>{if(target.IsEnabled)target.Text=fps.ToString();});
        }
        sharedTarget=ActionButton(picks,"Shared target",delegate{
            if(target.IsEnabled&&sharedTarget.Tag is int)target.Text=sharedTarget.Tag.ToString();
        });
        var app=Card("Game executable");
        renderer=Add(app,TextLine("",13,Muted));Space(app,6);
        choose=ActionButton(app,"Choose game EXE",Pick);
        choose.HorizontalAlignment=System.Windows.HorizontalAlignment.Left;
        var setup=Card("Before you play");
        guide=Add(setup,TextLine("",13,Muted));
        Space(setup,6);
        permission=Choice(setup,"I have checked that external scaling is permitted and other frame generators are off.",false);
        action=Add(Body,TextLine("",14,Gold,true));Space(Body);
        remove=ActionButton(Secondary,"Remove profile",()=>Change(true));remove.Foreground=Rose;
        ActionButton(Secondary,"Open Lossless Scaling",delegate{
            Feedback(ScalingApp.Open(),Muted);
        });
        undo=ActionButton(Secondary,"Undo target",UndoTarget);
        undo.Visibility=System.Windows.Visibility.Collapsed;
        ActionButton(Footer,"Done",Close);
        save=ActionButton(Footer,"Save profile",()=>Change(false),true);
        permission.Checked+=delegate{CheckSave();};permission.Unchecked+=delegate{CheckSave();};
        Reload();
    }
    void Feedback(string message,Brush color){action.Foreground=color;action.Text=message;Viewport.ScrollToEnd();}
    void CheckSave(){save.IsEnabled=target.IsEnabled&&(!manual||permission.IsChecked==true&&selected!=null);}
    void Pick(){
        using(var p=new OpenFileDialog{InitialDirectory=game.Root,Title="Choose the game's rendering EXE",Filter="Game executable|*.exe",RestoreDirectory=true}){
            if(p.ShowDialog(this)!=DialogResult.OK)return;
            Lossless.CheckExe(game,p.FileName);
            if(manual&&!game.RendererOptions().Contains(p.FileName,StringComparer.OrdinalIgnoreCase))
                throw new IOException("Select a game executable from the current scan, or rescan the installation.");
            selected=renderer.Text=p.FileName;
            permission.IsChecked=false;CheckSave();
        }
    }
    void Reload(){
        save.IsEnabled=remove.IsEnabled=target.IsEnabled=choose.IsEnabled=false;
        sharedTarget.Visibility=System.Windows.Visibility.Collapsed;
        remove.Visibility=permission.Visibility=System.Windows.Visibility.Collapsed;
        selected=null;
        try{
            var ls=new Lossless(Lossless.FileName);
            status.Text=ls.Status(game);
            string owned=shownPath=ls.OwnedPath(game);
            shownTarget=ls.OwnedTarget(game);
            int sharedRate=ls.SharedTarget(0);
            target.Text=(shownTarget??ls.SharedTarget(DisplayTarget.Primary(false).Target)).ToString();
            manual=!game.Info.Eligible||game.Blocked||game.BrowseOnly||game.UnresolvedLoader||game.HasInputProxy;
            selected=owned??game.SuggestedRenderer()??(manual?null:game.Exe);
            renderer.Text=selected??"Select the game window’s executable, not the launcher.";
            guide.Text="Use borderless or windowed mode. Disable other frame generation. Open Lossless Scaling and focus the game. "+
                (ls.Shortcut.Length>0?"Toggle with "+ls.Shortcut+". ":"")+"Check output in its overlay.";
            if(ls.IsShared(game))guide.Text+=" Changing the FPS target or removing this game leaves other games unchanged.";
            if(owned!=null){remove.Visibility=System.Windows.Visibility.Visible;remove.IsEnabled=true;}
            if(game.QueuedForScaling!=null){remove.IsEnabled=false;Feedback("Steam update queued. The saved Auto Scale rule still applies. Editing resumes after the update.",Gold);return;}
            if(game.HasEncore){Feedback("Remove Encore in the library first. FrameDeck keeps a backup.",Gold);return;}
            if(ls.Custom(game)){remove.IsEnabled=false;Feedback("Existing custom profile or global Auto Scale detected. Review it in Lossless Scaling.",Gold);return;}
            bool allowed=manual?game.CanSelectExternal&&game.GenerationClear()&&!RuntimeSet.Active(game):
                !game.Incomplete&&!game.Deferred&&!game.Ambiguous&&(!Package.Managed(game)||game.CanChange);
            if(!allowed){Feedback("Check the installation and turn off other frame generators before setting up a profile.",Gold);return;}
            if(sharedRate!=0&&sharedRate!=shownTarget){
                sharedTarget.Tag=sharedRate;
                sharedTarget.Content="Shared  ·  "+sharedRate;
                sharedTarget.ToolTip="Use the shared FPS target. Matching settings will rejoin the group when saved.";
                sharedTarget.Visibility=System.Windows.Visibility.Visible;
            }
            target.IsEnabled=true;choose.IsEnabled=owned==null;
            choose.Visibility=owned==null?System.Windows.Visibility.Visible:System.Windows.Visibility.Collapsed;
            if(manual){
                permission.Visibility=System.Windows.Visibility.Visible;
                guide.Text+=" This saves an external Auto Scale rule only. Online games can restrict third-party tools. Stop if the game blocks it.";
            }
            CheckSave();
            action.Text=manual?"Close the game and Lossless Scaling before saving. No game files will change.":
                Package.Managed(game)&&game.Current>1?"Saving turns off the managed mod. You can undo it from the library.":
                "Close the game and Lossless Scaling before saving. A backup is kept.";
        }catch(Exception ex){status.Text="Profile unavailable";status.Foreground=Gold;Feedback(ex.Message,Gold);}
    }
    void UndoTarget(){
        var change=lastTarget;
        if(change==null)return;
        string issue=change.UndoIssue();
        if(issue!=null){Feedback(issue,Gold);return;}
        try{
            if(!change.Confirm(this,"Undo target","Undo target",change.Undo,true))return;
            lastTarget=null;undo.Visibility=System.Windows.Visibility.Collapsed;
            game.Inspect();game.ReadProfile(new Lossless(Lossless.FileName));permission.IsChecked=false;Reload();
            Feedback("Previous target restored. Backup retained.",Mint);
        }catch(Exception ex){Feedback(ex.Message,Gold);}
    }
    void Change(bool deleting){
        try{
            if(Lossless.Running("LosslessScaling"))throw new IOException("Exit Lossless Scaling from its tray icon before saving or removing a profile.");
            var ls=new Lossless(Lossless.FileName);
            if(!String.Equals(shownPath,ls.OwnedPath(game),StringComparison.OrdinalIgnoreCase)||shownTarget!=ls.OwnedTarget(game)||ls.Custom(game))
                throw new IOException("The profile changed. Reopen Game setup to review it.");
            string exe=shownPath??selected;
            if(!deleting&&exe==null){Pick();exe=selected;if(exe==null)return;}
            if(!deleting)Lossless.CheckExe(game,exe);
            if(!deleting&&manual&&permission.IsChecked!=true)return;
            int rate=deleting?0:ReadTarget(target);
            int old=!manual&&Package.Managed(game)?game.Current:0;
            var review=new ScalingReview(RuntimeSet.Home,game,ls,exe,rate,manual,old,dialog:true);
            if(!review.Confirm(this,deleting?"Remove profile":"Save Adaptive profile",deleting?"Remove":"Save profile",delegate{
                review.BeforeChange();
                bool changed=false;
                try{
                    if(!deleting&&old>1){Package.Change(game,old,1,false);changed=true;}
                    if(!deleting&&manual)ls.EditSelected(game,exe,rate);
                    else ls.Edit(game,exe,rate,deleting);
                    review.Commit();
                    lastTarget=review.TargetOnly?review:null;
                    undo.Visibility=lastTarget==null?System.Windows.Visibility.Collapsed:System.Windows.Visibility.Visible;
                }catch{
                    if(changed&&!ls.Saved)Package.Change(game,1,old,true);
                    throw;
                }
            }))return;
            game.Inspect();game.ReadProfile(new Lossless(Lossless.FileName));permission.IsChecked=false;Reload();
            Feedback(deleting?"Profile removed with backup. Automatic setup is paused for this game.":
                "Profile saved with backup. FrameDeck will keep LSFG for this game. You can change that in Game setup.",Mint);
        }catch(Exception ex){Feedback(ex.Message,Gold);}
    }
}
