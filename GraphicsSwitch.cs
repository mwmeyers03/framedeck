using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

// One short-lived inventory. Missing paths are normal, access errors are not.
// Check ancestors before descending, including on a missing final component.
internal sealed class SettingsPathProbe {
    [System.Runtime.InteropServices.DllImport("kernel32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode,
        ExactSpelling=true,SetLastError=true)]
    static extern uint GetFileAttributesW(string path);
    readonly HashSet<string> directories=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    internal static bool Accept(uint value,int error,bool folder,bool root) {
        if(value==UInt32.MaxValue) {
            if(!root && (error==2 || error==3))return false;
            throw new IOException("Could not verify a graphics settings location. Check access and reconnect missing drives. Windows error "+error+".",
                unchecked((int)0x80070000)|error);
        }
        var flags=(FileAttributes)value;
        if((flags&(FileAttributes.Offline|FileAttributes.ReparsePoint))!=0 ||
            ((flags&FileAttributes.Directory)!=0)!=folder)
            throw new IOException("A graphics settings location is linked, offline or the wrong type. Check the folder and rescan with F5.");
        return true;
    }
    static bool Attribute(string path,bool folder,bool root) {
        uint flags=GetFileAttributesW(path);
        int error=flags==UInt32.MaxValue?System.Runtime.InteropServices.Marshal.GetLastWin32Error():0;
        return Accept(flags,error,folder,root);
    }
    static string Local(string path) {
        if(String.IsNullOrEmpty(path) || path.Length<3 || path[1]!=':' || path[2]!=Path.DirectorySeparatorChar ||
            path.Length>=260 || !String.Equals(Path.GetFullPath(path),path,StringComparison.OrdinalIgnoreCase))
            throw new IOException("Cannot verify the graphics settings path. Check its location and rescan with F5.");
        return path;
    }
    bool Walk(string path) {
        if(directories.Contains(path))return true;
        string parent=Path.GetDirectoryName(path);
        if(parent!=null && !Walk(parent))return false;
        if(!Attribute(path,true,parent==null))return false;
        directories.Add(path);
        return true;
    }
    internal bool Folder(string path) { return Walk(Local(path)); }
    internal bool FilePresent(string path) {
        string parent=Path.GetDirectoryName(Local(path));
        if(parent==null)throw new IOException("Expected a graphics settings file, not a drive.");
        return Walk(parent) && Attribute(path,false,false);
    }
}

