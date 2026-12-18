using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

static class GameArtTests {
    static void Check(bool ok,string what){if(!ok)throw new Exception("Library art: "+what);}
    static void Picture(string file,int width,int height){
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        var pixels=new byte[width*height*3];pixels[0]=188;
        var image=BitmapSource.Create(width,height,96,96,PixelFormats.Bgr24,null,pixels,width*3);
        BitmapEncoder encoder=file.EndsWith(".jpg")?(BitmapEncoder)new JpegBitmapEncoder():new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using(var output=File.Create(file))encoder.Save(output);
    }
    static Game Title(string root,string store,string id){
        var entry=new LauncherEntry{Store=store,Root=root,Id=id};
        return new Game{Root=root,AppId="4000000001",Install=new SteamInstall{Root=root,Launcher=entry}};
    }
    static void AsyncReader(Game game,string[] drives){
        int count=0;
        var loop=new DispatcherFrame();
        Action<ImageSource> ready=image=>{
            Check(image!=null&&image.IsFrozen,"worker returned a frozen image");
            if(++count==2)loop.Continue=false;
        };
        Check(GameArt.Read(game,false,ready)==null,"unconfigured reader stays idle");
        GameArt.Configure(drives,()=>{throw new Exception("Unexpected disk stop");});
        Check(GameArt.Read(game,false,ready)==null&&GameArt.Read(game,false,ready)==null,"cache misses never block");
        var deadline=new DispatcherTimer{Interval=TimeSpan.FromSeconds(5)};
        deadline.Tick+=delegate{loop.Continue=false;};
        try{deadline.Start();Dispatcher.PushFrame(loop);}
        finally{deadline.Stop();}
        Check(count==2&&GameArt.Read(game,false)!=null,"coalesced read reaches both subscribers and populates cache");
        GameArt.Stop();
        Check(GameArt.Read(game,false)==null,"stopped queue cannot reuse an earlier scan");
    }
    static void IconFallback(GameArt.Sources art,string temp){
        string folder=Path.Combine(temp,"Standalone");
        Directory.CreateDirectory(folder);
        var game=Title(folder,"RecompLauncher","example");
        game.Dir=folder;
        game.Exe=Path.Combine(folder,"SpaceRace.exe");
        game.Install.Id=game.Info.Id=game.AppId;
        game.Info.Type="Game";
        Check(!art.IconTarget(game,game.Exe),"unverified executable");
        game.Info.LaunchFiles.Add("SpaceRace.exe");
        Check(art.IconTarget(game,game.Exe),"one identified renderer");
        game.Blocked=true;Check(!art.IconTarget(game,game.Exe),"blocked executable");game.Blocked=false;
        game.Info.Protected=true;Check(!art.IconTarget(game,game.Exe),"protected executable");game.Info.Protected=false;
        game.Exe=Path.Combine(folder,"Launcher.exe");game.Info.LaunchFiles[0]="Launcher.exe";
        Check(!art.IconTarget(game,game.Exe),"launcher icon rejected");
        game.Exe=Path.Combine(temp,"SpaceRace.exe");game.Info.LaunchFiles[0]="SpaceRace.exe";
        Check(!art.IconTarget(game,game.Exe),"renderer outside title");
        game.Exe=Path.Combine(folder,"SpaceRace.exe");
        File.WriteAllBytes(game.Exe,new byte[256]);
        Check(art.Load(game,false)==null,"invalid PE cannot supply an icon");
        // Use only a temporary copy of this synthetic test program. The build
        // toolchain may omit its default icon, in which case fallback is correct.
        File.Copy(typeof(GameArtTests).Assembly.Location,game.Exe,true);
        var icon=art.Load(game,false);
        Check(icon==null||icon.IsFrozen&&icon.PixelWidth>0,"icon pixels detached from native handle");
        File.Delete(game.Exe);
        Picture(Path.Combine(folder,"icon.png"),64,64);
        Check(art.Load(game,true)==null&&art.Load(game,false).PixelWidth==64,"small icons stay off banners");
    }
    internal static void Run(){
        string temp=Path.Combine(Path.GetTempPath(),"art-"+Guid.NewGuid().ToString("N").Substring(0,10));
        try{
            string root=Path.Combine(temp,"Game"),cache=Path.Combine(temp,"MockCache");
            Directory.CreateDirectory(root);
            var drives=new[]{Path.GetPathRoot(root)};
            var art=new GameArt.Sources(drives,cache);
            var game=Title(root,"RecompLauncher","test-title");
            Picture(Path.Combine(cache,@"covers\test-title.png"),88,120);
            Picture(Path.Combine(root,@"Assets\banner.png"),720,360);
            var thumb=art.Load(game,false);
            Check(thumb!=null&&thumb.IsFrozen&&thumb.PixelWidth==88,"recomp ID cover");
            Check(art.Load(game,true).PixelWidth==720,"prefer a banner over a narrow poster");
            Check(new GameArt.Sources(new string[0],cache).Load(game,false)==null,"excluded drive");
            game.Deferred=true;Check(art.Load(game,false)==null,"deferred install");game.Deferred=false;
            game.RecompListing=true;Check(art.Load(game,false)==null,"shared listing");game.RecompListing=false;
            string key=GameArt.Sources.CacheKey("https://example.com/game.jpg");
            Picture(Path.Combine(cache,@"cache\img",key),100,128);
            File.WriteAllText(Path.Combine(cache,@"cache\pc-catalog.json"),"{\"apps\":[{\"id\":\"cached-title\",\"cover\":\"https://example.com/game.jpg\"}]}");
            Check(new GameArt.Sources(drives,cache).Load(Title(root,"RecompLauncher","cached-title"),false).PixelWidth==100,"hashed cache cover");
            game.Launcher.Id=@"..\outside";
            Picture(Path.Combine(cache,"outside.png"),90,100);
            Check(art.Load(game,false).PixelWidth==144,"recomp ID cannot escape cache");
            game.Launcher.Id="test-title";
            Picture(Path.Combine(root,@"art\special.png"),650,312);
            File.WriteAllText(Path.Combine(root,"recomplauncher.json"),"{\"cover\":\"../unrelated.png\",\"banner\":\"art/special.png\"}");
            Check(art.Load(game,true).PixelWidth==650,"local RecompLauncher banner hint");
            Check(!GameArt.Sources.SafePart("..")&&!GameArt.Sources.SafePart("CON.png")&&
                !GameArt.Sources.SafePart("file:img.png")&&!GameArt.Sources.SafePart(@"a\b"),"device, stream and separator rejection");
            var steam=new Game{Root=root,AppId="23",SteamBase=temp};
            string folder=Path.Combine(temp,@"appcache\librarycache");
            Picture(Path.Combine(folder,@"23\"+new string('a',40)+@"\library_600x900.jpg"),400,600);
            Picture(Path.Combine(folder,"23_library_hero.jpg"),640,320);
            var cover=art.Load(steam,false);
            Check(cover.PixelWidth==144&&cover.PixelHeight==216,"bounded hash directory cover");
            Check(art.Load(steam,true).PixelWidth==640,"flat Steam banner");
            var xbox=Title(root,"Xbox","Example");
            var config=Path.Combine(root,"MicrosoftGame.config");
            Picture(Path.Combine(root,@"Media\tile.png"),80,80);
            File.WriteAllText(config,"<Game><ShellVisuals Square150x150Logo='Media/tile.png'/></Game>");
            Check(art.Load(xbox,false).PixelWidth==80,"Xbox local metadata");
            Picture(Path.Combine(temp,"outside.png"),70,70);
            File.WriteAllText(config,"<Game><ShellVisuals Square150x150Logo='../outside.png'/></Game>");
            Check(art.Load(xbox,false).PixelWidth==144,"Xbox metadata stays inside the game");
            File.WriteAllText(config,"<!DOCTYPE Game [<!ENTITY x 'bad'>]><Game>&x;</Game>");
            Check(art.Load(xbox,true).PixelWidth==720,"malformed metadata falls back to a local image");
            string broken=Path.Combine(temp,"Broken");
            Directory.CreateDirectory(broken);
            var local=Title(broken,"Epic","23");local.SteamBase=temp;
            File.WriteAllBytes(Path.Combine(broken,"cover.png"),new byte[128]);
            using(var tooLarge=File.Create(Path.Combine(broken,"poster.jpg")))tooLarge.SetLength(5000001);
            Picture(Path.Combine(broken,"icon.png"),40,300);
            Picture(Path.Combine(broken,"unrelated.jpg"),96,96);
            Check(art.Load(local,false)==null,"reject corrupt, oversized, extreme and unrelated images");
            Picture(Path.Combine(broken,"portrait.png"),66,99);
            Check(art.Load(local,false).PixelWidth==66,"nearby art for launcher games");
            local.Blocked=true;Check(art.Load(local,false)==null,"no protected folder search");
            local.Blocked=false;local.Incomplete=true;Check(art.Load(local,false)==null,"no partial folder search");
            IconFallback(art,temp);
            AsyncReader(steam,drives);
            art.Stopped=true;
            Check(art.Load(game,false)==null,"disk stop blocks additional work");
            Console.WriteLine("PASS local art, launcher metadata, drive scope, bounded thumbnails and async callbacks");
        }finally{
            GameArt.Stop();
            if(Directory.Exists(temp))Directory.Delete(temp,true);
        }
    }
}
