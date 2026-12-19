using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

partial class Game {
    internal string GenerationReport="";
    internal bool CanUndoFG,CanRequestFG,FGEditsPaused;
    internal static int Evidence(string line){
        if(!line.Contains("[GPU-PERF]")||!Regex.IsMatch(line,@"(?:^|\s)fg_on=1(?:\s|$)"))return 0;
        var value=Regex.Match(line,@"(?:^|\s)fg_actual_multiplier=([2-6])(?:\s|$)");
        return value.Success?value.Groups[1].Value[0]-'0':0;
    }
    // A menu can switch FG back off. Keep past evidence independent of live status.
    internal string SessionProof(){
        string file=At(@"rtx-encore-logs\rtx-encore.log");
        if(!SteamInstall.Regular(file))return "";
        Game.CheckPath(Path.GetDirectoryName(file));
        var stamp=File.GetLastWriteTime(file);
        int good=0,peak=0;
        using(var input=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
            const int limit=2097152;
            long size=input.Length,start=Math.Max(0,size-limit);
            input.Position=start;
            byte[] data=new byte[(int)(size-start)];int length=0,n;
            while(length<data.Length&&(n=input.Read(data,length,data.Length-length))!=0)length+=n;
            using(var lines=new StringReader(Encoding.UTF8.GetString(data,0,length))){
                if(start!=0)lines.ReadLine();
                string line;
                while((line=lines.ReadLine())!=null){
                    if(line.Length>16384)continue;
                    int actual=Evidence(line);
                    if(actual>0){good++;peak=Math.Max(peak,actual);}
                }
            }
        }
        return good>=2?"Previous log ("+stamp.ToString("g")+") · "+good+" samples with FG on, up to "+peak+"×. May include menus or startup.":"";
    }
    internal void CheckGeneration(){
        GenerationReport="";
        CanUndoFG=CanRequestFG=FGEditsPaused=false;
        if(Deferred||BrowseOnly||Incomplete||Blocked||Info.Protected||Ambiguous||!FoundFG)return;
        try{
            if(!FGPair)return;
            if(!SignedPair()){GenerationReport="Check NVIDIA file signatures before using a mod.";return;}
            GenerationReport="Streamline "+Encore.Version3(System.Diagnostics.FileVersionInfo.GetVersionInfo(slFiles[0]))+
                " · DLSS FG "+Encore.Version3(System.Diagnostics.FileVersionInfo.GetVersionInfo(fgFiles[0]))+" · NVIDIA signatures verified.";
            if(HasEncore&&Deck.VerifiedEncore(this)){
                if(RuntimeSet.Active(this))RuntimeSet.CheckRestore(this);
                GenerationReport+=" Encore installation verified.";
                string proof=SessionProof();
                GenerationReport+="\n"+(proof==""?"No confirmed FG samples in the recent log.":proof);
            }else if(!HasEncore&&Hardware.Current.Legacy&&!Encore.Candidate(this)&&Info.Eligible)
                GenerationReport+="\n"+(Upgrade!=null?Upgrade.Summary+"\n"+Upgrade.Details:
                    UpgradeNote!=""?UpgradeNote:"This plugin pair needs review for Encore.");
            string saved=GameFrameSettings.ReadSetting(this);
            if(saved!="")GenerationReport+="\n"+saved;
        }catch(Exception ex){
            if(Game.DiskFault(ex))throw;
            GenerationReport+="\nCheck installation or settings. "+ex.Message;
        }
    }
}
