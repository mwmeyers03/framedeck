using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

// Measured from the resident process only. No startup file or persisted history.
internal sealed class PlayReopen {
    internal readonly string From,Surface;
    internal readonly long Queue,Restore,Ready;
    internal string Summary {
        get{return From+"   ·   "+Surface+"   ·   "+Ready+" ms to search";}
    }
    internal string Limits {
        get{return Queue+" ms queued   ·   "+Restore+" ms restoring   ·   "+(Ready-Queue-Restore)+
            " ms to the UI callback. From the resident app’s "+(From=="Tray"?"tray action":"wake signal")+
            " to enabled Play search. Shortcut startup is excluded. This does not measure input latency, pixels or cover completion.";}
    }
    PlayReopen(bool wake,bool first,bool prepared,long queue,long restore,long ready){
        From=wake?"Wake signal":"Tray";
        Surface=first?"First view":prepared?"Prepared view":"Reopen";
        Queue=queue;Restore=restore;Ready=ready;
    }
    internal static PlayReopen Finish(bool wake,bool first,bool prepared,long start,long ui,long restored,long ready){
        if(start<=0||ui<start||restored<ui||ready<restored||first&&prepared)return null;
        long hz=Stopwatch.Frequency;
        long span=ready-start;
        if(span>hz*120)return null;
        long queue=(ui-start)*1000/hz,show=(restored-start)*1000/hz;
        return new PlayReopen(wake,first,prepared,queue,show-queue,span*1000/hz);
    }
}

partial class Deck {
    [DllImport("user32.dll")]static extern bool AllowSetForegroundWindow(int processId);
    [DllImport("user32.dll")]static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")]static extern bool ShowWindow(IntPtr hwnd,int command);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr hwnd);
    RegisteredWaitHandle wakeRegistration;

    // The process started by the shell can pass its foreground permission to
    // the existing copy. Never grant permission to unrelated applications.
    static void TransferActivation(){
        using(var me=Process.GetCurrentProcess()){
            foreach(var other in Process.GetProcessesByName(me.ProcessName)){
                using(other){
                    try{
                        if(other.Id!=me.Id&&other.SessionId==me.SessionId&&
                            String.Equals(other.MainModule.FileName,Application.ExecutablePath,StringComparison.OrdinalIgnoreCase))
                            AllowSetForegroundWindow(other.Id);
                    }catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
                }
            }
        }
    }
    void StartWake(){
        if(wake==null)return;
        try{idleListener=new IdleRequest(()=>BeginInvoke(new Action(TryIdleExit)));}
        catch(Exception){Notify("Idle exit unavailable for this session.");}
        try{pulse=new WatchPulse();PublishPulse();}
        catch(Exception){Notify("External health checks unavailable for this session.");}
        wakeRegistration=ThreadPool.RegisterWaitForSingleObject(wake,delegate(object state,bool timeout){
            long received=Stopwatch.GetTimestamp();
            try{BeginInvoke(new Action(()=>RestoreDeck(false,received)));}
            catch(InvalidOperationException){} // The window has already closed.
        },null,Timeout.Infinite,false);
    }
    void StopWake(){
        if(pulse!=null)pulse.Dispose();
        if(idleListener!=null)idleListener.Dispose();
        if(wakeRegistration!=null)wakeRegistration.Unregister(null);
    }
    protected override void SetVisibleCore(bool value){
        // Application.Run requests visibility before dispatching the first message.
        // For sign-in we already have an HWND and a queued startup callback.
        if(value&&playNow&&view==null)return;
        base.SetVisibleCore(value);
    }
    void PlaceWindow(bool center){
        if(IsDisposed||Disposing||view==null||WindowState!=FormWindowState.Normal)return;
        var screen=center?Screen.FromPoint(System.Windows.Forms.Cursor.Position):Screen.FromRectangle(Bounds);
        var area=screen.WorkingArea;
        if(area.Width<1||area.Height<1)return;
        var title=new Rectangle(Left,Top,Width,SystemInformation.CaptionHeight);
        var visible=Rectangle.Intersect(area,title);
        if(!center&&visible.Width>=Math.Min(200,Width)&&visible.Height>=Math.Min(16,title.Height)
            &&Width<=area.Width&&Height<=area.Height)return;
        StartPosition=FormStartPosition.Manual;
        if(MinimumSize.Width>area.Width||MinimumSize.Height>area.Height)
            MinimumSize=new Size(Math.Min(MinimumSize.Width,area.Width),Math.Min(MinimumSize.Height,area.Height));
        int w=Math.Min(Width,area.Width),h=Math.Min(Height,area.Height);
        Bounds=new Rectangle(area.Left+(area.Width-w)/2,area.Top+(area.Height-h)/2,w,h);
    }
    void PresentWindow(bool first){
        if(!ShowInTaskbar)ShowInTaskbar=true;
        if(!Visible){PlaceWindow(first);Show();}
        // A shell launch using SW_HIDE can suppress the first native ShowWindow
        // even though WinForms already considers the form visible.
        if(!IsWindowVisible(Handle))ShowWindow(Handle,5);
        if(WindowState==FormWindowState.Minimized)ShowWindow(Handle,9); // SW_RESTORE
        PlaceWindow(first);
        tray.Visible=false;
        Activate();
        if(Enabled)SetForegroundWindow(Handle);
        // A first-show layout or WM_WINDOWPOSCHANGED can reapply stale bounds.
        BeginInvoke(new Action(delegate{
            if(IsDisposed||Disposing||tray.Visible||WindowState==FormWindowState.Minimized)return;
            if(!IsWindowVisible(Handle))ShowWindow(Handle,5);
            PlaceWindow(false);
        }));
    }
    protected override void WndProc(ref Message m){
        base.WndProc(ref m);
        // A display may have disappeared while the window was minimized.
        bool restoring=m.Msg==0x0112&&(m.WParam.ToInt64()&0xfff0)==0xf120;
        if((m.Msg==0x007e||restoring)&&Visible&&IsHandleCreated&&!Disposing)
            BeginInvoke(new Action(delegate{PlaceWindow(false);}));
    }
}
