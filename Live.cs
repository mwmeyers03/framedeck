using System;
using System.IO;
using System.Diagnostics;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Drawing;
using System.Windows.Forms;

[DataContract] sealed class Live {
    [DataContract] public sealed class Feature {
        [DataMember] public string state {get;set;}
        [DataMember] public string mode {get;set;}
        [DataMember] public int? multiplier {get;set;}
        [DataMember] public int[] render {get;set;}
        [DataMember] public int[] output {get;set;}
    }
    [DataContract] public sealed class Owner {
        [DataMember] public string executable {get;set;}
        [DataMember] public int id {get;set;}
    }
    [DataMember] public string state {get;set;}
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
            if(session.process==null||!string.Equals(session.process.executable,Path.GetFileName(game.Exe),StringComparison.OrdinalIgnoreCase))return null;
            return session;
        }
    }
    public bool Running(Game g){
        if(process==null||state!="running")return false;
        try{using(var p=Process.GetProcessById(process.id))return string.Equals(p.MainModule.FileName,g.Exe,StringComparison.OrdinalIgnoreCase);}
        catch{return false;}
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
        string status=neuralRendering==null?"unknown":neuralRendering.state;
        if(status=="active")return "Neural Rendering   /   active";
        bool present=File.Exists(g.At("nvngx_dlssnr.dll"));
        return "Neural Rendering   /   "+(present?status=="unavailable"?"file present, restart to recheck":"file present, "+status:"optional file absent")+"   •   Independent of FG";
    }
}

class EncoreReport:Form {
    Timer timer=new Timer{Interval=3000};
    Label TextRow(int y,int h,float size,Color color,bool bold=false){
        var label=new Label{Left=26,Top=y,Height=h,Width=700,AutoEllipsis=true,UseMnemonic=false,ForeColor=color,
            Font=new Font("Segoe UI",size,bold?FontStyle.Bold:FontStyle.Regular)};
        Controls.Add(label);return label;
    }
    public EncoreReport(Game game){
        Text="FrameDeck   /   Encore session";ClientSize=new Size(756,562);
        StartPosition=FormStartPosition.CenterParent;BackColor=Color.FromArgb(16,21,29);ForeColor=Color.White;
        Font=new Font("Segoe UI",11);FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;AutoScroll=true;
        var mint=Color.FromArgb(140,246,192);var dim=Color.FromArgb(191,207,225);var gold=Color.FromArgb(255,209,134);
        var tag=TextRow(20,26,10,mint,true);
        TextRow(48,46,19,Color.White,true).Text=game.Name;
        var resolution=TextRow(104,34,14,Color.White,true);
        var fg=TextRow(146,30,12,mint,true);
        var hint=TextRow(185,52,11,dim);
        var nr=TextRow(242,49,10,dim);
        var result=TextRow(298,141,11,gold);
        TextRow(440,44,10,dim).Text="Output FPS is estimated from logged intervals and multipliers. Display scanout and input latency are unmeasured.";
        var button=new Button{Text="Refresh",Left=25,Top=498,Width=165,Height=40,FlatStyle=FlatStyle.Flat,ForeColor=BackColor,BackColor=mint};
        Controls.Add(button);
        EventHandler refresh=delegate{
            try{
                var s=Live.Read(game);
                tag.Text=s==null?"NO SESSION     /     "+Encore.Mode(game):(s.Running(game)?"LIVE":"LAST SESSION")+"     /     "+Encore.Mode(game);
                resolution.Text=s==null?"Waiting for a game session":s.Resolution();
                fg.Text=s==null?"Enable DLSS Frame Generation in the game.":s.Generation();
                hint.Text=s==null?"Use DX12 offline. Press Insert and confirm Dynamic under Frame rate.":s.Guidance(game);
                nr.Text=(s??new Live()).Neural(game);
                result.Text=Encore.Analyze(game);
            }catch(Exception ex){tag.Text="WAITING FOR A COMPLETE SAMPLE";result.Text=ex.Message;}
        };
        button.Click+=refresh;timer.Tick+=refresh;FormClosed+=delegate{timer.Dispose();};
        refresh(null,EventArgs.Empty);timer.Start();
    }
}
