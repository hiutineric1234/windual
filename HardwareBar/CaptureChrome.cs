using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace HardwareBar
{
    internal static class CaptureChrome
    {
        internal static readonly Color Ink=Color.FromArgb(248,247,255),Muted=Color.FromArgb(196,194,216),
            Recording=Color.FromArgb(255,123,143),Dark=Color.FromArgb(23,19,37);
        internal static Color Panel {get{return Theme.Mix(Theme.Surface,Color.FromArgb(32,30,45),.45f);}}
        internal static Color Button {get{return Theme.Mix(Panel,Color.White,.09f);}}
        internal static Color Focus {get{return Theme.Mix(Theme.Accent,Color.White,.12f);}}
        internal static void Smooth(Graphics g)
        {
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
            g.InterpolationMode=InterpolationMode.HighQualityBicubic;
        }
        internal static void Box(Graphics g,Rectangle r,Color color,float radius)
        {
            if(r.Width<1 || r.Height<1)return;
            using(var b=new SolidBrush(color))
            {
                if(radius<=0)g.FillRectangle(b,r);
                else using(var p=Strip.Round(r.X,r.Y,r.Width,r.Height,Math.Min(radius,Math.Min(r.Width,r.Height)/2f)))
                    g.FillPath(b,p);
            }
        }
        internal static void Label(Graphics g,string label,Rectangle r,float size,Color color,
            bool strong=false,bool left=false)
        {
            Text(g,label,r,size,color,strong?"Segoe UI Semibold":"Segoe UI",left);
        }
        internal static void Icon(Graphics g,string code,Rectangle r,float size,Color color)
        {
            Text(g,code,r,size,color,"Segoe MDL2 Assets",false);
        }
        static void Text(Graphics g,string text,Rectangle r,float size,Color color,string family,bool left)
        {
            if(r.Width<1 || r.Height<1)return;
            using(var font=new Font(family,size,FontStyle.Regular,GraphicsUnit.Pixel))
            using(var brush=new SolidBrush(color))
            using(var fmt=new StringFormat{Alignment=left?StringAlignment.Near:StringAlignment.Center,
                LineAlignment=StringAlignment.Center,Trimming=StringTrimming.EllipsisCharacter,FormatFlags=StringFormatFlags.NoWrap})
                g.DrawString(text,font,brush,r,fmt);
        }
        internal static void Chip(Graphics g,Rectangle r,string icon,string label,bool hot,bool active,bool primary)
        {
            Color ink=primary?Dark:active?Focus:Ink;
            var fill=primary?Focus:active?Theme.Mix(Panel,Focus,.20f):Button;
            Box(g,r,hot?Theme.Mix(fill,Color.White,.115f):fill,9);
            if(String.IsNullOrEmpty(label))Icon(g,icon,r,15,ink);
            else if(String.IsNullOrEmpty(icon))Label(g,label,r,13,ink,true);
            else
            {
                Icon(g,icon,new Rectangle(r.X+6,r.Y+1,25,r.Height),14,ink);
                Label(g,label,new Rectangle(r.X+29,r.Y,r.Width-35,r.Height),13,ink,true);
            }
        }
        internal static Point Logical(Point p,float scale)
        {
            return new Point((int)Math.Floor(p.X/scale),(int)Math.Floor(p.Y/scale));
        }
    }
}
