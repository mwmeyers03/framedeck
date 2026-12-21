using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Controls;

partial class Game {
    internal bool RuleChanged;
    internal Game ProfileIdentity(){
        var copy=new Game{Root=Root,Exe=Exe,Name=Name,AppId=AppId,Install=new SteamInstall()};
        if(Launcher!=null)copy.Install.Launcher=new LauncherEntry{Store=Launcher.Store};
        foreach(var file in binaries)copy.binaries.Add(file);
        return copy;
    }
}

partial class Lossless {
    // Check only the saved rule and executable. This must never authorize
    // an edit, a helper start or a claim about capture.
    internal bool SameRule(Game identity,string file,int target,bool shared){
        var profile=Own(identity);
        if(profile==null||!Auto(profile)||!Equal(Value(profile,"Path"),file)||
            Shared(profile)!=shared||OwnedTarget(identity)!=target||StaleShared(identity)||
            Overlaps(identity,file)||identity.ScannedBinary(file)==null)return false;
        Game.CheckPath(Path.GetDirectoryName(file));
        return SteamInstall.Regular(file);
    }
}

sealed class RuleAudit {
    readonly Game identity;
    readonly string file;
    readonly int target;
    readonly bool shared;
    internal bool Match;
    internal RuleAudit(Game game){
        identity=game.ProfileIdentity();file=game.Scaling.File;target=game.Scaling.Target;shared=game.Scaling.Shared;
    }
    internal static void Read(string path,RuleAudit[] checks,CancellationToken token){
        var settings=Lossless.Survey(path);
        foreach(var item in checks){
            token.ThrowIfCancellationRequested();
            try{item.Match=settings.SameRule(item.identity,item.file,item.target,item.shared);}
            catch(Exception ex){if(Game.DiskFault(ex))throw;item.Match=false;}
        }
        // A simultaneous save invalidates every result, including matches.
        settings.RequireUnchanged(false);
    }
}

partial class Deck {
    void CheckRules(TextBlock progress,Button button){
        if(page!=HealthPage||busy||diskStopped||checkingLaunch||auditToken!=null)return;
        var inventory=games;
        var entries=games.Where(g=>SetupResult.Include(g)&&!g.Deferred&&!g.BrowseOnly&&g.Install!=null&&
            !g.Ambiguous&&!g.Incomplete&&g.Scaling!=null&&g.Scaling.File!=null&&g.Scaling.Matched&&
            !g.ReviewScaling&&!g.Scaling.NeedsProof).Select(g=>new HealthEntry(this,g,DateTime.UtcNow)).ToArray();
        if(entries.Length==0){progress.Text="No matched LSFG profiles to check. Review unverified games first.";return;}
        var work=entries.Select(x=>new RuleAudit(x.Setup.Game)).ToArray();
        var source=auditToken=new CancellationTokenSource();
        var token=source.Token;
        source.CancelAfter(30000);
        var dispatcher=view.Dispatcher;
        button.IsEnabled=false;
        progress.Text="Comparing "+work.Length+" saved profiles with the scanned executables…";
        ThreadPool.QueueUserWorkItem(delegate{
            Exception issue=null;
            try{RuleAudit.Read(Lossless.FileName,work,token);}
            catch(Exception ex){issue=ex;}
            if(dispatcher.HasShutdownStarted){source.Dispose();return;}
            dispatcher.BeginInvoke(new Action(delegate{
                bool current=auditToken==source;
                if(current)auditToken=null;
                source.Dispose();
                if(IsDisposed||Disposing)return;
                if(issue!=null&&Game.DiskFault(issue)){HaltMonitoring();return;}
                if(!current)return;
                button.IsEnabled=true;
                if(page!=HealthPage||busy||diskStopped||checkingLaunch||inventory!=games||
                    token.IsCancellationRequested||entries.Any(x=>!x.Current(this,DateTime.UtcNow))){
                    progress.Text="Library changed or check timed out. Check LSFG again.";return;
                }
                int matches=0;
                for(int i=0;i<work.Length;i++){
                    bool match=issue==null&&work[i].Match;
                    entries[i].Setup.Game.RuleChanged=!match;
                    if(match)matches++;
                }
                indexed=null;
                progress.Text=issue!=null?"Couldn’t verify the settings file. Wait for Lossless Scaling to finish saving, then retry.":
                    matches+" of "+work.Length+" LSFG rules still match   ·   "+DateTime.Now.ToString("t")+
                    (matches==work.Length?"   ·   Capture needs an in-game check.":"   ·   Open Review for changed rules.");
                if(refreshAfterAudit!=null)refreshAfterAudit();
            }));
        });
    }
}
