using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;

// Parse only explicit runtime observations. A settings echo, library load or
// a capability check cannot establish that a renderer actually made frames.
sealed class RecompSession {
    internal class Window {
        public string Mean,Low,Slow,Seconds;
        public bool Final;
    }
    internal Window First,Last;
    internal string Scale,Generator,Cost,Saved,Frames,Preset;
    internal bool Paused,Fatal,Partial;
    internal DateTime WriteTime;
    internal long Length;
    internal string Key;
    static readonly Regex Fps=new Regex(@"^\[host\] frametime: (exit|[0-9]+ s): [1-9]\d* frames in ([\d.]+) s, mean ([\d.]+) fps, 1% low ([\d.]+) fps, over 25 ms (\d+), 50 ms (\d+), 100 ms (\d+)");
    static readonly Regex Resolved=new Regex(@"^\[host\] dlaa: (DLSS|DLAA|FSR 3|XeSS), ([1-9]\d*) frames resolved \(scene (\d+x\d+), output (\d+x\d+)");
    static readonly Regex Generation=new Regex(@"^\[host\] dlssg: frame generation runs, ([2-6])x, (AMD FSR 3|NVIDIA DLSS) frame generation",RegexOptions.IgnoreCase);
    static readonly Regex Timing=new Regex(@"^\[host\] ffxfg: GPU time per frame made, mean of [1-9][0-9]*: ([0-9.]+) ms");
    internal static RecompSession Parse(TextReader log){
        var s=new RecompSession();
        string line;
        while((line=log.ReadLine())!=null){
            if(line.Length>4096)continue;
            if(line.StartsWith("FATAL:",StringComparison.Ordinal)){s.Fatal=true;continue;}
            if(!line.StartsWith("[host] ",StringComparison.Ordinal))continue;
            if(line.StartsWith("[host] dlssg: frame generation paused:"))s.Paused=true;
            if(line.StartsWith("[host] dlaa: DLSS feature created")){
                var p=Regex.Match(line,@"\bpreset ([A-Z])\b");if(p.Success)s.Preset=p.Groups[1].Value;
            }
            var match=Resolved.Match(line);
            if(match.Success){
                s.Scale=match.Groups[1].Value+"   ·   "+match.Groups[3].Value.Replace("x"," × ")+"   →   "+match.Groups[4].Value.Replace("x"," × ");
                s.Frames=match.Groups[2].Value;continue;
            }
            match=Generation.Match(line);
            if(match.Success){s.Generator=match.Groups[2].Value+"   ·   "+match.Groups[1].Value+"×";s.Paused=false;continue;}
            match=Timing.Match(line);
            if(match.Success){s.Cost=match.Groups[1].Value;continue;}
            match=Fps.Match(line);
            if(!match.Success)continue;
            s.Last=new Window{Final=match.Groups[1].Value=="exit",Seconds=match.Groups[2].Value,Mean=match.Groups[3].Value,Low=match.Groups[4].Value,Slow=match.Groups[5].Value};
            if(s.First==null)s.First=s.Last;
        }
        return s;
    }
    internal bool SamePanel(RecompSession other){
        if(other==null||Fatal!=other.Fatal||WriteTime.Ticks/TimeSpan.TicksPerMinute!=other.WriteTime.Ticks/TimeSpan.TicksPerMinute)return false;
        if(Fatal)return true;
        return Scale==other.Scale&&Generator==other.Generator&&Cost==other.Cost&&Saved==other.Saved&&Frames==other.Frames&&
            Preset==other.Preset&&Paused==other.Paused&&Partial==other.Partial&&(First==Last)==(other.First==other.Last)&&
            SameWindow(First,other.First)&&SameWindow(Last,other.Last);
    }
    static bool SameWindow(Window a,Window b){
        return a==b||a!=null&&b!=null&&a.Mean==b.Mean&&a.Low==b.Low&&a.Slow==b.Slow&&a.Seconds==b.Seconds&&a.Final==b.Final;
    }
    internal static string Preference(string input){
        var m=Regex.Matches(input,@"(?im)^\s*upscaling_quality\s*=\s*(native|quality|balanced|performance|ultra_performance)\s*$");
        return m.Count==1?m[0].Groups[1].Value.Replace('_',' '):null;
    }
    internal static RecompSession Read(Game game,RecompSession previous){
        if(!game.Recomp||game.Exe==null||game.Blocked||game.Incomplete||
           !Regex.IsMatch(game.Launcher.Id??"","^[a-zA-Z0-9][a-zA-Z0-9._-]{0,127}$"))return null;
        var folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),@"com.recomplauncher.app\game-output");
        string path=Path.Combine(folder,game.Launcher.Id+".log");
        if(!Directory.Exists(folder))return null;
        Game.CheckPath(folder);
        if(!SteamInstall.Regular(path))return null;
        var f=new FileInfo(path);
        string ini=Path.ChangeExtension(game.Exe,".ini");
        string key=game.Install.Key+"|"+(game.AstralGame?File.GetLastWriteTimeUtc(ini).Ticks:0);
        if(previous!=null&&previous.Key==key&&previous.Length==f.Length&&previous.WriteTime==f.LastWriteTimeUtc)return previous;
        // Limit I/O even after a very long session. Never copy raw log lines to
        // the library, a report file, the clipboard or the network.
        RecompSession result;
        using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
            const int limit=1048576;
            bool tail=stream.Length>limit;
            if(tail)stream.Seek(-limit,SeekOrigin.End);
            using(var reader=new StreamReader(stream,Encoding.UTF8)){
                if(tail)reader.ReadLine();
                result=Parse(reader);result.Partial=tail;
            }
        }
        result.Key=key;result.Length=f.Length;result.WriteTime=f.LastWriteTimeUtc;
        if(game.AstralGame&&SteamInstall.Regular(ini)&&new FileInfo(ini).Length<=524288){
            Game.CheckPath(game.Dir);
            result.Saved=Preference(File.ReadAllText(ini));
        }
        return result;
    }
}

