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
    internal static string Location(string home){return Path.Combine(home,"play-shelf-v1.txt");}
    const int Page=16384, Seal=64;
    byte[] original;
    Compare.FileId identity;
    string source;
    internal bool Recovered {get;private set;}
    internal bool HasSnapshot {get{return original!=null;}}
    static int change;
    internal static int Changes {get{return System.Threading.Thread.VolatileRead(ref change);}}
    static IOException Changed(){
        return new IOException("Play preferences changed or are unavailable. Reload them before saving.");
    }
    static bool Present(string path){
        try {File.GetAttributes(path);return true;}
        catch(FileNotFoundException){return false;}
        catch(DirectoryNotFoundException){return false;}
    }
    static byte[] Read(string home,FileStream stream,out Compare.FileId info){
        Game.CheckPath(home);
        if(stream.Length>2*Page+Seal||!SteamInstall.Regular(Location(home))||
            !Compare.GetFileInformationByHandle(stream.SafeFileHandle,out info)||info.links!=1)throw Changed();
        stream.Position=0;
        var bytes=new byte[(int)stream.Length];
        for(int i=0;i<bytes.Length;){
            int n=stream.Read(bytes,i,bytes.Length-i);
            if(n==0)throw Changed();
            i+=n;
        }
        return bytes;
    }
    static byte[] Hash(byte[] bytes){
        using(var hash=System.Security.Cryptography.SHA256.Create())return hash.ComputeHash(bytes);
    }
    static byte[] Padded(byte[] text){
        var page=new byte[Page];
        Buffer.BlockCopy(text,0,page,0,text.Length);
        return page;
    }
    // Old readers reject files larger than one page. Only an intact pending
    // record matching the prior or new page can supply a recoverable pin list.
    static byte[] Snapshot(byte[] raw){
        if(raw.Length<=Page)return raw;
        if(raw.Length<=Page+Seal)throw Changed();
        var next=raw.Skip(Page+Seal).ToArray();
        var before=raw.Skip(Page).Take(32).ToArray();
        var first=raw.Take(Page).ToArray();
        if(!Hash(before.Concat(next).ToArray()).SequenceEqual(raw.Skip(Page+32).Take(32))||
            !Hash(first).SequenceEqual(before)&&!first.SequenceEqual(Padded(next)))throw Changed();
        return next;
    }
    internal static PlayShelf Load(string home){
        var shelf=new PlayShelf();
        string path=Location(home);
        shelf.source=Path.GetFullPath(path);
        if(!Present(path))return shelf;
        Game.CheckPath(home);
        if(!SteamInstall.Regular(path))throw Changed();
        using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
            shelf.original=Read(home,stream,out shelf.identity);
        shelf.Recovered=shelf.original.Length>Page;
        var lines=new List<string>();
        using(var reader=new StreamReader(new MemoryStream(Snapshot(shelf.original)),new UTF8Encoding(false,true),true)){
            string row;
            while((row=reader.ReadLine())!=null)lines.Add(row);
        }
        string[] rows=lines.ToArray();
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
        if(shelf.Recovered)shelf.SetRemember(false);
        return shelf;
    }
    void CheckHome(string home){
        if(source!=null&&!String.Equals(source,Path.GetFullPath(Location(home)),StringComparison.OrdinalIgnoreCase))throw Changed();
        Game.CheckPath(home);
    }
    void Validate(string home,FileStream stream){
        Compare.FileId current;
        var bytes=Read(home,stream,out current);
        if(original==null?bytes.Length!=0:!identity.Same(current)||!original.SequenceEqual(bytes))throw Changed();
    }
    // Capture the revision on the UI and compare it on the existing probe worker.
    internal Action Audit(string home){
        var before=original;
        var id=identity;
        return delegate {
            string path=Location(home);
            if(before==null){if(Present(path))throw Changed();return;}
            CheckHome(home);
            if(!SteamInstall.Regular(path))throw Changed();
            using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
                Compare.FileId found;
                if(!Read(home,stream,out found).SequenceEqual(before)||!id.Same(found))throw Changed();
            }
        };
    }
    internal FileStream Guard(string home,bool allowHistory){
        if(Recovered||Remember!=allowHistory)throw Changed();
        if(original==null)Save(home);
        CheckHome(home);
        var stream=new FileStream(Location(home),FileMode.Open,FileAccess.Read,FileShare.Read);
        try {Validate(home,stream);return stream;}
        catch {stream.Dispose();throw;}
    }
#if FRAMEDECK_TEST
    internal Action<int> Interruption;
