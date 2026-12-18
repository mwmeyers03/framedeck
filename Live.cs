using System;
using System.IO;
using System.Diagnostics;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Drawing;
using System.Windows.Forms;

[DataContract] sealed class Live {
    [DataContract] public sealed class Feature {
        [DataMember] public string dll {get;set;}
        [DataMember] public string state {get;set;}
        [DataMember] public string mode {get;set;}
        [DataMember] public string preset {get;set;}
        [DataMember] public string reason {get;set;}
        [DataMember] public int? multiplier {get;set;}
        [DataMember] public int[] render {get;set;}
        [DataMember] public int[] output {get;set;}
    }
    [DataContract] public sealed class Owner {
        [DataMember] public string executable {get;set;}
        [DataMember] public int id {get;set;}
        [DataMember] public string startedAt {get;set;}
    }
    [DataMember] public string state {get;set;}
    [DataMember] public string api {get;set;}
    [DataContract] public sealed class Card {
        [DataMember] public string driver {get;set;}
        [DataMember] public string architecture {get;set;}
    }
    [DataMember] public Card gpu {get;set;}
    public DateTime Stamp {get{return stamp;}}
    DateTime stamp;
    [DataMember] public Owner process {get;set;}
    [DataMember] public Feature superResolution {get;set;}
    [DataMember] public Feature frameGeneration {get;set;}
    [DataMember] public Feature neuralRendering {get;set;}
    [DataMember] public Feature smoothMotion {get;set;}
    public static Live Read(Game game){
        string path=game.At(@"rtx-encore-logs\rtx-encore-status.json");
        if(!File.Exists(path))return null;
        Game.CheckPath(Path.GetDirectoryName(path));
        if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException("Linked status file.");
        using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
            if(stream.Length>131072)throw new IOException("Unexpected status file.");
            var session=(Live)new DataContractJsonSerializer(typeof(Live)).ReadObject(stream);
            if(session==null||session.process==null||!string.Equals(session.process.executable,Path.GetFileName(game.Exe),StringComparison.OrdinalIgnoreCase))return null;
            session.stamp=File.GetLastWriteTimeUtc(path);
            return session;
        }
    }
    // Encore updates status on state changes. Stable gameplay can leave the snapshot unchanged.
    internal static bool Fresh(DateTime now,DateTime start,DateTime status,DateTime timing){
        return status>=start.AddSeconds(-1)&&status<=now.AddSeconds(2)&&
            ((now-status).TotalSeconds<=9||timing>=start&&Math.Abs((now-timing).TotalSeconds)<=6);
    }
    public bool Running(Game g){
        if(process==null||state!="running")return false;
        try{
            using(var p=Process.GetProcessById(process.id)){
                if(!string.Equals(p.MainModule.FileName,g.Exe,StringComparison.OrdinalIgnoreCase))return false;
                return Fresh(DateTime.UtcNow,p.StartTime.ToUniversalTime(),stamp,
                    File.GetLastWriteTimeUtc(g.At(@"rtx-encore-logs\rtx-encore_perf.csv")));
            }
        }catch{return false;}
    }
    static string SizeText(int[] dims){return dims==null||dims.Length!=2?"—":dims[0]+" × "+dims[1];}
    public string Resolution(){
        if(superResolution==null)return "Waiting for upscaling data";
        return "Render input   "+SizeText(superResolution.render)+"      →      Display output   "+SizeText(superResolution.output);
    }
    public string Generation(){
        var fg=frameGeneration;
        if(fg==null)return "Waiting for frame generation data";
        return "Frame generation   /   "+fg.mode+"   /   "+fg.state+(fg.multiplier.HasValue?"   /   "+fg.multiplier.Value+"×":"");
    }
    public string Guidance(Game game){
        if(smoothMotion!=null&&smoothMotion.state=="active")return "Turn Smooth Motion off before using Dynamic FG.";
        if(frameGeneration!=null&&frameGeneration.state=="off")return "FG is off in this sample. Check the game's DLSS Frame Generation setting during gameplay.";
        if(superResolution!=null&&superResolution.output!=null&&superResolution.output.Length==2){
            int[] output=superResolution.output,render=superResolution.render;
            if(output[1]<=900)return "The game is outputting "+output[1]+"p. Check the game's display resolution and selected monitor.";
            if(render!=null&&render.Length==2&&render[1]<output[1])return "DLSS is upscaling from "+render[1]+"p. Your output is "+output[1]+"p.";
        }
        return "The display target is a goal. Check the game's overlay for actual output.";
    }
    public string Neural(Game g){
        string status=!Running(g)||neuralRendering==null?"check next launch":neuralRendering.state;
        if(status=="active")return "Neural Rendering   /   active";
        bool present=File.Exists(g.At("nvngx_dlssnr.dll"));
        if(present&&status=="unavailable")status=neuralRendering.reason=="nr-dll-missing"?"restart to load":"unavailable, "+neuralRendering.reason;
        return "Neural Rendering   /   "+(present?"file present, "+status:"optional file absent")+"   •   Independent of FG";
    }
}

