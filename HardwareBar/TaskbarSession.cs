using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace HardwareBar
{
    internal sealed class TaskbarSession : IDisposable
    {
        readonly Guid token=Guid.NewGuid();
        readonly EventWaitHandle release,heartbeat,ready;
        readonly Stopwatch starting=Stopwatch.StartNew();
        Process guard;
        bool unexpectedRelease;
        readonly WindowsTaskbar fallback=new WindowsTaskbar();
        internal TaskbarSession()
        {
            string key=WindowsTaskbar.Prefix(token);
            release=new EventWaitHandle(false,EventResetMode.ManualReset,key+"Stop");
            heartbeat=new EventWaitHandle(true,EventResetMode.AutoReset,key+"Pulse");
            ready=new EventWaitHandle(false,EventResetMode.ManualReset,key+"Ready");
        }
        internal static string FileName {get{return Path.Combine(Windual.Root,"WindualRecovery.exe");}}
        internal void Begin()
        {
            if(!File.Exists(FileName))throw new FileNotFoundException("Missing WindualRecovery.exe");
            fallback.RememberHidden();
            using(var me=Process.GetCurrentProcess())
            {
                guard=Process.Start(new ProcessStartInfo{
                    FileName=FileName,Arguments=me.Id+" "+token.ToString("N"),
                    WorkingDirectory=Windual.Root,UseShellExecute=false,CreateNoWindow=true
                });
            }
            if(guard==null)throw new IOException("Taskbar recovery is unavailable.");
        }
        internal bool Ready {get{return ready.WaitOne(0);}}
        internal int Check()
        {
            if(guard.HasExited)
            {
                unexpectedRelease=guard.ExitCode==WindowsTaskbar.Released;
                return unexpectedRelease?WindowsTaskbar.Rejected:guard.ExitCode;
            }
            if(!Ready && starting.ElapsedMilliseconds>6000)return WindowsTaskbar.Unavailable;
            heartbeat.Set();
            return 0;
        }
        public void Dispose()
        {
            release.Set();
            if(guard!=null)
            {
                try{
                    bool acknowledged=false;
                    if(!unexpectedRelease && guard.WaitForExit(1200))
                    {
                        int code=guard.ExitCode;
                        acknowledged=code==WindowsTaskbar.Released || code==WindowsTaskbar.Requested ||
                            code==WindowsTaskbar.Timeout || code==WindowsTaskbar.Rejected;
                    }
                    if(Ready && !acknowledged)fallback.Release(true);
                }catch(Exception){if(Ready)fallback.Release(true);}
                guard.Dispose();guard=null;
            }
            release.Dispose();heartbeat.Dispose();ready.Dispose();
        }
    }

    internal sealed partial class Controller
    {
        TaskbarSession taskbar;
        bool enableRecovery,powerSuspended;
        internal void EnableTaskbarMode()
        {
            // Activate only in the live host, after the toolbar has been shown.
            enableRecovery=true;
            CheckTaskbar();
        }
        void ReleaseWindowsBar()
        {
            if(taskbar==null)return;
            var current=taskbar;taskbar=null;
            current.Dispose();
        }
        void UseWindualBar(bool enabled)
        {
            if(enabled && hidden)Toggle();
            Config.HideWindowsBar=enabled;Config.Save();
            CheckTaskbar();
            foreach(var panel in panels.ToArray())panel.RefreshTaskbar();
        }
        void CheckTaskbar()
        {
            if(!enableRecovery || disposed || !Config.HideWindowsBar || hidden || shelfLocked || powerSuspended ||
                bars.Count==0 || bars.All(b=>b.IsDisposed || !b.IsHandleCreated))
            {
                ReleaseWindowsBar();return;
            }
            int result;
            try{
                if(taskbar==null)
                {
                    if(!bars.Any(b=>b.Visible))return;
                    taskbar=new TaskbarSession();
                    taskbar.Begin();
                }
                result=taskbar.Check();
            }
            catch(Exception){result=WindowsTaskbar.Rejected;}
            if(result==0)return;
            ReleaseWindowsBar();
            Config.HideWindowsBar=false;Config.Save();
            foreach(var panel in panels.ToArray())panel.RefreshTaskbar();
            if(result!=WindowsTaskbar.Requested)
                tray.ShowBalloonTip(6000,"Windows taskbar restored",result==WindowsTaskbar.Unavailable?
                    "The recovery shortcut is unavailable. Close any app using "+WindowsTaskbar.KeyText+" and try again.":
                    "Windual could not safely keep the Windows taskbar hidden.",ToolTipIcon.Warning);
        }
        void TaskbarMenu(ToolStripItemCollection items)
        {
            bool enabled=Config.HideWindowsBar;
            var choice=Add(items,enabled?"Show Windows taskbar":"Hide Windows taskbar while running",
                ()=>UseWindualBar(!enabled),enabled);
            if(enabled)choice.ShortcutKeyDisplayString=WindowsTaskbar.KeyText;
            choice.ToolTipText=enabled?"Restore the taskbar with your previous Windows settings":
                "Restore with "+WindowsTaskbar.KeyText+" or exit Windual";
        }
    }
    internal sealed partial class Flyout
    {
        internal void RefreshTaskbar(){if(page==Item.Tools)Build();}
    }
}
