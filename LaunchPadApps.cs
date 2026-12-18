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
    // This is an app picker, never a fallback around a failed Play verification.
    internal static string Picker(Game game){
        if(game==null||game.Deferred||game.Ambiguous||game.Incomplete||game.HasEncore||game.ListedManaged||
           game.Current!=0||game.CanChange||game.RecompCrash||GamePlay.Route(game)!=null)return null;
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
    internal static bool Allowed(string name,string path,string args){
        return !String.IsNullOrEmpty(path)&&(name==HomeMenu?args==Arguments(name):String.IsNullOrWhiteSpace(args))&&
            System.Text.RegularExpressions.Regex.IsMatch(path,@"\A[A-Za-z]:\\[^:\r\n""]+\z")&&
            path.Substring(3).Split('\\').All(x=>x.Length>0&&x==x.Trim()&&!x.EndsWith(".")&&x.IndexOfAny(Path.GetInvalidFileNameChars())<0)&&
            apps.Any(a=>a[0]==name&&String.Equals(Path.GetFileName(path),a[1],StringComparison.OrdinalIgnoreCase));
    }
    static string Resolve(object shell,string name,string link){
        if(!File.Exists(link))return null;
        object item=null;
        try{
            item=shell.GetType().InvokeMember("CreateShortcut",BindingFlags.InvokeMethod,null,shell,new object[]{link});
            var path=(string)item.GetType().InvokeMember("TargetPath",BindingFlags.GetProperty,null,item,null);
            var args=(string)item.GetType().InvokeMember("Arguments",BindingFlags.GetProperty,null,item,null);
            return Allowed(name,path,args)?path:null;
        }catch(COMException){return null;}catch(TargetInvocationException){return null;}
        finally{if(item!=null)Marshal.ReleaseComObject(item);}
    }
    internal static Dictionary<string,string> Find(){
        var result=new Dictionary<string,string>();
        var kind=Type.GetTypeFromProgID("WScript.Shell");
        if(kind==null)return result;
        var roots=new[]{Environment.SpecialFolder.Programs,Environment.SpecialFolder.CommonPrograms,Environment.SpecialFolder.DesktopDirectory,Environment.SpecialFolder.CommonDesktopDirectory}
            .Select(x=>Environment.GetFolderPath(x)).Where(x=>!String.IsNullOrEmpty(x)&&!x.StartsWith(@"\\")).ToArray();
        object shell=null;
        try{
            shell=Activator.CreateInstance(kind);
            foreach(var app in apps){
                var paths=from root in roots from name in app.Skip(2).Concat(new[]{Path.GetFileName(app[2])}).Distinct() select Path.Combine(root,name+".lnk");
                string path=paths.Select(link=>Resolve(shell,app[0],link)).FirstOrDefault(p=>p!=null);
                if(path!=null)result[app[0]]=path;
            }
        }catch(COMException){}catch(UnauthorizedAccessException){}
        finally{if(shell!=null)Marshal.ReleaseComObject(shell);}
        return result;
    }
    internal static void Open(KeyValuePair<string,string> app){
        string file=app.Value,current;
        string args=Arguments(app.Key);
        if(!Allowed(app.Key,file,args)||!Find().TryGetValue(app.Key,out current)||!String.Equals(file,current,StringComparison.OrdinalIgnoreCase))
            throw new IOException("The shortcut changed. Reopen Launchers to refresh.");
        if(new DriveInfo(Path.GetPathRoot(file)).DriveType!=DriveType.Fixed)throw new IOException("Only local installed launchers are supported.");
        Game.CheckPath(Path.GetDirectoryName(file));
        if(!SteamInstall.Regular(file))throw new IOException("Launcher unavailable. Check its installation.");
        using(var p=Process.Start(new ProcessStartInfo(file,args){WorkingDirectory=Path.GetDirectoryName(file),UseShellExecute=false})){}
    }
}
