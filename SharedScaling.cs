using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;

// Lossless Scaling accepts a semicolon-separated list of full paths. Expand
// only our own shared rule in memory so all ordinary edits remain per game.
partial class Lossless {
    internal const string SharedTitle="FrameDeck - Games";
    bool sharedBlocked;
    internal bool SharedBlocked {get{return sharedBlocked;}}
    // Compare saved strings only. Never resolve paths on excluded or offline drives.
    static bool InRoot(string file,string root){
        return !String.IsNullOrEmpty(root)&&file.StartsWith(root.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase);
    }
    static bool Shared(XElement p){return p!=null&&Value(p,"Title")==SharedTitle;}
    static bool ExactFile(string item){
        return item.Length<=512&&Regex.IsMatch(item,@"^[A-Za-z]:\\[^:*?""<>|;/\x00-\x1F]+\.exe$",RegexOptions.IgnoreCase)&&
            item.Substring(3).Split('\\').All(part=>part.Length>0&&part.Trim()==part&&!part.EndsWith("."));
    }
    static bool SameSettings(XElement a,XElement b){
        return SettingsOnly(a).ToString(SaveOptions.DisableFormatting)==SettingsOnly(b).ToString(SaveOptions.DisableFormatting);
    }
    static XElement SettingsOnly(XElement p){
        var copy=new XElement(p);
        copy.Elements("Title").Remove();copy.Elements("Path").Remove();
        copy.ReplaceNodes(copy.Elements().OrderBy(e=>e.Name.ToString(),StringComparer.Ordinal).ToArray());
        return copy;
    }
    void ExpandShared(){
        var groups=profiles.Elements("Profile").Skip(1).Where(Shared).ToArray();
        if(groups.Length==0)return;
        sharedBlocked=true;
        var group=groups[0];
        int target;
        if(globalUncertainty||invalidRules!=null&&invalidRules.Contains(group))return;
        if(groups.Length!=1||!Auto(group)||group.Elements().Any(e=>e.HasElements)||
            group.Elements().GroupBy(e=>e.Name).Any(s=>s.Count()!=1)||
            !SupportedFG(group)||Value(group,"LSFG3Mode1")!="ADAPTIVE"||
            !Int32.TryParse(Value(group,"LSFG3Target"),out target)||target<30||target>600)return;
        string raw=Value(group,"Path");
        if(raw.Count(c=>c==';')>=2048)return;
        var files=raw.Split(';').Select(p=>p.Trim()).ToArray();
        if(files.Any(f=>!ExactFile(f))||files.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=files.Length)return;
        // Bound both the number of XML nodes and the combined template size.
        // Remove the long list once, before cloning the per-game template.
        var template=new XElement(group);
        template.SetElementValue("Path","");
        if((long)template.Elements().Count()*files.Length>262144||
            (long)template.ToString(SaveOptions.DisableFormatting).Length*files.Length>8388608)return;
        foreach(string file in files){
            var entry=new XElement(template);
            entry.SetElementValue("Path",file);
            group.AddBeforeSelf(entry);
        }
        group.Remove();sharedBlocked=false;
    }
    internal bool StaleShared(Game g){
        return !sharedBlocked&&!g.Deferred&&!g.Desktop&&g.Install!=null&&!g.Incomplete&&!g.Ambiguous&&
            ForGame(g).Any(p=>Shared(p)&&InRoot(Value(p,"Path"),g.Root)&&
                g.ScannedBinary(Value(p,"Path"))==null);
    }
    internal bool IsShared(Game g){return !sharedBlocked&&Shared(Own(g));}
    XElement SharedTemplate(){
        return sharedBlocked?null:profiles.Elements("Profile").Skip(1).FirstOrDefault(Shared);
    }
    internal int SharedTarget(int display){
        var group=SharedTemplate();int rate;
        return group!=null&&Int32.TryParse(Value(group,"LSFG3Target"),out rate)&&rate>=30&&rate<=600?rate:display;
    }
    internal bool MatchesRules(Lossless other){
        // Compare the individual entries after re-expanding the serialized
        // filters. Profile order can change, but no game or setting can vanish.
        return Rules().SequenceEqual(other.Rules());
    }
    IEnumerable<string> Rules(){
        return profiles.Elements("Profile").Select(p=>Shared(p)?Value(p,"Path")+"|"+SettingsOnly(p).ToString(SaveOptions.DisableFormatting):p.ToString(SaveOptions.DisableFormatting)).OrderBy(v=>v,StringComparer.Ordinal);
    }
    // Preview against the survey's immutable index. Only an editable reader
    // may apply a plan, and it computes its own from the newly opened file.
    HashSet<XElement> GroupCandidates(IEnumerable<Game> games,int target){
        var merge=new HashSet<XElement>();
        if(invalidRules!=null||sharedBlocked||Auto(defaults)||target<30||target>600)return merge;
        var sample=SharedTemplate();
        if(sample==null){
            sample=new XElement(defaults);
            sample.SetElementValue("AutoScale",true);sample.SetElementValue("ScalingType","Off");
            SelectFG(sample);sample.SetElementValue("LSFG3Mode1","ADAPTIVE");
            sample.SetElementValue("LSFG3Target",target);sample.SetElementValue("DrawFps",true);
        }
        // Count each profile once even if the inventory includes duplicate rows.
        foreach(var g in games){
            if(g.AutomaticSetupStopped||!g.AutoScaleScope||g.BrowseOnly||g.Deferred||g.Root==null||g.Ambiguous||g.Incomplete||g.Desktop)continue;
            var p=Own(g);
            if(p==null||Shared(p)||p.Elements("Path").Count()!=1||p.Elements("Title").Count()!=1||
                !SameSettings(sample,p)||!ExactFile(Value(p,"Path"))||Overlaps(g,Value(p,"Path"))||
                g.ScannedBinary(Value(p,"Path"))==null)continue;
            merge.Add(p);
        }
        if(merge.Count+profiles.Elements("Profile").Skip(1).Count(Shared)>2048)merge.Clear();
        return merge;
    }

    internal int GroupIdentical(IEnumerable<Game> games,int target){
        if(survey)throw new InvalidOperationException("Cannot group rules in a read-only survey.");
        var merge=GroupCandidates(games,target);
        foreach(var p in merge)p.SetElementValue("Title",SharedTitle);
        return merge.Count;
    }
    internal byte[] SerializeSettings(){
        RequireClearFields();
        var output=new XDocument(doc);
        var rows=output.Root.Element("GameProfiles").Elements("Profile").Skip(1).Where(Shared).ToArray();
        if(!sharedBlocked&&rows.Length>1){
            var paths=rows.Select(p=>Value(p,"Path")).ToArray();
            if(paths.Length>2048||paths.Any(p=>!ExactFile(p))||paths.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=paths.Length||
                rows.Skip(1).Any(p=>!SameSettings(rows[0],p)))throw new IOException("Conflicting shared Auto Scale rules. Original preserved.");
            rows[0].SetElementValue("Path",String.Join(";",paths));
            foreach(var p in rows.Skip(1))p.Remove();
        }
        using(var data=new MemoryStream()){output.Save(data);return data.ToArray();}
    }
}
