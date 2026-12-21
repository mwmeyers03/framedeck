using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Xml.Linq;

partial class Game {
    internal void SurveyFixture(string path){binaries.Add(path);}
}

static class ProfileSurveyTests {
    static void Check(bool ok,string message){if(!ok)throw new Exception("LS survey "+message);}
    static Game Title(int n,string folder=null){
        string root=@"C:\Games\"+(folder??"T"+n),id=(100000+n).ToString();
        var g=new Game{Name="Title "+n,Root=root,AppId=id,Exe=root+@"\Client.exe",
            Install=new SteamInstall{Id=id,Root=root},Info=new SteamInfo{Id=id,Type="game"}};
        g.SurveyFixture(g.Exe);
        return g;
    }
    static string Xml(string[] paths,bool custom=false,bool duplicate=false){
        Func<string,string,XElement> profile=(name,filters)=>new XElement("Profile",
            new XElement("Title",name),new XElement("Path",filters),new XElement("AutoScale",true),
            new XElement("FrameGeneration","LSFG4"),new XElement("LSFG3Mode1","ADAPTIVE"),new XElement("LSFG3Target",240));
        var group=profile(Lossless.SharedTitle,String.Join(";",paths));
        return new XElement("Settings",new XElement("GameProfiles",
            new XElement("Profile",new XElement("Title","Default"),new XElement("AutoScale",false)),
            custom?profile("Personal","Title 2"):null,group,duplicate?new XElement(group):null,
            custom?profile("Other",@"C:\Games\T1?\*.exe"):null)).ToString(SaveOptions.DisableFormatting);
    }
    static string Label(Lossless ls,Game g,string other){
        return String.Join("|",ls.OwnedPath(g),ls.ProfileLabel(g),ls.Enabled(g),ls.StaleShared(g),
            ls.Custom(g),ls.IsShared(g),ls.Status(g),ls.Overlaps(g,g.Exe),ls.OwnedTarget(g),ls.Overlaps(g,other));
    }
    static void Compare(string file,string xml,Game[] games){
        File.WriteAllText(file,xml);
        var baseline=new Lossless(file);
        var view=Lossless.Survey(file);
        foreach(var game in games)
            Check(Label(baseline,game,games[2].Exe)==Label(view,game,games[2].Exe),"different result for "+game.Name);
    }
    static void ReadOnly(Action action){
        try{action();throw new Exception("Edited read-only survey");}
        catch(InvalidOperationException){}
    }
    internal static void Run(){
        var file=Path.Combine(Path.GetTempPath(),"FrameDeck-Survey-"+Guid.NewGuid().ToString("N")+".xml");
        string other=file+".second";
        try{
            var games=Enumerable.Range(0,16).Select(i=>Title(i)).ToArray();
            var files=games.Select(x=>x.Exe).Reverse().ToArray();
            string xml=Xml(files);
            Compare(file,xml,games);
            var cache=new Lossless.SurveyCache();
            var view=cache.Read(file);
            Check(view.IsShared(games[1])&&view.OwnedTarget(games[1])==240&&view==cache.Read(file),"warm reuse");
            ReadOnly(()=>view.Save());
            ReadOnly(()=>view.Edit(games[1],games[1].Exe,0,true));
            Check(view.WouldGroup(games,240)==(new Lossless(file).GroupIdentical(games,240)>0),"grouping preview agrees with editable copy");
            Check(view.IsShared(games[1])&&File.ReadAllText(file)==xml,"survey edits left data unchanged");
            DateTime stamp=File.GetLastWriteTimeUtc(file);
            string revised=xml.Replace("240","144");
            File.WriteAllText(file,revised);File.SetLastWriteTimeUtc(file,stamp);
            // The factory must keep the original bytes even when a profile
            // is replaced before the first reader starts.
            var fork=view.SurveyFactory();
            var seen=new System.Collections.Generic.HashSet<Game>();
            using(var workers=new System.Threading.ThreadLocal<Lossless>(fork))
                Catalog.Pipeline(games.ToList(),g=>{
                    var reader=workers.Value;
                    Check(reader!=view&&reader.OwnedTarget(g)==240,"reader retained snapshot");
                    g.ReadProfile(reader);
                },g=>Check(seen.Add(g)&&g.External==view.ProfileLabel(g),"profile before handoff"));
            Check(seen.Count==games.Length,"every snapshot once");
            ReadOnly(()=>fork().Save());
            ReadOnly(()=>new Lossless(file).SurveyFactory());
            var report=new ScanRun();
            report.ParallelRead(2*Stopwatch.Frequency,-Stopwatch.Frequency);
            report.Profiles.Record(Stopwatch.GetTimestamp());
            report.Finish(null,new System.Collections.Generic.List<string>());
            Check(report.Details.Contains("Wait after catalog  0 ms")&&report.Details.Contains("Profiles  1 check,")&&
                !report.Details.Contains(file),"worker time, bounded wait and redaction");
            var current=cache.Read(file);
            Check(current!=view&&current.OwnedTarget(games[1])==144,"same size and timestamp, new content");
            using(File.Open(file,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
                try{cache.Read(file);throw new Exception("Used stale survey under lock");}catch(IOException){}
            }
            Check(current!=cache.Read(file),"drop last view after failure");
            File.WriteAllText(file,"<broken");
            try{cache.Read(file);throw new Exception("Stale view after parse failure");}catch(System.Xml.XmlException){}
            File.WriteAllText(file,revised);File.WriteAllText(other,revised);
            Check(cache.Read(file)!=cache.Read(other),"different settings location");
            current=cache.Read(other);cache.Clear();
            Check(current!=cache.Read(other),"clear cache");
            File.WriteAllText(file,xml+"<!--"+new string('a',262144)+"-->");
            Check(cache.Read(file)!=cache.Read(file),"oversized cache input");
            Console.WriteLine("PASS LSFG survey blocks mutation, rechecks bytes, clears on lock, malformed data, new path or oversized input");

            var child=Title(21,@"T1\Z");
            games[1].SurveyFixture(child.Exe);
            var outside=Title(22);outside.Exe=games[3].Exe;
            var literal=Title(23);literal.Name=games[4].Exe;
            var delayed=Title(24);delayed.Deferred=true;
            var accent=Title(25,"Cit\u00e9");
            var extra=new[]{child,outside,literal,delayed,accent,Title(26)};
            var all=games.Concat(extra).ToArray();
            files=new[]{child.Exe,accent.Exe.ToUpperInvariant(),@"C:\Games\T5\Missing.exe"}.Concat(files).ToArray();
            Compare(file,Xml(files),all);
            view=cache.Read(file);
            Check(view.OwnedPath(games[1])==child.Exe&&view.StaleShared(games[5])&&view.IsShared(accent),"nested order, stale, case");
            Compare(file,Xml(files,true),all);
            Check(cache.Read(file).Custom(games[2])&&cache.Read(file).Custom(games[10]),"custom filters either side");
            var individual=XDocument.Parse(Xml(files,true));
            var group=individual.Descendants("Profile").Single(p=>(string)p.Element("Title")==Lossless.SharedTitle);
            foreach(var g in games){
                var row=new XElement(group);
                row.SetElementValue("Title","FrameDeck "+g.AppId+" - "+g.Name);
                row.SetElementValue("Path",g.Exe);
                group.AddBeforeSelf(row);
            }
            var stray=new XElement(group);
            stray.SetElementValue("Title",("FrameDeck "+games[7].AppId+" - "+games[7].Name).ToUpperInvariant());
            stray.SetElementValue("Path",games[8].Exe);
            group.AddAfterSelf(stray);
            Compare(file,individual.ToString(),all);
            group.Remove();
            Compare(file,individual.ToString(),all);
            Check(cache.Read(file).Overlaps(games[7],games[7].Exe),"same title on another path still conflicts");
            Console.WriteLine("PASS individual and shared profile index equivalence, custom filters, moved title collisions and XML order");
            Compare(file,Xml(files,true,true),all);
            Check(cache.Read(file).SharedBlocked&&cache.Read(file)!=cache.Read(file),"duplicated profile");
            files[0]="*.exe";
            Compare(file,Xml(files),all);
            Check(cache.Read(file).SharedBlocked,"wildcard in group");
            Console.WriteLine("PASS LSFG indexed vs sequential nested, missing, case, prefix, wildcard, deferred, out-of-root and conflicting rules");

            games=Enumerable.Range(0,192).Select(i=>Title(i)).ToArray();
            xml=Xml(games.Select(g=>g.Exe).Reverse().ToArray());
            File.WriteAllText(file,xml.Replace("</LSFG3Target>","</LSFG3Target>"+String.Concat(Enumerable.Repeat("<!--ok-->",180))));
            Check(cache.Read(file)!=cache.Read(file),"expanded tree too large");
            File.WriteAllText(file,xml);
            Func<Lossless,int> count=ls=>games.Count(g=>ls.OwnedPath(g)==g.Exe&&ls.ProfileLabel(g).Contains("240"));
            var timer=Stopwatch.StartNew();
            Check(count(new Lossless(file))==games.Length,"linear matches");
            long linear=timer.ElapsedMilliseconds;timer.Restart();
            Check(count(cache.Read(file))==games.Length,"indexed matches");
            long cold=timer.ElapsedMilliseconds;timer.Restart();
            Check(count(cache.Read(file))==games.Length,"warm matches");
            Console.WriteLine("PASS LSFG survey 192 synthetic games, ownership and labels: linear {0} ms, indexed {1} ms, warm {2} ms",linear,cold,timer.ElapsedMilliseconds);
        }finally{File.Delete(file);File.Delete(other);}
    }
}