// Write only user preferences. Project defaults are read-only evidence.
static partial class GraphicsSwitch {
    const string DisabledSR="DLSS is explicitly disabled. Upscaling choice preserved.";
    internal sealed class MatchFile {
        internal string Path,Key,Before,On,Text,Problem="",ProblemFile;
        internal string Section="",Evidence="",Declaration,ReaderIssue="",XmlEdit;
        internal string[] Inputs;
        internal bool Conflict,Insert,Create;
        internal int Offset;
        internal bool Enabled {get{return Key!=null&&Before==On;}}
        internal bool GeneratorRisk {get{return Enabled||Conflict&&Problem!=DisabledSR;}}
        internal string Replace(string token){return Text.Remove(Offset,Before.Length).Insert(Offset,token);}
    }
    static readonly string[] subfolders={"","Config","Settings",@"Saved\Config\Windows",@"Saved\Config\WindowsNoEditor",@"Saved\Config\WindowsClient"};
    static readonly HashSet<string> names=new HashSet<string>(StringComparer.OrdinalIgnoreCase){
        "GameUserSettings","GraphicsSettings","VideoSettings","UserSettings","graphics","video","renderer","settings","display","options","user","config"
    };
    static bool SafeName(string value){
        return !String.IsNullOrWhiteSpace(value)&&value.Length>=3&&value.Length<=120&&value==value.Trim()&&!value.EndsWith(".")&&
            value.IndexOfAny(Path.GetInvalidFileNameChars())<0&&!Regex.IsMatch(value,@"(?i)^(windows|system|game|game64|client|unreal|engine|steam|launcher|win64|unity|binaries|microsoft|config|common|shipping|saved|play|users|desktop|documents|default|application data|temp|program files|appdata|shared|public|downloads|settings|games|epic games|redist)$");
    }
    static IEnumerable<string> Roots(Game g){
        var titles=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(string name in new[]{g.Name,Path.GetFileName(g.Root)}){
            if(SafeName(name))titles.Add(name);
        }
        string project=Project(g);
        if(project!=null&&SafeName(Path.GetFileName(project)))titles.Add(Path.GetFileName(project));
        string docs=Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        string profile=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach(string parent in new[]{Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),docs,
            docs==""?"":Path.Combine(docs,"My Games"),profile==""?"":Path.Combine(profile,"Saved Games")})
            if(!String.IsNullOrEmpty(parent)&&!parent.StartsWith(@"\\")&&Path.IsPathRooted(parent))
                foreach(string name in titles)yield return Path.Combine(parent,name);
    }
    static IEnumerable<string> Folders(Game g){
        var paths=new SettingsPathProbe();
        foreach(string root in Roots(g).Distinct(StringComparer.OrdinalIgnoreCase)){
            if(!paths.Folder(root))continue;
            Game.CheckPath(root);
            foreach(string sub in subfolders)yield return Path.Combine(root,sub);
        }
        if(GameGraphics.Supported(g.AppId)&&g.AppId!="3768760"){
            string path=GameGraphics.IniPath(g.AppId);
            if(Path.IsPathRooted(path))yield return Path.GetDirectoryName(path);
        }
        foreach(string folder in new[]{g.Root,Project(g)}.Where(p=>p!=null).Distinct(StringComparer.OrdinalIgnoreCase))
            foreach(string sub in subfolders.Where(s=>s.StartsWith(@"Saved\")))yield return Path.Combine(folder,sub);
    }
    internal static IEnumerable<string> PlayerFiles(Game g,int budget=Int32.MaxValue){
        return Files(Folders(g),budget);
    }
    internal sealed class SettingsConflict : IOException {
        internal SettingsConflict(string message):base(message){}
        internal SettingsConflict(string first,string second):base(
            Eq(Path.GetFileName(first),Path.GetFileName(second))?
            "Multiple profiles contain a DLSS FG switch in "+Path.GetFileName(first)+". Settings left alone.":
            Path.GetFileName(first)+" and "+Path.GetFileName(second)+" both contain a DLSS FG switch. Settings left alone."){}
    }
    internal sealed class ProbeLimit : IOException {
        internal ProbeLimit():base("Too many files for a quick settings check."){}
    }
    internal static IEnumerable<string> Files(IEnumerable<string> folders,int budget=Int32.MaxValue,Action<string> visit=null){
        int count=0;
        var paths=new SettingsPathProbe();
        foreach(string dir in folders.Distinct(StringComparer.OrdinalIgnoreCase)){
            if(!paths.Folder(dir))continue;
            Game.CheckPath(dir);
            foreach(string file in Directory.EnumerateFiles(dir)){
                if(--budget<0)throw new ProbeLimit();
                if(visit!=null)visit(file);
                bool engine=Path.GetFileName(file).Equals("Engine.ini",StringComparison.OrdinalIgnoreCase)&&
                    Regex.IsMatch(dir,@"(?i)\\Saved\\Config\\Windows(?:NoEditor|Client)?$");
                if(!engine&&(!names.Contains(Path.GetFileNameWithoutExtension(file))||
                   !Regex.IsMatch(Path.GetExtension(file),@"(?i)^\.(ini|cfg|json|xml)$")))continue;
                if(++count>24)throw new SettingsConflict("More than 24 graphics files found. Automatic edits paused for this game.");
                yield return file;
            }
        }
    }
    static readonly Regex Ini=new Regex(@"(?m)^[ \t]*(?<key>[a-zA-Z0-9_.-]+)[ \t]*=[ \t]*(?<value>[^;\r\n#]*?)[ \t]*(?:[;#][^\r\n]*)?\r?$",RegexOptions.None,TimeSpan.FromMilliseconds(250));
    static readonly Regex Json=new Regex(@"""(?<key>[a-zA-Z0-9_.-]+)""\s*:\s*(?<value>""[^""\\]*""|[a-zA-Z0-9_.-]+)(?=\s*[,}])");
    static readonly Regex XmlValue=new Regex(@"<(?<key>[a-zA-Z0-9_.-]+)(?:\s*>\s*(?<value>[a-zA-Z0-9_.-]+)\s*</\k<key>\s*>|\s+(?:value|enabled)\s*=\s*""(?<value>[a-zA-Z0-9_.-]+)""\s*/>)");
    static readonly Regex Explicit=new Regex(@"^(?:m?b)?(?:(?:enable|use)?(?:nvidia)?dlss(?:framegen(?:eration)?|fg)|(?:nvidia)?dlss(?:framegen(?:eration)?|fg)enabled|rstreamlinedlssgenable)$");
    static string Normalize(string name){return name.Replace("_","").Replace(".","").Replace("-","").ToLowerInvariant();}
    static bool XmlOff(string value){return value=="false"||value=="0"||value=="off"||value=="disabled";}
    internal static MatchFile Parse(string file,string text){
        string issue;
        return Parse(file,text,out issue);
    }
    static MatchFile Parse(string file,string text,out string issue){
        issue="";
        if(text.IndexOf('\0')>=0)throw new IOException("Unsupported settings encoding.");
        bool xml=Path.GetExtension(file).Equals(".xml",StringComparison.OrdinalIgnoreCase);
        bool json=Path.GetExtension(file).Equals(".json",StringComparison.OrdinalIgnoreCase)||text.TrimStart().StartsWith("{");
        bool customXml=false,displayXml=xml&&XmlDisplay(file);
        int possibleModes=0;
        string xmlParent="";
        if(xml){
            try{
                var namesSeen=new HashSet<string>();
                using(var reader=XmlReader.Create(new StringReader(text),new XmlReaderSettings{
                    DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=524288})){
                    while(reader.Read()){
                        if(reader.Depth>32||reader.NodeType==XmlNodeType.CDATA||
                            reader.NodeType==XmlNodeType.ProcessingInstruction||reader.NodeType==XmlNodeType.Comment&&reader.Value.Contains("<"))
                            throw new IOException("Custom graphics XML preserved.");
                        if(!displayXml)continue;
                        if(reader.NodeType==XmlNodeType.Element){
                            string name=Normalize(reader.LocalName);
                            xmlParent=reader.IsEmptyElement?"":name;
                            if(reader.NamespaceURI!=""||UnsafeScope(name)||!namesSeen.Add(name))customXml=true;
                            if(!Explicit.IsMatch(name)&&GeneratorLabel(name))possibleModes++;
                            while(reader.MoveToNextAttribute()){
                                if(reader.Name!="value"&&reader.Name!="enabled")customXml=true;
                                if(GeneratorLabel(reader.Value)&&!(reader.Name=="value"&&UpscalingOnly(name,reader.Value))||
                                    GeneratorLabel(reader.LocalName)&&!XmlOff(reader.Value.ToLowerInvariant()))
                                    issue="Another graphics mode needs review.";
                            }
                            reader.MoveToElement();
                        }else if(reader.NodeType==XmlNodeType.EndElement)xmlParent="";
                        else if(reader.NodeType==XmlNodeType.Text&&GeneratorLabel(reader.Value)&&!UpscalingOnly(xmlParent,reader.Value))
                            issue="Another graphics mode needs review.";
                    }
                }
            }catch(XmlException){throw new IOException("Could not validate graphics XML.");}
        }else if(json){
            if(!text.TrimStart().StartsWith("{")||!text.TrimEnd().EndsWith("}")||text.Contains(@"\u"))
                throw new IOException("Custom JSON settings preserved.");
            try{
                using(var reader=JsonReaderWriterFactory.CreateJsonReader(Encoding.UTF8.GetBytes(text),
                    new XmlDictionaryReaderQuotas{MaxDepth=32,MaxStringContentLength=524288,MaxNameTableCharCount=65536}))
                    while(reader.Read()){}
            }catch(XmlException){throw new IOException("Could not validate graphics JSON.");}
        }
        if(xml||json){
            // A nested object, attribute or other unparsed shape could conceal
            // an active generator, even when another file has a known key.
            string other=(xml?XmlValue:Json).Replace(text,"");
            if(Regex.IsMatch(Normalize(other),@"framegen|frameinterpolation|dlssfg|streamlinedlssg|fsr3?fg|xefg|fidelityfxfi")||
                json&&Regex.IsMatch(Normalize(other),@"lsfg|smoothmotion|afmf|fluidmotion|multiframe|""(?:b?(?:enable|use)?fg(?:enabled|mode)?)"""))
                issue="Unrecognized frame generation setting. Other generators left alone.";
        }
        MatchFile result=null;
        foreach(Match entry in (xml?XmlValue:json?Json:Ini).Matches(text)){
            string key=entry.Groups["key"].Value,k=Normalize(key);
            var token=entry.Groups["value"];
            string v=token.Value.ToLowerInvariant();
            if(!Explicit.IsMatch(k)){
                // Count an XML mode as inactive only if it is one complete
                // scalar the existing reader recognizes as explicitly off.
                if(displayXml&&GeneratorLabel(k)&&XmlOff(v))possibleModes--;
                if((!xml&&ScalarMode(k,v)||k.Contains("framegen")||k.Contains("frameinterpolation")||k.Contains("dlssfg")||
                    k.Contains("fsrfg")||k.Contains("fsr3fg")||k.Contains("xefg")||k=="rfidelityfxfienabled"||
                    k=="benablefsr3"||k=="rstreamlinedlssgmode")&&
                    v!="false"&&v!="0"&&v!="off"&&v!="\"off\""&&v!="disabled")
                    issue="Another frame generation setting needs review.";
                if(k=="dlss"||k=="bdlss"||k=="benabledlss"||k=="enabledlss"||k=="usedlss"||k=="dlssenabled"||k=="busedlss"||k=="rngxdlssenable"){
                    string choice=v.Trim('"','\'');
                    if(issue==""&&(choice=="0"||choice=="false"||choice=="off"||choice=="disabled"))
                        issue=DisabledSR;
                }
                continue;
            }
            if(result!=null)throw new SettingsConflict("Multiple DLSS FG controls. No automatic change.");
            string on=null;
            if(v=="true"||v=="false")on=v=="true"?token.Value:token.Value=="False"?"True":token.Value=="FALSE"?"TRUE":"true";
            if(!json&&(k.StartsWith("benable")||k.StartsWith("buse")||k=="rstreamlinedlssgenable")&&(v=="0"||v=="1"))on="1";
            if(!json&&(v=="off"||v=="on"))on=v=="on"?token.Value:token.Value=="Off"?"On":token.Value=="OFF"?"ON":"on";
            if(on==null)throw new IOException("Unknown DLSS FG value. Preserving the game's choice.");
            string section=xml||json?"":SectionAt(text,entry.Index);
            if(UnsafeScope(section)||((xml||json)&&UnsafeDocument(text)))
                throw new IOException("Multiple profiles or default graphics values. Keeping your settings.");
            result=new MatchFile{Path=file,Text=text,Key=key,Before=token.Value,Offset=token.Index,On=on,Section=section};
        }
        if(possibleModes>0)issue="Another graphics mode needs review.";
        // Preserve legacy undo for existing explicit preferences. The smaller
        // XML insertion grammar applies only to a missing control.
        if(customXml&&result!=null)result.ReaderIssue="Custom XML layout. Frame generation edits paused.";
        if(result!=null)result.Problem=issue;
        return result;
    }
    static string Read(string path,out bool bom,bool readOnly=false){
        Game.CheckPath(Path.GetDirectoryName(path));
        if(!SteamInstall.Regular(path)||new FileInfo(path).Length>524288||
           (File.GetAttributes(path)&(FileAttributes.Encrypted|(readOnly?0:FileAttributes.ReadOnly)))!=0)
            throw new IOException("Nonlocal or custom game settings preserved.");
        var bytes=File.ReadAllBytes(path);
        bom=bytes.Take(3).SequenceEqual(Encoding.UTF8.GetPreamble());
        try{return new UTF8Encoding(false,true).GetString(bytes,bom?3:0,bytes.Length-(bom?3:0));}
        catch(DecoderFallbackException){throw new IOException("Unsupported graphics settings encoding.");}
    }
    internal static MatchFile Find(IEnumerable<string> files){
        MatchFile found=null,first=null;
        string conflict="",origin=null;
        foreach(string file in files){
            bool bom;string issue;
            var entry=Parse(file,Read(file,out bom),out issue);
            if(issue!=""&&(issue!=DisabledSR||conflict=="")){conflict=issue;origin=file;}
            if(first==null)first=new MatchFile{Path=file,Problem="No explicit DLSS FG switch in the detected settings."};
            if(entry==null)continue;
            if(found!=null)throw new SettingsConflict(found.Path,entry.Path);
            found=entry;
        }
        if(conflict!=""){
            var item=found??first;
            item.Problem=conflict;item.ProblemFile=origin;item.Conflict=true;return item;
        }
        return found??first??new MatchFile{Problem="Waiting for a supported graphics file. Some games create one on first exit."};
    }
    internal static MatchFile Find(Game g){
        return Find(g,PlayerFiles(g).ToArray());
    }
    internal static MatchFile Find(Game g,string[] files){
        var entry=Find(files);
        if(entry.Enabled)entry.Inputs=files;
        if(!entry.Enabled&&(entry.Key!=null||entry.Problem==DisabledSR)&&!entry.GeneratorRisk){
            var defaults=Declaration(g,files,entry);
            if(defaults!=null&&defaults.Conflict)return defaults;
        }
        if(!entry.GeneratorRisk&&(entry.Key!=null||entry.Conflict||files.Length>1)){
            var conflict=StructuredRisk(g,files,entry);
            if(conflict!=null)return conflict;
        }
        if(entry.Key!=null&&!entry.Conflict&&Normalize(entry.Key)=="rstreamlinedlssgenable"){
            if(!Eq(Path.GetFileName(entry.Path),"Engine.ini")||!Eq(entry.Section,ConsoleSection))
                entry.ReaderIssue="Streamline overrides require Engine.ini and the ConsoleVariables section.";
            else if(DuplicateConsole(entry.Text)){
                entry.Conflict=true;
                entry.Problem="Engine.ini contains multiple ConsoleVariables sections. Review the existing override.";
            }
            else if(g.AppId=="2909400"){
                string unused;
                entry.ReaderIssue=Eq(entry.Key,StreamlineKey)?RebirthPrerequisite(g,files,out unused):
                    "Rebirth’s Engine.ini uses an unrecognized Streamline key. The saved value was preserved.";
            }
        }
        if(entry.Key!=null||entry.Conflict)return entry;
        return Missing(g,files,entry);
    }
    internal static string Status(MatchFile entry,string id,bool? canUndo=null){
        bool ignored;
        return Status(entry,id,out ignored,canUndo);
    }
    internal static string Status(MatchFile entry,string id,out bool saved,bool? canUndo=null){
        saved=false;
        string source=entry.ReaderIssue!=""?entry.Path:entry.ProblemFile??entry.Path;
        string prefix=source==null?"":Path.GetFileName(source)+" · ";
        if(entry.ReaderIssue!="")return prefix+(entry.Enabled?"Override saved, activation unverified. ":"")+entry.ReaderIssue;
        if(entry.Enabled&&entry.Problem==""&&(Added(entry,id)||Game.Exists(Backup(entry,id)))&&!(canUndo??CanRestore(entry,id)))
            return prefix+"DLSS FG is saved on. Backup no longer matches. Review before restoring.";
        if(entry.Key!=null&&entry.Problem==""&&Unfinished(entry,id)){
            if(canUndo??CanRestore(entry,id))
                return prefix+"Setup was interrupted after saving. Undo DLSS FG is available. Activation is unverified.";
            return prefix+(RetryAddition(entry,id)?"Interrupted before saving. Safe to retry this DLSS FG setting.":
                "Interrupted setup. Settings changed or a backup already exists. Review before retrying.");
        }
        if(entry.Key!=null&&entry.Problem==""&&!entry.Enabled&&!Pending(entry,id))
            return prefix+"DLSS FG preference changed since setup. Automatic edits paused for this file.";
        if(entry.Insert)return prefix+"Can add "+entry.Key+" using "+entry.Evidence+".";
        saved=entry.Path!=null&&entry.Enabled&&!entry.Conflict&&entry.Problem=="";
        if(entry.Problem==""&&entry.Enabled&&entry.Key==StreamlineKey)return prefix+"DLSS FG requested via Streamline. Activation needs gameplay evidence.";
        return prefix+(entry.Problem!=""?entry.Problem:"Saved DLSS FG "+(entry.Enabled?"on":"off")+" · "+entry.Key);
    }
    static string Backup(MatchFile entry,string id){
        if(!Regex.IsMatch(id??"",@"\A[0-9]{1,32}\z"))throw new IOException("Missing game identifier.");
        return entry.Path+".FrameDeck-DLSSFG-"+id+".bak";
    }
    internal static bool Unfinished(MatchFile entry,string id){return Game.Exists(Backup(entry,id)+".pending");}
    internal static bool Pending(MatchFile entry,string id){
        return entry.Key!=null&&entry.Problem==""&&entry.ReaderIssue==""&&!entry.Enabled&&!Game.Exists(Backup(entry,id))&&(!Added(entry,id)||RetryAddition(entry,id));
    }
    static string PreviousToken(MatchFile entry,string original){
        var prior=Parse(entry.Path,original);
        if(prior==null||prior.Key!=entry.Key||prior.Section!=entry.Section||prior.Enabled||prior.On!=entry.Before||prior.Problem!="")
            throw new IOException("Graphics backup no longer matches. Manual edits preserved.");
        return prior.Before;
    }
    // A preview describes the same token or addition the writer will restore.
    // Paths and text are local inputs only. The receipt never goes in a report.
    internal static string RestoreDetail(MatchFile entry,string id,out string receipt){
        if(!CanRestore(entry,id))throw new IOException("No matching FrameDeck edit remains. Settings preserved.");
        string file=Backup(entry,id);
        bool bom;
        if(Read(entry.Path,out bom)!=entry.Text)throw new IOException("Settings changed. Review undo again.");
        string target=TrialOutput.Digest(entry.Path,SettingsSweep.Identity(entry.Path),entry.Text,bom.ToString(),
            entry.Section,entry.Key,entry.Before,entry.ReaderIssue,String.Join("\n",entry.Inputs??new string[0]));
        string label=entry.Key+"   "+entry.Before+" → ";
        if(!Added(entry,id)){
            string text=Read(file,out bom);
            receipt=TrialOutput.Digest(target,file,SettingsSweep.Identity(file),text,bom.ToString());
            return label+PreviousToken(entry,text);
        }
        bool create=Game.Exists(file+".created");
        string backup=AddedBackup(entry,id,create);
        string record=file+(Game.Exists(file+".pending")?".pending":".receipt");
        string original=Read(backup,out bom);
        bool mark;
        string proof=Read(record,out mark);
        if(proof!=Binding(entry,id,create,original,bom,proof))throw new IOException("The saved receipt changed. Review undo again.");
        string after=BeforeAddition(entry,create,original);
        receipt=TrialOutput.Digest(target,backup,SettingsSweep.Identity(backup),original,bom.ToString(),
            record,SettingsSweep.Identity(record),proof,mark.ToString(),after);
        return label+"remove the added override"+
            (create&&after==""?"\nMove the empty FrameDeck-created file aside.":"")+
            "\nThe game will choose its default. Check the result in game before using another generator.";
    }
    internal static bool Write(MatchFile entry,string id,bool restore,Action recheck){
        if(entry.Key==null||entry.Problem!=""||entry.Enabled!=restore||!restore&&entry.ReaderIssue!="")return false;
        if(entry.Insert||Added(entry,id))return WriteAddition(entry,id,restore,recheck);
        string path=entry.Path,backup=Backup(entry,id);
        if(restore!=Game.Exists(backup))return false;
        bool bom,ignored;
        string before=Read(path,out bom),token=entry.On;
        if(before!=entry.Text)throw new IOException("Graphics settings changed. Waiting for a fresh scan.");
        string original=null;
        if(restore){
            original=Read(backup,out ignored);
            token=PreviousToken(entry,original);
        }
        string after=entry.Replace(token);
        var verify=Parse(path,after);
        if(verify==null||verify.Problem!=""||verify.Enabled==restore)throw new IOException("DLSS FG edit could not be verified.");
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            using(var file=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write))
            using(var output=new StreamWriter(file,new UTF8Encoding(bom,true)))output.Write(after);
            recheck();
            if(before!=Read(path,out ignored)||ignored!=bom||restore!=Game.Exists(backup)||restore&&original!=Read(backup,out ignored))
                throw new IOException("Graphics settings changed during setup.");
            string saved=restore?tmp+".bak":backup;
            File.Replace(tmp,path,saved);
            if(Read(path,out ignored)!=after||ignored!=bom)throw new IOException("Check the saved graphics settings backup.");
            if(restore)File.Move(backup,backup+"."+Guid.NewGuid().ToString("N"));
            return true;
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
}
