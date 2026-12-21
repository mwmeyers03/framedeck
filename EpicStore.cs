using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

// The Epic launcher owns both registration formats. Read one source on the
// worker, then retain a short-lived invalidation signal through the UI handoff.
sealed class EpicStore:StoreAdapter {
    readonly Func<LauncherEntry,string> folder;
    internal EpicStore(Func<LauncherEntry,string> locate){folder=locate;}
    internal override string Route(Game g){
        var a=g.Launcher;
        if(a==null||a.Store!="Epic"||!Regex.IsMatch(a.Id??"",@"\A[A-Za-z0-9][A-Za-z0-9_.-]{0,127}\z"))return null;
        return "com.epicgames.launcher://apps/"+a.Id+"?action=launch&silent=true";
    }
    internal static string Location(LauncherEntry a){
        if(a.EpicInstall!=null)return LauncherIndex.EpicHome;
        string data=Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData,Environment.SpecialFolderOption.DoNotVerify);
        return String.IsNullOrEmpty(data)?null:Path.Combine(data,@"Epic\EpicGamesLauncher\Data\Manifests");
    }
    static IOException Changed(){
        return new IOException("Epic installation changed or could not be verified. Finish updates in Epic Games, then rescan with F5.");
    }
    internal override StoreObservation Observe(Game game){
        var a=game.Launcher;
        string path=folder(a);
        if(!LauncherIndex.Index.EpicPath(path,true))throw Changed();
        var observation=new Changes(path,a);
        try{
            if(a.EpicInstall==null?!LauncherIndex.Index.EpicCurrent(a,path):!LauncherIndex.Index.CurrentEpicLibrary(a,path))
                throw Changed();
            return observation;
        }catch(System.Runtime.Serialization.SerializationException){
            observation.Dispose();throw Changed();
        }catch{observation.Dispose();throw;}
    }
    sealed class Signal:SafeHandleZeroOrMinusOneIsInvalid {
        public Signal():base(true){}
        protected override bool ReleaseHandle(){return FindCloseChangeNotification(handle);}
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern Signal FindFirstChangeNotification(string path,bool subtree,uint filter);
    [DllImport("kernel32.dll")]
    static extern bool FindCloseChangeNotification(IntPtr handle);
    [DllImport("kernel32.dll")]
    static extern uint WaitForSingleObject(Signal signal,uint timeout);

    sealed class Changes:StoreObservation {
        readonly Signal signal;
        readonly string path,installation,exe,version;
        internal Changes(string directory,LauncherEntry a){
            path=directory; installation=a.EpicInstall; exe=a.Exe; version=a.Build;
            // Name, directory name, attributes, size, last write and creation.
            signal=FindFirstChangeNotification(path,false,0x5f);
            if(signal.IsInvalid){signal.Dispose();throw Changed();}
        }
        internal override void Check(Game game){
            var a=game.Launcher;
            if(a.EpicInstall!=installation||a.Build!=version||!String.Equals(a.Exe,exe,StringComparison.OrdinalIgnoreCase)||
               !LauncherIndex.Index.EpicPath(path,true)||!LauncherIndex.Index.EpicReady(a)||
               OtherStores.Map(a).Key!=game.Install.Key||signal.IsClosed||WaitForSingleObject(signal,0)!=258)
                throw Changed();
        }
        public override void Dispose(){signal.Dispose();}
    }
}

internal static partial class LauncherIndex {
    internal sealed partial class Index {
        internal static bool EpicPath(string path,bool folder){
            var full=Absolute(path);
            return full!=null&&Paths.Equals(full,path)&&Check(full,folder);
        }
        internal static bool EpicReady(LauncherEntry a){
            if(!EpicPath(a.Root,true)||a.Exe!=null&&(!Under(a.Exe,a.Root)||!EpicPath(a.Exe,false)))return false;
            string metadata=Path.Combine(a.Root,".egstore");
            try{
                File.GetAttributes(metadata);
                if(!EpicPath(metadata,true))return false;
            }catch(FileNotFoundException){return a.EpicInstall==null;}
            catch(DirectoryNotFoundException){return a.EpicInstall==null;}
            var pending=Path.Combine(a.Root,@".egstore\bps");
            try{File.GetAttributes(pending);return false;}
            catch(FileNotFoundException){return true;}
            catch(DirectoryNotFoundException){return true;}
        }

        // Discovery is best effort. Direct Play needs a unique, complete
        // registration, even when two manifests name the same root.
        internal static bool EpicCurrent(LauncherEntry expected,string folder){
            if(expected.Store!="Epic"||expected.EpicInstall!=null||!EpicPath(folder,true)||!EpicReady(expected))return false;
            var index=new Index(new[]{Path.GetDirectoryName(expected.Root)});
            int count=0;
            foreach(string file in Directory.EnumerateFiles(folder,"*.item")){
                if(!Paths.Equals(Path.GetExtension(file),".item"))continue;
                if(++count>4096||!index.Epic(file,expected))return false;
            }
            LauncherEntry current;
            return index.entries.TryGetValue(expected.Root,out current)&&current.Id==expected.Id&&
                current.Build==expected.Build&&Paths.Equals(current.Exe,expected.Exe);
        }
    }
}
