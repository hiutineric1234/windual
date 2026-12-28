using System;
using System.Drawing;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace HardwareBar
{
    // Screen coordinates are signed device pixels, including above/left of the main display.
    internal sealed class PanelAnchor
    {
        readonly Rectangle bar, button, work;
        readonly BarEdge edge;
        public readonly float Scale;

        public PanelAnchor(Rectangle bar, Rectangle button, BarEdge edge, Rectangle work, float dpi)
        {
            this.bar=bar; this.button=button; this.edge=edge; this.work=work;
            int available=work.Width-(edge==BarEdge.Top?0:Rectangle.Intersect(bar,work).Width);
            Scale=Math.Min(dpi,Math.Max(.25f,available/380f));
        }

        public Rectangle Fit(int width,int height)
        {
            int gap=(int)Math.Ceiling(8*Scale);
            var inner=Rectangle.Inflate(work,-gap,-gap);
            int x=button.Left+(button.Width-width)/2, y=button.Top+button.Height/2-(int)(30*Scale);
            if(edge==BarEdge.Left) x=bar.Right+gap;
            else if(edge==BarEdge.Right) x=bar.Left-gap-width;
            else
            {
                int below=inner.Bottom-bar.Bottom-gap, above=bar.Top-gap-inner.Top;
                bool down=below>=height || below>=above;
                height=Math.Min(height,Math.Max(1,down?below:above));
                y=down?bar.Bottom+gap:bar.Top-gap-height;
            }
            width=Math.Min(width,inner.Width);
            height=Math.Min(height,inner.Height);
            return new Rectangle(Math.Max(inner.Left,Math.Min(inner.Right-width,x)),
                Math.Max(inner.Top,Math.Min(inner.Bottom-height,y)),width,height);
        }
        // Fit beside the originating button and avoid other open panels on this display.
        public Rectangle Avoid(Rectangle origin,IEnumerable<Rectangle> occupied)
        {
            var others=occupied.Where(r=>r.IntersectsWith(Inner)).Select(r=>Rectangle.Inflate(r,6,6)).ToArray();
            if(!others.Any(r=>r.IntersectsWith(origin)))return origin;
            var xs=new List<int>{origin.X};var ys=new List<int>{origin.Y};
            foreach(var other in others)
            {
                xs.Add(other.Right);xs.Add(other.Left-origin.Width);
                ys.Add(other.Bottom);ys.Add(other.Top-origin.Height);
            }
            Rectangle result=origin;int distance=int.MaxValue;
            foreach(int x in xs)foreach(int yPos in ys)
            {
                var candidate=Clamp(new Rectangle(new Point(x,yPos),origin.Size));
                int delta=Math.Abs(candidate.X-origin.X)+Math.Abs(candidate.Y-origin.Y);
                if(delta>=distance || others.Any(r=>r.IntersectsWith(candidate)))continue;
                result=candidate;distance=delta;
            }
            return result;
        }

        public Rectangle Inner { get{return Rectangle.Inflate(work,-8,-8);} }
        // Move the whole tool window across the gap. Its contents never
        // move relative to their hit targets or cross onto another display.
        internal Point ToolOrigin(Rectangle target)
        {
            int travel=Math.Max(1,(int)Math.Round(7*Scale));
            var p=target.Location;
            if(edge==BarEdge.Right)p.X+=Math.Min(travel,Math.Max(0,bar.Left-target.Right));
            else if(edge==BarEdge.Left)p.X-=Math.Min(travel,Math.Max(0,target.Left-bar.Right));
            else if(target.Top>=bar.Bottom)p.Y-=Math.Min(travel,target.Top-bar.Bottom);
            else if(target.Bottom<=bar.Top)p.Y+=Math.Min(travel,bar.Top-target.Bottom);
            return p;
        }
        public Rectangle Clamp(Rectangle box)
        {
            var area=Inner;
            box.X=Math.Max(area.Left,Math.Min(box.X,area.Right-box.Width));
            box.Y=Math.Max(area.Top,Math.Min(box.Y,area.Bottom-box.Height));
            return box;
        }
    }
}
