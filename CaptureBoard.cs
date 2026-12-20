using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

// All offsets are sums of accepted intervals in the selected stream.
// Keep only the five heaviest groups and the one containing the slowest interval.
struct HitchGroup {
    internal int First,Last,PeakIndex,Count;
    internal double Start,End,PeakAt,Peak,HitchMs;
    internal bool Before(HitchGroup other){
        if(HitchMs!=other.HitchMs)return HitchMs>other.HitchMs;
        if(Peak!=other.Peak)return Peak>other.Peak;
        return First<other.First;
    }
}

sealed class HitchSummary {
    internal const int MaxShown=5;
    internal readonly double Limit;
    internal readonly int Hitches,Isolated,Repeated;
    internal readonly HitchGroup Slowest;
    readonly HitchGroup[] groups=new HitchGroup[MaxShown];
    internal int Shown {get{return Math.Min(Isolated+Repeated,MaxShown);}}
    internal HitchGroup this[int i] {get{return groups[i];}}
    internal bool ExtraPeak {get{
        for(int i=0;i<Shown;i++)if(groups[i].First==Slowest.First)return false;
        return Hitches>0;
    }}
    internal HitchSummary(double[] intervals,double limit){
        Limit=limit;
        double time=0,gap=0;
        var group=new HitchGroup();
        for(int i=0;i<=intervals.Length;i++){
            bool done=i==intervals.Length;
            double ms=done?0:intervals[i];
            // Sum just the intervening intervals to avoid losing precision
            // late in long recordings. Allow sub-nanosecond addition error.
            if(group.Count>0&&(done||gap>250.0000001)){
                if(group.Count==1)Isolated++;else Repeated++;
                if(group.Peak>Slowest.Peak)Slowest=group;
                int at=Shown-1;
                if(groups[at].Count==0||group.Before(groups[at])){
                    while(at>0&&group.Before(groups[at-1])){groups[at]=groups[at-1];at--;}
                    groups[at]=group;
                }
                group=new HitchGroup();
            }
            if(ms>limit){
                if(group.Count==0){group.Start=time;group.First=i;}
                if(ms>group.Peak){group.Peak=ms;group.PeakAt=time;group.PeakIndex=i;}
                group.Count++;Hitches++;group.HitchMs+=ms;
                group.End=time+ms;group.Last=i;gap=0;
            }else gap+=ms;
            time+=ms;
        }
    }
}

