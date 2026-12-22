using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Text.RegularExpressions;
using System.Threading;

// A machine inventory is a capability hint, not proof of a game's render GPU.
// With multiple adapters the driver can select a different GPU per process.
enum GpuFamily { Unknown, Multiple, RTX20, RTX30, RTX40, RTX50, Radeon, Arc, Other }
sealed class Hardware {
    internal readonly GpuFamily Family;
    internal readonly string Name,DriverKey;
    internal static volatile Hardware Current=Classify();
    internal bool SameAdapter(Hardware other){
        return other!=null&&Family==other.Family&&Name==other.Name&&DriverKey==other.DriverKey;
    }
    Hardware(GpuFamily family,string name,string driverKey=null){Family=family;Name=name;DriverKey=driverKey;}
    internal Hardware WithDriver(string id,string driver){
        Version version;
        if(!Legacy||String.IsNullOrWhiteSpace(id)||!id.StartsWith(@"PCI\VEN_10DE&",StringComparison.OrdinalIgnoreCase)||
            !Version.TryParse(driver,out version)||version.Major<=0)return this;
        return new Hardware(Family,Name,TrialOutput.Digest(Name,id.ToUpperInvariant(),driver));
    }
    internal bool Legacy {get{return Family==GpuFamily.RTX30;}}
    internal bool Native {get{return Family==GpuFamily.RTX40||Family==GpuFamily.RTX50;}}
    internal bool Dlss {get{return Native||Legacy||Family==GpuFamily.RTX20;}}
    internal bool Uncertain {get{return Family==GpuFamily.Unknown||Family==GpuFamily.Multiple||Family==GpuFamily.Other;}}
    internal bool ReviewMod(Game g){
        return !Legacy&&g!=null&&!g.Deferred&&(g.HasEncore||g.ListedManaged||g.Current!=0||g.CanChange);
    }
    internal bool AvoidExternal(Game g){
        return Uncertain||g.FoundFG&&!Legacy;
    }
    internal static Hardware Classify(params string[] names){
        if(names.Length==0)return new Hardware(GpuFamily.Unknown,"Graphics adapter unavailable");
        if(names.Length>1)return new Hardware(GpuFamily.Multiple,"Multiple graphics adapters");
        string name=(names[0]??"").Trim();
        if(name==""||name.IndexOf("Basic Display",StringComparison.OrdinalIgnoreCase)>=0)return Classify();
        var m=Regex.Match(name,@"\ANVIDIA GeForce RTX (20|30|40|50)(50|60|70|80|90)(?: Ti)?(?: SUPER)?(?: Laptop GPU| Max-Q Design)?\z",RegexOptions.IgnoreCase);
        if(m.Success){
            var series=m.Groups[1].Value;
            return new Hardware(series=="50"?GpuFamily.RTX50:series=="40"?GpuFamily.RTX40:series=="30"?GpuFamily.RTX30:GpuFamily.RTX20,name);
        }
        if(Regex.IsMatch(name,@"\bRadeon\b",RegexOptions.IgnoreCase))return new Hardware(GpuFamily.Radeon,name);
        if(Regex.IsMatch(name,@"\bIntel\b.*\bArc\b",RegexOptions.IgnoreCase))return new Hardware(GpuFamily.Arc,name);
        return new Hardware(GpuFamily.Other,name);
    }
    internal static bool AddAdapter(List<string> names,string name,string id,object error){
        int code;
        if(!Int32.TryParse(Convert.ToString(error),out code))return false;
        if(code==22)return true;
        if(code!=0||String.IsNullOrWhiteSpace(id)||String.IsNullOrWhiteSpace(name))return false;
        name=name.Trim();
        if(!id.StartsWith(@"PCI\",StringComparison.OrdinalIgnoreCase)){
            // Remote and virtual adapters do not establish physical GPU identity.
            return !name.StartsWith("NVIDIA ",StringComparison.OrdinalIgnoreCase);
        }
        if(name.StartsWith("NVIDIA ",StringComparison.OrdinalIgnoreCase)!=id.StartsWith(@"PCI\VEN_10DE&",StringComparison.OrdinalIgnoreCase))return false;
        names.Add(name);
        return true;
    }
    internal static void Detect(){BeginDetection()();}
    // Overlap WMI with UI resource loading. Only the joining thread publishes
    // the result, so a timeout can never mutate the active adapter later.
    internal static Action BeginDetection(){return detection.Begin(ReadAdapter,3000,x=>Current=x);}
    static readonly Detector detection=new Detector();
    internal sealed class Detector {
        readonly object gate=new object();
        Thread active;
        long epoch;
        internal Action Begin(Func<Hardware> query,int timeout,Action<Hardware> publish){
            var elapsed=System.Diagnostics.Stopwatch.StartNew();
            Hardware adapter=null;
            long finished=long.MaxValue,request;
            Thread worker=null;
            lock(gate){
                request=++epoch;
                if(active==null||!active.IsAlive){
                    worker=active=new Thread(new ThreadStart(delegate{
                        try{adapter=query();}catch(Exception){adapter=null;}
                        finally{finished=elapsed.ElapsedMilliseconds;}
                    })){IsBackground=true};
                    worker.Start();
                }
            }
            return delegate{
                bool valid=worker!=null&&worker.Join((int)Math.Max(0,timeout-elapsed.ElapsedMilliseconds))&&finished<=timeout;
                lock(gate){
                    if(request!=epoch)return;
                    epoch++;
                    publish(valid&&adapter!=null?adapter:Classify());
                }
            };
        }
    }
    static Hardware ReadAdapter(){
                var names=new List<string>();
                string id=null,driver=null;
                using(var query=new ManagementObjectSearcher("SELECT Name,PNPDeviceID,ConfigManagerErrorCode,DriverVersion FROM Win32_VideoController"))
                using(var rows=query.Get()){
                    foreach(ManagementObject r in rows){
                        int before=names.Count;
                        string device=Convert.ToString(r["PNPDeviceID"]);
                        if(!AddAdapter(names,Convert.ToString(r["Name"]),device,r["ConfigManagerErrorCode"]))return Classify();
                        if(names.Count!=before){id=device;driver=Convert.ToString(r["DriverVersion"]);}
                    }
                }
                return Classify(names.ToArray()).WithDriver(id,driver);
    }
    internal static int Report(){
        Detect();var screen=DisplayTarget.Primary();
        Console.WriteLine("adapter="+Current.Family+" name="+Current.Name);
        Console.WriteLine("display="+screen.Label.Replace("·","/").Replace("×","x")+" target="+(screen.Known?screen.Target.ToString():"unknown"));
        Console.WriteLine(Current.Guide(null));
        return Current.Uncertain||!screen.Known?1:0;
    }
    internal static void RequireLegacy(){
        if(!Current.Legacy)throw new InvalidOperationException("This mod path requires one detected GeForce RTX 30 series GPU. Existing backups can still be restored.");
    }
    internal string Guide(Game g){
        if(ReviewMod(g))return "Play paused for this mod. FrameDeck needs a single RTX 30 GPU. Press F5 to recheck, or restore the original files before playing.";
        if(Uncertain)return Family==GpuFamily.Multiple?
            "Automatic graphics changes paused. Several adapters are active and FrameDeck cannot confirm which one renders this game.":
            "Automatic graphics changes paused. FrameDeck could not identify a supported adapter. Press F5 to check again.";
        if(g!=null&&(g.Incomplete||g.Deferred))return "Use the game's own graphics controls. Automatic changes are blocked for this entry.";
        if(g!=null&&(g.Blocked||g.Info.Protected||g.Info.Multiplayer||g.Info.NeedsNetwork))
            return "Use the game’s own graphics controls. No automatic mod installation. Check the publisher’s rules before using external scaling.";
        if(g!=null&&g.Recomp&&g.RecompMode=="native")return "Keep the game's built-in generation. Leave external generation off.";
        if(Native){
            if(g==null)return "Prefer native NVIDIA DLSS Frame Generation in supported games. Use only one generator.";
            if(!g.FoundFG)return "No DLSS-G file detected. Check game options before choosing external scaling.";
            return new EnhancementEvidence(g,this).Native==EnhancementSignal.Saved?
                "Native NVIDIA DLSS FG is saved. Keep external FG off and verify output in motion.":
                "DLSS-G files alone cannot confirm support. Check Graphics for native NVIDIA DLSS FG before considering an external generator.";
        }
        if(Legacy)return "RTX 30 supports DLSS upscaling. Native DLSS Frame Generation needs RTX 40 or newer. Prefer compatible built-in generation, then one fallback. Keep Encore to eligible offline games.";
        if(Family==GpuFamily.RTX20)return "Use DLSS Super Resolution if available. Check for built-in FSR frame generation before considering external scaling.";
        if(Family==GpuFamily.Radeon)return "Try FSR Quality where supported. Check for built-in frame generation and disable driver generation before using an external profile.";
        if(Family==GpuFamily.Arc)return "Try XeSS Quality where supported. Use the game's XeSS frame generation option if available. Keep external generation off while it runs.";
        return "Start with the game's native settings. Compare supported upscalers in the same scene before enabling a single frame generator.";
    }
}