#endif
    void Step(int n){
#if FRAMEDECK_TEST
        if(Interruption!=null)Interruption(n);
#endif
    }
    static void Write(FileStream stream,long offset,byte[] bytes){
        stream.Position=offset;
        stream.Write(bytes,0,bytes.Length);
        stream.Flush(true);
    }
    void Publish(string home,FileStream stream,byte[] next){
        Write(stream,0,Padded(next));
        Step(2);
        Compare.FileId current;
        var raw=Read(home,stream,out current);
        if(!Snapshot(raw).SequenceEqual(next)||!raw.Take(Page).SequenceEqual(Padded(next)))throw Changed();
        stream.SetLength(next.Length);
        stream.Flush(true);
        Step(3);
        if(!Read(home,stream,out identity).SequenceEqual(next))throw Changed();
        original=next;
    }
    internal void Save(string home){
        string path=Location(home);
        Directory.CreateDirectory(home);
        CheckHome(home);
        if(original!=null&&!SteamInstall.Regular(path))throw Changed();
        if(Recovered&&Remember)throw Changed();
        var rows=new List<string>{Remember?"on":"off"};
        foreach(var id in pins.Union(recent.Keys).OrderBy(x=>x,StringComparer.Ordinal))
            rows.Add(id+" "+(Pinned(id)?"1":"0")+" "+Last(id).ToString(CultureInfo.InvariantCulture));
        var next=Encoding.UTF8.GetBytes(String.Join("\r\n",rows)+"\r\n");
        if(next.Length>Page)throw Changed();
        using(var stream=new FileStream(path,original==null?FileMode.CreateNew:FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
            Validate(home,stream);
            System.Threading.Interlocked.Increment(ref change);
            byte[] current=original;
            if(current==null){
                current=Encoding.UTF8.GetBytes("off\r\n");
                Write(stream,0,current);
            }
            Step(0);
            // Pending recovery always writes an off snapshot, even when the
            // interrupted operation was an opt-in. Never replay that intent.
            var before=Hash(Recovered?current.Take(Page).ToArray():Padded(current));
            var intent=before.Concat(Hash(before.Concat(next).ToArray())).Concat(next).ToArray();
            Write(stream,Page,intent);
            if(stream.Length!=Page+intent.Length){
                stream.SetLength(Page+intent.Length);
                stream.Flush(true);
            }
            Step(1);
            Compare.FileId checkedFile;
            if(!Snapshot(Read(home,stream,out checkedFile)).SequenceEqual(next))throw Changed();
            Publish(home,stream,next);
            source=Path.GetFullPath(path);
            Recovered=false;
        }
    }
}

