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
static class GameArt {
    sealed class Job {
        internal Game Game;
        internal bool Hero;
        internal Action<ImageSource> Ready;
        internal ImageSource Image;
    }
    sealed class Batch {
        internal readonly Dispatcher UI=Dispatcher.CurrentDispatcher;
        internal readonly LinkedList<Job> Waiting=new LinkedList<Job>();
        internal readonly List<Job> Cache=new List<Job>();
        internal Sources Files;
        internal Job Active;
        internal Action Halt;
    }
    static Batch batch;
    internal static void Stop(){
        if(batch!=null)batch.Files.Stopped=true;
        batch=null;
    }
    internal static void Configure(IEnumerable<string> drives,Action halt){
        Stop();
        if(drives==null)return;
        batch=new Batch{Files=new Sources(drives),Halt=halt};
    }
    internal static ImageSource Read(Game g,bool hero,Action<ImageSource> ready=null){
        var b=batch;
        if(b==null||b.Files.Stopped||!b.UI.CheckAccess()||!b.Files.Allowed(g))return null;
        var match=b.Cache.FirstOrDefault(x=>x.Game==g&&x.Hero==hero);
        if(match!=null){b.Cache.Remove(match);b.Cache.Add(match);return match.Image;}
        var job=b.Active;
        if(job==null||job.Game!=g||job.Hero!=hero)job=b.Waiting.FirstOrDefault(x=>x.Game==g&&x.Hero==hero);
        if(job==null){
            job=new Job{Game=g,Hero=hero};
            if(b.Waiting.Count>=256)b.Waiting.RemoveLast();
            if(hero)b.Waiting.AddFirst(job);else b.Waiting.AddLast(job);
        }
        if(ready!=null)job.Ready+=ready;
        Next(b);
        return null;
    }
    static void Next(Batch b){
        if(b!=batch||b.Active!=null||b.Waiting.Count==0||b.Files.Stopped)return;
        var job=b.Active=b.Waiting.First.Value;b.Waiting.RemoveFirst();
        ThreadPool.QueueUserWorkItem(delegate{
            try{job.Image=b.Files.Load(job.Game,job.Hero);}
            catch(Exception ex){if(Game.DiskFault(ex))b.Files.Stopped=true;}
            if(b.UI.HasShutdownStarted)return;
            b.UI.BeginInvoke(DispatcherPriority.Background,new Action(delegate{
                if(b!=batch)return;
                if(b.Files.Stopped){Stop();if(b.Halt!=null)b.Halt();return;}
                b.Active=null;
                if(b.Cache.Count(x=>x.Hero==job.Hero)>=(job.Hero?5:112))
                    b.Cache.Remove(b.Cache.First(x=>x.Hero==job.Hero));
                b.Cache.Add(job);
                var callback=job.Ready;job.Ready=null;
                Next(b);
                if(job.Image!=null&&callback!=null&&b.Files.Allowed(job.Game))callback(job.Image);
            }));
        });
    }

