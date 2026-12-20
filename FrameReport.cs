using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Globalization;
using System.ComponentModel;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Forms=System.Windows.Forms;

// One capture and one stream per report. These are intervals in the supplied
// export, not measurements of scanout, frame generation, or hardware load.
sealed class FrameCsv {
    internal const int ByteLimit=32*1024*1024,RowLimit=250000;
    internal string Application="",Pid="",Metric="";
    internal bool HasChain;
    internal int Excluded;
    internal double Duration,Median,P99,Peak,PeakAt,HitchLimit;
    internal int Count,Hitches,OverBudget,Refresh;
    internal bool SkippedFirst;
    internal double[] Peaks;
    double[] ordered,sorted;
    HitchSummary summary;
    internal HitchSummary Bursts(double limit){
        if(summary==null||summary.Limit!=limit)summary=new HitchSummary(ordered,limit);
        return summary;
    }
    internal double Interval(int index){return ordered[index];}
    double[] suffix;
    internal string TimingKey,ApplicationKey;
    internal string FileLabel="";
    internal string AppName {get{return Application.Replace('/','\\').Split('\\').Last();}}
    static bool Identity(string value){
        string digits=value.StartsWith("0x",StringComparison.OrdinalIgnoreCase)?value.Substring(2):value;
        return !digits.All(c=>c=='0')&&!new[]{"","-","NA","N/A","UNKNOWN","NULL","NONE","(NULL)"}.Contains(value,StringComparer.OrdinalIgnoreCase)&&
            !value.Any(c=>Char.IsControl(c)||Char.GetUnicodeCategory(c)==UnicodeCategory.Format);
    }
    internal bool Identified {get{return Identity(AppName)&&Pid!=""&&HasChain;}}
    internal string IntervalType {get{
        string key=Key(Metric);
        return key=="frametimems"||key=="frametimeinms"?"frametimems":key;
    }}
    internal int Above(double ms){
        int lo=0,hi=sorted.Length;
        while(lo<hi){
            int mid=lo+(hi-lo)/2;
            if(sorted[mid]<=ms)lo=mid+1;else hi=mid;
        }
        return sorted.Length-lo;
    }
    internal double PercentAbove(double ms){return 100.0*Above(ms)/Count;}
    // Highest whole reference in the report's range met by at least 95%
    // of these intervals. This cannot predict a monitor mode or an FPS cap.
    internal int BudgetFit {
        get{
            int lo=29,hi=601;
            while(hi-lo>1){
                int mid=(lo+hi)/2;
                if(Above(1000.0/mid)<=Count/20)lo=mid;else hi=mid;
            }
            return lo<30?0:lo;
        }
    }
    internal double TimeAbove(double ms){
        int n=Above(ms);
        return n==0?0:n==Count?100:Math.Min(100,100*suffix[Count-n]/Duration);
    }
    internal static string ApplicationPath(string name){
        string path=(name??"").Replace('/','\\');
        return path.Contains("\\")?TrialOutput.Digest("capture-app",path.ToUpperInvariant()):"";
    }
    static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    const string Bad="Invalid CSV. Use one UTF-8 header row and complete records.";
    const string Mixed="Multiple capture streams detected. Export one application, process, session and swap chain.";
    const string MetricHelp="Use one interval column in milliseconds, such as MsBetweenPresents or FrameTime [ms].";
    static string[] Fields(string line,char separator){
        if(line.Length>16384||line.Any(c=>Char.IsControl(c)&&c!='\t'))throw new InvalidDataException(Bad);
        var values=new List<string>();
        int p=0;
        for(;;){
            if(values.Count>=192)throw new InvalidDataException("The CSV has too many columns.");
            while(p<line.Length&&line[p]==' ')p++;
            if(p<line.Length&&line[p]=='"'){
                var value=new StringBuilder();
                p++;
                for(;;){
                    if(p==line.Length)throw new InvalidDataException(Bad);
                    char c=line[p++];
                    if(c=='"'){
                        if(p==line.Length||line[p]!='"')break;
                        p++;
                    }
                    value.Append(c);
                }
                while(p<line.Length&&line[p]==' ')p++;
                if(p<line.Length&&line[p]!=separator)throw new InvalidDataException(Bad);
                values.Add(value.ToString().Trim());
            }else{
                int first=p;
                while(p<line.Length&&line[p]!=separator){
                    if(line[p]=='"')throw new InvalidDataException(Bad);
                    p++;
                }
                values.Add(line.Substring(first,p-first).Trim());
            }
            if(p==line.Length)break;
            p++;
        }
        return values.ToArray();
    }
    static string Key(string s){
        return s.Trim().ToLowerInvariant().Replace(" ","").Replace("_","").Replace("[ms]","ms").Replace("(ms)","ms");
    }
    static int Column(string[] names,params string[] choices){
        int index=-1;
        for(int i=0;i<names.Length;i++)if(choices.Contains(names[i])){
            if(index!=-1)throw new InvalidDataException("Ambiguous CSV columns. "+MetricHelp);
            index=i;
        }
        return index;
    }
    static double Number(string s,char sep){
        if(sep==';')s=s.Replace(',','.');
        double v;
        if(s.Length>32||!double.TryParse(s,NumberStyles.AllowDecimalPoint,Inv,out v)||double.IsNaN(v)||double.IsInfinity(v))
            throw new InvalidDataException("Invalid numeric timing in the capture.");
        return v;
    }
    static string Same(string current,string next){
        if(next.Length==0||next.Length>512)throw new InvalidDataException("Missing or invalid stream identity.");
        if(current!=""&&!String.Equals(current,next,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException(Mixed);
        return next;
    }
    internal static FrameCsv Read(string path,int hz,CancellationToken cancel,FrameSeries selected=null){
        cancel.ThrowIfCancellationRequested();
        if(String.IsNullOrEmpty(path)||path.Length<4||path[1]!=':'||path[2]!='\\'||path.IndexOf(':',2)>=0||
           !String.Equals(Path.GetExtension(path),".csv",StringComparison.OrdinalIgnoreCase))
            throw new IOException("Choose a local CSV file.");
        if(!String.Equals(path,Path.GetFullPath(path),StringComparison.OrdinalIgnoreCase)||
            !path.Substring(3).Split('\\').All(GameArt.Sources.SafePart))
            throw new IOException("Choose a regular local CSV file.");
        var drive=new DriveInfo(Path.GetPathRoot(path));
        if(drive.DriveType!=DriveType.Fixed&&drive.DriveType!=DriveType.Removable)throw new IOException("Choose a local drive.");
        if(!LauncherIndex.Check(path,false)||!SteamInstall.Regular(path))throw new IOException("Choose a regular, locally available CSV.");
        using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
            if(stream.Length>ByteLimit)throw new InvalidDataException("Export a shorter capture under 32 MiB.");
            using(var reader=new StreamReader(stream,new UTF8Encoding(false,true),false)){
                var report=Parse(reader,hz,cancel,selected);
                report.FileLabel=Path.GetFileName(path);
                return report;
            }
        }
    }
    internal static FrameCsv Parse(TextReader reader,int hz,CancellationToken cancel,FrameSeries selected=null){
        cancel.ThrowIfCancellationRequested();
        string header=(reader.ReadLine()??"").TrimStart('\ufeff');
        if(header.Length==0||header.Length>16384)throw new InvalidDataException(Bad);
        char sep=header.Contains(";")?';':',';
        var original=Fields(header,sep);
        var names=original.Select(Key).ToArray();
        if(names.Any(n=>n.Length==0||n.Length>128)||names.Distinct().Count()!=names.Length)
            throw new InvalidDataException("Missing or duplicate CSV header.");
        int app=Column(names,"application","applicationname","processname","app","executable","executablename","process");
        int pid=Column(names,"processid","pid"),chain=Column(names,"swapchainaddress","swapchain","swapchainid");
        int session=Column(names,"session","sessionid","captureid","runid");
        int time=Column(names,"timeinseconds","timeinms","cpustarttime","timestampms","timestamp","timems");
        int metric=Column(names,"msbetweenpresents","msbetweenapppresents","frametimems","frametimeinms","frametime");
        if(metric<0||names[metric]=="frametime"&&
           (app<0||pid<0||chain<0||!names.Contains("cpustarttime")))throw new InvalidDataException(MetricHelp);
        var report=new FrameCsv{Metric=original[metric],Refresh=hz>=30&&hz<=2000?hz:0};
        var data=new List<double>();
        string line,source="",chainId="";
        // Only a renderer selected in the library can scope a wider export.
        // Never infer the game from row count or choose between swap chains.
        bool scoped=selected!=null&&selected.Expected!=""&&app>=0&&pid>=0&&chain>=0;
        var others=new HashSet<uint>();
        string lastApp=null;bool selectedName=false;
        uint rendererId=0;
        double stamp=-1;
        int lines=0;
        while((line=reader.ReadLine())!=null){
            if((++lines&255)==0)cancel.ThrowIfCancellationRequested();
            if(lines>RowLimit)throw new InvalidDataException("Choose a capture with at most 250,000 rows.");
            if(line.Length==0)continue;
            var row=Fields(line,sep);
            if(row.Length!=names.Length)throw new InvalidDataException(Bad);
            if(session>=0)source=Same(source,row[session]);
            if(pid>=0){
                uint id;
                if(!UInt32.TryParse(row[pid],NumberStyles.None,Inv,out id)||id==0)throw new InvalidDataException("Invalid process ID.");
                if(scoped){
                    if(lastApp!=row[app]){
                        lastApp=row[app];
                        string name=lastApp.Replace('/','\\').Split('\\').Last();
                        if(lastApp.Length>512||!Identity(lastApp)||!Identity(name))throw new InvalidDataException("Invalid application name.");
                        selectedName=String.Equals(name,selected.Expected,StringComparison.OrdinalIgnoreCase);
                    }
                    if(!selectedName){
                        if(id==rendererId)throw new InvalidDataException(Mixed);
                        others.Add(id);report.Excluded++;continue;
                    }
                    if(others.Contains(id))throw new InvalidDataException(Mixed);
                    rendererId=id;
                }
                report.Pid=Same(report.Pid,id.ToString(Inv));
            }
            if(app>=0)report.Application=Same(report.Application,row[app]);
            if(chain>=0)chainId=Same(chainId,row[chain]);
            if(time>=0){
                double at=Number(row[time],sep);
                if(at<stamp)throw new InvalidDataException("The capture timeline restarts. Export a single continuous session.");
                stamp=at;
            }
            string value=row[metric];
            bool missing=value==""||value=="NA"||value=="N/A";
            double ms=missing?0:Number(value,sep);
            if(data.Count==0&&ms==0&&!report.SkippedFirst){report.SkippedFirst=true;continue;}
            if(ms<.01||ms>60000)throw new InvalidDataException("An interval is missing or outside 0.01–60,000 ms. Check the export units.");
            if(ms>report.Peak){report.Peak=ms;report.PeakAt=report.Duration;}
            report.Duration+=ms;
            if(report.Refresh>0&&ms>1000.0/report.Refresh)report.OverBudget++;
            data.Add(ms);
        }
        cancel.ThrowIfCancellationRequested();
        report.HasChain=Identity(chainId);
        if(!Identity(report.Application))report.Application="";
        report.ApplicationKey=ApplicationPath(report.Application);
        report.Application=report.AppName;
        if(report.Excluded>0&&!report.Identified)
            throw new InvalidDataException("Could not isolate the selected renderer. Export its application, process and swap chain.");
        int count=report.Count=data.Count;
        if(count<100||report.Duration<1000)throw new InvalidDataException("Use at least 100 valid intervals totaling one second or more.");
        // Fingerprint the ordered intervals before sorting. A renamed copy
        // or a differently formatted export is not an independent capture.
        var raw=new byte[count*sizeof(double)];
        report.ordered=data.ToArray();
        Buffer.BlockCopy(report.ordered,0,raw,0,raw.Length);
        using(var sha=System.Security.Cryptography.SHA256.Create())report.TimingKey=BitConverter.ToString(sha.ComputeHash(raw));
        report.Peaks=new double[96];
        for(int i=0;i<count;i++){
            int k=i*report.Peaks.Length/count;
            report.Peaks[k]=Math.Max(report.Peaks[k],data[i]);
        }
        data.Sort();
        report.Median=(data[(count-1)/2]+data[count/2])/2;
        report.P99=data[(int)Math.Ceiling(.99*count)-1];
        report.HitchLimit=Math.Max(1000.0/30,2*report.Median);
        report.sorted=data.ToArray();
        report.suffix=new double[count];double sum=0;
        for(int i=count-1;i>=0;i--)report.suffix[i]=sum+=data[i];
        report.Hitches=report.Above(report.HitchLimit);
        return report;
    }
}

// All imports are staged. Only a complete, validated batch may replace the
// visible comparison. No file handles or source paths survive the import.
sealed class FrameSeries {
    internal const int Limit=8;
    readonly string expected,expectedPath;
    readonly List<FrameCsv> runs=new List<FrameCsv>();
    readonly List<string> sources=new List<string>();
    internal int Count {get{return runs.Count;}}
    internal IEnumerable<FrameCsv> Runs {get{return runs.AsReadOnly();}}
    internal FrameCsv First {get;private set;}
    internal FrameCsv Second {get;private set;}
    internal int Reference {get;private set;}
    internal bool Custom {get;private set;}
    // Read only existing inventory metadata, even for protected games.
    // Matching an imported filename never makes a game observable or eligible.
    internal static string CaptureRenderer(Game game){
        if(game==null||game.Deferred||game.Incomplete||game.Ambiguous||game.RecompListing||
           game.Scaling!=null&&game.Scaling.NeedsProof)return null;
        string renderer=PlaySession.Renderer(game);
        if(!String.IsNullOrEmpty(renderer)&&OtherStores.RenderName(renderer))return renderer;
        if(String.IsNullOrEmpty(game.Root))return null;
        var options=game.RendererOptions();
        return options.Length==1?options[0]:null;
    }
    internal FrameSeries(string selected){
        expected=Path.GetFileName(selected??"");expectedPath=FrameCsv.ApplicationPath(selected);
    }
    FrameSeries(FrameSeries prior,bool append){
        expected=prior.expected;expectedPath=prior.expectedPath;
        if(!append)return;
        runs.AddRange(prior.runs);sources.AddRange(prior.sources);
        First=prior.First;Second=prior.Second;Reference=prior.Reference;Custom=prior.Custom;
    }
    internal FrameSeries Copy(){return new FrameSeries(this,true);}
    internal string Expected {get{return expected;}}
    internal string Caution(){
        if(runs.Any(r=>r.Duration<30000))return "Short recording in this set. Repeat the route for at least 30 seconds per capture.";
        if(runs.Min(r=>r.Duration)<.8*runs.Max(r=>r.Duration))return "Durations differ by over 20%. Repeat the same route for a similar length of time.";
        return "";
    }
    internal string Observation(){
        if(Second==null)return "";
        var a=First;var b=Second;
        double tail=b.P99-a.P99,hitch=b.TimeAbove(a.HitchLimit)-a.TimeAbove(a.HitchLimit);
        double typical=b.Median-a.Median;
        if(hitch>=1&&tail<=-.005)return "B has a lower P99 but spent more time in hitches. Check its longest stalls.";
        if(hitch<=-1&&tail>=.005)return "B spent less time in hitches but has a slower P99. Check the rest of the route.";
        if(typical<=-.005&&tail>=.005)return "B has a faster median but slower long frames. Look for spikes before changing settings.";
        if(typical>=.005&&tail<=-.005)return "B has a slower median but a lower P99. Typical and slow frames moved in opposite directions.";
        if(Math.Abs(hitch)>=1)return "B spent "+Math.Abs(hitch).ToString("0.0")+" percentage points "+(hitch>0?"more":"less")+" of its duration in hitches.";
        if(Math.Abs(tail)<.005)return "P99 is similar at this precision. Check hitch time and the slowest interval.";
        return "B’s P99 was "+Math.Abs(tail).ToString("0.00")+" ms "+(tail>0?"slower":"faster")+" than A’s. Compare the same scene before drawing conclusions.";
    }
    internal bool MatchesGame(FrameCsv report){
        return expected==""||String.Equals(report.AppName,expected,StringComparison.OrdinalIgnoreCase)&&
            (expectedPath==""||report.ApplicationKey==""||expectedPath==report.ApplicationKey);
    }
    internal string Blocked(FrameCsv report){
        if(!report.Identified)return "Comparison needs application, process ID and swap chain columns in each CSV.";
        if(!MatchesGame(report))return "Choose a capture of the selected game or use Compare CSV in Settings.";
        return "";
    }
    internal void Accept(FrameCsv report,string path,bool compare){
        if(report.AppName!=""&&!MatchesGame(report))
            throw new InvalidDataException("The application differs from the selected game. Use its renderer or open Compare CSV without a library selection.");
        string source=TrialOutput.Digest("capture-file",path.Replace('/','\\').ToUpperInvariant());
        if(!compare){
            runs.Clear();sources.Clear();runs.Add(report);sources.Add(source);
            First=report;Second=null;Reference=report.Refresh;Custom=false;
            return;
        }
        if(First==null)throw new InvalidDataException("Choose the first capture to compare.");
        if(Count>=Limit)throw new InvalidDataException("Choose up to eight captures per comparison.");
        if(sources.Contains(source))throw new InvalidDataException("This file is already in the comparison.");
        foreach(var sample in new[]{First,report}){
            string issue=Blocked(sample);
            if(issue!="")throw new InvalidDataException(issue);
        }
        if(!String.Equals(report.AppName,First.AppName,StringComparison.OrdinalIgnoreCase)||
            report.ApplicationKey!=""&&runs.Any(r=>r.ApplicationKey!=""&&report.ApplicationKey!=r.ApplicationKey))
            throw new InvalidDataException("The application differs. Compare two captures from the same game.");
        if(report.IntervalType!=First.IntervalType)
            throw new InvalidDataException("These captures use different timing columns. Export both with the same metric.");
        if(runs.Any(r=>r.TimingKey==report.TimingKey))
            throw new InvalidDataException("The timing sequence is identical to an existing capture. Choose independent recordings.");
        runs.Add(report);sources.Add(source);Second=report;
    }
    internal FrameSeries Import(string[] paths,bool append,int hz,CancellationToken token){
        var pending=new FrameSeries(this,append);
        if(pending.Count==Limit)throw new InvalidDataException("Remove a capture before adding another.");
        if(paths.Length==0||paths.Length>Limit-pending.Count)
            throw new InvalidDataException("Choose up to eight files in total for this set.");
        for(int i=0;i<paths.Length;i++){
            token.ThrowIfCancellationRequested();
            try{
                var file=FrameCsv.Read(paths[i],pending.First==null?hz:pending.First.Refresh,token,pending);
                pending.Accept(file,paths[i],pending.Count!=0);
            }catch(InvalidDataException e){
                throw new InvalidDataException("File "+(i+1)+" of "+paths.Length+" — "+e.Message,e);
            }
        }
        token.ThrowIfCancellationRequested();
        return pending;
    }
    internal void Baseline(FrameCsv sample){
        if(!runs.Contains(sample))throw new InvalidOperationException("Choose a capture from this report.");
        if(Second==sample)Second=First;
        First=sample;
    }
    internal void Compare(FrameCsv sample){
        if(sample==First||!runs.Contains(sample))throw new InvalidOperationException("Choose a different capture in this report.");
        Second=sample;
    }
    internal void Remove(FrameCsv sample){
        int index=runs.IndexOf(sample);
        if(index<0||runs.Count==1)throw new InvalidOperationException("Choose another capture first.");
        runs.RemoveAt(index);sources.RemoveAt(index);
        if(sample==First)First=runs.First();
        if(Second==First||Second==sample)Second=runs.FirstOrDefault(r=>r!=First);
    }
    internal string Label(FrameCsv run){
        return (Count>1?"#"+(runs.IndexOf(run)+1)+"  ":"")+run.FileLabel;
    }
    internal void SetReference(int fps){
        if(fps<30||fps>600)throw new ArgumentOutOfRangeException("fps");
        Reference=fps;Custom=true;
    }
    internal void ResetReference(){Reference=First.Refresh;Custom=false;}
    // Use the baseline's hitch threshold on both runs so the goalposts do not move.
    internal double HitchRate(FrameCsv data){return data.PercentAbove(First.HitchLimit);}
    internal double BudgetRate(FrameCsv data){
        if(Reference<=0)throw new InvalidOperationException("Choose a reference first.");
        return data.PercentAbove(1000.0/Reference);
    }
}

sealed partial class FrameReport : FlowDialog {
    readonly string renderer;
    readonly Button choose,compare,back,keep;
    FrameSeries pair;
    internal FrameSeries Kept {get;private set;}
    readonly Action stop;
    bool failed;
    CancellationTokenSource pending;

