using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;

// Only known Start menu entries, never arbitrary shortcut commands or arguments.
static class LaunchPadApps {
    internal const string HomeMenu="Switch Home Menu",PortableLibrary="Lichii 4×";
    internal const string LibraryOptions="Choose 4× library";
    internal const string PortableUpdates="Lichii 4× updates",PortableRecovery="Lichii 4× recovery";
    internal static bool IsSection(string name){return name==PortableUpdates||name==PortableRecovery;}
    internal static bool IsPortable(string name){return name==PortableLibrary||name==PortableMenu||name==PortableGame||IsSection(name);}
    internal const string PortableMenu="Home Menu 4×";
    internal const string PortableGame="Lichii 4× file";
    internal static string Arguments(string name){return name==HomeMenu?"-f -qlaunch":"";}
    internal static string ChoiceLabel(Game game,string name){return "Open "+name+"   ·   Choose "+game.Name;}
    // Only index known product names and aliases. Never match the path of a
    // shortcut or infer a command from a query.
    internal static string Aliases(string name){
        switch(name){
            case "Americas Launcher":return "gta vodka grand theft auto";
            case "Lichii 4×":return "portable dlss fg frame generation 3080 switch emulator";
            case LibraryOptions:return "lichii use my library existing games missing empty profile separate change launchers";
            case "Lichii":return "standard stock switch emulator";
            case HomeMenu:return "lichii qlaunch stock standard";
            case PortableMenu:return "lichii portable dlss fg switch qlaunch 3080";
            case PortableGame:return "play game file xci nsp nro portable 3080";
            case PortableUpdates:return "portable update build rollback switch restore version";
            case PortableRecovery:return "portable repair recover backup missing files restore copies";
            case "Eden":return "switch emulator";
            case "RecompLauncher":return "recomp launcher recompiled";
            case "Longshot":return "launcher";
            case "Battle.net":return "blizzard battlenet";
            case "EA":return "electronic arts app";
            case "Ubisoft Connect":return "uplay";
            default:return "";
        }
    }
    // This is an app picker, never a fallback around a failed Play verification.
    internal static string Picker(Game game){
        if(game==null||game.Deferred&&!game.RecompListing||game.Ambiguous||game.Incomplete||game.HasEncore||game.ListedManaged||
           game.Current!=0||game.CanChange||game.RecompCrash||game.ReviewLaunch||GamePlay.Route(game)!=null)return null;
        switch(game.Platform){
            case "RecompLauncher":return "RecompLauncher";
            case "GOG":return "GOG Galaxy";
            case "Epic":return "Epic Games";
            case "Ubisoft":return "Ubisoft Connect";
            default:return null;
        }
    }
    static readonly string[][] apps={
        new[]{"Steam","steam.exe",@"Steam\Steam"},
        new[]{"Epic Games","EpicGamesLauncher.exe","Epic Games Launcher"},
        new[]{"RecompLauncher","recomplauncher.exe","RecompLauncher"},
        new[]{"Lichii","lichii.exe","Switch Home Menu","Lichii"},
        new[]{HomeMenu,"lichii.exe",HomeMenu},
        new[]{"Eden","eden.exe","Eden"},
        new[]{"Americas Launcher","AmericasLauncher.exe","Americas Launcher","AmericasLauncher"},
        new[]{"Playnite","Playnite.DesktopApp.exe",@"Playnite\Playnite"},
        new[]{"GOG Galaxy","GalaxyClient.exe",@"GOG.com\GOG Galaxy\GOG GALAXY","GOG Galaxy"},
        new[]{"Battle.net","Battle.net Launcher.exe",@"Battle.net\Battle.net"},
        new[]{"Ubisoft Connect","UbisoftConnect.exe",@"Ubisoft\Ubisoft Connect"},
        new[]{"EA","EALauncher.exe",@"EA\EA app"},
        new[]{"Rockstar","Launcher.exe",@"Rockstar Games\Rockstar Games Launcher"}
    };
    internal static bool LocalPath(string path){
        return !String.IsNullOrEmpty(path)&&
            System.Text.RegularExpressions.Regex.IsMatch(path,@"\A[A-Za-z]:\\[^:\r\n""]+\z")&&
            path.Substring(3).Split('\\').All(x=>x.Length>0&&x==x.Trim()&&!x.EndsWith(".")&&x.IndexOfAny(Path.GetInvalidFileNameChars())<0);
    }
    internal static bool Allowed(string name,string path,string args){
        return LocalPath(path)&&(name==HomeMenu?args==Arguments(name):String.IsNullOrWhiteSpace(args))&&
            !PortableFolder(path,RendererFG.FourRoot)&&
            (name!="Lichii"&&name!=HomeMenu||LongDirectoryNames(path))&&
            apps.Any(a=>a[0]==name&&String.Equals(Path.GetFileName(path),a[1],StringComparison.OrdinalIgnoreCase));
    }
    // A stock-named shortcut must never skip the portable verifier. Check
    // lexically before accessing the target drive and refuse DOS short paths.
    static bool PortableFolder(string path,string root){
        if(path.StartsWith(root+@"\",StringComparison.OrdinalIgnoreCase)||
            path.StartsWith(root+@".recovery\",StringComparison.OrdinalIgnoreCase)||
            path.StartsWith(root+@".update\",StringComparison.OrdinalIgnoreCase))return true;
        // A DOS alias can hide the managed folder or any parent. Refuse
        // ambiguous components only if this path could be inside that tree.
        // Never resolve a shortcut against the disk before the scope check.
        if(path.IndexOf('~')<0)return false;
        var parts=path.Split('\\');
        var home=root.Split('\\');
        if(parts.Length<=home.Length)return false;
        for(int i=0;i<home.Length;i++){
            if(!LongDirectoryNames(parts[i]+@"\"))continue;
            if(String.Equals(parts[i],home[i],StringComparison.OrdinalIgnoreCase))continue;
            if(i!=home.Length-1||!String.Equals(parts[i],home[i]+".recovery",StringComparison.OrdinalIgnoreCase)&&
                !String.Equals(parts[i],home[i]+".update",StringComparison.OrdinalIgnoreCase))return false;
        }
        return true;
    }
    internal static bool LongDirectoryNames(string path){
        return !System.Text.RegularExpressions.Regex.IsMatch(path,@"~[0-9]+(?:\.[^\\]*)?\\");
    }
    internal static bool StandardRenderer(string path,string root){
        return LocalPath(path)&&LongDirectoryNames(path)&&!PortableFolder(path,root)&&
            String.Equals(Path.GetFileName(path),"lichii.exe",StringComparison.OrdinalIgnoreCase);
    }
    // Shortcut arguments must still be empty. Only compose a client-specific
    // Play request after verifying the game record and resolving the app anew.
    internal static ProcessStartInfo GameCommand(Game g,string route,string name,string file,string[] drives){
        if(route==null||route!=GamePlay.Route(g)||drives==null||!Allowed(name,file,"")||
           !InScope(g.Root,drives)||!InScope(file,drives)||!Available(file)||!Game.X64(file,false)&&!Game.X86(file))
            throw new IOException("Launcher or game changed. Refresh games and check launcher shortcuts.");
        string args;
        if(g.Recomp&&name=="RecompLauncher")args="--play "+g.Launcher.Id;
        else if(g.Platform=="GOG"&&name=="GOG Galaxy")
            args="/command=runGame /gameId="+g.Launcher.Id+" /path=\""+g.Root+"\"";
        else throw new IOException("The launcher does not match the game.");
        return new ProcessStartInfo(file,args){WorkingDirectory=Path.GetDirectoryName(file),UseShellExecute=false};
    }
    static bool Available(string file){
        return new DriveInfo(Path.GetPathRoot(file)).DriveType==DriveType.Fixed&&
            LauncherIndex.Check(file,false)&&(File.GetAttributes(file)&
            (FileAttributes.ReparsePoint|FileAttributes.Directory|FileAttributes.System|FileAttributes.Offline))==0;
    }
    static string Resolve(object shell,string name,string link){
        if(!Available(link))return null;
        object item=null;
        try{
            item=shell.GetType().InvokeMember("CreateShortcut",BindingFlags.InvokeMethod,null,shell,new object[]{link});
            var path=(string)item.GetType().InvokeMember("TargetPath",BindingFlags.GetProperty,null,item,null);
            var args=(string)item.GetType().InvokeMember("Arguments",BindingFlags.GetProperty,null,item,null);
            return Allowed(name,path,args)?path:null;
        }finally{if(item!=null&&Marshal.IsComObject(item))Marshal.ReleaseComObject(item);}
    }
    // Construct and reopen a native shell link in memory. There is no
    // temporary .lnk path to race, clean up or accidentally launch.
    [ComImport,Guid("000214F9-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ShellLink {
        void GetPath([Out,MarshalAs(UnmanagedType.LPWStr)]System.Text.StringBuilder path,int size,IntPtr data,int flags);
        void GetIDList();void SetIDList();void GetDescription();
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)]string text);
        void GetWorkingDirectory([Out,MarshalAs(UnmanagedType.LPWStr)]System.Text.StringBuilder path,int size);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)]string path);
        void GetArguments([Out,MarshalAs(UnmanagedType.LPWStr)]System.Text.StringBuilder args,int size);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)]string args);
        void GetHotkey();void SetHotkey();void GetShowCmd();void SetShowCmd();void GetIconLocation();
        void SetIconLocation();void SetRelativePath();void Resolve();
        void SetPath([MarshalAs(UnmanagedType.LPWStr)]string path);
    }
    [ComImport,Guid("00000109-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Persist {
        void GetClassID();
        [PreserveSig]int IsDirty();
        void Load(System.Runtime.InteropServices.ComTypes.IStream stream);
        void Save(System.Runtime.InteropServices.ComTypes.IStream stream,[MarshalAs(UnmanagedType.Bool)]bool clear);
    }
    [DllImport("ole32.dll",PreserveSig=false)]
    static extern void CreateStreamOnHGlobal(IntPtr handle,[MarshalAs(UnmanagedType.Bool)]bool free,
        out System.Runtime.InteropServices.ComTypes.IStream stream);
    internal static byte[] GameLink(string target,string args){
        var kind=Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046"));
        string dir=Path.GetDirectoryName(target);
        System.Runtime.InteropServices.ComTypes.IStream stream;
        CreateStreamOnHGlobal(IntPtr.Zero,true,out stream);
        object writer=null,reader=null;
        try{
            writer=Activator.CreateInstance(kind);
            var link=(ShellLink)writer;
            link.SetPath(target);link.SetWorkingDirectory(dir);link.SetArguments(args);
            link.SetDescription(args==RendererFG.FourLaunch?
                "Open the selected Lichii 4x library through FrameDeck":
                "Open this game through FrameDeck using the selected Lichii 4x library");
            ((Persist)writer).Save(stream,true);
            System.Runtime.InteropServices.ComTypes.STATSTG stat;
            stream.Stat(out stat,1);
            if(stat.cbSize<=0||stat.cbSize>65536)throw new IOException("Unexpected Windows shortcut size.");
            stream.Seek(0,0,IntPtr.Zero);
            reader=Activator.CreateInstance(kind);
            ((Persist)reader).Load(stream);
            var check=(ShellLink)reader;
            var text=new System.Text.StringBuilder(1024);
            check.GetPath(text,text.Capacity,IntPtr.Zero,4);
            bool valid=String.Equals(text.ToString(),target,StringComparison.OrdinalIgnoreCase);
            text.Clear();check.GetWorkingDirectory(text,text.Capacity);
            valid&=String.Equals(text.ToString(),dir,StringComparison.OrdinalIgnoreCase);
            text.Clear();check.GetArguments(text,text.Capacity);
            if(!valid||text.ToString()!=args)throw new IOException("Windows changed the shortcut. No shortcut saved.");
            var bytes=new byte[(int)stat.cbSize];
            stream.Seek(0,0,IntPtr.Zero);
            var count=Marshal.AllocHGlobal(4);
            try{
                stream.Read(bytes,bytes.Length,count);
                if(Marshal.ReadInt32(count)!=bytes.Length)throw new IOException("Incomplete Windows shortcut.");
            }finally{Marshal.FreeHGlobal(count);}
            return bytes;
        }finally{
            if(reader!=null)Marshal.ReleaseComObject(reader);
            if(writer!=null)Marshal.ReleaseComObject(writer);
            Marshal.ReleaseComObject(stream);
        }
    }
    // A missing link or target is a withdrawal. Failure to read one of two
    // candidates cannot be interpreted as approval of the other target.
    internal static string ResolveKnown(string name,IEnumerable<string> links,Func<string,string> resolve,
        Func<string,bool> available,bool strict,Action checkpoint=null){
        var candidates=new List<string>();
        foreach(string link in links){
            if(checkpoint!=null)checkpoint();
            try{
                string target=resolve(link);
                if(Allowed(name,target,Arguments(name))&&available(target))candidates.Add(target);
            }catch(FileNotFoundException){}
            catch(DirectoryNotFoundException){}
            catch(Exception ex){
                if(Game.DiskFault(ex))throw;
                if(!(ex is COMException||ex is TargetInvocationException||ex is UnauthorizedAccessException||
                    ex is IOException||ex is System.Security.SecurityException||ex is ArgumentException))throw;
                if(strict)throw new IOException("Could not verify all "+name+" shortcuts.",ex);
            }
        }
        return Choose(name,candidates,p=>true);
    }
    // A stale per-user shortcut must not hide a working system shortcut.
    // Two distinct valid installs require the user to resolve the ambiguity.
    internal static string Choose(string name,IEnumerable<string> paths,Func<string,bool> available){
        var valid=paths.Where(p=>Allowed(name,p,Arguments(name))).Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(available).Take(2).ToArray();
        return valid.Length==1?valid[0]:null;
    }
    internal static bool InScope(string file,string[] drives){
        return drives==null||drives.Contains(Path.GetPathRoot(file),StringComparer.OrdinalIgnoreCase);
    }
    internal static bool Same(Dictionary<string,string> previous,Dictionary<string,string> fresh){
        if(previous.Count!=fresh.Count)return false;
        foreach(var item in previous){
            string path;
            if(!fresh.TryGetValue(item.Key,out path)||!String.Equals(item.Value,path,StringComparison.OrdinalIgnoreCase))return false;
        }
        return true;
    }
    internal static Dictionary<string,string> Find(string only=null,string[] drives=null,bool requireComplete=false,Action checkpoint=null){
        if(checkpoint!=null)checkpoint();
        requireComplete=requireComplete||only!=null;
        var result=new Dictionary<string,string>();
        var kind=Type.GetTypeFromProgID("WScript.Shell");
        if(kind==null&&requireComplete)throw new IOException("Shortcut discovery unavailable.");
        if(kind==null)return result;
        var roots=new[]{Environment.SpecialFolder.Programs,Environment.SpecialFolder.CommonPrograms,Environment.SpecialFolder.DesktopDirectory,Environment.SpecialFolder.CommonDesktopDirectory}
            .Select(x=>Environment.GetFolderPath(x,Environment.SpecialFolderOption.DoNotVerify))
            .Where(x=>!String.IsNullOrEmpty(x)&&!x.StartsWith(@"\\")&&InScope(x,drives)).ToArray();
        object shell=null;
        try{
            shell=Activator.CreateInstance(kind);
            foreach(var app in apps.Where(a=>only==null||a[0]==only)){
                var paths=from root in roots from name in app.Skip(2).Concat(new[]{Path.GetFileName(app[2])}).Distinct() select Path.Combine(root,name+".lnk");
                string path=ResolveKnown(app[0],paths,link=>Resolve(shell,app[0],link),
                    p=>InScope(p,drives)&&Available(p),requireComplete,checkpoint);
                if(path!=null)result[app[0]]=path;
            }
        }catch(COMException){if(requireComplete)throw;}
        catch(UnauthorizedAccessException){if(requireComplete)throw;}
        finally{if(shell!=null)Marshal.ReleaseComObject(shell);}
        return result;
    }
    internal static bool Matches(KeyValuePair<string,string> app,Dictionary<string,string> found){
        string current;
        return Allowed(app.Key,app.Value,Arguments(app.Key))&&found.TryGetValue(app.Key,out current)&&
            String.Equals(app.Value,current,StringComparison.OrdinalIgnoreCase);
    }
    internal static void Open(KeyValuePair<string,string> app,Dictionary<string,string> fresh,LaunchTrace trace=null){
        if(!Matches(app,fresh)||!Available(app.Value))throw new IOException("Shortcut changed. Reopen Launchers and review the new entry.");
        LaunchTrace.CallWindows(trace,true,delegate{using(var p=Process.Start(new ProcessStartInfo(app.Value,Arguments(app.Key)){WorkingDirectory=Path.GetDirectoryName(app.Value),UseShellExecute=false})){}});
    }
}
