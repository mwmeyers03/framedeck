using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Forms=System.Windows.Forms;

// Fixed labels only. An unmatched candidate cannot supply evidence. A later
// exact match can resolve an early miss, but never repair a broken binding.
sealed class LaunchMismatch {
    internal readonly string Reason,Next;
    internal readonly bool Lost;
    LaunchMismatch(string reason,string next,bool lost){
        Reason=reason;Next=next;Lost=lost;
    }
    internal static LaunchMismatch Find(string[] events){
        if(Array.IndexOf(events,"Renderer changed")>=0)
            return new LaunchMismatch("Renderer changed",LaunchTicket.Replaced,true);
        if(Array.IndexOf(events,"Launch match lost")>=0)
            return new LaunchMismatch("Installation match lost","Check the selected installation in Game setup and rescan before the next launch.",true);
        if(Array.IndexOf(events,"Run ambiguous")>=0)
            return new LaunchMismatch("Multiple game processes","Another process shared this name. Check the current game in Sessions before relying on this run.",true);
        if(Array.IndexOf(events,"Run changed")>=0)
            return new LaunchMismatch("Game process changed","This run can no longer be identified. Check the current game in Sessions.",true);
        int multiple=Array.IndexOf(events,"Multiple renderer candidates");
        int seen=Array.IndexOf(events,"Renderer detected");
        if(multiple>=0&&(seen<0||multiple>seen))
            return new LaunchMismatch("Multiple game processes","Several processes shared a name. Check the active instance in Sessions before the next launch.",seen>=0);
        if(seen>=0)return null;
        if(Array.IndexOf(events,"Different executable")>=0)
            return new LaunchMismatch("Different folder seen","A matching name ran from a different folder. Check the install location in Game setup.",false);
        if(Array.IndexOf(events,"Previous process")>=0)
            return new LaunchMismatch("Earlier process seen","That process started before this request. Check Sessions for an existing run.",false);
        return null;
    }
}

