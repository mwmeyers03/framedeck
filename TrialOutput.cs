using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

// The window identifies the output. It does not identify the rendering adapter.
// Require a single eligible adapter and keep raw device identifiers out of history.
sealed class TrialOutput {
    internal readonly string Scope,Device,DisplayKey,Run;
    internal readonly int Hz;
    TrialOutput(string scope,string device,string displayKey,string run,int hz){
        Scope=scope;Device=device;DisplayKey=displayKey;Run=run;Hz=hz;
    }
    internal static string Digest(params string[] values){
        var data=new StringBuilder();
        foreach(var value in values)data.Append((value??"").Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(value);
        using(var hash=SHA256.Create())return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(data.ToString()))).Replace("-","");
    }
    internal static bool Supported(int hz){return hz>=60&&hz<=360&&Lossless.Nominal(hz)==hz;}
    internal static string Key(Hardware gpu,DisplayTarget d){
        if(!gpu.Legacy||gpu.DriverKey==null||d==null||!d.Known||d.Hz>600||String.IsNullOrWhiteSpace(d.Monitor)||
            !String.Equals(d.Adapter.Trim(),gpu.Name,StringComparison.OrdinalIgnoreCase))return null;
        return Digest(gpu.DriverKey,d.Device.ToUpperInvariant(),d.Monitor.ToUpperInvariant(),
            d.Width+"x"+d.Height,d.Hz.ToString(),d.Target.ToString());
    }
    internal static TrialOutput From(Hardware gpu,DisplayTarget d,Live s){
        string display=Key(gpu,d);
        if(display==null||s==null||s.process==null||s.process.id<=0||String.IsNullOrWhiteSpace(s.process.startedAt)||
           s.superResolution==null||s.superResolution.output==null||s.superResolution.output.Length!=2||
           s.superResolution.output[0]<=0||s.superResolution.output[1]<=0||s.frameGeneration==null||s.neuralRendering==null)return null;
        if(s.gpu!=null&&System.Text.RegularExpressions.Regex.IsMatch(s.gpu.architecture??"",
            @"\b(Ada(?: Lovelace)?|Blackwell|Hopper|Turing|Pascal|Maxwell|Volta|RDNA\w*|Xe|SM[_ -]?(?:75|89|90|120))\b",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase))return null;
        string scope=Digest("display-v1",display,s.api,String.Join("x",s.superResolution.output),
            s.gpu==null?null:s.gpu.architecture,s.gpu==null?null:s.gpu.driver,s.superResolution.dll,
            s.frameGeneration.mode,s.frameGeneration.dll,s.neuralRendering.dll);
        return new TrialOutput(scope,d.Device,display,s.process.id+"|"+s.process.startedAt,d.Target);
    }
    internal static TrialOutput Foreground(Live s){
        return s==null||s.process==null?null:From(Hardware.Current,DisplayTarget.Foreground(s.process.id),s);
    }
    internal bool Same(TrialOutput current){
        return current!=null&&Scope==current.Scope&&Hz==current.Hz&&Run==current.Run;
    }
    internal bool StillAttached(Hardware gpu,DisplayTarget d){return Key(gpu,d)==DisplayKey;}
    internal bool Attached(){return StillAttached(Hardware.Current,DisplayTarget.Attached(Device));}
}

// Session logs do not include monitor identity. Only compare against a target
// observed during this exact launch. A mixed launch retains its raw FPS data.
partial class Game {
    readonly object displayLock=new object();
    TrialOutput sessionOutput;
    bool mixedOutput;
    internal void RememberOutput(TrialOutput output){
        if(output==null)return;
        lock(displayLock){
            if(sessionOutput==null||sessionOutput.Run!=output.Run){sessionOutput=output;mixedOutput=false;}
            else if(!sessionOutput.Same(output))mixedOutput=true;
        }
    }
    internal int ObservedTarget(Live s){
        if(s==null||s.process==null)return 0;
        lock(displayLock){
            return !mixedOutput&&sessionOutput!=null&&sessionOutput.Run==s.process.id+"|"+s.process.startedAt?sessionOutput.Hz:0;
        }
    }
    internal bool MixedDisplay(Live s){
        if(s==null||s.process==null)return false;
        lock(displayLock){
            return mixedOutput&&sessionOutput!=null&&sessionOutput.Run==s.process.id+"|"+s.process.startedAt;
        }
    }
    internal int ReportTarget(Live s,bool running){
        if(running){
            var output=TrialOutput.From(Hardware.Current,DisplayTarget.GameWindow(s.process.id),s);
            if(output==null)return 0;
            RememberOutput(output);
        }
        return ObservedTarget(s);
    }
}
