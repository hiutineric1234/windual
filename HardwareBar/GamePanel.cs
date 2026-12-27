using System;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace HardwareBar
{
    internal sealed partial class Flyout
    {
        bool gamePage;
        string mainName="Main display",videoName="Second display",mainRate="—",videoRate="—";
        bool dual;
        void ReadGameScreens()
        {
            Screen main=Screen.PrimaryScreen;
            Screen other=Screen.AllScreens.Where(s=>!s.Primary).OrderBy(s=>s.Bounds.Top).FirstOrDefault();
            dual=other!=null;
            mainName=Monitors.Name(main);
            mainRate=Monitors.Rate(main);
            videoName=dual?Monitors.Name(other):"Connect a second display";
            videoRate=dual?Monitors.Rate(other):"—";
        }
        void MonitorLine(Graphics g,Rectangle r,int row,string icon,string title,string model,string rate,bool ready)
        {
            int left=r.Left+12,top=r.Top+row*54+7;
            Color mark=ready?Mint:Blue;
            var box=new Rectangle(left,top+4,34,34);
            Fill(g,box,10,Color.FromArgb(26,mark));
            Symbol(g,icon,box,17,mark);
            Label(g,title,new Rectangle(left+45,top,181,23),14,Ink);
            Label(g,model,new Rectangle(left+45,top+21,181,21),12,Sub);
            Label(g,rate,new Rectangle(r.Right-87,top+8,74,26),15,mark,StringAlignment.Far);
        }
        void TestResult()
        {
            var game=features.Game;
            var a=game.Normal;var b=game.Inset;
            Caption(a.Displayed?"Last test   ·   Displayed frames":"Last test   ·   Submitted frames");
            Block(101,(g,r,h)=>{
                Fill(g,r,12,Card);
                for(int i=0;i<3;i++)
                {
                    int top=r.Top+4+i*31;
                    var data=i==0?null:i==1?a:b;
                    Label(g,i==0?"Mode":i==1?"Quiet":"Inset",new Rectangle(r.X+14,top,84,29),13,i==0?Sub:Ink);
                    for(int col=0;col<2;col++)
                    {
                        string label=col==0?"Median":"P99";
                        if(data!=null)label=(col==0?data.Median:data.P99).ToString("0.00",CultureInfo.CurrentCulture)+" ms";
                        bool lower=col==1 && data!=null && data.P99==Math.Min(a.P99,b.P99) && Math.Abs(a.P99-b.P99)>.01;
                        Label(g,label,new Rectangle(r.X+98+col*107,top,103,29),13,lower?Mint:i==0?Sub:Ink,StringAlignment.Far);
                    }
                    if(i==0)Fill(g,new Rectangle(r.X+13,top+30,r.Width-26,1),1,Line);
                }
            });
            Note("A lower P99 means shorter slow frames.");
        }
        void GamePage()
        {
            var game=features.Game;
            var cfg=features.Config;
            Header("Game + video","\uE7FC");
            Block(108,(g,r,h)=>{
                Fill(g,r,14,Theme.Mix(Card,Blue,.035f));
                MonitorLine(g,r,0,"\uE714","Chrome fullscreen",videoName,videoRate,game.VideoReady);
                MonitorLine(g,r,1,"\uE7FC","League of Legends",mainName,mainRate,game.GameReady);
                Fill(g,new Rectangle(r.X+14,r.Y+54,r.Width-28,1),1,Line);
            });
            Caption("During a match");
            Choices(new[]{"Off","Quiet","Inset"},(int)cfg.Gaming,i=>{
                if((int)cfg.Gaming==i)return;
                if(game.Testing)game.Cancel("Test cancelled.");
                cfg.Gaming=(GameMode)i;cfg.Save();
                game.Last="";offset=0;features.Feedback(FeedbackCue.Pin);
            });
            if(cfg.Gaming==GameMode.Off)Note("Keep normal toolbar activity and leave Chrome at its original size.");
            else if(cfg.Gaming==GameMode.Quiet)Note("Pause toolbar readings while League is focused and fullscreen Chrome covers the other screen.");
            else Note("Quiet mode plus a 2 px trim at the bottom of Chrome. Switching away restores its size.");
            if(cfg.Gaming!=GameMode.Off && !cfg.HideFullscreen)
                Note("Enable “Hide over full-screen apps” to let readings pause when the toolbar is covered.");
            if(!dual){Note("Extend your desktop across two displays to use this tool.");return;}
            if(!FrameRun.Available && !game.Testing)
                Note("The frame test needs the AMD PresentMon utility. You can still select either mode.");
            else
            {
                if(game.Normal==null || game.Testing)Caption("League frame test");
                bool active=game.Testing;
                if(active)
                {
                    string status=game.Stage==GameVideo.Phase.Armed?"Waiting for both screens":game.Stage==GameVideo.Phase.Settle?
                        "Getting ready":game.Stage==GameVideo.Phase.Original?"Measuring Quiet":"Measuring Inset";
                    Tile(status,"Cancel",()=>game.Cancel("Test cancelled."),"Keep League in focus",true,"\uE71A");
                    Note("Starts after 5 seconds of play. Waiting expires after 15 minutes.");
                }
                else
                {
                    Tile("Compare modes","Start",()=>{game.Arm(game.Now);features.Feedback(FeedbackCue.Pin);},
                        "12 seconds per mode",false,"\uE9D9");
                    Note("Play with Chrome fullscreen. The test briefly trims 2 px and restores your selected mode.");
                }
            }
            if(!game.Testing && game.Last.Length!=0 && !game.Last.StartsWith("Test complete"))
                Note(game.Last);
            if(!game.Testing && game.Normal!=null && game.Inset!=null)TestResult();
        }
    }
}
