using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows.Forms;

partial class Game {
    public bool Desktop;
    internal static Game DesktopApp(string exe,IEnumerable<string> drives){
        exe=Path.GetFullPath(exe);
        string path=Path.GetDirectoryName(exe),name=Path.GetFileNameWithoutExtension(exe);
        if(!drives.Any(d=>Catalog.Under(exe,d))||new DriveInfo(Path.GetPathRoot(exe)).DriveType!=DriveType.Fixed||
            Directory.GetParent(path)==null||ProtectionPath(exe)||exe.Length>256||exe.Contains("..")||exe.Contains(";")||
            Catalog.Under(exe,Environment.GetFolderPath(Environment.SpecialFolder.Windows))||
            path.Split('\\').Contains("steamapps",StringComparer.OrdinalIgnoreCase)||
            new[]{"FrameDeck","RecompLauncher","LosslessScaling","Lichii","Eden","GTA5","VODKA","setup","unins","anticheat","EasyAntiCheat","BEService","start_protected_game"}.Any(n=>name.StartsWith(n,StringComparison.OrdinalIgnoreCase)))
            throw new IOException("Choose a local non-Steam app on a selected drive. Use the library or Launchers for managed games.");
        CheckPath(path);
        var g=new Game{Desktop=true,Root=path,Dir=path,Library=path,Exe=exe,Name=name};
        Lossless.CheckExe(g,exe);
        if(!X64(exe,false))throw new IOException("Choose the 64-bit rendering executable.");
        g.Probe();
        if(g.Incomplete||g.Blocked||g.OtherGenerator||g.UnresolvedLoader||g.HasLoader(path)||Encore.Managed(g)||Package.Managed(g))
            throw new IOException("Protected, incomplete or conflicting installation. No profile changes.");
        return g;
    }
}
partial class Deck {
    void PickDesktop(){
        if(busy||diskStopped)return;
        string exe;
        using(var dialog=new OpenFileDialog{Title="Choose a non-Steam rendering app for LSFG",Filter="64-bit app|*.exe",RestoreDirectory=true}){
            if(dialog.ShowDialog(this)!=DialogResult.OK)return;
            exe=dialog.FileName;
        }
        var managed=games.FirstOrDefault(x=>x.Recomp&&Catalog.Under(exe,x.Root));
        if(managed!=null){ShowGame(managed,0);Notify("Use this game's RecompLauncher profile to avoid overlapping frame generators.");return;}
        if(!File.Exists(Lossless.FileName)){Notify("Open Lossless Scaling once to create settings.");return;}
        if(Lossless.Running("LosslessScaling")){Notify("Exit Lossless Scaling from its tray icon before changing an app profile.");return;}
        var roots=drives.ToArray();
        var job=new BackgroundWorker();busy=true;BusyState();
        job.DoWork+=delegate(object sender,DoWorkEventArgs e){
            e.Result=Game.DesktopApp(exe,roots);
        };
        job.RunWorkerCompleted+=delegate(object sender,RunWorkerCompletedEventArgs result){
            job.Dispose();if(IsDisposed)return;
            try{
                if(result.Error!=null)throw result.Error;
                var g=(Game)result.Result;
                var ls=new Lossless(Lossless.FileName);
                if(ls.Custom(g))throw new IOException("A custom Lossless Scaling profile matches this app. Your settings were preserved.");
                bool remove=ls.OwnedPath(g)!=null;
                int target=Lossless.Nominal(Benchmark.Rate());
                string question=remove?"Remove the FrameDeck LSFG profile for this app?":"Use LSFG Adaptive at "+target+" FPS for this app? Use only where permitted. Disable other frame generation and use a window or borderless mode.";
                if(!Ask(question+"\n\n"+exe+"\n\nOnly Lossless Scaling settings change. A backup will be saved.","External app profile"))return;
                ls.Edit(g,exe,target,remove);ls.Save();
                games=games.Where(x=>!x.Desktop).ToList();
                new Lossless(Lossless.FileName).AddListings(games);
                indexed=null;
                Notify(remove?"LSFG profile removed.":"LSFG profile saved. Start Lossless Scaling before using the app.");
            }catch(Exception ex){if(Game.DiskFault(ex))HaltMonitoring();else Notify(ex.Message);}
            finally{busy=false;BusyState();if(view!=null&&Visible&&indexed!=games)Filter();}
        };
        job.RunWorkerAsync();
    }
}
