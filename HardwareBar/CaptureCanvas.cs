using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace HardwareBar
{
    internal sealed partial class CaptureEditor
    {
        RectangleF Viewport
        {
            get
            {
                float top=Header*scale;
                return new RectangleF(0,top,ClientSize.Width,Math.Max(1,ClientSize.Height-top-(Foot+(doc.Animated?Track:0))*scale));
            }
        }
        PointF Center {get{var v=Viewport;return new PointF(v.Width/2,v.Top+v.Height/2);}}
        float FitZoom
        {
            get
            {
                var v=Viewport;
                return Math.Max(.005f,Math.Min(1,Math.Min((v.Width-42*scale)/doc.Crop.Width,
                    (v.Height-42*scale)/doc.Crop.Height)));
            }
        }
        float Zoom {get{return zoom>0?zoom:FitZoom;}}
        float Stroke {get{return Math.Max(1,new[]{2,4,7}[weight]*Math.Min(2,Math.Max(1,doc.Size.Width/1800f)));}}
        RectangleF Canvas
        {
            get
            {
                float w=doc.Crop.Width*Zoom,h=doc.Crop.Height*Zoom;
                var mid=Center;
                float x=Math.Max(0,(w-Viewport.Width)/2+22*scale),y=Math.Max(0,(h-Viewport.Height)/2+22*scale);
                pan.X=Math.Max(-x,Math.Min(x,pan.X));pan.Y=Math.Max(-y,Math.Min(y,pan.Y));
                return new RectangleF((float)Math.Round(mid.X-w/2+pan.X),(float)Math.Round(mid.Y-h/2+pan.Y),w,h);
            }
        }
        PointF ImagePoint(Point p)
        {
            var r=Canvas;
            return new PointF(Math.Max(doc.Crop.Left,Math.Min(doc.Crop.Right,doc.Crop.Left+(p.X-r.Left)/Zoom)),
                Math.Max(doc.Crop.Top,Math.Min(doc.Crop.Bottom,doc.Crop.Top+(p.Y-r.Top)/Zoom)));
        }
        void ZoomAt(PointF pos,float value)
        {
            float old=Zoom;
            var center=Center;
            zoom=Math.Min(16,Math.Max(Math.Min(.05f,FitZoom),value));
            float ratio=zoom/old;
            pan.X=pan.X*ratio+(pos.X-center.X)*(1-ratio);
            pan.Y=pan.Y*ratio+(pos.Y-center.Y)*(1-ratio);
            Invalidate();
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if(!exporting && draft==null && !input.Visible && Viewport.Contains(e.Location))
                ZoomAt(e.Location,Zoom*(float)Math.Pow(1.15,e.Delta/120f));
            else base.OnMouseWheel(e);
        }
        Rectangle Timeline {get{return new Rectangle(68,H-Foot-Track+3,W-207,Track-6);}}
        int Marker(int i)
        {
            var r=Timeline;
            return r.Left+(int)Math.Round((double)r.Width*doc.Time(i)/Math.Max(1,doc.Time(doc.Count)));
        }
        void Seek(Point p)
        {
            int i=0;
            while(i<doc.Count-1 && Marker(i+1)<=p.X)i++;
            if(slide==2)trimIn=Math.Min(trimOut,i);
            if(slide==3)trimOut=Math.Max(trimIn,i);
            frame=slide==2?trimIn:slide==3?trimOut:Math.Min(doc.Last,Math.Max(doc.First,i));
            Invalidate();
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if(exporting)return;
            EndText(true);Focus();pressed=-1;
            if(e.Button==MouseButtons.Middle && Viewport.Contains(e.Location))
            {panning=true;Capture=true;last=e.Location;return;}
            if(e.Button!=MouseButtons.Left)return;
            var pt=CaptureChrome.Logical(e.Location,scale);
            pressed=Hit(pt);
            if(pressed>=0)return;
            if(doc.Animated && Rectangle.Inflate(Timeline,9,0).Contains(pt))
            {
                SetPlaying(false);trimIn=doc.First;trimOut=doc.Last;
                slide=Math.Abs(pt.X-Marker(trimIn))<8?2:Math.Abs(pt.X-Marker(trimOut+1))<8?3:1;
                Capture=true;Seek(pt);return;
            }
            if(!Viewport.Contains(e.Location) || !Canvas.Contains(e.Location))return;
            if(tool==CaptureTool.Move){panning=true;Capture=true;last=e.Location;return;}
            SetPlaying(false);
            if(tool==CaptureTool.Text){BeginText(e.Location);return;}
            PointF p=ImagePoint(e.Location);
            draft=new CaptureEdit{Tool=tool,Start=p,End=p,Color=colors[color],Width=Stroke};
            if(tool==CaptureTool.Pen)draft.Points=new List<PointF>{p};
            Capture=true;Invalidate();
        }
        void UpdateDraft(Point p)
        {
            var current=ImagePoint(p);
            if(draft.Points!=null && current!=draft.End)draft.Points.Add(current);
            draft.End=current;
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if(exporting)return;
            var pt=CaptureChrome.Logical(e.Location,scale);
            if(panning)
            {
                pan.X+=e.X-last.X;pan.Y+=e.Y-last.Y;last=e.Location;Invalidate();return;
            }
            if(slide!=0){Seek(pt);return;}
            if(draft!=null){UpdateDraft(e.Location);Invalidate();return;}
            int current=Hit(pt);
            if(current!=hot)
            {
                hot=current;hint.SetToolTip(this,HintFor(hot));Invalidate();
            }
            if(doc.Animated && Rectangle.Inflate(Timeline,8,0).Contains(pt))
                Cursor=Math.Abs(pt.X-Marker(doc.First))<9 || Math.Abs(pt.X-Marker(doc.Last+1))<9?
                    Cursors.SizeWE:Cursors.Hand;
            else if(hot>=0)Cursor=Cursors.Hand;
            else if(Viewport.Contains(e.Location) && Canvas.Contains(e.Location))
                Cursor=tool==CaptureTool.Move?Cursors.SizeAll:tool==CaptureTool.Text?Cursors.IBeam:Cursors.Cross;
            else Cursor=Cursors.Default;
        }
        protected override void OnMouseLeave(EventArgs e){hot=-1;Invalidate();base.OnMouseLeave(e);}
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if(exporting)return;
            if(panning){panning=false;Capture=false;return;}
            if(e.Button!=MouseButtons.Left)return;
            if(slide!=0)
            {
                Seek(CaptureChrome.Logical(e.Location,scale));
                if(slide>1)doc.Apply(new CaptureEdit{Tool=CaptureTool.Trim,In=trimIn,Out=trimOut});
                slide=0;Capture=false;Invalidate();return;
            }
            if(draft!=null)
            {
                UpdateDraft(e.Location);
                var edit=draft;draft=null;Capture=false;
                if(edit.Tool==CaptureTool.Crop || edit.Tool==CaptureTool.Box || edit.Tool==CaptureTool.Cover)
                {
                    if(edit.Area.Width<2 || edit.Area.Height<2){Invalidate();return;}
                }
                if(edit.Tool==CaptureTool.Arrow && edit.Start==edit.End)return;
                doc.Apply(edit);
                if(edit.Tool==CaptureTool.Crop){zoom=0;pan=PointF.Empty;tool=CaptureTool.Move;}
                Invalidate();return;
            }
            int id=pressed;pressed=-1;
            if(id>=0 && Hit(CaptureChrome.Logical(e.Location,scale))==id)ActionFor(id);
        }
        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if(draft!=null || panning || slide!=0){draft=null;panning=false;slide=0;Capture=false;Invalidate();}
        }
        void PaintCanvas(Graphics g)
        {
            var state=g.Save();
            var area=Viewport;
            g.SetClip(area);
            using(var fill=new LinearGradientBrush(area,Theme.Mix(CaptureChrome.Panel,Color.Black,.40f),
                Theme.Mix(CaptureChrome.Panel,Color.Black,.64f),90f))g.FillRectangle(fill,area);
            var r=Canvas;
            for(int i=4;i>0;i--)
            {
                var shade=Rectangle.Inflate(Rectangle.Ceiling(r),i*2,i*2);
                shade.Offset(0,i);
                CaptureChrome.Box(g,shade,Color.FromArgb(20,0,0,0),i*2);
            }
            g.SetClip(r,CombineMode.Intersect);
            g.InterpolationMode=Zoom>=1?InterpolationMode.NearestNeighbor:InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode=PixelOffsetMode.Half;
            g.DrawImage(Current(),r,doc.Crop,GraphicsUnit.Pixel);
            g.PixelOffsetMode=PixelOffsetMode.Default;
            g.TranslateTransform(r.Left-doc.Crop.X*Zoom,r.Top-doc.Crop.Y*Zoom);
            g.ScaleTransform(Zoom,Zoom);
            doc.PaintEdits(g);
            if(draft!=null)
            {
                if(draft.Tool==CaptureTool.Crop && draft.Area.Width>0 && draft.Area.Height>0)
                {
                    var old=g.Save();g.ExcludeClip(draft.Area);
                    CaptureChrome.Box(g,doc.Crop,Color.FromArgb(155,5,4,11),0);
                    g.Restore(old);
                    using(var pen=new Pen(CaptureChrome.Focus,2*scale/Zoom))g.DrawRectangle(pen,draft.Area);
                }
                else draft.Paint(g);
            }
            g.Restore(state);
        }
    }
}
