using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Text.RegularExpressions;
using Forms=System.Windows.Forms;
using ShapePath=System.Windows.Shapes.Path;
using System.Windows.Automation;
using W=System.Windows;
using Msg=System.Windows.Forms.MessageBox;

// Short, read-only preview. The benchmark and its stricter timing checks are independent.
sealed class SessionChart {
    public double Real,Estimated,Tail,Low;
    public int Min,Max;
    public string Mode {get{return Min!=Max?"Mixed "+Min+"–"+Max+"×":Max==1?"1×  ·  No generation":Max+"× generation";}}
    public List<double> Values=new List<double>();
    public static SessionChart Read(Game g,Live current){
        string file=g.At(@"rtx-encore-logs\rtx-encore_perf.csv");
        Game.CheckPath(System.IO.Path.GetDirectoryName(file));
        if(!File.Exists(file)||(File.GetAttributes(file)&(FileAttributes.ReparsePoint|FileAttributes.Offline))!=0)return null;
        if(current!=null){
            DateTime last=File.GetLastWriteTimeUtc(file),start;
            if((DateTime.UtcNow-last).Duration()>TimeSpan.FromSeconds(6)||!DateTime.TryParse(current.process.startedAt,CultureInfo.InvariantCulture,DateTimeStyles.AdjustToUniversal|DateTimeStyles.AssumeUniversal,out start)||last<start)return null;
        }
        using(var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
            stream.Position=Math.Max(0,stream.Length-512*1024);
            using(var reader=new StreamReader(stream)){
                reader.ReadLine();return Parse(reader);
            }
        }
    }
    internal static SessionChart Parse(TextReader r){
        string line;var frames=new Queue<Tuple<double,int>>();int last=-1;double total=0,prev=0;
        while((line=r.ReadLine())!=null){
            var f=line.Split(',');double dt,t;int m,n;
            if(r.Peek()<0&&f.Length<11)break;
            if(f.Length<11||f[5]!="dlssg-getstate"||!int.TryParse(f[0],out n)||!int.TryParse(f[3],out m)||m<1||m>6||
                !double.TryParse(f[1],NumberStyles.Float,CultureInfo.InvariantCulture,out t)||!(t>=0&&t<1e12)||
                !double.TryParse(f[2],NumberStyles.Float,CultureInfo.InvariantCulture,out dt)||!(dt>0&&dt<=2000)){
                frames.Clear();last=-1;total=0;continue;
            }
            if(last>=0&&(last+1!=n||Math.Abs(t-prev-dt)>1)){frames.Clear();total=0;}
            last=n;prev=t;frames.Enqueue(Tuple.Create(dt,m));total+=dt;
            while(frames.Count>1&&total-frames.Peek().Item1>=30000)total-=frames.Dequeue().Item1;
        }
        if(total<29950||frames.Count<120)return null;
        var sorted=frames.Select(x=>x.Item1).OrderByDescending(x=>x).ToArray();
        int worst=(int)Math.Ceiling(sorted.Length/100.0);
        var chart=new SessionChart{Min=frames.Min(x=>x.Item2),Max=frames.Max(x=>x.Item2),Real=1000*frames.Count/total,Estimated=1000*frames.Sum(x=>x.Item2)/total,Tail=sorted[worst-1],Low=1000/sorted.Take(worst).Average()};
        double elapsed=0;int count=0;
        foreach(var pair in frames){elapsed+=pair.Item1;count+=pair.Item2;if(elapsed>=490){chart.Values.Add(count*1000/elapsed);count=0;elapsed=0;}}
        return chart;
    }
}

