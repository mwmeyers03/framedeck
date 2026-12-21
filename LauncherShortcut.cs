using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;

// Only the per-user Longshot Launcher shortcut is eligible. Never create a
// missing link, migrate a target, or infer consent from a mod installation.
sealed class LauncherShortcut {
    const string Pause="pause-longshot-link.txt",Choice="Preserve launcher shortcuts v1";
    internal static bool Enabled(string home){
        try{Game.CheckPath(home);File.GetAttributes(Path.Combine(home,Pause));return false;}
        catch(FileNotFoundException){return true;}
        catch(Exception e){if(Game.DiskFault(e))throw;return false;}
    }
    internal static void Set(string home,bool enabled){
        if(enabled&&!ScalingApp.Enabled(home,Pause,Choice))throw new IOException("Check the shortcut hold file.");
        ScalingApp.Set(home,!enabled,Pause,Choice);
        if(!enabled)Retire(Path.Combine(home,"longshot-link-v1.dat"));
    }
    static void Retire(string path){
        if(SteamInstall.Regular(path))File.Move(path,path+"."+Guid.NewGuid().ToString("N")+".retired");
    }
    readonly string home,link,app,launcher,record;
    internal LauncherShortcut(string home,string link,string app,string launcher){
        this.home=home;this.link=link;this.app=app;this.launcher=launcher;
        record=Path.Combine(home,"longshot-link-v1.dat");
    }
    internal static void CheckInstalled(string home,Func<bool> idle){
#if !FRAMEDECK_TEST
        var app=Path.Combine(home,@"App\FrameDeck.exe");
        var folder=Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        if(!Longshot.HasLayer||!String.Equals(app,System.Windows.Forms.Application.ExecutablePath,StringComparison.OrdinalIgnoreCase)||
            String.IsNullOrEmpty(folder)||!SteamInstall.Regular(Longshot.LauncherPath))return;
        var check=new LauncherShortcut(home,Path.Combine(folder,"Longshot Launcher.lnk"),app,Longshot.LauncherPath);
        check.Check(delegate{
            if(!AutoInstall.Full(home)||InstallWatch.Load(home)==null||Longshot.Queued()||!idle()||
               Lossless.Running("LongshotLauncher")||Lossless.Running("Longshot")||Lossless.Running("longshot-game"))return false;
            var game=new Longshot();
            if(!game.Managed)return false;
            game.Play4x(true,true); // verify receipt, layer, renderer, settings and competing profiles; no launch
            return true;
        });
#endif
    }
    static object Field(object o,string name){
        return o.GetType().InvokeMember(name,BindingFlags.GetProperty,null,o,null);
    }
    // WSH reads a disposable copy. No Save, Resolve or ShellExecute on the
    // original. Reject arguments, elevation, custom icons, hotkeys or styles.
    bool Exact(byte[] data,bool managed){
        if(data.Length<76||data.Length>16384||BitConverter.ToUInt32(data,0)!=76||
            BitConverter.ToUInt32(data,20)!=(managed?0x40ffu:0x40dfu)||
            BitConverter.ToUInt32(data,56)!=0||BitConverter.ToUInt32(data,60)!=1||
            BitConverter.ToUInt16(data,64)!=0)return false;
        string target=managed?app:launcher;
        string temp=Path.Combine(home,Guid.NewGuid().ToString("N")+".lnk");
        object shell=null,item=null;
        using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write))f.Write(data,0,data.Length);
        try{
            shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true));
            item=shell.GetType().InvokeMember("CreateShortcut",BindingFlags.InvokeMethod,null,shell,new object[]{temp});
            return String.Equals((string)Field(item,"TargetPath"),target,StringComparison.OrdinalIgnoreCase)&&
                String.Equals((string)Field(item,"WorkingDirectory"),Path.GetDirectoryName(target),StringComparison.OrdinalIgnoreCase)&&
                (string)Field(item,"Arguments")== (managed?"--longshot-launcher":"")&&
                (string)Field(item,"Description")== (managed?"Open Longshot Launcher with the FrameDeck 4x helper":"Longshot Launcher")&&
                String.Equals((string)Field(item,"IconLocation"),launcher+",0",StringComparison.OrdinalIgnoreCase)&&
                String.IsNullOrEmpty((string)Field(item,"Hotkey"))&&
                Convert.ToInt32(Field(item,"WindowStyle"))==1;
        }finally{
            if(item!=null)Marshal.ReleaseComObject(item);
            if(shell!=null)Marshal.ReleaseComObject(shell);
            File.Delete(temp);
        }
    }
    static byte[] Read(string path,int limit){
        Game.CheckPath(Path.GetDirectoryName(path));
        if(!SteamInstall.Regular(path))throw new IOException("Shortcut or receipt unavailable.");
        using(var s=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
            if(s.Length>limit)throw new IOException("Unexpected shortcut size.");
            return new BinaryReader(s).ReadBytes((int)s.Length);
        }
    }
    static string Digest(byte[] bytes){
        using(var sha=System.Security.Cryptography.SHA256.Create())return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","");
    }
    static void NewFile(string file,byte[] bytes){
        using(var f=new FileStream(file,FileMode.CreateNew,FileAccess.Write))f.Write(bytes,0,bytes.Length);
    }
    internal static bool UpdateWindow(DateTime exe,DateTime shortcut,DateTime now){
        return shortcut>=exe&&shortcut-exe<=TimeSpan.FromSeconds(15)&&now>=shortcut.AddSeconds(5);
    }
    // Never restore from a generic stock launch. Require a previous exact
    // managed link, the updater's .old executable and a synchronized rewrite.
    internal bool Check(Func<bool> verified){
        if(!Enabled(home)||!SteamInstall.Regular(launcher)||!SteamInstall.Regular(app))return false;
        if(!SteamInstall.Regular(link)){
            if(!Game.Exists(link))Retire(record);
            return false;
        }
        var before=Read(link,16384);
        var stamp=SettingsSweep.Identity(launcher);
        string identity=TrialOutput.Digest(stamp,Digest(before));
        string[] saved=Game.Exists(record)?System.Text.Encoding.UTF8.GetString(Read(record,32768)).Split('\n'):new string[0];
        if(saved.Length!=0&&saved.Length!=3)return false;
        if(saved.Length==3&&saved[0]==identity)return false;
        if(Exact(before,true)){
            if(!verified()||!Enabled(home))return false;
            var hash=RuntimeSet.Hash(launcher);
            if(SettingsSweep.Identity(launcher)!=stamp||!before.SequenceEqual(Read(link,16384)))return false;
            var temp=record+"."+Guid.NewGuid().ToString("N");
            NewFile(temp,System.Text.Encoding.UTF8.GetBytes(identity+"\n"+hash+"\n"+Convert.ToBase64String(before)));
            if(saved.Length==0)File.Move(temp,record);else File.Replace(temp,record,null);
            return false;
        }
        if(saved.Length!=3)return false;
        var file=new FileInfo(launcher);
        if(DateTime.UtcNow<File.GetLastWriteTimeUtc(link).AddSeconds(5))return false;
        if(!Exact(before,false)||BitConverter.ToInt64(before,44)!=file.LastWriteTimeUtc.ToFileTimeUtc()||
            BitConverter.ToUInt32(before,52)!=file.Length||
            !UpdateWindow(file.LastWriteTimeUtc,File.GetLastWriteTimeUtc(link),DateTime.UtcNow)){
            // Seeing a user edit invalidates the old choice even if a later
            // updater replaces the edited link with an otherwise valid stock one.
            Retire(record);
            return false;
        }
        if(!SteamInstall.Regular(launcher+".old"))return false;
        byte[] managed=Convert.FromBase64String(saved[2]);
        if(!Exact(managed,true)||!verified())return false;
        using(var current=File.OpenRead(launcher))
        using(var old=File.OpenRead(launcher+".old")){
            if(RuntimeSet.Hash(launcher+".old")!=saved[1]||RuntimeSet.Hash(launcher)==saved[1]||
                SettingsSweep.Identity(launcher)!=stamp||!Enabled(home))return false;
            return Restore(link,before,managed,()=>Enabled(home)&&verified()&&Enabled(home)&&
                SettingsSweep.Identity(launcher)==stamp&&UpdateWindow(file.LastWriteTimeUtc,File.GetLastWriteTimeUtc(link),DateTime.UtcNow));
        }
    }
    internal static bool Restore(string path,byte[] expected,byte[] replacement,Func<bool> confirm){
        var token=path+"."+Guid.NewGuid().ToString("N");
        string backup=token+".bak",temp=token+".tmp";
        if(!Read(path,16384).SequenceEqual(expected)||!confirm()||!Read(path,16384).SequenceEqual(expected))return false;
        NewFile(temp,replacement);
        try{
            // Move, verify the displaced bytes, then publish without overwrite.
            // A competing writer keeps the destination and both versions survive.
            File.Move(path,backup);
            try{
                if(!Read(backup,16384).SequenceEqual(expected))return false;
                File.Move(temp,path);
                return true;
            }finally{if(!Game.Exists(path))File.Move(backup,path);}
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
}
