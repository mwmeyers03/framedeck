using System;
using System.IO;
using System.Linq;
using System.Text;

enum ScalingChoice { Auto, Paused, PreferExternal, PathChanged, PreferGame }

static partial class AutoInstall {
    // A choice occupies the existing skip file. Every old build and every
    // installer still sees a hold. Only the focus handler can use the exception.
    const string Preferred="FrameDeck / Keep LSFG v1\n";
    static readonly byte[] GameBytes=Encoding.UTF8.GetBytes("FrameDeck / Use in-game generation v1");
    static readonly byte[] PauseBytes=Encoding.UTF8.GetBytes("Removed manually. Use Install to include this title again.");
    static string HoldPath(string home,Game g){
        if(String.IsNullOrEmpty(g.AppId)||g.AppId.Length>32||!g.AppId.All(c=>c>='0'&&c<='9'))
            throw new IOException("Unknown game ID.");
        return Path.Combine(home,"skip-"+g.AppId+".txt");
    }
    // Missing means automatic. Unreadable, malformed and older files stay paused.
    static byte[] ReadChoice(string file){
        FileAttributes flags;
        try{flags=File.GetAttributes(file);}
        catch(FileNotFoundException){return null;}
        catch(DirectoryNotFoundException){return null;}
        if((flags&(FileAttributes.Directory|FileAttributes.ReparsePoint|FileAttributes.Offline|FileAttributes.System))!=0)
            throw new IOException("Check the game preference file.");
        Game.CheckPath(Path.GetDirectoryName(file));
        using(var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete)){
            if(stream.Length>1024)throw new IOException("Unexpected game preference size.");
            using(var reader=new BinaryReader(stream))return reader.ReadBytes((int)stream.Length);
        }
    }
    public static bool Held(string home,Game g){
        try{File.GetAttributes(HoldPath(home,g));return true;}
        catch(FileNotFoundException){return false;}
        catch(DirectoryNotFoundException){return false;}
        catch(IOException ex){if(Game.DiskFault(ex))throw;return true;}
        catch(UnauthorizedAccessException){return true;}
    }
    // Undoing a preference must not switch generators, remove a loader or
    // erase an existing "Prefer game" or "Keep LSFG" choice.
    static readonly byte[] GraphicsPause=Encoding.UTF8.GetBytes("FrameDeck / leave this game's DLSS FG setting alone / v1");
    internal static bool GraphicsHeld(string home,Game g){
        try{return ReadChoice(HoldPath(home,g)+".graphics")!=null;}
        catch(IOException ex){if(Game.DiskFault(ex))throw;return true;}
        catch(UnauthorizedAccessException){return true;}
    }
    internal static void HoldGraphics(string home,Game g,bool hold){
        string file=HoldPath(home,g)+".graphics";
        var before=ReadChoice(file);
        if(before!=null&&!before.SequenceEqual(GraphicsPause))throw new IOException("Unrecognized graphics preference. Automatic edits remain paused.");
        if((before!=null)!=hold)ReplaceChoice(file,before,hold?GraphicsPause:null);
    }
    static string Binding(Game g,string exe){
        var install=g.Install??g.QueuedForScaling;
        if(install==null||install.Id!=g.AppId||g.Info.Id!=g.AppId||g.Ambiguous||g.Deferred||g.Incomplete||
           g.Desktop||g.Root==null||!String.Equals(g.Root,install.Root,StringComparison.OrdinalIgnoreCase)||
           String.IsNullOrEmpty(exe)||g.ScannedBinary(exe)==null)return null;
        // Keep a choice through a build update, never through a moved executable.
        return Preferred+TrialOutput.Digest(g.AppId,g.Platform,install.Launcher==null?null:install.Launcher.Id,
            g.Root.ToUpperInvariant(),exe.ToUpperInvariant());
    }
    internal static ScalingChoice Choice(string home,Game g,string exe){
        try{
            byte[] saved=ReadChoice(HoldPath(home,g));
            return DecodeChoice(saved,g,exe);
        }catch(IOException ex){if(Game.DiskFault(ex))throw;}
        catch(UnauthorizedAccessException){}
        return ScalingChoice.Paused;
    }
    static ScalingChoice DecodeChoice(byte[] saved,Game g,string exe){
        if(saved==null)return ScalingChoice.Auto;
        if(saved.SequenceEqual(GameBytes))return ScalingChoice.PreferGame;
        var text=Encoding.UTF8.GetString(saved);
        if(text.Length!=Preferred.Length+64||!text.StartsWith(Preferred,StringComparison.Ordinal)||
            text.Skip(Preferred.Length).Any(c=>!"0123456789ABCDEF".Contains(c)))return ScalingChoice.Paused;
        return text==Binding(g,exe)?ScalingChoice.PreferExternal:ScalingChoice.PathChanged;
    }
    internal static bool CanUseGame(Game g){
        return g!=null&&!g.BrowseOnly&&!g.Desktop&&!g.Deferred&&!g.Ambiguous&&!g.Incomplete&&!g.RecompCrash&&
            !g.HasEncore&&!g.ListedManaged&&!g.RestoreOriginals&&g.Install!=null&&g.Install.Id==g.AppId&&
            g.Info.Id==g.AppId&&!String.IsNullOrEmpty(g.AppId)&&g.AppId.All(c=>c>='0'&&c<='9')&&
            (g.FoundFG||g.Info.Multiplayer||g.Info.Protected||g.Blocked||g.External!="");
    }
    internal static void UseGame(string home,Game g){
        if(!CanUseGame(g)||Package.Managed(g)||RuntimeSet.Active(g)||Encore.Managed(g))
            throw new IOException("Review the existing generator first.");
        g.Install.RequireCurrent(g);
        string exe=g.Scaling==null?g.Exe:g.Scaling.File;
        using(var session=new Router.Session()){
            var ls=File.Exists(Lossless.FileName)?new Lossless(Lossless.FileName):null;
            if(ls!=null&&(ls.Custom(g)||ls.SharedBlocked||ls.StaleShared(g)))
                throw new IOException("Check your custom or overlapping Lossless Scaling rules first.");
            if(ls!=null&&ls.OwnedPath(g)!=null){
                if(g.Scaling==null||!String.Equals(ls.OwnedPath(g),exe,StringComparison.OrdinalIgnoreCase)||
                    g.ScannedBinary(exe)==null||ls.InspectLink(g).Stamp!=g.Scaling.Stamp)
                    throw new IOException("The game filter changed. Rescan before switching.");
                Lossless.CheckExe(g,exe);
                session.Pause();
                g.Install.RequireCurrent(g);
                Lossless.CheckExe(g,exe);
                ls.RequireUnchanged();
                ls.Edit(g,exe,0,true);
                if(ls.Enabled(g))throw new IOException("Another Auto Scale rule matches this game.");
                SaveManual(home,g,ls,exe,true,ls.Save,true);
            }else{
                if(g.External!=""||ls!=null&&ls.Enabled(g))throw new IOException("Check the current Auto Scale rules first.");
                string file=HoldPath(home,g);
                ReplaceChoice(file,BeforeEdit(file),GameBytes);
            }
        }
    }
    internal static bool CanKeep(string home,Game g){
        var link=g.Scaling;
        return g.Install!=null&&!g.BrowseOnly&&!g.Deferred&&!g.RecompCrash&&!g.HasEncore&&
            !g.ListedManaged&&!g.RestoreOriginals&&link!=null&&link.Target>=30&&link.Target<=600&&
            !Held(home,g)&&AllowsFocus(home,g,link);
    }
    // Pin an existing verified rule without closing the helper or editing XML.
    internal static void Keep(string home,Game g,Lossless settings){
        if(!CanKeep(home,g)||settings.Custom(g))
            throw new IOException("Check the saved profile and automatic setup before keeping LSFG.");
        var shown=g.Scaling;
        var now=settings.InspectLink(g);
        string binding=Binding(g,shown.File);
        if(binding==null||now.Issue!=""||now.Target!=shown.Target||now.Stamp!=shown.Stamp||
            now.ExternalOnly!=shown.ExternalOnly||now.NeedsProof!=shown.NeedsProof||
            !String.Equals(shown.File,now.File,StringComparison.OrdinalIgnoreCase))
            throw new IOException("The game or filter changed. Recheck the saved profile first.");
        settings.RequireUnchanged(false);
        ReplaceChoice(HoldPath(home,g),null,Encoding.UTF8.GetBytes(binding));
    }
    internal static bool AllowsScaling(string home,Game g,string exe){
        var choice=Choice(home,g,exe);
        return choice==ScalingChoice.Auto||choice==ScalingChoice.PreferExternal;
    }
    internal static bool AllowsFocus(string home,Game g,ScalingLink link){
        return !g.BrowseOnly&&!g.Deferred&&!g.Ambiguous&&!g.Incomplete&&!g.RecompCrash&&link!=null&&
            (!(g.Blocked||g.Info.Protected||g.QueuedForScaling!=null)||link.ExternalOnly)&&
            (!link.ExternalOnly||g.AutoScaleScope)&&!String.IsNullOrEmpty(link.File)&&link.Issue==""&&(link.Matched||link.NeedsProof)&&
            AllowsScaling(home,g,link.File);
    }
    internal static bool AllowsObservation(string home,Game g,string exe){
        if(g.Blocked||g.Info.Protected||g.QueuedForScaling!=null||g.BrowseOnly||g.Deferred)return false;
        if(!Held(home,g))return true;
        var link=g.Scaling;
        return link!=null&&link.NeedsProof&&!link.ExternalOnly&&g.External!=""&&
            String.Equals(exe,link.File,StringComparison.OrdinalIgnoreCase)&&AllowsFocus(home,g,link);
    }
    // Recheck the XML after the activity sample. A cached link may have
    // changed while the helper was saving or the refresh worker was busy.
    internal static bool CurrentObservation(string home,Game g,string exe,Lossless settings){
        if(!AllowsObservation(home,g,exe))return false;
        if(g.External=="")return settings==null||!settings.Enabled(g)&&!settings.Custom(g);
        if(settings==null||g.Scaling==null||!g.Scaling.NeedsProof)return false;
        var now=settings.InspectLink(g);
        return now.NeedsProof&&now.Issue==""&&now.Stamp==g.Scaling.Stamp&&
            String.Equals(exe,now.File,StringComparison.OrdinalIgnoreCase)&&AllowsFocus(home,g,now);
    }
    // An unreadable preference must never turn into a helper allowance.
    // On an explicit reset or save, back up an oversized regular file without
    // loading it into memory and replace it with a plain pause first.
    static byte[] BeforeEdit(string file){
        if(SteamInstall.Regular(file)&&new FileInfo(file).Length>1024){
            Game.CheckPath(Path.GetDirectoryName(file));
            string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write))output.Write(PauseBytes,0,PauseBytes.Length);
                if(!SteamInstall.Regular(file)||new FileInfo(file).Length<=1024)
                    throw new IOException("Game preference changed. Try again.");
                File.Replace(temp,file,temp+".bak");
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }
        return ReadChoice(file);
    }
    static void ReplaceChoice(string file,byte[] before,byte[] after){
        string home=Path.GetDirectoryName(file);
        if(!Directory.Exists(home))Directory.CreateDirectory(home);
        Game.CheckPath(home);
        string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            if(after!=null)using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write))output.Write(after,0,after.Length);
            var current=ReadChoice(file);
            if(before==null?current!=null:current==null||!before.SequenceEqual(current))
                throw new IOException("Automatic setup changed. Review this game again.");
            if(after==null){if(current!=null)File.Delete(file);}
            else if(current==null)File.Move(temp,file);
            else File.Replace(temp,file,null);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    public static void Hold(string home,Game g,bool hold){
        if(String.IsNullOrEmpty(g.AppId))return;
        string file=HoldPath(home,g);
        if(hold&&SteamInstall.Regular(file)&&new FileInfo(file).Length>1024)return;
        var before=BeforeEdit(file);
        if(hold||before!=null)ReplaceChoice(file,before,hold?PauseBytes:null);
    }
    // Stage a plain pause first. Interruption cannot leave permission to install
    // a mod over a saved profile. Publish the narrower choice only after Save.
    internal static void SaveManual(string home,Game g,Lossless ls,string exe,bool remove,Action save,bool preferGame=false,
        ReviewedChoice review=null,Action recheck=null){
        if(String.IsNullOrEmpty(g.AppId)){if(review==null)save();else ls.Save(recheck);return;}
        string file=HoldPath(home,g);
        string binding=remove?null:Binding(g,exe);
        if(!remove&&(binding==null||ls.Custom(g)||!ls.OwnedTarget(g).HasValue||
            !String.Equals(ls.OwnedPath(g),exe,StringComparison.OrdinalIgnoreCase)))
            throw new IOException("The selected profile no longer matches a scanned game. Rescan before saving.");
        if(remove&&ls.OwnedPath(g)!=null)throw new IOException("The game still has a matching profile.");
        var before=review==null?BeforeEdit(file):review.Require(file);
        byte[] pending=Encoding.UTF8.GetBytes("FrameDeck / Paused "+Guid.NewGuid().ToString("N"));
        ReplaceChoice(file,before,pending);
        try{
            if(review==null)save();
            else ls.Save(delegate{
                recheck();
                var current=ReadChoice(file);
                if(current==null||!current.SequenceEqual(pending))throw new IOException("Game preference changed during save.");
            });
        }
        catch(Exception ex){
            if(!Game.DiskFault(ex)&&!ls.Saved)ReplaceChoice(file,pending,before);
            throw;
        }
        if(remove){
            if(preferGame)ReplaceChoice(file,pending,GameBytes);
            return;
        }
        try{ReplaceChoice(file,pending,Encoding.UTF8.GetBytes(binding));}
        catch(Exception ex){
            throw new IOException("The LSFG profile was saved. Check automatic setup and save the profile again to keep LSFG for this game.",ex);
        }
    }
}
