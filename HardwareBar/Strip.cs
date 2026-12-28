using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Windows.Forms;

namespace HardwareBar
{
    internal enum Item { Grip, Net, Disk, Ram, Cpu, Gpu, Vram, Heat, Fan, Divider, Bluetooth, Wifi,
                         Display, Sound, Eject, Input, Search, Quick, Date, Microphone, Actions, Clips, Countdown, Appearance, Music, Calculator, None, TopApps,
                         Screenshot, AddShortcut, MoreShortcuts, Tools, Tray, FirstPin=100 }
    internal sealed class Reading
    {
        internal GpuShare[] AppGpu;
        public double Cpu=double.NaN, Ram=double.NaN, Total=double.NaN, Down=double.NaN, Up=double.NaN;
        public double Read=double.NaN, Write=double.NaN, Gpu=double.NaN, Vram=double.NaN, Capacity=double.NaN;
        public double Heat=double.NaN, Fan=double.NaN, Clock=double.NaN;
        public int Level=-1;
        public bool Muted;
        public string Adapter="GPU", Language="EN";
        public static string N(double value, string fmt="0", string unit="")
        { return double.IsNaN(value) || double.IsInfinity(value) ? "–" : value.ToString(fmt, CultureInfo.InvariantCulture)+unit; }
        public static string Speed(double v)
        {
            if (double.IsNaN(v)) return "–";
            string[] units={"B/s","KB/s","MB/s","GB/s"};
            int i=0;
            while (v>=1000 && i<3) { i++; v/=1000; }
            return N(v,v<99.95 && i>0?"0.0":"0",units[i]);
        }
        public string Tip(Item item)
        {
            switch (item)
            {
                case Item.Grip: return "Drag to move   ·   Right-click for options";
                case Item.Net: return "Download   "+Speed(Down)+"\nUpload   "+Speed(Up)+"\nNetwork details";
                case Item.Disk: return "Read   "+Speed(Read)+"\nWrite   "+Speed(Write)+"\nStorage details";
                case Item.Cpu: return Host.CpuName+"\nCPU usage   "+N(Cpu,"0.0","%")+"\nProcessor details";
                case Item.Ram: return "Memory   "+N(Ram,"0.0")+" / "+N(Total,"0.0"," GiB")+"\nMemory details";
                case Item.Gpu: case Item.Vram: case Item.Heat: case Item.Fan:
                    return Adapter+"\nLoad   "+N(Gpu,"0","%")+"     Temperature   "+N(Heat,"0.#"," °C")+
                        "\nVRAM   "+N(Vram,"0.0")+" / "+N(Capacity,"0.0"," GiB")+
                        "\nFan   "+N(Fan,"0"," RPM")+"     Clock   "+N(Clock,"0"," MHz");
                case Item.Tray: return "Show hidden system tray icons";
                case Item.Bluetooth: return "Bluetooth and devices";
                case Item.Wifi: return "Available Wi-Fi networks";
                case Item.Display: return "Display   ·   Brightness, contrast, input and projection";
                case Item.Countdown: return "Countdown timer";
                case Item.Appearance: return "Appearance";
                case Item.Clips: return "Clipboard history";
                case Item.Sound: return "Sound   ·   Speakers, microphone and app mixer   ·   "+(Level<0?"Unavailable":Level+"%"+(Muted?"   Muted":""))+
                       "\nScroll for volume   ·   Middle-click to mute or unmute"+
                       (Theme.Current.OutputA.Length>0 && Theme.Current.OutputB.Length>0?"\nRight-click to switch outputs":"");
                case Item.Eject: return "Safely remove hardware";
                case Item.Input: return "Switch input language";
                case Item.Search: return "Search apps   ·   Most used";
                case Item.Screenshot: return "Take a screenshot   ·   Win + Shift + S";
                case Item.Tools: return "Tools   ·   Capture, timer, clipboard, pin app, music and calculator";
                case Item.AddShortcut: return "Add a tool, app, script, file, folder or website";
                case Item.MoreShortcuts: return "More shortcuts";
                case Item.Quick: return "Toolbar settings";
                case Item.Date: return DateTime.Now.ToLongDateString()+"\nCalendar";
                default: return "";
            }
        }
    }

