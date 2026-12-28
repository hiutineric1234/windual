using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace HardwareBar
{
    // A current-desktop window. Window titles are requested only while the
    // user is choosing between windows. None are stored by the app shelf.
    internal sealed class AppWindow
    {
        internal IntPtr Handle;
        internal int Pid;
        internal string Identity, Program, Label;
        internal bool Minimized, Active;
        internal bool Same(AppWindow other)
        {
            return other!=null && Pid==other.Pid && Handle==other.Handle &&
                Minimized==other.Minimized && Active==other.Active;
        }
    }

    internal static class AppWindows
    {
        delegate bool Visit(IntPtr window,IntPtr unused);
        [DllImport("user32.dll")]static extern bool EnumWindows(Visit callback,IntPtr unused);
        [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr w);
        [DllImport("user32.dll")]static extern bool IsIconic(IntPtr w);
        [DllImport("user32.dll")]static extern IntPtr GetWindow(IntPtr w,uint command);
        [DllImport("user32.dll")]static extern IntPtr GetLastActivePopup(IntPtr w);
        [DllImport("user32.dll",EntryPoint="GetWindowLongW")]static extern int Style(IntPtr w,int field);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr w,StringBuilder name,int n);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetWindowText(IntPtr w,StringBuilder name,int n);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetWindowTextLength(IntPtr w);
        [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr w,out int pid);
        [DllImport("user32.dll")]static extern bool ShowWindowAsync(IntPtr w,int command);
        [DllImport("user32.dll")]static extern bool SetForegroundWindow(IntPtr w);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string cls,string title);
        [DllImport("user32.dll",EntryPoint="SendMessageTimeoutW")]static extern IntPtr SendTimeout(IntPtr w,uint msg,IntPtr wp,IntPtr lp,uint flags,uint wait,out IntPtr answer);
        [DllImport("user32.dll")]static extern IntPtr CopyIcon(IntPtr h);
        [DllImport("user32.dll")]static extern bool DestroyIcon(IntPtr h);
        [DllImport("user32.dll",EntryPoint="GetClassLongPtrW")]static extern IntPtr ClassIcon(IntPtr h,int field);
        [DllImport("dwmapi.dll")]static extern int DwmGetWindowAttribute(IntPtr w,int field,out int value,int size);
        [DllImport("kernel32.dll")]static extern int GetCurrentProcessId();
        [DllImport("kernel32.dll")]static extern IntPtr OpenProcess(uint access,bool inherit,int pid);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern bool QueryFullProcessImageName(IntPtr p,uint flags,StringBuilder name,ref int n);
        [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr p);
        static readonly int ownPid=GetCurrentProcessId();
        internal static string ImagePath(int pid)
        {
            IntPtr h=OpenProcess(0x1000,false,pid);
            if(h==IntPtr.Zero)return null;
            try{
                int n=2048;
                var path=new StringBuilder(n);
                return QueryFullProcessImageName(h,0,path,ref n)?path.ToString():null;
            }
            finally{CloseHandle(h);}
        }
        internal static int Owner(IntPtr w)
        {
            int pid;
            return w!=IntPtr.Zero && GetWindowThreadProcessId(w,out pid)!=0?pid:0;
        }
        static bool Cloaked(IntPtr window)
        {
            int value;
            return DwmGetWindowAttribute(window,14,out value,4)==0 && value!=0;
        }
        internal static bool Eligible(string cls,int ex,bool owned,bool titled)
        {
            const int tool=0x80,noActivate=0x08000000,app=0x40000;
            if((ex&(tool|noActivate))!=0 || ((owned || !titled) && (ex&app)==0))return false;
            switch(cls){
                case "":case "Shell_TrayWnd":case "Shell_SecondaryTrayWnd":
                case "Progman":case "WorkerW":case "tooltips_class32":case "SysShadow":
                case "Windows.UI.Core.CoreWindow":case "#32768":case "MultitaskingViewFrame":
                case "TaskListThumbnailWnd":case "ForegroundStaging":case "XamlExplorerHostIslandWindow":
                case "NotifyIconOverflowWindow":case "TopLevelWindowForOverflowXamlIsland":case "Windows.UI.Composition.DesktopWindowContentBridge":
                    return false;
                default:return true;
            }
        }
        internal static bool CanSuggest(string stem)
        {
            if(String.IsNullOrEmpty(stem))return false;
            switch(stem.ToLowerInvariant()){
                case "windual":case "hardwarebar":case "luma":case "windualcapture":
                case "applicationframehost":case "shellexperiencehost":case "startmenuexperiencehost":
                case "searchhost":case "textinputhost":case "lockapp":case "logonui":
                case "dllhost":case "cmd":case "conhost":case "rundll32":case "powershell":
                case "pwsh":case "msiexec":case "wscript":case "cscript":case "regsvr32":
                case "python":case "pythonw":case "node":case "java":case "javaw":return false;
                default:return !stem.StartsWith("unins",StringComparison.OrdinalIgnoreCase);
            }
        }
        // Keep focus and minimized status, even if another process denies
        // image-path access. Such windows can still be switched to by HWND.
        internal static List<AppWindow> Scan()
        {
            var result=new List<AppWindow>();
            var paths=new Dictionary<int,string>();
            var focus=Host.GetForegroundWindow();
            var name=new StringBuilder(256);
            EnumWindows(delegate(IntPtr w,IntPtr unused){
                try{
                    if(!IsWindowVisible(w))return true;
                    int pid=Owner(w);
                    if(pid<=0 || pid==ownPid)return true;
                    int ex=Style(w,-20);
                    if((ex&0x08000080)!=0)return true;
                    name.Clear();
                    if(GetClassName(w,name,name.Capacity)==0)return true;
                    string cls=name.ToString();
                    if(!Eligible(cls,ex,GetWindow(w,4)!=IntPtr.Zero,GetWindowTextLength(w)>0) || Cloaked(w))return true;
                    int source=pid;
                    bool framed=cls=="ApplicationFrameWindow";
                    if(framed){
                        int child=Owner(FindWindowEx(w,IntPtr.Zero,"Windows.UI.Core.CoreWindow",null));
                        if(child>0)source=child;
                    }
                    string path;
                    if(!paths.TryGetValue(source,out path))paths[source]=path=ImagePath(source);
                    string stem=String.IsNullOrEmpty(path)?"":Path.GetFileNameWithoutExtension(path);
                    bool unknown=stem.Length==0 || (framed && source==pid);
                    if(!unknown && (stem.Equals("SearchHost",StringComparison.OrdinalIgnoreCase) ||
                       stem.Equals("StartMenuExperienceHost",StringComparison.OrdinalIgnoreCase) ||
                       stem.Equals("ShellExperienceHost",StringComparison.OrdinalIgnoreCase) ||
                       stem.Equals("TextInputHost",StringComparison.OrdinalIgnoreCase)))return true;
                    bool local=!unknown && ShortcutIcon.LocalProgram(path);
                    bool explorer=stem.Equals("explorer",StringComparison.OrdinalIgnoreCase);
                    var label=unknown?"Window":explorer?"File Explorer":Char.ToUpperInvariant(stem[0])+stem.Substring(1);
                    result.Add(new AppWindow{
                        Handle=w,Pid=pid,Label=label,
                        Identity=unknown?"window:"+pid+":"+w.ToInt64():path,
                        Program=local && CanSuggest(stem)?path:null,
                        Minimized=IsIconic(w),Active=w==focus || (focus!=IntPtr.Zero && GetWindow(focus,4)==w)
                    });
                }catch(Exception){/* A closing window may disappear mid-enumeration. */}
                return true;
            },IntPtr.Zero);
            return result;
        }

        internal static bool Current(AppWindow w)
        {
            return w!=null && w.Handle!=IntPtr.Zero && Owner(w.Handle)==w.Pid &&
                IsWindowVisible(w.Handle) && !Cloaked(w.Handle);
        }
        internal static string Caption(AppWindow w)
        {
            if(!Current(w))return "";
            var text=new StringBuilder(126);
            return GetWindowText(w.Handle,text,text.Capacity)>0?
                text.ToString().Replace('\n',' ').Replace('\r',' ').Replace('\t',' ').Replace("&","&&"):w.Label;
        }
        internal static bool Minimize(AppWindow w)
        {
            return Current(w) && ShowWindowAsync(w.Handle,6);
        }
        internal static bool Switch(AppWindow w,bool toggle)
        {
            if(!Current(w))return false;
            var h=w.Handle;
            if(toggle && Host.GetForegroundWindow()==h && !IsIconic(h))
                return ShowWindowAsync(h,6); // SW_MINIMIZE
            if(IsIconic(h))ShowWindowAsync(h,9); // SW_RESTORE
            var popup=GetLastActivePopup(h);
            if(popup!=IntPtr.Zero && popup!=h && IsWindowVisible(popup) && Owner(popup)==w.Pid && !Cloaked(popup))h=popup;
            return SetForegroundWindow(h) || Host.GetForegroundWindow()==h;
        }
        internal static Bitmap IconFor(AppWindow w)
        {
            if(!Current(w))return null;
            IntPtr icon=IntPtr.Zero;
            try{
                IntPtr handle;
                // Ask for a high-DPI large icon. Windows still lets each
                // application return its own artwork at its preferred size.
                if(SendTimeout(w.Handle,0x007f,new IntPtr(1),new IntPtr(288),3,35,out handle)==IntPtr.Zero)return null;
                if(handle==IntPtr.Zero)handle=ClassIcon(w.Handle,-14);
                if(handle==IntPtr.Zero || (icon=CopyIcon(handle))==IntPtr.Zero)return null;
                using(var borrowed=Icon.FromHandle(icon))return borrowed.ToBitmap();
            }
            catch(Exception){return null;}
            finally{if(icon!=IntPtr.Zero)DestroyIcon(icon);}
        }
    }
}
