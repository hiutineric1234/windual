using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace HardwareBar
{
    internal sealed partial class AppFinder
    {
        // Icons belong to this window. At most one worker reads the current
        // page. A fast typist never queues an icon job for every keystroke.
        readonly Dictionary<string,Bitmap> icons=new Dictionary<string,Bitmap>(StringComparer.OrdinalIgnoreCase);
        readonly object gate=new object();
        FoundApp[] pending;
        bool loading;
        readonly Dictionary<string,Bitmap> delivered=new Dictionary<string,Bitmap>(StringComparer.OrdinalIgnoreCase);

        void StopIcons()
        {
            lock(gate)
            {
                pending=null;
                foreach(var icon in delivered.Values)if(icon!=null)icon.Dispose();
                delivered.Clear();
            }
            foreach(var icon in icons.Values)if(icon!=null)icon.Dispose();
            icons.Clear();
        }
        void ScheduleIcons()
        {
            if(!loadIcons || dead || !IsHandleCreated || !Visible)return;
            var cells=results.Skip(first).Take(PageSize).Where(r=>!icons.ContainsKey(r.Key)).ToArray();
            lock(gate)
            {
                pending=cells;
                if(loading || cells.Length==0)return;
                loading=true;
            }
            FinderThread.Start(LoadIcons);
        }
        void LoadIcons()
        {
            for(;;)
            {
                FoundApp[] page;
                lock(gate)
                {
                    page=pending;pending=null;
                    if(dead || page==null || page.Length==0){loading=false;return;}
                }
                foreach(var item in page)
                {
                    lock(gate)if(dead || pending!=null)break;
                    var icon=ShellApps.Icon(item);
                    lock(gate)
                    {
                        if(dead || delivered.ContainsKey(item.Key))
                        {
                            if(icon!=null)icon.Dispose();
                            continue;
                        }
                        delivered.Add(item.Key,icon);
                    }
                    try{BeginInvoke((Action)ReceiveIcons);}
                    catch(InvalidOperationException){return;}
                }
            }
        }
        void ReceiveIcons()
        {
            if(dead)return;
            lock(gate)
            {
                if(delivered.Count==0)return;
                foreach(var entry in delivered)
                {
                    Bitmap old;
                    if(icons.TryGetValue(entry.Key,out old) && old!=null)old.Dispose();
                    icons[entry.Key]=entry.Value;
                }
                delivered.Clear();
            }
            if(icons.Count>48)
            {
                var visible=results.Skip(first).Take(PageSize).Select(r=>r.Key).ToArray();
                foreach(var key in icons.Keys.Where(k=>!visible.Contains(k)).Take(24).ToArray())
                {
                    if(icons[key]!=null)icons[key].Dispose();
                    icons.Remove(key);
                }
            }
            Invalidate();
        }
        void RoundFill(Graphics g,Rectangle r,float radius,Color fill,Color edge)
        {
            using(var path=Strip.Round(r.X+.5f,r.Y+.5f,r.Width-1,r.Height-1,Math.Min(Px(radius),Math.Min(r.Width,r.Height)/2f)))
            {
                if(fill.A!=0)using(var brush=new SolidBrush(fill))g.FillPath(brush,path);
                if(edge.A!=0)using(var pen=new Pen(edge,Math.Max(1,dpi*.8f)))g.DrawPath(pen,path);
            }
        }
        void Label(Graphics g,string text,Rectangle bounds,float size,Color color,
                   TextFormatFlags align=TextFormatFlags.Left,bool strong=false,string face=null)
        {
            using(var f=new Font(face??(strong?"Segoe UI Semibold":"Segoe UI"),size*dpi,FontStyle.Regular,GraphicsUnit.Pixel))
                TextRenderer.DrawText(g,text,f,bounds,color,align|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix|
                    TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding|TextFormatFlags.SingleLine);
        }
        void PaintApp(Graphics g,FoundApp item,Rectangle r,bool current)
        {
            if(current)RoundFill(g,r,13,Theme.Mix(Theme.Raised,Theme.Accent,.14f),Color.FromArgb(86,Theme.Accent));
            int side=Px(Grid?43:32);
            var box=new Rectangle(Grid?r.X+(r.Width-side)/2:r.X+Px(12),
                Grid?r.Y+Px(16):r.Y+(r.Height-side)/2,side,side);
            Bitmap icon;
            if(icons.TryGetValue(item.Key,out icon) && icon!=null)
            {
                g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode=PixelOffsetMode.HighQuality;
                g.DrawImage(icon,box);
                g.PixelOffsetMode=PixelOffsetMode.Default;
            }
            else
            {
                RoundFill(g,box,Grid?12:9,Theme.Mix(Theme.Raised,Theme.Accent,.19f),Color.Transparent);
                Label(g,StringInfo.GetNextTextElement(item.Title).ToUpperInvariant(),box,Grid?21:16,
                    Theme.Accent,TextFormatFlags.HorizontalCenter,true);
            }
            if(Grid)
            {
                Label(g,item.Title,new Rectangle(r.Left+Px(4),r.Top+Px(62),r.Width-Px(8),Px(25)),
                    13,ink,TextFormatFlags.HorizontalCenter,true);
                if(item.Running)
                using(var dot=new SolidBrush(Theme.Secondary))
                    g.FillEllipse(dot,r.X+r.Width/2-Px(2),r.Bottom-Px(11),Px(4),Px(4));
            }
            else
            {
                int tag=r.Right-Px(128);
                Label(g,item.Title,new Rectangle(box.Right+Px(14),r.Top,tag-box.Right-Px(18),r.Height),16,ink,
                    TextFormatFlags.Left,true);
                Label(g,item.Detail,new Rectangle(tag,r.Y,Px(89),r.Height),12.5f,
                    item.Running?Theme.Secondary:muted,TextFormatFlags.Right);
                if(current)Label(g,"\uE751",new Rectangle(r.Right-Px(34),r.Y,Px(29),r.Height),
                    15,Theme.Accent,TextFormatFlags.HorizontalCenter,false,"Segoe MDL2 Assets");
            }
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics;
            g.Clear(body);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var brush=new SolidBrush(top))g.FillRectangle(brush,0,0,Width,Header);
            using(var pen=new Pen(Theme.Track,Math.Max(1,dpi*.75f)))
                g.DrawLine(pen,Px(17),Header,Width-Px(17),Header);
            using(var pen=new Pen(Theme.Accent,Math.Max(1,2.1f*dpi)))
            {
                pen.StartCap=LineCap.Round;pen.EndCap=LineCap.Round;
                g.DrawEllipse(pen,Px(25),Px(24),Px(20),Px(20));
                g.DrawLine(pen,Px(42),Px(41),Px(50),Px(49));
            }
            var box=ClearBounds;
            if(Query.TextLength==0)
            {
                var key=Rectangle.Inflate(box,-Px(4),-Px(5));
                RoundFill(g,key,7,Color.FromArgb(24,ink),Color.FromArgb(19,ink));
                Label(g,"Esc",key,12,ink,TextFormatFlags.HorizontalCenter);
            }
            else Label(g,"\uE711",box,16,muted,TextFormatFlags.HorizontalCenter,false,"Segoe MDL2 Assets");
            int margin=Px(25),right=Width-margin;
            string hint=installed==null?"Indexing…":Grid && section=="Most used"?"Last 7 days":Grid?"":"↑ ↓   Select      Enter   Open";
            if(!Grid && results.Count>limit)hint=(selected+1)+" / "+results.Count+"      "+hint;
            if(problem!=null || Width<Px(432))hint="";
            Label(g,problem??section,new Rectangle(margin,Header+Px(2),Width-2*margin,Px(39)),
                13.5f,problem==null?muted:Color.FromArgb(255,175,151),TextFormatFlags.Left,true);
            if(hint.Length!=0)Label(g,hint,new Rectangle(Px(167),Header+Px(2),right-Px(167),Px(39)),
                12.5f,muted,TextFormatFlags.Right);
            for(int row=0;row<PageSize;row++)PaintApp(g,results[first+row],ItemBox(row),first+row==selected);
            if(!Grid && results.Count>PageSize && PageSize>0)
            {
                float step=(RowHeight*PageSize)/(float)results.Count;
                float length=Math.Max(Px(12),step*PageSize);
                float y=StartY+(RowHeight*PageSize-length)*first/(results.Count-PageSize);
                using(var pen=new Pen(Color.FromArgb(125,muted),Px(2)))
                    g.DrawLine(pen,Width-Px(7),y,Width-Px(7),y+length);
            }
            RoundFill(g,ClientRectangle,Theme.Current.Rounded?20:3,Color.Transparent,Color.FromArgb(85,ink));
        }
    }

    internal static class FinderThread
    {
        internal static void Start(ThreadStart job)
        {
            var thread=new Thread(job){IsBackground=true,Name="Windual app search"};
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }
    }
}
