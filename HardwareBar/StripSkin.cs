using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace HardwareBar
{
    internal sealed partial class Strip
    {
        readonly BarEdge edgeMode;
        int trayPosition,trayLength;

        Rectangle ShelfRect(int start,int span)
        {
            if(span<=0)return Rectangle.Empty;
            return Vertical?new Rectangle(13,start-3,Width-26,span+6):
                new Rectangle(start-3,3,span+6,LogicalHeight-6);
        }
        bool DrawSurface(Graphics g,bool glassBuffer,float phase,float scale,LiquidGlass texture)
        {
            var area=new Rectangle(0,0,Width,LogicalHeight);
            int start=trayPosition+(int)Math.Round(trayShift*(1-phase));
            int span=trayLength+(int)Math.Round(trayStretch*(1-phase));
            var group=ShelfRect(start,span);
            if(texture!=null && texture.Draw(g,area,ShelfRect(trayPosition,trayLength),group,scale,
                    Docked?LiquidGlass.Kind.Dock:LiquidGlass.Kind.Floating,Vertical))return true;
            if(Theme.Current.Glass)WindowsGlass.Background(g,area,Vertical,false,glassBuffer);
            else using(var brush=new LinearGradientBrush(area,Theme.Mix(Base,Blue,.044f),Base,
                Vertical?LinearGradientMode.Horizontal:LinearGradientMode.Vertical))
                g.FillRectangle(brush,area);
            if(Docked)
            using(var line=new Pen(Theme.Current.Glass?Color.FromArgb(65,Ink):Theme.Mix(Base,Blue,.19f),1))
            {
                if(!Vertical)g.DrawLine(line,0,LogicalHeight-1,Width,LogicalHeight-1);
                else {int x=edgeMode==BarEdge.Right?1:Width-1;g.DrawLine(line,x,0,x,LogicalHeight);}
            }
            if(!Docked)GlassLens.Draw(g,area,Theme.Current.Rounded?14:1,scale);
            if(trayLength<=0 || group.IsEmpty)return false;
            using(var path=Round(group.X,group.Y,group.Width,group.Height,Theme.Current.Rounded?16:5))
            using(var bg=new LinearGradientBrush(group,Color.FromArgb(Theme.Current.Glass?41:20,Blue),Color.FromArgb(Theme.Current.Glass?15:10,Ink),
                Vertical?LinearGradientMode.Vertical:LinearGradientMode.Horizontal))
            using(var outline=new Pen(Color.FromArgb(Theme.Current.Glass?61:31,Blue)))
            {g.FillPath(bg,path);g.DrawPath(outline,path);}
            // Don't allocate one lens for every intermediate animation frame.
            if(phase>=1 || trayStretch==0)GlassLens.Draw(g,group,Theme.Current.Rounded?16:5,scale);
            return false;
        }

        void Highlight(Graphics g,Cell cell,float intensity,bool opened,bool pressed)
        {
            if(cell.Kind==Item.Divider || (intensity<=0 && !opened && !pressed))return;
            bool icon=cell.Kind>Item.Divider && cell.Kind!=Item.Date;
            float inset=Vertical && icon?24:Vertical?5:3;
            int alpha=(int)(intensity*34)+(opened?30:0)+(pressed?32:0);
            float dy=Vertical?2:4;
            Fill(g,Color.FromArgb(alpha,Blue),inset,dy,cell.W-2*inset,cell.H-2*dy,
                Theme.Current.Rounded?10:4);
            LightRim(g,inset,dy,cell.W-2*inset,cell.H-2*dy,10,intensity,pressed);
            if(!opened)return;
            if(Vertical)
            {
                float x=edgeMode==BarEdge.Right?2:cell.W-5;
                Fill(g,Blue,x,(cell.H-17)/2,3,17,1.5f);
            }
            else Fill(g,Blue,(cell.W-17)/2,cell.H-4,17,3,1.5f);
        }
    }
}
