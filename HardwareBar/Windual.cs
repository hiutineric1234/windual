using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace HardwareBar
{
    // The applications are independent. Always locate each companion
    // relative to this installation, never via PATH or the current folder.
    internal static class Windual
    {
        internal const string SettingsEvent=@"Local\Windual_HardwareBar_Settings_1";
        internal static string LumaPath(string barDir)
        {
            var root=Directory.GetParent(barDir);
            return root==null ? "" : Path.Combine(root.FullName,"Luma","Luma.exe");
        }
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr FindWindow(string name,string title);
        [DllImport("user32.dll")]static extern bool PostMessage(IntPtr window,uint message,IntPtr w,IntPtr l);
        internal static void TimerFinished()
        {
            var target=FindWindow("Luma.Desktop.Launcher.1","Luma");
            if(target!=IntPtr.Zero)PostMessage(target,0x8000+84,new IntPtr(1),IntPtr.Zero);
        }
        internal static string CapturePath(string barDir)
        {
            var root=Directory.GetParent(barDir);
            return root==null?"":Path.Combine(root.FullName,"Capture","WindualCapture.exe");
        }
        internal static bool CaptureOpen {get{return FindWindow("Windual.Capture.Rust.1",null)!=IntPtr.Zero;}}
        internal static bool CaptureAvailable {get{return File.Exists(CapturePath(Application.StartupPath));}}
        internal static bool CaptureMode(string mode)
        {
            return mode=="--capture" || mode=="--gif" || mode=="--video" || mode=="--edit";
        }
        internal static bool LaunchCapture(string mode)
        {
            if(!CaptureMode(mode))return false;
            return Run(CapturePath(Application.StartupPath),mode);
        }
        internal static bool Available {get{return File.Exists(LumaPath(Application.StartupPath));}}
        internal static bool Launch(bool edit,bool frequent=false)
        {
            return Run(LumaPath(Application.StartupPath),frequent?"--frequent":edit?"--widgets":"--desktop");
        }
        static bool Run(string path,string args)
        {
            try
            {
                if(!File.Exists(path))return false;
                var start=new ProcessStartInfo{
                    FileName=path,Arguments=args,
                    UseShellExecute=false, WorkingDirectory=Path.GetDirectoryName(path)
                };
                using(var program=Process.Start(start)){return program!=null;}
            }
            catch(System.ComponentModel.Win32Exception){return false;}
            catch(InvalidOperationException){return false;}
        }
        internal static void OpenFrequent()
        {
            if(!Launch(false,true))MessageBox.Show("Open Luma to see your most used apps.","Windual");
        }
        internal static void OpenWidgets()
        {
            if(!Launch(true))MessageBox.Show("Build Luma in the Windual folder to open desktop widgets.","Windual");
        }
    }

    internal sealed partial class Controller
    {
        // An existing bar receives --settings without restarting the appbar,
        // interrupting a countdown or losing its pinned panels.
        readonly EventWaitHandle settingsRequest;
        void OpenSettingsFromLuma()
        {
            if(disposed||bars.Count==0)return;
            var bar=bars.FirstOrDefault(b=>b.Target.DeviceName==Config.Preferred().DeviceName)??bars.First();
            var rect=bar.Bounds;
            var p=Config.Edge==BarEdge.Right&&Config.FullWidth?
                new Point(rect.Left-8,rect.Bottom-42):
                Config.Edge==BarEdge.Left&&Config.FullWidth?new Point(rect.Right+8,rect.Bottom-42):
                    new Point(rect.Right-60,rect.Bottom+4);
            ShowMenu(p);
        }
    }
}
