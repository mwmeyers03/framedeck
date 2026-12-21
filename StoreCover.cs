using System;
using System.IO;
using System.Net;
using System.ComponentModel;
using System.Windows.Controls;
using System.Windows.Automation;

// Public covers are requested individually by ID. Local art always works
// offline. No search service, library uploads, URLs from manifests or cookies.
static partial class GameArt {
    internal sealed partial class Sources {
        internal static string PublicUrl(Game g){
            uint number;
            if(g==null||g.Install==null||g.Install.Launcher!=null||g.Launcher!=null||g.Desktop||
               g.RecompListing||g.Incomplete||g.Deferred||g.Ambiguous||g.BrowseOnly||g.Info==null||
               g.AppId!=g.Info.Id||g.AppId!=g.Install.Id||g.Root==null||
               !String.Equals(g.Root,g.Install.Root,StringComparison.OrdinalIgnoreCase)||
               !UInt32.TryParse(g.AppId,out number)||number==0||number.ToString()!=g.AppId||
               (!String.Equals(g.Info.Type,"game",StringComparison.OrdinalIgnoreCase)&&!String.Equals(g.Info.Type,"demo",StringComparison.OrdinalIgnoreCase))||GamePlay.Route(g)==null)return null;
            return "https://shared.fastly.steamstatic.com/store_item_assets/steam/apps/"+g.AppId+"/library_600x900.jpg";
        }
        internal string PublicFile(Game g){
            if(PublicUrl(g)==null||!Allowed(g)||!Scoped(PicturesRoot))return null;
            return Path.Combine(PicturesRoot,"steam-"+g.AppId+".jpg");
        }
        internal static byte[] Download(string url){
            // Framework's legacy target otherwise negotiates TLS 1.0.
            // Require TLS 1.2 and normal Windows certificate checks.
            ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
            var request=(HttpWebRequest)WebRequest.Create(url);
            request.AllowAutoRedirect=false;request.UseDefaultCredentials=false;
            request.Timeout=8000;request.ReadWriteTimeout=5000;
            using(var response=(HttpWebResponse)request.GetResponse()){
                if(response.StatusCode!=HttpStatusCode.OK||response.ContentLength>5000000||
                    !String.Equals(response.ContentType,"image/jpeg",StringComparison.OrdinalIgnoreCase))
                    throw new IOException("No supported Steam cover.");
                using(var input=response.GetResponseStream())return ReadCover(input);
            }
        }
        internal static byte[] ReadCover(Stream input){
            using(var buffer=new MemoryStream()){
                var block=new byte[32768];int n;
                while((n=input.Read(block,0,block.Length))>0){
                    if(buffer.Length+n>5000000)throw new IOException("Cover exceeds 5 MB.");
                    buffer.Write(block,0,n);
                }
                var data=buffer.ToArray();
                if(data.Length<24||data[0]!=255||data[1]!=216||data[data.Length-2]!=255||data[data.Length-1]!=217)
                    throw new IOException("Incomplete cover.");
                return data;
            }
        }
        internal void Fetch(Game g,string url,string build,Func<string,byte[]> read){
            string path=PublicFile(g);
            Action verify=delegate{
                if(Stopped||path==null||PublicFile(g)!=path||url!=PublicUrl(g)||g.Install.Key!=build||HasPicture(g)||Game.Exists(path))
                    throw new IOException("Artwork or game changed. Refresh the game first.");
                g.Install.RequireCurrent(g);
            };
            verify();
            var data=read(url);
            verify();
            Game.CheckPath(Path.GetDirectoryName(PicturesRoot));
            Directory.CreateDirectory(PicturesRoot);Game.CheckPath(PicturesRoot);
            var temp=path+"."+Guid.NewGuid().ToString("N");
            try{
                using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    file.Write(data,0,data.Length);
                var image=Decode(temp,true);
                if(image==null||image.PixelWidth<240||image.PixelHeight*2!=image.PixelWidth*3)
                    throw new IOException("Unexpected cover dimensions.");
                verify();Game.CheckPath(PicturesRoot);
                File.Move(temp,path);
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }
        internal string CoverStamp(string path){
            if(!Check(path,false)||!SteamInstall.Regular(path)||new FileInfo(path).Length>5000000)
                throw new IOException("Cannot verify the downloaded cover.");
            return SettingsSweep.Identity(path)+"/"+RuntimeSet.Hash(path);
        }
        internal void Forget(Game game,string stamp){
            string path=PublicFile(game);
            if(path==null||stamp!=CoverStamp(path))
                throw new IOException("Cached artwork changed. Refresh before removing it.");
            File.Delete(path);
        }
    }
    internal static Sources Current {get{return batch==null?null:batch.Files;}}
}

partial class Deck {
    bool fetchingCover;
    void CoverOptions(StackPanel panel,Game g){
        var files=GameArt.Current;
        if(files==null)return;
        SetupRow(panel,"Launcher artwork","Look again for local artwork after the launcher updates. No network request.",
            "Refresh artwork",()=>{if(Selected==g&&!busy){GameArt.Invalidate(g);Section(SetupTab,false);}});
        var path=files.PublicFile(g);
        if(path==null)return;
        if(File.Exists(path)){
            SetupRow(panel,"Downloaded Steam cover","Return to local launcher artwork. Your game files stay unchanged.","Remove cover",()=>{
                if(Selected!=g||busy||files!=GameArt.Current)return;
                var stamp=files.CoverStamp(path);
                if(!Confirm(g,"Remove just this downloaded cover from FrameDeck?")||Selected!=g||busy||files!=GameArt.Current)return;
                files.Forget(g,stamp);GameArt.Invalidate(g);Section(SetupTab,false);
            });
            return;
        }
        if(files.HasPicture(g))return;
        var url=GameArt.Sources.PublicUrl(g);var build=g.Install.Key;
        SetupRow(panel,"Steam library cover","Request only Steam app "+g.AppId+" from Steam’s image server. Save a removable copy in FrameDeck.",
            fetchingCover?"Downloading…":"Get Steam cover",()=>{
                if(fetchingCover||Selected!=g||busy||diskStopped||files!=GameArt.Current)return;
                if(!Confirm(g,"Request this cover from Steam? Only app ID "+g.AppId+" is used. A local copy can be removed here."))return;
                if(fetchingCover||Selected!=g||busy||diskStopped||files!=GameArt.Current)return;
                fetchingCover=true;
                var task=new BackgroundWorker();
                task.DoWork+=delegate{files.Fetch(g,url,build,GameArt.Sources.Download);};
                task.RunWorkerCompleted+=delegate(object sender,RunWorkerCompletedEventArgs result){
                    task.Dispose();fetchingCover=false;
                    if(IsDisposed||files!=GameArt.Current)return;
                    if(result.Error!=null&&Game.DiskFault(result.Error)){HaltMonitoring();return;}
                    if(result.Error==null)GameArt.Invalidate(g);
                    if(!busy&&Selected==g&&section==SetupTab)Section(SetupTab,false);
                    Notify(result.Error==null?"Saved Steam cover for "+g.Name+".":"Cover unavailable for "+g.Name+". Retry later or choose a local image.");
                };
                task.RunWorkerAsync();Section(SetupTab,false);
            });
    }
}
