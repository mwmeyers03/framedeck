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
    internal static IEnumerable<string> JsonSources(Game g,string file){
        if(!JsonDisplay(file)||g.AppId=="2909400"||g.AppId=="3669870"||String.IsNullOrEmpty(g.Root)||Catalog.Under(file,g.Root))yield break;
        foreach(var root in new[]{g.Root,Project(g)}.Where(x=>x!=null).Distinct(StringComparer.OrdinalIgnoreCase))
            yield return Path.Combine(root,"Config","Default"+Path.GetFileName(file));
    }
    sealed class FlatSettings {
        internal readonly Dictionary<string,string> Fields=new Dictionary<string,string>();
        internal string Flag;
        internal bool Enabled,Dlss;
        internal int Neighbors;
    }
    static readonly Regex Property=new Regex(
        @"\G[ \r\n\t]*""(?<name>[a-zA-Z][a-zA-Z0-9_.-]{0,95})""[ \r\n\t]*:[ \r\n\t]*"+
        @"(?<value>true|false|-?(?:0|[1-9][0-9]{0,15})(?:\.[0-9]{1,16})?|""[a-zA-Z0-9_ .-]{0,96}"")[ \r\n\t]*(?<end>[,}])");
    static readonly char[] Space={' ','\t','\n','\r'};
    static bool JsonFlag(string key){
        return Explicit.IsMatch(key)&&key!="rstreamlinedlssgenable";
    }
    static bool GeneratorLabel(string value){
        return Regex.IsMatch(Normalize(value).Replace(" ",""),
            @"framegen|interpol|dlssg|fg|fsr|xess|fidelityfx|smoothmotion|multiframe|streamline|afmf|fluidmotion|losslessscaling");
    }
    static FlatSettings Flat(string text){
        if(text.Length>65536)return null;
        string body=text.Trim(Space);
        if(body.Length<2||body[0]!='{'||body[body.Length-1]!='}')return null;
        var shape=new FlatSettings();
        int pos=1;
        for(int i=0;i<256;i++){
            var match=Property.Match(body,pos);
            if(!match.Success)return null;
            string name=match.Groups["name"].Value,key=Normalize(name),token=match.Groups["value"].Value;
            if(shape.Fields.ContainsKey(key)||UnsafeScope(key))return null;
            string type=token[0]=='"'?"string":token=="true"||token=="false"?"bool":"number";
            shape.Fields.Add(key,name+"|"+type);
            if(JsonFlag(key)){
                if(type!="bool"||shape.Flag!=null)return null;
                shape.Flag=name;shape.Enabled=token=="true";
            }else{
                if(GeneratorLabel(key)||type=="string"&&GeneratorLabel(token))return null;
                if(Regex.IsMatch(key,@"^(?:b?(?:enable|use)?dlss|dlssenabled)$")){
                    if(shape.Dlss||token!="true")return null;
                    shape.Dlss=true;
                }else if(key=="upscaler"||key=="upscalingmethod"){
                    if(shape.Dlss||!Eq(token,"\"DLSS\""))return null;
                    shape.Dlss=true;
                }else if(key=="dlssquality"||key=="dlssmode"||key=="dlssqualitymode"){
                    if(type!="string"||!Regex.IsMatch(Normalize(token.Trim('"')).Replace(" ",""),
                        @"\A(?:quality|balanced|performance|ultraperformance|ultraquality|dlaa|auto)\z"))return null;
                }else if(key.Contains("upscal")||key.Contains("dlss"))return null;
                else if(Regex.IsMatch(key,@"^b?(?:use|enable)?(?:vsync|fullscreen)$")&&type=="bool"||
                    Regex.IsMatch(key,@"^(?:resolution[xy]|screenwidth|screenheight|refreshrate|renderwidth|renderheight)$")&&type=="number"||
                    Regex.IsMatch(key,@"^(?:texturequality|shadowquality|displaymode|windowmode)$")&&type!="bool")shape.Neighbors++;
            }
            pos=match.Index+match.Length;
            if(match.Groups["end"].Value=="}")return pos==body.Length?shape:null;
        }
        return null;
    }
    static string JsonSource(Game g,string user,out bool ambiguous){
        ambiguous=false;
        string source=null;
        foreach(string candidate in JsonSources(g,user)){
            try{File.GetAttributes(candidate);}
            catch(FileNotFoundException){continue;}
            catch(DirectoryNotFoundException){continue;}
            if(source!=null){ambiguous=true;return null;}
            source=candidate;
        }
        return source;
    }
    // Removing a previously added property exposes the current default.
    // Preflight that default before dismantling Encore for an LSFG switch.
    // A standalone undo still works if the game no longer ships the file.
    internal static void RequireJsonFallback(Game g,MatchFile entry){
        if(!JsonDisplay(entry.Path)||!Added(entry,g.AppId))return;
        bool ambiguous,bom;
        string source=JsonSource(g,entry.Path,out ambiguous);
        var declared=source==null?null:Flat(Read(source,out bom,true));
        if(ambiguous||declared==null||declared.Flag!=entry.Key||declared.Enabled)
            throw new IOException("Cannot confirm that the game defaults to DLSS FG off. Check the settings before switching to LSFG.");
    }
    static MatchFile JsonDefault(Game g,string user,MatchFile fallback){
        bool ambiguous;
        string source=JsonSource(g,user,out ambiguous);
        if(ambiguous)return new MatchFile{Path=user,Conflict=true,Problem="Multiple graphics defaults found. Check frame generation in game."};
        if(source==null)return fallback;
        bool bom;
        string defaults=Read(source,out bom,true);
        var declared=Flat(defaults);
        if(declared==null||declared.Flag==null){
            if(GeneratorLabel(defaults))
                return new MatchFile{Path=user,Conflict=true,Problem="The game's frame generation defaults are unclear. Settings preserved."};
            return fallback;
        }
        if(declared.Enabled)return new MatchFile{Path=user,Conflict=true,
            Problem="DLSS FG defaults to on. Check the active mode before adding another generator."};
        string proof=TrialOutput.Digest(source,defaults,bom.ToString());
        string current=Read(user,out bom);
        var saved=Flat(current);
        if(saved==null&&GeneratorLabel(current))return new MatchFile{Path=user,Conflict=true,
            Problem="Another graphics mode may be active. Check frame generation in game."};
        // Apart from the missing boolean, the names, casing and scalar types
        // must agree, including an affirmative DLSS choice and two display keys.
        if(saved==null||saved.Flag!=null||!saved.Dlss||!declared.Dlss||saved.Neighbors<2||
            declared.Fields.Count!=saved.Fields.Count+1||saved.Fields.Except(declared.Fields).Any())
            return new MatchFile{Path=user,Problem="The saved graphics layout or DLSS choice differs from the game’s defaults. Settings preserved."};
        var entry=JsonPlan(user,current,declared.Flag,"the game's "+Path.GetFileName(source));
        if(entry==null)return fallback;
        entry.Declaration=proof;
        return entry;
    }
    static MatchFile JsonPlan(string path,string text,string key,string evidence){
        var shape=Flat(text);
        if(shape==null||shape.Flag!=null||!shape.Dlss||shape.Neighbors<2||!JsonFlag(Normalize(key)))return null;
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
