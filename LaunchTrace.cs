using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Forms=System.Windows.Forms;

// One launch in memory, no persisted names, paths, arguments or counters.
// A milestone is the first observation, never a deduction about capture.
sealed class LaunchTrace {
    internal const int Limit=90000,Retention=300000;
    readonly Stopwatch clock=Stopwatch.StartNew();
    readonly List<KeyValuePair<string,long>> events=new List<KeyValuePair<string,long>>();
    internal readonly DateTime Started=DateTime.UtcNow;
    internal long Age {get{return clock.ElapsedMilliseconds;}}
    internal void Mark(string name){
        lock(events){
            long age=Age;
            if(events.Count<48&&age<Limit&&!events.Any(x=>x.Key==name))
                events.Add(new KeyValuePair<string,long>(name,age));
        }
    }
    internal bool Has(string name){lock(events)return events.Any(x=>x.Key==name);}
    // Copy first sightings in order. The report maps only recognized events.
    internal string[] DiagnosticEvents(){
        lock(events)return events.Select(x=>x.Key).ToArray();
    }
    internal string Details(){
        lock(events)return String.Join("\n",events.Select(x=>"+"+x.Value.ToString("N0")+" ms     "+(x.Key=="Helper start failed"?"Helper startup error":x.Key)));
    }
    // Polling can miss a stage or see the helper before a request. Show
    // intervals only between ordered observations, never estimated load times.
    internal string Intervals(){
        lock(events){
            var parts=new List<string>();
            Action<string,string,string> span=(from,to,label)=>{
                int a=events.FindIndex(x=>x.Key==from),b=events.FindIndex(x=>x.Key==to);
                if(a<0||b<=a)return;
                long ms=events[b].Value-events[a].Value;
                parts.Add(label+"  "+(ms==0?"<1":ms.ToString("N0"))+" ms");
            };
            span("Play check started","Store dispatch","Play → store");
            span("Store dispatch","Renderer detected","Store → renderer");
            span("Renderer detected","Game in foreground","Renderer → focus");
            span("Helper requested","Scaling window observed","Helper request → window");
            return String.Join("   ·   ",parts);
        }
    }
    internal bool ObservationUnavailable(){
        return Has("Process ended or changed")||Has("Process observation unavailable")||Has("Observation unavailable");
    }
    internal string Observation(){
        if(Has("Scaling window observed"))return "Scaling window seen";
        if(Has("Helper process present"))return "Helper process seen";
        if(Has("Game in foreground"))return "Game seen in focus";
        if(Has("Game window detected"))return "Game window seen";
        if(Has("Renderer detected"))return "Renderer seen";
        if(ObservationUnavailable())return "Observation unavailable";
        return "No renderer seen";
    }
    internal static int Interval(long ms){
        return ms<0||ms>=Limit?0:ms<30000?250:1000;
    }
    internal string Advice(){
        // The startup handler also catches validation errors before a request.
        // Only the exit callback establishes that a helper actually stopped.
        if(Has("Helper exited during startup"))return "The helper stopped during startup. Check its startup message.";
        if(Has("Helper start failed"))return "Helper startup error. Check the installation and startup message.";
        if(Has("Scaling window observed"))return "Capture remains unknown. Check both Lossless Scaling overlay counters during motion.";
        if(Has("Helper process present"))return "Capture unknown. Check Auto Scale for this executable in Lossless Scaling.";
        if(Has("Helper requested"))return "FrameDeck requested the helper. Check Lossless Scaling for a startup error.";
        if(Has("Game watch off"))return "Game watch was off. Check Game watch if you want automatic helper startup.";
        if(Has("Automatic scaling off"))return "Automatic scaling was off. Review your choice in Game setup.";
        if(Has("Settings changed"))return "Refresh the game setup before retrying. Another change was detected.";
        if(Has("Above refresh"))return "Frame submissions were above refresh. Retry during a busy scene.";
        if(Has("Verification held"))return "Review the current scaling rule and manual choices in Game setup.";
        if(ObservationUnavailable()&&Has("Game in foreground"))
            return "Helper state unknown. Check Lossless Scaling while the game is in focus.";
        if(ObservationUnavailable())
            return "FrameDeck could not observe the process. Check the running executable in Game setup.";
        if(!Has("Renderer detected"))return "Check the launcher for an update or a sign-in prompt.";
        if(!Has("Game in foreground"))return "Switch to the game window to check the route.";
        return "Helper state unknown. Check the Lossless Scaling rule in Game setup.";
    }
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")]static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr h,System.Text.StringBuilder name,int length);
    delegate bool Visit(IntPtr window,IntPtr unused);
    [DllImport("user32.dll")]static extern bool EnumWindows(Visit check,IntPtr unused);
    static bool Front(int id){
        int pid;var h=GetForegroundWindow();
        return h!=IntPtr.Zero&&GetWindowThreadProcessId(h,out pid)!=0&&pid==id&&h==GetForegroundWindow();
    }
    static bool Surface(int helper){
        bool seen=false;
        EnumWindows(delegate(IntPtr h,IntPtr unused){
            int owner;
            if(GetWindowThreadProcessId(h,out owner)!=0&&owner==helper&&IsWindowVisible(h)&&!IsIconic(h)){
                var type=new System.Text.StringBuilder(128);
                if(GetClassName(h,type,type.Capacity)>0&&type.ToString()=="LosslessScaling")seen=true;
            }
            return !seen;
        },IntPtr.Zero);
        return seen;
    }
    // Observation only. The ordinary focus and settings checks remain the
    // sole authority to launch a helper, even after a successful sample.
    string run;
    internal string SessionKey {get{return run;}}
    internal bool Observe(string file,DateTime sent,string helper){
        var games=Process.GetProcessesByName(Path.GetFileNameWithoutExtension(file));
        try{
            if(games.Length!=1)return false;
            var game=games[0];var started=game.StartTime.ToUniversalTime();
            string key=game.Id+"|"+started.Ticks;
            if(started<sent||run!=null&&key!=run||game.HasExited||
                !String.Equals(game.MainModule.FileName,file,StringComparison.OrdinalIgnoreCase))return false;
            run=key;Mark("Renderer detected");
            if(game.MainWindowHandle!=IntPtr.Zero)Mark("Game window detected");
            if(!Front(game.Id)||game.HasExited)return false;
            Mark("Game in foreground");
            if(helper!=null){
                var helpers=Process.GetProcessesByName("LosslessScaling");
                try{
                    if(helpers.Length==1&&helpers[0].SessionId==game.SessionId&&
                        String.Equals(helpers[0].MainModule.FileName,helper,StringComparison.OrdinalIgnoreCase)){
                        Mark("Helper process present");
                        if(!Has("Scaling window observed")&&Surface(helpers[0].Id)&&!helpers[0].HasExited&&Front(game.Id))
                            Mark("Scaling window observed");
                    }
                }finally{foreach(var p in helpers)p.Dispose();}
            }
            return true;
        }finally{foreach(var p in games)p.Dispose();}
    }
}

