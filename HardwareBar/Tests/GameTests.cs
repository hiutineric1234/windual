using System;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.IO;
using HardwareBar;
using Shortcut=HardwareBar.Shortcut;

internal static class GameTests
{
    sealed class TestRun : IFrameRun
    {
        public bool Cancelled;
        public Task<FrameSample> Result{get;private set;}
        public TestRun(FrameSample data)
        {
            Result=data==null?new TaskCompletionSource<FrameSample>().Task:Task.FromResult(data);
        }
        public void Cancel(){Cancelled=true;}
    }
    static void Check(bool ok,string message)
    {
        if(!ok)throw new Exception(message);
        Console.WriteLine("PASS  "+message);
    }
    internal static void Run(string path)
    {
        var area=new Rectangle(-780,-1440,2560,1440);
        var window=new VideoWindow{Handle=new IntPtr(12345),Pid=1234,Original=area};
        var both=new DesktopState{Video=window,League=455};
        var browser=new DesktopState{Video=window};
        var ordinary=new Rectangle(area.Left-8,area.Top-8,area.Width+16,area.Height+16);
        Check(DesktopScan.Fills(area,area,0x15070000,true) &&
            !DesktopScan.Fills(ordinary,area,0x17cf0000,true) &&
            !DesktopScan.Fills(window.Inset,area,0x15070000,true) &&
            DesktopScan.Fills(new Rectangle(area.X,area.Y,area.Width,area.Height-1),area,0,true) &&
            !DesktopScan.Fills(new Rectangle(0,0,2560,1440),area,0,false),
            "Fullscreen on an upper monitor, normal maximized windows and Chrome's one-pixel tolerance");
        Check(DesktopScan.IsCandidate(area,area,false) && !DesktopScan.IsCandidate(new Rectangle(0,0,2560,1440),area,true) &&
            !DesktopScan.IsCandidate(new Rectangle(-760,-1430,110,180),area,false) &&
            DesktopScan.IsCandidate(new Rectangle(-760,-1430,110,180),area,true),"Occlusion and foreground selection");
        var cfg=new Settings{Gaming=GameMode.Inset};
        var saved=cfg.ToLines();
        Check(Settings.ParseLines(saved).Gaming==GameMode.Inset &&
            Settings.ParseLines(saved.Take(31).ToArray()).Gaming==GameMode.Quiet,"Old layouts default to Quiet, never an automatic resize");
        saved[31]="99";Check(Settings.ParseLines(saved).Gaming==GameMode.Quiet,"Unknown gaming preference resets safely");

        var actual=area;int moves=0,reads=0;
        Func<VideoWindow,Rectangle?> current=v=>{reads++;return actual;};
        Func<VideoWindow,bool,bool> move=(v,crop)=>{moves++;actual=crop?v.Inset:v.Original;return true;};
        using(var session=new GameVideo(new ChromeInset(current,move)))
        {
            session.Update(browser,GameMode.Inset,100);
            session.Update(new DesktopState{League=455},GameMode.Inset,1300);
            session.Update(both,GameMode.Off,1800);
            session.Update(both,GameMode.Quiet,3300);
            Check(session.Quiet && moves==0 && reads==0,"No window edits while idle or in Quiet mode");
            session.Update(both,GameMode.Inset,3700);session.Update(both,GameMode.Inset,4300);
            for(int i=0;i<300;i++)session.Update(both,GameMode.Inset,4800+i*500);
            Check(moves==1 && session.Adjustment.Applied && actual==window.Inset,"Inset applies once and stays stable");
            session.Update(browser,GameMode.Inset,155000);
            session.Update(browser,GameMode.Inset,155500);
            Check(moves==2 && actual==area && !session.Quiet,"Leaving the game restores original browser bounds");
            session.Update(both,GameMode.Inset,156000);session.Update(both,GameMode.Inset,158000);
            actual=new Rectangle(40,50,880,530);
            session.Update(new DesktopState(),GameMode.Inset,158500);
            Check(moves==3 && actual.X==40 && session.Adjustment.Window==null,"Do not restore over a user move, disconnect or fullscreen exit");
        }
        actual=area;
        int refusals=0;
        using(var session=new GameVideo(new ChromeInset(current,(a,b)=>{refusals++;return true;})))
        {
            for(int i=0;i<60;i++)session.Update(both,GameMode.Inset,i*500);
            Check(refusals==1 && session.Adjustment.Refused!=null && session.Quiet,"A browser rejecting the resize stays in Quiet without resize loops");
        }
        int count=0;
        using(var session=new GameVideo(new ChromeInset(current,move),id=>{
            if(id!=455)throw new Exception("Unexpected target");
            return new TestRun(new FrameSample{Displayed=true,Count=1500,P99=++count==1?23:11});
        }))
        {
            session.Arm(0);session.Update(browser,GameMode.Quiet,1);
            session.Update(both,GameMode.Quiet,2000);
            session.Update(both,GameMode.Quiet,7000);session.Update(both,GameMode.Quiet,19000);
            session.Update(both,GameMode.Quiet,19500);session.Update(both,GameMode.Quiet,20000);
            session.Update(both,GameMode.Quiet,21500);session.Update(both,GameMode.Quiet,33500);
            Check(count==2 && !session.Testing && session.Normal.P99==23 && session.Inset.P99==11 && actual==area,
                "Two-pass frame test stores both samples and restores the selected mode");
            session.Arm(34000);session.Update(browser,GameMode.Quiet,935000);
            Check(!session.Testing && count==2,"An unused one-shot test expires");
        }
        var slow=new TestRun(null);
        using(var session=new GameVideo(new ChromeInset(current,move),id=>slow))
        {
            session.Arm(0);session.Update(both,GameMode.Quiet,0);session.Update(both,GameMode.Quiet,5000);
            session.Update(browser,GameMode.Quiet,5500);
            Check(slow.Cancelled && !session.Testing && session.Normal==null,"Focus loss cancels only the current timing test");
        }
        CheckFrames();
        Flyout.TestGamingPage(path);
        Check(true,"Display page links, game controls, no scrolling at 100, 150 and 200 percent");
    }
    static void CheckFrames()
    {
        var r=new FrameReader(42);
        r.Line("Application,ProcessID,SwapChainAddress,Dropped,msBetweenPresents,msBetweenDisplayChange");
        for(int i=0;i<1210;i++)
        {
            r.Line("Other,43,aaaa,0,5,8.1");
            r.Line("Game,42,feed,0,7.5,"+(i%50==0?"24.9":"8.3"));
            if(i%2==0)r.Line("Game,42,small,0,19,19");
            if(i%40==0)r.Line("Game,42,feed,1,7.5,999");
        }
        r.Line("bad data");r.Line("Game,42,feed,0,invalid,NaN");
        var result=r.Finish(9000);
        Check(result.Displayed && result.Median==8.3 && result.P99==24.9 && result.Count==1209,
            "Per-PID swap chain, dropped frames and displayed interval percentiles");
        var fallback=new FrameReader(42);
        fallback.Line("ProcessID,SwapChainAddress,MsBetweenPresents");
        for(int i=0;i<301;i++)fallback.Line("42,0x0,10.5");
        var s=fallback.Finish(3000);
        Check(!s.Displayed && s.P99==10.5 && fallback.Finish(9000).Error!=null &&
            new FrameReader(42).Finish(1).Error!=null,"Submission fallback and insufficient-frame warning");
    }
}
namespace HardwareBar
{
    internal sealed partial class Flyout
    {
        internal static void TestGamingPage(string path)
        {
            var a=new Rectangle(-780,-1440,2478,1440);
            var cfg=new Settings();
            var previous=Theme.Current;
            Theme.Current=cfg;
            try{
                foreach(float scale in new[]{1f,1.5f,2f})
                using(var tools=new BarTools(cfg))
                using(var f=new Flyout(new PanelAnchor(new Rectangle(a.Right,a.Y,82,1440),
                    new Rectangle(a.Right,-600,82,40),BarEdge.Right,a,scale),Item.Display,
                    ()=>new Reading(),true,new System.Collections.Generic.List<Shortcut>(),IntPtr.Zero,tools))
                {
                    f.Fixtures();f.Build();
                    if(!f.FitsTestPage() || !a.Contains(f.Bounds))throw new Exception("Display scroll");
                    f.ClickRow("Game + video");
                    f.dual=true;f.Build();
                    if(f.title!="Game + video" || !f.gamePage || !f.FitsTestPage() || !a.Contains(f.Bounds))
                        throw new Exception("Game panel navigation");
                    if(FrameRun.Available)
                    {
                        f.ClickRow("Compare modes");
                        if(!tools.Game.Testing)throw new Exception("Arm test");
                        f.ClickRow("Waiting for both screens");
                        if(tools.Game.Testing)throw new Exception("Stop test");
                    }
                    tools.Game.Last="";
                    tools.Game.Normal=new FrameSample{Median=3.9,P99=14.8,Displayed=true};
                    tools.Game.Inset=new FrameSample{Median=4.3,P99=8.2,Displayed=true};
                    f.Build();
                    if(!f.FitsTestPage() || !a.Contains(f.Bounds))throw new Exception("Results do not fit");
                    f.Picture(Path.Combine(path,"SampleGame"+(int)(100*scale)));
                }
            }finally{Theme.Current=previous;}
        }
    }
}
