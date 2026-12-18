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
    internal string Application="",Pid="",Chain="",Metric="";
    internal double Duration,Median,P99,Peak,PeakAt,HitchLimit;
    internal int Count,Hitches,OverBudget,Refresh;
    internal bool SkippedFirst;
    internal double[] Peaks;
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
    internal static FrameCsv Read(string path,int hz,CancellationToken cancel){
        if(String.IsNullOrEmpty(path)||path.Length<4||path[1]!=':'||path[2]!='\\'||path.IndexOf(':',2)>=0||
           !String.Equals(Path.GetExtension(path),".csv",StringComparison.OrdinalIgnoreCase))
            throw new IOException("Choose a local CSV file.");
        var drive=new DriveInfo(Path.GetPathRoot(path));
        if(drive.DriveType!=DriveType.Fixed&&drive.DriveType!=DriveType.Removable)throw new IOException("Choose a local drive.");
        Game.CheckPath(Path.GetDirectoryName(path));
        if(!SteamInstall.Regular(path))throw new IOException("Choose a regular, locally available CSV.");
        using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
            if(stream.Length>ByteLimit)throw new InvalidDataException("Export a shorter capture under 32 MiB.");
            using(var reader=new StreamReader(stream,new UTF8Encoding(false,true),false))
                return Parse(reader,hz,cancel);
        }
    }
    internal static FrameCsv Parse(TextReader reader,int hz,CancellationToken cancel){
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
        string line,source="";
        double stamp=-1;
        int lines=0;
        while((line=reader.ReadLine())!=null){
            if((++lines&255)==0)cancel.ThrowIfCancellationRequested();
            if(lines>RowLimit)throw new InvalidDataException("Choose a capture with at most 250,000 rows.");
            if(line.Length==0)continue;
            var row=Fields(line,sep);
            if(row.Length!=names.Length)throw new InvalidDataException(Bad);
            if(app>=0)report.Application=Same(report.Application,row[app]);
            if(pid>=0){
                uint id;
                if(!UInt32.TryParse(row[pid],NumberStyles.None,Inv,out id)||id==0)throw new InvalidDataException("Invalid process ID.");
                report.Pid=Same(report.Pid,row[pid]);
            }
            if(chain>=0)report.Chain=Same(report.Chain,row[chain]);
            if(session>=0)source=Same(source,row[session]);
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
        int count=report.Count=data.Count;
        if(count<100||report.Duration<1000)throw new InvalidDataException("Use at least 100 valid intervals totaling one second or more.");
        report.Peaks=new double[96];
        for(int i=0;i<count;i++){
            int k=i*report.Peaks.Length/count;
            report.Peaks[k]=Math.Max(report.Peaks[k],data[i]);
        }
        data.Sort();
        report.Median=(data[(count-1)/2]+data[count/2])/2;
        report.P99=data[(int)Math.Ceiling(.99*count)-1];
        report.HitchLimit=Math.Max(1000.0/30,2*report.Median);
        report.Hitches=data.Count(v=>v>report.HitchLimit);
        return report;
    }
}

sealed class FrameReport : FlowDialog {
    readonly string expected;
    readonly Button choose;
    CancellationTokenSource pending;

