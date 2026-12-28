using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace HardwareBar
{
    // Windows exposes packaged applications alongside Start menu shortcuts.
    // This class runs only on the catalogue and icon workers.
    internal static class ShellApps
    {
        static readonly Regex Id=new Regex(@"\A[a-zA-Z0-9.-]+_[a-zA-Z0-9]+![a-zA-Z0-9._-]+\z",
            RegexOptions.CultureInvariant);
        internal static bool ValidId(string id)
        {return !String.IsNullOrEmpty(id) && id.Length<=256 && Id.IsMatch(id);}

        static object Shell(object target,string member,params object[] args)
        {
            return target.GetType().InvokeMember(member,BindingFlags.InvokeMethod|BindingFlags.GetProperty,
                null,target,args);
        }
        static void Release(object value)
        {
            if(value!=null && Marshal.IsComObject(value))Marshal.ReleaseComObject(value);
        }
        internal static void AddPackages(List<FoundApp> list)
        {
            object shell=null,folder=null,items=null;
            try
            {
                shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application",true));
                folder=Shell(shell,"NameSpace","shell:AppsFolder");
                items=Shell(folder,"Items");
                int n=Math.Min(4096,Convert.ToInt32(Shell(items,"Count")));
                var ids=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for(int i=0;i<n;i++)
                {
                    object item=null;
                    try
                    {
                        item=Shell(items,"Item",i);
                        var id=Shell(item,"Path") as string;
                        if(!ValidId(id) || !ids.Add(id))continue;
                        string label=Shell(item,"Name") as string;
                        if(String.IsNullOrWhiteSpace(label) || label.Any(Char.IsControl))continue;
                        list.Add(new FoundApp(label,null,null,false,id));
                    }
                    catch(Exception){/* A package was removed while enumerating. */}
                    finally{Release(item);}
                }
            }
            catch(Exception){/* Explorer can be unavailable. Keep local shortcuts. */}
            finally{Release(items);Release(folder);Release(shell);}
        }
        [ComImport,Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ImageFactory
        {
            [PreserveSig]int GetImage(Size size,uint flags,out IntPtr bitmap);
        }
        [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern int SHCreateItemFromParsingName(string path,IntPtr bind,ref Guid id,
            [MarshalAs(UnmanagedType.Interface)]out ImageFactory obj);
        [DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr obj);

        internal static Bitmap Icon(FoundApp app)
        {
            try
            {
                if(app.Package!=null)return PackageIcon(app.Package);
                var path=app.Target??app.Program;
                var icon=path==null?null:ShortcutIcon.Load(path);
                if(app.Program!=null)icon=ShortcutIcon.Detail(app.Program,icon);
                if(icon==null && app.Window!=null)icon=AppWindows.IconFor(app.Window);
                return icon;
            }
            catch(Exception){return null;}
        }
        static Bitmap PackageIcon(string package)
        {
            if(!ValidId(package))return null;
            ImageFactory factory=null;
            IntPtr h=IntPtr.Zero;
            try
            {
                var iid=typeof(ImageFactory).GUID;
                if(SHCreateItemFromParsingName(@"shell:AppsFolder\"+package,IntPtr.Zero,ref iid,out factory)!=0 ||
                   factory==null || factory.GetImage(new Size(80,80),4,out h)!=0 || h==IntPtr.Zero)return null;
                // Preserve Explorer's premultiplied alpha on transparent icons.
                using(var source=Image.FromHbitmap(h))
                {
                    var area=new Rectangle(Point.Empty,source.Size);
                    var pixels=source.LockBits(area,ImageLockMode.ReadOnly,PixelFormat.Format32bppRgb);
                    try
                    {
                        // Clone can share the borrowed Scan0 allocation. The
                        // icon must still be valid after unlocking, deleting
                        // the shell bitmap and handing it to another thread.
                        var copy=new Bitmap(area.Width,area.Height,PixelFormat.Format32bppPArgb);
                        try
                        {
                            var dst=copy.LockBits(area,ImageLockMode.WriteOnly,copy.PixelFormat);
                            try
                            {
                                var row=new byte[area.Width*4];
                                for(int y=0;y<area.Height;y++)
                                {
                                    Marshal.Copy(IntPtr.Add(pixels.Scan0,y*pixels.Stride),row,0,row.Length);
                                    Marshal.Copy(row,0,IntPtr.Add(dst.Scan0,y*dst.Stride),row.Length);
                                }
                            }
                            finally{copy.UnlockBits(dst);}
                            return copy;
                        }
                        catch{copy.Dispose();throw;}
                    }
                    finally{source.UnlockBits(pixels);}
                }
            }
            finally
            {
                if(h!=IntPtr.Zero)DeleteObject(h);
                Release(factory);
            }
        }
    }
}
