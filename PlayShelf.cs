using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

// Display order only. Never deserialize a title, executable or a launch command.
// A game update keeps its pin, but a different folder or store is a new entry.
sealed class PlayShelf {
    internal const string Special="Longshot";
    internal static readonly string LongshotKey=TrialOutput.Digest("launcher",Special);
    internal static string Key(Game game){
        if(game==null||game.Install==null||String.IsNullOrWhiteSpace(game.Root)||
            String.IsNullOrWhiteSpace(game.AppId)||game.AppId!=game.Install.Id||
            !String.Equals(game.Root,game.Install.Root,StringComparison.OrdinalIgnoreCase))return null;
        return TrialOutput.Digest("library",game.Platform,game.AppId,game.Root.ToUpperInvariant());
    }
    readonly HashSet<string> pins=new HashSet<string>();
    readonly Dictionary<string,long> recent=new Dictionary<string,long>();
    internal bool Remember=true;
    internal int Revision;
    internal bool Pinned(string key){return key!=null&&pins.Contains(key);}
    internal long Last(string key){long t;return key!=null&&recent.TryGetValue(key,out t)?t:0;}
    internal void Toggle(string key){
        if(key==null)return;
        if(!pins.Remove(key)){
            if(pins.Count>=128)throw new IOException("Unpin a game before adding another.");
            pins.Add(key);
        }
        Revision++;
    }
    internal void Record(string key,DateTime now){
        if(!Remember||key==null||now.Ticks<=Last(key))return;
        recent[key]=now.Ticks;
        if(recent.Count>32)recent.Remove(recent.OrderBy(x=>x.Value).First().Key);
        Revision++;
    }
    internal void ClearRecent(){recent.Clear();Revision++;}
    internal void SetRemember(bool enabled){Remember=enabled;if(!enabled)ClearRecent();else Revision++;}
    static string Location(string home){return Path.Combine(home,"play-shelf-v1.txt");}
    internal static PlayShelf Load(string home){
        var shelf=new PlayShelf();
        string path=Location(home);
        if(!File.Exists(path))return shelf;
        Game.CheckPath(home);
        if(!SteamInstall.Regular(path)||new FileInfo(path).Length>16384)throw new IOException("Unexpected Play history file.");
        var rows=File.ReadAllLines(path);
        if(rows.Length<1||rows.Length>161||rows[0]!="on"&&rows[0]!="off")throw new IOException("Unknown Play history format.");
        shelf.Remember=rows[0]=="on";
        foreach(var row in rows.Skip(1)){
            var parts=row.Split(' ');long ticks;
            if(parts.Length!=3||!Regex.IsMatch(parts[0],@"\A[A-F0-9]{64}\z")||
               parts[1]!="0"&&parts[1]!="1"||!long.TryParse(parts[2],NumberStyles.None,CultureInfo.InvariantCulture,out ticks)||
               ticks>DateTime.MaxValue.Ticks||shelf.Pinned(parts[0])||shelf.Last(parts[0])!=0)
                throw new IOException("Invalid Play history entry.");
            if(parts[1]=="1")shelf.pins.Add(parts[0]);
            if(ticks>0&&shelf.Remember)shelf.recent.Add(parts[0],ticks);
        }
        if(shelf.pins.Count>128||shelf.recent.Count>32)throw new IOException("Too many Play history entries.");
        return shelf;
    }
    internal void Save(string home){
        Directory.CreateDirectory(home);Game.CheckPath(home);
        string path=Location(home),tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        var rows=new List<string>{Remember?"on":"off"};
        foreach(var id in pins.Union(recent.Keys).OrderBy(x=>x,StringComparer.Ordinal))
            rows.Add(id+" "+(Pinned(id)?"1":"0")+" "+Last(id).ToString(CultureInfo.InvariantCulture));
        try{
            using(var stream=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            using(var output=new StreamWriter(stream,new UTF8Encoding(false))){
                foreach(var line in rows)output.WriteLine(line);
                output.Flush();stream.Flush(true);
            }
            if(!File.Exists(path))File.Move(tmp,path);
            else if(SteamInstall.Regular(path))File.Replace(tmp,path,null);
            else throw new IOException("Unsafe Play history file.");
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
}

// Only exact renderer matches can produce automatic recents. Shortcut launches
// merely open a picker. Never assume a selected game was actually started.
sealed class PlaySession {
    internal string Key,Run,Build,RendererPath,ReadingNote,CounterNotice;
    internal int Pid;
    internal PerformancePoint Point;
    internal OutputSample Output;
    internal string ObservedProfile;
    internal bool ChangedProfile;
    internal DateTime ProfileSince;
    internal bool Closed,Direct,CounterUnavailable;
    internal DateTime Seen,Started,Sampled,Checked;
    internal string Headline,Detail;
    internal bool IsLongshot {get{return Key==PlayShelf.LongshotKey;}}
    internal bool Recent(DateTime now){return !Closed&&now>=Seen&&now-Seen<TimeSpan.FromSeconds(12);}
    internal bool StillRunning(){
        if(Closed||Pid<=0)return false;
        try{using(var p=Process.GetProcessById(Pid))return !p.HasExited&&p.StartTime.ToUniversalTime()==Started;}
        catch(ArgumentException){return false;}
        catch(InvalidOperationException){return false;}
        catch(System.ComponentModel.Win32Exception){return Recent(DateTime.UtcNow);}
    }
    internal bool Fits(Game game){
        return game!=null&&game.Install!=null&&Key==PlayShelf.Key(game)&&Build==game.Install.Key;
    }
    internal static string Renderer(Game g){
        if(g==null)return null;
        var link=g.Scaling;
        return link!=null&&link.Ready&&!link.NeedsProof?link.File:g.Exe;
    }
    internal static bool Observable(Game g){
        var file=Renderer(g);
        return g!=null&&g.Install!=null&&!g.Deferred&&!g.Incomplete&&!g.Ambiguous&&!g.Desktop&&!g.BrowseOnly&&
            !g.Blocked&&!g.Info.Protected&&!g.Info.Multiplayer&&!g.Info.NeedsNetwork&&!g.RecompCrash&&
            g.QueuedForScaling==null&&!g.RecompListing&&g.AppId!="993090"&&g.AppId!="228980"&&
            (g.Scaling==null||!g.Scaling.ExternalOnly&&!g.Scaling.NeedsProof)&&!String.IsNullOrEmpty(file)&&!String.IsNullOrEmpty(g.Root)&&g.Install.Id==g.AppId&&
            String.Equals(g.Install.Root,g.Root,StringComparison.OrdinalIgnoreCase)&&
            file.StartsWith(g.Root.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase)&&OtherStores.RenderName(file);
    }
    internal static Game Exact(IEnumerable<Game> games,string path){
        var matches=games.Where(g=>String.Equals(Renderer(g),path,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        return matches.Length==1&&Observable(matches[0])?matches[0]:null;
    }
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr hwnd,out int id);
    internal static PlaySession Read(PlayProbe scope,Func<Game,TimingPreview> previewFor){
        var inventory=scope.Games;
        int pid;
        IntPtr window=GetForegroundWindow();
        if(window==IntPtr.Zero||GetWindowThreadProcessId(window,out pid)==0||pid<=0)return null;
        using(var p=Process.GetProcessById(pid)){
            var name=p.ProcessName+".exe";
            bool special=String.Equals(name,"longshot-game.exe",StringComparison.OrdinalIgnoreCase);
            if(!scope.MayInspect(name,pid))return null;
            string path=p.MainModule.FileName;
            Game game=special?null:Exact(inventory,path);
            Longshot ls=null;
            if(special){
                ls=new Longshot();
                if(!ls.MatchesRenderer(path))return null;
            }else if(game==null)return null;
            DateTime started=p.StartTime.ToUniversalTime(),now=DateTime.UtcNow;
            string run=pid+"-"+started.Ticks;
            if(p.HasExited||GetForegroundWindow()!=window||GetWindowThreadProcessId(window,out pid)==0||pid!=p.Id)return null;
            var session=new PlaySession{Pid=p.Id,RendererPath=path,Key=special?PlayShelf.LongshotKey:PlayShelf.Key(game),
                Run=run,Build=special?null:game.Install.Key,Seen=now,Started=started};
            if(!scope.Allows(session,now))return null;
            var prior=scope.Previous(session);
            bool same=prior!=null;
            if(same)session.ContinueRun(prior);
            if(special&&(now-session.Checked).TotalSeconds>=5){
                session.Checked=now;
                string line="";bool measured=false,available=false;
                try{line=ls.SessionMeasurement(pid,started.ToFileTimeUtc(),out session.Point,out session.Sampled,out measured,out available);}
                catch(Exception ex){if(Game.DiskFault(ex))throw;}
                session.ApplyCounter(line,measured,available);
            }else if(!special&&Deck.UsableEncore(game)&&(now-started).TotalSeconds>=35&&
                (now-session.Checked).TotalSeconds>=20){
                // The preview requires matching status and timing files. A stale
                // PID, CSV-only chart or prior launch can never supply this card.
                session.ClearReading();
                session.ReadingNote="Waiting for matching Encore timing files. Retrying automatically.";
                try{
                    var preview=previewFor(game);
                    session.ChangedProfile|=game.MixedDisplay(preview.State);
                    // A display change retires comparisons, but a fresh paired
                    // interval can still report actual measured rates.
                    if(PerformanceRun.Id(game.CheckedFiles)&&PostPlay.Installation(game)!=game.CheckedFiles){
                        session.ReadingNote="Game files changed. Refresh the library before checking output.";
                    }else if(session.Capture(preview,p.Id,now,game.AppId,game.CheckedFiles)&&!session.ChangedProfile&&
                       PerformanceRun.Id(game.CheckedFiles)&&!String.IsNullOrWhiteSpace(game.Install.Build)){
                        var output=TrialOutput.Foreground(preview.State);
                        if(output!=null&&output.Hz==game.ObservedTarget(preview.State)){
                            session.Point=PerformancePoint.Encore(preview,output,now);
                            if(session.Point!=null){
                                session.Point.Scope=TrialOutput.Digest(session.Point.Scope,game.CheckedFiles);
                                session.ConfirmProfile(prior,now);
                                if(session.ChangedProfile)session.DescribeReading(preview,game.AppId);
                            }
                        }
                    }
                }catch(OperationCanceledException){throw;}
                catch(Exception ex){if(Game.DiskFault(ex))throw;}
                session.Checked=now;
            }else if(same&&!special)session.ProfileSince=prior.ProfileSince;
            return session;
        }
    }
    internal void ApplyCounter(string line,bool measured,bool available=true){
        CounterUnavailable=!available;
        ReadingNote=CounterNotice=null;
        if(!available){ClearReading();ReadingNote=Longshot.CounterHelp;return;}
        if(String.IsNullOrWhiteSpace(line)){
            ClearReading();ReadingNote="Waiting for fresh DLSS counters from the Longshot game window.";return;
        }
        var pieces=line.Split('\n');
        if(!measured){
            ClearReading();
            ReadingNote=pieces.Length>1?pieces[1]:pieces[0].Split('·')[0].Trim();
            return;
        }
        var fields=pieces[0].Split('·');
        Headline=fields[0].Trim();
        Detail=String.Join(" · ",fields.Skip(1).Take(2).Select(t=>t.Trim()));
        if(pieces.Length>1)Detail=CounterNotice=pieces[1];
    }
    // Previous() has matched the renderer, process start, title and build.
    // A gap resets the observation span, never the identity or a mixed run.
    internal void ContinueRun(PlaySession prior){
        Output=prior.Output;Headline=prior.Headline;Detail=prior.Detail;Sampled=prior.Sampled;Checked=prior.Checked;
        ReadingNote=prior.ReadingNote;CounterNotice=prior.CounterNotice;CounterUnavailable=prior.CounterUnavailable;
        ChangedProfile=prior.ChangedProfile;ObservedProfile=prior.ObservedProfile;
    }
    internal void ConfirmProfile(PlaySession prior,DateTime now){
        ObservedProfile=TrialOutput.Digest(Point.Scope,Point.Factor.ToString(),Point.Target.ToString());
        if(prior!=null&&(prior.ChangedProfile||prior.ObservedProfile!=null&&prior.ObservedProfile!=ObservedProfile))ChangedProfile=true;
        ProfileSince=prior!=null&&prior.ProfileSince!=default(DateTime)&&prior.ObservedProfile==ObservedProfile&&prior.Checked<=now&&
            now-prior.Checked<=TimeSpan.FromSeconds(28)?prior.ProfileSince:now;
        if(ChangedProfile||Point.At>now.AddSeconds(2)||Point.At-ProfileSince<TimeSpan.FromSeconds(30))Point=null;
    }
    void ClearReading(){
        Output=null;Headline=Detail=null;Sampled=default(DateTime);Point=null;
    }
    internal bool Capture(TimingPreview p,int pid,DateTime now,string id,string binding=null){
        ClearReading();
        ReadingNote="Waiting for timing data from this launch.";
        if(p==null||p.State==null||p.State.process==null||p.State.process.id!=pid||
            Math.Abs((SessionHistory.Start(p.State.process)-Started).TotalSeconds)>2||
            p.Scene!=null&&p.Scene.End<Started)return false;
        ReadingNote=p.EvidenceIssue(now);
        if(ReadingNote!=null)return false;
        var scene=p.Scene;
        Sampled=scene.End;
        Output=new OutputSample(p,binding,Run);
        Headline=scene.BatchFps.ToString("F0")+" FPS median  ·  "+scene.Factor+"×";
        DescribeReading(p,id);
        return true;
    }
    void DescribeReading(TimingPreview p,string id){
        var scene=p.Scene;
        Detail=scene.Limit+(!ChangedProfile&&scene.Target>0?"  ·  "+scene.HitRate.ToString("F0")+"% of batches hit "+scene.Target+" FPS":"")+
            "  ·  "+p.Chart.Hitches+" hitches\n"+(ChangedProfile?
                "Display or graphics setup changed. Comparisons are paused for this launch.":scene.Advice(id));
    }
}

// Only matched sessions can enter the shelf. Launch checks have a separate lifetime.
sealed partial class PlayTimeline {
    readonly Dictionary<string,PlaySession> samples=new Dictionary<string,PlaySession>();
    internal int Revision;
    static string Token(string id,string build){return id+"|"+build;}
    internal bool Match(PlaySession s,PlayProbe scope,DateTime now){
        if(!scope.Allows(s,now))return false;
        string token=Token(s.Key,s.Build);
        var item=Request(s.Key);
        if(item!=null&&item.Matches(s,now)){s.Direct=item.Checking;Dismiss(item);}
        active[s.Key]=s;
        PlaySession old;
        if(!samples.TryGetValue(token,out old)||old.Run!=s.Run||old.Sampled!=s.Sampled||old.Headline!=s.Headline||
            old.Detail!=s.Detail||old.ReadingNote!=s.ReadingNote||old.CounterUnavailable!=s.CounterUnavailable||old.Closed!=s.Closed)
            Revision++;
        samples[token]=s;
        if(samples.Count>32)samples.Remove(samples.OrderBy(x=>x.Value.Seen).First().Key);
        return true;
    }
    internal PlaySession Find(string id,string build){
        PlaySession s;
        return id!=null&&samples.TryGetValue(Token(id,build),out s)?s:null;
    }
    internal void ClearSamples(){samples.Clear();Revision++;}
    internal void Clear(){samples.Clear();sent.Clear();active.Clear();Change();}
}
