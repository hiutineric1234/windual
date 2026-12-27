using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace HardwareBar
{
    // Elapsed time, not the number of UI ticks, determines the remaining duration.
    internal sealed class Countdown
    {
        internal enum Stage { Ready, Running, Paused, Finished }
        public Stage State {get;private set;}
        public event Action Changed;
        void Change(Stage next)
        {
            State=next;
            if(Changed!=null)Changed();
        }
        public int Duration=300;
        readonly Func<long> now;
        long due,left,ended;
        public Countdown(Func<long> clock=null)
        {
            var elapsed=Stopwatch.StartNew();
            now=clock??(()=>elapsed.ElapsedMilliseconds);
        }
        public void Start()
        {
            if(State==Stage.Running || Duration<=0 || Duration>86399)return;
            due=now()+(State==Stage.Paused?left:Duration*1000L);
            Change(Stage.Running);
        }
        public void Pause()
        {
            if(State!=Stage.Running)return;
            left=due-now();
            if(left>0)Change(Stage.Paused);else Check();
        }
        public void Reset(){Change(Stage.Ready);}
        public bool Check()
        {
            if(State!=Stage.Running || now()<due)return false;
            ended=now();Change(Stage.Finished);return true;
        }
        public bool Active { get{return State!=Stage.Ready;} }
        public bool Finished { get{return State==Stage.Finished;} }
        public int RemainingMs
        {
            get
            {
                if(State==Stage.Ready)return Duration*1000;
                if(Finished)return 0;
                return (int)Math.Max(0,State==Stage.Paused?left:due-now());
            }
        }
        public int Seconds {get{return (RemainingMs+999)/1000;}}
        public float Remaining {get{return Duration>0?Math.Min(1,RemainingMs/(Duration*1000f)):0;}}
        public double FinishAge {get{return Finished?(now()-ended)/1000d:0;}}
        public static string DurationText(int t)
        {
            string text=t>=3600?(t/3600)+" hr ":"";
            if(t/60%60!=0)text+=(t/60%60)+" min ";
            if(t%60!=0 || t==0)text+=(t%60)+" sec";
            return text.Trim();
        }
        public static string Clock(int t)
        {
            return (t>=3600?(t/3600).ToString("00")+":":"")+(t/60%60).ToString("00")+":"+(t%60).ToString("00");
        }
        public string Status
        {
            get {return Finished?"Time’s up":(State==Stage.Paused?"Paused   ":"")+Clock(Seconds);}
        }
    }

    internal sealed partial class Flyout
    {
        // A single row of equal-size controls with distinct hit targets.
        void Choices(string[] names,int active,Action<int> select,int height=39)
        {
            int w=(Body+6)/names.Length;
            Block(height,(g,r,hovered)=>{
                for(int i=0;i<names.Length;i++)
                {
                    var box=new Rectangle(r.Left+i*w,r.Y,w-6,r.Height);
                    bool chosen=i==active;
                    Fill(g,box,8,chosen?Blue:Card);
                    Label(g,names[i],box,13,chosen?Strip.Base:Ink,StringAlignment.Center);
                }
            },p=>{int i=p.X/w;if(i<names.Length && p.X%w<w-6)select(i);});
            y+=6;
        }
        void DrawTimer(Graphics g,Rectangle r)
        {
            var t=features.Timer;
            Fill(g,r,14,Card);
            int x=r.X+r.Width/2, cy=r.Y+r.Height/2;
            if(t.Finished)
            {
                bool animate=features.Config.Alert!=1 && Theme.Animate;
                TimerArt.Emblem(g,x,r.Y+56,33,animate?t.FinishAge:2);
                Label(g,"Time’s up",new Rectangle(r.X,r.Y+102,r.Width,36),24,Ink,StringAlignment.Center);
                Label(g,Countdown.DurationText(t.Duration)+" countdown",
                    new Rectangle(r.X,r.Y+139,r.Width,25),14,Sub,StringAlignment.Center);
                return;
            }
            bool paused=t.State==Countdown.Stage.Paused;
            Color color=paused?Sub:Blue;
            var circle=new Rectangle(x-76,cy-76,152,152);
            using(var track=new Pen(Line,5))g.DrawEllipse(track,circle);
            float arc=360*t.Remaining;
            if(arc>0)
            using(var gradient=new LinearGradientBrush(circle,paused?Sub:Mint,color,32f))
            using(var pen=new Pen(gradient,5){StartCap=LineCap.Round,EndCap=LineCap.Round})
                g.DrawArc(pen,circle,-90,arc);
            using(var tick=new Pen(Color.FromArgb(97,Sub),1.3f))
            {
                for(int n=0;n<12;n++)
                {
                    double a=n*Math.PI/6;
                    float u=(float)Math.Cos(a),v=(float)Math.Sin(a);
                    g.DrawLine(tick,x+u*63,cy+v*63,x+u*67,cy+v*67);
                }
            }
            double angle=(arc-90)*Math.PI/180;
            int xx=x+(int)Math.Round(76*Math.Cos(angle)), yy=cy+(int)Math.Round(76*Math.Sin(angle));
            Fill(g,new Rectangle(xx-8,yy-8,16,16),8,Color.FromArgb(60,color));
            Fill(g,new Rectangle(xx-4,yy-4,8,8),4,Ink);
            int secondsLeft=t.Seconds;
            Label(g,Countdown.Clock(secondsLeft),new Rectangle(x-71,cy-37,142,50),secondsLeft>=3600?23:33,
                Ink,StringAlignment.Center);
            string status=paused?"Paused":"Ends "+DateTime.Now.AddMilliseconds(t.RemainingMs).ToString("HH:mm");
            Label(g,status,new Rectangle(x-62,cy+13,124,25),13,color,StringAlignment.Center);
        }

        void AlertOptions()
        {
            var cfg=features.Config;
            Block(35,(g,r,h)=>{
                Label(g,"When the timer ends",new Rectangle(r.Left,r.Top,210,35),13,Sub);
            });
            // The caption and preview share a row but have separate hit targets.
            parts[parts.Count-1].Rect.Width=Body-104;
            parts.Add(new Part{Rect=new Rectangle(W-114,y-34,98,30),Hint="Preview alert",
                Draw=(g,r,h)=>{
                    Fill(g,r,8,h?Bright:Card);
                    Symbol(g,"\uE768",new Rectangle(r.Left+5,r.Top,24,r.Height),12,Blue);
                    Label(g,"Preview",new Rectangle(r.Left+28,r.Top,67,r.Height),13,Blue);
                },Click=p=>{
                    if(features.PreviewAlert!=null)
                        message=features.PreviewAlert(this)?null:"Sound unavailable. Check the output device.";
                }});
            Choices(new[]{"Visual","Sound","Both"},cfg.Alert,i=>{
                cfg.Alert=i;
                if(i!=0 && cfg.TimerLevel==0)cfg.TimerLevel=80;
                cfg.Save();
            },36);
            if(cfg.Alert==0)return;
            y+=3;
            Choices(new[]{"Glass","Wood"},cfg.TimerTone,i=>{cfg.TimerTone=i;cfg.Save();},35);
            Choices(new[]{"Play once","Play twice","Play 3 times"},cfg.TimerPlays-1,i=>{
                cfg.TimerPlays=i+1;cfg.Save();
            },35);
            Slider("Alert volume",cfg.TimerLevel,value=>{
                cfg.TimerLevel=value;
                if(value==0)cfg.Alert=0;
                cfg.Save();
            });
        }

        void CountdownPage()
        {
            var t=features.Timer;
            Header("Timer","\uE916");
            int remaining=t.Seconds;
            if(!t.Active)
            {
                Block(29,(g,r,h)=>{
                    string[] units={"Hours","Minutes","Seconds"};
                    for(int i=0;i<3;i++)
                        Label(g,units[i],new Rectangle(r.X+i*110,r.Y,104,r.Height),13,Sub,StringAlignment.Center);
                });
                Block(118,(g,r,h)=>{
                    int[] values={remaining/3600,remaining/60%60,remaining%60};
                    for(int i=0;i<3;i++)
                    {
                        var box=new Rectangle(r.X+110*i,r.Top,104,r.Height);
                        Fill(g,box,12,Card);
                        Symbol(g,"\uE70E",new Rectangle(box.X,r.Y,104,34),14,Blue);
                        Label(g,values[i].ToString("00"),new Rectangle(box.X,r.Y+28,104,62),34,Ink,StringAlignment.Center);
                        Symbol(g,"\uE70D",new Rectangle(box.X,r.Bottom-34,104,34),14,Blue);
                    }
                },p=>{
                    int i=p.X/110,unit=i==0?3600:i==1?60:1,range=i==0?24:60;
                    int value=t.Duration/unit%range;
                    if(p.X%110<104 && (p.Y<42 || p.Y>=76))
                        t.Duration+=(((value+(p.Y<42?1:-1)+range)%range)-value)*unit;
                });
                y+=8;
                var presets=new[]{30,60,300,600,1500};
                Choices(new[]{"30 sec","1 min","5 min","10 min","25 min"},Array.IndexOf(presets,t.Duration),i=>t.Duration=presets[i],35);
            }
            else
            {
                Block(186,(g,r,h)=>DrawTimer(g,r));
                y+=8;
            }
            if(!t.Finished)AlertOptions();
            y+=5;
            if(!t.Active)
            {
                Choices(new[]{t.Duration==0?"Choose a duration":"Start countdown"},t.Duration==0?-1:0,
                    i=>{if(t.Duration>0){if(SourceBar!=null)features.TimerScreen=SourceBar.Target.DeviceName;t.Start();}},44);
            }
            else
            {
                Choices(new[]{t.State==Countdown.Stage.Running?"Pause":t.Finished?"Repeat":"Resume",t.Finished?"Dismiss":"Reset"},0,i=>{
                    if(i==1)t.Reset();
                    else if(t.State==Countdown.Stage.Running)t.Pause();
                    else {if(SourceBar!=null)features.TimerScreen=SourceBar.Target.DeviceName;t.Start();}
                },44);
            }
        }
    }
}