partial class Game {
    internal RecompSession LastRun;
    internal bool RecompCrash {get{return Recomp&&LastRun!=null&&LastRun.Fatal;}}
}
partial class Deck {
    bool readingRecomp;
    DateTime nextRecomp;
    void PollRecomp(){
        if(readingRecomp||busy||diskStopped||DateTime.UtcNow<nextRecomp||steamWatch==null||!steamWatch.Other)return;
        var inventory=games;var all=games.Where(g=>g.Recomp&&g.Exe!=null&&!g.Blocked&&!g.Incomplete).ToArray();
        nextRecomp=DateTime.UtcNow.AddSeconds(Visible&&page==0&&Selected!=null&&Selected.Recomp?5:25);
        if(all.Length==0)return;
        var work=new BackgroundWorker();readingRecomp=true;
        var reports=new RecompSession[all.Length];
        work.DoWork+=delegate{
            for(int i=0;i<all.Length;i++){
                try{reports[i]=RecompSession.Read(all[i],all[i].LastRun);}
                catch(Exception ex){if(Game.DiskFault(ex))throw;reports[i]=all[i].LastRun;}
            }
        };
        work.RunWorkerCompleted+=delegate(object sender,RunWorkerCompletedEventArgs e){
            readingRecomp=false;work.Dispose();
            if(IsDisposed||diskStopped)return;
            if(e.Error!=null){if(Game.DiskFault(e.Error))HaltMonitoring();return;}
            if(inventory!=games||busy)return;
            bool reindex=false;
            for(int i=0;i<all.Length;i++)if(reports[i]!=all[i].LastRun){
                var g=all[i];bool failed=g.RecompCrash;g.LastRun=reports[i];
                if(failed!=g.RecompCrash)reindex=true;

            }
            if(reindex){indexed=null;if(Visible&&view!=null&&finder==null&&Enabled)Filter();}
            else if(Visible&&view!=null&&page==0&&finder==null&&Enabled&&refreshLog!=null)refreshLog();
        };
        work.RunWorkerAsync();
    }
    Action refreshLog;
    void RecompPanel(Game g){
        var slot=Put(below,new Decorator());
        RecompSession painted=null;
        refreshLog=delegate{
            if(Selected!=g||profile!=g||section!=0||g.LastRun==painted)return;
            var next=g.LastRun;
            if(next==null||!next.SamePanel(painted)){
                var content=Stack();
                RenderLog(content,next);
                slot.Child=content;
            }
            painted=next;
        };
        refreshLog();
    }
    void RenderLog(StackPanel parent,RecompSession s){
        if(s==null||!s.Fatal&&s.Last==null&&s.Generator==null&&s.Scale==null)return;
        var p=Stack();Put(parent,Box(p,19));Gap(parent);
        Put(p,Pair(Heading("Latest game log","\uE9D9"),Txt(s.WriteTime.ToLocalTime().ToString("MMM d   ·   HH:mm"),12,Muted)));
        if(s.Fatal){
            Gap(p,12);Put(p,Txt("The game reported a fatal error. This session cannot confirm a working setup.",14,Amber,true));
            return;
        }
        if(s.Scale!=null||s.Generator!=null){
            Gap(p,14);
            var signals=Columns(1.25,1);
            var up=CopyBlock(s.Scale??"Upscaling unconfirmed",s.Frames==null?"No resolved frame count":s.Frames+" resolved frames"+(s.Preset==null?"":"   ·   Preset "+s.Preset));
            var gen=CopyBlock(s.Generator??"Generation unconfirmed",s.Generator==null?"No active multiplier recorded":s.Paused?"Paused at last report":s.Cost==null?"Generation observed":s.Cost+" ms per generated frame");
            up.Margin=new Thickness(0,0,10,0);Put(signals,up);Put(signals,gen);Grid.SetColumn(gen,1);Put(p,signals);
        }
        if(s.Last!=null){
            Divider(p,14);
            var metrics=Columns(1,1);metrics.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            int col=0;
            foreach(var pair in new[]{Tuple.Create(s.Last.Mean,"Rendered FPS"),Tuple.Create(s.Last.Low,"1% low FPS"),Tuple.Create(s.Last.Slow,"Frames over 25 ms")}){
                var metric=Stack();Put(metric,Txt(pair.Item1,25,col==0?Green:White,true));Put(metric,Txt(pair.Item2,12,Muted));
                Put(metrics,metric);Grid.SetColumn(metric,col++);
            }
            Put(p,metrics);Gap(p,10);
            string text=(s.Last.Final?"Final ":"Latest ")+s.Last.Seconds+" seconds";
            if(s.First!=s.Last&&!s.Partial)text+="   ·   First report averaged "+s.First.Mean+" FPS with "+s.First.Slow+" frames over 25 ms";
            Put(p,Txt(text,12,Muted));
        }
        if(s.Saved!=null){
            Gap(p,10);Put(p,Txt("Saved quality   ·   "+(s.Saved=="native"?"Native (DLAA with DLSS)":s.Saved)+"   ·   The last run may have used a different setting.",13,Purple));
        }
    }
}
