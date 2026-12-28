using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace HardwareBar
{
    internal static class ShortcutIcon
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct FileInfo
        {
            public IntPtr Icon;
            public int Index;
            public uint Attributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string TypeName;
        }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern UIntPtr SHGetFileInfoW(string path, uint attrs, out FileInfo result, uint size, uint flags);
        [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern int SHDefExtractIconW(string file,int index,uint flags,out IntPtr large,IntPtr small,uint size);
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
        [DllImport("ole32.dll")] static extern int CoInitializeEx(IntPtr reserved, uint mode);
        [DllImport("ole32.dll")] static extern void CoUninitialize();

        // Read shortcut metadata only. Never call Resolve, execute a verb or save the link.
        [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int size, IntPtr find, uint flags);
            // Unused slots in the native interface preceding GetIconLocation.
            void GetIDList(); void SetIDList(); void GetDescription(); void SetDescription();
            void GetWorkingDirectory(); void SetWorkingDirectory();
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder value, int size); void SetArguments();
            void GetHotkey(); void SetHotkey(); void GetShowCmd(); void SetShowCmd();
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int size, out int index);
        }

        static bool Local(string path)
        {
            if (String.IsNullOrWhiteSpace(path)) return false;
            path = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"')).Replace('/', '\\');
            if (path.Length < 3 || path[1] != ':' || path[2] != '\\' || path.IndexOf(':', 2) >= 0) return false;
            var kind = new DriveInfo(path.Substring(0, 3)).DriveType;
            if (kind != DriveType.Fixed && kind != DriveType.Removable && kind != DriveType.CDRom) return false;
            var ext = Path.GetExtension(path);
            return !ext.Equals(".url", StringComparison.OrdinalIgnoreCase) &&
                   !ext.Equals(".website", StringComparison.OrdinalIgnoreCase);
        }

        internal static bool LocalProgram(string file)
        {
            try{return Local(file) && file.EndsWith(".exe",StringComparison.OrdinalIgnoreCase);}
            catch(Exception){return false;}
        }
        // Only associate a plain application shortcut with a running program.
        // A link with arguments might start a different workspace or web app.
        internal static string ProgramFor(string target)
        {
            if(LocalProgram(target))return Environment.ExpandEnvironmentVariables(target);
            if(String.IsNullOrEmpty(target) || !target.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase))return null;
            bool initialized=false;
            object link=null;
            try
            {
                if(!Local(target))return null;
                initialized=CoInitializeEx(IntPtr.Zero,0)>=0;
                link=Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046")));
                ((IPersistFile)link).Load(target,0);
                var data=(IShellLinkW)link;
                var value=new StringBuilder(2048);
                data.GetArguments(value,value.Capacity);
                if(value.Length!=0)return null;
                data.GetPath(value,value.Capacity,IntPtr.Zero,4);
                var path=Environment.ExpandEnvironmentVariables(value.ToString());
                return LocalProgram(path) && File.Exists(path)?Path.GetFullPath(path):null;
            }
            catch(Exception){return null;}
            finally
            {
                if(link!=null)Marshal.ReleaseComObject(link);
                if(initialized)CoUninitialize();
            }
        }
        static bool LocalShortcut(string file)
        {
            object link = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046")));
            try
            {
                ((IPersistFile)link).Load(file, 0);
                var data = (IShellLinkW)link;
                var path = new StringBuilder(260);
                data.GetPath(path, path.Capacity, IntPtr.Zero, 4); // SLGP_RAWPATH
                if (!Local(path.ToString()) || path.ToString().EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
                    return false;
                int index;
                path.Clear();
                data.GetIconLocation(path, path.Capacity, out index);
                return path.Length == 0 || Local(path.ToString());
            }
            finally { Marshal.ReleaseComObject(link); }
        }

        // A window can use a different icon from the program file (for
        // example, a site shortcut). Keep that identity if it differs.
        internal static bool SameArtwork(Bitmap first,Bitmap second)
        {
            const int side=10;
            using(var a=Fit(first,side))
            using(var b=Fit(second,side))
            {
                long diff=0,weight=0;
                for(int y=0;y<side;y++)
                for(int x=0;x<side;x++)
                {
                    var p=a.GetPixel(x,y);
                    var q=b.GetPixel(x,y);
                    int overlap=Math.Min(p.A,q.A);
                    weight+=Math.Max(p.A,q.A);
                    diff+=Math.Abs(p.A-q.A)*300L+overlap*(Math.Abs(p.R-q.R)+Math.Abs(p.G-q.G)+Math.Abs(p.B-q.B));
                }
                return weight>0 && diff<weight*85;
            }
        }

        internal static Bitmap Fit(Bitmap source,int side)
        {
            var copy=new Bitmap(side,side,PixelFormat.Format32bppPArgb);
            try
            {
                using(var g=Graphics.FromImage(copy))
                using(var edge=new ImageAttributes())
                {
                    g.CompositingMode=CompositingMode.SourceCopy;
                    edge.SetWrapMode(WrapMode.TileFlipXY);
                    g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode=PixelOffsetMode.Half;
                    g.DrawImage(source,new Rectangle(0,0,side,side),0,0,source.Width,source.Height,GraphicsUnit.Pixel,edge);
                }
                return copy;
            }
            catch{copy.Dispose();throw;}
        }

        // This is called only on the icon worker, once for a new app. Never
        // replace an app-specific window icon with a generic executable icon.
        internal static Bitmap Detail(string path,Bitmap current)
        {
            IntPtr handle=IntPtr.Zero;
            Bitmap candidate=null;
            bool use=false;
            try
            {
                if(!LocalProgram(path) || (current!=null && current.Width>=64) || !File.Exists(path))
                    return current;
                if(SHDefExtractIconW(path,0,0,out handle,IntPtr.Zero,96)!=0 || handle==IntPtr.Zero)return current;
                using(var icon=Icon.FromHandle(handle))candidate=icon.ToBitmap();
                if(current!=null && (candidate.Width<=current.Width || !SameArtwork(current,candidate)))return current;
                if(current!=null)current.Dispose();
                use=true;
                return candidate;
            }
            catch(Exception){return current;}
            finally
            {
                if(!use && candidate!=null)candidate.Dispose();
                if(handle!=IntPtr.Zero)DestroyIcon(handle);
            }
        }

        // Call on the worker. The caller owns the returned bitmap, including after HICON disposal.
        public static Bitmap Load(string target)
        {
            bool initialized = false;
            FileInfo info = new FileInfo();
            Bitmap copy = null;
            try
            {
                if (!Local(target)) return null;
                string path = Path.GetFullPath(Environment.ExpandEnvironmentVariables(target.Trim().Trim('"')));
                if (path.Length >= 260 || (!File.Exists(path) && !Directory.Exists(path))) return null;
                initialized = CoInitializeEx(IntPtr.Zero, 0) >= 0;
                if (path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && !LocalShortcut(path)) return null;
                const uint LargeIcon = 0x100; // SHGFI_ICON | SHGFI_LARGEICON
                if (SHGetFileInfoW(path, 0, out info, (uint)Marshal.SizeOf(typeof(FileInfo)), LargeIcon) == UIntPtr.Zero ||
                    info.Icon == IntPtr.Zero) return null;
                using (Icon shellIcon = Icon.FromHandle(info.Icon))
                using (Bitmap source = shellIcon.ToBitmap())
                {
                    copy=Fit(source,Math.Min(128,source.Width));
                    return copy;
                }
            }
            catch (Exception) { if (copy != null) copy.Dispose(); return null; }
            finally
            {
                if (info.Icon != IntPtr.Zero) DestroyIcon(info.Icon);
                if (initialized) CoUninitialize();
            }
        }
    }
}
