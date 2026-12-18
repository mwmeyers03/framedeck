using System;
using System.IO;
using System.Linq;
using System.Threading;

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
        var pair=new FramePair(@"C:\Games\game.exe");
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
        reject(Parse("FrameTimeMs\n"+String.Concat(Enumerable.Repeat("10\n",100))),"three.csv");
        var independent=new FramePair(null);
        independent.Accept(Parse(a.Replace("game.exe",@"C:\Library\game.exe"),0),"a.csv",false);
        Check(independent.Reference==0&&independent.Second==null,"unknown monitor has no implicit comparison");
        try{independent.Accept(Parse(b.Replace("GAME.exe",@"D:\Library\game.exe")),"b.csv",true);throw new Exception("Conflicting paths accepted");}
        catch(InvalidDataException){}
        pair.ClearSecond();Check(pair.First==first&&pair.Second==null,"back to A");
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
    internal static void Run(){
        Comparisons();
        const string head="Application,ProcessID,SwapChainAddress,MsBetweenPresents\n";
        const string prefix="\"Example, \"\"demo\"\".exe\",42,0xABC,";
        string first=head+String.Concat(Enumerable.Repeat(prefix+"10\n",99));
        string body=head+String.Concat(Enumerable.Repeat(prefix+"10\n",98))+prefix+"20\n"+prefix+"60\n";
        var s=Parse(body);
        Check(s.Application=="Example, \"demo\".exe"&&s.Pid=="42"&&s.Chain=="0xABC","CSV quoting and stream");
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