class EncoreReport:Form {
    Timer timer=new Timer{Interval=3000};
    Label TextRow(int y,int h,float size,Color color,bool bold=false){
        var label=new Label{Left=26,Top=y,Height=h,Width=700,AutoEllipsis=true,UseMnemonic=false,ForeColor=color,
            Font=new Font("Segoe UI",size,bold?FontStyle.Bold:FontStyle.Regular)};
        Controls.Add(label);return label;
    }
    Button Action(string text,int left,int width,Color tint,Color ink,EventHandler click){
        var b=new Button{Text=text,Left=left,Top=615,Width=width,Height=41,FlatStyle=FlatStyle.Flat,ForeColor=ink,BackColor=tint,Cursor=Cursors.Hand};
        b.FlatAppearance.BorderSize=0;b.Click+=click;Controls.Add(b);return b;
    }
    public EncoreReport(Game game){
        Text="FrameDeck   /   Session & image quality";ClientSize=new Size(756,675);
        StartPosition=FormStartPosition.CenterParent;BackColor=Color.FromArgb(16,21,29);ForeColor=Color.White;
        Font=new Font("Segoe UI",11);FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;AutoScroll=true;
        var mint=Color.FromArgb(140,246,192);var dim=Color.FromArgb(191,207,225);var gold=Color.FromArgb(255,209,134);
        var panel=Color.FromArgb(30,42,55);
        var tag=TextRow(18,25,10,mint,true);
        TextRow(45,42,18,Color.White,true).Text=game.Name;
        var resolution=TextRow(93,33,13,Color.White,true);
        var fg=TextRow(128,26,11,mint,true);
        var hint=TextRow(159,42,10,dim);
        var result=TextRow(205,90,10,dim);
        var nr=TextRow(303,25,11,mint,true);
        TextRow(332,43,10,dim).Text="Play normally. Auto NR tests both settings, checks the live result and saves the better fit for your refresh rate. You can override it after the test.";
        var progress=TextRow(383,43,10,gold,true);
        var outcome=TextRow(431,103,10,Color.White);
        var keys=TextRow(544,28,10,mint,true);
        TextRow(575,34,9,dim).Text="Estimates use frame logs. Image quality, actual display FPS and input latency are unmeasured.";
        var comparison=game.Comparison;
        Action("Minimize to tray",25,207,mint,BackColor,delegate{DialogResult=DialogResult.Ignore;});
        Action("Retest NR",244,135,panel,Color.White,delegate{
            try{comparison.Reset();progress.Text=comparison.Progress;outcome.Text=comparison.Result;}
            catch(Exception ex){progress.Text=ex.Message;}
        });
        Action("Back to library",547,183,panel,Color.White,delegate{DialogResult=DialogResult.Cancel;});
        KeyPreview=true;
        KeyDown+=delegate(object o,KeyEventArgs e){if(e.KeyCode==Keys.Escape)DialogResult=DialogResult.Cancel;};
        Resize+=delegate{if(WindowState==FormWindowState.Minimized)DialogResult=DialogResult.Ignore;};
        DateTime read=DateTime.MinValue;
        EventHandler refresh=delegate{
            try{
                var s=Live.Read(game);
                bool live=s!=null&&s.Running(game);
                string requested=Neural.Setting(Neural.Settings(game),"dlssSrPreset","game").ToUpperInvariant();
                string actual=live&&s.superResolution!=null?s.superResolution.preset:null;
                tag.Text=(s==null?"NO SESSION":live?"LIVE":"LAST SAMPLE")+"     /     SR requested "+requested+"     /     "+(string.IsNullOrEmpty(actual)?"Model unconfirmed":"Reported "+actual.ToUpperInvariant());
                resolution.Text=s==null?"Waiting for a game session":s.Resolution();
                fg.Text=live?s.Generation():Encore.Mode(game)+"   /   Waiting for live gameplay";
                hint.Text=live?s.Guidance(game):"Use DX12 offline with DLSS Frame Generation on. The overlay can stay hidden.";
                nr.Text=(s??new Live()).Neural(game);
                progress.Text=Neural.Enrolled&&AutoNR.Enabled?comparison.Progress:"Enable Auto NR in the library to compare.";
                outcome.Text=comparison.Result==""?"No matched performance samples yet. Leave FrameDeck open or minimized to the tray.":comparison.Result;
                keys.Text=Neural.Shortcuts(game,false);
                if(read==DateTime.MinValue||live&&DateTime.UtcNow-read>TimeSpan.FromSeconds(9)){
                    result.Text=live?Encore.Analyze(game):Compare.History(game);read=DateTime.UtcNow;
                }
            }catch(Exception ex){tag.Text="WAITING FOR A COMPLETE SAMPLE";result.Text=ex.Message;}
        };
        Action("Refresh",391,144,panel,Color.White,delegate{read=DateTime.MinValue;refresh(null,EventArgs.Empty);});
        timer.Tick+=refresh;FormClosed+=delegate{timer.Dispose();};
        refresh(null,EventArgs.Empty);timer.Start();
    }
}
