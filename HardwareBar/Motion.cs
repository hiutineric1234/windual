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
        readonly Stopwatch shelfTime=new Stopwatch();
        readonly Stopwatch tapTime=new Stopwatch();
        Item tapped=Item.None;
        Shortcut tappedShortcut;
        Item Tapped
        {
            get{
                if(tappedShortcut==null)return tapped;
                int index=app.Buttons.IndexOf(tappedShortcut);
                return index<0?Item.None:(Item)((int)Item.FirstPin+index);
            }
        }
        float TapPhase {get{return tapTime.IsRunning?Math.Min(1f,tapTime.ElapsedMilliseconds/310f):1f;}}
        void ConfirmTap(Item item,Shortcut link)
        {
            if(!Theme.Animate || (item!=Item.MoreShortcuts && (link==null || link.IsTool)))return;
            tapped=item;tappedShortcut=link;
            tapTime.Restart();hoverFrames.Start();
        }
        float AppPhase {get{return shelfTime.IsRunning?Strip.Ease(shelfTime.Elapsed.TotalSeconds):1f;}}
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
            bool repaint=hoverTime.IsRunning || shelfTime.IsRunning || tapTime.IsRunning;
            if(hoverTime.ElapsedMilliseconds>=155 || !Theme.Animate || !Visible)
            {
                hoverTime.Reset();previousHover=Item.None;
            }
            if(shelfTime.ElapsedMilliseconds>=235 || !Theme.Animate || !Visible)shelfTime.Reset();
            if(tapTime.ElapsedMilliseconds>=310 || !Theme.Animate || !Visible)
            {
                tapTime.Reset();tapped=Item.None;tappedShortcut=null;
            }
            bool movingLight=StepLight(repaint);
            if(!movingLight && !hoverTime.IsRunning && !shelfTime.IsRunning && !tapTime.IsRunning)hoverFrames.Stop();
            if(repaint)Invalidate();
        }
        float HoverFraction {get{return hoverTime.IsRunning?TimerArt.Phase(hoverTime.ElapsedMilliseconds/155d):1f;}}
    }

    internal sealed partial class Flyout
    {
        // A 16 ms WinForms timer can span two 15.6 ms Windows ticks.
        // Use the shorter interval only during the brief tool entrance.
        readonly Timer transition=new Timer{Interval=16};
        readonly Stopwatch elapsedTransition=new Stopwatch();
        float slide;
        bool toolEntrance;
        Point toolStart,toolEnd;
        void PrepareToolEntrance()
        {
            toolEnd=Location;
            toolStart=anchor.ToolOrigin(Bounds);
            toolEntrance=toolStart!=toolEnd;
            if(toolEntrance)Location=toolStart;
        }
        internal static Point ToolPosition(Point start,Point end,double ms)
        {
            double t=Math.Min(1,Math.Max(0,ms/155d));
            // Ease into motion briefly, then settle without overshoot. A
            // late first frame must not fling the panel across the gap.
            double remaining=(1+t)*(1-t)*(1-t);
            return new Point(end.X+(int)Math.Round((start.X-end.X)*remaining),
                end.Y+(int)Math.Round((start.Y-end.Y)*remaining));
        }
        bool fading;
        void PlayTransition(int direction,bool opening=false)
        {
            if(closed || !Visible || !Theme.Animate){FinishTransition();return;}
            fading=opening;
            if(opening && page==Item.Tools && Theme.Current.Motion==2)
            {
                slide=0;
                if(toolEntrance){transition.Interval=12;elapsedTransition.Restart();transition.Start();}
                return;
            }
            transition.Interval=16;
            int shift=Theme.Current.Motion==2 && search==null && page!=Item.Tools?direction*10:0;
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
            double duration=toolEntrance?155:fading?165:140;
            double ms=elapsedTransition.Elapsed.TotalMilliseconds;
            double fraction=ms/duration;
            if(fraction>=1 || !Theme.Animate || !Visible){FinishTransition();return;}
            if(toolEntrance)
            {
                var point=ToolPosition(toolStart,toolEnd,ms);
                if(Location!=point)Location=point;
                return;
            }
            double progress=1-Math.Pow(1-fraction,3);
            slide=fromSlide*(float)(1-progress);
            if(fromOpacity<1)Opacity=fromOpacity+(1-fromOpacity)*progress;
            Invalidate();
        }
        void FinishTransition()
        {
            if(!transition.Enabled && slide==0 && Opacity==1 && !toolEntrance)return;
            elapsedTransition.Reset();transition.Stop();
            if(closed || IsDisposed)return;
            if(toolEntrance)
            {
                toolEntrance=false;
                if(Location!=toolEnd)Location=toolEnd;
                return;
            }
            slide=0;Opacity=1;ApplyGlass();Invalidate();
        }
        static void Border(Graphics g,Rectangle r,float radius,Color color,float width=1)
        {
            using(var pen=new Pen(color,width))
            using(var shape=Strip.Round(r.X+.5f,r.Y+.5f,r.Width-1,r.Height-1,radius))g.DrawPath(pen,shape);
        }
        void DrawHeader(Graphics g,int h,bool liquid)
        {
            int radius=Math.Max(1,outlineRadius);
            if(!liquid)
            {
            using(var tint=new LinearGradientBrush(new Rectangle(0,0,W,104),
                Color.FromArgb(25,Blue),Color.FromArgb(0,Blue),LinearGradientMode.Vertical))
            using(var shape=Strip.Round(0,0,W,Math.Min(h,104),radius))g.FillPath(tint,shape);
            Border(g,new Rectangle(0,0,W,h),radius,Theme.Current.Glass?Color.FromArgb(69,Ink):Theme.Mix(Strip.Base,Blue,.22f));
            }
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
        // ToolStrip normally chooses a display from the proposed menu
        // rectangle. Near the bottom of a stacked monitor that can select the
        // screen underneath the button. Use the anchor's screen throughout.
        internal static Point MenuPosition(Point anchor,Size size,Rectangle work)
        {
            var inner=Rectangle.Inflate(work,-5,-5);
            int x=anchor.X,y=anchor.Y;
            if(x+size.Width>inner.Right)x-=size.Width;
            if(y+size.Height>inner.Bottom)y-=size.Height;
            return new Point(Math.Max(inner.Left,Math.Min(x,inner.Right-size.Width)),
                Math.Max(inner.Top,Math.Min(y,inner.Bottom-size.Height)));
        }
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int w,int h,uint flags);
        static void Locate(ToolStripDropDown menu,Point point)
        {
            // DropDown.Location is recalculated from the owner item on this
            // WinForms runtime. Move only our own menu without activating it.
            if(menu.IsHandleCreated && menu.Visible)
                SetWindowPos(menu.Handle,IntPtr.Zero,point.X,point.Y,0,0,0x15);
        }
        static void FitSubmenus(ToolStripItemCollection items,Rectangle work)
        {
            foreach(ToolStripItem item in items)
            {
                var parent=item as ToolStripMenuItem;
                if(parent==null || !parent.HasDropDownItems)continue;
                var child=parent.DropDown;
                child.Opened+=delegate{
                    if(work.Contains(child.Bounds))return;
                    var area=parent.Owner.Bounds;
                    var point=parent.Owner.PointToScreen(parent.Bounds.Location);
                    point.X=area.Right+child.Width<=work.Right?area.Right:area.Left-child.Width;
                    // Keep the parent row aligned with the submenu so a
                    // horizontal pointer movement can enter it directly.
                    point.Y=Math.Max(work.Top+5,Math.Min(point.Y,work.Bottom-child.Height-5));
                    Locate(child,MenuPosition(point,child.Size,work));
                };
                FitSubmenus(child.Items,work);
            }
        }
        internal static void ShowHere(ContextMenuStrip menu,Point anchor)
        {
            var work=Screen.FromPoint(anchor).WorkingArea;
            var estimate=menu.GetPreferredSize(Size.Empty);
            FitSubmenus(menu.Items,work);
            menu.Opened+=delegate{
                if(!work.Contains(menu.Bounds))Locate(menu,MenuPosition(anchor,menu.Size,work));
            };
            menu.Show(MenuPosition(anchor,estimate,work));
        }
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
