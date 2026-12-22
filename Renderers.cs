using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Text.RegularExpressions;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using System.Drawing;
using System.Windows.Forms;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

// The renderer owns FG for both profiles. Never attach a second generator.
static partial class RendererFG {
    // Match the private implicit layer declared in vulkan/FrameDeck.json.
    // Khronos LoaderLayerInterface.md documents comma-separated name filters
    // and the disable-only category selectors. Never strip a user's filters.
    static bool FiltersPacing(string filters,bool disable=false){
        const string layer="VK_LAYER_FRAMEDECK_LONGSHOT";
        if(String.IsNullOrEmpty(filters))return false;
        foreach(string raw in filters.Split(',')){
            string glob=raw.Trim().ToUpperInvariant();
            if(glob.Length==0)continue;
            if(disable&&(glob=="~ALL~"||glob=="~IMPLICIT~"))return true;
            bool prefix=glob[glob.Length-1]=='*',suffix=glob[0]=='*';
            string name=glob.Trim('*');
            if(prefix&&suffix?layer.Contains(name):prefix?layer.StartsWith(name,StringComparison.Ordinal):
                suffix?layer.EndsWith(name,StringComparison.Ordinal):layer==name)return true;
        }
        return false;
    }
    internal static string PacingConflict(System.Collections.Specialized.StringDictionary env,bool portable){
        // Only report the known key names. Paths and arbitrary values stay private.
        var keys=new[]{"VK_ADD_IMPLICIT_LAYER_PATH","VK_IMPLICIT_LAYER_PATH","FRAMEDECK_VK_DISABLE"};
        if(portable)keys=keys.Concat(new[]{"VK_INSTANCE_LAYERS","VK_LAYER_PATH","EDEN_STREAMLINE_DIR"}).ToArray();
        if(portable&&FiltersPacing(env["VK_LOADER_LAYERS_DISABLE"],true)&&
            !FiltersPacing(env["VK_LOADER_LAYERS_ALLOW"])&&!FiltersPacing(env["VK_LOADER_LAYERS_ENABLE"]))
            keys=keys.Concat(new[]{"VK_LOADER_LAYERS_DISABLE"}).ToArray();
        var found=keys.Where(env.ContainsKey).ToArray();
        return found.Length==0?null:"Custom launch settings block pacing ("+String.Join(", ",found)+
            "). Use a standard launch or restart FrameDeck without these overrides.";
    }
    // Set up only the new process. Longshot starts its launcher, which passes
    // these settings to its renderer. The layer checks the exact target path.
    internal static void PacingEnvironment(System.Collections.Specialized.StringDictionary env,
        string target,string layers,string stream=null){
        if(layers.Contains(";")||target.Length>=1024)throw new IOException("Unsupported pacing layer or renderer path.");
        string conflict=PacingConflict(env,stream!=null);
        if(conflict!=null)throw new IOException(conflict);
        if(stream!=null){
            // The portable renderer checks these experiment flags before its
            // own profile. A leftover FG=0 even wins over a per-title 4× request.
            foreach(string suffix in new[]{"","_PRESENT_WAIT","_COPY","_VSYNC","_WAIT","_REFLEX","_REFLEX_SLEEP",
                "_PRESENT_ID","_IMAGES","_BLOCK","_INSET","_PRESENT_QUEUE"})
                env.Remove("LICHII_DLSS_FG"+suffix);
            env["EDEN_STREAMLINE_DIR"]=stream;
            env["LICHII_PORTABLE_4X"]="1";
        }
        env["FRAMEDECK_VK_TARGET"]=target;
        env["FRAMEDECK_VK_TEST"]="1";
        env.Remove("FRAMEDECK_VK_LOG");
        env["VK_ADD_IMPLICIT_LAYER_PATH"]=layers;
    }
    static string Local {get{return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);}}
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern uint GetFinalPathNameByHandle(SafeFileHandle handle,StringBuilder path,uint size,uint flags);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern SafeFileHandle CreateFile(string path,uint access,FileShare share,IntPtr security,FileMode mode,uint flags,IntPtr template);
    internal static void CheckAlias(string link,string eden){
        Game.CheckPath(Path.Combine(eden,"config"));
        // Open the directory for metadata only, even if the INI itself is locked.
        using(var dir=CreateFile(link,0,FileShare.ReadWrite|FileShare.Delete,IntPtr.Zero,FileMode.Open,0x02000000,IntPtr.Zero)){
            var name=new StringBuilder(1024);
            uint count=dir.IsInvalid?0:GetFinalPathNameByHandle(dir,name,1024,0);
            if(count==0||count>=1024||!String.Equals(name.ToString(),@"\\?\"+eden,StringComparison.OrdinalIgnoreCase))
                throw new IOException("Unknown Lichii link target. No changes.");
        }
    }
    internal static bool Shared {
        get{
            var root=Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string link=Path.Combine(root,"lichii");
            if(!Directory.Exists(link)||(File.GetAttributes(link)&FileAttributes.ReparsePoint)==0)return false;
            string eden=Path.Combine(root,"eden");
            CheckAlias(link,eden);
            return true;
        }
    }
    static string Lichii {get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),Shared?"eden":"lichii");}}
    static string Release {get{return Path.Combine(Local,@"AmericasLauncher\sources\vodka\target\release");}}
    static string FileFor(bool gta){return gta?Path.Combine(Local,@"larp\data\7952987A\settings.ini"):Path.Combine(Lichii,@"config\qt-config.ini");}
    internal static string Backup(bool gta){return Path.Combine(RuntimeSet.Home,gta?"before-vodka.ini":"before-lichii.ini");}
    internal static bool Present(bool gta){
        return File.Exists(Backup(gta))||(gta?File.Exists(FileFor(true))||Directory.Exists(Release):
            Directory.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"lichii")));
    }
    static string Read(string path){
        Game.CheckPath(Path.GetDirectoryName(path));
        var file=new FileInfo(path);
        if(!file.Exists||file.Length>(path==Lossless.FileName?4194304:1048576)||(file.Attributes&(FileAttributes.ReparsePoint|FileAttributes.Offline))!=0)
            throw new IOException("No recognized local settings file.");
        var content=new UTF8Encoding(false,true).GetString(path==Lossless.FileName?Lossless.Snapshot(path):File.ReadAllBytes(path));
        if(content.Contains('\0'))throw new IOException("Unsupported encoding.");
        return content;
    }
    static string Replace(string input,string section,string key,string value,string allowed){
        string which="";int found=0;
        var lines=input.Split('\n');
        for(int i=0;i<lines.Length;i++){
            string t=lines[i].TrimStart('\uFEFF').Trim();
            if(t.StartsWith("["))which=t;
            if(which!=section)continue;
            Match m=Regex.Match(lines[i],@"^([ \t]*"+Regex.Escape(key)+@"[ \t]*=[ \t]*)([^ \t\r\n]+)([ \t\r]*)$");
            if(!m.Success){
                if(Regex.IsMatch(t,@"^"+Regex.Escape(key)+@"\s*=",RegexOptions.IgnoreCase))throw new IOException("Ambiguous "+key+" entry.");
                continue;
            }
            if(!allowed.Split('|').Contains(m.Groups[2].Value))throw new IOException("Unknown "+key+" value.");
            lines[i]=m.Groups[1].Value+value+m.Groups[3].Value;found++;
        }
        if(found!=1)throw new IOException("Missing or duplicate "+key+".");
        return String.Join("\n",lines);
    }
    internal static string Tune(bool gta,string input){
        if(gta){
            input=Replace(input,"[picture]","upscaler","dlss","default|dlss");
            input=Replace(input,"[picture]","frame_generator","dlss","default|dlss");
            input=Replace(input,"[picture]","frame_rate","60","default|30|40|60");
            return Replace(input,"[picture]","frame_generation","4x","default|2x|3x|4x");
        }
        input=Replace(input,"[Renderer]","frame_gen","true","true|false");
        input=Replace(input,"[Renderer]","frame_gen_type","0","0|1|2|3");
        input=Replace(input,"[Renderer]","frame_gen_target_rate","240","0|60|90|120|144|165|180|240");
        foreach(string name in new[]{"frame_gen","frame_gen_type","frame_gen_target_rate"})
            input=Replace(input,"[Renderer]",name+@"\default","false","true|false");
        return input;
    }
    internal static string Undo(bool gta,string backup,string current){
        string configured=Tune(gta,backup);
        if(Tune(gta,current)!=current)throw new IOException("Frame generation settings changed. Kept your edits and backup.");
        // Qt rewrites unrelated keys when it exits. Merge only the settings we own.
        var old=backup.Split('\n');var next=configured.Split('\n');
        string section=gta?"[picture]":"[Renderer]";
        for(int i=0;i<old.Length;i++){
            if(old[i]==next[i])continue;
            var parts=old[i].Trim().Split('=');
            var expected=next[i].Trim().Split('=');
            current=Replace(current,section,parts[0].Trim(),parts[1].Trim(),expected[1].Trim());
        }
        return current;
    }
    internal static string BlockReason(bool gta,Hardware gpu){
        if(gpu.Uncertain)return "Check the graphics adapter and press F5 before configuring frame generation.";
        if(gta&&!gpu.Legacy&&gpu.Family!=GpuFamily.RTX50)return "This 4× profile requires the RTX 30 mod or a compatible RTX 50 GPU.";
        return null;
    }
    internal static bool SupportsFour(Status s){
        return s!=null&&s.appliedFrameGenerationOn&&s.activeFrameGeneration=="dlss"&&s.actualFramesPresented>=2&&
            s.actualFramesPresented==s.appliedMultiplier&&s.appliedMultiplier<=6&&!s.Pending&&s.followGame!=false&&
            s.wrapperNativeMaximumMultiplier>=4&&s.safeMaximumMultiplier>=4&&s.ampereOutputReuseLatches==0&&s.mode=="follow";
    }
    internal static void Check(bool gta){
        string block=BlockReason(gta,Hardware.Current);
        if(block!=null)throw new IOException(block);
        if(gta){
            if(!File.Exists(Path.Combine(Release,"vodka.exe"))||!File.Exists(Path.Combine(Release,@"mfg\MFGUnlocker.dll"))||
               !File.Exists(Path.Combine(Release,@"streamline\sl.dlss_g.dll")))throw new IOException("Missing VODKA runtime files.");
            var s=ReadStatus(StatusPath);
            if(!SupportsFour(s))
                throw new IOException("Need a working DLSS FG session in Follow mode with 4× capability.");
        }else{
            if(!File.Exists(Path.Combine(Lichii,@"lossless\Lossless.dll")))throw new IOException("Lichii has no LSFG runtime.");
            if(!Regex.IsMatch(Read(FileFor(false)),@"(?m)^backend=1\r*$"))throw new IOException("Lichii must be using Vulkan.");
        }
        CheckExternal(gta);
    }
    internal static readonly string[] OtherEmulators={"eden","eden-cmd","eden-cli","lichii-cmd","lichii-cli"};
    static void CheckExternal(bool gta){
        try{File.GetAttributes(Lossless.FileName);}
        catch(FileNotFoundException){return;}
        catch(DirectoryNotFoundException){return;}
        CheckExternal(gta,Read(Lossless.FileName));
    }
    internal static void CheckExternal(bool gta,string xml){
        const string ambiguous="Check the Lossless Scaling profiles before using integrated generation.";
        System.Xml.Linq.XDocument doc;
        try{
            using(var input=new StringReader(xml.TrimStart('\uFEFF')))
            using(var reader=System.Xml.XmlReader.Create(input,new System.Xml.XmlReaderSettings{
                DtdProcessing=System.Xml.DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=4194304}))
                doc=System.Xml.Linq.XDocument.Load(reader);
        }catch(System.Xml.XmlException ex){throw new IOException(ambiguous,ex);}
        if(doc.Root.Name!="Settings"||doc.Root.Elements("GameProfiles").Count()!=1||
            !doc.Root.Element("GameProfiles").Elements("Profile").Any())throw new IOException(ambiguous);
        var defaults=doc.Root.Element("GameProfiles").Elements("Profile").First();
        var names=gta?new[]{"vodka"}:OtherEmulators.Concat(new[]{"lichii"}).ToArray();
        foreach(var p in doc.Descendants("Profile")){
            var flags=p.Elements("AutoScale").ToArray();
            if(flags.Length==0)continue;
            if(flags.Length!=1)throw new IOException(ambiguous);
            string value=flags[0].Value.Trim();
            if(value.Equals("false",StringComparison.OrdinalIgnoreCase)||value=="0")continue;
            if(!value.Equals("true",StringComparison.OrdinalIgnoreCase)&&value!="1")throw new IOException(ambiguous);
            string path=(string)p.Element("Path")??"";
            if(p==defaults||p.Elements("Path").Count()!=1||String.IsNullOrWhiteSpace(path)||
               path.IndexOfAny(new[]{'?','*'})>=0||Lossless.MayMatch(new[]{path},names))
                throw new IOException("External Auto Scale may also match. Avoid double generation.");
        }
    }
    static void Closed(bool gta){
        if((gta?new[]{"AmericasLauncher","vodka","game_scarlett_master"}:OtherEmulators.Concat(new[]{"lichii"}).ToArray()).Any(Lossless.Running))
            throw new IOException("Close the launcher and renderer first.");
    }
    // Bind both settings and backup before showing the confirmation. The
    // second check runs with the exact files locked, after GPU detection.
    internal static Func<string> PrepareProfile(bool gta,bool restore,bool shared){
        string file=FileFor(gta),backup=Backup(gta);
        Action<bool> guard=delegate(bool off){
            if(file!=FileFor(gta)||backup!=Backup(gta)||!gta&&shared!=Shared)
                throw new IOException("Launcher storage changed. Reopen Launchers.");
            if(!gta&&StreamBackup(RuntimeSet.Home)!=null)throw new IOException("Restore the Streamline setup first.");
            if(!off)CheckExternal(gta);
            Closed(gta);
        };
        Closed(gta);
        var plan=new ProfilePlan(gta,restore,file,backup);
        return delegate{
            if(!restore)Check(gta);
            return plan.Commit(guard);
        };
    }
    internal sealed class ProfilePlan {
        readonly bool gta,restore;
        readonly string file,backup,original,prior,next;
        internal ProfilePlan(bool gta,bool restore,string file,string backup){
            this.gta=gta;this.restore=restore;this.file=file;this.backup=backup;
            original=Read(file);
            prior=File.Exists(backup)?Read(backup):null;
            string configured=Tune(gta,original);
            if(restore){
                if(prior==null)throw new IOException("No original FG backup.");
                next=Undo(gta,prior,configured)==original?original:Undo(gta,prior,original);
            }else{
                next=configured;
                if(next!=original&&prior!=null&&Undo(gta,prior,next)!=original)
                    throw new IOException("Existing backup preserved. Review frame generation settings.");
            }
        }
        internal string Commit(Action<bool> guard){
            bool off=!gta&&restore&&LichiiStatus.Setting(next,"frame_gen")=="false"&&
                LichiiStatus.Setting(next,@"frame_gen\default")=="false";
            if(next==original){
                if(Read(file)!=original)throw new IOException("Launcher settings changed. Check again.");
                return restore?"Original FG settings already restored.":"Already configured.";
            }
            guard(off);
            string home=Path.GetDirectoryName(backup);
            if(!Directory.Exists(home)){Game.CheckPath(Path.GetDirectoryName(home));Directory.CreateDirectory(home);}
            SaveLauncher(file,backup,original,next,prior,false,gta?"vodka-":"lichii-",()=>guard(off));
            return restore?"Original FG settings restored.":"Verified settings. Launch normally to check actual generation.";
        }
    }
    static void LocalProfile(FileStream file,byte[] expected){
        Compare.FileId id;
        var path=new StringBuilder(1024);
        uint count=GetFinalPathNameByHandle(file.SafeFileHandle,path,1024,0);
        if(count==0||count>=1024||!String.Equals(path.ToString(),@"\\?\"+file.Name,StringComparison.OrdinalIgnoreCase)||
           !Compare.GetFileInformationByHandle(file.SafeFileHandle,out id)||id.links!=1||!Lossless.SameBytes(file,expected))
            throw new IOException("Launcher settings or backup changed or linked. Check again.");
    }
    // Shared transaction for VODKA, standard Lichii FG and Streamline. Keep
    // exclusive handles through readback. Flush a preimage before writing
    // in place so an interrupted save has a recovery path.
    static void SaveLauncher(string file,string backup,string original,string next,string prior,bool archive,string prefix,Action check){
        var utf=new UTF8Encoding(false,true);
        var expected=utf.GetBytes(original);
        string home=Path.GetDirectoryName(backup);
        Game.CheckPath(home);
        Game.CheckPath(Path.GetDirectoryName(file));
        if(!SteamInstall.Regular(file))throw new IOException("Check the local launcher settings.");
        using(var live=new FileStream(file,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
            LocalProfile(live,expected);
            check();
            string rescue=null;
            if(next!=original){
                rescue=Path.Combine(home,prefix+Guid.NewGuid().ToString("N")+".recovery");
                Game.CheckPath(home);
                using(var snapshot=new FileStream(rescue,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None))
                    Lossless.WriteVerified(snapshot,expected);
                check();
                Game.CheckPath(home);
                if(prior==null){File.Move(rescue,backup);rescue=null;}
            }
            if(!SteamInstall.Regular(backup))throw new IOException("Check the local launcher backup.");
            using(var exact=rescue==null?null:new FileStream(rescue,FileMode.Open,FileAccess.Read,FileShare.None))
            using(var copy=new FileStream(backup,FileMode.Open,FileAccess.Read,FileShare.None)){
                if(exact!=null)LocalProfile(exact,expected);
                LocalProfile(copy,prior==null?expected:utf.GetBytes(prior));
                if(next!=original){
                    check();
                    LocalProfile(live,expected);
                    try{Lossless.WriteVerified(live,utf.GetBytes(next));}
                    catch(Exception ex){
                        if(!Game.DiskFault(ex))Lossless.WriteVerified(live,expected);
                        throw;
                    }
                }
            }
            if(archive)File.Move(backup,Path.Combine(home,prefix+Guid.NewGuid().ToString("N")+".restored"));
        }
    }
    [DataContract] internal sealed class Status {
        [DataMember] public int pid {get;set;}
        [DataMember] public long processBirth {get;set;}
        [DataMember] public long heartbeat {get;set;}
        [DataMember] public int safeMaximumMultiplier {get;set;}
        [DataMember] public int ampereOutputReuseLatches {get;set;}
        [DataMember] public bool? ampereAdmissionUnavailable {get;set;}
        [DataMember] public int? ampereStartupFailureMask {get;set;}
        [DataMember] public int? ampereFirstFailure {get;set;}
        [DataMember] public bool? restartRequired {get;set;}
        [DataMember] public int realFpsMilli {get;set;}
        [DataMember] public int dlssFpsMilli {get;set;}
        [DataMember] public int fpsOutputSource {get;set;}
        [DataMember] public long? fpsSampleAgeMs {get;set;}
        [DataMember] public bool appliedFrameGenerationOn {get;set;}
        [DataMember] public string activeFrameGeneration {get;set;}
        [DataMember] public string mode {get;set;}
        [DataMember] public bool? followGame {get;set;}
        [DataMember] public int? multiplier {get;set;}
        [DataMember] public long? requestRevision {get;set;}
        [DataMember] public long? appliedRevision {get;set;}
        [DataMember] public int actualFramesPresented {get;set;}
        [DataMember] public int wrapperNativeMaximumMultiplier {get;set;}
        [DataMember] public int appliedMultiplier {get;set;}
        internal bool Pending {get{return requestRevision!=appliedRevision||requestRevision<0||appliedRevision<0;}}
        internal static bool Plausible(double real,double output,int multiplier){
            // Independent counters can differ slightly. Allow half a displayed
            // tenth of an FPS above the theoretical limit, including old means.
            return real>0&&output>real&&output<=2000&&multiplier>=2&&multiplier<=6&&
                output<=real*multiplier+0.050000001;
        }
        internal bool Measured {get{
            return !Pending&&appliedFrameGenerationOn&&activeFrameGeneration=="dlss"&&
                actualFramesPresented==appliedMultiplier&&fpsSampleAgeMs>=0&&fpsSampleAgeMs<=1500&&fpsOutputSource==4&&
                Plausible(realFpsMilli/1000.0,dlssFpsMilli/1000.0,appliedMultiplier);
        }}
    }
    static readonly DateTime Epoch=new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc);
    internal static bool SampleTime(Status status,long birth,DateTime now,out DateTime sampled){
        sampled=default(DateTime);
        long current=(now-Epoch).Ticks/TimeSpan.TicksPerSecond;
        if(status==null||birth<=0||status.processBirth!=birth||status.heartbeat<=0||
            status.heartbeat>current||status.heartbeat<current-9)return false;
        var time=Epoch.AddSeconds(status.heartbeat);
        if(status.fpsSampleAgeMs>=0&&status.fpsSampleAgeMs<=1500)
            time=time.AddMilliseconds(-status.fpsSampleAgeMs.Value);
        if(time.ToFileTimeUtc()<birth||now-time>TimeSpan.FromSeconds(9))return false;
        sampled=time;return true;
    }
    internal enum TwoReason { Unknown, Reuse, Fixed }
    internal static TwoReason TwoCause(Status s,bool requested4){
        if(s.appliedMultiplier!=2||s.actualFramesPresented!=2)return TwoReason.Unknown;
        if(s.safeMaximumMultiplier==2&&s.ampereOutputReuseLatches>0)
            return TwoReason.Reuse;
        if(requested4&&s.followGame==false&&s.mode=="fixed"&&s.multiplier==2&&
            s.safeMaximumMultiplier>=4&&s.ampereOutputReuseLatches==0)
            return TwoReason.Fixed;
        return TwoReason.Unknown;
    }
    internal static string TwoLimit(TwoReason reason,string app){
        if(reason==TwoReason.Reuse)
            return "Limited to 2× after repeated frames. Increasing the requested multiplier won’t help.";
        if(reason==TwoReason.Fixed)
            return app+" is set to 4×. MFG Unlocker is fixed at 2×. Select Follow game under Frame generation in the mod menu.";
        return "";
    }
    // VODKA and Longshot expose the same renderer status. A selected
    // multiplier and the last presentation count alone cannot prove FPS.
    internal struct CounterReading {
        internal const int Version=1;
        internal readonly DateTime Sampled;
        readonly int process;
        readonly long created;
        internal bool Matches(PlaySession session){
            return Current&&session.IsLongshot&&session.Pid==process&&session.Started.Year>=2000&&
                session.Started.ToFileTimeUtc()==created;
        }
        internal readonly double BaseRate,RendererRate;
        internal readonly bool Current,Live,Comparable;
        internal readonly SourceDispute Conflict;
        internal CounterReading(Status s,int pid,long birth,DateTime now,int version=Version):this(){
            DateTime at;
            if(version!=Version||pid<=0||s==null||s.pid!=pid||!SampleTime(s,birth,now,out at))return;
            Current=true;Sampled=at;process=pid;created=birth;
            if(s.Pending||!s.appliedFrameGenerationOn||s.activeFrameGeneration!="dlss"||
                s.appliedMultiplier<2||s.appliedMultiplier>6||s.actualFramesPresented<2)return;
            Live=s.Measured;
            if(Live){BaseRate=s.realFpsMilli/1000.0;RendererRate=s.dlssFpsMilli/1000.0;}
            if(!(s.requestRevision>0))return;
            Comparable=Live;
            if(Live||s.fpsOutputSource!=4||!(s.fpsSampleAgeMs>=0&&s.fpsSampleAgeMs<=1500))return;
            if(s.actualFramesPresented!=s.appliedMultiplier)Conflict=SourceDispute.AppliedCount;
            else if(s.realFpsMilli>0&&s.dlssFpsMilli>0&&s.dlssFpsMilli<=2000000&&
                s.dlssFpsMilli>(long)s.realFpsMilli*s.appliedMultiplier+50)Conflict=SourceDispute.RateLimit;
        }
    }
    internal static string Measurement(Status s,int pid,long birth,DateTime now,bool gta,bool requested4,out bool measured){
        CounterReading reading;
        string result=DescribeCounter(s,pid,birth,now,gta,requested4,out reading);
        measured=reading.Comparable;
        return result;
    }
    internal static string DescribeCounter(Status s,int pid,long birth,DateTime now,bool gta,bool requested4,out CounterReading reading){
        reading=new CounterReading(s,pid,birth,now);
        if(!reading.Current)return "";
        DateTime sampled=reading.Sampled;
        if(s.Pending)return "MFG changes pending. Waiting for a new applied sample.";
        if(!s.appliedFrameGenerationOn||s.activeFrameGeneration!="dlss"||s.actualFramesPresented<2||
           s.appliedMultiplier<2||s.appliedMultiplier>6)return "";
        string rate=reading.Live?String.Format(System.Globalization.CultureInfo.InvariantCulture,"Renderer {0:0.0} FPS output from {1:0.0} base",
            s.dlssFpsMilli/1000.0,s.realFpsMilli/1000.0):"Output FPS unverified";
        string reason=s.actualFramesPresented!=s.appliedMultiplier?
            "Applied and presented frame counts disagree. Waiting for a matching reading.":TwoLimit(TwoCause(s,requested4),gta?"VODKA":"Longshot");
        if(reading.Conflict==SourceDispute.RateLimit)reason=SessionSource.Explain(reading.Conflict);
        if(reading.Live&&!reading.Comparable)reason="No confirmed settings revision. Excluded from comparisons."+
            (reason==""?"":" "+reason);
        return rate+"   ·   "+s.appliedMultiplier+"× applied   ·   "+s.actualFramesPresented+" presented   ·   "+
            (int)(now-sampled).TotalSeconds+"s ago"+(reason==""?"":"\n"+reason);
    }
    static string StatusPath {get{return Path.Combine(Release,"RTXMFG-Universal.status.json");}}
    // Mod status files can be replaced or rewritten while the game runs.
    // Require identical bounded reads of the same local file without blocking its writer.
    static FileStream OpenStatus(string path){
        Game.CheckPath(Path.GetDirectoryName(path));
        if(!SteamInstall.Regular(path))throw new IOException("No local renderer status.");
        return new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
    }
    internal static Status ReadStatus(string path,Action between=null){
        byte[] bytes;
        using(var first=OpenStatus(path)){
            Compare.FileId a,b;
            long size=first.Length;
            if(size<1||size>1048576||!Compare.GetFileInformationByHandle(first.SafeFileHandle,out a)||a.links!=1)
                throw new IOException("Check the local renderer status file.");
            bytes=new BinaryReader(first).ReadBytes((int)size);
            if(between!=null)between();
            using(var next=OpenStatus(path)){
                if(bytes.Length!=size||!Compare.GetFileInformationByHandle(next.SafeFileHandle,out b)||b.links!=1||
                    !a.Same(b)||next.Length!=size||!bytes.SequenceEqual(new BinaryReader(next).ReadBytes((int)size))||
                    next.Length!=size)throw new IOException("Renderer status changed during the check.");
            }
        }
        if(Array.IndexOf(bytes,(byte)0)>=0)throw new IOException("Unsupported status encoding.");
        new UTF8Encoding(false,true).GetCharCount(bytes);
        using(var data=new MemoryStream(bytes,false))
            return (Status)new DataContractJsonSerializer(typeof(Status)).ReadObject(data);
    }
    internal static string VodkaReport(Status s,string exe,int pid,long birth,DateTime now,bool requested4,out string session){
        session=null;
        const string wait="Waiting for recent VODKA counters.";
        if(!String.Equals(exe,Path.Combine(Release,"vodka.exe"),StringComparison.OrdinalIgnoreCase))return wait;
        bool measured;
        string text=Measurement(s,pid,birth,now,true,requested4,out measured);
        if(text==""){
            DateTime sample;
            if(!SampleTime(s,birth,now,out sample)||pid<=0||pid!=s.pid)return wait;
            return !s.appliedFrameGenerationOn?"FG off in the latest report.":"Waiting for matching DLSS presentations.";
        }
        if(measured)session="vodka-"+pid+"-"+birth;
        return text.Replace("\n","   /   ");
    }
    static string VodkaReport(bool requested4,out string session,out DateTime sourceAt){
        session=null;
        sourceAt=default(DateTime);
        try{
            if(!SteamInstall.Regular(StatusPath))return "No renderer report yet.";
            var s=ReadStatus(StatusPath);
            if(s!=null&&s.pid>0)using(var p=Process.GetProcessById(s.pid)){
                long birth=p.StartTime.ToFileTimeUtc();
                string text=VodkaReport(s,p.MainModule.FileName,p.Id,birth,DateTime.UtcNow,requested4,out session);
                string display=session==null?"":RendererMonitor.DisplayNote(DisplayTarget.ReportWindow(p),requested4,DisplayTarget.Other240);
                DateTime sampled=default(DateTime);
                if(!p.HasExited&&(session==null||SampleTime(s,birth,DateTime.UtcNow,out sampled))){
                    if(session!=null)sourceAt=sampled;
                    return text+display;
                }
            }
        }catch(Exception ex){if(Game.DiskFault(ex))throw;}
        session=null;
        return "Waiting for recent VODKA counters.";
    }
    public static string Report(bool gta){
        string ignored;
        return Report(gta,out ignored);
    }
    internal static string Report(bool gta,out string session){
        string ignored;
        return Report(gta,out session,out ignored);
    }
    internal static string Report(bool gta,out string session,out string settingsKey){
        LichiiStatus.Observation ignored;
        return Report(gta,out session,out settingsKey,out ignored);
    }
    internal static string Report(bool gta,out string session,out string settingsKey,out LichiiStatus.Observation observed){
        DateTime ignored;
        return Report(gta,out session,out settingsKey,out observed,out ignored);
    }
    internal static string Report(bool gta,out string session,out string settingsKey,out LichiiStatus.Observation observed,out DateTime sourceAt){
        sourceAt=default(DateTime);
        observed=new LichiiStatus.Observation();
        settingsKey="";
        session=null;
        try{
            string file=FileFor(gta),cfg=Read(file);
            if(!gta)settingsKey=TrialOutput.Digest(Path.GetDirectoryName(Path.GetDirectoryName(file)),cfg);
            if(gta){
                bool requested=false;
                string config="Review the picture settings in VODKA.";
                try{
                    requested=Tune(true,cfg)==cfg;
                    config=requested?"DLSS FG 4× requested   /   60 FPS base cap":"Other settings active";
                }catch(IOException ex){if(Game.DiskFault(ex))throw;}
                return config+"\n"+VodkaReport(requested,out session,out sourceAt);
            }
            string line=LichiiStatus.Configuration(cfg,Hardware.Current);
            var log=LichiiLog.Load(Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(file)),"log"),false);
            if(log!=null)observed=log.Evidence.Observed;
            return line+"\n"+(log==null?"No session log yet.":log.Describe(out session));
        }catch(Exception ex){if(Game.DiskFault(ex))throw;session=null;return ex.Message;}
    }
}

