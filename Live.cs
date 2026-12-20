using System;
using System.IO;
using System.Linq;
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
    static bool SameSize(int[] a,int[] b){return a==b||a!=null&&b!=null&&a.SequenceEqual(b);}
    static bool SameFeature(Feature a,Feature b){
        return a==b||a!=null&&b!=null&&a.dll==b.dll&&a.state==b.state&&a.mode==b.mode&&
            a.preset==b.preset&&a.reason==b.reason&&a.multiplier==b.multiplier&&
            SameSize(a.render,b.render)&&SameSize(a.output,b.output);
    }
    internal bool SameStatus(Live other){
        return other!=null&&process!=null&&other.process!=null&&stamp==other.stamp&&state==other.state&&api==other.api&&
            process.id==other.process.id&&process.startedAt==other.process.startedAt&&
            String.Equals(process.executable,other.process.executable,StringComparison.OrdinalIgnoreCase)&&
            (gpu==other.gpu||gpu!=null&&other.gpu!=null&&gpu.driver==other.gpu.driver&&gpu.architecture==other.gpu.architecture)&&
            SameFeature(superResolution,other.superResolution)&&SameFeature(frameGeneration,other.frameGeneration)&&
            SameFeature(neuralRendering,other.neuralRendering)&&SameFeature(smoothMotion,other.smoothMotion);
    }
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
    internal string GenerationLabel(){
        var fg=frameGeneration;
        if(fg==null)return "Waiting for data";
        if(fg.state=="active")return (fg.mode=="dynamic"?"Dynamic":"Active")+
            (fg.multiplier.HasValue&&fg.multiplier>=1&&fg.multiplier<=6?"  ·  "+fg.multiplier+"×":"");
        if(OffWindow.ReportedOff(this))return "Off in sample";
        return fg.state=="unavailable"?"Unavailable":"Unverified";
    }
    public string Guidance(Game game){
        if(smoothMotion!=null&&smoothMotion.state=="active")return "Turn Smooth Motion off before using Dynamic FG.";
        if(OffWindow.ReportedOff(this))return "Encore reports FG off in this sample. Check the overlay during gameplay.";
        if(frameGeneration!=null&&frameGeneration.state!="active")return "Frame generation is unconfirmed. Check Session report after focused play.";
        if(frameGeneration!=null&&frameGeneration.multiplier==1)
            return "This sample is at 1×. A single reading can’t establish whether FG is off. Check Session report after focused play.";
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
