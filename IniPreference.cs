using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

// Adding an INI setting and removing it for external scaling need the
// same evidence. A standalone Undo only needs the original and receipt.
static partial class GraphicsSwitch {
    static readonly Regex OtherMode=new Regex(
        @"\A(?:b?(?:enable|use)?(?:nvidia|amd)?(?:fg|dlssg|lsfg|afmf|smoothmotion|fluidmotion(?:frames)?|multiframe)(?:enable|enabled|active|mode)?)\z");
    static readonly Regex GeneratorChoice=new Regex(
        @"\A(?:nvidia|amd|intel)?(?:dlssg|dlssfg|lsfg|losslessscaling|afmf|smoothmotion|fsr3fg|xefg|xessfg)(?:adaptive|dynamic|[1-6]x)?\z");
    static bool ScalarMode(string key,string value){
        if(OtherMode.IsMatch(key))return true;
        if(value.Length>96)return false;
        var mode=Normalize(value.Trim('\'','"')).Replace(" ","");
        return mode.Contains("framegen")||mode.Contains("frameinterpolation")||
            GeneratorChoice.IsMatch(mode)||OtherMode.IsMatch(mode);
    }
    static bool UnrealFile(string path){
        return Regex.IsMatch(path,@"(?i)\\Saved\\Config\\Windows(?:NoEditor|Client)?\\(?:GameUserSettings|Engine)\.ini$");
    }
    static IEnumerable<string> IniSources(Game g,string[] files){
        if(String.IsNullOrEmpty(g.Root)||g.AppId=="2909400"||g.AppId=="3669870")yield break;
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(string file in files){
            if(UnrealFile(file)){
                names.Add("DefaultGameUserSettings.ini");
                names.Add("DefaultEngine.ini");
            }else if(DisplayFile(file)&&!Catalog.Under(file,g.Root))names.Add("Default"+Path.GetFileName(file));
        }
        foreach(var root in new[]{g.Root,Project(g)}.Where(x=>x!=null).Distinct(StringComparer.OrdinalIgnoreCase))
            foreach(string name in names)yield return Path.Combine(root,"Config",name);
    }
    static MatchFile IniConflict(string path,string reason){
        return new MatchFile{Path=path,Conflict=true,Problem=reason+" Check in-game frame generation before using LSFG."};
    }
    static bool SameOverride(MatchFile saved,MatchFile option,string[] files){
        if(saved==null||saved.Key!=option.Key||!Eq(saved.Section,option.Section)||!Eq(saved.On,option.On))return false;
        string name=Path.GetFileName(saved.Path);
        if(!Eq(Path.GetFileName(option.Path),"Default"+name)||files.Count(f=>Eq(Path.GetFileName(f),name))!=1)return false;
        if(Header.Matches(saved.Text).Cast<Match>().Count(m=>Eq(m.Groups["section"].Value.Trim(),saved.Section))>1)return false;
        // An off switch in a second profile cannot establish which profile
        // takes precedence. Unreal's player and engine files must be siblings.
        return DisplayFile(saved.Path)||UnrealFile(saved.Path)&&
            files.Where(UnrealFile).All(f=>Eq(Path.GetDirectoryName(f),Path.GetDirectoryName(saved.Path)));
    }
    static MatchFile Declaration(Game g,string[] files,MatchFile saved=null){
        MatchFile selected=null;
        bool disabled=false;
        foreach(string source in IniSources(g,files)){
            try{File.GetAttributes(source);}
            catch(FileNotFoundException){continue;}
            catch(DirectoryNotFoundException){continue;}
            bool bom;
            string text=Read(source,out bom,true),issue;
            string name=Path.GetFileName(source);
            MatchFile option;
            try{
                option=Parse(source,text,out issue);
                if(option!=null)Unique(text,option.Section);
            }catch(IOException ex){
                if(Game.DiskFault(ex))throw;
                return IniConflict(files[0],name+" has an unrecognized or ambiguous graphics layout.");
            }
            if(issue!=""&&issue!=DisabledSR)return IniConflict(files[0],name+" may enable another generator.");
            if(issue==DisabledSR)disabled=true;
            if(option==null)continue;
            if(option.Enabled&&!SameOverride(saved,option,files))return IniConflict(files[0],name+" sets "+option.Key+" on by default.");
            if(selected!=null)return IniConflict(files[0],"Multiple game files declare frame generation defaults.");
            selected=option;
            selected.Declaration=TrialOutput.Digest(source,text,bom.ToString());
        }
        return disabled?null:selected;
    }
    static MatchFile IniPreference(Game g,string[] files,MatchFile undo){
        var option=Declaration(g,files);
        if(option==null||option.Conflict)return option;
        string name=Path.GetFileName(option.Path),reason="the game's "+name;
        bool bom,created=false;
        string restored=null;
        if(undo!=null){
            // Simulate the exact selective rollback including subsequent edits.
            created=Game.Exists(AddedBackup(undo,g.AppId,true));
            restored=BeforeAddition(undo,created,Read(AddedBackup(undo,g.AppId,created),out bom));
        }
        MatchFile plan=null;
        if(files.Length==1&&DisplayFile(files[0])&&DisplaySection(option.Section)){
            string path=files[0],current=restored??Read(path,out bom);
            if(Neighbors(option.Text,option.Section).Intersect(Neighbors(current,option.Section)).Count()<2)return null;
            plan=Plan(path,current,option.Key,option.On,option.Section,reason,false);
        }else{
            var users=files.Where(f=>UnrealFile(f)&&Eq(Path.GetFileName(f),"GameUserSettings.ini")).ToArray();
            if(users.Length!=1||files.Count(f=>Eq(Path.GetFileName(f),"GameUserSettings.ini"))!=1)return null;
            string user=users[0],dir=Path.GetDirectoryName(user);
            if(files.Any(f=>Eq(Path.GetFileName(f),"Engine.ini")&&!Eq(Path.GetDirectoryName(f),dir)))return null;
            bool restoringUser=undo!=null&&Eq(undo.Path,user);
            string current=restoringUser?restored:Read(user,out bom);
            if(!Header.Matches(current).Cast<Match>().Any(m=>UserSection(m.Groups["section"].Value))||
                Regex.IsMatch(current,@"(?i)dlss[._ -]*(?:frame[._ -]*gen|fg)|frame[._ -]*generation"))return null;
            if(Eq(name,"DefaultGameUserSettings.ini")&&UserSection(option.Section))
                plan=Plan(user,current,option.Key,option.On,option.Section,reason,false);
            else if(Eq(name,"DefaultEngine.ini")&&option.Key==StreamlineKey&&option.Section==ConsoleSection&&option.Before=="0"){
                if(undo!=null&&!Eq(undo.Path,Path.Combine(dir,"Engine.ini")))return null;
                plan=EnginePlan(user,reason,restored,created&&restored=="");
            }
        }
        if(plan!=null)plan.Declaration=option.Declaration;
        return plan;
    }
    static MatchFile IniFallback(Game g,MatchFile entry){
        if(g.AppId=="2909400"||g.AppId=="3669870")return null;
        var inputs=entry.Inputs??new[]{entry.Path};
        if(!Added(entry,g.AppId)){
            // Restoring an edited token explicitly sets this control off.
            // A different factory switch could still turn a generator on.
            var defaults=Declaration(g,inputs,entry);
            if(defaults!=null&&defaults.Conflict)throw new IOException(defaults.Problem);
            return null;
        }
        var plan=IniPreference(g,inputs,entry);
        if(plan==null||plan.Conflict||!Eq(plan.Path,entry.Path)||plan.Key!=entry.Key||plan.On!=entry.On||!Eq(plan.Section,entry.Section))
            throw new IOException(plan!=null&&plan.Conflict?plan.Problem:
                "Cannot confirm that removing "+entry.Key+" exposes a matching off default. Check the game’s settings before switching to LSFG.");
        return plan;
    }
}