partial class Deck {
    StackPanel below,heroSlot;
    Game profile;
    Action updatePage;
    TextBlock statusBadge;
    bool isLive;
    static Brush Gradient(string a,string b){return new LinearGradientBrush(((SolidColorBrush)InkBrush(a)).Color,((SolidColorBrush)InkBrush(b)).Color,0);}
    static Border Chip(string text,Brush foreground,Brush bg=null){
        return new Border{Background=bg??InkBrush("#D71B1D28"),CornerRadius=new CornerRadius(6),Padding=new Thickness(10,5,10,5),Child=Txt(text,12,foreground,true),VerticalAlignment=VerticalAlignment.Center};
    }
    static DockPanel Heading(string text,string icon){
        var p=new DockPanel();var i=Put(p,Glyph(icon,17,Purple));i.Margin=new Thickness(0,0,11,0);Put(p,Txt(text,17,White,true));return p;
    }
    static StackPanel CopyBlock(string name,string description){
        var s=Stack();Put(s,Txt(name,15,White,true));
        if(!String.IsNullOrEmpty(description)){Gap(s,5);Put(s,Txt(description,13,Muted));}
        return s;
    }
    static TextBlock Fact(Panel parent,string label,string value,Brush color=null){
        var t=Txt(value,13,color??White,true);t.MaxWidth=138;t.TextAlignment=TextAlignment.Right;t.Margin=new Thickness(10,0,0,0);
        var text=Txt(label,13,Muted);text.MinWidth=99;
        var row=Put(parent,Pair(text,t));
        row.SizeChanged+=delegate{t.MaxWidth=Math.Max(86,row.ActualWidth*.52);};
        return t;
    }
    static string Clean(string value){return Regex.Replace(value??"",@"\s+/\s+","  ·  ").Trim();}
    void DrawProfile(bool reset){
        var g=Selected;
        if(profile!=g||reset)Get<ScrollViewer>("sheet").ScrollToTop();
        profile=g;body.Children.Clear();updatePage=null;
        if(g==null){
            var info=Stack();Gap(info,42);Put(info,Glyph(busy?"\uE895":"\uE721",32,Purple));Gap(info);
            bool searched=filter!=0||!String.IsNullOrWhiteSpace(search.Text);
            Put(info,Txt(busy?"Checking your library":searched?"No matches":"Add your games",25,White,true));Gap(info,8);
            Put(info,Txt(busy?"Reading local game profiles…":searched?"Try a shorter name or clear the active filters.":"Choose your local game drives to begin. You can also add a custom folder.",14,Muted));
            if(!busy){Gap(info,18);var action=Put(info,Btn(searched?"Clear search and filters":"Select drives",null,()=>{if(searched)ClearSearch();else ChooseDrives();},true));action.HorizontalAlignment=HorizontalAlignment.Left;}
            info.HorizontalAlignment=HorizontalAlignment.Center;Put(body,info);return;
        }
        try{
            if(!g.HasEncore||g.Incomplete||g.Blocked)section=0;
            heroSlot=Put(body,Stack());below=Put(body,Stack());Section(section,false);
        }catch(Exception ex){Notify(ex.Message);}
    }
    void Section(int tab,bool scroll=true){
        var g=Selected;if(g==null||g!=profile||heroSlot==null)return;
        if(tab!=0&&(!g.HasEncore||g.Deferred||g.Incomplete||g.Blocked))return;
        section=tab;updatePage=null;heroSlot.Children.Clear();below.Children.Clear();
        if(scroll)Get<ScrollViewer>("sheet").ScrollToTop();
        var hero=new Grid();
        var art=Cover.Read(g.AppId,true);
        var outer=Box(hero,0,Gradient("#28223C","#252B41"),17);
        Put(heroSlot,outer);
        if(art!=null)outer.Background=new ImageBrush(art){Stretch=Stretch.UniformToFill,AlignmentY=AlignmentY.Center};
        var shade=new LinearGradientBrush();
        shade.StartPoint=new Point(0,.5);shade.EndPoint=new Point(1,.5);
        shade.GradientStops.Add(new GradientStop(Color.FromArgb(249,13,15,24),0));
        shade.GradientStops.Add(new GradientStop(Color.FromArgb(183,13,15,24),.4));
        shade.GradientStops.Add(new GradientStop(Color.FromArgb(33,13,15,24),1));
        Put(hero,new Border{Background=shade,CornerRadius=new CornerRadius(16)});
        var heroCopy=Put(hero,Stack());heroCopy.Margin=new Thickness(27,24,62,24);
        var meta=Put(heroCopy,Stack(true));
        Put(meta,Chip(Badge(g),Purple,InkBrush("#EE332D4B")));
        var info=Put(meta,Txt((g.AppId==null?"Local":"Steam")+"   ·   "+Drive(g)+"   ·   "+g.Info.Mode,13,InkBrush("#DFE2ED")));info.Margin=new Thickness(12,0,0,0);
        Gap(heroCopy,section==0?18:9);
        var name=Put(heroCopy,Txt(g.Name,section==0?(g.Name.Length>33?29:35):25,White,true));name.MaxWidth=660;name.HorizontalAlignment=HorizontalAlignment.Left;
        name.ToolTip=g.Name;name.TextTrimming=TextTrimming.CharacterEllipsis;name.MaxHeight=96;
        Button gear=null;
        gear=Btn("","\uE712",()=>Manage(g,gear),false,false,"Manage game");
        gear.Background=InkBrush("#D61D202D");gear.HorizontalAlignment=HorizontalAlignment.Right;gear.VerticalAlignment=VerticalAlignment.Top;gear.Margin=new Thickness(0,18,17,0);
        gear.IsEnabled=!busy;Put(hero,gear);
        bool encore=g.HasEncore&&!g.Blocked&&!g.Deferred&&!g.Incomplete;
        var actions=Put(heroCopy,Stack(true));
        if(encore){
            Gap(heroCopy,0);actions.Margin=new Thickness(0,21,0,0);
            foreach(int i in new[]{0,1,2}){
                if(i==2&&!benchmark.Enabled)continue;
                string[] labels={"Overview","Performance","Auto tune"};string[] icons={"\uE80F","\uE9D9","\uE9E9"};
                var b=Put(actions,Btn(labels[i],icons[i],()=>Section(i),section==i));b.Margin=new Thickness(0,0,8,0);
                if(section!=i)b.Background=InkBrush("#E1242734");
            }
        }else if(g.Deferred){
            actions.Margin=new Thickness(0,17,0,0);Put(actions,Btn("Review drives","\uEDA2",ChooseDrives,true));
        }else if(!busy){
            bool mods=Package.Managed(g);
            if(benchmark.Enabled&&mods)Put(actions,Btn(benchmark.Text,"\uE9D9",()=>RunBenchmark(null,null),true));
            else if(!factor.Enabled&&primary.Enabled)Put(actions,Btn(primary.Text,"\uE713",()=>Apply(null,null),true));
            else if(lsfg.Enabled&&!factor.Enabled&&!g.HasEncore)Put(actions,Btn("LSFG options","\uE713",()=>OpenLossless(null,null)));
            if(actions.Children.Count>0)actions.Margin=new Thickness(0,18,0,0);
        }
        Gap(below,18);
        if(!encore||busy){Basic(g);return;}
        try{
            if(section==2)TuningPage(g);else Overview(g,section==1);
        }catch(Exception e){updatePage=null;Put(below,Box(CopyBlock("Profile unavailable",e.Message)));}
    }
    void UndoProfile(Game g){
        if(Selected!=g||busy)return;
        if(RuntimeSet.Active(g))RestoreRuntime(false);else if(g.HasEncore)RemoveEncore(true);else if(CanResume(g))ResumeAuto();else Change(true);
    }
    void Manage(Game g,Button button){
        if(Selected!=g||busy)return;
        var options=new List<Tuple<string,Action>>();
        if(open.Enabled)options.Add(Entry("Open game folder",()=>OpenFolder(null,null)));
        if(g.AppId!=null)options.Add(Entry("Copy Steam ID",()=>W.Clipboard.SetText(g.AppId)));
        if(!g.Deferred){
            if(choose.Visible&&choose.Enabled&&(g.HasEncore||factor.Visible&&(factor.Enabled||Package.Managed(g))))
                options.Add(Entry(g.HasEncore?"Switch to LSFG":Package.Managed(g)?"Switch to Encore":"Choose SM86 ZIP",()=>{
                    if(Selected!=g)return;if(g.HasEncore)RestoreRuntime(true);else if(Package.Managed(g))SwitchEncore();else Pick(null,EventArgs.Empty);
                }));
            if(lsfg.Enabled&&!g.HasEncore&&g.External=="")options.Add(Entry("LSFG options",()=>OpenLossless(null,null)));
            if(undo.Enabled)options.Add(Entry(undo.Text,()=>{
                UndoProfile(g);
            }));
            if(remove.Enabled)options.Add(Entry("Remove mod…",()=>Remove(null,null)));
        }
        options.Add(Entry("Manage libraries",ChooseDrives));ActionsMenu(button,options);
    }
    void Basic(Game g){
        var panel=Stack();Put(below,Box(panel,23));
        Put(panel,Heading(g.Deferred?"Cached game":g.External!=""?"Lossless Scaling":g.Ready||Package.Managed(g)?"Frame generation":"Compatibility","\uE946"));
        Gap(panel,14);
        Put(panel,Txt(g.Deferred?"This library is listed in Steam. Game files have not been checked on "+Drive(g)+" and installation is disabled.":Clean(reason.Text),14,Muted));
        if(!g.Deferred&&activity.Text!=""){Gap(panel,8);Put(panel,Txt(Clean(activity.Text),13,Purple));}
        if(!g.Deferred&&factor.Visible&&factor.Enabled){
            Divider(panel,18);Put(panel,Txt("Generation mode",14,White,true));Gap(panel,10);
            var row=Put(panel,new WrapPanel());
            for(int i=0;i<factor.Items.Count;i++){
                int n=i;
                var b=Put(row,Btn(factor.Items[i],null,()=>{factor.SelectedIndex=n;RefreshDetails(false);},false));
                if(i==factor.SelectedIndex){b.Foreground=Purple;b.BorderBrush=Purple;b.Background=InkBrush("#302B46");}
                b.Margin=new Thickness(0,0,8,8);
            }
            Gap(panel,9);var controls=Put(panel,new WrapPanel());
            if(primary.Enabled||Package.Managed(g)){var apply=Put(controls,Btn(primary.Text,null,()=>Apply(null,null),primary.Enabled));apply.IsEnabled=primary.Enabled;}
            else if(choose.Enabled)Put(controls,Btn("Choose SM86 ZIP","\uE8B7",()=>Pick(null,null),true));
            if(undo.Enabled){var b=Put(controls,Btn(undo.Text,null,()=>UndoProfile(g),false,true));b.Margin=new Thickness(7,0,0,0);}
        }
        if(!g.Deferred){
            Divider(panel,17);
            Put(panel,Txt(g.Features==""?"Local installation":g.Features.Trim(),13,White,true));
            Gap(panel,5);Put(panel,Txt(location.Text,13,Muted));
            if(g.Ready||g.HasEncore||Package.Managed(g)){Gap(panel,15);Put(panel,Txt("Use mods only in permitted offline games without anti-cheat.",13,Amber));}
        }
    }
    void UpdateDashboard(){
        try{if(page==0&&updatePage!=null)updatePage();else if(page==1)UpdateLaunchers();}
        catch(Exception ex){Notify(ex.Message);if(Game.DiskFault(ex))updatePage=null;}
    }
    static string SizeLabel(int[] size){return size!=null&&size.Length==2?size[0]+" × "+size[1]:"—";}
    static void Graph(Grid plot,SessionChart chart){
        plot.Children.Clear();var values=chart.Values;
        if(values.Count<2)return;
        var layer=new Canvas{Width=540,Height=95};
        double top=Math.Ceiling((values.Max()+3)/10)*10,bottom=Math.Max(0,Math.Floor((values.Min()-3)/10)*10);
        var points=new PointCollection();
        for(int i=0;i<values.Count;i++)points.Add(new Point(i*540.0/(values.Count-1),(top-values[i])*93/(top-bottom)+1));
        for(int i=1;i<4;i++)Put(layer,new Line{X1=0,X2=540,Y1=23*i,Y2=23*i,Stroke=LineColor});
        var area=new PointCollection(points);area.Add(new Point(540,95));area.Add(new Point(0,95));
        Put(layer,new Polygon{Points=area,Fill=new LinearGradientBrush(Color.FromArgb(92,174,154,255),Color.FromArgb(0,174,154,255),90)});
        Put(layer,new Polyline{Points=points,Stroke=Purple,StrokeThickness=2,StrokeLineJoin=PenLineJoin.Round});
        var range=Put(plot,new Grid{Width=35,HorizontalAlignment=HorizontalAlignment.Left});
        Put(range,Txt(top.ToString("0"),11,Muted)).VerticalAlignment=VerticalAlignment.Top;
        Put(range,Txt(bottom.ToString("0"),11,Muted)).VerticalAlignment=VerticalAlignment.Bottom;
        Put(plot,new Viewbox{Child=layer,Stretch=Stretch.Fill,Margin=new Thickness(35,0,0,0)});
        plot.ToolTip="Estimated FPS over 30 seconds. Range "+values.Min().ToString("F0")+"–"+values.Max().ToString("F0")+" FPS.";
    }
    void Overview(Game g,bool expanded){
        string cfg=Neural.Settings(g),mode=Clean(Encore.Mode(g));
        string request=Neural.Setting(cfg,"dlssSrPreset","game").ToUpperInvariant();
        var q=g.Tuning;
        var cards=Columns(1.12,1);
        Put(below,cards);
        var performance=Stack();var right=Stack();
        var a=Box(performance,20);var b=Box(right,20);
        if(expanded){Put(below,a);Gap(below);Put(below,b);}
        else{Put(cards,a);Grid.SetColumn(b,1);Put(cards,b);a.Margin=new Thickness(0,0,8,0);b.Margin=new Thickness(8,0,0,0);}
        statusBadge=Txt("",12,Green,true);
        Put(performance,Pair(Heading("Frame rate","\uE9D9"),statusBadge));Gap(performance,16);
        var metrics=Put(performance,Columns());
        var first=Put(metrics,Stack());var last=Put(metrics,Stack());Grid.SetColumn(last,1);
        var estimate=Put(first,Txt("—",32,Purple,true));var estimateLabel=Put(first,Txt("Estimated FPS",13,Muted));
        var real=Put(last,Txt("—",32,White,true));Put(last,Txt("Rendered FPS",13,Muted));
        Gap(performance,15);
        var plot=Put(performance,new Grid{Height=expanded?140:83,ClipToBounds=true});
        Gap(performance,9);
        var graphNote=Put(performance,Txt("",12,Muted));
        var lows=Txt("",13);var tail=Txt("",13);
        if(expanded){Divider(performance,15);Put(performance,Pair(lows,tail));Gap(performance,8);Put(performance,Txt("Estimates use the reported multiplier. Displayed frames and input latency are unmeasured.",12,Muted));}
        Put(right,Heading("Game profile","\uE713"));Gap(right,19);
        var fg=Fact(right,"Frame generation","Encore");Divider(right);
        var sr=Fact(right,"DLSS model",request);Divider(right);
        var res=Fact(right,"Output","—");Divider(right);
        TextBlock input=null;
        if(expanded){input=Fact(right,"Render input","—");Divider(right);}
        var nr=Fact(right,"Neural Rendering","—");Divider(right);
        var tuning=Fact(right,"Auto tune","—");
        var advice=Stack();Gap(below,16);Put(below,Box(advice,19));
        var heading=Txt("",15,White,true);var note=Txt("",13,Muted);
        var text=Stack();Put(text,heading);Gap(text,5);Put(text,note);text.Margin=new Thickness(0,0,17,0);
        bool held=q.Held&&benchmark.Enabled;
        var manage=Btn(expanded?"Overview":held?"View trials":"Settings",expanded?"\uE80F":held?"\uE9D9":"\uE713",()=>{if(expanded)Section(0);else if(held)Section(2);else Navigate(2);});
        Put(advice,Pair(text,manage));
        Gap(below,18);
        var keyrow=Put(below,new WrapPanel{HorizontalAlignment=HorizontalAlignment.Center});
        foreach(string pair in Neural.Shortcuts(g,false).Split(new[]{"     /     "},StringSplitOptions.RemoveEmptyEntries)){
            var split=pair.Trim().Split(new[]{"   "},2,StringSplitOptions.RemoveEmptyEntries);
            if(split.Length==2)Put(keyrow,Chip(split[0],White,InkBrush("#262A36")));
            string label=split.Last().Replace("NR","Neural Rendering");
            Put(keyrow,Txt(label,12,Muted)).Margin=new Thickness(8,0,21,0);
        }
        TextBlock comparison=null,progress=null,detailsLive=null;Button reset=null;
        if(expanded){
            Gap(below);var extra=Stack();Put(below,Box(extra));
            Put(extra,Heading("Neural Rendering test","\uE9D2"));Gap(extra);
            comparison=Put(extra,Txt("",14));Gap(extra,6);progress=Put(extra,Txt("",13,Muted));Gap(extra,9);detailsLive=Put(extra,Txt("",13,Muted));
            Gap(extra,14);reset=Put(extra,Btn("Retest NR",null,()=>{
                if(busy||q.Held||!Neural.Enrolled||!AutoNR.Enabled||Selected!=g)return;
                if(Ask("Clear the saved Neural Rendering comparison for this game and test again during focused play?","Retest Neural Rendering")){
                    g.Comparison.Reset();UpdateDashboard();
                }
            }));reset.HorizontalAlignment=HorizontalAlignment.Left;
        }
        updatePage=delegate{
            if(Selected!=g)return;
            var live=Live.Read(g);isLive=live!=null&&live.Running(g);
            var chart=live==null?null:SessionChart.Read(g,isLive?live:null);
            statusBadge.Text=isLive?"●  Live":live==null?"No session":"Last session";statusBadge.Foreground=isLive?Green:Subtle;
            estimateLabel.Text=chart!=null&&chart.Max==1?"Output FPS (est.)":"Estimated FPS";
            estimate.Text=chart==null?"—":chart.Estimated.ToString(chart.Max==1?"F1":"F0");real.Text=chart==null?"—":chart.Real.ToString("F1");
            plot.Children.Clear();
            if(chart!=null){
                Graph(plot,chart);graphNote.Text=chart.Mode+"   ·   "+(isLive?"Last 30 seconds":"Previous 30 s sample");
                lows.Text=chart.Low.ToString("F1")+" FPS   ·   1% low";tail.Text=chart.Tail.ToString("F1")+" ms   ·   P99 frame time";
            }else{
                var label=Put(plot,Txt(isLive?"Collecting a continuous 30-second sample…":"Start the game to see live timing.",13,Muted));label.HorizontalAlignment=HorizontalAlignment.Center;
                graphNote.Text="Waiting for timing data";lows.Text=tail.Text="";
            }
            var gen=isLive?live.frameGeneration:null;
            fg.Text=gen==null?mode:gen.state!="active"?"Off in game":(gen.mode=="dynamic"?"Dynamic":"Active")+(gen.multiplier.HasValue?"  ·  "+gen.multiplier+"×":"");
            fg.Foreground=gen!=null&&gen.state=="active"?Green:White;
            var up=live==null?null:live.superResolution;
            string model=isLive&&up!=null?up.preset:null;
            sr.Text=String.IsNullOrWhiteSpace(model)?request+" requested":model.ToUpperInvariant();
            res.Text=up==null?"—":(isLive?"":"Last  ")+SizeLabel(up.output);
            nr.Text=isLive&&live.neuralRendering!=null?(live.neuralRendering.state=="active"?"On":live.neuralRendering.state=="off"?"Off":live.neuralRendering.state):File.Exists(g.At(Neural.FileName))?"Runtime ready":"No runtime";
            tuning.Text=q.Held?"Paused":!Quality.Enabled||!AutoNR.Enabled||!Neural.Enrolled?"Off":q.plan!=null&&q.plan.Final?"Complete":"Enabled";
            tuning.Foreground=q.Held?Amber:White;
            heading.Text=q.Held?"Tuning paused for this game":!isLive?"Ready for offline play":gen==null||gen.state!="active"?"Check frame generation":"Session details";
            note.Text=q.Held?"FrameDeck is monitoring only. Your current settings stay in place.":isLive?live.Guidance(g):"Launch in DX12 with DLSS Frame Generation enabled. You can leave FrameDeck in the tray.";
            if(expanded){
                input.Text=SizeLabel(up==null?null:up.render);
                reset.IsEnabled=!q.Held&&Neural.Enrolled&&AutoNR.Enabled&&!busy&&!g.Comparison.InProgress;
                comparison.Text=g.Comparison.Result==""?"No matched results yet.":g.Comparison.Result;
                progress.Text=q.Held?"Neural Rendering tests are paused.":!Neural.Enrolled||!AutoNR.Enabled?"Turn on Neural Rendering tests in Settings.":g.Comparison.Progress;
                detailsLive.Text=mode+"   ·   Requested model "+request;
            }
        };
        updatePage();
    }
    bool Ask(string question,string caption){
        return Msg.Show(this,question,caption,Forms.MessageBoxButtons.OKCancel,Forms.MessageBoxIcon.Information,Forms.MessageBoxDefaultButton.Button2)==Forms.DialogResult.OK;
    }
    void TuningPage(Game game){
        var q=game.Tuning;
        var main=Stack();Put(below,Box(main));
        var label=Put(main,Txt("",19,White,true));Gap(main,6);
        var progress=Put(main,Txt("",14,Muted));Gap(main,14);
        var graphics=Put(main,Txt("",13,Purple));Gap(main,10);
        var load=Put(main,Txt("",13,Muted));
        var grid=Stack();Gap(below,16);Put(below,Box(grid));
        Put(grid,Heading("Test results","\uE9D9"));Gap(grid);
        var data=Put(grid,Stack());Gap(grid,9);
        Put(grid,Txt("Target 240 FPS including generated frames. Each result uses three matched 30-second samples.",12,Muted));
        Gap(below,15);var row=Put(below,new WrapPanel());
        var enable=Put(row,Btn("Open settings","\uE713",()=>Navigate(2),true));
        var retest=Put(row,Btn("Retest game","\uE72C",()=>{
            if(!Neural.Enrolled||!AutoNR.Enabled||!Quality.Enabled){Navigate(2);return;}
            if(Ask("Reset this game’s DLSS history and restart trials? Managed graphics changes will be restored first. Close the game before continuing.","Retest game")){q.Reset(false);Section(2);}
        },true));
        var restore=Put(row,Btn("Restore & pause",null,()=>{
            if(Ask("Restore the original managed settings for this game and pause tuning? Close the game first.","Restore settings")){q.Reset(true);Section(2);}
        }));
        var undoNative=Put(row,Btn("Restore graphics",null,()=>{
            if(Ask("Undo managed graphics changes for this game? Close the game first.","Restore graphics")){q.RestoreGraphics();Section(2);}
        }));
        var test=Put(row,Btn("Test menu edit",null,()=>{
            if(!q.CanTestMenu)return;
            var step=q.Trial.Step;
            if(Ask("Already applied "+step.Label+" in the game? Compare that saved edit and allow rollback on exit if it underperforms? A live change can cause a stall.","Test menu edit"))q.TestMenu(step);
        }));
        foreach(Button button in row.Children)button.Margin=new Thickness(0,0,9,8);
        var hint=Put(below,Txt("",13,Muted));
        string key=null;
        updatePage=delegate{
            var s=Live.Read(game);bool running=s!=null&&s.Running(game);
            label.Text=q.Held?"Paused for this game":Clean(q.Summary());
            progress.Text=q.Held?"No automatic changes are scheduled. Retest after closing the game to resume.":q.CanTestMenu?"The next change applies after exit. To test sooner, apply only the queued change in the game, then choose Test menu edit.":Clean(q.Progress);
            graphics.Text=Clean(q.GraphicsSummary);load.Text=Clean(q.LastLoad);
            bool enabled=Neural.Enrolled&&AutoNR.Enabled&&Quality.Enabled;
            ShowPart(enable,!enabled);
            ShowPart(retest,enabled&&q.plan!=null);
            ShowPart(restore,q.plan!=null);
            ShowPart(load,!String.IsNullOrWhiteSpace(load.Text));
            retest.IsEnabled=restore.IsEnabled=!running&&!busy;undoNative.IsEnabled=!running&&!busy;
            ShowPart(undoNative,q.Trial!=null&&q.Trial.Steps.Any(x=>x.Applied||x.Started)&&!q.plan.Pending);
            ShowPart(test,q.CanTestMenu&&running);
            hint.Text=running?"Close the game before retesting or restoring settings.":"Global automation controls are in Settings.";
            string next=q.plan==null?"":q.plan.Rows.Count+"|"+q.plan.Ignored.Count+"|"+q.plan.Final+"|"+q.plan.Current;
            if(next==key)return;key=next;data.Children.Clear();
            if(q.plan==null||q.plan.Rows.Count+q.plan.Ignored.Count==0){Put(data,Txt("No completed trials yet.",14,Muted));return;}
            var best=q.plan.Best();
            Scores(data,new[]{"Model & scale","Est. FPS","Real FPS","1% low","P99","Limit","Result"},Muted);
            foreach(var r in q.plan.Rows)Scores(data,new[]{QualityPlan.Name(r.Actual),r.Output.ToString("F1"),r.Real.ToString("F1"),r.Low.ToString("F1"),r.Tail.ToString("F1")+" ms",r.Limit??"—",(r==best?"Best · ":"")+(r.Pass?"Pass":r.Output<240?"Below 240":"Pacing")},r==best?Green:White);
            foreach(var skipped in q.plan.Ignored)Scores(data,new[]{QualityPlan.Name(skipped),"—","—","—","—","—","Unverified"},Muted);
        };
        updatePage();
    }
    static void Scores(StackPanel table,string[] values,Brush color){
        var grid=Put(table,new Grid());
        double[] sizes={1.6,1,1,.85,.95,1.25,1.45};
        for(int i=0;i<values.Length;i++){
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(sizes[i],GridUnitType.Star)});
            var t=Put(grid,Txt(values[i],12,color,true));t.Margin=new Thickness(0,6,5,6);Grid.SetColumn(t,i);
        }
        Divider(table,2);
    }
    void GlobalTitle(string heading,string caption){
        globalBody.Children.Clear();Put(globalBody,Txt(heading,29,White,true));Gap(globalBody,6);
        Put(globalBody,Txt(caption,14,Muted));Gap(globalBody,23);
    }
    void SettingRow(Panel parent,string name,string info,bool on,Action change,bool first=false){
        if(!first)Divider(parent,15);
        var toggle=Btn(on?"On":"Off",null,()=>{change();SettingsPage();});
        var switchTrack=new Border{Width=33,Height=18,CornerRadius=new CornerRadius(9),Background=on?Purple:InkBrush("#595F72"),Margin=new Thickness(10,0,0,0),Child=new Ellipse{Fill=on?Dark:White,Width=12,Height=12,Margin=new Thickness(3),HorizontalAlignment=on?HorizontalAlignment.Right:HorizontalAlignment.Left}};
        Put((StackPanel)toggle.Content,switchTrack);
        toggle.Padding=new Thickness(6);toggle.ToolTip=on?"Turn off":"Turn on";
        toggle.Background=ClearBrush;toggle.Foreground=on?Purple:Muted;
        toggle.Margin=new Thickness(20,0,0,0);toggle.Width=88;toggle.IsEnabled=!busy;
        AutomationProperties.SetName(toggle,name+(on?" enabled":" disabled"));
        Put(parent,Pair(CopyBlock(name,info),toggle));
    }
    void SettingsPage(){
        GlobalTitle("Settings","Automation applies across eligible offline games. A game you’ve paused stays paused.");
        var controls=Stack();Put(globalBody,Box(controls,23));
        bool auto=AutoInstall.Read(Home)!=null;
        SettingRow(controls,"Auto setup",auto&&!AutoInstall.Full(Home)?"Legacy mode is enabled. Select On to upgrade or turn it off.":"Select a compatible frame generator when scanning your libraries.",auto,()=>ToggleAuto(null,null),true);
        SettingRow(controls,"Neural Rendering tests","Compare on and off during gameplay, then save the better result.",Neural.Enrolled&&AutoNR.Enabled,()=>ToggleNeural(null,null));
        SettingRow(controls,"Auto DLSS","Find the highest tested quality that reaches 240 FPS. Requires Neural Rendering tests.",Quality.Enabled,()=>{
            if(!Quality.Enabled&&!Ask("Enable automatic model and scale changes for managed offline Encore games?","Auto DLSS"))return;
            Quality.Enable(!Quality.Enabled);foreach(var g in games)g.PauseTuning();
        });
        SettingRow(controls,"Live DLSS trials","Test models and render scales during play. Incompatible changes wait until exit.",Quality.LiveEnabled,()=>{
            if(Quality.LiveEnabled||Ask("Allow in-game model and scale changes? Switching can hitch. FrameDeck backs up each edit.","Live DLSS trials"))Quality.EnableLive(!Quality.LiveEnabled);
        });
        SettingRow(controls,"Game graphics","Test individual graphics settings after exit. Requires Auto DLSS and Neural Rendering tests.",Quality.GraphicsEnabled,()=>{
            if(Quality.GraphicsEnabled||Ask("Edit existing supported graphics settings after game exit? FrameDeck backs up edits and rolls back weak results.","Game graphics"))Quality.EnableGraphics(!Quality.GraphicsEnabled);
        });
        Gap(globalBody,17);
        var link=Stack();Put(globalBody,Box(link,21));Put(link,Heading("Libraries & tools","\uE8B7"));Gap(link,10);
        Put(link,Txt(primaryOnly?"Tray startup loads the primary Steam library. Rescan to check all selected drives.":"Selected drives   "+String.Join("   ",drives),13,Muted));Gap(link,14);
        var row=Put(link,new WrapPanel());
        Put(row,Btn("Manage libraries",null,ChooseDrives)).IsEnabled=!busy;
        Put(row,Btn("NVIDIA App","\uE8A7",()=>OpenNvidia(null,null)));
        Put(row,Btn("Encore guide","\uE8A7",()=>System.Diagnostics.Process.Start("https://github.com/SilyNoMeta/rtx-encore/blob/v2.7.0/docs/SETTINGS.md")));
        foreach(Button b in row.Children)b.Margin=new Thickness(0,0,9,4);
        Gap(globalBody);Put(globalBody,Txt("FrameDeck 12    ·    Ctrl + F to search    ·    F5 to rescan    ·    Esc to go back",12,Muted));
    }
    readonly TextBlock[] launcherConfig=new TextBlock[2],launcherReading=new TextBlock[2];
    void LauncherPage(){
        GlobalTitle("Launchers","Check what each renderer requested and what it actually reported.");
        foreach(bool gta in new[]{true,false}){
            int i=gta?0:1;
            var p=Stack();Put(globalBody,Box(p,24));
            var icon=Box(Glyph(gta?"\uE7FC":"\uE7F4",23,Purple),13,InkBrush("#302B46"),12);
            icon.Margin=new Thickness(0,0,14,0);
            var header=Put(p,new DockPanel());Put(header,icon);
            Put(header,CopyBlock(gta?"Americas Launcher":"Lichii",gta?"GTA   ·   VODKA renderer":"Vulkan   ·   Integrated Lossless Scaling"));
            Divider(p,17);
            launcherConfig[i]=Fact(p,"Configuration","Reading…");Gap(p,12);launcherReading[i]=Fact(p,"Renderer report","Waiting…",Purple);
            launcherConfig[i].MaxWidth=launcherReading[i].MaxWidth=470;
            Gap(p,18);
            var buttons=Put(p,Stack(true));
            foreach(bool restore in new[]{false,true}){
                var b=Put(buttons,Btn(restore?"Restore backup":"Configure FG",restore?"\uE7A7":"\uE713",()=>{
                    bool shared=!gta&&RendererFG.Shared;
                    string msg=(restore?"Restore the previous frame generation settings?":gta?"Request DLSS FG at 4× with a 60 FPS base cap?":"Request integrated LSFG targeting 240 FPS?")+
                        (shared?" Lichii shares this configuration with Eden. Both will change.":"");
                    if(!Ask(msg,"Launcher settings"))return;
                    Notify(RendererFG.Apply(gta,restore));LauncherPage();
                },!restore));
                b.IsEnabled=!busy&&(!restore||File.Exists(RendererFG.Backup(gta)));b.Margin=new Thickness(0,0,9,0);
            }
            Gap(globalBody,16);
        }
        Put(globalBody,Txt("Close the launcher and renderer before making changes. The tray checks for generated frames during play.",13,Muted));
        UpdateLaunchers();
    }
    void UpdateLaunchers(){
        for(int i=0;i<2;i++){
            string[] result=RendererFG.Report(i==0).Split('\n');
            launcherConfig[i].Text=Clean(result[0]);launcherReading[i].Text=result.Length>1?Clean(result[1]):"No report available";
        }
    }
}
