using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

// A report-only snapshot. No catalog objects, wall times, paths or action tokens.
sealed class StartupTiming {
    [DllImport("kernel32.dll",ExactSpelling=true)]
    static extern bool GetProcessTimes(IntPtr process,out long created,out long exited,out long kernel,out long user);

    internal static long Prefix(long created,long main){
        // FILETIME is wall time. Never mix a negative or implausible offset into the monotonic samples.
        if(created<=0||main<created||main-created>TimeSpan.TicksPerSecond*120)return -1;
        return (main-created)/TimeSpan.TicksPerMillisecond;
    }
    internal static long ProcessPrefix(long main){
        if(main<=0)return -1;
        try{
            long created,exited,kernel,user;
            return GetProcessTimes(new IntPtr(-1),out created,out exited,out kernel,out user)?Prefix(created,main):-1;
        }catch(DllNotFoundException){return -1;}
        catch(EntryPointNotFoundException){return -1;}
    }

    internal readonly string Release;
    internal readonly bool Partial;
    internal readonly int Games,Slots;
    internal readonly long Lead;
    internal readonly long[] Times;
    internal const int Limit=12;
    internal static readonly string[] Labels={"Early search","First Check & play","Inventory result","Full Play callback","Last cover result"};
    internal StartupTiming(string release,bool partial,int games,int slots,long lead,params long[] times){
        Release=release;Partial=partial;Games=games;Slots=slots;Lead=lead;Times=times;
    }
    internal bool Complete {
        get {return Times[3]>=0&&Slots>=0&&(Slots==0||Times[4]>=0);}
    }
    internal string Context {
        get {return (Partial?"Partial inventory":"Inventory")+"  ·  "+Games+" games  ·  "+
            (Slots<0?"Cover slots unknown":Slots+" first-page slots");}
    }
    internal string Row {
        get {
            if(!Complete||Times[2]>86400000||Times[3]>86400000||Times[4]>86400000)return null;
            var values=new long[]{Partial?1:0,Games,Slots,Lead}.Concat(Times);
            return "FDSTART1 "+Release+" "+String.Join(" ",values.Select(v=>v.ToString(CultureInfo.InvariantCulture)));
        }
    }
    static StartupTiming Parse(string line){
        var parts=line.Split(' ');
        Version version;
        if(parts.Length!=11||parts[0]!="FDSTART1"||!Version.TryParse(parts[1],out version)||
            version.Build<0||version.Revision>=0||version.ToString()!=parts[1])return null;
        var v=new long[9];
        for(int i=0;i<v.Length;i++)
            if(!long.TryParse(parts[2+i],NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out v[i])||
                v[i]<-1||v[i]>86400000)return null;
        if(v[0]<0||v[0]>1||v[1]<0||v[1]>1000000||v[2]<0||v[2]>1000||v[3]>120000||
            v[6]<0||v[4]>v[6]||v[5]>v[6]||v[5]>=0&&(v[4]<0||v[4]>v[5])||
            v[7]<v[6]||(v[2]==0?v[8]!=-1:v[8]<v[7]))return null;
        var result=new StartupTiming(parts[1],v[0]==1,(int)v[1],(int)v[2],v[3],v.Skip(4).ToArray());
        return result.Row==line?result:null;
    }
    internal string Compare(string text,out List<StartupTiming> previous){
        previous=null;
        if(Row==null)return "No final first-page reading. Reopen after Play and its covers finish.";
        if(String.IsNullOrWhiteSpace(text))return "";
        if(text.Length>2048)return "Paste up to 12 timing rows.";
        var rows=text.Trim().Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);
        if(rows.Length>Limit)return "Paste up to 12 timing rows.";
        var items=new List<StartupTiming>();
        var seen=new HashSet<string>(StringComparer.Ordinal){Row};
        foreach(var raw in rows){
            var line=raw.Trim();
            var item=Parse(line);
            if(item==null)return "Use unedited rows from Copy times, one per line.";
            if(!seen.Add(line))return "Duplicate reading. Keep each row once and exclude this start.";
            if(Partial!=item.Partial)return "Separate partial scans from complete inventories.";
            if(item.Games!=Games||item.Slots!=Slots)return "Game or cover counts differ. Compare the same library and first page.";
            if(items.Count!=0&&items[0].Release!=item.Release)return "Use one previous version per comparison.";
            items.Add(item);
        }
        if(items.Count>0)previous=items;
        return "";
    }
    internal long At(int metric,bool windows){
        long value=Times[metric];
        return value<0||windows&&Lead<0?-1:value+(windows?Lead:0);
    }
    internal static string Ms(long ms){return ms<0?"—":ms.ToString("N0")+" ms";}
    static long Median(long[] sorted){
        return (sorted[sorted.Length/2]+sorted[(sorted.Length-1)/2]+1)/2;
    }
    internal string Difference(List<StartupTiming> rows,bool windows){
        int metric=Slots==0?3:4;
        long now=At(metric,windows);
        var series=rows.Select(x=>x.At(metric,windows)).OrderBy(x=>x).ToArray();
        if(now<0||series.Length==0||series[0]<0)return "";
        long change=now-Median(series);
        string earlier=series.Length==1?"the previous reading":"the previous median";
        return Labels[metric]+"   ·   "+(change==0?"Same as "+earlier:
            Ms(Math.Abs(change))+(change>0?" later":" earlier")+" than "+earlier);
    }
    internal static string Range(List<StartupTiming> rows,int metric,bool windows){
        var series=rows.Select(x=>x.At(metric,windows)).OrderBy(x=>x).ToArray();
        if(series[0]<0)return "Incomplete";
        if(series.Length==1)return Ms(series[0]);
        return Ms(Median(series))+"  ("+series[0].ToString("N0")+"–"+series.Last().ToString("N0")+")";
    }
}