partial class Deck {
    LaunchTrace latestLaunch;
    LaunchTicket observedLaunch;
    Forms.Timer launchPulse;
    bool probingLaunch;
    void ClearTrace(){
        if(launchPulse!=null){launchPulse.Stop();launchPulse.Dispose();launchPulse=null;}
        latestLaunch=null;observedLaunch=null;
    }
    void TrackLaunch(LaunchTrace trace,Game g,DateTime sent){
        ClearTrace();
        if(shelf==null||!shelf.Remember||diskStopped||g==null)return;
        // A launch from early Play can precede the published inventory.
        // Keep only the provisional identity. TraceTick waits for the complete
        // list and demands a unique current match before observing anything.
        var ticket=LaunchTicket.Create(g,null,busy?new List<Game>{g}:games,true,sent);
        if(ticket==null||ticket.Renderer==null)return;
        observedLaunch=ticket;latestLaunch=trace;
        launchPulse=new Forms.Timer{Interval=250};
        launchPulse.Tick+=TraceTick;launchPulse.Start();
    }
    LaunchTrace TraceFor(Game g){
        if(g==null||latestLaunch==null||latestLaunch.Age>=LaunchTrace.Retention||shelf==null||!shelf.Remember||
            diskStopped||g.Install==null||observedLaunch.Key!=PlayShelf.Key(g)||observedLaunch.Build!=g.Install.Key||
            !observedLaunch.Current(games,steamWatch))return null;
        return latestLaunch;
    }
    void TraceTick(object sender,EventArgs e){
        if(sender!=launchPulse||latestLaunch==null)return;
        var trace=latestLaunch;
        if(IsDisposed||Disposing||diskStopped||shelf==null||!shelf.Remember){ClearTrace();return;}
        int next=LaunchTrace.Interval(trace.Age);
        if(trace.Age>=LaunchTrace.Retention){ClearTrace();return;}
        if(next==0||trace.Has("Scaling window observed")){
            launchPulse.Interval=10000;return;
        }
        if(trace.Has("Helper process present")||trace.Has("Helper requested")||trace.Has("Above refresh"))next=1000;
        if(launchPulse.Interval!=next)launchPulse.Interval=next;
        if(busy||!inventoryLoaded){trace.Mark("Waiting for inventory");return;}
        if(probingLaunch)return;
        var ticket=observedLaunch;
        var g=PlaySession.Exact(games,ticket.Renderer);
        if(TraceFor(g)!=trace){ClearTrace();return;}
        var link=g.Scaling;
        var scaling=link!=null&&link.Ready;
        if(!scaling&&trace.Has("Game in foreground")){launchPulse.Interval=10000;return;}
        Game helper;
        var file=scaling?HelperFile(games,out helper):null;
        var dispatcher=view.Dispatcher;
        probingLaunch=true;
        System.Threading.ThreadPool.QueueUserWorkItem(delegate{
            bool focused=false;
            try{focused=trace.Observe(ticket.Renderer,ticket.Sent,file);}
            catch(InvalidOperationException){trace.Mark("Process ended or changed");}
            catch(System.ComponentModel.Win32Exception){trace.Mark("Process observation unavailable");}
            catch(Exception){trace.Mark("Observation unavailable");}
            if(dispatcher.HasShutdownStarted)return;
            dispatcher.BeginInvoke(new Action(delegate{
                probingLaunch=false;
                if(!focused||!scaling||trace!=latestLaunch||IsDisposed||Disposing||busy||diskStopped||
                    !inventoryLoaded||TraceFor(g)!=trace||!games.Contains(g)||g.Scaling!=link)return;
                if(steamWatch==null){trace.Mark("Game watch off");return;}
                if(readingProfiles||polling||checkingScale||!Enabled||finder!=null||checkingLaunch||lastGame!=null){
                    if(!checkingScale)trace.Mark("Waiting for watch or setup");return;
                }
                try{
                    var session=Latest(g);
                    if(session!=null&&session.Consumed&&session.Key==trace.SessionKey)return;
                    EnsureLossless(g);
                }catch(Exception ex){if(Game.DiskFault(ex))HaltMonitoring();else Notify(ex.Message);}
            }));
        });
    }
}
