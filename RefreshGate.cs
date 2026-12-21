using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

// A session-only veto on starting an idle helper. No writes to LS, game
// settings or telemetry files. A Windows submission isn't proof of scanout.
// Some flip-model games report zero here. Unknown retains the saved route.
static class RefreshGate {
    const string Off="always-start-matched-lsfg.txt";
    const string Choice="Always honor the matched LSFG profile v1";
    internal static bool Enabled(string home){
        try{
            var file=Path.Combine(home,Off);
            File.GetAttributes(file);
            return false;
        }catch(FileNotFoundException){return true;}
        catch(DirectoryNotFoundException){return true;}
        catch(UnauthorizedAccessException){return false;}
        catch(IOException ex){if(Game.DiskFault(ex))throw;return false;}
    }
    internal static void Toggle(string home){
        if(!Enabled(home)&&!ScalingApp.Enabled(home,Off,Choice))
            throw new IOException("Check the existing refresh preference before changing it.");
        ScalingApp.Set(home,Enabled(home),Off,Choice);
    }
    internal static bool Eligible(Game g,ScalingLink link,ScalingChoice choice){
        return choice==ScalingChoice.Auto&&link!=null&&link.Ready&&!link.ManualOnly&&
            g!=null&&g.Install!=null&&!g.Ambiguous&&!g.Incomplete&&!g.Deferred&&!g.Desktop&&
            !g.BrowseOnly&&!g.Blocked&&!g.Info.Protected&&!g.Info.Multiplayer&&!g.Info.NeedsNetwork&&
            !g.HasEncore&&!g.OtherGenerator&&!g.ListedManaged&&!g.FoundFG&&!g.TuningPaused&&
            !g.RecompCrash&&g.QueuedForScaling==null;
    }
    internal sealed class Sample {
        internal readonly DisplayTarget Display;
        internal readonly int Rate;
        internal Sample(DisplayTarget display,int rate){Display=display;Rate=rate;}
        internal string Detail {get{return Rate+" game submissions/s   ·   "+Display.Hz+
            " Hz. Lossless Scaling stays closed while the game is above refresh. Use Keep LSFG to override.";}}
    }
    internal static int Rate(int hz,uint before,uint after,double seconds){
        if(hz<30||hz>600||seconds<0.25||seconds>1.5||after<=before)return 0;
        double rate=(after-before)/seconds;
        // Keep a 60 cap even on a slower display. Allow for timer and counter rounding.
        return rate>Math.Max(65,hz+Math.Max(3,hz*.02))&&rate<=20000?(int)Math.Round(rate):0;
    }
    // An unavailable counter is distinct from a valid low sample. Neither
    // changes the user's chosen rule or establishes generated output.
    internal static string Evidence(int hz,uint before,uint after,double seconds){
        if(hz<30||hz>600||seconds<.25||seconds>1.5||after<=before||(after-before)/seconds>20000)
            return "Game submission counter unavailable";
        return Rate(hz,before,after,seconds)>0?"Submissions above refresh":"Submissions below native preference threshold";
    }
    internal static int Check(int hz,Func<uint> read,Action wait,Func<double> time,LaunchTrace trace=null){
        uint a=read();
        double start=time();
        wait();
        uint b=read();
        double middle=time();
        if(trace!=null)trace.Mark(Evidence(hz,a,b,middle-start));
        int r=Rate(hz,a,b,middle-start);
        if(r==0)return 0;
        wait();
        uint c=read();
        double elapsed=time()-middle;
        if(trace!=null)trace.Mark(Evidence(hz,b,c,elapsed));
        return Math.Min(r,Rate(hz,b,c,elapsed));
    }

    // Windows SDK d3dkmthk.h, x64. PROCESS_VIDPNSOURCE (8) Frame
    // counts this process's flips/blits on one display source, not GPU load.
    [StructLayout(LayoutKind.Sequential)]
    struct Adapter {
        internal IntPtr DC;
        internal uint Handle,Low,High,Source;
    }
    [StructLayout(LayoutKind.Explicit,Size=808)]
    struct Stats {
        [FieldOffset(0)]internal int Type;
        [FieldOffset(4)]internal uint Low;
        [FieldOffset(8)]internal uint High;
        [FieldOffset(16)]internal IntPtr Process;
        [FieldOffset(24)]internal uint Frame;
        [FieldOffset(800)]internal uint Source;
    }
    [DllImport("gdi32.dll",CharSet=CharSet.Unicode)]static extern IntPtr CreateDC(string driver,string device,string port,IntPtr mode);
    [DllImport("gdi32.dll")]static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")]static extern int D3DKMTOpenAdapterFromHdc(ref Adapter a);
    [DllImport("gdi32.dll")]static extern int D3DKMTCloseAdapter(ref uint handle);
    [DllImport("gdi32.dll")]static extern int D3DKMTQueryStatistics(ref Stats stats);
    [DllImport("kernel32.dll")]static extern IntPtr OpenProcess(uint rights,bool inherit,int pid);
    [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr h);
    internal static Sample Read(string key,string file,LaunchTrace trace=null){
        int pid;
        if(IntPtr.Size!=8||String.IsNullOrEmpty(key)||!Int32.TryParse(key.Split('|')[0],out pid)||pid<=0)return null;
        try{
            var display=DisplayTarget.Foreground(pid,false);
            if(!display.Known||display.Hz>600)return null;
            IntPtr handle=OpenProcess(0x400,false,pid); // PROCESS_QUERY_INFORMATION
            if(handle==IntPtr.Zero)return null;
            try{
                using(var p=Process.GetProcessById(pid)){
                    if(key!=pid+"|"+p.StartTime.ToUniversalTime().Ticks||
                        !String.Equals(file,p.MainModule.FileName,StringComparison.OrdinalIgnoreCase))return null;
                    var adapter=new Adapter{DC=CreateDC(display.Device,display.Device,null,IntPtr.Zero)};
                    if(adapter.DC==IntPtr.Zero)return null;
                    try{if(D3DKMTOpenAdapterFromHdc(ref adapter)!=0)return null;}
                    finally{DeleteDC(adapter.DC);}
                    try{
                        var clock=Stopwatch.StartNew();double at=0;
                        var rate=Check(display.Hz,delegate{
                            var stats=new Stats{Type=8,Low=adapter.Low,High=adapter.High,Source=adapter.Source,Process=handle};
                            double before=clock.Elapsed.TotalSeconds;
                            if(D3DKMTQueryStatistics(ref stats)!=0||clock.Elapsed.TotalSeconds-before>.005)
                                throw new InvalidOperationException();
                            at=clock.Elapsed.TotalSeconds;
                            if(p.HasExited||!display.SameMode(DisplayTarget.Foreground(pid,false)))
                                throw new InvalidOperationException();
                            return stats.Frame;
                        },()=>Thread.Sleep(320),()=>at,trace);
                        return rate==0?null:new Sample(display,rate);
                    }finally{D3DKMTCloseAdapter(ref adapter.Handle);}
                }
            }finally{CloseHandle(handle);}
        }catch(InvalidOperationException){}catch(ArgumentException){}catch(System.ComponentModel.Win32Exception){}
        catch(EntryPointNotFoundException){}catch(NotSupportedException){}
        return null;
    }
}
