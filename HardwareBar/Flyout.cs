using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace HardwareBar
{
    // All pages share one top-level window. Changing pages never reselects a display.
    internal sealed partial class Flyout : Form
    {
        readonly PanelAnchor anchor;
        readonly Func<Reading> current;
        readonly List<Shortcut> pins;
        readonly bool seconds;
        readonly IntPtr foreground;
        readonly BarTools features;
        internal PerformanceHistory Trends {get{return features.Trends;}}
        internal bool Pinned {get;private set;}
        internal void ReturnToRoot(){while(history.Count>0)Back();}
        protected override bool ShowWithoutActivation {get{return Pinned;}}
        internal Toolbar SourceBar;
        internal Item SourceItem;
        int outlineRadius=-1;
        bool moving;
        Point grab;
        Point? fixedPosition;
        readonly Timer meterTimer=new Timer {Interval=100};
        readonly float scale;
        readonly Timer ticker=new Timer { Interval=1000 };
        readonly Stack<Item> history=new Stack<Item>();
        readonly List<Part> parts=new List<Part>();
        readonly GlassBuffer glass=new GlassBuffer();
        readonly ToolTip tip=new ToolTip { InitialDelay=500,ReshowDelay=200,ShowAlways=true };
        const int W=356, Body=W-32;
        static Color Blue {get{return Theme.Accent;}}
        static Color Card {get{return Theme.Raised;}}
        static Color Bright {get{return Theme.Mix(Card,Color.White,.08f);}}
        static Color Active {get{return Theme.Marked;}}
        static Color Line {get{return Theme.Track;}}
        static readonly Color Ink=Color.FromArgb(239,245,255), Sub=Color.FromArgb(168,188,211),
            Mint=Color.FromArgb(95,225,194),
            Gold=Color.FromArgb(255,200,118);
        sealed class Part
        {
            public Rectangle Rect;
            public Action<Graphics,Rectangle,bool> Draw;
            public Action<Point> Click,Options;
            public Action<int,bool> Drag;
            public bool Fixed;
            public int DragTop=30,DragBottom=int.MaxValue;
            public string Hint;
        }
        Item page;
        int y,top,offset,maxScroll,generation;
        string title,glyph,message;
        Part hover,down;
        readonly LiquidGlass texture,sampleTexture;
        bool busy,closed;
        int Px(int value) {return (int)Math.Round(value*scale);}
        Point Logical(Point p){return new Point((int)Math.Floor(p.X/scale),(int)Math.Floor(p.Y/scale));}
        public Flyout(PanelAnchor source,Item item,Func<Reading> sample,bool showSeconds,
                      List<Shortcut> shortcuts,IntPtr previous,BarTools tools=null,AppPicker picker=null)
        {
            features=tools??new BarTools(new Settings());
            texture=new LiquidGlass(this);
            sampleTexture=new LiquidGlass(this);
            choices=picker;
            anchor=source;scale=source.Scale;page=item;current=sample;seconds=showSeconds;
            foreground=previous;pins=shortcuts;
            AutoScaleMode=AutoScaleMode.None;StartPosition=FormStartPosition.Manual;
            FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;TopMost=true;
            BackColor=Strip.Base;DoubleBuffered=true;KeyPreview=true;
            ticker.Tick+=delegate { if(down==null && !closed && Visible && !moving) Pulse(); };
            meterTimer.Tick+=delegate {if(!closed)MeterTick();};
            dialFrames.Tick+=AnimateDial;
            transition.Tick+=TransitionFrame;SetupTools();
            features.Clips.Changed+=ClipsUpdated;
            SetupMusic();features.Exchange.Changed+=RatesChanged;
            Build();
        }
        protected override CreateParams CreateParams
        {
            get {var p=base.CreateParams;p.ExStyle|=0x80;return p;}
        }
        protected override void OnLoad(EventArgs e)
        {
            if(Theme.Animate && page==Item.Tools && Theme.Current.Motion==2)
                PrepareToolEntrance();
            else if(Theme.Animate)Opacity=.18;
            base.OnLoad(e);
        }
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if(closed)return;
            ticker.Start();Fetch();PlayTransition(1,true);
            if(search!=null)search.Focus();
        }
        bool parked;
        internal void ShowPinned(bool visible)
        {
            if(closed || !Pinned || (visible==Visible && parked!=visible))return;
            parked=!visible;
            if(parked)
            {
                if(page==Item.TopApps){appSampler=null;appUsage=null;generation++;refreshing=false;}
                ticker.Stop();meterTimer.Stop();dialFrames.Stop();musicFrames.Stop();
                tip.Hide(this);Hide();FinishTransition();
            }
            else
            {
                Build();Show();ticker.Start();
            }
        }
        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if(!closed && Visible && !Pinned && !fileDialog)Close();
        }
        protected override void Dispose(bool disposing)
        {
            closed=true;
            if(disposing){glass.Dispose();texture.Dispose();sampleTexture.Dispose();transition.Dispose();toolFrames.Dispose();features.Exchange.Changed-=RatesChanged;CloseMusic();dialFrames.Dispose();features.Clips.Changed-=ClipsUpdated;meterTimer.Dispose();ticker.Dispose();tip.Dispose();}
            base.Dispose(disposing);
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys key)
        {
            if(key==Keys.Escape){Close();return true;}
            if(page==Item.Tools && ToolKey(key))return true;
            if(page==Item.MoreShortcuts && ChooseKey(key))return true;
            if(page==Item.Calculator && CalculatorInput(key))return true;
            if(key==(Keys.Alt|Keys.Left) && history.Count>0){Back();return true;}
            if(key==Keys.F5){Reload();return true;}
            if(key==Keys.PageUp || key==Keys.PageDown)
            {
                ScrollBy((key==Keys.PageUp?-1:1)*Math.Max(50,(int)(Height/scale)-top-52));return true;
            }
            return base.ProcessCmdKey(ref msg,key);
        }
        void Navigate(Item next)
        {
            history.Push(page);SwitchTo(next);PlayTransition(1);features.Feedback(FeedbackCue.Open);
        }
        void Back()
        {
            if(page==Item.Sound)audioView=AudioView.Main;
            if(page==Item.Calculator){calcHistory=false;choosing=0;}
            if(page==Item.Music)musicPage=MusicView.NowPlaying;
            if(page==Item.Display){project=gamePage=false;mode=0;}
            SwitchTo(history.Pop());PlayTransition(-1);features.Feedback(FeedbackCue.Back);
        }
        void SwitchTo(Item next)
        {
            if(toolEntrance)FinishTransition();
            if(page==Item.TopApps){appSampler=null;appUsage=null;}
            confirmClip=-1;toolFocus=-1;page=next;offset=0;message=null;busy=false;refreshing=false;generation++;ticks=0;
            if(search!=null){search.Dispose();search=null;}
            Build();Fetch();
            if(search!=null)search.Focus();
        }
        void Reload(){if(!busy){message=null;ticks=0;generation++;Fetch();Build();}}
        void Header(string name,string symbol){title=name;glyph=symbol;}
        bool building,rebuildPending;
        void Build()
        {
            if(closed || parked || down!=null || moving)return;
            // WinRT media callbacks and native focus changes can pump a nested message.
            // Finish one layout before replacing its controls with newer data.
            if(building){rebuildPending=true;return;}
            building=true;
            try
            {
                do
                {
                    rebuildPending=false;
                    BuildContents();
                }while(rebuildPending && !closed && down==null && !moving);
            }
            finally{building=false;}
        }
        void BuildContents()
        {
            parts.Clear();
            top=((page==Item.Calculator && choosing!=0) || (page==Item.Clips && features.Clips.Enabled && !features.Clips.Paused))?104:56;y=top;
            meterTimer.Enabled=ShowsMicMeter;
            dialFrames.Enabled=IsTimer && (features.Timer.State==Countdown.Stage.Running ||
                (features.Timer.Finished && features.Config.Alert!=1 && features.Timer.FinishAge<1.6 && Theme.Animate));
            if(!String.IsNullOrEmpty(message) && page!=Item.Calculator)Note(message);
            switch(page)
            {
                case Item.TopApps: TopApps();break;
                case Item.Sound: Sound();break;
                case Item.Wifi: Wireless();break;
                case Item.Bluetooth: Bluetooth();break;
                case Item.Display: Displays();break;
                case Item.Eject: Drives();break;
                case Item.Date: Header("Calendar","\uE787");Calendar();break;
                case Item.Input: Header("Keyboard","\uE765");Keyboard();break;
                case Item.Countdown: CountdownPage();break;
                case Item.Calculator: CalculatorPage();break;
                case Item.Music: MusicPanel();break;
                case Item.Appearance: AppearancePage();break;
                case Item.Clips: ClipboardPage();break;
                case Item.AddShortcut: AddToBar();break;
                case Item.Tools: ToolsPage();break;
                case Item.MoreShortcuts: PickerPage();break;
                default: Statistics();break;
            }
            if(Text!=title)Text=title;
            if(history.Count>0) HeadButton(10,"\uE72B",Back,"Back");
            if(Refreshable)HeadButton(W-113,"\uE72C",Reload,"Refresh");
            if(choices==null)HeadButton(W-79,Pinned?"\uE77A":"\uE718",TogglePin,Pinned?"Unpin panel":"Pin panel");
            HeadButton(W-45,"\uE8BB",Close,"Close");
            int height=Math.Min(600,y+10);
            var pos=anchor.Fit(Px(W),Px(height));
            if(fixedPosition.HasValue)pos=anchor.Clamp(new Rectangle(fixedPosition.Value,pos.Size));
            else pos=AvoidPinned(pos);
            bool resize=Size!=pos.Size;
            if(Bounds!=pos)Bounds=pos;
            int radius=Theme.Current.Rounded?19:1;
            if(resize || Region==null || radius!=outlineRadius)
            {
                outlineRadius=radius;
                using(var clip=Strip.Round(0,0,Width,Height,Math.Max(1,Px(radius))))Region=new Region(clip);
            }
            maxScroll=Math.Max(0,(int)Math.Ceiling((Px(y+10)-Height)/scale));
            offset=Math.Min(offset,maxScroll);
            if(IsHandleCreated && Visible)Over(Hit(Logical(PointToClient(Cursor.Position))));
            Invalidate();
        }
        bool Refreshable {get{return page==Item.Sound || page==Item.Display || page==Item.Wifi || page==Item.Bluetooth ||
            page==Item.Eject;}}
        internal void PinPanel()
        {
            if(closed || Pinned)return;
            TogglePin();Build();
        }
        void TogglePin()
        {
            Pinned=!Pinned;
            // A tool pinned from inside the grid becomes an independent panel.
            // The grid can then open another tool without reusing this panel.
            if(Pinned && SourceItem==Item.Tools && page!=Item.Tools && history.Contains(Item.Tools))
            {
                var stack=history.ToArray();
                int root=Array.IndexOf(stack,Item.Tools);
                SourceItem=root==0?page:stack[root-1];
                history.Clear();
                for(int i=root-2;i>=0;i--)history.Push(stack[i]);
            }
            fixedPosition=Pinned?(Point?)Location:null;
            features.Feedback(Pinned?FeedbackCue.Pin:FeedbackCue.Back);
        }
        Rectangle AvoidPinned(Rectangle origin)
        {
            return anchor.Avoid(origin,Application.OpenForms.OfType<Flyout>().Where(f=>f!=this && f.Pinned &&
                f.Visible).Select(f=>f.Bounds));
        }
        void HeadButton(int x,string icon,Action click,string hint)
        {
            parts.Add(new Part {Rect=new Rectangle(x,11,32,32),Fixed=true,Hint=hint,
                Click=p=>click(), Draw=(g,r,h)=>{
                    bool pin=hint=="Unpin panel";
                    if(h || pin)Fill(g,r,10,pin?Active:hint=="Close"?Theme.Mix(Card,Color.IndianRed,.4f):Bright);
                    Symbol(g,icon,r,14,pin?Blue:h?Ink:Sub);
                }});
        }
        void Block(int h,Action<Graphics,Rectangle,bool> draw,Action<Point> click=null)
        {
            parts.Add(new Part{Rect=new Rectangle(16,y,Body,h),Draw=draw,Click=click});
            y+=h;
        }
        void Caption(string text)
        {
            Block(32,(g,r,h)=>Label(g,text,r,13,Sub));
        }
        void Note(string text)
        {
            Block(text.Length>45?52:36,(g,r,h)=>{
                using(var font=new Font("Segoe UI",13,GraphicsUnit.Pixel))
                using(var brush=new SolidBrush(Sub))
                using(var format=new StringFormat{LineAlignment=StringAlignment.Center,Trimming=StringTrimming.EllipsisWord})
                    g.DrawString(text,font,brush,r,format);
            });
            parts.Last().Hint=text;
        }
        void Tile(string title,string value,Action click=null,string detail=null,bool selected=false,string icon=null)
        {
            int h=String.IsNullOrEmpty(detail)?40:55;
            Block(h,(g,r,hot)=>{
                bool over=hot && click!=null;
                Fill(g,r,12,over?Theme.Mix(selected?Active:Card,Blue,.12f):selected?Active:Card);
                if(selected || over)Border(g,r,12,Color.FromArgb(over?75:49,Blue));
                int left=r.X+13;
                if(icon!=null)
                {
                    var stamp=new Rectangle(left-4,r.Y+(r.Height-28)/2,28,28);
                    var iconColor=selected?Mint:Blue;
                    Fill(g,stamp,9,Color.FromArgb(selected?24:20,iconColor));
                    Symbol(g,icon,stamp,15,iconColor);
                    left+=34;
                }
                bool next=value!=null && value.EndsWith("›",StringComparison.Ordinal);
                bool external=value=="↗";
                int pad=String.IsNullOrEmpty(value)?0:Math.Min(147,14+TextWidth(g,value,13));
                var t=Rectangle.FromLTRB(left,r.Y,r.Right-12-pad,r.Bottom);
                if(h>40)t.Height=33;
                Label(g,title,t,14,Ink);
                if(h>40) DrawText(g,detail,new Rectangle(left,r.Y+27,t.Width,21),12.5f,Sub,StringAlignment.Near,"Segoe UI");
                Color accent=selected?Mint:Blue;
                if(next || external)
                {
                    Symbol(g,next?"\uE76C":"\uE8A7",new Rectangle(r.Right-31,r.Y,20,r.Height),12,accent);
                    if(next && value.Length>1)Label(g,value.TrimEnd('›',' '),
                        new Rectangle(r.Right-17-pad,r.Y,pad-19,r.Height),13,accent,StringAlignment.Far);
                }
                else if(pad>0)Label(g,value,new Rectangle(r.Right-12-pad,r.Y,pad,r.Height),13,accent,StringAlignment.Far);
            },click==null?null:(Action<Point>)(p=>click()));
            parts.Last().Hint=title+(detail==null?"":"\n"+detail);
            y+=5;
        }
        void External(string title,string target)
        {
            y+=5;
            Tile(title,"↗",()=>{Close();Host.Run(target);},null,false,"\uE713");
        }
        // Sliders own mouse capture so dragging outside the panel still clamps at 0 / 100.
        void Slider(string name,int level,Action<int> set,Action mute=null,bool muted=false,string status=null,bool mic=false)
        {
            int value=level;
            Block(67,(g,r,hot)=>{
                Fill(g,r,12,Card);
                int left=r.X+13;
                if(mute!=null)
                {
                    var btn=new Rectangle(left-5,r.Y+3,29,29);
                    if(hot)Fill(g,btn,7,Bright);
                    Symbol(g,mic?(muted?"\uEC54":"\uE720"):(muted?"\uE74F":"\uE767"),btn,17,muted?Gold:Blue);
                    left+=31;
                }
                int reserve=status!=null?104:muted?75:57;
                Label(g,name,new Rectangle(left,r.Top+3,r.Right-left-reserve,29),13.5f,Ink);
                Label(g,status??(muted?"Muted":value+"%"),new Rectangle(r.Right-110,r.Top+3,96,29),13,
                    muted?Gold:Blue,StringAlignment.Far);
                int x=r.Left+19, w=r.Width-38,cy=r.Top+46;
                Fill(g,new Rectangle(x-3,cy-3,w+6,6),3,Line);
                if(value<0)return;
                int length=(int)Math.Round(w*value/100d);
                Color color=muted?Sub:Blue;
                Fill(g,new Rectangle(x-3,cy-3,length+6,6),3,color);
                int cx=x+length;
                if(hot && set!=null)Fill(g,new Rectangle(cx-11,cy-11,22,22),11,Color.FromArgb(50,color));
                Fill(g,new Rectangle(cx-7,cy-7,14,14),7,Ink);
                Fill(g,new Rectangle(cx-4,cy-4,8,8),4,color);
            });
            var part=parts.Last();
            if(set!=null)part.Drag=(x,release)=>{
                value=Math.Max(0,Math.Min(100,(int)Math.Round((x-19)*100d/(Body-38))));
                Invalidate();
                if(release && value!=level)set(value);
            };
            if(mute!=null)part.Click=p=>mute();
            part.Hint=name+(mute==null?"":"   ·   Click the "+(mic?"microphone":"speaker")+" to "+(muted?"unmute":"mute"));
            y+=6;
        }
        static int TextWidth(Graphics g,string s,float size)
        {
            using(var f=new Font("Segoe UI Semibold",size,GraphicsUnit.Pixel))return (int)Math.Ceiling(g.MeasureString(s,f).Width);
        }
        static void Label(Graphics g,string text,Rectangle r,float size,Color color,StringAlignment align=StringAlignment.Near)
        {
            DrawText(g,text,r,size,color,align,"Segoe UI Semibold");
        }
        static void Symbol(Graphics g,string text,Rectangle r,float size,Color color)
        {
            DrawText(g,text,r,size,color,StringAlignment.Center,"Segoe MDL2 Assets");
        }
        static void DrawText(Graphics g,string text,Rectangle r,float size,Color color,StringAlignment align,string face)
        {
            using(var font=new Font(face,size,GraphicsUnit.Pixel))
            using(var brush=new SolidBrush(color))
            using(var fmt=new StringFormat {Alignment=align,LineAlignment=StringAlignment.Center,
                Trimming=StringTrimming.EllipsisCharacter,FormatFlags=StringFormatFlags.NoWrap})
                g.DrawString(text??"",font,brush,r,fmt);
        }
        static void Fill(Graphics g,Rectangle r,int radius,Color color)
        {
            if(r.Width<=0 || r.Height<=0)return;
            using(var b=new SolidBrush(color))
            using(var path=Strip.Round(r.X,r.Y,r.Width,r.Height,Math.Min(radius,Math.Min(r.Width,r.Height)/2f)))g.FillPath(b,path);
        }
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyGlass();
        }
        void ApplyGlass()
        {
            if(!IsHandleCreated || IsDisposed || Disposing)return;
            glass.Apply(Handle,Theme.Current.Rounded);
            DoubleBuffered=!glass.Active;
        }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if(!glass.Active)base.OnPaintBackground(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            glass.Draw(e.Graphics,ClientSize,Visible && Opacity>=.999,PaintPanel);
        }
        void PaintPanel(Graphics g,bool alpha)
        {
            bool liquid=alpha && texture.Draw(g,ClientRectangle,Rectangle.Empty,Rectangle.Empty,scale,LiquidGlass.Kind.Panel,false);
            if(!liquid)
            {
                if(Theme.Current.Glass)WindowsGlass.Background(g,ClientRectangle,true,true,alpha);
                else g.Clear(Strip.Base);
                GlassLens.Draw(g,ClientRectangle,Theme.Current.Rounded?19:1,scale);
            }
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.TextRenderingHint=alpha?System.Drawing.Text.TextRenderingHint.AntiAliasGridFit:
                System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            g.ScaleTransform(scale,scale);
            int h=(int)(Height/scale);
            DrawHeader(g,h,liquid);
            if(search!=null)
            {
                Fill(g,new Rectangle(16,54,Body,40),8,Card);
                if(page==Item.Clips)Symbol(g,features.Clips.MaskAll?"\uE72E":"\uE721",new Rectangle(21,54,32,40),15,Sub);
                else Fill(g,new Rectangle(23,92,Body-14,2),1,Blue);
            }
            foreach(var part in parts)if(part.Fixed)part.Draw(g,part.Rect,part==hover);
            var state=g.Save();
            g.SetClip(new Rectangle(1,top,W-2,h-top-7));
            g.TranslateTransform((int)Math.Round(slide),-offset);
            foreach(var part in parts)
                if(!part.Fixed && part.Rect.Bottom>=top+offset && part.Rect.Y<h+offset)
                    part.Draw(g,part.Rect,part==hover || part==down);
            g.Restore(state);
            if(maxScroll>0)
            {
                int length=h-top-14, thumb=Math.Max(14,length*length/(maxScroll+length));
                Fill(g,new Rectangle(W-9,top+(length-thumb)*offset/maxScroll,3,thumb),1,Sub);
            }
        }
        Part Hit(Point p)
        {
            foreach(var part in parts)
            {
                if(part.Fixed && part.Rect.Contains(p))return part;
                if(!part.Fixed && p.Y>=top && p.Y<Height/scale-7 && part.Rect.Contains(p.X,p.Y+offset))return part;
            }
            return null;
        }
        Point Local(Point p,Part part){return new Point(p.X-part.Rect.X,p.Y-part.Rect.Y+(part.Fixed?0:offset));}
        void Over(Part part)
        {
            if(hover==part)return;
            HoverTool(hover,part);hover=part;
            Cursor=part!=null && (part.Click!=null || part.Drag!=null)?Cursors.Hand:Cursors.Default;
            string hint=part==null?null:part.Hint;
            if(tip.GetToolTip(this)!=(hint??""))tip.SetToolTip(this,hint);
            Invalidate();
        }
        void ScrollBy(int amount)
        {
            if(down!=null)return;
            offset=Math.Max(0,Math.Min(maxScroll,offset+amount));
            Over(Hit(Logical(PointToClient(Cursor.Position))));Invalidate();
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            ScrollBy(-e.Delta*57/120);
        }
        bool sliding;
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if(e.Button!=MouseButtons.Left)return;
            FinishTransition();
            var p=Logical(e.Location);
            down=Hit(p);
            if(Pinned && down==null && p.Y<54)
            {
                moving=true;grab=e.Location;Capture=true;Cursor=Cursors.SizeAll;return;
            }
            if(down==null)return;
            tip.Hide(this);
            var local=Local(p,down);
            sliding=down.Drag!=null && local.Y>=down.DragTop && local.Y<down.DragBottom;
            if(!sliding && down.Drag!=null && (local.X>43 || down.Click==null)){down=null;return;}
            Capture=true;
            if(sliding)down.Drag(local.X,false);
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if(moving)
            {
                var point=System.Windows.Forms.Cursor.Position;
                Location=anchor.Clamp(new Rectangle(new Point(point.X-grab.X,point.Y-grab.Y),Size)).Location;
                fixedPosition=Location;return;
            }
            var p=Logical(e.Location);
            if(down!=null && sliding)down.Drag(Local(p,down).X,false);
            else Over(Hit(p));
            if(Pinned && hover==null)Cursor=p.Y<54?Cursors.SizeAll:Cursors.Default;
        }
        protected override void OnMouseLeave(EventArgs e){Over(null);}
        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            if(!Capture && moving){moving=false;Build();}
            if(!Capture && down!=null){down=null;scrubbing=-1;Build();}
            base.OnMouseCaptureChanged(e);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if(moving){moving=false;Capture=false;Build();return;}
            if(e.Button==MouseButtons.Right && down==null)
            {
                var hit=Hit(Logical(e.Location));
                if(hit!=null && hit.Options!=null){
                    tip.Hide(this);
                    hit.Options(PointToScreen(e.Location));
                }
                return;
            }
            if(down==null || e.Button!=MouseButtons.Left)return;
            Part part=down;down=null;Capture=false;
            var p=Logical(e.Location);var local=Local(p,part);
            if(sliding)part.Drag(local.X,true);
            else if(part==Hit(p) && part.Click!=null)part.Click(local);
            Build();
        }
    }
}