// One launch in memory, no persisted names, paths, arguments or counters.
// A milestone is the first observation, never a deduction about capture.
sealed class LaunchTrace {
    internal const int Limit=90000,Retention=300000;
    readonly Stopwatch clock=Stopwatch.StartNew();
    readonly List<KeyValuePair<string,long>> events=new List<KeyValuePair<string,long>>();
    internal readonly DateTime Started=DateTime.UtcNow;
    internal long Age {get{return clock.ElapsedMilliseconds;}}
    internal void Mark(string name){
        lock(events)Record(name,Age);
    }
    volatile LaunchMismatch issue;
    void Record(string name,long age){
        if(events.Count<48&&age>=0&&age<Limit&&!events.Any(x=>x.Key==name)){
            events.Add(new KeyValuePair<string,long>(name,age));
            if(name=="Renderer detected"||name=="Renderer changed"||name=="Launch match lost"||
               name=="Run changed"||name=="Run ambiguous"||name=="Multiple renderer candidates"||
               name=="Different executable"||name=="Previous process")
                issue=LaunchMismatch.Find(DiagnosticEvents());
        }
    }
#if FRAMEDECK_TEST
    internal void MarkAt(string name,long age){lock(events)Record(name,age);}
#endif
    internal static void CallWindows(LaunchTrace trace,bool clientOnly,Action send){
        if(trace!=null)trace.Mark(clientOnly?"Client dispatch":"Store dispatch");
        send();
        if(trace!=null)trace.Mark(clientOnly?"Client returned":"Store returned");
    }
    internal static LaunchTrace BeginCheck(){
        var trace=new LaunchTrace();
        trace.Mark("Play check started");
        return trace;
    }
    internal sealed class Handoff {
        internal string Route,When,Before,Checks,Windows,Observed,Guidance;
        internal bool Client;
    }
    static string Duration(long ms){
        return (ms==0?"<1":ms.ToString("N0",System.Globalization.CultureInfo.InvariantCulture))+" ms";
    }
    // Only report recorded, ordered milestones. Store calls can return long
    // before a game window exists. A client-only request never starts a probe.
    internal Handoff Timing(){
        lock(events){
            Func<string,string,long> elapsed=(from,to)=>{
                int a=events.FindIndex(x=>x.Key==from),b=events.FindIndex(x=>x.Key==to);
                if(a<0||b<=a||events[b].Value<events[a].Value)return -1;
                return events[b].Value-events[a].Value;
            };
            bool client=Has("Client dispatch");
            string send=client?"Client dispatch":"Store dispatch";
            string returned=client?"Client returned":"Store returned";
            long before=elapsed("Play check started",send),windows=elapsed(send,returned);
            if(before<0||windows<0||client&&Has("Store dispatch"))return null;
            var pieces=new List<string>();
            long slow=0;
            string hint=null;
            Action<string,string,string,string> part=(from,to,label,action)=>{
                long ms=elapsed(from,to);
                if(ms<0)return;
                if(action!=null){
                    if(from!="Play check started"&&elapsed("Play check started",from)<0)return;
                    if(to!=send&&elapsed(to,send)<0)return;
                }else if(from!=returned&&elapsed(returned,from)<0)return;
                pieces.Add(label+"   "+Duration(ms));
                if(action!=null&&ms>=250&&ms>slow){slow=ms;hint=action;}
                else if(action!=null&&ms==slow)hint=null;
            };
            part("Play check started","Worker queued","Initial checks","Review the selected game and any pending library changes.");
            part("Worker queued","Worker started","Worker queue","Repeat once the computer is idle to check the queue delay.");
            part("Worker started","Worker finished",client?"Shortcut lookup":"Game and store checks",
                client?"Check launcher shortcuts for moved or unavailable targets.":"Check the scan report for incomplete libraries or slow drives.");
            part("Worker finished","UI resumed","Waiting for Play","Compare again with other FrameDeck dialogs closed.");
            part("UI resumed","Final check","Selection recheck","Compare with a launch after the library finishes loading.");
            part("Final check",send,"Final verification","Check for pending game updates or changed settings.");
            var result=new Handoff{
                Client=client,When=Started.ToLocalTime().ToString("T"),
                Route=client?"Launcher only":Has("Fresh inventory match")?"Quick Play":"Game request",
                Before=Duration(before),Checks=String.Join("\n",pieces),Windows=Duration(windows)
            };
            if(client){
                result.Observed="Only the launcher was requested. Choose the game there. No game observation was started for this request.";
            }else if(issue!=null){
                result.Observed=issue.Reason+"\n"+issue.Next;
            }else{
                pieces.Clear();
                part(returned,"Renderer detected","Return to renderer sighting",null);
                part("Renderer detected","Game in foreground","Renderer to focus",null);
                part("Game in foreground","Helper requested","Focus to helper request",null);
                part("Helper requested","Helper start returned","Helper start call",null);
                part("Helper start returned","Scaling window observed","Return to scaling window",null);
                result.Observed=Observation()+(pieces.Count==0?"":"\n"+String.Join("\n",pieces));
            }
            if(windows>=250&&windows>slow)hint="The Windows call took the most time among measured handoff steps. Check whether the launcher was already open.";
            else if(windows==slow)hint=null;
            result.Guidance=hint??"Compare the same request with the launcher closed and already running.";
            return result;
        }
    }
    internal bool Has(string name){lock(events)return events.Any(x=>x.Key==name);}
    // Copy first sightings in order. The report maps only recognized events.
    internal string[] DiagnosticEvents(){
        lock(events)return events.Select(x=>x.Key).ToArray();
    }
    // First sightings are append-only. Include the run because renderer binding
    // can be completed after a marker. Duplicate polls leave the receipt intact.
    internal sealed class Receipt {
        readonly LaunchTrace source;
        readonly string run;
        readonly int count;
        internal Receipt(LaunchTrace trace){
            source=trace;
            if(source==null)return;
            lock(source.events){run=source.run;count=source.events.Count;}
        }
        internal bool Current(LaunchTrace trace){
            if(source!=trace)return false;
            if(source==null)return true;
            lock(source.events)return source.run==run&&source.events.Count==count&&source.Age<Retention;
        }
    }
    internal LaunchEvidence Evidence(){
        lock(events)return new LaunchEvidence(DiagnosticEvents(),!String.IsNullOrEmpty(run));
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
        var mismatch=issue;if(mismatch!=null)return mismatch.Reason;
        if(Has("Helper exited during startup"))return "Helper exited at startup";
        if(Has("Helper start failed"))return "Helper startup error";
        if(ObservationUnavailable()&&(Has("Helper process present")||Has("Scaling window observed")))return "Helper check unavailable";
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
        var mismatch=issue;if(mismatch!=null)return mismatch.Next;
        if(Has("Helper exited during startup"))return "The helper stopped during startup. Check its startup message.";
        if(Has("Helper start failed"))return "Helper startup error. Check the installation and startup message.";
        if(ObservationUnavailable())return Has("Game in foreground")?
            "Helper state unknown. Check Lossless Scaling while the game is in focus.":
            "FrameDeck could not observe the process. Check the running executable in Game setup.";
        if(Has("Scaling window observed"))return "Capture remains unknown. Check both Lossless Scaling overlay counters during motion.";
        if(Has("Helper process present"))return "Capture unknown. Check Auto Scale for this executable in Lossless Scaling.";
        if(Has("Helper requested"))return "FrameDeck requested the helper. Check Lossless Scaling for a startup error.";
        if(Has("Game watch off"))return "Game watch was off. Check Game watch if you want automatic helper startup.";
        if(Has("Automatic scaling off"))return "Automatic scaling was off. Review your choice in Game setup.";
        if(Has("Settings changed"))return "Refresh the game setup before retrying. Another change was detected.";
        if(Has("Above refresh"))return "Frame submissions were above refresh. Retry during a busy scene.";
        if(Has("Verification held"))return "Review the current scaling rule and manual choices in Game setup.";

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
    internal string SessionKey {get{lock(events)return run;}}
    internal bool OneCandidate(int count){
        if(count>1)Mark(run==null?"Multiple renderer candidates":"Run ambiguous");
        return count==1&&!BindingLost;
    }
    internal bool BindingLost {
        get {lock(events)return issue!=null&&issue.Lost;}
    }
    internal bool MatchRenderer(string key,DateTime started,DateTime sent,string expected,
                                Func<string> actual,Func<bool> current,Func<bool> exited){
        if(BindingLost)return false;
        if(run!=null&&run!=key){Mark("Run changed");return false;}
        if(started<sent){Mark("Previous process");return false;}
        if(exited())return false;
        if(!String.Equals(actual(),expected,StringComparison.OrdinalIgnoreCase)){
            Mark(run==null?"Different executable":"Run changed");return false;
        }
        if(!current()){Mark("Renderer changed");return false;}
        if(exited())return false;
        lock(events){
            if(BindingLost||Age>=Limit)return false;
            Mark("Renderer detected");if(!Has("Renderer detected"))return false;
            run=key;
        }
        return true;
    }
    internal bool Observe(LaunchTicket ticket,string helper){
        string file=ticket.Renderer;DateTime sent=ticket.Sent;
        var games=Process.GetProcessesByName(Path.GetFileNameWithoutExtension(file));
        try{
            if(!OneCandidate(games.Length))return false;
            var game=games[0];var started=game.StartTime.ToUniversalTime();
            string key=game.Id+"|"+started.Ticks;
            if(!MatchRenderer(key,started,sent,file,()=>game.MainModule.FileName,
                ()=>ticket.Origin==null||ticket.Origin.Accepts(SettingsSweep.Identity(file)),()=>game.HasExited))return false;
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
    LaunchTrace lastHandoff;
    void RememberHandoff(LaunchTrace trace){
        lastHandoff=shelf!=null&&shelf.Remember&&!diskStopped&&!shelfLocked&&trace!=null&&
            (trace.Has("Store returned")||trace.Has("Client returned"))?trace:null;
    }
    LaunchTrace.Handoff LastTiming(){
        if(lastHandoff==null)return null;
        if(shelf==null||!shelf.Remember||shelfLocked||diskStopped||lastHandoff.Age>=LaunchTrace.Retention){
            lastHandoff=null;return null;
        }
        return lastHandoff.Timing();
    }
    LaunchTrace latestLaunch;
    LaunchTicket observedLaunch;
    Forms.Timer launchPulse;
    bool probingLaunch;
    void ClearTrace(){
        lastHandoff=null;
        EndTrace();
    }
    void EndTrace(){
        if(launchPulse!=null){launchPulse.Stop();launchPulse.Dispose();launchPulse=null;}
        latestLaunch=null;observedLaunch=null;
    }
    void TrackLaunch(LaunchTrace trace,LaunchTicket ticket){
        ClearTrace();
        RememberHandoff(trace);
        if(shelf==null||!shelf.Remember||diskStopped||ticket==null||ticket.Renderer==null)return;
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
        if(trace.Age>=LaunchTrace.Retention){EndTrace();return;}
        if(trace.BindingLost||next==0||trace.Has("Scaling window observed")){
            launchPulse.Interval=10000;return;
        }
        if(trace.Has("Helper process present")||trace.Has("Helper requested")||trace.Has("Above refresh"))next=1000;
        if(launchPulse.Interval!=next)launchPulse.Interval=next;
        if(busy||!inventoryLoaded){trace.Mark("Waiting for inventory");return;}
        if(probingLaunch)return;
        var ticket=observedLaunch;
        var g=PlaySession.Exact(games,ticket.Renderer);
        if(TraceFor(g)!=trace){trace.Mark("Launch match lost");EndTrace();return;}
        var link=g.Scaling;
        var scaling=link!=null&&link.Ready;
        if(!scaling&&trace.Has("Game in foreground")){launchPulse.Interval=10000;return;}
        Game helper;
        var file=scaling?HelperFile(games,out helper):null;
        var dispatcher=view.Dispatcher;
        probingLaunch=true;
        System.Threading.ThreadPool.QueueUserWorkItem(delegate{
            bool focused=false;
            try{focused=trace.Observe(ticket,file);}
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
