using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace HardwareBar
{
    // All coordinates here are logical pixels in this bar's own client area.
    // No mouse hook, input synthesis, activation or additional animation timer.
    internal struct PointerLight
    {
        internal float X,Y,Level;
        float tx,ty,target;
        internal static bool Allowed
        {
            get{return Theme.Current.PointerLight && Theme.Current.Glass && WindowsGlass.Transparency && Theme.Animate;}
        }
        internal void Aim(float x,float y,bool inside)
        {
            target=inside?1:0;
            if(!inside)return;
            tx=x;ty=y;
            if(Level<=0){X=x;Y=y;}
        }
        static float Ease(float current,float end,float step,float epsilon)
        {
            float next=current+(end-current)*step;
            return Math.Abs(next-end)<epsilon?end:next;
        }
        internal bool Advance(float ms,bool full)
        {
            ms=Math.Min(80,Math.Max(1,ms));
            float travel=full?1-(float)Math.Exp(-ms/28f):1;
            X=Ease(X,tx,travel,.16f);
            Y=Ease(Y,ty,travel,.16f);
            Level=Ease(Level,target,1-(float)Math.Exp(-ms/(target>0?36:44)),.012f);
            return Level!=target || X!=tx || Y!=ty;
        }
    }

    internal sealed partial class Toolbar
    {
        PointerLight pointer;
        long lightTick;
        void ClearLight()
        {
            pointer=default(PointerLight);
            lightTick=0;
        }
        void TrackLight(Point p,bool inside)
        {
            if(!PointerLight.Allowed || Factor<=0)
            {
                if(pointer.Level>0)Invalidate();
                ClearLight();
                return;
            }
            bool tracking=inside && ClientRectangle.Contains(p);
            pointer.Aim(p.X/Factor,p.Y/Factor,tracking);
            if(lightTick==0)lightTick=Stopwatch.GetTimestamp();
            hoverFrames.Start();
        }
        bool StepLight(bool fullRepaint)
        {
            if(lightTick==0)return false;
            if(!Visible || !PointerLight.Allowed)
            {
                ClearLight();
                if(Visible)Invalidate();
                return false;
            }
            long now=Stopwatch.GetTimestamp();
            float from=layout.Vertical?pointer.Y:pointer.X;
            bool active=pointer.Advance((now-lightTick)*1000f/Stopwatch.Frequency,Theme.Current.Motion==2);
            float to=layout.Vertical?pointer.Y:pointer.X;
            lightTick=active?now:0;
            if(!fullRepaint)
            {
                int start=(int)Math.Floor((Math.Min(from,to)-120)*Factor)-2;
                int end=(int)Math.Ceiling((Math.Max(from,to)+120)*Factor)+2;
                var area=layout.Vertical?new Rectangle(0,start,Width,end-start):new Rectangle(start,0,end-start,Height);
                area.Intersect(ClientRectangle);
                if(area.Width>0 && area.Height>0)Invalidate(area);
            }
            return active;
        }
    }

    internal sealed partial class Strip
    {
        static void LightRim(Graphics g,float x,float y,float width,float height,float radius,float hot,bool pressed)
        {
            if(hot<=0 || !PointerLight.Allowed || width<4 || height<4)return;
            var area=new RectangleF(x+.5f,y+.5f,width-1,height-1);
            float r=Math.Min(Theme.Current.Rounded?radius:4,Math.Min(area.Width,area.Height)/2);
            var bright=Color.FromArgb((int)(hot*(pressed?221:166)),Ink);
            var cool=Color.FromArgb((int)(hot*117),Theme.Secondary);
            using(var shape=Round(area.X,area.Y,area.Width,area.Height,r))
            using(var shine=new LinearGradientBrush(area,bright,cool,pressed?218:38))
            {
                shine.InterpolationColors=new ColorBlend{
                    Colors=new[]{bright,Color.FromArgb((int)(hot*32),Blue),Color.FromArgb((int)(hot*13),Blue),cool},
                    Positions=new[]{0f,.30f,.63f,1f}};
                using(var edge=new Pen(shine,1.25f))g.DrawPath(edge,shape);
            }
        }
        void DrawPointer(Graphics g,PointerLight light,bool pressed)
        {
            if(light.Level<=0 || !PointerLight.Allowed)return;
            float along=Vertical?light.Y:light.X;
            float across=Vertical?light.X:light.Y;
            float thickness=Vertical?Width:LogicalHeight;
            float glow=Math.Min(1,light.Level);
            var state=g.Save();
            // An elliptical band tracks the pointer behind the foreground.
            // The specular edge is strongest on the side nearest the pointer.
            if(!Docked && Theme.Current.Rounded)
                using(var shape=Round(0,0,Width,LogicalHeight,14))g.SetClip(shape,CombineMode.Intersect);
            float span=pressed?64:94;
            float wide=pressed?44:62;
            var ellipse=Vertical?new RectangleF(light.X-wide,light.Y-span,2*wide,2*span):
                new RectangleF(light.X-span,light.Y-wide,2*span,2*wide);
            using(var path=new GraphicsPath())
            {
                path.AddEllipse(ellipse);
                using(var wash=new PathGradientBrush(path))
                {
                    wash.CenterPoint=new PointF(light.X,light.Y);
                    wash.CenterColor=Color.FromArgb((int)(glow*(pressed?93:69)),Theme.Mix(Blue,Ink,.40f));
                    wash.SurroundColors=new[]{Color.FromArgb(0,Blue)};
                    g.FillPath(wash,path);
                }
            }
            for(int side=0;side<2;side++)
            {
                float near=Math.Max(0,Math.Min(1,across/thickness));
                float amount=glow*(.35f+.65f*(side==0?1-near:near));
                float rail=side==0?1:thickness-1;
                var start=Vertical?new PointF(rail,along-108):new PointF(along-108,rail);
                var end=Vertical?new PointF(rail,along+108):new PointF(along+108,rail);
                var clear=Color.FromArgb(0,Theme.Secondary);
                var bright=Color.FromArgb((int)(amount*249),Ink);
                var hue=Color.FromArgb((int)(amount*135),Theme.Secondary);
                using(var gradient=new LinearGradientBrush(start,end,clear,clear))
                {
                    gradient.InterpolationColors=new ColorBlend{Colors=new[]{clear,hue,bright,hue,clear},
                        Positions=new[]{0f,.345f,.50f,.655f,1f}};
                    using(var pen=new Pen(gradient,pressed?2.7f:1.8f))g.DrawLine(pen,start,end);
                }
            }
            g.Restore(state);
        }
    }
}
