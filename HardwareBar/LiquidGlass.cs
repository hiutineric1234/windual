using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace HardwareBar
{
    // One cached transparent body and shelf per window. A change of focus
    // never redraws the optical layer or reads pixels from another program.
    internal sealed class LiquidGlass : IDisposable
    {
        internal enum Kind { Dock, Floating, Panel, Sample }
        struct Key
        {
            internal Size Size;
            internal Rectangle Shelf;
            internal float Scale;
            internal Kind Type;
            internal bool Vertical,Round;
            internal int Material,Flags,Opacity;
            internal StyleColors Colors;
            internal bool Same(Key b)
            {
                return Size==b.Size && Scale==b.Scale && Type==b.Type && Vertical==b.Vertical && Round==b.Round &&
                    Material==b.Material && Flags==b.Flags && Opacity==b.Opacity &&
                    Colors.Accent==b.Colors.Accent && Colors.Secondary==b.Colors.Secondary && Colors.Background==b.Colors.Background &&
                    Colors.Glow==b.Colors.Glow && Colors.Shade==b.Colors.Shade && Shelf==b.Shelf;
            }
        }
        sealed class Frame : IDisposable
        {
            internal Bitmap Body,Shelf;
            public void Dispose()
            {
                if(Body!=null)Body.Dispose();
                if(Shelf!=null)Shelf.Dispose();
            }
        }

        readonly Control owner;
        Frame ready;
        Key key,wanted;
        volatile bool pending;
        bool complete,closed;
        internal LiquidGlass(Control parent){owner=parent;}

        // DWM supplies the entire scene. The toolbar draws only premultiplied
        // tint, internal shadow and the narrow specular rim, with no picture.
        static Frame Render(Key k)
        {
            var result=new Frame();
            try
            {
                bool panel=k.Type==Kind.Panel, sample=k.Type==Kind.Sample, dock=k.Type==Kind.Dock;
                var neutral=Color.FromArgb(14,18,27);
                var tint=Theme.Mix(neutral,k.Colors.Background,k.Colors.Name=="Windows"?.14f:.46f);
                int density=panel?140:sample?48:96+(k.Opacity-100);
                density+=k.Material==1?-33:k.Material==2?62:0;
                float radius=dock?0:!k.Round?1:panel?19:sample?14:16;
                result.Body=GlassLens.Layer(k.Size,radius,k.Scale,k.Colors,k.Material,k.Flags,tint,
                    Math.Max(0,Math.Min(237,density)),dock?49:panel?124:102);
                if(result.Body==null)return null;
                if(k.Shelf.Width>1 && k.Shelf.Height>1 && new Rectangle(Point.Empty,k.Size).Contains(k.Shelf))
                {
                    // Keep the app group slightly raised. The brightest edge
                    // belongs to the hovered cell, never a long white box.
                    var pearl=Theme.Mix(Color.FromArgb(229,237,247),k.Colors.Accent,.09f);
                    result.Shelf=GlassLens.Layer(k.Shelf.Size,k.Round?(sample?19:k.Vertical?22:16):5,
                        k.Scale,k.Colors,k.Material,k.Flags,pearl,sample?21:12,sample?148:59);
                    if(result.Shelf==null){result.Dispose();return null;}
                }
                return result;
            }
            catch(Exception){result.Dispose();return null;}
        }
        void Build(Key next)
        {
            pending=true;
            // The synchronous path is for deterministic offscreen render tests.
            if(owner==null || !owner.IsHandleCreated){Accept(next,Render(next));return;}
            ThreadPool.QueueUserWorkItem(delegate{
                var frame=Render(next);
                try
                {
                    owner.BeginInvoke((Action)delegate{Accept(next,frame);});
                }
                catch(InvalidOperationException){pending=false;if(frame!=null)frame.Dispose();}
            });
        }
        void Accept(Key result,Frame frame)
        {
            pending=false;
            if(closed || !wanted.Same(result))
            {
                if(frame!=null)frame.Dispose();
                if(!closed)Build(wanted);
                return;
            }
            if(ready!=null)ready.Dispose();
            ready=frame;key=result;complete=true;
            if(owner!=null && !owner.IsDisposed)owner.Invalidate();
        }
        internal static bool Enabled
        {
            get{return Theme.Current.Glass && Theme.Current.LiquidGlass && WindowsGlass.Transparency && GlassLens.CanOverlay;}
        }
        internal bool Draw(Graphics g,Rectangle area,Rectangle shelf,Rectangle moving,
            float scale,Kind type,bool vertical)
        {
            var cfg=Theme.Current;
            if(closed || !Enabled)return false;
            var origin=new[]{area.Location,new Point(area.Right,area.Bottom),shelf.Location,new Point(shelf.Right,shelf.Bottom),
                moving.Location,new Point(moving.Right,moving.Bottom)};
            using(var t=g.Transform)t.TransformPoints(origin);
            var basePoint=origin[0];
            var size=new Size(origin[1].X-basePoint.X,origin[1].Y-basePoint.Y);
            // AppBar reserves a whole number of physical pixels. At 150% DPI
            // and 85% zoom it rounds 122.4 up to 123, while TransformPoints
            // rounds it down to 122. Match the back buffer, even on a partial
            // repaint. A sample in the Appearance panel has its own bounds.
            if(owner!=null && (type==Kind.Dock || type==Kind.Floating))
                size=owner.ClientSize;
            if(size.Width<1 || size.Height<1 || (long)size.Width*size.Height>1048576)return false;
            var group=shelf.IsEmpty?Rectangle.Empty:Rectangle.FromLTRB(origin[2].X-basePoint.X,origin[2].Y-basePoint.Y,
                origin[3].X-basePoint.X,origin[3].Y-basePoint.Y);
            wanted=new Key{Size=size,Shelf=group,Scale=scale,Type=type,Vertical=vertical,Round=cfg.Rounded,
                Flags=(cfg.LightTint?1:0)+(cfg.Refraction?2:0),Opacity=cfg.Opacity,Material=cfg.Material,Colors=ColorStyles.Current};
            if(!complete || !key.Same(wanted))
            {
                if(!pending)Build(wanted);
                if(!complete || !key.Same(wanted))return false;
            }
            if(ready==null || ready.Body==null || (!shelf.IsEmpty && ready.Shelf==null))return false;
            var state=g.Save();
            g.ResetTransform();
            g.DrawImageUnscaled(ready.Body,basePoint);
            if(ready.Shelf!=null)
            {
                var box=Rectangle.FromLTRB(origin[4].X,origin[4].Y,origin[5].X,origin[5].Y);
                if(box.Size==ready.Shelf.Size)g.DrawImageUnscaled(ready.Shelf,box.Location);
                else if(box.Width>0 && box.Height>0)g.DrawImage(ready.Shelf,box);
            }
            g.Restore(state);
            return true;
        }
        public void Dispose()
        {
            closed=true;
            if(ready!=null)ready.Dispose();
            ready=null;
        }
    }
}
