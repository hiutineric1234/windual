using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace HardwareBar
{
    internal static class CapturePixels
    {
        [StructLayout(LayoutKind.Sequential)]
        struct CursorInfo { internal int Size,Flags; internal IntPtr Cursor; internal Point Position; }
        [StructLayout(LayoutKind.Sequential)]
        struct IconInfo { internal int Icon,X,Y; internal IntPtr Mask,Color; }
        [DllImport("user32.dll")]static extern bool GetCursorInfo(ref CursorInfo info);
        [DllImport("user32.dll")]static extern bool GetIconInfo(IntPtr icon,out IconInfo info);
        [DllImport("user32.dll")]static extern bool DrawIconEx(IntPtr dc,int x,int y,IntPtr icon,
            int width,int height,int step,IntPtr brush,int flags);
        [DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr bitmap);

        static void AddCursor(Graphics g,Rectangle area,Rectangle controls)
        {
            var info=new CursorInfo{Size=Marshal.SizeOf(typeof(CursorInfo))};
            IconInfo meta;
            if(!GetCursorInfo(ref info) || info.Flags!=1 || !area.Contains(info.Position)
                || controls.Contains(info.Position) || !GetIconInfo(info.Cursor,out meta))return;
            try
            {
                var dc=g.GetHdc();
                try{DrawIconEx(dc,info.Position.X-area.Left-meta.X,info.Position.Y-area.Top-meta.Y,
                    info.Cursor,0,0,0,IntPtr.Zero,3);}
                finally{g.ReleaseHdc(dc);}
            }
            finally
            {
                if(meta.Mask!=IntPtr.Zero)DeleteObject(meta.Mask);
                if(meta.Color!=IntPtr.Zero)DeleteObject(meta.Color);
            }
        }
        internal static Bitmap Read(Rectangle area,bool cursor,Rectangle controls)
        {
            var shot=new Bitmap(area.Width,area.Height,PixelFormat.Format32bppRgb);
            try
            {
                using(var g=Graphics.FromImage(shot))
                {
                    g.CopyFromScreen(area.Location,Point.Empty,area.Size,CopyPixelOperation.SourceCopy);
                    if(cursor)AddCursor(g,area,controls);
                }
                return shot;
            }
            catch{shot.Dispose();throw;}
        }
        internal static byte[] Encode(Bitmap image,Size output)
        {
            using(image)
            {
                if(image.Size==output)return CaptureGif.Encode(image);
                using(var small=new Bitmap(output.Width,output.Height,PixelFormat.Format32bppRgb))
                {
                    using(var g=Graphics.FromImage(small))
                    using(var attrs=new ImageAttributes())
                    {
                        attrs.SetWrapMode(WrapMode.TileFlipXY);
                        g.InterpolationMode=InterpolationMode.HighQualityBilinear;
                        g.PixelOffsetMode=PixelOffsetMode.Half;
                        g.DrawImage(image,new Rectangle(Point.Empty,output),0,0,image.Width,image.Height,GraphicsUnit.Pixel,attrs);
                    }
                    return CaptureGif.Encode(small);
                }
            }
        }
    }

    // The outline is entirely outside the recorded rectangle. It doesn't
    // intercept clicks, change the active application or appear in the GIF.
    internal sealed class CaptureOutline : Form
    {
        internal CaptureOutline(Rectangle area)
        {
            FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;TopMost=true;
            StartPosition=FormStartPosition.Manual;AutoScaleMode=AutoScaleMode.None;
            Bounds=Rectangle.Inflate(area,2,2);BackColor=CaptureChrome.Recording;
            var region=new Region(ClientRectangle);
            region.Exclude(new Rectangle(2,2,area.Width,area.Height));Region=region;
        }
        protected override bool ShowWithoutActivation {get{return true;}}
        protected override CreateParams CreateParams
        {
            get{var p=base.CreateParams;p.ExStyle|=0x08000000|0x80|0x20;return p;}
        }
    }

    internal sealed class CaptureRecorder : Form
    {
        [DllImport("user32.dll")]static extern bool SetWindowDisplayAffinity(IntPtr window,uint affinity);
        readonly CaptureStudio session;
        readonly Rectangle area;
        readonly Size output;
        readonly Screen display;
        readonly float scale;
        readonly Stopwatch clock=new Stopwatch();
        readonly Timer timer=new Timer{Interval=20};
        readonly List<CaptureFrame> frames=new List<CaptureFrame>();
        readonly CaptureOutline outline;
        Task<byte[]> encoding;
        int capturedAt,totalBytes,next,stopAt=-1,hover=-1;
        bool includeCursor=true,started,limited;
        const int Countdown=2000;
        static readonly Rectangle ActionBox=new Rectangle(205,9,110,38),CancelBox=new Rectangle(322,9,37,38),
            PointerBox=new Rectangle(155,9,43,38);

        internal static Rectangle Place(Rectangle area,Rectangle work,Size size)
        {
            int x=Math.Max(work.Left,Math.Min(area.Left+(area.Width-size.Width)/2,work.Right-size.Width));
            int y=Math.Max(work.Top,Math.Min(area.Top+(area.Height-size.Height)/2,work.Bottom-size.Height));
            int gap=10;
            if(area.Bottom+gap+size.Height<=work.Bottom)y=area.Bottom+gap;
            else if(area.Top-size.Height-gap>=work.Top)y=area.Top-size.Height-gap;
            else if(area.Right+size.Width+gap<=work.Right)x=area.Right+gap;
            else if(area.Left-size.Width-gap>=work.Left)x=area.Left-size.Width-gap;
            else y=work.Top+gap;
            return new Rectangle(x,y,size.Width,size.Height);
        }
        internal CaptureRecorder(CaptureStudio studio,Screen screen,Rectangle source)
        {
            session=studio;area=source;display=screen;
            output=CaptureGif.OutputSize(source.Size);
            Text="Windual · GIF recorder";
            FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;
            AutoScaleMode=AutoScaleMode.None;DoubleBuffered=true;TopMost=true;KeyPreview=true;
            BackColor=CaptureChrome.Panel;
            scale=Math.Min(Host.DpiScale(screen),screen.WorkingArea.Width/380f);
            Bounds=Place(source,screen.WorkingArea,new Size((int)Math.Ceiling(368*scale),(int)Math.Ceiling(56*scale)));
            using(var path=Strip.Round(0,0,Width,Height,14*scale))Region=new Region(path);
            outline=new CaptureOutline(area);
            timer.Tick+=(o,e)=>Tick();
        }
        internal void Present()
        {
            var original=Bounds;
            outline.Show();outline.Bounds=Rectangle.Inflate(area,2,2);
            Show();Bounds=original;Activate();
            // Full-screen regions may leave no room for the stop controls.
            // Only record when they can be left out of the captured image.
            if(area.IntersectsWith(Bounds) && !SetWindowDisplayAffinity(Handle,0x11))
                session.Fail("Windows could not exclude the recording controls. Select a smaller area.");
        }
        internal void StartOrStop()
        {
            if(stopAt>=0)return;
            if(!started){started=true;clock.Start();timer.Start();Invalidate();return;}
            if(clock.ElapsedMilliseconds<Countdown || (frames.Count==0 && encoding==null))
            {session.Cancel();return;}
            stopAt=Math.Min(CaptureGif.MaxMilliseconds,(int)clock.ElapsedMilliseconds-Countdown);
            Tick();
        }
        static bool Same(byte[] a,byte[] b)
        {
            if(a.Length!=b.Length)return false;
            for(int i=0;i<a.Length;i++)if(a[i]!=b[i])return false;
            return true;
        }
        void Tick()
        {
            if(IsDisposed)return;
            try
            {
                int now=(int)clock.ElapsedMilliseconds-Countdown;
                Invalidate();
                if(now<0)return;
                if(now>=CaptureGif.MaxMilliseconds && stopAt<0)stopAt=CaptureGif.MaxMilliseconds;
                if(encoding!=null)
                {
                    if(!encoding.IsCompleted)return;
                    byte[] data=encoding.GetAwaiter().GetResult();encoding=null;
                    if(frames.Count==0 || !Same(frames[frames.Count-1].Bytes,data))
                    {
                        if(totalBytes+data.Length>CaptureGif.ByteLimit && frames.Count>0)
                        {limited=true;stopAt=capturedAt;}
                        else
                        {
                            frames.Add(new CaptureFrame(data,capturedAt));
                            totalBytes+=data.Length;
                        }
                    }
                }
                if(stopAt>=0)
                {
                    timer.Stop();clock.Stop();
                    if(frames.Count==0){session.Cancel();return;}
                    var result=new CaptureDocument(output,frames,stopAt);
                    session.Finish(result,display,limited?"Stopped at the 64 MB recording limit.":"");
                    return;
                }
                if(now<next)return;
                var image=CapturePixels.Read(area,includeCursor,Bounds);
                capturedAt=frames.Count==0?0:now;
                next=now+CaptureGif.Interval;
                // At most one compression job is in flight. Slow encoders
                // lower the frame rate instead of queuing unbounded bitmaps.
                encoding=Task.Run(()=>CapturePixels.Encode(image,output));
            }
            catch(Exception ex){session.Fail("Recording stopped. "+ex.Message);}
        }
        int Hit(Point p)
        {
            p=CaptureChrome.Logical(p,scale);
            return ActionBox.Contains(p)?0:CancelBox.Contains(p)?1:!started && PointerBox.Contains(p)?2:-1;
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            int index=Hit(e.Location);
            if(hover==index)return;
            hover=index;Cursor=hover>=0?Cursors.Hand:Cursors.Default;Invalidate();
        }
        protected override void OnMouseLeave(EventArgs e){hover=-1;Invalidate();}
        protected override void OnMouseClick(MouseEventArgs e)
        {
            if(e.Button!=MouseButtons.Left)return;
            switch(Hit(e.Location))
            {
                case 0:StartOrStop();break;
                case 1:session.Cancel();break;
                case 2:includeCursor=!includeCursor;Invalidate();break;
            }
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys key)
        {
            if(key==Keys.Escape){session.Cancel();return true;}
            if(key==Keys.Enter || key==Keys.Space){StartOrStop();return true;}
            return base.ProcessCmdKey(ref msg,key);
        }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if(e.CloseReason==CloseReason.UserClosing){e.Cancel=true;BeginInvoke((Action)session.Cancel);}
            else base.OnFormClosing(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics;CaptureChrome.Smooth(g);g.ScaleTransform(scale,scale);
            int ms=(int)clock.ElapsedMilliseconds-Countdown;
            bool running=started && ms>=0;
            string heading=!started?"Record GIF":ms<0?"Starting in "+(int)Math.Ceiling(-ms/1000.0)+"…":
                (Math.Min(ms,CaptureGif.MaxMilliseconds)/1000.0).ToString("0.0")+" s  /  15 s";
            CaptureChrome.Box(g,new Rectangle(14,15,10,10),CaptureChrome.Recording,5);
            CaptureChrome.Label(g,heading,new Rectangle(31,5,158,25),14,CaptureChrome.Ink,true,true);
            string detail=!started && hover==2?(includeCursor?"Pointer included":"Pointer hidden"):
                output.Width+" × "+output.Height+(!started?"   ·   15 s":"   ·   GIF");
            CaptureChrome.Label(g,detail,new Rectangle(12,26,175,23),12,CaptureChrome.Muted,false,true);
            if(!started)CaptureChrome.Chip(g,PointerBox,"\uE7C9","",hover==2,includeCursor,false);
            CaptureChrome.Chip(g,ActionBox,running?"\uE71A":started?"\uE72B":"\uE768",
                running?"Stop":started?"Cancel":"Record",hover==0,false,true);
            CaptureChrome.Chip(g,CancelBox,"\uE711","",hover==1,false,false);
            if(running)CaptureChrome.Box(g,new Rectangle(0,53,Math.Min(368,368*ms/CaptureGif.MaxMilliseconds),3),
                CaptureChrome.Recording,0);
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing)
            {
                timer.Dispose();clock.Stop();outline.Dispose();
                // A cancelled recording may finish its last encode off-thread.
                if(encoding!=null)encoding.ContinueWith(t=>{GC.KeepAlive(t.Exception);},
                    TaskContinuationOptions.OnlyOnFaulted);
            }
            base.Dispose(disposing);
        }
    }
}
