using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

// Missing JSON properties require a separate, much smaller grammar than
// existing value edits. Never serialize the user's file or guess a key.
static partial class GraphicsSwitch {
    static bool JsonDisplay(string file){
        return file!=null&&Regex.IsMatch(Path.GetFileName(file),@"(?i)\A(?:graphics|video|graphicssettings|videosettings|display|renderer)\.json\z");
    }
    internal static IEnumerable<string> StructuredSources(Game g,string file){
        if((!JsonDisplay(file)&&!XmlDisplay(file))||g.AppId=="2909400"||g.AppId=="3669870"||String.IsNullOrEmpty(g.Root)||Catalog.Under(file,g.Root))yield break;
        foreach(var root in new[]{g.Root,Project(g)}.Where(x=>x!=null).Distinct(StringComparer.OrdinalIgnoreCase))
            yield return Path.Combine(root,"Config","Default"+Path.GetFileName(file));
    }
    sealed class FlatSettings {
        internal readonly Dictionary<string,string> Fields=new Dictionary<string,string>();
        internal string Flag;
        internal XmlLayout Layout;
        internal bool Enabled,Dlss;
        internal int Neighbors;
    }
    static readonly Regex Property=new Regex(
        @"\G[ \r\n\t]*""(?<name>[a-zA-Z][a-zA-Z0-9_.-]{0,95})""[ \r\n\t]*:[ \r\n\t]*"+
        @"(?<value>true|false|-?(?:0|[1-9][0-9]{0,15})(?:\.[0-9]{1,16})?|""[a-zA-Z0-9_ .-]{0,96}"")[ \r\n\t]*(?<end>[,}])");
    static readonly char[] Space={' ','\t','\n','\r'};
    static bool DeclaredFlag(string key){
        return Explicit.IsMatch(key)&&key!="rstreamlinedlssgenable";
    }
    static bool GeneratorLabel(string value){
        return Regex.IsMatch(Normalize(value).Replace(" ",""),
            @"framegen|interpol|dlssg|fg|fsr|xess|fidelityfx|smoothmotion|multiframe|streamline|afmf|fluidmotion|losslessscaling");
    }
    static bool UpscalingOnly(string key,string value){
        return (key=="upscaler"||key=="upscalingmethod")&&Regex.IsMatch(value.Trim('"',' '),
            @"(?i)\A(?:(?:AMD *)?FSR(?: *[1-4](?:\.[0-9]+)?)?|(?:Intel *)?XeSS(?: *[1-3](?:\.[0-9]+)?)?)\z");
    }
    // An upscaler or explicitly inactive provider can rule out a conflict
    // without supplying enough evidence to add a DLSS FG setting.
    static bool PossibleGenerator(string path,string text){
        if(!GeneratorLabel(text))return false;
        var observed=XmlDisplay(path)?XmlShape(text,true):Flat(text,true);
        return observed==null||observed.Enabled;
    }
    // Only simple scalar XML leaves reach this shared JSON and XML check.
    // Preserve exact spelling and scalar form while comparing layouts.
    static bool Field(FlatSettings shape,string name,string token,string form,bool inspectOnly){
        string key=Normalize(name);
        if(shape.Fields.ContainsKey(key)||UnsafeScope(key))return false;
        string type=token[0]=='"'?"string":token=="true"||token=="false"?"bool":"number";
        shape.Fields.Add(key,name+"|"+type+form);
        if(DeclaredFlag(key)){
            if(type!="bool"||shape.Flag!=null)return false;
            shape.Flag=name;shape.Enabled=token=="true";
        }else if(inspectOnly){
            if(GeneratorLabel(key))return token=="false"||token=="0"||Eq(token,"\"off\"")||Eq(token,"\"disabled\"");
            return type!="string"||!GeneratorLabel(token)||UpscalingOnly(key,token);
        }else{
            if(GeneratorLabel(key)||type=="string"&&GeneratorLabel(token))return false;
            if(Regex.IsMatch(key,@"^(?:b?(?:enable|use)?dlss|dlssenabled)$")){
                if(shape.Dlss||token!="true")return false;
                shape.Dlss=true;
            }else if(key=="upscaler"||key=="upscalingmethod"){
                if(shape.Dlss||!Eq(token,"\"DLSS\""))return false;
                shape.Dlss=true;
            }else if(key=="dlssquality"||key=="dlssmode"||key=="dlssqualitymode"){
                if(type!="string"||!Regex.IsMatch(Normalize(token.Trim('"')).Replace(" ",""),
                    @"\A(?:quality|balanced|performance|ultraperformance|ultraquality|dlaa|auto)\z"))return false;
            }else if(key.Contains("upscal")||key.Contains("dlss"))return false;
            else if(Regex.IsMatch(key,@"^b?(?:use|enable)?(?:vsync|fullscreen)$")&&type=="bool"||
                Regex.IsMatch(key,@"^(?:resolution[xy]|screenwidth|screenheight|refreshrate|renderwidth|renderheight)$")&&type=="number"||
                Regex.IsMatch(key,@"^(?:texturequality|shadowquality|displaymode|windowmode)$")&&type!="bool")shape.Neighbors++;
        }
        return true;
    }
    static FlatSettings Flat(string text,bool inspectOnly=false){
        if(text.Length>65536)return null;
        string body=text.Trim(Space);
        if(body.Length<2||body[0]!='{'||body[body.Length-1]!='}')return null;
        var shape=new FlatSettings();
        int pos=1;
        for(int i=0;i<256;i++){
            var match=Property.Match(body,pos);
            if(!match.Success)return null;
            if(!Field(shape,match.Groups["name"].Value,match.Groups["value"].Value,"",inspectOnly))return null;
            pos=match.Index+match.Length;
            if(match.Groups["end"].Value=="}")return pos==body.Length?shape:null;
        }
        return null;
    }
    static FlatSettings Structured(string path,string text){return XmlDisplay(path)?XmlShape(text):Flat(text);}
    static string StructuredSource(Game g,string user,out bool ambiguous){
        ambiguous=false;
        string source=null;
        foreach(string candidate in StructuredSources(g,user)){
            try{File.GetAttributes(candidate);}
            catch(FileNotFoundException){continue;}
            catch(DirectoryNotFoundException){continue;}
            if(source!=null){ambiguous=true;return null;}
            source=candidate;
        }
        return source;
    }
    sealed class FactorySettings {
        internal string File,Text;
        internal bool Bom;
        internal FlatSettings Shape;
    }
    static MatchFile ReadFactory(Game g,string user,out FactorySettings factory){
        factory=null;
        bool ambiguous,bom;
        string source=StructuredSource(g,user,out ambiguous);
        if(ambiguous)return new MatchFile{Path=user,Conflict=true,Problem="Multiple graphics defaults found. Check frame generation in game."};
        if(source==null)return null;
        string text=Read(source,out bom,true);
        var shape=Structured(user,text);
        if(shape==null||shape.Flag==null){
            if(PossibleGenerator(user,text))return new MatchFile{Path=user,Conflict=true,
                Problem="The game's frame generation defaults are unclear. Settings preserved."};
            return null;
        }
        factory=new FactorySettings{File=source,Text=text,Bom=bom,Shape=shape};
        return null;
    }
    static MatchFile DefaultOn(string user){
        return new MatchFile{Path=user,Conflict=true,Problem="DLSS FG defaults to on. Check the active mode before adding another generator."};
    }
    // An explicit off controls only the same property in the same layout.
    // For a token rollback the caller has separately checked the old value.
    static bool SameProperty(MatchFile saved,FlatSettings declared){
        if(saved==null||saved.Key!=declared.Flag||saved.ReaderIssue!="")return false;
        var shape=Structured(saved.Path,saved.Text);
        if(shape==null||shape.Flag!=declared.Flag||shape.Fields.Count!=declared.Fields.Count||
            shape.Fields.Except(declared.Fields).Any())return false;
        return declared.Layout==null||shape.Layout.Parent==declared.Layout.Parent&&
            shape.Layout.Order.SequenceEqual(declared.Layout.Order);
    }
    static MatchFile StructuredRisk(Game g,string[] files,MatchFile saved){
        foreach(var group in files.Where(p=>JsonDisplay(p)||XmlDisplay(p))
            .GroupBy(p=>Path.GetFileName(p),StringComparer.OrdinalIgnoreCase)){
            string user=group.FirstOrDefault(p=>!String.IsNullOrEmpty(g.Root)&&!Catalog.Under(p,g.Root));
            if(user==null)continue;
            FactorySettings factory;
            var issue=ReadFactory(g,user,out factory);
            if(issue!=null)return issue;
            if(factory!=null&&factory.Shape.Enabled&&(group.Count()!=1||saved==null||
                !Eq(saved.Path,user)||!SameProperty(saved,factory.Shape)))return DefaultOn(user);
        }
        return null;
    }
    // Derive the exact layout that would remain after selective undo. Keep
    // the declaration fingerprint through the final Auto Scale save, even
    // after the original receipt has been archived.
    internal static MatchFile RequireDeclaredOff(Game g,MatchFile entry){
        var files=entry.Inputs??new[]{entry.Path};
        bool structured=JsonDisplay(entry.Path)||XmlDisplay(entry.Path);
        if(!structured||!Added(entry,g.AppId)){
            var conflict=StructuredRisk(g,files,entry);
            if(conflict!=null)throw new IOException(conflict.Problem);
            if(!structured)return IniFallback(g,entry);
            var ini=Declaration(g,files);
            if(ini!=null&&ini.Conflict)throw new IOException(ini.Problem);
            return null;
        }
        if(files.Length!=1||!Eq(files[0],entry.Path)||!CanRestore(entry,g.AppId))
            throw new IOException("Cannot identify one matching graphics file and backup. Review the settings before switching to LSFG.");
        bool bom;
        string restored=BeforeAddition(entry,false,Read(AddedBackup(entry,g.AppId,false),out bom));
        var plan=StructuredDefault(g,entry.Path,new MatchFile{Path=entry.Path},restored);
        if(plan.Conflict)throw new IOException(plan.Problem);
        if(!plan.Insert||plan.Key!=entry.Key||plan.On!=entry.On||Addition(plan)!=entry.Text)
            throw new IOException("Cannot confirm that removing "+entry.Key+" exposes a matching off default. Check the game’s settings before switching to LSFG.");
        return plan;
    }
    static MatchFile StructuredDefault(Game g,string user,MatchFile fallback,string restored=null){
        FactorySettings factory;
        var issue=ReadFactory(g,user,out factory);
        if(issue!=null)return issue;
        if(factory==null){
            if(XmlDisplay(user)&&g.AppId!="3669870"&&!String.IsNullOrEmpty(g.Root)&&!Catalog.Under(user,g.Root))
                fallback.Problem="No matching DLSS FG declaration in Config/Default"+Path.GetFileName(user)+". Settings preserved.";
            return fallback;
        }
        var declared=factory.Shape;
        if(declared.Enabled)return DefaultOn(user);
        string source=factory.File;
        string proof=TrialOutput.Digest(source,factory.Text,factory.Bom.ToString());
        bool bom;
        string current=restored??Read(user,out bom);
        var saved=Structured(user,current);
        if(saved==null&&PossibleGenerator(user,current))return new MatchFile{Path=user,Conflict=true,
            Problem="Another graphics mode may be active. Check frame generation in game."};
        // Apart from the missing boolean, the names, casing and scalar types
        // must agree, including an affirmative DLSS choice and two display keys.
        if(saved==null||saved.Flag!=null||!saved.Dlss||!declared.Dlss||saved.Neighbors<2||
            declared.Fields.Count!=saved.Fields.Count+1||saved.Fields.Except(declared.Fields).Any()||
            declared.Layout!=null&&!XmlMatch(declared,saved))
            return new MatchFile{Path=user,Problem="The saved graphics layout or DLSS choice differs from the game’s defaults. Settings preserved."};
        string evidence="the game's "+Path.GetFileName(source);
        var entry=declared.Layout==null?JsonPlan(user,current,declared.Flag,evidence):
            XmlPlan(user,current,saved,declared,evidence);
        if(entry==null)return fallback;
        entry.Declaration=proof;
        return entry;
    }
    static MatchFile JsonPlan(string path,string text,string key,string evidence){
        var shape=Flat(text);
        if(shape==null||shape.Flag!=null||!shape.Dlss||shape.Neighbors<2||!DeclaredFlag(Normalize(key)))return null;
        var entry=new MatchFile{Path=path,Text=text,Key=key,Before="",On="true",Insert=true,Evidence=evidence};
        var output=JsonAddition(entry);
        var check=Flat(output);
        if(check==null||!check.Enabled||check.Flag!=key)return null;
        var parsed=Parse(path,output);
        return parsed!=null&&parsed.Enabled&&parsed.Problem==""&&parsed.Key==key?entry:null;
    }
    static string JsonAddition(MatchFile entry){
        string text=entry.Text;
        int start=text.IndexOf('{')+1;
        string indent=text.Substring(start,text.IndexOf('"',start)-start);
        return text.Insert(start,indent+"\""+entry.Key+"\":"+(indent==""?"":" ")+"true,");
    }
    static string UndoJson(MatchFile entry,string original){
        var plan=JsonPlan(entry.Path,original,entry.Key,"backup");
        if(plan!=null&&entry.Section==""&&entry.On=="true"){
            string expected=JsonAddition(plan);
            if(entry.Text==expected)return original;
            int start=original.IndexOf('{')+1,length=expected.Length-original.Length;
            if(entry.Text.StartsWith(expected.Substring(0,start+length),StringComparison.Ordinal)){
                string restored=entry.Text.Remove(start,length);
                var shape=Flat(restored);
                // Values and extra fields may change. A matching prefix in a
                // replacement layout is not sufficient evidence of ownership.
                if(shape!=null&&shape.Flag==null&&!Flat(original).Fields.Except(shape.Fields).Any())return restored;
            }
        }
        throw new IOException("The game rewrote the added JSON property. Current settings preserved.");
    }
}
