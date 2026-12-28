using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace HardwareBar
{
    internal sealed partial class Strip
    {
        // Retain only geometry. The previous strip's app images can be released
        // immediately even while the remaining icons ease into their new slots.
        readonly Dictionary<Item,int> movement=new Dictionary<Item,int>();
        readonly HashSet<Item> arriving=new HashSet<Item>();
        readonly Dictionary<string,int> position=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        int trayShift,trayStretch;
        int mark=-1,oldMark=-1;
        internal Shortcut ActiveOverflow {get;private set;}
        string Key(Cell cell)
        {
            if(cell.Kind==Item.Tools)return ":tools";
            if(cell.Kind==Item.Search)return ":search";
            if(cell.Kind==Item.MoreShortcuts)return ":overflow";
            if(cell.Kind<Item.FirstPin)return null;
            var pin=pins[(int)cell.Kind-(int)Item.FirstPin];
            return pin.App!=null?pin.App.Key:pin.Target;
        }
        int Middle(Cell c){return Vertical?c.Y+c.H/2:c.X+c.W/2;}
        void IdentifyApps()
        {
            foreach(var cell in Cells)
            {
                string key=Key(cell);
                if(key==null)continue;
                position[key]=Middle(cell);
                if(cell.Kind>=Item.FirstPin)
                {
                    var app=pins[(int)cell.Kind-(int)Item.FirstPin].App;
                    if(app!=null && app.Active)mark=Middle(cell);
                }
                if(cell.Kind==Item.MoreShortcuts)
                    for(int i=VisiblePins;i<pins.Count;i++)
                        if(pins[i].App!=null && pins[i].App.Active)
                        {
                            mark=Middle(cell);ActiveOverflow=pins[i];break;
                        }
            }
        }
        internal bool StartFrom(Strip old)
        {
            if(old==null || old.Vertical!=Vertical || old.Docked!=Docked)return false;
            trayShift=old.trayPosition-trayPosition;
            trayStretch=old.trayLength-trayLength;
            oldMark=old.mark;
            if(ActiveOverflow!=null && ActiveOverflow!=old.ActiveOverflow)arriving.Add(Item.MoreShortcuts);
            foreach(var cell in Cells)
            {
                int before;
                var key=Key(cell);
                if(key==null)continue;
                if(!old.position.TryGetValue(key,out before))arriving.Add(cell.Kind);
                else if(before!=Middle(cell))movement[cell.Kind]=before-Middle(cell);
            }
            return trayShift!=0 || trayStretch!=0 || movement.Count>0 || arriving.Count>0 || oldMark!=mark;
        }
        float Travel(Cell c,float phase)
        {
            int delta;
            return phase>=1 || !movement.TryGetValue(c.Kind,out delta)?0:delta*(1-phase);
        }
        internal static float Ease(double seconds)
        {
            double t=Math.Max(0,Math.Min(1,seconds/.235));
            return (float)(1-Math.Pow(1-t,3));
        }
        void DrawActiveMark(Graphics g,float phase)
        {
            if(mark<0)return;
            float center=oldMark<0?mark:oldMark+(mark-oldMark)*phase;
            float half=oldMark<0?4+6*phase:10+4*(float)Math.Sin(phase*Math.PI);
            float line=Vertical?(edgeMode==BarEdge.Right?17:Width-20):LogicalHeight-6;
            if(Vertical)Fill(g,Blue,line,center-half,3,half*2,1.5f);
            else Fill(g,Blue,center-half,line,half*2,3,1.5f);
        }
        static void FourTiles(Graphics g,float x,float y,float size)
        {
            float gap=size*.10f,tile=(size-gap)/2,r=Math.Max(1,tile*.31f);
            Color[] colors={Theme.Mix(Blue,Ink,.3f),Mint,Gold,Blue};
            for(int i=0;i<4;i++)
            {
                float dx=i%2==0?-1:1,dy=i<2?-1:1;
                var snapshot=g.Save();
                g.TranslateTransform(x+dx*(gap+tile)*.5f,y+dy*(gap+tile)*.5f);
                Fill(g,colors[i],-tile/2,-tile/2,tile,tile,r);
                g.Restore(snapshot);
            }
        }
        internal static void AppIcon(Graphics g,Shortcut pin,float size,bool resting=true)
        {
            float r=size/2;
            if(pin.Icon!=null)
            {
                using(var transform=g.Transform)
                {
                    // The desktop zoom can be fractional even on a 96 DPI
                    // screen. Round the final box once in device coordinates.
                    int pixels=Math.Max(1,(int)Math.Round(size*transform.Elements[0]));
                    var dest=new Rectangle((int)Math.Round(transform.OffsetX-pixels*.5f),
                        (int)Math.Round(transform.OffsetY-pixels*.5f),pixels,pixels);
                    var image=resting?pin.SizedIcon(pixels):pin.Icon;
                    var state=g.Save();
                    g.ResetTransform();
                    if(image.Size==dest.Size)g.DrawImageUnscaled(image,dest.Location);
                    else
                    {
                        g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode=PixelOffsetMode.Half;
                        g.DrawImage(image,dest,0,0,image.Width,image.Height,GraphicsUnit.Pixel);
                    }
                    g.Restore(state);
                }
                return;
            }
            if(pin.Script)
            {
                Fill(g,Color.FromArgb(38,82,112),-r,-r*.84f,size,size*.84f,r*.38f);
                using(var pen=Stroke(Mint,Math.Max(1.6f,size*.066f)))
                {
                    Line(g,pen,-r*.50f,-r*.33f,-r*.14f,0,-r*.5f,r*.33f);
                    g.DrawLine(pen,.06f*r,r*.34f,.53f*r,r*.34f);
                }
                return;
            }
            Color[] colors={Blue,Mint,Violet,Gold};
            var tint=colors[pin.Label.Length==0?0:pin.Label[0]%4];
            Fill(g,tint,-r,-r,size,size,Math.Max(2,size*.29f));
            Label(g,pin.Badge,0,0,size*.57f,Base,true,true);
        }
        internal static float TapLift(float t)
        {
            if(t<=0 || t>=1)return 0;
            float v=1-t;
            return 6.75f*t*v*v;
        }
        void ShelfButton(Graphics g,Cell cell,Item item,float hot,bool opened,bool down,
            Countdown timer,bool paused,float phase,float tap)
        {
            var pin=item>=Item.FirstPin?pins[(int)item-(int)Item.FirstPin]:null;
            var app=pin==null?null:pin.App;
            bool active=opened || (app!=null && app.Active) || (item==Item.MoreShortcuts && ActiveOverflow!=null);
            bool full=Theme.Current.Motion==2 && Theme.Animate;
            float enter=arriving.Contains(item)?phase:1;
            float cx=cell.W/2f,cy=cell.H/2f;
            float width=Vertical?52:cell.W-6,height=cell.H-(Vertical?5:8);
            float bounce=full?TapLift(tap):0f;
            int alpha=(int)((active?43:0)+(down?45:0)+hot*38+45*(1-tap)*(1-tap));
            if(alpha>0)
            {
                Fill(g,Color.FromArgb(alpha,Blue),cx-width/2,cy-height/2,width,height,Theme.Current.Rounded?11:4);
                LightRim(g,cx-width/2,cy-height/2,width,height,11,hot,down);
                if(active)using(var pen=new Pen(Color.FromArgb(58,Blue)))
                using(var shape=Round(cx-width/2,cy-height/2,width,height,Theme.Current.Rounded?11:4))
                    g.DrawPath(pen,shape);
            }
            // The toolbox button stays at its anchor while the panel opens.
            // Press and hover use the background instead of moving the icon.
            if(item==Item.Tools)full=false;
            float lift=full && !down?(hot+bounce)*(Vertical?3f:1.5f):0;
            float pop=full?(1-.28f*(1-enter)+.095f*(float)Math.Sin(enter*Math.PI)):1;
            float zoom=full?(1+hot*.14f)*(down?.9f:1-.10f*(1-tap)+.15f*bounce):1;
            float size=Math.Min((Vertical?37.5f:Docked?28:24)*Theme.Current.IconSize/100f*pop*zoom,
                Math.Min(width-3,height-(Vertical?3:0)));
            float x=cx+(Vertical?(edgeMode==BarEdge.Right?-lift:lift):0),y=cy-(Vertical?0:lift);
            if(item==Item.Tools)
            {
                FourTiles(g,x,y,size*.83f);
                if(timer!=null && timer.Active)
                {
                    var color=timer.Finished?Gold:Blue;
                    float edge=Vertical?20:cell.W-5;
                    float length=timer.Finished?20:Math.Max(3,25*(1-timer.Remaining));
                    if(Vertical)Fill(g,color,edge,cy-length/2,3,length,1.5f);
                    else Fill(g,color,cx-length/2,cell.H-6,length,3,1.5f);
                }
                if(paused)
                {
                    Fill(g,Gold,cx+4,cy+3,14,14,7);
                    using(var brush=new SolidBrush(Base)){
                        g.FillRectangle(brush,cx+8,cy+7,2,6);
                        g.FillRectangle(brush,cx+12,cy+7,2,6);
                    }
                }
                return;
            }
            if(item==Item.MoreShortcuts)
            {
                int extra=pins.Count-VisiblePins;
                string count=extra>99?"99+":"+"+extra;
                if(ActiveOverflow==null)
                {
                    Label(g,count,x,y,(extra>9?13:16)*zoom,Blue,true,true);
                    return;
                }
                // Focus may be in overflow. Keep every pin under the same
                // pointer and preview the active app on the list button.
                var state=g.Save();
                g.TranslateTransform(x-3,y-2);
                AppIcon(g,ActiveOverflow,Math.Min(size,(Vertical?27:23)*pop),enter>=1 && hot==0 && tap>=1 && !down);
                g.Restore(state);
                float w=extra>9?24:18,bx=cx+(Vertical?11:6),by=cy+7;
                Fill(g,Base,bx-w/2-1,by-8,w+2,16,8);
                Fill(g,Theme.Mix(Blue,Ink,.22f),bx-w/2,by-7,w,14,7);
                Label(g,count,bx,by,10,Base,true,true);return;
            }
            var saved=g.Save();
            g.TranslateTransform(x,y);
            AppIcon(g,pin,size,enter>=1 && hot==0 && tap>=1 && !down);
            g.Restore(saved);
            if(app==null)return;
            if(app.Windows.Length>0 && !app.Active)
            {
                var dot=app.Minimized?Color.FromArgb(145,Sub):Ink;
                if(Vertical)Fill(g,dot,edgeMode==BarEdge.Right?17:cell.W-20,cy-2,3,4,1.5f);
                else Fill(g,dot,cx-2,cell.H-6,4,3,1.5f);
            }
            if(app.Windows.Length>1)
            {
                float bx=cx+(Vertical?17:12),by=cy+(Vertical?11:7);
                Fill(g,Base,bx-9,by-9,18,18,9);
                Fill(g,Theme.Mix(Blue,Ink,.22f),bx-7.5f,by-7.5f,15,15,7.5f);
                Label(g,app.Windows.Length>9?"9+":app.Windows.Length.ToString(),bx,by,10.5f,Base,true,true);
            }
            else if(app.Origin==ShelfApp.Source.Frequent)
            {
                float bx=cx+(Vertical?18:13),by=cy-(Vertical?12:8);
                Fill(g,Base,bx-6,by-6,12,12,6);
                using(var star=new SolidBrush(Gold))
                    g.FillPolygon(star,new[]{new PointF(bx,by-5),new PointF(bx+1.6f,by-1.6f),new PointF(bx+5,by),
                        new PointF(bx+1.6f,by+1.6f),new PointF(bx,by+5),new PointF(bx-1.6f,by+1.6f),
                        new PointF(bx-5,by),new PointF(bx-1.6f,by-1.6f)});
            }
        }
    }
}
