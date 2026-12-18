using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

// Sample only a focused candidate in a scanned game. On x64, a PDH array
// item contains an instance name followed by a status and an aligned double.
sealed class EngineCounter : IDisposable {
    [DllImport("pdh.dll",CharSet=CharSet.Unicode)]static extern uint PdhOpenQuery(string source,IntPtr data,out IntPtr query);
    [DllImport("pdh.dll",CharSet=CharSet.Unicode)]static extern uint PdhAddEnglishCounter(IntPtr query,string path,IntPtr data,out IntPtr counter);
    [DllImport("pdh.dll")]static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll",CharSet=CharSet.Unicode)]static extern uint PdhGetFormattedCounterArray(IntPtr counter,uint format,ref uint size,out uint count,IntPtr buffer);
    [DllImport("pdh.dll")]static extern uint PdhCloseQuery(IntPtr query);
    [StructLayout(LayoutKind.Sequential)] struct Reading {public IntPtr name;public uint status;public double value;}
    IntPtr query,counter;
    public void Dispose(){if(query!=IntPtr.Zero)PdhCloseQuery(query);query=counter=IntPtr.Zero;}
    internal double Read(int pid){
        if(query==IntPtr.Zero){
            if(PdhOpenQuery(null,IntPtr.Zero,out query)!=0||
                PdhAddEnglishCounter(query,@"\GPU Engine(*)\Utilization Percentage",IntPtr.Zero,out counter)!=0||
                PdhCollectQueryData(query)!=0)Dispose();
            return -1;
        }
        if(PdhCollectQueryData(query)!=0){Dispose();return -1;}
        uint size=0,count;
        if(PdhGetFormattedCounterArray(counter,512,ref size,out count,IntPtr.Zero)!=0x800007d2||size==0||size>4194304)return -1;
        var ptr=Marshal.AllocHGlobal((int)size);
        try{
            int stride=Marshal.SizeOf(typeof(Reading));
            if(PdhGetFormattedCounterArray(counter,512,ref size,out count,ptr)!=0||count>size/stride)return -1;
            double best=-1;string prefix="pid_"+pid+"_";
            for(int i=0;i<count;i++){
                var item=(Reading)Marshal.PtrToStructure(IntPtr.Add(ptr,i*stride),typeof(Reading));
                if(item.status>1||item.name==IntPtr.Zero||!(item.value>=0&&item.value<=101))continue;
                string name=Marshal.PtrToStringUni(item.name);
                if(name.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)&&name.EndsWith("_engtype_3D",StringComparison.OrdinalIgnoreCase))best=Math.Max(best,item.value);
            }
            return best;
        }finally{Marshal.FreeHGlobal(ptr);}
    }
}

sealed class SustainedRender {
    int count;double peak;DateTime first,last;string session;
    internal bool Add(string key,double load,DateTime now){
        if(key==null||key!=session||now<=last||now-last>TimeSpan.FromSeconds(4)||!(load>=5&&load<=101)){
            count=0;peak=0;session=key;first=now;
        }
        last=now;
        if(key==null||!(load>=5&&load<=101))return false;
        count++;peak=Math.Max(peak,load);
        return count>=6&&peak>=12&&(now-first).TotalSeconds>=10;
    }
}

