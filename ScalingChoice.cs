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
    const string ChoiceChanged="Game preference changed. Refresh Game setup and review the current choice.";
    const int ChoiceLimit=1024,RecoveryLimit=1048576;
    internal sealed class ChoiceReceipt {
        internal readonly Compare.FileId Identity;
        internal readonly byte[] Bytes;
        internal ChoiceReceipt(FileStream input,int limit){
            Compare.FileId id;
            if(!Compare.GetFileInformationByHandle(input.SafeFileHandle,out id)||id.links!=1||
                (id.attributes&(uint)(FileAttributes.Directory|FileAttributes.ReparsePoint|FileAttributes.Offline|FileAttributes.System))!=0)
                throw new IOException("Check the game preference file. A linked or inaccessible file cannot be used.");
            Identity=id;
            long size=input.Length;
            if(size>limit)throw new IOException("Unexpected preference size. Review your FrameDeck settings before clearing this hold.");
            Bytes=new byte[(int)size];
            input.Position=0;
            for(int at=0;at<Bytes.Length;){
                int n=input.Read(Bytes,at,Bytes.Length-at);
                if(n<=0)throw new IOException(ChoiceChanged);
                at+=n;
            }
            if(input.Length!=size)throw new IOException(ChoiceChanged);
        }
        internal bool Same(ChoiceReceipt other){
            return other!=null&&Identity.Same(other.Identity)&&Bytes.SequenceEqual(other.Bytes);
        }
    }
    static ChoiceReceipt ReadChoice(string file,bool recovery=false){
        string home=Path.GetDirectoryName(file);
        FileAttributes flags;
        try{flags=File.GetAttributes(file);}
        catch(FileNotFoundException){return null;}
        catch(DirectoryNotFoundException){return null;}
        if((flags&(FileAttributes.Directory|FileAttributes.ReparsePoint|FileAttributes.Offline|FileAttributes.System))!=0)
            throw new IOException("Check the game preference file.");
        Game.CheckPath(home);
        using(var input=InstallWatch.OpenChoiceFile(file)){
            if(input==null)throw new IOException(ChoiceChanged);
            return new ChoiceReceipt(input,recovery?RecoveryLimit:ChoiceLimit);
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
    // A boolean cannot distinguish a renewed pause from the one shown at review.
    internal sealed class GraphicsPauseReview {
        ReviewedChoice reviewed;
        internal bool Held {get;private set;}
        internal GraphicsPauseReview(string home,Game g){
            string file=HoldPath(home,g)+".graphics";
            var value=ReadChoice(file);
            if(value!=null&&!value.Bytes.SequenceEqual(GraphicsPause))
                throw new IOException("Unrecognized graphics preference. Automatic edits remain paused.");
            Held=value!=null;
            reviewed=new ReviewedChoice(file,value);
        }
        internal void Set(string home,Game g,bool hold){
            string file=HoldPath(home,g)+".graphics";
            var prior=reviewed.Require(file);
            if(Held==hold)return;
            var saved=ReplaceChoice(file,prior,hold?GraphicsPause:null);
            reviewed=new ReviewedChoice(file,saved);
            Held=hold;
        }
        internal void RequirePause(string home,Game g){
            if(!Held||reviewed.Require(HoldPath(home,g)+".graphics")==null)
                throw new IOException("The graphics pause changed. Review the current setting again.");
        }
    }
#if FRAMEDECK_TEST
    internal static void HoldGraphics(string home,Game g,bool hold){
        new GraphicsPauseReview(home,g).Set(home,g,hold);
    }
#endif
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
            var saved=ReadChoice(HoldPath(home,g));
            return DecodeChoice(saved==null?null:saved.Bytes,g,exe);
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
    internal const string InGameRequest="FrameDeck will check for a supported NVIDIA DLSS FG switch and request it once if verified. This may back up or edit settings or create Engine.ini, even with automatic edits off. Output remains unverified.";
    internal const string InGameOnly="Graphics settings stay unchanged. Check the game’s graphics menu for supported options. Output remains unverified.";
    internal static bool RequestInGame(string home,Game g){
        return g.FGPair&&Hardware.Current.Native&&GameFrameSettings.SupportsGamePath(g,Hardware.Current)&&
            !GraphicsHeld(home,g);
    }
    internal static Action VerifySavedChoice(string file,ChoiceReceipt saved){
        return delegate{
            if(saved==null||!saved.Same(ReadChoice(file)))throw new IOException(ChoiceChanged);
        };
    }
    // A title with a matched profile goes through ScalingReview instead.
    internal sealed class InGamePlan {
        readonly string home,build,exe;
        readonly ReviewedChoice reviewed;
        readonly Game game;
        internal readonly bool Request;
        internal readonly string Description;
        internal InGamePlan(string folder,Game g){
            if(!CanUseGame(g)||g.External!="")throw new IOException(ChoiceChanged);
            home=folder;game=g;build=g.Install.Key;exe=g.Exe;
            reviewed=new ReviewedChoice(home,g,exe);
            Request=RequestInGame(home,g);
            string prior=reviewed.Value==ScalingChoice.Auto?"Automatic":
                reviewed.Value==ScalingChoice.PreferExternal?"Keep LSFG":
                reviewed.Value==ScalingChoice.PathChanged?"Changed path":
                reviewed.Value==ScalingChoice.PreferGame?"In-game controls":"Paused";
            Description="Game setup   ·   "+prior+"   →   In-game controls\n\n"+
                "Pause automatic setup for this game. No mod or scaling rule will be added or removed. "+
                (Request?InGameRequest:InGameOnly)+" Use Resume auto to let FrameDeck choose again.";
        }
        internal Action Apply(){
            var g=game;
            if(!CanUseGame(g)||g.Install.Key!=build||g.Exe!=exe||g.External!=""||
                Request!=RequestInGame(home,g)||Package.Managed(g)||RuntimeSet.Active(g)||Encore.Managed(g)||
                InstallWatch.ActiveGame(new[]{g}))throw new IOException(ChoiceChanged);
            g.Install.RequireCurrent(g);
            bool present=true;
            try{File.GetAttributes(Lossless.FileName);}
            catch(FileNotFoundException){present=false;}
            catch(DirectoryNotFoundException){present=false;}
            if(present){
                var ls=new Lossless(Lossless.FileName);
                if(ls.Custom(g)||ls.SharedBlocked||ls.StaleShared(g)||ls.OwnedPath(g)!=null||ls.Enabled(g))
                    throw new IOException("Check current Auto Scale rules before choosing in-game controls.");
                ls.RequireUnchanged(false);
            }
            string file=HoldPath(home,g);
            return VerifySavedChoice(file,ReplaceChoice(file,reviewed.Require(file),GameBytes));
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
    // A reviewed oversized preference is backed up while held exclusively.
    // Keep its replacement paused unless an explicit reset succeeds.
    static ChoiceReceipt BeforeEdit(string file){
        var before=ReadChoice(file,true);
        return before!=null&&before.Bytes.Length>ChoiceLimit?ReplaceChoice(file,before,PauseBytes):before;
    }
    static void PreserveLargeChoice(string file,ChoiceReceipt prior){
        string backup=file+"."+Guid.NewGuid().ToString("N")+".bak";
        using(var output=InstallWatch.OpenChoiceFile(backup,true,true)){
            output.Write(prior.Bytes,0,prior.Bytes.Length);
            output.Flush(true);
            if(!prior.Bytes.SequenceEqual(new ChoiceReceipt(output,RecoveryLimit).Bytes))
                throw new IOException("Could not verify the backup. The oversized preference is unchanged.");
        }
    }
#if FRAMEDECK_TEST
    [ThreadStatic] internal static Action<string> ChoiceCommitPoint;
    [ThreadStatic] internal static Action<int> ChoiceWriteStep;
#endif
    static ChoiceReceipt ReplaceChoice(string file,ChoiceReceipt before,byte[] after){
        string home=Path.GetDirectoryName(file);
        if(!Directory.Exists(home))Directory.CreateDirectory(home);
        Game.CheckPath(home);
        if(after!=null&&after.Length>ChoiceLimit)throw new IOException(ChoiceChanged);
        if(before==null&&after==null){
            if(ReadChoice(file)!=null)throw new IOException(ChoiceChanged);
            return null;
        }
        // Creation is exclusive. Otherwise compare and commit on the same
        // non-sharing handle, including rollback and oversized recovery.
        using(var output=InstallWatch.OpenChoiceFile(file,true,before==null,after==null)){
            if(output==null)throw new IOException(ChoiceChanged);
            Game.CheckPath(home);
            var current=new ChoiceReceipt(output,RecoveryLimit);
            if((current.Identity.attributes&(uint)FileAttributes.ReadOnly)!=0||
                (before==null?current.Bytes.Length!=0:!before.Same(current)))throw new IOException(ChoiceChanged);
#if FRAMEDECK_TEST
            if(ChoiceCommitPoint!=null)ChoiceCommitPoint(file);
#endif
            if(current.Bytes.Length>ChoiceLimit)PreserveLargeChoice(file,current);
            if(after==null){
                InstallWatch.DeleteOpenedChoice(output);
                return null;
            }
            // Missing means automatic. Keep the name in place and make an
            // interrupted write decode as a pause, even for a legacy reader.
            output.Position=0;
            output.WriteByte(0);
            output.Flush(true);
#if FRAMEDECK_TEST
            if(ChoiceWriteStep!=null)ChoiceWriteStep(1);
#endif
            if(after.Length>1)output.Write(after,1,after.Length-1);
            output.SetLength(after.Length);
            output.Flush(true);
            var staged=new ChoiceReceipt(output,ChoiceLimit);
            if(!current.Identity.Same(staged.Identity)||staged.Bytes.Length!=after.Length||
                after.Length!=0&&(staged.Bytes[0]!=0||!staged.Bytes.Skip(1).SequenceEqual(after.Skip(1))))
                throw new IOException(ChoiceChanged);
#if FRAMEDECK_TEST
            if(ChoiceWriteStep!=null)ChoiceWriteStep(2);
#endif
            if(after.Length!=0){
                output.Position=0;
                output.WriteByte(after[0]);
                output.Flush(true);
            }
            var committed=new ChoiceReceipt(output,ChoiceLimit);
            if(!current.Identity.Same(committed.Identity)||!committed.Bytes.SequenceEqual(after))
                throw new IOException(ChoiceChanged);
            return committed;
        }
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
    internal static ChoiceReceipt SaveManual(string home,Game g,Lossless ls,string exe,bool remove,Action save,bool preferGame=false,
        ReviewedChoice review=null,Action recheck=null){
        if(String.IsNullOrEmpty(g.AppId)){if(review==null)save();else ls.Save(recheck);return null;}
        string file=HoldPath(home,g);
        string binding=remove?null:Binding(g,exe);
        if(!remove&&(binding==null||ls.Custom(g)||!ls.OwnedTarget(g).HasValue||
            !String.Equals(ls.OwnedPath(g),exe,StringComparison.OrdinalIgnoreCase)))
            throw new IOException("The selected profile no longer matches a scanned game. Rescan before saving.");
        if(remove&&ls.OwnedPath(g)!=null)throw new IOException("The game still has a matching profile.");
        var before=review==null?BeforeEdit(file):review.Require(file);
        byte[] pending=Encoding.UTF8.GetBytes("FrameDeck / Paused "+Guid.NewGuid().ToString("N"));
        // A helper opened during confirmation must not even stage a pending preference.
        Lossless.RequireProfileIdle();
        var staged=ReplaceChoice(file,before,pending);
        try{
            if(review==null)save();
            else ls.Save(delegate{
                recheck();
                var current=ReadChoice(file);
                if(!staged.Same(current))throw new IOException("Game preference changed during save.");
            });
        }
        catch(Exception ex){
            if(!Game.DiskFault(ex)&&!ls.Saved)ReplaceChoice(file,staged,before==null?null:before.Bytes);
            throw;
        }
        if(remove){
            if(preferGame)return ReplaceChoice(file,staged,GameBytes);
            else if(!staged.Same(ReadChoice(file)))throw new IOException(ChoiceChanged);
            return staged;
        }
        try{return ReplaceChoice(file,staged,Encoding.UTF8.GetBytes(binding));}
        catch(Exception ex){
            throw new IOException("The LSFG profile was saved. Check automatic setup and save the profile again to keep LSFG for this game.",ex);
        }
    }
}
