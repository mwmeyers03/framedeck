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
    internal static readonly DiagnosticTable Inventory=new DiagnosticTable("Inventory","61A740A638FCFD0E3DF6EEFACDB7C55BBBC8CE105929D791B97834F493AED30E");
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
    internal enum OpticalStep { Unknown, Requested, Process, Surface, Failed, Exited }
    internal readonly OpticalStep Step;
    internal bool Exited{get{return Step==OpticalStep.Exited;}}
    internal const int HelperVersion=1;
    // Evidence is historical. No step grants permission to launch or establishes capture.
    static OpticalStep ReadHelper(string[] events,int renderer,int focus,int version){
        if(version!=HelperVersion||focus<=renderer)return OpticalStep.Unknown;
        int request=Array.IndexOf(events,"Helper requested");
        int process=Array.IndexOf(events,"Helper process present");
        int surface=Array.IndexOf(events,"Scaling window observed");
        int error=Array.IndexOf(events,"Helper start failed");
        int exit=Array.IndexOf(events,"Helper exited during startup");
        if(exit>=0)return request>focus&&exit>request?OpticalStep.Exited:OpticalStep.Unknown;
        if(error>=0&&(request<=focus||error<=request))return OpticalStep.Unknown;
        if(process>=0&&process<=focus||surface>=0&&(process<=focus||surface<=process))return OpticalStep.Unknown;
        switch(DiagnosticRules.Helper.Resolve(request>focus,process>focus,surface>focus,error>focus,true)){
            case "REQUEST":return OpticalStep.Requested;
            case "PROCESS":return OpticalStep.Process;
            case "SURFACE":return OpticalStep.Surface;
            case "FAILED":return OpticalStep.Failed;
            default:return OpticalStep.Unknown;
        }
    }
    internal string Helper{get{
        switch(Step){
            case OpticalStep.Requested:return "REQUEST";
            case OpticalStep.Process:return "PROCESS";
            case OpticalStep.Surface:return "SURFACE";
            case OpticalStep.Failed:return "FAILED";
            default:return "UNKNOWN";
        }
    }}
    internal string OpticalNext{get{
        if(Mismatch!=null)return Mismatch.Next;
        if(Uncertain)return "Check the running executable in Game setup and reopen Output check. Launch observation is uncertain.";
        switch(Step){
            case OpticalStep.Exited:return "Check the startup message before opening Lossless Scaling again.";
            case OpticalStep.Failed:return "Check the helper startup error before retrying.";
            case OpticalStep.Requested:return "Check the tray for Lossless Scaling. A start request cannot confirm capture.";
            case OpticalStep.Process:return "Check Auto Scale for this executable. A running helper cannot confirm capture.";
            case OpticalStep.Surface:return "Compare both overlay counters during motion with one generator enabled. A window cannot verify generated FPS.";
            default:return null;
        }
    }}
    internal readonly string Launch;
    internal readonly bool Uncertain;
    internal readonly LaunchMismatch Mismatch;
    internal LaunchEvidence(string[] events,bool bound,int helperVersion=HelperVersion){
        Mismatch=LaunchMismatch.Find(events);
        int sent=Array.IndexOf(events,"Store dispatch");
        int returned=Array.IndexOf(events,"Store returned");
        int renderer=Array.IndexOf(events,"Renderer detected");
        bool failed=Mismatch!=null||Array.IndexOf(events,"Observation unavailable")>=0||
            Array.IndexOf(events,"Process observation unavailable")>=0||
            Array.IndexOf(events,"Process ended or changed")>=0;
        bool dispatched=sent>=0&&returned>sent;
        bool attached=bound&&dispatched&&renderer>returned&&!failed;
        Uncertain=failed||(renderer>=0&&!attached);
        int window=Array.IndexOf(events,"Game window detected");
        int focus=Array.IndexOf(events,"Game in foreground");
        Launch=DiagnosticRules.Launch.Resolve(dispatched,attached,window>renderer&&attached,
            focus>renderer&&attached,Uncertain);
        Step=attached?ReadHelper(events,renderer,focus,helperVersion):OpticalStep.Unknown;
    }
    internal string Stage {
        get {
            if(Mismatch!=null)return Mismatch.Reason;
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
            switch(Step){
                case OpticalStep.Failed:return "A startup error followed the helper request. An exit was not confirmed.";
                case OpticalStep.Surface:return "A scaling window was seen. Capture and generated FPS remain unknown.";
                case OpticalStep.Process:return "The helper was present. It may already have been running. Capture is unknown.";
                case OpticalStep.Requested:return "The helper was requested. Startup and capture are unconfirmed.";
                default:return "";
            }
        }
    }
    internal string HelperStatus {
        get {
            if(Exited)return "exit observed during startup";
            switch(Step){
                case OpticalStep.Failed:return "startup error after request";
                case OpticalStep.Requested:return "start requested";
                case OpticalStep.Process:return "process observed";
                case OpticalStep.Surface:return "scaling window observed";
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
        bool? sameWindow=null,bool manual=false,bool? playing=null,bool settingsConflict=false,EnhancementEvidence? paths=null,SourceDispute dispute=SourceDispute.None,OutputSample reviewed=null){
        bool disputed=dispute!=SourceDispute.None&&!duplicate&&!incomplete&&!cached;
            bool evidence=!disputed&&timing=="CURRENT"&&!duplicate&&!incomplete&&!cached&&!hold;
        // Share only the fixed numeric fields of the exact reviewed Encore sample.
        // No raw timing, filenames, identifiers, user text or inferred frame counts.
        var ci=System.Globalization.CultureInfo.InvariantCulture;
        if(reviewed!=null){
            var now=DateTime.UtcNow;
            evidence=evidence&&!pending&&saved&&!conflict&&!settingsConflict&&selected==Selection.Enhancement&&
                reviewed.ValidReadings&&reviewed.End<=now&&!reviewed.Expired(now);
            if(!evidence&&timing=="CURRENT")timing="UNKNOWN";
            sameWindow=reviewed.SameWindow;
        }
        bool show=evidence&&reviewed!=null;
        bool? proof=evidence?(bool?)true:null;
        string id=DiagnosticRules.Identity.Resolve(proof,duplicate,proof,proof,proof);
        string install=id=="AMBIGUOUS"?"conflicting records":cached?"cached listing only":
            incomplete?"scan incomplete":id=="IDENTIFIED"?"matched for this check":"not verified";
        string setup=conflict?"possible generator overlap":hold?"on hold":pending?"waiting for checks":saved?"saved":"needs review";
        string path=selected==Selection.External?
        paths.HasValue&&paths.Value.Optical==EnhancementSignal.Saved?
        "external optical-flow fallback (rule linked, in-game FG unverified)":"external optical-flow fallback (profile only)":
            selected==Selection.Native?"native NVIDIA DLSS FG requested":
            selected==Selection.Fallback?"optical-flow fallback requested":
            selected==Selection.InGame?"in-game option":selected==Selection.Enhancement?"enhancement profile":"unknown";
        string observation=launch==null?"unknown":launch.Stage;
        string helper=launch==null?"unknown":launch.HelperStatus;
        string state=disputed?"conflicting readings":evidence?"matched sample at preview":timing=="EXPIRED"?"expired":
            timing=="UNMATCHED"?"sample replaced":"no verified sample";
        string next=duplicate?"Resolve duplicate records and rescan.":cached||incomplete?"Check library access and refresh.":
            conflict?"Check both settings. Use one generator.":
            hold?"Review the hold before changing setup.":pending?"Wait for checks to finish.":!saved?"Review game setup.":
            launch!=null&&launch.Mismatch!=null?launch.Mismatch.Next:
            launch!=null&&launch.Exited?"Review why the scaling helper exited.":
            launch!=null&&launch.Helper=="FAILED"?"Check the helper startup error.":
            launch!=null&&(selected==Selection.External||selected==Selection.Fallback)&&launch.OpticalNext!=null?launch.OpticalNext:
            timing=="EXPIRED"||timing=="UNMATCHED"?"Reopen the check for fresh timing.":
            evidence&&sameWindow!=true?"Play in focus for 40 s. Reopen this check.":
            show?reviewed.NextCheck:evidence?"Compare matched game and output counters.":"Check in-game output with one generator.";
            if(disputed)next=SessionSource.Explain(dispute);
        string advice=MeasurementEvidence.EditAdvice(manual,playing,proof,conflict||settingsConflict,false);
        bool labels=paths.HasValue&&paths.Value.HasDetails&&!duplicate&&!incomplete&&!cached&&!hold&&!pending;
        Text=Align(new[]{
            "FrameDeck diagnostic snapshot v3",
            "Install match    "+install,
            "Setup    "+setup,
            advice==null?null:"Editing    "+advice,
            "Selected route    "+(saved&&!pending&&!duplicate&&!incomplete&&!cached&&!hold?path:"unknown"),
            labels?"NVIDIA DLSS FG    "+paths.Value.NativeLabel:null,
            labels?"Optical flow (LSFG)    "+paths.Value.OpticalLabel:null,
            "Last launch    "+observation,
            "Scaling helper    "+helper,
            "Timing    "+state,
            evidence?"Rates    "+MeasurementEvidence.Windows(sameWindow):null,
            show?"Source    Encore software timing at preview":null,
            show?"Rendered average    "+reviewed.Base.ToString("F1",ci)+" FPS":null,
            show?"Presentation median    "+reviewed.Presented.ToString("F1",ci)+" FPS":null,
            show?"Rendered P99    "+reviewed.Tail.ToString("F1",ci)+" ms":null,
            show?"Intervals >= 50 ms    "+reviewed.Hitches.ToString(ci):null,
            show?"Software batches    "+reviewed.Batches.ToString(ci):null,
            show?"Display output    unknown":null,
            "Generated FPS    unknown ("+MeasurementEvidence.MissingCounter()+")",
            "Input latency    unknown ("+MeasurementEvidence.MissingLatency()+")",
            "Next    "+next
        });
    }
    internal CheckReport(SessionComparison pair){
        if(pair==null||!pair.Current)throw new InvalidOperationException("Session comparison expired.");
        var lines=new System.Collections.Generic.List<string>{
            "FrameDeck · Session comparison",pair.Context,
            "Baseline · "+pair.Baseline,"Selected · "+pair.Selected,"",
            "Metric            Baseline     Selected     Change"
        };
        foreach(var m in pair.Metrics)
            lines.Add(m.Name.PadRight(18)+m.Before.PadRight(13)+m.After.PadRight(13)+m.Delta);
        lines.Add("");lines.Add(pair.Next);lines.Add(pair.Limits.Replace("\n","\r\n"));
        Text=String.Join("\r\n",lines.ToArray());
    }
    internal CheckReport(PerformanceRun run,DateTime now){
        var ci=System.Globalization.CultureInfo.InvariantCulture;
        var quality=run==null?SessionQuality.Invalid:run.Quality(now);
        bool valid=quality!=SessionQuality.Invalid;
        bool usable=quality==SessionQuality.Ready;
        string stage=!valid?"invalid or future sample":quality==SessionQuality.Conflict?(run.Counter?"conflicting counters":"conflicting timing sources"):
            quality==SessionQuality.Changed?"setup changed or readings disagreed":!usable?"short observation":"session summary ready";
        var lines=new System.Collections.Generic.List<string>();
        lines.Add("FrameDeck session snapshot v1");
        lines.Add("Evidence    "+stage);
        if(valid){
            lines.Add("Source    "+run.Source.Label);
            lines.Add("Coverage    "+run.Count.ToString(ci)+" samples over "+Math.Floor((run.Last-run.First).TotalSeconds).ToString(ci)+" s");
        }
        if(usable){
            lines.Add("Mean game rate    "+run.Base.ToString("F1",ci)+" FPS");
            lines.Add((run.Counter?"Mean renderer rate    ":"Mean of presentation medians    ")+run.Output.ToString("F1",ci)+" FPS");
            if(!run.Counter)lines.Add("Mean window P99    "+run.Tail.ToString("F1",ci)+" ms");
            if(!run.Counter)lines.Add("Windows    "+run.Windows.History);
        }
        lines.Add("Generated FPS, display output and latency    unknown");
        lines.Add("Generation    "+MeasurementEvidence.MissingCounter());
        lines.Add("Latency    "+MeasurementEvidence.MissingLatency());
        lines.Add("Next    "+(!valid?"Check the clock and collect new samples.":
            quality==SessionQuality.Conflict?run.ConflictAdvice:quality==SessionQuality.Changed?"Repeat with one unchanged setup.":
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
    readonly Func<bool> verify;
    readonly System.Windows.Controls.Button save;
    bool expired;
    internal bool Recheck(){
        if(expired)return false;
        if(verify==null||verify())return true;
        expired=true;save.IsEnabled=false;
        Body.Children.Clear();
        Add(Card("Session changed"),TextLine("Go back and open Export again to preview the latest reading."));
        Viewport.ScrollToTop();
        return false;
    }
    internal ReportPreview(CheckReport report,Func<bool> current=null,bool watchSession=false):base("Report preview","Local text file  /  No upload",610,570){
        if(watchSession&&current==null)throw new ArgumentNullException("current");
        verify=watchSession?current:null;
        var card=Card("Exactly what will be saved");
        var body=Add(card,TextLine(report.Text,14,Bright));
        body.FontFamily=new System.Windows.Media.FontFamily("Consolas");
        body.LineHeight=21;
        Space(card,12);
        Add(card,TextLine("Snapshot only. No title, paths, IDs, timestamps or raw logs. Choose a new file on a local drive.",13,Muted));
        var back=ActionButton(Footer,"Back",Close);
        save=ActionButton(Footer,"Save text…",delegate{
            if(!Recheck())return;
            if(!watchSession&&current!=null&&!current()){Close();return;}
            using(var picker=new Forms.SaveFileDialog{Title="Save a new local report",FileName="FrameDeck-report.txt",
                Filter="Text file (*.txt)|*.txt",DefaultExt="txt",RestoreDirectory=true,
                AddExtension=true,OverwritePrompt=false,DereferenceLinks=false}){
                if(picker.ShowDialog(this)!=Forms.DialogResult.OK)return;
                if(!Recheck())return;
                if(!watchSession&&current!=null&&!current()){Close();return;}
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
        if(watchSession){
            var clock=new Forms.Timer{Interval=750};
            clock.Tick+=delegate{if(!Recheck())clock.Stop();};
            Shown+=delegate{if(Recheck())clock.Start();};
            Disposed+=delegate{clock.Dispose();};
        }
    }
}
