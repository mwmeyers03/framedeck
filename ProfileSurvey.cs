using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

partial class Lossless {
    // XElement.Element returns only the first occurrence. Audit scalar
    // fields once, before either grouping or exact-path indexing. A second
    // Path must remain visible even if the first points to another game.
    internal const string AmbiguousRule="Lossless Scaling has duplicate or unclear profile fields. Review Auto Scale, the executable filter and frame generation, then press F5.";
    HashSet<XElement> invalidRules;
    List<string> uncertainFilters;
    bool globalUncertainty;
    void CheckProfileFields(){
        if(doc.Root.Elements("GameProfiles").Skip(1).Any()){
            globalUncertainty=true;
            sharedBlocked=true;
        }
        int budget=8192;
        foreach(var row in profiles.Elements("Profile")){
            int seen=0;
            bool invalid=false;
            foreach(var field in row.Elements()){
                int bit;
                switch(field.Name.LocalName){
                    case "Title":bit=1;break;
                    case "Path":bit=2;break;
                    case "AutoScale":
                        bit=4;
                        if(!Equal(field.Value,"true")&&!Equal(field.Value,"false"))invalid=true;
                        break;
                    case "FrameGeneration":bit=8;break;
                    case "LSFG3Mode1":bit=16;break;
                    case "LSFG3Target":bit=32;break;
                    case "ScalingType":bit=64;break;
                    case "DrawFps":bit=128;break;
                    default:continue;
                }
                if((seen&bit)!=0||field.HasElements||field.Name.Namespace!=XNamespace.None)invalid=true;
                seen|=bit;
            }
            if(row!=defaults&&Auto(row)&&String.IsNullOrWhiteSpace(Value(row,"Path")))invalid=true;
            if(!invalid)continue;
            if(invalidRules==null)invalidRules=new HashSet<XElement>();
            invalidRules.Add(row);
            // Explicitly disabled rows cannot authorize a helper or edits.
            // They also cannot turn an unrelated game's launch into a hold.
            var flags=row.Elements().Where(x=>x.Name.LocalName=="AutoScale").ToArray();
            if(flags.Length>0&&flags.All(x=>!x.HasElements&&x.Name.Namespace==XNamespace.None&&Equal(x.Value,"false")))continue;
            if(row==defaults){globalUncertainty=true;continue;}
            var filters=row.Elements().Where(x=>x.Name.LocalName=="Path").ToArray();
            if(filters.Length==0||filters.Any(x=>x.HasElements||String.IsNullOrWhiteSpace(x.Value))){
                globalUncertainty=true;
                continue;
            }
            if(uncertainFilters==null)uncertainFilters=new List<string>();
            foreach(var filter in filters){
                if(uncertainFilters.Count>=32||(budget-=filter.Value.Length)<0){
                    globalUncertainty=true;
                    break;
                }
                uncertainFilters.Add(filter.Value);
            }
        }
    }
    bool AmbiguousAuto(Game g){
        if(globalUncertainty)return true;
        if(uncertainFilters!=null)foreach(string filter in uncertainFilters)
            if(MatchFilter(filter,g))return true;
        return false;
    }
    void RequireClearFields(){
        if(globalUncertainty||invalidRules!=null)throw new IOException(AmbiguousRule);
    }
    // Only index exact absolute filters. Every free-form filter still
    // participates, as does a matching title even at an obsolete path.
    // Merge by XML order so nested roots and competing rules retain priority.
    sealed class RuleIndex {
        sealed class Row {
            internal string Path;
            internal int Order;
            internal XElement Profile;
        }
        static readonly StringComparer Paths=StringComparer.OrdinalIgnoreCase;
        readonly Row[] exact;
        readonly List<Row> other=new List<Row>();
        readonly ILookup<string,Row> titles;
        internal RuleIndex(XElement[] profiles){
            var paths=new List<Row>();
            for(int i=0;i<profiles.Length;i++){
                var row=new Row{Profile=profiles[i],Path=Value(profiles[i],"Path"),Order=i};
                if(ExactFile(row.Path))paths.Add(row);else other.Add(row);
            }
            exact=paths.OrderBy(r=>r.Path,Paths).ToArray();
            titles=exact.ToLookup(r=>Value(r.Profile,"Title"),Paths);
        }
        internal IEnumerable<XElement> Select(string root,string title){
            var prefix=root.TrimEnd('\\')+"\\";
            int lo=0,hi=exact.Length;
            while(lo<hi){
                int mid=(lo+hi)/2;
                if(Paths.Compare(exact[mid].Path,prefix)<0)lo=mid+1;
                else hi=mid;
            }
            var matches=new List<Row>(other);
            for(int i=lo;i<exact.Length&&InRoot(exact[i].Path,root);i++)matches.Add(exact[i]);
            foreach(var row in titles[title])if(!InRoot(row.Path,root))matches.Add(row);
            matches.Sort((a,b)=>a.Order.CompareTo(b.Order));
            foreach(var row in matches)yield return row.Profile;
        }
    }
    RuleIndex index;
    bool survey;
    // Set only after a shared rule has expanded successfully. It is never
    // set for an editable reader, an empty profile list or an uncertain group.
    internal bool SharedOnly {get;private set;}
    internal bool WouldGroup(IEnumerable<Game> games,int target){
        if(!survey)throw new InvalidOperationException("Grouping preview requires a read-only survey.");
        return GroupCandidates(games,target).Count!=0;
    }
    internal static Lossless Survey(string file){return Survey(file,ReadSettings(file));}
    static Lossless Survey(string file,byte[] bytes){
        var view=new Lossless(file,bytes);
        view.survey=true;
        view.doc.Changing+=delegate{throw new InvalidOperationException("An inspection snapshot cannot be edited.");};
        if(!view.sharedBlocked){
            var rows=view.profiles.Elements("Profile").Skip(1).ToArray();
            view.SharedOnly=rows.Length!=0&&rows.All(Shared);
            if(rows.Length>=8)view.index=new RuleIndex(rows);
        }
        return view;
    }
    IEnumerable<XElement> ForGame(Game game,string extra=null){
        // Match() also accepts a literal title or an out-of-root executable.
        // Prefer a full scan for those exceptional inputs.
        if(index==null||game==null||game.Deferred||String.IsNullOrEmpty(game.Root)||
            game.Name!=null&&game.Name.Contains("\\")||
            game.Exe!=null&&!InRoot(game.Exe,game.Root)||extra!=null&&!InRoot(extra,game.Root))
            return profiles.Elements("Profile").Skip(1);
        return index.Select(game.Root,Title(game));
    }

