using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace HardwareBar
{
    internal sealed partial class Controller
    {
        readonly Timer due=new Timer();
        readonly TimerSound chime=new TimerSound();
        TimerNotice notice;

        void InitializeAlerts()
        {
            Features.PreviewAlert=source=>Alert(source);
            Features.Timer.Changed+=TimerChanged;
            due.Tick+=delegate{
                due.Stop();
                // A Windows timer can fire a few milliseconds early.
                if(!Features.Timer.Check())ScheduleAlert();
            };
        }
        void ScheduleAlert()
        {
            due.Stop();
            if(Features.Timer.State!=Countdown.Stage.Running)return;
            due.Interval=Math.Max(1,Features.Timer.RemainingMs);
            due.Start();
        }
        void TimerChanged()
        {
            if(disposed)return;
            HideNotice();
            chime.Stop();
            ScheduleAlert();
            foreach(var bar in bars)bar.RedrawTimer();
            foreach(var panel in panels.ToArray())panel.TimerUpdated();
            if(Features.Timer.Finished){Windual.TimerFinished();Alert(null);}
        }
        void HideNotice()
        {
            if(notice!=null && !notice.IsDisposed)notice.Close();
            notice=null;
        }
        bool Alert(Flyout preview)
        {
            if(disposed)return false;
            HideNotice();
            bool sample=preview!=null;
            bool played=chime.Play(Config);
            if(hidden || (played && Config.Alert==1 && Config.TimerLevel>0))return played;
            Toolbar bar=sample?preview.SourceBar:
                bars.FirstOrDefault(b=>b.Target.DeviceName==Features.TimerScreen && b.Visible);
            if(bar==null || !bar.Visible)bar=bars.FirstOrDefault(b=>b.Visible);
            if(bar==null || (Config.HideFullscreen && Host.Fullscreen(bar.Target)))return played;
            // An open countdown turns into the completion card itself.
            if(!sample && panels.Any(f=>f.SourceBar==bar && f.Visible && f.IsTimer))return played;
            var anchor=bar.AnchorFor(bar.TimerButton());
            var occupied=panels.Where(f=>f.Visible).Select(f=>f.Bounds).ToArray();
            var popup=new TimerNotice(bar,anchor,occupied,sample,Features.Timer.Duration,repeat=>{
                if(sample){chime.Stop();return;}
                if(!Features.Timer.Finished)return;
                if(repeat)Features.Timer.Start();else Features.Timer.Reset();
            },chime.PlaybackSeconds);
            popup.FormClosed+=delegate { if(notice==popup)notice=null; };
            notice=popup;
            popup.Show();
            return played;
        }
        void DisposeAlerts()
        {
            HideNotice();
            Features.Timer.Changed-=TimerChanged;
            due.Dispose();chime.Dispose();
        }
    }

    internal sealed partial class Flyout
    {
        readonly Timer dialFrames=new Timer{Interval=40};
        internal bool IsTimer {get{return page==Item.Countdown;}}
        internal void TimerUpdated()
        {
            if(closed || !IsTimer)return;
            message=null;offset=0;
            dialFrames.Interval=features.Timer.Finished?16:45;
            Build();
        }
        void AnimateDial(object sender,EventArgs e)
        {
            if(!Visible || closed || !IsTimer)return;
            var t=features.Timer;
            if(!t.Active || t.State==Countdown.Stage.Paused || (t.Finished && t.FinishAge>1.6))
            {
                dialFrames.Stop();
                return;
            }
            dialFrames.Interval=t.Finished?16:t.Seconds>60?200:45;
            Invalidate(new Rectangle(Px(16),Px(top),Px(Body),Px(188)));
            if(t.Finished && SourceBar!=null && features.Config.Alert!=1)SourceBar.RedrawTimer();
        }
    }
}
