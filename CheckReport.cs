using System;
using System.IO;
using System.Text;
using System.Security.Cryptography;
using Forms=System.Windows.Forms;

// Embedded, individually reviewed data only. No discovery of plug-ins or files.
// A result is a description. It must never authorize setup, a write or a launch.
sealed class DiagnosticTable {
    readonly string[] lookup;
    internal DiagnosticTable(string name,string pin){
        lookup=Read(name,pin);
    }
    static string[] Read(string name,string pin){
        try{
            using(var stream=typeof(DiagnosticTable).Assembly.GetManifestResourceStream(name+".rule")){
                if(stream==null||stream.Length>1024)return null;
                using(var reader=new StreamReader(stream,Encoding.ASCII,false)){
                    return Decode(reader.ReadToEnd().Replace("\r\n","\n"),pin);
                }
            }
        }catch(IOException){return null;}
        catch(CryptographicException){return null;}
    }
    internal static string[] Decode(string source,string pin){
        if(String.IsNullOrEmpty(source)||source.Length>1024)return null;
        using(var sha=SHA256.Create()){
            if(BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(source))).Replace("-","")!=pin)return null;
        }
        var rows=source.Split('\n');
        if(rows.Length!=3||rows[2]!="")return null;
        var answers=new string[32];
        foreach(string clause in rows[0].Split(';')){
            var parts=clause.Split('=');
            if(parts.Length!=2||parts[0].Length!=5)return null;
            int mask=0,value=0;
            foreach(char digit in parts[0]){
                mask<<=1;value<<=1;
                if(digit=='?')continue;
                mask|=1;
                if(digit=='1')value|=1;else if(digit!='0')return null;
            }
            int added=0;
            for(int i=0;i<32;i++)if(answers[i]==null&&(i&mask)==value){answers[i]=parts[1];added++;}
            if(added==0)return null;
        }
        if(Array.IndexOf(answers,null)>=0)return null;
        foreach(var example in rows[1].Split(';')){
            var row=example.Split('=');
            if(row.Length!=2||row[0].Length!=5||answers[Convert.ToInt32(row[0],2)]!=row[1])return null;
        }
        return answers;
    }
    // An unknown fact is not a negative observation. All completions must agree.
    internal string Resolve(bool? a,bool? b,bool? c,bool? d,bool? e){
        if(lookup==null)return "UNKNOWN";
        var facts=new bool?[]{a,b,c,d,e};
        int mask=0,bits=0;
        foreach(var fact in facts){
            mask<<=1;bits<<=1;
            if(!fact.HasValue)continue;
            mask|=1;if(fact.Value)bits|=1;
        }
        string result=null;
        for(int i=0;i<32;i++)if((i&mask)==bits){
            if(result!=null&&result!=lookup[i])return "UNKNOWN";
            result=lookup[i];
        }
        return result??"UNKNOWN";
    }
}

static class DiagnosticRules {
    internal static readonly DiagnosticTable Recovery=new DiagnosticTable("Recovery","3D756B282F1897005388BAAECA7DE46C9B27BBD5974F8F62ABC79554476AC5D3");
    internal static readonly DiagnosticTable Repair=new DiagnosticTable("Repair","AF222DE9735BB114C400B6133C7227061F37D397E69E1721625175B007F71484");
    internal static readonly DiagnosticTable Latency=new DiagnosticTable("Latency","D15A796235AEBC43C3E0B954FEFB47D91459F0808B5EAFBB4B60D851DFDE8446");
    internal static readonly DiagnosticTable Generation=new DiagnosticTable("Generation","56D297712F40C754014DCD851F1321DFA377FAA944E68C0E49DFA2AFF95463BC");
    internal static readonly DiagnosticTable Refresh=new DiagnosticTable("Refresh","73E492A2A1C11AE5BDB2660E930800CB7D208722CE202DB3BE7F8DEF52A7F952");
    internal static readonly DiagnosticTable FramePair=new DiagnosticTable("FramePair","5A322E41AE2DFAFA70E10EFF08294A82F327BA5529B87E95412110817672A568");
    internal const string IdentityPin="90561E1A404C51C708C3A551899E0C32FDB87C47CC2D3BA9FAC246AD2E464E49";
    internal static readonly DiagnosticTable Identity=new DiagnosticTable("Identity",IdentityPin);
    internal static readonly DiagnosticTable Route=new DiagnosticTable("Route","989D19F13C62C7850FBAC3477C832EC1F69FE211C6F79AE799661C0460F4E84A");
    internal static readonly DiagnosticTable Timing=new DiagnosticTable("Timing","9EDA9F681F8879768A92630A5F4C1C426B6FA6E81665E179109CBF496709CFEB");
    internal static readonly DiagnosticTable Launch=new DiagnosticTable("Launch","5A6A26E5CCFAF616BC49DD008838B302FF237226923D1D65973EC1F3F978E78C");
    internal static readonly DiagnosticTable Helper=new DiagnosticTable("Helper","53D01A9ADD62D5E5C28F0F2017AA168E08E51DEBD6164197D8339D88B12B2FB1");
}

