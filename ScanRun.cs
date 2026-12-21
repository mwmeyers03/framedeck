using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Input;

// The UI receives copied titles and immutable manifest identifiers. A game,
// renderer or launch command never crosses over from an unfinished scan.
sealed partial class ScanRun {
    readonly Stopwatch clock=Stopwatch.StartNew();
    readonly object gate=new object();
    readonly List<string> splits=new List<string>();
    // Work time overlaps across readers and stages. Never record a title,
    // file name, path, launch command or individual profile here.
    internal sealed class Work {
        long totalTicks,slowest;
        int count;
        internal void Record(long since){
            long ticks=Stopwatch.GetTimestamp()-since;
            lock(this){totalTicks+=ticks;slowest=Math.Max(slowest,ticks);count++;}
        }
        internal string Line(string label){
            lock(this)return count==0?"":"\n"+label+"  "+count+(count==1?" check, ":" checks, ")+Ms(totalTicks)+" ms total, "+Ms(slowest)+" ms longest";
        }
    }
    internal readonly Work Manifests=new Work(),Metadata=new Work();
    internal readonly Work Folders=new Work(),Profiles=new Work(),Snapshots=new Work(),Handoff=new Work(),Readers=new Work(),AdapterWait=new Work();
    internal readonly Work StoreFolders=new Work(),StoreProfiles=new Work();
    internal void LauncherBatch(int count){
        lock(gate){done=0;total=count;}
    }
    static long Ms(long ticks){return ticks*1000/Stopwatch.Frequency;}
    string join="";
    internal void ParallelRead(long indexes,long afterCatalog){
        join="\nLauncher indexes  "+Ms(indexes)+" ms. Wait after catalog  "+Ms(Math.Max(0,afterCatalog))+" ms.";
    }
    string Breakdown(){
        var work=Manifests.Line("Manifest batches")+Metadata.Line("Steam metadata")+
            AdapterWait.Line("Adapter wait")+Folders.Line("Folders")+Readers.Line("Reader setup")+
            Profiles.Line("Profiles")+Handoff.Line("Queue handoff")+StoreFolders.Line("Launcher folders")+StoreProfiles.Line("Launcher profiles")+Snapshots.Line("Setup snapshots");
        return join+(work==""?"":"\n\nWorker time overlaps. Do not add these times."+work);
    }
    long start;
    string stage="Reading library indexes";
    int done,total;
    string[] names=new string[0];
    bool previous;
    internal string Summary,Details;
    internal bool Failed,Partial;
    // Only roots already checked by discovery contribute evidence. A tray
    // scan can finish without checking every configured volume.
    bool? unavailable;
    internal void ObservedRoot(bool accessible){
        if(!accessible)unavailable=true;
        else if(!unavailable.HasValue)unavailable=false;
    }
    internal sealed class Status {
        internal string Stage,Elapsed;
        internal int Done,Total;
        internal bool Previous;
        internal string[] Names,Cached;
        internal StartTitle[] Choices;
    }
    internal Status Read(){
        lock(gate)return new Status{Stage=stage,Elapsed=clock.Elapsed.TotalSeconds.ToString("0.0")+" s",Done=done,Total=total,Names=names,Cached=cached,Previous=previous,Choices=choices};
    }
    // Rescans can show a name-only copy immediately. It never carries a
    // game object, route, saved choice or previous launch command.
    internal void Preview(IEnumerable<Game> library,bool stale){
        var copy=library.Where(SetupResult.Include).Select(g=>g.Name).Where(n=>!String.IsNullOrWhiteSpace(n))
            .OrderBy(n=>n,StringComparer.CurrentCultureIgnoreCase).ToArray();
        lock(gate){
            if(stage!="Reading library indexes"||copy.Length==0)return;
            names=copy;previous=stale;
        }
    }
    internal void Stage(string label,List<Game> games=null,bool counted=true){
        var titles=games==null?null:games.Where(SetupResult.Include).Select(g=>g.Name).Where(n=>!String.IsNullOrWhiteSpace(n))
            .OrderBy(n=>n,StringComparer.CurrentCultureIgnoreCase).ToArray();
        lock(gate){
            long now=clock.ElapsedMilliseconds;
            splits.Add(stage+"    "+(now-start)+" ms");
            start=now;stage=label;done=0;total=games==null||!counted?0:games.Count;
            // Keep keyboard focus and avoid rebuilding sixteen buttons on
            // every stage. A stale preview always retires, even on equality.
            if(titles!=null&&(previous||!names.SequenceEqual(titles))){names=titles;previous=false;}
        }
    }
    internal void Advance(){lock(gate)done++;}
    long finishedAt;
    bool callbackRecorded;
    internal void PlayCallback(long entered,long now){
        if(Failed||callbackRecorded||finishedAt==0||now<finishedAt)return;
        callbackRecorded=true;
        Details+="\n\nScan end to Play UI callback    "+Ms(now-finishedAt)+" ms";
        if(entered>0&&entered<=finishedAt)
            Details+="\nApp entry to Play UI callback    "+Ms(now-entered)+" ms";
        Details+="\nIncludes queued UI work. Display time and artwork loading are not measured.";
    }
    static string Examples(IEnumerable<Game> rows,string label){
        var names=rows.Select(g=>g.Name).Where(n=>!String.IsNullOrWhiteSpace(n)&&
            n.IndexOfAny(new[]{'\\','/'})<0&&!n.Any(Char.IsControl)).Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(4).ToArray();
        if(names.Length==0)return "";
        return label+String.Join(", ",names.Take(3).Select(n=>n.Length<=48?n:n.Substring(0,47)+"…"))+
            (names.Length>3?" and more":"")+"\n";
    }
    internal void DescribePartial(List<Game> games){
        if(games==null||Failed)return;
        Details=Examples(games.Where(g=>g.Incomplete),"Incomplete · ")+
            Examples(games.Where(g=>g.Deferred),"Outside this scan · ")+Details;
    }
    internal void Finish(Exception error,List<string> notes,int incomplete=0,int deferred=0){
        finishedAt=Stopwatch.GetTimestamp();
        clock.Stop();Stage("Finished");
        Failed=error!=null;
        bool gaps=incomplete>0||deferred>0;
        string state=DiagnosticRules.Inventory.Resolve(deferred>0,false,gaps,unavailable,!Failed);
        bool drive=state=="OFFLINE";
        Partial=!Failed&&(gaps||notes.Count>0||drive);
        string label=Failed?"Scan stopped":drive?"Drive unavailable":state=="PARTIAL"||incomplete>0?"Partial scan":
            deferred>0?"Cached entries":notes.Count>0?"Scan notes":"Scan report";
        Summary=label+"  ·  "+Read().Elapsed;
        string advice=Failed?"Scan stopped. Verify the library before using earlier results.\n":
            drive?"A selected drive could not be read. Check the connection and access, then rescan with F5.\n":"";
        Details=advice+(!Failed&&incomplete>0?incomplete+" incomplete. Check folder access and rescan with F5.\n":"")+
            (!Failed&&deferred>0?deferred+(deferred==1?" cached entry":" cached entries")+" outside this scan. Review Manage libraries.\n":"")+
            String.Join("\n",splits)+Breakdown()+(Failed?"\n\n"+error.Message:notes.Count>0?"\n\n"+String.Join("\n",notes):
            Partial?"":"\n\nNo scan warnings.")+
            "\n\nElapsed time covers the library scan, before rendering results. Counts during inspection include utility entries.";
    }
}

