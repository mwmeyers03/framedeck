using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

// Only existing, explicit user preferences. No console commands, save data,
// executable files, registry guesses, or changes to a game's defaults.
static class GraphicsSwitch {
    internal sealed class MatchFile {
        internal string Path,Key,Before,On,Text,Problem="";
        internal int Offset;
        internal bool Enabled {get{return Before==On;}}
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
        foreach(string name in new[]{g.Name,Path.GetFileName(g.Root),Regex.Replace(Path.GetFileNameWithoutExtension(g.Exe),@"(?i)(?:-Win64-Shipping|-Steam|_x64)$","")}){
            if(SafeName(name))titles.Add(name);
        }
        string docs=Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        string profile=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach(string parent in new[]{Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),docs,
            docs==""?"":Path.Combine(docs,"My Games"),profile==""?"":Path.Combine(profile,"Saved Games")})
            if(!String.IsNullOrEmpty(parent)&&!parent.StartsWith(@"\\")&&Path.IsPathRooted(parent))
                foreach(string name in titles)yield return Path.Combine(parent,name);
    }
    static IEnumerable<string> Folders(Game g){
        foreach(string root in Roots(g).Distinct(StringComparer.OrdinalIgnoreCase)){
            if(!Directory.Exists(root))continue;
            Game.CheckPath(root);
            foreach(string sub in subfolders)yield return Path.Combine(root,sub);
        }
        if(GameGraphics.Supported(g.AppId)&&g.AppId!="3768760"){
            string path=GameGraphics.IniPath(g.AppId);
            if(Path.IsPathRooted(path))yield return Path.GetDirectoryName(path);
        }
        foreach(string folder in new[]{g.Root,g.Dir}.Distinct(StringComparer.OrdinalIgnoreCase)){
            yield return folder;
            yield return Path.Combine(folder,"Settings");
            yield return Path.Combine(folder,"Config");
            yield return Path.Combine(folder,@"Saved\Config\Windows");
        }
    }
    internal static IEnumerable<string> Files(IEnumerable<string> folders){
        int count=0;
        foreach(string dir in folders.Distinct(StringComparer.OrdinalIgnoreCase)){
            if(!Directory.Exists(dir))continue;
            Game.CheckPath(dir);
            foreach(string file in Directory.EnumerateFiles(dir)){
                bool engine=Path.GetFileName(file).Equals("Engine.ini",StringComparison.OrdinalIgnoreCase)&&
                    Regex.IsMatch(dir,@"(?i)\\Saved\\Config\\Windows(?:NoEditor|Client)?$");
                if(!engine&&(!names.Contains(Path.GetFileNameWithoutExtension(file))||
                   !Regex.IsMatch(Path.GetExtension(file),@"(?i)^\.(ini|cfg|json|xml)$")))continue;
                if(++count>24)throw new IOException("Multiple settings folders. Check graphics settings in game.");
                yield return file;
            }
        }
    }
    static readonly Regex Ini=new Regex(@"(?m)^[ \t]*(?<key>[a-zA-Z0-9_.-]+)[ \t]*=[ \t]*(?<value>[^;\r\n#]*?)[ \t]*(?:[;#][^\r\n]*)?\r?$",RegexOptions.None,TimeSpan.FromMilliseconds(250));
    static readonly Regex Json=new Regex(@"""(?<key>[a-zA-Z0-9_.-]+)""\s*:\s*(?<value>""[^""\\]*""|[a-zA-Z0-9_.-]+)(?=\s*[,}])");
    static readonly Regex XmlValue=new Regex(@"<(?<key>[a-zA-Z0-9_.-]+)(?:\s*>\s*(?<value>[a-zA-Z0-9_.-]+)\s*</\k<key>\s*>|\s+(?:value|enabled)\s*=\s*""(?<value>[a-zA-Z0-9_.-]+)""\s*/>)");
    static readonly Regex Explicit=new Regex(@"^(?:m?b)?(?:(?:enable|use)?(?:nvidia)?dlss(?:framegen(?:eration)?|fg)|(?:nvidia)?dlss(?:framegen(?:eration)?|fg)enabled|rstreamlinedlssgenable)$");
    static string Normalize(string name){return name.Replace("_","").Replace(".","").Replace("-","").ToLowerInvariant();}
    internal static MatchFile Parse(string file,string text){
        string issue;
        return Parse(file,text,out issue);
    }
    static MatchFile Parse(string file,string text,out string issue){
        issue="";
        if(text.IndexOf('\0')>=0)throw new IOException("Unsupported settings encoding.");
        bool xml=Path.GetExtension(file).Equals(".xml",StringComparison.OrdinalIgnoreCase);
        bool json=Path.GetExtension(file).Equals(".json",StringComparison.OrdinalIgnoreCase)||text.TrimStart().StartsWith("{");
        if(xml){
            try{
                using(var reader=XmlReader.Create(new StringReader(text),new XmlReaderSettings{
                    DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=524288}))
                    while(reader.Read())if(reader.Depth>32||reader.NodeType==XmlNodeType.CDATA||
                        reader.NodeType==XmlNodeType.ProcessingInstruction||reader.NodeType==XmlNodeType.Comment&&reader.Value.Contains("<"))
                        throw new IOException("Custom graphics XML preserved.");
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
        MatchFile result=null;
        foreach(Match entry in (xml?XmlValue:json?Json:Ini).Matches(text)){
            string key=entry.Groups["key"].Value,k=Normalize(key);
            var token=entry.Groups["value"];
            string v=token.Value.ToLowerInvariant();
            if(!Explicit.IsMatch(k)){
                if((k.Contains("framegen")||k.Contains("frameinterpolation")||k.Contains("dlssfg")||
                    k.Contains("fsrfg")||k.Contains("fsr3fg")||k.Contains("xefg")||k=="rfidelityfxfienabled"||
                    k=="benablefsr3"||k=="rstreamlinedlssgmode")&&
                    v!="false"&&v!="0"&&v!="off"&&v!="\"off\""&&v!="disabled")
                    issue="Another frame generation setting needs review.";
                if((k=="benabledlss"||k=="dlssenabled"||k=="busedlss"||k=="rngxdlssenable")&&
                    (v=="0"||v=="false"||v=="off"))issue="DLSS is explicitly disabled. Upscaling choice preserved.";
                continue;
            }
            if(result!=null)throw new IOException("Multiple DLSS FG controls. No automatic change.");
            string on=null;
            if(v=="true"||v=="false")on=v=="true"?token.Value:token.Value=="False"?"True":token.Value=="FALSE"?"TRUE":"true";
            if(!json&&(k.StartsWith("benable")||k.StartsWith("buse")||k=="rstreamlinedlssgenable")&&(v=="0"||v=="1"))on="1";
            if(!json&&(v=="off"||v=="on"))on=v=="on"?token.Value:token.Value=="Off"?"On":token.Value=="OFF"?"ON":"on";
            if(on==null)throw new IOException("Unknown DLSS FG value. Preserving the game's choice.");
            result=new MatchFile{Path=file,Text=text,Key=key,Before=token.Value,Offset=token.Index,On=on};
        }
        if(result!=null)result.Problem=issue;
        return result;
    }
    static string Read(string path,out bool bom){
        Game.CheckPath(Path.GetDirectoryName(path));
        if(!SteamInstall.Regular(path)||new FileInfo(path).Length>524288||
           (File.GetAttributes(path)&(FileAttributes.Encrypted|FileAttributes.ReadOnly))!=0)
            throw new IOException("Nonlocal or custom game settings preserved.");
        var bytes=File.ReadAllBytes(path);
        bom=bytes.Take(3).SequenceEqual(Encoding.UTF8.GetPreamble());
        try{return new UTF8Encoding(false,true).GetString(bytes,bom?3:0,bytes.Length-(bom?3:0));}
        catch(DecoderFallbackException){throw new IOException("Unsupported graphics settings encoding.");}
    }
    internal static MatchFile Find(IEnumerable<string> files){
        MatchFile found=null,first=null;
        string conflict="";
        foreach(string file in files){
            bool bom;string issue;
            var entry=Parse(file,Read(file,out bom),out issue);
            if(issue!="")conflict=issue;
            if(first==null)first=new MatchFile{Path=file,Problem="No explicit DLSS FG switch in the detected settings."};
            if(entry==null)continue;
            if(found!=null)throw new IOException("Multiple games or profiles match. Settings left alone.");
            found=entry;
        }
        if(found!=null&&conflict!="")found.Problem=conflict;
        return found??first??new MatchFile{Problem="Waiting for a supported graphics file. FrameDeck checks again after play."};
    }
    internal static MatchFile Find(Game g){return Find(Files(Folders(g)));}
    internal static string Status(MatchFile entry){
        string prefix=entry.Path==null?"":Path.GetFileName(entry.Path)+" · ";
        return prefix+(entry.Problem!=""?entry.Problem:"DLSS FG "+(entry.Enabled?"on":"off")+" · "+entry.Key);
    }
    static string Backup(MatchFile entry,string id){
        if(!Regex.IsMatch(id??"",@"\A[0-9]{1,32}\z"))throw new IOException("Missing game identifier.");
        return entry.Path+".FrameDeck-DLSSFG-"+id+".bak";
    }
    internal static bool Pending(MatchFile entry,string id){
        return entry.Key!=null&&entry.Problem==""&&!entry.Enabled&&!Game.Exists(Backup(entry,id));
    }
    internal static bool Write(MatchFile entry,string id,bool restore,Action recheck){
        if(entry.Key==null||entry.Problem!=""||entry.Enabled!=restore)return false;
        string path=entry.Path,backup=Backup(entry,id);
        if(restore!=Game.Exists(backup))return false;
        bool bom,ignored;
        string before=Read(path,out bom),token=entry.On;
        if(before!=entry.Text)throw new IOException("Graphics settings changed. Waiting for a fresh scan.");
        if(restore){
            var prior=Parse(path,Read(backup,out ignored));
            if(prior==null||prior.Key!=entry.Key||prior.Enabled||prior.On!=entry.Before||prior.Problem!="")
                throw new IOException("Graphics backup no longer matches. Manual edits preserved.");
            token=prior.Before;
        }
        string after=entry.Replace(token);
        var verify=Parse(path,after);
        if(verify==null||verify.Problem!=""||verify.Enabled==restore)throw new IOException("DLSS FG edit could not be verified.");
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            using(var file=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write))
            using(var output=new StreamWriter(file,new UTF8Encoding(bom,true)))output.Write(after);
            recheck();
            if(before!=Read(path,out ignored)||ignored!=bom||restore!=Game.Exists(backup))
                throw new IOException("Graphics settings changed during setup.");
            string saved=restore?tmp+".bak":backup;
            File.Replace(tmp,path,saved);
            if(Read(path,out ignored)!=after||ignored!=bom)throw new IOException("Check the saved graphics settings backup.");
            if(restore)File.Move(backup,backup+"."+Guid.NewGuid().ToString("N"));
            return true;
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
}
