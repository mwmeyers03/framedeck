using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

// The XML reader in Parse validates the player's file. For insertion accept
// only one display parent with ordered scalar children. Never copy markup
// from a game file or reserialize a user's document.
static partial class GraphicsSwitch {
    static bool XmlDisplay(string path){
        return path!=null&&Regex.IsMatch(Path.GetFileName(path),@"(?i)\A(?:graphics|video|graphicssettings|videosettings|display|renderer)\.xml\z");
    }
    sealed class XmlLayout {
        internal string Parent,Style;
        internal int Slot=-1;
        internal readonly List<string> Order=new List<string>();
        // End of opening parent, then end of each child (before indentation).
        internal readonly List<int> Edges=new List<int>();
    }
    static readonly Regex XmlStart=new Regex(
        @"\A(?:<\?xml[ \t]+version=""1\.0""(?:[ \t]+encoding=""(?i:utf-8)"")?[ \t]*\?>)?[ \r\n\t]*"+
        @"(?:<(?<wrapper>(?i:settings|configuration))>[ \r\n\t]*)?<(?<parent>[a-zA-Z]{1,32})>");
    const string XmlScalar=@"(?<v>[a-zA-Z0-9_.-]{1,96}(?: [a-zA-Z0-9_.-]{1,16}){0,3})";
    static readonly Regex XmlLeaf=new Regex(
        @"\G[ \r\n\t]*<(?<key>[a-zA-Z][a-zA-Z0-9_.-]{0,95})(?:[ \t]*>[ \r\n\t]*"+XmlScalar+@"[ \r\n\t]*</\k<key>>"+
        @"|[ \t]+(?<style>value|enabled)[ \t]*=[ \t]*"""+XmlScalar+@"""[ \t]*/>)");
    static FlatSettings XmlShape(string text,bool inspectOnly=false){
        if(text.Length>65536)return null;
        var start=XmlStart.Match(text);
        string parent=start.Groups["parent"].Value,wrapper=start.Groups["wrapper"].Value;
        if(!start.Success||!DisplaySection(parent))return null;
        var layout=new XmlLayout{Parent=wrapper+"/"+parent};
        var shape=new FlatSettings{Layout=layout};
        int pos=start.Length;
        layout.Edges.Add(pos);
        while(layout.Order.Count<256){
            var leaf=XmlLeaf.Match(text,pos);
            if(!leaf.Success)break;
            string name=leaf.Groups["key"].Value,style=leaf.Groups["style"].Value,value=leaf.Groups["v"].Value;
            if(name.StartsWith("xml",StringComparison.OrdinalIgnoreCase))return null;
            if(value.Contains(" ")&&(!inspectOnly||!UpscalingOnly(Normalize(name),value)))return null;
            if(value!="true"&&value!="false"){
                if(style=="enabled")return null;
                if(!Regex.IsMatch(value,@"\A-?(?:0|[1-9][0-9]{0,15})(?:\.[0-9]{1,16})?\z"))value="\""+value+"\"";
            }
            if(!Field(shape,name,value,"|"+style,inspectOnly))return null;
            if(name==shape.Flag){layout.Slot=layout.Order.Count;layout.Style=style;}
            layout.Order.Add(name);
            pos+=leaf.Length;
            layout.Edges.Add(pos);
        }
        string close="</"+parent+">",rest=text.Substring(pos).Trim(Space);
        if(!rest.StartsWith(close,StringComparison.Ordinal))return null;
        if(rest.Substring(close.Length).TrimStart(Space)!=(wrapper==""?"":"</"+wrapper+">"))return null;
        return shape;
    }
    static bool XmlMatch(FlatSettings declared,FlatSettings saved){
        return declared.Layout.Parent==saved.Layout.Parent&&
            declared.Layout.Order.Where(k=>k!=declared.Flag).SequenceEqual(saved.Layout.Order);
    }
    static bool XmlFallback(FlatSettings declared,string current){
        var active=XmlShape(current);
        return active!=null&&active.Enabled&&active.Dlss&&declared.Dlss&&declared.Neighbors>=2&&
            active.Layout.Parent==declared.Layout.Parent&&active.Layout.Order.SequenceEqual(declared.Layout.Order)&&
            !active.Fields.Except(declared.Fields).Any();
    }
    static string XmlFragment(string text,XmlLayout layout,int slot,string key,string style){
        if(slot<0||slot>layout.Order.Count||layout.Order.Count==0||!DeclaredFlag(Normalize(key)))
            throw new IOException("Cannot identify the XML setting.");
        // Use the next sibling's whitespace, or the last child's at the end.
        int at=layout.Edges[Math.Min(slot,layout.Order.Count-1)];
        string indent=text.Substring(at,text.IndexOf('<',at)-at);
        string element=style==""?"<"+key+">true</"+key+">":"<"+key+" "+style+"=\"true\" />";
        return indent+element;
    }
    static MatchFile XmlPlan(string path,string current,FlatSettings saved,FlatSettings declared,string evidence){
        var layout=declared.Layout;
        var entry=new MatchFile{Path=path,Text=current,Key=declared.Flag,On="true",Before="",Insert=true,Evidence=evidence,
            Offset=saved.Layout.Edges[layout.Slot],XmlEdit=XmlFragment(current,saved.Layout,layout.Slot,declared.Flag,layout.Style)};
        string output=XmlAddition(entry);
        if(!XmlFallback(declared,output))return null;
        var parsed=Parse(path,output);
        return parsed!=null&&parsed.Enabled&&parsed.Key==entry.Key&&parsed.Problem==""&&parsed.ReaderIssue==""?entry:null;
    }
    static string XmlAddition(MatchFile entry){
        return entry.Text.Insert(entry.Offset,entry.XmlEdit);
    }
    // A move or a switch between text and attributes changes ownership even
    // when the key, backup and boolean are otherwise identical.
    static string XmlBinding(MatchFile entry,string hash){
        var shape=XmlShape(entry.Insert?XmlAddition(entry):entry.Text);
        if(shape==null||!shape.Enabled||shape.Flag!=entry.Key)throw new IOException("The XML setting no longer matches.");
        return TrialOutput.Digest(hash,shape.Layout.Parent,shape.Layout.Style,shape.Layout.Slot.ToString(CultureInfo.InvariantCulture));
    }
    static string UndoXml(MatchFile entry,string original){
        var prior=XmlShape(original);
        var active=XmlShape(entry.Text);
        if(prior!=null&&prior.Flag==null&&prior.Dlss&&prior.Neighbors>=2&&active!=null&&active.Enabled&&active.Flag==entry.Key&&
            active.Layout.Parent==prior.Layout.Parent&&!prior.Fields.Except(active.Fields).Any()&&
            active.Layout.Order.Where(k=>k!=entry.Key).Take(prior.Fields.Count).SequenceEqual(prior.Layout.Order)){
            int slot=active.Layout.Slot;
            string fragment=XmlFragment(original,prior.Layout,slot,entry.Key,active.Layout.Style);
            int at=active.Layout.Edges[slot];
            if(entry.Text.Substring(at,active.Layout.Edges[slot+1]-at)==fragment)return entry.Text.Remove(at,fragment.Length);
        }
        throw new IOException("The added DLSS FG element or XML layout changed. Current settings preserved.");
    }
}