sealed class RendererMonitor {
    internal static string DisplayNote(DisplayTarget screen,bool aiming240,Func<DisplayTarget,DisplayTarget> other=null){
        if(screen==null||!screen.Known)return "";
        string text="   ·   Display at check "+screen.Width+"×"+screen.Height+" at "+screen.Hz+" Hz";
        if(!aiming240||screen.Target>=240)return text;
        var fast=other==null?null:other(screen);
        if(fast!=null&&fast.Known&&fast.Target>=240&&!String.Equals(fast.Device,screen.Device,StringComparison.OrdinalIgnoreCase))
            return text+". Try the "+fast.Width+"×"+fast.Height+" display at "+fast.Hz+" Hz for the full target.";
        return text+". Use a 240 Hz or faster display for the full target.";
    }
    internal const int Vodka=0,Standard=1,Portable=2,Count=3;
    // The timestamp of a log check is not the timestamp of the measured interval.
    // Only counters exposing a validated UTC sample can supply an earlier bound.
    internal sealed class DisplayWindow {
        internal static readonly TimeSpan Limit=TimeSpan.FromSeconds(10);
        readonly DateTime delivered;
        readonly TimeSpan budget;
        readonly System.Diagnostics.Stopwatch elapsed=System.Diagnostics.Stopwatch.StartNew();
        internal DisplayWindow(DateTime now,TimeSpan worker,DateTime source) {
            delivered=now;
            if(worker<TimeSpan.Zero || worker>TimeSpan.FromSeconds(2) || source>now)return;
            TimeSpan spent=source==default(DateTime)?worker:now-source;
            if(spent<worker)spent=worker;
            if(spent<Limit)budget=Limit-spent;
        }
        internal bool Expired(DateTime now) { return Expired(now,elapsed.Elapsed); }
        internal bool Expired(DateTime now,TimeSpan elapsedSinceDelivery) {
            return now<delivered || elapsedSinceDelivery<TimeSpan.Zero || now-delivered>=budget || elapsedSinceDelivery>=budget;
        }
    }
    internal sealed class Reading {
        internal DateTime SourceAt;
        internal string Configuration="",Report="",SettingsKey="",Trend="",Session,DisplayNote;
        internal LichiiStatus.Pair Pair;
        internal LichiiStatus.Observation Observed;
        internal LichiiStatus.Window[] Intervals;
        internal bool Notify;
    }
    static bool Watched(int i){
        bool gta=i==Vodka;
        if(!Lossless.Running(gta?"vodka":"lichii"))return false;
        if(i==Portable){
            if(RendererFG.HasFour)return true;
            var apps=Process.GetProcessesByName("lichii");
            try{return apps.Length==1&&RendererFG.DirectReportRoot(1,apps[0].MainModule.FileName,AppDomain.CurrentDomain.BaseDirectory)!=null;}
            finally{foreach(var app in apps)app.Dispose();}
        }
        return File.Exists(RendererFG.Backup(gta))||!gta&&RendererFG.StreamBackup(RuntimeSet.Home)!=null;
    }
    static Reading Read(int i){
        var sample=new Reading();
        if(i==Portable)sample.Report=RendererFG.FourReport(out sample.Session,out sample.Trend,out sample.Pair,out sample.Intervals,out sample.DisplayNote);
        else{
            var text=RendererFG.Report(i==Vodka,out sample.Session,out sample.SettingsKey,out sample.Observed,out sample.SourceAt).Split('\n');
            sample.Configuration=text[0];
            sample.Report=text.Length>1?text[1]:"No report available";
        }
        return sample;
    }
    // One read per selected renderer on a dashboard and tray tick. A broken
    // installation cannot hide a different renderer. Disk errors stop all.
    internal static Reading[] Capture(bool[] cards,bool tray,Func<int,bool> watched=null,Func<int,Reading> read=null){
        if(watched==null)watched=Watched;
        if(read==null)read=Read;
        var readings=new Reading[Count];
        for(int i=0;i<Count;i++){
            bool notify=false;
            if(tray)try{notify=watched(i);}catch(Exception ex){if(Game.DiskFault(ex))throw;}
            if(!cards[i]&&!notify)continue;
            try{
                var sample=read(i);
                sample.Notify=notify;
                readings[i]=sample;
            }catch(Exception ex){
                if(Game.DiskFault(ex))throw;
                readings[i]=new Reading{Configuration="Check local settings",Report="Renderer report unavailable."};
            }
        }
        return readings;
    }
    readonly string[] announced=new string[Count];
    int lastBand,corrections;
    double reportedThrough,standardThrough;
    internal static string Title(int i){
        return i==Portable?"Lichii 4×":i==Standard?"Lichii":"VODKA";
    }
    internal static string AtCheck(string report){
        // VODKA's age is relative to the read and would go stale in a notification.
        return Regex.Replace(report,@"\s+·\s+[0-9]+s ago","").Replace("Recent sample   /   ","").Replace("   /   ","   ·   ");
    }
    internal enum PlayTone { Measured, Neutral, Shortfall }
    internal static string PlaySummary(Reading[] batch,DateTime now,out string details,out PlayTone tone){
        tone=PlayTone.Measured;
        details="";
        if(batch==null||batch.Length!=Count)return "";
        string line="";
        // The portable reading sets the strip tone. Keep it ahead of any
        // other reports when the available line width is limited.
        foreach(int i in new[]{Portable,Vodka,Standard}){
            var sample=batch[i];
            if(sample==null||!sample.Notify||String.IsNullOrEmpty(sample.Session)||String.IsNullOrEmpty(sample.Report))continue;
            string brief=AtCheck(sample.Report),full=brief;
            if(i==Portable){
                var pair=sample.Pair;
                if(pair==null||String.IsNullOrEmpty(pair.PlayLine)){
                    brief=full="Latest interval   ·   "+brief;
                    tone=PlayTone.Neutral;
                }else{
                    brief=pair.PlayLine;
                    full=pair.Text;
                    // Tray messages have a length limit. Keep the display
                    // visible to assistive technology even when it did not fit.
                    if(!String.IsNullOrEmpty(sample.DisplayNote)){
                        string display=sample.DisplayNote.TrimStart(' ','·');
                        if(!full.Contains(display))full+="\n"+display;
                    }
                    if(pair.Band==1||pair.Band==2)tone=PlayTone.Shortfall;
                    else if(pair.Band!=4)tone=PlayTone.Neutral;
                }
            }
            line+=(line==""?"":"     •     ")+Title(i)+"   ·   "+brief;
            details+=(details==""?"":"\n\n")+Title(i)+"   ·   "+full;
        }
        if(line=="")return "";
        string stamp="Checked "+now.ToLocalTime().ToString("T")+"   ·   ";
        details=stamp+details;
        return stamp+line;
    }
    internal string Notice(int i,Reading sample){
        if(sample==null||!sample.Notify||String.IsNullOrEmpty(sample.Session)||
            String.IsNullOrEmpty(sample.Report))return null;
        if(i==Portable){
            var pair=sample.Pair;
            if(pair==null)return null;
            if(announced[i]==sample.Session&&!pair.Observed.NewGame(reportedThrough,pair.Start)){
                // A pause after a measurement is common. Only give the
                // no-generation hint before the first positive reading.
                if(pair.Band==1||pair.Start<reportedThrough-.05)return null;
                if(lastBand!=1){
                    if(pair.Band==0||lastBand==pair.Band||corrections>=2)return null;
                    corrections++;
                }
            }else corrections=0;
            announced[i]=sample.Session;
            lastBand=pair.Band;reportedThrough=pair.End;
            return pair.Text;
        }
        if(announced[i]==sample.Session&&
            (i!=Standard||!sample.Observed.NewGame(standardThrough,sample.Observed.End)))return null;
        if(i==Standard)standardThrough=sample.Observed.End;
        announced[i]=sample.Session;
        return sample.Report;
    }
}
