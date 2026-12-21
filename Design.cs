using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Automation;

partial class Game {
    public Brush TileBrush {get{return Deck.Illustrate(Name,true);}}
    public string CardStatus {get{
        if(RuleChanged)return "Recheck LSFG rule";
        if(RecompListing)return "Check game location";
        string label=ReviewLaunch||ManualScaling?Deck.Badge(this):ReviewScaling?"Check LSFG":External!=""?External.Replace(" Adaptive",""):Deferred?"Library":Deck.DisplayBadge(this);
        if(External!=""&&!ReviewLaunch&&!ManualScaling&&!ReviewScaling&&!Deferred&&!Incomplete&&FoundFG)
            return (FGPair?"DLSS FG":"FG file")+"  ·  "+label;
        if(Deferred)return "Cached  ·  "+label;
        if(Desktop||String.IsNullOrEmpty(Platform)||label==Platform)return label;
        return Platform+"  ·  "+label;
    }}
}

partial class Deck {
    internal static string DisplayBadge(Game g){
        if(g.RuleChanged)return "Recheck LSFG rule";
        string badge=Badge(g);
        if(!g.ReviewLaunch&&!g.ReviewScaling&&!g.RecompListing&&!g.RecompCrash&&!g.Deferred&&g.Incomplete)return "Check game files";
        if(g.BrowseOnly&&(badge==g.Platform+"  ·  Play"||badge==LaunchPadApps.Picker(g)))return "Library only";
        if(!g.Deferred&&!g.ReviewLaunch&&!g.ReviewScaling&&!g.ManualScaling&&g.External!=""&&g.FoundFG)
            return (g.FGPair?"DLSS FG found":"FG file found")+"  ·  "+g.External.Replace(" Adaptive","");
        if(badge=="RTX Encore"&&g.FGPair)return "DLSS FG  ·  Encore";
        switch(badge){
            case "No FG":return "No DLSS FG found";
            case "FG blocked":return "Mod unavailable";
            case "SR only":return "DLSS upscaling found";
            case "Encore ready":return "Encore available";
            case "Can install":return "Setup available";
            case "Native DLSS-G candidate":return "Check native DLSS FG";
            default:return badge;
        }
    }
    static readonly string[] tileColors={"#604887","#275B7F","#386665","#7F485B","#48558E","#80583F"};
    internal static Brush TileColor(string key){
        int n=0;
        foreach(char c in key??"")n=(n*31+c)%997;
        var brush=Gradient(tileColors[n%tileColors.Length],"#242738");
        ((LinearGradientBrush)brush).EndPoint=new Point(.9,1);
        brush.Freeze();return brush;
    }
    // Each local game has a consistent cover and panorama while cached art loads.
    static readonly string[][] skies={
        new[]{"#20265F","#9A71EF","#FCA5BF","#413284","#1B1845"},
        new[]{"#0C3A58","#26A7B0","#FFD087","#12516E","#091E38"},
        new[]{"#561D4E","#E36170","#FFE093","#8D3458","#34133D"},
        new[]{"#192D4D","#456F92","#A4FFE5","#22496A","#091629"},
        new[]{"#33356B","#CF6B9C","#FFBC8B","#513978","#221536"},
        new[]{"#222048","#356CC4","#9FA7FF","#253977","#111934"}
    };
    static readonly System.Collections.Generic.Dictionary<int,Brush> fallbacks=new System.Collections.Generic.Dictionary<int,Brush>();
    internal static Brush Illustrate(string name,bool portrait){
        int seed=17;
        foreach(char c in name??"")seed=(seed*67+c)%16777213;
        // Frozen drawings contain no game data. Keep only the deterministic
        // seed so clearing search never requires redrawing the entire shelf.
        int key=seed*2+(portrait?1:0);
        Brush cached;
        lock(fallbacks)if(fallbacks.TryGetValue(key,out cached))return cached;
        var colors=skies[seed%skies.Length];
        var random=new Random(seed);
        double w=portrait?352:960,h=240;
        double x=w*(portrait?.5:.507)+random.Next(-23,24),y=random.Next(67,119);
        var scene=new DrawingGroup();
        using(var dc=scene.Open()){
            var sky=new LinearGradientBrush(((SolidColorBrush)InkBrush(colors[0])).Color,((SolidColorBrush)InkBrush(colors[1])).Color,90);
            sky.GradientStops.Add(new GradientStop(((SolidColorBrush)InkBrush(colors[2])).Color,.77));
            dc.DrawRectangle(sky,null,new Rect(0,0,w,h));
            for(int i=0;i<(portrait?22:80);i++){
                double r=.35+random.NextDouble()*1.15;
                dc.DrawEllipse(Brushes.Lavender,null,new Point(random.NextDouble()*w,random.Next(134)),r,r);
            }
            int style=(seed/6)%5;
            double radius=random.Next(38,62);
            var glow=new RadialGradientBrush(((SolidColorBrush)InkBrush(colors[2])).Color,Colors.Transparent);
            dc.PushOpacity(.45);dc.DrawEllipse(glow,null,new Point(x,y),radius*2.1,radius*2.1);dc.Pop();
            dc.DrawEllipse(InkBrush(colors[2]),null,new Point(x,y),radius,radius);
            dc.DrawEllipse(null,new Pen(InkBrush("#55FFFFFF"),1.4),new Point(x,y),radius+10,radius+10);
            if(style==3){
                dc.DrawEllipse(InkBrush(colors[0]),null,new Point(x+11,y-10),radius*.95,radius*.95);
                for(int i=0;i<9;i++){
                    double px=random.NextDouble()*w,py=random.NextDouble()*102;
                    dc.DrawLine(new Pen(InkBrush("#A6FFFFFF"),1.6),new Point(px,py),new Point(px+28,py-20));
                }
            }
            if(style==1){
                dc.PushTransform(new RotateTransform(-20,x,y));
                dc.DrawEllipse(null,new Pen(InkBrush("#ACFFFFFF"),2),new Point(x,y),radius*1.65,radius*.23);dc.Pop();
            }
            for(int layer=0;layer<3;layer++){
                var shape=new StreamGeometry();
                using(var path=shape.Open()){
                    path.BeginFigure(new Point(0,h),true,true);
                    double baseline=120+layer*36;
                    for(double pos=0;pos<w+60;pos+=random.Next(17,57)){
                        path.LineTo(new Point(pos,baseline+random.Next(-29,32)),true,false);
                    }
                    path.LineTo(new Point(w,h),true,false);
                }
                dc.DrawGeometry(InkBrush(layer==0?colors[3]:colors[4]),null,shape);
                if(layer==1&&style==0){
                    for(int i=0;i<(portrait?18:55);i++){
                        int top=random.Next(110,192);double left=w*random.NextDouble();
                        dc.DrawRectangle(InkBrush(colors[4]),null,new Rect(left,top,random.Next(7,20),h-top));
                        if(i%3==1)dc.DrawRectangle(InkBrush(colors[2]),null,new Rect(left+2,top+6,3,4));
                    }
                }
            }
            if(style==2){
                // Horizon grid with a road narrowing to the vanishing point.
                dc.DrawRectangle(InkBrush(colors[4]),null,new Rect(0,148,w,h-148));
                var line=new Pen(InkBrush("#74CCA2FF"),1.6);
                for(int i=-24;i<=24;i++)
                    dc.DrawLine(line,new Point(x+4*i,148),new Point(x+68*i,h));
                foreach(int py in new[]{149,154,163,179,202,235})dc.DrawLine(line,new Point(0,py),new Point(w,py));
                dc.DrawGeometry(InkBrush(colors[4]),null,new PathGeometry(new[]{new PathFigure(new Point(x,147),new PathSegment[]{
                    new LineSegment(new Point(x+79,h),true),new LineSegment(new Point(x-79,h),true)},true)}));
                foreach(int sign in new[]{-1,1})dc.DrawLine(new Pen(InkBrush(colors[2]),3),new Point(x,148),new Point(x+79*sign,h));
            }else if(style==4){
                dc.DrawRectangle(Gradient(colors[3],colors[4]),null,new Rect(0,142,w,98));
                for(int i=0;i<48;i++){
                    double py=random.Next(143,240),offset=random.Next(-35,36)*(py-122)/95;
                    dc.DrawLine(new Pen(InkBrush("#91FFE8BF"),1.5),new Point(x+offset-10,py),new Point(x+offset+random.Next(6,18),py));
                }
                for(int i=0;i<(portrait?3:12);i++){
                    double tx=i%2==0?random.Next(0,48):w-random.Next(0,40);
                    var pine=new PathFigure(new Point(tx,random.Next(84,160)),new PathSegment[]{
                        new LineSegment(new Point(tx+31,h),true),new LineSegment(new Point(tx-31,h),true)},true);
                    dc.DrawGeometry(InkBrush(colors[4]),null,new PathGeometry(new[]{pine}));
                }
            }
            if(!portrait){
                // Keep the focal point in the valley between the title and the setup panel.
                var line=new Pen(InkBrush("#46FFFFFF"),1.1);
                for(int i=0;i<25;i++){
                    var start=new Point(random.Next(300,675),random.Next(15,119));
                    dc.DrawLine(line,start,new Point(start.X+random.Next(6,85),start.Y-1));
                }
                if(style!=2){
                    var forest=new StreamGeometry();
                    using(var path=forest.Open()){
                        for(double px=230;px<800;px+=random.Next(4,11)){
                            double bottom=245-55*Math.Min(1,Math.Abs(x-px)/180),height=random.Next(14,58);
                            path.BeginFigure(new Point(px,bottom-height),true,true);
                            for(int j=1;j<=4;j++){
                                path.LineTo(new Point(px+j*height*.045,bottom-height+j*height*.25),true,false);
                                path.LineTo(new Point(px+j*height*.02,bottom-height+j*height*.22),true,false);
                            }
                            path.LineTo(new Point(px+4,240),true,false);
                            path.LineTo(new Point(px-4,240),true,false);
                            for(int j=4;j>=1;j--){
                                path.LineTo(new Point(px-j*height*.045,bottom-height+j*height*.25),true,false);
                                path.LineTo(new Point(px-j*height*.015,bottom-height+j*height*.19),true,false);
                            }
                        }
                    }
                    forest.FillRule=FillRule.Nonzero;
                    dc.DrawGeometry(InkBrush("#CF071322"),null,forest);
                }
                dc.DrawRectangle(Gradient("#DE091320","#000D1018"),null,new Rect(0,0,w*.45,h));
            }
        }
        var brush=new DrawingBrush(scene){ViewboxUnits=BrushMappingMode.Absolute,Viewbox=new Rect(0,0,w,h),
            Stretch=Stretch.UniformToFill,AlignmentX=AlignmentX.Right,AlignmentY=AlignmentY.Center};
        brush.Freeze();
        lock(fallbacks){
            if(fallbacks.Count>=40)fallbacks.Clear();
            fallbacks[key]=brush;
        }
        return brush;
    }
    // Local illustration for titles without Steam artwork. Draw it once, independent of game files.
    static readonly Lazy<Brush> landscape=new Lazy<Brush>(delegate{
        var scene=new DrawingGroup();
        using(var d=scene.Open()){
            var sky=(LinearGradientBrush)Gradient("#17182E","#5D50A4");
            sky.EndPoint=new Point(.25,1);
            d.DrawRectangle(sky,null,new Rect(0,0,960,240));
            var glow=new RadialGradientBrush(System.Windows.Media.Color.FromArgb(180,252,149,193),Colors.Transparent);
            d.DrawEllipse(glow,null,new Point(730,148),260,145);
            var stars=new Random(11);
            for(int i=0;i<96;i++){
                double r=.25+stars.NextDouble()*.8;
                d.DrawEllipse(Brushes.Lavender,null,new Point(370+stars.Next(589),stars.Next(138)),r,r);
            }
            var sun=(LinearGradientBrush)Gradient("#FFF2C9","#F393C0");sun.EndPoint=new Point(0,1);
            d.DrawEllipse(sun,null,new Point(730,122),64,64);
            d.DrawEllipse(null,new Pen(InkBrush("#49FFDEEA"),1),new Point(730,122),76,76);
            d.DrawGeometry(InkBrush("#7461B2"),null,Geometry.Parse("M0,175 L395,144 517,98 551,119 590,104 658,141 705,128 728,146 790,111 818,122 915,69 960,92 960,240 0,240Z"));
            d.DrawGeometry(InkBrush("#443F80"),null,Geometry.Parse("M0,188 L397,134 451,161 526,125 552,131 594,108 660,158 706,169 814,136 856,88 878,99 960,53 960,240 0,240Z"));
            d.DrawGeometry(InkBrush("#2B285B"),null,Geometry.Parse("M0,172 L390,121 483,148 524,142 603,170 668,181 756,165 831,179 934,125 960,117 960,240 0,240Z"));
            d.DrawGeometry(InkBrush("#191C3C"),null,Geometry.Parse("M0,240 L0,199 438,158 541,199 606,203 666,221 742,198 791,190 843,161 889,166 960,141 960,240Z"));
        }
        var art=new DrawingBrush(scene){ViewboxUnits=BrushMappingMode.Absolute,Viewbox=new Rect(0,0,960,240),Stretch=Stretch.UniformToFill,AlignmentX=AlignmentX.Right,AlignmentY=AlignmentY.Center};
        art.Freeze();return art;
    });
    void SelectLink(Button button,bool selected){
        bool rail=navigation.Contains(button);
        if(rail)button.Background=selected?InkBrush("#302C50"):ClearBrush;
        button.Foreground=selected?(rail?Purple:White):Muted;
        button.BorderBrush=selected?Purple:ClearBrush;
        AutomationProperties.SetItemStatus(button,selected?"Selected":"");
    }
    void PageLink(Button button,bool active,bool top=false){
        button.Style=(Style)view.Resources["PageLink"];
        button.Height=top?67:50;
        button.Margin=new Thickness(0,0,top?8:5,0);
        SelectLink(button,active);
    }
    WrapPanel TabStrip(Panel target){
        var links=new WrapPanel();
        Put(target,new Border{Child=links,BorderBrush=LineColor,BorderThickness=new Thickness(0,0,0,1),Margin=new Thickness(0,3,0,0)});
        return links;
    }
    static void Details(Panel panel,string label,UIElement content){
        var toggle=new Button{Background=ClearBrush,Foreground=Muted,Padding=new Thickness(0,5,8,5),MinHeight=29,HorizontalAlignment=HorizontalAlignment.Left};
        var row=Stack(true);
        var mark=Put(row,Glyph("\uE76C",12,Muted));mark.Margin=new Thickness(1,0,9,0);
        Put(row,Txt(label,13,Muted,true));
        toggle.Content=row;AutomationProperties.SetName(toggle,label);
        Action<bool> expand=show=>{
            ShowPart(content,show);mark.Text=show?"\uE70D":"\uE76C";
            AutomationProperties.SetItemStatus(toggle,show?"Expanded":"Collapsed");
        };
        toggle.Click+=delegate{expand(content.Visibility!=Visibility.Visible);};
        expand(false);Put(panel,toggle);Put(panel,content);
    }
    internal static string FocusedSummary(Insights scene){
        if(scene.Target<=0)return "Display target unverified";
        if(scene.Batches<5)return "Too few samples to rate";
        return scene.HitRate.ToString("F0")+"% of samples reached "+scene.Target+" FPS";
    }
    // Keep labels and commands available for keyboard and UI Automation.
    // Build the decorative controls only when WPF measures a result.
    sealed class FinderContent : Decorator {
        readonly string label;
        internal FinderContent(string text){label=text;}
        protected override Size MeasureOverride(Size constraint){
            if(Child==null)Child=FinderRow(label);
            return base.MeasureOverride(constraint);
        }
    }
    static DockPanel FinderRow(string text){
        var parts=text.Split(new[]{"   ·   "},2,StringSplitOptions.None);
        string title=parts[0];
        string glyph=title.StartsWith("Play ")?"\uE768":title.StartsWith("Open ")?"\uE8A7":
            title=="Settings"?"\uE713":title=="Performance"?"\uE9D9":title=="Launchers"?"\uECAA":
            title=="Session report"?"\uE823":title=="Auto tune"?"\uE9E9":"\uE7FC";
        var row=new DockPanel();
        Put(row,Glyph(glyph,16,Purple)).Margin=new Thickness(3,0,13,0);
        if(parts.Length>1){
            var detail=Txt(title=="Launchers"?"Browse games and open apps":parts[1],13,Muted);
            detail.MaxWidth=284;detail.TextTrimming=TextTrimming.CharacterEllipsis;detail.TextWrapping=TextWrapping.NoWrap;
            detail.Margin=new Thickness(9,0,0,0);
            detail.TextAlignment=TextAlignment.Right;
            DockPanel.SetDock(detail,System.Windows.Controls.Dock.Right);Put(row,detail);
        }
        var label=Put(row,Txt(title,14,White,true));
        label.TextWrapping=TextWrapping.NoWrap;label.TextTrimming=TextTrimming.CharacterEllipsis;
        row.ToolTip=text;
        return row;
    }
    int settingsTab;
    void OpenSettings(int tab){settingsTab=tab;Navigate(2);}
    void OpenTuningSettings(){
        OpenSettings(1);
        if(settingsTab==0)Notify("Auto tune requires an RTX 30 series GPU and a setup that allows Encore. Review Auto setup in General.");
    }
    void ChooseGameTab(int tab){
        Section(tab);
        if(activeGameLink!=null)activeGameLink.Focus();
    }
    void SettingsTabs(bool canTune){
        if(!canTune&&settingsTab==1)settingsTab=0;
        var strip=TabStrip(globalBody);
        string[] names={"General","Auto tune","Libraries & tools"};
        string[] icons={"\uE713","\uE9E9","\uE838"};
        for(int i=0;i<names.Length;i++){
            if(i==1&&!canTune)continue;
            int tab=i;
            var button=Put(strip,Btn(names[i],icons[i],()=>{
                if(tab==settingsTab||checkingLaunch)return;
                settingsTab=tab;Get<ScrollViewer>("globalPage").ScrollToTop();SettingsPage();
                activeSettingsLink.Focus();
            }));
            PageLink(button,tab==settingsTab);
            if(tab==settingsTab)activeSettingsLink=button;
        }
        Gap(globalBody,20);
    }
    Button activeSettingsLink;
}
