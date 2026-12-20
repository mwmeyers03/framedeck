using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

static partial class RendererFG {
    // A release hint only. Never use version resources to approve a binary or a port.
    internal sealed class StockProbe {
        internal readonly int Number;
        internal readonly bool Portable;
        readonly bool found,custom;
        internal bool DifferentProfile {get{return Portable||custom;}}

        internal sealed class Stamp {
            internal string Product,Description,Company,Original,Internal,FileTag,ProductTag;
            internal Version FileNumber,ProductNumber;
            internal bool Portable,Custom;
        }
        StockProbe(Stamp v,bool redirected){
            custom=redirected;
            if(v==null||v.Product!="Lichii"||v.Description!="Lichii"||v.Company!="Lichii Emulator Project"||
               v.Original!="lichii.exe"||v.Internal!="lichii.exe")return;
            found=true;Portable=v.Portable;custom=redirected||v.Custom;
            if(v.FileNumber==null)return;
            int n=v.FileNumber.Major;
            string tag="build-"+n.ToString(CultureInfo.InvariantCulture);
            if(n>0&&n<=65535&&v.FileNumber==new Version(n,0,0,0)&&v.ProductNumber==v.FileNumber&&
               v.FileTag==tag&&v.ProductTag==tag)Number=n;
        }
        internal string Describe(int activeBuild){
            string note=!found?"Standard Lichii version unavailable.":Number==0?"Standard Lichii has no confirmed release number.":
                activeBuild<=0?"Standard Lichii build "+Number+".":
                Number==activeBuild?"Standard Lichii and 4× share build "+Number+".":
                Number>activeBuild?"Standard Lichii is newer (build "+Number+"). 4× stays on build "+activeBuild+" until a compatible update is verified.":
                "Standard Lichii build "+Number+" · 4× build "+activeBuild+".";
            if(activeBuild<=0)return note;
            if(Portable)return note+" Standard Lichii uses its adjacent user folder. The 4× preview uses the Windows roaming library, so games and saves may differ.";
            if(custom)return note+" A roaming override is set. The 4× preview ignores it, so games and saves may differ.";
            return note;
        }
        // Stock Lichii ignores relative overrides. Its managed sibling removes
        // this variable entirely. Compare the roots without accessing either.
        internal static bool RedirectsRoaming(string value,string standard){
            if(String.IsNullOrWhiteSpace(value))return false;
            value=value.Replace('/','\\');
            if(!System.Text.RegularExpressions.Regex.IsMatch(value,@"\A(?:[a-zA-Z]:\\|\\\\[^\\])"))return false;
            return !String.Equals(value.TrimEnd('\\'),(standard??"").Replace('/','\\').TrimEnd('\\'),
                StringComparison.OrdinalIgnoreCase);
        }
        internal static StockProbe Read(string path){
            string value=Environment.GetEnvironmentVariable("EDEN_APPDATA_ROAMING");
            bool redirected=!String.IsNullOrWhiteSpace(value)&&RedirectsRoaming(value,
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData,Environment.SpecialFolderOption.DoNotVerify));
            if(String.IsNullOrWhiteSpace(path))return new StockProbe(null,redirected);
            return Read(path,FourRoot,Inspect,redirected);
        }
        internal static StockProbe Read(string path,string managedRoot,Func<string,Stamp> inspect,bool redirected=false){
            try{
                if(LaunchPadApps.StandardRenderer(path,managedRoot))return new StockProbe(inspect(path),redirected);
            }catch(Win32Exception ex){
                var io=new IOException("Cannot read Lichii metadata.",unchecked((int)0x80070000)|ex.NativeErrorCode);
                if(Game.DiskFault(io))throw io;
            }catch(IOException ex){if(Game.DiskFault(ex))throw;}
            catch(UnauthorizedAccessException){}
            catch(System.Security.SecurityException){}
            catch(ArgumentException){}
            catch(NotSupportedException){}
            return new StockProbe(null,redirected);
        }
        static Stamp Inspect(string path){
            if(new DriveInfo(Path.GetPathRoot(path)).DriveType!=DriveType.Fixed)return null;
            string parent=Path.GetDirectoryName(path);
            Game.CheckPath(parent);
            var blocked=FileAttributes.Directory|FileAttributes.System|FileAttributes.Offline|FileAttributes.ReparsePoint;
            if((File.GetAttributes(path)&blocked)!=0)return null;
            using(var file=File.OpenRead(path))
            using(var reader=new BinaryReader(file)){
                Compare.FileId id;
                var actual=new StringBuilder(1024);
                uint count=GetFinalPathNameByHandle(file.SafeFileHandle,actual,1024,0);
                if(count==0||!Compare.GetFileInformationByHandle(file.SafeFileHandle,out id))
                    throw new Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error());
                if(count>=1024||!String.Equals(actual.ToString(),@"\\?\"+path,StringComparison.OrdinalIgnoreCase)||
                   id.links!=1||((FileAttributes)id.attributes&blocked)!=0||!Game.X64(reader,false))return null;
                // Hold the executable read-only while inspecting VERSIONINFO. Check the folder
                // entry alone. No enumeration, profile parsing or executable launch.
                var v=FileVersionInfo.GetVersionInfo(path);
                bool portable=false;
                try{portable=(File.GetAttributes(Path.Combine(parent,"user"))&FileAttributes.Directory)!=0;}
                catch(FileNotFoundException){}
                CheckFourPaths(new[]{file});
                return new Stamp{
                    Product=v.ProductName,Description=v.FileDescription,Company=v.CompanyName,
                    Original=v.OriginalFilename,Internal=v.InternalName,FileTag=v.FileVersion,ProductTag=v.ProductVersion,
                    FileNumber=new Version(v.FileMajorPart,v.FileMinorPart,v.FileBuildPart,v.FilePrivatePart),
                    ProductNumber=new Version(v.ProductMajorPart,v.ProductMinorPart,v.ProductBuildPart,v.ProductPrivatePart),
                    Portable=portable,Custom=false
                };
            }
        }
    }
}
