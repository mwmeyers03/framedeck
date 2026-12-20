using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Collections.Generic;

static class FrameReportTests {
    static void Check(bool ok,string why){if(!ok)throw new Exception("Frame report: "+why);}
    static FrameCsv Parse(string text,int hz=60){
        using(var reader=new StringReader(text))return FrameCsv.Parse(reader,hz,CancellationToken.None);
    }
    static void Reject(string text,string why){
        try{Parse(text);}catch(InvalidDataException){return;}
        throw new Exception("Frame report accepted "+why);
    }
    static void Comparisons(){
        string head="Application,ProcessID,SwapChainAddress,FrameTime [ms]\n";
        string a=head+String.Concat(Enumerable.Repeat("game.exe,12,A,10\n",200));
        string b=head.Replace("[ms]","(ms)")+String.Concat(Enumerable.Repeat("GAME.exe,22,B,20\n",99))+"GAME.exe,22,B,36\n";
        var pair=new FrameSeries(@"C:\Games\game.exe");
        var first=Parse(a,120);var second=Parse(b,60);
        pair.Accept(first,"one.csv",false);
        pair.Accept(second,"two.csv",true);
        Check(pair.Reference==120&&pair.BudgetRate(second)==100&&pair.HitchRate(second)==1&&second.Hitches==0,"baseline threshold shared across runs");
        pair.SetReference(60);
        Check(pair.BudgetRate(first)==0&&pair.BudgetRate(second)==100&&first.OverBudget==200,"local budget does not retag imported samples");
        pair.SetReference(100);
        Check(pair.BudgetRate(first)==0&&first.Above(9.999)==200,"strict boundary");
        pair.ResetReference();Check(pair.Reference==120&&!pair.Custom,"reset reference");
        Action<FrameCsv,string> reject=delegate(FrameCsv invalid,string path){
            try{pair.Accept(invalid,path,true);throw new Exception("Incompatible CSV accepted");}
            catch(InvalidDataException){}
            Check(pair.First==first&&pair.Second==second,"keep A and B after failed retry");
        };
        reject(second,"ONE.csv");
        reject(Parse(b.Replace("GAME.exe","different.exe")),"three.csv");
        reject(Parse(b.Replace("GAME.exe",@"D:\Other\game.exe")),"three.csv");
        reject(Parse(b.Replace("FrameTime (ms)","MsBetweenPresents")),"three.csv");
        reject(Parse(b.Replace(",B,",",N/A,")),"three.csv");
        foreach(var invalid in new[]{"0000","0X0000000000000000","(NULL)","none"})
            reject(Parse(b.Replace(",B,",","+invalid+",")),"three.csv");
        Check(!Parse(b.Replace("GAME.exe","N/A")).Identified,"missing application");
        reject(Parse("FrameTimeMs\n"+String.Concat(Enumerable.Repeat("10\n",100))),"three.csv");
        var independent=new FrameSeries(null);
        independent.Accept(Parse(a.Replace("game.exe",@"C:\Library\game.exe"),0),"a.csv",false);
        Check(independent.Reference==0&&independent.Second==null,"unknown monitor has no implicit comparison");
        try{independent.Accept(Parse(b.Replace("GAME.exe",@"D:\Library\game.exe")),"b.csv",true);throw new Exception("Conflicting paths accepted");}
        catch(InvalidDataException){}
        pair.Remove(second);Check(pair.First==first&&pair.Second==null&&pair.Count==1,"back to A");
        var home=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"frame-pair-"+Guid.NewGuid().ToString("N"))).FullName;
        string file=Path.Combine(home,"sample.csv");
        try{
            File.WriteAllText(file,a);
            var read=FrameCsv.Read(file,240,CancellationToken.None);
            Check(read.FileLabel=="sample.csv"&&read.Count==200,"local read");
            foreach(var invalid in new[]{file+":capture.csv",Path.Combine(home,"..","sample.csv"),@"\\server\folder\capture.csv"}){
                try{FrameCsv.Read(invalid,240,CancellationToken.None);throw new Exception("Unsafe path accepted");}
                catch(IOException){}
            }
        }finally{File.Delete(file);Directory.Delete(home);}
        Console.WriteLine("PASS paired CSV identity, normalized rates, refresh reference, retry preservation and local file checks");
    }
    static string Export(string app,int pid,int normal,int tail=0,int slow=0,int count=3100){
        string prefix=app+","+pid+",0x"+pid.ToString("X")+",";
        return "Application,ProcessID,SwapChainAddress,MsBetweenPresents\n"+
            String.Concat(Enumerable.Repeat(prefix+normal+"\n",count-tail))+
            String.Concat(Enumerable.Repeat(prefix+slow+"\n",tail));
    }
    internal static FrameSeries SampleSet(){
        var set=new FrameSeries(null);
        for(int i=0;i<3;i++){
            var item=Parse(Export("demo.exe",100+i,10+i,5,60+i),240);
            item.FileLabel="run"+i+".csv";
            set.Accept(item,item.FileLabel,i!=0);
        }
        return set;
    }
    static void Invalid(Action action,string reason){
        try{action();}
        catch(InvalidDataException){return;}
        throw new Exception("Frame series accepted "+reason);
    }
    static void ImportSeries(){
        var dir=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"FrameSeries-"+Guid.NewGuid().ToString("N"))).FullName;
        Func<string,string,string> write=(name,body)=>{
            string path=Path.Combine(dir,name+".csv");File.WriteAllText(path,body);return path;
        };
        try{
            var game=new Game{Exe=@"C:\demo\launcher.exe",Scaling=new ScalingLink{File=@"C:\demo\real.exe"}};
            var basis=new FrameSeries(FrameSeries.CaptureRenderer(game));
            var a=write("baseline",Export("real.exe",1,10));
            var b=write("second",Export(@"C:\demo\REAL.exe",2,9,60,30));
            var c=write("third",Export("real.exe",3,11));
            var d=write("conflict",Export(@"D:\demo\real.exe",4,15));
            var dup=write("duplicate",Export("REAL.exe",44,10).Replace(",10\n",",10.000\n"));
            var invalid=write("unreadable","bad");
            var cancel=CancellationToken.None;
            var set=basis.Import(new[]{a,b},false,240,cancel);
            Check(basis.Count==0&&set.Count==2&&set.Second.Application=="REAL.exe"&&set.Second.ApplicationKey!="","separate, path-free renderer set");
            Check(set.Observation().Contains("faster median")&&set.Caution().Contains("Short"),"typical and tail disagreement");
            game.Scaling.NeedsProof=true;
            Check(FrameSeries.CaptureRenderer(game)==null,"unconfirmed renderer is not a match");
            var loose=new FrameSeries(null).Import(new[]{a,b},false,144,cancel);
            Invalid(()=>loose.Import(new[]{d},true,144,cancel),"path conflict through a bare baseline");
            Invalid(()=>set.Import(new[]{dup},true,240,cancel),"renamed identical timing sequence");
            set.SetReference(120);
            Invalid(()=>set.Import(new[]{c,invalid},true,60,cancel),"broken last file");
            Invalid(()=>set.Import(new[]{d},true,60,cancel),"other installation");
            Invalid(()=>set.Import(new[]{d},false,60,cancel),"other installation as new baseline without a helper");
            Invalid(()=>set.Import(new[]{write("pathOnly",Export(@"D:\demo\real.exe",4,15).Replace("SwapChainAddress","Unused"))},false,60,cancel),
                "other installation without stream identity");
            Invalid(()=>set.Import(new[]{c,c},false,144,cancel),"same path twice");
            Invalid(()=>set.Import(new[]{c,write("mixed",Export("other.exe",2,17))},false,180,cancel),"mixed batch");
            Invalid(()=>set.Import(Enumerable.Repeat(a,9).ToArray(),false,240,cancel),"more than eight");
            bool stopped=false;
            try{set.Import(new[]{c},true,240,new CancellationToken(true));}
            catch(OperationCanceledException){stopped=true;}
            Check(stopped&&set.Count==2&&set.Second.FileLabel=="second.csv"&&set.Reference==120,"atomic rejection and cancellation");
            var filled=set.Import(new[]{c}.Concat(Enumerable.Range(12,5).Select(n=>write("run"+n,Export("real.exe",n,n)))).ToArray(),true,60,cancel);
            Check(filled.Count==8&&filled.Custom&&filled.Reference==120&&filled.Second.Refresh==240&&set.Count==2,"append, limit, fixed reference and copy");
            Check(filled.Second.Median==16&&filled.Runs.First()==filled.First,"order and selected B");
            var x=filled.First;var y=filled.Second;
            filled.Baseline(y);
            Check(filled.First==y&&filled.Second==x&&filled.Reference==120,"swap A and B");
            filled.Remove(y);
            Check(filled.First==x&&filled.Second!=x&&filled.Count==7,"remove baseline");
            filled.Compare(filled.Runs.Last());filled.ResetReference();
            Check(filled.Second.Median==15&&filled.Reference==240&&!filled.Custom,"comparison picker and original reference");
            var one=filled.Import(new[]{c},false,165,cancel);
            Check(one.Count==1&&one.Reference==165&&one.Second==null&&filled.Count==7,"replace separately");
            Check(File.ReadAllText(a)==Export("real.exe",1,10)&&File.ReadAllText(invalid)=="bad","imports are read-only");
        }finally{Directory.Delete(dir,true);}
        Console.WriteLine("PASS CSV multi-file renderer identity, atomic replacement, append, cancellation, duplicate and mixed-stream guards, baseline and removal");
    }
    static void Budget(){
        var exact=Parse(Export("demo.exe",1,10,5,50,100));
        var slow=Parse(Export("demo.exe",1,10,6,50,100));
        Check(exact.BudgetFit==100&&slow.BudgetFit==0,"exact 95 percent and below 30 Hz");
        var fast=Parse(Export("demo.exe",1,1,0,0,1000));
        Check(fast.BudgetFit==600,"upper report bound");
        var run=Parse(Export("demo.exe",1,10,1,1000,100));
        Check(run.PercentAbove(10)==1&&run.TimeAbove(10)>50&&run.TimeAbove(0)==100&&run.TimeAbove(1000)==0,"time-weighted stall");
        var set=new FrameSeries(null);
        set.Accept(Parse(Export("demo.exe",1,14)),"a.csv",false);
        set.Accept(Parse(Export("demo.exe",1,10,1,1000)),"b.csv",true);
        Check(set.Observation().Contains("more time in hitches")&&set.Caution().Contains("20%"),"isolated spike and unequal lengths");
        Check(set.Runs.Min(x=>x.BudgetFit)==71,"fit all runs");
        set.Baseline(set.Second);
        Check(set.Observation().Contains("less time in hitches"),"reverse comparison");
        Console.WriteLine("PASS CSV shared budget fit, precision boundaries, duration, infrequent stalls and conflicting P99 signals");
    }
    static void RendererSelection(){
        var folder=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"FrameRenderer-"+Guid.NewGuid().ToString("N"))).FullName;
        try{
            var renderer=@"C:\Demo\bin\render.exe";
            var selected=new FrameSeries(renderer);
            var path=Path.Combine(folder,"capture.csv");
            const string header="Application,ProcessID,SwapChainAddress,FrameTime [ms],SessionID\n";
            const string start="Launcher.exe,28,0xAA,80,run1\n";
            string export=header+start+String.Concat(Enumerable.Repeat("render.exe,75,0x19,10,run1\nhelper.exe,43,0x77,60,run1\n",101));
            Func<string,FrameSeries> parse=text=>{
                File.WriteAllText(path,text);
                return selected.Import(new[]{path},false,180,CancellationToken.None);
            };
            var set=parse(export);
            Check(set.First.Count==101&&set.First.P99==10&&set.First.Excluded==102&&set.First.Pid=="75","renderer only, no launcher or helper timings");
            Invalid(()=>new FrameSeries(null).Import(new[]{path},false,180,CancellationToken.None),"global multi-application export");
            Invalid(()=>parse(export.Replace("Launcher.exe,28","Launcher.exe,75")),"launcher PID reused before");
            Invalid(()=>parse(export.Replace("helper.exe,43","helper.exe,75")),"same PID reused later");
            Invalid(()=>parse(export.Replace("render.exe",@"D:\Demo\render.exe")),"wrong installation");
            Invalid(()=>parse(export.Replace("render.exe","another.exe")),"no selected renderer");
            Invalid(()=>parse(export.Replace("0x19","0x0000")),"null swap chain");
            Invalid(()=>parse(export+"render.exe,75,0x20,10,run1\n"),"second renderer chain");
            Invalid(()=>parse(export+"render.exe,76,0x19,10,run1\n"),"second renderer process");
            Invalid(()=>parse(export+"launcher.exe,28,0xAA,20,run2\n"),"session boundary in excluded row");
            Invalid(()=>parse(export.Replace("Launcher.exe","N/A")),"missing other application identity");
            Check(set.Count==1&&set.First.Excluded==102,"retained sample preserved after failed attempts");
        }finally{Directory.Delete(folder,true);}
        Console.WriteLine("PASS CSV launcher filtering, exact renderer when paths are supplied, PID reuse, ambiguous renderer, session and swap-chain safeguards");
    }
    static IEnumerable<Button> Buttons(DependencyObject element){
        var button=element as Button;if(button!=null)yield return button;
        foreach(var child in LogicalTreeHelper.GetChildren(element).OfType<DependencyObject>())
            foreach(var next in Buttons(child))yield return next;
    }
    static void Bursts(){
        string head="FrameTimeMs\n";
        string steady=String.Concat(Enumerable.Repeat("20\n",100));
        var clean=Parse(head+steady+"40\n");
        var none=clean.Bursts(clean.HitchLimit);
        Check(clean.HitchLimit==40&&none.Hitches==0&&none.Shown==0&&!none.ExtraPeak,"strict threshold, empty timeline");
        string gap=String.Concat(Enumerable.Repeat("20\n",12));
        var run=Parse(head+"0\n"+steady+"41\n"+gap+"10\n60\n"+gap+"10.01\n99\n");
        var result=run.Bursts(run.HitchLimit);
        Check(result.Shown==2&&result.Isolated==1&&result.Repeated==1&&result.Hitches==run.Hitches&&result.Hitches==3,
            "gap of 250 ms included and 250.01 excluded");
        var top=result[0];var end=result[1];
        Check(top.First==100&&top.Last==114&&top.Count==2&&top.Start==2000&&top.End==2351&&top.HitchMs==101&&
            top.PeakIndex==114&&top.PeakAt==2291&&top.Peak==60,"rank by total duration, peak and span exclude trailing gaps");
        Check(end.First==run.Count-1&&end.End==run.Duration&&end.Start==run.PeakAt&&result.Slowest.First==end.First&&
            !result.ExtraPeak,"final isolated hitch and original offsets");
        Check(run.Bursts(60).Hitches==1&&run.Bursts(40)[0].First==100,"recalculate on baseline changes");
        string pause=gap+"20\n";
        var many=Parse(head+"90\n"+pause+String.Concat(Enumerable.Repeat("50\n50\n"+pause,6))+"59\n41\n"+pause);
        var ties=many.Bursts(40);
        Check(ties.Shown==5&&ties.Repeated==7&&ties.Isolated==1&&ties[0].Peak==59&&ties[1].First==14&&
            ties[4].First==59&&ties.ExtraPeak&&ties.Slowest.First==0,"bounded top groups, peak and time tie breaks, separate slowest");
        var full=Parse(head+String.Concat(Enumerable.Repeat("60000\n",FrameCsv.RowLimit-3))+"10\n10\n60000\n");
        var longRun=full.Bursts(40);
        Check(full.Count==FrameCsv.RowLimit&&longRun.Shown==1&&longRun.Hitches==full.Count-2&&longRun[0].PeakIndex==0&&
            longRun[0].End==full.Duration&&longRun[0].HitchMs==full.Duration-20,"full capture, long offsets, first tied peak");
        Console.WriteLine("PASS CSV hitch groups, threshold, 250 ms gap, trailing interval, ranking, separate peak and 250000 rows");
    }
    static void InspectBursts(){
        var set=new FrameSeries(null);
        var a=Parse(Export("demo.exe",1,10));
        var b=Parse(Export("demo.exe",2,20,1,36)+String.Concat(Enumerable.Repeat("demo.exe,2,0x2,20\n",20))+"demo.exe,2,0x2,38\n");
        a.FileLabel="one.csv";b.FileLabel="two.csv";
        set.Accept(a,a.FileLabel,false);set.Accept(b,b.FileLabel,true);
        using(var dialog=new FrameReport(null,null,set,true)){
            var root=dialog.Root;
            root.LayoutTransform=System.Windows.Media.Transform.Identity;
            root.Width=700;root.Height=560;root.Measure(new Size(700,560));root.Arrange(new Rect(0,0,700,560));root.UpdateLayout();
            Func<Button[]> details=()=>Buttons(root).Where(x=>AutomationProperties.GetName(x).Contains("Single hitch")).ToArray();
            Action<string> click=label=>{
                var button=Buttons(root).First(x=>x.Content as string==label||AutomationProperties.GetName(x)==label);
                Check(button.IsEnabled&&button.Visibility==Visibility.Visible&&button.Focusable,"accessible "+label);
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,button));root.UpdateLayout();
            };
            click("Inspect B");
            Check(details().Length==2&&b.Hitches==0&&AutomationProperties.GetName(details()[0]).Contains("1:02.416")&&
                AutomationProperties.GetHelpText(details()[0])=="Details shown","inspect B uses A threshold and shows heaviest first");
            click(AutomationProperties.GetName(details()[1]));
            click("240 Hz");
            Check(AutomationProperties.GetHelpText(details()[1])=="Details shown"&&AutomationProperties.GetHelpText(details()[0])=="Show interval details",
                "single expanded group retained across budget change");
            click("Back to set");click("Inspect A");Check(details().Length==0,"A has no groups");click("Back to set");
            click("Set baseline 2    two.csv");click("Inspect A");
            Check(details().Length==0,"new A threshold applied");click("Back to set");click("Update Sessions");
            Check(dialog.Kept.First==b&&dialog.Kept.Second==a&&dialog.Kept.Reference==240&&set.First==a,"inspect and return preserve chosen comparison");
        }
        Console.WriteLine("PASS CSV offscreen Inspect B, shared baseline, drill-down, reference change, Back to set and baseline swap");
    }
    static void Interface(){
        var source=SampleSet();
        using(var dialog=new FrameReport(null,null,source,true)){
            var root=dialog.Root;
            root.LayoutTransform=System.Windows.Media.Transform.Identity;
            root.Width=700;root.Height=560;root.Measure(new Size(700,560));root.Arrange(new Rect(0,0,700,560));root.UpdateLayout();
            Action<string> click=name=>{
                var b=Buttons(root).FirstOrDefault(x=>AutomationProperties.GetName(x)==name||x.Content as string==name);
                Check(b!=null&&b.IsEnabled&&b.Visibility==Visibility.Visible,"visible control "+name);
                b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,b));
                root.UpdateLayout();
            };
            click("Set baseline 2    run1.csv");click("Compare 1    run0.csv");click("Remove 3    run2.csv");
            click("Inspect A");click("Back to set");click("Use 90 Hz");
            Check(source.Count==3&&source.Reference==240&&source.First.FileLabel=="run0.csv","editing copy preserves source");
            click("Update Sessions");
            Check(dialog.Kept.Count==2&&dialog.Kept.Reference==90&&dialog.Kept.First.FileLabel=="run1.csv"&&
                dialog.Kept.Second.FileLabel=="run0.csv","keep active A/B set");
        }
        using(var disabled=new FrameReport(null,null,source,false))
            Check(!Buttons(disabled.Root).Any(b=>b.Content as string=="Update Sessions"&&b.IsEnabled),"retention disabled");
        Console.WriteLine("PASS CSV offscreen WPF series picker, remove, inspect, budget, private edit copy and explicit retention");
    }
    internal static void Run(){
        ImportSeries();RendererSelection();Budget();Interface();Bursts();InspectBursts();
        Comparisons();
        const string head="Application,ProcessID,SwapChainAddress,MsBetweenPresents\n";
        const string prefix="\"Example, \"\"demo\"\".exe\",42,0xABC,";
        string first=head+String.Concat(Enumerable.Repeat(prefix+"10\n",99));
        string body=head+String.Concat(Enumerable.Repeat(prefix+"10\n",98))+prefix+"20\n"+prefix+"60\n";
        var s=Parse(body);
        Check(s.Application=="Example, \"demo\".exe"&&s.Pid=="42"&&s.HasChain,"CSV quoting and stream");
        Check(s.Duration==1060&&s.Median==10&&s.P99==20&&s.Peak==60&&s.PeakAt==1000,"duration and nearest-rank tail");
        Check(s.Count==100&&s.Hitches==1&&s.OverBudget==2&&s.Peaks.Max()==60,"hitches, peaks and budget");
        var semicolon=Parse("\ufeffTimeInMs;\"Frametime (ms)\"\n"+String.Concat(Enumerable.Range(0,100).Select(i=>(i*12)+";12,5\n")),0);
        Check(semicolon.Duration==1250&&semicolon.Refresh==0&&semicolon.OverBudget==0,"decimal comma and unknown refresh");
        var modern=Parse("Application,ProcessID,SwapChainAddress,CPUStartTime,FrameTime\n"+
            String.Concat(Enumerable.Range(0,100).Select(i=>"game.exe,42,A,"+(i*10)+",10\n")));
        Check(modern.Count==100&&modern.Metric=="FrameTime","recognized PresentMon columns");
        string plain=String.Concat(Enumerable.Repeat("10\n",100));
        var raw=Parse("FrameTime [ms]\n0\n"+plain,120);
        Check(raw.SkippedFirst&&raw.Count==100&&raw.OverBudget==100,"initial zero and high refresh");
        Reject(first+"Other.exe,42,0xABC,10\n","mixed applications");
        Reject(first+prefix.Replace("42","301")+"10\n","mixed IDs");
        Reject(first+prefix.Replace("0xABC","0xDEF")+"10\n","mixed swap chains");
        Reject("SessionID,FrameTimeMs\n"+String.Concat(Enumerable.Repeat("A,10\n",99))+"B,10\n","different sessions");
        Reject("TimeInSeconds,FrameTimeMs\n"+String.Concat(Enumerable.Range(1,99).Select(i=>i+",10\n"))+"0,10\n","restarted capture");
        Reject("FPS\n"+plain,"FPS instead of frame time");
        Reject("FrameTime\n"+plain,"unknown units");
        Reject("FrametimeMs,MsBetweenPresents\n"+String.Concat(Enumerable.Repeat("10,10\n",100)),"ambiguous metrics");
        Reject("MsBetweenPresents,msbetweenpresents\n"+plain,"duplicate headers");
        Reject(first+"\"broken,42,0xABC,10\n","unclosed quote");
        Reject(first+prefix+"10,11\n","extra columns");
        foreach(string bad in new[]{"-5","NaN","Infinity","0","60001","N/A","5.3.4","1,000"})Reject(first+prefix+bad+"\n","invalid duration");
        Reject("FrameTimeMs\n"+new string('1',16385)+"\n"+plain,"oversized field");
        Reject("FrameTimeMs\n"+plain+new string('\n',FrameCsv.RowLimit),"oversized capture");
        Reject("FrameTimeMs\n"+String.Concat(Enumerable.Repeat("2\n",100)),"short duration");
        Reject(first,"too few frames");
        bool cancelled=false;
        try{FrameCsv.Parse(new StringReader(body),60,new CancellationToken(true));}
        catch(OperationCanceledException){cancelled=true;}
        Check(cancelled,"cancelled import");
        Console.WriteLine("PASS local CSV interval analysis, stream isolation, quoting, percentiles and import bounds");
    }
}
