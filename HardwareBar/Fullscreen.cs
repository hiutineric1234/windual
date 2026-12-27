using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace HardwareBar
{
    internal sealed class VideoWindow
    {
        public IntPtr Handle;
        public int Pid;
        public Rectangle Original;
        public Rectangle Inset { get { return new Rectangle(Original.X,Original.Y,Original.Width,Original.Height-2); } }
        public bool Same(VideoWindow other)
        {
            return other!=null && Handle==other.Handle && Pid==other.Pid && Original==other.Original;
        }
    }

    internal sealed class DesktopState
    {
        public readonly HashSet<Rectangle> Covered=new HashSet<Rectangle>();
        public VideoWindow Video;
        public int League;
        public bool Together { get { return League!=0 && Video!=null; } }
    }

    // Resolve the first substantial app on EACH monitor in desktop z-order.
    // No window titles, browser contents, game files or input events are needed.
    internal sealed class DesktopScan
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Rect
        {
            internal int L,T,R,B;
            internal Rectangle Area { get { return Rectangle.FromLTRB(L,T,R,B); } }
        }
        delegate bool Visit(IntPtr h,IntPtr param);
        [DllImport("user32.dll")] static extern bool EnumWindows(Visit visit,IntPtr data);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h,out Rect bounds);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
        [DllImport("user32.dll",EntryPoint="GetWindowLongW")] static extern int Style(IntPtr h,int index);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h,StringBuilder name,int length);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h,int attr,out int value,int size);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,uint flags);
        [DllImport("kernel32.dll")] static extern int GetCurrentProcessId();
        static readonly int ownPid=GetCurrentProcessId();

        // Cache only the two relevant process identities. A window transition invalidates the entry.
        sealed class Identity
        {
            IntPtr lastWindow;
            int lastPid;
            string value="";
            public bool Matches(IntPtr h,int pid,string name)
            {
                if(h!=lastWindow || pid!=lastPid)
                {
                    value=ProcessName(pid);
                    lastPid=pid;lastWindow=h;
                }
                return name.Equals(value,StringComparison.OrdinalIgnoreCase);
            }
        }
        static string ProcessName(int pid)
        {
            try {using(var p=Process.GetProcessById(pid))return p.ProcessName;}
            catch(Exception){return "";}
        }
        readonly Identity front=new Identity(),browser=new Identity();
        static string Class(IntPtr h)
        {
            var b=new StringBuilder(96);
            GetClassName(h,b,b.Capacity);
            return b.ToString();
        }
        static bool Cloaked(IntPtr h)
        {
            int value;
            return DwmGetWindowAttribute(h,14,out value,4)==0 && value!=0;
        }
        internal static bool Fills(Rectangle window,Rectangle screen,int style,bool chrome)
        {
            const int caption=0x00c00000,maximized=0x01000000;
            if((style&(caption|maximized))==(caption|maximized) || (chrome && (style&caption)==caption))return false;
            // Chrome can shorten a background fullscreen window by one pixel.
            int tolerance=chrome ? 1 : 0;
            return window.Left<=screen.Left && window.Top<=screen.Top &&
                window.Right>=screen.Right && window.Bottom>=screen.Bottom-tolerance;
        }
        internal static bool IsCandidate(Rectangle window,Rectangle screen,bool foreground)
        {
            var r=Rectangle.Intersect(window,screen);
            if(r.Width<48 || r.Height<48)return false;
            return foreground || (long)r.Width*r.Height>=(long)screen.Width*screen.Height/8 ||
                r.Contains(screen.Left+screen.Width/2,screen.Top+screen.Height/2);
        }
        internal static bool BrowserClass(string name)
        {
            return name=="Chrome_WidgetWin_1";
        }
        static bool Ignored(string c)
        {
            return c=="WorkerW" || c=="Progman" || c=="Shell_TrayWnd" || c=="Shell_SecondaryTrayWnd" ||
                c=="Windows.UI.Core.CoreWindow" || c=="#32768" || c=="tooltips_class32";
        }
        public DesktopState Read(VideoWindow inset=null)
        {
            var state=new DesktopState();
            var screens=Screen.AllScreens;
            var done=new bool[screens.Length];
            int remaining=screens.Length;
            IntPtr focus=Host.GetForegroundWindow();
            EnumWindows(delegate(IntPtr hwnd,IntPtr unused){
                if(!IsWindowVisible(hwnd) || IsIconic(hwnd))return true;
                int pid;
                if(GetWindowThreadProcessId(hwnd,out pid)==0 || pid==ownPid)return true;
                const int transparent=0x20,tool=0x80,noActivate=0x08000000;
                int ex=Style(hwnd,-20);
                if((ex&transparent)!=0 || (hwnd!=focus && (ex&(tool|noActivate))!=0))return true;
                Rect raw;
                if(!GetWindowRect(hwnd,out raw))return true;
                Rectangle r=raw.Area;
                for(int i=0;i<screens.Length;i++)
                {
                    if(done[i])continue;
                    var screen=screens[i];
                    var area=screen.Bounds;
                    if(!IsCandidate(r,area,hwnd==focus && area.Contains(r.Left+r.Width/2,r.Top+r.Height/2)))continue;
                    string name=Class(hwnd);
                    if(Ignored(name) || Cloaked(hwnd))return true;
                    done[i]=true;remaining--;
                    int style=Style(hwnd,-16);
                    bool chrome=BrowserClass(name);
                    bool trimmed=inset!=null && inset.Handle==hwnd && pid==inset.Pid &&
                        area==inset.Original && r==inset.Inset && chrome;
                    bool full=trimmed || Fills(r,area,style,chrome);
                    if(full)state.Covered.Add(area);
                    if(!screen.Primary && state.Video==null && full && chrome &&
                        (r==area || trimmed) && browser.Matches(hwnd,pid,"chrome"))
                        state.Video=trimmed?inset:new VideoWindow{Handle=hwnd,Pid=pid,Original=area};
                    if(screen.Primary && screens.Length>1 && hwnd==focus && !chrome &&
                        area.Contains(r.Left+r.Width/2,r.Top+r.Height/2) && front.Matches(hwnd,pid,"League of Legends"))
                        state.League=pid;
                }
                return remaining>0;
            },IntPtr.Zero);
            return state;
        }

        // Compare both identity and exact geometry before a move or undo. Never
        // restore over a window which has since exited fullscreen or moved.
        internal static bool Current(VideoWindow video,out Rectangle bounds)
        {
            bounds=Rectangle.Empty;
            int pid;
            Rect raw;
            if(video==null || GetWindowThreadProcessId(video.Handle,out pid)==0 || pid!=video.Pid ||
                !IsWindowVisible(video.Handle) || IsIconic(video.Handle) || !GetWindowRect(video.Handle,out raw) ||
                (Style(video.Handle,-16)&0x00c00000)==0x00c00000 || !BrowserClass(Class(video.Handle)))return false;
            bounds=raw.Area;return true;
        }
        internal static bool Resize(VideoWindow video,bool inset)
        {
            Rectangle actual;
            if(!Current(video,out actual) || actual!=(inset?video.Original:video.Inset) ||
                !String.Equals(ProcessName(video.Pid),"chrome",StringComparison.OrdinalIgnoreCase) ||
                (inset && (Cloaked(video.Handle) || Host.GetForegroundWindow()==video.Handle)))return false;
            bool exists=false;
            foreach(var s in Screen.AllScreens)if(!s.Primary && s.Bounds==video.Original)exists=true;
            if(!exists)return false;
            return Position(video.Handle,inset?video.Inset:video.Original);
        }
        static bool Position(IntPtr h,Rectangle goal)
        {
            const uint noZOrder=4,noActivate=0x10,noOwnerOrder=0x200,noChanging=0x400,asyncMove=0x4000;
            return SetWindowPos(h,IntPtr.Zero,goal.X,goal.Y,goal.Width,goal.Height,
                noZOrder|noActivate|noOwnerOrder|noChanging|asyncMove);
        }
    }
}
