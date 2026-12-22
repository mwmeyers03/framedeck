using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

// No command or launch delegate is retained here. Continuing a check can
// only extend the foreground observation period for the original request.
enum LaunchPhase { Store,Waiting,Delayed,Paused,Changed }

// In-memory store and renderer evidence only. Never serialize this with the
// shelf or the performance journal. Matching a name cannot establish a run.
sealed class SessionOrigin {
    readonly string manifest,provider,registration,registeredRoot,registeredExe,registeredBuild,epicLocation;
    readonly string route,renderer;
    readonly bool registered;
    internal readonly string FileIdentity;
    internal SessionOrigin(Game g,string stamp){
        var entry=g.Launcher;
        manifest=g.Install.FileName;
        provider=g.Platform;
        registered=entry!=null;
        if(registered){
            registration=entry.Id;registeredRoot=entry.Root;
            registeredExe=entry.Exe;registeredBuild=entry.Build;epicLocation=entry.EpicInstall;
        }
        route=StoreRoute(g);
        renderer=PlaySession.Renderer(g);
        FileIdentity=stamp;
    }
    internal bool Matches(Game g){
        if(!PlaySession.Observable(g)||g.Platform!=provider||g.Install.FileName!=manifest||
            !String.Equals(PlaySession.Renderer(g),renderer,StringComparison.OrdinalIgnoreCase))return false;
        var entry=g.Launcher;
        if(registered!=(entry!=null))return false;
        if(entry!=null&&(
            entry.Id!=registration||entry.Root!=registeredRoot||entry.Exe!=registeredExe||
            entry.Build!=registeredBuild||entry.EpicInstall!=epicLocation))return false;
        return StoreRoute(g)==route;
    }
    static string StoreRoute(Game game){
        var adapter=StoreAdapter.ForPlay(game);
        return adapter==null?null:adapter.Route(game);
    }
    internal bool Accepts(string observed){
        return FileIdentity==null||FileIdentity==observed;
    }
}

