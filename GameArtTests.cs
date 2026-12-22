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
    static void ArtworkWaits() {
        long t=System.Diagnostics.Stopwatch.Frequency;
        Func<long,long,long,long,long,string> split=ScanRun.InitialArt.SplitWait;
        string work=split(3*t,t,2*t,6*t,7*t);
        Check(work.Contains("0 ms queued") && work.Contains("3000 ms finding") && work.Contains("1000 ms returning") &&
            work.Contains("lookup took longest"),"exclude work before Play callback");
        string queue=split(t,2*t,5*t,6*t,7*t);
        Check(queue.Contains("3000 ms queued") && queue.Contains("1000 ms after") && queue.Contains("for a worker"),"separate request delay and queue");
        string late=split(t,5*t,2*t,3*t,7*t);
        Check(late.Contains("0 ms queued") && late.Contains("0 ms finding") && late.Contains("2000 ms returning") && late.Contains("for the UI"),
            "coalesced late subscriber excludes earlier work");
        Check(!split(t,t,2*t,3*t,4*t).Contains("longest") && split(t,t,3*t,2*t,4*t)=="" &&
            split(t,5*t,2*t,3*t,4*t)=="" && split(t,t,0,0,2*t)=="" && split(t,t,t,2*t,t)=="","ties and incomplete timestamps");
        var page=new ScanRun.InitialArt(2,2*t,t);
        page.Observe(ScanRun.CoverState.Image,2*t);
        Check(!page.Describe().Contains("All first results"),"pending cannot claim completion");
        page.Observe(ScanRun.CoverState.Fallback,2*t);
        Check(page.Describe().Contains("All first results") && !page.Describe().Contains("ms queued"),"preloaded slots are not timed reads");
        var interrupted=new ScanRun.InitialArt(1,t,t);
        interrupted.Observe(ScanRun.CoverState.Retired,2*t);
        Check(interrupted.Describe().Contains("interrupted") && !interrupted.Describe().Contains("ms queued"),"retirement hides partial data");
        Console.WriteLine("PASS Initial art splits visible queue, lookup and UI waits, clips shared reads and excludes retired, cached and invalid samples");
    }
    static void VisiblePipeline(string library,string[] drives){
        var dir=Path.Combine(library,@"appcache\librarycache");
        Func<string,Game> tile=id=>new Game{AppId=id,SteamBase=library,Deferred=true};
        Game first=tile("910"),second=tile("911"),third=tile("912");
        Picture(Path.Combine(dir,@"910\library_600x900.jpg"),107,160);
        Picture(Path.Combine(dir,@"911\library_600x900.jpg"),117,170);
        Picture(Path.Combine(dir,@"912\library_600x900.jpg"),127,180);
        Action<DispatcherFrame> pump=frame=>{
            var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(5)};
            timer.Tick+=delegate{frame.Continue=false;};
            try{timer.Start();Dispatcher.PushFrame(frame);}finally{timer.Stop();}
        };
        foreach(bool prime in new[]{false,true}){
            GameArt.Configure(drives,delegate{throw new Exception("pipeline disk fault");});
            var frame=new DispatcherFrame();
            string applied="",read="";
            GameArt.OnLocalRead(g=>read+=g==first?"A":g==second?"B":"C");
            var a=new GameArt.CoverRequest((image,tried)=>{if(tried&&image!=null)applied+="A";});
            var b=new GameArt.CoverRequest((image,tried)=>{if(tried&&image!=null&&((BitmapSource)image).PixelWidth==117)applied+="B";});
            var c=new GameArt.CoverRequest((image,tried)=>{if(tried&&image!=null)applied+="C";frame.Continue=false;});
            GameArt.Read(first,false,null,true,false,a);
            GameArt.Read(third,false,null,true,false,c);
            GameArt.Read(second,false,null,true,false,b);
            if(prime)GameArt.PrimeVisible();
            Check(GameArt.WorkerFinished()&&read==(prime?"AB":"A")&&applied=="","one extra visible decode before dispatcher delivery");
            if(prime){
                GameArt.PrimeVisible();
                GameArt.Read(second,false,image=>applied+="S");
                Check(GameArt.WorkerFinished()&&read=="AB","one ahead, shared slot, no third decode");
            }
            pump(frame);
            Check(read=="ABC"&&applied==(prime?"ABSC":"ABC")&&b.Started>=a.Loaded&&c.Started>=b.Loaded,
                "serial worker, shared delivery and queue order");
            GameArt.Stop();
        }
        GameArt.Configure(drives,delegate{throw new Exception("stale pipeline disk fault");});
        var changed=new DispatcherFrame();
        int rejected=0,received=0;
        GameArt.Read(first,false);
        GameArt.Read(second,false,null,true,false,new GameArt.CoverRequest((image,tried)=>{if(!tried&&image==null)rejected++;}));
        GameArt.PrimeVisible();
        Check(GameArt.WorkerFinished(),"loaded pending invalidation");
        GameArt.Invalidate(second);
        Picture(Path.Combine(dir,@"911\library_600x900.jpg"),137,190);
        GameArt.Read(second,false,image=>{received=((BitmapSource)image).PixelWidth;changed.Continue=false;});
        pump(changed);
        Check(rejected==1&&received==137,"invalidated ahead result cannot overwrite replacement or supply a cache hit");
        GameArt.Stop();

        GameArt.Configure(drives,delegate{throw new Exception("retired pipeline disk fault");});
        var retry=new DispatcherFrame();
        int reads=0,gate=0,retired=0;
        GameArt.OnLocalRead(g=>{
            if(g==first)System.Threading.SpinWait.SpinUntil(()=>System.Threading.Volatile.Read(ref gate)!=0,5000);
            if(g==second)reads++;
        });
        var old=new GameArt.CoverRequest((image,tried)=>retired++);
        GameArt.Read(first,false);
        GameArt.Read(second,false,null,true,false,old);
        GameArt.PrimeVisible();old.Retire();
        System.Threading.Volatile.Write(ref gate,1);
        Check(GameArt.WorkerFinished()&&reads==0,"retired slot skipped before file lookup");
        GameArt.Read(second,false,image=>{received=((BitmapSource)image).PixelWidth;retry.Continue=false;});
        received=0;pump(retry);
        Check(reads==1&&retired==0&&received==137,"late subscriber retries skipped work without caching a miss");
        GameArt.Stop();
        Console.WriteLine("PASS Play artwork pipeline reads two visible covers before UI delivery versus one, serialized and bounded with stale and retired requests");
    }
    static void PlayQueue(Game game,string[] drives){
        GameArt.Configure(drives,()=>{throw new Exception("art queue disk fault");});
        Func<string,Game> entry=id=>new Game{AppId=id,Deferred=true,SteamBase=game.SteamBase};
        var hidden=entry("727"); var current=entry("728"); var missing=entry("85964271");
        var shared=entry("727");
        string order="";
        var loop=new DispatcherFrame();
        var deadline=new DispatcherTimer{Interval=TimeSpan.FromSeconds(5)};
        deadline.Tick+=delegate{loop.Continue=false;};
        GameArt.Read(game,false,image=>order+="A");
        GameArt.Read(shared,false,image=>{order+="S"; loop.Continue=false;});
        var old=new GameArt.CoverRequest((img,tried)=>order+="X");
        var duplicate=new GameArt.CoverRequest((img,tried)=>order+="X");
        GameArt.Read(shared,false,null,true,false,duplicate);
        GameArt.Read(hidden,false,null,true,false,old);
        old.Retire(); duplicate.Retire();
        GameArt.Read(missing,false,null,true,false,new GameArt.CoverRequest((img,tried)=>order+=tried&&img==null?"M":"X"));
        var visibleSlot=new GameArt.CoverRequest((img,tried)=>order+=tried&&img!=null?"C":"X");
        GameArt.Read(current,false,null,true,false,visibleSlot);
        try{deadline.Start(); Dispatcher.PushFrame(loop);}finally{deadline.Stop();}
        Check(order=="ACMS","visible covers precede retained requests and shared subscribers survive retirement: "+order);
        var cachedSlot=new GameArt.CoverRequest((img,tried)=>order+=tried&&img==null?"N":"X");
        GameArt.Read(missing,false,null,true,false,cachedSlot);
        Check(order=="ACMSN","negative cache reports confirmed miss immediately");
        long now=System.Diagnostics.Stopwatch.GetTimestamp();
        Check(!visibleSlot.Cached && visibleSlot.Started>0 && visibleSlot.Loaded>=visibleSlot.Started &&
            ScanRun.InitialArt.Delivery(visibleSlot.Requested,now,visibleSlot).Contains("finding and decoding"),"visible slot has worker boundaries");
        Check(cachedSlot.Cached && cachedSlot.Started==0 &&
            ScanRun.InitialArt.Delivery(visibleSlot.Requested,now,cachedSlot).Contains("memory result"),"negative hit excludes disk work");
        Check(old.Started==0 && duplicate.Started==0,"retired subscribers receive no timings");
        ArtworkWaits();
        var retry=new DispatcherFrame();
        deadline.Tick+=delegate{retry.Continue=false;};
        Check(GameArt.Read(hidden,false,img=>{order+="R"; retry.Continue=false;})==null,"retired request never populated the cache");
        try{deadline.Start(); Dispatcher.PushFrame(retry);}finally{deadline.Stop();}
        Check(order=="ACMSNR","retired entry can load when visible again");
        var title=Title(game.Root,"Example","id");
        var proof=new GameArt.Binding(title);
        title.Launcher.Build="other";
        Check(!proof.Current(),"launcher build invalidates art at unchanged path");
        proof=new GameArt.Binding(title);
        title.Install=new SteamInstall{Root=game.Root,Launcher=title.Launcher};
        Check(!proof.Current(),"rebound install invalidates old cover");
        Console.WriteLine("PASS visible artwork priority, retirement, shared readers, cached miss and same-path identity");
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
        int retained=0;
        Action<ImageSource> cover=image=>retained++;
        GameArt.ReadForPlay(game,false,cover);GameArt.ReadForPlay(game,false,cover);
        var visible=new System.Windows.Controls.Image{DataContext=game};
        visible.SetBinding(System.Windows.Controls.Image.SourceProperty,new System.Windows.Data.Binding("Artwork"));
        var deadline=new DispatcherTimer{Interval=TimeSpan.FromSeconds(5)};
        deadline.Tick+=delegate{loop.Continue=false;};
        try{deadline.Start();Dispatcher.PushFrame(loop);}
        finally{deadline.Stop();}
        Check(count==2&&GameArt.Read(game,false)!=null,"coalesced read reaches both subscribers and populates cache");
        Check(retained==1,"a retained Play cover receives one callback across retries");
        Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ContextIdle,new Action(delegate{}));
        Check(visible.Source!=null&&visible.Source.IsFrozen,"library row receives asynchronous artwork");
        var cache=Path.Combine(game.SteamBase,@"appcache\librarycache");
        Picture(Path.Combine(cache,"727","library_capsule.png"),109,150);
        Picture(Path.Combine(cache,"728","library_capsule.png"),119,160);
        string original=game.AppId;
        try{
            var changed=new DispatcherFrame();
            bool stale=false;
            BitmapSource received=null;
            game.AppId="727";
            Check(GameArt.Read(game,false,image=>stale=true)==null,"changed ID misses the old cover");
            game.AppId="728";
            Check(GameArt.Read(game,false,image=>{received=(BitmapSource)image;changed.Continue=false;})==null,
                "in-flight cover cannot coalesce across identities");
            deadline.Tick+=delegate{changed.Continue=false;};
            try{deadline.Start();Dispatcher.PushFrame(changed);}
            finally{deadline.Stop();}
            Check(!stale&&received!=null&&received.PixelWidth==119&&GameArt.Read(game,false)==received,
                "only the current identity receives a cached result");
        }finally{game.AppId=original;}
        PlayQueue(game,drives);
        GameArt.Stop();
        bool held=false;
        GameArt.Read(game,false,null,true,false,new GameArt.CoverRequest((img,tried)=>held=img==null&&!tried));
        Check(held,"stopped cover reader reports unavailable, not a miss");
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
        game.Launcher.Store="Ubisoft";
        var iconDir=Directory.CreateDirectory(Path.Combine(folder,@"support\Icons")).FullName;
        var supplied=Path.Combine(iconDir,"Game.ico");
        Picture(supplied,256,256);
        Check(art.PackageIcon(game)==supplied&&art.Load(game,false).PixelWidth==144,"dedicated package icon");
        game.Incomplete=true;Check(art.PackageIcon(game)==null,"incomplete package");game.Incomplete=false;
        Picture(Path.Combine(iconDir,"Other.ico"),256,256);
        Check(art.PackageIcon(game)==null,"ambiguous package icons");
        game.Launcher.Store="RecompLauncher";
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
        var steam=new Game{Root=folder,AppId="123",Name="Space Race",Install=new SteamInstall{Id="123",Root=folder},
            Info=new SteamInfo{Id="123",Type="Game"}};
        steam.Info.LaunchFiles.Add("SpaceRace.exe");
        steam.Inspect(true);
        Check(steam.Exe==null&&art.IconTarget(steam,game.Exe),"one scanned Steam renderer can supply art without a mod route");
        steam.Info.LaunchFiles.Add("Tool.exe");
        Check(!art.IconTarget(steam,game.Exe),"ambiguous Steam launch record");
        File.Delete(game.Exe);
        Picture(Path.Combine(folder,"icon.png"),64,64);
        Check(art.Load(game,true)==null&&art.Load(game,false).PixelWidth==64,"small icons stay off banners");
    }
    static void ModernCaches(string temp,string[] drives){
        string root=Directory.CreateDirectory(Path.Combine(temp,"StoreArt")).FullName;
        string cache=Directory.CreateDirectory(Path.Combine(temp,"RecompArt")).FullName;
        string epic=Directory.CreateDirectory(Path.Combine(temp,"EpicArt")).FullName;
        var art=new GameArt.Sources(drives,cache){EpicRoot=epic};
        var steam=new Game{Root=root,SteamBase=temp,AppId="723",Info=new SteamInfo{Id="723",Type="Demo"},
            Install=new SteamInstall{Id="723",Root=root,FileName="appmanifest_723.acf"}};
        Check(GameArt.Sources.PublicUrl(steam).EndsWith("/723/library_600x900.jpg"),"numeric verified Steam demo");
        steam.Install.Id="724";Check(GameArt.Sources.PublicUrl(steam)==null,"mismatched install");
        steam.Install.Id="723";steam.Ambiguous=true;Check(GameArt.Sources.PublicUrl(steam)==null,"ambiguous install");
        steam.Ambiguous=false;steam.Info.Id=steam.Install.Id=steam.AppId="../723";
        Check(GameArt.Sources.PublicUrl(steam)==null,"invalid public route");
        foreach(var data in new[]{new byte[5000001],new byte[]{255,216,0},new byte[103]}){
            bool rejected=false;
            try{GameArt.Sources.ReadCover(new MemoryStream(data));}catch(IOException){rejected=true;}
            Check(rejected,"over-limit or incomplete cover");
        }
        steam.Info.Id=steam.Install.Id=steam.AppId="723";
        art.PicturesRoot=Directory.CreateDirectory(Path.Combine(temp,"Downloads")).FullName;
        var path=art.PublicFile(steam);
        Picture(path,600,900);
        var stamp=art.CoverStamp(path);
        Picture(path,300,450);
        bool held=false;
        try{art.Forget(steam,stamp);}catch(IOException){held=true;}
        Check(held&&File.Exists(path),"cover removal preserves newer edit");
        art.Forget(steam,art.CoverStamp(path));
        Check(!File.Exists(path),"remove verified cached cover");
        Console.WriteLine("PASS Steam identity, public cover limits, stale removal and recovery");
        var game=new Game{Root=root,SteamBase=temp,AppId="723"};
        string folder=Path.Combine(temp,@"appcache\librarycache\723");
        Picture(Path.Combine(folder,new string('4',40),"library_header.jpg"),460,215);
        Picture(Path.Combine(folder,new string('b',40),"library_capsule.jpg"),600,900);
        var cover=art.Load(game,false);
        Check(cover.PixelWidth==144&&cover.PixelHeight==216,"modern Steam capsule beats cropped header");
        Check(art.Load(game,true).PixelWidth==460,"Steam header beats portrait");
        steam.Install.Id="724";
        Check(art.Load(steam,false)==null,"local cache cannot override conflicting Steam ID");
        steam.Install.Id=steam.AppId;
        steam.Info.Id="724";
        Check(art.Load(steam,true)==null,"Steam metadata mismatch with cached banner");
        steam.Info.Id=steam.AppId;
        Check(art.Load(steam,true).PixelWidth==460,"restored Steam identity enables cached banner");
        string smallDir=Path.Combine(temp,@"appcache\librarycache\726");
        var smallGame=new Game{Root=root,SteamBase=temp,AppId="726"};
        Picture(Path.Combine(smallDir,"library_capsule.png"),40,60);
        Picture(Path.Combine(smallDir,"library_hero.jpg"),178,100);
        Check(art.Load(smallGame,false).PixelWidth==40&&art.Load(smallGame,true).PixelWidth==178,
            "single small cover and banner remain available");
        Picture(Path.Combine(smallDir,"library_600x900.jpg"),600,900);
        Picture(Path.Combine(smallDir,"library_header.png"),480,240);
        Check(art.Load(smallGame,false).PixelWidth==144&&art.Load(smallGame,true).PixelWidth==480&&
            art.Load(smallGame,true,true).PixelWidth==480,"sharp same-ID alternatives beat thumbnails on cards and banners");
        Console.WriteLine("PASS Local artwork rejects conflicting Steam records and prefers sharper same-source alternatives");
        var listing=new Game{AppId=game.AppId,Deferred=true,SteamBase=temp,Library=@"Z:\Games\steamapps\common"};
        Check(art.Load(listing,false).PixelHeight==216&&art.Load(listing,true).PixelWidth==460,"cache-only listing with no install root");
        Check(new GameArt.Sources(new string[0],cache).Load(listing,true)==null,"excluded cache stays out of scope");
        listing.Root=root;
        Check(art.Load(listing,true)==null,"untrusted profile listing does not qualify");
        game.AppId="724";
        Picture(Path.Combine(temp,@"appcache\librarycache\724_library_capsule.png"),260,390);
        Check(art.Load(game,false).PixelHeight==216,"legacy flat modern capsule");
        var banner=art.Load(game,true);
        Check(banner.IsFrozen&&banner.PixelWidth>=3*banner.PixelHeight,"portrait-only banner composition");
        game.AppId="../724";
        Check(art.Load(game,true)==null,"invalid Steam ID");
        Console.WriteLine("PASS modern hashed Steam capsules, flat PNG art, header priority and portrait-only banners");

        string key=new string('a',32),id=new string('2',32);
        Directory.CreateDirectory(Path.Combine(root,".egstore"));
        File.WriteAllText(Path.Combine(root,"Fixture.exe"),"fixture");
        string row="{\"installationId\":\"sample\",\"dir\":\""+root.Replace("\\","/")+"\",\"platform\":\"Windows\",\"itemId\":\""+id+
            "\",\"artifactId\":\"Sample\",\"version\":\"1\",\"launchExecutable\":\"Fixture.exe\",\"complete\":true}";
        File.WriteAllLines(Path.Combine(epic,"installations.jsonl"),new[]{"{\"version\":1,\"entries\":1}",row});
        string catalog=Path.Combine(Directory.CreateDirectory(Path.Combine(epic,@"cache\prod")).FullName,"catalog-cache.json");
        File.WriteAllText(catalog,"{\"items\":{\""+id+"\":{\"item\":{\"id\":\""+id+"\",\"title\":\"Sample\",\"keyImages\":["+
            "{\"type\":\"DieselGameBoxTall\",\"md5\":\"../bad\"},{\"type\":\"DieselGameBoxTall\",\"md5\":\""+key.ToUpperInvariant()+"\"},"+
            "{\"type\":\"DieselGameBox\",\"url\":\"https://example.com/sample.jpg\"}]}}}}");
        var index=new LauncherIndex.Index(drives);index.EpicLibrary(epic);
        var entry=index.Results()[0];
        Check(entry.EpicCover==key&&entry.EpicImage.Length==40,"Epic lookup keeps portrait and hero identities separate");
        var local=Title(root,"Epic","Sample");local.Install.Launcher=entry;local.Blocked=true;
        Picture(Path.Combine(epic,"images",key+".jpg"),240,320);
        Picture(Path.Combine(epic,@"images\heroes",entry.EpicImage+".jpg"),640,320);
        Check(art.Load(local,false).PixelHeight==192&&art.Load(local,true).PixelWidth==640,"Epic cache orientation on protected title");
        File.WriteAllText(Path.Combine(epic,@"images\heroes",entry.EpicImage+".jpg"),"broken");
        Check(art.Load(local,true).PixelWidth==1120,"unsupported hero falls back to cached portrait");
        entry.EpicCover=@"..\bad";
        Check(art.Load(local,false)==null,"invalid Epic cache ID");
        var recomp=Title(root,"RecompLauncher","example");
        Check(art.Load(recomp,false)==null,"missing Recomp cache");
        string url="https://example.com/project.jpg";
        Picture(Path.Combine(cache,@"cache\img",GameArt.Sources.CacheKey(url)),100,130);
        File.WriteAllText(Path.Combine(cache,@"cache\pc-catalog.json"),"{\"apps\":[{\"id\":\"example\",\"project_grid\":\""+url+"\"}]}");
        Check(art.Load(recomp,false).PixelWidth==100,"late Recomp project grid cache");
        string indexFile=Path.Combine(cache,@"cache\pc-catalog.json");
        string item="{\"id\":\"example\",\"project_cover\":\""+url+"\"}";
        File.WriteAllText(indexFile,"{\"apps\":["+item+"]}");
        File.SetLastWriteTimeUtc(indexFile,DateTime.UtcNow.AddMinutes(-2));
        Check(art.Load(recomp,false).PixelHeight==130,"local project cover by indexFile ID");
        File.WriteAllText(indexFile,"{\"apps\":["+item+","+item+"]}");
        File.SetLastWriteTimeUtc(indexFile,DateTime.UtcNow.AddMinutes(-1));
        Check(art.Load(recomp,false)==null,"duplicate indexFile ID cannot pick a cover");
        Picture(Path.Combine(root,@"Assets\Square150x150Logo.scale-200.png"),90,90);
        Check(art.Load(Title(root,"Xbox","example"),false).PixelWidth==90,"Xbox qualified artwork");
        Console.WriteLine("PASS Epic catalog portraits, broken hero fallback, late Recomp grids and scaled Xbox assets");
    }
    internal static void Run(){
        string temp=Path.Combine(Path.GetTempPath(),"art-"+Guid.NewGuid().ToString("N").Substring(0,10));
        try{
            string root=Path.Combine(temp,"Game"),cache=Path.Combine(temp,"MockCache");
            Directory.CreateDirectory(root);
            var drives=new[]{Path.GetPathRoot(root)};
            VisiblePipeline(Path.Combine(temp,"Pipeline"),drives);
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
            var strip=art.Load(steam,true,true);
            Check(strip.IsFrozen&&strip.PixelWidth==560&&strip.PixelHeight==280&&art.Load(steam,true).PixelWidth==640,
                "bounded shelf image stays separate from spotlight");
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
            ModernCaches(temp,drives);
            art.PicturesRoot=Path.Combine(temp,"MyArt");
            string source=Path.Combine(temp,"override.png");
            Picture(source,90,135);
            art.StorePicture(steam,source);
            Check(art.Load(steam,true,true).PixelWidth==540,"bounded portrait shelf");
            Check(art.HasPicture(steam)&&art.Load(steam,false).PixelWidth==90&&art.Load(steam,true).PixelWidth==1120,"custom portrait overrides both");
            try{art.StorePicture(steam,Path.Combine(broken,"cover.png"));throw new Exception("invalid image accepted");}catch(IOException){}
            Check(art.Load(steam,false).PixelWidth==90,"bad replacement leaves chosen image intact");
            art.StorePicture(steam,null);
            Check(!art.HasPicture(steam)&&File.Exists(source)&&art.Load(steam,false).PixelWidth==144,"original and automatic artwork after reset");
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
