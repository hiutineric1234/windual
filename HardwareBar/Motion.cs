using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace HardwareBar
{
    internal sealed partial class Toolbar
    {
        readonly Timer hoverFrames=new Timer{Interval=16};
        readonly Stopwatch hoverTime=new Stopwatch();
        Item previousHover=Item.None;
        void MoveHighlight(Item next)
        {
            if(next==hover)return;
            previousHover=hover;hover=next;
            if(Theme.Animate)
            {
                hoverTime.Restart();
                hoverFrames.Start();
            }
            else {previousHover=Item.None;hoverTime.Reset();}
            Invalidate();
        }
        void HoverFrame(object sender,EventArgs e)
        {
            if(hoverTime.ElapsedMilliseconds>=155 || !Theme.Animate || !Visible)
            {
                hoverTime.Reset();hoverFrames.Stop();previousHover=Item.None;
            }
            Invalidate();
        }
        float HoverFraction {get{return hoverTime.IsRunning?TimerArt.Phase(hoverTime.ElapsedMilliseconds/155d):1f;}}
    }

    internal sealed partial class Flyout
    {
        readonly Timer transition=new Timer{Interval=16};
        readonly Stopwatch elapsedTransition=new Stopwatch();
        float slide;
        bool fading;
        void PlayTransition(int direction,bool opening=false)
        {
            if(closed || !Visible || !Theme.Animate){FinishTransition();return;}
            fading=opening;
            int shift=Theme.Current.Motion==2 && search==null?direction*10:0;
            slide=shift;
            if(opening || Theme.Current.Motion==1)Opacity=opening?.18:.78;
            elapsedTransition.Restart();transition.Start();
            fromSlide=shift;fromOpacity=Opacity;
        }
        float fromSlide;
        double fromOpacity=1;
        void TransitionFrame(object sender,EventArgs args)
        {
            if(closed)return;
            double fraction=elapsedTransition.Elapsed.TotalMilliseconds/(fading?165:140);
            if(fraction>=1 || !Theme.Animate || !Visible){FinishTransition();return;}
            double progress=1-Math.Pow(1-fraction,3);
            slide=fromSlide*(float)(1-progress);
            if(fromOpacity<1)Opacity=fromOpacity+(1-fromOpacity)*progress;
            Invalidate();
        }
        void FinishTransition()
        {
            if(!transition.Enabled && slide==0 && Opacity==1)return;
            elapsedTransition.Reset();transition.Stop();
            if(closed || IsDisposed)return;
            slide=0;Opacity=1;ApplyGlass();Invalidate();
        }
        static void Border(Graphics g,Rectangle r,float radius,Color color,float width=1)
        {
            using(var pen=new Pen(color,width))
            using(var shape=Strip.Round(r.X+.5f,r.Y+.5f,r.Width-1,r.Height-1,radius))g.DrawPath(pen,shape);
        }
        void DrawHeader(Graphics g,int h)
        {
            int radius=Math.Max(1,outlineRadius);
            using(var tint=new LinearGradientBrush(new Rectangle(0,0,W,104),
                Color.FromArgb(25,Blue),Color.FromArgb(0,Blue),LinearGradientMode.Vertical))
            using(var shape=Strip.Round(0,0,W,Math.Min(h,104),radius))g.FillPath(tint,shape);
            Border(g,new Rectangle(0,0,W,h),radius,Theme.Current.Glass?Color.FromArgb(69,Ink):Theme.Mix(Strip.Base,Blue,.22f));
            int start=history.Count==0?15:46;
            var emblem=new Rectangle(start,11,33,33);
            Fill(g,emblem,11,Theme.Mix(Strip.Base,Blue,.14f));
            Border(g,emblem,11,Color.FromArgb(38,Blue));
            Symbol(g,glyph,emblem,17,Blue);
            int end=Refreshable?W-115:W-81;
            int titleWidth=end-start-42;
            float size=TextWidth(g,title,19)>titleWidth?16:19;
            Label(g,title,new Rectangle(start+41,0,titleWidth,54),size,Ink);
        }
    }

    // Match the Windows menu to the bar without changing its keyboard handling.
    internal sealed class BarMenuRenderer : ToolStripProfessionalRenderer
    {
        internal static ContextMenuStrip CreateMenu()
        {
            return new ContextMenuStrip{Renderer=new BarMenuRenderer(),ShowImageMargin=true,
                BackColor=Theme.Surface,ForeColor=Color.White,ShowItemToolTips=true};
        }
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            e.Graphics.Clear(Theme.Surface);
        }
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using(var pen=new Pen(Theme.Track))
                e.Graphics.DrawRectangle(pen,0,0,e.ToolStrip.Width-1,e.ToolStrip.Height-1);
        }
        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e){}
        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            using(var p=new Pen(Theme.Track))e.Graphics.DrawLine(p,9,e.Item.Height/2,e.Item.Width-9,e.Item.Height/2);
        }
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if(!e.Item.Selected || !e.Item.Enabled)return;
            var s=e.Graphics.Save();
            e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            using(var shape=Strip.Round(4,1,e.Item.Width-8,e.Item.Height-2,6))
            using(var fill=new SolidBrush(Theme.Marked))e.Graphics.FillPath(fill,shape);
            e.Graphics.Restore(s);
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor=!e.Item.Enabled?Theme.Mix(Theme.Surface,Color.White,.55f):e.Item.Selected?Theme.Accent:Color.White;
            base.OnRenderItemText(e);
        }
        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor=Theme.Accent;base.OnRenderArrow(e);
        }
        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            int x=e.ImageRectangle.Left+e.ImageRectangle.Width/2,y=e.Item.Height/2;
            var s=e.Graphics.Save();e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            using(var pen=new Pen(Theme.Accent,2f){LineJoin=LineJoin.Round,StartCap=LineCap.Round,EndCap=LineCap.Round})
                e.Graphics.DrawLines(pen,new[]{new Point(x-5,y),new Point(x-1,y+4),new Point(x+6,y-4)});
            e.Graphics.Restore(s);
        }
    }
}