    public FrameReport(Game g,Action diskError=null,FrameSeries previous=null,bool canKeep=false,bool replacing=false):
        base("Frame pacing",g==null?"Local CSV captures    ·    Any GPU":
            FrameSeries.CaptureRenderer(g)==null?"No confirmed renderer    ·    Independent CSV report":"Library selection    ·    "+g.Name,910,780){
        renderer=FrameSeries.CaptureRenderer(g);
        pair=previous==null?new FrameSeries(renderer):previous.Copy();stop=diskError;
        Viewport.Focusable=true;
        System.Windows.Automation.AutomationProperties.SetName(Viewport,"Frame pacing results. Scroll with Page Up and Page Down.");
        choose=ActionButton(Footer,"Choose CSVs",()=>Choose(false),true);
        compare=ActionButton(Footer,"Add CSVs",()=>Choose(true),true);
        compare.Visibility=Visibility.Collapsed;
        keep=ActionButton(Footer,replacing?"Replace in Sessions":previous!=null?"Update Sessions":"Keep in Sessions",
            ()=>{if(!failed&&pending==null&&pair.Count>0){Kept=pair.Copy();Close();}});
        keep.ToolTip="Keep this set in memory until FrameDeck exits. Includes filenames, executable names, process IDs and timings. Nothing is saved to disk.";
        keep.Visibility=Visibility.Collapsed;keep.IsEnabled=canKeep;
        back=ActionButton(Secondary,"Inspect A",()=>Inspect(inspected==null?pair.First:null,true));
        back.Visibility=Visibility.Collapsed;
        ActionButton(Secondary,"Close",Close);
        FormClosed+=delegate{if(pending!=null)pending.Cancel();};
        ShowReport(null);
    }
    void Intro(string error){
        Body.Children.Clear();
        if(error!=null){
            var issue=Card();
            Add(issue,TextLine("Capture could not be read",16,Gold,true));Space(issue,5);
            Add(issue,TextLine(error,14,Bright));
        }
        var intro=Card("Bring a capture from any GPU");
        Add(intro,TextLine("Select up to eight PresentMon or CapFrameX captures together. Compare slow frames, time in hitches and the share of intervals over your target.",15,Bright));
        Space(intro,12);
        Add(intro,TextLine("FrameDeck reads the file locally. It never starts a game, installs a mod or changes graphics settings here.",13,Mint));
        if(pair.Expected!=""){
            Space(intro,8);
            Add(intro,TextLine("Renderer filter    ·    "+pair.Expected+". With application, process and swap chain columns, rows from other executables are excluded. Bare names cannot confirm an installation.",13,Violet));
        }
        var format=Card("What to export");
        Add(format,TextLine("01    One session with a single process and swap chain for the game.",14,Bright));
        Space(format,9);
        Add(format,TextLine("02    Per-frame intervals in milliseconds. Use MsBetweenPresents, FrameTime [ms] or FrameTime (ms). PresentMon FrameTime also works with application, process ID, swap chain and CPUStartTime fields.",14,Bright));
        Space(format,9);
        Add(format,TextLine("03    A UTF-8 CSV with comma or semicolon separators. Include at least 100 intervals covering one second. Limit the file to 32 MiB and 250,000 rows.",14,Bright));
        Space(format,12);
        Add(format,TextLine("Include the application, process ID and swap chain for comparisons. The first file sets the baseline. Change it at any time. Repeat the same route without menus or loading screens.",13,Muted));
        Viewport.ScrollToTop();
    }
    void Choose(bool comparing){
        if(pending!=null||failed)return;
        string[] paths;
        using(var picker=new Forms.OpenFileDialog{Filter="Frame timing CSV (*.csv)|*.csv",Title=comparing?"Add captures":"Choose up to eight captures",
            CheckFileExists=true,Multiselect=true,RestoreDirectory=true,DereferenceLinks=false}){
            if(picker.ShowDialog(this)!=Forms.DialogResult.OK)return;
            paths=picker.FileNames;
        }
        choose.IsEnabled=compare.IsEnabled=back.IsEnabled=Body.IsEnabled=false;
        keep.Visibility=Visibility.Collapsed;
        (comparing?compare:choose).Content="Reading…";
        var timeout=pending=new CancellationTokenSource(TimeSpan.FromSeconds(15+Math.Min(8,paths.Length)*4));
        int hz=comparing?pair.First.Refresh:DisplayTarget.Primary(false).Hz;
        var worker=new BackgroundWorker();
        var basis=comparing?pair:new FrameSeries(renderer);
        worker.DoWork+=delegate(object sender,DoWorkEventArgs args){args.Result=basis.Import(paths,comparing,hz,timeout.Token);};
        worker.RunWorkerCompleted+=delegate(object sender,RunWorkerCompletedEventArgs args){
            bool expired=timeout.IsCancellationRequested;
            worker.Dispose();timeout.Dispose();pending=null;
            failed=Game.DiskFault(args.Error);
            if(failed&&stop!=null)stop();
            if(IsDisposed||Disposing)return;
            Body.IsEnabled=back.IsEnabled=true;
            choose.IsEnabled=compare.IsEnabled=!failed;
            string issue=null;
            if(failed)issue="Disk read error. Monitoring stopped. Check the drive before importing again.";
            else if(expired)issue="This capture took too long. Choose a shorter local recording.";
            else if(args.Error is InvalidDataException)issue=args.Error.Message;
            else if(args.Error is DecoderFallbackException)issue="Save the CSV as UTF-8 and try again.";
            else if(args.Error!=null)issue="Choose a complete, accessible CSV on a local drive.";
            else{pair=(FrameSeries)args.Result;inspected=null;selectedBurst=0;}
            ShowReport(issue);
        };
        worker.RunWorkerAsync();
    }
    internal void Preview(string csv,int primaryHz){
        using(var reader=new StringReader(csv))pair.Accept(FrameCsv.Parse(reader,primaryHz,CancellationToken.None),"sample.csv",false);
        ShowReport(null);
    }
    static string Ms(double value){return value.ToString("0.00")+" ms";}
    static string Seconds(double ms){return (ms/1000).ToString("0.00")+" s";}
    static void Stat(Grid grid,int index,string title,string value,Brush color){
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var panel=Add(grid,new StackPanel());Grid.SetColumn(panel,index);
        Add(panel,TextLine(title,12,Muted,true));Space(panel,4);
        Add(panel,TextLine(value,19,color,true));
    }
    FrameCsv inspected;
    Button inspectA,inspectB;
    bool fromFooter;
    int selectedBurst;
    void Inspect(FrameCsv run,bool footer=false){
        var previous=inspected;
        if(run!=null)fromFooter=footer;
        inspected=run;selectedBurst=0;
        ShowReport(null);
        if(run==null){
            var origin=fromFooter?back:previous==pair.Second?inspectB:inspectA;
            if(origin!=null){origin.Focus();origin.BringIntoView();}
        }
    }
    void ShowReport(string issue){
        inspectA=inspectB=null;
        boardButtons.Clear();
        choose.Content=pair.First==null?"Choose CSVs":"New set";
        choose.Background=pair.First==null?Violet:Line;choose.Foreground=pair.First==null?Night:Bright;
        compare.Content="Add CSVs";
        if(pair.First==null){Intro(issue);return;}
        compare.Visibility=pair.Count<FrameSeries.Limit&&pair.Blocked(pair.First)==""?Visibility.Visible:Visibility.Collapsed;
        keep.Visibility=keep.IsEnabled&&!failed?Visibility.Visible:Visibility.Collapsed;
        back.Visibility=pair.Second==null?Visibility.Collapsed:Visibility.Visible;
        back.Content=inspected!=null?"Back to set":"Inspect A";
        Body.Children.Clear();
        if(issue!=null)Add(Card(),TextLine("Previous results kept. "+issue,14,Gold,true));
        if(pair.Second!=null&&inspected==null){Overview();Comparison();}
        else Render(inspected??pair.First);
        Reference();
        if(keep.Visibility==Visibility.Visible)
            Add(Body,TextLine("Keeping a set stores filenames, executable names, process IDs and timings in memory until you clear the set or exit FrameDeck. Close discards unsaved changes.",13,Muted));
        Viewport.ScrollToTop();Viewport.Focus();
    }
    static string Percent(double value){
        return value>0&&value<.01?"<0.01%":value<100&&value>99.99?">99.99%":value.ToString("0.##")+"%";
    }
    static void Row(Panel parent,string label,string a,string b,string delta,Brush color){
        var grid=Add(parent,new Grid{Margin=new Thickness(0,5,0,5)});
        foreach(double n in new[]{1.6,1,1,1.25})grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(n,GridUnitType.Star)});
        int i=0;
        foreach(string text in new[]{label,a,b,delta}){
            var t=Add(grid,TextLine(text,14,i==3?color:Bright,true));
            Grid.SetColumn(t,i++);
        }
    }
    static void MetricRow(Panel parent,string label,double a,double b,bool percentage=false){
        double delta=b-a;
        var format=percentage?(Func<double,string>)Percent:Ms;
        string diff=Math.Abs(delta)<.005?"≈ 0":delta.ToString("+0.00;-0.00")+(percentage?" pts":" ms");
        Row(parent,label,format(a),format(b),diff,Math.Abs(delta)<.005?Muted:delta<0?Mint:Gold);
    }
    void Comparison(){
        var a=pair.First;var b=pair.Second;
        var source=Card(a.AppName+"   ·   "+a.Metric);
        Add(source,TextLine("A    "+pair.Label(a)+"    ·    "+a.Count.ToString("N0")+" intervals    ·    "+Seconds(a.Duration),14,Bright));
        Space(source,5);
        Add(source,TextLine("B    "+pair.Label(b)+"    ·    "+b.Count.ToString("N0")+" intervals    ·    "+Seconds(b.Duration),14,Bright));
        if(a.SkippedFirst||b.SkippedFirst){
            Space(source,6);Add(source,TextLine("Initial zero or missing interval omitted in "+(a.SkippedFirst&&b.SkippedFirst?"both captures.":a.SkippedFirst?"A.":"B."),13,Muted));
        }
        var table=Card("Frame pacing   ·   Lower is better");
        Row(table,"Measure","A","B","B minus A",Violet);
        MetricRow(table,"Median",a.Median,b.Median);
        MetricRow(table,"99th percentile",a.P99,b.P99);
        MetricRow(table,"Slowest",a.Peak,b.Peak);
        MetricRow(table,"Hitch share",pair.HitchRate(a),pair.HitchRate(b),true);
        MetricRow(table,"Time in hitches",a.TimeAbove(a.HitchLimit),b.TimeAbove(a.HitchLimit),true);
        if(pair.Reference>0)MetricRow(table,"Over budget",pair.BudgetRate(a),pair.BudgetRate(b),true);
        Space(table,9);
        Add(table,TextLine("Hitches exceed "+Ms(a.HitchLimit)+" in both runs, based on A. Hitch share counts intervals. Time in hitches counts the full duration of those intervals as a share of capture time. Differences are percentage points.",13,Muted));
        Space(table,7);
        bool unequal=Math.Min(a.Duration,b.Duration)<.8*Math.Max(a.Duration,b.Duration);
        Add(table,TextLine((unequal?"Durations differ by over 20%. ":"")+"Check that both runs use the same game, scene and capture settings. File contents cannot confirm these.",13,unequal?Gold:Muted));
        CompareBursts(a,b);
    }
    void Reference(){
        var context=Card("Frame budget");
        var a=pair.First;
        if(pair.Reference>0){
            string origin=pair.Custom?"Selected reference":"Primary display at import";
            string budget=Ms(1000.0/pair.Reference)+"   ·   "+origin+"   ·   "+pair.Reference+" Hz";
            Add(context,TextLine((pair.Count==1?Percent(pair.BudgetRate(a))+" of intervals exceeded ":"All captures use ")+budget,14,Violet,true));
        }else Add(context,TextLine("Refresh rate unavailable. Choose a reference for a budget comparison.",14,Gold));
        Space(context,8);
        var row=Add(context,new WrapPanel());
        var field=Number(row,pair.Reference,"Frame budget reference in Hz");
        if(pair.Reference<30||pair.Reference>600)field.Text="";
        field.ToolTip="Enter a reference from 30 to 600 Hz.";
        var apply=ActionButton(row,"Apply Hz",()=>{pair.SetReference(ReadTarget(field));ShowReport(null);});
        field.KeyDown+=delegate(object sender,System.Windows.Input.KeyEventArgs e){
            int rate;
            if(e.Key==System.Windows.Input.Key.Enter&&TargetValid(field.Text,out rate)){
                e.Handled=true;pair.SetReference(rate);ShowReport(null);
            }
        };
        System.Windows.Automation.AutomationProperties.SetName(apply,"Apply reference rate to this report");
        ActionButton(row,"240 Hz",()=>{pair.SetReference(240);ShowReport(null);});
        if(a.Refresh>0&&pair.Custom)ActionButton(row,"Reset to "+a.Refresh+" Hz",()=>{pair.ResetReference();ShowReport(null);});
        Space(context,10);
        if(pair.Runs.All(r=>r.Duration>=30000)){
            int fit=pair.Runs.Min(r=>r.BudgetFit);
            var fitLine=TextLine(fit==0?"No reference from 30 to 600 Hz fit at least 95% of intervals in every capture.":
                fit+" Hz is the highest whole reference up to 600 Hz that fits at least 95% of intervals in each capture.",13,Bright);
            if(fit!=0&&fit!=pair.Reference){
                var adjust=new StackPanel();
                ActionButton(adjust,"Use "+fit+" Hz",()=>{pair.SetReference(fit);ShowReport(null);});
                Add(context,Pair(fitLine,adjust));
            }else Add(context,fitLine);
        }else Add(context,TextLine("Use at least 30 seconds per capture to find a shared reference that fits 95% of intervals.",13,Muted));
        Space(context,7);
        Add(context,TextLine("This reference only affects the report. Timing intervals cannot establish displayed FPS, latency, generated frames or a CPU or GPU bottleneck.",13,Muted));
    }
    void Render(FrameCsv data){
        double limit=pair.First.HitchLimit;
        var summary=data.Bursts(limit);
        var heading=Card(data.FileLabel==""?null:(data==pair.First?"A    ":"B    ")+pair.Label(data));
        string name=data.Application.Split('\\','/').Last();
        bool match=name!=""&&pair.Expected!=""&&pair.MatchesGame(data);
        string status=name==""?"No application name in CSV":pair.Expected==""?"Application from CSV":match?"Executable name matches":"Different executable from selected game";
        Add(heading,TextLine(status,13,match?Mint:Gold,true));Space(heading,4);
        Add(heading,TextLine((name==""?"Capture":name)+(data.Pid==""?"":"   ·   PID "+data.Pid)+"   ·   "+data.Count.ToString("N0")+" intervals   ·   "+Seconds(data.Duration),17,Bright,true));
        Space(heading,6);
        Add(heading,TextLine(data.Metric+"   ·   "+(data.Identified?"One process and swap chain":"Stream identity incomplete. Use a single-stream export.")+
            (data.SkippedFirst?"   ·   First empty or zero interval omitted.":""),12,Muted));
        if(data.Excluded>0)Add(heading,TextLine(data.Excluded.ToString("N0")+" rows from other executables excluded.",13,Violet));
        var report=Card();
        var metrics=Add(report,new Grid());
        Stat(metrics,0,"Median",Ms(data.Median),Bright);
        Stat(metrics,1,"99th percentile",Ms(data.P99),Violet);
        Stat(metrics,2,"Slowest",Ms(data.Peak),Gold);
        Stat(metrics,3,"Hitch intervals",summary.Hitches.ToString("N0"),summary.Hitches>0?Gold:Mint);
        Space(report,17);
        var chart=Add(report,new Grid{Height=102,Background=Night,ClipToBounds=true});
        for(int i=0;i<data.Peaks.Length;i++){
            chart.ColumnDefinitions.Add(new ColumnDefinition());
            double value=data.Peaks[i];
            var bar=Add(chart,new Border{Background=value>limit?Gold:Violet,VerticalAlignment=VerticalAlignment.Bottom,
                Height=Math.Max(1,chart.Height*value/data.Peak),Margin=new Thickness(1,0,1,0),
                ToolTip="Peak in group "+(i+1)+"   ·   "+Ms(value)});
            Grid.SetColumn(bar,i);
        }
        Space(report,7);
        Add(report,Pair(TextLine("Peak per group of intervals   ·   Capture order",12,Muted),TextLine("Amber above "+Ms(limit),12,Gold)));
        Space(report,12);
        Add(report,TextLine("The slowest interval began "+Stamp(data.PeakAt)+" into the sample. Hitches exceed both twice "+(pair.Count>1?"A’s":"the")+" median and 1/30 second.",13,Bright));
        string reason=pair.Blocked(data);
        if(reason!=""){Space(report,7);Add(report,TextLine(reason,13,Gold));}
        ShowBursts(data,summary);
    }
}
