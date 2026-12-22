using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text;
using System.Security.Cryptography;

// Display names and an optional queue position only. No launch or setup evidence.
// Bound to the user's watch scope. Partial or stale snapshots never offer Play.
static class IndexPreview {
    internal const string FileName="play-index-v1.bin";
    static readonly object gate=new object();
    static readonly byte[] purpose=Encoding.UTF8.GetBytes("FrameDeck search preview v1");
    internal static string Scope(string common,IEnumerable<string> roots,bool stores){
        string library=Path.GetFullPath(Path.Combine(common,@"..\libraryfolders.vdf"));
        string revision="absent";
        try{
            var info=new FileInfo(library);
            if(info.Exists){
                if(info.Length>1048576||!SteamInstall.Regular(library))return null;
                Game.CheckPath(info.DirectoryName);
                revision=RuntimeSet.Hash(library);
            }
        }catch(Exception ex){if(Game.DiskFault(ex))throw;return null;}
        return TrialOutput.Digest("names-v2",common.ToUpperInvariant(),stores.ToString(),revision,
            String.Join("|",roots.Select(x=>x.ToUpperInvariant()).OrderBy(x=>x,StringComparer.Ordinal)));
    }
    static bool Valid(string name){
        return !String.IsNullOrWhiteSpace(name)&&name.Length<=200&&!name.Any(Char.IsControl);
    }
    // Older builds ignore a versioned queue header and rebuild their disposable
    // preview. The name rows and their display order are unchanged.
    const string WalkTag="|first-walk-v1|";
    const string GroupTag="|walks-v2|";
    // A different tag prevents an old name-only hint from moving a
    // mixed queue without evidence that its local group finished later.
    const string MixedTag="|mixed-walk-v1|";
    internal const int WalkLimit=3;
    internal static IEnumerable<Game> LongWalks(IEnumerable<Game> visible){
        var candidates=visible.Where(g=>g.WalkFolders>0&&g.WalkTicks>0&&g.Launcher==null).OrderByDescending(g=>g.WalkTicks).ToArray();
        if(candidates.Length<12)yield break;
        // Only the system queue can move. Slow checks on other drives
        // must not crowd all three useful positions out of the preview.
        var local=candidates.Where(g=>Catalog.SystemWalk(g)==true).ToArray();
        if(local.Length>=12)candidates=local;
        long middle=candidates[candidates.Length/2].WalkTicks;
        foreach(var g in candidates.Take(WalkLimit)){
            if(g.WalkTicks/4<middle)yield break;
            if(g.WalkFolders>=64||g.WalkEntries>=4096)yield return g;
        }
    }
    internal static string Header(string scope,string[] names,Game[] visible,bool mixed=false){
        if(names.Length<12)return scope;
        var slots=new List<string>();
        foreach(var g in LongWalks(visible)){
            int slot=Array.IndexOf(names,g.Name);
            if(slot<0||visible.Count(x=>String.Equals(x.Name,g.Name,StringComparison.OrdinalIgnoreCase))!=1)continue;
            slots.Add(slot.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        if(slots.Count==0)return scope;
        if(mixed)return scope+MixedTag+slots[0];
        return scope+(slots.Count==1?WalkTag:GroupTag)+String.Join(",",slots);
    }
    internal static bool DecodeHeader(string header,string scope,string[] names,out string[] walks){
        walks=null;
        if(header==scope)return true;
        string one=scope+WalkTag,group=scope+GroupTag;
        if(header.StartsWith(scope+MixedTag,StringComparison.Ordinal))one=scope+MixedTag;
        bool many=header.StartsWith(group,StringComparison.Ordinal);
        if(!many&&!header.StartsWith(one,StringComparison.Ordinal))return false;
        string key=header.Substring(many?group.Length:one.Length);
        if(names.Length<12||key.Length>WalkLimit*4-1)return false;
        var keys=key.Split(',');
        if(many?keys.Length<2||keys.Length>WalkLimit:keys.Length!=1)return false;
        var ci=System.Globalization.CultureInfo.InvariantCulture;
        var result=new List<string>();
        foreach(string token in keys){
            int slot;
            if(token.Length>3||!Int32.TryParse(token,System.Globalization.NumberStyles.None,ci,out slot)||
                slot<0||slot>=names.Length||slot.ToString(ci)!=token||
                result.Contains(names[slot],StringComparer.OrdinalIgnoreCase))return false;
            result.Add(names[slot]);
        }
        walks=result.ToArray();
        return true;
    }
    internal static string[] Read(string home,string scope,DateTime now,ScanRun queue=null,Receipt receipt=null){
        if(receipt!=null)receipt.Reset();
        if(scope==null)return null;
        try{
            string path=Path.Combine(home,FileName);
            if(!SteamInstall.Regular(path)||new FileInfo(path).Length>524288)return null;
            var consent=PlayShelf.Load(home);
            if(!consent.Remember)return null;
            var verifyConsent=consent.Audit(home);
            Game.CheckPath(home);
            using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete)){
                if(file.Length>524288)return null;
                var data=new BinaryReader(file).ReadBytes((int)file.Length);
                var plain=ProtectedData.Unprotect(data,purpose,DataProtectionScope.CurrentUser);
                var rows=new UTF8Encoding(false,true).GetString(plain).Split('\n');
                long ticks;
                if(rows.Length<3||rows.Length>1002||!long.TryParse(rows[1],out ticks)||
                    ticks>now.Ticks||ticks<now.AddDays(-2).Ticks)return null;
                var names=rows.Skip(2).ToArray();
                string[] walks;
                if(!names.All(Valid)||!DecodeHeader(rows[0],scope,names,out walks))return null;
                verifyConsent();
                if(receipt!=null)receipt.Record(home,rows[0],names,ticks);
                if(queue!=null&&walks!=null)queue.SuggestOrder(walks,rows[0].StartsWith(scope+MixedTag,StringComparison.Ordinal));
                return names;
            }
        }catch(Exception ex){if(Game.DiskFault(ex))throw;return null;}
    }
    // Lives for a single startup. This can suppress a write only. It cannot
    // establish what is on disk now, authorize a launch or extend the expiry.
    internal sealed class Receipt {
        string previous;
        long at;
        internal bool Skipped {get;private set;}
        internal void Reset(){previous=null;at=0;Skipped=false;}
        internal void Record(string home,string header,string[] names,long ticks){
            previous=TrialOutput.Digest(home,header,String.Join("\n",names));
            at=ticks;
        }
        internal bool CanSkip(string home,string header,string titles,DateTime now,Receipt receipt=null){
            Skipped=previous!=null&&now.Ticks>=at&&now.Ticks-at<TimeSpan.TicksPerHour*12&&
                previous==TrialOutput.Digest(home,header,titles);
            previous=null;
            return Skipped;
        }
    }
    internal static void Save(string home,string scope,IEnumerable<Game> games,DateTime now,Receipt receipt=null,bool mixed=false){
        if(scope==null)return;
        var visible=games.Where(g=>SetupResult.Include(g)&&!g.Deferred&&!g.Desktop&&!g.BrowseOnly&&
            !g.Incomplete&&!g.Ambiguous&&g.Install!=null&&Valid(g.Name)).ToArray();
        var names=visible.Select(g=>g.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(1000).ToArray();
        if(names.Length==0){Clear(home);return;}
        try{
            string header=Header(scope,names,visible,mixed),titles=String.Join("\n",names);
            if(receipt!=null&&receipt.CanSkip(home,header,titles,now))return;
            var plain=Encoding.UTF8.GetBytes(header+"\n"+now.Ticks+"\n"+titles);
            if(plain.Length>500000)return;
            var data=ProtectedData.Protect(plain,purpose,DataProtectionScope.CurrentUser);
            lock(gate){
                Game.CheckPath(home);
                var consent=PlayShelf.Load(home);
                if(!consent.Remember)return;
                var verifyConsent=consent.Audit(home);
                string path=Path.Combine(home,FileName),tmp=path+"."+Guid.NewGuid().ToString("N");
                try{
                    using(var f=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                        f.Write(data,0,data.Length);
                    using(var lease=consent.HasSnapshot?consent.Guard(home,true):null){
                        if(lease==null)verifyConsent();
                        if(!Game.Exists(path))File.Move(tmp,path);
                        else if(SteamInstall.Regular(path))File.Replace(tmp,path,null);
                    }
                }finally{if(File.Exists(tmp))File.Delete(tmp);}
            }
        }catch(Exception ex){if(Game.DiskFault(ex))throw;}
    }
    internal static void Clear(string home){
        try{
            lock(gate){
                var file=Path.Combine(home,FileName);
                Game.CheckPath(home);
                if(SteamInstall.Regular(file))File.Delete(file);
            }
        }catch(Exception ex){if(Game.DiskFault(ex))throw;}
    }
}

sealed partial class ScanRun {
    bool previewRetired;
    string[] cached=new string[0];
    internal void Cached(string[] snapshot){
        if(snapshot==null||snapshot.Length==0)return;
        lock(gate)if(!previewRetired&&!failedStart&&stage=="Reading library indexes"&&names.Length==0)cached=snapshot;
    }
    // An explicit refresh has the previous installation identities in memory.
    // Keep these separate from the name-only startup preview and never save them.
    KeyValuePair<string,string>[] repeat;
    bool mixedRefresh,mixedPreview;
    internal void SuggestRefresh(List<Game> previous,bool enabled,bool mixed=false){
        if(!enabled||previous==null||previous.Count<12)return;
        var hints=IndexPreview.LongWalks(previous.Where(g=>g!=null&&!g.Deferred&&!g.Desktop&&
                !g.BrowseOnly&&!g.Ambiguous&&!g.Incomplete&&g.Install!=null&&SetupResult.Include(g)))
            .Where(g=>Catalog.MatchWalk(previous,g.Name)==g&&!String.IsNullOrWhiteSpace(g.Install.Build))
            .Select(g=>new KeyValuePair<string,string>(g.Name,g.Install.Key)).ToArray();
        lock(gate)if(!previewRetired&&!failedStart&&hints.Length!=0){repeat=hints;mixedRefresh=mixed;}
    }
    internal string[] TakeRefresh(List<Game> current,bool mixed=false){
        KeyValuePair<string,string>[] prior;
        lock(gate){
            prior=repeat;repeat=null;
            if(previewRetired||failedStart||prior==null||mixed&&!mixedRefresh)return null;
        }
        return prior.Where(pair=>{
            var game=Catalog.MatchWalk(current,pair.Key);
            return game!=null&&!String.IsNullOrWhiteSpace(game.Install.Build)&&game.Install.Key==pair.Value;
        }).Select(pair=>pair.Key).ToArray();
    }
    string[] suggestedWalks;
    internal void SuggestWalk(params string[] names){SuggestOrder(names,false);}
    internal void SuggestOrder(string[] names,bool mixed){
        lock(gate)if(!previewRetired&&!failedStart){suggestedWalks=names;mixedPreview=mixed;}
    }
    internal string[] TakeWalks(bool mixed=false){
        lock(gate){
            var names=suggestedWalks;
            suggestedWalks=null;
            return previewRetired||failedStart||mixed&&!mixedPreview?null:names;
        }
    }
    internal void RetireCache(){lock(gate){previewRetired=true;repeat=null;suggestedWalks=null;cached=new string[0];}}
}