    internal sealed class Sources {
        readonly string[] roots;
        readonly string[] recomp;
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
            return g!=null&&!g.Deferred&&!g.Desktop&&!g.RecompListing&&!g.Ambiguous&&Scoped(g.Root)&&
                (g.Launcher==null||String.Equals(g.Root,g.Launcher.Root,StringComparison.OrdinalIgnoreCase));
        }
        bool Check(string path,bool directory){
            return Scoped(path)&&LauncherIndex.Check(path,directory);
        }
        static readonly Regex Image=new Regex(@"\.(?:jpe?g|png|ico)\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex Hash=new Regex("^[a-fA-F0-9]{32,64}$");
        static readonly string[] Portrait={"library_600x900","cover","portrait","boxart","poster","vertical","thumbnail","thumb","tile","square150x150logo","storelogo","icon"};
        static readonly string[] Wide={"library_hero","hero","banner","background","library_header","header","splashscreen","splash","wide310x150logo","wide","landscape","capsule_616x353","capsule_231x87"};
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
                string stem=Path.GetFileNameWithoutExtension(name).ToLowerInvariant();
                int rank=priorities.IndexOf(stem);
                if(rank>=0)files.Add(new KeyValuePair<int,string>(rank,file));
            }
            foreach(var dir2 in dirs)
                foreach(var file in Named(dir2,hero))files.Add(new KeyValuePair<int,string>(
                    priorities.IndexOf(Path.GetFileNameWithoutExtension(file).ToLowerInvariant()),file));
            foreach(var pair in files.OrderBy(x=>x.Key))yield return pair.Value;
        }
        IEnumerable<string> Steam(Game g,bool hero){
            if(g.Launcher!=null||!Regex.IsMatch(g.AppId??"",@"^[1-9][0-9]{0,9}\z")||!Scoped(g.SteamBase))yield break;
            string dir=Path.Combine(g.SteamBase,@"appcache\librarycache");
            foreach(var file in Named(Path.Combine(dir,g.AppId),hero,true))yield return file;
            if(!Check(dir,true))yield break;
            foreach(var stem in hero?Wide.Take(6):Portrait.Take(1).Concat(new[]{"library_header","header"}))
                yield return Path.Combine(dir,g.AppId+"_"+stem+".jpg");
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
            [DataMember] public string icon {get;set;}
        }
        readonly Dictionary<string,Dictionary<string,ArtItem>> catalogs=new Dictionary<string,Dictionary<string,ArtItem>>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string,ArtItem> CatalogFor(string cache){
            Dictionary<string,ArtItem> index;
            if(catalogs.TryGetValue(cache,out index))return index;
            catalogs[cache]=index=new Dictionary<string,ArtItem>(StringComparer.OrdinalIgnoreCase);
            string path=Path.Combine(cache,@"cache\pc-catalog.json");
            if(!Check(path,false))return index;
            try{
                using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete)){
                    if(file.Length>33554432)return index;
                    var data=(ArtIndex)new DataContractJsonSerializer(typeof(ArtIndex)).ReadObject(file);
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
        IEnumerable<string> Epic(Game g){
            if(g.Launcher==null||g.Launcher.Store!="Epic"||!Regex.IsMatch(g.Launcher.EpicImage??"",@"\A[a-f0-9]{40}\z"))yield break;
            var root=LauncherIndex.EpicHome;
            if(root!=null)yield return Path.Combine(root,@"images\heroes",g.Launcher.EpicImage+".jpg");
        }
        IEnumerable<string> Recomp(Game g,bool hero){
            if(!g.Recomp||!SafePart(g.Launcher.Id)||!Regex.IsMatch(g.Launcher.Id,@"^[a-zA-Z0-9][a-zA-Z0-9_.-]{0,127}\z"))yield break;
            var id=g.Launcher.Id.ToLowerInvariant();
            foreach(var cache in recomp){
                if(!Check(cache,true))continue;
                foreach(string part in new[]{"covers","thumbnails","images",@"cache\covers",@"cache\images",@"cache\thumbnails","cache"}){
                    var dir=Path.Combine(cache,part);
                    if(!Check(dir,true))continue;
                    foreach(string ext in new[]{".png",".jpg",".jpeg"})yield return Path.Combine(dir,id+ext);
                    foreach(var file in Named(Path.Combine(dir,id),hero))yield return file;
                }
            }
            foreach(var cache in recomp){
                ArtItem item;
                if(!CatalogFor(cache).TryGetValue(id,out item)||item==null)continue;
                var urls=hero?new[]{item.hero,item.hero_4k,item.grid,item.cover}:new[]{item.cover,item.grid,item.icon,item.hero};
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
        IEnumerable<string> Nearby(Game g,bool hero){
            if(g.Incomplete||g.Blocked)yield break;
            foreach(string file in Named(g.Root,hero))yield return file;
            foreach(string sub in new[]{"Assets","artwork","images",@"Content\Splash",@"Content\Movies\Splash"}){
                foreach(string file in Named(Path.Combine(g.Root,sub),hero))yield return file;
            }
            if(Scoped(g.Dir)&&g.Dir.StartsWith(g.Root+"\\",StringComparison.OrdinalIgnoreCase))
                foreach(string file in Named(g.Dir,hero))yield return file;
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
                !Scoped(exe)||exe!=g.Exe||exe.Contains("%")||!exe.StartsWith(g.Root+"\\",StringComparison.OrdinalIgnoreCase)||
                !String.Equals(g.Dir,Path.GetDirectoryName(exe),StringComparison.OrdinalIgnoreCase)||
                !OtherStores.RenderName(exe))return false;
            if(g.Launcher!=null&&g.Launcher.Store=="Xbox")return false;
            string relative=exe.Substring(g.Root.Length+1);
            return g.Identified||g.Info.LaunchFiles.Count==1&&
                String.Equals(g.Info.LaunchFiles[0].Replace('/','\\'),relative,StringComparison.OrdinalIgnoreCase);
        }
        BitmapSource GameIcon(Game g){
            string exe=g.Exe;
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
        internal BitmapSource Load(Game game,bool hero){
            if(!Allowed(game))return null;
            int attempts=0;
            BitmapSource spare=null;
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var candidates in new[]{Steam(game,hero),Epic(game),Recomp(game,hero),Xbox(game,hero),Nearby(game,hero)}){
                try{
                    foreach(string file in candidates){
                        if(Stopped)return null;
                        if(attempts>=8)break;
                        if(!seen.Add(file)||!Check(file,false))continue;
                        attempts++;
                        try{
                            var image=Decode(file,hero);
                            if(image==null||hero&&(image.PixelWidth<256||image.PixelHeight<96||
                                String.Equals(Path.GetExtension(file),".ico",StringComparison.OrdinalIgnoreCase)))continue;
                            if(hero?image.PixelWidth>=image.PixelHeight*1.25:image.PixelWidth<=image.PixelHeight*1.25)return image;
                            if(spare==null)spare=image;
                        }catch(Exception ex){if(Game.DiskFault(ex))throw;}
                    }
                }catch(Exception ex){if(Game.DiskFault(ex)){Stopped=true;throw;}}
                if(attempts>=8)break;
            }
            if(Stopped||hero||spare!=null)return Stopped?null:spare;
            try{return GameIcon(game);}
            catch(Exception ex){if(Game.DiskFault(ex)){Stopped=true;throw;}return null;}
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
        static BitmapSource Decode(string file,bool hero){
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
                double scale=Math.Min(1,Math.Min((hero?1440.0:144)/w,(hero?900.0:216)/h));
                BitmapSource source=frame;
                if(scale<1)source=new TransformedBitmap(frame,new ScaleTransform(scale,scale));
                return Copy(source);
            }
        }
    }
}
