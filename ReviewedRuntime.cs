using System;
using System.IO;
using System.Linq;

// Bind upgrades to reviewed stock runtimes. Backup discovery remains possible after a build change.
static partial class RuntimeSet {
    static readonly string[][] ControlFiles={
        new[]{"nvngx_dlss.dll","B87E8BE9D100F6ACEA40704646CC03767CC7CB15A8F94E46C5BDE8988B951981","D00B5B0AB29C3CA101B70C3A5ECB3A01B7EF33766A3383A28A18623083E6123E"},
        new[]{"nvngx_dlssd.dll","C114DC03B09DCF1971CD152887C43667D384C64516C41FAEA8CC695AC1F524A9","B49435AE346F227FEAFE7BBE937D88277EA0EE7323975EC06488F377FDB46CEE"},
        new[]{"nvngx_dlssg.dll","F4E217D2A913012AA81F114F7B1EF13799C787ADEEDEA04A4F9381EC923FE5B0","8D59D49B36410DD6B62FEF2503A5871D347415BD85D943FA0848563A95DD50C7"},
        new[]{"sl.common.dll","8EF014C3F883512EF00861D0DA1AA7E3C38E5D3A91853D2D6F3C2DC3520533B3","38EEA3B4209AFC455636EA372B5933D65FCC13BECEC6C84D101DCFC4D8648F75"},
        new[]{"sl.dlss_d.dll","3C053E64337612ECDA4C1C0BFE669ABB7F336207A2DFA6AAC3FB2CE2E4067821","8DFF36FD063094EB1F659E8D4DCD52C7423859A9C4A3DF3796084C48412D60AC"},
        new[]{"sl.dlss_g.dll","ABE382A0322C0A2D3E82FD7D5904A48CD3540999C5C58484FECD4365AD7AB9D8","3ED9538DF724993BEA8A050195A6A78B9C8C8A566D5B05ADE477AAB3C390E90F"},
        new[]{"sl.dlss.dll","81648ED0745EB2D5A78C6940B37433D6C0D203BA568843BBED1742940F019832","18871EEA87C90345DA97D8109FAA81EA7D5840E8D99B51B55B0E46CFA177F84E"},
        new[]{"sl.interposer.dll","C1CE704D4B0D573AC837A7E71081BBA2E4BA11694D93CC161D0B3E0EDF924262","B1D7395AEBD7B9722841D64DCF7433680020B6A8E421F851C16D5BA0C2182EDF"},
        new[]{"sl.pcl.dll","B26EBEFCEC56B59DF3A0376FC75B90A6D0550DE93522EDD8FB164C015122D18C","5698C38E722318681F215C9FE68E45B9BEDD51378ACC699D8EEE26E961E57770"},
        new[]{"sl.reflex.dll","39B9DD17FBAE0A4366298A257EF6E1AF465B7D99206E4E8EB2E0804BB7C9CB12","443577E869352436FF7EC8F4D9C90418D3E95368436CE219261E0F4F07A38122"},
    };
    internal static bool Trial(Game g){
        if(g==null||g.Deferred||g.Root==null||g.Info.Id!=g.AppId||g.Dir==null||g.Plugin==null)return false;
        string name=g.AppId=="3669870"?"CONTROLResonant.exe":null;
        return name!=null&&String.Equals(g.Exe,Path.Combine(g.Root,name),StringComparison.OrdinalIgnoreCase)&&
            String.Equals(g.Dir,g.Root,StringComparison.OrdinalIgnoreCase)&&
            String.Equals(g.Plugin.TrimEnd('\\'),g.Root.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase);
    }
    static string[][] Files(Game g){return Trial(g)?ControlFiles:Rules;}
    internal static bool Reviewed(Game g){
        if(g==null||g.Install==null||g.Root==null||g.Exe==null||g.Dir==null||g.Plugin==null||
            g.Launcher!=null||g.AppId!=g.Install.Id||!g.ListedTitle||!Layout(g)||
            !String.Equals(g.Root,g.Install.Root,StringComparison.OrdinalIgnoreCase)||
            !String.Equals(Path.GetDirectoryName(g.Exe),g.Dir,StringComparison.OrdinalIgnoreCase))return false;
        return Trial(g)?g.Install.Build=="27132321":g.Install.Build=="25253786";
    }
    internal static bool UpgradeCandidate(Game g){
        return Reviewed(g)&&Hardware.Current.Legacy&&g.Ready&&g.FGPair&&g.Info.Eligible&&!g.BrowseOnly&&
            !g.Ambiguous&&!g.Deferred&&!g.Incomplete&&!g.Blocked&&!g.HasEncore&&!g.OtherGenerator&&
            !g.Info.Protected&&!g.UnresolvedLoader&&!g.TuningPaused&&!Active(g)&&!Encore.Candidate(g);
    }
    internal static void Preflight(Game g){
        if(!UpgradeCandidate(g))throw new IOException("This build or offline status changed. Rescan before using Encore.");
        InstallWatch.RequireEvidence(g);
        g.Guard(false);
        if(!UpgradeCandidate(g)||g.HasLoader(g.Dir)||Encore.Managed(g)||Package.Managed(g)||
            !String.Equals(g.LaunchTarget(),g.Exe,StringComparison.OrdinalIgnoreCase)||!Originals(g))
            throw new IOException("The installed game or NVIDIA files do not match this reviewed update.");
        foreach(var rule in Files(g))
            if(!NvidiaFile.Trusted(PathFor(g,rule)))throw new IOException("Cannot verify original NVIDIA signature.");
    }
    static bool Originals(Game g){
        if(!Layout(g)||Active(g))return false;
        Game.CheckPath(g.Plugin);
        var rules=Files(g);
        if(Directory.GetFiles(g.Plugin,"sl.*.dll").Length!=rules.Count(x=>x[0].StartsWith("sl.")))return false;
        foreach(var rule in rules){
            string file=PathFor(g,rule);
            if(!SteamInstall.Regular(file)||Hash(file)!=rule[1])return false;
        }
        return true;
    }
}