sealed class LaunchTicket {
    internal readonly string Key,Build,Renderer,Name,Platform,AppId;
    internal readonly DateTime Sent;
    internal DateTime Since {get;private set;}
    internal LaunchPhase Phase {get;private set;}
    internal bool Checking {get{return Phase==LaunchPhase.Waiting||Phase==LaunchPhase.Delayed;}}
    internal bool Attention {get{return Phase==LaunchPhase.Delayed||Phase==LaunchPhase.Paused||Phase==LaunchPhase.Changed;}}
    internal bool CanDismiss {get{return Attention||Since!=Sent;}}
    internal bool Special {get{return Key==PlayShelf.LongshotKey;}}
    internal static bool SameSelection(Game g,string key,string build,string renderer,InstallWatch watch){
        return key!=null&&PlayShelf.Key(g)==key&&g.Install.Key==build&&
            (watch==null||!WatchNotice.Invalidates(watch.Notice(build)))&&
            String.Equals(PlaySession.Renderer(g),renderer,StringComparison.OrdinalIgnoreCase);
    }
    internal readonly SessionOrigin Origin;
    string changedHelp;
    LaunchTicket(string key,string build,string app,string renderer,string name,string platform,DateTime at,SessionOrigin origin=null){
        Origin=origin;
        Key=key;Build=build;AppId=app;Renderer=renderer;Name=name;Platform=platform;
        Sent=Since=at;Phase=renderer==null?LaunchPhase.Store:LaunchPhase.Waiting;
    }
    internal static LaunchTicket Create(Game g,string longshotPath,List<Game> inventory,bool remember,DateTime at,string stamp=null){
        if(g==null&&longshotPath!=null)return new LaunchTicket(PlayShelf.LongshotKey,null,null,remember?longshotPath:null,
            "Longshot","Longshot Launcher",at);
        string key=PlayShelf.Key(g);
        if(key==null||GamePlay.Route(g)==null)return null;
        string file=PlaySession.Renderer(g);
        bool watch=remember&&CanMatch(g,file,inventory);
        return new LaunchTicket(key,g.Install.Key,g.AppId,watch?file:null,watch?g.Name:null,g.Platform,at,watch?new SessionOrigin(g,stamp):null);
    }
    static bool CanMatch(Game g,string file,List<Game> games){
        return PlaySession.Observable(g)&&PlaySession.Exact(games,file)==g&&
            !Compare.RestrictedName(games,Path.GetFileName(file));
    }
    internal bool Current(List<Game> games,InstallWatch watch){
        return Phase!=LaunchPhase.Changed&&Issue(games,watch)==null;
    }
    internal string Issue(List<Game> games,InstallWatch watch){
        if(Special)return null;
        var matches=games.Where(candidate=>candidate.AppId==AppId&&PlayShelf.Key(candidate)==Key).Take(2).ToArray();
        if(matches.Length!=1)return matches.Length==0?"The selected install is missing. Check its drive and rescan with F5.":
            "Several entries match this install. Check the library folders and rescan with F5.";
        var g=matches[0];
        if(g.Install.Key!=Build||watch!=null&&WatchNotice.Invalidates(watch.Notice(Build)))
            return "The game build changed. Let the update finish and rescan with F5.";
        if(!String.Equals(PlaySession.Renderer(g),Renderer,StringComparison.OrdinalIgnoreCase))
            return "The selected renderer changed. Check Game setup and rescan with F5.";
        if(!CanMatch(g,Renderer,games))
            return "The renderer is shared or cannot be monitored safely. Review Game setup before checking again.";
        if(GamePlay.Route(g)==null)return "Launch readiness changed. Review Game setup and rescan with F5.";
        if(Origin==null||!Origin.Matches(g))
            return "The store registration changed. Rescan with F5 and check the installation before playing again.";
        return null;
    }
    internal void Advance(DateTime now){
        if(!Checking)return;
        var age=now-Since;
        if(age<TimeSpan.Zero||age>=TimeSpan.FromMinutes(5))Phase=LaunchPhase.Paused;
        else if(age>=TimeSpan.FromSeconds(90))Phase=LaunchPhase.Delayed;
    }
    internal const string Replaced="The game executable changed after dispatch. Finish the update and rescan with F5.";
    internal void Changed(string why=null){changedHelp=why;Phase=LaunchPhase.Changed;}
    internal bool Resume(DateTime now){
        if((Phase!=LaunchPhase.Paused&&Phase!=LaunchPhase.Delayed)||now<Sent)return false;
        Since=now;Phase=LaunchPhase.Waiting;return true;
    }
    internal bool Matches(PlaySession s,DateTime now){
        if(Phase==LaunchPhase.Store||Phase==LaunchPhase.Changed||s==null||s.Key!=Key||s.Build!=Build||
            !s.Recent(now)||s.Started<Sent||!s.ValidProcess)return false;
        return String.Equals(s.RendererPath,Renderer,StringComparison.OrdinalIgnoreCase)&&
            (Origin==null||Origin.Accepts(s.RendererStamp));
    }
    internal string Title {
        get{
            switch(Phase){
                case LaunchPhase.Waiting:return "Waiting for the game";
                case LaunchPhase.Delayed:return "Start unconfirmed";
                case LaunchPhase.Paused:return "Launch check paused";
                case LaunchPhase.Changed:return "Installation changed";
                default:return "Sent to "+Platform;
            }
        }
    }
    internal string Help {
        get{
            switch(Phase){
                case LaunchPhase.Waiting:return "Bring the game to the foreground when it opens.";
                case LaunchPhase.Delayed:return "Check "+Platform+" for updates or sign-in. FrameDeck is still looking for the game.";
                case LaunchPhase.Paused:return "If the game opened, check again and switch to its window.";
                case LaunchPhase.Changed:return changedHelp??"The old launch no longer matches. Dismiss it and review the current installation.";
                default:return "FrameDeck won’t monitor this launch. Check the game in "+Platform+".";
            }
        }
    }
}

