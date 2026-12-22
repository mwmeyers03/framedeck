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
    static void CheckFallback(string home,Game source,string exe,string file,XDocument xml){
        var game=new Game{Install=source.Install,AppId=source.AppId,Name=source.Name,Root=source.Root,Exe=exe,
            Dir=source.Root,Info=new SteamInfo{Type="Game",Id=source.AppId,Tags={2},OfflineEvidence=true}};
        game.Inspect(true);
        var data=new XDocument(xml);
        var rule=Group(data);
        string preview=Path.Combine(home,"proposed-fallback.xml");
        Func<Lossless> load=delegate{data.Save(preview);return new Lossless(preview);};
        var settings=load();
        var before=File.ReadAllBytes(preview);
        Router.CheckFallback(game,exe,settings,240);
        Check(settings.OwnedTarget(game)==165&&File.ReadAllBytes(preview).SequenceEqual(before),"preview preserves source");
        rule.SetElementValue("Path",rule.Element("Path").Value.Split(';')[0]);
        settings=load();
        Router.CheckFallback(game,exe,settings,240);
        Check(settings.OwnedPath(game)==null,"new profile is a dry run");
        settings.RequireUnchanged();
        File.AppendAllText(preview," ");
        Rejected(()=>settings.RequireUnchanged(),"helper rewrote settings after preflight");
        settings=load();
        File.SetAttributes(preview,FileAttributes.ReadOnly);
        try{Rejected(()=>settings.RequireUnchanged(),"read-only settings");}
        finally{File.SetAttributes(preview,FileAttributes.Normal);}
        game.Info.Protected=true;
        Rejected(()=>Router.CheckFallback(game,exe,settings,240),"protected game fallback");
        game.Info.Protected=false;
        Rejected(()=>Router.CheckFallback(game,exe+"2",settings,240),"changed renderer");
        var extra=new XElement("Profile",new XElement("Title","Custom"),new XElement("Path","Fut*.exe"),new XElement("AutoScale",false));
        rule.AddAfterSelf(extra);
        Rejected(()=>Router.CheckFallback(game,exe,load(),240),"disabled overlapping custom filter");
        extra.SetElementValue("Title","FrameDeck "+game.AppId+" - "+game.Name);
        extra.SetElementValue("Path",exe);
        Rejected(()=>Router.CheckFallback(game,exe,load(),240),"disabled owned rule");
        extra.SetElementValue("AutoScale",true);
        extra.SetElementValue("Path",Path.Combine(source.Root,"old.exe"));
        extra.SetElementValue("FrameGeneration","LSFG3");extra.SetElementValue("LSFG3Mode1","ADAPTIVE");
        extra.SetElementValue("LSFG3Target",120);
        Rejected(()=>Router.CheckFallback(game,exe,load(),240),"stale owned rule");
        extra.SetElementValue("Path",exe);
        settings=load();
        Router.CheckFallback(game,exe,settings,240);
        Check(settings.PreferredTarget(game,240)==120&&settings.SharedTarget(240)==165,"preserve exception over group and display");
        settings.Edit(game,exe,settings.PreferredTarget(game,240),false,true);
        Check(settings.OwnedTarget(game)==120&&!settings.IsShared(game),"preserve exception on save");
        extra.Remove();
        rule.SetElementValue("LSFG3Target",601);
        Rejected(()=>Router.CheckFallback(game,exe,load(),240),"invalid shared rate");
        rule.SetElementValue("LSFG3Target",165);
        data.Descendants("Profile").First().Element("ScalingType").Remove();
        Rejected(()=>Router.CheckFallback(game,exe,load(),240),"missing schema key");
        rule.Remove();
        Rejected(()=>Router.CheckFallback(game,exe,load(),0),"invalid display target");

        string config=game.At("rtx-encore.jsonc"),other=game.At("lsfg.dll"),loader=game.At("version.dll"),proxy=game.At("dxgi.dll");
        try{
            File.WriteAllText(config,"{}");game.Inspect(true);
            Check(game.OnlyEncoreConfig,"one config in exact executable directory");
            File.WriteAllText(other,"fixture");game.Inspect(true);
            Check(!game.OnlyEncoreConfig,"second generator is detected");
            Rejected(()=>Router.CheckFallback(game,exe,new Lossless(file),240),"two generators");
            File.WriteAllText(loader,"fixture");bool helper;
            Check(game.LoaderName(game.Dir,true,out helper,loader)==null&&game.HasLoader(game.Dir),"preview exception is local");
            File.WriteAllText(proxy,"fixture");
            Check(game.LoaderName(game.Dir,true,out helper,loader)=="dxgi.dll","other loader preserved");
        }finally{
            foreach(string path in new[]{config,other,loader,proxy})if(File.Exists(path))File.Delete(path);
        }
        Console.WriteLine("PASS fallback dry run, disabled and moved rules, schema, competing files and renderer changes");
    }
    internal static void Rewrite(string exe,Action check){
        string identity=SettingsSweep.Identity(exe);
        var time=File.GetLastWriteTimeUtc(exe);
        var before=File.ReadAllBytes(exe);
        var after=(byte[])before.Clone();
        after[after.Length-1]^=1;
        try{
            File.WriteAllBytes(exe,after);
            File.SetLastWriteTimeUtc(exe,time);
            Check(identity==SettingsSweep.Identity(exe),"exercise a metadata-preserving rewrite");
            check();
            Check(after.SequenceEqual(File.ReadAllBytes(exe)),"renderer bytes left alone");
        }finally{
            File.WriteAllBytes(exe,before);
            File.SetLastWriteTimeUtc(exe,time);
        }
    }
    static void ReceiptChecks(string path){
        var bytes=new byte[768*1024+3];
        bytes[0]=37;
        File.WriteAllBytes(path,bytes);
        string identity=SettingsSweep.Identity(path);
        using(var receipt=new RendererReceipt(path,identity,true)){
            Rejected(()=>receipt.Require(),"interactive write before preview");
            Rejected(()=>receipt.Read(true,null),"approval without baseline");
            int progress=-1;
            bool cancelled=false;
            try{receipt.Read(false,x=>{if(x>0)throw new OperationCanceledException();});}
            catch(OperationCanceledException){cancelled=true;}
            Check(cancelled&&!receipt.Held,"cancelled preview releases renderer");
            Rejected(()=>receipt.Read(true,null),"cancelled baseline");
            using(File.Open(path,FileMode.Open,FileAccess.Write,FileShare.None)){}
            receipt.Read(false,x=>{Check(progress<=x&&x<=100,"progress bounds");progress=x;});
            Check(progress==100&&!receipt.Held,"preview complete and unlocked");
            Rejected(()=>receipt.Require(),"preview cannot authorize a write");
            Rewrite(path,delegate{
                Rejected(()=>receipt.Read(true,x=>{}),"rewritten before save");
                Rejected(()=>receipt.Read(false,x=>{}),"undo must not reset baseline");
                Check(!receipt.Held,"mismatch unlocked");
            });
            bool stopped=false;
            try{receipt.Read(true,x=>{if(x==100)throw new OperationCanceledException();});}
            catch(OperationCanceledException){stopped=true;}
            Check(stopped&&!receipt.Held,"approval cancelled after last bytes");
            receipt.Read(true,null);
            Check(receipt.Held,"manual and automatic hash agree");
            using(receipt.Require())Rejected(()=>{using(File.OpenWrite(path)){}}, "writer during confirmed operation");
        }
        using(File.Open(path,FileMode.Open,FileAccess.Write,FileShare.None)){}
        using(var receipt=new RendererReceipt(path,identity,false)){
            File.Move(path,path+".first");
            File.WriteAllBytes(path,bytes);
            File.SetLastWriteTimeUtc(path,File.GetLastWriteTimeUtc(path+".first"));
            Rejected(()=>receipt.Read(true,null),"equal-byte replacement at same path");
        }
        Console.WriteLine("PASS manual executable check cancellation, progress, no approval bypass, write exclusion and replacement");
    }
    static void ReviewEdits(string home,Game first,Game second,string original,string[] paths){
        string folder=Directory.CreateDirectory(Path.Combine(home,"review")).FullName;
        string path=Path.Combine(folder,"settings.xml"),marker=Path.Combine(folder,"skip-"+first.AppId+".txt");
        File.Copy(original,path);
        var baseline=File.ReadAllBytes(path);
        var ls=new Lossless(path);
        string exe=paths[0];
        AutoInstall.SaveManual(folder,first,ls,exe,false,delegate{});
        var prior=File.ReadAllBytes(marker);
        ReceiptChecks(Path.Combine(folder,"review-fixture.bin"));
        var edit=new ScalingReview(folder,first,ls,exe,144,true,0);
        Check(edit.TargetOnly&&edit.Description.Contains("Shared (2 paths)")&&edit.Description.Contains("Individual")&&
            baseline.SequenceEqual(File.ReadAllBytes(path)),"exact split preview");
        var originalMarker=SettingsSweep.Identity(marker);
        var originalProfile=SettingsSweep.Identity(path);
        try{
            Lossless.FixtureHelperOpen=true;
            Rejected(edit.BeforeChange,"helper opened while reviewing");
            Check(originalMarker==SettingsSweep.Identity(marker)&&originalProfile==SettingsSweep.Identity(path),"no busy preparation writes");
        }finally{Lossless.FixtureHelperOpen=false;}
        Rewrite(exe,delegate{
            Rejected(edit.BeforeChange,"earlier same-stamp renderer edit");
            Check(baseline.SequenceEqual(File.ReadAllBytes(path))&&prior.SequenceEqual(File.ReadAllBytes(marker)),"no changes at preview conflict");
        });
        File.WriteAllText(marker,"external choice");
        Rejected(edit.BeforeChange,"preference replaced during dialog");
        File.WriteAllBytes(marker,prior);
        edit.BeforeChange();ls.EditSelected(first,exe,144);
        originalMarker=SettingsSweep.Identity(marker);
        try{
            Lossless.FixtureHelperOpen=true;
            Rejected(edit.Commit,"helper opened after confirmation");
            Check(originalMarker==SettingsSweep.Identity(marker)&&originalProfile==SettingsSweep.Identity(path)&&baseline.SequenceEqual(File.ReadAllBytes(path))&&
                prior.SequenceEqual(File.ReadAllBytes(marker)),"helper leave settings and manual choice alone");
        }finally{Lossless.FixtureHelperOpen=false;}
        Rewrite(exe,delegate{
            Rejected(edit.Commit,"same-stamp change after confirmation");
            Check(baseline.SequenceEqual(File.ReadAllBytes(path))&&prior.SequenceEqual(File.ReadAllBytes(marker)),"no choice write on executable mismatch");
        });
        File.WriteAllText(marker,"new hold");
        Rejected(edit.Commit,"hold changed before commit");
        Check(File.ReadAllText(marker)=="new hold"&&baseline.SequenceEqual(File.ReadAllBytes(path)),"preserve newer hold");
        File.WriteAllBytes(marker,prior);
        ls.Interleave=(name,revert)=>File.WriteAllText(marker,"mid-write hold");
        Rejected(edit.Commit,"preference changed inside commit");
        Check(File.ReadAllText(marker)=="mid-write hold"&&baseline.SequenceEqual(File.ReadAllBytes(path)),"newer preference wins under lock");
        bool lockedAtSave=false,lockedAtUndo=false;
        ls.Interleave=(name,revert)=>{
            Rejected(()=>{using(File.OpenWrite(exe)){}}, "write to bound renderer inside profile transaction");
            if(revert)lockedAtUndo=true;else lockedAtSave=true;
        };
        File.WriteAllBytes(marker,prior);edit.Commit();
        var saved=File.ReadAllBytes(path);
        for(int bits=0;bits<32;bits++){
            bool receipt=(bits&16)!=0,matches=(bits&8)!=0,external=(bits&4)!=0,busy=(bits&2)!=0,proof=(bits&1)!=0;
            string expected=busy?"BUSY":!receipt?"UNKNOWN":external||!matches?"CONFLICT":proof?"REVIEW":"UNKNOWN";
            Check(DiagnosticRules.Recovery.Resolve(receipt,matches,external,busy,proof)==expected,"undo evidence "+bits);
        }
        Check(DiagnosticRules.Recovery.Resolve(true,true,null,false,true)=="UNKNOWN"&&
            DiagnosticRules.Recovery.Resolve(true,true,false,null,true)=="UNKNOWN"&&
            ls.ReviewRecovery(true)=="BUSY"&&edit.UndoIssue()==null,"review only with complete undo evidence");
        var savedProfile=SettingsSweep.Identity(path);
        string savedChoice=SettingsSweep.Identity(marker);
        try{
            Lossless.FixtureHelperOpen=true;
            Check(edit.UndoIssue()!=null,"block undo preview while helper is busy");
            Rejected(edit.Undo,"helper opened before undo");
            Check(ls.Saved&&savedProfile==SettingsSweep.Identity(path)&&savedChoice==SettingsSweep.Identity(marker),
                "refused undo preserves choice, profile and receipt");
        }finally{Lossless.FixtureHelperOpen=false;}
        Console.WriteLine("PASS helper launch before preparation, preference staging and undo leaves both files in place");
        Rewrite(exe,delegate{
            Rejected(edit.Undo,"same-stamp change before undo");
            Check(saved.SequenceEqual(File.ReadAllBytes(path))&&prior.SequenceEqual(File.ReadAllBytes(marker))&&ls.Saved,
                "preserve current profile and undo receipt on renderer drift");
        });
        Console.WriteLine("PASS unchanged file ID and timestamp with different bytes blocks preview, commit and undo");
        var altered=(byte[])saved.Clone();altered[altered.Length-1]^=1;
        DateTime stamp=File.GetLastWriteTimeUtc(path);
        File.WriteAllBytes(path,altered);File.SetLastWriteTimeUtc(path,stamp);
        Check(ls.ReviewRecovery(false)=="CONFLICT"&&edit.UndoIssue()!=null&&
            altered.SequenceEqual(File.ReadAllBytes(path)),"read-only undo preview catches same-size same-time drift");
        File.WriteAllBytes(path,saved);
        using(var locked=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.None))
            Check(edit.UndoIssue()!=null,"inaccessible profile holds confirmation");
        var split=new Lossless(path);
        Check(split.OwnedTarget(first)==144&&split.OwnedTarget(second)==240&&split.IsShared(second),"exact shared scope");
        File.AppendAllText(path," ");
        Check(edit.UndoIssue()!=null,"changed profile holds undo before confirmation");
        Rejected(edit.Undo,"undo over external XML");
        Check(File.ReadAllBytes(path).Length==saved.Length+1,"external edit retained");
        File.WriteAllBytes(path,saved);File.WriteAllText(marker,"newer");
        Check(edit.UndoIssue()!=null,"changed choice holds undo before confirmation");
        Rejected(edit.Undo,"undo over external preference");
        File.WriteAllBytes(marker,prior);
        var conflict=Path.Combine(first.Root,"optiscaler.ini");
        File.WriteAllText(conflict,"late");
        try{Rejected(edit.Undo,"undo with competing generator");}finally{File.Delete(conflict);}
        Check(saved.SequenceEqual(File.ReadAllBytes(path)),"failed undo preserves saved profile");
        using(File.Open(exe,FileMode.Open,FileAccess.Write,FileShare.ReadWrite|FileShare.Delete))
            Rejected(edit.Undo,"existing renderer writer at undo");
        Check(ls.Saved&&saved.SequenceEqual(File.ReadAllBytes(path)),"retain retry after renderer contention");
        edit.Undo();
        Check(lockedAtSave&&lockedAtUndo,"manual review held renderer at save and undo");
        using(File.Open(exe,FileMode.Open,FileAccess.Write,FileShare.None)){}
        Console.WriteLine("PASS Reviewed profile pins the renderer for both save and undo, with retry on contention");
        Check(baseline.SequenceEqual(File.ReadAllBytes(path))&&prior.SequenceEqual(File.ReadAllBytes(marker)),"restore exact profile");
        Rejected(edit.Undo,"undo twice");
        Check(edit.UndoIssue()!=null,"spent receipt is not previewed");
        Console.WriteLine("PASS  Undo preview verifies profile bytes, choice, availability and recovery evidence");
        Console.WriteLine("PASS shared preview, preference races, target undo, competing generator and external edits");
    }
    internal static void Run(string home,Game first,Game second,string original){
        string file=Path.Combine(home,"shared-custom.xml");
        var xml=XDocument.Load(original);
        var group=Group(xml);
        var paths=group.Element("Path").Value.Split(';');
        ReviewEdits(home,first,second,original,paths);
        var v4=new XDocument(xml);
        foreach(var p in v4.Descendants("Profile"))p.SetElementValue("FrameGeneration","LSFG4");
        Group(v4).SetElementValue("LSFGSize","BALANCED");
        Group(v4).SetElementValue("LSFG3Target",240);
        v4.Save(file);
        var four=new Lossless(file);
        Check(!four.SharedBlocked&&!four.Custom(first)&&four.OwnedTarget(first)==240&&
            four.Status(first).Contains("LSFG 4 Adaptive")&&four.ProfileLabel(second).Contains("LSFG 4"),"LSFG 4 shared profile");
        four.EditSelected(second,paths[1],144);
        File.WriteAllBytes(file,four.SerializeSettings());
        four=new Lossless(file);
        Check(four.OwnedTarget(second)==144&&four.OwnedTarget(first)==240&&
            XDocument.Load(file).Descendants("FrameGeneration").All(x=>x.Value=="LSFG4"),"v4 target edit");
        four.EditSelected(second,paths[1],240);
        File.WriteAllBytes(file,four.SerializeSettings());
        Check(new Lossless(file).IsShared(second)&&Group(XDocument.Load(file)).Element("LSFGSize").Value=="BALANCED","v4 rejoin");
        Group(v4).Remove();v4.Save(file);
        four=new Lossless(file);
        four.EditSelected(second,paths[1],240);
        File.WriteAllBytes(file,four.SerializeSettings());
        Check(Group(XDocument.Load(file)).Element("FrameGeneration").Value=="LSFG4","new games inherit v4");
        Console.WriteLine("PASS LSFG 4 recognition, Adaptive target edits, shared profile and preserved model");
        group.SetElementValue("LSFG3Target",165);
        group.SetElementValue("DrawFps",false);
        group.SetElementValue("ScalingType","LS1");
        group.SetElementValue("CustomSetting","untouched");
        Func<Lossless> load=delegate{xml.Save(file);return new Lossless(file);};
        var ls=load();
        Check(ls.SharedTarget(240)==165&&ls.OwnedTarget(first)==165,"custom target");
        CheckFallback(home,second,paths[1],file,xml);
        var desktop=new Game{Desktop=true,Exe=paths[1],Root=second.Root,Name="Future"};
        Check(ls.Custom(desktop)&&ls.OwnedPath(desktop)==null&&ls.Enabled(desktop),"desktop cannot own a shared game");
        Rejected(()=>ls.Edit(desktop,paths[1],0,true),"desktop removing shared game");
        Rejected(()=>ls.Edit(first,paths[1],0,true),"wrong game path");
        first.ReadProfile(ls);second.ReadProfile(ls);
        var review=ls.SharedEntries(new[]{first,second,desktop});
        Check(review.Length==2&&review.All(row=>!row.Review&&row.Game!=null),"shared report uses exact scanned paths");
        var held=ls.SharedEntries(new[]{first,second},(g,path)=>g==second?ScalingChoice.Paused:ScalingChoice.Auto);
        Check(held[0].Game==second&&held[0].Review&&held[0].Status=="Auto setup paused"&&!held[1].Review,"manual hold stays visible");
        var pins=ls.SharedEntries(new[]{first,second},(g,path)=>g==second?ScalingChoice.PathChanged:ScalingChoice.PreferExternal);
        Check(pins[0].Status=="Check choice"&&pins[0].Review&&pins[1].Status=="Keeping LSFG"&&!pins[1].Review,"pinned and changed choices");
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
