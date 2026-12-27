using System;
using System.Drawing;

namespace HardwareBar
{
    internal static class Theme
    {
        public static readonly Color[] Bases={
            Color.FromArgb(12,21,34),Color.FromArgb(16,16,18),Color.FromArgb(35,40,48),
            Color.FromArgb(12,37,36),Color.FromArgb(31,23,47)};
        public static readonly Color[] Accents={
            Color.FromArgb(113,195,255),Color.FromArgb(95,225,194),Color.FromArgb(194,171,255),
            Color.FromArgb(255,200,118),Color.FromArgb(255,145,177)};
        public static Settings Current=new Settings();
        public static Color Surface {get{return Current.Glass ? WindowsGlass.Base : Bases[Current.Background];}}
        public static Color Accent {get{return Current.Glass ? WindowsGlass.Accent : Accents[Current.Accent];}}
        public static Color Mix(Color from,Color to,float amount)
        {
            float f=Math.Max(0,Math.Min(1,amount));
            return Color.FromArgb((int)(from.R+(to.R-from.R)*f),(int)(from.G+(to.G-from.G)*f),
                (int)(from.B+(to.B-from.B)*f));
        }
        public static Color Raised {get{return Mix(Surface,Color.White,Current.Glass?.112f:.074f);}}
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
        void AppearancePage()
        {
            Header("Appearance","\uE790");
            var cfg=features.Config;
            Choices(new[]{"Style","Motion & sound"},effectsPage?1:0,i=>{
                effectsPage=i==1;offset=0;PlayTransition(i==0?-1:1);
            });
            if(effectsPage){EffectsPage();return;}
            Caption("Window style");
            Choices(new[]{"Windows glass","Custom"},cfg.Glass?0:1,i=>{
                cfg.Glass=i==0;offset=0;UpdateStyle();
            });
            if(cfg.Glass)
            {
                Note(WindowsGlass.Transparency ?
                    "Colors follow your Windows accent. Text and icons stay sharp." :
                    "Windows transparency is off. The bar uses a solid tint.");
                Caption("Glass tint");
            }
            else
            {
                string[] tones={"Navy","Black","Graphite","Forest","Plum"};
                string[] accents={"Sky","Mint","Violet","Amber","Rose"};
                Caption("Background   ·   "+tones[cfg.Background]);
                Palette(Theme.Bases,cfg.Background,i=>cfg.Background=i);
                Caption("Accent   ·   "+accents[cfg.Accent]);
                Palette(Theme.Accents,cfg.Accent,i=>cfg.Accent=i);
                Caption("Toolbar opacity");
            }
            Choices(new[]{"60%","70%","80%","90%","100%"},(cfg.Opacity-60)/10,i=>{cfg.Opacity=60+i*10;UpdateStyle();});
            Caption("Control icon size");
            Choices(new[]{"80%","90%","100%","110%","120%"},(cfg.IconSize-80)/10,i=>{cfg.IconSize=80+i*10;UpdateStyle();});
            Caption("Panel and floating bar corners");
            Choices(new[]{"Rounded","Square"},cfg.Rounded?0:1,i=>{cfg.Rounded=i==0;UpdateStyle();});
            y+=8;
            Tile("Restore original appearance","",()=>{
                cfg.Glass=false;cfg.Background=cfg.Accent=0;cfg.Opacity=cfg.IconSize=100;cfg.Rounded=true;UpdateStyle();
            },null,false,"\uE777");
        }
    }
}
