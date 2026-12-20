using System;
using System.IO;
using Probe=RendererFG.StockProbe;

static class LichiiStockTests {
    const string Root=@"C:\Fixture\Lichii4x",Exe=@"C:\Fixture\Stock\lichii.exe";
    static void Check(bool ok,string name){
        if(!ok)throw new Exception("Lichii stock probe: "+name);
    }
    static Probe Sample(Action<Probe.Stamp> change){
        return Probe.Read(Exe,Root,path=>{
            Check(path==Exe,"only the supplied path");
            var stamp=new Probe.Stamp{
                Product="Lichii",Description="Lichii",Company="Lichii Emulator Project",
                Original="lichii.exe",Internal="lichii.exe",FileTag="build-715",ProductTag="build-715",
                FileNumber=new Version(715,0,0,0),ProductNumber=new Version(715,0,0,0)
            };
            change(stamp);
            return stamp;
        });
    }
    internal static void Run(){
        int calls=0;
        foreach(string path in new[]{null,""," ",@"\\server\stock\lichii.exe",@"C:\Fixture\..\lichii.exe",
            Root+@"\editions\1234\lichii.exe",Root+@".recovery\lichii.exe",@"C:\Fixture\lichii-updater.exe"}){
            var skipped=Probe.Read(path,Root,p=>{calls++;return null;});
            Check(skipped.Number==0&&!skipped.Portable&&calls==0,"invalid or managed target skipped");
        }
        var stock=Sample(delegate{});
        Check(stock.Number==715&&!stock.Portable&&stock.Describe(715).Contains("share build 715")&&
            stock.Describe(714).Contains("newer")&&!stock.Describe(716).Contains("newer")&&
            !stock.Describe(0).Contains("newer"),"match, update, older and unknown comparisons");
        var portable=Sample(v=>v.Portable=true);
        Check(portable.Portable&&portable.Describe(715).Contains("user folder")&&
            Sample(v=>v.Custom=true).Describe(715).Contains("roaming override"),"library overrides");
        foreach(var edit in new Action<Probe.Stamp>[]{
            v=>v.FileTag="build-715-fd4x",v=>v.ProductTag="build-716",v=>v.FileTag="build-0715",
            v=>v.FileTag=v.ProductTag="nightly",v=>v.FileTag=v.ProductTag="local build",
            v=>v.FileNumber=new Version(715,0,0,1),v=>v.ProductNumber=new Version(714,0,0,0),
            v=>v.Original="eden-cli.exe",v=>v.Company="",v=>v.Product="Other",v=>v.Internal=null,
            v=>v.Description="Lichii update installer"
        })Check(Sample(edit).Number==0,"reject contradictory version resources");
        var denied=Probe.Read(Exe,Root,p=>{throw new UnauthorizedAccessException();});
        Check(denied.Number==0&&denied.Describe(715).Contains("unavailable"),"inaccessible executable");
        bool stopped=false;
        try{Probe.Read(Exe,Root,p=>{throw new IOException("fixture",unchecked((int)0x8007045D));});}
        catch(IOException ex){stopped=Game.DiskFault(ex);}
        Check(stopped,"disk errors reach caller");
        Console.WriteLine("PASS Lichii stock version, managed paths, library overrides and disk failure propagation");
    }
}
