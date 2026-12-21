using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

// The hook marker is evidence for one experimental settings layout only.
// It never authorizes installing a loader or proves that a CVar took effect.
static partial class GraphicsSwitch {
    internal const string MissingRebirthHook="No xinput1_3.dll beside ff7rebirth_.exe. The experimental Engine.ini override requires an existing FFVIIHook setup.";
    internal static bool CheckInGame(Game g){
        return g.AppId=="2909400"&&g.HasEncore&&g.FGState==FgSetting.Unsupported&&
            g.Preference!=null&&g.Preference.State==g.FGState&&g.Preference.ReaderIssue==MissingRebirthHook&&
            !g.Preference.Undo&&!g.Preference.Request&&!g.FGEditsPaused;
    }
    internal const string RebirthGuide="Use the game’s DLSS Frame Generation option if available. Only the optional Engine.ini override needs FFVIIHook. No override was applied.";
    const string RebirthBuild="23447986";
    static string RebirthIdentity(Game g){
        if(g.AppId!="2909400"||g.Install==null||g.Install.Id!=g.AppId||g.Launcher!=null||
            String.IsNullOrEmpty(g.Root)||!Eq(g.Root,g.Install.Root))
            return "The experimental Rebirth override needs a matching Steam installation. Rescan the library.";
        if(g.Install.Build!=RebirthBuild){
            string build=Regex.IsMatch(g.Install.Build??"",@"\A[0-9]{1,12}\z")?" "+g.Install.Build:"";
            return "Steam build"+build+" is unsupported for Rebirth’s experimental override. Only build "+RebirthBuild+" has a recognized layout.";
        }
        if(!g.ListedTitle||!Eq(g.Exe,Path.Combine(g.Root,@"End\Binaries\Win64\ff7rebirth_.exe"))||
            !Eq(g.Dir,Path.GetDirectoryName(g.Exe)))
            return "Rebirth’s game executable does not match the expected Win64 folder. Rescan the installation.";
        if(!Eq(g.Plugin,Path.Combine(g.Root,@"Engine\Plugins\StreamlineSubset\Binaries\ThirdParty\Win64")))
            return "Rebirth’s Streamline files are outside the recognized plugin folder. Check the installation.";
        return "";
    }
    static string RebirthHook(Game g){
        string file=g.At("xinput1_3.dll");
        const string unavailable="Couldn’t read the Rebirth INI loader safely. Close the game and check files again.";
        try{
            Game.CheckPath(g.Dir);
            if((File.GetAttributes(file)&(FileAttributes.ReparsePoint|FileAttributes.Directory|FileAttributes.System|
                FileAttributes.Offline|FileAttributes.Encrypted))!=0)return unavailable;
            using(var reader=new BinaryReader(File.OpenRead(file))){
                if(reader.BaseStream.Length>8388608||!Game.X64(reader,true))
                    return "The existing xinput1_3.dll is outside the supported 64-bit FFVIIHook layout. It was left untouched.";
                reader.BaseStream.Position=0;
                return HookMarker(reader.BaseStream)?"":"The existing xinput1_3.dll has no FFVIIHook marker. It may belong to another mod.";
            }
        }catch(FileNotFoundException){
            return MissingRebirthHook;
        }catch(UnauthorizedAccessException){return unavailable;}
        catch(IOException ex){if(Game.DiskFault(ex))throw;return unavailable;}
    }
    internal static string RebirthLayoutIssue(Game g){
        string issue=RebirthIdentity(g);
        return issue!=""?issue:RebirthHook(g);
    }
    internal static string RebirthLocation(string[] files,string expected){
        var users=files.Where(f=>Eq(Path.GetFileName(f),"GameUserSettings.ini")).ToArray();
        if(users.Length==0)return "Waiting for Rebirth’s GameUserSettings.ini. Play once and exit normally.";
        if(users.Length!=1)return "Multiple Rebirth settings folders found. Check which profile the game uses.";
        if(!Path.IsPathRooted(expected)||expected.StartsWith(@"\\")||!Eq(users[0],expected))
            return "Rebirth’s GameUserSettings.ini is outside its expected WindowsNoEditor folder in My Games.";
        var engines=files.Where(f=>Eq(Path.GetFileName(f),"Engine.ini")).ToArray();
        if(engines.Length>1||engines.Length==1&&!Eq(Path.GetDirectoryName(engines[0]),Path.GetDirectoryName(expected)))
            return "Engine.ini and GameUserSettings.ini must belong to a single Rebirth settings folder.";
        return "";
    }
    static string RebirthPrerequisite(Game g,string[] files,out string current){
        current=null;
        string expected=GameGraphics.IniPath(g.AppId);
        string location=RebirthLocation(files,expected);
        if(location!=""){
            string installation=RebirthIdentity(g);
            return installation!=""?installation:location;
        }
        string issue=RebirthLayoutIssue(g);
        if(issue!="")return issue;
        bool bom;
        current=Read(expected,out bom);
        if(Header.Matches(current).Cast<Match>().Count(m=>UserSection(m.Groups["section"].Value))!=1)
            return "Rebirth’s GameUserSettings.ini needs one recognizable player settings section.";
        return "";
    }
    static MatchFile RebirthPlan(Game g,string[] files){
        string user=files.FirstOrDefault(f=>Eq(Path.GetFileName(f),"GameUserSettings.ini"));
        string current;
        var issue=RebirthPrerequisite(g,files,out current);
        if(issue==""){
            if(Regex.IsMatch(current,@"(?i)dlss[._ -]*(?:frame[._ -]*gen|fg)|frame[._ -]*generation"))
                issue="GameUserSettings.ini already mentions frame generation. Check that choice before adding an override.";
            else{
                var plan=EnginePlan(user,"Rebirth’s experimental FFVIIHook profile");
                if(plan!=null)return plan;
                issue="Engine.ini already contains a possible override or a custom layout. Review it before adding DLSS FG.";
            }
        }
        return new MatchFile{Path=user??files.FirstOrDefault(f=>Eq(Path.GetFileName(f),"Engine.ini"))??files.FirstOrDefault(),ReaderIssue=issue};
    }
}