// CSV runs stay separate from automatic game observations. No score, hardware
// assumption, inferred frame multiplier or settings change follows an import.
sealed partial class FrameReport {
    static string Stamp(double ms){
        long rounded=(long)Math.Round(ms);
        return (rounded/60000)+":"+((rounded/1000)%60).ToString("00")+"."+(rounded%1000).ToString("000");
    }
    static string Counts(HitchSummary summary){
        return summary.Isolated.ToString("N0")+" isolated   ·   "+summary.Repeated.ToString("N0")+
            (summary.Repeated==1?" burst":" bursts");
    }
    void CompareBursts(FrameCsv a,FrameCsv b){
        var card=Card("Where the hitches happened");
        foreach(var run in new[]{a,b}){
            var s=run.Bursts(a.HitchLimit);
            string id=run==a?"A":"B";
            var line=new StackPanel();
            Add(line,TextLine(id+"    "+(s.Hitches==0?"No hitches":Counts(s)),14,Bright,true));
            if(s.Hitches>0){
                var worst=s[0];
                Add(line,TextLine("Most hitch time at "+Stamp(worst.Start)+"   ·   "+Ms(worst.HitchMs)+
                    (worst.Count>1?" across "+worst.Count.ToString("N0")+" hitches":" in one interval"),13,Muted));
            }
            var actions=new StackPanel();
            var button=ActionButton(actions,"Inspect "+id,()=>Inspect(run));
            if(run==a)inspectA=button;else inspectB=button;
            AutomationProperties.SetName(button,"Inspect "+id+"   "+pair.Label(run));
            Add(card,Pair(line,actions));Space(card,6);
        }
        Add(card,TextLine("Counts cover each recording. For different lengths, compare Time in hitches above. Both use A’s threshold.",13,Muted));
    }
    static string DescribeGroup(HitchGroup item){
        return (item.Count==1?"Single hitch":item.Count.ToString("N0")+" hitches")+"   ·   "+
            Ms(item.HitchMs)+" in hitches   ·   "+Ms(item.End-item.Start)+" span";
    }
    void ShowBursts(FrameCsv run,HitchSummary summary){
        var card=Card("Stutter timeline"+(pair.Count>1?"    ·    "+(run==pair.First?"A":"B"):""));
        if(summary.Hitches==0){
            Add(card,TextLine("No intervals exceeded the hitch threshold of about "+Ms(summary.Limit)+".",14,Mint,true));
            return;
        }
        Add(card,TextLine(Counts(summary)+"   ·   "+Percent(run.TimeAbove(summary.Limit))+" of capture time in hitches",14,Violet,true));
        Space(card,5);
        Add(card,TextLine("Hitches with up to 250 ms between them form a burst. Span includes the gaps. Times start at the first measured interval.",13,Muted));
        Space(card,10);
        bool extra=summary.ExtraPeak;
        int length=summary.Shown+(extra?1:0);
        if(selectedBurst>=length)selectedBurst=0;
        Add(card,TextLine("Top "+summary.Shown+" by time in hitches"+(extra?"   ·   Slowest interval also shown":""),13,Bright,true));
        var buttons=new Button[length];
        var details=new StackPanel[length];
        Action<int> select=index=>{
            selectedBurst=index;
            for(int j=0;j<length;j++){
                bool open=j==index;
                buttons[j].Background=open?Violet:Line;
                buttons[j].Foreground=open?Night:Bright;
                details[j].Visibility=open?Visibility.Visible:Visibility.Collapsed;
                AutomationProperties.SetHelpText(buttons[j],open?"Details shown":"Show interval details");
            }
        };
        for(int i=0;i<length;i++){
            int slot=i;
            var item=i==summary.Shown?summary.Slowest:summary[i];
            string label=(i==summary.Shown?"Peak":(i+1).ToString())+"    "+Stamp(item.Start)+" – "+Stamp(item.End);
            var button=buttons[i]=ActionButton(card,label,()=>{
                select(slot);card.UpdateLayout();details[slot].BringIntoView();
            });
            button.Margin=new Thickness(0,3,0,3);button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            string description=DescribeGroup(item);
            string peak="Peak "+Ms(item.Peak)+" at "+Stamp(item.PeakAt)+"   ·   Interval "+
                (item.PeakIndex+1).ToString("N0")+" of "+run.Count.ToString("N0");
            var title=TextLine(label+"    ·    "+description,13,null,true);
            title.ClearValue(TextBlock.ForegroundProperty);
            button.Content=title;
            AutomationProperties.SetName(button,label+"   "+description+"   "+peak);
            var detail=details[i]=Add(card,new StackPanel{Margin=new Thickness(12,5,12,9)});
            Add(detail,TextLine(peak,14,Gold,true));Space(detail,4);
            int first=Math.Max(0,item.PeakIndex-3),last=Math.Min(run.Count-1,item.PeakIndex+3);
            var values=Enumerable.Range(first,last-first+1).Select(n=>
                (n==item.PeakIndex?"[":"")+run.Interval(n).ToString("0.00")+(n==item.PeakIndex?"]":""));
            Add(detail,TextLine("Nearby intervals in ms   ·   "+String.Join("   ",values)+"    [peak]",13,Bright));
        }
        select(selectedBurst);
        Space(card,5);
        Add(card,TextLine("CSV intervals alone cannot verify generated frames, displayed FPS or what caused a hitch.",13,Muted));
    }
    readonly System.Collections.Generic.List<Button> boardButtons=new System.Collections.Generic.List<Button>();
    static Grid BoardRow(Panel parent){
        var grid=Add(parent,new Grid{Margin=new Thickness(0,3,0,3)});
        foreach(double weight in new[]{2.3,1.6,1.05,1.15,1.15})
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(weight,GridUnitType.Star)});
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(126)});
        return grid;
    }
    static TextBlock Cell(Grid grid,int column,string text,Brush color,bool strong=false){
        var label=Add(grid,TextLine(text,13,color,strong));
        Grid.SetColumn(label,column);
        label.TextWrapping=TextWrapping.NoWrap;label.TextTrimming=TextTrimming.CharacterEllipsis;
        label.Margin=new Thickness(0,0,5,0);label.ToolTip=text;
        return label;
    }
    Button Pick(Panel row,string text,string verb,string name,Action action,bool active=false){
        var index=boardButtons.Count;
        var button=ActionButton(row,text,delegate{
            action();ShowReport(null);
            if(boardButtons.Count>0){
                int slot=Math.Min(index/3,boardButtons.Count/3-1)*3+index%3;
                if(!boardButtons[slot].IsEnabled)slot--;
                boardButtons[slot].Focus();
            }
        },active);
        boardButtons.Add(button);
        button.MinHeight=30;button.Width=36;button.Margin=new Thickness(5,0,0,0);button.Padding=new Thickness(0);
        button.ToolTip=verb+"  ·  "+name;
        AutomationProperties.SetName(button,verb+" "+name);
        if(active)button.BorderBrush=Bright;
        return button;
    }
    void Overview(){
        var a=pair.First;var b=pair.Second;
        var card=Card(pair.Count+" captures    ·    "+a.AppName+(pair.Reference>0?"    ·    "+pair.Reference+" Hz budget":""));
        Add(card,TextLine("Choose A as the baseline and B to compare. Use × to remove a capture from this set.",13,Muted));
        Space(card,8);
        var header=BoardRow(card);
        Cell(header,0,"Capture",Muted);
        Cell(header,1,"Peaks",Muted);
        Cell(header,2,"P99",Muted);
        Cell(header,3,"Hitch time",Muted);
        Cell(header,4,"Over goal",Muted);
        Cell(header,5,"   Compare",Muted);
        double peak=pair.Runs.Max(x=>x.Peak);
        int index=0;
        foreach(var run in pair.Runs){
            var row=BoardRow(card);
            string name=(++index)+"    "+run.FileLabel;
            bool baseline=a==run,current=b==run;
            var id=Cell(row,0,name,baseline||current?Violet:Bright,baseline||current);
            id.ToolTip=name+"   ·   "+Seconds(run.Duration)+"   ·   "+run.Count.ToString("N0")+" intervals";
            var graph=Add(row,new System.Windows.Controls.Primitives.UniformGrid{
                Rows=1,Height=26,Background=Night,Margin=new Thickness(0,0,9,0),ClipToBounds=true});
            Grid.SetColumn(graph,1);
            // Aggregate adjacent pairs so bars remain readable on a narrow dialog.
            for(int n=0;n<run.Peaks.Length;n+=2){
                double ms=Math.Max(run.Peaks[n],run.Peaks[n+1]);
                Add(graph,new Border{Background=ms>a.HitchLimit?Gold:Violet,
                    VerticalAlignment=VerticalAlignment.Bottom,Height=Math.Max(1,26*ms/peak)});
            }
            string detail="Peak "+Ms(run.Peak)+" at "+Seconds(run.PeakAt);
            AutomationProperties.SetName(graph,detail);graph.ToolTip=detail;
            Cell(row,2,Ms(run.P99),Bright,true);
            Cell(row,3,Percent(run.TimeAbove(a.HitchLimit)),Bright);
            Cell(row,4,pair.Reference>0?Percent(pair.BudgetRate(run)):"—",Bright);
            var buttons=Add(row,new StackPanel{Orientation=Orientation.Horizontal});
            Grid.SetColumn(buttons,5);
            Pick(buttons,"A",baseline?"Baseline":"Set baseline",name,()=>pair.Baseline(run),baseline);
            var other=Pick(buttons,"B",current?"Comparison":"Compare",name,()=>pair.Compare(run),current);
            other.IsEnabled=!baseline;
            Pick(buttons,"×","Remove",name,()=>pair.Remove(run));
        }
        Space(card,10);
        Add(card,TextLine("Peaks in capture order    ·    Scale to "+Ms(peak)+"    ·    Amber above "+Ms(a.HitchLimit)+
            (pair.Reference>0?"    ·    Goal "+Ms(1000.0/pair.Reference):""),12,Muted));
        int skipped=pair.Runs.Sum(x=>x.Excluded);
        if(skipped>0)Add(card,TextLine(skipped.ToString("N0")+" rows from other executables excluded across the set.",13,Violet));
        Space(card,7);
        if(b!=null)Add(card,TextLine(pair.Observation(),14,Bright,true));
        string caution=pair.Caution();
        if(caution!=""){Space(card,5);Add(card,TextLine(caution,13,Gold));}
    }
}

