using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace HardwareBar
{
    internal static class Theme
    {
        public static Color[] Bases {get{return ColorStyles.Bases;}}
        public static Color[] Accents {get{return ColorStyles.Accents;}}
        public static Settings Current=new Settings();
        public static Color Surface {get{return ColorStyles.Current.Background;}}
        public static Color Accent {get{return ColorStyles.Current.Accent;}}
        public static Color Secondary {get{return ColorStyles.Current.Secondary;}}
        public static Color Mix(Color from,Color to,float amount)
        {
            float f=Math.Max(0,Math.Min(1,amount));
            return Color.FromArgb((int)(from.R+(to.R-from.R)*f),(int)(from.G+(to.G-from.G)*f),
                (int)(from.B+(to.B-from.B)*f));
        }
        public static Color Raised {get{return ColorStyles.Current.Surface;}}
        public static Color Track {get{return Mix(Surface,Color.White,.172f);}}
        public static Color Marked {get{return Mix(Raised,Accent,.105f);}}
        public static bool Animate {get{return Current.Motion>0 && System.Windows.Forms.SystemInformation.IsMenuAnimationEnabled;}}
        public static Color Shade(int delta)
        {
            var c=Surface;
            return Color.FromArgb(c.R+delta,c.G+delta,c.B+delta);
        }
    }

    internal sealed partial class BarTools : IDisposable
    {
        public Settings Config;
        public readonly Countdown Timer;
        public readonly Calculator Calc=new Calculator();
        public readonly GameVideo Game=new GameVideo();
        public readonly Exchange Exchange=new Exchange();
        public readonly LocalDeck Deck=new LocalDeck();
        public bool LocalMode;
        public string MediaKey="";
        public readonly ClipHistory Clips;
        public readonly PerformanceHistory Trends=new PerformanceHistory();
        public Action Repaint;
        public Action<FeedbackCue> PlaySound;
        public void Feedback(FeedbackCue cue){if(PlaySound!=null)PlaySound(cue);}
        public Func<Flyout,bool> PreviewAlert;
        public string TimerScreen;
        public BarTools(Settings config,Countdown timer=null,ClipHistory history=null)
        {
            Config=config;Timer=timer??new Countdown();Clips=history??new ClipHistory();
        }
        public void Dispose(){Game.Dispose();Deck.Dispose();Clips.Dispose();}
    }

    internal sealed partial class Flyout
    {
        void Palette(Color[] colors,int selected,Action<int> choose)
        {
            Block(43,(g,r,h)=>{
                int step=(Body+6)/colors.Length;
                for(int i=0;i<colors.Length;i++)
                {
                    Rectangle swatch=new Rectangle(r.Left+i*step,r.Y,step-6,39);
                    Fill(g,swatch,9,i==selected?Ink:Line);
                    swatch.Inflate(-2,-2);
                    Fill(g,swatch,7,colors[i]);
                    if(i==selected)Symbol(g,"\uE73E",swatch,16,colors[i].GetBrightness()>.45?Strip.Base:Ink);
                }
            },p=>{
                int step=(Body+6)/colors.Length;
                if(p.X%step<step-6 && p.Y<39){choose(p.X/step);UpdateStyle();}
            });
        }
        void UpdateStyle()
        {
            features.Config.Save();
            if(features.Repaint!=null)features.Repaint();
        }
        internal void Restyle()
        {
            BackColor=Strip.Base;
            ApplyGlass();
            if(search!=null)search.BackColor=Card;
            outlineRadius=-1;
            Build();
        }
        bool effectsPage;
        void EffectsPage()
        {
            var cfg=features.Config;
            Caption("Motion");
            Choices(new[]{"Off","Fade","Full"},cfg.Motion,i=>{
                cfg.Motion=i;UpdateStyle();PlayTransition(1);
            });
            Note(!System.Windows.Forms.SystemInformation.IsMenuAnimationEnabled?
                "Windows animations are off.":"Full adds panel transitions and enlarges icons as you hover.");
            Caption("Interface sounds");
            Slider("Tap volume",cfg.InterfaceLevel,n=>{
                cfg.InterfaceLevel=n;cfg.Save();
                features.Feedback(FeedbackCue.Open);
            });
            Tile(cfg.InterfaceLevel==0?"Sounds off":"Preview tap",cfg.InterfaceLevel==0?"Turn on":"Play",()=>{
                if(cfg.InterfaceLevel==0){cfg.InterfaceLevel=30;cfg.Save();}
                features.Feedback(FeedbackCue.Pin);
            },null,false,cfg.InterfaceLevel==0?"\uE74F":"\uE768");
            if(cfg.InterfaceLevel>0)Tile("Mute interface sounds","",()=>{cfg.InterfaceLevel=0;cfg.Save();},null,false,"\uE74F");
            Note("Taps play on open, back and confirm. Timer alerts have a separate volume.");
        }
        bool sizingPage;
        void StyleCard(int index,int x,int topY,int width)
        {
            var cfg=features.Config;
            var p=ColorStyles.Get(index);
            bool selected=cfg.ColorStyle==index;
            parts.Add(new Part{Rect=new Rectangle(x,topY,width,72),Hint=p.Name,Click=point=>{
                cfg.ColorStyle=index;
                UpdateStyle();
            },Draw=(g,r,hot)=>{
                using(var path=Strip.Round(r.X,r.Y,r.Width,r.Height,12))
                using(var sky=new LinearGradientBrush(r,Theme.Mix(p.Glow,p.Background,.15f),p.Background,52f))
                {
                    var state=g.Save();
                    g.SetClip(path,CombineMode.Intersect);
                    g.FillPath(sky,path);
                    // A small sample of the accent, reflected edge and card surface.
                    var band=new Rectangle(r.X-22,r.Y+20,r.Width+72,100);
                    using(var front=new LinearGradientBrush(band,p.Shade,p.Background,67f))
                    using(var line=new Pen(Color.FromArgb(160,p.Secondary),1.4f))
                    {
                        g.FillEllipse(front,band);g.DrawEllipse(line,band);
                    }
                    using(var spot=new SolidBrush(p.Accent))g.FillEllipse(spot,r.X+12,r.Y+11,16,16);
                    using(var spot=new SolidBrush(p.Secondary))g.FillEllipse(spot,r.X+23,r.Y+15,12,12);
                    using(var baseBrush=new SolidBrush(Color.FromArgb(209,p.Background)))
                        g.FillRectangle(baseBrush,r.X,r.Y+42,r.Width,30);
                    g.Restore(state);
                    using(var edge=new Pen(selected?p.Accent:Color.FromArgb(hot?170:56,p.Accent),selected?2:1))
                        g.DrawPath(edge,path);
                }
                if(selected)
                {
                    var check=new Rectangle(r.Right-27,r.Top+8,19,19);
                    Fill(g,check,10,p.Accent);Symbol(g,"\uE73E",check,11,p.Background);
                }
                Label(g,p.Name,new Rectangle(r.X,r.Y+41,r.Width,30),13,selected?p.Accent:Ink,StringAlignment.Center);
            }});
        }
        void ColorsPage()
        {
            var cfg=features.Config;
            Caption("Color style");
            for(int i=0;i<ColorStyles.Count;i++)
                StyleCard(i,16+i%3*110,y+i/3*80,104);
            y+=160;
            Caption("Finish");
            int finish=!cfg.Glass?3:cfg.Material==1?0:cfg.Material==2?2:1;
            Choices(new[]{"Clear","Regular","Frosted","Solid"},finish,i=>{
                cfg.Glass=i!=3;
                if(cfg.Glass)cfg.Material=i==0?1:i==1?0:2;
                UpdateStyle();
            });
            if(cfg.ColorStyle==ColorStyles.Custom)Note("Using your custom colors from Layout.");
            if(cfg.Glass && !WindowsGlass.Transparency)Note("Windows transparency is off. A solid tint is active.");
            Caption("Also match colors in");
            Choices(new[]{"Neither","Sable","Flow","Both"},(cfg.SyncBrowser?1:0)+(cfg.SyncIme?2:0),i=>{
                cfg.SyncBrowser=(i&1)!=0;cfg.SyncIme=(i&2)!=0;UpdateStyle();
            });
            if(ColorStyles.Failed)
                Tile("Couldn't update the shared colors","Retry",UpdateStyle);
            else Note("Sable browser and Flow IME can follow this style.");
            var wallpaper=System.IO.Path.Combine(Windual.Root,"Wallpapers","Afterglow.png");
            if(System.IO.File.Exists(wallpaper))
                Tile("Afterglow wallpaper","Preview",()=>Host.Run(wallpaper),null,false,"\uEB9F");
        }
        void AppearancePage()
        {
            Header("Appearance","\uE790");
            var cfg=features.Config;
            int tab=effectsPage?2:sizingPage?1:0;
            Choices(new[]{"Colors","Layout","Effects"},tab,i=>{
                effectsPage=i==2;sizingPage=i==1;offset=0;
                if(i!=tab)PlayTransition(i<tab?-1:1);
            });
            if(effectsPage){EffectsPage();return;}
            if(!sizingPage){ColorsPage();return;}
            bool custom=cfg.ColorStyle==ColorStyles.Custom;
            if(!custom)
                Tile("Custom colors","Edit",()=>{cfg.ColorStyle=ColorStyles.Custom;UpdateStyle();},null,false,"\uE790");
            else
            {
                string[] tones={"Navy","Black","Graphite","Forest","Plum"};
                string[] accents={"Sky","Mint","Violet","Amber","Rose"};
                Caption("Background   ·   "+tones[cfg.Background]);
                Palette(Theme.Bases,cfg.Background,i=>cfg.Background=i);
                Caption("Accent   ·   "+accents[cfg.Accent]);
                Palette(Theme.Accents,cfg.Accent,i=>cfg.Accent=i);
            }
            Caption(cfg.Glass?"Glass tint":"Toolbar opacity");
            Choices(new[]{"60%","70%","80%","90%","100%"},(cfg.Opacity-60)/10,i=>{cfg.Opacity=60+i*10;UpdateStyle();});
            Caption("Control icon size");
            Choices(new[]{"80%","90%","100%","110%","120%"},(cfg.IconSize-80)/10,i=>{cfg.IconSize=80+i*10;UpdateStyle();});
            Caption("Panel and floating bar corners");
            Choices(new[]{"Rounded","Square"},cfg.Rounded?0:1,i=>{cfg.Rounded=i==0;UpdateStyle();});
            y+=8;
            Tile("Restore original appearance","",()=>{
                cfg.Glass=false;cfg.ColorStyle=ColorStyles.Custom;cfg.Material=cfg.Background=cfg.Accent=0;cfg.Opacity=cfg.IconSize=100;cfg.Rounded=true;UpdateStyle();
            },null,false,"\uE777");
        }
    }
}
