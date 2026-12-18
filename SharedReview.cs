using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

// This is a comparison with the existing library snapshot. Never open a
// path from the profile, even to decide if an excluded drive is mounted.
sealed class SharedEntry {
    internal string File,Name,Status,Detail;
    internal Game Game;
    internal bool Review;
    public override string ToString(){return Status+"    ·    "+Name;}
    internal bool Matches(string query){
        string text=Name+" "+Status+" "+File;
        return query.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries)
            .All(term=>text.IndexOf(term,StringComparison.OrdinalIgnoreCase)>=0);
    }
}

partial class Lossless {
    internal SharedEntry[] SharedEntries(IEnumerable<Game> games,Func<Game,string,ScalingChoice> preference=null){
        if(sharedBlocked)return new SharedEntry[0];
        var inventory=games.Where(g=>!g.Deferred&&!g.Desktop&&g.Root!=null&&
            (g.Install!=null||g.QueuedForScaling!=null)).ToArray();
        var result=new List<SharedEntry>();
        foreach(var p in profiles.Elements("Profile").Skip(1).Where(Shared)){
            string file=Value(p,"Path");
            var roots=inventory.Where(g=>InRoot(file,g.Root)).Take(2).ToArray();
            var row=new SharedEntry{File=file,Name=file.Substring(file.LastIndexOf('\\')+1),Review=true};
            result.Add(row);
            if(roots.Length==0){
                row.Status="Outside library";
                row.Detail="No scanned installation covers this path. The game may have moved or its drive may be excluded. The saved filter stays in place.";
                continue;
            }
            if(roots.Length!=1||roots[0].Ambiguous){
                row.Status="Ambiguous";
                row.Detail="Multiple game records could own this filter. Check the installation folders before editing it.";
                continue;
            }
            Game game=row.Game=roots[0];row.Name=game.Name;
            var choice=preference==null?ScalingChoice.Auto:preference(game,file);
            if(game.Incomplete){
                row.Status="Incomplete scan";row.Detail="Rescan this installation before reviewing its filter.";
            }else if(game.ScannedBinary(file)==null){
                row.Status="Check path";
                row.Detail="The executable was missing from this scan. Check for an update or a new executable before editing the shared filter in Lossless Scaling.";
            }else if(game.ReviewScaling){
                row.Status="Needs review";row.Detail=game.Scaling.Issue;
            }else if(game.Scaling==null||!game.Scaling.Shared||!Equal(file,game.Scaling.File)||game.Scaling.Target!=SharedTarget(0)){
                row.Status="Refreshing";row.Detail="The saved profile and the latest library check differ. Reopen this view after the next check.";
            }else if(choice==ScalingChoice.PathChanged){
                row.Status="Check choice";
                row.Detail="The saved LSFG choice points to a different installation or executable. Check the profile before saving it again.";
            }else if(choice==ScalingChoice.Paused){
                row.Status="Auto setup paused";
                row.Detail="The saved rule still works when Lossless Scaling is open. Open it directly to keep your choice. Resume auto lets FrameDeck choose a generator again.";
            }else if(game.Scaling.NeedsProof){
                row.Status="Needs gameplay";row.Detail="Focus the game during play so FrameDeck can check which executable renders it.";
            }else{
                row.Review=false;row.Status=choice==ScalingChoice.PreferExternal?"Keeping LSFG":"In library";
                row.Detail=game.QueuedForScaling!=null?"A Steam update is queued. The existing external rule remains available.":
                    game.Scaling.ExternalOnly?"Only Lossless Scaling matches the game window. FrameDeck leaves the game files alone.":
                    "The scanned executable matches this shared filter. Check the Lossless Scaling overlay during play to verify output.";
            }
        }
        return result.OrderByDescending(e=>e.Review).ThenBy(e=>e.Name,StringComparer.OrdinalIgnoreCase).ToArray();
    }
}