    internal bool SmallSurvey {get{return survey&&initial.Length<=262144&&!sharedBlocked&&SurveyCache.SmallTree(doc);}}
    // Capture once, then give each inventory reader its own XML and index.
    // No second disk read, mutable survey or saved permission crosses threads.
    internal Func<Lossless> SurveyFactory(){
        if(!SmallSurvey)throw new InvalidOperationException("Expected a small inventory survey.");
        return ()=>Survey(path,initial);
    }
    // Private to one inventory worker. Re-read the actual bytes under the
    // normal path, size and sharing checks on every pass. Cache no games,
    // renderer evidence, choices, launch permission or repair decisions.
    internal sealed class SurveyCache {
        Lossless last;
        internal static bool SmallTree(XDocument document){
            int remaining=32768;
            foreach(var node in document.DescendantNodes()){
                if(--remaining<0)return false;
                var element=node as XElement;
                if(element!=null)foreach(var attribute in element.Attributes())if(--remaining<0)return false;
            }
            return true;
        }
        internal void Clear(){last=null;}
        static bool SameBytes(byte[] first,byte[] second){
            if(first.Length!=second.Length)return false;
            for(int i=0;i<first.Length;i++)if(first[i]!=second[i])return false;
            return true;
        }
        internal Lossless Read(string file){
            var previous=last;
            last=null;
            var bytes=ReadSettings(file);
            if(previous!=null&&previous.path==file&&SameBytes(previous.initial,bytes))return last=previous;
            var value=Survey(file,bytes);
            if(value.SmallSurvey)
                last=value;
            return value;
        }
    }
}