partial class Deck {
    FrameSeries captures;
    void ForgetCaptures(){
        captures=null;
        if(resultsOpen&&page==PlayPage&&!diskStopped)PlayHome();
    }
    void CaptureSummary(){
        if(captures==null||resultGame!=null)return;
        var group=Stack();
        var actions=Stack(true);
        Put(actions,Btn("Open set","\uE9D9",()=>AnalyzeFrames(null,true)));
        var clear=Put(actions,Btn("Clear set",null,ForgetCaptures));
        clear.Margin=new Thickness(8,0,0,0);
        var title=Stack();
        Put(title,Txt("CSV    /    IN MEMORY ONLY",11,Purple,true));
        Gap(title,4);
        string name=captures.First.AppName;
        var heading=Put(title,OneLine((name==""?"Timing capture":name)+"   ·   "+captures.Count+
            (captures.Count==1?" file":" files"),16,White,true));heading.ToolTip=heading.Text;
        Put(group,Pair(title,actions));Gap(group,8);
        var a=captures.First;var b=captures.Second;
        foreach(var file in new[]{a,b}.Where(x=>x!=null)){
            var label=Put(group,OneLine((file==a?"A":"B")+"    ·    P99  "+file.P99.ToString("0.00")+" ms    ·    "+
                (file.Duration/1000).ToString("0.0")+" s    ·    "+captures.Label(file),14,White));
            label.ToolTip=label.Text;
        }
        if(b!=null){Gap(group,4);Put(group,Txt(captures.Observation(),13,Muted));}
        var warning=captures.Caution();
        if(warning!=""){Gap(group,4);Put(group,Txt(warning,13,Amber));}
        Put(globalBody,Box(group,15,Surface,13));Gap(globalBody,15);
    }
}
