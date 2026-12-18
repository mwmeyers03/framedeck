using System;
using System.IO;

static class LongshotTests {
    static void Check(bool ok,string msg){if(!ok)throw new Exception("Longshot: "+msg);}
    static void Reject(string text){
        try{Longshot.Change(text);throw new Exception("Invalid Longshot graphics profile accepted");}
        catch(IOException){}
    }
    internal static void Run(){
        Check(Longshot.Evidence("NGX extensions loaded").StartsWith("No DLSS-G"),"runtime alone is insufficient");
        Check(Longshot.Evidence("600 of the last 600 game presents with DLSS-G on").Contains("600 of 600"),"present evidence");
        Check(Longshot.Evidence("700 of the last 600 game presents with DLSS-G on").StartsWith("No valid"),"reject broken counter");
        foreach(string nl in new[]{"\n","\r\n"}){
            string original=String.Join(nl,new[]{"[\"system/controls\"]","sensitivity = 5","[\"system/graphics\"]",
                "frame_generation = \"auto\"","frame_generation_by = \"built-in-fg\"","dlss = \"nvidia-dlaa\"",
                "nvidia_reflex = \"on\"","[\"system/interface\"]","language = \"fr\"",""});
            string trial=Longshot.Change(original);
            Check(trial.Contains("frame_generation_by = \"dlss-fg\""+nl)&&trial.Contains("frame_generation_multiplier = 4"+nl),"4x");
            Check(trial.Contains("dlss = \"nvidia-dlaa\""+nl)&&trial.Contains("nvidia_reflex = \"on\""),"preserve quality");
            Check(Longshot.Change(trial,original)==original,"round trip");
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