// Snapshot the handoffs and live processes, but always consult the current
// inventory and the monitor's thread-safe build notice before accepting data.
sealed class PlayProbe {
    internal readonly List<Game> Games;
    internal readonly PlaySession[] Active;
    readonly LaunchTicket[] tickets;
    readonly InstallWatch watch;
    readonly Dictionary<int,long> retired;
    internal PlaySession Rejected { get;private set; }
    internal LaunchTicket RejectedTicket { get;private set; }
    internal PlayProbe(List<Game> games,InstallWatch monitor,PlaySession[] sessions,LaunchTicket[] requests,Dictionary<int,long> invalid){
        retired=invalid;
        Games=games;watch=monitor;Active=sessions;tickets=requests;
    }
    internal PlaySession Previous(PlaySession s){
        return Active.FirstOrDefault(p=>!p.Closed&&p.Pid==s.Pid&&p.Started==s.Started&&p.Run==s.Run&&p.Key==s.Key&&p.Build==s.Build&&
            String.Equals(p.RendererPath,s.RendererPath,StringComparison.OrdinalIgnoreCase));
    }
    bool Enrolled(Game game){
        return watch!=null&&watch.Includes(game)&&!WatchNotice.Invalidates(watch.Notice(game.Install.Key));
    }
    bool PassiveLongshot(string path){
        return watch!=null&&watch.Other&&watch.Drives.Any(d=>Catalog.Under(path,d));
    }
    internal bool MayInspect(string name,int pid){
        bool shot=String.Equals(name,"longshot-game.exe",StringComparison.OrdinalIgnoreCase);
        bool candidate=shot&&PassiveLongshot(Longshot.DataRoot)||
            Active.Any(s=>s.Pid==pid&&s.Direct&&Compare.SameName(s.RendererPath,name)&&Current(s))||
            tickets.Any(t=>t.Checking&&Compare.SameName(t.Renderer,name)&&t.Current(Games,watch))||
            !shot&&watch!=null&&Games.Any(g=>Compare.SameName(PlaySession.Renderer(g),name)&&PlaySession.Observable(g)&&Enrolled(g));
        return candidate&&!Compare.RestrictedName(Games,name);
    }
    internal bool Current(PlaySession s){Game ignored;return Current(s,out ignored);}
    bool Current(PlaySession s,out Game g){
        g=null;
        if(s==null||!s.ValidProcess||s.Closed||String.IsNullOrEmpty(s.RendererPath)||Compare.RestrictedName(Games,Path.GetFileName(s.RendererPath)))return false;
        if(s.IsLongshot)return s.Direct||PassiveLongshot(s.RendererPath);
        g=PlaySession.Exact(Games,s.RendererPath);
        return s.Fits(g)&&(watch==null||!WatchNotice.Invalidates(watch.Notice(s.Build)))&&(s.Direct||Enrolled(g));
    }
    internal void FileChanged(PlaySession s){
        Rejected=s;
        RejectedTicket=tickets.FirstOrDefault(t=>t.Key==s.Key&&t.Matches(s,s.Seen));
    }
    internal bool Allows(PlaySession s,DateTime now){Game ignored;return Allows(s,now,out ignored);}
    internal bool Allows(PlaySession s,DateTime now,out Game game){
        game=null;
        if(s==null||String.IsNullOrEmpty(s.Key)||!s.ValidProcess||!s.Recent(now))return false;
        long cutoff;
        if(retired.TryGetValue(s.Pid,out cutoff)&&s.Started.Ticks<=cutoff)return false;
        var item=tickets.FirstOrDefault(t=>t.Key==s.Key);
        var prior=Active.FirstOrDefault(p=>!p.Closed&&p.Pid==s.Pid&&p.Started==s.Started);
        if(prior!=null&&(prior.Key!=s.Key||prior.Build!=s.Build||!Current(prior)||
            !String.Equals(prior.RendererPath,s.RendererPath,StringComparison.OrdinalIgnoreCase)||
            prior.Origin!=null&&!prior.Origin.Accepts(s.RendererStamp))){
            Rejected=prior;
            return false;
        }
        if(item!=null){
            if(!item.Current(Games,watch)||!item.Checking&&watch==null)return false;
            if(item.Origin!=null&&!item.Origin.Accepts(s.RendererStamp)){
                if(s.Started>=item.Sent&&s.Build==item.Build&&
                    String.Equals(s.RendererPath,item.Renderer,StringComparison.OrdinalIgnoreCase)){
                    Rejected=s;RejectedTicket=item;
                }
                return false;
            }
            if(!item.Matches(s,now))return false;
            s.Direct=item.Checking;
        }else s.Direct=prior!=null&&prior.Direct;
        if(!Current(s,out game))return false;
        if(!s.IsLongshot&&s.Origin==null)s.Origin=new SessionOrigin(game,s.RendererStamp);
        return true;
    }
}

