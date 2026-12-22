using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Automation;
using System.Windows.Input;
using Forms=System.Windows.Forms;
using W=System.Windows;
using Ui=System.Windows.Controls;

// Keep every layer opaque and dark when WinForms or WPF recreates a surface.
// The outer form alone does not control the background of the child HWND.
static class StudioSurface {
    internal static readonly System.Drawing.Color Back=System.Drawing.Color.FromArgb(16,17,28);
    internal static readonly Color Clear=Color.FromRgb(16,17,28);
    internal static Forms.Integration.ElementHost Create(Grid content){
        PresentationSource.AddSourceChangedHandler(content,delegate(object sender,SourceChangedEventArgs e){
            var source=e.NewSource as System.Windows.Interop.HwndSource;
            if(source!=null&&source.CompositionTarget!=null)source.CompositionTarget.BackgroundColor=Clear;
        });
        return new Forms.Integration.ElementHost{Dock=Forms.DockStyle.Fill,BackColor=Back,BackColorTransparent=false,Child=content};
    }
}

// Keep Form ownership (modal lifetime, taskbar, hotkey routing) and use the
// same embedded WPF theme for every step, even on a tray-only launch.
class FlowDialog : Forms.Form {
    static Brush Swatch(string hex){
        var b=(SolidColorBrush)new BrushConverter().ConvertFromString(hex);b.Freeze();return b;
    }
    protected static readonly Brush Bright=Swatch("#F5F5FA"),Muted=Swatch("#B2BBD0"),Violet=Swatch("#BAACFF"),
        Mint=Swatch("#63E6BB"),Gold=Swatch("#FFD397"),Rose=Swatch("#FFADB9"),Surface=Swatch("#171B26"),
        Line=Swatch("#2A3041"),Night=Swatch("#0C0E14");
    internal readonly Grid Root=new Grid{UseLayoutRounding=true,Background=Night};
    protected readonly StackPanel Body=new StackPanel();
    protected readonly WrapPanel Footer=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
    protected readonly WrapPanel Secondary=new WrapPanel();
    protected readonly ScrollViewer Viewport=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Focusable=false};
    protected virtual bool CanDismiss {get{return true;}}
    protected FlowDialog(string title,string subtitle,int width=780,int height=650){
        Text=title+"  ·  FrameDeck";ShowInTaskbar=false;StartPosition=Forms.FormStartPosition.CenterParent;
        AutoScaleMode=Forms.AutoScaleMode.None;BackColor=StudioSurface.Back;
        var area=Forms.Screen.FromPoint(Forms.Cursor.Position).WorkingArea;
        double dpi;
        using(var dc=System.Drawing.Graphics.FromHwnd(IntPtr.Zero))dpi=dc.DpiX/96.0;
        int minWidth=Math.Min(700,width),minHeight=Math.Min(420,height);
        double scale=Math.Min(1,Math.Min((area.Width-40)/(minWidth*dpi),(area.Height-65)/(minHeight*dpi)));
        scale=Math.Max(.35,scale);
        MinimumSize=SizeFromClientSize(new System.Drawing.Size((int)(minWidth*scale*dpi),(int)(minHeight*scale*dpi)));
        ClientSize=new System.Drawing.Size(Math.Min(area.Width-40,(int)(width*dpi)),Math.Min(area.Height-65,(int)(height*dpi)));
        if(scale<1)Root.LayoutTransform=new ScaleTransform(scale,scale);
        using(var stream=typeof(Deck).Assembly.GetManifestResourceStream("Studio.xaml")){
            var theme=(Grid)W.Markup.XamlReader.Load(stream);
            Root.Resources.MergedDictionaries.Add(theme.Resources);
        }
        TextOptions.SetTextFormattingMode(Root,TextFormattingMode.Display);
        Root.SetValue(TextBlock.FontFamilyProperty,new System.Windows.Media.FontFamily("Segoe UI"));
        Root.SetValue(TextBlock.FontSizeProperty,14.0);
        Root.SetValue(TextBlock.ForegroundProperty,Bright);
        Root.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        Root.RowDefinitions.Add(new RowDefinition());
        Root.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        var top=Add(Root,new StackPanel{Margin=new Thickness(24,18,24,16)});
        Add(top,TextLine(title,24,Bright,true));
        if(!String.IsNullOrWhiteSpace(subtitle)){
            Space(top,4);
            var subtitleText=Add(top,TextLine(subtitle,14,Violet,true));
            subtitleText.MaxHeight=40;subtitleText.TextTrimming=TextTrimming.CharacterEllipsis;subtitleText.ToolTip=subtitle;
        }
        Viewport.Content=Body;Body.Margin=new Thickness(24,1,24,6);Add(Root,Viewport);Grid.SetRow(Viewport,1);
        var actions=Pair(Secondary,Footer);
        var bottom=Add(Root,new Border{Background=Swatch("#11151E"),BorderBrush=Line,BorderThickness=new Thickness(0,1,0,0),
            Padding=new Thickness(16,10,22,10),Child=actions});
        Grid.SetRow(bottom,2);
        Root.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
            if(e.Key==Key.Escape){e.Handled=true;if(CanDismiss)Close();}
        };
        var host=StudioSurface.Create(Root);
        Controls.Add(host);
        HandleCreated+=delegate{try{int flag=1;DarkWindow(Handle,20,ref flag,4);}catch{}};
    }
    [System.Runtime.InteropServices.DllImport("dwmapi.dll",EntryPoint="DwmSetWindowAttribute")]
    static extern int DarkWindow(IntPtr hwnd,int flag,ref int value,int len);
    protected override bool ProcessCmdKey(ref Forms.Message msg,Forms.Keys keyData){
        if(keyData!=Forms.Keys.Escape)return base.ProcessCmdKey(ref msg,keyData);
        if(CanDismiss)Close();return true;
    }
    protected static T Add<T>(Panel parent,T element) where T:UIElement{parent.Children.Add(element);return element;}
    protected static TextBlock TextLine(string text,double size=14,Brush color=null,bool bold=false){
        return new TextBlock{Text=text??"",FontSize=size,Foreground=color??Bright,TextWrapping=TextWrapping.Wrap,
            VerticalAlignment=VerticalAlignment.Center,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal};
    }
    protected static void Space(Panel parent,int height=10){Add(parent,new Border{Height=height});}
    protected StackPanel Card(string heading=null){
        var inner=new StackPanel();
        Add(Body,new Border{CornerRadius=new CornerRadius(13),BorderBrush=Line,Background=Surface,BorderThickness=new Thickness(1),
            Padding=new Thickness(18,15,18,15),Margin=new Thickness(0,0,0,12),Child=inner});
        if(!String.IsNullOrEmpty(heading)){Add(inner,TextLine(heading,16,Bright,true));Space(inner,9);}
        return inner;
    }
    protected static Grid Pair(UIElement left,UIElement right){
        var grid=new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());grid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        Add(grid,left);Add(grid,right);Grid.SetColumn(right,1);return grid;
    }
    protected Button ActionButton(Panel parent,string label,Action action,bool primary=false){
        var b=Add(parent,new Button{Content=label,Margin=new Thickness(6,3,0,3),Padding=new Thickness(14,9,14,9),MinHeight=38});
        if(primary){b.Background=Violet;b.Foreground=Night;}
        b.Click+=delegate{
            try{action();}
            catch(Exception ex){if(!IsDisposed)Notice(this,"Action stopped",ex.Message);}
        };
        return b;
    }
    protected static CheckBox Choice(Panel parent,string label,bool on){
        var check=Add(parent,new CheckBox{IsChecked=on,Content=TextLine(label,14,Bright,true),Cursor=System.Windows.Input.Cursors.Hand,
            Margin=new Thickness(0,5,0,5)});
        AutomationProperties.SetName(check,label);
        return check;
    }
    protected static TextBox Number(Panel parent,int value,string accessibleName){
        var box=Add(parent,new TextBox{Text=value.ToString(),FontSize=17,FontWeight=FontWeights.SemiBold,TextAlignment=TextAlignment.Center,
            Width=90,Height=38,VerticalContentAlignment=VerticalAlignment.Center,MaxLength=3,Background=Night,Foreground=Bright,
            CaretBrush=Bright,BorderBrush=Line,BorderThickness=new Thickness(1),Margin=new Thickness(8,0,0,0)});
        AutomationProperties.SetName(box,accessibleName);
        box.GotKeyboardFocus+=delegate{box.SelectAll();};
        box.ToolTip="Enter a whole number from 30 to 600 FPS.";
        return box;
    }
    internal static bool TargetValid(string value,out int result){
        return Int32.TryParse(value,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out result)&&result>=30&&result<=600;
    }
    protected static int ReadTarget(TextBox input){
        int result;if(TargetValid(input.Text,out result))return result;
        input.Focus();input.SelectAll();throw new IOException("Enter a target between 30 and 600 FPS.");
    }
    internal static bool Confirm(Forms.Form owner,string title,string body,string accept){
        return Request(owner,title,body,accept,null)==Forms.DialogResult.OK;
    }
    internal static void Notice(Forms.Form owner,string title,string body){Request(owner,title,body,null,null);}
    internal static Forms.DialogResult Request(Forms.Form owner,string title,string body,string accept,string alternate){
        int height=Math.Min(570,300+Math.Max(0,(body??"").Length/68-2)*20+((body??"").Count(c=>c=='\n')*13));
        using(var panel=new FlowDialog(title,null,620,height)){
            var copy=panel.Card();
            Add(copy,TextLine(body,14,Bright));
            if(alternate!=null)panel.ActionButton(panel.Secondary,alternate,()=>panel.DialogResult=Forms.DialogResult.No);
            var safe=panel.ActionButton(panel.Footer,accept==null?"Done":"Cancel",()=>panel.DialogResult=Forms.DialogResult.Cancel,accept==null);
            if(accept!=null)panel.ActionButton(panel.Footer,accept,()=>panel.DialogResult=Forms.DialogResult.OK,true);
            panel.Shown+=delegate{safe.Focus();};
            return panel.ShowDialog(owner);
        }
    }
}
sealed class RendererReviewDialog:FlowDialog {
    readonly RendererReceipt proof;
    readonly string description;
    readonly TextBlock state,detail;
    readonly Button confirm,cancel;
    System.ComponentModel.BackgroundWorker pending;
    Exception failure;
    bool ready,cancelRequested;
    internal RendererReviewDialog(RendererReceipt receipt,string title,string body,string accept,string context=null)
        :base(title,context??"Check the game executable before changing the scaling profile",640,535){
        proof=receipt;description=body;
        var card=Card();
        state=Add(card,TextLine("Checking executable…",16,Violet,true));
        Space(card,10);
        detail=Add(card,TextLine("No changes yet. You can cancel this check.",14,Bright));
        cancel=ActionButton(Footer,"Cancel",Close);
        confirm=ActionButton(Footer,accept,()=>Start(true),true);
        confirm.IsEnabled=false;
        Shown+=delegate{cancel.Focus();BeginPreview();};
        FormClosing+=delegate(object sender,Forms.FormClosingEventArgs args){
            if(pending==null)return;
            args.Cancel=true;CancelCheck();
        };
    }
    internal void CancelCheck(){
        if(pending==null)return;
        // BackgroundWorker can reset CancellationPending before it posts completion.
        // A dismissal still wins when the reader has already handed over its handle.
        cancelRequested=true;
        pending.CancelAsync();
        cancel.IsEnabled=false;
        state.Text="Cancelling check…";
    }
    internal void BeginPreview(){Start(false);}
    internal bool Checking {get{return pending!=null;}}
    internal bool Approved(Forms.Form owner){
        var result=ShowDialog(owner);
        if(failure!=null)throw failure;
        return result==Forms.DialogResult.OK&&proof.Held;
    }
    void Start(bool approve){
        if(cancelRequested||pending!=null||approve!=ready)return;
        confirm.IsEnabled=false;
        string label=approve?"Checking again before saving":"Checking executable";
        state.Text=label+"…";
        var worker=pending=new System.ComponentModel.BackgroundWorker{WorkerReportsProgress=true,WorkerSupportsCancellation=true};
        worker.DoWork+=delegate{
            int last=-1;
            proof.Read(approve,percent=>{
                if(worker.CancellationPending)throw new OperationCanceledException();
                if(last!=percent){last=percent;worker.ReportProgress(percent);}
            });
        };
        worker.ProgressChanged+=delegate(object sender,System.ComponentModel.ProgressChangedEventArgs args){
            if(pending==worker&&!worker.CancellationPending)state.Text=label+" · "+args.ProgressPercentage+"%";
        };
        worker.RunWorkerCompleted+=delegate(object sender,System.ComponentModel.RunWorkerCompletedEventArgs args){
            bool aborted=cancelRequested||worker.CancellationPending||args.Cancelled||args.Error is OperationCanceledException;
            pending=null;worker.Dispose();
            if(args.Error!=null&&!(args.Error is OperationCanceledException))failure=args.Error;
            if(aborted||failure!=null){proof.Dispose();DialogResult=Forms.DialogResult.Cancel;return;}
            if(approve){DialogResult=Forms.DialogResult.OK;return;}
            ready=true;
            state.Text="Review changes";
            detail.Text=description+"\n\nFrameDeck will recheck the executable before saving. If it changes, reopen this review.";
            confirm.IsEnabled=true;
            Viewport.ScrollToTop();
        };
        try{worker.RunWorkerAsync();}
        catch{pending=null;worker.Dispose();throw;}
    }
}

