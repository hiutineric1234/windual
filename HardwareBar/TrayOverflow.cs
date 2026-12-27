using System;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;

namespace HardwareBar
{
    // Explorer owns the popup and every icon in it. Invoke only its named
    // chevron, never an arbitrary "first button" or a simulated key chord.
    internal static class TrayOverflow
    {
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string cls,string title);
        [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr h,out Box box);
        [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,uint flags);
        [StructLayout(LayoutKind.Sequential)]struct Box {public int Left,Top,Right,Bottom;}
        static readonly string[] Names={
            // Windows 11 appends a localized action to the accessible name while open.
            "Show hidden icons","Show hidden icons Hide","Hide hidden icons","Show hidden system tray icons",
            "顯示隱藏的圖示 隱藏","顯示隱藏圖示 隱藏","显示隐藏的图标 隐藏","显示隐藏图标 隐藏",
            "顯示隱藏的圖示","顯示隱藏圖示","隱藏隱藏的圖示","显示隐藏的图标","显示隐藏图标","隐藏隐藏的图标",
            "隠れているインジケーターを表示します","隠れているインジケーターを表示","숨겨진 아이콘 표시",
            "Afficher les icônes cachées","Afficher les icônes masquées","Ausgeblendete Symbole einblenden",
            "Mostrar iconos ocultos","Mostra icone nascoste","Mostrar ícones ocultos","Показать скрытые значки"
        };
        internal static bool Chevron(string cls,string id,string label)
        {
            if(cls!="SystemTray.NormalButton" || id!="SystemTrayIcon" || String.IsNullOrEmpty(label))return false;
            return Names.Contains(label.Trim().TrimEnd('.','。'),StringComparer.OrdinalIgnoreCase);
        }
        internal static IntPtr Popup(int pid)
        {
            if(pid<1)return IntPtr.Zero;
            foreach(var cls in new[]{"TopLevelWindowForOverflowXamlIsland","NotifyIconOverflowWindow"})
            {
                IntPtr w=FindWindowEx(IntPtr.Zero,IntPtr.Zero,cls,null);
                if(w!=IntPtr.Zero && IsWindowVisible(w) && AppWindows.Owner(w)==pid)return w;
            }
            return IntPtr.Zero;
        }
        static InvokePattern FindChevron(IntPtr tray,int owner)
        {
            var bridge=FindWindowEx(tray,IntPtr.Zero,"Windows.UI.Composition.DesktopWindowContentBridge",null);
            if(bridge==IntPtr.Zero || AppWindows.Owner(bridge)!=owner)return null;
            var root=AutomationElement.FromHandle(bridge);
            var candidates=root.FindAll(TreeScope.Descendants,new AndCondition(
                new PropertyCondition(AutomationElement.ClassNameProperty,"SystemTray.NormalButton"),
                new PropertyCondition(AutomationElement.AutomationIdProperty,"SystemTrayIcon")));
            foreach(AutomationElement item in candidates)
            {
                object v;
                if(item.Current.ProcessId==owner && item.Current.IsEnabled &&
                    Chevron(item.Current.ClassName,item.Current.AutomationId,item.Current.Name) &&
                    item.TryGetCurrentPattern(InvokePattern.Pattern,out v))return v as InvokePattern;
            }
            return null;
        }
        internal static bool Toggle(PanelAnchor anchor,Func<bool> cancel)
        {
            var shell=new WindowsTaskbar();
            var taskbar=FindWindowEx(IntPtr.Zero,IntPtr.Zero,"Shell_TrayWnd",null);
            if(taskbar==IntPtr.Zero || !shell.Find().Contains(taskbar))return false;
            int pid=shell.Owner;
            bool closing=Popup(pid)!=IntPtr.Zero;
            var button=FindChevron(taskbar,pid);
            if(button==null || cancel() || AppWindows.Owner(taskbar)!=pid)return false;
            button.Invoke();
            // The XAML island is created lazily and can resize after crossing a DPI boundary.
            IntPtr opened=IntPtr.Zero;
            for(int i=0;i<36 && !cancel();i++)
            {
                Thread.Sleep(25);
                var popup=Popup(pid);
                if(closing){if(popup==IntPtr.Zero)return true;continue;}
                if(popup==IntPtr.Zero){if(opened!=IntPtr.Zero)return true;continue;}
                if(opened!=IntPtr.Zero && opened!=popup)return true;
                opened=popup;
                Box rect;
                if(anchor==null)return true;
                if(!GetWindowRect(popup,out rect) || rect.Right-rect.Left<24 || rect.Bottom-rect.Top<24)continue;
                var target=anchor.Fit(rect.Right-rect.Left,rect.Bottom-rect.Top);
                if(rect.Left!=target.X || rect.Top!=target.Y){
                    if((i<10 || i==15) && Popup(pid)==popup && !cancel())
                        SetWindowPos(popup,IntPtr.Zero,target.X,target.Y,0,0,0x4015);
                }
                if(i>=12)return true;
            }
            return opened!=IntPtr.Zero;
        }
    }
    internal sealed partial class Controller
    {
        volatile int trayRequest;
        internal void ToggleTray(Toolbar bar)
        {
            ClosePanel();
            if(trayRequest!=0)return;
            int started=trayRequest=Environment.TickCount|1;
            var anchor=bar.AnchorFor(Item.Tray);
            var point=Cursor.Position;
            var ready=new System.Windows.Forms.Timer{Interval=2300};
            Action<bool> finish=ok=>{
                if(trayRequest!=started)return;
                ready.Stop();ready.Dispose();
                trayRequest=0;
                if(ok || disposed || hidden || shelfLocked || bar.IsDisposed || !bar.Visible)return;
                if(menu!=null)menu.Dispose();
                menu=BarMenuRenderer.CreateMenu();
                Add(menu.Items,"Windows tray unavailable").Enabled=false;
                if(Config.HideWindowsBar)Add(menu.Items,"Show Windows taskbar",()=>UseWindualBar(false));
                Add(menu.Items,"Taskbar settings…",()=>Host.Run("ms-settings:taskbar"));
                BarMenuRenderer.ShowHere(menu,point);
            };
            ready.Tick+=delegate{finish(false);};ready.Start();
            ThreadPool.QueueUserWorkItem(delegate{
                bool ok=false;
                try{ok=TrayOverflow.Toggle(anchor,()=>disposed || hidden || shelfLocked ||
                    trayRequest!=started || unchecked(Environment.TickCount-started)>2100);}
                catch(Exception){/* Explorer may have restarted during the UI Automation call. */}
                try{dispatcher.BeginInvoke(finish,ok);}catch(InvalidOperationException){}
            });
        }
    }
}
