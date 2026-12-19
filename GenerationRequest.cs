using System;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

// A clock boundary for a successful edit, never a permission or a backup.
// Keep no log text, account details, executable names or paths in this file.
static class GenerationRequest {
    static readonly CultureInfo Culture=CultureInfo.InvariantCulture;
    static readonly Regex Format=new Regex(@"\AFG1 ([0-9]{18}) ([0-9A-F]{64})\z");
    static string Marker(Game g){
        if(!Regex.IsMatch(g.AppId??"",@"\A[0-9]{1,32}\z"))throw new IOException("Missing game identifier.");
        return Path.Combine(RuntimeSet.Home,"fg-request-"+g.AppId+".txt");
    }
    internal static string Bind(Game g,string path,string key,string section,string value,string backup){
        if(!g.HasEncore||g.Install==null||g.Install.Id!=g.AppId||String.IsNullOrEmpty(g.Exe))return null;
        try{
            Game.CheckPath(Path.GetDirectoryName(backup));
            if(!SteamInstall.Regular(backup))return null;
            using(var input=new FileStream(backup,FileMode.Open,FileAccess.Read,FileShare.Read))
            using(var sha=SHA256.Create()){
                if(input.Length>524288)return null;
                return TrialOutput.Digest(g.Install.Key,g.Exe.ToUpperInvariant(),path.ToUpperInvariant(),key,section,value,
                    Path.GetExtension(backup),File.GetCreationTimeUtc(backup).Ticks.ToString(Culture),
                    File.GetLastWriteTimeUtc(backup).Ticks.ToString(Culture),BitConverter.ToString(sha.ComputeHash(input)));
            }
        }catch(Exception ex){if(Game.DiskFault(ex))throw;return null;}
    }
    static string Read(string file){
        Game.CheckPath(Path.GetDirectoryName(file));
        if(!SteamInstall.Regular(file))throw new IOException("Unknown request marker.");
        using(var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read)){
            if(stream.Length!=87)throw new IOException("Unexpected request length.");
            using(var reader=new BinaryReader(stream)){
                string text=Encoding.ASCII.GetString(reader.ReadBytes(87));
                if(!Format.IsMatch(text))throw new IOException("Unknown request format.");
                return text;
            }
        }
    }
    internal static bool Record(Game g,string binding,DateTime savedUtc){
        if(binding==null||!g.HasEncore||savedUtc.Kind!=DateTimeKind.Utc)return false;
        try{
            string file=Marker(g),clock=savedUtc.Ticks.ToString(Culture);
            string text="FG1 "+clock+" "+TrialOutput.Digest(binding,clock);
            if(!Format.IsMatch(text))return false;
            Directory.CreateDirectory(RuntimeSet.Home);
            Game.CheckPath(RuntimeSet.Home);
            string before=Game.Exists(file)?Read(file):null;
            string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write))
                using(var writer=new StreamWriter(output,Encoding.ASCII))writer.Write(text);
                if(before==null)File.Move(temp,file);
                else if(Read(file)==before)File.Replace(temp,file,null);
                else return false;
                return Read(file)==text;
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }catch(Exception ex){if(Game.DiskFault(ex))throw;return false;}
    }
    internal static DateTime? When(Game g,string binding){
        if(binding==null||!g.HasEncore)return null;
        try{
            string file=Marker(g);
            if(!File.Exists(file))return null;
            var m=Format.Match(Read(file));
            string clock=m.Groups[1].Value;
            if(m.Groups[2].Value!=TrialOutput.Digest(binding,clock))return null;
            DateTime time=new DateTime(Int64.Parse(clock,Culture),DateTimeKind.Utc);
            if(time.Year>=2000&&time<=DateTime.UtcNow)return time;
        }catch(Exception ex){if(Game.DiskFault(ex))throw;}
        return null;
    }
    internal static string Describe(DateTime? saved,DateTime? launch,SessionHistory report){
        if(saved.HasValue&&(!launch.HasValue||launch.Value<=saved.Value))
            return "DLSS FG requested. Waiting for matching timings from a later launch.";
        if(!launch.HasValue||report==null)return "Waiting for matching Encore session files.";
        string when=(saved.HasValue?"After the saved request":"Session history")+" · "+launch.Value.ToLocalTime().ToString("g")+" · ";
        if(report.OffSeconds>0){
            string earlier=report.ObservedFactor>=2?"Earlier, "+report.ObservedFactor+"× FG was observed. ":"";
            return when+earlier+"Encore reported FG off for "+Math.Floor(report.OffSeconds).ToString(Culture)+
                " s near the end of this sample. Focused time may include menus. Check the FG overlay during gameplay.";
        }
        if(report.ObservedFactor<2)return "No sustained foreground FG confirmed. Keep the game in focus past startup and check again.";
        return when+report.ObservedFactor+"× FG observed for "+
            Math.Floor(report.ObservedSeconds).ToString(Culture)+" s in focus. "+
            (report.LaterChange?"Later samples changed. ":"")+"May include menus.";
    }
}
