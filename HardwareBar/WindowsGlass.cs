using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace HardwareBar
{
    // The bar and Luma use the same tint and the same DWM transient backdrop.
    // All attributes are scoped to the calling process's own windows.
    internal static class WindowsGlass
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Margins {public int Left,Right,Top,Bottom;}
        [DllImport("dwmapi.dll")] static extern int DwmGetColorizationColor(out uint color,out bool opaque);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window,int key,ref int value,int size);
        [DllImport("dwmapi.dll")] static extern int DwmExtendFrameIntoClientArea(IntPtr window,ref Margins margins);

        internal static Color Base {get;private set;}
        internal static Color Accent {get;private set;}
        internal static bool Transparency {get;private set;}

        static WindowsGlass(){Refresh();}
        internal static bool Refresh()
        {
            var before=Accent;
            var glass=Transparency;
            Color tint=Color.FromArgb(104,0,129);
            try
            {
                uint raw;bool opaque;
                if(DwmGetColorizationColor(out raw,out opaque)==0)
                    tint=Color.FromArgb((int)(raw>>16)&255,(int)(raw>>8)&255,(int)raw&255);
            }
            catch(DllNotFoundException){}
            catch(EntryPointNotFoundException){}
            Base=Theme.Mix(tint,Color.FromArgb(22,21,35),.91f);
            Accent=Theme.Mix(Theme.Mix(tint,Color.FromArgb(247,232,255),.69f),
                Color.FromArgb(204,172,255),.42f);
            try
            {
                Transparency=!SystemInformation.HighContrast && !SystemInformation.TerminalServerSession &&
                    Convert.ToInt32(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                        "EnableTransparency",1))!=0;
            }
            catch(Exception){Transparency=false;}
            return before!=Accent || glass!=Transparency;
        }
        internal static bool Apply(IntPtr window,bool round)
        {
            try
            {
                int dark=1, corner=round?2:1;
                DwmSetWindowAttribute(window,20,ref dark,4); // dark nonclient controls
                DwmSetWindowAttribute(window,33,ref corner,4);
                bool want=Theme.Current.Glass && Transparency;
                int backdrop=want?3:1; // DWMSBT_TRANSIENTWINDOW / DWMSBT_NONE
                bool ok=DwmSetWindowAttribute(window,38,ref backdrop,4)==0 && want;
                int inset=ok?-1:0;
                var margins=new Margins{Left=inset,Right=inset,Top=inset,Bottom=inset};
                if(DwmExtendFrameIntoClientArea(window,ref margins)!=0)ok=false;
                return ok;
            }
            catch(DllNotFoundException){return false;}
            catch(EntryPointNotFoundException){return false;}
        }

        internal static void Background(Graphics g,Rectangle bounds,bool vertical,bool panel,bool native)
        {
            if(bounds.Width<1 || bounds.Height<1)return;
            var cfg=Theme.Current;
            var p=ColorStyles.Current;
            int tint=panel?193:75+cfg.Opacity;
            if(cfg.Material==1)tint-=panel?40:35;
            if(cfg.Material==2)tint+=panel?40:54;
            var first=Theme.Mix(p.Background,p.Glow,panel?.30f:.40f);
            var mid=Theme.Mix(p.Background,p.Accent,panel?.068f:.12f);
            var last=Theme.Mix(p.Background,p.Shade,.38f);
            int alpha=native?tint:255;
            using(var brush=new LinearGradientBrush(bounds,first,last,
                vertical?LinearGradientMode.Vertical:LinearGradientMode.Horizontal))
            {
                brush.InterpolationColors=new ColorBlend{
                    Colors=new[]{Color.FromArgb(alpha,first),Color.FromArgb(alpha,mid),
                        Color.FromArgb(alpha,Theme.Mix(p.Background,p.Accent,.049f)),Color.FromArgb(alpha,last)},
                    Positions=new[]{0f,.38f,.72f,1f}};
                g.FillRectangle(brush,bounds);
            }
            using(var shine=new LinearGradientBrush(bounds,Color.FromArgb(14,Color.White),
                Color.FromArgb(0,Color.White),vertical?LinearGradientMode.Horizontal:LinearGradientMode.Vertical))
                g.FillRectangle(shine,bounds);
        }
    }

    // A WinForms double-buffered DC normally discards alpha. Hand DWM a
    // premultiplied surface instead so the translucent area is just the glass.
    internal sealed class GlassBuffer : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        struct BitmapHeader
        {
            public uint Size;
            public int Width,Height;
            public ushort Planes,Bits;
            public uint Compression,Bytes;
            public int DpiX,DpiY;
            public uint Colors,Important;
        }
        [DllImport("gdi32.dll")]
        static extern int SetDIBitsToDevice(IntPtr dc,int x,int y,uint width,uint height,
            int sourceX,int sourceY,uint start,uint count,IntPtr bits,ref BitmapHeader header,uint usage);
        Bitmap frame;
        bool native;
        internal bool Active {get{return native && Theme.Current.Glass && WindowsGlass.Transparency;}}
        internal void Apply(IntPtr handle,bool rounded)
        {
            native=WindowsGlass.Apply(handle,rounded);
            if(!native)Dispose();
        }
        internal void Draw(Graphics destination,Size size,bool visible,Action<Graphics,bool> paint,Rectangle? dirty=null)
        {
            if(size.Width<=0 || size.Height<=0)return;
            if(!Active || !visible){paint(destination,false);return;}
            bool fresh=frame==null || frame.Size!=size;
            if(fresh)
            {
                Dispose();
                frame=new Bitmap(size.Width,size.Height,PixelFormat.Format32bppPArgb);
            }
            var region=new Rectangle(Point.Empty,size);
            if(!fresh && dirty.HasValue)region.Intersect(dirty.Value);
            if(region.Width<=0 || region.Height<=0)return;
            using(var graphics=Graphics.FromImage(frame))
            {
                graphics.SetClip(region);
                graphics.CompositingMode=CompositingMode.SourceCopy;
                graphics.FillRectangle(Brushes.Transparent,region);
                graphics.CompositingMode=CompositingMode.SourceOver;
                paint(graphics,true);
            }
            var hdr=new BitmapHeader{Size=40,Width=size.Width,Height=-region.Height,Planes=1,Bits=32};
            var data=frame.LockBits(new Rectangle(Point.Empty,size),ImageLockMode.ReadOnly,frame.PixelFormat);
            int lines;
            try
            {
                var dc=destination.GetHdc();
                try
                {
                    var first=IntPtr.Add(data.Scan0,region.Top*data.Stride);
                    lines=SetDIBitsToDevice(dc,region.Left,region.Top,(uint)region.Width,(uint)region.Height,
                        region.Left,0,0,(uint)region.Height,first,ref hdr,0);
                }
                finally{destination.ReleaseHdc(dc);}
            }
            finally{frame.UnlockBits(data);}
            if(lines<=0)paint(destination,false);
        }
        public void Dispose(){if(frame!=null){frame.Dispose();frame=null;}}
    }
}
