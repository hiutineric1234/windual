using System;
using System.Drawing;
using System.Windows.Forms;

namespace HardwareBar
{
    internal sealed partial class Toolbar : Form
    {
        readonly Controller app;
        readonly GlassBuffer glass=new GlassBuffer();
        readonly LiquidGlass texture;
        readonly AppBar shell=new AppBar();
        Strip layout;
        bool attached,placing,queued;
        readonly ToolTip tip=new ToolTip { InitialDelay=400, ReshowDelay=180, AutoPopDelay=7500, ShowAlways=true };
        Item hover=Item.None;
        Item pressed=Item.None;
        Shortcut pressedButton;
        public Screen Target {get;private set;}
        public float Factor {get;private set;}
        internal bool Reserved { get { return shell.Registered; } }
        bool dragging;
        Point start, original;
        float grabX, grabY;
        int wheel;
        public Toolbar(Controller owner,Screen screen)
        {
            app=owner; Target=screen;
            texture=new LiquidGlass(this);
            hoverFrames.Tick+=HoverFrame;
            Text="Hardware Bar";
            AccessibleName="Hardware Bar";
            FormBorderStyle=FormBorderStyle.None; ShowInTaskbar=false; StartPosition=FormStartPosition.Manual;
            AutoScaleMode=AutoScaleMode.None; BackColor=Strip.Base; DoubleBuffered=true; TopMost=app.Config.OnTop;
            SetStyle(ControlStyles.ResizeRedraw|ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint,true);
            AllowDrop=true;
            DragEnter+=(s,e)=>{
                if(e.Data.GetDataPresent(DataFormats.FileDrop))
                    e.Effect=(e.AllowedEffect&DragDropEffects.Link)!=0?DragDropEffects.Link:(e.AllowedEffect&DragDropEffects.Copy);
            };
            DragDrop+=(s,e)=>{
                var files=e.Data.GetData(DataFormats.FileDrop) as string[];
                if(files!=null)app.PinFiles(files);
            };
            Place();
        }
        protected override bool ShowWithoutActivation { get {return true;} }
        protected override CreateParams CreateParams
        {
            get { var p=base.CreateParams; p.ExStyle|=0x08000080; return p; } // Tool window, leave focus in the active app.
        }
        float ScaleFor(Screen screen)
        {
            float scale=Host.DpiScale(screen)*app.Config.Zoom/100f;
            return FitFloating(scale,screen.WorkingArea.Width,layout.Width);
        }
        internal static float FitFloating(float scale,int available,int width)
        {
            int space=Math.Max(1,available-2*(int)Math.Round(6*scale));
            return Math.Min(scale,space/(float)width);
        }
        public void Attach(bool enable)
        {
            attached=enable;
            if(!enable) { Hide(); shell.Release(); return; }
            Place();
            if(!app.Config.HideFullscreen || !Host.Fullscreen(Target)) Show();
        }
        public void Place()
        {
            if(placing || Disposing || IsDisposed) return;
            placing=true;
            try
            {
                var cfg=app.Config;
                if(!PointerLight.Allowed)ClearLight();
                BackColor=Strip.Base;
                double opacity=cfg.Glass && WindowsGlass.Transparency?1d:cfg.Opacity/100d;
                if(Math.Abs(Opacity-opacity)>.001)Opacity=opacity;
                if(IsHandleCreated)ApplyGlass();
                if(cfg.FullWidth)
                {
                    var r=Target.Bounds;
                    var minimum=new Strip(cfg.Hidden,cfg.ShowSeconds,cfg.Edge,1,cfg.Alignment,app.Buttons,cfg.GroupTools);
                    bool side=minimum.Vertical;
                    float zoom=Host.DpiScale(Target)*cfg.Zoom/100f;
                    Factor=Math.Min(zoom,side?r.Height/(float)minimum.LogicalHeight:r.Width/(float)minimum.Width);
                    int thickness=(int)Math.Ceiling((side?Strip.SideWidth:Strip.TopHeight)*Factor);
                    if(attached)
                        r=shell.Dock(Handle,r,cfg.Edge,thickness);
                    else if(!side) r.Height=thickness;
                    else { if(cfg.Edge==BarEdge.Right)r.X=r.Right-thickness; r.Width=thickness; }
                    int span=side?r.Height:r.Width;
                    Factor=Math.Min(Factor,span/(float)(side?minimum.LogicalHeight:minimum.Width));
                    layout=new Strip(cfg.Hidden,cfg.ShowSeconds,cfg.Edge,(int)Math.Round(span/Factor),cfg.Alignment,app.Buttons,cfg.GroupTools);
                    if(Region!=null) { var old=Region;Region=null;old.Dispose(); }
                    if(Bounds!=r)Bounds=r;
                }
                else
                {
                    shell.Release();
                    layout=new Strip(cfg.Hidden,cfg.ShowSeconds,shortcuts:app.Buttons,groupTools:cfg.GroupTools);
                    PlaceFloating();
                }
                if(TopMost!=cfg.OnTop) TopMost=cfg.OnTop;
                Invalidate();
            }
            finally {placing=false;}
        }
        internal void RefreshApps()
        {
            if(placing || Disposing || IsDisposed)return;
            var cfg=app.Config;
            var previous=layout;
            if(cfg.FullWidth)
            {
                int span=cfg.Edge==BarEdge.Top?Width:Height;
                layout=new Strip(cfg.Hidden,cfg.ShowSeconds,cfg.Edge,
                    (int)Math.Round(span/Factor),cfg.Alignment,app.Buttons,cfg.GroupTools);
                if((layout.Vertical?layout.LogicalHeight:layout.Width)>Math.Round(span/Factor))
                {Place();return;}
            }
            else
            {
                layout=new Strip(cfg.Hidden,cfg.ShowSeconds,shortcuts:app.Buttons,groupTools:cfg.GroupTools);
                if(!dragging)PlaceFloating();
            }
            if(Visible && Theme.Current.Motion==2 && Theme.Animate && layout.StartFrom(previous))
            {
                shelfTime.Restart();hoverFrames.Start();
            }
            if(hover>=Item.FirstPin || hover==Item.MoreShortcuts)
            {
                tip.SetToolTip(this,null);hover=previousHover=Item.None;
            }
            Invalidate();
        }
        void PlaceFloating()
        {
            var r=Target.WorkingArea;
            float scale=ScaleFor(Target);
            int margin=(int)Math.Round(6*scale);
            Factor=scale;
            int w=(int)Math.Ceiling(layout.Width*Factor),h=(int)Math.Ceiling(Strip.Height*Factor);
            int dx=(int)Math.Round(Math.Max(0,r.Width-w-margin*2)*app.Config.X);
            int dy=(int)Math.Round(Math.Max(0,r.Height-h-margin*2)*app.Config.Y);
            Bounds=new Rectangle(r.X+margin+dx,r.Y+margin+dy,w,h);
            var old=Region;
            using(var outline=Strip.Round(0,0,w,h,(app.Config.Rounded?(LiquidGlass.Enabled?14:9):1)*Factor)) Region=new Region(outline);
            if(old!=null) old.Dispose();
        }
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyGlass();
        }
        void ApplyGlass()
        {
            glass.Apply(Handle,!app.Config.FullWidth && app.Config.Rounded);
            DoubleBuffered=!glass.Active;
        }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if(!glass.Active)base.OnPaintBackground(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            glass.Draw(e.Graphics,ClientSize,Visible,(g,alpha)=>
                layout.Draw(g,app.Current,Factor,hover,app.Features.Timer,
                    previousHover,HoverFraction,pressed,item=>app.PanelOpen(this,item),alpha,app.Features.Clips.Paused,AppPhase,Tapped,TapPhase,
                    alpha?texture:null,pointer),e.ClipRectangle);
        }
        protected override void WndProc(ref Message m)
        {
            if(m.Msg==AppBar.Callback)
            {
                if(m.WParam.ToInt32()==1 && attached && !placing && !queued && shell.Registered)
                {
                    queued=true;
                    BeginInvoke((Action)delegate { queued=false; if(attached && shell.Registered) Place(); });
                }
                return;
            }
            if(m.Msg==AppBar.TaskbarCreated && attached) {shell.Release();app.RepositionSoon();}
            if(m.Msg==0x0002)shell.Release();
            if(m.Msg==0x21) {m.Result=new IntPtr(3);return;} // MA_NOACTIVATE
            if(m.Msg==0x2e0 && IsHandleCreated) { if(!dragging && !placing)app.RepositionSoon(); return; }
            base.WndProc(ref m);
            if(m.Msg==0x47 || m.Msg==6) shell.Notify(m.Msg);
        }
        Item Hit(Point p){return layout.Hit(p.X/Factor,p.Y/Factor,AppPhase);}
        internal Item FindButton(Item item)
        {
            if(layout.GroupTools && item==Item.Search)return Item.Search;
            if(layout.GroupTools && (item==Item.Screenshot || item==Item.AddShortcut || ToolPicker.Find(item)!=null))
                return Item.Tools;
            int index=app.Buttons.FindIndex(s=>s.Tool==item);
            if(index>=0)return index<layout.VisiblePins?(Item)((int)Item.FirstPin+index):Item.MoreShortcuts;
            return layout.Cells.Exists(c=>c.Kind==item)?item:Item.AddShortcut;
        }
        internal Item TimerButton()
        {
            Item timer=FindButton(Item.Countdown);
            if(timer==Item.MoreShortcuts || timer==Item.AddShortcut)
                timer=layout.Cells.Exists(c=>c.Kind==Item.Date)?Item.Date:timer;
            return timer;
        }
        internal void RedrawTimer()
        {
            if(IsDisposed || !Visible)return;
            Item timer=TimerButton();
            var c=layout.Cells.Find(x=>x.Kind==timer);
            if(c.W>0)Invalidate(Rectangle.Ceiling(new RectangleF(c.X*Factor,c.Y*Factor,c.W*Factor,c.H*Factor)));
        }
        internal PanelAnchor AnchorFor(Item item)
        {
            var cell=layout.Cells.Find(c=>c.Kind==item);
            if(cell.W==0)cell=layout.Cells.Find(c=>c.Kind!=Item.Divider && c.Kind!=Item.Grip);
            var button=new Rectangle(Left+(int)Math.Round(cell.X*Factor),Top+(int)Math.Round(cell.Y*Factor),
                (int)Math.Round(cell.W*Factor),(int)Math.Round(cell.H*Factor));
            var screen=Screen.FromRectangle(button);
            return new PanelAnchor(Bounds,button,layout.Vertical?app.Config.Edge:BarEdge.Top,
                screen.WorkingArea,Host.DpiScale(screen));
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if(dragging)
            {
                Point p=Cursor.Position;
                Location=new Point(original.X+p.X-start.X,original.Y+p.Y-start.Y);
                return;
            }
            TrackLight(e.Location,true);
            var hit=Hit(e.Location);
            if(hit!=hover)
            {
                MoveHighlight(hit);
                bool grip=!layout.Docked && (hit==Item.Grip || hit==Item.Divider);
                Cursor=grip?Cursors.SizeAll:(hit==Item.None || hit==Item.Divider)?Cursors.Default:Cursors.Hand;
                var pin=app.LinkFor(hit);
                string text=pin!=null?pin.Label+(pin.IsTool?"   ·   Right-click to move or remove":"   ·   Right-click to edit"):
                    app.Current.Tip(grip?Item.Grip:hit);
                if(pin!=null && pin.App!=null)text=pin.Label+"   ·   "+pin.App.Detail;
                if(pin!=null && pin.Script)text=pin.Label+"   ·   Run script";
                if(hit==Item.Tools && app.Features.Timer.Active)text="Tools   ·   "+app.Features.Timer.Status;
                if(hit==Item.MoreShortcuts)text=layout.ActiveOverflow==null?"More apps and shortcuts":
                    layout.ActiveOverflow.Label+"   ·   Active   ·   More apps and shortcuts";
                if(hit==Item.Screenshot)text=app.Config.WindualCapture?
                    (Windual.CaptureAvailable?"Video, screenshot or GIF   ·   Right-click for options":"Screenshot or GIF   ·   Right-click for options"):app.Config.UsePicPick?
                    "PicPick   ·   Right-click for options":"Snipping Tool   ·   Right-click for options";
                if(pin!=null && pin.Tool==Item.Countdown && app.Features.Timer.Active)
                    text="Timer   ·   "+app.Features.Timer.Status;
                if(pin!=null && pin.Tool==Item.Clips && app.Features.Clips.Paused)
                    text="Clipboard paused   ·   Right-click to resume";
                tip.SetToolTip(this,text); Invalidate();
            }
            base.OnMouseMove(e);
        }
        protected override void OnMouseLeave(EventArgs e)
        {
            TrackLight(Point.Empty,false);
            MoveHighlight(Item.None);base.OnMouseLeave(e);
        }
        protected override void OnVisibleChanged(EventArgs e)
        {
            if(!Visible)
            {
                ClearLight();
                previousHover=hover=pressed=Item.None;
                pressedButton=null;
            }
            base.OnVisibleChanged(e);
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            Item i=Hit(e.Location);
            if(e.Button==MouseButtons.Left){pressed=i;pressedButton=app.LinkFor(i);Invalidate();}
            if(!layout.Docked && e.Button==MouseButtons.Left && (i==Item.Grip || i==Item.Divider))
            {
                app.ClosePanel();
                start=Cursor.Position; original=Location; dragging=true; Capture=true; tip.Hide(this);
                grabX=e.X/Factor; grabY=e.Y/Factor;
            }
            base.OnMouseDown(e);
        }
        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if(dragging && !Capture && !Disposing && !IsDisposed) { dragging=false; Place(); }
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if(dragging)
            {
                dragging=false; Capture=false;
                if(!app.Config.Both) Target=Screen.FromPoint(Cursor.Position);
                var r=Target.WorkingArea;
                float scale=ScaleFor(Target);
                int margin=(int)Math.Round(6*scale);
                app.Config.X=Settings.Relative(Cursor.Position.X-grabX*scale-r.Left-margin,r.Width-Math.Ceiling(layout.Width*scale)-2*margin);
                app.Config.Y=Settings.Relative(Cursor.Position.Y-grabY*scale-r.Top-margin,r.Height-Math.Ceiling(Strip.Height*scale)-2*margin);
                if(!app.Config.Both) app.Config.Target=Monitors.Id(Target);
                app.SavePositions();
                return;
            }
            var started=pressed;var chosen=pressedButton;
            if(e.Button==MouseButtons.Left){pressed=Item.None;pressedButton=null;Invalidate();}
            if(!ClientRectangle.Contains(e.Location))return;
            tip.Hide(this);
            Item item=Hit(e.Location);
            var pin=app.LinkFor(item);
            if(e.Button==MouseButtons.Right && item==Item.Screenshot)
            {app.CameraMenu(Target,PointToScreen(e.Location));return;}
            if(e.Button==MouseButtons.Right && item==Item.Sound && OutputSwitch.Enabled(app.Config))
            {
                app.SwitchOutput(this);return;
            }
            if(e.Button==MouseButtons.Right) {app.ShowMenu(PointToScreen(e.Location),pin,item);return;}
            if(e.Button==MouseButtons.Middle && item==Item.Sound)
            {
                if(Volume.ToggleMute()) RefreshSound();
                return;
            }
            if(e.Button!=MouseButtons.Left)return;
            if(started!=item || chosen!=pin)return;
            ConfirmTap(item,pin);
            if(item==Item.Tray){app.ToggleTray(this);return;}
            if(item==Item.Quick){app.ShowMenu(PointToScreen(e.Location));return;}
            if((item>Item.Grip && item<Item.None && item!=Item.Divider) || item==Item.Tools || item==Item.AddShortcut || (pin!=null && pin.IsTool))
            {
                app.OpenPanel(this,pin==null?item:pin.Tool,AnchorFor(item));
                return;
            }
            app.ClosePanel();
            if(pin!=null)app.OpenLink(pin,Cursor.Position);
            else if(item==Item.Screenshot)app.Camera(Target);
            else if(item==Item.MoreShortcuts)app.ShowMore(this,layout.VisiblePins);
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if(Hit(e.Location)!=Item.Sound) return;
            wheel+=e.Delta; int steps=wheel/120; wheel%=120;
            int level; bool muted;
            if(steps!=0 && Volume.Read(out level,out muted) && Volume.Set(Math.Min(100,Math.Max(0,level+steps*2))))
                RefreshSound();
        }
        void RefreshSound()
        {
            int level; bool muted;
            if (Volume.Read(out level,out muted))
            {
                app.Current.Level=level; app.Current.Muted=muted;
                var cursor=PointToClient(Cursor.Position);
                tip.Show("Volume  "+level+"%"+(muted?"   ·   Muted":""),this,
                         cursor.X,layout.Vertical?cursor.Y+20:Height+3,1000); Invalidate();
            }
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing) { attached=false;glass.Dispose();texture.Dispose();hoverFrames.Dispose();shell.Release();tip.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