    // Coordinates are in 96-DPI logical pixels. Rendering and hit testing use the same layout.
    internal sealed partial class Strip
    {
        public const int Height=38;
        internal struct Cell { public Item Kind; public int X,Y,W,H; }
        public readonly List<Cell> Cells=new List<Cell>();
        public int Width, LogicalHeight;
        public readonly bool Docked, Vertical, ShowSeconds;
        readonly IList<Shortcut> pins;
        internal readonly bool GroupTools;
        public int VisiblePins { get; private set; }
        public const int SideWidth=96, TopHeight=42;
        public static Color Base {get{return Theme.Surface;}}
        static Color Blue {get{return Theme.Accent;}}
        static readonly Color Ink=Color.FromArgb(244,248,255), Sub=Color.FromArgb(187,203,223),
            Mint=Color.FromArgb(95,225,194),
            Violet=Color.FromArgb(194,171,255), Gold=Color.FromArgb(255,200,118);
        static readonly bool Chinese=CultureInfo.CurrentCulture.TwoLetterISOLanguageName=="zh";

        public Strip(HashSet<Item> hidden, bool seconds=true, BarEdge edge=BarEdge.Top, int length=0,
                     BarAlignment alignment=BarAlignment.Split,IList<Shortcut> shortcuts=null,bool groupTools=false)
        {
            pins=shortcuts;edgeMode=edge;GroupTools=groupTools;
            ShowSeconds=seconds;
            Docked=length>0;
            Vertical=Docked && edge!=BarEdge.Top;
            int n=pins==null?0:pins.Count;
            VisiblePins=Math.Min(n,Docked?Math.Max(1,length/41):8);
            for(;;)
            {
                Cells.Clear();
                Layout(hidden,length,alignment,n);
                if(!Docked || VisiblePins==0 || (Vertical?LogicalHeight:Width)<=length)break;
                VisiblePins--;
            }
            IdentifyApps();
        }
        int PinSize(int index)
        {
            Item tool=pins[index].Tool;
            if(!Vertical && tool==Item.Countdown)return 76;
            if(tool==Item.None && Docked)return Vertical?52:46;
            return Docked?41:36;
        }
        void Standard(Item kind,int size,ref int pos,bool[] placed)
        {
            Add(kind,size,ref pos);
            for(int i=0;i<VisiblePins;i++)
                if(pins[i].After==kind)
                {
                    Add((Item)((int)Item.FirstPin+i),PinSize(i),ref pos);
                    placed[i]=true;
                }
        }
        void Layout(HashSet<Item> hidden,int length,BarAlignment alignment,int n)
        {
            var placed=new bool[VisiblePins];
            LogicalHeight=Docked?TopHeight:Height;
            int pad=Vertical?6:Docked?14:5;
            int pos=pad;
            if(!Docked) Add(Item.Grip,17,ref pos);
            foreach (Item i in ToolbarGroups.Hardware)
            {
                if(hidden.Contains(i)) continue;
                int w=i==Item.Net||i==Item.Disk?94:i==Item.Fan?82:i==Item.Heat?72:71;
                if(Vertical) w=42;
                else if(Docked) w=i==Item.Net||i==Item.Disk?108:i==Item.Fan?93:i==Item.Heat?84:i==Item.Vram?132:119;
                Standard(i,w,ref pos,placed);
            }
            int endReadings=Cells.Count, afterReadings=pos;
            if(endReadings>(Docked?0:1)) Add(Item.Divider,14,ref pos);
            int startControls=Cells.Count;
            foreach (Item i in ToolbarGroups.Controls)
                if(i!=Item.Date && !hidden.Contains(i)) Standard(i,Docked?41:36,ref pos,placed);
            if (!hidden.Contains(Item.Date))
            {
                if (Cells.Count>endReadings+1) Add(Item.Divider,14,ref pos);
                Standard(Item.Date,Vertical?53:(Docked?177:161)+(ShowSeconds?25:0),ref pos,placed);
            }
            // The shortcut group sits between readings and controls. Preserve their
            // size on smaller displays by putting surplus pins into a menu.
            int split=Cells.Count, slot=Docked?41:36;
            bool camera=!hidden.Contains(Item.Screenshot),plus=!hidden.Contains(Item.AddShortcut);
            int group=0;
            if(GroupTools)
            {
                Add(Item.Tools,Docked?(Vertical?54:46):38,ref group);
                if(!hidden.Contains(Item.Search))Add(Item.Search,Docked?(Vertical?47:43):36,ref group);
            }
            else if(camera)Add(Item.Screenshot,slot,ref group);
            int section=GroupTools?-1:0;
            for(int k=0;k<VisiblePins;k++)
                if(!placed[k])
                {
                    int part=AppShelf.Section(pins[k]);
                    if(group>0 && part!=section)Add(Item.Divider,14,ref group);
                    section=part;
                    Add((Item)((int)Item.FirstPin+k),PinSize(k),ref group);
                }
            if(n>VisiblePins)Add(Item.MoreShortcuts,slot,ref group);
            if(!GroupTools && plus)Add(Item.AddShortcut,slot,ref group);
            int insert=group==0?0:group+14;
            int extra=Math.Max(0,length-pos-pad-insert);
            int space=Vertical||alignment==BarAlignment.Split?extra:0;
            int left=Docked && !Vertical && alignment==BarAlignment.Right?extra:0;
            int groupStart=afterReadings+left;
            if(group>0)
            {
                if(startControls>endReadings)groupStart+=14;
                if(space>0)
                    groupStart+=Math.Max(0,Math.Min(space,(length-group)/2-groupStart));
            }
            trayPosition=groupStart;trayLength=group;
            for(int k=0;k<Cells.Count;k++)
            {
                var cell=Cells[k];
                int delta=k>=split ? groupStart : k>=startControls ? left+insert+space :
                    k>=endReadings && group==0 ? left+space : left;
                if(Vertical)cell.Y+=delta;else cell.X+=delta;
                Cells[k]=cell;
            }
            if(group>0 && split>startControls)
            {
                int separator=afterReadings+left+(startControls>endReadings?14:0)+insert+space-14;
                Add(Item.Divider,14,ref separator);
            }
            pos+=insert;
            Width=Vertical?SideWidth:pos+pad+extra;
            if(Vertical) LogicalHeight=pos+pad+extra;
        }
        void Add(Item kind,int w,ref int pos)
        {
            Cells.Add(Vertical?new Cell{Kind=kind,Y=pos,W=SideWidth,H=w}
                : new Cell{Kind=kind,X=pos,W=w,H=LogicalHeight});
            pos+=w;
        }
        public Item Hit(float x,float y=19,float progress=1)
        {
            foreach(var c in Cells)
            {
                float delta=Travel(c,progress);
                float left=c.X+(Vertical?0:delta),top=c.Y+(Vertical?delta:0);
                if(x>=left && x<left+c.W && y>=top && y<top+c.H)return c.Kind;
            }
            return Docked?Item.None:Item.Grip;
        }
        public string TimeLabel(DateTime now)
        {
            return now.ToString(ShowSeconds?"HH:mm:ss":"HH:mm",CultureInfo.InvariantCulture);
        }
        public static GraphicsPath Round(float x,float y,float w,float h,float r)
        {
            var p=new GraphicsPath(); float a=2*r;
            p.AddArc(x,y,a,a,180,90); p.AddArc(x+w-a,y,a,a,270,90);
            p.AddArc(x+w-a,y+h-a,a,a,0,90); p.AddArc(x,y+h-a,a,a,90,90); p.CloseFigure(); return p;
        }
        static void Fill(Graphics g,Color c,float x,float y,float w,float h,float r)
        { using(var b=new SolidBrush(c)) using(var p=Round(x,y,w,h,r)) g.FillPath(b,p); }
        static void Label(Graphics g,string s,float x,float y,float size,Color c,bool semibold=true, bool center=false)
        {
            // Rasterize at the actual device-pixel size. Snap the baseline and use
            // grayscale smoothing even with a Remote Desktop or off-screen surface.
            using(var transform=g.Transform)
            {
                float scale=transform.Elements[0];
                int px=(int)Math.Round(x*scale+transform.OffsetX);
                int py=(int)Math.Round(y*scale+transform.OffsetY);
                var state=g.Save();
                g.ResetTransform();
                using(var font=new Font(semibold?"Segoe UI Semibold":"Segoe UI",(float)Math.Round(size*scale),FontStyle.Regular,GraphicsUnit.Pixel))
                using(var ink=new SolidBrush(c))
                using(var format=(StringFormat)StringFormat.GenericTypographic.Clone())
                {
                    format.Alignment=center?StringAlignment.Center:StringAlignment.Near;
                    format.LineAlignment=StringAlignment.Center;
                    format.FormatFlags|=StringFormatFlags.NoWrap;
                    g.DrawString(s,font,ink,px,py,format);
                }
                g.Restore(state);
            }
        }
        static Pen Stroke(Color c,float width)
        { return new Pen(c,width){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round}; }
        static void Line(Graphics g,Pen p,params float[] points)
        {
            PointF[] path=new PointF[points.Length/2];
            for(int i=0;i<path.Length;i++) path[i]=new PointF(points[2*i],points[2*i+1]);
            g.DrawLines(p,path);
        }
        void Rates(Graphics g,Reading d,bool disk)
        {
            for (int i=0;i<2;i++)
            {
                float y=Vertical?(i==0?10.5f:27f):(i==0?12.1f:25.7f);
                Color c=i==0?Blue:Mint;
                if(disk) Label(g,i==0?"R":"W",9,y,Vertical?12:10,c,true,true);
                else using (var p=Stroke(c,1.5f))
                {
                    int sign=i==0?1:-1;
                    g.DrawLine(p,9,y-4*sign,9,y+4*sign);
                    Line(g,p,5.5f,y+sign,9,y+4.5f*sign,12.5f,y+sign);
                }
                string speed=Reading.Speed(disk?(i==0?d.Read:d.Write):(i==0?d.Down:d.Up));
                Label(g,speed,Vertical?18:19,y,Vertical?(speed.Length>=8?13:14):Docked?13:12,Ink);
            }
        }
        void Gauge(Graphics g,string label,double value,Color c,bool memory)
        {
            float portion=double.IsNaN(value)?0:Math.Min(1,Math.Max(0,(float)value/100));
            if(memory)
            {
                using(var p=Stroke(Sub,1.3f)) using(var box=Round(8,8.5f,13,21,3)) g.DrawPath(p,box);
                float h=16.5f*portion;
                if(h>0) using(var b=new SolidBrush(c)) g.FillRectangle(b,10.3f,27.2f-h,8.4f,h);
            }
            else
            {
                using(var p=Stroke(Theme.Mix(Base,Ink,.245f),2.6f)) g.DrawEllipse(p,4,8.5f,21,21);
                if(portion>0) using(var p=Stroke(c,2.6f)) g.DrawArc(p,4,8.5f,21,21,-90,Math.Max(1,360*portion));
            }
            if(Docked && !Vertical)
            {
                Label(g,label,33,19,14,Sub);
                Label(g,Reading.N(value,"0","%"),label=="VRAM"?80:69,19,16,Ink);
            }
            else
            {
                Label(g,label,32,Vertical?10:11,Vertical?12.5f:11,Sub);
                Label(g,Reading.N(value,"0","%"),32,Vertical?26.5f:25,Vertical?16:14,Ink);
            }
        }

