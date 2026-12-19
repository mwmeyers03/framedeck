using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;


partial class Deck {
    CancellationTokenSource historyRead;
    void CancelHistory(){
        if(historyRead==null)return;
        historyRead.Cancel();
        historyRead.Dispose();historyRead=null;
    }
    static void Stat(Grid grid,int col,string label,string value,Brush brush){
        var panel=Put(grid,Stack());Grid.SetColumn(panel,col);
        Put(panel,Txt(value,26,brush,true));
        Gap(panel,3);Put(panel,Txt(label,12,Muted));
    }
    void HistoryPage(Game g){
        var top=Stack();Put(below,Box(top,20));
        var header=Stack();Put(header,Heading("Session report","\uE9D9"));Gap(header,5);
        var when=Put(header,Txt("Reading local logs…",13,Muted));header.Margin=new Thickness(0,0,10,0);
        Action reload=null;
        var refresh=Btn("Refresh","\uE72C",()=>{if(!busy&&Selected==g&&reload!=null)reload();});
        Put(top,Pair(header,refresh));
        var pending=Put(top,Txt("Game open. This snapshot will refresh after exit.",13,Purple));
        pending.Margin=new Thickness(0,6,0,0);ShowPart(pending,false);
        Gap(top,16);
        var facts=Put(top,Stack());
        Put(facts,Txt("Checking frame times, focus and generation changes. You can leave this tab to cancel.",13,Muted));
        var detail=Put(below,Stack());ShowPart(detail,false);
        var timeline=Stack();Gap(detail,14);Put(detail,Box(timeline,20));
        SessionHistory result=null;
        string started="",generation="";
        var choices=Stack(true);
        bool worst=true;
        var events=Stack();
        Button recent=null,slowest=null;
        Action render=delegate{
            events.Children.Clear();
            if(result==null||!result.HasMetrics)return;
            recent.Foreground=worst?Muted:Purple;slowest.Foreground=worst?Purple:Muted;
            recent.Background=worst?ClearBrush:InkBrush("#302A46");
            slowest.Background=!worst?ClearBrush:InkBrush("#302A46");
            if(result.Events.Length==0){Gap(events,9);Put(events,Txt("No qualifying intervals of 50 ms or longer.",13,Muted));}
            foreach(var line in worst?result.WorstEvents:result.Events){
                Divider(events,10);Put(events,Txt(line,13,line.Contains("Pacer")?Amber:White));
            }
        };
        slowest=Put(choices,Btn("Worst",null,()=>{worst=true;render();},false,true));
        recent=Put(choices,Btn("Recent",null,()=>{worst=false;render();},false,true));
        var copy=Put(choices,Btn("Copy","\uE8C8",delegate{
            if(result==null||!result.HasMetrics)return;
            string report=String.Join(Environment.NewLine,new[]{g.Name+"   ·   "+started,generation,result.Headline,result.Detail,result.Evidence,
                worst?"Worst hitches":"Recent hitches"}.Concat(worst?result.WorstEvents:result.Events));
            Clipboard.SetText(report);Notify("Session summary copied.");
        },false,true,"Copy session summary"));
        copy.Margin=new Thickness(10,0,0,0);
        Put(timeline,Pair(Heading("Hitches","\uE823"),choices));
        Put(timeline,events);Gap(detail,12);
        var footer=Put(detail,Txt("",12,Muted));
        reload=FollowSession(g,true,data=>{
            result=data.Report;
            facts.Children.Clear();
            var saved=data.Setting;
            if(saved!=null&&(saved.State==FgSetting.Preserved||saved.State==FgSetting.Conflict||saved.ReaderIssue!="")){
                Put(facts,Txt(saved.Text,13,Amber));Gap(facts,8);
            }
            if(result==null){
                if(detail.IsKeyboardFocusWithin)refresh.Focus();
                ShowPart(detail,false);
                when.Text="Report unavailable";
                Put(facts,Txt(data.Warning??"No session found.",13,Muted));
                return;
            }
            DateTime launch;
            started=DateTime.TryParse(data.Session.process.startedAt,CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out launch)?launch.ToLocalTime().ToString("MMM d, HH:mm"):"Last launch";
            generation=data.Evidence??"";
            if(!result.HasMetrics){
                if(detail.IsKeyboardFocusWithin)refresh.Focus();
                ShowPart(detail,false);
                when.Text=started+(result.Partial?"   ·   Partial":"");
                if(data.SettingsUnavailable)Put(facts,Txt("Settings unavailable. Showing session history.",13,Amber));
                Put(facts,Txt(generation,14,White));
                Gap(facts,8);
                Put(facts,Txt("No sustained generated-frame interval for FPS or hitch statistics.",13,Muted));
                return;
            }
            when.Text=started+"   ·   "+(result.Seconds/60).ToString("F1")+" min sampled"+(result.Partial?"   ·   Partial":"");
            if(result.OffSeconds>0){
                const string scope="Metrics cover earlier generated frames only.";
                generation+=" "+scope;
                Put(facts,Txt(scope,13,Amber));Gap(facts,8);
            }
            var metrics=Put(facts,new Grid());
            for(int i=0;i<4;i++)metrics.ColumnDefinitions.Add(new ColumnDefinition());
            Stat(metrics,0,"Rendered FPS",result.Rendered.ToString("F1"),White);
            Stat(metrics,1,"Presented FPS",result.Presented<0?"—":result.Presented.ToString("F0"),Purple);
            Stat(metrics,2,result.Target>0?"Batches ≥ "+result.Target:"Target unverified",result.TargetPercent<0?"—":result.TargetPercent.ToString("F0")+"%",result.TargetPercent>=90?Green:White);
            Stat(metrics,3,"Frames ≥ 50 ms",result.Hitches.ToString("N0"),result.Hitches>0?Amber:White);
            Divider(facts,14);
            if(data.SettingsUnavailable){Put(facts,Txt("Settings unavailable. Timing is shown as session history.",13,Amber));Gap(facts,8);}
            if(data.Evidence!=null){Put(facts,Txt(data.Evidence,13,Muted));Gap(facts,8);}
            string conclusion="",hint="";
            if(result.Dominant!=null){
                var scene=result.Dominant;
                conclusion=scene.Limit+"   ·   "+scene.Factor+"× in "+result.DominantPercent.ToString("F0")+"% of samples";
                hint=scene.Advice(g.AppId);
            }else{
                conclusion=result.CommonFactor==0?"Multiple generation rates":"Session timing";
                hint="Use Performance for the latest focused sample at a single multiplier.";
            }
            Put(facts,CopyBlock(conclusion,hint));Gap(facts,7);
            string metricsLine=String.Join("   ·   ",new[]{
                result.GpuMedian>0?"GPU "+result.GpuMedian.ToString("F1")+" ms":null,
                result.Dominant!=null&&result.Target>0?result.Dominant.Budget.ToString("F2")+" ms at "+result.Dominant.Factor+"×":null,
                result.SimMedian>=0?"Simulation "+result.SimMedian.ToString("F1")+" ms":null,
                result.LoadMedian>=0?result.LoadMedian.ToString("F0")+"% GPU load":null,
                result.Batches>0?result.Batches+" batches":null}.Where(t=>t!=null));
            if(metricsLine.Length>0)Put(facts,Txt(metricsLine,13,Muted));
            if(result.PacerOverlaps>0){Gap(facts,6);Put(facts,Txt("Frame pacing timeouts overlapped "+result.PacerOverlaps+" long frame"+(result.PacerOverlaps==1?".":"s."),13,Amber));}
            if(result.Events.Length<=1&&(slowest.IsKeyboardFocusWithin||recent.IsKeyboardFocusWithin))copy.Focus();
            ShowPart(slowest,result.Events.Length>1);ShowPart(recent,result.Events.Length>1);
            render();ShowPart(detail,true);
            footer.Text="Snapshot at "+DateTime.Now.ToString("HH:mm:ss")+
                ". Focused play may include menus. Software presentation timing cannot verify the monitor’s output. Nearby events alone cannot prove a cause.";
        },running=>ShowPart(pending,running));
    }
}
