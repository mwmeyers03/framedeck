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
    internal static void Run(){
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
