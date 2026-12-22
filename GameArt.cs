using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Xml;
using System.Xml.Linq;

// A scan owns its own queue. Only the UI dispatcher touches the queue and cache.
// A single worker reads at a time, with the currently selected banner first.
static partial class GameArt {
    // Detach only the retired card. A shared Library request keeps its
    // normal callback and may still require the same decode.
    internal sealed class CoverRequest {
        volatile Action<ImageSource,bool> receive;
        internal readonly long Requested=System.Diagnostics.Stopwatch.GetTimestamp();
        internal long Started,Loaded;
        internal bool Cached;
        internal void CompleteRead(ImageSource image,bool attempted,long start,long end) {
            if(!Active)return;
            if(attempted){Started=start;Loaded=end;}
            Finish(image,attempted);
        }
        internal CoverRequest(Action<ImageSource,bool> done){receive=done;}
        internal bool Active {get{return receive!=null;}}
        internal void Retire(){receive=null;}
        internal void Finish(ImageSource image,bool attempted){
            var callback=receive;receive=null;
            if(callback!=null)callback(image,attempted);
        }
    }
    internal class Binding {
        internal readonly Game Game;
        readonly SteamInstall install;
        readonly string build,manifest,installId,infoId,storeBuild,storeExe;
        readonly bool ambiguous;
        // A refresh may reuse a Game instance for a different installation or image.
        readonly string app,root,library,renderer,store,entry,portrait,banner;
        readonly bool deferred,incomplete,blocked;
        internal Binding(Game game){
            Game=game;install=game.Install;ambiguous=game.Ambiguous;
            infoId=game.Info==null?null:game.Info.Id;
            if(install!=null){build=install.Build;manifest=install.FileName;installId=install.Id;}
            app=game.AppId;root=game.Root;library=game.SteamBase;renderer=game.Exe;
            deferred=game.Deferred;incomplete=game.Incomplete;blocked=game.Blocked;
            var launcher=game.Launcher;
            if(launcher!=null){
                store=launcher.Store;entry=launcher.Id;portrait=launcher.EpicCover;banner=launcher.EpicImage;
                storeBuild=launcher.Build;storeExe=launcher.Exe;
            }
        }
        internal bool Current(){
            var launcher=Game.Launcher;
            return Game.Ambiguous==ambiguous&&install==Game.Install&&infoId==(Game.Info==null?null:Game.Info.Id)&&
                (install==null||build==install.Build&&manifest==install.FileName&&installId==install.Id)&&
                (launcher==null||storeBuild==launcher.Build&&storeExe==launcher.Exe)&&
                app==Game.AppId&&root==Game.Root&&library==Game.SteamBase&&renderer==Game.Exe&&
                deferred==Game.Deferred&&incomplete==Game.Incomplete&&blocked==Game.Blocked&&
                (launcher==null?store==null&&entry==null:
                    store==launcher.Store&&entry==launcher.Id&&portrait==launcher.EpicCover&&banner==launcher.EpicImage);
        }
    }
    sealed class Job:Binding {
        internal bool Hero,Small;
        internal long Started,Loaded;
        internal Action<ImageSource> Ready;
        internal ImageSource Image;
        internal DateTime RetryAfter;
        internal volatile bool Cancelled;
        internal volatile bool Ordinary;
        // The UI publishes an immutable snapshot so a queued read can skip retired slots.
        volatile CoverRequest[] cards;
        internal Job(Game game,bool hero,bool small):base(game){Hero=hero;Small=small;}
        internal void Attach(CoverRequest request){
            if(request==null){Ordinary=true;return;}
            cards=cards==null?new[]{request}:cards.Where(x=>x.Active).Concat(new[]{request}).ToArray();
        }
        internal bool Visible {get{var snapshot=cards;return snapshot!=null&&snapshot.Any(x=>x.Active);}}
        internal bool Wanted {get{return Ordinary||Visible;}}
        internal void FinishCards(bool attempted){
            var listeners=cards;cards=null;
            if(listeners!=null)foreach(var slot in listeners)slot.CompleteRead(attempted?Image:null,attempted,Started,Loaded);
        }
        internal bool Matches(Game game,bool hero,bool small){
            return !Cancelled&&Game==game&&Hero==hero&&Small==small&&Current();
        }
    }
    sealed class Batch {
        internal readonly Dispatcher UI=Dispatcher.CurrentDispatcher;
        internal readonly LinkedList<Job> Waiting=new LinkedList<Job>();
        internal readonly List<Job> Cache=new List<Job>();
        internal Sources Files;
        internal Job Active,Ahead;
        internal bool Primed;
        internal System.Threading.Tasks.Task Worker;
#if FRAMEDECK_TEST
        internal Action<Game> ReadComplete;
#endif
        internal Action Halt;
    }
    static Batch batch;
    internal static void Stop(){
        var old=batch;batch=null;
        if(old==null)return;
        old.Files.Stopped=true;
        if(!old.UI.CheckAccess())return;
        if(old.Active!=null)old.Active.FinishCards(false);
        if(old.Ahead!=null)old.Ahead.FinishCards(false);
        foreach(var job in old.Waiting)job.FinishCards(false);
        old.Waiting.Clear();
    }
    internal static void Configure(IEnumerable<string> drives,Action halt){
        Stop();
        if(drives==null)return;
        batch=new Batch{Files=new Sources(drives),Halt=halt};
    }
    internal static bool CanChoose(Game game){
        return batch!=null&&batch.Files.Allowed(game)&&!game.Deferred&&batch.Files.LocalPath(game)!=null;
    }
    internal static bool HasCustom(Game game){
        return CanChoose(game)&&batch.Files.HasPicture(game);
    }
    internal static void Choose(Game game,string source){
        if(!CanChoose(game))throw new IOException("Review this game's library first.");
        batch.Files.StorePicture(game,source);
        Invalidate(game);
    }
    internal static void Invalidate(Game game){
        if(batch==null)return;
        batch.Cache.RemoveAll(x=>x.Game==game);
        if(batch.Active!=null&&batch.Active.Game==game){
            batch.Active.Cancelled=true;batch.Active.FinishCards(false);
        }
        if(batch.Ahead!=null&&batch.Ahead.Game==game){
            batch.Ahead.Cancelled=true;batch.Ahead.FinishCards(false);
        }
        foreach(var stale in batch.Waiting.Where(x=>x.Game==game).ToArray()){
            batch.Waiting.Remove(stale);stale.FinishCards(false);
        }
        game.RefreshArtwork();
    }
    internal static ImageSource ReadForPlay(Game g,bool hero,Action<ImageSource> ready){
        return Read(g,hero,ready,true);
    }
    internal static ImageSource Read(Game g,bool hero,Action<ImageSource> ready=null,bool retained=false,bool small=false,CoverRequest card=null){
        var b=batch;
        if(b==null||b.Files.Stopped||!b.UI.CheckAccess()||!b.Files.Allowed(g)){
            if(card!=null)card.Finish(null,false);
            return null;
        }
        var match=b.Cache.FirstOrDefault(x=>x.Matches(g,hero,small));
        if(match!=null){
            b.Cache.Remove(match);
            if(match.Image!=null||match.RetryAfter>DateTime.UtcNow){
                b.Cache.Add(match);
                if(card!=null){card.Cached=true;card.Finish(match.Image,true);}
                return match.Image;
            }
        }
        var job=b.Active;
        if(job==null||!job.Matches(g,hero,small))job=b.Ahead;
        if(job==null||!job.Matches(g,hero,small))job=b.Waiting.FirstOrDefault(x=>x.Matches(g,hero,small));
        if(job==null){
            job=new Job(g,hero,small);
            if(b.Waiting.Count>=256){
                var dropped=b.Waiting.Last.Value;
                b.Waiting.RemoveLast();dropped.FinishCards(false);
            }
            if(card!=null||hero&&!small)b.Waiting.AddFirst(job);else b.Waiting.AddLast(job);
        }else if((card!=null||hero&&!small)&&job!=b.Active&&job!=b.Ahead){
            b.Waiting.Remove(job);b.Waiting.AddFirst(job);
        }
        // A retained Play cover may retry while a slow read is still queued.
        job.Attach(card);
        if(ready!=null){
            if(retained)job.Ready-=ready;
            job.Ready+=ready;
        }
        Next(b);
        return null;
    }
#if FRAMEDECK_TEST
    internal static bool WorkerFinished(){return batch.Worker.Wait(5000);}
    internal static void OnLocalRead(Action<Game> completed){batch.ReadComplete=completed;}
#endif
    // The dispatcher still owns both slots. Prime only after Play has chosen the
    // visible cards and banner, so hidden Library requests never gain priority.
    internal static void PrimeVisible(){
        var b=batch;
        if(b==null||!b.UI.CheckAccess()||b.Files.Stopped||b.Active==null)return;
        b.Primed=true;
        FillVisible(b);
    }
    static void FillVisible(Batch b){
        if(!b.Primed||b.Ahead!=null||b.Files.Stopped)return;
        Trim(b);
        if(b.Waiting.Count==0||!b.Waiting.First.Value.Visible){b.Primed=false;return;}
        b.Ahead=b.Waiting.First.Value;b.Waiting.RemoveFirst();
        Schedule(b,b.Ahead);
    }
    static void Trim(Batch b){
        while(b.Waiting.Count!=0&&!b.Waiting.First.Value.Wanted)b.Waiting.RemoveFirst();
    }
    static void Next(Batch b){
        if(b!=batch||b.Files.Stopped)return;
        if(b.Active==null){
            Trim(b);
            if(b.Waiting.Count==0){b.Primed=false;return;}
            b.Active=b.Waiting.First.Value;b.Waiting.RemoveFirst();
            Schedule(b,b.Active);
        }
        FillVisible(b);
    }
    static void Schedule(Batch b,Job job){
        // One reader per scan. Post results in order without waiting for the
        // dispatcher to paint the first result before reading the second.
        var prior=b.Worker;
        if(prior==null||prior.IsCompleted)
            b.Worker=System.Threading.Tasks.Task.Run(()=>LoadJob(b,job));
        else b.Worker=prior.ContinueWith(done=>LoadJob(b,job),System.Threading.Tasks.TaskScheduler.Default);
    }
    static void LoadJob(Batch b,Job job){
        bool skipped=!job.Wanted;
        job.Started=System.Diagnostics.Stopwatch.GetTimestamp();
        try{if(!skipped&&!job.Cancelled&&!b.Files.Stopped&&job.Current())job.Image=b.Files.Load(job.Game,job.Hero,job.Small);}
        catch(Exception ex){if(Game.DiskFault(ex))b.Files.Stopped=true;}
        job.Loaded=System.Diagnostics.Stopwatch.GetTimestamp();
#if FRAMEDECK_TEST
        if(!skipped&&b.ReadComplete!=null)b.ReadComplete(job.Game);
#endif
        if(b.UI.HasShutdownStarted)return;
        b.UI.BeginInvoke(DispatcherPriority.Background,new Action(delegate{
            if(b!=batch)return;
            if(b.Files.Stopped){Stop();if(b.Halt!=null)b.Halt();return;}
            b.Active=b.Ahead;b.Ahead=null;
            if(skipped){
                // An ordinary request or a fresh card may have joined since retirement.
                if(!job.Cancelled&&job.Wanted&&job.Current())b.Waiting.AddFirst(job);
                else job.FinishCards(false);
                Next(b);return;
            }
            if(job.Cancelled||!job.Current()||!b.Files.Allowed(job.Game)){job.FinishCards(false);Next(b);return;}
            // A newly installed game can precede Steam's artwork download.
            // Retry misses on a later binding without rescanning the library.
            if(job.Image==null)job.RetryAfter=DateTime.UtcNow.AddSeconds(20);
            if(b.Cache.Count(x=>x.Hero==job.Hero&&x.Small==job.Small)>=(job.Small?30:job.Hero?5:112))
                b.Cache.Remove(b.Cache.First(x=>x.Hero==job.Hero&&x.Small==job.Small));
            b.Cache.Add(job);
            var callback=job.Ready;job.Ready=null;
            Next(b);
            job.FinishCards(true);
            if(job.Image!=null&&callback!=null&&b.Files.Allowed(job.Game))callback(job.Image);
        }));
    }

