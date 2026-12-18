using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Automation;

partial class Game {
    public Brush TileBrush {get{return Deck.TileColor(Name);}}
    public string CardStatus {get{
        if(RecompListing)return "Check game location";
        string label=ReviewLaunch?Deck.Badge(this):ReviewScaling?"Check LSFG":External!=""?External.Replace(" Adaptive",""):Deferred?"Library":Deck.DisplayBadge(this);
        if(Deferred)return "Cached  ·  "+label;
        if(Desktop||String.IsNullOrEmpty(Platform)||label==Platform)return label;
        return Platform+"  ·  "+label;
    }}
}

partial class Deck {
    internal static string DisplayBadge(Game g){
        string badge=Badge(g);
        if(!g.ReviewLaunch&&!g.ReviewScaling&&!g.RecompListing&&!g.RecompCrash&&!g.Deferred&&g.Incomplete)return "Check game files";
        if(g.BrowseOnly&&(badge==g.Platform+"  ·  Play"||badge==LaunchPadApps.Picker(g)))return "Library only";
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
        button.Foreground=selected?White:Muted;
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
