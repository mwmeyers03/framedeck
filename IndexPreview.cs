using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text;
using System.Security.Cryptography;

// Only display names. No executable, id, flags, paths, routes or permissions.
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
    internal static string[] Read(string home,string scope,DateTime now){
        if(scope==null)return null;
        try{
            string path=Path.Combine(home,FileName);
            if(!SteamInstall.Regular(path)||new FileInfo(path).Length>524288||!PlayShelf.Load(home).Remember)return null;
            Game.CheckPath(home);
            using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete)){
                if(file.Length>524288)return null;
                var data=new BinaryReader(file).ReadBytes((int)file.Length);
                var plain=ProtectedData.Unprotect(data,purpose,DataProtectionScope.CurrentUser);
                var rows=new UTF8Encoding(false,true).GetString(plain).Split('\n');
                long ticks;
                if(rows.Length<3||rows.Length>1002||rows[0]!=scope||!long.TryParse(rows[1],out ticks)||
                    ticks>now.Ticks||ticks<now.AddDays(-2).Ticks)return null;
                var names=rows.Skip(2).ToArray();
                return names.All(Valid)?names:null;
            }
        }catch(Exception ex){if(Game.DiskFault(ex))throw;return null;}
    }
    internal static void Save(string home,string scope,IEnumerable<Game> games,DateTime now){
        if(scope==null)return;
        var names=games.Where(g=>SetupResult.Include(g)&&!g.Deferred&&!g.Desktop&&!g.BrowseOnly&&
            !g.Incomplete&&!g.Ambiguous&&g.Install!=null&&Valid(g.Name)).Select(g=>g.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(1000).ToArray();
        if(names.Length==0){Clear(home);return;}
        try{
            var plain=Encoding.UTF8.GetBytes(scope+"\n"+now.Ticks+"\n"+String.Join("\n",names));
            if(plain.Length>500000)return;
            var data=ProtectedData.Protect(plain,purpose,DataProtectionScope.CurrentUser);
            lock(gate){
                Game.CheckPath(home);
                if(!PlayShelf.Load(home).Remember)return;
                string path=Path.Combine(home,FileName),tmp=path+"."+Guid.NewGuid().ToString("N");
                try{
                    using(var f=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                        f.Write(data,0,data.Length);
                    if(!Game.Exists(path))File.Move(tmp,path);
                    else if(SteamInstall.Regular(path))File.Replace(tmp,path,null);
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
    string[] cached=new string[0];
    internal void Cached(string[] snapshot){
        if(snapshot==null||snapshot.Length==0)return;
        lock(gate)if(stage=="Reading library indexes"&&names.Length==0)cached=snapshot;
    }
    internal void RetireCache(){lock(gate)cached=new string[0];}
}
