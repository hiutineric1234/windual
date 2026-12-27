using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace HardwareBar
{
    internal static class Host
    {
        [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr value);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point pt,uint flags);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);
        [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr wnd,IntPtr pid);
        [DllImport("user32.dll")] static extern IntPtr GetKeyboardLayout(uint thread);
        [DllImport("user32.dll")] static extern uint SendInput(uint n, KeyInput[] inputs, int bytes);
        // Windows INPUT, x64. Only KEYBDINPUT.wVk and dwFlags are used.
        [StructLayout(LayoutKind.Explicit,Size=40)]
        struct KeyInput
        {
            [FieldOffset(0)] public uint Type;
            [FieldOffset(8)] public ushort Key;
            [FieldOffset(12)] public uint Flags;
        }
        public static string CpuName="Processor";
        public static void Init()
        {
            SetProcessDpiAwarenessContext(new IntPtr(-4));
            try {
                string name=Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0","ProcessorNameString","") as string;
                if(!String.IsNullOrWhiteSpace(name)) CpuName=name.Trim();
            } catch { }
        }
        public static IntPtr Monitor(Screen screen)
        {
            var r=screen.Bounds;
            return MonitorFromPoint(new Point(r.X+r.Width/2,r.Y+r.Height/2),0);
        }
        public static float DpiScale(Screen screen)
        {
            uint x,y;
            return GetDpiForMonitor(Monitor(screen),0,out x,out y)==0 && x>=96 && x<=768 ? x/96f:1f;
        }
        public static string DisplayName(Screen s)
        {
            string number=new string(s.DeviceName.Where(Char.IsDigit).ToArray());
            return "Display "+number+"   ·   "+Monitors.Name(s)+(s.Primary?"   Main":"");
        }
        public static string Language()
        {
            try {
                int id=(int)(GetKeyboardLayout(GetWindowThreadProcessId(GetForegroundWindow(),IntPtr.Zero)).ToInt64() & 65535);
                string lang=CultureInfo.GetCultureInfo(id).TwoLetterISOLanguageName;
                if(lang=="zh") return id==0x0804?"拼":"中";
                if(lang=="ja") return "あ";
                if(lang=="ko") return "한";
                return lang.ToUpperInvariant();
            } catch { return "EN"; }
        }
        public static bool Fullscreen(Screen screen)
        {
            return new DesktopScan().Read().Covered.Contains(screen.Bounds);
        }
        internal static Keys[] ShortcutKeys(Keys key, bool ctrl=false, bool shift=false)
        {
            return ctrl ? new[]{Keys.LWin,Keys.LControlKey,key} :
                shift ? new[]{Keys.LWin,Keys.LShiftKey,key} : new[]{Keys.LWin,key};
        }
        public static void KeysWin(Keys key, bool ctrl=false, bool shift=false)
        {
            SendChord(ShortcutKeys(key,ctrl,shift));
        }
        public static void SendChord(Keys[] keys)
        {
            var a=new KeyInput[keys.Length*2];
            for(int i=0;i<keys.Length;i++)
            {
                uint extended=keys[i]==Keys.PrintScreen || keys[i]==Keys.LWin ? 1u:0u;
                a[i]=new KeyInput{Type=1,Key=(ushort)keys[i],Flags=extended};
                a[a.Length-1-i]=new KeyInput{Type=1,Key=(ushort)keys[i],Flags=extended|2u};
            }
            if(SendInput((uint)a.Length,a,40)!=a.Length)
                MessageBox.Show("Windows could not open this shortcut.","Hardware Bar");
        }
        public static void Run(string target)
        {
            try
            {
                var action=new ProcessStartInfo(target) { UseShellExecute=true };
                if(target=="eject") {
                    action.FileName=System.IO.Path.Combine(Environment.SystemDirectory,"rundll32.exe");
                    action.Arguments="shell32.dll,Control_RunDLL hotplug.dll";
                }
                using(Process.Start(action)) {}
            }
            catch(Exception ex) { MessageBox.Show(ex.Message,"Hardware Bar"); }
        }
    }
}