        // Button icons are drawn on a 24 x 24 grid.
        void Symbol(Graphics g,Item kind,Reading d)
        {
            using(var p=Stroke(Ink,1.85f)) using(var b=new SolidBrush(Ink))
            {
                switch(kind)
                {
                    case Item.Tray:
                        p.Width=2.15f;p.LineJoin=LineJoin.Round;
                        Line(g,p,5,15,12,8,19,15);break;
                    case Item.Music:
                        Line(g,p,9,17.6f,9,5,21,2.5f,21,15.6f);
                        g.DrawLine(p,9,8.5f,21,6);
                        g.FillEllipse(b,1,15,8.8f,6.7f);g.FillEllipse(b,13,13,8.8f,6.7f);break;
                    case Item.Calculator:
                        using(var box=Round(4,1.8f,16,20.4f,3))g.DrawPath(p,box);
                        Fill(g,Ink,7,5,10,3.4f,1);
                        for(int n=0;n<8;n++)g.FillEllipse(b,7+n%3*4,11+n/3*3.2f,1.9f,1.9f);
                        g.DrawLine(p,16,15,16,18.4f);break;
                    case Item.Clips:
                        using(var sheet=Round(4,4,16,18,2))g.DrawPath(p,sheet);
                        Fill(g,Base,8,1,8,6,2);
                        using(var clip=Round(8,1.5f,8,5,2))g.DrawPath(p,clip);
                        g.DrawLine(p,8,11,16,11);g.DrawLine(p,8,15,14,15);break;
                    case Item.Countdown:
                        p.Color=Blue;g.DrawEllipse(p,3.5f,5,17,17);
                        g.DrawLine(p,10,1.5f,14,1.5f);g.DrawLine(p,18,7,20,5);
                        Line(g,p,12,8.5f,12,13.5f,15.5f,15.5f);break;
                    case Item.Screenshot:
                        Line(g,p,4,6.5f,7.5f,6.5f,9.5f,3.5f,14.5f,3.5f,16.5f,6.5f,20,6.5f);
                        g.DrawArc(p,2,6.5f,4,4,180,90);
                        g.DrawArc(p,18,6.5f,4,4,270,90);
                        g.DrawLine(p,2,8.5f,2,18.5f);g.DrawLine(p,22,8.5f,22,18.5f);
                        g.DrawArc(p,2,16.5f,4,4,90,90);g.DrawArc(p,18,16.5f,4,4,0,90);
                        g.DrawLine(p,4,20.5f,20,20.5f);g.DrawEllipse(p,8,9.5f,8,8);
                        break;
                    case Item.AddShortcut:
                        p.Color=Blue;
                        g.DrawLine(p,12,5,12,19);g.DrawLine(p,5,12,19,12);break;
                    case Item.MoreShortcuts:
                        for(int dot=0;dot<3;dot++)g.FillEllipse(b,4+dot*6.5f,10.5f,3,3);
                        break;
                    case Item.Bluetooth:
                        Line(g,p,5.5f,6,17.5f,16.5f,11.5f,21.5f,11.5f,2.5f,17.5f,7.5f,5.5f,18); break;
                    case Item.Wifi:
                        p.Width=2.4f;
                        g.DrawArc(p,-2.3f,4.5f,28.6f,28.6f,228,84);
                        g.DrawArc(p,2.5f,9.3f,19,19,228,84);
                        g.DrawArc(p,7.4f,14.1f,9.2f,9.2f,228,84);
                        g.FillEllipse(b,10.4f,17.8f,3.2f,3.2f); break;
                    case Item.Display:
                        using(var box=Round(2.2f,4,19.6f,13.4f,2)) g.DrawPath(p,box);
                        g.DrawLine(p,12,17.5f,12,20.5f); g.DrawLine(p,8,20.5f,16,20.5f); break;
                    case Item.Sound:
                        g.FillPolygon(b,new[]{new Point(1,9),new Point(5,9),new Point(11,4),new Point(11,20),new Point(5,15),new Point(1,15)});
                        if(d.Muted || d.Level==0) { g.DrawLine(p,15,9,21,15); g.DrawLine(p,15,15,21,9); break; }
                        for(int n=0;n<3;n++)
                        {
                            float r=4+3.5f*n;
                            p.Color=d.Level<0 || d.Level>n*33 ? Ink:Theme.Mix(Base,Ink,.29f);
                            p.Width=1.65f; g.DrawArc(p,10.5f-r,12-r,2*r,2*r,-42,84);
                        }
                        break;
                    case Item.Eject:
                        g.FillPolygon(b,new[]{new Point(3,14),new Point(12,4),new Point(21,14)});
                        Fill(g,Ink,3,16.5f,18,3,1); break;
                    case Item.Input:
                        Fill(g,Ink,1.5f,1.5f,21,21,5);
                        Label(g,d.Language,12,11.8f,d.Language.Length==1?14:10.6f,Base,true,true); break;
                    case Item.Search:
                        g.DrawEllipse(p,3.3f,3.3f,13.3f,13.3f); g.DrawLine(p,15,15,21,21); break;
                    case Item.Quick:
                        using(var path=Round(2.5f,3.5f,19,6.4f,3.2f)) g.DrawPath(p,path);
                        g.FillEllipse(b,5.2f,5.1f,3.2f,3.2f); Fill(g,Ink,1.6f,13,20.8f,8.2f,4.1f);
                        using(var inner=new SolidBrush(Base)) g.FillEllipse(inner,14.4f,14.8f,4.5f,4.5f);
                        break;
                    default:
                        int index=(int)kind-(int)Item.FirstPin;
                        if(pins==null || index<0 || index>=pins.Count)break;
                        var link=pins[index];
                        if(link.Icon!=null)
                        {
                            g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                            g.PixelOffsetMode=PixelOffsetMode.HighQuality;
                            g.DrawImage(link.Icon,new Rectangle(0,0,24,24));
                        }
                        else
                        {
                            Color[] colors={Blue,Mint,Violet,Gold};
                            Fill(g,colors[link.Label[0]%colors.Length],1,1,22,22,6);
                            Label(g,link.Badge,12,12,14,Base,true,true);
                        }
                        break;
                }
            }
        }
        public void Draw(Graphics g,Reading d,float scale,Item hover,Countdown timer=null,
            Item prior=Item.None,float fraction=1f,Item pressed=Item.None,Func<Item,bool> opened=null,bool glassBuffer=false,bool clipPaused=false,
            float appPhase=1f,Item tapped=Item.None,float tapPhase=1f,LiquidGlass texture=null,
            PointerLight pointer=default(PointerLight))
        {
            if(!glassBuffer)g.Clear(Base);
            var initial=g.Save();
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
            g.ScaleTransform(scale,scale);
            bool liquid=DrawSurface(g,glassBuffer,appPhase,scale,texture);
            DrawPointer(g,pointer,pressed!=Item.None);
            foreach(var cell in Cells)
            {
                if(appPhase>=1 && !g.IsVisible(cell.X,cell.Y,cell.W,cell.H))continue;
                float travel=Travel(cell,appPhase);
                var s=g.Save(); g.TranslateTransform(cell.X+(Vertical?0:travel),cell.Y+(Vertical?travel:0));
                Item i=cell.Kind;
                int index=(int)i-(int)Item.FirstPin;
                if(index>=0 && pins!=null && index<pins.Count && pins[index].IsTool)i=pins[index].Tool;
                if(i==Item.Countdown && timer!=null && timer.Active)
                {
                    Color color=timer.State==Countdown.Stage.Paused?Sub:Blue;
                    float cx=cell.W/2f,cy=cell.H/2f;
                    if(timer.Finished)
                    {
                        bool animate=Theme.Current.Alert!=1 && Theme.Animate;
                        double age=animate?timer.FinishAge:2;
                        float halo=age<1.3?(float)Math.Sin(age*Math.PI/1.3):0;
                        Fill(g,Color.FromArgb((cell.Kind==hover?72:36)+(int)(48*halo),TimerArt.Finish),
                            3,4,cell.W-6,cell.H-8,10);
                        TimerArt.Emblem(g,cx-19,cy,9,age);
                        Label(g,"Done",cx+10,cy-1,14,TimerArt.Finish,true,true);
                    }
                    else
                    {
                        Fill(g,Color.FromArgb(cell.Kind==hover?72:32,color),3,4,cell.W-6,cell.H-8,9);
                        Label(g,Countdown.Clock(timer.Seconds),cx,cy-2,timer.Seconds>=3600?13:16,color,true,true);
                        using(var track=Stroke(Color.FromArgb(50,color),2))g.DrawLine(track,10,cell.H-9,cell.W-10,cell.H-9);
                        float progress=1-timer.Remaining;
                        if(progress>0)using(var pen=Stroke(color,2))
                            g.DrawLine(pen,10,cell.H-9,10+(cell.W-20)*progress,cell.H-9);
                    }
                    g.Restore(s);continue;
                }
                float amount=cell.Kind==hover?fraction:cell.Kind==prior?1f-fraction:0;
                bool held=cell.Kind==pressed;
                bool active=opened!=null && i!=Item.Divider && opened(i);
                if(i==Item.Tools || i==Item.MoreShortcuts || i>=Item.FirstPin)
                {
                    ShelfButton(g,cell,i,amount,active,held,timer,clipPaused,appPhase,i==tapped && !held?tapPhase:1f);
                    g.Restore(s);continue;
                }
                Highlight(g,cell,amount,active,held);
                if(i!=Item.Divider) g.TranslateTransform(0,(cell.H-Height)/2f);
                if(Vertical && i<Item.Divider)
                    g.TranslateTransform(i==Item.Net||i==Item.Disk?5:i==Item.Heat?10:13,0);
                switch(i)
                {
                    case Item.Grip:
                        using(var b=new SolidBrush(Color.FromArgb(113,132,154)))
                        for (int row=0;row<3;row++) for(int col=0;col<2;col++) g.FillEllipse(b,5+col*5,13+row*5,2,2);
                        break;
                    case Item.Divider:
                        using(var p=new Pen(Theme.Current.Glass?Color.FromArgb(49,Ink):Theme.Track,1))
                        {
                            if(Vertical) g.DrawLine(p,26,7,cell.W-26,7);
                            else g.DrawLine(p,7,9,7,cell.H-9);
                        }
                        break;
                    case Item.Net: case Item.Disk: Rates(g,d,i==Item.Disk); break;
                    case Item.Cpu: Gauge(g,"CPU",d.Cpu,Blue,false); break;
                    case Item.Ram: Gauge(g,"RAM",100*d.Ram/d.Total,Violet,true); break;
                    case Item.Gpu: Gauge(g,"GPU",d.Gpu,Mint,false); break;
                    case Item.Vram: Gauge(g,"VRAM",100*d.Vram/d.Capacity,Blue,true); break;
                    case Item.Heat:
                        using(var p=Stroke(Gold,1.7f))
                        {
                            g.DrawArc(p,7,9,6,6,180,180);
                            g.DrawLine(p,7,12,7,20); g.DrawLine(p,13,12,13,20);
                            g.DrawArc(p,5,19,10,10,-53,286);
                            p.Width=2; g.DrawLine(p,10,16,10,24);
                            using(var b=new SolidBrush(Gold))g.FillEllipse(b,7.7f,21.6f,4.6f,4.6f);
                        }
                        Label(g,Reading.N(d.Heat,"0","°C"),23,19,Docked?16:14,Ink);
                        break;
                    case Item.Fan:
                        Label(g,"GPU FAN",4,11,11,Sub); Label(g,Reading.N(d.Fan,"0"," rpm"),4,25,13,Ink); break;
                    case Item.Date:
                        var now=DateTime.Now;
                        string date=Chinese?now.ToString(Vertical?"M月d日":"M月d日 ddd"):now.ToString(Vertical?"MMM d":"ddd, MMM d",CultureInfo.InvariantCulture);
                        float clock=(ShowSeconds?67:46)+(Docked?8:0);
                        Label(g,date,Vertical?cell.W/2f:(cell.W-clock)/2f,Vertical?9:19,Docked?15:14,Vertical?Sub:Ink,false,true);
                        Label(g,TimeLabel(now),Vertical?cell.W/2f:cell.W-clock/2f,Vertical?28:19,Docked?16:15,Blue,true,true);
                        break;
                    default:
                        float f=Vertical?1.08f:Docked?1f:0.915f;
                        if(i!=Item.Grip)f*=Theme.Current.IconSize/100f;
                        if(Theme.Current.Motion==2 && Theme.Animate)
                            f*=held?.94f:1f+amount*.075f;
                        g.TranslateTransform((cell.W-24*f)/2f,19-12*f);g.ScaleTransform(f,f); Symbol(g,i,d);
                        if(i==Item.Clips && clipPaused)
                        {
                            using(var badge=new SolidBrush(Gold))g.FillEllipse(badge,11,11,13,13);
                            using(var ink=new SolidBrush(Strip.Base))
                            {
                                g.FillRectangle(ink,15,14,1.8f,7);
                                g.FillRectangle(ink,18.5f,14,1.8f,7);
                            }
                        }
                        break;
                }
                g.Restore(s);
            }
            DrawActiveMark(g,appPhase);
            if(!Docked && !liquid)
                using(var edge=Stroke(Color.FromArgb(54,70,89),1))
                using(var border=Round(.5f,.5f,Width-1,Height-1,Theme.Current.Rounded?9:1)) g.DrawPath(edge,border);
            g.Restore(initial);
        }
    }
}