partial class Deck {
    ScanRun activeScan,lastScan;
    DispatcherTimer scanTick;
    Action paintScan;

    void StartProgress(ScanRun run){
        activeScan=run;
        scanTick=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(view==null?125:40)};
        var timer=scanTick;
        timer.Tick+=delegate{
            if(IsDisposed||Disposing||activeScan!=run){timer.Stop();return;}
            if(activeScan==run&&paintScan!=null&&page==PlayPage){
                paintScan();
                if(run.Read().Names.Length!=0)timer.Interval=TimeSpan.FromMilliseconds(125);
            }
        };
        scanTick.Start();
    }
    void EndProgress(ScanRun run,Exception error,List<string> notes){
        if(run!=activeScan)return;
        scanTick.Stop();scanTick=null;paintScan=null;
        run.Finish(error,notes,games.Count(g=>g.Incomplete),games.Count(g=>g.Deferred));lastScan=run;activeScan=null;
        if(error==null)run.DescribePartial(games);
    }
    Button ScanReport(){
        var scan=lastScan;
        var b=Btn(scan.Summary,"\uE9D9",()=>FlowDialog.Notice(this,scan.Summary,scan.Details),false,true,"View scan stages and warnings");
        b.Foreground=scan.Failed||scan.Partial?Amber:Muted;
        AutomationProperties.SetName(b,scan.Summary);
        b.ToolTip=scan.Summary+"   ·   View stages and warnings";
        return b;
    }
    void DrawScan(ScanRun run){
        var content=Stack();
        Put(globalBody,Box(content,13,Surface,12));
        var elapsed=Txt("",16,Purple,true);
        Put(content,Pair(Txt("Play    /    Updating library",15,White,true),elapsed));Gap(content,7);
        var title=Put(content,Txt("",18,White,true));Gap(content,8);
        var bar=Put(content,new ProgressBar{Minimum=0,Maximum=1,Height=4,BorderThickness=new Thickness(0),Background=LineColor,Foreground=Purple});
        AutomationProperties.SetName(bar,"Current scan stage");
        Gap(content,8);
        var info=Put(content,Txt("Search while the library loads. Setup stays locked during checks.",14,White));
        Gap(globalBody,16);
        var searchBox=Put(globalBody,new Grid());
        var field=homeSearch=Put(searchBox,new TextBox{Text=homeQuery,Background=Dark,Foreground=White,CaretBrush=White,
            BorderBrush=LineColor,Padding=new Thickness(40,10,40,10),FontSize=16,MaxLength=100});
        field.Style=(Style)view.Resources["PlaySearch"];field.Background=Surface;
        var glass=Put(searchBox,Glyph("\uE721",16,Muted));
        glass.Margin=new Thickness(14,0,0,0);glass.HorizontalAlignment=HorizontalAlignment.Left;glass.IsHitTestVisible=false;
        var placeholder=Put(searchBox,Txt("Find a game as it loads     ·     Ctrl F",15,Muted));
        placeholder.Margin=new Thickness(42,0,0,0);placeholder.IsHitTestVisible=false;
        var clear=Put(searchBox,Btn("","\uE711",()=>{
            if(activeScan==run&&field==homeSearch&&!checkingLaunch){field.Clear();field.Focus();}
        },false,true,"Clear startup search"));
        clear.HorizontalAlignment=HorizontalAlignment.Right;clear.Margin=new Thickness(0,0,5,0);
        AutomationProperties.SetName(field,"Search incoming titles");
        var hint=Put(globalBody,Txt("",13,Muted));hint.Margin=new Thickness(0,12,0,12);
        var early=Put(globalBody,new System.Windows.Controls.Primitives.UniformGrid{Columns=3,Margin=new Thickness(-5,0,-5,10)});
        var more=Put(globalBody,Txt("More titles   /   Select to filter",13,Muted,true));
        more.Margin=new Thickness(0,4,0,10);
        var titles=Put(globalBody,new WrapPanel());
        var keys=new Dictionary<string,SearchKey>();
        var previews=new Dictionary<string,Game>();
        string[] prior=null,lastCache=null;
        ScanRun.StartTitle[] picks=null;
        paintScan=delegate{
            if(activeScan!=run||field!=homeSearch)return;
            var now=run.Read();
            title.Text=now.Stage+(now.Total==0?"":"   ·   "+now.Done+" / "+now.Total);
            elapsed.Text=now.Elapsed;
            bar.IsIndeterminate=now.Total==0;
            bar.Value=now.Total==0?0:(double)now.Done/now.Total;
            if(now.Names==prior&&picks==now.Choices&&now.Cached==lastCache)return;
            lastCache=now.Cached;
            prior=now.Names;picks=now.Choices;
            var terms=new Terms(field.Text);
            var matches=terms.Raw.Length==0?prior.ToList():prior.Where(n=>{
                SearchKey key;
                if(!keys.TryGetValue(n,out key))keys[n]=key=new SearchKey(n);
                return key.Matches(terms);
            }).ToList();
            ShowPart(clear,field.Text.Length>0);ShowPart(placeholder,field.Text.Length==0);
            bool returnFocus=early.IsKeyboardFocusWithin||titles.IsKeyboardFocusWithin;
            early.Children.Clear();
            var offered=new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
            info.Text="Search while the library loads. Setup stays locked during checks.";
            if(picks!=null){
                var ordered=EarlyChoices(picks,matches,terms,shelf);
                foreach(var pick in ordered){
                    offered.Add(pick.Name);
                    Button b=null;
                    b=Put(early,Btn("",null,delegate{
                        if(field==homeSearch&&early.Children.Contains(b))StartSelected(run,pick);
                    },false,false,"Verify the current installation and launch through Steam"));
                    b.Margin=new Thickness(5);b.Padding=new Thickness(9);
                    b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                    b.Background=Surface;b.BorderBrush=LineColor;
                    var row=Stack();
                    var head=Stack(true);
                    bool pinned=shelf!=null&&shelf.Pinned(pick.Key);
                    var tag=pinned?"PINNED":shelf!=null&&shelf.Last(pick.Key)>0?"RECENT":"STEAM";
                    Put(head,Glyph(pinned?"\uE735":"\uE7FC",13,pinned?Amber:Muted));
                    Put(head,Txt("   "+tag,11,pinned?Amber:Muted,true));
                    Put(row,head);Gap(row,4);
                    Put(row,OneLine(pick.Name,16,White,true));
                    Gap(row,5);
                    var act=Put(row,Stack(true));Put(act,Glyph("\uE768",13,Purple));
                    Put(act,Txt("   Check & play",13,Purple,true));
                    // A cache-only art key has no install, command or path to game files.
                    Game preview;
                    if(!previews.TryGetValue(pick.Id,out preview))
                        previews[pick.Id]=preview=new Game{AppId=pick.Id,SteamBase=pick.CacheRoot,Deferred=true};
                    var panel=new DockPanel();
                    var cover=Put(panel,new Border{Width=48,Height=72,Margin=new Thickness(0,0,10,0),
                        CornerRadius=new CornerRadius(5),Background=Dark});
                    var monogram=Txt(System.Globalization.StringInfo.GetNextTextElement(pick.Name),20,Purple,true);
                    monogram.HorizontalAlignment=HorizontalAlignment.Center;
                    cover.Child=monogram;
                    Action<System.Windows.Media.ImageSource> paint=img=>{
                        if(img==null||activeScan!=run||!early.Children.Contains(b))return;
                        cover.Child=null;cover.Background=new System.Windows.Media.ImageBrush(img){
                            Stretch=img.Width>img.Height?System.Windows.Media.Stretch.Uniform:System.Windows.Media.Stretch.UniformToFill};
                    };
                    paint(GameArt.Read(preview,false,paint));
                    row.VerticalAlignment=VerticalAlignment.Center;Put(panel,row);
                    b.Content=panel;AutomationProperties.SetName(b,"Check and play "+pick.Name+" via Steam");
                }
            }
            if(early.Children.Count!=0)info.Text="Check one game now while the rest load. Press ↓ from search to focus the first result.";
            ShowPart(early,early.Children.Count!=0);
            hint.Text=prior.Length==0?"Waiting for titles…":now.Previous?matches.Count+" from the last scan   ·   Out of date until checked":matches.Count==0?"No matches yet. Other launchers may still be loading.":
                matches.Count+" provisional titles   ·   Ctrl+F to search   ·   Results may change";
            titles.Children.Clear();
            foreach(string name in matches.Where(n=>!offered.Contains(n)).Take(picks==null?16:10)){
                var captured=prior;
                Button chip=null;
                chip=Put(titles,Btn("",null,delegate{
                    if(!titles.Children.Contains(chip)||activeScan!=run||field!=homeSearch||run.Read().Names!=captured||name.Length>field.MaxLength)return;
                    field.Text=name;field.CaretIndex=field.Text.Length;field.Focus();
                },false,true,"Filter by title only"));
                chip.IsEnabled=name.Length>0&&name.Length<=field.MaxLength;
                var text=OneLine(name,14,White,true);text.MaxWidth=235;
                chip.Content=text;chip.Margin=new Thickness(0,0,8,8);
                chip.Background=Surface;chip.Padding=new Thickness(12,9,12,9);
                AutomationProperties.SetName(chip,"Filter incoming titles by "+name);
                AutomationProperties.SetHelpText(chip,"Search only. Wait for verification before launching.");
            }
            if(now.Cached.Length!=0){
                var live=new HashSet<string>(prior,StringComparer.OrdinalIgnoreCase);
                var old=now.Cached.Where(n=>!live.Contains(n)&&(terms.Raw.Length==0||
                    new SearchKey(n).Matches(terms))).ToList();
                if(old.Count>0){
                    hint.Text=(prior.Length==0?"":matches.Count+" provisional   ·   ")+old.Count+" cached   ·   Search only until rechecked";
                    foreach(string name in old.Take(6)){
                        Button chip=null;
                        chip=Put(titles,Btn("",null,delegate{
                            if(!titles.Children.Contains(chip)||activeScan!=run||homeSearch!=field||name.Length>field.MaxLength||
                                run.Read().Cached!=now.Cached||run.Read().Names!=now.Names||lastCache!=now.Cached||prior!=now.Names)return;
                            field.Text=name;field.CaretIndex=name.Length;field.Focus();
                        },false,true,"Cached title only. Wait for a new check to play."));
                        chip.IsEnabled=name.Length<=field.MaxLength;
                        var titleText=OneLine("Cached   ·   "+name,13,Muted);
                        titleText.MaxWidth=230;chip.Content=titleText;
                        AutomationProperties.SetName(chip,"Filter cached title "+name);
                    }
                }
            }
            ShowPart(more,early.Children.Count!=0&&titles.Children.Count!=0);
            if(returnFocus&&!checkingLaunch&&field.IsVisible)field.Focus();
        };
        field.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
            if(e.Key!=Key.Down||e.IsRepeat||Keyboard.Modifiers!=System.Windows.Input.ModifierKeys.None||activeScan!=run||
                field!=homeSearch||checkingLaunch||run.Read().Choices!=picks)return;
            var first=early.Children.OfType<Button>().Concat(titles.Children.OfType<Button>()).FirstOrDefault(b=>b.IsEnabled);
            if(first!=null){e.Handled=true;first.Focus();first.BringIntoView();}
        };
        field.TextChanged+=delegate{
            if(activeScan!=run||field!=homeSearch)return;
            homeGroup=homeOffset=0;homeStore=null;featured=null;homeQuery=field.Text;prior=null;paintScan();
        };
        paintScan();
    }
}