sealed class StartupDialog:FlowDialog {
    readonly StartupTiming timing;
    readonly StackPanel chart;
    readonly TextBox input;
    readonly TextBlock status;
    static string TitleFor(StartupTiming value){
#if FRAMEDECK_TEST
        return "Simulated timing rows  ·  "+value.Context;
#else
        return "FrameDeck "+value.Release+"  ·  "+value.Context;
#endif
    }
    internal StartupDialog(StartupTiming value):base("Compare starts",TitleFor(value),730,710){
        timing=value;
        chart=Card();
        var panel=Card("Earlier starts");
        Add(panel,TextLine("Use Copy times, then paste the row here on a later start. One per line, up to 12. The clipboard receives only version, scan status, counts and timings.",13,Muted));
        Space(panel,8);
        input=Add(panel,new TextBox{Background=Night,Foreground=Bright,FontSize=13,Height=64,Padding=new Thickness(7),
            AcceptsReturn=true,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,AllowDrop=false,IsEnabled=value.Row!=null});
        AutomationProperties.SetName(input,"Earlier FrameDeck timing rows");
        DataObject.AddPastingHandler(input,delegate(object sender,DataObjectPastingEventArgs e){
            string offered=e.DataObject.GetData(DataFormats.UnicodeText) as string;
            if(offered==null||offered.Length+input.Text.Length-input.SelectionLength>2048){
                e.CancelCommand();status.Text="Paste up to 12 plain text timing rows.";
            }
        });
        input.MaxLength=2048;
        Space(panel,8);
        status=Add(panel,TextLine("",13,Gold));
        input.TextChanged+=delegate{Draw();};
        Space(panel,5);
        Add(panel,TextLine("This view is a snapshot. Use the same drives, filters and display. Compare cold and warm starts separately. Equal counts cannot prove the same workload. Pasted readings are unverified.",13,Muted));
        var copy=ActionButton(Secondary,"Copy times",Copy);
        copy.IsEnabled=value.Row!=null;
        ActionButton(Footer,"Done",Close,true);
        Viewport.Focusable=true;
        AutomationProperties.SetName(Viewport,"Startup comparison");
        Draw();
    }
    void Copy(){
        if(IsDisposed||timing.Row==null)return;
        try{Clipboard.SetText(timing.Row);status.Text="Copied this start only. No names or paths.";}
        catch(ExternalException){status.Text="Clipboard busy. Try again.";}
    }
    void Draw(){
        List<StartupTiming> before;
        string problem=timing.Compare(input.Text,out before);
        status.Text=problem!=""?problem:before==null?"No timing history is saved by FrameDeck.":before.Count+
            " earlier from "+before[0].Release+(before.Count>1?"  ·  Median (min–max), in ms":"  ·  Single reading");
        chart.Children.Clear();
        bool windows=timing.Lead>=0&&(before==null||before.All(x=>x.Lead>=0));
        Add(chart,TextLine(windows?"From Windows process creation  ·  Estimate":"From app entry  ·  Process lead-in excluded",16,Bright,true));
        Space(chart,6);
        Add(chart,TextLine(windows?"About "+StartupTiming.Ms(timing.Lead)+" before app entry. Windows clock resolution and adjustments affect the estimate.":
            "Process timing unavailable for at least one reading. All rows start at app entry.",13,Muted));
        Space(chart);
        var grid=Add(chart,new Grid());
        foreach(var width in new[]{1.5,1,1.6})grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(width,GridUnitType.Star)});
        Action<string,string,string> row=(label,a,b)=>{
            int index=grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            string[] cells={label,a,b};
            for(int col=0;col<cells.Length;col++){
                var cell=Add(grid,TextLine(cells[col],13,index==0?Violet:col==1?Mint:Bright,col==1||index==0));
                cell.Margin=new Thickness(0,0,8,7);
                Grid.SetRow(cell,index);Grid.SetColumn(cell,col);
            }
        };
        row("Milestone","This start",before==null?(windows?"From app entry":""):
            before.Count>1?"Earlier median (range)":"Earlier start");
        for(int i=0;i<StartupTiming.Labels.Length;i++)
            row(StartupTiming.Labels[i],StartupTiming.Ms(timing.At(i,windows)),
                before!=null?StartupTiming.Range(before,i,windows):windows?StartupTiming.Ms(timing.At(i,false)):"");
        if(timing.Times[3]>=0){
            string lag="After inventory   ·   "+StartupTiming.Ms(timing.Times[3]-timing.Times[2])+" to Play";
            if(timing.Times[4]>=0)lag+="   ·   "+StartupTiming.Ms(timing.Times[4]-timing.Times[3])+" more for covers";
            Add(chart,TextLine(lag,13,Violet,true));
            if(before!=null){
                Space(chart,5);
                Add(chart,TextLine(timing.Difference(before,windows),13,Bright,true));
            }
        }
        Space(chart,6);
        Add(chart,TextLine("Times overlap. A dash means unobserved. Covers include first-page fallbacks. Excludes time before process creation, pixel display and game launch.",13,Muted));
    }
}