// Only exact renderer matches can produce automatic recents. Shortcut launches
// merely open a picker. Never assume a selected game was actually started.
sealed class PlaySession {
    internal string Key,Run,Build,RendererPath,ReadingNote,CounterNotice;
    internal SessionOrigin Origin;
    internal string RendererStamp;
    internal bool ValidProcess {get{
        return Pid>0&&Started!=default(DateTime)&&Started<=Seen&&Run==Pid+"-"+Started.Ticks;
    }}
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
        return game!=null&&game.Install!=null&&Key==PlayShelf.Key(game)&&Build==game.Install.Key&&
            (Origin==null||Origin.Matches(game)&&Origin.Accepts(RendererStamp));
    }
    internal static string Renderer(Game g){
        if(g==null)return null;
        var link=g.Scaling;
        return link!=null&&link.Ready&&!link.NeedsProof?link.File:g.Exe;
    }
    internal static bool Observable(Game g){
        var file=Renderer(g);
        return g!=null&&g.Install!=null&&!g.StoreConflict&&!StoreDiscovery.Changed(g)&&!g.Deferred&&!g.Incomplete&&!g.Ambiguous&&!g.Desktop&&!g.BrowseOnly&&
            g.Info!=null&&!g.Info.DuplicateRecord&&!g.Blocked&&!g.Info.Protected&&!g.Info.Multiplayer&&!g.Info.NeedsNetwork&&!g.RecompCrash&&
            g.QueuedForScaling==null&&!g.RecompListing&&g.AppId!="993090"&&g.AppId!="228980"&&
            (g.Scaling==null||!g.Scaling.ExternalOnly&&!g.Scaling.NeedsProof)&&!String.IsNullOrEmpty(file)&&!String.IsNullOrEmpty(g.Root)&&!String.IsNullOrWhiteSpace(g.AppId)&&g.Install.Id==g.AppId&&
            String.Equals(g.Install.Root,g.Root,StringComparison.OrdinalIgnoreCase)&&
            (g.Launcher==null||String.Equals(g.Launcher.Root,g.Root,StringComparison.OrdinalIgnoreCase))&&
            file.StartsWith(g.Root.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase)&&OtherStores.RenderName(file);
    }
    internal static bool ClaimsExecutable(Game game,string file){
        return game!=null&&!String.IsNullOrWhiteSpace(file)&&
            (String.Equals(game.Exe,file,StringComparison.OrdinalIgnoreCase)||
             String.Equals(Renderer(game),file,StringComparison.OrdinalIgnoreCase));
    }
    internal static Game Exact(IEnumerable<Game> games,string path){
        var matches=games.Where(g=>String.Equals(Renderer(g),path,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        if(matches.Length!=1||!Observable(matches[0]))return null;
        var game=matches[0];
        if(games.Any(other=>other!=null&&other!=game&&(ClaimsExecutable(other,path)||
            other.AppId==game.AppId&&String.Equals(other.Root,game.Root,StringComparison.OrdinalIgnoreCase))))return null;
        return game;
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
            if(!special)session.RendererStamp=SettingsSweep.Identity(path);
            if(!scope.Allows(session,now))return null;
            var prior=scope.Previous(session);
            bool same=prior!=null;
            if(same)session.ContinueRun(prior);
            if(special&&(now-session.Checked).TotalSeconds>=5){
                session.Checked=now;
                string line="";bool available=false;RendererFG.CounterReading reading=default(RendererFG.CounterReading);
                try{line=ls.SessionMeasurement(pid,started.ToFileTimeUtc(),out session.Point,out reading,out available);}
                catch(Exception ex){if(Game.DiskFault(ex))throw;}
                session.ApplyCounter(line,reading,available);
            }else if(!special&&session.HoldOverlappingTiming(game)){
                // Keep the active session, without carrying a prior reading across the conflict.
            }else if(!special&&Deck.UsableEncore(game)&&(now-started).TotalSeconds>=35&&
                (now-session.Checked).TotalSeconds>=20){
                // The preview requires matching status and timing files. A stale
                // PID, CSV-only chart or prior launch can never supply this card.
                    session.ClearDispute();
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
            if(p.HasExited||GetForegroundWindow()!=window||GetWindowThreadProcessId(window,out pid)==0||pid!=p.Id)return null;
            if(!special&&session.RendererStamp!=SettingsSweep.Identity(path)){
                scope.FileChanged(session);return null;
            }
            return session;
        }
    }
    internal bool HoldOverlappingTiming(Game game){
        if(game==null||!game.HasEncore||!EnhancementEvidence.Overlapping(game))return false;
            ClearDispute();
        ClearReading();
        ChangedProfile=true; ReadingNote=EnhancementEvidence.ResolveOverlap;
        return true;
    }
    internal SourceDispute Dispute;
    internal DateTime DisputedAt;
        internal string DisputeFiles;
        void ClearDispute(){
            Dispute=SourceDispute.None;DisputedAt=default(DateTime);DisputeFiles=null;
        }
    void RejectComparison(SourceDispute reason,DateTime at){
        if(reason==SourceDispute.None||Dispute!=SourceDispute.None||at<Started||at<Sampled)return;
        Dispute=reason;DisputedAt=at;
    }
    internal void ApplyCounter(string line,RendererFG.CounterReading reading,bool available=true){
            ClearDispute();
        if(reading.Current&&!reading.Matches(this))reading=default(RendererFG.CounterReading);
        if(available)RejectComparison(reading.Conflict,reading.Sampled);
        Sampled=reading.Sampled;
        ApplyCounter(reading.Current?line:null,reading.Live,available);
        if(!available)return;
        if(reading.Conflict!=SourceDispute.None)ReadingNote=SessionSource.Explain(reading.Conflict);
        if(reading.Live&&Headline!=null){
            Headline=String.Format(System.Globalization.CultureInfo.InvariantCulture,
                "{0:0.0} base   ·   {1:0.0} renderer FPS",reading.BaseRate,reading.RendererRate);
            Detail="Generated FPS unknown. "+Detail;
        }
        if(!reading.Comparable)Point=null;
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
            if(!IsLongshot&&prior.Run==Run&&prior.Build==Build){
                Dispute=prior.Dispute;DisputedAt=prior.DisputedAt;DisputeFiles=prior.DisputeFiles;
            }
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
            ClearDispute();
        var priorTime=Sampled;ClearReading();
        ReadingNote="Waiting for timing data from this launch.";
        if(p==null||p.State==null||p.State.process==null||p.State.process.id!=pid||
            Math.Abs((SessionHistory.Start(p.State.process)-Started).TotalSeconds)>2||
            p.Scene!=null&&p.Scene.End<Started)return false;
        SourceDispute dispute;
        ReadingNote=p.EvidenceIssue(now,false,out dispute);
        if(ReadingNote!=null){
            if(!IsLongshot&&dispute!=SourceDispute.None&&p.Scene.End>=priorTime&&p.Scene.End<=now&&
                PerformanceRun.Id(binding)&&Pid==pid)RejectComparison(dispute,p.Scene.End);
            if(Dispute!=SourceDispute.None){DisputeFiles=binding;ReadingNote=SessionSource.Explain(Dispute);}
            return false;
        }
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
        Game matched;
        if(!scope.Allows(s,now,out matched)){RejectChanged(scope);return false;}
        // Reuse the exact renderer match at UI handoff. Settings can change after sampling.
        if(!s.IsLongshot)s.HoldOverlappingTiming(matched);
        string token=Token(s.Key,s.Build);
        var item=Request(s.Key);
        if(item!=null&&item.Matches(s,now)){s.Direct=item.Checking;Dismiss(item);}
        active[s.Key]=s;
        PlaySession old;
        if(!samples.TryGetValue(token,out old)||old.Run!=s.Run||old.Sampled!=s.Sampled||old.Headline!=s.Headline||old.Dispute!=s.Dispute||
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
    internal void Clear(){samples.Clear();sent.Clear();active.Clear();retired=new Dictionary<int,long>();Change();}
}
