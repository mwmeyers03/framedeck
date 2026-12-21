using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

// A watched cold start can accept input before constructing ElementHost.
// This surface owns no paths, commands or installation decisions. Only
// current offers from the same scan can enter the normal verification path.
partial class Deck {
    FirstPlay firstPlay;
    double windowScale;
    void BeginFirstPlay(){
        windowScale=ConfigureWindow();
        page=PlayPage;
        firstPlay=new FirstPlay(this,startupCatalog.Progress);
        Controls.Add(firstPlay);
        ActiveControl=firstPlay.Query;
    }
    void FinishFirstPlay(){
        var first=firstPlay;
        if(first==null)return;
        bool focus=first.ContainsFocus;
        int at=first.Query.SelectionStart,length=first.Query.SelectionLength;
        homeQuery=first.Query.Text;
        firstPlay=null;
        InitializeStudio();
        BusyState(true);
        Controls.Remove(first);first.Dispose();
        if(focus&&homeSearch!=null&&Visible&&Form.ActiveForm==this){
            homeSearch.Focus();homeSearch.Select(Math.Min(at,homeQuery.Length),length);
        }
    }
    sealed class FirstPlay : Panel {
        static GraphicsPath Round(Rectangle box,int radius){
            var path=new GraphicsPath();
            int d=radius*2;
            path.AddArc(box.X,box.Y,d,d,180,90);
            path.AddArc(box.Right-d,box.Y,d,d,270,90);
            path.AddArc(box.Right-d,box.Bottom-d,d,d,0,90);
            path.AddArc(box.X,box.Bottom-d,d,d,90,90);
            path.CloseFigure();return path;
        }
        sealed class OfferButton : Button {
            bool hot;
            protected override void OnMouseEnter(EventArgs e){hot=true;Invalidate();base.OnMouseEnter(e);}
            protected override void OnMouseLeave(EventArgs e){hot=false;Invalidate();base.OnMouseLeave(e);}
            protected override void OnPaint(PaintEventArgs e){
                if(Width<32||Height<32)return;
                var g=e.Graphics;
                g.Clear(StudioSurface.Back);g.SmoothingMode=SmoothingMode.AntiAlias;
                using(var outline=Round(new Rectangle(1,1,Width-3,Height-3),12))
                using(var fill=new LinearGradientBrush(ClientRectangle,hot?Color.FromArgb(57,53,87):Color.FromArgb(37,36,58),panel,16))
                using(var edge=new Pen(Focused?Color.White:hot?accent:Color.FromArgb(55,57,80),Focused?2:1)){
                    g.FillPath(fill,outline);g.DrawPath(edge,outline);
                }
                var flags=TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|
                    TextFormatFlags.NoPrefix|TextFormatFlags.EndEllipsis;
                TextRenderer.DrawText(g,Text,Font,new Rectangle(15,5,Width-30,Height/2),Color.White,flags);
                TextRenderer.DrawText(g,"▶   Check & play",Parent.Font,new Rectangle(15,Height/2-3,Width-30,Height/2-4),accent,flags);
            }
        }
        readonly Deck owner;
        readonly ScanRun scan;
        readonly Timer tick=new Timer{Interval=32};
        readonly Button[] buttons=new Button[6];
        readonly Button cancel=new Button();
        readonly Label activity=new Label(),hint=new Label(),title=new Label(),brand=new Label();
        internal readonly TextBox Query=new TextBox();
        readonly Panel field=new Panel();
        readonly Font heading=new Font("Segoe UI",21,FontStyle.Bold);
        readonly Font medium=new Font("Segoe UI",12);
        static readonly Color accent=Color.FromArgb(184,177,255),panel=Color.FromArgb(27,29,44);
        readonly System.Diagnostics.Stopwatch quiet=System.Diagnostics.Stopwatch.StartNew();
        readonly System.Diagnostics.Stopwatch age=System.Diagnostics.Stopwatch.StartNew();
        ScanRun.StartTitle[] offered;
        string[] names,cache;
        bool ready,started;
        string message;
        internal int Count {get{return buttons.Count(b=>b.Enabled);}}
        Action begin;
        internal FirstPlay(Deck deck,ScanRun source){
            owner=deck;scan=source;
            Dock=DockStyle.Fill;BackColor=StudioSurface.Back;ForeColor=Color.White;
            DoubleBuffered=true;AccessibleName="Play during startup";
            SuspendLayout();
            Query.BorderStyle=BorderStyle.None;Query.Font=medium;Query.MaxLength=100;
            Query.ForeColor=Color.White;Query.BackColor=field.BackColor=panel;
            Query.AccessibleName="Search games as the library loads";
            field.Controls.Add(Query);Controls.Add(field);
            Query.TextChanged+=delegate{quiet.Restart();UpdateOffers(true);};
            Query.KeyDown+=delegate(object o,KeyEventArgs e){
                if(e.KeyCode==Keys.Down||e.KeyCode==Keys.Enter){
                    e.SuppressKeyPress=true;
                    if(buttons[0].Enabled)buttons[0].Focus();
                }else if(e.KeyCode==Keys.Escape){Query.Clear();e.SuppressKeyPress=true;}
            };
            for(int n=0;n<buttons.Length;n++){
                var button=buttons[n]=new OfferButton{FlatStyle=FlatStyle.Flat,BackColor=panel,Font=medium,
                    Cursor=Cursors.Hand,Visible=false,Enabled=false,UseMnemonic=false,TextAlign=ContentAlignment.MiddleLeft,
                    Padding=new Padding(14,0,8,0),AutoEllipsis=true,TabIndex=n+1};
                button.FlatAppearance.BorderColor=Color.FromArgb(55,57,80);
                button.FlatAppearance.MouseOverBackColor=Color.FromArgb(52,48,82);
                button.GotFocus+=delegate{button.FlatAppearance.BorderColor=accent;quiet.Restart();};
                button.LostFocus+=delegate{button.FlatAppearance.BorderColor=Color.FromArgb(55,57,80);};
                button.Click+=delegate{Choose(button);};
                Controls.Add(button);
            }
            cancel.Text="Cancel check";cancel.AutoSize=true;cancel.FlatStyle=FlatStyle.Flat;
            cancel.Visible=false;cancel.Click+=delegate{owner.CancelLaunch();};Controls.Add(cancel);
            foreach(var label in new[]{title,brand,activity,hint}){
                label.UseMnemonic=false;label.AutoEllipsis=true;label.ForeColor=Dim;
                label.TextAlign=ContentAlignment.MiddleLeft;Controls.Add(label);
            }
            title.Font=heading;title.ForeColor=Color.White;title.Text="Play    /    Find a game";
            brand.Text="FrameDeck    /    v"+ProductRelease;brand.ForeColor=accent;
            hint.Text="Search games     ·     Ctrl+F to focus     ·     ↓ to select";
            Query.Enter+=delegate{Invalidate();};Query.Leave+=delegate{Invalidate();};
            tick.Tick+=delegate{Advance();};
            ResumeLayout(false);
        }
        internal void Start(Action startup){
            begin=startup;tick.Start();Advance();
        }
        internal void Advance(){
            if(owner.IsDisposed||owner.Disposing||owner.firstPlay!=this){tick.Stop();return;}
            if(!started&&owner.startupCatalog!=null&&owner.startupCatalog.AdapterComplete){
                started=true;
                owner.startupCatalog.AdapterReady();
                owner.UpdateAuto();
                begin();
                if(owner.busy&&!owner.checkingLaunch)message=null;
                if(owner.firstPlay!=this)return;
            }
            UpdateOffers(false);
            if(!started||owner.checkingLaunch||MouseButtons!=MouseButtons.None)return;
            // Keep keyboard and pointer input on one target. Normal Play
            // takes over promptly once the scan closes or input settles.
            if(owner.busy&&!owner.diskStopped&&
                (age.ElapsedMilliseconds<650||quiet.ElapsedMilliseconds<300||buttons.Any(b=>b.Focused)))return;
            owner.FinishFirstPlay();
        }
        internal void Checking(bool checking){
            cancel.Visible=checking;Query.Enabled=!checking;
            if(checking)cancel.Focus();
            UpdateOffers(true);
            if(!checking&&Form.ActiveForm==owner)Query.Focus();
        }
        internal void Notice(string value){
            message=String.IsNullOrEmpty(value)?null:value;
            activity.Text=message??"";
        }
        internal void UpdateOffers(bool force){
            var status=scan.Read();
            bool enabled=owner.busy&&!owner.checkingLaunch&&!owner.diskStopped&&owner.activeScan==scan;
            if(message==null)
                activity.Text=status.Stage+"    ·    "+status.Elapsed+(status.Total>0?"    ·    "+status.Done+" / "+status.Total:"");
            if(!force&&names==status.Names&&cache==status.Cached&&offered==status.Choices&&ready==enabled)return;
            var prior=offered;
            names=status.Names;cache=status.Cached;offered=status.Choices;ready=enabled;
            if(prior!=offered&&buttons.Any(b=>b.Focused))Query.Focus();
            var terms=new Terms(Query.Text);
            var titles=names.Length>0?names:cache;
            var found=terms.Raw.Length==0?titles:titles.Where(n=>new SearchKey(n).Matches(terms)).ToArray();
            var rows=enabled&&offered!=null&&names.Length>0?EarlyChoices(offered,found,terms,owner.shelf):new ScanRun.StartTitle[0];
            if(buttons.Any(b=>b.Capture))foreach(var b in buttons)b.Capture=false;
            for(int i=0;i<buttons.Length;i++){
                var b=buttons[i];
                var pick=i<rows.Length?rows[i]:null;
                b.Tag=pick;
                if(pick!=null){
                    b.Text=pick.Name;
                    b.AccessibleName="Check and play "+pick.Name+" through Steam";
                }
                b.Enabled=b.Visible=pick!=null;
            }
            if(owner.checkingLaunch){hint.Text="Rechecking this installation and its settings. Esc cancels.";return;}
            hint.Text=rows.Length>0?"Steam    /    Check & play     ·     ↓ selects a result     ·     More stores are loading":
                found.Length>0?(names.Length==0?"Cached names only    /    Waiting for a fresh check":"Checking titles")+"    ·    "+String.Join("   /   ",found.Take(3)):
                Query.Text.Length==0?"Search games now    ·    Checking the library":"No matches yet    ·    Other stores may still be loading";
        }
        internal void Choose(Button b){
            var pick=b.Tag as ScanRun.StartTitle;
            if(owner.firstPlay!=this||!b.Enabled||pick==null||owner.activeScan!=scan||scan.Read().Choices!=offered||
                !offered.Contains(pick)||!buttons.Contains(b))return;
            owner.StartSelected(scan,pick);
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys key){
            if(key==Keys.Escape&&owner.checkingLaunch){owner.CancelLaunch();return true;}
            if(key==(Keys.Control|Keys.F)||key==Keys.Escape){
                Query.Focus();Query.SelectAll();if(key==Keys.Escape)Query.Clear();return true;
            }
            return base.ProcessCmdKey(ref msg,key);
        }
        protected override void OnResize(EventArgs e){
            base.OnResize(e);
            if(buttons==null||buttons[5]==null)return;
            float scale=Math.Max(.75f,medium.GetHeight()/18f);
            int unit=(int)Math.Min(36*scale,Math.Max(20,Height/18)),left=Math.Max(24,(Width-Math.Min(Width-90,(int)(980*scale)))/2);
            int width=Math.Max(100,Width-2*left),y=unit;
            brand.SetBounds(left,y,width,unit);y+=unit;
            title.SetBounds(left,y,width,unit*2);y+=unit*2+10;
            field.SetBounds(left+12,y,width-24,unit*2-10);
            Query.SetBounds(12,(field.Height-Query.PreferredHeight)/2,width-24,Query.PreferredHeight);
            y+=unit*2+12;
            hint.SetBounds(left,y,width,unit+6);y+=unit+16;
            int col=(width-24)/3;
            for(int i=0;i<buttons.Length;i++)
                buttons[i].SetBounds(left+i%3*(col+12),y+i/3*(unit*3+12),col,unit*3);
            y+=unit*6+24;
            activity.SetBounds(left,y,width-148,unit+12);cancel.Location=new Point(left+width-135,y);
        }
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);
            if(field.Width<24||field.Height<10)return;
            e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            using(var path=Round(new Rectangle(field.Left-12,field.Top-2,field.Width+24,field.Height+4),11))
            using(var fill=new SolidBrush(panel))
            using(var p=new Pen(Query.Focused?accent:Dim,1)){
                e.Graphics.FillPath(fill,path);e.Graphics.DrawPath(p,path);
            }
        }
        protected override void Dispose(bool disposing){
            if(disposing){tick.Dispose();heading.Dispose();medium.Dispose();}
            base.Dispose(disposing);
        }
    }
    static ScanRun.StartTitle[] EarlyChoices(ScanRun.StartTitle[] choices,System.Collections.Generic.IEnumerable<string> names,Terms terms,PlayShelf shelf){
        var matching=new System.Collections.Generic.HashSet<string>(names,StringComparer.Ordinal);
        return choices.Where(p=>matching.Contains(p.Name))
            .OrderByDescending(p=>terms.Exact(p.Name)).ThenByDescending(p=>shelf!=null&&shelf.Pinned(p.Key))
            .ThenByDescending(p=>shelf==null?0:shelf.Last(p.Key)).Take(6).ToArray();
    }
}
