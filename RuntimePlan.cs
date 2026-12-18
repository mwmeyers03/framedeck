using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

partial class Game {
    internal readonly List<string> RuntimeFiles=new List<string>();
    internal RuntimeSet.Plan Upgrade;
    internal bool LayoutMatched;
    internal string UpgradeNote="";
    internal void GuardRuntime(){
        string exe=Exe,plugin=Plugin;
        Probe();
        if(!SamePath(exe,Exe)||!SamePath(plugin,Plugin)||!RuntimeSet.Possible(this))
            throw new IOException("Installation or plugin layout changed. Scan again.");
        Basic(false,false,false);
    }
}

// Plan from a complete folder scan. The only replacement sources are production
// components of the pinned SDK. Never supply a path from a saved manifest.
static partial class RuntimeSet {
    static readonly Dictionary<string,string> Production;
    static RuntimeSet(){Production=Rules.Concat(ControlFiles).Concat(new[]{
        new[]{"sl.directsr.dll","","E3BBAF3E5EB906A63B3F00413C2D1C4C585AB3A2EE1946FCFA9EE2D804001C8E"},
        new[]{"sl.nis.dll","","F9F3873C00E2737B22DF1BF7605D4FDC7978DBF2955DF4E152C5B52AADA13B79"},
        new[]{"sl.nvperf.dll","","DC5A820B97943C4D697A9DDEC59B0DCDE86ECADC093B401CF55980F7F89BE43B"}
    }).GroupBy(x=>x[0]).ToDictionary(group=>group.Key,group=>group.Select(x=>x[2]).Distinct().Single());}
    internal static bool Component(string name){
        return name.EndsWith(".dll",StringComparison.Ordinal)&&(name.StartsWith("sl.",StringComparison.Ordinal)||
            name.StartsWith("nvngx_dlss",StringComparison.Ordinal)&&name!="nvngx_dlssnr.dll"||name=="nvngx_deepdvc.dll");
    }
    internal sealed class Part {
        internal string Name,Path,Before,After;
        internal bool Change {get{return Before!=After;}}
    }
    internal sealed class Plan {
        internal Part[] Items;
        internal string Id;
        internal string Summary {get{return Items.Count(x=>x.Change)+" of "+Items.Length+
            " NVIDIA files need updating for Streamline 2.14.16 and DLSS FG 310.9.16.";}}
        internal string Details {get{return String.Join(", ",Items.Where(x=>x.Change).Select(x=>x.Name));}}
    }
    static bool Same(string x,string y){return String.Equals(x,y,StringComparison.OrdinalIgnoreCase);}
    static bool Sibling(Game g,string path,string name){
        if(name!="nvngx_dlss.dll"&&name!="nvngx_dlssd.dll")return false;
        string expected=Regex.Replace(g.Plugin,@"\\Streamline(?:Core|Subset)?\\Binaries\\ThirdParty\\Win64$",
            @"\DLSS\Binaries\ThirdParty\Win64",RegexOptions.IgnoreCase);
        return !Same(expected,g.Plugin)&&Same(expected,Path.GetDirectoryName(path));
    }
    internal static Part[] Inventory(Game g){
        var found=new Dictionary<string,Part>();
        foreach(string path in g.RuntimeFiles){
            string name=Path.GetFileName(path).ToLowerInvariant();
            if(!Production.ContainsKey(name))throw new IOException("Unrecognized NVIDIA component. Keeping the installed set.");
            if(found.ContainsKey(name))throw new IOException("Multiple copies of "+name+". No automatic replacement.");
            if(!Catalog.Under(path,g.Root)||!Same(Path.GetDirectoryName(path),g.Plugin)&&!Sibling(g,path,name))
                throw new IOException("Separate plugin folders need review. No files changed.");
            found.Add(name,new Part{Name=name,Path=path,After=Production[name]});
        }
        foreach(string name in new[]{"sl.common.dll","sl.interposer.dll","sl.dlss_g.dll","nvngx_dlssg.dll"})
            if(!found.ContainsKey(name))throw new IOException("Missing "+name+". Updates only replace existing components.");
        foreach(string feature in new[]{"dlss","dlss_d","deepdvc"})
            if(found.ContainsKey("sl."+feature+".dll")&&!found.ContainsKey("nvngx_"+feature.Replace("_","")+".dll"))
                throw new IOException("Incomplete "+feature+" plugin pair. No files changed.");
        return found.Values.OrderBy(x=>x.Name,StringComparer.Ordinal).ToArray();
    }
    internal static bool Identity(string name,string product,string internalName,string description,Version version){
        if(!Production.ContainsKey(name)||version==null||description==null||!description.EndsWith("PRODUCTION",StringComparison.OrdinalIgnoreCase))return false;
        if(name.StartsWith("sl.",StringComparison.Ordinal)){
            string expected=name=="sl.dlss_d.dll"?"sl.dlss_rr":Path.GetFileNameWithoutExtension(name);
            return Same(product,"NVIDIA STREAMLINE PRODUCTION")&&Same(internalName,expected)&&
                version.Major==2&&version.Minor>=4&&version<=new Version(2,14,16,0);
        }
        if(version>new Version(310,9,16,0)||version.Major!=310&&version.Major!=3&&
            !(version.Major==1&&name=="nvngx_deepdvc.dll"))return false;
        switch(name){
            case "nvngx_dlssg.dll":return Same(internalName,"DLSS-G")&&(Same(product,"NVIDIA DLSS-G")||Same(product,"NVIDIA DLSS-G MFGLW"));
            case "nvngx_dlss.dll":return (Same(internalName,"DLSS")||Same(internalName,"DLSSv3"))&&Same(product,"NVIDIA Deep Learning SuperSampling");
            case "nvngx_dlssd.dll":return Same(internalName,"DLSS")&&Same(product,"NVIDIA DLSS Ray Reconstruction");
            case "nvngx_deepdvc.dll":return Same(internalName,"DEEPDVC")&&Same(product,"NVIDIA DEEPDVC");
            default:return false;
        }
    }
    static Plan InspectSet(Game g,string saved){
        var parts=Inventory(g);
        Version sl=null;
        var key=new StringBuilder(Digest).Append('\n').Append(g.AppId).Append('\n').Append(g.Root.ToUpperInvariant()).Append('\n').Append(g.Exe.ToUpperInvariant());
        foreach(var part in parts){
            string source=saved==null?part.Path:Path.Combine(saved,part.Name);
            Game.CheckPath(Path.GetDirectoryName(source));
            if(!SteamInstall.Regular(source)||new FileInfo(source).Length>268435456)
                throw new IOException("Missing or unusual file. Check "+part.Name+".");
            using(var input=File.OpenRead(source)){
                if(!Game.X64(source,true)||!NvidiaFile.Trusted(source))throw new IOException("Cannot verify NVIDIA signature or architecture for "+part.Name+".");
                var f=FileVersionInfo.GetVersionInfo(source);
                var v=new Version(f.FileMajorPart,f.FileMinorPart,f.FileBuildPart,f.FilePrivatePart);
                if(!Identity(part.Name,f.ProductName,f.InternalName,f.FileDescription,v))
                    throw new IOException("Unrecognized or newer "+part.Name+". Keeping the original set.");
                if(part.Name.StartsWith("sl.",StringComparison.Ordinal)){
                    if(sl!=null&&v!=sl)throw new IOException("Mixed Streamline versions. Keeping the original set.");
                    sl=v;
                }
                part.Before=Sum(input);
                var latest=part.Name.StartsWith("sl.",StringComparison.Ordinal)?new Version(2,14,16,0):new Version(310,9,16,0);
                if(v==latest&&part.Change)throw new IOException("Different build of "+part.Name+" at the target version.");
            }
            key.Append('\n').Append(part.Path.ToUpperInvariant()).Append('\n').Append(part.Before).Append('\n').Append(part.After);
        }
        if(!parts.Any(p=>p.Change))throw new IOException("The NVIDIA set is already current.");
        using(var data=new MemoryStream(Encoding.UTF8.GetBytes(key.ToString())))return new Plan{Items=parts,Id=Sum(data)};
    }
    internal static bool Possible(Game g){
        return g!=null&&Hardware.Current.Legacy&&g.Install!=null&&g.Exe!=null&&g.Dir!=null&&g.Plugin!=null&&g.Root!=null&&
            g.Info.Eligible&&g.Info.Id==g.AppId&&g.Install.Id==g.AppId&&Same(g.Root,g.Install.Root)&&
            !g.BrowseOnly&&!g.Deferred&&!g.Learned&&!g.Recomp&&!g.Desktop&&!g.Ambiguous&&!g.Incomplete&&!g.Blocked&&
            !g.Info.Protected&&!g.HasEncore&&!g.OtherGenerator&&!g.UnresolvedLoader&&!g.TuningPaused&&
            (g.ListedTitle||g.LayoutMatched&&(g.Launcher==null||g.ExternalTarget&&g.Launcher.Store!="Xbox"))&&
            g.FGPair&&!Encore.Candidate(g)&&!Active(g)&&!Package.Managed(g)&&!Encore.Managed(g)&&
            Same(Path.GetDirectoryName(g.Exe),g.Dir)&&Same(g.LaunchTarget(),g.Exe)&&
            !g.HasLoader(g.Dir)&&!g.HasLoader(g.Plugin)&&!g.HasLoader(g.Root);
    }
    internal static void Discover(Game g){
        try{
            if(!Possible(g))return;
            g.Upgrade=InspectSet(g,null);
            g.UpgradeNote=g.Upgrade.Summary;
        }catch(IOException ex){if(Game.DiskFault(ex))throw;g.UpgradeNote=ex.Message;}
    }
    internal static bool UpgradeCandidate(Game g){
        return g!=null&&g.Upgrade!=null&&Hardware.Current.Legacy&&!g.TuningPaused&&!g.Blocked&&!g.Ambiguous&&!g.Incomplete&&
            !g.HasEncore&&!g.Deferred&&!g.BrowseOnly&&!g.OtherGenerator&&!g.UnresolvedLoader&&g.Info.Eligible&&!g.Info.Protected&&
            g.FGPair&&!Active(g);
    }
    internal static void CheckSnapshot(Game g){
        if(!UpgradeCandidate(g))throw new IOException("Automatic upgrade is unavailable. Scan again.");
        InstallWatch.RequireEvidence(g);
        g.GuardRuntime();
        if(!Inventory(g).Select(x=>x.Path).SequenceEqual(g.Upgrade.Items.Select(x=>x.Path),StringComparer.OrdinalIgnoreCase))
            throw new IOException("The NVIDIA component list changed. Scan again.");
    }
    internal static void Preflight(Game g){
        CheckSnapshot(g);
        if(InspectSet(g,null).Id!=g.Upgrade.Id)throw new IOException("The selected NVIDIA files changed. Scan again.");
    }
    const string Prefix="components-v1-";
    static Plan Recovery(Game g,string marker){
        if(!Regex.IsMatch(marker,@"\Acomponents-v1-[0-9A-F]{64}\z")||g.Plugin==null||g.Exe==null||g.Incomplete||g.Ambiguous)
            throw new IOException("Cannot identify the saved runtime. Review the installation.");
        var dir=Path.Combine(Backup(g),marker);
        Game.CheckPath(dir);
        var plan=InspectSet(g,dir);
        if(Prefix+plan.Id!=marker)throw new IOException("Plugin layout or backup changed. Nothing restored.");
        foreach(var part in plan.Items){
            var current=Hash(part.Path);
            if(current!=part.Before&&current!=part.After)throw new IOException("Game update or edited DLL detected. Nothing restored.");
        }
        return plan;
    }
}