// First sightings belong to one retained launch. Never infer helper ownership,
// live capture or generated frames from process presence or a window class.
sealed class LaunchEvidence {
    internal readonly string Launch,Helper;
    internal readonly bool Exited,Uncertain;
    internal LaunchEvidence(string[] events,bool bound){
        int sent=Array.IndexOf(events,"Store dispatch");
        int returned=Array.IndexOf(events,"Store returned");
        int renderer=Array.IndexOf(events,"Renderer detected");
        bool failed=Array.IndexOf(events,"Observation unavailable")>=0||
            Array.IndexOf(events,"Process observation unavailable")>=0||
            Array.IndexOf(events,"Process ended or changed")>=0;
        bool dispatched=sent>=0&&returned>sent;
        bool attached=bound&&dispatched&&renderer>returned&&!failed;
        Uncertain=failed||(renderer>=0&&!attached);
        int window=Array.IndexOf(events,"Game window detected");
        int focus=Array.IndexOf(events,"Game in foreground");
        Launch=DiagnosticRules.Launch.Resolve(dispatched,attached,window>renderer&&attached,
            focus>renderer&&attached,Uncertain);
        Helper="UNKNOWN";
        if(!attached)return;
        int request=Array.IndexOf(events,"Helper requested");
        int process=Array.IndexOf(events,"Helper process present");
        int surface=Array.IndexOf(events,"Scaling window observed");
        int error=Array.IndexOf(events,"Helper start failed");
        Exited=Array.IndexOf(events,"Helper exited during startup")>renderer;
        if(Exited)return;
        // A failure marker may also mean preflight failed. Only attribute it
        // to a request seen earlier on this renderer.
        if(error>=0&&(request<=renderer||error<=request))return;
        if(surface>=0&&(process<=renderer||surface<=process))return;
        Helper=DiagnosticRules.Helper.Resolve(request>renderer,process>renderer,surface>renderer,
            error>renderer,true);
    }
    internal string Stage {
        get {
            switch(Launch){
                case "FOCUSED":return "foreground window observed";
                case "WINDOW":return "window observed";
                case "PROCESS":return "renderer observed";
                case "DISPATCH":return "store call returned";
                default:return Uncertain?"observation unavailable":"unknown";
            }
        }
    }
    internal string HelperSummary {
        get {
            if(Exited)return "The helper exited during startup. Review its startup message before retrying.";
            switch(Helper){
                case "FAILED":return "A startup error followed the helper request. An exit was not confirmed.";
                case "SURFACE":return "A scaling window was seen. Capture and generated FPS remain unknown.";
                case "PROCESS":return "The helper was present. It may already have been running. Capture is unknown.";
                case "REQUEST":return "The helper was requested. Startup and capture are unconfirmed.";
                default:return "";
            }
        }
    }
    internal string HelperStatus {
        get {
            if(Exited)return "exit observed during startup";
            switch(Helper){
                case "FAILED":return "startup error after request";
                case "REQUEST":return "start requested";
                case "PROCESS":return "process observed";
                case "SURFACE":return "scaling window observed";
                default:return "unknown";
            }
        }
    }
}
// Deliberately no free-text fields. Never serialize a game, trace, path or error.
static class MeasurementEvidence {
    // A matched time span does not establish a causal link between streams.
    internal static string Windows(bool? aligned){
        switch(DiagnosticRules.FramePair.Resolve(true,true,aligned,true,true)){
            case "PAIR": return "Same sample window. Software rates only.";
            case "UNALIGNED": return "Different windows. Do not compare rates.";
            default: return "Window match unknown. Do not compare rates.";
        }
    }
    // These providers supply no count of generated frames and no paired input/display events.
    // Do not derive either from a multiplier, a helper window or two software rates.
    internal static string MissingCounter(){
        return DiagnosticRules.Generation.Resolve(null,false,null,null,null)=="UNKNOWN"
            ? "no generated-frame counter" : "counter unverified";
    }
    internal static string MissingLatency(){
        return DiagnosticRules.Latency.Resolve(false,false,null,null,null)=="UNKNOWN"
            ? "no paired input/display events" : "timing unverified";
    }
    internal static string EditAdvice(bool manual,bool? playing,bool? identity,bool conflict,bool preview){
        switch(DiagnosticRules.Repair.Resolve(manual,playing,identity,conflict,preview)){
            case "HELD": return "Edits paused. Review your manual choice.";
            case "BUSY": return "Close the game before editing settings.";
            case "CONFLICT": return "Review conflicting settings before editing.";
            case "PREVIEW": return "Preview only. FrameDeck checks again before saving.";
            default: return null;
        }
    }
}
sealed class CheckReport {
    internal enum Selection { Unknown,InGame,External,Enhancement,Native,Fallback }
    internal readonly string Text;
    internal CheckReport(bool duplicate,bool incomplete,bool cached,bool hold,bool pending,
        bool saved,Selection selected,string timing,LaunchEvidence launch,bool conflict=false,
        bool? sameWindow=null,bool manual=false,bool? playing=null,bool settingsConflict=false){
        bool evidence=timing=="CURRENT"&&!duplicate&&!incomplete&&!cached&&!hold;
        bool? proof=evidence?(bool?)true:null;
        string id=DiagnosticRules.Identity.Resolve(proof,duplicate,proof,proof,proof);
        string install=id=="AMBIGUOUS"?"conflicting records":cached?"cached listing only":
            incomplete?"scan incomplete":id=="IDENTIFIED"?"matched for this check":"not verified";
        string setup=conflict?"possible generator overlap":hold?"on hold":pending?"waiting for checks":saved?"saved":"needs review";
        string path=selected==Selection.External?"external optical-flow fallback":
            selected==Selection.Native?"native NVIDIA DLSS FG requested":
            selected==Selection.Fallback?"optical-flow fallback requested":
            selected==Selection.InGame?"in-game option":selected==Selection.Enhancement?"enhancement profile":"unknown";
        string observation=launch==null?"unknown":launch.Stage;
        string helper=launch==null?"unknown":launch.HelperStatus;
        string state=evidence?"matched sample at preview":timing=="EXPIRED"?"expired":
            timing=="UNMATCHED"?"sample replaced":"no verified sample";
        string next=duplicate?"Resolve duplicate records and rescan.":cached||incomplete?"Check library access and refresh.":
            conflict?"Check both settings. Use one generator.":
            hold?"Review the hold before changing setup.":pending?"Wait for checks to finish.":!saved?"Review game setup.":
            launch!=null&&launch.Exited?"Review why the scaling helper exited.":
            launch!=null&&launch.Helper=="FAILED"?"Check the helper startup error.":
            timing=="EXPIRED"||timing=="UNMATCHED"?"Reopen the check for fresh timing.":
            evidence&&sameWindow!=true?"Play in focus for 40 s. Reopen this check.":
            evidence?"Compare matched game and output counters.":"Check in-game output with one generator.";
        string advice=MeasurementEvidence.EditAdvice(manual,playing,proof,conflict||settingsConflict,false);
        Text=Align(new[]{
            "FrameDeck diagnostic snapshot v2",
            "Install match    "+install,
            "Setup    "+setup,
            advice==null?null:"Editing    "+advice,
            "Selected route    "+(saved&&!duplicate&&!incomplete&&!cached&&!hold?path:"unknown"),
            "Last launch    "+observation,
            "Scaling helper    "+helper,
            "Timing    "+state,
            evidence?"Rates    "+MeasurementEvidence.Windows(sameWindow):null,
            "Generated FPS    unknown ("+MeasurementEvidence.MissingCounter()+")",
            "Input latency    unknown ("+MeasurementEvidence.MissingLatency()+")",
            "Next    "+next
        });
    }
    internal CheckReport(PerformanceRun run,DateTime now){
        var ci=System.Globalization.CultureInfo.InvariantCulture;
        bool valid=run!=null&&run.Count>=1&&run.Count<=100000&&run.Factor>=2&&run.Factor<=6&&
            run.Target>=30&&run.Target<=600&&run.Started.Year>=2000&&run.First>=run.Started&&
            run.Last<=now&&run.Last>=run.First&&(run.Last-run.First).TotalSeconds>=(run.Count-1)*(run.Counter?5:30)&&
            run.Base>0&&run.Base<=2000&&run.Output>0&&run.Output<=2000&&
            (run.Counter?run.Tail==0:run.Tail>0&&run.Tail<=2000);
        bool usable=valid&&run.Eligible;
        string stage=!valid?"invalid or future sample":run.CounterConflict?"conflicting counters":run.Mixed?"setup changed":
            !usable?"short observation":"matched historical readings";
        var lines=new System.Collections.Generic.List<string>();
        lines.Add("FrameDeck session snapshot v1");
        lines.Add("Evidence    "+stage);
        if(valid){
            lines.Add("Source    "+(run.Counter?"renderer counters":"frame timing windows"));
            lines.Add("Coverage    "+run.Count.ToString(ci)+" samples over "+Math.Floor((run.Last-run.First).TotalSeconds).ToString(ci)+" s");
        }
        if(usable){
            lines.Add("Mean game rate    "+run.Base.ToString("F1",ci)+" FPS");
            lines.Add((run.Counter?"Mean renderer rate    ":"Mean of presentation medians    ")+run.Output.ToString("F1",ci)+" FPS");
            if(!run.Counter)lines.Add("Mean window P99    "+run.Tail.ToString("F1",ci)+" ms");
        }
        lines.Add("Generated FPS, display output and latency    unknown");
        lines.Add("Generation    "+MeasurementEvidence.MissingCounter());
        lines.Add("Latency    "+MeasurementEvidence.MissingLatency());
        lines.Add("Next    "+(!valid?"Check the clock and collect new samples.":
            run.Mixed||run.CounterConflict?"Repeat with one unchanged setup.":
            !usable?"Collect three readings spanning at least one minute.":"Compare the same scene on another run."));
        Text=Align(lines.ToArray());
    }
    static string Align(string[] lines){
        lines=Array.FindAll(lines,x=>x!=null);
        for(int i=1;i<lines.Length;i++){
            int split=lines[i].IndexOf("    ",StringComparison.Ordinal);
            if(split>0&&split<21)
                lines[i]=lines[i].Substring(0,split).PadRight(21)+lines[i].Substring(split+4);
        }
        return String.Join("\r\n",lines);
    }
    internal void SaveNew(string destination){
        string file=Path.GetFullPath(destination);
        if(!String.Equals(Path.GetExtension(file),".txt",StringComparison.OrdinalIgnoreCase)||
            file.StartsWith(@"\\",StringComparison.Ordinal)||file.IndexOf(':',2)>=0||
            new DriveInfo(Path.GetPathRoot(file)).DriveType!=DriveType.Fixed)
            throw new IOException("Choose a new local text file.");
        for(var dir=Directory.GetParent(file);dir!=null;dir=dir.Parent)
            if(!dir.Exists||(dir.Attributes&FileAttributes.ReparsePoint)!=0)
                throw new IOException("Choose a local folder without links.");
        var bytes=new UTF8Encoding(false).GetBytes(Text);
        using(var output=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
            output.Write(bytes,0,bytes.Length);
            output.Flush(true);
        }
    }
}