    internal sealed partial class Sources {
        readonly string[] roots;
        readonly string[] recomp;
        internal string PicturesRoot=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"FrameDeck","Artwork");
        internal string LocalPath(Game g){
            if(!Allowed(g)||g.Deferred||g.Root==null||!Scoped(PicturesRoot))return null;
            string key=TrialOutput.Digest("Artwork",g.Platform,g.AppId??"",g.Root.ToUpperInvariant());
            return Path.Combine(PicturesRoot,key+".img");
        }
        internal bool HasPicture(Game g){
            string path=LocalPath(g);
            return path!=null&&Check(path,false);
        }
        internal void StorePicture(Game g,string source){
            string path=LocalPath(g);
            if(path==null)throw new IOException("Game location unavailable.");
            Game.CheckPath(Path.GetDirectoryName(PicturesRoot));
            if(!Directory.Exists(PicturesRoot))Directory.CreateDirectory(PicturesRoot);
            Game.CheckPath(PicturesRoot);
            if(Game.Exists(path)&&!Check(path,false))throw new IOException("Invalid cover file.");
            if(source==null){
                if(Check(path,false))File.Delete(path);
                return;
            }
            if(source.StartsWith(@"\\")||!SteamInstall.Regular(source)||new FileInfo(source).Length>5000000)
                throw new IOException("Select a local image up to 5 MB.");
            Game.CheckPath(Path.GetDirectoryName(source));
            string temp=path+"."+Guid.NewGuid().ToString("N");
            try{
                File.Copy(source,temp);
                if(Decode(temp,false)==null)throw new IOException("Choose a valid image up to 5 MB.");
                if(Check(path,false))File.Replace(temp,path,null);else File.Move(temp,path);
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }
        internal string EpicRoot=LauncherIndex.EpicHome;
        internal volatile bool Stopped;
        internal Sources(IEnumerable<string> drives,params string[] caches){
            roots=drives.Where(d=>Regex.IsMatch(d??"",@"^[A-Za-z]:\\$")).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            recomp=caches.Length>0?caches:new[]{Environment.SpecialFolder.ApplicationData,Environment.SpecialFolder.LocalApplicationData}
                .Select(x=>Environment.GetFolderPath(x,Environment.SpecialFolderOption.DoNotVerify))
                .Where(x=>!String.IsNullOrEmpty(x)).Select(x=>Path.Combine(x,"com.recomplauncher.app")).ToArray();
        }
        static readonly Regex Reserved=new Regex(@"^(?:CON|AUX|PRN|NUL|COM[0-9\u00B9\u00B2\u00B3]|LPT[0-9\u00B9\u00B2\u00B3]) *(?:\.|$)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        internal static bool SafePart(string s){
            return !String.IsNullOrWhiteSpace(s)&&s==s.Trim()&&!s.EndsWith(".")&&
                s.IndexOfAny(Path.GetInvalidFileNameChars())<0&&!Reserved.IsMatch(s);
        }
        bool Scoped(string path){
            return !Stopped&&path!=null&&path.Length>3&&path.Length<260&&
                roots.Any(r=>path.StartsWith(r,StringComparison.OrdinalIgnoreCase))&&path.Substring(3).Split('\\').All(SafePart);
        }
        internal bool Allowed(Game g){
            if(g==null||g.Desktop||g.RecompListing||g.Ambiguous)return false;
            // A Steam listing may describe an excluded game drive. Only its
            // numeric ID and the independently scoped Steam cache are usable.
            if(g.Deferred)return g.Root==null&&g.Install==null&&g.QueuedForScaling==null&&
                Regex.IsMatch(g.AppId??"",@"^[1-9][0-9]{0,9}\z")&&Scoped(g.SteamBase);
            // A scoped numeric cache path cannot resolve conflicting installation records.
            if(g.Launcher==null&&g.SteamBase!=null&&(
                (g.Install!=null&&(g.Install.Id!=g.AppId||!String.Equals(g.Install.Root,g.Root,StringComparison.OrdinalIgnoreCase)))||
                (g.Info!=null&&!String.IsNullOrEmpty(g.Info.Id)&&g.Info.Id!=g.AppId)))return false;
            return Scoped(g.Root)&&(g.Launcher==null||String.Equals(g.Root,g.Launcher.Root,StringComparison.OrdinalIgnoreCase));
        }
        bool Check(string path,bool directory){
            return Scoped(path)&&LauncherIndex.Check(path,directory);
        }
        static readonly Regex Image=new Regex(@"\.(?:jpe?g|png|ico|webp|avif|bmp)\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex Hash=new Regex("^[a-fA-F0-9]{32,64}$");
        static readonly string[] Portrait={"library_capsule","library_600x900","cover","portrait","boxart","poster","vertical","thumbnail","thumb","tile","square480x480logo","square150x150logo","storelogo","icon"};
        static readonly string[] Wide={"library_hero","hero","banner","background","library_header","header","splashscreen","splash","wide310x150logo","wide","landscape","capsule_616x353","capsule_231x87","library_hero_blur"};
        static readonly Regex Qualified=new Regex(@"[._-](?:scale-[0-9]{2,3}|targetsize-[0-9]{2,3}|2x|english|[a-z]{2}(?:-[a-z]{2})?|[0-9]{3,4}x[0-9]{3,4})\z",RegexOptions.CultureInvariant);
        static int Rank(List<string> names,string file){
            var stem=Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
            for(int i=0;i<3;i++){
                int direct=names.IndexOf(stem);
                if(direct>=0)return direct;
                var suffix=Qualified.Match(stem);
                if(!suffix.Success)break;
                stem=stem.Substring(0,suffix.Index);
            }
            return -1;
        }
        // Enumerate a bounded prefix only. Never recurse through a game's asset tree.
        IEnumerable<string> Named(string dir,bool hero,bool steam=false){
            if(!Check(dir,true))yield break;
            var names=hero?Wide.Concat(Portrait):Portrait.Concat(Wide);
            var priorities=names.ToList();
            var dirs=new List<string>();
            var files=new List<KeyValuePair<int,string>>();
            foreach(var file in Directory.EnumerateFileSystemEntries(dir).Take(192)){
                if(Stopped)yield break;
                string name=Path.GetFileName(file);
                if(steam&&Hash.IsMatch(name)&&dirs.Count<16){dirs.Add(file);continue;}
                if(!Image.IsMatch(name))continue;
                int rank=Rank(priorities,name);
                if(rank>=0)files.Add(new KeyValuePair<int,string>(rank,file));
            }
            foreach(var dir2 in dirs)
                foreach(var file in Named(dir2,hero))files.Add(new KeyValuePair<int,string>(Rank(priorities,file),file));
            foreach(var pair in files.OrderBy(x=>x.Key))yield return pair.Value;
        }
        IEnumerable<string> Steam(Game g,bool hero){
            if(g.Launcher!=null||!Regex.IsMatch(g.AppId??"",@"^[1-9][0-9]{0,9}\z")||!Scoped(g.SteamBase))yield break;
            string dir=Path.Combine(g.SteamBase,@"appcache\librarycache");
            foreach(var file in Named(Path.Combine(dir,g.AppId),hero,true))yield return file;
            if(!Check(dir,true))yield break;
            foreach(var stem in hero?Wide.Take(6).Concat(Portrait.Take(2)):Portrait.Take(2).Concat(new[]{"library_header","header","library_hero"}))
                foreach(var ext in new[]{".jpg",".png",".webp"})yield return Path.Combine(dir,g.AppId+"_"+stem+ext);
        }
        [DataContract] sealed class Pictures {
            [DataMember] public string cover {get;set;}
            [DataMember] public string thumbnail {get;set;}
            [DataMember] public string icon {get;set;}
            [DataMember] public string banner {get;set;}
            [DataMember] public string background {get;set;}
        }
        static bool LocalImage(string path){
            return path.Length<=240&&Image.IsMatch(path)&&path.Split('\\').All(SafePart);
        }
        // RecompLauncher's catalog contains URL keys, not file paths. Resolve only
        // their SHA-256 cache names. No HTTP, even on a cache miss.
        [DataContract] sealed class ArtIndex {
            [DataMember] public ArtItem[] apps {get;set;}
        }
        [DataContract] sealed class ArtItem {
            [DataMember] public string id {get;set;}
            [DataMember] public string cover {get;set;}
            [DataMember] public string hero {get;set;}
            [DataMember] public string hero_4k {get;set;}
            [DataMember] public string grid {get;set;}
            [DataMember] public string project_grid {get;set;}
            [DataMember] public string project_cover {get;set;}
            [DataMember] public string project_hero {get;set;}
            [DataMember] public string project_icon {get;set;}
            [DataMember] public string icon {get;set;}
        }
        readonly Dictionary<string,Dictionary<string,ArtItem>> catalogs=new Dictionary<string,Dictionary<string,ArtItem>>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string,DateTime> catalogDates=new Dictionary<string,DateTime>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string,ArtItem> CatalogFor(string cache){
            Dictionary<string,ArtItem> index;
            string path=Path.Combine(cache,@"cache\pc-catalog.json");
            if(!Check(path,false))return new Dictionary<string,ArtItem>();
            DateTime date=File.GetLastWriteTimeUtc(path);
            if(catalogs.TryGetValue(cache,out index)&&catalogDates[cache]==date)return index;
            catalogs[cache]=index=new Dictionary<string,ArtItem>(StringComparer.OrdinalIgnoreCase);
            catalogDates[cache]=date;
            try{
                using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete)){
                    if(file.Length>33554432)return index;
                    var data=(ArtIndex)new DataContractJsonSerializer(typeof(ArtIndex),
                        new DataContractJsonSerializerSettings{MaxItemsInObjectGraph=500000}).ReadObject(file);
                    if(data==null||data.apps==null||data.apps.Length>20000)return index;
                    foreach(var item in data.apps){
                        if(item==null||String.IsNullOrEmpty(item.id)||item.id.Length>128)continue;
                        index[item.id]=index.ContainsKey(item.id)?null:item;
                    }
                }
            }catch(Exception ex){if(Game.DiskFault(ex))throw;index.Clear();}
            return index;
        }
        internal static string CacheKey(string url){
            if(String.IsNullOrEmpty(url)||url.Length>2048||!url.StartsWith("https://",StringComparison.OrdinalIgnoreCase))return null;
            using(var sha=System.Security.Cryptography.SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(url)),0,16).Replace("-","").ToLowerInvariant();
        }
        static IEnumerable<string> Epic(Game g,bool hero,string root){
            if(root==null||g.Launcher==null||g.Launcher.Store!="Epic")yield break;
            string cover=Regex.IsMatch(g.Launcher.EpicCover??"",@"\A[a-f0-9]{32}\z")?
                Path.Combine(root,"images",g.Launcher.EpicCover+".jpg"):null;
            if(!hero&&cover!=null)yield return cover;
            if(Regex.IsMatch(g.Launcher.EpicImage??"",@"\A[a-f0-9]{40}\z"))
                yield return Path.Combine(root,@"images\heroes",g.Launcher.EpicImage+".jpg");
            if(hero&&cover!=null)yield return cover;
        }
        IEnumerable<string> Recomp(Game g,bool hero){
            if(!g.Recomp||!SafePart(g.Launcher.Id)||!Regex.IsMatch(g.Launcher.Id,@"^[a-zA-Z0-9][a-zA-Z0-9_.-]{0,127}\z"))yield break;
            var id=g.Launcher.Id.ToLowerInvariant();
            foreach(var cache in recomp){
                if(!Check(cache,true))continue;
                foreach(string part in new[]{"covers","thumbnails","images",@"cache\covers",@"cache\images",@"cache\thumbnails","cache"}){
                    var dir=Path.Combine(cache,part);
                    if(!Check(dir,true))continue;
                    foreach(string ext in new[]{".png",".jpg",".jpeg",".webp",".avif"})yield return Path.Combine(dir,id+ext);
                    foreach(var file in Named(Path.Combine(dir,id),hero))yield return file;
                }
            }
            foreach(var cache in recomp){
                ArtItem item;
                if(!CatalogFor(cache).TryGetValue(id,out item)||item==null)continue;
                var urls=hero?new[]{item.hero,item.hero_4k,item.project_hero,item.project_grid,item.grid,item.cover,item.project_cover}:new[]{item.cover,item.project_cover,item.project_grid,item.grid,item.hero,item.project_hero,item.icon,item.project_icon};
                foreach(string url in urls){
                    string key=CacheKey(url);
                    if(key!=null)yield return Path.Combine(cache,@"cache\img",key);
                }
            }
            // Accept local, game-relative image hints only. Web URLs, setup
            // instructions and launch arguments are never used as image paths.
            if(g.Incomplete||g.Blocked)yield break;
            string manifest=Path.Combine(g.Root,"recomplauncher.json");
            if(!Check(manifest,false))yield break;
            Pictures hints;
            using(var file=File.OpenRead(manifest)){
                if(file.Length>262144)yield break;
                hints=(Pictures)new DataContractJsonSerializer(typeof(Pictures)).ReadObject(file);
            }
            if(hints==null)yield break;
            var tall=new[]{hints.cover,hints.thumbnail,hints.icon};
            var wide=new[]{hints.banner,hints.background};
            foreach(string hint in hero?wide.Concat(tall):tall.Concat(wide)){
                string path=(hint??"").Replace('/','\\');
                if(LocalImage(path))yield return Path.Combine(g.Root,path);
            }
        }
        IEnumerable<string> Xbox(Game g,bool hero){
            if(g.Incomplete||g.Blocked||g.Launcher==null||g.Launcher.Store!="Xbox")yield break;
            var config=Path.Combine(g.Root,"MicrosoftGame.config");
            if(!Check(config,false))yield break;
            XElement artwork;
            using(var file=File.OpenRead(config)){
                if(file.Length>524288)yield break;
                using(var reader=XmlReader.Create(file,new XmlReaderSettings{XmlResolver=null,DtdProcessing=DtdProcessing.Prohibit,MaxCharactersInDocument=524288})){
                    var root=XDocument.Load(reader).Root;
                    if(root==null||root.Name.LocalName!="Game")yield break;
                    artwork=root.Element(root.Name.Namespace+"ShellVisuals");
                }
            }
            if(artwork==null)yield break;
            string[] wide={"SplashScreenImage","WideLogo"},portrait={"Square480x480Logo","Square150x150Logo","StoreLogo"};
            foreach(string attr in hero?wide.Concat(portrait):portrait.Concat(wide)){
                string path=((string)artwork.Attribute(attr)??"").Replace('/','\\');
                if(LocalImage(path))yield return Path.Combine(g.Root,path);
            }
        }
        // Ubisoft installers can supply a single high-resolution icon in
        // the game's own support directory. Never guess among several.
        internal string PackageIcon(Game g){
            if(g==null||g.Launcher==null||g.Launcher.Store!="Ubisoft"||g.Incomplete||g.Ambiguous||
                g.Deferred||g.Blocked||!Allowed(g)||g.Exe==null||!IconTarget(g,g.Exe))return null;
            var dir=Path.Combine(g.Root,@"support\Icons");
            if(!Check(dir,true))return null;
            var files=Directory.EnumerateFiles(dir,"*.ico").Take(2).ToArray();
            return files.Length==1&&Check(files[0],false)&&SteamInstall.Regular(files[0])?files[0]:null;
        }
        IEnumerable<string> Nearby(Game g,bool hero){
            if(g.Incomplete||g.Blocked)yield break;
            foreach(string file in Named(g.Root,hero))yield return file;
            foreach(string sub in new[]{"Assets","artwork","images",@"Content\Splash",@"Content\Movies\Splash"}){
                foreach(string file in Named(Path.Combine(g.Root,sub),hero))yield return file;
            }
            if(Scoped(g.Dir)&&g.Dir.StartsWith(g.Root+"\\",StringComparison.OrdinalIgnoreCase))
                foreach(string file in Named(g.Dir,hero))yield return file;
            var package=PackageIcon(g);if(package!=null)yield return package;
            if(g.Launcher!=null&&g.Launcher.Store=="GOG"&&Regex.IsMatch(g.Launcher.Id??"",@"^\d{1,20}\z"))
                yield return Path.Combine(g.Root,"goggame-"+g.Launcher.Id+".ico");
        }
        // Read the first icon resource only. Never ask the shell for a file
        // association, follow shortcuts, load a module, or invoke the executable.
        [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern uint ExtractIconExW(string file,int index,out IntPtr large,IntPtr small,uint number);
        [DllImport("user32.dll",ExactSpelling=true)]
        static extern bool DestroyIcon(IntPtr icon);
        internal bool IconTarget(Game g,string exe){
            if(!Allowed(g)||g.Incomplete||g.Blocked||g.Info==null||g.Info.Protected||g.Install==null||
                String.IsNullOrEmpty(g.AppId)||g.AppId!=g.Install.Id||g.AppId!=g.Info.Id||
                !String.Equals(g.Install.Root,g.Root,StringComparison.OrdinalIgnoreCase)||
                !String.Equals(g.Info.Type,"game",StringComparison.OrdinalIgnoreCase)||
                !Scoped(exe)||exe.Contains("%")||!exe.StartsWith(g.Root+"\\",StringComparison.OrdinalIgnoreCase)||
                !OtherStores.RenderName(exe))return false;
            if(g.Launcher!=null&&g.Launcher.Store=="Xbox")return false;
            if(g.Exe!=null){
                if(exe!=g.Exe||!String.Equals(g.Dir,Path.GetDirectoryName(exe),StringComparison.OrdinalIgnoreCase))return false;
            }else if(g.Launcher!=null||g.ScannedBinary(exe)==null)return false;
            string relative=exe.Substring(g.Root.Length+1);
            if(Game.ProtectionPath(relative))return false;
            return g.Identified||g.Info.LaunchFiles.Count==1&&
                String.Equals(g.Info.LaunchFiles[0].Replace('/','\\'),relative,StringComparison.OrdinalIgnoreCase);
        }
        BitmapSource GameIcon(Game g){
            string exe=g.Exe;
            // Steam may have one declared renderer but no local mod route.
            // A scanned file can still provide its icon. Never set Game.Exe.
            if(exe==null&&g.Launcher==null&&g.Info.LaunchFiles.Count==1){
                var relative=g.Info.LaunchFiles[0].Replace('/','\\');
                if(relative.Length<=240&&relative.Split('\\').All(SafePart))
                    exe=g.ScannedBinary(Path.Combine(g.Root,relative));
            }
            if(!IconTarget(g,exe)||!Check(exe,false)||!SteamInstall.Regular(exe))return null;
            // Prevent a writer replacing the EXE during the resource read.
            using(var file=File.OpenRead(exe)){
                if(file.Length<128||file.Length>268435456||!Game.X64(exe,false)&&!Game.X86(exe)||
                    !Check(exe,false)||!IconTarget(g,exe))return null;
                IntPtr icon=IntPtr.Zero;
                try{
                    if(ExtractIconExW(exe,0,out icon,IntPtr.Zero,1)!=1||icon==IntPtr.Zero)return null;
                    var image=System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(icon,
                        System.Windows.Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
                    return Copy(image);
                }finally{if(icon!=IntPtr.Zero)DestroyIcon(icon);}
            }
        }
        internal BitmapSource Load(Game game,bool hero,bool small=false){
            if(!Allowed(game))return null;
            try{
                if(HasPicture(game)){
                    var own=Decode(LocalPath(game),hero,small);
                    if(own!=null)return hero&&own.PixelWidth<own.PixelHeight*1.25?PosterBanner(own,small):own;
                }
            }catch(Exception ex){if(Game.DiskFault(ex)){Stopped=true;throw;}}
            var downloaded=PublicFile(game);
            if(downloaded!=null&&Check(downloaded,false)){
                try{
                    var hit=Decode(downloaded,hero,small);
                    if(hit!=null)return hero?PosterBanner(hit,small):hit;
                }catch(Exception ex){if(Game.DiskFault(ex)){Stopped=true;throw;}}
            }
            int attempts=0;
            BitmapSource spare=null;
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var sources=game.Deferred?new[]{Steam(game,hero)}:
                new[]{Steam(game,hero),Epic(game,hero,EpicRoot),Recomp(game,hero),Xbox(game,hero),Nearby(game,hero)};
            foreach(var candidates in sources){
                BitmapSource thumbnail=null;
                try{
                    foreach(string file in candidates){
                        if(Stopped)return null;
                        if(attempts>=8)break;
                        if(!seen.Add(file)||!Check(file,false))continue;
                        attempts++;
                        try{
                            var image=Decode(file,hero,small);
                            if(image==null)continue;
                            if(hero&&(image.PixelWidth<112||image.PixelHeight<96||
                                String.Equals(Path.GetExtension(file),".ico",StringComparison.OrdinalIgnoreCase)))continue;
                            if(hero?image.PixelWidth>=image.PixelHeight*1.25:image.PixelWidth<=image.PixelHeight*1.25){
                                // Stay within the same source and decode budget. Keep a small
                                // match if there is no sharper alternative for this shape.
                                if(hero?image.PixelWidth>=300&&image.PixelHeight>=128:
                                    image.PixelWidth>=80&&image.PixelHeight>=80)return image;
                                if(thumbnail==null||image.PixelWidth*image.PixelHeight>thumbnail.PixelWidth*thumbnail.PixelHeight)
                                    thumbnail=image;
                                continue;
                            }
                            if(spare==null||(hero?image.PixelWidth>spare.PixelWidth:image.PixelHeight>spare.PixelHeight))spare=image;
                        }catch(Exception ex){if(Game.DiskFault(ex))throw;}
                    }
                }catch(Exception ex){if(Game.DiskFault(ex)){Stopped=true;throw;}}
                if(thumbnail!=null)return thumbnail;
                if(attempts>=8)break;
            }
            if(Stopped)return null;
            if(hero){
                if(spare!=null)return PosterBanner(spare,small);
                // Only use an icon as a small accent. Never stretch it across a banner.
                if(game.Launcher==null||game.Launcher.Store!="GOG"&&game.Launcher.Store!="Ubisoft")return null;
                var icon=Load(game,false);
                return icon==null?null:PosterBanner(icon,small);
            }
            if(spare!=null||game.Deferred)return spare;
            try{return GameIcon(game);}
            catch(Exception ex){if(Game.DiskFault(ex)){Stopped=true;throw;}return null;}
        }
        // A portrait filling the entire header would show only a narrow strip.
        // Keep the cover intact on the right, with room for the title and
        // buttons on the left. Use the cover's own colors as the background.
        static BitmapSource PosterBanner(BitmapSource cover,bool small=false){
            int width=small?540:1120,height=small?192:320;
            double scale=Math.Min(1.5,Math.Min((small?140.0:244.0)/cover.PixelWidth,(small?155.0:252.0)/cover.PixelHeight));
            var poster=new TransformedBitmap(cover,new ScaleTransform(scale,scale));
            int w=poster.PixelWidth,h=poster.PixelHeight,left=(small?width/2:width*3/4)-w/2,top=(height-h)/2;
            var src=new byte[w*h*4];poster.CopyPixels(src,w*4,0);
            var pixels=new byte[width*height*4];
            int[] upper={0,0,0},lower={0,0,0};
            for(int i=0;i<src.Length;i+=4)
                for(int c=0;c<3;c++)(i<src.Length/2?upper:lower)[c]+=src[i+c];
            for(int y=0;y<height;y++){
                int py=y-top;
                for(int x=0;x<width;x++){
                    int px=x-left,dst=(y*width+x)*4;
                    bool inside=px>=0&&px<w&&py>=0&&py<h;
                    bool edge=!inside&&px>=-1&&px<=w&&py>=-1&&py<=h;
                    int index=inside?(py*w+px)*4:0;
                    double glow=1.0-.8*Math.Abs(x-width*(small?.5:.75))/width;
                    for(int c=0;c<3;c++){
                        double average=(upper[c]*(1.0-y/(double)height)+lower[c]*(y/(double)height))*2/(w*h);
                        double wash=(28-c*6+average*.62)*glow;
                        pixels[dst+c]=(byte)Math.Min(255,inside?src[index+c]+wash*(1-src[index+3]/255.0):edge?wash+44:wash);
                    }
                    pixels[dst+3]=255;
                }
            }
            var output=BitmapSource.Create(width,height,96,96,PixelFormats.Pbgra32,null,pixels,width*4);
            output.Freeze();return output;
        }
        // Detach completely from compressed bytes, file and icon handles before dispatch.
        static BitmapSource Copy(BitmapSource source){
            var converted=new FormatConvertedBitmap(source,PixelFormats.Pbgra32,null,0);
            int stride=converted.PixelWidth*4;
            var pixels=new byte[stride*converted.PixelHeight];
            converted.CopyPixels(pixels,stride,0);
            var output=BitmapSource.Create(converted.PixelWidth,converted.PixelHeight,96,96,PixelFormats.Pbgra32,null,pixels,stride);
            output.Freeze();
            return output;
        }
        static BitmapSource Decode(string file,bool hero,bool small=false){
            // Never pass a URL, application, or an unbounded stream to the decoder.
            byte[] bytes;
            using(var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete)){
                long size=stream.Length;
                if(size<24||size>5000000)return null;
                bytes=new byte[(int)size];
                for(int pos=0;pos<bytes.Length;){
                    int n=stream.Read(bytes,pos,bytes.Length-pos);if(n==0)return null;pos+=n;
                }
            }
            using(var input=new MemoryStream(bytes,false)){
                const BitmapCreateOptions opts=BitmapCreateOptions.IgnoreColorProfile|BitmapCreateOptions.PreservePixelFormat;
                BitmapDecoder decoder;
                if(bytes[0]==137&&bytes[1]==80&&bytes[2]==78&&bytes[3]==71)
                    decoder=new PngBitmapDecoder(input,opts,BitmapCacheOption.None);
                else if(bytes[0]==66&&bytes[1]==77)
                    decoder=new BmpBitmapDecoder(input,opts,BitmapCacheOption.None);
                else if(bytes[0]==255&&bytes[1]==216&&bytes[2]==255)
                    decoder=new JpegBitmapDecoder(input,opts,BitmapCacheOption.None);
                // EGL v2 can cache AVIF under a .jpg name. Ask Windows for a
                // decoder only for recognized image formats, never by extension.
                else if(System.Text.Encoding.ASCII.GetString(bytes,4,8)=="ftypavif"||
                    System.Text.Encoding.ASCII.GetString(bytes,0,4)=="RIFF"&&System.Text.Encoding.ASCII.GetString(bytes,8,4)=="WEBP")
                    decoder=BitmapDecoder.Create(input,opts,BitmapCacheOption.None);
                else if(bytes[0]==0&&bytes[1]==0&&bytes[2]==1&&bytes[3]==0&&bytes[4]<=24&&bytes[5]==0)
                    decoder=new IconBitmapDecoder(input,opts,BitmapCacheOption.None);
                else return null;
                var frame=decoder.Frames.OrderByDescending(f=>f.PixelWidth).FirstOrDefault();
                if(frame==null)return null;
                int w=frame.PixelWidth,h=frame.PixelHeight;
                if(w<32||h<32||w>6144||h>6144||w*h>12582912||w>5*h||h>5*w)return null;
                double scale=Math.Min(1,Math.Min((small?560.0:hero?1440.0:144)/w,(small?320.0:hero?900.0:216)/h));
                BitmapSource source=frame;
                if(scale<1)source=new TransformedBitmap(frame,new ScaleTransform(scale,scale));
                return Copy(source);
            }
        }
    }
}
