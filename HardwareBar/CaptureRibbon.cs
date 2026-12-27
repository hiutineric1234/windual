using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace HardwareBar
{
    internal sealed partial class CaptureEditor
    {
        static readonly string[] ToolNames={"Pan","Crop","Pen","Arrow","Box","Text","Cover"};
        static readonly string[] Tips={
            "Drag to move the image. Use the wheel to zoom.",
            "Drag a rectangle to crop. Undo restores the edges.",
            "Draw with the selected color and stroke.",
            "Drag from the tail to the arrowhead.",
            "Drag to outline an area.",
            "Click to add text. Press Enter to finish.",
            "Drag a solid black rectangle over private details."
        };
        string HintFor(int id)
        {
            if(id>=0 && id<ToolNames.Length)return Tips[id];
            switch(id)
            {
                case New:return "New capture  ·  Ctrl + N";
                case Save:return "Save as  ·  Ctrl + S";
                case Copy:return doc.Animated?"Copy GIF as a file  ·  Ctrl + C":"Copy image  ·  Ctrl + C";
                case Still:return "Copy the current frame as an image";
                case Undo:return "Undo  ·  Ctrl + Z";
                case Redo:return "Redo  ·  Ctrl + Y";
                case Thickness:return "Change stroke thickness and text size";
                case Smaller:return "Zoom out";
                case Larger:return "Zoom in";
                case Fit:return "Fit to the window  ·  Ctrl + 0";
                case Actual:return "Actual size  ·  Ctrl + 1";
                case Play:return "Play / pause  ·  Space";
                default:return "";
            }
        }
        Rectangle BoxFor(int id)
        {
            if(id>=0 && id<ToolNames.Length)return new Rectangle(14+id*66,61,63,43);
            if(id>=Shade && id<Shade+colors.Length)return new Rectangle(W-302+(id-Shade)*28,67,28,32);
            switch(id)
            {
                case New:return new Rectangle(W-(doc.Animated?447:330),12,84,36);
                case Save:return new Rectangle(W-238,12,100,36);
                case Copy:return new Rectangle(W-130,12,115,36);
                case Still:return doc.Animated?new Rectangle(W-355,12,109,36):Rectangle.Empty;
                case Undo:return new Rectangle(W-90,65,35,35);
                case Redo:return new Rectangle(W-50,65,35,35);
                case Thickness:return new Rectangle(W-132,65,35,35);
                case Smaller:return new Rectangle(W-249,H-39,30,30);
                case Larger:return new Rectangle(W-124,H-39,30,30);
                case Fit:return new Rectangle(W-212,H-39,81,30);
                case Actual:return new Rectangle(W-84,H-39,68,30);
                case Play:return doc.Animated?new Rectangle(16,H-Foot-40,34,34):Rectangle.Empty;
                default:return Rectangle.Empty;
            }
        }
        int Hit(Point p)
        {
            for(int i=0;i<7;i++)if(BoxFor(i).Contains(p))return i;
            for(int i=New;i<=Play;i++)if(BoxFor(i).Contains(p))return i;
            for(int i=0;i<colors.Length;i++)if(BoxFor(Shade+i).Contains(p))return Shade+i;
            return -1;
        }
        void Chip(Graphics g,int id,string icon,string name,bool active=false,bool primary=false)
        {
            CaptureChrome.Chip(g,BoxFor(id),icon,name,hot==id,active,primary);
        }
        void PaintTool(Graphics g,int id)
        {
            var r=BoxFor(id);
            bool selected=(int)tool==id;
            if(selected || hot==id)CaptureChrome.Box(g,r,selected?
                Theme.Mix(CaptureChrome.Panel,CaptureChrome.Focus,.18f):CaptureChrome.Button,9);
            var ink=selected?CaptureChrome.Focus:CaptureChrome.Ink;
            CaptureChrome.Label(g,ToolNames[id],new Rectangle(r.X,r.Y+22,r.Width,19),11.7f,ink,true);
            var icon=new Rectangle(r.X,r.Y+3,r.Width,22);
            switch((CaptureTool)id)
            {
                case CaptureTool.Pen:CaptureChrome.Icon(g,"\uE70F",icon,15,ink);break;
                case CaptureTool.Crop:CaptureChrome.Icon(g,"\uE7A8",icon,15,ink);break;
                case CaptureTool.Move:CaptureChrome.Icon(g,"\uE7C2",icon,15,ink);break;
                case CaptureTool.Text:CaptureChrome.Label(g,"T",icon,17,ink,true);break;
                default:
                    int x=r.X+r.Width/2,y=r.Y+14;
                    using(var pen=new Pen(ink,1.6f){LineJoin=LineJoin.Round,StartCap=LineCap.Round,EndCap=LineCap.Round})
                    {
                        if(id==(int)CaptureTool.Arrow)
                        {
                            g.DrawLine(pen,x-6,y+6,x+6,y-6);
                            g.DrawLines(pen,new[]{new Point(x-3,y-6),new Point(x+6,y-6),new Point(x+6,y+3)});
                        }
                        if(id==(int)CaptureTool.Box)g.DrawRectangle(pen,x-7,y-5,14,10);
                        if(id==(int)CaptureTool.Cover)
                            CaptureChrome.Box(g,new Rectangle(x-8,y-5,16,10),ink,2);
                    }
                    break;
            }
        }
        void PaintRibbon(Graphics g)
        {
            var ink=CaptureChrome.Ink;var accent=CaptureChrome.Focus;
            var origin=new Rectangle(16,14,52,32);
            CaptureChrome.Box(g,origin,Theme.Mix(CaptureChrome.Panel,accent,.17f),9);
            CaptureChrome.Label(g,doc.Animated?"GIF":"PNG",origin,13,accent,true);
            string dimensions=doc.Crop.Width+" × "+doc.Crop.Height;
            if(doc.Animated)dimensions+="   ·   "+(doc.Duration/1000.0).ToString("0.0")+" s";
            CaptureChrome.Label(g,dimensions,new Rectangle(77,9,W-543,40),15,ink,true,true);
            Chip(g,New,"\uE710","New");
            if(doc.Animated)Chip(g,Still,"","Copy frame");
            Chip(g,Save,"\uE74E","Save as");
            Chip(g,Copy,"\uE8C8",doc.Animated?"Copy GIF":"Copy",false,true);
            CaptureChrome.Box(g,new Rectangle(15,55,W-30,1),Theme.Track,0);
            for(int i=0;i<7;i++)PaintTool(g,i);
            for(int i=0;i<colors.Length;i++)
            {
                var rect=BoxFor(Shade+i);
                if(color==i || hot==Shade+i)
                    CaptureChrome.Box(g,Rectangle.Inflate(rect,-2,-4),color==i?ink:Theme.Track,12);
                CaptureChrome.Box(g,Rectangle.Inflate(rect,-4,-6),CaptureChrome.Panel,10);
                CaptureChrome.Box(g,Rectangle.Inflate(rect,-6,-8),colors[i],8);
            }
            var swatch=BoxFor(Thickness);
            CaptureChrome.Box(g,swatch,hot==Thickness?Theme.Track:CaptureChrome.Button,9);
            int size=new[]{2,4,7}[weight];
            CaptureChrome.Box(g,new Rectangle(swatch.X+7,swatch.Y+17-size/2,21,size),ink,4);
            foreach(int id in new[]{Undo,Redo})
            {
                bool enabled=id==Undo?doc.CanUndo:doc.CanRedo;
                var r=BoxFor(id);
                if(enabled)CaptureChrome.Box(g,r,hot==id?Theme.Track:CaptureChrome.Button,9);
                CaptureChrome.Icon(g,id==Undo?"\uE7A7":"\uE7A6",r,15,enabled?ink:Theme.Mix(ink,CaptureChrome.Panel,.63f));
            }
            string message=exporting?(doc.Animated?"Preparing GIF…":"Preparing image…"):
                status!=""?status:draft!=null && draft.Tool==CaptureTool.Crop?
                "Crop   ·   "+draft.Area.Width+" × "+draft.Area.Height:input.Visible?
                "Enter to place text   ·   Esc to cancel":doc.Animated && playing?
                "Drag the ends to trim. Edits apply to every frame.":Tips[(int)tool];
            CaptureChrome.Label(g,message,new Rectangle(15,H-44,W-273,40),13,
                exporting || status!=""?accent:CaptureChrome.Muted,false,true);
            Chip(g,Smaller,"\uE738","");Chip(g,Larger,"\uE710","");
            Chip(g,Fit,"",zoom==0?"Fit   "+(Zoom*100).ToString("0")+"%":"Fit",zoom==0);
            Chip(g,Actual,"",zoom==0?"100%":(Zoom*100).ToString("0")+"%",zoom==1);
        }
        void PaintTime(Graphics g)
        {
            Chip(g,Play,playing?"\uE769":"\uE768","",false,true);
            int a=slide==0?doc.First:trimIn,b=slide==0?doc.Last:trimOut;
            var line=Timeline;int y=line.Y+line.Height/2;
            CaptureChrome.Box(g,new Rectangle(line.X,y-3,line.Width,6),Theme.Track,3);
            int l=Marker(a),r=Marker(b+1);
            CaptureChrome.Box(g,new Rectangle(l,y-4,Math.Max(1,r-l),8),Theme.Mix(Theme.Track,CaptureChrome.Focus,.52f),4);
            int at=Marker(frame);
            CaptureChrome.Box(g,new Rectangle(l,y-4,Math.Max(1,at-l),8),CaptureChrome.Focus,4);
            foreach(int x in new[]{l,r})CaptureChrome.Box(g,new Rectangle(x-4,y-12,8,24),CaptureChrome.Focus,4);
            CaptureChrome.Box(g,new Rectangle(at-6,y-6,12,12),CaptureChrome.Ink,6);
            CaptureChrome.Label(g,((doc.Time(frame)-doc.Time(a))/1000.0).ToString("0.0")+" / "+
                ((doc.Time(b+1)-doc.Time(a))/1000.0).ToString("0.0")+" s",
                new Rectangle(line.Right+15,line.Top,115,line.Height),13,CaptureChrome.Ink,true);
        }
        protected override void OnPaint(System.Windows.Forms.PaintEventArgs e)
        {
            if(ClientSize.Width<1 || ClientSize.Height<1)return;
            var g=e.Graphics;
            g.Clear(CaptureChrome.Panel);CaptureChrome.Smooth(g);
            PaintCanvas(g);
            g.ScaleTransform(scale,scale);
            PaintRibbon(g);
            if(doc.Animated)PaintTime(g);
        }
    }
}