partial class Game {
    internal string RendererProof="";
    internal bool Learned {get{return RendererProof!="";}}
    internal bool IsLantern {get{return Launcher!=null&&Launcher.Store=="Shortcut"&&
        SamePath(Path.GetFileName(Launcher.Exe),"Bloodborne.exe")&&File.Exists(Path.Combine(Root,"lantern.ini"));}}
    internal bool GenerationClear(){
        if(Recomp)return Exe!=null&&RecompSupport.Engine(Launcher.Id,Exe)=="off";
        if(!IsLantern)return true;
        var ini=Path.Combine(Root,"lantern.ini");
        if(!SteamInstall.Regular(ini)||new FileInfo(ini).Length>262144)return false;
        var lines=File.ReadLines(ini).Where(x=>Regex.IsMatch(x,@"^\s*frame_gen\s*=",RegexOptions.IgnoreCase)).ToList();
        return lines.Count==1&&Regex.IsMatch(lines[0],@"^\s*frame_gen\s*=\s*off\s*$",RegexOptions.IgnoreCase);
    }
    internal bool CanObserve {
        get{return !Recomp&&Install!=null&&Info.Id==AppId&&!Deferred&&!Blocked&&!Ambiguous&&!Incomplete&&!OtherGenerator&&
            !UnresolvedLoader&&!Info.Protected&&!HasEncore&&!ListedManaged&&!Ready&&!EncoreReady&&!ListedTitle&&
            (Info.Type.Equals("Game",StringComparison.OrdinalIgnoreCase)||Info.Type.Equals("Demo",StringComparison.OrdinalIgnoreCase))&&
            (Launcher==null?Info.Single||Info.Multiplayer:Launcher.Store!="Xbox"&&(Launcher.Store!="Shortcut"||FoundSR||FoundFG||Shipping.Count>0||ExternalTarget));}
    }
    internal bool HasBinary(string path){
        return path!=null&&binaries.Contains(path,StringComparer.OrdinalIgnoreCase)&&Catalog.Under(path,Root)&&
            !ProtectionPath(path.Substring(Root.Length))&&OtherStores.RenderName(path)&&!Regex.IsMatch(path,@"\\(redist|support|tools|extras|thirdparty|\.egstore|__installer|_commonredist)\\",RegexOptions.IgnoreCase)&&
            !Regex.IsMatch(Path.GetFileName(path),@"(shader[-_ ]?lab|gpu-capabilities|isa-scan|engine-assets|^bb-start|^lantern engine|^bb-ui-|webview|cefsubprocess|splash|diagnostic)",RegexOptions.IgnoreCase);
    }
    internal bool CouldRun(string name){return binaries.Any(f=>SamePath(Path.GetFileName(f),name));}
    internal bool CandidateRenderer(string path){
        if(!CanObserve||!HasBinary(path)||!GenerationClear())return false;
        if(IsLantern&&!SamePath(path,Path.Combine(Root,@"engine\out\bb-probe.exe")))return false;
        var bin=Path.GetDirectoryName(path);
        CheckPath(bin);
        return SteamInstall.Regular(path)&&!HasLoader(bin)&&(X64(path,false)||X86(path));
    }
    internal static bool PresenterLog(string log,string exe){
        var lines=log.Split('\n');
        var start=lines.Where(l=>l.StartsWith("Starting: ",StringComparison.Ordinal)).ToArray();
        return start.Length==1&&start[0].StartsWith("Starting: '"+exe+"' ",StringComparison.OrdinalIgnoreCase)&&
            lines.Any(l=>l.StartsWith("GPU: window and Vulkan presenter ready",StringComparison.Ordinal))&&
            lines.Any(l=>Regex.IsMatch(l,@"^Load: [1-9][0-9]*(\.[0-9]+)? FPS\b"))&&
            lines.Any(l=>l.StartsWith("bb-probe exited with code 0",StringComparison.Ordinal));
    }
    internal bool LanternLogs(string path){
        if(!IsLantern||!SamePath(path,Path.Combine(Root,@"engine\out\bb-probe.exe")))return false;
        string dir=Path.Combine(Root,"logs");if(!Directory.Exists(dir))return false;CheckPath(dir);
        foreach(string name in new[]{"last_session.log","previous_session.log"}){
            string file=Path.Combine(dir,name);
            if(!SteamInstall.Regular(file)||new FileInfo(file).Length>4194304||
                name=="last_session.log"&&File.GetLastWriteTimeUtc(file)<File.GetLastWriteTimeUtc(path)||
                !PresenterLog(File.ReadAllText(file),path))return false;
        }
        return true;
    }
    string EvidencePath {get{return Path.Combine(RuntimeSet.Home,"Renderers",Install.Key+".txt");}}
    internal string Stamp(string path){
        var f=new FileInfo(path);
        return f.Length+"|"+f.LastWriteTimeUtc.Ticks+"|"+path.Substring(Root.Length+1);
    }
    internal void RememberRenderer(string path){
        if(!CandidateRenderer(path))throw new IOException("The rendering executable no longer qualifies.");
        string file=EvidencePath,dir=Path.GetDirectoryName(file);
        Directory.CreateDirectory(dir);CheckPath(dir);
        if(Exists(file)&&!SteamInstall.Regular(file))throw new IOException("Invalid renderer history.");
        string tmp=Path.Combine(dir,Guid.NewGuid().ToString("N")+".tmp");
        try{
            using(var f=new FileStream(tmp,FileMode.CreateNew))using(var w=new StreamWriter(f))w.Write(Stamp(path));
            if(File.Exists(file))File.Replace(tmp,file,null);else File.Move(tmp,file);
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
    internal void BindRenderer(){
        if(!CanObserve||markers.Count!=0||Discovered||Package.Managed(this))return;
        string path=null,source="";
        if(SteamInstall.Regular(EvidencePath)&&new FileInfo(EvidencePath).Length<2048){
            CheckPath(Path.GetDirectoryName(EvidencePath));
            var text=File.ReadAllText(EvidencePath);
            var parts=text.Split('|');
            if(parts.Length==3){
                path=binaries.FirstOrDefault(x=>SamePath(x.Substring(Root.Length+1),parts[2]));
                if(path==null||Stamp(path)!=text)return;
                source="Observed foreground 3D activity";
            }
        }
        if(path==null&&IsLantern){
            path=Path.Combine(Root,@"engine\out\bb-probe.exe");
            if(!HasBinary(path)||!LanternLogs(path))return;
            source="Two Lantern sessions confirmed the Vulkan presenter";
        }
        if(path==null||!CandidateRenderer(path))return;
        RendererProof=source;Exe=path;Dir=Path.GetDirectoryName(path);ExternalTarget=true;
        Inferred=true;DiscoveryNote="";Plugin=null;
    }
}

sealed class RendererWatch : IDisposable {
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr hwnd,out int pid);
    [DllImport("user32.dll")]static extern bool GetClientRect(IntPtr hwnd,out Rect rect);
    [StructLayout(LayoutKind.Sequential)] struct Rect {public int l,t,r,b;}
    readonly EngineCounter counter=new EngineCounter();
    readonly HashSet<string> finished=new HashSet<string>();
    readonly SustainedRender sample=new SustainedRender();
    string current;
    internal string Status="";
    public void Dispose(){current=null;counter.Dispose();Status="";}
    internal Game Poll(IEnumerable<Game> games,InstallWatch watch,string home,out string path){
        path=null;
        var window=GetForegroundWindow();int pid;Rect rect;
        GetWindowThreadProcessId(window,out pid);
        if(pid==0||!GetClientRect(window,out rect)||rect.r<640||rect.b<360){Dispose();return null;}
        try{
            using(var process=Process.GetProcessById(pid)){
                string name=process.ProcessName+".exe";
                var matches=games.Where(x=>x.CanObserve&&(x.Launcher==null||watch.Other)&&(x.External==""||x.Scaling!=null&&x.Scaling.NeedsProof&&!x.ReviewScaling)&&x.CouldRun(name)).ToList();
                if(matches.Count==0||Compare.RestrictedName(games,name)){Dispose();return null;}
                string exe=process.MainModule.FileName;
                var exact=matches.Where(x=>x.HasBinary(exe)&&(x.External==""||x.Scaling!=null&&String.Equals(exe,x.Scaling.File,StringComparison.OrdinalIgnoreCase))).ToArray();
                if(exact.Length!=1){Dispose();return null;}
                var g=exact[0];
                string session=pid+"|"+process.StartTime.ToUniversalTime().Ticks+"|"+window+"|"+g.Install.Key;
                if(finished.Contains(session)){Dispose();return null;}
                if(current!=session){
                    Dispose();
                    if(!InstallWatch.Allowed(home,g)||!AutoInstall.AllowsObservation(home,g,exe)||g.TuningPaused||!g.CandidateRenderer(exe))return null;
                    current=session;
                }
                var load=counter.Read(pid);
                Status="Checking "+name+" for sustained 3D activity.";
                if(!sample.Add(session,load,DateTime.UtcNow)||process.HasExited||GetForegroundWindow()!=window)return null;
                finished.Add(session);Dispose();path=exe;return g;
            }
        }catch(ArgumentException){}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
        Dispose();return null;
    }
}
