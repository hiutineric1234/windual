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
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern IntPtr LoadLibraryEx(string file,IntPtr reserved,int flags);
        [DllImport("kernel32.dll",CharSet=CharSet.Ansi,ExactSpelling=true)]
        static extern IntPtr GetProcAddress(IntPtr dll,string name);
        const int Budget=12*1024*1024;
        static readonly Render renderer=Load();
        internal static bool Available {get{return renderer!=null;}}
        sealed class Entry
        {
            public Bitmap Image;
            public int Accent,Secondary,Material;
            public float Radius,Scale;
            public int Bytes;
        }
        static readonly List<Entry> cache=new List<Entry>();
        static int used;
        static Render Load()
        {
            try
            {
                // Load our exact sibling and resolve its dependencies only
                // in that folder or System32, never via the working directory.
                string file=Path.Combine(Windual.Root,"Luma","windual_glass.dll");
                if(!File.Exists(file))return null;
                IntPtr dll=LoadLibraryEx(file,IntPtr.Zero,0x100|0x800);
                if(dll==IntPtr.Zero)return null;
                var fn=GetProcAddress(dll,"windual_lens_v1");
                return fn==IntPtr.Zero?null:(Render)Marshal.GetDelegateForFunctionPointer(fn,typeof(Render));
            }
            catch(EntryPointNotFoundException){return null;}
            catch(BadImageFormatException){return null;}
            catch(ArgumentException){return null;}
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
