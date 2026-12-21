using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Forms=System.Windows.Forms;

// A minimized launch request is only a hint to WPF. Observe just the new
// process, out of context, for its first normal settings window. Do not touch
// the desktop, existing app instances, dialogs, overlays or a later reopen.
static class QuietWindow {
    const uint Show=0x8002;
    const int MinNoActivate=7;
    delegate void Event(IntPtr hook,uint code,IntPtr window,int obj,int child,uint thread,uint tick);
    [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint first,uint last,IntPtr module,Event callback,uint process,uint thread,uint flags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out uint process);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr window,StringBuilder text,int size);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr window,StringBuilder text,int size);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr window,uint relation);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr window);
    [DllImport("user32.dll")] static extern IntPtr GetLastActivePopup(IntPtr window);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr window,int mode);
    internal static bool IsMain(string title,string type){
        return title=="Lossless Scaling"&&(type.StartsWith("HwndWrapper[LosslessScaling;",StringComparison.OrdinalIgnoreCase)||
            type.StartsWith("HwndWrapper[LosslessScaling.exe;",StringComparison.OrdinalIgnoreCase));
    }
    internal static bool Timely(long elapsed,uint age){return elapsed>=0&&elapsed<4000&&age<100;}
    // If the child beat hook registration, only inspect an already-visible
    // window during the very first startup interval. Never chase a reopen.
    internal static bool CatchUp(long elapsed){return elapsed>=0&&elapsed<100;}
    // Framework 4.x ignores WindowStyle for direct launches. Pass Windows
    // an explicit non-activating first-show hint as well as the LS flag.
    [StructLayout(LayoutKind.Sequential)]
    struct Startup {
        internal int Size;
        internal IntPtr Reserved,Desktop,Title;
        internal uint X,Y,Width,Height,XChars,YChars,Fill,Flags;
        internal ushort ShowMode,ReservedLength;
        internal IntPtr ReservedBytes,Input,Output,Error;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Child {
        internal IntPtr Process,Thread;
        internal int Id,ThreadId;
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool CreateProcess(string file,StringBuilder args,IntPtr processSecurity,IntPtr threadSecurity,
        bool inherit,uint flags,IntPtr environment,string directory,ref Startup startup,out Child child);
    [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll")]static extern uint WaitForSingleObject(IntPtr handle,uint milliseconds);
    internal static string Command(ProcessStartInfo s){
        string file=s.FileName;
        if(s.UseShellExecute||s.WindowStyle!=ProcessWindowStyle.Minimized||s.Arguments!="-StartMinimized"||
            file.IndexOfAny(new[]{'"','\r','\n','\0'})>=0||file.Length<4||file[1]!=':'||file[2]!='\\'||
            System.IO.Path.GetFullPath(file)!=file||System.IO.Path.GetDirectoryName(file)!=s.WorkingDirectory)
            throw new System.IO.IOException("Check the minimized startup path.");
        return "\""+file+"\" -StartMinimized";
    }
    static Process Launch(ProcessStartInfo start){
        var info=new Startup{Size=Marshal.SizeOf(typeof(Startup)),Flags=1,ShowMode=MinNoActivate};
        Child child;
        if(!CreateProcess(start.FileName,new StringBuilder(Command(start)),IntPtr.Zero,IntPtr.Zero,false,
            0,IntPtr.Zero,start.WorkingDirectory,ref info,out child))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        try{
            if(WaitForSingleObject(child.Process,0)!=258)return null;
            var p=Process.GetProcessById(child.Id);
            if(WaitForSingleObject(child.Process,0)==258)return p;
            p.Dispose();return null;
        }catch(ArgumentException){return null;}
        finally{CloseHandle(child.Thread);CloseHandle(child.Process);}
    }
    internal static void Start(ProcessStartInfo start,Action<int> exited=null){
        var clock=Stopwatch.StartNew();
        var child=Launch(start);
        if(child==null)throw new System.IO.IOException("Lossless Scaling exited during startup. Check its installation.");
        try{
            var worker=new Thread(new ThreadStart(delegate{
                using(child){
                    // Report startup failures from this child only. Never poll or
                    // manipulate an instance the user already had running.
                    if(exited!=null)try{
                        child.Exited+=delegate{try{exited(child.ExitCode);}catch(InvalidOperationException){}};
                        child.EnableRaisingEvents=true;
                    }catch(InvalidOperationException){}
                    try{Observe(child,clock);}catch(Exception){/* Native minimized startup still applies. */}
                    try{if(exited!=null)child.WaitForExit(Math.Max(0,4000-(int)clock.ElapsedMilliseconds));}
                    catch(InvalidOperationException){}
                }
            })){IsBackground=true,Name="FrameDeck helper startup"};
            worker.Start();
        }catch(Exception){child.Dispose();throw;}
    }
    static void Observe(Process child,Stopwatch clock){
        uint pid=(uint)child.Id;
        if(pid==0||child.HasExited||!Timely(clock.ElapsedMilliseconds,0))return;
        using(var loop=new Forms.ApplicationContext())
        using(var limit=new Forms.Timer{Interval=4000}){
            bool done=false;
            Event first=delegate(IntPtr ignored,uint code,IntPtr h,int obj,int sub,uint thread,uint tick){
                if(done||h==IntPtr.Zero||obj!=0||sub!=0)return;
                try{
                    uint owner;
                    if(GetWindowThreadProcessId(h,out owner)==0||owner!=pid||GetWindow(h,4)!=IntPtr.Zero)return;
                    var title=new StringBuilder(128);var type=new StringBuilder(256);
                    if(GetWindowText(h,title,title.Capacity)==0||GetClassName(h,type,type.Capacity)==0||
                        !IsMain(title.ToString(),type.ToString()))return;
                    done=true;
                    // Never act on a disabled owner, an error prompt, or a
                    // settings window that has acquired an owned dialog.
                    if(IsWindowEnabled(h)&&GetLastActivePopup(h)==h&&
                        Timely(clock.ElapsedMilliseconds,unchecked((uint)Environment.TickCount-tick))&&
                        IsWindowVisible(h)&&!IsIconic(h)&&!child.HasExited&&
                        GetWindowThreadProcessId(h,out owner)==thread&&owner==pid)ShowWindowAsync(h,MinNoActivate);
                }catch(Exception){done=true;}
                finally{if(done)loop.ExitThread();}
            };
            IntPtr hook=SetWinEventHook(Show,Show,IntPtr.Zero,first,pid,0,0);
            if(hook==IntPtr.Zero)return;
            try{
                if(CatchUp(clock.ElapsedMilliseconds)){
                    var h=child.MainWindowHandle;
                    uint owner;
                    uint thread=h==IntPtr.Zero?0:GetWindowThreadProcessId(h,out owner);
                    if(thread!=0&&CatchUp(clock.ElapsedMilliseconds)&&IsWindowVisible(h)){
                        first(hook,Show,h,0,0,thread,unchecked((uint)Environment.TickCount));
                        if(done)return;
                    }
                }
                limit.Tick+=delegate{loop.ExitThread();};
                limit.Start();Forms.Application.Run(loop);
            }finally{UnhookWinEvent(hook);GC.KeepAlive(first);}
        }
    }
}
