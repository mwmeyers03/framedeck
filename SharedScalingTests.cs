using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;

static class SharedScalingTests {
    static void Check(bool ok,string label){if(!ok)throw new Exception("Shared profile: "+label);}
    static void Rejected(Action action,string label){
        try{action();}catch(IOException){return;}
        throw new Exception("Accepted "+label);
    }
    static XElement Group(XDocument data){return data.Descendants("Profile").Last();}
    internal static void Run(string home,Game first,Game second,string original){
        string file=Path.Combine(home,"shared-custom.xml");
        var xml=XDocument.Load(original);
        var group=Group(xml);
        var paths=group.Element("Path").Value.Split(';');
        group.SetElementValue("LSFG3Target",165);
        group.SetElementValue("DrawFps",false);
        group.SetElementValue("ScalingType","LS1");
        group.SetElementValue("CustomSetting","untouched");
        Func<Lossless> load=delegate{xml.Save(file);return new Lossless(file);};
        var ls=load();
        Check(ls.SharedTarget(240)==165&&ls.OwnedTarget(first)==165,"custom target");
        var desktop=new Game{Desktop=true,Exe=paths[1],Root=second.Root,Name="Future"};
        Check(ls.Custom(desktop)&&ls.OwnedPath(desktop)==null&&ls.Enabled(desktop),"desktop cannot own a shared game");
        Rejected(()=>ls.Edit(desktop,paths[1],0,true),"desktop removing shared game");
        Rejected(()=>ls.Edit(first,paths[1],0,true),"wrong game path");
        first.ReadProfile(ls);second.ReadProfile(ls);
        var review=ls.SharedEntries(new[]{first,second,desktop});
        Check(review.Length==2&&review.All(row=>!row.Review&&row.Game!=null),"shared report uses exact scanned paths");
        var held=ls.SharedEntries(new[]{first,second},g=>g==second);
        Check(held[0].Game==second&&held[0].Review&&held[0].Status=="Auto setup paused"&&!held[1].Review,"manual hold stays visible");
        var single=ls.SharedEntries(new[]{first,desktop});
        Check(single[0].Game==null&&single[0].Review&&single[0].File==paths[1]&&single[0].Status=="Outside library","outside library retained as read-only");
        var duplicate=ls.SharedEntries(new[]{first,second,second});
        Check(duplicate[0].Status=="Ambiguous"&&duplicate[0].Game==null,"ambiguous ownership is read only");
        var list=new SharedList(single);
        Check(list.Results.Items.Count==2&&list.Selected==single[0],"unmatched first");
        list.Query.Text="Example online";Check(list.Selected.Game==first&&list.Results.Items.Count==1,"title search");
        list.Query.Text="Future.exe";Check(list.Selected.Game==first&&list.Results.Items.Count==2,"filter keeps selection");
        list.Review.IsChecked=true;
        Check(list.Results.Items.Count==1&&list.Selected.Game==null,"review filter");
        list.Query.Text="no matching title";Check(list.Selected==null,"empty search clears selection");
        list.Query.Text="Second Future.exe";Check(list.Selected.File==paths[1],"path terms");
        Console.WriteLine("PASS shared games review, outside-library paths, desktop isolation and keyboard search model");
        ls.EditSelected(second,paths[1],144);
        File.WriteAllBytes(file,ls.SerializeSettings());
        var exception=Group(XDocument.Load(file));
        Check((string)exception.Element("DrawFps")=="false"&&(string)exception.Element("ScalingType")=="LS1"&&
            (string)exception.Element("CustomSetting")=="untouched","retain unrelated options");
        ls=new Lossless(file);
        ls.EditSelected(second,paths[1],165);
        File.WriteAllBytes(file,ls.SerializeSettings());
        Check(XDocument.Load(file).Descendants("Profile").Count()==2&&ls.MatchesRules(new Lossless(file)),"rejoin edited group");
        Console.WriteLine("PASS shared external profile isolation, custom target, non-target preferences and rejoin");

        var extra=new XElement("Profile",new XElement("Title","Another filter"),new XElement("AutoScale",true));
        group.AddAfterSelf(extra);
        foreach(string pattern in new[]{"*","Fut?re.exe","*uture.EXE","\"Future.exe\"",Path.Combine(home,"*","Fut*e.exe"),"Else.exe;Fu*e.?xe"}){
            extra.SetElementValue("Path",pattern);
            ls=load();
            Check(ls.Enabled(first)&&ls.Custom(first)&&ls.Overlaps(first,paths[0]),"conflict "+pattern);
            Rejected(()=>ls.Edit(first,paths[0],0,true),"remove overlapping filter");
            Rejected(()=>ls.EditSelected(first,paths[0],120),"rewrite overlapping filter");
        }
        extra.SetElementValue("Path","unrelated*.exe");
        Check(!load().Custom(first),"unrelated wildcard");
        extra.SetElementValue("Path","Fu?ure.*");
        extra.SetElementValue("AutoScale",false);
        Check(load().Custom(first),"disabled rule preserved");
        extra.SetElementValue("AutoScale",true);
        group.Remove();
        ls=load();
        Check(ls.Enabled(first)&&ls.Custom(first)&&ls.OwnedPath(first)==null,"wildcard alone blocks another generator");
        foreach(string filter in new[]{"*", "Fut?re.EXE", "Other.exe;*uture.exe", @"Z:\*\F*e.exe","\"Future.exe\"","Window title"}){
            extra.SetElementValue("Path",filter);
            Check(load().MayBeRunning(new[]{"Future"}),"defer helper restart for "+filter);
        }
        extra.SetElementValue("Path","Other*.exe");
        Check(!load().MayBeRunning(new[]{"Future"}),"unrelated running process");
        extra.SetElementValue("Path","Fu?ure.*");
        extra.SetElementValue("AutoScale",false);
        Check(!load().MayBeRunning(new[]{"Future"}),"disabled rule allows restart");
        extra.SetElementValue("AutoScale",true);
        Console.WriteLine("PASS helper restart guard for wildcards, window titles, paths, unrelated and disabled rules");
        extra.SetElementValue("Title","FrameDeck "+first.AppId+" - "+first.Name);
        Check(load().OwnedPath(first)==null,"reserved title cannot adopt wildcard");
        extra.ReplaceWith(group);
        Console.WriteLine("PASS wildcard and quoted conflicts protect standalone, shared, disabled and mod paths");

        var ready=new Game{Scaling=new ScalingLink{File=paths[0],Target=165}};
        second.ReadProfile(load());
        Check(Compare.AppHint(new[]{ready,second},"Future.exe")==null&&
            Compare.RestrictedName(new[]{ready,second},"Future.exe")&&!Compare.RestrictedName(new[]{ready},"Future.exe"),"same-name process isolation");
        Check(!Compare.RestrictedName(new[]{ready,second},"Else.exe"),"unrelated renderer");
        group.SetElementValue("Path",paths[0]+";"+Path.Combine(second.Root,"Renamed.exe"));
        ls=load();
        Check(ls.StaleShared(second)&&ls.Custom(second)&&ls.OwnedPath(second)==null&&ls.InspectLink(second).Issue.Contains("missing"),"stale member stays in review");
        Check(ls.IsShared(first)&&!ls.StaleShared(first),"sibling unaffected");
        var changed=ls.SharedEntries(new[]{first,second});
        Check(changed.First().Status=="Check path"&&changed.First().Game==second&&changed.Last().Game==first,"stale path leads to game review");
        string longPath=@"Z:\other\"+new string('z',340)+@"\Future.exe";
        group.SetElementValue("Path",longPath+";"+paths[0]);
        ls=load();
        Check(ls.OwnedPath(first)==paths[0]&&ls.OwnedPath(second)==null,"long cached path cannot claim another edition");
        Check(ls.SharedEntries(new[]{first,second}).First().File==longPath,"unmounted paths stay visible without filesystem checks");
        group.SetElementValue("Path",paths[0]+";"+paths[1]);
        group.SetElementValue("LSFG3Target",0);
        Check(load().SharedBlocked,"invalid shared target");
        group.SetElementValue("LSFG3Target",165);
        group.SetElementValue("AutoScale",false);
        Check(load().SharedBlocked,"disabled group preserved");
        group.SetElementValue("AutoScale",true);
        group.SetElementValue("Path",String.Join(";",Enumerable.Range(0,160).Select(i=>@"Z:\Games\Game"+i+".exe")));
        group.SetElementValue("CustomSetting",new string('x',60000));
        Check(load().SharedBlocked,"bounded XML expansion");
        Console.WriteLine("PASS stale and oversized shared filters, disabled groups and protected name collisions");
    }
}
