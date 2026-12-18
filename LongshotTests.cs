using System;
using System.IO;

static class LongshotTests {
    static void Check(bool ok,string msg){if(!ok)throw new Exception("Longshot: "+msg);}
    static void Reject(string text){
        try{Longshot.Change(text);throw new Exception("Invalid Longshot graphics profile accepted");}
        catch(IOException){}
    }
    internal static void Run(){
        const string menu="Switch Home Menu",lichii=@"C:\Games\Lichii.exe";
        Check(LaunchPadApps.Allowed(menu,lichii,"-f -qlaunch")&&LaunchPadApps.Arguments(menu)=="-f -qlaunch"&&
            LaunchPadApps.Arguments("Lichii")==""&&!LaunchPadApps.Allowed("Lichii",lichii,"-f -qlaunch")&&
            !LaunchPadApps.Allowed(menu,@"C:\Games\eden.exe","-f -qlaunch"),"dedicated Lichii menu action");
        foreach(string args in new[]{"","-f","-qlaunch -f","-f -qlaunch test","-f -qlaunch\n","-f -qlaunch & exit","-f -qlaunch \"file\""})
            Check(!LaunchPadApps.Allowed(menu,lichii,args),"reject other menu commands");
        Check(Longshot.NormalArguments(false,false)=="--play"&&Longshot.NormalArguments(false,true)==""&&
            Longshot.NormalArguments(true,false)==""&&Longshot.NormalArguments(true,true)=="","review never auto-plays");
        Check(LaunchPadApps.Allowed("Steam",@"C:\Games\Steam.exe","")&&!LaunchPadApps.Allowed("Steam",@"C:\Games\Steam.exe","--test")&&
            !LaunchPadApps.Allowed("Steam",@"\\remote\share\Steam.exe","")&&!LaunchPadApps.Allowed("Steam",@"C:\Games\other.exe",""),"known launchers only");
        const string ini="[Overlay]\r\nFirstLaunchMenuShown=1\r\nToggleKey=135\r\n";
        var alt=Longshot.PacingText(ini,false);
        Check(alt.Contains("[Compatibility]\r\nRtx30FlipMetering=0")&&Longshot.PacingText(alt,true)==ini,"lossless pacing rollback");
        try{Longshot.PacingText(ini+"Other=1",false);throw new Exception("Custom settings overwritten");}catch(IOException){}
        const string log="Streamline DLSS Frame Generation: on, 4x\nvi: 2200 frames presented (60.0 fps over the last 5.0 s, interval 1)\nStreamline DLSS Frame Generation: of the last 600 game presents 599 with DLSS-G on, 599 of them given the HUD-less picture";
        Check(Longshot.Evidence(log).Contains("599 of 600")&&Longshot.Evidence(log).Contains("60.0 base")&&!Longshot.Evidence(log).Contains("240"),"native coverage");
        Check(Longshot.Evidence(log+"\nStreamline DLSS Frame Generation: off (the Insert menu is open)").Contains("paused"),"menu");
        Check(Longshot.Evidence(log+"\nDLSS Frame Gen (NGX): the feature was not made").Contains("NGX failed"),"provider failure");
        var sample=new RendererFG.Status{pid=18,processBirth=123,heartbeat=300,appliedFrameGenerationOn=true,activeFrameGeneration="dlss",actualFramesPresented=2,appliedMultiplier=2,safeMaximumMultiplier=2,ampereOutputReuseLatches=1,realFpsMilli=59984,dlssFpsMilli=119967,fpsOutputSource=4,fpsSampleAgeMs=96};
        string output=Longshot.Measurement(sample,18,123,321);
        Check(output.Contains("120.0 FPS")&&output.Contains("Limited to 2")&&!output.Contains("240"),"4x requested but 2x applied");
        Check(Longshot.Measurement(sample,18,122,321)==""&&Longshot.Measurement(sample,18,123,355)==""&&Longshot.Measurement(sample,17,123,321)=="","reject stale and unrelated samples");
        sample.fpsSampleAgeMs=4294967295L;
        Check(Longshot.Measurement(sample,18,123,321).Contains("unverified"),"expired FPS");
        sample.fpsSampleAgeMs=50;sample.appliedMultiplier=sample.actualFramesPresented=sample.safeMaximumMultiplier=4;sample.dlssFpsMilli=239960;
        Check(Longshot.Measurement(sample,18,123,321).Contains("240.0 FPS"),"4x applied");
        sample.appliedFrameGenerationOn=false;
        Check(Longshot.Measurement(sample,18,123,321)=="","inactive");
        Check(Longshot.Evidence("NGX extensions loaded").StartsWith("No DLSS-G"),"runtime alone is insufficient");
        Check(Longshot.Evidence("600 of the last 600 game presents with DLSS-G on").Contains("600 of 600"),"present evidence");
        Check(Longshot.Evidence("700 of the last 600 game presents with DLSS-G on").StartsWith("No valid"),"reject broken counter");
        foreach(string nl in new[]{"\n","\r\n"}){
            string original=String.Join(nl,new[]{"[\"system/controls\"]","sensitivity = 5","[\"system/graphics\"]",
                "frame_generation = \"auto\"","frame_generation_by = \"built-in-fg\"","dlss = \"nvidia-dlaa\"",
                "nvidia_reflex = \"on\"","[\"system/interface\"]","language = \"fr\"",""});
            string trial=Longshot.Change(original);
            Check(Longshot.FixedDlss(trial)&&Longshot.FixedDlss(trial.Replace("frame_generation_by = \"dlss-fg\""+nl,"")),"explicit and implicit DLSS provider");
            Check(!Longshot.FixedDlss(original)&&!Longshot.FixedDlss(trial.Replace("dlss-fg","built-in-fg"))&&!Longshot.FixedDlss(trial+trial),"preserve other providers and ambiguous settings");
            string ngx=original.Replace("frame_generation = \"auto\"","frame_generation = \"fixed\""+nl+"frame_generation_multiplier = 4"+nl+"dlss_fg_through = \"ngx\"").Replace("nvidia_reflex = \"on\"","nvidia_reflex = \"on-boost\"");
            string repaired=Longshot.RepairText(ngx);
            Check(!Longshot.FixedDlss(ngx)&&Longshot.FixedDlss(repaired),"only Streamline launches");
            Check(!repaired.Contains("dlss_fg_through")&&repaired.Contains("\"dlss-fg\"")&&repaired.Contains("\"on-boost\""),"restore Streamline without resetting Reflex");
            try{Longshot.RepairText(repaired);throw new Exception("Repair overwrote fresh choice");}catch(IOException){}
            Check(trial.Contains("frame_generation_by = \"dlss-fg\""+nl)&&trial.Contains("frame_generation_multiplier = 4"+nl),"4x");
            Check(trial.Contains("dlss = \"nvidia-dlaa\""+nl)&&trial.Contains("nvidia_reflex = \"on\""),"preserve quality");
            Check(Longshot.Change(trial,original)==original,"round trip");
            string implicitTrial=trial.Replace("frame_generation_by = \"dlss-fg\""+nl,"").Replace("sensitivity = 5","sensitivity = 8");
            Check(Longshot.Change(implicitTrial,original)==original.Replace("sensitivity = 5","sensitivity = 8"),"restore omitted provider after menu save");
            foreach(string edited in new[]{trial.Replace("dlss-fg","built-in-fg"),implicitTrial.Replace("multiplier = 4","multiplier = 2"),
                implicitTrial.Replace("nvidia-dlaa","off"),implicitTrial.Replace("dlss = ","dlss_fg_through = \"ngx\""+nl+"dlss = ")})
                Check(Longshot.Change(edited,original)==edited,"preserve changed provider, backend or multiplier");
            string disabled=trial.Replace("\"fixed\"","\"off\"");
            Check(Longshot.Change(disabled,original)==disabled,"respect crash reset or manual edit");
            Check(Longshot.Change(trial.Replace("sensitivity = 5","sensitivity = 8"),original)==original.Replace("sensitivity = 5","sensitivity = 8"),"keep controls");
            Reject(original.Replace("dlss = ","dlss_fg_through = \"ngx\""+nl+"dlss = "));
            Reject(original.Replace("dlss = ","frame_rate_cap = 120"+nl+"dlss = "));
            Reject(original.Replace("built-in-fg","fsr"));
            Reject(original.Replace("nvidia-dlaa","off"));
            Reject(original.Replace("system/graphics","other"));
            Reject(original+original);
            Reject(trial);
        }
        Console.WriteLine("PASS Longshot profile, 4x settings, rollback, custom options and duplicate guards");
    }
}
