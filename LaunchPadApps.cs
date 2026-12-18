using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;

// Only known Start menu entries, never arbitrary shortcut commands or arguments.
static class LaunchPadApps {
    const string HomeMenu="Switch Home Menu";
    internal static string Arguments(string name){return name==HomeMenu?"-f -qlaunch":"";}
    internal static string ChoiceLabel(Game game,string name){return "Open "+name+"   ·   Choose "+game.Name;}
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
            apps.Any(a=>a[0]==name&&String.Equals(Path.GetFileName(path),a[1],StringComparison.OrdinalIgnoreCase));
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
        try{
            return new DriveInfo(Path.GetPathRoot(file)).DriveType==DriveType.Fixed&&
                LauncherIndex.Check(file,false)&&SteamInstall.Regular(file);
        }catch(IOException ex){if(Game.DiskFault(ex))throw;return false;}
        catch(UnauthorizedAccessException){return false;}
        catch(ArgumentException){return false;}
        catch(System.Security.SecurityException){return false;}
    }
    static string Resolve(object shell,string name,string link){
        if(!Available(link))return null;
        object item=null;
        try{
            item=shell.GetType().InvokeMember("CreateShortcut",BindingFlags.InvokeMethod,null,shell,new object[]{link});
            var path=(string)item.GetType().InvokeMember("TargetPath",BindingFlags.GetProperty,null,item,null);
            var args=(string)item.GetType().InvokeMember("Arguments",BindingFlags.GetProperty,null,item,null);
            return Allowed(name,path,args)?path:null;
        }catch(COMException){return null;}catch(TargetInvocationException){return null;}
        finally{if(item!=null)Marshal.ReleaseComObject(item);}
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
    internal static Dictionary<string,string> Find(string only=null,string[] drives=null){
        var result=new Dictionary<string,string>();
        var kind=Type.GetTypeFromProgID("WScript.Shell");
        if(kind==null)return result;
        var roots=new[]{Environment.SpecialFolder.Programs,Environment.SpecialFolder.CommonPrograms,Environment.SpecialFolder.DesktopDirectory,Environment.SpecialFolder.CommonDesktopDirectory}
            .Select(x=>Environment.GetFolderPath(x,Environment.SpecialFolderOption.DoNotVerify))
            .Where(x=>!String.IsNullOrEmpty(x)&&!x.StartsWith(@"\\")&&InScope(x,drives)).ToArray();
        object shell=null;
        try{
            shell=Activator.CreateInstance(kind);
            foreach(var app in apps.Where(a=>only==null||a[0]==only)){
                var paths=from root in roots from name in app.Skip(2).Concat(new[]{Path.GetFileName(app[2])}).Distinct() select Path.Combine(root,name+".lnk");
                string path=Choose(app[0],paths.Select(link=>Resolve(shell,app[0],link)),p=>InScope(p,drives)&&Available(p));
                if(path!=null)result[app[0]]=path;
            }
        }catch(COMException){}catch(UnauthorizedAccessException){}
        finally{if(shell!=null)Marshal.ReleaseComObject(shell);}
        return result;
    }
    internal static bool Matches(KeyValuePair<string,string> app,Dictionary<string,string> found){
        string current;
        return Allowed(app.Key,app.Value,Arguments(app.Key))&&found.TryGetValue(app.Key,out current)&&
            String.Equals(app.Value,current,StringComparison.OrdinalIgnoreCase);
    }
    internal static void Open(KeyValuePair<string,string> app,Dictionary<string,string> fresh){
        if(!Matches(app,fresh)||!Available(app.Value))throw new IOException("Shortcut changed. Reopen Launchers and review the new entry.");
        using(var p=Process.Start(new ProcessStartInfo(app.Value,Arguments(app.Key)){WorkingDirectory=Path.GetDirectoryName(app.Value),UseShellExecute=false})){}
    }
}
