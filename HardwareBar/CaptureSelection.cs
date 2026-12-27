using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace HardwareBar
{
    // One frozen surface per display avoids a giant bitmap for staggered
    // monitors and preserves the real pixels on mixed-DPI desktops.
    internal sealed class CaptureSelection : Form
    {
        readonly CaptureStudio session;
        readonly Bitmap frozen;
        readonly float scale;
        internal readonly Screen Display;
        bool dragging,atBottom;
        Point start;
        Rectangle region;
        int hot=-1,pressed=-1;
        internal CaptureSelection(CaptureStudio owner,Screen display,Bitmap snapshot)
        {
            session=owner;Display=display;frozen=snapshot;
            Text="Windual · Select an area";
            AutoScaleMode=AutoScaleMode.None;
            FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;
            StartPosition=FormStartPosition.Manual;
            TopMost=true;KeyPreview=true;DoubleBuffered=true;
            Cursor=Cursors.Cross;Bounds=display.Bounds;
            scale=Math.Min(Host.DpiScale(display),Math.Max(.5f,(display.Bounds.Width-20)/452f));
        }
        internal void Present()
        {
            Bounds=Display.Bounds;Show();Bounds=Display.Bounds;
        }
        Rectangle Bar
        {
            get
            {
                return new Rectangle(((int)(Width/scale)-442)/2,atBottom?(int)(Height/scale)-90:22,442,54);
            }
        }
        Rectangle Button(int i)
        {
            var b=Bar;
            int[] offsets={8,144,272,394},widths={130,122,116,40};
            return new Rectangle(b.X+offsets[i],b.Y+8,widths[i],38);
        }
        int Hit(Point p)
        {
            p=CaptureChrome.Logical(p,scale);
            for(int i=0;i<4;i++)if(Button(i).Contains(p))return i;
            return Bar.Contains(p)?4:-1;
        }
        internal static Rectangle Selection(Point a,Point b,Size limit)
        {
            return Rectangle.Intersect(new Rectangle(Point.Empty,limit),
                Rectangle.FromLTRB(Math.Min(a.X,b.X),Math.Min(a.Y,b.Y),Math.Max(a.X,b.X),Math.Max(a.Y,b.Y)));
        }
        internal Bitmap Extract(Rectangle r){return frozen.Clone(r,PixelFormat.Format32bppRgb);}
        void UpdateDrag(Point p)
        {
            region=Selection(start,p,ClientSize);
            Invalidate();
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if(e.Button==MouseButtons.Right){session.Cancel();return;}
            if(e.Button!=MouseButtons.Left)return;
            Activate();
            pressed=Hit(e.Location);
            if(pressed!=-1)return;
            dragging=true;Capture=true;start=e.Location;UpdateDrag(start);
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if(dragging){UpdateDrag(e.Location);return;}
            int now=Hit(e.Location);
            if(now==hot)return;
            hot=now;
            Cursor=now>=0 && now<4?Cursors.Hand:Cursors.Cross;Invalidate();
        }
        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            if(dragging && !Capture && Control.MouseButtons!=MouseButtons.None)
            {dragging=false;region=Rectangle.Empty;Invalidate();}
            base.OnMouseCaptureChanged(e);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if(e.Button!=MouseButtons.Left)return;
            if(dragging)
            {
                UpdateDrag(e.Location);dragging=false;Capture=false;
                if(region.Width>=2 && region.Height>=2)session.Select(this,region);
                else Invalidate();
                return;
            }
            int which=pressed;pressed=-1;
            if(which!=Hit(e.Location))return;
            if(which==0 || which==1)session.SetMode(which==1);
            if(which==2)session.Select(this,ClientRectangle);
            if(which==3)session.Cancel();
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys key)
        {
            if(key==Keys.Escape){session.Cancel();return true;}
            if(!dragging)
            {
                if(key==Keys.G || key==Keys.S || key==Keys.Tab)
                {session.SetMode(key==Keys.Tab?!session.Gif:key==Keys.G);return true;}
                if(key==Keys.Space){atBottom=!atBottom;Invalidate();return true;}
                if(key==Keys.Enter){session.Select(this,ClientRectangle);return true;}
            }
            return base.ProcessCmdKey(ref msg,key);
        }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if(e.CloseReason==CloseReason.UserClosing){e.Cancel=true;BeginInvoke((Action)session.Cancel);}
            else base.OnFormClosing(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics;
            g.DrawImageUnscaled(frozen,0,0);
            var shade=Color.FromArgb(116,8,8,21);
            if(dragging && !region.IsEmpty)
            {
                var previous=g.Save();
                g.ExcludeClip(region);
                CaptureChrome.Box(g,ClientRectangle,shade,0);g.Restore(previous);
                using(var pen=new Pen(CaptureChrome.Focus,Math.Max(1,scale*2)))
                {
                    pen.Alignment=PenAlignment.Outset;
                    g.DrawRectangle(pen,region);
                }
                CaptureChrome.Smooth(g);g.ScaleTransform(scale,scale);
                var chip=new Rectangle(Math.Max(4,(int)(Math.Min(region.Right,Width-5)/scale)-140),
                    Math.Max(5,(int)(region.Top/scale)-39),140,31);
                if(chip.Y<region.Top/scale && chip.Bottom>region.Top/scale && region.Bottom+42*scale<Height)
                    chip.Y=(int)(region.Bottom/scale)+7;
                CaptureChrome.Box(g,chip,CaptureChrome.Panel,8);
                CaptureChrome.Label(g,region.Width+" × "+region.Height,chip,13,CaptureChrome.Ink,true);
                return;
            }
            CaptureChrome.Box(g,ClientRectangle,shade,0);
            CaptureChrome.Smooth(g);g.ScaleTransform(scale,scale);
            var bar=Bar;
            CaptureChrome.Box(g,Rectangle.Inflate(bar,1,1),Theme.Track,16);
            CaptureChrome.Box(g,bar,CaptureChrome.Panel,15);
            CaptureChrome.Chip(g,Button(0),"\uE722","Screenshot",hot==0,false,!session.Gif);
            CaptureChrome.Chip(g,Button(1),"\uE714","Record GIF",hot==1,false,session.Gif);
            CaptureChrome.Chip(g,Button(2),"\uE7F4","Full screen",hot==2,false,false);
            CaptureChrome.Chip(g,Button(3),"\uE711","",hot==3,false,false);
            var hint=new Rectangle(bar.X+5,bar.Bottom+6,bar.Width-10,27);
            CaptureChrome.Box(g,hint,Color.FromArgb(225,CaptureChrome.Dark),9);
            CaptureChrome.Label(g,"Drag to select   ·   Space moves this bar   ·   Esc cancels",hint,12.5f,CaptureChrome.Ink);
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing)frozen.Dispose();
            base.Dispose(disposing);
        }
    }
}
