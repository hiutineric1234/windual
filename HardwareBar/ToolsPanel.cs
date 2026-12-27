using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace HardwareBar
{
    internal sealed partial class Flyout
    {
        internal Action OpenCapture, RestoreWindowsBar;
        internal Action<Item,Point> OpenToolOptions;
        readonly Part[] toolTiles=new Part[GridTools.Length];
        internal Func<Item,bool> OpenPinnedTool;
        internal static readonly Item[] GridTools={
            Item.Screenshot,Item.Countdown,Item.Clips,Item.Search,Item.Music,Item.Calculator
        };
        static readonly string[] GridTitles={"Capture","Timer","Clipboard","Find app","Music","Calculator"};
        static readonly string[] GridGlyphs={"\uE722","\uE916","\uE77F","\uE721","\uE8D6","\uE8EF"};
        static readonly Color[] GridColors={
            Color.FromArgb(197,171,255),Color.FromArgb(255,198,119),Color.FromArgb(104,225,194),
            Color.FromArgb(128,202,255),Color.FromArgb(255,148,188),Color.FromArgb(187,194,255)
        };
        readonly Stopwatch toolHoverTime=new Stopwatch();
        readonly Timer toolFrames=new Timer{Interval=16};
        Part oldTool;
        int toolFocus=-1;
        void SetupTools()
        {
            toolFrames.Tick+=delegate{
                if(page!=Item.Tools || !Visible || !Theme.Animate || toolHoverTime.ElapsedMilliseconds>=150){
                    toolFrames.Stop();toolHoverTime.Reset();oldTool=null;
                }
                if(!closed)Invalidate();
            };
        }
        void HoverTool(Part from,Part next)
        {
            if(page!=Item.Tools)return;
            toolFocus=-1;
            if(!Theme.Animate || Theme.Current.Motion<2 || (from==null && next==null))return;
            oldTool=from;toolHoverTime.Restart();toolFrames.Start();
        }
        bool ToolKey(Keys key)
        {
            if((key==Keys.Apps || key==(Keys.Shift|Keys.F10)) && toolFocus>=0)
            {
                var tile=toolTiles[toolFocus];
                var r=tile.Rect;
                tile.Options(PointToScreen(new Point(Px(r.X+r.Width/2),Px(r.Y+r.Height/2-offset))));
                return true;
            }
            if(key==Keys.Enter || key==Keys.Space){
                if(toolFocus<0)return false;
                ChooseTool(GridTools[toolFocus]);return true;
            }
            int step=key==Keys.Left || key==(Keys.Shift|Keys.Tab)?-1:key==Keys.Right || key==Keys.Tab?1:
                key==Keys.Up?-3:key==Keys.Down?3:0;
            if(step==0)return false;
            toolFocus=toolFocus<0?(step>0?0:5):(toolFocus+step+6)%6;
            Invalidate();return true;
        }
        internal void ChooseTool(Item item)
        {
            if(item==Item.Screenshot)
            {
                if(OpenCapture!=null)OpenCapture();
                return;
            }
            if(ToolPicker.Find(item)==null)return;
            if(OpenPinnedTool!=null && OpenPinnedTool(item))return;
            Navigate(item);
        }
        internal static float TileProgress(double ms,int i)
        {
            double t=Math.Max(0,Math.Min(1,(ms-13*i)/190d));
            return (float)(1-Math.Pow(1-t,3));
        }
        void ToolTile(int i)
        {
            var item=GridTools[i];
            var color=GridColors[i];
            int cell=i%3,row=i/3;
            var tile=new Part{Rect=new Rectangle(16+cell*111,y+row*94,102,85)};
            toolTiles[i]=tile;
            tile.Click=p=>ChooseTool(item);
            tile.Options=p=>{if(OpenToolOptions!=null)OpenToolOptions(item,p);};
            tile.Hint=item==Item.Calculator?"Calculator and currency":item==Item.Screenshot?
                "Screenshot, GIF or video":item==Item.Clips?"Clipboard history and privacy":GridTitles[i];
            tile.Hint+="   ·   Right-click for options";
            tile.Draw=(g,area,h)=>{
                bool animated=Theme.Current.Motion==2 && Theme.Animate;
                float intro=animated?TileProgress(tileClock,i):1;
                float t=toolHoverTime.IsRunning?(float)Math.Min(1,toolHoverTime.Elapsed.TotalMilliseconds/150d):1f;
                float hot=h?t:tile==oldTool?1-t:0;
                if(toolFocus==i)hot=1;
                int inset=(int)Math.Round(4*(1-intro));
                var r=Rectangle.Inflate(area,-inset,-inset);
                r.Y+=(int)Math.Round((1-intro)*9);
                Fill(g,r,15,Theme.Mix(Card,color,.037f+hot*.135f));
                Border(g,r,15,Color.FromArgb((int)(28+hot*99),color));
                if(intro>=1 && (h || toolFocus==i))GlassLens.Draw(g,r,15,scale);
                int rise=animated?(int)Math.Round(hot*2):0;
                var box=new Rectangle(r.Left+(r.Width-38)/2,r.Y+11-rise,38,38);
                Fill(g,box,13,Color.FromArgb((int)(29+18*hot),color));
                bool paused=item==Item.Clips && features.Clips.Paused;
                string icon=paused?"\uE72E":GridGlyphs[i];
                float size=21*(animated?(.82f+.18f*intro+hot*.085f-(tile==down?.09f:0)):1f);
                Symbol(g,icon,box,size,color);
                string label=GridTitles[i];
                if(item==Item.Countdown && features.Timer.Active)
                    label=features.Timer.Finished?"Done":Countdown.Clock(features.Timer.Seconds);
                if(paused)label=features.Clips.PauseClock;
                Label(g,label,new Rectangle(r.X+1,r.Y+49,r.Width-2,28),13.5f,
                    paused || (item==Item.Countdown && features.Timer.Active)?color:Ink,StringAlignment.Center);
            };
            parts.Add(tile);
        }
        void ToolsPage()
        {
            Header("Tools","\uE71D");
            y+=3;
            for(int i=0;i<GridTools.Length;i++)ToolTile(i);
            y+=191;
            Tile("Pin app or script","",()=>{
                var point=PointToScreen(new Point(Px(W/2),Px(26)));
                Close();
                if(AddApp!=null)AddApp(point);
            },null,false,"\uE710");
            if(features.Config.HideWindowsBar)
            {
                Tile("Show Windows taskbar","",()=>{
                    Close();
                    if(RestoreWindowsBar!=null)RestoreWindowsBar();
                },"Ctrl + Alt + Shift + T",false,"\uE7F4");
            }
        }
    }
}
