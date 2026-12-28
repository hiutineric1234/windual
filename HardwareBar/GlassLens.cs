using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace HardwareBar
{
    // One UI-thread cache. Only build a new edge when geometry or style changes.
    // The centre is transparent, so the labels are drawn once at native DPI.
    internal static class GlassLens
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate int Render(IntPtr pixels,UIntPtr bytes,int width,int height,float radius,float scale,int accent,int secondary,int material);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate int Composite(IntPtr source,UIntPtr sourceBytes,int sourceWidth,int sourceHeight,UIntPtr stride,
            int x,int y,IntPtr pixels,UIntPtr bytes,int width,int height,float radius,float scale,
            int accent,int secondary,int material,int flags,int coverage);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate int Overlay(IntPtr pixels,UIntPtr bytes,int width,int height,float radius,float scale,
            int accent,int secondary,int material,int flags,int color,int density,int reflection);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern IntPtr LoadLibraryEx(string file,IntPtr reserved,int flags);
        [DllImport("kernel32.dll",CharSet=CharSet.Ansi,ExactSpelling=true)]
        static extern IntPtr GetProcAddress(IntPtr dll,string name);
        const int Budget=12*1024*1024;
        static readonly IntPtr module=Load();
        static readonly Render renderer=Bind("windual_lens_v1",typeof(Render)) as Render;
        static readonly Composite composite=Bind("windual_lens_v2",typeof(Composite)) as Composite;
        static readonly Overlay overlay=Bind("windual_overlay_v1",typeof(Overlay)) as Overlay;
        internal static bool Available {get{return renderer!=null;}}
        internal static bool CanRefract {get{return composite!=null;}}
        internal static bool CanOverlay {get{return overlay!=null;}}
        sealed class Entry
        {
            public Bitmap Image;
            public int Accent,Secondary,Material;
            public float Radius,Scale;
            public int Bytes;
        }
        static readonly List<Entry> cache=new List<Entry>();
        static int used;
        static IntPtr Load()
        {
            try
            {
                // Load our exact sibling and resolve its dependencies only
                // in that folder or System32, never via the working directory.
                string file=Path.Combine(Windual.Root,"Luma","windual_glass.dll");
                if(!File.Exists(file))return IntPtr.Zero;
                return LoadLibraryEx(file,IntPtr.Zero,0x100|0x800);
            }
            catch(EntryPointNotFoundException){return IntPtr.Zero;}
            catch(BadImageFormatException){return IntPtr.Zero;}
            catch(ArgumentException){return IntPtr.Zero;}
        }
        static Delegate Bind(string name,Type type)
        {
            try
            {
                if(module==IntPtr.Zero)return null;
                var fn=GetProcAddress(module,name);
                return fn==IntPtr.Zero?null:Marshal.GetDelegateForFunctionPointer(fn,type);
            }
            catch(EntryPointNotFoundException){return null;}
            catch(BadImageFormatException){return null;}
            catch(ArgumentException){return null;}
        }

        // DWM supplies the live backdrop. This is a thin optical layer at
        // device resolution, independent of wallpaper or display position.
        internal static Bitmap Layer(Size size,float radius,float scale,StyleColors p,
            int material,int flags,Color color,int density,int reflection)
        {
            if(!CanOverlay || size.Width<1 || size.Height<1 || size.Width>16384 || size.Height>16384 ||
                (long)size.Width*size.Height>1048576 || density<0 || density>255 || reflection<0 || reflection>255)return null;
            var bitmap=new Bitmap(size.Width,size.Height,PixelFormat.Format32bppPArgb);
            bool ok=false;
            try
            {
                var data=bitmap.LockBits(new Rectangle(Point.Empty,size),ImageLockMode.WriteOnly,bitmap.PixelFormat);
                try
                {
                    ok=data.Stride==size.Width*4 && overlay(data.Scan0,(UIntPtr)(data.Stride*size.Height),
                        size.Width,size.Height,radius*scale,scale,p.Accent.ToArgb(),p.Secondary.ToArgb(),
                        material,flags,color.ToArgb(),density,reflection)==1;
                }
                finally{bitmap.UnlockBits(data);}
                return ok?bitmap:null;
            }
            finally{if(!ok)bitmap.Dispose();}
        }

        // Lock only for the duration of this call. The input is never the
        // surface being painted, and no native pointer survives UnlockBits.
        internal static Bitmap Tile(Bitmap source,Rectangle site,float radius,float scale,
            StyleColors p,int material,int flags,int coverage)
        {
            if(!CanRefract || source==null || source.PixelFormat!=PixelFormat.Format32bppArgb ||
                site.Width<1 || site.Height<1 || site.Width>source.Width || site.Height>source.Height ||
                site.X<0 || site.Y<0 || site.X>source.Width-site.Width || site.Y>source.Height-site.Height ||
                (long)site.Width*site.Height>1048576 || (long)source.Width*source.Height>40000000)return null;
            var image=new Bitmap(site.Width,site.Height,PixelFormat.Format32bppPArgb);
            bool ok=false;
            try
            {
                var src=source.LockBits(new Rectangle(Point.Empty,source.Size),ImageLockMode.ReadOnly,source.PixelFormat);
                try
                {
                    var dst=image.LockBits(new Rectangle(Point.Empty,image.Size),ImageLockMode.WriteOnly,image.PixelFormat);
                    try
                    {
                        ok=src.Stride>=source.Width*4 && dst.Stride==site.Width*4 &&
                            composite(src.Scan0,(UIntPtr)checked(src.Stride*source.Height),source.Width,source.Height,(UIntPtr)src.Stride,
                                site.X,site.Y,dst.Scan0,(UIntPtr)(dst.Stride*site.Height),site.Width,site.Height,radius*scale,
                                scale,p.Accent.ToArgb(),p.Secondary.ToArgb(),material,flags,coverage)==1;
                    }
                    finally{image.UnlockBits(dst);}
                }
                finally{source.UnlockBits(src);}
                return ok?image:null;
            }
            finally{if(!ok)image.Dispose();}
        }

        internal static Bitmap Edge(int width,int height,float radius,float scale,StyleColors p,int material)
        {
            if(!Available || width<1 || height<1 || width>16384 || height>16384 || width*height>Budget/4)return null;
            int a=p.Accent.ToArgb(), b=p.Secondary.ToArgb();
            for(int i=0;i<cache.Count;i++)
            {
                var v=cache[i];
                if(v.Image.Width!=width || v.Image.Height!=height || v.Accent!=a || v.Secondary!=b ||
                    v.Radius!=radius || v.Scale!=scale || v.Material!=material)continue;
                if(i>0){cache.RemoveAt(i);cache.Insert(0,v);}
                return v.Image;
            }
            int bytes=width*height*4;
            var image=new Bitmap(width,height,PixelFormat.Format32bppPArgb);
            bool ok;
            var data=image.LockBits(new Rectangle(0,0,width,height),ImageLockMode.WriteOnly,image.PixelFormat);
            try
            {
                ok=data.Stride==width*4 &&
                    renderer(data.Scan0,(UIntPtr)bytes,width,height,radius,scale,a,b,material)==1;
            }
            finally{image.UnlockBits(data);}
            if(!ok){image.Dispose();return null;}
            while(used+bytes>Budget || cache.Count>=24)
            {
                int last=cache.Count-1;
                var v=cache[last];
                used-=v.Bytes;cache.RemoveAt(last);v.Image.Dispose();
            }
            cache.Insert(0,new Entry{Image=image,Bytes=bytes,Radius=radius,Scale=scale,
                Accent=a,Secondary=b,Material=material});
            used+=bytes;
            return image;
        }
        internal static void Draw(Graphics g,Rectangle target,float radius,float scale)
        {
            if(!Theme.Current.Glass || !WindowsGlass.Transparency || !Available)return;
            // Align with physical pixels even at 85% toolbar zoom or fractional DPI.
            var corners=new[]{new Point(target.Left,target.Top),new Point(target.Right,target.Bottom)};
            using(var transform=g.Transform)transform.TransformPoints(corners);
            var p=corners[0];
            var bitmap=Edge(corners[1].X-p.X,corners[1].Y-p.Y,radius*scale,scale,ColorStyles.Current,Theme.Current.Material);
            if(bitmap==null)return;
            var state=g.Save();
            g.ResetTransform();
            g.DrawImageUnscaled(bitmap,p.X,p.Y);
            g.Restore(state);
        }
    }
}
