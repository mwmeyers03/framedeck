using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

partial class Lossless {
    // The single expanded shared group contains only exact, distinct paths.
    // Keep *all* other rules, including overlaps and custom window filters,
    // in their original order. No filesystem lookups are made by the index.
    sealed class SharedIndex {
        sealed class Member {
            internal string Path;
            internal int Order;
            internal XElement Row;
        }
        readonly XElement[] before,after;
        readonly Member[] sorted;
        static readonly StringComparer Paths=StringComparer.OrdinalIgnoreCase;
        internal SharedIndex(XElement[] rows,int first,int count){
            before=rows.Take(first).ToArray();
            after=rows.Skip(first+count).ToArray();
            sorted=rows.Skip(first).Take(count).Select((row,i)=>new Member{
                Row=row,Order=i,Path=Value(row,"Path")
            }).OrderBy(m=>m.Path,Paths).ToArray();
        }
        internal IEnumerable<XElement> Select(string root){
            foreach(var row in before)yield return row;
            var prefix=root.TrimEnd('\\')+"\\";
            int lo=0,hi=sorted.Length;
            while(lo<hi){
                int mid=(lo+hi)/2;
                if(Paths.Compare(sorted[mid].Path,prefix)<0)lo=mid+1;
                else hi=mid;
            }
            int end=lo;
            while(end<sorted.Length&&sorted[end].Path.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))end++;
            if(end==lo+1)yield return sorted[lo].Row;
            else if(end>lo){
                // Nested games and several renderers under one root must not
                // change which filter wins when sorted for lookup.
                var matches=new Member[end-lo];
                Array.Copy(sorted,lo,matches,0,matches.Length);
                foreach(var m in matches.OrderBy(x=>x.Order))yield return m.Row;
            }
            foreach(var row in after)yield return row;
        }
    }
    SharedIndex index;
    bool survey;
    internal static Lossless Survey(string file){return Survey(file,ReadSettings(file));}
    static Lossless Survey(string file,byte[] bytes){
        var view=new Lossless(file,bytes);
        view.survey=true;
        view.doc.Changing+=delegate{throw new InvalidOperationException("An inspection snapshot cannot be edited.");};
        if(!view.sharedBlocked){
            var rows=view.profiles.Elements("Profile").Skip(1).ToArray();
            int first=Array.FindIndex(rows,Shared);
            if(first>=0){
                int count=rows.Skip(first).TakeWhile(Shared).Count();
                if(count>=8)view.index=new SharedIndex(rows,first,count);
            }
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
        return index.Select(game.Root);
    }

    // Private to one inventory worker. Re-read the actual bytes under the
    // normal path, size and sharing checks on every pass. Cache no games,
    // renderer evidence, choices, launch permission or repair decisions.
    internal sealed class SurveyCache {
        Lossless last;
        static bool SmallTree(XDocument document){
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
            if(bytes.Length<=262144&&!value.sharedBlocked&&SmallTree(value.doc))
                last=value;
            return value;
        }
    }
}