    public FrameReport(Game g):base("Frame pacing report",g==null?"Inspect a local capture":"Library selection    ·    "+g.Name,860,736){
        expected=g==null||String.IsNullOrEmpty(g.Exe)?"":Path.GetFileName(g.Exe);
        choose=ActionButton(Footer,"Choose CSV",Choose,true);
        ActionButton(Secondary,"Close",Close);
        FormClosed+=delegate{if(pending!=null)pending.Cancel();};
        Intro(null);
    }
    void Intro(string error){
        Body.Children.Clear();
        if(error!=null){
            var issue=Card();
            Add(issue,TextLine("Capture could not be read",16,Gold,true));Space(issue,5);
            Add(issue,TextLine(error,14,Bright));
        }
        var intro=Card("Bring a capture from any GPU");
        Add(intro,TextLine("Choose a saved PresentMon or CapFrameX CSV to find long frames, see how often they occur and compare pacing with your primary display.",15,Bright));
        Space(intro,12);
        Add(intro,TextLine("FrameDeck reads the file locally. It never starts a game, installs a mod or changes graphics settings here.",13,Mint));
        var format=Card("What to export");
        Add(format,TextLine("01    One session from one application, process and swap chain.",14,Bright));
        Space(format,9);
        Add(format,TextLine("02    Per-frame intervals in milliseconds. Use MsBetweenPresents, FrameTime [ms] or FrameTime (ms). PresentMon FrameTime also works with application, process ID, swap chain and CPUStartTime fields.",14,Bright));
        Space(format,9);
        Add(format,TextLine("03    A UTF-8 CSV with comma or semicolon separators. Include at least 100 intervals covering one second. Limit the file to 32 MiB and 250,000 rows.",14,Bright));
        Space(format,12);
        Add(format,TextLine("For useful comparisons, record the same gameplay route in each test and exclude menus or loading screens.",13,Muted));
        Viewport.ScrollToTop();
    }
    void Choose(){
        if(pending!=null)return;
        string path;
        using(var picker=new Forms.OpenFileDialog{Filter="Frame timing CSV (*.csv)|*.csv",Title="Choose a saved frame timing capture",
            CheckFileExists=true,Multiselect=false,RestoreDirectory=true,DereferenceLinks=false}){
            if(picker.ShowDialog(this)!=Forms.DialogResult.OK)return;
            path=picker.FileName;
        }
        Body.Children.Clear();
        Add(Card(),TextLine("Checking capture and measuring frame intervals…",15,Violet,true));
        choose.IsEnabled=false;
        var timeout=pending=new CancellationTokenSource(TimeSpan.FromSeconds(15));
        int hz=DisplayTarget.Primary(false).Hz;
        var worker=new BackgroundWorker();
        worker.DoWork+=delegate(object sender,DoWorkEventArgs args){args.Result=FrameCsv.Read(path,hz,timeout.Token);};
        worker.RunWorkerCompleted+=delegate(object sender,RunWorkerCompletedEventArgs args){
            bool expired=timeout.IsCancellationRequested;
            worker.Dispose();timeout.Dispose();pending=null;
            if(IsDisposed||Disposing)return;
            choose.IsEnabled=true;
            if(expired)Intro("This capture took too long. Choose a shorter local recording.");
            else if(args.Error is InvalidDataException)Intro(args.Error.Message);
            else if(args.Error is DecoderFallbackException)Intro("Save the CSV as UTF-8 and try again.");
            else if(args.Error!=null)Intro(Game.DiskFault(args.Error)?"Disk read error. Stop using the affected drive until checked.":"Choose a complete, accessible CSV on a local drive.");
            else Render((FrameCsv)args.Result);
        };
        worker.RunWorkerAsync();
    }
    internal void Preview(string csv,int primaryHz){
        using(var reader=new StringReader(csv))Render(FrameCsv.Parse(reader,primaryHz,CancellationToken.None));
    }
    static string Ms(double value){return value.ToString("0.00")+" ms";}
    static string Seconds(double ms){return (ms/1000).ToString("0.00")+" s";}
    static void Stat(Grid grid,int index,string title,string value,Brush color){
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var panel=Add(grid,new StackPanel());Grid.SetColumn(panel,index);
        Add(panel,TextLine(title,12,Muted,true));Space(panel,4);
        Add(panel,TextLine(value,19,color,true));
    }
    void Render(FrameCsv data){
        Body.Children.Clear();
        var heading=Card();
        string name=data.Application.Split('\\','/').Last();
        bool match=name!=""&&expected!=""&&String.Equals(name,expected,StringComparison.OrdinalIgnoreCase);
        string status=name==""?"No application name in CSV":expected==""?"Application from CSV":match?"Executable name matches":"Different executable from selected game";
        Add(heading,TextLine(status,13,match?Mint:Gold,true));Space(heading,4);
        Add(heading,TextLine((name==""?"Capture":name)+(data.Pid==""?"":"   ·   PID "+data.Pid)+"   ·   "+data.Count.ToString("N0")+" intervals   ·   "+Seconds(data.Duration),17,Bright,true));
        Space(heading,6);
        Add(heading,TextLine(data.Metric+"   ·   "+(data.Pid!=""&&data.Chain!=""?"One process and swap chain":"Stream identity incomplete. Use a single-stream export.")+
            (data.SkippedFirst?"   ·   First empty or zero interval omitted.":""),12,Muted));
        var report=Card();
        var metrics=Add(report,new Grid());
        Stat(metrics,0,"Median",Ms(data.Median),Bright);
        Stat(metrics,1,"99th percentile",Ms(data.P99),Violet);
        Stat(metrics,2,"Slowest",Ms(data.Peak),Gold);
        Stat(metrics,3,"Hitch intervals",data.Hitches.ToString("N0"),data.Hitches>0?Gold:Mint);
        Space(report,17);
        var chart=Add(report,new Grid{Height=102,Background=Night,ClipToBounds=true});
        for(int i=0;i<data.Peaks.Length;i++){
            chart.ColumnDefinitions.Add(new ColumnDefinition());
            double value=data.Peaks[i];
            var bar=Add(chart,new Border{Background=value>data.HitchLimit?Gold:Violet,VerticalAlignment=VerticalAlignment.Bottom,
                Height=Math.Max(1,chart.Height*value/data.Peak),Margin=new Thickness(1,0,1,0),
                ToolTip="Peak in group "+(i+1)+"   ·   "+Ms(value)});
            Grid.SetColumn(bar,i);
        }
        Space(report,7);
        Add(report,Pair(TextLine("Peak per group of intervals   ·   Capture order",12,Muted),TextLine("Amber above "+Ms(data.HitchLimit),12,Gold)));
        Space(report,12);
        Add(report,TextLine("The slowest interval began about "+Seconds(data.PeakAt)+" into the sample. Hitch intervals exceed both twice the median and 33.33 ms.",13,Bright));
        var context=Card("Display comparison");
        if(data.Refresh>0){
            double percent=100.0*data.OverBudget/data.Count;
            Add(context,TextLine(percent.ToString("0.0")+"% of intervals exceeded "+Ms(1000.0/data.Refresh)+"   ·   "+data.Refresh+" Hz primary display",15,Violet,true));
            Space(context,6);
            Add(context,TextLine("This uses today’s primary display as a reference. The original screen or refresh rate may differ.",13,Muted));
        }else Add(context,TextLine("Windows did not report a usable primary refresh rate. No display comparison is available.",13,Muted));
        Space(context,8);
        Add(context,TextLine("CSV intervals alone cannot establish displayed FPS, input latency, frame generation or a CPU or GPU bottleneck.",13,Muted));
        Viewport.ScrollToTop();
    }
}