sealed class ReportPreview:FlowDialog {
    internal ReportPreview(CheckReport report):base("Report preview","Local text file  /  No upload",610,570){
        var card=Card("Exactly what will be saved");
        var body=Add(card,TextLine(report.Text,14,Bright));
        body.FontFamily=new System.Windows.Media.FontFamily("Consolas");
        body.LineHeight=21;
        Space(card,12);
        Add(card,TextLine("Snapshot only. No title, paths, IDs, timestamps or raw logs. Choose a new file on a local drive.",13,Muted));
        var back=ActionButton(Footer,"Back",Close);
        ActionButton(Footer,"Save text…",delegate{
            using(var picker=new Forms.SaveFileDialog{Title="Save a new local report",FileName="FrameDeck-report.txt",
                Filter="Text file (*.txt)|*.txt",DefaultExt="txt",RestoreDirectory=true,
                AddExtension=true,OverwritePrompt=false,DereferenceLinks=false}){
                if(picker.ShowDialog(this)!=Forms.DialogResult.OK)return;
                try{report.SaveNew(picker.FileName);}
                catch(Exception){
                    Notice(this,"Could not save report","Use a new file name in a writable local folder. Existing files are never replaced. A failed write can leave an incomplete file.");
                    return;
                }
                Notice(this,"Report saved","The preview was saved as a local text file.");
                Close();
            }
        },true);
        Shown+=delegate{back.Focus();};
    }
}