sealed partial class PlayTimeline {
    readonly Dictionary<string,PlaySession> active=new Dictionary<string,PlaySession>();
    internal bool HasActive {get{return active.Count!=0;}}
    internal PlaySession LatestActive(string key){
        PlaySession selected;
        if(key!=null)return active.TryGetValue(key,out selected)&&!selected.Closed?selected:null;
        return active.Values.Where(x=>!x.Closed).OrderByDescending(x=>x.Seen).FirstOrDefault();
    }
    // Publish snapshots to a running probe. A newer process with a reused PID
    // can still qualify. Invalidations persist until remembering is turned off.
    Dictionary<int,long> retired=new Dictionary<int,long>();
    internal void Invalidate(PlaySession session){
        if(session==null||String.IsNullOrEmpty(session.Key)||!session.ValidProcess)return;
        long ticks;
        if(retired.TryGetValue(session.Pid,out ticks)&&ticks>=session.Started.Ticks)return;
        var next=new Dictionary<int,long>(retired);next[session.Pid]=session.Started.Ticks;retired=next;
        PlaySession previous;
        if(active.TryGetValue(session.Key,out previous)&&previous.Run==session.Run)End(previous);
        var sample=Find(session.Key,session.Build);
        if(sample!=null&&sample.Run==session.Run)samples.Remove(Token(session.Key,session.Build));
        Revision++;
    }
    internal void RejectChanged(PlayProbe probe){
        if(probe.Rejected==null)return;
        var item=probe.RejectedTicket;
        if(item!=null&&item==Request(item.Key)&&item.Phase!=LaunchPhase.Changed){
            item.Changed(LaunchTicket.Replaced);Change();
        }
        Invalidate(probe.Rejected);
    }
    internal PlayProbe Probe(List<Game> games,InstallWatch watch){
        return new PlayProbe(games,watch,active.Values.ToArray(),sent.Values.ToArray(),retired);
    }
    internal bool Playing(string id,string build){
        PlaySession s;
        return id!=null&&active.TryGetValue(id,out s)&&!s.Closed&&s.Build==build;
    }
    internal void End(PlaySession session){
        PlaySession current;
        if(active.TryGetValue(session.Key,out current)&&current==session){
            current.Closed=true;active.Remove(session.Key);Revision++;
        }
    }
    readonly Dictionary<string,LaunchTicket> sent=new Dictionary<string,LaunchTicket>();
    internal int LaunchRevision;
    internal bool Waiting {get{return sent.Values.Any(x=>x.Checking);}}
    internal IEnumerable<LaunchTicket> Activity {get{return sent.Values.Where(x=>x.Phase!=LaunchPhase.Store)
        .OrderByDescending(x=>x.Attention).ThenByDescending(x=>x.Sent);}}
    internal LaunchTicket Request(string key){
        LaunchTicket item;
        return key!=null&&sent.TryGetValue(key,out item)?item:null;
    }
    void Change(){LaunchRevision++;Revision++;}
    internal void Sent(LaunchTicket item){
        if(item==null||sent.ContainsKey(item.Key))return;
        sent.Add(item.Key,item);Change();
    }
    internal void Expire(DateTime now){
        if(sent.Count==0)return;
        foreach(var item in sent.Values.ToArray()){
            if(item.Phase==LaunchPhase.Store){
                if(now<item.Sent||now-item.Sent>=TimeSpan.FromSeconds(90))Dismiss(item);
                continue;
            }
            var before=item.Phase;
            item.Advance(now);
            if(item.Phase!=before)Change();
        }
        // Limit abandoned cards. Never evict an active duplicate-launch guard.
        if(sent.Count>32)foreach(var item in sent.Values.Where(x=>x.Attention&&!x.Checking)
            .OrderBy(x=>x.Sent).Take(sent.Count-32).ToArray())Dismiss(item);
    }
    internal void Reconcile(List<Game> games,InstallWatch watch=null){
        foreach(var item in sent.Values){
            if(item.Phase==LaunchPhase.Store||item.Phase==LaunchPhase.Changed)continue;
            string issue=item.Issue(games,watch);
            if(issue!=null){item.Changed(issue);Change();}
        }
    }
    internal void CheckLongshot(LaunchTicket ticket,string renderer){
        if(ticket==null||!ticket.Special||ticket!=Request(ticket.Key)||ticket.Renderer==null||
            ticket.Phase==LaunchPhase.Changed||String.IsNullOrEmpty(renderer)||
            String.Equals(ticket.Renderer,renderer,StringComparison.OrdinalIgnoreCase))return;
        ticket.Changed();Change();
    }
    internal bool Resume(LaunchTicket item,List<Game> games,DateTime now,InstallWatch watch=null){
        if(item==null||Request(item.Key)!=item)return false;
        Reconcile(games,watch);
        if(!item.Resume(now))return false;
        Change();return true;
    }
    internal bool Dismiss(LaunchTicket item){
        if(item==null||Request(item.Key)!=item)return false;
        sent.Remove(item.Key);Change();return true;
    }
}