sealed class LibrarySetup:FlowDialog {
    readonly System.Collections.Generic.Dictionary<string,CheckBox> volumes=
        new System.Collections.Generic.Dictionary<string,CheckBox>(StringComparer.OrdinalIgnoreCase);
    readonly CheckBox keep,auto,other;
    readonly Button scan;
    readonly TextBlock summary;
    internal bool Remember {get{return keep.IsChecked==true;}}
    internal bool Automatic {get{return auto.IsChecked==true;}}
    internal bool Browse {get{return other.IsEnabled&&other.IsChecked==true;}}
    internal string[] Selected {get{return volumes.Where(pair=>pair.Value.IsChecked==true).Select(pair=>pair.Key).ToArray();}}
    internal LibrarySetup(string[] found,string[] selected,bool wasAuto,bool limited,bool watching,bool browse)
        :base("Manage libraries","Choose where to find games and what happens after discovery",760,675){
        var disks=Card("Local drives");
        var row=Add(disks,new WrapPanel());
        foreach(string root in found){
            var tile=Add(row,new StackPanel{Width=125,Margin=new Thickness(0,0,6,5)});
            var option=Choice(tile,root,selected.Contains(root,StringComparer.OrdinalIgnoreCase));
            volumes.Add(root,option);option.Checked+=Changed;option.Unchecked+=Changed;
        }
        Add(disks,TextLine("Leave out drives with disk errors. Steam may still show cached titles on excluded drives. Network shares are skipped.",13,Muted));
        Space(disks,8);
        keep=Choice(disks,"Save drive choices on this PC (off keeps previous choices)",true);
        var games=Card("Game discovery");
        other=Choice(games,watching?"Other launchers are included in Game watch":"Include other launchers for this session",watching||browse);
        other.IsEnabled=!watching;
        Add(games,TextLine(watching?"To change ongoing discovery, go to Settings → General.":"Browse supported stores and local games without enabling background monitoring.",13,Muted));
        Space(games);
        auto=Choice(games,"Automatically set up graphics on eligible games",wasAuto);
        auto.IsEnabled=wasAuto||!Hardware.Current.Uncertain;
        Add(games,TextLine(limited?"An earlier setup is enabled. Upgrade it in Settings.":Hardware.Current.Uncertain?Hardware.Current.Guide(null):
            Hardware.Current.Legacy?"May install third-party Encore files or create external scaling profiles. Library-only games stay out of automation.":
            "Only external profiles are eligible. Game files stay unchanged.",13,Muted));
        summary=Add(Body,TextLine("",14,Violet,true));
        ActionButton(Footer,"Cancel",Close);
        scan=ActionButton(Footer,"Scan selected",()=>{if(Selected.Length!=0)DialogResult=Forms.DialogResult.OK;},true);
        other.Checked+=Changed;other.Unchecked+=Changed;auto.Checked+=Changed;auto.Unchecked+=Changed;
        Changed(null,null);
    }
    void Changed(object sender,RoutedEventArgs e){
        int n=Selected.Length;
        scan.IsEnabled=n>0;
        summary.Text=n==0?"Select at least one drive.":n+(n==1?" drive":" drives")+
            (other.IsChecked==true?"   ·   Steam and other launchers":"   ·   Standard library scan")+
            (Automatic?"   ·   Auto setup on":"   ·   Auto setup off");
    }
}
