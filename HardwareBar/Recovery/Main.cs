using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Timer=System.Windows.Forms.Timer;

namespace HardwareBar
{
    // Independent message loop and hotkey. A second launch without arguments
    // always requests recovery and can never hide anything.
    internal sealed class Recovery : NativeWindow,IDisposable
    {
        [DllImport("user32.dll")]static extern bool RegisterHotKey(IntPtr window,int id,uint modifiers,uint key);
        [DllImport("user32.dll")]static extern bool UnregisterHotKey(IntPtr window,int id);
        const int Shortcut=0x4e1;
        readonly WindowsTaskbar shell=new WindowsTaskbar();
        readonly Timer timer=new Timer{Interval=250};
        readonly Stopwatch idle=new Stopwatch();
        readonly Process owner;
        readonly EventWaitHandle stop,beat,recover;
        bool registered;
        int result=WindowsTaskbar.Rejected;

        Recovery(Process parent,EventWaitHandle release,EventWaitHandle pulse,EventWaitHandle manual)
        {
            owner=parent;stop=release;beat=pulse;recover=manual;
            timer.Tick+=Tick;
        }
        internal int Run(EventWaitHandle ready)
        {
            CreateHandle(new CreateParams{Parent=new IntPtr(-3),Caption="Windual taskbar recovery"});
            // MOD_NOREPEAT | CTRL | ALT | SHIFT. This never sends a keystroke.
            registered=RegisterHotKey(Handle,Shortcut,0x4007,(uint)Keys.T);
            if(!registered)return WindowsTaskbar.Unavailable;
            if(owner.HasExited || stop.WaitOne(0) || !beat.WaitOne(0))return WindowsTaskbar.Released;
            idle.Start();ready.Set();
            timer.Start();
            Application.Run();
            return result;
        }
        void Finish(int code)
        {
            timer.Stop();result=code;Application.ExitThread();
        }
        void Tick(object sender,EventArgs args)
        {
            try{
                if(recover.WaitOne(0)){Finish(WindowsTaskbar.Requested);return;}
                if(stop.WaitOne(0) || owner.HasExited){Finish(WindowsTaskbar.Released);return;}
                if(beat.WaitOne(0))idle.Restart();
                if(idle.ElapsedMilliseconds>=6500){Finish(WindowsTaskbar.Timeout);return;}
                if(!shell.Maintain())Finish(WindowsTaskbar.Rejected);
            }catch(Exception){Finish(WindowsTaskbar.Rejected);}
        }
        protected override void WndProc(ref Message m)
        {
            if(m.Msg==0x312 && m.WParam.ToInt64()==Shortcut){Finish(WindowsTaskbar.Requested);return;}
            base.WndProc(ref m);
        }
        public void Dispose()
        {
            timer.Dispose();
            shell.Release();
            if(registered)UnregisterHotKey(Handle,Shortcut);
            if(Handle!=IntPtr.Zero)DestroyHandle();
        }
        [STAThread]static int Main(string[] args)
        {
            try{
                if(args.Length==0){WindowsTaskbar.Restore();return 0;}
                int pid;Guid token;
                if(args.Length!=2 || !Int32.TryParse(args[0],out pid) || pid<=0 ||
                    !Guid.TryParseExact(args[1],"N",out token))return WindowsTaskbar.Rejected;
                using(var host=Process.GetProcessById(pid))
                using(var me=Process.GetCurrentProcess())
                {
                    string root=Application.StartupPath;
                    string path=host.MainModule.FileName;
                    if(host.SessionId!=me.SessionId || (!String.Equals(path,Path.Combine(root,"Windual.exe"),StringComparison.OrdinalIgnoreCase) &&
                        !String.Equals(path,Path.Combine(root,"HardwareBar","HardwareBar.exe"),StringComparison.OrdinalIgnoreCase)))
                        return WindowsTaskbar.Rejected;
                    string key=WindowsTaskbar.Prefix(token);
                    bool first;
                    using(var stop=EventWaitHandle.OpenExisting(key+"Stop"))
                    using(var pulse=EventWaitHandle.OpenExisting(key+"Pulse"))
                    using(var ready=EventWaitHandle.OpenExisting(key+"Ready"))
                    using(var manual=new EventWaitHandle(false,EventResetMode.ManualReset,WindowsTaskbar.RestoreEvent,out first))
                    {
                        if(!first)return WindowsTaskbar.Unavailable;
                        using(var window=new Recovery(host,stop,pulse,manual))return window.Run(ready);
                    }
                }
            }catch(Exception){return WindowsTaskbar.Rejected;}
        }
    }
}
