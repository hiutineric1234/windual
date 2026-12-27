using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace HardwareBar
{
    // Times are absolute so a dropped frame cannot slow down the animation.
    internal static class TimerArt
    {
        public static readonly Color Finish=Color.FromArgb(110,235,196);
        public static float Phase(double value)
        {
            float t=(float)Math.Max(0,Math.Min(1,value));
            return t*t*(3-2*t);
        }
        public static void Emblem(Graphics g,float x,float y,float radius,double seconds)
        {
            var state=g.Save();
            g.TranslateTransform(x,y);
            g.ScaleTransform(radius/23,radius/23);
            float draw=Phase(seconds/.48);
            float sweep=Phase((seconds-.12)/.95);
            float mark=Phase((seconds-.29)/.34);
            if(sweep>0 && sweep<1)
            {
                float wave=24+17*sweep;
                using(var ripple=new Pen(Color.FromArgb((int)(150*(1-sweep)),Finish),1.6f))
                    g.DrawEllipse(ripple,-wave,-wave,wave*2,wave*2);
            }
            using(var brush=new SolidBrush(Color.FromArgb(28,Finish)))
                g.FillEllipse(brush,-23,-23,46,46);
            using(var guide=new Pen(Color.FromArgb(46,Finish),2.3f))
                g.DrawEllipse(guide,-22,-22,44,44);
            if(draw>0)
            using(var gradient=new LinearGradientBrush(new Rectangle(-22,-22,44,44),Theme.Accent,Finish,50f))
            using(var ring=new Pen(gradient,2.6f){StartCap=LineCap.Round,EndCap=LineCap.Round})
                g.DrawArc(ring,-22,-22,44,44,-90,360*draw);
            if(mark>0)
            using(var pen=new Pen(Finish,3.4f){StartCap=LineCap.Round,EndCap=LineCap.Round})
            {
                float a=Math.Min(1,mark*3),b=Math.Max(0,(mark*3-1)/2);
                g.DrawLine(pen,-9,0,-9+6*a,6*a);
                if(b>0)g.DrawLine(pen,-3,6,-3+13*b,6-13*b);
            }
            if(seconds>.32 && seconds<1.28)
            {
                for(int i=0;i<10;i++)
                {
                    float t=Phase((seconds-.32-(i%3)*.055)/.80);
                    if(t<=0 || t>=1)continue;
                    float length=(float)(4*Math.Sin(Math.PI*t));
                    float d=25+11*t;
                    double angle=i*Math.PI/5+.17;
                    float c=(float)Math.Cos(angle),s=(float)Math.Sin(angle);
                    using(var pen=new Pen(Color.FromArgb((int)(200*Math.Sin(Math.PI*t)),i%2==0?Finish:Theme.Accent),1.9f)
                        {StartCap=LineCap.Round,EndCap=LineCap.Round})
                        g.DrawLine(pen,c*d,s*d,c*(d+length),s*(d+length));
                }
            }
            g.Restore(state);
        }
    }

    // A nonactivating notice follows the stopwatch, even on a monitor above the primary one.
    internal sealed class TimerNotice : Form
    {
        const int W=292,H=128;
        readonly bool preview,motion;
        readonly string duration;
        readonly Action<bool> respond;
        readonly float scale;
        readonly Rectangle final;
        readonly Stopwatch clock=new Stopwatch();
        readonly Timer frames=new Timer {Interval=16};
        double expires;
        int hover=-1,pressed=-1;
        public readonly Toolbar Bar;
        public TimerNotice(Toolbar bar,PanelAnchor anchor,Rectangle[] avoid,bool sample,int seconds,Action<bool> action,double soundSeconds=0)
        {
            Bar=bar;preview=sample;respond=action;
            motion=Theme.Animate;
            duration=Countdown.DurationText(seconds);
            scale=anchor.Scale;
            AutoScaleMode=AutoScaleMode.None;FormBorderStyle=FormBorderStyle.None;
            ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;
            DoubleBuffered=true;BackColor=Strip.Base;Text=preview?"Timer preview":"Time’s up";
            final=anchor.Avoid(anchor.Fit((int)Math.Round(W*scale),(int)Math.Round(H*scale)),avoid);
            Bounds=final;
            using(var path=Strip.Round(0,0,Width,Height,Math.Max(1,(Theme.Current.Rounded?16:1)*scale)))Region=new Region(path);
            expires=preview?Math.Max(4.2,soundSeconds+.5):10.0;
            if(motion)Opacity=.05;
            frames.Tick+=Frame;
        }
        protected override bool ShowWithoutActivation {get{return true;}}
        protected override CreateParams CreateParams
        {
            // Apply WS_EX_TOPMOST on creation. Setting Form.TopMost during Show can
            // activate the popup and dismiss the timer underneath it on Windows.
            get {var p=base.CreateParams;p.ExStyle|=0x08000088;return p;}
        }
        protected override void WndProc(ref Message m)
        {
            if(m.Msg==0x21){m.Result=new IntPtr(3);return;}
            base.WndProc(ref m);
        }
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);clock.Restart();frames.Start();Frame(null,EventArgs.Empty);
        }
        void Frame(object sender,EventArgs e)
        {
            double t=clock.Elapsed.TotalSeconds;
            if(hover>=0 || pressed>=0)expires=Math.Max(expires,t+1.8);
            if(t>=expires){Close();return;}
            if(motion)
            {
                float open=TimerArt.Phase(t/.21),fade=TimerArt.Phase((expires-t)/.32);
                double alpha=Math.Max(.05,open*fade);
                if(Math.Abs(Opacity-alpha)>.002)Opacity=alpha;
                int top=final.Top+(int)Math.Round((1-open)*6*scale);
                if(Top!=top && top+Height<=Screen.FromRectangle(final).WorkingArea.Bottom)Top=top;
            }
            frames.Interval=motion && (t<1.35 || expires-t<.4)?16:75;
            Invalidate();
            if(Bar!=null && !Bar.IsDisposed && motion && t<1.5 && !preview)Bar.RedrawTimer();
        }
        static void Type(Graphics g,string value,Rectangle r,float size,Color color,bool center=false)
        {
            using(var font=new Font("Segoe UI Semibold",size,GraphicsUnit.Pixel))
            using(var brush=new SolidBrush(color))
            using(var format=new StringFormat{LineAlignment=StringAlignment.Center,
                Alignment=center?StringAlignment.Center:StringAlignment.Near,FormatFlags=StringFormatFlags.NoWrap,
                Trimming=StringTrimming.EllipsisCharacter})g.DrawString(value,font,brush,r,format);
        }
        Rectangle ButtonArea(int action)
        {
            return preview?new Rectangle(14,79,264,35):new Rectangle(14+136*action,79,128,35);
        }
        protected override void OnPaint(PaintEventArgs e){Render(e.Graphics,clock.Elapsed.TotalSeconds);}
        internal void Render(Graphics g,double t)
        {
            g.SmoothingMode=SmoothingMode.AntiAlias;g.TextRenderingHint=TextRenderingHint.ClearTypeGridFit;
            g.ScaleTransform(scale,scale);
            int radius=Theme.Current.Rounded?16:1;
            using(var background=new LinearGradientBrush(new Rectangle(0,0,W,H),Theme.Shade(14),Strip.Base,38f))
            using(var path=Strip.Round(.5f,.5f,W-1,H-1,radius))
            using(var border=new Pen(Color.FromArgb(112,TimerArt.Finish)))
            {
                g.FillPath(background,path);g.DrawPath(border,path);
            }
            TimerArt.Emblem(g,43,40,22,motion?t:2);
            Type(g,preview?"Timer preview":"Time’s up",new Rectangle(82,10,W-92,34),19,Color.White);
            Type(g,duration+" countdown",new Rectangle(82,41,W-93,25),13,Color.FromArgb(190,207,221));
            for(int i=preview?1:0;i<2;i++)
            {
                var r=ButtonArea(i);
                Color fill=i==1?TimerArt.Finish:Theme.Shade(32);
                if(hover==i)fill=ControlPaint.Light(fill,.23f);
                if(pressed==i)fill=ControlPaint.Dark(fill,.1f);
                using(var b=new SolidBrush(fill))
                using(var path=Strip.Round(r.X,r.Y,r.Width,r.Height,8))g.FillPath(b,path);
                Type(g,i==0?"Repeat":preview?"Close preview":"Dismiss",r,14,i==0?Color.White:Strip.Base,true);
            }
            if(motion)
            {
                float length=(W-42)*(float)Math.Max(0,(expires-t)/expires);
                using(var track=new Pen(Theme.Shade(38),2))
                using(var life=new Pen(Color.FromArgb(150,TimerArt.Finish),2))
                {
                    g.DrawLine(track,21,H-7,W-21,H-7);
                    g.DrawLine(life,21,H-7,21+length,H-7);
                }
            }
        }
        int Hit(Point point)
        {
            int x=(int)(point.X/scale),y=(int)(point.Y/scale);
            if(ButtonArea(1).Contains(x,y))return 1;
            return !preview && ButtonArea(0).Contains(x,y)?0:-1;
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            int next=Hit(e.Location);
            if(next==hover)return;
            hover=next;Cursor=hover>=0?Cursors.Hand:Cursors.Default;Invalidate();
        }
        protected override void OnMouseLeave(EventArgs e){hover=-1;Invalidate();}
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if(e.Button!=MouseButtons.Left)return;
            pressed=Hit(e.Location);Invalidate();
        }
        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            if(!Capture)pressed=-1;
            base.OnMouseCaptureChanged(e);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if(e.Button!=MouseButtons.Left)return;
            int action=pressed;pressed=-1;
            if(action<0 || Hit(e.Location)!=action)return;
            Close();
            if(respond!=null)respond(action==0);
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing)frames.Dispose();
            base.Dispose(disposing);
        }
    }
}
