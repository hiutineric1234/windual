using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace HardwareBar
{
    internal enum CaptureTool { Move, Crop, Pen, Arrow, Box, Text, Cover, Trim }

    // Edits are stored in original image coordinates. Zooming, previewing
    // another frame and undoing a crop never resample the original image.
    internal sealed class CaptureEdit
    {
        internal CaptureTool Tool;
        internal PointF Start,End;
        internal List<PointF> Points;
        internal Color Color;
        internal float Width;
        internal string Text;
        internal int In,Out;
        internal Rectangle Area
        {
            get
            {
                return Rectangle.FromLTRB((int)Math.Floor(Math.Min(Start.X,End.X)),
                    (int)Math.Floor(Math.Min(Start.Y,End.Y)),(int)Math.Ceiling(Math.Max(Start.X,End.X)),
                    (int)Math.Ceiling(Math.Max(Start.Y,End.Y)));
            }
        }
        internal void Paint(Graphics g)
        {
            var r=Area;
            if(Tool==CaptureTool.Crop || Tool==CaptureTool.Trim)return;
            if(Tool==CaptureTool.Cover)
            {
                // Solid, pixel-aligned redaction. No blurred pixels or hidden layers.
                var old=g.SmoothingMode;g.SmoothingMode=SmoothingMode.None;
                g.FillRectangle(Brushes.Black,r);g.SmoothingMode=old;
                return;
            }
            if(Tool==CaptureTool.Text)
            {
                if(String.IsNullOrWhiteSpace(Text))return;
                float size=Math.Max(14,Width*6);
                using(var f=new Font("Segoe UI Semibold",size,GraphicsUnit.Pixel))
                using(var fg=new SolidBrush(Color))
                using(var bg=new SolidBrush(Color.GetBrightness()>.45f?Color.FromArgb(215,15,16,27):Color.FromArgb(225,255,255,255)))
                using(var format=new StringFormat(StringFormat.GenericTypographic){FormatFlags=StringFormatFlags.NoWrap})
                {
                    var extent=g.MeasureString(Text,f,PointF.Empty,format);
                    float gap=size*.2f;
                    using(var path=Strip.Round(Start.X,Start.Y,extent.Width+2*gap,extent.Height+gap,gap))g.FillPath(bg,path);
                    g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                    g.DrawString(Text,f,fg,Start.X+gap,Start.Y+gap*.5f,format);
                }
                return;
            }
            using(var pen=new Pen(Color,Width){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round})
            using(var brush=new SolidBrush(Color))
            {
                if(Tool==CaptureTool.Box)g.DrawRectangle(pen,r);
                else if(Tool==CaptureTool.Arrow)
                {
                    float dx=End.X-Start.X,dy=End.Y-Start.Y,length=(float)Math.Sqrt(dx*dx+dy*dy);
                    if(length<1)return;
                    float head=Math.Min(length*.65f,Width*4.25f),x=dx/length,y=dy/length;
                    var back=new PointF(End.X-head*x,End.Y-head*y);
                    g.DrawLine(pen,Start,new PointF(End.X-.72f*head*x,End.Y-.72f*head*y));
                    g.FillPolygon(brush,new[]{End,
                        new PointF(back.X-y*head*.52f,back.Y+x*head*.52f),
                        new PointF(back.X+x*head*.19f,back.Y+y*head*.19f),
                        new PointF(back.X+y*head*.52f,back.Y-x*head*.52f)});
                }
                else if(Tool==CaptureTool.Pen)
                {
                    if(Points!=null && Points.Count>1)g.DrawLines(pen,Points.ToArray());
                    else g.FillEllipse(brush,Start.X-Width/2,Start.Y-Width/2,Width,Width);
                }
            }
        }
    }

    internal sealed class CaptureDocument : IDisposable
    {
        readonly Bitmap original;
        readonly List<CaptureFrame> frames;
        readonly int length;
        readonly List<CaptureEdit> edits=new List<CaptureEdit>();
        int cursor;
        internal readonly Size Size;
        internal Rectangle Crop {get;private set;}
        internal int First {get;private set;}
        internal int Last {get;private set;}
        internal int Revision {get;private set;}
        internal bool Animated {get{return frames!=null;}}
        internal int Count {get{return Animated?frames.Count:1;}}
        internal bool CanUndo {get{return cursor>0;}}
        internal bool CanRedo {get{return cursor<edits.Count;}}
        internal int Duration {get{return Time(Last+1)-Time(First);}}
        internal int Time(int frame)
        {
            return !Animated?0:frame<Count?frames[frame].Milliseconds:length;
        }
        internal CaptureDocument(Bitmap image)
        {
            original=image;Size=image.Size;Recalculate();
        }
        internal CaptureDocument(Size size,List<CaptureFrame> images,int duration)
        {
            if(images==null || images.Count==0)throw new ArgumentException("No frames recorded.");
            frames=images;Size=size;length=Math.Max(duration,frames[frames.Count-1].Milliseconds+20);
            Recalculate();
        }
        internal void Apply(CaptureEdit edit)
        {
            if(edit.Tool==CaptureTool.Crop)
            {
                var next=Rectangle.Intersect(Crop,edit.Area);
                if(next.Width<2 || next.Height<2 || next==Crop)return;
            }
            if(edit.Tool==CaptureTool.Trim && (edit.In<0 || edit.Out>=Count || edit.In>edit.Out ||
                (edit.In==First && edit.Out==Last)))return;
            if(CanRedo)edits.RemoveRange(cursor,edits.Count-cursor);
            edits.Add(edit);cursor++;Recalculate();
        }
        internal void Undo(){if(CanUndo){cursor--;Recalculate();}}
        internal void Redo(){if(CanRedo){cursor++;Recalculate();}}
        void Recalculate()
        {
            Revision++;
            Crop=new Rectangle(Point.Empty,Size);First=0;Last=Count-1;
            for(int i=0;i<cursor;i++)
            {
                var e=edits[i];
                if(e.Tool==CaptureTool.Crop)Crop=Rectangle.Intersect(Crop,e.Area);
                if(e.Tool==CaptureTool.Trim){First=e.In;Last=e.Out;}
            }
        }
        internal Bitmap Frame(int index)
        {
            return Animated?frames[index].Decode():original;
        }
        internal void PaintEdits(Graphics g)
        {
            g.SmoothingMode=SmoothingMode.AntiAlias;
            for(int i=0;i<cursor;i++)edits[i].Paint(g);
        }
        internal Bitmap Render(int frame)
        {
            var image=Frame(frame);
            var result=new Bitmap(Crop.Width,Crop.Height,PixelFormat.Format32bppRgb);
            try
            {
                using(var g=Graphics.FromImage(result))
                {
                    g.DrawImageUnscaled(image,-Crop.Left,-Crop.Top);
                    g.TranslateTransform(-Crop.Left,-Crop.Top);
                    PaintEdits(g);
                }
                return result;
            }
            catch{result.Dispose();throw;}
            finally{if(Animated)image.Dispose();}
        }
        internal byte[] Export()
        {
            if(!Animated)
            {
                using(var bitmap=Render(0))
                using(var stream=new MemoryStream())
                {
                    bitmap.Save(stream,ImageFormat.Png);
                    return stream.ToArray();
                }
            }
            bool changes=edits.Take(cursor).Any(e=>e.Tool!=CaptureTool.Trim);
            return CaptureGif.Join(Crop.Size,Last-First+1,i=>{
                if(!changes)return frames[First+i].Bytes;
                using(var bitmap=Render(First+i))return CaptureGif.Encode(bitmap);
            },i=>Time(First+i+1)-Time(First+i));
        }
        public void Dispose()
        {
            if(original!=null)original.Dispose();
            if(frames!=null)frames.Clear();
        }
    }

    internal static class CaptureOutput
    {
        internal static DataObject Picture(Bitmap image)
        {
            var stream=new MemoryStream();
            image.Save(stream,ImageFormat.Png);stream.Position=0;
            var data=new DataObject();
            data.SetImage(image);
            data.SetData("PNG",false,stream);
            data.SetData("image/png",false,new MemoryStream(stream.ToArray(),false));
            return data;
        }
        internal static DataObject Animation(string path,byte[] bytes)
        {
            var data=new DataObject();
            data.SetData(DataFormats.FileDrop,true,new[]{path});
            data.SetData("GIF",false,new MemoryStream(bytes,false));
            data.SetData("image/gif",false,new MemoryStream(bytes,false));
            return data;
        }
        internal static void CopyGif(byte[] bytes)
        {
            // A file drop preserves animation in chat clients and File Explorer.
            // Create a file only after the user clicks Copy GIF. A unique path
            // lets a paste finish even if the editor has already closed.
            string folder=Path.Combine(Path.GetTempPath(),"Windual","Copied GIFs");
            Directory.CreateDirectory(folder);
            string path=Path.Combine(folder,"Windual-"+Guid.NewGuid().ToString("N")+".gif");
            using(var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                file.Write(bytes,0,bytes.Length);
            try{Clipboard.SetDataObject(Animation(path,bytes),true,8,45);}
            catch{try{File.Delete(path);}catch(IOException){}throw;}
            try
            {
                foreach(var f in new DirectoryInfo(folder).EnumerateFiles("Windual-*.gif"))
                {
                    Guid id;
                    if(f.Name.Length==44 && Guid.TryParseExact(f.Name.Substring(8,32),"N",out id)
                        && (f.Attributes&FileAttributes.ReparsePoint)==0 && f.LastWriteTimeUtc<DateTime.UtcNow.AddDays(-1))
                        f.Delete();
                }
            }
            catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
}
