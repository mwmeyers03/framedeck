using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

partial class Lossless {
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
    internal bool WouldGroup(IEnumerable<Game> games,int target){
        if(!survey)throw new InvalidOperationException("Grouping preview requires a read-only survey.");
        return new Lossless(path,initial).GroupIdentical(games,target)>0;
    }
    internal static Lossless Survey(string file){return Survey(file,ReadSettings(file));}
    static Lossless Survey(string file,byte[] bytes){
        var view=new Lossless(file,bytes);
        view.survey=true;
        view.doc.Changing+=delegate{throw new InvalidOperationException("An inspection snapshot cannot be edited.");};
        if(!view.sharedBlocked){
            var rows=view.profiles.Elements("Profile").Skip(1).ToArray();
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
        internal Lossless Read(string file){
            var previous=last;
            last=null;
            var bytes=ReadSettings(file);
            if(previous!=null&&previous.path==file&&previous.initial.SequenceEqual(bytes))return last=previous;
            var value=Survey(file,bytes);
            if(value.SmallSurvey)
                last=value;
            return value;
        }
    }
}
