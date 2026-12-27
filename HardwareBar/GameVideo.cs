using System;
using System.Diagnostics;
using System.Drawing;

namespace HardwareBar
{
    internal enum GameMode { Off, Quiet, Inset }

    // Keep ownership only while Chrome still has the rectangle that we set.
    // One request per engagement. Don't fight a browser that insists on fullscreen.
    internal sealed class ChromeInset
    {
        internal VideoWindow Window,Refused;
        internal bool Applied;
        long sent,restoreSent;
        bool restoring;
        readonly Func<VideoWindow,Rectangle?> read;
        readonly Func<VideoWindow,bool,bool> resize;
        internal ChromeInset(Func<VideoWindow,Rectangle?> current=null,Func<VideoWindow,bool,bool> move=null)
        {
            read=current??Bounds;
            resize=move??DesktopScan.Resize;
        }
        static Rectangle? Bounds(VideoWindow video)
        {
            Rectangle current;
            return DesktopScan.Current(video,out current)?(Rectangle?)current:null;
        }
        void Forget()
        {
            Window=null;Applied=restoring=false;
        }
        internal void Update(VideoWindow desired,long now)
        {
            if(Refused!=null && !Refused.Same(desired))Refused=null;
            if(Window!=null)
            {
                var actual=read(Window);
                if(actual==Window.Inset)
                {
                    Applied=true;
                    if(!Window.Same(desired) || restoring)
                    {
                        if(!restoring)
                        {
                            restoring=true;restoreSent=now;
                            resize(Window,false);
                        }
                        else if(now-restoreSent>1800)Forget();
                    }
                    return;
                }
                if(actual==Window.Original && !restoring)
                {
                    if(!Applied && now-sent<1600)return;
                    if(Window.Same(desired))Refused=Window;
                }
                Forget();
            }
            if(desired==null || Refused!=null)return;
            if(read(desired)!=desired.Original || !resize(desired,true))
            {
                Refused=desired;
                return;
            }
            Window=desired;sent=now;
        }
        public void Release()
        {
            if(Window!=null && read(Window)==Window.Inset)resize(Window,false);
            Forget();
        }
    }

    internal sealed class GameVideo : IDisposable
    {
        internal enum Phase { Idle, Armed, Settle, Original, Switching, Trimmed }
        internal Phase Stage;
        internal bool Testing {get{return Stage!=Phase.Idle;}}
        internal bool Together,Quiet,VideoReady,GameReady;
        internal string Last="";
        internal FrameSample Normal,Inset;
        internal readonly ChromeInset Adjustment;
        readonly Func<int,IFrameRun> start;
        readonly Stopwatch clock=Stopwatch.StartNew();
        internal long Now {get{return clock.ElapsedMilliseconds;}}
        IFrameRun capture;
        FrameSample pending;
        long deadline,phaseStart,engaged;
        int gameId;
        VideoWindow target;
        internal GameVideo(ChromeInset adjustment=null,Func<int,IFrameRun> runner=null)
        {
            Adjustment=adjustment??new ChromeInset();start=runner??(id=>new FrameRun(id));
        }
        internal void Arm(long time)
        {
            if(Testing)return;
            deadline=time+15*60*1000;Stage=Phase.Armed;Last="";
        }
        internal void Cancel(string message)
        {
            if(capture!=null){capture.Cancel();capture=null;}
            pending=null;Stage=Phase.Idle;Last=message;
            Adjustment.Release();
        }
        internal void Update(DesktopState state,GameMode mode,long time)
        {
            bool same=state.Together && state.League==gameId && state.Video.Same(target);
            bool was=Together;
            Together=state.Together;
            GameReady=state.League!=0;VideoReady=state.Video!=null;
            if(!same)
            {
                if(Stage==Phase.Settle)Stage=Phase.Armed;
                else if(Testing && Stage!=Phase.Armed)Cancel("Test stopped when the game or video changed.");
                else if(was && Quiet && !Testing && (Last=="" || Last=="Quiet mode was active." || Last=="Inset mode was active."))
                    Last=Adjustment.Applied?"Inset mode was active.":"Quiet mode was active.";
                gameId=state.League;target=state.Video;engaged=time;
            }
            if(Stage==Phase.Armed || Stage==Phase.Settle)
            {
                if(time>=deadline)Cancel("Test expired. Start again when ready.");
                else if(Together && Stage==Phase.Armed)
                {
                    Stage=Phase.Settle;phaseStart=time;
                }
            }
            Quiet=Together && (mode!=GameMode.Off || Testing);
            bool testingInset=Stage==Phase.Switching || Stage==Phase.Trimmed;
            bool want=Together && (testingInset || (!Testing && mode==GameMode.Inset && time-engaged>=1200));
            Adjustment.Update(want?target:null,time);
            if(want && Adjustment.Refused!=null)
            {
                const string refused="Chrome kept its own size. Using Quiet mode.";
                if(Testing)Cancel(refused);
                else Last=refused;
                return;
            }
            if(Stage==Phase.Settle && time-phaseStart>=5000 && Adjustment.Window==null)
                Begin(Phase.Original,time);
            else if(Stage==Phase.Switching)
            {
                if(Adjustment.Applied && time-phaseStart>=2500)Begin(Phase.Trimmed,time);
                else if(time-phaseStart>5000)Cancel("Chrome did not accept the inset.");
            }
            else if(Stage==Phase.Original || Stage==Phase.Trimmed)
            {
                if(!capture.Result.IsCompleted)
                {
                    if(time-phaseStart>21000)Cancel("Frame test timed out.");
                    return;
                }
                if(capture.Result.IsFaulted || capture.Result.IsCanceled)
                {Cancel("Frame test stopped. Try again during play.");return;}
                var result=capture.Result.Result;
                capture=null;
                if(result.Error!=null){Cancel(result.Error);return;}
                if(Stage==Phase.Original)
                {
                    pending=result;Stage=Phase.Switching;phaseStart=time;
                }
                else
                {
                    if(result.Displayed!=pending.Displayed)
                    {Cancel("Timing sources changed. Try another test.");return;}
                    Normal=pending;Inset=result;pending=null;
                    Stage=Phase.Idle;
                    Last="Test complete. Your selected mode is unchanged.";
                    if(mode!=GameMode.Inset)Adjustment.Release();
                }
            }
        }
        void Begin(Phase phase,long time)
        {
            Stage=phase;phaseStart=time;
            try{capture=start(gameId);}
            catch(Exception){Cancel("PresentMon could not start.");}
        }
        public void Dispose(){Cancel("");}
    }
}
