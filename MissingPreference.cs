using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

// A missing option needs a schema. Follow the game's own declaration in a
// matching Unreal user section or a narrowly identified integration. Never
// copy arbitrary CVars from a game or edit its factory defaults.
static partial class GraphicsSwitch {
    const string StreamlineKey="r.Streamline.DLSSG.Enable";
    const string ConsoleSection="ConsoleVariables";
    static readonly Regex Header=new Regex(@"(?m)^[ \t]*\[(?<section>[^\]\r\n]+)\][ \t]*(?:[;#][^\r\n]*)?\r?$");
    static bool Eq(string a,string b){return String.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
    static string Project(Game g){
        if(String.IsNullOrEmpty(g.Dir)||String.IsNullOrEmpty(g.Root)||!g.Dir.EndsWith(@"\Binaries\Win64",StringComparison.OrdinalIgnoreCase))return null;
        string dir=Path.GetDirectoryName(Path.GetDirectoryName(g.Dir));
        return dir!=null&&Catalog.Under(dir,g.Root)?dir:null;
    }
    static string SectionAt(string text,int offset){
        string section="";
        foreach(Match m in Header.Matches(text)){
            if(m.Index>=offset)break;
            section=m.Groups["section"].Value.Trim();
        }
        return section;
    }
    static bool UnsafeScope(string section){
        return Regex.IsMatch(section,@"(?i)(default|factory|preset|profile|benchmark|hardwaretest|fallback|template)");
    }
    static bool UnsafeDocument(string text){
        return Regex.IsMatch(text,@"(?i)(?:<|"")(?:defaults?|factory|presets?|profiles?|templates?|benchmarks?)(?:\s|>|"")");
    }
    static bool UserSection(string value){
        return Regex.IsMatch(value,@"(?i)^/Script/[a-z0-9_]+\.[a-z0-9_]*GameUserSettings$");
    }
    static bool DisplayFile(string path){
        return Regex.IsMatch(Path.GetFileName(path),@"(?i)^(?:graphics|video|graphicssettings|videosettings|display|renderer)\.(?:ini|cfg)$");
    }
    static bool DisplaySection(string section){
        return Regex.IsMatch(section,@"(?i)^(graphics|video|display|renderer)(settings)?$");
    }
    static string[] Neighbors(string text,string section){
        var header=Unique(text,section);
        if(header==null)return new string[0];
        var next=header.NextMatch();
        int end=next.Success?next.Index:text.Length;
        return Ini.Matches(text.Substring(header.Index,end-header.Index)).Cast<Match>()
            .Select(m=>Normalize(m.Groups["key"].Value)).Where(k=>Regex.IsMatch(k,
                @"^(?:b?(?:use|enable)?(?:vsync|fullscreen|dlss)|resolution[xy]?|screenwidth|screenheight|texturequality|shadowquality|dlssquality|refreshrate|displaymode)$")).ToArray();
    }
    static MatchFile DisplayDefault(Game g,string user){
        // A shared filename alone is weak evidence. Require the same section
        // and at least two other graphics keys in both layouts.
        if(!DisplayFile(user)||String.IsNullOrEmpty(g.Root)||Catalog.Under(user,g.Root))return null;
        string source=Path.Combine(g.Root,"Config","Default"+Path.GetFileName(user));
        if(!File.Exists(source))return null;
        bool bom;
        string defaults=Read(source,out bom,true),issue;
        var option=Parse(source,defaults,out issue);
        if(option==null||option.Enabled||issue!=""||!DisplaySection(option.Section))return null;
        string current=Read(user,out bom);
        if(Neighbors(defaults,option.Section).Intersect(Neighbors(current,option.Section)).Count()<2)return null;
        return Plan(user,current,option.Key,option.On,option.Section,"the game's "+Path.GetFileName(source),false);
    }
    static Match Unique(string text,string section){
        var matches=Header.Matches(text).Cast<Match>().Where(m=>Eq(m.Groups["section"].Value.Trim(),section)).ToArray();
        if(matches.Length>1)throw new IOException("Multiple graphics sections. User settings preserved.");
        return matches.SingleOrDefault();
    }
    static string Addition(MatchFile entry){
        if(JsonDisplay(entry.Path))return JsonAddition(entry);
        string text=entry.Text;
        string nl=text.Contains("\r\n")||text==""?"\r\n":"\n";
        var header=Unique(text,entry.Section);
        string line=entry.Key+"="+entry.On+nl;
        if(header==null){
            if(entry.Section!=ConsoleSection||entry.Key!=StreamlineKey)throw new IOException("Missing matching graphics section.");
            return text+(text==""||text.EndsWith("\n")?"":nl)+"["+ConsoleSection+"]"+nl+line;
        }
        int end=text.IndexOf('\n',header.Index);
        return end<0?text+nl+line:text.Insert(end+1,line);
    }
    internal static MatchFile Plan(string path,string text,string key,string on,string section,string evidence,bool create){
        bool engine=Eq(Path.GetFileName(path),"Engine.ini");
        if(engine){
            if(key!=StreamlineKey||section!=ConsoleSection||on!="1")return null;
        }else if(DisplayFile(path)){
            if(create||!DisplaySection(section)||Unique(text,section)==null||!Explicit.IsMatch(Normalize(key))||
                Normalize(key)=="rstreamlinedlssgenable"||!new[]{"true","True","TRUE","On","ON","on"}.Contains(on))return null;
        }else if(!Eq(Path.GetFileName(path),"GameUserSettings.ini")||create||!UserSection(section)||
            !Regex.IsMatch(key,@"(?i)^b(?:Enable|Use)(?:NVIDIA)?DLSS(?:FrameGeneration|FrameGen|FG)$")||
            !new[]{"1","true","True","TRUE"}.Contains(on)||Unique(text,section)==null)return null;
        if(text.Length>500000||text.TrimStart().StartsWith("{")||text.TrimStart().StartsWith("<")||
            Regex.IsMatch(text,@"(?i)dlss[._ -]*(?:frame[._ -]*gen|fg)|streamline[._ -]*dlssg|frame[._ -]*generation|xefg|fsr[3._ -]*fg"))return null;
        string problem;
        if(Parse(path,text,out problem)!=null||problem!="")return null;
        var entry=new MatchFile{Path=path,Text=text,Key=key,On=on,Before="",Section=section,Evidence=evidence,Create=create,Insert=true};
        var test=Parse(path,Addition(entry));
        if(test==null||test.Problem!=""||!test.Enabled||!Eq(test.Section,section))return null;
        // Bind the receipt to the user's actual spelling, including letter case.
        entry.Section=test.Section;
        return entry;
    }
    internal static MatchFile FromDefaults(string user,string original,string defaults){
        string problem;
        var option=Parse("DefaultGameUserSettings.ini",defaults,out problem);
        if(option==null||option.Enabled||problem!=""||Unique(defaults,option.Section)==null)return null;
        return Plan(user,original,option.Key,option.On,option.Section,"the game's DefaultGameUserSettings.ini",false);
    }
    static MatchFile EnginePlan(string user,string reason){
        string path=Path.Combine(Path.GetDirectoryName(user),"Engine.ini");
        bool bom,create=!Game.Exists(path);
        return Plan(path,create?"":Read(path,out bom),StreamlineKey,"1",ConsoleSection,reason,create);
    }
    static bool RebirthReader(Game g,string user){
        return Eq(user,GameGraphics.IniPath(g.AppId))&&RebirthLayout(g);
    }
    internal static bool RebirthLayout(Game g){
        if(g.AppId!="2909400"||g.Install==null||g.Install.Build!="23447986"||g.Launcher!=null||!g.ListedTitle||
           !Eq(g.Exe,Path.Combine(g.Root,@"End\Binaries\Win64\ff7rebirth_.exe"))||
           !Eq(g.Dir,Path.GetDirectoryName(g.Exe))||!Eq(g.Plugin,Path.Combine(g.Root,@"Engine\Plugins\StreamlineSubset\Binaries\ThirdParty\Win64")))return false;
        // The default hook filename can also belong to unrelated software.
        // Require an identifying marker as well. Never load or install a DLL.
        string file=g.At("xinput1_3.dll");
        if(!SteamInstall.Regular(file))return false;
        Game.CheckPath(g.Dir);
        using(var r=new BinaryReader(File.OpenRead(file))){
            if(r.BaseStream.Length>8388608||!Game.X64(r,true))return false;
            r.BaseStream.Position=0;
            return HookMarker(r.BaseStream);
        }
    }
    const string HookName="ffviihook";
    static bool MarkerAt(byte[] bytes,int start,int end,int stride){
        if(start+stride*HookName.Length>end)return false;
        for(int j=0;j<HookName.Length;j++,start+=stride)
            if((bytes[start]|32)!=HookName[j]||stride==2&&bytes[start+1]!=0)return false;
        return true;
    }
    // ASCII and little-endian UTF-16 at either alignment, including a
    // marker split across reads. No full DLL allocation or string decoding.
    internal static bool HookMarker(Stream file){
        long length=file.Length;
        if(length<HookName.Length||length>8388608)return false;
        int overlap=2*HookName.Length-1,carry=0;
        byte[] bytes=new byte[32768+overlap];
        long left=length;
        while(left>0){
            int n=file.Read(bytes,carry,(int)Math.Min(32768L,left));
            if(n==0)return false;
            left-=n;
            int end=carry+n;
            for(int i=0;i<=end-HookName.Length;i++)
                if((bytes[i]|32)=='f'&&(MarkerAt(bytes,i,end,1)||MarkerAt(bytes,i,end,2)))return file.Length==length;
            carry=Math.Min(overlap,end);
            Buffer.BlockCopy(bytes,end-carry,bytes,0,carry);
        }
        return false;
    }
    internal static MatchFile Missing(Game g,string[] files,MatchFile fallback){
        if(files.Length==1&&JsonDisplay(files[0]))return JsonDefault(g,files[0],fallback);
        if(files.Length==1&&g.AppId!="2909400"&&DisplayFile(files[0]))return DisplayDefault(g,files[0])??fallback;
        var users=files.Where(p=>Eq(Path.GetFileName(p),"GameUserSettings.ini")&&
            Regex.IsMatch(p,@"(?i)\\Saved\\Config\\Windows(?:NoEditor|Client)?\\GameUserSettings\.ini$")).ToArray();
        if(users.Length!=1)return fallback;
        string user=users[0],dir=Path.GetDirectoryName(user);
        if(files.Any(p=>Eq(Path.GetFileName(p),"Engine.ini")&&!Eq(Path.GetDirectoryName(p),dir)))return fallback;
        bool bom;
        string current=Read(user,out bom);
        if(!Header.Matches(current).Cast<Match>().Any(m=>UserSection(m.Groups["section"].Value)))return fallback;
        if(Regex.IsMatch(current,@"(?i)dlss[._ -]*(?:frame[._ -]*gen|fg)|frame[._ -]*generation"))return fallback;
        if(g.AppId=="2909400"){
            if(!RebirthReader(g,user))return new MatchFile{Path=user,Problem="Rebirth needs Engine.ini support. Compatible FFVIIHook setup not identified. No DLSS FG override written."};
            return EnginePlan(user,"Rebirth's experimental FFVIIHook profile")??fallback;
        }
        MatchFile selected=null;
        foreach(string root in new[]{g.Root,Project(g)}.Where(x=>x!=null).Distinct(StringComparer.OrdinalIgnoreCase)){
            foreach(string name in new[]{"DefaultGameUserSettings.ini","DefaultEngine.ini"}){
                string source=Path.Combine(root,"Config",name);
                if(!File.Exists(source))continue;
                string defaults=Read(source,out bom,true),issue;
                var declared=Parse(source,defaults,out issue);
                if(issue!="")return fallback;
                if(declared==null)continue;
                if(selected!=null||declared.Enabled)return fallback;
                if(name=="DefaultGameUserSettings.ini")selected=FromDefaults(user,current,defaults);
                else if(declared.Key==StreamlineKey&&declared.Section==ConsoleSection&&declared.Before=="0"&&Unique(defaults,ConsoleSection)!=null)
                    selected=EnginePlan(user,"the game's DefaultEngine.ini");
                if(selected==null)return fallback;
            }
        }
        return selected??fallback;
    }

    // Distinguish adding a line from editing an existing value. If the game
    // resets the file after exit, leave the backup as a hold against reapplying.
    static string AddedBackup(MatchFile entry,string id,bool created){
        return Backup(entry,id)+(created?".created":".inserted");
    }
    internal static string RequestKey(Game g,MatchFile entry){
        string id=g.AppId;
        string backup=Added(entry,id)?AddedBackup(entry,id,Game.Exists(AddedBackup(entry,id,true))):Backup(entry,id);
        return GenerationRequest.Bind(g,entry.Path,entry.Key,entry.Section,entry.Before,backup);
    }
    static bool Added(MatchFile entry,string id){
        return Game.Exists(AddedBackup(entry,id,false))||Game.Exists(AddedBackup(entry,id,true))||
            Game.Exists(Backup(entry,id)+".receipt")||Game.Exists(Backup(entry,id)+".pending");
    }
    internal static bool CanRestore(MatchFile entry,string id){
        if(entry.Key==null||!entry.Enabled||entry.Problem!="")return false;
        string file=Backup(entry,id);
        try{
            bool bom,ignored;
            if(!Added(entry,id)){
                if(!Game.Exists(file))return false;
                PreviousToken(entry,Read(file,out ignored));
                return true;
            }
            bool created=Game.Exists(file+".created"),staged=Game.Exists(file+".pending");
            if(Game.Exists(file)||created==Game.Exists(file+".inserted")||staged==Game.Exists(file+".receipt"))return false;
            string original=Read(AddedBackup(entry,id,created),out bom);
            var record=Read(file+(staged?".pending":".receipt"),out ignored);
            if(record!=Binding(entry,id,created,original,bom,record))return false;
            string issue;
            return Parse(entry.Path,BeforeAddition(entry,created,original),out issue)==null&&issue=="";
        }catch(IOException ex){if(Game.DiskFault(ex))throw;return false;}
        catch(UnauthorizedAccessException){return false;}
    }
    static string BeforeAddition(MatchFile entry,bool create,string original){
        if(create&&original!="")throw new IOException("Unexpected file creation marker.");
        if(!create&&JsonDisplay(entry.Path))return UndoJson(entry,original);
        var recipe=Plan(entry.Path,original,entry.Key,entry.On,entry.Key==StreamlineKey?ConsoleSection:entry.Section,"backup",create);
        if(recipe==null)throw new IOException("Cannot match the saved section. User changes preserved.");
        var expected=Addition(recipe);
        string before=entry.Text;
        if(before==expected)return original;
        string line=entry.Key+"="+entry.On;
        string pattern=@"(?m)^"+Regex.Escape(line)+@"\r?\n";
        var matches=Regex.Matches(before,pattern);
        if(matches.Count!=1||SectionAt(before,matches[0].Index)!=entry.Section)
            throw new IOException("Game rewrote the DLSS FG preference. Check it before restoring.");
        return before.Remove(matches[0].Index,matches[0].Length);
    }
    static string Binding(MatchFile entry,string id,bool created,string text,bool bom,string record=null){
        var hash=TrialOutput.Digest(entry.Path.ToUpperInvariant(),id,entry.Key,entry.On,entry.Section,created?"new":"old",bom?"bom":"plain",text);
        if(!JsonDisplay(entry.Path))return hash;
        // A retry must see the same defaults. Undo instead validates the
        // original receipt, even after a game update removes those defaults.
        string proof=record==null?entry.Declaration:record.Length==129?record.Substring(0,64):null;
        if(created||!Regex.IsMatch(proof??"",@"\A[A-F0-9]{64}\z"))throw new IOException("Cannot match the graphics declaration.");
        return proof+"."+TrialOutput.Digest(hash,proof);
    }
    // An interrupted write may leave only an intent. Never retry a completed
    // receipt, a real backup, a different declaration or changed settings.
    static bool RetryAddition(MatchFile entry,string id){
        string file=Backup(entry,id);
        if(!entry.Insert||Game.Exists(file)||Game.Exists(file+".receipt")||
           Game.Exists(file+".inserted")||Game.Exists(file+".created")||!Game.Exists(file+".pending"))return false;
        bool bom=false,ignored;
        if(entry.Create?Game.Exists(entry.Path):Read(entry.Path,out bom)!=entry.Text)return false;
        return Read(file+".pending",out ignored)==Binding(entry,id,entry.Create,entry.Text,bom);
    }
    static void Stage(string pending,string binding){
        string temp=pending+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write))
            using(var writer=new StreamWriter(file))writer.Write(binding);
            File.Move(temp,pending);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    static bool WriteAddition(MatchFile entry,string id,bool restore,Action recheck){
        string path=entry.Path;
        bool create=restore?Game.Exists(AddedBackup(entry,id,true)):entry.Create;
        string backup=AddedBackup(entry,id,create),receipt=Backup(entry,id)+".receipt";
        string pending=Backup(entry,id)+".pending";
        bool staged=Game.Exists(pending);
        string record=staged?pending:receipt;
        if(restore!=Game.Exists(backup)||Game.Exists(receipt)!=(restore&&!staged)||staged&&!restore&&!RetryAddition(entry,id)||
           Game.Exists(AddedBackup(entry,id,!create))||Game.Exists(Backup(entry,id)))
            throw new IOException("Incomplete graphics backup. Check the original file before restoring.");
        bool missing=create&&!restore,bom=false,ignored;
        string before=missing?"":Read(path,out bom);
        if(before!=entry.Text||missing&&Game.Exists(path))throw new IOException("Graphics file changed. Check again after exit.");
        string after,original=null,binding;
        bool originalBom=false;
        if(!restore){
            binding=Binding(entry,id,create,before,bom);
            after=Addition(entry);
        }
        else{
            original=Read(backup,out originalBom);
            binding=Read(record,out ignored);
            if(binding!=Binding(entry,id,create,original,originalBom,binding))throw new IOException("Saved graphics key, section or backup changed. Edits preserved.");
            after=BeforeAddition(entry,create,original);
        }
        if(Encoding.UTF8.GetByteCount(after)+(bom?3:0)>524288)throw new IOException("Graphics settings would exceed the safe file size.");
        string issue;
        var check=Parse(path,after,out issue);
        if(issue!=""||(restore?check!=null:check==null||!check.Enabled||check.Key!=entry.Key))
            throw new IOException("DLSS FG change could not be verified.");
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write))
            using(var writer=new StreamWriter(output,new UTF8Encoding(bom,true)))writer.Write(after);
            recheck();
            if(restore!=Game.Exists(backup)||Game.Exists(AddedBackup(entry,id,!create))||Game.Exists(Backup(entry,id))||
                Game.Exists(pending)!=staged||Game.Exists(receipt)!=(restore&&!staged)||
                (restore||staged)&&Read(record,out ignored)!=binding||
                restore&&(Read(backup,out ignored)!=original||ignored!=originalBom)||
                (!missing&&(Read(path,out ignored)!=before||bom!=ignored))||missing&&Game.Exists(path))
                throw new IOException("Graphics settings changed during setup.");
            if(restore&&staged)File.Move(pending,receipt);
            if(!restore&&!staged)Stage(pending,binding);
            if(missing){
                using(File.Open(backup,FileMode.CreateNew,FileAccess.Write)){}
                try{File.Move(temp,path);}catch{File.Delete(backup);throw;}
            }else if(restore&&create&&after==""){
                // Archive a file we created only when it still matches the exact override.
                File.Move(path,temp+".disabled");
            }else File.Replace(temp,path,restore?temp+".bak":backup);
            if(restore&&create&&after==""?Game.Exists(path):Read(path,out ignored)!=after||ignored!=bom)
                throw new IOException("Could not confirm the saved DLSS FG preference. Review the backup.");
            if(!restore)File.Move(pending,receipt);
            else{
                var suffix="."+Guid.NewGuid().ToString("N");
                File.Move(backup,backup+suffix);File.Move(receipt,receipt+suffix);
            }
            return true;
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
}