partial class Deck {
    void UpdateLaunchCheck(LaunchTicket ticket,bool dismiss){
        if(busy||diskStopped||checkingLaunch||page!=PlayPage||resultsOpen||timeline.Request(ticket.Key)!=ticket)return;
        if(dismiss){
            if(!ticket.CanDismiss||!timeline.Dismiss(ticket))return;
            Notify("Check dismissed. No game was opened or closed. Check the launcher before pressing Play again.");
        }else{
            if(!shelf.Remember||!inventoryLoaded)return;
            bool resumed=timeline.Resume(ticket,games,DateTime.UtcNow,steamWatch);
            if(resumed)nextProbe=DateTime.MinValue;
            Notify(resumed?"Checking the original request again. Switch to the game window if it opens.":ticket.Help);
        }
        playGeneration++;
        if(refreshHome!=null)refreshHome();
    }
    Action LaunchChecks(Panel parent){
        var area=Put(parent,Stack());
        int version=-1;
        return delegate{
            if(timeline.LaunchRevision==version)return;
            version=timeline.LaunchRevision;
            var focused=area.IsKeyboardFocusWithin?System.Windows.Input.Keyboard.FocusedElement as Button:null;
            Button replacement=null;
            area.Children.Clear();
            foreach(var ticket in timeline.Activity){
                var body=Stack();var actions=Stack(true);
                string description=ticket.Name+" on "+ticket.Platform;
                var title=Put(body,OneLine(ticket.Name+"    ·    "+ticket.Platform+"    ·    "+ticket.Title,14,ticket.Attention?Amber:Purple,true));
                title.ToolTip=title.Text;Gap(body,3);
                Put(body,Txt(ticket.Help,13,White));
                if(ticket.Attention&&ticket.Phase!=LaunchPhase.Changed){
                    var again=Put(actions,HomeButton("Check again","\uE72C",()=>UpdateLaunchCheck(ticket,false),
                        "Check launch again for "+description));
                    again.Tag=ticket;
                    if(focused!=null&&focused.Tag==ticket&&AutomationProperties.GetName(focused)==AutomationProperties.GetName(again))replacement=again;
                    again.ToolTip="Look for the game again without sending another launch request.";
                }
                if(ticket.CanDismiss){
                    var close=Put(actions,HomeButton("Dismiss",null,()=>UpdateLaunchCheck(ticket,true),
                        "Dismiss launch check for "+description));
                    close.Tag=ticket;
                    if(focused!=null&&focused.Tag==ticket&&AutomationProperties.GetName(focused)==AutomationProperties.GetName(close))replacement=close;
                    close.Margin=new Thickness(8,0,0,0);close.ToolTip="Stop this check and unlock Play. The game and launcher stay open.";
                }
                var panel=Put(area,Box(Pair(body,actions),12,Surface,12));panel.Margin=new Thickness(0,0,0,10);
            }
            if(focused!=null&&(replacement==null||!replacement.Focus())&&homeSearch!=null)homeSearch.Focus();
        };
    }
}