sealed class SharedList:StackPanel {
    readonly SharedEntry[] entries;
    internal readonly TextBox Query=new TextBox{Height=36,Padding=new Thickness(10,0,10,0),VerticalContentAlignment=VerticalAlignment.Center,
        MaxLength=512,Background=Brushes.Transparent,CaretBrush=Brushes.White,Foreground=Brushes.White,BorderBrush=Brushes.SlateGray};
    internal readonly CheckBox Review=new CheckBox{Content="Show only items to check",Margin=new Thickness(0,10,0,10)};
    internal readonly ListBox Results=new ListBox{Height=212,Background=Brushes.Transparent,BorderThickness=new Thickness(0)};
    readonly TextBlock count=new TextBlock{Margin=new Thickness(0,0,0,6)};
    internal SharedEntry Selected {get{return Results.SelectedItem as SharedEntry;}}
    internal SharedList(SharedEntry[] entries){
        this.entries=entries;
        AutomationProperties.SetName(Query,"Search shared games by name, executable or path");
        AutomationProperties.SetName(Results,"Shared games and Auto Scale filters");
        ScrollViewer.SetHorizontalScrollBarVisibility(Results,ScrollBarVisibility.Disabled);
        VirtualizingStackPanel.SetVirtualizationMode(Results,VirtualizationMode.Recycling);
        Children.Add(Query);Children.Add(Review);Children.Add(count);Children.Add(Results);
        Review.Checked+=delegate{Refresh();};Review.Unchecked+=delegate{Refresh();};
        Query.TextChanged+=delegate{Refresh();};
        Query.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
            if(e.Key!=Key.Down||Results.SelectedIndex<0)return;
            e.Handled=true;Results.Focus();
            var row=Results.ItemContainerGenerator.ContainerFromIndex(Results.SelectedIndex) as ListBoxItem;
            if(row!=null)row.Focus();
        };
        Refresh();
    }
    void Refresh(){
        var selected=Selected;
        var found=entries.Where(x=>(Review.IsChecked!=true||x.Review)&&x.Matches(Query.Text)).ToArray();
        Results.ItemsSource=found;
        Results.SelectedItem=found.Contains(selected)?selected:found.FirstOrDefault();
        if(Selected!=null)Results.ScrollIntoView(Selected);
        count.Text=found.Length==0?"No matching filters":found.Length+" of "+entries.Length+" filters";
    }
}

sealed class SharedReview:FlowDialog {
    internal Game Chosen;
    internal bool OpenHelper;
    internal SharedReview(Lossless settings,SharedEntry[] entries)
        :base("Shared games",entries.Length==0?"Lossless Scaling":settings.SharedTarget(0)+" FPS target   ·   "+entries.Length+" filters   ·   "+entries.Count(x=>x.Review)+" to check",780,735){
        ActionButton(Secondary,"Open Lossless Scaling",()=>{OpenHelper=true;Close();});
        if(entries.Length==0){
            Add(Card(),TextLine(settings.SharedBlocked?
                "The shared rule is disabled, invalid or too large to expand safely. Check Auto Scale and its filters in Lossless Scaling. FrameDeck has left it unchanged.":
                "No shared rule is saved. Auto LSFG for all games can group matching rules on the next library check. Individual exceptions stay separate."));
        }else{
            var pane=Card("Search by game, executable or path");
            var list=Add(pane,new SharedList(entries));
            var card=Card();
            var name=Add(card,TextLine("",15,Mint,true));Space(card,5);
            var file=Add(card,TextLine("",13,Violet));Space(card,6);
            var note=Add(card,TextLine("",14,Muted));
            Action pick=delegate{
                if(list.Selected==null||list.Selected.Game==null)return;
                Chosen=list.Selected.Game;Close();
            };
            var setup=ActionButton(Footer,"Game setup",pick,true);
            Action update=delegate{
                var row=list.Selected;
                setup.IsEnabled=row!=null&&row.Game!=null;
                name.Text=row==null?"Try another search":row.Name;
                name.Foreground=row!=null&&row.Review?Gold:Mint;
                file.Text=row==null?"":row.File;
                note.Text=row==null?"":row.Detail;
            };
            list.Results.SelectionChanged+=delegate{update();};update();
            list.Results.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
                if(e.Key==Key.Enter&&setup.IsEnabled){e.Handled=true;pick();}
            };
            Shown+=delegate{list.Query.Focus();};
        }
        ActionButton(Footer,"Done",Close);
    }
}

partial class Deck {
    void ReviewShared(){
        if(busy||diskStopped)return;
        try{
            if(!File.Exists(Lossless.FileName)){Notify("Open Lossless Scaling and save its settings first.");return;}
            var settings=new Lossless(Lossless.FileName);
            using(var dialog=new SharedReview(settings,settings.SharedEntries(games,(g,file)=>AutoInstall.Choice(Home,g,file)))){
                dialog.ShowDialog(this);
                if(diskStopped||busy||IsDisposed)return;
                if(dialog.OpenHelper)OpenScalingApp();
                else if(dialog.Chosen!=null&&games.Contains(dialog.Chosen))ShowGame(dialog.Chosen,SetupTab);
            }
        }catch(Exception ex){
            if(Game.DiskFault(ex))HaltMonitoring();
            else Notify("Cannot read shared profiles. "+ex.Message);
        }
    }
}
