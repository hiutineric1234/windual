using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace HardwareBar
{
    // Explorer continues running. Never replace the shell, change its auto-hide
    // preference or move its windows. Only the two Explorer taskbar classes
    // belonging to the current shell can participate in a concealment session.
    internal class WindowsTaskbar
    {
        internal const string RestoreEvent=@"Local\Windual.RestoreWindowsTaskbar.1";
        internal const string KeyText="Ctrl + Alt + Shift + T";
        internal const int Released=0,Requested=10,Timeout=11,Unavailable=12,Rejected=13;
        internal static string Prefix(Guid token){return @"Local\Windual.Bar."+token.ToString("N")+".";}
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string cls,string caption);
        [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr w);
        [DllImport("user32.dll")]static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr w,out int pid);
        [DllImport("user32.dll")]static extern bool ShowWindowAsync(IntPtr w,int command);
        static int Pid(IntPtr w)
        {
            int pid;
            return w!=IntPtr.Zero && GetWindowThreadProcessId(w,out pid)!=0?pid:0;
        }
        protected int shell;
        protected virtual bool Visible(IntPtr w){return IsWindowVisible(w);}
        protected virtual bool SetVisible(IntPtr w,bool show){return ShowWindowAsync(w,show?8:0);}
        internal int Owner {get{return shell;}}
        static bool Explorer(int id)
        {
            try{
                using(var p=Process.GetProcessById(id))
                    return String.Equals(p.MainModule.FileName,
                        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),
                        StringComparison.OrdinalIgnoreCase);
            }catch(Exception){return false;}
        }
        internal virtual IEnumerable<IntPtr> Find()
        {
            int id=Pid(GetShellWindow());
            if(id==0 || (id!=shell && !Explorer(id)))yield break;
            shell=id;
            foreach(var cls in new[]{"Shell_TrayWnd","Shell_SecondaryTrayWnd"})
            {
                IntPtr w=IntPtr.Zero;
                for(int count=0;count<64;count++)
                {
                    w=FindWindowEx(IntPtr.Zero,w,cls,null);
                    if(w==IntPtr.Zero)break;
                    if(Pid(w)==shell)yield return w;
                }
            }
        }
        readonly Dictionary<IntPtr,int> hidden=new Dictionary<IntPtr,int>();
        readonly Dictionary<IntPtr,int> previouslyHidden=new Dictionary<IntPtr,int>();
        // The host takes this snapshot before the helper can hide anything.
        // Preserve windows another app had already hidden if the helper dies.
        internal void RememberHidden()
        {
            previouslyHidden.Clear();
            foreach(var w in Find())if(!Visible(w))previouslyHidden[w]=shell;
        }
        int misses,rejections;
        internal int Count {get{return hidden.Count;}}
        internal bool Maintain()
        {
            bool found=false,refused=false;
            foreach(var w in Find())
            {
                found=true;
                if(!Visible(w))continue;
                // Record ownership before posting SW_HIDE so a delayed request
                // can always be paired with SW_SHOWNA on release.
                int previous;
                if(hidden.TryGetValue(w,out previous) && previous==shell)refused=true;
                hidden[w]=shell;
                if(!SetVisible(w,false))refused=true;
            }
            misses=found?0:misses+1;
            rejections=refused?rejections+1:0;
            // Give an Explorer restart a short grace period. Do not fight
            // a system which persistently refuses to hide its taskbar.
            return misses<48 && rejections<12;
        }
        internal void Release(bool rescue=false)
        {
            foreach(var w in Find())
            {
                int id;
                if(previouslyHidden.TryGetValue(w,out id) && id==shell)continue;
                if((hidden.TryGetValue(w,out id) && id==shell) || (rescue && !Visible(w)))
                    SetVisible(w,true);
            }
            hidden.Clear();
        }
        internal static void Restore()
        {
            try{
                using(var command=EventWaitHandle.OpenExisting(RestoreEvent))command.Set();
            }catch(WaitHandleCannotBeOpenedException){
                // Explicit user recovery when both the host and guard have exited.
                new WindowsTaskbar().Release(true);
            }
        }
    }
}
